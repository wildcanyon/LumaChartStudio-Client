using System.IO.Compression;
using System.Text.Json.Nodes;
using LumaChart.Application.Editing;
using LumaChart.Application.Playtest;
using LumaChart.Core.Effects;
using LumaChart.Core.IO;
using LumaChart.Core.Models;
using LumaChart.Core.Validation;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;

var failures = new List<string>();
var passed = 0;

void Test(string name, Action body)
{
    try
    {
        body();
        passed++;
        Console.WriteLine($"PASS  {name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{name}: {exception.GetType().Name}: {exception.Message}");
        Console.WriteLine($"FAIL  {name}: {exception.Message}");
        if (Environment.GetEnvironmentVariable("RMFREE_TEST_TRACE") == "1") Console.WriteLine(exception.StackTrace);
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

void AssertEqual<T>(T actual, T expected, string message)
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
        throw new Exception($"{message}: expected <{expected}>, actual <{actual}>");
}

void CollectionEqual<T>(IEnumerable<T> actual, IEnumerable<T> expected, string message)
{
    var a = actual.ToList();
    var e = expected.ToList();
    if (!a.SequenceEqual(e))
        throw new Exception($"{message}: expected [{string.Join(",", e)}], actual [{string.Join(",", a)}]");
}

void Throws<TException>(Action action, string message) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }
    catch (Exception exception)
    {
        throw new Exception($"{message}: expected {typeof(TException).Name}, got {exception.GetType().Name}: {exception.Message}");
    }
    throw new Exception($"{message}: expected {typeof(TException).Name}, no exception was thrown");
}

string Fixture(string name)
{
    foreach (var root in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(root);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "TestFixtures", name);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
    }
    throw new FileNotFoundException("Fixture not found: " + name);
}

string NoteSignature(ChartNote note)
{
    var kind = note.RmKind?.ToString() ?? "-";
    var points = string.Join(";", (note.RmSlidePoints ?? []).Select(p => $"{p.Beat.Ticks}:{p.X}"));
    return $"{note.Beat}|{note.Lane}|{kind}|{note.RmX}|{note.RmFlickUnits}|{points}|{note.RmKeysoundHead}|{note.RmKeysoundMiddle}|{note.RmKeysoundTail}";
}

string ChartSignature(ChartDocument chart) =>
    $"{chart.KeyCount}|{chart.IsRmFree}|{chart.RmBarBegin}|{chart.Metadata.Title}|{chart.Metadata.Artist}|{chart.Metadata.Creator}|{chart.Metadata.Version}|{chart.Metadata.Bpm:R}|{chart.Metadata.AudioFile}|{chart.Metadata.BackgroundFile}|{chart.Metadata.CoverFile}\n"
    + string.Join("\n", chart.Notes.Select(NoteSignature))
    + "\n|" + string.Join(";", chart.Timing.Select(t => $"{t.Beat}|{t.Bpm:R}|{t.Delay:R}"));

ChartNote FindNote(ChartDocument chart, string beat, int? x = null, RmNoteKind? kind = null)
{
    var target = RmBeat.Parse(beat).Value;
    return chart.Notes.First(n => Math.Abs(n.Beat.Value - target) < 1e-9
        && (x == null || n.RmX == x)
        && (kind == null || n.RmKind == kind));
}

Test("RmBeat exact 1/1440 arithmetic, parsing and Malody triplet round-trip", () =>
{
    var beat = RmBeat.Parse("8:3/4");
    AssertEqual(beat, new RmBeat(8 * RmBeat.TicksPerBeat + 1080), "8:3/4 ticks");
    AssertEqual(beat.ToMalodyString(), "8:3/4", "format");
    AssertEqual(beat.Bar, 8L, "bar");
    AssertEqual(beat.Num, 3L, "num");
    AssertEqual(beat.Den, 4L, "den");
    AssertEqual(RmBeat.Parse("2.75"), RmBeat.Parse("2:3/4"), "decimal");
    AssertEqual(RmBeat.Parse("1/6"), RmBeat.FromFraction(1, 6), "fraction");
    AssertEqual(RmBeat.FromFraction(16, 16).ToMalodyString(), "1:0/1", "reduction");
    AssertEqual(RmBeat.FromJson(beat.ToJson()), beat, "json round-trip");
    Assert(RmBeat.TryParse("8:3/4", out _), "TryParse valid");
    Assert(!RmBeat.TryParse("not a beat", out _), "TryParse invalid");
    AssertEqual(RmBeatBridge.ToRmBeat(new BeatPosition(8, 3, 4)), beat, "BeatPosition -> RmBeat");
    AssertEqual(RmBeatBridge.ToBeatPosition(beat), new BeatPosition(8, 3, 4), "RmBeat -> BeatPosition");
});

Test("Width rules match the MalodyV RM editor plugins and EX RM skin", () =>
{
    CollectionEqual(RmFreeRules.LaneCenters(4), [31, 95, 159, 223], "4K centers");
    CollectionEqual(RmFreeRules.LaneCenters(5), [25, 76, 127, 178, 229], "5K centers");
    CollectionEqual(RmFreeRules.LaneCenters(6), [21, 64, 107, 150, 193, 236], "6K centers");
    AssertEqual(RmFreeRules.TapWidth(4), 60, "4K tap");
    AssertEqual(RmFreeRules.TapWidth(5), 50, "5K tap");
    AssertEqual(RmFreeRules.TapWidth(6), 40, "6K tap");
    AssertEqual(RmFreeRules.SlideWidth(4), 64, "4K slide");
    AssertEqual(RmFreeRules.SlideWidth(5), 51, "5K slide");
    AssertEqual(RmFreeRules.SlideWidth(6), 43, "6K slide");
    AssertEqual(RmFreeRules.FlickWidth(4, 3), 63, "4K flick 3 units");
    AssertEqual(RmFreeRules.FlickUnitsFromWidth(4, 63), 3, "flick units");
    AssertEqual(RmFreeRules.KeyCountFromWidth(64), 4, "64->4K");
    AssertEqual(RmFreeRules.KeyCountFromWidth(54), 5, "54->5K");
    AssertEqual(RmFreeRules.KeyCountFromWidth(43), 6, "43->6K");
    AssertEqual(RmFreeRules.KeyCountFromWidth(36), 0, "36 is not RM Free");
});

Test("Native parser imports Candy_Cat mode 7 RM into the key-editor ChartDocument", () =>
{
    var chart = MalodyMcSerializer.Load(Fixture("RMFree_CandyCat.mc"));
    Assert(chart.IsRmFree, "IsRmFree");
    AssertEqual(chart.KeyCount, 4, "K inferred from widths");
    AssertEqual(chart.Notes.Count, 676, "676 playable notes (BGM marker preserved separately)");
    AssertEqual(chart.Notes.Count(n => n.RmKind == RmNoteKind.Slide), 84, "slides");
    AssertEqual(chart.Notes.Count(n => n.RmKind is RmNoteKind.FlickLeft or RmNoteKind.FlickRight), 72, "flicks");
    AssertEqual(chart.Notes.Count(n => n.RmKind == RmNoteKind.Tap), 520, "taps");
    AssertEqual(chart.Notes.Sum(n => n.RmSlidePoints?.Count ?? 0), 201, "slide waypoints");
    AssertEqual(chart.Metadata.Title, "Candy Cat", "title");
    AssertEqual(chart.Metadata.Artist, "VOLTA", "artist");
    AssertEqual(chart.Metadata.Creator, "wildcanyon", "creator");
    AssertEqual(chart.Metadata.Version, "RM", "version");
    AssertEqual(chart.Metadata.Bpm, 170.0, "bpm");
    AssertEqual(chart.Timing.Count, 1, "timing points");
    Assert(Math.Abs(chart.Timing[0].Delay - 123.118542) < 1e-6, "RM seconds delay converted to LumaChart milliseconds");
    Assert(chart.UnknownNotes.Any(n => (int?)n["type"] == 1 && (string?)n["sound"] == "Candy_Cat.ogg"), "BGM marker preserved");
    Assert(chart.Notes.All(n => n.RmKind.HasValue), "every imported note is RM typed");

    var sliding = FindNote(chart, "71:0/1", 223, RmNoteKind.Slide);
    AssertEqual(sliding.RmSlidePoints!.Count, 2, "instant slide has 2 waypoints");
    AssertEqual(sliding.RmSlidePoints[0].Beat, RmBeat.Parse("71:0/1"), "instant point at head beat");
    AssertEqual(sliding.RmSlidePoints[0].X, 159, "instant point x = head x - 64");
    AssertEqual(sliding.RmSlidePoints[1].Beat, RmBeat.Parse("72:0/1"), "vertical point at +1 beat");
    AssertEqual(sliding.RmSlidePoints[1].X, 159, "vertical point keeps x");
    Assert(RmFreeEditingService.HasDirectionalHead(sliding, 4), "head has left direction (seg0 beat=0, dx != 0)");
    Assert(!RmFreeEditingService.HasDirectionalTail(sliding, 4), "tail has no horizontal final step");
    AssertEqual(RmFreeEditingService.DirectionalHeadSign(sliding, 4), -1, "head direction left");

    var both = FindNote(chart, "136:0/1", 223, RmNoteKind.Slide);
    CollectionEqual(both.RmSlidePoints!.Select(p => (p.Beat.Value, p.X)), [(136.0, 95), (137.0, 159), (138.0, 223)], "3-step horizontal/vertical sequence");
    AssertEqual(RmFreeEditingService.DirectionalHeadSign(both, 4), -1, "head direction left two lanes");
    AssertEqual(RmFreeEditingService.DirectionalTailSign(both, 4), 1, "tail direction right");

    var plain = FindNote(chart, "200:0/1", 159, RmNoteKind.Slide);
    Assert(!RmFreeEditingService.HasDirectionalHead(plain, 4), "plain held slide has no head direction");
    Assert(!RmFreeEditingService.HasDirectionalTail(plain, 4), "plain held slide has no tail direction");
});

Test("Native RM serialization round-trips Candy_Cat and emits Slide Free RM JSON", () =>
{
    var chart = MalodyMcSerializer.Load(Fixture("RMFree_CandyCat.mc"));
    var json = MalodyMcSerializer.Serialize(chart);
    var root = JsonNode.Parse(json)!.AsObject();
    AssertEqual((int)root["meta"]!["mode"]!, 7, "mode 7");
    AssertEqual((string)root["meta"]!["version"]!, "RM", "version");
    Assert(root["meta"]!["mode_ext"]!["column"] == null, "RM mode_ext has no key column");
    AssertEqual((int)root["meta"]!["mode_ext"]!["bar_begin"]!, 0, "bar_begin");
    var notes = root["note"]!.AsArray();
    AssertEqual(notes.Count, 677, "676 playable + 1 BGM marker");
    var playable = notes.Take(676).OfType<JsonObject>().ToList();
    Assert(playable.All(n => n["type"] == null && n["column"] == null && n["endbeat"] == null), "playable notes use Free RM shape");
    Assert(playable.All(n => n["x"] != null && n["w"] != null), "x/w present");
    var bgm = notes[676]!.AsObject();
    AssertEqual((int)bgm["type"]!, 1, "BGM marker last");
    AssertEqual((string)bgm["sound"]!, "Candy_Cat.ogg", "BGM sound");
    Assert(notes.Take(676).OfType<JsonObject>().Any(n => n["dir"] != null), "flicks keep dir");
    Assert(playable.Where(n => n["dir"] != null).All(n => n["w"]!.GetValue<int>() == 61), "4K flicks keep width 61 (60 + 1 unit)");
    Assert(playable.Where(n => n["dir"] == null && n["seg"] == null).All(n => n["w"]!.GetValue<int>() == 60), "4K taps export canonical width 60");

    var both = playable.First(n => n["beat"]!.ToJsonString() == "[136,0,4]" && n["x"]!.GetValue<int>() == 223);
    AssertEqual((int)both["w"]!, 64, "slide width 64");
    var seg = both["seg"]!.AsArray();
    AssertEqual(seg.Count, 3, "3 seg entries");
    AssertEqual(seg[0]!["beat"]!.ToJsonString(), "[0,0,1]", "head step relative beat 0");
    AssertEqual((int)seg[0]!["x"]!, -128, "head step relative x -128");
    AssertEqual(seg[1]!["beat"]!.ToJsonString(), "[1,0,1]", "second relative beat 1");
    AssertEqual((int)seg[1]!["x"]!, -64, "second relative x -64");
    AssertEqual(seg[2]!["beat"]!.ToJsonString(), "[2,0,1]", "third relative beat 2");
    Assert(seg[2]!["x"] == null, "zero relative x omitted");
    var instant = playable.First(n => n["beat"]!.ToJsonString() == "[71,0,4]" && n["x"]!.GetValue<int>() == 223);
    AssertEqual(instant["seg"]![0]!["beat"]!.ToJsonString(), "[0,0,1]", "instant seg beat relative 0");
    AssertEqual((int)instant["seg"]![0]!["x"]!, -64, "instant seg x relative -64");

    Assert(Math.Abs(root["time"]![0]!["delay"]!.GetValue<double>() - 0.123118542) < 1e-9, "delay written back in seconds");
    var roundTrip = MalodyMcSerializer.Parse(json, null, "tester");
    AssertEqual(ChartSignature(roundTrip), ChartSignature(chart), "native semantic round-trip");
    AssertEqual(MalodyMcSerializer.Serialize(roundTrip), json, "second serialization is byte-identical");
});

Test("Native orthogonal RM polyline steps are horizontal/vertical and produce head/tail directions", () =>
{
    var headBeat = new BeatPosition(4, 0, 4);
    var points = new List<(BeatPosition Beat, int X)>();
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(points, headBeat, 31, new BeatPosition(6, 0, 4), 159, out _), "vertical + horizontal step");
    CollectionEqual(points.Select(p => (p.Beat.ToString(), p.X)), [("6:0/1", 159)], "one bend node per click");
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(points, points[^1].Beat, points[^1].X, new BeatPosition(8, 0, 4), 159, out _), "vertical step");
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(points, points[^1].Beat, points[^1].X, new BeatPosition(8, 0, 4), 95, out _), "horizontal step");
    Assert(!RmFreeEditingService.TryAppendOrthogonalStep(points, points[^1].Beat, points[^1].X, new BeatPosition(8, 0, 4), 95, out _), "same point is a no-op");
    Assert(!RmFreeEditingService.TryAppendOrthogonalStep(points, points[^1].Beat, points[^1].X, new BeatPosition(7, 0, 4), 95, out var backwards), "earlier beat rejected");
    Assert(backwards != null, "backwards message present");

    // Only bends and the tail remain: same-beat horizontal clicks moved the
    // bend and the vertical extension reused the tail instead of adding nodes.
    AssertEqual(points.Count, 2, "redundant stops merged while drawing");

    var note = RmFreeEditingService.CreateRmSlide(0, headBeat, 4, points);
    Assert(!RmFreeEditingService.HasDirectionalHead(note, 4), "first step vertical => no head arrow");
    Assert(RmFreeEditingService.HasDirectionalTail(note, 4), "last step horizontal => directional tail");
    AssertEqual(RmFreeEditingService.DirectionalTailSign(note, 4), -1, "tail arrow points left");
    AssertEqual(note.EndBeat, new BeatPosition(8, 0, 4), "EndBeat tracks last waypoint");

    // Head direction: horizontal step at the head beat, then a vertical hold.
    var headFirst = new List<(BeatPosition Beat, int X)>();
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(headFirst, headBeat, 31, headBeat, 223, out _), "head horizontal step");
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(headFirst, headFirst[^1].Beat, headFirst[^1].X, new BeatPosition(6, 0, 4), 223, out _), "vertical step");
    var headDirected = RmFreeEditingService.CreateRmSlide(0, headBeat, 4, headFirst);
    Assert(RmFreeEditingService.HasDirectionalHead(headDirected, 4), "horizontal first => directional head");
    AssertEqual(RmFreeEditingService.DirectionalHeadSign(headDirected, 4), 1, "head direction right");
    Assert(!RmFreeEditingService.HasDirectionalTail(headDirected, 4), "vertical last => plain tail");

    var chart = BuildRmDocument();
    chart.Notes.Add(headDirected);
    var json = MalodyMcSerializer.Serialize(chart);
    var root = JsonNode.Parse(json)!.AsObject();
    var exported = root["note"]!.AsArray().OfType<JsonObject>().First(n => n["seg"] != null);
    AssertEqual(exported["seg"]![0]!["beat"]!.ToJsonString(), "[0,0,1]", "head step exports at relative beat 0");
    AssertEqual((int)exported["seg"]![0]!["x"]!, 192, "head step exports relative x +192");
    AssertEqual(exported["seg"]![1]!["beat"]!.ToJsonString(), "[2,0,1]", "vertical hold exports at +2 beats");
    AssertEqual((int)exported["seg"]![1]!["x"]!, 192, "vertical hold keeps x delta");
    var reparsed = MalodyMcSerializer.Parse(json, null, "tester");
    AssertEqual(ChartSignature(reparsed), ChartSignature(chart), "orthogonal slide round-trip");
});

Test("Flick and straight-slide placement exports 4K/5K/6K Tap, Flick and Slide width codes", () =>
{
    foreach (var keyCount in new[] { 4, 5, 6 })
    {
        var centers = RmFreeRules.LaneCenters(keyCount);
        var chart = BuildRmDocument(keyCount);
        chart.Notes.Add(new ChartNote { Beat = new BeatPosition(0, 0, 1), Lane = 0, RmKind = RmNoteKind.Tap, RmX = centers[0] });
        chart.Notes.Add(new ChartNote { Beat = new BeatPosition(1, 0, 1), Lane = 1, RmKind = RmNoteKind.FlickRight, RmX = centers[1], RmFlickUnits = 2 });
        chart.Notes.Add(new ChartNote { Beat = new BeatPosition(2, 0, 1), Lane = keyCount - 1, RmKind = RmNoteKind.FlickLeft, RmX = centers[^1], RmFlickUnits = 1 });
        var straight = RmFreeEditingService.CreateRmStraightSlide(0, new BeatPosition(3, 0, 1), new BeatPosition(4, 0, 1), keyCount);
        straight.RmX = centers[0];
        straight.RmSlidePoints![0].X = centers[0];
        chart.Notes.Add(straight);

        var json = MalodyMcSerializer.Serialize(chart);
        var root = JsonNode.Parse(json)!.AsObject();
        var notes = root["note"]!.AsArray().OfType<JsonObject>().ToList();
        AssertEqual(notes.Count, 4, "4 notes");
        CollectionEqual(notes.Select(n => (int)n["w"]!), new[] { RmFreeRules.TapWidth(keyCount), RmFreeRules.FlickWidth(keyCount, 2), RmFreeRules.FlickWidth(keyCount, 1), RmFreeRules.SlideWidth(keyCount) }, $"{keyCount}K width codes");
        var flickRight = notes.First(n => (int?)n["dir"] == 2);
        AssertEqual((int)flickRight["w"]!, RmFreeRules.TapWidth(keyCount) + 2, "flick right width");
        var flickLeft = notes.First(n => (int?)n["dir"] == 8);
        AssertEqual((int)flickLeft["w"]!, RmFreeRules.TapWidth(keyCount) + 1, "flick left width");
        var slideJson = notes.First(n => n["seg"] != null);
        AssertEqual(slideJson["seg"]!.AsArray().Count, 1, "straight slide has one vertical seg");
        AssertEqual(slideJson["seg"]![0]!["beat"]!.ToJsonString(), "[1,0,1]", "straight slide +1 beat");
        Assert(slideJson["seg"]![0]!["x"] == null, "straight slide zero dx omitted");

        var back = MalodyMcSerializer.Parse(json, null, "tester");
        AssertEqual(back.KeyCount, keyCount, "key count inferred from width");
        AssertEqual(ChartSignature(back), ChartSignature(chart), $"{keyCount}K round-trip");
    }
});

Test("ConvertToRmFree converts Tap/Hold in place, is undoable, and rejects 7K", () =>
{
    var document = new ChartDocument
    {
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Convert Me", Artist = "Composer", Creator = "Mapper", Version = "4K Hard", Bpm = 150, AudioFile = "song.ogg" },
        Timing =
        [
            new TimingEvent { Beat = BeatPosition.Zero, Bpm = 150, Delay = -250 },
            new TimingEvent { Beat = new BeatPosition(4, 0, 4), Bpm = 180, Delay = 500 }
        ],
        Notes =
        [
            new ChartNote { Lane = 0, Beat = new BeatPosition(1, 0, 4) },
            new ChartNote { Lane = 2, Beat = new BeatPosition(2, 0, 4), EndBeat = new BeatPosition(4, 0, 4) },
            new ChartNote { Lane = 1, Beat = new BeatPosition(5, 2, 4), EndBeat = new BeatPosition(5, 2, 4) }
        ]
    };
    document.Normalize();
    var session = new EditorSession();
    session.ReplaceDocument(document, markDirty: false);
    var originalSignature = ChartSignature(session.Document);
    Assert(!session.Document.IsRmFree, "key chart before conversion");
    session.Mutate(doc => Assert(RmFreeEditingService.ConvertToRmFree(doc), "conversion reported a change"));
    Assert(session.Document.IsRmFree, "native document is RM Free");
    var tap = FindNote(session.Document, "1:0/1", 31, RmNoteKind.Tap);
    AssertEqual(tap.Lane, 0, "tap lane");
    var hold = FindNote(session.Document, "2:0/1", 159, RmNoteKind.Slide);
    AssertEqual(hold.RmSlidePoints!.Count, 1, "hold -> straight slide with one waypoint");
    AssertEqual(hold.RmSlidePoints[0].Beat, RmBeat.Parse("4:0/1"), "hold tail beat");
    AssertEqual(hold.RmSlidePoints[0].X, 159, "hold tail x");
    Assert(!RmFreeEditingService.HasDirectionalHead(hold, 4), "straight slide head plain");
    Assert(!RmFreeEditingService.HasDirectionalTail(hold, 4), "straight slide tail plain");
    var zeroLength = FindNote(session.Document, "5:1/2", 95, RmNoteKind.Tap);
    AssertEqual(zeroLength.RmKind, RmNoteKind.Tap, "zero-length hold becomes tap");

    var json = MalodyMcSerializer.Serialize(session.Document);
    var root = JsonNode.Parse(json)!.AsObject();
    AssertEqual((int)root["meta"]!["mode"]!, 7, "converted chart saves as mode 7");
    Assert(Math.Abs(root["time"]![0]!["delay"]!.GetValue<double>() - (-0.25)) < 1e-9, "first delay seconds");
    Assert(Math.Abs(root["time"]![1]!["delay"]!.GetValue<double>() - 0.5) < 1e-9, "later delay seconds");
    var back = MalodyMcSerializer.Parse(json, null, "tester");
    AssertEqual(ChartSignature(back), ChartSignature(session.Document), "converted chart native round-trip");

    Assert(session.Undo(), "undo returns key chart");
    Assert(!session.Document.IsRmFree, "undo restores key mode");
    AssertEqual(ChartSignature(session.Document), originalSignature, "undo restores key chart contents");

    var seven = new ChartDocument { KeyCount = 7 };
    Throws<NotSupportedException>(() => RmFreeEditingService.ConvertToRmFree(seven), "7K conversion rejected");
});

Test("Native RM placement and nudge keep slide waypoints synchronized", () =>
{
    var session = new EditorSession();
    session.ReplaceDocument(BuildRmDocument(), markDirty: false);
    session.SnapDivision = 4;
    var headBeat = new BeatPosition(1, 0, 4);
    var waypoints = new List<(BeatPosition Beat, int X)>();
    RmFreeEditingService.TryAppendOrthogonalStep(waypoints, headBeat, 31, headBeat, 159, out _);
    RmFreeEditingService.TryAppendOrthogonalStep(waypoints, waypoints[^1].Beat, waypoints[^1].X, new BeatPosition(2, 0, 4), 159, out _);
    var id = RmFreeEditingService.PlaceRmSlide(session, 0, headBeat, waypoints);
    Assert(id.HasValue, "place RM slide");
    Assert(session.Selection.Contains(id!.Value), "new slide selected");
    var placed = session.Document.Notes.Single(n => n.Id == id.Value);
    AssertEqual(placed.RmKind, RmNoteKind.Slide, "placed kind");
    AssertEqual(placed.RmSlidePoints!.Count, 2, "placed points");
    AssertEqual(placed.Beat, headBeat, "placed head beat");
    Assert(RmFreeEditingService.HasDirectionalHead(placed, 4), "placed head directional");
    Assert(!RmFreeEditingService.HasDirectionalTail(placed, 4), "placed tail plain");
    var duplicate = RmFreeEditingService.PlaceRmSlide(session, 0, headBeat, waypoints);
    Assert(!duplicate.HasValue, "same head rejected as duplicate");

    var serial = session.ChangeSerial;
    AssertEqual(BasicChartEditingService.NudgeSelection(session, 1), 1, "nudge moved the selected slide");
    Assert(session.ChangeSerial != serial, "nudge is a mutation");
    var nudged = session.Document.Notes.Single(n => n.Id == id.Value);
    AssertEqual(nudged.Beat, new BeatPosition(1, 1, 4), "head nudged by 1/4");
    AssertEqual(nudged.RmSlidePoints![0].Beat, RmBeat.Parse("1:1/4"), "head waypoint nudged");
    AssertEqual(nudged.RmSlidePoints[1].Beat, RmBeat.Parse("2:1/4"), "tail waypoint nudged");
    AssertEqual(nudged.RmSlidePoints[1].X, 159, "x unchanged by beat nudge");
    Assert(session.Undo(), "undo nudge");
    AssertEqual(session.Document.Notes.Single(n => n.Id == id.Value).Beat, headBeat, "nudge undone");
    Assert(session.Undo(), "undo placement");
    Assert(session.Document.Notes.Count == 0, "placement undone");
});

Test("Unsupported Malody modes and non-RM mode 7 charts are still rejected, key charts still parse", () =>
{
    var keyChart = "{\"meta\":{\"mode\":0,\"version\":\"4K\",\"mode_ext\":{\"column\":4},\"song\":{\"title\":\"k\",\"file\":\"a.ogg\",\"bpm\":120}},\"time\":[{\"beat\":[0,0,1],\"bpm\":120}],\"note\":[{\"beat\":[0,0,4],\"column\":0}]}";
    var key = MalodyMcSerializer.Parse(keyChart, null, "tester");
    Assert(!key.IsRmFree && key.Notes.Count == 1, "mode 0 key chart still parses as key chart");
    var otherSlide = "{\"meta\":{\"mode\":7,\"version\":\"SL\",\"song\":{\"title\":\"s\",\"file\":\"a.ogg\",\"bpm\":120}},\"time\":[{\"beat\":[0,0,1],\"bpm\":120}],\"note\":[{\"beat\":[0,0,4],\"x\":128,\"w\":36}]}";
    Throws<NotSupportedException>(() => MalodyMcSerializer.Parse(otherSlide, null, "tester"), "non-RM width 36 rejected");
    var type4 = "{\"meta\":{\"mode\":7,\"version\":\"SL\",\"song\":{\"title\":\"s\",\"file\":\"a.ogg\",\"bpm\":120}},\"note\":[{\"beat\":[0,0,4],\"x\":128,\"w\":54,\"type\":4}]}";
    Throws<NotSupportedException>(() => MalodyMcSerializer.Parse(type4, null, "tester"), "non-RM note type 4 rejected");
    var mode5 = "{\"meta\":{\"mode\":5},\"note\":[]}";
    Throws<NotSupportedException>(() => MalodyMcSerializer.Parse(mode5, null, "tester"), "mode 5 rejected");
});

Test("Unknown meta/song/mode_ext/root/note fields survive native RM round-trip", () =>
{
    var json = "{\"meta\":{\"id\":0,\"creator\":\"c\",\"version\":\"RM\",\"mode\":7,\"song\":{\"title\":\"t\",\"artist\":\"a\",\"file\":\"\",\"bpm\":120,\"titleorg\":\"orig\"},\"mode_ext\":{\"bar_begin\":2,\"extra\":true},\"customMeta\":42},\"time\":[{\"beat\":[0,0,1],\"bpm\":120,\"delay\":0}],\"note\":[{\"beat\":[0,0,4],\"x\":31,\"w\":60,\"customFlag\":7}],\"extra\":{\"origin\":\"fixture\"}}";
    var chart = MalodyMcSerializer.Parse(json, null, "tester");
    Assert(chart.IsRmFree, "IsRmFree");
    AssertEqual(chart.RmBarBegin, 2, "bar_begin");
    AssertEqual(chart.Notes.Count, 1, "one note");
    AssertEqual((int)chart.Notes[0].UnknownData!["customFlag"]!, 7, "note extra parsed");
    var round = MalodyMcSerializer.Serialize(chart);
    var root = JsonNode.Parse(round)!.AsObject();
    AssertEqual((int)root["meta"]!["customMeta"]!, 42, "meta extra preserved");
    AssertEqual((string)root["meta"]!["song"]!["titleorg"]!, "orig", "song extra preserved");
    AssertEqual((bool)root["meta"]!["mode_ext"]!["extra"]!, true, "mode_ext extra preserved");
    AssertEqual((int)root["meta"]!["mode_ext"]!["bar_begin"]!, 2, "bar_begin preserved");
    AssertEqual((string)root["extra"]!["origin"]!, "fixture", "root extra preserved");
    var note = root["note"]!.AsArray()[0]!.AsObject();
    AssertEqual((int)note["customFlag"]!, 7, "note extra preserved");
    Assert(note["column"] == null, "no column added to RM note");
    AssertEqual(MalodyMcSerializer.Parse(round, null, "tester").RmBarBegin, 2, "bar_begin after reparse");
});

Test("RM dummy in key mode is not emitted with RM fields unless IsRmFree is set", () =>
{
    var key = new ChartDocument
    {
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Key", Artist = "A", Creator = "C", Version = "4K", Bpm = 120, AudioFile = "" },
        Notes = [new ChartNote { Lane = 1, Beat = new BeatPosition(1, 0, 4) }]
    };
    var root = JsonNode.Parse(MalodyMcSerializer.Serialize(key))!.AsObject();
    AssertEqual((int)root["meta"]!["mode"]!, 0, "key mode");
    var note = root["note"]!.AsArray()[0]!.AsObject();
    AssertEqual((int)note["column"]!, 1, "column present in key mode");
    Assert(note["x"] == null && note["w"] == null && note["seg"] == null, "no RM fields in key mode");
});

Test("RMS validator allows crossing RM slides but flags exact beat+x duplicates; key validator is unchanged", () =>
{
    var rmLanes = BuildRmDocument();
    var slideA = RmFreeEditingService.CreateRmSlide(0, new BeatPosition(0, 0, 1), 4,
        [(new BeatPosition(2, 0, 1), 31), (new BeatPosition(2, 0, 1), 223), (new BeatPosition(4, 0, 1), 223)]);
    var slideB = RmFreeEditingService.CreateRmSlide(3, new BeatPosition(0, 0, 1), 4,
        [(new BeatPosition(2, 0, 1), 223), (new BeatPosition(4, 0, 1), 223)]);
    rmLanes.Notes.Add(slideA);
    rmLanes.Notes.Add(slideB);
    Assert(ChartValidator.Validate(rmLanes).Count == 0, "different x / crossing slides are valid in RM Free");
    rmLanes.Notes.Add(new ChartNote { Beat = new BeatPosition(0, 0, 1), Lane = 0, RmKind = RmNoteKind.Tap, RmX = 31 });
    var issues = ChartValidator.Validate(rmLanes);
    Assert(issues.Count == 1 && issues[0].Kind == ChartIssueKind.OverlappingNotes, "same beat + x duplicate is flagged");

    var key = new ChartDocument
    {
        KeyCount = 4,
        Notes =
        [
            new ChartNote { Lane = 1, Beat = new BeatPosition(0, 0, 1) },
            new ChartNote { Lane = 1, Beat = new BeatPosition(0, 0, 1) }
        ]
    };
    Assert(ChartValidator.Validate(key).Count == 1, "key-mode overlap validation still works");
});

Test("RM Free converts back to Key mode: slides become LNs, Flick/Tap become ordinary notes, undoable", () =>
{
    var session = new EditorSession();
    var document = new ChartDocument
    {
        KeyCount = 4,
        Notes =
        [
            new ChartNote { Lane = 0, Beat = new BeatPosition(0, 0, 1) },
            new ChartNote { Lane = 2, Beat = new BeatPosition(1, 0, 1), EndBeat = new BeatPosition(2, 0, 1) }
        ]
    };
    document.Normalize();
    session.ReplaceDocument(document, markDirty: false);
    session.Mutate(d => Assert(RmFreeEditingService.ConvertToRmFree(d), "key -> RM"));
    session.Mutate(d =>
    {
        d.Notes.Add(RmFreeEditingService.CreateRmNote(0, new BeatPosition(3, 0, 1), RmNoteKind.FlickLeft, 4, 3));
        // Horizontal-only slide at beat 4: head lane 2 (x159) jumps right to lane 3 (x223).
        d.Notes.Add(RmFreeEditingService.CreateRmSlide(2, new BeatPosition(4, 0, 1), 4,
            [(new BeatPosition(4, 0, 1), 223)]));
        // Staircase at beat 5: head lane 1 (x95) -> horizontal right (x159) -> vertical
        // to beat 6 -> horizontal left (x31) -> vertical to beat 7 -> horizontal tail (x95).
        d.Notes.Add(RmFreeEditingService.CreateRmSlide(1, new BeatPosition(5, 0, 1), 4,
        [
            (new BeatPosition(5, 0, 1), 159),
            (new BeatPosition(6, 0, 1), 159),
            (new BeatPosition(6, 0, 1), 31),
            (new BeatPosition(7, 0, 1), 31),
            (new BeatPosition(7, 0, 1), 95)
        ]));
    });
    var rmSignature = ChartSignature(session.Document);
    Assert(session.Document.IsRmFree, "RM before converting back");
    session.Mutate(d => Assert(RmFreeEditingService.ConvertToKeyMode(d), "RM -> key"));
    Assert(!session.Document.IsRmFree, "key mode after converting back");
    Assert(session.Document.Notes.All(note => note.RmKind == null && note.RmX == -1 &&
        note.RmSlidePoints == null && note.RmKeysoundHead && note.RmKeysoundMiddle && note.RmKeysoundTail),
        "all RM-specific fields cleared");
    var hold = session.Document.Notes.Single(note => Math.Abs(note.Beat.Value - 1) < 1e-9);
    Assert(hold.IsHold && hold.Lane == 2 && hold.EndBeat == new BeatPosition(2, 0, 1), "key hold remains an LN at its lane");
    var flick = session.Document.Notes.Single(note => Math.Abs(note.Beat.Value - 3) < 1e-9);
    Assert(!flick.IsHold && flick.Lane == 0, "Flick becomes an ordinary tap at its nearest lane");
    var horizontalOnly = session.Document.Notes.Single(note => Math.Abs(note.Beat.Value - 4) < 1e-9);
    Assert(!horizontalOnly.IsHold && horizontalOnly.Lane == 2, "horizontal-only slide becomes a tap at its head lane");
    var staircase = session.Document.Notes.Single(note => Math.Abs(note.Beat.Value - 5) < 1e-9);
    Assert(staircase.IsHold && staircase.Lane == 1 && staircase.EndBeat == new BeatPosition(7, 0, 1),
        "staircase becomes an LN from head to tail at head lane");

    var keyJson = MalodyMcSerializer.Serialize(session.Document);
    var keyRoot = JsonNode.Parse(keyJson)!.AsObject();
    Assert(keyRoot["meta"]!["mode"] == null || (int)keyRoot["meta"]!["mode"]! == 0, "back conversion serializes as key mode");
    var keyBack = MalodyMcSerializer.Parse(keyJson, null, "tester");
    AssertEqual(keyBack.KeyCount, 4, "key chart round-trip");
    AssertEqual(keyBack.Notes.Count, 5, "all five notes survive key serialization");

    Assert(session.Undo(), "undo back conversion");
    Assert(session.Document.IsRmFree, "undo restores RM Free");
    AssertEqual(ChartSignature(session.Document), rmSignature, "undo restores the exact RM chart");
});

Test("Polyline Key-sound switches gate horizontal head/middle/tail steps independently", () =>
{
    var staircase = RmFreeEditingService.CreateRmSlide(0, new BeatPosition(0, 0, 1), 4,
    [
        (new BeatPosition(0, 0, 1), 159), // horizontal head
        (new BeatPosition(1, 0, 1), 159), // vertical
        (new BeatPosition(1, 0, 1), 95),  // horizontal middle
        (new BeatPosition(2, 0, 1), 95),  // vertical
        (new BeatPosition(2, 0, 1), 31)   // horizontal tail
    ]);
    var all = RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4);
    CollectionEqual(all.Select(step => (step.Beat.Value, step.Part)),
        new[] { (0.0, RmSlideKeysoundPart.HorizontalHead), (1.0, RmSlideKeysoundPart.HorizontalMiddle), (2.0, RmSlideKeysoundPart.HorizontalTail) },
        "all three switches on");
    staircase.RmKeysoundHead = false;
    CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => step.Part),
        new[] { RmSlideKeysoundPart.HorizontalMiddle, RmSlideKeysoundPart.HorizontalTail }, "head off");
    staircase.RmKeysoundHead = true;
    staircase.RmKeysoundMiddle = false;
    CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => step.Part),
        new[] { RmSlideKeysoundPart.HorizontalHead, RmSlideKeysoundPart.HorizontalTail }, "middle off");
    staircase.RmKeysoundMiddle = true;
    staircase.RmKeysoundTail = false;
    CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => step.Part),
        new[] { RmSlideKeysoundPart.HorizontalHead, RmSlideKeysoundPart.HorizontalMiddle }, "tail off");
    staircase.RmKeysoundHead = false;
    staircase.RmKeysoundMiddle = false;
    AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Count, 0, "all horizontal switches off");

    // A horizontal-only slide is both the head and the tail step.
    var single = RmFreeEditingService.CreateRmSlide(0, new BeatPosition(4, 0, 1), 4,
        [(new BeatPosition(4, 0, 1), 159)]);
    AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Count, 1, "single horizontal step plays once");
    single.RmKeysoundHead = false;
    Assert(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Single().Part == RmSlideKeysoundPart.HorizontalTail,
        "single step remains allowed by tail switch");
    single.RmKeysoundHead = true;
    single.RmKeysoundTail = false;
    AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Count, 1, "single step allowed by head switch");
    single.RmKeysoundHead = false;
    AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Count, 0, "single step disabled by both switches");

    // Last step vertical: the horizontal before it is a middle step, not a tail.
    var verticalTail = RmFreeEditingService.CreateRmSlide(1, new BeatPosition(8, 0, 1), 4,
    [
        (new BeatPosition(8, 0, 1), 159),
        (new BeatPosition(9, 0, 1), 95),
        (new BeatPosition(10, 0, 1), 95)
    ]);
    var noTail = RmFreeEditingService.GetSlideKeysoundSteps(verticalTail, 4);
    CollectionEqual(noTail.Select(step => (step.Beat.Value, step.Part)),
        new[] { (8.0, RmSlideKeysoundPart.HorizontalHead), (9.0, RmSlideKeysoundPart.HorizontalMiddle) },
        "vertical tail does not consume the tail switch");
    AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(
        RmFreeEditingService.CreateRmStraightSlide(0, new BeatPosition(12, 0, 1), new BeatPosition(13, 0, 1), 4), 4).Count,
        0, "straight vertical slide has no horizontal keysound events");

    // Round-trip through the native RM serializer (omitted when true, ksh/ksm/kst=0 when off).
    var chart = BuildRmDocument();
    staircase.RmKeysoundHead = true;
    staircase.RmKeysoundMiddle = false;
    staircase.RmKeysoundTail = false;
    chart.Notes.Add(staircase);
    chart.Normalize();
    var json = MalodyMcSerializer.Serialize(chart);
    var root = JsonNode.Parse(json)!.AsObject();
    var exported = root["note"]!.AsArray().OfType<JsonObject>().Single(n => n["seg"] != null);
    Assert(!exported.ContainsKey("ksh"), "true head switch is omitted");
    AssertEqual((int)exported["ksm"]!, 0, "middle switch exports 0");
    AssertEqual((int)exported["kst"]!, 0, "tail switch exports 0");
    var parsed = MalodyMcSerializer.Parse(json, null, "tester");
    var reimported = parsed.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(reimported.RmKeysoundHead && !reimported.RmKeysoundMiddle && !reimported.RmKeysoundTail, "switches survive native round-trip");
    AssertEqual(ChartSignature(parsed), ChartSignature(chart), "flagged slide round-trip signature");

    reimported.RmKeysoundMiddle = true;
    reimported.RmKeysoundTail = true;
    var allOn = JsonNode.Parse(MalodyMcSerializer.Serialize(parsed))!.AsObject()["note"]!.AsArray()
        .OfType<JsonObject>().Single(n => n["seg"] != null);
    Assert(!allOn.ContainsKey("ksh") && !allOn.ContainsKey("ksm") && !allOn.ContainsKey("kst"), "all-true switches emit no extra fields");
});

Test("Key round-trip keeps RM-specific backup, polyline deletion merges nodes, and bounds validator flags Flick", () =>
{
    var chart = BuildRmDocument();
    var flick = RmFreeEditingService.CreateRmNote(0, new BeatPosition(1, 0, 1), RmNoteKind.FlickRight, 4, 2);
    chart.Notes.Add(flick);
    var poly = RmFreeEditingService.CreateRmSlide(1, new BeatPosition(2, 0, 1), 4,
    [
        (new BeatPosition(2, 0, 1), 159),
        (new BeatPosition(3, 0, 1), 159),
        (new BeatPosition(3, 0, 1), 95)
    ]);
    poly.RmKeysoundTail = false;
    chart.Notes.Add(poly);
    chart.Notes.Add(RmFreeEditingService.CreateRmNote(2, new BeatPosition(4, 0, 1), RmNoteKind.Tap, 4));
    chart.Normalize();
    Assert(RmFreeEditingService.ConvertToKeyMode(chart), "RM -> key");
    Assert(chart.Notes.All(n => n.RmKind == null), "key view hides RM fields");
    Assert(chart.Notes.All(n => n.UnknownData?["luma_rm"] is JsonObject), "RM backup is stored on every converted note");
    var keyJson = MalodyMcSerializer.Serialize(chart);
    var keyRoot = JsonNode.Parse(keyJson)!.AsObject();
    Assert(keyRoot["note"]!.AsArray().OfType<JsonObject>().Any(n => n["luma_rm"] is JsonObject), "key mc carries luma_rm backup");
    var reloaded = MalodyMcSerializer.Parse(keyJson, null, "tester");
    Assert(RmFreeEditingService.ConvertToRmFree(reloaded), "key -> RM again");
    var restoredFlick = reloaded.Notes.Single(n => Math.Abs(n.Beat.Value - 1) < 1e-9);
    AssertEqual(restoredFlick.RmKind, RmNoteKind.FlickRight, "Flick type restored");
    AssertEqual(restoredFlick.RmFlickUnits, 2, "Flick distance restored");
    var restoredPoly = reloaded.Notes.Single(n => Math.Abs(n.Beat.Value - 2) < 1e-9);
    AssertEqual(restoredPoly.RmKind, RmNoteKind.Slide, "polyline type restored");
    AssertEqual(restoredPoly.RmSlidePoints!.Count, 2, "polyline waypoints restored and redundant stops merged");
    AssertEqual(restoredPoly.RmSlidePoints[1].X, 95, "polyline shape restored");
    Assert(!restoredPoly.RmKeysoundTail, "polyline keysound switch restored");

    // Removing the middle point C from A,B,C,D,E merges D (same beat as E)
    // and B (equal-X run), leaving only A and E without a stale middle node.
    var points = new List<RmSlidePoint>
    {
        new() { Beat = RmBeat.Parse("1:0/1"), X = 159 },
        new() { Beat = RmBeat.Parse("1:1/2"), X = 159 },
        new() { Beat = RmBeat.Parse("1:1/1"), X = 223 },
        new() { Beat = RmBeat.Parse("1:1/1"), X = 159 }
    };
    var removed = RmFreeEditingService.SimplifySlidePoints(points, RmBeat.Parse("0:0/1"), 95);
    Assert(removed >= 2 && points.Count == 2, "collinear / same-beat points collapse");
    AssertEqual(points[^1].X, 159, "merged body reaches the tail x");

    var bounds = BuildRmDocument();
    bounds.Notes.Add(RmFreeEditingService.CreateRmNote(3, new BeatPosition(0, 0, 1), RmNoteKind.FlickRight, 4, 1));
    var issues = ChartValidator.Validate(bounds);
    Assert(issues.Any(issue => issue.Kind == ChartIssueKind.OutOfBounds), "out-of-bounds Flick is flagged");
    bounds.Notes.Clear();
    bounds.Notes.Add(RmFreeEditingService.CreateRmNote(1, new BeatPosition(0, 0, 1), RmNoteKind.FlickRight, 4, 2));
    Assert(!ChartValidator.Validate(bounds).Any(issue => issue.Kind == ChartIssueKind.OutOfBounds), "in-bounds Flick is accepted");
});

Test("RM Flick and polyline copy/paste offsets waypoints; mirror flips Flick and polyline X", () =>
{
    var chart = BuildRmDocument();
    var flick = RmFreeEditingService.CreateRmNote(0, new BeatPosition(1, 0, 1), RmNoteKind.FlickRight, 4, 2);
    chart.Notes.Add(flick);
    var poly = RmFreeEditingService.CreateRmSlide(1, new BeatPosition(2, 0, 1), 4,
    [
        (new BeatPosition(2, 0, 1), 159),
        (new BeatPosition(3, 0, 1), 159),
        (new BeatPosition(3, 0, 1), 95)
    ]);
    chart.Notes.Add(poly);
    chart.Normalize();
    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    var ids = session.Document.Notes.Select(note => note.Id).ToArray();
    var clipboard = MixedSelectionEditingService.Copy(session, ids, []);
    var pasted = MixedSelectionEditingService.Paste(session, clipboard, new BeatPosition(4, 0, 1));
    AssertEqual(pasted.NoteCount, 2, "two RM notes pasted");
    var pastedFlick = session.Document.Notes.Single(n => n.Beat == new BeatPosition(4, 0, 1));
    AssertEqual(pastedFlick.RmKind, RmNoteKind.FlickRight, "pasted Flick keeps type");
    AssertEqual(pastedFlick.RmFlickUnits, 2, "pasted Flick keeps distance");
    AssertEqual(pastedFlick.RmX, 31, "pasted Flick keeps X");
    var pastedPoly = session.Document.Notes.Single(n => n.Beat == new BeatPosition(5, 0, 1));
    AssertEqual(pastedPoly.RmSlidePoints!.Count, 2, "pasted polyline keeps bends with redundant stops merged");
    AssertEqual(pastedPoly.RmSlidePoints[0].Beat, RmBeat.Parse("5:0/1"), "first waypoint shifted with head");
    AssertEqual(pastedPoly.RmSlidePoints[1].Beat, RmBeat.Parse("6:0/1"), "last waypoint shifted with head");
    AssertEqual(pastedPoly.RmSlidePoints[1].X, 95, "pasted polyline keeps shape");

    session.Selection.Clear();
    session.Selection.UnionWith(pasted.NoteIds);
    AssertEqual(NoteMirrorEditingService.MirrorSelection(session, session.Selection), 2, "mirror both pasted RM notes");
    var mirroredFlick = session.Document.Notes.Single(n => n.Id == pastedFlick.Id);
    AssertEqual(mirroredFlick.RmKind, RmNoteKind.FlickLeft, "mirrored Flick flips direction");
    AssertEqual(mirroredFlick.RmX, 224, "mirrored Flick X is reflected");
    var mirroredPoly = session.Document.Notes.Single(n => n.Id == pastedPoly.Id);
    AssertEqual(mirroredPoly.RmX, 160, "mirrored polyline head X is reflected");
    AssertEqual(mirroredPoly.RmSlidePoints![0].X, 96, "mirrored polyline waypoint X is reflected");
    AssertEqual(mirroredPoly.RmSlidePoints[1].X, 160, "mirrored polyline tail X is reflected");
});

Test("RM export fills the BGM marker offset from the timing delay in milliseconds", () =>
{
    var chart = BuildRmDocument();
    chart.Metadata.AudioFile = "song.ogg";
    chart.Timing[0].Delay = 123.4;
    var root = JsonNode.Parse(MalodyMcSerializer.Serialize(chart))!.AsObject();
    var bgm = root["note"]!.AsArray().OfType<JsonObject>().Single(n => (int?)n["type"] == 1);
    AssertEqual((int)bgm["offset"]!, 123, "BGM offset is filled in ms from timing delay");
});

Test("4KSP Kai_.mcz parses notes/timing/VSM/text and re-exports a playable vivid package", () =>
{
    const string source = @"D:\Steam\steamapps\common\MalodyV\.buffer\Kai_.mcz";
    if (!File.Exists(source))
    {
        Console.WriteLine("SKIP  4KSP test source Kai_.mcz not found");
        return;
    }
    Assert(VividChartSerializer.IsVividArchive(source), "Kai_.mcz is detected as a 4KSP archive");
    var chart = VividChartSerializer.ImportMcz(source);
    Assert(chart.IsVivid4Ksp, "imported as 4KSP mode");
    AssertEqual(chart.KeyCount, 4, "4KSP is 4K");
    AssertEqual(chart.Notes.Count, 1301, "all vivid notes imported");
    AssertEqual(chart.Notes.Count(n => n.VividType == 0), 733, "type 0 taps");
    AssertEqual(chart.Notes.Count(n => n.VividType == 1), 253, "type 1 wide notes");
    AssertEqual(chart.Notes.Count(n => n.VividType == 2), 315, "type 2 holds");
    AssertEqual(chart.Metadata.Title, "Kai_", "title from info.json");
    AssertEqual(chart.Metadata.Artist, "Essbee", "artist from info.json");
    AssertEqual(chart.Metadata.Creator, "001Creeper_", "slot 4 designer");
    Assert(Math.Abs(chart.Metadata.Bpm - 193) < 0.001, "193 BPM imported");
    Assert(chart.Vivid!.VsmRaw.Contains("velocity"), "VSM effects preserved");
    AssertEqual(chart.Vivid.TextFiles.Count, 5, "storyboard text files preserved");
    Assert(chart.Vivid.VscEntry.EndsWith("encore.vsc", StringComparison.OrdinalIgnoreCase), "encore chart selected");

    // Edit: add a tap in lane 1, then export and re-import.
    chart.Notes.Add(new ChartNote
    {
        Lane = 1,
        Beat = BeatPosition.FromDouble(12),
        VividType = 0
    });
    var temp = Path.Combine(Path.GetTempPath(), "luma_vivid_test_" + Guid.NewGuid().ToString("N") + ".mcz");
    try
    {
        VividChartSerializer.ExportMcz(chart, temp);
        using (var zip = ZipFile.OpenRead(temp))
        {
            var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert(names.Contains("0/encore.vsc"), "export contains encore.vsc");
            Assert(names.Contains("0/encore.vsm"), "export contains encore.vsm");
            Assert(names.Contains("0/info.json"), "export contains info.json");
            Assert(names.Contains("0/music.audio.ogg"), "export contains song audio");
            Assert(names.Contains("0/jacket.jpg"), "export contains jacket");
            Assert(names.Contains("0/ENCORE_text_0.txt"), "export contains storyboard text");
        }
        var roundTrip = VividChartSerializer.ImportMcz(temp);
        AssertEqual(roundTrip.Notes.Count, 1302, "edited note survives round-trip");
        AssertEqual(roundTrip.Notes.Count(n => n.VividType == 2), 315, "holds survive round-trip");
        AssertEqual(roundTrip.Notes.Count(n => n.VividType == 1), 253, "wide notes survive round-trip");
        AssertEqual(roundTrip.Vivid!.TextFiles.Count, 5, "text files survive round-trip");
        Assert(roundTrip.Vivid.VsmRaw.Contains("velocity"), "VSM survives round-trip");
        AssertEqual(roundTrip.Notes[0].Lane, chart.Notes[0].Lane, "lane order survives round-trip");
        Assert(roundTrip.Notes.Any(n => n.Lane == 1 && n.VividType == 0 &&
                                        Math.Abs(n.Beat.Value - 12) < 0.002), "added tap exported at beat 12");
    }
    finally
    {
        if (File.Exists(temp)) File.Delete(temp);
    }
});

Test("4KSP default wrapper persists Vivid payload and VividType through native MC round-trip", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Vivid Test", Artist = "Tester", Creator = "me", Bpm = 150 },
        IsVivid4Ksp = true
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Notes.Add(new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(1), VividType = 0 });
    chart.Notes.Add(new ChartNote
    {
        Lane = 0,
        Beat = BeatPosition.FromDouble(2),
        EndBeat = BeatPosition.FromDouble(3),
        VividType = 2
    });
    chart.Normalize();
    var json = MalodyMcSerializer.Serialize(chart);
    Assert(json.Contains("_luma_vivid"), "wrapper embeds vivid payload");
    var parsed = MalodyMcSerializer.Parse(json);
    Assert(parsed.IsVivid4Ksp, "wrapper reopens in 4KSP mode");
    AssertEqual(parsed.KeyCount, 4, "wrapper keeps 4 keys");
    AssertEqual(parsed.Notes.Count, 2, "wrapper keeps notes");
    AssertEqual(parsed.Notes.Count(n => n.VividType == 2), 1, "wrapper keeps hold type");
    Assert(parsed.Vivid != null && parsed.Vivid.VscEntry.EndsWith("encore.vsc", StringComparison.OrdinalIgnoreCase),
        "wrapper keeps vivid payload");
});

Test("4KSP Luma-only styles keep local metadata and export MalodyV conversions", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Vivid Styles", Artist = "Tester", Creator = "me", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    ChartNote Add(int kind, int width, int lane, double beat, double? endBeat = null, bool strict = false,
        bool mine = false, string? color = null)
    {
        var n = new ChartNote
        {
            VividType = kind,
            VividWidth = width,
            Lane = lane,
            Beat = BeatPosition.FromDouble(beat),
            VividStrict = strict,
            VividMine = mine,
            VividColor = color
        };
        if (endBeat.HasValue) n.EndBeat = BeatPosition.FromDouble(endBeat.Value);
        chart.Notes.Add(n);
        return n;
    }
    Add(0, 1, 0, 1);                                  // plain single
    Add(0, 1, 1, 2, strict: true);                    // strict single → plain single
    Add(0, 1, 2, 3, mine: true);                      // single-lane mine → type 6
    Add(0, 3, 0, 4);                                  // wide single → 3 plain singles
    Add(0, 4, 0, 5, strict: true);                    // wide strict single → 4 plain singles
    Add(0, 3, 1, 6, mine: true);                      // wide mine single → 3 plain singles
    Add(2, 1, 0, 7, 7.5);                             // normal hold
    Add(2, 1, 1, 8, 8.5, strict: true);               // strict hold → plain hold
    Add(2, 2, 0, 9, 9.5, mine: true);                 // wide mine hold → 2 plain holds
    Add(2, 3, 1, 10, 10.5, strict: true);             // wide strict hold → 3 plain holds
    Add(1, 2, 0, 11);                                 // usable 2-lane bumper
    Add(1, 2, 0, 12, strict: true);                   // usable strict bumper
    Add(1, 2, 0, 13, mine: true);                     // usable mine bumper
    Add(1, 3, 0, 14);                                 // Luma 3-lane bumper → 3 plain singles
    Add(9, 3, 0, 15);                                 // EX → strict 2-lane bumper
    Add(10, 2, 1, 16, color: "#4C8DFF");              // background decoration → deleted
    Add(0, 1, 3, 17, color: "#FF8FB8");               // colored single → plain single
    Add(1, 2, 2, 18, color: "#66D98A");               // colored bumper → plain bumper
    chart.Normalize();

    AssertEqual(chart.Notes[3].VividWidth, 3, "wide single keeps width 3 locally");
    AssertEqual(chart.Notes[4].VividWidth, 4, "wide strict single keeps width 4 locally");
    Assert(chart.Notes[4].VividStrict, "strict flag kept locally");
    Assert(chart.Notes[5].VividMine, "mine flag kept locally");
    Assert(chart.Notes[14].VividType == 9 && chart.Notes[14].VividWidth == 3, "EX keeps kind/width locally");
    Assert(chart.Notes[15].VividBackground && chart.Notes[15].VividColor == "#4C8DFF", "background keeps color locally");
    AssertEqual(chart.Notes[16].VividColor, "#FF8FB8", "custom color kept locally");

    var vsc = VividChartSerializer.SerializeVsc(chart);
    var lines = vsc.Split('\n');
    string[] LinesAt(double ms) => lines.Where(l => l.StartsWith(ms.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ",")).ToArray();
    // 120 BPM: beat 1 = 500 ms.
    CollectionEqual(LinesAt(2000).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["0:0", "0:1", "0:2"], "wide single beats 4 exports 3 ordinary singles");
    CollectionEqual(LinesAt(2500).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["0:0", "0:1", "0:2", "0:3"], "wide strict single exports 4 ordinary singles");
    CollectionEqual(LinesAt(3000).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["0:1", "0:2", "0:3"], "wide mine single exports 3 ordinary singles");
    Assert(LinesAt(1000).Single().StartsWith("1000.00,0,1,"), "strict single exports ordinary single");
    Assert(LinesAt(1500).Single().StartsWith("1500.00,6,2,"), "single mine exports type 6");
    CollectionEqual(LinesAt(4500).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["2:0", "2:1"], "wide mine hold exports 2 ordinary holds");
    CollectionEqual(LinesAt(5000).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["2:1", "2:2", "2:3"], "wide strict hold exports 3 ordinary holds");
    Assert(LinesAt(4000).Single().StartsWith("4000.00,2,1,"), "strict hold exports ordinary hold");
    Assert(LinesAt(5500).Single().StartsWith("5500.00,1,0,"), "2-lane bumper exports type 1");
    Assert(LinesAt(6000).Single().StartsWith("6000.00,8,0,"), "2-lane strict bumper exports type 8");
    Assert(LinesAt(6500).Single().StartsWith("6500.00,7,0,"), "2-lane mine bumper exports type 7");
    CollectionEqual(LinesAt(7000).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["0:0", "0:1", "0:2"], "3-lane Luma bumper exports 3 ordinary singles");
    Assert(LinesAt(7500).Single().StartsWith("7500.00,8,0,"), "EX exports strict 2-lane bumper");
    Assert(!lines.Any(l => l.StartsWith("8000.00,", StringComparison.Ordinal)), "background decoration is deleted on export");
    Assert(LinesAt(8500).Single().StartsWith("8500.00,0,3,"), "colored single exports plain single");
    Assert(LinesAt(9000).Single().StartsWith("9000.00,1,2,"), "colored bumper exports plain bumper");

    // Native working-copy roundtrip preserves all Luma-only metadata.
    var mc = MalodyMcSerializer.Serialize(chart);
    var back = MalodyMcSerializer.Parse(mc);
    Assert(back.Notes.Any(n => n.VividType == 9 && n.VividWidth == 3), "MC roundtrip preserves EX note");
    Assert(back.Notes.Any(n => n.VividBackground && n.VividColor == "#4C8DFF"), "MC roundtrip preserves background note");
    Assert(back.Notes.Any(n => n.VividColor == "#FF8FB8" && n.VividWidth == 1), "MC roundtrip preserves custom color");
    Assert(back.Notes.Any(n => n.VividStrict && n.VividWidth == 4), "MC roundtrip preserves strict wide single");
    Assert(back.Notes.Any(n => n.VividMine && n.VividType == 2 && n.VividWidth == 2), "MC roundtrip preserves mine hold");
});

Test("4KSP overlap validation only flags complete duplicates, not partial overlap or background", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Vivid Overlap" }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    var a = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0, VividWidth = 2 };
    var b = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0, VividWidth = 2 };
    var partial = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0, VividWidth = 3 };
    var holdA = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(5), EndBeat = BeatPosition.FromDouble(6), VividType = 2, VividWidth = 1 };
    var holdB = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(5), EndBeat = BeatPosition.FromDouble(5.5), VividType = 2, VividWidth = 1 };
    var tapAtHead = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(5), VividType = 0, VividWidth = 1 };
    var background = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 10, VividWidth = 2, VividColor = "#4C8DFF" };
    chart.Notes.AddRange([a, b, partial, holdA, holdB, tapAtHead, background]);
    chart.Normalize();
    var issues = ChartValidator.Validate(chart);
    AssertEqual(issues.Count, 1, "only one complete-overlap issue");
    Assert(issues[0].NoteIds.Contains(a.Id) && issues[0].NoteIds.Contains(b.Id), "issue contains exact duplicate pair");
    Assert(!issues.Any(i => i.NoteIds.Contains(partial.Id)), "different-width partial overlap is allowed");
    Assert(!issues.Any(i => i.NoteIds.Contains(holdB.Id) || i.NoteIds.Contains(tapAtHead.Id)), "partial hold/time overlap is allowed");
    Assert(!issues.Any(i => i.NoteIds.Contains(background.Id)), "background decoration never participates");
});

Test("4KSP long bumper, single bumper, flick, background options and side-color persist/export", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Vivid Extra", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    ChartNote Add(int kind, int width, int lane, double beat, double? end = null, bool strict = false,
        bool mine = false, string? color = null, int direction = 0, bool side = false, int opacity = 50,
        bool sound = true)
    {
        var n = new ChartNote
        {
            VividType = kind,
            VividWidth = width,
            Lane = lane,
            Beat = BeatPosition.FromDouble(beat),
            VividStrict = strict,
            VividMine = mine,
            VividColor = color,
            VividDirection = direction,
            VividSideColor = side,
            VividOpacity = opacity,
            VividPlaySound = sound
        };
        if (end.HasValue) n.EndBeat = BeatPosition.FromDouble(end.Value);
        chart.Notes.Add(n);
        return n;
    }
    Add(11, 2, 0, 19, 19.5, strict: true, color: "#FFB3CE");   // long bumper → 2 ordinary holds
    Add(12, 1, 2, 20, strict: true, color: "#9BE8B5");         // single-lane bumper → ordinary single
    Add(13, 2, 0, 21, strict: true, color: "#FFC07A", direction: 1); // flick → 2 ordinary singles
    Add(10, 2, 0, 22, 23, color: "#FF9AA4", opacity: 25, sound: false); // long background, muted
    Add(0, 1, 3, 24, side: true);                              // side-colored single (no custom color)
    Add(9, 2, 0, 25, color: "#9FC0FF");                        // custom-colored EX
    chart.Vivid.SingleSideColor = true;                        // 左右染色 is now a chart-wide single-note switch
    chart.Normalize();
    Assert(chart.Notes[0].VividType == 11 && chart.Notes[0].EndBeat.HasValue, "long bumper keeps kind/end");
    Assert(chart.Notes[2].VividType == 13 && chart.Notes[2].VividDirection == 1, $"flick keeps direction ({chart.Notes[2].VividType},{chart.Notes[2].VividDirection})");
    Assert(chart.Notes[3].EndBeat.HasValue && !chart.Notes[3].VividPlaySound && chart.Notes[3].VividOpacity == 25,
        "background keeps long duration, opacity and sound switch");
    Assert(chart.Notes[4].VividSideColor, "single side-color flag kept");
    AssertEqual(chart.Notes[5].VividColor, "#9FC0FF", "EX custom color kept");
    var vsc = VividChartSerializer.SerializeVsc(chart);
    var lines = vsc.Split('\n');
    string[] At(double ms) => lines.Where(l => l.StartsWith(ms.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ",")).ToArray();
    CollectionEqual(At(9500).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["2:0", "2:1"], "long bumper exports 2 ordinary holds");
    Assert(At(10000).Single().StartsWith("10000.00,0,2,"), "single-lane bumper exports ordinary single");
    CollectionEqual(At(10500).Select(l => l.Split(',')[1] + ":" + l.Split(',')[2]),
        ["0:0", "0:1"], "flick exports ordinary singles");
    Assert(!lines.Any(l => l.StartsWith("11000.00,", StringComparison.Ordinal)), "long background is deleted on export");
    Assert(At(12000).Single().StartsWith("12000.00,0,3,"), "side-colored single exports plain single");
    Assert(At(12500).Single().StartsWith("12500.00,8,0,"), "custom-colored EX exports strict bumper");

    var back = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart));
    Assert(back.Notes.Any(n => n.VividType == 11 && n.VividWidth == 2 && n.VividColor == "#FFB3CE"), "MC keeps long bumper");
    Assert(back.Notes.Any(n => n.VividType == 12 && n.VividStrict), "MC keeps single bumper strict");
    Assert(back.Notes.Any(n => n.VividType == 13 && n.VividDirection == 1 && n.VividColor == "#FFC07A"), "MC keeps flick");
    Assert(back.Notes.Any(n => n.VividBackground && n.EndBeat.HasValue && !n.VividPlaySound && n.VividOpacity == 25),
        "MC keeps background duration/opacity/sound");
    Assert(back.Notes.Any(n => n.VividType == 0 && n.VividSideColor), "MC keeps single side-color flag");
});

Test("20K normal Malody MC creation/edit/export and 4KSP autoplay with Luma-only notes", () =>
{
    var normal = new ChartDocument { KeyCount = 20, Metadata = new ChartMetadata { Bpm = 120 } };
    normal.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    normal.Notes.Add(new ChartNote { Lane = 19, Beat = BeatPosition.FromDouble(2) });
    normal.Normalize();
    AssertEqual(normal.KeyCount, 20, "normal chart keeps 20K");
    var roundtrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(normal));
    AssertEqual(roundtrip.KeyCount, 20, "20K MC export/import keeps column");
    Assert(roundtrip.Notes.Any(n => n.Lane == 19), "20K MC keeps lane 20");

    var vivid = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Autoplay", Bpm = 120 }
    };
    vivid.Vivid = VividChartData.CreateDefault(vivid);
    vivid.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    vivid.Notes.Add(new ChartNote { VividType = 0, Lane = 0, Beat = BeatPosition.FromDouble(1) });
    vivid.Notes.Add(new ChartNote { VividType = 13, Lane = 1, VividWidth = 2, Beat = BeatPosition.FromDouble(1.5), VividDirection = 2, VividFlickGlobalColor = true });
    vivid.Notes.Add(new ChartNote { VividType = 9, Lane = 2, VividWidth = 2, Beat = BeatPosition.FromDouble(2), VividColor = "#FF9AA4" });
    vivid.Notes.Add(new ChartNote { VividType = 11, Lane = 0, VividWidth = 2, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(2) });
    vivid.Notes.Add(new ChartNote { VividType = 10, Lane = 0, VividWidth = 4, Beat = BeatPosition.FromDouble(0.5), EndBeat = BeatPosition.FromDouble(3), VividPlaySound = false });
    vivid.Normalize();
    var background = vivid.Notes.Single(n => n.VividBackground);
    background.BgFreeBounds = true; background.VividOpacity = 5;
    background.BgNodes =
    [
        new VividBgNode { Beat = 0.5, X = 0.2, Width = 0.3, CurveAfter = 2 },
        new VividBgNode { Beat = 3, X = 0.8, Width = 0.2, CurveAfter = 5 }
    ];
    vivid.Normalize();
    var vividAgain = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(vivid));
    var bgAgain = vividAgain.Notes.Single(n => n.VividBackground);
    Assert(Math.Abs(bgAgain.BgStartX - 0.2) < 1e-6 && Math.Abs(bgAgain.BgEndX - 0.8) < 1e-6 &&
           Math.Abs(bgAgain.BgStartWidth - 0.3) < 1e-6 && Math.Abs(bgAgain.BgEndWidth - 0.2) < 1e-6 &&
           bgAgain.BgCurveBefore == 2 && bgAgain.BgCurveAfter == 5 && bgAgain.BgFreeBounds && bgAgain.VividOpacity == 5 &&
           bgAgain.BgNodes is { Count: 2 } && bgAgain.BgNodes[1].CurveAfter == 5,
        "background shape nodes/curves/free bounds/opacity survive MC round-trip");

    var playtest = new PlaytestSession(vivid, 0, autoPlay: true);
    Assert(playtest.Notes.Count == 4 && playtest.Notes.All(n => !n.Note.VividBackground),
        "4KSP playtest keeps one Luma note spanning its lanes and ignores background decorations");
    playtest.Advance(10000);
    Assert(playtest.IsComplete && playtest.Judged == 4, "4KSP autoplay completes single/flick/EX/long-bumper notes");
});


// ============================================================================
// VSM / SV (vivid/stasis 故事板特效) core tests
// ============================================================================
TimingMap Fixed120Timing() => new([new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]);

Test("VSM text parse/serialize handles plain, colon/paren repeats, directives and underscore", () =>
{
    var timing = Fixed120Timing();
    const string text = "!proxies: 1\r\n!obj: obj_base_gimmick\r\n!comment: hello\r\n" +
                        "0,1,linear,0,1,prx,-1\r\n" +
                        "4,2,inOutQuad,1,0.5,notealp,0\r\n" +
                        "8:16:2,1,outCubic,10,20,yoffset,-1\r\n" +
                        "20(:28:4),2,linear,573613,0,scrollspeed,-1\r\n" +
                        "12,3,linear,_,_,custommod,-1\r\n" +
                        "!text:0\r\n";
    var chart = VsmText.Parse(text, timing);
    AssertEqual(chart.Obj, "obj_base_gimmick", "obj");
    AssertEqual(chart.Proxies, 1, "proxies");
    AssertEqual(chart.Mods.Count, 5, "all five mods parsed");
    Assert(chart.Mods[0].DirectivesBefore.Contains("!comment: hello"), "comment directive kept before first mod");
    Assert(chart.TrailingDirectives.Contains("!text:0"), "trailing directive kept");
    var plain = chart.Mods[0];
    Assert(Math.Abs(plain.Time) < 1e-6 && Math.Abs(plain.Duration - 500) < 1e-6 && !plain.IsRepeat, "plain beat/duration");
    var single = chart.Mods[1];
    Assert(Math.Abs(single.Time - 2000) < 1e-6 && Math.Abs(single.Duration - 1000) < 1e-6 && single.Proxy == 0, "single mod ms");
    var repeat = chart.Mods[2];
    Assert(Math.Abs(repeat.Time - 4000) < 1e-6 && Math.Abs(repeat.Step - 1000) < 1e-6 &&
           Math.Abs(repeat.Duration - 500) < 1e-6 && repeat.Repeat == 4 && repeat.IsRepeat, "colon repeat expanded");
    var paren = chart.Mods[3];
    Assert(Math.Abs(paren.Time - 10000) < 1e-6 && Math.Abs(paren.Step - 2000) < 1e-6 &&
           Math.Abs(paren.Duration - 1000) < 1e-6 && paren.Repeat == 2 && Math.Abs(paren.Value1 - 573613) < 1e-6,
           "parenthesised repeat expanded with continue sentinel");
    var nan = chart.Mods[4];
    Assert(double.IsNaN(nan.Value1) && double.IsNaN(nan.Value2) && nan.ModName == "custommod", "underscore parsed as NaN");
    var serialized = VsmText.Serialize(chart, timing);
    Assert(serialized.Contains("!comment: hello"), "comment directive serialized");
    Assert(serialized.Contains("8:16:2,1,outCubic,10,20,yoffset,-1"), "repeat serialized in beat format");
    Assert(serialized.Contains("12,3,linear,_,_,custommod,-1"), "underscore values serialized");
    var again = VsmText.Parse(serialized, timing);
    AssertEqual(again.Mods.Count, chart.Mods.Count, "round-trip mod count");
    var left = chart.Mods.OrderBy(m => m.Time).ThenBy(m => m.ModName).ToList();
    var right = again.Mods.OrderBy(m => m.Time).ThenBy(m => m.ModName).ToList();
    for (var i = 0; i < left.Count; i++)
    {
        var a = left[i]; var b = right[i];
        Assert(Math.Abs(a.Time - b.Time) < 0.5 && Math.Abs(a.Duration - b.Duration) < 0.5 &&
               Math.Abs(a.Step - b.Step) < 0.5 && a.Repeat == b.Repeat && a.Easing == b.Easing &&
               a.ModName == b.ModName && a.Proxy == b.Proxy, $"round-trip mod {i} fields");
    }
    var literal = VsmText.Parse("!obj:obj_base_gimmick\\n!proxies: 0\\n1,0,linear,0,1,scrollspeed,-1", timing);
    AssertEqual(literal.Mods.Count, 1, "literal backslash-n default header still parses");
});

Test("VSM evaluator supports easing, repeat, continue value, proxy accumulation and clamping", () =>
{
    var timing = Fixed120Timing();
    var chart = new VsmChart { Proxies = 1 };
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 1, Value2 = 2, ModName = "scrollspeed", Proxy = -1 });
    chart.Mods.Add(new VsmMod { Time = 1000, Duration = 1000, Easing = "linear", Value1 = 100, Value2 = 0, ModName = "yoffset", Proxy = -1 });
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 0, Value2 = 100, ModName = "prx", Proxy = 0 });
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 1, Value2 = 2, ModName = "przm", Proxy = 0 });
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 1, Value2 = 0.5, ModName = "pra", Proxy = 0 });
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 2, Value2 = 4, ModName = "noterot", Proxy = -1 });
    chart.Mods.Add(new VsmMod { Time = 1000, Duration = 1000, Easing = "linear", Value1 = VsmMod.ContinueValue, Value2 = 10, ModName = "noterot", Proxy = -1 });
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 500, Step = 1000, Repeat = 3, Easing = "linear", Value1 = 0, Value2 = 10, ModName = "wave", Proxy = -1 });

    var mid = VsmEvaluator.Evaluate(chart, 500);
    Assert(Math.Abs(mid.Get("scrollspeed") - 1.5) < 1e-9, "scrollspeed linear midpoint");
    Assert(Math.Abs(mid.Get("prx") - 50) < 1e-9, "prx interpolated");
    AssertEqual(mid.Proxies.Length, 1, "proxy array length");
    Assert(Math.Abs(mid.Proxies[0].X - 50) < 1e-9, "proxy X accumulated");
    Assert(Math.Abs(mid.Proxies[0].Scale - 1.5) < 1e-9, "proxy scale multiplied");
    Assert(Math.Abs(mid.Proxies[0].Alpha - 0.75) < 1e-9, "proxy alpha multiplied");
    Assert(Math.Abs(mid.Get("wave") - 10) < 1e-9, "first repeat instance finished");

    var late = VsmEvaluator.Evaluate(chart, 1500);
    Assert(Math.Abs(late.Get("scrollspeed") - 2) < 1e-9, "finished mod holds value2");
    Assert(Math.Abs(late.Get("yoffset") - 50) < 1e-9, "yoffset interpolated");
    Assert(Math.Abs(late.Get("noterot") - 7) < 1e-9, "573613 continues from previous value");
    Assert(Math.Abs(late.Proxies[0].Alpha - 0.5) < 1e-9, "proxy alpha finished");
    var third = VsmEvaluator.Evaluate(chart, 1200);
    Assert(Math.Abs(third.Get("wave") - 4) < 1e-9, "third repeat instance");

    Assert(Math.Abs(VsmEvaluator.Ease("outQuad", 0.5) - 0.75) < 1e-9, "outQuad");
    Assert(Math.Abs(VsmEvaluator.Ease("inOutSine", 0.5) - 0.5) < 1e-9, "inOutSine");
    Assert(Math.Abs(VsmEvaluator.Ease("outCubic", 0.5) - 0.875) < 1e-9, "outCubic");
    Assert(Math.Abs(VsmEvaluator.Ease("outElastic", 0)) < 1e-9 && Math.Abs(VsmEvaluator.Ease("outElastic", 1) - 1) < 1e-9, "outElastic endpoints");
    Assert(Math.Abs(VsmEvaluator.Ease("outBounce", 1) - 1) < 1e-9, "outBounce endpoint");
    Assert(Math.Abs(VsmEvaluator.Ease("unknownEasing", 0.3) - 0.3) < 1e-9, "unknown easing falls back to linear");
    Assert(chart.Obj == "obj_base_gimmick" && VsmCatalog.ModsForObject("obj_angelstar_gimmick").Any(c => c.Name == "glitchamp"),
        "catalog exposes object-specific mods");
    AssertEqual(VsmCatalog.RequiredProxy("prx"), 0, "prx requires proxy 0");
    AssertEqual(VsmCatalog.RequiredProxy("scrollspeed"), -1, "scrollspeed is global");
    Assert(VsmCatalog.RequiredProxy("glitchamp") == null, "object-specific mods have free proxy");
});

Test("VSM scroll map integrates scrollspeed/velocity over the base scroll coordinate", () =>
{
    var timing = Fixed120Timing();
    var chart = new VsmChart { Proxies = 0 };
    chart.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 1, Value2 = 3, ModName = "scrollspeed", Proxy = -1 });
    var map = new VsmScrollMap(chart, t => t / 1000d, 4000);
    Assert(map.HasScrollEffects, "scroll effects detected");
    Assert(Math.Abs(map.PositionAtMs(0)) < 1e-6, "start position");
    Assert(Math.Abs(map.PositionAtMs(500) - 0.75) < 1e-2, "integral half way (trapezoid)");
    Assert(Math.Abs(map.PositionAtMs(1000) - 2.0) < 1e-2, "integral at end of ramp");
    Assert(Math.Abs(map.PositionAtMs(2000) - 5.0) < 1e-2, "integral after ramp holds 3x");
    var velocity = new VsmChart { Proxies = 0 };
    velocity.Mods.Add(new VsmMod { Time = 0, Duration = 0, Easing = "linear", Value1 = 0.5, Value2 = 0.5, ModName = "velocity", Proxy = -1 });
    var vmap = new VsmScrollMap(velocity, t => t / 1000d, 4000);
    Assert(Math.Abs(vmap.PositionAtMs(1000) - 0.5) < 1e-2, "velocity multiplies the scroll speed");
    var plain = new VsmChart { Proxies = 0 };
    plain.Mods.Add(new VsmMod { Time = 0, Duration = 1000, Easing = "linear", Value1 = 0, Value2 = 1, ModName = "notealp", Proxy = -1 });
    var pmap = new VsmScrollMap(plain, t => t / 1000d, 4000);
    Assert(!pmap.HasScrollEffects && Math.Abs(pmap.PositionAtMs(1234) - 1.234) < 1e-9, "no scroll mods keeps base coordinate");
});

Test("VSM real game fixture parses and evaluates (if installed)", () =>
{
    const string fixture = @"D:\Steam\steamapps\common\vividstasis\Charts\collab_time\ENCORE.vsm";
    if (!File.Exists(fixture)) { Console.WriteLine("SKIP  ENCORE.vsm fixture not found"); return; }
    var timing = new TimingMap([new TimingEvent { Beat = BeatPosition.Zero, Bpm = 193 }]);
    var chart = VsmText.Parse(File.ReadAllText(fixture), timing, "ENCORE");
    AssertEqual(chart.Obj, "obj_times_gimmick", "object name from game fixture");
    AssertEqual(chart.Proxies, 1, "proxy count from game fixture");
    Assert(chart.Mods.Count > 100, "game fixture has many mods: " + chart.Mods.Count);
    var state = VsmEvaluator.Evaluate(chart, 60000);
    Assert(double.IsFinite(state.Get("spinang", 0)) && double.IsFinite(state.ScrollMultiplier), "evaluation finite");
    var again = VsmText.Parse(VsmText.Serialize(chart, timing), timing);
    AssertEqual(again.Mods.Count, chart.Mods.Count, "game fixture round-trip count");

    const string custom = @"D:\Steam\steamapps\common\vividstasis\Custom Songs\Kai_\ENCORE.vsm";
    if (!File.Exists(custom)) { Console.WriteLine("SKIP  Kai_ ENCORE.vsm fixture not found"); return; }
    var rich = VsmText.Parse(File.ReadAllText(custom), timing, "ENCORE");
    AssertEqual(rich.Obj, "obj_custom_gimmick", "custom storyboard object parsed");
    Assert(rich.Mods.Any(m => m.IsRepeat && m.Repeat > 1), "parenthesised repeat mods recognized in custom fixture");
    Assert(rich.Mods.Any(m => m.DirectivesBefore.Any(d => d.StartsWith("!comment", StringComparison.Ordinal))), "comment directives preserved");
    Assert(rich.Mods.Any(m => m.DirectivesBefore.Any(d => d.StartsWith("!ct", StringComparison.Ordinal))), "text/storyboard directives preserved");
    var richAgain = VsmText.Parse(VsmText.Serialize(rich, timing), timing);
    AssertEqual(richAgain.Mods.Count, rich.Mods.Count, "custom storyboard round-trip count");
});

Test("4KSP playtest ignores VSM for scoring and still auto-plays with VSM present", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "VSM Playtest", Artist = "T", Creator = "C", Bpm = 120 },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Vivid.VsmRaw = "!proxies: 1\n!obj: obj_base_gimmick\n0,1,linear,1,2,scrollspeed,-1\n" +
                         "0,1,linear,0,-80,yoffset,-1\n0,1,linear,1,0.4,notealp,-1\n" +
                         "0,2,linear,0,100,prx,0\n0,2,linear,1,0.8,pra,0\n" +
                         "0,2,linear,1,0,fx_glow,-1\n0,1,linear,1,0,freeze,-1\n";
    chart.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0 });
    chart.Notes.Add(new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(2), EndBeat = BeatPosition.FromDouble(3), VividType = 2 });
    chart.Notes.Add(new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(4), VividType = 13, VividWidth = 2 });
    var session = new PlaytestSession(chart, 0, autoPlay: true);
    session.Advance(10000);
    Assert(session.IsComplete && session.Judged == 3, "autoplay completes with VSM effects present");
    var parsed = VsmText.Parse(chart.Vivid!.VsmRaw, new TimingMap(chart.Timing));
    AssertEqual(parsed.Mods.Count, 7, "VSM mods parse from 4KSP chart raw");
    var scroll = new VsmScrollMap(parsed, t => session.ScrollPositionAt(session.TimingMap.MillisecondsToBeat(t)), 20000);
    Assert(scroll.HasScrollEffects && Math.Abs(scroll.PositionAtMs(1000)) > 0.5, "playtest scroll map integrates VSM");
});


Test("4KSPSV helper parses/writes .vsv addVelo/addVeloTween and keeps velocity types", () =>
{
    const string vsv = "// comment\naddVelo(1000,1.5)\n" +
                       "addVeloTween(0,1000,1,2,inQuad,32)\n" +
                       "unknown(1,2)\n" +
                       "addVeloTween(2000,1500,3,1,linear)\n";
    var mods = VsmSvFile.ParseVsv(vsv);
    AssertEqual(mods.Count, 3, "three vsv statements parsed");
    Assert(Math.Abs(mods[0].Time - 0) < 1e-9 && Math.Abs(mods[0].Duration - 1000) < 1e-9 &&
           Math.Abs(mods[0].Value1 - 1) < 1e-9 && Math.Abs(mods[0].Value2 - 2) < 1e-9 &&
           mods[0].Easing == "inQuad" && mods[0].ModName == "velocity" && mods[0].Proxy == -1,
           "tween statement parsed with easing and ms duration");
    Assert(Math.Abs(mods[1].Time - 1000) < 1e-9 && Math.Abs(mods[1].Duration) < 1e-9 &&
           Math.Abs(mods[1].Value1 - 1.5) < 1e-9 && Math.Abs(mods[1].Value2 - 1.5) < 1e-9,
           "instant addVelo is a zero-duration point");
    Assert(Math.Abs(mods[2].Time - 1500) < 1e-9 && Math.Abs(mods[2].Value1 - 1) < 1e-9 &&
           Math.Abs(mods[2].Value2 - 3) < 1e-9, "reversed tween normalized");
    var chart = new VsmChart();
    chart.Mods.AddRange(mods);
    chart.Mods.Add(new VsmMod { Time = 200, Duration = 100, Value1 = 0, Value2 = 1, ModName = "notealp", Proxy = -1 });
    var collected = VsmSvFile.Collect(chart);
    AssertEqual(collected.Count, 3, "Collect returns only velocity mods");
    Assert(collected.All(m => m.ModName == "velocity"), "collected types are velocity");
    var written = VsmSvFile.WriteVsv(chart);
    Assert(written.Contains("addVelo(1000,1.5)"), "point written as addVelo");
    Assert(written.Contains("addVeloTween(0,1000,1,2,inQuad,32)"), "tween written as addVeloTween");
    var reparsed = VsmSvFile.ParseVsv(written);
    AssertEqual(reparsed.Count, 3, "vsv round-trip count");
    for (var i = 0; i < reparsed.Count; i++)
    {
        Assert(Math.Abs(reparsed[i].Time - mods[i].Time) < 0.01 &&
               Math.Abs(reparsed[i].Duration - mods[i].Duration) < 0.01 &&
               Math.Abs(reparsed[i].Value1 - mods[i].Value1) < 1e-6 &&
               Math.Abs(reparsed[i].Value2 - mods[i].Value2) < 1e-6 &&
               reparsed[i].Easing == mods[i].Easing, $"vsv round-trip mod {i}");
    }
    var point = VsmSvFile.CreatePoint(750, 2.5);
    Assert(point.Duration == 0 && point.Value1 == 2.5 && point.Value2 == 2.5, "CreatePoint is an instant SV point");
    var tween = VsmSvFile.CreateTween(0, 500, 2, 0.5, "outCubic");
    Assert(tween.Duration == 500 && tween.Value1 == 2 && tween.Value2 == 0.5 && tween.Easing == "outCubic",
        "CreateTween keeps values");
});

Test("4KSPSV removes/replaces velocity mods without losing storyboard directives", () =>
{
    var timing = Fixed120Timing();
    const string text = "!obj: obj_custom_gimmick\n!comment: story\n" +
                        "!content:velocity\n" +
                        "0,1,linear,1,2,velocity,-1\n" +
                        "!Part:DubStep\n" +
                        "4,1,linear,2,1,velocity,-1\n" +
                        "8,2,linear,1,0.5,fx_glow,-1\n" +
                        "!text:0\n";
    var chart = VsmText.Parse(text, timing);
    AssertEqual(chart.Mods.Count, 3, "parsed velocity and fx mods");
    var velocities = VsmSvFile.Collect(chart);
    AssertEqual(velocities.Count, 2, "two velocity mods");
    Assert(VsmSvFile.RemoveMod(chart, velocities[0]), "first velocity removed");
    AssertEqual(chart.Mods.Count, 2, "one velocity and one fx mod remain");
    Assert(chart.Mods[0].DirectivesBefore.Contains("!comment: story") &&
           chart.Mods[0].DirectivesBefore.Contains("!content:velocity"),
           "directives re-attached to the next mod");
    Assert(chart.Mods[0].DirectivesBefore.Contains("!Part:DubStep"), "directive of removed mod moved too");
    var cleared = VsmSvFile.Clear(chart);
    AssertEqual(cleared, 1, "remaining velocity cleared");
    AssertEqual(chart.Mods.Count, 1, "fx_glow mod untouched");
    Assert(chart.TrailingDirectives.Any(d => d.Contains("!text:0")), "trailing storyboard directive preserved");
    Assert(VsmText.Serialize(chart, timing).Contains("fx_glow"), "other VSM mods still serialized");
    Assert(!VsmText.Serialize(chart, timing).Contains("velocity") ||
           VsmText.Serialize(chart, timing).Contains("!content:velocity"), "velocity mods gone");
});


// ============================================================================
// wildcanyonSV (Scroll Studio port) tests
// ============================================================================
Test("wildcanyonSV engine: curves, stutter+jump compensation, patterns, micro warp and pulse", () =>
{
    var timingEvents = new List<TimingEvent> { new() { Beat = BeatPosition.Zero, Bpm = 120 } };
    double Bpm(double b) => 120;

    var smooth = new WildcanyonTarget(0, 4, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.Smooth(smooth, 0.65, 1.0, false, 48);
    var smoothScroll = smooth.Timing.Where(t => t.Effect == TimingEffectKind.Scroll).OrderBy(t => t.Beat.Value).ToList();
    Assert(smoothScroll.Count >= 32, "smooth generated the density samples");
    Assert(Math.Abs(smoothScroll[0].EffectValue - 0.65) < 1e-6, "smooth starts at min");
    Assert(smoothScroll.All(t => t.EffectValue >= 0.65 - 1e-9 && t.EffectValue <= 1.0 + 1e-9), "smooth stays inside min/max");

    var impact = new WildcanyonTarget(0, 4, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.Impact(impact, 0.45, 1.55, 1, 64, true);
    Assert(impact.Timing.Any(t => t.Effect == TimingEffectKind.Scroll), "impact writes scroll rows");
    Assert(impact.Timing.Where(t => t.Effect == TimingEffectKind.Scroll).All(t => t.EffectValue >= 0.45 - 1e-9 && t.EffectValue <= 1.55 + 1e-9),
        "inverse impact keeps min/max bounds");

    var trig = new WildcanyonTarget(0, 4, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.Trig(trig, "tan", "wave", 0.7, 1.3, 0.5, 72, 0);
    Assert(trig.Timing.Count(t => t.Effect == TimingEffectKind.Scroll) > 10, "trig wave writes scroll rows");

    var stutter = new WildcanyonTarget(0, 2, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.StutterOverlay(stutter, 0.5, 0.42, 0, 1);
    Assert(stutter.Timing.Any(t => t.Effect == TimingEffectKind.Scroll && Math.Abs(t.EffectValue) < 1e-9), "stutter writes 0x hold rows");
    Assert(stutter.Timing.Any(t => t.Effect == TimingEffectKind.Scroll && Math.Abs(t.EffectValue - 1) < 1e-9), "stutter writes 1x move rows");
    Assert(stutter.UsedJump && stutter.Timing.Any(t => t.Effect == TimingEffectKind.Jump), "stutter adds jump compensation");
    Assert(stutter.Message != null && stutter.Message.Contains("等距卡顿完成"), "stutter message");

    var groove = new WildcanyonTarget(0, 2, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.Groove(groove, 0.8, 1.2, 1);
    var grooveRows = groove.Timing.Where(t => t.Effect == TimingEffectKind.Scroll).OrderBy(t => t.Beat.Value).ToList();
    Assert(Math.Abs(grooveRows.First(r => Math.Abs(r.Beat.Value) < 1e-6).EffectValue - 1.2) < 1e-9, "groove starts high");
    Assert(Math.Abs(grooveRows.First(r => Math.Abs(r.Beat.Value - 0.25) < 1e-6).EffectValue - 0.8) < 1e-9, "groove low at 1/4");
    Assert(Math.Abs(grooveRows.First(r => Math.Abs(r.Beat.Value - 0.5) < 1e-6).EffectValue - 1.0) < 1e-9, "groove center at 1/2");

    var pulse = new WildcanyonTarget(0, 3, timingEvents.Select(t => t.Clone()).ToList(), Bpm, [1, 2]);
    WildcanyonSvEngine.HeartPulse(pulse, 2, 0.4);
    Assert(!pulse.Failed && pulse.Timing.Count(t => t.Effect == TimingEffectKind.Scroll) >= 5, "heart pulse writes settle/peak rows");
    Assert(pulse.Timing.Any(t => t.Effect == TimingEffectKind.Scroll && Math.Abs(t.Beat.Value - 1.6) < 1e-4 && Math.Abs(t.EffectValue - 2) < 1e-9),
        "heart pulse fast segment starts at 1 + 0.6*1");
    var noNotes = new WildcanyonTarget(0, 3, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.HeartPulse(noNotes, 2, 0.4);
    Assert(noNotes.Failed, "heart pulse without notes reports failure");

    var warp = new WildcanyonTarget(0, 2, timingEvents.Select(t => t.Clone()).ToList(), Bpm);
    WildcanyonSvEngine.MicroWarp(warp, 0.25, 49152, 0, 1.0 / 262144);
    Assert(Math.Abs(warp.Timing.First(t => t.Effect == TimingEffectKind.Scroll && Math.Abs(t.Beat.Value) < 1e-6).EffectValue - 0) < 1e-9, "micro warp base low");
    Assert(warp.Timing.Any(t => t.Effect == TimingEffectKind.Scroll && Math.Abs(t.EffectValue - 49152) < 1e-6), "micro warp peak written");
});

Test("wildcanyonSV service writes Timing effects for Key/RM and VSM velocity for 4KSP", () =>
{
    ChartDocument Make(bool rm, bool vivid)
    {
        var d = new ChartDocument
        {
            KeyCount = 4, IsRmFree = rm, IsVivid4Ksp = vivid,
            Metadata = new ChartMetadata { Title = "WC", Artist = "a", Creator = "c", Bpm = 120 },
            Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
        };
        if (vivid) d.Vivid = VividChartData.CreateDefault(d);
        d.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0 });
        d.Notes.Add(new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(3), EndBeat = BeatPosition.FromDouble(4), VividType = 2 });
        d.Normalize();
        return d;
    }

    var keyDoc = Make(false, false);
    var keySession = new EditorSession();
    keySession.ReplaceDocument(keyDoc, markDirty: false);
    var keyResult = WildcanyonSvService.Apply(keySession, t => WildcanyonSvEngine.Groove(t, 0.8, 1.2, 1), 0);
    Assert(keyResult.Applied && keyResult.Mode == WildcanyonChartMode.Key, "Key apply succeeds");
    Assert(keySession.Document.Timing.Any(t => t.Effect == TimingEffectKind.Scroll), "Key got scroll Timing rows");
    Assert(WildcanyonSvService.ResolveRange(keySession, 0) is (0, 1, false), "no selection → current + 1 beat");

    keySession.Selection.Add(keySession.Document.Notes[0].Id);
    keySession.Selection.Add(keySession.Document.Notes[1].Id);
    var range = WildcanyonSvService.ResolveRange(keySession, 0);
    Assert(range.FromSelection && Math.Abs(range.First - 1) < 1e-6 && Math.Abs(range.Last - 4) < 1e-6, "selection range covers note tails");

    var rmDoc = Make(true, false);
    var rmSession = new EditorSession();
    rmSession.ReplaceDocument(rmDoc, markDirty: false);
    var rmResult = WildcanyonSvService.Apply(rmSession, t => WildcanyonSvEngine.Smooth(t, 0.65, 1, false, 48), 0);
    Assert(rmResult.Applied && rmResult.Mode == WildcanyonChartMode.RmFree && rmSession.Document.IsRmFree, "RM apply succeeds");
    Assert(rmSession.Document.Timing.Any(t => t.Effect == TimingEffectKind.Scroll), "RM got scroll Timing rows");

    var vividDoc = Make(false, true);
    var vividSession = new EditorSession();
    vividSession.ReplaceDocument(vividDoc, markDirty: false);
    var vividResult = WildcanyonSvService.Apply(vividSession, t => WildcanyonSvEngine.Smooth(t, 0.6, 1, false, 48), 0);
    Assert(vividResult.Applied && vividResult.Mode == WildcanyonChartMode.Vivid4Ksp, "4KSP pure scroll template applies");
    var raw = vividSession.Document.Vivid!.VsmRaw;
    Assert(raw.Contains("velocity"), "4KSP result written as VSM velocity");
    var parsed = VsmText.Parse(raw, new TimingMap(vividSession.Document.Timing));
    Assert(VsmSvFile.Collect(parsed).Count > 5, "velocity points created from scroll curve");
    Assert(!vividSession.Document.Timing.Any(t => t.Effect == TimingEffectKind.Scroll), "4KSP Timing rows stay untouched");

    var jumpResult = WildcanyonSvService.Apply(vividSession, t => WildcanyonSvEngine.JumpBlink(t, 0.25, 1000, 0.2, -1), 0);
    Assert(!jumpResult.Applied && jumpResult.Message.Contains("纯 scroll"), "4KSP rejects jump-based template with clear message");
});


Test("4KSP 左右染色 global single-note switch persists across save/reload and migrates old saves", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Side Color", Bpm = 120 },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 0, VividSideColor = true });
    chart.Notes.Add(new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(2), VividType = 0, VividSideColor = false });
    chart.Notes.Add(new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(3), EndBeat = BeatPosition.FromDouble(4), VividType = 2 });
    chart.Notes.Add(new ChartNote { Lane = 3, Beat = BeatPosition.FromDouble(4.5), VividType = 13, VividDirection = 1 });
    chart.Normalize();
    Assert(!chart.Vivid.SingleSideColor, "global side color defaults off");
    Assert(chart.Notes.Where(n => n.VividType == 0).All(n => !n.VividSideColor), "Normalize forces old per-note flag to global off");

    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    session.Mutate(doc =>
    {
        doc.Vivid!.SingleSideColor = true;
        foreach (var note in doc.Notes.Where(n => !n.IsDraft && VividNoteStyle.FromNote(n).Kind == 0))
            note.VividSideColor = true;
    });
    Assert(session.Document.Notes.Where(n => n.VividType == 0).All(n => n.VividSideColor), "toggle on colors every placed single");
    Assert(!session.Document.Notes.Any(n => n.VividType != 0 && n.VividSideColor), "only ordinary singles are affected");

    var text = MalodyMcSerializer.Serialize(session.Document);
    var back = MalodyMcSerializer.Parse(text);
    Assert(back.Vivid!.SingleSideColor, "global side color flag survives save/reload");
    Assert(back.Notes.Where(n => n.VividType == 0).All(n => n.VividSideColor), "reloaded singles stay side-colored");
    back.Vivid.SingleSideColor = false;
    back.Normalize();
    Assert(back.Notes.Where(n => n.VividType == 0).All(n => !n.VividSideColor), "switch can be turned off again after reload");
    back.Vivid.SingleSideColor = true;
    back.Notes.Add(new ChartNote { Lane = 3, Beat = BeatPosition.FromDouble(5), VividType = 0, VividSideColor = false });
    back.Normalize();
    Assert(back.Notes.Last().VividSideColor, "new single follows the global switch");
    Assert(back.Notes.Where(n => n.VividType == 0).All(n => n.VividSideColor), "all singles side-colored");

    // Migration: old save has per-note luma_vivid_side but no document-level flag.
    var root = JsonNode.Parse(text)!.AsObject();
    root["_luma_vivid"]!.AsObject().Remove("singleSideColor");
    var noteArray = root["note"]!.AsArray();
    foreach (var item in noteArray.OfType<JsonObject>()) item.Remove("luma_vivid_side");
    var legacySingle = noteArray.OfType<JsonObject>().First(o => o["luma_vivid_type"]?.GetValue<int>() == 0);
    legacySingle["luma_vivid_side"] = true;
    var migrated = MalodyMcSerializer.Parse(root.ToJsonString());
    Assert(migrated.Vivid!.SingleSideColor, "old per-note side color migrates to the global switch");
    Assert(migrated.Notes.Where(n => n.VividType == 0).All(n => n.VividSideColor), "migration colors all singles");
    var migratedText = MalodyMcSerializer.Serialize(migrated);
    var migratedBack = MalodyMcSerializer.Parse(migratedText);
    Assert(migratedBack.Vivid!.SingleSideColor, "migrated switch is persisted");
});

Console.WriteLine();
Console.WriteLine($"RM Free specs: {passed} passed, {failures.Count} failed");
if (failures.Count > 0)
{
    foreach (var failure in failures) Console.Error.WriteLine("FAILED: " + failure);
    return 1;
}
return 0;

static ChartDocument BuildRmDocument(int keyCount = 4) => new()
{
    KeyCount = keyCount,
    IsRmFree = true,
    Metadata = new ChartMetadata { Title = "RM Test", Artist = "A", Creator = "C", Version = "RM Free", Bpm = 120, AudioFile = "" },
    Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120, Delay = 0 }],
    Notes = []
};
