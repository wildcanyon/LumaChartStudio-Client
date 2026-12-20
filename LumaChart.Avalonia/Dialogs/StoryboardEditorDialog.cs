using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LumaChart.Avalonia.Controls;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Core.IO;

namespace LumaChart.Avalonia.Dialogs;

internal sealed record StoryboardImagePick(string? FileName, string? Error);

/// <summary>
/// Background / storyboard editor for Malody key and RM charts. Simple .uis
/// scripts are edited through a structured layer list (image, start/end,
/// fade in/out, slide motion, z-order) with a live preview frame + timeline
/// strip and an approximate composition preview; advanced scripts (text
/// layers, @if, range layers) open in raw-script mode so nothing is lost.
/// A help page explains the .uis BGA syntax and the editor workflow.
/// </summary>
internal sealed class StoryboardEditorDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = Brush("#101315");
    private static readonly IBrush PanelBrush = Brush("#181C1F");
    private static readonly IBrush StrokeBrush = Brush("#3B474D");
    private static readonly IBrush AccentBrush = Brush("#79B8BD");
    private static readonly IBrush TextBrush = Brush("#E3E8E9");
    private static readonly IBrush MutedBrush = Brush("#93A0A5");
    private static readonly IBrush WarnBrush = Brush("#D39A88");
    private static readonly IBrush OkBrush = Brush("#8FC4A5");

    private readonly Func<Task<StoryboardImagePick>> pickImageAsync;
    private readonly Func<string, string, Task<string?>> saveAsync;
    private readonly string chartDirectory;
    private readonly double fontScale;
    private readonly double defaultEndMs;

    private readonly TextBox fileNameBox = new();
    private readonly TextBox rawBox = new();
    private readonly TextBox textureBox = new();
    private readonly TextBox layerNameBox = new();
    private readonly TextBox startBox = new();
    private readonly TextBox fadeInBox = new();
    private readonly TextBox endBox = new();
    private readonly TextBox fadeOutBox = new();
    private readonly TextBox distanceBox = new();
    private readonly TextBox opacityBox = new();
    private readonly TextBox zIndexBox = new();
    private readonly TextBox sizeBox = new();
    private readonly TextBox posBox = new();
    private readonly LumaComboBox motionBox = new();
    private readonly TextBlock motionDisplay = new();
    private readonly TextBlock statusText = new();
    private readonly TextBlock modeText = new();
    private readonly TextBlock previewTimeText = new();
    private readonly ListBox layerList = new();
    private readonly List<string> layerItems = [];
    private readonly StoryboardPreviewSurface preview = new();
    private readonly Slider previewSlider = new();
    private readonly Button playPreviewButton = new();
    private readonly Button addLayerButton = new();
    private readonly Button updateLayerButton = new();
    private readonly Button duplicateLayerButton = new();
    private readonly Button deleteLayerButton = new();
    private readonly Button loadFromScriptButton = new();
    private readonly Button validateButton = new();
    private readonly Button saveButton = new();
    private readonly Button closeButton = new();
    private readonly Button helpButton = new();
    private readonly Border helpPanel;
    private readonly StackPanel structuredPanel = new() { Spacing = 7 };
    private readonly Border rawPanelBorder;
    private readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    private readonly List<UisLayerSpec> layers = [];
    private bool structuredMode = true;
    private bool busy;
    private bool syncingSelection;
    private bool playingPreview;
    private double previewMs;
    private double previewTotalMs = 1000;

    internal StoryboardEditorDialog(
        string chartTitle,
        string? initialFileName,
        string? initialText,
        string? chartDirectory,
        double defaultEndMs,
        double uiScale,
        double fontScale,
        Func<Task<StoryboardImagePick>> pickImageAsync,
        Func<string, string, Task<string?>> saveAsync)
    {
        this.pickImageAsync = pickImageAsync;
        this.saveAsync = saveAsync;
        this.chartDirectory = chartDirectory ?? string.Empty;
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        this.defaultEndMs = double.IsFinite(defaultEndMs) ? Math.Max(1000, defaultEndMs) : 10000;
        uiScale = double.IsFinite(uiScale) ? Math.Clamp(uiScale, .8, 1.6) : 1;

        Title = "谱面背景与故事板";
        Width = 1180 * uiScale;
        Height = 800 * uiScale;
        MinWidth = 980 * uiScale;
        MinHeight = 660 * uiScale;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12 * this.fontScale;
        AutomationProperties.SetAutomationId(this, "Storyboard.Dialog");
        AutomationProperties.SetName(this, "谱面背景与故事板");

        var validExisting = UisStoryboard.IsValidStoryboardFileName(initialFileName, out var normalizedExisting);
        fileNameBox.Text = validExisting ? normalizedExisting : "storyboard.uis";
        var initialScript = (initialText ?? string.Empty).Replace("\r\n", "\n");

        textureBox.PlaceholderText = "png / jpg / webp（点「选择图片…」）";
        layerNameBox.PlaceholderText = "如 bg1；留空自动编号";
        startBox.Text = "0";
        fadeInBox.Text = "400";
        endBox.Text = Math.Max(1000, Math.Round(this.defaultEndMs)).ToString("0", CultureInfo.InvariantCulture);
        fadeOutBox.Text = "400";
        distanceBox.Text = "50";
        opacityBox.Text = "100";
        zIndexBox.Text = "-1";
        sizeBox.Text = "100%,100%";
        posBox.Text = "50%,50%";
        motionBox.ItemsSource = new[] { "上浮", "下滑", "从右滑入", "从左滑入", "无" };
        motionBox.SelectedIndex = 0;
        motionBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        motionBox.SelectionChanged += (_, _) => UpdateMotionDisplay();
        UpdateMotionDisplay();

        // Try structured mode first; fall back to raw script mode for advanced files.
        if (string.IsNullOrWhiteSpace(initialScript))
        {
            structuredMode = true;
            rawBox.Text = UisStoryboard.DefaultHeader();
        }
        else if (UisStoryboard.TryParseSimpleLayers(initialScript, out var parsedLayers, out var parseError))
        {
            structuredMode = true;
            layers.AddRange(parsedLayers);
            rawBox.Text = initialScript;
        }
        else
        {
            structuredMode = false;
            rawBox.Text = initialScript;
            modeText.Text = "该故事板包含高级内容（" + (parseError ?? "自定义脚本") + "），已使用「高级：原始脚本」模式；保存会原样写入。";
        }

        // ---- buttons ----
        addLayerButton.Content = "＋ 添加为新图层";
        StyleButton(addLayerButton);
        AutomationProperties.SetAutomationId(addLayerButton, "Storyboard.AddLayer");
        addLayerButton.Click += (_, _) => AddNewLayer();

        updateLayerButton.Content = "保存修改到所选图层";
        StyleButton(updateLayerButton);
        AutomationProperties.SetAutomationId(updateLayerButton, "Storyboard.UpdateLayer");
        updateLayerButton.Click += (_, _) => UpdateSelectedLayer();

        duplicateLayerButton.Content = "复制所选";
        StyleButton(duplicateLayerButton);
        AutomationProperties.SetAutomationId(duplicateLayerButton, "Storyboard.DuplicateLayer");
        duplicateLayerButton.Click += (_, _) => DuplicateSelectedLayer();

        deleteLayerButton.Content = "删除所选";
        StyleButton(deleteLayerButton);
        AutomationProperties.SetAutomationId(deleteLayerButton, "Storyboard.DeleteLayer");
        deleteLayerButton.Click += (_, _) => DeleteSelectedLayer();

        loadFromScriptButton.Content = "从原始脚本载入图层";
        StyleButton(loadFromScriptButton);
        AutomationProperties.SetAutomationId(loadFromScriptButton, "Storyboard.LoadFromScript");
        loadFromScriptButton.Click += (_, _) => LoadLayersFromRawScript();

        validateButton.Content = "校验脚本";
        StyleButton(validateButton);
        AutomationProperties.SetAutomationId(validateButton, "Storyboard.Validate");
        validateButton.Click += (_, _) =>
        {
            var script = CurrentScript();
            var warnings = UisStoryboard.Validate(script, chartDirectory);
            if (structuredMode) warnings = warnings.Concat(ValidateStructuredLayers()).ToList();
            ShowStatus(warnings.Count == 0 ? "脚本结构检查通过（图层与动作引用完整）。" : string.Join("\n", warnings.Take(6)),
                warnings.Count == 0 ? OkBrush : WarnBrush);
        };

        saveButton.Content = "保存故事板";
        saveButton.Background = AccentBrush;
        saveButton.Foreground = new SolidColorBrush(Color.Parse("#101315"));
        saveButton.BorderThickness = new Thickness(0);
        saveButton.Padding = new Thickness(14, 6);
        saveButton.CornerRadius = new CornerRadius(4);
        saveButton.FontWeight = FontWeight.SemiBold;
        AutomationProperties.SetAutomationId(saveButton, "Storyboard.Save");
        saveButton.Click += async (_, _) => await SaveAsync();

        closeButton.Content = "关闭";
        StyleButton(closeButton);
        AutomationProperties.SetAutomationId(closeButton, "Storyboard.Close");
        closeButton.Click += (_, _) => Close(false);

        helpButton.Content = "帮助：故事板怎么写";
        StyleButton(helpButton);
        AutomationProperties.SetAutomationId(helpButton, "Storyboard.HelpToggle");
        helpPanel = BuildHelpPanel();
        helpButton.Click += (_, _) => helpPanel.IsVisible = !helpPanel.IsVisible;

        // ---- automation ids ----
        AutomationProperties.SetAutomationId(fileNameBox, "Storyboard.FileName");
        AutomationProperties.SetAutomationId(rawBox, "Storyboard.Raw");
        AutomationProperties.SetAutomationId(textureBox, "Storyboard.Texture");
        AutomationProperties.SetAutomationId(layerNameBox, "Storyboard.LayerName");
        AutomationProperties.SetAutomationId(startBox, "Storyboard.StartMs");
        AutomationProperties.SetAutomationId(fadeInBox, "Storyboard.FadeInMs");
        AutomationProperties.SetAutomationId(endBox, "Storyboard.EndMs");
        AutomationProperties.SetAutomationId(fadeOutBox, "Storyboard.FadeOutMs");
        AutomationProperties.SetAutomationId(distanceBox, "Storyboard.DistancePx");
        AutomationProperties.SetAutomationId(opacityBox, "Storyboard.Opacity");
        AutomationProperties.SetAutomationId(zIndexBox, "Storyboard.ZIndex");
        AutomationProperties.SetAutomationId(sizeBox, "Storyboard.Size");
        AutomationProperties.SetAutomationId(posBox, "Storyboard.Position");
        AutomationProperties.SetAutomationId(motionBox, "Storyboard.Motion");
        AutomationProperties.SetAutomationId(motionDisplay, "Storyboard.MotionDisplay");
        AutomationProperties.SetAutomationId(statusText, "Storyboard.Status");
        AutomationProperties.SetAutomationId(layerList, "Storyboard.LayerList");
        AutomationProperties.SetAutomationId(previewSlider, "Storyboard.PreviewSlider");
        AutomationProperties.SetAutomationId(playPreviewButton, "Storyboard.PreviewPlay");
        AutomationProperties.SetAutomationId(preview, "Storyboard.Preview");

        layerList.Background = new SolidColorBrush(Color.Parse("#12161A"));
        layerList.BorderBrush = StrokeBrush;
        layerList.BorderThickness = new Thickness(1);
        layerList.Height = 128;
        layerList.SelectionChanged += (_, _) =>
        {
            if (syncingSelection) return;
            var index = layerList.SelectedIndex;
            if (index >= 0 && index < layers.Count) LoadFieldsFromLayer(layers[index]);
            UpdatePreviewNow();
        };

        previewTimer.Tick += (_, _) => PreviewTick();
        previewSlider.Minimum = 0;
        previewSlider.Maximum = Math.Max(1000, this.defaultEndMs);
        previewSlider.HorizontalAlignment = HorizontalAlignment.Stretch;
        previewSlider.ValueChanged += (_, e) =>
        {
            if (playingPreview) return;
            previewMs = Math.Clamp(e.NewValue, 0, previewTotalMs);
            UpdatePreviewNow();
        };
        playPreviewButton.Content = "▶ 预览动画";
        StyleButton(playPreviewButton);
        playPreviewButton.Click += (_, _) => TogglePreviewPlayback();

        rawBox.AcceptsReturn = true;
        rawBox.TextWrapping = TextWrapping.NoWrap;
        rawBox.FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace");
        rawBox.FontSize = 11.5 * this.fontScale;
        rawBox.Background = new SolidColorBrush(Color.Parse("#0E1113"));
        rawBox.Foreground = TextBrush;
        rawBox.BorderBrush = StrokeBrush;
        rawBox.BorderThickness = new Thickness(1);
        rawBox.MinHeight = 180;

        rawPanelBorder = new Border
        {
            Background = PanelBrush,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = "高级：原始 .uis 脚本（可直接编辑 / 粘贴；编辑后可点「从原始脚本载入图层」回到便捷模式）",
                        Foreground = MutedBrush,
                        FontSize = 10.5 * this.fontScale,
                        TextWrapping = TextWrapping.Wrap
                    },
                    rawBox,
                    loadFromScriptButton
                }
            }
        };

        statusText.Foreground = MutedBrush;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.FontSize = 11 * this.fontScale;
        statusText.Text = "在左侧选择/编辑图层，右侧实时预览；点「保存故事板」写入谱面目录并设置 meta.bga。";

        modeText.Foreground = WarnBrush;
        modeText.FontSize = 10.5 * this.fontScale;
        modeText.TextWrapping = TextWrapping.Wrap;

        Content = BuildContent(chartTitle ?? string.Empty);
        AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, true);
        RefreshLayerList(0);
        RefreshModeVisibility();
        RefreshFieldsDefaults();
        Closed += (_, _) => previewTimer.Stop();
        previewMs = 0;
        UpdatePreviewNow();
    }

    private static string DefaultTemplate() => UisStoryboard.DefaultHeader();

    private Control BuildContent(string chartTitle)
    {
        var headerTitle = new TextBlock
        {
            Text = "故事板编辑" + (string.IsNullOrWhiteSpace(chartTitle) ? "" : " — " + chartTitle),
            Foreground = TextBrush,
            FontSize = 15 * fontScale,
            FontWeight = FontWeight.SemiBold
        };
        var headerHint = new TextBlock
        {
            Text = "Key / RM 模式（.mc 谱面）：meta.bga → .uis 故事板；背景视频由谱面信息页的「背景视频」设置（meta.video）。",
            Foreground = MutedBrush,
            FontSize = 10.5 * fontScale,
            TextWrapping = TextWrapping.Wrap
        };
        fileNameBox.Width = 190 * fontScale;
        StyleInput(fileNameBox);
        var fileNameRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "文件名", Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center },
                fileNameBox,
                saveButton,
                closeButton,
                helpButton
            }
        };
        var titleBar = new Border
        {
            Background = PanelBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 4),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new StackPanel { Spacing = 4, Children = { headerTitle, headerHint } }
        };
        titleBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                try { BeginMoveDrag(e); } catch { }
            }
        };
        var header = new StackPanel { Spacing = 6, Children = { titleBar, fileNameRow, modeText } };

        BuildStructuredPanel();
        var structuredBorder = new Border
        {
            Background = PanelBrush,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = structuredPanel
            }
        };
        AutomationProperties.SetAutomationId(structuredBorder, "Storyboard.StructuredPanel");

        var previewPanel = new Border
        {
            Background = PanelBrush,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = "预览（近似示意：图层位置、淡入淡出与滑入动作；实际画面以 MalodyV 为准）",
                        Foreground = MutedBrush,
                        FontSize = 10.5 * fontScale,
                        TextWrapping = TextWrapping.Wrap
                    },
                    preview,
                    previewTimeText,
                    previewSlider,
                    playPreviewButton
                }
            }
        };
        previewTimeText.Foreground = MutedBrush;
        previewTimeText.FontSize = 10.5 * fontScale;

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("400,*,0"),
            ColumnSpacing = 10
        };
        body.ColumnDefinitions[2] = new ColumnDefinition(360, GridUnitType.Pixel);
        // Right side: preview + advanced raw script in a scrollable column.
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 8 };
        right.Children.Add(previewPanel);
        Grid.SetRow(rawPanelBorder, 1);
        right.Children.Add(rawPanelBorder);
        Grid.SetColumn(structuredBorder, 0);
        body.Children.Add(structuredBorder);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 10,
            Margin = new Thickness(14)
        };
        root.Children.Add(header);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        // Help page overlays the body area when toggled from the header button.
        helpPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        helpPanel.VerticalAlignment = VerticalAlignment.Top;
        helpPanel.Margin = new Thickness(0);
        helpPanel.SetValue(Panel.ZIndexProperty, 100);
        Grid.SetRow(helpPanel, 1);
        root.Children.Add(helpPanel);
        var footer = new ScrollViewer
        {
            MaxHeight = 90,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = statusText
        };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    private void BuildStructuredPanel()
    {
        structuredPanel.Children.Add(new TextBlock
        {
            Text = "图层（点击列表中的图层来编辑）",
            Foreground = TextBrush,
            FontSize = 12.5 * this.fontScale,
            FontWeight = FontWeight.SemiBold
        });
        structuredPanel.Children.Add(layerList);
        var layerButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { duplicateLayerButton, deleteLayerButton })
        {
            button.Margin = new Thickness(0, 0, 5, 4);
            layerButtons.Children.Add(button);
        }
        structuredPanel.Children.Add(layerButtons);

        var pickButton = new Button { Content = "选择图片…" };
        StyleButton(pickButton);
        AutomationProperties.SetAutomationId(pickButton, "Storyboard.PickImage");
        pickButton.Click += async (_, _) => await PickImageAsync();
        StyleInput(textureBox);
        textureBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        var textureRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,Auto") };
        textureRow.Children.Add(textureBox);
        Grid.SetColumn(pickButton, 2);
        textureRow.Children.Add(pickButton);
        structuredPanel.Children.Add(Label("图层图片（会复制到谱面目录）", textureRow));

        StyleInput(layerNameBox);
        structuredPanel.Children.Add(Label("图层名", layerNameBox));
        StyleInput(startBox);
        StyleInput(fadeInBox);
        StyleInput(endBox);
        StyleInput(fadeOutBox);
        structuredPanel.Children.Add(Pair("开始（ms）", startBox, "淡入时长（ms）", fadeInBox));
        structuredPanel.Children.Add(Pair("结束（ms）", endBox, "淡出时长（ms）", fadeOutBox));
        StyleInput(distanceBox);
        StyleInput(motionBox);
        structuredPanel.Children.Add(Pair("运动", WrapComboDisplay(motionBox, motionDisplay), "位移距离（px）", distanceBox));
        StyleInput(opacityBox);
        StyleInput(zIndexBox);
        structuredPanel.Children.Add(Pair("不透明度（0–100）", opacityBox, "Z 序（背景建议 -1）", zIndexBox));
        StyleInput(sizeBox);
        StyleInput(posBox);
        structuredPanel.Children.Add(Pair("尺寸（宽%,高%）", sizeBox, "位置（X%,Y%）", posBox));
        structuredPanel.Children.Add(addLayerButton);
        structuredPanel.Children.Add(updateLayerButton);
        structuredPanel.Children.Add(new TextBlock
        {
            Text = "提示：淡入 0→不透明度、淡出→0；开始/结束为毫秒（与音频同一时间轴）；anchor=5 居中；运动从偏移位置回到居中。",
            Foreground = MutedBrush,
            FontSize = 10 * this.fontScale,
            TextWrapping = TextWrapping.Wrap
        });
    }

    private Border BuildHelpPanel()
    {
        var panel = new StackPanel { Spacing = 6 };
        void Card(string title, string body)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = title, Foreground = TextBrush, FontSize = 11.5 * fontScale, FontWeight = FontWeight.SemiBold });
            stack.Children.Add(new TextBlock { Text = body, Foreground = MutedBrush, FontSize = 10.5 * fontScale, TextWrapping = TextWrapping.Wrap, LineHeight = 16 });
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse("#1A2024")),
                BorderBrush = StrokeBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(7, 5),
                Child = stack
            });
        }
        Card("1. 快速上手",
            "① 在「图层」中点「选择图片…」，图片会复制到谱面目录。\n" +
            "② 填开始/结束（毫秒，与音频同一时间轴）、淡入/淡出（毫秒）、运动（上浮/下滑/左右滑入）与位移（像素）、不透明度与 Z 序。\n" +
            "③ 点「＋ 添加为新图层」把这段加入列表；在列表中选中已有图层可修改后点「保存修改到所选图层」。\n" +
            "④ 用「▶ 预览动画」/预览时间条查看近似合成效果并检查起始/结束时间。\n" +
            "⑤ 点「保存故事板」写入谱面目录（默认 storyboard.uis）并在谱面 meta.bga 中登记。");
        Card("2. 生成的文件格式（.uis / Malody legacy BGA）",
            "脚本由 @texpack main 头、动作段 :动作名 与图层段 _图层名 组成：\n" +
            ":bg1_m\n    name=fade,from=0,to=100,atime=(1000,1500)\n    name=my,from=50%+50,to=50%,atime=(1000,1500)\n" +
            "_bg1\n    tex=bg.png\n    size=100%,100%\n    pos=50%,50%\n    anchor=5\n    opacity=0\n    zindex=-1\n    motion=bg1_m");
        Card("3. 图层属性",
            "tex=图片文件名（必须在谱面目录）；size=宽%,高%（0 表示保持图片比例）；pos=X%,Y%（可写 50%+20 之类像素偏移）；anchor=1–9 对应九宫格（5=居中，7=左上，1=左下，9=右上）；opacity=0–100；zindex=层级（大的在上，背景常用 -1 或更小）；motion=引用的动作段名。");
        Card("4. 动作行",
            "name=fade（淡入淡出，from/to 为 0–100 不透明度）、name=my（上下移动）、name=movex（左右移动）、name=show / hide（瞬时显示/隐藏）。\n" +
            "from/to 对 my/movex 使用「50%±像素」：例如 50%+50 → 50% 表示从下方 50px 上浮到居中。\n" +
            "atime=(开始ms,结束ms)，也支持 (开始ms,+时长ms)；同一动作段可叠加多行。");
        Card("5. 高级模式与注意",
            "包含文字层（type=1）、范围层（_name-[1-7]）、@if/@endif 条件或未知动作的脚本会自动以「原始脚本」模式打开，保存时原样写回，不会丢数据。\n" +
            "预览为 Luma 的近似示意（忽略 blended/文字/未知条件），不保证与 MalodyV 完全一致。\n" +
            "★ MalodyV 播放机制：本版本 MalodyV 的 Key/RM 播放场景不读取 meta.bga/.uis，也不读 meta.video 播放背景视频；它通过 mode_ext.skin 读取谱面自带的 SkinFile（.asm，protobuf，ScenePlay.PrepareSkin → Skin.CreateFromASMFile）。因此保存时会自动把当前图层（图片、淡入淡出、上滑/下滑/左右滑入、Z 序）编译成 info.asm（同时写 info.json）并写入 mode_ext.skin（usage=99、type=5000 自定义图片模块）；如果谱面设置了背景视频（meta.video），还会把视频作为 usage=99、type=5005 的 CustomVideo 模块一起写入（image.file=视频文件名、循环播放、fps=100 对应 1× 速度），MalodyV 的 SkinRuntimeVideo 就会在播放场景里播放它。\n" +
            "高级原始脚本（文字层、@if 等）无法自动转成图片模块，会保留之前已生成的播放皮肤（此时仅视频变化不会自动更新皮肤）；普通图片图层都可以用便捷模式生成。\n" +
            "背景视频（meta.video）与此故事板是两套机制；本编辑器只编辑故事板。");
        return new Border
        {
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#12161A")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 6),
            Child = new ScrollViewer
            {
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = panel
            }
        };
    }

    private static StackPanel Label(string label, Control control) => new()
    {
        Spacing = 3,
        Children =
        {
            new TextBlock { Text = label, Foreground = MutedBrush, FontSize = 11 },
            control
        }
    };

    private Control Pair(string leftLabel, Control left, string rightLabel, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        grid.Children.Add(Label(leftLabel, left));
        var rightPanel = Label(rightLabel, right);
        Grid.SetColumn(rightPanel, 2);
        grid.Children.Add(rightPanel);
        return grid;
    }

    private void StyleInput(Control control)
    {
        if (control is TextBox box)
        {
            box.FontSize = 12 * fontScale;
            box.Background = new SolidColorBrush(Color.Parse("#141A1D"));
            box.Foreground = TextBrush;
            box.BorderBrush = StrokeBrush;
            box.BorderThickness = new Thickness(1);
            box.CornerRadius = new CornerRadius(3);
            box.MinHeight = 28;
        }
        else if (control is ComboBox combo)
        {
            combo.FontSize = 12 * fontScale;
            combo.Background = new SolidColorBrush(Color.Parse("#141A1D"));
            combo.Foreground = TextBrush;
            combo.BorderBrush = StrokeBrush;
            combo.BorderThickness = new Thickness(1);
            combo.CornerRadius = new CornerRadius(3);
            combo.MinHeight = 28;
        }
    }

    private void StyleButton(Button button)
    {
        button.Background = new SolidColorBrush(Color.Parse("#242C31"));
        button.Foreground = TextBrush;
        button.BorderBrush = StrokeBrush;
        button.BorderThickness = new Thickness(1);
        button.CornerRadius = new CornerRadius(4);
        button.Padding = new Thickness(10, 5);
        button.FontSize = 12 * fontScale;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
    }

    private static Control WrapComboDisplay(ComboBox combo, TextBlock display)
    {
        var background = new SolidColorBrush(Color.Parse("#141A1D"));
        combo.Background = background;
        display.Background = background;
        display.Foreground = TextBrush;
        display.FontSize = 12;
        display.VerticalAlignment = VerticalAlignment.Center;
        display.Margin = new Thickness(8, 4, 26, 4);
        display.TextTrimming = TextTrimming.CharacterEllipsis;
        display.IsHitTestVisible = false;
        return new Grid { Children = { combo, display } };
    }

    private void UpdateMotionDisplay()
    {
        motionDisplay.Text = motionBox.SelectedItem as string ?? "上浮";
    }

    private void RefreshModeVisibility()
    {
        structuredPanel.IsVisible = structuredMode;
        rawPanelBorder.IsVisible = true; // raw script always reachable (advanced expander-like panel)
        if (structuredMode)
        {
            modeText.Text = "便捷模式：在左侧列表管理图层；右侧上方预览、下方为同步生成的原始脚本（高级）。";
            modeText.Foreground = MutedBrush;
        }
    }

    private void RefreshFieldsDefaults()
    {
        if (!structuredMode || layers.Count == 0) return;
        LoadFieldsFromLayer(layers[Math.Clamp(layerList.SelectedIndex, 0, layers.Count - 1)]);
    }

    private void RefreshLayerList(int selectIndex)
    {
        syncingSelection = true;
        try
        {
            layerItems.Clear();
            foreach (var layer in layers)
            {
                layerItems.Add(layer.Name + " · " + layer.TextureFile + " · " +
                               layer.StartMs.ToString("0", CultureInfo.InvariantCulture) + "–" +
                               layer.EndMs.ToString("0", CultureInfo.InvariantCulture) + " ms · " +
                               (string.IsNullOrEmpty(layer.MotionKind) ? "无" : layer.MotionKind) +
                               (layer.FadeInMs > 0.5 || layer.FadeOutMs > 0.5 ? " · 淡入淡出" : ""));
            }
            layerList.ItemsSource = null;
            layerList.ItemsSource = layerItems;
            if (layers.Count > 0)
                layerList.SelectedIndex = Math.Clamp(selectIndex, 0, layers.Count - 1);
        }
        finally
        {
            syncingSelection = false;
        }
        previewTotalMs = Math.Max(defaultEndMs, layers.Count == 0 ? 1000 : layers.Max(l => l.EndMs) + 500);
        previewSlider.Maximum = previewTotalMs;
        if (!structuredMode) return;
        if (layers.Count > 0 && layerList.SelectedIndex >= 0)
            LoadFieldsFromLayer(layers[Math.Clamp(layerList.SelectedIndex, 0, layers.Count - 1)]);
        SyncRawFromLayers();
        UpdatePreviewNow();
    }

    private void LoadFieldsFromLayer(UisLayerSpec layer)
    {
        textureBox.Text = layer.TextureFile;
        layerNameBox.Text = layer.Name;
        startBox.Text = layer.StartMs.ToString("0.###", CultureInfo.InvariantCulture);
        fadeInBox.Text = layer.FadeInMs.ToString("0.###", CultureInfo.InvariantCulture);
        endBox.Text = layer.EndMs.ToString("0.###", CultureInfo.InvariantCulture);
        fadeOutBox.Text = layer.FadeOutMs.ToString("0.###", CultureInfo.InvariantCulture);
        distanceBox.Text = layer.MotionDistancePx.ToString("0.###", CultureInfo.InvariantCulture);
        opacityBox.Text = layer.OpacityPercent.ToString("0.###", CultureInfo.InvariantCulture);
        zIndexBox.Text = layer.ZIndex.ToString(CultureInfo.InvariantCulture);
        sizeBox.Text = string.IsNullOrWhiteSpace(layer.Size) ? "100%,100%" : layer.Size;
        posBox.Text = string.IsNullOrWhiteSpace(layer.Position) ? "50%,50%" : layer.Position;
        motionBox.SelectedItem = string.IsNullOrWhiteSpace(layer.MotionKind) ? "无" : layer.MotionKind;
        UpdateMotionDisplay();
    }

    private bool TryBuildLayerFromFields(out UisLayerSpec spec, out string error)
    {
        spec = null!;
        error = string.Empty;
        var texture = textureBox.Text?.Trim() ?? string.Empty;
        if (texture.Length == 0) { error = "请先点「选择图片…」设置图层图片。"; return false; }
        if (!TryNumber(startBox.Text, out var start) || start < 0) { error = "开始时间需为 ≥ 0 的毫秒数。"; return false; }
        if (!TryNumber(fadeInBox.Text, out var fadeIn) || fadeIn < 0) { error = "淡入时长需为 ≥ 0 的毫秒数。"; return false; }
        if (!TryNumber(endBox.Text, out var end) || end <= start) { error = "结束时间需大于开始时间（毫秒）。"; return false; }
        if (!TryNumber(fadeOutBox.Text, out var fadeOut) || fadeOut < 0) { error = "淡出时长需为 ≥ 0 的毫秒数。"; return false; }
        if (!TryNumber(distanceBox.Text, out var distance) || distance < 0) { error = "位移距离需为 ≥ 0 的像素数。"; return false; }
        if (!TryNumber(opacityBox.Text, out var opacity) || opacity < 0 || opacity > 100) { error = "不透明度需在 0–100。"; return false; }
        if (!int.TryParse(zIndexBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var zIndex)) { error = "Z 序需为整数（背景通常 -1 或更小）。"; return false; }
        var size = (sizeBox.Text ?? "100%,100%").Trim();
        var pos = (posBox.Text ?? "50%,50%").Trim();
        if (!LooksLikePair(size) || !LooksLikePair(pos)) { error = "尺寸 / 位置需写成「宽,高」「X,Y」形式（例如 100%,100% 或 50%,50%）。"; return false; }
        var requested = UisStoryboard.SanitizeLayerName(layerNameBox.Text);
        if (layerNameBox.Text?.Trim().Length > 0 && requested.Length == 0) { error = "图层名只能包含字母、数字、下划线和连字符。"; return false; }
        spec = new UisLayerSpec(requested, texture, start, fadeIn, end, fadeOut,
            motionBox.SelectedItem as string ?? "上浮", distance, opacity, zIndex, pos, size, 5);
        return true;
    }

    private string UniqueLayerName(string? requested)
    {
        var used = new HashSet<string>(layers.Select(l => l.Name), StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var clean = UisStoryboard.SanitizeLayerName(requested);
            if (clean.Length > 0 && !used.Contains(clean)) return clean;
        }
        for (var i = 1; i < 10000; i++)
        {
            var candidate = "bg" + i.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(candidate)) return candidate;
        }
        return "bg" + Guid.NewGuid().ToString("N")[..6];
    }

    private void AddNewLayer()
    {
        if (!structuredMode) return;
        if (!TryBuildLayerFromFields(out var rawSpec, out var error)) { Fail(error); return; }
        var name = UniqueLayerName(layerNameBox.Text?.Trim().Length > 0 ? layerNameBox.Text : null);
        var spec = rawSpec with { Name = name };
        try
        {
            _ = UisStoryboard.BuildLayerSnippet(spec);
        }
        catch (Exception exception) { Fail("生成图层失败：" + exception.Message); return; }
        layers.Add(spec);
        layers.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
        var index = layers.FindIndex(l => ReferenceEquals(l, spec));
        RefreshLayerList(index);
        ShowStatus($"已添加图层 {spec.Name}（{spec.TextureFile}，{spec.StartMs:0}–{spec.EndMs:0}ms，{(string.IsNullOrEmpty(spec.MotionKind) || spec.MotionKind == "无" ? "无运动" : spec.MotionKind)}）。", OkBrush);
    }

    private void UpdateSelectedLayer()
    {
        if (!structuredMode) return;
        if (layerList.SelectedIndex < 0 || layerList.SelectedIndex >= layers.Count) { Fail("请先在列表中选择要修改的图层。"); return; }
        if (!TryBuildLayerFromFields(out var rawSpec, out var error)) { Fail(error); return; }
        var index = layerList.SelectedIndex;
        var existing = layers[index];
        var name = string.IsNullOrWhiteSpace(layerNameBox.Text)
            ? existing.Name
            : UisStoryboard.SanitizeLayerName(layerNameBox.Text);
        if (layers.Where((_, i) => i != index).Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            Fail($"图层名 {name} 已存在，请换一个名字。");
            return;
        }
        var spec = rawSpec with { Name = name };
        try { _ = UisStoryboard.BuildLayerSnippet(spec); }
        catch (Exception exception) { Fail("生成图层失败：" + exception.Message); return; }
        layers[index] = spec;
        layers.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
        var newIndex = layers.FindIndex(l => ReferenceEquals(l, spec));
        RefreshLayerList(newIndex);
        ShowStatus($"已更新图层 {spec.Name}。", OkBrush);
    }

    private void DuplicateSelectedLayer()
    {
        if (!structuredMode) return;
        if (layerList.SelectedIndex < 0 || layerList.SelectedIndex >= layers.Count) { Fail("请先选择要复制的图层。"); return; }
        var source = layers[layerList.SelectedIndex];
        var clone = source with { Name = UniqueLayerName(source.Name + "_c") };
        layers.Add(clone);
        layers.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
        RefreshLayerList(layers.FindIndex(l => ReferenceEquals(l, clone)));
        ShowStatus($"已复制为图层 {clone.Name}。", OkBrush);
    }

    private void DeleteSelectedLayer()
    {
        if (!structuredMode) return;
        if (layerList.SelectedIndex < 0 || layerList.SelectedIndex >= layers.Count) { Fail("请先选择要删除的图层。"); return; }
        var removed = layers[layerList.SelectedIndex];
        layers.RemoveAt(layerList.SelectedIndex);
        RefreshLayerList(Math.Min(layerList.SelectedIndex, layers.Count - 1));
        ShowStatus($"已删除图层 {removed.Name}。", MutedBrush);
    }

    private void LoadLayersFromRawScript()
    {
        var script = rawBox.Text ?? string.Empty;
        if (UisStoryboard.TryParseSimpleLayers(script, out var parsed, out var error))
        {
            layers.Clear();
            layers.AddRange(parsed);
            structuredMode = true;
            RefreshModeVisibility();
            RefreshLayerList(0);
            if (layers.Count == 0) RefreshFieldsDefaults();
            ShowStatus($"已从原始脚本载入 {layers.Count} 个图层到便捷模式。", OkBrush);
        }
        else
        {
            Fail("当前原始脚本无法载入便捷模式：" + (error ?? "包含高级内容") + "（原始脚本模式保存不受影响）");
        }
    }

    private void SyncRawFromLayers()
    {
        if (!structuredMode) return;
        rawBox.Text = UisStoryboard.BuildScript(layers);
    }

    private string CurrentScript()
    {
        if (!structuredMode) return rawBox.Text ?? string.Empty;
        return UisStoryboard.BuildScript(layers);
    }

    private List<string> ValidateStructuredLayers()
    {
        var warnings = new List<string>();
        if (layers.Count == 0) warnings.Add("还没有添加任何图层（至少添加一个图片图层，或在原始脚本中编写）。");
        for (var i = 0; i < layers.Count; i++)
        {
            if (i > 0 && layers[i].Name.Equals(layers[i - 1].Name, StringComparison.OrdinalIgnoreCase))
                warnings.Add("图层名重复：" + layers[i].Name);
            var path = Path.Combine(chartDirectory, layers[i].TextureFile);
            if (!string.IsNullOrWhiteSpace(chartDirectory) && !File.Exists(path))
                warnings.Add($"找不到图层图片 {layers[i].TextureFile}（应放在谱面目录）。");
        }
        return warnings;
    }

    private async Task PickImageAsync()
    {
        if (busy) return;
        busy = true;
        SetButtonsEnabled(false);
        try
        {
            var picked = await pickImageAsync();
            if (!string.IsNullOrEmpty(picked.FileName))
            {
                textureBox.Text = picked.FileName;
                ShowStatus($"已导入图片 {picked.FileName}（已复制到谱面目录）。", MutedBrush);
            }
            else if (!string.IsNullOrEmpty(picked.Error))
            {
                Fail(picked.Error);
            }
        }
        catch (Exception exception) { Fail("选择图片失败：" + exception.Message); }
        finally { busy = false; SetButtonsEnabled(true); }
    }

    // ------------------------------------------------------------------ preview
    private void TogglePreviewPlayback()
    {
        if (!structuredMode && layers.Count == 0) { Fail("当前没有可预览的图层。"); return; }
        playingPreview = !playingPreview;
        if (playingPreview)
        {
            if (previewMs >= previewTotalMs - 50) previewMs = 0;
            previewTimer.Start();
            playPreviewButton.Content = "⏸ 暂停预览";
        }
        else
        {
            previewTimer.Stop();
            playPreviewButton.Content = "▶ 预览动画";
        }
    }

    private void PreviewTick()
    {
        if (!playingPreview) return;
        previewMs += 40;
        if (previewMs >= previewTotalMs) previewMs = 0;
        previewSlider.Value = previewMs;
        UpdatePreviewNow();
    }

    private void UpdatePreviewNow()
    {
        var total = Math.Max(previewTotalMs, Math.Max(defaultEndMs, layers.Count == 0 ? 1000 : layers.Max(l => l.EndMs) + 500));
        previewTotalMs = total;
        previewSlider.Maximum = total;
        if (previewMs > total) previewMs = total;
        previewTimeText.Text = $"预览时间：{previewMs:0} ms / {total:0} ms";
        preview.SetContent(layers, chartDirectory, previewMs, total);
    }

    private static bool LooksLikePair(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 2 && parts[0].Trim().Length > 0 && parts[1].Trim().Length > 0;
    }

    private static bool TryNumber(string? text, out double value) =>
        double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value);

    private void Fail(string message) => ShowStatus(message, WarnBrush);

    private void ShowStatus(string message, IBrush brush)
    {
        statusText.Foreground = brush;
        statusText.Text = message;
    }

    private void SetButtonsEnabled(bool enabled)
    {
        addLayerButton.IsEnabled = enabled;
        updateLayerButton.IsEnabled = enabled;
        duplicateLayerButton.IsEnabled = enabled;
        deleteLayerButton.IsEnabled = enabled;
        loadFromScriptButton.IsEnabled = enabled;
        validateButton.IsEnabled = enabled;
        saveButton.IsEnabled = enabled;
        rawBox.IsEnabled = enabled;
    }

    private async Task SaveAsync()
    {
        if (busy) return;
        if (!UisStoryboard.IsValidStoryboardFileName(fileNameBox.Text, out var fileName))
        {
            Fail("文件名无效：请填写纯文件名（不能带路径），并以 .uis 或 .mui 结尾。");
            return;
        }
        var script = CurrentScript();
        if (string.IsNullOrWhiteSpace(script))
        {
            Fail("脚本为空，未保存。");
            return;
        }
        var warnings = UisStoryboard.Validate(script, chartDirectory);
        if (structuredMode)
        {
            if (layers.Count == 0) { Fail("还没有添加任何图层，未保存。先添加图片图层（或切到原始脚本模式手写）。"); return; }
            warnings = warnings.Concat(ValidateStructuredLayers()).Distinct().ToList();
        }
        busy = true;
        SetButtonsEnabled(false);
        try
        {
            var error = await saveAsync(fileName, script);
            if (!string.IsNullOrWhiteSpace(error)) { Fail("保存失败：" + error); return; }
            fileNameBox.Text = fileName;
            var skinNote = structuredMode && layers.Count > 0
                ? " 已同时生成/更新 MalodyV 播放皮肤 .asm 并写入 mode_ext.skin。"
                : "";
            ShowStatus("已保存 " + fileName + " 到谱面目录，并写入 meta.bga。" + skinNote +
                       (warnings.Count > 0 ? " 提示：" + string.Join("；", warnings.Take(3)) : ""),
                warnings.Count == 0 ? OkBrush : WarnBrush);
        }
        catch (Exception exception) { Fail("保存失败：" + exception.Message); }
        finally { busy = false; SetButtonsEnabled(true); }
    }

    private void OnKeyDown(object? sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape)
        {
            eventArgs.Handled = true;
            Close(false);
        }
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
