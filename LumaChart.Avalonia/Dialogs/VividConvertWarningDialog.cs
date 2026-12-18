using LumaChart.Avalonia.Infrastructure;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>One-way Key → 4KSP conversion warning.</summary>
internal sealed class VividConvertWarningDialog : WindowsWpf110ChoiceDialog<bool>
{
    internal const string DialogAutomationId = "VividConvert.WarningDialog";
    internal const string MessageAutomationId = "VividConvert.WarningDialog.Message";

    public VividConvertWarningDialog(double uiScale, double fontScale)
        : base(
            "转为 4KSP",
            "转4KSP后不可恢复，请在做出此不可更改的决定前备份你的谱面项目。\n\n" +
            "转换后：\n" +
            "· 当前 4K Key 谱面会改为 4KSP（vivid/stasis）项目；\n" +
            "· 会清除转换前的撤销历史，不能再通过按钮或 Ctrl+Z 退回普通 Key 模式；\n" +
            "· 原有音轨数、Note 与 Timing 保留，可继续编辑并导出 4KSP MCZ。\n\n" +
            "确认已经备份后再继续。",
            WindowsWpf110DialogTone.Warning,
            [
                new(false, "取消", "VividConvert.Cancel", IsCancel: true),
                new(true, "我已备份，继续转换", "VividConvert.Confirm", IsDefault: true)
            ],
            closeResult: false,
            uiScale,
            fontScale,
            automationId: DialogAutomationId,
            messageAutomationId: MessageAutomationId)
    {
    }
}
