using System.Globalization;
using System.Text.Json.Nodes;

namespace LumaChart.Core.Vivid;

/// <summary>
/// One "风味4K SV" script entry edited from Timing → 风味4K. Replaces the old
/// script-effect Notes (kind 50) and lives in VividChartData.FlavorScripts so it
/// is persisted with _luma_vivid and only previewed when the editor SV/VSM
/// preview switch is enabled.
/// </summary>
public sealed class VividFlavorScript
{
    public static readonly string[] PresetTypes =
    [
        "区域倒转", "单轨静止", "扩大视角", "音符横向移动", "单轨变速",
        "滤镜:黑白", "滤镜:反色", "滤镜:霓虹", "整体发光", "自定义颜色滤镜"
    ];

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double StartBeat { get; set; }
    public double EndBeat { get; set; } = 4;
    /// <summary>拍→拍显示文本 (e.g. "1" or "4,1/2"); stored alongside the exact beat so the UI mirrors VSM editing.</summary>
    public string StartPoint { get; set; } = "1";
    public string EndPoint { get; set; } = "5";
    public string Type { get; set; } = "区域倒转";
    public double Amplitude { get; set; } = 1;
    /// <summary>Seconds: ease-in duration, or one full oscillation period for 音符横向移动.</summary>
    public double Time { get; set; } = 0.5;
    public string Curve { get; set; } = "B";
    /// <summary>Seconds to smoothly restore after EndBeat (0 = immediate).</summary>
    public double Restore { get; set; }
    /// <summary>Target lane (0-based) for 单轨静止 / 单轨变速.</summary>
    public int Lane { get; set; }
    /// <summary>Colour used by 整体发光 / 自定义颜色滤镜 (#RRGGBB).</summary>
    public string Color { get; set; } = "#FFFFFF";
    public bool Hidden { get; set; }

    public VividFlavorScript Clone() => new()
    {
        Id = Id, StartBeat = StartBeat, EndBeat = EndBeat, StartPoint = StartPoint, EndPoint = EndPoint,
        Type = Type, Amplitude = Amplitude, Time = Time, Curve = Curve, Restore = Restore, Lane = Lane, Color = Color, Hidden = Hidden
    };

    public void SetStartBeat(double beat)
    {
        StartBeat = Math.Max(0, beat);
        StartPoint = VividBeatPoint.FormatDisplay(StartBeat);
    }

    public void SetEndBeat(double beat)
    {
        EndBeat = Math.Max(0, beat);
        EndPoint = VividBeatPoint.FormatDisplay(EndBeat);
    }

    /// <summary>Repairs stored display beat text from exact beats (and vice versa when valid).</summary>
    public void Normalize()
    {
        if (VividBeatPoint.TryParseDisplay(StartPoint, out var parsedStart, out var canonicalStart))
        {
            StartBeat = Math.Max(0, parsedStart);
            StartPoint = canonicalStart;
        }
        else StartPoint = VividBeatPoint.FormatDisplay(StartBeat = Math.Max(0, StartBeat));
        if (VividBeatPoint.TryParseDisplay(EndPoint, out var parsedEnd, out var canonicalEnd))
        {
            EndBeat = Math.Max(0, parsedEnd);
            EndPoint = canonicalEnd;
        }
        else EndPoint = VividBeatPoint.FormatDisplay(EndBeat = Math.Max(0, EndBeat));
        if (EndBeat <= StartBeat + 1e-6) EndBeat = StartBeat + 1;
        EndPoint = VividBeatPoint.FormatDisplay(EndBeat);
        if (string.IsNullOrWhiteSpace(Type) || !PresetTypes.Contains(Type)) Type = PresetTypes[0];
        Curve = VividNoteStyle.NormalizeArcCurveType(Curve);
        Amplitude = double.IsFinite(Amplitude) ? Math.Clamp(Amplitude, 0.05, 8) : 1;
        Time = double.IsFinite(Time) ? Math.Clamp(Time, 0.05, 60) : 0.5;
        Restore = double.IsFinite(Restore) ? Math.Clamp(Restore, 0, 600) : 0;
        Lane = Math.Clamp(Lane, 0, 19);
        Color = VividNoteStyle.NormalizeColor(Color) ?? (Type == "整体发光" ? "#FFFFFF" : "#4C8DFF");
    }

    public JsonObject ToJson()
    {
        Normalize();
        return new JsonObject
        {
            ["id"] = Id,
            ["start"] = StartBeat,
            ["end"] = EndBeat,
            ["startPoint"] = StartPoint,
            ["endPoint"] = EndPoint,
            ["type"] = Type,
            ["amp"] = Amplitude,
            ["time"] = Time,
            ["curve"] = Curve,
            ["restore"] = Restore,
            ["lane"] = Lane,
            ["color"] = Color,
            ["hidden"] = Hidden
        };
    }

    public static VividFlavorScript FromJson(JsonObject json)
    {
        var script = new VividFlavorScript
        {
            Id = ReadString(json, "id", Guid.NewGuid().ToString("N")),
            StartBeat = ReadDouble(json, "start", 0),
            EndBeat = ReadDouble(json, "end", 4),
            StartPoint = ReadString(json, "startPoint", ""),
            EndPoint = ReadString(json, "endPoint", ""),
            Type = ReadString(json, "type", "区域倒转"),
            Amplitude = ReadDouble(json, "amp", 1),
            Time = ReadDouble(json, "time", 0.5),
            Curve = ReadString(json, "curve", "B"),
            Restore = ReadDouble(json, "restore", 0),
            Lane = ReadInt(json, "lane", 0),
            Color = ReadString(json, "color", "#4C8DFF"),
            Hidden = json["hidden"] is JsonValue hidden && hidden.TryGetValue<bool>(out var hiddenValue) && hiddenValue
        };
        if (string.IsNullOrWhiteSpace(script.StartPoint))
            script.StartBeat = Math.Max(0, script.StartBeat);
        else if (VividBeatPoint.TryParseDisplay(script.StartPoint, out var parsedStart, out var canonicalStart))
        {
            script.StartBeat = parsedStart;
            script.StartPoint = canonicalStart;
        }
        if (string.IsNullOrWhiteSpace(script.EndPoint))
            script.EndBeat = Math.Max(script.StartBeat + 1, script.EndBeat);
        else if (VividBeatPoint.TryParseDisplay(script.EndPoint, out var parsedEnd, out var canonicalEnd))
        {
            script.EndBeat = parsedEnd;
            script.EndPoint = canonicalEnd;
        }
        script.Normalize();
        return script;
    }

    private static string ReadString(JsonObject obj, string name, string fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;
    private static double ReadDouble(JsonObject obj, string name, double fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : fallback;
    private static int ReadInt(JsonObject obj, string name, int fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : fallback;
}

/// <summary>Codec for the legacy kind-50 note script text: "类型|幅度=...;时间=...;曲线=...;恢复=...".</summary>
public static class VividScriptCodec
{
    public readonly record struct Spec(string Type, double Amplitude, double Time, string Curve, double Restore);

    public static Spec? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Old scripts use "类型|幅度=1;时间=0.5;曲线=B;恢复=2": parameters are
        // separated by ';' inside the part after '|'. Split both separators so
        // every parameter (not just the first) is actually read.
        var parts = text.Split(['|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;
        double amplitude = 1, time = 0.5, restore = 0;
        var curve = "B";
        foreach (var field in parts.Skip(1))
        {
            var kv = field.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2) continue;
            if (kv[0] == "曲线" || kv[0].Equals("curve", StringComparison.OrdinalIgnoreCase)) curve = kv[1];
            else if (double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
            {
                if (kv[0] == "幅度" || kv[0].Equals("amp", StringComparison.OrdinalIgnoreCase)) amplitude = number;
                else if (kv[0] == "时间" || kv[0].Equals("time", StringComparison.OrdinalIgnoreCase)) time = number;
                else if (kv[0] == "恢复" || kv[0].Equals("restore", StringComparison.OrdinalIgnoreCase)) restore = number;
            }
        }
        var type = VividFlavorScript.PresetTypes.Contains(parts[0]) ? parts[0] : parts[0];
        return new Spec(type, amplitude, time, curve, restore);
    }

    public static string Format(string type, double amplitude, double time, string curve, double restore) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{type}|幅度={amplitude:0.###};时间={time:0.###};曲线={curve};恢复={restore:0.###}");

    public static VividFlavorScript FromLegacyNote(double startBeat, double endBeat, int lane, string? text)
    {
        var spec = Parse(text) ?? new Spec(VividFlavorScript.PresetTypes[0], 1, 0.5, "B", 0);
        if (endBeat - startBeat < 0.5) endBeat = startBeat + 4;
        var script = new VividFlavorScript
        {
            Lane = lane, Type = spec.Type,
            Amplitude = spec.Amplitude, Time = spec.Time, Curve = spec.Curve, Restore = spec.Restore,
            Color = spec.Type == "整体发光" ? "#FFFFFF" : "#4C8DFF"
        };
        script.SetStartBeat(startBeat);
        script.SetEndBeat(endBeat);
        script.Normalize();
        return script;
    }
}
