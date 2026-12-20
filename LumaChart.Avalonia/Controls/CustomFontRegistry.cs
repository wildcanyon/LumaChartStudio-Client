using System.Security.Cryptography;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace LumaChart.Avalonia.Controls;

/// <summary>An imported (saved) custom font that can be referenced by a chart note.</summary>
public sealed record CustomFontEntry(string FamilyUri, string FamilyName, string FilePath, string Coverage);

/// <summary>
/// Runtime font collection backed by a font file stream. Imported fonts are
/// copied into the per-user LumaChart Studio font folder and registered with
/// Avalonia's FontManager so chart notes can keep using their family URI after
/// a restart.
/// </summary>
public static class CustomFontRegistry
{
    private sealed class ImportedFontCollection : FontCollectionBase
    {
        private readonly Uri key;
        public override Uri Key => key;
        public string FamilyName { get; }
        public GlyphTypeface? Glyph { get; }

        public ImportedFontCollection(Uri key, byte[] bytes)
        {
            this.key = key;
            using var stream = new MemoryStream(bytes, writable: false);
            if (!TryAddGlyphTypeface(stream, out var glyph) || glyph == null)
                throw new InvalidOperationException("字体文件无法解析。");
            TryAddGlyphTypeface(glyph);
            Glyph = glyph;
            FamilyName = string.IsNullOrWhiteSpace(glyph.FamilyName)
                ? "ImportedFont"
                : glyph.FamilyName;
        }
    }

    private static readonly (string Label, string Sample)[] CoverageSamples =
    [
        ("拉丁", "A"),
        ("汉字", "汉"),
        ("假名", "あ"),
        ("韩语", "한"),
        ("俄语", "Я"),
        ("藏文", "ཀ"),
        ("注音", "ㄅ"),
        ("Emoji", "😀"),
        ("符号", "★")
    ];

    private static readonly Dictionary<string, CustomFontEntry> entries =
        new(StringComparer.OrdinalIgnoreCase);
    private static bool loaded;

    public static string FontDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LumaChart Studio", "CustomFonts");

    public static IReadOnlyList<CustomFontEntry> Entries => entries.Values
        .OrderBy(entry => entry.FamilyName, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            Directory.CreateDirectory(FontDirectory);
            foreach (var path in Directory.EnumerateFiles(FontDirectory)
                         .Where(path => path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                                        path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    Register(path, bytes, Convert.ToHexString(SHA256.HashData(bytes))[..16]);
                }
                catch
                {
                    // A broken font file must not prevent the editor from starting.
                }
            }
        }
        catch
        {
            // ApplicationData may be unavailable in a restricted environment.
        }
    }

    public static CustomFontEntry? Import(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return null;
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension is not (".ttf" or ".otf")) return null;
        Directory.CreateDirectory(FontDirectory);
        var bytes = File.ReadAllBytes(sourcePath);
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..16];
        if (entries.TryGetValue(hash, out var existing)) return existing;
        var safeStem = string.Concat(Path.GetFileNameWithoutExtension(sourcePath)
            .Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'));
        if (string.IsNullOrWhiteSpace(safeStem)) safeStem = "font";
        var destination = Path.Combine(FontDirectory, $"{safeStem}_{hash}{extension}");
        if (!File.Exists(destination)) File.WriteAllBytes(destination, bytes);
        return Register(destination, bytes, hash);
    }

    private static CustomFontEntry? Register(string path, byte[] bytes, string hash)
    {
        if (entries.TryGetValue(hash, out var existing)) return existing;
        var key = new Uri($"fonts:Imported{hash}", UriKind.Absolute);
        var collection = new ImportedFontCollection(key, bytes);
        FontManager.Current.AddFontCollection(collection);
        var familyUri = $"{key.OriginalString}#{collection.FamilyName}";
        var entry = new CustomFontEntry(familyUri, collection.FamilyName, path,
            ComputeCoverage(collection.Glyph));
        entries[hash] = entry;
        return entry;
    }

    public static string ComputeCoverage(GlyphTypeface? glyphTypeface)
    {
        if (glyphTypeface == null) return "覆盖未知";
        var labels = new List<string>();
        foreach (var (label, sample) in CoverageSamples)
        {
            if (sample.Length == 0) continue;
            var codePoint = char.ConvertToUtf32(sample, 0);
            try
            {
                if (glyphTypeface.CharacterToGlyphMap.TryGetGlyph(codePoint, out var glyph) && glyph != 0)
                    labels.Add(label);
            }
            catch
            {
                // Treat malformed cmap entries as unsupported.
            }
        }
        return labels.Count == 0 ? "未检测到示例字符" : string.Join("/", labels);
    }

    public static string ComputeCoverageForFamily(string? family)
    {
        if (string.IsNullOrWhiteSpace(family)) return "自动（按字符回退）";
        try
        {
            if (!family.StartsWith("fonts:", StringComparison.OrdinalIgnoreCase) &&
                !FontManager.Current.SystemFonts.Any(font =>
                    string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase)))
                return "未安装（使用系统回退）";
            var fontFamily = new FontFamily(family);
            if (FontManager.Current.TryGetGlyphTypeface(
                    new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal), out var glyph) &&
                glyph != null)
                return ComputeCoverage(glyph);
            return "未安装/无法解析（使用系统回退）";
        }
        catch
        {
            return "未安装/无法解析（使用系统回退）";
        }
    }
}
