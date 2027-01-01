using LumaChart.Avalonia.Audio;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Application.Editing;
using LumaChart.Application.Workspaces;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.RmFree.Core;

namespace LumaChart.Avalonia.Media;

/// <summary>
/// Offline audio helper for screenshot-region recording: synthesizes the Key
/// sound cues inside the recorded range into a WAV file while obeying the
/// editor Key-sound policy (global enable/volume/offset/end-sound switch, hidden
/// groups, per-Note PlaySound=false, RM slide head/tail switches, note volume).
/// </summary>
internal static class RecordingAudioMixer
{
    private const int SampleRate = 44100;
    private const int Channels = 2;

    /// <summary>Audio-file time corresponding to chart time 0 (Malody BGM offset).</summary>
    public static double SongOffsetMs(ChartDocument document)
    {
        try
        {
            var first = document.Timing
                .Where(t => t.Bpm.HasValue && t.Bpm.Value > 0)
                .OrderBy(t => t.Beat)
                .FirstOrDefault();
            return first != null && double.IsFinite(first.Delay) ? first.Delay : 0;
        }
        catch { return 0; }
    }

    public static string? WriteKeySoundWav(
        ChartDocument document,
        TimingMap timingMap,
        double startMs,
        double endMs,
        string workingPath,
        string? sourcePath,
        WindowsKeySoundSettings settings,
        IReadOnlySet<int> hiddenGroups,
        string outputWavPath)
    {
        if (!settings.EnableKeySounds) return null;
        var durationMs = Math.Max(10, endMs - startMs);
        var frames = (int)Math.Ceiling(durationMs / 1000.0 * SampleRate) + SampleRate; // 1s tail for sample decay
        var mix = new float[frames * Channels];
        var preset = settings.Preset == KeySoundPreset.Custom ? KeySoundPreset.Snare : settings.Preset;
        var sample = KeySoundPresetSamples.Create(preset);
        var keyOffsetMs = settings.GlobalOffsetMilliseconds + settings.GetChartOffset(sourcePath);
        var volume = (float)Math.Clamp(settings.Volume, 0f, 1f);
        void Emit(ChartNote note, double chartMs, float gainScale)
        {
            var relativeMs = chartMs + keyOffsetMs - startMs;
            if (relativeMs < -40 || relativeMs > durationMs + 900) return;
            var startFrame = (int)Math.Round(relativeMs / 1000.0 * SampleRate);
            var gain = (float)Math.Clamp(gainScale, 0f, 1f);
            if (gain <= 0) return;
            for (var i = 0; i < sample.Length; i += Channels)
            {
                var frame = startFrame + i / Channels;
                if (frame < 0 || frame >= frames) continue;
                var dst = frame * Channels;
                mix[dst] += sample[i] * gain;
                mix[dst + 1] += sample[i + 1] * gain;
            }
        }
        var emitted = 0;
        foreach (var note in document.Notes)
        {
            if (note.IsDraft || hiddenGroups.Contains(note.Group)) continue;
            if (document.IsVivid4Ksp && !note.VividPlaySound) continue;
            var gain = note.Sound == null ? 1f : Math.Clamp(note.Volume / 100f, 0f, 1f);
            var isLongEndAllowed = settings.PlayLongNoteEndSound && note.EndBeat.HasValue;
            if (note.RmKind == RmNoteKind.Slide)
            {
                // RM polylines: honour the same 开头 / 折线节点 / 尾部 switches as
                // the editor playback (each selected part plays its own cue).
                foreach (var step in RmFreeEditingService.GetSlideKeysoundSteps(note, document.KeyCount))
                {
                    Emit(note, timingMap.BeatToMilliseconds(step.Beat), gain);
                    emitted++;
                }
                continue;
            }
            Emit(note, timingMap.BeatToMilliseconds(note.Beat), gain);
            emitted++;
            if (isLongEndAllowed && !(document.IsVivid4Ksp && note.VividType == 20))
            {
                Emit(note, timingMap.BeatToMilliseconds(note.EndBeat!.Value), gain);
                emitted++;
            }
        }
        // Soft-clip and write 16-bit PCM stereo WAV.
        using var writer = new BinaryWriter(File.Create(outputWavPath));
        var dataBytes = frames * Channels * 2;
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataBytes);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)Channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * Channels * 2);
        writer.Write((short)(Channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataBytes);
        for (var i = 0; i < mix.Length; i++)
        {
            var value = (float)Math.Tanh(mix[i] * volume * 1.4f) * 0.92f;
            writer.Write((short)Math.Clamp((int)Math.Round(value * short.MaxValue), short.MinValue, short.MaxValue));
        }
        return emitted > 0 ? outputWavPath : null;
    }
}
