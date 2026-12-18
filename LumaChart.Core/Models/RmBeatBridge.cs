using LumaChart.RmFree.Core;

namespace LumaChart.Core.Models;

/// <summary>Converts between LumaChart's BeatPosition and RM's 1/1440-tick beat.</summary>
public static class RmBeatBridge
{
    public static RmBeat ToRmBeat(BeatPosition beat)
    {
        var numerator = (long)beat.Bar * beat.Denominator + beat.Numerator;
        return RmBeat.FromFraction(numerator, beat.Denominator);
    }

    public static BeatPosition ToBeatPosition(RmBeat beat)
    {
        if (beat.Bar is < int.MinValue or > int.MaxValue || beat.Den is > BeatPosition.MaximumPreservedDenominator)
            return BeatPosition.FromDouble(beat.Value);
        return new BeatPosition((int)beat.Bar, (int)beat.Num, (int)beat.Den);
    }
}
