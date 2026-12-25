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
        if (note.VividBackground || note.VividType == 40) return true;
        if (double.IsFinite(note.FreeX) && Math.Abs(note.FreeX - 0.5) > 1e-9) return true;
        // Mask/tint shapes and left/right flick arrows must flip even when the
        // mirrored lane happens to be the same column (e.g. even-width layouts).
        if (note.VividType is 30 or 31) return true;
        if (note.VividType == 13 && note.VividDirection is 0 or 1) return true;
        if (HasQuarterGeometry(note)) return true;
        if (note.VividType == 20)
        {
            // SDVX arcs live at free X: mirroring them means mirroring the two
            // endpoints around the track centre (0.5), not just the lane field.
            if (double.IsFinite(note.BgStartX) && Math.Abs((1.0 - note.BgStartX) - note.BgStartX) > 1e-9) return true;
            if (double.IsFinite(note.BgEndX) && Math.Abs((1.0 - note.BgEndX) - note.BgEndX) > 1e-9) return true;
            return false;
        }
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
        // 取消定轨 notes keep an arbitrary center; flip that directly.
        if (double.IsFinite(note.FreeX)) note.FreeX = 1.0 - note.FreeX;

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
        if (note.VividBackground || note.VividType is 20 or 40)
        {
            if (note.BgNodes is { Count: > 0 } bgNodes)
            {
                foreach (var node in bgNodes)
                    node.X = 1.0 - node.X;
            }
            if (double.IsFinite(note.BgStartX)) note.BgStartX = 1.0 - note.BgStartX;
            if (double.IsFinite(note.BgEndX)) note.BgEndX = 1.0 - note.BgEndX;
            // Background decorations and multimedia/store-free shapes already
            // mirrored every node around the track centre; running the generic
            // lane mirror afterwards shifted their storage Lane inconsistently.
            if (note.VividType is 10 or 40) return;
        }
        if (note.VividType == 20)
        {
            // Recompute the storage lane from the mirrored centre X; applying the
            // generic lane mirror here would move a symmetric arc to the wrong
            // column (or leave X untouched, which made 镜像 look like a no-op).
            var sx = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5;
            var ex = double.IsFinite(note.BgEndX) ? note.BgEndX : sx;
            note.Lane = Math.Clamp((int)Math.Floor(((sx + ex) / 2.0) * 4.0), 0, 3);
            note.IsDraft = false;
            note.DraftColumn = 0;
            return;
        }

        // Flick arrows and mask/tint triangles mirror left <-> right.
        if (note.VividType == 13 && note.VividDirection is 0 or 1)
            note.VividDirection ^= 1;
        if (note.VividType is 30 or 31)
        {
            note.VividDirection = note.VividDirection switch
            {
                1 => 3, 2 => 4, 3 => 1, 4 => 2,
                _ => note.VividDirection
            };
        }

        // Arbitrary-placement decorations store their free horizontal center in
        // normalized track units; mirror that directly before the lane logic.
        if (note.VividType is 30 or 31 && note.BgFreeBounds && double.IsFinite(note.BgStartX))
        {
            note.BgStartX = 1.0 - note.BgStartX;
            if (double.IsFinite(note.BgEndX)) note.BgEndX = 1.0 - note.BgEndX;
            return;
        }

        // Quarter-lane geometry is mirrored in the full 4*keyCount slot grid, not
        // by lane alone: this keeps custom-width notes/decorations attached to
        // the reflected side and preserves their observed width.
        if (TryMirrorQuarterGeometry(note, keyCount)) return;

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

    private static bool HasQuarterGeometry(ChartNote note)
    {
        if (note.VividBackground || note.VividType == 20) return false;
        if (note.VividSubWidth > 0) return true;
        if (note.VividType is 30 or 31) return note.VividSubColumn >= 0;
        return VividWidth(note) <= 1 && note.VividSubColumn >= 0;
    }

    /// <summary>
    /// Mirrors a note whose horizontal start/width are stored in quarter-lane
    /// slots. Returns false for ordinary lane-width notes (handled by the caller
    /// so their whole-lane span can be mirrored directly).
    /// </summary>
    private static bool TryMirrorQuarterGeometry(ChartNote note, int keyCount)
    {
        if (note.IsDraft || note.OverflowColumn != 0) return false;
        if (note.VividSubWidth <= 0 &&
            !(note.VividType is 30 or 31 && note.VividSubColumn >= 0) &&
            !(VividWidth(note) <= 1 && note.VividSubColumn >= 0))
            return false;

        var totalSlots = Math.Max(4, keyCount * 4);
        var lane = Math.Clamp(note.Lane, 0, Math.Max(0, keyCount - 1));
        if (note.VividType == 30 || note.VividType == 31)
        {
            // Legacy decorations without sub data already went through the
            // whole-lane path; those with sub data start at sub (default 0).
            var start = note.Lane * 4 + (note.VividSubColumn >= 0 ? note.VividSubColumn : 0);
            var width = note.VividSubWidth > 0 ? note.VividSubWidth : 1;
            start = Math.Clamp(start, 0, Math.Max(0, totalSlots - 1));
            width = Math.Clamp(width, 1, Math.Max(1, totalSlots - start));
            var mirrored = totalSlots - (start + width);
            note.Lane = mirrored / 4;
            note.VividSubColumn = mirrored % 4;
            note.VividSubWidth = width;
        }
        else
        {
            var start = lane * 4 + (note.VividSubColumn >= 0 ? note.VividSubColumn : 1);
            var width = note.VividSubWidth > 0 ? note.VividSubWidth : 1;
            start = Math.Clamp(start, 0, Math.Max(0, totalSlots - 1));
            width = Math.Clamp(width, 1, Math.Max(1, totalSlots - start));
            var mirrored = totalSlots - (start + width);
            note.Lane = mirrored / 4;
            note.VividSubColumn = mirrored % 4;
            if (note.VividSubWidth > 0) note.VividSubWidth = width;
        }
        note.IsDraft = false;
        note.DraftColumn = 0;
        return true;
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
