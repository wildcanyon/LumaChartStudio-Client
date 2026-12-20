using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using LumaChart.Core.IO;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// Approximate storyboard preview for the convenient BGA editor: draws the
/// image layers active at timeMs (fade in/out opacity + slide-up/down/left/right
/// offset) inside a 16:9 frame, and a compact timeline strip underneath with a
/// playhead. It is a Luma-side visual aid, not a full MalodyV BGA renderer.
/// </summary>
internal sealed class StoryboardPreviewSurface : Control
{
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#050607"));
    private static readonly IBrush FrameStroke = new SolidColorBrush(Color.Parse("#3B474D"));
    private readonly Dictionary<string, Bitmap?> bitmapCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> missingFiles = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<UisLayerSpec> layers = [];
    private string chartDirectory = string.Empty;
    private double timeMs;
    private double maxMs = 1000;
    private int cacheGeneration;

    public StoryboardPreviewSurface()
    {
        Height = 300;
        MinHeight = 220;
        ClipToBounds = true;
    }

    public void SetContent(IReadOnlyList<UisLayerSpec> nextLayers, string directory, double previewMs, double totalMs)
    {
        layers = nextLayers ?? [];
        if (!string.Equals(chartDirectory, directory, StringComparison.OrdinalIgnoreCase))
        {
            chartDirectory = directory ?? string.Empty;
            cacheGeneration++;
            bitmapCache.Clear();
            missingFiles.Clear();
        }
        timeMs = Math.Max(0, previewMs);
        maxMs = Math.Max(1000, totalMs);
        InvalidateVisual();
    }

    private Bitmap? GetBitmap(string file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (bitmapCache.TryGetValue(file, out var cached)) return cached;
        try
        {
            var path = Path.IsPathRooted(file) ? file : Path.Combine(chartDirectory, file);
            Bitmap? bitmap = null;
            if (!string.IsNullOrWhiteSpace(chartDirectory) && File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                bitmap = new Bitmap(stream);
            }
            bitmapCache[file] = bitmap;
            if (bitmap == null) missingFiles[file] = Path.GetFileName(file);
            return bitmap;
        }
        catch
        {
            bitmapCache[file] = null;
            missingFiles[file] = Path.GetFileName(file);
            return null;
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 4 || height <= 4) return;
        var timelineHeight = Math.Min(76, Math.Max(46, height * 0.28));
        var previewHeight = height - timelineHeight - 4;
        var previewWidth = Math.Min(width, previewHeight * 16.0 / 9.0);
        var previewX = (width - previewWidth) / 2;
        const double previewY = 0;
        var frame = new Rect(previewX, previewY, previewWidth, previewHeight);
        context.FillRectangle(FrameStroke, new Rect(0, 0, width, height));
        context.FillRectangle(BackgroundBrush, new Rect(1, 1, width - 2, height - 2));
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#3B474D")), 1), frame);

        using (context.PushClip(frame))
        {
            if (layers.Count == 0)
            {
                var hint = new FormattedText("尚无图层：在下方添加图片图层后会在此预览",
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11,
                    new SolidColorBrush(Color.Parse("#93A0A5")));
                context.DrawText(hint, new Point(frame.X + 10, frame.Y + 10));
            }
            foreach (var layer in layers.OrderBy(l => l.ZIndex).ThenBy(l => l.StartMs))
            {
                if (timeMs < layer.StartMs || timeMs > layer.EndMs) continue;
                var opacity = EffectiveOpacity(layer, timeMs);
                if (opacity <= 0.01) continue;
                var (offsetX, offsetY) = MotionOffset(layer, timeMs);
                var scale = previewHeight / 720.0;
                var pixelX = offsetX * scale;
                var pixelY = offsetY * scale;
                var sizeWidthPercent = ParseFirstSize(layer.Size, 100);
                var sizeHeightPercent = ParseSecondSize(layer.Size, 100);
                var destWidth = previewWidth * Math.Clamp(sizeWidthPercent, 1, 400) / 100.0;
                var destHeight = sizeHeightPercent <= 0.01
                    ? destWidth * 0.5625
                    : previewHeight * Math.Clamp(sizeHeightPercent, 1, 400) / 100.0;
                var centerX = frame.X + previewWidth / 2 + pixelX;
                var centerY = frame.Y + previewHeight / 2 + pixelY;
                var layerRect = new Rect(centerX - destWidth / 2, centerY - destHeight / 2, destWidth, destHeight);
                var bitmap = GetBitmap(layer.TextureFile);
                using (context.PushOpacity(Math.Clamp(opacity, 0, 1)))
                {
                    if (bitmap != null)
                    {
                        context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), layerRect);
                    }
                    else
                    {
                        context.DrawRectangle(new SolidColorBrush(Color.Parse("#1B2226")),
                            new Pen(new SolidColorBrush(Color.Parse("#79B8BD")), 1), layerRect);
                        var label = new FormattedText(layer.TextureFile + "（未找到图片）",
                            CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11,
                            new SolidColorBrush(Color.Parse("#E3E8E9")));
                        context.DrawText(label, new Point(layerRect.X + 6, layerRect.Y + 6));
                    }
                }
            }
        }

        // Timeline strip
        var stripTop = previewHeight + 6;
        var labelWidth = 64.0;
        var strip = new Rect(labelWidth, stripTop, Math.Max(10, width - labelWidth - 8), timelineHeight - 6);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#101416")), null, strip);
        if (layers.Count > 0)
        {
            var rowHeight = Math.Min(16, Math.Max(6, (strip.Height - 4) / Math.Max(1, layers.Count)));
            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                var rowY = strip.Y + 2 + i * rowHeight;
                if (rowY + rowHeight > strip.Bottom + 1) break;
                var x0 = strip.X + strip.Width * Math.Clamp(layer.StartMs / maxMs, 0, 1);
                var x1 = strip.X + strip.Width * Math.Clamp(layer.EndMs / maxMs, 0, 1);
                if (x1 < x0 + 2) x1 = x0 + 2;
                var bar = new Rect(x0, rowY + 1, Math.Max(1, x1 - x0), Math.Max(2, rowHeight - 3));
                context.FillRectangle(new SolidColorBrush(Color.Parse("#2E4247")), bar);
                var fadeInWidth = layer.FadeInMs > 0 ? bar.Width * Math.Clamp(layer.FadeInMs / Math.Max(1, layer.EndMs - layer.StartMs), 0, 1) : 0;
                var fadeOutWidth = layer.FadeOutMs > 0 ? bar.Width * Math.Clamp(layer.FadeOutMs / Math.Max(1, layer.EndMs - layer.StartMs), 0, 1) : 0;
                if (fadeInWidth > 0.5) context.FillRectangle(new SolidColorBrush(Color.Parse("#79B8BD")), new Rect(bar.X, bar.Y, fadeInWidth, bar.Height));
                if (fadeOutWidth > 0.5) context.FillRectangle(new SolidColorBrush(Color.Parse("#D39A88")), new Rect(bar.Right - fadeOutWidth, bar.Y, fadeOutWidth, bar.Height));
                var text = new FormattedText(layer.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 9, new SolidColorBrush(Color.Parse("#93A0A5")));
                context.DrawText(text, new Point(2, rowY));
            }
        }
        var playheadX = strip.X + strip.Width * Math.Clamp(timeMs / maxMs, 0, 1);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#E3E8E9")), 1),
            new Rect(playheadX, strip.Top, 1, strip.Height));
    }

    private static double EffectiveOpacity(UisLayerSpec layer, double t)
    {
        var target = Math.Clamp(layer.OpacityPercent, 0, 100);
        var duration = Math.Max(1, layer.EndMs - layer.StartMs);
        if (layer.FadeInMs > 0.5 && t < layer.StartMs + layer.FadeInMs)
        {
            var p = Math.Clamp((t - layer.StartMs) / layer.FadeInMs, 0, 1);
            return target * p / 100.0;
        }
        if (layer.FadeOutMs > 0.5 && t > layer.EndMs - layer.FadeOutMs)
        {
            var p = Math.Clamp((layer.EndMs - t) / layer.FadeOutMs, 0, 1);
            return target * p / 100.0;
        }
        return target / 100.0;
    }

    private static (double X, double Y) MotionOffset(UisLayerSpec layer, double t)
    {
        var distance = layer.MotionDistancePx;
        if (distance <= 0.5) return (0, 0);
        var motionWindow = layer.FadeInMs > 0.5 ? layer.FadeInMs : Math.Max(1, Math.Min(layer.EndMs - layer.StartMs, 1000));
        var p = Math.Clamp((t - layer.StartMs) / motionWindow, 0, 1);
        // Ease-out cubic approximation of the position arrival.
        var remain = Math.Pow(1 - p, 2);
        return layer.MotionKind switch
        {
            "上浮" or "up" => (0, distance * remain),
            "下滑" or "down" => (0, -distance * remain),
            "从右滑入" or "right" => (distance * remain, 0),
            "从左滑入" or "left" => (-distance * remain, 0),
            _ => (0, 0)
        };
    }

    private static double ParseFirstSize(string? text, double fallback)
    {
        var parts = (text ?? string.Empty).Split(',');
        return parts.Length > 0 && double.TryParse(parts[0].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v : fallback;
    }

    private static double ParseSecondSize(string? text, double fallback)
    {
        var parts = (text ?? string.Empty).Split(',');
        return parts.Length > 1 && double.TryParse(parts[1].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v : fallback;
    }
}
