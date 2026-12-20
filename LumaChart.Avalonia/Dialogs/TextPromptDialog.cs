using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>Small modal name prompt used by library folder create / rename.</summary>
internal sealed class TextPromptDialog : PlatformWindow
{
    private readonly TextBox input;
    private readonly double uiScale;
    private readonly double fontScale;

    public TextPromptDialog(
        string title,
        string prompt,
        string suggestedText,
        string confirmText,
        double uiScale = 1,
        double fontScale = 1)
    {
        this.uiScale = double.IsFinite(uiScale) ? Math.Clamp(uiScale, .8, 1.7) : 1;
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.7) : 1;
        Title = title;
        Width = 460 * this.uiScale;
        MinWidth = 360 * this.uiScale;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = new SolidColorBrush(Color.Parse("#101315"));
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12 * this.fontScale;
        AutomationProperties.SetAutomationId(this, "Library.FolderPrompt");

        var textBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
        var mutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
        var accentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));

        input = new TextBox
        {
            Text = suggestedText ?? string.Empty,
            PlaceholderText = "文件夹名称",
            Margin = new Thickness(0, 8, 0, 12)
        };
        AutomationProperties.SetAutomationId(input, "Library.FolderPrompt.Input");

        var confirm = new Button
        {
            Content = confirmText,
            MinWidth = 92,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = accentBrush,
            Foreground = new SolidColorBrush(Color.Parse("#102022")),
            Padding = new Thickness(14, 6)
        };
        AutomationProperties.SetAutomationId(confirm, "Library.FolderPrompt.Confirm");
        confirm.Click += (_, _) => Close((string?)input.Text);

        var cancel = new Button
        {
            Content = "取消",
            MinWidth = 80,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(14, 6)
        };
        AutomationProperties.SetAutomationId(cancel, "Library.FolderPrompt.Cancel");
        cancel.Click += (_, _) => Close((string?)null);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, confirm }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = title, FontSize = 17 * this.fontScale, FontWeight = FontWeight.SemiBold, Foreground = textBrush },
                new TextBlock { Text = prompt, FontSize = 11 * this.fontScale, Foreground = mutedBrush, TextWrapping = TextWrapping.Wrap },
                input,
                buttons
            }
        };
        Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
    }
}
