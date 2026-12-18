using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LumaChart.Core.IO;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;

namespace LumaChart.Core.Vivid;

/// <summary>
/// vivid/stasis 4KSP note picker state: kind (0 single, 1 bumper, 2 hold,
/// 9 EX, 10 background decoration, 11 long bumper, 12 single-lane bumper,
/// 13 flick), lane span 1..4, strict/mine, optional color, side-color and
/// background opacity/sound options.
/// </summary>
public readonly record struct VividNoteStyle(int Width, bool Strict, bool Mine, bool Hold)
{
    public static VividNoteStyle Default => new(1, false, false, false);

    /// <summary>0 single, 1 bumper, 2 hold, 9 EX, 10 background, 11 long bumper, 12 single bumper, 13 flick.</summary>
    public int Kind { get; init; }
    public string? Color { get; init; }
    /// <summary>Single note: color left lanes blue / right lanes red like holds.</summary>
    public bool SideColor { get; init; }
    /// <summary>Single brush: dragging upward creates a hold ending at release point.</summary>
    public bool DragHold { get; init; }
    /// <summary>Background decoration: whether it emits key sounds.</summary>
    public bool PlaySound { get; init; } = true;
    /// <summary>Background decoration opacity: 25/50/75/100.</summary>
    public int Opacity { get; init; } = 50;
    /// <summary>Flick direction: 0 left, 1 right, 2 up, 3 down.</summary>
    public int Direction { get; init; }
    /// <summary>Background decoration rotation in degrees.</summary>
    public double Angle { get; init; }
    /// <summary>Background decoration curve amount (-100..100).</summary>
    public double Curve { get; init; }
    /// <summary>Flick follows the global direction colors (blue/red/green/purple).</summary>
    public bool FlickGlobalColor { get; init; }
    /// <summary>EX notes show the "EX" text label.</summary>
    public bool ShowExLabel { get; init; } = true;
    /// <summary>Background shape editor node: 0 start, 1 end.</summary>
    public int BgNode { get; init; }
    public double BgCenterX { get; init; } = 0.5;
    public double BgWidth { get; init; } = 0.25;
    public int BgBeforeCurve { get; init; }
    public int BgAfterCurve { get; init; }
    public bool BgFreeBounds { get; init; }
    /// <summary>Background placement: arbitrary X instead of column/gap snapping.</summary>
    public bool BgFreePlacement { get; init; }

    public VividNoteStyle Normalized()
    {
        var kind = Kind;
        if (kind == 0 && Hold) kind = 2;
        if (kind is not (0 or 1 or 2 or 9 or 10 or 11 or 12 or 13)) kind = 0;
        var width = Math.Clamp(Width <= 0 ? 1 : Width, 1, 4);
        var strict = Strict;
        var mine = Mine;
        var inputColor = Color;
        var sideColor = SideColor;
        var dragHold = DragHold;
        var playSound = PlaySound;
        var opacity = Opacity;
        var direction = Math.Clamp(Direction, 0, 3);
        var angle = double.IsFinite(Angle) ? Math.Clamp(Angle, -180, 180) : 0;
        var curve = double.IsFinite(Curve) ? Math.Clamp(Curve, -100, 100) : 0;
        var flickGlobalColor = FlickGlobalColor;
        var showExLabel = ShowExLabel;
        var bgNode = Math.Clamp(BgNode, 0, 31);
        var bgCenterX = double.IsFinite(BgCenterX) ? BgCenterX : 0.5;
        var bgWidth = double.IsFinite(BgWidth) ? BgWidth : 0.25;
        var bgBeforeCurve = Math.Clamp(BgBeforeCurve, 0, 6);
        var bgAfterCurve = Math.Clamp(BgAfterCurve, 0, 6);
        var bgFreeBounds = BgFreeBounds;
        var bgFreePlacement = BgFreePlacement;
        switch (kind)
        {
            case 1:
                width = Math.Max(width, 2);
                break;
            case 11:
                width = Math.Clamp(width, 1, 4);
                break;
            case 12:
                width = 1;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 9:
                strict = false;
                mine = false;
                sideColor = false;
                dragHold = false;
                break;
            case 10:
                strict = false;
                mine = false;
                sideColor = false;
                if (string.IsNullOrWhiteSpace(inputColor)) inputColor = "#4C8DFF";
                opacity = opacity switch
                {
                    <= 10 => 5,
                    <= 20 => 15,
                    <= 37 => 25,
                    <= 62 => 50,
                    <= 87 => 75,
                    _ => 100
                };
                break;
            case 13:
                sideColor = false;
                dragHold = false;
                break;
        }
        if (strict && mine) mine = false;
        if (kind != 0) sideColor = false;
        if (kind is not (0 or 2 or 10 or 11 or 13)) dragHold = false;
        if (kind != 10)
        {
            playSound = true;
            opacity = 50;
        }
        if (kind != 13)
        {
            direction = 0;
            flickGlobalColor = false;
        }
        if (kind != 10)
        {
            angle = 0;
            curve = 0;
            bgNode = 0;
            bgCenterX = 0.5;
            bgWidth = 0.25;
            bgBeforeCurve = 0;
            bgAfterCurve = 0;
            bgFreeBounds = false;
            bgFreePlacement = false;
        }
        else
        {
            angle = 0;
            curve = 0;
            bgWidth = Math.Clamp(bgWidth, 0.02, 4);
        }
        if (kind != 9) showExLabel = true;
        var normalizedColor = NormalizeColor(inputColor);
        return new VividNoteStyle(width, strict, mine, kind == 2)
        {
            Kind = kind,
            Color = normalizedColor,
            SideColor = sideColor,
            DragHold = dragHold,
            PlaySound = playSound,
            Opacity = opacity,
            Direction = direction,
            Angle = angle,
            Curve = curve,
            FlickGlobalColor = flickGlobalColor,
            ShowExLabel = showExLabel,
            BgNode = bgNode,
            BgCenterX = bgCenterX,
            BgWidth = bgWidth,
            BgBeforeCurve = bgBeforeCurve,
            BgAfterCurve = bgAfterCurve,
            BgFreeBounds = bgFreeBounds,
            BgFreePlacement = bgFreePlacement
        };
    }

    public int KindType => Normalized().Kind;

    /// <summary>Legacy simple MalodyV-compatible type (kept for callers that only distinguish 1/2-lane forms).</summary>
    public int VscType
    {
        get
        {
            var style = Normalized();
            if (style.Kind == 2) return 2;
            if (style.Kind is 9 or 11) return 8;
            if (style.Kind is 1 or 12) return style.Mine ? 7 : style.Strict ? 8 : 1;
            if (style.Kind == 0) return style.Mine ? 6 : 0;
            return 0;
        }
    }

    public static VividNoteStyle FromNote(ChartNote note)
    {
        var rawType = note.VividType ?? (note.EndBeat.HasValue ? 2 : 0);
        var kind = rawType switch
        {
            1 => 1,
            2 => 2,
            6 => 0,
            7 => 1,
            8 => 1,
            9 => 9,
            10 => 10,
            11 => 11,
            12 => 12,
            13 => 13,
            _ => 0
        };
        var strict = note.VividStrict || rawType == 8;
        var mine = note.VividMine || rawType is 6 or 7;
        var width = note.VividWidth > 0
            ? note.VividWidth
            : (rawType is 1 or 7 or 8 ? 2 : 1);
        return new VividNoteStyle(width, strict, mine, kind == 2)
        {
            Kind = kind,
            Color = note.VividColor,
            SideColor = note.VividSideColor,
            PlaySound = note.VividPlaySound,
            Opacity = note.VividOpacity,
            Direction = note.VividDirection,
            Angle = note.VividAngle,
            Curve = note.VividCurve,
            FlickGlobalColor = note.VividFlickGlobalColor,
            ShowExLabel = note.VividShowExLabel,
            BgNode = 0,
            BgCenterX = double.IsFinite(note.BgStartX) ? note.BgStartX : 0.5,
            BgWidth = double.IsFinite(note.BgStartWidth) ? note.BgStartWidth : 0.25,
            BgBeforeCurve = note.BgCurveBefore,
            BgAfterCurve = note.BgCurveAfter,
            BgFreeBounds = note.BgFreeBounds,
            BgFreePlacement = false
        }.Normalized();
    }

    public string Label
    {
        get
        {
            var s = Normalized();
            if (s.Kind == 10) return $"背景 宽{s.Width}";
            if (s.Kind == 9) return $"EX 宽{s.Width}";
            if (s.Kind == 11) return $"长条bumper 宽{s.Width}";
            if (s.Kind == 12) return "单键bumper";
            if (s.Kind == 13) return $"flick {(s.Direction switch { 0 => "←", 1 => "→", 2 => "↑", _ => "↓" })} 宽{s.Width}";
            var prefix = s.Kind == 2 ? "长条" : s.Kind == 1 ? "bumper" : "单键";
            var style = s.Mine ? "地雷" : s.Strict ? "严判" : "";
            var color = string.IsNullOrWhiteSpace(s.Color) || s.Color == "#4C8DFF" && s.Kind == 10 ? "" : " 彩色";
            return $"{style}{prefix} 宽{s.Width}{color}";
        }
    }

    public static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var text = color.Trim();
        if (!text.StartsWith('#')) text = "#" + text;
        var hex = text[1..];
        if (hex.Length is not (6 or 8)) return null;
        foreach (var c in hex)
            if (!Uri.IsHexDigit(c)) return null;
        return "#" + hex.ToUpperInvariant();
    }
}

/// <summary>
/// Payload carried by a LumaChart working document for a MalodyV 4KSP
/// (vivid/stasis .vsc + .vsm) package. The embedded data is persisted in the
/// native Malody .mc working copy under the private "_luma_vivid" root field.
/// </summary>
public sealed class VividChartData
{
    public string SourceArchivePath { get; set; } = "";
    public string Prefix { get; set; } = "0/";
    public string VscEntry { get; set; } = "0/encore.vsc";
    public string VsmEntry { get; set; } = "0/encore.vsm";
    public string AudioEntry { get; set; } = "0/music.audio.ogg";
    public string JacketEntry { get; set; } = "0/jacket.jpg";
    public int SlotIndex { get; set; } = 4;
    public JsonObject InfoJson { get; set; } = [];
    public string VsmRaw { get; set; } = "!obj:obj_base_gimmick\n!proxies: 0\n";
    public Dictionary<string, string> TextFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string AudioSourcePath { get; set; } = "";
    public string JacketSourcePath { get; set; } = "";
    /// <summary>
    /// Document-wide 左右染色 switch for ordinary single notes (kind 0).
    /// Every single note follows this flag; the per-note VividSideColor is just
    /// a derived copy kept for older readers. Stored in _luma_vivid.
    /// </summary>
    public bool SingleSideColor { get; set; }

    public static bool IsWideType(int? type) => type is 1 or 6 or 7 or 8;

    public VividChartData Clone() => new()
    {
        SourceArchivePath = SourceArchivePath,
        Prefix = Prefix,
        VscEntry = VscEntry,
        VsmEntry = VsmEntry,
        AudioEntry = AudioEntry,
        JacketEntry = JacketEntry,
        SlotIndex = SlotIndex,
        InfoJson = InfoJson.DeepClone().AsObject(),
        VsmRaw = VsmRaw,
        TextFiles = new Dictionary<string, string>(TextFiles, StringComparer.OrdinalIgnoreCase),
        AudioSourcePath = AudioSourcePath,
        JacketSourcePath = JacketSourcePath,
        SingleSideColor = SingleSideColor
    };

    public JsonObject ToJson()
    {
        var texts = new JsonObject();
        foreach (var pair in TextFiles) texts[pair.Key] = pair.Value;
        return new JsonObject
        {
            ["source"] = SourceArchivePath,
            ["prefix"] = Prefix,
            ["vsc"] = VscEntry,
            ["vsm"] = VsmEntry,
            ["audio"] = AudioEntry,
            ["jacket"] = JacketEntry,
            ["slot"] = SlotIndex,
            ["info"] = InfoJson.DeepClone(),
            ["vsmRaw"] = VsmRaw,
            ["texts"] = texts,
            ["audioSource"] = AudioSourcePath,
            ["jacketSource"] = JacketSourcePath,
            ["singleSideColor"] = SingleSideColor
        };
    }

    public static VividChartData FromJson(JsonObject json)
    {
        var data = new VividChartData
        {
            SourceArchivePath = ReadString(json, "source", ""),
            Prefix = ReadString(json, "prefix", "0/"),
            VscEntry = ReadString(json, "vsc", "0/encore.vsc"),
            VsmEntry = ReadString(json, "vsm", "0/encore.vsm"),
            AudioEntry = ReadString(json, "audio", "0/music.audio.ogg"),
            JacketEntry = ReadString(json, "jacket", "0/jacket.jpg"),
            SlotIndex = Math.Clamp(ReadInt(json, "slot", 4), 1, 4),
            InfoJson = json["info"]?.DeepClone() as JsonObject ?? [],
            VsmRaw = ReadString(json, "vsmRaw", "!obj:obj_base_gimmick\n!proxies: 0\n"),
            AudioSourcePath = ReadString(json, "audioSource", ""),
            JacketSourcePath = ReadString(json, "jacketSource", ""),
            SingleSideColor = json["singleSideColor"] is JsonValue sideValue && sideValue.TryGetValue<bool>(out var sideColor) && sideColor
        };
        if (json["texts"] is JsonObject texts)
        {
            foreach (var pair in texts)
                if (pair.Value is JsonValue value && value.TryGetValue<string>(out var text))
                    data.TextFiles[pair.Key] = text;
        }
        return data;
    }

    public static VividChartData CreateDefault(ChartDocument document, string? audioSourcePath = null, string? jacketSourcePath = null)
    {
        var title = string.IsNullOrWhiteSpace(document.Metadata.Title) ? "Untitled" : document.Metadata.Title;
        var artist = string.IsNullOrWhiteSpace(document.Metadata.Artist) ? "Unknown Artist" : document.Metadata.Artist;
        var creator = string.IsNullOrWhiteSpace(document.Metadata.Creator) ? "guest" : document.Metadata.Creator;
        var bpm = document.Metadata.Bpm > 0 && double.IsFinite(document.Metadata.Bpm) ? document.Metadata.Bpm : 120;
        var info = new JsonObject
        {
            ["chart_id"] = SanitizeId(title),
            ["name"] = title,
            ["formatted_name"] = string.IsNullOrWhiteSpace(document.Metadata.TitleOriginal) ? title : document.Metadata.TitleOriginal,
            ["artist"] = artist,
            ["bpm_display"] = FormatNumber(bpm),
            ["version"] = "1.0.0",
            ["is_original"] = false,
            ["is_published"] = true,
            ["jacket_artist"] = "N/A",
            ["has_encore"] = true,
            ["difficulty_constant_1"] = 0,
            ["difficulty_display_1"] = "0",
            ["note_designer_1"] = "N/A",
            ["difficulty_constant_2"] = 0,
            ["difficulty_display_2"] = "0",
            ["note_designer_2"] = "N/A",
            ["difficulty_constant_3"] = 0,
            ["difficulty_display_3"] = "0",
            ["note_designer_3"] = "N/A",
            ["difficulty_constant_4"] = 0,
            ["difficulty_display_4"] = "0",
            ["note_designer_4"] = creator,
            ["unlock"] = new JsonObject
            {
                ["type"] = 0, ["enc_type"] = 0, ["per_difficulty"] = false,
                ["hidden"] = false, ["hint"] = "", ["enc_hint"] = ""
            }
        };
        return new VividChartData
        {
            InfoJson = info,
            AudioSourcePath = audioSourcePath ?? "",
            JacketSourcePath = jacketSourcePath ?? ""
        };
    }

    internal static string FormatNumber(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    public static string SanitizeId(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name)
            builder.Append(char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_');
        var result = builder.ToString().Trim('_');
        return result.Length == 0 ? "chart" : result[..Math.Min(result.Length, 48)];
    }

    private static string ReadString(JsonObject obj, string key, string fallback) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<int>(out var integer)) return integer;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return (int)Math.Round(number);
        return fallback;
    }
}

/// <summary>
/// Parser / writer for MalodyV 4KSP packages (.mcz containing vivid/stasis
/// info.json, .vsc chart, .vsm effects/storyboard and song assets).
/// </summary>
public static class VividChartSerializer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] SlotNames = ["opening", "middle", "finale", "encore"];

    public static bool IsVividArchive(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Any(entry => entry.FullName.EndsWith(".vsc", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static ChartDocument ImportMcz(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var infoEntry = entries.FirstOrDefault(e =>
            Path.GetFileName(e.FullName).Equals("info.json", StringComparison.OrdinalIgnoreCase));
        var info = infoEntry == null ? [] : ParseObject(ReadText(infoEntry));

        var vscEntries = entries.Where(e => e.FullName.EndsWith(".vsc", StringComparison.OrdinalIgnoreCase)).ToList();
        if (vscEntries.Count == 0)
            throw new NotSupportedException("该 MCZ 中没有 vivid/stasis 的 .vsc 谱面文件。");

        var preferredName = SlotNames[Math.Clamp(ReadInt(info, "slot", 4), 1, 4) - 1];
        var hasEncore = ReadBool(info, "has_encore", false);
        if (hasEncore) preferredName = "encore";
        var slotIndex = Array.FindIndex(SlotNames, n => n.Equals(preferredName, StringComparison.OrdinalIgnoreCase)) + 1;
        if (slotIndex <= 0) slotIndex = 4;
        if (!hasEncore)
        {
            var best = 0;
            for (var i = 1; i <= 4; i++)
            {
                var constant = ReadDouble(info, $"difficulty_constant_{i}", 0);
                var display = ReadString(info, $"difficulty_display_{i}", "0");
                var designer = ReadString(info, $"note_designer_{i}", "N/A");
                if (constant > 0 || display is not "0" and not "" || designer is not "N/A" and not "") best = i;
            }
            if (best > 0)
            {
                slotIndex = best;
                preferredName = SlotNames[slotIndex - 1];
            }
        }
        var chosenVsc = vscEntries.FirstOrDefault(e =>
                Path.GetFileNameWithoutExtension(e.FullName).Equals(preferredName, StringComparison.OrdinalIgnoreCase))
            ?? vscEntries.OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).First();
        var chosenStem = Path.GetFileNameWithoutExtension(chosenVsc.FullName).ToLowerInvariant();
        var matchedSlot = Array.IndexOf(SlotNames, chosenStem) + 1;
        if (matchedSlot > 0) slotIndex = matchedSlot;
        slotIndex = Math.Clamp(slotIndex, 1, 4);

        var prefix = EntryDirectory(chosenVsc.FullName);
        var vsmEntry = entries.FirstOrDefault(e => e.FullName.Equals(ChangeExtension(chosenVsc.FullName, ".vsm"), StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(e => e.FullName.EndsWith(".vsm", StringComparison.OrdinalIgnoreCase)
                                           && EntryDirectory(e.FullName).Equals(prefix, StringComparison.OrdinalIgnoreCase));
        var audioEntry = entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (e.FullName.Contains("music.audio", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".ogg", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".mp3", StringComparison.OrdinalIgnoreCase)
                || e.FullName.Contains(".wav", StringComparison.OrdinalIgnoreCase)));
        var jacketEntry = entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && Path.GetFileName(e.FullName).StartsWith("jacket", StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && (e.FullName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));

        var document = new ChartDocument
        {
            IsVivid4Ksp = true,
            KeyCount = 4,
            Vivid = new VividChartData
            {
                SourceArchivePath = Path.GetFullPath(path),
                Prefix = prefix,
                VscEntry = chosenVsc.FullName.Replace('\\', '/'),
                VsmEntry = vsmEntry?.FullName.Replace('\\', '/') ?? ChangeExtension(chosenVsc.FullName, ".vsm"),
                AudioEntry = audioEntry?.FullName.Replace('\\', '/') ?? prefix + "music.audio.ogg",
                JacketEntry = jacketEntry?.FullName.Replace('\\', '/') ?? prefix + "jacket.jpg",
                SlotIndex = slotIndex,
                InfoJson = info.DeepClone().AsObject(),
                VsmRaw = vsmEntry == null ? "!obj:obj_base_gimmick\n!proxies: 0\n" : ReadText(vsmEntry)
            }
        };
        foreach (var entry in entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                                  && e.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            document.Vivid.TextFiles[entry.FullName.Replace('\\', '/')] = ReadText(entry);

        var creatorIndex = slotIndex;
        document.Metadata = new ChartMetadata
        {
            Title = ReadString(info, "name", "Untitled"),
            TitleOriginal = ReadString(info, "formatted_name", ""),
            Artist = ReadString(info, "artist", "Unknown Artist"),
            ArtistOriginal = ReadString(info, "artist", ""),
            Creator = ReadString(info, $"note_designer_{creatorIndex}", "guest"),
            Version = ReadString(info, "version", "1.0.0"),
            AudioFile = audioEntry == null ? "" : Path.GetFileName(audioEntry.FullName),
            CoverFile = jacketEntry == null ? "" : Path.GetFileName(jacketEntry.FullName),
            Bpm = 120
        };
        ParseVsc(document, ReadText(chosenVsc));
        document.Normalize();
        return document;
    }

    /// <summary>
    /// Imports a vivid/stasis MCZ into a native Malody working .mc (with the
    /// original package embedded under _luma_vivid) and extracts the audio and
    /// jacket beside it so LumaChart's asset localizer and playtest can use them.
    /// </summary>
    public static string ImportMczToWrapper(string mczPath, string destinationDirectory)
    {
        var document = ImportMcz(mczPath);
        Directory.CreateDirectory(destinationDirectory);
        using (var zip = ZipFile.OpenRead(mczPath))
        {
            var v = document.Vivid!;
            var audio = zip.GetEntry(v.AudioEntry);
            if (audio != null)
            {
                var audioName = Path.GetFileName(v.AudioEntry);
                var target = Path.Combine(destinationDirectory, Path.GetFileName(audioName));
                audio.ExtractToFile(target, overwrite: true);
                v.AudioSourcePath = target;
                document.Metadata.AudioFile = Path.GetFileName(target);
            }
            var jacket = zip.GetEntry(v.JacketEntry);
            if (jacket != null)
            {
                var jacketName = Path.GetFileName(v.JacketEntry);
                var target = Path.Combine(destinationDirectory, jacketName);
                jacket.ExtractToFile(target, overwrite: true);
                v.JacketSourcePath = target;
                document.Metadata.CoverFile = Path.GetFileName(target);
            }
        }
        var wrapperName = (VividChartData.SanitizeId(document.Metadata.Title) + ".mc");
        var wrapperPath = Path.Combine(destinationDirectory, wrapperName);
        MalodyMcSerializer.Save(document, wrapperPath);
        return wrapperPath;
    }

    public static string SerializeVsc(ChartDocument document)
    {
        var map = new TimingMap(document.Timing);
        var rows = new List<(double Time, int Order, string Line)>();
        var order = 0;
        var timingEvents = document.Timing
            .Where(t => t.Bpm.HasValue && double.IsFinite(t.Bpm.Value) && t.Bpm.Value > 0)
            .OrderBy(t => t.Beat)
            .ToList();
        if (timingEvents.Count == 0)
            timingEvents.Add(new TimingEvent { Bpm = 120 });
        var hasZero = false;
        foreach (var timing in timingEvents)
        {
            var beat = timing.Beat.Value < 0 ? 0 : timing.Beat.Value;
            var ms = Math.Max(0, map.BeatToMilliseconds(BeatPosition.FromDouble(beat)));
            if (beat == 0) hasZero = true;
            var bpm = VividChartData.FormatNumber(timing.Bpm!.Value);
            rows.Add((ms, order++, $"{F2(ms)},3,0,b:{FormatBpmText(timing.Bpm.Value)}|t:{F2(ms)}|v:undefined|s:undefined"));
        }
        if (!hasZero)
        {
            var bpm = map.BpmAt(BeatPosition.Zero);
            rows.Add((0, -1, $"0,3,0,b:{FormatBpmText(bpm)}|t:0.00|v:undefined|s:undefined"));
        }
        foreach (var note in document.Notes.Where(n => !n.IsDraft))
        {
            var style = VividNoteStyle.FromNote(note);
            var kind = style.Kind;
            if (kind == 10) continue; // decorative background notes never export
            var width = Math.Clamp(style.Width, 1, 4);
            var ms = Math.Max(0, map.BeatToMilliseconds(note.Beat));
            var baseLane = Math.Clamp(note.Lane, 0, 4 - width);
            if (kind == 9)
            {
                // EX glowing note → strict two-lane bumper in MalodyV
                rows.Add((ms, order++, $"{F2(ms)},8,{Math.Clamp(note.Lane, 0, 2)},"));
                continue;
            }
            if (kind is 2 or 11)
            {
                // Holds and long bumpers (any span/color/strict/mine style)
                // → N ordinary holds.
                if (!note.EndBeat.HasValue || note.EndBeat.Value.CompareTo(note.Beat) <= 0)
                    continue;
                var tail = Math.Max(ms, map.BeatToMilliseconds(note.EndBeat.Value));
                for (var i = 0; i < width; i++)
                    rows.Add((ms, order++, $"{F2(ms)},2,{Math.Clamp(baseLane + i, 0, 3)},{F2(tail)}"));
                continue;
            }
            if (kind == 1)
            {
                if (width == 2)
                {
                    // 2-lane bumper is a native MalodyV-compatible note.
                    var bumperType = style.Mine ? 7 : style.Strict ? 8 : 1;
                    rows.Add((ms, order++, $"{F2(ms)},{bumperType},{Math.Clamp(baseLane, 0, 2)},"));
                }
                else
                {
                    // 3/4-lane Luma bumper → N ordinary single notes
                    for (var i = 0; i < width; i++)
                        rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane + i, 0, 3)},"));
                }
                continue;
            }
            // Single chips, single-lane bumpers and flicks:
            // plain/mine single-lane stays ordinary/mine single, everything
            // wider or decorative converts to N ordinary single notes.
            if (width == 1 && kind is 0 or 12 && style.Mine && kind == 0)
            {
                rows.Add((ms, order++, $"{F2(ms)},6,{Math.Clamp(baseLane, 0, 3)},"));
            }
            else if (width == 1)
            {
                rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane, 0, 3)},"));
            }
            else
            {
                for (var i = 0; i < width; i++)
                    rows.Add((ms, order++, $"{F2(ms)},0,{Math.Clamp(baseLane + i, 0, 3)},"));
            }
        }
        return string.Join("\n", rows.OrderBy(r => r.Time).ThenBy(r => r.Order).Select(r => r.Line));
    }

    public static void ExportMcz(ChartDocument document, string destinationPath)
    {
        if (!document.IsVivid4Ksp || document.Vivid == null)
            throw new InvalidOperationException("当前谱面不是 4KSP 模式，不能导出 vivid/stasis MCZ。");
        var v = document.Vivid;
        var prefix = string.IsNullOrWhiteSpace(v.Prefix) ? "0/" : v.Prefix.Replace('\\', '/');
        if (!prefix.EndsWith('/')) prefix += "/";
        v.Prefix = prefix;
        v.VscEntry = string.IsNullOrWhiteSpace(v.VscEntry) ? prefix + "encore.vsc" : v.VscEntry.Replace('\\', '/');
        v.VsmEntry = string.IsNullOrWhiteSpace(v.VsmEntry) ? prefix + "encore.vsm" : v.VsmEntry.Replace('\\', '/');
        var info = v.InfoJson.DeepClone().AsObject();
        SyncInfo(info, document, v.SlotIndex);
        var infoEntry = prefix + "info.json";
        var vscText = SerializeVsc(document);
        var destination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? ".");
        var temporary = destination + ".luma-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
            {
                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Write(string name, byte[] bytes)
                {
                    name = name.Replace('\\', '/');
                    if (!written.Add(name)) return;
                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using var stream = entry.Open();
                    stream.Write(bytes, 0, bytes.Length);
                }
                void WriteText(string name, string text) => Write(name, Utf8NoBom.GetBytes(text));

                if (!string.IsNullOrWhiteSpace(v.SourceArchivePath) && File.Exists(v.SourceArchivePath))
                {
                    try
                    {
                        using var source = ZipFile.OpenRead(v.SourceArchivePath);
                        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        {
                            v.VscEntry, v.VsmEntry, infoEntry
                        };
                        foreach (var textKey in v.TextFiles.Keys) skip.Add(textKey.Replace('\\', '/'));
                        foreach (var entry in source.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            var name = entry.FullName.Replace('\\', '/');
                            if (skip.Contains(name)) continue;
                            if (name.Equals(infoEntry, StringComparison.OrdinalIgnoreCase)) continue;
                            using var input = entry.Open();
                            using var buffer = new MemoryStream();
                            input.CopyTo(buffer);
                            Write(name, buffer.ToArray());
                        }
                    }
                    catch
                    {
                        // Source package moved/deleted; fall back to the embedded payload.
                    }
                }

                foreach (var pair in v.TextFiles)
                    WriteText(pair.Key, pair.Value ?? "");
                WriteText(v.VscEntry, vscText);
                WriteText(v.VsmEntry, string.IsNullOrEmpty(v.VsmRaw) ? "!obj:obj_base_gimmick\n!proxies: 0\n" : v.VsmRaw);
                WriteText(infoEntry, info.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

                // New charts (or moved archives) need their song and jacket
                // written directly from the localized editor assets.
                var audioName = string.IsNullOrWhiteSpace(v.AudioEntry)
                    ? prefix + "music.audio.ogg"
                    : v.AudioEntry.Replace('\\', '/');
                if (!written.Contains(audioName))
                {
                    var audioPath = ResolveAssetPath(document, v.AudioSourcePath, document.Metadata.AudioFile);
                    if (audioPath != null)
                    {
                        var audioExt = Path.GetExtension(audioPath);
                        if (!string.IsNullOrWhiteSpace(audioExt))
                            audioName = prefix + "music.audio" + audioExt.ToLowerInvariant();
                        Write(audioName, File.ReadAllBytes(audioPath));
                    }
                }
                var jacketExt = string.IsNullOrWhiteSpace(Path.GetExtension(v.JacketEntry)) ? ".jpg" : Path.GetExtension(v.JacketEntry);
                var jacketName = prefix + "jacket" + jacketExt;
                if (!written.Contains(jacketName))
                {
                    var jacketPath = ResolveAssetPath(document, v.JacketSourcePath, document.Metadata.CoverFile);
                    if (jacketPath != null)
                        Write(jacketName, File.ReadAllBytes(jacketPath));
                }
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void SyncInfo(JsonObject info, ChartDocument document, int slotIndex)
    {
        var name = string.IsNullOrWhiteSpace(document.Metadata.Title) ? "Untitled" : document.Metadata.Title;
        info["name"] = name;
        info["formatted_name"] = string.IsNullOrWhiteSpace(document.Metadata.TitleOriginal) ? name : document.Metadata.TitleOriginal;
        info["artist"] = string.IsNullOrWhiteSpace(document.Metadata.Artist) ? "Unknown Artist" : document.Metadata.Artist;
        if (!info.ContainsKey("chart_id")) info["chart_id"] = VividChartData.SanitizeId(name);
        var bpm = document.Metadata.Bpm > 0 && double.IsFinite(document.Metadata.Bpm) ? document.Metadata.Bpm : 120;
        info["bpm_display"] = VividChartData.FormatNumber(bpm);
        var slot = Math.Clamp(slotIndex, 1, 4);
        if (!info.ContainsKey($"difficulty_constant_{slot}")) info[$"difficulty_constant_{slot}"] = 0;
        if (!info.ContainsKey($"difficulty_display_{slot}")) info[$"difficulty_display_{slot}"] = "0";
        info[$"note_designer_{slot}"] = document.Metadata.Creator ?? "guest";
        if (!info.ContainsKey("has_encore")) info["has_encore"] = slot == 4;
        if (!info.ContainsKey("is_original")) info["is_original"] = false;
        if (!info.ContainsKey("is_published")) info["is_published"] = true;
        if (!info.ContainsKey("version")) info["version"] = "1.0.0";
    }

    private static string? ResolveAssetPath(ChartDocument document, string explicitPath, string reference)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath)) return explicitPath;
        if (!string.IsNullOrWhiteSpace(reference))
        {
            if (Path.IsPathRooted(reference) && File.Exists(reference)) return reference;
            var baseDir = Path.GetDirectoryName(document.FilePath) ?? "";
            if (baseDir.Length > 0)
            {
                var candidate = Path.Combine(baseDir, reference);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static void ParseVsc(ChartDocument document, string text)
    {
        var timingRaw = new List<(double Time, double Bpm)>();
        var noteRows = new List<(double Time, int Kind, int Lane, double Tail, int Width, bool Strict, bool Mine)>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(',');
            if (parts.Length < 3) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, Inv, out var time)) continue;
            if (!int.TryParse(parts[1], NumberStyles.Integer, Inv, out var type)) continue;
            if (!int.TryParse(parts[2], NumberStyles.Integer, Inv, out var lane)) continue;
            var extra = parts.Length > 3 ? string.Join(',', parts.Skip(3)) : "";
            if (type == 3)
            {
                var bpmText = extra;
                var bIndex = bpmText.IndexOf("b:", StringComparison.OrdinalIgnoreCase);
                if (bIndex >= 0)
                {
                    bpmText = bpmText[(bIndex + 2)..];
                    var bar = bpmText.IndexOf('|');
                    if (bar >= 0) bpmText = bpmText[..bar];
                }
                if (double.TryParse(bpmText.Trim(), NumberStyles.Float, Inv, out var bpm) && bpm > 0 && double.IsFinite(bpm))
                    timingRaw.Add((time, bpm));
                continue;
            }
            double tail = 0;
            var width = type is 1 or 7 or 8 ? 2 : 1;
            var kind = 0;
            var strict = false;
            var mine = false;
            switch (type)
            {
                case 1:
                    kind = 1;
                    break;
                case 2:
                    kind = 2;
                    width = 1;
                    if (extra.Length == 0 || !double.TryParse(extra, NumberStyles.Float, Inv, out tail)) tail = 0;
                    break;
                case 6:
                    kind = 0;
                    mine = true;
                    width = 1;
                    break;
                case 7:
                    kind = 1;
                    mine = true;
                    break;
                case 8:
                    kind = 1;
                    strict = true;
                    break;
            }
            if (type != 2)
            {
                var widthText = extra.Trim();
                if (widthText.StartsWith("w", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(widthText[1..], NumberStyles.Integer, Inv, out var parsedWidth))
                    width = Math.Clamp(parsedWidth, 1, 4);
                if (kind == 1 && width < 2) width = 2;
            }
            noteRows.Add((time, kind, lane, tail, width, strict, mine));
        }

        if (timingRaw.Count == 0) timingRaw.Add((0, 120));
        var mergedTiming = new List<(double Time, double Bpm)>();
        foreach (var pair in timingRaw.OrderBy(t => t.Time))
        {
            if (mergedTiming.Count > 0 && Math.Abs(mergedTiming[^1].Time - pair.Time) < 0.0001)
                mergedTiming[^1] = pair;
            else
                mergedTiming.Add(pair);
        }
        if (mergedTiming[0].Time > 0.0001)
            mergedTiming.Insert(0, (0, mergedTiming[0].Bpm));

        var beat = 0d;
        var prevTime = mergedTiming[0].Time;
        var prevBpm = mergedTiming[0].Bpm;
        for (var i = 0; i < mergedTiming.Count; i++)
        {
            var (time, bpm) = mergedTiming[i];
            if (i > 0)
            {
                beat += Math.Max(0, time - prevTime) * prevBpm / 60_000d;
                prevTime = time;
                prevBpm = bpm;
            }
            document.Timing.Add(new TimingEvent
            {
                Beat = BeatPosition.FromDouble(beat),
                Bpm = bpm,
                Delay = 0
            });
        }
        document.Metadata.Bpm = mergedTiming[0].Bpm;
        var map = new TimingMap(document.Timing);
        foreach (var (time, kind, lane, tail, width, strict, mine) in noteRows.OrderBy(n => n.Time))
        {
            var note = new ChartNote
            {
                Lane = Math.Clamp(lane, 0, 4 - Math.Clamp(width, 1, 4)),
                Beat = map.MillisecondsToBeat(Math.Max(0, time)),
                VividType = kind,
                VividWidth = width,
                VividStrict = strict,
                VividMine = mine
            };
            if (kind == 2 && tail > time)
                note.EndBeat = map.MillisecondsToBeat(tail);
            document.Notes.Add(note);
        }
    }

    private static string F2(double value) => value.ToString("0.00", Inv);

    private static string FormatBpmText(double bpm) => bpm.ToString("0.0###", Inv);

    private static JsonObject ParseObject(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject ?? []; }
        catch { return []; }
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string ReadString(JsonObject obj, string key, string fallback) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : fallback;

    private static bool ReadBool(JsonObject obj, string key, bool fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<bool>(out var flag)) return flag;
        if (value.TryGetValue<int>(out var integer)) return integer != 0;
        return fallback;
    }

    private static double ReadDouble(JsonObject obj, string key, double fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return number;
        if (value.TryGetValue<int>(out var integer)) return integer;
        return fallback;
    }

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        if (obj[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<int>(out var integer)) return integer;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return (int)Math.Round(number);
        return fallback;
    }

    private static string EntryDirectory(string entry)
    {
        var index = entry.Replace('\\', '/').LastIndexOf('/');
        return index < 0 ? "" : entry.Replace('\\', '/')[..(index + 1)];
    }

    private static string ChangeExtension(string entry, string extension)
    {
        var directory = EntryDirectory(entry);
        var name = Path.GetFileNameWithoutExtension(entry);
        return directory + name + extension;
    }

    private static readonly UTF8Encoding Utf8NoBom = new(false);
}
