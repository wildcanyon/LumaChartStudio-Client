using System.Globalization;

namespace LumaChart.Core.Vivid;

/// <summary>
/// Helpers for the "4KSPSV" system: the scroll-velocity (SV) part of a 4KSP chart's
/// VSM is the <c>velocity</c> (or <c>scrollspeed</c>) modifier timeline. This type
/// collects those modifiers, edits them without dropping storyboard directives, and
/// reads/writes the Community "Custom Gimmicks" .vsv text format:
/// <c>addVelo(timeMs, velocity)</c> /
/// <c>addVeloTween(timeMs, endMs, startVelo, endVelo{, easing, step})</c>.
/// </summary>
public static class VsmSvFile
{
    public const string VelocityModName = "velocity";
    public const string ScrollSpeedModName = "scrollspeed";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool IsSvModName(string? modName) =>
        modName is VelocityModName or ScrollSpeedModName;

    /// <summary>SV modifiers of one kind (velocity / scrollspeed), sorted by time (ms).</summary>
    public static List<VsmMod> Collect(VsmChart chart, string modName = VelocityModName) =>
        chart.Mods.Where(m => string.Equals(m.ModName, modName, StringComparison.Ordinal))
            .OrderBy(m => m.Time).ToList();

    /// <summary>
    /// Removes a modifier from a chart and re-attaches its leading directive lines
    /// (!comment / !text / !ct / !Part / !content ...) to the next modifier so the
    /// storyboard structure survives SV-only edits.
    /// </summary>
    public static bool RemoveMod(VsmChart chart, VsmMod mod)
    {
        var index = chart.Mods.IndexOf(mod);
        if (index < 0) return false;
        var directives = mod.DirectivesBefore;
        chart.Mods.RemoveAt(index);
        if (directives.Count > 0)
        {
            if (index < chart.Mods.Count) chart.Mods[index].DirectivesBefore.InsertRange(0, directives);
            else chart.TrailingDirectives.InsertRange(0, directives);
        }
        return true;
    }

    /// <summary>Removes every modifier matching a predicate while preserving directive order.</summary>
    public static int RemoveWhere(VsmChart chart, Func<VsmMod, bool> predicate)
    {
        var pending = new List<string>();
        var kept = new List<VsmMod>();
        var removed = 0;
        foreach (var mod in chart.Mods)
        {
            if (predicate(mod))
            {
                removed++;
                pending.AddRange(mod.DirectivesBefore);
                continue;
            }
            if (pending.Count > 0)
            {
                mod.DirectivesBefore.InsertRange(0, pending);
                pending.Clear();
            }
            kept.Add(mod);
        }
        if (pending.Count > 0) chart.TrailingDirectives.InsertRange(0, pending);
        chart.Mods = kept;
        return removed;
    }

    /// <summary>Removes all SV modifiers of one kind (velocity / scrollspeed).</summary>
    public static int Clear(VsmChart chart, string modName = VelocityModName) =>
        RemoveWhere(chart, m => string.Equals(m.ModName, modName, StringComparison.Ordinal));

    /// <summary>Creates an instantaneous SV point (Malody-style: hold this speed until the next point).</summary>
    public static VsmMod CreatePoint(double timeMs, double velocity, string modName = VelocityModName) => new()
    {
        Time = Math.Max(0, double.IsFinite(timeMs) ? timeMs : 0),
        Duration = 0,
        Step = 0,
        Repeat = 0,
        Easing = "linear",
        Value1 = double.IsFinite(velocity) ? velocity : 1,
        Value2 = double.IsFinite(velocity) ? velocity : 1,
        ModName = modName,
        Proxy = -1
    };

    /// <summary>Creates a tweened SV segment (start speed → end speed over duration with easing).</summary>
    public static VsmMod CreateTween(double timeMs, double durationMs, double startVelocity, double endVelocity,
        string? easing = "linear", string modName = VelocityModName) => new()
    {
        Time = Math.Max(0, double.IsFinite(timeMs) ? timeMs : 0),
        Duration = Math.Max(0, double.IsFinite(durationMs) ? durationMs : 0),
        Step = 0,
        Repeat = 0,
        Easing = string.IsNullOrWhiteSpace(easing) ? "linear" : easing.Trim(),
        Value1 = double.IsFinite(startVelocity) ? startVelocity : 1,
        Value2 = double.IsFinite(endVelocity) ? endVelocity : 1,
        ModName = modName,
        Proxy = -1
    };

    // ------------------------------------------------------------------ .vsv format

    /// <summary>
    /// Parses the Custom Gimmicks .vsv format (one statement per line):
    /// <c>addVelo(time, velo)</c>, <c>addVeloTween(time, timeEnd, stVelo, edVelo{, easing, step})</c>.
    /// Times are in milliseconds. Unknown lines / comments are ignored.
    /// </summary>
    public static List<VsmMod> ParseVsv(string? text, string modName = VelocityModName)
    {
        var result = new List<VsmMod>();
        foreach (var rawLine in VsmText.NormalizeNewlines(text).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("#", StringComparison.Ordinal))
                continue;
            var open = line.IndexOf('(');
            var close = line.LastIndexOf(')');
            if (open <= 0 || close <= open) continue;
            var command = line[..open].Trim();
            var args = line[(open + 1)..close].Split(',').Select(a => a.Trim()).ToArray();
            if (command.Equals("addVelo", StringComparison.OrdinalIgnoreCase) && args.Length >= 2 &&
                TryNum(args[0], out var time) && TryNum(args[1], out var velo))
            {
                result.Add(CreatePoint(time, velo, modName));
                continue;
            }
            if (command.Equals("addVeloTween", StringComparison.OrdinalIgnoreCase) && args.Length >= 4 &&
                TryNum(args[0], out var start) && TryNum(args[1], out var startVel) &&
                TryNum(args[2], out var stVelo) && TryNum(args[3], out var edVelo))
            {
                var end = startVel;
                var startVelo = stVelo;
                var endVelo = edVelo;
                var easing = args.Length >= 5 && args[4].Length > 0 ? args[4] : "linear";
                if (end < start)
                {
                    (start, end) = (end, start);
                    (startVelo, endVelo) = (endVelo, startVelo);
                }
                result.Add(CreateTween(start, end - start, startVelo, endVelo, easing, modName));
            }
        }
        return result.OrderBy(m => m.Time).ToList();
    }

    /// <summary>Writes the current SV modifiers as .vsv statements (times in milliseconds).</summary>
    public static string WriteVsv(VsmChart chart, string modName = VelocityModName)
    {
        var lines = new List<string>();
        foreach (var mod in Collect(chart, modName))
        {
            var count = mod.IsRepeat ? Math.Min(mod.Repeat, 4096) : 1;
            for (var i = 0; i < count; i++)
            {
                var start = mod.Time + (mod.IsRepeat ? i * mod.Step : 0);
                var v1 = double.IsNaN(mod.Value1) ? 0 : mod.Value1;
                var v2 = double.IsNaN(mod.Value2) ? v1 : mod.Value2;
                if (mod.Duration <= 0.01)
                {
                    lines.Add($"addVelo({VsmText.FormatNumber(start)},{VsmText.FormatNumber(v2)})");
                }
                else
                {
                    var easing = string.IsNullOrWhiteSpace(mod.Easing) ? "linear" : mod.Easing;
                    lines.Add($"addVeloTween({VsmText.FormatNumber(start)},{VsmText.FormatNumber(start + mod.Duration)}," +
                              $"{VsmText.FormatNumber(v1)},{VsmText.FormatNumber(v2)},{easing},32)");
                }
            }
        }
        return string.Join("\r\n", lines);
    }

    private static bool TryNum(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, Inv, out value) && double.IsFinite(value);
}
