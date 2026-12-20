namespace LumaChart.Core.Vivid;

/// <summary>
/// SDVX special audio effect presets modelled after Sound Voltex chart data:
/// FX notes support per-note SFX; FX long notes support a filter (LPF/HPF/BPF/PEAK);
/// lasers have a sound/gain type, a slam sound and a PEAK filter. These are
/// Luma-only metadata used for editing/preview (MalodyV has no SDVX notes).
/// Reference: https://www.sdvx.org/charting/guide and https://www.sdvx.org/charting/kshfile
/// </summary>
public sealed record SdvxEffectInfo(int Id, string Category, string Name, string Description, bool ForArc, bool ForBigNote);

public static class SdvxEffectCatalog
{
    public static readonly IReadOnlyList<SdvxEffectInfo> All =
    [
        new(0, "无", "无特殊音效", "使用默认打击音", true, true),
        new(1, "FX 音效", "FX SFX · Impact", "大音符打击使用有力冲击音（SDVX FX-Note 自定义 SFX）", false, true),
        new(2, "FX 音效", "FX SFX · Clap", "拍手式 FX 打击音", false, true),
        new(3, "FX 音效", "FX SFX · Riser", "上扬扫频 FX 音", false, true),
        new(4, "FX 长条滤波", "FX 长条滤波 · LPF", "长条按住期间低通（s_filtertype=lpf）", false, true),
        new(5, "FX 长条滤波", "FX 长条滤波 · HPF", "长条按住期间高通（s_filtertype=hpf）", false, true),
        new(6, "FX 长条滤波", "FX 长条滤波 · BPF", "长条按住期间带通（s_filtertype=bpf）", false, true),
        new(7, "FX 长条滤波", "FX 长条滤波 · PEAK", "长条按住期间峰值滤波（s_filtertype=peak）", false, true),
        new(8, "激光音", "激光音 · Gain Soft", "音弧持续音：随进度变化的柔和低通+增益", true, false),
        new(9, "激光音", "激光音 · Gain Hard", "音弧持续音：随进度变化的高通+增益", true, false),
        new(10, "激光 Slam", "Slam · A", "音弧起点 slam 冲击音 A", true, false),
        new(11, "激光 Slam", "Slam · B", "音弧起点 slam 冲击音 B", true, false),
        new(12, "激光滤波", "激光 PEAK 滤波", "音弧持续音随进度扫频（PEAK filter 380→5200Hz）", true, false),
        new(13, "节奏效果", "卡顿 · Stutter", "激活期间循环重放当前音乐片段（卡顿）；时长内持续，随音弧/长条区间生效", true, true),
        new(14, "节奏效果", "骤停 · Freeze", "激活期间音乐快速淡出至静音（骤停），区间结束后恢复", true, true),
        new(15, "激光音", "激光音 · 随位置扫描", "激光按音弧进度实时改变高通滤波与音量脉冲（随位置变化的激光音）", true, false)
    ];

    public static string Name(int id) =>
        id >= 0 && id < All.Count ? All[id].Name : "无特殊音效";

    public static bool ValidFor(int id, int kind)
    {
        if (id <= 0 || id >= All.Count) return false;
        var info = All[id];
        return kind == 20 ? info.ForArc : kind == 21 ? info.ForBigNote : false;
    }

    public static IReadOnlyList<SdvxEffectInfo> ForKind(int kind) =>
        All.Where(e => kind is 20 or 22 ? e.ForArc : kind == 21 ? e.ForBigNote : e.Id == 0).ToList();
}
