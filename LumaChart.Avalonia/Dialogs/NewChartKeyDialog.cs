using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>New chart game-mode key count picker (1K–20K, BetterMalodyV compatible MC).</summary>
internal sealed class NewChartKeyDialog : PlatformWindow
{
    public NewChartKeyDialog(int defaultKeyCount = 4)
    {
        Title = "新建谱面 · 轨道数";
        Width = 360;
        Height = 190;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#161B1F"));
        var combo = new LumaComboBox
        {
            ItemsSource = Enumerable.Range(1, 20).Select(k => $"{k}K").ToArray(),
            SelectedIndex = Math.Clamp(defaultKeyCount, 1, 20) - 1,
            Width = 150,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAutomationId(combo, "NewChart.KeyCount");
        var ok = new Button { Content = "创建", MinWidth = 90, IsDefault = true };
        AutomationProperties.SetAutomationId(ok, "NewChart.Confirm");
        var cancel = new Button { Content = "取消", MinWidth = 90, IsCancel = true };
        ok.Click += (_, _) => Close(combo.SelectedIndex + 1);
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                new TextBlock
                {
                    Text = "普通 Key 模式支持 1K–20K（BetterMalodyV MC 扩展）。\n请选择新谱面的轨道数：",
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.Parse("#DCE2E6"))
                },
                combo,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok }
                }
            }
        };
    }
}
