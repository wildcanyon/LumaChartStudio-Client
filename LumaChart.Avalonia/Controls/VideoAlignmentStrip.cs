using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// Visual alignment ruler for the video-sync dialog:
/// top = chart beat ruler (from the chart's TimingMap), bottom = the video
/// bar placed on the audio/chart axis (video start = -OffsetMs). Dragging the
/// video bar horizontally changes the video offset directly; the green line
/// marks the chosen audio baseline A, the accent line marks the redline/playhead.
/// </summary>
public sealed class VideoAlignmentStrip : Control
{
    private static readonly IBrush Background = new SolidColorBrush(Color.Parse("#121619"));
    private static readonly IBrush Stroke = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#D7DDE2"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#87949A"));
    private static readonly IBrush VideoFill = new SolidColorBrush(Color.Parse("#3379B8BD"));
    private static readonly IBrush VideoStroke = new SolidColorBrush(Color.Parse("#79B8BD"));
    private static readonly IBrush BaselineBrush = new SolidColorBrush(Color.Parse("#8FC4A5"));
    private static readonly IBrush PlayheadBrush = new SolidColorBrush(Color.Parse("#D39A88"));

    private bool dragging;
    private double dragStartX;
    private double dragStartOffsetMs;

    public double TotalMs { get; set; } = 60000;
    public double VideoDurationMs { get; set; } = 60000;
    public double OffsetMs { get; set; }
    public double AudioMs { get; set; }
    public double PlayheadMs { get; set; }
    public Func<double, double>? BeatToMs { get; set; }
    public Func<double, double>? MsToBeat { get; set; }
    public event Action<double>? OffsetDragged;
    /// <summary>Raised once when a drag finishes so callers commit one undoable edit instead of one per tick.</summary>
    public event Action<double>? OffsetDragCompleted;

    public VideoAlignmentStrip()
    {
        Height = 96;
        ClipToBounds = true;
        AutomationProperties.SetAutomationId(this, "VideoSync.Strip");
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    private double XOf(double ms)
    {
        var total = Math.Max(1, TotalMs);
        return Math.Clamp(ms / total, -0.2, 1.2) * Bounds.Width;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 8 || h < 8) return;
        context.DrawRectangle(Background, new Pen(Stroke, 1), new Rect(0.5, 0.5, w - 1, h - 1), 4, 4);
        var rulerBottom = 30.0;
        // Beat ruler.
        var total = Math.Max(1, TotalMs);
        var beatToMs = BeatToMs;
        if (beatToMs != null)
        {
            // Pick a label interval wide enough that beat numbers never overlap,
            // no matter how long the song is or how fast the BPM is.
            var pxPerBeat = 1.0;
            try
            {
                var ms0 = beatToMs(0);
                var ms1 = beatToMs(1);
                if (double.IsFinite(ms1 - ms0) && ms1 > ms0) pxPerBeat = (ms1 - ms0) / total * w;
            }
            catch { pxPerBeat = 1; }
            var labelStep = 4;
            while (labelStep * Math.Max(0.01, pxPerBeat) < 56) labelStep *= 2;
            var drawMinor = pxPerBeat >= 5;
            var lastBeat = 0;
            for (var beat = 0; beat < 4000; beat++)
            {
                double ms;
                try { ms = beatToMs(beat); } catch { break; }
                if (!double.IsFinite(ms) || ms > total) break;
                lastBeat = beat;
                var x = ms / total * w;
                var major = beat % labelStep == 0;
                if (!major && !drawMinor) continue;
                if (!major && (beat % Math.Max(1, labelStep / 4) != 0) && pxPerBeat < 14) continue;
                context.DrawLine(new Pen(major ? Stroke : new SolidColorBrush(Color.Parse("#2A3237")), major ? 1.1 : 0.8),
                    new Point(x, major ? 6 : 16), new Point(x, rulerBottom));
                if (major)
                {
                    var label = new FormattedText((beat + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9.5, Muted);
                    context.DrawText(label, new Point(x + 2, 2));
                }
                if (lastBeat > 3900) break;
            }
        }
        // Video bar: video time 0 corresponds to audio time -offset.
        var videoStartAudio = -OffsetMs;
        var videoEndAudio = -OffsetMs + Math.Max(1, VideoDurationMs);
        var x1 = XOf(videoStartAudio);
        var x2 = XOf(videoEndAudio);
        var barTop = 38.0;
        var barHeight = 34.0;
        if (x2 > 0 && x1 < w)
        {
            var left = Math.Max(0, x1);
            var right = Math.Min(w, x2);
            var rect = new Rect(left, barTop, Math.Max(2, right - left), barHeight);
            context.DrawRectangle(VideoFill, new Pen(VideoStroke, 1.4), rect, 3, 3);
            var label = new FormattedText("视频轴：按住左右拖动 = 改偏移（左移提前 / 右移延后）",
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 10.5, TextBrush);
            if (rect.Width > 90)
                using (context.PushClip(rect)) context.DrawText(label, new Point(rect.X + 6, barTop + 9));
            if (x1 >= 0 && x1 <= w)
                context.DrawLine(new Pen(PlayheadBrush, 2), new Point(x1, barTop), new Point(x1, barTop + barHeight));
            if (x2 >= 0 && x2 <= w)
                context.DrawLine(new Pen(PlayheadBrush, 2), new Point(x2, barTop), new Point(x2, barTop + barHeight));
        }
        // Baseline A (green) and playing/redline position (accent).
        var baseX = XOf(AudioMs);
        context.DrawLine(new Pen(BaselineBrush, 1.6), new Point(baseX, 26), new Point(baseX, h - 2));
        var baseLabel = new FormattedText("A 基准", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 10, BaselineBrush);
        if (baseX + baseLabel.Width + 4 < w) context.DrawText(baseLabel, new Point(baseX + 3, barTop + barHeight - 14));
        var playX = XOf(PlayheadMs);
        context.DrawLine(new Pen(PlayheadBrush, 1.2), new Point(playX, 26), new Point(playX, h - 2));
        var hint = new FormattedText("上方 = 谱面拍网格（数字为小节首拍），下方 = 视频条",
            CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 9.5, Muted);
        context.DrawText(hint, new Point(6, h - 17));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        dragging = true;
        dragStartX = e.GetPosition(this).X;
        dragStartOffsetMs = OffsetMs;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!dragging) return;
        var total = Math.Max(1, TotalMs);
        var dx = e.GetPosition(this).X - dragStartX;
        var deltaMs = dx / Math.Max(1, Bounds.Width) * total;
        var next = Math.Clamp(Math.Round(dragStartOffsetMs - deltaMs), -600_000, 600_000);
        if (Math.Abs(next - OffsetMs) < 0.01) return;
        OffsetMs = next;
        InvalidateVisual();
        OffsetDragged?.Invoke(next);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!dragging) return;
        dragging = false;
        e.Pointer.Capture(null);
        OffsetDragCompleted?.Invoke(OffsetMs);
        e.Handled = true;
    }
}
