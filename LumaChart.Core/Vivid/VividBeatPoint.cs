using System.Globalization;

namespace LumaChart.Core.Vivid;

/// <summary>
/// 4KSP beat-position text in the editor: "234,1/2" and "234.5" both mean
/// beat 234.5. Unlike <see cref="VividMeasureLine"/> this is zero-based beats
/// directly (no +1 display-line conversion).
/// </summary>
public static class VividBeatPoint
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool TryParse(string? text, out double beat, out string canonical)
    {
        beat = 0;
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var normalized = text.Trim().Replace('，', ',').Replace('：', ':');
        var parts = normalized.Split([',', ':'], 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts[0].Length == 0) return false;
        if (parts.Length == 1)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, Inv, out beat)) return false;
        }
        else
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, Inv, out var whole)) return false;
            var fractionText = parts[1];
            if (fractionText.Length == 0) return false;
            double fraction;
            if (fractionText.Contains('/'))
            {
                var fields = fractionText.Split('/', 2, StringSplitOptions.TrimEntries);
                if (fields.Length != 2 ||
                    !double.TryParse(fields[0], NumberStyles.Float, Inv, out var numerator) ||
                    !double.TryParse(fields[1], NumberStyles.Float, Inv, out var denominator) ||
                    Math.Abs(denominator) < 1e-12)
                    return false;
                fraction = numerator / denominator;
            }
            else if (!double.TryParse(fractionText, NumberStyles.Float, Inv, out fraction))
            {
                return false;
            }
            beat = whole + fraction;
        }
        if (!double.IsFinite(beat) || beat < 0 || beat > 2_000_000) return false;
        canonical = Format(beat);
        return true;
    }

    public static bool TryParse(string? text, out double beat)
    {
        beat = 0;
        if (!TryParse(text, out var parsed, out _)) return false;
        beat = parsed;
        return true;
    }

    public static string Format(double beat)
    {
        if (!double.IsFinite(beat) || beat < 0) beat = 0;
        var rounded = Math.Round(beat, 6, MidpointRounding.AwayFromZero);
        return Math.Abs(rounded - Math.Round(rounded)) < 1e-9
            ? Math.Round(rounded).ToString("0", Inv)
            : rounded.ToString("0.######", Inv);
    }

    public static string Format(VividOobTrack track, bool end)
    {
        var point = end ? track.EndPoint : track.StartPoint;
        var stored = end ? track.EndBeat : track.StartBeat;
        if (!string.IsNullOrWhiteSpace(point) &&
            TryParse(point, out var parsedBeat, out var canonical) &&
            Math.Abs(parsedBeat - stored) <= 1e-6)
            return canonical;
        return Format(stored);
    }

    /// <summary>
    /// Timeline-visible beat text (1-based, matching the editor rail and the
    /// SV/VSM start-beat display): "1" is stored beat 0, "234,1/2" is stored
    /// beat 233.5. OOB track editor fields use this display form.
    /// </summary>
    public static bool TryParseDisplay(string? text, out double storedBeat, out string canonical)
    {
        storedBeat = 0;
        canonical = string.Empty;
        if (!TryParse(text, out var displayed, out _)) return false;
        if (displayed < 1) return false;
        storedBeat = displayed - 1;
        canonical = FormatDisplay(storedBeat);
        return true;
    }

    public static string FormatDisplay(double storedBeat) => Format(Math.Max(0, storedBeat) + 1);

    public static string FormatDisplay(VividOobTrack track, bool end)
    {
        var point = end ? track.EndPoint : track.StartPoint;
        var stored = end ? track.EndBeat : track.StartBeat;
        if (!string.IsNullOrWhiteSpace(point) &&
            TryParseDisplay(point, out var parsedBeat, out var canonical) &&
            Math.Abs(parsedBeat - stored) <= 1e-6)
            return canonical;
        return FormatDisplay(stored);
    }
}
