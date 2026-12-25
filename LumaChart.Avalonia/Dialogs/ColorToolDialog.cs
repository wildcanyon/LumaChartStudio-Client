using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LumaChart.Application.Editing;
using LumaChart.Core.Vivid;
using LumaChart.Core.Models;
using LumaChart.Avalonia.Controls;
using LumaChart.Avalonia.Rendering;
using LumaChart.Avalonia.Infrastructure;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>
/// Floating, movable colour workbench for Luma 4KSP / 风味4K notes.
/// Everything colour-related lives here:
///  • 基本颜色 / 色号盘 / 自定义颜色 (color ring + hex + saved swatches)
///  • multi-stop gradient editor with per-stop position and opacity
///  • head / tail / overall opacity segments
///  • copy to creation brush, apply to selected notes or every note of the same kind.
/// The in-palette colour selectors have been removed; this window is the single
/// source of truth for note colours.
/// </summary>
internal sealed class ColorToolDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = new SolidColorBrush(Color.Parse("#101315"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));

    private static readonly (string Name, string Hex)[] BasicColors =
    [
        ("黑", "#000000"), ("白", "#FFFFFF"), ("灰", "#808080"), ("浅灰", "#C3C9D1"),
        ("红", "#FF5C68"), ("粉", "#FF8FD0"), ("橙", "#FF9A2E"), ("黄", "#FFD84D"),
        ("黄绿", "#B7E86B"), ("绿", "#67E08A"), ("青绿", "#2ED3B7"), ("青", "#3EC7FF"),
        ("天蓝", "#6BB7FF"), ("蓝", "#4C8DFF"), ("靛", "#6C63FF"), ("紫", "#C49CFF")
    ];

    private static readonly string[] PaletteHexes =
    [
        "#FFE4E1", "#FFC1CC", "#FF8FA3", "#FF5C68", "#E63946", "#B5172B", "#7A0C1D", "#4A0612",
        "#FFF0D9", "#FFD8A8", "#FFB866", "#FF9A2E", "#E07A16", "#B05A0C", "#7A3B05", "#4A2202",
        "#FFF8CC", "#FFF08A", "#FFE24A", "#FFD000", "#D9A900", "#AD8300", "#7A5A00", "#4A3600",
        "#E9F7D0", "#C8ED9B", "#A3DF68", "#7BCF3D", "#57AD22", "#3B8514", "#265C0B", "#143805",
        "#D6F5E2", "#A5E8BF", "#6FD89A", "#37C27A", "#1E9E60", "#117647", "#0A4F30", "#052E1C",
        "#CCF0F5", "#94E1EC", "#5BCFE0", "#22B8D1", "#1492AB", "#0D6E82", "#084A59", "#042A33",
        "#D6E4FF", "#A8C5FF", "#7AA6FF", "#4C8DFF", "#2F6BE0", "#1F4EB0", "#143680", "#0B1F4D",
        "#E8DBFF", "#CDB5FF", "#B18CFF", "#9466F5", "#7446D4", "#5630A6", "#3A1F75", "#201044",
        "#F5E6FF", "#E9C8FF", "#DA9CFF", "#C46BFF", "#A43FE0", "#7D28B0", "#581A80", "#320D4A"
    ];

    private readonly EditorSession session;
    private VividNoteStyle brush;
    private readonly Action<VividNoteStyle> applyCreation;
    private readonly List<string> customColors = [];

    private readonly TextBlock headerTitle = new() { Text = "颜色工具", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = TextBrush };
    private readonly TextBox colorBox = new();
    private readonly TextBox gradientBox = new();
    private readonly TextBox gradientOpacityBox = new();
    private readonly TextBox opacityBox = new();
    private readonly TextBox opacityHeadBox = new();
    private readonly TextBox opacityTailBox = new();
    private readonly CheckBox sameKindBox = new() { Content = "批量应用到所有同类 Note", FontSize = 11 };
    private readonly CheckBox noOutlineBox = new() { Content = "取消轮廓线（默认关）", FontSize = 11, IsChecked = false };
    private bool opacityEdited;
    private bool headOpacityEdited;
    private bool tailOpacityEdited;
    private bool gradientActive;
    private readonly TextBlock infoText = new();
    private readonly TextBlock statusText = new();
    private readonly TextBlock customHintText = new() { Text = "自定义颜色：先点色环或输入色号，再点「加入自定义色」。", Foreground = MutedBrush, FontSize = 10, TextWrapping = TextWrapping.Wrap };
    private readonly VividColorRing colorRing = new() { Height = 132, Width = 176, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border colorRingHost;
    private readonly WrapPanel customSwatchPanel = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel stopsPanel = new() { Orientation = Orientation.Vertical };
    private readonly Border previewSwatch = new() { Height = 34, CornerRadius = new CornerRadius(5), BorderBrush = StrokeBrush, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6) };
    private readonly List<GradientStopEdit> gradientStopEdits = [];
    private readonly List<Button> appliedSwatches = [];

    private bool syncing;

    private sealed class GradientStopEdit
    {
        public string Color = "#FFFFFF";
        /// <summary>Share of the gradient in percent (all stops sum to 100).</summary>
        public double Percent = 100;
        public int Opacity = 100;
        public required TextBox ColorBox;
        public required TextBox PercentBox;
        public required TextBox OpacityBox;
        public required Border Swatch;
        public required int Index;
    }

    internal ColorToolDialog(EditorSession session, VividNoteStyle brush, Action<VividNoteStyle> applyCreation)
    {
        this.session = session;
        this.brush = brush;
        this.applyCreation = applyCreation;
        Title = "颜色工具";
        Width = 760;
        Height = 840;
        MinWidth = 620;
        MinHeight = 560;
        CanResize = true;
        ShowInTaskbar = false;
#if !LUMACHART_SHARED
        Topmost = true;
#endif
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12;
        AutomationProperties.SetAutomationId(this, "ColorTool.Dialog");

        // ---- custom draggable title bar (WindowDecorations.None has no OS title bar) ----
        var titlePanel = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Background = Brushes.Transparent,
            Children =
            {
                headerTitle,
                new TextBlock { Text = "可拖动窗口 · 实时调色", FontSize = 10, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        titlePanel.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                try { BeginMoveDrag(e); } catch { }
            }
        };
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            Children =
            {
                titlePanel,
                MakeHeaderButton("↻ 读取选中", "ColorTool.Refresh", RefreshSelection),
                MakeHeaderButton("✕", "ColorTool.Close", Close)
            }
        };
        Grid.SetColumn(titlePanel, 0);
        Grid.SetColumn(headerGrid.Children[1], 1);
        Grid.SetColumn(headerGrid.Children[2], 2);
        var headerBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#151A1D")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 9, 10, 9),
            Child = headerGrid
        };

        // ---- body (scrollable) ----
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = "选中信息、颜色、渐变与头/尾分段不透明度都在这里修改；原 4KSP 音符编辑中的颜色选择已移入本窗口。",
            Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap
        });

        // Selected info
        var infoCard = new Border
        {
            Background = PanelBrush, BorderBrush = StrokeBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = "选中内容", Foreground = TextBrush, FontWeight = FontWeight.SemiBold },
                    infoText
                }
            }
        };
        infoText.Foreground = TextBrush;
        infoText.FontSize = 11;
        infoText.TextWrapping = TextWrapping.Wrap;
        infoText.MaxHeight = 88;
        AutomationProperties.SetAutomationId(infoText, "ColorTool.SelectionInfo");
        body.Children.Add(infoCard);

        // ---- color swatches: basic / palette / custom ----
        body.Children.Add(SectionTitle("基本颜色"));
        var basicRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, hex) in BasicColors)
            basicRow.Children.Add(MakeSwatchButton(name, hex, "ColorTool.Basic." + NormalizeId(name)));
        body.Children.Add(basicRow);

        body.Children.Add(SectionTitle("色号盘"));
        var paletteRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var hex in PaletteHexes)
            paletteRow.Children.Add(MakeSwatchButton("", hex, "ColorTool.Palette." + hex.TrimStart('#')));
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 104,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = paletteRow
        });

        // Hex input + preview + add custom
        var colorRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        colorRow.Children.Add(new TextBlock { Text = "色号", Foreground = MutedBrush, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        colorBox.PlaceholderText = "#RRGGBB 或 #AARRGGBB";
        colorBox.MinHeight = 32;
        colorBox.FontSize = 12;
        AutomationProperties.SetAutomationId(colorBox, "ColorTool.Color");
        Grid.SetColumn(colorBox, 1);
        colorRow.Children.Add(colorBox);
        var addCustomButton = MakeButton("加入自定义色");
        AutomationProperties.SetAutomationId(addCustomButton, "ColorTool.AddCustom");
        addCustomButton.Click += (_, _) => AddCustomColor(colorBox.Text);
        Grid.SetColumn(addCustomButton, 2);
        colorRow.Children.Add(addCustomButton);
        var previewRingToggle = new ToggleButton { Content = "色环", FontSize = 11, MinHeight = 30, Margin = new Thickness(6, 0, 0, 0) };
        ApplyToggleStyle(previewRingToggle);
        AutomationProperties.SetAutomationId(previewRingToggle, "ColorTool.RingToggle");
        Grid.SetColumn(previewRingToggle, 3);
        colorRow.Children.Add(previewRingToggle);
        body.Children.Add(colorRow);

        colorRingHost = new Border
        {
            Background = PanelBrush, BorderBrush = StrokeBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(6), IsVisible = false,
            Child = colorRing
        };
        AutomationProperties.SetAutomationId(colorRing, "ColorTool.Ring");
        colorRing.ColorPicked += color =>
        {
            colorBox.Text = color;
            UpdatePreviewSwatch();
            if (!syncing) statusText.Text = "已从色环选色：" + color;
        };
        previewRingToggle.IsCheckedChanged += (_, _) => colorRingHost.IsVisible = previewRingToggle.IsChecked == true;
        body.Children.Add(colorRingHost);
        body.Children.Add(previewSwatch);
        previewSwatch.Child = new TextBlock { Text = "颜色预览", Foreground = Brushes.White, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
        colorBox.TextChanged += (_, _) =>
        {
            UpdatePreviewSwatch();
            if (syncing) return;
            // Choosing a plain colour is the "solid colour" mode: drop any
            // gradient that was edited earlier in this session instead of
            // silently carrying stale stops/head-tail opacity into the Apply.
            gradientActive = false;
            if (gradientStopEdits.Count > 0 || !string.IsNullOrWhiteSpace(gradientBox.Text))
            {
                gradientStopEdits.Clear();
                gradientBox.Text = "";
                gradientOpacityBox.Text = "";
                RebuildStopsPanel();
            }
            // Changing only the base colour must not erase the Note's existing
            // head/tail opacity segments.
        };

        body.Children.Add(SectionTitle("自定义颜色（本窗口会话内保存）"));
        body.Children.Add(customHintText);
        body.Children.Add(customSwatchPanel);

        // ---- overall and head/tail opacities ----
        body.Children.Add(SectionTitle("不透明度分段：整体 / 头 / 尾 / 渐变停靠点"));
        var opacityGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto,*") };
        opacityGrid.Children.Add(FieldLabel("整体 %"));
        opacityBox.PlaceholderText = "5-100";
        opacityBox.TextChanged += (_, _) => { if (!syncing) opacityEdited = true; };
        opacityHeadBox.TextChanged += (_, _) => { if (!syncing) headOpacityEdited = true; };
        opacityTailBox.TextChanged += (_, _) => { if (!syncing) tailOpacityEdited = true; };
        AutomationProperties.SetAutomationId(opacityBox, "ColorTool.Opacity");
        Grid.SetColumn(opacityBox, 1);
        opacityGrid.Children.Add(opacityBox);
        opacityGrid.Children.Add(FieldLabel("头部 %"));
        opacityHeadBox.PlaceholderText = "留空=整体";
        AutomationProperties.SetAutomationId(opacityHeadBox, "ColorTool.OpacityHead");
        Grid.SetColumn(opacityHeadBox, 3);
        opacityGrid.Children.Add(opacityHeadBox);
        opacityGrid.Children.Add(FieldLabel("尾部 %"));
        opacityTailBox.PlaceholderText = "留空=整体";
        AutomationProperties.SetAutomationId(opacityTailBox, "ColorTool.OpacityTail");
        Grid.SetColumn(opacityTailBox, 5);
        opacityGrid.Children.Add(opacityTailBox);
        foreach (var child in opacityGrid.Children)
            if (child is TextBox tb) { tb.MinHeight = 30; tb.Margin = new Thickness(4, 4, 10, 4); tb.FontSize = 11; }
            else if (child is TextBlock label) label.Margin = new Thickness(0, 4, 0, 4);
        body.Children.Add(opacityGrid);
        noOutlineBox.Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetAutomationId(noOutlineBox, "ColorTool.NoOutline");
        ToolTip.SetTip(noOutlineBox, "默认关闭：勾选后应用时取消该 Note 的常规外轮廓线（选中时的轮廓线始终保留）。");
        body.Children.Add(noOutlineBox);

        // ---- gradient stops ----
        body.Children.Add(SectionTitle("颜色渐变：色标颜色 / 占比%（总和自动保持100%） / 不透明度%"));
        gradientBox.PlaceholderText = "#FF0000@0,#00FF00@0.5,#0000FF@1";
        gradientBox.MinHeight = 30;
        gradientBox.FontSize = 11;
        AutomationProperties.SetAutomationId(gradientBox, "ColorTool.Gradient");
        gradientBox.TextChanged += (_, _) =>
        {
            if (!syncing && !string.IsNullOrWhiteSpace(gradientBox.Text)) gradientActive = true;
        };
        gradientBox.LostFocus += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(gradientBox.Text)) gradientActive = true;
            ParseGradientIntoEditors(gradientBox.Text);
        };
        var gradientHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        gradientHeader.Children.Add(new TextBlock { Text = "渐变文本（颜色@累计位置 0..1，可直接编辑，失焦后同步到下方分段表）", Foreground = MutedBrush, FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        var addStopButton = MakeButton("＋ 添加色标", true);
        AutomationProperties.SetAutomationId(addStopButton, "ColorTool.AddGradientStop");
        addStopButton.Click += (_, _) => AddGradientStop();
        Grid.SetColumn(addStopButton, 1);
        gradientHeader.Children.Add(addStopButton);
        body.Children.Add(gradientHeader);
        body.Children.Add(gradientBox);
        body.Children.Add(stopsPanel);
        gradientOpacityBox.IsVisible = false;
        AutomationProperties.SetAutomationId(gradientOpacityBox, "ColorTool.GradientOpacity");

        // Buttons
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var copyButton = MakeButton("复制到创建工具", true);
        AutomationProperties.SetAutomationId(copyButton, "ColorTool.CopyToCreation");
        copyButton.Click += (_, _) => CopyToCreation();
        var applyButton = MakeButton("应用到选中 / 批量", true);
        AutomationProperties.SetAutomationId(applyButton, "ColorTool.Apply");
        applyButton.Click += (_, _) => ApplyToNotes();
        var readButton = MakeButton("读取选中");
        AutomationProperties.SetAutomationId(readButton, "ColorTool.ReadSelection");
        readButton.Click += (_, _) => RefreshSelection();
        var clearGradientButton = MakeButton("清除渐变");
        AutomationProperties.SetAutomationId(clearGradientButton, "ColorTool.ClearGradient");
        clearGradientButton.Click += (_, _) =>
        {
            gradientActive = false;
            gradientStopEdits.Clear();
            gradientBox.Text = "";
            gradientOpacityBox.Text = "";
            RebuildStopsPanel();
            ApplyToNotes(clearGradient: true);
        };
        buttons.Children.Add(copyButton);
        buttons.Children.Add(applyButton);
        buttons.Children.Add(readButton);
        buttons.Children.Add(clearGradientButton);
        body.Children.Add(buttons);

        sameKindBox.Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetAutomationId(sameKindBox, "ColorTool.SameKind");
        body.Children.Add(sameKindBox);

        statusText.Foreground = AccentBrush;
        statusText.FontSize = 11;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.Margin = new Thickness(0, 6, 0, 8);
        AutomationProperties.SetAutomationId(statusText, "ColorTool.Status");
        body.Children.Add(statusText);

        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(headerBar);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = root;

        ParseGradientIntoEditors("");
        RefreshSelection();
    }

    // ------------------------------------------------------------------ UI builders
    private static string NormalizeId(string text)
    {
        var chars = text.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray();
        return new string(chars);
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text, Foreground = TextBrush, FontWeight = FontWeight.SemiBold, FontSize = 12,
        Margin = new Thickness(0, 6, 0, 0)
    };

    private static TextBlock FieldLabel(string text) => new()
    {
        Text = text, Foreground = MutedBrush, FontSize = 10, VerticalAlignment = VerticalAlignment.Center
    };

    private static Control Field(string label, Control input) => new StackPanel
    {
        Spacing = 3,
        Children = { new TextBlock { Text = label, Foreground = MutedBrush, FontSize = 10 }, input }
    };

    private static Button MakeHeaderButton(string text, string automationId, Action onClick)
    {
        var button = new Button
        {
            Content = text, FontSize = 11, MinHeight = 28, Padding = new Thickness(9, 4),
            Margin = new Thickness(6, 0, 0, 0), Background = new SolidColorBrush(Color.Parse("#22282D")),
            Foreground = new SolidColorBrush(Color.Parse("#E3E8E9")), BorderBrush = new SolidColorBrush(Color.Parse("#3B474D")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5)
        };
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) => onClick();
        return button;
    }

    private Button MakeSwatchButton(string name, string hex, string automationId, bool custom = false)
    {
        var color = ParseColor(hex) ?? Color.Parse("#FFFFFF");
        var button = new Button
        {
            Width = custom ? 34 : 30, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 4),
            Background = new SolidColorBrush(color), BorderBrush = new SolidColorBrush(Color.Parse("#5B666B")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Content = string.IsNullOrEmpty(name) ? null : new TextBlock
            {
                Text = name, FontSize = 9, Foreground = color.R > 180 && color.G > 180 && color.B > 180 ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(button, $"{name} {hex}".Trim());
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) => PickColor(hex);
        appliedSwatches.Add(button);
        return button;
    }

    private void ApplyToggleStyle(ToggleButton toggle)
    {
        toggle.Background = new SolidColorBrush(Color.Parse("#22282D"));
        toggle.Foreground = TextBrush;
        toggle.BorderBrush = StrokeBrush;
        toggle.BorderThickness = new Thickness(1);
        toggle.CornerRadius = new CornerRadius(5);
        toggle.Padding = new Thickness(10, 4);
    }

    private static Button MakeButton(string text, bool accent = false) => new()
    {
        Content = text,
        FontSize = 11,
        MinHeight = 30,
        Padding = new Thickness(10, 5),
        Margin = new Thickness(0, 0, 6, 6),
        Background = accent ? AccentBrush : new SolidColorBrush(Color.Parse("#22282D")),
        Foreground = accent ? new SolidColorBrush(Color.Parse("#101315")) : TextBrush,
        BorderBrush = accent ? AccentBrush : StrokeBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5)
    };

    private static Color? ParseColor(string? text) => VividNoteVisuals.ParseColor(text ?? "");

    // ------------------------------------------------------------------ color selection
    private void PickColor(string hex, bool updateGradientStop = false)
    {
        var normalized = VividNoteStyle.NormalizeColor(hex) ?? hex;
        colorBox.Text = normalized;
        UpdatePreviewSwatch();
        if (!syncing) statusText.Text = "已选择颜色 " + normalized + "，点击「应用到选中 / 批量」或「复制到创建工具」。";
    }

    private void UpdatePreviewSwatch()
    {
        var color = ParseColor(colorBox.Text) ?? Color.Parse("#1B2226");
        previewSwatch.Background = new SolidColorBrush(color);
        if (previewSwatch.Child is TextBlock label)
            label.Text = (VividNoteStyle.NormalizeColor(colorBox.Text) ?? "无效色号") + "  预览";
    }

    private void AddCustomColor(string? hex)
    {
        var normalized = VividNoteStyle.NormalizeColor(hex);
        if (normalized == null)
        {
            statusText.Text = "色号格式无效：请输入 #RGB / #RRGGBB / #AARRGGBB。";
            return;
        }
        if (!customColors.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            customColors.Add(normalized);
            customSwatchPanel.Children.Add(MakeSwatchButton("", normalized, "ColorTool.Custom." + normalized.TrimStart('#'), custom: true));
        }
        colorBox.Text = normalized;
        statusText.Text = "已加入自定义颜色 " + normalized + "。";
    }

    // ------------------------------------------------------------------ gradient stop editors
    private GradientStopEdit CreateStopEdit(string color, double percent, int opacity)
    {
        var stop = new GradientStopEdit
        {
            Color = color,
            Percent = percent,
            Opacity = opacity,
            Swatch = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(ParseColor(color) ?? Colors.White), BorderBrush = StrokeBrush, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center },
            ColorBox = new TextBox { Width = 100, FontSize = 11, MinHeight = 28, Text = color },
            PercentBox = new TextBox { Width = 58, FontSize = 11, MinHeight = 28, Text = percent.ToString("0.##", CultureInfo.InvariantCulture) },
            OpacityBox = new TextBox { Width = 54, FontSize = 11, MinHeight = 28, Text = opacity.ToString(CultureInfo.InvariantCulture) },
            Index = 0
        };
        stop.ColorBox.TextChanged += (_, _) =>
        {
            var normalized = VividNoteStyle.NormalizeColor(stop.ColorBox.Text);
            stop.Swatch.Background = new SolidColorBrush(ParseColor(normalized ?? "") ?? Color.Parse("#1B2226"));
            if (normalized != null) stop.Color = normalized;
            RebuildGradientTextFromEditors();
        };
        stop.PercentBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(stop.PercentBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) && double.IsFinite(percent))
            {
                // Changing one stop's share recalculates every other stop proportionally
                // so the percentages always total exactly 100%.
                RenormalizeShares(stop, percent);
                RefreshStopPercentTexts();
            }
            else stop.PercentBox.Text = stop.Percent.ToString("0.##", CultureInfo.InvariantCulture);
            RebuildGradientTextFromEditors();
        };
        stop.OpacityBox.LostFocus += (_, _) =>
        {
            if (int.TryParse(stop.OpacityBox.Text, out var opacity))
            {
                stop.Opacity = Math.Clamp(opacity, 0, 100);
                stop.OpacityBox.Text = stop.Opacity.ToString(CultureInfo.InvariantCulture);
            }
            RebuildGradientTextFromEditors();
        };
        return stop;
    }

    private static string InterpolateHex(string a, string b, double t)
    {
        var ca = ParseColor(a) ?? Colors.White;
        var cb = ParseColor(b) ?? Colors.White;
        t = Math.Clamp(t, 0, 1);
        byte Mix(byte x, byte y) => (byte)Math.Clamp((int)Math.Round(x + (y - x) * t), 0, 255);
        return $"#{Mix(ca.R, cb.R):X2}{Mix(ca.G, cb.G):X2}{Mix(ca.B, cb.B):X2}";
    }

    private void AddGradientStop()
    {
        gradientActive = true;
        // New stop color: the current colour box colour when valid; otherwise an
        // interpolated mid-colour from the existing stops (never stuck on white).
        var picked = VividNoteStyle.NormalizeColor(colorBox.Text);
        string newColor;
        if (gradientStopEdits.Count == 0)
            newColor = picked ?? "#4C8DFF";
        else
        {
            // Never add a duplicate of the last stop (and never default to plain
            // white): if the picked colour equals the last stop, blend that stop
            // toward its RGB complement so the new stop is visibly distinct.
            var last = gradientStopEdits[^1].Color;
            if (picked != null && !string.Equals(picked, last, StringComparison.OrdinalIgnoreCase))
                newColor = picked;
            else
            {
                var c = ParseColor(last) ?? Color.Parse("#4C8DFF");
                var complement = $"#{255 - c.R:X2}{255 - c.G:X2}{255 - c.B:X2}";
                newColor = InterpolateHex(last, complement, 0.45);
                if (string.Equals(newColor, last, StringComparison.OrdinalIgnoreCase)) newColor = "#FFFFFF";
            }
        }
        var stop = CreateStopEdit(newColor, 0, 100);
        gradientStopEdits.Add(stop);
        DistributeSharesEqually();
        RebuildStopsPanel();
        RefreshStopPercentTexts();
        RebuildGradientText();
        statusText.Text = $"已添加色标 {gradientStopEdits.Count}（{newColor}），占比自动平均为 {stop.Percent:0.##}%，总和 100%。";
    }

    private void DistributeSharesEqually()
    {
        var n = gradientStopEdits.Count;
        if (n == 0) return;
        var each = Math.Floor(10000.0 / n) / 100.0;
        var assigned = 0.0;
        for (var i = 0; i < n; i++)
        {
            gradientStopEdits[i].Percent = i == n - 1 ? Math.Round(100 - assigned, 2) : each;
            assigned += gradientStopEdits[i].Percent;
        }
    }

    private void RenormalizeShares(GradientStopEdit changed, double requestedPercent)
    {
        var n = gradientStopEdits.Count;
        if (n == 0) return;
        if (n == 1) { changed.Percent = 100; return; }
        requestedPercent = Math.Clamp(Math.Round(requestedPercent, 2), 0, 100);
        var others = gradientStopEdits.Where(s => !ReferenceEquals(s, changed)).ToList();
        changed.Percent = requestedPercent;
        if (others.Count == 1)
        {
            others[0].Percent = Math.Round(100.0 - requestedPercent, 2);
            return;
        }
        var newRemaining = 100.0 - requestedPercent;
        var oldOthersSum = others.Sum(s => s.Percent);
        double totalAssigned = requestedPercent;
        for (var i = 0; i < others.Count; i++)
        {
            var share = oldOthersSum > 1e-6
                ? others[i].Percent / oldOthersSum * newRemaining
                : newRemaining / others.Count;
            others[i].Percent = i == others.Count - 1
                ? Math.Round(100.0 - totalAssigned, 2)
                : Math.Round(share, 2);
            totalAssigned += others[i].Percent;
        }
        // Guard against rounding drift and accidental zero totals.
        var drift = Math.Round(100.0 - gradientStopEdits.Sum(s => s.Percent), 2);
        if (Math.Abs(drift) > 1e-6) others[^1].Percent = Math.Round(others[^1].Percent + drift, 2);
        if (others.All(s => s.Percent <= 0) && newRemaining > 0.001)
        {
            others[0].Percent = Math.Round(newRemaining, 2);
            if (others.Count == 1) others[0].Percent = Math.Round(100.0 - requestedPercent, 2);
        }
    }

    private void RefreshStopPercentTexts()
    {
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            foreach (var stop in gradientStopEdits)
                stop.PercentBox.Text = stop.Percent.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally { syncing = wasSyncing; }
    }

    private void RebuildStopsPanel()
    {
        stopsPanel.Children.Clear();
        for (var i = 0; i < gradientStopEdits.Count; i++)
        {
            var stop = gradientStopEdits[i];
            stop.Index = i;
            // Avalonia's Children.Clear() leaves nested controls' visual parents in
            // place; detach every reused control before adding it to the rebuilt row.
            foreach (var reused in new Control[] { stop.Swatch, stop.ColorBox, stop.PercentBox, stop.OpacityBox })
                if (reused.Parent is Panel oldParent) oldParent.Children.Remove(reused);
            var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = $"色标 {i + 1}", FontSize = 10, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, Width = 46 });
            row.Children.Add(stop.Swatch);
            row.Children.Add(new TextBlock { Text = "颜色", FontSize = 10, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 3, 0) });
            AutomationProperties.SetAutomationId(stop.ColorBox, $"ColorTool.Stop.{i}.Color");
            row.Children.Add(stop.ColorBox);
            row.Children.Add(new TextBlock { Text = "占比%", FontSize = 10, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 3, 0) });
            AutomationProperties.SetAutomationId(stop.PercentBox, $"ColorTool.Stop.{i}.Position");
            row.Children.Add(stop.PercentBox);
            row.Children.Add(new TextBlock { Text = "不透明%", FontSize = 10, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 3, 0) });
            AutomationProperties.SetAutomationId(stop.OpacityBox, $"ColorTool.Stop.{i}.Opacity");
            row.Children.Add(stop.OpacityBox);
            var capturedIndex = i;
            var remove = new Button { Content = "✕", FontSize = 10, Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(7, 0, 0, 0), Background = new SolidColorBrush(Color.Parse("#22282D")), Foreground = TextBrush, BorderBrush = StrokeBrush, BorderThickness = new Thickness(1) };
            AutomationProperties.SetAutomationId(remove, $"ColorTool.Stop.{i}.Remove");
            remove.Click += (_, _) =>
            {
                if (capturedIndex < 0 || capturedIndex >= gradientStopEdits.Count) return;
                gradientStopEdits.RemoveAt(capturedIndex);
                DistributeSharesEqually();
                RebuildStopsPanel();
                RefreshStopPercentTexts();
                RebuildGradientTextFromEditors();
                statusText.Text = gradientStopEdits.Count == 0
                    ? "已清除全部色标。"
                    : $"已删除色标，其余 {gradientStopEdits.Count} 个色标占比自动重算，总和 100%。";
            };
            row.Children.Add(remove);
            stopsPanel.Children.Add(row);
        }
        if (gradientStopEdits.Count == 0)
            stopsPanel.Children.Add(new TextBlock { Text = "暂无渐变：点「＋ 添加色标」建立色标（使用当前色号或自动插值色），或直接输入渐变文本。", FontSize = 10, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap });
    }

    private void ParseGradientIntoEditors(string? text)
    {
        if (syncing) return;
        var tokens = (text ?? "").Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var opacities = (gradientOpacityBox.Text ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        gradientStopEdits.Clear();
        var positions = new List<double>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var fields = tokens[i].Split('@', StringSplitOptions.TrimEntries);
            var color = VividNoteStyle.NormalizeColor(fields[0]);
            if (color == null) { positions.Add(double.NaN); continue; }
            var position = double.NaN;
            if (fields.Length > 1 && double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
                position = Math.Clamp(parsed, 0, 1);
            var opacity = 100;
            if (i < opacities.Length && int.TryParse(opacities[i], out var parsedOpacity)) opacity = Math.Clamp(parsedOpacity, 0, 100);
            gradientStopEdits.Add(CreateStopEdit(color, 0, opacity));
            positions.Add(position);
        }
        gradientActive = !string.IsNullOrWhiteSpace(text);
        var n = gradientStopEdits.Count;
        if (n > 0)
        {
            // Legacy/old gradient text may use duplicate positions (e.g. the
            // generated "#A@1,#B@1") or standard absolute stops starting at 0.
            // Both would invert the order or make stops invisible; fall back to
            // equal cumulative positions (0.5, 1 for two stops) in those cases.
            var needEqual = double.IsNaN(positions[0]) || positions[0] <= 0.001;
            for (var i = 1; i < n && !needEqual; i++)
            {
                if (double.IsNaN(positions[i]) || positions[i] <= positions[i - 1] + 1e-5)
                    needEqual = true;
            }
            if (!needEqual && Math.Abs(positions[n - 1] - 1.0) > 0.001) needEqual = true;
            if (needEqual)
                for (var i = 0; i < n; i++) positions[i] = (i + 1) / (double)n;
            // Share of stop i is (its own cumulative end position - previous end).
            // The old code used positions[i+1], which shifted every colour band by
            // one stop and put stop 1 at the end / stop 2 at the front.
            double previous = 0;
            for (var i = 0; i < n; i++)
            {
                var next = i == n - 1 ? 1.0 : Math.Clamp(positions[i], previous, 1.0);
                gradientStopEdits[i].Percent = Math.Round((next - previous) * 100.0, 2);
                previous = next;
            }
            var sum = gradientStopEdits.Sum(s => s.Percent);
            if (sum <= 1e-6) DistributeSharesEqually();
            else if (Math.Abs(sum - 100) > 0.011)
            {
                var factor = 100.0 / sum;
                foreach (var stop in gradientStopEdits) stop.Percent = Math.Round(stop.Percent * factor, 2);
                var drift = Math.Round(100 - gradientStopEdits.Sum(s => s.Percent), 2);
                gradientStopEdits[^1].Percent = Math.Round(gradientStopEdits[^1].Percent + drift, 2);
            }
        }
        RefreshStopPercentTexts();
        RebuildStopsPanel();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var normalized = BuildGradientText();
            if (!string.Equals(normalized, text, StringComparison.Ordinal))
            {
                var wasSyncing = syncing;
                syncing = true;
                try { gradientBox.Text = normalized; }
                finally { syncing = wasSyncing; }
            }
        }
    }

    private string BuildGradientText()
    {
        if (gradientStopEdits.Count == 0) return "";
        var total = gradientStopEdits.Sum(s => Math.Max(0, s.Percent));
        if (Math.Abs(total - 100.0) > 0.011)
        {
            if (total <= 1e-6) DistributeSharesEqually();
            else
            {
                var factor = 100.0 / total;
                foreach (var s in gradientStopEdits) s.Percent = Math.Round(s.Percent * factor, 2);
                var driftFix = Math.Round(100.0 - gradientStopEdits.Sum(s => s.Percent), 2);
                gradientStopEdits[^1].Percent = Math.Round(gradientStopEdits[^1].Percent + driftFix, 2);
            }
            RefreshStopPercentTexts();
        }
        total = gradientStopEdits.Sum(s => Math.Max(0, s.Percent));
        var running = 0.0;
        var parts = new List<string>(gradientStopEdits.Count);
        for (var i = 0; i < gradientStopEdits.Count; i++)
        {
            var stop = gradientStopEdits[i];
            running += Math.Max(0, stop.Percent);
            var pos = i == gradientStopEdits.Count - 1 ? 1.0 : Math.Clamp(running / total, 0, 1);
            parts.Add($"{stop.Color}@{pos.ToString("0.####", CultureInfo.InvariantCulture)}");
        }
        return string.Join(",", parts);
    }

    private void RebuildGradientTextFromEditors()
    {
        if (syncing) return;
        // Keep the visible percentage inputs in sync with any auto-recalculation
        // (adding/removing stops, editing a share, or normalizing non-100 totals).
        RefreshStopPercentTexts();
        var total = gradientStopEdits.Sum(s => s.Percent);
        if (gradientStopEdits.Count > 0 && Math.Abs(total - 100.0) > 0.011)
        {
            if (total <= 1e-6) DistributeSharesEqually();
            else RenormalizeShares(gradientStopEdits[^1], gradientStopEdits[^1].Percent);
        }
        RefreshStopPercentTexts();
        RebuildGradientText();
    }

    private void RebuildGradientText()
    {
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            gradientBox.Text = BuildGradientText();
            gradientOpacityBox.Text = string.Join(",", gradientStopEdits.Select(stop => stop.Opacity.ToString(CultureInfo.InvariantCulture)));
        }
        finally { syncing = wasSyncing; }
    }

    // ------------------------------------------------------------------ selection <-> editor
    private List<ChartNote> SelectedNotes()
    {
        var ids = session.Selection.ToHashSet();
        return session.Document.Notes.Where(n => ids.Contains(n.Id) && !n.IsDraft).ToList();
    }

    internal void RefreshSelection()
    {
        var notes = SelectedNotes();
        if (notes.Count == 0)
        {
            infoText.Text = "当前没有选中 Note。";
            statusText.Text = "请先在时间轴选择 Note；本窗口可拖动并保持打开。";
            return;
        }
        var first = notes[0];
        opacityEdited = false;
        headOpacityEdited = first.VividOpacityHead >= 0;
        tailOpacityEdited = first.VividOpacityTail >= 0;
        gradientActive = !string.IsNullOrWhiteSpace(first.VividGradient);
        syncing = true;
        try
        {
            colorBox.Text = first.VividColor ?? "";
            gradientBox.Text = first.VividGradient ?? "";
            gradientOpacityBox.Text = first.VividGradientOpacities ?? "";
            opacityBox.Text = Math.Clamp(first.VividOpacity, 5, 100).ToString(CultureInfo.InvariantCulture);
            opacityHeadBox.Text = first.VividOpacityHead >= 0 ? Math.Clamp(first.VividOpacityHead, 0, 100).ToString(CultureInfo.InvariantCulture) : "";
            opacityTailBox.Text = first.VividOpacityTail >= 0 ? Math.Clamp(first.VividOpacityTail, 0, 100).ToString(CultureInfo.InvariantCulture) : "";
            noOutlineBox.IsChecked = first.VividNoOutline;
            UpdatePreviewSwatch();
        }
        finally { syncing = false; }
        // Populate per-stop editors after the syncing guard is released.
        ParseGradientIntoEditors(gradientBox.Text);
        var lines = notes.Take(24).Select((n, i) =>
            $"{i + 1:00} 类型{n.VividType ?? 0} 颜色={(string.IsNullOrWhiteSpace(n.VividColor) ? "默认" : n.VividColor)} 渐变={(string.IsNullOrWhiteSpace(n.VividGradient) ? "无" : n.VividGradient)} 不透明度={n.VividOpacity}%（头={(n.VividOpacityHead >= 0 ? n.VividOpacityHead + "%" : "继承")} 尾={(n.VividOpacityTail >= 0 ? n.VividOpacityTail + "%" : "继承")}）");
        infoText.Text = $"已选 {notes.Count} 个 Note\n" + string.Join("\n", lines) +
                        (notes.Count > 24 ? $"\n… 还有 {notes.Count - 24} 个" : "");
        statusText.Text = "可拖动窗口；修改后点「应用到选中 / 批量」或「复制到创建工具」。";
    }

    private void CopyToCreation()
    {
        var style = brush with
        {
            Color = string.IsNullOrWhiteSpace(colorBox.Text) ? brush.Color : VividNoteStyle.NormalizeColor(colorBox.Text) ?? brush.Color,
            Opacity = int.TryParse(opacityBox.Text, out var op) ? Math.Clamp(op, 5, 100) : brush.Opacity,
            NoOutline = noOutlineBox.IsChecked == true
        };
        brush = style;
        applyCreation(style);
        statusText.Text = "已把颜色 " + (style.Color ?? "默认") + "、不透明度 " + style.Opacity + "%" +
                          (style.NoOutline ? "（取消轮廓线）" : "") + " 复制到创建工具。";
    }

    private void ApplyToNotes(bool clearGradient = false)
    {
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            statusText.Text = "当前谱面没有编辑 Note 的权限。";
            return;
        }
        var selected = SelectedNotes();
        if (selected.Count == 0)
        {
            statusText.Text = "当前没有选中 Note。";
            return;
        }
        var color = string.IsNullOrWhiteSpace(colorBox.Text) ? null : VividNoteStyle.NormalizeColor(colorBox.Text) ?? colorBox.Text!.Trim();
        if (!clearGradient && gradientStopEdits.Count > 0 && (gradientBox.Text ?? "").Trim() != BuildGradientText())
            ParseGradientIntoEditors(gradientBox.Text);
        var useGradient = !clearGradient && gradientActive;
        var gradient = useGradient ? BuildGradientText() : "";
        var gradientOpacities = !useGradient ? "" : string.Join(",",
            gradientStopEdits.Select(stop => stop.Opacity.ToString(CultureInfo.InvariantCulture)));
        var cancelOutline = clearGradient ? noOutlineBox.IsChecked == true : noOutlineBox.IsChecked == true;
        if (!int.TryParse(opacityBox.Text, out var opacity)) opacity = selected[0].VividOpacity;
        opacity = Math.Clamp(opacity, 5, 100);
        int? headOpacity = int.TryParse(opacityHeadBox.Text, out var h) ? Math.Clamp(h, 0, 100) : null;
        int? tailOpacity = int.TryParse(opacityTailBox.Text, out var t) ? Math.Clamp(t, 0, 100) : null;
        var allSameKind = sameKindBox.IsChecked == true;
        var kinds = selected.Select(n => n.VividType ?? 0).ToHashSet();
        var selectedIds = selected.Select(n => n.Id).ToHashSet();
        var changed = 0;
        session.Mutate(document =>
        {
            foreach (var note in document.Notes)
            {
                if (!selectedIds.Contains(note.Id) && !(allSameKind && kinds.Contains(note.VividType ?? 0))) continue;
                if (note.IsDraft) continue;
                if (color != null) note.VividColor = color;
                note.VividGradient = gradient;
                note.VividGradientOpacities = gradientOpacities;
                note.VividOpacity = opacity;
                // Setting a colour must not change the Note's existing effective
                // opacity: preserve the explicit flag unless the user edited the
                // opacity box in this session or chose a non-default value.
                if (opacityEdited || opacity != 50) note.VividOpacityExplicit = true;
                note.VividOpacityHead = headOpacityEdited ? headOpacity ?? -1 : -1;
                note.VividOpacityTail = tailOpacityEdited ? tailOpacity ?? -1 : -1;
                note.VividNoOutline = cancelOutline;
                changed++;
            }
        });
        var shareSummary = clearGradient || gradientStopEdits.Count == 0
            ? ""
            : "，色标占比 " + string.Join("/", gradientStopEdits.Select(s => $"{s.Percent:0.##}%"));
        statusText.Text = $"已更新 {changed} 个 Note：颜色={color ?? "保持"}，渐变={(string.IsNullOrWhiteSpace(gradient) ? "无" : gradient)}{shareSummary}，整体不透明度={opacity}%，头={(headOpacity?.ToString() ?? "继承")}，尾={(tailOpacity?.ToString() ?? "继承")}，取消轮廓线={(cancelOutline ? "开" : "关")}。";
        RefreshSelection();
    }
}
