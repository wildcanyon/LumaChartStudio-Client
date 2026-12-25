using System.Text.Json.Nodes;
using LumaChart.Core.Models;
using LumaChart.RmFree.Core;

namespace LumaChart.Application.Editing;

/// <summary>One horizontal polyline step that may play a Key sound.</summary>
public enum RmSlideKeysoundPart
{
    HorizontalHead,
    HorizontalMiddle,
    HorizontalTail
}

public readonly record struct RmSlideKeysoundStep(BeatPosition Beat, RmSlideKeysoundPart Part);

/// <summary>
/// Native-editor operations for MalodyV Slide Free RM. The chart stays a normal
/// ChartDocument; only note metadata changes, so selection, undo, saving and
/// the existing timeline all keep working.
/// </summary>
public static class RmFreeEditingService
{
    public static bool IsRmFree(ChartDocument document) => document.IsRmFree;

    public static bool CanUseRmFree(ChartDocument? document) =>
        document == null || document.KeyCount is 4 or 5 or 6;

    /// <summary>
    /// Converts the active key-mode chart in place: every Tap remains an RM Tap,
    /// every long note becomes a straight green RM slide (vertical body), and
    /// lane positions become the matching RM x coordinates. The change is one
    /// ordinary session mutation, so a single Undo restores the key chart.
    /// </summary>
    public static bool ConvertToRmFree(ChartDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.IsRmFree) return false;
        if (document.IsVivid4Ksp && !document.IsVividFlavor4K)
            throw new NotSupportedException("RM 模式仅在 风味4K 中生效：请先把官方 4KSP(MAV) 切换为 风味4K，或先转为普通 Key 谱面。");
        if (document.KeyCount is not (4 or 5 or 6))
            throw new NotSupportedException(
                $"MalodyV RM Free 仅支持 4K / 5K / 6K；当前谱面是 {document.KeyCount}K，请先在谱面信息里改成 4、5 或 6 键。");

        var keyCount = document.KeyCount;
        foreach (var note in document.Notes)
        {
            if (note.IsDraft) continue;
            // A Key-mode round-trip keeps the previous RM note (type, distance,
            // polyline points, Key-sound flags) in UnknownData["luma_rm"];
            // switching back restores it instead of re-deriving a plain LN.
            if (TryRestoreRmBackup(note, keyCount)) continue;
            var lane = Math.Clamp(note.Lane, 0, keyCount - 1);
            var x = RmFreeRules.XForLane(keyCount, lane);
            note.RmX = x;
            note.RmFlickUnits = 1;
            note.RmKeysoundHead = true;
            note.RmKeysoundMiddle = true;
            note.RmKeysoundTail = true;
            if (note.IsHold && note.EndBeat is { } endBeat && endBeat.CompareTo(note.Beat) > 0)
            {
                note.RmKind = RmNoteKind.Slide;
                note.RmSlidePoints =
                [
                    new RmSlidePoint
                    {
                        Beat = RmBeatBridge.ToRmBeat(endBeat),
                        X = x
                    }
                ];
                note.EndBeat = endBeat;
            }
            else
            {
                note.RmKind = RmNoteKind.Tap;
                note.RmSlidePoints = null;
            }
        }

        document.RmBarBegin = ReadBarBegin(document.UnknownModeExt);
        document.IsRmFree = true;
        document.Normalize();
        return true;
    }

    /// <summary>
    /// Converts the active RM Free chart back to ordinary Key mode in place.
    /// RM Tap and Flick become ordinary taps (a Flick has no Key-mode type),
    /// a vertical/slide path with duration becomes a long note at its head lane,
    /// and a zero-length / horizontal-only slide becomes a normal note. The
    /// change is one session mutation, so a single Undo returns to RM Free.
    /// </summary>
    public static bool ConvertToKeyMode(ChartDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.IsRmFree) return false;
        var keyCount = document.KeyCount;
        if (keyCount is not (4 or 5 or 6)) return false;
        foreach (var note in document.Notes)
        {
            if (note.IsDraft || !note.RmKind.HasValue) continue;
            // Persist the RM-only state on the note so the Key-mode working
            // copy (and its .mc serialization in the Luma workspace folder)
            // carries it; ConvertToRmFree removes and restores this backup.
            note.UnknownData ??= new JsonObject();
            note.UnknownData[RmBackupField] = CreateRmBackup(note, keyCount);
            var kind = note.RmKind.Value;
            var headX = note.EffectiveRmX(keyCount);
            note.Lane = RmFreeRules.NearestLane(keyCount, headX);
            if (kind == RmNoteKind.Slide)
            {
                var tail = note.RmSlidePoints is { Count: > 0 } points
                    ? RmBeatBridge.ToBeatPosition(points[^1].Beat)
                    : note.EndBeat;
                note.EndBeat = tail.HasValue && tail.Value.CompareTo(note.Beat) > 0 ? tail : null;
            }
            else
            {
                note.EndBeat = null;
            }
            note.RmKind = null;
            note.RmX = -1;
            note.RmFlickUnits = 1;
            note.RmSlidePoints = null;
            note.RmKeysoundHead = true;
            note.RmKeysoundMiddle = true;
            note.RmKeysoundTail = true;
        }
        document.IsRmFree = false;
        document.RmBarBegin = 0;
        document.Normalize();
        return true;
    }

    private const string RmBackupField = "luma_rm";

    private static JsonObject CreateRmBackup(ChartNote note, int keyCount)
    {
        var backup = new JsonObject
        {
            ["v"] = 1,
            ["k"] = (note.RmKind ?? RmNoteKind.Tap).ToString(),
            ["hb"] = RmBeatBridge.ToRmBeat(note.Beat).Ticks,
            ["ll"] = note.Lane,
            ["x"] = note.EffectiveRmX(keyCount),
            ["u"] = Math.Clamp(note.RmFlickUnits, 1, 9),
            ["h"] = note.RmKeysoundHead,
            ["m"] = note.RmKeysoundMiddle,
            ["t"] = note.RmKeysoundTail
        };
        if (note.RmKind == RmNoteKind.Slide && note.RmSlidePoints is { Count: > 0 } points)
        {
            var array = new JsonArray();
            foreach (var point in points)
            {
                array.Add(new JsonObject
                {
                    ["bt"] = point.Beat.Ticks,
                    ["x"] = Math.Clamp(point.X, RmFreeRules.MinX, RmFreeRules.MaxX)
                });
            }
            backup["pts"] = array;
        }
        return backup;
    }

    private static bool TryRestoreRmBackup(ChartNote note, int keyCount)
    {
        if (note.UnknownData?[RmBackupField] is not JsonObject backup) return false;
        try
        {
            var kind = Enum.TryParse<RmNoteKind>(ReadBackupString(backup["k"]), true, out var parsed)
                ? parsed
                : RmNoteKind.Tap;
            var headTicks = RmBeatBridge.ToRmBeat(note.Beat).Ticks;
            var oldHeadTicks = ReadBackupInt64(backup["hb"], headTicks);
            var deltaTicks = headTicks - oldHeadTicks;
            var oldLane = ReadBackupInt32(backup["ll"], note.Lane);
            var oldX = ReadBackupInt32(backup["x"], RmFreeRules.XForLane(keyCount, Math.Clamp(oldLane, 0, keyCount - 1)));
            var baseX = oldX;
            var deltaX = 0;
            if (note.Lane != oldLane)
            {
                baseX = RmFreeRules.XForLane(keyCount, Math.Clamp(note.Lane, 0, keyCount - 1));
                deltaX = baseX - oldX;
            }
            note.RmX = Math.Clamp(baseX, RmFreeRules.MinX, RmFreeRules.MaxX);
            note.RmKind = kind;
            note.RmFlickUnits = Math.Clamp(ReadBackupInt32(backup["u"], 1), 1, 9);
            note.RmKeysoundHead = ReadBackupBool(backup["h"], true);
            note.RmKeysoundMiddle = ReadBackupBool(backup["m"], true);
            note.RmKeysoundTail = ReadBackupBool(backup["t"], true);
            if (kind == RmNoteKind.Slide)
            {
                var points = new List<RmSlidePoint>();
                if (backup["pts"] is JsonArray array)
                {
                    foreach (var node in array.OfType<JsonObject>())
                    {
                        var ticks = ReadBackupInt64(node["bt"], headTicks) + deltaTicks;
                        var x = ReadBackupInt32(node["x"], baseX) + deltaX;
                        points.Add(new RmSlidePoint
                        {
                            Beat = new RmBeat(Math.Max(ticks, headTicks)),
                            X = Math.Clamp(x, RmFreeRules.MinX, RmFreeRules.MaxX)
                        });
                    }
                }
                points = points
                    .Select((point, index) => (point, index))
                    .OrderBy(entry => entry.point.Beat.Ticks)
                    .ThenBy(entry => entry.index)
                    .Select(entry => entry.point)
                    .ToList();
                SimplifySlidePoints(points, RmBeatBridge.ToRmBeat(note.Beat), note.EffectiveRmX(keyCount));
                note.RmSlidePoints = points;
                note.EndBeat = points.Count > 0 && points[^1].Beat > RmBeatBridge.ToRmBeat(note.Beat)
                    ? RmBeatBridge.ToBeatPosition(points[^1].Beat)
                    : null;
            }
            else
            {
                note.RmSlidePoints = null;
                note.EndBeat = null;
            }
            note.UnknownData!.Remove(RmBackupField);
            if (note.UnknownData.Count == 0) note.UnknownData = null;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string ReadBackupString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private static long ReadBackupInt64(JsonNode? node, long fallback)
    {
        if (node is not JsonValue value) return fallback;
        if (value.TryGetValue<long>(out var integer)) return integer;
        if (value.TryGetValue<int>(out var small)) return small;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return (long)Math.Round(number);
        return fallback;
    }

    private static int ReadBackupInt32(JsonNode? node, int fallback) =>
        (int)Math.Clamp(ReadBackupInt64(node, fallback), int.MinValue, int.MaxValue);

    private static bool ReadBackupBool(JsonNode? node, bool fallback) =>
        node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    /// <summary>
    /// Merges collinear / duplicate orthogonal points after a waypoint was
    /// removed: points sharing a beat with the next point collapse into one
    /// horizontal step, and a run of equal-X vertical points becomes a single
    /// body. This is what visually merges the two neighbouring bars instead
    /// of leaving a stale node between them.
    /// </summary>
    public static int SimplifySlidePoints(List<RmSlidePoint> points, RmBeat headBeat, int headX) =>
        RmFreeRules.SimplifySlidePoints(points, headBeat, headX);

    /// <summary>
    /// Horizontal steps of a RM slide, filtered by its three Key-sound
    /// switches. A head horizontal is the first horizontal step on the head
    /// beat; the tail horizontal is the final point's step when it changes x.
    /// Other horizontal steps are middle steps. A single horizontal step that
    /// is both head and tail plays when either switch is enabled.
    /// </summary>
    public static IReadOnlyList<RmSlideKeysoundStep> GetSlideKeysoundSteps(ChartNote note, int keyCount)
    {
        var result = new List<RmSlideKeysoundStep>();
        if (note.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 } points)
            return result;
        var headBeat = note.Beat;
        var headX = note.EffectiveRmX(keyCount);
        var previousBeat = headBeat;
        var previousX = headX;
        var headHorizontalAssigned = false;
        var seenBeats = new HashSet<long>();
        for (var index = 0; index < points.Count; index++)
        {
            var currentBeat = RmBeatBridge.ToBeatPosition(points[index].Beat);
            if (currentBeat.CompareTo(previousBeat) < 0) currentBeat = previousBeat;
            var currentX = points[index].X;
            if (currentX != previousX)
            {
                var isHead = !headHorizontalAssigned && currentBeat.CompareTo(headBeat) == 0;
                if (isHead) headHorizontalAssigned = true;
                var isTail = index == points.Count - 1;
                var isMiddle = !isHead && !isTail;
                RmSlideKeysoundPart? part = null;
                if (isHead && isTail)
                {
                    if (note.RmKeysoundHead || note.RmKeysoundTail)
                        part = note.RmKeysoundHead
                            ? RmSlideKeysoundPart.HorizontalHead
                            : RmSlideKeysoundPart.HorizontalTail;
                }
                else if (isHead)
                {
                    if (note.RmKeysoundHead) part = RmSlideKeysoundPart.HorizontalHead;
                }
                else if (isTail)
                {
                    if (note.RmKeysoundTail) part = RmSlideKeysoundPart.HorizontalTail;
                }
                else if (note.RmKeysoundMiddle)
                {
                    part = RmSlideKeysoundPart.HorizontalMiddle;
                }
                if (part.HasValue && seenBeats.Add(RmBeatBridge.ToRmBeat(currentBeat).Ticks))
                    result.Add(new RmSlideKeysoundStep(currentBeat, part.Value));
            }
            previousBeat = currentBeat;
            previousX = currentX;
        }
        return result;
    }

    public static ChartNote CreateRmNote(int lane, BeatPosition beat, RmNoteKind kind, int keyCount, int flickUnits = 1)
    {
        if (keyCount is not (4 or 5 or 6))
            throw new NotSupportedException("RM Free 仅支持 4K / 5K / 6K。");
        var clampedLane = Math.Clamp(lane, 0, keyCount - 1);
        return new ChartNote
        {
            Beat = beat,
            Lane = clampedLane,
            RmKind = kind,
            RmX = RmFreeRules.XForLane(keyCount, clampedLane),
            RmFlickUnits = Math.Clamp(flickUnits, 1, 9),
            RmSlidePoints = kind == RmNoteKind.Slide ? [] : null
        };
    }

    /// <summary>Builds the straight vertical green slide placed by the Hold tool in RM mode.</summary>
    public static ChartNote CreateRmStraightSlide(int lane, BeatPosition headBeat, BeatPosition tailBeat, int keyCount)
    {
        var note = CreateRmNote(lane, headBeat, RmNoteKind.Slide, keyCount);
        note.RmSlidePoints!.Add(new RmSlidePoint
        {
            Beat = RmBeatBridge.ToRmBeat(tailBeat),
            X = note.RmX
        });
        note.EndBeat = tailBeat;
        return note;
    }

    /// <summary>
    /// The orthogonal polyline rule used by the native editor: each step moves
    /// either down in time along the same x (vertical hold) or sideways at the
    /// same beat (horizontal connector / direction step). A click at a later
    /// beat on another lane therefore inserts the vertical part first and the
    /// horizontal part at the clicked beat.
    /// </summary>
    public static bool TryAppendOrthogonalStep(
        IList<(BeatPosition Beat, int X)> points,
        BeatPosition lastBeat,
        int lastX,
        BeatPosition clickedBeat,
        int clickedX,
        out string? message,
        int headX = -1)
    {
        message = null;
        if (clickedBeat.CompareTo(lastBeat) < 0)
        {
            message = "折线只能向更晚的拍延伸（时间轴上方）。";
            return false;
        }
        clickedX = Math.Clamp(clickedX, RmFreeRules.MinX, RmFreeRules.MaxX);
        if (clickedBeat.CompareTo(lastBeat) == 0)
        {
            if (clickedX == lastX)
            {
                message = null;
                return false;
            }
            // A same-beat horizontal move just moves the current bend; it must
            // not create a second node on the same beat.
            if (points.Count > 0) points[^1] = (clickedBeat, clickedX);
            else points.Add((clickedBeat, clickedX));
            return true;
        }

        if (clickedX == lastX)
        {
            // Extending an already vertical tail simply lengthens that body
            // instead of planting an extra handle in the middle of it.
            var previousX = points.Count >= 2 ? points[^2].X : headX;
            if (points.Count > 0 && previousX == lastX)
                points[^1] = (clickedBeat, clickedX);
            else
                points.Add((clickedBeat, clickedX));
            return true;
        }

        // One corner per click: the renderer / seg semantics already draw a
        // vertical body from the previous point to the clicked beat and then
        // the horizontal connector at that beat.
        points.Add((clickedBeat, clickedX));
        return true;
    }

    public static ChartNote CreateRmSlide(
        int headLane,
        BeatPosition headBeat,
        int keyCount,
        IReadOnlyList<(BeatPosition Beat, int X)> orderedWaypoints)
    {
        if (orderedWaypoints.Count == 0)
            throw new InvalidOperationException("折线滑条至少需要一个折点。");
        var note = CreateRmNote(headLane, headBeat, RmNoteKind.Slide, keyCount);
        var head = RmBeatBridge.ToRmBeat(headBeat);
        RmBeat previous = head;
        foreach (var (waypointBeat, waypointX) in orderedWaypoints)
        {
            var beat = RmBeatBridge.ToRmBeat(waypointBeat);
            if (beat < previous) beat = previous;
            note.RmSlidePoints!.Add(new RmSlidePoint { Beat = beat, X = Math.Clamp(waypointX, RmFreeRules.MinX, RmFreeRules.MaxX) });
            previous = beat;
        }
        var lastBeat = orderedWaypoints[^1].Beat;
        if (lastBeat.CompareTo(headBeat) > 0) note.EndBeat = lastBeat;
        return note;
    }

    /// <summary>
    /// Commits an orthogonal RM slide draft created by the native timeline as
    /// one undoable edit and selects it.
    /// </summary>
    public static Guid? PlaceRmSlide(
        EditorSession session,
        int headLane,
        BeatPosition headBeat,
        IReadOnlyList<(BeatPosition Beat, int X)> orderedWaypoints,
        int group = 0)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.Document.IsRmFree)
            throw new InvalidOperationException("只有 RM Free 模式谱面可以放置 RM 折线滑条。");
        if (session.IsReadOnly || !session.CanEditNotes)
            throw new InvalidOperationException("当前谱面或权限不允许放置 Note。");
        var keyCount = session.Document.KeyCount;
        if (keyCount is not (4 or 5 or 6))
            throw new NotSupportedException("RM Free 仅支持 4K / 5K / 6K。");
        if (headLane < 0 || headLane >= keyCount)
            throw new ArgumentOutOfRangeException(nameof(headLane));
        if (headBeat.CompareTo(BeatPosition.Zero) < 0)
            throw new ArgumentOutOfRangeException(nameof(headBeat));
        if (orderedWaypoints.Count == 0)
            throw new ArgumentException("折线滑条至少需要一个折点。", nameof(orderedWaypoints));
        var headX = RmFreeRules.XForLane(keyCount, headLane);
        var lastBeat = orderedWaypoints[^1].Beat;
        if (!session.AllowOwnerProtectedEdits && session.IntersectsOwnerProtectedRegion(headBeat, lastBeat))
            throw new InvalidOperationException("目标位置位于房主锁定选区，成员不能放置 Note。");
        if (session.Document.Notes.Any(note =>
                !note.IsDraft && note.Beat == headBeat &&
                note.EffectiveRmX(keyCount) == headX))
            return null;

        var id = Guid.NewGuid();
        session.Mutate(document =>
        {
            var note = CreateRmSlide(headLane, headBeat, keyCount, orderedWaypoints);
            note.Id = id;
            note.Group = group;
            document.Notes.Add(note);
        });
        if (!session.Document.Notes.Any(note => note.Id == id)) return null;
        session.Selection.Clear();
        session.Selection.Add(id);
        return id;
    }

    /// <summary>
    /// True when the slide begins with a horizontal step at the head beat, i.e.
    /// the head itself has a left/right direction (seg[0].beat == 0 and x != 0).
    /// </summary>
    public static bool HasDirectionalHead(ChartNote note, int keyCount)
    {
        if (note.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 }) return false;
        var head = RmBeatBridge.ToRmBeat(note.Beat);
        return note.RmSlidePoints[0].Beat == head && note.RmSlidePoints[0].X != note.EffectiveRmX(keyCount);
    }

    /// <summary>
    /// True when the final step changes x (a horizontal tail step), which maps
    /// to the directional tailsr/tailsl sprite in rm_slide_editor.lua.
    /// </summary>
    public static bool HasDirectionalTail(ChartNote note, int keyCount)
    {
        if (note.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 }) return false;
        return DirectionalTailSign(note, keyCount) != 0;
    }

    public static int? DirectionalHeadSign(ChartNote note, int keyCount)
    {
        if (note.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 }) return null;
        var head = RmBeatBridge.ToRmBeat(note.Beat);
        var first = note.RmSlidePoints[0];
        if (first.Beat != head) return null;
        return Math.Sign(first.X - note.EffectiveRmX(keyCount));
    }

    public static int? DirectionalTailSign(ChartNote note, int keyCount)
    {
        if (note.RmKind != RmNoteKind.Slide || note.RmSlidePoints is not { Count: > 0 }) return null;
        var points = note.RmSlidePoints;
        var previousX = points.Count > 1 ? points[^2].X : note.EffectiveRmX(keyCount);
        return Math.Sign(points[^1].X - previousX);
    }

    private static int ReadBarBegin(JsonObject modeExt)
    {
        if (modeExt["bar_begin"] is JsonValue value)
        {
            if (value.TryGetValue<int>(out var i)) return Math.Max(0, i);
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return Math.Max(0, (int)Math.Round(d));
        }
        return 0;
    }
}
