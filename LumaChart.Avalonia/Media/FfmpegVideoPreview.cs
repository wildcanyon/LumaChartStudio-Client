using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using LumaChart.Application.Exporting;

namespace LumaChart.Avalonia.Media;

/// <summary>
/// Video preview backed by the bundled tools/ffmpeg.exe instead of Media
/// Foundation software decoding. Paused/stepped frames are decoded on demand
/// with a fast -ss seek; during "试播" a single low-fps downscaled rawvideo
/// stream is decoded once and consumed frame-by-frame, which is far lighter
/// than seeking/decoding full-resolution frames per tick.
/// </summary>
public sealed class FfmpegVideoPreview : IDisposable
{
    private readonly string sourcePath;
    private readonly string? ffmpegPath;
    private Task? probeTask;
    private PlaybackSession? session;
    private bool disposed;

    public string? ProbeError { get; private set; }
    public bool ProbeFinished { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double DurationMs { get; private set; }

    public FfmpegVideoPreview(string sourcePath)
    {
        this.sourcePath = sourcePath;
        ffmpegPath = VideoAlignmentService.FindFfmpeg();
        if (ffmpegPath == null)
        {
            ProbeFinished = true;
            ProbeError = "未找到 tools/ffmpeg.exe";
            return;
        }
        probeTask = Task.Run(Probe);
    }

    public (int Width, int Height) GetPreviewSize(int maxWidth = 480)
    {
        if (Width <= 0 || Height <= 0) return (480, 270);
        var w = Math.Min(maxWidth, Width);
        if (w < 2) w = 2;
        var h = Math.Max(2, (int)Math.Round(Height * (double)w / Width / 2.0) * 2);
        return (w, h);
    }

    private void Probe()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath!,
                Arguments = $"-hide_banner -nostdin -i \"{sourcePath}\"",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi);
            if (process != null)
            {
                var stderr = process.StandardError.ReadToEnd();
                process.WaitForExit(8000);
                var dims = Regex.Match(stderr, @"Video:.*?(\d{2,5})x(\d{2,5})");
                if (dims.Success)
                {
                    Width = int.Parse(dims.Groups[1].Value, CultureInfo.InvariantCulture);
                    Height = int.Parse(dims.Groups[2].Value, CultureInfo.InvariantCulture);
                }
                var duration = Regex.Match(stderr, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                if (duration.Success)
                {
                    var h = double.Parse(duration.Groups[1].Value, CultureInfo.InvariantCulture);
                    var m = double.Parse(duration.Groups[2].Value, CultureInfo.InvariantCulture);
                    var s = double.Parse(duration.Groups[3].Value, CultureInfo.InvariantCulture);
                    DurationMs = ((h * 60 + m) * 60 + s) * 1000;
                }
                if (Width <= 0 || Height <= 0)
                    ProbeError = "ffmpeg 无法读取视频尺寸";
            }
            else ProbeError = "无法启动 ffmpeg";
        }
        catch (Exception exception)
        {
            ProbeError = exception.Message;
        }
        finally
        {
            ProbeFinished = true;
        }
    }

    /// <summary>Decode one frame at <paramref name="timeMs"/> downscaled to w×h BGRA.</summary>
    public async Task<byte[]?> DecodeFrameAsync(double timeMs, int outWidth, int outHeight, CancellationToken cancellationToken)
    {
        if (ffmpegPath == null) return null;
        var seconds = Math.Max(0, timeMs) / 1000.0;
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = $"-hide_banner -loglevel error -nostdin -ss {seconds.ToString("0.####", CultureInfo.InvariantCulture)} " +
                        $"-i \"{sourcePath}\" -frames:v 1 -vf \"scale={outWidth}:{outHeight}\" " +
                        "-f rawvideo -pix_fmt bgra -",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(psi);
        if (process == null) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var readTask = ReadExactAsync(process.StandardOutput.BaseStream, outWidth * outHeight * 4, timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            var frame = await readTask.ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            ProbeError = null;
            return frame != null && frame.Length == outWidth * outHeight * 4 ? frame : null;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }

    private static async Task<byte[]?> ReadExactAsync(Stream stream, int length, CancellationToken cancellationToken)
    {
        var buffer = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, length - read), cancellationToken).ConfigureAwait(false);
            if (n <= 0) return null;
            read += n;
        }
        return buffer;
    }

    public PlaybackSession? CreatePlaybackSession(double startMs, int outWidth, int outHeight, int fps = 10)
    {
        if (ffmpegPath == null) return null;
        StopPlaybackSession();
        session = new PlaybackSession(ffmpegPath, sourcePath, Math.Max(0, startMs), outWidth, outHeight, fps, DateTime.UtcNow);
        return session;
    }

    public void StopPlaybackSession()
    {
        session?.Dispose();
        session = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopPlaybackSession();
    }

    /// <summary>
    /// One ffmpeg process decoding a downscaled low-fps rawvideo stream from a
    /// start time. The reader thread always keeps only the newest frame.
    /// </summary>
    public sealed class PlaybackSession : IDisposable
    {
        private readonly Process process;
        private readonly int frameBytes;
        private readonly double startMs;
        private readonly double frameMs;
        private readonly DateTime startUtc;
        private readonly Task readTask;
        private readonly object gate = new();
        private byte[]? latest;
        private long latestSerial;
        private bool disposed;
        private int width, height;

        internal PlaybackSession(string ffmpeg, string source, double startMs, int width, int height, int fps, DateTime startUtc)
        {
            this.startMs = startMs;
            this.width = width;
            this.height = height;
            this.startUtc = startUtc;
            frameMs = 1000.0 / Math.Max(1, fps);
            frameBytes = checked(width * height * 4);
            var seconds = startMs / 1000.0;
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                // -re is essential: without it ffmpeg decodes the whole remaining
                // video at CPU speed, the reader keeps overwriting "latest" with
                // far-future frames, and the preview visibly fast-forwards. Read
                // the input at its native frame rate so the 10 fps output stream
                // advances in real time alongside the chart audio.
                Arguments = $"-hide_banner -loglevel error -nostdin -re -ss {seconds.ToString("0.####", CultureInfo.InvariantCulture)} " +
                            $"-i \"{source}\" -an -sn -dn -vf \"fps={fps},scale={width}:{height}\" " +
                            "-f rawvideo -pix_fmt bgra pipe:1",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 ffmpeg 预览流");
            readTask = Task.Run(ReadLoop);
        }

        public double StartMs => startMs;
        public int Width => width;
        public int Height => height;

        private async Task ReadLoop()
        {
            try
            {
                var stream = process.StandardOutput.BaseStream;
                // Discard stderr so ffmpeg can never block on a full pipe.
                _ = process.StandardError.ReadToEndAsync();
                while (!disposed)
                {
                    var buffer = new byte[frameBytes];
                    var read = 0;
                    while (read < frameBytes)
                    {
                        var n = await stream.ReadAsync(buffer.AsMemory(read, frameBytes - read)).ConfigureAwait(false);
                        if (n <= 0) return;
                        read += n;
                    }
                    lock (gate)
                    {
                        latest = buffer;
                        latestSerial++;
                    }
                }
            }
            catch { }
        }

        public bool TryTakeLatest(ref long serial, out byte[]? pixels, out int widthOut, out int heightOut)
        {
            lock (gate)
            {
                if (latest != null && latestSerial != serial)
                {
                    serial = latestSerial;
                    pixels = latest;
                    widthOut = width;
                    heightOut = height;
                    return true;
                }
            }
            pixels = null;
            widthOut = width;
            heightOut = height;
            return false;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            try { process.Dispose(); } catch { }
        }
    }
}
