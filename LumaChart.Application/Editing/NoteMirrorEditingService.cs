using System.Text.Json.Nodes;
using LumaChart.Core.Models;
using LumaChart.RmFree.Core;

namespace LumaChart.Application.Editing;

/// <summary>
/// Mirrors one visible-selection batch around the official lane centre.  The
/// caller owns visibility filtering; permission, owner-lock and undo semantics
/// remain centralized here so desktop clients cannot diverge.
/// </summary>
public static class NoteMirrorEditingService
{
    public static int MirrorSelection(EditorSession session, IEnumerable<Guid> selectedNoteIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedNoteIds);

        if (session.IsReadOnly)
            throw new InvalidOperationException("当前谱面为只读状态，不能镜像 Note。");
        if (!session.CanEditNotes)
            throw new InvalidOperationException("当前没有编辑 Note 的权限，不能镜像 Note。");

        var requested = selectedNoteIds.Distinct().ToHashSet();
        if (requested.Count == 0) return 0;
        var notes = session.Document.Notes
            .Where(note => requested.Contains(note.Id))
            .ToArray();
        if (notes.Length == 0) return 0;

        if (!session.AllowOwnerProtectedEdits && notes.Any(session.IsOwnerProtected))
            throw new InvalidOperationException(
                "镜像目标与房主锁定选区相交，成员不能移动 Note。");

        var keyCount = Math.Clamp(session.Document.KeyCount, 1, 20);
        var changedIds = notes
            .Where(note => WouldChange(note, keyCount))
            .Select(note => note.Id)
            .ToHashSet();
        if (changedIds.Count == 0) return 0;

        session.Mutate(document =>
        {
            foreach (var note in document.Notes.Where(note => changedIds.Contains(note.Id)))
                Mirror(note, keyCount);
        });
        return changedIds.Count;
    }

    private static bool WouldChange(ChartNote note, int keyCount)
    {
        // RM notes carry free X, Flick direction and absolute polyline points;
        // key-mode round-trip notes carry the same state in luma_rm, so a lane
        // comparison alone would skip Flick flips and shape mirrors.
        if (note.RmKind.HasValue || note.UnknownData?["luma_rm"] is JsonObject)
            return true;
        if (note.VividBackground) return true;
        var sourceColumn = note.IsDraft ? note.DraftColumn : note.Lane;
        var targetColumn = keyCount - VividWidth(note) - sourceColumn;
        return targetColumn >= 0 && targetColumn < keyCount
            ? note.IsDraft || note.Lane != targetColumn || note.DraftColumn != 0
            : !note.IsDraft || note.DraftColumn != targetColumn || note.Lane != 0;
    }

    private static void Mirror(ChartNote note, int keyCount)
    {
        var sourceColumn = note.IsDraft ? note.DraftColumn : note.Lane;
        var targetColumn = keyCount - VividWidth(note) - sourceColumn;

        // Mirror the RM geometry around the track centre before changing the
        // key lane: Flick direction flips, slide points and Flick X mirror.
        if (keyCount is 4 or 5 or 6 && note.RmKind.HasValue)
        {
            var oldX = note.EffectiveRmX(keyCount);
            note.RmX = Math.Clamp(255 - oldX, RmFreeRules.MinX, RmFreeRules.MaxX);
            if (note.RmKind is RmNoteKind.FlickLeft or RmNoteKind.FlickRight)
                note.RmKind = note.RmKind == RmNoteKind.FlickLeft ? RmNoteKind.FlickRight : RmNoteKind.FlickLeft;
            if (note.RmSlidePoints is { } points)
            {
                foreach (var point in points)
                    point.X = Math.Clamp(255 - point.X, RmFreeRules.MinX, RmFreeRules.MaxX);
            }
        }
        // A Key-mode note may still carry its RM-only backup; mirror it too so
        // converting back to RM restores the mirrored Flick/polyline.
        if (note.UnknownData?["luma_rm"] is JsonObject backup)
            MirrorRmBackup(backup);
        if (note.VividBackground)
        {
            if (note.BgNodes is { Count: > 0 } bgNodes)
            {
                foreach (var node in bgNodes)
                    node.X = 1.0 - node.X;
            }
            if (double.IsFinite(note.BgStartX)) note.BgStartX = 1.0 - note.BgStartX;
            if (double.IsFinite(note.BgEndX)) note.BgEndX = 1.0 - note.BgEndX;
        }

        if (targetColumn >= 0 && targetColumn < keyCount)
        {
            note.Lane = targetColumn;
            note.IsDraft = false;
            note.DraftColumn = 0;
        }
        else
        {
            note.IsDraft = true;
            note.DraftColumn = targetColumn;
            note.Lane = 0;
        }
    }

    private static int VividWidth(ChartNote note)
    {
        if (note.VividWidth > 0) return Math.Clamp(note.VividWidth, 1, 4);
        return note.VividType is 1 or 7 or 8 ? 2 : 1;
    }

    private static void MirrorRmBackup(JsonObject backup)
    {
        if (backup["k"] is JsonValue kindValue && kindValue.TryGetValue<string>(out var kind))
        {
            if (kind == nameof(RmNoteKind.FlickLeft)) backup["k"] = nameof(RmNoteKind.FlickRight);
            else if (kind == nameof(RmNoteKind.FlickRight)) backup["k"] = nameof(RmNoteKind.FlickLeft);
        }
        MirrorBackupX(backup, "x");
        if (backup["pts"] is JsonArray points)
        {
            foreach (var point in points.OfType<JsonObject>())
                MirrorBackupX(point, "x");
        }
    }

    private static void MirrorBackupX(JsonObject node, string key)
    {
        if (node[key] is JsonValue value && value.TryGetValue<int>(out var x))
            node[key] = Math.Clamp(255 - x, RmFreeRules.MinX, RmFreeRules.MaxX);
        else if (node[key] is JsonValue doubleValue && doubleValue.TryGetValue<double>(out var number))
            node[key] = Math.Clamp(255 - (int)Math.Round(number), RmFreeRules.MinX, RmFreeRules.MaxX);
    }
}
