using Avalonia.Media;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Rendering;

/// <summary>Shared vivid/stasis colors for timeline notes and the 4KSP palette preview.</summary>
public static class VividNoteVisuals
{
    public static Color? ParseColor(string? hex)
    {
        var normalized = VividNoteStyle.NormalizeColor(hex);
        if (normalized == null) return null;
        try { return Color.Parse(normalized); }
        catch { return null; }
    }

    public static Color BumperColor(int span, int lane)
    {
        if (span >= 4) return Color.Parse("#BD23E8");
        if (span == 3) return lane == 0 ? Color.Parse("#12B6B6") : Color.Parse("#C8C400");
        return lane == 0 ? Color.Parse("#2140F5") : lane == 1 ? Color.Parse("#B52BE8") : Color.Parse("#EA1F37");
    }

    /// <summary>
    /// 1–20K experimental bumper palette: odd key counts color the true middle
    /// lane purple and the rest left-blue/right-red; even counts split at the
    /// middle boundary (left blue, right red). Self-coloring still overrides.
    /// </summary>
    public static Color BumperColorForLayout(int keyCount, int span, int lane)
    {
        keyCount = Math.Clamp(keyCount, 1, 20);
        span = Math.Clamp(span, 1, 4);
        if (keyCount % 2 == 1)
        {
            var middle = keyCount / 2;
            if (lane <= middle && lane + span - 1 >= middle) return Color.Parse("#B52BE8");
        }
        return lane + span / 2.0 <= keyCount / 2.0
            ? Color.Parse("#2140F5")
            : Color.Parse("#EA1F37");
    }

    public static Color HoldColor(int lane, int span) =>
        lane < 2 ? Color.Parse("#C3C8FF") : Color.Parse("#FFC2D2");

    public static Color Lighten(Color color, double amount = 0.25) =>
        Color.FromArgb(color.A,
            (byte)Math.Clamp(color.R + (255 - color.R) * amount, 0, 255),
            (byte)Math.Clamp(color.G + (255 - color.G) * amount, 0, 255),
            (byte)Math.Clamp(color.B + (255 - color.B) * amount, 0, 255));

    public static Color BackgroundColor(string? custom) =>
        ParseColor(custom) ?? Color.Parse("#4C8DFF");

    public static Color BumperBaseColor(VividNoteStyle style) =>
        ParseColor(style.Color) ?? BumperColor(style.Width, 0);

    public static Color Stronger(Color color, double amount = 0.35) =>
        Color.FromArgb(255,
            (byte)Math.Clamp(color.R + (255 - color.R) * amount, 0, 255),
            (byte)Math.Clamp(color.G + (255 - color.G) * amount, 0, 255),
            (byte)Math.Clamp(color.B + (255 - color.B) * amount, 0, 255));

    public static Color Darker(Color color, double amount = 0.35) =>
        Color.FromArgb(255,
            (byte)Math.Clamp(color.R * (1 - amount), 0, 255),
            (byte)Math.Clamp(color.G * (1 - amount), 0, 255),
            (byte)Math.Clamp(color.B * (1 - amount), 0, 255));
}
