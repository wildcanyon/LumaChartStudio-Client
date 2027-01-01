using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using LumaChart.Application.Playtest;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Vivid;
using LumaChart.Core.Models;

namespace LumaChart.Avalonia.Controls;

public sealed record PlaytestSurfaceDiagnostics(
    int RuntimeNoteCount,
    int PerNoteControlCount,
    int LastVisitedNotes,
    int MaximumVisitedNotes,
    bool VisibleAreaClipping,
    bool SingleCustomControl);

/// <summary>
/// One clipped custom-drawn playfield. Notes, holds and lane slots are drawing
/// primitives; no Note or lane is represented by an Avalonia Control.
/// </summary>
public sealed class PlaytestSurface : Control
{
    private static readonly IBrush BackgroundBrush = Brush("#101315");
    private static readonly IBrush LaneABrush = Brush("#171B1E");
    private static readonly IBrush LaneBBrush = Brush("#1B2023");
    private static readonly IBrush NoteFillBrush = Brush("#D7E0E2");
    private static readonly IBrush HoldHeadFillBrush = Brush("#35C8FE");
    private static readonly IBrush HoldFillBrush = Brush("#8C6BA3F9");
    private static readonly IBrush HoldActiveFillBrush = Brush("#C46BA3F9");
    private static readonly IBrush MissFillBrush = Brush("#665A6063");
    private static readonly IBrush SlotFillBrush = Brush("#242A2D");
    private static readonly IBrush SlotPressedFillBrush = Brush("#315A5E");
    private static readonly Pen SlotPen = new(Brush("#68757A"), 2.2);
    private static readonly Pen SlotPressedPen = new(Brush("#8CD5DA"), 2.6);
    private static readonly Pen NotePen = new(Brush("#EEF1F2"), 1.5);
    private static readonly Pen HoldHeadPen = new(Brush("#2E83B4"), 1.5);
    private static readonly Pen HoldBodyPen = new(Brush("#A06BA3F9"), 1.5);
    private static readonly Pen HoldActivePen = new(Brush("#E06BA3F9"), 1.8);

    private PlaytestSession? session;
    private IReadOnlyList<PlaytestRuntimeNote> notes = [];
    private readonly List<PlaytestRuntimeNote> visibleNotes = [];
    private PositionIntervalNode? positionIntervals;
    private bool[] pressed = [];
    private double currentMilliseconds;
    private double currentScrollPosition;
    private WindowsPlaytestNoteStyle style = WindowsPlaytestNoteStyle.Brick;
    private double noteWidth = .82;
    private double noteHeight = 28;
    private double playfieldWidth = 520;
    private double scrollSpeed = 760;
    private double baseBpm = WindowsPlaytestScrollVelocityPolicy.DefaultBaseBpm;
    private double judgementLinePosition = .84;
    private int lastVisitedNotes;
    private int maximumVisitedNotes;
    private VsmChart? vsmChart;
    private VsmScrollMap? vsmScroll;
    private VsmState? renderState;
    private bool vsmFrozen;
    private double vsmFrozenAtMs;
    private readonly Dictionary<PlaytestRuntimeNote, double> vsmStartByNote = new();
    private readonly Dictionary<PlaytestRuntimeNote, double> vsmEndByNote = new();

    /// <summary>
    /// 快路径时间窗（拍）。<b>只影响走哪条查询路径，不影响画什么</b>：窗内按时间二分，
    /// 窗外一律交给坐标区间树。前后不对称只是为了窗尽量贴合屏内实际内容。
    /// </summary>
    /// <remarks>
    /// 这两个数以前是可见性的硬剪枝，用来压住「滚动坐标折叠」带来的乱象
    /// （抖动段一条 `jump` 把坐标系往回甩二十多拍，几拍前的 note 会重新出现在屏上）。
    /// 代价是谱面预览整段不显示 —— 它靠 `scroll` 倒流把 +100 拍的谱折进屏内，
    /// 任何按时间收窄的窗口都会把它剪光。折叠是这套坐标系的真实行为（Malody 也这么画），
    /// 所以现在改成坐标说了算，时间窗降级成性能优化。
    /// </remarks>
    private const double MinimumForwardWindowBeats = 4.5;
    private const double MaximumForwardWindowBeats = 5;
    private const double BackwardWindowBeats = 2;

    /// <summary>
    /// 「同一个时间段」的宽度（拍）。屏只装 1.81 拍，取 8 拍是给慢速段和长条留余量：
    /// 实测正常的多收最长出现在 +6.6 拍（regain 224–226），要裁的从 +17 拍起（regain 182–187）。
    /// </summary>
    private const double NearbyBeatWindowBeats = 8;

    public PlaytestSurface()
    {
        ClipToBounds = true;
        Focusable = false;
        AutomationProperties.SetAutomationId(this, "Playtest.Surface");
        AutomationProperties.SetName(this, "测试演奏自绘轨道");
    }

    public PlaytestSurfaceDiagnostics Diagnostics => new(
        notes.Count,
        0,
        lastVisitedNotes,
        maximumVisitedNotes,
        ClipToBounds,
        true);

    public void SetSession(PlaytestSession value)
    {
        session = value ?? throw new ArgumentNullException(nameof(value));
        // 主扫描按「时间」排序，不能按滚动坐标：坐标会被负速度和 jump 拉回去，
        // 整张谱 79 处逆序，二分查找在非单调数组上返回的区间是没有意义的。
        // 时间（毫秒）是单调的，二分才成立。
        notes = session.Notes
            .OrderBy(note => note.StartMilliseconds)
            .ThenBy(note => note.Lane)
            .ThenBy(note => note.StartScrollPosition)
            .ToArray();
        // 另一份按「坐标序」建区间树。坐标非单调（负速、jump、折叠），所以不能二分区间，
        // 只能靠树的「子树端点极值」剪枝；数组按端点较小值排序、取中点递归，树天然平衡。
        var byPosition = session.Notes
            .OrderBy(note => Math.Min(note.StartScrollPosition, note.EndScrollPosition))
            .ThenBy(note => note.StartMilliseconds)
            .ThenBy(note => note.Lane)
            .ToArray();
        positionIntervals = BuildPositionIntervals(byPosition, 0, byPosition.Length);
        pressed = new bool[session.KeyCount];
        baseBpm = WindowsPlaytestScrollVelocityPolicy.ResolveBaseBpm(session.Document);
        currentMilliseconds = session.StartMilliseconds;
        currentScrollPosition = session.ScrollPositionAt(
            session.TimingMap.MillisecondsToBeat(currentMilliseconds));
        InitializeVsm();
        InvalidateVisual();
    }

    /// <summary>Parses the document's 4KSP .vsm and builds the VSM scroll integrator.</summary>
    private void InitializeVsm()
    {
        vsmChart = null;
        vsmScroll = null;
        renderState = null;
        vsmFrozen = false;
        vsmFrozenAtMs = 0;
        if (session == null || !session.Document.IsVivid4Ksp) return;
        var raw = session.Document.Vivid?.VsmRaw;
        if (string.IsNullOrWhiteSpace(raw)) return;
        var parsed = VsmText.Parse(raw, session.TimingMap, "vsm");
        if (parsed.Mods.Count == 0 && parsed.Proxies == 0) return;
        vsmChart = parsed;
        var maxTime = 60000d;
        if (notes.Count > 0) maxTime = Math.Max(maxTime, notes.Max(note => note.EndMilliseconds) + 5000);
        var timing = session.TimingMap;
        vsmScroll = new VsmScrollMap(parsed, t => session.ScrollPositionAt(timing.MillisecondsToBeat(t)), maxTime);
        vsmStartByNote.Clear();
        vsmEndByNote.Clear();
        if (vsmScroll.HasScrollEffects)
        {
            foreach (var note in notes)
            {
                vsmStartByNote[note] = vsmScroll.PositionAtMs(note.StartMilliseconds);
                vsmEndByNote[note] = vsmScroll.PositionAtMs(note.EndMilliseconds);
            }
        }
    }

    public void Configure(WindowsPlaytestSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        style = settings.NoteStyle;
        noteWidth = settings.NoteWidth;
        noteHeight = settings.NoteHeight;
        playfieldWidth = settings.PlayfieldWidth;
        scrollSpeed = settings.ScrollSpeed;
        judgementLinePosition = settings.JudgementLinePosition;
        InvalidateVisual();
    }

    public void SetCurrentTime(double milliseconds)
    {
        if (session == null || !double.IsFinite(milliseconds)) return;
        if (Math.Abs(currentMilliseconds - milliseconds) < .01) return;
        currentMilliseconds = milliseconds;
        currentScrollPosition = session.ScrollPositionAt(
            session.TimingMap.MillisecondsToBeat(milliseconds));
        InvalidateVisual();
    }

    public void SetLanePressed(int lane, bool value)
    {
        if (lane < 0 || lane >= pressed.Length || pressed[lane] == value) return;
        pressed[lane] = value;
        InvalidateVisual();
    }

    /// <summary>
    /// Runs the same visible-range query used by <see cref="Render"/> without
    /// allocating drawing primitives. This is the deterministic verification seam
    /// for the 100,000-Note single-control/culling contract.
    /// </summary>
    public PlaytestSurfaceDiagnostics EvaluateViewportForDiagnostics(double viewportHeight)
    {
        if (session == null || !double.IsFinite(viewportHeight) || viewportHeight <= 0)
            return Diagnostics;
        CollectVisible(viewportHeight, visibleNotes);
        return Diagnostics;
    }

    /// <summary>诊断用：当前时刻屏内真正会被画出来的 note（与 <see cref="Render"/> 同一条路径）。</summary>
    public IReadOnlyList<PlaytestRuntimeNote> EvaluateVisibleNotes(double viewportHeight)
    {
        CollectVisible(viewportHeight, visibleNotes);
        return visibleNotes;
    }

    /// <summary>
    /// VSM scrollspeed/velocity integration changes every note's scroll position, so
    /// the precomputed position interval tree is stale. Scan all notes by their
    /// VSM-adjusted coordinates instead (charts are small; this path only runs when
    /// the VSM actually contains scrollspeed/velocity mods).
    /// </summary>
    private void CollectVisibleVsm(double viewportHeight, List<PlaytestRuntimeNote> into)
    {
        if (session == null || vsmScroll == null) return;
        var state = renderState ?? VsmEvaluator.Evaluate(vsmChart, currentMilliseconds);
        var pixelsPerBeat =
            WindowsPlaytestScrollVelocityPolicy.PixelsPerScrollBeat(scrollSpeed, baseBpm);
        var judgementY = state.HasDriven && double.IsFinite(state.Driven)
            ? state.Driven * viewportHeight
            : viewportHeight * judgementLinePosition;
        var nowScroll = vsmScroll.PositionAtMs(vsmFrozen ? vsmFrozenAtMs : currentMilliseconds);
        var margin = 2.0;
        var visited = 0;
        foreach (var note in notes)
        {
            visited++;
            if (note.Completed) continue;
            var laneMult = state.LaneScrollMultiplier(note.Lane);
            var headY = judgementY - (VsmStartScroll(note) - nowScroll) * pixelsPerBeat * laneMult + state.YOffset;
            var tailY = note.IsHold
                ? judgementY - (VsmEndScroll(note) - nowScroll) * pixelsPerBeat * laneMult + state.YOffset
                : headY;
            var top = Math.Min(headY, tailY);
            var bottom = Math.Max(headY, tailY);
            if (bottom >= -margin && top <= viewportHeight + margin) into.Add(note);
        }
        lastVisitedNotes = visited;
        maximumVisitedNotes = Math.Max(maximumVisitedNotes, visited);
    }

    /// <summary>
    /// 可见集合的唯一计算入口。诊断和渲染都走这里，免得两套筛选逻辑各改一半漂掉。
    /// </summary>
    private void CollectVisible(double viewportHeight, List<PlaytestRuntimeNote> into)
    {
        into.Clear();
        if (session == null || !double.IsFinite(viewportHeight) || viewportHeight <= 0) return;
        if (vsmScroll?.HasScrollEffects == true)
        {
            CollectVisibleVsm(viewportHeight, into);
            return;
        }
        var pixelsPerBeat =
            WindowsPlaytestScrollVelocityPolicy.PixelsPerScrollBeat(scrollSpeed, baseBpm);
        var judgementY = viewportHeight * judgementLinePosition;
        var margin = Math.Max(1, noteHeight / pixelsPerBeat + .5);
        var minimumStart = currentScrollPosition -
                           (viewportHeight - judgementY) / pixelsPerBeat - margin;
        var maximumStart = currentScrollPosition + judgementY / pixelsPerBeat + margin;
        var (windowStart, windowEnd) = VisibleTimeWindow(viewportHeight);
        var visited = 0;
        for (var index = LowerBoundStart(notes, windowStart);
             index < notes.Count && notes[index].StartMilliseconds <= windowEnd;
             index++)
        {
            var note = notes[index];
            visited++;
            if (note.Completed || !IsSpanVisible(note, minimumStart, maximumStart)) continue;
            into.Add(note);
        }
        // 时间窗只是快路径，不是可见性判据。谱面预览（33582 的 164–180）就是靠 `scroll` 倒流
        // 加 `jump 5000` 把 +100 拍的 note 折进同一个屏幕窗口，任何以「时间离得近」为前提的剪枝
        // 都会把它整段剪光（实测 164.5 之后 vis 恒为 0）。所以窗外的 note 一律交回坐标判据。
        CollectFolded(
            positionIntervals,
            minimumStart,
            maximumStart,
            windowStart,
            windowEnd,
            into,
            ref visited);
        DropFoldedDistantNotes(into);
        lastVisitedNotes = visited;
        maximumVisitedNotes = Math.Max(maximumVisitedNotes, visited);
    }

    /// <summary>
    /// 一屏只画同一个时间段：屏内已经有「时间上就在附近」的 note 时，
    /// 被 <c>jump</c> 从十几拍以后折进来的那些不再画。
    /// </summary>
    /// <remarks>
    /// <para>抖动 / 频闪段是拿一串反向 <c>jump</c> 去抵掉 <c>scroll</c> 前进的量。
    /// regain 182–187 实测：坐标只前进 <c>+9.83</c> 拍，jump 却倒退 <c>−8.81</c> 拍，
    /// 于是净位移只有 <c>+1.02</c> 拍 —— 二十拍以后的谱面被折进同一个屏幕窗口，
    /// 和正在往下流的谱面叠在一起。这一段在 Malody 里看不见这些 note。</para>
    /// <para>不裁的情况：整屏都是折进来的内容。帧定格（AX 132–144）、谱面预览
    /// （33582 164–180，屏上是 +100 拍处的谱）、倒流段都属于这一类，
    /// 那时屏幕本来就是用来显示别的时间段的。</para>
    /// <para>只裁「整条都在未来且离得远」的 note。已经过去的 note 被负速段送回来
    /// （198–212 实测 −19.8 拍）不裁，那是倒流写法本身的结果；长条只要有一端
    /// 落在附近窗口里就保留，否则跨屏长条会缺一块。</para>
    /// </remarks>
    private void DropFoldedDistantNotes(List<PlaytestRuntimeNote> into)
    {
        if (session == null || into.Count == 0) return;
        var nowBeat = session.TimingMap.MillisecondsToBeat(currentMilliseconds).Value;
        var nearby = false;
        foreach (var note in into)
        {
            var (head, tail) = BeatSpan(note);
            if (Math.Abs(head - nowBeat) <= NearbyBeatWindowBeats ||
                Math.Abs(tail - nowBeat) <= NearbyBeatWindowBeats)
            {
                nearby = true;
                break;
            }
        }
        if (!nearby) return;
        into.RemoveAll(note =>
        {
            var (head, tail) = BeatSpan(note);
            return head - nowBeat > NearbyBeatWindowBeats && tail - nowBeat > NearbyBeatWindowBeats;
        });
    }

    /// <summary>note 的拍号区间。单点 note 两个端点相同。</summary>
    private static (double Head, double Tail) BeatSpan(PlaytestRuntimeNote note) =>
        note.IsHold
            ? (note.Note.Beat.Value, note.Note.EndBeat?.Value ?? note.Note.Beat.Value)
            : (note.Note.Beat.Value, note.Note.Beat.Value);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        using var clip = context.PushClip(new Rect(size));
        context.FillRectangle(BackgroundBrush, new Rect(size));
        var keyCount = session?.KeyCount ?? 4;
        var width = Math.Min(size.Width, playfieldWidth);
        var origin = (size.Width - width) / 2;
        var laneWidth = width / Math.Max(1, keyCount);
        renderState = vsmChart != null && session != null
            ? VsmEvaluator.Evaluate(vsmChart, currentMilliseconds)
            : null;
        if (renderState is { Freeze: > 0.5 })
        {
            if (!vsmFrozen)
            {
                vsmFrozen = true;
                vsmFrozenAtMs = currentMilliseconds;
            }
        }
        else vsmFrozen = false;
        var judgementY = renderState is { HasDriven: true } && double.IsFinite(renderState.Driven)
            ? renderState.Driven * size.Height
            : size.Height * judgementLinePosition;
        judgementY = Math.Clamp(judgementY, -size.Height, size.Height * 2);

        if (renderState != null)
        {
            var proxy = renderState.CombinedProxy;
            var clipRect = new Rect(
                Math.Clamp(proxy.ClipLeft, 0, 1) * size.Width,
                Math.Clamp(proxy.ClipTop, 0, 1) * size.Height,
                Math.Max(0.5, Math.Clamp(proxy.ClipRight - proxy.ClipLeft, 0, 1) * size.Width),
                Math.Max(0.5, Math.Clamp(proxy.ClipBottom - proxy.ClipTop, 0, 1) * size.Height));
            var glow = Math.Clamp(renderState.FxGlow, 0, 1.5);
            var alpha = Math.Clamp(proxy.Alpha, 0, 1);
            var transform = VsmTransform(proxy, size);
            if (glow > 0.03)
            {
                using (context.PushClip(clipRect))
                using (context.PushOpacity(alpha * Math.Clamp(glow * 0.9, 0, 0.9)))
                using (context.PushEffect(new BlurEffect { Radius = 2 + glow * 16 }, new Rect(size)))
                using (context.PushTransform(transform))
                    DrawField(context, size, keyCount, width, origin, laneWidth, judgementY);
            }
            using (context.PushClip(clipRect))
            using (context.PushOpacity(alpha))
            using (context.PushTransform(transform))
                DrawField(context, size, keyCount, width, origin, laneWidth, judgementY);
            DrawVsmScreenEffects(context, renderState, size);
            return;
        }
        DrawField(context, size, keyCount, width, origin, laneWidth, judgementY);
    }

    private void DrawField(DrawingContext context, Size size, int keyCount, double width, double origin,
        double laneWidth, double judgementY)
    {
        var pixelsPerBeat = WindowsPlaytestScrollVelocityPolicy.PixelsPerScrollBeat(scrollSpeed, baseBpm);
        for (var lane = 0; lane < keyCount; lane++)
        {
            context.FillRectangle(
                lane % 2 == 0 ? LaneABrush : LaneBBrush,
                new Rect(origin + lane * laneWidth, 0, laneWidth, size.Height));
        }
        if (session?.Document.IsVivid4Ksp == true)
            DrawVividBackgrounds(context, size.Height, origin, width, judgementY, pixelsPerBeat);
        DrawSlots(context, keyCount, origin, laneWidth, judgementY);
        DrawNotes(context, size.Height, origin, laneWidth, judgementY);
    }

    private static Matrix VsmTransform(VsmProxyValues proxy, Size size)
    {
        var cx = size.Width / 2;
        var cy = size.Height / 2;
        var m = Matrix.CreateTranslation(-cx, -cy);
        m *= Matrix.CreateScale(proxy.Scale * proxy.ScaleX, proxy.Scale * proxy.ScaleY);
        m *= Matrix.CreateRotation(proxy.RotationZ * Math.PI / 180d);
        if (Math.Abs(proxy.SkewX) > 1e-9) m *= Matrix.CreateSkew(proxy.SkewX * Math.PI / 180d, 0);
        m *= Matrix.CreateTranslation(cx + proxy.X, cy + proxy.Y);
        return m;
    }

    private double VsmNowScroll()
    {
        if (vsmScroll == null) return currentScrollPosition;
        return vsmScroll.PositionAtMs(vsmFrozen ? vsmFrozenAtMs : currentMilliseconds);
    }

    private double VsmStartScroll(PlaytestRuntimeNote note)
    {
        if (vsmScroll == null) return note.StartScrollPosition;
        return vsmStartByNote.TryGetValue(note, out var value) ? value : vsmScroll.PositionAtMs(note.StartMilliseconds);
    }

    private double VsmEndScroll(PlaytestRuntimeNote note)
    {
        if (vsmScroll == null) return note.EndScrollPosition;
        return vsmEndByNote.TryGetValue(note, out var value) ? value : vsmScroll.PositionAtMs(note.EndMilliseconds);
    }

    private double VsmLaneMultiplier(int lane)
    {
        var multiplier = renderState?.LaneScrollMultiplier(lane) ?? 1;
        var events = EventTrackEvents();
        if (events != null)
            multiplier *= VividEventEvaluator.LaneSpeedFactor(events, lane, EventPlayheadBeat());
        return multiplier;
    }

    /// <summary>事件轨道 events for the playtest document (null when none).</summary>
    private IReadOnlyList<VividEvent>? EventTrackEvents() =>
        session?.Document is { IsVivid4Ksp: true, Vivid: { Events.Count: > 0 } vivid } ? vivid.Events : null;

    /// <summary>Playhead beat of the playtest clock: event effects are evaluated live per frame.</summary>
    private double EventPlayheadBeat() =>
        session == null ? 0 : session.TimingMap.MillisecondsToBeat(currentMilliseconds).Value;

    /// <summary>
    /// MalodyV/vivid's 4KSP beat (horizontal jitter) formula, recovered from
    /// iqy.kre.GetDisplayXOffset in MalodyV's GameAssembly:
    ///   phase = currentBeat + 0.3;  t = phase mod 1 (positive);
    ///   off when t >= 0.7;  envelope = (t/0.3)^2 for t<0.3,
    ///   else 1 - ((t-0.3)/0.4)^2 (quadratic bump around the beat);
    ///   sign alternates with floor(phase / 1) (phase mod 2 < 1 ? +1 : -1);
    ///   X = sin((objectTime - phaseTime)/60 + PI/2) * beat * 0.01 * 11 * sign * envelope;
    /// phaseTime is the freeze timestamp while frozen, otherwise the visual time.
    /// Note the 0.01 * 11 scaling: the stored beat value is NOT in pixels, so
    /// a value of 80 moves a note at the judgement line by only ~8.8 px.
    /// </summary>
    private double VsmBeatJitterX(PlaytestRuntimeNote runtime)
    {
        var state = renderState;
        if (state == null || session == null) return 0;
        var value = state.BeatJitter;
        if (Math.Abs(value) < 1e-9) return 0;
        var currentBeat = session.TimingMap.MillisecondsToBeat(currentMilliseconds).Value;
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
        var phaseTime = vsmFrozen ? vsmFrozenAtMs : currentMilliseconds;
        var trig = Math.Sin((runtime.StartMilliseconds - phaseTime) / 60.0 + Math.PI / 2.0);
        return trig * value * 0.01 * 11.0 * sign * envelope;
    }

    private void ApplyVsmVertical(ref double headY, ref double tailY)
    {
        if (renderState == null || session == null) return;
        var beat = session.TimingMap.MillisecondsToBeat(currentMilliseconds).Value;
        var wave = renderState.Wave * Math.Sin(beat * Math.PI);
        headY += renderState.YOffset + wave;
        tailY += renderState.YOffset + wave;
    }

    /// <summary>Approximate screen-space post effects of vivid/stasis shader gimmicks.</summary>
    private void DrawVsmScreenEffects(DrawingContext context, VsmState state, Size size)
    {
        var rect = new Rect(size);
        var flash = Math.Clamp(state.WhiteFlash, 0, 1);
        if (flash > 0.01) context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(flash * 220), 255, 255, 255)), rect);
        var red = Math.Clamp(state.FxRed, 0, 1);
        if (red > 0.01) context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(red * 150), 255, 40, 40)), rect);
        var gray = Math.Clamp(state.Gray, 0, 1);
        if (gray > 0.01) context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(gray * 150), 128, 128, 128)), rect);
        var contrast = state.FxContrast;
        if (contrast > 1.05) context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(90, (contrast - 1) * 70), 255, 255, 255)), rect);
        else if (contrast < 0.95) context.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Min(140, (1 - contrast) * 130), 0, 0, 0)), rect);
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
        var noise = Math.Clamp(state.Static + state.Glitch * 0.4 + state.FxFilm * 0.25, 0, 1);
        if (noise > 0.01)
        {
            var random = new Random((int)Math.Floor(currentMilliseconds / 33));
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
            var random = new Random((int)Math.Floor(currentMilliseconds / 40) + 71);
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

    private void DrawSlots(
        DrawingContext context,
        int keyCount,
        double origin,
        double laneWidth,
        double judgementY)
    {
        var slotWidth = laneWidth * noteWidth;
        for (var lane = 0; lane < keyCount; lane++)
        {
            var active = lane < pressed.Length && pressed[lane];
            var fill = active ? SlotPressedFillBrush : SlotFillBrush;
            var pen = active ? SlotPressedPen : SlotPen;
            var center = new Point(origin + (lane + .5) * laneWidth, judgementY);
            if (style == WindowsPlaytestNoteStyle.Circle)
                context.DrawEllipse(fill, pen, center, slotWidth / 2, noteHeight / 2);
            else
            {
                var height = Math.Max(24, noteHeight * 1.35);
                context.DrawRectangle(
                    fill,
                    pen,
                    new Rect(center.X - slotWidth / 2, judgementY - height / 2, slotWidth, height),
                    6,
                    6);
            }
        }
    }

    private void DrawNotes(
        DrawingContext context,
        double height,
        double origin,
        double laneWidth,
        double judgementY)
    {
        var pixelsPerBeat =
            WindowsPlaytestScrollVelocityPolicy.PixelsPerScrollBeat(scrollSpeed, baseBpm);
        CollectVisible(height, visibleNotes);
        var state = renderState;
        // 事件轨道 (MDT-style real-time state): visibility / lane speed / note shake
        // are evaluated at the playtest playhead every frame, so crossing an event
        // changes the picture immediately (same rules as the editor timeline).
        var eventEvents = EventTrackEvents();
        var eventBeat = eventEvents == null ? 0 : EventPlayheadBeat();
        // 4KSP: long notes are painted first so bumpers stay above hold heads/tails.
        IEnumerable<PlaytestRuntimeNote> orderedNotes = session?.Document.IsVivid4Ksp == true
            ? visibleNotes.Where(n => n.IsHold).Concat(visibleNotes.Where(n => !n.IsHold))
            : visibleNotes;
        foreach (var note in orderedNotes)
        {
            if (eventEvents != null && VividEventEvaluator.IsNoteHidden(eventEvents, eventBeat, note.Lane)) continue;
            if (state is { HasDrawDistance: true } && state.DrawDistance > 0 && session != null)
            {
                var laneMult = VsmLaneMultiplier(note.Lane);
                var headY = judgementY - (VsmStartScroll(note) - VsmNowScroll()) * pixelsPerBeat * laneMult + state.YOffset;
                if (judgementY - headY > state.DrawDistance) continue;
            }
            var shakeX = eventEvents == null
                ? 0
                : VividEventEvaluator.ShakeOffsetPx(eventEvents, eventBeat, note.Lane, note.Note.Beat.Value);
            using var shakeScope = Math.Abs(shakeX) < 0.05
                ? default
                : context.PushTransform(Matrix.CreateTranslation(shakeX, 0));
            using (context.PushOpacity(state != null ? Math.Clamp(state.NoteAlpha, 0, 1) : 1))
                DrawNote(context, note, origin, laneWidth, judgementY, pixelsPerBeat);
        }
    }

    /// <summary>
    /// 快路径的时间窗（拍）。<b>它不是可见性判据</b>，只是让 99% 的帧不用碰区间树。
    /// </summary>
    /// <remarks>
    /// 前后不对称：往前 4.5~5 拍（慢速段和长条会把更远的 note 提前拉进屏幕），往回 2 拍
    /// （屏幕下方本来就只留半拍）。窗外的 note 由 <see cref="CollectFolded"/> 按坐标补，
    /// 所以这个窗给窄了不会漏画，只会多走一次树查询。
    /// </remarks>
    private (double Start, double End) VisibleTimeWindow(double viewportHeight)
    {
        var pixelsPerBeat =
            WindowsPlaytestScrollVelocityPolicy.PixelsPerScrollBeat(scrollSpeed, baseBpm);
        var screenBeats = pixelsPerBeat > 0 ? viewportHeight / pixelsPerBeat : 0;
        var forwardBeats = Math.Clamp(
            screenBeats * 1.2,
            MinimumForwardWindowBeats,
            MaximumForwardWindowBeats);
        var beat = session?.TimingMap.MillisecondsToBeat(currentMilliseconds) ?? BeatPosition.Zero;
        var bpm = session?.TimingMap.BpmAt(beat) ?? baseBpm;
        var millisecondsPerBeat = bpm > 0 && double.IsFinite(bpm) ? 60000d / bpm : 60000d / baseBpm;
        return (currentMilliseconds - BackwardWindowBeats * millisecondsPerBeat,
                currentMilliseconds + forwardBeats * millisecondsPerBeat);
    }

    /// <summary>
    /// note 在屏幕上的纵向占位是 [head, tail]；只要这个区间和屏幕窗口有交集就要画。
    /// 这样长条跨窗口的情况（头已经在屏幕上方、身体还挂在屏上）不用另开一套判断。
    /// </summary>
    private static bool IsSpanVisible(
        PlaytestRuntimeNote note,
        double minimumStart,
        double maximumStart)
    {
        var head = note.StartScrollPosition;
        var tail = note.IsHold ? note.EndScrollPosition : head;
        return Math.Max(head, tail) >= minimumStart && Math.Min(head, tail) <= maximumStart;
    }

    private void DrawNote(
        DrawingContext context,
        PlaytestRuntimeNote runtime,
        double origin,
        double laneWidth,
        double judgementY,
        double pixelsPerBeat)
    {
        if (runtime.Lane < 0 || session == null || runtime.Lane >= session.KeyCount) return;
        if (session.Document.IsVivid4Ksp)
        {
            DrawVividPlaytestNote(context, runtime, origin, laneWidth, judgementY, pixelsPerBeat);
            return;
        }
        var width = laneWidth * noteWidth;
        var laneMult = VsmLaneMultiplier(runtime.Lane);
        var x = origin + runtime.Lane * laneWidth + (laneWidth - width) / 2 + VsmBeatJitterX(runtime);
        var nowScroll = VsmNowScroll();
        var naturalHeadY = judgementY -
                           (VsmStartScroll(runtime) - nowScroll) * pixelsPerBeat * laneMult;
        var headY = runtime.IsHold && runtime.HeadJudged ? judgementY : naturalHeadY;
        var tailY = judgementY -
                    (VsmEndScroll(runtime) - nowScroll) * pixelsPerBeat * laneMult;
        ApplyVsmVertical(ref headY, ref tailY);
        using var noteRotation = renderState != null && Math.Abs(renderState.NoteRotation) > 0.01
            ? context.PushTransform(Matrix.CreateRotation(renderState.NoteRotation * Math.PI / 180d,
                new Point(x + width / 2, headY)))
            : default;
        var fill = runtime.Grade == PlaytestHitGrade.Miss
            ? MissFillBrush
            : runtime.IsHold ? HoldHeadFillBrush : NoteFillBrush;
        if (!runtime.IsHold)
        {
            DrawHead(context, new Rect(x, headY - noteHeight / 2, width, noteHeight), fill, NotePen);
            return;
        }

        var top = Math.Min(headY, tailY);
        var bottom = Math.Max(headY, tailY);
        var bodyWidth = Math.Max(
            6,
            width * (style == WindowsPlaytestNoteStyle.Circle ? .58 : .72));
        var body = new Rect(x + (width - bodyWidth) / 2, top, bodyWidth, Math.Max(1, bottom - top));
        var radius = style == WindowsPlaytestNoteStyle.Circle ? bodyWidth / 2 : 3;
        var bodyFill = runtime.Grade == PlaytestHitGrade.Miss
            ? MissFillBrush
            : runtime.Holding ? HoldActiveFillBrush : HoldFillBrush;
        context.DrawRectangle(
            bodyFill,
            runtime.Holding ? HoldActivePen : HoldBodyPen,
            body,
            radius,
            radius);
        if (!runtime.HeadJudged)
            DrawHead(
                context,
                new Rect(x, headY - noteHeight / 2, width, noteHeight),
                fill,
                HoldHeadPen);
    }

    private void DrawVividBackgrounds(DrawingContext context, double height, double origin, double width,
        double judgementY, double pixelsPerBeat)
    {
        if (session == null) return;
        foreach (var note in session.Document.Notes.Where(n => !n.IsDraft && n.VividBackground)
                     .OrderBy(n => VividNoteStyle.FromNote(n).Opacity))
        {
            var nodes = note.BgNodes is { Count: >= 2 }
                ? note.BgNodes.OrderBy(n => n.Beat).ToList()
                : new List<VividBgNode>();
            if (nodes.Count < 2) continue;
            var color = VividNoteVisuals.BackgroundColor(note.VividColor);
            var alpha = (byte)Math.Clamp(255 * Math.Clamp(note.VividOpacity, 5, 100) / 100.0, 0, 255);
            var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            double YAt(double beat)
            {
                var beatPosition = BeatPosition.FromDouble(beat);
                var scroll = vsmScroll != null
                    ? vsmScroll.PositionAtMs(session.TimingMap.BeatToMilliseconds(beatPosition))
                    : session.ScrollPositionAt(beatPosition);
                return judgementY - (scroll - VsmNowScroll()) * pixelsPerBeat + (renderState?.YOffset ?? 0);
            }
            for (var i = 0; i < nodes.Count - 1; i++)
            {
                var a = nodes[i];
                var b = nodes[i + 1];
                var ya = YAt(a.Beat);
                var yb = YAt(b.Beat);
                var al = origin + (a.X - a.Width / 2.0) * width;
                var ar = origin + (a.X + a.Width / 2.0) * width;
                var bl = origin + (b.X - b.Width / 2.0) * width;
                var br = origin + (b.X + b.Width / 2.0) * width;
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(al, ya), true);
                    g.LineTo(new Point(ar, ya));
                    AddVividPlaytestCurve(g, new Point(ar, ya), new Point(br, yb), a.CurveAfter, width);
                    g.LineTo(new Point(bl, yb));
                    AddVividPlaytestCurve(g, new Point(bl, yb), new Point(al, ya), a.CurveAfter, width);
                    g.EndFigure(true);
                }
                context.DrawGeometry(brush, null, geometry);
            }
        }
    }

    private static void AddVividPlaytestCurve(StreamGeometryContext ctx, Point from, Point to, int curve, double trackWidth)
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
        var mid = new Point((from.X + to.X) / 2 + bend, (from.Y + to.Y) / 2);
        ctx.QuadraticBezierTo(mid, to);
    }

    private void DrawVividPlaytestNote(DrawingContext context, PlaytestRuntimeNote runtime,
        double origin, double laneWidth, double judgementY, double pixelsPerBeat)
    {
        if (session == null) return;
        var style = VividNoteStyle.FromNote(runtime.Note);
        if (style.Kind is 10 or 30 or 31) return;
        var span = Math.Clamp(style.Width, 1, 4);
        var laneLeft = origin + runtime.Lane * laneWidth;
        var laneRight = origin + Math.Min(session.KeyCount, runtime.Lane + span) * laneWidth;
        var width = (laneRight - laneLeft) * Math.Max(0.82, noteWidth);
        if (span == 1 && session.Document.Vivid?.SubColumnPlacementEnabled == true &&
            runtime.Note.VividSubColumn is >= 0 and <= 3)
        {
            laneLeft = origin + (runtime.Lane + runtime.Note.VividSubColumn / 4.0) * laneWidth;
            laneRight = laneLeft + laneWidth / 4.0;
            width = (laneRight - laneLeft) * Math.Max(0.82, noteWidth);
        }
        if (session.Document.Vivid?.SubColumnPlacementEnabled == true &&
            session.Document.Vivid?.SubColumnStretchEnabled == true &&
            runtime.Note.VividSubWidth > 0)
        {
            var startSlot = Math.Clamp(runtime.Lane * 4 + (runtime.Note.VividSubColumn >= 0 ? runtime.Note.VividSubColumn : 1), 0, 15);
            var slots = Math.Clamp(runtime.Note.VividSubWidth, 1, 16 - startSlot);
            laneLeft = origin + startSlot * laneWidth / 4.0;
            laneRight = laneLeft + slots * laneWidth / 4.0;
            width = (laneRight - laneLeft) * Math.Max(0.82, noteWidth);
        }
        var laneMult = VsmLaneMultiplier(runtime.Lane);
        var x = laneLeft + (laneRight - laneLeft - width) / 2 + VsmBeatJitterX(runtime);
        var nowScroll = VsmNowScroll();
        var naturalHeadY = judgementY - (VsmStartScroll(runtime) - nowScroll) * pixelsPerBeat * laneMult;
        var headY = runtime.IsHold && runtime.HeadJudged ? judgementY : naturalHeadY;
        var tailY = judgementY - (VsmEndScroll(runtime) - nowScroll) * pixelsPerBeat * laneMult;
        ApplyVsmVertical(ref headY, ref tailY);
        var headRect = new Rect(x, headY - noteHeight / 2, width, noteHeight);
        using var noteRotation = renderState != null && Math.Abs(renderState.NoteRotation) > 0.01
            ? context.PushTransform(Matrix.CreateRotation(renderState.NoteRotation * Math.PI / 180d, headRect.Center))
            : default;
        var missed = runtime.Grade == PlaytestHitGrade.Miss;
        var custom = VividNoteVisuals.ParseColor(style.Color);
        Color fillColor;
        Color borderColor = Color.Parse("#F1F1FF");
        if (missed) fillColor = Color.Parse("#665A6063");
        else if (style.Kind == 9)
        {
            var orange = custom ?? Color.Parse("#FF9A2E");
            var glow = VividNoteVisuals.Lighten(orange, 0.25);
            for (var layer = 3; layer >= 1; layer--)
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(35 + (3 - layer) * 30), orange.R, orange.G, orange.B)),
                    null, headRect.Inflate(layer * 4), 4, 4);
            fillColor = glow;
            borderColor = VividNoteVisuals.Lighten(orange, 0.6);
        }
        else if (style.Kind is 2 or 11)
        {
            if (style.Mine) fillColor = Color.Parse("#171010");
            else if (style.Kind == 11)
                fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.16)
                    : VividNoteVisuals.BumperColor(2, Math.Clamp(runtime.Lane, 0, 2));
            else fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.18)
                    : VividNoteVisuals.HoldColor(runtime.Lane, 1);
            borderColor = style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#F1F1FF");
        }
        else if (style.Mine)
        {
            fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.12) : Color.Parse("#080808");
            borderColor = Color.Parse("#FF1F2B");
        }
        else if (style.Kind is 1 or 12)
        {
            fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.Kind == 12
                    ? VividNoteVisuals.BumperColor(2, runtime.Lane < 2 ? 0 : 2)
                    : VividNoteVisuals.BumperColor(2, Math.Clamp(runtime.Lane, 0, 2));
            borderColor = Color.Parse("#EDEDFF");
        }
        else if (style.Kind == 13)
        {
            var direction = style.Direction switch
            {
                0 => Color.Parse("#6AA9FF"), 1 => Color.Parse("#FF7A88"),
                2 => Color.Parse("#8FE3A8"), _ => Color.Parse("#C49CFF")
            };
            fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.FlickGlobalColor ? direction : Color.Parse("#F3F4F8");
            borderColor = VividNoteVisuals.Darker(fillColor, 0.3);
        }
        else
        {
            fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.SideColor ? VividNoteVisuals.HoldColor(runtime.Lane, 1) : Color.Parse("#F3F4F8");
            borderColor = VividNoteVisuals.Darker(fillColor, 0.3);
        }
        var fill = new SolidColorBrush(fillColor);
        var pen = new Pen(new SolidColorBrush(borderColor), style.Mine || style.Kind == 9 ? 2.2 : 1.5);
        if (runtime.IsHold)
        {
            var top = Math.Min(headY, tailY);
            var bottom = Math.Max(headY, tailY);
            var body = new Rect(x + width * 0.14, top, width * 0.72, Math.Max(1, bottom - top));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, fillColor.R, fillColor.G, fillColor.B)), pen, body, 2, 2);
            if (style.Kind == 11 && !missed)
            {
                using (context.PushClip(body))
                {
                    var stripe = new Pen(new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), 1.5);
                    for (var sx = body.Left - body.Height; sx < body.Right + body.Height; sx += 10)
                        context.DrawLine(stripe, new Point(sx, body.Bottom), new Point(sx + body.Height, body.Top));
                }
            }
            if (style.Strict)
            {
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), body.Deflate(2.5), 2, 2);
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), headRect.Deflate(2.5), 2, 2);
            }
            if (!runtime.HeadJudged)
            {
                context.DrawRectangle(fill, pen, headRect, 3, 3);
                if (style.Strict)
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), headRect.Deflate(3), 2, 2);
            }
            return;
        }
        context.DrawRectangle(fill, pen, headRect, 3, 3);
        if (style.Kind is 1 or 12 && !style.Mine && !missed)
        {
            using (context.PushClip(headRect))
            {
                var stripe = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.5);
                for (var sx = headRect.Left - headRect.Height; sx < headRect.Right + headRect.Height; sx += 10)
                    context.DrawLine(stripe, new Point(sx, headRect.Bottom), new Point(sx + headRect.Height, headRect.Top));
            }
        }
        if (style.Kind == 13)
        {
            var arrowColor = fillColor.R * 0.299 + fillColor.G * 0.587 + fillColor.B * 0.114 > 175
                ? Color.Parse("#3D4654") : Colors.White;
            var arrowPen = new Pen(new SolidColorBrush(arrowColor), 2);
            var cx = headRect.Center.X;
            var cy = headRect.Center.Y;
            Point a, b, c;
            switch (style.Direction)
            {
                case 0: a = new Point(cx + 3, cy - 5); b = new Point(cx - 4, cy); c = new Point(cx + 3, cy + 5); break;
                case 1: a = new Point(cx - 3, cy - 5); b = new Point(cx + 4, cy); c = new Point(cx - 3, cy + 5); break;
                case 2: a = new Point(cx - 5, cy + 3); b = new Point(cx, cy - 4); c = new Point(cx + 5, cy + 3); break;
                default: a = new Point(cx - 5, cy - 3); b = new Point(cx, cy + 4); c = new Point(cx + 5, cy - 3); break;
            }
            context.DrawLine(arrowPen, a, b);
            context.DrawLine(arrowPen, b, c);
        }
        if (style.Kind == 9 && style.ShowExLabel && noteWidth > 0)
        {
            var label = new FormattedText("EX", System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold),
                Math.Max(8, noteHeight * 0.42), new SolidColorBrush(Color.Parse("#FFF9EC")));
            context.DrawText(label, new Point(headRect.Center.X - label.Width / 2, headRect.Center.Y - label.Height / 2));
        }
        if (style.Strict)
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), headRect.Deflate(3), 2, 2);
        if (style.Kind is 2 or 11 && runtime.HeadJudged && runtime.IsHold)
        {
            // Held head stays visible at the judgement line.
            context.DrawRectangle(fill, pen, new Rect(x, judgementY - noteHeight / 2, width, noteHeight), 3, 3);
        }
    }

    private void DrawHead(DrawingContext context, Rect rect, IBrush fill, Pen pen)
    {
        if (style == WindowsPlaytestNoteStyle.Circle)
            context.DrawEllipse(
                fill,
                pen,
                new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                rect.Width / 2,
                rect.Height / 2);
        else
            context.DrawRectangle(fill, pen, rect, 4, 4);
    }

    /// <summary>
    /// 按<b>时间</b>二分。数组必须是时间序（<see cref="SetSession"/> 里排的），
    /// 不能按滚动坐标——坐标非单调，二分在那种数组上返回的区间是随机的。
    /// </summary>
    private static int LowerBoundStart(
        IReadOnlyList<PlaytestRuntimeNote> source,
        double milliseconds)
    {
        var low = 0;
        var high = source.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (source[middle].StartMilliseconds < milliseconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    /// <summary>
    /// 补「时间窗之外、但滚动坐标落在屏幕窗口里」的 note。
    /// </summary>
    /// <remarks>
    /// <para>四种情况会落到这里：长条从窗口外伸进来、负速段把后面的谱面倒着送到屏上、
    /// <c>jump</c> 把远处的 note 折进来（震颤 / 帧定格）、以及谱面预览（把 +100 拍的整段谱折进屏内）。</para>
    /// <para>树按「两个端点的较小值」排序建平衡 BST，节点存子树里端点较大值的最大值，剪枝靠这两条：
    /// 子树最小端点都超过屏幕上界 → 整棵在屏上方，砍；子树最大端点都不够屏幕下界 → 整棵在屏下方，砍。
    /// 命中条件是区间相交（头的坐标 ≤ 上界 且 尾的坐标 ≥ 下界），单点 note 两个端点相同、自然退化成一个点查询。</para>
    /// <para>只在时间窗外的 note 才收：窗内的已经由主循环按时间二分扫过了，
    /// 不区分的话长条会被收两遍（表现是半透明条子叠色变深、可见数虚高）。</para>
    /// </remarks>
    private static void CollectFolded(
        PositionIntervalNode? node,
        double minimumStart,
        double maximumStart,
        double windowStart,
        double windowEnd,
        List<PlaytestRuntimeNote> into,
        ref int visited)
    {
        if (node == null || node.SubtreeMaximumEnd < minimumStart) return;
        if (node.Left is { } left && left.SubtreeMaximumEnd >= minimumStart)
            CollectFolded(left, minimumStart, maximumStart, windowStart, windowEnd, into, ref visited);
        visited++;
        var note = node.Note;
        if (!note.Completed &&
            IsSpanVisible(note, minimumStart, maximumStart) &&
            (note.StartMilliseconds < windowStart || note.StartMilliseconds > windowEnd))
            into.Add(note);
        if (node.Right is { } right && right.SubtreeMinimumStart <= maximumStart)
            CollectFolded(right, minimumStart, maximumStart, windowStart, windowEnd, into, ref visited);
    }

    private static PositionIntervalNode? BuildPositionIntervals(
        IReadOnlyList<PlaytestRuntimeNote> source,
        int start,
        int end)
    {
        if (start >= end) return null;
        var middle = start + (end - start) / 2;
        return new PositionIntervalNode(
            source[middle],
            BuildPositionIntervals(source, start, middle),
            BuildPositionIntervals(source, middle + 1, end));
    }

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));

    private sealed class PositionIntervalNode
    {
        public PositionIntervalNode(
            PlaytestRuntimeNote note,
            PositionIntervalNode? left,
            PositionIntervalNode? right)
        {
            Note = note;
            Left = left;
            Right = right;
            var minimum = Math.Min(note.StartScrollPosition, note.EndScrollPosition);
            var maximum = Math.Max(note.StartScrollPosition, note.EndScrollPosition);
            SubtreeMinimumStart = Math.Min(
                minimum,
                Math.Min(
                    left?.SubtreeMinimumStart ?? double.PositiveInfinity,
                    right?.SubtreeMinimumStart ?? double.PositiveInfinity));
            SubtreeMaximumEnd = Math.Max(
                maximum,
                Math.Max(
                    left?.SubtreeMaximumEnd ?? double.NegativeInfinity,
                    right?.SubtreeMaximumEnd ?? double.NegativeInfinity));
        }

        public PlaytestRuntimeNote Note { get; }
        public PositionIntervalNode? Left { get; }
        public PositionIntervalNode? Right { get; }
        public double SubtreeMinimumStart { get; }
        public double SubtreeMaximumEnd { get; }
    }
}
