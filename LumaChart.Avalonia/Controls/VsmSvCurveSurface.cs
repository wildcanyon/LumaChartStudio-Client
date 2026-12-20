using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// 4KSPSV curve strip: horizontal axis = chart beats (0-based, same numbers as the
/// .vsm), vertical axis = scroll velocity (1× is the dashed baseline). The curve is
/// sampled from the chart's real velocity modifiers so tween shape and holds are
/// visible at a glance; the selected segment is highlighted and clicking sets the
/// SV start beat.
/// </summary>
public sealed class VsmSvCurveSurface : Control
{
    private static readonly IBrush Bg = new SolidColorBrush(Color.Parse("#101315"));
    private static readonly IBrush GridPenBrush = new SolidColorBrush(Color.Parse("#263034"));
    private static readonly IBrush CurveBrush = new SolidColorBrush(Color.Parse("#79C6C9"));
    private static readonly IBrush FillBrush = new SolidColorBrush(Color.FromArgb(70, 121, 198, 201));
    private static readonly IBrush SelBrush = new SolidColorBrush(Color.FromArgb(60, 240, 198, 116));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8A979A"));
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#DCE2E6"));
    private static readonly IPen BaselinePen = new Pen(new SolidColorBrush(Color.Parse("#5E6F72")), 1, new DashStyle([3, 3], 0));
    private static readonly IBrush RedLine = new SolidColorBrush(Color.Parse("#F07A7A"));

    private (double Beat, double Value)[] samples = [];
    private double maxBeat = 1;
    private double currentBeat;
    private double selectionStartBeat = double.NaN;
    private double selectionEndBeat = double.NaN;
    private string emptyHint = "没有 SV 数据（全部为 1×）";

    public event Action<double>? BeatClicked;

    public VsmSvCurveSurface()
    {
        ClipToBounds = true;
        MinHeight = 96;
        Height = 122;
        Focusable = false;
    }

    public void SetCurve(IReadOnlyList<(double Beat, double Value)>? points, double maxBeatValue,
        double currentBeatValue, double? selectionStart = null, double? selectionEnd = null, string? hint = null)
    {
        samples = points == null ? [] : points.ToArray();
        maxBeat = double.IsFinite(maxBeatValue) && maxBeatValue > 0.01 ? maxBeatValue : 1;
        currentBeat = double.IsFinite(currentBeatValue) ? currentBeatValue : 0;
        selectionStartBeat = selectionStart ?? double.NaN;
        selectionEndBeat = selectionEnd ?? double.NaN;
        if (!string.IsNullOrWhiteSpace(hint)) emptyHint = hint;
        InvalidateVisual();
    }

    public void SetCurrentBeat(double beat)
    {
        if (!double.IsFinite(beat)) return;
        currentBeat = beat;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Bounds.Width < 40 || maxBeat <= 0) return;
        var x = e.GetPosition(this).X;
        const double padLeft = 30;
        const double padRight = 8;
        var plotWidth = Math.Max(1, Bounds.Width - padLeft - padRight);
        var t = Math.Clamp((x - padLeft) / plotWidth, 0, 1);
        BeatClicked?.Invoke(t * maxBeat);
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 40 || height < 30) return;
        context.FillRectangle(Bg, new Rect(0, 0, width, height));

        const double padLeft = 30;
        const double padRight = 8;
        const double padTop = 10;
        const double padBottom = 14;
        var plotLeft = padLeft;
        var plotRight = Math.Max(plotLeft + 10, width - padRight);
        var plotWidth = plotRight - plotLeft;
        var plotTop = padTop;
        var plotBottom = Math.Max(plotTop + 10, height - padBottom);
        var plotHeight = plotBottom - plotTop;

        var min = 0d;
        var max = 2d;
        foreach (var (_, value) in samples)
        {
            if (!double.IsFinite(value)) continue;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        min = Math.Clamp(min, -4, 0);
        max = Math.Clamp(Math.Max(max, 1.6), 1.6, 12);
        var range = Math.Max(1e-6, max - min);
        double X(double beat) => plotLeft + Math.Clamp(beat / Math.Max(1e-6, maxBeat), 0, 1) * plotWidth;
        double Y(double value) => plotBottom - (Math.Clamp(value, min, max) - min) / range * plotHeight;
        var baseline = Y(1);

        for (var i = 0; i <= 3; i++)
        {
            var y = plotTop + plotHeight * i / 3.0;
            context.DrawLine(new Pen(GridPenBrush, 1), new Point(plotLeft, y), new Point(plotRight, y));
        }
        for (var i = 0; i <= 4; i++)
        {
            var x = plotLeft + plotWidth * i / 4.0;
            context.DrawLine(new Pen(GridPenBrush, 1), new Point(x, plotTop), new Point(x, plotBottom));
        }

        if (samples.Length < 2)
        {
            DrawText(context, emptyHint, new Point(8, height / 2 - 7), 10.5, Muted);
            context.DrawLine(BaselinePen, new Point(plotLeft, baseline), new Point(plotRight, baseline));
            DrawText(context, "1×", new Point(4, baseline - 7), 9.5, Muted);
            return;
        }

        if (double.IsFinite(selectionStartBeat) && double.IsFinite(selectionEndBeat))
        {
            var x0 = X(Math.Min(selectionStartBeat, selectionEndBeat));
            var x1 = X(Math.Max(selectionStartBeat, selectionEndBeat));
            if (x1 - x0 < 2) x1 = x0 + 2;
            context.FillRectangle(SelBrush, new Rect(x0, plotTop, Math.Max(2, x1 - x0), plotHeight));
        }

        var polygon = new StreamGeometry();
        using (var g = polygon.Open())
        {
            g.BeginFigure(new Point(X(samples[0].Beat), baseline), true);
            g.LineTo(new Point(X(samples[0].Beat), Y(samples[0].Value)));
            for (var i = 1; i < samples.Length; i++)
                g.LineTo(new Point(X(samples[i].Beat), Y(samples[i].Value)));
            g.LineTo(new Point(X(samples[^1].Beat), baseline));
            g.EndFigure(true);
        }
        context.DrawGeometry(FillBrush, null, polygon);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(X(samples[0].Beat), Y(samples[0].Value)), false);
            for (var i = 1; i < samples.Length; i++)
                g.LineTo(new Point(X(samples[i].Beat), Y(samples[i].Value)));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(CurveBrush, 1.8), line);
        context.DrawLine(BaselinePen, new Point(plotLeft, baseline), new Point(plotRight, baseline));
        DrawText(context, "1×", new Point(4, baseline - 7), 9.5, Muted);
        DrawText(context, FormatValue(max), new Point(2, plotTop - 1), 9.5, Muted);
        DrawText(context, FormatValue(min), new Point(2, plotBottom - 10), 9.5, Muted);
        DrawText(context, "0", new Point(plotLeft, height - 12), 9, Muted);
        DrawText(context, VsmTextFormatBeat(maxBeat / 2), new Point((plotLeft + plotRight) / 2 - 12, height - 12), 9, Muted);
        DrawText(context, VsmTextFormatBeat(maxBeat), new Point(plotRight - 32, height - 12), 9, Muted);

        var cx = X(currentBeat);
        context.DrawLine(new Pen(RedLine, 1.4), new Point(cx, plotTop - 1), new Point(cx, plotBottom + 2));
    }

    private static string VsmTextFormatBeat(double beat) =>
        Math.Abs(beat - Math.Round(beat)) < 1e-6
            ? ((long)Math.Round(beat)).ToString(CultureInfo.InvariantCulture)
            : beat.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatValue(double value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private static void DrawText(DrawingContext context, string text, Point origin, double size, IBrush brush)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush);
        context.DrawText(formatted, origin);
    }
}
