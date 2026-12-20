namespace LumaChart.Core.Vivid;

public sealed record VsmModChoice(string Name, int RequiredProxy);

/// <summary>Human readable description of a vivid/stasis VSM modifier (for the SV editor's effect preview).</summary>
public sealed record VsmModDescription(
    string Name,
    string Title,
    string Category,
    string Description,
    string ValueHint,
    bool HasLivePreview);

/// <summary>
/// Catalog of vivid/stasis VSM objects, modifiers and easing names extracted from
/// stray-vivify 0.9.7, plus Chinese descriptions used by the SV effect preview.
/// </summary>
public static class VsmCatalog
{
    public static IReadOnlyList<string> Objects => VsmCatalogData.Objects;

    public static IReadOnlyList<string> Easings => VsmCatalogData.Easings;

    public static IReadOnlyList<VsmModChoice> ModsForObject(string obj)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<VsmModChoice>();
        void AddRange(string key)
        {
            if (!VsmCatalogData.Mods.TryGetValue(key, out var list)) return;
            foreach (var (name, proxy) in list)
                if (seen.Add(name)) result.Add(new VsmModChoice(name, proxy));
        }
        AddRange("obj_base_gimmick");
        if (!string.Equals(obj, "obj_base_gimmick", StringComparison.Ordinal)) AddRange(obj);
        return result;
    }

    /// <summary>All modifier names available anywhere in the catalog (base + every object).</summary>
    public static IReadOnlyList<string> AllModNames()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var (_, list) in VsmCatalogData.Mods)
            foreach (var (name, _) in list)
                if (seen.Add(name)) result.Add(name);
        return result;
    }

    /// <summary>
    /// Mirror of stray-vivify PROXY_REQUIREMENT: base modifiers declare a fixed
    /// proxy (-1 = global, 0 = proxy 0...), object-specific modifiers return null
    /// (the editor treats that as "free", selectable proxy).
    /// </summary>
    public static int? RequiredProxy(string modName)
    {
        if (!VsmCatalogData.Mods.TryGetValue("obj_base_gimmick", out var list)) return null;
        foreach (var (name, proxy) in list)
            if (string.Equals(name, modName, StringComparison.Ordinal)) return proxy;
        return null;
    }

    public static IReadOnlyList<string> EasingsFor(string easing) => Easings;

    public static VsmModDescription Describe(string modName) => Describe(modName, null);

    public static VsmModDescription Describe(string modName, string? obj)
    {
        var name = modName ?? "";
        if (Descriptions.TryGetValue(name, out var entry)) return entry;
        if (name.Equals("jump", StringComparison.OrdinalIgnoreCase))
            return new VsmModDescription(name, "jump（4KSP 不支持）", "其他",
                "jump 是 Malody .mc 的 Timing 效果（瞬时快进 n 毫秒），4KSP 的 .vsc/.vsm 不识别该 mod——MalodyV 与 Luma 试玩都忽略它，只有原文保留。模拟：短促高速 velocity 脉冲（如 16,0.1,linear,20,1,velocity,-1），或 yoffset 瞬时位移后在后面写回 0。",
                "—", false);
        if (name.StartsWith("textalp", StringComparison.Ordinal))
            return new VsmModDescription(name, "剧情文本透明度", "剧情/故事板", "故事板文字段的透明度（0–1），配合 text 文件里的文本序列使用。", "0–1", true);
        if (name.StartsWith("textx", StringComparison.OrdinalIgnoreCase))
            return new VsmModDescription(name, "剧情文本 X", "剧情/故事板", "故事板文字段的横向位置。", "像素/坐标", true);
        if (name.StartsWith("texty", StringComparison.OrdinalIgnoreCase))
            return new VsmModDescription(name, "剧情文本 Y", "剧情/故事板", "故事板文字段的纵向位置。", "像素/坐标", true);
        if (name.StartsWith("textsep", StringComparison.OrdinalIgnoreCase))
            return new VsmModDescription(name, "剧情文本字间距", "剧情/故事板", "故事板文字段的字间距/行距。", "像素", true);
        if (name.StartsWith("jumpto", StringComparison.OrdinalIgnoreCase))
            return new VsmModDescription(name, "剧情跳转", "剧情/故事板", "故事板文本/段落的跳转指令。", "目标段序号", false);
        if (name.StartsWith("scrollind", StringComparison.Ordinal))
        {
            var lane = name.Length > 9 ? name[9..] : "?";
            var laneName = lane switch
            {
                "0" => "主轨 0", "1" => "主轨 1", "2" => "主轨 2", "3" => "主轨 3",
                "4" => "bumper 4", "5" => "bumper 5", "6" => "bumper 6", _ => "轨道 " + lane
            };
            return new VsmModDescription(name, "分轨流速", "音符控制", $"仅改变 {laneName} 的音符纵向流速倍率。", "倍率", true);
        }
        var category = CategoryOf(name);
        var owner = string.IsNullOrWhiteSpace(obj) ? "当前对象" : obj;
        var (title, hint, preview) = category switch
        {
            "画面后期" => ("画面后期参数", "0–1 / 强度", false),
            "代理变换" => ("代理变换参数", "像素 / 度 / 倍率", true),
            "着色器裁剪" => ("着色器裁剪参数", "0–1（UV）", true),
            "透明/显隐" => ("图层显隐/透明度", "0–1", true),
            "位置/位移" => ("位置偏移", "像素", true),
            "速度/时间" => ("速度/时间参数", "倍率 / 毫秒", true),
            "剧情/故事板" => ("剧情/故事板指令", "开关 / 序号", false),
            _ => ("对象专属效果", "数值", false)
        };
        var text = category switch
        {
            "剧情/故事板" => $"{owner} 的剧情/故事板控制参数（章节过场、差分图、对话、视频、命令或帧序号）。完整视觉需要 vivid/stasis 的对应源文件与素材，这里只能显示数值变化。",
            _ => $"{owner} 的对象专属参数 `{name}`。LumaChart 按数值/通用画面效果预览；具体语义由 vivid/stasis 中该对象的 GML 逻辑决定。"
        };
        return new VsmModDescription(name, title, category, text, hint, preview);
    }

    private static string CategoryOf(string name)
    {
        if (name.StartsWith("fx_", StringComparison.Ordinal) || name is "gray" or "barrel" or "barrel2" or "hdistort"
            or "fish" or "vig" or "bloom" or "glitchamp" or "glitchoffset" or "static" or "uhnoise" or "abx" or "aby"
            or "aberamp" or "abberationxamp" or "abberationyamp" or "wflash" or "rainbow" or "film" or "glow" or "filmsat"
            or "lwchroma" or "lwjitterintensity" or "lwflickerspd" or "heartattack1" or "heartattack2" or "heartattack3"
            or "heartattack4" or "heartattack5" or "heartattack6")
            return "画面后期";
        if (name.StartsWith("pr", StringComparison.Ordinal) && name.Length <= 6 && name is not "process")
            return "代理变换";
        if (name.StartsWith("sh", StringComparison.Ordinal) && name.Length <= 4)
            return "着色器裁剪";
        if (name.Contains("alph", StringComparison.OrdinalIgnoreCase) || name.Contains("alpha", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("vis", StringComparison.Ordinal) || name.EndsWith("enable", StringComparison.Ordinal)
            || name.Contains("toggle", StringComparison.OrdinalIgnoreCase) || name.Contains("destroy", StringComparison.OrdinalIgnoreCase)
            || name.Contains("create", StringComparison.OrdinalIgnoreCase) || name.Contains("show", StringComparison.OrdinalIgnoreCase)
            || name.Contains("alpha", StringComparison.OrdinalIgnoreCase) || name.Contains("flash", StringComparison.OrdinalIgnoreCase))
            return "透明/显隐";
        if (name is "posx" or "posy" or "tx" or "ty" or "tx2" or "ty2" or "tx3" or "ty3" or "txj" or "tyj"
            or "tz" or "tzx" or "tzy" or "yoffset" or "prx" or "pry")
            return "位置/位移";
        if (name.Contains("speed", StringComparison.OrdinalIgnoreCase) || name.Contains("spd", StringComparison.OrdinalIgnoreCase)
            || name is "velocity" or "scrollspeed" or "scrollind0" or "scrollind1" or "scrollind2" or "scrollind3"
            or "scrollind4" or "scrollind5" or "scrollind6" or "boost_time" or "boost_distance")
            return "速度/时间";
        if (name.StartsWith("story", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sm_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("supernova", StringComparison.OrdinalIgnoreCase) || name.StartsWith("self_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("setup_", StringComparison.OrdinalIgnoreCase) || name.Contains("dialogue", StringComparison.OrdinalIgnoreCase)
            || name.Contains("video", StringComparison.OrdinalIgnoreCase) || name.Contains("cover", StringComparison.OrdinalIgnoreCase)
            || name.Contains("frame", StringComparison.OrdinalIgnoreCase) || name.Contains("command", StringComparison.OrdinalIgnoreCase)
            || name.Contains("story", StringComparison.OrdinalIgnoreCase) || name.StartsWith("plaudite_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("chorus_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("buildup_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("end_", StringComparison.OrdinalIgnoreCase) || name.Contains("heartattack", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("df_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("lr_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("angelstar_checker", StringComparison.OrdinalIgnoreCase) || name.Contains("mask", StringComparison.OrdinalIgnoreCase)
            || name.Contains("bg", StringComparison.OrdinalIgnoreCase) || name.Contains("cutin", StringComparison.OrdinalIgnoreCase)
            || name.Contains("laser", StringComparison.OrdinalIgnoreCase) || name.Contains("star", StringComparison.OrdinalIgnoreCase))
            return "剧情/故事板";
        return "对象专属";
    }

    private static readonly Dictionary<string, VsmModDescription> Descriptions = BuildDescriptions();

    private static void Add(Dictionary<string, VsmModDescription> map, string name, string title, string category,
        string desc, string hint, bool preview) =>
        map[name] = new VsmModDescription(name, title, category, desc, hint, preview);

    private static Dictionary<string, VsmModDescription> BuildDescriptions()
    {
        var m = new Dictionary<string, VsmModDescription>(StringComparer.Ordinal);
        // -------- global note control --------
        Add(m, "scrollspeed", "音符流速", "音符控制", "与基础流速相乘，控制音符下落速度；负值表示倒流。", "倍率（1=正常）", true);
        Add(m, "velocity", "音符流速（velocity）", "音符控制", "与 scrollspeed 叠加的音符流速倍率，效果与 scrollspeed 类似。", "倍率（1=正常）", true);
        Add(m, "scrollind0", "分轨流速 0", "音符控制", "只改变第 0 轨（主轨）的流速。", "倍率", true);
        Add(m, "scrollind1", "分轨流速 1", "音符控制", "只改变第 1 轨（主轨）的流速。", "倍率", true);
        Add(m, "scrollind2", "分轨流速 2", "音符控制", "只改变第 2 轨（主轨）的流速。", "倍率", true);
        Add(m, "scrollind3", "分轨流速 3", "音符控制", "只改变第 3 轨（主轨）的流速。", "倍率", true);
        Add(m, "scrollind4", "分轨流速 4", "音符控制", "只改变 bumper 轨 4 的流速。", "倍率", true);
        Add(m, "scrollind5", "分轨流速 5", "音符控制", "只改变 bumper 轨 5 的流速。", "倍率", true);
        Add(m, "scrollind6", "分轨流速 6", "音符控制", "只改变 bumper 轨 6 的流速。", "倍率", true);
        Add(m, "noterot", "音符旋转", "音符控制", "所有音符的绘制角度（度），不作用于长条。", "角度（度）", true);
        Add(m, "drawdist", "绘制距离", "音符控制", "判定线上方音符的最大显示距离（像素）；超过则不绘制。", "像素", true);
        Add(m, "freeze", "音符冻结", "音符控制", "冻结音符的视觉位置（视觉停在原处），判定与计分照常进行。", "0/1", true);
        Add(m, "wave", "音符波浪", "音符控制", "给音符纵向运动叠加正弦波（值 ≥10 时更明显）。", "像素/幅度", true);
        Add(m, "driven", "判定线位置", "音符控制", "改变判定线的纵向位置（相对屏幕高度，>1.6 出屏）。", "0–1.6 屏幕高度比例", true);
        Add(m, "yoffset", "音符 Y 偏移", "音符控制", "所有音符的视觉 Y 偏移（像素），不影响判定位置。", "像素", true);
        Add(m, "beat", "节拍抖动", "音符控制", "每拍让音符左右抖动，符号逐拍交替；实际 X 位移 = sin((音符时间−视觉时间)/60+π/2) × 值 × 0.11 × 二次包络（每拍 +0.3 相位、0.3 处峰值、约 30% 时间不动），MalodyV 中 80 约 8.8px。", "数值（实际像素 ≈ 值 × 0.11）", true);
        Add(m, "notealp", "音符透明度", "音符控制", "全部音符的透明度。", "0–1", true);
        Add(m, "boost_distance", "加速距离", "音符控制", "vivid/stasis 的助推距离（具体语义未公开）。", "数值", false);
        Add(m, "boost_time", "加速时间", "音符控制", "vivid/stasis 的助推时间（具体语义未公开）。", "数值", false);
        // -------- particles --------
        Add(m, "pburstleft", "左侧粒子爆发", "粒子", ">0 时在屏幕左侧触发 N 次粒子爆发，随后自动归零。", "次数", false);
        Add(m, "pburstright", "右侧粒子爆发", "粒子", ">0 时在屏幕右侧触发 N 次粒子爆发，随后自动归零。", "次数", false);
        Add(m, "pburstspeed", "粒子爆发速度", "粒子", "粒子爆发的初始速度倍率。", "倍率", false);
        Add(m, "particlexpower", "粒子横向速度", "粒子", "每帧给粒子叠加的横向移动量。", "像素/帧", false);
        Add(m, "particleypower", "粒子纵向速度", "粒子", "每帧给粒子叠加的纵向移动量。", "像素/帧", false);
        // -------- VFX --------
        Add(m, "fx_contrast", "对比度", "画面后期", "整体画面对比度：0=去色，1=正常，>1 更强烈。", "0–2", true);
        Add(m, "fx_glow", "辉光", "画面后期", "对全屏施加泛光/辉光效果。", "0–1", true);
        Add(m, "fx_particleglow", "粒子辉光", "画面后期", "只对粒子施加与 fx_glow 相同的辉光。", "0–1", true);
        Add(m, "fx_film", "胶片效果", "画面后期", "胶片颗粒 + 画面抖动。", "0/1", true);
        Add(m, "fx_chroma_distort", "色散扭曲", "画面后期", "色差/色散扭曲强度。", "强度", true);
        Add(m, "fx_hue_hue", "色相", "画面后期", "色相偏移。", "角度", true);
        Add(m, "fx_hue_saturation", "饱和度", "画面后期", "饱和度倍率。", "倍率", true);
        Add(m, "fx_edge", "边缘", "画面后期", "边缘检测/描边强度。", "强度", true);
        Add(m, "fx_posterize", "色调分离", "画面后期", "色调分离级数（数值越小色阶越少）。", "级数", true);
        Add(m, "fx_posterize_vis", "色调分离开关", "画面后期", "0/1 开关。", "0/1", true);
        Add(m, "fx_twirl", "旋转扭曲", "画面后期", "以屏幕中心旋转扭曲画面的强度。", "强度", true);
        Add(m, "fx_underwater", "水下扭曲", "画面后期", "水波折射扭曲强度。", "强度", true);
        Add(m, "fx_zoom", "缩放", "画面后期", "画面整体缩放。", "倍率", true);
        Add(m, "fx_red", "红色叠加", "画面后期", "画面叠加强烈红色。", "0–1", true);
        Add(m, "fx_colorise_intensity", "着色强度", "画面后期", "整体上色强度。", "0–1", true);
        Add(m, "fx_colorise_col_rgb", "着色颜色", "画面后期", "上色颜色（RGB 整数/颜色值）。", "RGB/颜色", true);
        // -------- UI / proxy --------
        Add(m, "uialpha", "UI 透明度", "UI", "非轨道/音符 UI 的透明度（不影响音符、分数与轨道）。", "0–1", true);
        Add(m, "hom", "hom", "UI", "未公开的全局 UI 参数。", "数值", false);
        Add(m, "prx", "代理 X 偏移", "代理变换", "代理对象 X 偏移，多个 prx 相加。", "像素", true);
        Add(m, "prxb", "代理 X 偏移 B", "代理变换", "代理对象 X 偏移（加法叠加）。", "像素", true);
        Add(m, "prxc", "代理 X 偏移 C", "代理变换", "代理对象 X 偏移（加法叠加）。", "像素", true);
        Add(m, "prxd", "代理 X 偏移 D", "代理变换", "代理对象 X 偏移（加法叠加）。", "像素", true);
        Add(m, "pry", "代理 Y 偏移", "代理变换", "代理对象 Y 偏移，多个 pry 相加。", "像素", true);
        Add(m, "pryb", "代理 Y 偏移 B", "代理变换", "代理对象 Y 偏移（加法叠加）。", "像素", true);
        Add(m, "pryc", "代理 Y 偏移 C", "代理变换", "代理对象 Y 偏移（加法叠加）。", "像素", true);
        Add(m, "pryd", "代理 Y 偏移 D", "代理变换", "代理对象 Y 偏移（加法叠加）。", "像素", true);
        Add(m, "prsx", "代理 X 倾斜", "代理变换", "代理对象 X 轴斜切。", "比例", true);
        Add(m, "pra", "代理不透明度", "代理变换", "代理对象整体透明度（相乘）。", "0–1", true);
        Add(m, "przm", "整体缩放", "代理变换", "代理对象缩放倍率（多个相乘）。", "倍率", true);
        Add(m, "przmb", "整体缩放 B", "代理变换", "代理对象缩放倍率（相乘）。", "倍率", true);
        Add(m, "przmc", "整体缩放 C", "代理变换", "代理对象缩放倍率（相乘）。", "倍率", true);
        Add(m, "przx", "X 缩放", "代理变换", "只缩放 X 轴（相乘）。", "倍率", true);
        Add(m, "przy", "Y 缩放", "代理变换", "只缩放 Y 轴（相乘）。", "倍率", true);
        Add(m, "prrx", "X 角度缩放", "代理变换", "取角度余弦作为 X 缩放（相乘）。", "角度（度）", true);
        Add(m, "prry", "Y 角度缩放", "代理变换", "取角度余弦作为 Y 缩放（相乘）。", "角度（度）", true);
        Add(m, "prrz", "代理旋转", "代理变换", "代理对象平面旋转角度，多个相加。", "角度（度）", true);
        Add(m, "prrzb", "代理旋转 B", "代理变换", "代理对象平面旋转角度（相加）。", "角度（度）", true);
        Add(m, "prvib", "代理震动", "代理变换", "代理对象震动（仅 dual/ram 实现）。", "强度", false);
        Add(m, "prct", "代理裁剪上", "代理变换", "按 UV 0–1 裁剪代理对象上边缘。", "0–1", true);
        Add(m, "prcb", "代理裁剪下", "代理变换", "按 UV 0–1 裁剪代理对象下边缘。", "0–1", true);
        Add(m, "prcl", "代理裁剪左", "代理变换", "按 UV 0–1 裁剪代理对象左边缘。", "0–1", true);
        Add(m, "prcr", "代理裁剪右", "代理变换", "按 UV 0–1 裁剪代理对象右边缘。", "0–1", true);
        Add(m, "shct", "着色器裁剪上", "着色器裁剪", "着色器内 UV 上边界。", "0–1", true);
        Add(m, "shcb", "着色器裁剪下", "着色器裁剪", "着色器内 UV 下边界。", "0–1", true);
        Add(m, "shcl", "着色器裁剪左", "着色器裁剪", "着色器内 UV 左边界。", "0–1", true);
        Add(m, "shcr", "着色器裁剪右", "着色器裁剪", "着色器内 UV 右边界。", "0–1", true);
        Add(m, "shft", "裁剪羽化上", "着色器裁剪", "上边缘裁剪的羽化宽度。", "0–1", true);
        Add(m, "shfb", "裁剪羽化下", "着色器裁剪", "下边缘裁剪的羽化宽度。", "0–1", true);
        Add(m, "shfl", "裁剪羽化左", "着色器裁剪", "左边缘裁剪的羽化宽度。", "0–1", true);
        Add(m, "shfr", "裁剪羽化右", "着色器裁剪", "右边缘裁剪的羽化宽度。", "0–1", true);
        Add(m, "shxs", "波浪 X 速度", "着色器裁剪", "X 方向波浪速度。", "数值", true);
        Add(m, "shxp", "波浪 X 周期", "着色器裁剪", "X 方向波浪周期。", "数值", true);
        Add(m, "shxa", "波浪 X 幅度", "着色器裁剪", "X 方向波浪振幅。", "数值", true);
        Add(m, "shys", "波浪 Y 速度", "着色器裁剪", "Y 方向波浪速度。", "数值", true);
        Add(m, "shyp", "波浪 Y 周期", "着色器裁剪", "Y 方向波浪周期。", "数值", true);
        Add(m, "shya", "波浪 Y 幅度", "着色器裁剪", "Y 方向波浪振幅。", "数值", true);
        Add(m, "spinradius", "旋转半径", "代理变换", "旋转半径（仅 00/ram/dual 实现）。", "像素", false);
        Add(m, "spinx", "旋转中心 X", "代理变换", "旋转中心 X（基本未使用）。", "数值", false);
        Add(m, "spiny", "旋转中心 Y", "代理变换", "旋转中心 Y（仅 00 的 gimmick 对象实现）。", "数值", false);
        Add(m, "enable_hue", "色相开关", "画面后期", "是否启用色相效果。", "0/1", true);
        Add(m, "enable_posterize", "色调分离开关", "画面后期", "是否启用色调分离效果。", "0/1", true);
        Add(m, "shadermode", "着色器模式", "画面后期", "切换该曲目专用的着色器/画面模式。", "模式序号", false);

        // -------- shared object-specific visual parameters --------
        Add(m, "glitchamp", "故障振幅", "画面后期", "故障/RGB 分离与画面抖动的强度。", "强度", true);
        Add(m, "glitchoffset", "故障偏移", "画面后期", "故障效果的水平偏移。", "像素/比例", true);
        Add(m, "gray", "灰度", "画面后期", "画面去色强度（0=彩色，1=灰度）。", "0–1", true);
        Add(m, "bloom", "泛光", "画面后期", "高亮区域泛光强度。", "0–1", true);
        Add(m, "glow", "辉光", "画面后期", "辉光强度。", "0–1", true);
        Add(m, "film", "胶片", "画面后期", "胶片颗粒/抖动开关。", "0/1", true);
        Add(m, "filmsat", "胶片饱和", "画面后期", "胶片效果中的饱和度。", "倍率", true);
        Add(m, "fish", "鱼眼", "画面后期", "鱼眼镜头畸变强度。", "强度", true);
        Add(m, "vig", "暗角", "画面后期", "屏幕四周暗角强度。", "强度", true);
        Add(m, "barrel", "桶形畸变", "画面后期", "桶形镜头畸变。", "强度", true);
        Add(m, "barrel2", "桶形畸变 2", "画面后期", "第二层桶形畸变。", "强度", true);
        Add(m, "hdistort", "水平扭曲", "画面后期", "水平方向扭曲。", "强度", true);
        Add(m, "abx", "色差 X", "画面后期", "红色/蓝色通道的水平错位。", "像素", true);
        Add(m, "aby", "色差 Y", "画面后期", "红色/蓝色通道的垂直错位。", "像素", true);
        Add(m, "aberamp", "色差强度", "画面后期", "色差（色散）的整体强度。", "强度", true);
        Add(m, "abberationxamp", "色差幅度 X", "画面后期", "色差水平幅度。", "强度", true);
        Add(m, "abberationyamp", "色差幅度 Y", "画面后期", "色差垂直幅度。", "强度", true);
        Add(m, "static", "噪点", "画面后期", "电视雪花/噪点强度。", "0–1", true);
        Add(m, "uhnoise", "噪波", "画面后期", "高频噪波强度。", "强度", true);
        Add(m, "wflash", "白色闪光", "画面后期", "全屏白闪强度。", "0–1", true);
        Add(m, "rainbow", "彩虹叠加", "画面后期", "彩虹色叠加。", "强度", true);
        Add(m, "sides", "侧边效果", "画面后期", "屏幕两侧的效果强度。", "强度", true);
        Add(m, "posx", "X 位置", "位置/位移", "背景/图层 X 位置偏移。", "像素", true);
        Add(m, "posy", "Y 位置", "位置/位移", "背景/图层 Y 位置偏移。", "像素", true);
        Add(m, "vib", "震动", "位置/位移", "背景/图层震动强度。", "强度", true);
        Add(m, "vibx", "横向震动", "位置/位移", "横向震动强度。", "强度", true);
        Add(m, "viby", "纵向震动", "位置/位移", "纵向震动强度。", "强度", true);
        Add(m, "cover1", "立绘/遮罩 1", "透明/显隐", "第一层 CG/立绘的显隐或透明度。", "0–1", false);
        Add(m, "cover2", "立绘/遮罩 2", "透明/显隐", "第二层 CG/立绘的显隐或透明度。", "0–1", false);
        Add(m, "cover3", "立绘/遮罩 3", "透明/显隐", "第三层 CG/立绘的显隐或透明度。", "0–1", false);
        Add(m, "notealp", "音符透明度", "透明/显隐", "音符透明度。", "0–1", true);
        Add(m, "noteoverlayalp", "音符叠加层透明度", "透明/显隐", "音符覆盖层（overlay）透明度。", "0–1", true);
        Add(m, "holdoverlayalpha", "长条叠加层透明度", "透明/显隐", "长条覆盖层透明度。", "0–1", true);
        Add(m, "scorealph", "分数文字透明度", "透明/显隐", "分数/连击文字的透明度。", "0–1", true);
        Add(m, "bgalph", "背景透明度", "透明/显隐", "背景图层透明度。", "0–1", true);
        Add(m, "video", "视频图层", "剧情/故事板", "背景视频的显隐开关。", "0/1", false);
        Add(m, "sg_endblip", "结束提示", "剧情/故事板", "段落结束提示层。", "0/1", false);
        Add(m, "sg_endblip_destroy", "销毁结束提示", "剧情/故事板", "销毁结束提示层。", "0/1", false);
        Add(m, "fxdist1", "距离特效 1", "画面后期", "距离类视觉特效参数。", "数值", true);
        Add(m, "fxdist2", "距离特效 2", "画面后期", "距离类视觉特效参数。", "数值", true);
        Add(m, "parttimer", "粒子计时", "粒子", "粒子计时参数。", "数值", false);
        return m;
    }
}
