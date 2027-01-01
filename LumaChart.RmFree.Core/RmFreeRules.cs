namespace LumaChart.RmFree.Core;

/// <summary>
/// Width and coordinate rules used by the MalodyV RM editor plugins
/// (rm_tap_editor.lua, rm_flick_editor.lua, rm_slide_editor.lua) and read back
/// by the EX Rhythm Master VI RM play skin.
/// </summary>
public static class RmFreeRules
{
    public const int MinX = 0;
    public const int MaxX = 255;

    /// <summary>
    /// Extended X range a RM polyline may use when 折线超界 (RM slide out of
    /// bounds) is enabled: one full track width beyond each edge of the 0..255
    /// track. MalodyV reads these values and autoplays them (user-verified).
    /// </summary>
    public const int SlideOobMinX = -256;
    public const int SlideOobMaxX = 511;
    /// <summary>Sentinel for "RmX not set" — outside the extended slide range.</summary>
    public const int RmXUnset = -1000;

    /// <summary>UnknownData key carrying a RM polyline's 折线分组 colour (#RRGGBB).</summary>
    public const string SlideColorKey = "luma_rm_color";
    /// <summary>折线分组默认颜色：蓝。</summary>
    public const string SlideGroupBlue = "#4C8DFF";
    /// <summary>折线分组默认颜色：红。</summary>
    public const string SlideGroupRed = "#FF5C5C";

    /// <summary>Normalises a 折线分组 colour to "#RRGGBB" (alpha dropped); invalid input falls back to blue.</summary>
    public static string NormalizeSlideColor(string? color)
    {
        var text = (color ?? string.Empty).Trim();
        if (text.Length == 9 && text[0] == '#') text = "#" + text[3..];
        if (text.Length == 7 && text[0] == '#')
        {
            var body = text[1..];
            var ok = true;
            foreach (var ch in body)
            {
                if (!Uri.IsHexDigit(ch)) { ok = false; break; }
            }
            if (ok) return "#" + body.ToUpperInvariant();
        }
        return SlideGroupBlue;
    }

    /// <summary>
    /// Parses a user-entered 折线分组 colour code: "#RRGGBB", "RRGGBB", "#RGB"
    /// shorthand, "#AARRGGBB" (alpha ignored) or "0xRRGGBB". Returns the canonical
    /// uppercase "#RRGGBB" on success; never falls back — use NormalizeSlideColor
    /// for the lenient variant.
    /// </summary>
    public static bool TryNormalizeSlideColor(string? color, out string normalized)
    {
        normalized = SlideGroupBlue;
        var text = (color ?? string.Empty).Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = "#" + text[2..];
        if (text.Length == 0) return false;
        if (text[0] != '#') text = "#" + text;
        if (text.Length == 4)
            text = "#" + text[1] + text[1] + text[2] + text[2] + text[3] + text[3];
        if (text.Length == 9) text = "#" + text[3..];
        if (text.Length != 7) return false;
        for (var i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(text[i])) return false;
        }
        normalized = "#" + text[1..].ToUpperInvariant();
        return true;
    }

    /// <summary>True when the colour equals the red grouping preset.</summary>
    public static bool IsSlideGroupRed(string? color) =>
        string.Equals(NormalizeSlideColor(color), SlideGroupRed, StringComparison.OrdinalIgnoreCase);

    public static int ClampSlideX(int x, bool allowOutOfBounds) =>
        Math.Clamp(x, allowOutOfBounds ? SlideOobMinX : MinX, allowOutOfBounds ? SlideOobMaxX : MaxX);

    public static bool IsSlideXAllowed(int x, bool allowOutOfBounds) =>
        x >= (allowOutOfBounds ? SlideOobMinX : MinX) && x <= (allowOutOfBounds ? SlideOobMaxX : MaxX);

    public static readonly int[] SupportedKeyCounts = [4, 5, 6];
    public static readonly int[] GridDivisions = [4, 6, 8, 12, 16];

    public static int[] LaneCenters(int keyCount) => keyCount switch
    {
        4 => [31, 95, 159, 223],
        5 => [25, 76, 127, 178, 229],
        6 => [21, 64, 107, 150, 193, 236],
        _ => throw new ArgumentOutOfRangeException(nameof(keyCount), "RM Free 支持 4K / 5K / 6K。")
    };

    /// <summary>rm_slide_editor.lua: SetNoteWidth(note, 258 // rm_column).</summary>
    public static int SlideWidth(int keyCount) => keyCount switch
    {
        4 or 5 or 6 => 258 / keyCount,
        _ => throw new ArgumentOutOfRangeException(nameof(keyCount))
    };

    /// <summary>rm_tap_editor.lua: SetNoteWidth(note, (10 - rm_column) * 10).</summary>
    public static int TapWidth(int keyCount) => (10 - keyCount) * 10;

    public static int FlickWidth(int keyCount, int units) =>
        TapWidth(keyCount) + Math.Clamp(units, 1, 9);

    /// <summary>Largest useful Flick column distance inside the chart.</summary>
    public static int MaxFlickUnits(int keyCount) =>
        keyCount is 4 or 5 or 6 ? keyCount - 1 : 9;

    /// <summary>Horizontal distance between adjacent RM column centres.</summary>
    public static double LaneSpacing(int keyCount) =>
        keyCount is 4 or 5 or 6 ? 256.0 / keyCount : 64.0;

    /// <summary>
    /// Maximum Flick distance that still ends inside the track for this head
    /// lane and direction. Zero means a Flick in that direction is out of bounds.
    /// </summary>
    public static int MaxFlickUnitsAt(int keyCount, int lane, bool right)
    {
        if (keyCount is not (4 or 5 or 6)) return 0;
        lane = Math.Clamp(lane, 0, keyCount - 1);
        var available = right ? keyCount - 1 - lane : lane;
        return Math.Clamp(available, 0, 9);
    }

    public static int FlickUnitsFromWidth(int keyCount, int width)
    {
        var units = width - TapWidth(keyCount);
        return units is >= 1 and <= 9 ? units : 1;
    }

    /// <summary>Key count classes used by rmslideEXF.lua's width thresholds.</summary>
    public static int KeyCountFromWidth(int width)
    {
        if (width >= 57) return 4;
        if (width >= 48) return 5;
        if (width >= 39) return 6;
        return 0;
    }

    public static int LaneAtX(int keyCount, int x)
    {
        var step = keyCount switch { 4 => 64, 5 => 51, 6 => 43, _ => 64 };
        return Math.Clamp(x / step, 0, keyCount - 1);
    }

    public static int XForLane(int keyCount, int lane)
    {
        var centers = LaneCenters(keyCount);
        return centers[Math.Clamp(lane, 0, centers.Length - 1)];
    }

    /// <summary>
    /// Lane-centre X for an extended lane index (−keyCount..2·keyCount−1).
    /// Official lanes 0..keyCount-1 keep their normal centres; lanes outside
    /// the track continue the same spacing beyond x=0 / x=255 so they can be
    /// used as 折线超界 placement targets.
    /// </summary>
    /// <summary>
    /// Maps a timeline column (official 0..keyCount-1 plus extended lanes outside
    /// the track) to the RM X of that column's centre. Columns outside the track
    /// only resolve when 折线超界 (allowOutOfBounds) is enabled; the accepted
    /// range is one track width on each side.
    /// </summary>
    public static bool TrySlideXForColumn(int keyCount, int column, bool allowOutOfBounds, out int rmX)
    {
        keyCount = keyCount is 4 or 5 or 6 ? keyCount : 4;
        if (column >= 0 && column < keyCount)
        {
            rmX = XForLane(keyCount, column);
            return true;
        }
        if (!allowOutOfBounds || column < -keyCount || column >= keyCount * 2)
        {
            rmX = 0;
            return false;
        }
        rmX = ClampSlideX(XForLaneExtended(keyCount, column), true);
        return true;
    }

    public static int XForLaneExtended(int keyCount, int lane)
    {
        keyCount = keyCount is 4 or 5 or 6 ? keyCount : 4;
        lane = Math.Clamp(lane, -keyCount, keyCount * 2 - 1);
        if (lane >= 0 && lane < keyCount) return XForLane(keyCount, lane);
        var step = keyCount switch { 4 => 64, 5 => 51, 6 => 43, _ => 64 };
        var centers = LaneCenters(keyCount);
        return lane < 0
            ? centers[0] + lane * step
            : centers[^1] + (lane - (keyCount - 1)) * step;
    }

    /// <summary>Nearest key lane (0-based) for an arbitrary free RM X.</summary>
    public static int NearestLane(int keyCount, int x)
    {
        var centers = LaneCenters(keyCount);
        var best = 0;
        var bestDistance = int.MaxValue;
        for (var lane = 0; lane < centers.Length; lane++)
        {
            var distance = Math.Abs(Math.Clamp(x, MinX, MaxX) - centers[lane]);
            if (distance >= bestDistance) continue;
            best = lane;
            bestDistance = distance;
        }
        return best;
    }

    public static int SnapX(int x, int keyCount, bool snapToLaneCenters)
    {
        x = Math.Clamp(x, MinX, MaxX);
        if (!snapToLaneCenters) return x;
        var centers = LaneCenters(keyCount);
        var best = centers[0];
        var bestDistance = Math.Abs(x - best);
        foreach (var center in centers[1..])
        {
            var distance = Math.Abs(x - center);
            if (distance >= bestDistance) continue;
            best = center;
            bestDistance = distance;
        }
        return best;
    }

    public static RmBeat SnapBeat(RmBeat raw, int division)
    {
        division = Math.Clamp(division <= 0 ? 4 : division, 1, 192);
        var tickStep = (double)RmBeat.TicksPerBeat / division;
        var index = Math.Round(raw.Ticks / tickStep, MidpointRounding.AwayFromZero);
        return RmBeat.FromTicks((long)index * RmBeat.TicksPerBeat / division);
    }

    public static RmBeat SnapBeat(double rawBeat, int division)
    {
        division = Math.Clamp(division <= 0 ? 4 : division, 1, 192);
        var steps = Math.Round(rawBeat * division, MidpointRounding.AwayFromZero);
        var ticks = (long)Math.Round(steps * RmBeat.TicksPerBeat / division, MidpointRounding.AwayFromZero);
        return new RmBeat(ticks);
    }

    /// <summary>
    /// Keeps only real horizontal-move nodes plus the final endpoint. Earlier
    /// points sharing a beat collapse into the last one, and any non-tail point
    /// with the previous X is a pure vertical stop that adds nothing to the
    /// shape (it is removed). The last point is always retained so a vertical
    /// tail keeps its duration.
    /// </summary>
    public static int SimplifySlidePoints(List<RmSlidePoint> points, RmBeat headBeat, int headX)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count <= 1) return 0;
        var fallback = points[^1].Clone();
        var removed = 0;
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var index = 0; index < points.Count; index++)
            {
                var current = points[index];
                var previousBeat = index == 0 ? headBeat : points[index - 1].Beat;
                var previousX = index == 0 ? headX : points[index - 1].X;
                if (current.Beat == previousBeat && current.X == previousX)
                {
                    points.RemoveAt(index);
                    removed++;
                    changed = true;
                    break;
                }
                if (index + 1 >= points.Count) continue;
                var next = points[index + 1];
                if (current.Beat == next.Beat)
                {
                    points.RemoveAt(index);
                    removed++;
                    changed = true;
                    break;
                }
                // A non-tail vertical-only stop is always redundant: the next
                // point's step already draws the same vertical body and bend.
                if (current.X == previousX)
                {
                    points.RemoveAt(index);
                    removed++;
                    changed = true;
                    break;
                }
            }
        }
        if (points.Count == 0) points.Add(fallback);
        return removed;
    }
}
