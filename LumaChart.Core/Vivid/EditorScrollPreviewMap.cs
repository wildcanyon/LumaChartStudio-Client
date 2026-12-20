using LumaChart.Core.Models;
using LumaChart.Core.Timing;

namespace LumaChart.Core.Vivid;

/// <summary>
/// Optional editor-side SV/VSM preview. Converts chart beats into the same
/// scroll-adjusted world coordinate used by playtest (native timing scroll +
/// jump, then 4KSP VSM scrollspeed/velocity), and exposes the remaining native
/// timing effects (HS note speed, sign bar density, showbar visibility) plus
/// the parsed VSM chart for shader/beat evaluation.
/// </summary>
public sealed class EditorScrollPreviewMap
{
    private readonly TimingMap timing;
    private readonly ScrollSpeedMap nativeScroll;
    private readonly JumpOffsetMap jump;
    private readonly VsmScrollMap? vsmScroll;
    private readonly VsmChart? vsmChart;
    private readonly (double Beat, double Value)[] hsSegments;
    private readonly (double Beat, double Sign, bool ShowBar)[] barSegments;

    public TimingMap Timing => timing;
    public VsmChart? VsmChart => vsmChart;
    public bool HasEffects { get; }
    public bool HasNoteSpeedEffects => hsSegments.Length > 0;
    public bool HasBarEffects => barSegments.Length > 0;

    /// <summary>Beat search window multiplier needed when HS shifts notes away from their linear row.</summary>
    public double NoteSearchWindowScale { get; }

    private EditorScrollPreviewMap(bool enabled, ChartDocument document)
    {
        timing = new TimingMap(document.Timing);
        nativeScroll = new ScrollSpeedMap(document.Timing, -100);
        jump = new JumpOffsetMap(document.Timing, timing, nativeScroll);
        var orderedTiming = document.Timing
            .Select((item, index) => (Item: item, Index: index))
            .OrderBy(entry => entry.Item.Beat)
            .ThenBy(entry => entry.Index)
            .Select(entry => entry.Item)
            .ToList();
        var hasNative = orderedTiming.Any(t =>
            t.Effect is TimingEffectKind.Scroll or TimingEffectKind.Jump && double.IsFinite(t.EffectValue));

        // Native HS: from each hs event to the next hs event, notes/bar lines
        // use trackFlow * hs. Zero is invalid and ignored; negative values are
        // legal (notes approach from the opposite side).
        var hs = new List<(double Beat, double Value)>();
        foreach (var item in orderedTiming)
        {
            if (item.Effect != TimingEffectKind.HS || !double.IsFinite(item.EffectValue) ||
                Math.Abs(item.EffectValue) < 1e-9) continue;
            var beat = Math.Max(0, item.Beat.Value);
            var value = Math.Clamp(item.EffectValue, -100, 100);
            if (hs.Count > 0 && Math.Abs(hs[^1].Beat - beat) < 1e-9) hs[^1] = (beat, value);
            else hs.Add((beat, value));
        }
        hsSegments = enabled && hs.Count > 0 ? hs.ToArray() : Array.Empty<(double, double)>();
        var minAbsHs = hsSegments.Length > 0
            ? Math.Max(0.01, hsSegments.Min(s => Math.Abs(s.Value)))
            : 1.0;
        NoteSearchWindowScale = Math.Clamp(1.0 / minAbsHs, 1.0, 50.0);

        // sign: bar-line density in beats (default 4). showbar: custom field
        // with value 0/1 controlling bar-line visibility.
        var bars = new List<(double Beat, double Sign, bool ShowBar)>();
        if (enabled)
        {
            var sign = 4.0;
            var showBar = true;
            var events = new List<(double Beat, bool IsSign, double Value)>();
            foreach (var item in orderedTiming)
            {
                if (item.Effect == TimingEffectKind.Sign && double.IsFinite(item.EffectValue) && item.EffectValue > 0)
                    events.Add((Math.Max(0, item.Beat.Value), true, item.EffectValue));
                else if (item.Effect == TimingEffectKind.Custom &&
                         string.Equals(item.EffectFieldName, "showbar", StringComparison.OrdinalIgnoreCase) &&
                         double.IsFinite(item.EffectValue))
                    events.Add((Math.Max(0, item.Beat.Value), false, item.EffectValue));
            }
            if (events.Count > 0)
            {
                bars.Add((0, sign, showBar));
                foreach (var ev in events.OrderBy(e => e.Beat))
                {
                    if (ev.IsSign) sign = ev.Value;
                    else showBar = Math.Abs(ev.Value) > 1e-9;
                    if (Math.Abs(bars[^1].Beat - ev.Beat) < 1e-9)
                        bars[^1] = (ev.Beat, sign, showBar);
                    else
                        bars.Add((ev.Beat, sign, showBar));
                }
            }
        }
        barSegments = bars.ToArray();

        VsmChart? parsedVsm = null;
        VsmScrollMap? vsm = null;
        if (enabled && document.IsVivid4Ksp && document.Vivid != null &&
            !string.IsNullOrWhiteSpace(document.Vivid.VsmRaw))
        {
            try
            {
                var parsed = VsmText.Parse(document.Vivid.VsmRaw, timing, "vsm");
                if (parsed.Mods.Count > 0 || parsed.Proxies > 0)
                {
                    parsedVsm = parsed;
                    var maxBeat = 256.0;
                    foreach (var note in document.Notes)
                    {
                        var end = note.EndBeat?.Value ?? note.Beat.Value;
                        if (double.IsFinite(end)) maxBeat = Math.Max(maxBeat, end + 32);
                    }
                    maxBeat = Math.Min(maxBeat, 100000);
                    var maxTime = Math.Max(60000.0, timing.BeatToMilliseconds(BeatPosition.FromDouble(maxBeat)));
                    var candidate = new VsmScrollMap(parsed,
                        t => NativePositionAt(timing.MillisecondsToBeat(t)), maxTime);
                    if (candidate.HasScrollEffects) vsm = candidate;
                }
            }
            catch
            {
                parsedVsm = null;
                vsm = null;
            }
        }
        vsmChart = enabled ? parsedVsm : null;
        vsmScroll = enabled ? vsm : null;
        HasEffects = enabled && (hasNative || vsmScroll != null);
    }

    public static EditorScrollPreviewMap Create(ChartDocument document, bool enabled) =>
        new(enabled, document);

    private double NativePositionAt(BeatPosition beat) => nativeScroll.PositionAt(beat) + jump.OffsetAt(beat);

    public double PositionAtBeat(BeatPosition beat)
    {
        if (!HasEffects) return beat.Value;
        if (vsmScroll != null)
        {
            var ms = timing.BeatToMilliseconds(beat);
            return vsmScroll.PositionAtMs(ms);
        }
        return NativePositionAt(beat);
    }

    public double PositionAtBeat(double beat) => PositionAtBeat(BeatPosition.FromDouble(beat));

    /// <summary>Native HS value at a beat (1 when no HS segment covers it).</summary>
    public double HsAtBeat(double beat)
    {
        if (hsSegments.Length == 0) return 1;
        var chosen = 1.0;
        foreach (var segment in hsSegments)
        {
            if (segment.Beat <= beat + 1e-9) chosen = segment.Value;
            else break;
        }
        return chosen;
    }

    /// <summary>
    /// World coordinate for a note: its scroll coordinate is multiplied by the
    /// HS of the note's own segment (Malody: noteFlow = trackFlow * noteHS).
    /// </summary>
    public double NotePositionAtBeat(double beat)
    {
        if (!HasEffects && hsSegments.Length == 0) return beat;
        return PositionAtBeat(beat) * HsAtBeat(beat);
    }

    public (double Sign, bool ShowBar) BarStateAtBeat(double beat)
    {
        if (barSegments.Length == 0) return (4.0, true);
        var chosen = barSegments[0];
        foreach (var segment in barSegments)
        {
            if (segment.Beat <= beat + 1e-9) chosen = segment;
            else break;
        }
        return (chosen.Sign, chosen.ShowBar);
    }

    /// <summary>Bar-line breakpoints for sign/showbar rendering.</summary>
    public IReadOnlyList<(double Beat, double Sign, bool ShowBar)> BarSegments => barSegments;

    public VsmState? EvaluateVsmAtBeat(double beat)
    {
        if (vsmChart == null) return null;
        try
        {
            return VsmEvaluator.Evaluate(vsmChart, timing.BeatToMilliseconds(BeatPosition.FromDouble(beat)));
        }
        catch
        {
            return null;
        }
    }

    public double BeatToMilliseconds(double beat) =>
        timing.BeatToMilliseconds(BeatPosition.FromDouble(beat));

    /// <summary>Local scroll slope (dWorld/dBeat) used to guide inverse mapping.</summary>
    public double SlopeAtBeat(double beat)
    {
        if (!HasEffects) return 1;
        const double delta = 1.0 / 64.0;
        var a = Math.Max(0, beat - delta);
        var b = Math.Max(a + delta, beat + delta);
        return (PositionAtBeat(b) - PositionAtBeat(a)) / (b - a);
    }

    /// <summary>
    /// Approximate inverse (world scroll coordinate -> beat). Falls back to the
    /// linear guess when SV reverses or jumps at the exact pointer location.
    /// </summary>
    public double Invert(double targetScroll, double linearGuessBeat)
    {
        if (!HasEffects) return Math.Max(0, linearGuessBeat);
        var best = Math.Max(0, linearGuessBeat);
        var bestError = Math.Abs(PositionAtBeat(best) - targetScroll);
        foreach (var seed in new[] { best, Math.Max(0, best - 1), best + 1, 0 })
        {
            var beat = Math.Max(0, seed);
            for (var i = 0; i < 16; i++)
            {
                var pos = PositionAtBeat(beat);
                var error = pos - targetScroll;
                var absError = Math.Abs(error);
                if (absError < bestError)
                {
                    best = beat;
                    bestError = absError;
                }
                if (absError < 1e-5) return beat;
                var slope = SlopeAtBeat(beat);
                if (!double.IsFinite(slope) || Math.Abs(slope) < 1e-4) break;
                var step = Math.Clamp(error / slope, -64, 64);
                var next = Math.Max(0, beat - step);
                if (Math.Abs(next - beat) < 1e-6) break;
                beat = next;
            }
        }
        return Math.Max(0, best);
    }
}
