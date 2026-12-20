using System.Globalization;

namespace LumaChart.Core.Vivid;

/// <summary>
/// A user-facing timeline line position: a 1-based line/beat-line number plus a
/// fraction into the interval after that line, e.g. "5" = line 5 and "32,1/4" =
/// a quarter past line 32. Line numbers match the timeline's left rail (and
/// Malody's editor, which is one-based), while the stored chart beat is zero
/// based: storedBeat = (Line - 1) + Numerator / Denominator.
///
/// The previous implementation multiplied by 4 (treating input as 4/4 measure
/// numbers), so entering 5..7 produced stored beats 16..24 and appeared on the
/// rail as 17..25. This helper intentionally uses the 1:1 line numbering.
/// </summary>
public readonly record struct VividMeasurePoint(long Line, long Numerator, long Denominator)
{
    public double Beat => (Line - 1) + (double)Numerator / Denominator;

    public string Canonical
    {
        get
        {
            var total = checked((Line - 1) * Denominator + Numerator);
            var line = total / Denominator + 1;
            var remainder = total % Denominator;
            if (remainder == 0) return line.ToString(CultureInfo.InvariantCulture);
            var gcd = GreatestCommonDivisor(remainder, Denominator);
            return string.Create(CultureInfo.InvariantCulture,
                $"{line},{remainder / gcd}/{Denominator / gcd}");
        }
    }

    public static bool TryParse(string? text, out VividMeasurePoint point)
    {
        point = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        // Accept the ASCII and full-width separators users naturally type.
        var normalized = text.Trim().Replace('，', ',').Replace('：', ':');
        var parts = normalized.Split([',', ':'], 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        long line;
        long numerator = 0;
        long denominator = 1;
        if (parts.Length == 1 && parts[0].Contains('.'))
        {
            if (!TryParseDecimal(parts[0], out line, out numerator, out denominator))
                return false;
        }
        else
        {
            if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out line) ||
                line < 1 || line > 1_000_000)
                return false;
            if (parts.Length == 2 && parts[1].Length > 0)
            {
                if (parts[1].Contains('.'))
                {
                    // "24,0.5" is the same as "24,1/2".
                    if (!TryParseDecimal("0" + parts[1][parts[1].IndexOf('.')..], out _, out numerator, out denominator))
                        return false;
                }
                else
                {
                    var fraction = parts[1].Split('/', 2, StringSplitOptions.TrimEntries);
                    if (!long.TryParse(fraction[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out numerator) ||
                        numerator < 0 || numerator > 1_000_000)
                        return false;
                    if (fraction.Length == 2)
                    {
                        if (!long.TryParse(fraction[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out denominator) ||
                            denominator < 1 || denominator > 1_000_000)
                            return false;
                    }
                    else if (fraction.Length > 2)
                    {
                        return false;
                    }
                }
            }
        }
        if (line < 1 || line > 1_000_000 || denominator < 1 || numerator < 0)
            return false;
        // Fold an improper fraction into the line number while retaining the
        // exact rational value (e.g. 32,5/4 -> 33,1/4, 24.5 -> 24,1/2).
        var total = checked((line - 1) * denominator + numerator);
        var gcd = GreatestCommonDivisor(total, denominator);
        point = new VividMeasurePoint(total / denominator + 1, (total % denominator) / gcd, denominator / gcd);
        return true;
    }

    private static bool TryParseDecimal(string text, out long whole, out long numerator, out long denominator)
    {
        whole = 0;
        numerator = 0;
        denominator = 1;
        var dot = text.IndexOf('.');
        if (dot < 0 || text.IndexOf('.', dot + 1) >= 0) return false;
        var wholeText = text[..dot];
        var fractionText = text[(dot + 1)..];
        if (wholeText.Length == 0 || fractionText.Length == 0 || fractionText.Length > 6) return false;
        if (!long.TryParse(wholeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out whole) ||
            whole < 0 || !long.TryParse(fractionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fraction))
            return false;
        denominator = 1;
        for (var i = 0; i < fractionText.Length; i++) denominator *= 10;
        numerator = fraction;
        return denominator <= 1_000_000;
    }

    public static VividMeasurePoint FromBeat(double beat, int denominator = 1920)
    {
        if (!double.IsFinite(beat) || beat < 0) return new VividMeasurePoint(1, 0, 1);
        denominator = Math.Clamp(denominator, 1, 1_000_000);
        var units = Math.Round(beat * denominator, MidpointRounding.AwayFromZero);
        if (units < 0) units = 0;
        var whole = (long)Math.Floor(units / denominator);
        var remainder = (long)Math.Round(units - whole * denominator);
        if (remainder >= denominator)
        {
            whole++;
            remainder -= denominator;
        }
        var gcd = GreatestCommonDivisor(remainder, denominator);
        return new VividMeasurePoint(whole + 1, remainder / gcd, denominator / gcd);
    }

    public static bool TryBeat(string? text, out double beat, out string canonical)
    {
        beat = 0;
        canonical = string.Empty;
        if (!TryParse(text, out var point)) return false;
        beat = point.Beat;
        canonical = point.Canonical;
        return true;
    }

    public static string FormatBeat(double beat) => FromBeat(beat).Canonical;

    private static long GreatestCommonDivisor(long left, long right)
    {
        left = Math.Abs(left);
        right = Math.Abs(right);
        while (right != 0) (left, right) = (right, left % right);
        return Math.Max(1, left);
    }
}

/// <summary>Shared line-position conversion helpers for the OOB track editor.</summary>
public static class VividMeasureLine
{
    public const int DefaultApproximationDenominator = 1920;

    public static bool TryParse(string? text, out double beat, out string canonical)
    {
        beat = 0;
        canonical = string.Empty;
        if (!VividMeasurePoint.TryBeat(text, out beat, out canonical)) return false;
        // Guard the stored double as well as the visible text.
        if (!double.IsFinite(beat) || beat < 0 || beat > 2_000_000) return false;
        return true;
    }

    public static bool TryParse(string? text, out double beat)
    {
        beat = 0;
        if (!TryParse(text, out var parsed, out _)) return false;
        beat = parsed;
        return true;
    }

    public static string Format(double beat) => VividMeasurePoint.FormatBeat(beat);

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
}
