using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace LumaChart.Application.Exporting;

/// <summary>
/// Renders a MalodyV-playable copy of the background video that already has
/// the Luma alignment offset baked in (videoTime = audioTime + offset):
///   offset &gt; 0  → trim the first offset ms from the video;
///   offset &lt; 0  → pad that many ms of black at the start (delay start);
///   offset = 0   → the original file is used unchanged.
/// MalodyV's SkinRuntimeVideo starts the file at chart time 0 and ignores
/// meta._luma_video_offset, so baking the offset into the file is what makes
/// the in-game video match the chart. Uses the bundled tools/ffmpeg.exe.
/// </summary>
public static class VideoAlignmentService
{
    public const string AlignedFileName = "luma_aligned_video.mp4";
    public const string SkinFileName = "info.asm";
    public const string SkinInfoFileName = "info.json";
    private const string StampFileName = "luma_aligned_video.json";

    /// <summary>
    /// Canonical names for generated playback assets that MalodyV/Luma resolve
    /// by fixed name. Also heals collision suffixes from older builds
    /// (info_2.asm, info_3.json, luma_aligned_video_2.mp4, ...).
    /// </summary>
    public static string? CanonicalPlaybackAssetName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (fileName.Equals(SkinFileName, StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals(SkinInfoFileName, StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals(AlignedFileName, StringComparison.OrdinalIgnoreCase))
            return fileName.ToLowerInvariant();
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var underscore = stem.LastIndexOf('_');
        if (underscore <= 0 || underscore == stem.Length - 1) return null;
        var suffix = stem[(underscore + 1)..];
        if (!suffix.All(char.IsDigit)) return null;
        var baseName = stem[..underscore];
        if (extension.Equals(".asm", StringComparison.OrdinalIgnoreCase) &&
            baseName.Equals("info", StringComparison.OrdinalIgnoreCase)) return SkinFileName;
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
            baseName.Equals("info", StringComparison.OrdinalIgnoreCase)) return SkinInfoFileName;
        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
            baseName.Equals("luma_aligned_video", StringComparison.OrdinalIgnoreCase)) return AlignedFileName;
        return null;
    }

    private sealed class AlignmentStamp
    {
        public string Source { get; set; } = "";
        public double OffsetMs { get; set; }
        public long SourceLength { get; set; }
        public long SourceWriteTicks { get; set; }
    }

    public static string? FindFfmpeg()
    {
        var candidates = new List<string>();
        var baseDir = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(baseDir, "tools", "ffmpeg.exe"));
        candidates.Add(Path.Combine(baseDir, "ffmpeg.exe"));
        var parent = Directory.GetParent(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.FullName;
        if (!string.IsNullOrWhiteSpace(parent)) candidates.Add(Path.Combine(parent, "tools", "ffmpeg.exe"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaChart Studio", "tools", "ffmpeg.exe"));
        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return candidate;
        try
        {
            using var probe = Process.Start(new ProcessStartInfo
            {
                FileName = "where.exe", Arguments = "ffmpeg",
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            });
            if (probe != null)
            {
                var line = probe.StandardOutput.ReadLine();
                probe.WaitForExit(2000);
                if (!string.IsNullOrWhiteSpace(line) && File.Exists(line.Trim())) return line.Trim();
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Ensures <c>luma_aligned_video.mp4</c> in <paramref name="chartDirectory"/>
    /// matches source+offset. Returns the file name (relative to the chart dir)
    /// on success, or null with an error message.
    /// </summary>
    public static async Task<(string? FileName, string? Error)> EnsureAlignedAsync(
        string chartDirectory, string sourceVideoFile, double offsetMs, CancellationToken cancellationToken = default)
    {
        var source = Path.GetFullPath(Path.Combine(chartDirectory, sourceVideoFile));
        if (!File.Exists(source)) return (null, "找不到视频文件：" + sourceVideoFile);
        var offset = Math.Abs(offsetMs) < 0.5 ? 0 : Math.Clamp(offsetMs, -600_000, 600_000);
        if (offset == 0) return (null, null);
        var ffmpeg = FindFfmpeg();
        if (ffmpeg == null)
            return (null, "未找到 tools/ffmpeg.exe（请把它放到 LumaChart 目录的 tools 子目录）");
        var output = Path.Combine(chartDirectory, AlignedFileName);
        var stampPath = Path.Combine(chartDirectory, StampFileName);
        try
        {
            var info = new FileInfo(source);
            if (File.Exists(output) && File.Exists(stampPath))
            {
                var stamp = JsonSerializer.Deserialize<AlignmentStamp>(await File.ReadAllTextAsync(stampPath, cancellationToken));
                if (stamp != null &&
                    string.Equals(stamp.Source, sourceVideoFile, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(stamp.OffsetMs - offset) < 0.5 &&
                    stamp.SourceLength == info.Length &&
                    stamp.SourceWriteTicks == info.LastWriteTimeUtc.Ticks &&
                    new FileInfo(output).Length > 1024)
                    return (AlignedFileName, null);
            }

            var seconds = Math.Abs(offset) / 1000.0;
            var secText = seconds.ToString("0.######", CultureInfo.InvariantCulture);
            // H.264/yuv420p + faststart keeps the result seekable and broadly
            // compatible with MalodyV's Unity VideoPlayer. Audio is dropped so
            // the chart music (played by MalodyV) is not doubled.
            string arguments;
            if (offset > 0)
                arguments = $"-y -hide_banner -loglevel error -ss {secText} -i \"{source}\" -an -sn -dn -c:v libx264 -preset veryfast -crf 22 -pix_fmt yuv420p -movflags +faststart \"{output}\"";
            else
                arguments = $"-y -hide_banner -loglevel error -i \"{source}\" -vf \"tpad=start_duration={secText}:start_mode=add:color=black\" -an -sn -dn -c:v libx264 -preset veryfast -crf 22 -pix_fmt yuv420p -movflags +faststart \"{output}\"";
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 ffmpeg");
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (null, "生成对齐视频超时");
            }
            var stderr = (await stderrTask).Trim();
            var exitCode = process.ExitCode;
            if (exitCode != 0 || !File.Exists(output) || new FileInfo(output).Length <= 1024)
                return (null, "ffmpeg 生成对齐视频失败（退出码 " + exitCode + "）：" + (stderr.Length > 300 ? stderr[^300..] : stderr));
            var newStamp = new AlignmentStamp
            {
                Source = sourceVideoFile,
                OffsetMs = offset,
                SourceLength = info.Length,
                SourceWriteTicks = info.LastWriteTimeUtc.Ticks
            };
            await File.WriteAllTextAsync(stampPath, JsonSerializer.Serialize(newStamp), cancellationToken);
            return (AlignedFileName, null);
        }
        catch (OperationCanceledException) { return (null, "生成对齐视频已取消"); }
        catch (Exception exception) { return (null, exception.Message); }
    }
}
