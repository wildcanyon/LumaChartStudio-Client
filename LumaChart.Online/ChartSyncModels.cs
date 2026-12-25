using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LumaChart.Core.Editing;
using LumaChart.Core.Models;
using LumaChart.RmFree.Core;

namespace LumaChart.Online;

public sealed record OnlineSyncBeat(int Bar, int Numerator, int Denominator);

public sealed record OnlineChartMetadata(
    string Title,
    string TitleOriginal,
    string Artist,
    string ArtistOriginal,
    string Creator,
    string Version,
    string AudioFile,
    string CoverFile,
    string BackgroundFile,
    int PreviewTime,
    double OverallDifficulty,
    double HpDrainRate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Bpm = null);

public sealed record OnlineChartNote(
    Guid Id,
    int Lane,
    OnlineSyncBeat Beat,
    OnlineSyncBeat? EndBeat,
    string? Sound,
    int Volume,
    int Group,
    bool IsDraft,
    int DraftColumn,
    string? UnknownJson,
    long CreatorUserId);

public sealed record OnlineChartTiming(
    Guid Id,
    OnlineSyncBeat Beat,
    double? Bpm,
    double Delay,
    int? Effect,
    double EffectValue,
    string EffectValueText,
    string EffectFieldName,
    string? UnknownJson,
    long CreatorUserId);

public sealed record OnlineChartLock(
    Guid Id,
    OnlineSyncBeat StartBeat,
    OnlineSyncBeat EndBeat,
    int StartLane,
    int EndLane,
    long OwnerUserId);

public sealed record OnlineChartLockRange(
    OnlineSyncBeat StartBeat,
    OnlineSyncBeat EndBeat);

public sealed record InitializeOnlineChartRequest(
    int KeyCount,
    IReadOnlyList<OnlineChartNote> Notes,
    IReadOnlyList<OnlineChartTiming> Timing,
    OnlineChartMetadata? Metadata = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<OnlineChartLockRange>? InitialLocks = null);

public sealed record OnlineChartOperationBatch(
    long BaseRevision,
    IReadOnlyList<OnlineChartNote> UpsertNotes,
    IReadOnlyList<Guid> DeleteNoteIds,
    IReadOnlyList<OnlineChartTiming> UpsertTiming,
    IReadOnlyList<Guid> DeleteTimingIds,
    Guid OperationId = default,
    OnlineChartMetadata? Metadata = null,
    int? KeyCount = null)
{
    [JsonIgnore]
    public bool IsEmpty => UpsertNotes.Count == 0 && DeleteNoteIds.Count == 0 &&
                           UpsertTiming.Count == 0 && DeleteTimingIds.Count == 0 &&
                           Metadata == null && KeyCount == null;
}

public sealed record OnlineChartSnapshot(
    long Revision,
    int KeyCount,
    IReadOnlyList<OnlineChartNote> Notes,
    IReadOnlyList<OnlineChartTiming> Timing,
    IReadOnlyList<OnlineChartLock> Locks,
    OnlineChartMetadata? Metadata = null);

public sealed record AppliedOnlineChartOperation(
    long Revision,
    long ActorUserId,
    OnlineChartOperationBatch Batch,
    DateTimeOffset CreatedAt);

public sealed record OnlineChartDelta(
    long CurrentRevision,
    IReadOnlyList<AppliedOnlineChartOperation> Operations,
    IReadOnlyList<OnlineChartLock> Locks,
    bool HasMore,
    long? AuthoritativeBaselineRevision = null,
    bool RequiresFullSnapshot = false);

public sealed record OnlineChartApplyResult(
    OnlineChartSnapshot Snapshot,
    AppliedOnlineChartOperation? AppliedOperation = null);

public sealed record OnlineChartSavedSnapshot(
    Guid Id,
    string Name,
    long SourceRevision,
    long CreatorUserId,
    string CreatorDisplayName,
    int NoteCount,
    int TimingCount,
    bool IsAutomatic,
    DateTimeOffset CreatedAt);

public sealed record OnlineChartRollbackResult(
    OnlineChartSnapshot Snapshot,
    OnlineChartSavedSnapshot RestoredSnapshot,
    Guid SafetySnapshotId);

public sealed record OnlineToggleChartLockRequest(
    OnlineSyncBeat StartBeat,
    OnlineSyncBeat EndBeat);

public sealed record OnlineToggleChartLockSelectionRequest(
    IReadOnlyList<OnlineChartLockRange> Ranges);

public sealed record OnlineToggleChartLockSelectionResult(
    bool IsUnlock,
    IReadOnlyList<OnlineChartLock> Locks);

public sealed record OnlineCreateChartSnapshotRequest(string? Name);

public sealed record OnlineRollbackChartSnapshotRequest(Guid OperationId);

public static class OnlineChartSyncCodec
{
    public static InitializeOnlineChartRequest CreateInitializeRequest(ChartDocument document) =>
        CreateInitializeRequest(document, null);

    public static InitializeOnlineChartRequest CreateInitializeRequest(
        ChartDocument document,
        IEnumerable<OnlineChartLockRange>? initialLocks)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new InitializeOnlineChartRequest(
            document.KeyCount,
            document.Notes.Select(ToOnline).ToArray(),
            document.Timing.Select(ToOnline).ToArray(),
            ToOnline(document.Metadata),
            initialLocks?.Select(item => item ??
                    throw new ArgumentException("Initial lock ranges cannot contain null values.", nameof(initialLocks)))
                .ToArray());
    }

    public static OnlineChartLockRange CreateLockRange(BeatPosition startBeat, BeatPosition endBeat) =>
        new(ToOnline(startBeat), ToOnline(endBeat));

    public static OnlineChartOperationBatch CreateBatch(
        long baseRevision,
        ChartDocument baseline,
        ChartDocument current) =>
        CreateBatch(baseRevision, baseline, current, Guid.NewGuid());

    /// <summary>
    /// Creates a batch with a caller-supplied operation identifier. Pure state
    /// reducers use this overload so the identifier source remains injectable and
    /// no random value is produced while reducing state.
    /// </summary>
    public static OnlineChartOperationBatch CreateBatch(
        long baseRevision,
        ChartDocument baseline,
        ChartDocument current,
        Guid operationId)
    {
        var oldNotes = baseline.Notes.ToDictionary(note => note.Id, ToOnline);
        var newNotes = current.Notes.ToDictionary(note => note.Id, ToOnline);
        var upsertNotes = newNotes
            .Where(pair => !oldNotes.TryGetValue(pair.Key, out var old) || old != pair.Value)
            .Select(pair => pair.Value).ToArray();
        var deleteNoteIds = oldNotes.Keys.Where(id => !newNotes.ContainsKey(id)).ToArray();

        var oldTiming = baseline.Timing.ToDictionary(item => item.Id, ToOnline);
        var newTiming = current.Timing.ToDictionary(item => item.Id, ToOnline);
        var upsertTiming = newTiming
            .Where(pair => !oldTiming.TryGetValue(pair.Key, out var old) || old != pair.Value)
            .Select(pair => pair.Value).ToArray();
        var deleteTimingIds = oldTiming.Keys.Where(id => !newTiming.ContainsKey(id)).ToArray();
        var metadata = ToOnline(baseline.Metadata) == ToOnline(current.Metadata)
            ? null
            : ToOnline(current.Metadata);
        int? keyCount = baseline.KeyCount == current.KeyCount ? null : current.KeyCount;
        return new OnlineChartOperationBatch(
            Math.Max(0, baseRevision), upsertNotes, deleteNoteIds, upsertTiming, deleteTimingIds,
            operationId, metadata, keyCount);
    }

    public static ChartDocument CreateCanonicalDocument(ChartDocument template, OnlineChartSnapshot snapshot)
    {
        var result = template.Clone();
        result.KeyCount = snapshot.KeyCount;
        result.Notes = snapshot.Notes.Select(FromOnline).ToList();
        result.Timing = snapshot.Timing.Select(FromOnline).ToList();
        if (snapshot.Metadata != null)
            result.Metadata = FromOnline(snapshot.Metadata, FirstValidBpm(result.Timing));
        result.Normalize();
        return result;
    }

    public static ChartDocument ApplyOperations(ChartDocument baseline, IEnumerable<AppliedOnlineChartOperation> operations)
    {
        var result = baseline.Clone();
        foreach (var operation in operations.OrderBy(item => item.Revision)) ApplyBatch(result, operation.Batch);
        result.Normalize();
        return result;
    }

    public static ChartDocument MergePendingLocalChanges(
        ChartDocument serverCanonical,
        ChartDocument requestDocument,
        ChartDocument currentDocument) =>
        CollaborationDocumentMergePolicy.ReapplyChangesAfterAcknowledgedRequest(
            serverCanonical, requestDocument, currentDocument);

    public static IReadOnlyList<OwnerProtectedRegion> ToOwnerRegions(IEnumerable<OnlineChartLock> locks) =>
        locks.Select(ToOwnerRegion).ToArray();

    private static OwnerProtectedRegion ToOwnerRegion(OnlineChartLock item)
    {
        var start = FromOnline(item.StartBeat);
        var end = FromOnline(item.EndBeat);
        if (end.CompareTo(start) < 0) (start, end) = (end, start);

        // Current servers use full-width lane sentinels and exact, end-exclusive
        // rational Beat ranges. Only old lane rectangles need compatibility
        // expansion to whole measures; expanding a current full-width lock would
        // protect beats that the owner never selected.
        var isCurrentFormat = item.StartLane <= -64 && item.EndLane >= 81 &&
                              end.CompareTo(start) > 0;
        if (!isCurrentFormat)
        {
            start = new BeatPosition(start.Bar / 4 * 4, 0, 1);
            end = new BeatPosition(checked((end.Bar / 4 + 1) * 4), 0, 1);
        }
        return new OwnerProtectedRegion(item.Id, start, end);
    }

    private static void ApplyBatch(ChartDocument document, OnlineChartOperationBatch batch)
    {
        if (batch.Metadata != null) document.Metadata = FromOnline(batch.Metadata, document.Metadata.Bpm);
        if (batch.KeyCount.HasValue) document.KeyCount = Math.Clamp(batch.KeyCount.Value, 1, 18);
        var deleteNotes = batch.DeleteNoteIds.ToHashSet();
        document.Notes.RemoveAll(note => deleteNotes.Contains(note.Id));
        var notes = document.Notes.ToDictionary(note => note.Id);
        foreach (var value in batch.UpsertNotes)
        {
            var note = FromOnline(value);
            if (notes.TryGetValue(note.Id, out var existing))
            {
                var index = document.Notes.IndexOf(existing);
                if (index >= 0) document.Notes[index] = note;
                else document.Notes.Add(note);
            }
            else document.Notes.Add(note);
            notes[note.Id] = note;
        }

        var deleteTiming = batch.DeleteTimingIds.ToHashSet();
        document.Timing.RemoveAll(item => deleteTiming.Contains(item.Id));
        var timing = document.Timing.ToDictionary(item => item.Id);
        foreach (var value in batch.UpsertTiming)
        {
            var item = FromOnline(value);
            if (timing.TryGetValue(item.Id, out var existing)) CopyTiming(item, existing);
            else
            {
                document.Timing.Add(item);
                timing[item.Id] = item;
            }
        }
    }

    private static OnlineChartNote ToOnline(ChartNote note) => new(
        note.Id,
        note.Lane,
        ToOnline(note.Beat),
        note.EndBeat.HasValue ? ToOnline(note.EndBeat.Value) : null,
        note.Sound,
        note.Volume,
        note.Group,
        note.IsDraft,
        note.DraftColumn,
        PackUnknownWithLumaState(note),
        note.OnlineCreatorUserId);

    private const string LumaStateKey = "__lumaOnlineNoteState";

    /// <summary>
    /// The room protocol only has fields for native Malody notes. Pack every
    /// Luma extension (RM Free, 4KSP/Vivid, 风味4K, decorations, SDVX, FreeX)
    /// inside the existing UnknownJson string so the server keeps it verbatim
    /// and a remote client does not downgrade these Notes to native taps/holds.
    /// </summary>
    private static string? PackUnknownWithLumaState(ChartNote note)
    {
        var unknown = note.UnknownData?.DeepClone().AsObject() ?? new JsonObject();
        unknown.Remove(LumaStateKey);
        var s = new JsonObject
        {
            ["rmKind"] = note.RmKind.HasValue ? (int)note.RmKind.Value : null,
            ["rmX"] = note.RmX,
            ["rmFlickUnits"] = note.RmFlickUnits,
            ["rmkH"] = note.RmKeysoundHead,
            ["rmkM"] = note.RmKeysoundMiddle,
            ["rmkT"] = note.RmKeysoundTail,
            ["vividType"] = note.VividType,
            ["vividWidth"] = note.VividWidth,
            ["subCol"] = note.VividSubColumn,
            ["subW"] = note.VividSubWidth,
            ["decalW0"] = note.DecalWidthStartQuarters,
            ["decalW1"] = note.DecalWidthEndQuarters,
            ["strict"] = note.VividStrict,
            ["mine"] = note.VividMine,
            ["color"] = note.VividColor,
            ["gradient"] = note.VividGradient,
            ["script"] = note.VividScriptEffect,
            ["sideColor"] = note.VividSideColor,
            ["playSound"] = note.VividPlaySound,
            ["opacity"] = note.VividOpacity,
            ["opacityExplicit"] = note.VividOpacityExplicit,
            ["opacityHead"] = note.VividOpacityHead,
            ["opacityTail"] = note.VividOpacityTail,
            ["gradientOpacities"] = note.VividGradientOpacities,
            ["noOutline"] = note.VividNoOutline,
            ["direction"] = note.VividDirection,
            ["angle"] = note.VividAngle,
            ["curve"] = note.VividCurve,
            ["glyph"] = note.VividGlyph,
            ["glyphScale"] = note.VividGlyphScale,
            ["glyphScaleX"] = note.VividGlyphScaleX,
            ["glyphStraight"] = note.VividGlyphStraight,
            ["glyphFont"] = note.VividGlyphFontFamily,
            ["glyphMode"] = note.VividGlyphRenderMode,
            ["mediaData"] = note.VividMediaData,
            ["mediaName"] = note.VividMediaName,
            ["mediaTint"] = note.VividMediaTint,
            ["mediaTintStrength"] = note.VividMediaTintStrength,
            ["flickGlobal"] = note.VividFlickGlobalColor,
            ["showExLabel"] = note.VividShowExLabel,
            ["bgStartX"] = double.IsFinite(note.BgStartX) ? (double?)note.BgStartX : null,
            ["bgEndX"] = double.IsFinite(note.BgEndX) ? (double?)note.BgEndX : null,
            ["freeX"] = double.IsFinite(note.FreeX) ? (double?)note.FreeX : null,
            ["bgStartW"] = double.IsFinite(note.BgStartWidth) ? (double?)note.BgStartWidth : null,
            ["bgEndW"] = double.IsFinite(note.BgEndWidth) ? (double?)note.BgEndWidth : null,
            ["bgCurveBefore"] = note.BgCurveBefore,
            ["bgCurveAfter"] = note.BgCurveAfter,
            ["bgWaveDensity"] = note.BgWaveDensity,
            ["bgAmpBefore"] = note.BgAmpBefore,
            ["bgAmpAfter"] = note.BgAmpAfter,
            ["bgFreeBounds"] = note.BgFreeBounds,
            ["sdvxFree"] = note.SdvxFreePlacement,
            ["sdvxOob"] = note.SdvxOutOfBounds,
            ["sdvxSeamless"] = note.SdvxSeamless,
            ["sdvxEffect"] = note.SdvxEffect,
            ["sdvxEffectStrength"] = note.SdvxEffectStrength,
            ["sdvxEffectMask"] = note.SdvxEffectMask,
            ["sdvxWidth"] = note.SdvxWidthLanes,
            ["sdvxOpacity"] = note.SdvxOpacity,
            ["sdvxCurve"] = note.SdvxCurveType,
            ["overflow"] = note.OverflowColumn
        };
        if (note.RmSlidePoints is { Count: > 0 } slide)
        {
            s["rmSlide"] = new JsonArray(slide.Select(point => (JsonNode)new JsonObject
            {
                ["beat"] = point.Beat.Ticks,
                ["x"] = point.X
            }).ToArray());
        }
        if (note.BgNodes is { Count: > 0 } bgNodes)
        {
            s["bgNodes"] = new JsonArray(bgNodes.Select(node => (JsonNode)new JsonObject
            {
                ["beat"] = double.IsFinite(node.Beat) ? node.Beat : null,
                ["x"] = node.X,
                ["width"] = node.Width,
                ["curve"] = node.CurveAfter
            }).ToArray());
        }
        unknown[LumaStateKey] = s;
        return unknown.ToJsonString();
    }

    private static void ApplyLumaState(ChartNote note, JsonObject s)
    {
        int? ReadInt(string key, int? fallback = null) =>
            s[key] is JsonValue v && v.TryGetValue<int>(out var value) ? value : fallback;
        double? ReadDouble(string key, double? fallback = null) =>
            s[key] is JsonValue v && v.TryGetValue<double>(out var value) && double.IsFinite(value) ? value : fallback;
        bool ReadBool(string key, bool fallback) =>
            s[key] is JsonValue v && v.TryGetValue<bool>(out var value) ? value : fallback;
        string? ReadString(string key, string? fallback = null) =>
            s[key] is JsonValue v && v.TryGetValue<string>(out var value) ? value : fallback;

        note.RmKind = ReadInt("rmKind") is { } rmKind ? (RmNoteKind)rmKind : null;
        note.RmX = ReadInt("rmX", note.RmX) ?? note.RmX;
        note.RmFlickUnits = ReadInt("rmFlickUnits", note.RmFlickUnits) ?? note.RmFlickUnits;
        note.RmKeysoundHead = ReadBool("rmkH", note.RmKeysoundHead);
        note.RmKeysoundMiddle = ReadBool("rmkM", note.RmKeysoundMiddle);
        note.RmKeysoundTail = ReadBool("rmkT", note.RmKeysoundTail);
        if (s["rmSlide"] is JsonArray slide)
        {
            note.RmSlidePoints = slide.OfType<JsonObject>().Select(point => new RmSlidePoint
            {
                Beat = new RmBeat((long)(ReadIntFrom(point, "beat") ?? 0)),
                X = ReadIntFrom(point, "x") ?? 0
            }).ToList();
        }
        note.VividType = ReadInt("vividType", note.VividType);
        note.VividWidth = ReadInt("vividWidth", note.VividWidth) ?? note.VividWidth;
        note.VividSubColumn = ReadInt("subCol", note.VividSubColumn) ?? note.VividSubColumn;
        note.VividSubWidth = ReadInt("subW", note.VividSubWidth) ?? note.VividSubWidth;
        note.DecalWidthStartQuarters = ReadInt("decalW0", note.DecalWidthStartQuarters) ?? note.DecalWidthStartQuarters;
        note.DecalWidthEndQuarters = ReadInt("decalW1", note.DecalWidthEndQuarters) ?? note.DecalWidthEndQuarters;
        note.VividStrict = ReadBool("strict", note.VividStrict);
        note.VividMine = ReadBool("mine", note.VividMine);
        note.VividColor = ReadString("color", note.VividColor);
        note.VividGradient = ReadString("gradient", note.VividGradient) ?? "";
        note.VividScriptEffect = ReadString("script", note.VividScriptEffect) ?? "";
        note.VividSideColor = ReadBool("sideColor", note.VividSideColor);
        note.VividPlaySound = ReadBool("playSound", note.VividPlaySound);
        note.VividOpacity = ReadInt("opacity", note.VividOpacity) ?? note.VividOpacity;
        note.VividOpacityExplicit = ReadBool("opacityExplicit", note.VividOpacityExplicit);
        note.VividOpacityHead = ReadInt("opacityHead", note.VividOpacityHead) ?? note.VividOpacityHead;
        note.VividOpacityTail = ReadInt("opacityTail", note.VividOpacityTail) ?? note.VividOpacityTail;
        note.VividGradientOpacities = ReadString("gradientOpacities", note.VividGradientOpacities) ?? "";
        note.VividNoOutline = ReadBool("noOutline", note.VividNoOutline);
        note.VividDirection = ReadInt("direction", note.VividDirection) ?? note.VividDirection;
        note.VividAngle = ReadDouble("angle", note.VividAngle) ?? note.VividAngle;
        note.VividCurve = ReadDouble("curve", note.VividCurve) ?? note.VividCurve;
        note.VividGlyph = ReadString("glyph", note.VividGlyph) ?? "";
        note.VividGlyphScale = ReadDouble("glyphScale", note.VividGlyphScale) ?? note.VividGlyphScale;
        note.VividGlyphScaleX = ReadDouble("glyphScaleX", note.VividGlyphScaleX) ?? note.VividGlyphScaleX;
        note.VividGlyphStraight = ReadBool("glyphStraight", note.VividGlyphStraight);
        note.VividGlyphFontFamily = ReadString("glyphFont", note.VividGlyphFontFamily) ?? "";
        note.VividGlyphRenderMode = ReadInt("glyphMode", note.VividGlyphRenderMode) ?? note.VividGlyphRenderMode;
        note.VividMediaData = ReadString("mediaData", note.VividMediaData) ?? "";
        note.VividMediaName = ReadString("mediaName", note.VividMediaName) ?? "";
        note.VividMediaTint = ReadBool("mediaTint", note.VividMediaTint);
        note.VividMediaTintStrength = ReadInt("mediaTintStrength", note.VividMediaTintStrength) ?? note.VividMediaTintStrength;
        note.VividFlickGlobalColor = ReadBool("flickGlobal", note.VividFlickGlobalColor);
        note.VividShowExLabel = ReadBool("showExLabel", note.VividShowExLabel);
        note.BgStartX = ReadDouble("bgStartX", null) ?? double.NaN;
        note.BgEndX = ReadDouble("bgEndX", null) ?? double.NaN;
        note.FreeX = ReadDouble("freeX", null) ?? double.NaN;
        note.BgStartWidth = ReadDouble("bgStartW", null) ?? double.NaN;
        note.BgEndWidth = ReadDouble("bgEndW", null) ?? double.NaN;
        note.BgCurveBefore = ReadInt("bgCurveBefore", note.BgCurveBefore) ?? note.BgCurveBefore;
        note.BgCurveAfter = ReadInt("bgCurveAfter", note.BgCurveAfter) ?? note.BgCurveAfter;
        note.BgWaveDensity = ReadDouble("bgWaveDensity", note.BgWaveDensity) ?? note.BgWaveDensity;
        note.BgAmpBefore = ReadDouble("bgAmpBefore", note.BgAmpBefore) ?? note.BgAmpBefore;
        note.BgAmpAfter = ReadDouble("bgAmpAfter", note.BgAmpAfter) ?? note.BgAmpAfter;
        note.BgFreeBounds = ReadBool("bgFreeBounds", note.BgFreeBounds);
        if (s["bgNodes"] is JsonArray nodes)
        {
            note.BgNodes = nodes.OfType<JsonObject>().Select(node => new VividBgNode
            {
                Beat = ReadDoubleFrom(node, "beat") ?? double.NaN,
                X = ReadDoubleFrom(node, "x") ?? 0.5,
                Width = ReadDoubleFrom(node, "width") ?? 0.25,
                CurveAfter = ReadIntFrom(node, "curve") ?? 0
            }).ToList();
        }
        note.SdvxFreePlacement = ReadBool("sdvxFree", note.SdvxFreePlacement);
        note.SdvxOutOfBounds = ReadBool("sdvxOob", note.SdvxOutOfBounds);
        note.SdvxSeamless = ReadBool("sdvxSeamless", note.SdvxSeamless);
        note.SdvxEffect = ReadInt("sdvxEffect", note.SdvxEffect) ?? note.SdvxEffect;
        note.SdvxEffectStrength = ReadInt("sdvxEffectStrength", note.SdvxEffectStrength) ?? note.SdvxEffectStrength;
        note.SdvxEffectMask = ReadInt("sdvxEffectMask", note.SdvxEffectMask) ?? note.SdvxEffectMask;
        note.SdvxWidthLanes = ReadDouble("sdvxWidth", note.SdvxWidthLanes) ?? note.SdvxWidthLanes;
        note.SdvxOpacity = ReadInt("sdvxOpacity", note.SdvxOpacity) ?? note.SdvxOpacity;
        note.SdvxCurveType = ReadString("sdvxCurve", note.SdvxCurveType) ?? note.SdvxCurveType;
        note.OverflowColumn = ReadInt("overflow", note.OverflowColumn) ?? note.OverflowColumn;
    }

    private static int? ReadIntFrom(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<int>(out var value) ? value : null;

    private static double? ReadDoubleFrom(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<double>(out var value) && double.IsFinite(value) ? value : null;

    private static OnlineChartMetadata ToOnline(ChartMetadata metadata) => new(
        metadata.Title, metadata.TitleOriginal, metadata.Artist, metadata.ArtistOriginal,
        metadata.Creator, metadata.Version, metadata.AudioFile, metadata.CoverFile,
        metadata.BackgroundFile, metadata.PreviewTime, metadata.OverallDifficulty, metadata.HpDrainRate,
        metadata.Bpm);

    private static ChartMetadata FromOnline(OnlineChartMetadata metadata, double fallbackBpm) => new()
    {
        Title = metadata.Title,
        TitleOriginal = metadata.TitleOriginal,
        Artist = metadata.Artist,
        ArtistOriginal = metadata.ArtistOriginal,
        Creator = metadata.Creator,
        Version = metadata.Version,
        AudioFile = metadata.AudioFile,
        CoverFile = metadata.CoverFile,
        BackgroundFile = metadata.BackgroundFile,
        PreviewTime = metadata.PreviewTime,
        Bpm = ValidBpm(metadata.Bpm) ?? ValidBpm(fallbackBpm) ?? 120,
        OverallDifficulty = metadata.OverallDifficulty,
        HpDrainRate = metadata.HpDrainRate
    };

    private static double FirstValidBpm(IEnumerable<TimingEvent> timing) =>
        timing.Where(item => item.Bpm.HasValue)
            .OrderBy(item => item.Beat)
            .Select(item => ValidBpm(item.Bpm))
            .FirstOrDefault(value => value.HasValue) ?? 120;

    private static double? ValidBpm(double? value) =>
        value is { } bpm && double.IsFinite(bpm) && bpm is > 0 and <= 10000 ? bpm : null;

    private static OnlineChartTiming ToOnline(TimingEvent item) => new(
        item.Id,
        ToOnline(item.Beat),
        item.Bpm,
        item.Delay,
        item.Effect.HasValue ? (int)item.Effect.Value : null,
        item.EffectValue,
        item.EffectValueText,
        item.EffectFieldName,
        item.UnknownData?.ToJsonString(),
        item.OnlineCreatorUserId);

    private static ChartNote FromOnline(OnlineChartNote note)
    {
        var unknown = ParseObject(note.UnknownJson);
        var result = new ChartNote
        {
            Id = note.Id,
            Lane = note.Lane,
            Beat = FromOnline(note.Beat),
            EndBeat = note.EndBeat == null ? null : FromOnline(note.EndBeat),
            Sound = note.Sound,
            Volume = note.Volume,
            Group = note.Group,
            IsDraft = note.IsDraft,
            DraftColumn = note.DraftColumn,
            OnlineCreatorUserId = note.CreatorUserId
        };
        if (unknown?[LumaStateKey] is JsonObject state)
        {
            ApplyLumaState(result, state);
            unknown.Remove(LumaStateKey);
        }
        result.UnknownData = unknown is { Count: > 0 } ? unknown : null;
        return result;
    }

    private static TimingEvent FromOnline(OnlineChartTiming item) => new()
    {
        Id = item.Id,
        Beat = FromOnline(item.Beat),
        Bpm = item.Bpm,
        Delay = item.Delay,
        Effect = item.Effect.HasValue ? (TimingEffectKind)item.Effect.Value : null,
        EffectValue = item.EffectValue,
        EffectValueText = item.EffectValueText,
        EffectFieldName = item.EffectFieldName,
        UnknownData = ParseObject(item.UnknownJson)
        , OnlineCreatorUserId = item.CreatorUserId
    };

    private static OnlineSyncBeat ToOnline(BeatPosition beat) => new(beat.Bar, beat.Numerator, beat.Denominator);
    private static BeatPosition FromOnline(OnlineSyncBeat beat) =>
        BeatPosition.Preserve(beat.Bar, beat.Numerator, beat.Denominator);

    private static JsonObject? ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json)?.AsObject(); }
        catch { return null; }
    }

    private static void CopyNote(ChartNote source, ChartNote destination)
    {
        destination.Lane = source.Lane;
        destination.Beat = source.Beat;
        destination.EndBeat = source.EndBeat;
        destination.Sound = source.Sound;
        destination.Volume = source.Volume;
        destination.Group = source.Group;
        destination.IsDraft = source.IsDraft;
        destination.DraftColumn = source.DraftColumn;
        destination.UnknownData = source.UnknownData;
        destination.OnlineCreatorUserId = source.OnlineCreatorUserId;
    }

    private static void CopyTiming(TimingEvent source, TimingEvent destination)
    {
        destination.Beat = source.Beat;
        destination.Bpm = source.Bpm;
        destination.Delay = source.Delay;
        destination.Effect = source.Effect;
        destination.EffectValue = source.EffectValue;
        destination.EffectValueText = source.EffectValueText;
        destination.EffectFieldName = source.EffectFieldName;
        destination.UnknownData = source.UnknownData;
        destination.OnlineCreatorUserId = source.OnlineCreatorUserId;
    }
}
