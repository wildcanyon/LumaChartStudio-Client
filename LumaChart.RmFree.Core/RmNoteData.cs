namespace LumaChart.RmFree.Core;

/// <summary>MalodyV Slide Free RM note kinds.</summary>
public enum RmNoteKind
{
    Tap = 0,
    FlickLeft = 1,
    FlickRight = 2,
    Slide = 3
}

/// <summary>
/// One absolute RM slide waypoint (the head is stored on the owning ChartNote).
/// In the exported .mc the beat is written relative to the head and X is written
/// relative to the head X, matching Malody's seg[{beat, x}] contract.
/// </summary>
public sealed class RmSlidePoint
{
    public RmBeat Beat { get; set; }
    public int X { get; set; }

    public RmSlidePoint Clone() => new() { Beat = Beat, X = X };
}
