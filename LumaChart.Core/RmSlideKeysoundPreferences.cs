namespace LumaChart.Core;

/// <summary>
/// 0.2.9: 全局 RM 折线 Key 音开关（开头 / 折线节点 / 尾部，可多选）。
/// 不是“仅对新放置折线生效”的放置选项：编辑回放、录制混音、试听提示音以及
/// MalodyV 导出（ksh / ksm / kst）都统一读取这里的值，对所有 RM 折线生效——
/// 包括已经放置好的旧折线。由 设置 → 编辑器设置 → 吸附与视图 的三个复选框
/// 读写，持久化在 editor-display-settings.json。
/// </summary>
public static class RmSlideKeysoundPreferences
{
    /// <summary>开头：滑条头拍是否播放 Key 音（导出 ksh）。</summary>
    public static bool Head { get; set; } = true;
    /// <summary>折线节点：每个中间折点拍是否播放 Key 音（导出 ksm）。</summary>
    public static bool Node { get; set; } = true;
    /// <summary>尾部：最后一个折点（终点）拍是否播放 Key 音（导出 kst）。</summary>
    public static bool Tail { get; set; } = true;
}
