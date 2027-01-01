using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LumaChart.Application.Editing;
using LumaChart.Avalonia.Audio;
using LumaChart.Avalonia.Editing;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Avalonia.Media;
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Editing;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Validation;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace LumaChart.Avalonia.Controls;

public enum TimelineTool
{
    Select,
    Tap,
    Hold,
    Erase,
    RmFlickLeft,
    RmFlickRight,
    RmSlide,
    VividBackgroundEdit,
    VividBackgroundNodeCreate,
    VividOobTrackDrag
}

public sealed record OnlineCreatorAppearance(string Name, IImage? Avatar);

public sealed class TimingDeleteRequestedEventArgs : EventArgs
{
    public TimingDeleteRequestedEventArgs(IEnumerable<Guid> timingIds)
    {
        ArgumentNullException.ThrowIfNull(timingIds);
        TimingIds = timingIds.Distinct().ToArray();
    }

    public IReadOnlyList<Guid> TimingIds { get; }
}

/// <summary>
/// Raised when a sticky note is opened for typing. The surface cannot host a
/// text box — it draws its own cards — so it hands the host the card's bounds in
/// its own coordinates and lets the host float an editor over that spot.
/// </summary>
public sealed class AnnotationEditRequestedEventArgs : EventArgs
{
    public AnnotationEditRequestedEventArgs(int annotation, Rect cardBounds)
    {
        Annotation = annotation;
        CardBounds = cardBounds;
    }

    public int Annotation { get; }

    public Rect CardBounds { get; }
}

public sealed record TimelineHoldTailEvidenceTarget(
    Guid NoteId,
    int Lane,
    BeatPosition HeadBeat,
    BeatPosition EndBeat,
    Point SurfacePoint);

public sealed class TimelineManualNavigationEventArgs(bool changesBeat) : EventArgs
{
    public bool ChangesBeat { get; } = changesBeat;
}

public sealed record TimelinePlacementEvidenceTarget(
    int Lane,
    BeatPosition Beat,
    Point SurfacePoint);

/// <summary>
/// A document-independent, immutable pointer probe captured once for the current
/// TimelineSurface session binding. Keeping all three targets together prevents
/// the interaction evidence capture from recomputing coordinates after the Tap
/// or Hold created by the first real pointer gesture changes the document.
/// </summary>
public sealed record TimelinePlacementEvidenceProbe(
    TimelinePlacementEvidenceTarget TapTarget,
    TimelinePlacementEvidenceTarget HoldStartTarget,
    TimelinePlacementEvidenceTarget HoldEndTarget);

/// <summary>
/// Read-only, deterministic pointer targets for the real ProEditor fixture GUI
/// exercise. The caller must still enable ProEditor and deliver physical pointer
/// input; obtaining this probe never changes the mode, document or selection.
/// </summary>
public sealed record TimelineProEditorEvidenceProbe(
    TimelinePlacementEvidenceTarget DraftTapTarget,
    TimelinePlacementEvidenceTarget OfficialMoveTarget,
    TimelinePlacementEvidenceTarget DraftHoldStartTarget,
    TimelinePlacementEvidenceTarget DraftHoldEndTarget);

public readonly record struct TimelineProEditorGeometryDiagnostics(
    double LaneWidthDip,
    double OfficialTrackLeftDip,
    double OfficialTrackRightDip);

public sealed class TimelineSurface : Control
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new TimelineSurfaceAutomationPeer(this);

    private sealed class TimelineSurfaceAutomationPeer(TimelineSurface owner)
        : ControlAutomationPeer(owner)
    {
        protected override string GetNameCore()
        {
            var configuredName = base.GetNameCore();
            return string.IsNullOrWhiteSpace(configuredName) ? "谱面编辑时间轴" : configuredName;
        }

        protected override string GetHelpTextCore() => owner.BuildAutomationHelpText();
    }

    private const double TimingRailWidth = 112;
    private const double MeasureNumberRailWidth = 28;
    private const double MeasureNumberRailPadding = 4;
    private const double TouchPanActivationDistance = 10;
    private const long TouchHoldPlacementDelayMilliseconds = 420;

    /// <summary>
    /// Contacts that scroll the chart instead of editing it.
    ///
    /// A desktop mouse has a wheel and a left button, so scrolling and drawing
    /// never compete. A finger is one channel, and the single-finger gesture is
    /// already spoken for over the note columns — a swipe there places notes and
    /// draws holds. Two fingers give the chart back a scroll that works
    /// anywhere, including over the columns, without redefining anything a
    /// single finger already does.
    /// </summary>
    private const int TouchScrollContactCount = 2;
    private const int NoWorkspaceColumn = int.MinValue;
    private static readonly IBrush SurfaceBrush = new SolidColorBrush(Color.Parse("#11171D"));
    private static readonly IBrush TrackMaskBrush = new SolidColorBrush(
        Color.Parse(WindowsTrackTransparencyPolicy.OpaqueTrackColor));
    private static readonly IBrush LaneGridBrush =
        new SolidColorBrush(Color.Parse("#7B6C7377"));
    private static readonly IBrush NoteBrush = new SolidColorBrush(Color.Parse("#9FB5C2"));
    private static readonly IBrush SelectedNoteBrush = new SolidColorBrush(Color.Parse("#7ED7DA"));
    private static readonly IBrush HoldBrush = new SolidColorBrush(Color.Parse("#567B8B"));
    private static readonly IBrush NotePlateBrush = new SolidColorBrush(Color.Parse("#F2252C2F"));
    private static readonly IBrush NoteShellBrush = new SolidColorBrush(Color.Parse("#FF15191B"));
    private static readonly IBrush NoteRailBrush = new SolidColorBrush(Color.Parse("#FFD0DEDC"));
    private static readonly IBrush HoldOuterBrush = new SolidColorBrush(Color.Parse("#FFD9DDDE"));
    private static readonly IBrush HoldFaceBrush = new SolidColorBrush(Color.Parse("#FF858D91"));
    private static readonly IBrush HoldStartBrush = new SolidColorBrush(Color.Parse("#FFD79A4F"));
    private static readonly IBrush HoldEndBrush = new SolidColorBrush(Color.Parse("#FF71B8C2"));
    // MalodyV Slide Free RM look: orthogonal green slide columns + connector
    // bands, green head/tail direction arrows, amber flicks.
    // Soft translucent green, modelled on ManiaSequencer's connector palette
    // (head #2E8B57, node #90EE90): low-opacity fills with a fine light edge
    // and a very subtle glow instead of an opaque neon "plastic" shell.
    private static readonly IBrush RmGreenOuterBrush = new SolidColorBrush(Color.Parse("#1A2E8B57"));
    private static readonly IBrush RmGreenBodyBrush = new SolidColorBrush(Color.Parse("#6B2E8B57"));
    private static readonly IBrush RmGreenHighlightBrush = new SolidColorBrush(Color.Parse("#C4D0F6DB"));
    private static readonly IBrush RmGreenHeadBrush = new SolidColorBrush(Color.Parse("#9C2E8B57"));
    private static readonly IBrush RmGreenDeepBrush = new SolidColorBrush(Color.Parse("#D01D4F38"));
    private static readonly IBrush RmGreenNodeBrush = new SolidColorBrush(Color.Parse("#7090EE90"));
    private static readonly IBrush RmDraftBodyBrush = new SolidColorBrush(Color.Parse("#402E8B57"));
    private static readonly IBrush RmDraftHighlightBrush = new SolidColorBrush(Color.Parse("#7090EE90"));
    private static readonly IBrush RmFlickBrush = new SolidColorBrush(Color.Parse("#73FFB454"));
    private static readonly IBrush RmFlickArrowBrush = new SolidColorBrush(Color.Parse("#CCFFCB7A"));
    private static readonly IBrush RmHandleFillBrush = new SolidColorBrush(Color.Parse("#E6112E22"));
    private static readonly IPen RmGreenOutlinePen = new Pen(new SolidColorBrush(Color.Parse("#C090EE90")), 1.35, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmGreenSoftPen = new Pen(new SolidColorBrush(Color.Parse("#5590EE90")), 1.0, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmGreenOuterPen = new Pen(RmGreenHighlightBrush, 1.35, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmGreenHighlightPen = new Pen(RmGreenHighlightBrush, 1.8, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmGreenDeepPen = new Pen(RmGreenDeepBrush, 1.8, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmDraftPen = new Pen(RmDraftHighlightBrush, 1.35, new DashStyle([4, 3], 0), PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmFlickArrowPen = new Pen(RmFlickArrowBrush, 2.4, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmFlickOutlinePen = new Pen(new SolidColorBrush(Color.Parse("#B3FFE2B0")), 1.25, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmSelectedOverlayPen = new Pen(new SolidColorBrush(Color.Parse("#D9FFE18A")), 1.6, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmHandlePen = new Pen(new SolidColorBrush(Color.Parse("#D970EE90")), 1.5, null, PenLineCap.Round, PenLineJoin.Round);
    // Unified translucent ribbon + direction colour language (pale pink-purple
    // = right, pale blue = left), with a soft three-layer glow at each
    // directional end so the direction reads at a glance.
    private static readonly IBrush RmGreenGlowBrush = new SolidColorBrush(Color.Parse("#142E8B57"));
    private static readonly IBrush RmRibbonEdgeBrush = new SolidColorBrush(Color.Parse("#A8B8F1CB"));
    private static readonly IBrush RmCenterSheenBrush = new SolidColorBrush(Color.Parse("#2290EE90"));
    private static readonly IBrush RmRightArrowBrush = new SolidColorBrush(Color.Parse("#CCE2C4FF"));
    private static readonly IBrush RmLeftArrowBrush = new SolidColorBrush(Color.Parse("#CCB5DCFF"));
    private static readonly IBrush RmRightDraftArrowBrush = new SolidColorBrush(Color.Parse("#66E2C4FF"));
    private static readonly IBrush RmLeftDraftArrowBrush = new SolidColorBrush(Color.Parse("#66B5DCFF"));
    private static readonly IBrush RmRightGlowInnerBrush = new SolidColorBrush(Color.Parse("#33E2C4FF"));
    private static readonly IBrush RmRightGlowMidBrush = new SolidColorBrush(Color.Parse("#1FE2C4FF"));
    private static readonly IBrush RmRightGlowOuterBrush = new SolidColorBrush(Color.Parse("#0EE2C4FF"));
    private static readonly IBrush RmLeftGlowInnerBrush = new SolidColorBrush(Color.Parse("#33B5DCFF"));
    private static readonly IBrush RmLeftGlowMidBrush = new SolidColorBrush(Color.Parse("#1FB5DCFF"));
    private static readonly IBrush RmLeftGlowOuterBrush = new SolidColorBrush(Color.Parse("#0EB5DCFF"));
    private static readonly IBrush RmRightTintSoftBrush = new SolidColorBrush(Color.Parse("#24E2C4FF"));
    private static readonly IBrush RmRightTintMidBrush = new SolidColorBrush(Color.Parse("#40E2C4FF"));
    private static readonly IBrush RmRightTintStrongBrush = new SolidColorBrush(Color.Parse("#62E2C4FF"));
    private static readonly IBrush RmLeftTintSoftBrush = new SolidColorBrush(Color.Parse("#24B5DCFF"));
    private static readonly IBrush RmLeftTintMidBrush = new SolidColorBrush(Color.Parse("#40B5DCFF"));
    private static readonly IBrush RmLeftTintStrongBrush = new SolidColorBrush(Color.Parse("#62B5DCFF"));
    private static readonly IPen RmRightArrowPen = new Pen(new SolidColorBrush(Color.Parse("#99F0EEFF")), 1.0, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmLeftArrowPen = new Pen(new SolidColorBrush(Color.Parse("#99E6F2FF")), 1.0, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmRightChevronPen = new Pen(new SolidColorBrush(Color.Parse("#EEE2C4FF")), 1.9, null, PenLineCap.Round, PenLineJoin.Round);
    private static readonly IPen RmLeftChevronPen = new Pen(new SolidColorBrush(Color.Parse("#EEB5DCFF")), 1.9, null, PenLineCap.Round, PenLineJoin.Round);

    // 0.2.7 RM 折线分组颜色（默认蓝 / 红）。只影响编辑器时间轴外观：色带、头尾
    // 方块、节点与方向箭头统一使用该颜色；未分组的折线继续使用上面的绿色。
    private sealed record RmSlideAccent(
        IBrush Body, IBrush Head, IBrush Node, IBrush Arrow, IBrush DraftBody,
        IBrush Edge, IPen EdgePen, IPen ArrowPen, IPen HandlePen, IBrush HandleFill, IBrush Highlight);
    private static readonly RmSlideAccent RmBlueSlideAccent = BuildRmSlideAccent(RmFreeRules.SlideGroupBlue);
    private static readonly RmSlideAccent RmRedSlideAccent = BuildRmSlideAccent(RmFreeRules.SlideGroupRed);

    private static RmSlideAccent BuildRmSlideAccent(string hex)
    {
        var c = Color.Parse(hex);
        static byte Mix(byte v, byte with, double t) => (byte)Math.Clamp(v + (with - v) * t, 0, 255);
        Color Shade(double alpha, double lighten)
        {
            return Color.FromArgb(
                (byte)Math.Clamp(alpha * 255, 0, 255),
                Mix(c.R, 255, lighten), Mix(c.G, 255, lighten), Mix(c.B, 255, lighten));
        }
        var body = new SolidColorBrush(Shade(0.66, 0));
        var head = new SolidColorBrush(Shade(0.88, 0.08));
        var node = new SolidColorBrush(Shade(0.82, 0.16));
        var arrow = new SolidColorBrush(Shade(0.94, 0.30));
        var draftBody = new SolidColorBrush(Shade(0.38, 0.05));
        var edge = new SolidColorBrush(Shade(0.88, 0.55));
        var highlight = new SolidColorBrush(Shade(0.95, 0.75));
        var handleFill = new SolidColorBrush(Shade(0.90, 0.10));
        return new RmSlideAccent(
            body, head, node, arrow, draftBody, edge,
            new Pen(edge, 1.2, null, PenLineCap.Square, PenLineJoin.Miter),
            new Pen(arrow, 0.9, null, PenLineCap.Flat, PenLineJoin.Miter),
            new Pen(edge, 1.4, null, PenLineCap.Square, PenLineJoin.Miter),
            handleFill, highlight);
    }

    private static RmSlideAccent? ResolveRmSlideAccent(string? colorHex)
    {
        if (string.IsNullOrWhiteSpace(colorHex)) return null;
        var normalized = RmFreeRules.NormalizeSlideColor(colorHex);
        if (string.Equals(normalized, RmFreeRules.SlideGroupBlue, StringComparison.OrdinalIgnoreCase)) return RmBlueSlideAccent;
        if (string.Equals(normalized, RmFreeRules.SlideGroupRed, StringComparison.OrdinalIgnoreCase)) return RmRedSlideAccent;
        return BuildRmSlideAccent(normalized);
    }

    private const double HiddenHoldHeadBorderThickness = 3;
    private static readonly IPen HiddenHoldHeadPen = new Pen(
        new SolidColorBrush(Color.Parse("#FF9A86B8")),
        HiddenHoldHeadBorderThickness);
    private static readonly IBrush SelectedNoteOverlayBrush =
        new SolidColorBrush(Color.Parse("#396FB7BC"));
    private static readonly IBrush ValidationIssueOverlayBrush =
        new SolidColorBrush(Color.Parse("#42FF3D49"));
    // The editor's fixed 12-colour cycle. It is owned by WindowsGroupVisuals
    // because the group panel and the annotation cards must resolve the same
    // colour as the notes; this is the brush projection of that list.
    private static readonly IBrush[] GroupBrushes =
        WindowsGroupVisuals.PaletteHex
            .Select(hex => (IBrush)new SolidColorBrush(Color.Parse(hex)))
            .ToArray();
    private static readonly IBrush GroupTextBrush = new SolidColorBrush(Color.Parse("#FF172024"));
    private static readonly IBrush CreatorTextBrush = new SolidColorBrush(Color.Parse("#FF111719"));
    private static readonly IPen GroupBadgePen = new Pen(
        new SolidColorBrush(Color.Parse("#FF445159")),
        1);
    private static readonly IPen CreatorMarkerPen = new Pen(
        new SolidColorBrush(Color.Parse("#FFDCE7E8")),
        1.1);
    private static readonly IBrush CreatorToolTipBackgroundBrush =
        new SolidColorBrush(Color.Parse("#F2262C30"));
    private static readonly IBrush CreatorToolTipTextBrush =
        new SolidColorBrush(Color.Parse("#FFF0F1EF"));
    private static readonly IPen CreatorToolTipPen = new Pen(
        new SolidColorBrush(Color.Parse("#FF59666D")),
        1);
    private static readonly IBrush TimingLabelBackgroundBrush = new SolidColorBrush(Color.Parse("#EE1A1D1F"));
    private static readonly IBrush VsmMarkerBackgroundBrush = new SolidColorBrush(Color.Parse("#EE15181B"));
    private static readonly IBrush VsmMarkerScrollBrush = new SolidColorBrush(Color.Parse("#8FD3DD"));
    private static readonly IBrush VsmMarkerOtherBrush = new SolidColorBrush(Color.Parse("#E6B07E"));
    private static readonly IBrush VsmMarkerBothBrush = new SolidColorBrush(Color.Parse("#C9A8F5"));
    private static readonly IBrush VsmMarkerSelectedBrush = new SolidColorBrush(Color.Parse("#26363D"));
    private static readonly IBrush TimingTextBrush = new SolidColorBrush(Color.Parse("#FFF0F1EF"));
    private static readonly IBrush TimingBpmBrush = new SolidColorBrush(Color.Parse("#FF7FA4A7"));
    private static readonly IBrush TimingScrollBrush = new SolidColorBrush(Color.Parse("#FFD0A05F"));
    private static readonly IBrush TimingJumpBrush = new SolidColorBrush(Color.Parse("#FFC97968"));
    private static readonly IBrush TimingHsBrush = new SolidColorBrush(Color.Parse("#FF73A7A5"));
    private static readonly IBrush TimingSignBrush = new SolidColorBrush(Color.Parse("#FF8EA77A"));
    private static readonly IBrush TimingCustomBrush = new SolidColorBrush(Color.Parse("#FFA58AAB"));
    private static readonly IBrush OwnerRegionFillBrush = new SolidColorBrush(Color.Parse("#32C49155"));
    private static readonly IBrush MeasureNumberRailBrush =
        new SolidColorBrush(Color.Parse("#C9101519"));
    private static readonly IBrush MeasureNumberTextBrush =
        new SolidColorBrush(Color.Parse("#E8C6CBCC"));
    private static readonly IBrush JudgementBrush = new SolidColorBrush(Color.Parse("#D35E64"));
    private static readonly IBrush MarqueeFillBrush = new SolidColorBrush(Color.Parse("#287FA4A7"));
    private static readonly IPen LaneGridPen = new Pen(LaneGridBrush, 1);
    private static readonly IReadOnlyDictionary<WindowsTimelineGridLineKind, IPen>
        TimelineGridPens = Enum
            .GetValues<WindowsTimelineGridLineKind>()
            .ToDictionary(
                kind => kind,
                kind =>
                {
                    var style =
                        WindowsTimelineVisualParityPolicy.ResolveGridLineStyle(kind);
                    return (IPen)new Pen(
                        new SolidColorBrush(Color.Parse(style.Color)),
                        style.Thickness);
                });
    private static readonly IPen ActiveBoundaryPen = new Pen(
        new SolidColorBrush(Color.Parse("#CCCA5963")),
        1.5);
    private static readonly IPen NoteContourPen = new Pen(
        new SolidColorBrush(Color.Parse("#FF819B9D")),
        2.1);
    private static readonly IPen SelectedNotePen = new Pen(
        new SolidColorBrush(Color.Parse("#FF9ED8DC")),
        2.6);
    private static readonly IPen MarqueePen = new Pen(new SolidColorBrush(Color.Parse("#FF8DB7BA")), 1.2);
    private static readonly IPen TimingConnectorPen = new Pen(new SolidColorBrush(Color.Parse("#9A727A7D")), 1);
    private static readonly IPen SelectedTimingPen = new Pen(new SolidColorBrush(Color.Parse("#FFF2EEE7")), 2);
    private static readonly IPen OwnerRegionPen = new Pen(new SolidColorBrush(Color.Parse("#B8D2A363")), 1.25);
    private static readonly IPen MeasureNumberRailPen =
        new Pen(new SolidColorBrush(Color.Parse("#B879858A")), 1);
    private static readonly IPen TimingBpmPen = new Pen(TimingBpmBrush, 1.15);
    private static readonly IPen TimingScrollPen = new Pen(TimingScrollBrush, 1.15);
    private static readonly IPen TimingJumpPen = new Pen(TimingJumpBrush, 1.15);
    private static readonly IPen TimingHsPen = new Pen(TimingHsBrush, 1.15);
    private static readonly IPen TimingSignPen = new Pen(TimingSignBrush, 1.15);
    private static readonly IPen TimingCustomPen = new Pen(TimingCustomBrush, 1.15);
    private static readonly IPen HoldTailPen = new Pen(new SolidColorBrush(Color.Parse("#FFEDF5F6")), 1.4);
    private static readonly IPen ValidationIssuePen = new Pen(
        new SolidColorBrush(Color.Parse("#FFFF5964")),
        2.8);
    private static readonly IReadOnlyDictionary<int, IPen> SubdivisionCheckPens =
        TimelineSubdivisionCheckPalette.SupportedDenominators.ToDictionary(
            denominator => denominator,
            denominator =>
            {
                var style = TimelineSubdivisionCheckPalette.Resolve(denominator);
                return (IPen)new Pen(new SolidColorBrush(style.Color), 3.4);
            });
    private static readonly IPen SubdivisionWarningPen = new Pen(
        new SolidColorBrush(TimelineSubdivisionCheckPalette.WarningColor),
        4.2);
    // The background waveform is drawn above the track mask as a faint fill
    // with a crisp contour. A solid band of full-strength lines turned loudly
    // mastered songs into one flat slab over the Notes, while the contour is
    // what carries the onsets a charter reads.
    private static readonly IBrush BackgroundWaveformFillBrush =
        new SolidColorBrush(Color.Parse("#2E76A6AA"));
    private static readonly IPen BackgroundWaveformOutlinePen = new Pen(
        new SolidColorBrush(Color.Parse("#A89CC9CD")),
        1);
    private static Cursor? arrowCursor;
    private static Cursor? holdTailCursor;
    private static Cursor ArrowCursor => arrowCursor ??= new Cursor(StandardCursorType.Arrow);
    private static Cursor HoldTailCursor =>
        holdTailCursor ??= new Cursor(StandardCursorType.SizeNorthSouth);

    private readonly TimelineNoteIndex noteIndex = new();
    private readonly TimelineTimingIndex timingIndex = new();
    private readonly TimelineTimingIndex timingMovePreviewIndex = new();
    private readonly List<ChartNote> visibleNotes = [];
    private readonly List<ChartNote> previewNotes = [];
    private readonly List<ChartNote> hitScratch = [];
    private readonly List<ChartNote> holdTailScratch = [];
    private readonly List<TimingEvent> visibleTimings = [];
    private readonly List<TimingEvent> visibleTimingMovePreviews = [];
    private readonly List<TimingEvent> timingMovePreviewEvents = [];
    private readonly List<TimingEvent> timingDrawEvents = [];
    private readonly Dictionary<Guid, int> timingSourceOrders = [];
    private readonly List<TimelineTimingLabel> visibleTimingLabels = [];
    private readonly List<TimelineOwnerRegionVisual> visibleOwnerRegions = [];
    // VSM (vivid/stasis gimmick script) side markers: one badge per beat that
    // carries at least one VSM mod row. Clicking jumps to the VSM editor page.
    private readonly List<VsmEffectMarker> vsmEffectMarkers = [];
    private readonly List<(Rect Bounds, VsmEffectMarker Marker, int Column)> visibleVsmEffectMarkers = [];
    private const double VsmMarkerHeight = 15;
    private readonly record struct VsmEffectMarker(double Beat, double EndBeat, bool HasScroll, bool HasOther, int Count);
    private readonly Dictionary<long, double> vsmEndBeatByKey = [];
    // Right-click / marquee selection of VSM side markers and their clipboard.
    private readonly HashSet<long> selectedVsmMarkerKeys = [];
    private readonly HashSet<long> vsmMarqueeBaseKeys = [];
    private readonly HashSet<long> vsmMarqueeNextKeys = [];
    private readonly Dictionary<long, List<string>> vsmModInfoByBeat = new();
    private readonly Dictionary<long, List<string>> vsmModNamesByBeat = new();
    private readonly Dictionary<long, double> vsmBeatByKey = new();
    private readonly List<VsmCopiedMod> vsmClipboard = [];
    private long? vsmInfoKey;

    private sealed class VsmCopiedMod
    {
        public double RelativeBeat { get; init; }
        public double DurationBeats { get; init; }
        public double StepBeats { get; init; }
        public int Repeat { get; init; }
        public string Easing { get; init; } = "linear";
        public double Value1 { get; init; }
        public double Value2 { get; init; }
        public string ModName { get; init; } = "scrollspeed";
        public int Proxy { get; init; } = -1;
        public List<string> DirectivesBefore { get; init; } = [];
    }

    private static long VsmMarkerKey(double beat) => (long)Math.Round(beat * 1000d);
    private readonly DispatcherTimer edgeScrollTimer;
    private readonly Dictionary<string, FormattedText> timingTextCache = new(StringComparer.Ordinal);
    private readonly Dictionary<int, FormattedText> measureNumberTextCache = [];
    private readonly Dictionary<string, FormattedText> groupTextCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FormattedText> creatorTextCache = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> selectedTimingIds = [];
    private HashSet<Guid> validationIssueNoteIds = [];
    private IReadOnlyList<ChartIssue> chartIssues = [];
    private HashSet<int> hiddenGroups = [];
    // Group presentation: which colour a note wears, whether the numeric badge
    // is drawn, and which groups carry an annotation card. Owned by the editor
    // and pushed down on every change, so the renderer itself stays stateless
    // about group metadata.
    private WindowsGroupVisuals groupVisuals = WindowsGroupVisuals.Default;
    // The accent of the note currently being drawn. DrawNotes sets it before
    // each note; the note primitives read it instead of taking another
    // parameter, which keeps their call sites (and the source-scanning parity
    // spec) unchanged.
    private WindowsNoteAccent? noteAccent;
    private readonly List<TimelineAnnotationCard> annotationCards = [];
    private readonly Dictionary<string, IReadOnlyList<FormattedText>> annotationTextCache =
        new(StringComparer.Ordinal);
    private Dictionary<ChartNoteKey, ChartNote>? annotationNoteLookup;
    private ChartDocument? annotationNoteLookupDocument;
    private long annotationNoteLookupSerial = -1;
    // A second click on the same card opens it for typing. The surface never
    // raises Tapped — every press is handled here — so the double click is
    // recognised by hand: same card, close by, within the window.
    private int annotationClickAnnotation;
    private long annotationClickAt;
    private Point annotationClickPoint;
    private readonly List<ChartNote> marqueeCandidates = [];
    private readonly HashSet<Guid> marqueeBaseSelection = [];
    private readonly HashSet<Guid> marqueeNextSelection = [];
    private readonly HashSet<Guid> marqueeBaseTimingSelection = [];
    private readonly HashSet<Guid> marqueeNextTimingSelection = [];
    private readonly HashSet<Guid> erasedNoteIds = [];
    private readonly HashSet<Guid> eraseSegmentNoteIds = [];
    private readonly HashSet<Guid> erasedTimingIds = [];
    private readonly HashSet<Guid> eraseSegmentTimingIds = [];
    private readonly List<TimelineTimingLabel> eraseTimingLabels = [];
    private readonly HashSet<Guid> timingMoveRequestedIds = [];
    private readonly Dictionary<Guid, BeatPosition> timingMoveOrigins = [];
    private readonly List<TimelineNoteMoveOrigin> noteMoveOrigins = [];
    private EditorSession? session;
    private IPointer? interactionPointer;
    private MouseButton interactionButton;
    private long indexedChangeSerial = long.MinValue;
    private long lastEdgeScrollTick;
    private long lastTailHoverHitTestTick;
    private string? lastHoverText;
    private long lastTooltipCreatorId;
    private Point creatorHoverPoint;
    private string? creatorHoverToolTip;
    private FormattedText? creatorHoverFormattedText;
    private Point edgeScrollPoint;
    private Point dragStartPoint;
    private bool dragging;
    private int previewLaneDelta;
    private double previewBeatDelta;
    private RelativeBeatMove previewBeatMove;
    private BeatPosition noteMoveAnchorOrigin;
    private double noteMoveMinimumOriginBeat;
    private int noteMoveMinimumLane;
    private int noteMoveMaximumLane;
    private long noteMoveStartChangeSerial;
    private double noteMovePointerStartBeat;
    private bool resizingHoldTail;
    private Guid resizingHoldId;
    private int resizingHoldLane;
    private int resizingHoldGroup;
    private BeatPosition resizingHoldHead;
    private BeatPosition? resizingHoldOriginalEnd;
    private BeatPosition? resizingHoldCurrentEnd;
    private long resizingHoldStartChangeSerial;
    private bool movingTiming;
    private Guid timingMoveAnchorId;
    private BeatPosition timingMoveAnchorOrigin;
    private BeatPosition timingMoveMinimumOrigin;
    private BeatPosition timingMovePreviewAnchor;
    private double timingMovePointerStartBeat;
    private double timingMovePreviewDelta;
    private long timingMoveStartChangeSerial;
    private ChartDocument? timingMoveStartDocument;
    private bool marqueeSelecting;
    private Point marqueeStartPoint;
    private double marqueeStartBeat;
    private Rect marqueeRect;
    private bool placingNote;
    private Guid? vividBackgroundFocusId;
    private bool vividBackgroundOpaquePass;
    private int vividBackgroundPlacementStage;
    private BeatPosition vividBackgroundStartBeat;
    private BeatPosition vividBackgroundEndBeat;
    private double vividBackgroundStartX;
    private double vividBackgroundStartWidth;
    private double vividBackgroundEndX;
    private bool vividBgDragPlacing;
    private BeatPosition vividBgDragStartBeat;
    private BeatPosition vividBgDragCurrentBeat;
    private double vividBgDragX;
    private double vividBgDragWidth;
    private VividNoteStyle vividBgDragStyle;
    private bool vividBgEndDragging;
    private Guid vividBgEndNoteId;
    private int vividBgNodeIndex = -1;
    private Point vividBgNodeCurrentPoint;
    private BeatPosition vividBgEndCurrentBeat;
    // SDVX (Luma-only) notes: arc (VividType 20) and big/FX note (VividType 21).
    private bool sdvxDragPlacing;
    private VividNoteStyle sdvxDragStyle;
    private BeatPosition sdvxDragStartBeat;
    private BeatPosition sdvxDragCurrentBeat;
    private double sdvxDragStartX;
    private double sdvxDragCurrentX;
    private int sdvxDragBigSide;
    private Guid? sdvxExtendArcId;
    private string? sdvxExtendColor;
    private BeatPosition sdvxDragRefBeat;
    private double sdvxDragStartPointerY;
    private Guid? sdvxMoveArcId;
    private ChartNote? sdvxMoveArcNote;
    private Point sdvxMoveStartPoint;
    private BeatPosition sdvxMoveOrigStartBeat;
    private BeatPosition sdvxMoveOrigEndBeat;
    private double sdvxMoveOrigStartX;
    private double sdvxMoveOrigEndX;
    private double sdvxMovePreviewShiftX;
    private double sdvxMovePreviewBeatDelta;
    private bool sdvxMoveIsHorizontal;
    private Point sdvxHoverPoint;
    private bool sdvxHoverValid;
    private IReadOnlyList<ChartNote> sdvxArcRenderList = [];
    private bool sdvxChainDrafting;
    private ChartNote? sdvxChainDraftCurrent;
    private Guid? sdvxChainDraftOriginId;
    private BeatPosition sdvxChainDraftSeedBeat;
    private double sdvxChainDraftSeedX;
    private BeatPosition sdvxChainDraftLastBeat;
    private double sdvxChainDraftLastX;
    private readonly List<Guid> sdvxChainDraftAdded = [];
    private double sdvxMovePreviewStartX;
    private double sdvxMovePreviewEndX;
    private bool oobPlacing;
    private int oobPlaceColumn;
    private int oobPlaceSubColumn = -1;
    private int oobPlaceWidthQuarters;
    private BeatPosition oobPlaceStartBeat;
    private BeatPosition oobPlaceCurrentBeat;
    private VividNoteStyle oobPlaceStyle;
    private bool oobTrackDragging;
    private int oobTrackDragSide;
    private int oobTrackDragPosition;
    private BeatPosition oobTrackDragStartBeat;
    private BeatPosition oobTrackDragCurrentBeat;
    public int OobTrackDragSubColumn { get; set; } = 0;
    public int OobTrackDragWidthQuarters { get; set; } = 4;
    private int placementLane = NoWorkspaceColumn;
    private BeatPosition placementStartBeat;
    private BeatPosition placementCurrentBeat;
    private TimelineTool placementGestureTool;
    // Alt+Tab recording range selection overlay (visual drag on the timeline).
    private bool recordingRangeSelecting;
    private bool recordingRangeDragging;
    private bool recordingRegionHasSelection;
    private Point recordingRegionStart;
    private Point recordingRegionCurrent;
    private Point recordingRegionPressPoint;
    private bool recordingRegionPressHadSelection;
    private double? recordingStartBeatOverride;
    private double? recordingEndBeatOverride;
    public bool IsRecordingRangeSelecting => recordingRangeSelecting;
    /// <summary>Normalized screenshot-style selection rectangle in timeline control coordinates.</summary>
    public Rect? RecordingRegion
    {
        get
        {
            if (!recordingRangeSelecting || !recordingRegionHasSelection) return null;
            var left = Math.Min(recordingRegionStart.X, recordingRegionCurrent.X);
            var top = Math.Min(recordingRegionStart.Y, recordingRegionCurrent.Y);
            var right = Math.Max(recordingRegionStart.X, recordingRegionCurrent.X);
            var bottom = Math.Max(recordingRegionStart.Y, recordingRegionCurrent.Y);
            return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }
    }
    /// <summary>Raised when the user confirms the Alt+Tab screenshot region (Enter): region, default start beat, end beat.</summary>
    public event Action<Rect, double, double>? RecordingRegionConfirmed;

    public bool BeginRecordingRangeSelection()
    {
        if (session == null) return false;
        recordingRangeSelecting = true;
        recordingRangeDragging = false;
        recordingRegionHasSelection = false;
        recordingRegionStart = recordingRegionCurrent = new Point(-1, -1);
        recordingStartBeatOverride = null;
        recordingEndBeatOverride = null;
        Focus();
        InvalidateVisual();
        StatusChanged?.Invoke(this, "录制区域：拖动框选画面（含周边）；再单击时间轴两次取红线为起点/终点拍；Enter 确认，Esc 取消");
        return true;
    }

    public void CancelRecordingRangeSelection()
    {
        if (!recordingRangeSelecting) return;
        recordingRangeSelecting = false;
        recordingRangeDragging = false;
        recordingRegionHasSelection = false;
        InvalidateVisual();
        StatusChanged?.Invoke(this, "已取消录制区域选择");
    }

    public void ConfirmRecordingRangeSelection()
    {
        if (!recordingRangeSelecting || session == null) return;
        if (RecordingRegion is not { } region || region.Width < 8 || region.Height < 8)
        {
            StatusChanged?.Invoke(this, "录制区域太小：请在时间轴上按住拖动框选至少 8×8 的截屏区域");
            return;
        }
        var bounds = new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height));
        region = region.Intersect(bounds);
        if (region.Width < 8 || region.Height < 8)
        {
            StatusChanged?.Invoke(this, "录制区域超出时间轴范围，请重新框选");
            return;
        }
        var geometry = GetGeometry(session.Document.KeyCount);
        var mappedLow = Math.Max(0, BeatAtY(region.Bottom, geometry));
        var mappedHigh = Math.Max(mappedLow + 0.05, BeatAtY(region.Top, geometry));
        // Two redline picks (clicks) define the start/end beats; otherwise use the
        // beats that were visible inside the top/bottom of the selected rectangle.
        var lowBeat = recordingStartBeatOverride ?? mappedLow;
        var highBeat = recordingEndBeatOverride ?? mappedHigh;
        if (highBeat <= lowBeat + 0.01)
        {
            StatusChanged?.Invoke(this, "结束拍必须晚于起始拍：请在时间轴上重新单击取起点/终点拍（或留空改用区域上下拍范围）");
            return;
        }
        recordingRangeSelecting = false;
        recordingRangeDragging = false;
        recordingRegionHasSelection = false;
        InvalidateVisual();
        RecordingRegionConfirmed?.Invoke(region, lowBeat, highBeat);
    }

    private bool quickDecorationActive;
    private int quickDecorationKind = 30;
    private VividNoteStyle quickDecorationStyle;
    private string quickDecorationGlyph = "";
    private double quickDecorationScaleX = 1.0;
    private double quickDecorationScaleY = 1.0;
    private double quickDecorationWidthLanes;
    private double quickDecorationHeightBeats;
    private bool quickDecorationWidthOrdered;
    private string quickDecorationFontFamily = "";
    private string quickDecorationMediaData = "";
    private string quickDecorationMediaName = "";
    private bool quickDecorationMediaTint;
    private double quickDecorationMediaTintStrength = 100;
    private double quickDecorationRotation;
    private int quickDecorationGlyphMode;
    private DispatcherTimer? mediaAnimationTimer;
    private double quickDecorationScale => (quickDecorationScaleX + quickDecorationScaleY) * 0.5;
    private bool quickDecorationOrdered = true;
    private bool quickDecorationStraight;
    private Point quickDecorationPointer;
    private bool quickDecorationHasPointer;
    private bool quickDecorationDirectionFlip;
    private double quickDecorationLastPointerX = double.NaN;
    private bool erasingStroke;
    private bool eraseStrokeChanged;
    private bool eraseLockedStatusShown;
    private long eraseStartChangeSerial;
    private Point eraseLastPoint;
    private TimelineTool tool = TimelineTool.Select;
    // Native RM orthogonal polyline draft (not yet part of the document).
    private bool rmSlideDrafting;
    private int rmSlideDraftHeadLane;
    private BeatPosition rmSlideDraftHeadBeat;
    private int rmSlideDraftHeadX;
    private BeatPosition rmSlideDraftLastBeat;
    private int rmSlideDraftLastX;
    private readonly List<(BeatPosition Beat, int X)> rmSlideDraftPoints = [];
    // Snapshot of the waypoints when an existing polyline edit gesture opened.
    // Replacing the tail's X (a same-beat horizontal move) keeps the point count
    // unchanged, so "no edits" must compare geometry, not just the count.
    private readonly List<(BeatPosition Beat, int X)> rmSlideDraftOriginalPoints = [];
    // Draft-level Ctrl+Z / Ctrl+Y history while a RM polyline gesture is open (the
    // draft is not part of the document yet, so document undo would do nothing).
    private readonly List<RmSlideDraftSnapshot> rmSlideDraftUndoHistory = [];
    private readonly List<RmSlideDraftSnapshot> rmSlideDraftRedoHistory = [];
    private readonly record struct RmSlideDraftSnapshot(
        List<(BeatPosition Beat, int X)> Points, BeatPosition LastBeat, int LastX);
    // Non-null while the polyline tool is extending an already placed slide.
    private Guid? rmSlideDraftEditingId;
    private int rmSlideDraftOriginalPointCount;
    private Point rmSlideHoverPoint;
    private bool rmSlideHoverValid;
    // 0.2.7 折线外观 / Key 音开关 / 分组颜色。
    private bool rmSlideThinStyle;
    private bool rmSlideKeysoundHead = true;
    private bool rmSlideKeysoundMiddle = true;
    private bool rmSlideKeysoundTail = true;
    private string? rmSlidePlacementColor;
    private bool rmSlideGroupAddToGroup;
    // 草稿在“放头”那一刻锁定颜色（null = 默认绿色），之后直到折线结束都不变。
    private string? rmSlideDraftColor;
    // Two-click Flick placement: first click anchors position, then pointer /
    // arrow keys choose direction and lane distance before the second click.
    private bool rmFlickPending;
    private int rmFlickAnchorLane;
    private BeatPosition rmFlickAnchorBeat;
    private bool rmFlickPendingRight;
    private int rmFlickPendingUnits = 1;
    private int rmFlickLastUnits = 1;
    // A selected polyline waypoint handle (index into RmSlidePoints).
    private Guid? rmSelectedWaypointNoteId;
    private int rmSelectedWaypointIndex = -1;
    private bool proEditorEnabled;
    private int proGridColumnCount = ProEditorWorkspaceGeometry.DefaultTotalColumns;
    private double gridLaneWidth = WindowsEditorViewSettings.DefaultGridLaneWidth;
    private double mainTrackOffset;
    private double noteWidth = WindowsEditorViewSettings.DefaultNoteWidth;
    private double configuredNoteHeight = WindowsEditorViewSettings.DefaultNoteHeight;
    private bool editorScrollEffectsEnabled;
    private bool subColumnPlacementEnabled;
    private bool subColumnStretchEnabled;
    private int subColumnPlacementWidth = 4;
    private int trackDecalPlacementWidth = 4;
    private int tintDefaultFrontQuarters = 4;
    private int tintDefaultBackQuarters = 4;
    private bool ctrlQWidthHeld;
    private bool ctrlWWidthHeld;
    private int quickTintFrontQuarters;
    private int quickTintBackQuarters;
    private int placementSubColumn = -1;
    private EditorScrollPreviewMap? editorScrollPreview;
    private long editorScrollPreviewSerial = -1;
    private ChartDocument? editorScrollPreviewDocument;
    private VsmState? editorVsmStateCache;
    private double editorVsmStateBeat = double.NaN;
    private long editorVsmStateSerial = -1;
    private double noteOpacity = 1;
    private double trackOpacity = WindowsEditorViewSettings.DefaultTrackOpacity;
    private double backgroundOpacity =
        1 - WindowsEditorBackgroundSettings.DefaultDarkness;
    private WindowsNoteAnchorMode noteAnchor = WindowsNoteAnchorMode.CellBottom;
    private double judgementLinePosition =
        WindowsEditorViewSettings.DefaultJudgementLinePosition;
    private double judgementLineThickness =
        WindowsEditorViewSettings.DefaultJudgementLineThickness;
    private double judgementLineOpacity =
        WindowsEditorViewSettings.DefaultJudgementLineOpacity;
    private double barLineThickness =
        WindowsEditorViewSettings.DefaultBarLineThickness;
    private double subdivisionLineThickness =
        WindowsEditorViewSettings.DefaultSubdivisionLineThickness;
    /// <summary>
    /// Wheel step used only while the snap division is Un-snap, because one
    /// 1440th of a beat is finer than a pixel and would scroll by nothing.
    /// </summary>
    private int unsnapScrollDivision = WindowsEditorViewSettings.DefaultUnsnapScrollDivision;
    /// <summary>
    /// Modifier sets bound to the three wheel actions (quick scroll, zoom,
    /// pan). All three are user-configurable, so the wheel handler compares
    /// against these instead of against Ctrl/Shift directly.
    /// <see cref="KeyModifiers.None"/> disables that gesture.
    /// </summary>
    private KeyModifiers wheelQuickScrollModifiers = KeyModifiers.Alt;
    private KeyModifiers wheelZoomModifiers = KeyModifiers.Control;
    private KeyModifiers wheelPanModifiers = KeyModifiers.Shift;
    private IPen judgementPen = new Pen(
        JudgementBrush,
        WindowsEditorViewSettings.DefaultJudgementLineThickness);
    private IPen barGridPen = TimelineGridPens[WindowsTimelineGridLineKind.Bar];
    private IReadOnlyDictionary<WindowsTimelineGridLineKind, IPen> subdivisionGridPens =
        TimelineGridPens;
    private double proTrackOffset;
    private bool workspacePanning;
    private bool horizontalPanOnly;
    private bool verticalPanOnly;
    private bool touchBlankGesturePending;
    private int touchBlankGestureLane = NoWorkspaceColumn;
    private TimelineTool touchBlankGestureTool;
    private long touchBlankGestureStartedAt;
    private bool spacePanModifier;
    private bool spacePanUsed;
    private Point panStartPoint;
    private double panStartBeat;
    private double panStartTrackOffset;
    private readonly Dictionary<int, Point> touchContacts = [];
    private bool touchScrolling;
    private double touchScrollStartY;
    private double touchScrollStartBeat;
    private AudioVisualization? audioVisualization;
    private TimingMap? audioVisualizationTimingMap;
    private bool backgroundWaveformVisible;
    private bool backgroundSpectrogramVisible;
    private TimelineAudioBackgroundScene? audioScene;
    private WriteableBitmap? audioSpectrogramBitmap;
    private StreamGeometry? audioWaveformGeometry;
    private TimelineAudioBackgroundScene? audioWaveformGeometryScene;
    private double audioWaveformGeometryCenter;
    private double audioWaveformGeometryHalfWidth;
    private WriteableBitmap? audioSpectrogramBackBitmap;
    private CancellationTokenSource? audioSceneCancellation;
    private long audioSceneBuildVersion;
    private bool audioSceneBuildPending;
    private double audioSceneBuildBeat;
    private double audioSceneBuildScale;
    private double audioSceneBuildJudgementY;
    private double audioSceneBuildDetail = SpectrogramLevelMapping.DefaultDetail;
    private double audioSceneDetail = SpectrogramLevelMapping.DefaultDetail;
    private double spectrogramDetail = SpectrogramLevelMapping.DefaultDetail;
    private double spectrogramStrength = DefaultBackgroundSpectrogramStrength;

    public const double DefaultBackgroundSpectrogramStrength = SpectrogramLevelMapping.DefaultBackgroundStrength;
    private AudioVisualization? audioSceneSource;
    private TimingMap? audioSceneMap;
    private double audioSceneScale;
    private double audioSceneHeight;
    private bool audioSceneWaveformVisible;
    private bool audioSceneSpectrogramVisible;
    private Bitmap? chartBackgroundImage;
    private readonly EditorBackgroundPlayer editorBackgroundPlayer = new();
    private TimingMap? editorBackgroundTimingMap;
    private TimelinePlacementEvidenceProbe? placementEvidenceProbe;
    private IReadOnlyDictionary<long, OnlineCreatorAppearance> onlineCreators =
        new Dictionary<long, OnlineCreatorAppearance>();
    private bool isPlaybackActive;
    private string roomSyncWorkStatus = "none";
    private string roomSyncFeedStatus = "none";
    private long roomSyncRevision = -1;
    private Guid? roomSyncPendingOperationId;
    private int roomSyncConsecutiveWorkFailures;
    private int roomSyncConsecutiveFeedFailures;
    private bool chartIssuesChangedPending;
    private bool subdivisionCheckEnabled;
    private bool hideLongNoteBodies;
    private bool hideOobLabels;
    private bool hideVerticalGuides;
    private bool laneDetachEnabled;
    private bool showNotesAboveMask = true;

    public TimelineSurface()
    {
        edgeScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        edgeScrollTimer.Tick += EdgeScrollTimer_Tick;
        ClipToBounds = true;
        Focusable = true;
        MinWidth = 360;
        MinHeight = 320;
        DetachedFromVisualTree += (_, _) =>
        {
            InvalidateAudioScene();
            SetChartBackgroundImage(null);
        };
    }

    public EditorSession? Session
    {
        get => session;
        set
        {
            if (ReferenceEquals(session, value)) return;
            if (resizingHoldTail) FinishHoldTailResize(releaseCapture: false);
            if (erasingStroke) FinishEraseStroke();
            if (sdvxChainDrafting) FinishSdvxChainDraft(true);
            ReleaseInteractionCapture();
            ResetPointerInteraction();
            CancelRmSlideDraft(announce: false);
            CancelRmFlickPending(announce: false);
            ClearRmWaypointSelection(announce: false);
            if (session != null) session.Changed -= Session_Changed;
            var timingSelectionChanged = selectedTimingIds.Count > 0;
            selectedTimingIds.Clear();
            PrimarySelectedTimingId = null;
            timingTextCache.Clear();
            creatorTextCache.Clear();
            InvalidateAudioScene();
            placementEvidenceProbe = null;
            session = value;
            if (session != null) session.Changed += Session_Changed;
            indexedChangeSerial = long.MinValue;
            chartIssues = [];
            validationIssueNoteIds.Clear();
            if (session != null)
            {
                proGridColumnCount = ProEditorWorkspaceGeometry.NormalizeTotalColumns(
                    session.Document.KeyCount,
                    proGridColumnCount);
                PruneNonInteractiveNoteSelection();
            }
            CurrentBeat = 0;
            InvalidateVisual();
            RaiseTrackPanChanged();
            if (timingSelectionChanged) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double CurrentBeat { get; private set; }
    public double PixelsPerBeat { get; private set; } =
        WindowsEditorViewSettings.DefaultGridBeatHeight;
    public double GridLaneWidth => gridLaneWidth;
    public double MainTrackOffset => mainTrackOffset;
    public double NoteWidth => noteWidth;
    public double NoteHeight => noteHeight;

    /// <summary>Base configured note height (perspective shrinks far notes per-note via a transform).</summary>
    private double noteHeight => Math.Max(4.0, configuredNoteHeight);

    /// <summary>Vertical pixels per beat before the optional raised-camera perspective mapping.</summary>
    private double EffectivePixelsPerBeat => PixelsPerBeat;

    private bool IsPerspectiveViewDistance =>
        session?.Document.Vivid is { ViewDistanceMode: VividViewDistanceMode.Perspective };

    private int ViewDistancePercentValue =>
        session?.Document.Vivid is { } view ? Math.Clamp(view.ViewDistancePercent, -200, 200) : 0;

    private static double PerspectiveHorizonSpan(TimelineGeometry geometry) =>
        Math.Max(80.0, geometry.JudgementY - 8.0);

    /// <summary>
    /// Raised-camera projection: linear world distance above the judgement line
    /// maps through a perspective curve toward the horizon. Positive view
    /// distance raises/pulls the camera back (far notes compress and shrink);
    /// negative moves it closer.
    /// </summary>
    private double ProjectVerticalLinearToMapped(double linearPx, TimelineGeometry geometry)
    {
        if (!IsPerspectiveViewDistance) return linearPx;
        return VividChartData.ViewDistanceProjectVertical(
            linearPx, PerspectiveHorizonSpan(geometry), ViewDistancePercentValue);
    }

    private double UnprojectVerticalMappedToLinear(double mappedPx, TimelineGeometry geometry)
    {
        if (!IsPerspectiveViewDistance) return mappedPx;
        return VividChartData.ViewDistanceUnprojectVertical(
            mappedPx, PerspectiveHorizonSpan(geometry), ViewDistancePercentValue);
    }

    /// <summary>Perspective horizontal/object scale at a screen Y (1 near judgement line, smaller toward the horizon).</summary>
    private double PerspectiveScaleAtY(double y, TimelineGeometry geometry)
    {
        if (!IsPerspectiveViewDistance) return 1.0;
        var progress = (geometry.JudgementY - y) / Math.Max(80.0, geometry.JudgementY);
        return VividChartData.ViewDistancePerspectiveScale(ViewDistancePercentValue, progress);
    }

    private static double PerspectiveCenterX(TimelineGeometry geometry) =>
        (geometry.TrackLeft + geometry.TrackRight) / 2.0;

    private double PerspectiveXFromBase(double baseX, double y, TimelineGeometry geometry)
    {
        var scale = PerspectiveScaleAtY(y, geometry);
        if (Math.Abs(scale - 1.0) < 1e-9) return baseX;
        var center = PerspectiveCenterX(geometry);
        return center + (baseX - center) * scale;
    }

    private double PerspectiveUnscaleX(double x, double y, TimelineGeometry geometry)
    {
        var scale = PerspectiveScaleAtY(y, geometry);
        if (Math.Abs(scale - 1.0) < 1e-9) return x;
        var center = PerspectiveCenterX(geometry);
        return center + (x - center) / scale;
    }

    public void SetSubColumnPlacementEnabled(bool enabled)
    {
        if (subColumnPlacementEnabled == enabled) return;
        subColumnPlacementEnabled = enabled;
        InvalidateVisual();
    }

    public void SetSubColumnStretchEnabled(bool enabled)
    {
        if (subColumnStretchEnabled == enabled) return;
        subColumnStretchEnabled = enabled;
        InvalidateVisual();
    }

    public void SetSubColumnPlacementWidth(int width)
    {
        width = Math.Clamp(width, 1, 16);
        if (subColumnPlacementWidth == width) return;
        subColumnPlacementWidth = width;
    }

    /// <summary>Current track mask/tint placement width in quarter-lane slots (1..16).</summary>
    public void SetTrackDecalPlacementWidth(int width)
    {
        trackDecalPlacementWidth = Math.Clamp(width, 1, 16);
    }

    public void SetTintDefaultWidths(int frontQuarters, int backQuarters)
    {
        tintDefaultFrontQuarters = Math.Clamp(frontQuarters, 1, 16);
        tintDefaultBackQuarters = Math.Clamp(backQuarters, 1, 16);
    }

    public bool IsQuickDecorationPreviewActive => quickDecorationActive;

    /// <summary>
    /// Enters ghost-preview placement for a quick decoration preset. The ghost
    /// follows the mouse, Ctrl+wheel scales it, left click commits one copy and
    /// right click / Esc cancels.
    /// </summary>
    public void BeginQuickDecorationPreview(int kind, VividNoteStyle style, string? glyph, double scale,
        bool ordered = true, bool straight = false,
        double scaleX = 1.0, double scaleY = 1.0, double widthLanes = 0, double heightBeats = 0,
        bool widthOrdered = false, string? fontFamily = null,
        string? mediaData = null, string? mediaName = null, bool mediaTint = false, double mediaTintStrength = 100,
        double rotation = 0, int glyphMode = 0)
    {
        if (session == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            StatusChanged?.Invoke(this, "当前谱面为只读或没有编辑权限，不能便捷放置装饰。");
            return;
        }
        if (kind is not (10 or 30 or 31 or 40)) return;
        quickDecorationActive = true;
        quickDecorationKind = kind;
        quickDecorationStyle = style.Normalized();
        quickDecorationGlyph = glyph ?? "";
        quickDecorationScaleX = Math.Clamp(scaleX <= 0 ? 1.0 : scaleX, 0.05, 16.0);
        quickDecorationScaleY = Math.Clamp(scaleY <= 0 ? 1.0 : scaleY, 0.05, 16.0);
        quickDecorationWidthLanes = Math.Clamp(widthLanes, 0, 16.0);
        quickDecorationHeightBeats = Math.Clamp(heightBeats, 0, 256.0);
        quickTintFrontQuarters = 0;
        quickTintBackQuarters = 0;
        quickDecorationWidthOrdered = widthOrdered;
        quickDecorationFontFamily = fontFamily ?? "";
        quickDecorationMediaData = mediaData ?? "";
        quickDecorationMediaName = mediaName ?? "";
        quickDecorationMediaTint = mediaTint;
        quickDecorationMediaTintStrength = Math.Clamp(mediaTintStrength, 0, 100);
        quickDecorationRotation = Math.Clamp(rotation, -360, 360);
        quickDecorationGlyphMode = Math.Clamp(glyphMode, 0, 2);
        quickDecorationOrdered = ordered;
        quickDecorationStraight = straight;
        var geometry = GetGeometry(session.Document.KeyCount);
        quickDecorationPointer = new Point(
            (geometry.TrackLeft + geometry.TrackRight) / 2.0,
            YAtBeat(CurrentBeat, geometry));
        quickDecorationHasPointer = true;
        quickDecorationDirectionFlip = false;
        quickDecorationLastPointerX = quickDecorationPointer.X;
        InvalidateVisual();
        StatusChanged?.Invoke(this,
            $"便捷放置装饰预览：{QuickDecorationDisplayName()} · {(ordered ? "有序（8个半轨槽）" : "任意（横向自由）")}{(straight ? " · 平直字体" : "")} · 鬼影跟随鼠标，单击吸附小节线；缩放 X{quickDecorationScaleX:0.##} Y{quickDecorationScaleY:0.##}，Ctrl+滚轮=整体 / Ctrl+Shift=高 / Ctrl+Alt=宽，右键/Esc 退出");
    }

    /// <summary>Updates the active quick preview options without moving the ghost.</summary>
    public void UpdateQuickDecorationPreview(int kind, VividNoteStyle style, string? glyph, double scale,
        bool ordered = true, bool straight = false,
        double scaleX = 1.0, double scaleY = 1.0, double widthLanes = 0, double heightBeats = 0,
        bool widthOrdered = false, string? fontFamily = null,
        string? mediaData = null, string? mediaName = null, bool mediaTint = false, double mediaTintStrength = 100,
        double rotation = 0, int glyphMode = 0)
    {
        if (session == null || !quickDecorationActive) return;
        if (kind is not (10 or 30 or 31 or 40)) return;
        quickDecorationKind = kind;
        quickDecorationStyle = style.Normalized();
        quickDecorationGlyph = glyph ?? "";
        quickDecorationScaleX = Math.Clamp(scaleX <= 0 ? 1.0 : scaleX, 0.05, 16.0);
        quickDecorationScaleY = Math.Clamp(scaleY <= 0 ? 1.0 : scaleY, 0.05, 16.0);
        quickDecorationWidthLanes = Math.Clamp(widthLanes, 0, 16.0);
        quickDecorationHeightBeats = Math.Clamp(heightBeats, 0, 256.0);
        quickDecorationWidthOrdered = widthOrdered;
        quickDecorationFontFamily = fontFamily ?? "";
        quickDecorationMediaData = mediaData ?? "";
        quickDecorationMediaName = mediaName ?? "";
        quickDecorationMediaTint = mediaTint;
        quickDecorationMediaTintStrength = Math.Clamp(mediaTintStrength, 0, 100);
        quickDecorationRotation = Math.Clamp(rotation, -360, 360);
        quickDecorationGlyphMode = Math.Clamp(glyphMode, 0, 2);
        quickDecorationOrdered = ordered;
        quickDecorationStraight = straight;
        InvalidateVisual();
        StatusChanged?.Invoke(this,
            $"便捷放置装饰预览：{QuickDecorationDisplayName()} · {(ordered ? "有序（8个半轨槽）" : "任意（横向自由）")}{(straight ? " · 平直字体" : "")} · 缩放 X{quickDecorationScaleX:0.##} Y{quickDecorationScaleY:0.##}");
    }

    public void CancelQuickDecorationPreview(bool announce = true)
    {
        if (!quickDecorationActive) return;
        quickDecorationActive = false;
        quickDecorationHasPointer = false;
        InvalidateVisual();
        if (announce) StatusChanged?.Invoke(this, "已退出便捷放置装饰预览");
    }

    private void AdjustQuickDecorationScale(double wheelDelta, bool adjustX = true, bool adjustY = true)
    {
        if (!quickDecorationActive || Math.Abs(wheelDelta) < 1e-9) return;
        var factor = wheelDelta > 0 ? 1.1 : 1.0 / 1.1;
        if (adjustX)
            quickDecorationScaleX = Math.Clamp(quickDecorationScaleX * factor, 0.05, 16.0);
        if (adjustY)
            quickDecorationScaleY = Math.Clamp(quickDecorationScaleY * factor, 0.05, 16.0);
        InvalidateVisual();
        StatusChanged?.Invoke(this,
            $"便捷放置装饰缩放：X {quickDecorationScaleX:0.##}x / Y {quickDecorationScaleY:0.##}x（Ctrl+滚轮=整体，Ctrl+Shift+滚轮=高度，Ctrl+Alt+滚轮=宽度）");
    }

    private void AdjustQuickDecorationRotation(double wheelDelta)
    {
        if (!quickDecorationActive || Math.Abs(wheelDelta) < 1e-9) return;
        quickDecorationRotation = Math.Clamp(quickDecorationRotation + (wheelDelta > 0 ? 5.0 : -5.0), -360, 360);
        InvalidateVisual();
        StatusChanged?.Invoke(this,
            $"便捷放置装饰旋转：{quickDecorationRotation:0.##}°（Ctrl+Shift+Alt+滚轮继续调整）");
    }

    private string QuickDecorationDisplayName()
    {
        if (!string.IsNullOrEmpty(quickDecorationGlyph)) return $"字符「{quickDecorationGlyph}」";
        return quickDecorationKind switch
        {
            30 => "遮蔽 Note",
            31 => "染色 Note",
            40 => "多媒体装饰",
            _ => "背景装饰 Note"
        };
    }

    public void SetEditorScrollEffectsEnabled(bool enabled)
    {
        if (editorScrollEffectsEnabled == enabled) return;
        editorScrollEffectsEnabled = enabled;
        editorScrollPreview = null;
        editorScrollPreviewSerial = -1;
        editorScrollPreviewDocument = null;
        editorVsmStateCache = null;
        editorVsmStateSerial = -1;
        InvalidateAudioScene();
        InvalidateVisual();
    }

    public void NotifyViewDistanceChanged()
    {
        InvalidateAudioScene();
        InvalidateVisual();
    }

    private void EnsureEditorScrollPreview()
    {
        if (!editorScrollEffectsEnabled || session == null)
        {
            editorScrollPreview = null;
            return;
        }
        var doc = session.Document;
        var serial = session.ChangeSerial;
        if (editorScrollPreview != null && ReferenceEquals(editorScrollPreviewDocument, doc) &&
            editorScrollPreviewSerial == serial)
            return;
        try
        {
            editorScrollPreview = EditorScrollPreviewMap.Create(doc, enabled: true);
        }
        catch
        {
            // A malformed timing/VSM edit must never break timeline rendering.
            editorScrollPreview = null;
        }
        editorScrollPreviewDocument = doc;
        editorScrollPreviewSerial = serial;
    }

    private EditorScrollPreviewMap? EditorPreviewOrNull()
    {
        if (!editorScrollEffectsEnabled || session == null) return null;
        EnsureEditorScrollPreview();
        return editorScrollPreview;
    }

    private double ScrollPositionAtBeat(double beat)
    {
        var preview = EditorPreviewOrNull();
        return preview != null ? preview.PositionAtBeat(beat) : beat;
    }

    private double NoteScrollPositionAtBeat(double beat)
    {
        var preview = EditorPreviewOrNull();
        return preview != null ? preview.NotePositionAtBeat(beat) : beat;
    }

    private VsmState? EditorVsmState()
    {
        var preview = EditorPreviewOrNull();
        if (preview == null) return null;
        if (editorVsmStateCache != null && editorVsmStateSerial == editorScrollPreviewSerial &&
            Math.Abs(editorVsmStateBeat - CurrentBeat) < 1e-9)
            return editorVsmStateCache;
        editorVsmStateCache = preview.EvaluateVsmAtBeat(CurrentBeat);
        editorVsmStateBeat = CurrentBeat;
        editorVsmStateSerial = editorScrollPreviewSerial;
        return editorVsmStateCache;
    }

    /// <summary>
    /// Editor preview of VSM shader/post effects (white flash, red/gray/contrast,
    /// saturation/hue tint, vignette, film/static/glitch noise). Uses the same
    /// formulas as PlaytestSurface so editing shows what VSM shading will do.
    /// </summary>
    private void DrawEditorVsmOverlay(DrawingContext context, TimelineGeometry geometry)
    {
        var preview = EditorPreviewOrNull();
        if (preview == null) return;
        var state = EditorVsmState();
        if (state == null) return;
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var rect = new Rect(size);
        var flash = Math.Clamp(state.WhiteFlash, 0, 1);
        if (flash > 0.01)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(flash * 220), 255, 255, 255)), rect);
        var red = Math.Clamp(state.FxRed, 0, 1);
        if (red > 0.01)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(red * 150), 255, 40, 40)), rect);
        var gray = Math.Clamp(state.Gray, 0, 1);
        if (gray > 0.01)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(gray * 150), 128, 128, 128)), rect);
        var saturation = state.FxHueSaturation;
        if (double.IsFinite(saturation) && saturation < 0.95)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(120, (0.95 - saturation) * 110), 128, 128, 128)), rect);
        else if (double.IsFinite(saturation) && saturation > 1.05)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(60, (saturation - 1.05) * 45), 255, 170, 80)), rect);
        var hue = state.FxHueHue;
        if (double.IsFinite(hue) && Math.Abs(hue) > 0.5)
        {
            var normalized = ((hue % 360.0) + 360.0) % 360.0 / 360.0;
            var c = HsvToRgb(normalized, 0.65, 1.0);
            var alpha = (byte)Math.Clamp(18 + Math.Abs(hue) * 0.08, 18, 48);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), rect);
        }
        var contrast = state.FxContrast;
        if (contrast > 1.05)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(90, (contrast - 1) * 70), 255, 255, 255)), rect);
        else if (contrast < 0.95)
            context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(140, (1 - contrast) * 130), 0, 0, 0)), rect);
        var vignette = Math.Clamp(state.Vignette, 0, 1);
        if (vignette > 0.01)
        {
            var a = (byte)Math.Clamp(vignette * 190, 0, 255);
            var dark = Color.FromArgb(a, 0, 0, 0);
            var clear = Color.FromArgb(0, 0, 0, 0);
            IBrush Vg(RelativePoint from, RelativePoint to) => new LinearGradientBrush
            {
                StartPoint = from,
                EndPoint = to,
                GradientStops = { new GradientStop(dark, 0), new GradientStop(clear, 1) }
            };
            var band = Math.Max(18, Math.Min(size.Width, size.Height) * 0.16);
            context.FillRectangle(Vg(new RelativePoint(0, 0, RelativeUnit.Absolute), new RelativePoint(0, band, RelativeUnit.Absolute)), new Rect(0, 0, size.Width, band));
            context.FillRectangle(Vg(new RelativePoint(0, size.Height, RelativeUnit.Absolute), new RelativePoint(0, size.Height - band, RelativeUnit.Absolute)), new Rect(0, size.Height - band, size.Width, band));
            context.FillRectangle(Vg(new RelativePoint(0, 0, RelativeUnit.Absolute), new RelativePoint(band, 0, RelativeUnit.Absolute)), new Rect(0, 0, band, size.Height));
            context.FillRectangle(Vg(new RelativePoint(size.Width, 0, RelativeUnit.Absolute), new RelativePoint(size.Width - band, 0, RelativeUnit.Absolute)), new Rect(size.Width - band, 0, band, size.Height));
        }
        var currentMs = preview.BeatToMilliseconds(CurrentBeat);
        var noise = Math.Clamp(state.Static + state.Glitch * 0.4 + state.FxFilm * 0.25, 0, 1);
        if (noise > 0.01)
        {
            var random = new Random((int)Math.Floor(currentMs / 33));
            var count = (int)(18 + 46 * noise);
            for (var i = 0; i < count; i++)
            {
                var y = random.NextDouble() * size.Height;
                var h = 1 + random.NextDouble() * 3;
                var x = random.NextDouble() * size.Width * 0.4;
                var w = size.Width * (0.2 + random.NextDouble() * 0.6);
                var a = (byte)(noise * 70 * random.NextDouble());
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)), new Rect(x, y, w, h));
            }
        }
        var glitch = Math.Clamp(state.Glitch, 0, 1);
        if (glitch > 0.01)
        {
            var random = new Random((int)Math.Floor(currentMs / 40) + 71);
            for (var i = 0; i < 5; i++)
            {
                var y = random.NextDouble() * size.Height;
                var h = 2 + random.NextDouble() * 10 * glitch;
                var a = (byte)(80 * glitch);
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(a, 255, 60, 90)),
                    new Rect((random.NextDouble() - 0.5) * 30 * glitch, y, size.Width, h));
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(a, 0, 220, 255)),
                    new Rect((random.NextDouble() - 0.5) * -30 * glitch, y + h, size.Width, h));
            }
        }
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        h = (h % 1.0 + 1.0) % 1.0;
        var i = (int)Math.Floor(h * 6.0);
        var f = h * 6.0 - i;
        var p = v * (1 - s);
        var q = v * (1 - f * s);
        var t = v * (1 - (1 - f) * s);
        double r, g, b;
        switch (i % 6)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    private double VsmBeatJitterX(double noteBeat, VsmState? state, EditorScrollPreviewMap? preview)
    {
        if (state == null || preview == null) return 0;
        var value = state.BeatJitter;
        if (Math.Abs(value) < 1e-9) return 0;
        var currentBeat = CurrentBeat;
        var phase = currentBeat + 0.3;
        var t = phase % 1.0;
        if (t < 0) t += 1.0;
        if (t >= 0.7) return 0;
        double envelope;
        if (t < 0.3)
        {
            var u = t / 0.3;
            envelope = u * u;
        }
        else
        {
            var u = (t - 0.3) / 0.4;
            envelope = 1.0 - u * u;
        }
        var sign = phase % 2.0 < 1.0 ? 1.0 : -1.0;
        var currentMs = preview.BeatToMilliseconds(currentBeat);
        var noteMs = preview.BeatToMilliseconds(noteBeat);
        var trig = Math.Sin((noteMs - currentMs) / 60.0 + Math.PI / 2.0);
        return trig * value * 0.01 * 11.0 * sign * envelope;
    }
    public double NoteOpacity => noteOpacity;
    public double TrackOpacity => trackOpacity;
    public double BackgroundOpacity => backgroundOpacity;
    public WindowsNoteAnchorMode NoteAnchor => noteAnchor;
    public double JudgementLinePosition => judgementLinePosition;
    public double JudgementLineThickness => judgementLineThickness;
    public double JudgementLineOpacity => judgementLineOpacity;
    public double BarLineThickness => barLineThickness;
    public double SubdivisionLineThickness => subdivisionLineThickness;
    public bool SubdivisionCheckEnabled => subdivisionCheckEnabled;
    public bool HideLongNoteBodies => hideLongNoteBodies;
    public int PlacementGroup { get; set; }
    /// <summary>
    /// Group presentation (colour mode, numeric badge, annotation cards) plus
    /// the catalog that resolves names and custom colours.
    /// </summary>
    public WindowsGroupVisuals GroupVisuals
    {
        get => groupVisuals;
        set
        {
            var next = value ?? WindowsGroupVisuals.Default;
            if (ReferenceEquals(next, groupVisuals)) return;
            groupVisuals = next;
            noteAccent = null;
            annotationCards.Clear();
            groupTextCache.Clear();
            annotationTextCache.Clear();
            InvalidateVisual();
        }
    }
    /// <summary>Cards drawn by the last render, for hit testing beside the track.</summary>
    public IReadOnlyList<TimelineAnnotationCard> AnnotationCards => annotationCards;
    public bool ProEditorEnabled => proEditorEnabled;
    public int ProGridColumnCount => proGridColumnCount;
    public IReadOnlySet<int> HiddenGroups => hiddenGroups;
    public bool IsPlaybackActive => isPlaybackActive;
    /// <summary>Current 4KSP picker preset used by the native Tap/Long placement tools.</summary>
    public VividNoteStyle VividPlacementStyle { get; set; } = VividNoteStyle.Default;

    /// <summary>Editor preview toggle for SDVX arc/big notes (turn off to hide them on the timeline).</summary>
    public bool ShowSdvxNotes { get; set; } = true;
    /// <summary>Show the measure-number rail (tick rail + measure numbers) left of the track.</summary>
    public bool ShowMeasureNumberRail { get; set; } = true;

    public TimelineTool Tool
    {
        get => tool;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            var hadQuickPreview = quickDecorationActive;
            if (hadQuickPreview) CancelQuickDecorationPreview(announce: false);
            if (tool == value)
            {
                if (hadQuickPreview)
                {
                    InvalidateVisual();
                    StatusChanged?.Invoke(this,
                        AvaloniaLocalizationCatalog.Format("当前工具：{0}", ToolDisplayName(value)));
                }
                return;
            }
            if (resizingHoldTail) FinishHoldTailResize(releaseCapture: false);
            if (erasingStroke) FinishEraseStroke();
            // Switching tools completes an in-progress SDVX polyline (the
            // appended segments are real notes); it must never leave a ghost
            // preview active under Select.
            if (sdvxChainDrafting) FinishSdvxChainDraft(true);
            ReleaseInteractionCapture();
            ResetPointerInteraction();
            CancelRmSlideDraft(announce: false);
            // Clicking the other Flick direction while a Flick is pending
            // keeps the anchored position and just flips the chosen direction,
            // so the user can pick position → direction → distance → place.
            var requestedRight = value == TimelineTool.RmFlickRight;
            var keepRmFlickPending = rmFlickPending &&
                value is TimelineTool.RmFlickLeft or TimelineTool.RmFlickRight &&
                RmFreeRules.MaxFlickUnitsAt(
                    session?.Document.KeyCount ?? 4,
                    rmFlickAnchorLane,
                    requestedRight) >= 1;
            if (!keepRmFlickPending) CancelRmFlickPending(announce: false);
            ClearRmWaypointSelection(announce: false);
            tool = value;
            InvalidateVisual();
            if (keepRmFlickPending)
            {
                rmFlickPendingRight = requestedRight;
                rmFlickPendingUnits = Math.Clamp(rmFlickPendingUnits, 1,
                    RmFreeRules.MaxFlickUnitsAt(session!.Document.KeyCount, rmFlickAnchorLane, requestedRight));
                AnnounceRmFlickPending();
            }
            else
            {
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("当前工具：{0}", ToolDisplayName(value)));
            }
        }
    }
    public TimelinePerformanceRecorder Performance { get; } = new();

    public void SetChartBackgroundImage(Bitmap? image)
    {
        if (ReferenceEquals(chartBackgroundImage, image)) return;
        var previous = chartBackgroundImage;
        chartBackgroundImage = image;
        previous?.Dispose();
        InvalidateVisual();
    }

    /// <summary>
    /// Configures the looping editor background video/GIF. Passing a null or empty
    /// path clears the media layer; the static chart background remains as fallback.
    /// </summary>
    public void SetEditorBackgroundMedia(
        string? path,
        bool playing,
        bool loop,
        double offsetMs,
        int opacityPercent,
        int brightnessPercent,
        string? tintColor,
        int tintPercent,
        TimingMap? timingMap = null)
    {
        editorBackgroundTimingMap = timingMap;
        editorBackgroundPlayer.Load(path, playing, loop, offsetMs, opacityPercent, brightnessPercent,
            string.IsNullOrWhiteSpace(tintColor) ? "#4C8DFF" : tintColor, tintPercent);
        EnsureMediaAnimationTimer();
        InvalidateVisual();
    }

    public void SetEditorBackgroundPlayback(bool playing)
    {
        editorBackgroundPlayer.SetPlaying(playing);
        EnsureMediaAnimationTimer();
        InvalidateVisual();
    }

    public void SetEditorBackgroundLoop(bool loop)
    {
        editorBackgroundPlayer.SetLoop(loop);
        InvalidateVisual();
    }

    public void SetEditorBackgroundOffset(double offsetMs)
    {
        editorBackgroundPlayer.SetOffsetMs(offsetMs);
        InvalidateVisual();
    }

    public void SetEditorBackgroundAppearance(int opacityPercent, int brightnessPercent, string? tintColor, int tintPercent)
    {
        editorBackgroundPlayer.OpacityPercent = Math.Clamp(opacityPercent, 0, 100);
        editorBackgroundPlayer.BrightnessPercent = Math.Clamp(brightnessPercent, 0, 200);
        editorBackgroundPlayer.TintColor = string.IsNullOrWhiteSpace(tintColor) ? "#4C8DFF" : tintColor;
        editorBackgroundPlayer.TintPercent = Math.Clamp(tintPercent, 0, 100);
        InvalidateVisual();
    }

    public string EditorBackgroundDiagnostics => editorBackgroundPlayer.HasMedia
        ? $"媒体={Path.GetFileName(editorBackgroundPlayer.Path)}; 类型={(editorBackgroundPlayer.IsVideo ? "video" : "image/gif")}; 播放={editorBackgroundPlayer.Playing}; 循环={editorBackgroundPlayer.Loop}; 偏移={editorBackgroundPlayer.OffsetMs:0.##}ms; 不透明度={editorBackgroundPlayer.OpacityPercent}%; 亮度={editorBackgroundPlayer.BrightnessPercent}%; 染色={editorBackgroundPlayer.TintPercent}%"
        : "编辑器背景媒体：未加载";

    private string BuildAutomationHelpText()
    {
        var performance = Performance.Snapshot();
        var selectedNote = session?.Document.Notes.FirstOrDefault(note =>
            session.Selection.Contains(note.Id));
        var selectedState = selectedNote == null
            ? "SelectedNoteId=none; SelectedNoteLane=-1; SelectedNoteBeat=none"
            : string.Concat(
                "SelectedNoteId=", selectedNote.Id.ToString("D"),
                "; SelectedNoteLane=", selectedNote.Lane.ToString(CultureInfo.InvariantCulture),
                "; SelectedNoteBeat=", WindowsBeatDisplayFormat.Format(selectedNote.Beat));
        var backgroundState = editorBackgroundPlayer.HasMedia
            ? EditorBackgroundDiagnostics
            : chartBackgroundImage == null
                ? "背景预览未加载"
                : AvaloniaLocalizationCatalog.Format("背景预览已加载 {0}×{1}", chartBackgroundImage.PixelSize.Width, chartBackgroundImage.PixelSize.Height);
        return string.Concat(
            "时间轴实时状态; CurrentBeat=", CurrentBeat.ToString("R", CultureInfo.InvariantCulture),
            "; PixelsPerBeat=", PixelsPerBeat.ToString("R", CultureInfo.InvariantCulture),
            "; SnapDivision=", (session?.SnapDivision ?? 0).ToString(CultureInfo.InvariantCulture),
            "; SelectedNoteCount=", (session?.Selection.Count ?? 0).ToString(CultureInfo.InvariantCulture),
            "; SelectedTimingCount=", selectedTimingIds.Count.ToString(CultureInfo.InvariantCulture),
            "; OnlineCreatorCount=", onlineCreators.Count.ToString(CultureInfo.InvariantCulture),
            "; OnlineCreatorAvatarCount=", onlineCreators.Values.Count(creator =>
                creator.Avatar != null).ToString(CultureInfo.InvariantCulture),
            "; CreatorAttributedNoteCount=", (session?.Document.Notes.Count(note =>
                note.OnlineCreatorUserId > 0) ?? 0).ToString(CultureInfo.InvariantCulture),
            "; CreatorAttributedTimingCount=", (session?.Document.Timing.Count(timing =>
                timing.OnlineCreatorUserId > 0) ?? 0).ToString(CultureInfo.InvariantCulture),
            "; LastCreatorHoverUserId=", lastTooltipCreatorId.ToString(CultureInfo.InvariantCulture),
            "; CreatorHoverTooltip=", creatorHoverToolTip ?? "none",
            "; CreatorMarkersPlaybackSuppressed=", isPlaybackActive ? "true" : "false",
            "; RoomSyncWorkStatus=", roomSyncWorkStatus,
            "; RoomSyncFeedStatus=", roomSyncFeedStatus,
            "; RoomSyncRevision=", roomSyncRevision.ToString(CultureInfo.InvariantCulture),
            "; RoomSyncPendingOperationId=",
            roomSyncPendingOperationId?.ToString("D") ?? "none",
            "; RoomSyncConsecutiveWorkFailures=",
            roomSyncConsecutiveWorkFailures.ToString(CultureInfo.InvariantCulture),
            "; RoomSyncConsecutiveFeedFailures=",
            roomSyncConsecutiveFeedFailures.ToString(CultureInfo.InvariantCulture),
            "; OwnerProtectedRegionCount=", (session?.OwnerProtectedRegions.Count ?? 0)
                .ToString(CultureInfo.InvariantCulture),
            "; ", selectedState,
            "; ", backgroundState,
            "; GridLaneWidth=", gridLaneWidth.ToString("R", CultureInfo.InvariantCulture),
            "; NoteWidth=", noteWidth.ToString("R", CultureInfo.InvariantCulture),
            "; NoteHeight=", noteHeight.ToString("R", CultureInfo.InvariantCulture),
            "; NoteOpacity=", noteOpacity.ToString("R", CultureInfo.InvariantCulture),
            "; MainTrackOffset=", mainTrackOffset.ToString("R", CultureInfo.InvariantCulture),
            "; JudgementLinePosition=",
            judgementLinePosition.ToString("R", CultureInfo.InvariantCulture),
            "; JudgementLineThickness=",
            judgementLineThickness.ToString("R", CultureInfo.InvariantCulture),
            "; JudgementLineOpacity=",
            judgementLineOpacity.ToString("R", CultureInfo.InvariantCulture),
            "; BarLineThickness=",
            barLineThickness.ToString("R", CultureInfo.InvariantCulture),
            "; SubdivisionLineThickness=",
            subdivisionLineThickness.ToString("R", CultureInfo.InvariantCulture),
            "; SubdivisionCheckEnabled=", subdivisionCheckEnabled ? "true" : "false",
            "; NoteAnchor=", noteAnchor.ToString(),
            "; RenderSamples=", performance.RenderMilliseconds.Samples
                .ToString(CultureInfo.InvariantCulture),
            "; InputToRenderSamples=", performance.InputToRenderMilliseconds.Samples
                .ToString(CultureInfo.InvariantCulture),
            "; InputToRenderMsP50=", performance.InputToRenderMilliseconds.P50
                .ToString("R", CultureInfo.InvariantCulture),
            "; InputToRenderMsP95=", performance.InputToRenderMilliseconds.P95
                .ToString("R", CultureInfo.InvariantCulture),
            "; InputToRenderMsP99=", performance.InputToRenderMilliseconds.P99
                .ToString("R", CultureInfo.InvariantCulture),
            "; Note 对齐 ", TimelinePlacementGeometry.DisplayName(noteAnchor));
    }

    /// <summary>Shows the VSM mod badges on the right side of the timeline (right of the track).</summary>
    public bool ShowVsmEffectMarkers { get; set; } = true;

    /// <summary>Raised with the (0-based) beat when a VSM side marker is clicked.</summary>
    public event EventHandler<double>? VsmEffectMarkerClicked;

    public event EventHandler<double>? CurrentBeatChanged;
    public event EventHandler<double>? PixelsPerBeatChanged;
    public event EventHandler? SelectionChanged;
    public event EventHandler? TimingSelectionChanged;
    public event EventHandler? ChartIssuesChanged;
    public event EventHandler<TimingDeleteRequestedEventArgs>? TimingDeleteRequested;
    public event EventHandler<AnnotationEditRequestedEventArgs>? AnnotationEditRequested;
    public event EventHandler<string>? EditPermissionDenied;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? HoverChanged;
    public event EventHandler<ProEditorTrackPanState>? TrackPanChanged;
    public event EventHandler<TimelineManualNavigationEventArgs>? ManualNavigationRequested;

    public IReadOnlyCollection<Guid> SelectedTimingIds => selectedTimingIds;
    public Guid? PrimarySelectedTimingId { get; private set; }
    public IReadOnlyList<ChartIssue> ChartIssues => chartIssues;

    public TimelineHoldTailEvidenceTarget? GetSelectedHoldTailEvidenceTarget()
    {
        if (session == null) return null;
        var note = session.Document.Notes.FirstOrDefault(candidate =>
            session.Selection.Contains(candidate.Id) &&
            !hiddenGroups.Contains(candidate.Group) &&
            (proEditorEnabled || !candidate.IsDraft) &&
            candidate.EndBeat.HasValue);
        if (note?.EndBeat is not { } endBeat) return null;
        var geometry = GetGeometry(session.Document.KeyCount);
        var column = ProEditorWorkspaceGeometry.GetColumn(note);
        return new TimelineHoldTailEvidenceTarget(
            note.Id,
            column,
            note.Beat,
            endBeat,
            new Point(
                geometry.TrackLeft + (column + .5) * geometry.LaneWidth,
                NoteYAtBeat(endBeat, geometry)));
    }

    public TimelinePlacementEvidenceTarget? GetFreeTapEvidenceTarget() =>
        GetPlacementEvidenceProbe()?.TapTarget;

    /// <summary>
    /// Returns one immutable Tap target and one immutable Hold gesture for the
    /// current session binding. A successful probe remains frozen even when the
    /// document changes, so primary and post-interaction captures use identical
    /// surface coordinates. Assigning a different Session starts a new probe.
    /// </summary>
    public TimelinePlacementEvidenceProbe? GetPlacementEvidenceProbe()
    {
        if (placementEvidenceProbe != null) return placementEvidenceProbe;
        placementEvidenceProbe = CreatePlacementEvidenceProbe();
        return placementEvidenceProbe;
    }

    public TimelineProEditorEvidenceProbe? GetProEditorEvidenceProbe()
    {
        if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0 ||
            session.Document.KeyCount < 4)
            return null;

        const int draftColumn = 4;
        const int officialColumn = 3;
        var range = GetProEditorColumnRange();
        if (!range.Contains(draftColumn) || !range.Contains(officialColumn)) return null;

        var geometry = GetGeometry(session.Document.KeyCount);
        var division = Math.Clamp(session.SnapDivision, 1, 1920);
        if (!TryCreateEvidenceBeat(0, division, out var tapBeat) ||
            !TryCreateEvidenceBeat(2, division, out var holdEndBeat))
            return null;
        Point PointAt(int column, BeatPosition beat) => new(
            geometry.TrackLeft + (column + .5) * geometry.LaneWidth,
            NoteYAtBeat(beat, geometry));

        var draftTap = new TimelinePlacementEvidenceTarget(
            draftColumn,
            tapBeat,
            PointAt(draftColumn, tapBeat));
        return new TimelineProEditorEvidenceProbe(
            draftTap,
            new TimelinePlacementEvidenceTarget(
                officialColumn,
                tapBeat,
                PointAt(officialColumn, tapBeat)),
            draftTap,
            new TimelinePlacementEvidenceTarget(
                draftColumn,
                holdEndBeat,
                PointAt(draftColumn, holdEndBeat)));
    }

    private TimelinePlacementEvidenceProbe? CreatePlacementEvidenceProbe()
    {
        if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0) return null;
        var safeInset = TimelineEdgeScroll.EdgeBand + noteHeight / 2;
        if (Bounds.Height <= safeInset * 2) return null;

        EnsureIndex();
        var geometry = GetGeometry(session.Document.KeyCount);
        var division = Math.Clamp(session.SnapDivision, 1, 1920);
        var minimumBeat = Math.Max(0, BeatAtY(Bounds.Height - safeInset, geometry));
        var maximumBeat = Math.Max(minimumBeat, BeatAtY(safeInset, geometry));
        if (!double.IsFinite(minimumBeat) || !double.IsFinite(maximumBeat)) return null;

        var firstCell = Math.Max(0L, checked((long)Math.Floor(minimumBeat * division)));
        var lastCell = Math.Max(firstCell, checked((long)Math.Ceiling(maximumBeat * division)));
        var cellStride = Math.Max(
            1L,
            checked((long)Math.Ceiling((noteHeight + 8) * division / Math.Max(1, EffectivePixelsPerBeat))));
        var holdCellSpan = Math.Max(
            1L,
            checked((long)Math.Ceiling((noteHeight * 2) * division / Math.Max(1, EffectivePixelsPerBeat))));
        var hitTolerance = noteHeight / Math.Max(1, EffectivePixelsPerBeat);
        var tapCandidates = BuildTapEvidenceCandidates(
            geometry,
            division,
            firstCell,
            lastCell,
            cellStride,
            safeInset,
            hitTolerance);
        var holdCandidates = BuildHoldEvidenceCandidates(
            geometry,
            division,
            firstCell,
            lastCell,
            cellStride,
            holdCellSpan,
            safeInset,
            hitTolerance);

        foreach (var tap in tapCandidates)
        foreach (var hold in holdCandidates)
        {
            if (tap.Lane == hold.Start.Lane && RangesIntersect(
                    tap.Beat.Value - hitTolerance,
                    tap.Beat.Value + hitTolerance,
                    hold.Start.Beat.Value - hitTolerance,
                    hold.End.Beat.Value + hitTolerance))
                continue;
            return new TimelinePlacementEvidenceProbe(tap, hold.Start, hold.End);
        }
        return null;
    }

    private List<TimelinePlacementEvidenceTarget> BuildTapEvidenceCandidates(
        TimelineGeometry geometry,
        int division,
        long firstCell,
        long lastCell,
        long cellStride,
        double safeInset,
        double hitTolerance)
    {
        const int candidateLimit = 256;
        var candidates = new List<TimelinePlacementEvidenceTarget>();
        foreach (var cell in EnumerateEvidenceCells(firstCell, lastCell, cellStride))
        {
            if (!TryCreateEvidenceBeat(cell, division, out var beat)) continue;
            var y = NoteYAtBeat(beat, geometry);
            if (!IsEvidencePointSafe(y, safeInset) ||
                session!.IntersectsOwnerProtectedRegion(beat, beat))
                continue;
            for (var lane = 0; lane < session.Document.KeyCount; lane++)
            {
                if (!IsEvidenceRangeFree(
                        lane,
                        beat.Value - hitTolerance,
                        beat.Value + hitTolerance))
                    continue;
                candidates.Add(new TimelinePlacementEvidenceTarget(
                    lane,
                    beat,
                    new Point(
                        geometry.TrackLeft + (lane + .5) * geometry.LaneWidth,
                        y)));
                if (candidates.Count >= candidateLimit) return candidates;
            }
        }
        return candidates;
    }

    private List<(TimelinePlacementEvidenceTarget Start, TimelinePlacementEvidenceTarget End)>
        BuildHoldEvidenceCandidates(
            TimelineGeometry geometry,
            int division,
            long firstCell,
            long lastCell,
            long cellStride,
            long holdCellSpan,
            double safeInset,
            double hitTolerance)
    {
        const int candidateLimit = 256;
        var candidates = new List<(
            TimelinePlacementEvidenceTarget Start,
            TimelinePlacementEvidenceTarget End)>();
        foreach (var startCell in EnumerateEvidenceCells(firstCell, lastCell, cellStride))
        {
            if (startCell > lastCell - holdCellSpan) continue;
            var endCell = startCell + holdCellSpan;
            if (!TryCreateEvidenceBeat(startCell, division, out var startBeat) ||
                !TryCreateEvidenceBeat(endCell, division, out var endBeat))
                continue;
            var startY = NoteYAtBeat(startBeat, geometry);
            var endY = NoteYAtBeat(endBeat, geometry);
            if (!IsEvidencePointSafe(startY, safeInset) ||
                !IsEvidencePointSafe(endY, safeInset) ||
                session!.IntersectsOwnerProtectedRegion(startBeat, endBeat))
                continue;
            for (var lane = 0; lane < session.Document.KeyCount; lane++)
            {
                if (!IsEvidenceRangeFree(
                        lane,
                        startBeat.Value - hitTolerance,
                        endBeat.Value + hitTolerance))
                    continue;
                var x = geometry.TrackLeft + (lane + .5) * geometry.LaneWidth;
                candidates.Add((
                    new TimelinePlacementEvidenceTarget(lane, startBeat, new Point(x, startY)),
                    new TimelinePlacementEvidenceTarget(lane, endBeat, new Point(x, endY))));
                if (candidates.Count >= candidateLimit) return candidates;
            }
        }
        return candidates;
    }

    private IEnumerable<long> EnumerateEvidenceCells(long firstCell, long lastCell, long stride)
    {
        stride = Math.Max(1, stride);
        var span = lastCell - firstCell;
        for (var offset = 0L; offset < stride && offset <= span; offset++)
        {
            var cell = firstCell + offset;
            while (cell <= lastCell)
            {
                yield return cell;
                if (lastCell - cell < stride) break;
                cell += stride;
            }
        }
    }

    private bool TryCreateEvidenceBeat(long cell, int division, out BeatPosition beat)
    {
        beat = BeatPosition.Zero;
        var whole = Math.DivRem(cell, division, out var subdivision);
        if (whole is < 0 or > int.MaxValue) return false;
        beat = noteAnchor == WindowsNoteAnchorMode.CellCenter
            ? BeatPosition.Preserve(
                (int)whole,
                checked((int)(subdivision * 2 + 1)),
                checked(division * 2))
            : BeatPosition.Preserve(
                (int)whole,
                checked((int)subdivision),
                division);
        return true;
    }

    private bool IsEvidencePointSafe(double y, double safeInset) =>
        double.IsFinite(y) && y >= safeInset && y <= Bounds.Height - safeInset;

    private bool IsEvidenceRangeFree(int lane, double minimumBeat, double maximumBeat)
    {
        noteIndex.Query(minimumBeat, maximumBeat, hitScratch);
        return hitScratch.All(note => note.Lane != lane);
    }

    private static bool RangesIntersect(
        double firstStart,
        double firstEnd,
        double secondStart,
        double secondEnd) =>
        firstStart <= secondEnd && secondStart <= firstEnd;

    public void SetSelectedTiming(Guid? timingId) =>
        SetSelectedTimings(timingId.HasValue ? [timingId.Value] : [], timingId);

    public void SetSubdivisionCheckEnabled(bool enabled)
    {
        if (subdivisionCheckEnabled == enabled) return;
        subdivisionCheckEnabled = enabled;
        InvalidateVisual();
    }

    public bool HideOobLabels => hideOobLabels;

    public bool HideVerticalGuides => hideVerticalGuides;
    public bool LaneDetachEnabled => laneDetachEnabled;

    public void SetLaneDetachEnabled(bool enabled)
    {
        if (laneDetachEnabled == enabled) return;
        laneDetachEnabled = enabled;
        InvalidateVisual();
    }

    public bool ShowNotesAboveMask => showNotesAboveMask;

    public void SetShowNotesAboveMask(bool enabled)
    {
        if (showNotesAboveMask == enabled) return;
        showNotesAboveMask = enabled;
        InvalidateVisual();
    }

    public void SetHideVerticalGuides(bool enabled)
    {
        if (hideVerticalGuides == enabled) return;
        hideVerticalGuides = enabled;
        InvalidateVisual();
    }

    public void SetHideOobLabels(bool enabled)
    {
        if (hideOobLabels == enabled) return;
        hideOobLabels = enabled;
        InvalidateVisual();
    }

    /// <summary>RM 折线“细线”外观：更细、方形端点 / 方角；默认关闭保持现有绿色造型。</summary>
    public bool RmSlideThinStyle
    {
        get => rmSlideThinStyle;
        set
        {
            if (rmSlideThinStyle == value) return;
            rmSlideThinStyle = value;
            InvalidateVisual();
        }
    }

    /// <summary>放置 RM 折线时的 Key 音开关（可多选）：开头（折线起点）。</summary>
    public bool RmSlideKeysoundHead { get => rmSlideKeysoundHead; set => rmSlideKeysoundHead = value; }
    /// <summary>放置 RM 折线时的 Key 音开关（可多选）：折线节点。</summary>
    public bool RmSlideKeysoundMiddle { get => rmSlideKeysoundMiddle; set => rmSlideKeysoundMiddle = value; }
    /// <summary>放置 RM 折线时的 Key 音开关（可多选）：尾部（折线终点）。</summary>
    public bool RmSlideKeysoundTail { get => rmSlideKeysoundTail; set => rmSlideKeysoundTail = value; }

    /// <summary>
    /// 新 RM 折线放置时使用的分组颜色（#RRGGBB）；null = 不分组（默认绿色外观）。
    /// 颜色只在放下滑条头那一刻锁定进草稿，之后直到折线结束都不改变。
    /// </summary>
    public string? RmSlidePlacementColor
    {
        get => rmSlidePlacementColor;
        set => rmSlidePlacementColor = string.IsNullOrWhiteSpace(value)
            ? null
            : RmFreeRules.NormalizeSlideColor(value);
    }

    /// <summary>放置新 RM 折线时是否同时把它加入当前放置分组（PlacementGroup）的 Note 分组。</summary>
    public bool RmSlideGroupAddToGroup
    {
        get => rmSlideGroupAddToGroup;
        set => rmSlideGroupAddToGroup = value;
    }

    public void SetHideLongNoteBodies(bool enabled)
    {
        if (hideLongNoteBodies == enabled) return;
        hideLongNoteBodies = enabled;
        InvalidateVisual();
    }

    public void SetSelectedTimings(IEnumerable<Guid> timingIds, Guid? primaryTimingId = null)
    {
        ArgumentNullException.ThrowIfNull(timingIds);
        var next = timingIds.ToHashSet();
        if (session != null)
        {
            var existing = session.Document.Timing.Select(timing => timing.Id).ToHashSet();
            next.IntersectWith(existing);
        }
        var nextPrimary = primaryTimingId.HasValue && next.Contains(primaryTimingId.Value)
            ? primaryTimingId
            : PrimarySelectedTimingId.HasValue && next.Contains(PrimarySelectedTimingId.Value)
                ? PrimarySelectedTimingId
                : next.Cast<Guid?>().FirstOrDefault();
        if (selectedTimingIds.SetEquals(next) && PrimarySelectedTimingId == nextPrimary) return;
        selectedTimingIds.Clear();
        selectedTimingIds.UnionWith(next);
        PrimarySelectedTimingId = nextPrimary;
        TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>Silent beat override for frame capture/recording (no events, no UI churn).</summary>
    public void SetCaptureBeatSilent(double beat)
    {
        CurrentBeat = double.IsFinite(beat) ? Math.Max(0, beat) : 0;
    }

    public IReadOnlySet<int> HiddenNoteGroups => hiddenGroups;

    public void SetCurrentBeat(double beat)
    {
        beat = double.IsFinite(beat) ? Math.Max(0, beat) : 0;
        if (Math.Abs(CurrentBeat - beat) < 1e-9) return;
        CurrentBeat = beat;
        InvalidateVisual();
        CurrentBeatChanged?.Invoke(this, beat);
    }

    private void SetCurrentBeatFromManualNavigation(double beat)
    {
        ManualNavigationRequested?.Invoke(
            this,
            new TimelineManualNavigationEventArgs(changesBeat: true));
        SetCurrentBeat(beat);
    }

    public void SetZoom(double pixelsPerBeat)
    {
        var next = Math.Clamp(pixelsPerBeat, 24, 480);
        if (Math.Abs(PixelsPerBeat - next) < .001) return;
        PixelsPerBeat = next;
        InvalidateAudioScene();
        InvalidateVisual();
        PixelsPerBeatChanged?.Invoke(this, next);
    }

    public void ConfigureView(
        double laneWidth,
        double beatHeight,
        double requestedNoteWidth,
        double requestedNoteHeight,
        double requestedNoteOpacity,
        double requestedJudgementLinePosition,
        double requestedJudgementLineThickness,
        double requestedJudgementLineOpacity,
        WindowsNoteAnchorMode requestedNoteAnchor = WindowsNoteAnchorMode.CellBottom,
        double requestedBarLineThickness =
            WindowsEditorViewSettings.DefaultBarLineThickness,
        double requestedSubdivisionLineThickness =
            WindowsEditorViewSettings.DefaultSubdivisionLineThickness,
        double requestedTrackOpacity = WindowsEditorViewSettings.DefaultTrackOpacity)
    {
        gridLaneWidth = Math.Clamp(
            double.IsFinite(laneWidth) ? laneWidth : WindowsEditorViewSettings.DefaultGridLaneWidth,
            32,
            180);
        noteWidth = Math.Clamp(
            double.IsFinite(requestedNoteWidth)
                ? requestedNoteWidth
                : WindowsEditorViewSettings.DefaultNoteWidth,
            12,
            172);
        configuredNoteHeight = Math.Clamp(
            double.IsFinite(requestedNoteHeight)
                ? requestedNoteHeight
                : WindowsEditorViewSettings.DefaultNoteHeight,
            8,
            128);
        noteOpacity = Math.Clamp(
            double.IsFinite(requestedNoteOpacity) ? requestedNoteOpacity : 1,
            .05,
            1);
        trackOpacity = Math.Clamp(
            double.IsFinite(requestedTrackOpacity)
                ? requestedTrackOpacity
                : WindowsEditorViewSettings.DefaultTrackOpacity,
            0,
            1);
        judgementLinePosition = Math.Clamp(
            double.IsFinite(requestedJudgementLinePosition)
                ? requestedJudgementLinePosition
                : WindowsEditorViewSettings.DefaultJudgementLinePosition,
            .15,
            .95);
        judgementLineThickness = Math.Clamp(
            double.IsFinite(requestedJudgementLineThickness)
                ? requestedJudgementLineThickness
                : WindowsEditorViewSettings.DefaultJudgementLineThickness,
            .5,
            6);
        judgementLineOpacity = Math.Clamp(
            double.IsFinite(requestedJudgementLineOpacity)
                ? requestedJudgementLineOpacity
                : WindowsEditorViewSettings.DefaultJudgementLineOpacity,
            .1,
            1);
        barLineThickness = Math.Clamp(
            double.IsFinite(requestedBarLineThickness)
                ? requestedBarLineThickness
                : WindowsEditorViewSettings.DefaultBarLineThickness,
            .5,
            6);
        subdivisionLineThickness = Math.Clamp(
            double.IsFinite(requestedSubdivisionLineThickness)
                ? requestedSubdivisionLineThickness
                : WindowsEditorViewSettings.DefaultSubdivisionLineThickness,
            .3,
            3);
        noteAnchor = TimelinePlacementGeometry.NormalizeAnchor(requestedNoteAnchor);
        judgementPen = new Pen(JudgementBrush, judgementLineThickness);
        var barStyle = WindowsTimelineVisualParityPolicy.ResolveGridLineStyle(
            WindowsTimelineGridLineKind.Bar);
        barGridPen = new Pen(
            new SolidColorBrush(Color.Parse(barStyle.Color)),
            barLineThickness);
        subdivisionGridPens = Enum
            .GetValues<WindowsTimelineGridLineKind>()
            .ToDictionary(
                kind => kind,
                kind =>
                {
                    var style = WindowsTimelineVisualParityPolicy.ResolveGridLineStyle(kind);
                    return (IPen)new Pen(
                        new SolidColorBrush(Color.Parse(style.Color)),
                        WindowsTimelineVisualParityPolicy.ResolveConfiguredGridLineThickness(
                            kind,
                            subdivisionLineThickness,
                            barLineThickness));
                });
        SetZoom(beatHeight);
        InvalidateAudioScene();
        InvalidateVisual();
        RaiseTrackPanChanged();
    }

    public void SetMainTrackOffset(double offset)
    {
        var next = Math.Clamp(double.IsFinite(offset) ? Math.Round(offset) : 0, -600, 600);
        if (Math.Abs(mainTrackOffset - next) < .001) return;
        mainTrackOffset = next;
        InvalidateAudioScene();
        InvalidateVisual();
        RaiseTrackPanChanged();
    }

    public void SetBackgroundOpacity(double opacity)
    {
        var normalized = Math.Clamp(double.IsFinite(opacity) ? opacity : 0, 0, 1);
        if (Math.Abs(backgroundOpacity - normalized) < .000001) return;
        backgroundOpacity = normalized;
        InvalidateVisual();
    }

    public void SetUnsnapScrollDivision(int division)
    {
        var next = division is >= 1 and <= 1920
            ? division
            : WindowsEditorViewSettings.DefaultUnsnapScrollDivision;
        if (unsnapScrollDivision == next) return;
        unsnapScrollDivision = next;
    }

    /// <summary>
    /// Applies the three configurable wheel gestures in one call, because the
    /// wheel handler has to compare them together to keep exactly one of them
    /// winning a given modifier set.
    /// </summary>
    public void SetWheelModifiers(
        KeyModifiers quickScroll,
        KeyModifiers zoom,
        KeyModifiers pan)
    {
        wheelQuickScrollModifiers = quickScroll;
        wheelZoomModifiers = zoom;
        wheelPanModifiers = pan;
    }

    public void SetProEditor(bool enabled)
    {
        if (proEditorEnabled == enabled) return;
        if (touchBlankGesturePending || workspacePanning ||
            dragging || movingTiming || resizingHoldTail ||
            marqueeSelecting || placingNote || erasingStroke)
        {
            ReleaseInteractionCapture();
            ResetPointerInteraction();
        }

        proEditorEnabled = enabled;
        var selectionChanged = PruneNonInteractiveNoteSelection();

        InvalidateVisual();
        RaiseTrackPanChanged();
        if (selectionChanged) SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, enabled
            ? AvaloniaLocalizationCatalog.Format("ProEditor：{0} 列 · 中键 / Space+左拖 / Shift+滚轮横移", proGridColumnCount)
            : "普通工作区：草稿 Note 已隐藏");
    }

    public void SetProGridColumnCount(int totalColumns)
    {
        var keyCount = session?.Document.KeyCount ?? 1;
        var next = ProEditorWorkspaceGeometry.NormalizeTotalColumns(keyCount, totalColumns);
        if (proGridColumnCount == next) return;
        proGridColumnCount = next;
        InvalidateVisual();
        RaiseTrackPanChanged();
    }

    public ProEditorColumnRange GetWorkspaceColumnRange()
    {
        if (session == null) return new ProEditorColumnRange(0, -1);
        var keyCount = session.Document.KeyCount;
        var range = proEditorEnabled
            ? GetProEditorColumnRange()
            : new ProEditorColumnRange(0, keyCount - 1);
        if (session.Document.Vivid is { OutOfBoundsPlacementEnabled: true } oob)
        {
            var oobTracks = oob.EffectiveOobTracks();
            // Position 1..8 is a lane position (not a count); the workspace
            // reserves that many virtual slots on each side so position N has
            // a stable column, while drawing still happens only for segments.
            var leftColumns = oobTracks.Where(t => t.Side < 0).Select(t => Math.Clamp(t.Position, 1, VividChartData.MaxOverflowColumnsPerSide)).DefaultIfEmpty(0).Max();
            var rightColumns = oobTracks.Where(t => t.Side > 0).Select(t => Math.Clamp(t.Position, 1, VividChartData.MaxOverflowColumnsPerSide)).DefaultIfEmpty(0).Max();
            var minimum = Math.Min(range.Minimum, -leftColumns);
            var maximum = Math.Max(range.Maximum, keyCount + rightColumns - 1);
            range = new ProEditorColumnRange(minimum, maximum);
        }
        return range;
    }

    private ProEditorColumnRange GetProEditorColumnRange()
    {
        if (session == null) return new ProEditorColumnRange(0, -1);
        EnsureIndex();
        var configured = ProEditorWorkspaceGeometry.ResolveColumnRange(
            session.Document.KeyCount,
            proGridColumnCount);
        return noteIndex.DraftColumnExtent is { } drafts
            ? new ProEditorColumnRange(
                Math.Min(configured.Minimum, drafts.Minimum),
                Math.Max(configured.Maximum, drafts.Maximum))
            : configured;
    }

    public ProEditorTrackPanState GetTrackPanState()
    {
        if (session == null || !proEditorEnabled || Bounds.Width <= 0)
            return new ProEditorTrackPanState(0, 0, 0, false);
        var geometry = GetGeometry(session.Document.KeyCount);
        return ProEditorWorkspaceGeometry.ResolveTrackPan(
            Bounds.Width,
            geometry.BaseTrackLeft,
            geometry.OfficialTrackWidth,
            geometry.LaneWidth,
            proTrackOffset,
            enabled: true);
    }

    public Rect GetActiveTrackBounds()
    {
        if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0) return default;
        var geometry = GetGeometry(session.Document.KeyCount);
        return new Rect(
            geometry.TrackLeft,
            0,
            geometry.OfficialTrackWidth,
            Bounds.Height);
    }

    public TimelineProEditorGeometryDiagnostics GetProEditorGeometryDiagnostics()
    {
        if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return default;
        var bounds = GetActiveTrackBounds();
        return new TimelineProEditorGeometryDiagnostics(
            bounds.Width / Math.Max(1, session.Document.KeyCount),
            bounds.Left,
            bounds.Right);
    }

    public void SetTrackPanOffset(double offset)
    {
        if (session == null || !proEditorEnabled) return;
        var state = GetTrackPanState();
        var next = Math.Clamp(
            double.IsFinite(offset) ? offset : 0,
            state.Minimum,
            state.Maximum);
        if (Math.Abs(proTrackOffset - next) < .001) return;
        proTrackOffset = next;
        InvalidateVisual();
        RaiseTrackPanChanged();
    }

    public void SetSpacePanModifier(bool enabled)
    {
        spacePanModifier = enabled;
        if (enabled) spacePanUsed = false;
    }

    public bool EndSpacePanModifier()
    {
        var used = spacePanUsed;
        spacePanModifier = false;
        spacePanUsed = false;
        return used;
    }

    private void RaiseTrackPanChanged() => TrackPanChanged?.Invoke(this, GetTrackPanState());

    public void SetHiddenGroups(IEnumerable<int> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var next = groups.Where(group => group is >= 0 and <= ushort.MaxValue).ToHashSet();
        if (hiddenGroups.SetEquals(next)) return;
        if (dragging || movingTiming || resizingHoldTail || marqueeSelecting || placingNote || erasingStroke)
        {
            ReleaseInteractionCapture();
            ResetPointerInteraction();
        }
        hiddenGroups = next;
        var selectionChanged = PruneNonInteractiveNoteSelection();
        InvalidateVisual();
        if (selectionChanged) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetOnlineCreators(IReadOnlyDictionary<long, OnlineCreatorAppearance> creators)
    {
        ArgumentNullException.ThrowIfNull(creators);
        if (onlineCreators.Count == creators.Count &&
            creators.All(pair =>
                onlineCreators.TryGetValue(pair.Key, out var current) &&
                string.Equals(current.Name, pair.Value.Name, StringComparison.Ordinal) &&
                ReferenceEquals(current.Avatar, pair.Value.Avatar)))
            return;

        onlineCreators = new Dictionary<long, OnlineCreatorAppearance>(creators);
        creatorTextCache.Clear();
        InvalidateVisual();
    }

    public void SetRoomSyncDiagnostics(
        string workStatus,
        string feedStatus,
        long revision,
        Guid? pendingOperationId,
        int consecutiveWorkFailures,
        int consecutiveFeedFailures)
    {
        roomSyncWorkStatus = string.IsNullOrWhiteSpace(workStatus) ? "none" : workStatus;
        roomSyncFeedStatus = string.IsNullOrWhiteSpace(feedStatus) ? "none" : feedStatus;
        roomSyncRevision = revision;
        roomSyncPendingOperationId = pendingOperationId;
        roomSyncConsecutiveWorkFailures = Math.Max(0, consecutiveWorkFailures);
        roomSyncConsecutiveFeedFailures = Math.Max(0, consecutiveFeedFailures);
    }

    public void ResetRoomSyncDiagnostics() =>
        SetRoomSyncDiagnostics("none", "none", -1, null, 0, 0);

    public void SetPlaybackActive(bool active)
    {
        if (isPlaybackActive == active) return;
        isPlaybackActive = active;
        InvalidateVisual();
    }

    public bool PruneNonInteractiveNoteSelection()
    {
        if (session == null || session.Selection.Count == 0) return false;
        EnsureIndex();
        var interactiveIds = session.Selection
            .Where(id => noteIndex.FindById(id) is { } note &&
                         (proEditorEnabled || !note.IsDraft) &&
                         !hiddenGroups.Contains(note.Group))
            .ToHashSet();
        if (session.Selection.SetEquals(interactiveIds)) return false;
        session.Selection.Clear();
        session.Selection.UnionWith(interactiveIds);
        return true;
    }

    public void SetAudioVisualization(
        AudioVisualization? visualization,
        TimingMap? timingMap,
        bool waveformVisible,
        bool spectrogramVisible)
    {
        if (ReferenceEquals(audioVisualization, visualization) &&
            ReferenceEquals(audioVisualizationTimingMap, timingMap) &&
            backgroundWaveformVisible == waveformVisible &&
            backgroundSpectrogramVisible == spectrogramVisible) return;
        audioVisualization = visualization;
        audioVisualizationTimingMap = timingMap;
        backgroundWaveformVisible = waveformVisible;
        backgroundSpectrogramVisible = spectrogramVisible;
        InvalidateAudioScene();
        InvalidateVisual();
    }

    /// <summary>
    /// Applies the user's background-spectrogram strength (how prominent the
    /// layer is, 0.2–1) and detail (0 = only onsets, 1 = everything above the
    /// noise floor). Strength only changes how the retained scene is drawn;
    /// detail changes the pixels, so it rebuilds the scene.
    /// </summary>
    public void SetSpectrogramAppearance(double strength, double detail)
    {
        var nextStrength = Math.Clamp(double.IsFinite(strength) ? strength : DefaultBackgroundSpectrogramStrength, .2, 1);
        var nextDetail = SpectrogramLevelMapping.NormalizeDetail(detail);
        var detailChanged = Math.Abs(nextDetail - spectrogramDetail) > 1e-6;
        if (!detailChanged && Math.Abs(nextStrength - spectrogramStrength) < 1e-6) return;
        spectrogramStrength = nextStrength;
        spectrogramDetail = nextDetail;
        if (detailChanged && backgroundSpectrogramVisible) CancelAudioSceneBuild();
        InvalidateVisual();
    }

    public TimelineAudioBackgroundDiagnostics GetAudioBackgroundDiagnostics() => new(
        VisualizationAttached: audioVisualization != null && audioVisualizationTimingMap != null,
        WaveformVisible: backgroundWaveformVisible,
        SpectrogramVisible: backgroundSpectrogramVisible,
        SceneReady: audioScene != null,
        BuildPending: audioSceneBuildPending,
        SceneBeat: audioScene?.SceneBeat,
        WaveformRows: audioScene?.WaveformPeaks?.Length ?? 0,
        SpectrogramWidth: audioScene?.Spectrogram?.Width ?? 0,
        SpectrogramRows: audioScene?.Spectrogram?.Height ?? 0,
        SpectrogramBitmapReady: audioSpectrogramBitmap != null);

    public void MarkSyntheticInput()
    {
        Performance.MarkInput();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            context.FillRectangle(SurfaceBrush, new Rect(Bounds.Size));
            return;
        }
        RenderScene(context);
    }

    private void RenderScene(DrawingContext context)
    {
        var startedAt = Performance.BeginRender();
        var visited = 0;
        try
        {
            base.Render(context);
            context.FillRectangle(SurfaceBrush, new Rect(Bounds.Size));
            if (session == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            EnsureIndex();

            var geometry = GetGeometry(session.Document.KeyCount);
        var minimumBeat = Math.Max(0, BeatAtY(Bounds.Height + noteHeight, geometry));
        var maximumBeat = Math.Max(minimumBeat, BeatAtY(-noteHeight, geometry));
        var minimumStoredBeat = Math.Max(
            0,
            minimumBeat - GetMaximumStoredRenderBeatAdjustment());
            DrawChartBackground(context);
            // The track mask dims the chart background image so Notes stay
            // readable. The waveform and spectrogram are editing aids, not part
            // of that image: drawn under the mask they lost ~70% of their
            // contrast at the default track opacity and were barely visible.
            DrawTrackMask(context, geometry);
            DrawAudioBackground(context, geometry);
            DrawLaneLines(context, geometry);
            DrawOwnerProtectedRegions(context, geometry, minimumBeat, maximumBeat);
            DrawGrid(context, geometry);
            DrawOobGhostLanes(context, geometry, minimumBeat, maximumBeat);
            DrawVividTrackDecals(context, geometry);

            visited = noteIndex.Query(
                minimumStoredBeat,
                maximumBeat,
                visibleNotes,
                includeDrafts: proEditorEnabled);
            DrawNotes(context, geometry, visibleNotes, draggingSelectionPass: false);
            if (dragging)
            {
                // The document/index stays immutable throughout a drag. Query the
                // source range that maps into the viewport so a long edge-scroll
                // move remains visible without scanning the full selection.
                visited += noteIndex.Query(
                    minimumStoredBeat - previewBeatMove.Delta,
                    maximumBeat - previewBeatMove.Delta,
                    previewNotes,
                    includeDrafts: proEditorEnabled);
                DrawNotes(context, geometry, previewNotes, draggingSelectionPass: true);
            }
            // Optional layering: when disabled, mask/tint decals are drawn again
            // AFTER Notes so mask Notes cover other Notes.
            if (!showNotesAboveMask) DrawVividTrackDecals(context, geometry);
            DrawHoldTailResizePreview(context, geometry);
            DrawVividBackgroundHandles(context, geometry);
            DrawVividBackgroundDragPreview(context, geometry);
            DrawSdvxDragPreview(context, geometry);
            DrawSdvxMovePreview(context, geometry);
            DrawSdvxHoverPreview(context, geometry);
            DrawPlacementPreview(context, geometry);
            DrawOobPlacementPreview(context, geometry);
            DrawOobTrackDragPreview(context, geometry);
            DrawQuickDecorationPreview(context, geometry);
            DrawRmSlideDraft(context, geometry);
            DrawRmFlickPending(context, geometry);
            DrawAnnotationCards(context, geometry);
            DrawTiming(context, geometry, minimumBeat, maximumBeat);
            DrawVsmEffectMarkers(context, geometry, minimumBeat, maximumBeat);
            DrawEventTracks(context, geometry);
        using (context.PushOpacity(judgementLineOpacity))
        {
            context.DrawLine(
                judgementPen,
                new Point(geometry.GridLeft, geometry.JudgementY),
                new Point(geometry.GridRight, geometry.JudgementY));
        }
            if (marqueeSelecting)
                context.DrawRectangle(MarqueeFillBrush, MarqueePen, marqueeRect);
            DrawEditorVsmOverlay(context, geometry);
            DrawRecordingRangeOverlay(context, geometry);
            DrawCreatorHoverToolTip(context);
        }
        finally
        {
            Performance.EndRender(startedAt, visited);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs eventArgs)
    {
        base.OnPointerPressed(eventArgs);
        if (session == null) return;
        if (recordingRangeSelecting)
        {
            var pressPosition = eventArgs.GetPosition(this);
            if (eventArgs.GetCurrentPoint(this).Properties.IsLeftButtonPressed && RecordingRegion != null)
            {
                var (confirmRect, cancelRect) = RecordingOverlayButtons();
                if (confirmRect.Contains(pressPosition))
                {
                    ConfirmRecordingRangeSelection();
                    eventArgs.Handled = true;
                    return;
                }
                if (cancelRect.Contains(pressPosition))
                {
                    CancelRecordingRangeSelection();
                    eventArgs.Handled = true;
                    return;
                }
            }
            if (eventArgs.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                recordingRangeDragging = true;
                recordingRegionPressHadSelection = recordingRegionHasSelection;
                recordingRegionPressPoint = eventArgs.GetPosition(this);
                if (!recordingRegionHasSelection)
                {
                    recordingRegionStart = recordingRegionCurrent = recordingRegionPressPoint;
                }
                eventArgs.Pointer.Capture(this);
                InvalidateVisual();
                eventArgs.Handled = true;
            }
            return;
        }
        if (eventArgs.Pointer.Type == PointerType.Touch)
        {
            touchContacts[eventArgs.Pointer.Id] = eventArgs.GetPosition(this);
            if (TryBeginTouchScroll())
            {
                eventArgs.Handled = true;
                return;
            }
        }

        // The state machine tracks exactly one captured gesture and its button.
        // A second button pressed mid-gesture (right-click while dragging, left
        // while marquee-selecting) must not start another gesture on top of it;
        // the original button's release still finishes the first one.
        if (touchBlankGesturePending || workspacePanning ||
            dragging || movingTiming || resizingHoldTail ||
            marqueeSelecting || placingNote || erasingStroke)
        {
            if (interactionPointer?.Captured == this)
            {
                eventArgs.Handled = true;
                return;
            }

            // No capture means the old gesture can never see its release. Drop
            // it uncommitted instead of letting it block every later press.
            ReleaseInteractionCapture();
            ResetPointerInteraction();
        }

        var pointerPoint = eventArgs.GetCurrentPoint(this);
        var leftPressed = pointerPoint.Properties.IsLeftButtonPressed;
        var rightPressed = pointerPoint.Properties.IsRightButtonPressed;
        sdvxHoverPoint = eventArgs.GetPosition(this);
        sdvxHoverValid = true;
        {
            var eventPoint = eventArgs.GetPosition(this);
            if (session.Document.IsVivid4Ksp && session.Document.Vivid != null &&
                TryHitEventRail(GetGeometry(session.Document.KeyCount), eventPoint, out var eventSlot, out var eventBeat))
            {
                HandleEventRailPointer(eventArgs, eventSlot, eventBeat);
                eventArgs.Handled = true;
                return;
            }
            if (selectedEventId != null)
            {
                selectedEventId = null;
                InvalidateVisual();
            }
        }
        if (quickDecorationActive)
        {
            quickDecorationPointer = eventArgs.GetPosition(this);
            quickDecorationHasPointer = true;
            if (leftPressed)
            {
                PlaceQuickDecorationAt(quickDecorationPointer);
            }
            else if (rightPressed)
            {
                CancelQuickDecorationPreview();
            }
            eventArgs.Handled = true;
            return;
        }
        if (sdvxChainDrafting && (leftPressed || rightPressed))
        {
            var draftGeometry = GetGeometry(session.Document.KeyCount);
            var draftPoint = eventArgs.GetPosition(this);
            // A new SDVX polyline uses the current arc brush; editing an existing
            // arc keeps that arc's colour/width/opacity, like RM polyline editing.
            var draftStyle = sdvxChainDraftCurrent != null
                ? VividNoteStyle.FromNote(sdvxChainDraftCurrent)
                : VividPlacementStyle.Normalized();
            if (Tool != TimelineTool.Tap || (draftStyle.Kind is not (20 or 22)))
            {
                FinishSdvxChainDraft(true);
            }
            else if (rightPressed)
            {
                PopSdvxChainDraftSegment();
                eventArgs.Handled = true;
                return;
            }
            else if (eventArgs.ClickCount >= 2)
            {
                FinishSdvxChainDraft(true);
                eventArgs.Handled = true;
                return;
            }
            else
            {
                var targetBeat = PointerToNoteBeat(draftPoint.Y);
                var targetX = SnapSdvxX(draftStyle, SdvxRawX(draftPoint, draftGeometry), session.Document.KeyCount);
                if (targetBeat.CompareTo(sdvxChainDraftLastBeat) < 0)
                {
                    StatusChanged?.Invoke(this, "SDVX 音弧续画：下一折点必须在当前尾部的更晚拍位（或同拍横向）。");
                    eventArgs.Handled = true;
                    return;
                }
                if (Math.Abs(targetBeat.Value - sdvxChainDraftLastBeat.Value) < 1e-4 &&
                    Math.Abs(targetX - sdvxChainDraftLastX) < 0.002)
                {
                    FinishSdvxChainDraft(true);
                    eventArgs.Handled = true;
                    return;
                }
                // Clicking another arc's start connects to that arc and ends the chain.
                var linkTarget = FindSdvxArcStartNear(draftPoint, draftGeometry, sdvxChainDraftCurrent?.Id);
                if (linkTarget != null)
                {
                    targetBeat = linkTarget.Beat;
                    targetX = double.IsFinite(linkTarget.BgStartX) ? linkTarget.BgStartX : 0.5;
                    if (targetBeat.CompareTo(sdvxChainDraftLastBeat) < 0)
                    {
                        StatusChanged?.Invoke(this, "SDVX 音弧续画：目标音弧起点早于当前尾部，不能接入。");
                        eventArgs.Handled = true;
                        return;
                    }
                }
                var segment = CreateSdvxChainSegment(targetBeat, targetX, linkTarget?.Id);
                if (segment != null)
                {
                    sdvxChainDraftCurrent = segment;
                    sdvxChainDraftLastBeat = targetBeat;
                    sdvxChainDraftLastX = targetX;
                    sdvxChainDraftAdded.Add(segment.Id);
                    session.Selection.Clear();
                    session.Selection.Add(segment.Id);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    if (linkTarget != null)
                    {
                        StatusChanged?.Invoke(this, "SDVX 音弧续画：已连接两段音弧（无缝链），续画完成。");
                        FinishSdvxChainDraft(true);
                    }
                    else
                    {
                        StatusChanged?.Invoke(this, "SDVX 音弧续画：点击添加下一连接段（同拍横向 / 更晚拍纵向），双击或 Enter 完成，右键撤回，Esc 取消。");
                    }
                    InvalidateVisual();
                }
                eventArgs.Handled = true;
                return;
            }
        }
        var middlePressed = pointerPoint.Properties.IsMiddleButtonPressed;
        if (!leftPressed && !rightPressed && !middlePressed) return;
        Focus();
        Performance.MarkInput();
        EnsureIndex();
        var point = eventArgs.GetPosition(this);
        var geometry = GetGeometry(session.Document.KeyCount);
        if ((leftPressed || rightPressed) && session.Document.IsVivid4Ksp && session.Document.Vivid != null &&
            ShowVsmEffectMarkers && TryHitVsmEffectMarker(point, geometry, out var vsmMarkerBeat))
        {
            if (rightPressed)
            {
                SelectVsmEffectMarker(vsmMarkerBeat,
                    eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift) || eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control));
            }
            else
            {
                SelectVsmEffectMarker(vsmMarkerBeat, additive: false, announce: false);
                VsmEffectMarkerClicked?.Invoke(this, vsmMarkerBeat);
            }
            eventArgs.Handled = true;
            return;
        }
        if (leftPressed && session.Document.IsVivid4Ksp && session.CanEditNotes && !session.IsReadOnly &&
            Tool == TimelineTool.VividOobTrackDrag)
        {
            var keyCount = Math.Max(1, session.Document.KeyCount);
            var dragColumn = WorkspaceColumnAtX(point.X, geometry, point.Y);
            if (dragColumn != NoWorkspaceColumn &&
                (dragColumn < 0 || dragColumn >= keyCount) &&
                dragColumn >= -VividChartData.MaxOverflowColumnsPerSide &&
                dragColumn < keyCount + VividChartData.MaxOverflowColumnsPerSide)
            {
                oobTrackDragging = true;
                oobTrackDragSide = dragColumn < 0 ? -1 : 1;
                oobTrackDragPosition = dragColumn < 0 ? -dragColumn : dragColumn - keyCount + 1;
                oobTrackDragStartBeat = oobTrackDragCurrentBeat = PointerToNoteBeat(point.Y);
                CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
        }
        if (leftPressed && session.Document.IsVivid4Ksp && session.CanEditNotes && !session.IsReadOnly &&
            session.Document.Vivid is { OutOfBoundsPlacementEnabled: true } oobDoc &&
            Tool is TimelineTool.Tap or TimelineTool.Hold &&
            TryFindOobTrackAtPoint(geometry, oobDoc, point, out var oobPlaceTrack, out var oobPlaceColumnFound))
        {
            var ob = PointerToNoteBeat(point.Y);
            {

                oobPlacing = true;
                oobPlaceColumn = oobPlaceColumnFound;
                oobPlaceSubColumn = oobPlaceTrack?.SubColumn ?? -1;
                oobPlaceWidthQuarters = oobPlaceTrack?.WidthQuarters ?? 0;
                if ((subColumnPlacementEnabled || session.Document.Vivid?.Experimental1To20K == true) && oobPlaceTrack != null)
                {
                    // 16-track input also applies inside an OOB track: it stays
                    // ONE track (one OverflowColumn) but its interior is split
                    // into 1/4 intervals. Never clone the OOB track four times.
                    var laneLeft = geometry.TrackLeft + oobPlaceColumnFound * geometry.LaneWidth;
                    var unscaledX = PerspectiveUnscaleX(point.X, point.Y, geometry);
                    var slot = geometry.LaneWidth / 4.0;
                    var trackStart = Math.Clamp(oobPlaceTrack.SubColumn, 0, 3);
                    var trackEnd = Math.Clamp(trackStart + Math.Clamp(oobPlaceTrack.WidthQuarters, 1, 4), trackStart + 1, 4);
                    var clicked = slot > 0.01 ? (int)Math.Floor((unscaledX - laneLeft) / slot) : trackStart;
                    var localSub = Math.Clamp(clicked, trackStart, trackEnd - 1);
                    oobPlaceSubColumn = localSub;
                    var selectedWidth = subColumnPlacementEnabled && subColumnPlacementWidth > 0
                        ? subColumnPlacementWidth
                        : 1;
                    oobPlaceWidthQuarters = Math.Clamp(selectedWidth, 1, Math.Max(1, trackEnd - localSub));
                }
                oobPlaceStartBeat = oobPlaceCurrentBeat = ob;
                oobPlaceStyle = VividPlacementStyle.Normalized();
                CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
        }
        // Track masks/tints are overlays: placing them must never select or
        // move an existing playable Note/decoration under the pointer.
        if (leftPressed && session.Document.IsVivid4Ksp &&
            session.CanEditNotes && !session.IsReadOnly &&
            Tool is TimelineTool.Tap or TimelineTool.Hold &&
            VividPlacementStyle.Normalized().Kind is 30 or 31 &&
            WorkspaceColumnAtX(point.X, geometry, point.Y) is var decalLane &&
            decalLane != NoWorkspaceColumn)
        {
            var decalBeat = PointerToNoteBeat(point.Y).Value;
            var officialColumn = ProEditorWorkspaceGeometry.IsOfficialColumn(decalLane, session.Document.KeyCount);
            if (officialColumn ||
                (session.Document.Vivid is { } decalVivid &&
                 TryFindOobTrackAt(decalVivid, decalLane, session.Document.KeyCount, decalBeat, out _)))
            {
                if (CanBeginNoteEdit("放置"))
                {
                    BeginPlacement(decalLane, point, Tool);
                    if (placingNote) CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
                }
                eventArgs.Handled = true;
                return;
            }
            StatusChanged?.Invoke(this, "该位置没有超界轨道段，未放置轨道装饰");
            eventArgs.Handled = true;
            return;
        }
        if (leftPressed && session.Document.IsVivid4Ksp &&
            session.CanEditNotes && !session.IsReadOnly)
        {
            var brush = VividPlacementStyle.Normalized();
            if (Tool == TimelineTool.Select && brush.Kind is 20 or 21 or 22 or 23)
            {
                // Select tool: select + drag an existing arc (X / beat move).
                var selectHit = TryHitSdvxNote(point, geometry, hiddenGroups);
                if (selectHit is { } selectArc && selectArc.VividType is 20 or 22 or 23)
                {
                    session.Selection.Clear();
                    session.Selection.Add(selectArc.Id);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    BeginSdvxArcMove(selectArc, point, geometry);
                    InvalidateVisual();
                    CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                    eventArgs.Handled = true;
                    return;
                }
            }
            // SDVX placement only with the 单键 (Tap) placement brush, never any tool.
            if (Tool == TimelineTool.Tap && brush.Kind is 20 or 21 or 22 or 23)
            {
                var laneAtPoint = WorkspaceColumnAtX(point.X, geometry, point.Y);
                var sdvxHit = TryHitSdvxNote(point, geometry, hiddenGroups);
                if (sdvxHit == null && laneAtPoint != NoWorkspaceColumn)
                    sdvxHit = HitTestDisplayedNote(laneAtPoint, point.Y, geometry,
                        excludedGroups: hiddenGroups, includeDrafts: proEditorEnabled, pointerX: point.X);
                if (brush.Kind == 23)
                {
                    PlaceSkyNote(point, geometry, brush);
                    eventArgs.Handled = true;
                    return;
                }
                if (brush.Kind is 20 or 22)
                {
                    if (brush.SdvxSeamless && FindSdvxArcEndNear(point, geometry) is { } endpointAnchor)
                    {
                        session.Selection.Clear();
                        session.Selection.Add(endpointAnchor.Id);
                        SelectionChanged?.Invoke(this, EventArgs.Empty);
                        BeginSdvxDrag(point, geometry, endpointAnchor);
                        InvalidateVisual();
                        CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                        eventArgs.Handled = true;
                        return;
                    }
                    if (sdvxHit is { } existingArc && existingArc.VividType is 20 or 22)
                    {
                        // RM-polyline style: clicking an existing arc with the arc
                        // brush edits it from its tail. Following clicks append
                        // connected bends, clicking another arc's head links into
                        // it, Enter / double-click completes, right-click pops a
                        // bend, Esc cancels the appended segments. Use the Select
                        // tool to move the arc as a whole.
                        BeginSdvxChainDraft(existingArc);
                        eventArgs.Handled = true;
                        return;
                    }
                    if (sdvxHit == null)
                    {
                        if (session.Selection.Count > 0)
                        {
                            session.Selection.Clear();
                            SelectionChanged?.Invoke(this, EventArgs.Empty);
                        }
                        BeginSdvxDrag(point, geometry);
                        InvalidateVisual();
                        CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                        eventArgs.Handled = true;
                        return;
                    }
                }
                else if (sdvxHit == null)
                {
                    if (session.Selection.Count > 0)
                    {
                        session.Selection.Clear();
                        SelectionChanged?.Invoke(this, EventArgs.Empty);
                    }
                    BeginSdvxDrag(point, geometry);
                    InvalidateVisual();
                    CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
                    eventArgs.Handled = true;
                    return;
                }
            }
        }
        if (leftPressed && session.Document.IsVivid4Ksp &&
            VividPlacementStyle.Normalized().Kind == 10 &&
            Tool is TimelineTool.Tap or TimelineTool.Hold &&
            session.CanEditNotes && !session.IsReadOnly)
        {
            BeginVividBackgroundDrag(point, geometry);
            CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point, useEdgeScroll: false);
            eventArgs.Handled = true;
            return;
        }
        if (leftPressed && Tool == TimelineTool.VividBackgroundEdit && session.Document.IsVivid4Ksp)
        {
            if (TryHitVividBackgroundHandle(point, geometry, out var editHandleNote, out var editHandleKind) &&
                editHandleKind == 1)
            {
                if (session.IsReadOnly || !session.CanEditNotes)
                {
                    StatusChanged?.Invoke(this, "当前谱面或权限不允许调整背景装饰长度。");
                }
                else
                {
                    BeginVividBackgroundEndDrag(editHandleNote);
                    CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
                }
                eventArgs.Handled = true;
                return;
            }
            if (TrySelectVividBackgroundNode(point, geometry))
            {
                eventArgs.Handled = true;
                return;
            }
        }
        if (leftPressed && Tool == TimelineTool.VividBackgroundNodeCreate && session.Document.IsVivid4Ksp &&
            session.CanEditNotes && !session.IsReadOnly)
        {
            if (TryCreateVividBackgroundNode(point, geometry))
            {
                eventArgs.Handled = true;
                return;
            }
        }
        if (middlePressed || leftPressed && spacePanModifier && proEditorEnabled)
        {
            workspacePanning = true;
            horizontalPanOnly = !middlePressed;
            verticalPanOnly = false;
            panStartPoint = point;
            panStartBeat = CurrentBeat;
            panStartTrackOffset = proTrackOffset;
            CaptureInteraction(
                eventArgs.Pointer,
                middlePressed ? MouseButton.Middle : MouseButton.Left,
                point,
                useEdgeScroll: false);
            eventArgs.Handled = true;
            return;
        }

        if (session.Document.IsRmFree &&
            TryHandleRmToolPointer(eventArgs, point, geometry, leftPressed, rightPressed))
        {
            eventArgs.Handled = true;
            return;
        }

        // Clicking a small node on the selected green polyline selects that
        // waypoint (Delete removes only this middle node), before the normal
        // whole-note hit test / drag path runs.
        if (leftPressed && Tool == TimelineTool.Select &&
            TrySelectRmWaypoint(point, geometry))
        {
            eventArgs.Handled = true;
            return;
        }

        // A click on an annotation card selects the notes that block names, so
        // the sticky note is a way into the analysis and not only a label
        // beside it. Clicking the same card again opens it for typing, because
        // the comment belongs next to the notes it talks about rather than a
        // tab away from them.
        if (leftPressed &&
            Tool == TimelineTool.Select &&
            TryHitAnnotationCard(point, out var annotationId) &&
            groupVisuals.Annotations.Find(annotationId) is { } annotation)
        {
            var now = Environment.TickCount64;
            var openForTyping =
                annotationClickAnnotation == annotationId &&
                now - annotationClickAt <= AnnotationEditDoubleClickMilliseconds &&
                Math.Abs(annotationClickPoint.X - point.X) <= AnnotationEditDoubleClickSlop &&
                Math.Abs(annotationClickPoint.Y - point.Y) <= AnnotationEditDoubleClickSlop;
            annotationClickAnnotation = annotationId;
            annotationClickAt = now;
            annotationClickPoint = point;

            var count = WindowsAnnotationCommand.SelectNotes(
                session,
                annotation.Notes,
                eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift));
            StatusChanged?.Invoke(this, openForTyping
                ? AvaloniaLocalizationCatalog.Format(
                    "正在编辑批注 {0}（{1} 个 Note）",
                    annotationId,
                    count)
                : AvaloniaLocalizationCatalog.Format(
                    "已选择批注 {0} 的 {1} 个 Note；再点一次就能直接写",
                    annotationId,
                    count));
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            if (openForTyping && TryGetAnnotationCardBounds(annotationId, out var cardBounds))
                AnnotationEditRequested?.Invoke(
                    this,
                    new AnnotationEditRequestedEventArgs(annotationId, cardBounds));
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        var lane = WorkspaceColumnAtX(point.X, geometry, point.Y);
        var timingHit = HitTestTimingLabel(point, geometry);
        var tailHit = timingHit.HasValue || Tool == TimelineTool.Erase || session.Document.IsRmFree
            ? null
            : HitTestHoldTail(point, geometry);
        var bodyHit = session.Document.IsRmFree
            ? HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups)
            : lane == NoWorkspaceColumn && !(session.Document.IsVivid4Ksp && (ShowSdvxNotes || laneDetachEnabled))
                ? null
                : HitTestDisplayedNote(
                    lane,
                    point.Y,
                    geometry,
                    excludedGroups: hiddenGroups,
                    includeDrafts: proEditorEnabled,
                    pointerX: point.X);
        var hit = tailHit ?? bodyHit;
        if (session.Document.IsVivid4Ksp && leftPressed && Tool == TimelineTool.Select &&
            TryHitVividBackgroundHandle(point, geometry, out var bgHandleNote, out var bgHandleKind))
        {
            vividBackgroundFocusId = bgHandleNote.Id;
            if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                selectedTimingIds.Clear();
                if (!session.Selection.Add(bgHandleNote.Id)) session.Selection.Remove(bgHandleNote.Id);
                PrimarySelectedTimingId = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, $"背景装饰多选：已选 {session.Selection.Count} 个");
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control) && !session.Selection.Contains(bgHandleNote.Id))
            {
                selectedTimingIds.Clear();
                session.Selection.Add(bgHandleNote.Id);
                PrimarySelectedTimingId = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, $"背景装饰多选：已选 {session.Selection.Count} 个");
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            if (session.IsReadOnly || !session.CanEditNotes)
            {
                StatusChanged?.Invoke(this, "当前谱面或权限不允许调整背景装饰节点。");
                InvalidateVisual();
            }
            else
            {
                // Drag any node: first/last moves the start/end beat and X,
                // middle nodes move their own beat/X between neighbours.
                BeginVividBackgroundEndDrag(bgHandleNote, bgHandleKind, point);
                CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
            }
            eventArgs.Handled = true;
            return;
        }
        if (rightPressed && Tool == TimelineTool.Select &&
            session.Document.IsVivid4Ksp && hit is { VividBackground: true } bgDelete)
        {
            if (session.IsReadOnly || !session.CanEditNotes)
            {
                StatusChanged?.Invoke(this, "当前谱面或权限不允许删除背景装饰。");
            }
            else
            {
                var deleteId = bgDelete.Id;
                session.Mutate(document => document.Notes.RemoveAll(n => n.Id == deleteId));
                session.Selection.Remove(deleteId);
                if (vividBackgroundFocusId == deleteId) vividBackgroundFocusId = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "已删除背景装饰（右键）");
            }
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (session.Document.IsVivid4Ksp && leftPressed && Tool == TimelineTool.Select &&
            hit is { VividBackground: true })
        {
            // Direct selection/drag: do not force an extra "reveal handles" click.
            // Shift/Ctrl still toggle/extend the background decoration batch below.
            vividBackgroundFocusId = hit.Id;
        }
        if (session.Document.IsVivid4Ksp && hit is { VividBackground: true } &&
            Tool is TimelineTool.Tap or TimelineTool.Hold)
        {
            // Placing notes on top of a background decoration never selects it.
            hit = null;
        }

        if (leftPressed &&
            eventArgs.Pointer.Type == PointerType.Touch &&
            Tool != TimelineTool.Select &&
            !timingHit.HasValue &&
            hit == null &&
            (!ProEditorWorkspaceGeometry.IsOfficialColumn(
                 lane,
                 session.Document.KeyCount) ||
             Tool is not (TimelineTool.Tap or TimelineTool.Hold)))
        {
            touchBlankGesturePending = true;
            touchBlankGestureLane = lane;
            touchBlankGestureTool = Tool;
            touchBlankGestureStartedAt = Environment.TickCount64;
            panStartPoint = point;
            panStartBeat = CurrentBeat;
            panStartTrackOffset = proTrackOffset;
            CaptureInteraction(
                eventArgs.Pointer,
                MouseButton.Left,
                point,
                useEdgeScroll: false);
            eventArgs.Handled = true;
            return;
        }

        if (leftPressed && Tool == TimelineTool.Erase)
        {
            if (!CanBeginEraseEdit())
            {
                eventArgs.Handled = true;
                return;
            }
            BeginEraseStroke(point);
            CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
            EraseAlongPath(point, point);
            eventArgs.Handled = true;
            return;
        }

        if (timingHit.HasValue)
        {
            var timing = timingHit.Value.Timing;
            if (rightPressed)
            {
                if (session.IsReadOnly || !session.CanEditTiming)
                {
                    StatusChanged?.Invoke(this, session.IsReadOnly
                        ? "当前谱面为只读状态，不能删除 Timing / Effect。"
                        : "当前没有编辑 Timing / Effect 的权限。");
                    EditPermissionDenied?.Invoke(this, "Effect");
                    eventArgs.Handled = true;
                    return;
                }
                if (!session.AllowOwnerProtectedEdits && session.IsTimingOwnerProtected(timing))
                {
                    StatusChanged?.Invoke(this, "该 Effect 位于房主锁定选区，成员不能删除。");
                    eventArgs.Handled = true;
                    return;
                }
                var deleteIds = TimelineTimingLayout.ResolveDeleteBatch(selectedTimingIds, timing.Id);
                TimingDeleteRequested?.Invoke(this, new TimingDeleteRequestedEventArgs(deleteIds));
                eventArgs.Handled = true;
                return;
            }

            if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                if (selectedTimingIds.Add(timing.Id)) PrimarySelectedTimingId = timing.Id;
                else
                {
                    selectedTimingIds.Remove(timing.Id);
                    if (PrimarySelectedTimingId == timing.Id)
                        PrimarySelectedTimingId = selectedTimingIds.Cast<Guid?>().FirstOrDefault();
                }
                TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 {0} 个 Timing", selectedTimingIds.Count));
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }

            if (session.IsReadOnly || !session.CanEditTiming)
            {
                TimelineDirectObjectSelection.SelectTiming(
                    session.Selection,
                    selectedTimingIds,
                    timing.Id);
                PrimarySelectedTimingId = timing.Id;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                _ = BeginTimingMove(timing, point);
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }

            if (!session.AllowOwnerProtectedEdits && session.IsTimingOwnerProtected(timing))
            {
                StatusChanged?.Invoke(this, "该 Effect 位于房主锁定选区，成员不能移动。");
                eventArgs.Handled = true;
                return;
            }

            // Match the Windows/WPF direct-object contract: wide and mixed
            // selections are retained only by marquee/Shift. A plain Timing
            // gesture always collapses to the hit row before starting a drag.
            TimelineDirectObjectSelection.SelectTiming(
                session.Selection,
                selectedTimingIds,
                timing.Id);
            PrimarySelectedTimingId = timing.Id;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
            if (BeginTimingMove(timing, point))
                CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        if (rightPressed)
        {
            if (hit == null)
            {
                BeginMarquee(point, eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift));
                CaptureInteraction(eventArgs.Pointer, MouseButton.Right, point);
            }
            else
            {
                DeleteHitNote(hit);
            }
            eventArgs.Handled = true;
            return;
        }

        if (hit == null && Tool == TimelineTool.Select)
        {
            vividBackgroundFocusId = null;
            BeginMarquee(point, eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift));
            CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
            eventArgs.Handled = true;
            return;
        }

        if (hit != null)
        {
            var controlPressed = eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control);
            var shiftPressed = eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift);
            // Standard Ctrl+click adds an unselected Note to the current batch.
            // Previously Ctrl+click on a new Note still collapsed to just that Note.
            if (leftPressed && controlPressed && !shiftPressed && !session.Selection.Contains(hit.Id))
            {
                selectedTimingIds.Clear();
                session.Selection.Add(hit.Id);
                PrimarySelectedTimingId = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, $"已选择 {session.Selection.Count} 个 Note");
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            var tailResizeRequested = leftPressed && tailHit?.Id == hit.Id &&
                !controlPressed && !shiftPressed;
            if (session.IsReadOnly || !session.CanEditNotes)
            {
                var deniedHadTimingSelection = selectedTimingIds.Count > 0;
                if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    if (!session.Selection.Add(hit.Id)) session.Selection.Remove(hit.Id);
                }
                else
                {
                    TimelineDirectObjectSelection.SelectNote(
                        session.Selection,
                        selectedTimingIds,
                        hit.Id);
                    PrimarySelectedTimingId = null;
                }
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                if (deniedHadTimingSelection && selectedTimingIds.Count == 0)
                    TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                _ = CanBeginNoteEdit(tailResizeRequested ? "调整 LN 面尾" : "移动");
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            if (tailResizeRequested)
            {
                if (!session.AllowOwnerProtectedEdits && session.IsOwnerProtected(hit))
                {
                    StatusChanged?.Invoke(this, "该 LN 位于房主锁定选区，成员不能调整面尾");
                    eventArgs.Handled = true;
                    return;
                }
                BeginHoldTailResize(hit);
                CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
                eventArgs.Handled = true;
                return;
            }
            if (!controlPressed && shiftPressed)
            {
                if (!session.Selection.Add(hit.Id)) session.Selection.Remove(hit.Id);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 {0} 个 Note", session.Selection.Count));
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }

            var hadTimingSelection = selectedTimingIds.Count > 0;
            TimelineDirectObjectSelection.SelectNote(
                session.Selection,
                selectedTimingIds,
                hit.Id,
                preserveNoteBatch: controlPressed);
            PrimarySelectedTimingId = null;
            if (!CanBeginNoteEdit("移动"))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                if (hadTimingSelection) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            if (!session.AllowOwnerProtectedEdits && session.IsOwnerProtected(hit))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                if (hadTimingSelection) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "该 Note 位于房主锁定选区，成员不能拖动");
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            if (!session.AllowOwnerProtectedEdits)
            {
                var movableIds = session.Document.Notes
                    .Where(note => session.Selection.Contains(note.Id) &&
                                   !hiddenGroups.Contains(note.Group) &&
                                   !session.IsOwnerProtected(note))
                    .Select(note => note.Id)
                    .ToHashSet();
                session.Selection.IntersectWith(movableIds);
            }
            dragStartPoint = point;
            if (!BeginNoteMove())
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                if (hadTimingSelection) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
            dragging = true;
            CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            if (hadTimingSelection) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
            var columnText = hit.IsDraft
                ? AvaloniaLocalizationCatalog.Format("草稿 {0:+0;-0;0}", hit.DraftColumn)
                : AvaloniaLocalizationCatalog.Format("轨道 {0}", hit.Lane + 1);
            StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 {0} · {1}", WindowsBeatDisplayFormat.Format(hit.Beat), columnText));
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control) || lane == NoWorkspaceColumn)
        {
            eventArgs.Handled = true;
            return;
        }
        if (!CanBeginNoteEdit("放置"))
        {
            eventArgs.Handled = true;
            return;
        }
        BeginPlacement(lane, point, Tool);
        if (placingNote) CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
        eventArgs.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs eventArgs)
    {
        base.OnPointerMoved(eventArgs);
        if (session == null) return;
        if (recordingRangeSelecting)
        {
            if (recordingRangeDragging)
            {
                var localPoint = eventArgs.GetPosition(this);
                if (recordingRegionPressHadSelection)
                {
                    var dx = localPoint.X - recordingRegionPressPoint.X;
                    var dy = localPoint.Y - recordingRegionPressPoint.Y;
                    if (Math.Sqrt(dx * dx + dy * dy) >= 4)
                    {
                        // Dragging after a selection starts a new screenshot rectangle.
                        recordingRegionHasSelection = false;
                        recordingRegionStart = recordingRegionPressPoint;
                        recordingRegionCurrent = localPoint;
                    }
                }
                else
                {
                    recordingRegionCurrent = localPoint;
                }
                InvalidateVisual();
                eventArgs.Handled = true;
            }
            return;
        }
        if (eventDrafting)
        {
            eventDraftCurrentBeat = Math.Max(0, PointerToNoteBeat(eventArgs.GetPosition(this).Y).Value);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        sdvxHoverPoint = eventArgs.GetPosition(this);
        sdvxHoverValid = true;
        if (quickDecorationActive)
        {
            if (!double.IsNaN(quickDecorationLastPointerX))
            {
                var dx = sdvxHoverPoint.X - quickDecorationLastPointerX;
                if (Math.Abs(dx) >= 1.5) quickDecorationDirectionFlip = dx < 0;
            }
            quickDecorationLastPointerX = sdvxHoverPoint.X;
            quickDecorationPointer = sdvxHoverPoint;
            quickDecorationHasPointer = true;
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (oobPlacing)
        {
            oobPlaceCurrentBeat = PointerToNoteBeat(sdvxHoverPoint.Y);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (oobTrackDragging)
        {
            oobTrackDragCurrentBeat = PointerToNoteBeat(sdvxHoverPoint.Y);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (sdvxMoveArcId.HasValue)
        {
            Performance.MarkInput();
            UpdateSdvxArcMove(sdvxHoverPoint, GetGeometry(session.Document.KeyCount));
            eventArgs.Handled = true;
            return;
        }
        if (sdvxDragPlacing)
        {
            Performance.MarkInput();
            UpdateSdvxDrag(eventArgs.GetPosition(this), GetGeometry(session.Document.KeyCount));
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (vividBgEndDragging)
        {
            Performance.MarkInput();
            vividBgNodeCurrentPoint = eventArgs.GetPosition(this);
            vividBgEndCurrentBeat = PointerToNoteBeat(vividBgNodeCurrentPoint.Y);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (vividBgDragPlacing)
        {
            Performance.MarkInput();
            vividBgDragCurrentBeat = PointerToNoteBeat(eventArgs.GetPosition(this).Y);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        if (eventArgs.Pointer.Type == PointerType.Touch &&
            touchContacts.ContainsKey(eventArgs.Pointer.Id))
            touchContacts[eventArgs.Pointer.Id] = eventArgs.GetPosition(this);
        if (touchScrolling)
        {
            Performance.MarkInput();
            SetCurrentBeatFromManualNavigation(
                touchScrollStartBeat +
                (AverageTouchContactY() - touchScrollStartY) / EffectivePixelsPerBeat);
            eventArgs.Handled = true;
            return;
        }

        if (touchBlankGesturePending)
        {
            if (eventArgs.Pointer.Captured != this) return;
            var touchPoint = eventArgs.GetPosition(this);
            var deltaX = touchPoint.X - panStartPoint.X;
            var deltaY = touchPoint.Y - panStartPoint.Y;
            if (Math.Sqrt(deltaX * deltaX + deltaY * deltaY) <
                TouchPanActivationDistance)
            {
                eventArgs.Handled = true;
                return;
            }

            Performance.MarkInput();
            touchBlankGesturePending = false;
            var holdPlacementRequested =
                touchBlankGestureTool is TimelineTool.Tap or TimelineTool.Hold &&
                touchBlankGestureLane != NoWorkspaceColumn &&
                Environment.TickCount64 - touchBlankGestureStartedAt >=
                TouchHoldPlacementDelayMilliseconds;
            if (holdPlacementRequested)
            {
                BeginPlacement(
                    touchBlankGestureLane,
                    panStartPoint,
                    touchBlankGestureTool);
                touchBlankGestureLane = NoWorkspaceColumn;
                touchBlankGestureStartedAt = 0;
                if (placingNote)
                {
                    placementCurrentBeat = PointerToNoteBeat(touchPoint.Y);
                    InvalidateVisual();
                }
                else
                {
                    ReleaseInteractionCapture();
                }
                eventArgs.Handled = true;
                return;
            }

            touchBlankGestureLane = NoWorkspaceColumn;
            touchBlankGestureStartedAt = 0;
            workspacePanning = true;
            horizontalPanOnly = false;
            verticalPanOnly = true;
                SetCurrentBeatFromManualNavigation(
                    panStartBeat + deltaY / EffectivePixelsPerBeat);
            eventArgs.Handled = true;
            return;
        }
        if (workspacePanning)
        {
            if (eventArgs.Pointer.Captured != this) return;
            Performance.MarkInput();
            var panPoint = eventArgs.GetPosition(this);
            var deltaX = panPoint.X - panStartPoint.X;
            if (!horizontalPanOnly)
                SetCurrentBeatFromManualNavigation(
                    panStartBeat + (panPoint.Y - panStartPoint.Y) / EffectivePixelsPerBeat);
            if (proEditorEnabled && !verticalPanOnly)
                SetTrackPanOffset(panStartTrackOffset + deltaX);
            if (horizontalPanOnly && Math.Abs(deltaX) > 2) spacePanUsed = true;
            eventArgs.Handled = true;
            return;
        }
        if (rmSlideDrafting)
        {
            rmSlideHoverPoint = eventArgs.GetPosition(this);
            rmSlideHoverValid = TryResolveRmSlideX(rmSlideHoverPoint, GetGeometry(session.Document.KeyCount), out _);
            eventArgs.Handled = true;
            InvalidateVisual();
            return;
        }
        if (rmFlickPending)
        {
            UpdateRmFlickPendingFromPoint(eventArgs.GetPosition(this), GetGeometry(session.Document.KeyCount));
            eventArgs.Handled = true;
            InvalidateVisual();
            return;
        }
        var hasActiveInteraction = dragging || movingTiming || resizingHoldTail ||
            marqueeSelecting || placingNote || erasingStroke;
        if (!hasActiveInteraction)
        {
            var now = Environment.TickCount64;
            if (now - lastTailHoverHitTestTick >= 32)
            {
                lastTailHoverHitTestTick = now;
                EnsureIndex();
                var hoverPoint = eventArgs.GetPosition(this);
                var hoverGeometry = GetGeometry(session.Document.KeyCount);
                var timingHit = HitTestTimingLabel(hoverPoint, hoverGeometry);
                Cursor = Tool != TimelineTool.Erase && !timingHit.HasValue &&
                    !session.Document.IsRmFree &&
                    HitTestHoldTail(hoverPoint, hoverGeometry) != null
                        ? HoldTailCursor
                        : ArrowCursor;
                UpdateHoverPresentation(hoverPoint, hoverGeometry, timingHit);
            }
            // The heavy hover hit-test stays throttled, but the SDVX ghost line
            // must follow every pointer move (especially while paused where no
            // playback timer repaints the surface) and while a click-to-click
            // polyline draft is active.
            if (sdvxChainDrafting ||
                (session.Document.IsVivid4Ksp && ShowSdvxNotes && Tool == TimelineTool.Tap))
                InvalidateVisual();
            return;
        }
        if (eventArgs.Pointer.Captured != this) return;
        Performance.MarkInput();
        var point = eventArgs.GetPosition(this);
        edgeScrollPoint = point;
        if (erasingStroke)
        {
            EraseAlongPath(eraseLastPoint, point);
            eraseLastPoint = point;
        }
        else if (movingTiming) UpdateTimingMovePreview(point);
        else if (resizingHoldTail) UpdateHoldTailResizePreview(point);
        else if (placingNote)
        {
            placementCurrentBeat = PointerToNoteBeat(point.Y);
        }
        else if (marqueeSelecting) UpdateMarqueeSelection(point);
        else UpdateMovePreview(point);
        InvalidateVisual();
        eventArgs.Handled = true;
    }

    protected override void OnPointerEntered(PointerEventArgs eventArgs)
    {
        base.OnPointerEntered(eventArgs);
        sdvxHoverPoint = eventArgs.GetPosition(this);
        sdvxHoverValid = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs eventArgs)
    {
        base.OnPointerExited(eventArgs);
        sdvxHoverValid = false;
        if (lastTooltipCreatorId != 0)
        {
            lastTooltipCreatorId = 0;
        }
        if (creatorHoverToolTip != null)
        {
            creatorHoverToolTip = null;
            creatorHoverFormattedText = null;
        }
        lastHoverText = null;
        // Clear the SDVX ghost immediately when the pointer leaves; paused
        // playback has no other repaint source, so the old ghost would linger.
        InvalidateVisual();
    }

    private void UpdateHoverPresentation(
        Point point,
        TimelineGeometry geometry,
        TimelineTimingLabel? timingHit)
    {
        if (session == null) return;
        var lane = WorkspaceColumnAtX(point.X, geometry, point.Y);
        var noteHit = session.Document.IsRmFree
            ? HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups)
            : lane == NoWorkspaceColumn && !(session.Document.IsVivid4Ksp && (ShowSdvxNotes || laneDetachEnabled))
                ? null
                : HitTestDisplayedNote(
                    lane,
                    point.Y,
                    geometry,
                    excludedGroups: hiddenGroups,
                    includeDrafts: proEditorEnabled,
                    pointerX: point.X);
        var creatorId = noteHit?.OnlineCreatorUserId ?? 0;
        if (creatorId <= 0) creatorId = timingHit?.Timing.OnlineCreatorUserId ?? 0;
        var creatorName = creatorId > 0 &&
                          onlineCreators.TryGetValue(creatorId, out var creator)
            ? creator.Name
            : null;

        if (creatorId != lastTooltipCreatorId)
        {
            lastTooltipCreatorId = creatorId;
            var toolTipText =
                WindowsOnlineCreatorMarkerPolicy.ToolTipText(creatorName);
            creatorHoverPoint = point;
            creatorHoverToolTip = toolTipText;
            creatorHoverFormattedText = toolTipText == null
                ? null
                : new FormattedText(
                    toolTipText,
                    CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),
                    11.5,
                    CreatorToolTipTextBrush);
            InvalidateVisual();
        }

        var prefix = lane >= 0 && lane < session.Document.KeyCount
            ? $"L{lane + 1}"
            : lane != NoWorkspaceColumn
                ? AvaloniaLocalizationCatalog.Format("草稿 {0:+0;-0}", lane)
                : "轨道外";
        var pointerBeat = PointerToNoteBeat(point.Y);
        var text = $"{prefix}  ·  {pointerBeat}" +
                   WindowsOnlineCreatorMarkerPolicy.StatusSuffix(creatorName);
        if (string.Equals(text, lastHoverText, StringComparison.Ordinal)) return;
        lastHoverText = text;
        HoverChanged?.Invoke(this, text);
    }

    private void DrawCreatorHoverToolTip(DrawingContext context)
    {
        if (creatorHoverToolTip == null || creatorHoverFormattedText == null) return;
        const double horizontalPadding = 9;
        const double verticalPadding = 5;
        var width = creatorHoverFormattedText.WidthIncludingTrailingWhitespace +
                    horizontalPadding * 2;
        var height = creatorHoverFormattedText.Height + verticalPadding * 2;
        var x = Math.Clamp(
            creatorHoverPoint.X + 14,
            4,
            Math.Max(4, Bounds.Width - width - 4));
        var requestedY = creatorHoverPoint.Y + 18;
        if (requestedY + height > Bounds.Height - 4)
            requestedY = creatorHoverPoint.Y - height - 12;
        var y = Math.Clamp(
            requestedY,
            4,
            Math.Max(4, Bounds.Height - height - 4));
        var bounds = new Rect(x, y, width, height);
        context.DrawRectangle(
            CreatorToolTipBackgroundBrush,
            CreatorToolTipPen,
            bounds,
            3,
            3);
        context.DrawText(
            creatorHoverFormattedText,
            new Point(x + horizontalPadding, y + verticalPadding));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs eventArgs)
    {
        base.OnPointerReleased(eventArgs);
        if (recordingRangeSelecting)
        {
            if (recordingRangeDragging)
            {
                var releasePoint = eventArgs.GetPosition(this);
                var dx = releasePoint.X - recordingRegionPressPoint.X;
                var dy = releasePoint.Y - recordingRegionPressPoint.Y;
                var moved = Math.Sqrt(dx * dx + dy * dy);
                recordingRangeDragging = false;
                eventArgs.Pointer.Capture(null);
                if (recordingRegionPressHadSelection && moved < 4)
                {
                    // Simple click after a rectangle exists = pick a redline beat:
                    // first click sets the start beat, second click sets the end beat.
                    var beat = Math.Max(0, BeatAtY(releasePoint.Y, GetGeometry(session!.Document.KeyCount)));
                    if (recordingStartBeatOverride == null)
                    {
                        recordingStartBeatOverride = beat;
                        StatusChanged?.Invoke(this, $"已取起始拍 {VividBeatPoint.FormatDisplay(beat)}（再单击一次取结束拍）");
                    }
                    else if (recordingEndBeatOverride == null)
                    {
                        recordingEndBeatOverride = beat;
                        StatusChanged?.Invoke(this, $"已取结束拍 {VividBeatPoint.FormatDisplay(beat)}；Enter 确认，或再单击重新取起点");
                    }
                    else
                    {
                        recordingStartBeatOverride = beat;
                        recordingEndBeatOverride = null;
                        StatusChanged?.Invoke(this, $"已重新取起始拍 {VividBeatPoint.FormatDisplay(beat)}（再单击一次取结束拍）");
                    }
                    SetCurrentBeatFromManualNavigation(beat);
                }
                else
                {
                    if (recordingRegionPressHadSelection)
                    {
                        recordingRegionStart = recordingRegionPressPoint;
                        recordingRegionCurrent = releasePoint;
                    }
                    else recordingRegionCurrent = releasePoint;
                    recordingRegionHasSelection = true;
                    if (RecordingRegion is { } selected)
                        StatusChanged?.Invoke(this, $"已框选录制区域 {selected.Width:0}×{selected.Height:0}；可在时间轴单击两次取红线作起/止拍，拖框可重选，Enter 确认，Esc 取消");
                }
                InvalidateVisual();
            }
            eventArgs.Handled = true;
            return;
        }
        if (eventDrafting)
        {
            FinishEventDraft();
            eventArgs.Handled = true;
            return;
        }
        if (eventDrafting)
        {
            FinishEventDraft();
            eventArgs.Handled = true;
            return;
        }
        if (eventArgs.Pointer.Type == PointerType.Touch)
        {
            touchContacts.Remove(eventArgs.Pointer.Id);
            if (EndTouchScrollIfLifted())
            {
                eventArgs.Handled = true;
                return;
            }
        }

        if (oobTrackDragging && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            FinishOobTrackDrag(eventArgs.GetPosition(this), GetGeometry(session.Document.KeyCount));
            eventArgs.Handled = true;
            return;
        }
        if (oobPlacing && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            FinishOobPlacement(eventArgs.GetPosition(this), GetGeometry(session.Document.KeyCount));
            eventArgs.Handled = true;
            return;
        }
        if (sdvxMoveArcId.HasValue && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            Performance.MarkInput();
            FinishSdvxArcMove();
            eventArgs.Handled = true;
            return;
        }
        if (sdvxDragPlacing && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            Performance.MarkInput();
            FinishSdvxDrag(eventArgs.GetPosition(this), GetGeometry(session.Document.KeyCount));
            eventArgs.Handled = true;
            return;
        }
        if (vividBgEndDragging && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            Performance.MarkInput();
            FinishVividBackgroundEndDrag(eventArgs.GetPosition(this));
            eventArgs.Handled = true;
            return;
        }
        if (vividBgDragPlacing && session != null)
        {
            if (!IsInteractionButtonRelease(eventArgs)) return;
            Performance.MarkInput();
            FinishVividBackgroundDrag(eventArgs.GetPosition(this));
            eventArgs.Handled = true;
            return;
        }
        if ((!touchBlankGesturePending && !workspacePanning &&
             !dragging && !movingTiming && !resizingHoldTail &&
             !marqueeSelecting && !placingNote && !erasingStroke) ||
            session == null) return;
        if (!IsInteractionButtonRelease(eventArgs)) return;
        Performance.MarkInput();
        if (vividBgDragPlacing)
        {
            FinishVividBackgroundDrag(eventArgs.GetPosition(this));
            eventArgs.Handled = true;
            return;
        }

        if (touchBlankGesturePending)
        {
            var lane = touchBlankGestureLane;
            var gestureTool = touchBlankGestureTool;
            var touchPoint = panStartPoint;
            touchBlankGesturePending = false;
            touchBlankGestureLane = NoWorkspaceColumn;
            touchBlankGestureStartedAt = 0;
            if (lane != NoWorkspaceColumn &&
                gestureTool is TimelineTool.Tap or TimelineTool.Hold)
            {
                BeginPlacement(lane, touchPoint, gestureTool);
                if (placingNote)
                    FinishPlacement(touchPoint);
                else
                    ReleaseInteractionCapture();
            }
            else
            {
                ReleaseInteractionCapture();
            }
            eventArgs.Handled = true;
            return;
        }

        if (workspacePanning)
        {
            workspacePanning = false;
            horizontalPanOnly = false;
            verticalPanOnly = false;
            ReleaseInteractionCapture();
            eventArgs.Handled = true;
            return;
        }

        if (erasingStroke)
        {
            var releasePoint = eventArgs.GetPosition(this);
            EraseAlongPath(eraseLastPoint, releasePoint);
            FinishEraseStroke();
            ReleaseInteractionCapture();
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        if (movingTiming)
        {
            FinishTimingMove(eventArgs.GetPosition(this));
            eventArgs.Handled = true;
            return;
        }

        if (resizingHoldTail)
        {
            UpdateHoldTailResizePreview(eventArgs.GetPosition(this));
            FinishHoldTailResize(releaseCapture: true);
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        if (placingNote)
        {
            FinishPlacement(eventArgs.GetPosition(this));
            eventArgs.Handled = true;
            return;
        }

        if (marqueeSelecting)
        {
            // A fast drag can release without a final move event. Re-sample here so
            // the committed selection is exactly the rectangle last shown to users.
            UpdateMarqueeSelection(eventArgs.GetPosition(this));
            marqueeSelecting = false;
            marqueeRect = default;
            marqueeStartBeat = 0;
            marqueeBaseSelection.Clear();
            marqueeNextSelection.Clear();
            marqueeBaseTimingSelection.Clear();
            marqueeNextTimingSelection.Clear();
            marqueeCandidates.Clear();
            if (!PrimarySelectedTimingId.HasValue || !selectedTimingIds.Contains(PrimarySelectedTimingId.Value))
                PrimarySelectedTimingId = selectedTimingIds.Cast<Guid?>().FirstOrDefault();
            ReleaseInteractionCapture();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this,
                AvaloniaLocalizationCatalog.Format("已选择 {0} 个 Note · {1} 个 Timing", session.Selection.Count, selectedTimingIds.Count));
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }

        UpdateMovePreview(eventArgs.GetPosition(this));
        if (!dragging)
        {
            eventArgs.Handled = true;
            return;
        }
        var laneDelta = previewLaneDelta;
        var beatMove = previewBeatMove;
        var expectedSerial = noteMoveStartChangeSerial;
        var selectedIds = session.Selection.ToArray();
        ClearNoteMoveState();
        ReleaseInteractionCapture();
        if (!CanBeginNoteEdit("移动"))
        {
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
        }
        try
        {
            var moved = WindowsProEditorCommand.MoveSelection(
                session,
                laneDelta,
                beatMove,
                GetWorkspaceColumnRange(),
                selectedIds,
                hiddenGroups,
                expectedSerial);
            if (moved > 0)
            {
                var note = session.Document.Notes.First(candidate => session.Selection.Contains(candidate.Id));
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已移动 {0} 个 Note，精确位置 {1}", moved, WindowsBeatDisplayFormat.Format(note.Beat)));
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        InvalidateVisual();
        eventArgs.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs eventArgs)
    {
        base.OnPointerCaptureLost(eventArgs);
        touchContacts.Remove(eventArgs.Pointer.Id);
        EndTouchScrollIfLifted();
        interactionPointer = null;
        var selectionWasActive = marqueeSelecting;
        // Losing capture is not a release: the window was deactivated, another
        // control took the pointer, or the surface was reset. Committing here
        // would write an erase / LN tail the user never confirmed, so both are
        // abandoned like the other uncommitted previews.
        if (erasingStroke) CancelEraseStroke("连续擦除已取消");
        if (resizingHoldTail) CancelHoldTailResize("LN 面尾调整已取消");
        ResetPointerInteraction();
        if (selectionWasActive && session != null)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this,
                AvaloniaLocalizationCatalog.Format("已选择 {0} 个 Note · {1} 个 Timing", session.Selection.Count, selectedTimingIds.Count));
        }
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs eventArgs)
    {
        base.OnPointerWheelChanged(eventArgs);
        HandleWheel(eventArgs);
    }

    /// <summary>
    /// Applies a wheel gesture that landed on a companion view aligned with this
    /// timeline, such as the waveform or spectrogram side panel. Scrolling over
    /// the waveform is where people naturally reach to move through the song;
    /// the panels used to swallow that gesture and do nothing.
    /// </summary>
    public void HandleCompanionWheel(PointerWheelEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        if (eventArgs.Handled) return;
        HandleWheel(eventArgs);
    }

    private void HandleWheel(PointerWheelEventArgs eventArgs)
    {
        if (session == null) return;
        Performance.MarkInput();
        var modifiers = eventArgs.KeyModifiers;
        // Alt+wheel on selected background decorations = convenient width adjustment.
        if (modifiers == KeyModifiers.Alt && QuickAdjustSelectedBackgroundWidth(eventArgs.Delta.Y))
        {
            eventArgs.Handled = true;
            return;
        }
        // Ctrl+Q+wheel = tint front width, Ctrl+W+wheel = tint back width
        // (selected tint Notes, or the quick-decoration ghost while previewing).
        if (modifiers.HasFlag(KeyModifiers.Control) && !modifiers.HasFlag(KeyModifiers.Shift) &&
            !modifiers.HasFlag(KeyModifiers.Alt) && (ctrlQWidthHeld ^ ctrlWWidthHeld))
        {
            AdjustTintWidth(ctrlQWidthHeld, eventArgs.Delta.Y);
            eventArgs.Handled = true;
            return;
        }
        if (quickDecorationActive && modifiers.HasFlag(KeyModifiers.Control))
        {
            var shift = modifiers.HasFlag(KeyModifiers.Shift);
            var alt = modifiers.HasFlag(KeyModifiers.Alt);
            if (shift && alt)
            {
                AdjustQuickDecorationRotation(eventArgs.Delta.Y);
                eventArgs.Handled = true;
                return;
            }
            // Ctrl+wheel = overall, Ctrl+Shift+wheel = height only,
            // Ctrl+Alt+wheel = width only, Ctrl+Shift+Alt+wheel = rotation.
            AdjustQuickDecorationScale(eventArgs.Delta.Y,
                adjustX: !shift || alt,
                adjustY: !alt || shift);
            eventArgs.Handled = true;
            return;
        }
        // Exact matches run first. A user who moves quick scroll onto Ctrl, or
        // swaps zoom and pan, has to get the whole gesture — not half of it
        // eaten by whichever action used to own that modifier.
        if (MatchesWheelGesture(modifiers, wheelQuickScrollModifiers))
        {
            // The notch is quick scroll's even when it carries no vertical
            // delta; falling through would pan or zoom instead.
            if (WindowsTimelineVisualParityPolicy.ResolveWheelDirection(
                    eventArgs.Delta.Y) is { } quickDirection &&
                quickDirection != 0)
                SetCurrentBeatFromManualNavigation(
                    TimelineGridNavigation.Step(CurrentBeat, 1, quickDirection).Value);
        }
        else if (proEditorEnabled && MatchesWheelGesture(modifiers, wheelPanModifiers))
            PanWheel(eventArgs);
        else if (MatchesWheelGesture(modifiers, wheelZoomModifiers))
            ZoomWheel(eventArgs);
        // Ctrl+Shift+wheel has zoomed since the WPF client, so a gesture that
        // drags extra modifiers along still falls back to the wheel action it
        // contains.
        else if (proEditorEnabled && WheelGestureContains(modifiers, wheelPanModifiers))
            PanWheel(eventArgs);
        else if (WheelGestureContains(modifiers, wheelZoomModifiers))
            ZoomWheel(eventArgs);
        else if (WindowsTimelineVisualParityPolicy.ResolveWheelDirection(
                     eventArgs.Delta.Y) is { } direction &&
                 direction != 0)
            SetCurrentBeatFromManualNavigation(TimelineGridNavigation.Step(
                CurrentBeat,
                ResolveWheelStepDivision(),
                direction).Value);
        eventArgs.Handled = true;
    }

    private bool QuickAdjustSelectedBackgroundWidth(double wheelDelta)
    {
        if (session == null || Math.Abs(wheelDelta) < 1e-9) return false;
        var ids = session.Selection.ToArray();
        var changed = 0;
        var factor = wheelDelta > 0 ? 1.05 : 1 / 1.05;
        session.Mutate(document =>
        {
            foreach (var note in document.Notes)
            {
                if (note.IsDraft || !note.VividBackground || !ids.Contains(note.Id)) continue;
                if (note.BgNodes is { Count: > 0 })
                {
                    foreach (var node in note.BgNodes)
                        node.Width = Math.Clamp(node.Width * factor, 0.02, note.BgFreeBounds ? 4 : 1);
                }
                note.BgStartWidth = Math.Clamp(note.BgStartWidth * factor, 0.02, note.BgFreeBounds ? 4 : 1);
                note.BgEndWidth = Math.Clamp(note.BgEndWidth * factor, 0.02, note.BgFreeBounds ? 4 : 1);
                changed++;
            }
        });
        if (changed == 0) return false;
        InvalidateVisual();
        StatusChanged?.Invoke(this, $"背景装饰宽度已调整（{changed} 个，Alt+滚轮）");
        return true;
    }

    private void AdjustTintWidth(bool front, double wheelDelta)
    {
        if (session == null || Math.Abs(wheelDelta) < 1e-9) return;
        var step = wheelDelta > 0 ? 1 : -1;
        if (quickDecorationActive && quickDecorationKind == 31)
        {
            var fallback = Math.Clamp(trackDecalPlacementWidth, 1, 16);
            var currentFront = quickTintFrontQuarters > 0 ? quickTintFrontQuarters : fallback;
            var currentBack = quickTintBackQuarters > 0 ? quickTintBackQuarters : fallback;
            if (front) quickTintFrontQuarters = Math.Clamp(currentFront + step, 1, 16);
            else quickTintBackQuarters = Math.Clamp(currentBack + step, 1, 16);
            InvalidateVisual();
            StatusChanged?.Invoke(this,
                $"染色鬼影宽度：前 {quickTintFrontQuarters}/4 轨（{(quickTintFrontQuarters / 4.0):0.##} 轨），后 {quickTintBackQuarters}/4 轨（{(quickTintBackQuarters / 4.0):0.##} 轨）");
            return;
        }
        var ids = session.Selection.ToArray();
        if (ids.Length == 0)
        {
            StatusChanged?.Invoke(this, "Ctrl+Q/W+滚轮：请先选中染色 Note，或在染色便捷装饰鬼影预览中使用");
            return;
        }
        var changed = 0;
        var afterFront = 0;
        var afterBack = 0;
        session.Mutate(document =>
        {
            foreach (var note in document.Notes)
            {
                if (note.IsDraft || note.VividType != 31 || !ids.Contains(note.Id)) continue;
                var fallback = note.VividSubWidth > 0 ? Math.Clamp(note.VividSubWidth, 1, 16) : 4;
                var frontQ = note.DecalWidthStartQuarters > 0 ? note.DecalWidthStartQuarters : fallback;
                var backQ = note.DecalWidthEndQuarters > 0 ? note.DecalWidthEndQuarters : fallback;
                if (front) frontQ = Math.Clamp(frontQ + step, 1, 16);
                else backQ = Math.Clamp(backQ + step, 1, 16);
                note.DecalWidthStartQuarters = frontQ;
                note.DecalWidthEndQuarters = backQ;
                note.VividSubWidth = Math.Max(frontQ, backQ);
                afterFront = frontQ;
                afterBack = backQ;
                changed++;
            }
        });
        InvalidateVisual();
        if (changed > 0)
            StatusChanged?.Invoke(this,
                $"已调整 {changed} 个染色 Note：前宽 {afterFront}/4 轨（{afterFront / 4.0:0.##} 轨），后宽 {afterBack}/4 轨（{afterBack / 4.0:0.##} 轨）");
    }

    protected override void OnKeyUp(KeyEventArgs eventArgs)
    {
        base.OnKeyUp(eventArgs);
        if (eventArgs.Key == Key.Q) ctrlQWidthHeld = false;
        if (eventArgs.Key == Key.W) ctrlWWidthHeld = false;
    }

    private void PanWheel(PointerWheelEventArgs eventArgs)
    {
        ManualNavigationRequested?.Invoke(
            this,
            new TimelineManualNavigationEventArgs(changesBeat: false));
        SetTrackPanOffset(proTrackOffset +
            (eventArgs.Delta.Y > 0 ? gridLaneWidth : -gridLaneWidth));
    }

    private void ZoomWheel(PointerWheelEventArgs eventArgs)
    {
        ManualNavigationRequested?.Invoke(
            this,
            new TimelineManualNavigationEventArgs(changesBeat: false));
        SetZoom(PixelsPerBeat * (eventArgs.Delta.Y > 0 ? 1.08 : 1 / 1.08));
    }

    /// <summary>
    /// Matched exactly rather than by HasFlag so a further modifier still
    /// reaches another wheel action instead of being swallowed by this one.
    /// An unset (None) gesture never matches.
    /// </summary>
    private static bool MatchesWheelGesture(
        KeyModifiers modifiers,
        KeyModifiers gesture) =>
        gesture != KeyModifiers.None && modifiers == gesture;

    private static bool WheelGestureContains(
        KeyModifiers modifiers,
        KeyModifiers gesture) =>
        gesture != KeyModifiers.None && modifiers.HasFlag(gesture);

    /// <summary>
    /// Which subdivision one wheel notch moves by. Quick scroll always steps a
    /// whole beat (handled before this). Un-snap cannot be its own step — one
    /// 1440th of a beat is thinner than a pixel — so the setting supplies a
    /// coarser subdivision.
    /// </summary>
    private int ResolveWheelStepDivision()
    {
        var division = Math.Clamp(session?.SnapDivision ?? 4, 1, 1920);
        return TimelineSubdivisionCheckPalette.IsUnsnap(division)
            ? unsnapScrollDivision
            : division;
    }

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        base.OnKeyDown(eventArgs);
        if (session == null) return;
        if (eventDrafting && eventArgs.Key == Key.Escape)
        {
            CancelEventDraft();
            eventArgs.Handled = true;
            return;
        }
        if (eventDrafting && eventArgs.Key == Key.Escape)
        {
            CancelEventDraft();
            eventArgs.Handled = true;
            return;
        }
        if (eventArgs.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (eventArgs.Key == Key.Q) ctrlQWidthHeld = true;
            if (eventArgs.Key == Key.W) ctrlWWidthHeld = true;
        }
        if (recordingRangeSelecting)
        {
            if (eventArgs.Key == Key.Escape)
            {
                CancelRecordingRangeSelection();
                eventArgs.Handled = true;
                return;
            }
            if (eventArgs.Key is Key.Enter or Key.Return)
            {
                ConfirmRecordingRangeSelection();
                eventArgs.Handled = true;
                return;
            }
        }
        if (quickDecorationActive && eventArgs.Key == Key.Escape)
        {
            CancelQuickDecorationPreview();
            eventArgs.Handled = true;
            return;
        }
        if (rmFlickPending)
        {
            var pendingHandled = true;
            var pendingChanged = true;
            var key = eventArgs.Key;
            if (key == Key.Escape)
            {
                CancelRmFlickPending(announce: true);
                eventArgs.Handled = true;
                return;
            }
            if (key is Key.Enter or Key.Return)
            {
                CommitRmFlickPending();
                eventArgs.Handled = true;
                return;
            }
            if (key == Key.Left) TrySetRmFlickPendingDirection(false);
            else if (key == Key.Right) TrySetRmFlickPendingDirection(true);
            else if (key is Key.OemPlus or Key.Add)
                rmFlickPendingUnits = Math.Min(
                    RmFreeRules.MaxFlickUnitsAt(session.Document.KeyCount, rmFlickAnchorLane, rmFlickPendingRight),
                    rmFlickPendingUnits + 1);
            else if (key is Key.OemMinus or Key.Subtract)
                rmFlickPendingUnits = Math.Max(1, rmFlickPendingUnits - 1);
            else pendingChanged = false;
            if (!pendingChanged) pendingHandled = false;
            if (pendingHandled)
            {
                if (pendingChanged) AnnounceRmFlickPending();
                InvalidateVisual();
                eventArgs.Handled = true;
                return;
            }
        }
        if (rmSelectedWaypointIndex >= 0 && eventArgs.Key is Key.Delete or Key.Back)
        {
            DeleteSelectedRmWaypoint();
            eventArgs.Handled = true;
            return;
        }
        if (rmSelectedWaypointIndex >= 0 && eventArgs.Key == Key.Escape)
        {
            ClearRmWaypointSelection(announce: true);
            eventArgs.Handled = true;
            return;
        }
        if (sdvxChainDrafting && eventArgs.Key == Key.Escape)
        {
            FinishSdvxChainDraft(false);
            eventArgs.Handled = true;
            return;
        }
        if (sdvxChainDrafting && eventArgs.Key is Key.Enter or Key.Return)
        {
            FinishSdvxChainDraft(true);
            eventArgs.Handled = true;
            return;
        }
        if (rmSlideDrafting && eventArgs.Key == Key.Escape)
        {
            CancelRmSlideDraft(announce: true);
            eventArgs.Handled = true;
            return;
        }
        if (rmSlideDrafting && eventArgs.Key is Key.Enter or Key.Return)
        {
            FinishRmSlideDraft();
            eventArgs.Handled = true;
            return;
        }
        var direction = eventArgs.Key switch
        {
            Key.Up => 1,
            Key.Down => -1,
            _ => 0
        };
        if (direction == 0) return;
        Performance.MarkInput();
        if (!CanBeginNoteEdit("移动"))
        {
            eventArgs.Handled = true;
            return;
        }
        try
        {
            var movableIds = WindowsGroupManagerCommand.VisibleEditableSelectionIds(
                session,
                hiddenGroups);
            var moved = BasicChartEditingService.NudgeSelection(session, direction, movableIds);
            if (moved > 0)
            {
                var note = session.Document.Notes.First(candidate => movableIds.Contains(candidate.Id));
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("分度移动 {0} 个 Note → {1}", moved, WindowsBeatDisplayFormat.Format(note.Beat)));
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        eventArgs.Handled = true;
    }

    private void EnsureIndex()
    {
        if (session == null || indexedChangeSerial == session.ChangeSerial) return;
        noteIndex.Rebuild(session.Document.Notes);
        timingIndex.Rebuild(session.Document.Timing);
        timingSourceOrders.Clear();
        for (var index = 0; index < session.Document.Timing.Count; index++)
            timingSourceOrders[session.Document.Timing[index].Id] = index;
        chartIssues = ChartValidator.Validate(session.Document);
        validationIssueNoteIds = chartIssues
            .SelectMany(issue => issue.NoteIds)
            .ToHashSet();
        indexedChangeSerial = session.ChangeSerial;
        RebuildVsmEffectMarkers();
        ScheduleChartIssuesChanged();
    }

    private void ScheduleChartIssuesChanged()
    {
        if (chartIssuesChangedPending) return;
        chartIssuesChangedPending = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                chartIssuesChangedPending = false;
                ChartIssuesChanged?.Invoke(this, EventArgs.Empty);
            },
            DispatcherPriority.Background);
    }

    private void Session_Changed(object? sender, EventArgs eventArgs)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Session_Changed(sender, eventArgs));
            return;
        }
        if (!ReferenceEquals(sender, session)) return;

        // Online room sync applies the other player's commits through
        // ApplyRemoteMutation → Changed. A pending (double-click / Enter to
        // confirm) placement — RM polyline draft, flick anchor, SDVX arc chain —
        // belongs to the local gesture and must survive those remote changes;
        // cancelling it here made the draft vanish whenever someone else placed
        // a note. Drafts are committed by id at finish (missing targets are
        // reported there) and are still cancelled on tab switch / tool switch / Esc.
        if (rmSelectedWaypointIndex >= 0 && !IsRmWaypointSelectionAvailable())
            ClearRmWaypointSelection(announce: false);
        indexedChangeSerial = long.MinValue;
        if (dragging && session != null &&
            TimelineNoteMovePreview.IsInterrupted(noteMoveStartChangeSerial, session.ChangeSerial))
            CancelNoteMove("Note 移动已按房间最新状态重新同步");
        if (resizingHoldTail && session != null &&
            TimelineHoldTailResize.IsInterrupted(resizingHoldStartChangeSerial, session.ChangeSerial))
            CancelHoldTailResize("LN 面尾调整已按房间最新状态重新同步");
        if (movingTiming && session != null)
        {
            var remoteInterrupted = TimelineTimingMovePreview.IsInterrupted(
                timingMoveStartChangeSerial,
                session.ChangeSerial);
            // Save markers (MarkSaved/TryMarkSaved) and owner-lock bookkeeping
            // raise Changed without touching the document, and autosave fires
            // them at any time. Only a new serial or a swapped document instance
            // (restore, ReplaceDocument) invalidates the preview; the commit
            // itself re-filters owner-locked Timing by id.
            if (remoteInterrupted || !ReferenceEquals(session.Document, timingMoveStartDocument))
                CancelTimingMove(
                    remoteInterrupted
                        ? "时间记录移动已按房间最新状态重新同步"
                        : "会话状态已变化，时间记录移动预览已取消");
        }
        if (erasingStroke && session != null && session.ChangeSerial != eraseStartChangeSerial)
            CancelEraseStroke("连续擦除已按房间最新状态重新同步");
        if (session != null)
        {
            if (PruneNonInteractiveNoteSelection())
                SelectionChanged?.Invoke(this, EventArgs.Empty);

            var existingTimingIds = session.Document.Timing.Select(timing => timing.Id).ToHashSet();
            if (selectedTimingIds.RemoveWhere(id => !existingTimingIds.Contains(id)) > 0)
            {
                if (!PrimarySelectedTimingId.HasValue || !selectedTimingIds.Contains(PrimarySelectedTimingId.Value))
                    PrimarySelectedTimingId = selectedTimingIds.Cast<Guid?>().FirstOrDefault();
                TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        InvalidateVisual();
    }

    private bool CanBeginNoteEdit(string operation)
    {
        if (session == null) return false;
        var denial = TimelineEditPreflight.GetNoteEditDenial(session, operation);
        if (denial == null) return true;
        StatusChanged?.Invoke(this, denial);
        EditPermissionDenied?.Invoke(this, "Note");
        return false;
    }

    private bool CanBeginEraseEdit()
    {
        if (session == null) return false;
        if (session.IsReadOnly)
        {
            StatusChanged?.Invoke(this, "当前谱面为只读状态，不能擦除 Note / Effect。");
            EditPermissionDenied?.Invoke(this, "Note / Effect");
            return false;
        }
        if (session.CanEditNotes || session.CanEditTiming) return true;
        StatusChanged?.Invoke(this, "当前没有编辑 Note / Effect 的权限。");
        EditPermissionDenied?.Invoke(this, "Note / Effect");
        return false;
    }

    private bool BeginTimingMove(TimingEvent anchor, Point point)
    {
        if (session == null) return false;
        if (session.IsReadOnly)
        {
            StatusChanged?.Invoke(this, "当前谱面为只读状态，不能移动 Timing / Effect。");
            EditPermissionDenied?.Invoke(this, "Effect");
            return false;
        }
        if (!session.CanEditTiming)
        {
            StatusChanged?.Invoke(this, "当前没有编辑 Timing / Effect 的权限。");
            EditPermissionDenied?.Invoke(this, "Effect");
            return false;
        }
        if (!session.AllowOwnerProtectedEdits && session.IsTimingOwnerProtected(anchor))
        {
            StatusChanged?.Invoke(this, "该 Effect 位于房主锁定选区，成员不能移动。");
            return false;
        }

        ClearTimingMoveState();
        var selected = session.Document.Timing
            .Where(timing => selectedTimingIds.Contains(timing.Id))
            .ToArray();
        timingMoveRequestedIds.UnionWith(selected.Select(timing => timing.Id));
        foreach (var timing in selected.Where(timing =>
                     session.AllowOwnerProtectedEdits || !session.IsTimingOwnerProtected(timing)))
        {
            timingMoveOrigins[timing.Id] = timing.Beat;
            timingMovePreviewEvents.Add(timing.Clone());
        }
        if (!timingMoveOrigins.TryGetValue(anchor.Id, out var anchorOrigin))
        {
            ClearTimingMoveState();
            StatusChanged?.Invoke(this, "选中的时间记录均位于房主锁定选区，成员不能移动。");
            return false;
        }

        timingMoveAnchorId = anchor.Id;
        timingMoveAnchorOrigin = anchorOrigin;
        timingMoveMinimumOrigin = timingMoveOrigins.Values.Aggregate(
            (left, right) => left.CompareTo(right) <= 0 ? left : right);
        timingMovePreviewAnchor = anchorOrigin;
        timingMovePointerStartBeat = BeatAtY(point.Y, GetGeometry(session.Document.KeyCount));
        timingMovePreviewDelta = 0;
        timingMoveStartChangeSerial = session.ChangeSerial;
        timingMoveStartDocument = session.Document;
        timingMovePreviewIndex.Rebuild(timingMovePreviewEvents);
        movingTiming = true;
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 Timing {0} · 拖动 {1} 个时间记录", WindowsBeatDisplayFormat.Format(anchor.Beat), timingMoveOrigins.Count));
        return true;
    }

    private void UpdateTimingMovePreview(Point point)
    {
        if (session == null || !movingTiming) return;
        if (TimelineTimingMovePreview.IsInterrupted(timingMoveStartChangeSerial, session.ChangeSerial))
        {
            CancelTimingMove("时间记录移动已按房间最新状态重新同步");
            return;
        }

        var pointerBeat = BeatAtY(point.Y, GetGeometry(session.Document.KeyCount));
        var requestedAnchor = TimelineTimingMovePreview.RequestedAnchorBeat(
            timingMoveAnchorOrigin,
            timingMovePointerStartBeat,
            pointerBeat);
        var preview = TimelineTimingMovePreview.Resolve(
            timingMoveAnchorOrigin,
            timingMoveMinimumOrigin,
            requestedAnchor,
            session.SnapDivision);
        if (!session.AllowOwnerProtectedEdits && timingMoveOrigins.Values.Any(origin =>
                session.IsBeatOwnerProtected(TimelineTimingMovePreview.Apply(
                    origin,
                    preview.BeatDelta,
                    session.SnapDivision))))
        {
            StatusChanged?.Invoke(this, "目标位置位于房主锁定选区，成员不能移动时间记录。");
            return;
        }
        if (preview.AnchorBeat == timingMovePreviewAnchor &&
            Math.Abs(preview.BeatDelta - timingMovePreviewDelta) < .0000001) return;

        timingMovePreviewAnchor = preview.AnchorBeat;
        timingMovePreviewDelta = preview.BeatDelta;
        foreach (var timing in timingMovePreviewEvents)
            timing.Beat = TimelineTimingMovePreview.Apply(
                timingMoveOrigins[timing.Id],
                timingMovePreviewDelta,
                session.SnapDivision);
        timingMovePreviewIndex.Rebuild(timingMovePreviewEvents);
        StatusChanged?.Invoke(this,
            AvaloniaLocalizationCatalog.Format("移动 {0} 个时间记录 · {1}", timingMoveOrigins.Count, timingMovePreviewAnchor));
    }

    private void FinishTimingMove(Point point)
    {
        if (session == null || !movingTiming) return;
        if (TimelineTimingMovePreview.IsInterrupted(timingMoveStartChangeSerial, session.ChangeSerial))
        {
            CancelTimingMove("时间记录移动已按房间最新状态重新同步");
            return;
        }

        var activeSession = session;
        var pointerBeat = BeatAtY(point.Y, GetGeometry(activeSession.Document.KeyCount));
        var pointerDelta = pointerBeat - timingMovePointerStartBeat;
        UpdateTimingMovePreview(point);
        if (!movingTiming) return;
        var requestedAnchor = timingMovePreviewAnchor;
        var requestedIds = timingMoveRequestedIds.ToArray();
        var anchorId = timingMoveAnchorId;
        ClearTimingMoveState();
        ReleaseInteractionCapture();

        // A click selects Timing without rewriting a legitimately authored
        // off-grid expression. Any actual vertical displacement is committed by
        // exactly one shared command below, even when it snaps back to a no-op.
        if (Math.Abs(pointerDelta) < .0000001)
        {
            StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 {0} 个 Timing", selectedTimingIds.Count));
            InvalidateVisual();
            return;
        }

        try
        {
            var result = TimingBatchMoveService.MoveTo(
                activeSession,
                requestedIds,
                anchorId,
                requestedAnchor);
            var selectionChanged = !selectedTimingIds.SetEquals(result.MovableTimingIds);
            selectedTimingIds.Clear();
            selectedTimingIds.UnionWith(result.MovableTimingIds);
            PrimarySelectedTimingId = selectedTimingIds.Contains(anchorId)
                ? anchorId
                : selectedTimingIds.Cast<Guid?>().FirstOrDefault();
            if (selectionChanged) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);

            if (result.MovedCount > 0)
            {
                var filtered = result.FilteredTimingIds.Count > 0
                    ? AvaloniaLocalizationCatalog.Format(" · 已跳过 {0} 个锁定条目", result.FilteredTimingIds.Count)
                    : string.Empty;
                StatusChanged?.Invoke(this,
                    AvaloniaLocalizationCatalog.Format("已移动 {0} 个时间记录 → {1}{2}", result.MovedCount, WindowsBeatDisplayFormat.Format(result.AnchorBeat), filtered));
            }
            else
            {
                StatusChanged?.Invoke(this, "Timing 位置未变化");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        InvalidateVisual();
    }

    private void CancelTimingMove(string? status = null)
    {
        if (!movingTiming) return;
        ClearTimingMoveState();
        ReleaseInteractionCapture();
        if (!string.IsNullOrWhiteSpace(status)) StatusChanged?.Invoke(this, status);
        InvalidateVisual();
    }

    private void ClearTimingMoveState()
    {
        movingTiming = false;
        timingMoveAnchorId = Guid.Empty;
        timingMoveAnchorOrigin = BeatPosition.Zero;
        timingMoveMinimumOrigin = BeatPosition.Zero;
        timingMovePreviewAnchor = BeatPosition.Zero;
        timingMovePointerStartBeat = 0;
        timingMovePreviewDelta = 0;
        timingMoveStartChangeSerial = 0;
        timingMoveStartDocument = null;
        timingMoveRequestedIds.Clear();
        timingMoveOrigins.Clear();
        timingMovePreviewEvents.Clear();
        visibleTimingMovePreviews.Clear();
        timingDrawEvents.Clear();
    }

    // ---------------- RM Free native tools ----------------

    private bool TryHandleRmToolPointer(
        PointerPressedEventArgs eventArgs,
        Point point,
        TimelineGeometry geometry,
        bool leftPressed,
        bool rightPressed)
    {
        if (session == null) return false;
        if (rmFlickPending)
        {
            if (rightPressed)
            {
                CancelRmFlickPending(announce: true);
                return true;
            }
            if (leftPressed && Tool is TimelineTool.RmFlickLeft or TimelineTool.RmFlickRight)
            {
                UpdateRmFlickPendingFromPoint(point, geometry);
                CommitRmFlickPending();
                return true;
            }
        }
        if (rmSlideDrafting && rightPressed)
        {
            PopRmSlideDraftPoint();
            return true;
        }
        if (Tool == TimelineTool.RmSlide)
        {
            if (rightPressed)
            {
                if (rmSlideDrafting) PopRmSlideDraftPoint();
                else TryPopRmSlidePointAt(point, geometry);
                return true;
            }
            if (!leftPressed) return false;
            HandleRmSlideToolClick(eventArgs, point, geometry);
            return true;
        }
        if ((Tool is TimelineTool.RmFlickLeft or TimelineTool.RmFlickRight) && leftPressed)
        {
            var lane = WorkspaceColumnAtX(point.X, geometry, point.Y);
            if (!ProEditorWorkspaceGeometry.IsOfficialColumn(lane, session.Document.KeyCount)) return true;
            if (!CanBeginNoteEdit("放置 Flick")) return true;
            // First click anchors the note position. Direction and lane
            // distance are chosen by moving the pointer (or ←/→, +/−) and the
            // second click commits, so a Flick is no longer stuck at 1 unit.
            BeginRmFlickPending(lane, PointerToNoteBeat(point.Y), Tool == TimelineTool.RmFlickRight);
            return true;
        }
        return false;
    }

    private void BeginRmFlickPending(int lane, BeatPosition beat, bool right)
    {
        if (session == null) return;
        var keyCount = session.Document.KeyCount;
        var maxUnits = RmFreeRules.MaxFlickUnitsAt(keyCount, lane, right);
        if (maxUnits < 1)
        {
            StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
                "无法在该位置向{0}放置 Flick：方向会超出轨道边界（请换到更靠内的一侧或改用另一方向）",
                right ? "右" : "左"));
            return;
        }
        rmFlickPending = true;
        rmFlickAnchorLane = lane;
        rmFlickAnchorBeat = beat;
        rmFlickPendingRight = right;
        rmFlickPendingUnits = Math.Clamp(rmFlickLastUnits, 1, maxUnits);
        AnnounceRmFlickPending();
        InvalidateVisual();
    }

    private void AnnounceRmFlickPending()
    {
        if (!rmFlickPending || session == null) return;
        var maxUnits = Math.Max(1, RmFreeRules.MaxFlickUnitsAt(
            session.Document.KeyCount, rmFlickAnchorLane, rmFlickPendingRight));
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "RM Flick 待放置：轨道 {0} · {1} · {2}滑 {3} 格（1–{4}，不超轨道边界）；移动鼠标或 ← → 选方向，+ / − 调距离，左键或 Enter 放置，右键 / Esc 取消",
            rmFlickAnchorLane + 1,
            WindowsBeatDisplayFormat.Format(rmFlickAnchorBeat),
            rmFlickPendingRight ? "右" : "左",
            rmFlickPendingUnits,
            maxUnits));
    }

    private bool TrySetRmFlickPendingDirection(bool right)
    {
        if (!rmFlickPending || session == null) return false;
        var maxUnits = RmFreeRules.MaxFlickUnitsAt(session.Document.KeyCount, rmFlickAnchorLane, right);
        if (maxUnits < 1)
        {
            StatusChanged?.Invoke(this, "该方向会超出轨道边界，已保持原方向");
            return false;
        }
        rmFlickPendingRight = right;
        rmFlickPendingUnits = Math.Clamp(rmFlickPendingUnits, 1, maxUnits);
        return true;
    }

    private void UpdateRmFlickPendingFromPoint(Point point, TimelineGeometry geometry)
    {
        if (!rmFlickPending || session == null) return;
        var keyCount = session.Document.KeyCount;
        var lane = WorkspaceColumnAtX(point.X, geometry, point.Y);
        if (!ProEditorWorkspaceGeometry.IsOfficialColumn(lane, keyCount)) return;
        var delta = lane - rmFlickAnchorLane;
        if (delta == 0) return;
        var right = delta > 0;
        var units = Math.Clamp(Math.Abs(delta), 1,
            Math.Max(1, RmFreeRules.MaxFlickUnitsAt(keyCount, rmFlickAnchorLane, right)));
        if (units == rmFlickPendingUnits && right == rmFlickPendingRight) return;
        rmFlickPendingUnits = units;
        rmFlickPendingRight = right;
        AnnounceRmFlickPending();
    }

    private void CommitRmFlickPending()
    {
        if (!rmFlickPending || session == null) return;
        if (!CanBeginNoteEdit("放置 Flick"))
        {
            CancelRmFlickPending(announce: false);
            return;
        }
        var lane = rmFlickAnchorLane;
        var beat = rmFlickAnchorBeat;
        var right = rmFlickPendingRight;
        var maxUnits = RmFreeRules.MaxFlickUnitsAt(session.Document.KeyCount, lane, right);
        if (maxUnits < 1)
        {
            CancelRmFlickPending(announce: false);
            StatusChanged?.Invoke(this, "Flick 方向超出轨道边界，已取消放置");
            return;
        }
        var units = Math.Clamp(rmFlickPendingUnits, 1, maxUnits);
        rmFlickPending = false;
        try
        {
            var placedId = WindowsProEditorCommand.PlaceRmFlick(
                session,
                lane,
                beat,
                right,
                GetWorkspaceColumnRange(),
                BasicBeatPlacementPolicy.PreserveAuthoredBeat,
                units,
                PlacementGroup);
            if (placedId.HasValue)
            {
                rmFlickLastUnits = units;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
                    "已放置 RM {0} Flick {1} · 轨道 {2} · 距离 {3} 格",
                    right ? "右" : "左",
                    WindowsBeatDisplayFormat.Format(beat),
                    lane + 1,
                    units));
            }
            else
            {
                StatusChanged?.Invoke(this, "该位置已有 Note，未创建重复对象");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        InvalidateVisual();
    }

    private void CancelRmFlickPending(bool announce)
    {
        if (!rmFlickPending) return;
        rmFlickPending = false;
        if (announce) StatusChanged?.Invoke(this, "已取消 RM Flick 放置");
        InvalidateVisual();
    }

    private bool TrySelectRmWaypoint(Point point, TimelineGeometry geometry)
    {
        if (session == null) return false;
        if (rmSelectedWaypointIndex >= 0 && !IsRmWaypointSelectionAvailable())
            ClearRmWaypointSelection(announce: false);
        if (!session.Document.IsRmFree || session.Selection.Count != 1)
        {
            if (rmSelectedWaypointIndex >= 0) ClearRmWaypointSelection(announce: false);
            return false;
        }
        var selectedId = session.Selection.First();
        var note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == selectedId);
        if (note?.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 } points)
        {
            if (rmSelectedWaypointIndex >= 0) ClearRmWaypointSelection(announce: false);
            return false;
        }
        var best = -1;
        var bestDistance = 10.5;
        var keyCount = session.Document.KeyCount;
        var headX = note.EffectiveRmX(keyCount);
        for (var index = 0; index < points.Count; index++)
        {
            // Vertical-only stops have no handle and are not selectable nodes.
            var previousX = index == 0 ? headX : points[index - 1].X;
            if (points[index].X == previousX) continue;
            var x = RmXToPixel(points[index].X, geometry);
            var y = RmSlideYAtBeat(RmBeatBridge.ToBeatPosition(points[index].Beat), geometry);
            var distance = Math.Sqrt((point.X - x) * (point.X - x) + (point.Y - y) * (point.Y - y));
            if (distance >= bestDistance) continue;
            best = index;
            bestDistance = distance;
        }
        if (best < 0)
        {
            if (rmSelectedWaypointIndex >= 0) ClearRmWaypointSelection(announce: false);
            return false;
        }
        rmSelectedWaypointNoteId = note.Id;
        rmSelectedWaypointIndex = best;
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "已选中折点 {0}/{1}：按 Delete / Backspace 删除这个中间节点（整条滑条保留）；Esc 取消",
            best + 1,
            points.Count));
        InvalidateVisual();
        return true;
    }

    private bool IsRmWaypointSelectionAvailable()
    {
        if (session == null || rmSelectedWaypointNoteId is not { } id || rmSelectedWaypointIndex < 0)
            return false;
        if (!session.Selection.Contains(id)) return false;
        var note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == id);
        return note?.RmKind == RmNoteKind.Slide &&
               note.RmSlidePoints is { } points &&
               rmSelectedWaypointIndex < points.Count;
    }

    private void ClearRmWaypointSelection(bool announce)
    {
        if (rmSelectedWaypointIndex < 0 && rmSelectedWaypointNoteId == null) return;
        rmSelectedWaypointIndex = -1;
        rmSelectedWaypointNoteId = null;
        if (announce) StatusChanged?.Invoke(this, "已取消折点选择");
        InvalidateVisual();
    }

    /// <summary>
    /// Host shortcut-router entry: Delete/Backspace on a selected waypoint must
    /// remove that middle node instead of the whole note. Returns true when the
    /// key was consumed.
    /// </summary>
    public bool TryDeleteSelectedRmWaypoint()
    {
        if (rmSelectedWaypointIndex < 0) return false;
        if (!IsRmWaypointSelectionAvailable())
        {
            ClearRmWaypointSelection(announce: false);
            return false;
        }
        DeleteSelectedRmWaypoint();
        return true;
    }

    private void DeleteSelectedRmWaypoint()
    {
        if (session == null || rmSelectedWaypointNoteId is not { } id || rmSelectedWaypointIndex < 0)
            return;
        var note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == id);
        if (note?.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 } points ||
            rmSelectedWaypointIndex >= points.Count)
        {
            ClearRmWaypointSelection(announce: false);
            return;
        }
        if (points.Count <= 1)
        {
            StatusChanged?.Invoke(this, "滑条至少保留 1 个折点；要变成单键可在“RM 类型”里切换为“单键”。");
            return;
        }
        if (!CanBeginNoteEdit("删除折点")) return;
        var index = rmSelectedWaypointIndex;
        var before = session.ChangeSerial;
        try
        {
            session.Mutate(document =>
            {
                var target = document.Notes.FirstOrDefault(candidate => candidate.Id == id);
                if (target is null || target.RmSlidePoints is not { } list || index >= list.Count) return;
                var keyCount = document.KeyCount;
                list.RemoveAt(index);
                // Merge the neighbouring vertical/horizontal bodies instead of
                // leaving a redundant node where the deleted waypoint was.
                RmFreeEditingService.SimplifySlidePoints(
                    list,
                    RmBeatBridge.ToRmBeat(target.Beat),
                    target.EffectiveRmX(keyCount));
            });
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
            return;
        }
        if (session.ChangeSerial == before) return;
        var remaining = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == id)
            ?.RmSlidePoints?.Count ?? 0;
        if (remaining == 0)
        {
            ClearRmWaypointSelection(announce: false);
        }
        else
        {
            rmSelectedWaypointIndex = Math.Min(index, remaining - 1);
            rmSelectedWaypointNoteId = id;
        }
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "已删除折点 {0}，剩余 {1} 个折点；路径自动按横平竖直重新连接 · Ctrl+Z 可撤销",
            index + 1,
            remaining));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>折线超界: RM polylines may leave the 0..255 track on this chart.</summary>
    private bool RmSlideOutOfBounds =>
        session?.Document is { IsRmFree: true } document && document.Metadata.RmSlideOutOfBoundsEnabled;

    /// <summary>
    /// RM polyline X for a pointer position. Inside the track this snaps to the
    /// lane centres like before. With 折线超界 enabled, pointer positions one
    /// track's worth of lanes outside the track resolve to extended lane centres
    /// whose RM X lies in [SlideOobMinX, SlideOobMaxX] (MalodyV reads/autoplays
    /// these values).
    /// </summary>
    private bool TryResolveRmSlideX(Point point, TimelineGeometry geometry, out int rmX)
    {
        rmX = 0;
        if (session == null) return false;
        var keyCount = Math.Clamp(session.Document.KeyCount, 1, 20);
        var x = PerspectiveUnscaleX(point.X, point.Y, geometry);
        if (x < 0 || x > Bounds.Width) return false;
        var column = (int)Math.Floor((x - geometry.TrackLeft) / Math.Max(1, geometry.LaneWidth));
        return RmFreeRules.TrySlideXForColumn(keyCount, column, RmSlideOutOfBounds, out rmX);
    }

    private RmSlideDraftSnapshot CaptureRmSlideDraftSnapshot() =>
        new([.. rmSlideDraftPoints], rmSlideDraftLastBeat, rmSlideDraftLastX);

    private void PushRmSlideDraftUndoSnapshot(RmSlideDraftSnapshot snapshot)
    {
        rmSlideDraftUndoHistory.Add(snapshot);
        if (rmSlideDraftUndoHistory.Count > 200) rmSlideDraftUndoHistory.RemoveAt(0);
        rmSlideDraftRedoHistory.Clear();
    }

    private void RestoreRmSlideDraftSnapshot(RmSlideDraftSnapshot snapshot)
    {
        rmSlideDraftPoints.Clear();
        rmSlideDraftPoints.AddRange(snapshot.Points);
        rmSlideDraftLastBeat = snapshot.LastBeat;
        rmSlideDraftLastX = snapshot.LastX;
    }

    /// <summary>
    /// Ctrl+Z while a RM polyline draft (new or continuing an existing one) is
    /// open: undo one draft step — the last appended waypoint or horizontal tail
    /// move (right-click pops count as steps too). With no draft steps left the
    /// draft is cancelled. Returns true when the draft consumed the command.
    /// </summary>
    public bool TryUndoRmSlideDraftStep()
    {
        if (!rmSlideDrafting) return false;
        if (rmSlideDraftUndoHistory.Count == 0)
        {
            CancelRmSlideDraft(announce: false);
            StatusChanged?.Invoke(this, "已取消 RM 折线草稿（草稿已无更早步骤）");
            return true;
        }
        var current = CaptureRmSlideDraftSnapshot();
        var snapshot = rmSlideDraftUndoHistory[^1];
        rmSlideDraftUndoHistory.RemoveAt(rmSlideDraftUndoHistory.Count - 1);
        rmSlideDraftRedoHistory.Add(current);
        RestoreRmSlideDraftSnapshot(snapshot);
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "已撤回折线草稿一步：现在 {0} 个折点（Ctrl+Y 可重做）", rmSlideDraftPoints.Count));
        InvalidateVisual();
        return true;
    }

    /// <summary>Ctrl+Y / Ctrl+Shift+Z while a RM polyline draft is open: reapply a draft step.</summary>
    public bool TryRedoRmSlideDraftStep()
    {
        if (!rmSlideDrafting || rmSlideDraftRedoHistory.Count == 0) return false;
        var current = CaptureRmSlideDraftSnapshot();
        var snapshot = rmSlideDraftRedoHistory[^1];
        rmSlideDraftRedoHistory.RemoveAt(rmSlideDraftRedoHistory.Count - 1);
        rmSlideDraftUndoHistory.Add(current);
        RestoreRmSlideDraftSnapshot(snapshot);
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "已重做折线草稿一步：现在 {0} 个折点", rmSlideDraftPoints.Count));
        InvalidateVisual();
        return true;
    }

    private void HandleRmSlideToolClick(PointerPressedEventArgs eventArgs, Point point, TimelineGeometry geometry)
    {
        if (session == null) return;
        if (!rmSlideDrafting)
        {
            if (eventArgs.ClickCount >= 2) return;
            if (!CanBeginNoteEdit("绘制 RM 折线")) return;
            var keyCount = session.Document.KeyCount;
            // Clicking an already placed slide with the polyline tool extends
            // that slide from its tail instead of starting a second note.
            var existing = HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups);
            if (existing is { RmKind: RmNoteKind.Slide } slide)
            {
                var headX = slide.EffectiveRmX(keyCount);
                var rawPoints = slide.RmSlidePoints?
                    .Select(p => new RmSlidePoint { Beat = p.Beat, X = p.X })
                    .ToList() ?? [];
                var originalPointCount = rawPoints.Count;
                // Clean redundant stops when the edit gesture opens; Enter
                // commits the merged shape, Esc leaves the note untouched.
                RmFreeEditingService.SimplifySlidePoints(rawPoints, RmBeatBridge.ToRmBeat(slide.Beat), headX);
                var existingPoints = rawPoints
                    .Select(p => (Beat: RmBeatBridge.ToBeatPosition(p.Beat), p.X))
                    .ToList();
                rmSlideDrafting = true;
                rmSlideDraftEditingId = slide.Id;
                rmSlideDraftColor = slide.RmSlideColor;
                rmSlideDraftOriginalPointCount = originalPointCount;
                rmSlideDraftHeadLane = Math.Clamp(RmFreeRules.NearestLane(keyCount, headX), 0, keyCount - 1);
                rmSlideDraftHeadBeat = slide.Beat;
                rmSlideDraftHeadX = headX;
                rmSlideDraftPoints.Clear();
                rmSlideDraftPoints.AddRange(existingPoints);
                rmSlideDraftOriginalPoints.Clear();
                rmSlideDraftOriginalPoints.AddRange(existingPoints);
                rmSlideDraftUndoHistory.Clear();
                rmSlideDraftRedoHistory.Clear();
                if (rmSlideDraftPoints.Count > 0)
                {
                    rmSlideDraftLastBeat = rmSlideDraftPoints[^1].Beat;
                    rmSlideDraftLastX = rmSlideDraftPoints[^1].X;
                }
                else
                {
                    rmSlideDraftLastBeat = slide.Beat;
                    rmSlideDraftLastX = headX;
                }
                rmSlideHoverPoint = point;
                rmSlideHoverValid = true;
                StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
                    "RM 折线续画：正在修改已放置的折线（{0} 个折点）。点击从尾部继续追加；Enter / 双击完成，右键依次撤回上一折点，Esc 取消，不会另建新折线。",
                    rmSlideDraftPoints.Count));
                InvalidateVisual();
                return;
            }
            if (!TryResolveRmSlideX(point, geometry, out var rmHeadX))
            {
                if (RmSlideOutOfBounds)
                    StatusChanged?.Invoke(this, "折线超界：请在轨道左右各一轨宽度的范围内点击滑条头。");
                return;
            }
            var headLane = Math.Clamp(RmFreeRules.LaneAtX(keyCount, rmHeadX), 0, keyCount - 1);
            var headBeat = PointerToNoteBeat(point.Y);
            rmSlideDrafting = true;
            rmSlideDraftEditingId = null;
            rmSlideDraftColor = RmSlidePlacementColor;
            rmSlideDraftOriginalPointCount = 0;
            rmSlideDraftHeadLane = headLane;
            rmSlideDraftHeadBeat = headBeat;
            rmSlideDraftHeadX = rmHeadX;
            rmSlideDraftLastBeat = headBeat;
            rmSlideDraftLastX = rmSlideDraftHeadX;
            rmSlideDraftPoints.Clear();
            rmSlideDraftOriginalPoints.Clear();
            rmSlideDraftUndoHistory.Clear();
            rmSlideDraftRedoHistory.Clear();
            rmSlideHoverPoint = point;
            rmSlideHoverValid = true;
            StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
                "RM 折线：已放置滑条头（X={0}）。继续点击折点——同拍换轨=横向方向步，更晚的拍=纵向长条；Enter / 双击完成，右键依次撤回上一折点，Esc 取消。", rmHeadX));
            InvalidateVisual();
            return;
        }

        if (eventArgs.ClickCount >= 2)
        {
            FinishRmSlideDraft();
            return;
        }
        if (!TryResolveRmSlideX(point, geometry, out var x))
        {
            StatusChanged?.Invoke(this, RmSlideOutOfBounds
                ? "折线超界：请在轨道左右各一轨宽度的范围内点击折点（也可点击轨道内任意位置）。"
                : "请在 RM 谱面的轨道范围内点击折点。");
            return;
        }
        var beat = PointerToNoteBeat(point.Y);
        if (beat == rmSlideDraftLastBeat && x == rmSlideDraftLastX)
        {
            // Same cell again: finish, matching "click the last point" in a
            // native polyline gesture.
            FinishRmSlideDraft();
            return;
        }

        var before = rmSlideDraftPoints.Count;
        var snapshotBefore = CaptureRmSlideDraftSnapshot();
        if (!RmFreeEditingService.TryAppendOrthogonalStep(
                rmSlideDraftPoints,
                rmSlideDraftLastBeat,
                rmSlideDraftLastX,
                beat,
                x,
                out var message,
                rmSlideDraftHeadX,
                RmSlideOutOfBounds))
        {
            if (!string.IsNullOrWhiteSpace(message)) StatusChanged?.Invoke(this, message);
            else FinishRmSlideDraft();
            return;
        }
        PushRmSlideDraftUndoSnapshot(snapshotBefore);
        rmSlideDraftLastBeat = rmSlideDraftPoints[^1].Beat;
        rmSlideDraftLastX = rmSlideDraftPoints[^1].X;
        var added = rmSlideDraftPoints.Count - before;
        var changeText = added > 0 ? $"+{added}" : "横向调整末端";
        StatusChanged?.Invoke(this,
            AvaloniaLocalizationCatalog.Format("RM 折线：{0} 个折点（本次 {1}），当前 X={2} · {3}；Enter / 双击完成，右键撤回上一折点，Esc 取消。",
                rmSlideDraftPoints.Count,
                changeText,
                rmSlideDraftLastX,
                WindowsBeatDisplayFormat.Format(rmSlideDraftLastBeat)));
        InvalidateVisual();
    }

    private void FinishRmSlideDraft()
    {
        if (!rmSlideDrafting || session == null) return;
        var editingId = rmSlideDraftEditingId;
        if (!editingId.HasValue && rmSlideDraftPoints.Count == 0)
        {
            CancelRmSlideDraft(announce: true);
            return;
        }
        if (editingId.HasValue && SlideDraftMatchesOriginal())
        {
            CancelRmSlideDraft(announce: false);
            StatusChanged?.Invoke(this, "原折线没有改动，保持原样");
            return;
        }
        var headLane = rmSlideDraftHeadLane;
        var headBeat = rmSlideDraftHeadBeat;
        var headX = rmSlideDraftHeadX;
        var draftColor = rmSlideDraftColor;
        // Only real corners and the tail survive: collinear / same-beat draft
        // clicks are merged before the note is stored or replaced.
        var simplifiedPoints = rmSlideDraftPoints
            .Select(point => new RmSlidePoint
            {
                Beat = RmBeatBridge.ToRmBeat(point.Beat),
                X = RmFreeRules.ClampSlideX(point.X, true)
            })
            .ToList();
        RmFreeEditingService.SimplifySlidePoints(simplifiedPoints, RmBeatBridge.ToRmBeat(headBeat), headX);
        var waypoints = simplifiedPoints
            .Select(point => (Beat: RmBeatBridge.ToBeatPosition(point.Beat), X: point.X))
            .ToArray();
        if (waypoints.Length == 0)
        {
            CancelRmSlideDraft(announce: false);
            StatusChanged?.Invoke(this, "折线至少保留 1 个折点，未修改");
            return;
        }
        CancelRmSlideDraft(announce: false);
        if (!CanBeginNoteEdit(editingId.HasValue ? "续画 RM 折线" : "放置"))
        {
            InvalidateVisual();
            return;
        }
        try
        {
            if (editingId is Guid id)
            {
                var before = session.ChangeSerial;
                session.Mutate(document =>
                {
                    var target = document.Notes.FirstOrDefault(note =>
                        note.Id == id && !note.IsDraft && note.RmKind == RmNoteKind.Slide);
                    if (target == null) return;
                    target.RmSlidePoints = waypoints
                        .Select(point => new RmSlidePoint
                        {
                            Beat = RmBeatBridge.ToRmBeat(point.Beat),
                            X = RmFreeRules.ClampSlideX(point.X, true)
                        })
                        .ToList();
                    target.EndBeat = waypoints.Length > 0 && waypoints[^1].Beat.CompareTo(target.Beat) > 0
                        ? waypoints[^1].Beat
                        : null;
                    target.RmKind = RmNoteKind.Slide;
                });
                if (session.ChangeSerial != before)
                {
                    session.Selection.Clear();
                    session.Selection.Add(id);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
                        "已续画原折线：现在共 {0} 个折点（未另建新折线）· Ctrl+Z 可撤销", waypoints.Length));
                }
                else
                {
                    StatusChanged?.Invoke(this, "原折线已不存在，未修改");
                }
                InvalidateVisual();
                return;
            }
            var placementGroup = rmSlideGroupAddToGroup ? PlacementGroup : 0;
            var placedId = RmFreeEditingService.PlaceRmSlide(
                session, headLane, headBeat, waypoints, placementGroup, headX,
                rmSlideKeysoundHead, rmSlideKeysoundMiddle, rmSlideKeysoundTail, draftColor);
            if (placedId.HasValue)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                var keysoundLabel = string.Concat(rmSlideKeysoundHead ? "头" : "", rmSlideKeysoundMiddle ? "节" : "", rmSlideKeysoundTail ? "尾" : "");
                if (keysoundLabel.Length == 0) keysoundLabel = "无";
                var colorLabel = draftColor == null
                    ? "默认绿色"
                    : RmFreeRules.IsSlideGroupRed(draftColor)
                        ? "红色分组"
                        : string.Equals(draftColor, RmFreeRules.SlideGroupBlue, StringComparison.OrdinalIgnoreCase)
                            ? "蓝色分组"
                            : $"自定义分组色 {draftColor}";
                StatusChanged?.Invoke(this,
                    AvaloniaLocalizationCatalog.Format("已创建 RM 折线滑条 · {0} 个折点（Key 音 {1}；{2}）；水平段自动生成头/尾方向箭头",
                        waypoints.Length, keysoundLabel, colorLabel));
            }
            else
            {
                StatusChanged?.Invoke(this, "该位置已有 Note，未创建重复对象");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        InvalidateVisual();
    }

    private bool SlideDraftMatchesOriginal() =>
        RmFreeEditingService.WaypointsEqual(rmSlideDraftPoints, rmSlideDraftOriginalPoints);

    private void CancelRmSlideDraft(bool announce)
    {
        if (!rmSlideDrafting) return;
        rmSlideDrafting = false;
        rmSlideDraftEditingId = null;
        rmSlideDraftOriginalPointCount = 0;
        rmSlideDraftPoints.Clear();
        rmSlideDraftOriginalPoints.Clear();
        rmSlideDraftUndoHistory.Clear();
        rmSlideDraftRedoHistory.Clear();
        rmSlideDraftColor = null;
        rmSlideHoverValid = false;
        if (announce) StatusChanged?.Invoke(this, "已取消 RM 折线草稿");
        InvalidateVisual();
    }

    /// <summary>Right-click while drawing removes the last draft waypoint (repeatedly pops earlier bends).</summary>
    private void PopRmSlideDraftPoint()
    {
        if (!rmSlideDrafting || session == null) return;
        if (rmSlideDraftPoints.Count == 0)
        {
            // Editing an existing polyline: popping past its last node deletes
            // the whole polyline. A new line just discards its head draft.
            if (rmSlideDraftEditingId is Guid existingId)
            {
                if (!CanBeginNoteEdit("删除折线")) return;
                var before = session.ChangeSerial;
                try
                {
                    session.Mutate(document => document.Notes.RemoveAll(note => note.Id == existingId));
                }
                catch (Exception exception) when (IsExpectedEditException(exception))
                {
                    StatusChanged?.Invoke(this, exception.Message);
                    return;
                }
                CancelRmSlideDraft(announce: false);
                if (session.ChangeSerial != before)
                {
                    session.Selection.Remove(existingId);
                    ClearRmWaypointSelection(announce: false);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    StatusChanged?.Invoke(this, "已删除整条 RM 折线 · Ctrl+Z 可撤销");
                }
                InvalidateVisual();
                return;
            }
            CancelRmSlideDraft(announce: true);
            return;
        }
        PushRmSlideDraftUndoSnapshot(CaptureRmSlideDraftSnapshot());
        rmSlideDraftPoints.RemoveAt(rmSlideDraftPoints.Count - 1);
        if (rmSlideDraftPoints.Count > 0)
        {
            rmSlideDraftLastBeat = rmSlideDraftPoints[^1].Beat;
            rmSlideDraftLastX = rmSlideDraftPoints[^1].X;
        }
        else
        {
            rmSlideDraftLastBeat = rmSlideDraftHeadBeat;
            rmSlideDraftLastX = rmSlideDraftHeadX;
        }
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format(
            "已删除上一折点，当前剩 {0} 个折点；继续右键可依次删除更早折点，Enter / 双击完成，Esc 取消",
            rmSlideDraftPoints.Count));
        InvalidateVisual();
    }

    private bool TryPopRmSlidePointAt(Point point, TimelineGeometry geometry)
    {
        if (session == null) return false;
        // 0.2.9: 右键撤回折点 / 删整条折线只作用于“已选中”的那一条折线。
        // 未选中（或选区不是单条折线）时不再自动命中、自动选中并删除它的折点；
        // 之前的实现会先选中鼠标下的折线再删掉最后一个折点，导致未选中的
        // （尤其是最后放置的）折线被右键“按部分删除”。
        if (session.Selection.Count != 1) return false;
        var selectedId = session.Selection.First();
        var note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == selectedId);
        if (note?.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 } points)
            return false;
        // 右键还必须落在选中的这条折线上，避免在别处右键误删。
        var hit = HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups);
        if (hit == null || hit.Id != note.Id) return false;
        rmSelectedWaypointNoteId = note.Id;
        rmSelectedWaypointIndex = points.Count - 1;
        if (points.Count <= 1)
        {
            // The last node has been reached: the next right-click removes the
            // whole polyline (undoable), instead of refusing at one waypoint.
            if (!CanBeginNoteEdit("删除折线")) return true;
            var noteId = note.Id;
            var before = session.ChangeSerial;
            try
            {
                session.Mutate(document => document.Notes.RemoveAll(candidate => candidate.Id == noteId));
            }
            catch (Exception exception) when (IsExpectedEditException(exception))
            {
                StatusChanged?.Invoke(this, exception.Message);
                return true;
            }
            if (session.ChangeSerial != before)
            {
                session.Selection.Remove(noteId);
                ClearRmWaypointSelection(announce: false);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "已删除整条 RM 折线 · Ctrl+Z 可撤销");
            }
            InvalidateVisual();
            return true;
        }
        DeleteSelectedRmWaypoint();
        return true;
    }

    private ChartNote? HitTestRmDisplayedNote(
        Point pointer,
        TimelineGeometry geometry,
        IReadOnlySet<Guid>? excludedIds = null,
        IReadOnlySet<int>? excludedGroups = null)
    {
        if (session == null) return null;
        var keyCount = session.Document.KeyCount;
        var rawBeat = PointerToRawNoteBeat(pointer.Y, geometry);
        var toleranceBeats = Math.Max(.04, noteHeight / Math.Max(1, EffectivePixelsPerBeat));
        noteIndex.Query(
            rawBeat - GetMaximumStoredRenderBeatAdjustment() - toleranceBeats - 2,
            rawBeat + toleranceBeats + 2,
            hitScratch,
            includeDrafts: false);
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var bodyWidth = Math.Max(10, width * 0.58) + 3;
        var bandThickness = Math.Max(7, noteHeight * 0.65) + 3;
        ChartNote? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var note in hitScratch)
        {
            if (!note.RmKind.HasValue || note.IsDraft ||
                excludedIds?.Contains(note.Id) == true ||
                excludedGroups?.Contains(note.Group) == true)
                continue;
            var headX = note.EffectiveRmX(keyCount);
            var headPointY = note.RmKind == RmNoteKind.Slide
                ? RmSlideYAtBeat(note.Beat, geometry)
                : NoteYAtBeat(note.Beat, geometry);
            var headPoint = new Point(RmXToPixel(headX, geometry), headPointY);
            var headRect = new Rect(headPoint.X - width / 2 - 2, headPoint.Y - noteHeight / 2 - 2, width + 4, noteHeight + 4);
            var score = double.PositiveInfinity;
            if (headRect.Contains(pointer))
                score = Math.Abs(pointer.X - headPoint.X) + Math.Abs(pointer.Y - headPoint.Y) * 0.25;

            if (note.RmKind == RmNoteKind.Slide && note.RmSlidePoints is { Count: > 0 } points)
            {
                var prevBeat = note.Beat;
                var prevX = headX;
                foreach (var rawPoint in points)
                {
                    var currentBeat = RmBeatBridge.ToBeatPosition(rawPoint.Beat);
                    if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
                    var currentX = rawPoint.X;
                    if (currentBeat.CompareTo(prevBeat) > 0)
                    {
                        var x = RmXToPixel(prevX, geometry);
                        var y1 = RmSlideYAtBeat(prevBeat, geometry);
                        var y2 = RmSlideYAtBeat(currentBeat, geometry);
                        var top = Math.Min(y1, y2) - bandThickness / 2;
                        var height = Math.Abs(y2 - y1) + bandThickness;
                        var column = new Rect(x - bodyWidth / 2, top, bodyWidth, height);
                        if (column.Contains(pointer))
                        {
                            var s = 1 + Math.Abs(pointer.X - x) * 0.01;
                            if (s < score) score = s;
                        }
                    }
                    if (currentX != prevX)
                    {
                        var x1 = RmXToPixel(prevX, geometry);
                        var x2 = RmXToPixel(currentX, geometry);
                        var y = RmSlideYAtBeat(currentBeat, geometry);
                        var band = new Rect(Math.Min(x1, x2) - 6, y - bandThickness / 2, Math.Abs(x2 - x1) + 12, bandThickness);
                        if (band.Contains(pointer))
                        {
                            var s = 1 + Math.Abs(pointer.Y - y) * 0.01;
                            if (s < score) score = s;
                        }
                    }
                    prevBeat = currentBeat;
                    prevX = currentX;
                }
            }
            else if (note.RmKind is RmNoteKind.FlickLeft or RmNoteKind.FlickRight)
            {
                var direction = note.RmKind == RmNoteKind.FlickRight ? 1 : -1;
                var endX = headPoint.X + direction * Math.Clamp(note.RmFlickUnits, 1, 9) * geometry.LaneWidth;
                var left = Math.Min(headPoint.X, endX);
                var arrowRect = new Rect(left, headPoint.Y - noteHeight * 0.55, Math.Abs(endX - headPoint.X), noteHeight * 1.1);
                if (arrowRect.Contains(pointer) && score > 0.5) score = 0.5;
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = note;
            }
        }
        return best;
    }

    private void FinishPlacement(Point point)
    {
        if (session == null || !placingNote) return;
        placementCurrentBeat = PointerToNoteBeat(point.Y);
        TimelinePlacement placement;
        try
        {
            placement = TimelinePlacementGeometry.Resolve(
                ResolveEffectivePlacementGesture(placementStartBeat, placementCurrentBeat),
                placementStartBeat,
                placementCurrentBeat,
                session.SnapDivision);
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            placingNote = false;
            placementLane = NoWorkspaceColumn;
            ReleaseInteractionCapture();
            StatusChanged?.Invoke(this, exception.Message);
            InvalidateVisual();
            return;
        }

        var lane = placementLane;
        placingNote = false;
        placementLane = NoWorkspaceColumn;
        ReleaseInteractionCapture();
        if (!CanBeginNoteEdit("放置"))
        {
            InvalidateVisual();
            return;
        }
        try
        {
            var holdStyle = VividPlacementStyle;
            if (session.Document.IsVivid4Ksp && holdStyle.Kind == 0 && holdStyle.DragHold)
                holdStyle = holdStyle with { Kind = 2, Hold = true };
            var placementWidthQ = subColumnPlacementEnabled && subColumnPlacementWidth > 0
                ? subColumnPlacementWidth
                : 0;
            var placedId = placement.Kind == TimelinePlacementKind.Hold
                ? WindowsProEditorCommand.PlaceHold(
                    session,
                    lane,
                    placement.StartBeat,
                    placement.EndBeat!.Value,
                    GetWorkspaceColumnRange(),
                    BasicBeatPlacementPolicy.PreserveAuthoredBeat,
                    PlacementGroup,
                    holdStyle,
                    placementSubColumn,
                    placementWidthQ)
                : WindowsProEditorCommand.PlaceTap(
                    session,
                    lane,
                    placement.StartBeat,
                    GetWorkspaceColumnRange(),
                    BasicBeatPlacementPolicy.PreserveAuthoredBeat,
                    PlacementGroup,
                    VividPlacementStyle,
                    placementSubColumn,
                    placementWidthQ);
            if (placedId.HasValue)
            {
                if (placementSubColumn is >= 0 and <= 3 &&
                    session.Document.Vivid?.SubColumnPlacementEnabled == true)
                {
                    var placed = placedId.Value;
                    var subColumn = placementSubColumn;
                    session.Mutate(document =>
                    {
                        var placedNote = document.Notes.FirstOrDefault(note => note.Id == placed);
                        if (placedNote != null) placedNote.VividSubColumn = subColumn;
                    });
                }
                var specialStyle = VividPlacementStyle.Normalized();
                if (specialStyle.Kind is 30 or 31)
                {
                    var placed = placedId.Value;
                    var kind = specialStyle.Kind;
                    var direction = specialStyle.Direction;
                    var color = specialStyle.Color;
                    var cellEnd = placement.Kind == TimelinePlacementKind.Hold && placement.EndBeat.HasValue
                        ? placement.EndBeat.Value
                        : BeatPosition.FromDouble(placement.StartBeat.Value + 1.0 / Math.Max(1, session.SnapDivision));
                    var laneValue = lane;
                    var keyCount = Math.Max(1, session.Document.KeyCount);
                    var isOfficial = laneValue >= 0 && laneValue < keyCount;
                    var subColumn = placementSubColumn;
                    var curveShape = specialStyle.Curve is >= 1 and <= 8;
                    var placeGeometry = GetGeometry(keyCount);
                    var pointerUnitX = (PerspectiveUnscaleX(point.X, point.Y, placeGeometry) - placeGeometry.TrackLeft) /
                                       Math.Max(1, placeGeometry.LaneWidth);
                    // Curved tint/mask shapes lean toward the side the mouse was on
                    // when placed (left = flip, right = default) instead of always left.
                    var curveFlip = curveShape && pointerUnitX < laneValue + 0.5;
                    var tintFront = kind == 31 ? tintDefaultFrontQuarters : 0;
                    var tintBack = kind == 31 ? tintDefaultBackQuarters : 0;
                    session.Mutate(document =>
                    {
                        var placedNote = document.Notes.FirstOrDefault(note => note.Id == placed);
                        if (placedNote == null) return;
                        placedNote.Beat = placement.StartBeat;
                        placedNote.EndBeat = cellEnd;
                        placedNote.VividType = kind;
                        placedNote.VividWidth = 1;
                        placedNote.VividDirection = curveShape ? (curveFlip ? 1 : 0) : direction;
                        placedNote.VividColor = color;
                        placedNote.IsDraft = false;
                        placedNote.DraftColumn = 0;
                        if (isOfficial)
                        {
                            placedNote.Lane = laneValue;
                            placedNote.OverflowColumn = 0;
                        }
                        else
                        {
                            placedNote.OverflowColumn = laneValue;
                            placedNote.Lane = ((laneValue % keyCount) + keyCount) % keyCount;
                        }
                        if (isOfficial)
                        {
                            // 16-track placement ON: start at the clicked quarter
                            // slot and use the 1..16 placement width. OFF: align
                            // to the lane boundary (slot 0) so normal main-track
                            // masks/tints never look horizontally staggered; the
                            // selected quarter-lane width still applies.
                            placedNote.VividSubColumn = subColumn is >= 0 and <= 3 ? subColumn : 0;
                            placedNote.VividSubWidth = Math.Clamp(trackDecalPlacementWidth, 1, 16);
                            if (kind == 31)
                            {
                                placedNote.DecalWidthStartQuarters = Math.Clamp(tintFront, 1, 16);
                                placedNote.DecalWidthEndQuarters = Math.Clamp(tintBack, 1, 16);
                                placedNote.VividSubWidth = Math.Max(placedNote.DecalWidthStartQuarters, placedNote.DecalWidthEndQuarters);
                            }
                        }
                        else
                        {
                            placedNote.VividSubColumn = -1;
                            placedNote.VividSubWidth = 0;
                            placedNote.DecalWidthStartQuarters = 0;
                            placedNote.DecalWidthEndQuarters = 0;
                        }
                    });
                }
                else if (subColumnPlacementEnabled && subColumnPlacementWidth > 0)
                {
                    var placed = placedId.Value;
                    var widthValue = subColumnPlacementWidth;
                    var subColumnValue = placementSubColumn;
                    session.Mutate(document =>
                    {
                        var placedNote = document.Notes.FirstOrDefault(note => note.Id == placed);
                        if (placedNote == null) return;
                        placedNote.VividSubWidth = widthValue;
                        if (subColumnValue is >= 0 and <= 3)
                            placedNote.VividSubColumn = subColumnValue;
                        else if (placedNote.VividSubColumn < 0)
                            placedNote.VividSubColumn = 1;
                    });
                }
                if (placedId.HasValue && laneDetachEnabled && session.Document.IsVivid4Ksp)
                {
                    // 取消定轨 (experimental): keep the raw horizontal position
                    // instead of only the snapped lane. Applies to ordinary note
                    // kinds; free-X-capable decals/arcs/backgrounds already handle X.
                    var freeGeometry = GetGeometry(session.Document.KeyCount);
                    var freeTrackWidth = Math.Max(1, freeGeometry.TrackRight - freeGeometry.TrackLeft);
                    var freeRawX = (PerspectiveUnscaleX(point.X, point.Y, freeGeometry) - freeGeometry.TrackLeft) / freeTrackWidth;
                    var placed = placedId.Value;
                    session.Mutate(document =>
                    {
                        var placedNote = document.Notes.FirstOrDefault(note => note.Id == placed);
                        if (placedNote == null) return;
                        var kind = placedNote.VividType ?? 0;
                        placedNote.FreeX = kind is 10 or 20 or 21 or 22 or 23 or 30 or 31 or 40
                            ? double.NaN
                            : Math.Clamp(freeRawX, -1, 2);
                    });
                }
                placementSubColumn = -1;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, placement.Kind == TimelinePlacementKind.Hold
                    ? AvaloniaLocalizationCatalog.Format("已放置 LN {0} → {1}", WindowsBeatDisplayFormat.Format(placement.StartBeat), WindowsBeatDisplayFormat.Format(placement.EndBeat))
                    : ProEditorWorkspaceGeometry.IsOfficialColumn(lane, session.Document.KeyCount)
                        ? AvaloniaLocalizationCatalog.Format("已放置 Note {0} · 轨道 {1}", WindowsBeatDisplayFormat.Format(placement.StartBeat), lane + 1)
                        : AvaloniaLocalizationCatalog.Format("已放置 Note {0} · 草稿 {1:+0;-0;0}", WindowsBeatDisplayFormat.Format(placement.StartBeat), lane));
            }
            else
            {
                StatusChanged?.Invoke(this, "该位置已有 Note，未创建重复对象");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
        InvalidateVisual();
    }

    /// <summary>
    /// 4KSP single brush drag-up → hold when the option is on; hold/background/
    /// long-bumper brushes always support drag to choose their end beat.
    /// </summary>
    private int ResolvePlacementSubColumn(int lane, double x, TimelineGeometry geometry)
    {
        if (session == null || session.Document.KeyCount <= 0 ||
            !ProEditorWorkspaceGeometry.IsOfficialColumn(lane, session.Document.KeyCount))
            return -1;
        var laneLeft = geometry.TrackLeft + lane * geometry.LaneWidth;
        if (geometry.LaneWidth <= 0) return -1;
        return Math.Clamp((int)Math.Floor((x - laneLeft) / (geometry.LaneWidth / 4.0)), 0, 3);
    }

    private TimelineTool ResolveEffectivePlacementGesture(BeatPosition start, BeatPosition current)
    {
        if (session?.Document.IsVivid4Ksp != true) return placementGestureTool;
        var style = VividPlacementStyle.Normalized();
        var draggingUp = current.CompareTo(start) > 0;
        if (placementGestureTool == TimelineTool.Tap && style.Kind is 30 or 31 &&
            current.CompareTo(start) != 0)
        {
            // Track masks/tints always support dragging in either direction to
            // paint a whole strip (the resolver normalizes the beat order).
            return TimelineTool.Hold;
        }
        if (placementGestureTool == TimelineTool.Tap && draggingUp &&
            (style.Kind is 2 or 10 or 11 or 50 or 50 || (style.Kind == 0 && style.DragHold)))
            return TimelineTool.Hold;
        return placementGestureTool;
    }

    private void BeginPlacement(int lane, Point point, TimelineTool gestureTool)
    {
        if (session == null || gestureTool is not (TimelineTool.Tap or TimelineTool.Hold)) return;
        var beat = PointerToNoteBeat(point.Y);
        if (!session.AllowOwnerProtectedEdits && session.IsBeatOwnerProtected(beat))
        {
            StatusChanged?.Invoke(this, "该位置位于房主锁定选区，成员不能放置 Note");
            return;
        }
        placingNote = true;
        placementLane = lane;
        // Only the global 16-track placement switch chooses a quarter slot.
        // With it off, masks/tints align to the lane boundary (slot 0).
        placementSubColumn = subColumnPlacementEnabled
            ? ResolvePlacementSubColumn(lane, point.X, GetGeometry(session.Document.KeyCount))
            : -1;
        placementStartBeat = beat;
        placementCurrentBeat = beat;
        placementGestureTool = gestureTool;
        InvalidateVisual();
    }

    private void BeginEraseStroke(Point point)
    {
        erasingStroke = true;
        eraseStrokeChanged = false;
        eraseLockedStatusShown = false;
        eraseStartChangeSerial = session?.ChangeSerial ?? 0;
        eraseLastPoint = point;
        erasedNoteIds.Clear();
        eraseSegmentNoteIds.Clear();
        erasedTimingIds.Clear();
        eraseSegmentTimingIds.Clear();
        eraseTimingLabels.Clear();
        InvalidateVisual();
    }

    private void EraseAlongPath(Point from, Point to)
    {
        if (session == null || !erasingStroke) return;
        EnsureIndex();
        var geometry = GetGeometry(session.Document.KeyCount);
        var deltaX = to.X - from.X;
        var deltaY = to.Y - from.Y;
        var distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        var samples = Math.Clamp((int)Math.Ceiling(distance / 6), 1, 4096);
        var lockedHit = false;
        eraseSegmentNoteIds.Clear();
        eraseSegmentTimingIds.Clear();
        eraseTimingLabels.Clear();
        if (session.CanEditTiming && Math.Min(from.X, to.X) < geometry.TrackLeft)
        {
            var padding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, EffectivePixelsPerBeat));
            var fromBeat = BeatAtY(from.Y, geometry);
            var toBeat = BeatAtY(to.Y, geometry);
            BuildTimingLabelsForRange(
                geometry,
                Math.Min(fromBeat, toBeat) - padding,
                Math.Max(fromBeat, toBeat) + padding);
            eraseTimingLabels.AddRange(visibleTimingLabels.Where(label =>
                label.Timing.Effect.HasValue && !erasedTimingIds.Contains(label.Timing.Id)));
        }

        for (var sampleIndex = 0; sampleIndex <= samples; sampleIndex++)
        {
            var amount = (double)sampleIndex / samples;
            var sample = new Point(from.X + deltaX * amount, from.Y + deltaY * amount);
            if (session.CanEditNotes)
            {
                var lane = WorkspaceColumnAtX(sample.X, geometry, sample.Y);
                var noteHit = session.Document.IsRmFree
                    ? HitTestRmDisplayedNote(
                        sample,
                        geometry,
                        excludedIds: erasedNoteIds,
                        excludedGroups: hiddenGroups)
                    : lane != NoWorkspaceColumn || (session.Document.IsVivid4Ksp && ShowSdvxNotes)
                        ? HitTestDisplayedNote(
                            lane,
                            sample.Y,
                            geometry,
                            excludedIds: erasedNoteIds,
                            excludedGroups: hiddenGroups,
                            includeDrafts: proEditorEnabled,
                            pointerX: sample.X)
                        : null;
                if (noteHit != null)
                {
                    if (!session.AllowOwnerProtectedEdits && session.IsOwnerProtected(noteHit))
                        lockedHit = true;
                    else
                        eraseSegmentNoteIds.Add(noteHit.Id);
                }
            }

            if (session.CanEditTiming && sample.X < geometry.TrackLeft)
            {
                var timingHit = TimelineTimingLayout.HitTestTopmost(eraseTimingLabels, sample);
                if (timingHit is { } label)
                {
                    if (!session.AllowOwnerProtectedEdits && session.IsTimingOwnerProtected(label.Timing))
                        lockedHit = true;
                    else
                        eraseSegmentTimingIds.Add(label.Timing.Id);
                }
            }
        }

        if (eraseSegmentNoteIds.Count == 0 && eraseSegmentTimingIds.Count == 0)
        {
            if (lockedHit && !eraseLockedStatusShown)
            {
                eraseLockedStatusShown = true;
                StatusChanged?.Invoke(this, "房主锁定选区中的 Note / Effect 未被擦除");
            }
            return;
        }
        erasedNoteIds.UnionWith(eraseSegmentNoteIds);
        erasedTimingIds.UnionWith(eraseSegmentTimingIds);
        eraseStrokeChanged = true;
        StatusChanged?.Invoke(this,
            AvaloniaLocalizationCatalog.Format("持续擦除 · Note {0} · Effect {1}", erasedNoteIds.Count, erasedTimingIds.Count));
        InvalidateVisual();
    }

    private void FinishEraseStroke()
    {
        if (!erasingStroke) return;
        if (session != null && session.ChangeSerial != eraseStartChangeSerial)
        {
            CancelEraseStroke("连续擦除已按房间最新状态重新同步");
            return;
        }

        // Stop treating session.Changed from the one final mutation as a remote
        // interruption; the document has remained untouched throughout preview.
        erasingStroke = false;
        var removedNotes = 0;
        var removedEffects = 0;
        if (session != null && eraseStrokeChanged &&
            (erasedNoteIds.Count > 0 || erasedTimingIds.Count > 0))
        {
            try
            {
                var result = TimelineEraseCommit.Commit(session, erasedNoteIds, erasedTimingIds);
                removedNotes = result.DeletedNoteCount;
                removedEffects = result.DeletedEffectCount;
                if (result.DeletedTimingIds.Count > 0)
                {
                    selectedTimingIds.ExceptWith(result.DeletedTimingIds);
                    if (!PrimarySelectedTimingId.HasValue || !selectedTimingIds.Contains(PrimarySelectedTimingId.Value))
                        PrimarySelectedTimingId = selectedTimingIds.Cast<Guid?>().FirstOrDefault();
                }
            }
            catch (Exception exception) when (IsExpectedEditException(exception))
            {
                StatusChanged?.Invoke(this, exception.Message);
            }
        }

        eraseStrokeChanged = false;
        eraseLockedStatusShown = false;
        eraseStartChangeSerial = 0;
        erasedNoteIds.Clear();
        eraseSegmentNoteIds.Clear();
        erasedTimingIds.Clear();
        eraseSegmentTimingIds.Clear();
        eraseTimingLabels.Clear();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
        if (removedNotes > 0 || removedEffects > 0)
            StatusChanged?.Invoke(this,
                AvaloniaLocalizationCatalog.Format("已擦除 Note {0} · Effect {1}（单次撤销）", removedNotes, removedEffects));
        InvalidateVisual();
    }

    private void CancelEraseStroke(string status)
    {
        if (!erasingStroke) return;
        erasingStroke = false;
        eraseStrokeChanged = false;
        eraseLockedStatusShown = false;
        eraseStartChangeSerial = 0;
        erasedNoteIds.Clear();
        eraseSegmentNoteIds.Clear();
        erasedTimingIds.Clear();
        eraseSegmentTimingIds.Clear();
        eraseTimingLabels.Clear();
        ReleaseInteractionCapture();
        StatusChanged?.Invoke(this, status);
        InvalidateVisual();
    }

    private void DeleteHitNote(ChartNote hit)
    {
        if (session == null || !CanBeginNoteEdit("删除")) return;
        if (!session.AllowOwnerProtectedEdits && session.IsOwnerProtected(hit))
        {
            StatusChanged?.Invoke(this, "该 Note 位于房主锁定选区，成员不能删除");
            return;
        }
        var serial = session.ChangeSerial;
        try
        {
            session.Selection.Remove(hit.Id);
            session.Mutate(document => document.Notes.RemoveAll(note => note.Id == hit.Id));
            if (session.ChangeSerial != serial)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "已删除 1 个 Note");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
    }

    private void CaptureInteraction(
        IPointer pointer,
        MouseButton button,
        Point point,
        bool useEdgeScroll = true)
    {
        interactionPointer = pointer;
        interactionButton = button;
        edgeScrollPoint = point;
        lastEdgeScrollTick = Environment.TickCount64;
        pointer.Capture(this);
        if (useEdgeScroll) edgeScrollTimer.Start();
    }

    /// <summary>
    /// Takes over as soon as a second finger lands, whatever the first one was
    /// doing. A placement is only committed on release, so abandoning it here is
    /// a clean cancel rather than a half-written note, and it is what the user
    /// means: the second finger says "I am scrolling, not drawing".
    /// </summary>
    private bool TryBeginTouchScroll()
    {
        if (touchScrolling) return true;
        if (touchContacts.Count < TouchScrollContactCount) return false;

        if (erasingStroke) FinishEraseStroke();
        if (resizingHoldTail) FinishHoldTailResize(releaseCapture: false);
        // Releasing the first finger's capture raises CaptureLost synchronously,
        // which forgets that contact. The finger is still down and is half of
        // this very gesture, so the contact set is kept across the release.
        var contacts = touchContacts.ToArray();
        ResetPointerInteraction();
        ReleaseInteractionCapture();
        foreach (var contact in contacts) touchContacts[contact.Key] = contact.Value;
        touchScrolling = true;
        touchScrollStartY = AverageTouchContactY();
        touchScrollStartBeat = CurrentBeat;
        InvalidateVisual();
        return true;
    }

    /// <summary>
    /// Ends the scroll once fewer than two fingers remain. The gesture is not
    /// resumed by putting a finger back down: that would be indistinguishable
    /// from starting a fresh one, and the anchor beat would be stale.
    /// </summary>
    private bool EndTouchScrollIfLifted()
    {
        if (!touchScrolling || touchContacts.Count >= TouchScrollContactCount)
            return false;
        touchScrolling = false;
        InvalidateVisual();
        return true;
    }

    private double AverageTouchContactY()
    {
        if (touchContacts.Count == 0) return touchScrollStartY;
        var total = 0d;
        foreach (var contact in touchContacts.Values) total += contact.Y;
        return total / touchContacts.Count;
    }

    private void ReleaseInteractionCapture()
    {
        edgeScrollTimer.Stop();
        lastEdgeScrollTick = 0;
        var pointer = interactionPointer;
        interactionPointer = null;
        interactionButton = default;
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    private bool IsInteractionButtonRelease(PointerReleasedEventArgs eventArgs)
    {
        var updateKind = eventArgs.GetCurrentPoint(this).Properties.PointerUpdateKind;
        return interactionButton switch
        {
            MouseButton.Left => updateKind == PointerUpdateKind.LeftButtonReleased,
            MouseButton.Right => updateKind == PointerUpdateKind.RightButtonReleased,
            MouseButton.Middle => updateKind == PointerUpdateKind.MiddleButtonReleased,
            _ => false
        };
    }

    private void EdgeScrollTimer_Tick(object? sender, EventArgs eventArgs)
    {
        if (session == null || interactionPointer?.Captured != this ||
            (!dragging && !movingTiming && !resizingHoldTail && !marqueeSelecting &&
             !placingNote && !erasingStroke))
        {
            edgeScrollTimer.Stop();
            lastEdgeScrollTick = 0;
            return;
        }

        var now = Environment.TickCount64;
        var elapsedSeconds = lastEdgeScrollTick == 0
            ? 0
            : (now - lastEdgeScrollTick) / 1000d;
        lastEdgeScrollTick = now;
        var step = TimelineEdgeScroll.Resolve(
            CurrentBeat,
            edgeScrollPoint.Y,
            Bounds.Height,
            elapsedSeconds);
        if (Math.Abs(step.Intensity) < .001 || !step.MovedFrom(CurrentBeat)) return;

        SetCurrentBeatFromManualNavigation(step.NextBeat);
        if (marqueeSelecting)
        {
            var geometry = GetGeometry(session.Document.KeyCount);
            marqueeStartPoint = new Point(
                marqueeStartPoint.X,
                YAtBeat(marqueeStartBeat, geometry));
            UpdateMarqueeSelection(edgeScrollPoint);
        }
        else if (dragging)
        {
            UpdateMovePreview(edgeScrollPoint);
        }
        else if (movingTiming)
        {
            UpdateTimingMovePreview(edgeScrollPoint);
        }
        else if (resizingHoldTail)
        {
            UpdateHoldTailResizePreview(edgeScrollPoint);
        }
        else if (placingNote)
        {
            placementCurrentBeat = PointerToNoteBeat(edgeScrollPoint.Y);
        }
        else if (erasingStroke)
        {
            EraseAlongPath(edgeScrollPoint, edgeScrollPoint);
            eraseLastPoint = edgeScrollPoint;
        }
        InvalidateVisual();
    }

    private void BeginMarquee(Point point, bool additive)
    {
        if (session == null) return;
        dragging = false;
        previewLaneDelta = 0;
        previewBeatDelta = 0;
        marqueeSelecting = true;
        marqueeStartPoint = point;
        marqueeStartBeat = BeatAtY(point.Y, GetGeometry(session.Document.KeyCount));
        marqueeRect = TimelineMarqueeSelection.Normalize(point, point);
        marqueeBaseSelection.Clear();
        marqueeBaseTimingSelection.Clear();
        vsmMarqueeBaseKeys.Clear();
        vsmMarqueeNextKeys.Clear();
        if (additive)
        {
            marqueeBaseSelection.UnionWith(session.Selection);
            marqueeBaseTimingSelection.UnionWith(selectedTimingIds);
            vsmMarqueeBaseKeys.UnionWith(selectedVsmMarkerKeys);
        }
        else
        {
            session.Selection.Clear();
            selectedTimingIds.Clear();
            PrimarySelectedTimingId = null;
            selectedVsmMarkerKeys.Clear();
            vsmInfoKey = null;
        }
        vsmMarqueeNextKeys.UnionWith(vsmMarqueeBaseKeys);
        marqueeNextSelection.Clear();
        marqueeNextSelection.UnionWith(marqueeBaseSelection);
        marqueeNextTimingSelection.Clear();
        marqueeNextTimingSelection.UnionWith(marqueeBaseTimingSelection);
        marqueeCandidates.Clear();
        InvalidateVisual();
    }

    private void UpdateMarqueeSelection(Point point)
    {
        if (session == null || !marqueeSelecting) return;
        var geometry = GetGeometry(session.Document.KeyCount);
        marqueeRect = TimelineMarqueeSelection.Normalize(marqueeStartPoint, point);
        var padding = noteHeight / (2 * Math.Max(1, EffectivePixelsPerBeat));
        var minimumBeat = PointerToRawNoteBeat(marqueeRect.Bottom, geometry) -
                          GetMaximumStoredRenderBeatAdjustment() -
                          padding;
        var maximumBeat = PointerToRawNoteBeat(marqueeRect.Top, geometry) + padding;

        marqueeNextSelection.Clear();
        marqueeNextSelection.UnionWith(marqueeBaseSelection);
        _ = TimelineMarqueeSelection.AddIntersectingNotes(
            noteIndex,
            minimumBeat,
            maximumBeat,
            marqueeRect,
            note => GetNoteBounds(note, geometry),
            marqueeNextSelection,
            marqueeCandidates,
            hiddenGroups,
            includeDrafts: proEditorEnabled);
        _ = TimelineMarqueeSelection.ReplaceSelection(session.Selection, marqueeNextSelection);

        marqueeNextTimingSelection.Clear();
        marqueeNextTimingSelection.UnionWith(marqueeBaseTimingSelection);
        var timingPadding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, EffectivePixelsPerBeat));
        BuildTimingLabelsForRange(
            geometry,
            BeatAtY(marqueeRect.Bottom, geometry) - timingPadding,
            BeatAtY(marqueeRect.Top, geometry) + timingPadding);
        _ = TimelineTimingLayout.AddMarqueeHits(
            visibleTimingLabels,
            marqueeRect,
            geometry.TrackLeft,
            marqueeNextTimingSelection);
        _ = TimelineMarqueeSelection.ReplaceSelection(selectedTimingIds, marqueeNextTimingSelection);

        if (session.Document.IsVivid4Ksp && ShowVsmEffectMarkers)
        {
            LayoutVsmEffectMarkers(geometry,
                Math.Max(0, BeatAtY(Bounds.Height + noteHeight, geometry)),
                Math.Max(1, BeatAtY(-noteHeight, geometry)));
            vsmMarqueeNextKeys.Clear();
            vsmMarqueeNextKeys.UnionWith(vsmMarqueeBaseKeys);
            foreach (var (markerBounds, marker, _) in visibleVsmEffectMarkers)
            {
                if (marqueeRect.Intersects(markerBounds))
                    vsmMarqueeNextKeys.Add(VsmMarkerKey(marker.Beat));
            }
            selectedVsmMarkerKeys.Clear();
            selectedVsmMarkerKeys.UnionWith(vsmMarqueeNextKeys);
            vsmInfoKey = selectedVsmMarkerKeys.Count > 0 ? selectedVsmMarkerKeys.Max() : null;
        }
    }

    private ChartNote? HitTestHoldTail(Point point, TimelineGeometry geometry)
    {
        var pointerBeat = PointerToRawNoteBeat(point.Y, geometry);
        var beatRadius = TimelineHoldTailResize.HitTolerance(noteHeight) /
            Math.Max(1, EffectivePixelsPerBeat);
        noteIndex.QueryHoldTails(
            pointerBeat - GetMaximumStoredRenderBeatAdjustment() - beatRadius,
            pointerBeat + beatRadius,
            holdTailScratch,
            includeDrafts: proEditorEnabled);
        ChartNote? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in holdTailScratch)
        {
            if (hiddenGroups.Contains(note.Group)) continue;
            // Background decorations expose their own start/end handles only
            // after being focused, so they never steal normal tail hits.
            if (note.VividBackground) continue;
            var bounds = GetNoteBounds(note, geometry);
            var tailY = NoteYAtBeat(note.EndBeat!.Value, geometry);
            if (!TimelineHoldTailResize.IsHit(
                    point,
                    bounds.Left,
                    bounds.Right,
                    NoteYAtBeat(note.Beat, geometry),
                    tailY,
                noteHeight)) continue;
            var distance = Math.Abs(point.Y - tailY);
            if (distance >= bestDistance) continue;
            best = note;
            bestDistance = distance;
        }
        return best;
    }

    private void BeginHoldTailResize(ChartNote note)
    {
        if (session == null || !note.EndBeat.HasValue) return;
        ClearHoldTailResizeState();
        var hadTimingSelection = selectedTimingIds.Count > 0;
        TimelineDirectObjectSelection.SelectNote(
            session.Selection,
            selectedTimingIds,
            note.Id);
        PrimarySelectedTimingId = null;
        resizingHoldTail = true;
        resizingHoldId = note.Id;
        resizingHoldLane = ProEditorWorkspaceGeometry.GetColumn(note);
        resizingHoldGroup = note.Group;
        resizingHoldHead = note.Beat;
        resizingHoldOriginalEnd = note.EndBeat;
        resizingHoldCurrentEnd = note.EndBeat;
        resizingHoldStartChangeSerial = session.ChangeSerial;
        Cursor = HoldTailCursor;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        if (hadTimingSelection) TimingSelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("拖动 LN 面尾 · {0}", WindowsBeatDisplayFormat.Format(note.EndBeat)));
        InvalidateVisual();
    }

    private void UpdateHoldTailResizePreview(Point point)
    {
        if (session == null || !resizingHoldTail) return;
        if (TimelineHoldTailResize.IsInterrupted(
                resizingHoldStartChangeSerial,
                session.ChangeSerial))
        {
            CancelHoldTailResize("LN 面尾调整已按房间最新状态重新同步");
            return;
        }

        var candidate = TimelineHoldTailResize.ResolveTarget(
            resizingHoldHead,
            PointerToNoteBeat(point.Y));
        if (!session.AllowOwnerProtectedEdits && session.OwnerProtectedRegions.Count > 0)
        {
            candidate = TimelineHoldTailResize.KeepLastLegal(
                resizingHoldHead,
                resizingHoldCurrentEnd,
                candidate,
                session.IntersectsOwnerProtectedRegion,
                out var accepted);
            if (!accepted)
            {
                StatusChanged?.Invoke(this, "LN 面尾目标范围进入了房主锁定区域，保留最后合法位置");
                return;
            }
        }
        if (Nullable.Equals(candidate, resizingHoldCurrentEnd)) return;
        resizingHoldCurrentEnd = candidate;
        StatusChanged?.Invoke(this, candidate.HasValue
            ? AvaloniaLocalizationCatalog.Format("LN 面尾预览 · {0}", candidate.Value)
            : "LN 面尾预览 · 松开后缩成 Tap");
    }

    private void FinishHoldTailResize(bool releaseCapture)
    {
        if (session == null || !resizingHoldTail) return;
        if (TimelineHoldTailResize.IsInterrupted(
                resizingHoldStartChangeSerial,
                session.ChangeSerial))
        {
            CancelHoldTailResize("LN 面尾调整已按房间最新状态重新同步");
            return;
        }

        var activeSession = session;
        var noteId = resizingHoldId;
        var headBeat = resizingHoldHead;
        var originalEnd = resizingHoldOriginalEnd;
        var targetEnd = resizingHoldCurrentEnd;
        var hasChange = TimelineHoldTailResize.HasChange(originalEnd, targetEnd);
        ClearHoldTailResizeState();
        if (releaseCapture) ReleaseInteractionCapture();
        Cursor = ArrowCursor;
        if (!hasChange)
        {
            StatusChanged?.Invoke(this, AvaloniaLocalizationCatalog.Format("已选择 LN 面尾 · {0}", originalEnd));
            return;
        }
        if (!CanBeginNoteEdit("调整 LN 面尾")) return;

        try
        {
            var changed = BasicChartEditingService.ResizeHoldTail(
                activeSession,
                noteId,
                targetEnd ?? headBeat,
                BasicBeatPlacementPolicy.PreserveAuthoredBeat);
            if (changed)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, targetEnd.HasValue
                    ? AvaloniaLocalizationCatalog.Format("LN 面尾已调整到 {0}", targetEnd.Value)
                    : "LN 已缩成 Tap");
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
        }
    }

    private void CancelHoldTailResize(string status)
    {
        if (!resizingHoldTail) return;
        ClearHoldTailResizeState();
        ReleaseInteractionCapture();
        Cursor = ArrowCursor;
        StatusChanged?.Invoke(this, status);
        InvalidateVisual();
    }

    private void ClearHoldTailResizeState()
    {
        resizingHoldTail = false;
        resizingHoldId = Guid.Empty;
        resizingHoldLane = 0;
        resizingHoldGroup = 0;
        resizingHoldHead = BeatPosition.Zero;
        resizingHoldOriginalEnd = null;
        resizingHoldCurrentEnd = null;
        resizingHoldStartChangeSerial = 0;
    }

    private void UpdateMovePreview(Point point)
    {
        if (session == null || !dragging) return;
        if (TimelineNoteMovePreview.IsInterrupted(noteMoveStartChangeSerial, session.ChangeSerial))
        {
            CancelNoteMove("Note 移动已按房间最新状态重新同步");
            return;
        }

        var geometry = GetGeometry(session.Document.KeyCount);
        var requestedLaneDelta = (int)Math.Round(
            (point.X - dragStartPoint.X) / geometry.LaneWidth,
            MidpointRounding.AwayFromZero);
        var requestedBeatDelta = PointerToRawNoteBeat(point.Y, geometry) -
                                 noteMovePointerStartBeat;
        TimelineNoteMovePreviewState candidate;
        try
        {
            candidate = TimelineNoteMovePreview.Resolve(
                noteMoveAnchorOrigin,
                noteMoveMinimumOriginBeat,
                noteMoveMinimumLane,
                noteMoveMaximumLane,
                GetWorkspaceColumnRange(),
                session.SnapDivision,
                requestedLaneDelta,
                requestedBeatDelta);
            if (!session.AllowOwnerProtectedEdits && session.OwnerProtectedRegions.Count > 0)
            {
                candidate = TimelineNoteMovePreview.KeepLastLegal(
                    new TimelineNoteMovePreviewState(previewLaneDelta, previewBeatMove),
                    candidate,
                    noteMoveOrigins,
                    session.IntersectsOwnerProtectedRegion,
                    out var accepted);
                if (!accepted)
                {
                    StatusChanged?.Invoke(this, "目标位置位于房主锁定选区，成员不能移动 Note");
                    return;
                }
            }
            // Probe the move against every origin before accepting it. Mixed
            // authored denominators can push the common denominator past the
            // preserved limit, and Render (which re-applies the move per Note)
            // must never be the first place that throws. A rejected candidate
            // keeps the last legal preview, which is also what release commits.
            else if (candidate.BeatMove != previewBeatMove)
            {
                foreach (var origin in noteMoveOrigins)
                    _ = TimelineNoteMovePreview.Apply(origin, candidate);
            }
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, exception.Message);
            return;
        }

        previewLaneDelta = candidate.LaneDelta;
        previewBeatMove = candidate.BeatMove;
        previewBeatDelta = candidate.BeatDelta;
    }

    private bool BeginNoteMove()
    {
        if (session == null) return false;
        ClearNoteMoveState();
        var targets = session.Document.Notes.Where(note =>
                session.Selection.Contains(note.Id) &&
                !hiddenGroups.Contains(note.Group) &&
                (proEditorEnabled || !note.IsDraft) &&
                (session.AllowOwnerProtectedEdits || !session.IsOwnerProtected(note)))
            .ToArray();
        session.Selection.IntersectWith(targets.Select(note => note.Id));
        foreach (var note in targets)
        {
            if (noteMoveOrigins.Count == 0) noteMoveAnchorOrigin = note.Beat;
            noteMoveOrigins.Add(new TimelineNoteMoveOrigin(
                ProEditorWorkspaceGeometry.GetColumn(note),
                note.Beat,
                note.EndBeat));
        }
        if (noteMoveOrigins.Count == 0) return false;

        noteMoveMinimumOriginBeat = noteMoveOrigins.Min(origin => origin.Beat.Value);
        noteMoveMinimumLane = noteMoveOrigins.Min(origin => origin.Lane);
        noteMoveMaximumLane = noteMoveOrigins.Max(origin => origin.Lane);
        noteMoveStartChangeSerial = session.ChangeSerial;
        noteMovePointerStartBeat = PointerToRawNoteBeat(
            dragStartPoint.Y,
            GetGeometry(session.Document.KeyCount));
        previewBeatMove = new RelativeBeatMove(0, Math.Clamp(session.SnapDivision, 1, 1920));
        return true;
    }

    private void CancelNoteMove(string status)
    {
        if (!dragging) return;
        ClearNoteMoveState();
        ReleaseInteractionCapture();
        StatusChanged?.Invoke(this, status);
        InvalidateVisual();
    }

    private void ClearNoteMoveState()
    {
        dragging = false;
        previewLaneDelta = 0;
        previewBeatDelta = 0;
        previewBeatMove = default;
        noteMoveAnchorOrigin = BeatPosition.Zero;
        noteMoveMinimumOriginBeat = 0;
        noteMoveMinimumLane = 0;
        noteMoveMaximumLane = 0;
        noteMoveStartChangeSerial = 0;
        noteMovePointerStartBeat = 0;
        noteMoveOrigins.Clear();
    }

    private void ResetPointerInteraction()
    {
        oobPlacing = false;
        oobTrackDragging = false;
        sdvxDragPlacing = false;
        sdvxExtendArcId = null;
        sdvxMoveArcId = null;
        sdvxMoveArcNote = null;
        interactionButton = default;
        touchBlankGesturePending = false;
        touchBlankGestureLane = NoWorkspaceColumn;
        touchBlankGestureStartedAt = 0;
        workspacePanning = false;
        horizontalPanOnly = false;
        verticalPanOnly = false;
        ClearNoteMoveState();
        ClearHoldTailResizeState();
        edgeScrollTimer.Stop();
        lastEdgeScrollTick = 0;
        ClearTimingMoveState();
        marqueeSelecting = false;
        marqueeRect = default;
        marqueeStartBeat = 0;
        marqueeBaseSelection.Clear();
        marqueeNextSelection.Clear();
        marqueeBaseTimingSelection.Clear();
        marqueeNextTimingSelection.Clear();
        vsmMarqueeBaseKeys.Clear();
        vsmMarqueeNextKeys.Clear();
        marqueeCandidates.Clear();
        placingNote = false;
        placementLane = NoWorkspaceColumn;
        placementStartBeat = BeatPosition.Zero;
        placementCurrentBeat = BeatPosition.Zero;
        erasingStroke = false;
        eraseStrokeChanged = false;
        eraseLockedStatusShown = false;
        eraseStartChangeSerial = 0;
        erasedNoteIds.Clear();
        eraseSegmentNoteIds.Clear();
        erasedTimingIds.Clear();
        eraseSegmentTimingIds.Clear();
        eraseTimingLabels.Clear();
    }

    private static bool IsExpectedEditException(Exception exception) =>
        exception is InvalidOperationException or ArgumentException or ArithmeticException;

    private static string ToolDisplayName(TimelineTool value) => value switch
    {
        TimelineTool.Select => "选择",
        TimelineTool.Tap => "Tap",
        TimelineTool.Hold => "Hold",
        TimelineTool.Erase => "擦除",
        TimelineTool.RmFlickLeft => "RM 左 Flick",
        TimelineTool.RmFlickRight => "RM 右 Flick",
        TimelineTool.RmSlide => "RM 折线滑条",
        _ => value.ToString()
    };

    private void DrawAudioBackground(DrawingContext context, TimelineGeometry geometry)
    {
        if ((!backgroundWaveformVisible && !backgroundSpectrogramVisible) ||
            audioVisualization == null || audioVisualizationTimingMap == null) return;
        EnsureAudioScene(geometry);
        var scene = audioScene;
        if (scene == null) return;

        var trackBounds = new Rect(
            geometry.TrackLeft,
            0,
            Math.Max(0, geometry.TrackRight - geometry.TrackLeft),
            Bounds.Height);
        if (trackBounds.Width <= 0 || trackBounds.Height <= 0) return;
        using (context.PushClip(trackBounds))
        {
            var (scale, offset) = TimelineRetainedAudioScenePolicy.SceneToView(
                scene,
                CurrentBeat,
                EffectivePixelsPerBeat,
                geometry.JudgementY,
                Bounds.Height);
            if (backgroundSpectrogramVisible && audioSpectrogramBitmap != null && scene.Spectrogram != null)
            {
                // With the spectrogram on, a colourful chart image still showed
                // through the track mask and the translucent spectrum blended
                // into it. A dark backing plate, deeper the stronger the
                // spectrogram is set, gives it a clean surface to read on.
                using (context.PushOpacity(BackgroundSpectrogramBackplateOpacity(spectrogramStrength)))
                    context.FillRectangle(Brushes.Black, trackBounds);
                using (context.PushOpacity(spectrogramStrength))
                {
                    context.DrawImage(
                        audioSpectrogramBitmap,
                        new Rect(
                            geometry.TrackLeft,
                            scene.TopY * scale + offset,
                            trackBounds.Width,
                            scene.Spectrogram.Height * scene.RowPixels * scale));
                }
            }

            if (backgroundWaveformVisible && scene.WaveformPeaks != null &&
                EnsureBackgroundWaveformGeometry(
                        scene,
                        (geometry.TrackLeft + geometry.TrackRight) / 2,
                        Math.Max(2, trackBounds.Width * .48)) is { } waveform)
            {
                // Only the vertical axis is transformed, so the contour keeps
                // its 1 px width on the near-vertical edges that carry onsets.
                using (context.PushTransform(new Matrix(1, 0, 0, scale, 0, offset)))
                    context.DrawGeometry(BackgroundWaveformFillBrush, BackgroundWaveformOutlinePen, waveform);
            }
        }
    }

    internal static double BackgroundSpectrogramBackplateOpacity(double strength) =>
        Math.Clamp(strength, 0, 1) * .6;

    /// <summary>
    /// Builds the background waveform once per scene and track width as a
    /// closed envelope in scene coordinates, instead of issuing one line per
    /// visible row on every frame.
    /// </summary>
    private StreamGeometry? EnsureBackgroundWaveformGeometry(
        TimelineAudioBackgroundScene scene,
        double center,
        double maximumHalfWidth)
    {
        if (ReferenceEquals(audioWaveformGeometryScene, scene) &&
            Math.Abs(audioWaveformGeometryCenter - center) < .25 &&
            Math.Abs(audioWaveformGeometryHalfWidth - maximumHalfWidth) < .25)
            return audioWaveformGeometry;
        audioWaveformGeometryScene = scene;
        audioWaveformGeometryCenter = center;
        audioWaveformGeometryHalfWidth = maximumHalfWidth;
        audioWaveformGeometry = null;
        if (scene.WaveformPeaks is not { Length: > 0 } peaks) return null;

        var result = new StreamGeometry();
        using (var envelope = result.Open())
        {
            double RowY(int row) => scene.TopY + (row + .5) * scene.RowPixels;
            double HalfWidth(int row) => peaks[row] <= .002f ? 0 : peaks[row] * maximumHalfWidth;
            envelope.BeginFigure(new Point(center - HalfWidth(0), RowY(0)), isFilled: true);
            for (var row = 1; row < peaks.Length; row++)
                envelope.LineTo(new Point(center - HalfWidth(row), RowY(row)));
            for (var row = peaks.Length - 1; row >= 0; row--)
                envelope.LineTo(new Point(center + HalfWidth(row), RowY(row)));
            envelope.EndFigure(isClosed: true);
        }
        audioWaveformGeometry = result;
        return result;
    }

    private (Rect Confirm, Rect Cancel) RecordingOverlayButtons()
    {
        var width = Math.Max(1, Bounds.Width);
        // Below the host's playback-time badge (which sits at the top center),
        // otherwise the confirm label gets covered by that badge.
        var confirm = new Rect(Math.Max(8, width / 2.0 - 128), 46, 150, 30);
        var cancel = new Rect(confirm.Right + 8, 46, 86, 30);
        return (confirm, cancel);
    }

    private void DrawRecordingRangeOverlay(DrawingContext context, TimelineGeometry geometry)
    {
        if (!recordingRangeSelecting) return;
        var bounds = new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height));
        var dim = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        if (RecordingRegion is not { } region || region.Width < 1 || region.Height < 1)
        {
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(100, 0, 0, 0)), bounds);
            var hint = new FormattedText(
                "录制区域（截屏式）：按住拖动框选画面（可包含轨道及其左右/上下周边） · Enter 确认 · Esc 取消",
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 12,
                new SolidColorBrush(Color.Parse("#E8F6FF")));
            var hintRect = new Rect((bounds.Width - hint.Width - 24) / 2, Math.Max(12, geometry.JudgementY - 70), hint.Width + 24, 28);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(225, 18, 24, 28)), hintRect, 5);
            context.DrawText(hint, new Point(hintRect.X + 12, hintRect.Y + 5));
            return;
        }
        region = region.Intersect(bounds);
        if (region.Width < 1 || region.Height < 1) return;
        // Dim everything outside the selected screenshot region (four rects).
        context.FillRectangle(dim, new Rect(0, 0, bounds.Width, region.Top));
        context.FillRectangle(dim, new Rect(0, region.Bottom, bounds.Width, Math.Max(0, bounds.Height - region.Bottom)));
        context.FillRectangle(dim, new Rect(0, region.Top, region.Left, region.Height));
        context.FillRectangle(dim, new Rect(region.Right, region.Top, Math.Max(0, bounds.Width - region.Right), region.Height));
        var borderPen = new Pen(new SolidColorBrush(Color.Parse("#79F0FF")), 1.8, new DashStyle([7, 4], 0));
        context.DrawRectangle(null, borderPen, region);
        var handlePen = new Pen(new SolidColorBrush(Color.Parse("#E8FBFF")), 2.0);
        const double handle = 7;
        foreach (var corner in new[] { region.TopLeft, region.TopRight, region.BottomLeft, region.BottomRight })
        {
            context.DrawLine(handlePen, corner, corner + new Vector(handle, 0));
            context.DrawLine(handlePen, corner, corner + new Vector(0, handle));
            context.DrawLine(handlePen, corner, corner + new Vector(-handle, 0));
            context.DrawLine(handlePen, corner, corner + new Vector(0, -handle));
        }
        var mappedStart = Math.Max(0, BeatAtY(region.Bottom, geometry));
        var mappedEnd = Math.Max(mappedStart, BeatAtY(region.Top, geometry));
        var startBeat = recordingStartBeatOverride ?? mappedStart;
        var endBeat = recordingEndBeatOverride ?? mappedEnd;
        var pickHint = recordingStartBeatOverride == null && recordingEndBeatOverride == null
            ? "单击时间轴两次取红线作起/止拍"
            : recordingEndBeatOverride == null
                ? $"起点={VividBeatPoint.FormatDisplay(startBeat)}（再单击取终点拍）"
                : $"红线起止={VividBeatPoint.FormatDisplay(startBeat)}→{VividBeatPoint.FormatDisplay(endBeat)}";
        var labelText = $"录制区域 {region.Width:0}×{region.Height:0} px · {VividBeatPoint.FormatDisplay(startBeat)} → {VividBeatPoint.FormatDisplay(endBeat)}（{endBeat - startBeat:0.###} 拍）· {pickHint} · 拖动重选 · Enter 确认 · Esc 取消";
        var label = new FormattedText(labelText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 11, new SolidColorBrush(Color.Parse("#E8F6FF")));
        var labelWidth = Math.Min(bounds.Width - 16, label.Width + 16);
        var labelX = Math.Clamp(region.Left, 8, Math.Max(8, bounds.Width - labelWidth - 8));
        var labelY = region.Top >= 36 ? region.Top - 30 : Math.Min(bounds.Height - 30, region.Bottom + 6);
        var labelRect = new Rect(labelX, Math.Max(4, labelY), labelWidth, 24);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(225, 18, 24, 28)), labelRect, 4);
        using (context.PushClip(labelRect))
            context.DrawText(label, new Point(labelRect.X + 8, labelRect.Y + 4));
        // Always-visible clickable confirm/cancel bar: releasing the mouse after a
        // drag no longer looks like "nothing happened" while waiting for Enter.
        var (confirmRect, cancelRect) = RecordingOverlayButtons();
        context.FillRectangle(new SolidColorBrush(Color.Parse("#79B8BD")), confirmRect, 5);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(235, 30, 38, 42)), cancelRect, 5);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#79B8BD")), 1.2), cancelRect, 5, 5);
        var confirmText = new FormattedText("确认录制 (Enter)", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI", FontStyle.Normal, FontWeight.SemiBold), 11.5,
            new SolidColorBrush(Color.Parse("#101315")));
        var cancelText = new FormattedText("取消 (Esc)", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 11, new SolidColorBrush(Color.Parse("#E8F6FF")));
        context.DrawText(confirmText, new Point(confirmRect.X + (confirmRect.Width - confirmText.Width) / 2, confirmRect.Y + 6));
        context.DrawText(cancelText, new Point(cancelRect.X + (cancelRect.Width - cancelText.Width) / 2, cancelRect.Y + 6));
    }

    private void DrawChartBackground(DrawingContext context)
    {
        // Editor background layer: looping video/GIF follows the chart playhead
        // clock (CurrentBeat → TimingMap ms). Pausing the chart freezes the frame;
        // there is no independent wall clock that could keep playing or speed up.
        var chartMs = Math.Max(0, CurrentBeat) * 500.0;
        try
        {
            var map = editorBackgroundTimingMap ?? (session != null ? new TimingMap(session.Document.Timing) : null);
            if (map != null) chartMs = map.BeatToMilliseconds(BeatPosition.FromDouble(CurrentBeat));
        }
        catch { }
        editorBackgroundPlayer.SetChartTimeMs(chartMs);
        var mediaBitmap = editorBackgroundPlayer.CurrentFrame();
        var usingMedia = mediaBitmap != null;
        var image = mediaBitmap ?? chartBackgroundImage;
        if (image == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var sourceSize = image.Size;
        var scale = Math.Max(
            Bounds.Width / Math.Max(1, sourceSize.Width),
            Bounds.Height / Math.Max(1, sourceSize.Height));
        var width = sourceSize.Width * scale;
        var height = sourceSize.Height * scale;
        var destination = new Rect(
            (Bounds.Width - width) / 2,
            (Bounds.Height - height) / 2,
            width,
            height);
        var mediaOpacity = usingMedia ? Math.Clamp(editorBackgroundPlayer.OpacityPercent, 0, 100) / 100.0 : 1.0;
        if (backgroundOpacity * mediaOpacity <= 0.001) return;
        using (context.PushOpacity(backgroundOpacity * mediaOpacity))
        {
            context.DrawImage(image, destination);
            if (usingMedia)
            {
                // Brightness: <100 darkens with black, >100 lifts with white.
                var brightness = Math.Clamp(editorBackgroundPlayer.BrightnessPercent, 0, 200);
                if (brightness < 100)
                {
                    var alpha = (byte)Math.Clamp((int)Math.Round((100 - brightness) / 100.0 * 255), 0, 255);
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)), destination);
                }
                else if (brightness > 100)
                {
                    var alpha = (byte)Math.Clamp((int)Math.Round((brightness - 100) / 100.0 * 200), 0, 200);
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)), destination);
                }
                // Tint overlay with adjustable percentage.
                var tintPercent = Math.Clamp(editorBackgroundPlayer.TintPercent, 0, 100);
                if (tintPercent > 0 && VividNoteVisuals.ParseColor(editorBackgroundPlayer.TintColor) is { } tint)
                {
                    var alpha = (byte)Math.Clamp((int)Math.Round(tintPercent / 100.0 * 255), 0, 255);
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B)), destination);
                }
            }
        }
    }

    private void EnsureAudioScene(TimelineGeometry geometry)
    {
        if (Bounds.Height <= 1 || audioVisualization == null || audioVisualizationTimingMap == null) return;
        var reusable = audioScene != null &&
                       ReferenceEquals(audioSceneSource, audioVisualization) &&
                       ReferenceEquals(audioSceneMap, audioVisualizationTimingMap) &&
                       Math.Abs(audioSceneScale - EffectivePixelsPerBeat) < .001 &&
                       Math.Abs(audioSceneHeight - Bounds.Height) < .5 &&
                       // Moving the judgement line in the view settings keeps the
                       // height, so the scene has to be rebuilt for the new line.
                       (!double.IsFinite(audioScene.JudgementY) ||
                        Math.Abs(audioScene.JudgementY - geometry.JudgementY) < .5) &&
                       (!backgroundSpectrogramVisible ||
                        Math.Abs(audioSceneDetail - spectrogramDetail) < 1e-6) &&
                       audioSceneWaveformVisible == backgroundWaveformVisible &&
                       audioSceneSpectrogramVisible == backgroundSpectrogramVisible &&
                       Math.Abs(CurrentBeat - audioScene.SceneBeat) * EffectivePixelsPerBeat <= Bounds.Height * .65;
        if (reusable) return;
        // Only keep waiting for a pending build that was started for the
        // current zoom and judgement line; one queued before a zoom step would
        // otherwise land already stale and cost a second full round.
        if (audioSceneBuildPending &&
            Math.Abs(audioSceneBuildScale - EffectivePixelsPerBeat) < .001 &&
            Math.Abs(audioSceneBuildJudgementY - geometry.JudgementY) < .5 &&
            Math.Abs(audioSceneBuildDetail - spectrogramDetail) < 1e-6 &&
            Math.Abs(CurrentBeat - audioSceneBuildBeat) * EffectivePixelsPerBeat <= Bounds.Height * .65) return;
        QueueAudioScene(geometry);
    }

    private void QueueAudioScene(TimelineGeometry geometry)
    {
        if (audioVisualization == null || audioVisualizationTimingMap == null) return;
        CancelAudioSceneBuild();
        var source = audioVisualization;
        var map = audioVisualizationTimingMap;
        var waveformVisible = backgroundWaveformVisible;
        var spectrogramVisible = backgroundSpectrogramVisible;
        var sceneBeat = CurrentBeat;
        var scale = EffectivePixelsPerBeat;
        var height = Bounds.Height;
        var judgementY = geometry.JudgementY;
        var version = ++audioSceneBuildVersion;
        var cancellation = audioSceneCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        audioSceneBuildPending = true;
        audioSceneBuildBeat = sceneBeat;
        audioSceneBuildScale = scale;
        audioSceneBuildJudgementY = judgementY;
        var detail = spectrogramDetail;
        audioSceneBuildDetail = detail;
        _ = Task.Run(
                () => TimelineAudioBackgroundSceneBuilder.Build(
                    source,
                    map,
                    sceneBeat,
                    scale,
                    judgementY,
                    height,
                    waveformVisible,
                    spectrogramVisible,
                    token,
                    detail),
                token)
            .ContinueWith(task => Dispatcher.UIThread.Post(() =>
            {
                var completedScene = task.Status == TaskStatus.RanToCompletion
                    ? task.Result
                    : null;
                if (task.IsFaulted) _ = task.Exception;
                try
                {
                    if (version != audioSceneBuildVersion) return;
                    audioSceneBuildPending = false;
                    if (ReferenceEquals(audioSceneCancellation, cancellation))
                    {
                        audioSceneCancellation.Dispose();
                        audioSceneCancellation = null;
                    }
                    if (token.IsCancellationRequested || task.IsCanceled) return;
                    if (task.IsFaulted) return;
                    if (!ReferenceEquals(source, audioVisualization) ||
                        !ReferenceEquals(map, audioVisualizationTimingMap) ||
                        waveformVisible != backgroundWaveformVisible ||
                        spectrogramVisible != backgroundSpectrogramVisible) return;
                    WriteableBitmap? nextSpectrogramBitmap = null;
                    if (completedScene!.Spectrogram != null)
                    {
                        var reusableBackBitmap = audioSpectrogramBackBitmap;
                        audioSpectrogramBackBitmap = null;
                        nextSpectrogramBitmap = MaterializeSpectrogramBitmap(
                            completedScene.Spectrogram,
                            reusableBackBitmap);
                    }

                    var previousSpectrogramBitmap = audioSpectrogramBitmap;
                    audioScene = completedScene;
                    audioSceneSource = source;
                    audioSceneMap = map;
                    audioSceneScale = scale;
                    audioSceneHeight = height;
                    audioSceneWaveformVisible = waveformVisible;
                    audioSceneSpectrogramVisible = spectrogramVisible;
                    audioSceneDetail = detail;
                    audioSpectrogramBitmap = nextSpectrogramBitmap;
                    if (previousSpectrogramBitmap != null)
                    {
                        if (nextSpectrogramBitmap != null &&
                            previousSpectrogramBitmap.PixelSize == nextSpectrogramBitmap.PixelSize)
                            audioSpectrogramBackBitmap = previousSpectrogramBitmap;
                        else
                            previousSpectrogramBitmap.Dispose();
                    }
                    if (nextSpectrogramBitmap == null)
                    {
                        audioSpectrogramBackBitmap?.Dispose();
                        audioSpectrogramBackBitmap = null;
                    }
                    InvalidateVisual();
                }
                finally
                {
                    completedScene?.Spectrogram?.Dispose();
                }
            }), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static WriteableBitmap MaterializeSpectrogramBitmap(
        TimelineSpectrogramPixels source,
        WriteableBitmap? reusable)
    {
        var expectedSize = new PixelSize(source.Width, source.Height);
        if (reusable != null && reusable.PixelSize != expectedSize)
        {
            reusable.Dispose();
            reusable = null;
        }
        var bitmap = reusable
            ?? new WriteableBitmap(
                expectedSize,
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Unpremul);
        try
        {
            using var buffer = bitmap.Lock();
            var sourceStride = source.Width * 4;
            if (buffer.RowBytes == sourceStride)
                Marshal.Copy(source.BgraPixels, 0, buffer.Address, source.ByteLength);
            else
                for (var row = 0; row < source.Height; row++)
                    Marshal.Copy(
                        source.BgraPixels,
                        row * sourceStride,
                        IntPtr.Add(buffer.Address, row * buffer.RowBytes),
                        sourceStride);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        return bitmap;
    }

    private void CancelAudioSceneBuild()
    {
        audioSceneBuildVersion++;
        audioSceneCancellation?.Cancel();
        audioSceneCancellation?.Dispose();
        audioSceneCancellation = null;
        audioSceneBuildPending = false;
    }

    private void InvalidateAudioScene()
    {
        CancelAudioSceneBuild();
        audioScene = null;
        audioSceneSource = null;
        audioSceneMap = null;
        audioSpectrogramBitmap?.Dispose();
        audioSpectrogramBitmap = null;
        audioSpectrogramBackBitmap?.Dispose();
        audioSpectrogramBackBitmap = null;
    }

    private static bool IsOfficialColumn(int column, int keyCount) => column >= 0 && column < keyCount;

    private (double Left, double Width) OobTrackBounds(VividOobTrack track, TimelineGeometry geometry)
    {
        var keyCount = Math.Max(1, geometry.KeyCount);
        var column = track.ColumnFor(keyCount);
        var quarter = geometry.LaneWidth / 4.0;
        var left = geometry.TrackLeft + column * geometry.LaneWidth +
                   Math.Clamp(track.SubColumn, 0, 3) * quarter;
        var width = Math.Clamp(track.WidthQuarters, 1, 4) * quarter;
        return (left, width);
    }

    private bool TryFindOobTrackAtPoint(TimelineGeometry geometry, VividChartData v, Point point,
        out VividOobTrack? track, out int column)
    {
        track = null;
        column = WorkspaceColumnAtX(point.X, geometry, point.Y);
        if (column == NoWorkspaceColumn || !v.OutOfBoundsPlacementEnabled) return false;
        var keyCount = Math.Max(1, geometry.KeyCount);
        var beat = PointerToNoteBeat(point.Y).Value;
        var x = PerspectiveUnscaleX(point.X, point.Y, geometry);
        foreach (var candidate in v.EffectiveOobTracks())
        {
            if (candidate.ColumnFor(keyCount) != column) continue;
            if (beat < candidate.StartBeat - 1e-6 || beat > candidate.EndBeat + 1e-6) continue;
            var (left, width) = OobTrackBounds(candidate, geometry);
            if (x >= left - 1 && x <= left + width + 1)
            {
                track = candidate;
                return true;
            }
        }
        return false;
    }

    private List<(double Top, double Bottom)> OobGhostRanges(TimelineGeometry geometry, int column, VividChartData v)
    {
        var result = new List<(double, double)>();
        var keyCount = Math.Max(1, geometry.KeyCount);
        foreach (var track in v.EffectiveOobTracks())
        {
            // Position is a single virtual lane position, not a span/count.
            if (column != track.ColumnFor(keyCount)) continue;
            var y1 = YAtBeat(track.StartBeat, geometry);
            var y2 = YAtBeat(track.EndBeat, geometry);
            var top = Math.Max(0, Math.Min(y1, y2));
            var bottom = Math.Min(Bounds.Height, Math.Max(y1, y2));
            if (bottom - top > 1) result.Add((top, bottom));
        }
        return result;
    }

    private bool IsOobNoteVisible(ChartNote note)
    {
        if (note.OverflowColumn == 0) return true;
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { OutOfBoundsPlacementEnabled: true } v }) return false;
        // Pasted/copied OOB background decorations may sit outside the original
        // OOB track segment; keep them visible instead of silently culling them.
        if (note.VividBackground) return true;
        var keyCount = Math.Max(1, session.Document.KeyCount);
        var start = note.Beat.Value;
        var end = note.EndBeat?.Value ?? start;
        foreach (var track in v.EffectiveOobTracks())
        {
            if (note.OverflowColumn == track.ColumnFor(keyCount) &&
                end >= track.StartBeat - 1e-6 && start <= track.EndBeat + 1e-6) return true;
        }
        return false;
    }

    private void FillPerspectiveQuad(
        DrawingContext context,
        IBrush brush,
        double baseLeft,
        double baseRight,
        double top,
        double bottom,
        TimelineGeometry geometry)
    {
        if (bottom <= top) return;
        var topLeft = PerspectiveXFromBase(baseLeft, top, geometry);
        var topRight = PerspectiveXFromBase(baseRight, top, geometry);
        var bottomLeft = PerspectiveXFromBase(baseLeft, bottom, geometry);
        var bottomRight = PerspectiveXFromBase(baseRight, bottom, geometry);
        var polygon = new StreamGeometry();
        using (var g = polygon.Open())
        {
            g.BeginFigure(new Point(topLeft, top), true);
            g.LineTo(new Point(topRight, top));
            g.LineTo(new Point(bottomRight, bottom));
            g.LineTo(new Point(bottomLeft, bottom));
            g.EndFigure(true);
        }
        context.DrawGeometry(brush, null, polygon);
    }

    private void DrawPerspectiveTrackLine(
        DrawingContext context,
        IPen pen,
        double baseX,
        TimelineGeometry geometry)
    {
        context.DrawLine(
            pen,
            new Point(PerspectiveXFromBase(baseX, 0, geometry), 0),
            new Point(PerspectiveXFromBase(baseX, Bounds.Height, geometry), Bounds.Height));
    }

    private void DrawTrackMask(DrawingContext context, TimelineGeometry geometry)
    {
        using (context.PushOpacity(trackOpacity))
        {
            for (var column = geometry.MinimumColumn; column <= geometry.MaximumColumn; column++)
            {
                var left = geometry.TrackLeft + column * geometry.LaneWidth;
                if (IsOfficialColumn(column, geometry.KeyCount))
                {
                    FillPerspectiveQuad(context, TrackMaskBrush, left, left + geometry.LaneWidth, 0, Bounds.Height, geometry);
                }
            }
        }
        if (session?.Document.Vivid is { OutOfBoundsPlacementEnabled: true } v)
        {
            foreach (var track in v.EffectiveOobTracks())
            {
                var y1 = YAtBeat(track.StartBeat, geometry);
                var y2 = YAtBeat(track.EndBeat, geometry);
                var top = Math.Max(0, Math.Min(y1, y2));
                var bottom = Math.Min(Bounds.Height, Math.Max(y1, y2));
                if (bottom - top < 0.5) continue;
                var (left, width) = OobTrackBounds(track, geometry);
                FillPerspectiveQuad(context, TrackMaskBrush, left, left + width, top, bottom, geometry);
            }
        }
    }

    private void DrawLaneLines(DrawingContext context, TimelineGeometry geometry)
    {
        // Only the regular track gets full-height lane lines. Extra virtual
        // columns (when super-out-of-bounds placement is enabled) are drawn
        // exclusively by DrawOobGhostLanes inside the configured beat range;
        // drawing geometry.MinimumColumn..MaximumColumn here made ghost lanes
        // appear above/below their visible time range.
        // The setting hides the vertical separators BETWEEN adjacent tracks
        // (lane boundaries). The outer track border and optional quarter-lane
        // placement guides remain visible.
        if (!hideVerticalGuides)
        {
            for (var column = 0; column < geometry.KeyCount; column++)
            {
                var left = geometry.TrackLeft + column * geometry.LaneWidth;
                DrawPerspectiveTrackLine(context, LaneGridPen, left, geometry);
            }
            DrawPerspectiveTrackLine(context, LaneGridPen, geometry.TrackRight, geometry);
        }
        else
        {
            DrawPerspectiveTrackLine(context, LaneGridPen, geometry.TrackLeft, geometry);
            DrawPerspectiveTrackLine(context, LaneGridPen, geometry.TrackRight, geometry);
        }
        if (subColumnPlacementEnabled && session?.Document.IsVivid4Ksp == true)
        {
            var subPen = new Pen(new SolidColorBrush(Color.FromArgb(85, 180, 210, 220)), 0.7);
            for (var lane = 0; lane < geometry.KeyCount; lane++)
            {
                for (var sub = 1; sub < 4; sub++)
                {
                    var baseX = geometry.TrackLeft + (lane + sub / 4.0) * geometry.LaneWidth;
                    DrawPerspectiveTrackLine(context, subPen, baseX, geometry);
                }
            }
        }
        if (!proEditorEnabled) return;
        DrawPerspectiveTrackLine(context, ActiveBoundaryPen, geometry.TrackLeft, geometry);
        DrawPerspectiveTrackLine(context, ActiveBoundaryPen, geometry.TrackRight, geometry);
    }

    private readonly record struct GridLineSpan(double Left, double Right, double Top, double Bottom);

    /// <summary>
    /// Horizontal grid lines are drawn per valid region only: the regular track
    /// always, plus each user-added OOB lane inside that segment's beat range.
    /// Virtual workspace columns with no segment at this beat get no line.
    /// </summary>
    private List<GridLineSpan> BuildGridLineSpans(TimelineGeometry geometry)
    {
        var spans = new List<GridLineSpan>
        {
            new(geometry.TrackLeft, geometry.TrackRight, 0, Bounds.Height)
        };
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { OutOfBoundsPlacementEnabled: true } v }) return spans;
        var keyCount = Math.Max(1, geometry.KeyCount);
        foreach (var track in v.EffectiveOobTracks())
        {
            var (left, width) = OobTrackBounds(track, geometry);
            var y1 = YAtBeat(track.StartBeat, geometry);
            var y2 = YAtBeat(track.EndBeat, geometry);
            var top = Math.Max(0, Math.Min(y1, y2));
            var bottom = Math.Min(Bounds.Height, Math.Max(y1, y2));
            if (bottom - top < 0.5) continue;
            spans.Add(new GridLineSpan(left, left + width, top, bottom));
        }
        return spans;
    }

    private void DrawGridLineInSpans(
        DrawingContext context,
        IReadOnlyList<GridLineSpan> spans,
        double y,
        IPen pen,
        TimelineGeometry geometry)
    {
        foreach (var span in spans)
        {
            if (y < span.Top - 0.6 || y > span.Bottom + 0.6) continue;
            // Raised-camera perspective narrows the track toward the horizon.
            var left = PerspectiveXFromBase(span.Left, y, geometry);
            var right = PerspectiveXFromBase(span.Right, y, geometry);
            context.DrawLine(pen, new Point(left, y), new Point(right, y));
        }
    }

    /// <summary>Native timing "sign" (bar-line interval in beats) and "showbar" (0 hides).</summary>
    private void DrawEffectBarLines(
        DrawingContext context,
        TimelineGeometry geometry,
        IReadOnlyList<GridLineSpan> spans,
        EditorScrollPreviewMap preview,
        double minimumBeat,
        double maximumBeat)
    {
        var segments = preview.BarSegments;
        if (segments.Count == 0) return;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (!segment.ShowBar) continue;
            var sign = double.IsFinite(segment.Sign) && segment.Sign > 1e-6
                ? Math.Clamp(segment.Sign, 0.02, 1024.0)
                : 4.0;
            var segmentEnd = i + 1 < segments.Count ? segments[i + 1].Beat : double.PositiveInfinity;
            var startFrom = Math.Max(segment.Beat, minimumBeat - sign * 1.01);
            var k = Math.Ceiling((startFrom - segment.Beat) / sign - 1e-9);
            if (k < 0) k = 0;
            for (var beat = segment.Beat + k * sign;
                 beat <= maximumBeat + 1e-6 && beat < segmentEnd - 1e-9;
                 beat += sign)
            {
                if (beat < minimumBeat - 1e-6) continue;
                var y = YAtBeat(beat, geometry);
                DrawGridLineInSpans(context, spans, y, barGridPen, geometry);
            }
        }
    }

    private void DrawGrid(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null) return;
        var minimumBeat = Math.Max(0, BeatAtY(Bounds.Height, geometry));
        var maximumBeat = Math.Max(minimumBeat, BeatAtY(0, geometry));
        if (!double.IsFinite(minimumBeat) || !double.IsFinite(maximumBeat)) return;
        var division = Math.Clamp(session.SnapDivision, 1, 1920);
        DrawMeasureNumberRail(context, geometry);
        var gridSpans = BuildGridLineSpans(geometry);
        var preview = EditorPreviewOrNull();
        var barEffects = preview is { HasBarEffects: true };
        if (TimelineSubdivisionCheckPalette.IsUnsnap(division))
        {
            if (barEffects)
            {
                DrawEffectBarLines(context, geometry, gridSpans, preview!, minimumBeat, maximumBeat);
                return;
            }
            // 1440 lines per beat is a solid wash of pixel noise at any zoom the
            // timeline allows, and the point of Un-snap is that there is nothing
            // on screen to snap to. Draw measure lines only, on the same
            // four-beat spacing ResolveGridLineKind reserves for Bar, so the
            // measure numbering still lines up with every other subdivision.
            const int beatsPerBar = 4;
            var firstBar = Math.Max(0, (long)Math.Floor(minimumBeat / beatsPerBar));
            var lastBar = (long)Math.Ceiling(maximumBeat / beatsPerBar);
            for (var bar = firstBar; bar <= lastBar; bar++)
            {
                var y = YAtBeat(bar * (double)beatsPerBar, geometry);
                DrawGridLineInSpans(context, gridSpans, y, barGridPen, geometry);
                DrawMeasureNumber(
                    context,
                    geometry,
                    y,
                    (int)Math.Clamp(bar * beatsPerBar + 1, 1, int.MaxValue - 1L));
            }
            return;
        }
        // Step numbers are absolute grid indices. Computing them in long and
        // capping below int.MaxValue keeps a far-away viewport from overflowing
        // the conversion (or wrapping the loop counter), and every drawn step
        // still fits the int-based grid policy's own arithmetic.
        const double maximumGridStep = int.MaxValue - 1;
        var firstStep = (long)Math.Clamp(Math.Floor(minimumBeat * division), 0, maximumGridStep);
        var lastStep = (long)Math.Clamp(Math.Ceiling(maximumBeat * division), 0, maximumGridStep);
        var minimumPixelSpacing = EffectivePixelsPerBeat / division;
        var stride = Math.Max(1, (int)Math.Ceiling(5 / Math.Max(.001, minimumPixelSpacing)));
        for (var absoluteStep = firstStep; absoluteStep <= lastStep; absoluteStep++)
        {
            var step = (int)absoluteStep;
            var kind =
                WindowsTimelineVisualParityPolicy.ResolveGridLineKind(division, step);
            // Thin only irregular subdivisions, keyed on the absolute step so the
            // surviving lines stay attached to the chart while scrolling. Keying on
            // the viewport's first row made the kept set shift (flicker) every time
            // that row changed, and could drop half/quarter lines of the hierarchy.
            if (kind == WindowsTimelineGridLineKind.Irregular && step % stride != 0) continue;
            var beat = (double)step / division;
            var y = YAtBeat(beat, geometry);
            if (!(kind == WindowsTimelineGridLineKind.Bar && barEffects))
            {
                DrawGridLineInSpans(
                    context,
                    gridSpans,
                    y,
                    kind == WindowsTimelineGridLineKind.Bar
                        ? barGridPen
                        : subdivisionGridPens[kind],
                    geometry);
            }
            var measureNumber =
                WindowsTimelineVisualParityPolicy.ResolveMeasureNumber(division, step);
            if (measureNumber.HasValue)
                DrawMeasureNumber(context, geometry, y, measureNumber.Value);
        }
        if (barEffects)
            DrawEffectBarLines(context, geometry, gridSpans, preview!, minimumBeat, maximumBeat);
    }

    private void DrawMeasureNumberRail(
        DrawingContext context,
        TimelineGeometry geometry)
    {
        if (!ShowMeasureNumberRail) return;
        var right = Math.Clamp(geometry.TrackLeft, 0, Bounds.Width);
        var left = Math.Max(0, right - MeasureNumberRailWidth);
        if (right - left < 8) return;
        context.FillRectangle(
            MeasureNumberRailBrush,
            new Rect(left, 0, right - left, Bounds.Height));
        context.DrawLine(
            MeasureNumberRailPen,
            new Point(right - .5, 0),
            new Point(right - .5, Bounds.Height));
    }

    private void DrawMeasureNumber(
        DrawingContext context,
        TimelineGeometry geometry,
        double lineY,
        int measureNumber)
    {
        if (!ShowMeasureNumberRail) return;
        var text = GetMeasureNumberText(measureNumber);
        if (lineY < 0 || lineY - text.WidthIncludingTrailingWhitespace > Bounds.Height)
            return;
        var railRight = Math.Clamp(geometry.TrackLeft, 0, Bounds.Width);
        var textX = Math.Max(
            1,
            railRight - text.Height - MeasureNumberRailPadding);
        var transform =
            Matrix.CreateRotation(-Math.PI / 2) *
            Matrix.CreateTranslation(
                textX,
                lineY - MeasureNumberRailPadding);
        using (context.PushTransform(transform))
            context.DrawText(text, default);
    }

    private FormattedText GetMeasureNumberText(int measureNumber)
    {
        if (measureNumberTextCache.TryGetValue(measureNumber, out var formatted))
            return formatted;
        if (measureNumberTextCache.Count >= 4096) measureNumberTextCache.Clear();
        formatted = new FormattedText(
            measureNumber.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold),
            11,
            MeasureNumberTextBrush);
        measureNumberTextCache[measureNumber] = formatted;
        return formatted;
    }

    // ---------------- MalodyV Slide Free RM rendering (native timeline) ----------------
    //
    // rm_slide_editor.lua draws a slide as vertical "notebody" columns at the
    // current x plus horizontal "notefbody" connector bands at each waypoint
    // beat, so the polyline is always horizontal/vertical (never a diagonal
    // stroke). A horizontal step at the head beat gives the head a direction;
    // a horizontal last step gives the tail a tailsr/tailsl arrow direction.

    private static double RmXToPixel(int rmX, TimelineGeometry geometry) =>
        geometry.TrackLeft + ((rmX + 0.5) / 256.0) * geometry.OfficialTrackWidth;

    private void DrawRmNote(
        DrawingContext context,
        TimelineGeometry geometry,
        ChartNote note,
        bool isSelected,
        bool isValidationIssue)
    {
        if (session == null) return;
        var keyCount = session.Document.KeyCount;
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var headBeat = note.Beat;
        var headX = note.EffectiveRmX(keyCount);
        var points = new List<(BeatPosition Beat, int X)>();
        if (note.RmSlidePoints is { Count: > 0 } slidePoints)
        {
            foreach (var point in slidePoints)
                points.Add((RmBeatBridge.ToBeatPosition(point.Beat), point.X));
        }

        if (dragging && isSelected)
        {
            try
            {
                headBeat = BasicChartEditingService.ApplyRelativeMove(note.Beat, previewBeatMove);
                var targetLane = Math.Clamp(note.Lane + previewLaneDelta, 0, Math.Max(0, keyCount - 1));
                var previewX = RmFreeRules.XForLane(keyCount, targetLane);
                var deltaX = previewX - headX;
                headX = previewX;
                for (var i = 0; i < points.Count; i++)
                {
                    var movedBeat = BasicChartEditingService.ApplyRelativeMove(points[i].Beat, previewBeatMove);
                    points[i] = (movedBeat, RmFreeRules.ClampSlideX(points[i].X + deltaX, true));
                }
            }
            catch (Exception exception) when (IsExpectedEditException(exception))
            {
                return;
            }
        }

        // Tap / Flick keep the normal note-anchor position; only the slide path
        // itself uses RmSlideYAtBeat (thin look sits exactly on the beat line).
        var headY = NoteYAtBeat(headBeat, geometry);
        var kind = note.RmKind ?? RmNoteKind.Tap;
        switch (kind)
        {
            case RmNoteKind.Slide:
                DrawRmSlidePath(context, geometry, headBeat, headX, points, isSelected, 1, draft: false,
                    colorHex: note.RmSlideColor);
                if (isSelected && !dragging && points.Count > 0)
                    DrawRmSlideWaypointHandles(context, geometry, note.Id, headX, points, rmSlideThinStyle,
                        ResolveRmSlideAccent(note.RmSlideColor));
                break;
            case RmNoteKind.FlickLeft:
            case RmNoteKind.FlickRight:
                DrawRmFlickNote(
                    context,
                    RmXToPixel(headX, geometry),
                    headY,
                    width,
                    geometry.LaneWidth,
                    kind == RmNoteKind.FlickRight,
                    note.RmFlickUnits,
                    isSelected,
                    isValidationIssue);
                break;
            default:
                var tapRect = new Rect(RmXToPixel(headX, geometry) - width / 2, headY - noteHeight / 2, width, noteHeight);
                DrawTapNote(context, tapRect);
                if (isSelected || isValidationIssue)
                    DrawNoteStateOutline(context, tapRect, isValidationIssue);
                break;
        }

        var headPixelX = RmXToPixel(headX, geometry);
        if (groupVisuals.ShowGroupNumbers && note.Group is >= 1 and <= ushort.MaxValue)
            DrawGroupBadge(context, note.Group, headPixelX, headY);
        if (WindowsOnlineCreatorMarkerPolicy.ShouldDraw(isPlaybackActive, note.OnlineCreatorUserId))
            DrawCreatorMarker(
                context,
                note.OnlineCreatorUserId,
                headPixelX - width / 2 - 6,
                headY,
                WindowsOnlineCreatorMarkerPolicy.NoteMarkerSize(noteHeight));
        noteAccent = null;
    }

    private void DrawRmSlidePath(
        DrawingContext context,
        TimelineGeometry geometry,
        BeatPosition headBeat,
        int headX,
        IReadOnlyList<(BeatPosition Beat, int X)> waypoints,
        bool selected,
        double opacity,
        bool draft,
        string? colorHex = null)
    {
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        // 0.2.7: 细线外观（更细、方形）默认关闭；开着时色带与箭头整体收细。
        var thin = rmSlideThinStyle;
        var accent = ResolveRmSlideAccent(colorHex);
        var ribbonThickness = thin ? Math.Max(2.6, width * 0.13) : Math.Max(6, width * 0.30);
        var effectiveOpacity = Math.Clamp(opacity, 0, 1) * (draft ? 0.78 : 1);
        using (context.PushOpacity(effectiveOpacity))
        {
            var centerLine = BuildRmSlideGeometry(headBeat, headX, waypoints, geometry);
            DrawRmRibbon(context, centerLine, ribbonThickness, selected, draft, thin, accent);

            // Pass 1: directions and the two terminal horizontal segments.
            var prevBeat = headBeat;
            var prevX = headX;
            var lastStepHorizontal = false;
            int? headDirection = null;
            var headOtherX = headX;
            var tailDirection = 0;
            var tailOtherX = prevX;
            var firstStep = true;
            foreach (var rawPoint in waypoints)
            {
                var currentBeat = rawPoint.Beat;
                var currentX = RmFreeRules.ClampSlideX(rawPoint.X, true);
                if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
                if (currentBeat.CompareTo(prevBeat) > 0)
                {
                    lastStepHorizontal = false;
                    tailDirection = 0;
                }
                if (firstStep && currentBeat.CompareTo(headBeat) == 0 && currentX != headX)
                {
                    headDirection = Math.Sign(currentX - headX);
                    headOtherX = currentX;
                }
                firstStep = false;
                if (currentX != prevX)
                {
                    lastStepHorizontal = true;
                    tailDirection = Math.Sign(currentX - prevX);
                    tailOtherX = prevX;
                }
                prevBeat = currentBeat;
                prevX = currentX;
            }

            // End tinting is painted ON the ribbon itself (no floating bubble):
            // a soft gradient from pink-purple/blue at the head or tail fades
            // back into green along the terminal horizontal segment.
            // 分组颜色的折线整条同色，不再叠加默认绿色的头尾渐变。
            if (accent == null && headDirection is { } headSign and not 0)
                DrawRmDirectionTint(context, RmXToPixel(headX, geometry), RmXToPixel(headOtherX, geometry),
                    RmSlideYAtBeat(headBeat, geometry), ribbonThickness, headSign, draft);
            if (accent == null && lastStepHorizontal && tailDirection != 0)
                DrawRmDirectionTint(context, RmXToPixel(prevX, geometry), RmXToPixel(tailOtherX, geometry),
                    RmSlideYAtBeat(prevBeat, geometry), ribbonThickness, tailDirection, draft);

            // Pass 2: small direction-coloured arrows at each horizontal step.
            prevBeat = headBeat;
            prevX = headX;
            foreach (var rawPoint in waypoints)
            {
                var currentBeat = rawPoint.Beat;
                var currentX = RmFreeRules.ClampSlideX(rawPoint.X, true);
                if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
                if (currentX != prevX)
                    DrawRmDirectionArrow(context, RmXToPixel(currentX, geometry), RmSlideYAtBeat(currentBeat, geometry),
                        Math.Sign(currentX - prevX), ribbonThickness, draft, thin, accent);
                prevBeat = currentBeat;
                prevX = currentX;
            }
            if (!lastStepHorizontal)
                DrawRmSlideTailCap(context, RmXToPixel(prevX, geometry), RmSlideYAtBeat(prevBeat, geometry),
                    width, selected, draft, thin, accent);
            DrawRmSlideHead(context, RmXToPixel(headX, geometry), RmSlideYAtBeat(headBeat, geometry),
                width, headDirection, selected, draft, thin, accent);
        }
    }

    /// <summary>
    /// Soft direction-coloured fade drawn along a terminal horizontal segment:
    /// three nested low-alpha capsules, strongest at the endpoint and fading
    /// toward the segment interior. Right = pale pink-purple, left = pale blue.
    /// </summary>
    private static void DrawRmDirectionTint(
        DrawingContext context,
        double anchorX,
        double otherX,
        double y,
        double thickness,
        int travelDirection,
        bool draft)
    {
        var available = Math.Abs(otherX - anchorX);
        if (available < 2) return;
        var right = travelDirection > 0;
        var soft = right ? RmRightTintSoftBrush : RmLeftTintSoftBrush;
        var mid = right ? RmRightTintMidBrush : RmLeftTintMidBrush;
        var strong = right ? RmRightTintStrongBrush : RmLeftTintStrongBrush;
        if (draft)
        {
            context.DrawLine(new Pen(mid, thickness * 0.85, null, PenLineCap.Round, PenLineJoin.Round),
                new Point(anchorX, y), new Point(anchorX + Math.Sign(otherX - anchorX) * Math.Min(26, available), y));
            return;
        }
        var direction = Math.Sign(otherX - anchorX);
        foreach (var (length, brush) in new[]
                 {
                     (Math.Min(44.0, available), soft),
                     (Math.Min(28.0, available), mid),
                     (Math.Min(14.0, available), strong)
                 })
        {
            context.DrawLine(new Pen(brush, thickness, null, PenLineCap.Round, PenLineJoin.Round),
                new Point(anchorX, y), new Point(anchorX + direction * length, y));
        }
    }

    /// <summary>Continuous orthogonal centre line: vertical in time, then horizontal at the waypoint beat.</summary>
    private StreamGeometry BuildRmSlideGeometry(
        BeatPosition headBeat,
        int headX,
        IReadOnlyList<(BeatPosition Beat, int X)> waypoints,
        TimelineGeometry geometry)
    {
        var result = new StreamGeometry();
        using var g = result.Open();
        var prevBeat = headBeat;
        var prevX = headX;
        g.BeginFigure(new Point(RmXToPixel(headX, geometry), RmSlideYAtBeat(headBeat, geometry)), false);
        foreach (var rawPoint in waypoints)
        {
            var currentBeat = rawPoint.Beat;
            if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
            var currentX = Math.Clamp(rawPoint.X, RmFreeRules.MinX, RmFreeRules.MaxX);
            if (currentBeat.CompareTo(prevBeat) > 0)
                g.LineTo(new Point(RmXToPixel(prevX, geometry), RmSlideYAtBeat(currentBeat, geometry)));
            if (currentX != prevX)
                g.LineTo(new Point(RmXToPixel(currentX, geometry), RmSlideYAtBeat(currentBeat, geometry)));
            prevBeat = currentBeat;
            prevX = currentX;
        }
        g.EndFigure(false);
        return result;
    }

    /// <summary>Draws the whole slide as one glass ribbon with round joins, never segmented rectangles.</summary>
    private static void DrawRmRibbon(
        DrawingContext context,
        Geometry centerLine,
        double thickness,
        bool selected,
        bool draft,
        bool thin = false,
        RmSlideAccent? accent = null)
    {
        // Default look: flat pen ends keep the path from bulging into a U-shape
        // under the head/tail plates and round joins keep every corner soft.
        // 细线外观: square caps + mitred (square) corners, a much thinner stroke,
        // so the exact route is easier to read while editing.
        var cap = thin ? PenLineCap.Square : PenLineCap.Flat;
        var join = thin ? PenLineJoin.Miter : PenLineJoin.Round;
        if (selected)
            context.DrawGeometry(null,
                new Pen(new SolidColorBrush(Color.Parse("#78FFE18A")), thickness + (thin ? 2.2 : 3.4), null, cap, join),
                centerLine);
        if (accent != null)
        {
            // 折线分组颜色：边线/色带都换成该折线的颜色（蓝或红），整条折线同色。
            context.DrawGeometry(null,
                new Pen(accent.Edge, thickness + (thin ? 1.2 : 1.9), null, cap, join), centerLine);
            context.DrawGeometry(null,
                draft
                    ? new Pen(accent.DraftBody, thickness, new DashStyle([4, 3], 0), cap, join)
                    : new Pen(accent.Body, thickness, null, cap, join),
                centerLine);
            return;
        }
        context.DrawGeometry(null,
            new Pen(RmRibbonEdgeBrush, thickness + 1.9, null, cap, join), centerLine);
        context.DrawGeometry(null,
            draft
                ? new Pen(RmDraftBodyBrush, thickness, new DashStyle([4, 3], 0), cap, join)
                : new Pen(RmGreenBodyBrush, thickness, null, cap, join),
            centerLine);
    }

    private static void DrawRmDirectionArrow(
        DrawingContext context,
        double endX,
        double y,
        int direction,
        double ribbonThickness,
        bool draft,
        bool thin = false,
        RmSlideAccent? accent = null)
    {
        if (direction == 0) return;
        var right = direction > 0;
        // 细线外观: smaller, squarer arrow head that matches the thin square line.
        var arrowLength = thin ? Math.Max(5.0, ribbonThickness * 2.0) : Math.Max(8, ribbonThickness * 1.05);
        var arrowHalf = thin ? Math.Max(2.6, ribbonThickness * 0.95) : Math.Max(4, ribbonThickness * 0.58);
        var tip = new Point(endX + direction * arrowLength * 0.48, y);
        var baseX = endX - direction * arrowLength * 0.32;
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(new Point(baseX, y - arrowHalf));
            g.LineTo(new Point(baseX, y + arrowHalf));
            g.EndFigure(true);
        }
        if (accent != null)
        {
            context.DrawGeometry(draft ? accent.DraftBody : accent.Arrow, draft ? RmDraftPen : accent.ArrowPen, arrow);
            return;
        }
        context.DrawGeometry(
            draft
                ? (right ? RmRightDraftArrowBrush : RmLeftDraftArrowBrush)
                : (right ? RmRightArrowBrush : RmLeftArrowBrush),
            draft ? RmDraftPen : (right ? RmRightArrowPen : RmLeftArrowPen),
            arrow);
    }

    private static void DrawRmDirectionGlow(
        DrawingContext context,
        double centerX,
        double centerY,
        double radius,
        int direction,
        bool draft)
    {
        var right = direction > 0;
        var outer = right ? RmRightGlowOuterBrush : RmLeftGlowOuterBrush;
        var mid = right ? RmRightGlowMidBrush : RmLeftGlowMidBrush;
        var inner = right ? RmRightGlowInnerBrush : RmLeftGlowInnerBrush;
        var center = new Point(centerX, centerY);
        if (draft)
        {
            context.DrawEllipse(inner, null, center, radius * 0.72, radius * 0.72);
            return;
        }
        context.DrawEllipse(outer, null, center, radius, radius);
        context.DrawEllipse(mid, null, center, radius * 0.72, radius * 0.72);
        context.DrawEllipse(inner, null, center, radius * 0.46, radius * 0.46);
    }

    private void DrawRmSlideColumn(
        DrawingContext context,
        double centerX,
        double startY,
        double endY,
        double bodyWidth,
        bool selected,
        bool draft)
    {
        var top = Math.Min(startY, endY);
        var height = Math.Max(1, Math.Abs(endY - startY));
        var rect = new Rect(centerX - bodyWidth / 2, top, bodyWidth, height);
        // Soft translucent column: a faint outer glow, a fine green edge and
        // two inset glass edge lines instead of an opaque dark/neon shell.
        context.DrawRectangle(RmGreenOuterBrush, null, rect.Inflate(4), 6, 6);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : RmGreenBodyBrush,
            draft ? RmDraftPen : RmGreenOutlinePen,
            rect,
            3,
            3);
        if (height > 8)
        {
            var inset = Math.Min(bodyWidth * 0.26, 4.0);
            context.DrawLine(RmGreenSoftPen,
                new Point(rect.X + inset, rect.Y + 3), new Point(rect.X + inset, rect.Bottom - 3));
            context.DrawLine(RmGreenSoftPen,
                new Point(rect.Right - inset, rect.Y + 3), new Point(rect.Right - inset, rect.Bottom - 3));
        }
        if (selected)
            context.DrawRectangle(null, RmSelectedOverlayPen, rect.Inflate(3), 5, 5);
    }

    private void DrawRmSlideBand(
        DrawingContext context,
        double y,
        double startX,
        double endX,
        double bandThickness,
        bool selected,
        bool draft)
    {
        var direction = Math.Sign(endX - startX);
        if (direction == 0) return;
        var left = Math.Min(startX, endX);
        var right = Math.Max(startX, endX);
        var rect = new Rect(left, y - bandThickness / 2, right - left, bandThickness);
        context.DrawRectangle(RmGreenOuterBrush, null, rect.Inflate(2.8), 4, 4);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : RmGreenBodyBrush,
            draft ? RmDraftPen : RmGreenOutlinePen,
            rect,
            2.5,
            2.5);
        if (rect.Width > 18)
            context.DrawLine(RmGreenSoftPen,
                new Point(rect.X + 6, y - bandThickness * 0.20),
                new Point(rect.Right - 6, y - bandThickness * 0.20));

        // Directional arrow at the end of every horizontal step. At the head
        // beat this is the head direction; on the last step it is the
        // tailsr/tailsl tail direction.
        var arrowLength = Math.Max(10, noteHeight * 0.72);
        var arrowHalf = Math.Max(6, bandThickness * 0.55);
        var tip = new Point(endX + direction * arrowLength * 0.55, y);
        var baseX = endX - direction * arrowLength * 0.28;
        var arrow = new StreamGeometry();
        using (var g = arrow.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(new Point(baseX, y - arrowHalf));
            g.LineTo(new Point(baseX, y + arrowHalf));
            g.EndFigure(true);
        }
        context.DrawGeometry(
            draft ? RmDraftBodyBrush : RmGreenBodyBrush,
            draft ? RmDraftPen : RmGreenOutlinePen,
            arrow);
        if (selected)
            context.DrawRectangle(null, RmSelectedOverlayPen, rect.Inflate(3), 4, 4);
    }

    private void DrawRmSlideHead(
        DrawingContext context,
        double centerX,
        double centerY,
        double width,
        int? direction,
        bool selected,
        bool draft,
        bool thin = false,
        RmSlideAccent? accent = null)
    {
        // 细线外观: a small square head instead of the big rounded plate.
        var headWidth = thin ? Math.Max(4.5, width * 0.34) : Math.Max(10, width * 0.82);
        var headHeight = thin ? Math.Max(4.5, noteHeight * 0.34) : Math.Max(8, noteHeight * 0.86);
        var corner = thin ? 0 : 3;
        var rect = new Rect(centerX - headWidth / 2, centerY - headHeight / 2, headWidth, headHeight);
        IPen headPen;
        if (draft) headPen = RmDraftPen;
        else if (accent != null) headPen = accent.EdgePen;
        else headPen = new Pen(RmRibbonEdgeBrush, 1.1, null, PenLineCap.Flat, PenLineJoin.Round);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : accent?.Head ?? RmGreenHeadBrush,
            headPen,
            rect,
            corner,
            corner);
        if (direction is { } sign and not 0)
        {
            // Head direction: the first horizontal step starts on the head beat.
            var chevron = new StreamGeometry();
            using (var g = chevron.Open())
            {
                g.BeginFigure(new Point(centerX - sign * 3.4, centerY - headHeight * 0.23), false);
                g.LineTo(new Point(centerX + sign * 3.0, centerY));
                g.LineTo(new Point(centerX - sign * 3.4, centerY + headHeight * 0.23));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, sign > 0 ? RmRightChevronPen : RmLeftChevronPen, chevron);
        }
        if (selected)
            context.DrawRectangle(null, RmSelectedOverlayPen, rect.Inflate(2.6), 4, 4);
    }

    private void DrawRmSlideTailCap(
        DrawingContext context,
        double centerX,
        double centerY,
        double width,
        bool selected,
        bool draft,
        bool thin = false,
        RmSlideAccent? accent = null)
    {
        // 细线外观: a small square tail marker.
        var capWidth = thin ? Math.Max(3.5, width * 0.22) : Math.Max(6, width * 0.48);
        var capHeight = thin ? Math.Max(3.5, noteHeight * 0.22) : Math.Max(4, noteHeight * 0.48);
        var corner = thin ? 0 : 2.5;
        var rect = new Rect(centerX - capWidth / 2, centerY - capHeight / 2, capWidth, capHeight);
        IPen capPen;
        if (draft) capPen = RmDraftPen;
        else if (accent != null) capPen = accent.EdgePen;
        else capPen = new Pen(RmRibbonEdgeBrush, 1.0, null, PenLineCap.Flat, PenLineJoin.Round);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : accent?.Node ?? RmGreenNodeBrush,
            capPen,
            rect,
            corner,
            corner);
        if (selected)
            context.DrawRectangle(null, RmSelectedOverlayPen, rect.Inflate(2.2), 3.5, 3.5);
    }

    private void DrawRmFlickNote(
        DrawingContext context,
        double centerX,
        double centerY,
        double width,
        double laneWidth,
        bool right,
        int flickUnits,
        bool isSelected,
        bool isValidationIssue,
        bool draft = false,
        double opacity = 1)
    {
        if (opacity <= 0) return;
        using (context.PushOpacity(Math.Clamp(opacity, 0, 1)))
        {
            var direction = right ? 1 : -1;
            var length = Math.Clamp(flickUnits, 1, 9) * laneWidth;
            var end = new Point(centerX + direction * length, centerY);
            context.DrawLine(RmFlickArrowPen, new Point(centerX, centerY), end);
            var arrow = new StreamGeometry();
            var arrowLength = Math.Max(8, noteHeight * 0.62);
            using (var g = arrow.Open())
            {
                g.BeginFigure(new Point(end.X + direction * arrowLength, end.Y), true);
                g.LineTo(new Point(end.X, end.Y - noteHeight * 0.46));
                g.LineTo(new Point(end.X, end.Y + noteHeight * 0.46));
                g.EndFigure(true);
            }
            context.DrawGeometry(
                draft ? RmDraftBodyBrush : RmFlickArrowBrush,
                draft ? RmDraftPen : RmFlickOutlinePen,
                arrow);

            var rect = new Rect(centerX - width / 2, centerY - noteHeight / 2, width, noteHeight);
            context.DrawRectangle(RmGreenOuterBrush, null, rect.Inflate(4), 7, 7);
            context.DrawRectangle(
                draft ? RmDraftBodyBrush : RmFlickBrush,
                draft ? RmDraftPen : RmFlickOutlinePen,
                rect,
                3,
                3);
            var chevron = new StreamGeometry();
            using (var g = chevron.Open())
            {
                g.BeginFigure(new Point(centerX - direction * 4, centerY - noteHeight * 0.2), false);
                g.LineTo(new Point(centerX + direction * 3, centerY));
                g.LineTo(new Point(centerX - direction * 4, centerY + noteHeight * 0.2));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, RmFlickArrowPen, chevron);
            if (isSelected || isValidationIssue)
                DrawNoteStateOutline(context, rect, isValidationIssue);
        }
    }

    /// <summary>Glass node handles for a selected polyline; click one and Delete removes that middle node.</summary>
    private void DrawRmSlideWaypointHandles(
        DrawingContext context,
        TimelineGeometry geometry,
        Guid noteId,
        int headX,
        IReadOnlyList<(BeatPosition Beat, int X)> waypoints,
        bool thin = false,
        RmSlideAccent? accent = null)
    {
        for (var index = 0; index < waypoints.Count; index++)
        {
            // A node exists only where the polyline makes a horizontal move;
            // a vertical-only stop (including a plain vertical tail) gets no
            // handle, only the body / tail cap is drawn.
            var previousX = index == 0 ? headX : waypoints[index - 1].X;
            if (waypoints[index].X == previousX) continue;
            var center = new Point(
                RmXToPixel(waypoints[index].X, geometry),
                RmSlideYAtBeat(waypoints[index].Beat, geometry));
            var selected = rmSelectedWaypointNoteId == noteId && rmSelectedWaypointIndex == index;
            var radius = selected ? 6.0 : 4.8;
            var handleFill = selected ? RmGreenHighlightBrush : accent?.HandleFill ?? RmHandleFillBrush;
            var handlePen = accent?.HandlePen ?? RmHandlePen;
            if (thin)
            {
                // 细线外观: square node handles to match the square thin line.
                var rect = new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                if (selected)
                    context.DrawRectangle(null, RmSelectedOverlayPen, rect.Inflate(3.1), 0, 0);
                context.DrawRectangle(handleFill, handlePen, rect, 0, 0);
                if (!selected)
                    context.DrawRectangle(RmGreenHighlightBrush, null,
                        new Rect(center.X - 1.5, center.Y - 1.5, 3, 3), 0, 0);
                continue;
            }
            if (selected)
                context.DrawEllipse(null, RmSelectedOverlayPen, center, radius + 3.1, radius + 3.1);
            context.DrawEllipse(
                handleFill,
                handlePen,
                center,
                radius,
                radius);
            if (!selected)
                context.DrawEllipse(RmGreenHighlightBrush, null, center, 1.5, 1.5);
        }
    }

    /// <summary>Live ghost for the two-click Flick distance/direction gesture.</summary>
    private void DrawRmFlickPending(DrawingContext context, TimelineGeometry geometry)
    {
        if (!rmFlickPending || session == null || !session.Document.IsRmFree) return;
        var keyCount = session.Document.KeyCount;
        var x = RmXToPixel(RmFreeRules.XForLane(keyCount, Math.Clamp(rmFlickAnchorLane, 0, keyCount - 1)), geometry);
        var y = NoteYAtBeat(rmFlickAnchorBeat, geometry);
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        DrawRmFlickNote(
            context,
            x,
            y,
            width,
            geometry.LaneWidth,
            rmFlickPendingRight,
            rmFlickPendingUnits,
            isSelected: false,
            isValidationIssue: false,
            draft: true,
            opacity: 0.95);
        // Anchor ring makes the chosen beat/lane obvious while the arrow is
        // following the pointer or the keyboard-adjusted distance.
        context.DrawEllipse(null, RmFlickOutlinePen, new Point(x, y), 4.2, 4.2);
    }

    private void DrawRmSlideDraft(DrawingContext context, TimelineGeometry geometry)
    {
        if (!rmSlideDrafting || session == null || !session.Document.IsRmFree) return;
        var keyCount = session.Document.KeyCount;
        // Committed part of the draft.
        DrawRmSlidePath(
            context,
            geometry,
            rmSlideDraftHeadBeat,
            rmSlideDraftHeadX,
            rmSlideDraftPoints,
            selected: false,
            opacity: 0.95,
            draft: true,
            colorHex: rmSlideDraftColor);

        if (!rmSlideHoverValid) return;
        if (!TryResolveRmSlideX(rmSlideHoverPoint, geometry, out var hoverX)) return;
        var hoverBeat = PointerToNoteBeat(rmSlideHoverPoint.Y);
        var preview = new List<(BeatPosition Beat, int X)>(rmSlideDraftPoints);
        var (lastBeat, lastX) = preview.Count > 0
            ? preview[^1]
            : (rmSlideDraftHeadBeat, rmSlideDraftHeadX);
        if (!RmFreeEditingService.TryAppendOrthogonalStep(preview, lastBeat, lastX, hoverBeat, hoverX, out _,
                rmSlideDraftHeadX, RmSlideOutOfBounds))
            return;
        if (preview.Count == rmSlideDraftPoints.Count)
        {
            // Same-beat horizontal or same-X vertical clicks update the last
            // bend/tail in place instead of adding a node; preview that move.
            if (preview.Count == 0) return;
            var oldLast = rmSlideDraftPoints[^1];
            var newLast = preview[^1];
            if (newLast.Beat == oldLast.Beat && newLast.X == oldLast.X) return;
            var fromBeat = preview.Count >= 2 ? preview[^2].Beat : rmSlideDraftHeadBeat;
            var fromX = preview.Count >= 2 ? preview[^2].X : rmSlideDraftHeadX;
            DrawRmSlidePreviewTail(context, geometry, fromBeat, fromX, [newLast]);
            return;
        }
        var extra = preview.Skip(rmSlideDraftPoints.Count).ToList();
        DrawRmSlidePreviewTail(context, geometry, lastBeat, lastX, extra);
    }

    private void DrawRmSlidePreviewTail(
        DrawingContext context,
        TimelineGeometry geometry,
        BeatPosition fromBeat,
        int fromX,
        IReadOnlyList<(BeatPosition Beat, int X)> extra)
    {
        if (extra.Count == 0) return;
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var ribbonThickness = rmSlideThinStyle ? Math.Max(2.6, width * 0.13) : Math.Max(6, width * 0.30);
        var centerLine = BuildRmSlideGeometry(fromBeat, fromX, extra, geometry);
        using (context.PushOpacity(0.48))
            DrawRmRibbon(context, centerLine, ribbonThickness, selected: false, draft: true,
                rmSlideThinStyle, ResolveRmSlideAccent(rmSlideDraftColor));
    }

    /// <summary>
    /// vivid/stasis / Luma 4KSP note styles. Single-like plates sit with their
    /// bottom edge on the beat line. Supports wide chips/holds/bumpers, S/B,
    /// custom lighter colors, EX glow, flick arrows and long blurred background
    /// decorations with opacity.
    /// </summary>
    private void BeginVividBackgroundDrag(Point point, TimelineGeometry geometry)
    {
        if (session == null) return;
        var style = VividPlacementStyle.Normalized();
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var rawX = (point.X - geometry.TrackLeft) / trackWidth;
        if (style.BgFreePlacement)
        {
            vividBgDragX = style.BgFreeBounds ? Math.Clamp(rawX, -1, 2) : Math.Clamp(rawX, 0, 1);
            vividBgDragWidth = style.BgFreeBounds
                ? Math.Clamp(style.BgWidth, 0.02, 4)
                : Math.Clamp(style.BgWidth, 0.02, 1);
        }
        else
        {
            // Snap to four column centers (full column width) or the middle
            // bands between columns (half of each adjacent column).
            var candidates = new List<(double X, double Width)>
            {
                (0.125, 0.25), (0.375, 0.25), (0.625, 0.25), (0.875, 0.25),
                (0.25, 0.25), (0.5, 0.25), (0.75, 0.25)
            };
            var best = candidates[0];
            var bestDistance = double.PositiveInfinity;
            foreach (var candidate in candidates)
            {
                var distance = Math.Abs(candidate.X - rawX);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = candidate;
            }
            vividBgDragX = best.X;
            vividBgDragWidth = best.Width;
        }
        if (!style.BgFreeBounds)
        {
            var half = vividBgDragWidth / 2;
            vividBgDragX = Math.Clamp(vividBgDragX, half, 1 - half);
        }
        vividBgDragStyle = style;
        vividBgDragStartBeat = PointerToNoteBeat(point.Y);
        vividBgDragCurrentBeat = vividBgDragStartBeat;
        vividBgDragPlacing = true;
        StatusChanged?.Invoke(this, "背景装饰：按住向上拖动设置长度，松开创建（之后可直接拖动、改起点/落点、宽度、镜像与节点）");
        InvalidateVisual();
    }

    private void FinishVividBackgroundDrag(Point point)
    {
        if (!vividBgDragPlacing || session == null)
        {
            vividBgDragPlacing = false;
            return;
        }
        vividBgDragCurrentBeat = PointerToNoteBeat(point.Y);
        var startBeat = vividBgDragStartBeat;
        var endBeat = vividBgDragCurrentBeat;
        if (endBeat.CompareTo(startBeat) <= 0)
            endBeat = BasicChartEditingService.ApplyRelativeMove(startBeat,
                new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
        var style = vividBgDragStyle.Normalized();
        var x = vividBgDragX;
        var width = vividBgDragWidth;
        var id = Guid.NewGuid();
        vividBgDragPlacing = false;
        ReleaseInteractionCapture();
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = id,
                Beat = startBeat,
                EndBeat = endBeat,
                VividType = 10,
                VividWidth = Math.Clamp((int)Math.Round(width * 4), 1, 4),
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                BgStartX = x,
                BgEndX = x,
                BgStartWidth = width,
                BgEndWidth = width,
                BgCurveBefore = style.BgBeforeCurve,
                BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
                BgFreeBounds = style.BgFreeBounds,
                BgNodes =
                [
                    new VividBgNode { Beat = startBeat.Value, X = x, Width = width, CurveAfter = style.BgBeforeCurve },
                    new VividBgNode { Beat = endBeat.Value, X = x, Width = width, CurveAfter = style.BgAfterCurve }
                ]
            };
            var rawColumn = (int)Math.Floor(x * document.KeyCount);
            var column = Math.Clamp(rawColumn, 0, Math.Max(0, document.KeyCount - 1));
            ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
            if (rawColumn < 0 || rawColumn >= document.KeyCount)
            {
                note.IsDraft = false;
                note.OverflowColumn = rawColumn;
                note.Lane = column;
                note.BgFreeBounds = true;
            }
            document.Notes.Add(note);
        });
        session.Selection.Clear();
        session.Selection.Add(id);
        vividBackgroundFocusId = id;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "已创建背景装饰：可直接拖动调整，或用节点创建工具添加节点");
        InvalidateVisual();
    }

    private void DrawVividBackgroundDragPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!vividBgDragPlacing || session == null) return;
        var style = vividBgDragStyle.Normalized();
        var c = VividNoteVisuals.BackgroundColor(style.Color);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var x1 = geometry.TrackLeft + (vividBgDragX - vividBgDragWidth / 2) * trackWidth;
        var x2 = geometry.TrackLeft + (vividBgDragX + vividBgDragWidth / 2) * trackWidth;
        var y1 = YAtBeat(vividBgDragStartBeat.Value, geometry);
        var y2 = YAtBeat(vividBgDragCurrentBeat.Value, geometry);
        var rect = new Rect(x1, Math.Min(y1, y2), Math.Max(2, x2 - x1), Math.Max(2, Math.Abs(y1 - y2)));
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(90), c.R, c.G, c.B)),
            new Pen(new SolidColorBrush(Color.Parse("#FFE3F1")), 1.2), rect, 3, 3);
    }

    private void BeginVividBackgroundEndDrag(ChartNote note, int nodeIndex = -1, Point? startPoint = null)
    {
        if (session == null) return;
        vividBgEndDragging = true;
        vividBgEndNoteId = note.Id;
        vividBgNodeIndex = note.BgNodes is { Count: >= 2 }
            ? (nodeIndex >= 0 ? Math.Clamp(nodeIndex, 0, note.BgNodes.Count - 1) : note.BgNodes.Count - 1)
            : -1;
        vividBgEndCurrentBeat = note.EndBeat ?? note.Beat;
        vividBgNodeCurrentPoint = startPoint ?? default;
        StatusChanged?.Invoke(this, vividBgNodeIndex >= 0
            ? $"拖动背景节点 #{vividBgNodeIndex + 1}：左右改中心，上下改拍位置（首/尾节点即起点/落点）"
            : "拖动背景结尾节点：向上拉长，向下缩短；松开保存");
        InvalidateVisual();
    }

    private void FinishVividBackgroundEndDrag(Point point)
    {
        if (!vividBgEndDragging || session == null)
        {
            vividBgEndDragging = false;
            return;
        }
        vividBgEndDragging = false;
        var id = vividBgEndNoteId;
        var nodeIndex = vividBgNodeIndex;
        vividBgNodeIndex = -1;
        var newBeat = PointerToNoteBeat(point.Y);
        var target = session.Document.Notes.FirstOrDefault(n => n.Id == id && n.VividBackground);
        if (target != null)
        {
            var geometry = GetGeometry(session.Document.KeyCount);
            var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var keyCount = Math.Max(1, session.Document.KeyCount);
            var snapDivision = Math.Clamp(session.SnapDivision, 1, 1920);
            var minStep = 1.0 / snapDivision;
            if (nodeIndex >= 0 && target.BgNodes is { Count: >= 2 })
            {
                // Vertical: snap to the timeline's current beat division (not the
                // raw pointer beat). Horizontal: quarter-lane grid (1/(4*keys))
                // including out-of-bounds; experimental 取消定轨 removes X snapping.
                var snappedBeat = BeatPosition.FromDouble(Math.Max(0,
                    Math.Round(BeatAtY(point.Y, geometry) * snapDivision) / snapDivision));
                var rawX = (point.X - geometry.TrackLeft) / trackWidth;
                var unlimitedX = laneDetachEnabled || session.Document.Vivid?.LaneDetachEnabled == true;
                var quarterStep = 1.0 / (keyCount * 4.0);
                var snappedX = unlimitedX ? rawX : Math.Round(rawX / quarterStep) * quarterStep;
                var (boundsMinX, boundsMaxX) = VividChartData.BackgroundCenterBounds(keyCount);
                snappedX = Math.Clamp(snappedX, boundsMinX, boundsMaxX);
                session.Mutate(document =>
                {
                    var note = document.Notes.FirstOrDefault(n => n.Id == id);
                    if (note?.BgNodes is not { Count: >= 2 }) return;
                    var nodes = note.BgNodes.OrderBy(n => n.Beat).ToList();
                    var index = Math.Clamp(nodeIndex, 0, nodes.Count - 1);
                    var node = nodes[index];
                    var lower = index == 0 ? 0 : nodes[index - 1].Beat + minStep;
                    var upper = index == nodes.Count - 1 ? double.MaxValue : nodes[index + 1].Beat - minStep;
                    node.Beat = Math.Clamp(snappedBeat.Value, lower, Math.Max(lower, upper));
                    node.X = snappedX;
                    if (unlimitedX || snappedX - node.Width / 2.0 < -1e-6 || snappedX + node.Width / 2.0 > 1 + 1e-6)
                        note.BgFreeBounds = true;
                    note.BgNodes = nodes;
                });
                newBeat = snappedBeat;
                session.Selection.Clear();
                session.Selection.Add(id);
                vividBackgroundFocusId = id;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, $"背景节点 #{nodeIndex + 1} 已调整：拍 {newBeat}");
            }
            else
            {
                var minEnd = BasicChartEditingService.ApplyRelativeMove(target.Beat,
                    new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
                if (newBeat.CompareTo(minEnd) < 0) newBeat = minEnd;
                session.Mutate(document =>
                {
                    var note = document.Notes.FirstOrDefault(n => n.Id == id);
                    if (note == null) return;
                    note.EndBeat = newBeat;
                    if (note.BgNodes is { Count: >= 2 })
                    {
                        var nodes = note.BgNodes.OrderBy(n => n.Beat).ToList();
                        var last = nodes[^1];
                        var kept = nodes.Where(n => !ReferenceEquals(n, last) && n.Beat < newBeat.Value - 1e-9).ToList();
                        if (kept.Count == 0) kept.Add(nodes[0]);
                        last.Beat = newBeat.Value;
                        kept.Add(last);
                        kept.Sort((a, b) => a.Beat.CompareTo(b.Beat));
                        note.BgNodes = kept;
                    }
                });
                session.Selection.Clear();
                session.Selection.Add(id);
                vividBackgroundFocusId = id;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, $"背景结尾已调整到 {newBeat}");
            }
        }
        ReleaseInteractionCapture();
        InvalidateVisual();
    }

    private void HandleVividBackgroundPlacementClick(Point point, TimelineGeometry geometry)
    {
        if (session == null) return;
        var style = VividPlacementStyle.Normalized();
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var rawX = (point.X - geometry.TrackLeft) / trackWidth;
        var x = style.BgFreeBounds ? Math.Clamp(rawX, -1, 2) : Math.Clamp(rawX, 0, 1);
        switch (vividBackgroundPlacementStage)
        {
            case 0:
                vividBackgroundStartBeat = PointerToNoteBeat(point.Y);
                vividBackgroundStartX = x;
                vividBackgroundStartWidth = Math.Clamp(style.BgWidth, 0.02, style.BgFreeBounds ? 4 : 1);
                vividBackgroundPlacementStage = 1;
                StatusChanged?.Invoke(this, "背景装饰：已设原点。点击设定起点宽度（点击点在原点旁，宽度=距离×2）");
                InvalidateVisual();
                return;
            case 1:
                vividBackgroundStartWidth = Math.Clamp(2 * Math.Abs(x - vividBackgroundStartX), 0.02,
                    style.BgFreeBounds ? 4 : 1);
                vividBackgroundPlacementStage = 2;
                StatusChanged?.Invoke(this, "背景装饰：已设起点宽度。点击设定终点位置");
                InvalidateVisual();
                return;
            case 2:
                vividBackgroundEndBeat = PointerToNoteBeat(point.Y);
                if (vividBackgroundEndBeat.CompareTo(vividBackgroundStartBeat) <= 0)
                    vividBackgroundEndBeat = BasicChartEditingService.ApplyRelativeMove(
                        vividBackgroundStartBeat,
                        new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
                vividBackgroundEndX = x;
                vividBackgroundPlacementStage = 3;
                StatusChanged?.Invoke(this, "背景装饰：已设终点位置。点击设定终点宽度");
                InvalidateVisual();
                return;
            case 3:
                var endWidth = Math.Clamp(2 * Math.Abs(x - vividBackgroundEndX), 0.02,
                    style.BgFreeBounds ? 4 : 1);
                var id = Guid.NewGuid();
                var startBeat = vividBackgroundStartBeat;
                var endBeat = vividBackgroundEndBeat;
                var startX = vividBackgroundStartX;
                var endX = vividBackgroundEndX;
                var startWidth = vividBackgroundStartWidth;
                session.Mutate(document =>
                {
                    var averageWidth = (startWidth + endWidth) / 2;
                    var note = new ChartNote
                    {
                        Id = id,
                        Beat = startBeat,
                        EndBeat = endBeat,
                        VividType = 10,
                        VividWidth = Math.Clamp((int)Math.Round(averageWidth * 4), 1, 4),
                        VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                        VividOpacity = style.Opacity,
                        VividPlaySound = style.PlaySound,
                        BgStartX = startX,
                        BgEndX = endX,
                        BgStartWidth = startWidth,
                        BgEndWidth = endWidth,
                        BgCurveBefore = style.BgBeforeCurve,
                        BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
                        BgFreeBounds = style.BgFreeBounds
                    };
                    var midX = (startX + endX) / 2;
                    var rawColumn = (int)Math.Floor(midX * document.KeyCount);
                    var column = Math.Clamp(rawColumn, 0, Math.Max(0, document.KeyCount - 1));
                    ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
                    if (rawColumn < 0 || rawColumn >= document.KeyCount)
                    {
                        note.IsDraft = false;
                        note.OverflowColumn = rawColumn;
                        note.Lane = column;
                        note.BgFreeBounds = true;
                    }
                    document.Notes.Add(note);
                });
                session.Selection.Clear();
                session.Selection.Add(id);
                vividBackgroundFocusId = id;
                vividBackgroundPlacementStage = 0;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "已创建背景装饰形状；可拖动起/终标识或用「装饰编辑」调整节点");
                InvalidateVisual();
                return;
        }
    }

    private bool TrySelectVividBackgroundNode(Point point, TimelineGeometry geometry)
    {
        if (session == null) return false;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var x = (point.X - geometry.TrackLeft) / trackWidth;
        ChartNote? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in session.Document.Notes.Where(n => !n.IsDraft && n.VividBackground &&
                                                               !hiddenGroups.Contains(n.Group)))
        {
            var style = VividNoteStyle.FromNote(note);
            var span = Math.Clamp(style.Width, 1, 4);
            var fallback = note.OverflowColumn != 0
                ? (note.OverflowColumn + 0.5) / Math.Max(1, geometry.KeyCount)
                : (note.Lane + span / 2.0) / Math.Max(1, geometry.KeyCount);
            var fallbackWidth = note.OverflowColumn != 0 ? 1.0 / Math.Max(1, geometry.KeyCount) : span / Math.Max(1, geometry.KeyCount);
            var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : fallback;
            var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
            var sw = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : fallbackWidth;
            var ew = double.IsFinite(note.BgEndWidth) ? note.BgEndWidth : sw;
            var startY = YAtBeat(note.Beat.Value, geometry);
            var endY = YAtBeat((note.EndBeat ?? note.Beat).Value, geometry);
            var top = Math.Min(startY, endY) - 8;
            var bottom = Math.Max(startY, endY) + 8;
            if (point.Y < top || point.Y > bottom) continue;
            var left = Math.Min(sx - sw / 2, ex - ew / 2) - 0.03;
            var right = Math.Max(sx + sw / 2, ex + ew / 2) + 0.03;
            if (x < left || x > right) continue;
            var distance = Math.Abs(point.Y - (Math.Abs(startY - point.Y) < Math.Abs(endY - point.Y) ? startY : endY));
            if (distance >= bestDistance) continue;
            best = note;
            bestDistance = distance;
        }
        if (best == null) return false;
        session.Selection.Clear();
        session.Selection.Add(best.Id);
        vividBackgroundFocusId = best.Id;
        var nodes = best.BgNodes is { Count: >= 2 } ? best.BgNodes.OrderBy(n => n.Beat).ToList() : null;
        var nodeIndex = 0;
        double nodeX = 0.5, nodeWidth = 0.25;
        var nodeCurve = best.BgCurveAfter;
        if (nodes != null)
        {
            var nearest = double.PositiveInfinity;
            for (var i = 0; i < nodes.Count; i++)
            {
                var center = new Point(geometry.TrackLeft + nodes[i].X * trackWidth, YAtBeat(nodes[i].Beat, geometry));
                var distance = Math.Abs(center.X - point.X) + Math.Abs(center.Y - point.Y);
                if (distance >= nearest) continue;
                nearest = distance;
                nodeIndex = i;
                nodeX = nodes[i].X;
                nodeWidth = nodes[i].Width;
                nodeCurve = nodes[i].CurveAfter;
            }
        }
        var styleNode = VividPlacementStyle with
        {
            BgNode = nodeIndex,
            BgCenterX = nodeX,
            BgWidth = nodeWidth,
            BgBeforeCurve = best.BgCurveBefore,
            BgAfterCurve = nodeCurve,
            BgFreeBounds = best.BgFreeBounds
        };
        VividPlacementStyle = styleNode;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, $"已选择背景节点 #{nodeIndex + 1}：用背景面板调整中心X/宽度/曲线类型，Ctrl+Z 可撤销");
        InvalidateVisual();
        return true;
    }

    private bool TryCreateVividBackgroundNode(Point point, TimelineGeometry geometry)
    {
        if (session == null) return false;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var x = (point.X - geometry.TrackLeft) / trackWidth;
        ChartNote? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in session.Document.Notes.Where(n => !n.IsDraft && n.VividBackground &&
                                                               !hiddenGroups.Contains(n.Group)))
        {
            if (note.BgNodes is not { Count: >= 2 }) continue;
            var nodes = note.BgNodes.OrderBy(n => n.Beat).ToList();
            var startY = YAtBeat(nodes[0].Beat, geometry);
            var endY = YAtBeat(nodes[^1].Beat, geometry);
            if (point.Y > Math.Max(startY, endY) + 8 || point.Y < Math.Min(startY, endY) - 8) continue;
            var left = nodes.Min(n => n.X - n.Width / 2) - 0.03;
            var right = nodes.Max(n => n.X + n.Width / 2) + 0.03;
            if (x < left || x > right) continue;
            var distance = Math.Abs(point.Y - (startY + endY) / 2);
            if (distance >= bestDistance) continue;
            best = note;
            bestDistance = distance;
        }
        if (best?.BgNodes is not { Count: >= 2 }) return false;
        var beat = PointerToNoteBeat(point.Y).Value;
        var sorted = best.BgNodes.OrderBy(n => n.Beat).ToList();
        if (beat <= sorted[0].Beat + 1e-6 || beat >= sorted[^1].Beat - 1e-6)
        {
            StatusChanged?.Invoke(this, "节点创建：请在背景装饰内部、两个节点之间点击（不能超出首尾节点）");
            return true;
        }
        var index = sorted.FindIndex(n => n.Beat > beat);
        if (index <= 0) index = 1;
        var prev = sorted[index - 1];
        var next = sorted[index];
        var t = (beat - prev.Beat) / Math.Max(1e-9, next.Beat - prev.Beat);
        var newNode = new VividBgNode
        {
            Beat = beat,
            X = prev.X + (next.X - prev.X) * t,
            Width = prev.Width + (next.Width - prev.Width) * t,
            CurveAfter = prev.CurveAfter
        };
        var newIndex = index;
        var id = best.Id;
        session.Selection.Clear();
        session.Selection.Add(id);
        session.Mutate(document =>
        {
            var target = document.Notes.FirstOrDefault(n => n.Id == id);
            if (target?.BgNodes == null) return;
            target.BgNodes = target.BgNodes.OrderBy(n => n.Beat).ToList();
            target.BgNodes.Insert(newIndex, newNode);
        });
        vividBackgroundFocusId = id;
        VividPlacementStyle = VividPlacementStyle with
        {
            BgNode = newIndex, BgCenterX = newNode.X, BgWidth = newNode.Width,
            BgAfterCurve = newNode.CurveAfter, BgFreeBounds = best.BgFreeBounds
        };
        SessionMutatedByTool?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, $"已在背景内部创建节点 #{newIndex + 1}；可直接拖动节点或在背景面板调整位置、宽度与下一段曲线");
        InvalidateVisual();
        return true;
    }

    public event EventHandler? SessionMutatedByTool;

    // ------------------------------------------------------------ SDVX (Luma-only) notes
    private static double SdvxRawX(Point point, TimelineGeometry geometry)
    {
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        return (point.X - geometry.TrackLeft) / trackWidth;
    }

    private static double SnapSdvxX(VividNoteStyle style, double rawX, int keyCount = 4)
    {
        if ((style.Kind is not (20 or 22))) return rawX;
        keyCount = Math.Clamp(keyCount, 1, 20);
        var slots = keyCount * 2; // two half-lane slots per lane for ANY key count
        if (!style.SdvxFreePlacement)
        {
            // K key lanes -> 2K adjacent half-lane slots (4K = 8 slots, 8K = 16
            // slots, 20K = 40 slots). OOB continues one full track width outside.
            var slot = (int)Math.Round(rawX * slots - 0.5);
            var minimumSlot = style.SdvxOutOfBounds ? -slots * 4 : 0;
            var maximumSlot = style.SdvxOutOfBounds ? slots * 5 - 1 : slots - 1;
            slot = Math.Clamp(slot, minimumSlot, maximumSlot);
            return (slot + 0.5) / slots;
        }
        // OOB tracks can extend several columns beyond both sides; allow the same
        // wide normalized range as background decorations.
        return style.SdvxOutOfBounds ? Math.Clamp(rawX, -4, 5) : Math.Clamp(rawX, 0, 1);
    }

    private static bool SdvxXIsOnSlotGrid(double x, int keyCount = 4)
    {
        if (!double.IsFinite(x)) return false;
        var slots = Math.Clamp(keyCount, 1, 20) * 2.0;
        var slot = Math.Round(x * slots - 0.5);
        return Math.Abs(x - (slot + 0.5) / slots) < 0.002;
    }

    /// <summary>
    /// Resolves the preview X of both arc ends for a horizontal drag. With
    /// "任意位置放置" off the arc moves on the 8 half-lane slot grid (and arcs
    /// inherited from free mode snap onto that grid); with it on X is free
    /// inside the track / out-of-bounds range.
    /// </summary>
    private static (double StartX, double EndX) ResolveSdvxHorizontalMove(
        VividNoteStyle style,
        double originalStartX,
        double originalEndX,
        double rawShift,
        int keyCount = 4)
    {
        if (style.SdvxFreePlacement)
        {
            var minX = Math.Min(originalStartX, originalEndX);
            var maxX = Math.Max(originalStartX, originalEndX);
            var minAllowed = style.SdvxOutOfBounds ? -4.0 : 0.0;
            var maxAllowed = style.SdvxOutOfBounds ? 5.0 : 1.0;
            var shift = Math.Clamp(rawShift, minAllowed - minX, maxAllowed - maxX);
            return (originalStartX + shift, originalEndX + shift);
        }

        keyCount = Math.Clamp(keyCount, 1, 20);
        var slotCount = keyCount * 2.0;
        if (SdvxXIsOnSlotGrid(originalStartX, keyCount) && SdvxXIsOnSlotGrid(originalEndX, keyCount))
        {
            var minX = Math.Min(originalStartX, originalEndX);
            var maxX = Math.Max(originalStartX, originalEndX);
            var firstSlot = style.SdvxOutOfBounds ? -slotCount * 4 : 0;
            var lastSlot = style.SdvxOutOfBounds ? slotCount * 5 - 1 : slotCount - 1;
            var firstSlotX = (firstSlot + 0.5) / slotCount;
            var lastSlotX = (lastSlot + 0.5) / slotCount;
            var shift = Math.Round(rawShift * slotCount) / slotCount;
            shift = Math.Clamp(shift, firstSlotX - minX, lastSlotX - maxX);
            return (originalStartX + shift, originalEndX + shift);
        }

        // Arcs made in free mode still snap onto the 2*KeyCount slot grid when
        // free placement was switched off.
        return (SnapSdvxX(style, originalStartX + rawShift, keyCount),
                SnapSdvxX(style, originalEndX + rawShift, keyCount));
    }

    private ChartNote? FindSdvxArcEndNear(Point point, TimelineGeometry geometry)
    {
        if (session == null) return null;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        ChartNote? best = null;
        var bestDistance = 20.0; // px
        foreach (var candidate in session.Document.Notes)
        {
            if (candidate.IsDraft || candidate.VividType is not (20 or 22) || hiddenGroups.Contains(candidate.Group)) continue;
            var endBeat = candidate.EndBeat ?? candidate.Beat;
            var endX = double.IsFinite(candidate.BgEndX) ? candidate.BgEndX
                : (double.IsFinite(candidate.BgStartX) ? candidate.BgStartX : 0.5);
            var ex = geometry.TrackLeft + endX * trackWidth;
            var ey = YAtBeat(endBeat.Value, geometry);
            var distance = Math.Sqrt((point.X - ex) * (point.X - ex) + (point.Y - ey) * (point.Y - ey));
            if (distance <= bestDistance) { bestDistance = distance; best = candidate; }
        }
        return best;
    }

    private ChartNote? TryHitSdvxNote(Point point, TimelineGeometry geometry, IReadOnlySet<int> excludedGroups)
    {
        if (session == null || !session.Document.IsVivid4Ksp || !ShowSdvxNotes) return null;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        ChartNote? bestArc = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in session.Document.Notes)
        {
            if (note.IsDraft || hiddenGroups.Contains(note.Group)) continue;
            if (note.VividType is 20 or 22)
            {
                var style = VividNoteStyle.FromNote(note);
                var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5;
                var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
                var x1 = geometry.TrackLeft + sx * trackWidth;
                var x2 = geometry.TrackLeft + ex * trackWidth;
                var y1 = YAtBeat(note.Beat.Value, geometry);
                var y2 = YAtBeat((note.EndBeat ?? note.Beat).Value, geometry);
                var half = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth * 0.5) + 9;
                double distance;
                if (note.VividType == 22 || (note.VividType == 20 && style.SdvxCurveType != "B"))
                {
                    var curve = new List<Point> { new(x1, y1) };
                    AppendArciveCurvePoints(curve, new Point(x1, y1), new Point(x2, y2), style.SdvxCurveType);
                    distance = double.PositiveInfinity;
                    for (var ci = 1; ci < curve.Count; ci++)
                        distance = Math.Min(distance, DistancePointToSegment(point.X, point.Y,
                            curve[ci - 1].X, curve[ci - 1].Y, curve[ci].X, curve[ci].Y));
                }
                else distance = DistancePointToSegment(point.X, point.Y, x1, y1, x2, y2);
                if (distance <= half && distance < bestDistance) { bestDistance = distance; bestArc = note; }
            }
        }
        if (bestArc != null) return bestArc;
        foreach (var note in session.Document.Notes)
        {
            if (note.IsDraft || note.VividType != 21 || hiddenGroups.Contains(note.Group)) continue;
            var left = geometry.TrackLeft + Math.Clamp(note.Lane, 0, Math.Max(0, geometry.KeyCount - 2)) * geometry.LaneWidth;
            var right = left + geometry.LaneWidth * 2;
            var yHead = YAtBeat(note.Beat.Value, geometry);
            var yTail = YAtBeat((note.EndBeat ?? note.Beat).Value, geometry);
            var top = Math.Min(yHead, yTail) - Math.Max(10, noteHeight * 0.82) - 4;
            var bottom = Math.Max(yHead, yTail) + 6;
            if (point.X >= left - 2 && point.X <= right + 2 && point.Y >= top && point.Y <= bottom)
                return note;
        }
        foreach (var note in session.Document.Notes)
        {
            if (note.IsDraft || note.VividType != 23 || hiddenGroups.Contains(note.Group)) continue;
            var style = VividNoteStyle.FromNote(note);
            var cx = geometry.TrackLeft + (double.IsFinite(note.BgStartX) ? note.BgStartX : (note.Lane + 0.5) / 4.0) * trackWidth;
            var halfWidth = Math.Max(6, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth * 0.5) + 6;
            var yHead = YAtBeat(note.Beat.Value, geometry);
            if (point.X >= cx - halfWidth && point.X <= cx + halfWidth &&
                point.Y >= yHead - Math.Max(12, noteHeight * 0.9) && point.Y <= yHead + 8)
                return note;
        }
        return null;
    }

    private void BeginSdvxDrag(Point point, TimelineGeometry geometry, ChartNote? extendAnchor = null)
    {
        if (session == null) return;
        var style = VividPlacementStyle.Normalized();
        var rawX = SdvxRawX(point, geometry);
        var pointerBeat = PointerToNoteBeat(point.Y);
        // Starting a drag in an OOB column automatically enables the arc's OOB
        // flag; previously the X was clamped to 0..1 and the arc could never be
        // placed on an OOB track unless the brush flag was manually pre-set.
        if ((style.Kind is 20 or 22) && (rawX < 0 || rawX > 1))
            style = style with { SdvxOutOfBounds = true, SdvxFreePlacement = true };
        sdvxDragStyle = style;
        sdvxDragStartPointerY = point.Y;
        sdvxExtendArcId = null;
        sdvxExtendColor = null;
        sdvxDragRefBeat = pointerBeat;
        if ((style.Kind is 20 or 22))
        {
            if (extendAnchor != null)
            {
                sdvxExtendArcId = extendAnchor.Id;
                sdvxDragStartBeat = extendAnchor.Beat;
                sdvxDragStartX = double.IsFinite(extendAnchor.BgStartX) ? extendAnchor.BgStartX : 0.5;
                sdvxDragRefBeat = extendAnchor.EndBeat ?? extendAnchor.Beat;
                sdvxDragCurrentBeat = sdvxDragRefBeat;
                sdvxDragCurrentX = double.IsFinite(extendAnchor.BgEndX) ? extendAnchor.BgEndX : sdvxDragStartX;
                sdvxExtendColor = extendAnchor.VividColor ?? "#3EC7FF";
                sdvxDragStyle = style with
                {
                    SdvxWidthLanes = extendAnchor.SdvxWidthLanes > 0 ? extendAnchor.SdvxWidthLanes : style.SdvxWidthLanes,
                    SdvxOpacity = extendAnchor.SdvxOpacity > 0 ? extendAnchor.SdvxOpacity : style.SdvxOpacity,
                    Color = sdvxExtendColor,
                    SdvxSeamless = true
                };
                sdvxDragPlacing = true;
                StatusChanged?.Invoke(this, "无缝连接：拖动延长此音弧的终点（不会新建音弧；松开鼠标准确落点）");
                return;
            }
            var x = SnapSdvxX(style, rawX, session.Document.KeyCount);
            sdvxDragStartBeat = sdvxDragRefBeat = sdvxDragCurrentBeat = pointerBeat;
            sdvxDragStartX = sdvxDragCurrentX = x;
            StatusChanged?.Invoke(this, "SDVX 音弧：按住拖动放置（起点=按下处，终点=松开处；同一行横拖=横向音弧；空白处=新音弧；右键删除）");
        }
        else
        {
            sdvxDragBigSide = rawX < 0.5 ? 0 : Math.Max(0, session.Document.KeyCount - 2);
            sdvxDragStartBeat = sdvxDragRefBeat = sdvxDragCurrentBeat = pointerBeat;
            sdvxDragStartX = sdvxDragCurrentX = (sdvxDragBigSide + 1) / 4.0;
            StatusChanged?.Invoke(this, "SDVX 大音符：点击放置 FX，按住向上拖成长条（单发/长条）");
        }
        sdvxDragPlacing = true;
    }

    private void UpdateSdvxDrag(Point point, TimelineGeometry geometry)
    {
        if (sdvxDragStyle.Kind == 21)
        {
            sdvxDragCurrentBeat = PointerToNoteBeat(point.Y);
            return;
        }
        // Horizontal: while the pointer stays near the row where the drag began,
        // keep the same beat and move only X along that row.
        var deltaY = Math.Abs(point.Y - sdvxDragStartPointerY);
        var horizontalTolerance = Math.Max(10, noteHeight * 0.75);
        var beat = deltaY <= horizontalTolerance ? sdvxDragRefBeat : PointerToNoteBeat(point.Y);
        if (sdvxExtendArcId.HasValue && beat.CompareTo(sdvxDragStartBeat) < 0)
            beat = sdvxDragStartBeat;
        sdvxDragCurrentBeat = beat;
        var dragRawX = SdvxRawX(point, geometry);
        if ((sdvxDragStyle.Kind is 20 or 22) && (dragRawX < 0 || dragRawX > 1))
            sdvxDragStyle = sdvxDragStyle with { SdvxOutOfBounds = true, SdvxFreePlacement = true };
        sdvxDragCurrentX = SnapSdvxX(sdvxDragStyle, dragRawX, session?.Document.KeyCount ?? 4);
    }

    private void FinishSdvxDrag(Point point, TimelineGeometry geometry)
    {
        if (!sdvxDragPlacing || session == null)
        {
            sdvxDragPlacing = false;
            return;
        }
        UpdateSdvxDrag(point, geometry);
        var style = sdvxDragStyle.Normalized();
        var startBeat = sdvxDragStartBeat;
        var endBeat = sdvxDragCurrentBeat;
        var startX = sdvxDragStartX;
        var endX = sdvxDragCurrentX;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var extendId = sdvxExtendArcId;
        sdvxDragPlacing = false;
        sdvxExtendArcId = null;
        ReleaseInteractionCapture();

        if ((style.Kind is 20 or 22) && extendId is Guid arcId)
        {
            var target = session.Document.Notes.FirstOrDefault(n => n.Id == arcId && n.VividType is 20 or 22);
            if (target != null)
            {
                // Releasing on another arc's start connects the two arcs (same
                // seamless chain) instead of leaving a gap.
                Guid? connectId = null;
                var connectArc = FindSdvxArcStartNear(point, geometry, arcId);
                if (connectArc != null)
                {
                    endBeat = connectArc.Beat;
                    endX = double.IsFinite(connectArc.BgStartX) ? connectArc.BgStartX : 0.5;
                    connectId = connectArc.Id;
                }
                var newEndBeat = endBeat;
                if (newEndBeat.CompareTo(target.Beat) < 0) newEndBeat = target.Beat;
                var oldEndX = double.IsFinite(target.BgEndX) ? target.BgEndX : (double.IsFinite(target.BgStartX) ? target.BgStartX : 0.5);
                var oldEndBeat = target.EndBeat ?? target.Beat;
                if (newEndBeat.CompareTo(oldEndBeat) == 0 && Math.Abs(endX - oldEndX) < 0.0005)
                {
                    // A click (rather than a drag) on the tail enters RM-style
                    // polyline editing: the next click appends a connected bend.
                    BeginSdvxChainDraft(target);
                    return;
                }
                session.Mutate(document =>
                {
                    var note = document.Notes.FirstOrDefault(n => n.Id == arcId);
                    if (note == null) return;
                    note.EndBeat = newEndBeat;
                    note.BgEndX = endX;
                    note.BgFreeBounds = style.SdvxOutOfBounds || note.SdvxOutOfBounds;
                    note.SdvxOutOfBounds = note.SdvxOutOfBounds || style.SdvxOutOfBounds;
                    note.SdvxSeamless = true;
                    if (connectId is Guid otherId)
                    {
                        var other = document.Notes.FirstOrDefault(n => n.Id == otherId);
                        if (other != null) other.SdvxSeamless = true;
                    }
                });
                session.Selection.Clear();
                session.Selection.Add(arcId);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
                StatusChanged?.Invoke(this, connectId.HasValue
                    ? $"已无缝连接两段音弧：终点吸附到另一弧起点 X {endX:0.###} · 拍 {newEndBeat.Value:0.###}（同一条无缝链）"
                    : $"已无缝延长音弧终点 → X {endX:0.###} · 拍 {newEndBeat.Value:0.###}（同一音弧，未新建）");
                InvalidateVisual();
                return;
            }
        }

        if ((style.Kind is 20 or 22))
        {
            var dxPixels = Math.Abs(endX - startX) * trackWidth;
            var dyPixels = Math.Abs(YAtBeat(endBeat.Value, geometry) - YAtBeat(startBeat.Value, geometry));
            if (dxPixels < 2 && dyPixels < 2 && endBeat.CompareTo(startBeat) == 0)
            {
                // A plain click starts an RM-style polyline draft. The next click
                // appends the first segment; dragging instead creates a single
                // straight arc (both gestures remain available).
                BeginSdvxNewChainDraft(startBeat, startX);
                return;
            }
            if (endBeat.CompareTo(startBeat) < 0)
            {
                (startBeat, endBeat) = (endBeat, startBeat);
                (startX, endX) = (endX, startX);
            }
            // With seamless enabled, a new arc snaps its head onto an existing
            // arc's tail and/or its tail onto another arc's head, joining them
            // into one chain (like continuing a polyline).
            Guid? linkStartArcId = null;
            Guid? linkEndArcId = null;
            if (style.SdvxSeamless)
            {
                var sp = new Point(geometry.TrackLeft + startX * trackWidth, YAtBeat(startBeat.Value, geometry));
                var ep = new Point(geometry.TrackLeft + endX * trackWidth, YAtBeat(endBeat.Value, geometry));
                var startLink = FindSdvxArcEndNear(sp, geometry);
                if (startLink != null)
                {
                    startBeat = startLink.EndBeat ?? startLink.Beat;
                    startX = double.IsFinite(startLink.BgEndX) ? startLink.BgEndX
                        : (double.IsFinite(startLink.BgStartX) ? startLink.BgStartX : 0.5);
                    linkStartArcId = startLink.Id;
                }
                var endLink = FindSdvxArcStartNear(ep, geometry, linkStartArcId);
                if (endLink != null && endLink.Beat.CompareTo(startBeat) >= 0)
                {
                    endBeat = endLink.Beat;
                    endX = double.IsFinite(endLink.BgStartX) ? endLink.BgStartX : 0.5;
                    linkEndArcId = endLink.Id;
                }
                if (startLink != null || endLink != null)
                    endBeat = endBeat.CompareTo(startBeat) < 0 ? startBeat : endBeat;
            }
            var sameColor = (style.Color ?? "#3EC7FF").ToUpperInvariant();
            foreach (var existing in session.Document.Notes)
            {
                if (existing.IsDraft || existing.VividType is not (20 or 22)) continue;
                var existingColor = (existing.VividColor ?? "#3EC7FF").ToUpperInvariant();
                if (!string.Equals(existingColor, sameColor, StringComparison.Ordinal)) continue;
                var existingStartX = double.IsFinite(existing.BgStartX) ? existing.BgStartX : 0.5;
                var existingEndX = double.IsFinite(existing.BgEndX) ? existing.BgEndX : existingStartX;
                var existingEndBeat = existing.EndBeat ?? existing.Beat;
                var sameStart = Math.Abs(existing.Beat.Value - startBeat.Value) < 0.001 &&
                                Math.Abs(existingStartX - startX) < 0.005;
                var sameSpan = existing.Beat.Value <= startBeat.Value + 0.001 &&
                               existingEndBeat.Value >= endBeat.Value - 0.001 &&
                               startX >= Math.Min(existingStartX, existingEndX) - 0.01 &&
                               startX <= Math.Max(existingStartX, existingEndX) + 0.01 &&
                               endX >= Math.Min(existingStartX, existingEndX) - 0.01 &&
                               endX <= Math.Max(existingStartX, existingEndX) + 0.01;
                if (sameStart || sameSpan)
                {
                    StatusChanged?.Invoke(this, "该位置已有同色音弧，不能在它后面重复放置；请在空白处起笔或先右键删除旧弧。");
                    InvalidateVisual();
                    return;
                }
            }
            var widthLanes = Math.Clamp(style.SdvxWidthLanes, 0.25, 4);
            var widthFraction = widthLanes / 4.0;
            var centerX = (startX + endX) / 2.0;
            var id = Guid.NewGuid();
            session.Mutate(document =>
            {
                var note = new ChartNote
                {
                    Id = id,
                    Beat = startBeat,
                    EndBeat = endBeat,
                    VividType = style.Kind is 22 ? 22 : 20,
                    VividWidth = 1,
                    VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                    VividPlaySound = style.PlaySound,
                    BgStartX = startX,
                    BgEndX = endX,
                    BgStartWidth = widthFraction,
                    BgEndWidth = widthFraction,
                    BgCurveBefore = 0,
                    BgCurveAfter = 0,
                    BgFreeBounds = style.SdvxOutOfBounds,
                    SdvxFreePlacement = style.SdvxFreePlacement,
                    SdvxOutOfBounds = style.SdvxOutOfBounds,
                    SdvxSeamless = style.SdvxSeamless,
                    SdvxEffect = style.SdvxEffect,
                    SdvxEffectMask = style.EffectiveSdvxEffectMask,
                    SdvxEffectStrength = style.SdvxEffectStrength,
                    SdvxWidthLanes = widthLanes,
                    SdvxOpacity = style.SdvxOpacity,
                    SdvxCurveType = style.SdvxCurveType
                };
                var rawColumn = (int)Math.Floor(centerX * document.KeyCount);
                var column = style.SdvxOutOfBounds
                    ? rawColumn
                    : Math.Clamp(rawColumn, 0, Math.Max(0, document.KeyCount - 1));
                ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
                document.Notes.Add(note);
                if (linkStartArcId is Guid aId && document.Notes.FirstOrDefault(n => n.Id == aId) is { } a)
                    a.SdvxSeamless = true;
                if (linkEndArcId is Guid bId && document.Notes.FirstOrDefault(n => n.Id == bId) is { } b)
                    b.SdvxSeamless = true;
            });
            session.Selection.Clear();
            session.Selection.Add(id);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
            StatusChanged?.Invoke(this, $"已创建 SDVX 音弧：起点 X {startX:0.###} → 终点 X {endX:0.###}（{widthLanes:0.##} 轨宽，B 曲线）" +
                                        (style.SdvxSeamless ? " · 无缝" : "") +
                                        ((linkStartArcId.HasValue || linkEndArcId.HasValue) ? " · 已接入无缝链" : "") +
                                        (style.SdvxOutOfBounds ? " · 超界" : "") +
                                        (style.SdvxEffect > 0 ? " · " + SdvxEffectCatalog.Name(style.SdvxEffect) : ""));
            InvalidateVisual();
            return;
        }

        var hasHold = endBeat.CompareTo(startBeat) > 0 &&
                      (style.Hold || Math.Abs(YAtBeat(endBeat.Value, geometry) - YAtBeat(startBeat.Value, geometry)) >= 4);
        if (endBeat.CompareTo(startBeat) < 0) endBeat = startBeat;
        var bigId = Guid.NewGuid();
        var side = sdvxDragBigSide;
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = bigId,
                Lane = side,
                Beat = startBeat,
                EndBeat = hasHold ? endBeat : null,
                VividType = 21,
                VividWidth = 2,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividPlaySound = style.PlaySound,
                SdvxEffect = style.SdvxEffect,
                SdvxEffectMask = style.EffectiveSdvxEffectMask,
                SdvxEffectStrength = style.SdvxEffectStrength,
                SdvxWidthLanes = 2,
                SdvxOpacity = style.SdvxOpacity
            };
            ProEditorWorkspaceGeometry.ApplyColumn(note, side, document.KeyCount);
            document.Notes.Add(note);
        });
        session.Selection.Clear();
        session.Selection.Add(bigId);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
        StatusChanged?.Invoke(this, $"已创建 SDVX 大音符（{(side == 0 ? "左" : "右")} FX，跨两轨）" +
                                    (hasHold ? " · 长条" : "") +
                                    (style.SdvxEffect > 0 ? " · " + SdvxEffectCatalog.Name(style.SdvxEffect) : ""));
        InvalidateVisual();
    }

    private void BeginSdvxArcMove(ChartNote note, Point point, TimelineGeometry geometry)
    {
        sdvxMoveArcId = note.Id;
        sdvxMoveArcNote = note;
        sdvxMoveStartPoint = point;
        sdvxMoveOrigStartBeat = note.Beat;
        sdvxMoveOrigEndBeat = note.EndBeat ?? note.Beat;
        sdvxMoveOrigStartX = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5;
        sdvxMoveOrigEndX = double.IsFinite(note.BgEndX) ? note.BgEndX : sdvxMoveOrigStartX;
        sdvxMovePreviewStartX = sdvxMoveOrigStartX;
        sdvxMovePreviewEndX = sdvxMoveOrigEndX;
        sdvxMovePreviewShiftX = 0;
        sdvxMovePreviewBeatDelta = 0;
        sdvxMoveIsHorizontal = true;
        var gridHint = VividNoteStyle.FromNote(note).SdvxFreePlacement ? "自由 X" : "8 个半轨槽对齐";
        StatusChanged?.Invoke(this, $"拖动音弧：左右=整体平移 X（{gridHint}，不改拍），上下=整体平移拍位；松开应用，右键/Delete 删除。");
    }

    private void UpdateSdvxArcMove(Point point, TimelineGeometry geometry)
    {
        if (session == null || sdvxMoveArcId == null || sdvxMoveArcNote == null) return;
        var dxPx = point.X - sdvxMoveStartPoint.X;
        var dyPx = point.Y - sdvxMoveStartPoint.Y;
        sdvxMoveIsHorizontal = Math.Abs(dxPx) >= Math.Abs(dyPx);
        if (sdvxMoveIsHorizontal)
        {
            var rawShift = dxPx / Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var style = VividNoteStyle.FromNote(sdvxMoveArcNote);
            var (nextStart, nextEnd) = ResolveSdvxHorizontalMove(
                style, sdvxMoveOrigStartX, sdvxMoveOrigEndX, rawShift, session.Document.KeyCount);
            sdvxMovePreviewStartX = nextStart;
            sdvxMovePreviewEndX = nextEnd;
            sdvxMovePreviewShiftX = nextStart - sdvxMoveOrigStartX;
            sdvxMovePreviewBeatDelta = 0;
        }
        else
        {
            var from = PointerToRawNoteBeat(sdvxMoveStartPoint.Y, geometry);
            var to = PointerToRawNoteBeat(point.Y, geometry);
            var rawStart = sdvxMoveOrigStartBeat.Value + (to - from);
            // Snap the moved arc to the beat grid (redline division lines), not
            // free-floating beats. Length stays intact because the same delta is
            // applied to the end beat.
            var division = Math.Clamp(session.SnapDivision, 1, 1920);
            var snappedStart = BeatPosition.FromDouble(Math.Max(0, rawStart)).Snap(division).Value;
            sdvxMovePreviewBeatDelta = snappedStart - sdvxMoveOrigStartBeat.Value;
            if (sdvxMoveOrigStartBeat.Value + sdvxMovePreviewBeatDelta < 0)
                sdvxMovePreviewBeatDelta = -sdvxMoveOrigStartBeat.Value;
            sdvxMovePreviewShiftX = 0;
        }
        InvalidateVisual();
    }

    private void FinishSdvxArcMove()
    {
        var id = sdvxMoveArcId;
        var note = sdvxMoveArcNote;
        sdvxMoveArcId = null;
        sdvxMoveArcNote = null;
        ReleaseInteractionCapture();
        if (session == null || !id.HasValue || note == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            StatusChanged?.Invoke(this, "当前谱面没有编辑权限，音弧移动未应用。");
            InvalidateVisual();
            return;
        }
        var isHorizontal = sdvxMoveIsHorizontal;
        var shift = sdvxMovePreviewShiftX;
        var beatDelta = sdvxMovePreviewBeatDelta;
        var newStartX = sdvxMovePreviewStartX;
        var newEndX = sdvxMovePreviewEndX;
        var origStartX = sdvxMoveOrigStartX;
        var origEndX = sdvxMoveOrigEndX;
        if (isHorizontal
                ? Math.Abs(newStartX - origStartX) < 1e-5 && Math.Abs(newEndX - origEndX) < 1e-5
                : Math.Abs(shift) < 1e-5 && Math.Abs(beatDelta) < 1e-4)
        {
            InvalidateVisual();
            return;
        }
        var targetId = id.Value;
        var origStartBeat = sdvxMoveOrigStartBeat;
        var origEndBeat = sdvxMoveOrigEndBeat;
        session.Mutate(document =>
        {
            var n = document.Notes.FirstOrDefault(x => x.Id == targetId);
            if (n == null || n.VividType is not (20 or 22 or 23)) return;
            if (isHorizontal)
            {
                n.BgStartX = newStartX;
                n.BgEndX = n.VividType == 23 ? newStartX : newEndX;
                if (n.VividType == 23) n.Lane = Math.Clamp((int)Math.Floor(newStartX * 4), 0, 3);
            }
            else
            {
                var newStart = Math.Max(0, origStartBeat.Value + beatDelta);
                var appliedDelta = newStart - origStartBeat.Value;
                n.Beat = BeatPosition.FromDouble(newStart);
                n.EndBeat = n.VividType == 23 ? null
                    : BeatPosition.FromDouble(Math.Max(newStart, origEndBeat.Value + appliedDelta));
            }
        });
        LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
        StatusChanged?.Invoke(this, isHorizontal
            ? $"已整体横向移动音弧（X 平移 {shift:+0.###;-0.###;0}，拍位不变）。"
            : $"已整体移动音弧拍位（{beatDelta:+0.###;-0.###;0} 拍）。");
        InvalidateVisual();
    }

    private void DrawSdvxMovePreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!sdvxMoveArcId.HasValue || sdvxMoveArcNote == null || session == null) return;
        var note = sdvxMoveArcNote;
        var style = VividNoteStyle.FromNote(note);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var sx = sdvxMovePreviewStartX;
        var ex = sdvxMovePreviewEndX;
        var sb = sdvxMoveOrigStartBeat.Value + sdvxMovePreviewBeatDelta;
        var eb = sdvxMoveOrigEndBeat.Value + sdvxMovePreviewBeatDelta;
        var x1 = geometry.TrackLeft + sx * trackWidth;
        var x2 = geometry.TrackLeft + ex * trackWidth;
        var y1 = YAtBeat(sb, geometry);
        var y2 = YAtBeat(eb, geometry);
        var c = SdvxArcColor(style.Color, 0.5);
        if (note.VividType == 23)
        {
            var widthPx = Math.Max(6, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
            var h = Math.Max(11, noteHeight * 0.86);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(130, c.R, c.G, c.B)),
                new Pen(new SolidColorBrush(c), 1.2), new Rect(x1 - widthPx / 2.0, y1 - h, widthPx, h), 5, 5);
            return;
        }
        var thickness = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(130, c.R, c.G, c.B)), thickness, lineCap: PenLineCap.Flat);
        context.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
    }

    private void DrawSdvxHoverPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null || !sdvxHoverValid || sdvxDragPlacing || sdvxMoveArcId.HasValue ||
            !ShowSdvxNotes || !session.Document.IsVivid4Ksp || session.IsReadOnly || !session.CanEditNotes) return;
        var style = VividPlacementStyle.Normalized();
        if (sdvxChainDrafting)
        {
            if (Tool != TimelineTool.Tap) return;
            var draftStyle = sdvxChainDraftCurrent != null
                ? VividNoteStyle.FromNote(sdvxChainDraftCurrent)
                : style;
            if ((draftStyle.Kind is not (20 or 22))) return;
            var draftTrack = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var sourceStart = new Point(geometry.TrackLeft + sdvxChainDraftLastX * draftTrack,
                YAtBeat(sdvxChainDraftLastBeat.Value, geometry));
            var ghostColor = SdvxArcColor(draftStyle.Color, 0.5);
            var ghostThickness = Math.Max(5, draftStyle.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * draftTrack);
            // Fixed pin at the last committed bend, so a fresh polyline shows
            // exactly where its head/segment starts before the next click.
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(230, ghostColor.R, ghostColor.G, ghostColor.B)),
                new Pen(Brushes.White, 1.2), new Rect(sourceStart.X - 4, sourceStart.Y - 4, 8, 8));
            var draftBeat = PointerToNoteBeat(sdvxHoverPoint.Y);
            if (draftBeat.CompareTo(sdvxChainDraftLastBeat) >= 0)
            {
                var draftX = SnapSdvxX(draftStyle, SdvxRawX(sdvxHoverPoint, geometry), session.Document.KeyCount);
                var end = new Point(geometry.TrackLeft + draftX * draftTrack,
                    YAtBeat(draftBeat.Value, geometry));
                if (Math.Abs(end.X - sourceStart.X) >= 1 || Math.Abs(end.Y - sourceStart.Y) >= 1)
                    context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, ghostColor.R, ghostColor.G, ghostColor.B)),
                        ghostThickness, lineCap: PenLineCap.Flat), sourceStart, end);
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, ghostColor.R, ghostColor.G, ghostColor.B)),
                    new Pen(Brushes.White, 1.2), new Rect(end.X - 4, end.Y - 4, 8, 8));
            }
            return;
        }
        if (style.Kind is not (20 or 21 or 22 or 23)) return;
        // Placement ghosts belong to the Tap placement tool only. Select must
        // stay clean so an arc can be clicked/moved without a phantom preview
        // following the pointer.
        if (Tool != TimelineTool.Tap) return;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var rawX = SdvxRawX(sdvxHoverPoint, geometry);
        var beat = PointerToNoteBeat(sdvxHoverPoint.Y);
        var y = YAtBeat(beat.Value, geometry);
        var opacity = Math.Clamp(style.SdvxOpacity, 5, 100) / 100.0;
        if (style.Kind == 23)
        {
            var px = geometry.TrackLeft + Math.Clamp(rawX, 0, 1) * trackWidth;
            var widthPx = Math.Max(6, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
            var h = Math.Max(11, noteHeight * 0.86);
            var sc = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#8FE7FF");
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(140 * opacity, 50, 180), sc.R, sc.G, sc.B)),
                new Pen(new SolidColorBrush(sc), 1.2), new Rect(px - widthPx / 2.0, y - h, widthPx, h), 5, 5);
            return;
        }
        if ((style.Kind is 20 or 22))
        {
            var x = SnapSdvxX(style, rawX, session.Document.KeyCount);
            var px = geometry.TrackLeft + x * trackWidth;
            var c = SdvxArcColor(style.Color, 0.5);
            var thickness = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
            var previewPx = Math.Min(60, Math.Max(24, Math.Abs(geometry.JudgementY - y)));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(140 * opacity, 40, 170), c.R, c.G, c.B)),
                thickness, lineCap: PenLineCap.Flat);
            context.DrawLine(pen, new Point(px, y), new Point(px, y - previewPx));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(220 * opacity, 60, 235), c.R, c.G, c.B)),
                new Pen(Brushes.White, 1.1), new Rect(px - 4, y - 4, 8, 8));
        }
        else
        {
            var side = rawX < 0.5 ? 0 : 2;
            var left = geometry.TrackLeft + side * geometry.LaneWidth + 1;
            var width = geometry.LaneWidth * 2 - 2;
            var h = Math.Max(10, noteHeight * 0.82);
            var c = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#FF9A2E");
            var rect = new Rect(left, y - h, width, h);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(210 * opacity, 50, 220), c.R, c.G, c.B)),
                new Pen(new SolidColorBrush(c), 1.2), rect);
        }
    }

    private void DrawSdvxDragPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!sdvxDragPlacing || session == null) return;
        var style = sdvxDragStyle.Normalized();
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        if ((style.Kind is 20 or 22))
        {
            var x1 = geometry.TrackLeft + sdvxDragStartX * trackWidth;
            var x2 = geometry.TrackLeft + sdvxDragCurrentX * trackWidth;
            var y1 = YAtBeat(sdvxDragStartBeat.Value, geometry);
            var y2 = YAtBeat(sdvxDragCurrentBeat.Value, geometry);
            var c = SdvxArcColor(sdvxExtendArcId.HasValue ? sdvxExtendColor : style.Color, 0.5);
            var thickness = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
            var alpha = (byte)Math.Clamp(220 * style.SdvxOpacity / 100.0, 40, 235);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), thickness, lineCap: PenLineCap.Flat);
            context.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), new Pen(Brushes.White, 1.2), new Rect(x2 - 4, y2 - 4, 8, 8));
            return;
        }
        var left = geometry.TrackLeft + sdvxDragBigSide * geometry.LaneWidth;
        var rect = new Rect(left + 2, Math.Min(YAtBeat(sdvxDragStartBeat.Value, geometry), YAtBeat(sdvxDragCurrentBeat.Value, geometry)) - noteHeight * 0.85,
            geometry.LaneWidth * 2 - 4, Math.Max(noteHeight, Math.Abs(YAtBeat(sdvxDragStartBeat.Value, geometry) - YAtBeat(sdvxDragCurrentBeat.Value, geometry))));
        var previewColor = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#FF9A2E");
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(140 * style.SdvxOpacity / 100.0, 40, 180), previewColor.R, previewColor.G, previewColor.B)),
            new Pen(new SolidColorBrush(previewColor), 1.2), rect);
    }

    private static Color SdvxArcColor(string? customColor, double centerX)
    {
        // No automatic left-blue/right-red colouring: the explicitly selected
        // colour always wins; only a missing colour falls back to the arc blue.
        _ = centerX;
        return VividNoteVisuals.ParseColor(customColor) ?? Color.Parse("#3EC7FF");
    }

    /// <summary>Arcive (Kind 22) curve sampling: B cubic, S straight, SO/SI
    /// single cubic easing and SOSO/SISI/SISO/SOSI two-half combinations.</summary>
    private static void AppendArciveCurvePoints(List<Point> points, Point start, Point end, string? curveType)
    {
        var type = VividNoteStyle.NormalizeArcCurveType(curveType);
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        if (type == "S" || Math.Abs(dx) < 0.01 || Math.Abs(dy) < 0.5)
        {
            AddArcPoint(points, end);
            return;
        }
        if (type.Length == 4)
        {
            var mid = new Point(start.X + dx * 0.5, start.Y + dy * 0.5);
            AppendArciveCubic(points, start, mid, type[..2]);
            AppendArciveCubic(points, mid, end, type[2..]);
            return;
        }
        AppendArciveCubic(points, start, end, type);
    }

    private static void AppendArciveCubic(List<Point> points, Point start, Point end, string mode)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        Point c1, c2;
        switch (mode)
        {
            case "SO": // stay near the start then sweep to the end (S-out)
                c1 = new Point(start.X, start.Y + dy * 0.58);
                c2 = new Point(start.X + dx * 0.20, start.Y + dy * 0.78);
                break;
            case "SI": // sweep out quickly then ease into the end (S-in)
                c1 = new Point(start.X + dx * 0.20, start.Y + dy * 0.22);
                c2 = new Point(end.X, start.Y + dy * 0.42);
                break;
            default: // B — smooth cubic Bézier ease
                c1 = new Point(start.X + dx * 0.05, start.Y + dy * 0.38);
                c2 = new Point(end.X - dx * 0.05, start.Y + dy * 0.62);
                break;
        }
        const int steps = 14;
        var previous = start;
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            var u = 1 - t;
            var x = u * u * u * start.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * end.X;
            var y = u * u * u * start.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * end.Y;
            var point = new Point(x, y);
            if (i == steps || Math.Abs(point.X - previous.X) > 0.15 || Math.Abs(point.Y - previous.Y) > 0.15)
            {
                AddArcPoint(points, point);
                previous = point;
            }
        }
    }

    private static void AddArcPoint(List<Point> points, Point point)
    {
        if (points.Count == 0 || Math.Abs(points[^1].X - point.X) > 0.1 || Math.Abs(points[^1].Y - point.Y) > 0.1)
            points.Add(point);
    }

    private static bool SdvxArcsLink(ChartNote a, ChartNote b)
    {
        if (ReferenceEquals(a, b) || a.Id == b.Id || a.IsDraft || b.IsDraft) return false;
        if (a.VividType != b.VividType) return false;
        if (!(a.SdvxSeamless || b.SdvxSeamless)) return false;
        var ca = (a.VividColor ?? "#3EC7FF").ToUpperInvariant();
        var cb = (b.VividColor ?? "#3EC7FF").ToUpperInvariant();
        if (!string.Equals(ca, cb, StringComparison.Ordinal)) return false;
        if (Math.Abs(a.SdvxWidthLanes - b.SdvxWidthLanes) > 0.01) return false;
        if (a.SdvxOpacity != b.SdvxOpacity) return false;
        var aEndX = double.IsFinite(a.BgEndX) ? a.BgEndX : (double.IsFinite(a.BgStartX) ? a.BgStartX : 0.5);
        var bStartX = double.IsFinite(b.BgStartX) ? b.BgStartX : 0.5;
        var aEndBeat = (a.EndBeat ?? a.Beat).Value;
        var bStartBeat = b.Beat.Value;
        return Math.Abs(aEndBeat - bStartBeat) < 1e-4 && Math.Abs(aEndX - bStartX) < 0.002;
    }

    private ChartNote? FindSdvxArcStartNear(Point point, TimelineGeometry geometry, Guid? excludeId = null)
    {
        if (session == null) return null;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        ChartNote? best = null;
        var bestDistance = 20.0;
        foreach (var candidate in session.Document.Notes)
        {
            if (candidate.IsDraft || candidate.VividType is not (20 or 22) || hiddenGroups.Contains(candidate.Group)) continue;
            if (excludeId.HasValue && candidate.Id == excludeId.Value) continue;
            var startX = double.IsFinite(candidate.BgStartX) ? candidate.BgStartX : 0.5;
            var sx = geometry.TrackLeft + startX * trackWidth;
            var sy = YAtBeat(candidate.Beat.Value, geometry);
            var distance = Math.Sqrt((point.X - sx) * (point.X - sx) + (point.Y - sy) * (point.Y - sy));
            if (distance <= bestDistance) { bestDistance = distance; best = candidate; }
        }
        return best;
    }

    private void BeginSdvxChainDraft(ChartNote arc)
    {
        if (session == null) return;
        sdvxChainDrafting = true;
        sdvxChainDraftCurrent = arc;
        sdvxChainDraftOriginId = arc.Id;
        sdvxChainDraftSeedBeat = arc.EndBeat ?? arc.Beat;
        sdvxChainDraftSeedX = double.IsFinite(arc.BgEndX) ? arc.BgEndX
            : (double.IsFinite(arc.BgStartX) ? arc.BgStartX : 0.5);
        sdvxChainDraftLastBeat = sdvxChainDraftSeedBeat;
        sdvxChainDraftLastX = sdvxChainDraftSeedX;
        sdvxChainDraftAdded.Clear();
        session.Selection.Clear();
        session.Selection.Add(arc.Id);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "SDVX 音弧续画（折线式）：点击添加连接段——同拍横向 / 更晚拍纵向；点击其它音弧起点可接入它；Enter / 双击完成，右键撤回上一段，Esc 取消。");
        InvalidateVisual();
    }

    private void BeginSdvxNewChainDraft(BeatPosition beat, double x)
    {
        if (session == null) return;
        sdvxChainDrafting = true;
        sdvxChainDraftCurrent = null;
        sdvxChainDraftOriginId = null;
        sdvxChainDraftSeedBeat = beat;
        sdvxChainDraftSeedX = x;
        sdvxChainDraftLastBeat = beat;
        sdvxChainDraftLastX = x;
        sdvxChainDraftAdded.Clear();
        if (session.Selection.Count > 0)
        {
            session.Selection.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        StatusChanged?.Invoke(this, "SDVX 音弧折线：已定起点，点击添加下一折点（同拍=横向段，更晚拍=斜向/纵向段）；Enter / 双击完成，右键撤回，Esc 取消。");
        InvalidateVisual();
    }

    private ChartNote? CreateSdvxChainSegment(BeatPosition targetBeat, double targetX, Guid? linkTargetId)
    {
        if (session == null) return null;
        var parent = sdvxChainDraftCurrent == null
            ? null
            : session.Document.Notes.FirstOrDefault(n => n.Id == sdvxChainDraftCurrent.Id) ?? sdvxChainDraftCurrent;
        var parentStyle = parent != null ? VividNoteStyle.FromNote(parent) : VividPlacementStyle.Normalized();
        var startBeat = sdvxChainDraftLastBeat;
        var startX = sdvxChainDraftLastX;
        if (targetBeat.CompareTo(startBeat) < 0) return null;
        var widthLanes = Math.Clamp(
            parent != null && parent.SdvxWidthLanes > 0 ? parent.SdvxWidthLanes : parentStyle.SdvxWidthLanes, 0.25, 4);
        var widthFraction = widthLanes / 4.0;
        var arcKind = parent?.VividType == 22 || (parent == null && parentStyle.Kind == 22) ? 22 : 20;
        // Arcive arcs and SDVX arcs may mix curve types per segment: each appended
        // segment uses the currently chosen arc curve from the palette (falling back
        // to the parent arc's curve if the active brush is not the same arc brush).
        // Changing the curve while a different/no note is selected never rewrites
        // existing segments; it only affects the next segment placed/selected for edit.
        var brushStyle = VividPlacementStyle.Normalized();
        var brushIsArcKind = arcKind == 22 ? brushStyle.Kind == 22 : brushStyle.Kind == 20;
        var segmentCurve = brushIsArcKind ? brushStyle.SdvxCurveType : parentStyle.SdvxCurveType;
        var id = Guid.NewGuid();
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = id,
                Beat = startBeat,
                EndBeat = targetBeat,
                VividType = arcKind,
                VividWidth = 1,
                VividColor = parent?.VividColor ?? parentStyle.Color,
                VividPlaySound = parent?.VividPlaySound ?? parentStyle.PlaySound,
                BgStartX = startX,
                BgEndX = targetX,
                BgStartWidth = widthFraction,
                BgEndWidth = widthFraction,
                BgCurveBefore = 0,
                BgCurveAfter = 0,
                BgFreeBounds = parent?.BgFreeBounds ?? parentStyle.SdvxOutOfBounds,
                SdvxFreePlacement = parent?.SdvxFreePlacement ?? parentStyle.SdvxFreePlacement,
                SdvxOutOfBounds = parent != null ? parent.SdvxOutOfBounds || parent.BgFreeBounds : parentStyle.SdvxOutOfBounds,
                SdvxSeamless = true,
                SdvxEffect = parent?.SdvxEffect ?? parentStyle.SdvxEffect,
                SdvxEffectMask = parent != null && parent.SdvxEffectMask != 0 ? parent.SdvxEffectMask : parentStyle.EffectiveSdvxEffectMask,
                SdvxEffectStrength = parent?.SdvxEffectStrength ?? parentStyle.SdvxEffectStrength,
                SdvxWidthLanes = widthLanes,
                SdvxOpacity = parent?.SdvxOpacity ?? parentStyle.SdvxOpacity,
                SdvxCurveType = segmentCurve
            };
            var centerX = (startX + targetX) / 2.0;
            var column = Math.Clamp((int)Math.Floor(centerX * document.KeyCount), 0, Math.Max(0, document.KeyCount - 1));
            ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
            document.Notes.Add(note);
            // Both ends of the chain must be flagged seamless for the merged render.
            foreach (var linked in document.Notes.Where(n => n.VividType is 20 or 22 &&
                         ((parent != null && n.Id == parent.Id) ||
                          (linkTargetId.HasValue && n.Id == linkTargetId.Value))))
                linked.SdvxSeamless = true;
        });
        LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
        return session.Document.Notes.FirstOrDefault(n => n.Id == id);
    }

    private void PopSdvxChainDraftSegment()
    {
        if (session == null || !sdvxChainDrafting) return;
        if (sdvxChainDraftAdded.Count == 0)
        {
            FinishSdvxChainDraft(false);
            return;
        }
        var removeId = sdvxChainDraftAdded[^1];
        sdvxChainDraftAdded.RemoveAt(sdvxChainDraftAdded.Count - 1);
        session.Mutate(document => document.Notes.RemoveAll(n => n.Id == removeId));
        ChartNote? current = null;
        if (sdvxChainDraftAdded.Count > 0)
        {
            var prevId = sdvxChainDraftAdded[^1];
            current = session.Document.Notes.FirstOrDefault(n => n.Id == prevId);
        }
        else if (sdvxChainDraftOriginId is Guid originId)
        {
            current = session.Document.Notes.FirstOrDefault(n => n.Id == originId && n.VividType is 20 or 22);
        }
        sdvxChainDraftCurrent = current;
        if (current != null)
        {
            sdvxChainDraftLastBeat = current.EndBeat ?? current.Beat;
            sdvxChainDraftLastX = double.IsFinite(current.BgEndX) ? current.BgEndX
                : (double.IsFinite(current.BgStartX) ? current.BgStartX : 0.5);
            session.Selection.Clear();
            session.Selection.Add(current.Id);
        }
        else
        {
            // A new polyline draft with every appended segment popped is back at
            // its original head, ready for another bend click.
            sdvxChainDraftLastBeat = sdvxChainDraftSeedBeat;
            sdvxChainDraftLastX = sdvxChainDraftSeedX;
            session.Selection.Clear();
        }
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
        StatusChanged?.Invoke(this, "已撤回上一连接段；继续点击添加，双击/Enter 完成，Esc 取消。");
        InvalidateVisual();
    }

    private void FinishSdvxChainDraft(bool keepAdded)
    {
        if (!sdvxChainDrafting || session == null)
        {
            sdvxChainDrafting = false;
            sdvxChainDraftCurrent = null;
            sdvxChainDraftOriginId = null;
            sdvxChainDraftAdded.Clear();
            return;
        }
        var added = sdvxChainDraftAdded.ToArray();
        var originId = sdvxChainDraftOriginId;
        sdvxChainDrafting = false;
        sdvxChainDraftCurrent = null;
        sdvxChainDraftOriginId = null;
        sdvxChainDraftAdded.Clear();
        if (!keepAdded && added.Length > 0)
        {
            var remove = added.ToHashSet();
            session.Mutate(document => document.Notes.RemoveAll(n => remove.Contains(n.Id)));
            LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.SetChart(session.Document);
            StatusChanged?.Invoke(this, "已取消 SDVX 音弧续画（删除本次追加的连接段）。");
        }
        else
        {
            StatusChanged?.Invoke(this, added.Length > 0
                ? $"SDVX 音弧续画完成：追加 {added.Length} 个连接段（无缝链）。"
                : "已退出 SDVX 音弧续画。");
        }
        // Keep a useful selection: the original arc when editing it, otherwise
        // the last segment that survived (or nothing for an empty new draft).
        var selectionId = originId ?? added.LastOrDefault();
        session.Selection.Clear();
        if (selectionId != Guid.Empty && session.Document.Notes.Any(n => n.Id == selectionId))
            session.Selection.Add(selectionId);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>
    /// SDVX arcs render as one continuous square beam. Consecutive seamless arcs
    /// (end of A == start of B, same colour/width/opacity) are merged into one
    /// round-joined stroke so the joint has no gap or diamond overlap; only the
    /// two outer ends carry square endpoint markers.
    /// </summary>
    private static bool IsOobGhostColumn(VividChartData v, int column, int keyCount)
        => TryFindOobTrackAt(v, column, keyCount, 0, out _);

    private static bool TryFindOobTrackAt(VividChartData v, int column, int keyCount, double beat, out VividOobTrack? track)
    {
        track = null;
        if (!v.OutOfBoundsPlacementEnabled) return false;
        foreach (var candidate in v.EffectiveOobTracks())
        {
            if (column != candidate.ColumnFor(keyCount)) continue;
            if (beat >= candidate.StartBeat - 1e-6 && beat <= candidate.EndBeat + 1e-6)
            {
                track = candidate;
                return true;
            }
        }
        return false;
    }

    private void DrawOobGhostLanes(DrawingContext context, TimelineGeometry geometry, double minimumBeat, double maximumBeat)
    {
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { OutOfBoundsPlacementEnabled: true } v }) return;
        var keyCount = Math.Max(1, session.Document.KeyCount);
        using var clip = context.PushClip(new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height)));
        var dash = new Pen(new SolidColorBrush(Color.FromArgb(120, 180, 210, 255)), 1.2,
            new DashStyle([4.0, 3.0], 0));
        foreach (var track in v.EffectiveOobTracks())
        {
            var y1 = YAtBeat(track.StartBeat, geometry);
            var y2 = YAtBeat(track.EndBeat, geometry);
            var top = Math.Max(0, Math.Min(y1, y2));
            var bottom = Math.Min(Bounds.Height, Math.Max(y1, y2));
            if (bottom - top < 1) continue;
            // Each segment has its own quarter-track slot and width (1/4..4/4
            // of a standard lane); left/right each support up to 10 standard
            // tracks = 40 quarter tracks.
            DrawOobGhostLane(context, geometry, track.ColumnFor(keyCount), top, bottom, dash,
                track.TintColor, track);
        }
    }

    /// <summary>
    /// Horizontal bounds of a track mask/tint decoration. Custom width is stored
    /// in quarter-lane slots (VividSubWidth, minimum 1 = 1/4 lane), starting at
    /// VividSubColumn inside the current lane; it works independently of the
    /// 16-track experiment switches. OOB decorations keep one whole OOB lane.
    /// </summary>
    private (double Left, double Right) VividDecalHorizontalBounds(
        ChartNote note,
        TimelineGeometry geometry,
        int? previewColumn = null)
    {
        var keyCount = Math.Max(1, geometry.KeyCount);
        if (note.BgFreeBounds && double.IsFinite(note.BgStartX) && note.BgStartWidth > 0 &&
            previewColumn == null)
        {
            // Arbitrary-placement decorations: normalized free center/width may
            // lie anywhere, including outside the official track.
            var freeTrackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var freeLeft = geometry.TrackLeft + (note.BgStartX - note.BgStartWidth / 2.0) * freeTrackWidth;
            return (freeLeft, freeLeft + note.BgStartWidth * freeTrackWidth);
        }
        var column = previewColumn ?? (note.OverflowColumn != 0 ? note.OverflowColumn : note.Lane);
        var laneLeft = geometry.TrackLeft + column * geometry.LaneWidth;
        if (column < 0 || column >= keyCount)
        {
            if (note.VividSubWidth > 0 && note.VividSubColumn is >= 0 and <= 3)
            {
                var oobSlot = geometry.LaneWidth / 4.0;
                var oobLeft = laneLeft + note.VividSubColumn * oobSlot;
                return (oobLeft, oobLeft + Math.Clamp(note.VividSubWidth, 1, 4) * oobSlot);
            }
            return (laneLeft, laneLeft + geometry.LaneWidth);
        }
        // Old/legacy decorations (no sub-column/width data) still fill one lane.
        if (note.VividSubWidth <= 0 && note.VividSubColumn < 0)
            return (laneLeft, laneLeft + geometry.LaneWidth);
        var slot = geometry.LaneWidth / 4.0;
        var startSlot = Math.Clamp(
            column * 4 + (note.VividSubColumn is >= 0 and <= 3 ? note.VividSubColumn : 0),
            0, Math.Max(0, keyCount * 4 - 1));
        var slots = Math.Clamp(
            note.VividSubWidth > 0 ? note.VividSubWidth : 1,
            1, Math.Max(1, keyCount * 4 - startSlot));
        var left = geometry.TrackLeft + startSlot * slot;
        return (left, left + slots * slot);
    }

    /// <summary>
    /// Tint decorations (kind 31) support separate front/back widths in quarter-lane
    /// units (DecalWidthStartQuarters/EndQuarters). Both widths are centered on the
    /// same lane center; masks and legacy notes keep a constant width.
    /// </summary>
    private (double Left, double Right, double EndLeft, double EndRight) VividDecalBoundsPair(
        ChartNote note, TimelineGeometry geometry, int? previewColumn = null)
    {
        var (left, right) = VividDecalHorizontalBounds(note, geometry, previewColumn);
        if (note.VividType != 31) return (left, right, left, right);
        var center = (left + right) / 2.0;
        var slot = geometry.LaneWidth / 4.0;
        var fallback = note.VividSubWidth > 0 ? note.VividSubWidth : 4;
        var frontQ = Math.Clamp(note.DecalWidthStartQuarters > 0 ? note.DecalWidthStartQuarters : fallback, 1, 16);
        var endQ = Math.Clamp(note.DecalWidthEndQuarters > 0 ? note.DecalWidthEndQuarters : fallback, 1, 16);
        var frontHalf = frontQ * slot / 2.0;
        var endHalf = endQ * slot / 2.0;
        return (center - frontHalf, center + frontHalf, center - endHalf, center + endHalf);
    }

    private void DrawVividTrackDecals(DrawingContext context, TimelineGeometry geometry)
    {
        if (session?.Document.IsVivid4Ksp != true) return;
        using var clip = context.PushClip(new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height)));
        var previewSteps = dragging ? previewBeatMove : new RelativeBeatMove(0, session.SnapDivision);
        // Tint first, then mask: a mask always has to erase everything below it,
        // including a tint note that occupies the same track block.
        foreach (var decalKind in new[] { 40, 31, 30 })
        {
            foreach (var note in session.Document.Notes)
            {
                if (note.IsDraft || note.VividType != decalKind) continue;
                if (hiddenGroups.Contains(note.Group)) continue;
                if (erasingStroke && erasedNoteIds.Contains(note.Id)) continue;
                var isPreview = dragging && session.Selection.Contains(note.Id);
                var column = ProEditorWorkspaceGeometry.GetColumn(note);
                var beat = note.Beat;
                var endBeat = note.EndBeat ??
                    BeatPosition.FromDouble(note.Beat.Value + 1.0 / Math.Max(1, session.SnapDivision));
                if (isPreview)
                {
                    column += previewLaneDelta;
                    if (column < geometry.MinimumColumn || column > geometry.MaximumColumn) continue;
                    try
                    {
                        beat = BasicChartEditingService.ApplyRelativeMove(note.Beat, previewSteps);
                        if (note.EndBeat.HasValue)
                            endBeat = BasicChartEditingService.ApplyRelativeMove(note.EndBeat.Value, previewSteps);
                    }
                    catch (Exception exception) when (IsExpectedEditException(exception)) { continue; }
                }
                // Decals are drawn on the same beat coordinates as the grid lines
                // (YAtBeat), never the note-anchor offset, so there is no seam
                // between a mask/tint and the beat cell it covers.
                var y1 = YAtBeat(beat.Value, geometry);
                var y2 = YAtBeat(endBeat.Value, geometry);
                var top = Math.Min(y1, y2);
                var bottom = Math.Max(y1, y2);
                if (bottom < 0 || top > Bounds.Height || bottom - top < 0.2) continue;
                var (frontLeft, frontRight, endLeft, endRight) = VividDecalBoundsPair(note, geometry, isPreview ? column : null);
                var laneLeft = frontLeft;
                var laneRight = frontRight;
                var decalMirrorX = note.VividType == 31 && note.VividCurve is >= 1 and <= 8 && note.VividDirection == 1;
                if (note.VividType == 40)
                {
                    DrawVividMediaDecoration(context, note, geometry, laneLeft, laneRight, top, bottom,
                        isSelected: session.Selection.Contains(note.Id),
                        isValidationIssue: validationIssueNoteIds.Contains(note.Id));
                    continue;
                }
                if (!string.IsNullOrEmpty(note.VividGlyph))
                {
                    DrawVividGlyphDecal(context, note, geometry, laneLeft, laneRight, top, bottom,
                        preview: isPreview,
                        isSelected: session.Selection.Contains(note.Id),
                        isValidationIssue: validationIssueNoteIds.Contains(note.Id));
                    continue;
                }
                Color? custom = VividNoteVisuals.ParseColor(note.VividColor ?? "#4C8DFF");
                var tintAlpha = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Clamp(note.VividOpacity, 0, 100) / 100.0), 0, 255);
                IBrush fill = note.VividType == 30
                    ? SurfaceBrush
                    : VividGradientBrush(note, tintAlpha / 255.0, reverse: true) ?? new SolidColorBrush(Color.FromArgb(tintAlpha, custom?.R ?? 76, custom?.G ?? 141, custom?.B ?? 255));
                var geometryParts = BuildVividDecalGeometries(
                    laneLeft, laneRight, top, bottom,
                    note.VividDirection, geometry, note.VividCurve,
                    note.BgWaveDensity, note.BgAmpBefore, note.BgAmpAfter,
                    frontLeft, frontRight, endLeft, endRight, decalMirrorX, note.VividType == 31);
                var decalCenterX = (laneLeft + laneRight) / 2.0;
                var decalCenterY = (top + bottom) / 2.0;
                using var basicDecalRotation = Math.Abs(note.VividAngle) > 0.01
                    ? context.PushTransform(
                        Matrix.CreateTranslation(-decalCenterX, -decalCenterY) *
                        Matrix.CreateRotation(note.VividAngle * Math.PI / 180.0) *
                        Matrix.CreateTranslation(decalCenterX, decalCenterY))
                    : default;
                if (note.VividType == 30)
                {
                    // A mask is a cut-out in the track, not an opaque black sticker.
                    // Expand its erase/reveal shape by ~0.8 screen pixels so grid
                    // and lane lines touching the mask boundary (and the shared
                    // seam between two adjacent masks) are hidden completely.
                    var seamY = (top + bottom) / 2;
                    var baseScale = Math.Abs(
                        PerspectiveXFromBase(laneLeft + 1, seamY, geometry) -
                        PerspectiveXFromBase(laneLeft, seamY, geometry));
                    var padX = 0.8 / Math.Max(0.2, baseScale);
                    var cutParts = BuildVividDecalGeometries(
                        frontLeft - padX, frontRight + padX,
                        top - 0.8, bottom + 0.8,
                        note.VividDirection, geometry, note.VividCurve,
                        note.BgWaveDensity, note.BgAmpBefore, note.BgAmpAfter,
                        frontLeft - padX, frontRight + padX, endLeft - padX, endRight + padX, decalMirrorX, false);
                    foreach (var part in cutParts)
                    {
                        // Erase the track surface, lane lines, beat lines, audio
                        // guides and tints under the cut-out with an opaque fill.
                        context.DrawGeometry(SurfaceBrush, null, part);
                        // Then reveal the chart illustration under the same
                        // cover-aligned image footprint; with no illustration the
                        // cut-out stays the editor surface colour.
                        if (chartBackgroundImage != null || editorBackgroundPlayer.HasMedia)
                        {
                            using (context.PushGeometryClip(part))
                                DrawChartBackground(context);
                        }
                    }
                }
                else
                {
                    foreach (var part in geometryParts)
                        context.DrawGeometry(fill, null, part);
                }
                if (session.Selection.Contains(note.Id) || validationIssueNoteIds.Contains(note.Id))
                {
                    var outline = validationIssueNoteIds.Contains(note.Id) ? ValidationIssuePen : SelectedNotePen;
                    foreach (var part in geometryParts)
                        context.DrawGeometry(null, outline, part);
                }
            }
        }
        EnsureMediaAnimationTimer();
    }

    private static StreamGeometry BuildVividPolygon(IReadOnlyList<Point> points)
    {
        var polygon = new StreamGeometry();
        using var g = polygon.Open();
        g.BeginFigure(points[0], true);
        for (var i = 1; i < points.Count; i++) g.LineTo(points[i]);
        g.EndFigure(true);
        return polygon;
    }

    /// <summary>
    /// Track-decoration shapes in base track coordinates, then mapped through
    /// the same perspective as tracks. 0 = full square; 1..4 are the four
    /// half-cell 45-degree triangles with the right angle at the top-left,
    /// bottom-left, top-right and bottom-right corner respectively. The old
    /// 1/4 four-corner shape is retired and no longer rendered.
    /// </summary>
    private List<StreamGeometry> BuildVividDecalGeometries(
        double laneLeft,
        double laneRight,
        double top,
        double bottom,
        int shape,
        TimelineGeometry geometry,
        double curve = 0,
        double waveDensity = 4,
        double ampBefore = 1,
        double ampAfter = 1,
        double startLeft = double.NaN,
        double startRight = double.NaN,
        double endLeft = double.NaN,
        double endRight = double.NaN,
        bool mirrorX = false,
        bool fillWidth = false)
    {
        Point P(double x, double y) => new(PerspectiveXFromBase(x, y, geometry), y);
        var result = new List<StreamGeometry>(1);
        var curveIndex = (int)Math.Round(Math.Clamp(curve, 0, 8));
        var hasVariableWidth = !double.IsNaN(startLeft) && !double.IsNaN(startRight) &&
                               !double.IsNaN(endLeft) && !double.IsNaN(endRight);
        // t=0 is the TOP of the decal (the later/end beat on the scrolling timeline)
        // and t=1 is the BOTTOM (the earlier/start beat). Front/start width therefore
        // belongs at eL/eR and back/end width at sL/sR. Getting this backwards made
        // front/back widths and curve direction appear swapped/corrupted.
        var sL = hasVariableWidth ? endLeft : laneLeft;
        var sR = hasVariableWidth ? endRight : laneRight;
        var eL = hasVariableWidth ? startLeft : laneLeft;
        var eR = hasVariableWidth ? startRight : laneRight;
        if (mirrorX && curveIndex == 0)
        {
            (sL, sR) = (sR, sL);
            (eL, eR) = (eR, eL);
        }
        if (curveIndex is 7 or 8 && bottom > top + 0.5)
        {
            // 音乐波形 (7) / 锯齿 (8) for mask & tint decals as well as background
            // shapes. They stay inside the same lane cell: one track split into
            // a waveform strip, never four duplicate tracks.
            var density = double.IsFinite(waveDensity) ? Math.Clamp(waveDensity, 1, 64) : 4;
            var ampStart = double.IsFinite(ampBefore) ? Math.Clamp(ampBefore, 0, 2) : 1;
            var ampEnd = double.IsFinite(ampAfter) ? Math.Clamp(ampAfter, 0, 2) : 1;
            var steps = Math.Clamp((int)Math.Ceiling(density * 40), 48, 1024);
            var left = new List<Point>(steps + 1);
            var right = new List<Point>(steps + 1);
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                var phase = density * t;
                var wave = curveIndex == 7
                    ? Math.Sin(phase * Math.PI * 2.0)
                    : 2.0 * Math.Abs(2.0 * (phase - Math.Floor(phase + 0.5))) - 1.0;
                if (mirrorX) wave = -wave;
                var localLeft = sL + (eL - sL) * t;
                var localRight = sR + (eR - sR) * t;
                var localWidth = Math.Max(1.0, localRight - localLeft);
                var localCenter = (localLeft + localRight) / 2.0;
                // Restore the original smooth waveform ribbon (full-width fill
                // turned the sine into jagged triangles along both edges).
                var amplitude = localWidth * 0.42;
                var halfBand = Math.Max(1.0, localWidth * 0.11);
                var amp = amplitude * (ampStart + (ampEnd - ampStart) * t);
                var center = localCenter + wave * amp;
                var y = top + (bottom - top) * t;
                left.Add(P(Math.Clamp(center - halfBand, localLeft, localRight), y));
                right.Add(P(Math.Clamp(center + halfBand, localLeft, localRight), y));
            }
            var polygon = new List<Point>(left.Count + right.Count);
            polygon.AddRange(left);
            for (var i = right.Count - 1; i >= 0; i--) polygon.Add(right[i]);
            result.Add(BuildVividPolygon(polygon));
            return result;
        }
        if (curveIndex >= 1 && bottom > top + 0.5)
        {
            // Mask/tint curve shapes: B/S/SO/SI and two-half combinations.
            // The strip center follows the selected curve from top to bottom
            // while staying inside the lane cell.
            var curveType = VividNoteStyle.ArcCurveTypes[Math.Clamp(curveIndex - 1, 0, VividNoteStyle.ArcCurveTypes.Length - 1)];
            const int steps = 24;
            var left = new List<Point>(steps + 1);
            var right = new List<Point>(steps + 1);
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                var p = DecalCurveProgress(curveType, t);
                if (mirrorX) p = 1.0 - p;
                var localLeft = sL + (eL - sL) * t;
                var localRight = sR + (eR - sR) * t;
                var localWidth = Math.Max(1.0, localRight - localLeft);
                var localCenter = (localLeft + localRight) / 2.0;
                // Same smooth curve ribbon used by the earlier mask/tint shapes.
                var halfBand = localWidth * 0.28;
                var amplitude = localWidth * 0.16;
                var center = localCenter + (p * 2.0 - 1.0) * amplitude;
                var y = top + (bottom - top) * t;
                left.Add(P(Math.Clamp(center - halfBand, localLeft, localRight), y));
                right.Add(P(Math.Clamp(center + halfBand, localLeft, localRight), y));
            }
            var polygon = new List<Point>(left.Count + right.Count);
            polygon.AddRange(left);
            for (var i = right.Count - 1; i >= 0; i--) polygon.Add(right[i]);
            result.Add(BuildVividPolygon(polygon));
            return result;
        }
        if (shape is < 0 or > 4) shape = 0;
        switch (shape)
        {
            case 1: // top-left: right angle at (left, top), hypotenuse from TR to BL
                result.Add(BuildVividPolygon([P(sL, top), P(sR, top), P(eL, bottom)]));
                break;
            case 2: // bottom-left: right angle at (left, bottom), hypotenuse from TL to BR
                result.Add(BuildVividPolygon([P(sL, top), P(eL, bottom), P(eR, bottom)]));
                break;
            case 3: // top-right: right angle at (right, top), hypotenuse from TL to BR
                result.Add(BuildVividPolygon([P(sL, top), P(sR, top), P(eR, bottom)]));
                break;
            case 4: // bottom-right: right angle at (right, bottom), hypotenuse from TR to BL
                result.Add(BuildVividPolygon([P(sR, top), P(eR, bottom), P(eL, bottom)]));
                break;
            default:
                result.Add(BuildVividPolygon([
                    P(sL, top), P(sR, top), P(eR, bottom), P(eL, bottom)
                ]));
                break;
        }
        return result;
    }

    private static double DecalCurveProgress(string curveType, double t)
    {
        static double Ease(string mode, double x) => mode switch
        {
            "S" => x,
            "SO" => 1 - Math.Pow(1 - x, 3),
            "SI" => x * x * x,
            _ => x * x * (3 - 2 * x)
        };
        t = Math.Clamp(t, 0, 1);
        var type = VividNoteStyle.NormalizeArcCurveType(curveType);
        if (type.Length == 4)
        {
            if (t < 0.5) return 0.5 * Ease(type[..2], t * 2);
            return 0.5 + 0.5 * Ease(type[2..], (t - 0.5) * 2);
        }
        return Ease(type, t);
    }

    private void DrawOobGhostLane(DrawingContext context, TimelineGeometry geometry, int column,
        double top, double bottom, Pen dash, string? tintColor = null, VividOobTrack? track = null)
    {
        var quarter = geometry.LaneWidth / 4.0;
        var x = geometry.TrackLeft + column * geometry.LaneWidth +
                (track == null ? 0 : Math.Clamp(track.SubColumn, 0, 3) * quarter);
        var laneWidth = track == null
            ? geometry.LaneWidth
            : Math.Clamp(track.WidthQuarters, 1, 4) * quarter;
        var rect = new Rect(x, top, laneWidth, bottom - top);
        if (rect.Right < geometry.GridLeft || rect.Left > geometry.GridRight) return;
        var topLeft = PerspectiveXFromBase(x, top, geometry);
        var topRight = PerspectiveXFromBase(x + laneWidth, top, geometry);
        var bottomRight = PerspectiveXFromBase(x + laneWidth, bottom, geometry);
        var bottomLeft = PerspectiveXFromBase(x, bottom, geometry);
        var polygon = new StreamGeometry();
        using (var g = polygon.Open())
        {
            g.BeginFigure(new Point(topLeft, top), true);
            g.LineTo(new Point(topRight, top));
            g.LineTo(new Point(bottomRight, bottom));
            g.LineTo(new Point(bottomLeft, bottom));
            g.EndFigure(true);
        }
        if (!string.IsNullOrWhiteSpace(tintColor) && VividNoteVisuals.ParseColor(tintColor) is { } tint)
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(95, tint.R, tint.G, tint.B)), null, polygon);
        // Dashed lane outline and label stay legible above the overall tint.
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(26, 150, 170, 255)), dash, polygon);
        // 16-track input: draw the same vertical 1/4 subdivision guides inside the
        // single OOB track (the track itself is never cloned into four tracks).
        if (track != null && (subColumnPlacementEnabled || session?.Document.Vivid?.Experimental1To20K == true))
        {
            var subPen = new Pen(new SolidColorBrush(Color.FromArgb(115, 180, 210, 220)), 0.75);
            var firstSlot = Math.Clamp(track.SubColumn, 0, 3);
            var lastSlot = Math.Min(4, firstSlot + Math.Clamp(track.WidthQuarters, 1, 4));
            for (var slot = firstSlot + 1; slot < lastSlot; slot++)
            {
                var sx = x + (slot - firstSlot) * quarter;
                if (sx < x + 0.01 || sx > x + laneWidth - 0.01) continue;
                context.DrawLine(subPen,
                    new Point(PerspectiveXFromBase(sx, top, geometry), top),
                    new Point(PerspectiveXFromBase(sx, bottom, geometry), bottom));
            }
        }
        if (hideOobLabels) return;
        var label = new FormattedText("超界 " + column, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), 9.5,
            new SolidColorBrush(Color.FromArgb(190, 205, 220, 255)));
        var topWidth = Math.Abs(topRight - topLeft);
        if (label.Width < topWidth + 10)
            context.DrawText(label, new Point((topLeft + topRight) / 2.0 - label.Width / 2.0, top + 3));
    }

    private void DrawOobPlacementPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!oobPlacing) return;
        var style = oobPlaceStyle.Normalized();
        var x = geometry.TrackLeft + oobPlaceColumn * geometry.LaneWidth;
        var y1 = YAtBeat(oobPlaceStartBeat.Value, geometry);
        var y2 = YAtBeat(oobPlaceCurrentBeat.Value, geometry);
        var c = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#9FB8FF");
        if (style.Kind is 30 or 31)
        {
            var startBeat = oobPlaceStartBeat;
            var endBeat = oobPlaceCurrentBeat;
            if (endBeat.CompareTo(startBeat) < 0) (startBeat, endBeat) = (endBeat, startBeat);
            if (endBeat.CompareTo(startBeat) == 0)
                endBeat = BeatPosition.FromDouble(startBeat.Value + 1.0 / Math.Max(1, session?.SnapDivision ?? 4));
            var top = Math.Min(YAtBeat(startBeat.Value, geometry), YAtBeat(endBeat.Value, geometry));
            var bottom = Math.Max(YAtBeat(startBeat.Value, geometry), YAtBeat(endBeat.Value, geometry));
            var previewFill = new SolidColorBrush(Color.FromArgb(style.Kind == 30 ? (byte)220 : (byte)130, c.R, c.G, c.B));
            foreach (var part in BuildVividDecalGeometries(x, x + geometry.LaneWidth, top, bottom,
                         style.Direction, geometry, style.Curve, style.BgWaveDensity, style.BgAmpBefore, style.BgAmpAfter,
                         double.NaN, double.NaN, double.NaN, double.NaN, false, style.Kind == 31))
                context.DrawGeometry(previewFill, new Pen(new SolidColorBrush(c), 1.2), part);
            return;
        }
        var brush = new SolidColorBrush(Color.FromArgb(130, c.R, c.G, c.B));
        if (style.Kind is 2 or 11 or 10 or 50 && Math.Abs(y2 - y1) > 3)
        {
            var rect = new Rect(x + 2, Math.Min(y1, y2), Math.Max(4, geometry.LaneWidth - 4), Math.Abs(y2 - y1));
            context.DrawRectangle(brush, new Pen(new SolidColorBrush(c), 1.2), rect, 3, 3);
        }
        else
        {
            var h = Math.Max(10, noteHeight * 0.82);
            var width = style.Kind is 21 ? geometry.LaneWidth * 2 - 4 : Math.Max(4, geometry.LaneWidth * Math.Clamp(style.Width, 1, 4) - 4);
            context.DrawRectangle(brush, new Pen(new SolidColorBrush(c), 1.2), new Rect(x + 2, y1 - h, width, h), 3, 3);
        }
    }

    private void FinishOobPlacement(Point point, TimelineGeometry geometry)
    {
        if (!oobPlacing || session == null) { oobPlacing = false; return; }
        oobPlacing = false;
        ReleaseInteractionCapture();
        oobPlaceCurrentBeat = PointerToNoteBeat(point.Y);
        var start = oobPlaceStartBeat;
        var end = oobPlaceCurrentBeat;
        if (end.CompareTo(start) < 0) (start, end) = (end, start);
        var style = oobPlaceStyle.Normalized();
        var kind = style.Kind;
        var keyCount = Math.Max(1, session.Document.KeyCount);
        var column = oobPlaceColumn;
        var xNorm = (column + 0.5) / keyCount;
        var id = Guid.NewGuid();
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = id, Beat = start, VividType = kind, VividWidth = style.Width,
                VividStrict = style.Strict, VividMine = style.Mine, VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividPlaySound = style.PlaySound, VividOpacity = style.Opacity, VividDirection = style.Direction,
                VividAngle = style.Angle, VividCurve = style.Curve, VividFlickGlobalColor = style.FlickGlobalColor,
                VividShowExLabel = style.ShowExLabel, OverflowColumn = column,
                VividSubColumn = oobPlaceSubColumn,
                VividSubWidth = oobPlaceWidthQuarters,
                Lane = Math.Clamp(column, 0, keyCount - 1),
                SdvxFreePlacement = kind is 20 or 22 or 23 ? true : style.SdvxFreePlacement,
                SdvxOutOfBounds = kind is 20 or 22, SdvxSeamless = style.SdvxSeamless,
                SdvxEffect = style.Kind == 23 ? 0 : style.SdvxEffect,
                SdvxEffectMask = style.Kind == 23 ? 0 : style.EffectiveSdvxEffectMask,
                SdvxEffectStrength = style.SdvxEffectStrength,
                SdvxWidthLanes = style.SdvxWidthLanes, SdvxOpacity = style.SdvxOpacity,
                SdvxCurveType = style.SdvxCurveType
            };
            if (kind is 30 or 31)
            {
                // One click masks/tints the current subdivision cell; dragging
                // paints a multi-cell strip along the OOB lane.
                note.EndBeat = end.CompareTo(start) > 0
                    ? end
                    : BeatPosition.FromDouble(start.Value + 1.0 / Math.Max(1, session.SnapDivision));
                note.VividWidth = 1;
                note.VividSubColumn = oobPlaceSubColumn;
                note.VividSubWidth = oobPlaceWidthQuarters;
                note.Lane = ((column % keyCount) + keyCount) % keyCount;
            }
            else if (kind == 50)
                note.EndBeat = end.CompareTo(start) > 0 ? end : BeatPosition.FromDouble(start.Value + 4);
            else if (kind is 2 or 11)
                note.EndBeat = end.CompareTo(start) > 0 ? end : BeatPosition.FromDouble(start.Value + 0.25);
            else if (kind == 21)
            {
                note.EndBeat = end.CompareTo(start) > 0 ? end : null;
                note.VividWidth = 2;
            }
            else if (kind is 20 or 22)
            {
                note.EndBeat = start;
                note.BgStartX = note.BgEndX = xNorm;
                note.BgStartWidth = note.BgEndWidth = Math.Clamp(style.SdvxWidthLanes, 0.25, 4) / 4.0;
                note.BgFreeBounds = true;
            }
            else if (kind == 23)
            {
                note.EndBeat = null;
                note.BgStartX = note.BgEndX = xNorm;
                note.BgStartWidth = note.BgEndWidth = Math.Clamp(style.SdvxWidthLanes, 0.25, 4) / 4.0;
            }
            else if (kind == 10)
            {
                note.EndBeat = end.CompareTo(start) > 0 ? end : null;
                // Default OOB background decoration fills only the virtual lane
                // it was placed in (1/keyCount of the official track width), not
                // the whole track. Custom widths and node shapes remain editable.
                var widthFraction = 1.0 / keyCount;
                note.VividWidth = 1;
                note.BgStartX = note.BgEndX = xNorm;
                note.BgStartWidth = note.BgEndWidth = widthFraction;
                note.BgFreeBounds = true;
                note.BgCurveBefore = 0;
                note.BgCurveAfter = 0;
                note.BgNodes =
                [
                    new VividBgNode { Beat = start.Value, X = xNorm, Width = widthFraction, CurveAfter = 0 },
                    new VividBgNode { Beat = (note.EndBeat ?? start).Value, X = xNorm, Width = widthFraction, CurveAfter = 0 }
                ];
            }
            document.Notes.Add(note);
        });
        session.Selection.Clear();
        session.Selection.Add(id);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        var displayedEnd = kind is 30 or 31 && end.CompareTo(start) <= 0
            ? BeatPosition.FromDouble(start.Value + 1.0 / Math.Max(1, session.SnapDivision))
            : end;
        StatusChanged?.Invoke(this, kind is 30 or 31
            ? $"已在超界轨道 {column} 放置{(kind == 30 ? "遮蔽" : "染色")}（拍 {start}–{displayedEnd}）"
            : $"已在虚影轨道 {column} 放置音符（拍 {start}–{end}）");
        InvalidateVisual();
    }

    private void FinishOobTrackDrag(Point point, TimelineGeometry geometry)
    {
        if (!oobTrackDragging || session == null) { oobTrackDragging = false; return; }
        oobTrackDragging = false;
        ReleaseInteractionCapture();
        oobTrackDragCurrentBeat = PointerToNoteBeat(point.Y);
        var startBeat = Math.Min(oobTrackDragStartBeat.Value, oobTrackDragCurrentBeat.Value);
        var endBeat = Math.Max(oobTrackDragStartBeat.Value, oobTrackDragCurrentBeat.Value);
        if (endBeat - startBeat < 1e-6)
            endBeat = startBeat + 1.0 / Math.Max(1, session.SnapDivision);
        var side = oobTrackDragSide;
        var position = Math.Clamp(oobTrackDragPosition, 1, VividChartData.MaxOverflowColumnsPerSide);
        var subColumn = Math.Clamp(OobTrackDragSubColumn, 0, 3);
        var widthQuarters = Math.Clamp(OobTrackDragWidthQuarters, 1, 4);
        if (!session.CanEditNotes || session.IsReadOnly) return;
        session.Mutate(document =>
        {
            var vivid = document.Vivid;
            if (vivid == null) return;
            vivid.OutOfBoundsPlacementEnabled = true;
            var track = new VividOobTrack
            {
                Side = side,
                Position = position,
                SubColumn = subColumn,
                WidthQuarters = widthQuarters
            };
            track.SetStartBeat(startBeat);
            track.SetEndBeat(endBeat);
            vivid.OutOfBoundsTracks.Add(track);
        });
        StatusChanged?.Invoke(this,
            $"已拖动添加超界轨道：{(side < 0 ? "左侧" : "右侧")}第 {position} 轨（槽位 {subColumn + 1}/4，宽度 {widthQuarters}/4，拍 {VividBeatPoint.FormatDisplay(startBeat)} → {VividBeatPoint.FormatDisplay(endBeat)}）");
        InvalidateVisual();
    }

    private void DrawOobTrackDragPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!oobTrackDragging) return;
        var startBeat = Math.Min(oobTrackDragStartBeat.Value, oobTrackDragCurrentBeat.Value);
        var endBeat = Math.Max(oobTrackDragStartBeat.Value, oobTrackDragCurrentBeat.Value);
        if (endBeat - startBeat < 1e-6) endBeat = startBeat + 1.0 / Math.Max(1, session?.SnapDivision ?? 4);
        var track = new VividOobTrack
        {
            Side = oobTrackDragSide,
            Position = Math.Clamp(oobTrackDragPosition, 1, VividChartData.MaxOverflowColumnsPerSide),
            SubColumn = Math.Clamp(OobTrackDragSubColumn, 0, 3),
            WidthQuarters = Math.Clamp(OobTrackDragWidthQuarters, 1, 4)
        };
        var (left, width) = OobTrackBounds(track, geometry);
        var y1 = YAtBeat(startBeat, geometry);
        var y2 = YAtBeat(endBeat, geometry);
        var top = Math.Min(y1, y2);
        var bottom = Math.Max(y1, y2);
        if (bottom - top < 2) bottom = top + 2;
        var x1 = PerspectiveXFromBase(left, top, geometry);
        var x2 = PerspectiveXFromBase(left + width, top, geometry);
        var x3 = PerspectiveXFromBase(left + width, bottom, geometry);
        var x4 = PerspectiveXFromBase(left, bottom, geometry);
        var polygon = new StreamGeometry();
        using (var g = polygon.Open())
        {
            g.BeginFigure(new Point(x1, top), true);
            g.LineTo(new Point(x2, top));
            g.LineTo(new Point(x3, bottom));
            g.LineTo(new Point(x4, bottom));
            g.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(75, 180, 150, 255)),
            new Pen(new SolidColorBrush(Color.Parse("#CBA8FF")), 1.6), polygon);
    }

    private void DrawSdvxArcChain(DrawingContext context, TimelineGeometry geometry, ChartNote note,
        VividNoteStyle style, bool isSelected, bool isValidationIssue)
    {
        var arcs = sdvxArcRenderList;
        if (arcs.Count == 0) arcs = [note];
        // If another arc connects into this one, the chain head renders it.
        foreach (var other in arcs)
            if (SdvxArcsLink(other, note)) return;

        var chain = new List<ChartNote> { note };
        var guard = 0;
        var current = note;
        while (guard++ < 200)
        {
            ChartNote? next = null;
            foreach (var candidate in arcs)
                if (SdvxArcsLink(current, candidate)) { next = candidate; break; }
            if (next == null || chain.Contains(next)) break;
            chain.Add(next);
            current = next;
        }

        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var points = new List<Point>();
        var first = chain[0];
        var firstX = double.IsFinite(first.BgStartX) ? first.BgStartX : 0.5;
        points.Add(new Point(geometry.TrackLeft + firstX * trackWidth, YAtBeat(first.Beat.Value, geometry)));
        foreach (var arc in chain)
        {
            var endX = double.IsFinite(arc.BgEndX) ? arc.BgEndX
                : (double.IsFinite(arc.BgStartX) ? arc.BgStartX : 0.5);
            var endBeat = (arc.EndBeat ?? arc.Beat).Value;
            var p = new Point(geometry.TrackLeft + endX * trackWidth, YAtBeat(endBeat, geometry));
            var arcCurve = VividNoteStyle.FromNote(arc).SdvxCurveType;
            if (arc.VividType == 22 || (arc.VividType == 20 && arcCurve != "B"))
                AppendArciveCurvePoints(points, points[^1], p, arcCurve);
            else if (points.Count == 0 || Math.Abs(points[^1].X - p.X) > 0.1 || Math.Abs(points[^1].Y - p.Y) > 0.1)
                points.Add(p);
        }
        if (points.Count < 2) return;

        var c = SdvxArcColor(style.Color, 0.5);
        var thickness = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
        var opacity = Math.Clamp(style.SdvxOpacity, 5, 100) / 100.0;
        var anyOutOfBounds = chain.Any(a => a.SdvxOutOfBounds);
        bool anySelected = isSelected || chain.Any(a => session?.Selection.Contains(a.Id) == true);
        using var clip = context.PushClip(anyOutOfBounds
            ? new Rect(-100000, -100000, 200000, 200000)
            : new Rect(geometry.TrackLeft, 0, trackWidth, Math.Max(1, Bounds.Height)));

        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(points[0], false);
            for (var i = 1; i < points.Count; i++) ctx.LineTo(points[i]);
            ctx.EndFigure(false);
        }
        // Selected halo (behind the beam).
        if (anySelected || isValidationIssue)
        {
            var halo = isValidationIssue ? Colors.OrangeRed : Color.Parse("#FFB8D9");
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(210, halo.R, halo.G, halo.B)),
                thickness + 5, lineCap: PenLineCap.Flat, lineJoin: PenLineJoin.Round), path);
        }
        // Glow, body and core: one stroke through the whole chain; Round join
        // closes the bend at each joint, Flat caps keep the outer ends square.
        var glowAlpha = (byte)Math.Clamp(70 * opacity, 16, 80);
        var bodyAlpha = (byte)Math.Clamp(255 * opacity, 70, 250);
        context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(glowAlpha, c.R, c.G, c.B)),
            thickness + 10, lineCap: PenLineCap.Flat, lineJoin: PenLineJoin.Round), path);
        context.DrawGeometry(null, new Pen(VividGradientBrush(note, bodyAlpha / 255.0) ?? new SolidColorBrush(Color.FromArgb(bodyAlpha, c.R, c.G, c.B)),
            thickness, lineCap: PenLineCap.Flat, lineJoin: PenLineJoin.Round), path);
        context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(190 * opacity, 50, 210), 255, 255, 255)),
            Math.Max(1.2, thickness * 0.16), lineCap: PenLineCap.Flat, lineJoin: PenLineJoin.Round), path);
        // Square endpoint markers only at the two outer ends of the chain.
        var fillColor = Color.FromArgb((byte)Math.Clamp(240 * opacity, 60, 245), c.R, c.G, c.B);
        context.DrawRectangle(new SolidColorBrush(fillColor), new Pen(Brushes.White, 1.2),
            new Rect(points[0].X - 4, points[0].Y - 4, 8, 8));
        context.DrawRectangle(new SolidColorBrush(fillColor), new Pen(Brushes.White, 1.2),
            new Rect(points[^1].X - 4, points[^1].Y - 4, 8, 8));
        if (chain.Any(a => a.SdvxEffect > 0))
        {
            var badge = new FormattedText("♪", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), Math.Max(9, thickness * 0.8),
                new SolidColorBrush(Color.Parse("#FFF6D8")));
            context.DrawText(badge, new Point(points[0].X + thickness * 0.5, points[0].Y - badge.Height - 2));
        }
    }

    private void DrawSdvxArc(DrawingContext context, TimelineGeometry geometry, ChartNote note, VividNoteStyle style, bool isSelected, bool isValidationIssue)
    {
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var startX = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5;
        var endX = double.IsFinite(note.BgEndX) ? note.BgEndX : startX;
        var x1 = geometry.TrackLeft + startX * trackWidth;
        var x2 = geometry.TrackLeft + endX * trackWidth;
        var y1 = YAtBeat(note.Beat.Value, geometry);
        var y2 = YAtBeat((note.EndBeat ?? note.Beat).Value, geometry);
        var c = SdvxArcColor(style.Color, 0.5);
        var thickness = Math.Max(5, style.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth);
        var opacity = Math.Clamp(style.SdvxOpacity, 5, 100) / 100.0;
        var outOfBounds = style.SdvxOutOfBounds;
        using var clip = context.PushClip(outOfBounds
            ? new Rect(-100000, -100000, 200000, 200000)
            : new Rect(geometry.TrackLeft, 0, trackWidth, Math.Max(1, Bounds.Height)));
        // Square beam: a flat quad from start to end (B curve is linear in
        // beat/X; horizontal arcs have y1 == y2). Opacity comes from SdvxOpacity
        // (default 50%) and the colour is always the user-selected colour.
        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var halfW = thickness / 2.0;
        if (length > 0.5)
        {
            var nx = -dy / length * halfW;
            var ny = dx / length * halfW;
            var quad = new StreamGeometry();
            using (var ctx = quad.Open())
            {
                ctx.BeginFigure(new Point(x1 + nx, y1 + ny), true);
                ctx.LineTo(new Point(x2 + nx, y2 + ny));
                ctx.LineTo(new Point(x2 - nx, y2 - ny));
                ctx.LineTo(new Point(x1 - nx, y1 - ny));
                ctx.EndFigure(true);
            }
            // glow (still square-ish, flat-edged quad slightly wider)
            if (opacity > 0.3)
            {
                var glowW = halfW * 1.45;
                var gnx = -dy / length * glowW;
                var gny = dx / length * glowW;
                var glowGeo = new StreamGeometry();
                using (var gtx = glowGeo.Open())
                {
                    gtx.BeginFigure(new Point(x1 + gnx, y1 + gny), true);
                    gtx.LineTo(new Point(x2 + gnx, y2 + gny));
                    gtx.LineTo(new Point(x2 - gnx, y2 - gny));
                    gtx.LineTo(new Point(x1 - gnx, y1 - gny));
                    gtx.EndFigure(true);
                }
                context.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(55 * opacity, 10, 70), c.R, c.G, c.B)), null, glowGeo);
            }
            context.DrawGeometry(VividGradientBrush(note, Math.Clamp(235 * opacity, 40, 245) / 255.0)
                    ?? new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(235 * opacity, 40, 245), c.R, c.G, c.B)),
                new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(220 * opacity, 40, 235), 255, 255, 255)), 1.1), quad);
            // white core line (square ends)
            var core = new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(150 * opacity, 30, 180), 255, 255, 255)),
                Math.Max(1.2, thickness * 0.16), lineCap: PenLineCap.Flat);
            context.DrawLine(core, new Point(x1, y1), new Point(x2, y2));
        }
        // Square endpoint markers (start omitted when seamless reads as a joined beam).
        if (!style.SdvxSeamless)
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(240 * opacity, 60, 245), c.R, c.G, c.B)), new Pen(Brushes.White, 1.2),
                new Rect(x1 - 4, y1 - 4, 8, 8));
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(240 * opacity, 60, 245), c.R, c.G, c.B)), new Pen(Brushes.White, 1.2),
            new Rect(x2 - 4, y2 - 4, 8, 8));
        if (style.SdvxEffect > 0)
        {
            var badge = new FormattedText("♪", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), Math.Max(9, thickness * 0.8),
                new SolidColorBrush(Color.Parse("#FFF6D8")));
            context.DrawText(badge, new Point(x1 + thickness * 0.5, y1 - badge.Height - 2));
        }
        if (isSelected || isValidationIssue)
        {
            var outline = isValidationIssue ? ValidationIssuePen : SelectedNotePen;
            context.DrawLine(new Pen(new SolidColorBrush(isValidationIssue ? Colors.OrangeRed : Color.Parse("#FFB8D9")), 1.5),
                new Point(x1, y1 - thickness * 0.5 - 3), new Point(x2, y2 - thickness * 0.5 - 3));
            context.DrawLine(new Pen(new SolidColorBrush(isValidationIssue ? Colors.OrangeRed : Color.Parse("#FFB8D9")), 1.5),
                new Point(x1, y1 + thickness * 0.5 + 3), new Point(x2, y2 + thickness * 0.5 + 3));
        }
    }

    private void DrawSdvxBigNote(DrawingContext context, TimelineGeometry geometry, ChartNote note, double widthPx, bool isSelected, bool isValidationIssue, VividNoteStyle style)
    {
        var span = 2;
        var lane = Math.Clamp(note.Lane, 0, Math.Max(0, geometry.KeyCount - 2));
        var lanePad = Math.Max(1.0, geometry.LaneWidth * 0.012);
        var left = geometry.TrackLeft + lane * geometry.LaneWidth + lanePad;
        var width = Math.Max(4, geometry.LaneWidth * span - lanePad * 2);
        var plateHeight = Math.Max(10.0, noteHeight * 0.82);
        var headY = YAtBeat(note.Beat.Value, geometry);
        var custom = VividNoteVisuals.ParseColor(style.Color);
        var baseColor = custom ?? Color.Parse("#FF9A2E");
        var opacity = Math.Clamp(style.SdvxOpacity, 5, 100) / 100.0;
        var selectedPen = isValidationIssue ? ValidationIssuePen : SelectedNotePen;
        var selectedBrush = isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush;
        if (note.EndBeat.HasValue && note.EndBeat.Value.CompareTo(note.Beat) > 0)
        {
            var tailY = YAtBeat(note.EndBeat.Value.Value, geometry);
            var top = Math.Min(headY, tailY);
            var bottom = Math.Max(headY, tailY);
            var body = new Rect(left, top, width, Math.Max(plateHeight * 0.8, bottom - top));
            var bodyColor = Color.FromArgb((byte)Math.Clamp(210 * opacity, 40, 220), baseColor.R, baseColor.G, baseColor.B);
            // Square corners (no rounding) for the SDVX block style.
            context.DrawRectangle(new SolidColorBrush(bodyColor), new Pen(new SolidColorBrush(VividNoteVisuals.Darker(baseColor, 0.35)), 1.4), body);
            var headRect = new Rect(left, headY - plateHeight, width, plateHeight);
            var headColor = Color.FromArgb((byte)Math.Clamp(255 * opacity, 60, 255),
                VividNoteVisuals.Lighten(baseColor, 0.18).R, VividNoteVisuals.Lighten(baseColor, 0.18).G, VividNoteVisuals.Lighten(baseColor, 0.18).B);
            context.DrawRectangle(new SolidColorBrush(headColor), new Pen(new SolidColorBrush(Color.Parse("#FFE7C4")), 1.4), headRect);
            DrawSdvxBigLabel(context, headRect, style);
            if (isSelected || isValidationIssue)
                context.DrawRectangle(selectedBrush, selectedPen, new Rect(left - 2, top - plateHeight * 0.3 - 2, width + 4, Math.Max(plateHeight, bottom - top) + plateHeight * 0.3 + 4));
            return;
        }
        var rect = new Rect(left, headY - plateHeight, width, plateHeight);
        var fill = Color.FromArgb((byte)Math.Clamp(255 * opacity, 60, 255), baseColor.R, baseColor.G, baseColor.B);
        context.DrawRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(VividNoteVisuals.Darker(baseColor, 0.35)), 1.6), rect);
        DrawSdvxBigLabel(context, rect, style);
        if (isSelected || isValidationIssue)
            context.DrawRectangle(selectedBrush, selectedPen, rect.Inflate(2));
    }

    private static void DrawSdvxBigLabel(DrawingContext context, Rect rect, VividNoteStyle style)
    {
        var text = new FormattedText("FX", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), Math.Max(9, rect.Height * 0.42),
            new SolidColorBrush(Color.Parse("#FFF8EE")));
        if (rect.Width >= text.Width + 8)
            context.DrawText(text, new Point(rect.Center.X - text.Width / 2, rect.Center.Y - text.Height / 2));
    }

    private static double DistancePointToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len2 = dx * dx + dy * dy;
        if (len2 <= 1e-9) return Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1));
        var t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / len2, 0, 1);
        var cx = x1 + t * dx;
        var cy = y1 + t * dy;
        return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
    }

    private void DrawVividBackgroundHandles(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null || !session.Document.IsVivid4Ksp || vividBackgroundFocusId is not { } id) return;
        var note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == id && candidate.VividBackground);
        if (note == null)
        {
            vividBackgroundFocusId = null;
            return;
        }
        var style = VividNoteStyle.FromNote(note);
        var span = Math.Clamp(style.Width, 1, 4);
        var lane = Math.Clamp(note.Lane, 0, 4 - span);
        var keyCount = Math.Max(1, geometry.KeyCount);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var fallback = note.OverflowColumn != 0
            ? (note.OverflowColumn + 0.5) / keyCount
            : (lane + span / 2.0) / keyCount;
        var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : fallback;
        var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
        var startX = geometry.TrackLeft + sx * trackWidth;
        var endX = geometry.TrackLeft + ex * trackWidth;
        if (note.BgNodes is { Count: >= 2 })
        {
            for (var i = 0; i < note.BgNodes.Count; i++)
            {
                var node = note.BgNodes[i];
                var center = new Point(geometry.TrackLeft + node.X * trackWidth, YAtBeat(node.Beat, geometry));
                if (vividBgEndDragging && vividBgEndNoteId == note.Id && vividBgNodeIndex == i)
                    center = vividBgNodeCurrentPoint;
                DrawBackgroundHandle(context, center,
                    i == note.BgNodes.Count - 1 ? Color.Parse("#9FC0FF") : Color.Parse("#FFB3CE"), (i + 1).ToString());
            }
        }
        else
        {
            var startY = YAtBeat(note.Beat.Value, geometry);
            var endY = YAtBeat((note.EndBeat ?? note.Beat).Value, geometry);
            DrawBackgroundHandle(context, new Point(startX, startY), Color.Parse("#FFB3CE"), "起");
            DrawBackgroundHandle(context, new Point(endX, endY), Color.Parse("#9FC0FF"), "终");
        }
    }

    private static void DrawBackgroundHandle(DrawingContext context, Point center, Color fill, string label)
    {
        context.DrawEllipse(new SolidColorBrush(fill),
            new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), center, 8.5, 8.5);
        context.DrawEllipse(new SolidColorBrush(Color.Parse("#1B2024")), null, center, 4.6, 4.6);
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 9,
            new SolidColorBrush(Color.Parse("#FFFFFF")));
        context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    }

    private bool TryHitVividBackgroundHandle(Point point, TimelineGeometry geometry, out ChartNote note, out int kind)
    {
        note = null!;
        kind = -1;
        if (session == null || vividBackgroundFocusId is not { } id) return false;
        var candidate = session.Document.Notes.FirstOrDefault(item => item.Id == id && item.VividBackground);
        if (candidate == null)
        {
            vividBackgroundFocusId = null;
            return false;
        }
        var style = VividNoteStyle.FromNote(candidate);
        var span = Math.Clamp(style.Width, 1, 4);
        var lane = Math.Clamp(candidate.Lane, 0, 4 - span);
        var keyCount = Math.Max(1, geometry.KeyCount);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var fallback = candidate.OverflowColumn != 0
            ? (candidate.OverflowColumn + 0.5) / keyCount
            : (lane + span / 2.0) / keyCount;
        var sx = double.IsFinite(candidate.BgStartX) ? candidate.BgStartX : fallback;
        var ex = double.IsFinite(candidate.BgEndX) ? candidate.BgEndX : sx;
        if (candidate.BgNodes is { Count: >= 2 })
        {
            for (var i = 0; i < candidate.BgNodes.Count; i++)
            {
                var node = candidate.BgNodes[i];
                var center = new Point(geometry.TrackLeft + node.X * trackWidth, YAtBeat(node.Beat, geometry));
                if (Math.Abs(point.X - center.X) <= 13 && Math.Abs(point.Y - center.Y) <= 13)
                {
                    note = candidate;
                    kind = i;
                    return true;
                }
            }
        }
        else
        {
            var start = new Point(geometry.TrackLeft + sx * trackWidth, YAtBeat(candidate.Beat.Value, geometry));
            var end = new Point(geometry.TrackLeft + ex * trackWidth, YAtBeat((candidate.EndBeat ?? candidate.Beat).Value, geometry));
            if (Math.Abs(point.X - start.X) <= 13 || Math.Abs(point.X - end.X) <= 13)
            {
                if (Math.Abs(point.Y - end.Y) <= 13) { note = candidate; kind = 1; return true; }
                if (Math.Abs(point.Y - start.Y) <= 13) { note = candidate; kind = 0; return true; }
            }
        }
        return false;
    }

    private void PlaceSkyNote(Point point, TimelineGeometry geometry, VividNoteStyle style)
    {
        if (session == null || session.IsReadOnly || !session.CanEditNotes) return;
        if (!CanBeginNoteEdit("放置天键")) return;
        if (!ProEditorWorkspaceGeometry.IsOfficialColumn(WorkspaceColumnAtX(point.X, geometry, point.Y), session.Document.KeyCount))
        {
            // 天键可以放在轨道任意 X，包括列间中缝；只限制在 4 轨范围内。
            if (point.X < geometry.TrackLeft - 2 || point.X > geometry.TrackRight + 2) return;
        }
        var beat = PointerToNoteBeat(point.Y);
        var x = Math.Clamp(SdvxRawX(point, geometry), 0, 1);
        var widthLanes = Math.Clamp(style.SdvxWidthLanes <= 0 ? 1 : style.SdvxWidthLanes, 0.25, 4);
        foreach (var existing in session.Document.Notes)
        {
            if (existing.IsDraft || existing.VividType != 23) continue;
            var ex = double.IsFinite(existing.BgStartX) ? existing.BgStartX : (existing.Lane + 0.5) / 4.0;
            if (Math.Abs(existing.Beat.Value - beat.Value) < 0.001 && Math.Abs(ex - x) < 0.002 &&
                Math.Abs(existing.SdvxWidthLanes - widthLanes) < 0.01)
            {
                StatusChanged?.Invoke(this, "该位置已有完全重叠的天键，不能在完全相同的位置再放一个。");
                return;
            }
        }
        var id = Guid.NewGuid();
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = id, Beat = beat, EndBeat = null, VividType = 23, VividWidth = 1,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "", VividPlaySound = style.PlaySound, VividOpacity = style.Opacity,
                BgStartX = x, BgEndX = x, BgStartWidth = widthLanes / 4.0, BgEndWidth = widthLanes / 4.0,
                BgCurveBefore = 0, BgCurveAfter = 0, BgFreeBounds = false, BgNodes = null,
                SdvxFreePlacement = true, SdvxOutOfBounds = false, SdvxSeamless = false,
                SdvxEffect = 0, SdvxEffectStrength = 100, SdvxWidthLanes = widthLanes,
                SdvxOpacity = style.SdvxOpacity, SdvxCurveType = "B"
            };
            note.Lane = Math.Clamp((int)Math.Floor(x * 4), 0, 3);
            document.Notes.Add(note);
        });
        session.Selection.Clear();
        session.Selection.Add(id);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, $"已创建天键：任意 X {x:0.###} · 拍 {beat}（只有同拍同 X 同宽才算重叠）");
        InvalidateVisual();
    }

    private void DrawSkyNote(DrawingContext context, TimelineGeometry geometry, ChartNote note,
        VividNoteStyle style, bool isSelected, bool isValidationIssue)
    {
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var x = double.IsFinite(note.BgStartX) ? note.BgStartX : (note.Lane + 0.5) / 4.0;
        var cx = geometry.TrackLeft + x * trackWidth;
        var widthPx = Math.Max(6, Math.Clamp(style.SdvxWidthLanes, 0.25, 4) / 4.0 * trackWidth);
        var plateHeight = Math.Max(11.0, noteHeight * 0.86);
        var top = YAtBeat(note.Beat.Value, geometry) - plateHeight;
        var rect = new Rect(cx - widthPx / 2.0, top, widthPx, plateHeight);
        var c = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#8FE7FF");
        var opacity = Math.Clamp(style.SdvxOpacity, 5, 100) / 100.0;
        // A sky note is visually distinct: rounded capsule + centre diamond + sky glow.
        var glow = new Rect(rect.X - 4, rect.Y - 4, rect.Width + 8, rect.Height + 8);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(70 * opacity, 18, 80), c.R, c.G, c.B)),
            null, glow, 7, 7);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(230 * opacity, 55, 245), c.R, c.G, c.B)),
            new Pen(new SolidColorBrush(Color.Parse("#F7FDFF")), 1.25), rect, 5, 5);
        var d = Math.Min(rect.Height * 0.32, rect.Width * 0.22);
        var center = new Point(cx, rect.Y + rect.Height / 2.0);
        var diamond = new StreamGeometry();
        using (var g = diamond.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - d), true);
            g.LineTo(new Point(center.X + d, center.Y));
            g.LineTo(new Point(center.X, center.Y + d));
            g.LineTo(new Point(center.X - d, center.Y));
            g.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(240, 255, 255, 255)), null, diamond);
        if (isSelected || isValidationIssue)
            context.DrawRectangle(null, isValidationIssue ? ValidationIssuePen : SelectedNotePen,
                new Rect(rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4), 6, 6);
    }

    private void DrawVividNote(
        DrawingContext context,
        TimelineGeometry geometry,
        ChartNote note,
        int lane,
        BeatPosition beat,
        BeatPosition? endBeat,
        bool isSelected,
        bool isValidationIssue)
    {
        var style = VividNoteStyle.FromNote(note);
        var suppressOutline = note.VividNoOutline;
        if (style.Kind is 30 or 31) return;
        var span = Math.Clamp(style.Width, 1, 4);
        var isOverflowNote = note.OverflowColumn != 0 &&
            session?.Document.Vivid is { OutOfBoundsPlacementEnabled: true };
        // Use the same horizontal layout for rendering and hit testing so every
        // lane of a bumper / stretched note is both visible and selectable.
        var noteLayout = VividNoteHorizontalBounds(note, geometry, lane);
        var usesSubColumnLayout = note.VividSubWidth > 0 ||
            (span == 1 && note.VividSubColumn is >= 0 and <= 3);
        var lanePad = usesSubColumnLayout
            ? Math.Max(0.7, geometry.LaneWidth / 4.0 * 0.035)
            : Math.Max(1.0, geometry.LaneWidth * 0.012);
        var left = noteLayout.Left + lanePad;
        var width = Math.Max(3, noteLayout.Right - noteLayout.Left - lanePad * 2);
        var plateHeight = Math.Max(10.0, noteHeight * 0.82);
        var headY = NoteYAtBeat(beat, geometry);
        var headLineY = YAtBeat(beat.Value, geometry);

        // Raised-camera perspective: notes farther from the judgement line are
        // smaller and pulled toward track center. Optional VSM editor preview
        // adds beat jitter, per-note alpha/rotation and yoffset/wave here.
        var perspectiveScale = PerspectiveScaleAtY(headY, geometry);
        var preview = EditorPreviewOrNull();
        var vsmState = preview?.EvaluateVsmAtBeat(CurrentBeat);
        var jitterX = VsmBeatJitterX(beat.Value, vsmState, preview);
        var rotationDegrees = vsmState?.NoteRotation ?? 0;
        var vsmYOffset = vsmState != null
            ? vsmState.YOffset + vsmState.Wave * Math.Sin(CurrentBeat * Math.PI)
            : 0;
        var noteCenterX = left + width / 2.0;
        var perspectiveCenter = PerspectiveCenterX(geometry);
        var noteTransform = Matrix.Identity;
        if (Math.Abs(perspectiveScale - 1.0) > 1e-6 || Math.Abs(jitterX) > 0.01 ||
            Math.Abs(vsmYOffset) > 0.01 || Math.Abs(rotationDegrees) > 0.01)
        {
            noteTransform = Matrix.CreateTranslation(-perspectiveCenter, -headY) *
                            Matrix.CreateScale(perspectiveScale, perspectiveScale) *
                            Matrix.CreateTranslation(perspectiveCenter + jitterX, headY + vsmYOffset);
            if (Math.Abs(rotationDegrees) > 0.01)
                noteTransform = Matrix.CreateTranslation(-noteCenterX, -headY) *
                                Matrix.CreateRotation(rotationDegrees * Math.PI / 180.0) *
                                Matrix.CreateTranslation(noteCenterX, headY) * noteTransform;
        }
        using var notePerspective = Math.Abs(perspectiveScale - 1.0) > 1e-6 || Math.Abs(jitterX) > 0.01 ||
                                    Math.Abs(vsmYOffset) > 0.01 || Math.Abs(rotationDegrees) > 0.01
            ? context.PushTransform(noteTransform)
            : default;
        using var noteVsmOpacity = vsmState != null && vsmState.NoteAlpha < 0.999
            ? context.PushOpacity(Math.Clamp(vsmState.NoteAlpha, 0, 1))
            : default;

        var selectedPen = isValidationIssue ? ValidationIssuePen : SelectedNotePen;
        var selectedBrush = isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush;
        var custom = VividNoteVisuals.ParseColor(style.Color);
        // Gradient support for every playable Note kind, not just holds/arcs/
        // decorations. Default decoration opacity 50 stays implicit (opaque) for
        // ordinary notes; only an explicit colour-tool opacity multiplies alpha.
        var solidOpacity = note.VividOpacityExplicit
            ? Math.Clamp(note.VividOpacity, 5, 100) / 100.0
            : 1.0;
        IBrush NoteFill(Color solid)
        {
            var gradient = VividGradientBrush(note, solidOpacity);
            return gradient ?? new SolidColorBrush(solid);
        }

        if ((style.Kind is 20 or 22))
        {
            if (ShowSdvxNotes) DrawSdvxArcChain(context, geometry, note, style, isSelected, isValidationIssue);
            return;
        }
        if (style.Kind == 21)
        {
            if (ShowSdvxNotes) DrawSdvxBigNote(context, geometry, note, geometry.LaneWidth * 2, isSelected, isValidationIssue, style);
            return;
        }
        if (style.Kind == 23)
        {
            if (ShowSdvxNotes) DrawSkyNote(context, geometry, note, style, isSelected, isValidationIssue);
            return;
        }

        if (style.Kind == 40)
        {
            // Multimedia decorations are drawn in the decal pass so they can
            // sit behind tint/mask layers; they never render as playable notes.
            return;
        }
        if (style.Kind == 50)
        {
            var effectEnd = endBeat ?? beat;
            var y1 = YAtBeat(beat.Value, geometry);
            var y2 = YAtBeat(effectEnd.Value, geometry);
            var top = Math.Min(y1, y2);
            var bottom = Math.Max(y1, y2);
            var scriptRect = new Rect(left, top - 3, width, Math.Max(12, bottom - top + 6));
            var effectColor = custom ?? Color.Parse("#B58CFF");
            var label = (note.VividScriptEffect ?? "脚本效果").Split('|')[0];
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(72, effectColor.R, effectColor.G, effectColor.B)),
                new Pen(new SolidColorBrush(effectColor), 1.4), scriptRect, 4, 4);
            var scriptText = new FormattedText("脚本:" + label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), 10,
                new SolidColorBrush(Color.FromArgb(235, effectColor.R, effectColor.G, effectColor.B)));
            context.DrawText(scriptText, new Point(scriptRect.X + 4, scriptRect.Y + 2));
            if ((isSelected || isValidationIssue))
                context.DrawRectangle(selectedBrush, selectedPen, scriptRect.Inflate(2), 4, 4);
            return;
        }

        if (style.Kind == 10)
        {
            if (!string.IsNullOrEmpty(note.VividGlyph))
            {
                DrawVividGlyphDecoration(context, note, style, geometry, lane, span,
                    isSelected, isValidationIssue);
                return;
            }
            // Background shape strip defined by start/end node centers+widths
            // (normalized track units), with per-side curve types. Same-opacity
            // groups are rendered opaque in a pushed-opacity layer so overlaps
            // do not accumulate extra opacity.
            var c = VividNoteVisuals.BackgroundColor(style.Color);
            var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var defaultCenterX = note.OverflowColumn != 0
                ? (note.OverflowColumn + 0.5) / Math.Max(1, geometry.KeyCount)
                : (lane + span / 2.0) / 4.0;
            var defaultWidth = note.OverflowColumn != 0 ? 1.0 / Math.Max(1, geometry.KeyCount) : span / 4.0;
            var nodes = note.BgNodes is { Count: >= 2 }
                ? note.BgNodes.OrderBy(n => n.Beat).ToList()
                : new List<VividBgNode>
                {
                    new() { Beat = beat.Value, X = double.IsFinite(note.BgStartX) ? note.BgStartX : defaultCenterX, Width = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : defaultWidth, CurveAfter = note.BgCurveBefore },
                    new() { Beat = (endBeat ?? beat).Value, X = double.IsFinite(note.BgEndX) ? note.BgEndX : defaultCenterX, Width = double.IsFinite(note.BgEndWidth) ? note.BgEndWidth : defaultWidth, CurveAfter = note.BgCurveAfter }
                };
            // Overflow background decorations use the same workspace-normalized
            // node coordinates as regular ones. Keeping their actual node X,
            // width and curves is what preserves the chosen shape and lets the
            // center/width sliders visibly move the decoration in OOB regions.
            var alpha = vividBackgroundOpaquePass ? (byte)255
                : (byte)Math.Clamp(255 * Math.Clamp(style.Opacity, 5, 100) / 100.0, 0, 255);
            IBrush fill = VividGradientBrush(note, alpha / 255.0) ?? new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            var bgRotationX = geometry.TrackLeft +
                ((nodes[0].X + nodes[^1].X) / 2.0) * trackWidth;
            var bgRotationY = (YAtBeat(beat.Value, geometry) +
                YAtBeat((endBeat ?? beat).Value, geometry)) / 2.0;
            using var backgroundShapeRotation = Math.Abs(note.VividAngle) > 0.01
                ? context.PushTransform(
                    Matrix.CreateTranslation(-bgRotationX, -bgRotationY) *
                    Matrix.CreateRotation(note.VividAngle * Math.PI / 180.0) *
                    Matrix.CreateTranslation(bgRotationX, bgRotationY))
                : default;
            var firstNodeBeat = nodes[0].Beat;
            var lastNodeBeat = nodes[^1].Beat;
            double NodeY(double nodeBeat)
            {
                if (lastNodeBeat <= firstNodeBeat + 1e-9) return YAtBeat(beat.Value, geometry);
                var t = Math.Clamp((nodeBeat - firstNodeBeat) / (lastNodeBeat - firstNodeBeat), 0, 1);
                var visualBeat = beat.Value + ((endBeat ?? beat).Value - beat.Value) * t;
                return YAtBeat(visualBeat, geometry);
            }
            using var bgClip = context.PushClip(note.BgFreeBounds || note.OverflowColumn != 0
                ? new Rect(-100000, -100000, 200000, 200000)
                : new Rect(geometry.TrackLeft, 0, trackWidth, Math.Max(1, Bounds.Height)));
            if (DrawVividBackgroundWaveShape(context, geometry, note, beat.Value, (endBeat ?? beat).Value,
                    trackWidth, nodes, fill, isSelected || isValidationIssue))
                return;
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            for (var i = 0; i < nodes.Count; i++)
            {
                var a = nodes[i];
                var ya = NodeY(a.Beat);
                var al = geometry.TrackLeft + (a.X - a.Width / 2.0) * trackWidth;
                var ar = geometry.TrackLeft + (a.X + a.Width / 2.0) * trackWidth;
                minX = Math.Min(minX, al); maxX = Math.Max(maxX, ar); minY = Math.Min(minY, ya); maxY = Math.Max(maxY, ya);
                if (i >= nodes.Count - 1) break;
                var b = nodes[i + 1];
                var yb = NodeY(b.Beat);
                var bl = geometry.TrackLeft + (b.X - b.Width / 2.0) * trackWidth;
                var br = geometry.TrackLeft + (b.X + b.Width / 2.0) * trackWidth;
                minX = Math.Min(minX, bl); maxX = Math.Max(maxX, br); minY = Math.Min(minY, yb); maxY = Math.Max(maxY, yb);
                var segment = new StreamGeometry();
                using (var ctx = segment.Open())
                {
                    ctx.BeginFigure(new Point(al, ya), true);
                    ctx.LineTo(new Point(ar, ya));
                    AddVividBackgroundCurve(ctx, new Point(ar, ya), new Point(br, yb), a.CurveAfter, trackWidth);
                    ctx.LineTo(new Point(bl, yb));
                    AddVividBackgroundCurve(ctx, new Point(bl, yb), new Point(al, ya), a.CurveAfter, trackWidth);
                    ctx.EndFigure(true);
                }
                context.DrawGeometry(fill, null, segment);
            }
            if ((isSelected || isValidationIssue))
                context.DrawRectangle(selectedBrush, selectedPen,
                    new Rect(minX - 2, minY - 2, Math.Max(2, maxX - minX + 4), Math.Max(2, maxY - minY + 4)), 4, 4);
            return;
        }

        if (style.Kind == 9)
        {
            var baseColor = custom ?? Color.Parse("#FF9A2E");
            var orange = VividNoteVisuals.Lighten(baseColor, 0.18);
            var exRect = new Rect(left, headLineY - plateHeight, width, plateHeight);
            for (var layer = 4; layer >= 1; layer--)
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb((byte)(24 + (4 - layer) * 24), orange.R, orange.G, orange.B)),
                    null, exRect.Inflate(layer * Math.Max(2.2, plateHeight * 0.16)),
                    Math.Max(4, plateHeight * 0.3), Math.Max(4, plateHeight * 0.3));
            context.DrawRectangle(NoteFill(orange),
                new Pen(new SolidColorBrush(VividNoteVisuals.Lighten(baseColor, 0.6)), Math.Max(1.2, plateHeight * 0.06)),
                exRect, 4, 4);
            var core = exRect.Deflate(Math.Max(2.5, plateHeight * 0.2));
            if (core.Width > 4 && core.Height > 3)
                context.DrawRectangle(null,
                    new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 247, 225)), Math.Max(1.2, plateHeight * 0.06)),
                    core, 3, 3);
            if (style.ShowExLabel && width >= plateHeight * 1.4)
            {
                var label = new FormattedText("EX", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), Math.Max(9, plateHeight * 0.46),
                    new SolidColorBrush(Color.Parse("#FFF9EC")));
                context.DrawText(label, new Point(exRect.Center.X - label.Width / 2, exRect.Center.Y - label.Height / 2));
            }
            if ((isSelected || isValidationIssue))
                context.DrawRectangle(selectedBrush, selectedPen, exRect.Inflate(2), 4, 4);
            return;
        }

        if (style.Kind is 2 or 11 && endBeat.HasValue)
        {
            var tailY = YAtBeat(endBeat.Value.Value, geometry);
            var top = Math.Min(headLineY, tailY);
            var bottom = Math.Max(headLineY, tailY);
            Color bodyColor;
            if (style.Mine)
                bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.08) : Color.Parse("#171010");
            else if (style.Kind == 11)
                bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.16)
                    : session?.Document.Vivid?.Experimental1To20K == true
                        ? VividNoteVisuals.BumperColorForLayout(geometry.KeyCount, Math.Max(span, 1), lane)
                        : span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                        : VividNoteVisuals.BumperColor(span, lane);
            else
                bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.18) : VividNoteVisuals.HoldColor(lane, span);
            var bodyRect = new Rect(left, top, width, Math.Max(plateHeight * 0.8, bottom - top));
            // Only an explicitly applied colour-tool opacity changes playable holds:
            // untouched notes keep their legacy 50 decoration default rendered opaque.
            var holdOpacity = note.VividOpacityExplicit ? Math.Clamp(note.VividOpacity, 5, 100) / 100.0 : 1.0;
            var bodyAlphaValue = (byte)Math.Clamp((int)Math.Round(210 * holdOpacity), 24, 210);
            var hasGradientFill = !string.IsNullOrWhiteSpace(note.VividGradient);
            IBrush bodyBrush = hasGradientFill
                ? (VividGradientBrush(note, holdOpacity, reverse: true) ??
                   new SolidColorBrush(Color.FromArgb(bodyAlphaValue, bodyColor.R, bodyColor.G, bodyColor.B)))
                : new SolidColorBrush(Color.FromArgb(bodyAlphaValue, bodyColor.R, bodyColor.G, bodyColor.B));
            var borderColor = style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#F1F1FF");
            context.DrawRectangle(bodyBrush,
                suppressOutline ? null : new Pen(new SolidColorBrush(borderColor), style.Mine ? 2.2 : 1.2), bodyRect, 2, 2);
            if (style.Kind == 11 && !style.Mine)
            {
                using (context.PushClip(bodyRect))
                {
                    var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.06));
                    for (var x = bodyRect.Left - bodyRect.Height; x < bodyRect.Right + bodyRect.Height; x += Math.Max(10, plateHeight * 0.6))
                        context.DrawLine(stripePen, new Point(x, bodyRect.Bottom), new Point(x + bodyRect.Height, bodyRect.Top));
                }
            }
            var headFill = style.Mine
                ? Color.Parse("#120C0C")
                : custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.25)
                : style.Kind == 11 ? (session?.Document.Vivid?.Experimental1To20K == true
                    ? VividNoteVisuals.BumperColorForLayout(geometry.KeyCount, Math.Max(span, 1), lane)
                    : span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2) : VividNoteVisuals.BumperColor(span, lane)) : Color.Parse("#F5F6FA");
            var headRect = new Rect(left, headLineY - plateHeight, width, plateHeight);
            // Keep the familiar solid coloured head (the previous normal look); only
            // its alpha follows an explicitly set opacity.
            var headAlphaValue = (byte)Math.Clamp((int)Math.Round(255 * holdOpacity), 32, 255);
            var headBrush = new SolidColorBrush(Color.FromArgb(headAlphaValue, headFill.R, headFill.G, headFill.B));
            context.DrawRectangle(headBrush,
                suppressOutline ? null : new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : VividNoteVisuals.Darker(headFill, 0.3)), 1.2), headRect, 2, 2);
            if (style.Kind == 11 && !style.Mine)
            {
                using (context.PushClip(headRect))
                {
                    var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.06));
                    for (var x = headRect.Left - headRect.Height; x < headRect.Right + headRect.Height; x += Math.Max(10, plateHeight * 0.6))
                        context.DrawLine(stripePen, new Point(x, headRect.Bottom), new Point(x + headRect.Height, headRect.Top));
                }
            }
            if (style.Strict)
            {
                foreach (var frame in new[] { bodyRect, headRect })
                {
                    var inner = frame.Deflate(Math.Max(2.0, plateHeight * 0.16));
                    if (inner.Width > 2 && inner.Height > 2)
                        context.DrawRectangle(null,
                            new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), Math.Max(1.3, plateHeight * 0.05)), inner, 2, 2);
                }
            }
            if ((isSelected || isValidationIssue))
            {
                var outlineTop = top - plateHeight * 0.3 - 2;
                var outlineHeight = Math.Max(plateHeight, bottom - top) + plateHeight * 0.3 + 4;
                context.DrawRectangle(selectedBrush, selectedPen,
                    new Rect(left - 2, outlineTop, width + 4, outlineHeight), 4, 4);
            }
            return;
        }

        var rect = new Rect(left, headLineY - plateHeight, width, plateHeight);
        if (style.Mine)
        {
            var mineFill = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.12) : Color.Parse("#080808");
            context.DrawRectangle(NoteFill(mineFill),
                suppressOutline ? null : new Pen(new SolidColorBrush(Color.Parse("#FF1F2B")), Math.Max(2.2, plateHeight * 0.085)), rect, 2, 2);
            if (style.Kind is 1 or 12)
            {
                using (context.PushClip(rect))
                {
                    var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.06));
                    for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += Math.Max(10, plateHeight * 0.6))
                        context.DrawLine(stripePen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
                }
            }
            if (style.Kind == 13) DrawVividFlickArrow(context, rect, style.Direction, Color.Parse("#FF6E7A"));
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), rect.Deflate(3), 2, 2);
        }
        else if (style.Kind == 1)
        {
            var baseColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : session?.Document.Vivid?.Experimental1To20K == true
                    ? VividNoteVisuals.BumperColorForLayout(geometry.KeyCount, Math.Max(span, 1), lane)
                    : VividNoteVisuals.BumperColor(span, lane);
            context.DrawRectangle(NoteFill(baseColor), null, rect, 2, 2);
            using (context.PushClip(rect))
            {
                var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.07));
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += Math.Max(10, plateHeight * 0.6))
                    context.DrawLine(stripePen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            if (!suppressOutline) context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.2), rect, 2, 2);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(2.5, plateHeight * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null,
                        new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), Math.Max(1.6, plateHeight * 0.07)), inner, 2, 2);
            }
        }
        else if (style.Kind == 12)
        {
            var baseColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : session?.Document.Vivid?.Experimental1To20K == true
                    ? VividNoteVisuals.BumperColorForLayout(geometry.KeyCount, 1, lane)
                    : VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2);
            context.DrawRectangle(NoteFill(baseColor), null, rect, 2, 2);
            using (context.PushClip(rect))
            {
                var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.07));
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += Math.Max(9, plateHeight * 0.55))
                    context.DrawLine(stripePen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            if (!suppressOutline) context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.2), rect, 2, 2);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(2.3, plateHeight * 0.18));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.7), inner, 2, 2);
            }
        }
        else if (style.Kind == 13)
        {
            var directionColor = style.Direction switch
            {
                0 => Color.Parse("#6AA9FF"),
                1 => Color.Parse("#FF7A88"),
                2 => Color.Parse("#8FE3A8"),
                _ => Color.Parse("#C49CFF")
            };
            var fill = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.FlickGlobalColor ? directionColor : Color.Parse("#F3F4F8");
            context.DrawRectangle(NoteFill(fill),
                suppressOutline ? null : new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fill, 0.3)), 1.2), rect, 2, 2);
            var arrowColor = fill.R * 0.299 + fill.G * 0.587 + fill.B * 0.114 > 175
                ? Color.Parse("#3D4654") : Colors.White;
            DrawVividFlickArrow(context, rect, style.Direction, arrowColor);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(2.5, plateHeight * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.7), inner, 2, 2);
            }
        }
        else
        {
            var fill = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.SideColor ? VividNoteVisuals.HoldColor(lane, span) : Color.Parse("#F3F4F8");
            context.DrawRectangle(NoteFill(fill),
                suppressOutline ? null : new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fill, 0.3)), 1.2), rect, 2, 2);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(2.5, plateHeight * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null,
                        new Pen(new SolidColorBrush(custom != null || style.SideColor ? Color.Parse("#FFFFFF") : Color.Parse("#6A7380")), Math.Max(1.5, plateHeight * 0.065)),
                        inner, 2, 2);
            }
        }
        if ((isSelected || isValidationIssue))
            context.DrawRectangle(selectedBrush, selectedPen, rect.Inflate(2), 4, 4);
    }

    private static void AddVividBackgroundCurve(StreamGeometryContext ctx, Point from, Point to, int curve, double trackWidth)
    {
        if (curve <= 0)
        {
            ctx.LineTo(to);
            return;
        }
        var bend = curve switch
        {
            1 => 0.35, 2 => -0.35, 3 => 0.65, 4 => -0.65, 5 => 0.45, 6 => -0.45, _ => 0.0
        } * trackWidth;
        // Left/right edges are mostly vertical; bend control point horizontally.
        var mid = new Point((from.X + to.X) / 2 + bend, (from.Y + to.Y) / 2);
        ctx.QuadraticBezierTo(mid, to);
    }

    // ───────────── 事件轨道 (event tracks) ─────────────
    private const double EventRailWidth = 20;
    private const double EventRailGap = 6;
    private bool eventPlacementEnabled;
    private string eventPlacementType = VividEventTypes.NoteHide;
    private int eventPlacementLane = -1;
    private double eventPlacementAmplitude = 1;
    private string? selectedEventId;
    private bool eventDrafting;
    private int eventDraftTrack;
    private double eventDraftStartBeat;
    private double eventDraftCurrentBeat;

    /// <summary>Timing → 事件轨道: allow click/drag on an event rail to create events.</summary>
    public bool EventPlacementEnabled
    {
        get => eventPlacementEnabled;
        set
        {
            if (eventPlacementEnabled == value) return;
            eventPlacementEnabled = value;
            if (!value && eventDrafting) CancelEventDraft();
            InvalidateVisual();
        }
    }

    public string EventPlacementType
    {
        get => eventPlacementType;
        set => eventPlacementType = VividEventTypes.Normalize(value);
    }

    public int EventPlacementLane
    {
        get => eventPlacementLane;
        set => eventPlacementLane = Math.Clamp(value < 0 ? -1 : value, -1, 19);
    }

    public double EventPlacementAmplitude
    {
        get => eventPlacementAmplitude;
        set => eventPlacementAmplitude = double.IsFinite(value) ? value : 1;
    }

    public string? SelectedEventId => selectedEventId;

    /// <summary>Raised when an event is picked on the timeline / created / removed ("" = none).</summary>
    public event EventHandler<string>? EventSelected;

    public void SelectEvent(string? id)
    {
        var next = string.IsNullOrEmpty(id) ? null : id;
        if (selectedEventId == next) return;
        selectedEventId = next;
        InvalidateVisual();
    }

    private IReadOnlyList<VividEventTrack> VisibleEventTracks() =>
        session?.Document is { IsVivid4Ksp: true, Vivid: { } vivid }
            ? vivid.EffectiveEventTracks()
            : Array.Empty<VividEventTrack>();

    private (double Left, double Right, IReadOnlyList<VividEventTrack> Tracks) EventRailLayout(TimelineGeometry geometry)
    {
        var tracks = VisibleEventTracks();
        if (tracks.Count == 0) return (0, 0, tracks);
        var width = tracks.Count * EventRailWidth;
        var desired = geometry.GridRight + EventRailGap;
        var maxLeft = Math.Max(0, Bounds.Width - width - 2);
        var left = Math.Max(2, Math.Min(desired, maxLeft));
        return (left, left + width, tracks);
    }

    /// <summary>Right edge (x) of the event rail band; equals TrackRight when no track exists.</summary>
    private double EventRailRight(TimelineGeometry geometry)
    {
        var layout = EventRailLayout(geometry);
        return layout.Tracks.Count > 0 ? layout.Right + EventRailGap : geometry.TrackRight;
    }

    private static Color EventTypeColor(string type) => type switch
    {
        VividEventTypes.NoteShow => Color.Parse("#59C08A"),
        VividEventTypes.LaneSpeed => Color.Parse("#4FA8E0"),
        VividEventTypes.NoteShake => Color.Parse("#D7A24B"),
        _ => Color.Parse("#E0715D")
    };

    private static string EventTypeGlyph(string type) => type switch
    {
        VividEventTypes.NoteShow => "现",
        VividEventTypes.LaneSpeed => "速",
        VividEventTypes.NoteShake => "抖",
        _ => "消"
    };

    private void DrawEventTracks(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null || session.Document is not { IsVivid4Ksp: true, Vivid: { } vivid }) return;
        var layout = EventRailLayout(geometry);
        var tracks = layout.Tracks;
        if (tracks.Count == 0) return;
        using var clip = context.PushClip(new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height)));
        var railHeight = Math.Max(1, Bounds.Height);
        context.FillRectangle(new SolidColorBrush(Color.FromArgb(120, 12, 15, 18)),
            new Rect(layout.Left, 0, layout.Right - layout.Left, railHeight));
        for (var i = 0; i < tracks.Count; i++)
        {
            var left = layout.Left + i * EventRailWidth;
            var rect = new Rect(left + 1, 0, EventRailWidth - 2, railHeight);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(30, 180, 205, 215)),
                new Pen(new SolidColorBrush(Color.Parse("#3A4A50")), 1), rect);
            var number = new FormattedText($"{tracks[i].Index + 1}", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 9.5,
                new SolidColorBrush(Color.Parse("#9FB0B6")));
            context.DrawText(number, new Point(left + (EventRailWidth - number.Width) / 2.0, 2));
        }
        foreach (var ev in vivid.Events)
        {
            if (ev.Hidden) continue;
            var slot = -1;
            for (var i = 0; i < tracks.Count; i++)
                if (tracks[i].Index == ev.Track) { slot = i; break; }
            if (slot < 0) continue;
            DrawEventMarker(context, geometry, ev, layout.Left + slot * EventRailWidth + EventRailWidth / 2.0);
        }
        if (eventDrafting)
        {
            var slot = -1;
            for (var i = 0; i < tracks.Count; i++)
                if (tracks[i].Index == eventDraftTrack) { slot = i; break; }
            if (slot >= 0)
            {
                var cx = layout.Left + slot * EventRailWidth + EventRailWidth / 2.0;
                var start = Math.Min(eventDraftStartBeat, eventDraftCurrentBeat);
                var end = Math.Max(eventDraftStartBeat, eventDraftCurrentBeat);
                var y1 = YAtBeat(start, geometry);
                var y2 = YAtBeat(end, geometry);
                var color = EventTypeColor(eventPlacementType);
                if (end - start <= 0.125)
                {
                    var y = YAtBeat(eventDraftStartBeat, geometry);
                    context.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 1.4), new Point(cx, y), 5, 5);
                }
                else
                {
                    var top = Math.Min(y1, y2);
                    var rect = new Rect(cx - 6, top, 12, Math.Max(3, Math.Abs(y2 - y1)));
                    context.DrawRectangle(new SolidColorBrush(Color.FromArgb(110, color.R, color.G, color.B)),
                        new Pen(new SolidColorBrush(color), 1.4, new DashStyle([3.0, 2.0], 0)), rect, 3, 3);
                }
            }
        }
    }

    private void DrawEventMarker(DrawingContext context, TimelineGeometry geometry, VividEvent ev, double cx)
    {
        var color = EventTypeColor(ev.Type);
        var selected = ev.Id == selectedEventId;
        var y1 = YAtBeat(ev.StartBeat, geometry);
        var y2 = YAtBeat(ev.Range ? ev.EndBeat : ev.StartBeat, geometry);
        var glyph = new FormattedText(EventTypeGlyph(ev.Type), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI", FontStyle.Normal, FontWeight.Bold), 9.5, Brushes.White);
        if (!ev.Range)
        {
            var size = selected ? 9.0 : 8.0;
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(cx, y1 - size), true);
                g.LineTo(new Point(cx + size, y1));
                g.LineTo(new Point(cx, y1 + size));
                g.LineTo(new Point(cx - size, y1));
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(color),
                new Pen(selected ? Brushes.White : new SolidColorBrush(Color.Parse("#0E1215")), selected ? 1.8 : 1), diamond);
            context.DrawText(glyph, new Point(cx - glyph.Width / 2.0, y1 - glyph.Height / 2.0));
            return;
        }
        var top = Math.Min(y1, y2);
        var height = Math.Max(12, Math.Abs(y2 - y1));
        var rect = new Rect(cx - 8, top, 16, height);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(selected ? 215 : 150), color.R, color.G, color.B)),
            new Pen(selected ? Brushes.White : new SolidColorBrush(color), selected ? 1.8 : 1), rect, 3, 3);
        context.DrawText(glyph, new Point(cx - glyph.Width / 2.0, top + (height - glyph.Height) / 2.0));
    }

    private bool TryHitEventRail(TimelineGeometry geometry, Point point, out int slot, out double beat)
    {
        slot = -1;
        beat = 0;
        var layout = EventRailLayout(geometry);
        if (layout.Tracks.Count == 0) return false;
        if (point.X < layout.Left || point.X > layout.Right) return false;
        slot = Math.Clamp((int)((point.X - layout.Left) / EventRailWidth), 0, layout.Tracks.Count - 1);
        beat = Math.Max(0, PointerToNoteBeat(point.Y).Value);
        return true;
    }

    private VividEvent? HitTestEventMarker(TimelineGeometry geometry, Point point, int slot)
    {
        var tracks = VisibleEventTracks();
        if (session?.Document.Vivid is not { } vivid || slot < 0 || slot >= tracks.Count) return null;
        var trackIndex = tracks[slot].Index;
        VividEvent? best = null;
        var bestDistance = double.MaxValue;
        foreach (var ev in vivid.Events)
        {
            if (ev.Hidden || ev.Track != trackIndex) continue;
            var y1 = YAtBeat(ev.StartBeat, geometry);
            var y2 = YAtBeat(ev.Range ? ev.EndBeat : ev.StartBeat, geometry);
            var top = Math.Min(y1, y2) - 8;
            var bottom = Math.Max(y1, y2) + 8;
            if (point.Y < top || point.Y > bottom) continue;
            var distance = Math.Min(Math.Abs(point.Y - y1), Math.Abs(point.Y - y2));
            if (ev.Range && point.Y >= Math.Min(y1, y2) && point.Y <= Math.Max(y1, y2)) distance = 0;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = ev;
            }
        }
        return best;
    }

    private bool CanEditEvents(string operation)
    {
        if (session == null) return false;
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            StatusChanged?.Invoke(this, $"当前谱面没有编辑事件轨道的 Timing 权限（{operation}）。");
            return false;
        }
        return true;
    }

    private void HandleEventRailPointer(PointerPressedEventArgs eventArgs, int slot, double beat)
    {
        if (session == null || session.Document.Vivid is not { } vivid) return;
        var pointer = eventArgs.GetCurrentPoint(this);
        var geometry = GetGeometry(session.Document.KeyCount);
        var hit = HitTestEventMarker(geometry, eventArgs.GetPosition(this), slot);
        if (pointer.Properties.IsRightButtonPressed)
        {
            if (hit != null) DeleteEventById(hit.Id);
            return;
        }
        if (!pointer.Properties.IsLeftButtonPressed) return;
        if (hit != null)
        {
            selectedEventId = hit.Id;
            EventSelected?.Invoke(this, hit.Id);
            StatusChanged?.Invoke(this, DescribeEvent(hit));
            InvalidateVisual();
            return;
        }
        if (!eventPlacementEnabled)
        {
            StatusChanged?.Invoke(this, "事件轨道：在 Timing → 事件轨道 勾选「在时间轴上点击/拖动放置事件」，或点击已有事件选中。");
            return;
        }
        if (!CanEditEvents("放置事件")) return;
        var tracks = vivid.EffectiveEventTracks();
        if (slot < 0 || slot >= tracks.Count) return;
        eventDrafting = true;
        eventDraftTrack = tracks[slot].Index;
        eventDraftStartBeat = beat;
        eventDraftCurrentBeat = beat;
        CaptureInteraction(eventArgs.Pointer, MouseButton.Left, eventArgs.GetPosition(this), useEdgeScroll: false);
        StatusChanged?.Invoke(this, "事件轨道：拖动创建事件区间，单击创建事件点（Esc 取消）。");
        InvalidateVisual();
    }

    private void FinishEventDraft()
    {
        if (!eventDrafting) return;
        eventDrafting = false;
        ReleaseInteractionCapture();
        if (session == null || !CanEditEvents("放置事件")) { InvalidateVisual(); return; }
        var start = Math.Min(eventDraftStartBeat, eventDraftCurrentBeat);
        var end = Math.Max(eventDraftStartBeat, eventDraftCurrentBeat);
        var isRange = end - start > 0.125;
        var type = VividEventTypes.Normalize(eventPlacementType);
        var ev = new VividEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            Track = eventDraftTrack,
            Type = type,
            Range = isRange,
            Amplitude = eventPlacementAmplitude,
            Lane = type == VividEventTypes.LaneSpeed && eventPlacementLane < 0 ? 0 : eventPlacementLane
        };
        ev.SetStartBeat(start);
        ev.SetEndBeat(isRange ? end : start);
        ev.Normalize();
        session.Mutate(doc => doc.Vivid?.Events.Add(ev.Clone()));
        selectedEventId = ev.Id;
        EventSelected?.Invoke(this, ev.Id);
        StatusChanged?.Invoke(this, (isRange ? "已创建事件区间：" : "已创建事件点：") + DescribeEvent(ev));
        InvalidateVisual();
    }

    private void CancelEventDraft()
    {
        if (!eventDrafting) return;
        eventDrafting = false;
        ReleaseInteractionCapture();
        StatusChanged?.Invoke(this, "已取消事件放置");
        InvalidateVisual();
    }

    private void DeleteEventById(string id)
    {
        if (session == null) return;
        if (!CanEditEvents("删除事件")) return;
        var removed = 0;
        session.Mutate(doc =>
        {
            var list = doc.Vivid?.Events;
            if (list != null) removed = list.RemoveAll(ev => ev.Id == id);
        });
        if (removed == 0)
        {
            StatusChanged?.Invoke(this, "该事件已不存在");
            return;
        }
        if (selectedEventId == id)
        {
            selectedEventId = null;
            EventSelected?.Invoke(this, "");
        }
        StatusChanged?.Invoke(this, "已删除事件（右键事件可删除）");
        InvalidateVisual();
    }

    private string DescribeEvent(VividEvent ev)
    {
        var beats = ev.Range
            ? $"拍 {VividBeatPoint.FormatDisplay(ev.StartBeat)} → {VividBeatPoint.FormatDisplay(ev.EndBeat)}"
            : $"拍 {VividBeatPoint.FormatDisplay(ev.StartBeat)}";
        var target = ev.Lane < 0 ? "全部轨道" : $"轨道 {ev.Lane + 1}";
        var extra = ev.Type == VividEventTypes.LaneSpeed ? $" · ×{ev.Amplitude:0.##}"
            : ev.Type == VividEventTypes.NoteShake ? $" · 强度 {ev.Amplitude:0.#}px" : "";
        return $"事件轨道 {ev.Track + 1} · {beats} · {(ev.Range ? "区间" : "点")} · {ev.Type} · {target}{extra}";
    }

    /// <summary>Real-time note visibility state at the current playhead (red line) for one lane.</summary>
    private bool IsNoteHiddenByEvents(double playheadBeat, int lane)
    {
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { Events.Count: > 0 } vivid }) return false;
        return VividEventEvaluator.IsNoteHidden(vivid.Events, playheadBeat, lane);
    }

    /// <summary>Animated note jitter at the current playhead (advances with playback).</summary>
    private IDisposable? PushEventShakeTransform(DrawingContext context, ChartNote note, int lane)
    {
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { Events.Count: > 0 } vivid }) return null;
        var offset = VividEventEvaluator.ShakeOffsetPx(vivid.Events, CurrentBeat, lane, note.Beat.Value);
        return Math.Abs(offset) < 0.05 ? null : context.PushTransform(Matrix.CreateTranslation(offset, 0));
    }

    private IDisposable? PushEventLaneSpeedTransform(DrawingContext context, TimelineGeometry geometry, int lane)
    {
        if (session?.Document is not { IsVivid4Ksp: true, Vivid: { Events.Count: > 0 } vivid }) return null;
        if (lane < 0 || lane > 19) return null;
        var factor = VividEventEvaluator.LaneSpeedFactor(vivid.Events, lane, CurrentBeat);
        if (Math.Abs(factor - 1.0) < 0.002) return null;
        var laneLeft = geometry.TrackLeft + lane * geometry.LaneWidth;
        var clip = context.PushClip(new Rect(laneLeft, 0, Math.Max(1, geometry.LaneWidth), Math.Max(1, Bounds.Height)));
        var cx = laneLeft + geometry.LaneWidth / 2.0;
        var cy = geometry.JudgementY;
        var effect = context.PushTransform(
            Matrix.CreateTranslation(-cx, -cy) *
            Matrix.CreateScale(1, factor) *
            Matrix.CreateTranslation(cx, cy));
        return new CombinedPushScope(clip, effect);
    }

    private sealed class CombinedPushScope(IDisposable first, IDisposable second) : IDisposable
    {
        public void Dispose()
        {
            second.Dispose();
            first.Dispose();
        }
    }

    private static IBrush? VividGradientBrush(ChartNote note, double alphaScale = 1.0, bool reverse = false)
    {
        // Colour tool opacity segments: head (0) / per-gradient-stop / tail (1).
        var headPercent = note.VividOpacityHead >= 0 ? Math.Clamp(note.VividOpacityHead, 0, 100) : 100;
        var tailPercent = note.VividOpacityTail >= 0 ? Math.Clamp(note.VividOpacityTail, 0, 100) : headPercent;
        double SegmentAlpha(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return (headPercent + (tailPercent - headPercent) * t) / 100.0;
        }
        var text = note.VividGradient;
        if (string.IsNullOrWhiteSpace(text))
        {
            if (note.VividOpacityHead < 0 && note.VividOpacityTail < 0) return null;
            var baseColor = VividNoteVisuals.ParseColor(note.VividColor ?? "") ?? Color.Parse("#4C8DFF");
            var headAlpha = (byte)Math.Clamp(baseColor.A * alphaScale * headPercent / 100.0, 0, 255);
            var tailAlpha = (byte)Math.Clamp(baseColor.A * alphaScale * tailPercent / 100.0, 0, 255);
            if (headAlpha == tailAlpha)
                return new SolidColorBrush(Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B));
            return new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(headAlpha, baseColor.R, baseColor.G, baseColor.B), 0),
                    new GradientStop(Color.FromArgb(tailAlpha, baseColor.R, baseColor.G, baseColor.B), 1)
                }
            };
        }
        var opacityTokens = (note.VividGradientOpacities ?? "")
            .Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tokens = text.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsed = new List<(Color Color, double Position, int Opacity)>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var fields = tokens[i].Split('@', 2, StringSplitOptions.TrimEntries);
            var color = VividNoteVisuals.ParseColor(fields[0]);
            if (color == null) continue;
            var hasPos = fields.Length > 1 &&
                         double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            var position = hasPos && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPos)
                ? Math.Clamp(parsedPos, 0, 1)
                : tokens.Length <= 1 ? 0 : i / (double)Math.Max(1, tokens.Length - 1);
            var stopOpacity = 100;
            if (i < opacityTokens.Length && int.TryParse(opacityTokens[i], out var parsedOpacity))
                stopOpacity = Math.Clamp(parsedOpacity, 0, 100);
            // Head/tail segments blend into the end stops; stop opacities stay
            // independent in the middle of the gradient.
            var segment = i == 0 ? headPercent : i == tokens.Length - 1 ? tailPercent : SegmentAlpha(position) * 100.0;
            var effectiveOpacity = stopOpacity * Math.Clamp(segment, 0, 100) / 100.0;
            parsed.Add((color.Value, position, (int)Math.Round(effectiveOpacity)));
        }
        if (parsed.Count == 0) return null;
        if (parsed.Count == 1)
        {
            var c = parsed[0].Color;
            var alpha = (byte)Math.Clamp(c.A * alphaScale * parsed[0].Opacity / 100.0, 0, 255);
            return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }
        var stops = new GradientStops();
        var orderedStops = parsed.OrderBy(item => item.Position).ToList();
        // Sanitize legacy/duplicate positions (e.g. "#A@1,#B@1"): Avalonia stops
        // must be strictly increasing or the brush can render empty/transparent.
        var hasInvalidPositions = false;
        for (var i = 1; i < orderedStops.Count; i++)
            if (orderedStops[i].Position <= orderedStops[i - 1].Position + 1e-5) { hasInvalidPositions = true; break; }
        var resolved = new List<(Color Color, double Position, int Opacity)>(orderedStops.Count);
        for (var i = 0; i < orderedStops.Count; i++)
        {
            var item = orderedStops[i];
            var position = hasInvalidPositions
                ? i / (double)(orderedStops.Count - 1)
                : (i == orderedStops.Count - 1 ? 1.0 : Math.Clamp(item.Position, 0, 0.9999));
            resolved.Add((item.Color, position, item.Opacity));
        }
        if (reverse)
        {
            // Scrolling timelines put the END beat at the top and the START beat
            // at the bottom. The colour editor lists stop 1 at the start/front
            // and stop 2 at the end/back, so reverse vertical direction for
            // time-based holds/decorations to keep the visual order correct.
            resolved = resolved
                .Select(item => (Color: item.Color, Position: 1.0 - item.Position, Opacity: item.Opacity))
                .OrderBy(item => item.Position)
                .ToList();
        }
        foreach (var item in resolved)
        {
            var alpha = (byte)Math.Clamp(item.Color.A * alphaScale * item.Opacity / 100.0, 0, 255);
            stops.Add(new GradientStop(Color.FromArgb(alpha, item.Color.R, item.Color.G, item.Color.B), item.Position));
        }
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = stops
        };
    }

    private bool DrawVividBackgroundWaveShape(DrawingContext context, TimelineGeometry geometry, ChartNote note,
        double startBeat, double endBeat, double trackWidth, List<VividBgNode> nodes, IBrush fill, bool selected)
    {
        var shape = (int)Math.Round(note.VividCurve);
        if (shape is not (7 or 8)) return false;
        var top = YAtBeat(startBeat, geometry);
        var bottom = YAtBeat(endBeat, geometry);
        var minY = Math.Min(top, bottom);
        var maxY = Math.Max(top, bottom);
        if (maxY - minY < 1) return true;
        var centerX = 0.5;
        var noteWidthA = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : 0.25;
        var noteWidthB = double.IsFinite(note.BgEndWidth) ? note.BgEndWidth : noteWidthA;
        var width = Math.Max(0.02, (noteWidthA + noteWidthB) / 2.0);
        if (nodes.Count >= 2)
        {
            centerX = (nodes[0].X + nodes[^1].X) / 2.0;
            width = Math.Max(0.02, (nodes[0].Width + nodes[^1].Width) / 2.0);
        }
        else if (double.IsFinite(note.BgStartX))
        {
            centerX = note.BgStartX;
        }
        var centerPx = geometry.TrackLeft + centerX * trackWidth;
        var widthPx = Math.Max(4, width * trackWidth);
        var amplitude = widthPx * 0.35;
        var density = Math.Clamp(double.IsFinite(note.BgWaveDensity) ? note.BgWaveDensity : 4, 1, 64);
        var ampBefore = Math.Clamp(double.IsFinite(note.BgAmpBefore) ? note.BgAmpBefore : 1, 0, 2);
        var ampAfter = Math.Clamp(double.IsFinite(note.BgAmpAfter) ? note.BgAmpAfter : 1, 0, 2);
        var steps = Math.Clamp((int)Math.Ceiling(density * 28), 32, 512);
        var left = new List<Point>(steps + 1);
        var right = new List<Point>(steps + 1);
        var thickness = Math.Max(1.2, widthPx * 0.07);
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            var phase = density * t;
            var wave = shape == 7
                ? Math.Sin(phase * Math.PI * 2)
                : 2.0 * Math.Abs(2.0 * (phase - Math.Floor(phase + 0.5))) - 1.0;
            var amp = amplitude * (ampBefore + (ampAfter - ampBefore) * t);
            var x = centerPx + wave * amp;
            var y = minY + (maxY - minY) * t;
            var half = wave >= 0 ? thickness / 2 : thickness / 2;
            left.Add(new Point(x - half, y));
            right.Add(new Point(x + half, y));
        }
        var polygon = new List<Point>(left.Count + right.Count);
        polygon.AddRange(left);
        for (var i = right.Count - 1; i >= 0; i--) polygon.Add(right[i]);
        context.DrawGeometry(fill, null, BuildVividPolygon(polygon));
        if (selected)
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                new Pen(new SolidColorBrush(Color.Parse("#E6E9FF")), 1.4),
                new Rect(centerPx - widthPx / 2, minY - 2, Math.Max(4, widthPx), Math.Max(4, maxY - minY + 4)), 4, 4);
        return true;
    }

    private static void DrawVividBackgroundShape(DrawingContext context, Rect body, double curve, IBrush fill)
    {
        if (Math.Abs(curve) <= 0.01)
        {
            context.DrawRectangle(fill, null, body);
            return;
        }
        var bend = Math.Clamp(curve, -100, 100) / 100.0 * Math.Min(body.Width, body.Height) * 0.25;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(body.Left, body.Top), true);
            ctx.LineTo(new Point(body.Right, body.Top));
            ctx.LineTo(new Point(body.Right, body.Bottom));
            ctx.QuadraticBezierTo(
                new Point(body.Center.X, body.Bottom + bend),
                new Point(body.Left, body.Bottom));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(fill, null, geometry);
    }

    private static void DrawVividFlickArrow(DrawingContext context, Rect rect, int direction, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), Math.Max(1.6, rect.Height * 0.075))
        {
            LineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var cx = rect.Center.X;
        var cy = rect.Center.Y;
        var count = Math.Clamp((int)(rect.Width / Math.Max(14, rect.Height * 0.8)), 1, 3);
        for (var index = 0; index < count; index++)
        {
            var shift = (index - (count - 1) / 2.0) * Math.Max(6, rect.Height * 0.32);
            Point a, b, c;
            switch (direction)
            {
                case 0:
                    a = new Point(cx + shift + 3, cy - 4); b = new Point(cx + shift - 3, cy); c = new Point(cx + shift + 3, cy + 4); break;
                case 1:
                    a = new Point(cx + shift - 3, cy - 4); b = new Point(cx + shift + 3, cy); c = new Point(cx + shift - 3, cy + 4); break;
                case 2:
                    a = new Point(cx - 4, cy + shift + 3); b = new Point(cx, cy + shift - 3); c = new Point(cx + 4, cy + shift + 3); break;
                default:
                    a = new Point(cx - 4, cy + shift - 3); b = new Point(cx, cy + shift + 3); c = new Point(cx + 4, cy + shift - 3); break;
            }
            context.DrawLine(pen, a, b);
            context.DrawLine(pen, b, c);
        }
    }

    private void DrawNotes(
        DrawingContext context,
        TimelineGeometry geometry,
        IEnumerable<ChartNote> notes,
        bool draggingSelectionPass)
    {
        if (session == null) return;
        using var opacity = context.PushOpacity(noteOpacity);
        var selected = session.Selection;
        var previewSteps = dragging
            ? previewBeatMove
            : new RelativeBeatMove(0, session.SnapDivision);
        if (session.Document.IsVivid4Ksp)
        {
            sdvxArcRenderList = notes.Where(n => !n.IsDraft && n.VividType is 20 or 22 && ShowSdvxNotes && IsOobNoteVisible(n))
                .OrderBy(n => n.Beat).ToList();
            // Decorative background notes render first, behind every playable note.
            // Same-opacity groups are rendered opaquely into one offscreen bitmap and
            // composited once; overlaps therefore keep the group's opacity instead of
            // accumulating alpha per shape.
            var backgroundGroups = notes.Where(n => n.VividBackground)
                .GroupBy(n => VividNoteStyle.FromNote(n).Opacity).ToArray();
            void DrawGroup(DrawingContext target, IReadOnlyList<ChartNote> groupNotes)
            {
                foreach (var bgNote in groupNotes)
                {
                    if (hiddenGroups.Contains(bgNote.Group)) continue;
                    if (!IsOobNoteVisible(bgNote)) continue;
                    if (erasingStroke && erasedNoteIds.Contains(bgNote.Id)) continue;
                    var bgLane = ProEditorWorkspaceGeometry.GetColumn(bgNote);
                    var bgBeat = bgNote.Beat;
                    var bgEnd = bgNote.EndBeat;
                    var bgSelected = selected.Contains(bgNote.Id);
                    if (dragging && bgSelected)
                    {
                        bgLane += previewLaneDelta;
                        if (bgLane < geometry.MinimumColumn || bgLane > geometry.MaximumColumn) continue;
                        try
                        {
                            bgBeat = BasicChartEditingService.ApplyRelativeMove(bgNote.Beat, previewSteps);
                            if (bgEnd.HasValue)
                                bgEnd = BasicChartEditingService.ApplyRelativeMove(bgEnd.Value, previewSteps);
                        }
                        catch (Exception exception) when (IsExpectedEditException(exception)) { continue; }
                    }
                    DrawVividNote(target, geometry, bgNote, bgLane, bgBeat, bgEnd, bgSelected,
                        validationIssueNoteIds.Contains(bgNote.Id));
                }
            }
            foreach (var bgGroup in backgroundGroups)
            {
                // Draw directly with each shape's own alpha. The old offscreen
                // "opaque group" path could make copied/pasted decorations vanish
                // entirely when the group grew from one to two shapes.
                vividBackgroundOpaquePass = false;
                DrawGroup(context, bgGroup.ToList());
            }
        }
        // 4KSP: long notes (hold heads/tails and long bumpers) paint first so a
        // bumper drawn afterwards is never covered by a hold head or tail.
        var orderedNotes = notes;
        if (session.Document.IsVivid4Ksp)
        {
            orderedNotes = notes.Where(n => !n.VividBackground && n.EndBeat.HasValue)
                .Concat(notes.Where(n => !n.VividBackground && !n.EndBeat.HasValue));
        }
        foreach (var note in orderedNotes)
        {
            if (session.Document.IsVivid4Ksp && note.VividBackground) continue;
            if (hiddenGroups.Contains(note.Group)) continue;
            if (!IsOobNoteVisible(note)) continue;
            if (erasingStroke && erasedNoteIds.Contains(note.Id)) continue;
            var eventLane = ProEditorWorkspaceGeometry.GetColumn(note);
            // 事件轨道（MDT 式实时状态）：visibility / lane speed / shake 全部按
            // 当前红线（播放头）拍求值——红线跨过事件点即改变状态，区间仅在红线
            // 位于其中时生效，播放时逐帧刷新。
            if (IsNoteHiddenByEvents(CurrentBeat, eventLane)) continue;
            // 单轨变速：事件激活期间该轨音符绕判定线缩放（真实滚动倍率的近似）。
            using var laneSpeedScope = PushEventLaneSpeedTransform(context, geometry, eventLane);
            // note抖动：整颗 Note 水平抖动（含无缝音弧链），随播放头连续摆动。
            using var shakeScope = PushEventShakeTransform(context, note, eventLane);
            // While extending an existing polyline, the draft renders its whole
            // path; hiding the document copy avoids drawing it twice.
            if (rmSlideDrafting && rmSlideDraftEditingId == note.Id) continue;
            // The resizing LN is drawn once from the pure preview state below.
            // Keeping the document copy here would leave a misleading old tail
            // visible while shortening or converting the LN to a Tap.
            if (resizingHoldTail && note.Id == resizingHoldId) continue;
            var isSelected = selected.Contains(note.Id);
            var isValidationIssue = validationIssueNoteIds.Contains(note.Id);
            if (dragging && isSelected != draggingSelectionPass) continue;
            if (!dragging && draggingSelectionPass) continue;
            if (session.Document.IsRmFree && note.RmKind.HasValue)
            {
                DrawRmNote(context, geometry, note, isSelected, isValidationIssue);
                continue;
            }
            var lane = ProEditorWorkspaceGeometry.GetColumn(note);
            var beat = note.Beat;
            var endBeat = note.EndBeat;
            if (dragging && isSelected)
            {
                lane += previewLaneDelta;
                if (lane < geometry.MinimumColumn || lane > geometry.MaximumColumn) continue;
                // UpdateMovePreview only accepts moves every origin can take, so
                // this should not fail. Still, an exception escaping Render closes
                // the application, so a Note that cannot be previewed is skipped.
                try
                {
                    beat = BasicChartEditingService.ApplyRelativeMove(beat, previewSteps);
                    if (endBeat.HasValue)
                        endBeat = BasicChartEditingService.ApplyRelativeMove(endBeat.Value, previewSteps);
                }
                catch (Exception exception) when (IsExpectedEditException(exception))
                {
                    continue;
                }
            }

            if (session.Document.IsVivid4Ksp)
            {
                if (double.IsFinite(note.FreeX))
                {
                    var span = Math.Clamp(note.VividWidth <= 0 ? 1 : note.VividWidth, 1, 4);
                    var normalCenter = geometry.TrackLeft + (lane + span / 2.0) * geometry.LaneWidth;
                    var freeCenter = geometry.TrackLeft + note.FreeX * Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
                    using (context.PushTransform(Matrix.CreateTranslation(freeCenter - normalCenter, 0)))
                        DrawVividNote(context, geometry, note, lane, beat, endBeat, isSelected, isValidationIssue);
                }
                else
                    DrawVividNote(context, geometry, note, lane, beat, endBeat, isSelected, isValidationIssue);
                if (groupVisuals.ShowGroupNumbers && note.Group is >= 1 and <= ushort.MaxValue)
                {
                    var vividCenterX = double.IsFinite(note.FreeX)
                        ? geometry.TrackLeft + note.FreeX * Math.Max(1, geometry.TrackRight - geometry.TrackLeft)
                        : geometry.TrackLeft + (lane + 0.5) * geometry.LaneWidth;
                    DrawGroupBadge(context, note.Group, vividCenterX, NoteYAtBeat(beat, geometry));
                }
                continue;
            }

            // The group colour replaces the note's stock grey-white plate; the
            // numeric badge is now opt-in, because a number pasted over the
            // note read worse than the colour it was carrying.
            noteAccent = groupVisuals.ResolveAccent(note.Group);
            var vividSpan = 1;
            var spanWidth = geometry.LaneWidth * vividSpan;
            var width = GetRenderedNoteWidth(spanWidth);
            var left = geometry.TrackLeft + lane * geometry.LaneWidth +
                       (spanWidth - width) / 2;
            var headY = NoteYAtBeat(beat, geometry);
            var headSubdivisionPen = subdivisionCheckEnabled
                ? ResolveSubdivisionCheckPen(beat.Denominator)
                : null;
            if (endBeat.HasValue)
            {
                var tailY = NoteYAtBeat(endBeat.Value, geometry);
                if (hideLongNoteBodies)
                {
                    var headRect = new Rect(
                        left,
                        headY - noteHeight / 2,
                        width,
                        noteHeight);
                    DrawTapNote(context, headRect, headSubdivisionPen ?? HiddenHoldHeadPen);
                    if (isSelected || isValidationIssue)
                        DrawNoteStateOutline(context, headRect, isValidationIssue);
                }
                else
                {
                    var tailSubdivisionPen = subdivisionCheckEnabled
                        ? ResolveSubdivisionCheckPen(endBeat.Value.Denominator)
                        : null;
                    DrawLongNote(
                        context,
                        left,
                        headY,
                        tailY,
                        width,
                        noteHeight,
                        headSubdivisionPen);
                    if (tailSubdivisionPen != null)
                        context.DrawLine(
                            tailSubdivisionPen,
                            new Point(left + 2, tailY),
                            new Point(left + width - 2, tailY));
                    if (isSelected || isValidationIssue)
                    {
                        var outlineTop = Math.Min(headY, tailY) - noteHeight / 2;
                        var outlineHeight = Math.Max(
                            noteHeight,
                            Math.Abs(tailY - headY) + noteHeight);
                        context.DrawRectangle(
                            isValidationIssue
                                ? ValidationIssueOverlayBrush
                                : SelectedNoteOverlayBrush,
                            isValidationIssue ? ValidationIssuePen : SelectedNotePen,
                            new Rect(left - 2, outlineTop - 2, width + 4, outlineHeight + 4),
                            3,
                            3);
                        if (isSelected)
                            context.DrawLine(
                                SelectedNotePen,
                                new Point(left + 7, tailY),
                                new Point(left + width - 7, tailY));
                    }
                }
            }
            else
            {
                var noteRect = new Rect(left, headY - noteHeight / 2, width, noteHeight);
                DrawTapNote(context, noteRect, headSubdivisionPen);
                if (isSelected || isValidationIssue)
                {
                    context.DrawRectangle(
                        isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush,
                        isValidationIssue ? ValidationIssuePen : SelectedNotePen,
                        new Rect(
                            noteRect.X - 2,
                            noteRect.Y - 2,
                            noteRect.Width + 4,
                            noteRect.Height + 4),
                        3,
                        3);
                }
            }
            // Group is a plain int on the model and GetGroupBrush throws outside
            // 1..65535; an exception escaping Render closes the application.
            if (groupVisuals.ShowGroupNumbers && note.Group is >= 1 and <= ushort.MaxValue)
                DrawGroupBadge(context, note.Group, left + width / 2, headY);
            if (WindowsOnlineCreatorMarkerPolicy.ShouldDraw(
                    isPlaybackActive,
                    note.OnlineCreatorUserId))
                DrawCreatorMarker(
                    context,
                    note.OnlineCreatorUserId,
                    left - 6,
                    headY,
                    WindowsOnlineCreatorMarkerPolicy.NoteMarkerSize(noteHeight));
        }
        noteAccent = null;
    }

    /// <summary>
    /// Draws a Tap. The group colour arrives through <see cref="noteAccent"/>
    /// rather than as a parameter, so every existing call site — including the
    /// ones pinned by the source-scanning parity spec — stays as it was.
    /// </summary>
    private void DrawTapNote(DrawingContext context, Rect rect, IPen? contourPen = null)
    {
        var accent = noteAccent;
        var radius = Math.Clamp(rect.Height * .1, 2, 4);
        context.DrawRectangle(accent?.Plate ?? NotePlateBrush, null, rect, radius, radius);
        var railInset = Math.Clamp(rect.Height * .14, 3.5, 5.5);
        var railWidth = Math.Max(2, rect.Width - railInset * 2);
        var railHeight = Math.Max(2, rect.Height - railInset * 2);
        if (railWidth > 0 && railHeight > 0)
        {
            var railRadius = Math.Clamp(radius * .72, 1.5, 3);
            context.DrawRectangle(
                accent?.Rail ?? NoteRailBrush,
                null,
                new Rect(rect.X + railInset, rect.Y + railInset, railWidth, railHeight),
                railRadius,
                railRadius);
        }
        context.DrawRectangle(
            null,
            contourPen ?? accent?.Contour ?? NoteContourPen,
            rect,
            radius,
            radius);
    }

    private static void DrawNoteStateOutline(
        DrawingContext context,
        Rect noteRect,
        bool validationIssue)
    {
        context.DrawRectangle(
            validationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush,
            validationIssue ? ValidationIssuePen : SelectedNotePen,
            new Rect(
                noteRect.X - 2,
                noteRect.Y - 2,
                noteRect.Width + 4,
                noteRect.Height + 4),
            3,
            3);
    }

    private void DrawLongNote(
        DrawingContext context,
        double left,
        double startY,
        double endY,
        double width,
        double renderedNoteHeight,
        IPen? contourPen = null)
    {
        var accent = noteAccent;
        var top = Math.Min(startY, endY) - renderedNoteHeight / 2;
        var totalHeight = Math.Max(renderedNoteHeight, Math.Abs(endY - startY) + renderedNoteHeight);
        var rect = new Rect(left, top, width, totalHeight);
        var radius = Math.Clamp(renderedNoteHeight * .06, 1, 2.5);
        context.DrawRectangle(accent?.HoldOuter ?? HoldOuterBrush, null, rect, radius, radius);
        var rim = Math.Clamp(width * .035, 1.5, 2.5);
        var shell = Deflate(rect, rim);
        context.DrawRectangle(
            NoteShellBrush,
            null,
            shell,
            Math.Max(.5, radius - .5),
            Math.Max(.5, radius - .5));
        var face = Deflate(shell, Math.Clamp(width * .04, 2, 3));
        context.FillRectangle(accent?.HoldFace ?? HoldFaceBrush, face);
        if (contourPen != null)
            context.DrawRectangle(null, contourPen, rect, radius, radius);

        var stripWidth = Math.Max(12, face.Width * .68);
        var stripHeight = Math.Clamp(renderedNoteHeight * .1, 2, 4);
        if (face.Height < stripHeight + 6) return;
        var stripY = Math.Clamp(
            startY - stripHeight / 2,
            face.Top + 3,
            face.Bottom - stripHeight - 3);
        context.DrawRectangle(
            HoldStartBrush,
            null,
            new Rect(face.X + (face.Width - stripWidth) / 2, stripY, stripWidth, stripHeight),
            stripHeight / 2,
            stripHeight / 2);
        var tailStripY = Math.Clamp(
            endY - stripHeight / 2,
            face.Top + 3,
            face.Bottom - stripHeight - 3);
        context.DrawRectangle(
            HoldEndBrush,
            null,
            new Rect(
                face.X + (face.Width - stripWidth) / 2,
                tailStripY,
                stripWidth,
                stripHeight),
            stripHeight / 2,
            stripHeight / 2);
    }

    private static IPen ResolveSubdivisionCheckPen(int denominator)
    {
        denominator = TimelineSubdivisionCheckPalette.NormalizeDenominator(denominator);
        return SubdivisionCheckPens.TryGetValue(denominator, out var pen)
            ? pen
            : SubdivisionWarningPen;
    }

    private static Rect Deflate(Rect rect, double amount) => new(
        rect.X + amount,
        rect.Y + amount,
        Math.Max(1, rect.Width - amount * 2),
        Math.Max(1, rect.Height - amount * 2));

    /// <summary>
    /// The opt-in numeric group tag. It sits on the group's own dark shade with
    /// the accent as its ring so it never disappears into the note body it is
    /// stamped on.
    /// </summary>
    private void DrawGroupBadge(
        DrawingContext context,
        int group,
        double centerX,
        double centerY)
    {
        var accent = noteAccent;
        var badgeHeight = Math.Clamp(noteHeight * .72, 12, 18);
        var key = string.Concat(
            group.ToString(CultureInfo.InvariantCulture),
            ":",
            (accent?.Color ?? Colors.Transparent).ToString());
        if (!groupTextCache.TryGetValue(key, out var text))
        {
            if (groupTextCache.Count >= 2048) groupTextCache.Clear();
            text = new FormattedText(
                group.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                Math.Clamp(badgeHeight * .62, 8, 11),
                accent?.CardText ?? GroupTextBrush);
            groupTextCache[key] = text;
        }
        var badgeWidth = Math.Max(badgeHeight, text.Width + 8);
        var rect = new Rect(
            centerX - badgeWidth / 2,
            centerY - badgeHeight / 2,
            badgeWidth,
            badgeHeight);
        context.DrawRectangle(
            accent?.CardFill ?? GetGroupBrush(group),
            accent?.CardPen ?? GroupBadgePen,
            rect,
            badgeHeight / 2,
            badgeHeight / 2);
        context.DrawText(
            text,
            new Point(centerX - text.Width / 2, centerY - text.Height / 2));
    }

    private const double AnnotationCardGap = 14;
    private const double AnnotationCardMinimumWidth = 112;
    private const double AnnotationCardMaximumWidth = 268;
    private const double AnnotationCardPadding = 8;
    private const double AnnotationCardHeaderFontSize = 11.5;
    private const double AnnotationCardBodyFontSize = 11;
    private const int AnnotationCardMaximumBodyLines = 8;
    private const int AnnotationLeaderLimit = 64;
    private const long AnnotationEditDoubleClickMilliseconds = 450;
    private const double AnnotationEditDoubleClickSlop = 4;

    private static readonly Typeface AnnotationTypeface =
        new(new FontFamily(WindowsWpf110ControlTheme.TextFontFamilyName));

    /// <summary>
    /// Annotation cards are the sticky notes beside the track. One card per
    /// <see cref="ChartAnnotation"/>: every note the block lists keeps its own
    /// group colour, and a same-coloured leader runs from each of those notes
    /// back to the card. The card's colour is the colour of the group those
    /// notes were given — the stock white when they were never grouped — so a
    /// block always says which reading axis it belongs to without being told.
    ///
    /// A block is not a group. A note carries exactly one
    /// <see cref="ChartNote.Group"/>, so the second axis a mapper wants ("this
    /// run is left-handed" over notes already tagged by lane) cannot live in
    /// that field. Annotations hold their own note list instead, which is why
    /// they can cut across groups and sit on notes that were never grouped.
    /// </summary>
    private void DrawAnnotationCards(DrawingContext context, TimelineGeometry geometry)
    {
        annotationCards.Clear();
        if (!groupVisuals.ShowAnnotations || session == null) return;
        if (groupVisuals.Annotations.IsEmpty) return;

        var rightSpace = Bounds.Width - geometry.TrackRight - AnnotationCardGap;
        var leftSpace = geometry.TrackLeft - TimingRailWidth - AnnotationCardGap;
        var dockRight = groupVisuals.AnnotationsDockRight;
        var space = dockRight ? rightSpace : leftSpace;
        if (space < AnnotationCardMinimumWidth)
        {
            dockRight = !dockRight;
            space = dockRight ? rightSpace : leftSpace;
        }
        if (space < AnnotationCardMinimumWidth) return;
        var cardWidth = Math.Clamp(
            space - 4,
            AnnotationCardMinimumWidth,
            AnnotationCardMaximumWidth);
        var cardX = dockRight
            ? Bounds.Width - AnnotationCardGap - cardWidth
            : Math.Max(2, geometry.TrackLeft - TimingRailWidth - AnnotationCardGap - cardWidth);

        var lookup = AnnotationNoteLookup();
        var pending = new List<PendingAnnotationCard>();
        var visibleAnnotations = groupVisuals.VisibleAnnotationIds;
        foreach (var annotation in groupVisuals.Annotations.Annotations)
        {
            // The preset choice is honoured here too: selecting 批注预设 1 has to
            // take preset 2's cards off the chart, not just out of the list.
            if (visibleAnnotations is { } allowed && !allowed.Contains(annotation.Id)) continue;
            var anchors = new List<Point>();
            var groups = new List<int>(annotation.Notes.Count);
            var minimumY = double.PositiveInfinity;
            var maximumY = double.NegativeInfinity;
            foreach (var key in annotation.Notes)
            {
                if (!lookup.TryGetValue(key, out var note)) continue;
                // The colour reads every note the block names, including hidden
                // ones, so hiding a group never repaints an unrelated card.
                groups.Add(note.Group);
                if (hiddenGroups.Contains(note.Group)) continue;
                var headY = NoteYAtBeat(note.Beat, geometry);
                if (headY < -noteHeight || headY > Bounds.Height + noteHeight) continue;
                var lane = ProEditorWorkspaceGeometry.GetColumn(note);
                var renderedWidth = GetRenderedNoteWidth(geometry.LaneWidth);
                var noteLeft = geometry.TrackLeft + lane * geometry.LaneWidth +
                               (geometry.LaneWidth - renderedWidth) / 2;
                anchors.Add(new Point(noteLeft + renderedWidth, headY));
                minimumY = Math.Min(minimumY, headY);
                maximumY = Math.Max(maximumY, headY);
            }

            if (anchors.Count == 0)
            {
                // Nothing to point at right now: the notes are hidden or
                // scrolled away, or the chart was edited under the block. Fall
                // back to the stored beat so the card still rides the chart
                // instead of vanishing and reading as a deletion.
                var fallbackY = NoteYAtBeat(annotation.AnchorBeat, geometry);
                if (fallbackY < -noteHeight || fallbackY > Bounds.Height + noteHeight) continue;
                minimumY = fallbackY;
                maximumY = fallbackY;
            }

            var dominant = WindowsGroupVisuals.DominantGroup(groups);
            var accent = groupVisuals.AnnotationAccent(dominant);
            var header = ResolveAnnotationLines(
                accent,
                groupVisuals.NameOf(dominant),
                AnnotationCardHeaderFontSize,
                cardWidth - AnnotationCardPadding * 2,
                1);
            var body = ResolveAnnotationLines(
                accent,
                annotation.Text.Length > 0
                    ? annotation.Text
                    : ChartAnnotationCatalog.PlaceholderText,
                AnnotationCardBodyFontSize,
                cardWidth - AnnotationCardPadding * 2,
                AnnotationCardMaximumBodyLines);

            var headerHeight = header.Count == 0 ? 0 : header[0].Height;
            var bodyHeight = body.Sum(line => line.Height);
            var textHeight = headerHeight + bodyHeight +
                             (headerHeight > 0 && bodyHeight > 0 ? 3 : 0);
            var cardHeight = Math.Max(
                28,
                Math.Min(Bounds.Height - 8, textHeight + AnnotationCardPadding * 2));
            pending.Add(new PendingAnnotationCard(
                annotation.Id,
                cardWidth,
                cardHeight,
                accent,
                header.Count > 0 ? header[0] : null,
                body,
                anchors,
                (minimumY + maximumY) / 2 - cardHeight / 2));
        }
        if (pending.Count == 0) return;

        // Cards keep their id order and are then pushed apart, so two nearby
        // annotations never render on top of each other while the chart scrolls.
        pending.Sort((left, right) => left.DesiredY.CompareTo(right.DesiredY));
        var cursor = 4d;
        foreach (var card in pending)
        {
            var y = Math.Max(cursor, card.DesiredY);
            if (y + card.Height > Bounds.Height - 4)
                y = Math.Max(4, Bounds.Height - 4 - card.Height);
            cursor = y + card.Height + 6;
            var rect = new Rect(cardX, y, card.Width, card.Height);
            DrawAnnotationLeaders(context, geometry, rect, card);
            DrawAnnotationCard(context, rect, card);
            annotationCards.Add(new TimelineAnnotationCard(card.Annotation, rect, dockRight));
        }
    }

    /// <summary>
    /// Column-and-beat to note, for resolving annotation anchors.
    ///
    /// An annotation cannot name a note by <see cref="ChartNote.Id"/>: the
    /// serializers do not persist that guid, so every id changes the moment the
    /// chart is reopened. Column and beat are written to the file, so they are
    /// what a block remembers — which means resolved by lookup. ProEditor 额外轨道
    /// 上的草稿 note 也进这张表（列取 <see cref="ChartNote.DraftColumn"/>，
    /// 由 <see cref="ChartNoteKey.ForNote"/> 统一决定），否则挂在草稿上的批注
    /// 会永远找不到锚点、只能退回到存下来的 beat。Rebuilding the map per frame
    /// was measurable on a long chart, and the document cannot change without the
    /// change serial moving, so it is cached against that.
    /// </summary>
    private Dictionary<ChartNoteKey, ChartNote> AnnotationNoteLookup()
    {
        var document = session?.Document;
        var serial = session?.ChangeSerial ?? -1;
        if (annotationNoteLookup != null &&
            annotationNoteLookupSerial == serial &&
            ReferenceEquals(annotationNoteLookupDocument, document))
            return annotationNoteLookup;

        var lookup = new Dictionary<ChartNoteKey, ChartNote>();
        if (document != null)
        {
            foreach (var note in document.Notes)
                lookup.TryAdd(ChartNoteKey.ForNote(note), note);
        }
        annotationNoteLookup = lookup;
        annotationNoteLookupSerial = serial;
        annotationNoteLookupDocument = document;
        return lookup;
    }

    private void DrawAnnotationLeaders(
        DrawingContext context,
        TimelineGeometry geometry,
        Rect card,
        PendingAnnotationCard pending)
    {
        var cardCenterY = card.Y + card.Height / 2;
        var dockedRight = card.X >= geometry.TrackRight;
        var gutter = dockedRight
            ? Math.Min(card.X + 6, Bounds.Width - 2)
            : Math.Max(card.X - 6, 2);
        var end = new Point(dockedRight ? card.X : card.X + card.Width, 0);
        var drawn = 0;
        foreach (var anchor in pending.Anchors)
        {
            if (drawn >= AnnotationLeaderLimit) break;
            drawn++;
            var start = dockedRight
                ? new Point(Math.Max(anchor.X, geometry.TrackRight), anchor.Y)
                : new Point(Math.Min(anchor.X, geometry.TrackLeft), anchor.Y);
            context.DrawLine(pending.Accent.LeaderPen, start, new Point(gutter, anchor.Y));
            context.DrawLine(
                pending.Accent.LeaderPen,
                new Point(gutter, anchor.Y),
                new Point(gutter, cardCenterY));
            context.DrawLine(
                pending.Accent.LeaderPen,
                new Point(gutter, cardCenterY),
                new Point(end.X, cardCenterY));
            context.DrawEllipse(pending.Accent.Leader, null, start, 1.8, 1.8);
        }
    }

    private static void DrawAnnotationCard(
        DrawingContext context,
        Rect rect,
        PendingAnnotationCard card)
    {
        context.DrawRectangle(card.Accent.CardFill, card.Accent.CardPen, rect, 6, 6);
        context.DrawRectangle(
            card.Accent.CardHeader,
            null,
            new Rect(rect.X + 1.5, rect.Y + 3, 3, Math.Max(4, rect.Height - 6)),
            1.5,
            1.5);
        var textX = rect.X + AnnotationCardPadding;
        var textY = rect.Y + AnnotationCardPadding;
        if (card.Header is { } header)
        {
            context.DrawText(header, new Point(textX, textY));
            textY += header.Height + (card.Body.Count > 0 ? 3 : 0);
        }
        foreach (var line in card.Body)
        {
            if (textY + line.Height > rect.Bottom - 3) break;
            context.DrawText(line, new Point(textX, textY));
            textY += line.Height;
        }
    }

    /// <summary>
    /// Wrapped lines for one card. The cache key carries the accent colour as
    /// well as the text, because the formatted runs embed their brush and two
    /// blocks on differently-coloured groups must not share an entry.
    /// </summary>
    private IReadOnlyList<FormattedText> ResolveAnnotationLines(
        WindowsNoteAccent accent,
        string text,
        double fontSize,
        double maximumWidth,
        int maximumLines)
    {
        if (string.IsNullOrEmpty(text) || maximumWidth <= 8 || maximumLines <= 0)
            return [];
        var key = string.Concat(
            accent.Color.ToString(),
            "|",
            ((int)Math.Round(maximumWidth)).ToString(CultureInfo.InvariantCulture),
            "|",
            ((int)Math.Round(fontSize * 10)).ToString(CultureInfo.InvariantCulture),
            "|",
            text);
        if (annotationTextCache.TryGetValue(key, out var cached)) return cached;
        if (annotationTextCache.Count >= 512) annotationTextCache.Clear();
        var lines = WrapAnnotationText(text, accent.CardText, fontSize, maximumWidth, maximumLines);
        annotationTextCache[key] = lines;
        return lines;
    }

    private static IReadOnlyList<FormattedText> WrapAnnotationText(
        string text,
        IBrush brush,
        double fontSize,
        double maximumWidth,
        int maximumLines)
    {
        var lines = new List<FormattedText>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var current = new System.Text.StringBuilder();
            foreach (var token in AnnotationTokens(paragraph))
            {
                var candidate = current.Length == 0
                    ? token.TrimStart()
                    : current.ToString() + token;
                if (current.Length == 0 || Measure(candidate) <= maximumWidth)
                {
                    current.Clear();
                    current.Append(candidate);
                    continue;
                }
                lines.Add(Build(current.ToString().TrimEnd()));
                if (lines.Count >= maximumLines) return lines;
                current.Clear();
                current.Append(token.TrimStart());
            }
            if (current.Length > 0)
            {
                lines.Add(Build(current.ToString().TrimEnd()));
                if (lines.Count >= maximumLines) return lines;
            }
        }
        return lines;

        double Measure(string value) => new FormattedText(
            value,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            AnnotationTypeface,
            fontSize,
            brush).Width;

        FormattedText Build(string value) => new(
            value,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            AnnotationTypeface,
            fontSize,
            brush);
    }

    /// <summary>
    /// Splits a paragraph so CJK wraps per character and Latin per word —
    /// annotations are written in both, often within the same line.
    /// </summary>
    private static IEnumerable<string> AnnotationTokens(string paragraph)
    {
        var token = new System.Text.StringBuilder();
        foreach (var character in paragraph)
        {
            if (char.IsWhiteSpace(character) || IsWideCharacter(character))
            {
                if (token.Length > 0)
                {
                    yield return token.ToString();
                    token.Clear();
                }
                yield return character.ToString();
                continue;
            }
            token.Append(character);
        }
        if (token.Length > 0) yield return token.ToString();
    }

    private static bool IsWideCharacter(char character) =>
        character >= '\u1100' && (character <= '\u115F' ||
            character >= '\u2E80' && character <= '\uA4CF' ||
            character >= '\uAC00' && character <= '\uD7A3' ||
            character >= '\uF900' && character <= '\uFAFF' ||
            character >= '\uFE30' && character <= '\uFE4F' ||
            character >= '\uFF00' && character <= '\uFF60' ||
            character >= '\uFFE0' && character <= '\uFFE6');

    /// <summary>Routes a click on a card to its annotation. Uses the last render's layout.</summary>
    public bool TryHitAnnotationCard(Point point, out int annotation)
    {
        for (var index = annotationCards.Count - 1; index >= 0; index--)
        {
            var card = annotationCards[index];
            if (!card.Bounds.Contains(point)) continue;
            annotation = card.Annotation;
            return true;
        }
        annotation = 0;
        return false;
    }

    /// <summary>
    /// Where a card landed on the last render, in surface coordinates. The host
    /// floats its editor over this rectangle so typing happens on the sticky
    /// note itself; the surface cannot own the text box, because it draws its
    /// own cards instead of composing controls.
    /// </summary>
    public bool TryGetAnnotationCardBounds(int annotation, out Rect bounds)
    {
        foreach (var card in annotationCards)
        {
            if (card.Annotation != annotation) continue;
            bounds = card.Bounds;
            return true;
        }
        bounds = default;
        return false;
    }

    private sealed record PendingAnnotationCard(
        int Annotation,
        double Width,
        double Height,
        WindowsNoteAccent Accent,
        FormattedText? Header,
        IReadOnlyList<FormattedText> Body,
        IReadOnlyList<Point> Anchors,
        double DesiredY);

    private void DrawCreatorMarker(
        DrawingContext context,
        long userId,
        double centerX,
        double centerY,
        double size)
    {
        var fill = GroupBrushes[
            WindowsOnlineCreatorMarkerPolicy.ColorIndex(userId, GroupBrushes.Length)];
        var center = new Point(centerX, centerY);
        context.DrawEllipse(fill, CreatorMarkerPen, center, size / 2, size / 2);
        if (!onlineCreators.TryGetValue(userId, out var creator) ||
            string.IsNullOrWhiteSpace(creator.Name))
            return;
        if (creator.Avatar != null)
        {
            var bounds = new Rect(
                centerX - size / 2 + 1,
                centerY - size / 2 + 1,
                size - 2,
                size - 2);
            using (context.PushClip(new RoundedRect(bounds, size / 2)))
                context.DrawImage(creator.Avatar, bounds);
            context.DrawEllipse(null, CreatorMarkerPen, center, size / 2, size / 2);
            return;
        }

        var initial = WindowsOnlineCreatorMarkerPolicy.FallbackInitial(creator.Name);
        if (initial.Length == 0) return;
        var fontSize = Math.Clamp(size * .53, 6.5, 8.5);
        var cacheKey = string.Concat(
            initial,
            "\0",
            fontSize.ToString("R", CultureInfo.InvariantCulture));
        if (!creatorTextCache.TryGetValue(cacheKey, out var text))
        {
            if (creatorTextCache.Count >= 256) creatorTextCache.Clear();
            text = new FormattedText(
                initial,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                fontSize,
                CreatorTextBrush);
            creatorTextCache[cacheKey] = text;
        }
        context.DrawText(
            text,
            new Point(centerX - text.Width / 2, centerY - text.Height / 2));
    }

    private void DrawHoldTailResizePreview(
        DrawingContext context,
        TimelineGeometry geometry)
    {
        if (!resizingHoldTail || resizingHoldLane < geometry.MinimumColumn ||
            resizingHoldLane > geometry.MaximumColumn) return;
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var left = geometry.TrackLeft + resizingHoldLane * geometry.LaneWidth +
                   (geometry.LaneWidth - width) / 2;
        var headY = NoteYAtBeat(resizingHoldHead, geometry);
        noteAccent = groupVisuals.ResolveAccent(resizingHoldGroup);
        if (resizingHoldCurrentEnd.HasValue)
        {
            var tailY = NoteYAtBeat(resizingHoldCurrentEnd.Value, geometry);
            DrawHoldInteractionPreview(
                context,
                left,
                headY,
                tailY,
                width,
                noteHeight);
        }
        else
        {
            var tapRect = new Rect(
                left,
                headY - noteHeight / 2,
                width,
                noteHeight);
            using (context.PushOpacity(
                       WindowsTimelineVisualParityPolicy.HoldInteractionStyle.Opacity))
                DrawTapNote(context, tapRect);
            context.DrawRectangle(null, SelectedNotePen, tapRect, 4, 4);
        }
        noteAccent = null;
    }

    private readonly record struct QuickDecorationPlacement(
        ChartNote Note, double Left, double Right, double Top, double Bottom,
        double CenterX, double CenterY, double FontSize);

    private QuickDecorationPlacement? ResolveQuickDecorationPlacementLegacy(Point pointer, TimelineGeometry geometry)
    {
        if (session == null || !quickDecorationActive) return null;
        var document = session.Document;
        var keyCount = Math.Max(1, document.KeyCount);
        var snap = Math.Max(1, session.SnapDivision);
        var beatValue = Math.Max(0, PointerToNoteBeat(pointer.Y).Value);
        var beat = BeatPosition.FromDouble(beatValue);
        var endBeat = BeatPosition.FromDouble(beatValue + 1.0 / snap);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var style = quickDecorationStyle;

        if (quickDecorationKind is 30 or 31)
        {
            var column = WorkspaceColumnAtX(pointer.X, geometry, pointer.Y);
            if (column == NoWorkspaceColumn) return null;
            var note = new ChartNote
            {
                Beat = beat,
                EndBeat = endBeat,
                VividType = quickDecorationKind,
                VividWidth = 1,
                VividDirection = style.Direction,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound
            };
            if (IsOfficialColumn(column, keyCount))
            {
                var startSlot = column * 4 +
                    (subColumnPlacementEnabled ? ResolvePlacementSubColumn(column, pointer.X, geometry) : 0);
                var slots = Math.Clamp(
                    (int)Math.Round(Math.Max(1, trackDecalPlacementWidth) * quickDecorationScale), 1, 16);
                startSlot = Math.Clamp(startSlot, 0, Math.Max(0, keyCount * 4 - 1));
                slots = Math.Clamp(slots, 1, Math.Max(1, keyCount * 4 - startSlot));
                note.Lane = startSlot / 4;
                note.VividSubColumn = startSlot % 4;
                note.VividSubWidth = slots;
            }
            else
            {
                note.OverflowColumn = column;
                note.Lane = 1;
                note.VividSubColumn = -1;
                note.VividSubWidth = 0;
            }
            var (left, right) = VividDecalHorizontalBounds(note, geometry);
            var y1 = YAtBeat(beat.Value, geometry);
            var y2 = YAtBeat(endBeat.Value, geometry);
            return new QuickDecorationPlacement(note, left, right, Math.Min(y1, y2), Math.Max(y1, y2),
                (left + right) / 2, (y1 + y2) / 2, 0);
        }

        // Background decoration or glyph: free X follows the pointer across the
        // track and Y snaps to the current subdivision cell.
        var baseX = PerspectiveUnscaleX(pointer.X, pointer.Y, geometry);
        var unitX = Math.Clamp((baseX - geometry.TrackLeft) / trackWidth, 0.0, 1.0);
        var centerX = geometry.TrackLeft + unitX * trackWidth;
        var centerY = YAtBeat(beat.Value, geometry);
        var lane = Math.Clamp((int)Math.Floor(unitX * keyCount), 0, keyCount - 1);
        if (!string.IsNullOrEmpty(quickDecorationGlyph))
        {
            var fontSize = Math.Max(8, geometry.LaneWidth * 1.55 * quickDecorationScale);
            var widthUnit = Math.Clamp(fontSize * 0.62 / trackWidth, 0.03, 0.9);
            var note = new ChartNote
            {
                Lane = lane,
                Beat = beat,
                VividType = 10,
                VividWidth = 1,
                VividGlyph = quickDecorationGlyph,
                VividGlyphScale = quickDecorationScale,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                BgStartX = unitX,
                BgEndX = unitX,
                BgStartWidth = widthUnit,
                BgEndWidth = widthUnit,
                BgFreeBounds = true,
                BgCurveBefore = style.BgBeforeCurve,
                BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
                VividAngle = style.Angle,
                VividCurve = style.Curve
            };
            return new QuickDecorationPlacement(note,
                centerX - fontSize * 0.5, centerX + fontSize * 0.5,
                centerY - fontSize * 0.6, centerY + fontSize * 0.6,
                centerX, centerY, fontSize);
        }

        var width = Math.Clamp(
            (style.BgWidth > 0.01 ? style.BgWidth : 1.0 / keyCount) * quickDecorationScale, 0.02, 4.0);
        var backgroundNote = new ChartNote
        {
            Lane = lane,
            Beat = beat,
            EndBeat = endBeat,
            VividType = 10,
            VividWidth = 1,
            VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
            VividOpacity = style.Opacity,
            VividPlaySound = style.PlaySound,
            BgStartX = unitX,
            BgEndX = unitX,
            BgStartWidth = width,
            BgEndWidth = width,
            BgFreeBounds = true,
            BgCurveBefore = style.BgBeforeCurve,
            BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
            VividAngle = style.Angle,
            VividCurve = style.Curve
        };
        var top = Math.Min(YAtBeat(beat.Value, geometry), YAtBeat(endBeat.Value, geometry));
        var bottom = Math.Max(YAtBeat(beat.Value, geometry), YAtBeat(endBeat.Value, geometry));
        return new QuickDecorationPlacement(backgroundNote,
            centerX - width * trackWidth / 2, centerX + width * trackWidth / 2,
            top, bottom, centerX, centerY, 0);
    }

    private static bool ContainsKana(string text) =>
        text.Any(ch => ch is >= '\u3040' and <= '\u30FF' or >= '\u31F0' and <= '\u31FF');

    private static bool ContainsHan(string text) =>
        text.Any(ch => ch is >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF');

    private static bool ContainsEmoji(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var value = rune.Value;
            if (value is >= 0x1F000 and <= 0x1FAFF || value is >= 0x2600 and <= 0x27BF ||
                value is 0xFE0F or 0x20E3)
                return true;
        }
        return false;
    }

    private static bool GlyphCoversText(GlyphTypeface glyphTypeface, string text)
    {
        var map = glyphTypeface.CharacterToGlyphMap;
        foreach (var rune in text.EnumerateRunes())
        {
            var value = rune.Value;
            if (value <= 0x20 || value is 0x200D or 0xFE0E or 0xFE0F or 0x20E3) continue;
            if (!map.TryGetGlyph(value, out var glyph) || glyph == 0) return false;
        }
        return true;
    }

    private static bool TryCreateAvailableTypeface(string family, FontWeight weight, string glyph,
        out Typeface typeface)
    {
        typeface = default;
        if (string.IsNullOrWhiteSpace(family)) return false;
        try
        {
            var candidate = new Typeface(new FontFamily(family), FontStyle.Normal, weight);
            if (FontManager.Current.TryGetGlyphTypeface(candidate, out var glyphTypeface) &&
                glyphTypeface != null && GlyphCoversText(glyphTypeface, glyph))
            {
                typeface = candidate;
                return true;
            }
        }
        catch
        {
            // Missing custom font files and invalid family URIs must fall back,
            // not crash the render thread.
        }
        return false;
    }

    private static bool TryCreateAnyTypeface(string family, FontWeight weight, out Typeface typeface)
    {
        typeface = default;
        if (string.IsNullOrWhiteSpace(family)) return false;
        try
        {
            var candidate = new Typeface(new FontFamily(family), FontStyle.Normal, weight);
            if (FontManager.Current.TryGetGlyphTypeface(candidate, out var glyphTypeface) &&
                glyphTypeface != null)
            {
                typeface = candidate;
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool HasMultipleTextElements(string text)
    {
        var count = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            if (string.IsNullOrWhiteSpace(enumerator.GetTextElement())) continue;
            count++;
            if (count > 1) return true;
        }
        return false;
    }

    private static Typeface ResolveVividGlyphTypeface(string glyph, bool straight, string? requestedFamily)
    {
        var kana = ContainsKana(glyph);
        var han = ContainsHan(glyph);
        var emoji = ContainsEmoji(glyph);
        var desiredWeight = straight ? FontWeight.Normal : FontWeight.Bold;
        var candidateFamilies = new List<string>();
        if (!string.IsNullOrWhiteSpace(requestedFamily)) candidateFamilies.Add(requestedFamily);
        // Mixed CJK/emoji text prefers a CJK base family and lets Avalonia's
        // text fallback pick emoji runs; emoji-only text prefers emoji fonts.
        if (han || kana)
        {
            if (straight)
                candidateFamilies.Add(kana ? "MS Gothic" : "SimHei");
            else
                candidateFamilies.Add(kana ? "Yu Gothic UI" : "Microsoft YaHei UI");
        }
        if (emoji)
        {
            candidateFamilies.Add("Segoe UI Emoji");
            candidateFamilies.Add("Segoe UI Symbol");
            candidateFamilies.Add("Noto Color Emoji");
            candidateFamilies.Add("Apple Color Emoji");
        }
        // Legacy straight mode fallback first, then ordinary CJK-aware families.
        if (straight)
        {
            candidateFamilies.Add(kana ? "MS Gothic" : han ? "SimHei" : "Impact");
            candidateFamilies.Add(kana ? "Yu Gothic UI" : han ? "Microsoft YaHei UI" : "Segoe UI");
        }
        else
        {
            candidateFamilies.Add(kana ? "Yu Gothic UI" : han ? "Microsoft YaHei UI" : "Segoe UI");
        }
        candidateFamilies.Add(kana ? "MS Gothic" : han ? "SimHei" : "Arial");
        candidateFamilies.Add(han ? "SimSun" : "Segoe UI");
        candidateFamilies.Add("Arial");
        candidateFamilies.Add("Segoe UI Emoji");
        candidateFamilies.Add("Segoe UI Symbol");
        var weights = new[] { desiredWeight, FontWeight.Normal, FontWeight.SemiBold, FontWeight.Bold };
        foreach (var family in candidateFamilies)
            foreach (var weight in weights)
                if (TryCreateAvailableTypeface(family, weight, glyph, out var candidate))
                    return candidate;
        // Mixed-script color text may not have one font covering every glyph.
        // Pick an available base family; the formatter's per-character fallback
        // then renders the remaining scripts (e.g. CJK + Emoji).
        foreach (var family in candidateFamilies)
            foreach (var weight in weights)
                if (TryCreateAnyTypeface(family, weight, out var fallbackCandidate))
                    return fallbackCandidate;
        // The default font family is provided by the platform theme; this last
        // resort prevents an exception on stripped-down/font-broken systems.
        try
        {
            var defaultFamily = FontFamily.Default;
            if (FontManager.Current.TryGetGlyphTypeface(
                    new Typeface(defaultFamily, FontStyle.Normal, FontWeight.Normal), out _))
                return new Typeface(defaultFamily, FontStyle.Normal, FontWeight.Normal);
        }
        catch
        {
        }
        return new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
    }

    private static FormattedText CreateVividGlyphText(string glyph, Color color, double fontSize, bool straight,
        string? fontFamily = null)
    {
        // 显式字体必须在当前 FontManager 中真实可解析（包括导入的自定义字体）；
        // 文件被删除/字体缺失/字重不可用时自动回退到 CJK 友好字体，绝不把异常留给渲染线程。
        var typeface = ResolveVividGlyphTypeface(glyph, straight, fontFamily);
        return new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, fontSize, new SolidColorBrush(color));
    }

    private static Geometry? BuildVividGlyphGeometry(FormattedText text, Point origin)
    {
        try
        {
            return text.BuildGeometry(origin);
        }
        catch
        {
            return null;
        }
    }

    private QuickDecorationPlacement? ResolveQuickDecorationPlacementLegacy2(Point pointer, TimelineGeometry geometry)
    {
        if (session == null || !quickDecorationActive) return null;
        var document = session.Document;
        var keyCount = Math.Max(1, document.KeyCount);
        var snap = Math.Max(1, session.SnapDivision);
        // The ghost follows the mouse vertically. Snap to the nearest subdivision
        // grid line using the grid coordinate itself (not the note-anchor beat), so
        // the committed bottom edge sits exactly on that line with no gap.
        var rawGridBeat = Math.Max(0, BeatAtY(pointer.Y, geometry));
        var beatValue = Math.Max(0, Math.Round(rawGridBeat * snap) / snap);
        var beat = BeatPosition.FromDouble(beatValue);
        var cellEnd = BeatPosition.FromDouble(beatValue + 1.0 / snap);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var baseX = PerspectiveUnscaleX(pointer.X, pointer.Y, geometry);
        var rawUnit = (baseX - geometry.TrackLeft) / trackWidth;
        var (minFree, maxFree) = VividChartData.BackgroundCenterBounds(keyCount);
        var style = quickDecorationStyle;
        var ordered = quickDecorationOrdered;
        var halfSlots = keyCount * 2;
        var slotIndex = ordered
            ? Math.Clamp((int)Math.Floor(rawUnit * halfSlots), 0, Math.Max(0, halfSlots - 1))
            : -1;
        var slotWidth = 1.0 / halfSlots;
        var slotCenter = (slotIndex + 0.5) * slotWidth;
        var centerX = geometry.TrackLeft + (ordered ? slotCenter : Math.Clamp(rawUnit, minFree, maxFree)) * trackWidth;

        if (quickDecorationKind is 30 or 31)
        {
            var note = new ChartNote
            {
                Beat = beat,
                EndBeat = cellEnd,
                VividType = quickDecorationKind,
                VividWidth = 1,
                VividDirection = style.Direction,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound
            };
            if (ordered)
            {
                // 4 lanes x 2 halves = 8 legal ranges; each one is a half-lane
                // (two quarter slots) and is clamped to the official track.
                var startSlot = slotIndex * 2;
                note.Lane = startSlot / 4;
                note.VividSubColumn = startSlot % 4;
                note.VividSubWidth = 2;
                note.EndBeat = BeatPosition.FromDouble(
                    beatValue + Math.Clamp(quickDecorationScale, 0.25, 8.0) / snap);
            }
            else
            {
                // Arbitrary mode: free normalized X, explicitly allowed outside the
                // track. BgFreeBounds is the persisted free-position marker for
                // decorations; rendering/hit-testing use BgStartX/BgStartWidth.
                // Continuous width so each Ctrl+wheel notch visibly scales a free
                // decoration (rounding to whole 1/4 slots hid small scale changes).
                var widthUnit = Math.Clamp(
                    Math.Max(1, trackDecalPlacementWidth) * quickDecorationScale / (keyCount * 4.0),
                    1.0 / (keyCount * 4.0), 4.0);
                var freeUnit = Math.Clamp(rawUnit, minFree, maxFree);
                note.Lane = Math.Clamp((int)Math.Floor(freeUnit * keyCount), 0, keyCount - 1);
                note.VividSubColumn = -1;
                note.VividSubWidth = 0;
                note.BgFreeBounds = true;
                note.BgStartX = freeUnit;
                note.BgEndX = freeUnit;
                note.BgStartWidth = widthUnit;
                note.BgEndWidth = widthUnit;
            }
            var (left, right) = VividDecalHorizontalBounds(note, geometry);
            var y1 = YAtBeat(note.Beat.Value, geometry);
            var y2 = YAtBeat(note.EndBeat!.Value.Value, geometry);
            return new QuickDecorationPlacement(note, left, right, Math.Min(y1, y2), Math.Max(y1, y2),
                (left + right) / 2, (y1 + y2) / 2, 0);
        }

        var unitX = ordered ? slotCenter : Math.Clamp(rawUnit, minFree, maxFree);
        var lane = Math.Clamp((int)Math.Floor(unitX * keyCount), 0, keyCount - 1);
        var bottomY = YAtBeat(beatValue, geometry);
        if (!string.IsNullOrEmpty(quickDecorationGlyph))
        {
            // Ordered glyph starts smaller so Ctrl+wheel still has visible room
            // before it is capped to the half-lane slot; free mode uses the normal
            // glyph size and scales without a slot cap.
            var fontSize = Math.Max(8, geometry.LaneWidth * (ordered ? 0.40 : 1.55) * quickDecorationScale);
            if (ordered)
            {
                // Keep an ordered glyph inside its half-lane slot; large glyphs are
                // reduced to fit rather than spilling over a neighbouring slot.
                var measure = CreateVividGlyphText(quickDecorationGlyph, Colors.White, fontSize, quickDecorationStraight);
                var slotPx = slotWidth * trackWidth;
                var measured = Math.Max(1, measure.WidthIncludingTrailingWhitespace);
                if (measured > slotPx * 0.92)
                    fontSize *= slotPx * 0.92 / measured;
            }
            var actualScale = fontSize / Math.Max(1, geometry.LaneWidth * 1.55);
            var sample = CreateVividGlyphText(quickDecorationGlyph, Colors.White, fontSize, quickDecorationStraight);
            var widthPx = Math.Max(4, sample.WidthIncludingTrailingWhitespace);
            var heightPx = Math.Max(4, sample.Height);
            var widthUnit = Math.Clamp(widthPx / trackWidth, 0.01, 4.0);
            var note = new ChartNote
            {
                Lane = lane,
                Beat = beat,
                VividType = 10,
                VividWidth = 1,
                VividGlyph = quickDecorationGlyph,
                VividGlyphScale = actualScale,
                VividGlyphStraight = quickDecorationStraight,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                BgStartX = unitX,
                BgEndX = unitX,
                BgStartWidth = widthUnit,
                BgEndWidth = widthUnit,
                BgFreeBounds = true,
                BgCurveBefore = style.BgBeforeCurve,
                BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
                VividAngle = style.Angle,
                VividCurve = style.Curve
            };
            return new QuickDecorationPlacement(note,
                centerX - widthPx / 2.0, centerX + widthPx / 2.0,
                bottomY - heightPx, bottomY, centerX, bottomY - heightPx / 2.0, fontSize);
        }

        // Background decoration shape. Ordered mode fills exactly one half-lane
        // slot; free mode uses the current background width (scaled) at any X.
        var durationBeats = ordered
            ? Math.Clamp(quickDecorationScale, 0.25, 8.0) / snap
            : 1.0 / snap;
        var endBeat = BeatPosition.FromDouble(beatValue + durationBeats);
        var width = ordered
            ? slotWidth
            : Math.Clamp((style.BgWidth > 0.01 ? style.BgWidth : 1.0 / keyCount) * quickDecorationScale, 0.02, 4.0);
        var topWidth = quickDecorationStraight ? width * 0.72 : width;
        var backgroundNote = new ChartNote
        {
            Lane = lane,
            Beat = beat,
            EndBeat = endBeat,
            VividType = 10,
            VividWidth = 1,
            VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
            VividOpacity = style.Opacity,
            VividPlaySound = style.PlaySound,
            BgStartX = unitX,
            BgEndX = unitX,
            BgStartWidth = width,
            BgEndWidth = topWidth,
            BgFreeBounds = true,
            BgCurveBefore = quickDecorationStraight ? 0 : style.BgBeforeCurve,
            BgCurveAfter = quickDecorationStraight ? 0 : style.BgAfterCurve,
            VividAngle = style.Angle,
            VividCurve = quickDecorationStraight ? 0 : style.Curve
        };
        var topY = YAtBeat(endBeat.Value, geometry);
        return new QuickDecorationPlacement(backgroundNote,
            centerX - width * trackWidth / 2.0, centerX + width * trackWidth / 2.0,
            Math.Min(topY, bottomY), Math.Max(topY, bottomY),
            centerX, (topY + bottomY) / 2.0, 0);
    }

    private QuickDecorationPlacement? ResolveQuickDecorationPlacement(Point pointer, TimelineGeometry geometry)
    {
        if (session == null || !quickDecorationActive) return null;
        var document = session.Document;
        var keyCount = Math.Max(1, document.KeyCount);
        var snap = Math.Max(1, session.SnapDivision);
        var rawGridBeat = Math.Max(0, BeatAtY(pointer.Y, geometry));
        var beatValue = Math.Max(0, Math.Round(rawGridBeat * snap) / snap);
        var beat = BeatPosition.FromDouble(beatValue);
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var baseX = PerspectiveUnscaleX(pointer.X, pointer.Y, geometry);
        var rawUnit = (baseX - geometry.TrackLeft) / trackWidth;
        var (minFree, maxFree) = VividChartData.BackgroundCenterBounds(keyCount);
        var style = quickDecorationStyle;
        var ordered = quickDecorationOrdered;
        var scaleX = Math.Clamp(quickDecorationScaleX, 0.05, 16.0);
        var scaleY = Math.Clamp(quickDecorationScaleY, 0.05, 16.0);
        var heightBase = quickDecorationHeightBeats > 0 ? quickDecorationHeightBeats : 1.0 / snap;
        var scaledHeightBeats = Math.Clamp(heightBase * scaleY, 0.008, 512.0);
        var halfSlots = keyCount * 2;
        var slotIndex = ordered
            ? Math.Clamp((int)Math.Floor(rawUnit * halfSlots), 0, Math.Max(0, halfSlots - 1))
            : -1;
        var slotWidth = 1.0 / halfSlots;
        var slotCenter = (slotIndex + 0.5) * slotWidth;
        var unitX = ordered ? slotCenter : Math.Clamp(rawUnit, minFree, maxFree);
        var centerX = geometry.TrackLeft + unitX * trackWidth;
        var bottomY = YAtBeat(beatValue, geometry);
        double QuantizeWidthUnit(double widthUnit)
        {
            if (!quickDecorationWidthOrdered) return widthUnit;
            var lanes = Math.Clamp(Math.Round(widthUnit * keyCount * 4.0) / 4.0, 0.25, 4.0);
            return lanes / keyCount;
        }

        if (quickDecorationKind is 30 or 31)
        {
            var baseWidthUnit = ordered
                ? slotWidth
                : Math.Max(1, trackDecalPlacementWidth) / (keyCount * 4.0);
            var widthBase = quickDecorationWidthLanes > 0 ? quickDecorationWidthLanes / keyCount : baseWidthUnit;
            var widthUnit = QuantizeWidthUnit(Math.Clamp(widthBase * scaleX, 0.002, 16.0));
            var placementQuarters = Math.Clamp((int)Math.Round(widthUnit * keyCount * 4.0), 1, 16);
            var frontQuarters = quickDecorationKind == 31 && quickTintFrontQuarters > 0 ? quickTintFrontQuarters : placementQuarters;
            var backQuarters = quickDecorationKind == 31 && quickTintBackQuarters > 0 ? quickTintBackQuarters : placementQuarters;
            var maxQuarters = Math.Max(frontQuarters, backQuarters);
            var widthUnitForBounds = quickDecorationKind == 31 ? maxQuarters / (keyCount * 4.0) : widthUnit;
            var curveShape = style.Curve is >= 1 and <= 8;
            // Curved tint/mask follows the mouse movement direction in the ghost
            // preview (moving left = flip). When no horizontal movement has been
            // recorded yet, fall back to which side of the ghost center it is on.
            var flip = !double.IsNaN(quickDecorationLastPointerX)
                ? quickDecorationDirectionFlip
                : baseX < centerX;
            var directionValue = curveShape ? (flip ? 1 : 0) : style.Direction;
            var note = new ChartNote
            {
                Lane = Math.Clamp((int)Math.Floor(unitX * keyCount), 0, keyCount - 1),
                Beat = beat,
                EndBeat = BeatPosition.FromDouble(beatValue + scaledHeightBeats),
                VividType = quickDecorationKind,
                VividWidth = 1,
                VividDirection = directionValue,
                // Masks/tints are time-span shapes, not glyph stickers; keeping
                // the quick glyph made the ghost look like a tiny square instead
                // of the actual full-width curved tint preview.
                VividGlyph = "",
                VividGlyphFontFamily = quickDecorationFontFamily,
                VividGlyphRenderMode = quickDecorationGlyphMode,
                VividGlyphScale = 1.0,
                VividGlyphScaleX = 1.0,
                VividGlyphStraight = false,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                VividSubColumn = -1,
                VividSubWidth = quickDecorationKind == 31 ? maxQuarters : 0,
                DecalWidthStartQuarters = quickDecorationKind == 31 ? frontQuarters : 0,
                DecalWidthEndQuarters = quickDecorationKind == 31 ? backQuarters : 0,
                VividAngle = quickDecorationRotation,
                VividCurve = style.Curve,
                BgWaveDensity = style.BgWaveDensity,
                BgAmpBefore = style.BgAmpBefore,
                BgAmpAfter = style.BgAmpAfter,
                BgFreeBounds = true,
                BgStartX = unitX,
                BgEndX = unitX,
                BgStartWidth = widthUnitForBounds,
                BgEndWidth = widthUnitForBounds
            };
            var left = geometry.TrackLeft + (unitX - widthUnitForBounds / 2.0) * trackWidth;
            var right = left + widthUnitForBounds * trackWidth;
            var topY = YAtBeat(note.EndBeat.Value.Value, geometry);
            return new QuickDecorationPlacement(note, left, right, Math.Min(topY, bottomY), Math.Max(topY, bottomY),
                centerX, (topY + bottomY) / 2.0, 0);
        }

        if (quickDecorationKind == 40)
        {
            var baseWidth40 = ordered
                ? slotWidth
                : (style.BgWidth > 0.01 ? style.BgWidth : 1.0 / keyCount);
            var widthBase40 = quickDecorationWidthLanes > 0 ? quickDecorationWidthLanes / keyCount : baseWidth40;
            var width40 = QuantizeWidthUnit(Math.Clamp(widthBase40 * scaleX, 0.002, 16.0));
            var endBeat40 = BeatPosition.FromDouble(beatValue + scaledHeightBeats);
            var mediaNote = new ChartNote
            {
                Lane = Math.Clamp((int)Math.Floor(unitX * keyCount), 0, keyCount - 1),
                Beat = beat,
                EndBeat = endBeat40,
                VividType = 40,
                VividWidth = 1,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                VividMediaData = quickDecorationMediaData,
                VividMediaName = quickDecorationMediaName,
                VividMediaTint = quickDecorationMediaTint,
                VividMediaTintStrength = (int)Math.Round(Math.Clamp(quickDecorationMediaTintStrength, 0, 100)),
                VividAngle = quickDecorationRotation,
                BgFreeBounds = true,
                BgStartX = unitX,
                BgEndX = unitX,
                BgStartWidth = width40,
                BgEndWidth = width40
            };
            var topY40 = YAtBeat(endBeat40.Value, geometry);
            return new QuickDecorationPlacement(mediaNote,
                centerX - width40 * trackWidth / 2.0, centerX + width40 * trackWidth / 2.0,
                Math.Min(topY40, bottomY), Math.Max(topY40, bottomY),
                centerX, (topY40 + bottomY) / 2.0, 0);
        }

        var lane = Math.Clamp((int)Math.Floor(unitX * keyCount), 0, keyCount - 1);
        if (!string.IsNullOrEmpty(quickDecorationGlyph))
        {
            var baseFont = Math.Max(8, geometry.LaneWidth * 1.55);
            var measure = CreateVividGlyphText(quickDecorationGlyph, Colors.White, baseFont,
                quickDecorationStraight, quickDecorationFontFamily);
            var measureGeometry = BuildVividGlyphGeometry(measure, new Point(0, 0));
            var naturalW = measureGeometry != null && measureGeometry.Bounds.Width > 0
                ? measureGeometry.Bounds.Width : Math.Max(1, measure.WidthIncludingTrailingWhitespace);
            var naturalH = measureGeometry != null && measureGeometry.Bounds.Height > 0
                ? measureGeometry.Bounds.Height : Math.Max(1, measure.Height);
            var baseHeightPx = quickDecorationHeightBeats > 0
                ? Math.Abs(YAtBeat(beatValue + quickDecorationHeightBeats, geometry) - bottomY)
                : naturalH;
            var desiredW = Math.Clamp((quickDecorationWidthLanes > 0
                ? quickDecorationWidthLanes * geometry.LaneWidth
                : naturalW) * scaleX, 2, 40000);
            if (quickDecorationWidthOrdered && geometry.LaneWidth > 0.1)
            {
                var widthLanes = Math.Clamp(Math.Round(desiredW / geometry.LaneWidth * 4.0) / 4.0, 0.25, 4.0);
                desiredW = widthLanes * geometry.LaneWidth;
            }
            var desiredH = Math.Clamp(baseHeightPx * scaleY, 2, 40000);
            var fontScale = desiredH / Math.Max(1e-6, naturalH);
            var stretchX = desiredW / Math.Max(1e-6, naturalW * fontScale);
            var widthUnit = Math.Clamp(desiredW / trackWidth, 0.002, 40.0);
            var note = new ChartNote
            {
                Lane = lane,
                Beat = beat,
                VividType = 10,
                VividWidth = 1,
                VividGlyph = quickDecorationGlyph,
                VividGlyphScale = Math.Clamp(fontScale, 0.05, 16.0),
                VividGlyphScaleX = Math.Clamp(stretchX, 0.02, 64.0),
                VividGlyphStraight = quickDecorationStraight,
                VividGlyphFontFamily = quickDecorationFontFamily,
                VividGlyphRenderMode = quickDecorationGlyphMode,
                VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                BgStartX = unitX,
                BgEndX = unitX,
                BgStartWidth = widthUnit,
                BgEndWidth = widthUnit,
                BgFreeBounds = true,
                BgCurveBefore = style.BgBeforeCurve,
                BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
                VividAngle = quickDecorationRotation,
                VividCurve = style.Curve
            };
            return new QuickDecorationPlacement(note,
                centerX - desiredW / 2.0, centerX + desiredW / 2.0,
                bottomY - desiredH, bottomY, centerX, bottomY - desiredH / 2.0,
                baseFont * fontScale);
        }

        var baseWidth = ordered
            ? slotWidth
            : (style.BgWidth > 0.01 ? style.BgWidth : 1.0 / keyCount);
        var widthBase2 = quickDecorationWidthLanes > 0 ? quickDecorationWidthLanes / keyCount : baseWidth;
        var width2 = QuantizeWidthUnit(Math.Clamp(widthBase2 * scaleX, 0.002, 16.0));
        var endBeat = BeatPosition.FromDouble(beatValue + scaledHeightBeats);
        var backgroundNote = new ChartNote
        {
            Lane = lane,
            Beat = beat,
            EndBeat = endBeat,
            VividType = 10,
            VividWidth = 1,
            VividColor = style.Color, VividScriptEffect = style.ScriptEffect ?? "",
            VividOpacity = style.Opacity,
            VividPlaySound = style.PlaySound,
            BgStartX = unitX,
            BgEndX = unitX,
            BgStartWidth = width2,
            BgEndWidth = width2,
            BgFreeBounds = true,
            BgCurveBefore = style.BgBeforeCurve,
            BgCurveAfter = style.BgAfterCurve,
                BgWaveDensity = style.BgWaveDensity, BgAmpBefore = style.BgAmpBefore, BgAmpAfter = style.BgAmpAfter,
            VividAngle = quickDecorationRotation,
            VividCurve = style.Curve
        };
        var topY2 = YAtBeat(endBeat.Value, geometry);
        return new QuickDecorationPlacement(backgroundNote,
            centerX - width2 * trackWidth / 2.0, centerX + width2 * trackWidth / 2.0,
            Math.Min(topY2, bottomY), Math.Max(topY2, bottomY),
            centerX, (topY2 + bottomY) / 2.0, 0);
    }

    private void PlaceQuickDecorationAt(Point pointer)
    {
        if (session == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            StatusChanged?.Invoke(this, "当前谱面为只读或没有编辑权限，不能便捷放置装饰。");
            return;
        }
        var geometry = GetGeometry(session.Document.KeyCount);
        if (ResolveQuickDecorationPlacement(pointer, geometry) is not { } placement) return;
        if (placement.Note.VividType == 40 && string.IsNullOrWhiteSpace(placement.Note.VividMediaData))
        {
            StatusChanged?.Invoke(this, "请先导入图片或 GIF，再放置多媒体装饰。");
            return;
        }
        placement.Note.Id = Guid.NewGuid();
        session.Mutate(document => document.Notes.Add(placement.Note));
        InvalidateVisual();
        StatusChanged?.Invoke(this,
            $"已便捷放置装饰：{QuickDecorationDisplayName()} · {quickDecorationScale:0.##}x（继续移动鼠标预览，右键/Esc 退出）");
    }

    private void DrawVividGlyphDecoration(
        DrawingContext context, ChartNote note, VividNoteStyle style, TimelineGeometry geometry,
        int lane, int span, bool isSelected, bool isValidationIssue, bool ghost = false)
    {
        if (string.IsNullOrEmpty(note.VividGlyph)) return;
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var keyCount = Math.Max(1, geometry.KeyCount);
        double centerX;
        if (double.IsFinite(note.BgStartX))
            centerX = geometry.TrackLeft + note.BgStartX * trackWidth;
        else
        {
            var defaultCenterX = note.OverflowColumn != 0
                ? (note.OverflowColumn + 0.5) / keyCount
                : (lane + span / 2.0) / Math.Max(1, geometry.KeyCount);
            centerX = geometry.TrackLeft + defaultCenterX * trackWidth;
        }
        var scale = note.VividGlyphScale > 0 ? Math.Clamp(note.VividGlyphScale, 0.05, 16.0) : 1.0;
        var stretchX = note.VividGlyphScaleX > 0 ? Math.Clamp(note.VividGlyphScaleX, 0.02, 64.0) : 1.0;
        var fontSize = Math.Max(4, geometry.LaneWidth * 1.55 * scale);
        var color = VividNoteVisuals.BackgroundColor(style.Color);
        var alpha = ghost
            ? (byte)155
            : vividBackgroundOpaquePass
                ? (byte)255
                : (byte)Math.Clamp(255 * Math.Clamp(style.Opacity, 5, 100) / 100.0, 0, 255);
        var glyphColor = Color.FromArgb(alpha, color.R, color.G, color.B);
        var text = CreateVividGlyphText(note.VividGlyph, glyphColor, fontSize, note.VividGlyphStraight,
            note.VividGlyphFontFamily);
        // Glyph ink bottom sits on the current beat line (quick placement uses
        // CurrentBeat). Geometry bounds are used instead of FormattedText.Height
        // so font ascent/descent padding cannot leave a visual gap.
        var bottomY = YAtBeat(note.Beat.Value, geometry);
        // Auto mode renders Emoji and multi-character strings as colored text:
        // color/bitmap fonts often return a non-empty geometry that draws
        // nothing, and multi-glyph geometric runs are fragile under stretch.
        // Explicit 几何 (1) still uses geometry, explicit 彩色 (2) uses text.
        var forceColoredText = note.VividGlyphRenderMode == 2 ||
            (note.VividGlyphRenderMode == 0 &&
             (ContainsEmoji(note.VividGlyph) || HasMultipleTextElements(note.VividGlyph)));
        var glyphGeometry = forceColoredText
            ? null
            : BuildVividGlyphGeometry(text, new Point(0, 0));
        Rect bounds;
        if (!forceColoredText && glyphGeometry is not null &&
            glyphGeometry.Bounds.Width > 0.5 && glyphGeometry.Bounds.Height > 0.5)
        {
            var gb = glyphGeometry.Bounds;
            var drawWidth = Math.Max(4, gb.Width * stretchX);
            var drawHeight = Math.Max(4, gb.Height);
            var glyphTransform =
                Matrix.CreateTranslation(-gb.Center.X, -gb.Bottom) *
                Matrix.CreateScale(stretchX, 1) *
                Matrix.CreateTranslation(centerX, bottomY);
            var glyphAnchorY = bottomY - drawHeight / 2.0;
            using var glyphRotation = Math.Abs(note.VividAngle) > 0.01
                ? context.PushTransform(
                    Matrix.CreateTranslation(-centerX, -glyphAnchorY) *
                    Matrix.CreateRotation(note.VividAngle * Math.PI / 180.0) *
                    Matrix.CreateTranslation(centerX, glyphAnchorY))
                : default;
            using (context.PushTransform(glyphTransform))
                context.DrawGeometry(new SolidColorBrush(glyphColor), null, glyphGeometry);
            bounds = new Rect(centerX - drawWidth / 2.0 - 3, bottomY - drawHeight - 3,
                drawWidth + 6, drawHeight + 6);
            if (ghost)
            {
                // The dashed box bottom is exactly the snap-grid line position.
                var ghostBounds = new Rect(centerX - drawWidth / 2.0 - 2, bottomY - drawHeight - 2,
                    drawWidth + 4, drawHeight + 2);
                context.DrawRectangle(null,
                    new Pen(new SolidColorBrush(Color.Parse("#BFEAFF")), 1.1,
                        new DashStyle([4, 3], 0)), ghostBounds, 3, 3);
                return;
            }
        }
        else
        {
            var width = Math.Max(4, text.WidthIncludingTrailingWhitespace);
            var height = Math.Max(4, text.Height);
            var colorTextCenterY = bottomY - height / 2.0;
            using var colorTextRotation = Math.Abs(note.VividAngle) > 0.01
                ? context.PushTransform(
                    Matrix.CreateTranslation(-centerX, -colorTextCenterY) *
                    Matrix.CreateRotation(note.VividAngle * Math.PI / 180.0) *
                    Matrix.CreateTranslation(centerX, colorTextCenterY))
                : default;
            using var colorTextStretch = Math.Abs(stretchX - 1.0) > 0.01
                ? context.PushTransform(
                    Matrix.CreateTranslation(-centerX, -colorTextCenterY) *
                    Matrix.CreateScale(stretchX, 1) *
                    Matrix.CreateTranslation(centerX, colorTextCenterY))
                : default;
            context.DrawText(text, new Point(centerX - width / 2.0, bottomY - height));
            bounds = new Rect(centerX - width * stretchX / 2.0 - 3, bottomY - height - 3,
                width * stretchX + 6, height + 6);
        }
        if (isSelected || isValidationIssue)
        {
            context.DrawRectangle(isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush,
                isValidationIssue ? ValidationIssuePen : SelectedNotePen, bounds, 4, 4);
        }
    }

    private void DrawVividMediaDecoration(DrawingContext context, ChartNote note, TimelineGeometry geometry,
        double left, double right, double top, double bottom, bool isSelected, bool isValidationIssue)
    {
        var rect = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        var mediaAngle = note.VividAngle;
        using var mediaRotation = Math.Abs(mediaAngle) > 0.01
            ? context.PushTransform(
                Matrix.CreateTranslation(-rect.Center.X, -rect.Center.Y) *
                Matrix.CreateRotation(mediaAngle * Math.PI / 180.0) *
                Matrix.CreateTranslation(rect.Center.X, rect.Center.Y))
            : default;
        var entry = VividMediaCache.Get(note.VividMediaData);
        if (entry == null)
        {
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(85, 40, 52, 64)), rect);
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#8FB8D0")), 1,
                new DashStyle([4, 3], 0)), rect);
            if (isSelected || isValidationIssue)
                context.DrawRectangle(isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush,
                    isValidationIssue ? ValidationIssuePen : SelectedNotePen, rect, 3, 3);
            return;
        }
        var tintColor = VividNoteVisuals.ParseColor(note.VividColor ?? "#4C8DFF") ?? Color.Parse("#4C8DFF");
        var bitmap = note.VividMediaTint
            ? entry.GetTintedFrame(tintColor, Math.Clamp(note.VividMediaTintStrength, 0, 100))
            : entry.CurrentFrame();
        var opacity = Math.Clamp(note.VividOpacity, 0, 100) / 100.0;
        using (context.PushOpacity(opacity))
            context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), rect);
        if (isSelected || isValidationIssue)
            context.DrawRectangle(isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush,
                isValidationIssue ? ValidationIssuePen : SelectedNotePen, rect, 3, 3);
    }

    private void EnsureMediaAnimationTimer()
    {
        var hasAnimated = false;
        if (session?.Document.IsVivid4Ksp == true)
        {
            foreach (var note in session.Document.Notes)
            {
                if (note.VividType == 40 && VividMediaCache.IsAnimated(note.VividMediaData))
                {
                    hasAnimated = true;
                    break;
                }
            }
        }
        if (!hasAnimated && quickDecorationActive && quickDecorationKind == 40 &&
            VividMediaCache.IsAnimated(quickDecorationMediaData))
            hasAnimated = true;
        if (editorBackgroundPlayer.NeedsAnimation) hasAnimated = true;
        if (hasAnimated)
        {
            if (mediaAnimationTimer == null)
            {
                mediaAnimationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                mediaAnimationTimer.Tick += (_, _) =>
                {
                    editorBackgroundPlayer.Tick();
                    InvalidateVisual();
                };
            }
            // Restart a previously stopped timer: cancelling a quick GIF
            // preview stops the timer, then placing the GIF later must resume
            // playback while the editor/playback is paused.
            if (!mediaAnimationTimer.IsEnabled) mediaAnimationTimer.Start();
        }
        else
        {
            if (mediaAnimationTimer?.IsEnabled == true) mediaAnimationTimer.Stop();
        }
    }

    private static (Geometry Geometry, Matrix Fit, Matrix Inverse)? BuildVividGlyphFit(
        string glyph, string? fontFamily, bool legacyStraight,
        double left, double right, double top, double bottom)
    {
        if (string.IsNullOrEmpty(glyph)) return null;
        var text = CreateVividGlyphText(glyph, Colors.White, 100, legacyStraight, fontFamily);
        var geometry = BuildVividGlyphGeometry(text, new Point(0, 0));
        if (geometry is null) return null;
        var gb = geometry.Bounds;
        if (gb.Width <= 0.01 || gb.Height <= 0.01) return null;
        var targetW = Math.Max(1, right - left);
        var targetH = Math.Max(1, bottom - top);
        var sx = targetW / gb.Width;
        var sy = targetH / gb.Height;
        var cx = (left + right) / 2.0;
        var cy = (top + bottom) / 2.0;
        var fit = Matrix.CreateTranslation(-gb.Center.X, -gb.Center.Y) *
                  Matrix.CreateScale(sx, sy) *
                  Matrix.CreateTranslation(cx, cy);
        var inverse = Matrix.CreateTranslation(-cx, -cy) *
                      Matrix.CreateScale(1.0 / sx, 1.0 / sy) *
                      Matrix.CreateTranslation(gb.Center.X, gb.Center.Y);
        return (geometry, fit, inverse);
    }

    private bool DrawVividGlyphDecal(DrawingContext context, ChartNote note, TimelineGeometry geometry,
        double left, double right, double top, double bottom, bool preview,
        bool isSelected, bool isValidationIssue)
    {
        if (note.VividType is not (30 or 31) || string.IsNullOrEmpty(note.VividGlyph)) return false;
        if (BuildVividGlyphFit(note.VividGlyph, note.VividGlyphFontFamily, note.VividGlyphStraight,
                left, right, top, bottom) is not { } fit)
            return true;
        var custom = VividNoteVisuals.ParseColor(note.VividColor ?? "#4C8DFF");
        var color = custom ?? Color.Parse("#4C8DFF");
        var decalCenterX = (left + right) / 2.0;
        var decalCenterY = (top + bottom) / 2.0;
        using var glyphDecalRotation = Math.Abs(note.VividAngle) > 0.01
            ? context.PushTransform(
                Matrix.CreateTranslation(-decalCenterX, -decalCenterY) *
                Matrix.CreateRotation(note.VividAngle * Math.PI / 180.0) *
                Matrix.CreateTranslation(decalCenterX, decalCenterY))
            : default;
        if (preview)
        {
            var previewAlpha = (byte)Math.Clamp(
                (int)Math.Round(235.0 * Math.Clamp(VividNoteStyle.FromNote(note).Opacity, 5, 100) / 100.0), 20, 235);
            var previewFill = note.VividType == 30
                ? new SolidColorBrush(Color.FromArgb(110, 8, 12, 16))
                : new SolidColorBrush(Color.FromArgb(previewAlpha, color.R, color.G, color.B));
            using (context.PushTransform(fit.Fit))
                context.DrawGeometry(previewFill, new Pen(new SolidColorBrush(Color.Parse("#BFEAFF")), 1.3),
                    fit.Geometry);
            return true;
        }
        if (note.VividType == 30)
        {
            using (context.PushTransform(fit.Fit))
            {
                context.DrawGeometry(SurfaceBrush, null, fit.Geometry);
                using (context.PushGeometryClip(fit.Geometry))
                using (context.PushTransform(fit.Inverse))
                    DrawChartBackground(context);
            }
        }
        else
        {
            var alpha = (byte)Math.Clamp((int)Math.Round(255.0 * Math.Clamp(note.VividOpacity, 0, 100) / 100.0), 0, 255);
            var fill = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            using (context.PushTransform(fit.Fit))
                context.DrawGeometry(fill, null, fit.Geometry);
        }
        if (isSelected || isValidationIssue)
        {
            using (context.PushTransform(fit.Fit))
                context.DrawGeometry(null,
                    isValidationIssue ? ValidationIssuePen : SelectedNotePen, fit.Geometry);
        }
        return true;
    }

    private void DrawQuickDecorationPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (!quickDecorationActive || !quickDecorationHasPointer || session == null) return;
        if (ResolveQuickDecorationPlacement(quickDecorationPointer, geometry) is not { } placement) return;
        var style = quickDecorationStyle;
        EnsureMediaAnimationTimer();
        if (placement.Note.VividType == 40)
        {
            DrawVividMediaDecoration(context, placement.Note, geometry,
                placement.Left, placement.Right, placement.Top, placement.Bottom,
                isSelected: false, isValidationIssue: false);
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(235, 190, 238, 255)), 1.3,
                new DashStyle([4, 3], 0)),
                new Rect(placement.Left, placement.Top,
                    Math.Max(1, placement.Right - placement.Left), Math.Max(1, placement.Bottom - placement.Top)));
            return;
        }
        if (placement.Note.VividType is 30 or 31)
        {
            if (!string.IsNullOrEmpty(placement.Note.VividGlyph))
            {
                DrawVividGlyphDecal(context, placement.Note, geometry,
                    placement.Left, placement.Right, placement.Top, placement.Bottom,
                    preview: true, isSelected: false, isValidationIssue: false);
                return;
            }
            var color = VividNoteVisuals.ParseColor(style.Color) ?? Color.Parse("#7FC8FF");
            var ghostAlpha = (byte)Math.Clamp((int)Math.Round(235.0 * Math.Clamp(style.Opacity, 5, 100) / 100.0), 20, 235);
            var fill = placement.Note.VividType == 30
                ? new SolidColorBrush(Color.FromArgb(95, 5, 9, 13))
                : new SolidColorBrush(Color.FromArgb(ghostAlpha, color.R, color.G, color.B));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(235, 190, 238, 255)), 1.3);
            var previewCenter = (placement.Left + placement.Right) / 2.0;
            var previewSlot = geometry.LaneWidth / 4.0;
            var previewFrontQ = placement.Note.VividType == 31 && placement.Note.DecalWidthStartQuarters > 0
                ? placement.Note.DecalWidthStartQuarters
                : placement.Note.VividType == 31 && placement.Note.VividSubWidth > 0 ? placement.Note.VividSubWidth : 4;
            var previewEndQ = placement.Note.VividType == 31 && placement.Note.DecalWidthEndQuarters > 0
                ? placement.Note.DecalWidthEndQuarters
                : placement.Note.VividType == 31 && placement.Note.VividSubWidth > 0 ? placement.Note.VividSubWidth : 4;
            var hasVariablePreview = placement.Note.VividType == 31 &&
                (placement.Note.DecalWidthStartQuarters > 0 || placement.Note.DecalWidthEndQuarters > 0 || quickTintFrontQuarters > 0 || quickTintBackQuarters > 0);
            var previewMirror = placement.Note.VividType == 31 && placement.Note.VividCurve is >= 1 and <= 8 &&
                                placement.Note.VividDirection == 1;
            foreach (var part in BuildVividDecalGeometries(
                         placement.Left, placement.Right, placement.Top, placement.Bottom,
                         style.Direction, geometry, placement.Note.VividCurve,
                         placement.Note.BgWaveDensity, placement.Note.BgAmpBefore, placement.Note.BgAmpAfter,
                         hasVariablePreview ? previewCenter - previewFrontQ * previewSlot / 2.0 : double.NaN,
                         hasVariablePreview ? previewCenter + previewFrontQ * previewSlot / 2.0 : double.NaN,
                         hasVariablePreview ? previewCenter - previewEndQ * previewSlot / 2.0 : double.NaN,
                         hasVariablePreview ? previewCenter + previewEndQ * previewSlot / 2.0 : double.NaN,
                         previewMirror, placement.Note.VividType == 31))
                context.DrawGeometry(fill, pen, part);
            return;
        }
        if (!string.IsNullOrEmpty(placement.Note.VividGlyph))
        {
            var ghostHeadY = NoteYAtBeat(placement.Note.Beat, geometry);
            var ghostScale = PerspectiveScaleAtY(ghostHeadY, geometry);
            var ghostCenter = PerspectiveCenterX(geometry);
            using var ghostPerspective = Math.Abs(ghostScale - 1.0) > 1e-6
                ? context.PushTransform(
                    Matrix.CreateTranslation(-ghostCenter, -ghostHeadY) *
                    Matrix.CreateScale(ghostScale, ghostScale) *
                    Matrix.CreateTranslation(ghostCenter, ghostHeadY))
                : default;
            DrawVividGlyphDecoration(context, placement.Note, style, geometry,
                placement.Note.Lane, 1, isSelected: false, isValidationIssue: false, ghost: true);
            return;
        }
        var background = placement.Note;
        var bgGhostHeadY = NoteYAtBeat(background.Beat, geometry);
        var bgGhostScale = PerspectiveScaleAtY(bgGhostHeadY, geometry);
        var bgGhostCenter = PerspectiveCenterX(geometry);
        using var bgGhostPerspective = Math.Abs(bgGhostScale - 1.0) > 1e-6
            ? context.PushTransform(
                Matrix.CreateTranslation(-bgGhostCenter, -bgGhostHeadY) *
                Matrix.CreateScale(bgGhostScale, bgGhostScale) *
                Matrix.CreateTranslation(bgGhostCenter, bgGhostHeadY))
            : default;
        var bgTrackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var bgCenterX = geometry.TrackLeft +
            (double.IsFinite(background.BgStartX) ? background.BgStartX : 0.5) * bgTrackWidth;
        var bottomWidth = Math.Max(2, background.BgStartWidth * bgTrackWidth);
        var topWidth = Math.Max(2, background.BgEndWidth * bgTrackWidth);
        var bgBottomY = YAtBeat(background.Beat.Value, geometry);
        var bgTopY = YAtBeat((background.EndBeat ?? background.Beat).Value, geometry);
        var ghostPolygon = BuildVividPolygon([
            new Point(bgCenterX - bottomWidth / 2, bgBottomY),
            new Point(bgCenterX + bottomWidth / 2, bgBottomY),
            new Point(bgCenterX + topWidth / 2, bgTopY),
            new Point(bgCenterX - topWidth / 2, bgTopY)
        ]);
        var color2 = VividNoteVisuals.BackgroundColor(style.Color);
        var ghostAlpha2 = (byte)Math.Clamp((int)Math.Round(235.0 * Math.Clamp(style.Opacity, 5, 100) / 100.0), 20, 235);
        var brush2 = new SolidColorBrush(Color.FromArgb(ghostAlpha2, color2.R, color2.G, color2.B));
        context.DrawGeometry(brush2, new Pen(new SolidColorBrush(Color.Parse("#BFEAFF")), 1.1,
            new DashStyle([4, 3], 0)), ghostPolygon);
    }

    private void DrawPlacementPreview(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null || !placingNote || placementLane == NoWorkspaceColumn) return;
        TimelinePlacement placement;
        try
        {
            placement = TimelinePlacementGeometry.Resolve(
                ResolveEffectivePlacementGesture(placementStartBeat, placementCurrentBeat),
                placementStartBeat,
                placementCurrentBeat,
                session.SnapDivision);
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            return;
        }

        var placementStyle = VividPlacementStyle.Normalized();
        if (placementStyle.Kind is 30 or 31)
        {
            // Preview the decoration with the exact footprint the commit will
            // use: same YAtBeat range, same 16-track sub-column/width rule, and
            // the selected square / corner-triangle shape.
            var keyCount = Math.Max(1, session.Document.KeyCount);
            var previewEnd = placement.Kind == TimelinePlacementKind.Hold && placement.EndBeat.HasValue
                ? placement.EndBeat.Value
                : BeatPosition.FromDouble(placement.StartBeat.Value + 1.0 / Math.Max(1, session.SnapDivision));
            var top = Math.Min(YAtBeat(placement.StartBeat.Value, geometry), YAtBeat(previewEnd.Value, geometry));
            var bottom = Math.Max(YAtBeat(placement.StartBeat.Value, geometry), YAtBeat(previewEnd.Value, geometry));
            double previewLeft, previewRight;
            if (placementLane < 0 || placementLane >= keyCount)
            {
                previewLeft = geometry.TrackLeft + placementLane * geometry.LaneWidth;
                previewRight = previewLeft + geometry.LaneWidth;
            }
            else
            {
                var slot = geometry.LaneWidth / 4.0;
                var startSlot = Math.Clamp(
                    placementLane * 4 + (subColumnPlacementEnabled && placementSubColumn is >= 0 and <= 3
                        ? placementSubColumn : 0),
                    0, Math.Max(0, keyCount * 4 - 1));
                var slots = Math.Clamp(trackDecalPlacementWidth, 1, Math.Max(1, keyCount * 4 - startSlot));
                previewLeft = geometry.TrackLeft + startSlot * slot;
                previewRight = previewLeft + slots * slot;
            }
            var c = VividNoteVisuals.ParseColor(placementStyle.Color) ?? Color.Parse("#9FB8FF");
            var previewFill = new SolidColorBrush(Color.FromArgb(165, c.R, c.G, c.B));
            var previewPen = new Pen(new SolidColorBrush(c), 1.4);
            foreach (var part in BuildVividDecalGeometries(
                         previewLeft, previewRight, top, bottom, placementStyle.Direction, geometry, placementStyle.Curve,
                         placementStyle.BgWaveDensity, placementStyle.BgAmpBefore, placementStyle.BgAmpAfter,
                         double.NaN, double.NaN, double.NaN, double.NaN, false, placementStyle.Kind == 31))
                context.DrawGeometry(previewFill, previewPen, part);
            noteAccent = null;
            return;
        }
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var left = geometry.TrackLeft + placementLane * geometry.LaneWidth +
                   (geometry.LaneWidth - width) / 2;
        var startY = NoteYAtBeat(placement.StartBeat, geometry);
        // The preview wears the colour of the group the note will land in, so a
        // mapper assigning as they place can see the grouping appear.
        noteAccent = groupVisuals.ResolveAccent(PlacementGroup);
        if (session.Document.IsRmFree && placement.Kind == TimelinePlacementKind.Hold && placement.EndBeat.HasValue)
        {
            var rmX = RmFreeRules.XForLane(session.Document.KeyCount, Math.Clamp(placementLane, 0, session.Document.KeyCount - 1));
            DrawRmSlidePath(
                context,
                geometry,
                placement.StartBeat,
                rmX,
                [(placement.EndBeat.Value, rmX)],
                selected: false,
                opacity: WindowsTimelineVisualParityPolicy.HoldInteractionStyle.Opacity,
                draft: true);
            noteAccent = null;
            return;
        }
        if (placement.Kind == TimelinePlacementKind.Hold && placement.EndBeat.HasValue)
        {
            var endY = NoteYAtBeat(placement.EndBeat.Value, geometry);
            DrawHoldInteractionPreview(
                context,
                left,
                startY,
                endY,
                width,
                noteHeight);
            noteAccent = null;
            return;
        }
        var tapRect = new Rect(
            left,
            startY - noteHeight / 2,
            width,
            noteHeight);
        using (context.PushOpacity(
                   WindowsTimelineVisualParityPolicy.HoldInteractionStyle.Opacity))
            DrawTapNote(context, tapRect);
        noteAccent = null;
    }

    private void DrawHoldInteractionPreview(
        DrawingContext context,
        double left,
        double headY,
        double tailY,
        double width,
        double renderedNoteHeight)
    {
        var style = WindowsTimelineVisualParityPolicy.HoldInteractionStyle;
        using (context.PushOpacity(style.Opacity))
            DrawLongNote(
                context,
                left,
                headY,
                tailY,
                width,
                renderedNoteHeight);
        context.DrawLine(
            HoldTailPen,
            new Point(left + style.TailLineInset, tailY),
            new Point(left + width - style.TailLineInset, tailY));
    }

    private Rect GetNoteBounds(
        ChartNote note,
        TimelineGeometry geometry,
        double pixelsPerBeat,
        double currentBeat)
    {
        var column = ProEditorWorkspaceGeometry.GetColumn(note);
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var left = geometry.TrackLeft + column * geometry.LaneWidth +
                   (geometry.LaneWidth - width) / 2;
        if (session?.Document.IsVivid4Ksp == true && !note.VividBackground)
        {
            var style = VividNoteStyle.FromNote(note);
            if (style.Kind is not (20 or 21 or 22 or 23))
            {
                var (leftBound, rightBound) = VividNoteHorizontalBounds(note, geometry, column);
                if (rightBound > leftBound + 0.1)
                {
                    left = leftBound;
                    width = Math.Max(4, rightBound - leftBound);
                }
            }
        }
        var headY = NoteYAtBeat(note.Beat, geometry, pixelsPerBeat, currentBeat);
        if (!note.EndBeat.HasValue)
            return new Rect(left, headY - noteHeight / 2, width, noteHeight);

        var tailY = NoteYAtBeat(note.EndBeat.Value, geometry, pixelsPerBeat, currentBeat);
        return new Rect(
            left,
            Math.Min(headY, tailY) - noteHeight / 2,
            width,
            Math.Abs(tailY - headY) + noteHeight);
    }

    private Rect GetNoteBounds(ChartNote note, TimelineGeometry geometry) =>
        GetNoteBounds(note, geometry, EffectivePixelsPerBeat, CurrentBeat);

    private double GetRenderedNoteWidth(double laneWidth) =>
        Math.Min(noteWidth, Math.Max(12, laneWidth - 6));

    private void DrawTiming(
        DrawingContext context,
        TimelineGeometry geometry,
        double minimumBeat,
        double maximumBeat)
    {
        if (session == null) return;
        if (movingTiming)
        {
            _ = timingIndex.Query(minimumBeat, maximumBeat, visibleTimings);
            visibleTimings.RemoveAll(timing => timingMoveOrigins.ContainsKey(timing.Id));
            _ = timingMovePreviewIndex.Query(minimumBeat, maximumBeat, visibleTimingMovePreviews);
            timingDrawEvents.Clear();
            timingDrawEvents.AddRange(visibleTimings);
            timingDrawEvents.AddRange(visibleTimingMovePreviews);
            timingDrawEvents.Sort(CompareTimingDrawOrder);
            TimelineTimingLayout.BuildLabels(
                timingDrawEvents,
                geometry.TrackLeft - MeasureNumberRailWidth,
                beat => YAtBeat(beat, geometry),
                text => GetTimingText(text).WidthIncludingTrailingWhitespace,
                visibleTimingLabels);
        }
        else
        {
            BuildTimingLabelsForRange(geometry, minimumBeat, maximumBeat);
        }
        foreach (var label in visibleTimingLabels)
        {
            if (erasingStroke && erasedTimingIds.Contains(label.Timing.Id)) continue;
            var bounds = label.Bounds;
            var anchorY = label.AnchorY;

            var color = TimingCategoryBrush(label.Category);
            context.DrawLine(
                TimingConnectorPen,
                new Point(bounds.Right, bounds.Top + bounds.Height / 2),
                new Point(geometry.TrackLeft, anchorY));
            context.DrawRectangle(
                TimingLabelBackgroundBrush,
                selectedTimingIds.Contains(label.Timing.Id) ? SelectedTimingPen : TimingCategoryPen(label.Category),
                bounds,
                3,
                3);
            context.FillRectangle(
                color,
                new Rect(bounds.X + 4, bounds.Y + 4, 3, bounds.Height - 8));
            var text = GetTimingText(label.Text);
            context.DrawText(
                text,
                new Point(
                    bounds.X + 12,
                    bounds.Y + (bounds.Height - text.Height) / 2));
            if (WindowsOnlineCreatorMarkerPolicy.ShouldDraw(
                    isPlaybackActive,
                    label.Timing.OnlineCreatorUserId))
                DrawCreatorMarker(
                    context,
                    label.Timing.OnlineCreatorUserId,
                    bounds.Left - 7,
                    bounds.Top + bounds.Height / 2,
                    WindowsOnlineCreatorMarkerPolicy.TimingMarkerSize);
            context.FillRectangle(color, new Rect(geometry.TrackLeft, anchorY - 1, 12, 2));
        }
    }

    private void RebuildVsmEffectMarkers()
    {
        vsmEffectMarkers.Clear();
        vsmModInfoByBeat.Clear();
        vsmModNamesByBeat.Clear();
        vsmBeatByKey.Clear();
        vsmEndBeatByKey.Clear();
        if (session == null)
        {
            selectedVsmMarkerKeys.Clear();
            vsmInfoKey = null;
            return;
        }
        var document = session.Document;
        if (!document.IsVivid4Ksp || document.Vivid == null || string.IsNullOrWhiteSpace(document.Vivid.VsmRaw))
        {
            selectedVsmMarkerKeys.Clear();
            vsmInfoKey = null;
            return;
        }
        if (string.IsNullOrWhiteSpace(document.Vivid.VsmRaw)) return;
        try
        {
            var map = new TimingMap(document.Timing);
            var chart = VsmText.Parse(document.Vivid.VsmRaw, map, "vsm");
            var groups = new Dictionary<long, (double Beat, double EndBeat, bool Scroll, bool Other, int Count)>();
            foreach (var mod in chart.Mods)
            {
                if (string.IsNullOrWhiteSpace(mod.ModName)) continue;
                var beat = map.MillisecondsToBeat(mod.Time).Value;
                if (!double.IsFinite(beat) || beat < 0) continue;
                var endBeat = map.MillisecondsToBeat(mod.EffectiveEnd).Value;
                if (!double.IsFinite(endBeat) || endBeat < beat) endBeat = beat;
                var key = (long)Math.Round(beat * 1000d);
                var isScroll = mod.ModName is "velocity" or "scrollspeed" ||
                               mod.ModName.StartsWith("scrollind", StringComparison.Ordinal);
                if (groups.TryGetValue(key, out var entry))
                    groups[key] = (entry.Beat, Math.Max(entry.EndBeat, endBeat),
                        entry.Scroll || isScroll, entry.Other || !isScroll, entry.Count + 1);
                else
                    groups[key] = (beat, endBeat, isScroll, !isScroll, 1);
                vsmEndBeatByKey[key] = Math.Max(
                    vsmEndBeatByKey.TryGetValue(key, out var knownEnd) ? knownEnd : beat, endBeat);
                if (!vsmModNamesByBeat.TryGetValue(key, out var names))
                {
                    names = [];
                    vsmModNamesByBeat[key] = names;
                    vsmModInfoByBeat[key] = [];
                }
                if (!names.Contains(mod.ModName)) names.Add(mod.ModName);
                var proxyText = mod.Proxy >= 0 ? " · P" + mod.Proxy.ToString(CultureInfo.InvariantCulture) : "";
                vsmModInfoByBeat[key].Add(
                    $"{mod.ModName}  {VsmText.FormatValue(mod.Value1)}→{VsmText.FormatValue(mod.Value2)}  [{mod.Easing}]{proxyText}");
                vsmBeatByKey[key] = beat;
            }
            foreach (var entry in groups.Values)
                vsmEffectMarkers.Add(new VsmEffectMarker(entry.Beat, entry.EndBeat, entry.Scroll, entry.Other, entry.Count));
            vsmEffectMarkers.Sort((a, b) => a.Beat.CompareTo(b.Beat));
            // Drop selections of beats that no longer carry a mod; keep the rest so
            // undoing/redoing an edit does not throw the user's marker selection away.
            selectedVsmMarkerKeys.RemoveWhere(key => !groups.ContainsKey(key));
            if (vsmInfoKey is long infoKey && !groups.ContainsKey(infoKey))
                vsmInfoKey = selectedVsmMarkerKeys.Count > 0 ? selectedVsmMarkerKeys.Max() : null;
        }
        catch
        {
            vsmEffectMarkers.Clear();
            vsmModInfoByBeat.Clear();
            vsmModNamesByBeat.Clear();
            vsmBeatByKey.Clear();
            vsmEndBeatByKey.Clear();
        }
    }

    private static string VsmMarkerText(VsmEffectMarker marker)
    {
        var tag = marker.HasScroll && marker.HasOther ? "SV+FX" : marker.HasScroll ? "SV" : "FX";
        if (marker.EndBeat > marker.Beat + 1e-6)
        {
            return $"{tag} {VividBeatPoint.Format(marker.Beat)}→{VividBeatPoint.Format(marker.EndBeat)}";
        }
        return marker.Count > 1 ? tag + "×" + marker.Count.ToString(CultureInfo.InvariantCulture) : tag;
    }

    private void LayoutVsmEffectMarkers(TimelineGeometry geometry, double minimumBeat, double maximumBeat)
    {
        visibleVsmEffectMarkers.Clear();
        if (session == null || !ShowVsmEffectMarkers || !session.Document.IsVivid4Ksp || vsmEffectMarkers.Count == 0)
            return;
        var pending = new List<(VsmEffectMarker Marker, string Text, double Width, double Y,
            double SpanTop, double SpanBottom, bool IsPoint)>();
        var lastPointY = double.NaN;
        var lastWasPoint = false;
        foreach (var marker in vsmEffectMarkers)
        {
            var markerEndBeat = Math.Max(marker.Beat, marker.EndBeat);
            // Keep a range marker alive while ANY part of its interval is in
            // view, even when the start beat/card has scrolled off-screen.
            if (markerEndBeat < minimumBeat - 0.5 || marker.Beat > maximumBeat + 0.5) continue;
            var startY = YAtBeat(marker.Beat, geometry);
            var endY = YAtBeat(markerEndBeat, geometry);
            var rangeTop = Math.Min(startY, endY);
            var rangeBottom = Math.Max(startY, endY);
            if (rangeBottom < -VsmMarkerHeight || rangeTop > Bounds.Height + VsmMarkerHeight) continue;
            var isPoint = marker.EndBeat <= marker.Beat + 1e-6;
            var y = Math.Clamp(startY,
                VsmMarkerHeight / 2,
                Math.Max(VsmMarkerHeight / 2, Bounds.Height - VsmMarkerHeight / 2));
            if (isPoint && lastWasPoint && double.IsFinite(lastPointY) &&
                Math.Abs(y - lastPointY) < VsmMarkerHeight + 3) continue;
            var text = GetTimingText(VsmMarkerText(marker));
            var width = Math.Ceiling(text.WidthIncludingTrailingWhitespace) + 12;
            var spanTop = isPoint ? y - VsmMarkerHeight / 2 : Math.Max(0, rangeTop);
            var spanBottom = isPoint ? y + VsmMarkerHeight / 2 : Math.Min(Bounds.Height, rangeBottom);
            if (spanBottom < spanTop)
            {
                spanTop = y - VsmMarkerHeight / 2;
                spanBottom = y + VsmMarkerHeight / 2;
            }
            pending.Add((marker, VsmMarkerText(marker), width, y, spanTop, spanBottom, isPoint));
            if (isPoint)
            {
                lastPointY = y;
                lastWasPoint = true;
            }
        }
        if (pending.Count == 0) return;
        // Horizontal columns: markers whose vertical badge/range spans overlap
        // are placed side by side instead of piling onto the same x column.
        var columnStep = Math.Ceiling(pending.Max(item => item.Width)) + 6;
        var columnSpans = new List<List<(double Top, double Bottom)>>();
        foreach (var item in pending)
        {
            var column = 0;
            while (true)
            {
                while (columnSpans.Count <= column) columnSpans.Add([]);
                var overlaps = columnSpans[column].Any(span =>
                    item.SpanTop <= span.Bottom + 3 && item.SpanBottom >= span.Top - 3);
                if (!overlaps) break;
                column++;
            }
            columnSpans[column].Add((item.SpanTop, item.SpanBottom));
            var left = Math.Max(geometry.TrackRight, EventRailRight(geometry)) + 10 + column * columnStep;
            if (left + item.Width > Bounds.Width - 2)
                left = Math.Max(2, Bounds.Width - item.Width - 2);
            visibleVsmEffectMarkers.Add((
                new Rect(left, item.Y - VsmMarkerHeight / 2, item.Width, VsmMarkerHeight),
                item.Marker, column));
        }
    }

    private void DrawVsmEffectMarkers(DrawingContext context, TimelineGeometry geometry, double minimumBeat, double maximumBeat)
    {
        LayoutVsmEffectMarkers(geometry, minimumBeat, maximumBeat);
        // Draw the selected-marker detail card behind the marker badges and
        // SV/FX range bars, so clicking a marker never covers/hides its range.
        if (vsmInfoKey is long infoKeyDraw && vsmModInfoByBeat.TryGetValue(infoKeyDraw, out var detailsDraw))
        {
            foreach (var (bounds, marker, _) in visibleVsmEffectMarkers)
            {
                if (VsmMarkerKey(marker.Beat) != infoKeyDraw) continue;
                DrawVsmInfoCard(context, bounds, infoKeyDraw, detailsDraw);
                break;
            }
        }
        foreach (var (bounds, marker, _) in visibleVsmEffectMarkers)
        {
            var accent = marker.HasScroll && marker.HasOther ? VsmMarkerBothBrush
                : marker.HasScroll ? VsmMarkerScrollBrush : VsmMarkerOtherBrush;
            // SV/velocity mods are ranges, not single points: draw the active
            // beat span as a vertical range bar beside the track, with the
            // start→end beat range also shown in the badge text.
            if (marker.EndBeat > marker.Beat + 1e-6)
            {
                var rangeStartY = YAtBeat(marker.Beat, geometry);
                var rangeEndY = YAtBeat(marker.EndBeat, geometry);
                var rangeTop = Math.Min(rangeStartY, rangeEndY);
                var rangeBottom = Math.Max(rangeStartY, rangeEndY);
                var visibleRangeTop = Math.Max(0, rangeTop);
                var visibleRangeBottom = Math.Min(Bounds.Height, rangeBottom);
                if (visibleRangeBottom - visibleRangeTop > 0.5)
                {
                    var rangeFill = marker.HasScroll && marker.HasOther
                        ? Color.FromArgb(95, 201, 168, 245)
                        : marker.HasScroll ? Color.FromArgb(95, 143, 211, 221)
                        : Color.FromArgb(95, 230, 176, 126);
                    var rangeRect = new Rect(bounds.Left - 7,
                        visibleRangeTop, 5, Math.Max(1, visibleRangeBottom - visibleRangeTop));
                    context.DrawRectangle(new SolidColorBrush(rangeFill),
                        new Pen(accent, 1), rangeRect, 2, 2);
                    context.DrawLine(new Pen(accent, 2),
                        new Point(rangeRect.Left - 2, rangeStartY), new Point(rangeRect.Right + 2, rangeStartY));
                    context.DrawLine(new Pen(accent, 2),
                        new Point(rangeRect.Left - 2, rangeEndY), new Point(rangeRect.Right + 2, rangeEndY));
                }
            }
            var selected = selectedVsmMarkerKeys.Contains(VsmMarkerKey(marker.Beat));
            context.DrawRectangle(selected ? VsmMarkerSelectedBrush : VsmMarkerBackgroundBrush,
                new Pen(selected ? VsmMarkerBothBrush : accent, selected ? 2 : 1), bounds, 3, 3);
            var text = GetTimingText(VsmMarkerText(marker));
            context.DrawText(text, new Point(
                bounds.X + (bounds.Width - text.WidthIncludingTrailingWhitespace) / 2,
                bounds.Y + (bounds.Height - text.Height) / 2));
        }
    }

    private void DrawVsmInfoCard(DrawingContext context, Rect markerBounds, long key, List<string> details)
    {
        const double lineHeight = 14.5;
        const double padding = 7;
        var beat = vsmBeatByKey.TryGetValue(key, out var value) ? value : 0;
        var header = vsmEndBeatByKey.TryGetValue(key, out var endBeat) && endBeat > beat + 1e-6
            ? $"VSM 拍 {VividBeatPoint.Format(beat)}→{VividBeatPoint.Format(endBeat)} · {details.Count.ToString(CultureInfo.InvariantCulture)} 个 mod"
            : "VSM 拍 " + beat.ToString("0.###", CultureInfo.InvariantCulture) +
              " · " + details.Count.ToString(CultureInfo.InvariantCulture) + " 个 mod";
        var shown = Math.Min(details.Count, 8);
        var lines = new List<string> { header };
        for (var i = 0; i < shown; i++) lines.Add(details[i]);
        if (details.Count > shown)
            lines.Add("… 还有 " + (details.Count - shown).ToString(CultureInfo.InvariantCulture) + " 行");
        var maxTextWidth = Math.Max(80, Math.Min(280, Bounds.Width * 0.42));
        var width = padding * 2 + maxTextWidth;
        var height = padding * 2 + lines.Count * lineHeight;
        var left = markerBounds.Left - width - 8;
        if (left < 2) left = markerBounds.Right + 8;
        left = Math.Clamp(left, 2, Math.Max(2, Bounds.Width - width - 2));
        var top = Math.Clamp(markerBounds.Top + markerBounds.Height / 2 - height / 2, 2,
            Math.Max(2, Bounds.Height - height - 2));
        var rect = new Rect(left, top, width, height);
        context.DrawRectangle(VsmMarkerBackgroundBrush, new Pen(VsmMarkerBothBrush, 1), rect, 4, 4);
        using (context.PushClip(rect.Deflate(1)))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var text = GetTimingText(lines[i]);
                context.DrawText(text, new Point(
                    rect.X + padding,
                    rect.Y + padding + i * lineHeight + (lineHeight - text.Height) / 2));
            }
        }
    }

    private bool TryHitVsmEffectMarker(Point point, TimelineGeometry geometry, out double beat)
    {
        beat = 0;
        if (session == null || !ShowVsmEffectMarkers || !session.Document.IsVivid4Ksp) return false;
        var minimumBeat = Math.Max(0, BeatAtY(Bounds.Height + noteHeight, geometry));
        var maximumBeat = Math.Max(minimumBeat, BeatAtY(-noteHeight, geometry));
        LayoutVsmEffectMarkers(geometry, minimumBeat, maximumBeat);
        for (var index = visibleVsmEffectMarkers.Count - 1; index >= 0; index--)
        {
            var (bounds, marker, _) = visibleVsmEffectMarkers[index];
            if (bounds.Contains(point))
            {
                beat = marker.Beat;
                return true;
            }
            // The vertical SV/FX range bar is part of the marker hit target;
            // clicking it must select the interval instead of falling through
            // to the timeline and scrolling the marker out of view.
            var rangeX = bounds.Left - 7;
            if (marker.EndBeat > marker.Beat + 1e-6 &&
                point.X >= rangeX - 2 && point.X <= rangeX + 7)
            {
                var y1 = YAtBeat(marker.Beat, geometry);
                var y2 = YAtBeat(marker.EndBeat, geometry);
                var top = Math.Min(y1, y2) - 3;
                var bottom = Math.Max(y1, y2) + 3;
                if (point.Y >= top && point.Y <= bottom)
                {
                    beat = marker.Beat;
                    return true;
                }
            }
        }
        return false;
    }

    private void SelectVsmEffectMarker(double beat, bool additive, bool announce = true)
    {
        var key = VsmMarkerKey(beat);
        if (additive)
        {
            if (!selectedVsmMarkerKeys.Add(key)) selectedVsmMarkerKeys.Remove(key);
        }
        else
        {
            selectedVsmMarkerKeys.Clear();
            selectedVsmMarkerKeys.Add(key);
        }
        vsmInfoKey = selectedVsmMarkerKeys.Contains(key)
            ? key
            : selectedVsmMarkerKeys.Count > 0 ? selectedVsmMarkerKeys.Max() : null;
        if (announce) AnnounceVsmMarkerSelection(key);
        InvalidateVisual();
    }

    private void AnnounceVsmMarkerSelection(long? key)
    {
        if (selectedVsmMarkerKeys.Count == 0)
        {
            StatusChanged?.Invoke(this, "VSM 标记选择已清空。");
            return;
        }
        if (key is long single && vsmModNamesByBeat.TryGetValue(single, out var names) &&
            selectedVsmMarkerKeys.Count <= 1)
        {
            var beat = vsmBeatByKey.TryGetValue(single, out var value) ? value : 0;
            StatusChanged?.Invoke(this,
                $"VSM 拍 {beat:0.###}：{string.Join("、", names)}（共 {names.Count} 个 mod）· 右键选择 / Shift+右键加选 / 框选；Ctrl+C 复制，Ctrl+V 在红线处粘贴");
            return;
        }
        var totalMods = selectedVsmMarkerKeys.Sum(k => vsmModNamesByBeat.TryGetValue(k, out var n) ? n.Count : 0);
        StatusChanged?.Invoke(this,
            $"已选中 {selectedVsmMarkerKeys.Count} 个 VSM 标记（{totalMods} 个 mod）· Ctrl+C 复制，Ctrl+V 在红线处粘贴");
    }

    /// <summary>True when at least one VSM side marker is selected.</summary>
    public bool HasSelectedVsmEffectMarkers => selectedVsmMarkerKeys.Count > 0;

    /// <summary>Number of VSM mods copied by the most recent CopySelectedVsmMods call.</summary>
    public int LastCopiedVsmModCount { get; private set; }
    /// <summary>Number of selected VSM marker beats represented in the VSM clipboard.</summary>
    public int LastCopiedVsmMarkerBeatCount { get; private set; }
    /// <summary>Number of VSM mods pasted by the most recent paste attempt.</summary>
    public int LastPastedVsmModCount { get; private set; }

    /// <summary>
    /// Copies the VSM mod rows of every selected marker beat (right-click or
    /// marquee selection) into the VSM clipboard, keeping each row's duration,
    /// easing, values, mod name, proxy, repeat fields, comment directives and
    /// the relative beat spacing between the selected beats. The VSM clipboard
    /// is replaced on every copy so a note-only copy cannot paste stale VSM
    /// mods; returns false when no marker is selected so the note/timing copy
    /// can still run in the same Ctrl+C action.
    /// </summary>
    public bool CopySelectedVsmMods()
    {
        LastCopiedVsmModCount = 0;
        LastCopiedVsmMarkerBeatCount = 0;
        if (session == null) return false;
        vsmClipboard.Clear();
        if (selectedVsmMarkerKeys.Count == 0) return false;
        var document = session.Document;
        if (!document.IsVivid4Ksp || document.Vivid == null)
        {
            StatusChanged?.Invoke(this, "当前谱面不是 4KSP，不能复制 VSM mod。");
            return true;
        }
        try
        {
            var map = new TimingMap(document.Timing);
            var chart = VsmText.Parse(document.Vivid.VsmRaw ?? "", map, "vsm");
            double BeatOf(double ms) => map.MillisecondsToBeat(ms).Value;
            var keys = new HashSet<long>(selectedVsmMarkerKeys);
            var chosen = chart.Mods
                .Where(m =>
                {
                    var beat = BeatOf(m.Time);
                    return double.IsFinite(beat) && keys.Contains(VsmMarkerKey(beat));
                })
                .OrderBy(m => m.Time)
                .ToList();
            if (chosen.Count == 0)
            {
                StatusChanged?.Invoke(this, "选中的 VSM 标记里没有可复制的 mod。");
                return true;
            }
            var anchorBeat = chosen.Min(m => BeatOf(m.Time));
            foreach (var mod in chosen)
            {
                var beat = BeatOf(mod.Time);
                var endBeat = BeatOf(mod.Time + Math.Max(0, mod.Duration));
                var stepBeat = mod.IsRepeat ? BeatOf(mod.Time + mod.Step) - beat : 0;
                vsmClipboard.Add(new VsmCopiedMod
                {
                    RelativeBeat = beat - anchorBeat,
                    DurationBeats = Math.Max(0, endBeat - beat),
                    StepBeats = Math.Max(0, stepBeat),
                    Repeat = mod.Repeat,
                    Easing = mod.Easing,
                    Value1 = mod.Value1,
                    Value2 = mod.Value2,
                    ModName = mod.ModName,
                    Proxy = mod.Proxy,
                    DirectivesBefore = [.. mod.DirectivesBefore]
                });
            }
            LastCopiedVsmModCount = chosen.Count;
            LastCopiedVsmMarkerBeatCount = selectedVsmMarkerKeys.Count;
            StatusChanged?.Invoke(this,
                $"已复制 {chosen.Count} 个 VSM mod（{selectedVsmMarkerKeys.Count} 拍，起始拍 {anchorBeat:0.###}，保留原始数据与拍间隔）");
            return true;
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, "复制 VSM mod 失败：" + exception.Message);
            return true;
        }
    }

    /// <summary>
    /// Pastes the VSM clipboard at the red line (CurrentBeat): every copied row
    /// shifts by the same beat delta, keeping relative spacing, durations,
    /// repeat intervals, values, easing, proxy and directive lines. Returns
    /// false when the VSM clipboard is empty so normal note/timing paste runs.
    /// </summary>
    public bool PasteVsmModsAtCurrentBeat()
    {
        LastPastedVsmModCount = 0;
        if (vsmClipboard.Count == 0) return false;
        if (session == null) return false;
        var document = session.Document;
        if (!document.IsVivid4Ksp || document.Vivid == null)
        {
            StatusChanged?.Invoke(this, "当前谱面不是 4KSP，不能粘贴 VSM mod。");
            return true;
        }
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            StatusChanged?.Invoke(this, "当前谱面为只读或没有编辑权限，不能粘贴 VSM mod。");
            return true;
        }
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => PasteVsmModsAtCurrentBeat());
            return true;
        }
        try
        {
            var map = new TimingMap(document.Timing);
            double MsOf(double beat) => map.BeatToMilliseconds(BeatPosition.FromDouble(Math.Max(0, beat)));
            var targetBeat = Math.Max(0, CurrentBeat);
            // Match the editor's display numbering when reusing the copied payload.
            var chart = VsmText.Parse(document.Vivid.VsmRaw ?? "", map, "vsm");
            var pastedKeys = new HashSet<long>();
            foreach (var item in vsmClipboard)
            {
                var beat = targetBeat + item.RelativeBeat;
                var time = MsOf(beat);
                var duration = Math.Max(0, MsOf(beat + item.DurationBeats) - time);
                var step = item.StepBeats > 0 && item.Repeat > 1
                    ? Math.Max(0, MsOf(beat + item.StepBeats) - time)
                    : 0;
                chart.Mods.Add(new VsmMod
                {
                    Time = time,
                    Duration = duration,
                    Step = step,
                    Repeat = item.Repeat,
                    Easing = item.Easing,
                    Value1 = item.Value1,
                    Value2 = item.Value2,
                    ModName = item.ModName,
                    Proxy = item.Proxy,
                    DirectivesBefore = [.. item.DirectivesBefore]
                });
                if (item.Proxy >= 0) chart.Proxies = Math.Max(chart.Proxies, item.Proxy + 1);
                pastedKeys.Add(VsmMarkerKey(beat));
            }
            chart.Mods = chart.Mods.OrderBy(m => m.Time).ToList();
            var text = VsmText.Serialize(chart, map);
            session.Mutate(doc =>
            {
                if (doc.Vivid == null) doc.Vivid = VividChartData.CreateDefault(doc);
                doc.Vivid.VsmRaw = text;
            });
            LastPastedVsmModCount = vsmClipboard.Count;
            selectedVsmMarkerKeys.Clear();
            selectedVsmMarkerKeys.UnionWith(pastedKeys);
            vsmInfoKey = selectedVsmMarkerKeys.Count > 0 ? selectedVsmMarkerKeys.Max() : null;
            InvalidateVisual();
            StatusChanged?.Invoke(this,
                $"已在红线拍 {targetBeat:0.###} 粘贴 {vsmClipboard.Count} 个 VSM mod（保留原始数据与间隔；Ctrl+Z 可撤销）");
            return true;
        }
        catch (Exception exception) when (IsExpectedEditException(exception))
        {
            StatusChanged?.Invoke(this, "粘贴 VSM mod 失败：" + exception.Message);
            return true;
        }
    }

    private void DrawOwnerProtectedRegions(
        DrawingContext context,
        TimelineGeometry geometry,
        double minimumBeat,
        double maximumBeat)
    {
        if (session == null || session.OwnerProtectedRegions.Count == 0) return;
        TimelineOwnerRegionLayout.BuildVisible(
            session.OwnerProtectedRegions,
            minimumBeat,
            maximumBeat,
            geometry.GridLeft,
            geometry.GridRight,
            beat => YAtBeat(beat, geometry),
            visibleOwnerRegions);
        foreach (var visual in visibleOwnerRegions)
            context.DrawRectangle(OwnerRegionFillBrush, OwnerRegionPen, visual.Bounds, 3, 3);
    }

    private void BuildTimingLabelsForRange(
        TimelineGeometry geometry,
        double minimumBeat,
        double maximumBeat)
    {
        EnsureIndex();
        _ = timingIndex.Query(minimumBeat, maximumBeat, visibleTimings);
        TimelineTimingLayout.BuildLabels(
            visibleTimings,
            geometry.TrackLeft - MeasureNumberRailWidth,
            beat => YAtBeat(beat, geometry),
            text => GetTimingText(text).WidthIncludingTrailingWhitespace,
            visibleTimingLabels);
    }

    private int CompareTimingDrawOrder(TimingEvent left, TimingEvent right)
    {
        var beatOrder = left.Beat.CompareTo(right.Beat);
        if (beatOrder != 0) return beatOrder;
        var leftOrder = timingSourceOrders.GetValueOrDefault(left.Id, int.MaxValue);
        var rightOrder = timingSourceOrders.GetValueOrDefault(right.Id, int.MaxValue);
        return leftOrder.CompareTo(rightOrder);
    }

    private TimelineTimingLabel? HitTestTimingLabel(Point point, TimelineGeometry geometry)
    {
        var padding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, EffectivePixelsPerBeat));
        var minimumBeat = BeatAtY(Bounds.Height, geometry) - padding;
        var maximumBeat = BeatAtY(0, geometry) + padding;
        BuildTimingLabelsForRange(geometry, minimumBeat, maximumBeat);
        return TimelineTimingLayout.HitTestTopmost(visibleTimingLabels, point);
    }

    private FormattedText GetTimingText(string text)
    {
        if (timingTextCache.TryGetValue(text, out var formatted)) return formatted;
        if (timingTextCache.Count >= 2048) timingTextCache.Clear();
        formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            10.5,
            TimingTextBrush);
        timingTextCache[text] = formatted;
        return formatted;
    }

    private static IBrush TimingCategoryBrush(TimelineTimingCategory category) => category switch
    {
        TimelineTimingCategory.Scroll => TimingScrollBrush,
        TimelineTimingCategory.Jump => TimingJumpBrush,
        TimelineTimingCategory.HS => TimingHsBrush,
        TimelineTimingCategory.Sign => TimingSignBrush,
        TimelineTimingCategory.Custom => TimingCustomBrush,
        _ => TimingBpmBrush
    };

    private static IPen TimingCategoryPen(TimelineTimingCategory category) => category switch
    {
        TimelineTimingCategory.Scroll => TimingScrollPen,
        TimelineTimingCategory.Jump => TimingJumpPen,
        TimelineTimingCategory.HS => TimingHsPen,
        TimelineTimingCategory.Sign => TimingSignPen,
        TimelineTimingCategory.Custom => TimingCustomPen,
        _ => TimingBpmPen
    };

    public static int GetGroupColorIndex(int group)
    {
        if (group is < 1 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(group));
        return (group - 1) % GroupBrushes.Length;
    }

    public static IBrush GetGroupBrush(int group) => GroupBrushes[GetGroupColorIndex(group)];

    private TimelineGeometry GetGeometry(int keyCount)
    {
        keyCount = Math.Clamp(keyCount, 1, 20);
        var eventTrackCount = VisibleEventTracks().Count;
        var eventRailReserve = eventTrackCount > 0 ? eventTrackCount * EventRailWidth + EventRailGap : 0;
        var available = Math.Max(120, Bounds.Width - TimingRailWidth - 28 - eventRailReserve);
        var oobLeft = 0;
        var oobRight = 0;
        var viewDistancePercent = 0;
        var viewDistanceMode = VividViewDistanceMode.Perspective;
        if (session?.Document.Vivid is { OutOfBoundsPlacementEnabled: true } oobSettings)
        {
            var oobTracks = oobSettings.EffectiveOobTracks();
            oobLeft = oobTracks.Where(t => t.Side < 0).Select(t => Math.Clamp(t.Position, 1, VividChartData.MaxOverflowColumnsPerSide)).DefaultIfEmpty(0).Max();
            oobRight = oobTracks.Where(t => t.Side > 0).Select(t => Math.Clamp(t.Position, 1, VividChartData.MaxOverflowColumnsPerSide)).DefaultIfEmpty(0).Max();
        }
        if (session?.Document.Vivid is { } viewSettings)
        {
            viewDistancePercent = Math.Clamp(viewSettings.ViewDistancePercent, -200, 200);
            viewDistanceMode = viewSettings.ViewDistanceMode;
        }
        var totalColumns = Math.Max(1, keyCount + oobLeft + oobRight);
        // Perspective (default) changes vertical beat spacing/note height only;
        // the track keeps its width. Legacy Scale mode remains an explicit option.
        var distanceScale = viewDistanceMode == VividViewDistanceMode.Scale
            ? VividChartData.ViewDistanceLegacyTrackScale(viewDistancePercent)
            : 1.0;
        var laneWidth = Math.Min(gridLaneWidth * distanceScale, available / totalColumns);
        var trackWidth = laneWidth * keyCount;
        var totalWidth = laneWidth * totalColumns;
        var centeredTrackLeft = Math.Max(TimingRailWidth, (Bounds.Width - totalWidth - eventRailReserve) / 2 + oobLeft * laneWidth);
        if (centeredTrackLeft + trackWidth + oobRight * laneWidth + eventRailReserve > Bounds.Width)
            centeredTrackLeft = Math.Max(TimingRailWidth, Math.Max(0, Bounds.Width - (keyCount + oobRight) * laneWidth - eventRailReserve));
        if (centeredTrackLeft + trackWidth > Bounds.Width)
            centeredTrackLeft = Math.Max(TimingRailWidth, Bounds.Width - trackWidth);
        var minimumMainOffset = TimingRailWidth - trackWidth + laneWidth - centeredTrackLeft;
        var maximumMainOffset = Bounds.Width - laneWidth - centeredTrackLeft;
        var baseTrackLeft = centeredTrackLeft + Math.Clamp(
            mainTrackOffset,
            minimumMainOffset,
            maximumMainOffset);
        var pan = ProEditorWorkspaceGeometry.ResolveTrackPan(
            Bounds.Width,
            baseTrackLeft,
            trackWidth,
            laneWidth,
            proTrackOffset,
            proEditorEnabled);
        var effectiveTrackOffset = proEditorEnabled ? pan.Value : 0;
        if (proEditorEnabled) proTrackOffset = effectiveTrackOffset;
        var trackLeft = baseTrackLeft + effectiveTrackOffset;
        var range = GetWorkspaceColumnRange();
        return new TimelineGeometry(
            keyCount,
            laneWidth,
            baseTrackLeft,
            trackLeft,
            trackLeft + trackWidth,
            trackLeft + range.Minimum * laneWidth,
            trackLeft + (range.Maximum + 1) * laneWidth,
            range.Minimum,
            range.Maximum,
            Bounds.Height * judgementLinePosition);
    }

    private double YAtBeat(double beat, TimelineGeometry geometry)
    {
        var linear = (ScrollPositionAtBeat(beat) - ScrollPositionAtBeat(CurrentBeat)) * EffectivePixelsPerBeat;
        return geometry.JudgementY - ProjectVerticalLinearToMapped(linear, geometry);
    }

    private double BeatAtY(double y, TimelineGeometry geometry)
    {
        var mapped = geometry.JudgementY - y;
        var linear = UnprojectVerticalMappedToLinear(mapped, geometry);
        var delta = linear / EffectivePixelsPerBeat;
        var linearGuess = Math.Max(0, CurrentBeat + delta);
        var preview = EditorPreviewOrNull();
        if (preview == null) return linearGuess;
        var targetScroll = ScrollPositionAtBeat(CurrentBeat) + delta;
        return preview.Invert(targetScroll, linearGuess);
    }

    private double GetNoteAnchorBeatOffset(double pixelsPerBeat) =>
        TimelinePlacementGeometry.NoteAnchorBeatOffset(
            noteAnchor,
            session?.SnapDivision ?? WindowsEditorViewSettings.DefaultSnapDivision,
            noteHeight,
            pixelsPerBeat);

    private double GetMaximumStoredRenderBeatAdjustment() =>
        TimelinePlacementGeometry.MaximumStoredRenderBeatAdjustment(
            noteAnchor,
            session?.SnapDivision ?? WindowsEditorViewSettings.DefaultSnapDivision);

    private (double Left, double Right) VividNoteHorizontalBounds(
        ChartNote note,
        TimelineGeometry geometry,
        int? previewLane = null)
    {
        if (note.VividType is 30 or 31 or 40)
            return VividDecalHorizontalBounds(note, geometry, previewLane);
        var style = VividNoteStyle.FromNote(note);
        var span = Math.Clamp(style.Width, 1, 4);
        var keyCount = Math.Max(1, geometry.KeyCount);
        var isOverflow = note.OverflowColumn != 0;
        var lane = previewLane ?? (isOverflow ? note.OverflowColumn : note.Lane);
        if (!isOverflow) lane = Math.Clamp(lane, 0, Math.Max(0, keyCount - span));
        var left = geometry.TrackLeft + lane * geometry.LaneWidth;
        var right = left + geometry.LaneWidth * span;
        if (isOverflow)
        {
            if (note.VividSubWidth > 0 && note.VividSubColumn is >= 0 and <= 3)
            {
                var oobSlot = geometry.LaneWidth / 4.0;
                var oobLeft = left + note.VividSubColumn * oobSlot;
                return (oobLeft, oobLeft + Math.Clamp(note.VividSubWidth, 1, 4) * oobSlot);
            }
            return (left, right);
        }
        // Per-note 16-track placement is persisted on the Note itself. It must
        // keep rendering and hit-testing after the global 16-track placement
        // switch is turned off (the switch only controls future placements).
        if (span == 1 && note.VividSubColumn is >= 0 and <= 3)
        {
            var slot = geometry.LaneWidth / 4.0;
            left = geometry.TrackLeft + (lane * 4 + note.VividSubColumn) * slot;
            right = left + slot;
        }
        if (note.VividSubWidth > 0)
        {
            var slot = geometry.LaneWidth / 4.0;
            var start = Math.Clamp(lane * 4 + (note.VividSubColumn >= 0 ? note.VividSubColumn : 1),
                0, Math.Max(0, keyCount * 4 - 1));
            var slots = Math.Clamp(note.VividSubWidth, 1, Math.Max(1, keyCount * 4 - start));
            left = geometry.TrackLeft + start * slot;
            right = left + slots * slot;
        }
        return (left, right);
    }

    private ChartNote? HitTestDisplayedNote(
        int lane,
        double pointerY,
        TimelineGeometry geometry,
        IReadOnlySet<Guid>? excludedIds = null,
        IReadOnlySet<int>? excludedGroups = null,
        bool includeDrafts = false,
        double pointerX = double.NaN)
    {
        var vividDoc = session?.Document;
        var effectivePointerX = double.IsFinite(pointerX)
            ? PerspectiveUnscaleX(pointerX, pointerY, geometry)
            : pointerX;
        if (vividDoc?.IsVivid4Ksp == true && double.IsFinite(effectivePointerX))
        {
            // 取消定轨 Notes: hit by their free centre X instead of the lane column.
            var freeTrackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            ChartNote? freeBest = null;
            var freeBestDistance = double.MaxValue;
            foreach (var freeNote in vividDoc.Notes)
            {
                if (freeNote.IsDraft || !double.IsFinite(freeNote.FreeX)) continue;
                if (excludedIds?.Contains(freeNote.Id) == true || excludedGroups?.Contains(freeNote.Group) == true) continue;
                var span = Math.Clamp(freeNote.VividWidth <= 0 ? 1 : freeNote.VividWidth, 1, 4);
                var cx = geometry.TrackLeft + freeNote.FreeX * freeTrackWidth;
                var halfWidth = span * geometry.LaneWidth / 2.0;
                if (effectivePointerX < cx - halfWidth - 4 || effectivePointerX > cx + halfWidth + 4) continue;
                var yHead = YAtBeat(freeNote.Beat.Value, geometry);
                var yTail = freeNote.EndBeat.HasValue ? YAtBeat(freeNote.EndBeat.Value.Value, geometry) : yHead;
                var top = Math.Min(yHead, yTail) - Math.Max(10, geometry.LaneWidth * 0.22);
                var bottom = Math.Max(yHead, yTail) + Math.Max(10, geometry.LaneWidth * 0.22);
                if (pointerY < top || pointerY > bottom) continue;
                var distance = Math.Min(Math.Abs(pointerY - yHead), Math.Abs(pointerY - yTail));
                if (distance < freeBestDistance)
                {
                    freeBestDistance = distance;
                    freeBest = freeNote;
                }
            }
            if (freeBest != null) return freeBest;
        }
        if (vividDoc?.IsVivid4Ksp == true && ShowSdvxNotes)
        {
            // SDVX arcs are free-position beams: hit by distance to the segment
            // rather than by the lane column used for ordinary notes.
            var hitX = double.IsFinite(pointerX) ? effectivePointerX : geometry.TrackLeft + (lane + 0.5) * geometry.LaneWidth;
            var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            foreach (var arc in vividDoc.Notes)
            {
                if (arc.IsDraft || arc.VividType is not (20 or 22)) continue;
                if (excludedIds?.Contains(arc.Id) == true || excludedGroups?.Contains(arc.Group) == true) continue;
                var arcStyle = VividNoteStyle.FromNote(arc);
                var sx = double.IsFinite(arc.BgStartX) ? arc.BgStartX : 0.5;
                var ex = double.IsFinite(arc.BgEndX) ? arc.BgEndX : sx;
                var x1 = geometry.TrackLeft + sx * trackWidth;
                var x2 = geometry.TrackLeft + ex * trackWidth;
                var y1 = YAtBeat(arc.Beat.Value, geometry);
                var y2 = YAtBeat((arc.EndBeat ?? arc.Beat).Value, geometry);
                var halfWidth = Math.Max(5, arcStyle.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth * 0.5);
                double arcDistance;
                if (arc.VividType == 22 || (arc.VividType == 20 && arcStyle.SdvxCurveType != "B"))
                {
                    var curve = new List<Point> { new(x1, y1) };
                    AppendArciveCurvePoints(curve, new Point(x1, y1), new Point(x2, y2), arcStyle.SdvxCurveType);
                    arcDistance = double.PositiveInfinity;
                    for (var ci = 1; ci < curve.Count; ci++)
                        arcDistance = Math.Min(arcDistance, DistancePointToSegment(hitX, pointerY,
                            curve[ci - 1].X, curve[ci - 1].Y, curve[ci].X, curve[ci].Y));
                }
                else arcDistance = DistancePointToSegment(hitX, pointerY, x1, y1, x2, y2);
                if (arcDistance <= halfWidth + 8)
                    return arc;
            }
            foreach (var sky in vividDoc.Notes)
            {
                if (sky.IsDraft || sky.VividType != 23) continue;
                if (excludedIds?.Contains(sky.Id) == true || excludedGroups?.Contains(sky.Group) == true) continue;
                var skyStyle = VividNoteStyle.FromNote(sky);
                var cx = geometry.TrackLeft + (double.IsFinite(sky.BgStartX) ? sky.BgStartX : (sky.Lane + 0.5) / 4.0) * trackWidth;
                var halfWidth = Math.Max(6, skyStyle.SdvxWidthLanes / Math.Max(1, geometry.KeyCount) * trackWidth * 0.5) + 6;
                var yHead = YAtBeat(sky.Beat.Value, geometry);
                if (hitX >= cx - halfWidth && hitX <= cx + halfWidth &&
                    pointerY >= yHead - Math.Max(12, noteHeight * 0.9) && pointerY <= yHead + 8)
                    return sky;
            }
        }
        var rawStoredBeat = PointerToRawNoteBeat(pointerY, geometry);
        // Selection hit band follows the visible note plate: half its height plus
        // a small 1px edge, instead of a full noteHeight on both sides. The old
        // wide band stole clicks meant for placing a new note near an existing one.
        var tolerancePixels = Math.Max(2.5, noteHeight * 0.5 + 1.0);
        var toleranceBeats = tolerancePixels / Math.Max(1, EffectivePixelsPerBeat);
        var hsWindowScale = EditorPreviewOrNull()?.NoteSearchWindowScale ?? 1.0;
        var queryLow = (rawStoredBeat > 0 ? rawStoredBeat / hsWindowScale : 0) -
                       GetMaximumStoredRenderBeatAdjustment() - toleranceBeats;
        var queryHigh = rawStoredBeat * hsWindowScale + toleranceBeats;
        noteIndex.Query(
            queryLow,
            queryHigh,
            hitScratch,
            includeDrafts);
        ChartNote? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in hitScratch)
        {
            if (session?.Document.IsVivid4Ksp == true && !ShowSdvxNotes && note.VividType is 20 or 21 or 22 or 23) continue;
            var noteColumn = ProEditorWorkspaceGeometry.GetColumn(note);
            var matchesLane = noteColumn == lane;
            if (!matchesLane && session?.Document.IsVivid4Ksp == true && !note.IsDraft && note.VividBackground &&
                double.IsFinite(effectivePointerX))
            {
                // Background shapes can be moved by their center/width controls
                // after being placed on an OOB column; hit-test their actual
                // rendered horizontal bounds rather than only the OOB column ID.
                var keyCount = Math.Max(1, geometry.KeyCount);
                var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
                var pointerUnitX = (effectivePointerX - geometry.TrackLeft) / trackWidth;
                var nodes = note.BgNodes is { Count: >= 2 }
                    ? note.BgNodes.OrderBy(n => n.Beat).ToList()
                    : null;
                double leftUnit, rightUnit;
                if (nodes != null)
                {
                    leftUnit = nodes.Min(n => n.X - n.Width / 2.0);
                    rightUnit = nodes.Max(n => n.X + n.Width / 2.0);
                }
                else
                {
                    var fallback = note.OverflowColumn != 0
                        ? (note.OverflowColumn + 0.5) / keyCount
                        : (note.Lane + Math.Clamp(VividNoteStyle.FromNote(note).Width, 1, 4) / 2.0) / keyCount;
                    var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : fallback;
                    var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
                    var sw = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : 1.0 / keyCount;
                    var ew = double.IsFinite(note.BgEndWidth) ? note.BgEndWidth : sw;
                    leftUnit = Math.Min(sx - sw / 2.0, ex - ew / 2.0);
                    rightUnit = Math.Max(sx + sw / 2.0, ex + ew / 2.0);
                }
                matchesLane = pointerUnitX >= leftUnit - 0.01 && pointerUnitX <= rightUnit + 0.01;
            }
            if (!matchesLane && session?.Document.IsVivid4Ksp == true && !note.IsDraft && !note.VividBackground && noteColumn >= 0)
            {
                // A 4KSP bumper can be selected by clicking any lane it spans.
                var span = Math.Clamp(VividNoteStyle.FromNote(note).Width, 1, 4);
                matchesLane = lane >= noteColumn && lane < noteColumn + span;
            }
            if (!matchesLane && session?.Document.IsVivid4Ksp == true && !note.IsDraft &&
                !note.VividBackground && double.IsFinite(effectivePointerX))
            {
                // The rendered horizontal bounds are authoritative for every
                // 4KSP note (bumpers, long bumpers, sub-column stretches and
                // OOB lanes alike). Clicking any visible part must select it.
                var (hitLeft, hitRight) = VividNoteHorizontalBounds(note, geometry);
                matchesLane = effectivePointerX >= hitLeft - 2 && effectivePointerX <= hitRight + 2;
            }
            if (!matchesLane ||
                excludedIds?.Contains(note.Id) == true ||
                excludedGroups?.Contains(note.Group) == true)
                continue;
            var startY = NoteYAtBeat(note.Beat, geometry);
            var endY = note.EndBeat.HasValue
                ? NoteYAtBeat(note.EndBeat.Value, geometry)
                : startY;
            var distance = hideLongNoteBodies && note.EndBeat.HasValue
                ? Math.Abs(pointerY - startY)
                : DistanceToVerticalRange(pointerY, startY, endY);
            if (distance > tolerancePixels) continue;
            var vivid4 = session?.Document.IsVivid4Ksp == true;
            var noteIsBackground = vivid4 && note.VividBackground;
            var bestIsBackground = best != null && vivid4 && best.VividBackground;
            if (best != null)
            {
                if (vivid4)
                {
                    // Priority for overlapping 4KSP notes: playable short notes
                    // (bumper / single / flick / EX) > long notes (hold / long
                    // bumper) > background decorations. A hold head/tail or body
                    // sitting under a bumper must not steal the click.
                    var rank = noteIsBackground ? 0 : note.EndBeat.HasValue ? 1 : 2;
                    var bestRank = bestIsBackground ? 0 : best.EndBeat.HasValue ? 1 : 2;
                    if (rank < bestRank) continue;
                    if (rank > bestRank)
                    {
                        best = note;
                        bestDistance = distance;
                        continue;
                    }
                }
                if (distance >= bestDistance) continue;
            }
            best = note;
            bestDistance = distance;
        }
        return best;
    }

    private static double DistanceToVerticalRange(
        double pointerY,
        double startY,
        double endY)
    {
        var top = Math.Min(startY, endY);
        var bottom = Math.Max(startY, endY);
        return pointerY < top
            ? top - pointerY
            : pointerY > bottom
                ? pointerY - bottom
                : 0;
    }

    private double PointerToRawNoteBeat(double y, TimelineGeometry geometry) =>
        TimelinePlacementGeometry.PointerToRawStoredBeat(
            BeatAtY(y, geometry),
            noteAnchor,
            session?.SnapDivision ?? WindowsEditorViewSettings.DefaultSnapDivision,
            noteHeight,
            EffectivePixelsPerBeat);

    private BeatPosition PointerToNoteBeat(double y)
    {
        if (session == null) return BeatPosition.Zero;
        var geometry = GetGeometry(session.Document.KeyCount);
        return TimelinePlacementGeometry.PointerToStoredBeat(
            BeatAtY(y, geometry),
            noteAnchor,
            session.SnapDivision,
            noteHeight,
            EffectivePixelsPerBeat);
    }

    /// <summary>
    /// 0.2.8: Y position used to draw / hit-test a RM polyline.
    /// In 细线外观 the polyline is painted directly on the beat line: the note
    /// anchor offset (贴在线上 / 格内靠下 shift notes upward so they leave a
    /// small daylight gap above the line) is subtracted, so thin lines meet the
    /// beat lines without any seam. The default green look keeps the existing
    /// anchored position untouched.
    /// </summary>
    private double RmSlideYAtBeat(BeatPosition beat, TimelineGeometry geometry)
    {
        if (!rmSlideThinStyle || session == null) return NoteYAtBeat(beat, geometry);
        var offset = TimelinePlacementGeometry.NoteAnchorBeatOffset(
            noteAnchor, session.SnapDivision, noteHeight, EffectivePixelsPerBeat);
        if (Math.Abs(offset) < 1e-9) return NoteYAtBeat(beat, geometry);
        return NoteYAtBeat(BeatPosition.FromDouble(Math.Max(0, beat.Value - offset)), geometry);
    }

    private double NoteYAtBeat(
        BeatPosition beat,
        TimelineGeometry geometry,
        double pixelsPerBeat,
        double currentBeat)
    {
        var renderBeat = TimelinePlacementGeometry.StoredToRenderBeat(
            beat,
            noteAnchor,
            session?.SnapDivision ?? WindowsEditorViewSettings.DefaultSnapDivision,
            noteHeight,
            pixelsPerBeat);
        var preview = EditorPreviewOrNull();
        var deltaScroll = preview != null
            ? preview.NotePositionAtBeat(renderBeat) - ScrollPositionAtBeat(currentBeat)
            : renderBeat - currentBeat;
        var linear = deltaScroll * pixelsPerBeat;
        return geometry.JudgementY - ProjectVerticalLinearToMapped(linear, geometry);
    }

    private double NoteYAtBeat(BeatPosition beat, TimelineGeometry geometry) =>
        NoteYAtBeat(beat, geometry, EffectivePixelsPerBeat, CurrentBeat);

    private int WorkspaceColumnAtX(double x, TimelineGeometry geometry, double? pointerY = null)
    {
        if (pointerY is { } y) x = PerspectiveUnscaleX(x, y, geometry);
        if (x < geometry.GridLeft || x >= geometry.GridRight) return NoWorkspaceColumn;
        var column = (int)Math.Floor((x - geometry.TrackLeft) / geometry.LaneWidth);
        return column < geometry.MinimumColumn || column > geometry.MaximumColumn
            ? NoWorkspaceColumn
            : column;
    }

    private readonly record struct TimelineGeometry(
        int KeyCount,
        double LaneWidth,
        double BaseTrackLeft,
        double TrackLeft,
        double TrackRight,
        double GridLeft,
        double GridRight,
        int MinimumColumn,
        int MaximumColumn,
        double JudgementY)
    {
        public double OfficialTrackWidth => TrackRight - TrackLeft;
    }
}
