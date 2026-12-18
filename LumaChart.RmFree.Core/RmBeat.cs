using System.Globalization;
using System.Text.Json.Nodes;

namespace LumaChart.RmFree.Core;

/// <summary>
/// A musical position in beats, stored as an exact tick count at Malody's
/// 1/1440-beat resolution. Malody's JSON beat triplet [bar, num, den] means
/// <c>bar + num / den</c> beats and is produced losslessly from these ticks.
/// </summary>
public readonly record struct RmBeat(long Ticks) : IComparable<RmBeat>
{
    public const long TicksPerBeat = 1440;
    public const long TicksPerBar = TicksPerBeat * 4;

    public static RmBeat Zero => new(0);

    public long Bar => FloorDiv(Ticks, TicksPerBeat);
    public long Num => ReducedFraction().Num;
    public long Den => ReducedFraction().Den;
    public double Value => (double)Ticks / TicksPerBeat;

    public static RmBeat FromTicks(long ticks) => new(ticks);

    public static RmBeat FromFraction(long numerator, long denominator)
    {
        if (denominator == 0) throw new DivideByZeroException("Beat denominator is zero.");
        if (denominator < 0) { numerator = -numerator; denominator = -denominator; }
        var product = (decimal)numerator * TicksPerBeat / denominator;
        return new RmBeat((long)Math.Round(product, MidpointRounding.AwayFromZero));
    }

    public static RmBeat FromDouble(double beat)
    {
        if (!double.IsFinite(beat))
            throw new ArgumentOutOfRangeException(nameof(beat), "Beat must be finite.");
        var ticks = Math.Round(beat * TicksPerBeat, MidpointRounding.AwayFromZero);
        if (ticks > long.MaxValue / 2 || ticks < long.MinValue / 2)
            throw new ArgumentOutOfRangeException(nameof(beat), "Beat is out of range.");
        return new RmBeat((long)ticks);
    }

    public static RmBeat Parse(string? text) =>
        TryParse(text, out var beat)
            ? beat
            : throw new FormatException($"无法识别拍位置“{text}”。请使用“小节:分子/分母”（如 8:3/4）或小数拍（如 2.75）。");

    public static bool TryParse(string? text, out RmBeat beat)
    {
        beat = Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        try
        {
            if (text.Contains(':'))
            {
                var parts = text.Split(':', 2);
                if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bar))
                    return false;
                var fractionText = parts[1].Trim();
                double fraction;
                if (fractionText.Contains('/'))
                {
                    var fp = fractionText.Split('/', 2);
                    if (!long.TryParse(fp[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) ||
                        !long.TryParse(fp[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var den) ||
                        den == 0)
                        return false;
                    fraction = (double)num / den;
                }
                else if (!double.TryParse(fractionText, NumberStyles.Float, CultureInfo.InvariantCulture, out fraction))
                {
                    return false;
                }
                if (!double.IsFinite(fraction)) return false;
                var ticks = bar * TicksPerBeat + Math.Round(fraction * TicksPerBeat, MidpointRounding.AwayFromZero);
                beat = new RmBeat((long)ticks);
                return true;
            }

            if (text.Contains('/'))
            {
                var fp = text.Split('/', 2);
                if (!long.TryParse(fp[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) ||
                    !long.TryParse(fp[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var den) ||
                    den == 0)
                    return false;
                beat = FromFraction(num, den);
                return true;
            }

            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value))
                return false;
            beat = FromDouble(value);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static RmBeat FromJson(JsonNode? node)
    {
        if (node is not JsonArray array || array.Count < 3)
            throw new FormatException("Malody beat 必须是 [小节, 分子, 分母] 三元组。");
        var bar = ReadLong(array[0]);
        var num = ReadLong(array[1]);
        var den = ReadLong(array[2]);
        if (den <= 0) throw new FormatException("Malody beat 的分母必须为正数。");
        return FromTicks(checked(bar * TicksPerBeat + (long)Math.Round((decimal)num * TicksPerBeat / den, MidpointRounding.AwayFromZero)));
    }

    public JsonArray ToJson()
    {
        var (num, den) = ReducedFraction();
        return new JsonArray(Bar, num, den);
    }

    public RmBeat Add(RmBeat other) => new(checked(Ticks + other.Ticks));
    public RmBeat Sub(RmBeat other) => new(checked(Ticks - other.Ticks));

    public static RmBeat operator +(RmBeat left, RmBeat right) => left.Add(right);
    public static RmBeat operator -(RmBeat left, RmBeat right) => left.Sub(right);
    public static bool operator <(RmBeat left, RmBeat right) => left.Ticks < right.Ticks;
    public static bool operator >(RmBeat left, RmBeat right) => left.Ticks > right.Ticks;
    public static bool operator <=(RmBeat left, RmBeat right) => left.Ticks <= right.Ticks;
    public static bool operator >=(RmBeat left, RmBeat right) => left.Ticks >= right.Ticks;

    public int CompareTo(RmBeat other) => Ticks.CompareTo(other.Ticks);

    /// <summary>Canonical Malody beat text, e.g. <c>8:3/4</c>.</summary>
    public string ToMalodyString()
    {
        var (num, den) = ReducedFraction();
        return $"{Bar}:{num}/{den}";
    }

    public override string ToString() => ToMalodyString();

    private (long Num, long Den) ReducedFraction()
    {
        var bar = FloorDiv(Ticks, TicksPerBeat);
        var rem = Ticks - bar * TicksPerBeat;
        if (rem == 0) return (0, 1);
        var g = Gcd(rem, TicksPerBeat);
        return (rem / g, TicksPerBeat / g);
    }

    private static long FloorDiv(long value, long divisor)
    {
        var quotient = Math.DivRem(value, divisor, out var remainder);
        if (remainder < 0) quotient--;
        return quotient;
    }

    private static long Gcd(long a, long b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a == 0 ? 1 : a;
    }

    private static long ReadLong(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<int>(out var i)) return i;
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return (long)Math.Round(d);
        }
        throw new FormatException("Malody beat 三元组包含非数字项。");
    }
}
