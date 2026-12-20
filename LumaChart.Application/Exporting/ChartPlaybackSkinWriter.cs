using System.Text.Json.Nodes;
using LumaChart.Core.IO;
using LumaChart.Core.Models;

namespace LumaChart.Application.Exporting;

/// <summary>
/// Export-time guarantee for MalodyV background video:
/// MalodyV's SkinRuntimeVideo starts the video file at 0ms and ignores
/// meta._luma_video_offset, and its Skin.LoadASM only reads "info.asm" while
/// Skin.Setup also needs "info.json". Whenever a chart with a background video
/// is exported, this helper bakes the offset into luma_aligned_video.mp4 (using
/// the bundled tools/ffmpeg.exe), writes info.asm + info.json into the chart
/// folder, and points metadata at them so every exported package/folder plays
/// the aligned video.
/// </summary>
public static class ChartPlaybackSkinWriter
{
    public static async Task ApplyExportAsync(ChartDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var video = (document.Metadata.VideoFile ?? string.Empty).Trim();
        var filePath = document.FilePath;
        if (string.IsNullOrWhiteSpace(video) || string.IsNullOrWhiteSpace(filePath)) return;
        var chartDir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (string.IsNullOrWhiteSpace(chartDir)) return;
        var source = Path.Combine(chartDir, video);
        if (!File.Exists(source)) return;

        var aligned = string.Empty;
        var offset = document.Metadata.VideoOffsetMs;
        if (double.IsFinite(offset) && Math.Abs(offset) >= 0.5)
        {
            var result = await VideoAlignmentService.EnsureAlignedAsync(chartDir, video, offset, cancellationToken)
                .ConfigureAwait(false);
            if (result.FileName != null) aligned = result.FileName;
        }
        var effectiveVideo = aligned.Length > 0 ? aligned : video;

        var layers = new List<UisLayerSpec>();
        if (!string.IsNullOrWhiteSpace(document.Metadata.StoryboardFile))
        {
            var storyboardPath = Path.Combine(chartDir, document.Metadata.StoryboardFile);
            if (File.Exists(storyboardPath))
            {
                try
                {
                    var script = await File.ReadAllTextAsync(storyboardPath, cancellationToken).ConfigureAwait(false);
                    if (UisStoryboard.TryParseSimpleLayers(script, out var parsed, out _))
                        layers.AddRange(parsed);
                }
                catch (IOException) { }
                catch (OperationCanceledException) { throw; }
            }
        }

        var skinBytes = MalodySkinFile.Build(
            layers,
            document.Metadata.Creator,
            (string.IsNullOrWhiteSpace(document.Metadata.Title) ? "LumaChart" : document.Metadata.Title) + " Playback",
            effectiveVideo);
        foreach (var name in new[] { "info.asm", "info.json" })
        {
            var existing = Path.Combine(chartDir, name);
            var backup = existing + ".luma-backup";
            if (File.Exists(existing) && !File.Exists(backup))
            {
                try { File.Copy(existing, backup); } catch (IOException) { }
            }
        }
        await File.WriteAllBytesAsync(Path.Combine(chartDir, "info.asm"), skinBytes, cancellationToken)
            .ConfigureAwait(false);
        var skinInfo = new JsonObject
        {
            ["title"] = string.IsNullOrWhiteSpace(document.Metadata.Title) ? "LumaChart Playback" : document.Metadata.Title,
            ["desc"] = "LumaChart playback skin (storyboard + video, offset baked)",
            ["cover"] = "",
            ["creator"] = string.IsNullOrWhiteSpace(document.Metadata.Creator) ? "wildcanyon" : document.Metadata.Creator,
            ["version"] = 0,
            ["mode"] = 0,
            ["key"] = 4,
            ["feature"] = 2,
            ["skinid"] = 0,
            ["updatedTime"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["special"] = null
        };
        await File.WriteAllTextAsync(Path.Combine(chartDir, "info.json"), skinInfo.ToJsonString(), cancellationToken)
            .ConfigureAwait(false);
        document.Metadata.StoryboardSkinFile = "info.asm";
        document.Metadata.PlaybackVideoFile = aligned;
    }
}
