using System.Threading;

namespace LumaChart.Avalonia.Media;

/// <summary>
/// Decodes video frames on a dedicated MTA background thread so the alignment
/// dialog's UI thread never blocks on Media Foundation. Requests coalesce:
/// while a frame is decoding only the newest requested time is kept, and the
/// UI polls <see cref="TryTakeLatest"/> at its own pace.
/// </summary>
internal sealed class AsyncVideoFrameDecoder : IDisposable
{
    internal sealed record Frame(byte[] Pixels, int Width, int Height, double TimeMs, long Serial);

    private readonly Thread thread;
    private readonly object gate = new();
    private readonly AutoResetEvent signal = new(false);
    private readonly string path;
    private double requestedMs;
    private long requestSerial;
    private long processedSerial;
    private bool stopRequested;
    private Frame? latest;
    private int decodedCount;
    private readonly byte[]?[] previewBuffers = new byte[3][];
    private int previewBufferIndex;

    public bool IsReady { get; private set; }
    public string? OpenError { get; private set; }
    public string? LastDecodeError { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double DurationMs { get; private set; }

    public AsyncVideoFrameDecoder(string path)
    {
        this.path = path;
        thread = new Thread(Worker) { IsBackground = true, Name = "LumaVideoFrameDecoder" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public void RequestFrame(double timeMs)
    {
        lock (gate)
        {
            if (stopRequested || OpenError != null) return;
            if (IsReady && Math.Abs(requestedMs - timeMs) < 0.01 && requestSerial != 0) return;
            requestedMs = Math.Max(0, timeMs);
            requestSerial++;
        }
        signal.Set();
    }

    public bool TryTakeLatest(ref long afterSerial, out Frame? frame)
    {
        lock (gate)
        {
            if (latest != null && latest.Serial > afterSerial)
            {
                frame = latest;
                afterSerial = latest.Serial;
                return true;
            }
        }
        frame = null;
        return false;
    }

    public int DecodedCount => Volatile.Read(ref decodedCount);

    private void Worker()
    {
        try
        {
            var source = MediaFoundationVideoSource.TryOpen(path, out var openError);
            if (source == null)
            {
                lock (gate)
                {
                    OpenError = openError ?? "无法打开视频。";
                    requestSerial = processedSerial;
                }
                return;
            }
            try
            {
                lock (gate)
                {
                    Width = source.Width;
                    Height = source.Height;
                    DurationMs = source.DurationMs;
                    IsReady = true;
                    OpenError = null;
                }
                while (true)
                {
                    double target;
                    long serial;
                    lock (gate)
                    {
                        if (stopRequested) break;
                        if (requestSerial == processedSerial)
                        {
                            target = double.NaN;
                            serial = 0;
                        }
                        else
                        {
                            target = requestedMs;
                            serial = requestSerial;
                        }
                    }
                    if (double.IsNaN(target))
                    {
                        signal.WaitOne(80);
                        continue;
                    }
                    var ok = source.TryDecodeBgra(target, out var pixels, out var w, out var h);
                    if (ok && w > PreviewMaxWidth)
                    {
                        // Keep the alignment preview light: reuse a small ring of
                        // downscaled buffers so playback doesn't allocate an 8MB
                        // frame every tick (GC stutter).
                        pixels = DownscalePooled(pixels, w, h, PreviewMaxWidth, out w, out h);
                    }
                    lock (gate)
                    {
                        processedSerial = serial;
                        if (stopRequested) break;
                        if (ok)
                        {
                            latest = new Frame(pixels, w, h, target, serial);
                            LastDecodeError = null;
                            decodedCount++;
                        }
                        else
                        {
                            LastDecodeError = source.LastError ?? "视频帧解码失败";
                            // Publish the failed request too, so the UI stops waiting on it.
                            if (latest != null) latest = latest with { Serial = serial };
                            else latest = new Frame([], 0, 0, target, serial);
                        }
                    }
                }
            }
            finally
            {
                source.Dispose();
            }
        }
        catch (Exception exception)
        {
            lock (gate)
            {
                OpenError = exception.Message;
            }
        }
    }

    private const int PreviewMaxWidth = 480;

    private byte[] DownscalePooled(byte[] source, int sourceWidth, int sourceHeight, int maxWidth, out int width, out int height)
    {
        width = maxWidth;
        height = Math.Max(1, (int)Math.Round(sourceHeight * (double)maxWidth / sourceWidth));
        var needed = checked(width * height * 4);
        var slot = previewBufferIndex;
        previewBufferIndex = (previewBufferIndex + 1) % previewBuffers.Length;
        var target = previewBuffers[slot];
        if (target == null || target.Length != needed)
        {
            target = new byte[needed];
            previewBuffers[slot] = target;
        }
        for (var y = 0; y < height; y++)
        {
            var sy = (int)((long)y * sourceHeight / height);
            var srcRow = sy * sourceWidth * 4;
            var dstRow = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var sx = (int)((long)x * sourceWidth / width);
                var si = srcRow + sx * 4;
                var di = dstRow + x * 4;
                target[di] = source[si];
                target[di + 1] = source[si + 1];
                target[di + 2] = source[si + 2];
                target[di + 3] = 0xFF;
            }
        }
        return target;
    }

    public void Dispose()
    {
        lock (gate)
        {
            stopRequested = true;
        }
        signal.Set();
        try { thread.Join(1500); } catch { }
        signal.Dispose();
    }
}
