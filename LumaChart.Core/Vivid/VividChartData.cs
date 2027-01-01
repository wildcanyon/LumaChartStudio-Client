using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LumaChart.Core.IO;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;

namespace LumaChart.Core.Vivid;

/// <summary>
/// vivid/stasis 4KSP note picker state: kind (0 single, 1 bumper, 2 hold,
/// 9 EX, 10 background decoration, 11 long bumper, 12 single-lane bumper,
/// 13 flick, 20 SDVX arc/laser, 21 SDVX big/FX note), lane span 1..4, strict/mine,
/// optional color, side-color and background opacity/sound options.
/// </summary>
public readonly record struct VividNoteStyle(int Width, bool Strict, bool Mine, bool Hold)
{
    public static VividNoteStyle Default => new(1, false, false, false);

    /// <summary>0 single, 1 bumper, 2 hold, 9 EX, 10 background, 11 long bumper, 12 single bumper, 13 flick.</summary>
    public int Kind { get; init; }
    public string? Color { get; init; }
    /// <summary>Luma-only per-note editor script effect (kind 50).</summary>
    public string? ScriptEffect { get; init; }
    /// <summary>Single note: color left lanes blue / right lanes red like holds.</summary>
    public bool SideColor { get; init; }
    /// <summary>Single brush: dragging upward creates a hold ending at release point.</summary>
    public bool DragHold { get; init; }
    /// <summary>Background decoration: whether it emits key sounds.</summary>
    public bool PlaySound { get; init; } = true;
    /// <summary>Background decoration opacity: 25/50/75/100.</summary>
    public int Opacity { get; init; } = 50;
    /// <summary>Flick direction: 0 left, 1 right, 2 up, 3 down.</summary>
    public int Direction { get; init; }
    /// <summary>Background decoration rotation in degrees.</summary>
    public double Angle { get; init; }
    /// <summary>Background decoration curve amount (-100..100).</summary>
    public double Curve { get; init; }
    /// <summary>Flick follows the global direction colors (blue/red/green/purple).</summary>
    public bool FlickGlobalColor { get; init; }
    /// <summary>EX notes show the "EX" text label.</summary>
    public bool ShowExLabel { get; init; } = true;
    /// <summary>Suppress the rendered outline / selection border (colour tool "取消轮廓线").</summary>
    public bool NoOutline { get; init; }
    /// <summary>Background shape editor node: 0 start, 1 end.</summary>
    public int BgNode { get; init; }
    public double BgCenterX { get; init; } = 0.5;
    public double BgWidth { get; init; } = 0.25;
    public int BgBeforeCurve { get; init; }
    public int BgAfterCurve { get; init; }
    /// <summary>Background wave/sawtooth shape density (cycles across note height).</summary>
    public double BgWaveDensity { get; init; } = 4;
    public double BgAmpBefore { get; init; } = 1;
    public double BgAmpAfter { get; init; } = 1;
    public bool BgFreeBounds { get; init; }
    /// <summary>Background placement: arbitrary X instead of column/gap snapping.</summary>
    public bool BgFreePlacement { get; init; }
    /// <summary>SDVX arc: arbitrary X placement instead of the 8 half-lane slots.</summary>
    public bool SdvxFreePlacement { get; init; }
    /// <summary>SDVX arc: allow placing outside the 4-lane track (clipped only when off).</summary>
    public bool SdvxOutOfBounds { get; init; }
    /// <summary>SDVX arc: connect seamlessly after the previous/selected arc's end point (Luma only).</summary>
    public bool SdvxSeamless { get; init; }
    /// <summary>SDVX special audio effect id (see SdvxEffectCatalog).</summary>
    public int SdvxEffect { get; init; }
    /// <summary>SDVX effect strength percent (50..200, default 100).</summary>
    public int SdvxEffectStrength { get; init; } = 100;
    /// <summary>Bitmask of combined SDVX/Arc audio effects (bit id = enabled).</summary>
    public int SdvxEffectMask { get; init; }
    /// <summary>Backwards-compatible single effect plus combined mask (bit id = effect id).</summary>
    public int EffectiveSdvxEffectMask => (SdvxEffectMask != 0 ? SdvxEffectMask : (SdvxEffect > 0 ? 1 << SdvxEffect : 0)) & 0xFFFF;
    /// <summary>SDVX arc width in lane units (0.25..4; default 0.5 lane = 8 adjacent arcs across 4 lanes).</summary>
    public double SdvxWidthLanes { get; init; } = 0.5;
    /// <summary>SDVX note opacity percent (default 50).</summary>
    public int SdvxOpacity { get; init; } = 50;
    /// <summary>Arcive arc curve type: B, S, SO, SI, SOSO, SISI, SISO, SOSI.</summary>
    public string SdvxCurveType { get; init; } = "B";

    public static readonly string[] ArcCurveTypes = ["B", "S", "SO", "SI", "SOSO", "SISI", "SISO", "SOSI"];
    public static bool IsArcKind(int kind) => kind is 20 or 22;
    public static bool IsSdvxFamily(int kind) => kind is 20 or 21 or 22 or 23;
    public static string NormalizeArcCurveType(string? value)
    {
        var text = (value ?? "B").Trim().ToUpperInvariant();
        return ArcCurveTypes.Contains(text) ? text : "B";
    }

    public VividNoteStyle Normalized()
    {
        var kind = Kind;
        if (kind == 0 && Hold) kind = 2;
        if (kind is not (0 or 1 or 2 or 9 or 10 or 11 or 12 or 13 or 20 or 21 or 22 or 23 or 30 or 31 or 40 or 50)) kind = 0;
        var width = Math.Clamp(Width <= 0 ? 1 : Width, 1, 4);
        var strict = Strict;
        var mine = Mine;
        var inputColor = Color;
        var sideColor = SideColor;
        var dragHold = DragHold;
        var playSound = PlaySound;
        var opacity = Opacity;
        var direction = Math.Clamp(Direction, 0, 4);
        var angle = double.IsFinite(Angle) ? Math.Clamp(Angle, -360, 360) : 0;
        var curve = double.IsFinite(Curve) ? Math.Clamp(Curve, -100, 100) : 0;
        var flickGlobalColor = FlickGlobalColor;
        var showExLabel = ShowExLabel;
        var bgNode = Math.Clamp(BgNode, 0, 31);
        var bgCenterX = double.IsFinite(BgCenterX) ? BgCenterX : 0.5;
        var bgWidth = double.IsFinite(BgWidth) ? BgWidth : 0.25;
        var bgBeforeCurve = Math.Clamp(BgBeforeCurve, 0, 6);
        var bgAfterCurve = Math.Clamp(BgAfterCurve, 0, 6);
        var bgWaveDensity = double.IsFinite(BgWaveDensity) ? Math.Clamp(BgWaveDensity, 1, 64) : 4;
        var bgAmpBefore = double.IsFinite(BgAmpBefore) ? Math.Clamp(BgAmpBefore, 0, 2) : 1;
        var bgAmpAfter = double.IsFinite(BgAmpAfter) ? Math.Clamp(BgAmpAfter, 0, 2) : 1;
        var bgFreeBounds = BgFreeBounds;
        var bgFreePlacement = BgFreePlacement;
        var sdvxFreePlacement = SdvxFreePlacement;
        var sdvxOutOfBounds = SdvxOutOfBounds;
        var sdvxSeamless = SdvxSeamless;
        var sdvxEffect = Math.Clamp(SdvxEffect, 0, SdvxEffectCatalog.All.Count - 1);
        var sdvxEffectStrength = Math.Clamp(SdvxEffectStrength <= 0 ? 100 : SdvxEffectStrength, 50, 200);
        var sdvxWidthLanes = double.IsFinite(SdvxWidthLanes) ? Math.Clamp(SdvxWidthLanes, 0.25, 4) : 0.5;
        var sdvxOpacity = Math.Clamp(SdvxOpacity <= 0 ? 50 : SdvxOpacity, 5, 100);
        var sdvxCurveType = NormalizeArcCurveType(SdvxCurveType);
        var sdvxEffectMask = (SdvxEffectMask != 0 ? SdvxEffectMask : (sdvxEffect > 0 ? 1 << sdvxEffect : 0)) & 0xFFFF;
        if (sdvxEffectMask != 0) sdvxEffect = System.Numerics.BitOperations.TrailingZeroCount(sdvxEffectMask);
        switch (kind)
        {
            case 1:
                width = Math.Max(width, 2);
                break;
            case 11:
                width = Math.Clamp(width, 1, 4);
                break;
            case 30:
            case 31:
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 12:
                width = 1;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 9:
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 50:
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 40:
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#4C8DFF";
                opacity = Math.Clamp(opacity, 5, 100);
                break;
            case 10:
                strict = false;
                mine = false;
                sideColor = false;
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#4C8DFF";
                opacity = Math.Clamp(opacity, 5, 100);
                break;
            case 13:
                sideColor = false;
                dragHold = false;
                break;
            case 20:
                // SDVX arc (analog laser): Luma-only note type, B curve, free X/width.
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                sdvxWidthLanes = Math.Clamp(sdvxWidthLanes <= 0 ? 0.5 : sdvxWidthLanes, 0.25, 4);
                // No automatic left/right colouring: the explicitly chosen colour wins.
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#3EC7FF";
                break;
            case 22:
                // Arcive arc: same placement/interaction as SDVX arc with B/S/SO/SI
                // and two-half S-combination curves.
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                sdvxWidthLanes = Math.Clamp(sdvxWidthLanes <= 0 ? 0.5 : sdvxWidthLanes, 0.25, 4);
                sdvxCurveType = NormalizeArcCurveType(sdvxCurveType);
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#D58CFF";
                break;
            case 23:
                // Sky note: free-X tap on any track position; only complete overlaps matter.
                width = 1;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                sdvxFreePlacement = true;
                sdvxOutOfBounds = false;
                sdvxSeamless = false;
                sdvxWidthLanes = Math.Clamp(sdvxWidthLanes <= 0 ? 1 : sdvxWidthLanes, 0.25, 4);
                sdvxEffect = 0;
                sdvxEffectMask = 0;
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#8FE7FF";
                break;
            case 21:
                // SDVX big note (FX): spans two lanes (left pair or right pair), orange.
                width = 2;
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                sdvxFreePlacement = false;
                sdvxOutOfBounds = false;
                sdvxSeamless = false;
                sdvxWidthLanes = 2;
                // SDVX big FX note is orange unless the user picked another colour.
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#FF9A2E";
                break;
        }
        if (strict && mine) mine = false;
        if (kind != 0) sideColor = false;
        if (kind is not (0 or 2 or 10 or 11 or 13)) dragHold = false;
        if (kind is not (10 or 31 or 40))
        {
            // SDVX notes and track decorations (mask/tint) keep their per-note
            // Key-sound switch; the latter uses it to mute covered playable notes.
            if (kind is not (20 or 21 or 22 or 23 or 30 or 31)) playSound = true;
            opacity = 50;
        }
        if (kind != 13) flickGlobalColor = false;
        // 30/31 (track mask/tint) reuse Direction as the shape selector:
        // 0 square, 1 top-left triangle, 2 bottom-left triangle,
        // 3 top-right triangle, 4 bottom-right triangle. Values outside 0..4
        // fall back to the square so old/retired shapes stay valid.
        if (kind is not (13 or 30 or 31)) direction = 0;
        else if (kind is 30 or 31 && Direction is < 0 or > 4) direction = 0;
        else if (kind == 13) direction = Math.Min(direction, 3);
        if (kind is not (10 or 30 or 31 or 40))
        {
            angle = 0;
            curve = 0;
            bgNode = 0;
            bgCenterX = 0.5;
            bgWidth = 0.25;
            bgBeforeCurve = 0;
            bgAfterCurve = 0;
            bgFreeBounds = false;
            bgFreePlacement = false;
        }
        else
        {
            // Background keeps its legacy curve field; mask/tint use 0..6 for
            // arc curves and 7/8 for 音乐波形/锯齿.
            // kind 10 (背景装饰) and 30/31 (遮蔽/染色) share VividCurve 7=音乐波形 / 8=锯齿.
            curve = kind is 10 or 30 or 31 ? Math.Clamp(Math.Round(Curve), 0, 8) : 0;
            bgWidth = Math.Clamp(bgWidth, 0.02, 4);
        }
        if (kind != 9) showExLabel = true;
        if (kind is 30 or 31) angle = double.IsFinite(Angle) ? Math.Clamp(Angle, -360, 360) : 0;
        var normalizedColor = NormalizeColor(inputColor);
        return new VividNoteStyle(width, strict, mine, kind == 2)
        {
            Kind = kind,
            Color = normalizedColor,
            ScriptEffect = ScriptEffect ?? "",
            SideColor = sideColor,
            DragHold = dragHold,
            PlaySound = playSound,
            Opacity = opacity,
            Direction = direction,
            Angle = angle,
            Curve = curve,
            FlickGlobalColor = flickGlobalColor,
            ShowExLabel = showExLabel,
            NoOutline = NoOutline,
            BgNode = bgNode,
            BgCenterX = bgCenterX,
            BgWidth = bgWidth,
            BgBeforeCurve = bgBeforeCurve,
            BgAfterCurve = bgAfterCurve,
            BgWaveDensity = bgWaveDensity,
            BgAmpBefore = bgAmpBefore,
            BgAmpAfter = bgAmpAfter,
            BgFreeBounds = bgFreeBounds,
            BgFreePlacement = bgFreePlacement,
            SdvxFreePlacement = sdvxFreePlacement,
            SdvxOutOfBounds = sdvxOutOfBounds,
            SdvxSeamless = sdvxSeamless,
            SdvxEffect = sdvxEffect,
            SdvxEffectStrength = sdvxEffectStrength,
            SdvxWidthLanes = sdvxWidthLanes,
            SdvxOpacity = sdvxOpacity,
            SdvxCurveType = sdvxCurveType,
            SdvxEffectMask = kind == 23 ? 0 : sdvxEffectMask
        };
    }

    public int KindType => Normalized().Kind;

    /// <summary>Legacy simple MalodyV-compatible type (kept for callers that only distinguish 1/2-lane forms).</summary>
    public int VscType
    {
        get
        {
            var style = Normalized();
            if (style.Kind == 2) return 2;
            if (style.Kind == 21) return 1; // single 2-lane bumper (hold form handled in SerializeVsc)
            if (style.Kind is 20 or 22 or 23) return 0; // Luma-only arc/sky types
            if (style.Kind is 9 or 11) return 8;
            if (style.Kind is 1 or 12) return style.Mine ? 7 : style.Strict ? 8 : 1;
            if (style.Kind == 0) return style.Mine ? 6 : 0;
            return 0;
        }
    }

    public static VividNoteStyle FromNote(ChartNote note)
    {
        var rawType = note.VividType ?? (note.EndBeat.HasValue ? 2 : 0);
        var kind = rawType switch
        {
            1 => 1,
            2 => 2,
            6 => 0,
            7 => 1,
            8 => 1,
            9 => 9,
            10 => 10,
            11 => 11,
            12 => 12,
            13 => 13,
            20 => 20,
            21 => 21,
            22 => 22,
            23 => 23,
            30 => 30,
            31 => 31,
            40 => 40,
            50 => 50,
            _ => 0
        };
        var strict = note.VividStrict || rawType == 8;
        var mine = note.VividMine || rawType is 6 or 7;
        var width = note.VividWidth > 0
            ? note.VividWidth
            : (rawType is 1 or 7 or 8 or 21 ? 2 : 1);
        return new VividNoteStyle(width, strict, mine, kind == 2)
        {
            Kind = kind,
            Color = note.VividColor,
            ScriptEffect = note.VividScriptEffect,
            SideColor = note.VividSideColor,
            PlaySound = note.VividPlaySound,
            Opacity = note.VividOpacity,
            Direction = note.VividDirection,
            Angle = note.VividAngle,
            Curve = note.VividCurve,
            FlickGlobalColor = note.VividFlickGlobalColor,
            ShowExLabel = note.VividShowExLabel,
            NoOutline = note.VividNoOutline,
            BgNode = 0,
            BgCenterX = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5,
            BgWidth = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : 0.25,
            BgBeforeCurve = note.BgCurveBefore,
            BgAfterCurve = note.BgCurveAfter,
            BgWaveDensity = note.BgWaveDensity,
            BgAmpBefore = note.BgAmpBefore,
            BgAmpAfter = note.BgAmpAfter,
            BgFreeBounds = note.BgFreeBounds,
            BgFreePlacement = false,
            SdvxFreePlacement = note.SdvxFreePlacement,
            SdvxOutOfBounds = note.SdvxOutOfBounds,
            SdvxSeamless = note.SdvxSeamless,
            SdvxEffect = note.SdvxEffect,
            SdvxEffectStrength = note.SdvxEffectStrength > 0 ? note.SdvxEffectStrength : 100,
            SdvxWidthLanes = note.SdvxWidthLanes > 0 ? note.SdvxWidthLanes : (rawType == 21 ? 2 : rawType == 23 ? 1 : 0.5),
            SdvxOpacity = note.SdvxOpacity > 0 ? note.SdvxOpacity : 50,
            SdvxCurveType = note.SdvxCurveType,
            SdvxEffectMask = note.SdvxEffectMask
        }.Normalized();
    }

    public string Label
    {
        get
        {
            var s = Normalized();
            if (s.Kind == 23)
                return "天键 自由X" + (s.Color != null ? " " + s.Color : "");
            if (s.Kind == 22)
                return $"Arc 音弧 {s.SdvxCurveType} {s.SdvxWidthLanes:0.##}轨{s.Color}";
            if (s.Kind == 20)
                return $"SDVX 音弧 {s.SdvxWidthLanes:0.##}轨{s.Color}" +
                       (s.SdvxFreePlacement ? " 任意" : " 8槽") + (s.SdvxOutOfBounds ? " 超界" : "") +
                       (s.SdvxSeamless ? " 无缝" : "") +
                       (s.SdvxCurveType != "B" ? $" · 曲线 {s.SdvxCurveType}" : "") +
                       (s.SdvxEffect > 0 ? $" · {SdvxEffectCatalog.Name(s.SdvxEffect)}" : "");
            if (s.Kind == 21)
                return "SDVX 大音符 FX 跨两轨" + (s.Color != null ? " " + s.Color : "") + (s.SdvxEffect > 0 ? $" · {SdvxEffectCatalog.Name(s.SdvxEffect)}" : "");
            if (s.Kind is 30 or 31)
            {
                var shapeName = s.Direction switch
                {
                    1 => "左上三角", 2 => "左下三角", 3 => "右上三角", 4 => "右下三角", _ => "方形"
                };
                return s.Kind == 30
                    ? "轨道遮蔽 " + shapeName
                    : "轨道染色 " + shapeName + (s.Color != null ? " " + s.Color : "");
            }
            if (s.Kind == 10) return $"背景 宽{s.Width}";
            if (s.Kind == 40) return "多媒体装饰";
            if (s.Kind == 50)
            {
                var scriptName = (s.ScriptEffect ?? "脚本效果").Split('|')[0];
                return string.IsNullOrWhiteSpace(scriptName) ? "脚本效果" : "脚本效果 · " + scriptName;
            }
            if (s.Kind == 9) return $"EX 宽{s.Width}";
            if (s.Kind == 11) return $"长条bumper 宽{s.Width}";
            if (s.Kind == 12) return "单键bumper";
            if (s.Kind == 13) return $"flick {(s.Direction switch { 0 => "←", 1 => "→", 2 => "↑", _ => "↓" })} 宽{s.Width}";
            var prefix = s.Kind == 2 ? "长条" : s.Kind == 1 ? "bumper" : "单键";
            var style = s.Mine ? "地雷" : s.Strict ? "严判" : "";
            var color = string.IsNullOrWhiteSpace(s.Color) || s.Color == "#4C8DFF" && s.Kind == 10 ? "" : " 彩色";
            return $"{style}{prefix} 宽{s.Width}{color}";
        }
    }

    public static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var text = color.Trim();
        if (!text.StartsWith('#')) text = "#" + text;
        var hex = text[1..];
        if (hex.Length is not (6 or 8)) return null;
        foreach (var c in hex)
            if (!Uri.IsHexDigit(c)) return null;
        return "#" + hex.ToUpperInvariant();
    }
}

/// <summary>
/// Payload carried by a LumaChart working document for a MalodyV 4KSP
/// (vivid/stasis .vsc + .vsm) package. The embedded data is persisted in the
/// native Malody .mc working copy under the private "_luma_vivid" root field.
/// </summary>
/// <summary>One user-created virtual track block outside the regular track.</summary>
public sealed class VividOobTrack
{
    /// <summary>-1 = left side, +1 = right side.</summary>
    public int Side { get; set; } = -1;
    /// <summary>
    /// Virtual lane position on that side, 1..8. This is a POSITION, not a
    /// count: position 1 is the lane nearest the regular track, position 8 is
    /// the farthest. Left side position N maps to column -N; right side
    /// position N maps to column KeyCount + N - 1.
    /// </summary>
    public int Position { get; set; } = 1;
    /// <summary>Quarter offset inside the standard OOB track (0..3; one standard track = 4 quarters).</summary>
    public int SubColumn { get; set; }
    /// <summary>Width in quarter-track units (1..4; 1 = one quarter of a standard track, 4 = full track).</summary>
    public int WidthQuarters { get; set; } = 4;
    /// <summary>Stored 0-based chart beat; derived exactly from StartPoint.</summary>
    public double StartBeat { get; set; }
    /// <summary>Stored 0-based chart beat; derived exactly from EndPoint.</summary>
    public double EndBeat { get; set; } = 16;
    /// <summary>User-entered 1-based timeline line, e.g. "5" or "32,1/4"; persisted verbatim (canonicalized).</summary>
    public string StartPoint { get; set; } = "1";
    public string EndPoint { get; set; } = "17";
    /// <summary>Optional overall tint (#RRGGBB) for this OOB track segment.</summary>
    public string? TintColor { get; set; }

    /// <summary>Virtual workspace column for this side + position (keyCount-aware).</summary>
    public int ColumnFor(int keyCount)
    {
        keyCount = Math.Clamp(keyCount, 1, 20);
        var position = Math.Clamp(Position, 1, VividChartData.MaxOverflowColumnsPerSide);
        return Side < 0 ? -position : keyCount + position - 1;
    }

    public VividOobTrack Clone() => new()
    {
        Side = Side,
        Position = Position,
        SubColumn = SubColumn,
        WidthQuarters = WidthQuarters,
        StartBeat = StartBeat,
        EndBeat = EndBeat,
        StartPoint = StartPoint,
        EndPoint = EndPoint,
        TintColor = TintColor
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

    /// <summary>Repairs the persisted beat-point text from stored beats when missing or stale.</summary>
    public void EnsureMeasurePoints()
    {
        if (!VividBeatPoint.TryParseDisplay(StartPoint, out var start, out var canonicalStart) ||
            Math.Abs(start - StartBeat) > 1e-6)
        {
            StartBeat = Math.Max(0, StartBeat);
            StartPoint = VividBeatPoint.FormatDisplay(StartBeat);
        }
        else
        {
            StartBeat = start;
            StartPoint = canonicalStart;
        }
        if (!VividBeatPoint.TryParseDisplay(EndPoint, out var end, out var canonicalEnd) ||
            Math.Abs(end - EndBeat) > 1e-6)
        {
            EndBeat = Math.Max(0, EndBeat);
            EndPoint = VividBeatPoint.FormatDisplay(EndBeat);
        }
        else
        {
            EndBeat = end;
            EndPoint = canonicalEnd;
        }
    }
}

/// <summary>How ViewDistancePercent is applied in the 4KSP timeline.</summary>
public enum VividViewDistanceMode
{
    /// <summary>Default: far/near perspective (vertical beat spacing + note height change; track width stays).</summary>
    Perspective = 0,
    /// <summary>Legacy optional mode: shrink/grow the whole track horizontally.</summary>
    Scale = 1
}

/// <summary>4KSP edit flavour: MAV-compatible subset or the Luma 风味4K playground.</summary>
public enum VividChartVariant
{
    /// <summary>Official-compatible 4KSP (MalodyV / vivid/stasis MAV features only).</summary>
    Mav = 0,
    /// <summary>风味4K: all legacy 4KSP extras, and RM mode is allowed.</summary>
    Flavor4K = 1
}

public sealed class VividChartData
{
    /// <summary>Persisted mode discriminator ("mav" / "flavor4k"). Missing in old saves → legacy detection.</summary>
    public VividChartVariant Variant { get; set; } = VividChartVariant.Mav;
    /// <summary>True once a save has an explicit mode; false triggers legacy flavour detection on import.</summary>
    public bool ModeExplicit { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsFlavor4K => Variant == VividChartVariant.Flavor4K;
    public string SourceArchivePath { get; set; } = "";
    public string Prefix { get; set; } = "0/";
    public string VscEntry { get; set; } = "0/encore.vsc";
    public string VsmEntry { get; set; } = "0/encore.vsm";
    public string AudioEntry { get; set; } = "0/music.audio.ogg";
    public string JacketEntry { get; set; } = "0/jacket.jpg";
    public int SlotIndex { get; set; } = 1;
    public JsonObject InfoJson { get; set; } = [];
    public string VsmRaw { get; set; } = "!obj:obj_base_gimmick\n!proxies: 0\n";
    public Dictionary<string, string> TextFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string AudioSourcePath { get; set; } = "";
    public string JacketSourcePath { get; set; } = "";
    /// <summary>
    /// Document-wide 左右染色 switch for ordinary single notes (kind 0).
    /// Every single note follows this flag; the per-note VividSideColor is just
    /// a derived copy kept for older readers. Stored in _luma_vivid.
    /// </summary>
    public bool SingleSideColor { get; set; }
    /// <summary>事件轨道 (max 5): editor-side event lanes drawn right of the Note field / OOB columns.</summary>
    public List<VividEventTrack> EventTracks { get; set; } = [];
    /// <summary>Events placed on the event tracks (note消失/note出现/单轨变速/note抖动).</summary>
    public List<VividEvent> Events { get; set; } = [];
    public const int MaxEventTracks = VividEventTrack.MaxTracks;
    /// <summary>Hide the "超界 N" hint labels drawn at the top of OOB track segments.</summary>
    public bool HideOobLabels { get; set; }
    /// <summary>Hide the vertical 1/4 subdivision guide lines in the main and OOB tracks.</summary>
    public bool HideVerticalGuides { get; set; }
    /// <summary>Draw playable/decorative Notes above mask/tint decals (default true).</summary>
    public bool ShowNotesAboveMask { get; set; } = true;
    /// <summary>4KSP experiment: show virtual tracks outside the regular track and place notes there.</summary>
    public bool OutOfBoundsPlacementEnabled { get; set; }
    /// <summary>Experimental 取消定轨: newly placed Notes keep an arbitrary free X instead of snapping to lanes.</summary>
    public bool LaneDetachEnabled { get; set; }
    /// <summary>Experimental Luma-only 4KSP 16-track (quarter-lane) placement; charts with it never export.</summary>
    public bool SubColumnPlacementEnabled { get; set; }
    /// <summary>Experimental 16-track mode: any note may stretch horizontally across arbitrary quarter-lane slots.</summary>
    public bool SubColumnStretchEnabled { get; set; }
    public int OutOfBoundsLeftColumns { get; set; } = 1;
    public int OutOfBoundsRightColumns { get; set; } = 1;
    public double OutOfBoundsStartBeat { get; set; }
    public double OutOfBoundsEndBeat { get; set; } = 32;
    /// <summary>4KSP experiment: allow live 1–20K key count switching.</summary>
    public bool Experimental1To20K { get; set; }
    /// <summary>
    /// View distance percent (-200..200). In Perspective mode (default) positive
    /// means farther (more beats visible, smaller note height, track width
    /// unchanged) and negative means nearer. In Scale mode (legacy optional) it
    /// shrinks/grows the track width horizontally.
    /// </summary>
    public int ViewDistancePercent { get; set; }
    public VividViewDistanceMode ViewDistanceMode { get; set; } = VividViewDistanceMode.Perspective;
    /// <summary>Multiple virtual OOB track segments (side/position/line range).</summary>
    public List<VividOobTrack> OutOfBoundsTracks { get; set; } = [];

    /// <summary>Schema marker: 3 = explicit 1-based timeline line points + single-lane position (not count).</summary>
    public int OobTracksVersion { get; set; } = 6;

    public const int OobTracksCurrentVersion = 6;
    public const int MaxOverflowColumnsPerSide = 10;
    public const int MaxOobQuarterTracksPerSide = 40;
    public const int OobQuarterWidthsPerTrack = 4;

    public static bool IsWideType(int? type) => type is 1 or 6 or 7 or 8;

    /// <summary>True when a note uses a feature that is not part of the MAV 4KSP subset.</summary>
    public static bool IsFlavorOnlyNote(ChartNote note)
    {
        var kind = note.VividType ?? 0;
        return kind is 10 or 11 or 12 or 13 or 20 or 21 or 22 or 23 or 30 or 31 or 40 or 50 ||
               !string.IsNullOrWhiteSpace(note.VividScriptEffect) ||
               !string.IsNullOrWhiteSpace(note.VividGradient) ||
               !string.IsNullOrWhiteSpace(note.VividMediaData) ||
               note.OverflowColumn != 0 || note.VividSubColumn >= 0 ||
               note.VividSubWidth > 0 || note.BgFreeBounds ||
               !string.IsNullOrWhiteSpace(note.VividGlyph);
    }

    /// <summary>
    /// Legacy migration: old _luma_vivid payloads had no "mode". Keep charts
    /// that only use official MAV data in 4KSP; promote anything using Luma
    /// extras to 风味4K so no old chart loses a feature.
    /// </summary>
    public void FinalizeLegacyVariant(ChartDocument document)
    {
        if (ModeExplicit) return;
        if (Variant != VividChartVariant.Flavor4K && document.Notes.Any(n => !n.IsDraft && IsFlavorOnlyNote(n)))
            Variant = VividChartVariant.Flavor4K;
        if (document.IsRmFree && Variant != VividChartVariant.Flavor4K)
            Variant = VividChartVariant.Flavor4K;
        if (EventTracks.Count > 0 || Events.Count > 0)
            Variant = VividChartVariant.Flavor4K;
        ModeExplicit = true;
    }

    /// <summary>Event tracks clamped to the five stable slots, sorted by Index.</summary>
    public IReadOnlyList<VividEventTrack> EffectiveEventTracks()
    {
        var seen = new HashSet<int>();
        var result = new List<VividEventTrack>();
        foreach (var track in EventTracks.OrderBy(track => track.Index))
        {
            if (track.Index is < 0 or >= VividEventTrack.MaxTracks || !seen.Add(track.Index)) continue;
            result.Add(track);
            if (result.Count >= VividEventTrack.MaxTracks) break;
        }
        return result;
    }

    /// <summary>Events that belong to an existing event track and are not hidden.</summary>
    public IReadOnlyList<VividEvent> ActiveEvents()
    {
        var trackIndexes = EffectiveEventTracks().Select(track => track.Index).ToHashSet();
        return Events.Where(ev => !ev.Hidden && trackIndexes.Contains(ev.Track)).ToList();
    }

    /// <summary>Adds an event track if fewer than five exist; returns its Index, or -1 when full.</summary>
    public int AddEventTrack(string? name = null)
    {
        var existing = EffectiveEventTracks();
        if (existing.Count >= VividEventTrack.MaxTracks) return -1;
        for (var i = 0; i < VividEventTrack.MaxTracks; i++)
        {
            if (existing.Any(track => track.Index == i)) continue;
            var track = new VividEventTrack { Index = i, Name = name ?? $"事件轨道 {i + 1}" };
            EventTracks.Add(track);
            return i;
        }
        return -1;
    }

    public void NormalizeEvents()
    {
        var tracks = new List<VividEventTrack>();
        var used = new HashSet<int>();
        foreach (var track in EventTracks)
        {
            track.Normalize(track.Index);
            if (!used.Add(track.Index)) continue;
            tracks.Add(track);
            if (tracks.Count >= VividEventTrack.MaxTracks) break;
        }
        EventTracks = tracks;
        Events.RemoveAll(ev => string.IsNullOrWhiteSpace(ev.Id));
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ev in Events)
        {
            ev.Normalize();
            if (!seenIds.Add(ev.Id)) ev.Id = Guid.NewGuid().ToString("N");
        }
    }

    /// <summary>
    /// Only explicitly added OOB segments are effective. The old global
    /// left/right + beat range fields are kept solely for reading old files and
    /// never synthesize a whole-track segment.
    /// </summary>
    public IReadOnlyList<VividOobTrack> EffectiveOobTracks()
    {
        if (!OutOfBoundsPlacementEnabled) return Array.Empty<VividOobTrack>();
        return OutOfBoundsTracks
            .Where(track => double.IsFinite(track.StartBeat) && double.IsFinite(track.EndBeat) &&
                            track.StartBeat >= 0 && track.EndBeat > track.StartBeat + 1e-9)
            .ToList();
    }

    /// <summary>
    /// Perspective (far/near) vertical spacing multiplier. Positive distance
    /// percent means farther: +100% halves beat spacing, +200% quarters it;
    /// negative percent moves closer. Track horizontal width is unaffected.
    /// </summary>
    public static double ViewDistancePerspectiveScale(int percent) =>
        Math.Pow(2.0, -Math.Clamp(percent, -200, 200) / 100.0);

    /// <summary>Note-height multiplier for the far/near perspective (milder than beat spacing).</summary>
    public static double ViewDistanceNoteHeightScale(int percent)
    {
        var scale = ViewDistancePerspectiveScale(percent);
        return Math.Abs(scale - 1.0) < 1e-9 ? 1.0 : Math.Clamp(Math.Pow(scale, 0.45), 0.55, 1.45);
    }

    /// <summary>Legacy horizontal track-width multiplier used only in Scale mode.</summary>
    public static double ViewDistanceLegacyTrackScale(int percent) =>
        Math.Max(0.2, 1.0 + Math.Clamp(percent, -200, 200) / 100.0);

    /// <summary>
    /// Raised-camera vertical projection: maps a linear screen distance above
    /// the judgement line through a perspective curve toward the horizon.
    /// Positive percent = camera raised/pulled back (far beats compress, more
    /// beats fit); negative = camera closer (distance expands).
    /// </summary>
    public static double ViewDistanceProjectVertical(double linearPx, double horizonSpan, int percent)
    {
        horizonSpan = Math.Max(80.0, horizonSpan);
        percent = Math.Clamp(percent, -200, 200);
        if (percent > 0)
        {
            var k = 0.65 * (percent / 100.0);
            var q = Math.Clamp(linearPx / horizonSpan, -0.8, 40.0);
            return horizonSpan * q / Math.Max(0.05, 1.0 + k * q);
        }
        if (percent < 0) return linearPx * Math.Pow(2.0, -percent / 100.0);
        return linearPx;
    }

    /// <summary>Inverse of <see cref="ViewDistanceProjectVertical"/>.</summary>
    public static double ViewDistanceUnprojectVertical(double mappedPx, double horizonSpan, int percent)
    {
        horizonSpan = Math.Max(80.0, horizonSpan);
        percent = Math.Clamp(percent, -200, 200);
        if (percent > 0)
        {
            var k = 0.65 * (percent / 100.0);
            var denominator = horizonSpan - k * mappedPx;
            if (denominator <= horizonSpan * 0.03) return 40.0 * horizonSpan;
            return mappedPx * horizonSpan / denominator;
        }
        if (percent < 0) return mappedPx / Math.Pow(2.0, -percent / 100.0);
        return mappedPx;
    }

    /// <summary>
    /// Raised-camera horizontal/object scale at a normalized progress from the
    /// judgement line toward the horizon (0 = judgement line, 1 = top band).
    /// </summary>
    public static double ViewDistancePerspectiveScale(int percent, double progress)
    {
        percent = Math.Clamp(percent, -200, 200);
        if (percent <= 0) return 1.0;
        var t = percent / 100.0;
        var convergence = 0.55 * t / (1.0 + t);
        return Math.Clamp(1.0 / (1.0 + convergence * Math.Clamp(progress, 0, 1.6) * 1.4), 0.42, 1.0);
    }

    /// <summary>Normalized background center bounds (official track width = 1.0).</summary>
    public static (double Min, double Max) BackgroundCenterBounds(int keyCount)
    {
        keyCount = Math.Clamp(keyCount, 1, 20);
        var margin = (MaxOverflowColumnsPerSide + 4.5) / keyCount;
        return (-margin, 1.0 + margin);
    }

    public VividChartData Clone() => new()
    {
        Variant = Variant,
        ModeExplicit = ModeExplicit,
        SourceArchivePath = SourceArchivePath,
        Prefix = Prefix,
        VscEntry = VscEntry,
        VsmEntry = VsmEntry,
        AudioEntry = AudioEntry,
        JacketEntry = JacketEntry,
        SlotIndex = SlotIndex,
        InfoJson = InfoJson.DeepClone().AsObject(),
        VsmRaw = VsmRaw,
        TextFiles = new Dictionary<string, string>(TextFiles, StringComparer.OrdinalIgnoreCase),
        AudioSourcePath = AudioSourcePath,
        JacketSourcePath = JacketSourcePath,
        SingleSideColor = SingleSideColor,
        EventTracks = EventTracks.Select(track => track.Clone()).ToList(),
        Events = Events.Select(ev => ev.Clone()).ToList(),
        HideOobLabels = HideOobLabels,
        HideVerticalGuides = HideVerticalGuides,
        ShowNotesAboveMask = ShowNotesAboveMask,
        OutOfBoundsPlacementEnabled = OutOfBoundsPlacementEnabled,
        LaneDetachEnabled = LaneDetachEnabled,
        SubColumnPlacementEnabled = SubColumnPlacementEnabled,
        SubColumnStretchEnabled = SubColumnStretchEnabled,
        OutOfBoundsLeftColumns = OutOfBoundsLeftColumns,
        OutOfBoundsRightColumns = OutOfBoundsRightColumns,
        OutOfBoundsStartBeat = OutOfBoundsStartBeat,
        OutOfBoundsEndBeat = OutOfBoundsEndBeat,
        Experimental1To20K = Experimental1To20K,
        ViewDistancePercent = ViewDistancePercent,
        ViewDistanceMode = ViewDistanceMode,
        OobTracksVersion = OobTracksVersion,
        OutOfBoundsTracks = OutOfBoundsTracks.Select(track => track.Clone()).ToList()
    };

    public JsonObject ToJson()
    {
        var texts = new JsonObject();
        foreach (var pair in TextFiles) texts[pair.Key] = pair.Value;
        foreach (var track in OutOfBoundsTracks) track.EnsureMeasurePoints();
        return new JsonObject
        {
            ["mode"] = Variant == VividChartVariant.Flavor4K ? "flavor4k" : "mav",
            ["source"] = SourceArchivePath,
            ["prefix"] = Prefix,
            ["vsc"] = VscEntry,
            ["vsm"] = VsmEntry,
            ["audio"] = AudioEntry,
            ["jacket"] = JacketEntry,
            ["slot"] = SlotIndex,
            ["info"] = InfoJson.DeepClone(),
            ["vsmRaw"] = VsmRaw,
            ["texts"] = texts,
            ["audioSource"] = AudioSourcePath,
            ["jacketSource"] = JacketSourcePath,
            ["singleSideColor"] = SingleSideColor,
            ["eventTracks"] = new JsonArray(EventTracks.Select(track => (JsonNode)track.ToJson()).ToArray()),
            ["events"] = new JsonArray(Events.Select(ev => (JsonNode)ev.ToJson()).ToArray()),
            ["hideOobLabels"] = HideOobLabels,
            ["hideVerticalGuides"] = HideVerticalGuides,
            ["showNotesAboveMask"] = ShowNotesAboveMask,
            ["oobPlacement"] = OutOfBoundsPlacementEnabled,
            ["laneDetach"] = LaneDetachEnabled,
            ["subColumnPlacement"] = SubColumnPlacementEnabled,
            ["subColumnStretch"] = SubColumnStretchEnabled,
            ["oobLeft"] = OutOfBoundsLeftColumns,
            ["oobRight"] = OutOfBoundsRightColumns,
            ["oobStart"] = OutOfBoundsStartBeat,
            ["oobEnd"] = OutOfBoundsEndBeat,
            ["experimental1to20k"] = Experimental1To20K,
            ["viewDistancePercent"] = ViewDistancePercent,
            ["viewDistanceMode"] = ViewDistanceMode == VividViewDistanceMode.Scale ? "scale" : "perspective",
            ["oobTracksVersion"] = OobTracksCurrentVersion,
            ["oobTracks"] = new JsonArray(OutOfBoundsTracks.Select(track => (JsonNode)new JsonObject
            {
                ["side"] = track.Side,
                ["position"] = track.Position,
                ["subColumn"] = track.SubColumn,
                ["widthQuarters"] = track.WidthQuarters,
                // Legacy key kept mirrored for older readers; this is a lane
                // position (1..10), not a column count.
                ["columns"] = track.Position,
                ["start"] = track.StartBeat,
                ["end"] = track.EndBeat,
                ["startPoint"] = track.StartPoint,
                ["tintColor"] = track.TintColor,
                ["endPoint"] = track.EndPoint
            }).ToArray())
        };
    }

    public static VividChartData FromJson(JsonObject json)
    {
        var data = new VividChartData
        {
            EventTracks = json["eventTracks"] is JsonArray eventTracks
                ? eventTracks.OfType<JsonObject>().Select((item, index) => VividEventTrack.FromJson(item, index))
                    .OrderBy(track => track.Index).Take(VividEventTrack.MaxTracks).ToList()
                : [],
            Events = json["events"] is JsonArray events
                ? events.OfType<JsonObject>().Select(VividEvent.FromJson).ToList()
                : [],
            SourceArchivePath = ReadString(json, "source", ""),
            Prefix = ReadString(json, "prefix", "0/"),
            VscEntry = ReadString(json, "vsc", "0/encore.vsc"),
            VsmEntry = ReadString(json, "vsm", "0/encore.vsm"),
            AudioEntry = ReadString(json, "audio", "0/music.audio.ogg"),
            JacketEntry = ReadString(json, "jacket", "0/jacket.jpg"),
            SlotIndex = Math.Clamp(ReadInt(json, "slot", 4), 1, 4),
            InfoJson = json["info"]?.DeepClone() as JsonObject ?? [],
            VsmRaw = ReadString(json, "vsmRaw", "!obj:obj_base_gimmick\n!proxies: 0\n"),
            AudioSourcePath = ReadString(json, "audioSource", ""),
            JacketSourcePath = ReadString(json, "jacketSource", ""),
            SingleSideColor = json["singleSideColor"] is JsonValue sideValue && sideValue.TryGetValue<bool>(out var sideColor) && sideColor,
            HideOobLabels = json["hideOobLabels"] is JsonValue hideOobValue && hideOobValue.TryGetValue<bool>(out var hideOobOn) && hideOobOn,
            HideVerticalGuides = json["hideVerticalGuides"] is JsonValue hideGuidesValue && hideGuidesValue.TryGetValue<bool>(out var hideGuidesOn) && hideGuidesOn,
            ShowNotesAboveMask = !(json["showNotesAboveMask"] is JsonValue aboveMaskValue && aboveMaskValue.TryGetValue<bool>(out var aboveMaskOn) && !aboveMaskOn),
            OutOfBoundsPlacementEnabled = json["oobPlacement"] is JsonValue oobValue && oobValue.TryGetValue<bool>(out var oobOn) && oobOn,
            LaneDetachEnabled = json["laneDetach"] is JsonValue detachValue && detachValue.TryGetValue<bool>(out var detachOn) && detachOn,
            SubColumnPlacementEnabled = json["subColumnPlacement"] is JsonValue subValue && subValue.TryGetValue<bool>(out var subOn) && subOn,
            SubColumnStretchEnabled = json["subColumnStretch"] is JsonValue subStretchValue && subStretchValue.TryGetValue<bool>(out var subStretchOn) && subStretchOn,
            OutOfBoundsLeftColumns = Math.Clamp(ReadInt(json, "oobLeft", 1), 0, MaxOverflowColumnsPerSide),
            OutOfBoundsRightColumns = Math.Clamp(ReadInt(json, "oobRight", 1), 0, MaxOverflowColumnsPerSide),
            OutOfBoundsStartBeat = json["oobStart"] is JsonValue oobStart && oobStart.TryGetValue<double>(out var oobStartValue) && double.IsFinite(oobStartValue) ? Math.Max(0, oobStartValue) : 0,
            OutOfBoundsEndBeat = json["oobEnd"] is JsonValue oobEnd && oobEnd.TryGetValue<double>(out var oobEndValue) && double.IsFinite(oobEndValue) ? Math.Max(0, oobEndValue) : 32,
            Experimental1To20K = json["experimental1to20k"] is JsonValue wideValue && wideValue.TryGetValue<bool>(out var wideOn) && wideOn,
            ViewDistancePercent = Math.Clamp(ReadInt(json, "viewDistancePercent", 0), -200, 200),
            ViewDistanceMode = string.Equals(ReadString(json, "viewDistanceMode", "perspective"), "scale", StringComparison.OrdinalIgnoreCase)
                ? VividViewDistanceMode.Scale
                : VividViewDistanceMode.Perspective,
            OobTracksVersion = ReadInt(json, "oobTracksVersion", 0)
        };
        var modeText = ReadString(json, "mode", "").Trim().ToLowerInvariant();
        if (modeText is "flavor4k" or "flavor" or "flavour4k")
        {
            data.Variant = VividChartVariant.Flavor4K;
            data.ModeExplicit = true;
        }
        else if (modeText is "mav" or "4ksp")
        {
            data.Variant = VividChartVariant.Mav;
            data.ModeExplicit = true;
        }
        var sourceTracksVersion = data.OobTracksVersion;
        if (json["oobTracks"] is JsonArray tracksArray)
        {
            foreach (var item in tracksArray.OfType<JsonObject>())
            {
                var startBeat = Math.Max(0, ReadDouble(item, "start", 0));
                var endBeat = Math.Max(0, ReadDouble(item, "end", 16));
                var startPoint = ReadString(item, "startPoint", "");
                var endPoint = ReadString(item, "endPoint", "");
                if (sourceTracksVersion >= 6)
                {
                    // v6 stores timeline-visible 1-based beat text ("1" = beat 0).
                    if (VividBeatPoint.TryParseDisplay(startPoint, out var parsedStart, out var canonicalStart))
                    {
                        startBeat = parsedStart;
                        startPoint = canonicalStart;
                    }
                    else startPoint = VividBeatPoint.FormatDisplay(startBeat);
                    if (VividBeatPoint.TryParseDisplay(endPoint, out var parsedEnd, out var canonicalEnd))
                    {
                        endBeat = parsedEnd;
                        endPoint = canonicalEnd;
                    }
                    else endPoint = VividBeatPoint.FormatDisplay(endBeat);
                }
                else if (sourceTracksVersion == 5)
                {
                    // v5 stored direct 0-based beat text; migrate to display text (+1).
                    if (VividBeatPoint.TryParse(startPoint, out var parsedStart, out _))
                        startBeat = parsedStart;
                    if (VividBeatPoint.TryParse(endPoint, out var parsedEnd, out _))
                        endBeat = parsedEnd;
                    startPoint = VividBeatPoint.FormatDisplay(startBeat);
                    endPoint = VividBeatPoint.FormatDisplay(endBeat);
                }
                else
                {
                    // Versions <5 stored 1-based rail-line points ("5" = beat 4).
                    // Convert them to direct internal beats, then save v6 display text.
                    if (VividMeasureLine.TryParse(startPoint, out var parsedStart, out _))
                        startBeat = parsedStart;
                    if (VividMeasureLine.TryParse(endPoint, out var parsedEnd, out _))
                        endBeat = parsedEnd;
                    startPoint = VividBeatPoint.FormatDisplay(startBeat);
                    endPoint = VividBeatPoint.FormatDisplay(endBeat);
                }
                if (!double.IsFinite(startBeat) || !double.IsFinite(endBeat) || endBeat <= startBeat + 1e-9) continue;
                // Files written before the explicit-segment schema (version < 2)
                // auto-generated whole-track 0..32-beat segments. Drop those
                // defaults so they do not produce unconfigured OOB frames.
                // Explicit version 2/3 segments are loaded verbatim (including an
                // intentional 0..32 range); version 2 point text is re-parsed with
                // the corrected 1:1 timeline-line semantics (5 -> beat 4, not 16).
                var looksLikeLegacyWholeTrackDefault = sourceTracksVersion < 2 &&
                    startBeat <= 1e-9 && Math.Abs(endBeat - 32) <= 1e-6;
                if (looksLikeLegacyWholeTrackDefault) continue;
                var legacyColumns = ReadInt(item, "columns", 1);
                data.OutOfBoundsTracks.Add(new VividOobTrack
                {
                    Side = ReadInt(item, "side", -1) >= 0 ? 1 : -1,
                    Position = Math.Clamp(ReadInt(item, "position", legacyColumns), 1, MaxOverflowColumnsPerSide),
                    SubColumn = Math.Clamp(ReadInt(item, "subColumn", 0), 0, 3),
                    WidthQuarters = Math.Clamp(ReadInt(item, "widthQuarters", 4), 1, 4),
                    StartBeat = startBeat,
                    EndBeat = endBeat,
                    StartPoint = startPoint,
                    TintColor = ReadString(item, "tintColor", ""),
                    EndPoint = endPoint
                });
            }
        }
        // Never synthesize segments from the legacy global oobLeft/oobRight/
        // oobStart/oobEnd fields: OOB tracks exist only when the user adds them.
        data.OobTracksVersion = OobTracksCurrentVersion;
        // Old saves have no mode marker. A chart using any flavour-only switch
        // is moved to 风味4K; pure MAV charts stay in the compatible 4KSP mode.
        if (!data.ModeExplicit &&
            (data.OutOfBoundsPlacementEnabled || data.SubColumnPlacementEnabled || data.SubColumnStretchEnabled ||
             data.Experimental1To20K || data.ViewDistancePercent != 0 ||
             data.ViewDistanceMode != VividViewDistanceMode.Perspective || data.OutOfBoundsTracks.Count > 0 ||
             data.EventTracks.Count > 0 || data.Events.Count > 0))
        {
            data.Variant = VividChartVariant.Flavor4K;
        }
        if (json["texts"] is JsonObject texts)
        {
            foreach (var pair in texts)
                if (pair.Value is JsonValue value && value.TryGetValue<string>(out var text))
                    data.TextFiles[pair.Key] = text;
        }
        // Legacy 0.2.3 Timing → 风味4K scripts: only 单轨变速 maps onto the new
        // event tracks; the retired script effects (filters / glow / tilt / ...) are dropped.
        if (json["flavorScripts"] is JsonArray legacyScripts && legacyScripts.Count > 0)
        {
            foreach (var item in legacyScripts.OfType<JsonObject>())
            {
                var type = ReadString(item, "type", "");
                if (!type.Contains("变速", StringComparison.Ordinal)) continue;
                var trackIndex = data.EventTracks.Count > 0 ? data.EventTracks[0].Index : data.AddEventTrack("事件轨道 1");
                if (trackIndex < 0) break;
                var ev = new VividEvent
                {
                    Type = VividEventTypes.LaneSpeed,
                    Range = true,
                    Track = trackIndex,
                    Amplitude = ReadDouble(item, "amp", 1.5),
                    Lane = ReadInt(item, "lane", 0),
                    Hidden = item["hidden"] is JsonValue hiddenValue && hiddenValue.TryGetValue<bool>(out var hidden) && hidden
                };
                ev.SetStartBeat(ReadDouble(item, "start", 0));
                ev.SetEndBeat(ReadDouble(item, "end", 4));
                ev.Normalize();
                data.Events.Add(ev);
            }
            if (!data.ModeExplicit && data.Events.Count > 0) data.Variant = VividChartVariant.Flavor4K;
        }
        data.NormalizeEvents();
        return data;
    }

    public static VividChartData CreateDefault(ChartDocument document, string? audioSourcePath = null, string? jacketSourcePath = null)
    {
        var title = string.IsNullOrWhiteSpace(document.Metadata.Title) ? "Untitled" : document.Metadata.Title;
        var artist = string.IsNullOrWhiteSpace(document.Metadata.Artist) ? "Unknown Artist" : document.Metadata.Artist;
        var creator = string.IsNullOrWhiteSpace(document.Metadata.Creator) ? "guest" : document.Metadata.Creator;
        var bpm = document.Metadata.Bpm > 0 && double.IsFinite(document.Metadata.Bpm) ? document.Metadata.Bpm : 120;
        var info = new JsonObject
        {
            ["chart_id"] = SanitizeId(title),
            ["name"] = title,
            ["formatted_name"] = string.IsNullOrWhiteSpace(document.Metadata.TitleOriginal) ? title : document.Metadata.TitleOriginal,
            ["artist"] = artist,
            ["bpm_display"] = FormatNumber(bpm),
            ["version"] = "1.0.0",
            ["is_original"] = false,
            ["is_published"] = true,
            ["jacket_artist"] = "N/A",
            ["has_encore"] = false,
            // Default slot is 1 (opening) and carries the chart version as its
            // display name; the old default filled slot 4 only, which MalodyV
            // displayed as "encore 0".
            ["difficulty_constant_1"] = 0,
            ["difficulty_display_1"] = string.IsNullOrWhiteSpace(document.Metadata.Version) ? "1" : document.Metadata.Version.Trim(),
            ["note_designer_1"] = creator,
            ["difficulty_constant_2"] = 0,
            ["difficulty_display_2"] = "0",
            ["note_designer_2"] = "N/A",
            ["difficulty_constant_3"] = 0,
            ["difficulty_display_3"] = "0",
            ["note_designer_3"] = "N/A",
            ["difficulty_constant_4"] = 0,
            ["difficulty_display_4"] = "0",
            ["note_designer_4"] = "N/A",
            ["unlock"] = new JsonObject
            {
                ["type"] = 0, ["enc_type"] = 0, ["per_difficulty"] = false,
                ["hidden"] = false, ["hint"] = "", ["enc_hint"] = ""
            }
        };
        return new VividChartData
        {
            InfoJson = info,
            AudioSourcePath = audioSourcePath ?? "",
            JacketSourcePath = jacketSourcePath ?? ""
        };
    }

    internal static string FormatNumber(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    public static string SanitizeId(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name)
            builder.Append(char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_');
        var result = builder.ToString().Trim('_');
        return result.Length == 0 ? "chart" : result[..Math.Min(result.Length, 48)];
    }

    private static string ReadString(JsonObject obj, string key, string fallback) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<int>(out var integer)) return integer;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return (int)Math.Round(number);
        return fallback;
    }

    private static double ReadDouble(JsonObject obj, string key, double fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return number;
        if (value.TryGetValue<int>(out var integer)) return integer;
        if (value.TryGetValue<long>(out var longInteger)) return longInteger;
        return fallback;
    }
}

/// <summary>
/// Parser / writer for MalodyV 4KSP packages (.mcz containing vivid/stasis
/// info.json, .vsc chart, .vsm effects/storyboard and song assets).
/// </summary>
public static class VividChartSerializer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] SlotNames = ["opening", "middle", "finale", "encore"];

    public static bool IsVividArchive(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Any(entry => entry.FullName.EndsWith(".vsc", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static ChartDocument ImportMcz(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var infoEntry = entries.FirstOrDefault(e =>
            Path.GetFileName(e.FullName).Equals("info.json", StringComparison.OrdinalIgnoreCase));
        var info = infoEntry == null ? [] : ParseObject(ReadText(infoEntry));

        var vscEntries = entries.Where(e => e.FullName.EndsWith(".vsc", StringComparison.OrdinalIgnoreCase)).ToList();
        if (vscEntries.Count == 0)
            throw new NotSupportedException("该 MCZ 中没有 vivid/stasis 的 .vsc 谱面文件。");

        var explicitSlot = ReadInt(info, "slot", 0);
        var hasExplicitSlot = explicitSlot is >= 1 and <= 4;
        var preferredName = SlotNames[Math.Clamp(hasExplicitSlot ? explicitSlot : ReadInt(info, "slot", 4), 1, 4) - 1];
        var hasEncore = ReadBool(info, "has_encore", false);
        if (hasEncore && !hasExplicitSlot) preferredName = "encore";
        var slotIndex = Array.FindIndex(SlotNames, n => n.Equals(preferredName, StringComparison.OrdinalIgnoreCase)) + 1;
        if (slotIndex <= 0) slotIndex = 4;
        if (!hasEncore && !hasExplicitSlot)
        {
            var best = 0;
            for (var i = 1; i <= 4; i++)
            {
                var constant = ReadDouble(info, $"difficulty_constant_{i}", 0);
                var display = ReadString(info, $"difficulty_display_{i}", "0");
                var designer = ReadString(info, $"note_designer_{i}", "N/A");
                if (constant > 0 || display is not "0" and not "" || designer is not "N/A" and not "") best = i;
            }
            if (best > 0)
            {
                slotIndex = best;
                preferredName = SlotNames[slotIndex - 1];
            }
        }
        var chosenVsc = vscEntries.FirstOrDefault(e =>
                Path.GetFileNameWithoutExtension(e.FullName).Equals(preferredName, StringComparison.OrdinalIgnoreCase))
            ?? vscEntries.OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).First();
        var chosenStem = Path.GetFileNameWithoutExtension(chosenVsc.FullName).ToLowerInvariant();
        var matchedSlot = Array.IndexOf(SlotNames, chosenStem) + 1;
        if (matchedSlot > 0 && !hasExplicitSlot) slotIndex = matchedSlot;
        slotIndex = Math.Clamp(slotIndex, 1, 4);

        var prefix = EntryDirectory(chosenVsc.FullName);
        var vsmEntry = entries.FirstOrDefault(e => e.FullName.Equals(ChangeExtension(chosenVsc.FullName, ".vsm"), StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(e => e.FullName.EndsWith(".vsm", StringComparison.OrdinalIgnoreCase)
                                           && EntryDirectory(e.FullName).Equals(prefix, StringComparison.OrdinalIgnoreCase));
        var audioEntry = entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (e.FullName.Contains("music.audio", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".ogg", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".mp3", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".wav", StringComparison.OrdinalIgnoreCase)));
        var jacketEntry = entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(e.FullName).StartsWith("jacket", StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && (e.FullName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));

        var document = new ChartDocument
        {
            IsVivid4Ksp = true,
            KeyCount = 4,
            Vivid = new VividChartData
            {
                SourceArchivePath = Path.GetFullPath(path),
                Prefix = prefix,
                VscEntry = chosenVsc.FullName.Replace('\\', '/'),
                VsmEntry = vsmEntry?.FullName.Replace('\\', '/') ?? ChangeExtension(chosenVsc.FullName, ".vsm"),
                AudioEntry = audioEntry?.FullName.Replace('\\', '/') ?? prefix + "music.audio.ogg",
                JacketEntry = jacketEntry?.FullName.Replace('\\', '/') ?? prefix + "jacket.jpg",
                SlotIndex = slotIndex,
                InfoJson = info.DeepClone().AsObject(),
                VsmRaw = vsmEntry == null ? "!obj:obj_base_gimmick\n!proxies: 0\n" : ReadText(vsmEntry)
            }
        };
        foreach (var entry in entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                                  && e.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            document.Vivid.TextFiles[entry.FullName.Replace('\\', '/')] = ReadText(entry);

        var creatorIndex = slotIndex;
        document.Metadata = new ChartMetadata
        {
            Title = ReadString(info, "name", "Untitled"),
            TitleOriginal = ReadString(info, "formatted_name", ""),
            Artist = ReadString(info, "artist", "Unknown Artist"),
            ArtistOriginal = ReadString(info, "artist", ""),
            Creator = ReadString(info, $"note_designer_{creatorIndex}", "guest"),
            Version = ReadString(info, "version", "1.0.0"),
            AudioFile = audioEntry == null ? "" : Path.GetFileName(audioEntry.FullName),
            CoverFile = jacketEntry == null ? "" : Path.GetFileName(jacketEntry.FullName),
            Bpm = 120
        };
        ParseVsc(document, ReadText(chosenVsc));
        document.Normalize();
        return document;
    }

    /// <summary>
    /// Imports a vivid/stasis MCZ into a native Malody working .mc (with the
    /// original package embedded under _luma_vivid) and extracts the audio and
    /// jacket beside it so LumaChart's asset localizer and playtest can use them.
    /// </summary>
    public static string ImportMczToWrapper(string mczPath, string destinationDirectory)
    {
        var document = ImportMcz(mczPath);
        Directory.CreateDirectory(destinationDirectory);
        using (var zip = ZipFile.OpenRead(mczPath))
        {
            var v = document.Vivid!;
            var audio = zip.GetEntry(v.AudioEntry);
            if (audio != null)
            {
                var audioName = Path.GetFileName(v.AudioEntry);
                var target = Path.Combine(destinationDirectory, Path.GetFileName(audioName));
                audio.ExtractToFile(target, overwrite: true);
                v.AudioSourcePath = target;
                document.Metadata.AudioFile = Path.GetFileName(target);
            }
            var jacket = zip.GetEntry(v.JacketEntry);
            if (jacket != null)
            {
                var jacketName = Path.GetFileName(v.JacketEntry);
                var target = Path.Combine(destinationDirectory, jacketName);
                jacket.ExtractToFile(target, overwrite: true);
                v.JacketSourcePath = target;
                document.Metadata.CoverFile = Path.GetFileName(target);
            }
        }
        var wrapperName = (VividChartData.SanitizeId(document.Metadata.Title) + ".mc");
        var wrapperPath = Path.Combine(destinationDirectory, wrapperName);
        MalodyMcSerializer.Save(document, wrapperPath);
        return wrapperPath;
    }

    public static string SerializeVsc(ChartDocument document)
    {
        var map = new TimingMap(document.Timing);
        var rows = new List<(double Time, int Order, string Line)>();
        var order = 0;
        var timingEvents = document.Timing
            .Where(t => t.Bpm.HasValue && double.IsFinite(t.Bpm.Value) && t.Bpm.Value > 0)
            .OrderBy(t => t.Beat)
            .ToList();
        if (timingEvents.Count == 0)
            timingEvents.Add(new TimingEvent { Bpm = 120 });
        var hasZero = false;
        foreach (var timing in timingEvents)
        {
            var beat = timing.Beat.Value < 0 ? 0 : timing.Beat.Value;
            var ms = Math.Max(0, map.BeatToMilliseconds(BeatPosition.FromDouble(beat)));
            if (beat == 0) hasZero = true;
            var bpm = VividChartData.FormatNumber(timing.Bpm!.Value);
            rows.Add((ms, order++, $"{F2(ms)},3,0,b:{FormatBpmText(timing.Bpm.Value)}|t:{F2(ms)}|v:undefined|s:undefined"));
        }
        if (!hasZero)
        {
            var bpm = map.BpmAt(BeatPosition.Zero);
            rows.Add((0, -1, $"0,3,0,b:{FormatBpmText(bpm)}|t:0.00|v:undefined|s:undefined"));
        }
        foreach (var note in document.Notes.Where(n => !n.IsDraft))
        {
            var style = VividNoteStyle.FromNote(note);
            var kind = style.Kind;
            if (kind is 10 or 40) continue; // decorative background/multimedia notes never export
            if (kind == 20) continue; // SDVX arcs are Luma-only (seamless/curve not exportable)
            var width = Math.Clamp(style.Width, 1, 4);
            var ms = Math.Max(0, map.BeatToMilliseconds(note.Beat));
            var baseLane = Math.Clamp(note.Lane, 0, 4 - width);
            if (kind == 9)
            {
                // EX glowing note → strict two-lane bumper in MalodyV
                rows.Add((ms, order++, $"{F2(ms)},8,{Math.Clamp(note.Lane, 0, 2)},"));
                continue;
            }
            if (kind is 2 or 11 or 21)
            {
                // Holds, long bumpers and SDVX big holds (any span/color/strict/
                // mine style) → N ordinary holds. A single SDVX big note (no
                // EndBeat) falls through to the 2-lane bumper branch below.
                if (!note.EndBeat.HasValue || note.EndBeat.Value.CompareTo(note.Beat) <= 0)
                {
                    if (kind != 21) continue;
                }
                else
                {
                    var tail = Math.Max(ms, map.BeatToMilliseconds(note.EndBeat.Value));
                    for (var i = 0; i < width; i++)
                        rows.Add((ms, order++, $"{F2(ms)},2,{Math.Clamp(baseLane + i, 0, 3)},{F2(tail)}"));
                    continue;
                }
            }
            if (kind is 1 or 21)
            {
                if (width == 2)
                {
                    // 2-lane bumper is a native MalodyV-compatible note.
                    var bumperType = style.Mine ? 7 : style.Strict ? 8 : 1;
                    rows.Add((ms, order++, $"{F2(ms)},{bumperType},{Math.Clamp(baseLane, 0, 2)},"));
                }
                else
                {
                    // 3/4-lane Luma bumper → N ordinary single notes
                    for (var i = 0; i < width; i++)
                        rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane + i, 0, 3)},"));
                }
                continue;
            }
            // Single chips, single-lane bumpers and flicks:
            // plain/mine single-lane stays ordinary/mine single, everything
            // wider or decorative converts to N ordinary single notes.
            if (width == 1 && kind is 0 or 12 && style.Mine && kind == 0)
            {
                rows.Add((ms, order++, $"{F2(ms)},6,{Math.Clamp(baseLane, 0, 3)},"));
            }
            else if (width == 1)
            {
                rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane, 0, 3)},"));
            }
            else
            {
                for (var i = 0; i < width; i++)
                    rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane + i, 0, 3)},"));
            }
        }
        // MalodyV 4KSP paints earlier rows above later rows at the same
        // timestamp (measured against the exported Niflheimr project: putting
        // hold rows first made the hold head cover the bumper). Keep BPM rows
        // first, then bumpers (type 1/7/8) on top, ordinary singles, and holds
        // last so a bumper is always painted above a long note in MalodyV.
        static int RowPriority(string line)
        {
            var firstComma = line.IndexOf(',');
            if (firstComma < 0) return 2;
            var typeStart = firstComma + 1;
            var typeEnd = line.IndexOf(',', typeStart);
            var typeText = typeEnd < 0 ? line[typeStart..] : line[typeStart..typeEnd];
            return typeText switch
            {
                "3" => 0,
                "1" or "7" or "8" => 1,
                "2" => 3,
                _ => 2
            };
        }
        return string.Join("\n", rows
            .OrderBy(r => r.Time)
            .ThenBy(r => RowPriority(r.Line))
            .ThenBy(r => r.Order)
            .Select(r => r.Line));
    }

    public static void ExportMcz(ChartDocument document, string destinationPath)
    {
        if (!document.IsVivid4Ksp || document.Vivid == null)
            throw new InvalidOperationException("当前谱面不是 4KSP 模式，不能导出 vivid/stasis MCZ。");
        if (document.IsVividFlavor4K || document.IsRmFree)
            throw new InvalidOperationException("风味4K / RM 谱面包含 Luma 扩展，不能直接导出 4KSP(MAV)；请先转为官方 4KSP（MAV）模式（仅纯 MAV 内容）或使用 RM 导出。");
        if (document.Notes.Any(note => !note.IsDraft && VividChartData.IsFlavorOnlyNote(note)) ||
            document.Vivid.EventTracks.Count > 0 || document.Vivid.Events.Count > 0)
            throw new InvalidOperationException("谱面包含 4KSP(MAV) 不支持的扩展 Note/事件轨道事件，请切到 风味4K 或移除扩展后再导出。");
        var v = document.Vivid;
        var prefix = string.IsNullOrWhiteSpace(v.Prefix) ? "0/" : v.Prefix.Replace('\\', '/');
        if (!prefix.EndsWith('/')) prefix += "/";
        v.Prefix = prefix;
        var exportSlot = Math.Clamp(v.SlotIndex, 1, SlotNames.Length);
        var exportSlotStem = SlotNames[exportSlot - 1];
        static bool IsSlotStemEntry(string entry, string extension) =>
            SlotNames.Contains(Path.GetFileNameWithoutExtension(entry), StringComparer.OrdinalIgnoreCase) &&
            Path.GetExtension(entry).Equals(extension, StringComparison.OrdinalIgnoreCase);
        string SlotEntry(string entry, string extension)
        {
            var normalized = (entry ?? string.Empty).Replace('\\', '/');
            if (normalized.Length == 0 || IsSlotStemEntry(normalized, extension))
            {
                var slash = normalized.LastIndexOf('/');
                var dir = slash >= 0 ? normalized[..(slash + 1)] : prefix;
                return dir + exportSlotStem + extension;
            }
            return normalized;
        }
        v.VscEntry = SlotEntry(v.VscEntry, ".vsc");
        v.VsmEntry = SlotEntry(v.VsmEntry, ".vsm");
        var info = v.InfoJson.DeepClone().AsObject();
        SyncInfo(info, document, v.SlotIndex);
        var infoEntry = prefix + "info.json";
        var vscText = SerializeVsc(document);
        var destination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? ".");
        var temporary = destination + ".luma-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
            {
                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Write(string name, byte[] bytes)
                {
                    name = name.Replace('\\', '/');
                    if (!written.Add(name)) return;
                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using var stream = entry.Open();
                    stream.Write(bytes, 0, bytes.Length);
                }
                void WriteText(string name, string text) => Write(name, Utf8NoBom.GetBytes(text));

                if (!string.IsNullOrWhiteSpace(v.SourceArchivePath) && File.Exists(v.SourceArchivePath))
                {
                    try
                    {
                        using var source = ZipFile.OpenRead(v.SourceArchivePath);
                        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            v.VscEntry, v.VsmEntry, infoEntry
                        };
                        // Only one difficulty slot is exported: drop sibling
                        // slot-named .vsc/.vsm entries so MalodyV/Luma do not
                        // pick the old slot's chart file.
                        foreach (var slotName in SlotNames)
                        {
                            skip.Add(prefix + slotName + ".vsc");
                            skip.Add(prefix + slotName + ".vsm");
                        }
                        foreach (var textKey in v.TextFiles.Keys) skip.Add(textKey.Replace('\\', '/'));
                        foreach (var entry in source.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            var name = entry.FullName.Replace('\\', '/');
                            if (skip.Contains(name)) continue;
                            if (name.Equals(infoEntry, StringComparison.OrdinalIgnoreCase)) continue;
                            using var input = entry.Open();
                            using var buffer = new MemoryStream();
                            input.CopyTo(buffer);
                            Write(name, buffer.ToArray());
                        }
                    }
                    catch
                    {
                        // Source package moved/deleted; fall back to the embedded payload.
                    }
                }

                foreach (var pair in v.TextFiles)
                    WriteText(pair.Key, pair.Value ?? "");
                WriteText(v.VscEntry, vscText);
                WriteText(v.VsmEntry, string.IsNullOrEmpty(v.VsmRaw) ? "!obj:obj_base_gimmick\n!proxies: 0\n" : v.VsmRaw);
                WriteText(infoEntry, info.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

                // New charts (or moved archives) need their song and jacket
                // written directly from the localized editor assets.
                var audioName = string.IsNullOrWhiteSpace(v.AudioEntry)
                    ? prefix + "music.audio.ogg"
                    : v.AudioEntry.Replace('\\', '/');
                if (!written.Contains(audioName))
                {
                    var audioPath = ResolveAssetPath(document, v.AudioSourcePath, document.Metadata.AudioFile);
                    if (audioPath != null)
                    {
                        var audioExt = Path.GetExtension(audioPath);
                        if (!string.IsNullOrWhiteSpace(audioExt))
                            audioName = prefix + "music.audio" + audioExt.ToLowerInvariant();
                        Write(audioName, File.ReadAllBytes(audioPath));
                    }
                }
                var jacketExt = string.IsNullOrWhiteSpace(Path.GetExtension(v.JacketEntry)) ? ".jpg" : Path.GetExtension(v.JacketEntry);
                var jacketName = prefix + "jacket" + jacketExt;
                if (!written.Contains(jacketName))
                {
                    var jacketPath = ResolveAssetPath(document, v.JacketSourcePath, document.Metadata.CoverFile);
                    if (jacketPath != null)
                        Write(jacketName, File.ReadAllBytes(jacketPath));
                }
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void SyncInfo(JsonObject info, ChartDocument document, int slotIndex)
    {
        var name = string.IsNullOrWhiteSpace(document.Metadata.Title) ? "Untitled" : document.Metadata.Title;
        info["name"] = name;
        info["formatted_name"] = string.IsNullOrWhiteSpace(document.Metadata.TitleOriginal) ? name : document.Metadata.TitleOriginal;
        info["artist"] = string.IsNullOrWhiteSpace(document.Metadata.Artist) ? "Unknown Artist" : document.Metadata.Artist;
        if (!info.ContainsKey("chart_id")) info["chart_id"] = VividChartData.SanitizeId(name);
        var bpm = document.Metadata.Bpm > 0 && double.IsFinite(document.Metadata.Bpm) ? document.Metadata.Bpm : 120;
        info["bpm_display"] = VividChartData.FormatNumber(bpm);
        var slot = Math.Clamp(slotIndex, 1, 4);
        info["slot"] = slot;
        if (!info.ContainsKey($"difficulty_constant_{slot}")) info[$"difficulty_constant_{slot}"] = 0;
        if (!info.ContainsKey($"difficulty_display_{slot}") ||
            string.IsNullOrWhiteSpace(VividDifficulty.ReadString(info, $"difficulty_display_{slot}")))
            info[$"difficulty_display_{slot}"] =
                string.IsNullOrWhiteSpace(document.Metadata.Version) ? "1" : document.Metadata.Version.Trim();
        if (!info.ContainsKey($"note_designer_{slot}") ||
            string.IsNullOrWhiteSpace(VividDifficulty.ReadString(info, $"note_designer_{slot}")))
            info[$"note_designer_{slot}"] =
                string.IsNullOrWhiteSpace(document.Metadata.Creator) ? "guest" : document.Metadata.Creator.Trim();
        if (!info.ContainsKey("has_encore")) info["has_encore"] = slot == 4;
        if (!info.ContainsKey("is_original")) info["is_original"] = false;
        if (!info.ContainsKey("is_published")) info["is_published"] = true;
        if (!info.ContainsKey("version")) info["version"] = "1.0.0";
    }

    private static string? ResolveAssetPath(ChartDocument document, string explicitPath, string reference)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath)) return explicitPath;
        if (!string.IsNullOrWhiteSpace(reference))
        {
            if (Path.IsPathRooted(reference) && File.Exists(reference)) return reference;
            var baseDir = Path.GetDirectoryName(document.FilePath) ?? "";
            if (baseDir.Length > 0)
            {
                var candidate = Path.Combine(baseDir, reference);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static void ParseVsc(ChartDocument document, string text)
    {
        var timingRaw = new List<(double Time, double Bpm)>();
        var noteRows = new List<(double Time, int Kind, int Lane, double Tail, int Width, bool Strict, bool Mine)>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(',');
            if (parts.Length < 3) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, Inv, out var time)) continue;
            if (!int.TryParse(parts[1], NumberStyles.Integer, Inv, out var type)) continue;
            if (!int.TryParse(parts[2], NumberStyles.Integer, Inv, out var lane)) continue;
            var extra = parts.Length > 3 ? string.Join(',', parts.Skip(3)) : "";
            if (type == 3)
            {
                var bpmText = extra;
                var bIndex = bpmText.IndexOf("b:", StringComparison.OrdinalIgnoreCase);
                if (bIndex >= 0)
                {
                    bpmText = bpmText[(bIndex + 2)..];
                    var bar = bpmText.IndexOf('|');
                    if (bar >= 0) bpmText = bpmText[..bar];
                }
                if (double.TryParse(bpmText.Trim(), NumberStyles.Float, Inv, out var bpm) && bpm > 0 && double.IsFinite(bpm))
                    timingRaw.Add((time, bpm));
                continue;
            }
            double tail = 0;
            var width = type is 1 or 7 or 8 ? 2 : 1;
            var kind = 0;
            var strict = false;
            var mine = false;
            switch (type)
            {
                case 1:
                    kind = 1;
                    break;
                case 2:
                    kind = 2;
                    width = 1;
                    if (extra.Length == 0 || !double.TryParse(extra, NumberStyles.Float, Inv, out tail)) tail = 0;
                    break;
                case 6:
                    kind = 0;
                    mine = true;
                    width = 1;
                    break;
                case 7:
                    kind = 1;
                    mine = true;
                    break;
                case 8:
                    kind = 1;
                    strict = true;
                    break;
            }
            if (type != 2)
            {
                var widthText = extra.Trim();
                if (widthText.StartsWith("w", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(widthText[1..], NumberStyles.Integer, Inv, out var parsedWidth))
                    width = Math.Clamp(parsedWidth, 1, 4);
                if (kind == 1 && width < 2) width = 2;
            }
            noteRows.Add((time, kind, lane, tail, width, strict, mine));
        }

        if (timingRaw.Count == 0) timingRaw.Add((0, 120));
        var mergedTiming = new List<(double Time, double Bpm)>();
        foreach (var pair in timingRaw.OrderBy(t => t.Time))
        {
            if (mergedTiming.Count > 0 && Math.Abs(mergedTiming[^1].Time - pair.Time) < 0.0001)
                mergedTiming[^1] = pair;
            else
                mergedTiming.Add(pair);
        }
        if (mergedTiming[0].Time > 0.0001)
            mergedTiming.Insert(0, (0, mergedTiming[0].Bpm));

        var beat = 0d;
        var prevTime = mergedTiming[0].Time;
        var prevBpm = mergedTiming[0].Bpm;
        for (var i = 0; i < mergedTiming.Count; i++)
        {
            var (time, bpm) = mergedTiming[i];
            if (i > 0)
            {
                beat += Math.Max(0, time - prevTime) * prevBpm / 60_000d;
                prevTime = time;
                prevBpm = bpm;
            }
            document.Timing.Add(new TimingEvent
            {
                Beat = BeatPosition.FromDouble(beat),
                Bpm = bpm,
                Delay = 0
            });
        }
        document.Metadata.Bpm = mergedTiming[0].Bpm;
        var map = new TimingMap(document.Timing);
        foreach (var (time, kind, lane, tail, width, strict, mine) in noteRows.OrderBy(n => n.Time))
        {
            var note = new ChartNote
            {
                Lane = Math.Clamp(lane, 0, 4 - Math.Clamp(width, 1, 4)),
                Beat = map.MillisecondsToBeat(Math.Max(0, time)),
                VividType = kind,
                VividWidth = width,
                VividStrict = strict,
                VividMine = mine
            };
            if (kind == 2 && tail > time)
                note.EndBeat = map.MillisecondsToBeat(tail);
            document.Notes.Add(note);
        }
    }

    private static string F2(double value) => value.ToString("0.00", Inv);

    private static string FormatBpmText(double bpm) => bpm.ToString("0.0###", Inv);

    private static JsonObject ParseObject(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject ?? []; }
        catch { return []; }
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string ReadString(JsonObject obj, string key, string fallback) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static bool ReadBool(JsonObject obj, string key, bool fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<bool>(out var flag)) return flag;
        if (value.TryGetValue<int>(out var integer)) return integer != 0;
        return fallback;
    }

    private static double ReadDouble(JsonObject obj, string key, double fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return number;
        if (value.TryGetValue<int>(out var integer)) return integer;
        return fallback;
    }

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<int>(out var integer)) return integer;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return (int)Math.Round(number);
        return fallback;
    }

    private static string EntryDirectory(string entry)
    {
        var index = entry.Replace('\\', '/').LastIndexOf('/');
        return index < 0 ? "" : entry.Replace('\\', '/')[..(index + 1)];
    }

    private static string ChangeExtension(string entry, string extension)
    {
        var directory = EntryDirectory(entry);
        var name = Path.GetFileNameWithoutExtension(entry);
        return directory + name + extension;
    }

    private static readonly UTF8Encoding Utf8NoBom = new(false);
}
