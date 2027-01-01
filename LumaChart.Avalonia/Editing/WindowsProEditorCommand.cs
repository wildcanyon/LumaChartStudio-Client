using LumaChart.Application.Editing;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Models;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;

namespace LumaChart.Avalonia.Editing;

/// <summary>
/// Thin Windows ProEditor mutations. Pointer previews stay immutable; release
/// commits the complete official/draft identity transition as one undo entry.
/// </summary>
public static class WindowsProEditorCommand
{
    private const double BeatEpsilon = 1e-7;

    public static Guid? PlaceTap(
        EditorSession session,
        int workspaceColumn,
        BeatPosition beat,
        ProEditorColumnRange allowedColumns,
        BasicBeatPlacementPolicy placementPolicy,
        int group = 0,
        VividNoteStyle vividStyle = default,
        int vividSubColumn = -1,
        int vividSubWidth = 0) =>
        Place(session, workspaceColumn, beat, null, allowedColumns, placementPolicy, group, RmNoteKind.Tap,
            vividStyle: vividStyle, vividSubColumn: vividSubColumn, vividSubWidth: vividSubWidth);

    public static Guid? PlaceRmFlick(
        EditorSession session,
        int workspaceColumn,
        BeatPosition beat,
        bool right,
        ProEditorColumnRange allowedColumns,
        BasicBeatPlacementPolicy placementPolicy,
        int flickUnits = 1,
        int group = 0)
    {
        if (session.Document.IsRmFree != true)
            throw new InvalidOperationException("只有 RM Free 模式谱面可以放置 RM Flick。");
        var keyCount = session.Document.KeyCount;
        if (!ProEditorWorkspaceGeometry.IsOfficialColumn(workspaceColumn, keyCount))
            throw new InvalidOperationException("Flick 只能放在 RM 主轨道上；该位置位于草稿轨。");
        var maxUnits = RmFreeRules.MaxFlickUnitsAt(keyCount, workspaceColumn, right);
        if (maxUnits < 1 || flickUnits > maxUnits)
            throw new InvalidOperationException(AvaloniaLocalizationCatalog.Format(
                "Flick 方向超出轨道边界：轨道 {0} 向{1}最多允许 {2} 格。",
                workspaceColumn + 1, right ? "右" : "左", maxUnits));
        return Place(
            session,
            workspaceColumn,
            beat,
            null,
            allowedColumns,
            placementPolicy,
            group,
            right ? RmNoteKind.FlickRight : RmNoteKind.FlickLeft,
            flickUnits);
    }

    public static Guid? PlaceHold(
        EditorSession session,
        int workspaceColumn,
        BeatPosition firstBeat,
        BeatPosition secondBeat,
        ProEditorColumnRange allowedColumns,
        BasicBeatPlacementPolicy placementPolicy,
        int group = 0,
        VividNoteStyle vividStyle = default,
        int vividSubColumn = -1,
        int vividSubWidth = 0)
    {
        ArgumentNullException.ThrowIfNull(session);
        var start = ResolveBeat(session, firstBeat, placementPolicy);
        var end = ResolveBeat(session, secondBeat, placementPolicy);
        if (end.CompareTo(start) < 0) (start, end) = (end, start);
        if (end.CompareTo(start) == 0)
            end = BasicChartEditingService.ApplyRelativeMove(
                start,
                new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
        return Place(
            session,
            workspaceColumn,
            start,
            end,
            allowedColumns,
            BasicBeatPlacementPolicy.PreserveAuthoredBeat,
            group,
            RmNoteKind.Slide,
            vividStyle: vividStyle,
            vividSubColumn: vividSubColumn,
            vividSubWidth: vividSubWidth);
    }

    public static int MoveSelection(
        EditorSession session,
        int columnDelta,
        RelativeBeatMove beatMove,
        ProEditorColumnRange allowedColumns,
        IEnumerable<Guid>? noteIds = null,
        IReadOnlySet<int>? hiddenGroups = null,
        long? expectedChangeSerial = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        EnsureEditable(session, "移动");
        if (expectedChangeSerial.HasValue && session.ChangeSerial != expectedChangeSerial.Value)
            throw new InvalidOperationException("Note 移动已按房间最新状态重新同步");
        if (beatMove.Division is < 1 or > 1920)
            throw new ArgumentOutOfRangeException(nameof(beatMove));

        var selectedIds = (noteIds ?? session.Selection).ToHashSet();
        var selected = session.Document.Notes
            .Where(note => selectedIds.Contains(note.Id) &&
                           hiddenGroups?.Contains(note.Group) != true)
            .ToArray();
        if (selected.Length == 0) return 0;

        foreach (var note in selected)
        {
            if (!session.AllowOwnerProtectedEdits && session.IsOwnerProtected(note))
                throw new InvalidOperationException("该 Note 位于房主锁定选区，成员不能拖动");
            var destinationColumn = checked(ProEditorWorkspaceGeometry.GetColumn(note) + columnDelta);
            if (!allowedColumns.Contains(destinationColumn))
                throw new ArgumentOutOfRangeException(nameof(columnDelta), "目标列超出 ProEditor 工作区。");
            var destinationBeat = BasicChartEditingService.ApplyRelativeMove(note.Beat, beatMove);
            var destinationEnd = note.EndBeat.HasValue
                ? BasicChartEditingService.ApplyRelativeMove(note.EndBeat.Value, beatMove)
                : destinationBeat;
            if (destinationBeat.CompareTo(BeatPosition.Zero) < 0)
                throw new InvalidOperationException("移动后的 Beat 不能早于 0。");
            if (!session.AllowOwnerProtectedEdits &&
                session.IntersectsOwnerProtectedRegion(destinationBeat, destinationEnd))
                throw new InvalidOperationException("目标位置位于房主锁定选区，成员不能移动 Note");
        }

        if (columnDelta == 0 && beatMove.Steps == 0) return 0;
        var ids = selected.Select(note => note.Id).ToHashSet();
        var serial = session.ChangeSerial;
        session.Mutate(document =>
        {
            var moveKeyCount = Math.Max(1, document.KeyCount);
            var freeXShift = columnDelta / (double)moveKeyCount;
            foreach (var note in document.Notes.Where(note => ids.Contains(note.Id)))
            {
                var destinationColumn = checked(
                    ProEditorWorkspaceGeometry.GetColumn(note) + columnDelta);
                ApplyWorkspaceColumn(note, destinationColumn, document);
                note.Beat = BasicChartEditingService.ApplyRelativeMove(note.Beat, beatMove);
                if (note.EndBeat.HasValue)
                    note.EndBeat = BasicChartEditingService.ApplyRelativeMove(note.EndBeat.Value, beatMove);
                if (note.BgNodes is { Count: > 0 } bgNodes)
                {
                    foreach (var node in bgNodes)
                    {
                        if (!double.IsFinite(node.Beat)) continue;
                        node.Beat = BasicChartEditingService.ApplyRelativeMove(
                            BeatPosition.FromDouble(node.Beat), beatMove).Value;
                        if (columnDelta != 0)
                        {
                            if (note.BgFreeBounds)
                            {
                                // Free background/multimedia decorations are positioned
                                // by normalized BgStartX/BgEndX, not by their lane column.
                                // Earlier code skipped this branch for BgFreeBounds,
                                // which made Select-tool horizontal dragging a no-op.
                                node.X += freeXShift;
                            }
                            else
                            {
                                node.X += columnDelta / 4.0;
                                node.X = Math.Clamp(node.X, node.Width / 2, 1 - node.Width / 2);
                            }
                        }
                    }
                    note.BgStartX = bgNodes.OrderBy(n => n.Beat).First().X;
                    note.BgEndX = bgNodes.OrderBy(n => n.Beat).Last().X;
                }
                else if (columnDelta != 0 && (note.BgFreeBounds || note.VividType == 40))
                {
                    if (double.IsFinite(note.BgStartX)) note.BgStartX += freeXShift;
                    if (double.IsFinite(note.BgEndX)) note.BgEndX += freeXShift;
                }
                if (note.IsRmNote)
                {
                    var keyCount = document.KeyCount;
                    var newX = RmFreeRules.XForLane(keyCount, Math.Clamp(destinationColumn, 0, Math.Max(0, keyCount - 1)));
                    var deltaX = newX - note.EffectiveRmX(keyCount);
                    note.RmX = newX;
                    if (note.RmSlidePoints is { Count: > 0 })
                    {
                        foreach (var point in note.RmSlidePoints)
                        {
                            var movedBeat = RmBeatBridge.ToBeatPosition(point.Beat);
                            movedBeat = BasicChartEditingService.ApplyRelativeMove(movedBeat, beatMove);
                            point.Beat = RmBeatBridge.ToRmBeat(movedBeat);
                            point.X = RmFreeRules.ClampSlideX(
                                point.X + deltaX, document.Metadata.RmSlideOutOfBoundsEnabled);
                        }
                        note.RmSlidePoints.Sort((left, right) => left.Beat.Ticks.CompareTo(right.Beat.Ticks));
                    }
                }
            }
        });
        return session.ChangeSerial == serial ? 0 : selected.Length;
    }

    private static Guid? Place(
        EditorSession session,
        int workspaceColumn,
        BeatPosition firstBeat,
        BeatPosition? endBeat,
        ProEditorColumnRange allowedColumns,
        BasicBeatPlacementPolicy placementPolicy,
        int group,
        RmNoteKind? requestedRmKind = null,
        int rmFlickUnits = 1,
        VividNoteStyle vividStyle = default,
        int vividSubColumn = -1,
        int vividSubWidth = 0)
    {
        ArgumentNullException.ThrowIfNull(session);
        EnsureEditable(session, "放置");
        if (!allowedColumns.Contains(workspaceColumn))
            throw new ArgumentOutOfRangeException(nameof(workspaceColumn));
        if (group is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(group));

        var start = ResolveBeat(session, firstBeat, placementPolicy);
        BeatPosition? end = endBeat.HasValue
            ? ResolveBeat(session, endBeat.Value, placementPolicy)
            : null;
        VividNoteStyle? vividResolved = null;
        if (session.Document.IsVivid4Ksp)
        {
            var style = vividStyle.Width <= 0 ? VividNoteStyle.Default : vividStyle.Normalized();
            if (end.HasValue)
            {
                // Long tool / drag: keep palette style for hold-like kinds;
                // single/flick/bumper brushes dragged with Long become a hold.
                // Track masks/tints also keep their kind so a dragged strip
                // stays an overlay instead of becoming a playable hold.
                if (style.Kind is not (2 or 10 or 11 or 30 or 31))
                    style = new VividNoteStyle(1, false, false, true);
            }
            else if (style.Kind == 50)
            {
                // Script effect default span: one bar (4 beats) so 时间/曲线/恢复 are visible.
                end = BeatPosition.FromDouble(start.Value + 4);
            }
            else if (style.Kind is 2 or 10 or 11)
            {
                end = BasicChartEditingService.ApplyRelativeMove(
                    start,
                    new RelativeBeatMove(1, Math.Clamp(session.SnapDivision, 1, 1920)));
            }
            if (workspaceColumn >= 0 && workspaceColumn < session.Document.KeyCount)
                workspaceColumn = Math.Clamp(workspaceColumn, 0, Math.Max(0, session.Document.KeyCount - style.Width));
            vividResolved = style;
        }
        if (start.CompareTo(BeatPosition.Zero) < 0) return null;
        if (end.HasValue && end.Value.CompareTo(start) <= 0)
            throw new ArgumentException("LN End Beat 必须晚于 Beat。", nameof(endBeat));
        bool duplicateAtPlacement;
        if (session.Document.IsVivid4Ksp && vividResolved is { } vividPlace)
        {
            var candidateSubColumn = vividSubColumn is >= 0 and <= 3 ? vividSubColumn : 0;
            var candidateWidthQ = vividSubWidth > 0
                ? Math.Clamp(vividSubWidth, 1, 16)
                : Math.Clamp(vividPlace.Width, 1, 4) * 4;
            int ExistingSubColumn(ChartNote note) => note.VividSubColumn is >= 0 and <= 3 ? note.VividSubColumn : 0;
            int ExistingWidthQ(ChartNote note) => note.VividSubWidth > 0
                ? Math.Clamp(note.VividSubWidth, 1, 16)
                : Math.Clamp(note.VividWidth <= 0 ? 1 : note.VividWidth, 1, 4) * 4;
            if (vividPlace.Kind is 30 or 31)
            {
                // Track masks/tints are overlays: they may sit on top of playable
                // notes. Only an identical decal (same kind, cell, range, slots,
                // width and shape) is treated as a duplicate.
                duplicateAtPlacement = session.Document.Notes.Any(note =>
                    !note.IsDraft && note.VividType == vividPlace.Kind &&
                    ProEditorWorkspaceGeometry.GetColumn(note) == workspaceColumn &&
                    note.Beat == start &&
                    Nullable.Equals(note.EndBeat, end) &&
                    ExistingSubColumn(note) == candidateSubColumn &&
                    ExistingWidthQ(note) == candidateWidthQ &&
                    note.VividDirection == vividPlace.Direction);
            }
            else
            {
                // 16K sub-column / width are part of identity: adjacent keys in
                // the same lane do not block each other. OOB columns included.
                duplicateAtPlacement = session.Document.Notes.Any(note =>
                    !note.IsDraft && !note.VividBackground &&
                    note.VividType is not (30 or 31) &&
                    ProEditorWorkspaceGeometry.GetColumn(note) == workspaceColumn &&
                    note.Beat == start &&
                    Nullable.Equals(note.EndBeat, end) &&
                    ExistingSubColumn(note) == candidateSubColumn &&
                    ExistingWidthQ(note) == candidateWidthQ &&
                    vividPlace.Kind != 10);
            }
        }
        else
        {
            duplicateAtPlacement = session.Document.Notes.Any(note =>
                ProEditorWorkspaceGeometry.GetColumn(note) == workspaceColumn &&
                Math.Abs(note.Beat.Value - start.Value) <= BeatEpsilon);
        }
        if (duplicateAtPlacement)
            return null;
        if (!session.AllowOwnerProtectedEdits &&
            session.IntersectsOwnerProtectedRegion(start, end ?? start))
            throw new InvalidOperationException("该位置位于房主锁定选区，成员不能放置 Note");

        var id = Guid.NewGuid();
        session.Mutate(document =>
        {
            var note = new ChartNote
            {
                Id = id,
                Beat = start,
                EndBeat = end,
                Group = group
            };
            ApplyWorkspaceColumn(note, workspaceColumn, document);
            if (document.IsRmFree && requestedRmKind.HasValue)
            {
                var keyCount = document.KeyCount;
                var x = RmFreeRules.XForLane(keyCount, Math.Clamp(note.Lane, 0, Math.Max(0, keyCount - 1)));
                note.RmX = x;
                note.RmKind = requestedRmKind.Value;
                note.RmFlickUnits = Math.Clamp(rmFlickUnits, 1, 9);
                if (requestedRmKind.Value == RmNoteKind.Slide)
                {
                    note.RmSlidePoints = [];
                    if (note.EndBeat.HasValue && note.EndBeat.Value.CompareTo(note.Beat) > 0)
                    {
                        note.RmSlidePoints.Add(new RmSlidePoint
                        {
                            Beat = RmBeatBridge.ToRmBeat(note.EndBeat.Value),
                            X = x
                        });
                    }
                    else
                    {
                        note.RmKind = RmNoteKind.Slide;
                        note.EndBeat = null;
                    }
                }
            }
            if (document.IsVivid4Ksp)
            {
                var style = vividResolved ?? VividNoteStyle.Default;
                note.VividType = style.Kind;
                note.VividWidth = style.Width;
                note.VividStrict = style.Strict;
                note.VividMine = style.Mine;
                note.VividColor = style.Color;
                note.VividScriptEffect = style.ScriptEffect ?? "";
                note.VividSideColor = style.SideColor;
                note.VividPlaySound = style.PlaySound;
                note.VividOpacity = style.Opacity;
                note.VividDirection = style.Direction;
                note.VividAngle = style.Angle;
                note.VividCurve = style.Curve;
                note.VividFlickGlobalColor = style.FlickGlobalColor;
                note.VividShowExLabel = style.ShowExLabel;
                note.VividNoOutline = style.NoOutline;
                note.VividAngle = style.Kind is 10 or 30 or 31 or 40 ? style.Angle : 0;
                note.VividCurve = style.Kind is 10 or 30 or 31 or 40 ? style.Curve : 0;
                if (style.Kind == 10)
                {
                    var fallbackCenter = (note.Lane + style.Width / 2.0) / 4.0;
                    note.BgStartX = fallbackCenter;
                    note.BgEndX = fallbackCenter;
                    note.BgStartWidth = style.Width / 4.0;
                    note.BgEndWidth = style.Width / 4.0;
                    note.BgCurveBefore = style.BgBeforeCurve;
                    note.BgCurveAfter = style.BgAfterCurve;
                    note.BgWaveDensity = style.BgWaveDensity;
                    note.BgAmpBefore = style.BgAmpBefore;
                    note.BgAmpAfter = style.BgAmpAfter;
                    note.BgFreeBounds = style.BgFreeBounds;
                }
                if (style.Kind is 30 or 31 && style.Curve is >= 7 and <= 8)
                {
                    note.BgWaveDensity = style.BgWaveDensity;
                    note.BgAmpBefore = style.BgAmpBefore;
                    note.BgAmpAfter = style.BgAmpAfter;
                }
            }
            document.Notes.Add(note);
        });
        if (!session.Document.Notes.Any(note => note.Id == id)) return null;
        session.Selection.Clear();
        session.Selection.Add(id);
        return id;
    }

    private static void ApplyWorkspaceColumn(ChartNote note, int column, ChartDocument document)
    {
        var keyCount = Math.Max(1, document.KeyCount);
        if (ProEditorWorkspaceGeometry.IsOfficialColumn(column, keyCount))
        {
            note.OverflowColumn = 0;
            note.IsDraft = false;
            note.DraftColumn = 0;
            note.Lane = column;
            return;
        }
        if (document.IsVivid4Ksp &&
            column >= -VividChartData.MaxOverflowColumnsPerSide &&
            column <= keyCount + VividChartData.MaxOverflowColumnsPerSide - 1)
        {
            // Real OOB notes must use the persistent OverflowColumn, not the
            // editor-only DraftColumn. Persist every workspace OOB column even
            // when the defining segment was later edited/moved, otherwise a
            // save/reopen silently drops the note back onto the main track.
            note.OverflowColumn = column;
            note.IsDraft = false;
            note.DraftColumn = 0;
            note.Lane = ((column % keyCount) + keyCount) % keyCount;
            return;
        }
        ProEditorWorkspaceGeometry.ApplyColumn(note, column, keyCount);
    }

    private static BeatPosition ResolveBeat(
        EditorSession session,
        BeatPosition beat,
        BasicBeatPlacementPolicy placementPolicy) => placementPolicy switch
    {
        BasicBeatPlacementPolicy.SnapToCurrentSubdivision =>
            beat.Snap(Math.Clamp(session.SnapDivision, 1, 1920)),
        BasicBeatPlacementPolicy.PreserveAuthoredBeat => beat,
        _ => throw new ArgumentOutOfRangeException(nameof(placementPolicy))
    };

    private static void EnsureEditable(EditorSession session, string operation)
    {
        if (session.IsReadOnly)
            throw new InvalidOperationException(AvaloniaLocalizationCatalog.Format("当前谱面为只读状态，不能{0} Note", operation));
        if (!session.CanEditNotes)
            throw new InvalidOperationException(AvaloniaLocalizationCatalog.Format("当前权限不能{0} Note", operation));
    }
}
