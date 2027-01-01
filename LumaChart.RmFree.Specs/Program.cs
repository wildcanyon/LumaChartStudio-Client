using System.IO.Compression;
using System.Text.Json.Nodes;
using LumaChart.Application.Editing;
using LumaChart.Application.Exporting;
using LumaChart.Application.Libraries;
using LumaChart.Application.Playtest;
using LumaChart.Application.Workspaces;
using LumaChart.Core;
using LumaChart.Core.Effects;
using LumaChart.Core.IO;
using LumaChart.Core.Models;
using LumaChart.Core.Validation;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;
using LumaChart.Online;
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
    Assert(session.Document.Notes.All(note => note.RmKind == null && note.RmX == RmFreeRules.RmXUnset &&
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

Test("0.2.9 RM polyline Key-sound switches are GLOBAL (head/node/tail apply to every slide, old or new)", () =>
{
    var saved = (RmSlideKeysoundPreferences.Head, RmSlideKeysoundPreferences.Node, RmSlideKeysoundPreferences.Tail);
    try
    {
        // Pre-existing polyline placed earlier with its old per-note flags all OFF:
        // the global switches must still control its cues.
        var staircase = RmFreeEditingService.CreateRmSlide(0, new BeatPosition(0, 0, 1), 4,
        [
            (new BeatPosition(0, 0, 1), 159), // 头拍横向折点（与开头同拍，归开头）
            (new BeatPosition(1, 0, 1), 159), // 折线节点 @1
            (new BeatPosition(1, 0, 1), 95),  // 折线节点 @1（同拍去重）
            (new BeatPosition(2, 0, 1), 95),  // 折线节点 @2
            (new BeatPosition(3, 0, 1), 95)   // 尾部 @3（竖直收尾同样有尾部音）
        ]);
        staircase.RmKeysoundHead = false;
        staircase.RmKeysoundMiddle = false;
        staircase.RmKeysoundTail = false;
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Node = true;
        RmSlideKeysoundPreferences.Tail = true;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => (step.Beat.Value, step.Part)),
            new[]
            {
                (0.0, RmSlideKeysoundPart.Head), (1.0, RmSlideKeysoundPart.Node),
                (2.0, RmSlideKeysoundPart.Node), (3.0, RmSlideKeysoundPart.Tail)
            },
            "global all on: old per-note flags are ignored, head @0 / nodes @1,@2 / tail @3");
        RmSlideKeysoundPreferences.Head = false;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => (step.Beat.Value, step.Part)),
            new[] { (1.0, RmSlideKeysoundPart.Node), (2.0, RmSlideKeysoundPart.Node), (3.0, RmSlideKeysoundPart.Tail) },
            "global 开头 off silences beat 0 on every polyline");
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Node = false;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => (step.Beat.Value, step.Part)),
            new[] { (0.0, RmSlideKeysoundPart.Head), (3.0, RmSlideKeysoundPart.Tail) },
            "global 折线节点 off silences every waypoint node");
        RmSlideKeysoundPreferences.Node = true;
        RmSlideKeysoundPreferences.Tail = false;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Select(step => (step.Beat.Value, step.Part)),
            new[] { (0.0, RmSlideKeysoundPart.Head), (1.0, RmSlideKeysoundPart.Node), (2.0, RmSlideKeysoundPart.Node) },
            "global 尾部 off silences the tail beat (vertical tail included)");
        RmSlideKeysoundPreferences.Head = false;
        RmSlideKeysoundPreferences.Node = false;
        RmSlideKeysoundPreferences.Tail = false;
        AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(staircase, 4).Count, 0, "all global switches off -> every polyline silent");

        // Straight vertical slide (no bends): its old per-note flags are still ON,
        // yet the global switches control head and tail cues.
        var straight = RmFreeEditingService.CreateRmStraightSlide(0, new BeatPosition(12, 0, 1), new BeatPosition(13, 0, 1), 4);
        Assert(straight.RmKeysoundHead && straight.RmKeysoundMiddle && straight.RmKeysoundTail,
            "old per-note flags on the straight slide stay ON (they are no longer authoritative)");
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Node = true;
        RmSlideKeysoundPreferences.Tail = true;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(straight, 4).Select(step => (step.Beat.Value, step.Part)),
            new[] { (12.0, RmSlideKeysoundPart.Head), (13.0, RmSlideKeysoundPart.Tail) },
            "straight vertical slide: global head + tail (no nodes)");
        RmSlideKeysoundPreferences.Head = false;
        RmSlideKeysoundPreferences.Tail = false;
        AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(straight, 4).Count, 0,
            "global 开头/尾部 off silences the straight slide although its old flags are on");

        // A horizontal-only slide is both head and tail on the same beat.
        var single = RmFreeEditingService.CreateRmSlide(0, new BeatPosition(4, 0, 1), 4,
            [(new BeatPosition(4, 0, 1), 159)]);
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Tail = true;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Select(step => (step.Beat.Value, step.Part)),
            new[] { (4.0, RmSlideKeysoundPart.Head) }, "single horizontal step plays once (head wins on the shared beat)");
        RmSlideKeysoundPreferences.Head = false;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Select(step => step.Part),
            new[] { RmSlideKeysoundPart.Tail }, "global 开头 off leaves the tail cue on that beat");
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Tail = false;
        CollectionEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Select(step => step.Part),
            new[] { RmSlideKeysoundPart.Head }, "global 尾部 off keeps the head cue");
        RmSlideKeysoundPreferences.Head = false;
        AssertEqual(RmFreeEditingService.GetSlideKeysoundSteps(single, 4).Count, 0, "single step disabled by both global switches");

        // Export (ksh/ksm/kst) follows the GLOBAL switches too — the note's stale
        // per-note flags (all true here) must not resurrect a switched-off cue.
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Node = false;
        RmSlideKeysoundPreferences.Tail = false;
        staircase.RmKeysoundHead = true;
        staircase.RmKeysoundMiddle = true;
        staircase.RmKeysoundTail = true;
        var chart = BuildRmDocument();
        chart.Notes.Add(staircase);
        chart.Normalize();
        var json = MalodyMcSerializer.Serialize(chart);
        var root = JsonNode.Parse(json)!.AsObject();
        var exported = root["note"]!.AsArray().OfType<JsonObject>().Single(n => n["seg"] != null);
        Assert(!exported.ContainsKey("ksh"), "global head on -> ksh omitted");
        AssertEqual((int)exported["ksm"]!, 0, "global node off -> ksm exported as 0");
        AssertEqual((int)exported["kst"]!, 0, "global tail off -> kst exported as 0");
        var parsed = MalodyMcSerializer.Parse(json, null, "tester");
        var reimported = parsed.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
        Assert(reimported.RmKeysoundHead && !reimported.RmKeysoundMiddle && !reimported.RmKeysoundTail,
            "file flags describe the global switches that were active at export");
        RmSlideKeysoundPreferences.Head = true;
        RmSlideKeysoundPreferences.Node = true;
        RmSlideKeysoundPreferences.Tail = true;
        var allOn = JsonNode.Parse(MalodyMcSerializer.Serialize(parsed))!.AsObject()["note"]!.AsArray()
            .OfType<JsonObject>().Single(n => n["seg"] != null);
        Assert(!allOn.ContainsKey("ksh") && !allOn.ContainsKey("ksm") && !allOn.ContainsKey("kst"),
            "global all on -> export omits ksh/ksm/kst even though the parsed note flags were off");
    }
    finally
    {
        RmSlideKeysoundPreferences.Head = saved.Head;
        RmSlideKeysoundPreferences.Node = saved.Node;
        RmSlideKeysoundPreferences.Tail = saved.Tail;
    }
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


Test("4KSP vsc export orders bumper rows before hold rows at the same timestamp (MalodyV layering)", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Order", Bpm = 120 },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    // Holds added first so document order cannot accidentally satisfy the test.
    // MalodyV 4KSP paints earlier rows above later rows at the same timestamp,
    // so the bumper row must come BEFORE the hold row to stay above a long note.
    chart.Notes.Add(new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(2), VividType = 2, VividWidth = 1 });
    chart.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 1, VividWidth = 2 });
    chart.Normalize();
    var lines = VividChartSerializer.SerializeVsc(chart).Split('\n');
    var holdIndex = Array.FindIndex(lines, l => l.StartsWith("500.00,2,", StringComparison.Ordinal));
    var bumperIndex = Array.FindIndex(lines, l => l.StartsWith("500.00,1,", StringComparison.Ordinal));
    Assert(holdIndex >= 0 && bumperIndex >= 0, "both hold and bumper rows exported");
    Assert(bumperIndex < holdIndex, "bumper row comes before hold row at the same timestamp so MalodyV paints it above the hold");
});


Test("Malody key and RM metadata video/bga round-trip through meta.video & meta.bga", () =>
{
    var temp = Path.Combine(Path.GetTempPath(), "luma_video_bga_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        foreach (var rm in new[] { false, true })
        {
            var doc = new ChartDocument
            {
                KeyCount = 4,
                IsRmFree = rm,
                Metadata = new ChartMetadata
                {
                    Title = "Video", Artist = "A", Version = "Test", Creator = "c",
                    Bpm = 120, AudioFile = "song.ogg",
                    VideoFile = "bg.mp4", StoryboardFile = "story.uis", StoryboardSkinFile = "story.asm", VideoOffsetMs = -250
                },
                Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
            };
            doc.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(0) });
            var path = Path.Combine(temp, rm ? "rm.mc" : "key.mc");
            MalodyMcSerializer.Save(doc, path);
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            var meta = json["meta"]!.AsObject();
            Assert((string?)meta["video"] == "bg.mp4", "meta.video written (" + (rm ? "RM" : "key") + ")");
            Assert((string?)meta["bga"] == "story.uis", "meta.bga written (" + (rm ? "RM" : "key") + ")");
            Assert((string?)meta["mode_ext"]!["skin"] == "story.asm", "mode_ext.skin written (" + (rm ? "RM" : "key") + ")");
            Assert(Math.Abs(((double?)meta["_luma_video_offset"] ?? double.NaN) + 250) < 0.001, "video offset meta written");
            var loaded = MalodyMcSerializer.Load(path);
            Assert(loaded.Metadata.VideoFile == "bg.mp4", "video loaded back (" + (rm ? "RM" : "key") + ")");
            Assert(loaded.Metadata.StoryboardFile == "story.uis", "storyboard loaded back (" + (rm ? "RM" : "key") + ")");
            Assert(loaded.Metadata.StoryboardSkinFile == "story.asm", "storyboard skin loaded back (" + (rm ? "RM" : "key") + ")");
            Assert(Math.Abs(loaded.Metadata.VideoOffsetMs - (-250)) < 0.001, "video offset loaded back");
            // Clearing must drop the keys instead of leaving stale references.
            loaded.Metadata.VideoFile = "";
            loaded.Metadata.StoryboardFile = "";
            loaded.Metadata.StoryboardSkinFile = "";
            loaded.Metadata.VideoOffsetMs = 0;
            MalodyMcSerializer.Save(loaded, path);
            var cleared = JsonNode.Parse(File.ReadAllText(path))!;
            Assert(cleared["meta"]!["video"] is null, "cleared meta.video removed");
            Assert(cleared["meta"]!["bga"] is null, "cleared meta.bga removed");
            Assert(cleared["meta"]!["mode_ext"]!["skin"] is null, "cleared mode_ext.skin removed");
            Assert(cleared["meta"]!["_luma_video_offset"] is null, "cleared video offset removed");
        }
        // Legacy files keep unknown meta intact while surfacing video/bga fields.
        var legacyPath = Path.Combine(temp, "legacy.mc");
        File.WriteAllText(legacyPath, "{\"meta\":{\"creator\":\"c\",\"background\":\"a.png\",\"video\":\"v.webm\",\"bga\":\"legacy.uis\",\"mode\":0,\"mode_ext\":{\"column\":4},\"song\":{\"title\":\"T\",\"file\":\"s.ogg\"}},\"time\":[{\"beat\":[0,0,1],\"bpm\":120}],\"note\":[]}");
        var legacy = MalodyMcSerializer.Load(legacyPath);
        Assert(legacy.Metadata.VideoFile == "v.webm" && legacy.Metadata.StoryboardFile == "legacy.uis", "legacy video/bga read");
        Assert(legacy.UnknownMeta["video"] is null && legacy.UnknownMeta["bga"] is null, "video/bga not duplicated in UnknownMeta");
    }
    finally { Directory.Delete(temp, true); }
});

Test("UIS storyboard builder writes fadable/movable layers and validates references", () =>
{
    var header = UisStoryboard.DefaultHeader();
    Assert(UisStoryboard.NextLayerName(header) == "bg1", "first layer name");
    var snippet = UisStoryboard.BuildLayerSnippet(new UisLayerSpec(
        "bg1", "layer1.png", 1000, 500, 4000, 600, "上浮", 50, 100, -1));
    Assert(snippet.Contains(":bg1_m") && snippet.Contains("_bg1"), "motion and layer sections");
    Assert(snippet.Contains("tex=layer1.png") && snippet.Contains("motion=bg1_m"), "texture and motion link");
    Assert(snippet.Contains("name=fade,from=0,to=100,atime=(1000,1500)"), "fade-in entry");
    Assert(snippet.Contains("name=fade,from=100,to=0,atime=(3400,4000)"), "fade-out entry");
    Assert(snippet.Contains("name=my,from=50%+50,to=50%,atime=(1000,1500)"), "slide-up motion entry");
    Assert(snippet.Contains("anchor=5") && snippet.Contains("zindex=-1") && snippet.Contains("opacity=0"), "layer layout props");
    var script = header + snippet;
    Assert(UisStoryboard.NextLayerName(script) == "bg2", "next layer name skips used layer");
    var warnings = UisStoryboard.Validate(script);
    Assert(warnings.Count == 0, "generated script validates: " + string.Join("; ", warnings));
    var left = UisStoryboard.BuildLayerSnippet(new UisLayerSpec("l2", "l2.png", 0, 0, 1000, 0, "从左滑入", 80));
    Assert(left.Contains("name=movex,from=50%-80,to=50%") && left.Contains("opacity=100"), "left slide with no fade keeps opacity");
    var broken = script + "\n_missing\n    tex=x.png\n    motion=nope\n";
    var brokenWarnings = UisStoryboard.Validate(broken);
    Assert(brokenWarnings.Any(w => w.Contains("nope")), "missing motion referenced is reported");
    Assert(UisStoryboard.IsValidStoryboardFileName("story.uis", out _) && !UisStoryboard.IsValidStoryboardFileName("../x.uis", out _), "file name validation");
    Assert(UisStoryboard.ReferencedTextures(script).SequenceEqual(["layer1.png"]), "referenced textures listed");
});


Test("4KSP difficulty info edits drive info.json and no longer defaults to encore 0", () =>
{
    var temp = Path.Combine(Path.GetTempPath(), "luma_vivid_diff_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        var doc = new ChartDocument
        {
            IsVivid4Ksp = true, KeyCount = 4,
            Metadata = new ChartMetadata { Title = "T", Artist = "A", Version = "Hard", Creator = "wildcanyon", Bpm = 180, AudioFile = "song.ogg" },
            Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 180 }]
        };
        doc.Vivid = VividChartData.CreateDefault(doc);
        doc.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.Zero });
        Assert(doc.Vivid.SlotIndex == 1, "new 4KSP chart defaults to slot 1 (opening), not encore");
        var first = VividDifficulty.Read(doc);
        Assert(first.Slot == 1, "read default slot 1");

        var path = Path.Combine(temp, "default.mcz");
        VividChartSerializer.ExportMcz(doc, path);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
        {
            var entry = zip.Entries.First(e => e.Name == "info.json");
            using var reader = new StreamReader(entry.Open());
            var info = JsonNode.Parse(reader.ReadToEnd())!.AsObject();
            Assert((string?)info["difficulty_display_1"] == "Hard", "default display falls back to chart version on slot 1");
            Assert((double?)info["difficulty_constant_1"] == 0, "default constant 0");
            Assert((string?)info["note_designer_1"] == "wildcanyon", "default designer = creator");
            Assert((bool?)info["has_encore"] == false, "slot 1 chart is not encore");
        }

        VividDifficulty.Write(doc, 3, "15", 15.5, "wildcanyon");
        Assert(doc.Vivid.SlotIndex == 3, "slot 3 selected");
        Assert(VividDifficulty.ReadSlot(doc, 1).Display == "0" && VividDifficulty.ReadSlot(doc, 4).Display == "0", "other slots cleared");
        var third = Path.Combine(temp, "slot3.mcz");
        VividChartSerializer.ExportMcz(doc, third);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(third))
        {
            var entry = zip.Entries.First(e => e.Name == "info.json");
            using var reader = new StreamReader(entry.Open());
            var info = JsonNode.Parse(reader.ReadToEnd())!.AsObject();
            Assert((string?)info["difficulty_display_3"] == "15", "slot 3 display exported");
            Assert(Math.Abs(((double?)info["difficulty_constant_3"] ?? double.NaN) - 15.5) < 1e-9, "slot 3 constant exported");
            Assert((string?)info["note_designer_3"] == "wildcanyon", "slot 3 designer preserved (not overwritten by creator)");
            Assert((bool?)info["has_encore"] == false, "slot 3 has_encore false");
        }
        var reimported = VividChartSerializer.ImportMcz(third);
        Assert(reimported.Vivid!.SlotIndex == 3, "re-import detects the filled slot 3");

        VividDifficulty.Write(doc, 4, "Encore 16", 16, "mapper");
        var fourth = Path.Combine(temp, "slot4.mcz");
        VividChartSerializer.ExportMcz(doc, fourth);
        var encore = VividChartSerializer.ImportMcz(fourth);
        Assert(encore.Vivid!.SlotIndex == 4, "encore re-import keeps slot 4");
        Assert(VividDifficulty.Read(encore).HasEncore && VividDifficulty.Read(encore).Display == "Encore 16", "encore info round-trip");
    }
    finally { Directory.Delete(temp, true); }
});

Test("UIS storyboard builder can parse its own simple scripts back into layer specs", () =>
{
    var specs = new List<UisLayerSpec>
    {
        new("bg1", "layer1.png", 1000, 500, 4000, 600, "上浮", 50, 100, -1),
        new("bg2", "layer2.png", 2000, 0, 5000, 0, "从左滑入", 80, 80, -2)
    };
    var script = UisStoryboard.BuildScript(specs);
    Assert(UisStoryboard.TryParseSimpleLayers(script, out var parsed, out var error), "simple script parses: " + error);
    Assert(parsed.Count == 2, "both layers parsed");
    Assert(parsed[0].Name == "bg1" && parsed[0].TextureFile == "layer1.png", "layer identity");
    Assert(Math.Abs(parsed[0].StartMs - 1000) < 0.01 && Math.Abs(parsed[0].EndMs - 4000) < 0.01, "start/end restored");
    Assert(Math.Abs(parsed[0].FadeInMs - 500) < 0.01 && Math.Abs(parsed[0].FadeOutMs - 600) < 0.01, "fade durations restored");
    Assert(parsed[0].MotionKind == "上浮" && Math.Abs(parsed[0].MotionDistancePx - 50) < 0.01, "motion restored");
    Assert(parsed[0].ZIndex == -1 && Math.Abs(parsed[0].OpacityPercent - 100) < 0.01, "layer props restored");
    Assert(parsed[1].MotionKind == "从左滑入" && Math.Abs(parsed[1].MotionDistancePx - 80) < 0.01, "left slide restored");
    Assert(Math.Abs(parsed[1].OpacityPercent - 80) < 0.01 && Math.Abs(parsed[1].FadeInMs) < 0.01, "no-fade opacity restored");
    var advanced = "@if <1.777\n_bg\n    tex=x.png\n@endif\n";
    Assert(!UisStoryboard.TryParseSimpleLayers(advanced, out _, out _), "advanced script falls back to raw mode");
});


Test("Malody skin .asm builder writes custom image modules with fade/move animations", () =>
{
    var layers = new List<UisLayerSpec>
    {
        new("bg1", "layer1.png", 1000, 500, 4000, 600, "上浮", 50, 100, -1, "50%,50%", "100%,100%", 5),
        new("bg2", "layer2.png", 0, 0, 5000, 0, "从左滑入", 80, 80, -2, "50%,50%", "80%,60%", 5)
    };
    var bytes = MalodySkinFile.Build(layers, "wildcanyon", "My Chart", "bg.mp4");
    Assert(bytes.Length > 30, "skin bytes emitted");

    // Minimal protobuf reader for verification.
    static ulong ReadVarint(byte[] data, ref int pos)
    {
        ulong r = 0; var shift = 0;
        while (true)
        {
            var b = data[pos++]; r |= (ulong)(b & 0x7f) << shift;
            if (b < 0x80) return r; shift += 7;
        }
    }
    static (int Field, int Wire, ulong Varint, byte[] Bytes) ReadAt(byte[] data, ref int pos)
    {
        var tag = ReadVarint(data, ref pos);
        var field = (int)(tag >> 3); var wire = (int)(tag & 7);
        if (wire == 0) return (field, wire, ReadVarint(data, ref pos), []);
        if (wire == 2)
        {
            var len = (int)ReadVarint(data, ref pos); var slice = data[pos..(pos + len)]; pos += len;
            return (field, wire, 0, slice);
        }
        if (wire == 5) { var slice = data[pos..(pos + 4)]; pos += 4; return (field, wire, 0, slice); }
        throw new Exception("unexpected wire " + wire);
    }
    static List<(int Field, int Wire, ulong Varint, byte[] Bytes)> Parse(byte[] data)
    {
        var list = new List<(int, int, ulong, byte[])>();
        var p = 0;
        while (p < data.Length) list.Add(ReadAt(data, ref p));
        return list;
    }
    static string Str(byte[] b) => System.Text.Encoding.UTF8.GetString(b);
    static float F32(byte[] b) => BitConverter.ToSingle(b, 0);
    static ulong First(List<(int Field, int Wire, ulong Varint, byte[] Bytes)> f, int field)
    {
        foreach (var x in f) if (x.Field == field) return x.Varint;
        return 0;
    }
    static byte[] FirstBytes(List<(int Field, int Wire, ulong Varint, byte[] Bytes)> f, int field)
    {
        foreach (var x in f) if (x.Field == field) return x.Bytes;
        return [];
    }
    static float FirstFloat(List<(int Field, int Wire, ulong Varint, byte[] Bytes)> f, int field)
    {
        foreach (var x in f) if (x.Field == field) return F32(x.Bytes);
        return 0;
    }
    var top = Parse(bytes);
    Assert(First(top, 1) > 0 || top.Any(t => t.Field == 1), "meta written");
    var modules = top.Where(t => t.Field == 3).Select(t => Parse(t.Bytes)).ToList();
    Assert(modules.Count == 3, "two image modules + one video module written");
    var first = modules[0];
    Assert(First(first, 1) == 99 && First(first, 2) == 5000, "usage=99 type=5000 (CustomImage)");
    var meta = Parse(FirstBytes(first, 3));
    Assert(Str(FirstBytes(meta, 1)) == "LumaChart" && Str(FirstBytes(meta, 3)) == "bg1", "module meta/desc");
    var param = Parse(FirstBytes(first, 6));
    Assert(First(param, 2) == 4 && Math.Abs(FirstFloat(param, 4) - 50) < 0.01 && Math.Abs(FirstFloat(param, 5) - 50) < 0.01, "centered param 50%,50%");
    Assert(First(param, 6) == 0, "fade-in layer base alpha 0");
    Assert(First(param, 7) == 1, "background layer");
    var image = Parse(FirstBytes(first, 7));
    Assert(Str(FirstBytes(image, 1)) == "layer1.png", "image file");
    Assert(Math.Abs(FirstFloat(image, 6) - 100) < 0.01 && Math.Abs(FirstFloat(image, 7) - 100) < 0.01, "image size percent");
    var anims = first.Where(t => t.Field == 20).Select(t => Parse(t.Bytes)).ToList();
    Assert(anims.Count == 3, "fade-in + fade-out + slide-up animations (got " + anims.Count + ")");
    Assert(anims.Count(a => First(a, 1) == 10) == 2, "two alpha animations");
    var moveAnim = anims.Single(a => First(a, 1) == 2);
    Assert(Math.Abs(FirstFloat(moveAnim, 2) - 1000) < 0.01 && Math.Abs(FirstFloat(moveAnim, 3) - 1500) < 0.01, "move animation timing");
    Assert(Math.Abs(FirstFloat(moveAnim, 4) - (50 + 50.0 / 720.0 * 100.0)) < 0.01 && Math.Abs(FirstFloat(moveAnim, 5) - 50) < 0.01, "slide from below to center");
    var second = modules[1];
    var p2 = Parse(FirstBytes(second, 6));
    Assert(First(p2, 6) == 80, "no fade-in layer uses base opacity");
    var a2 = second.Where(t => t.Field == 20).Select(t => Parse(t.Bytes)).ToList();
    Assert(a2.Any(a => First(a, 1) == 1), "horizontal slide uses MoveX");
    var secondImage = Parse(FirstBytes(second, 7));
    Assert(Math.Abs(FirstFloat(secondImage, 6) - 80) < 0.01 && Math.Abs(FirstFloat(secondImage, 7) - 60) < 0.01, "second layer size");
    Assert(MalodySkinFile.MapAnchor(5) == 4 && MalodySkinFile.MapAnchor(7) == 0 && MalodySkinFile.MapAnchor(1) == 6, "anchor mapping");
    // CustomVideo module (type=5005): MalodyV SkinRuntimeVideo plays the chart's background video.
    var vmodule = modules[2];
    Assert(First(vmodule, 1) == 99 && First(vmodule, 2) == 5005, "video module usage=99 type=5005 (CustomVideo)");
    var vmeta = Parse(FirstBytes(vmodule, 3));
    Assert(Str(FirstBytes(vmeta, 3)) == "bgvideo", "video module desc");
    var vparam = Parse(FirstBytes(vmodule, 6));
    Assert(First(vparam, 2) == 4 && First(vparam, 6) == 100 && First(vparam, 7) == 1 && First(vparam, 8) == 8000, "video param center/alpha100/background/below layers");
    var vimage = Parse(FirstBytes(vmodule, 7));
    Assert(Str(FirstBytes(vimage, 1)) == "bg.mp4", "video file in Module.Image.file");
    Assert(First(vimage, 4) == 100, "video fps=100 (playbackSpeed 1.0)");
    Assert(First(vimage, 5) == 1, "video repeat=1 (looping)");
    Assert(Math.Abs(FirstFloat(vimage, 6) - 100) < 0.01 && Math.Abs(FirstFloat(vimage, 7) - 100) < 0.01, "video size 100%x100%");
});

Test("SDVX arc/big notes: style, Luma round-trip and MalodyV conversions", () =>
{
    // Style normalization: arc default 0.5-lane width, 8 half-lane slots across 4 lanes.
    var arcStyle = new VividNoteStyle(1, false, false, false)
    {
        Kind = 20,
        SdvxWidthLanes = 0.5,
        SdvxFreePlacement = false,
        SdvxOutOfBounds = true,
        SdvxSeamless = true,
        SdvxEffect = 9,
        Color = null
    }.Normalized();
    AssertEqual(arcStyle.Kind, 20, "arc kind kept");
    Assert(Math.Abs(arcStyle.SdvxWidthLanes - 0.5) < 1e-9, "arc default width 0.5 lane");
    Assert(arcStyle.SdvxOutOfBounds && arcStyle.SdvxSeamless && arcStyle.SdvxEffect == 9, "arc flags/effect kept");
    Assert(arcStyle.Label.Contains("SDVX 音弧"), "arc label");
    Assert(arcStyle.Color == "#3EC7FF", "arc default colour is an explicit chosen blue (no auto left/right colouring)");
    Assert(arcStyle.SdvxOpacity == 50, "arc default opacity 50%");
    AssertEqual(arcStyle.SdvxEffectStrength, 100, "arc default effect strength 100%");

    var bigStyle = new VividNoteStyle(1, false, false, false)
    {
        Kind = 21, Width = 1, Strict = true, Mine = true, SdvxEffect = 5
    }.Normalized();
    AssertEqual(bigStyle.Kind, 21, "big note kind kept");
    AssertEqual(bigStyle.Width, 2, "big note spans 2 lanes");
    Assert(!bigStyle.Strict && !bigStyle.Mine, "big note ignores strict/mine");
    AssertEqual(bigStyle.SdvxEffect, 5, "big note FX filter effect kept");
    Assert(bigStyle.Color == "#FF9A2E", "big note default colour is explicit orange");
    AssertEqual(bigStyle.SdvxOpacity, 50, "big note default opacity 50%");
    AssertEqual(bigStyle.SdvxEffectStrength, 100, "big note default effect strength 100%");
    var redArc = new VividNoteStyle(1, false, false, false) { Kind = 20, Color = "#FF5C68", SdvxOpacity = 25 }.Normalized();
    Assert(redArc.Color == "#FF5C68", "arc keeps user-selected red regardless of position");
    AssertEqual(redArc.SdvxOpacity, 25, "arc opacity option kept");

    var chart = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "SDVX Test", Artist = "Tester", Creator = "me", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    var arc = new ChartNote
    {
        Lane = 0,
        Beat = BeatPosition.FromDouble(1),
        EndBeat = BeatPosition.FromDouble(2),
        VividType = 20,
        VividWidth = 1,
        VividColor = "#3EC7FF",
        VividPlaySound = false,
        BgStartX = 0.1875,
        BgEndX = 0.8125,
        BgStartWidth = 0.125,
        BgEndWidth = 0.125,
        BgCurveBefore = 0,
        BgCurveAfter = 0,
        SdvxFreePlacement = true,
        SdvxOutOfBounds = true,
        SdvxSeamless = true,
        SdvxEffect = 12,
        SdvxEffectStrength = 150,
        SdvxWidthLanes = 0.5,
        SdvxOpacity = 25
    };
    var bigSingle = new ChartNote
    {
        Lane = 0,
        Beat = BeatPosition.FromDouble(3),
        VividType = 21,
        VividWidth = 2,
        VividColor = null,
        SdvxEffect = 2,
        SdvxWidthLanes = 2
    };
    var bigHold = new ChartNote
    {
        Lane = 2,
        Beat = BeatPosition.FromDouble(4),
        EndBeat = BeatPosition.FromDouble(5),
        VividType = 21,
        VividWidth = 2,
        SdvxEffect = 7,
        SdvxWidthLanes = 2
    };
    var horizontalArc = new ChartNote
    {
        Lane = 2,
        Beat = BeatPosition.FromDouble(6),
        EndBeat = BeatPosition.FromDouble(6),
        VividType = 20,
        VividWidth = 1,
        BgStartX = 0.5,
        BgEndX = 0.75,
        SdvxWidthLanes = 0.5
    };
    chart.Notes.AddRange([arc, bigSingle, bigHold, horizontalArc]);
    chart.Normalize();

    // Luma working copy round-trip keeps SDVX-specific metadata.
    var json = MalodyMcSerializer.Serialize(chart);
    Assert(json.Contains("luma_sdvx_seamless") && json.Contains("luma_sdvx_effect") && json.Contains("luma_sdvx_free") && json.Contains("luma_sdvx_oob") && json.Contains("luma_sdvx_strength"),
        "SDVX luma fields written to working mc");
    var parsed = MalodyMcSerializer.Parse(json);
    var parsedArc = parsed.Notes.Single(n => n.VividType == 20 && n.EndBeat.HasValue && n.BgEndX > 0.5 && n.BgStartX < 0.5);
    Assert(parsedArc.SdvxFreePlacement && parsedArc.SdvxOutOfBounds && parsedArc.SdvxSeamless &&
           parsedArc.SdvxEffect == 12 && parsedArc.SdvxEffectStrength == 150 && Math.Abs(parsedArc.SdvxWidthLanes - 0.5) < 1e-9, "arc SDVX metadata round-trips");
    Assert(Math.Abs(parsedArc.BgStartX - 0.1875) < 1e-9 && Math.Abs(parsedArc.BgEndX - 0.8125) < 1e-9, "arc endpoints round-trip");
    Assert(!parsedArc.VividPlaySound, "arc key-sound switch round-trips");
    // Find the arc with opacity (horizontalArc is created with default 50; first arc has 25).
    var parsedOpacityArc = parsed.Notes.First(n => n.VividType == 20 && n.SdvxOpacity == 25);
    Assert(parsedOpacityArc.SdvxOpacity == 25, "arc opacity survives Luma round-trip");
    Assert(parsed.Notes.Count(n => n.VividType == 20) == 2, "both arcs (incl. horizontal) kept");
    Assert(parsed.Notes.Count(n => n.VividType == 21) == 2, "both big notes kept");

    // Export into MalodyV 4KSP (.vsc): arcs are Luma-only (not exported), FX big
    // notes become a 2-lane bumper (single) or two ordinary holds (long).
    var vsc = VividChartSerializer.SerializeVsc(chart);
    Assert(vsc.Contains("1500.00,1,0,"), "FX single exported as 2-lane bumper type 1 lane 0");
    Assert(vsc.Contains("2000.00,2,2,") && vsc.Contains("2000.00,2,3,"), "FX hold exported as holds in lanes 2 and 3");
    Assert(!vsc.Contains("3000.00,"), "arcs (incl. horizontal) are not exported to MalodyV");
    Assert(SdvxEffectCatalog.ValidFor(8, 20) && !SdvxEffectCatalog.ValidFor(8, 21) &&
           SdvxEffectCatalog.ValidFor(4, 21) && SdvxEffectCatalog.All.Count == 16, "SDVX effect catalog validity");
});

Test("SDVX arcs/big notes: paste keeps overlapping-X arcs, mirror reflects X, playback video meta round-trips", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "SDVX Edit", Artist = "T", Creator = "me", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    var arcA = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(1), VividType = 20, VividWidth = 1, VividColor = "#3EC7FF", BgStartX = 0.0625, BgEndX = 0.1875, SdvxWidthLanes = 0.5, SdvxOpacity = 50, SdvxSeamless = true };
    var arcB = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(1), VividType = 20, VividWidth = 1, VividColor = "#3EC7FF", BgStartX = 0.3125, BgEndX = 0.4375, SdvxWidthLanes = 0.5, SdvxOpacity = 50 };
    var big = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(2), VividType = 21, VividWidth = 2, VividColor = "#FF9A2E", SdvxWidthLanes = 2, SdvxOpacity = 50 };
    chart.Notes.AddRange([arcA, arcB, big]);
    chart.Normalize();
    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    var ids = session.Document.Notes.Select(n => n.Id).ToArray();
    var clipboard = MixedSelectionEditingService.Copy(session, ids, []);
    var pasted = MixedSelectionEditingService.Paste(session, clipboard, new BeatPosition(4, 0, 1));
    AssertEqual(pasted.NoteCount, 3, "both same-beat arcs and the big note paste");
    var pastedArcs = session.Document.Notes.Where(n => n.VividType == 20 && n.Beat.Value >= 4).ToList();
    AssertEqual(pastedArcs.Count, 2, "two arcs at different X are not deduplicated");
    Assert(pastedArcs.Any(a => Math.Abs(a.BgStartX - 0.0625) < 1e-9) && pastedArcs.Any(a => Math.Abs(a.BgStartX - 0.3125) < 1e-9), "arc X positions kept");
    Assert(pastedArcs.All(a => a.EndBeat.HasValue && Math.Abs(a.EndBeat.Value.Value - a.Beat.Value) < 1e-9), "horizontal arc EndBeat == Beat survives paste");

    // Mirror pasted arcs: endpoints reflect around 0.5 and lane is recomputed.
    var pastedIds = pasted.NoteIds.ToArray();
    session.Selection.Clear();
    session.Selection.UnionWith(pastedIds);
    var mirrored = NoteMirrorEditingService.MirrorSelection(session, session.Selection);
    Assert(mirrored >= 3, "mirror changed the arcs and the big note");
    var mirroredArcs = session.Document.Notes.Where(n => n.VividType == 20 && n.Beat.Value >= 4).ToList();
    Assert(mirroredArcs.Any(a => Math.Abs(a.BgStartX - 0.9375) < 1e-6 && Math.Abs(a.BgEndX - 0.8125) < 1e-6), "arc A mirrored X reflected");
    Assert(mirroredArcs.Any(a => Math.Abs(a.BgStartX - 0.6875) < 1e-6 && Math.Abs(a.BgEndX - 0.5625) < 1e-6), "arc B mirrored X reflected");
    var mirroredBig = session.Document.Notes.Single(n => n.VividType == 21 && n.Beat.Value >= 5);
    AssertEqual(mirroredBig.Lane, 2, "big note mirrored from left pair to right pair");

    // Playback video metadata round-trips.
    chart.Metadata.PlaybackVideoFile = "luma_aligned_video.mp4";
    chart.Metadata.VideoOffsetMs = 1234;
    var json = MalodyMcSerializer.Serialize(chart);
    Assert(json.Contains("_luma_playback_video") && json.Contains("luma_aligned_video.mp4"), "playback video meta written");
    var reloaded = MalodyMcSerializer.Parse(json);
    AssertEqual(reloaded.Metadata.PlaybackVideoFile, "luma_aligned_video.mp4", "playback video meta reloaded");
});

Test("Export helper bakes video offset, writes info.asm/info.json and sets playback video meta", () =>
{
    var ffmpeg = LumaChart.Application.Exporting.VideoAlignmentService.FindFfmpeg();
    if (ffmpeg == null) return; // helper needs bundled tools/ffmpeg.exe (present in app output)
    var dir = Path.Combine(Path.GetTempPath(), "luma_video_export_spec_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var source = Path.Combine(dir, "src.mp4");
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = $"-y -hide_banner -loglevel error -f lavfi -i color=c=blue:s=160x90:d=2 -c:v libx264 -pix_fmt yuv420p \"{source}\"",
            UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true
        };
        using (var proc = System.Diagnostics.Process.Start(psi)!)
        {
            proc.StandardError.ReadToEnd();
            Assert(proc.WaitForExit(15000) && proc.ExitCode == 0, "ffmpeg can generate the fixture video");
        }
        var chart = new ChartDocument
        {
            KeyCount = 4, IsVivid4Ksp = true,
            FilePath = Path.Combine(dir, "chart.mc"),
            Metadata = new ChartMetadata { Title = "Video Export", Creator = "me", VideoFile = "src.mp4", VideoOffsetMs = 500 }
        };
        LumaChart.Application.Exporting.ChartPlaybackSkinWriter.ApplyExportAsync(chart).GetAwaiter().GetResult();
        AssertEqual(chart.Metadata.PlaybackVideoFile, "luma_aligned_video.mp4", "playback video points at baked file");
        AssertEqual(chart.Metadata.StoryboardSkinFile, "info.asm", "skin file is info.asm");
        Assert(File.Exists(Path.Combine(dir, "luma_aligned_video.mp4")), "aligned video generated");
        Assert(File.Exists(Path.Combine(dir, "info.asm")) && File.Exists(Path.Combine(dir, "info.json")), "MalodyV skin pair written");
        var asm = File.ReadAllBytes(Path.Combine(dir, "info.asm"));
        Assert(System.Text.Encoding.UTF8.GetString(asm).Contains("luma_aligned_video.mp4"), "info.asm references aligned video");
    }
    finally
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
});

Test("Localizer replaces stale info.asm/info.json/aligned video instead of creating info_2.asm", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "luma_localizer_spec_" + Guid.NewGuid().ToString("N"));
    var cache = Path.Combine(root, "cache");
    var chart = Path.Combine(root, "chart");
    Directory.CreateDirectory(cache);
    Directory.CreateDirectory(chart);
    try
    {
        File.WriteAllText(Path.Combine(cache, "info.asm"), "NEW-SKIN: luma_aligned_video.mp4");
        File.WriteAllText(Path.Combine(cache, "info.json"), "{\"title\":\"new\"}");
        File.WriteAllText(Path.Combine(cache, "luma_aligned_video.mp4"), "NEW-ALIGNED-VIDEO");
        File.WriteAllText(Path.Combine(chart, "info.asm"), "OLD-SKIN: original.mp4");
        File.WriteAllText(Path.Combine(chart, "info.json"), "{\"title\":\"old\"}");
        File.WriteAllText(Path.Combine(chart, "luma_aligned_video.mp4"), "OLD-ALIGNED-VIDEO");
        File.WriteAllText(Path.Combine(chart, "info_2.asm"), "OLD-COLLISION");
        var document = new ChartDocument
        {
            KeyCount = 4, IsVivid4Ksp = true,
            FilePath = Path.Combine(cache, "working.mc"),
            Metadata = new ChartMetadata
            {
                Title = "Skin", Creator = "me", VideoFile = "orig.mp4",
                StoryboardSkinFile = "info.asm", PlaybackVideoFile = "luma_aligned_video.mp4"
            }
        };
        DesktopChartAssetLocalizer.LocalizeAsync(
            document, Path.Combine(cache, "working.mc"), Path.Combine(chart, "1793196700.mc"), CancellationToken.None)
            .GetAwaiter().GetResult();
        AssertEqual(document.Metadata.StoryboardSkinFile, "info.asm", "skin reference stays canonical");
        AssertEqual(document.Metadata.PlaybackVideoFile, "luma_aligned_video.mp4", "aligned reference stays canonical");
        AssertEqual(File.ReadAllText(Path.Combine(chart, "info.asm")), "NEW-SKIN: luma_aligned_video.mp4", "stale info.asm is overwritten");
        AssertEqual(File.ReadAllText(Path.Combine(chart, "info.json")), "{\"title\":\"new\"}", "info.json is overwritten with its skin");
        AssertEqual(File.ReadAllText(Path.Combine(chart, "luma_aligned_video.mp4")), "NEW-ALIGNED-VIDEO", "stale aligned video is overwritten");
        Assert(!File.Exists(Path.Combine(chart, "info_3.asm")), "no new suffixed skin files are generated");
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
});

Test("Localizer heals an old info_2.asm reference back to loadable info.asm", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "luma_localizer_heal_spec_" + Guid.NewGuid().ToString("N"));
    var cache = Path.Combine(root, "cache");
    var chart = Path.Combine(root, "chart");
    Directory.CreateDirectory(cache);
    Directory.CreateDirectory(chart);
    try
    {
        File.WriteAllText(Path.Combine(cache, "info_2.asm"), "HEALED-SKIN: luma_aligned_video.mp4");
        File.WriteAllText(Path.Combine(chart, "info.asm"), "OLD-SKIN: original.mp4");
        var document = new ChartDocument
        {
            KeyCount = 4, IsVivid4Ksp = true,
            FilePath = Path.Combine(cache, "working.mc"),
            Metadata = new ChartMetadata { Title = "Heal", Creator = "me", StoryboardSkinFile = "info_2.asm" }
        };
        DesktopChartAssetLocalizer.LocalizeAsync(
            document, Path.Combine(cache, "working.mc"), Path.Combine(chart, "1793196700.mc"), CancellationToken.None)
            .GetAwaiter().GetResult();
        AssertEqual(document.Metadata.StoryboardSkinFile, "info.asm", "collision suffix is removed from metadata");
        AssertEqual(File.ReadAllText(Path.Combine(chart, "info.asm")), "HEALED-SKIN: luma_aligned_video.mp4", "suffixed skin content heals info.asm");
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
});

Test("Full package export overwrites canonical info.asm/aligned video with the working copy (no info_3/old-video mismatch)", () =>
{
    var ffmpeg = LumaChart.Application.Exporting.VideoAlignmentService.FindFfmpeg();
    if (ffmpeg == null) return;
    var root = Path.Combine(Path.GetTempPath(), "luma_export_skin_spec_" + Guid.NewGuid().ToString("N"));
    var cache = Path.Combine(root, "cache");
    var source = Path.Combine(root, "source");
    var scratch = Path.Combine(root, "scratch");
    Directory.CreateDirectory(cache);
    Directory.CreateDirectory(source);
    Directory.CreateDirectory(scratch);
    try
    {
        var video = Path.Combine(cache, "orig.mp4");
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = $"-y -hide_banner -loglevel error -f lavfi -i color=c=blue:s=160x90:d=2 -c:v libx264 -pix_fmt yuv420p \"{video}\"",
            UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true
        };
        using (var proc = System.Diagnostics.Process.Start(psi)!)
        {
            proc.StandardError.ReadToEnd();
            Assert(proc.WaitForExit(15000) && proc.ExitCode == 0, "ffmpeg can generate the package fixture video");
        }
        File.Copy(video, Path.Combine(source, "orig.mp4"));
        File.WriteAllText(Path.Combine(cache, "audio.ogg"), "AUDIO");
        File.WriteAllText(Path.Combine(source, "audio.ogg"), "AUDIO");
        File.WriteAllText(Path.Combine(cache, "info.asm"), "cache old skin");
        File.WriteAllText(Path.Combine(cache, "info.json"), "cache old info json");
        File.WriteAllText(Path.Combine(cache, "luma_aligned_video.mp4"), "cache old aligned");
        // Stale files already in the source library folder, like the user's chart folder.
        File.WriteAllText(Path.Combine(source, "info.asm"), "STALE-ORIGINAL-SKIN");
        File.WriteAllText(Path.Combine(source, "info_2.asm"), "STALE-COLLISION-SKIN");
        File.WriteAllText(Path.Combine(source, "info.json"), "{\"title\":\"stale\"}");
        File.WriteAllText(Path.Combine(source, "luma_aligned_video.mp4"), "STALE-OLD-ALIGNED-VIDEO");
        File.WriteAllText(Path.Combine(source, "1793196700.mc"), "{\"meta\":{\"mode\":0},\"note\":[]}");
        var chart = new ChartDocument
        {
            KeyCount = 4, IsVivid4Ksp = true,
            FilePath = Path.Combine(cache, "working.mc"),
            Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
            Metadata = new ChartMetadata
            {
                Title = "Skin Export", Artist = "Artist", Creator = "me", Bpm = 120,
                AudioFile = "audio.ogg", VideoFile = "orig.mp4", VideoOffsetMs = 500,
                StoryboardSkinFile = "info.asm", PlaybackVideoFile = "luma_aligned_video.mp4"
            }
        };
        chart.Vivid = VividChartData.CreateDefault(chart);
        var archive = Path.Combine(root, "out.mcz");
        LumaChart.Application.Exporting.MalodyFullPackageExportService.ExportAsync(
            new LumaChart.Application.Exporting.MalodyFullPackageExportRequest(
                chart, Path.Combine(source, "1793196700.mc"), archive, scratch))
            .GetAwaiter().GetResult();
        var cacheSkin = File.ReadAllBytes(Path.Combine(cache, "info.asm"));
        var cacheAligned = File.ReadAllBytes(Path.Combine(cache, "luma_aligned_video.mp4"));
        using var zip = ZipFile.OpenRead(archive);
        var mcEntry = zip.Entries.First(e => e.FullName.EndsWith(".mc", StringComparison.OrdinalIgnoreCase));
        using (var reader = new StreamReader(mcEntry.Open()))
        {
            var json = JsonNode.Parse(reader.ReadToEnd())!;
            var meta = json["meta"]!;
            AssertEqual(meta["mode_ext"]!["skin"]!.GetValue<string>(), "info.asm", "exported chart references canonical info.asm");
            AssertEqual(meta["_luma_playback_video"]!.GetValue<string>(), "luma_aligned_video.mp4", "exported chart references canonical aligned video");
        }
        byte[] EntryBytes(string name)
        {
            var entry = zip.Entries.Single(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));
            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        CollectionEqual(EntryBytes("info.asm"), cacheSkin, "exported info.asm is the fresh cache skin (not stale source copy or renamed info_3)");
        CollectionEqual(EntryBytes("luma_aligned_video.mp4"), cacheAligned, "exported aligned video is the fresh cache video");
        Assert(!System.Text.Encoding.UTF8.GetString(cacheSkin).Contains("info_2.asm"), "skin content does not point at a collision-suffixed skin");
        Assert(System.Text.Encoding.UTF8.GetString(cacheSkin).Contains("luma_aligned_video.mp4"), "fresh skin points at luma_aligned_video.mp4");
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
});


Test("Arc multi-curve kinds and sky notes persist, normalize and validate correctly", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "Arc & Sky", Artist = "T", Creator = "me", Bpm = 120 },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    var curves = VividNoteStyle.ArcCurveTypes;
    var i = 0;
    foreach (var curve in curves)
    {
        chart.Notes.Add(new ChartNote
        {
            Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(1 + i * 2), EndBeat = BeatPosition.FromDouble(1.75 + i * 2),
            VividType = 22, VividWidth = 1, VividColor = "#C49CFF", BgStartX = 0.0625, BgEndX = 0.9375,
            BgStartWidth = 0.125, BgEndWidth = 0.125, SdvxWidthLanes = 0.5, SdvxOpacity = 50, SdvxCurveType = curve
        });
        i++;
    }
    var skyA = new ChartNote
    {
        Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(30), VividType = 23, VividWidth = 1,
        VividColor = "#3EC7FF", BgStartX = 0.13, SdvxWidthLanes = 1, SdvxOpacity = 50
    };
    var skyB = new ChartNote
    {
        Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(30), VividType = 23, VividWidth = 1,
        VividColor = "#3EC7FF", BgStartX = 0.61, SdvxWidthLanes = 1, SdvxOpacity = 50
    };
    var normal = new ChartNote { Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(30), VividType = 0, VividWidth = 1 };
    chart.Notes.AddRange([skyA, skyB, normal]);
    chart.Normalize();
    Assert(chart.Notes.Where(n => n.VividType == 22).Select(n => VividNoteStyle.FromNote(n).SdvxCurveType)
        .SequenceEqual(curves), "all Arc curve types survive Normalize");
    var normalizedSkies = chart.Notes.Where(n => n.VividType == 23).ToList();
    AssertEqual(normalizedSkies.Count, 2, "both sky notes kept");
    Assert(normalizedSkies.Any(n => Math.Abs(n.BgStartX - 0.13) < 1e-9) && normalizedSkies.Any(n => Math.Abs(n.BgStartX - 0.61) < 1e-9), "sky free X keeps exact positions");
    Assert(normalizedSkies.All(n => n.EndBeat == null), "sky notes are not holds");
    AssertEqual(VividNoteStyle.FromNote(normalizedSkies[0]).Kind, 23, "sky kind read back");
    // The two sky notes at different X and the normal tap overlap in lane 0, but
    // this is not an error: sky notes only flag complete (beat+X+width) overlap.
    Assert(!ChartValidator.Validate(chart).Any(issue => issue.Message.Contains("重叠")), "different-X sky notes and normal notes do not trigger overlap");
    // Round-trip the new curve and sky fields through the native MC serializer.
    var json = MalodyMcSerializer.Serialize(chart);
    var parsed = MalodyMcSerializer.Parse(json);
    parsed.Normalize();
    Assert(parsed.Notes.Where(n => n.VividType == 22).Select(n => VividNoteStyle.FromNote(n).SdvxCurveType)
        .OrderBy(x => x).SequenceEqual(curves.OrderBy(x => x)), "Arc curve types round-trip through MC");
    AssertEqual(parsed.Notes.Count(n => n.VividType == 23), 2, "sky notes round-trip through MC");
    Assert(parsed.Notes.Where(n => n.VividType == 23).Any(n => Math.Abs(n.BgStartX - 0.61) < 1e-9), "sky X round-trips through MC");
    // Exact duplicate sky note IS complete overlap and must be flagged.
    var dup = normalizedSkies[0].Clone();
    dup.Id = Guid.NewGuid();
    chart.Notes.Add(dup);
    Assert(ChartValidator.Validate(chart).Any(issue => issue.Message.Contains("完全重叠的天键")), "complete sky overlap is reported");
});

Test("OOB line positions use 1:1 timeline numbering: 5 -> 7 = beat 4 -> 6, 32,1/4 = beat 31.25", () =>
{
    Assert(VividMeasureLine.TryParse("5", out var first, out var firstCanonical), "5 parses");
    Assert(Math.Abs(first - 4.0) < 1e-9, $"line 5 = stored beat 4, got {first}");
    AssertEqual(firstCanonical, "5", "canonical line 5");
    Assert(VividMeasureLine.TryParse("7", out var last, out var lastCanonical), "7 parses");
    Assert(Math.Abs(last - 6.0) < 1e-9, $"line 7 = stored beat 6, got {last}");
    AssertEqual(lastCanonical, "7", "canonical line 7");
    AssertEqual(VividMeasureLine.Format(4.0), "5", "stored beat 4 formats as display line 5");
    AssertEqual(VividMeasureLine.Format(6.0), "7", "stored beat 6 formats as display line 7");
    // Regression for "set 5-7 but it appeared at 17-25": old conversion multiplied by 4.
    Assert(Math.Abs((first + 1.0) - 5.0) < 1e-9 && Math.Abs((last + 1.0) - 7.0) < 1e-9,
        "timeline display lines for stored beats 4..6 are 5..7, not 17..25");

    Assert(VividMeasureLine.TryParse("32,1/4", out var beat, out var canonical), "32,1/4 parses");
    Assert(Math.Abs(beat - 31.25) < 1e-9, $"32,1/4 = line 32 + 1/4 = stored beat 31.25, got {beat}");
    AssertEqual(canonical, "32,1/4", "canonical keeps the exact fraction");
    Assert(VividMeasureLine.TryParse("24.5", out var decimalBeat, out var decimalCanonical), "24.5 decimal parses");
    Assert(Math.Abs(decimalBeat - 23.5) < 1e-9, $"24.5 = line 24 + 1/2 = stored beat 23.5, got {decimalBeat}");
    AssertEqual(decimalCanonical, "24,1/2", "decimal converts to exact mixed fraction");
    Assert(VividMeasureLine.TryParse("24,1/2", out var mixedBeat, out _), "24,1/2 still parses");
    Assert(Math.Abs(mixedBeat - decimalBeat) < 1e-9, "24.5 equals 24,1/2");
    Assert(VividMeasureLine.TryParse("32", out var lineStart), "bare line number parses");
    Assert(Math.Abs(lineStart - 31.0) < 1e-9, "line 32 = stored beat 31");
    AssertEqual(VividMeasureLine.Format(31.25), "32,1/4", "stored beat 31.25 formats as 32,1/4");
    AssertEqual(VividMeasureLine.Format(31.0), "32", "stored beat 31 formats as 32");
    Assert(VividMeasureLine.TryParse("32，1/4", out var fullWidth, out var fullCanonical), "full-width comma accepted");
    Assert(Math.Abs(fullWidth - 31.25) < 1e-9 && fullCanonical == "32,1/4", "full-width comma normalizes to 32,1/4");
    Assert(VividMeasureLine.TryParse("32,5/4", out var improper, out var improperCanonical), "improper fraction accepted");
    Assert(Math.Abs(improper - 32.25) < 1e-9 && improperCanonical == "33,1/4", $"32,5/4 folds to 33,1/4, got {improperCanonical} @ {improper}");
    Assert(!VividMeasureLine.TryParse("0,1/4", out _), "line numbers are 1-based");
    Assert(!VividMeasureLine.TryParse("32,1/0", out _), "zero denominator rejected");
    Assert(!VividMeasureLine.TryParse("abc", out _), "garbage rejected");
});

Test("OOB track position is a lane position (not count), schema v3 persists exact line points, and v2 5..7 data is repaired", () =>
{
    // Old files without explicit version had 0..32 segments synthesized by the old
    // fallback; those must not reappear as unconfigured ghost tracks.
    var legacy = (JsonObject)JsonNode.Parse("""
    {
      "oobPlacement": true,
      "oobLeft": 1, "oobRight": 2, "oobStart": 34, "oobEnd": 40,
      "oobTracks": [
        { "side": -1, "columns": 1, "start": 0, "end": 32 },
        { "side": 1, "columns": 1, "start": 0, "end": 32 }
      ]
    }
    """)!;
    var migrated = VividChartData.FromJson(legacy);
    AssertEqual(migrated.OutOfBoundsTracks.Count, 0, "legacy 0..32 auto defaults are removed");
    AssertEqual(migrated.EffectiveOobTracks().Count, 0, "enabled OOB with no explicit segments draws nothing");

    // Legacy global fields alone must not synthesize a segment either.
    var legacyFieldsOnly = (JsonObject)JsonNode.Parse("""
    { "oobPlacement": true, "oobLeft": 2, "oobRight": 2, "oobStart": 0, "oobEnd": 32 }
    """)!;
    AssertEqual(VividChartData.FromJson(legacyFieldsOnly).EffectiveOobTracks().Count, 0,
        "legacy oobLeft/oobRight/oobStart/oobEnd no longer create whole-track OOB segments");

    // A v2 file saved by 0.1.19 stored stale beats 16..24 for points "5".."7".
    // v3 must re-read the user-visible line points 5..7 as exact beats 4..6.
    var v2File = (JsonObject)JsonNode.Parse("""
    {
      "oobPlacement": true,
      "oobTracksVersion": 2,
      "oobTracks": [
        { "side": -1, "columns": 1, "start": 16, "end": 24, "startPoint": "5", "endPoint": "7" }
      ]
    }
    """)!;
    var v2Restored = VividChartData.FromJson(v2File);
    AssertEqual(v2Restored.OutOfBoundsTracks.Count, 1, "v2 explicit segment is kept");
    Assert(Math.Abs(v2Restored.OutOfBoundsTracks[0].StartBeat - 4.0) < 1e-9, "v2 5..7 is repaired to beat 4..6");
    Assert(Math.Abs(v2Restored.OutOfBoundsTracks[0].EndBeat - 6.0) < 1e-9, "v2 end point 7 -> beat 6");
    AssertEqual(v2Restored.OutOfBoundsTracks[0].Position, 1, "legacy columns=1 becomes position 1");
    AssertEqual(v2Restored.OutOfBoundsTracks[0].ColumnFor(4), -1, "left position 1 is the lane nearest the regular track");
    AssertEqual(VividMeasureLine.Format(v2Restored.OutOfBoundsTracks[0].StartBeat), "5", "rail line 5 round-trips");
    AssertEqual(VividMeasureLine.Format(v2Restored.OutOfBoundsTracks[0].EndBeat), "7", "rail line 7 round-trips");

    // Position semantics: 1 is nearest the regular track on both sides.
    var left3 = new VividOobTrack { Side = -1, Position = 3, StartBeat = 4, EndBeat = 6, StartPoint = "5", EndPoint = "7" };
    var right3 = new VividOobTrack { Side = 1, Position = 3, StartBeat = 4, EndBeat = 6, StartPoint = "5", EndPoint = "7" };
    AssertEqual(left3.ColumnFor(4), -3, "left position 3 = column -3 (third lane to the left, near->far)");
    AssertEqual(right3.ColumnFor(4), 6, "right position 3 = column keyCount+2 = 6 (third lane to the right)");
    AssertEqual(new VividOobTrack { Side = -1, Position = 1 }.ColumnFor(4), -1, "left position 1 = column -1");
    AssertEqual(new VividOobTrack { Side = 1, Position = 1 }.ColumnFor(4), 4, "right position 1 = column keyCount");

    // Schema v3 data is authoritative and persists position + exact point text.
    var data = new VividChartData { OutOfBoundsPlacementEnabled = true };
    data.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = 1, Position = 2, StartBeat = 4, EndBeat = 6,
        StartPoint = "5", EndPoint = "7"
    });
    data.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = -1, Position = 1, StartBeat = 0, EndBeat = 8,
        StartPoint = "1", EndPoint = "9"
    });
    var saved = data.ToJson();
    AssertEqual(saved["oobTracksVersion"]!.GetValue<int>(), VividChartData.OobTracksCurrentVersion,
        "line schema version is persisted");
    AssertEqual(saved["oobTracks"]![0]!["position"]!.GetValue<int>(), 2, "position (not count) persisted");
    AssertEqual(saved["oobTracks"]![0]!["startPoint"]!.GetValue<string>(), "5", "start display beat text persisted");
    AssertEqual(saved["oobTracks"]![0]!["endPoint"]!.GetValue<string>(), "7", "end display beat text persisted");
    var restored = VividChartData.FromJson(saved);
    AssertEqual(restored.OutOfBoundsTracks.Count, 2, "explicit segments survive JSON round-trip");
    AssertEqual(restored.OutOfBoundsTracks[0].Position, 2, "position survives JSON round-trip");
    AssertEqual(restored.OutOfBoundsTracks[0].StartPoint, "5", "start display beat unchanged after load");
    AssertEqual(restored.OutOfBoundsTracks[0].EndPoint, "7", "end display beat unchanged after load");
    Assert(Math.Abs(restored.OutOfBoundsTracks[0].StartBeat - 4.0) < 1e-9, "stored beat 4 matches beat text 4");
    Assert(Math.Abs(restored.OutOfBoundsTracks[0].EndBeat - 6.0) < 1e-9, "stored beat 6 matches beat text 6");
    AssertEqual(restored.OutOfBoundsTracks[1].Position, 1, "second segment keeps position 1");
    Assert(Math.Abs(restored.OutOfBoundsTracks[1].EndBeat - 8.0) < 1e-9, "explicit line 1..9 stays beat 0..8");

    // Native .mc round-trip is what the editor saves.
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true,
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "OOB Line", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Vivid.OutOfBoundsPlacementEnabled = true;
    chart.Vivid.OutOfBoundsTracks = data.OutOfBoundsTracks.Select(t => t.Clone()).ToList();
    chart.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(4), VividType = 0, OverflowColumn = 5 });
    var json = MalodyMcSerializer.Serialize(chart);
    var parsed = MalodyMcSerializer.Parse(json);
    Assert(parsed.Vivid != null && parsed.Vivid.OutOfBoundsTracks.Count == 2, "MC save keeps both OOB tracks");
    AssertEqual(parsed.Vivid!.OutOfBoundsTracks[0].Position, 2, "MC save keeps position 2");
    AssertEqual(parsed.Vivid.OutOfBoundsTracks[0].EndPoint, "7", "MC save keeps display beat 7 endpoint");
    AssertEqual(parsed.Notes.Single().OverflowColumn, 5, "MC save keeps the note OOB column");
    Assert(Math.Abs(parsed.Vivid.OutOfBoundsTracks[0].StartBeat - 4.0) < 1e-9, "MC save keeps beat 4");
    AssertEqual(parsed.Vivid.OutOfBoundsTracks[1].EndPoint, "9", "MC save keeps display beat 1..9 range");
});

Test("OOB background decoration keeps its custom shape, width and edited center through Normalize", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true,
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "OOB BG", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Vivid.OutOfBoundsPlacementEnabled = true;
    chart.Vivid.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = 1, Position = 4, StartBeat = 31, EndBeat = 36, StartPoint = "32", EndPoint = "37"
    });
    var note = new ChartNote
    {
        Lane = 0, Beat = BeatPosition.FromDouble(124), EndBeat = BeatPosition.FromDouble(132),
        VividType = 10, VividWidth = 1, OverflowColumn = 4,
        BgFreeBounds = true,
        BgStartX = 1.02, BgEndX = 1.10, BgStartWidth = 0.10, BgEndWidth = 0.16,
        BgCurveBefore = 2, BgCurveAfter = 3,
        BgNodes =
        [
            new VividBgNode { Beat = 124, X = 1.02, Width = 0.10, CurveAfter = 2 },
            new VividBgNode { Beat = 132, X = 1.10, Width = 0.16, CurveAfter = 3 }
        ]
    };
    chart.Notes.Add(note);
    chart.Normalize();
    var normalized = chart.Notes.Single();
    Assert(normalized.BgFreeBounds, "OOB background stays free-bound");
    Assert(normalized.BgNodes is { Count: 2 }, "two shape nodes kept");
    Assert(Math.Abs(normalized.BgNodes![0].X - 1.02) < 1e-9 && Math.Abs(normalized.BgNodes[1].X - 1.10) < 1e-9,
        "custom node X centers are not snapped to the column center");
    Assert(Math.Abs(normalized.BgNodes[0].Width - 0.10) < 1e-9 && Math.Abs(normalized.BgNodes[1].Width - 0.16) < 1e-9,
        "narrow/custom widths are preserved (not filled to full track width)");
    Assert(normalized.BgNodes[0].CurveAfter == 2 && normalized.BgNodes[1].CurveAfter == 3,
        "shape curves are preserved");
    // Simulate the panel's center-slider edit: large OOB center and narrow width.
    normalized.BgNodes[0].X = 2.0; normalized.BgNodes[0].Width = 0.08;
    normalized.BgNodes[1].X = 2.25; normalized.BgNodes[1].Width = 0.12;
    normalized.BgStartX = 2.0; normalized.BgEndX = 2.25;
    normalized.BgStartWidth = 0.08; normalized.BgEndWidth = 0.12;
    chart.Normalize();
    var edited = chart.Notes.Single();
    Assert(Math.Abs(edited.BgNodes![0].X - 2.0) < 1e-9 && Math.Abs(edited.BgNodes[1].X - 2.25) < 1e-9,
        "center edit in a far OOB column (normalized 2.0..2.25 = 200%..225%) survives Normalize");
    Assert(Math.Abs(edited.BgStartX - 2.0) < 1e-9 && Math.Abs(edited.BgEndX - 2.25) < 1e-9,
        "start/end center mirrors updated nodes");
    Assert(Math.Abs(edited.BgNodes![0].Width - 0.08) < 1e-9 && Math.Abs(edited.BgNodes[1].Width - 0.12) < 1e-9,
        "edited narrow widths remain exact");
});

Test("View distance mode defaults to perspective and persists legacy scale as an option", () =>
{
    var data = new VividChartData { ViewDistancePercent = 80 };
    var json = data.ToJson();
    AssertEqual(json["viewDistanceMode"]!.GetValue<string>(), "perspective", "perspective is the default mode");
    var restored = VividChartData.FromJson(json);
    Assert(restored.ViewDistanceMode == VividViewDistanceMode.Perspective, "perspective survives round-trip");
    AssertEqual(restored.ViewDistancePercent, 80, "view distance percent survives round-trip");
    var legacy = (JsonObject)JsonNode.Parse("""{"viewDistancePercent": -50, "viewDistanceMode": "scale"}""")!;
    var legacyRestored = VividChartData.FromJson(legacy);
    Assert(legacyRestored.ViewDistanceMode == VividViewDistanceMode.Scale, "legacy scale mode can be selected/persisted");
    var oldFile = (JsonObject)JsonNode.Parse("""{"viewDistancePercent": 40}""")!;
    Assert(VividChartData.FromJson(oldFile).ViewDistanceMode == VividViewDistanceMode.Perspective,
        "old files without a mode default to perspective");
    // Far/near perspective: positive = farther (smaller beat spacing + smaller notes), horizontal track unchanged.
    Assert(Math.Abs(VividChartData.ViewDistancePerspectiveScale(0) - 1.0) < 1e-9, "0% perspective is neutral");
    Assert(Math.Abs(VividChartData.ViewDistancePerspectiveScale(100) - 0.5) < 1e-9, "+100% halves vertical beat spacing");
    Assert(Math.Abs(VividChartData.ViewDistancePerspectiveScale(200) - 0.25) < 1e-9, "+200% quarters vertical beat spacing");
    Assert(Math.Abs(VividChartData.ViewDistancePerspectiveScale(-100) - 2.0) < 1e-9, "-100% doubles vertical beat spacing");
    Assert(VividChartData.ViewDistanceNoteHeightScale(100) < 1.0, "far view makes note height smaller");
    Assert(VividChartData.ViewDistanceNoteHeightScale(-100) > 1.0, "near view makes note height larger");
    Assert(VividChartData.ViewDistanceNoteHeightScale(0) == 1.0, "0% keeps note height");
    Assert(Math.Abs(VividChartData.ViewDistanceLegacyTrackScale(50) - 1.5) < 1e-9, "legacy scale mode still grows track width");
    // Raised-camera perspective: far beats compress non-linearly, top objects converge/shrink.
    const double span = 1000;
    Assert(Math.Abs(VividChartData.ViewDistanceProjectVertical(400, span, 0) - 400) < 1e-9, "0% perspective is linear");
    var far = VividChartData.ViewDistanceProjectVertical(1000, span, 100);
    Assert(far < 1000 && far > 0, "+100% perspective compresses far distance toward horizon");
    Assert(Math.Abs(VividChartData.ViewDistanceUnprojectVertical(far, span, 100) - 1000) < 1e-6, "perspective inverse restores linear distance");
    var near = VividChartData.ViewDistanceProjectVertical(400, span, -100);
    Assert(Math.Abs(near - 800) < 1e-9, "-100% moves camera closer (distance expands)");
    var topScale = VividChartData.ViewDistancePerspectiveScale(100, 1.0);
    Assert(topScale < 1.0 && VividChartData.ViewDistancePerspectiveScale(100, 0.0) == 1.0,
        "raised camera shrinks objects toward the horizon, not the judgement line");
});

Test("Editor scroll preview applies native timing Scroll+Jump and 4KSP VSM velocity, with off = identity", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4,
        IsVivid4Ksp = true,
        Metadata = new ChartMetadata { Title = "SV Preview", Artist = "T", Creator = "C", Bpm = 120 },
        Timing =
        [
            new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 },
            new TimingEvent { Beat = BeatPosition.FromDouble(2), Effect = TimingEffectKind.Scroll, EffectValue = 0.5 },
            new TimingEvent { Beat = BeatPosition.FromDouble(2), Effect = TimingEffectKind.Jump, EffectValue = 500 }
        ]
    };
    doc.Vivid = VividChartData.CreateDefault(doc);
    doc.Notes.Add(new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(4), VividType = 0 });
    var off = EditorScrollPreviewMap.Create(doc, enabled: false);
    Assert(!off.HasEffects, "preview disabled has no effects");
    Assert(Math.Abs(off.PositionAtBeat(4) - 4.0) < 1e-9, "disabled preview stays linear");
    var nativeOn = EditorScrollPreviewMap.Create(doc, enabled: true);
    Assert(nativeOn.HasEffects, "native Scroll/Jump detected");
    // beats 0..2 at speed 1 = 2; beats 2..4 at speed 0.5 = 1; jump at beat 2 = 0.5*500*120/60000 = 0.5
    var nativePos = nativeOn.PositionAtBeat(4);
    Assert(Math.Abs(nativePos - 3.5) < 1e-6, $"native scroll+jump position at beat 4 should be 3.5, got {nativePos}");
    var inverse = nativeOn.Invert(nativePos, 4.0);
    Assert(Math.Abs(inverse - 4.0) < 1e-3, $"inverse mapping returns beat 4, got {inverse}");

    // 4KSP VSM scrollspeed/velocity is layered on top of the native coordinate.
    doc.Vivid.VsmRaw = "!proxies: 0\n!obj: obj_base_gimmick\n0,0,linear,0.5,0.5,velocity,-1\n";
    var vsmOn = EditorScrollPreviewMap.Create(doc, enabled: true);
    Assert(vsmOn.HasEffects, "VSM scroll effects detected for 4KSP");
    var vsmPos = vsmOn.PositionAtBeat(4);
    Assert(Math.Abs(vsmPos - (nativePos * 0.5)) < 1e-3, $"VSM velocity 0.5 halves the scroll coordinate, got {vsmPos}");
    var vsmInverse = vsmOn.Invert(vsmPos, 4.0);
    Assert(Math.Abs(vsmInverse - 4.0) < 1e-2, $"VSM inverse mapping returns beat 4, got {vsmInverse}");

    // Non-scroll VSM mods do not create fake scroll effects.
    doc.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    doc.Vivid.VsmRaw = "!proxies: 0\n!obj: obj_base_gimmick\n0,0,linear,0.5,0.5,notealp,-1\n";
    var noScrollVsm = EditorScrollPreviewMap.Create(doc, enabled: true);
    Assert(!noScrollVsm.HasEffects, "VSM notealp alone does not change scroll coordinates");

    // HS changes the note's own flow (track flow * noteHS); it does not change track/grid scroll.
    doc.Timing =
    [
        new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 },
        new TimingEvent { Beat = BeatPosition.FromDouble(2), Effect = TimingEffectKind.HS, EffectValue = 0.5 }
    ];
    doc.Vivid.VsmRaw = "";
    var hsMap = EditorScrollPreviewMap.Create(doc, enabled: true);
    Assert(hsMap.HasNoteSpeedEffects, "HS timeline is detected");
    Assert(Math.Abs(hsMap.HsAtBeat(1.5) - 1.0) < 1e-9, "before HS event note speed is 1x");
    Assert(Math.Abs(hsMap.HsAtBeat(2.5) - 0.5) < 1e-9, "after HS event note speed is 0.5x");
    Assert(Math.Abs(hsMap.PositionAtBeat(4) - 4.0) < 1e-9, "track flow stays unchanged by HS");
    Assert(Math.Abs(hsMap.NotePositionAtBeat(4) - 2.0) < 1e-9, "note scroll coordinate = track flow * note HS");
    Assert(Math.Abs(hsMap.NoteSearchWindowScale - 2.0) < 1e-9, "hit-test window widens for HS=0.5");

    // sign controls bar-line density (beats per bar); showbar=0 hides bar lines.
    doc.Timing =
    [
        new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 },
        new TimingEvent { Beat = BeatPosition.Zero, Effect = TimingEffectKind.Sign, EffectValue = 8 },
        new TimingEvent { Beat = BeatPosition.Zero, Effect = TimingEffectKind.Custom, EffectFieldName = "showbar", EffectValue = 0 },
        new TimingEvent { Beat = BeatPosition.FromDouble(4), Effect = TimingEffectKind.Custom, EffectFieldName = "showbar", EffectValue = 1 }
    ];
    var barMap = EditorScrollPreviewMap.Create(doc, enabled: true);
    Assert(barMap.HasBarEffects, "sign/showbar effects detected");
    var barBefore = barMap.BarStateAtBeat(1);
    Assert(Math.Abs(barBefore.Sign - 8) < 1e-9 && !barBefore.ShowBar, "sign=8 with showbar=0 at start");
    var barAfter = barMap.BarStateAtBeat(5);
    Assert(Math.Abs(barAfter.Sign - 8) < 1e-9 && barAfter.ShowBar, "showbar=1 restores bar lines after beat 4");

    // VSM 'beat' (and shader mods) evaluate for the editor even without scroll mods.
    doc.Vivid.VsmRaw = "!proxies: 0\n!obj: obj_base_gimmick\n0,0,linear,0.5,0.5,beat,-1\n0,0,linear,0,1,gray,-1\n0,0,linear,0,1,wflash,-1\n";
    var beatMap = EditorScrollPreviewMap.Create(doc, enabled: true);
    var beatState = beatMap.EvaluateVsmAtBeat(0);
    Assert(beatState != null, "VSM state evaluated for beat/shader preview");
    Assert(Math.Abs(beatState!.BeatJitter - 0.5) < 1e-6, $"VSM beat value evaluated, got {beatState.BeatJitter}");
    Assert(beatState.Gray > 0.5 && beatState.WhiteFlash > 0.5, "VSM shader values (gray/wflash) evaluated");
});

Test("0.1.29 track masks/tints keep shape, strip range and OOB column through clone/save", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true,
        KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Decal History", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Vivid.OutOfBoundsPlacementEnabled = true;
    chart.Vivid.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = 1, Position = 2, StartBeat = 0, EndBeat = 16, StartPoint = "1", EndPoint = "17"
    });
    var oobColumn = chart.Vivid.OutOfBoundsTracks[0].ColumnFor(chart.KeyCount);
    chart.Notes.Add(new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(2), OverflowColumn = oobColumn, VividType = 0 });
    chart.Notes.Add(new ChartNote
    {
        Lane = 2, Beat = BeatPosition.FromDouble(3), EndBeat = BeatPosition.FromDouble(5.5),
        VividType = 30, VividDirection = 2, VividWidth = 1
    });
    chart.Notes.Add(new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(4), EndBeat = BeatPosition.FromDouble(6),
        VividType = 31, VividColor = "#33AAFF", OverflowColumn = oobColumn, VividWidth = 1
    });
    chart.Normalize();
    var cloned = chart.Clone();
    AssertEqual(cloned.Notes.First(n => n.VividType == 0).OverflowColumn, oobColumn, "Clone keeps OOB column");
    Assert(cloned.Notes.First(n => n.VividType == 30).EndBeat?.Value == 5.5, "Clone keeps mask strip EndBeat");
    AssertEqual(cloned.Notes.First(n => n.VividType == 30).VividDirection, 2, "Clone keeps mask chamfer shape");
    AssertEqual(cloned.Notes.First(n => n.VividType == 31).OverflowColumn, oobColumn, "Clone keeps OOB tint column");
    var parsed = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart));
    AssertEqual(parsed.Notes.First(n => n.VividType == 0).OverflowColumn, oobColumn, "MC round-trip keeps OOB column");
    var mask = parsed.Notes.First(n => n.VividType == 30);
    Assert(mask.VividDirection == 2 && mask.EndBeat?.Value == 5.5, "MC round-trip keeps dragged mask strip and shape");
    Assert(parsed.Notes.First(n => n.VividType == 31).VividColor == "#33AAFF", "MC round-trip keeps tint color");
    // Every shape selector must survive Normalize, not just the square default.
    for (var shape = 0; shape < 3; shape++)
        AssertEqual(new VividNoteStyle(1, false, false, false) { Kind = 30, Direction = shape }.Normalized().Direction,
            shape, $"mask shape {shape} survives VividNoteStyle.Normalize");
});

Test("0.1.29 favorites keep project-level folder cards instead of flattening collections", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "luma-fav-spec-" + Guid.NewGuid().ToString("N"));
    try
    {
        var project = Path.Combine(root, "收藏夹", "4KSP", "Project B");
        var nested = Path.Combine(project, "_song_x", "0");
        Directory.CreateDirectory(nested);
        var entry = new DesktopLibraryChartEntry
        {
            ChartPath = Path.Combine(nested, "x.mc"), FolderPath = nested,
            RelativePath = "收藏夹/4KSP/Project B/_song_x/0/x.mc",
            Title = "Song B", Format = "Malody"
        };
        var folders = DesktopChartLibraryService.GroupByFolder([entry], root);
        Assert(folders.Any(folder => folder.FolderPath == project), "favorite project stays its own folder card");
        Assert(folders.All(folder => !folder.FolderPath.Equals(Path.Combine(root, "收藏夹", "4KSP"), StringComparison.OrdinalIgnoreCase)),
            "favorite collection is not flattened into one aggregate card");
        var card = folders.Single(folder => folder.FolderPath == project);
        AssertEqual(card.DisplayTitle, "Song B", "favorite project uses the normal project cover/title view");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
});

Test("0.1.31 decal shapes, quarter width and background-style Key-sound switch", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Decal Mute", Artist = "T", Creator = "C", Bpm = 120 },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Vivid.OutOfBoundsPlacementEnabled = true;
    chart.Vivid.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = 1, Position = 1, StartBeat = 0, EndBeat = 4, StartPoint = "1", EndPoint = "5"
    });
    var oobColumn = chart.Vivid.OutOfBoundsTracks[0].ColumnFor(chart.KeyCount);
    var decal = new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(2),
        VividType = 30, VividDirection = 2, VividWidth = 1,
        VividSubColumn = 1, VividSubWidth = 2, VividPlaySound = false
    };
    var covered = new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1.125), VividType = 0, VividWidth = 1 };
    var outsideLane = new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(1.125), VividType = 0, VividWidth = 1 };
    var outsideBeat = new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(2.5), VividType = 0, VividWidth = 1 };
    var oobDecal = new ChartNote
    {
        Lane = 1, OverflowColumn = oobColumn, Beat = BeatPosition.FromDouble(0), EndBeat = BeatPosition.FromDouble(3),
        VividType = 31, VividColor = "#33AAFF", VividWidth = 1, VividPlaySound = false
    };
    var oobCovered = new ChartNote { Lane = 1, OverflowColumn = oobColumn, Beat = BeatPosition.FromDouble(0.5), VividType = 0, VividWidth = 1 };
    chart.Notes.AddRange([decal, covered, outsideLane, outsideBeat, oobDecal, oobCovered]);
    chart.Normalize();
    var normalizedDecal = chart.Notes.First(n => n.VividType == 30);
    Assert(normalizedDecal.VividDirection == 2, "bottom-left triangle direction survives Normalize");
    Assert(normalizedDecal.VividSubColumn == 1 && normalizedDecal.VividSubWidth == 2,
        "custom quarter-lane start/width survives Normalize");
    Assert(!normalizedDecal.VividPlaySound,
        "decal Key-sound off switch survives Normalize (same flag as background decoration)");
    Assert(new ChartNote { VividType = 30 }.VividPlaySound,
        "new mask decoration defaults to Key-sound on like a background decoration");
    // Note: mask/tint Key sound is the decoration's own sound switch. Covering a
    // playable note does not silently mute that note.
    var roundTrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart));
    var roundDecal = roundTrip.Notes.First(n => n.VividType == 30);
    Assert(!roundDecal.VividPlaySound && roundDecal.VividSubWidth == 2 && roundDecal.VividSubColumn == 1,
        "mute switch and custom partial width round-trip through MC");
    for (var shape = 0; shape <= 4; shape++)
    {
        foreach (var kind in new[] { 30, 31 })
        {
            var normalized = new VividNoteStyle(1, false, false, false)
            {
                Kind = kind, Direction = shape, PlaySound = false
            }.Normalized();
            AssertEqual(normalized.Direction, shape, $"shape {shape} survives Normalize for kind {kind}");
            Assert(!normalized.PlaySound, "normalizing a mask/tint keeps its mute switch");
        }
    }
    AssertEqual(new VividNoteStyle(1, false, false, false) { Kind = 30, Direction = 5 }.Normalized().Direction,
        0, "unsupported shape number falls back to square");
    // Persisted 16-track note fields survive Normalize even when the global
    // placement/stretch experiment switches are off (render must stay active).
    var subChart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "SubCol Off", Artist = "T", Creator = "C", Bpm = 120 }
    };
    subChart.Vivid = VividChartData.CreateDefault(subChart);
    subChart.Vivid.SubColumnPlacementEnabled = false;
    subChart.Vivid.SubColumnStretchEnabled = false;
    subChart.Notes.Add(new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(1), VividType = 0, VividWidth = 1,
        VividSubColumn = 2, VividSubWidth = 3
    });
    subChart.Normalize();
    var keptSubColumnNote = subChart.Notes.Single();
    Assert(keptSubColumnNote.VividSubColumn == 2 && keptSubColumnNote.VividSubWidth == 3,
        "16-track note keeps its sub-column/width when 16-track placement is switched off");
    // Playtest judgement list must not treat decorations as invisible playable taps.
    var playtest = new PlaytestSession(chart, 0, autoPlay: true);
    Assert(playtest.Notes.All(note => note.Note.VividType is not (30 or 31)),
        "PlaytestSession excludes mask/tint decorations from playable notes");
});

Test("0.1.34 mirror flips triangles, tint shape, quarter geometry and flick; glyph round-trips", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Mirror Test", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    var mask = new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(1), VividType = 30, VividWidth = 1, VividDirection = 1, VividSubColumn = 1, VividSubWidth = 2 };
    var tint = new ChartNote { Lane = 2, Beat = BeatPosition.FromDouble(1), VividType = 31, VividWidth = 1, VividDirection = 4, VividColor = "#33AAFF" };
    var quarter = new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1), VividType = 0, VividWidth = 1, VividSubColumn = 2, VividSubWidth = 3 };
    var flick = new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1), VividType = 13, VividWidth = 1, VividDirection = 0 };
    var glyph = new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(2), VividType = 10, VividWidth = 1, VividGlyph = "A", VividGlyphScale = 1.5, VividGlyphStraight = true, BgStartX = 0.25, BgStartWidth = 0.2 };
    chart.Notes.AddRange([mask, tint, quarter, flick, glyph]);
    chart.Normalize();
    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    AssertEqual(NoteMirrorEditingService.MirrorSelection(session, session.Document.Notes.Select(note => note.Id)), 5,
        "all mirrorable notes changed");
    var mirroredMask = session.Document.Notes.Single(n => n.Id == mask.Id);
    var mirroredTint = session.Document.Notes.Single(n => n.Id == tint.Id);
    var mirroredQuarter = session.Document.Notes.Single(n => n.Id == quarter.Id);
    var mirroredFlick = session.Document.Notes.Single(n => n.Id == flick.Id);
    var mirroredGlyph = session.Document.Notes.Single(n => n.Id == glyph.Id);
    AssertEqual(mirroredMask.VividDirection, 3, "top-left triangle mirrors to top-right");
    Assert(mirroredMask.Lane == 3 && mirroredMask.VividSubColumn == 1 && mirroredMask.VividSubWidth == 2,
        "mask mirrored in quarter-slot grid (start 1 + width 2 -> 13 = lane 3 sub 1)");
    AssertEqual(mirroredTint.VividDirection, 2, "bottom-right tint triangle mirrors to bottom-left");
    AssertEqual(mirroredTint.Lane, 1, "tint whole-lane mirrored");
    Assert(mirroredQuarter.Lane == 1 && mirroredQuarter.VividSubColumn == 3 && mirroredQuarter.VividSubWidth == 3,
        "quarter note start 2 + width 3 mirrors to sub 3 with same width");
    AssertEqual(mirroredFlick.VividDirection, 1, "left flick mirrors to right");
    Assert(mirroredGlyph.VividGlyph == "A" && Math.Abs(mirroredGlyph.VividGlyphScale - 1.5) < 1e-9 && Math.Abs(mirroredGlyph.BgStartX - 0.75) < 1e-9,
        "glyph decoration keeps glyph/scale and mirrors its center");
    var roundTrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart));
    var parsedGlyph = roundTrip.Notes.First(n => n.VividType == 10);
    Assert(parsedGlyph.VividGlyph == "A" && Math.Abs(parsedGlyph.VividGlyphScale - 1.5) < 1e-9 && parsedGlyph.VividGlyphStraight,
        "glyph text, scale and straight style round-trip through MC");
});

Test("0.1.35 arbitrary-placement decals keep free center/width through Normalize, mirror and MC", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Free Deco", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    var freeMask = new ChartNote
    {
        Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(0.25),
        VividType = 30, VividWidth = 1, VividDirection = 1,
        BgFreeBounds = true, BgStartX = -0.2, BgEndX = -0.2,
        BgStartWidth = 0.125, BgEndWidth = 0.125
    };
    chart.Notes.Add(freeMask);
    chart.Normalize();
    var normalized = chart.Notes.Single();
    Assert(normalized.BgFreeBounds && Math.Abs(normalized.BgStartX + 0.2) < 1e-9 &&
           Math.Abs(normalized.BgStartWidth - 0.125) < 1e-9,
        "free mask keeps center/width outside the official track");
    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    AssertEqual(NoteMirrorEditingService.MirrorSelection(session, [normalized.Id]), 1, "free mask mirrors");
    var mirrored = session.Document.Notes.Single();
    Assert(mirrored.BgFreeBounds && Math.Abs(mirrored.BgStartX - 1.2) < 1e-9 && mirrored.VividDirection == 3,
        "free mask center mirrors to 1.2 and its triangle direction flips");
    var roundTrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(session.Document));
    var parsed = roundTrip.Notes.Single();
    Assert(parsed.BgFreeBounds && Math.Abs(parsed.BgStartX - 1.2) < 1e-9 &&
           Math.Abs(parsed.BgStartWidth - 0.125) < 1e-9,
        "free mask center/width round-trips through MC");
});

Test("0.1.37 quick decoration opacity/glyph stretch/Chinese glyph/free geometry persist", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Quick Metrics", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    var tint = new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(0.5), EndBeat = BeatPosition.FromDouble(1.25),
        VividType = 31, VividWidth = 1, VividDirection = 2, VividColor = "#FF5C68", VividOpacity = 30,
        BgFreeBounds = true, BgStartX = 0.25, BgStartWidth = 0.5, BgEndWidth = 0.5
    };
    var glyph = new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(1), VividType = 10, VividWidth = 1,
        VividGlyph = "汉", VividGlyphScale = 2.0, VividGlyphScaleX = 1.5, VividGlyphStraight = true,
        VividGlyphFontFamily = "Microsoft YaHei UI", VividGlyphRenderMode = 2, VividAngle = 30,
        VividColor = "#67E08A", VividOpacity = 30, BgFreeBounds = true,
        BgStartX = 0.25, BgStartWidth = 0.5, BgEndX = 0.25, BgEndWidth = 0.5
    };
    chart.Notes.AddRange([tint, glyph]);
    chart.Normalize();
    var styleTint = VividNoteStyle.FromNote(chart.Notes.Single(n => n.VividType == 31));
    AssertEqual(styleTint.Opacity, 30, "tint opacity is not reset to 50");
    AssertEqual(styleTint.Color, "#FF5C68", "tint quick color survives");
    var backgroundStyle = new VividNoteStyle(1, false, false, false)
    { Kind = 10, Opacity = 37 }.Normalized();
    AssertEqual(backgroundStyle.Opacity, 37, "background arbitrary opacity is kept (not snapped to presets)");
    var roundTrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart));
    var parsedTint = roundTrip.Notes.Single(n => n.VividType == 31);
    Assert(parsedTint.VividOpacity == 30 && Math.Abs(parsedTint.BgStartWidth - 0.5) < 1e-9 &&
           Math.Abs(parsedTint.BgStartX - 0.25) < 1e-9, "tint opacity/free geometry round-trip");
    var parsedGlyph = roundTrip.Notes.Single(n => n.VividType == 10);
    Assert(parsedGlyph.VividGlyph == "汉" && Math.Abs(parsedGlyph.VividGlyphScale - 2.0) < 1e-9 &&
           Math.Abs(parsedGlyph.VividGlyphScaleX - 1.5) < 1e-9 && parsedGlyph.VividGlyphStraight &&
           parsedGlyph.VividOpacity == 30 && parsedGlyph.VividGlyphFontFamily == "Microsoft YaHei UI" &&
           parsedGlyph.VividGlyphRenderMode == 2 && Math.Abs(parsedGlyph.VividAngle - 30) < 1e-9,
        "Chinese glyph, height/width scale, font family, color mode, rotation and straight flag round-trip");
    var clone = parsedGlyph.Clone();
    Assert(clone.VividGlyph == "汉" && Math.Abs(clone.VividGlyphScaleX - 1.5) < 1e-9 && clone.VividGlyphStraight &&
           clone.VividGlyphFontFamily == "Microsoft YaHei UI", "glyph metrics and font family clone");
    var glyphMask = new ChartNote
    {
        Lane = 0, Beat = BeatPosition.FromDouble(2), EndBeat = BeatPosition.FromDouble(2.5),
        VividType = 30, VividWidth = 1, VividGlyph = "A", VividGlyphFontFamily = "Segoe UI",
        BgFreeBounds = true, BgStartX = 0.25, BgStartWidth = 0.5, BgEndWidth = 0.5
    };
    var maskChart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Mask Glyph", Artist = "T", Creator = "C", Bpm = 120 }
    };
    maskChart.Vivid = VividChartData.CreateDefault(maskChart);
    maskChart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    maskChart.Notes.Add(glyphMask);
    maskChart.Normalize();
    var parsedMask = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(maskChart)).Notes.Single();
    Assert(parsedMask.VividGlyph == "A" && parsedMask.VividGlyphFontFamily == "Segoe UI" &&
           parsedMask.BgFreeBounds && Math.Abs(parsedMask.BgStartWidth - 0.5) < 1e-9,
        "glyph-shaped mask keeps glyph/font/free bounds through Normalize and MC");
    foreach (var sample in new[] { "한", "Я", "ཀ", "ㄅ", "★", "😀" })
    {
        var multilingual = new ChartDocument
        {
            IsVivid4Ksp = true, KeyCount = 4,
            Metadata = new ChartMetadata { Title = "Script Glyph", Artist = "T", Creator = "C", Bpm = 120 }
        };
        multilingual.Vivid = VividChartData.CreateDefault(multilingual);
        multilingual.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
        multilingual.Notes.Add(new ChartNote
        {
            Beat = BeatPosition.Zero, VividType = 10, VividWidth = 1, VividGlyph = sample,
            VividGlyphFontFamily = "fonts:ImportedTEST#Fallback", BgFreeBounds = true,
            BgStartX = 0.25, BgStartWidth = 0.25, BgEndX = 0.25, BgEndWidth = 0.25
        });
        multilingual.Normalize();
        var saved = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(multilingual)).Notes.Single();
        Assert(saved.VividGlyph == sample && saved.VividGlyphFontFamily == "fonts:ImportedTEST#Fallback",
            $"multilingual glyph and custom-font URI round-trip: {sample}");
    }
});

Test("0.1.41 multimedia decorations keep embedded image, duration, opacity, tint and free bounds", () =>
{
    var chart = new ChartDocument
    {
        IsVivid4Ksp = true, KeyCount = 4,
        Metadata = new ChartMetadata { Title = "Media Decoration", Artist = "T", Creator = "C", Bpm = 120 }
    };
    chart.Vivid = VividChartData.CreateDefault(chart);
    chart.Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }];
    chart.Notes.Add(new ChartNote
    {
        Lane = 1, Beat = BeatPosition.FromDouble(0.5), EndBeat = BeatPosition.FromDouble(1.25),
        VividType = 40, VividWidth = 1, VividMediaData = "QUJDREVGRw==", VividMediaName = "pic.png",
        VividMediaTint = true, VividMediaTintStrength = 50, VividOpacity = 70, VividColor = "#4C8DFF",
        BgFreeBounds = true, BgStartX = 0.6875, BgStartWidth = 0.125, BgEndX = 0.6875, BgEndWidth = 0.125
    });
    chart.Normalize();
    var normalized = chart.Notes.Single();
    Assert(normalized.EndBeat.HasValue && Math.Abs(normalized.EndBeat.Value.Value - 1.25) < 1e-9,
        "media decoration keeps its duration/EndBeat");
    Assert(!normalized.VividBackground, "media decoration uses the tint-note layer rather than background decoration type");
    var roundTrip = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(chart)).Notes.Single();
    Assert(roundTrip.VividType == 40 && roundTrip.VividMediaData == "QUJDREVGRw==" &&
           roundTrip.VividMediaName == "pic.png" && roundTrip.VividMediaTint &&
           roundTrip.VividMediaTintStrength == 50 && roundTrip.VividOpacity == 70 &&
           roundTrip.BgFreeBounds && Math.Abs(roundTrip.BgStartWidth - 0.125) < 1e-9,
        "media data/name/tint/opacity/free bounds round-trip");
    var clone = roundTrip.Clone();
    Assert(clone.VividMediaData == "QUJDREVGRw==" && clone.VividMediaName == "pic.png" &&
           clone.VividMediaTint && clone.VividMediaTintStrength == 50,
        "media decoration fields clone");
});

Test("0.1.42 OOB tracks keep 10 standard positions, quarter slot and width through JSON", () =>
{
    var data = new VividChartData { OutOfBoundsPlacementEnabled = true };
    data.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = -1, Position = 10, SubColumn = 3, WidthQuarters = 1,
        StartBeat = 0, EndBeat = 4, StartPoint = "1", EndPoint = "5"
    });
    data.OutOfBoundsTracks.Add(new VividOobTrack
    {
        Side = 1, Position = 10, SubColumn = 0, WidthQuarters = 4,
        StartBeat = 2, EndBeat = 6, StartPoint = "3", EndPoint = "7"
    });
    var parsed = VividChartData.FromJson(data.ToJson());
    Assert(parsed.OutOfBoundsTracks.Count == 2, "OOB track count round-trip");
    var left = parsed.OutOfBoundsTracks.Single(track => track.Side < 0);
    Assert(left.Position == 10 && left.SubColumn == 3 && left.WidthQuarters == 1 &&
           left.ColumnFor(4) == -10, "left OOB position 10 quarter slot/width round-trip");
    var right = parsed.OutOfBoundsTracks.Single(track => track.Side > 0);
    Assert(right.Position == 10 && right.SubColumn == 0 && right.WidthQuarters == 4 &&
           right.ColumnFor(4) == 13, "right OOB position 10 quarter slot/width round-trip");
    Assert(VividChartData.MaxOverflowColumnsPerSide == 10 &&
           VividChartData.MaxOobQuarterTracksPerSide == 40 &&
           4 * 4 + 40 + 40 == 96, "OOB capacity limits expose 40 quarter tracks per side (96 total with 16 official)");
});

Test("0.1.44 4KSP time units parse direct beats (234,1/2 == 234.5)", () =>
{
    Assert(VividBeatPoint.TryParse("234,1/2", out var mixed, out var mixedCanonical), "234,1/2 parses");
    Assert(VividBeatPoint.TryParse("234.5", out var decimalBeat, out var decimalCanonical), "234.5 parses");
    Assert(Math.Abs(mixed - 234.5) < 1e-9 && Math.Abs(decimalBeat - 234.5) < 1e-9,
        "mixed and decimal forms mean the same direct beat (no +1 line shift)");
    Assert(VividBeatPoint.TryParse("0", out var zero, out _) && Math.Abs(zero) < 1e-9, "beat 0 parses");
    Assert(VividBeatPoint.TryParse("235，1/4", out var fullWidth, out _) &&
           Math.Abs(fullWidth - 235.25) < 1e-9, "full-width comma fraction parses");
    AssertEqual(VividBeatPoint.Format(234.5), "234.5", "beat formatting uses direct decimal beats");
    var track = new VividOobTrack { StartBeat = 234.5, EndBeat = 235.25 };
    track.EnsureMeasurePoints();
    AssertEqual(track.StartPoint, "235.5", "OOB start display beat text");
    AssertEqual(track.EndPoint, "236.25", "OOB end display beat text");
});

Test("0.2.3 4KSP MAV / 风味4K legacy migration and persistent mode marker", () =>
{
    var mav = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Mav, ModeExplicit = false },
        Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero, VividType = 0, VividWidth = 1 }]
    };
    mav.Normalize();
    Assert(mav.IsVividMav && !mav.IsVividFlavor4K, "pure official chart stays 4KSP(MAV)");

    var legacy = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Mav, ModeExplicit = false },
        Notes =
        [
            new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(2),
                VividType = 10, VividWidth = 1, VividCurve = 7, BgStartX = 0.5, BgStartWidth = 0.25 }
        ]
    };
    legacy.Normalize();
    Assert(legacy.IsVividFlavor4K, "old chart using background/decoration is promoted to 风味4K");
    var json = legacy.Vivid!.ToJson();
    AssertEqual(json["mode"]?.GetValue<string>(), "flavor4k", "mode marker persisted");
    var roundTrip = VividChartData.FromJson(json);
    Assert(roundTrip.IsFlavor4K && roundTrip.ModeExplicit, "mode marker round-trips");
});

Test("0.2.3 风味4K + RM keeps vivid payload and supports conversion round-trip", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
        Notes =
        [
            new ChartNote { Lane = 0, Beat = BeatPosition.Zero, VividType = 0, VividWidth = 1, VividColor = "#FF5C68" },
            new ChartNote { Lane = 1, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(3),
                VividType = 2, VividWidth = 1 }
        ]
    };
    doc.Normalize();
    Assert(RmFreeEditingService.ConvertToRmFree(doc), "flavor4K converts to RM");
    Assert(doc.IsRmFree && doc.IsVividFlavor4K, "RM layer coexists with 风味4K");
    var serialized = MalodyMcSerializer.Serialize(doc);
    var parsed = MalodyMcSerializer.Parse(serialized);
    Assert(parsed.IsVividFlavor4K && parsed.IsRmFree && parsed.Vivid != null,
        "flavor4K + RM save/load keeps vivid payload and mode");
    Assert(parsed.Notes.Any(n => !n.IsDraft && n.VividType == 0 && n.VividColor == "#FF5C68"),
        "RM save/load keeps vivid type/color on converted notes");
    Assert(RmFreeEditingService.ConvertToKeyMode(parsed), "RM converts back to Key within flavor4K");
    Assert(parsed.IsVividFlavor4K && !parsed.IsRmFree, "flavor4K survives RM → Key");
    Assert(parsed.Notes.Any(n => !n.IsDraft && n.VividType == 0 && n.VividColor == "#FF5C68"),
        "vivid type/color survive RM → Key");
});

Test("0.2.3 colour tool opacity segments and gradient stop opacities persist", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote
            {
                Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2),
                VividType = 2, VividWidth = 1, VividColor = "#FF5C68",
                VividGradient = "#FF0000@0,#00FF00@0.5,#0000FF@1",
                VividGradientOpacities = "100,60,25",
                VividOpacity = 80, VividOpacityHead = 100, VividOpacityTail = 30
            }
        ]
    };
    doc.Normalize();
    var note = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.Single();
    AssertEqual(note.VividOpacityHead, 100, "head opacity");
    AssertEqual(note.VividOpacityTail, 30, "tail opacity");
    AssertEqual(note.VividGradientOpacities, "100,60,25", "gradient stop opacities");
});

Test("0.2.3 editor background media settings persist through MC", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4,
        Metadata = new ChartMetadata
        {
            Title = "BG", Artist = "A", Creator = "C",
            EditorBackgroundMediaFile = "bgloop.gif", EditorBackgroundOpacity = 65,
            EditorBackgroundBrightness = 130, EditorBackgroundTint = "#FF9A2E",
            EditorBackgroundTintPercent = 40, EditorBackgroundLoop = true,
            EditorBackgroundPlaying = true, VideoOffsetMs = 125
        },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
        Notes = []
    };
    var parsed = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc));
    var m = parsed.Metadata;
    Assert(m.EditorBackgroundMediaFile == "bgloop.gif" && m.EditorBackgroundOpacity == 65 &&
           m.EditorBackgroundBrightness == 130 && m.EditorBackgroundTint == "#FF9A2E" &&
           m.EditorBackgroundTintPercent == 40 && m.EditorBackgroundLoop && m.EditorBackgroundPlaying &&
           Math.Abs(m.VideoOffsetMs - 125) < 1e-9,
        "editor background media/appearance/offset round-trip");
});

Test("0.2.3 音乐波形 and 锯齿 curves persist on mask/tint decals", () =>
{
    foreach (var kind in new[] { 10, 30, 31 })
    {
        var doc = new ChartDocument
        {
            KeyCount = 4, IsVivid4Ksp = true,
            Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
            Notes =
            [
                new ChartNote
                {
                    Lane = 2, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(1),
                    VividType = kind, VividWidth = 1, VividCurve = 8, VividDirection = 0,
                    BgWaveDensity = 6, BgAmpBefore = 0.5, BgAmpAfter = 1.5
                }
            ]
        };
        doc.Normalize();
        var style = VividNoteStyle.FromNote(doc.Notes[0]);
        Assert(Math.Abs(style.Curve - 8) < 1e-9, $"mask/tint kind {kind} keeps 锯齿 curve");
        var note = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.Single();
        Assert(Math.Abs(note.VividCurve - 8) < 1e-9 && Math.Abs(note.BgWaveDensity - 6) < 1e-9 &&
               Math.Abs(note.BgAmpBefore - 0.5) < 1e-9 && Math.Abs(note.BgAmpAfter - 1.5) < 1e-9,
            $"kind {kind} wave parameters round-trip");
    }
});

Test("0.2.4 kind50 script Notes retire: 单轨变速 migrates to 事件轨道, other scripts drop", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote
            {
                Lane = 1, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(4),
                VividType = 50, VividWidth = 1,
                VividScriptEffect = "单轨变速|幅度=1.5;时间=0.5;曲线=B;恢复=2"
            },
            new ChartNote
            {
                Lane = 2, Beat = BeatPosition.FromDouble(4), EndBeat = BeatPosition.FromDouble(8),
                VividType = 50, VividWidth = 1,
                VividScriptEffect = "区域倒转|幅度=1;时间=0.5;曲线=B;恢复=2"
            }
        ]
    };
    doc.Normalize();
    Assert(doc.Notes.Count == 0, "kind 50 script Notes are removed from the Note list");
    Assert(doc.Vivid!.EventTracks.Count == 1, "a single event track is created for migrated 单轨变速");
    var migrated = doc.Vivid.Events.Single();
    Assert(migrated.Type == "单轨变速" && migrated.Range && migrated.Lane == 1 &&
           Math.Abs(migrated.StartBeat) < 1e-9 && Math.Abs(migrated.EndBeat - 4) < 1e-9 &&
           Math.Abs(migrated.Amplitude - 1.5) < 1e-9,
        $"kind 50 migrates to event track with beats/params/lane ({migrated.Type}, lane {migrated.Lane}, amp {migrated.Amplitude})");
    var parsedDoc = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc));
    Assert(parsedDoc.Vivid!.EventTracks.Count == 1 && parsedDoc.Vivid.Events.Count == 1 &&
           parsedDoc.Vivid.Events[0].Type == "单轨变速",
        "event track + event round-trips through MC");
    // Old 0.25-beat script spans (the old click default) upgrade to a usable 4-beat span.
    var legacyShort = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(2), EndBeat = BeatPosition.FromDouble(2.25),
            VividType = 50, VividWidth = 1, VividScriptEffect = "单轨变速|幅度=1.35;时间=0.5;曲线=B;恢复=2" }]
    };
    legacyShort.Normalize();
    Assert(legacyShort.Notes.Count == 0, "legacy short script note migrates out of Notes");
    Assert(Math.Abs(legacyShort.Vivid!.Events.Single().EndBeat - 6) < 1e-9,
        "short legacy script span upgrades to 4 beats when migrated");
});

Test("0.2.4 事件轨道 round-trips: track name/type/point-range/hidden/beat-point text, max five tracks", () =>
{
    var data = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true };
    data.AddEventTrack("变速");
    var rangeEvent = new VividEvent
    {
        Track = 0, Type = VividEventTypes.LaneSpeed, Range = true, Amplitude = 1.5, Lane = 2, Hidden = true
    };
    rangeEvent.SetStartBeat(2.5);
    rangeEvent.SetEndBeat(6.25);
    data.Events.Add(rangeEvent);
    var pointEvent = new VividEvent { Track = 0, Type = VividEventTypes.NoteShake, Range = false, Amplitude = 8, Lane = -1 };
    pointEvent.SetStartBeat(3);
    data.Events.Add(pointEvent);
    var parsed = VividChartData.FromJson(data.ToJson());
    Assert(parsed.EventTracks.Count == 1 && parsed.EventTracks[0].Name == "变速", "event track name round-trips");
    var round = parsed.Events.Single(ev => ev.Type == VividEventTypes.LaneSpeed);
    Assert(round.Hidden && round.Lane == 2 && round.Range &&
           Math.Abs(round.StartBeat - 2.5) < 1e-9 && Math.Abs(round.EndBeat - 6.25) < 1e-9 &&
           Math.Abs(round.Amplitude - 1.5) < 1e-9,
        "event range type/lane/hidden/beat-to-beat/amplitude round-trip");
    var roundPoint = parsed.Events.Single(ev => ev.Type == VividEventTypes.NoteShake);
    Assert(!roundPoint.Range && Math.Abs(roundPoint.StartBeat - 3) < 1e-9 && Math.Abs(roundPoint.EndBeat - 3) < 1e-9 &&
           Math.Abs(roundPoint.Amplitude - 8) < 1e-9, "point event round-trips as a single-beat event");
    Assert(VividEventTypes.All.SequenceEqual(["note消失", "note出现", "单轨变速", "note抖动"]),
        "four event types: note消失/note出现/单轨变速/note抖动");
    var five = new VividChartData();
    for (var i = 0; i < 6; i++) five.AddEventTrack();
    Assert(five.EffectiveEventTracks().Count == 5 && five.AddEventTrack() == -1, "event tracks are capped at five");
});

Test("0.2.4 event visibility/speed/shake are real-time states at the playhead + legacy flavorScripts migration", () =>
{
    var events = new List<VividEvent>
    {
        new() { Type = VividEventTypes.NoteHide, Range = false, StartBeat = 2 },
        new() { Type = VividEventTypes.NoteShow, Range = false, StartBeat = 6 },
        new() { Type = VividEventTypes.NoteHide, Range = true, StartBeat = 10, EndBeat = 14 },
        new() { Type = VividEventTypes.NoteShow, Range = true, StartBeat = 11, EndBeat = 12 },
        new() { Type = VividEventTypes.LaneSpeed, Range = false, StartBeat = 0, Amplitude = 1.5, Lane = 1 },
        new() { Type = VividEventTypes.LaneSpeed, Range = true, StartBeat = 4, EndBeat = 8, Amplitude = 0.5, Lane = 1 },
        new() { Type = VividEventTypes.NoteShake, Range = true, StartBeat = 5, EndBeat = 7, Amplitude = 10, Lane = -1 },
        new() { Type = VividEventTypes.NoteShake, Range = false, StartBeat = 20, Amplitude = 6, Lane = -1 },
    };
    foreach (var ev in events) ev.Normalize();
    // Visibility is a state at the playhead: nothing is hidden before the red line crosses the event.
    Assert(!VividEventEvaluator.IsNoteHidden(events, 1, 0), "visible before the red line reaches a note消失 point");
    Assert(VividEventEvaluator.IsNoteHidden(events, 2.5, 0), "note消失 point hides immediately after the playhead crosses it");
    Assert(VividEventEvaluator.IsNoteHidden(events, 5.99, 0), "hidden state persists until the next visibility event");
    Assert(!VividEventEvaluator.IsNoteHidden(events, 6.5, 0), "note出现 point restores visibility when the playhead crosses it");
    Assert(VividEventEvaluator.IsNoteHidden(events, 10.5, 0), "note消失 range hides notes while the playhead is inside it");
    Assert(!VividEventEvaluator.IsNoteHidden(events, 11.5, 0), "note出现 range overrides note消失 range inside the range");
    Assert(VividEventEvaluator.IsNoteHidden(events, 13, 0), "after the 出现 range the 消失 range hides again");
    Assert(!VividEventEvaluator.IsNoteHidden(events, 15, 0), "after the 消失 range ends the point state (visible) returns");
    Assert(VividEventEvaluator.IsNoteHidden(events, 3, 1), "all-lane visibility events are shared by every lane");
    // Lane speed is a playhead state as well.
    Assert(Math.Abs(VividEventEvaluator.LaneSpeedFactor(events, 1, 2) - 1.5) < 1e-9, "lane speed point activates from its beat");
    Assert(Math.Abs(VividEventEvaluator.LaneSpeedFactor(events, 1, 5) - 0.5) < 1e-9, "lane speed range overrides inside the range");
    Assert(Math.Abs(VividEventEvaluator.LaneSpeedFactor(events, 1, 9) - 1.5) < 1e-9, "after the range the point state returns");
    Assert(Math.Abs(VividEventEvaluator.LaneSpeedFactor(events, 0, 5) - 1.0) < 1e-9, "lane speed only affects its target lane");
    // Note shake is a real-time window at the playhead (range, or one beat after a point).
    Assert(VividEventEvaluator.ShakeAmplitudeAt(events, 6, 0, out _) == 10, "note shake applies while the playhead is inside its range");
    Assert(VividEventEvaluator.ShakeAmplitudeAt(events, 4.5, 0, out _) == 0, "no shake before the playhead enters the range");
    Assert(VividEventEvaluator.ShakeAmplitudeAt(events, 7.5, 0, out _) == 0, "no shake after the playhead leaves the range");
    Assert(VividEventEvaluator.ShakeAmplitudeAt(events, 20.5, 0, out _) == 6 && VividEventEvaluator.ShakeAmplitudeAt(events, 21.5, 0, out _) == 0,
        "note shake point covers the one beat after its beat");
    var shakeA = VividEventEvaluator.ShakeOffsetPx(events, 6, 0, 3);
    var shakeB = VividEventEvaluator.ShakeOffsetPx(events, 6.2, 0, 3);
    Assert(Math.Abs(shakeA) > 0 && Math.Abs(shakeA - shakeB) > 1e-6, "note shake animates as the playhead advances");
    var frame = VividEventEvaluator.EvaluateFrame(events, 0, 5.5);
    Assert(frame.NotesHidden && Math.Abs(frame.LaneSpeedFactor - 1.0) < 1e-9 && frame.ShakeAmplitude == 10,
        "EvaluateFrame bundles the real-time frame state");

    var legacyJson = new JsonObject
    {
        ["flavorScripts"] = new JsonArray(
            new JsonObject { ["type"] = "单轨变速", ["start"] = 1, ["end"] = 5, ["amp"] = 1.5, ["lane"] = 2 },
            new JsonObject { ["type"] = "整体发光", ["start"] = 0, ["end"] = 4 })
    };
    var migrated = VividChartData.FromJson(legacyJson);
    Assert(migrated.EventTracks.Count == 1 && migrated.Events.Single().Type == VividEventTypes.LaneSpeed &&
           migrated.Events[0].Lane == 2 && Math.Abs(migrated.Events[0].Amplitude - 1.5) < 1e-9,
        "legacy 单轨变速 script migrates to an event; retired script effects drop");
});

Test("0.2.4 SDVX arcs (kind 20) accept SI/SO curves and round-trip", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote { Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2), VividType = 20,
                VividWidth = 1, BgStartX = 0.1, BgEndX = 0.9, SdvxWidthLanes = 0.5, SdvxCurveType = "SI" },
            new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(2), EndBeat = BeatPosition.FromDouble(4), VividType = 20,
                VividWidth = 1, BgStartX = 0.9, BgEndX = 0.2, SdvxWidthLanes = 0.5, SdvxCurveType = "SOSI" }
        ]
    };
    doc.Normalize();
    var round = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.OrderBy(n => n.Beat.Value).ToArray();
    Assert(round.Length == 2 && round[0].SdvxCurveType == "SI" && round[1].SdvxCurveType == "SOSI",
        $"SDVX arc kind 20 SI/SOSI curve round-trips through MC ({string.Join(",", round.Select(n => n.SdvxCurveType))})");
    Assert(VividNoteStyle.ArcCurveTypes.Contains("SO") && VividNoteStyle.ArcCurveTypes.Contains("SI") &&
           VividNoteStyle.ArcCurveTypes.Contains("SOSO") && VividNoteStyle.ArcCurveTypes.Contains("SISI") &&
           VividNoteStyle.ArcCurveTypes.Contains("SISO") && VividNoteStyle.ArcCurveTypes.Contains("SOSI"),
        "SI/SO and combinations are available arc curve types");
});

Test("0.2.4 RM polyline: same-count horizontal tail edit is detected as a change", () =>
{
    var original = new List<(BeatPosition Beat, int X)>
    {
        (BeatPosition.FromDouble(1), 128), (BeatPosition.FromDouble(2), 128)
    };
    var edited = new List<(BeatPosition Beat, int X)>
    {
        (BeatPosition.FromDouble(1), 128), (BeatPosition.FromDouble(2), 192)
    };
    Assert(!RmFreeEditingService.WaypointsEqual(original, edited),
        "replacing the tail X (horizontal continuation) is a real edit even though the point count is unchanged");
    Assert(RmFreeEditingService.WaypointsEqual(original, original.ToList()),
        "identical waypoint lists compare equal");
});

Test("0.2.4 EditorSession registers 事件轨道 edits (dirty/undo/redo) and scoped undo", () =>
{
    var session = new EditorSession();
    session.ReplaceDocument(new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true }
    });
    var before = session.ChangeSerial;
    session.Mutate(doc =>
    {
        var v = doc.Vivid!;
        var track = v.AddEventTrack("轨 1");
        v.Events.Add(new VividEvent
        {
            Track = track, Type = VividEventTypes.LaneSpeed, Range = true, StartBeat = 0, EndBeat = 4, Amplitude = 1.5, Lane = 1
        });
    });
    Assert(session.ChangeSerial == before + 1 && session.Document.Vivid!.Events.Count == 1,
        "事件轨道 edit bumps the session serial");
    Assert(session.IsDirty, "事件轨道 edit marks the session dirty");
    Assert(session.Undo() && session.Document.Vivid!.Events.Count == 0, "undo removes the event");
    Assert(session.Redo() && session.Document.Vivid!.Events.Count == 1, "redo restores the event");
    session.Mutate(doc => doc.Vivid!.Events[0].Amplitude = 2.0);
    var result = session.UndoOwnChanges();
    Assert(result == ScopedHistoryResult.Applied && Math.Abs(session.Document.Vivid!.Events[0].Amplitude - 1.5) < 1e-9,
        "scoped undo reverts an event edit");
});

Test("0.2.3+ tint front/back widths and curve direction persist", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote
            {
                Lane = 1, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2), VividType = 31, VividWidth = 1,
                VividCurve = 2, VividDirection = 1, VividSubWidth = 4,
                DecalWidthStartQuarters = 4, DecalWidthEndQuarters = 2
            }
        ]
    };
    doc.Normalize();
    var round = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.Single();
    Assert(round.DecalWidthStartQuarters == 4 && round.DecalWidthEndQuarters == 2 &&
           round.VividCurve == 2 && round.VividDirection == 1,
        "tint front/back width quarters + curve/direction round-trip");
});

Test("0.2.4 hold opacity explicit flag persists alongside event tracks", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData
        {
            Variant = VividChartVariant.Flavor4K, ModeExplicit = true,
            EventTracks = [new VividEventTrack { Index = 0, Name = "主事件轨" }],
            Events =
            [
                new VividEvent { Track = 0, Type = VividEventTypes.NoteHide, Range = true, StartBeat = 0, EndBeat = 4 },
                new VividEvent { Track = 0, Type = VividEventTypes.NoteShow, Range = false, StartBeat = 4 }
            ]
        },
        Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2), VividType = 2, VividWidth = 1, VividOpacity = 50, VividOpacityExplicit = true }]
    };
    doc.Normalize();
    var parsed = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc));
    Assert(parsed.Notes.Single().VividOpacityExplicit, "explicit opacity flag round-trips");
    Assert(parsed.Vivid!.EventTracks.Count == 1 && parsed.Vivid.Events.Count == 2 &&
           parsed.Vivid.Events.Any(ev => ev.Type == VividEventTypes.NoteHide && ev.Range) &&
           parsed.Vivid.Events.Any(ev => ev.Type == VividEventTypes.NoteShow && !ev.Range),
        "event tracks and both visibility event shapes round-trip through MC");
});

Test("0.2.6 折线超界: slide X outside 0..255 round-trips through MC, Normalize, mirror and validation", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsRmFree = true,
        Metadata = new ChartMetadata { Title = "oob", Artist = "a", Version = "4K", Bpm = 120, RmSlideOutOfBoundsEnabled = true },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]
    };
    var slide = new ChartNote
    {
        Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(1), EndBeat = BeatPosition.FromDouble(3),
        RmKind = RmNoteKind.Slide, RmX = -33,
        RmSlidePoints = [new RmSlidePoint { Beat = RmBeat.Parse("3:0/4"), X = 287 }]
    };
    doc.Notes.Add(slide);
    doc.Normalize();
    Assert(slide.EffectiveRmX(4) == -33, "slide head keeps its out-of-track X through Normalize");
    Assert(slide.RmSlidePoints![0].X == 287, "slide waypoint keeps its out-of-track X through Normalize");
    var json = MalodyMcSerializer.Serialize(doc);
    Assert(json.Contains("_luma_rm_slide_oob"), "meta flag written");
    var round = MalodyMcSerializer.Parse(json, null, "tester");
    Assert(round.Metadata.RmSlideOutOfBoundsEnabled, "meta flag round-trips");
    var rt = round.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(rt.EffectiveRmX(4) == -33 && rt.RmSlidePoints![0].X == 287,
        $"extended slide X round-trips through MC (head {rt.EffectiveRmX(4)}, point {rt.RmSlidePoints![0].X})");
    Assert(ChartValidator.Validate(round).All(issue => issue.Kind != ChartIssueKind.OutOfBounds),
        "no out-of-bounds validation issue when 折线超界 is enabled");
    // mirroring keeps the point out of bounds on the opposite side: 255 - (-33) = 288, 255 - 287 = -32
    var session = new EditorSession();
    session.ReplaceDocument(round, markDirty: false);
    Assert(NoteMirrorEditingService.MirrorSelection(session, [rt.Id]) == 1, "mirror handles OOB slide");
    var mirrored = session.Document.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(mirrored.EffectiveRmX(4) == 288 && mirrored.RmSlidePoints![0].X == -32,
        $"mirror flips OOB slide X around the track centre ({mirrored.EffectiveRmX(4)} / {mirrored.RmSlidePoints![0].X})");
    // flag off: the flag only gates placement — saved OOB slide data stays
    // readable/kept, and validation reports the waypoint as out of bounds.
    var offJson = json.Replace("\"_luma_rm_slide_oob\":1", "\"_luma_rm_slide_oob\":0")
        .Replace("\"_luma_rm_slide_oob\": 1", "\"_luma_rm_slide_oob\": 0");
    var off = MalodyMcSerializer.Parse(offJson, null, "tester");
    Assert(!off.Metadata.RmSlideOutOfBoundsEnabled, "flag off parsed");
    var offSlide = off.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(offSlide.EffectiveRmX(4) == -33 && offSlide.RmSlidePoints![0].X == 287,
        "flag off still loads saved OOB slide geometry (no data loss)");
    Assert(ChartValidator.Validate(off).Any(issue => issue.Kind == ChartIssueKind.OutOfBounds),
        "flag off validation reports the out-of-track waypoint");
    Assert(VividEventTypes.All.Length == 4, "event tracks untouched by this change");
});

Test("0.2.6 RM slide OOB placement helpers + continued-polyline undo/redo", () =>
{
    var session = new EditorSession();
    session.ReplaceDocument(BuildRmDocument(), markDirty: false);
    Assert(RmFreeRules.XForLaneExtended(4, -1) == -33 && RmFreeRules.XForLaneExtended(4, 4) == 287,
        "extended lane centres continue one lane outside each edge");
    Assert(RmFreeRules.TrySlideXForColumn(4, 0, false, out var col0) && col0 == 31 &&
           RmFreeRules.TrySlideXForColumn(4, 3, false, out var col3) && col3 == 223,
        "official columns map to lane centres");
    Assert(!RmFreeRules.TrySlideXForColumn(4, -1, false, out _) && !RmFreeRules.TrySlideXForColumn(4, 4, false, out _),
        "no out-of-track column resolves without 折线超界");
    Assert(RmFreeRules.TrySlideXForColumn(4, -1, true, out var oobLeft) && oobLeft == -33 &&
           RmFreeRules.TrySlideXForColumn(4, 4, true, out var oobRight) && oobRight == 287,
        "extended columns resolve to out-of-track X when 折线超界 is on");
    Assert(!RmFreeRules.TrySlideXForColumn(4, -5, true, out _) && !RmFreeRules.TrySlideXForColumn(4, 8, true, out _),
        "one track width beyond each side is the placement limit");
    var headBeat = new BeatPosition(1, 0, 4);
    var waypoints = new List<(BeatPosition Beat, int X)>();
    Assert(RmFreeEditingService.TryAppendOrthogonalStep(waypoints, headBeat, -33, headBeat, 287, out _, -33,
            allowSlideOutOfBounds: true) && waypoints.Count == 1 && waypoints[0].X == 287,
        "orthogonal step accepts out-of-bounds X when 折线超界 is enabled");
    var plain = new List<(BeatPosition Beat, int X)>();
    RmFreeEditingService.TryAppendOrthogonalStep(plain, headBeat, 31, headBeat, 287, out _, 31);
    Assert(plain.Count == 1 && plain[0].X == 255, "without the flag the appended X stays clamped to 255");
    var id = RmFreeEditingService.PlaceRmSlide(session, 0, headBeat, waypoints, 0, headX: -33);
    Assert(id.HasValue, "place OOB slide");
    var placed = session.Document.Notes.Single(n => n.Id == id!.Value);
    Assert(placed.RmKind == RmNoteKind.Slide && placed.EffectiveRmX(4) == -33 &&
           placed.RmSlidePoints!.Single().X == 287, "OOB head/point stored on the placed slide");
    // continue-editing mutation (append a waypoint) then Ctrl+Z / Ctrl+Y equivalents
    session.Mutate(document =>
    {
        var target = document.Notes.Single(n => n.Id == id!.Value);
        target.RmSlidePoints!.Add(new RmSlidePoint { Beat = RmBeat.Parse("2:0/4"), X = 287 });
    });
    Assert(session.Document.Notes.Single(n => n.Id == id!.Value).RmSlidePoints!.Count == 2,
        "continued polyline has 2 waypoints");
    Assert(session.Undo() && session.Document.Notes.Single(n => n.Id == id!.Value).RmSlidePoints!.Count == 1,
        "undo removes the continued waypoint");
    Assert(session.Redo() && session.Document.Notes.Single(n => n.Id == id!.Value).RmSlidePoints!.Count == 2,
        "redo restores the continued waypoint");
    // horizontal tail X move (same point count) is undoable too
    session.Mutate(document =>
    {
        var target = document.Notes.Single(n => n.Id == id!.Value);
        target.RmSlidePoints![^1] = new RmSlidePoint { Beat = target.RmSlidePoints[^1].Beat, X = 120 };
    });
    Assert(session.Undo() && session.Document.Notes.Single(n => n.Id == id!.Value).RmSlidePoints![^1].X == 287,
        "undo restores the horizontal tail X");
});

Test("0.2.7 RM 折线 Key 音开关（开头/节点/尾部）/ 折线分组颜色 / 分组 Note 往返", () =>
{
    var session = new EditorSession();
    session.ReplaceDocument(BuildRmDocument(), markDirty: false);
    var headBeat = new BeatPosition(1, 0, 4);
    var waypoints = new List<(BeatPosition Beat, int X)>
    {
        (new BeatPosition(1, 0, 4), 159),
        (new BeatPosition(2, 0, 4), 159)
    };
    var id = RmFreeEditingService.PlaceRmSlide(session, 0, headBeat, waypoints, group: 3, headX: 31,
        keysoundHead: true, keysoundMiddle: false, keysoundTail: false, slideColor: RmFreeRules.SlideGroupRed);
    Assert(id.HasValue, "place RM slide with keysound flags + colour + group");
    var note = session.Document.Notes.Single(n => n.Id == id!.Value);
    Assert(note.RmKeysoundHead && !note.RmKeysoundMiddle && !note.RmKeysoundTail,
        "keysound switches are independent (开头/节点/尾部 multi-select)");
    Assert(note.RmSlideColor == RmFreeRules.SlideGroupRed, "red grouping colour stored on the slide");
    Assert(note.Group == 3, "slide added to the chosen note group (分组 Note)");
    // 默认值：未指定颜色 = 无分组颜色（默认绿色外观），三段 Key 音全开。
    var plainWaypoints = new List<(BeatPosition Beat, int X)> { (new BeatPosition(3, 0, 4), 95) };
    var plainId = RmFreeEditingService.PlaceRmSlide(session, 1, new BeatPosition(3, 0, 4), plainWaypoints);
    Assert(plainId.HasValue, "place plain RM slide");
    var plain = session.Document.Notes.Single(n => n.Id == plainId!.Value);
    Assert(plain.RmSlideColor == null && plain.Group == 0 && plain.RmKeysoundHead && plain.RmKeysoundMiddle && plain.RmKeysoundTail,
        "default slide keeps green look, group 0 and all keysound switches on");

    // MC round trip keeps ksh/ksm/kst, luma_rm_color and group.
    var doc = BuildRmDocument();
    doc.Metadata.RmSlideGroupingEnabled = true;
    doc.Metadata.RmSlideGroupColor = RmFreeRules.SlideGroupRed;
    doc.Metadata.RmSlideGroupAddToGroup = true;
    doc.Notes.Add(new ChartNote
    {
        Id = id!.Value, Lane = 0, Beat = headBeat, EndBeat = new BeatPosition(2, 0, 4), Group = 3,
        RmKind = RmNoteKind.Slide, RmX = 31,
        RmKeysoundHead = true, RmKeysoundMiddle = false, RmKeysoundTail = false,
        RmSlidePoints = [new RmSlidePoint { Beat = RmBeat.Parse("2:0/4"), X = 159 }],
        UnknownData = new JsonObject { ["luma_rm_color"] = RmFreeRules.SlideGroupRed }
    });
    // 0.2.9: exported ksh/ksm/kst follow the GLOBAL key-sound switches.
    var savedKsounds = (RmSlideKeysoundPreferences.Head, RmSlideKeysoundPreferences.Node, RmSlideKeysoundPreferences.Tail);
    (RmSlideKeysoundPreferences.Head, RmSlideKeysoundPreferences.Node, RmSlideKeysoundPreferences.Tail) = (true, false, false);
    var json = MalodyMcSerializer.Serialize(doc);
    (RmSlideKeysoundPreferences.Head, RmSlideKeysoundPreferences.Node, RmSlideKeysoundPreferences.Tail) = savedKsounds;
    var round = MalodyMcSerializer.Parse(json, null, "tester");
    Assert(round.Metadata.RmSlideGroupingEnabled && round.Metadata.RmSlideGroupAddToGroup &&
           round.Metadata.RmSlideGroupColor == RmFreeRules.SlideGroupRed,
        "RM 折线分组 metadata round-trips (enabled/red/add-to-group)");
    var rt = round.Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(rt.RmKeysoundHead && !rt.RmKeysoundMiddle && !rt.RmKeysoundTail, "ksh/ksm/kst from the global switches land in the MC file");
    Assert(rt.RmSlideColor == RmFreeRules.SlideGroupRed, "luma_rm_color round-trips through MC");
    Assert(rt.Group == 3, "RM note group round-trips through MC");
    // Blue is the default and is implied when the colour key is absent.
    var blue = BuildRmDocument();
    blue.Metadata.RmSlideGroupingEnabled = true;
    var blueRound = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(blue), null, "tester");
    Assert(blueRound.Metadata.RmSlideGroupingEnabled && blueRound.Metadata.RmSlideGroupColor == RmFreeRules.SlideGroupBlue &&
           !blueRound.Metadata.RmSlideGroupAddToGroup, "default grouping colour is blue");
    Assert(!MalodyMcSerializer.Serialize(blue).Contains("_luma_rm_slide_color"), "blue colour is not written explicitly");

    // Normalize keeps/normalises slide colour and strips it from non-slide notes.
    var normal = BuildRmDocument();
    normal.Notes.Add(new ChartNote
    {
        Lane = 0, Beat = BeatPosition.Zero, RmKind = RmNoteKind.Slide, RmX = 31,
        RmSlidePoints = [new RmSlidePoint { Beat = new RmBeat(0), X = 31 }],
        UnknownData = new JsonObject { ["luma_rm_color"] = "#ff5c5c" }
    });
    normal.Notes.Add(new ChartNote
    {
        Lane = 0, Beat = BeatPosition.FromDouble(1), RmKind = RmNoteKind.Tap, RmX = 31,
        UnknownData = new JsonObject { ["luma_rm_color"] = "#FF0000" }
    });
    normal.Normalize();
    Assert(normal.Notes[0].RmSlideColor == "#FF5C5C", "Normalize upper-cases/normalises the slide colour");
    Assert(normal.Notes[1].RmSlideColor == null, "Normalize strips a stray colour from non-slide RM notes");

    // RM -> Key -> RM keeps the colour through the luma_rm backup.
    var convert = BuildRmDocument();
    convert.Notes.Add(new ChartNote
    {
        Id = Guid.NewGuid(), Lane = 0, Beat = BeatPosition.FromDouble(1), RmKind = RmNoteKind.Slide, RmX = 31,
        RmSlidePoints = [new RmSlidePoint { Beat = new RmBeat(0), X = 31 }], UnknownData = new JsonObject { ["luma_rm_color"] = RmFreeRules.SlideGroupBlue }
    });
    Assert(RmFreeEditingService.ConvertToKeyMode(convert), "RM -> Key");
    Assert(convert.Notes[0].RmSlideColor == null, "colour moves into the luma_rm backup while in Key mode");
    Assert(RmFreeEditingService.ConvertToRmFree(convert), "Key -> RM");
    Assert(convert.Notes[0].RmSlideColor == RmFreeRules.SlideGroupBlue, "slide colour restored on Key -> RM");
    Assert(RmFreeRules.NormalizeSlideColor("bad") == RmFreeRules.SlideGroupBlue &&
           RmFreeRules.NormalizeSlideColor("#80FF5C5C") == "#FF5C5C" &&
           RmFreeRules.IsSlideGroupRed("#ff5c5c"), "colour normalisation helper");

    // 0.2.8 自定义色号（#RRGGBB / RRGGBB / #RGB / #AARRGGBB）与往返。
    Assert(RmFreeRules.TryNormalizeSlideColor("#7cffb2", out var customColor) && customColor == "#7CFFB2", "custom colour #RRGGBB parses");
    Assert(RmFreeRules.TryNormalizeSlideColor("7cffb2", out var bareColor) && bareColor == "#7CFFB2", "custom colour without # parses");
    Assert(RmFreeRules.TryNormalizeSlideColor("#39F", out var shortColor) && shortColor == "#3399FF", "custom colour #RGB shorthand expands");
    Assert(RmFreeRules.TryNormalizeSlideColor("#80112233", out var argbColor) && argbColor == "#112233", "custom colour #AARRGGBB drops alpha");
    Assert(!RmFreeRules.TryNormalizeSlideColor("#12", out _) && !RmFreeRules.TryNormalizeSlideColor("xyz", out _) &&
           !RmFreeRules.TryNormalizeSlideColor("", out _), "invalid custom colour codes are rejected");
    var customDoc = BuildRmDocument();
    customDoc.Metadata.RmSlideGroupingEnabled = true;
    customDoc.Metadata.RmSlideGroupColor = "#7cffb2";
    customDoc.Metadata.RmSlideGroupAddToGroup = true;
    var customJson = MalodyMcSerializer.Serialize(customDoc);
    Assert(customJson.Contains("#7CFFB2"), "custom grouping colour is written to meta._luma_rm_slide_color");
    var customRound = MalodyMcSerializer.Parse(customJson, null, "tester");
    Assert(customRound.Metadata.RmSlideGroupingEnabled && customRound.Metadata.RmSlideGroupAddToGroup &&
           customRound.Metadata.RmSlideGroupColor == "#7CFFB2", "custom grouping colour round-trips through MC meta");
    var customSession = new EditorSession();
    customSession.ReplaceDocument(BuildRmDocument(), markDirty: false);
    var customId = RmFreeEditingService.PlaceRmSlide(customSession, 0, new BeatPosition(1, 0, 4),
        [(new BeatPosition(1, 0, 4), 159)], headX: 31, slideColor: "#7cffb2");
    Assert(customId.HasValue, "place slide with custom colour");
    var customNote = customSession.Document.Notes.Single(n => n.Id == customId!.Value);
    Assert(customNote.RmSlideColor == "#7CFFB2", "custom colour stored uppercased on the slide");
    var customNoteRound = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(customSession.Document), null, "tester")
        .Notes.Single(n => n.RmKind == RmNoteKind.Slide);
    Assert(customNoteRound.RmSlideColor == "#7CFFB2", "custom slide colour round-trips through MC note");
});

Test("0.2.3+ background decoration copy/paste keeps nodes; mirror flips node X; detach FreeX persists", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true, LaneDetachEnabled = true },
        Notes =
        [
            new ChartNote
            {
                Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(4), VividType = 10, VividWidth = 1,
                BgFreeBounds = true, BgStartX = 0.2, BgEndX = 0.8, BgStartWidth = 0.2, BgEndWidth = 0.3,
                BgNodes =
                [
                    new VividBgNode { Beat = 0, X = 0.2, Width = 0.2, CurveAfter = 1 },
                    new VividBgNode { Beat = 2, X = 0.5, Width = 0.25, CurveAfter = 2 },
                    new VividBgNode { Beat = 4, X = 0.8, Width = 0.3, CurveAfter = 0 }
                ]
            },
            new ChartNote { Lane = 1, Beat = BeatPosition.Zero, VividType = 0, VividWidth = 1, FreeX = 0.37 }
        ]
    };
    chart.Normalize();
    var session = new EditorSession();
    session.ReplaceDocument(chart, markDirty: false);
    var bgId = session.Document.Notes.Single(n => n.VividBackground).Id;
    var ids = session.Document.Notes.Select(n => n.Id).ToArray();
    var clipboard = MixedSelectionEditingService.Copy(session, ids, []);
    var pasted = MixedSelectionEditingService.Paste(session, clipboard, BeatPosition.FromDouble(8));
    AssertEqual(pasted.NoteCount, 2, "background + free note pasted");
    var pastedBg = session.Document.Notes.Where(n => n.VividBackground).OrderBy(n => n.Beat.Value).Last();
    AssertEqual(pastedBg.BgNodes!.Count, 3, "pasted background keeps all nodes");
    Assert(Math.Abs(pastedBg.BgNodes![0].Beat - 8) < 1e-6 && Math.Abs(pastedBg.BgNodes[2].Beat - 12) < 1e-6,
        "pasted background nodes shift together with the pasted head");
    Assert(Math.Abs(pastedBg.BgNodes[2].X - 0.8) < 1e-6 && Math.Abs(pastedBg.BgNodes[2].Width - 0.3) < 1e-6,
        "pasted background keeps node X and width");
    AssertEqual(pastedBg.VividOpacity, 50, "pasted background keeps its opacity instead of becoming transparent");
    var passedFree = session.Document.Notes.Where(n => n.VividType == 0).OrderBy(n => n.Beat.Value).Last();
    Assert(Math.Abs(passedFree.FreeX - 0.37) < 1e-6, "FreeX survives copy/paste");

    session.Selection.Clear();
    session.Selection.Add(bgId);
    NoteMirrorEditingService.MirrorSelection(session, [bgId]);
    var mirrored = session.Document.Notes.Single(n => n.Id == bgId);
    Assert(Math.Abs(mirrored.BgNodes![0].X - 0.8) < 1e-6 && Math.Abs(mirrored.BgNodes[2].X - 0.2) < 1e-6,
        "background mirror flips every node around track centre");
    var round = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(session.Document));
    Assert(round.Vivid!.LaneDetachEnabled, "lane detach setting round-trips");
    Assert(round.Notes.Where(n => n.VividType == 0).All(n => Math.Abs(n.FreeX - 0.37) < 1e-6), "FreeX round-trips through MC");
});

Test("0.2.3+ overlap validation: arcs allow partial overlap, 16K adjacent keys are distinct, OOB duplicates are flagged", () =>
{
    var chart = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote { Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2), VividType = 20,
                VividWidth = 1, BgStartX = 0.2, BgEndX = 0.3, SdvxWidthLanes = 0.5 },
            new ChartNote { Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2), VividType = 20,
                VividWidth = 1, BgStartX = 0.2, BgEndX = 0.5, SdvxWidthLanes = 0.5 },
            new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(4), VividType = 0, VividWidth = 1, VividSubColumn = 0, VividSubWidth = 1 },
            new ChartNote { Lane = 0, Beat = BeatPosition.FromDouble(4), VividType = 0, VividWidth = 1, VividSubColumn = 1, VividSubWidth = 1 },
            new ChartNote { Lane = 0, OverflowColumn = -1, Beat = BeatPosition.FromDouble(8), EndBeat = BeatPosition.FromDouble(10),
                VividType = 0, VividWidth = 1, VividSubColumn = -1, VividSubWidth = 0 },
            new ChartNote { Lane = 0, OverflowColumn = -1, Beat = BeatPosition.FromDouble(8), EndBeat = BeatPosition.FromDouble(10),
                VividType = 0, VividWidth = 1, VividSubColumn = -1, VividSubWidth = 0 }
        ]
    };
    chart.Normalize();
    var issues = ChartValidator.Validate(chart);
    Assert(!issues.Any(i => i.NoteIds.Any(id => chart.Notes[0].Id == id || chart.Notes[1].Id == id)),
        "partially overlapping arcs are legal");
    Assert(!issues.Any(i => i.NoteIds.Any(id => chart.Notes[2].Id == id || chart.Notes[3].Id == id)),
        "16K adjacent keys in the same lane/beat are not complete overlaps");
    Assert(issues.Count(i => i.Kind == ChartIssueKind.OverlappingNotes) == 1 &&
           issues[0].NoteIds.Contains(chart.Notes[4].Id) && issues[0].NoteIds.Contains(chart.Notes[5].Id),
        "complete duplicate OOB notes are flagged");
    var identicalArc = chart.Notes[0].Clone();
    identicalArc.Id = Guid.NewGuid();
    chart.Notes.Add(identicalArc);
    chart.Normalize();
    Assert(ChartValidator.Validate(chart).Any(i => i.NoteIds.Contains(chart.Notes[0].Id) && i.NoteIds.Contains(identicalArc.Id)),
        "identical arc geometry is still reported as complete overlap");
});

Test("0.2.3+ SDVX OOB arc keeps wide free X through Normalize and MC", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote { Lane = 0, OverflowColumn = -1, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(4),
                VividType = 22, VividWidth = 1, BgStartX = -1.4, BgEndX = 2.4, BgStartWidth = 0.125, BgEndWidth = 0.125,
                BgFreeBounds = true, SdvxOutOfBounds = true, SdvxFreePlacement = true, SdvxWidthLanes = 0.5, SdvxCurveType = "B" }
        ]
    };
    doc.Normalize();
    var arc = doc.Notes.Single();
    Assert(arc.SdvxOutOfBounds && Math.Abs(arc.BgStartX - (-1.4)) < 1e-6 && Math.Abs(arc.BgEndX - 2.4) < 1e-6,
        "OOB arc wide X is not clamped back to -1..2");
    var round = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.Single();
    Assert(round.SdvxOutOfBounds && Math.Abs(round.BgStartX - (-1.4)) < 1e-6 && Math.Abs(round.BgEndX - 2.4) < 1e-6,
        "OOB arc wide X round-trips through MC");
});

Test("0.2.3+ online sync preserves RM/4KSP/Flavor note extensions and luma-only edits", () =>
{
    // RM Free polyline: server roundtrip must not downgrade it to a native LN.
    var rm = new ChartDocument
    {
        KeyCount = 4, IsRmFree = true,
        Notes =
        [
            new ChartNote
            {
                Lane = 1, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(3),
                RmKind = RmNoteKind.Slide, RmX = 77, RmFlickUnits = 2, RmKeysoundHead = false,
                RmKeysoundMiddle = true, RmKeysoundTail = false,
                RmSlidePoints = [new RmSlidePoint { Beat = new RmBeat(480), X = 80 }, new RmSlidePoint { Beat = new RmBeat(960), X = 140 }]
            }
        ]
    };
    rm.Normalize();
    var rmRequest = OnlineChartSyncCodec.CreateInitializeRequest(rm);
    var rmWire = System.Text.Json.JsonSerializer.Deserialize<InitializeOnlineChartRequest>(
        System.Text.Json.JsonSerializer.Serialize(rmRequest, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
    var rmSnapshot = new OnlineChartSnapshot(1, rmWire.KeyCount, rmWire.Notes, rmWire.Timing, [], rmWire.Metadata);
    var rmCanonical = OnlineChartSyncCodec.CreateCanonicalDocument(rm, rmSnapshot);
    var rmNote = rmCanonical.Notes.Single();
    AssertEqual(rmNote.RmKind, RmNoteKind.Slide, "RM slide kind survives online sync");
    AssertEqual(rmNote.RmX, 77, "RM X survives online sync");
    AssertEqual(rmNote.RmFlickUnits, 2, "RM flick units survive online sync");
    Assert(!rmNote.RmKeysoundHead && rmNote.RmKeysoundMiddle && !rmNote.RmKeysoundTail, "RM keysound switches survive online sync");
    AssertEqual(rmNote.RmSlidePoints!.Count, 2, "RM slide waypoints survive online sync");
    AssertEqual(rmNote.RmSlidePoints[1].X, 140, "RM slide endpoint X survives online sync");

    // 4KSP arc / tint: vivid fields + decorations must survive and luma-only
    // edits must generate an upsert batch.
    var vivid = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes =
        [
            new ChartNote
            {
                Lane = 0, Beat = BeatPosition.Zero, EndBeat = BeatPosition.FromDouble(2),
                VividType = 22, VividWidth = 1, VividColor = "#3EC7FF", VividGradient = "#FF0000@0.5,#00FF00@1",
                BgStartX = 0.2, BgEndX = 0.8, BgFreeBounds = true, SdvxOutOfBounds = true, SdvxFreePlacement = true,
                SdvxSeamless = true, SdvxEffect = 1, SdvxEffectStrength = 130, SdvxWidthLanes = 0.75, SdvxCurveType = "S"
            },
            new ChartNote
            {
                Lane = 1, Beat = BeatPosition.FromDouble(2), EndBeat = BeatPosition.FromDouble(4),
                VividType = 31, VividWidth = 1, VividSubColumn = 0, VividSubWidth = 4,
                DecalWidthStartQuarters = 4, DecalWidthEndQuarters = 2, VividCurve = 2, VividDirection = 1,
                VividOpacity = 70, VividOpacityExplicit = true, VividOpacityHead = 80, VividOpacityTail = 60,
                VividGradient = "#112233@0.5,#445566@1", BgFreeBounds = true,
                BgNodes = [new VividBgNode { Beat = 0, X = 0.25, Width = 0.25, CurveAfter = 1 }]
            }
        ]
    };
    vivid.Normalize();
    var vividRequest = OnlineChartSyncCodec.CreateInitializeRequest(vivid);
    var vividSnapshot = new OnlineChartSnapshot(1, vividRequest.KeyCount, vividRequest.Notes, vividRequest.Timing, [], vividRequest.Metadata);
    var vividCanonical = OnlineChartSyncCodec.CreateCanonicalDocument(vivid, vividSnapshot);
    var arc = vividCanonical.Notes.Single(n => n.VividType == 22);
    Assert(arc.SdvxOutOfBounds && arc.SdvxFreePlacement && arc.SdvxSeamless &&
           Math.Abs(arc.BgStartX - 0.2) < 1e-6 && Math.Abs(arc.BgEndX - 0.8) < 1e-6 &&
           Math.Abs(arc.SdvxWidthLanes - 0.75) < 1e-9 && arc.SdvxCurveType == "S" &&
           Math.Abs(arc.SdvxEffectStrength - 130) < 1e-9,
        "4KSP/SDVX note fields survive online sync");
    var tint = vividCanonical.Notes.Single(n => n.VividType == 31);
    Assert(tint.VividSubWidth == 4 && tint.DecalWidthStartQuarters == 4 && tint.DecalWidthEndQuarters == 2 &&
           tint.VividOpacity == 70 && tint.VividOpacityExplicit && tint.VividOpacityHead == 80 && tint.VividOpacityTail == 60 &&
           tint.VividGradient == "#112233@0.5,#445566@1" && tint.BgNodes is { Count: 1 } && Math.Abs(tint.BgNodes[0].X - 0.25) < 1e-9,
        "4KSP tint/decal fields survive online sync");
    var changed = vivid.Clone();
    changed.Notes.Single(n => n.VividType == 22).VividGradient = "#GG@1";
    var batch = OnlineChartSyncCodec.CreateBatch(3, vivid, changed);
    AssertEqual(batch.UpsertNotes.Count, 1, "luma-only gradient edit produces an online upsert");
});

Test("0.2.3 风味4K/RM are blocked from direct 4KSP(MAV) export", () =>
{
    var flavor = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
        Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero, VividType = 0, VividWidth = 1 }]
    };
    var output = Path.Combine(Path.GetTempPath(), "luma_flavor_block_" + Guid.NewGuid().ToString("N") + ".mcz");
    try
    {
        Throws<InvalidOperationException>(() => VividChartSerializer.ExportMcz(flavor, output),
            "flavor4K cannot export as official 4KSP MCZ");
    }
    finally { if (File.Exists(output)) File.Delete(output); }
});

Test("0.2.3 hide OOB hint labels / vertical guides / notes-above-mask settings round-trip", () =>
{
    var data = new VividChartData
    {
        OutOfBoundsPlacementEnabled = true, HideOobLabels = true, HideVerticalGuides = true, ShowNotesAboveMask = false
    };
    var parsed = VividChartData.FromJson(data.ToJson());
    Assert(parsed.HideOobLabels, "HideOobLabels persists in _luma_vivid");
    Assert(parsed.HideVerticalGuides, "HideVerticalGuides persists in _luma_vivid");
    Assert(!parsed.ShowNotesAboveMask, "ShowNotesAboveMask=false persists in _luma_vivid");
    var clone = data.Clone();
    Assert(clone.HideOobLabels && clone.HideVerticalGuides && !clone.ShowNotesAboveMask,
        "new display settings clone");
    var defaults = VividChartData.FromJson(new VividChartData().ToJson());
    Assert(defaults.ShowNotesAboveMask, "ShowNotesAboveMask defaults to true");
});

Test("0.2.3+ no-outline colour-tool flag persists through Normalize and MC", () =>
{
    var doc = new ChartDocument
    {
        KeyCount = 4, IsVivid4Ksp = true,
        Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true },
        Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero, VividType = 0, VividWidth = 1, VividNoOutline = true }]
    };
    doc.Normalize();
    Assert(doc.Notes[0].VividNoOutline, "Normalize keeps VividNoOutline");
    var parsed = MalodyMcSerializer.Parse(MalodyMcSerializer.Serialize(doc)).Notes.Single();
    Assert(parsed.VividNoOutline, "VividNoOutline round-trips through MC");
});

Test("Morpheus export writes a native song folder with audio, cover and Normal/Hard CSV", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "luma_morpheus_export_" + Guid.NewGuid().ToString("N"));
    var source = Path.Combine(root, "source");
    var library = Path.Combine(root, "CustomMusicCollection");
    Directory.CreateDirectory(source);
    Directory.CreateDirectory(library);
    File.WriteAllText(Path.Combine(source, "song.wav"), "fixture-audio");
    File.WriteAllBytes(Path.Combine(source, "cover.png"), [1, 2, 3, 4]);
    try
    {
        var document = new ChartDocument
        {
            FilePath = Path.Combine(source, "chart.mc"),
            KeyCount = 4,
            Metadata = new ChartMetadata
            {
                Title = "Morpheus Test", Artist = "Artist", Creator = "Creator",
                Version = "Hard", Bpm = 120, AudioFile = "song.wav", CoverFile = "cover.png"
            },
            Timing =
            [
                new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120, Delay = 250 },
                new TimingEvent { Beat = new BeatPosition(4, 0, 1), Bpm = 180, Delay = 0 }
            ],
            Notes =
            [
                new ChartNote { Lane = 0, Beat = new BeatPosition(1, 0, 1) },
                new ChartNote { Lane = 3, Beat = new BeatPosition(2, 0, 1), EndBeat = new BeatPosition(3, 0, 1) }
            ]
        };
        var result = MorpheusExportService.ExportAsync(
            new MorpheusExportRequest(document, library, document.FilePath)).GetAwaiter().GetResult();
        Assert(result.ExportedNoteCount == 2, "Morpheus export counts playable notes");
        Assert(result.PlayfieldTrackCount == 4 && result.ColumnCount == 4, "Morpheus export maps key count");
        Assert(!result.AudioConverted && !result.UsedPlaceholderCover, "WAV audio and PNG cover are copied directly");
        Assert(Directory.Exists(result.SongFolderPath), "song folder is created inside the library");
        Assert(Path.GetDirectoryName(result.SongFolderPath)!.Equals(library, StringComparison.OrdinalIgnoreCase),
            "song folder sits directly in CustomMusicCollection");
        Assert(File.Exists(Path.Combine(result.SongFolderPath, "Morpheus Test[4].wav")), "Morpheus audio naming");
        Assert(File.Exists(Path.Combine(result.SongFolderPath, "Artist.png")), "Morpheus cover naming");
        Assert(File.Exists(result.NormalChartPath) && File.Exists(result.HardChartPath), "Normal and Hard CSV files exist");
        Assert(File.ReadAllText(result.NormalChartPath) == File.ReadAllText(result.HardChartPath),
            "Normal and Hard receive the same Key chart");
        var csv = File.ReadAllText(result.NormalChartPath);
        Assert(csv.StartsWith("NoteTrackName,NoteTime,IsRelease,NoteCategory\n"), "CSV header matches MorpheusStudio");
        Assert(csv.Contains("#BPM,-0.2500,false,120.0000"), "initial song offset is baked into CSV time");
        Assert(csv.Contains("#BPM,1.7500,false,180.0000"), "BPM change is written as a timing row");
        Assert(csv.Contains("C,0.2500,False,Other"), "lane 0 maps to Morpheus track C");
        Assert(csv.Contains("F,0.7500,False,Other") && csv.Contains("F,1.2500,True,Other"),
            "lane 3 hold maps to track F with press/release rows");
        Assert(!Directory.EnumerateFiles(library, "*.mcz", SearchOption.AllDirectories).Any(), "no MCZ is produced");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
});

Test("Morpheus export uses a placeholder cover when the reference is missing", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "luma_morpheus_cover_" + Guid.NewGuid().ToString("N"));
    var source = Path.Combine(root, "source");
    var library = Path.Combine(root, "CustomMusicCollection");
    Directory.CreateDirectory(source);
    Directory.CreateDirectory(library);
    File.WriteAllText(Path.Combine(source, "song.wav"), "fixture-audio");
    try
    {
        var document = new ChartDocument
        {
            FilePath = Path.Combine(source, "chart.mc"),
            KeyCount = 4,
            Metadata = new ChartMetadata { Title = "No Cover", Artist = "A/B", Bpm = 120, AudioFile = "song.wav" },
            Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
            Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero }]
        };
        var result = MorpheusExportService.ExportAsync(
            new MorpheusExportRequest(document, library, document.FilePath)).GetAwaiter().GetResult();
        Assert(result.UsedPlaceholderCover, "missing cover reports placeholder");
        Assert(File.Exists(result.CoverPath), "placeholder cover file exists");
        Assert(Path.GetFileNameWithoutExtension(result.CoverPath) == "A B", "subtitle is sanitized for the cover file");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
});

Test("Morpheus export accepts only Luma Key mode and rejects RM, 4KSP and Flavor4K", () =>
{
    var rm = new ChartDocument { KeyCount = 4, IsRmFree = true };
    var vivid = new ChartDocument { KeyCount = 4, IsVivid4Ksp = true, Vivid = new VividChartData() };
    var flavor = new ChartDocument { KeyCount = 4, IsVivid4Ksp = true, Vivid = new VividChartData { Variant = VividChartVariant.Flavor4K, ModeExplicit = true } };
    var vividNote = new ChartDocument { KeyCount = 4, Notes = [new ChartNote { VividType = 0 }] };
    Throws<NotSupportedException>(() => MorpheusExportService.EnsureKeyModeOnly(rm), "RM is rejected");
    Throws<NotSupportedException>(() => MorpheusExportService.EnsureKeyModeOnly(vivid), "4KSP is rejected");
    Throws<NotSupportedException>(() => MorpheusExportService.EnsureKeyModeOnly(flavor), "Flavor4K is rejected");
    Throws<NotSupportedException>(() => MorpheusExportService.EnsureKeyModeOnly(vividNote), "Vivid notes are rejected");
    MorpheusExportService.EnsureKeyModeOnly(new ChartDocument { KeyCount = 4 });
});

Test("Morpheus export rejects charts wider than eight columns", () =>
{
    var library = Path.Combine(Path.GetTempPath(), "luma_morpheus_width_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(library);
    try
    {
        var document = new ChartDocument
        {
            KeyCount = 9,
            Timing = [new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }],
            Notes = [new ChartNote { Lane = 0, Beat = BeatPosition.Zero }]
        };
        Throws<NotSupportedException>(() => MorpheusExportService.ExportAsync(
                new MorpheusExportRequest(document, library)).GetAwaiter().GetResult(),
            "9K chart is rejected by Morpheus export");
    }
    finally
    {
        if (Directory.Exists(library)) Directory.Delete(library, recursive: true);
    }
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
