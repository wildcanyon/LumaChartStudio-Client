using System.Globalization;
using System.Text.Json.Nodes;
using LumaChart.Core.Models;

namespace LumaChart.Core.Vivid;

/// <summary>One selected difficulty slot of a MalodyV 4KSP (vivid/stasis) chart.</summary>
public sealed record VividDifficultyInfo(int Slot, string Display, double Constant, string Designer, bool HasEncore);

/// <summary>
/// Reads and writes the difficulty fields stored in MalodyV 4KSP info.json:
/// difficulty_display_N / difficulty_constant_N / note_designer_N for slots
/// N = 1..4 (opening / middle / finale / encore) plus has_encore. A fresh
/// chart used to default to slot 4 with display "0", which MalodyV showed as
/// "encore 0"; the editor now edits these fields explicitly.
/// </summary>
public static class VividDifficulty
{
    public const int SlotCount = 4;
    private static readonly string[] SlotNames = ["opening", "middle", "finale", "encore"];

    public static string SlotName(int slot) => Math.Clamp(slot, 1, SlotCount) switch
    {
        1 => "opening",
        2 => "middle",
        3 => "finale",
        _ => "encore"
    };

    public static VividDifficultyInfo Read(ChartDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var slot = Math.Clamp(document.Vivid?.SlotIndex ?? 1, 1, SlotCount);
        return ReadSlot(document, slot);
    }

    public static VividDifficultyInfo ReadSlot(ChartDocument document, int slot)
    {
        ArgumentNullException.ThrowIfNull(document);
        slot = Math.Clamp(slot, 1, SlotCount);
        var info = document.Vivid?.InfoJson;
        var display = ReadString(info, $"difficulty_display_{slot}");
        if (string.IsNullOrWhiteSpace(display))
            display = slot == (document.Vivid?.SlotIndex ?? 1) && !string.IsNullOrWhiteSpace(document.Metadata.Version)
                ? document.Metadata.Version.Trim()
                : "0";
        var constant = ReadDouble(info, $"difficulty_constant_{slot}", 0);
        var designer = ReadString(info, $"note_designer_{slot}");
        if (string.IsNullOrWhiteSpace(designer)) designer = document.Metadata.Creator ?? "guest";
        var hasEncore = ReadBool(info, "has_encore", slot == SlotCount);
        return new VividDifficultyInfo(slot, display, constant, designer, hasEncore);
    }

    /// <summary>
    /// Applies one difficulty slot: the chosen slot receives the display name,
    /// constant and designer; the other three slots are cleared to their
    /// unused defaults so MalodyV (and Luma's MCZ importer) unambiguously pick
    /// the edited difficulty. has_encore follows slot 4.
    /// </summary>
    public static VividDifficultyInfo Write(ChartDocument document, int slot, string? display, double constant, string? designer)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Vivid == null) document.Vivid = VividChartData.CreateDefault(document);
        var vivid = document.Vivid!;
        var info = vivid.InfoJson ?? [];
        vivid.InfoJson = info;
        slot = Math.Clamp(slot, 1, SlotCount);
        vivid.SlotIndex = slot;

        var cleanDisplay = (display ?? string.Empty).Trim();
        if (cleanDisplay.Length == 0)
            cleanDisplay = string.IsNullOrWhiteSpace(document.Metadata.Version) ? "1" : document.Metadata.Version.Trim();
        var cleanDesigner = (designer ?? string.Empty).Trim();
        if (cleanDesigner.Length == 0)
            cleanDesigner = string.IsNullOrWhiteSpace(document.Metadata.Creator) ? "guest" : document.Metadata.Creator.Trim();
        var cleanConstant = double.IsFinite(constant) ? Math.Clamp(constant, 0, 1000) : 0;

        for (var i = 1; i <= SlotCount; i++)
        {
            if (i == slot)
            {
                info[$"difficulty_display_{i}"] = cleanDisplay;
                info[$"difficulty_constant_{i}"] = cleanConstant;
                info[$"note_designer_{i}"] = cleanDesigner;
            }
            else
            {
                info[$"difficulty_display_{i}"] = "0";
                info[$"difficulty_constant_{i}"] = 0;
                info[$"note_designer_{i}"] = "N/A";
            }
        }
        info["has_encore"] = slot == SlotCount;
        // Keep the slot-named chart files (opening/middle/finale/encore.vsc/.vsm)
        // aligned with the selected slot: vivid/stasis identifies the slot by
        // these file names, and the MCZ importer uses them as a fallback too.
        var prefix = string.IsNullOrWhiteSpace(vivid.Prefix) ? "0/" : vivid.Prefix.Replace('\\', '/');
        if (!prefix.EndsWith('/')) prefix += "/";
        static bool IsSlotStem(string entry, string extension) =>
            SlotNames.Contains(Path.GetFileNameWithoutExtension(entry), StringComparer.OrdinalIgnoreCase) &&
            Path.GetExtension(entry).Equals(extension, StringComparison.OrdinalIgnoreCase);
        var slotStem = SlotName(slot);
        string SlotEntry(string entry, string extension)
        {
            var normalized = (entry ?? string.Empty).Replace('\\', '/');
            if (normalized.Length == 0 || IsSlotStem(normalized, extension))
            {
                var slash = normalized.LastIndexOf('/');
                var dir = slash >= 0 ? normalized[..(slash + 1)] : prefix;
                return dir + slotStem + extension;
            }
            return normalized;
        }
        vivid.VscEntry = SlotEntry(vivid.VscEntry, ".vsc");
        vivid.VsmEntry = SlotEntry(vivid.VsmEntry, ".vsm");
        return new VividDifficultyInfo(slot, cleanDisplay, cleanConstant, cleanDesigner, slot == SlotCount);
    }

    public static string? ReadString(JsonObject? info, string key) =>
        info?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static double ReadDouble(JsonObject? info, string key, double fallback)
    {
        if (info?[key] is not JsonValue value) return fallback;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number)) return number;
        if (value.TryGetValue<long>(out var integer)) return integer;
        if (value.TryGetValue<string>(out var text) &&
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            double.IsFinite(parsed))
            return parsed;
        return fallback;
    }

    public static bool ReadBool(JsonObject? info, string key, bool fallback) =>
        info?[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;
}
