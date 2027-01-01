using System.Globalization;
using System.Text.Json.Nodes;

namespace LumaChart.Core.Vivid;

/// <summary>
/// Event types available on the Luma 事件轨道 (event tracks). These events are
/// editor-side presentation effects: they preview how Notes are hidden / shown /
/// shaken, and how one lane's scroll speed changes. They live next to the Note
/// field (max five event tracks) and never share columns with Notes or OOB tracks.
/// </summary>
public static class VividEventTypes
{
    public const string NoteHide = "note消失";
    public const string NoteShow = "note出现";
    public const string LaneSpeed = "单轨变速";
    public const string NoteShake = "note抖动";

    public static readonly string[] All = [NoteHide, NoteShow, LaneSpeed, NoteShake];

    public static string Normalize(string? type)
    {
        var text = (type ?? "").Trim();
        foreach (var candidate in All)
            if (string.Equals(candidate, text, StringComparison.OrdinalIgnoreCase))
                return candidate;
        if (text.Contains("消失", StringComparison.Ordinal)) return NoteHide;
        if (text.Contains("出现", StringComparison.Ordinal)) return NoteShow;
        if (text.Contains("变速", StringComparison.Ordinal)) return LaneSpeed;
        if (text.Contains("抖动", StringComparison.Ordinal)) return NoteShake;
        return NoteHide;
    }

    public static bool IsVisibility(string? type) => type is NoteHide or NoteShow;
}

/// <summary>One event track lane (0..4) drawn to the right of the Note field / OOB columns.</summary>
public sealed class VividEventTrack
{
    public const int MaxTracks = 5;

    /// <summary>Stable slot 0..4. Track numbers shown to the user are Index + 1.</summary>
    public int Index { get; set; }
    public string Name { get; set; } = "";

    public VividEventTrack Clone() => new() { Index = Index, Name = Name };

    public void Normalize(int fallbackIndex = 0)
    {
        Index = Math.Clamp(Index < 0 ? fallbackIndex : Index, 0, MaxTracks - 1);
        Name = (Name ?? "").Trim();
        if (Name.Length > 24) Name = Name[..24];
    }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) ? $"事件轨道 {Index + 1}" : $"{Name} ({Index + 1})";

    public JsonObject ToJson() => new()
    {
        ["index"] = Index,
        ["name"] = Name
    };

    public static VividEventTrack FromJson(JsonObject json, int fallbackIndex)
    {
        var track = new VividEventTrack
        {
            Index = json["index"] is JsonValue indexValue && indexValue.TryGetValue<int>(out var index) ? index : fallbackIndex,
            Name = json["name"] is JsonValue nameValue && nameValue.TryGetValue<string>(out var name) ? name : ""
        };
        track.Normalize(fallbackIndex);
        return track;
    }
}

/// <summary>
/// A single event placed on an event track. <see cref="Range"/> distinguishes an
/// event range (StartBeat..EndBeat) from an event point (single beat at StartBeat).
/// </summary>
public sealed class VividEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Event track slot 0..4 (does not depend on the Note key count).</summary>
    public int Track { get; set; }
    public string Type { get; set; } = VividEventTypes.NoteHide;
    public bool Range { get; set; }
    public double StartBeat { get; set; }
    public double EndBeat { get; set; }
    public string StartPoint { get; set; } = "";
    public string EndPoint { get; set; } = "";
    /// <summary>单轨变速: speed multiplier. note抖动: shake strength in pixels.</summary>
    public double Amplitude { get; set; } = 1;
    /// <summary>Target lane (0-based) or -1 = every lane. 单轨变速 always targets one lane.</summary>
    public int Lane { get; set; } = -1;
    public bool Hidden { get; set; }

    public VividEvent Clone() => new()
    {
        Id = Id, Track = Track, Type = Type, Range = Range, StartBeat = StartBeat, EndBeat = EndBeat,
        StartPoint = StartPoint, EndPoint = EndPoint, Amplitude = Amplitude, Lane = Lane, Hidden = Hidden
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

    public void Normalize()
    {
        Track = Math.Clamp(Track, 0, VividEventTrack.MaxTracks - 1);
        Type = VividEventTypes.Normalize(Type);
        if (VividBeatPoint.TryParseDisplay(StartPoint, out var parsedStart, out var canonicalStart))
        {
            StartBeat = Math.Max(0, parsedStart);
            StartPoint = canonicalStart;
        }
        else StartPoint = VividBeatPoint.FormatDisplay(StartBeat = double.IsFinite(StartBeat) ? Math.Max(0, StartBeat) : 0);

        if (VividBeatPoint.TryParseDisplay(EndPoint, out var parsedEnd, out var canonicalEnd))
        {
            EndBeat = Math.Max(0, parsedEnd);
            EndPoint = canonicalEnd;
        }
        else EndPoint = VividBeatPoint.FormatDisplay(EndBeat = double.IsFinite(EndBeat) ? Math.Max(0, EndBeat) : StartBeat);

        if (!Range)
        {
            EndBeat = StartBeat;
            EndPoint = StartPoint;
        }
        else if (EndBeat < StartBeat)
        {
            (StartBeat, EndBeat) = (EndBeat, StartBeat);
            StartPoint = VividBeatPoint.FormatDisplay(StartBeat);
            EndPoint = VividBeatPoint.FormatDisplay(EndBeat);
        }
        if (Range && EndBeat <= StartBeat + 1e-6)
        {
            EndBeat = StartBeat + 1;
            EndPoint = VividBeatPoint.FormatDisplay(EndBeat);
        }

        Amplitude = double.IsFinite(Amplitude) ? Amplitude : 1;
        if (Type == VividEventTypes.LaneSpeed) Amplitude = Math.Clamp(Amplitude, 0.1, 8);
        else if (Type == VividEventTypes.NoteShake) Amplitude = Math.Clamp(Amplitude, 0, 100);
        else Amplitude = 1;

        Lane = Math.Clamp(Lane < 0 ? -1 : Lane, -1, 19);
        if (Type == VividEventTypes.LaneSpeed && Lane < 0) Lane = 0;
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
    }

    public JsonObject ToJson()
    {
        Normalize();
        return new JsonObject
        {
            ["id"] = Id,
            ["track"] = Track,
            ["type"] = Type,
            ["range"] = Range,
            ["start"] = StartBeat,
            ["end"] = EndBeat,
            ["startPoint"] = StartPoint,
            ["endPoint"] = EndPoint,
            ["amp"] = Amplitude,
            ["lane"] = Lane,
            ["hidden"] = Hidden
        };
    }

    public static VividEvent FromJson(JsonObject json)
    {
        var ev = new VividEvent
        {
            Id = ReadString(json, "id", Guid.NewGuid().ToString("N")),
            Track = ReadInt(json, "track", 0),
            Type = ReadString(json, "type", VividEventTypes.NoteHide),
            Range = json["range"] is JsonValue rangeValue && rangeValue.TryGetValue<bool>(out var range) && range,
            StartBeat = ReadDouble(json, "start", 0),
            EndBeat = ReadDouble(json, "end", 0),
            StartPoint = ReadString(json, "startPoint", ""),
            EndPoint = ReadString(json, "endPoint", ""),
            Amplitude = ReadDouble(json, "amp", 1),
            Lane = ReadInt(json, "lane", -1),
            Hidden = json["hidden"] is JsonValue hiddenValue && hiddenValue.TryGetValue<bool>(out var hidden) && hidden
        };
        // Old/partial JSON without "range": decide by beat span.
        if (json["range"] is null) ev.Range = ev.EndBeat > ev.StartBeat + 1e-6;
        ev.Normalize();
        return ev;
    }

    private static string ReadString(JsonObject obj, string name, string fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static double ReadDouble(JsonObject obj, string name, double fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : fallback;

    private static int ReadInt(JsonObject obj, string name, int fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : fallback;
}

/// <summary>
/// Pure evaluation of event tracks, shared by the editor timeline, the playtest
/// preview and tests. Every value is a real-time state computed at the playhead
/// beat (MDT-style event tracks): crossing a point changes the state from that
/// instant on, ranges only apply while the playhead is inside them, and the
/// preview updates immediately as the red line moves / playback advances.
///  - note消失 / note出现 toggle the visibility state from a point's beat onward
///    (later point overrides; 出现 wins on the same beat). Ranges hide / show while
///    the playhead is inside [StartBeat, EndBeat] and override the point state there
///    (出现 wins when both cover the playhead).
///  - 单轨变速 points set the lane's scroll factor from their beat onward (later
///    points override, like MDT speed levels); ranges override while inside.
///  - note抖动 shakes every note of the targeted lane(s) while the playhead is
///    inside the range (a point covers the one beat after its beat).
/// </summary>
public static class VividEventEvaluator
{
    private const double Eps = 1e-6;

    public static bool AppliesToLane(VividEvent ev, int lane) => ev.Lane < 0 || ev.Lane == lane;

    /// <summary>
    /// Real-time note visibility state at the playhead (MDT-style event track):
    /// the playhead beat is the only time input. 事件点 note消失/note出现 switch the
    /// state from their beat onward (a later point overrides; 出现 wins on the same
    /// beat). 事件区间 消失/出现 only apply while the playhead is inside the range and
    /// override the point state there (出现 wins when both cover the playhead).
    /// The state applies to every Note drawn on the timeline / playtest, so notes
    /// vanish the instant the red line crosses a 消失 event and return on 出现.
    /// </summary>
    public static bool IsNoteHidden(IReadOnlyList<VividEvent> events, double playheadBeat, int lane)
    {
        var visible = true;
        foreach (var ev in events
                     .Where(e => !e.Hidden && !e.Range && VividEventTypes.IsVisibility(e.Type) && AppliesToLane(e, lane))
                     .OrderBy(e => e.StartBeat)
                     .ThenBy(e => e.Type == VividEventTypes.NoteShow ? 1 : 0))
        {
            if (ev.StartBeat > playheadBeat + Eps) break;
            visible = ev.Type == VividEventTypes.NoteShow;
        }

        var rangeShow = false;
        var rangeHide = false;
        foreach (var ev in events)
        {
            if (ev.Hidden || !ev.Range || !VividEventTypes.IsVisibility(ev.Type) || !AppliesToLane(ev, lane)) continue;
            var endBeat = Math.Max(ev.StartBeat, ev.EndBeat);
            if (playheadBeat < ev.StartBeat - Eps || playheadBeat > endBeat + Eps) continue;
            if (ev.Type == VividEventTypes.NoteShow) rangeShow = true;
            else rangeHide = true;
        }
        if (rangeShow) return false;
        if (rangeHide) return true;
        return !visible;
    }

    /// <summary>
    /// Real-time scroll factor for one lane at the playhead. 事件点 单轨变速 set the
    /// lane's factor from their beat onward (later points override, like MDT's
    /// speed-level events); ranges override only while the playhead is inside them.
    /// </summary>
    public static double LaneSpeedFactor(IReadOnlyList<VividEvent> events, int lane, double playheadBeat)
    {
        var factor = 1.0;
        foreach (var ev in events.OrderBy(e => e.StartBeat))
        {
            if (ev.Hidden || ev.Type != VividEventTypes.LaneSpeed || ev.Lane != lane) continue;
            if (!ev.Range)
            {
                if (ev.StartBeat <= playheadBeat + Eps) factor = ev.Amplitude;
                continue;
            }
            if (playheadBeat >= ev.StartBeat - Eps && playheadBeat <= Math.Max(ev.StartBeat, ev.EndBeat) + Eps)
                factor = ev.Amplitude;
        }
        return Math.Clamp(factor, 0.1, 8);
    }

    /// <summary>
    /// Strongest note-jitter event active at the playhead. A range is active while
    /// the playhead is inside [StartBeat, EndBeat]; a point is active for the one
    /// beat after its beat (same window the editor always used for a point burst).
    /// </summary>
    public static double ShakeAmplitudeAt(IReadOnlyList<VividEvent> events, double playheadBeat, int lane, out double anchorBeat)
    {
        anchorBeat = 0;
        var best = 0.0;
        foreach (var ev in events)
        {
            if (ev.Hidden || ev.Type != VividEventTypes.NoteShake || !AppliesToLane(ev, lane)) continue;
            var endBeat = ev.Range ? Math.Max(ev.StartBeat, ev.EndBeat) : ev.StartBeat + 1.0;
            if (playheadBeat < ev.StartBeat - Eps || playheadBeat > endBeat + Eps) continue;
            if (ev.Amplitude > best)
            {
                best = ev.Amplitude;
                anchorBeat = ev.StartBeat;
            }
        }
        return best;
    }

    /// <summary>Animated horizontal offset (px) for a note while a 抖动 event is active.</summary>
    public static double ShakeOffsetPx(double playheadBeat, double noteBeat, double amplitude, double anchorBeat)
    {
        if (amplitude <= 0) return 0;
        return amplitude * Math.Sin((playheadBeat - anchorBeat) * Math.PI * 4.0 + noteBeat * 1.7);
    }

    /// <summary>Real-time horizontal note jitter offset (px) at the playhead.</summary>
    public static double ShakeOffsetPx(IReadOnlyList<VividEvent> events, double playheadBeat, int lane, double noteBeat)
    {
        var amplitude = ShakeAmplitudeAt(events, playheadBeat, lane, out var anchorBeat);
        return amplitude <= 0 ? 0 : ShakeOffsetPx(playheadBeat, noteBeat, amplitude, anchorBeat);
    }

    /// <summary>Snapshot of every event-track effect for one lane at one playhead position.</summary>
    public readonly record struct VividEventFrame(
        bool NotesHidden, double LaneSpeedFactor, double ShakeAmplitude, double ShakeAnchorBeat);

    public static VividEventFrame EvaluateFrame(IReadOnlyList<VividEvent> events, int lane, double playheadBeat)
    {
        var shake = ShakeAmplitudeAt(events, playheadBeat, lane, out var anchorBeat);
        return new VividEventFrame(
            IsNoteHidden(events, playheadBeat, lane),
            LaneSpeedFactor(events, lane, playheadBeat),
            shake,
            anchorBeat);
    }
}

/// <summary>Legacy kind-50 script text: "类型|幅度=...;时间=...;曲线=...;恢复=..." (read-only migration).</summary>
public static class VividLegacyScript
{
    public readonly record struct Spec(string Type, double Amplitude, double Time, string Curve, double Restore);

    public static Spec? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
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
        return new Spec(parts[0].Trim(), amplitude, time, curve, restore);
    }
}
