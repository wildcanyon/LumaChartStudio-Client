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
    public int RmX { get; set; } = -1;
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
    /// <summary>vivid/stasis 4KSP note type from .vsc (0 tap, 1 wide, 2 hold, 6/7/8 special).</summary>
    public int? VividType { get; set; }
    /// <summary>vivid/stasis lane span: 1..4 lanes covered by this note.</summary>
    public int VividWidth { get; set; }
    /// <summary>LumaChart/4KSP strict-style overlay (S): inner frame; single/hold exported as normal.</summary>
    public bool VividStrict { get; set; }
    /// <summary>LumaChart/4KSP mine style (B) for any span/kind.</summary>
    public bool VividMine { get; set; }
    /// <summary>Optional custom note color (#RRGGBB / #AARRGGBB); null keeps the VS default.</summary>
    public string? VividColor { get; set; }
    /// <summary>Single note uses the blue/red left-right hold coloring.</summary>
    public bool VividSideColor { get; set; }
    /// <summary>Background decoration emits key sounds.</summary>
    public bool VividPlaySound { get; set; } = true;
    /// <summary>Background opacity percent: 25/50/75/100.</summary>
    public int VividOpacity { get; set; } = 50;
    /// <summary>Flick direction: 0 left, 1 right, 2 up, 3 down.</summary>
    public int VividDirection { get; set; }
    public double VividAngle { get; set; }
    public double VividCurve { get; set; }
    public bool VividFlickGlobalColor { get; set; }
    public bool VividShowExLabel { get; set; } = true;
    /// <summary>Background shape node centers (0..1 across track; may exceed with free bounds).</summary>
    public double BgStartX { get; set; } = double.NaN;
    public double BgEndX { get; set; } = double.NaN;
    public double BgStartWidth { get; set; } = double.NaN;
    public double BgEndWidth { get; set; } = double.NaN;
    public int BgCurveBefore { get; set; }
    public int BgCurveAfter { get; set; }
    public bool BgFreeBounds { get; set; }
    public List<VividBgNode>? BgNodes { get; set; }
    /// <summary>EX glowing note; exported by MalodyV as a strict two-lane bumper.</summary>
    public bool VividEx => VividType == 9;
    /// <summary>Decorative transparent background note; not playable, dropped on export.</summary>
    public bool VividBackground => VividType == 10;
    public bool IsRmNote => RmKind.HasValue;
    public int EffectiveRmX(int keyCount) =>
        RmX is >= RmFreeRules.MinX and <= RmFreeRules.MaxX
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
        VividStrict = VividStrict,
        VividMine = VividMine,
        VividColor = VividColor,
        VividSideColor = VividSideColor,
        VividPlaySound = VividPlaySound,
        VividOpacity = VividOpacity,
        VividDirection = VividDirection,
        VividAngle = VividAngle,
        VividCurve = VividCurve,
        VividFlickGlobalColor = VividFlickGlobalColor,
        VividShowExLabel = VividShowExLabel,
        BgStartX = BgStartX,
        BgEndX = BgEndX,
        BgStartWidth = BgStartWidth,
        BgEndWidth = BgEndWidth,
        BgCurveBefore = BgCurveBefore,
        BgCurveAfter = BgCurveAfter,
        BgFreeBounds = BgFreeBounds,
        BgNodes = BgNodes?.Select(node => node.Clone()).ToList(),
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
    public int PreviewTime { get; set; }
    /// <summary>Chart-level reference BPM used by editor metadata and speed compensation.</summary>
    public double Bpm { get; set; } = 120;
    /// <summary>osu! difficulty setting retained for osu round-trips and Rework analysis.</summary>
    public double OverallDifficulty { get; set; } = 8;
    /// <summary>osu! HP drain setting retained for osu round-trips.</summary>
    public double HpDrainRate { get; set; } = 8;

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
        if (IsVivid4Ksp) KeyCount = 4;
        Notes.RemoveAll(n => (!n.IsDraft && (n.Lane < 0 || n.Lane >= KeyCount)) || n.Beat.Value < 0);
        if (IsVivid4Ksp)
        {
            KeyCount = 4;
            foreach (var vividNote in Notes.Where(n => !n.IsDraft))
            {
                var style = VividNoteStyle.FromNote(vividNote);
                var needsEnd = style.Kind is 2 or 10 or 11;
                if (needsEnd && (!vividNote.EndBeat.HasValue || vividNote.EndBeat.Value.CompareTo(vividNote.Beat) <= 0))
                {
                    if (style.Kind == 2)
                        style = style with { Kind = 0, Hold = false };
                    else
                        vividNote.EndBeat = BeatPosition.FromDouble(vividNote.Beat.Value + 0.25);
                }
                if (!needsEnd) vividNote.EndBeat = null;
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
                vividNote.VividAngle = 0;
                vividNote.VividCurve = 0;
                if (style.Kind == 10)
                {
                    var fallbackCenter = (vividNote.Lane + style.Width / 2.0) / 4.0;
                    var fallbackWidth = style.Width / 4.0;
                    if (!double.IsFinite(vividNote.BgStartX)) vividNote.BgStartX = fallbackCenter;
                    if (!double.IsFinite(vividNote.BgEndX)) vividNote.BgEndX = vividNote.BgStartX;
                    if (!double.IsFinite(vividNote.BgStartWidth)) vividNote.BgStartWidth = fallbackWidth;
                    if (!double.IsFinite(vividNote.BgEndWidth)) vividNote.BgEndWidth = vividNote.BgStartWidth;
                    vividNote.BgStartWidth = Math.Clamp(vividNote.BgStartWidth, 0.02, 4);
                    vividNote.BgEndWidth = Math.Clamp(vividNote.BgEndWidth, 0.02, 4);
                    if (!vividNote.BgFreeBounds)
                    {
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, 0, 1);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, 0, 1);
                        vividNote.BgStartWidth = Math.Min(vividNote.BgStartWidth, 1);
                        vividNote.BgEndWidth = Math.Min(vividNote.BgEndWidth, 1);
                    }
                    else
                    {
                        vividNote.BgStartX = Math.Clamp(vividNote.BgStartX, -1, 2);
                        vividNote.BgEndX = Math.Clamp(vividNote.BgEndX, -1, 2);
                    }
                    vividNote.BgCurveBefore = Math.Clamp(vividNote.BgCurveBefore, 0, 6);
                    vividNote.BgCurveAfter = Math.Clamp(vividNote.BgCurveAfter, 0, 6);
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
                            node.X = Math.Clamp(node.X, -1, 2);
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
                vividNote.Lane = Math.Clamp(vividNote.Lane, 0, 4 - style.Width);
            }
        }
        foreach (var note in Notes)
        {
            if (note.IsDraft) note.DraftColumn = Math.Clamp(note.DraftColumn, -64, KeyCount + 63);
            if (note.EndBeat.HasValue && note.EndBeat.Value.CompareTo(note.Beat) <= 0) note.EndBeat = null;
            note.Volume = Math.Clamp(note.Volume, 0, 100);
            note.Group = Math.Clamp(note.Group, 0, ushort.MaxValue);
            if (note.RmKind.HasValue)
            {
                if (note.RmX is < RmFreeRules.MinX or > RmFreeRules.MaxX)
                    note.RmX = RmFreeRules.XForLane(KeyCount, Math.Clamp(note.Lane, 0, KeyCount - 1));
                note.RmFlickUnits = Math.Clamp(note.RmFlickUnits <= 0 ? 1 : note.RmFlickUnits, 1, 9);
                if (note.RmSlidePoints == null)
                {
                    if (note.RmKind == RmNoteKind.Slide) note.RmSlidePoints = [];
                }
                else
                {
                    var headBeat = RmBeatBridge.ToRmBeat(note.Beat);
                    note.RmSlidePoints = note.RmSlidePoints
                        .Select(point => new RmSlidePoint
                        {
                            Beat = point.Beat < headBeat ? headBeat : point.Beat,
                            X = Math.Clamp(point.X, RmFreeRules.MinX, RmFreeRules.MaxX)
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
