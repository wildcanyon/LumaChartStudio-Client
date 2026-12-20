using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// Small graph of one VSM easing curve: x = time 0..1, y = progress 0..1
/// (overshoot of Back / Elastic / Bounce is visible above/below the unit box).
/// </summary>
internal sealed class EasingCurveSurface : Control
{
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#12161A"));
    private static readonly IBrush FrameBrush = new SolidColorBrush(Color.Parse("#2E3A40"));
    private static readonly IBrush BaselineBrush = new SolidColorBrush(Color.Parse("#33434A"));
    private static readonly IPen CurvePen = new Pen(new SolidColorBrush(Color.Parse("#79B8BD")), 1.7);
    private string easing = "linear";

    public EasingCurveSurface()
    {
        Height = 46;
        MinHeight = 40;
    }

    public string EasingName
    {
        get => easing;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "linear" : value;
            if (string.Equals(easing, next, StringComparison.Ordinal)) return;
            easing = next;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width < 12 || height < 12) return;

        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));
        context.DrawRectangle(null, new Pen(FrameBrush, 1), new Rect(0.5, 0.5, width - 1, height - 1));
        var plot = new Rect(6, 5, Math.Max(4, width - 12), Math.Max(4, height - 10));
        // Reference diagonal: linear easing.
        context.DrawLine(new Pen(BaselineBrush, 1),
            new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Top));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            const int steps = 72;
            var started = false;
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                var v = VsmEvaluator.Ease(easing, t);
                if (!double.IsFinite(v)) v = t;
                var x = plot.Left + t * plot.Width;
                var y = plot.Bottom - v * plot.Height;
                if (!started)
                {
                    g.BeginFigure(new Point(x, y), false);
                    started = true;
                }
                else
                {
                    g.LineTo(new Point(x, y));
                }
            }
            g.EndFigure(false);
        }
        using (context.PushClip(plot))
            context.DrawGeometry(null, CurvePen, geometry);
    }
}

/// <summary>
/// Legend of every VSM easing curve in a compact two-column grid: name + its
/// 0..1 graph, so a mapper can tell inOutCubic from outCubic at a glance.
/// </summary>
internal sealed class EasingLegendSurface : Control
{
    private const double CellHeight = 48;
    private const double CellWidth = 132;
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#12161A"));
    private static readonly IBrush FrameBrush = new SolidColorBrush(Color.Parse("#2E3A40"));
    private static readonly IBrush BaselineBrush = new SolidColorBrush(Color.Parse("#33434A"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#C8D2D6"));
    private static readonly IPen CurvePen = new Pen(new SolidColorBrush(Color.Parse("#79B8BD")), 1.3);
    private readonly Dictionary<string, FormattedText> textCache = new(StringComparer.Ordinal);

    public EasingLegendSurface()
    {
        var rows = (VsmCatalog.Easings.Count + 1) / 2;
        Height = rows * CellHeight + 8;
        MinHeight = 80;
    }

    private FormattedText GetText(string text)
    {
        if (textCache.TryGetValue(text, out var cached)) return cached;
        var value = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 10, TextBrush);
        textCache[text] = value;
        return value;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        if (width < 80) return;
        var columns = width >= 300 ? 2 : 1;
        var columnWidth = width / columns;
        var easings = VsmCatalog.Easings;
        for (var index = 0; index < easings.Count; index++)
        {
            var name = easings[index];
            var column = index % columns;
            var row = index / columns;
            var cell = new Rect(column * columnWidth + 4, row * CellHeight + 4,
                Math.Max(20, columnWidth - 8), CellHeight - 6);
            context.FillRectangle(BackgroundBrush, cell);
            context.DrawRectangle(null, new Pen(FrameBrush, 1), cell);
            var text = GetText(name);
            context.DrawText(text, new Point(cell.X + 5, cell.Y + (cell.Height - text.Height) / 2));
            var plot = new Rect(cell.X + 78, cell.Y + 7, Math.Max(6, cell.Width - 84), Math.Max(4, cell.Height - 14));
            if (plot.Width < 8) continue;
            context.DrawLine(new Pen(BaselineBrush, 1),
                new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Top));
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                const int steps = 40;
                for (var i = 0; i <= steps; i++)
                {
                    var t = i / (double)steps;
                    var v = VsmEvaluator.Ease(name, t);
                    if (!double.IsFinite(v)) v = t;
                    var x = plot.Left + t * plot.Width;
                    var y = plot.Bottom - v * plot.Height;
                    if (i == 0) g.BeginFigure(new Point(x, y), false);
                    else g.LineTo(new Point(x, y));
                }
                g.EndFigure(false);
            }
            using (context.PushClip(plot))
                context.DrawGeometry(null, CurvePen, geometry);
        }
    }
}
