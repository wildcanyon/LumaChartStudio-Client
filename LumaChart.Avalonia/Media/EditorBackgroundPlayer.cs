using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LumaChart.Avalonia.Controls;

namespace LumaChart.Avalonia.Media;

/// <summary>
/// Editor background media layer driven by the CHART clock (CurrentBeat/TimingMap),
/// not by an independent wall clock. When the chart pauses the video/GIF freezes on
/// the frame at the current playhead; when playback resumes the media follows the
/// same clock, so it cannot play while paused or run progressively faster.
/// </summary>
internal sealed class EditorBackgroundPlayer : IDisposable
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".webm", ".mov", ".m4v", ".ogv" };
    private static readonly HashSet<string> AnimatedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".gif", ".webp" };

    private AsyncVideoFrameDecoder? videoDecoder;
    private VividMediaEntry? animatedEntry;
    private IReadOnlyList<VividMediaFrame>? gifFrames;
    private Bitmap? staticBitmap;
    private Bitmap? videoBitmap;
    private long lastFrameSerial;
    private double lastRequestedMediaMs = double.NaN;
    private double chartMs;
    private bool frameRequested;

    public string Path { get; private set; } = "";
    public bool HasMedia => !string.IsNullOrWhiteSpace(Path);
    public bool IsVideo => videoDecoder != null;
    public int OpacityPercent { get; set; } = 100;
    public int BrightnessPercent { get; set; } = 100;
    public string TintColor { get; set; } = "#4C8DFF";
    public int TintPercent { get; set; }
    public bool Loop { get; set; } = true;
    /// <summary>When false the background media is frozen at its current frame even if the chart plays.</summary>
    public bool Playing { get; set; } = true;
    public double OffsetMs { get; set; }
    public double DurationMs { get; private set; }
    public string? Error { get; private set; }

    // Polling is only needed for video frames; GIF selection is computed synchronously.
    public bool NeedsAnimation => HasMedia && videoDecoder != null;

    public void Load(string? path, bool playing, bool loop, double offsetMs,
        int opacityPercent, int brightnessPercent, string tintColor, int tintPercent)
    {
        ReleaseMedia();
        Path = path ?? "";
        Playing = playing;
        Loop = loop;
        OffsetMs = double.IsFinite(offsetMs) ? offsetMs : 0;
        OpacityPercent = Math.Clamp(opacityPercent, 0, 100);
        BrightnessPercent = Math.Clamp(brightnessPercent, 0, 200);
        TintColor = tintColor;
        TintPercent = Math.Clamp(tintPercent, 0, 100);
        Error = null;
        DurationMs = 0;
        chartMs = 0;
        if (!HasMedia) return;
        try
        {
            if (!File.Exists(Path))
            {
                Error = "未找到背景媒体文件：" + System.IO.Path.GetFileName(Path);
                return;
            }
            var extension = System.IO.Path.GetExtension(Path);
            if (VideoExtensions.Contains(extension))
            {
                videoDecoder = new AsyncVideoFrameDecoder(Path, 1280);
            }
            else if (AnimatedExtensions.Contains(extension))
            {
                var bytes = File.ReadAllBytes(Path);
                animatedEntry = VividMediaCache.Get(Convert.ToBase64String(bytes));
                if (animatedEntry != null)
                {
                    gifFrames = animatedEntry.Frames;
                    DurationMs = gifFrames.Sum(frame => (double)frame.DurationMs);
                }
                if (gifFrames is not { Count: > 0 })
                {
                    using var stream = File.OpenRead(Path);
                    staticBitmap = new Bitmap(stream);
                }
            }
            else
            {
                using var stream = File.OpenRead(Path);
                staticBitmap = Bitmap.DecodeToWidth(stream, 1920, BitmapInterpolationMode.HighQuality);
            }
        }
        catch (Exception exception)
        {
            Error = exception.Message;
        }
    }

    public void SetPlaying(bool playing) => Playing = playing;

    public void SetLoop(bool loop) => Loop = loop;

    public void SetOffsetMs(double offsetMs)
    {
        if (!double.IsFinite(offsetMs)) return;
        OffsetMs = offsetMs;
        lastRequestedMediaMs = double.NaN;
    }

    /// <summary>
    /// Supplies the current chart playhead position in milliseconds (beats mapped
    /// through TimingMap). Only this clock moves the media while Playing is true.
    /// </summary>
    public void SetChartTimeMs(double ms)
    {
        if (!Playing) return;
        if (!double.IsFinite(ms)) return;
        chartMs = Math.Max(0, ms);
    }

    public void Tick()
    {
        if (!HasMedia || videoDecoder == null) return;
        PollVideoFrame();
    }

    private double EffectiveMediaMs()
    {
        var duration = videoDecoder is { IsReady: true } ? videoDecoder.DurationMs : DurationMs;
        var t = chartMs + OffsetMs;
        if (duration > 1)
        {
            if (Loop) t = ((t % duration) + duration) % duration;
            else t = Math.Clamp(t, 0, Math.Max(0, duration - 1));
        }
        return Math.Max(0, t);
    }

    private void PollVideoFrame()
    {
        var decoder = videoDecoder;
        if (decoder == null) return;
        if (!decoder.IsReady)
        {
            if (!frameRequested)
            {
                decoder.RequestFrame(EffectiveMediaMs());
                frameRequested = true;
            }
            return;
        }
        DurationMs = decoder.DurationMs;
        var mediaMs = EffectiveMediaMs();
        if (!frameRequested || double.IsNaN(lastRequestedMediaMs) || Math.Abs(mediaMs - lastRequestedMediaMs) > 0.5)
        {
            lastRequestedMediaMs = mediaMs;
            decoder.RequestFrame(mediaMs);
            frameRequested = true;
        }
        if (decoder.TryTakeLatest(ref lastFrameSerial, out var frame) && frame is { Width: > 0, Height: > 0 })
            ReplaceVideoBitmap(frame);
    }

    private void ReplaceVideoBitmap(AsyncVideoFrameDecoder.Frame frame)
    {
        try
        {
            var pixelWidth = frame.Width;
            var pixelHeight = frame.Height;
            var expected = pixelWidth * pixelHeight * 4;
            if (frame.Pixels.Length < expected) return;
            var next = new WriteableBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var locked = next.Lock())
            {
                var rowBytes = pixelWidth * 4;
                for (var y = 0; y < pixelHeight; y++)
                {
                    var destination = IntPtr.Add(locked.Address, y * locked.RowBytes);
                    Marshal.Copy(frame.Pixels, y * rowBytes, destination, rowBytes);
                }
            }
            var previous = videoBitmap;
            videoBitmap = next;
            previous?.Dispose();
        }
        catch
        {
            // Keep the last good frame; the next decoded frame will retry.
        }
    }

    /// <summary>The frame for the current chart playhead, or null when nothing is loaded yet.</summary>
    public Bitmap? CurrentFrame()
    {
        if (!HasMedia) return null;
        if (videoDecoder != null)
        {
            PollVideoFrame();
            return videoBitmap;
        }
        if (gifFrames is { Count: > 0 })
        {
            var duration = Math.Max(1, DurationMs);
            var t = EffectiveMediaMs() % duration;
            foreach (var frame in gifFrames)
            {
                if (t < frame.DurationMs) return frame.Bitmap;
                t -= frame.DurationMs;
            }
            return gifFrames[^1].Bitmap;
        }
        return staticBitmap;
    }

    private void ReleaseMedia()
    {
        videoDecoder?.Dispose();
        videoDecoder = null;
        staticBitmap?.Dispose();
        staticBitmap = null;
        videoBitmap?.Dispose();
        videoBitmap = null;
        animatedEntry = null;
        gifFrames = null;
        DurationMs = 0;
        lastFrameSerial = 0;
        lastRequestedMediaMs = double.NaN;
        frameRequested = false;
    }

    public void Dispose() => ReleaseMedia();
}
