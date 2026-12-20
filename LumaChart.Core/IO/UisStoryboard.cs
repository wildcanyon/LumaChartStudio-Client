using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LumaChart.Core.Models;

namespace LumaChart.Core.IO;

/// <summary>
/// One "background image layer" the convenient storyboard builder turns into
/// MalodyV legacy BGA (.uis) blocks: a motion section (:name plus name=...
/// entries) and a layer section (_name with tex/pos/size/anchor/opacity/zindex/
/// motion). The generated syntax mirrors the BGA scripts shipped with MalodyV
/// charts (Noterset.uis / ame.uis) so the game's legacy BGA parser accepts it.
/// </summary>
public sealed record UisLayerSpec(
    string Name,
    string TextureFile,
    double StartMs,
    double FadeInMs,
    double EndMs,
    double FadeOutMs,
    string MotionKind,
    double MotionDistancePx,
    double OpacityPercent = 100,
    int ZIndex = -1,
    string Position = "50%,50%",
    string Size = "100%,100%",
    int Anchor = 5);

public static class UisStoryboard
{
    private static readonly Regex SectionRegex = new(@"^\s*:([^\s:]+)\s*$", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex LayerRegex = new(@"^\s*(_[^\s:=]+)\s*$", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex KeyValueRegex = new(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex IdentifierRegex = new(@"^[A-Za-z0-9_\-]+$", RegexOptions.Compiled);
    private static readonly Regex TexRegex = new(@"(?m)^\s*tex\s*=\s*(.+?)\s*$", RegexOptions.Compiled);

    /// <summary>Motion block name generated for a layer (layer + "_m").</summary>
    public static string MotionNameFor(string layerName) => layerName + "_m";

    /// <summary>Returns a unique layer name (bg1, bg2, ...) not already present in the script.</summary>
    public static string NextLayerName(string existingText)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in LayerRegex.Matches(existingText ?? string.Empty))
            used.Add(match.Groups[1].Value.TrimStart('_'));
        for (var index = 1; index < 10000; index++)
        {
            var candidate = "bg" + index.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(candidate)) return candidate;
        }
        return "bg" + Guid.NewGuid().ToString("N")[..6];
    }

    /// <summary>Returns a layer name that is a safe .uis identifier and not used yet.</summary>
    public static string SanitizeLayerName(string? name)
    {
        var text = (name ?? string.Empty).Trim().TrimStart('_');
        if (text.Length == 0) return string.Empty;
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
            builder.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
        var result = builder.ToString().Trim('_');
        return result.Length == 0 ? string.Empty : result;
    }

    /// <summary>
    /// Builds the text inserted at the end of a .uis script for one background
    /// layer. Positions are centre-based (anchor 5) with percentage + pixel
    /// offsets matching the sample files ("50%+50"), fade values are absolute
    /// opacity percentages (0..100) and atime uses absolute (start,end) ms.
    /// </summary>
    public static string BuildLayerSnippet(UisLayerSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var name = SanitizeLayerName(spec.Name);
        if (name.Length == 0) throw new ArgumentException("图层名不能为空。", nameof(spec));
        if (!IdentifierRegex.IsMatch(name))
            throw new ArgumentException("图层名只能包含字母、数字、下划线和连字符。", nameof(spec));
        var texture = (spec.TextureFile ?? string.Empty).Trim();
        if (texture.Length == 0) throw new ArgumentException("请选择图层图片。", nameof(spec));
        if (texture.IndexOfAny(['\r', '\n', ',']) >= 0)
            throw new ArgumentException("图片文件名不能包含换行或逗号。", nameof(spec));

        var start = Math.Max(0, spec.StartMs);
        var end = Math.Max(start + 1, spec.EndMs);
        var fadeIn = Math.Clamp(spec.FadeInMs, 0, end - start);
        var fadeOut = Math.Clamp(spec.FadeOutMs, 0, end - start);
        var opacity = Math.Clamp(spec.OpacityPercent, 0, 100);
        var distance = Math.Max(0, spec.MotionDistancePx);
        var motion = MotionNameFor(name);

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.Append(':').Append(motion).AppendLine();
        var hasMotion = false;
        if (fadeIn > 0.5)
        {
            sb.Append("    name=fade,from=0,to=").Append(Num(opacity))
              .Append(",atime=(").Append(Num(start)).Append(',').Append(Num(start + fadeIn)).AppendLine(")");
            hasMotion = true;
        }
        if (fadeOut > 0.5)
        {
            var fadeStart = Math.Max(start, end - fadeOut);
            sb.Append("    name=fade,from=").Append(Num(opacity)).Append(",to=0")
              .Append(",atime=(").Append(Num(fadeStart)).Append(',').Append(Num(end)).AppendLine(")");
            hasMotion = true;
        }
        var motionLine = BuildMoveLine(spec.MotionKind, distance, start, Math.Max(start + 1, Math.Min(end, start + Math.Max(1, fadeIn > 0.5 ? fadeIn : end - start))));
        if (motionLine != null)
        {
            sb.Append("    ").AppendLine(motionLine);
            hasMotion = true;
        }
        if (!hasMotion)
            sb.Append("    name=show,atime=(").Append(Num(start)).Append(',').Append(Num(start + 1)).AppendLine(")");

        sb.AppendLine();
        sb.Append('_').AppendLine(name);
        sb.Append("    tex=").AppendLine(texture);
        sb.Append("    size=").AppendLine(string.IsNullOrWhiteSpace(spec.Size) ? "100%,100%" : spec.Size.Trim());
        sb.Append("    pos=").AppendLine(string.IsNullOrWhiteSpace(spec.Position) ? "50%,50%" : spec.Position.Trim());
        sb.Append("    anchor=").AppendLine(Math.Clamp(spec.Anchor, 1, 9).ToString(CultureInfo.InvariantCulture));
        // Base opacity 0 hides the layer before its fade-in motion starts,
        // matching the Noterset.uis storyboard layers; with no fade-in the
        // layer is simply visible from its start time at the requested opacity.
        var baseOpacity = fadeIn > 0.5 ? 0 : opacity;
        sb.Append("    opacity=").AppendLine(Num(baseOpacity));
        sb.Append("    zindex=").AppendLine(spec.ZIndex.ToString(CultureInfo.InvariantCulture));
        sb.Append("    motion=").AppendLine(motion);
        return sb.ToString();
    }

    private static string? BuildMoveLine(string? motionKind, double distance, double start, double end)
    {
        if (distance <= 0.5) return null;
        var trimmed = (motionKind ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed == "无") return null;
        var delta = Num(distance);
        var (name, from, to) = trimmed switch
        {
            "上浮" or "up" => ("my", "50%+" + delta, "50%"),
            "下滑" or "down" => ("my", "50%-" + delta, "50%"),
            "从右滑入" or "right" => ("movex", "50%+" + delta, "50%"),
            "从左滑入" or "left" => ("movex", "50%-" + delta, "50%"),
            _ => (string.Empty, string.Empty, string.Empty)
        };
        if (name.Length == 0) return null;
        return string.Create(CultureInfo.InvariantCulture,
            $"name={name},from={from},to={to},atime=({Num(start)},{Num(end)})");
    }

    private static string Num(double value) =>
        Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Empty script header for a brand-new storyboard.</summary>
    public static string DefaultHeader() => "@texpack main\n";

    /// <summary>
    /// Lightweight structural check for the storyboard dialog: lists layers and
    /// motions and reports references that MalodyV would ignore (motion names
    /// without a :section, a missing tex file, empty sections, duplicate layers).
    /// </summary>
    public static IReadOnlyList<string> Validate(string? script, string? chartDirectory = null)
    {
        var warnings = new List<string>();
        var text = script ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            warnings.Add("脚本为空，保存后 MalodyV 不会显示任何故事板内容。");
            return warnings;
        }
        var motions = new HashSet<string>(StringComparer.Ordinal);
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var layerBlocks = new List<(string Header, List<string> Lines)>();
        var motionBlocks = new List<(string Header, List<string> Lines)>();
        (string Header, List<string> Lines)? current = null;
        var isMotion = false;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var motionMatch = SectionRegex.Match(raw);
            if (motionMatch.Success)
            {
                if (current != null) (isMotion ? motionBlocks : layerBlocks).Add(current.Value);
                current = (motionMatch.Groups[1].Value, []);
                isMotion = true;
                motions.Add(motionMatch.Groups[1].Value);
                continue;
            }
            var layerMatch = LayerRegex.Match(raw);
            if (layerMatch.Success)
            {
                if (current != null) (isMotion ? motionBlocks : layerBlocks).Add(current.Value);
                current = (layerMatch.Groups[1].Value, []);
                isMotion = false;
                if (!layers.Add(layerMatch.Groups[1].Value)) warnings.Add($"图层 {layerMatch.Groups[1].Value} 重复定义。");
                continue;
            }
            if (current != null && raw.Trim().Length > 0) current.Value.Lines.Add(raw);
        }
        if (current != null) (isMotion ? motionBlocks : layerBlocks).Add(current.Value);

        foreach (var (header, lines) in motionBlocks)
        {
            if (lines.All(l => string.IsNullOrWhiteSpace(l.Trim()) || l.TrimStart().StartsWith('#')))
                warnings.Add($"动作段 :{header} 没有任何动作行。");
        }
        var textureCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (header, lines) in layerBlocks)
        {
            string? tex = null, motion = null;
            var hasTex = false;
            foreach (var line in lines)
            {
                var kv = KeyValueRegex.Match(line);
                if (!kv.Success) continue;
                if (kv.Groups[1].Value == "tex") { tex = kv.Groups[2].Value.Trim(); hasTex = true; }
                else if (kv.Groups[1].Value == "motion") motion = kv.Groups[2].Value.Trim();
            }
            if (!hasTex) warnings.Add($"图层 {header} 没有 tex= 图片。");
            if (!string.IsNullOrEmpty(motion) && !motions.Contains(motion))
                warnings.Add($"图层 {header} 引用的动作 {motion} 没有定义（缺少 :{motion} 段）。");
            if (!string.IsNullOrEmpty(tex) && !textureCache.Contains(tex))
            {
                textureCache.Add(tex);
                if (!string.IsNullOrWhiteSpace(chartDirectory) && !File.Exists(Path.Combine(chartDirectory, TexToFileName(tex!))))
                    warnings.Add($"找不到图层图片 {tex}（应放在谱面目录）。");
            }
        }
        return warnings;
    }

    /// <summary>Extracts referenced texture file names from the script's tex lines.</summary>
    public static IReadOnlyList<string> ReferencedTextures(string? script)
    {
        var result = new List<string>();
        foreach (Match match in TexRegex.Matches(script ?? string.Empty))
        {
            var name = TexToFileName(match.Groups[1].Value);
            if (name.Length > 0 && !result.Contains(name, StringComparer.OrdinalIgnoreCase)) result.Add(name);
        }
        return result;
    }

    private static string TexToFileName(string tex)
    {
        // BGA textures are plain chart-folder file names; some skins prefix a
        // texpack ("pack:file"), keep only the file part for existence checks.
        var text = (tex ?? string.Empty).Trim();
        var colon = text.LastIndexOf(':');
        if (colon >= 0) text = text[(colon + 1)..];
        var slash = text.LastIndexOfAny(['/', '\\']);
        if (slash >= 0) text = text[(slash + 1)..];
        return text.Trim();
    }

    /// <summary>Validates a storyboard file name as a plain chart-folder entry ending in .uis/.mui.</summary>
    public static bool IsValidStoryboardFileName(string? fileName, out string normalized)
    {
        normalized = (fileName ?? string.Empty).Trim();
        if (normalized.Length == 0) return false;
        if (normalized.IndexOfAny(['/', '\\', ':']) >= 0 || normalized.Any(char.IsControl)) return false;
        if (Path.GetFileName(normalized) != normalized || normalized is "." or "..") return false;
        var extension = Path.GetExtension(normalized);
        return extension.Equals(".uis", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".mui", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rebuilds a simple script from layer specs (header + generated blocks).</summary>
    public static string BuildScript(IEnumerable<UisLayerSpec> layers, string? header = null)
    {
        var builder = new StringBuilder(header ?? DefaultHeader());
        foreach (var layer in layers) builder.Append(BuildLayerSnippet(layer));
        return builder.ToString();
    }

    /// <summary>
    /// Parses scripts created by this builder (or equivalent simple BGA files)
    /// back into layer specs so the convenient editor can list, edit and
    /// delete layers without exposing raw text. Returns false for advanced
    /// scripts (text layers, range layers, @if directives, unknown motion
    /// commands) so the caller can fall back to raw-script mode instead of
    /// dropping data.
    /// </summary>
    public static bool TryParseSimpleLayers(string? script, out List<UisLayerSpec> layers, out string? error)
    {
        layers = [];
        error = null;
        var text = (script ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        if (string.IsNullOrWhiteSpace(text)) return true;

        var motionBlocks = new Dictionary<string, List<MotionEntry>>(StringComparer.Ordinal);
        var layerBlocks = new List<(string Name, Dictionary<string, string> Props)>();
        // Block kind: 0 = top level, 1 = motion (:name), 2 = layer (_name)
        var kind = 0;
        string currentName = string.Empty;
        var currentProps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<MotionEntry>? currentMotion = null;

        void Flush()
        {
            if (kind == 1 && currentMotion != null) motionBlocks[currentName] = currentMotion;
            if (kind == 2) layerBlocks.Add((currentName, new Dictionary<string, string>(currentProps, StringComparer.OrdinalIgnoreCase)));
            currentMotion = null;
            currentProps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            kind = 0;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#')) continue;
            if (line.StartsWith('@'))
            {
                if (line.StartsWith("@texpack", StringComparison.OrdinalIgnoreCase) && kind == 0) continue;
                error = "脚本包含高级指令 " + line.Split(' ')[0] + "，已使用原始脚本模式。";
                return false;
            }
            var motionMatch = SectionRegex.Match(raw);
            if (motionMatch.Success)
            {
                Flush();
                kind = 1;
                currentName = motionMatch.Groups[1].Value.Trim();
                if (currentName.Length == 0) { error = "存在空的动作段名。"; return false; }
                currentMotion = [];
                continue;
            }
            var layerMatch = LayerRegex.Match(raw);
            if (layerMatch.Success)
            {
                Flush();
                kind = 2;
                currentName = layerMatch.Groups[1].Value.Trim().TrimStart('_');
                if (currentName.Length == 0 || currentName.IndexOfAny(['[', ']', ' ']) >= 0)
                {
                    error = "脚本包含范围层或特殊图层名 " + layerMatch.Groups[1].Value.Trim() + "，已使用原始脚本模式。";
                    return false;
                }
                continue;
            }
            var kv = KeyValueRegex.Match(raw);
            if (!kv.Success || kind == 0)
            {
                error = "脚本包含无法识别的行：" + line[..Math.Min(40, line.Length)];
                return false;
            }
            var key = kv.Groups[1].Value;
            var value = kv.Groups[2].Value.Trim();
            if (kind == 1)
            {
                var parts = SplitMotionLine(raw.Trim());
                if (!parts.TryGetValue("name", out var motionName) || motionName.Length == 0)
                {
                    error = $"动作段 :{currentName} 的一行缺少 name=。";
                    return false;
                }
                if (!IsKnownSimpleMotion(motionName))
                {
                    error = $"动作段 :{currentName} 使用了便捷编辑器不支持的动作 {motionName}，已使用原始脚本模式。";
                    return false;
                }
                if (!parts.TryGetValue("atime", out var atime) || !TryParseAtime(atime, out var atStart, out var atEnd))
                {
                    error = $"动作段 :{currentName} 的 atime 无法解析。";
                    return false;
                }
                parts.TryGetValue("from", out var from);
                parts.TryGetValue("to", out var to);
                int repeat = 1;
                if (parts.TryGetValue("r", out var repeatText) && int.TryParse(repeatText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r > 1)
                    repeat = r;
                currentMotion!.Add(new MotionEntry(motionName, from ?? string.Empty, to ?? string.Empty, atStart, atEnd));
            }
            else
            {
                if (key.Equals("type", StringComparison.OrdinalIgnoreCase) &&
                    !(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var typeValue) && Math.Abs(typeValue) < 0.001))
                {
                    error = "脚本包含文字/自定义类型图层，已使用原始脚本模式。";
                    return false;
                }
                currentProps[key] = value;
            }
        }
        Flush();

        foreach (var (name, props) in layerBlocks)
        {
            if (!props.TryGetValue("tex", out var tex) || string.IsNullOrWhiteSpace(tex))
            {
                error = $"图层 _{name} 缺少 tex=。";
                return false;
            }
            var size = props.TryGetValue("size", out var sizeText) ? sizeText : "100%,100%";
            var pos = props.TryGetValue("pos", out var posText) ? posText : "50%,50%";
            var anchor = props.TryGetValue("anchor", out var anchorText) &&
                         int.TryParse(anchorText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedAnchor)
                ? Math.Clamp(parsedAnchor, 1, 9) : 5;
            var zIndex = props.TryGetValue("zindex", out var zText) &&
                         int.TryParse(zText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedZ) ? parsedZ : -1;
            var baseOpacity = props.TryGetValue("opacity", out var opacityText) &&
                              double.TryParse(opacityText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedOpacity)
                ? parsedOpacity : 100;
            props.TryGetValue("motion", out var motionName);
            var entries = !string.IsNullOrWhiteSpace(motionName) && motionBlocks.TryGetValue(motionName!, out var found)
                ? found : [];

            double start = double.MaxValue, end = double.MinValue;
            double opacity = baseOpacity, fadeIn = 0, fadeOut = 0;
            var motionKind = "无";
            double distance = 0;
            foreach (var entry in entries)
            {
                start = Math.Min(start, entry.StartMs);
                end = Math.Max(end, entry.EndMs);
                if (entry.Name is "fade" or "f")
                {
                    if (!TryParsePercent(entry.From, out var fromV) || !TryParsePercent(entry.To, out var toV))
                    {
                        error = $"图层 _{name} 的淡入淡出值无法解析。";
                        return false;
                    }
                    if (fromV <= 0.001 && toV > 0.001)
                    {
                        fadeIn = Math.Max(0, entry.EndMs - entry.StartMs);
                        opacity = toV;
                    }
                    else if (fromV > 0.001 && toV <= 0.001)
                    {
                        fadeOut = Math.Max(0, entry.EndMs - entry.StartMs);
                        if (fadeIn <= 0.001) opacity = fromV;
                    }
                }
                else if (entry.Name is "my" or "movex")
                {
                    if (!TryParseCenterOffset(entry.From, out var fromOffset) ||
                        !TryParseCenterOffset(entry.To, out var toOffset))
                    {
                        error = $"图层 _{name} 的移动 from/to 需要是 50%±像素 形式。";
                        return false;
                    }
                    distance = Math.Max(distance, Math.Abs(fromOffset - toOffset));
                    if (Math.Abs(fromOffset - toOffset) > 0.001)
                    {
                        motionKind = entry.Name switch
                        {
                            "my" => fromOffset > toOffset ? "上浮" : "下滑",
                            _ => fromOffset > toOffset ? "从右滑入" : "从左滑入"
                        };
                    }
                }
            }
            if (start == double.MaxValue) { start = 0; end = 1000; }
            else if (end <= start) end = start + 1000;
            // Clamp fades so a regenerated snippet never exceeds the layer span.
            if (fadeIn > end - start) fadeIn = Math.Max(0, end - start);
            if (fadeOut > end - start) fadeOut = Math.Max(0, end - start);
            layers.Add(new UisLayerSpec(
                SanitizeLayerName(name), tex.Trim(), Math.Max(0, start), fadeIn, end, fadeOut,
                motionKind, distance, Math.Clamp(opacity, 0, 100), zIndex, pos, size, anchor));
        }
        layers.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
        return true;
    }

    private sealed record MotionEntry(string Name, string From, string To, double StartMs, double EndMs);

    private static bool IsKnownSimpleMotion(string name) => name is "fade" or "f" or "my" or "movex" or "show" or "hide";

    private static Dictionary<string, string> SplitMotionLine(string value)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var depth = 0;
        var start = 0;
        void Add(string token)
        {
            var eq = token.IndexOf('=');
            if (eq <= 0) return;
            result[token[..eq].Trim()] = token[(eq + 1)..].Trim();
        }
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '(') depth++;
            else if (value[i] == ')') depth = Math.Max(0, depth - 1);
            else if (value[i] == ',' && depth == 0)
            {
                Add(value[start..i]);
                start = i + 1;
            }
        }
        Add(value[start..]);
        return result;
    }

    private static bool TryParseAtime(string token, out double start, out double end)
    {
        start = end = 0;
        var text = token.Trim();
        if (text.StartsWith('(') && text.EndsWith(')')) text = text[1..^1];
        var parts = text.Split(',');
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out start) ||
            !double.IsFinite(start)) return false;
        var second = parts[1].Trim();
        var relative = second.StartsWith('+');
        if (relative) second = second[1..];
        if (!double.TryParse(second, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed)) return false;
        end = relative ? start + parsed : parsed;
        if (end <= start) end = start + 1;
        return true;
    }

    private static bool TryParsePercent(string token, out double value)
    {
        value = 0;
        var text = token.Trim().TrimEnd('%');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private static bool TryParseCenterOffset(string token, out double offset)
    {
        offset = 0;
        var text = (token ?? string.Empty).Trim();
        // Forms accepted: "50%", "50%+50", "50%-80" (center plus pixel offset).
        if (!text.StartsWith("50%", StringComparison.Ordinal)) return false;
        var rest = text[3..].Trim();
        if (rest.Length == 0) return true;
        if (rest[0] is not ('+' or '-')) return false;
        return double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out offset) &&
               double.IsFinite(offset);
    }
}
