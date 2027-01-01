using LumaChart.Core.Localization;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using LumaChart.Core.Models;
using LumaChart.Core.Vivid;
using LumaChart.Core.Timing;
using LumaChart.RmFree.Core;

namespace LumaChart.Core.IO;

public static class MalodyMcSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Default)
    {
        // Match Malody's canonical export shape: compact UTF-8 JSON with no
        // formatting-only expansion in either standalone .mc or .mcz entries.
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public static ChartDocument Load(string path)
    {
        var document = Parse(File.ReadAllText(path), path);
        if (!string.IsNullOrWhiteSpace(document.Metadata.AudioFile)) return document;
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var audioFiles = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Where(file => AudioExtensions.Contains(Path.GetExtension(file))).Take(2).ToArray();
            if (audioFiles.Length == 1) document.Metadata.AudioFile = Path.GetFileName(audioFiles[0]);
        }
        catch { }
        return document;
    }

    public static ChartDocument Parse(string json, string? path = null) =>
        Parse(json, path, Environment.UserName);

    public static ChartDocument Parse(string json, string? path, string defaultCreator) =>
        Parse(json, path, defaultCreator, out _);

    /// <summary>
    /// Parses a Malody key chart. A record whose beat or type cannot be read no
    /// longer aborts the whole chart: bad playable notes and effects are kept
    /// verbatim as unknown data (so a save does not delete them) and bad BPM or
    /// draft records are dropped. <paramref name="skippedRecordCount"/> reports
    /// how many records were not imported as editable objects.
    /// </summary>
    public static ChartDocument Parse(string json, string? path, string defaultCreator, out int skippedRecordCount)
    {
        ArgumentNullException.ThrowIfNull(defaultCreator);
        var skipped = 0;
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("Invalid .mc JSON.");
        var meta = root["meta"] as JsonObject ?? [];
        var mode = ReadInt(meta, "mode", 0);
        var isRmFree = mode == 7;
        if (!isRmFree && mode != 0)
            throw new NotSupportedException(
                LocalizationCatalog.Format("该 Malody 谱面是 mode {0}，不是下落式 Key 模式或 RM Free 模式。", mode));
        var song = meta["song"] as JsonObject ?? [];
        var modeExt = meta["mode_ext"] as JsonObject ?? [];
        var document = new ChartDocument
        {
            FilePath = path,
            IsRmFree = isRmFree,
            RmBarBegin = ReadInt(modeExt, "bar_begin", 0),
            KeyCount = Math.Clamp(ReadInt(modeExt, "column", 4), 1, 20),
            Metadata = new ChartMetadata
            {
                Title = ReadString(song, "title", "Untitled"),
                TitleOriginal = ReadString(song, "titleorg", ""),
                Artist = ReadString(song, "artist", "Unknown Artist"),
                ArtistOriginal = ReadString(song, "artistorg", ""),
                Creator = ReadString(meta, "creator", defaultCreator),
                Version = ReadString(meta, "version", "Normal"),
                // Resource references may only name files inside the chart folder.
                AudioFile = ChartResourceReference.SanitizeImported(ReadString(song, "file", "")),
                CoverFile = ChartResourceReference.SanitizeImported(ReadString(meta, "cover", "")),
                BackgroundFile = ChartResourceReference.SanitizeImported(ReadString(meta, "background", "")),
                VideoFile = ChartResourceReference.SanitizeImported(ReadString(meta, "video", "")),
                StoryboardFile = ChartResourceReference.SanitizeImported(ReadString(meta, "bga", "")),
                VideoOffsetMs = ReadDouble(meta, "_luma_video_offset", 0),
                EditorBackgroundMediaFile = ChartResourceReference.SanitizeImported(ReadString(meta, "_luma_editor_bg_media", "")),
                EditorBackgroundOpacity = Math.Clamp(ReadInt(meta, "_luma_editor_bg_opacity", 100), 0, 100),
                EditorBackgroundBrightness = Math.Clamp(ReadInt(meta, "_luma_editor_bg_brightness", 100), 0, 200),
                EditorBackgroundTint = VividNoteStyle.NormalizeColor(ReadString(meta, "_luma_editor_bg_tint", "#4C8DFF")) ?? "#4C8DFF",
                EditorBackgroundTintPercent = Math.Clamp(ReadInt(meta, "_luma_editor_bg_tint_percent", 0), 0, 100),
                EditorBackgroundLoop = ReadInt(meta, "_luma_editor_bg_loop", 1) != 0,
                EditorBackgroundPlaying = ReadInt(meta, "_luma_editor_bg_play", 1) != 0,
                PlaybackVideoFile = ChartResourceReference.SanitizeImported(ReadString(meta, "_luma_playback_video", "")),
                StoryboardSkinFile = ChartResourceReference.SanitizeImported(ReadString(modeExt, "skin", "")),
                RmSlideOutOfBoundsEnabled = ReadInt(meta, "_luma_rm_slide_oob", 0) != 0,
                RmSlideGroupingEnabled = ReadInt(meta, "_luma_rm_slide_group", 0) != 0,
                RmSlideGroupColor = RmFreeRules.NormalizeSlideColor(ReadString(meta, "_luma_rm_slide_color", RmFreeRules.SlideGroupBlue)),
                RmSlideGroupAddToGroup = ReadInt(meta, "_luma_rm_slide_group_add", 0) != 0,
                PreviewTime = ReadInt(meta, "preview", 0),
                Bpm = ReadDouble(song, "bpm", double.NaN)
            },
            Timing = [], Notes = [], UnknownRoot = [],
            UnknownMeta = Without(meta, "creator", "cover", "background", "video", "bga", "_luma_video_offset",
                "_luma_editor_bg_media", "_luma_editor_bg_opacity", "_luma_editor_bg_brightness",
                "_luma_editor_bg_tint", "_luma_editor_bg_tint_percent", "_luma_editor_bg_loop", "_luma_editor_bg_play",
                "_luma_playback_video", "_luma_rm_slide_oob", "_luma_rm_slide_group", "_luma_rm_slide_color",
                "_luma_rm_slide_group_add", "version", "preview", "mode", "song", "mode_ext"),
            UnknownSong = Without(song, "title", "titleorg", "artist", "artistorg", "file", "bpm"),
            // bar_begin stays with the unknown mode_ext data; Serialize used to
            // overwrite every authored value with 0.
            UnknownModeExt = Without(modeExt, "column", "skin")
        };

        foreach (var pair in root)
            if (pair.Key is not ("meta" or "time" or "effect" or "note" or "noteref" or "_luma_draft_notes" or "_luma_vivid")) document.UnknownRoot[pair.Key] = pair.Value?.DeepClone();
        if (root["_luma_vivid"] is JsonObject vividPayload)
        {
            document.IsVivid4Ksp = true;
            document.Vivid = VividChartData.FromJson(vividPayload);
            // 4KSP (MAV) is fixed to 4 lanes; 风味4K preserves 1-20K / RM widths.
            if (!document.Vivid.IsFlavor4K) document.KeyCount = 4;
            else if (!document.Vivid.Experimental1To20K && !isRmFree) document.KeyCount = 4;
            else document.KeyCount = Math.Clamp(document.KeyCount, 1, 20);
        }

        if (root["time"] is JsonArray times)
        {
            foreach (var item in times.OfType<JsonObject>())
            {
                if (!TryReadBeat(item["beat"], out var timingBeat))
                {
                    skipped++;
                    continue;
                }
                document.Timing.Add(new TimingEvent
                {
                    Beat = timingBeat,
                    Bpm = ReadDouble(item, "bpm", 120),
                    // RM Free .mc files store delay in seconds, while LumaChart's
                    // internal TimingMap works in milliseconds. Key-mode files keep
                    // their historical millisecond delay untouched.
                    Delay = ReadDouble(item, "delay", 0) * (isRmFree ? 1000d : 1d),
                    UnknownData = OptionalUnknown(item, "beat", "bpm", "delay")
                });
            }
        }

        if (root["effect"] is JsonArray effects)
        {
            foreach (var item in effects.OfType<JsonObject>())
            {
                if (!TryReadBeat(item["beat"], out var beat))
                {
                    document.UnknownEffects.Add(item.DeepClone().AsObject());
                    skipped++;
                    continue;
                }
                // endbeat belongs to the effect record, not to one numeric field.
                // Keep it on every imported field of this record so a save writes
                // it back instead of silently turning a ranged effect into a point.
                var endBeat = item["endbeat"];
                var foundEffect = false;
                foreach (var pair in item)
                {
                    var name = pair.Key;
                    if (name is "beat" or "endbeat" || pair.Value is not JsonValue value ||
                        !value.TryGetValue<double>(out var number) || !double.IsFinite(number)) continue;
                    var kind = OfficialEffectNames.TryGetValue(name, out var officialKind)
                        ? officialKind
                        : TimingEffectKind.Custom;
                    document.Timing.Add(new TimingEvent
                    {
                        Beat = beat,
                        Effect = kind,
                        EffectFieldName = kind == TimingEffectKind.Custom ? name : string.Empty,
                        EffectValue = number,
                        EffectValueText = value.ToJsonString(),
                        UnknownData = endBeat is null ? null : new JsonObject { ["endbeat"] = endBeat.DeepClone() }
                    });
                    foundEffect = true;
                }
                if (!foundEffect)
                    document.UnknownEffects.Add(item.DeepClone().AsObject());
                else
                {
                    var preserved = item.DeepClone().AsObject();
                    foreach (var pair in item.Where(pair => pair.Key is not ("beat" or "endbeat") &&
                                 pair.Value is JsonValue value && value.TryGetValue<double>(out _)).ToArray())
                        preserved.Remove(pair.Key);
                    if (preserved.Any(pair => pair.Key is not ("beat" or "endbeat")))
                        document.UnknownEffects.Add(preserved);
                }
            }
        }

        if (isRmFree && root["note"] is JsonArray rmFreeNotes)
        {
            ParseRmFreeNotes(rmFreeNotes, document, ref skipped);
        }
        else if (root["note"] is JsonArray notes)
        {
            var playableColumns = notes.OfType<JsonObject>()
                .Where(item =>
                    item["column"] is not null &&
                    !(ReadInt(item, "type", 0) == 1 && item["sound"] is JsonValue))
                .Select(item => ReadInt(item, "column", int.MinValue))
                .ToArray();
            // Official Malody columns are zero-based. Only migrate the old one-based
            // variant when the data proves it by using the KeyCount column; a valid
            // sparse chart is allowed to have no notes in column zero.
            var usesLegacyOneBasedColumns = playableColumns.Length > 0 &&
                !playableColumns.Contains(0) &&
                playableColumns.Contains(document.KeyCount) &&
                playableColumns.All(column => column >= 1 && column <= document.KeyCount);
            JsonObject? backgroundMusic = null;
            JsonObject? preservedBackgroundMusic = null;
            foreach (var item in notes.OfType<JsonObject>())
            {
                var isBackgroundMusic =
                    ReadInt(item, "type", 0) == 1 &&
                    item["sound"] is JsonValue;
                if (isBackgroundMusic || item["column"] is null)
                {
                    var preserved = item.DeepClone().AsObject();
                    document.UnknownNotes.Add(preserved);
                    if (backgroundMusic == null && isBackgroundMusic)
                    {
                        backgroundMusic = item;
                        preservedBackgroundMusic = preserved;
                    }
                    continue;
                }
                if (!TryReadNote(item, out var note))
                {
                    // Keep the unreadable record verbatim; it round-trips but is
                    // not editable.
                    document.UnknownNotes.Add(item.DeepClone().AsObject());
                    skipped++;
                    continue;
                }
                note.Lane = ReadInt(item, "column", 0) - (usesLegacyOneBasedColumns ? 1 : 0);
                document.Notes.Add(note);
            }
            if (backgroundMusic != null)
            {
                if (string.IsNullOrWhiteSpace(document.Metadata.AudioFile))
                    document.Metadata.AudioFile = ChartResourceReference.SanitizeImported(
                        ReadString(backgroundMusic, "sound", ""));
                if (backgroundMusic["offset"] is JsonValue offsetValue &&
                    offsetValue.TryGetValue<double>(out var musicOffset) &&
                    double.IsFinite(musicOffset))
                {
                    // The record TimingMap uses for the song offset, not merely the
                    // first BPM row in file order. When the first BPM starts after
                    // beat 0 its Delay would be a section pause, so a non-zero BGM
                    // offset gets an explicit beat-0 record instead.
                    var offsetTiming = TimingMap.FindSongOffsetTiming(document.Timing);
                    if (offsetTiming == null && Math.Abs(musicOffset) > .000001)
                        offsetTiming = document.GetOrCreateSongOffsetTiming();
                    if (offsetTiming != null && Math.Abs(offsetTiming.Delay) < .000001 && Math.Abs(musicOffset) > .000001)
                        offsetTiming.Delay = musicOffset;
                    // When the BGM offset is the song offset (Malody stores it as
                    // an integer), it must follow later Offset edits and rate
                    // exports. Dropping the stored copy makes Serialize regenerate
                    // it from the current Delay; a genuinely independent offset is
                    // kept verbatim.
                    if (Math.Abs(musicOffset - (offsetTiming?.Delay ?? 0)) <= .5 + 1e-9)
                        preservedBackgroundMusic!.Remove("offset");
                }
            }
        }

        var draftNotes = root["noteref"] as JsonArray ?? root["_luma_draft_notes"] as JsonArray;
        if (draftNotes != null)
        {
            foreach (var item in draftNotes.OfType<JsonObject>())
            {
                if (!TryReadNote(item, out var draft))
                {
                    skipped++;
                    continue;
                }
                draft.IsDraft = true;
                draft.DraftColumn = ReadInt(item, "column", -1);
                document.Notes.Add(draft);
            }
        }

        if (document.IsVivid4Ksp && document.Vivid != null &&
            root["_luma_vivid"] is JsonObject storedVivid && !storedVivid.ContainsKey("singleSideColor"))
        {
            // Older Luma saves stored 左右染色 per note with no document switch.
            // Migrate: any side-colored ordinary single turns the global switch on.
            document.Vivid.SingleSideColor = document.Notes.Any(n => !n.IsDraft &&
                VividNoteStyle.FromNote(n).Kind == 0 && n.VividSideColor);
        }

        document.Normalize();
        skippedRecordCount = skipped;
        return document;
    }

    /// <summary>
    /// Imports a MalodyV Slide Free RM (mode 7) note list into the native
    /// ChartDocument. RM taps/flicks/slides stay ordinary ChartNotes with
    /// RmKind/RmX/RmSlidePoints attached, so the normal timeline, selection,
    /// move, undo and save paths keep working on them.
    /// </summary>
    private static void ParseRmFreeNotes(JsonArray notes, ChartDocument document, ref int skipped)
    {
        var items = notes.OfType<JsonObject>().ToList();
        var keyVotes = new int[7];
        var playableCount = 0;
        // 折线超界: slide X outside 0..255 is accepted on load regardless of the
        // current flag (the flag only gates placement; turning it off must never
        // make a saved out-of-track polyline unreadable). Slide points keep the
        // extended range; taps/flicks still clamp to the 0..255 track.
        static bool IsSlideItem(JsonObject item) =>
            ReadInt(item, "type", 0) is 7 or 2048 || item["seg"] is JsonArray;
        foreach (var item in items)
        {
            var type = ReadInt(item, "type", 0);
            if (type == 1 && item["sound"] is JsonValue) continue;
            if (type is not (0 or 5 or 7 or 2048))
                throw new NotSupportedException(
                    LocalizationCatalog.Format("该 mode 7 谱面不是 Free 模式 RM（发现 note type {0}）。请使用 MalodyV RM Free 谱面，或先在 LumaChart 中以普通 Key 谱面打开再转换为 RM。", type));
            if (!TryReadInteger(item["x"], -1, out var x) ||
                x < (IsSlideItem(item) ? RmFreeRules.SlideOobMinX : RmFreeRules.MinX) ||
                !TryReadInteger(item["w"], -1, out var width) || width < 0)
                throw new NotSupportedException("该 mode 7 谱面不是 Free 模式 RM：音符缺少 x / w 字段。");
            var widthKeyCount = RmFreeRules.KeyCountFromWidth(width);
            if (widthKeyCount == 0)
                throw new NotSupportedException(
                    LocalizationCatalog.Format("该 mode 7 谱面不是 Free 模式 RM：width={0} 不在 4K/5K/6K 的 RM 宽度码范围内。", width));
            keyVotes[widthKeyCount]++;
            playableCount++;
        }

        if (playableCount == 0)
        {
            document.KeyCount = 4;
        }
        else
        {
            document.KeyCount = Enumerable.Range(4, 3)
                .OrderByDescending(keyCount => keyVotes[keyCount])
                .ThenBy(keyCount => keyCount)
                .First();
        }
        var keyCountNow = document.KeyCount;
        JsonObject? backgroundMusic = null;

        foreach (var item in items)
        {
            var type = ReadInt(item, "type", 0);
            var isBackgroundMusic = type == 1 && item["sound"] is JsonValue;
            if (isBackgroundMusic)
            {
                var preserved = item.DeepClone().AsObject();
                document.UnknownNotes.Add(preserved);
                backgroundMusic ??= preserved;
                continue;
            }

            if (!TryReadBeat(item["beat"], out var beat))
            {
                document.UnknownNotes.Add(item.DeepClone().AsObject());
                skipped++;
                continue;
            }

            try
            {
                var rawX = ReadInt(item, "x", 0);
                var x = IsSlideItem(item)
                    ? RmFreeRules.ClampSlideX(rawX, true)
                    : Math.Clamp(rawX, RmFreeRules.MinX, RmFreeRules.MaxX);
                var width = ReadInt(item, "w", RmFreeRules.TapWidth(keyCountNow));
                var dir = ReadInt(item, "dir", 0);
                var seg = item["seg"] as JsonArray;
                var headBeat = RmBeatBridge.ToRmBeat(beat);
                var note = new ChartNote
                {
                    Beat = beat,
                    Lane = RmFreeRules.LaneAtX(keyCountNow, x),
                    RmX = x,
                    Sound = item["sound"] is JsonValue soundValue && soundValue.TryGetValue<string>(out var soundText)
                        ? ChartResourceReference.SanitizeImported(soundText)
                        : null
                };
                if (document.IsVivid4Ksp && TryReadNote(item, out var vividParsed))
                {
                    // 风味4K + RM: recover the Luma vivid fields stored on the RM note.
                    note = vividParsed;
                    note.IsDraft = false;
                    note.Beat = beat;
                    note.Lane = RmFreeRules.LaneAtX(keyCountNow, x);
                    note.RmX = x;
                    note.RmKind = null;
                    note.RmSlidePoints = null;
                }

                if (seg is { Count: > 0 } || type is 7 or 2048)
                {
                    note.RmKind = RmNoteKind.Slide;
                    var points = new List<RmSlidePoint>();
                    if (seg != null)
                    {
                        foreach (var segmentNode in seg.OfType<JsonObject>())
                        {
                            RmBeat relativeBeat;
                            if (segmentNode["beat"] is null) relativeBeat = RmBeat.Zero;
                            else if (!TryReadBeat(segmentNode["beat"], out var relativePosition))
                                throw new FormatException("Slide seg beat is invalid.");
                            else relativeBeat = RmBeatBridge.ToRmBeat(relativePosition);
                            var dx = ReadInt(segmentNode, "x", 0);
                            points.Add(new RmSlidePoint
                            {
                                Beat = headBeat + relativeBeat,
                                X = RmFreeRules.ClampSlideX(x + dx, true)
                            });
                        }
                    }
                    note.RmSlidePoints = points
                        .Select((point, index) => (point, index))
                        .OrderBy(entry => entry.point.Beat.Ticks)
                        .ThenBy(entry => entry.index)
                        .Select(entry => entry.point)
                        .ToList();
                    if (note.RmSlidePoints.Count > 0 && note.RmSlidePoints[^1].Beat > headBeat)
                        note.EndBeat = RmBeatBridge.ToBeatPosition(note.RmSlidePoints[^1].Beat);
                }
                else if (dir is 2 or 8 || type == 5)
                {
                    note.RmKind = dir == 8 ? RmNoteKind.FlickLeft : RmNoteKind.FlickRight;
                    note.RmFlickUnits = RmFreeRules.FlickUnitsFromWidth(keyCountNow, width);
                }
                else
                {
                    note.RmKind = RmNoteKind.Tap;
                }

                // LumaChart per-polyline Key-sound switches (default on when
                // absent, so ordinary Malody RM files keep their normal sound).
                note.RmKeysoundHead = ReadInt(item, "ksh", 1) != 0;
                note.RmKeysoundMiddle = ReadInt(item, "ksm", 1) != 0;
                note.RmKeysoundTail = ReadInt(item, "kst", 1) != 0;
                // RM 折线分组: the optional note-group slot (0 = ungrouped).
                note.Group = Math.Clamp(ReadInt(item, "group", 0), 0, ushort.MaxValue);
                note.UnknownData = OptionalUnknown(
                    item, "beat", "x", "w", "dir", "seg", "type", "column", "endbeat", "sound", "vol", "group", "offset",
                    "ksh", "ksm", "kst");
                document.Notes.Add(note);
            }
            catch (FormatException)
            {
                document.UnknownNotes.Add(item.DeepClone().AsObject());
                skipped++;
            }
            catch (OverflowException)
            {
                document.UnknownNotes.Add(item.DeepClone().AsObject());
                skipped++;
            }
        }

        if (backgroundMusic != null && string.IsNullOrWhiteSpace(document.Metadata.AudioFile))
            document.Metadata.AudioFile = ChartResourceReference.SanitizeImported(ReadString(backgroundMusic, "sound", ""));
    }

    private static bool TryReadNote(JsonObject item, out ChartNote note)
    {
        note = new ChartNote();
        BeatPosition endBeat = default;
        if (!TryReadBeat(item["beat"], out var beat) ||
            (item["endbeat"] is JsonArray && !TryReadBeat(item["endbeat"], out endBeat)))
            return false;

        // A non-text "sound" (for example 1) is not a key sound. Keep it as
        // unknown data so it round-trips instead of failing the whole chart.
        var hasTextSound = item["sound"] is JsonValue soundValue && soundValue.TryGetValue<string>(out _);
        var sound = hasTextSound
            ? ChartResourceReference.SanitizeImported(item["sound"]!.GetValue<string>())
            : string.Empty;
        note = new ChartNote
        {
            Beat = beat,
            EndBeat = item["endbeat"] is JsonArray ? endBeat : null,
            Sound = sound.Length > 0 ? sound : null,
            Volume = ReadInt(item, "vol", 100),
            Group = Math.Clamp(ReadInt(item, "group", 0), 0, ushort.MaxValue),
            VividType = item["luma_vivid_type"] is JsonValue vividValue && vividValue.TryGetValue<int>(out var vividType)
                ? vividType
                : null,
            VividWidth = item["luma_vivid_width"] is JsonValue vividWidthValue && vividWidthValue.TryGetValue<int>(out var vividWidth)
                ? vividWidth
                : 0,
            VividSubColumn = item["luma_vivid_sub"] is JsonValue vividSubValue && vividSubValue.TryGetValue<int>(out var vividSub)
                ? Math.Clamp(vividSub, 0, 3)
                : -1,
            VividSubWidth = item["luma_vivid_subw"] is JsonValue vividSubWidthValue && vividSubWidthValue.TryGetValue<int>(out var vividSubWidth)
                ? Math.Clamp(vividSubWidth, 1, 16)
                : 0,
            DecalWidthStartQuarters = item["luma_decal_w0"] is JsonValue decalW0 && decalW0.TryGetValue<int>(out var decalW0Value) ? Math.Clamp(decalW0Value, 0, 16) : 0,
            DecalWidthEndQuarters = item["luma_decal_w1"] is JsonValue decalW1 && decalW1.TryGetValue<int>(out var decalW1Value) ? Math.Clamp(decalW1Value, 0, 16) : 0,
            VividStrict = item["luma_vivid_strict"] is JsonValue vividStrictValue && vividStrictValue.TryGetValue<bool>(out var vividStrict) && vividStrict,
            VividMine = item["luma_vivid_mine"] is JsonValue vividMineValue && vividMineValue.TryGetValue<bool>(out var vividMine) && vividMine,
            VividColor = item["luma_vivid_color"] is JsonValue vividColorValue && vividColorValue.TryGetValue<string>(out var vividColor)
                ? vividColor
                : null,
            VividGradient = item["luma_vivid_gradient"] is JsonValue vividGradientValue && vividGradientValue.TryGetValue<string>(out var vividGradient) ? vividGradient : "",
            VividScriptEffect = item["luma_script_effect"] is JsonValue vividScriptValue && vividScriptValue.TryGetValue<string>(out var vividScript) ? vividScript : "",
            VividSideColor = item["luma_vivid_side"] is JsonValue vividSideValue && vividSideValue.TryGetValue<bool>(out var vividSide) && vividSide,
            VividPlaySound = !(item["luma_vivid_sound"] is JsonValue vividSoundValue && vividSoundValue.TryGetValue<bool>(out var vividSound) && !vividSound),
            VividOpacity = item["luma_vivid_opacity"] is JsonValue vividOpacityValue && vividOpacityValue.TryGetValue<int>(out var vividOpacity)
                ? vividOpacity
                : 50,
            VividOpacityExplicit = item["luma_opacity_explicit"] is JsonValue vividOpacityExplicit && vividOpacityExplicit.TryGetValue<bool>(out var vividOpacityExplicitValue) && vividOpacityExplicitValue,
            VividOpacityHead = item["luma_vivid_opacity_head"] is JsonValue vividOpacityHeadValue && vividOpacityHeadValue.TryGetValue<int>(out var vividOpacityHead) ? Math.Clamp(vividOpacityHead, -1, 100) : -1,
            VividOpacityTail = item["luma_vivid_opacity_tail"] is JsonValue vividOpacityTailValue && vividOpacityTailValue.TryGetValue<int>(out var vividOpacityTail) ? Math.Clamp(vividOpacityTail, -1, 100) : -1,
            VividGradientOpacities = item["luma_vivid_gradient_opacity"] is JsonValue vividGradientOpacityValue && vividGradientOpacityValue.TryGetValue<string>(out var vividGradientOpacity) ? vividGradientOpacity : "",
            VividDirection = item["luma_vivid_dir"] is JsonValue vividDirValue && vividDirValue.TryGetValue<int>(out var vividDir)
                ? vividDir
                : 0,
            VividAngle = item["luma_vivid_angle"] is JsonValue vividAngleValue && vividAngleValue.TryGetValue<double>(out var vividAngle) && double.IsFinite(vividAngle) ? vividAngle : 0,
            VividCurve = item["luma_vivid_curve"] is JsonValue vividCurveValue && vividCurveValue.TryGetValue<double>(out var vividCurve) && double.IsFinite(vividCurve) ? vividCurve : 0,
            VividGlyph = item["luma_vivid_glyph"] is JsonValue vividGlyphValue && vividGlyphValue.TryGetValue<string>(out var vividGlyph) ? vividGlyph : "",
            VividGlyphScale = item["luma_vivid_glyph_scale"] is JsonValue vividGlyphScaleValue && vividGlyphScaleValue.TryGetValue<double>(out var vividGlyphScale) && double.IsFinite(vividGlyphScale) && vividGlyphScale > 0 ? Math.Clamp(vividGlyphScale, 0.05, 16.0) : 1.0,
            VividGlyphScaleX = item["luma_vivid_glyph_scalex"] is JsonValue vividGlyphScaleXValue && vividGlyphScaleXValue.TryGetValue<double>(out var vividGlyphScaleX) && double.IsFinite(vividGlyphScaleX) && vividGlyphScaleX > 0 ? Math.Clamp(vividGlyphScaleX, 0.05, 16.0) : 1.0,
            VividGlyphStraight = item["luma_vivid_glyph_straight"] is JsonValue vividGlyphStraightValue && vividGlyphStraightValue.TryGetValue<bool>(out var vividGlyphStraight) && vividGlyphStraight,
            VividGlyphFontFamily = item["luma_vivid_glyph_font"] is JsonValue vividGlyphFontValue && vividGlyphFontValue.TryGetValue<string>(out var vividGlyphFont) ? vividGlyphFont : "",
            VividGlyphRenderMode = item["luma_vivid_glyph_mode"] is JsonValue vividGlyphModeValue && vividGlyphModeValue.TryGetValue<int>(out var vividGlyphMode) ? Math.Clamp(vividGlyphMode, 0, 2) : 0,
            VividMediaData = item["luma_media_data"] is JsonValue vividMediaDataValue && vividMediaDataValue.TryGetValue<string>(out var vividMediaData) ? vividMediaData : "",
            VividMediaName = item["luma_media_name"] is JsonValue vividMediaNameValue && vividMediaNameValue.TryGetValue<string>(out var vividMediaName) ? vividMediaName : "",
            VividMediaTint = item["luma_media_tint"] is JsonValue vividMediaTintValue && vividMediaTintValue.TryGetValue<bool>(out var vividMediaTint) && vividMediaTint,
            VividMediaTintStrength = item["luma_media_tint_strength"] is JsonValue vividMediaTintStrengthValue && vividMediaTintStrengthValue.TryGetValue<int>(out var vividMediaTintStrength)
                ? Math.Clamp(vividMediaTintStrength, 0, 100)
                : 100,
            VividFlickGlobalColor = item["luma_vivid_flickglobal"] is JsonValue vividFlickGlobal && vividFlickGlobal.TryGetValue<bool>(out var vividFlickGlobalValue) && vividFlickGlobalValue,
            VividShowExLabel = !(item["luma_vivid_exlabel"] is JsonValue vividExLabel && vividExLabel.TryGetValue<bool>(out var vividExLabelValue) && !vividExLabelValue),
            VividNoOutline = item["luma_no_outline"] is JsonValue vividNoOutline && vividNoOutline.TryGetValue<bool>(out var vividNoOutlineValue) && vividNoOutlineValue,
            BgStartX = item["luma_bg_sx"] is JsonValue bgSx && bgSx.TryGetValue<double>(out var bgSxValue) ? bgSxValue : double.NaN,
            FreeX = item["luma_free_x"] is JsonValue freeX && freeX.TryGetValue<double>(out var freeXValue) ? freeXValue : double.NaN,
            BgEndX = item["luma_bg_ex"] is JsonValue bgEx && bgEx.TryGetValue<double>(out var bgExValue) ? bgExValue : double.NaN,
            BgStartWidth = item["luma_bg_sw"] is JsonValue bgSw && bgSw.TryGetValue<double>(out var bgSwValue) ? bgSwValue : double.NaN,
            BgEndWidth = item["luma_bg_ew"] is JsonValue bgEw && bgEw.TryGetValue<double>(out var bgEwValue) ? bgEwValue : double.NaN,
            BgCurveBefore = item["luma_bg_before"] is JsonValue bgBefore && bgBefore.TryGetValue<int>(out var bgBeforeValue) ? bgBeforeValue : 0,
            BgCurveAfter = item["luma_bg_after"] is JsonValue bgAfter && bgAfter.TryGetValue<int>(out var bgAfterValue) ? bgAfterValue : 0,
            BgWaveDensity = ReadDouble(item, "luma_bg_density", 4),
            BgAmpBefore = ReadDouble(item, "luma_bg_amp_before", 1),
            BgAmpAfter = ReadDouble(item, "luma_bg_amp_after", 1),
            BgFreeBounds = item["luma_bg_free"] is JsonValue bgFree && bgFree.TryGetValue<bool>(out var bgFreeValue) && bgFreeValue,
            BgNodes = item["luma_bg_nodes"] is JsonArray bgNodesArray
                ? bgNodesArray.OfType<JsonArray>().Select(pair => new VividBgNode
                {
                    Beat = pair.Count > 0 && pair[0] is JsonValue b && b.TryGetValue<double>(out var beatValue) ? beatValue : double.NaN,
                    X = pair.Count > 1 && pair[1] is JsonValue xv && xv.TryGetValue<double>(out var x) ? x : 0.5,
                    Width = pair.Count > 2 && pair[2] is JsonValue wv && wv.TryGetValue<double>(out var w) ? w : 0.25,
                    CurveAfter = pair.Count > 3 && pair[3] is JsonValue cv && cv.TryGetValue<int>(out var curve) ? curve : 0
                }).Where(node => double.IsFinite(node.Beat)).ToList()
                : null,
            SdvxFreePlacement = item["luma_sdvx_free"] is JsonValue sdvxFree && sdvxFree.TryGetValue<bool>(out var sdvxFreeValue) && sdvxFreeValue,
            SdvxOutOfBounds = item["luma_sdvx_oob"] is JsonValue sdvxOob && sdvxOob.TryGetValue<bool>(out var sdvxOobValue) && sdvxOobValue,
            SdvxSeamless = item["luma_sdvx_seamless"] is JsonValue sdvxSeam && sdvxSeam.TryGetValue<bool>(out var sdvxSeamValue) && sdvxSeamValue,
            SdvxEffect = item["luma_sdvx_effect"] is JsonValue sdvxEffect && sdvxEffect.TryGetValue<int>(out var sdvxEffectValue) ? sdvxEffectValue : 0,
            SdvxEffectStrength = item["luma_sdvx_strength"] is JsonValue sdvxStrength && sdvxStrength.TryGetValue<int>(out var sdvxStrengthValue) ? sdvxStrengthValue : 100,
            SdvxEffectMask = item["luma_sdvx_effects"] is JsonValue sdvxEffects && sdvxEffects.TryGetValue<int>(out var sdvxEffectsValue) ? sdvxEffectsValue : 0,
            SdvxWidthLanes = item["luma_sdvx_w"] is JsonValue sdvxW && sdvxW.TryGetValue<double>(out var sdvxWValue) && double.IsFinite(sdvxWValue) && sdvxWValue > 0 ? sdvxWValue : 0.5,
            SdvxOpacity = item["luma_sdvx_opacity"] is JsonValue sdvxOp && sdvxOp.TryGetValue<int>(out var sdvxOpValue) && sdvxOpValue > 0 ? sdvxOpValue : 50,
            SdvxCurveType = item["luma_sdvx_curve"] is JsonValue sdvxCurve && sdvxCurve.TryGetValue<string>(out var sdvxCurveValue) ? sdvxCurveValue : "B",
            OverflowColumn = item["luma_oob_col"] is JsonValue oobCol && oobCol.TryGetValue<int>(out var oobColValue) ? oobColValue : 0,
            UnknownData = hasTextSound
                ? OptionalUnknown(item, "beat", "column", "endbeat", "sound", "vol", "group", "luma_vivid_type", "luma_vivid_width", "luma_vivid_sub", "luma_vivid_subw", "luma_vivid_strict", "luma_vivid_mine", "luma_vivid_color", "luma_vivid_gradient", "luma_vivid_side", "luma_vivid_sound", "luma_vivid_opacity", "luma_vivid_dir", "luma_vivid_angle", "luma_vivid_curve", "luma_vivid_glyph", "luma_vivid_glyph_scale", "luma_vivid_glyph_scalex", "luma_vivid_glyph_straight", "luma_vivid_glyph_font", "luma_vivid_glyph_mode", "luma_media_data", "luma_media_name", "luma_media_tint", "luma_media_tint_strength", "luma_script_effect", "luma_vivid_flickglobal", "luma_vivid_exlabel", "luma_bg_sx", "luma_free_x", "luma_bg_ex", "luma_bg_sw", "luma_bg_ew", "luma_bg_before", "luma_bg_after", "luma_bg_free", "luma_bg_nodes", "luma_bg_density", "luma_bg_amp_before", "luma_bg_amp_after", "luma_sdvx_free", "luma_sdvx_oob", "luma_sdvx_seamless", "luma_sdvx_effect", "luma_sdvx_strength", "luma_sdvx_w", "luma_sdvx_opacity", "luma_sdvx_curve", "luma_sdvx_effects", "luma_oob_col")
                : OptionalUnknown(item, "beat", "column", "endbeat", "vol", "group", "luma_vivid_type", "luma_vivid_width", "luma_vivid_sub", "luma_vivid_subw", "luma_vivid_strict", "luma_vivid_mine", "luma_vivid_color", "luma_vivid_gradient", "luma_vivid_side", "luma_vivid_sound", "luma_vivid_opacity", "luma_vivid_dir", "luma_vivid_angle", "luma_vivid_curve", "luma_vivid_glyph", "luma_vivid_glyph_scale", "luma_vivid_glyph_scalex", "luma_vivid_glyph_straight", "luma_vivid_glyph_font", "luma_vivid_glyph_mode", "luma_media_data", "luma_media_name", "luma_media_tint", "luma_media_tint_strength", "luma_script_effect", "luma_vivid_flickglobal", "luma_vivid_exlabel", "luma_bg_sx", "luma_free_x", "luma_bg_ex", "luma_bg_sw", "luma_bg_ew", "luma_bg_before", "luma_bg_after", "luma_bg_free", "luma_bg_nodes", "luma_bg_density", "luma_bg_amp_before", "luma_bg_amp_after", "luma_sdvx_free", "luma_sdvx_oob", "luma_sdvx_seamless", "luma_sdvx_effect", "luma_sdvx_strength", "luma_sdvx_w", "luma_sdvx_opacity", "luma_sdvx_curve", "luma_sdvx_effects", "luma_oob_col")
        };
        return true;
    }

    public static void Save(ChartDocument document, string path)
    {
        document.Normalize();
        File.WriteAllText(path, Serialize(document));
        document.FilePath = path;
    }

    public static string Serialize(ChartDocument document)
    {
        if (document.IsRmFree) return SerializeRmFree(document);
        var unknownRoot = document.UnknownRoot.DeepClone().AsObject();
        var extra = unknownRoot.TryGetPropertyValue("extra", out var preservedExtra)
            ? preservedExtra?.DeepClone()
            : null;
        unknownRoot.Remove("extra");
        // Keep the same top-level envelope/order emitted by Malody itself:
        // meta, time, effect (optional), note, extension data, extra.
        var root = new JsonObject();
        var modeExt = document.UnknownModeExt.DeepClone().AsObject();
        var barBegin = modeExt["bar_begin"]?.DeepClone();
        modeExt.Remove("bar_begin");
        modeExt["column"] = document.KeyCount;
        modeExt["bar_begin"] = barBegin ?? JsonValue.Create(0);
        WriteStoryboardSkinModeExt(modeExt, document.Metadata);
        var song = document.UnknownSong.DeepClone().AsObject();
        song["title"] = document.Metadata.Title;
        song["titleorg"] = document.Metadata.TitleOriginal;
        song["artist"] = document.Metadata.Artist;
        song["artistorg"] = document.Metadata.ArtistOriginal;
        song["file"] = document.Metadata.AudioFile;
        song["bpm"] = document.Metadata.Bpm;
        var meta = document.UnknownMeta.DeepClone().AsObject();
        if (!meta.ContainsKey("id")) meta["id"] = 0;
        if (!meta.ContainsKey("aimode")) meta["aimode"] = "";
        meta["creator"] = document.Metadata.Creator;
        meta["cover"] = document.Metadata.CoverFile;
        meta["background"] = document.Metadata.BackgroundFile;
        WriteVideoAndStoryboardMeta(meta, document.Metadata);
        meta["version"] = document.Metadata.Version;
        meta["preview"] = document.Metadata.PreviewTime;
        meta["mode"] = 0;
        meta["mode_ext"] = modeExt;
        meta["song"] = song;
        root["meta"] = meta;

        root["time"] = new JsonArray(document.Timing.Where(t => t.Bpm.HasValue).OrderBy(t => t.Beat).Select(t =>
        {
            var item = t.UnknownData?.DeepClone().AsObject() ?? [];
            item["beat"] = WriteBeat(t.Beat);
            item["bpm"] = t.Bpm;
            item["delay"] = t.Delay;
            return (JsonNode)item;
        }).ToArray());

        var effectNodes = document.Timing.Where(t => t.Effect.HasValue).OrderBy(t => t.Beat).Select(t =>
        {
            var name = EffectNumberText.CanonicalName(t.Effect!.Value, t.EffectFieldName);
            var number = EffectNumberText.TryParse(t.EffectValueText, out _)
                ? JsonNode.Parse(t.EffectValueText.Trim())
                : JsonValue.Create(t.EffectValue);
            var effect = new JsonObject { ["beat"] = WriteBeat(t.Beat) };
            // A combined BPM/Effect row keeps Malody time data in UnknownData;
            // only an effect-only row carries the imported effect endbeat.
            if (!t.Bpm.HasValue && t.UnknownData?["endbeat"] is { } endBeat)
                effect["endbeat"] = endBeat.DeepClone();
            effect[name] = number;
            return (JsonNode)effect;
        }).Concat(document.UnknownEffects.Select(e => (JsonNode)e.DeepClone())).ToArray();
        if (effectNodes.Length > 0) root["effect"] = new JsonArray(effectNodes); else root.Remove("effect");

        var officialNotes = document.Notes.Where(n => !n.IsDraft).OrderBy(n => n.Beat).ThenBy(n => n.Lane).Select(note =>
        {
            var obj = note.UnknownData?.DeepClone().AsObject() ?? [];
            obj["beat"] = WriteBeat(note.Beat);
            obj["column"] = note.Lane;
            if (note.EndBeat.HasValue) obj["endbeat"] = WriteBeat(note.EndBeat.Value);
            if (!string.IsNullOrWhiteSpace(note.Sound)) obj["sound"] = note.Sound;
            if (note.Volume != 100) obj["vol"] = note.Volume;
            if (note.Group != 0) obj["group"] = note.Group;
            if (document.IsVivid4Ksp && note.VividType.HasValue) obj["luma_vivid_type"] = note.VividType.Value;
            if (document.IsVivid4Ksp && note.VividWidth > 0) obj["luma_vivid_width"] = note.VividWidth;
            if (document.IsVivid4Ksp && note.VividSubColumn >= 0) obj["luma_vivid_sub"] = Math.Clamp(note.VividSubColumn, 0, 3);
            if (document.IsVivid4Ksp && note.VividSubWidth > 0) obj["luma_vivid_subw"] = Math.Clamp(note.VividSubWidth, 1, 16);
            if (document.IsVivid4Ksp && note.DecalWidthStartQuarters > 0) obj["luma_decal_w0"] = Math.Clamp(note.DecalWidthStartQuarters, 1, 16);
            if (document.IsVivid4Ksp && note.DecalWidthEndQuarters > 0) obj["luma_decal_w1"] = Math.Clamp(note.DecalWidthEndQuarters, 1, 16);
            if (document.IsVivid4Ksp && note.VividStrict) obj["luma_vivid_strict"] = true;
            if (document.IsVivid4Ksp && note.VividMine) obj["luma_vivid_mine"] = true;
            if (document.IsVivid4Ksp && !string.IsNullOrWhiteSpace(note.VividColor)) obj["luma_vivid_color"] = note.VividColor;
            if (document.IsVivid4Ksp && !string.IsNullOrWhiteSpace(note.VividGradient)) obj["luma_vivid_gradient"] = note.VividGradient;
            if (document.IsVivid4Ksp && !string.IsNullOrWhiteSpace(note.VividScriptEffect)) obj["luma_script_effect"] = note.VividScriptEffect;
            if (document.IsVivid4Ksp && note.VividSideColor) obj["luma_vivid_side"] = true;
            if (document.IsVivid4Ksp && !note.VividPlaySound) obj["luma_vivid_sound"] = false;
            if (document.IsVivid4Ksp && note.VividOpacity != 50) obj["luma_vivid_opacity"] = note.VividOpacity;
            if (document.IsVivid4Ksp && note.VividOpacityExplicit) obj["luma_opacity_explicit"] = true;
            if (document.IsVivid4Ksp && double.IsFinite(note.FreeX)) obj["luma_free_x"] = note.FreeX;
            if (document.IsVivid4Ksp && note.VividOpacityHead >= 0) obj["luma_vivid_opacity_head"] = Math.Clamp(note.VividOpacityHead, 0, 100);
            if (document.IsVivid4Ksp && note.VividOpacityTail >= 0) obj["luma_vivid_opacity_tail"] = Math.Clamp(note.VividOpacityTail, 0, 100);
            if (document.IsVivid4Ksp && !string.IsNullOrWhiteSpace(note.VividGradientOpacities)) obj["luma_vivid_gradient_opacity"] = note.VividGradientOpacities;
            if (document.IsVivid4Ksp && note.VividDirection != 0) obj["luma_vivid_dir"] = note.VividDirection;
            if (document.IsVivid4Ksp && Math.Abs(note.VividAngle) > 1e-9) obj["luma_vivid_angle"] = note.VividAngle;
            if (document.IsVivid4Ksp && Math.Abs(note.VividCurve) > 1e-9) obj["luma_vivid_curve"] = note.VividCurve;
            if (document.IsVivid4Ksp && !string.IsNullOrEmpty(note.VividGlyph))
            {
                obj["luma_vivid_glyph"] = note.VividGlyph;
                if (Math.Abs(note.VividGlyphScale - 1.0) > 1e-9)
                    obj["luma_vivid_glyph_scale"] = Math.Clamp(note.VividGlyphScale, 0.05, 16.0);
                if (Math.Abs(note.VividGlyphScaleX - 1.0) > 1e-9)
                    obj["luma_vivid_glyph_scalex"] = Math.Clamp(note.VividGlyphScaleX, 0.05, 16.0);
                if (note.VividGlyphStraight) obj["luma_vivid_glyph_straight"] = true;
                if (!string.IsNullOrWhiteSpace(note.VividGlyphFontFamily))
                    obj["luma_vivid_glyph_font"] = note.VividGlyphFontFamily;
                if (note.VividGlyphRenderMode != 0)
                    obj["luma_vivid_glyph_mode"] = Math.Clamp(note.VividGlyphRenderMode, 0, 2);
            }
            if (document.IsVivid4Ksp && note.VividType == 40)
            {
                if (!string.IsNullOrWhiteSpace(note.VividMediaData)) obj["luma_media_data"] = note.VividMediaData;
                if (!string.IsNullOrWhiteSpace(note.VividMediaName)) obj["luma_media_name"] = note.VividMediaName;
                if (note.VividMediaTint) obj["luma_media_tint"] = true;
                if (note.VividMediaTintStrength != 100)
                    obj["luma_media_tint_strength"] = Math.Clamp(note.VividMediaTintStrength, 0, 100);
            }
            if (document.IsVivid4Ksp && note.VividFlickGlobalColor) obj["luma_vivid_flickglobal"] = true;
            if (document.IsVivid4Ksp && !note.VividShowExLabel) obj["luma_vivid_exlabel"] = false;
            if (document.IsVivid4Ksp && VividNoteStyle.FromNote(note).NoOutline || (document.IsVivid4Ksp && note.VividNoOutline)) obj["luma_no_outline"] = true;
            if (document.IsVivid4Ksp && note.OverflowColumn != 0) obj["luma_oob_col"] = note.OverflowColumn;
            if (document.IsVivid4Ksp && note.VividType is 20 or 21 or 22 or 23)
            {
                if (note.SdvxFreePlacement) obj["luma_sdvx_free"] = true;
                if (note.SdvxOutOfBounds) obj["luma_sdvx_oob"] = true;
                if (note.SdvxSeamless) obj["luma_sdvx_seamless"] = true;
                if (note.SdvxEffect != 0) obj["luma_sdvx_effect"] = note.SdvxEffect;
                var effectMask = VividNoteStyle.FromNote(note).EffectiveSdvxEffectMask;
                if (effectMask != 0) obj["luma_sdvx_effects"] = effectMask;
                if (note.SdvxEffectStrength != 100) obj["luma_sdvx_strength"] = note.SdvxEffectStrength;
                var defaultWidth = note.VividType == 21 ? 2 : note.VividType == 23 ? 1 : 0.5;
                if (Math.Abs(note.SdvxWidthLanes - defaultWidth) > 1e-9)
                    obj["luma_sdvx_w"] = note.SdvxWidthLanes;
                if (note.SdvxOpacity != 50) obj["luma_sdvx_opacity"] = note.SdvxOpacity;
                if (note.VividType is 20 or 22 && !string.IsNullOrWhiteSpace(note.SdvxCurveType))
                    obj["luma_sdvx_curve"] = VividNoteStyle.NormalizeArcCurveType(note.SdvxCurveType);
            }
            if (document.IsVivid4Ksp && (note.VividBackground || note.VividType == 40 ||
                                         note.VividType is 20 or 21 or 22 or 23 or 30 or 31))
            {
                if (double.IsFinite(note.BgStartX)) obj["luma_bg_sx"] = note.BgStartX;
                if (double.IsFinite(note.BgEndX)) obj["luma_bg_ex"] = note.BgEndX;
                if (double.IsFinite(note.BgStartWidth)) obj["luma_bg_sw"] = note.BgStartWidth;
                if (double.IsFinite(note.BgEndWidth)) obj["luma_bg_ew"] = note.BgEndWidth;
                if (note.BgCurveBefore != 0) obj["luma_bg_before"] = note.BgCurveBefore;
                if (note.BgCurveAfter != 0) obj["luma_bg_after"] = note.BgCurveAfter;
                if (Math.Abs(note.BgWaveDensity - 4) > 1e-9) obj["luma_bg_density"] = note.BgWaveDensity;
                if (Math.Abs(note.BgAmpBefore - 1) > 1e-9) obj["luma_bg_amp_before"] = note.BgAmpBefore;
                if (Math.Abs(note.BgAmpAfter - 1) > 1e-9) obj["luma_bg_amp_after"] = note.BgAmpAfter;
                if (note.BgFreeBounds) obj["luma_bg_free"] = true;
                if (note.BgNodes is { Count: >= 2 })
                {
                    var nodesArray = new JsonArray();
                    foreach (var node in note.BgNodes.OrderBy(n => n.Beat))
                    {
                        nodesArray.Add(new JsonArray(
                            JsonValue.Create(node.Beat),
                            JsonValue.Create(node.X),
                            JsonValue.Create(node.Width),
                            JsonValue.Create(node.CurveAfter)));
                    }
                    obj["luma_bg_nodes"] = nodesArray;
                }
            }
            return (JsonNode)obj;
        }).ToList();
        var preservedNotes = document.UnknownNotes.Select(note => note.DeepClone().AsObject()).ToList();
        var backgroundMusic = preservedNotes.FirstOrDefault(note => ReadInt(note, "type", 0) == 1);
        if (!string.IsNullOrWhiteSpace(document.Metadata.AudioFile))
        {
            backgroundMusic ??= new JsonObject { ["beat"] = WriteBeat(BeatPosition.Zero), ["type"] = 1 };
            if (!preservedNotes.Contains(backgroundMusic)) preservedNotes.Add(backgroundMusic);
            backgroundMusic["sound"] = document.Metadata.AudioFile;
            var timingOffset = TimingMap.FindSongOffsetTiming(document.Timing)?.Delay ?? 0;
            var preservedOffset = ReadDouble(backgroundMusic, "offset", timingOffset);
            backgroundMusic["offset"] = ToMalodyOffset(
                double.IsFinite(preservedOffset) ? preservedOffset : timingOffset);
        }
        root["note"] = new JsonArray(officialNotes.Concat(preservedNotes.Select(note => (JsonNode)note)).ToArray());
        var draftNodes = document.Notes.Where(n => n.IsDraft).OrderBy(n => n.Beat).ThenBy(n => n.DraftColumn).Select(note =>
        {
            var obj = note.UnknownData?.DeepClone().AsObject() ?? [];
            obj["beat"] = WriteBeat(note.Beat);
            obj["column"] = note.DraftColumn;
            if (note.EndBeat.HasValue) obj["endbeat"] = WriteBeat(note.EndBeat.Value);
            if (!string.IsNullOrWhiteSpace(note.Sound)) obj["sound"] = note.Sound;
            if (note.Volume != 100) obj["vol"] = note.Volume;
            if (note.Group != 0) obj["group"] = note.Group;
            return (JsonNode)obj;
        }).ToArray();
        root.Remove("_luma_draft_notes");
        if (draftNodes.Length > 0) root["noteref"] = new JsonArray(draftNodes); else root.Remove("noteref");
        foreach (var pair in unknownRoot)
        {
            if (pair.Key == "_luma_vivid") continue;
            root[pair.Key] = pair.Value?.DeepClone();
        }
        if (document.IsVivid4Ksp && document.Vivid != null)
            root["_luma_vivid"] = document.Vivid.ToJson();
        root["extra"] = extra;
        return root.ToJsonString(Options);
    }

    /// <summary>
    /// Serializes a native ChartDocument as MalodyV Slide Free RM (mode 7).
    /// Taps/flicks carry x + w (+ dir for flicks); slides carry one note with
    /// seg[{beat, x}] where beat is relative to the head and x is relative to
    /// the head x. No key-mode column/endbeat fields are emitted.
    /// </summary>
    private static string SerializeRmFree(ChartDocument document)
    {
        if (document.KeyCount is not (4 or 5 or 6))
            throw new NotSupportedException(
                LocalizationCatalog.Format("RM Free 导出仅支持 4K / 5K / 6K；当前谱面是 {0}K。", document.KeyCount));

        var unknownRoot = document.UnknownRoot.DeepClone().AsObject();
        var extra = unknownRoot.TryGetPropertyValue("extra", out var preservedExtra)
            ? preservedExtra?.DeepClone()
            : null;
        unknownRoot.Remove("extra");
        var root = new JsonObject();

        var modeExt = document.UnknownModeExt.DeepClone().AsObject();
        modeExt.Remove("column");
        modeExt["bar_begin"] = document.RmBarBegin;
        WriteStoryboardSkinModeExt(modeExt, document.Metadata);

        var song = document.UnknownSong.DeepClone().AsObject();
        song["title"] = document.Metadata.Title;
        song["titleorg"] = document.Metadata.TitleOriginal;
        song["artist"] = document.Metadata.Artist;
        song["artistorg"] = document.Metadata.ArtistOriginal;
        song["file"] = document.Metadata.AudioFile;
        song["bpm"] = document.Metadata.Bpm;

        var meta = document.UnknownMeta.DeepClone().AsObject();
        if (!meta.ContainsKey("id")) meta["id"] = 0;
        if (!meta.ContainsKey("aimode")) meta["aimode"] = "";
        meta.Remove("preview");
        if (document.Metadata.PreviewTime > 0) meta["preview"] = document.Metadata.PreviewTime;
        meta["creator"] = document.Metadata.Creator;
        meta["cover"] = document.Metadata.CoverFile;
        meta["background"] = document.Metadata.BackgroundFile;
        WriteVideoAndStoryboardMeta(meta, document.Metadata);
        meta["version"] = document.Metadata.Version;
        meta["mode"] = 7;
        meta["mode_ext"] = modeExt;
        meta["song"] = song;
        root["meta"] = meta;

        root["time"] = new JsonArray(document.Timing
            .Where(t => t.Bpm.HasValue)
            .OrderBy(t => t.Beat)
            .Select(t =>
            {
                var item = t.UnknownData?.DeepClone().AsObject() ?? [];
                item["beat"] = WriteBeat(t.Beat);
                item["bpm"] = t.Bpm;
                // RM Free files store delay in seconds.
                item["delay"] = Math.Round(t.Delay / 1000d, 9, MidpointRounding.AwayFromZero);
                return (JsonNode)item;
            }).ToArray());

        if (document.UnknownEffects.Count > 0)
            root["effect"] = new JsonArray(document.UnknownEffects.Select(e => (JsonNode)e.DeepClone()).ToArray());

        var keyCount = document.KeyCount;
        var tapWidth = RmFreeRules.TapWidth(keyCount);
        var slideWidth = RmFreeRules.SlideWidth(keyCount);
        var notes = new JsonArray();
        var ordered = document.Notes
            .Where(note => !note.IsDraft)
            .Select((note, index) => (note, index))
            .OrderBy(entry => entry.note.Beat)
            .ThenBy(entry => entry.note.EffectiveRmX(keyCount))
            .ThenBy(entry => (int)(entry.note.RmKind ?? RmNoteKind.Tap))
            .ThenBy(entry => entry.index)
            .Select(entry => entry.note);
        foreach (var note in ordered)
        {
            var item = note.UnknownData?.DeepClone().AsObject() ?? new JsonObject();
            item.Remove("type");
            item.Remove("column");
            item.Remove("endbeat");
            item.Remove("dir");
            item.Remove("seg");
            item.Remove("ksh");
            item.Remove("ksm");
            item.Remove("kst");
            item["beat"] = WriteBeat(note.Beat);
            var x = note.EffectiveRmX(keyCount);
            item["x"] = x;
            // RM 折线分组: persist the optional note group (0 = ungrouped).
            if (note.Group != 0) item["group"] = note.Group;
            else item.Remove("group");
            if (document.IsVivid4Ksp) WriteVividNoteFields(item, note, document);
            var kind = note.RmKind ?? RmNoteKind.Tap;
            switch (kind)
            {
                case RmNoteKind.FlickLeft:
                case RmNoteKind.FlickRight:
                    item["w"] = RmFreeRules.FlickWidth(keyCount, note.RmFlickUnits);
                    item["dir"] = kind == RmNoteKind.FlickRight ? 2 : 8;
                    break;
                case RmNoteKind.Slide:
                    var head = RmBeatBridge.ToRmBeat(note.Beat);
                    var segments = new JsonArray();
                    if (note.RmSlidePoints is { Count: > 0 })
                    {
                        foreach (var point in note.RmSlidePoints
                                     .Select((point, index) => (point, index))
                                     .OrderBy(entry => entry.point.Beat.Ticks)
                                     .ThenBy(entry => entry.index)
                                     .Select(entry => entry.point))
                        {
                            var relative = point.Beat - head;
                            if (relative.Ticks < 0) continue;
                            var segment = new JsonObject
                            {
                                ["beat"] = WriteRmBeat(relative)
                            };
                            var dx = point.X - x;
                            if (dx != 0) segment["x"] = dx;
                            segments.Add(segment);
                        }
                    }
                    if (segments.Count > 0)
                    {
                        item["w"] = slideWidth;
                        item["seg"] = segments;
                        // 0.2.9: the three Key-sound switches are global (they apply to
                        // every RM polyline, existing or new), so the export always
                        // follows RmSlideKeysoundPreferences instead of stale per-note flags.
                        if (!RmSlideKeysoundPreferences.Head) item["ksh"] = 0; else item.Remove("ksh");
                        if (!RmSlideKeysoundPreferences.Node) item["ksm"] = 0; else item.Remove("ksm");
                        if (!RmSlideKeysoundPreferences.Tail) item["kst"] = 0; else item.Remove("kst");
                    }
                    else
                    {
                        item["w"] = tapWidth;
                    }
                    break;
                default:
                    item["w"] = tapWidth;
                    break;
            }
            notes.Add(item);
        }

        var preservedNotes = document.UnknownNotes
            .Where(note => ReadInt(note, "type", 0) != 1)
            .Select(note => note.DeepClone().AsObject())
            .ToList();
        foreach (var preserved in preservedNotes) notes.Add(preserved);

        var backgroundMusic = document.UnknownNotes.FirstOrDefault(note => ReadInt(note, "type", 0) == 1);
        if (!string.IsNullOrWhiteSpace(document.Metadata.AudioFile))
        {
            backgroundMusic ??= new JsonObject { ["beat"] = WriteBeat(BeatPosition.Zero), ["type"] = 1 };
            backgroundMusic["beat"] = WriteBeat(BeatPosition.Zero);
            backgroundMusic["type"] = 1;
            backgroundMusic["sound"] = document.Metadata.AudioFile;
            // RM timing rows store delay in seconds, but Malody's BGM marker
            // still expects the song offset in milliseconds (same as Key mode).
            // Fill it from the timing offset (or keep an independent imported
            // offset) so exported MCZ files carry a non-empty initial offset.
            var timingOffset = TimingMap.FindSongOffsetTiming(document.Timing)?.Delay ?? 0;
            var preservedOffset = ReadDouble(backgroundMusic, "offset", timingOffset);
            backgroundMusic["offset"] = ToMalodyOffset(
                double.IsFinite(preservedOffset) ? preservedOffset : timingOffset);
            notes.Add(backgroundMusic);
        }
        root["note"] = notes;

        foreach (var pair in unknownRoot)
            root[pair.Key] = pair.Value?.DeepClone();
        // 风味4K + RM round-trips: keep the vivid payload so converting back
        // to 风味4K restores OOB/colour/extra notes instead of losing them.
        if (document.IsVivid4Ksp && document.Vivid != null)
            root["_luma_vivid"] = document.Vivid.ToJson();
        root["extra"] = extra;
        return root.ToJsonString(Options);
    }

    private static JsonArray WriteRmBeat(RmBeat beat) => [beat.Bar, beat.Num, beat.Den];

    private static int ToMalodyOffset(double value) => (int)Math.Clamp(
        Math.Round(value, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);

    private static readonly Dictionary<string, TimingEffectKind> OfficialEffectNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["scroll"] = TimingEffectKind.Scroll, ["jump"] = TimingEffectKind.Jump,
        ["hs"] = TimingEffectKind.HS, ["sign"] = TimingEffectKind.Sign
    };
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ogg", ".mp3", ".wav", ".flac", ".m4a", ".aac"
    };

    /// <summary>
    /// Reads a Malody [bar, numerator, denominator] beat. A missing beat keeps
    /// the historical beat-0 fallback; integral decimals such as 2.0 are
    /// accepted. Wrong types, a zero denominator or an expression that cannot
    /// be represented fail this record only instead of the whole chart.
    /// </summary>
    private static bool TryReadBeat(JsonNode? node, out BeatPosition beat)
    {
        beat = BeatPosition.Zero;
        if (node is null) return true;
        if (node is not JsonArray array || array.Count < 3 ||
            !TryReadInteger(array[0], 0, out var bar) ||
            !TryReadInteger(array[1], 0, out var numerator) ||
            !TryReadInteger(array[2], 1, out var denominator) ||
            denominator == 0)
            return false;
        try
        {
            beat = Math.Abs((long)denominator) <= BeatPosition.MaximumPreservedDenominator
                ? BeatPosition.Preserve(bar, numerator, denominator)
                : new BeatPosition(bar, numerator, denominator);
            return beat.Denominator <= BeatPosition.MaximumPreservedDenominator;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool TryReadInteger(JsonNode? node, int fallback, out int value)
    {
        value = fallback;
        if (node is null) return true;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue(out value)) return true;
        if (json.TryGetValue<double>(out var number) && double.IsFinite(number) &&
            number == Math.Round(number) && number is >= int.MinValue and <= int.MaxValue)
        {
            value = (int)number;
            return true;
        }
        value = fallback;
        return false;
    }

    /// <summary>
    /// Writes the Luma vivid fields for an RM note too, so 风味4K + RM round-trips
    /// keep colour/gradient/opacity/extra-note data instead of dropping it.
    /// </summary>
    private static void WriteVividNoteFields(JsonObject obj, ChartNote note, ChartDocument document)
    {
        if (note.VividType.HasValue) obj["luma_vivid_type"] = note.VividType.Value;
        if (note.VividWidth > 0) obj["luma_vivid_width"] = note.VividWidth;
        if (note.VividSubColumn >= 0) obj["luma_vivid_sub"] = Math.Clamp(note.VividSubColumn, 0, 3);
        if (note.VividSubWidth > 0) obj["luma_vivid_subw"] = Math.Clamp(note.VividSubWidth, 1, 16);
        if (note.DecalWidthStartQuarters > 0) obj["luma_decal_w0"] = Math.Clamp(note.DecalWidthStartQuarters, 1, 16);
        if (note.DecalWidthEndQuarters > 0) obj["luma_decal_w1"] = Math.Clamp(note.DecalWidthEndQuarters, 1, 16);
        if (note.VividStrict) obj["luma_vivid_strict"] = true;
        if (note.VividMine) obj["luma_vivid_mine"] = true;
        if (!string.IsNullOrWhiteSpace(note.VividColor)) obj["luma_vivid_color"] = note.VividColor;
        if (!string.IsNullOrWhiteSpace(note.VividGradient)) obj["luma_vivid_gradient"] = note.VividGradient;
        if (!string.IsNullOrWhiteSpace(note.VividGradientOpacities)) obj["luma_vivid_gradient_opacity"] = note.VividGradientOpacities;
        if (!string.IsNullOrWhiteSpace(note.VividScriptEffect)) obj["luma_script_effect"] = note.VividScriptEffect;
        if (note.VividSideColor) obj["luma_vivid_side"] = true;
        if (!note.VividPlaySound) obj["luma_vivid_sound"] = false;
        if (note.VividOpacity != 50) obj["luma_vivid_opacity"] = note.VividOpacity;
        if (note.VividOpacityExplicit) obj["luma_opacity_explicit"] = true;
        if (double.IsFinite(note.FreeX)) obj["luma_free_x"] = note.FreeX;
        if (note.VividOpacityHead >= 0) obj["luma_vivid_opacity_head"] = Math.Clamp(note.VividOpacityHead, 0, 100);
        if (note.VividOpacityTail >= 0) obj["luma_vivid_opacity_tail"] = Math.Clamp(note.VividOpacityTail, 0, 100);
        if (note.VividDirection != 0) obj["luma_vivid_dir"] = note.VividDirection;
        if (Math.Abs(note.VividAngle) > 1e-9) obj["luma_vivid_angle"] = note.VividAngle;
        if (Math.Abs(note.VividCurve) > 1e-9) obj["luma_vivid_curve"] = note.VividCurve;
        if (!string.IsNullOrEmpty(note.VividGlyph))
        {
            obj["luma_vivid_glyph"] = note.VividGlyph;
            if (Math.Abs(note.VividGlyphScale - 1.0) > 1e-9) obj["luma_vivid_glyph_scale"] = Math.Clamp(note.VividGlyphScale, 0.05, 16.0);
            if (Math.Abs(note.VividGlyphScaleX - 1.0) > 1e-9) obj["luma_vivid_glyph_scalex"] = Math.Clamp(note.VividGlyphScaleX, 0.05, 16.0);
            if (note.VividGlyphStraight) obj["luma_vivid_glyph_straight"] = true;
            if (!string.IsNullOrWhiteSpace(note.VividGlyphFontFamily)) obj["luma_vivid_glyph_font"] = note.VividGlyphFontFamily;
            if (note.VividGlyphRenderMode != 0) obj["luma_vivid_glyph_mode"] = Math.Clamp(note.VividGlyphRenderMode, 0, 2);
        }
        if (note.VividType == 40)
        {
            if (!string.IsNullOrWhiteSpace(note.VividMediaData)) obj["luma_media_data"] = note.VividMediaData;
            if (!string.IsNullOrWhiteSpace(note.VividMediaName)) obj["luma_media_name"] = note.VividMediaName;
            if (note.VividMediaTint) obj["luma_media_tint"] = true;
            if (note.VividMediaTintStrength != 100) obj["luma_media_tint_strength"] = Math.Clamp(note.VividMediaTintStrength, 0, 100);
        }
        if (note.VividFlickGlobalColor) obj["luma_vivid_flickglobal"] = true;
        if (!note.VividShowExLabel) obj["luma_vivid_exlabel"] = false;
        if (note.VividNoOutline) obj["luma_no_outline"] = true;
        if (note.OverflowColumn != 0) obj["luma_oob_col"] = note.OverflowColumn;
        if (note.VividType is 20 or 21 or 22 or 23)
        {
            if (note.SdvxFreePlacement) obj["luma_sdvx_free"] = true;
            if (note.SdvxOutOfBounds) obj["luma_sdvx_oob"] = true;
            if (note.SdvxSeamless) obj["luma_sdvx_seamless"] = true;
            if (note.SdvxEffect != 0) obj["luma_sdvx_effect"] = note.SdvxEffect;
            var effectMask = VividNoteStyle.FromNote(note).EffectiveSdvxEffectMask;
            if (effectMask != 0) obj["luma_sdvx_effects"] = effectMask;
            if (note.SdvxEffectStrength != 100) obj["luma_sdvx_strength"] = note.SdvxEffectStrength;
            var defaultWidth = note.VividType == 21 ? 2 : note.VividType == 23 ? 1 : 0.5;
            if (Math.Abs(note.SdvxWidthLanes - defaultWidth) > 1e-9) obj["luma_sdvx_w"] = note.SdvxWidthLanes;
            if (note.SdvxOpacity != 50) obj["luma_sdvx_opacity"] = note.SdvxOpacity;
            if (note.VividType is 20 or 22 && !string.IsNullOrWhiteSpace(note.SdvxCurveType))
                obj["luma_sdvx_curve"] = VividNoteStyle.NormalizeArcCurveType(note.SdvxCurveType);
        }
        if (note.VividBackground || note.VividType == 40 || note.VividType is 20 or 21 or 22 or 23 or 30 or 31)
        {
            if (double.IsFinite(note.BgStartX)) obj["luma_bg_sx"] = note.BgStartX;
            if (double.IsFinite(note.BgEndX)) obj["luma_bg_ex"] = note.BgEndX;
            if (double.IsFinite(note.BgStartWidth)) obj["luma_bg_sw"] = note.BgStartWidth;
            if (double.IsFinite(note.BgEndWidth)) obj["luma_bg_ew"] = note.BgEndWidth;
            if (note.BgCurveBefore != 0) obj["luma_bg_before"] = note.BgCurveBefore;
            if (note.BgCurveAfter != 0) obj["luma_bg_after"] = note.BgCurveAfter;
            if (Math.Abs(note.BgWaveDensity - 4) > 1e-9) obj["luma_bg_density"] = note.BgWaveDensity;
            if (Math.Abs(note.BgAmpBefore - 1) > 1e-9) obj["luma_bg_amp_before"] = note.BgAmpBefore;
            if (Math.Abs(note.BgAmpAfter - 1) > 1e-9) obj["luma_bg_amp_after"] = note.BgAmpAfter;
            if (note.BgFreeBounds) obj["luma_bg_free"] = true;
            if (note.BgNodes is { Count: >= 2 })
            {
                var nodesArray = new JsonArray();
                foreach (var node in note.BgNodes.OrderBy(n => n.Beat))
                    nodesArray.Add(new JsonArray(node.Beat, node.X, node.Width, node.CurveAfter));
                obj["luma_bg_nodes"] = nodesArray;
            }
        }
    }

    private static JsonArray WriteBeat(BeatPosition beat) => [beat.Bar, beat.Numerator, beat.Denominator];
    private static string ReadString(JsonObject obj, string name, string fallback) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;
    private static int ReadInt(JsonObject obj, string name, int fallback) =>
        obj[name] is JsonValue && TryReadInteger(obj[name], fallback, out var value) ? value : fallback;
    private static double ReadDouble(JsonObject obj, string name, double fallback) => obj[name] is JsonValue v && v.TryGetValue<double>(out var value) ? value : fallback;

    /// <summary>
    /// MalodyV legacy key / RM metadata: meta.video is the background video and
    /// meta.bga is the storyboard script (.uis). Empty values drop the key so a
    /// cleared video/storyboard does not leave a stale reference behind.
    /// </summary>
    private static void WriteVideoAndStoryboardMeta(JsonObject meta, ChartMetadata metadata)
    {
        if (metadata.RmSlideOutOfBoundsEnabled) meta["_luma_rm_slide_oob"] = 1;
        else meta.Remove("_luma_rm_slide_oob");
        // RM 折线分组 (colour chosen at the start of each polyline + optional
        // note-group assignment). Only persisted when enabled; the default blue
        // is implied when the colour key is absent.
        if (metadata.RmSlideGroupingEnabled)
        {
            meta["_luma_rm_slide_group"] = 1;
            // Blue is the default (key absent); red and any custom colour are written.
            var groupColor = RmFreeRules.NormalizeSlideColor(metadata.RmSlideGroupColor);
            if (!string.Equals(groupColor, RmFreeRules.SlideGroupBlue, StringComparison.OrdinalIgnoreCase))
                meta["_luma_rm_slide_color"] = groupColor;
            else
                meta.Remove("_luma_rm_slide_color");
            if (metadata.RmSlideGroupAddToGroup) meta["_luma_rm_slide_group_add"] = 1;
            else meta.Remove("_luma_rm_slide_group_add");
        }
        else
        {
            meta.Remove("_luma_rm_slide_group");
            meta.Remove("_luma_rm_slide_color");
            meta.Remove("_luma_rm_slide_group_add");
        }
        if (string.IsNullOrWhiteSpace(metadata.VideoFile)) meta.Remove("video");
        else meta["video"] = metadata.VideoFile;
        if (string.IsNullOrWhiteSpace(metadata.StoryboardFile)) meta.Remove("bga");
        else meta["bga"] = metadata.StoryboardFile;
        if (double.IsFinite(metadata.VideoOffsetMs) && Math.Abs(metadata.VideoOffsetMs) > 1e-9)
            meta["_luma_video_offset"] = metadata.VideoOffsetMs;
        else
            meta.Remove("_luma_video_offset");
        if (string.IsNullOrWhiteSpace(metadata.PlaybackVideoFile)) meta.Remove("_luma_playback_video");
        else meta["_luma_playback_video"] = metadata.PlaybackVideoFile;
        // Editor-only looping background layer and its visual adjustments.
        if (string.IsNullOrWhiteSpace(metadata.EditorBackgroundMediaFile)) meta.Remove("_luma_editor_bg_media");
        else meta["_luma_editor_bg_media"] = metadata.EditorBackgroundMediaFile;
        if (metadata.EditorBackgroundOpacity != 100) meta["_luma_editor_bg_opacity"] = Math.Clamp(metadata.EditorBackgroundOpacity, 0, 100);
        else meta.Remove("_luma_editor_bg_opacity");
        if (metadata.EditorBackgroundBrightness != 100) meta["_luma_editor_bg_brightness"] = Math.Clamp(metadata.EditorBackgroundBrightness, 0, 200);
        else meta.Remove("_luma_editor_bg_brightness");
        if (!string.IsNullOrWhiteSpace(metadata.EditorBackgroundTint) && metadata.EditorBackgroundTintPercent > 0)
        {
            meta["_luma_editor_bg_tint"] = metadata.EditorBackgroundTint;
            meta["_luma_editor_bg_tint_percent"] = Math.Clamp(metadata.EditorBackgroundTintPercent, 0, 100);
        }
        else
        {
            meta.Remove("_luma_editor_bg_tint");
            meta.Remove("_luma_editor_bg_tint_percent");
        }
        if (!metadata.EditorBackgroundLoop) meta["_luma_editor_bg_loop"] = 0; else meta.Remove("_luma_editor_bg_loop");
        if (!metadata.EditorBackgroundPlaying) meta["_luma_editor_bg_play"] = 0; else meta.Remove("_luma_editor_bg_play");
    }

    /// <summary>meta.mode_ext.skin tells MalodyV's ScenePlay.PrepareSkin to load a chart-specific SkinFile (.asm).</summary>
    private static void WriteStoryboardSkinModeExt(JsonObject modeExt, ChartMetadata metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata.StoryboardSkinFile)) modeExt.Remove("skin");
        else modeExt["skin"] = metadata.StoryboardSkinFile;
    }

    private static JsonObject Without(JsonObject source, params string[] knownNames)
    {
        var result = source.DeepClone().AsObject();
        foreach (var name in knownNames) result.Remove(name);
        return result;
    }

    private static JsonObject? OptionalUnknown(JsonObject source, params string[] knownNames)
    {
        var result = Without(source, knownNames);
        return result.Count == 0 ? null : result;
    }
}
