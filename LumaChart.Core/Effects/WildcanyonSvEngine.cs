using LumaChart.Core.Models;

namespace LumaChart.Core.Effects;

/// <summary>A jump pattern point (port of Scroll Studio's points table).</summary>
public sealed record WildcanyonJumpPoint(double T, double V, double? Hs = null);

/// <summary>
/// Working target for the wildcanyonSV engine: a beat range, a mutable Timing list
/// (TimingEvent rows, same model the editor uses) and lookup helpers. The maths are
/// ported from the MalodyV Scroll Studio v1.4 Lua plugin (Scroll.lua) — curves write
/// absolute scroll rows, jump rows carry milliseconds, HS rows hold a speed channel.
/// </summary>
public sealed class WildcanyonTarget
{
    public const double Tolerance = 1e-6;
    public double A { get; }
    public double B { get; }
    public List<TimingEvent> Timing { get; }
    public Func<double, double> BpmAt { get; }
    public IReadOnlyList<double> NoteHeads { get; }
    public bool UsedJump { get; private set; }
    public bool UsedHs { get; private set; }
    public string? Message { get; set; }
    public bool Failed { get; set; }

    public WildcanyonTarget(double a, double b, List<TimingEvent> timing, Func<double, double> bpmAt,
        IReadOnlyList<double>? noteHeads = null)
    {
        A = Math.Max(0, a);
        B = Math.Max(A + 1e-9, b);
        Timing = timing ?? throw new ArgumentNullException(nameof(timing));
        BpmAt = bpmAt ?? throw new ArgumentNullException(nameof(bpmAt));
        NoteHeads = noteHeads ?? [];
    }

    public static bool Near(double x, double y) => Math.Abs(x - y) <= 1e-5;

    public static BeatPosition BeatPos(double beat) => BeatPosition.FromDouble(Math.Max(0, beat));

    private static double BeatOf(TimingEvent t) => t.Beat.Value;

    /// <summary>getScrollAtOrBefore: last scroll value at or before pos (default 1).</summary>
    public double ScrollAtOrBefore(double pos)
    {
        double value = 1, best = double.NegativeInfinity;
        foreach (var t in Timing)
        {
            if (t.Effect != TimingEffectKind.Scroll) continue;
            var beat = BeatOf(t);
            if (beat <= pos + 1e-9 && beat > best + 1e-12) { best = beat; value = t.EffectValue; }
        }
        return value;
    }

    /// <summary>getCurveBase: nearest non-zero scroll value around the range.</summary>
    public double CurveBase()
    {
        var v = ScrollAtOrBefore(A);
        if (Math.Abs(v) > 1e-7) return v;
        double? futureBeat = null, pastBeat = null;
        double futureValue = 0, pastValue = 0;
        foreach (var t in Timing)
        {
            if (t.Effect != TimingEffectKind.Scroll || Math.Abs(t.EffectValue) <= 1e-7) continue;
            var beat = BeatOf(t);
            if (beat >= A - 1e-9 && beat < B - 1e-9)
            {
                if (futureBeat == null || beat < futureBeat) { futureBeat = beat; futureValue = t.EffectValue; }
            }
            else if (beat < A - 1e-9)
            {
                if (pastBeat == null || beat > pastBeat) { pastBeat = beat; pastValue = t.EffectValue; }
            }
        }
        if (futureBeat != null) return futureValue;
        if (pastBeat != null) return pastValue;
        return 1.0;
    }

    public sealed class ScrollSnapshot
    {
        public double Start;
        public double Finish;
        public double Entry;
        public double EndValue;
        public double SafeBase;
        public List<(double Beat, double Value)> Events = [];
    }

    public ScrollSnapshot Snapshot()
    {
        var snap = new ScrollSnapshot
        {
            Start = A, Finish = B, Entry = ScrollAtOrBefore(A), EndValue = ScrollAtOrBefore(B),
            SafeBase = CurveBase()
        };
        foreach (var t in Timing)
        {
            if (t.Effect != TimingEffectKind.Scroll) continue;
            var beat = BeatOf(t);
            if (beat >= A - 1e-9 && beat < B - 1e-9) snap.Events.Add((beat, t.EffectValue));
        }
        snap.Events.Sort((x, y) => x.Beat.CompareTo(y.Beat));
        return snap;
    }

    public static double UnderlyingAt(ScrollSnapshot snap, double pos)
    {
        var value = snap.Entry;
        foreach (var e in snap.Events)
        {
            if (e.Beat <= pos + 1e-9) value = e.Value; else break;
        }
        if (Near(pos, snap.Finish)) value = snap.EndValue;
        if (Math.Abs(value) <= 1e-7) value = snap.SafeBase;
        return value;
    }

    public static double IntegrateUnderlying(ScrollSnapshot snap, double a, double b)
    {
        if (b - a <= 1e-12) return 0;
        var cursor = a;
        var value = UnderlyingAt(snap, a);
        var total = 0.0;
        foreach (var e in snap.Events)
        {
            if (e.Beat > a + 1e-9 && e.Beat < b - 1e-9)
            {
                total += value * (e.Beat - cursor);
                cursor = e.Beat;
                value = e.Value;
            }
        }
        total += value * (b - cursor);
        return total;
    }

    public void DeleteScrollOpen(double a, double b) =>
        Timing.RemoveAll(t => t.Effect == TimingEffectKind.Scroll &&
                              BeatOf(t) >= a - 1e-9 && BeatOf(t) < b - 1e-9);

    public int DeleteEffectsOpen(double a, double b, IReadOnlySet<TimingEffectKind> kinds)
    {
        var removed = Timing.RemoveAll(t => t.Effect is { } k && kinds.Contains(k) &&
                                            BeatOf(t) >= a - 1e-9 && BeatOf(t) < b - 1e-9);
        if (kinds.Contains(TimingEffectKind.Jump)) UsedJump |= removed > 0;
        if (kinds.Contains(TimingEffectKind.HS)) UsedHs |= removed > 0;
        return removed;
    }

    public void SetScroll(double pos, double value)
    {
        Timing.RemoveAll(t => t.Effect == TimingEffectKind.Scroll && Near(BeatOf(t), pos));
        if (!double.IsFinite(value)) return;
        Timing.Add(new TimingEvent
        {
            Beat = BeatPos(pos), Bpm = null, Effect = TimingEffectKind.Scroll, EffectValue = value
        });
    }

    public void SetJumpCombined(double pos, double addValue)
    {
        UsedJump = true;
        double old = 0;
        foreach (var t in Timing)
            if (t.Effect == TimingEffectKind.Jump && Near(BeatOf(t), pos)) old += t.EffectValue;
        Timing.RemoveAll(t => t.Effect == TimingEffectKind.Jump && Near(BeatOf(t), pos));
        Timing.Add(new TimingEvent
        {
            Beat = BeatPos(pos), Bpm = null, Effect = TimingEffectKind.Jump, EffectValue = old + addValue
        });
    }

    public void SetHs(double pos, double value)
    {
        UsedHs = true;
        Timing.RemoveAll(t => t.Effect == TimingEffectKind.HS && Near(BeatOf(t), pos));
        Timing.Add(new TimingEvent
        {
            Beat = BeatPos(pos), Bpm = null, Effect = TimingEffectKind.HS, EffectValue = value
        });
    }

    /// <summary>closeScrollInsideRange: restore scroll just inside the range (b - 1/262144).</summary>
    public void CloseScrollInsideRange(double a, double b, double value)
    {
        var p = b - 1.0 / 262144.0;
        if (p < a - 1e-9) p = a;
        SetScroll(p, value);
    }

    public double Bpm(double beat) => Math.Abs(BpmAt(beat)) < 1e-6 ? 120 : BpmAt(beat);
}

/// <summary>
/// C# port of MalodyV Scroll Studio v1.4 (Scroll.lua). Every generator mutates the
/// <see cref="WildcanyonTarget"/> Timing list in place and sets <see cref="WildcanyonTarget.Message"/>.
/// </summary>
public static class WildcanyonSvEngine
{
    private static readonly double[] VScanValues = [1.50, 1.35, 1.20, 1.05, 0.90, 0.75, 0.60, 0.70, 0.80, 0.90, 1.00, 1.10, 1.20, 1.30, 1.40, 1.50];
    private static readonly double[] LadderValues = [2.00, 1.75, 1.50, 1.25, 1.00, 0.75, 0.50, 0.25, 0.01];
    private static readonly double[] BurstValues = [4.00, 0.01, 2.00, 0.01, 1.75, 0.25, 1.50, 0.50];
    private static readonly double[] TriangleStairValues =
        [0.2, 0.4, 0.6, 0.8, 1.0, 1.2, 1.4, 1.4, 1.2, 1.0, 0.8, 0.6, 0.4, 0.2, 0.05];

    public static readonly IReadOnlyDictionary<int, (string Name, WildcanyonJumpPoint[] Points)> JumpPatterns =
        new Dictionary<int, (string, WildcanyonJumpPoint[])>
        {
            [7] = ("冲击回弹", [new(0, 1), new(0.08, -1.65), new(0.23, 0.65)]),
            [8] = ("三连震", [new(0, 1), new(0.12, -2), new(0.24, 2), new(0.38, -1)]),
            [9] = ("渐弱震荡", [new(0, 1), new(0.12, -1.7), new(0.27, 1.25), new(0.47, -0.8), new(0.72, 0.25)]),
            [10] = ("门式瞬移", [new(0, 1), new(0.48, -1)]),
            [11] = ("双向踢", [new(0, -1), new(0.12, 1), new(0.50, 1), new(0.62, -1)]),
            [12] = ("扩张漩涡", [new(0, 0.35), new(0.12, -0.85), new(0.28, 1.4), new(0.50, -1.9), new(0.78, 1.0)]),
            [13] = ("回声拖影", [new(0, -1), new(0.16, 0.55), new(0.38, 0.30), new(0.68, 0.15)]),
            [14] = ("HS冲击闪", [new(0, 1, 1), new(0.10, -1.55, -1), new(0.24, 0.55, 1)])
        };

    private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    private static double Smoother(double t) => t * t * t * (t * (t * 6 - 15) + 10);

    private static int AutoSamples(double a, double b, double density)
    {
        var length = Math.Max(0.01, b - a);
        var n = (int)Math.Floor(length * density + 0.5);
        return Math.Clamp(n, 32, 320);
    }

    private static double CyclesByBeat(double a, double b, double cycle)
    {
        var c = Math.Abs(cycle);
        if (c < 0.0001) return 1;
        return Math.Max(0.0001, b - a) / c;
    }

    private static List<double> MakeValues(int n, Func<double, double> fn)
    {
        var values = new List<double>(n);
        for (var i = 0; i < n; i++) values.Add(fn(n > 1 ? (double)i / (n - 1) : 0));
        return values;
    }

    private static void ApplyCurve(WildcanyonTarget t, double a, double b, IReadOnlyList<double> values)
    {
        var n = values.Count;
        if (n < 1) return;
        var duration = b - a;
        t.DeleteScrollOpen(a, b);
        double? last = null;
        for (var i = 0; i < n; i++)
        {
            var pos = a + duration * i / n;
            if (last != null && WildcanyonTarget.Near(last.Value, pos)) continue;
            if (!double.IsFinite(values[i])) continue;
            t.SetScroll(pos, values[i]);
            last = pos;
        }
    }

    // ------------------------------------------------------------------ curves
    public static void Smooth(WildcanyonTarget t, double minV, double maxV, bool reverse, double density)
    {
        density = Math.Floor(Clamp(density, 8, 128));
        var n = AutoSamples(t.A, t.B, density);
        ApplyCurve(t, t.A, t.B, MakeValues(n, i =>
        {
            var q = Smoother(i);
            if (reverse) q = 1 - q;
            return minV + (maxV - minV) * q;
        }));
        t.Message = "平滑" + (reverse ? "减速" : "加速") + "完成";
    }

    public static void Wave(WildcanyonTarget t, double minV, double maxV, double cycleBeat, double density, double harmonic = 0)
    {
        density = Math.Floor(Clamp(density, 8, 160));
        var n = AutoSamples(t.A, t.B, density);
        var cycles = CyclesByBeat(t.A, t.B, cycleBeat);
        var center = (minV + maxV) / 2;
        var amp = (maxV - minV) / 2;
        ApplyCurve(t, t.A, t.B, MakeValues(n, i =>
        {
            var phase = 2 * Math.PI * cycles * i;
            var s = Math.Sin(phase);
            if (harmonic != 0) s = (s + harmonic * Math.Sin(phase * 2)) / (1 + Math.Abs(harmonic));
            return center + amp * s;
        }));
        t.Message = "波形完成";
    }

    public static void Elastic(WildcanyonTarget t, double minV, double maxV, double cycleBeat, double density)
    {
        density = Math.Floor(Clamp(density, 8, 180));
        var n = AutoSamples(t.A, t.B, density);
        var cycles = CyclesByBeat(t.A, t.B, cycleBeat);
        var center = (minV + maxV) / 2;
        var amp = (maxV - minV) / 2;
        ApplyCurve(t, t.A, t.B, MakeValues(n, i =>
        {
            var env = 1 - Smoother(i);
            return center + amp * env * Math.Sin(2 * Math.PI * cycles * i);
        }));
        t.Message = "弹簧完成";
    }

    public static void Impact(WildcanyonTarget t, double minV, double maxV, double cycleBeat, double density, bool inverse)
    {
        density = Math.Floor(Clamp(density, 8, 180));
        var n = AutoSamples(t.A, t.B, density);
        var cycles = CyclesByBeat(t.A, t.B, cycleBeat);
        var center = (minV + maxV) / 2;
        ApplyCurve(t, t.A, t.B, MakeValues(n, i =>
        {
            var p = (i * cycles) % 1;
            double v;
            if (p < 0.5)
            {
                var q = Smoother(p * 2);
                v = center + (minV - center) * q;
            }
            else
            {
                var q = Smoother((p - 0.5) * 2);
                v = minV + (maxV - minV) * q;
            }
            return inverse ? minV + maxV - v : v;
        }));
        t.Message = "冲击完成";
    }

    public static void Trig(WildcanyonTarget t, string funcName, string mode, double minV, double maxV,
        double cycleBeat, double density, double phaseDeg)
    {
        density = Math.Floor(Clamp(density, 8, 180));
        var n = AutoSamples(t.A, t.B, density);
        var cycles = CyclesByBeat(t.A, t.B, cycleBeat);
        ApplyCurve(t, t.A, t.B, MakeValues(n, i =>
        {
            var p = (i * cycles) % 1;
            var q = Trig01(funcName, mode, p, phaseDeg);
            return minV + (maxV - minV) * q;
        }));
        t.Message = "三角曲线完成";
    }

    private static double Trig01(string funcName, string mode, double p, double phaseDeg)
    {
        funcName = (funcName ?? "sin").Trim().ToLowerInvariant();
        mode = (mode ?? "accel").Trim().ToLowerInvariant();
        var phase = phaseDeg * Math.PI / 180;
        if (mode == "wave")
        {
            var theta = 2 * Math.PI * p + phase;
            double y;
            if (funcName == "cos") y = Math.Cos(theta);
            else if (funcName == "tan") y = Math.Tan(0.9 * Math.Sin(theta)) / Math.Tan(0.9);
            else y = Math.Sin(theta);
            return (y + 1) / 2;
        }
        double q;
        if (funcName == "cos") q = 1 - Math.Cos(Math.PI * 0.5 * p);
        else if (funcName == "tan")
        {
            var x = -Math.PI / 4 + Math.PI / 2 * p;
            q = (Math.Tan(x) + 1) / 2;
        }
        else q = Math.Sin(Math.PI * 0.5 * p);
        if (mode == "decel") q = 1 - q;
        return Clamp(q, 0, 1);
    }

    // ------------------------------------------------------------------ stutter / freeze
    public static void StutterOverlay(WildcanyonTarget t, double cycleBeat, double holdRatio, double minSpeed, double maxSpeed) =>
        DynamicStutter(t, cycleBeat, (_, _) => holdRatio, minSpeed, maxSpeed, "等距卡顿完成");

    public static void DynamicStutter(WildcanyonTarget t, double cycleBeat, Func<int, int, double> holdFn,
        double minSpeed, double maxSpeed, string label = "卡顿完成")
    {
        minSpeed = double.IsNaN(minSpeed) ? 0 : minSpeed;
        maxSpeed = double.IsNaN(maxSpeed) ? 1 : maxSpeed;
        if (Math.Abs(cycleBeat) < 0.0001) cycleBeat = 0.5;
        var snap = t.Snapshot();
        var cycles = new List<(double Start, double Finish)>();
        var cursor = t.A;
        var guard = 0;
        while (cursor < t.B - 1e-9 && guard++ < 2048)
        {
            var cycleEnd = Math.Min(cursor + cycleBeat, t.B);
            if (WildcanyonTarget.Near(cycleEnd, cursor)) break;
            cycles.Add((cursor, cycleEnd));
            cursor = cycleEnd;
        }
        var total = cycles.Count;
        var jumps = 0;
        var skipped = 0;
        t.DeleteScrollOpen(t.A, t.B);
        for (var ci = 0; ci < total; ci++)
        {
            var (start, finish) = cycles[ci];
            var hold = Clamp(holdFn(ci + 1, total), 0.01, 0.95);
            var span = finish - start;
            var holdStart = start + span * (1 - hold);
            if (ci == 0) t.SetScroll(start, maxSpeed);
            t.SetScroll(holdStart, minSpeed);
            var original = WildcanyonTarget.IntegrateUnderlying(snap, start, finish);
            var actual = maxSpeed * (holdStart - start) + minSpeed * (finish - holdStart);
            var deficit = original - actual;
            double endScroll;
            if (finish < t.B - 1e-9)
            {
                endScroll = maxSpeed;
                t.SetScroll(finish, endScroll);
            }
            else endScroll = WildcanyonTarget.UnderlyingAt(snap, finish);
            if (Math.Abs(deficit) > 1e-7)
            {
                var bpm = t.Bpm(finish);
                if (Math.Abs(endScroll) > 1e-6 && Math.Abs(bpm) > 1e-6)
                {
                    t.SetJumpCombined(finish, deficit * 60000 / (endScroll * bpm));
                    jumps++;
                }
                else skipped++;
            }
        }
        t.CloseScrollInsideRange(t.A, t.B, WildcanyonTarget.UnderlyingAt(snap, t.B));
        t.Message = $"{label}｜{total}周期｜{jumps}次距离补偿" +
                    (skipped > 0 ? $"｜{skipped}次因终点scroll=0无法jump" : "");
    }

    public static void FreezeEffect(WildcanyonTarget t, double holdRatio, double minSpeed, double maxSpeed)
    {
        var cycle = t.B - t.A;
        DynamicStutter(t, cycle, (_, _) => holdRatio, minSpeed, maxSpeed, "冻结完成");
    }

    public static void RhythmSlice(WildcanyonTarget t, double cycleBeat, double holdRatio)
    {
        DynamicStutter(t, cycleBeat, (i, _) => i % 2 == 0 ? holdRatio : 0.01, 0, 1, "节奏切片完成");
    }

    public static void AlternatingStutter(WildcanyonTarget t, double cycleBeat, double holdA, double holdB)
    {
        DynamicStutter(t, cycleBeat, (i, _) => i % 2 == 1 ? holdA : holdB, 0, 1, "交替卡顿完成");
    }

    public static void CrescendoStutter(WildcanyonTarget t, double cycleBeat, double startHold, double endHold)
    {
        DynamicStutter(t, cycleBeat, (i, total) =>
        {
            if (total <= 1) return endHold;
            var p = (double)(i - 1) / (total - 1);
            return startHold + (endHold - startHold) * Smoother(p);
        }, 0, 1, "渐强卡顿完成");
    }

    // ------------------------------------------------------------------ jump-only / note triggers
    public static void JumpBlink(WildcanyonTarget t, double cycleBeat, double jumpMs, double returnRatio, double direction)
    {
        returnRatio = Clamp(returnRatio <= 0 ? 0.18 : returnRatio, 0.01, 0.95);
        jumpMs = Math.Abs(jumpMs);
        var cursor = t.A;
        var count = 0;
        while (cursor < t.B - 1e-9 && count++ < 1024)
        {
            var cycleEnd = Math.Min(cursor + cycleBeat, t.B);
            if (WildcanyonTarget.Near(cycleEnd, cursor)) break;
            var span = cycleEnd - cursor;
            var backAt = cursor + span * returnRatio;
            t.SetJumpCombined(cursor, jumpMs * direction);
            if (backAt <= t.B + 1e-9) t.SetJumpCombined(backAt, -jumpMs * direction);
            cursor = cycleEnd;
        }
        t.Message = $"jump视觉效果完成｜{count}组";
    }

    private static void ApplyJumpSequenceAt(WildcanyonTarget t, double startBeat, double groupBeat, double jumpMs,
        IReadOnlyList<WildcanyonJumpPoint> points, double? hsValue, double? endBeat)
    {
        foreach (var pt in points)
        {
            var pos = startBeat + groupBeat * Clamp(pt.T, 0, 0.999999);
            if (endBeat.HasValue && pos >= endBeat.Value - 1e-9) continue;
            var delta = jumpMs * pt.V;
            if (Math.Abs(delta) > 1e-6) t.SetJumpCombined(pos, delta);
            if (hsValue.HasValue && pt.Hs.HasValue) t.SetHs(pos, hsValue.Value * pt.Hs.Value);
        }
    }

    public static void JumpSequenceRange(WildcanyonTarget t, double cycleBeat, double jumpMs,
        IReadOnlyList<WildcanyonJumpPoint> points, double? hsValue)
    {
        var cursor = t.A;
        var groups = 0;
        while (cursor < t.B - 1e-9 && groups < 2048)
        {
            ApplyJumpSequenceAt(t, cursor, cycleBeat, jumpMs, points, hsValue, t.B);
            groups++;
            var next = cursor + cycleBeat;
            if (WildcanyonTarget.Near(next, cursor)) break;
            cursor = next;
        }
        t.Message = $"Jump序列完成｜{groups}组";
    }

    public static void JumpPatternRange(WildcanyonTarget t, int index, double cycleBeat, double jumpMs, double hsValue)
    {
        if (!JumpPatterns.TryGetValue(index, out var p)) return;
        JumpSequenceRange(t, cycleBeat, jumpMs, p.Points, hsValue);
        t.Message = $"Jump视觉效果完成｜{p.Name}";
    }

    public static void JumpPatternOnNotes(WildcanyonTarget t, int index, double groupBeat, double jumpMs, double hsValue)
    {
        if (!JumpPatterns.TryGetValue(index, out var p)) return;
        if (t.NoteHeads.Count == 0)
        {
            t.Failed = true;
            t.Message = "请先选择至少一个音符";
            return;
        }
        foreach (var head in t.NoteHeads)
            ApplyJumpSequenceAt(t, head, groupBeat, jumpMs, p.Points, hsValue, null);
        t.Message = $"选中音符触发完成｜{t.NoteHeads.Count}组｜{p.Name}";
    }

    public static void HeartPulse(WildcanyonTarget t, double peak, double fastRatio)
    {
        var list = t.NoteHeads.Where(b => b >= t.A - 1e-9 && b <= t.B + 1e-9).ToList();
        if (list.Count < 1)
        {
            t.Failed = true;
            t.Message = "心跳脉冲：请先选中至少一个音符";
            return;
        }
        var p = peak;
        if (double.IsNaN(p) || p <= 1.05) p = 2;
        if (p > 8) p = 8;
        var fast = fastRatio;
        if (double.IsNaN(fast) || fast <= 0.05) fast = 0.4;
        if (fast > 0.9) fast = 0.9;
        if (p * fast >= 0.98) fast = 0.98 / p;
        var settle = (1 - p * fast) / (1 - fast);
        var pts = list.ToList();
        if (pts[^1] < t.B - 1e-9) pts.Add(t.B);
        var snap = t.Snapshot();
        t.DeleteScrollOpen(t.A, t.B);
        var count = 0;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var left = pts[i];
            var right = pts[i + 1];
            var gap = right - left;
            if (gap > 0.0001)
            {
                t.SetScroll(left, settle);
                t.SetScroll(left + gap * (1 - fast), p);
                count++;
            }
        }
        t.CloseScrollInsideRange(t.A, t.B, WildcanyonTarget.UnderlyingAt(snap, t.B));
        t.Message = $"心跳脉冲完成｜{count}次脉冲｜{list.Count}个音符｜缓{settle:0.###}倍 → 冲{p:0.###}倍";
    }

    // ------------------------------------------------------------------ pattern presets
    public static void ApplyMultiplierPattern(WildcanyonTarget t, IReadOnlyList<(double X, double V)> pattern, double cycleBeat)
    {
        var cursor = t.A;
        var guard = 0;
        t.DeleteScrollOpen(t.A, t.B);
        while (cursor < t.B - 1e-9 && guard++ < 4096)
        {
            var cycleEnd = Math.Min(cursor + cycleBeat, t.B);
            var span = cycleEnd - cursor;
            foreach (var p in pattern)
            {
                var pos = cursor + span * p.X;
                if (pos < t.B - 1e-9) t.SetScroll(pos, p.V);
            }
            if (WildcanyonTarget.Near(cycleEnd, cursor)) break;
            cursor = cycleEnd;
        }
    }

    public static void ApplySequence(WildcanyonTarget t, IReadOnlyList<double> values, double cycleBeat)
    {
        if (values.Count == 0) return;
        var pattern = new List<(double, double)>();
        for (var i = 0; i < values.Count; i++) pattern.Add(((double)i / values.Count, values[i]));
        ApplyMultiplierPattern(t, pattern, cycleBeat);
    }

    public static void Groove(WildcanyonTarget t, double lowV, double highV, double cycleBeat)
    {
        var center = (lowV + highV) / 2;
        ApplyMultiplierPattern(t, [(0, highV), (0.25, lowV), (0.50, center)], cycleBeat);
        t.Message = "预制1 律动完成";
    }

    public static void GentleSwing(WildcanyonTarget t, double lowV, double midV, double highV, double cycleBeat)
    {
        ApplyMultiplierPattern(t, [(0, lowV), (0.25, midV), (0.75, highV)], cycleBeat);
        t.Message = "预制2 轻微摇摆完成";
    }

    public static void Alternating(WildcanyonTarget t, double lowV, double highV, double cycleBeat)
    {
        ApplyMultiplierPattern(t, [(0, highV), (0.50, lowV)], cycleBeat);
        t.Message = "高低交替完成";
    }

    public static void Rise(WildcanyonTarget t, double minV, double maxV, double spikeV, double steps, double cycleBeat)
    {
        steps = Math.Floor(Clamp(steps, 4, 128));
        var count = Math.Max(1, (int)steps);
        var values = new List<double>();
        for (var i = 0; i < count; i++)
        {
            var p = (double)i / Math.Max(1, count - 1);
            values.Add(minV + (maxV - minV) * p);
        }
        values[^1] = spikeV;
        ApplySequence(t, values, cycleBeat);
        t.Message = "预制5 密集爬升 + 末端尖峰完成";
    }

    public static void Fall(WildcanyonTarget t, double minV, double maxV, double steps, double cycleBeat)
    {
        steps = Math.Floor(Clamp(steps, 4, 128));
        var count = Math.Max(1, (int)steps);
        var values = new List<double>();
        for (var i = 0; i < count; i++)
        {
            var p = (double)i / Math.Max(1, count - 1);
            values.Add(maxV + (minV - maxV) * p);
        }
        ApplySequence(t, values, cycleBeat);
        t.Message = "预制6 阶梯下降完成";
    }

    public static void VScan(WildcanyonTarget t, double cycleBeat, double scale)
    {
        ApplySequence(t, VScanValues.Select(v => v * scale).ToList(), cycleBeat);
        t.Message = "预制7 V字扫描完成";
    }

    public static void LadderDown(WildcanyonTarget t, double cycleBeat, double scale)
    {
        ApplySequence(t, LadderValues.Select(v => v * scale).ToList(), cycleBeat);
        t.Message = "预制8 阶梯下降（短周期）完成";
    }

    public static void Burst8(WildcanyonTarget t, double cycleBeat, double scale)
    {
        ApplySequence(t, BurstValues.Select(v => v * scale).ToList(), cycleBeat);
        t.Message = "预制9 八连爆发完成";
    }

    public static void Valley(WildcanyonTarget t, double cycleBeat, double scale)
    {
        ApplyMultiplierPattern(t,
        [
            (0, 2.50 * scale), (1.0 / 6, 0.50 * scale), (1.0 / 3, 0.01 * scale),
            (2.0 / 3, 0.50 * scale), (5.0 / 6, 2.50 * scale)
        ], cycleBeat);
        t.Message = "预制10 低谷完成";
    }

    public static void HighGate(WildcanyonTarget t, double cycleBeat, double peakScale)
    {
        ApplySequence(t, [8.00 * peakScale, 0.01, 8.00 * peakScale, 0.01, 4.00 * peakScale, 0.01, 2.00 * peakScale, 0.01], cycleBeat);
        t.Message = "预制11 高门完成";
    }

    public static void Stair(WildcanyonTarget t, double minV, double maxV, double steps, double cycleBeat)
    {
        steps = Math.Floor(Clamp(steps, 2, 64));
        var count = Math.Max(1, (int)steps);
        var pattern = new List<(double, double)>();
        for (var i = 0; i < count; i++)
        {
            var p = (double)i / Math.Max(1, count - 1);
            pattern.Add(((double)i / count, minV + (maxV - minV) * p));
        }
        ApplyMultiplierPattern(t, pattern, cycleBeat);
        t.Message = "预制12 数字阶梯完成";
    }

    public static void TriangleStair(WildcanyonTarget t, double cycleBeat, double maxV)
    {
        ApplySequence(t, TriangleStairValues.Select(v => Math.Abs(v - 1.4) < 1e-9 ? maxV : v).ToList(), cycleBeat);
        t.Message = "预制13 循环高峰完成";
    }

    public static void MicroWarp(WildcanyonTarget t, double gridBeat, double peak, double low, double epsilonBeat)
    {
        var cursor = t.A + gridBeat;
        var count = 0;
        t.DeleteScrollOpen(t.A, t.B);
        t.SetScroll(t.A, low);
        while (cursor <= t.B + 1e-9 && count < 4096)
        {
            var pre = cursor - epsilonBeat;
            if (pre >= t.A - 1e-9 && pre < t.B - 1e-9) t.SetScroll(pre, peak);
            if (cursor < t.B - 1e-9) t.SetScroll(cursor, low);
            count++;
            var next = cursor + gridBeat;
            if (WildcanyonTarget.Near(next, cursor)) break;
            cursor = next;
        }
        t.Message = $"预设已生成｜{count}组";
    }

    public static void ReverseFlash(WildcanyonTarget t, double stepBeat, double peak, double baseline, double epsilonBeat)
    {
        var cursor = t.A;
        var sign = 1;
        var count = 0;
        t.DeleteScrollOpen(t.A, t.B);
        while (cursor < t.B - 1e-9 && count < 4096)
        {
            t.SetScroll(cursor, peak * sign);
            var back = cursor + epsilonBeat;
            if (back < t.B - 1e-9) t.SetScroll(back, baseline);
            sign = -sign;
            count++;
            var next = cursor + stepBeat;
            if (WildcanyonTarget.Near(next, cursor)) break;
            cursor = next;
        }
        t.Message = $"预设已生成｜{count}组";
    }

    public static void RampFlash(WildcanyonTarget t, double stepBeat, double peak, double baseStart, double baseEnd, double epsilonBeat)
    {
        var cursor = t.A;
        var sign = 1;
        var count = 0;
        var total = Math.Max(1, Math.Floor((Math.Max(0.0001, t.B - t.A)) / Math.Max(0.000001, Math.Abs(stepBeat))) + 1);
        t.DeleteScrollOpen(t.A, t.B);
        while (cursor < t.B - 1e-9 && count < 4096)
        {
            var p = count / Math.Max(1, total - 1);
            var baseline = baseStart + (baseEnd - baseStart) * p;
            t.SetScroll(cursor, peak * sign);
            var back = cursor + epsilonBeat;
            if (back < t.B - 1e-9) t.SetScroll(back, baseline);
            sign = -sign;
            count++;
            var next = cursor + stepBeat;
            if (WildcanyonTarget.Near(next, cursor)) break;
            cursor = next;
        }
        t.Message = $"预设已生成｜{count}组";
    }

    public static void ExpandingSpiral(WildcanyonTarget t, double stepBeat, double startPeak, double grow,
        double positiveBase, double negativeStart, double negativeStep, double epsilonBeat)
    {
        var cursor = t.A;
        var count = 0;
        t.DeleteScrollOpen(t.A, t.B);
        while (cursor < t.B - 1e-9 && count < 4096)
        {
            var k = count + 1;
            var magnitude = Math.Abs(startPeak) + Math.Abs(grow) * k * k;
            var sign = count % 2 == 0 ? 1 : -1;
            t.SetScroll(cursor, magnitude * sign);
            var back = cursor + epsilonBeat;
            if (back < t.B - 1e-9)
            {
                var baseline = sign > 0 ? positiveBase : negativeStart - negativeStep * Math.Floor(count / 2.0);
                t.SetScroll(back, baseline);
            }
            count++;
            var next = cursor + stepBeat;
            if (WildcanyonTarget.Near(next, cursor)) break;
            cursor = next;
        }
        t.Message = $"预设已生成｜{count}组";
    }

    private static readonly (double X, double Peak, double EpsDen)[] RhythmBurstOffsets =
    [
        (1.0 / 36, 39321.6, 786432), (2.0 / 36, 39321.6, 786432), (3.0 / 36, 39321.6, 786432),
        (4.0 / 36, 39321.6, 786432), (5.0 / 36, 39321.6, 786432), (6.0 / 36, 39321.6, 786432),
        (7.5 / 36, 19660.8, 262144), (9.0 / 36, 19660.8, 262144), (10.5 / 36, 19660.8, 262144),
        (12.0 / 36, 19660.8, 262144),
        (14.0 / 36, 78643.2, 786432), (16.0 / 36, 78643.2, 786432), (18.0 / 36, 78643.2, 786432),
        (21.0 / 36, 39321.6, 262144), (24.0 / 36, 39321.6, 262144), (27.0 / 36, 39321.6, 262144),
        (30.0 / 36, 39321.6, 262144), (36.0 / 36, 78643.2, 262144)
    ];

    public static void RhythmBurst(WildcanyonTarget t, double cycleBeat, double peakScale)
    {
        var cursor = t.A;
        var count = 0;
        t.DeleteScrollOpen(t.A, t.B);
        while (cursor < t.B - 1e-9 && count < 1024)
        {
            var cycleEnd = Math.Min(cursor + cycleBeat, t.B);
            var span = cycleEnd - cursor;
            foreach (var o in RhythmBurstOffsets)
            {
                var pulseAt = cursor + span * Math.Min(0.999999, o.X);
                if (pulseAt >= t.B - 1e-9) continue;
                t.SetScroll(pulseAt, o.Peak * peakScale);
                var back = pulseAt + 1.0 / o.EpsDen;
                if (back < t.B - 1e-9) t.SetScroll(back, 0);
            }
            count++;
            if (WildcanyonTarget.Near(cycleEnd, cursor)) break;
            cursor = cycleEnd;
        }
        t.Message = $"预设已生成｜{count}循环";
    }

    // ------------------------------------------------------------------ tools
    public static void DeleteEffects(WildcanyonTarget t, IReadOnlySet<TimingEffectKind> kinds)
    {
        var removed = t.DeleteEffectsOpen(t.A, t.B, kinds);
        t.Message = $"已删除 {removed} 行 Effect";
    }

    public static void SingleEffect(WildcanyonTarget t, double beat, TimingEffectKind kind, double value)
    {
        switch (kind)
        {
            case TimingEffectKind.Scroll: t.SetScroll(beat, value); break;
            case TimingEffectKind.Jump: t.SetJumpCombined(beat, value); break;
            case TimingEffectKind.HS: t.SetHs(beat, value); break;
        }
        t.Message = $"已在拍 {beat:0.###} 写入 {kind} = {value:0.###}";
    }
}
