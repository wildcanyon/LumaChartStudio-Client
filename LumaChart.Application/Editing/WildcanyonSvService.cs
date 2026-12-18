using LumaChart.Core.Effects;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Application.Editing;

public enum WildcanyonChartMode
{
    Key,
    RmFree,
    Vivid4Ksp
}

public sealed record WildcanyonApplyResult(
    bool Applied,
    WildcanyonChartMode Mode,
    int Added,
    int Removed,
    string Message);

/// <summary>
/// Applies a wildcanyonSV (Scroll Studio port) generator to the editor session.
/// Key / RM charts get Timing Effect rows (scroll / jump / hs) like MalodyV;
/// 4KSP charts translate pure-scroll templates into VSM velocity points, because
/// the 4KSP .vsc export only carries BPM timing rows.
/// </summary>
public static class WildcanyonSvService
{
    public static WildcanyonChartMode DetectMode(ChartDocument document) =>
        document.IsVivid4Ksp ? WildcanyonChartMode.Vivid4Ksp
        : document.IsRmFree ? WildcanyonChartMode.RmFree
        : WildcanyonChartMode.Key;

    public static (double First, double Last, bool FromSelection) ResolveRange(EditorSession session, double currentBeat)
    {
        ArgumentNullException.ThrowIfNull(session);
        var document = session.Document;
        double first = double.PositiveInfinity, last = double.NegativeInfinity;
        if (session.Selection.Count > 0)
        {
            foreach (var note in document.Notes)
            {
                if (!session.Selection.Contains(note.Id)) continue;
                first = Math.Min(first, note.Beat.Value);
                last = Math.Max(last, note.Beat.Value);
                if (note.EndBeat is { } end) last = Math.Max(last, end.Value);
            }
        }
        if (double.IsInfinity(first) || double.IsInfinity(last))
        {
            first = Math.Max(0, double.IsFinite(currentBeat) ? currentBeat : 0);
            return (first, first + 1, false);
        }
        if (Math.Abs(last - first) < 1e-9) last = first + 1;
        return (first, last, true);
    }

    /// <summary>Selected note heads (unique, sorted) — what Scroll Studio calls selectedNoteHeads.</summary>
    public static List<double> SelectedNoteHeads(EditorSession session)
    {
        var result = new List<double>();
        if (session.Selection.Count == 0) return result;
        foreach (var note in session.Document.Notes)
        {
            if (!session.Selection.Contains(note.Id) || note.IsDraft) continue;
            result.Add(note.Beat.Value);
        }
        result.Sort();
        for (var i = result.Count - 1; i > 0; i--)
            if (WildcanyonTarget.Near(result[i], result[i - 1])) result.RemoveAt(i);
        return result;
    }

    public static WildcanyonApplyResult Apply(
        EditorSession session,
        Action<WildcanyonTarget> generate,
        double currentBeat,
        string? label = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(generate);
        var document = session.Document;
        var mode = DetectMode(document);
        if (session.IsReadOnly)
            return new(false, mode, 0, 0, "当前谱面为只读状态，未写入。");
        if (!session.CanEditTiming)
            return new(false, mode, 0, 0, "当前没有编辑 Timing / Effect 的权限，未写入。");

        var timingMap = new TimingMap(document.Timing);
        var (a, b, _) = ResolveRange(session, currentBeat);
        var workingTiming = document.Timing.Select(t => t.Clone()).ToList();
        var heads = SelectedNoteHeads(session);
        var target = new WildcanyonTarget(a, b, workingTiming,
            beat => timingMap.BpmAt(WildcanyonTarget.BeatPos(Math.Clamp(beat, 0, 1_000_000))), heads);
        try
        {
            generate(target);
        }
        catch (Exception exception)
        {
            return new(false, mode, 0, 0, "生成失败：" + exception.Message);
        }
        if (target.Failed)
            return new(false, mode, 0, 0, target.Message ?? "生成失败。");
        var message = target.Message ?? "已生成";

        if (mode == WildcanyonChartMode.Vivid4Ksp)
        {
            if (target.UsedJump || target.UsedHs)
                return new(false, mode, 0, 0, "4KSP 目前只支持纯 scroll 模板（会写成 VSM velocity）；该效果需要 jump / hs，未写入。");
            if (document.Vivid == null)
                return new(false, mode, 0, 0, "当前 4KSP 谱面缺少 Vivid 数据。");
            var scrollRows = workingTiming
                .Where(t => t.Effect == TimingEffectKind.Scroll &&
                            t.Beat.Value >= a - 1e-9 && t.Beat.Value < b - 1e-9)
                .OrderBy(t => t.Beat.Value)
                .ToList();
            if (scrollRows.Count == 0)
                return new(false, mode, 0, 0, "模板没有生成可写入的 scroll 行。");
            var vsm = VsmText.Parse(document.Vivid.VsmRaw, timingMap, "vsm");
            var removed = vsm.Mods.RemoveAll(m =>
            {
                if (m.ModName != VsmSvFile.VelocityModName) return false;
                var beat = timingMap.MillisecondsToBeat(Math.Clamp(m.Time, 0, 1e12)).Value;
                return beat >= a - 1e-4 && beat < b - 1e-4;
            });
            var added = 0;
            foreach (var row in scrollRows)
            {
                var beat = row.Beat.Value;
                var ms = timingMap.BeatToMilliseconds(WildcanyonTarget.BeatPos(beat));
                vsm.Mods.Add(VsmSvFile.CreatePoint(ms, row.EffectValue));
                added++;
            }
            vsm.Mods = vsm.Mods.OrderBy(m => m.Time).ToList();
            var raw = VsmText.Serialize(vsm, timingMap);
            session.Mutate(doc =>
            {
                if (doc.Vivid == null) doc.Vivid = VividChartData.CreateDefault(doc);
                doc.Vivid.VsmRaw = raw;
            });
            if (session.Document.Vivid?.VsmRaw != raw)
                return new(false, mode, 0, 0, "写回被拒绝（只读或权限不足）。");
            return new(true, mode, added, removed,
                message + $"｜4KSP：写入 {added} 段 velocity（替换 {removed} 段）");
        }

        int CountIn(IEnumerable<TimingEvent> list) => list.Count(t =>
            t.Effect.HasValue && t.Beat.Value >= a - 1e-9 && t.Beat.Value < b - 1e-9);
        var before = CountIn(document.Timing);
        var after = CountIn(workingTiming);
        var addedRows = Math.Max(0, after - before);
        var removedRows = Math.Max(0, before - after);
        session.Mutate(doc =>
        {
            doc.Timing = workingTiming;
        });
        var modeLabel = mode == WildcanyonChartMode.RmFree ? "RM" : "Key";
        return new(true, mode, addedRows, removedRows,
            message + $"｜{modeLabel}：区间 {a:0.###}→{b:0.###} 拍，Effect {before}→{after} 行");
    }
}
