using LumaChart.Core.Localization;
using LumaChart.Core.Models;
using LumaChart.Core.Vivid;
using LumaChart.RmFree.Core;

namespace LumaChart.Core.Validation;

public enum ChartIssueKind
{
    OverlappingNotes,
    CrossingLongNotes,
    OutOfBounds
}

public sealed record ChartIssue(
    ChartIssueKind Kind,
    BeatPosition Beat,
    int Lane,
    IReadOnlyList<Guid> NoteIds,
    string Message);

/// <summary>
/// Checks structural errors that make a fixed-lane mania chart ambiguous to play.
/// Draft notes are intentionally excluded because they are not exported as playable notes.
/// </summary>
public static class ChartValidator
{
    private const double Epsilon = 1e-7;

    public static IReadOnlyList<ChartIssue> Validate(ChartDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.IsRmFree) return ValidateRmFree(document);
        if (document.IsVivid4Ksp) return ValidateVivid(document);
        var issues = new List<ChartIssue>();

        foreach (var laneGroup in document.Notes.Where(note => !note.IsDraft)
                     .GroupBy(note => note.Lane).OrderBy(group => group.Key))
        {
            var notes = laneGroup.OrderBy(note => note.Beat.Value)
                .ThenBy(note => note.EndBeat?.Value ?? note.Beat.Value).ToArray();
            for (var leftIndex = 0; leftIndex < notes.Length; leftIndex++)
            {
                var left = notes[leftIndex];
                var leftEnd = left.EndBeat?.Value ?? left.Beat.Value;
                for (var rightIndex = leftIndex + 1; rightIndex < notes.Length; rightIndex++)
                {
                    var right = notes[rightIndex];
                    if (right.Beat.Value > leftEnd + Epsilon &&
                        right.Beat.Value > left.Beat.Value + Epsilon) break;

                    var rightEnd = right.EndBeat?.Value ?? right.Beat.Value;
                    var sameStart = Math.Abs(left.Beat.Value - right.Beat.Value) <= Epsilon;
                    var tapInsideHold = (!left.IsHold && right.IsHold &&
                                         left.Beat.Value > right.Beat.Value + Epsilon && left.Beat.Value < rightEnd - Epsilon) ||
                                        (!right.IsHold && left.IsHold &&
                                         right.Beat.Value > left.Beat.Value + Epsilon && right.Beat.Value < leftEnd - Epsilon);
                    var holdOverlap = left.IsHold && right.IsHold &&
                                      right.Beat.Value < leftEnd - Epsilon && left.Beat.Value < rightEnd - Epsilon;

                    if (left.IsHold && right.IsHold && holdOverlap && !sameStart &&
                        right.Beat.Value < leftEnd - Epsilon && leftEnd < rightEnd - Epsilon)
                    {
                        issues.Add(new ChartIssue(ChartIssueKind.CrossingLongNotes,
                            right.Beat, laneGroup.Key, [left.Id, right.Id],
                            LocalizationCatalog.Format("第 {0} 轨的两个 LN 发生交叉", laneGroup.Key + 1)));
                    }
                    else if (sameStart || tapInsideHold || holdOverlap)
                    {
                        var beat = left.Beat.Value >= right.Beat.Value ? left.Beat : right.Beat;
                        issues.Add(new ChartIssue(ChartIssueKind.OverlappingNotes,
                            beat, laneGroup.Key, [left.Id, right.Id],
                            LocalizationCatalog.Format("第 {0} 轨存在重叠 Note", laneGroup.Key + 1)));
                    }
                }
            }
        }

        return issues.OrderBy(issue => issue.Beat.Value).ThenBy(issue => issue.Lane).ToArray();
    }

    /// <summary>
    /// 4KSP permits wide/overlapping decorations and partially overlapping
    /// spans. Only two playable notes with identical beat, end, start lane and
    /// width are "completely overlapping"; everything else is allowed.
    /// </summary>
    private static IReadOnlyList<ChartIssue> ValidateVivid(ChartDocument document)
    {
        var issues = new List<ChartIssue>();
        // Vivid/SDVX arcs (20/22) are beams: they may cross or partially overlap
        // other notes and each other. Only an identical beam geometry is a
        // "completely overlapping" duplicate.
        foreach (var group in document.Notes
                     .Where(note => !note.IsDraft && !note.VividBackground && note.VividType is 20 or 22)
                     .GroupBy(note => (
                         note.Beat,
                         End: note.EndBeat,
                         Type: note.VividType ?? 0,
                         Overflow: note.OverflowColumn,
                         X0: Math.Round(double.IsFinite(note.BgStartX) ? note.BgStartX : 0, 4),
                         X1: Math.Round(double.IsFinite(note.BgEndX) ? note.BgEndX : 0, 4),
                         Width: Math.Round(note.SdvxWidthLanes, 2),
                         Curve: note.VividType == 22 ? VividNoteStyle.NormalizeArcCurveType(note.SdvxCurveType) : ""))
                     .Where(group => group.Count() > 1)
                     .OrderBy(group => group.Key.Beat.Value))
        {
            var first = group.First();
            issues.Add(new ChartIssue(
                ChartIssueKind.OverlappingNotes,
                group.Key.Beat,
                first.OverflowColumn != 0 ? first.OverflowColumn : first.Lane,
                group.Select(note => note.Id).ToArray(),
                $"第 {group.Key.Beat} 存在完全重叠的音弧/Arc（同起止拍、同起止 X、同宽与同曲线才判定；普通交叉与部分重叠不算）"));
        }

        // Ordinary playable notes + masks/tints. The horizontal key uses actual
        // quarter-lane placement: in 16K mode adjacent keys have different
        // sub-columns/widths and must not be reported as completely overlapping.
        // OOB notes are included (same OOB column + beat + slots + width).
        foreach (var group in document.Notes
                     .Where(note => !note.IsDraft && !note.VividBackground &&
                                    note.VividType is not (20 or 22 or 23))
                     .Select(note => new
                     {
                         Note = note,
                         StartSlot = note.OverflowColumn != 0
                             ? (note.VividSubColumn is >= 0 and <= 3 ? note.VividSubColumn : 0)
                             : note.Lane * 4 +
                               (note.VividSubColumn is >= 0 and <= 3 ? note.VividSubColumn : 0),
                         WidthQ = note.VividSubWidth > 0
                             ? Math.Clamp(note.VividSubWidth, 1, 16)
                             : Math.Clamp(note.VividWidth <= 0 ? 1 : note.VividWidth, 1, 4) * 4
                     })
                     .GroupBy(item => (
                         item.Note.Beat,
                         End: item.Note.EndBeat,
                         Overflow: item.Note.OverflowColumn,
                         item.StartSlot,
                         item.WidthQ))
                     .Where(group => group.Count() > 1)
                     .OrderBy(group => group.Key.Beat.Value))
        {
            var first = group.First().Note;
            var lane = group.Key.Overflow != 0 ? group.Key.Overflow : first.Lane;
            issues.Add(new ChartIssue(
                ChartIssueKind.OverlappingNotes,
                group.Key.Beat,
                lane,
                group.Select(item => item.Note.Id).ToArray(),
                group.Key.Overflow != 0
                    ? $"超界列 {group.Key.Overflow}（槽位 {group.Key.StartSlot}，宽 {group.Key.WidthQ}/4 轨）在 {group.Key.Beat} 存在完全重叠 Note"
                    : $"第 {lane + 1} 轨（槽位 {group.Key.StartSlot}，宽 {group.Key.WidthQ}/4 轨）在 {group.Key.Beat} 存在完全重叠 Note（部分重叠与背景装饰不算）"));
        }

        // Sky notes (VividType 23) are free-X notes: they ignore all lane/other-note
        // overlap rules, and only count as overlapping when beat + free X + width
        // are all identical (completely overlapping). OOB sky notes are included.
        foreach (var group in document.Notes
                     .Where(note => !note.IsDraft && note.VividType == 23)
                     .GroupBy(note => (
                         note.Beat,
                         Overflow: note.OverflowColumn,
                         X: Math.Round(double.IsFinite(note.BgStartX) ? note.BgStartX : (note.Lane + 0.5) / 4.0, 4),
                         Width: Math.Round(note.SdvxWidthLanes, 2)))
                     .Where(group => group.Count() > 1)
                     .OrderBy(group => group.Key.Beat.Value)
                     .ThenBy(group => group.Key.X))
        {
            issues.Add(new ChartIssue(
                ChartIssueKind.OverlappingNotes,
                group.Key.Beat,
                Math.Clamp((int)Math.Floor(group.Key.X * 4), 0, 3),
                group.Select(note => note.Id).ToArray(),
                $"第 {group.Key.Beat} 的 X={group.Key.X:0.####} 存在完全重叠的天键（其它天键/普通音符重叠不参与判定）"));
        }
        return issues.OrderBy(issue => issue.Beat.Value).ThenBy(issue => issue.Lane).ToArray();
    }

    /// <summary>
    /// Free RM notes live at free x positions and slides legitimately cross
    /// lanes, so fixed-lane LN overlap/crossing rules do not apply. The one
    /// structural error is two note heads sharing the exact same beat and free
    /// x, which Malody's RM editor also refuses to create.
    /// </summary>
    private static IReadOnlyList<ChartIssue> ValidateRmFree(ChartDocument document)
    {
        var keyCount = document.KeyCount is 4 or 5 or 6 ? document.KeyCount : 4;
        var issues = new List<ChartIssue>();
        foreach (var group in document.Notes
                     .Where(note => !note.IsDraft)
                     .GroupBy(note => (note.Beat, X: note.EffectiveRmX(keyCount)))
                     .Where(group => group.Count() > 1)
                     .OrderBy(group => group.Key.Beat.Value)
                     .ThenBy(group => group.Key.X))
        {
            var lane = RmFreeRules.LaneAtX(keyCount, group.Key.X);
            issues.Add(new ChartIssue(
                ChartIssueKind.OverlappingNotes,
                group.Key.Beat,
                lane,
                group.Select(note => note.Id).ToArray(),
                $"X={group.Key.X} 的同一拍 {group.Key.Beat} 存在完全重叠 Note（折线身体交叉不算重叠）"));
        }

        // Direction bounds: a Flick's arrow must end inside the 0..255 track,
        // and every polyline waypoint must stay inside it. Crossing slide
        // bodies remain legal; only heads participate in duplicate overlap.
        var spacing = RmFreeRules.LaneSpacing(keyCount);
        foreach (var note in document.Notes.Where(note => !note.IsDraft).OrderBy(note => note.Beat.Value))
        {
            var headX = note.EffectiveRmX(keyCount);
            var lane = RmFreeRules.LaneAtX(keyCount, headX);
            if (note.RmKind is RmNoteKind.FlickLeft or RmNoteKind.FlickRight)
            {
                var direction = note.RmKind == RmNoteKind.FlickRight ? 1 : -1;
                var units = Math.Clamp(note.RmFlickUnits, 1, 9);
                var targetX = headX + direction * units * spacing;
                if (targetX < RmFreeRules.MinX - 1e-6 || targetX > RmFreeRules.MaxX + 1e-6)
                {
                    issues.Add(new ChartIssue(
                        ChartIssueKind.OutOfBounds,
                        note.Beat,
                        lane,
                        [note.Id],
                        $"Flick 方向超出轨道边界：X={headX} 向{(direction > 0 ? "右" : "左")} {units} 格，目标 X={targetX:0.##}（允许 0–255）"));
                }
            }
            else if (note.RmKind == RmNoteKind.Slide && note.RmSlidePoints is { Count: > 0 } points)
            {
                var slideOob = document.Metadata.RmSlideOutOfBoundsEnabled;
                for (var index = 0; index < points.Count; index++)
                {
                    if (RmFreeRules.IsSlideXAllowed(points[index].X, slideOob)) continue;
                    issues.Add(new ChartIssue(
                        ChartIssueKind.OutOfBounds,
                        RmBeatBridge.ToBeatPosition(points[index].Beat),
                        lane,
                        [note.Id],
                        slideOob
                            ? $"折线第 {index + 1} 个折点 X={points[index].X} 超出折线超界允许范围（{RmFreeRules.SlideOobMinX}–{RmFreeRules.SlideOobMaxX}）"
                            : $"折线第 {index + 1} 个折点 X={points[index].X} 超出 0–255 轨道边界"));
                }
            }
        }
        return issues
            .OrderBy(issue => issue.Beat.Value)
            .ThenBy(issue => issue.Lane)
            .ThenBy(issue => issue.Kind)
            .ToArray();
    }
}
