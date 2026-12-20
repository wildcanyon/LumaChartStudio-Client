using NAudio.Wave;

namespace LumaChart.Avalonia.Audio;

/// <summary>
/// Inserts real-time SDVX-style music processing into the BGM sample chain:
/// FX long filters (LPF/HPF/BPF/PEAK), FX SFX transients, laser gain types,
/// slam transients, the laser PEAK sweep, Stutter (loop the current music
/// chunk) and Freeze (fast fade to silence). Laser effects 8/9/12/15 vary with
/// the arc's progress, so the effect audio changes while the laser travels.
/// One biquad per channel; parameters re-evaluated every 64 frames; wet mix
/// smoothed so note boundaries do not click. No active span = pass-through.
/// </summary>
internal sealed class SdvxEffectAudioProvider : ISampleProvider
{
    private const int BlockFrames = 64;
    private const int FilterNone = 0, FilterLowPass = 1, FilterHighPass = 2, FilterBandPass = 3, FilterPeak = 4;
    private readonly ISampleProvider source;
    private readonly WaveFormat format;
    private readonly int channels;
    private readonly double startSeconds;
    private readonly double playbackRate;
    private long framesRead;
    private double mix;
    private int lastBlockMode = -1;
    private double lastBlockCutoff;
    private double lastBlockQ;
    private double lastBlockPeakDb;
    private double lastBlockGain = 1;
    private readonly double[] z1;
    private readonly double[] z2;
    private double b0 = 1, b1, b2, a1, a2;
    // Stutter (effect 13): capture a short chunk of music then loop it.
    private float[]? stutterBuffer;
    private int stutterCaptured;
    private int stutterReadPos;
    private int stutterFrames;
    private int stutterEffectKey;
    private double stutterEffectStart = double.NaN;
    private double stutterMix;
    private double blockStrength = 1.0;
    // Freeze (effect 14): a short linear fade-to-mute rather than a hard gain=0
    // step. 180 ms to mute, 120 ms to recover after the effect span ends.
    private double freezeMix;
    private const double FreezeFadeOutSeconds = 0.18;
    private const double FreezeFadeInSeconds = 0.12;

    public SdvxEffectAudioProvider(ISampleProvider source, double startSeconds, double playbackRate)
    {
        this.source = source;
        format = source.WaveFormat;
        channels = Math.Max(1, format.Channels);
        this.startSeconds = Math.Max(0, startSeconds);
        this.playbackRate = playbackRate > 0 ? playbackRate : 1;
        z1 = new double[channels];
        z2 = new double[channels];
    }

    public WaveFormat WaveFormat => format;

    private double TimeAt(long frame) => startSeconds + frame / (double)Math.Max(1, format.SampleRate) * playbackRate;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        if (read <= 0) return read;
        var spans = SdvxEffectRuntimeState.Enabled ? SdvxEffectRuntimeState.Spans : Array.Empty<SdvxEffectRuntimeState.Span>();
        if (spans.Length == 0 && freezeMix <= 1e-6)
        {
            if (mix > 0) { mix = 0; Array.Clear(z1); Array.Clear(z2); }
            stutterCaptured = 0;
            stutterMix = 0;
            freezeMix = 0;
            framesRead += read / channels;
            return read;
        }
        var frames = read / channels;
        var frame = 0;
        while (frame < frames)
        {
            var n = Math.Min(BlockFrames, frames - frame);
            var t = TimeAt(framesRead + frame);
            Evaluate(spans, t, out var mode, out var cutoff, out var q, out var peakDb, out var gain,
                out var active, out var effectId, out var effectStart, out var strength,
                out var stutterActive, out var freezeActive);
            blockStrength = strength;
            var freezeTarget = active && freezeActive ? 1.0 : 0.0;
            var freezeStep = freezeTarget > freezeMix
                ? 1.0 / Math.Max(1, format.SampleRate * FreezeFadeOutSeconds)
                : 1.0 / Math.Max(1, format.SampleRate * FreezeFadeInSeconds);
            if (mode != lastBlockMode || Math.Abs(cutoff - lastBlockCutoff) > 1 ||
                Math.Abs(q - lastBlockQ) > 0.01 || Math.Abs(peakDb - lastBlockPeakDb) > 0.05 ||
                Math.Abs(gain - lastBlockGain) > 1e-4)
            {
                SetCoefficients(mode, cutoff, q, peakDb);
                lastBlockMode = mode;
                lastBlockCutoff = cutoff;
                lastBlockQ = q;
                lastBlockPeakDb = peakDb;
                lastBlockGain = gain;
            }
            var targetMix = active && (mode != FilterNone || stutterActive || freezeActive) ? 1.0 : 0.0;
            var isStutter = active && stutterActive;
            if (isStutter)
            {
                if (stutterEffectKey != effectId || !Near(stutterEffectStart, effectStart))
                {
                    stutterEffectKey = effectId;
                    stutterEffectStart = effectStart;
                    stutterCaptured = 0;
                    stutterReadPos = 0;
                    var targetFrames = Math.Max(1, (int)(format.SampleRate * 0.085));
                    stutterFrames = targetFrames;
                    if (stutterBuffer == null || stutterBuffer.Length < stutterFrames * channels)
                        stutterBuffer = new float[stutterFrames * channels];
                }
            }
            for (var i = 0; i < n; i++)
            {
                var idx = offset + (frame + i) * channels;
                mix += (targetMix - mix) * 0.08;
                stutterMix += ((isStutter ? Math.Clamp(blockStrength, 0, 1) : 0.0) - stutterMix) * 0.25;
                if (freezeTarget > freezeMix) freezeMix = Math.Min(freezeTarget, freezeMix + freezeStep);
                else if (freezeTarget < freezeMix) freezeMix = Math.Max(freezeTarget, freezeMix - freezeStep);
                var freezeGain = (float)Math.Max(0.0, 1.0 - freezeMix * blockStrength);
                if (isStutter && stutterMix > 0.01)
                {
                    if (stutterCaptured < stutterFrames)
                    {
                        for (var ch = 0; ch < channels; ch++)
                            stutterBuffer![stutterCaptured * channels + ch] = buffer[idx + ch];
                        stutterCaptured++;
                    }
                    else
                    {
                        var rp = stutterReadPos % stutterFrames;
                        for (var ch = 0; ch < channels; ch++)
                        {
                            var dry = buffer[idx + ch];
                            var looped = stutterBuffer![rp * channels + ch];
                            buffer[idx + ch] = (float)((dry * (1 - stutterMix) + looped * stutterMix) * freezeGain);
                        }
                        stutterReadPos++;
                    }
                    if (stutterCaptured >= stutterFrames) continue;
                }
                for (var ch = 0; ch < channels; ch++)
                {
                    var dry = buffer[idx + ch];
                    double wet;
                    if (mode == FilterNone)
                    {
                        wet = dry;
                    }
                    else
                    {
                        var y = b0 * dry + z1[ch];
                        z1[ch] = b1 * dry - a1 * y + z2[ch];
                        z2[ch] = b2 * dry - a2 * y;
                        wet = y;
                    }
                    var processed = (float)(wet * gain);
                    buffer[idx + ch] = (float)((dry * (1 - mix) + processed * mix) * freezeGain);
                }
            }
            frame += n;
        }
        framesRead += frames;
        return read;
    }

    private static bool Near(double a, double b) => !double.IsNaN(a) && !double.IsNaN(b) && Math.Abs(a - b) < 1e-6;

    private static void Evaluate(SdvxEffectRuntimeState.Span[] spans, double t,
        out int mode, out double cutoff, out double q, out double peakDb, out double gain,
        out bool active, out int effectId, out double effectStart, out double strength,
        out bool stutterActive, out bool freezeActive)
    {
        mode = FilterNone; cutoff = 20000; q = 0.707; peakDb = 0; gain = 1; active = false;
        effectId = 0; effectStart = 0; strength = 1.0; stutterActive = false; freezeActive = false;
        double stutterStrength = 1.0, freezeStrength = 1.0, freezeStart = 0, stutterStart = 0;
        double lastStrength = 1.0;
        foreach (var s in spans)
        {
            if (t < s.StartSeconds || t >= s.EndSeconds) continue;
            var progress = Math.Clamp((t - s.StartSeconds) / Math.Max(0.02, s.EndSeconds - s.StartSeconds), 0, 1);
            var sStrength = Math.Clamp(double.IsFinite(s.Strength) ? s.Strength : 1.0, 0.25, 2.0);
            active = true;
            lastStrength = sStrength;
            if (s.Effect == 13)
            {
                stutterActive = true;
                stutterStart = s.StartSeconds;
                stutterStrength = sStrength;
                continue;
            }
            if (s.Effect == 14)
            {
                freezeActive = true;
                freezeStart = s.StartSeconds;
                freezeStrength = sStrength;
                continue;
            }
            var localMode = FilterNone;
            double localCutoff = 20000, localQ = 0.707, localPeak = 0, localGain = 1;
            switch (s.Effect)
            {
                case 1: // FX SFX Impact — low-pass sweep + punch
                    localMode = FilterLowPass; localCutoff = 500 + 5500 * progress; localQ = 0.9; localGain = 1.25; break;
                case 2: // FX SFX Clap — resonant band-pass transient
                    localMode = FilterBandPass; localCutoff = 1500; localQ = 2.2; localGain = 1.2; break;
                case 3: // FX SFX Riser — high-pass rising
                    localMode = FilterHighPass; localCutoff = 500 + 6500 * progress * progress; localQ = 0.9; localGain = 1.1; break;
                case 4: // FX long: LPF
                    localMode = FilterLowPass; localCutoff = 1000 + 300 * (1 - progress); localQ = 0.8; localGain = 0.95; break;
                case 5: // FX long: HPF
                    localMode = FilterHighPass; localCutoff = 1400 + 500 * progress; localQ = 0.8; localGain = 0.95; break;
                case 6: // FX long: BPF
                    localMode = FilterBandPass; localCutoff = 800 + 400 * progress; localQ = 1.1; localGain = 1.0; break;
                case 7: // FX long: PEAK boost
                    localMode = FilterPeak; localCutoff = 900 + 700 * progress; localQ = 1.4; localPeak = 12; localGain = 1.0; break;
                case 8: // Laser gain soft — progressive low-pass + gain swell
                    localMode = FilterLowPass; localCutoff = 600 + 4800 * progress; localQ = 0.8;
                    localGain = 1.15 + 0.22 * Math.Sin(progress * Math.PI * 2); break;
                case 9: // Laser gain hard — progressive high-pass + pulsing gain
                    localMode = FilterHighPass; localCutoff = 500 + 2600 * progress; localQ = 0.85;
                    localGain = 1.25 + 0.18 * Math.Sin(progress * Math.PI * 6); break;
                case 10: // Slam A — low thump approximation
                    localMode = FilterLowPass; localCutoff = 420; localQ = 1.0; localGain = 1.35; break;
                case 11: // Slam B — bright click approximation
                    localMode = FilterBandPass; localCutoff = 1800; localQ = 2.0; localGain = 1.3; break;
                case 12: // Laser PEAK sweep — resonant peak moving with arc progress
                    localMode = FilterPeak; localCutoff = 380 * Math.Pow(5200.0 / 380.0, progress); localQ = 1.6; localPeak = 12; localGain = 1.0; break;
                case 15: // Laser position-reactive scan — high-pass + volume pulses
                    localMode = FilterHighPass; localCutoff = 300 + 5200 * progress * progress; localQ = 0.9;
                    localGain = 1.2 + 0.2 * Math.Sin(progress * Math.PI * 8); break;
                default:
                    continue;
            }
            localGain = 1.0 + (localGain - 1.0) * sStrength;
            if (localMode != FilterNone)
            {
                var neutralCutoff = localMode == FilterHighPass ? 20.0 : 20000.0;
                localCutoff = Math.Clamp(neutralCutoff + (localCutoff - neutralCutoff) * sStrength, 20, 19999);
                localQ = 0.707 + (localQ - 0.707) * sStrength;
                localPeak *= sStrength;
                mode = localMode; cutoff = localCutoff; q = localQ; peakDb = localPeak;
            }
            // Combined effects multiply their gain contribution; filter settings
            // come from the last active filtering span (Stutter/Freeze remain
            // independent time-domain envelopes in Read).
            gain *= localGain;
        }
        if (stutterActive) { effectId = 13; effectStart = stutterStart; strength = stutterStrength; }
        else if (freezeActive) { effectId = 14; effectStart = freezeStart; strength = freezeStrength; }
        else if (active) { effectId = 0; effectStart = 0; strength = lastStrength; }
    }

    private void SetCoefficients(int mode, double cutoff, double q, double peakDb)
    {
        if (mode == FilterNone || format.SampleRate <= 0)
        {
            b0 = 1; b1 = b2 = a1 = a2 = 0;
            return;
        }
        var sr = (double)format.SampleRate;
        var f = Math.Clamp(cutoff, 20, sr * 0.45);
        var w0 = 2 * Math.PI * f / sr;
        var cos = Math.Cos(w0);
        var sin = Math.Sin(w0);
        var alpha = sin / (2 * Math.Max(0.1, q));
        double a0;
        switch (mode)
        {
            case FilterLowPass:
                b0 = (1 - cos) / 2; b1 = 1 - cos; b2 = (1 - cos) / 2;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            case FilterHighPass:
                b0 = (1 + cos) / 2; b1 = -(1 + cos); b2 = (1 + cos) / 2;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            case FilterBandPass:
                b0 = alpha; b1 = 0; b2 = -alpha;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            default: // PEAK
                var A = Math.Pow(10, Math.Clamp(peakDb, 0, 18) / 40.0);
                b0 = 1 + alpha * A; b1 = -2 * cos; b2 = 1 - alpha * A;
                a0 = 1 + alpha / A; a1 = -2 * cos; a2 = 1 - alpha / A;
                break;
        }
        b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
    }
}
