using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>In-editor 4KSP note picker with 可用/更多 note tabs, color grid, eyedropper and extra note kinds.</summary>
public sealed partial class VividNotePalette : UserControl
{
    private static readonly (string Label, int Width, bool Strict, bool Mine, bool Hold, int Kind, string? Color)[] UsablePresets =
    [
        ("单键", 1, false, false, false, 0, null),
        ("严判单键", 1, true, false, false, 0, null),
        ("地雷单键", 1, false, true, false, 0, null),
        ("普通长条", 1, false, false, true, 2, null),
        ("两轨 bumper", 2, false, false, false, 1, null),
        ("严判两轨 bumper", 2, true, false, false, 1, null),
        ("地雷两轨 bumper", 2, false, true, false, 1, null)
    ];

    private static readonly (string Label, string? Color, string Id)[] PresetColors =
    [
        ("默认", null, "Default"),
        ("粉", "#FFB3CE", "Pink"),
        ("绿", "#9BE8B5", "Green"),
        ("橙", "#FFC07A", "Orange"),
        ("灰", "#C3C9D1", "Gray"),
        ("蓝", "#9FC0FF", "Blue"),
        ("红", "#FF9AA4", "Red")
    ];

    private static readonly string[] VividCurveNames = ["B", "S", "Si", "So", "SiSi", "SoSi", "SoSo"];
    private readonly List<Button> usableButtons = [];
    private readonly Dictionary<int, Button> kindButtons = [];
    private readonly Button[] widthButtons = new Button[4];
    private readonly CheckBox strictBox;
    private readonly CheckBox mineBox;
    private readonly Button[] colorButtons = [];
    private readonly TextBox customColorBox;
    private readonly VividColorRing colorRing;
    private readonly StackPanel flagsRow;
    private readonly StackPanel colorRow;
    private readonly StackPanel singleOptionRow;
    private readonly StackPanel backgroundPanel;
    private readonly StackPanel flickPanel;
    private readonly CheckBox sideColorBox;
    private readonly CheckBox dragHoldBox;
    private readonly CheckBox playSoundBox;
    private readonly Button[] opacityButtons = new Button[6];
    private readonly Button[] directionButtons = new Button[4];
    private readonly CheckBox exLabelBox;
    private readonly CheckBox flickGlobalBox;
    private readonly Slider bgCenterSlider;
    private readonly Slider bgWidthSlider;
    private readonly Button bgCurveButton;
    private readonly CheckBox bgFreeBox;
    private readonly CheckBox bgFreePlacementBox;
    private readonly TextBlock bgNodeInfo;
    private readonly Button[] bgNodeButtons = new Button[2];
    private readonly StackPanel bgPresetRow;
    private readonly List<(string Name, double Sx, double Ex, double Sw, double Ew, int Before, int After)> savedShapes = [];
    private readonly StackPanel exPanel;
    private readonly VividNotePreview preview;
    private readonly TextBlock summary;
    private readonly Button convertButton;
    private readonly StackPanel usablePanel;
    private readonly StackPanel morePanel;
    private readonly Button usableTabButton;
    private readonly Button moreTabButton;
    private DispatcherTimer? eyedropperTimer;
    private bool eyedropperReady;
    private bool eyedropperPickedDown;
    private VividNoteStyle style;
    // Per-note-kind remembered option state. VividNoteStyle.Normalized() clears
    // switches that do not apply to the current kind (left/right color, drag
    // hold, flick direction/global color, EX label, background options...);
    // without this memory, switching to another kind and back lost them.
    private readonly Dictionary<int, VividNoteStyle> kindMemory = new();
    private bool moreTab;
    private bool syncing;

    public event Action<VividNoteStyle, bool>? StyleRequested;
    public event Action<double, double, double, double, int, int>? BackgroundShapePresetRequested;

    public VividNoteStyle SelectedStyle => style.Normalized();

    public VividNotePalette(VividNoteStyle initial)
    {
        style = initial.Normalized();

        usableTabButton = MakeTabButton("可用note", "VividNotePicker.Tab.Usable");
        moreTabButton = MakeTabButton("更多note", "VividNotePicker.Tab.More");
        usableTabButton.Click += (_, _) => { moreTab = false; RefreshTabs(); };
        moreTabButton.Click += (_, _) => { moreTab = true; RefreshTabs(); };
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { usableTabButton, moreTabButton }
        };

        // ---------- 可用note ----------
        usablePanel = new StackPanel { Spacing = 6 };
        usablePanel.Children.Add(new TextBlock
        {
            Text = "MalodyV 原生可用：普通单键 / 严判 / 地雷、普通长条、两轨 bumper / 严判 / 地雷。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var usableWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < UsablePresets.Length; i++)
        {
            var preset = UsablePresets[i];
            var button = MakeChoiceButton(preset.Label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Usable.{i}");
            var captured = preset;
            button.Click += (_, _) =>
            {
                moreTab = false;
                RefreshTabs();
                style = new VividNoteStyle(captured.Width, captured.Strict, captured.Mine, captured.Hold)
                {
                    Kind = captured.Kind,
                    Color = captured.Color
                }.Normalized();
                NormalizeState();
                NotifyChanged();
            };
            usableButtons.Add(button);
            usableWrap.Children.Add(button);
        }
        usablePanel.Children.Add(usableWrap);

        // ---------- 更多note ----------
        morePanel = new StackPanel { Spacing = 6, IsVisible = false };
        morePanel.Children.Add(new TextBlock
        {
            Text = "Luma 专属样式（导出时按规则转化为 MalodyV 可用音符）",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"))
        });
        var kindRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (kind, label, id) in new[]
                 {
                     (0, "单键", "Single"),
                     (2, "长条", "Hold"),
                     (1, "bumper", "Bumper"),
                     (11, "长条bumper", "LongBumper"),
                     (12, "单键bumper", "SingleBumper"),
                     (13, "flick划键", "Flick"),
                     (9, "EX发光键", "Ex"),
                     (10, "背景装饰", "Background")
                 })
        {
            var button = MakeChoiceButton(label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Kind.{id}");
            ToolTip.SetTip(button, kind switch
            {
                2 => "长条 / Hold（可跨 1–4 轨）",
                1 => "bumper（2/3/4 轨）",
                11 => "长条bumper：垂直扩展 bumper，期间需要连打；导出为普通长条",
                12 => "单键bumper：只占 1 轨的 bumper；导出为普通单键",
                13 => "flick 划键：可选择 ← → ↑ ↓ 方向与跨度；导出为普通单键",
                9 => "EX 发光键：默认亮橙色，可换色；导出为严判 bumper",
                10 => "背景装饰：长条式半透明虚化层，可拼贴、不参与重叠；导出删除",
                _ => "单键芯片（可跨 1–4 轨）"
            });
            var capturedKind = kind;
            button.Click += (_, _) => SelectKind(capturedKind);
            kindButtons[kind] = button;
            kindRow.Children.Add(button);
        }
        morePanel.Children.Add(kindRow);

        var widthRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*") };
        widthRow.Children.Add(new TextBlock
        {
            Text = "note宽",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        for (var i = 0; i < 4; i++)
        {
            var width = i + 1;
            var button = new Button
            {
                Content = width.ToString(),
                FontSize = 13,
                Height = 28,
                Margin = new Thickness(2, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ApplyButtonBase(button);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Width.{width}");
            var capturedWidth = width;
            button.Click += (_, _) => SetWidth(capturedWidth);
            widthButtons[i] = button;
            Grid.SetColumn(button, i + 1);
            widthRow.Children.Add(button);
        }
        morePanel.Children.Add(widthRow);

        strictBox = new CheckBox { Content = "S 严判", FontSize = 12 };
        mineBox = new CheckBox { Content = "B 地雷", FontSize = 12 };
        AutomationProperties.SetAutomationId(strictBox, "VividNotePicker.Strict");
        AutomationProperties.SetAutomationId(mineBox, "VividNotePicker.Mine");
        strictBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = strictBox.IsChecked == true
                ? style with { Strict = true, Mine = false }
                : style with { Strict = false };
            NormalizeState();
            NotifyChanged();
        };
        mineBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = mineBox.IsChecked == true
                ? style with { Strict = false, Mine = true }
                : style with { Mine = false };
            NormalizeState();
            NotifyChanged();
        };
        flagsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "标记", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#8D989F")), VerticalAlignment = VerticalAlignment.Center },
                strictBox, mineBox
            }
        };
        morePanel.Children.Add(flagsRow);

        // Color presets + custom hex + color grid + eyedropper.
        colorRow = new StackPanel { Spacing = 4 };
        colorRow.Children.Add(new TextBlock
        {
            Text = "颜色（单键 / 长条 / bumper / 地雷 / EX / 背景；也可在色盘或屏幕吸色）",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"))
        });
        var colorWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < PresetColors.Length; i++)
        {
            var preset = PresetColors[i];
            var button = MakeChoiceButton(preset.Label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Color.{preset.Id}");
            var capturedColor = preset.Color;
            button.Click += (_, _) =>
            {
                style = style with { Color = capturedColor };
                NormalizeState();
                NotifyChanged();
            };
            colorButtons = colorButtons.Append(button).ToArray();
            colorWrap.Children.Add(button);
        }
        colorRow.Children.Add(colorWrap);
        customColorBox = new TextBox
        {
            PlaceholderText = "#RRGGBB 或 #AARRGGBB",
            FontSize = 11,
            Width = 140,
            Height = 26
        };
        AutomationProperties.SetAutomationId(customColorBox, "VividNotePicker.Color.Custom");
        var applyColor = new Button { Content = "设色", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(applyColor);
        applyColor.Click += (_, _) => ApplyCustomColor();
        var eyedropper = new Button { Content = "吸色", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(eyedropper);
        AutomationProperties.SetAutomationId(eyedropper, "VividNotePicker.Color.Eyedropper");
        ToolTip.SetTip(eyedropper, "吸色笔：点击后，再点击屏幕任意位置拾取颜色");
        eyedropper.Click += (_, _) => StartEyedropper();
        var customRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { customColorBox, applyColor, eyedropper }
        };
        colorRow.Children.Add(customRow);
        colorRing = new VividColorRing { Height = 128, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(colorRing, "VividNotePicker.Color.Ring");
        ToolTip.SetTip(colorRing, "颜色环带：点击外环选色相，点击内方块选饱和度/亮度");
        colorRing.ColorPicked += color =>
        {
            style = style with { Color = color };
            NormalizeState();
            NotifyChanged();
        };
        var colorRingToggle = MakeChoiceButton("配色盘 ▾", 11);
        AutomationProperties.SetAutomationId(colorRingToggle, "VividNotePicker.Color.RingToggle");
        ToolTip.SetTip(colorRingToggle, "展开 / 收起颜色环带（默认折叠节省空间）");
        var colorRingPanel = new StackPanel { IsVisible = false, Children = { colorRing } };
        colorRingToggle.Click += (_, _) => colorRingPanel.IsVisible = !colorRingPanel.IsVisible;
        colorRow.Children.Add(colorRingToggle);
        colorRow.Children.Add(colorRingPanel);
        morePanel.Children.Add(colorRow);

        // Single-only options.
        sideColorBox = new CheckBox { Content = "左右染色（左两轨蓝，右两轨红）", FontSize = 11 };
        dragHoldBox = new CheckBox { Content = "拉长放置长条（向上拖拽）", FontSize = 11 };
        AutomationProperties.SetAutomationId(sideColorBox, "VividNotePicker.Single.SideColor");
        AutomationProperties.SetAutomationId(dragHoldBox, "VividNotePicker.Single.DragHold");
        ToolTip.SetTip(sideColorBox, "全局开关：开启后整张谱所有普通单键（含已放置与之后放置的）使用左蓝右红配色；自定义颜色优先");
        ToolTip.SetTip(dragHoldBox, "开启后，单键模式按住向上拖动，会转为长条并放在结束点；不拖动仍是单键");
        sideColorBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { SideColor = sideColorBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        dragHoldBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { DragHold = dragHoldBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        singleOptionRow = new StackPanel { Spacing = 3, Children = { sideColorBox, dragHoldBox } };

        // Background decoration options.
        backgroundPanel = new StackPanel { Spacing = 4 };
        backgroundPanel.Children.Add(new TextBlock
        {
            Text = "背景装饰：点击或向上拖拽生成长条式装饰；可自由重叠拼贴，不参与重叠检测。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var opacityRow = new WrapPanel { Orientation = Orientation.Horizontal };
        opacityRow.Children.Add(new TextBlock
        {
            Text = "透明度",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        for (var i = 0; i < 6; i++)
        {
            var opacity = i switch { 0 => 5, 1 => 15, 2 => 25, 3 => 50, 4 => 75, _ => 100 };
            var button = new Button
            {
                Content = $"{opacity}%",
                FontSize = 11,
                Padding = new Thickness(7, 3),
                Margin = new Thickness(0, 0, 4, 0)
            };
            ApplyButtonBase(button);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Background.Opacity{opacity}");
            var capturedOpacity = opacity;
            button.Click += (_, _) =>
            {
                style = style with { Opacity = capturedOpacity };
                NormalizeState();
                NotifyChanged();
            };
            opacityButtons[i] = button;
            opacityRow.Children.Add(button);
        }
        backgroundPanel.Children.Add(opacityRow);
        var bgNodeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bgNodeRow.Children.Add(new TextBlock { Text = "节点", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        for (var i = 0; i < 2; i++)
        {
            var node = i;
            var button = MakeChoiceButton(i == 0 ? "◀ 节点" : "节点 ▶", 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Background.Node{i}");
            button.Click += (_, _) =>
            {
                style = style with { BgNode = Math.Clamp(style.BgNode + (node == 0 ? -1 : 1), 0, 31) };
                NormalizeState(); NotifyChanged();
            };
            bgNodeButtons[i] = button;
            bgNodeRow.Children.Add(button);
        }
        backgroundPanel.Children.Add(bgNodeRow);
        bgCenterSlider = MakeOptionSlider("中心X", -100, 200, 1, style.BgCenterX * 100);
        bgWidthSlider = MakeOptionSlider("宽度", 2, 400, 1, style.BgWidth * 100);
        bgCenterSlider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgCenterX = bgCenterSlider.Value / 100.0 };
            NormalizeState();
            NotifyChanged();
        };
        bgWidthSlider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgWidth = bgWidthSlider.Value / 100.0 };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(MakeSliderRow("中心X%", bgCenterSlider));
        backgroundPanel.Children.Add(MakeSliderRow("宽度%", bgWidthSlider));
        bgNodeInfo = new TextBlock
        {
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#FFD2E6")),
            TextWrapping = TextWrapping.Wrap
        };
        backgroundPanel.Children.Add(bgNodeInfo);
        var fineRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddFine(string label, double dx, double dw)
        {
            var b = MakeChoiceButton(label, 10);
            b.Click += (_, _) =>
            {
                style = style with { BgCenterX = style.BgCenterX + dx, BgWidth = style.BgWidth + dw };
                NormalizeState(); NotifyChanged();
            };
            fineRow.Children.Add(b);
        }
        AddFine("X-1%", -0.01, 0);
        AddFine("X+1%", 0.01, 0);
        AddFine("宽-1%", 0, -0.01);
        AddFine("宽+1%", 0, 0.01);
        var resetNode = MakeChoiceButton("恢复原始", 10);
        resetNode.Click += (_, _) =>
        {
            style = style with { BgCenterX = 0.5, BgWidth = 0.25, BgBeforeCurve = 0, BgAfterCurve = 0 };
            NormalizeState(); NotifyChanged();
        };
        fineRow.Children.Add(resetNode);
        backgroundPanel.Children.Add(fineRow);
        bgCurveButton = MakeChoiceButton("B ▾", 11);
        AutomationProperties.SetAutomationId(bgCurveButton, "VividNotePicker.Background.NextCurve");
        ToolTip.SetTip(bgCurveButton, "当前节点到下一节点的曲线类型；点击循环切换 B/S/Si/So/SiSi/SoSi/SoSo");
        bgCurveButton.Click += (_, _) =>
        {
            style = style with { BgAfterCurve = (Math.Clamp(style.BgAfterCurve, 0, 6) + 1) % VividCurveNames.Length };
            NormalizeState();
            NotifyChanged();
        };
        var curveRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        curveRow.Children.Add(new TextBlock { Text = "当前节点 → 下一节点曲线", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        curveRow.Children.Add(bgCurveButton);
        backgroundPanel.Children.Add(curveRow);
        bgFreeBox = new CheckBox { Content = "便捷超界（无视左右边界放置）", FontSize = 11 };
        AutomationProperties.SetAutomationId(bgFreeBox, "VividNotePicker.Background.FreeBounds");
        bgFreeBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgFreeBounds = bgFreeBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(bgFreeBox);
        bgFreePlacementBox = new CheckBox { Content = "任意位置摆放（关闭时吸附四列中心 / 列间中带）", FontSize = 11 };
        AutomationProperties.SetAutomationId(bgFreePlacementBox, "VividNotePicker.Background.FreePlacement");
        bgFreePlacementBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgFreePlacement = bgFreePlacementBox.IsChecked == true };
            NormalizeState(); NotifyChanged();
        };
        backgroundPanel.Children.Add(bgFreePlacementBox);
        bgPresetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bgPresetRow.Children.Add(new TextBlock { Text = "形状", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        void AddPresetButton(string label, double sx, double ex, double sw, double ew, int before, int after)
        {
            var b = MakeChoiceButton(label, 10);
            b.Click += (_, _) => BackgroundShapePresetRequested?.Invoke(sx, ex, sw, ew, before, after);
            bgPresetRow.Children.Add(b);
        }
        AddPresetButton("矩形", 0.5, 0.5, 0.5, 0.5, 0, 0);
        AddPresetButton("收窄", 0.5, 0.5, 0.65, 0.25, 0, 0);
        AddPresetButton("扩张", 0.5, 0.5, 0.25, 0.65, 0, 0);
        AddPresetButton("斜切", 0.35, 0.65, 0.32, 0.32, 0, 0);
        AddPresetButton("曲线条", 0.5, 0.5, 0.45, 0.45, 2, 3);
        var saveShape = MakeChoiceButton("保存图形", 10);
        saveShape.Click += (_, _) =>
        {
            var saved = (Name: $"图形{savedShapes.Count + 1}", Sx: style.BgCenterX, Ex: style.BgCenterX,
                Sw: style.BgWidth, Ew: style.BgWidth, Before: style.BgBeforeCurve, After: style.BgAfterCurve);
            savedShapes.Add(saved);
            AddPresetButton(saved.Name, saved.Sx, saved.Ex, saved.Sw, saved.Ew, saved.Before, saved.After);
        };
        bgPresetRow.Children.Add(saveShape);
        backgroundPanel.Children.Add(bgPresetRow);
        playSoundBox = new CheckBox { Content = "播放 Key 音（全局：应用到所有背景装饰）", FontSize = 11 };
        AutomationProperties.SetAutomationId(playSoundBox, "VividNotePicker.Background.PlaySound");
        ToolTip.SetTip(playSoundBox, "关闭后背景装饰不再发出 Key 音；开启时仍随谱面触发 Key 音");
        playSoundBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { PlaySound = playSoundBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(playSoundBox);

        // Flick options.
        flickPanel = new StackPanel { Spacing = 3 };
        var directionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        directionRow.Children.Add(new TextBlock
        {
            Text = "划键方向",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        });
        for (var i = 0; i < 4; i++)
        {
            var direction = i;
            var button = MakeChoiceButton(i switch { 0 => "←", 1 => "→", 2 => "↑", _ => "↓" }, 12);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Flick.Direction{direction}");
            var capturedDirection = direction;
            button.Click += (_, _) =>
            {
                style = style with { Direction = capturedDirection };
                NormalizeState();
                NotifyChanged();
            };
            directionButtons[i] = button;
            directionRow.Children.Add(button);
        }
        flickPanel.Children.Add(directionRow);
        flickGlobalBox = new CheckBox { Content = "跟随全局染色（左蓝 / 右红 / 上绿 / 下紫）", FontSize = 11 };
        AutomationProperties.SetAutomationId(flickGlobalBox, "VividNotePicker.Flick.GlobalColor");
        ToolTip.SetTip(flickGlobalBox, "开启后未单独染色的 flick 按方向着色；关闭恢复白色；自定义颜色不受影响");
        flickGlobalBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { FlickGlobalColor = flickGlobalBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        flickPanel.Children.Add(flickGlobalBox);

        exLabelBox = new CheckBox { Content = "显示 EX 标识", FontSize = 11 };
        AutomationProperties.SetAutomationId(exLabelBox, "VividNotePicker.Ex.ShowLabel");
        exLabelBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { ShowExLabel = exLabelBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        exPanel = new StackPanel { Spacing = 3, Children = { exLabelBox } };

        preview = new VividNotePreview { Height = 88 };
        summary = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFB8D9")),
            TextWrapping = TextWrapping.Wrap
        };
        var hint = new TextBlock
        {
            Text = "点击样式即成为当前画笔，可直接放置；选中已有 Note 后可点「转换选中 Note」。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#98A2A8")),
            TextWrapping = TextWrapping.Wrap
        };
        convertButton = new Button { Content = "转换选中 Note", MinWidth = 130, Height = 30, IsEnabled = false };
        ApplyButtonBase(convertButton);
        AutomationProperties.SetAutomationId(convertButton, "VividNotePicker.ConvertSelection");
        convertButton.Click += (_, _) => StyleRequested?.Invoke(style.Normalized(), true);

        Content = new ScrollViewer
        {
            Width = 340,
            MaxHeight = 520,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Width = 332,
                Spacing = 5,
                Children =
                {
                    new TextBlock
                    {
                        Text = "4KSP · 音符样式（统一面板）",
                        FontSize = 15,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#F1F5F8"))
                    },
                    morePanel,
                    singleOptionRow,
                    backgroundPanel,
                    flickPanel,
                    exPanel,
                    preview,
                    summary,
                    hint,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { convertButton }
                    }
                }
            }
        };
        RefreshTabs();
        NormalizeState();
        kindMemory[style.Kind] = style;
    }

    public void SetCanConvert(bool canConvert) => convertButton.IsEnabled = canConvert;

    public void SetSelectedStyle(VividNoteStyle next)
    {
        kindMemory[style.Kind] = style;
        style = next.Normalized();
        kindMemory[style.Kind] = style;
        NormalizeState();
    }

    /// <summary>
    /// Keeps the palette's remembered single-note state in sync with the
    /// document-wide 左右染色 switch (ChartDocument.Vivid.SingleSideColor).
    /// Does not raise StyleRequested: the document is the source of truth.
    /// </summary>
    public void SetGlobalSideColor(bool enabled)
    {
        var single = kindMemory.TryGetValue(0, out var remembered) ? remembered : VividNoteStyle.Default;
        kindMemory[0] = (single with { Kind = 0, SideColor = enabled }).Normalized();
        if (style.Kind == 0 && style.SideColor != enabled)
        {
            style = style with { SideColor = enabled };
            NormalizeState();
        }
    }

    private Button MakeTabButton(string text, string id)
    {
        var button = MakeChoiceButton(text, 12);
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private static Button MakeChoiceButton(string text, double fontSize)
    {
        var button = new Button
        {
            Content = text,
            FontSize = fontSize,
            Padding = new Thickness(7, 3),
            Margin = new Thickness(0, 0, 4, 4)
        };
        ApplyButtonBase(button);
        return button;
    }

    private static void ApplyButtonBase(Button button)
    {
        button.Background = new SolidColorBrush(Color.Parse("#22282D"));
        button.BorderBrush = new SolidColorBrush(Color.Parse("#343C42"));
        button.BorderThickness = new Thickness(1);
        button.Foreground = new SolidColorBrush(Color.Parse("#C3CBD1"));
        button.CornerRadius = new CornerRadius(3);
    }

    private static void ApplyChosen(Button button, bool chosen)
    {
        button.Background = new SolidColorBrush(Color.Parse(chosen ? "#3B4650" : "#22282D"));
        button.BorderBrush = new SolidColorBrush(Color.Parse(chosen ? "#FFB8D9" : "#343C42"));
        button.Foreground = new SolidColorBrush(Color.Parse(chosen ? "#FFE3F1" : "#C3CBD1"));
        button.BorderThickness = new Thickness(chosen ? 1.5 : 1);
    }

    private void RefreshTabs()
    {
        // Unified single-panel layout: note kinds, flags, options and colors
        // share one compact scrollable surface (mobile-friendly, no duplicate tabs).
        _ = moreTab;
        usablePanel.IsVisible = false;
        morePanel.IsVisible = true;
    }

    private void SelectKind(int kind)
    {
        // Save the current kind's effective state (including switches that are
        // hidden for other kinds) so returning to this kind restores them.
        kindMemory[style.Kind] = style;
        var color = style.Color;
        if (kind == 10 && string.IsNullOrWhiteSpace(color)) color = "#4C8DFF";
        VividNoteStyle next;
        if (kindMemory.TryGetValue(kind, out var remembered))
        {
            next = remembered with { Kind = kind, Color = color };
        }
        else
        {
            var width = style.Width;
            if (kind == 12) width = 1;
            else if (kind == 1) width = Math.Max(width, 2);
            var strict = kind is 0 or 1 or 2 or 11 or 12 or 13 && style.Strict;
            var mine = kind is 0 or 1 or 2 or 11 or 13 && style.Mine;
            if (kind is 9 or 10 or 12) mine = false;
            if (kind is 9 or 10) strict = false;
            if (strict && mine) mine = false;
            next = new VividNoteStyle(width, strict, mine, kind == 2)
            {
                Kind = kind,
                Color = color,
                SideColor = kind == 0 && style.SideColor,
                DragHold = kind == 0 && style.DragHold,
                PlaySound = style.PlaySound,
                Opacity = style.Opacity,
                Direction = kind == 13 ? style.Direction : 0,
                Angle = kind == 10 ? style.Angle : 0,
                Curve = kind == 10 ? style.Curve : 0,
                FlickGlobalColor = kind == 13 && style.FlickGlobalColor,
                ShowExLabel = kind == 9 ? style.ShowExLabel : true,
                BgNode = kind == 10 ? style.BgNode : 0,
                BgCenterX = kind == 10 ? style.BgCenterX : 0.5,
                BgWidth = kind == 10 ? style.BgWidth : 0.25,
                BgBeforeCurve = kind == 10 ? style.BgBeforeCurve : 0,
                BgAfterCurve = kind == 10 ? style.BgAfterCurve : 0,
                BgFreeBounds = kind == 10 && style.BgFreeBounds,
                BgFreePlacement = kind == 10 && style.BgFreePlacement
            };
        }
        if (kind == 12) next = next with { Width = 1 };
        else if (kind == 1) next = next with { Width = Math.Max(next.Width, 2) };
        style = next.Normalized();
        kindMemory[style.Kind] = style;
        NormalizeState();
        NotifyChanged();
    }

    private void SetWidth(int width)
    {
        if (style.Kind == 12) width = 1;
        else if (style.Kind == 1) width = Math.Max(width, 2);
        style = style with { Width = width };
        NormalizeState();
        NotifyChanged();
    }

    private void ApplyCustomColor()
    {
        var normalized = VividNoteStyle.NormalizeColor(customColorBox.Text);
        if (normalized == null)
        {
            summary.Text = "颜色格式无效：请输入 #RRGGBB 或 #AARRGGBB";
            return;
        }
        style = style with { Color = normalized };
        NormalizeState();
        NotifyChanged();
    }

    private void StartEyedropper()
    {
        summary.Text = "吸色中：请点击屏幕任意位置取色…";
        eyedropperReady = false;
        eyedropperPickedDown = false;
        eyedropperTimer?.Stop();
        eyedropperTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        eyedropperTimer.Tick += (_, _) => PollEyedropper();
        eyedropperTimer.Start();
    }

    private void PollEyedropper()
    {
        const int VkLButton = 0x01;
        var down = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        if (!eyedropperReady)
        {
            if (!down) eyedropperReady = true;
            return;
        }
        if (!down)
        {
            eyedropperPickedDown = false;
            return;
        }
        if (eyedropperPickedDown) return;
        eyedropperPickedDown = true;
        eyedropperTimer?.Stop();
        if (!GetCursorPos(out var point)) return;
        var hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return;
        var pixel = GetPixel(hdc, point.X, point.Y);
        _ = ReleaseDC(IntPtr.Zero, hdc);
        if (pixel == 0xFFFFFFFF) return;
        var color = Color.FromRgb((byte)(pixel & 0xFF), (byte)((pixel >> 8) & 0xFF), (byte)((pixel >> 16) & 0xFF));
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        style = style with { Color = hex };
        NormalizeState();
        NotifyChanged();
        summary.Text = $"已吸取颜色：{hex}";
    }

    private static Slider MakeOptionSlider(string _, double min, double max, double tick, double value) => new()
    {
        Minimum = min,
        Maximum = max,
        TickFrequency = tick,
        Value = value,
        Width = 170,
        Height = 22
    };

    private static StackPanel MakeSliderRow(string label, Slider slider) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children =
        {
            new TextBlock
            {
                Text = label,
                FontSize = 11,
                Width = 32,
                Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
                VerticalAlignment = VerticalAlignment.Center
            },
            slider
        }
    };

    private void NotifyChanged() => StyleRequested?.Invoke(style.Normalized(), false);

    private void NormalizeState()
    {
        style = style.Normalized();
        syncing = true;
        try
        {
            strictBox.IsChecked = style.Strict;
            mineBox.IsChecked = style.Mine;
            flagsRow.IsVisible = style.Kind is 0 or 1 or 2 or 11 or 12 or 13;
            mineBox.IsEnabled = style.Kind != 12;
            colorRow.IsVisible = true;
            singleOptionRow.IsVisible = style.Kind == 0;
            backgroundPanel.IsVisible = style.Kind == 10;
            flickPanel.IsVisible = style.Kind == 13;
            exPanel.IsVisible = style.Kind == 9;
            exLabelBox.IsChecked = style.ShowExLabel;
            flickGlobalBox.IsChecked = style.FlickGlobalColor;
            bgFreeBox.IsChecked = style.BgFreeBounds;
            bgFreePlacementBox.IsChecked = style.BgFreePlacement;
            bgCenterSlider.Value = style.BgCenterX * 100;
            bgWidthSlider.Value = style.BgWidth * 100;
            var curveName = VividCurveNames[Math.Clamp(style.BgAfterCurve, 0, VividCurveNames.Length - 1)];
            bgCurveButton.Content = $"{curveName} ▾";
            bgNodeInfo.Text = $"节点 #{style.BgNode + 1}：中心X {style.BgCenterX * 100:0.#}% · 宽度 {style.BgWidth * 100:0.#}% · 下一段曲线 {(style.BgAfterCurve >= 0 && style.BgAfterCurve < VividCurveNames.Length ? VividCurveNames[style.BgAfterCurve] : "B")}";
            bgNodeButtons[0].Content = $"◀ 节点 #{style.BgNode + 1}";
            bgNodeButtons[1].Content = $"节点 #{style.BgNode + 1} ▶";
            sideColorBox.IsChecked = style.SideColor;
            dragHoldBox.IsChecked = style.DragHold;
            playSoundBox.IsChecked = style.PlaySound;
            for (var i = 0; i < 6; i++)
            {
                var opacity = i switch { 0 => 5, 1 => 15, 2 => 25, 3 => 50, 4 => 75, _ => 100 };
                ApplyChosen(opacityButtons[i], style.Kind == 10 && style.Opacity == opacity);
            }
            for (var i = 0; i < 4; i++)
            {
                ApplyChosen(directionButtons[i], style.Kind == 13 && style.Direction == i);
                ApplyChosen(widthButtons[i], style.Width == i + 1);
            }
            foreach (var (kind, button) in kindButtons)
                ApplyChosen(button, style.Kind == kind);
            for (var i = 0; i < UsablePresets.Length && i < usableButtons.Count; i++)
            {
                var p = UsablePresets[i];
                ApplyChosen(usableButtons[i], style.Kind == p.Kind && style.Width == p.Width &&
                                              style.Strict == p.Strict && style.Mine == p.Mine &&
                                              style.Color == VividNoteStyle.NormalizeColor(p.Color));
            }
            for (var i = 0; i < PresetColors.Length && i < colorButtons.Length; i++)
                ApplyChosen(colorButtons[i], style.Color == VividNoteStyle.NormalizeColor(PresetColors[i].Color));
            colorRing.SelectedColor = style.Color;
            customColorBox.Text = style.Color ?? "";
            preview.Style = style;
            preview.InvalidateVisual();

            var conversion = style.Kind switch
            {
                10 => $"导出：不转化，删除（透明度 {style.Opacity}%；Key 音{(style.PlaySound ? "开" : "关")}）",
                9 => "导出：严判 2 轨 bumper（EX 外观与颜色仅 Luma 生效）",
                11 => $"导出：{style.Width} 条普通长条（严判/地雷/颜色去除）",
                12 => "导出：普通单键",
                13 => $"导出：{style.Width} 个普通单键（方向/颜色/严判/地雷去除）",
                2 => $"导出：{style.Width} 条普通长条（严判/地雷/颜色去除）",
                1 when style.Width == 2 => style.Mine ? "导出：两轨地雷 bumper（type 7）"
                    : style.Strict ? "导出：两轨严判 bumper（type 8）" : "导出：两轨 bumper（type 1）",
                1 => $"导出：{style.Width} 个普通单键",
                0 when style.Width == 1 => style.Mine ? "导出：单宽地雷（type 6）" : "导出：普通单键",
                _ => $"导出：{style.Width} 个普通单键"
            };
            summary.Text = $"当前：{style.Label}（宽 {style.Width}）" +
                           (style.Color != null ? $" · {style.Color}" : "") +
                           (style.Kind == 0 && style.SideColor ? " · 左右染色" : "") +
                           "\n" + conversion;
        }
        finally
        {
            syncing = false;
        }
    }

    // ---- minimal Win32 eyedropper ---------------------------------------
    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);
}

/// <summary>4x8 pastel/vivid color grid (click a swatch to select a hex color).</summary>
internal sealed class VividColorGrid : Control
{
    private const int Columns = 8;
    private const int Rows = 4;
    private string? selectedColor;

    public string? SelectedColor
    {
        get => selectedColor;
        set
        {
            selectedColor = VividNoteStyle.NormalizeColor(value);
            InvalidateVisual();
        }
    }

    public event Action<string>? ColorPicked;

    protected override Size MeasureOverride(Size availableSize) => new(330, 62);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 8 || h < 8) return;
        var cellW = w / Columns;
        var cellH = h / Rows;
        for (var row = 0; row < Rows; row++)
        {
            for (var col = 0; col < Columns; col++)
            {
                var color = SwatchColor(col, row);
                var rect = new Rect(col * cellW + 1.5, row * cellH + 1.5, Math.Max(2, cellW - 3), Math.Max(2, cellH - 3));
                context.DrawRectangle(new SolidColorBrush(color), null, rect, 3, 3);
                var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                if (string.Equals(selectedColor, hex, StringComparison.OrdinalIgnoreCase))
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2), rect.Inflate(0.5), 3, 3);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (p.X < 0 || p.Y < 0 || p.X >= Bounds.Width || p.Y >= Bounds.Height) return;
        var col = Math.Clamp((int)(p.X / (Bounds.Width / Columns)), 0, Columns - 1);
        var row = Math.Clamp((int)(p.Y / (Bounds.Height / Rows)), 0, Rows - 1);
        var color = SwatchColor(col, row);
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        selectedColor = hex;
        InvalidateVisual();
        ColorPicked?.Invoke(hex);
        e.Handled = true;
    }

    internal static Color SwatchColor(int col, int row)
    {
        var hue = col * 360.0 / Columns;
        var (sat, val) = row switch
        {
            0 => (0.30, 1.00),
            1 => (0.48, 1.00),
            2 => (0.68, 1.00),
            _ => (0.78, 0.82)
        };
        return Hsv(hue, sat, val);
    }

    internal static Color Hsv(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        var c = value * saturation;
        var x = c * (1 - Math.Abs((hue / 60) % 2 - 1));
        var m = value - c;
        double r = 0, g = 0, b = 0;
        if (hue < 60) { r = c; g = x; }
        else if (hue < 120) { r = x; g = c; }
        else if (hue < 180) { g = c; b = x; }
        else if (hue < 240) { g = x; b = c; }
        else if (hue < 300) { r = x; b = c; }
        else { r = c; b = x; }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>Hue ring + inner saturation/value square (full-gamut color picker).</summary>
internal sealed class VividColorRing : Control
{
    private double hue;
    private double saturation = 0.35;
    private double value = 1.0;
    private string? selectedColor;

    public string? SelectedColor
    {
        get => selectedColor;
        set
        {
            selectedColor = VividNoteStyle.NormalizeColor(value);
            if (selectedColor != null)
            {
                var c = Color.Parse(selectedColor);
                RgbToHsv(c, out hue, out saturation, out this.value);
            }
            InvalidateVisual();
        }
    }

    public event Action<string>? ColorPicked;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var cx = 66.0;
        var cy = 64.0;
        const double outer = 46;
        const double inner = 27;
        const int segments = 72;
        for (var i = 0; i < segments; i++)
        {
            var a0 = i * 2 * Math.PI / segments;
            var a1 = (i + 1) * 2 * Math.PI / segments;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(cx + Math.Cos(a0) * outer, cy + Math.Sin(a0) * outer), true);
                ctx.LineTo(new Point(cx + Math.Cos(a1) * outer, cy + Math.Sin(a1) * outer));
                ctx.LineTo(new Point(cx + Math.Cos(a1) * inner, cy + Math.Sin(a1) * inner));
                ctx.LineTo(new Point(cx + Math.Cos(a0) * inner, cy + Math.Sin(a0) * inner));
                ctx.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(VividColorGrid.Hsv(i * 360.0 / segments, 0.92, 1)), null, geometry);
        }
        var size = 34.0;
        var sv = new Rect(cx - size / 2, cy - size / 2, size, size);
        for (var row = 0; row < 7; row++)
        {
            for (var col = 0; col < 7; col++)
            {
                var color = VividColorGrid.Hsv(hue, col / 6.0, 1 - row / 6.0);
                context.DrawRectangle(new SolidColorBrush(color), null,
                    new Rect(sv.X + sv.Width * col / 7.0, sv.Y + sv.Height * row / 7.0,
                        sv.Width / 7.0 + 0.5, sv.Height / 7.0 + 0.5));
            }
        }
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#1B2024")), 1.5), sv);
        // hue marker
        var angle = hue * Math.PI / 180.0;
        var mid = (outer + inner) / 2;
        var marker = new Point(cx + Math.Cos(angle) * mid, cy + Math.Sin(angle) * mid);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2.2), marker, 5, 5);
        context.DrawEllipse(new SolidColorBrush(Color.Parse("#1B2024")), null, marker, 2.4, 2.4);
        // sv marker
        var svPoint = new Point(sv.X + saturation * sv.Width, sv.Y + (1 - value) * sv.Height);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), svPoint, 3.6, 3.6);
        context.DrawEllipse(new SolidColorBrush(Color.Parse("#1B2024")), null, svPoint, 1.6, 1.6);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    private void UpdateFromPoint(Point p)
    {
        var cx = 66.0;
        var cy = 64.0;
        var dx = p.X - cx;
        var dy = p.Y - cy;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist >= 27 && dist <= 48)
        {
            hue = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360) % 360;
        }
        else if (Math.Abs(dx) <= 17 && Math.Abs(dy) <= 17)
        {
            saturation = Math.Clamp((dx + 17) / 34.0, 0, 1);
            value = Math.Clamp(1 - (dy + 17) / 34.0, 0, 1);
        }
        else
        {
            return;
        }
        var color = VividColorGrid.Hsv(hue, saturation, value);
        selectedColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        InvalidateVisual();
        ColorPicked?.Invoke(selectedColor);
    }

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        v = max;
        s = max <= 0 ? 0 : delta / max;
        if (delta <= 1e-9) { h = 0; return; }
        if (max == r) h = 60 * (((g - b) / delta) % 6);
        else if (max == g) h = 60 * ((b - r) / delta + 2);
        else h = 60 * ((r - g) / delta + 4);
        if (h < 0) h += 360;
    }
}

/// <summary>Four-lane preview of the selected 4KSP style.</summary>
internal sealed class VividNotePreview : Control
{
    public VividNoteStyle Style { get; set; } = VividNoteStyle.Default;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4) return;
        var track = new Rect(4, 4, w - 8, h - 8);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#0E1215")),
            new Pen(new SolidColorBrush(Color.Parse("#2B3338")), 1), track, 3, 3);
        var laneWidth = track.Width / 4;
        var lanePen = new Pen(new SolidColorBrush(Color.Parse("#39454E")), 1);
        for (var i = 1; i < 4; i++)
            context.DrawLine(lanePen,
                new Point(track.X + laneWidth * i, track.Y + 2),
                new Point(track.X + laneWidth * i, track.Bottom - 2));
        for (var i = 0; i < 4; i++)
        {
            var text = new FormattedText(
                (i + 1).ToString(),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                9,
                new SolidColorBrush(Color.Parse("#73808A")));
            context.DrawText(text, new Point(track.X + laneWidth * (i + 0.5) - 3, track.Bottom - 14));
        }

        var style = Style.Normalized();
        var span = Math.Clamp(style.Width, 1, 4);
        var lane = span == 1 ? 1 : 0;
        if (style.Kind == 12) lane = 0;
        var pad = Math.Max(3.0, laneWidth * 0.05);
        var left = track.X + laneWidth * lane + pad;
        var width = laneWidth * span - pad * 2;
        var plateHeight = Math.Max(16.0, track.Height * 0.46);
        var y = track.Y + (track.Height - 14 - plateHeight) / 2;
        var rect = new Rect(left, y, width, plateHeight);
        var custom = VividNoteVisuals.ParseColor(style.Color);

        if (style.Kind == 10)
        {
            var c = VividNoteVisuals.BackgroundColor(style.Color);
            var alpha = (byte)Math.Clamp(255 * style.Opacity / 100, 0, 255);
            var body = new Rect(rect.X, rect.Y - 6, rect.Width, rect.Height + 12);
            var center = body.Center;
            using (context.PushTransform(Matrix.CreateTranslation(center.X, center.Y)))
            using (context.PushTransform(Matrix.CreateRotation(style.Angle * Math.PI / 180.0)))
            using (context.PushTransform(Matrix.CreateTranslation(-center.X, -center.Y)))
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), null, body, style.Curve == 0 ? 2 : 8, style.Curve == 0 ? 2 : 8);
            return;
        }
        if (style.Kind == 9)
        {
            var orange = custom ?? Color.Parse("#FF9A2E");
            var lighter = VividNoteVisuals.Lighten(orange, 0.25);
            for (var i = 4; i >= 1; i--)
                context.DrawRectangle(null,
                    new Pen(new SolidColorBrush(Color.FromArgb((byte)(30 + (4 - i) * 22), lighter.R, lighter.G, lighter.B)), 2.2),
                    rect.Inflate(i * 2.6), 5, 5);
            context.DrawRectangle(new SolidColorBrush(lighter),
                new Pen(new SolidColorBrush(VividNoteVisuals.Lighten(orange, 0.55)), 1.4), rect, 3, 3);
            if (style.ShowExLabel)
            {
                var ex = new FormattedText("EX", System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold),
                    Math.Max(9, rect.Height * 0.42), new SolidColorBrush(Color.Parse("#5A3210")));
                context.DrawText(ex, new Point(rect.Center.X - ex.Width / 2, rect.Center.Y - ex.Height / 2));
            }
            return;
        }
        if (style.Kind == 2)
        {
            var bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2) : VividNoteVisuals.HoldColor(lane, span);
            if (style.Mine) bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.1) : Color.Parse("#171010");
            var body = new Rect(rect.X, rect.Y - 5, rect.Width, rect.Height + 10);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(205, bodyColor.R, bodyColor.G, bodyColor.B)),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#F1F1FF")), style.Mine ? 2.2 : 1.4), body, 3, 3);
            context.DrawRectangle(new SolidColorBrush(style.Mine ? Color.Parse("#120C0C") : Color.Parse("#F5F6FA")),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#8E949E")), 1.2), rect, 3, 3);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind == 11)
        {
            var fill = style.Mine ? (custom ?? Color.Parse("#0A0808"))
                : (custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.15)
                : span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                : VividNoteVisuals.BumperColor(span, lane));
            var body = new Rect(rect.X, rect.Y - 5, rect.Width, rect.Height + 10);
            context.DrawRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#EDEDFF")), 1.8), body, 3, 3);
            if (!style.Mine)
            {
                using (context.PushClip(body))
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.8);
                    for (var x = body.Left - body.Height; x < body.Right + body.Height; x += 11)
                        context.DrawLine(pen, new Point(x, body.Bottom), new Point(x + body.Height, body.Top));
                }
            }
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), body.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind is 12 or 13)
        {
            var flickDirectionColor = style.Direction switch
            {
                0 => Color.Parse("#6AA9FF"),
                1 => Color.Parse("#FF7A88"),
                2 => Color.Parse("#8FE3A8"),
                _ => Color.Parse("#C49CFF")
            };
            var fill = style.Mine ? (custom ?? Color.Parse("#080808"))
                : custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.Kind == 12 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                : style.FlickGlobalColor ? flickDirectionColor : Color.Parse("#F3F4F8");
            context.DrawRectangle(new SolidColorBrush(fill),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : VividNoteVisuals.Darker(fill, 0.3)), style.Mine ? 2.4 : 1.3), rect, 3, 3);
            if (style.Kind == 12 && !style.Mine)
            {
                using (context.PushClip(rect))
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)), 1.8);
                    for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += 10)
                        context.DrawLine(pen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
                }
            }
            if (style.Kind == 13)
                DrawArrowPreview(context, rect, style.Direction,
                    fill.R * 0.299 + fill.G * 0.587 + fill.B * 0.114 > 175 ? Color.Parse("#3D4654") : Colors.White);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Mine)
        {
            context.DrawRectangle(new SolidColorBrush(custom ?? Color.Parse("#050505")),
                new Pen(new SolidColorBrush(Color.Parse("#FF1F2B")), 2.4), rect, 3, 3);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind == 1)
        {
            var color = custom ?? VividNoteVisuals.BumperColor(span, lane);
            if (custom != null) color = VividNoteVisuals.Lighten(color, 0.2);
            context.DrawRectangle(new SolidColorBrush(color), null, rect, 3, 3);
            using (context.PushClip(rect))
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), 2.0);
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += 11)
                    context.DrawLine(pen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.4), rect, 3, 3);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(3, rect.Height * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2.0), inner, 2, 2);
            }
            return;
        }
        var fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
            : style.SideColor ? VividNoteVisuals.HoldColor(lane, span) : Color.Parse("#F3F4F8");
        context.DrawRectangle(new SolidColorBrush(fillColor),
            new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fillColor, 0.3)), 1.2), rect, 3, 3);
        if (style.Strict)
        {
            var inner = rect.Deflate(Math.Max(2.5, rect.Height * 0.2));
            if (inner.Width > 2 && inner.Height > 2)
                context.DrawRectangle(null, new Pen(
                    new SolidColorBrush(custom != null || style.SideColor ? Color.Parse("#FFFFFF") : Color.Parse("#6A7380")), 1.8), inner, 2, 2);
        }
    }

    private static void DrawArrowPreview(DrawingContext context, Rect rect, int direction, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 2.0);
        var cx = rect.Center.X;
        var cy = rect.Center.Y;
        for (var i = -1; i <= 1; i++)
        {
            var ox = direction switch { 0 => i * 5, 1 => i * 5 + 5, _ => 0 } + (direction >= 2 ? i * 5 : 0);
            var oy = direction >= 2 ? i * 4 + (direction == 2 ? 4 : -4) : 0;
            Point a, b, c;
            switch (direction)
            {
                case 0:
                    a = new Point(cx + ox - 3 + i * 4, cy - 4); b = new Point(cx + ox - 7 + i * 4, cy); c = new Point(cx + ox - 3 + i * 4, cy + 4); break;
                case 1:
                    a = new Point(cx + ox - 1 + i * 4, cy - 4); b = new Point(cx + ox + 3 + i * 4, cy); c = new Point(cx + ox - 1 + i * 4, cy + 4); break;
                case 2:
                    a = new Point(cx - 4, cy + oy - 1 + i * 4); b = new Point(cx, cy + oy - 5 + i * 4); c = new Point(cx + 4, cy + oy - 1 + i * 4); break;
                default:
                    a = new Point(cx - 4, cy + oy + 1 + i * 4); b = new Point(cx, cy + oy + 5 + i * 4); c = new Point(cx + 4, cy + oy + 1 + i * 4); break;
            }
            context.DrawLine(pen, a, b);
            context.DrawLine(pen, b, c);
        }
    }
}
