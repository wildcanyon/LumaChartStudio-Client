using System.Globalization;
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
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Editing;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Validation;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;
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
    VividBackgroundNodeCreate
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
    private BeatPosition vividBgEndCurrentBeat;
    private int placementLane = NoWorkspaceColumn;
    private BeatPosition placementStartBeat;
    private BeatPosition placementCurrentBeat;
    private TimelineTool placementGestureTool;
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
    // Non-null while the polyline tool is extending an already placed slide.
    private Guid? rmSlideDraftEditingId;
    private int rmSlideDraftOriginalPointCount;
    private Point rmSlideHoverPoint;
    private bool rmSlideHoverValid;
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
    private double noteHeight = WindowsEditorViewSettings.DefaultNoteHeight;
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

    public TimelineTool Tool
    {
        get => tool;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (tool == value) return;
            if (resizingHoldTail) FinishHoldTailResize(releaseCapture: false);
            if (erasingStroke) FinishEraseStroke();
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
        var backgroundState = chartBackgroundImage == null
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
            checked((long)Math.Ceiling((noteHeight + 8) * division / Math.Max(1, PixelsPerBeat))));
        var holdCellSpan = Math.Max(
            1L,
            checked((long)Math.Ceiling((noteHeight * 2) * division / Math.Max(1, PixelsPerBeat))));
        var hitTolerance = noteHeight / Math.Max(1, PixelsPerBeat);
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
        noteHeight = Math.Clamp(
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
        return proEditorEnabled
            ? GetProEditorColumnRange()
            : new ProEditorColumnRange(0, session.Document.KeyCount - 1);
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
            DrawHoldTailResizePreview(context, geometry);
            DrawVividBackgroundHandles(context, geometry);
            DrawVividBackgroundDragPreview(context, geometry);
            DrawPlacementPreview(context, geometry);
            DrawRmSlideDraft(context, geometry);
            DrawRmFlickPending(context, geometry);
            DrawAnnotationCards(context, geometry);
            DrawTiming(context, geometry, minimumBeat, maximumBeat);
        using (context.PushOpacity(judgementLineOpacity))
        {
            context.DrawLine(
                judgementPen,
                new Point(geometry.GridLeft, geometry.JudgementY),
                new Point(geometry.GridRight, geometry.JudgementY));
        }
            if (marqueeSelecting)
                context.DrawRectangle(MarqueeFillBrush, MarqueePen, marqueeRect);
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
        var middlePressed = pointerPoint.Properties.IsMiddleButtonPressed;
        if (!leftPressed && !rightPressed && !middlePressed) return;
        Focus();
        Performance.MarkInput();
        EnsureIndex();
        var point = eventArgs.GetPosition(this);
        var geometry = GetGeometry(session.Document.KeyCount);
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

        var lane = WorkspaceColumnAtX(point.X, geometry);
        var timingHit = HitTestTimingLabel(point, geometry);
        var tailHit = timingHit.HasValue || Tool == TimelineTool.Erase || session.Document.IsRmFree
            ? null
            : HitTestHoldTail(point, geometry);
        var bodyHit = session.Document.IsRmFree
            ? HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups)
            : lane == NoWorkspaceColumn
                ? null
                : HitTestDisplayedNote(
                    lane,
                    point.Y,
                    geometry,
                    excludedGroups: hiddenGroups,
                    includeDrafts: proEditorEnabled);
        var hit = tailHit ?? bodyHit;
        if (session.Document.IsVivid4Ksp && leftPressed && Tool == TimelineTool.Select &&
            TryHitVividBackgroundHandle(point, geometry, out var bgHandleNote, out var bgHandleKind))
        {
            vividBackgroundFocusId = bgHandleNote.Id;
            if (bgHandleKind == 0)
            {
                TimelineDirectObjectSelection.SelectNote(session.Selection, selectedTimingIds, bgHandleNote.Id);
                PrimarySelectedTimingId = null;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this, "已选中背景装饰 Note：拖动可移动，拖动结尾标识可拉长/缩短");
                InvalidateVisual();
            }
            else
            {
                if (session.IsReadOnly || !session.CanEditNotes)
                {
                    StatusChanged?.Invoke(this, "当前谱面或权限不允许调整背景装饰长度。");
                    InvalidateVisual();
                }
                else
                {
                    BeginVividBackgroundEndDrag(bgHandleNote);
                    CaptureInteraction(eventArgs.Pointer, MouseButton.Left, point);
                }
            }
            eventArgs.Handled = true;
            return;
        }
        if (session.Document.IsVivid4Ksp && leftPressed && Tool == TimelineTool.Select &&
            hit is { VividBackground: true } && !session.Selection.Contains(hit.Id))
        {
            // Background decorations are at the bottom; a body click only
            // reveals their start/end handles first (start selects, end resizes).
            vividBackgroundFocusId = hit.Id;
            StatusChanged?.Invoke(this, "已显示背景装饰控制点：点击开头圆点选中并拖动，拖动结尾圆点拉长/缩短");
            InvalidateVisual();
            eventArgs.Handled = true;
            return;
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
        if (vividBgEndDragging)
        {
            Performance.MarkInput();
            vividBgEndCurrentBeat = PointerToNoteBeat(eventArgs.GetPosition(this).Y);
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
                (AverageTouchContactY() - touchScrollStartY) / PixelsPerBeat);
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
                    panStartBeat + deltaY / PixelsPerBeat);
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
                    panStartBeat + (panPoint.Y - panStartPoint.Y) / PixelsPerBeat);
            if (proEditorEnabled && !verticalPanOnly)
                SetTrackPanOffset(panStartTrackOffset + deltaX);
            if (horizontalPanOnly && Math.Abs(deltaX) > 2) spacePanUsed = true;
            eventArgs.Handled = true;
            return;
        }
        if (rmSlideDrafting)
        {
            rmSlideHoverPoint = eventArgs.GetPosition(this);
            rmSlideHoverValid = WorkspaceColumnAtX(rmSlideHoverPoint.X, GetGeometry(session.Document.KeyCount))
                is var hoverLane && hoverLane >= 0 && hoverLane < session.Document.KeyCount;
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
            if (now - lastTailHoverHitTestTick < 32) return;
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

    protected override void OnPointerExited(PointerEventArgs eventArgs)
    {
        base.OnPointerExited(eventArgs);
        if (lastTooltipCreatorId != 0)
        {
            lastTooltipCreatorId = 0;
        }
        if (creatorHoverToolTip != null)
        {
            creatorHoverToolTip = null;
            creatorHoverFormattedText = null;
            InvalidateVisual();
        }
        lastHoverText = null;
    }

    private void UpdateHoverPresentation(
        Point point,
        TimelineGeometry geometry,
        TimelineTimingLabel? timingHit)
    {
        if (session == null) return;
        var lane = WorkspaceColumnAtX(point.X, geometry);
        var noteHit = session.Document.IsRmFree
            ? HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups)
            : lane == NoWorkspaceColumn
                ? null
                : HitTestDisplayedNote(
                    lane,
                    point.Y,
                    geometry,
                    excludedGroups: hiddenGroups,
                    includeDrafts: proEditorEnabled);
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
        if (eventArgs.Pointer.Type == PointerType.Touch)
        {
            touchContacts.Remove(eventArgs.Pointer.Id);
            if (EndTouchScrollIfLifted())
            {
                eventArgs.Handled = true;
                return;
            }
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

        // An external/remote document change invalidates an uncommitted RM
        // polyline draft just like other live previews. A local commit clears
        // the draft before raising its own session mutation.
        if (rmSlideDrafting) CancelRmSlideDraft(announce: false);
        if (rmFlickPending) CancelRmFlickPending(announce: false);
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
            var lane = WorkspaceColumnAtX(point.X, geometry);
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
        var lane = WorkspaceColumnAtX(point.X, geometry);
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
            var y = NoteYAtBeat(RmBeatBridge.ToBeatPosition(points[index].Beat), geometry);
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
                rmSlideDraftOriginalPointCount = originalPointCount;
                rmSlideDraftHeadLane = Math.Clamp(RmFreeRules.NearestLane(keyCount, headX), 0, keyCount - 1);
                rmSlideDraftHeadBeat = slide.Beat;
                rmSlideDraftHeadX = headX;
                rmSlideDraftPoints.Clear();
                rmSlideDraftPoints.AddRange(existingPoints);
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
            var headLane = WorkspaceColumnAtX(point.X, geometry);
            if (!ProEditorWorkspaceGeometry.IsOfficialColumn(headLane, keyCount)) return;
            var headBeat = PointerToNoteBeat(point.Y);
            rmSlideDrafting = true;
            rmSlideDraftEditingId = null;
            rmSlideDraftOriginalPointCount = 0;
            rmSlideDraftHeadLane = headLane;
            rmSlideDraftHeadBeat = headBeat;
            rmSlideDraftHeadX = RmFreeRules.XForLane(keyCount, headLane);
            rmSlideDraftLastBeat = headBeat;
            rmSlideDraftLastX = rmSlideDraftHeadX;
            rmSlideDraftPoints.Clear();
            rmSlideHoverPoint = point;
            rmSlideHoverValid = true;
            StatusChanged?.Invoke(this,
                "RM 折线：已放置绿色滑条头。继续点击折点——同拍换轨=横向方向步，更晚的拍=纵向长条；Enter / 双击完成，右键依次撤回上一折点，Esc 取消。");
            InvalidateVisual();
            return;
        }

        if (eventArgs.ClickCount >= 2)
        {
            FinishRmSlideDraft();
            return;
        }
        var lane = WorkspaceColumnAtX(point.X, geometry);
        if (!ProEditorWorkspaceGeometry.IsOfficialColumn(lane, session.Document.KeyCount))
        {
            StatusChanged?.Invoke(this, "请在 RM 谱面的轨道范围内点击折点。");
            return;
        }
        var beat = PointerToNoteBeat(point.Y);
        var x = RmFreeRules.XForLane(session.Document.KeyCount, lane);
        if (beat == rmSlideDraftLastBeat && x == rmSlideDraftLastX)
        {
            // Same cell again: finish, matching "click the last point" in a
            // native polyline gesture.
            FinishRmSlideDraft();
            return;
        }

        var before = rmSlideDraftPoints.Count;
        if (!RmFreeEditingService.TryAppendOrthogonalStep(
                rmSlideDraftPoints,
                rmSlideDraftLastBeat,
                rmSlideDraftLastX,
                beat,
                x,
                out var message,
                rmSlideDraftHeadX))
        {
            if (!string.IsNullOrWhiteSpace(message)) StatusChanged?.Invoke(this, message);
            else FinishRmSlideDraft();
            return;
        }
        rmSlideDraftLastBeat = rmSlideDraftPoints[^1].Beat;
        rmSlideDraftLastX = rmSlideDraftPoints[^1].X;
        var added = rmSlideDraftPoints.Count - before;
        StatusChanged?.Invoke(this,
            AvaloniaLocalizationCatalog.Format("RM 折线：{0} 个折点（本次 +{1}），当前 X={2} · {3}；Enter / 双击完成，右键撤回上一折点，Esc 取消。",
                rmSlideDraftPoints.Count,
                added,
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
        if (editingId.HasValue && rmSlideDraftPoints.Count == rmSlideDraftOriginalPointCount)
        {
            CancelRmSlideDraft(announce: false);
            StatusChanged?.Invoke(this, "原折线没有新增折点，保持原样");
            return;
        }
        var headLane = rmSlideDraftHeadLane;
        var headBeat = rmSlideDraftHeadBeat;
        var headX = rmSlideDraftHeadX;
        // Only real corners and the tail survive: collinear / same-beat draft
        // clicks are merged before the note is stored or replaced.
        var simplifiedPoints = rmSlideDraftPoints
            .Select(point => new RmSlidePoint
            {
                Beat = RmBeatBridge.ToRmBeat(point.Beat),
                X = Math.Clamp(point.X, RmFreeRules.MinX, RmFreeRules.MaxX)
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
                            X = Math.Clamp(point.X, RmFreeRules.MinX, RmFreeRules.MaxX)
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
            var placedId = RmFreeEditingService.PlaceRmSlide(session, headLane, headBeat, waypoints, PlacementGroup);
            if (placedId.HasValue)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                StatusChanged?.Invoke(this,
                    AvaloniaLocalizationCatalog.Format("已创建绿色 RM 折线滑条 · {0} 个折点；水平段自动生成头/尾方向箭头", waypoints.Length));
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

    private void CancelRmSlideDraft(bool announce)
    {
        if (!rmSlideDrafting) return;
        rmSlideDrafting = false;
        rmSlideDraftEditingId = null;
        rmSlideDraftOriginalPointCount = 0;
        rmSlideDraftPoints.Clear();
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
        ChartNote? note = null;
        if (session.Selection.Count == 1)
        {
            var selectedId = session.Selection.First();
            note = session.Document.Notes.FirstOrDefault(candidate => candidate.Id == selectedId);
        }
        if (note?.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 })
            note = HitTestRmDisplayedNote(point, geometry, excludedGroups: hiddenGroups);
        if (note?.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 } points)
            return false;
        if (!session.Selection.Contains(note.Id) || session.Selection.Count != 1)
        {
            session.Selection.Clear();
            session.Selection.Add(note.Id);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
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
        var toleranceBeats = Math.Max(.04, noteHeight / Math.Max(1, PixelsPerBeat));
        noteIndex.Query(
            rawBeat - GetMaximumStoredRenderBeatAdjustment() - toleranceBeats - 2,
            rawBeat + toleranceBeats + 2,
            hitScratch,
            includeDrafts: false);
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var bodyWidth = Math.Max(10, width * 0.58) + 8;
        var bandThickness = Math.Max(10, noteHeight * 0.9) + 8;
        ChartNote? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var note in hitScratch)
        {
            if (!note.RmKind.HasValue || note.IsDraft ||
                excludedIds?.Contains(note.Id) == true ||
                excludedGroups?.Contains(note.Group) == true)
                continue;
            var headX = note.EffectiveRmX(keyCount);
            var headPoint = new Point(RmXToPixel(headX, geometry), NoteYAtBeat(note.Beat, geometry));
            var headRect = new Rect(headPoint.X - width / 2 - 5, headPoint.Y - noteHeight / 2 - 5, width + 10, noteHeight + 10);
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
                        var y1 = NoteYAtBeat(prevBeat, geometry);
                        var y2 = NoteYAtBeat(currentBeat, geometry);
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
                        var y = NoteYAtBeat(currentBeat, geometry);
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
            var placedId = placement.Kind == TimelinePlacementKind.Hold
                ? WindowsProEditorCommand.PlaceHold(
                    session,
                    lane,
                    placement.StartBeat,
                    placement.EndBeat!.Value,
                    GetWorkspaceColumnRange(),
                    BasicBeatPlacementPolicy.PreserveAuthoredBeat,
                    PlacementGroup,
                    holdStyle)
                : WindowsProEditorCommand.PlaceTap(
                    session,
                    lane,
                    placement.StartBeat,
                    GetWorkspaceColumnRange(),
                    BasicBeatPlacementPolicy.PreserveAuthoredBeat,
                    PlacementGroup,
                    VividPlacementStyle);
            if (placedId.HasValue)
            {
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
    private TimelineTool ResolveEffectivePlacementGesture(BeatPosition start, BeatPosition current)
    {
        if (session?.Document.IsVivid4Ksp != true) return placementGestureTool;
        var style = VividPlacementStyle.Normalized();
        var draggingUp = current.CompareTo(start) > 0;
        if (placementGestureTool == TimelineTool.Tap && draggingUp &&
            (style.Kind is 2 or 10 or 11 || (style.Kind == 0 && style.DragHold)))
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
            var padding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, PixelsPerBeat));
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
                var lane = WorkspaceColumnAtX(sample.X, geometry);
                var noteHit = session.Document.IsRmFree
                    ? HitTestRmDisplayedNote(
                        sample,
                        geometry,
                        excludedIds: erasedNoteIds,
                        excludedGroups: hiddenGroups)
                    : lane != NoWorkspaceColumn
                        ? HitTestDisplayedNote(
                            lane,
                            sample.Y,
                            geometry,
                            excludedIds: erasedNoteIds,
                            excludedGroups: hiddenGroups,
                            includeDrafts: proEditorEnabled)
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
        if (additive)
        {
            marqueeBaseSelection.UnionWith(session.Selection);
            marqueeBaseTimingSelection.UnionWith(selectedTimingIds);
        }
        else
        {
            session.Selection.Clear();
            selectedTimingIds.Clear();
            PrimarySelectedTimingId = null;
        }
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
        var padding = noteHeight / (2 * Math.Max(1, PixelsPerBeat));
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
        var timingPadding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, PixelsPerBeat));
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
    }

    private ChartNote? HitTestHoldTail(Point point, TimelineGeometry geometry)
    {
        var pointerBeat = PointerToRawNoteBeat(point.Y, geometry);
        var beatRadius = TimelineHoldTailResize.HitTolerance(noteHeight) /
            Math.Max(1, PixelsPerBeat);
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
                PixelsPerBeat,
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

    private void DrawChartBackground(DrawingContext context)
    {
        var image = chartBackgroundImage;
        if (image == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var sourceSize = image.Size;
        var scale = Math.Max(
            Bounds.Width / Math.Max(1, sourceSize.Width),
            Bounds.Height / Math.Max(1, sourceSize.Height));
        var width = sourceSize.Width * scale;
        var height = sourceSize.Height * scale;
        using (context.PushOpacity(backgroundOpacity))
        {
            context.DrawImage(
                image,
                new Rect(
                    (Bounds.Width - width) / 2,
                    (Bounds.Height - height) / 2,
                    width,
                    height));
        }
    }

    private void EnsureAudioScene(TimelineGeometry geometry)
    {
        if (Bounds.Height <= 1 || audioVisualization == null || audioVisualizationTimingMap == null) return;
        var reusable = audioScene != null &&
                       ReferenceEquals(audioSceneSource, audioVisualization) &&
                       ReferenceEquals(audioSceneMap, audioVisualizationTimingMap) &&
                       Math.Abs(audioSceneScale - PixelsPerBeat) < .001 &&
                       Math.Abs(audioSceneHeight - Bounds.Height) < .5 &&
                       // Moving the judgement line in the view settings keeps the
                       // height, so the scene has to be rebuilt for the new line.
                       (!double.IsFinite(audioScene.JudgementY) ||
                        Math.Abs(audioScene.JudgementY - geometry.JudgementY) < .5) &&
                       (!backgroundSpectrogramVisible ||
                        Math.Abs(audioSceneDetail - spectrogramDetail) < 1e-6) &&
                       audioSceneWaveformVisible == backgroundWaveformVisible &&
                       audioSceneSpectrogramVisible == backgroundSpectrogramVisible &&
                       Math.Abs(CurrentBeat - audioScene.SceneBeat) * PixelsPerBeat <= Bounds.Height * .65;
        if (reusable) return;
        // Only keep waiting for a pending build that was started for the
        // current zoom and judgement line; one queued before a zoom step would
        // otherwise land already stale and cost a second full round.
        if (audioSceneBuildPending &&
            Math.Abs(audioSceneBuildScale - PixelsPerBeat) < .001 &&
            Math.Abs(audioSceneBuildJudgementY - geometry.JudgementY) < .5 &&
            Math.Abs(audioSceneBuildDetail - spectrogramDetail) < 1e-6 &&
            Math.Abs(CurrentBeat - audioSceneBuildBeat) * PixelsPerBeat <= Bounds.Height * .65) return;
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
        var scale = PixelsPerBeat;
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

    private void DrawTrackMask(DrawingContext context, TimelineGeometry geometry)
    {
        using (context.PushOpacity(trackOpacity))
        {
            for (var column = geometry.MinimumColumn; column <= geometry.MaximumColumn; column++)
            {
                var left = geometry.TrackLeft + column * geometry.LaneWidth;
                context.FillRectangle(
                    TrackMaskBrush,
                    new Rect(left, 0, geometry.LaneWidth, Bounds.Height));
            }
        }
    }

    private void DrawLaneLines(DrawingContext context, TimelineGeometry geometry)
    {
        for (var column = geometry.MinimumColumn; column <= geometry.MaximumColumn; column++)
        {
            var left = geometry.TrackLeft + column * geometry.LaneWidth;
            context.DrawLine(
                LaneGridPen,
                new Point(left, 0),
                new Point(left, Bounds.Height));
        }
        context.DrawLine(
            LaneGridPen,
            new Point(geometry.GridRight, 0),
            new Point(geometry.GridRight, Bounds.Height));
        if (!proEditorEnabled) return;
        context.DrawLine(
            ActiveBoundaryPen,
            new Point(geometry.TrackLeft, 0),
            new Point(geometry.TrackLeft, Bounds.Height));
        context.DrawLine(
            ActiveBoundaryPen,
            new Point(geometry.TrackRight, 0),
            new Point(geometry.TrackRight, Bounds.Height));
    }

    private void DrawGrid(DrawingContext context, TimelineGeometry geometry)
    {
        if (session == null) return;
        var minimumBeat = Math.Max(0, BeatAtY(Bounds.Height, geometry));
        var maximumBeat = Math.Max(minimumBeat, BeatAtY(0, geometry));
        if (!double.IsFinite(minimumBeat) || !double.IsFinite(maximumBeat)) return;
        var division = Math.Clamp(session.SnapDivision, 1, 1920);
        DrawMeasureNumberRail(context, geometry);
        if (TimelineSubdivisionCheckPalette.IsUnsnap(division))
        {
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
                context.DrawLine(
                    barGridPen,
                    new Point(geometry.GridLeft, y),
                    new Point(geometry.GridRight, y));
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
        var minimumPixelSpacing = PixelsPerBeat / division;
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
            context.DrawLine(
                kind == WindowsTimelineGridLineKind.Bar
                    ? barGridPen
                    : subdivisionGridPens[kind],
                new Point(geometry.GridLeft, y),
                new Point(geometry.GridRight, y));
            var measureNumber =
                WindowsTimelineVisualParityPolicy.ResolveMeasureNumber(division, step);
            if (measureNumber.HasValue)
                DrawMeasureNumber(context, geometry, y, measureNumber.Value);
        }
    }

    private void DrawMeasureNumberRail(
        DrawingContext context,
        TimelineGeometry geometry)
    {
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
                    points[i] = (movedBeat, Math.Clamp(points[i].X + deltaX, RmFreeRules.MinX, RmFreeRules.MaxX));
                }
            }
            catch (Exception exception) when (IsExpectedEditException(exception))
            {
                return;
            }
        }

        var headY = NoteYAtBeat(headBeat, geometry);
        var kind = note.RmKind ?? RmNoteKind.Tap;
        switch (kind)
        {
            case RmNoteKind.Slide:
                DrawRmSlidePath(context, geometry, headBeat, headX, points, isSelected, 1, draft: false);
                if (isSelected && !dragging && points.Count > 0)
                    DrawRmSlideWaypointHandles(context, geometry, note.Id, headX, points);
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
        bool draft)
    {
        var width = GetRenderedNoteWidth(geometry.LaneWidth);
        var ribbonThickness = Math.Max(6, width * 0.30);
        var effectiveOpacity = Math.Clamp(opacity, 0, 1) * (draft ? 0.78 : 1);
        using (context.PushOpacity(effectiveOpacity))
        {
            var centerLine = BuildRmSlideGeometry(headBeat, headX, waypoints, geometry);
            DrawRmRibbon(context, centerLine, ribbonThickness, selected, draft);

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
                var currentX = Math.Clamp(rawPoint.X, RmFreeRules.MinX, RmFreeRules.MaxX);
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
            if (headDirection is { } headSign and not 0)
                DrawRmDirectionTint(context, RmXToPixel(headX, geometry), RmXToPixel(headOtherX, geometry),
                    NoteYAtBeat(headBeat, geometry), ribbonThickness, headSign, draft);
            if (lastStepHorizontal && tailDirection != 0)
                DrawRmDirectionTint(context, RmXToPixel(prevX, geometry), RmXToPixel(tailOtherX, geometry),
                    NoteYAtBeat(prevBeat, geometry), ribbonThickness, tailDirection, draft);

            // Pass 2: small direction-coloured arrows at each horizontal step.
            prevBeat = headBeat;
            prevX = headX;
            foreach (var rawPoint in waypoints)
            {
                var currentBeat = rawPoint.Beat;
                var currentX = Math.Clamp(rawPoint.X, RmFreeRules.MinX, RmFreeRules.MaxX);
                if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
                if (currentX != prevX)
                    DrawRmDirectionArrow(context, RmXToPixel(currentX, geometry), NoteYAtBeat(currentBeat, geometry),
                        Math.Sign(currentX - prevX), ribbonThickness, draft);
                prevBeat = currentBeat;
                prevX = currentX;
            }
            if (!lastStepHorizontal)
                DrawRmSlideTailCap(context, RmXToPixel(prevX, geometry), NoteYAtBeat(prevBeat, geometry),
                    width, selected, draft);
            DrawRmSlideHead(context, RmXToPixel(headX, geometry), NoteYAtBeat(headBeat, geometry),
                width, headDirection, selected, draft);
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
        g.BeginFigure(new Point(RmXToPixel(headX, geometry), NoteYAtBeat(headBeat, geometry)), false);
        foreach (var rawPoint in waypoints)
        {
            var currentBeat = rawPoint.Beat;
            if (currentBeat.CompareTo(prevBeat) < 0) currentBeat = prevBeat;
            var currentX = Math.Clamp(rawPoint.X, RmFreeRules.MinX, RmFreeRules.MaxX);
            if (currentBeat.CompareTo(prevBeat) > 0)
                g.LineTo(new Point(RmXToPixel(prevX, geometry), NoteYAtBeat(currentBeat, geometry)));
            if (currentX != prevX)
                g.LineTo(new Point(RmXToPixel(currentX, geometry), NoteYAtBeat(currentBeat, geometry)));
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
        bool draft)
    {
        // Flat pen ends keep the path from bulging into a U-shape under the
        // head/tail plates; round joins make every corner continuous and soft.
        if (selected)
            context.DrawGeometry(null,
                new Pen(new SolidColorBrush(Color.Parse("#78FFE18A")), thickness + 3.4, null, PenLineCap.Flat, PenLineJoin.Round),
                centerLine);
        context.DrawGeometry(null,
            new Pen(RmRibbonEdgeBrush, thickness + 1.9, null, PenLineCap.Flat, PenLineJoin.Round), centerLine);
        context.DrawGeometry(null,
            draft
                ? new Pen(RmDraftBodyBrush, thickness, new DashStyle([4, 3], 0), PenLineCap.Flat, PenLineJoin.Round)
                : new Pen(RmGreenBodyBrush, thickness, null, PenLineCap.Flat, PenLineJoin.Round),
            centerLine);
    }

    private static void DrawRmDirectionArrow(
        DrawingContext context,
        double endX,
        double y,
        int direction,
        double ribbonThickness,
        bool draft)
    {
        if (direction == 0) return;
        var right = direction > 0;
        var arrowLength = Math.Max(8, ribbonThickness * 1.05);
        var arrowHalf = Math.Max(4, ribbonThickness * 0.58);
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
        bool draft)
    {
        var headWidth = Math.Max(10, width * 0.82);
        var headHeight = Math.Max(8, noteHeight * 0.86);
        var rect = new Rect(centerX - headWidth / 2, centerY - headHeight / 2, headWidth, headHeight);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : RmGreenHeadBrush,
            draft ? RmDraftPen : new Pen(RmRibbonEdgeBrush, 1.1, null, PenLineCap.Flat, PenLineJoin.Round),
            rect,
            3,
            3);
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
        bool draft)
    {
        var capWidth = Math.Max(6, width * 0.48);
        var capHeight = Math.Max(4, noteHeight * 0.48);
        var rect = new Rect(centerX - capWidth / 2, centerY - capHeight / 2, capWidth, capHeight);
        context.DrawRectangle(
            draft ? RmDraftBodyBrush : RmGreenNodeBrush,
            draft ? RmDraftPen : new Pen(RmRibbonEdgeBrush, 1.0, null, PenLineCap.Flat, PenLineJoin.Round),
            rect,
            2.5,
            2.5);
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
        IReadOnlyList<(BeatPosition Beat, int X)> waypoints)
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
                NoteYAtBeat(waypoints[index].Beat, geometry));
            var selected = rmSelectedWaypointNoteId == noteId && rmSelectedWaypointIndex == index;
            var radius = selected ? 6.0 : 4.8;
            if (selected)
                context.DrawEllipse(null, RmSelectedOverlayPen, center, radius + 3.1, radius + 3.1);
            context.DrawEllipse(
                selected ? RmGreenHighlightBrush : RmHandleFillBrush,
                RmHandlePen,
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
            draft: true);

        if (!rmSlideHoverValid) return;
        var hoverLane = WorkspaceColumnAtX(rmSlideHoverPoint.X, geometry);
        if (hoverLane < 0 || hoverLane >= keyCount) return;
        var hoverBeat = PointerToNoteBeat(rmSlideHoverPoint.Y);
        var hoverX = RmFreeRules.XForLane(keyCount, hoverLane);
        var preview = new List<(BeatPosition Beat, int X)>(rmSlideDraftPoints);
        var (lastBeat, lastX) = preview.Count > 0
            ? preview[^1]
            : (rmSlideDraftHeadBeat, rmSlideDraftHeadX);
        if (!RmFreeEditingService.TryAppendOrthogonalStep(preview, lastBeat, lastX, hoverBeat, hoverX, out _, rmSlideDraftHeadX))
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
        var ribbonThickness = Math.Max(6, GetRenderedNoteWidth(geometry.LaneWidth) * 0.30);
        var centerLine = BuildRmSlideGeometry(fromBeat, fromX, extra, geometry);
        using (context.PushOpacity(0.48))
            DrawRmRibbon(context, centerLine, ribbonThickness, selected: false, draft: true);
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
        StatusChanged?.Invoke(this, "背景装饰：按住向上拖动设置长度，松开创建（宽度/节点可在装饰自定义中调整）");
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
                VividColor = style.Color,
                VividOpacity = style.Opacity,
                VividPlaySound = style.PlaySound,
                BgStartX = x,
                BgEndX = x,
                BgStartWidth = width,
                BgEndWidth = width,
                BgCurveBefore = style.BgBeforeCurve,
                BgCurveAfter = style.BgAfterCurve,
                BgFreeBounds = style.BgFreeBounds,
                BgNodes =
                [
                    new VividBgNode { Beat = startBeat.Value, X = x, Width = width, CurveAfter = style.BgBeforeCurve },
                    new VividBgNode { Beat = endBeat.Value, X = x, Width = width, CurveAfter = style.BgAfterCurve }
                ]
            };
            var column = Math.Clamp((int)Math.Floor(x * 4), 0, 3);
            ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
            document.Notes.Add(note);
        });
        session.Selection.Clear();
        session.Selection.Add(id);
        vividBackgroundFocusId = id;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "已创建背景装饰：用装饰自定义/节点创建工具继续调整");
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

    private void BeginVividBackgroundEndDrag(ChartNote note)
    {
        if (session == null) return;
        vividBgEndDragging = true;
        vividBgEndNoteId = note.Id;
        vividBgEndCurrentBeat = note.EndBeat ?? note.Beat;
        StatusChanged?.Invoke(this, "拖动背景结尾节点：向上拉长，向下缩短；松开保存");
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
        var newEnd = PointerToNoteBeat(point.Y);
        var target = session.Document.Notes.FirstOrDefault(n => n.Id == id && n.VividBackground);
        if (target != null)
        {
            var minEnd = BasicChartEditingService.ApplyRelativeMove(target.Beat,
                new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
            if (newEnd.CompareTo(minEnd) < 0) newEnd = minEnd;
            session.Mutate(document =>
            {
                var note = document.Notes.FirstOrDefault(n => n.Id == id);
                if (note == null) return;
                note.EndBeat = newEnd;
                if (note.BgNodes is { Count: >= 2 })
                {
                    var nodes = note.BgNodes.OrderBy(n => n.Beat).ToList();
                    var last = nodes[^1];
                    var kept = nodes.Where(n => !ReferenceEquals(n, last) && n.Beat < newEnd.Value - 1e-9).ToList();
                    if (kept.Count == 0) kept.Add(nodes[0]);
                    last.Beat = newEnd.Value;
                    kept.Add(last);
                    kept.Sort((a, b) => a.Beat.CompareTo(b.Beat));
                    note.BgNodes = kept;
                }
            });
            session.Selection.Clear();
            session.Selection.Add(id);
            vividBackgroundFocusId = id;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this, $"背景结尾已调整到 {newEnd}");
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
                        VividColor = style.Color,
                        VividOpacity = style.Opacity,
                        VividPlaySound = style.PlaySound,
                        BgStartX = startX,
                        BgEndX = endX,
                        BgStartWidth = startWidth,
                        BgEndWidth = endWidth,
                        BgCurveBefore = style.BgBeforeCurve,
                        BgCurveAfter = style.BgAfterCurve,
                        BgFreeBounds = style.BgFreeBounds
                    };
                    var midX = (startX + endX) / 2;
                    var column = Math.Clamp((int)Math.Floor(midX * 4), 0, 3);
                    ProEditorWorkspaceGeometry.ApplyColumn(note, column, document.KeyCount);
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
            var fallback = (note.Lane + span / 2.0) / 4.0;
            var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : fallback;
            var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
            var sw = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : span / 4.0;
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
        StatusChanged?.Invoke(this, $"已在背景内部创建节点 #{newIndex + 1}；用装饰自定义工具或背景面板调整位置、宽度与下一段曲线");
        InvalidateVisual();
        return true;
    }

    public event EventHandler? SessionMutatedByTool;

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
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : (lane + span / 2.0) / 4.0;
        var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
        var startX = geometry.TrackLeft + sx * trackWidth;
        var endX = geometry.TrackLeft + ex * trackWidth;
        if (note.BgNodes is { Count: >= 2 })
        {
            for (var i = 0; i < note.BgNodes.Count; i++)
            {
                var node = note.BgNodes[i];
                DrawBackgroundHandle(context, new Point(geometry.TrackLeft + node.X * trackWidth, YAtBeat(node.Beat, geometry)),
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
        var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
        var sx = double.IsFinite(candidate.BgStartX) ? candidate.BgStartX : (lane + span / 2.0) / 4.0;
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
                    kind = i == candidate.BgNodes.Count - 1 ? 1 : 0;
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
        var span = Math.Clamp(style.Width, 1, 4);
        lane = Math.Clamp(lane, 0, 4 - span);
        var lanePad = Math.Max(1.0, geometry.LaneWidth * 0.012);
        var left = geometry.TrackLeft + lane * geometry.LaneWidth + lanePad;
        var width = Math.Max(4, geometry.LaneWidth * span - lanePad * 2);
        var plateHeight = Math.Max(10.0, noteHeight * 0.82);
        var headY = NoteYAtBeat(beat, geometry);
        var headLineY = YAtBeat(beat.Value, geometry);
        var selectedPen = isValidationIssue ? ValidationIssuePen : SelectedNotePen;
        var selectedBrush = isValidationIssue ? ValidationIssueOverlayBrush : SelectedNoteOverlayBrush;
        var custom = VividNoteVisuals.ParseColor(style.Color);

        if (style.Kind == 10)
        {
            // Background shape strip defined by start/end node centers+widths
            // (normalized track units), with per-side curve types. Same-opacity
            // groups are rendered opaque in a pushed-opacity layer so overlaps
            // do not accumulate extra opacity.
            var c = VividNoteVisuals.BackgroundColor(style.Color);
            var trackWidth = Math.Max(1, geometry.TrackRight - geometry.TrackLeft);
            var nodes = note.BgNodes is { Count: >= 2 }
                ? note.BgNodes.OrderBy(n => n.Beat).ToList()
                : new List<VividBgNode>
                {
                    new() { Beat = beat.Value, X = double.IsFinite(note.BgStartX) ? note.BgStartX : (lane + span / 2.0) / 4.0, Width = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : span / 4.0, CurveAfter = note.BgCurveBefore },
                    new() { Beat = (endBeat ?? beat).Value, X = double.IsFinite(note.BgEndX) ? note.BgEndX : (lane + span / 2.0) / 4.0, Width = double.IsFinite(note.BgEndWidth) ? note.BgEndWidth : span / 4.0, CurveAfter = note.BgCurveAfter }
                };
            var alpha = vividBackgroundOpaquePass ? (byte)255
                : (byte)Math.Clamp(255 * Math.Clamp(style.Opacity, 5, 100) / 100.0, 0, 255);
            var fill = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            var firstNodeBeat = nodes[0].Beat;
            var lastNodeBeat = nodes[^1].Beat;
            double NodeY(double nodeBeat)
            {
                if (lastNodeBeat <= firstNodeBeat + 1e-9) return YAtBeat(beat.Value, geometry);
                var t = Math.Clamp((nodeBeat - firstNodeBeat) / (lastNodeBeat - firstNodeBeat), 0, 1);
                var visualBeat = beat.Value + ((endBeat ?? beat).Value - beat.Value) * t;
                return YAtBeat(visualBeat, geometry);
            }
            using var bgClip = context.PushClip(note.BgFreeBounds
                ? new Rect(-100000, -100000, 200000, 200000)
                : new Rect(geometry.TrackLeft, 0, trackWidth, Math.Max(1, Bounds.Height)));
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
            if (isSelected || isValidationIssue)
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
            context.DrawRectangle(new SolidColorBrush(orange),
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
            if (isSelected || isValidationIssue)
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
                    : span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                    : VividNoteVisuals.BumperColor(span, lane);
            else
                bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.18) : VividNoteVisuals.HoldColor(lane, span);
            var bodyRect = new Rect(left, top, width, Math.Max(plateHeight * 0.8, bottom - top));
            var bodyBrush = new SolidColorBrush(Color.FromArgb(210, bodyColor.R, bodyColor.G, bodyColor.B));
            var borderColor = style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#F1F1FF");
            context.DrawRectangle(bodyBrush, new Pen(new SolidColorBrush(borderColor), style.Mine ? 2.2 : 1.2), bodyRect, 2, 2);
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
                : style.Kind == 11 ? (span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2) : VividNoteVisuals.BumperColor(span, lane)) : Color.Parse("#F5F6FA");
            var headRect = new Rect(left, headLineY - plateHeight, width, plateHeight);
            context.DrawRectangle(new SolidColorBrush(headFill),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : VividNoteVisuals.Darker(headFill, 0.3)), 1.2), headRect, 2, 2);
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
            if (isSelected || isValidationIssue)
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
            context.DrawRectangle(new SolidColorBrush(mineFill),
                new Pen(new SolidColorBrush(Color.Parse("#FF1F2B")), Math.Max(2.2, plateHeight * 0.085)), rect, 2, 2);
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
            var baseColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2) : VividNoteVisuals.BumperColor(span, lane);
            context.DrawRectangle(new SolidColorBrush(baseColor), null, rect, 2, 2);
            using (context.PushClip(rect))
            {
                var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.07));
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += Math.Max(10, plateHeight * 0.6))
                    context.DrawLine(stripePen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.2), rect, 2, 2);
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
                : VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2);
            context.DrawRectangle(new SolidColorBrush(baseColor), null, rect, 2, 2);
            using (context.PushClip(rect))
            {
                var stripePen = new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), Math.Max(1.2, plateHeight * 0.07));
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += Math.Max(9, plateHeight * 0.55))
                    context.DrawLine(stripePen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.2), rect, 2, 2);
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
            context.DrawRectangle(new SolidColorBrush(fill),
                new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fill, 0.3)), 1.2), rect, 2, 2);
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
            context.DrawRectangle(new SolidColorBrush(fill),
                new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fill, 0.3)), 1.2), rect, 2, 2);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(2.5, plateHeight * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null,
                        new Pen(new SolidColorBrush(custom != null || style.SideColor ? Color.Parse("#FFFFFF") : Color.Parse("#6A7380")), Math.Max(1.5, plateHeight * 0.065)),
                        inner, 2, 2);
            }
        }
        if (isSelected || isValidationIssue)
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
                var groupNotes = bgGroup.ToList();
                var groupOpacity = Math.Clamp(bgGroup.Key, 5, 100) / 100.0;
                if (groupNotes.Count == 1)
                {
                    vividBackgroundOpaquePass = false;
                    DrawGroup(context, groupNotes);
                    continue;
                }
                // Draw at 1:1 DIP coordinates into the bitmap; using the control's
                // render scaling here made the offscreen background shapes scale
                // twice and visibly mis-render on high-DPI displays.
                if (!(Bounds.Width > 1 && Bounds.Height > 1)) continue;
                var pixelWidth = Math.Max(1, (int)Math.Ceiling(Bounds.Width));
                var pixelHeight = Math.Max(1, (int)Math.Ceiling(Bounds.Height));
                using var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight),
                    new Vector(96, 96));
                using (var groupContext = bitmap.CreateDrawingContext(true))
                {
                    vividBackgroundOpaquePass = true;
                    try { DrawGroup(groupContext, groupNotes); }
                    finally { vividBackgroundOpaquePass = false; }
                }
                using (context.PushOpacity(groupOpacity))
                    context.DrawImage(bitmap, new Rect(0, 0, pixelWidth, pixelHeight),
                        new Rect(0, 0, Bounds.Width, Bounds.Height));
            }
        }
        foreach (var note in notes)
        {
            if (session.Document.IsVivid4Ksp && note.VividBackground) continue;
            if (hiddenGroups.Contains(note.Group)) continue;
            if (erasingStroke && erasedNoteIds.Contains(note.Id)) continue;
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
                DrawVividNote(context, geometry, note, lane, beat, endBeat, isSelected, isValidationIssue);
                if (groupVisuals.ShowGroupNumbers && note.Group is >= 1 and <= ushort.MaxValue)
                {
                    var vividCenterX = geometry.TrackLeft + (lane + 0.5) * geometry.LaneWidth;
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
        GetNoteBounds(note, geometry, PixelsPerBeat, CurrentBeat);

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
        var padding = TimelineTimingLayout.LabelHeight / (2 * Math.Max(1, PixelsPerBeat));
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
        var available = Math.Max(120, Bounds.Width - TimingRailWidth - 28);
        var laneWidth = Math.Min(gridLaneWidth, available / keyCount);
        var trackWidth = laneWidth * keyCount;
        var centeredTrackLeft = Math.Max(TimingRailWidth, (Bounds.Width - trackWidth) / 2);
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

    private double YAtBeat(double beat, TimelineGeometry geometry) =>
        geometry.JudgementY - (beat - CurrentBeat) * PixelsPerBeat;

    private double BeatAtY(double y, TimelineGeometry geometry) =>
        CurrentBeat + (geometry.JudgementY - y) / PixelsPerBeat;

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

    private ChartNote? HitTestDisplayedNote(
        int lane,
        double pointerY,
        TimelineGeometry geometry,
        IReadOnlySet<Guid>? excludedIds = null,
        IReadOnlySet<int>? excludedGroups = null,
        bool includeDrafts = false)
    {
        var rawStoredBeat = PointerToRawNoteBeat(pointerY, geometry);
        var toleranceBeats = Math.Max(
            .04,
            noteHeight / Math.Max(1, PixelsPerBeat));
        noteIndex.Query(
            rawStoredBeat - GetMaximumStoredRenderBeatAdjustment() - toleranceBeats,
            rawStoredBeat + toleranceBeats,
            hitScratch,
            includeDrafts);
        var tolerancePixels = toleranceBeats * Math.Max(1, PixelsPerBeat);
        ChartNote? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var note in hitScratch)
        {
            var noteColumn = ProEditorWorkspaceGeometry.GetColumn(note);
            var matchesLane = noteColumn == lane;
            if (!matchesLane && session?.Document.IsVivid4Ksp == true && !note.IsDraft && noteColumn >= 0)
            {
                // A 4KSP bumper can be selected by clicking any lane it spans.
                var span = Math.Clamp(VividNoteStyle.FromNote(note).Width, 1, 4);
                matchesLane = lane >= noteColumn && lane < noteColumn + span;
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
            var noteIsBackground = session?.Document.IsVivid4Ksp == true && note.VividBackground;
            var bestIsBackground = best != null && session?.Document.IsVivid4Ksp == true && best.VividBackground;
            if (best != null)
            {
                // Playable notes always win over background decorations when
                // both sit under the pointer.
                if (noteIsBackground && !bestIsBackground) continue;
                if (!noteIsBackground && bestIsBackground)
                {
                    best = note;
                    bestDistance = distance;
                    continue;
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
            PixelsPerBeat);

    private BeatPosition PointerToNoteBeat(double y)
    {
        if (session == null) return BeatPosition.Zero;
        var geometry = GetGeometry(session.Document.KeyCount);
        return TimelinePlacementGeometry.PointerToStoredBeat(
            BeatAtY(y, geometry),
            noteAnchor,
            session.SnapDivision,
            noteHeight,
            PixelsPerBeat);
    }

    private double NoteYAtBeat(
        BeatPosition beat,
        TimelineGeometry geometry,
        double pixelsPerBeat,
        double currentBeat) =>
        geometry.JudgementY -
        (TimelinePlacementGeometry.StoredToRenderBeat(
             beat,
             noteAnchor,
             session?.SnapDivision ?? WindowsEditorViewSettings.DefaultSnapDivision,
             noteHeight,
             pixelsPerBeat) - currentBeat) *
        pixelsPerBeat;

    private double NoteYAtBeat(BeatPosition beat, TimelineGeometry geometry) =>
        NoteYAtBeat(beat, geometry, PixelsPerBeat, CurrentBeat);

    private static int WorkspaceColumnAtX(double x, TimelineGeometry geometry)
    {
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
