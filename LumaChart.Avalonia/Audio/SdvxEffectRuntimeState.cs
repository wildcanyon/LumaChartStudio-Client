using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Audio;

/// <summary>
/// Real-time SDVX-style music effects: FX big notes (SFX / filter) and laser
/// arcs (gain type / slam / PEAK sweep) are applied to the music playback in
/// real time at their chart time. Spans are precomputed in milliseconds from
/// the active document and read lock-free by the audio provider.
/// </summary>
public static class SdvxEffectRuntimeState
{
    public readonly record struct Span(double StartSeconds, double EndSeconds, int Effect, int Kind, double Strength = 1.0);

    public static volatile bool Enabled = true;
    private static volatile Span[] spans = [];

    public static Span[] Spans => spans;

    public static void Clear() => spans = [];

    public static void SetChart(ChartDocument? document)
    {
        if (document == null || !document.IsVivid4Ksp)
        {
            spans = [];
            return;
        }
        var map = new TimingMap(document.Timing);
        var list = new List<Span>();
        foreach (var note in document.Notes)
        {
            if (note.IsDraft || note.VividType is not (20 or 21 or 22)) continue;
            var effectMask = VividNoteStyle.FromNote(note).EffectiveSdvxEffectMask;
            if (effectMask == 0) continue;
            var startMs = Math.Max(0, map.BeatToMilliseconds(note.Beat));
            var hasEnd = note.EndBeat.HasValue && note.EndBeat.Value.CompareTo(note.Beat) > 0;
            var endMs = hasEnd ? Math.Max(startMs + 80, map.BeatToMilliseconds(note.EndBeat!.Value)) : startMs + 260;
            if (hasEnd && endMs <= startMs + 40) endMs = startMs + 260;
            var strength = Math.Clamp(note.SdvxEffectStrength <= 0 ? 100 : note.SdvxEffectStrength, 50, 200) / 100.0;
            for (var effectId = 0; effectId < 16; effectId++)
            {
                if ((effectMask & (1 << effectId)) == 0) continue;
                // Slam A/B are start transients, not a whole-arc effect.
                var effectEndMs = effectId is 10 or 11 ? Math.Min(endMs, startMs + 280) : endMs;
                list.Add(new Span(startMs / 1000.0, effectEndMs / 1000.0, effectId, note.VividType ?? 0, strength));
            }
        }
        spans = list.OrderBy(s => s.StartSeconds).ToArray();
    }

    public static void SetSpans(IEnumerable<Span> values) => spans = values.OrderBy(s => s.StartSeconds).ToArray();
}
