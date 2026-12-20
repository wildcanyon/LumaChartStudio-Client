using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LumaChart.Application.Editing;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// 4KSPSV: the simple, list-driven scroll-velocity editor under the Timing inspector tab.
/// A 4KSP chart's SV lives in the VSM <c>velocity</c> (or <c>scrollspeed</c>) timeline,
/// so this panel edits only those modifiers (start beat, duration, start/end speed,
/// easing) and leaves storyboard directives / other gimmicks untouched. It mirrors the
/// Malody-style approach: pick a beat, set the speed, see the speed curve, apply.
/// </summary>
internal sealed class FourKspSvPanel : UserControl
{
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));
    private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#D39A88"));
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Func<EditorSession?> sessionProvider;
    private readonly Func<double> currentBeatProvider;
    private readonly double fontScale;
    private readonly Action? onChanged;

    private readonly VsmSvCurveSurface curve = new();
    private readonly ListBox list = new();
    private readonly ObservableCollection<string> items = [];
    private readonly LumaComboBox modTypeCombo = new();
    private readonly LumaComboBox easingCombo = new();
    private readonly TextBlock modTypeDisplay = new();
    private readonly TextBlock easingDisplay = new();
    private readonly Button helpButton;
    private readonly Border helpPanel;
    private readonly LumaComboBox helpCategoryCombo = new();
    private readonly TextBlock helpCategoryDisplay = new();
    private readonly StackPanel helpBodyHost = new() { Spacing = 5 };
    private readonly ScrollViewer helpScroller = new();
    private readonly CheckBox followRedlineToggle = new();
    private readonly TextBox referenceBox = new();
    private readonly TextBlock referenceStatusText = new();
    private readonly Button parseReferenceButton;
    private readonly Button addTemplateButton;
    private readonly List<SvTemplateRow> referenceRows = [];

    private sealed record SvTemplateRow(double Beat, double DurationBeats, string Easing, double Value1, double Value2, string ModName);

    private const string HelpQuick = "快速上手";
    private const string HelpWhat = "velocity 是什么";
    private const string HelpRules = "行格式与规则";
    private const string HelpRecipes = "常用配方（可复制）";
    private const string HelpCompare = "velocity 与 scrollspeed";
    private const string HelpEditor = "本页操作与 .vsv";
    private static readonly string[] HelpCategories = [HelpQuick, HelpWhat, HelpRules, HelpRecipes, HelpCompare, HelpEditor];
    private readonly TextBox startBeatBox = new();
    private readonly TextBox durationBox = new();
    private readonly TextBox startValueBox = new();
    private readonly TextBox endValueBox = new();
    private readonly TextBlock summaryText = new();
    private readonly TextBlock selectedText = new();
    private readonly TextBlock statusText = new();
    private readonly TextBlock hintText = new();
    private readonly StackPanel editorHost = new();
    private readonly Button addButton;
    private readonly Button updateButton;
    private readonly Button deleteButton;
    private readonly Button clearButton;
    private readonly Button takeRedlineButton;
    private readonly Button importVsvButton;
    private readonly Button exportVsvButton;

    private EditorSession? hookedSession;
    private VsmChart? chart;
    private TimingMap timing = new([]);
    private string? lastRawText;
    private string modName = VsmSvFile.VelocityModName;
    private double currentBeat;
    private double maxBeat = 16;
    private double maxMilliseconds = 20000;
    private bool loading;
    private bool busy;
    private int selectedIndex = -1;
    private readonly List<VsmMod> svMods = [];
    private readonly List<string> easingItems = [.. VsmCatalog.Easings];

    private VsmMod? SelectedMod =>
        selectedIndex >= 0 && selectedIndex < svMods.Count ? svMods[selectedIndex] : null;

    internal FourKspSvPanel(
        Func<EditorSession?> sessionProvider,
        Func<double> currentBeatProvider,
        double fontScale,
        Action? onChanged = null)
    {
        this.sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
        this.currentBeatProvider = currentBeatProvider ?? throw new ArgumentNullException(nameof(currentBeatProvider));
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        this.onChanged = onChanged;

        AutomationProperties.SetAutomationId(this, "Inspector.KspSv.Root");
        addButton = MakeButton("＋ 添加", "Inspector.KspSv.Add");
        updateButton = MakeButton("更新所选", "Inspector.KspSv.Update");
        deleteButton = MakeButton("删除所选", "Inspector.KspSv.Delete");
        clearButton = MakeButton("清空 SV", "Inspector.KspSv.Clear");
        takeRedlineButton = MakeButton("取红线", "Inspector.KspSv.TakeRedline");
        importVsvButton = MakeButton("导入 .vsv", "Inspector.KspSv.ImportVsv");
        exportVsvButton = MakeButton("导出 .vsv", "Inspector.KspSv.ExportVsv");
        helpButton = MakeButton("帮助：velocity 是什么 / 用法", "Inspector.KspSv.HelpToggle");
        helpCategoryCombo.ItemsSource = HelpCategories;
        helpCategoryCombo.SelectedIndex = 0;
        helpCategoryCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(helpCategoryCombo);
        AutomationProperties.SetAutomationId(helpCategoryCombo, "Inspector.KspSv.HelpCategory");
        helpCategoryCombo.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            UpdateComboDisplays();
            PopulateHelp(helpCategoryCombo.SelectedItem as string ?? HelpQuick);
        };
        helpScroller.MaxHeight = 380;
        helpScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        helpScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        helpScroller.Content = helpBodyHost;
        var helpRoot = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        AutomationProperties.SetAutomationId(helpCategoryDisplay, "Inspector.KspSv.HelpCategoryDisplay");
        helpRoot.Children.Add(WrapCombo(helpCategoryCombo, helpCategoryDisplay));
        Grid.SetRow(helpScroller, 1);
        helpRoot.Children.Add(helpScroller);
        helpPanel = new Border
        {
            IsVisible = false,
            Background = new SolidColorBrush(Color.Parse("#12161A")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 6),
            Child = helpRoot
        };
        AutomationProperties.SetAutomationId(helpPanel, "Inspector.KspSv.HelpPanel");
        helpButton.Click += (_, _) =>
        {
            helpPanel.IsVisible = !helpPanel.IsVisible;
            if (helpPanel.IsVisible) PopulateHelp(helpCategoryCombo.SelectedItem as string ?? HelpQuick);
        };

        parseReferenceButton = MakeButton("识别并填入字段", "Inspector.KspSv.ParseReference");
        addTemplateButton = MakeButton("按模板加入（起始拍起）", "Inspector.KspSv.AddTemplate");
        parseReferenceButton.Click += (_, _) => ParseReference(fillFields: true);
        addTemplateButton.Click += (_, _) => AddTemplateFromReference();

        followRedlineToggle.Content = "起始拍跟随红线（与 VSM 页一致，红线移动时自动更新）";
        followRedlineToggle.FontSize = 10.5 * this.fontScale;
        followRedlineToggle.IsChecked = true;
        AutomationProperties.SetAutomationId(followRedlineToggle, "Inspector.KspSv.FollowRedline");
        followRedlineToggle.IsCheckedChanged += (_, _) =>
        {
            if (loading) return;
            if (followRedlineToggle.IsChecked == true)
                startBeatBox.Text = FormatBeat(currentBeat);
            else if (SelectedMod is { } selected)
                startBeatBox.Text = FormatBeat(BeatOf(selected.Time));
        };
        addButton.Click += (_, _) => AddSegment();
        updateButton.Click += (_, _) => UpdateSelected();
        deleteButton.Click += (_, _) => DeleteSelected();
        clearButton.Click += (_, _) => ClearAll();
        takeRedlineButton.Click += (_, _) => TakeRedline();
        importVsvButton.Click += async (_, _) => await ImportVsvAsync();
        exportVsvButton.Click += async (_, _) => await ExportVsvAsync();

        Content = BuildContent();
        UpdateComboDisplays();
        PopulateHelp(HelpQuick);
        curve.BeatClicked += beat =>
        {
            startBeatBox.Text = FormatBeat(beat);
            statusText.Text = $"起始拍已设为 {startBeatBox.Text}（点击列表或「取红线」可继续调整）。";
        };
    }

    /// <summary>Called when the tab becomes visible and after document replacement.</summary>
    internal void SyncFromSession()
    {
        var session = sessionProvider();
        if (!ReferenceEquals(session, hookedSession))
        {
            if (hookedSession != null) hookedSession.Changed -= OnSessionChanged;
            hookedSession = session;
            if (hookedSession != null) hookedSession.Changed += OnSessionChanged;
            lastRawText = null;
        }
        loading = true;
        try
        {
            session = hookedSession;
            var ok = session != null && session.Document.IsVivid4Ksp && session.Document.Vivid != null;
            if (!ok)
            {
                chart = null;
                svMods.Clear();
                items.Clear();
                lastRawText = null;
                ReloadListUi(updateCurve: false);
                editorHost.IsEnabled = false;
                summaryText.Text = "4KSPSV 仅在 4KSP 谱面可用。";
                hintText.Text = session == null
                    ? "没有活动谱面。"
                    : "当前不是 4KSP 谱面：先转为 4KSP 或打开 4KSP MCZ，再回到这个标签页编辑 SV。";
                curve.SetCurve(null, 1, 0, hint: "当前不是 4KSP 谱面");
                return;
            }
            var raw = session!.Document.Vivid!.VsmRaw ?? "";
            if (chart != null && raw == lastRawText)
            {
                // Unrelated edit (notes, timing...) — only refresh the range/red line.
                UpdateRange(session.Document);
                return;
            }
            timing = new TimingMap(session.Document.Timing);
            chart = VsmText.Parse(raw, timing, "vsm");
            lastRawText = raw;
            UpdateRange(session.Document);
            selectedIndex = -1;
            hintText.Text = "只编辑 velocity / scrollspeed 段，VSM 其余内容（故事板、着色器等）原样保留。";
            editorHost.IsEnabled = !session.IsReadOnly && session.CanEditNotes;
        }
        finally
        {
            loading = false;
        }
        loading = true;
        try
        {
            modTypeCombo.SelectedIndex = modName == VsmSvFile.ScrollSpeedModName ? 1 : 0;
        }
        finally
        {
            loading = false;
        }
        UpdateComboDisplays();
        RefreshFromChart(-1);
        statusText.Text = "修改会立即写回 .vsm（Ctrl+Z 可撤销）。";
    }

    internal void SetCurrentBeat(double beat)
    {
        if (!double.IsFinite(beat)) return;
        currentBeat = Math.Max(0, beat);
        if (followRedlineToggle.IsChecked == true && !startBeatBox.IsFocused)
            startBeatBox.Text = FormatBeat(currentBeat);
        UpdateSummary();
        RebuildCurve();
    }

    private void UpdateSummary()
    {
        summaryText.Text = chart == null
            ? "4KSPSV 仅在 4KSP 谱面可用。"
            : $"{svMods.Count} 段 {modName} · 曲线 {VsmText.FormatNumber(maxBeat)} 拍 · 红线 {FormatBeat(currentBeat)} 拍";
    }

    internal void RefreshTime()
    {
        SetCurrentBeat(currentBeatProvider());
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        // Save verification calls TryMarkSaved on a thread-pool continuation;
        // EditorSession.Changed is therefore not guaranteed to arrive on the UI
        // thread. Touch Avalonia controls only after marshalling.
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSessionChanged(sender, e));
            return;
        }
        if (busy || loading) return;
        var session = sessionProvider();
        if (session == null) return;
        var ok = session.Document.IsVivid4Ksp && session.Document.Vivid != null;
        var raw = ok ? session.Document.Vivid!.VsmRaw ?? "" : "";
        if (ok && raw == lastRawText) return;
        SyncFromSession();
        if (!ok)
            statusText.Text = "当前不是 4KSP 谱面。";
        else
            statusText.Text = "检测到外部修改，已重新读取 .vsm。";
    }

    // ------------------------------------------------------------------ UI
    private Control BuildContent()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 2, 0, 8) };

        body.Children.Add(new TextBlock
        {
            Text = "4KSPSV：在红线处加一段变速；按「起始拍 → 结束拍」填写区间（两拍相同为瞬时切速，结束拍更晚则按缓动渐变）。",
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });

        body.Children.Add(helpButton);
        body.Children.Add(helpPanel);

        body.Children.Add(new TextBlock
        {
            Text = "参考栏：把帮助里的示例复制到这里 →「识别并填入字段」；设好起始拍后「按模板加入」会按原始拍间隔加入全部行（模板化，同 VSM 页）。",
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });
        referenceBox.AcceptsReturn = true;
        referenceBox.TextWrapping = TextWrapping.NoWrap;
        referenceBox.MinHeight = 56;
        referenceBox.MaxHeight = 100;
        referenceBox.FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace");
        referenceBox.FontSize = 11;
        StyleInput(referenceBox);
        referenceBox.PlaceholderText = "例如：\nX,1,linear,1,2,velocity,-1\nX+1,0.5,outCubic,2,1,velocity,-1";
        AutomationProperties.SetAutomationId(referenceBox, "Inspector.KspSv.Reference");
        body.Children.Add(referenceBox);
        var referenceButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        parseReferenceButton.Margin = new Thickness(0, 0, 5, 4);
        addTemplateButton.Margin = new Thickness(0, 0, 5, 4);
        referenceButtons.Children.Add(parseReferenceButton);
        referenceButtons.Children.Add(addTemplateButton);
        body.Children.Add(referenceButtons);
        referenceStatusText.Foreground = AccentBrush;
        referenceStatusText.FontSize = 10 * fontScale;
        referenceStatusText.TextWrapping = TextWrapping.Wrap;
        referenceStatusText.Text = "参考栏为空：可从帮助的「常用配方」卡片点「复制到参考栏」。";
        body.Children.Add(referenceStatusText);

        modTypeCombo.ItemsSource = new[] { "velocity", "scrollspeed" };
        modTypeCombo.SelectedIndex = modName == VsmSvFile.ScrollSpeedModName ? 1 : 0;
        modTypeCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(modTypeCombo);
        AutomationProperties.SetAutomationId(modTypeCombo, "Inspector.KspSv.Type");
        modTypeCombo.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            var next = modTypeCombo.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(next) || next == modName) return;
            modName = next;
            RefreshFromChart(-1);
            UpdateComboDisplays();
            statusText.Text = $"已切换到 {modName} SV 段。";
        };
        body.Children.Add(Field("SV 参数（4KSP 速度字段）", WrapCombo(modTypeCombo, modTypeDisplay)));

        AutomationProperties.SetAutomationId(curve, "Inspector.KspSv.Curve");
        body.Children.Add(curve);
        summaryText.Foreground = MutedBrush;
        summaryText.FontSize = 10 * fontScale;
        summaryText.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(summaryText);

        list.Background = new SolidColorBrush(Color.Parse("#12161A"));
        list.BorderBrush = StrokeBrush;
        list.BorderThickness = new Thickness(1);
        list.Height = 196;
        list.ItemsSource = items;
        list.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            selectedIndex = list.SelectedIndex;
            LoadFieldsFromSelection();
            RebuildCurve();
            UpdateSelectionButtons();
        };
        AutomationProperties.SetAutomationId(list, "Inspector.KspSv.List");
        body.Children.Add(list);

        editorHost.Spacing = 8;
        BuildEditor(editorHost);
        body.Children.Add(editorHost);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0),
            Content = body
        };
        var footer = new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(0, 4, 0, 8),
            Children = { hintText, statusText }
        };
        hintText.Foreground = MutedBrush;
        hintText.FontSize = 10 * fontScale;
        hintText.TextWrapping = TextWrapping.Wrap;
        statusText.Foreground = AccentBrush;
        statusText.FontSize = 10.5 * fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.Text = "还没有读取谱面。";

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(10, 8, 10, 0) };
        root.Children.Add(scroll);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        return new Border
        {
            Background = PanelBrush,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = root
        };
    }

    private static Control WrapCombo(ComboBox combo, TextBlock display)
    {
        var background = new SolidColorBrush(Color.Parse("#171C20"));
        combo.Background = background;
        display.Background = background;
        display.Foreground = TextBrush;
        display.FontSize = 12;
        display.VerticalAlignment = VerticalAlignment.Center;
        display.Margin = new Thickness(8, 4, 28, 4);
        display.TextTrimming = TextTrimming.CharacterEllipsis;
        display.IsHitTestVisible = false;
        return new Grid { Children = { combo, display } };
    }

    private void UpdateComboDisplays()
    {
        modTypeDisplay.Text = modName;
        easingDisplay.Text = easingCombo.SelectedItem as string ?? "linear";
        helpCategoryDisplay.Text = helpCategoryCombo.SelectedItem as string ?? HelpQuick;
        // Keep the real selection in sync with the displayed mod type (chart
        // load, tab switch, or session refresh).
        var index = modName == VsmSvFile.ScrollSpeedModName ? 1 : 0;
        if (modTypeCombo.SelectedIndex != index)
        {
            var wasLoading = loading;
            loading = true;
            try { modTypeCombo.SelectedIndex = index; }
            finally { loading = wasLoading; }
        }
    }

    private Control HelpCard(string? title, string body, string? footer = null)
    {
        var panel = new StackPanel { Spacing = 2 };
        if (!string.IsNullOrEmpty(title))
            panel.Children.Add(new TextBlock
            {
                Text = title, FontSize = 11 * fontScale, FontWeight = FontWeight.SemiBold,
                Foreground = TextBrush, TextWrapping = TextWrapping.Wrap
            });
        panel.Children.Add(new TextBlock
        {
            Text = body, FontSize = 10.3 * fontScale, Foreground = MutedBrush,
            TextWrapping = TextWrapping.Wrap, LineHeight = 15.5
        });
        if (!string.IsNullOrEmpty(footer))
            panel.Children.Add(new TextBlock
            {
                Text = footer, FontSize = 9.8 * fontScale, Foreground = AccentBrush, TextWrapping = TextWrapping.Wrap
            });
        var examples = ExtractReferenceLines(body);
        if (examples.Count > 0)
        {
            var copy = MakeButton($"复制到参考栏（{examples.Count} 行）", "Inspector.KspSv.HelpCopyExample");
            copy.Margin = new Thickness(0, 3, 0, 0);
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            copy.Click += (_, _) =>
            {
                referenceBox.Text = string.Join("\n", examples);
                ParseReference(fillFields: true);
                referenceStatusText.Text = $"已从帮助复制 {examples.Count} 行到参考栏；" + referenceStatusText.Text;
            };
            panel.Children.Add(copy);
        }
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1A2024")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(7, 5, 7, 6),
            Child = panel
        };
    }

    private void PopulateHelp(string category)
    {
        helpBodyHost.Children.Clear();
        if (category == HelpQuick)
        {
            helpBodyHost.Children.Add(HelpCard("快速上手",
                "1. 在上方「SV 参数」选择 velocity（推荐）或 scrollspeed。\n2. 起始拍默认跟随红线（与 VSM 页一致）；也可取消勾选后手填，或点「取红线」。\n3. 填起始拍、结束拍、开始速度、结束速度、缓动。两拍相同 = 瞬时切速；结束拍更晚 = 渐变。\n4. 点「＋ 添加」写入；或从「常用配方」帮助卡片点「复制到参考栏」→「识别并填入字段」→ 设好起始拍 →「按模板加入」。\n5. 改动立即写回 VSM，Ctrl+Z 可撤销；「导入/导出 .vsv」仅用于 Custom Gimmicks 模组。"));
            helpBodyHost.Children.Add(HelpCard("本页字段",
                "开始/结束速度单位为倍率（1 = 正常）；起始拍与红线同编号；曲线预览显示当前 mod 的流速曲线与选中段范围；列表每行是 chart 中的一行 velocity/scrollspeed。"));
        }
        else if (category == HelpWhat)
        {
            helpBodyHost.Children.Add(HelpCard("velocity 是什么",
                "4KSP（vivid/stasis）VSM 的「音符流速倍率」字段。最终下落速度 = 基础流速 × scrollspeed × velocity（默认均为 1）。\n• 1 = 正常速度\n• 2 = 两倍快（间距拉开、下落更快）\n• 0.5 = 一半慢（间距压缩、慢镜头）\n• 0 = 停住（音符滞空，判定照常）\n• 负值 = 倒流 / 倒退（之后写回 1 恢复正常下落）\n\n4KSP 没有 Malody .mc 的 Timing jump/scroll/hs 效果；类 jump 可用短促高速 velocity 脉冲或 yoffset。"));
            helpBodyHost.Children.Add(HelpCard("velocity 与 scrollspeed",
                "两者都乘进最终流速，效果相同。velocity 是 4KSP/vivid 的标准常用字段；scrollspeed 为兼容字段。本页上方切换只决定编辑哪一类段，不改写另一种；推荐统一用 velocity。\n分轨流速用 scrollind0–6（只影响对应轨）。"));
        }
        else if (category == HelpRules)
        {
            helpBodyHost.Children.Add(HelpCard("行格式", "起始拍,时长(拍),缓动,值1,值2,velocity,-1\n• 拍从 0 起（界面起始拍与红线同编号）；时长单位是拍。\n• 时长 = 0：瞬时切速，只取结束值（类似 Malody 的 SV 点）。\n• 时长 > 0：在时长内按缓动从值1 渐变到值2（渐变 SV）。\n• 效果结束后保持最后的值，直到下一个 velocity 段或再次写回 1。\n• 值1 写 573613 可续接同 mod 上一段结束值；_ 表示留空。\n• 重复段：起始:结束:步长，例如 1:4:0.25。"));
            helpBodyHost.Children.Add(HelpCard("缓动", "31 种：linear、in/out/inOut × Sine、Quad、Cubic、Quart、Quint、Expo、Circ、Back、Elastic、Bounce。时长 0 时缓动无意义。"));
            helpBodyHost.Children.Add(HelpCard("参考栏占位符", "模板行第一列可写 X、X+0.5：X 代表模板起点（加入时取起始拍），X+0.5 表示相对起点 +0.5 拍，行间原始拍间隔会保留。"));
        }
        else if (category == HelpRecipes)
        {
            helpBodyHost.Children.Add(HelpCard("加快下落", "1 拍内从 1× 加速到 2×（可按需改成 1→1.4）：\nX,1,linear,1,2,velocity,-1\nX+1,1,linear,2,1,velocity,-1"));
            helpBodyHost.Children.Add(HelpCard("放慢 / 拉长", "1 拍内 1×→0.5×，保持后再恢复：\nX,1,linear,1,0.5,velocity,-1\nX+2,1,outSine,0.5,1,velocity,-1"));
            helpBodyHost.Children.Add(HelpCard("急停后恢复", "3 拍内从 0 缓升回 1×（急停滞空）：\nX,3,linear,0,1,velocity,-1"));
            helpBodyHost.Children.Add(HelpCard("快速倒退再下落", "0.5 拍内降到 -3×（倒流），再 0.5 拍回到 1×：\nX,0.5,outCubic,1,-3,velocity,-1\nX+0.5,0.5,outCubic,-3,1,velocity,-1"));
            helpBodyHost.Children.Add(HelpCard("类 jump 快进", "0.1 拍内 20→1 倍，额外滚动约 0.95 拍，看起来像瞬移快进：\nX,0.1,linear,20,1,velocity,-1\n公式：额外滚动拍数 ≈ 时长 × (起速+终速)/2 − 时长"));
            helpBodyHost.Children.Add(HelpCard("scrollspeed 写法", "同样效果，只是 mod 名换成 scrollspeed：\nX,1,linear,1,1.5,scrollspeed,-1"));
        }
        else if (category == HelpCompare)
        {
            helpBodyHost.Children.Add(HelpCard("velocity vs scrollspeed",
                "• 效果：最终流速 = 基础 × scrollspeed × velocity，两者相乘叠加；单独使用时等价。\n• 身份：velocity 是 vivid/stasis/4KSP VSM 的标准常用字段；scrollspeed 是兼容字段。\n• 本页切换：只改变正在编辑/显示哪一类段（velocity 列表或 scrollspeed 列表），不会互相改写；新段写入当前选择的名字。\n• 推荐：统一使用 velocity；需要分轨差速用 scrollind0–6（主轨 0–3、bumper 轨 4–6）。"));
        }
        else if (category == HelpEditor)
        {
            helpBodyHost.Children.Add(HelpCard("本页操作",
                "• 列表选择一段 → 查看/修改起始拍、时长、起止速度、缓动 →「更新所选」。\n• 「取红线」把起始拍设为当前红线拍；起始拍默认跟随红线，取消勾选可固定手填。\n• 「＋ 添加」在起始拍处写入新段；「删除所选」删除一段；「清空 SV」清空当前 mod 类型。\n• 参考栏支持多行模板：识别/填入/按模板加入，自动补足拍间隔。\n• 改动立即写回 .vsm，可 Ctrl+Z 撤销。"));
            helpBodyHost.Children.Add(HelpCard(".vsv 导入导出", "仅用于 vivid/stasis 的 Custom Gimmicks 模组（addVelo / addVeloTween），4KSP 谱面本体使用 velocity 段。"));
            helpBodyHost.Children.Add(HelpCard("4KSP 的 Jump 限制", "4KSP 不支持 Malody .mc 的 Timing jump/scroll/hs 效果，请用 velocity 脉冲（类 jump）或 yoffset 位移替代。"));
        }
    }

    private static bool TryParseSvBeat(string token, out double beat)
    {
        beat = 0;
        var text = (token ?? "").Trim();
        if (text.Length == 0) return false;
        if (text[0] is 'X' or 'x')
        {
            beat = 0;
            var rest = text[1..].Trim();
            if (rest.Length == 0) return true;
            if (double.TryParse(rest, NumberStyles.Float, Inv, out var delta) && double.IsFinite(delta))
            {
                beat = delta;
                return true;
            }
            return false;
        }
        return VividBeatPoint.TryParse(text, out beat);
    }

    private static List<string> ExtractReferenceLines(string text)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimEnd(';', '；', '。', ' ');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
            var parts = line.Split(',');
            if (parts.Length != 7) continue;
            if (!TryParseSvBeat(parts[0], out var beat)) continue;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, Inv, out var duration) ||
                !double.IsFinite(duration) || duration < 0) continue;
            var easing = parts[2].Trim();
            if (!VsmCatalog.Easings.Contains(easing, StringComparer.Ordinal)) continue;
            if (!double.TryParse(parts[3].Trim(), NumberStyles.Float, Inv, out var v1) ||
                !double.IsFinite(v1) || Math.Abs(v1) > 100) continue;
            if (!double.TryParse(parts[4].Trim(), NumberStyles.Float, Inv, out var v2) ||
                !double.IsFinite(v2) || Math.Abs(v2) > 100) continue;
            var mod = parts[5].Trim();
            if (mod is not (VsmSvFile.VelocityModName or VsmSvFile.ScrollSpeedModName)) continue;
            if (!int.TryParse(parts[6].Trim(), NumberStyles.Integer, Inv, out var proxy)) continue;
            result.Add(string.Create(Inv,
                $"{beat.ToString("0.#####", Inv)},{duration.ToString("0.#####", Inv)},{easing},{v1.ToString("0.#####", Inv)},{v2.ToString("0.#####", Inv)},{mod},{proxy}"));
        }
        return result;
    }

    private bool ParseReference(bool fillFields)
    {
        referenceRows.Clear();
        var lines = ExtractReferenceLines(referenceBox.Text ?? "");
        if (lines.Count == 0)
        {
            referenceStatusText.Text = "参考栏中没有识别到 velocity/scrollspeed 行（格式：拍,时长,缓动,值1,值2,velocity,-1；首列可用 X 或 X+0.5）。";
            return false;
        }
        foreach (var line in lines)
        {
            var parts = line.Split(',');
            if (!TryParseSvBeat(parts[0], out var beat)) continue;
            double.TryParse(parts[1], NumberStyles.Float, Inv, out var duration);
            double.TryParse(parts[3], NumberStyles.Float, Inv, out var v1);
            double.TryParse(parts[4], NumberStyles.Float, Inv, out var v2);
            referenceRows.Add(new SvTemplateRow(beat, duration, parts[2], v1, v2, parts[5]));
        }
        referenceRows.Sort((a, b) => a.Beat.CompareTo(b.Beat));
        if (referenceRows.Count == 0)
        {
            referenceStatusText.Text = "参考栏中没有识别到有效的 velocity/scrollspeed 行。";
            return false;
        }
        var firstRow = referenceRows[0];
        var lastRow = referenceRows[^1];
        var mods = string.Join("、", referenceRows.Select(r => r.ModName).Distinct(StringComparer.Ordinal));
        referenceStatusText.Text = $"已识别 {referenceRows.Count} 行（拍 {firstRow.Beat:0.###} → {lastRow.Beat:0.###}，mod：{mods}）。";
        if (fillFields)
        {
            loading = true;
            try
            {
                if (!string.Equals(modName, firstRow.ModName, StringComparison.Ordinal))
                {
                    modName = firstRow.ModName;
                    modTypeCombo.SelectedIndex = modName == VsmSvFile.ScrollSpeedModName ? 1 : 0;
                    UpdateComboDisplays();
                    RefreshFromChart(-1);
                }
                if (followRedlineToggle.IsChecked != true)
                    startBeatBox.Text = FormatBeat(firstRow.Beat);
                durationBox.Text = VividBeatPoint.Format(firstRow.Beat + firstRow.DurationBeats);
                startValueBox.Text = VsmText.FormatValue(firstRow.Value1);
                endValueBox.Text = VsmText.FormatValue(firstRow.Value2);
                if (!easingItems.Contains(firstRow.Easing)) easingItems.Add(firstRow.Easing);
                easingCombo.SelectedIndex = easingItems.IndexOf(firstRow.Easing);
                easingCombo.SelectedItem = firstRow.Easing;
                UpdateComboDisplays();
            }
            finally
            {
                loading = false;
            }
            referenceStatusText.Text += " 已把第 1 行填入下方字段；设好起始拍后点「按模板加入」（全部 " +
                                        referenceRows.Count + " 行按原始拍间隔加入）。";
        }
        return true;
    }

    private void AddTemplateFromReference()
    {
        if (chart == null)
        {
            referenceStatusText.Text = "当前不是可编辑的 4KSP 谱面。";
            return;
        }
        if (!ParseReference(fillFields: false)) return;
        if (!WindowsBeatDisplayFormat.TryParse(startBeatBox.Text, out var parsedStart))
        {
            referenceStatusText.Text = "起始拍格式不对：可写 " + FormatBeat(0) + " 或十进制拍号。";
            return;
        }
        var session = hookedSession ?? sessionProvider();
        if (session == null || session.IsReadOnly || !session.CanEditNotes)
        {
            referenceStatusText.Text = "当前谱面为只读或没有编辑权限，未加入。";
            return;
        }
        var anchorBeat = parsedStart.Value;
        var firstBeat = referenceRows[0].Beat;
        var added = new List<VsmMod>();
        try
        {
            foreach (var row in referenceRows)
            {
                var beat = anchorBeat + (row.Beat - firstBeat);
                var startMs = MsOf(beat);
                var durationMs = Math.Max(0, MsOf(beat + row.DurationBeats) - startMs);
                var mod = durationMs <= 0.01
                    ? VsmSvFile.CreatePoint(startMs, row.Value2, row.ModName)
                    : VsmSvFile.CreateTween(startMs, durationMs, row.Value1, row.Value2, row.Easing, row.ModName);
                chart.Mods.Add(mod);
                added.Add(mod);
            }
            if (!string.Equals(modName, referenceRows[0].ModName, StringComparison.Ordinal))
            {
                modName = referenceRows[0].ModName;
                modTypeCombo.SelectedIndex = modName == VsmSvFile.ScrollSpeedModName ? 1 : 0;
                UpdateComboDisplays();
            }
            Commit(selectMod: added[0]);
            referenceStatusText.Text = $"已按模板加入 {added.Count} 段 {string.Join("/", added.Select(m => m.ModName).Distinct())}：起始拍 {FormatBeat(anchorBeat)}，拍跨度 {referenceRows[^1].Beat - firstBeat:0.###}（原始间隔与数据保留；Ctrl+Z 可撤销）。";
            statusText.Text = referenceStatusText.Text;
        }
        catch (Exception exception)
        {
            referenceStatusText.Text = "按模板加入失败：" + exception.Message;
        }
    }

    private void BuildEditor(StackPanel panel)
    {
        panel.Children.Add(followRedlineToggle);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        var startRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        startRow.Children.Add(startBeatBox);
        Grid.SetColumn(takeRedlineButton, 1);
        startRow.Children.Add(takeRedlineButton);
        var startField = Field("起始拍（拍到拍）", startRow);
        var durationField = Field("结束拍（拍到拍）", durationBox);
        Grid.SetColumn(durationField, 2);
        grid.Children.Add(startField);
        grid.Children.Add(durationField);
        panel.Children.Add(grid);

        var values = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        values.Children.Add(Field("开始速度（倍）", startValueBox));
        var endField = Field("结束速度（倍）", endValueBox);
        Grid.SetColumn(endField, 2);
        values.Children.Add(endField);
        panel.Children.Add(values);

        easingCombo.ItemsSource = easingItems;
        easingCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(easingCombo);
        easingCombo.MaxDropDownHeight = 220;
        AutomationProperties.SetAutomationId(easingCombo, "Inspector.KspSv.Easing");
        easingCombo.SelectionChanged += (_, _) => UpdateComboDisplays();
        panel.Children.Add(Field("缓动（时长 > 0 时生效）", WrapCombo(easingCombo, easingDisplay)));

        foreach (var box in new[] { startBeatBox, durationBox, startValueBox, endValueBox })
        {
            StyleInput(box);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        AutomationProperties.SetAutomationId(startBeatBox, "Inspector.KspSv.StartBeat");
        AutomationProperties.SetAutomationId(durationBox, "Inspector.KspSv.EndBeat");
        durationBox.PlaceholderText = "结束拍 如 235,1/4";
        startBeatBox.PlaceholderText = "起始拍 如 234,1/2";
        AutomationProperties.SetAutomationId(startValueBox, "Inspector.KspSv.StartValue");
        AutomationProperties.SetAutomationId(endValueBox, "Inspector.KspSv.EndValue");
        startValueBox.Text = "1";
        endValueBox.Text = "2";
        durationBox.Text = "1"; // overwritten as end beat when a segment is selected

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { addButton, updateButton, deleteButton, clearButton })
        {
            b.Margin = new Thickness(0, 0, 5, 4);
            buttons.Children.Add(b);
        }
        panel.Children.Add(buttons);

        selectedText.Foreground = MutedBrush;
        selectedText.FontSize = 10 * fontScale;
        selectedText.TextWrapping = TextWrapping.Wrap;
        selectedText.Text = "尚未选择 SV 段。";
        panel.Children.Add(selectedText);

        panel.Children.Add(new Border { Height = 1, Background = StrokeBrush, Opacity = .6, Margin = new Thickness(0, 2) });
        panel.Children.Add(new TextBlock
        {
            Text = "起止拍相同表示瞬时切速；结束拍更晚时按缓动在区间内渐变。VSM 文件内部仍保存为起始拍+时长。",
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Custom Gimmicks 模组的 .vsv 文件（addVelo / addVeloTween）可在这里导入/导出；4KSP 谱面本体使用 velocity 段。",
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });
        var vsvRow = new WrapPanel { Orientation = Orientation.Horizontal };
        importVsvButton.Margin = new Thickness(0, 0, 5, 4);
        exportVsvButton.Margin = new Thickness(0, 0, 5, 4);
        vsvRow.Children.Add(importVsvButton);
        vsvRow.Children.Add(exportVsvButton);
        panel.Children.Add(vsvRow);
    }

    private Control Field(string label, Control input)
    {
        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(input);
        return panel;
    }

    private static void StyleInput(Control input)
    {
        input.MinHeight = 26;
        if (input is TemplatedControl templated) templated.FontSize = 12;
    }

    private Button MakeButton(string text, string automationId)
    {
        var button = new Button
        {
            Content = text,
            Foreground = TextBrush,
            Background = new SolidColorBrush(Color.Parse("#232B30")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 3),
            FontSize = 11 * fontScale,
            MinHeight = 26
        };
        AutomationProperties.SetAutomationId(button, automationId);
        return button;
    }

    // ------------------------------------------------------------------ data
    private double MsOf(double beat) =>
        timing.BeatToMilliseconds(BeatPosition.FromDouble(Math.Clamp(beat, 0, 1_000_000)));

    private double BeatOf(double milliseconds) =>
        timing.MillisecondsToBeat(Math.Clamp(milliseconds, 0, 1e12)).Value;

    private static string FormatBeat(double storedBeat) =>
        VividBeatPoint.Format(Math.Max(0, storedBeat));

    private void UpdateRange(ChartDocument document)
    {
        double top = 16;
        foreach (var timingEvent in document.Timing) top = Math.Max(top, timingEvent.Beat.Value);
        foreach (var note in document.Notes)
        {
            top = Math.Max(top, note.Beat.Value);
            if (note.EndBeat is { } endBeat) top = Math.Max(top, endBeat.Value);
        }
        if (document.Vivid != null)
        {
            var parsed = VsmText.Parse(document.Vivid.VsmRaw, timing, "vsm");
            foreach (var mod in parsed.Mods)
            {
                if (!string.Equals(mod.ModName, modName, StringComparison.Ordinal)) continue;
                top = Math.Max(top, BeatOf(mod.EffectiveEnd));
            }
        }
        maxBeat = Math.Clamp(top + 1, 16, 5000);
        maxMilliseconds = MsOf(maxBeat);
    }

    private void RefreshFromChart(int preferIndex)
    {
        if (chart == null)
        {
            ReloadListUi(updateCurve: false);
            return;
        }
        var previous = SelectedMod;
        svMods.Clear();
        svMods.AddRange(VsmSvFile.Collect(chart, modName));
        items.Clear();
        for (var i = 0; i < svMods.Count; i++) items.Add(SvLine(i, svMods[i]));

        loading = true;
        list.ItemsSource = null;
        list.ItemsSource = items;
        int nextIndex;
        if (preferIndex >= 0) nextIndex = Math.Min(preferIndex, svMods.Count - 1);
        else if (previous != null) nextIndex = svMods.FindIndex(m => ReferenceEquals(m, previous));
        else nextIndex = -1;
        selectedIndex = nextIndex >= 0 && nextIndex < svMods.Count ? nextIndex : (svMods.Count > 0 ? 0 : -1);
        list.SelectedIndex = selectedIndex;
        loading = false;
        LoadFieldsFromSelection();
        UpdateSummary();
        RebuildCurve();
        UpdateSelectionButtons();
    }

    private void ReloadListUi(bool updateCurve)
    {
        loading = true;
        svMods.Clear();
        items.Clear();
        list.ItemsSource = null;
        list.ItemsSource = items;
        selectedIndex = -1;
        loading = false;
        LoadFieldsFromSelection();
        UpdateSelectionButtons();
        if (updateCurve) RebuildCurve();
    }

    private void RebuildCurve()
    {
        if (chart == null)
        {
            curve.SetCurve(null, Math.Max(1, maxBeat), currentBeat, hint: "当前不是 4KSP 谱面");
            return;
        }
        var samples = new List<(double Beat, double Value)>(240);
        const int count = 220;
        var end = Math.Max(1, maxBeat);
        for (var i = 0; i <= count; i++)
        {
            var beat = end * i / count;
            var t = MsOf(beat);
            var state = VsmEvaluator.Evaluate(chart, t, m => string.Equals(m.ModName, modName, StringComparison.Ordinal));
            samples.Add((beat, state.Get(modName, 1)));
        }
        double? selStart = null, selEnd = null;
        if (SelectedMod is { } mod)
        {
            selStart = BeatOf(mod.Time);
            selEnd = BeatOf(mod.EffectiveEnd);
        }
        curve.SetCurve(samples, end, currentBeat, selStart, selEnd);
    }

    private void LoadFieldsFromSelection()
    {
        var mod = SelectedMod;
        loading = true;
        try
        {
            updateButton.IsEnabled = mod != null;
            deleteButton.IsEnabled = mod != null;
            clearButton.IsEnabled = svMods.Count > 0;
            addButton.IsEnabled = editorHost.IsEnabled && chart != null;
            if (mod == null)
            {
                selectedText.Text = svMods.Count == 0
                    ? "当前没有 velocity / scrollspeed 段（全部为 1× 正常速度）。"
                    : "在列表中选择一段，或直接用上方字段填写后点「添加」。";
                return;
            }
            var startBeat = BeatOf(mod.Time);
            var endBeat = BeatOf(mod.Time + Math.Max(0, mod.Duration));
            startBeatBox.Text = followRedlineToggle.IsChecked == true
                ? FormatBeat(currentBeat)
                : FormatBeat(startBeat);
            durationBox.Text = FormatBeat(endBeat);
            startValueBox.Text = VsmText.FormatValue(mod.Value1);
            endValueBox.Text = VsmText.FormatValue(mod.Value2);
            if (!easingItems.Contains(mod.Easing)) easingItems.Add(mod.Easing);
            easingCombo.ItemsSource = null;
            easingCombo.ItemsSource = easingItems;
            easingCombo.SelectedIndex = easingItems.IndexOf(mod.Easing);
            easingCombo.SelectedItem = mod.Easing;
            UpdateComboDisplays();
            selectedText.Text = $"选中：{VividBeatPoint.Format(startBeat)}→{VividBeatPoint.Format(endBeat)} 拍  " +
                                $"{VsmText.FormatValue(mod.Value1)} → {VsmText.FormatValue(mod.Value2)}  {mod.Easing}" +
                                (mod.IsRepeat ? $"  ⟳×{mod.Repeat}" : "") +
                                (mod.IsRepeat ? "（重复段：仅修改起始、时长、速度与缓动）" : "");
        }
        finally
        {
            loading = false;
            UpdateComboDisplays();
        }
    }

    private void UpdateSelectionButtons()
    {
        var mod = SelectedMod;
        updateButton.IsEnabled = mod != null && editorHost.IsEnabled;
        deleteButton.IsEnabled = mod != null && editorHost.IsEnabled;
        clearButton.IsEnabled = svMods.Count > 0 && editorHost.IsEnabled;
        addButton.IsEnabled = editorHost.IsEnabled && chart != null;
        importVsvButton.IsEnabled = editorHost.IsEnabled && chart != null;
        exportVsvButton.IsEnabled = chart != null && svMods.Count > 0;
    }

    private string SvLine(int index, VsmMod mod)
    {
        var startBeat = BeatOf(mod.Time);
        var endBeat = BeatOf(mod.Time + Math.Max(0, mod.Duration));
        var repeat = mod.IsRepeat ? $" ⟳×{mod.Repeat}" : "";
        return $"{index + 1:00}  拍 {VividBeatPoint.Format(startBeat)}→{VividBeatPoint.Format(endBeat)}  " +
               $"{VsmText.FormatValue(mod.Value1)}→{VsmText.FormatValue(mod.Value2)}  [{mod.Easing}]{repeat}";
    }

    // ------------------------------------------------------------------ actions
    private bool TryReadFields(out double startBeat, out double durationBeats, out double v1, out double v2, out string easing)
    {
        startBeat = durationBeats = v1 = v2 = 0;
        easing = easingCombo.SelectedItem as string ?? "linear";
        if (!VividBeatPoint.TryParse(startBeatBox.Text, out startBeat))
        {
            statusText.Text = "起始拍格式不对：可写 234,1/2 或 234.5 这种拍数。";
            return false;
        }
        if (!VividBeatPoint.TryParse(durationBox.Text, out var endBeat))
        {
            statusText.Text = "结束拍格式不对：可写 234,1/2 或 234.5 这种拍数。";
            return false;
        }
        if (endBeat < startBeat - 1e-9)
        {
            statusText.Text = "结束拍不能早于起始拍；两者相同表示瞬时切速。";
            return false;
        }
        durationBeats = Math.Max(0, endBeat - startBeat);
        if (!double.TryParse((startValueBox.Text ?? "").Trim(), NumberStyles.Float, Inv, out v1) || !double.IsFinite(v1) ||
            !double.TryParse((endValueBox.Text ?? "").Trim(), NumberStyles.Float, Inv, out v2) || !double.IsFinite(v2))
        {
            statusText.Text = "开始/结束速度需要是数字（倍率）。";
            return false;
        }
        if (Math.Abs(v1) > 100 || Math.Abs(v2) > 100)
        {
            statusText.Text = "速度范围按 -100 ~ 100 倍限制。";
            return false;
        }
        v1 = Math.Clamp(v1, -100, 100);
        v2 = Math.Clamp(v2, -100, 100);
        if (startBeat < 0 || startBeat > 1_000_000)
        {
            statusText.Text = "起始拍超出范围。";
            return false;
        }
        if (maxBeat < startBeat + durationBeats) maxBeat = Math.Min(5000, startBeat + durationBeats + 1);
        maxMilliseconds = MsOf(maxBeat);
        return true;
    }

    private void AddSegment()
    {
        if (chart == null) return;
        if (!TryReadFields(out var startBeat, out var durationBeats, out var v1, out var v2, out var easing)) return;
        var startMs = MsOf(startBeat);
        var endMs = MsOf(startBeat + durationBeats);
        var durationMs = Math.Max(0, endMs - startMs);
        var mod = durationMs <= 0.01
            ? VsmSvFile.CreatePoint(startMs, v2, modName)
            : VsmSvFile.CreateTween(startMs, durationMs, v1, v2, easing, modName);
        chart.Mods.Add(mod);
        Commit(selectMod: mod);
        statusText.Text = durationMs <= 0.01
            ? $"已在 {FormatBeat(startBeat)} 拍添加瞬时 SV 点：{VsmText.FormatNumber(v2)}×。"
            : $"已在 {FormatBeat(startBeat)} 拍添加 SV 段：{VsmText.FormatNumber(v1)}→{VsmText.FormatNumber(v2)}（{VsmText.FormatNumber(durationBeats)} 拍 {easing}）。";
    }

    private void UpdateSelected()
    {
        if (chart == null || SelectedMod == null)
        {
            statusText.Text = "先在列表中选中一段 SV。";
            return;
        }
        if (!TryReadFields(out var startBeat, out var durationBeats, out var v1, out var v2, out var easing)) return;
        var mod = SelectedMod;
        var startMs = MsOf(startBeat);
        var durationMs = Math.Max(0, MsOf(startBeat + durationBeats) - startMs);
        mod.Time = startMs;
        mod.Duration = durationMs;
        mod.Value1 = v1;
        mod.Value2 = v2;
        mod.Easing = easing;
        mod.ModName = modName;
        mod.Proxy = -1;
        Commit(selectMod: mod);
        statusText.Text = "已更新所选 SV 段。";
    }

    private void DeleteSelected()
    {
        if (chart == null || SelectedMod == null) return;
        var mod = SelectedMod;
        var index = selectedIndex;
        VsmSvFile.RemoveMod(chart, mod);
        Commit();
        RefreshFromChart(Math.Min(index, svMods.Count - 1));
        statusText.Text = "已删除所选 SV 段（故事板指令已保留）。";
    }

    private void ClearAll()
    {
        if (chart == null) return;
        var removed = VsmSvFile.Clear(chart, modName);
        if (removed == 0) return;
        Commit();
        RefreshFromChart(-1);
        statusText.Text = $"已清空 {removed} 个 {modName} SV 段（Ctrl+Z 可撤销）。";
    }

    private void TakeRedline()
    {
        currentBeat = Math.Max(0, currentBeatProvider());
        loading = true;
        try { followRedlineToggle.IsChecked = true; }
        finally { loading = false; }
        startBeatBox.Text = FormatBeat(currentBeat);
        curve.SetCurrentBeat(currentBeat);
        UpdateSummary();
        statusText.Text = $"起始拍 = 当前红线拍 {startBeatBox.Text}（跟随红线）。";
    }

    /// <summary>Writes the edited chart back as the document's VsmRaw (one undoable mutation).</summary>
    private void Commit(VsmMod? selectMod = null)
    {
        if (chart == null) return;
        var session = hookedSession ?? sessionProvider();
        if (session == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            statusText.Text = "当前谱面为只读或没有编辑权限，SV 修改未写回。";
            return;
        }
        // keep a stable time order (and keep directives attached to their mods)
        chart.Mods = chart.Mods.OrderBy(m => m.Time).ToList();
        var text = VsmText.Serialize(chart, timing);
        busy = true;
        try
        {
            session.Mutate(doc =>
            {
                if (doc.Vivid == null) doc.Vivid = VividChartData.CreateDefault(doc);
                doc.Vivid.VsmRaw = text;
            });
        }
        finally
        {
            busy = false;
        }
        if (session.Document.Vivid?.VsmRaw != text)
        {
            statusText.Text = "写回未生效：当前谱面为只读或修改被拒绝。";
            SyncFromSession();
            return;
        }
        lastRawText = text;
        RefreshFromChart(selectMod == null ? -1 : -1);
        if (selectMod != null)
        {
            var index = svMods.FindIndex(m => ReferenceEquals(m, selectMod));
            SelectIndex(index);
        }
        onChanged?.Invoke();
    }

    private void SelectIndex(int index)
    {
        if (index < 0 || index >= svMods.Count)
        {
            selectedIndex = -1;
            list.SelectedIndex = -1;
            LoadFieldsFromSelection();
            RebuildCurve();
            UpdateSelectionButtons();
            return;
        }
        loading = true;
        selectedIndex = index;
        list.SelectedIndex = index;
        loading = false;
        LoadFieldsFromSelection();
        RebuildCurve();
        UpdateSelectionButtons();
    }

    // ------------------------------------------------------------------ .vsv
    private async Task ImportVsvAsync()
    {
        if (chart == null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        var type = new FilePickerFileType("vivid/stasis Custom Gimmicks SV (.vsv)") { Patterns = ["*.vsv"] };
        IStorageFile? file;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "导入 .vsv（addVelo / addVeloTween，时间单位 ms）",
                AllowMultiple = false,
                FileTypeFilter = [type, FilePickerFileTypes.All]
            });
            file = files.Count > 0 ? files[0] : null;
        }
        catch (Exception ex)
        {
            statusText.Text = "打开文件失败：" + ex.Message;
            return;
        }
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        string text;
        try { text = await File.ReadAllTextAsync(path); }
        catch (Exception ex) { statusText.Text = "读取失败：" + ex.Message; return; }
        var parsed = VsmSvFile.ParseVsv(text, modName);
        if (parsed.Count == 0)
        {
            statusText.Text = "文件里没有可识别的 addVelo(...) / addVeloTween(...) 行。";
            return;
        }
        VsmSvFile.Clear(chart, modName);
        chart.Mods.AddRange(parsed);
        Commit();
        RefreshFromChart(-1);
        statusText.Text = $"已导入 {parsed.Count} 段 {modName} SV（替换原有 {modName} 段；时间单位 ms）。";
    }

    private async Task ExportVsvAsync()
    {
        if (chart == null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        var sv = VsmSvFile.Collect(chart, modName);
        if (sv.Count == 0)
        {
            statusText.Text = "当前没有可导出的 SV 段。";
            return;
        }
        var type = new FilePickerFileType("vivid/stasis Custom Gimmicks SV (.vsv)") { Patterns = ["*.vsv"] };
        IStorageFile? file;
        try
        {
            file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出 .vsv（Custom Gimmicks 模组读取）",
                SuggestedFileName = (string.IsNullOrWhiteSpace(chart.Name) ? "vsm" : chart.Name) + ".vsv",
                DefaultExtension = "vsv",
                FileTypeChoices = [type],
                SuggestedFileType = type,
                ShowOverwritePrompt = true
            });
        }
        catch (Exception ex)
        {
            statusText.Text = "打开保存对话框失败：" + ex.Message;
            return;
        }
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!path.EndsWith(".vsv", StringComparison.OrdinalIgnoreCase)) path += ".vsv";
        try
        {
            await File.WriteAllTextAsync(path, VsmSvFile.WriteVsv(chart, modName), new System.Text.UTF8Encoding(false));
            statusText.Text = $"已导出 {sv.Count} 段 .vsv：{path}" +
                              "（仅 vivid/stasis 的 Custom Gimmicks 模组读取；4KSP 本体请用 .vsm velocity 段）";
        }
        catch (Exception ex)
        {
            statusText.Text = "导出失败：" + ex.Message;
        }
    }
}
