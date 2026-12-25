using System.Diagnostics;
using System.Globalization;
using System.Text;
using LumaChart.Core.IO;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;

namespace LumaChart.Application.Exporting;

public sealed record MorpheusExportRequest(
    ChartDocument Document,
    string LibraryRoot,
    string? SourceChartPath = null);

public sealed record MorpheusExportResult(
    string SongFolderPath,
    string FolderName,
    string Title,
    string Subtitle,
    string AudioPath,
    string CoverPath,
    string NormalChartPath,
    string HardChartPath,
    int ExportedNoteCount,
    int ColumnCount,
    int PlayfieldTrackCount,
    bool AudioConverted,
    bool UsedPlaceholderCover);

/// <summary>
/// Exports a Luma Key-mode chart as a ready MorpheusStudio song folder inside
/// MorpheusStudio's CustomMusicCollection. MorpheusStudio scans that directory
/// and reads its native CSV format, so no MCZ import step is involved.
/// RM, 4KSP and Flavor4K charts are rejected on purpose.
/// </summary>
public static class MorpheusExportService
{
    public const int MaximumColumns = 8;
    public const int NormalRate = 5;
    public const int HardRate = 8;
    private const double MinimumHoldSeconds = 0.08;

    private static readonly string[] Tracks2 = ["D", "E"];
    private static readonly string[] Tracks4 = ["C", "D", "E", "F"];
    private static readonly string[] Tracks6 = ["B", "C", "D", "E", "F", "G"];
    private static readonly string[] Tracks8 = ["A", "B", "C", "D", "E", "F", "G", "H"];

    private const string PlaceholderCoverPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAAUElEQVR42u3PQQkAAAgEsMvhywj2T2cE38JgBZbqeS0CAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICApcFLiSgWwZEQTsAAAAASUVORK5CYII=";

    public static Task<MorpheusExportResult> ExportAsync(
        MorpheusExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Document);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LibraryRoot);
        return Task.Run(() => ExportCore(request, cancellationToken), cancellationToken);
    }

    private static MorpheusExportResult ExportCore(
        MorpheusExportRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = request.Document;
        EnsureKeyModeOnly(document);

        var keyCount = document.KeyCount;
        if (keyCount is < 1 or > MaximumColumns)
        {
            throw new NotSupportedException(
                $"MorpheusStudio 原生曲库支持 2/4/6/8 轨；当前谱面是 {Math.Max(keyCount, 0)}K，请先改为 {MaximumColumns}K 或更低轨数。");
        }

        var libraryRoot = Path.GetFullPath(request.LibraryRoot);
        if (!Directory.Exists(libraryRoot))
            throw new DirectoryNotFoundException($"未找到 MorpheusStudio 曲库目录：{libraryRoot}");

        var sourceRoot = ResolveSourceRoot(request);
        var metadata = document.Metadata;
        var audioReference = ChartResourceReference.SanitizeImported(metadata.AudioFile);
        if (string.IsNullOrWhiteSpace(audioReference) ||
            sourceRoot == null ||
            !ChartResourceReference.TryResolve(audioReference, sourceRoot, out var audioSource))
        {
            throw new FileNotFoundException(
                "未找到谱面引用的音频文件。MorpheusStudio 曲库需要可用的 .mp3 / .wav 音频（其他格式会通过 ffmpeg 转为 MP3）。");
        }

        var coverReference = ChartResourceReference.SanitizeImported(metadata.CoverFile);
        string? coverSource = null;
        if (!string.IsNullOrWhiteSpace(coverReference) && sourceRoot != null)
            ChartResourceReference.TryResolve(coverReference, sourceRoot, out coverSource);

        var title = SanitizeNamePart(metadata.Title, "Luma Song");
        var subtitle = SanitizeNamePart(metadata.Artist, "Unknown Artist");
        var playfieldTrackCount = keyCount <= 2 ? 2 : keyCount <= 4 ? 4 : keyCount <= 6 ? 6 : 8;
        var trackNames = playfieldTrackCount switch
        {
            2 => Tracks2,
            4 => Tracks4,
            6 => Tracks6,
            _ => Tracks8
        };

        var libraryParent = Directory.GetParent(libraryRoot)?.FullName
                            ?? throw new InvalidOperationException("MorpheusStudio 曲库目录没有可用的父目录。");
        var stagingRoot = Path.Combine(libraryParent, ".luma-morpheus-export");
        Directory.CreateDirectory(stagingRoot);
        var stagingFolder = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingFolder);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (audioDestination, audioConverted) = PrepareAudio(
                audioSource,
                stagingFolder,
                title,
                playfieldTrackCount,
                cancellationToken);

            var (coverDestination, usedPlaceholderCover) = PrepareCover(
                coverSource,
                stagingFolder,
                subtitle,
                cancellationToken);

            var csv = BuildCsv(document, trackNames, out var exportedNoteCount, cancellationToken);
            var normalFileName = $"Normal[{NormalRate}].csv";
            var hardFileName = $"Hard[{HardRate}].csv";
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllText(Path.Combine(stagingFolder, normalFileName), csv, utf8);
            File.WriteAllText(Path.Combine(stagingFolder, hardFileName), csv, utf8);

            cancellationToken.ThrowIfCancellationRequested();
            string folderName;
            string finalFolder;
            do
            {
                folderName = "luma-" + Guid.NewGuid().ToString("N")[..8];
                finalFolder = Path.Combine(libraryRoot, folderName);
            } while (Directory.Exists(finalFolder));
            Directory.Move(stagingFolder, finalFolder);

            return new MorpheusExportResult(
                finalFolder,
                folderName,
                title,
                subtitle,
                Path.Combine(finalFolder, Path.GetFileName(audioDestination)),
                Path.Combine(finalFolder, Path.GetFileName(coverDestination)),
                Path.Combine(finalFolder, normalFileName),
                Path.Combine(finalFolder, hardFileName),
                exportedNoteCount,
                keyCount,
                playfieldTrackCount,
                audioConverted,
                usedPlaceholderCover);
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingFolder)) Directory.Delete(stagingFolder, recursive: true);
            }
            catch
            {
                // Keep the original export result; stale staging folders are hidden from the library.
            }
            try
            {
                if (Directory.Exists(stagingRoot) && !Directory.EnumerateFileSystemEntries(stagingRoot).Any())
                    Directory.Delete(stagingRoot);
            }
            catch
            {
                // Best effort cleanup only.
            }
        }
    }

    /// <summary>Throws when the document is not a plain Luma Key-mode chart.</summary>
    public static void EnsureKeyModeOnly(ChartDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var hasLumaExtensions =
            document.IsRmFree ||
            document.IsVivid4Ksp ||
            document.Vivid != null ||
            document.Notes.Any(note => note.IsRmNote || note.VividType.HasValue);
        if (hasLumaExtensions)
        {
            throw new NotSupportedException(
                "导出 Morpheus 仅支持 Luma Key 模式（普通下落式 Key 谱面）；RM、4KSP 与风味 4K 谱面不参与导出。");
        }
    }

    private static string BuildCsv(
        ChartDocument document,
        string[] trackNames,
        out int exportedNoteCount,
        CancellationToken cancellationToken)
    {
        var keyCount = document.KeyCount;
        var timingMap = new TimingMap(document.Timing);
        var timingEvents = GetTimingRows(document.Timing);
        if (timingEvents.Count == 0)
            throw new InvalidOperationException("谱面缺少有效的 BPM 时间点，无法写入 MorpheusStudio 谱面。");

        var builder = new StringBuilder();
        builder.Append("NoteTrackName,NoteTime,IsRelease,NoteCategory\n");
        foreach (var timing in timingEvents)
        {
            var seconds = timingMap.BeatToMilliseconds(timing.Beat) / 1000d;
            var bpm = timing.Bpm!.Value;
            var interval = 60d / bpm / 8d;
            var offset = ((seconds % interval) + interval) % interval;
            builder.Append("#BPM,")
                .Append(seconds.ToString("F4", CultureInfo.InvariantCulture))
                .Append(",false,")
                .Append(bpm.ToString("F4", CultureInfo.InvariantCulture))
                .Append('|')
                .Append(offset.ToString("F4", CultureInfo.InvariantCulture))
                .Append('\n');
        }

        var events = new List<(double Time, bool IsRelease, string Track)>();
        var noteCount = 0;
        foreach (var note in document.Notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (note.IsDraft) continue;
            if (note.Lane < 0 || note.Lane >= keyCount)
                throw new InvalidOperationException($"谱面包含越界轨道：lane {note.Lane}，当前为 {keyCount}K。");
            if (note.Beat.Value < 0)
                throw new InvalidOperationException("谱面包含负数拍位置，无法写入 MorpheusStudio 谱面。");

            var track = trackNames[note.Lane];
            var startSeconds = timingMap.BeatToMilliseconds(note.Beat) / 1000d;
            events.Add((startSeconds, false, track));
            noteCount++;
            if (note.EndBeat is { } endBeat)
            {
                var endSeconds = timingMap.BeatToMilliseconds(endBeat) / 1000d;
                if (endSeconds - startSeconds > MinimumHoldSeconds + 1e-9)
                    events.Add((endSeconds, true, track));
            }
        }

        if (noteCount == 0)
            throw new InvalidOperationException("当前 Luma Key 谱面没有可导出的音符。");

        // At an identical timestamp, release first so a following press on the same
        // track starts a new hold chain instead of closing that new press.
        foreach (var item in events
                     .OrderBy(entry => entry.Time)
                     .ThenBy(entry => entry.IsRelease ? 0 : 1)
                     .ThenBy(entry => entry.Track, StringComparer.Ordinal))
        {
            builder.Append(item.Track)
                .Append(',')
                .Append(item.Time.ToString("F4", CultureInfo.InvariantCulture))
                .Append(',')
                .Append(item.IsRelease ? "True" : "False")
                .Append(",Other\n");
        }

        exportedNoteCount = noteCount;
        return builder.ToString();
    }

    private static List<TimingEvent> GetTimingRows(IReadOnlyList<TimingEvent> timing)
    {
        var valid = timing
            .Select((item, index) => (item, index))
            .Where(entry => entry.item.Bpm is > 0 && double.IsFinite(entry.item.Bpm.Value) &&
                            entry.item.Beat.Value >= 0)
            .OrderBy(entry => entry.item.Beat)
            .ThenBy(entry => entry.index)
            .Select(entry => entry.item)
            .ToList();
        var unique = new List<TimingEvent>();
        foreach (var item in valid)
        {
            if (unique.Count > 0 && unique[^1].Beat.CompareTo(item.Beat) == 0)
                unique[^1] = item;
            else
                unique.Add(item);
        }
        if (unique.Count == 0) return unique;

        var rows = new List<TimingEvent>(unique.Count + 1);
        if (unique[0].Beat.Value > 1e-9)
        {
            rows.Add(new TimingEvent
            {
                Beat = BeatPosition.Zero,
                Bpm = unique[0].Bpm,
                Delay = 0
            });
        }
        rows.AddRange(unique);
        return rows;
    }

    private static (string Destination, bool Converted) PrepareAudio(
        string sourceFile,
        string stagingFolder,
        string title,
        int trackCount,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(sourceFile).ToLowerInvariant();
        if (extension is ".mp3" or ".wav")
        {
            var destination = Path.Combine(stagingFolder, $"{title}[{trackCount}]{extension}");
            File.Copy(sourceFile, destination, overwrite: true);
            return (destination, false);
        }

        var ffmpeg = VideoAlignmentService.FindFfmpeg()
                     ?? throw new InvalidOperationException("未找到 tools/ffmpeg.exe，无法把源音频转为 MorpheusStudio 可识别的 MP3。");
        var mp3Destination = Path.Combine(stagingFolder, $"{title}[{trackCount}].mp3");
        RunFfmpeg(ffmpeg, [
            "-y", "-hide_banner", "-loglevel", "error",
            "-i", sourceFile,
            "-vn", "-map_metadata", "-1",
            "-c:a", "libmp3lame", "-q:a", "2",
            mp3Destination
        ], cancellationToken);
        if (!File.Exists(mp3Destination) || new FileInfo(mp3Destination).Length == 0)
            throw new InvalidOperationException("源音频转 MP3 失败，未生成可用音频文件。");
        return (mp3Destination, true);
    }

    private static (string Destination, bool UsedPlaceholder) PrepareCover(
        string? sourceFile,
        string stagingFolder,
        string subtitle,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(sourceFile) && File.Exists(sourceFile))
        {
            var extension = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (extension is ".jpg" or ".jpeg" or ".png")
            {
                var copy = Path.Combine(stagingFolder, subtitle + extension);
                try
                {
                    File.Copy(sourceFile, copy, overwrite: true);
                    return (copy, false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Fall through to placeholder.
                }
            }
            else
            {
                var ffmpeg = VideoAlignmentService.FindFfmpeg();
                if (ffmpeg != null)
                {
                    var converted = Path.Combine(stagingFolder, subtitle + ".jpg");
                    try
                    {
                        RunFfmpeg(ffmpeg, [
                            "-y", "-hide_banner", "-loglevel", "error",
                            "-i", sourceFile,
                            "-frames:v", "1", "-q:v", "2",
                            converted
                        ], cancellationToken);
                        if (File.Exists(converted) && new FileInfo(converted).Length > 0)
                            return (converted, false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Fall through to placeholder.
                    }
                }
            }
        }

        var placeholder = Path.Combine(stagingFolder, subtitle + ".png");
        File.WriteAllBytes(placeholder, Convert.FromBase64String(PlaceholderCoverPngBase64));
        return (placeholder, true);
    }

    private static void RunFfmpeg(
        string ffmpeg,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("无法启动 ffmpeg。");
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var detail = error.Length > 400 ? error[^400..] : error;
            throw new InvalidOperationException($"ffmpeg 转码失败（退出码 {process.ExitCode}）：{detail}");
        }
    }

    private static string SanitizeNamePart(string? value, string fallback)
    {
        var text = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        var invalid = Path.GetInvalidFileNameChars().Concat(['[', ']', '\\', '/', ':']).ToHashSet();
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character == '[' || character == ']' || character == '\\' || character == '/' ||
                char.IsControl(character) || invalid.Contains(character))
            {
                if (builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
                continue;
            }
            builder.Append(character);
        }
        var cleaned = string.Join(' ', builder.ToString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Trim(' ', '.');
        if (cleaned.Length > 80) cleaned = cleaned[..80].Trim(' ', '.');
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    private static string? ResolveSourceRoot(MorpheusExportRequest request)
    {
        var sourcePath = !string.IsNullOrWhiteSpace(request.SourceChartPath)
            ? request.SourceChartPath
            : request.Document.FilePath;
        if (string.IsNullOrWhiteSpace(sourcePath)) return null;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            return !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)
                ? directory
                : null;
        }
        catch
        {
            return null;
        }
    }
}
