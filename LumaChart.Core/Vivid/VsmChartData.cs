using System.Globalization;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;

namespace LumaChart.Core.Vivid;

/// <summary>
/// One vivid/stasis VSM mod entry (a single eased parameter animation).
/// Times and durations are stored in milliseconds in the editor; the .vsm text
/// format stores beats (converted through the chart's <see cref="TimingMap"/>).
/// </summary>
public sealed class VsmMod
{
    /// <summary>Special value1 meaning "continue from the previous value of this modifier".</summary>
    public const double ContinueValue = 573613d;

    public double Time { get; set; }
    public double Duration { get; set; }
    /// <summary>Repeat step in milliseconds. Zero means no repeat.</summary>
    public double Step { get; set; }
    /// <summary>Number of instances; 0 or 1 means a single instance.</summary>
    public int Repeat { get; set; }
    public string Easing { get; set; } = "linear";
    public double Value1 { get; set; }
    public double Value2 { get; set; }
    public string ModName { get; set; } = "scrollspeed";
    /// <summary>-1 = global modifier, 0..n = proxy object index.</summary>
    public int Proxy { get; set; } = -1;

    /// <summary>Directive/comment lines that appeared immediately before this mod in the source file.</summary>
    public List<string> DirectivesBefore { get; set; } = [];

    public bool IsRepeat => Repeat > 1 && Step > 0;

    public double EffectiveEnd =>
        IsRepeat ? Time + (Repeat - 1) * Step + Math.Max(0, Duration) : Time + Math.Max(0, Duration);

    public bool UsesContinueValue => Math.Abs(Value1 - ContinueValue) < 0.5;

    public VsmMod Clone() => new()
    {
        Time = Time,
        Duration = Duration,
        Step = Step,
        Repeat = Repeat,
        Easing = Easing,
        Value1 = Value1,
        Value2 = Value2,
        ModName = ModName,
        Proxy = Proxy,
        DirectivesBefore = [.. DirectivesBefore]
    };

    public string DisplayName => string.IsNullOrWhiteSpace(ModName) ? "(未命名)" : ModName;
}

/// <summary>A single .vsm "object gimmick" document: object name, proxy count and mods.</summary>
public sealed class VsmChart
{
    public string Obj { get; set; } = "obj_base_gimmick";
    public int Proxies { get; set; }
    public string Name { get; set; } = "vsm";
    public List<VsmMod> Mods { get; set; } = [];
    /// <summary>Trailing directive lines after the last mod.</summary>
    public List<string> TrailingDirectives { get; set; } = [];

    public VsmChart Clone()
    {
        var clone = new VsmChart
        {
            Obj = Obj,
            Proxies = Proxies,
            Name = Name,
            Mods = Mods.Select(m => m.Clone()).ToList(),
            TrailingDirectives = [.. TrailingDirectives]
        };
        return clone;
    }
}

/// <summary>
/// Reads and writes the vivid/stasis .vsm text format used by stray-vivify and
/// MalodyV 4KSP. Normal mod line:
/// <c>beat,duration,easing,value1,value2,modname,proxy</c>.
/// Repeated mod:
/// <c>startBeat:endBeat:stepBeat,duration,easing,...</c> or
/// <c>startBeat(:endBeat:stepBeat),duration,easing,...</c>.
/// Unknown directive lines (<c>!comment</c>, <c>!text</c>, <c>!ct</c>, <c>!Part</c>, ...)
/// are preserved in order.
/// </summary>
public static class VsmText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string NormalizeNewlines(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var value = text.Replace("\r\n", "\n").Replace('\r', '\n');
        // Older LumaChart documents stored the default VSM header with literal "\n" two-character escapes.
        if (!value.Contains('\n') && value.Contains("\\n", StringComparison.Ordinal))
            value = value.Replace("\\n", "\n", StringComparison.Ordinal);
        return value;
    }

    public static VsmChart Parse(string? text, TimingMap timing, string name = "vsm")
    {
        ArgumentNullException.ThrowIfNull(timing);
        var chart = new VsmChart { Name = string.IsNullOrWhiteSpace(name) ? "vsm" : name };
        var pendingDirectives = new List<string>();
        foreach (var rawLine in NormalizeNewlines(text).Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r').Trim();
            if (line.Length == 0) continue;
            if (line[0] == '!')
            {
                var body = line[1..];
                var colon = body.IndexOf(':');
                var key = (colon >= 0 ? body[..colon] : body).Trim();
                var value = colon >= 0 ? body[(colon + 1)..].Trim() : "";
                if (key.Equals("obj", StringComparison.OrdinalIgnoreCase))
                {
                    if (value.Length > 0) chart.Obj = value;
                    continue;
                }
                if (key.Equals("proxies", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(value, NumberStyles.Integer, Inv, out var proxies))
                        chart.Proxies = Math.Clamp(proxies, 0, 64);
                    continue;
                }
                pendingDirectives.Add(line);
                continue;
            }
            if (!TryParseModLine(line, timing, out var mod))
            {
                // Keep unparsable lines (custom storyboard commands) for round-trip.
                pendingDirectives.Add(line);
                continue;
            }
            mod.DirectivesBefore = pendingDirectives;
            pendingDirectives = [];
            chart.Mods.Add(mod);
        }
        chart.TrailingDirectives = pendingDirectives;
        return chart;
    }

    private static bool TryParseModLine(string line, TimingMap timing, out VsmMod mod)
    {
        mod = new VsmMod();
        var parts = line.Split(',');
        if (parts.Length < 7) return false;
        var beatSpec = parts[0].Trim();
        if (beatSpec.Length == 0 || !TryParseNumber(parts[1], out var durationBeats)) return false;
        var easing = parts[2].Trim();
        var value1 = ParseValue(parts[3]);
        var value2 = ParseValue(parts[4]);
        var modName = parts[5].Trim();
        if (modName.Length == 0) return false;
        // A trailing comment after the proxy column (7th field) is tolerated.
        var proxyText = parts[6].Trim();
        var cut = proxyText.IndexOfAny([' ', '\t']);
        if (cut > 0) proxyText = proxyText[..cut];
        if (!int.TryParse(proxyText, NumberStyles.Integer, Inv, out var proxy)) proxy = -1;

        double startBeat;
        double endBeat = 0;
        double stepBeat = 0;
        var repeat = false;
        var open = beatSpec.IndexOf('(');
        var close = beatSpec.IndexOf(')');
        if (open >= 0)
        {
            if (!TryParseNumber(open > 0 ? beatSpec[..open] : "0", out startBeat)) return false;
            var inside = close > open ? beatSpec[(open + 1)..close] : beatSpec[(open + 1)..];
            inside = inside.Trim();
            if (inside.StartsWith(':')) inside = inside[1..];
            var inner = inside.Split(':');
            for (var i = 0; i < inner.Length; i++) inner[i] = inner[i].Trim();
            if (inner.Length < 1 || !TryParseNumber(inner[0], out endBeat)) return false;
            stepBeat = inner.Length > 1 && TryParseNumber(inner[1], out var sb) ? sb : 1;
            repeat = true;
        }
        else if (beatSpec.Contains(':'))
        {
            var fields = beatSpec.Split(':');
            for (var i = 0; i < fields.Length; i++) fields[i] = fields[i].Trim();
            if (fields.Length < 2 || !TryParseNumber(fields[0], out startBeat)) return false;
            if (!TryParseNumber(fields[1], out endBeat)) return false;
            stepBeat = fields.Length > 2 && TryParseNumber(fields[2], out var sb) ? sb : 1;
            repeat = true;
        }
        else
        {
            if (!TryParseNumber(beatSpec, out startBeat)) return false;
        }

        startBeat = ClampBeat(startBeat);
        var startMs = timing.BeatToMilliseconds(BeatPosition.FromDouble(startBeat));
        var durationMs = durationBeats > 0
            ? timing.BeatToMilliseconds(BeatPosition.FromDouble(ClampBeat(startBeat + durationBeats))) - startMs
            : 0;
        mod = new VsmMod
        {
            Time = startMs,
            Duration = Math.Max(0, durationMs),
            Easing = string.IsNullOrWhiteSpace(easing) ? "linear" : easing,
            Value1 = value1,
            Value2 = value2,
            ModName = modName,
            Proxy = Math.Clamp(proxy, -1, 64)
        };
        if (repeat)
        {
            var stepMs = stepBeat > 0
                ? timing.BeatToMilliseconds(BeatPosition.FromDouble(ClampBeat(startBeat + stepBeat))) - startMs
                : 0;
            var count = stepBeat > 0 && endBeat > startBeat + 1e-9
                ? (int)Math.Floor((endBeat - startBeat) / stepBeat + 1e-6)
                : 1;
            mod.Repeat = Math.Clamp(count, 1, 100000);
            mod.Step = Math.Max(0, stepMs);
        }
        return true;
    }

    private static double ParseValue(string text)
    {
        var value = text.Trim();
        if (value == "_" || value.Length == 0) return double.NaN;
        return TryParseNumber(value, out var number) ? number : double.NaN;
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, Inv, out value) && double.IsFinite(value);

    private static double ClampBeat(double beat) => Math.Clamp(beat, -1_000_000, 1_000_000);

    public static string Serialize(VsmChart chart, TimingMap timing)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(timing);
        var lines = new List<string>
        {
            $"!proxies: {Math.Clamp(chart.Proxies, 0, 64)}",
            $"!obj: {(string.IsNullOrWhiteSpace(chart.Obj) ? "obj_base_gimmick" : chart.Obj)}"
        };
        foreach (var mod in chart.Mods.OrderBy(m => m.Time))
        {
            lines.AddRange(mod.DirectivesBefore);
            lines.Add(FormatModLine(mod, timing));
        }
        lines.AddRange(chart.TrailingDirectives);
        return string.Join("\r\n", lines);
    }

    public static string FormatModLine(VsmMod mod, TimingMap timing)
    {
        double BeatOf(double ms) => timing.MillisecondsToBeat(Math.Clamp(ms, 0, 1e12)).Value;
        var startBeat = BeatOf(mod.Time);
        var durationBeats = Math.Max(0, BeatOf(mod.Time + Math.Max(0, mod.Duration)) - startBeat);
        var easing = string.IsNullOrWhiteSpace(mod.Easing) ? "linear" : mod.Easing;
        var v1 = FormatValue(mod.Value1);
        var v2 = FormatValue(mod.Value2);
        var proxy = mod.Proxy;
        if (mod.IsRepeat)
        {
            var stepBeat = Math.Max(0, BeatOf(mod.Time + mod.Step) - startBeat);
            // The vivid/stasis text format encodes a repeat span as start + repeat * step (the
            // duration is stored separately); the parser mirrors that rule.
            var endBeat = BeatOf(mod.Time + mod.Repeat * mod.Step);
            return $"{FormatNumber(startBeat)}:{FormatNumber(endBeat)}:{FormatNumber(stepBeat)}," +
                   $"{FormatNumber(durationBeats)},{easing},{v1},{v2},{mod.ModName},{proxy}";
        }
        return $"{FormatNumber(startBeat)},{FormatNumber(durationBeats)},{easing},{v1},{v2},{mod.ModName},{proxy}";
    }

    public static string FormatValue(double value) =>
        double.IsNaN(value) ? "_" : FormatNumber(value);

    public static string FormatNumber(double value)
    {
        if (!double.IsFinite(value)) return "0";
        if (Math.Abs(value - Math.Round(value)) < 1e-9 && Math.Abs(value) < 1e12)
            return ((long)Math.Round(value)).ToString(Inv);
        return value.ToString("0.######", Inv);
    }
}
