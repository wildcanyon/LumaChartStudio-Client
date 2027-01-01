using System.Text.Json.Nodes;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;

namespace LumaChart.Core.Models;

public enum TimingEffectKind { Scroll, Jump, HS, Sign, Custom }

public sealed class TimingEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public BeatPosition Beat { get; set; } = BeatPosition.Zero;
    public double? Bpm { get; set; }
    public double Delay { get; set; }
    public TimingEffectKind? Effect { get; set; }
    public double EffectValue { get; set; } = 1;
    /// <summary>The exact JSON number entered by the mapper (for example 1 versus 1.0).</summary>
    public string EffectValueText { get; set; } = "";
    /// <summary>Field name used when Effect is Custom. Known effects derive their canonical name.</summary>
    public string EffectFieldName { get; set; } = "";
    public JsonObject? UnknownData { get; set; }
    /// <summary>Runtime-only creator identity used by multiplayer rooms.</summary>
    public long OnlineCreatorUserId { get; set; }

    public TimingEvent Clone() => new()
    {
        Id = Id,
        Beat = Beat,
        Bpm = Bpm,
        Delay = Delay,
        Effect = Effect,
        EffectValue = EffectValue,
        EffectValueText = EffectValueText,
        EffectFieldName = EffectFieldName,
        UnknownData = UnknownData?.DeepClone().AsObject()
        , OnlineCreatorUserId = OnlineCreatorUserId
    };
}

/// <summary>Background shape node: beat position, normalized center X/width and curve to the next node.</summary>
public sealed class VividBgNode
{
    public double Beat { get; set; } = double.NaN;
    public double X { get; set; } = 0.5;
    public double Width { get; set; } = 0.25;
    public int CurveAfter { get; set; }
    public VividBgNode Clone() => new() { Beat = Beat, X = X, Width = Width, CurveAfter = CurveAfter };
}

public sealed class ChartNote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Lane { get; set; }
    public BeatPosition Beat { get; set; } = BeatPosition.Zero;
    public BeatPosition? EndBeat { get; set; }
    public string? Sound { get; set; }
    public int Volume { get; set; } = 100;
    public int Group { get; set; }
    /// <summary>Editor-only scratch note. DraftColumn is relative to the first official lane.</summary>
    public bool IsDraft { get; set; }
    public int DraftColumn { get; set; }
    /// <summary>
    /// MalodyV RM Free note data. Null <see cref="RmKind"/> means this is an
    /// ordinary key-mode note. When a document is in RM Free mode every official
    /// note carries an RM kind; the native timeline draws and edits the same
    /// ChartNote objects instead of maintaining a second chart model.
    /// </summary>
    public RmNoteKind? RmKind { get; set; }
    /// <summary>Free horizontal position 0..255; -1 derives the lane centre.</summary>
    public int RmX { get; set; } = RmFreeRules.RmXUnset;
    /// <summary>Flick length in lane-width units (1..9), exported as width % 10.</summary>
    public int RmFlickUnits { get; set; } = 1;
    /// <summary>Absolute slide waypoints (head excluded). Empty for non-slides.</summary>
    public List<RmSlidePoint>? RmSlidePoints { get; set; }
    /// <summary>
    /// Per-polyline editor Key-sound switches: horizontal head step, middle
    /// horizontal steps, and horizontal tail step. Exported as ksh/ksm/kst
    /// (omitted when true) so a LumaChart round-trip keeps the authored state.
    /// </summary>
    public bool RmKeysoundHead { get; set; } = true;
    public bool RmKeysoundMiddle { get; set; } = true;
    public bool RmKeysoundTail { get; set; } = true;
    /// <summary>
    /// 折线分组颜色（UnknownData["luma_rm_color"]，#RRGGBB；null = 默认绿色
    /// 外观）。只在折线开始放置时决定，之后直到折线结束都不改变；随 RM MC
    /// 往返，MalodyV 会忽略这个未知字段。
    /// </summary>
    public string? RmSlideColor =>
        UnknownData?[RmFreeRules.SlideColorKey] is JsonValue value &&
        value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? RmFreeRules.NormalizeSlideColor(text)
            : null;
    /// <summary>Sets (or clears, when null/blank) the 折线分组颜色 stored in UnknownData.</summary>
    public void SetRmSlideColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            UnknownData?.Remove(RmFreeRules.SlideColorKey);
            return;
        }
        UnknownData ??= new JsonObject();
        UnknownData[RmFreeRules.SlideColorKey] = RmFreeRules.NormalizeSlideColor(color);
    }
    /// <summary>vivid/stasis 4KSP note type from .vsc (0 tap, 1 wide, 2 hold, 6/7/8 special).</summary>
    public int? VividType { get; set; }
    /// <summary>vivid/stasis lane span: 1..4 lanes covered by this note.</summary>
    public int VividWidth { get; set; }
    /// <summary>Experimental 4KSP Luma-only quarter-lane placement (0..3 inside the parent lane).</summary>
    public int VividSubColumn { get; set; } = -1;
    /// <summary>Experimental 4KSP Luma-only horizontal stretch in quarter-lane slots (0 = default span).</summary>
    public int VividSubWidth { get; set; }
    /// <summary>Tint decoration (kind 31) front/back width in quarter-lane slots (0 = use VividSubWidth).</summary>
    public int DecalWidthStartQuarters { get; set; }
    public int DecalWidthEndQuarters { get; set; }
    /// <summary>LumaChart/4KSP strict-style overlay (S): inner frame; single/hold exported as normal.</summary>
    public bool VividStrict { get; set; }
    /// <summary>LumaChart/4KSP mine style (B) for any span/kind.</summary>
    public bool VividMine { get; set; }
    /// <summary>Optional custom note color (#RRGGBB / #AARRGGBB); null keeps the VS default.</summary>
    public string? VividColor { get; set; }
    /// <summary>Optional multi-stop gradient: "#RRGGBB@0,#RRGGBB@0.5,#RRGGBB@1" (positions 0..1, ARGB accepted).</summary>
    public string VividGradient { get; set; } = "";
    /// <summary>Luma-only per-note script effect: "effect|amp=...|time=...|curve=B|restore=...".</summary>
    public string VividScriptEffect { get; set; } = "";
    /// <summary>Single note uses the blue/red left-right hold coloring.</summary>
    public bool VividSideColor { get; set; }
    /// <summary>Background decoration emits key sounds.</summary>
    public bool VividPlaySound { get; set; } = true;
    /// <summary>Background opacity percent: 25/50/75/100.</summary>
    public int VividOpacity { get; set; } = 50;
    /// <summary>True when the user explicitly set opacity in the colour tool; default-50 notes (decorations) keep legacy appearance.</summary>
    public bool VividOpacityExplicit { get; set; }
    /// <summary>Optional head opacity percent (-1 = use <see cref="VividOpacity"/>).</summary>
    public int VividOpacityHead { get; set; } = -1;
    /// <summary>Optional tail opacity percent (-1 = use <see cref="VividOpacity"/>).</summary>
    public int VividOpacityTail { get; set; } = -1;
    /// <summary>Per-gradient-stop opacity percentages, comma separated in gradient-stop order.</summary>
    public string VividGradientOpacities { get; set; } = "";
    /// <summary>Colour tool option: do not draw the note outline/selection border (default off on notes; colour tool defaults the checkbox to on when applying).</summary>
    public bool VividNoOutline { get; set; }
    /// <summary>Flick direction: 0 left, 1 right, 2 up, 3 down.</summary>
    public int VividDirection { get; set; }
    public double VividAngle { get; set; }
    public double VividCurve { get; set; }
    /// <summary>Quick-decoration glyph rendered on a background decoration note (letter/digit/symbol).</summary>
    public string VividGlyph { get; set; } = "";
    /// <summary>Relative scale of <see cref="VividGlyph"/> (1 = one lane-height glyph).</summary>
    public double VividGlyphScale { get; set; } = 1.0;
    /// <summary>Horizontal stretch of a glyph (1 = natural aspect; independent of height scale).</summary>
    public double VividGlyphScaleX { get; set; } = 1.0;
    /// <summary>Glyph uses the angular, straight-edged style chosen in quick decoration placement.</summary>
    public bool VividGlyphStraight { get; set; }
    /// <summary>Explicit glyph font family chosen in quick decoration; empty = automatic CJK-aware fallback.</summary>
    public string VividGlyphFontFamily { get; set; } = "";
    /// <summary>Glyph rendering form: 0 = auto (outline geometry, fallback to colored text), 1 = geometry, 2 = colored text.</summary>
    public int VividGlyphRenderMode { get; set; }
    /// <summary>Multimedia decoration (VividType 40): base64 image/gif bytes embedded in the chart.</summary>
    public string VividMediaData { get; set; } = "";
    /// <summary>Original file name of the multimedia decoration, for display only.</summary>
    public string VividMediaName { get; set; } = "";
    /// <summary>Apply the decoration color as a tint over the multimedia image.</summary>
    public bool VividMediaTint { get; set; }
    /// <summary>Tint concentration percent (0..100).</summary>
    public int VividMediaTintStrength { get; set; } = 100;
    public bool VividFlickGlobalColor { get; set; }
    public bool VividShowExLabel { get; set; } = true;
    /// <summary>Background shape node centers (0..1 across track; may exceed with free bounds).</summary>
    public double BgStartX { get; set; } = double.NaN;
    /// <summary>Experimental 取消定轨: arbitrary horizontal center (normalized 0..1 of full track; NaN = use Lane).</summary>
    public double FreeX { get; set; } = double.NaN;
    public double BgEndX { get; set; } = double.NaN;
    public double BgStartWidth { get; set; } = double.NaN;
    public double BgEndWidth { get; set; } = double.NaN;
    public int BgCurveBefore { get; set; }
    public int BgCurveAfter { get; set; }
    public double BgWaveDensity { get; set; } = 4;
    public double BgAmpBefore { get; set; } = 1;
    public double BgAmpAfter { get; set; } = 1;
    public bool BgFreeBounds { get; set; }
    public List<VividBgNode>? BgNodes { get; set; }
    /// <summary>SDVX arc (VividType 20): arbitrary X placement (else 8 half-lane slots).</summary>
    public bool SdvxFreePlacement { get; set; }
    /// <summary>SDVX arc (VividType 20): allow out-of-track X.</summary>
    public bool SdvxOutOfBounds { get; set; }
    /// <summary>SDVX arc (VividType 20): seamless chaining flag (Luma-only, never exported).</summary>
    public bool SdvxSeamless { get; set; }
    /// <summary>SDVX special audio effect preset id (see SdvxEffectCatalog).</summary>
    public int SdvxEffect { get; set; }
    /// <summary>SDVX effect strength percent (50..200, default 100).</summary>
    public int SdvxEffectStrength { get; set; } = 100;
    /// <summary>Bitmask of combined special audio effects (bit id = enabled).</summary>
    public int SdvxEffectMask { get; set; }
    /// <summary>SDVX arc width in lane units (default 0.5 lane = 8 adjacent arcs across 4 lanes).</summary>
    public double SdvxWidthLanes { get; set; } = 0.5;
    /// <summary>SDVX note opacity percent (default 50).</summary>
    public int SdvxOpacity { get; set; } = 50;
    /// <summary>Arcive arc curve type (B/S/SO/SI/SOSO/SISI/SISO/SOSI).</summary>
    public string SdvxCurveType { get; set; } = "B";
    /// <summary>Luma 4KSP experiment: absolute virtual column outside 0..KeyCount-1 (0 = regular).</summary>
    public int OverflowColumn { get; set; }
    /// <summary>EX glowing note; exported by MalodyV as a strict two-lane bumper.</summary>
    public bool VividEx => VividType == 9;
    /// <summary>Decorative background note (VividType 10); multimedia uses the tint-note layer (VividType 40).</summary>
    public bool VividBackground => VividType == 10;
    public bool IsRmNote => RmKind.HasValue;
    public int EffectiveRmX(int keyCount) =>
        RmX is >= RmFreeRules.SlideOobMinX and <= RmFreeRules.SlideOobMaxX
            ? RmX
            : RmFreeRules.XForLane(keyCount, Math.Clamp(Lane, 0, Math.Max(0, keyCount - 1)));
    public JsonObject? UnknownData { get; set; }
    /// <summary>Runtime-only creator identity used by multiplayer rooms.</summary>
    public long OnlineCreatorUserId { get; set; }

    /// <summary>
    /// 短于 <see cref="MinimumHoldLength"/> 的 endbeat 不算长条。
    /// Malody 谱面里确实存在「endbeat 只晚 1/200 拍」的写法（如 Another Xronixle 的
    /// beat 385 双押），Malody 的编辑器和游戏都把它显示成普通 note；如果这里按长条算，
    /// 它会渲染成一片比像素还薄的面，而且时间轴上"头部"和"面尾"落在同一个点上，
    /// 一次普通点击就会被当成"把面尾拖到头部"，把它缩成 Tap（数据丢失）。
    /// 只有显示与判定走这个口径，endbeat 本身仍然原样保留、原样写回。
    /// </summary>
    public bool IsHold =>
        EndBeat.HasValue && EndBeat.Value.Value - Beat.Value > MinimumHoldLength;

    /// <summary>1/100 拍：166 BPM 下约 2 毫秒，比一帧还短，不可能是要按住的长度。</summary>
    public const double MinimumHoldLength = 0.01;

    public ChartNote Clone() => new()
    {
        Id = Id,
        Lane = Lane,
        Beat = Beat,
        EndBeat = EndBeat,
        Sound = Sound,
        Volume = Volume,
        Group = Group,
        IsDraft = IsDraft,
        DraftColumn = DraftColumn,
        RmKind = RmKind,
        RmX = RmX,
        RmFlickUnits = RmFlickUnits,
        RmSlidePoints = RmSlidePoints?.Select(point => point.Clone()).ToList(),
        RmKeysoundHead = RmKeysoundHead,
        RmKeysoundMiddle = RmKeysoundMiddle,
        RmKeysoundTail = RmKeysoundTail,
        VividType = VividType,
        VividWidth = VividWidth,
        VividSubColumn = VividSubColumn,
        VividSubWidth = VividSubWidth,
        DecalWidthStartQuarters = DecalWidthStartQuarters,
        DecalWidthEndQuarters = DecalWidthEndQuarters,
        VividStrict = VividStrict,
        VividMine = VividMine,
        VividColor = VividColor,
        VividGradient = VividGradient,
        VividScriptEffect = VividScriptEffect,
        VividSideColor = VividSideColor,
        VividPlaySound = VividPlaySound,
        VividOpacity = VividOpacity,
        VividOpacityExplicit = VividOpacityExplicit,
        VividOpacityHead = VividOpacityHead,
        VividOpacityTail = VividOpacityTail,
        VividGradientOpacities = VividGradientOpacities,
        VividNoOutline = VividNoOutline,
        VividDirection = VividDirection,
        VividAngle = VividAngle,
        VividCurve = VividCurve,
        VividGlyph = VividGlyph,
        VividGlyphScale = VividGlyphScale,
        VividGlyphScaleX = VividGlyphScaleX,
        VividGlyphStraight = VividGlyphStraight,
        VividGlyphFontFamily = VividGlyphFontFamily,
        VividGlyphRenderMode = VividGlyphRenderMode,
        VividMediaData = VividMediaData,
        VividMediaName = VividMediaName,
        VividMediaTint = VividMediaTint,
        VividMediaTintStrength = VividMediaTintStrength,
        VividFlickGlobalColor = VividFlickGlobalColor,
        VividShowExLabel = VividShowExLabel,
        BgStartX = BgStartX,
        FreeX = FreeX,
        BgEndX = BgEndX,
        BgStartWidth = BgStartWidth,
        BgEndWidth = BgEndWidth,
        BgCurveBefore = BgCurveBefore,
        BgCurveAfter = BgCurveAfter,
        BgWaveDensity = BgWaveDensity,
        BgAmpBefore = BgAmpBefore,
        BgAmpAfter = BgAmpAfter,
        BgFreeBounds = BgFreeBounds,
        BgNodes = BgNodes?.Select(node => node.Clone()).ToList(),
        SdvxFreePlacement = SdvxFreePlacement,
        SdvxOutOfBounds = SdvxOutOfBounds,
        SdvxSeamless = SdvxSeamless,
        SdvxEffect = SdvxEffect,
        SdvxEffectStrength = SdvxEffectStrength,
        SdvxEffectMask = SdvxEffectMask,
        SdvxWidthLanes = SdvxWidthLanes,
        SdvxOpacity = SdvxOpacity,
        SdvxCurveType = SdvxCurveType,
        OverflowColumn = OverflowColumn,
        UnknownData = UnknownData?.DeepClone().AsObject()
        , OnlineCreatorUserId = OnlineCreatorUserId
    };
}

public sealed class ChartMetadata
{
    public string Title { get; set; } = "Untitled";
    public string TitleOriginal { get; set; } = "";
    public string Artist { get; set; } = "Unknown Artist";
    public string ArtistOriginal { get; set; } = "";
    public string Creator { get; set; } = "guest";
    public string Version { get; set; } = "Normal";
    public string AudioFile { get; set; } = "";
    public string CoverFile { get; set; } = "";
    public string BackgroundFile { get; set; } = "";
    /// <summary>Malody .mc meta.video: background video file in the chart folder (key / RM modes).</summary>
    public string VideoFile { get; set; } = "";
    /// <summary>Malody .mc meta.bga: storyboard BGA script (.uis) in the chart folder (key / RM modes).</summary>
    public string StoryboardFile { get; set; } = "";
    /// <summary>Luma video alignment offset (ms): videoTime = chart/audioTime + offset, stored in meta._luma_video_offset.</summary>
    public double VideoOffsetMs { get; set; }
    /// <summary>ffmpeg-trimmed/padded copy of the background video used by the MalodyV playback skin (meta._luma_playback_video).</summary>
    public string PlaybackVideoFile { get; set; } = "";
    /// <summary>MalodyV .asm skin file (protobuf SkinFile) stored in meta.mode_ext.skin; carries storyboard layers for playback.</summary>
    public string StoryboardSkinFile { get; set; } = "";
    /// <summary>Editor-only looping background media (video or animated GIF/WebP). Empty falls back to BackgroundFile.</summary>
    public string EditorBackgroundMediaFile { get; set; } = "";
    /// <summary>Editor background layer opacity percent (0..100).</summary>
    public int EditorBackgroundOpacity { get; set; } = 100;
    /// <summary>Editor background brightness percent (0..200, 100 = unchanged).</summary>
    public int EditorBackgroundBrightness { get; set; } = 100;
    /// <summary>Editor background tint colour (#RRGGBB) and strength percent (0..100).</summary>
    public string EditorBackgroundTint { get; set; } = "#4C8DFF";
    public int EditorBackgroundTintPercent { get; set; }
    /// <summary>Loop video/GIF editing background; when false it freezes on the current frame.</summary>
    public bool EditorBackgroundLoop { get; set; } = true;
    /// <summary>Play editor background media; when false only the paused poster/static layer is shown.</summary>
    public bool EditorBackgroundPlaying { get; set; } = true;
    public int PreviewTime { get; set; }
    /// <summary>Chart-level reference BPM used by editor metadata and speed compensation.</summary>
    public double Bpm { get; set; } = 120;
    /// <summary>osu! difficulty setting retained for osu round-trips and Rework analysis.</summary>
    public double OverallDifficulty { get; set; } = 8;
    /// <summary>osu! HP drain setting retained for osu round-trips.</summary>
    public double HpDrainRate { get; set; } = 8;
    /// <summary>
    /// 折线超界 (RM slide out of bounds): when true RM polylines may be placed
    /// with X outside the 0..255 track (MalodyV reads and autoplays these values).
    /// Available for RM Free charts (plain RM mode and 风味4K + RM). Persisted in
    /// meta._luma_rm_slide_oob.
    /// </summary>
    public bool RmSlideOutOfBoundsEnabled { get; set; }
    /// <summary>
    /// RM 折线分组：开启后新放置的 RM 折线带分组颜色（meta._luma_rm_slide_group）。
    /// </summary>
    public bool RmSlideGroupingEnabled { get; set; }
    /// <summary>
    /// RM 折线分组放置颜色：默认蓝 (#4C8DFF) / 红 (#FF5C5C)，保存于
    /// meta._luma_rm_slide_color（缺失时按蓝色）。
    /// </summary>
    public string RmSlideGroupColor { get; set; } = RmFreeRules.SlideGroupBlue;
    /// <summary>
    /// 放置 RM 折线时是否同时把折线加入当前放置分组（meta._luma_rm_slide_group_add）。
    /// </summary>
    public bool RmSlideGroupAddToGroup { get; set; }

    public ChartMetadata Clone() => (ChartMetadata)MemberwiseClone();
}

public sealed class ChartDocument
{
    /// <summary>
    /// Largest Timing BPM retained by normalization. Malody and osu! charts use
    /// very fast segments as teleport/scroll tricks, so the old 10000 ceiling
    /// deleted real data and re-timed every later note with the previous BPM.
    /// Anything above this bound is clamped instead: the segment was already
    /// near-instant, while TimingMap arithmetic and osu! beatLength text stay
    /// finite and round-trippable.
    /// </summary>
    public const double MaximumTimingBpm = 1_000_000;

    /// <summary>Upper bound of the chart-level reference BPM edited in the metadata form.</summary>
    public const double MaximumMetadataBpm = 10_000;

    public ChartMetadata Metadata { get; set; } = new();
    public int KeyCount { get; set; } = 4;
    /// <summary>True when the chart is authored/saved as MalodyV Slide Free RM (mode 7).</summary>
    public bool IsRmFree { get; set; }
    /// <summary>True when the chart is edited/exported as MalodyV 4KSP (vivid/stasis .vsc + .vsm).</summary>
    public bool IsVivid4Ksp { get; set; }
    /// <summary>True for the official-compatibility 4KSP (MAV) subset; false for legacy/flavor charts.</summary>
    public bool IsVividMav => IsVivid4Ksp && Vivid?.IsFlavor4K != true;
    /// <summary>True for the Luma "风味4K" editor mode (vivid extras + optional RM).</summary>
    public bool IsVividFlavor4K => IsVivid4Ksp && Vivid?.IsFlavor4K == true;
    public VividChartData? Vivid { get; set; }
    public int RmBarBegin { get; set; }
    public List<ChartNote> Notes { get; set; } = [];
    public List<TimingEvent> Timing { get; set; } = [new() { Bpm = 120 }];
    public JsonObject UnknownRoot { get; set; } = [];
    public JsonObject UnknownMeta { get; set; } = [];
    public JsonObject UnknownSong { get; set; } = [];
    public JsonObject UnknownModeExt { get; set; } = [];
    public List<JsonObject> UnknownEffects { get; set; } = [];
    public List<JsonObject> UnknownNotes { get; set; } = [];
    public string? FilePath { get; set; }

    public double EndBeat => Math.Max(32, Notes.Count == 0 ? 32 : Notes.Max(n => n.EndBeat?.Value ?? n.Beat.Value) + 4);

    public ChartDocument Clone() => new()
    {
        Metadata = Metadata.Clone(),
        KeyCount = KeyCount,
        IsRmFree = IsRmFree,
        IsVivid4Ksp = IsVivid4Ksp,
        Vivid = Vivid?.Clone(),
        RmBarBegin = RmBarBegin,
        Notes = Notes.Select(n => n.Clone()).ToList(),
        Timing = Timing.Select(t => t.Clone()).ToList(),
        UnknownRoot = UnknownRoot.DeepClone().AsObject(),
        UnknownMeta = UnknownMeta.DeepClone().AsObject(),
        UnknownSong = UnknownSong.DeepClone().AsObject(),
        UnknownModeExt = UnknownModeExt.DeepClone().AsObject(),
        UnknownEffects = UnknownEffects.Select(e => e.DeepClone().AsObject()).ToList(),
        UnknownNotes = UnknownNotes.Select(e => e.DeepClone().AsObject()).ToList(),
        FilePath = FilePath
    };

    private int ResolveVividKeyCount(int keyCount)
    {
        // 4KSP (MAV) is strictly 4 lanes. 风味4K keeps the experimental 1-20K
        // option and also allows RM's 4K/5K/6K widths when RM is active.
        if (Vivid?.IsFlavor4K != true) return 4;
        if (Vivid.Experimental1To20K) return Math.Clamp(keyCount, 1, 20);
        if (IsRmFree) return Math.Clamp(keyCount, 4, 6);
        return 4;
    }

    public void Normalize()
    {
        KeyCount = Math.Clamp(KeyCount, 1, 20);
        Metadata.PreviewTime = Math.Max(0, Metadata.PreviewTime);
        Metadata.OverallDifficulty = double.IsFinite(Metadata.OverallDifficulty)
            ? Math.Clamp(Metadata.OverallDifficulty, 0, 10)
            : 8;
        Metadata.HpDrainRate = double.IsFinite(Metadata.HpDrainRate)
            ? Math.Clamp(Metadata.HpDrainRate, 0, 10)
            : 8;
        if (IsVivid4Ksp && Vivid != null) Vivid.FinalizeLegacyVariant(this);
        // Old kind-50 script Notes are retired together with Timing → 风味4K scripts:
        // only 单轨变速 entries migrate to the new 事件轨道; the rest leave the Note list.
        if (IsVivid4Ksp && Vivid != null)
        {
            var scriptNotes = Notes.Where(n => !n.IsDraft && n.VividType == 50).ToList();
            if (scriptNotes.Count > 0)
            {
                foreach (var scriptNote in scriptNotes)
                {
                    var legacy = VividLegacyScript.Parse(scriptNote.VividScriptEffect);
                    if (legacy is not { } spec || !spec.Type.Contains("变速", StringComparison.Ordinal)) continue;
                    var trackIndex = Vivid.EventTracks.Count > 0
                        ? Vivid.EffectiveEventTracks()[0].Index
                        : Vivid.AddEventTrack("事件轨道 1");
                    if (trackIndex < 0) continue;
                    var ev = new VividEvent
                    {
                        Type = VividEventTypes.LaneSpeed, Range = true, Track = trackIndex,
                        Amplitude = spec.Amplitude, Lane = Math.Clamp(scriptNote.Lane, 0, 19)
                    };
                    var endBeat = scriptNote.EndBeat?.Value ?? scriptNote.Beat.Value + 4;
                    if (endBeat - scriptNote.Beat.Value < 0.5) endBeat = scriptNote.Beat.Value + 4;
                    ev.SetStartBeat(scriptNote.Beat.Value);
                    ev.SetEndBeat(endBeat);
                    ev.Normalize();
                    Vivid.Events.Add(ev);
                }
                Notes.RemoveAll(n => n.VividType == 50);
            }
            Vivid.NormalizeEvents();
        }
        if (IsVivid4Ksp) KeyCount = ResolveVividKeyCount(KeyCount);
        Notes.RemoveAll(n => (!n.IsDraft && (n.Lane < 0 || n.Lane >= KeyCount)) || n.Beat.Value < 0);
        if (IsVivid4Ksp)
        {
            KeyCount = ResolveVividKeyCount(KeyCount);
            foreach (var vividNote in Notes.Where(n => !n.IsDraft))
            {
                var style = VividNoteStyle.FromNote(vividNote);
                // 30/31 are track decoration strips (mask / tint). They use the
                // same beat range model as holds so a dragged strip survives
                // every Normalize/save round-trip instead of collapsing to one cell.
                var needsEnd = style.Kind is 2 or 10 or 11 or 20 or 22 or 30 or 31 or 40 or 50;
                // Script effect Notes need a real time span: upgrade the old 1-subdivision
                // default (0.25 beat) to one full bar (4 beats); shorter spans stay editable.
                if (style.Kind == 50 && (!vividNote.EndBeat.HasValue ||
                    vividNote.EndBeat.Value.Value - vividNote.Beat.Value < 0.5))
                    vividNote.EndBeat = BeatPosition.FromDouble(vividNote.Beat.Value + 4);
                if (needsEnd && (!vividNote.EndBeat.HasValue || vividNote.EndBeat.Value.CompareTo(vividNote.Beat) < 0
                                 || (style.Kind is not (20 or 22) && vividNote.EndBeat.Value.CompareTo(vividNote.Beat) == 0)))
                {
                    if (style.Kind == 2)
                        style = style with { Kind = 0, Hold = false };
                    else if (style.Kind is 20 or 22)
                    {
                        // Horizontal SDVX arcs legitimately have EndBeat == Beat;
                        // only a missing or backwards end is repaired.
                        vividNote.EndBeat = vividNote.EndBeat.HasValue
                            ? vividNote.Beat
                            : BeatPosition.FromDouble(vividNote.Beat.Value + 0.25);
                    }
                    else
                        vividNote.EndBeat = BeatPosition.FromDouble(vividNote.Beat.Value + 0.25);
                }
                // SDVX arcs (20) allow horizontal endBeat == beat; big notes (21)
                // are optional holds, so their EndBeat must survive normalization.
                if (!needsEnd && style.Kind != 21) vividNote.EndBeat = null;
                // 左右染色 is a chart-wide switch for ordinary single notes:
                // every single note follows Vivid.SingleSideColor instead of a
                // stale per-note copy.
                style = style with { SideColor = style.Kind == 0 && (Vivid?.SingleSideColor ?? false) };
                vividNote.VividType = style.Kind;
                vividNote.VividWidth = style.Width;
                vividNote.VividStrict = style.Strict;
                vividNote.VividMine = style.Mine;
                vividNote.VividColor = style.Color;
                vividNote.VividSideColor = style.SideColor;
                vividNote.VividPlaySound = style.PlaySound;
                vividNote.VividOpacity = style.Opacity;
                vividNote.VividDirection = style.Direction;
                vividNote.VividAngle = style.Angle;
                vividNote.VividCurve = style.Curve;
                vividNote.VividFlickGlobalColor = style.FlickGlobalColor;
                vividNote.VividShowExLabel = style.ShowExLabel;
                vividNote.VividNoOutline = style.NoOutline;
                vividNote.DecalWidthStartQuarters = Math.Clamp(vividNote.DecalWidthStartQuarters, 0, 16);
                vividNote.DecalWidthEndQuarters = Math.Clamp(vividNote.DecalWidthEndQuarters, 0, 16);
                vividNote.VividAngle = style.Kind is 10 or 40 or 30 or 31 ? style.Angle : 0;
                vividNote.VividCurve = style.Kind is 10 or 40 or 30 or 31 ? style.Curve : 0;
                vividNote.VividScriptEffect = style.ScriptEffect ?? "";
                vividNote.SdvxFreePlacement = style.SdvxFreePlacement;
                vividNote.SdvxOutOfBounds = style.SdvxOutOfBounds;
                vividNote.SdvxSeamless = style.SdvxSeamless;
                vividNote.SdvxEffect = style.SdvxEffect;
                vividNote.SdvxEffectStrength = style.SdvxEffectStrength;
                vividNote.SdvxEffectMask = style.EffectiveSdvxEffectMask;
                vividNote.SdvxWidthLanes = style.SdvxWidthLanes;
                vividNote.SdvxOpacity = style.SdvxOpacity;
                vividNote.SdvxCurveType = style.SdvxCurveType;
                if (style.Kind == 20) vividNote.VividColor = string.IsNullOrWhiteSpace(vividNote.VividColor) ? "#3EC7FF" : vividNote.VividColor;
                if (style.Kind == 21) vividNote.VividColor = string.IsNullOrWhiteSpace(vividNote.VividColor) ? "#FF9A2E" : vividNote.VividColor;
                if (style.Kind == 22) vividNote.VividColor = string.IsNullOrWhiteSpace(vividNote.VividColor) ? "#D58CFF" : vividNote.VividColor;
                if (style.Kind == 23) vividNote.VividColor = string.IsNullOrWhiteSpace(vividNote.VividColor) ? "#8FE7FF" : vividNote.VividColor;
                if (style.Kind is 20 or 22)
                {
                    var arcWidth = Math.Clamp(style.SdvxWidthLanes, 0.25, 4) / 4.0;
                    if (!double.IsFinite(vividNote.BgStartX)) vividNote.BgStartX = 0.5;
                    if (!double.IsFinite(vividNote.BgEndX)) vividNote.BgEndX = vividNote.BgStartX;
                    vividNote.BgStartWidth = arcWidth;
                    vividNote.BgEndWidth = arcWidth;
                    vividNote.BgCurveBefore = 0;
                    vividNote.BgCurveAfter = 0;
                    vividNote.BgFreeBounds = style.SdvxOutOfBounds;
                    vividNote.BgNodes = null;
                    if (style.SdvxOutOfBounds)
                    {
                        var (arcMinX, arcMaxX) = VividChartData.BackgroundCenterBounds(KeyCount);
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, arcMinX, arcMaxX);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, arcMinX, arcMaxX);
                    }
                    else
                    {
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, 0, 1);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, 0, 1);
                    }
                }
                if (style.Kind == 21)
                {
                    vividNote.VividWidth = 2;
                    vividNote.Lane = vividNote.Lane >= 2 ? 2 : 0;
                }
                if (style.Kind == 23)
                {
                    var skyWidth = Math.Clamp(style.SdvxWidthLanes, 0.25, 4) / 4.0;
                    if (!double.IsFinite(vividNote.BgStartX)) vividNote.BgStartX = (vividNote.Lane + 0.5) / 4.0;
                    if (vividNote.OverflowColumn != 0)
                    {
                        vividNote.BgStartX = Math.Clamp((vividNote.OverflowColumn + 0.5) / Math.Max(1, KeyCount), -1, 2);
                    }
                    else vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, 0, 1);
                    vividNote.BgEndX = vividNote.BgStartX;
                    vividNote.BgStartWidth = skyWidth;
                    vividNote.BgEndWidth = skyWidth;
                    vividNote.BgFreeBounds = false;
                    vividNote.BgNodes = null;
                    vividNote.VividWidth = 1;
                    vividNote.EndBeat = null;
                    vividNote.Lane = Math.Clamp((int)Math.Floor(vividNote.BgStartX * 4), 0, 3);
                    vividNote.SdvxFreePlacement = true;
                    vividNote.SdvxOutOfBounds = false;
                    vividNote.SdvxSeamless = false;
                }
                if (style.Kind is 10 or 40)
                {
                    // Background decorations on a virtual/overflow column keep
                    // their own shape and center. Their coordinates are normalized
                    // to the official track width (1.0) so the same nodes can span
                    // regular and virtual columns without snapping one edge back
                    // into the regular track.
                    if (vividNote.OverflowColumn != 0 || style.Kind == 40) vividNote.BgFreeBounds = true;
                    var keyCount = Math.Max(1, KeyCount);
                    var overflowCenter = (vividNote.OverflowColumn + 0.5) / keyCount;
                    var fallbackCenter = vividNote.OverflowColumn != 0
                        ? overflowCenter
                        : (vividNote.Lane + style.Width / 2.0) / keyCount;
                    var fallbackWidth = vividNote.OverflowColumn != 0
                        ? 1.0 / keyCount
                        : style.Width / keyCount;
                    if (!double.IsFinite(vividNote.BgStartX)) vividNote.BgStartX = fallbackCenter;
                    if (!double.IsFinite(vividNote.BgEndX)) vividNote.BgEndX = vividNote.BgStartX;
                    if (!double.IsFinite(vividNote.BgStartWidth)) vividNote.BgStartWidth = fallbackWidth;
                    if (!double.IsFinite(vividNote.BgEndWidth)) vividNote.BgEndWidth = vividNote.BgStartWidth;
                    vividNote.BgStartWidth = Math.Clamp(vividNote.BgStartWidth, 0.02, 4);
                    vividNote.BgEndWidth = Math.Clamp(vividNote.BgEndWidth, 0.02, 4);
                    var (minBgX, maxBgX) = VividChartData.BackgroundCenterBounds(keyCount);
                    if (!vividNote.BgFreeBounds)
                    {
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, 0, 1);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, 0, 1);
                        vividNote.BgStartWidth = Math.Min(vividNote.BgStartWidth, 1);
                        vividNote.BgEndWidth = Math.Min(vividNote.BgEndWidth, 1);
                    }
                    else
                    {
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, minBgX, maxBgX);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, minBgX, maxBgX);
                    }
                    vividNote.BgCurveBefore = Math.Clamp(vividNote.BgCurveBefore, 0, 6);
                    vividNote.BgCurveAfter = Math.Clamp(vividNote.BgCurveAfter, 0, 6);
                    vividNote.BgWaveDensity = double.IsFinite(vividNote.BgWaveDensity) ? Math.Clamp(vividNote.BgWaveDensity, 1, 64) : 4;
                    vividNote.BgAmpBefore = double.IsFinite(vividNote.BgAmpBefore) ? Math.Clamp(vividNote.BgAmpBefore, 0, 2) : 1;
                    vividNote.BgAmpAfter = double.IsFinite(vividNote.BgAmpAfter) ? Math.Clamp(vividNote.BgAmpAfter, 0, 2) : 1;
                    if (vividNote.BgNodes is not { Count: >= 2 })
                    {
                        vividNote.BgNodes =
                        [
                            new VividBgNode
                            {
                                Beat = vividNote.Beat.Value,
                                X = vividNote.BgStartX,
                                Width = vividNote.BgStartWidth,
                                CurveAfter = vividNote.BgCurveBefore
                            },
                            new VividBgNode
                            {
                                Beat = (vividNote.EndBeat ?? vividNote.Beat).Value,
                                X = vividNote.BgEndX,
                                Width = vividNote.BgEndWidth,
                                CurveAfter = vividNote.BgCurveAfter
                            }
                        ];
                    }
                    var validNodes = vividNote.BgNodes
                        .Where(node => double.IsFinite(node.Beat) && node.Beat >= 0)
                        .OrderBy(node => node.Beat).ToList();
                    if (validNodes.Count < 2) validNodes = vividNote.BgNodes;
                    for (var ni = 0; ni < validNodes.Count; ni++)
                    {
                        var node = validNodes[ni];
                        node.Width = Math.Clamp(node.Width, 0.02, vividNote.BgFreeBounds ? 4 : 1);
                        if (vividNote.BgFreeBounds)
                            node.X = Math.Clamp(node.X, minBgX, maxBgX);
                        else
                        {
                            var half = node.Width / 2;
                            node.X = Math.Clamp(node.X, half, 1 - half);
                        }
                        node.CurveAfter = Math.Clamp(node.CurveAfter, 0, 6);
                    }
                    var requestedEndBeat = vividNote.EndBeat?.Value;
                    if (validNodes.Count >= 2 && requestedEndBeat.HasValue &&
                        Math.Abs(requestedEndBeat.Value - validNodes[^1].Beat) > 1e-9 &&
                        requestedEndBeat.Value > validNodes[0].Beat + 1e-9)
                    {
                        // A held tail resize updates EndBeat; make the last node
                        // follow it, trimming any intermediate nodes beyond it.
                        var lastNode = validNodes[^1];
                        var before = validNodes.Where(n => !ReferenceEquals(n, lastNode) &&
                                                           n.Beat < requestedEndBeat.Value - 1e-9).ToList();
                        if (before.Count == 0) before.Add(validNodes[0]);
                        lastNode.Beat = requestedEndBeat.Value;
                        before.Add(lastNode);
                        before.Sort((a, b) => a.Beat.CompareTo(b.Beat));
                        validNodes = before;
                    }
                    vividNote.BgNodes = validNodes;
                    if (validNodes.Count >= 2)
                    {
                        vividNote.Beat = BeatPosition.FromDouble(validNodes[0].Beat);
                        vividNote.EndBeat = BeatPosition.FromDouble(validNodes[^1].Beat);
                        vividNote.BgStartX = validNodes[0].X;
                        vividNote.BgStartWidth = validNodes[0].Width;
                        vividNote.BgEndX = validNodes[^1].X;
                        vividNote.BgEndWidth = validNodes[^1].Width;
                        vividNote.BgCurveBefore = validNodes[0].CurveAfter;
                        vividNote.BgCurveAfter = validNodes[^1].CurveAfter;
                    }
                }
                var regularLane = Math.Clamp(vividNote.Lane, 0, Math.Max(0, KeyCount - style.Width));
                vividNote.Lane = vividNote.OverflowColumn != 0 ? Math.Clamp(regularLane, 0, Math.Max(0, KeyCount - 1)) : regularLane;
                if (double.IsFinite(vividNote.FreeX)) vividNote.FreeX = Math.Clamp(vividNote.FreeX, -1, 2);
                else vividNote.FreeX = double.NaN;
                if (vividNote.VividType == 23 && vividNote.OverflowColumn != 0)
                    vividNote.BgStartX = Math.Clamp((vividNote.OverflowColumn + 0.5) / Math.Max(1, KeyCount), -1, 2);
            }
        }
        foreach (var note in Notes)
        {
            if (note.IsDraft) note.DraftColumn = Math.Clamp(note.DraftColumn, -64, KeyCount + 63);
            if (note.EndBeat.HasValue && note.EndBeat.Value.CompareTo(note.Beat) <= 0)
            {
                if (IsVivid4Ksp && note.VividType is 20 or 22)
                {
                    // Horizontal SDVX arcs: EndBeat may equal Beat (zero beat
                    // duration, pure X movement); only backwards ends are repaired.
                    if (note.EndBeat.Value.CompareTo(note.Beat) < 0) note.EndBeat = note.Beat;
                }
                else
                {
                    note.EndBeat = null;
                }
            }
            note.Volume = Math.Clamp(note.Volume, 0, 100);
            note.Group = Math.Clamp(note.Group, 0, ushort.MaxValue);
            if (note.RmKind.HasValue)
            {
                // 折线分组颜色 only belongs to slides: normalise valid colours and
                // drop a stray key from non-slide RM notes.
                if (note.RmKind == RmNoteKind.Slide)
                {
                    if (note.RmSlideColor is { } slideColor && note.UnknownData != null)
                        note.UnknownData[RmFreeRules.SlideColorKey] = slideColor;
                }
                else
                {
                    note.UnknownData?.Remove(RmFreeRules.SlideColorKey);
                }
                if (note.RmKind == RmNoteKind.Slide)
                {
                    // 折线超界: a slide head may sit outside the 0..255 track when the
                    // document enables out-of-bounds polylines. Keep the extended range
                    // regardless of the current flag so toggling it never destroys
                    // already-saved out-of-track geometry (only placement checks the flag).
                    note.RmX = RmFreeRules.ClampSlideX(note.RmX, true);
                }
                else if (note.RmX is < RmFreeRules.MinX or > RmFreeRules.MaxX)
                    note.RmX = RmFreeRules.XForLane(KeyCount, Math.Clamp(note.Lane, 0, KeyCount - 1));
                note.RmFlickUnits = Math.Clamp(note.RmFlickUnits <= 0 ? 1 : note.RmFlickUnits, 1, 9);
                if (note.RmSlidePoints == null)
                {
                    if (note.RmKind == RmNoteKind.Slide) note.RmSlidePoints = [];
                }
                else
                {
                    var headBeat = RmBeatBridge.ToRmBeat(note.Beat);
                    var isSlide = note.RmKind == RmNoteKind.Slide;
                    note.RmSlidePoints = note.RmSlidePoints
                        .Select(point => new RmSlidePoint
                        {
                            Beat = point.Beat < headBeat ? headBeat : point.Beat,
                            X = isSlide
                                ? RmFreeRules.ClampSlideX(point.X, true)
                                : Math.Clamp(point.X, RmFreeRules.MinX, RmFreeRules.MaxX)
                        })
                        .OrderBy(point => point.Beat.Ticks)
                        .ToList();
                    // Normalize every load / mutation / paste / export: keep only
                    // horizontal-move nodes and the final endpoint.
                    RmFreeRules.SimplifySlidePoints(note.RmSlidePoints, headBeat, note.RmX);
                }
                if (note.RmKind == RmNoteKind.Slide && note.RmSlidePoints is { Count: > 0 } &&
                    note.RmSlidePoints[^1].Beat > RmBeatBridge.ToRmBeat(note.Beat))
                    note.EndBeat = RmBeatBridge.ToBeatPosition(note.RmSlidePoints[^1].Beat);
                else if (note.RmKind == RmNoteKind.Slide)
                    note.EndBeat = null;
            }
        }
        if (!IsNotesSorted())
        {
            // List.Sort is unstable. Equal keys (for example a stacked duplicate)
            // must keep their source order so export order and history diffs do
            // not change between two normalizations of the same content.
            var orderedNotes = Notes.Select((note, index) => (Note: note, Index: index))
                .OrderBy(entry => entry.Note, Comparer<ChartNote>.Create(CompareNotes))
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Note)
                .ToArray();
            Notes.Clear();
            Notes.AddRange(orderedNotes);
        }
        foreach (var timing in Timing)
        {
            timing.Delay = double.IsFinite(timing.Delay) ? timing.Delay : 0;
            timing.EffectValue = double.IsFinite(timing.EffectValue) ? timing.EffectValue : 1;
            if (!EffectNumberText.TryParse(timing.EffectValueText, out var parsedValue) ||
                Math.Abs(parsedValue - timing.EffectValue) > 1e-12 * Math.Max(1, Math.Abs(timing.EffectValue)))
                timing.EffectValueText = timing.EffectValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            else
                timing.EffectValue = parsedValue;
            if (timing.Effect != TimingEffectKind.Custom) timing.EffectFieldName = string.Empty;
            if (timing.Bpm.HasValue)
            {
                var bpm = timing.Bpm.Value;
                // Only values that cannot describe a beat length are dropped. A
                // very fast segment is clamped, never deleted (see MaximumTimingBpm).
                timing.Bpm = !double.IsFinite(bpm) || bpm <= 0 || !double.IsFinite(60_000d / bpm)
                    ? null
                    : Math.Min(bpm, MaximumTimingBpm);
            }
        }
        Timing.RemoveAll(t => t.Beat.Value < 0 || (!t.Bpm.HasValue && !t.Effect.HasValue));
        if (!Timing.Any(t => t.Bpm.HasValue)) Timing.Add(new TimingEvent { Bpm = 120 });
        if (!IsTimingSorted())
        {
            var orderedTiming = Timing.Select((timing, index) => (Timing: timing, Index: index))
                .OrderBy(entry => entry.Timing.Beat)
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Timing)
                .ToArray();
            Timing.Clear();
            Timing.AddRange(orderedTiming);
        }
        MergeSameBeatBpmEvents();
        if (!double.IsFinite(Metadata.Bpm) || Metadata.Bpm is <= 0 or > MaximumMetadataBpm)
            Metadata.Bpm = Timing.FirstOrDefault(timing =>
                timing.Bpm is > 0 and <= MaximumMetadataBpm)?.Bpm ?? 120;
    }

    /// <summary>
    /// Keeps one BPM record per beat. TimingMap has always let the last record in
    /// source order win, but the Offset field, tempo detection and the Malody BGM
    /// offset used to edit the first one, so an edit could land on a record the
    /// timeline ignored. The survivor inherits a non-zero Delay from an overridden
    /// record because a later zero is almost always a re-entered BPM, not an
    /// intentional reset of the song offset. Effects on overridden rows stay.
    /// Requires <see cref="Timing"/> to be sorted by beat in stable source order.
    /// </summary>
    private void MergeSameBeatBpmEvents()
    {
        TimingEvent? survivor = null;
        for (var index = Timing.Count - 1; index >= 0; index--)
        {
            var timing = Timing[index];
            if (!timing.Bpm.HasValue) continue;
            if (survivor == null || survivor.Beat.CompareTo(timing.Beat) != 0)
            {
                survivor = timing;
                continue;
            }

            if (survivor.Delay == 0 && timing.Delay != 0) survivor.Delay = timing.Delay;
            if (timing.Effect.HasValue)
            {
                timing.Bpm = null;
                timing.Delay = 0;
            }
            else Timing.RemoveAt(index);
        }
    }

    /// <summary>
    /// Returns the beat-0 BPM record that carries the song offset, creating it
    /// when the first BPM record starts later. TimingMap already extends that
    /// first BPM back to beat 0 with no offset and treats the later record's
    /// Delay as a section pause, so an offset must never be written there. The
    /// new record copies the BPM TimingMap was using, so timing is unchanged
    /// until the caller sets its Delay.
    /// </summary>
    public TimingEvent GetOrCreateSongOffsetTiming()
    {
        if (TimingMap.FindSongOffsetTiming(Timing) is { } existing) return existing;
        var first = TimingMap.FindFirstBpmTiming(Timing);
        var created = new TimingEvent { Beat = BeatPosition.Zero, Bpm = first?.Bpm ?? 120 };
        Timing.Insert(0, created);
        return created;
    }

    private bool IsNotesSorted()
    {
        for (var index = 1; index < Notes.Count; index++)
            if (CompareNotes(Notes[index - 1], Notes[index]) > 0) return false;
        return true;
    }

    private bool IsTimingSorted()
    {
        for (var index = 1; index < Timing.Count; index++)
            if (Timing[index - 1].Beat.CompareTo(Timing[index].Beat) > 0) return false;
        return true;
    }

    private static int CompareNotes(ChartNote left, ChartNote right)
    {
        var beatOrder = left.Beat.CompareTo(right.Beat);
        return beatOrder != 0 ? beatOrder :
            (left.IsDraft ? left.DraftColumn : left.Lane).CompareTo(right.IsDraft ? right.DraftColumn : right.Lane);
    }
}

public static class EffectNumberText
{
    private static readonly System.Text.RegularExpressions.Regex JsonNumber = new(
        "^-?(?:0|[1-9][0-9]*)(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?$",
        System.Text.RegularExpressions.RegexOptions.Compiled |
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        var candidate = text?.Trim() ?? string.Empty;
        return candidate.Length is > 0 and <= 64 && JsonNumber.IsMatch(candidate) &&
               double.TryParse(candidate, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    public static string CanonicalName(TimingEffectKind kind, string? customName = null) => kind switch
    {
        TimingEffectKind.Scroll => "scroll",
        TimingEffectKind.Jump => "jump",
        TimingEffectKind.HS => "hs",
        TimingEffectKind.Sign => "sign",
        _ => customName?.Trim() ?? string.Empty
    };
}
