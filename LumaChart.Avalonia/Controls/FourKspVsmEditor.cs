using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LumaChart.Application.Editing;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// 4KSPSV → "VSM 效果与脚本": writes note effects (yoffset / notealp / noterot ...),
/// per-lane scroll (scrollind0..6), proxy transforms, clipping, opacity, post
/// processing and filter modifiers, plus the full VSM raw script editor that used
/// to live in the Note inspector. The SV (velocity / scrollspeed) list stays in
/// <see cref="FourKspSvPanel"/>; both write the same Vivid.VsmRaw document field.
/// </summary>
internal sealed class FourKspVsmEditor : UserControl
{
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));
    private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#D39A88"));
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] Categories =
    [
        "全部", "音符类", "分轨流速", "代理变换", "裁剪", "透明度", "后期", "滤镜", "其他"
    ];

    private static readonly Dictionary<string, string[]> CategoryMods = new(StringComparer.Ordinal)
    {
        ["音符类"] = ["yoffset", "notealp", "noterot", "driven", "wave", "beat", "freeze", "drawdist", "boost_distance", "boost_time"],
        ["分轨流速"] = ["scrollspeed", "velocity", "scrollind0", "scrollind1", "scrollind2", "scrollind3", "scrollind4", "scrollind5", "scrollind6"],
        ["代理变换"] =
        [
            "prx", "prxb", "prxc", "prxd", "pry", "pryb", "pryc", "pryd", "przm", "przmb", "przmc",
            "przx", "prrx", "przy", "prry", "prsx", "prrz", "prrzb", "pra", "prvib", "spinradius", "spinx", "spiny"
        ],
        ["裁剪"] =
        [
            "prct", "prcb", "prcl", "prcr", "shct", "shcb", "shcl", "shcr", "shft", "shfb", "shfl", "shfr",
            "shxs", "shxp", "shxa", "shys", "shyp", "shya"
        ],
        ["透明度"] = ["uialpha", "notealp", "bgalph", "scorealph", "noteoverlayalp", "holdoverlayalpha", "cover1", "cover2", "cover3"],
        ["后期"] = ["fx_contrast", "fx_glow", "fx_particleglow", "fx_film", "fx_chroma_distort", "enable_hue", "enable_posterize", "hom"],
        ["滤镜"] =
        [
            "gray", "bloom", "fx_underwater", "fx_hue_hue", "fx_hue_saturation", "fx_edge", "fx_posterize", "fx_posterize_vis",
            "fx_twirl", "fx_zoom", "fx_red", "fx_colorise_intensity", "fx_colorise_col_rgb", "fish", "barrel", "barrel2",
            "hdistort", "vig", "abx", "aby", "aberamp", "abberationxamp", "abberationyamp", "glitchamp", "glitchoffset",
            "uhnoise", "static", "wflash", "rainbow", "sides", "shadermode"
        ]
    };

    private readonly Func<EditorSession?> sessionProvider;
    private readonly Func<double> currentBeatProvider;
    private readonly double fontScale;
    private readonly Action? onChanged;
    private readonly VsmSvCurveSurface curve = new();
    private readonly LumaComboBox categoryCombo = new();
    private readonly LumaComboBox modCombo = new();
    private readonly TextBox customNameBox = new();
    private readonly LumaComboBox easingCombo = new();
    private readonly TextBox startBeatBox = new();
    private readonly TextBox durationBox = new();
    private readonly TextBox value1Box = new();
    private readonly TextBox value2Box = new();
    private readonly TextBox proxyBox = new();
    private readonly TextBox proxiesBox = new();
    private readonly TextBox rawVsmBox = new();
    private readonly TextBox rawReplacementBox = new();
    private readonly ListBox list = new();
    private readonly ObservableCollection<string> items = [];
    private readonly TextBlock summaryText = new();
    private readonly TextBlock selectedText = new();
    private readonly TextBlock statusText = new();
    private readonly TextBlock hintText = new();
    private readonly TextBlock rawStatusText = new();
    private readonly StackPanel editorHost = new();
    private readonly List<string> easingItems = [.. VsmCatalog.Easings];
    private readonly List<VsmMod> mods = [];
    private readonly Button addButton;
    private readonly Button updateButton;
    private readonly Button deleteButton;
    private readonly Button takeRedlineButton;
    private readonly Button useCustomButton;
    private readonly Button applyRawButton;
    private readonly Button reloadRawButton;
    private readonly Expander rawExpander = new();
    private readonly CheckBox markersToggle;
    private readonly Button helpButton;
    private readonly Border helpPanel;
    private readonly CheckBox followRedlineToggle;
    private readonly EasingCurveSurface easingPreview = new();
    private readonly LumaComboBox helpCategoryCombo = new();
    private readonly TextBlock categoryDisplay = new();
    private readonly TextBlock modDisplay = new();
    private readonly TextBlock easingDisplay = new();
    private readonly TextBlock helpCategoryDisplay = new();
    private readonly TextBox referenceBox = new();
    private readonly TextBlock referenceStatusText = new();
    private readonly Button parseReferenceButton;
    private readonly Button addTemplateButton;
    private readonly List<ReferenceModRow> referenceRows = [];
    private sealed record ReferenceModRow(double Beat, double DurationBeats, string Easing, double Value1, double Value2,
        string ModName, int Proxy, int Repeat, double StepBeats);
    private readonly StackPanel helpBodyHost = new() { Spacing = 5 };
    private readonly ScrollViewer helpScroller = new();
    private const string HelpGeneral = "通用规则";
    private const string HelpAccel = "变速手法（加速 / 倒退 / 缓速）";
    private const string HelpEasing = "缓动曲线图例";
    private const string HelpOther = "其他";
    private const string HelpPlaytest = "试玩支持";
    private static readonly string[] HelpCategories =
        [HelpGeneral, HelpAccel, "音符类", "分轨流速", "代理变换", "裁剪", "透明度", "后期", "滤镜", HelpOther, HelpPlaytest, HelpEasing];

    private EditorSession? hookedSession;
    private VsmChart? chart;
    private TimingMap timing = new([]);
    private string? lastRawText;
    private double currentBeat;
    private double maxBeat = 16;
    private double maxMilliseconds = 20000;
    private bool loading;
    private bool busy;
    private int selectedIndex = -1;
    private string selectedModName = "yoffset";

    private VsmMod? SelectedMod =>
        selectedIndex >= 0 && selectedIndex < mods.Count ? mods[selectedIndex] : null;

    internal FourKspVsmEditor(
        Func<EditorSession?> sessionProvider,
        Func<double> currentBeatProvider,
        double fontScale,
        Action? onChanged = null,
        Func<bool>? getMarkersVisible = null,
        Action<bool>? setMarkersVisible = null)
    {
        this.sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
        this.currentBeatProvider = currentBeatProvider ?? throw new ArgumentNullException(nameof(currentBeatProvider));
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        this.onChanged = onChanged;
        AutomationProperties.SetAutomationId(this, "Inspector.KspVsm.Root");

        addButton = MakeButton("＋ 添加", "Inspector.KspVsm.Add");
        updateButton = MakeButton("更新所选", "Inspector.KspVsm.Update");
        deleteButton = MakeButton("删除所选", "Inspector.KspVsm.Delete");
        takeRedlineButton = MakeButton("红线", "Inspector.KspVsm.TakeRedline");
        useCustomButton = MakeButton("用此名", "Inspector.KspVsm.UseCustomName");
        applyRawButton = MakeButton("应用 VSM 脚本", "Inspector.KspVsm.ApplyRaw");
        reloadRawButton = MakeButton("重新读取", "Inspector.KspVsm.ReloadRaw");
        addButton.Click += (_, _) => AddMod();
        updateButton.Click += (_, _) => UpdateSelected();
        deleteButton.Click += (_, _) => DeleteSelected();
        takeRedlineButton.Click += (_, _) => TakeRedline();
        useCustomButton.Click += (_, _) => UseCustomModName();
        applyRawButton.Click += (_, _) => ApplyRawScript();
        reloadRawButton.Click += (_, _) => SyncFromSession(force: true);

        markersToggle = new CheckBox
        {
            Content = "显示 SV / FX 区间标记（时间轴右侧，点击跳转到此页）",
            FontSize = 10.5 * this.fontScale,
            IsChecked = getMarkersVisible?.Invoke() ?? true
        };
        AutomationProperties.SetAutomationId(markersToggle, "Inspector.KspVsm.ShowTimelineMarkers");
        markersToggle.IsCheckedChanged += (_, _) =>
        {
            if (!loading) setMarkersVisible?.Invoke(markersToggle.IsChecked == true);
        };

        followRedlineToggle = new CheckBox
        {
            Content = "起始拍跟随红线（红线移动时自动更新）",
            FontSize = 10.5 * this.fontScale,
            IsChecked = true
        };
        AutomationProperties.SetAutomationId(followRedlineToggle, "Inspector.KspVsm.FollowRedline");
        followRedlineToggle.IsCheckedChanged += (_, _) =>
        {
            if (loading) return;
            if (followRedlineToggle.IsChecked == true)
            {
                startBeatBox.Text = FormatBeat(currentBeat);
            }
            else if (SelectedMod is { } selected)
            {
                startBeatBox.Text = FormatBeat(BeatOf(selected.Time));
            }
        };

        parseReferenceButton = MakeButton("识别并填入字段", "Inspector.KspVsm.ParseReference");
        addTemplateButton = MakeButton("按模板加入（起始拍起）", "Inspector.KspVsm.AddTemplate");
        parseReferenceButton.Click += (_, _) => ParseReference(fillFields: true);
        addTemplateButton.Click += (_, _) => AddReferenceTemplate();

        helpButton = MakeButton("帮助：VSM 效果详解（按分类）", "Inspector.KspVsm.HelpToggle");
        helpCategoryCombo.ItemsSource = HelpCategories;
        helpCategoryCombo.SelectedIndex = 0;
        helpCategoryCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(helpCategoryCombo);
        AutomationProperties.SetAutomationId(helpCategoryCombo, "Inspector.KspVsm.HelpCategory");
        helpCategoryCombo.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            loading = true;
            try
            {
                PopulateHelp(helpCategoryCombo.SelectedItem as string ?? HelpGeneral);
                ForceComboRefresh(helpCategoryCombo);
            }
            finally
            {
                loading = false;
            }
            UpdateComboDisplays();
        };
        helpScroller.MaxHeight = 400;
        helpScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        helpScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        helpScroller.Content = helpBodyHost;
        var helpRoot = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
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
            Padding = new Thickness(6, 6),
            Child = helpRoot
        };
        AutomationProperties.SetAutomationId(helpPanel, "Inspector.KspVsm.HelpPanel");
        helpButton.Click += (_, _) =>
        {
            helpPanel.IsVisible = !helpPanel.IsVisible;
            if (helpPanel.IsVisible) PopulateHelp(helpCategoryCombo.SelectedItem as string ?? HelpGeneral);
        };

        Content = BuildContent();
        RebuildModChoices();
        PopulateHelp(HelpGeneral);
        UpdateComboDisplays();
    }

    internal void SetTimelineMarkersVisible(bool visible)
    {
        if (markersToggle.IsChecked == visible) return;
        loading = true;
        markersToggle.IsChecked = visible;
        loading = false;
    }

    internal void SyncFromSession(bool force = false)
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
                lastRawText = null;
                editorHost.IsEnabled = false;
                applyRawButton.IsEnabled = false;
                reloadRawButton.IsEnabled = session != null;
                ModsListUi();
                summaryText.Text = "VSM 效果编辑仅在 4KSP 谱面可用。";
                hintText.Text = session == null
                    ? "没有活动谱面。"
                    : "当前不是 4KSP 谱面：先在标题栏转为 4KSP 或打开 4KSP MCZ。";
                curve.SetCurve(null, 1, 0, hint: "当前不是 4KSP 谱面");
                rawVsmBox.Text = "";
                rawStatusText.Text = "";
                return;
            }
            var raw = session!.Document.Vivid!.VsmRaw ?? "";
            if (!force && chart != null && raw == lastRawText)
            {
                UpdateRange(session.Document);
                UpdateCurve();
                return;
            }
            timing = new TimingMap(session.Document.Timing);
            lastRawText = raw;
            chart = VsmText.Parse(raw, timing, "vsm");
            UpdateRange(session.Document);
            var editable = !session.IsReadOnly && session.CanEditNotes;
            editorHost.IsEnabled = editable;
            applyRawButton.IsEnabled = editable;
            reloadRawButton.IsEnabled = true;
            hintText.Text = "只写 VSM 的 mod 行；!obj / !comment / !text / !ct 等指令原样保留。" +
                            "代理类 mod（prx / pry / przm / pra / prc* / shc*…）需要 proxy ≥ 0 并设置代理数；" +
                            "音符 / 分轨 / 后期 / 滤镜等全局 mod 用 proxy -1。";
            rawVsmBox.Text = raw.Replace("\r\n", "\n");
            RefreshModList();
            rawStatusText.Text = editable ? "原始脚本：修改后点「应用 VSM 脚本」写回（Ctrl+Z 可撤销）。" : "当前谱面为只读。";
        }
        finally
        {
            loading = false;
            UpdateComboDisplays();
        }
    }

    /// <summary>Called when the user switches to the script section so external edits are visible.</summary>
    internal void ReloadRawText()
    {
        var session = sessionProvider();
        if (session == null) return;
        var raw = session.Document.Vivid?.VsmRaw ?? "";
        if (raw != lastRawText || chart == null) SyncFromSession(force: true);
        else rawVsmBox.Text = raw.Replace("\r\n", "\n");
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSessionChanged(sender, e));
            return;
        }
        if (busy || loading || !IsVisible) return;
        var session = sessionProvider();
        if (session == null) return;
        var ok = session.Document.IsVivid4Ksp && session.Document.Vivid != null;
        var raw = ok ? session.Document.Vivid!.VsmRaw ?? "" : "";
        if (ok && raw == lastRawText && chart != null)
        {
            UpdateRange(session.Document);
            return;
        }
        SyncFromSession(force: true);
    }

    // ------------------------------------------------------------------ layout
    private Control BuildContent()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 2, 0, 8) };
        body.Children.Add(new TextBlock
        {
            Text = "VSM 效果：音符类 / 分轨流速 / 代理变换 / 裁剪 / 透明度 / 后期 / 滤镜；下方可编辑完整 VSM 原始脚本。",
            Foreground = MutedBrush, FontSize = 10 * fontScale, TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(markersToggle);
        body.Children.Add(helpButton);
        body.Children.Add(helpPanel);

        body.Children.Add(new TextBlock
        {
            Text = "参考栏：把帮助里的 VSM 示例（或模板行）复制到这里 →「识别并填入字段」识别各列；设好起始拍后「按模板加入」把全部行按原始拍间隔加入（多行模板）。",
            Foreground = MutedBrush, FontSize = 10 * fontScale, TextWrapping = TextWrapping.Wrap
        });
        referenceBox.AcceptsReturn = true;
        referenceBox.TextWrapping = TextWrapping.NoWrap;
        referenceBox.MinHeight = 62;
        referenceBox.MaxHeight = 110;
        referenceBox.FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace");
        referenceBox.FontSize = 11;
        referenceBox.PlaceholderText = "例如：\n743,1,linear,1,1.4,velocity,-1\n744,3,linear,1.4,1,velocity,-1";
        AutomationProperties.SetAutomationId(referenceBox, "Inspector.KspVsm.Reference");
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
        referenceStatusText.Text = "参考栏为空：可从帮助的示例卡片点「复制到参考栏」。";
        body.Children.Add(referenceStatusText);

        categoryCombo.ItemsSource = Categories;
        categoryCombo.SelectedIndex = 0;
        categoryCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(categoryCombo);
        AutomationProperties.SetAutomationId(categoryCombo, "Inspector.KspVsm.Category");
        categoryCombo.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            RebuildModChoices();
            RefreshModList();
            loading = true;
            try { ForceComboRefresh(categoryCombo); }
            finally { loading = false; }
            UpdateComboDisplays();
        };
        body.Children.Add(Field("分类", WrapCombo(categoryCombo, categoryDisplay)));

        modCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(modCombo);
        modCombo.MaxDropDownHeight = 240;
        AutomationProperties.SetAutomationId(modCombo, "Inspector.KspVsm.ModName");
        modCombo.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            if (modCombo.SelectedItem is string name)
            {
                selectedModName = name;
                statusText.Text = $"将写入 mod: {name}";
            }
            loading = true;
            try { ForceComboRefresh(modCombo); }
            finally { loading = false; }
            UpdateComboDisplays();
        };
        body.Children.Add(Field("mod 名（新增/改类型用）", WrapCombo(modCombo, modDisplay)));

        var customRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        customNameBox.MinHeight = 26;
        customNameBox.FontSize = 11.5;
        customNameBox.PlaceholderText = "自定义 mod 名（如 textalp_0）";
        AutomationProperties.SetAutomationId(customNameBox, "Inspector.KspVsm.CustomName");
        customRow.Children.Add(customNameBox);
        Grid.SetColumn(useCustomButton, 1);
        customRow.Children.Add(useCustomButton);
        body.Children.Add(customRow);

        AutomationProperties.SetAutomationId(curve, "Inspector.KspVsm.Curve");
        body.Children.Add(curve);
        summaryText.Foreground = MutedBrush;
        summaryText.FontSize = 10 * fontScale;
        summaryText.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(summaryText);

        list.Background = new SolidColorBrush(Color.Parse("#12161A"));
        list.BorderBrush = StrokeBrush;
        list.BorderThickness = new Thickness(1);
        list.Height = 190;
        list.ItemsSource = items;
        list.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            selectedIndex = list.SelectedIndex;
            if (!SyncCategoryComboToSelectedMod())
            {
                LoadFieldsFromSelection();
                UpdateCurve();
                UpdateButtons();
            }
        };
        AutomationProperties.SetAutomationId(list, "Inspector.KspVsm.List");
        body.Children.Add(list);

        editorHost.Spacing = 8;
        BuildEditor(editorHost);
        body.Children.Add(editorHost);

        rawExpander.Header = "VSM 原始脚本（!obj / !comment / !text / !ct；整表编辑）";
        rawExpander.HorizontalAlignment = HorizontalAlignment.Stretch;
        rawExpander.IsExpanded = false;
        AutomationProperties.SetAutomationId(rawExpander, "Inspector.KspVsm.RawExpander");
        var rawPanel = new StackPanel { Spacing = 6 };
        rawPanel.Children.Add(new TextBlock
        {
            Text = "每行：起始拍,持续拍数,缓动,值1,值2,mod名,代理（拍为 0 起，与 .vsm 一致）；" +
                   "重复段：开始:结束:步长,... 或 开始(:结束:步长),...；值1 写 _ 为空、573613 为续接上一值。" +
                   "整表修改后点「应用 VSM 脚本」，导出 4KSP MCZ 时写入 .vsm。",
            Foreground = MutedBrush, FontSize = 10 * fontScale, TextWrapping = TextWrapping.Wrap
        });
        rawVsmBox.AcceptsReturn = true;
        rawVsmBox.TextWrapping = TextWrapping.NoWrap;
        rawVsmBox.MinHeight = 260;
        rawVsmBox.FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace");
        rawVsmBox.FontSize = 11;
        AutomationProperties.SetAutomationId(rawVsmBox, "Inspector.KspVsm.RawScript");
        rawPanel.Children.Add(rawVsmBox);
        var rawButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        applyRawButton.Margin = new Thickness(0, 0, 5, 4);
        reloadRawButton.Margin = new Thickness(0, 0, 5, 4);
        rawButtons.Children.Add(applyRawButton);
        rawButtons.Children.Add(reloadRawButton);
        rawPanel.Children.Add(rawButtons);
        rawExpander.Content = rawPanel;
        rawExpander.Expanded += (_, _) => ReloadRawText();
        body.Children.Add(rawExpander);
        rawStatusText.Foreground = AccentBrush;
        rawStatusText.FontSize = 10 * fontScale;
        rawStatusText.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(rawStatusText);

        hintText.Foreground = MutedBrush;
        hintText.FontSize = 10 * fontScale;
        hintText.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(hintText);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0),
            Content = body
        };
        statusText.Foreground = AccentBrush;
        statusText.FontSize = 10.5 * fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.Text = "还没有读取谱面。";
        var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 8), Children = { statusText } };
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(10, 8, 10, 0) };
        root.Children.Add(scroll);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        return new Border
        {
            Background = PanelBrush, BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(0, 1, 0, 0), Child = root
        };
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
        var durField = Field("结束拍（拍到拍）", durationBox);
        Grid.SetColumn(durField, 2);
        grid.Children.Add(startField);
        grid.Children.Add(durField);
        panel.Children.Add(grid);

        var values = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        values.Children.Add(Field("值1", value1Box));
        var v2Field = Field("值2", value2Box);
        Grid.SetColumn(v2Field, 2);
        values.Children.Add(v2Field);
        panel.Children.Add(values);

        var proxyGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        proxyGrid.Children.Add(Field("代理索引（-1 = 全局）", proxyBox));
        var proxiesField = Field("VSM 代理总数", proxiesBox);
        Grid.SetColumn(proxiesField, 2);
        proxyGrid.Children.Add(proxiesField);
        panel.Children.Add(proxyGrid);

        easingCombo.ItemsSource = easingItems;
        easingCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(easingCombo);
        easingCombo.MaxDropDownHeight = 220;
        AutomationProperties.SetAutomationId(easingCombo, "Inspector.KspVsm.Easing");
        easingCombo.SelectionChanged += (_, _) =>
        {
            if (easingCombo.SelectedItem is string selectedEasing)
                easingPreview.EasingName = selectedEasing;
            UpdateComboDisplays();
        };
        panel.Children.Add(Field("缓动（时长 > 0 时生效）", WrapCombo(easingCombo, easingDisplay)));
        AutomationProperties.SetAutomationId(easingPreview, "Inspector.KspVsm.EasingPreview");
        panel.Children.Add(easingPreview);

        foreach (var box in new[] { startBeatBox, durationBox, value1Box, value2Box, proxyBox, proxiesBox })
        {
            StyleInput(box);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        AutomationProperties.SetAutomationId(startBeatBox, "Inspector.KspVsm.StartBeat");
        AutomationProperties.SetAutomationId(durationBox, "Inspector.KspVsm.EndBeat");
        startBeatBox.PlaceholderText = "起始拍 如 234,1/2";
        durationBox.PlaceholderText = "结束拍 如 235,1/4";
        AutomationProperties.SetAutomationId(value1Box, "Inspector.KspVsm.Value1");
        AutomationProperties.SetAutomationId(value2Box, "Inspector.KspVsm.Value2");
        AutomationProperties.SetAutomationId(proxyBox, "Inspector.KspVsm.Proxy");
        AutomationProperties.SetAutomationId(proxiesBox, "Inspector.KspVsm.Proxies");
        durationBox.Text = "1";
        value1Box.Text = "0";
        value2Box.Text = "1";
        proxyBox.Text = "-1";
        proxiesBox.Text = "0";
        easingCombo.SelectedItem = "linear";
        easingPreview.EasingName = "linear";

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { addButton, updateButton, deleteButton })
        {
            b.Margin = new Thickness(0, 0, 5, 4);
            buttons.Children.Add(b);
        }
        panel.Children.Add(buttons);

        selectedText.Foreground = MutedBrush;
        selectedText.FontSize = 10 * fontScale;
        selectedText.TextWrapping = TextWrapping.Wrap;
        selectedText.Text = "尚未选择 mod。";
        panel.Children.Add(selectedText);
    }

    private Control Field(string label, Control input)
    {
        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(new TextBlock
        {
            Text = label, Foreground = MutedBrush, FontSize = 10 * fontScale, TextWrapping = TextWrapping.Wrap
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
            Content = text, Foreground = TextBrush,
            Background = new SolidColorBrush(Color.Parse("#232B30")), BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 3), FontSize = 11 * fontScale, MinHeight = 26
        };
        AutomationProperties.SetAutomationId(button, automationId);
        return button;
    }

    // ------------------------------------------------------------------ choices
    /// <summary>
    /// Wraps a ComboBox with a text overlay that always shows the current
    /// selection. Avalonia 12.1 keeps painting the old selection-box text when
    /// SelectedItem is changed programmatically (list row selection, automation,
    /// jumping to a mod), so the overlay guarantees the visible bar matches the
    /// real selection while the ComboBox underneath still owns the dropdown and
    /// hit testing.
    /// </summary>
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
        categoryDisplay.Text = categoryCombo.SelectedItem as string ?? "全部";
        modDisplay.Text = modCombo.SelectedItem as string ?? "";
        easingDisplay.Text = easingCombo.SelectedItem as string ?? "linear";
        helpCategoryDisplay.Text = helpCategoryCombo.SelectedItem as string ?? HelpGeneral;
    }

    /// <summary>
    /// Avalonia 12 can keep the old selection box text when SelectedItem /
    /// SelectedIndex is assigned programmatically (or by automation). Toggling
    /// ItemsSource forces the combo's display to re-read its selection while
    /// keeping the same selected value. Callers hold the loading guard so the
    /// re-fired SelectionChanged handlers do not run user actions.
    /// </summary>
    private static void ForceComboRefresh(ComboBox combo)
    {
        var source = combo.ItemsSource;
        var selected = combo.SelectedItem;
        var index = combo.SelectedIndex;
        combo.ItemsSource = null;
        combo.ItemsSource = source;
        combo.SelectedIndex = index;
        if (!Equals(combo.SelectedItem, selected)) combo.SelectedItem = selected;
    }

    private static string CategoryOf(string modName)
    {
        foreach (var (cat, names) in CategoryMods)
            if (names.Contains(modName, StringComparer.Ordinal)) return cat;
        return "其他";
    }

    private void RebuildModChoices()
    {
        var category = categoryCombo.SelectedItem as string ?? "全部";
        var names = new List<string>();
        void AddRange(IEnumerable<string> src)
        {
            foreach (var n in src) if (!names.Contains(n, StringComparer.Ordinal)) names.Add(n);
        }
        if (category == "全部")
        {
            foreach (var listNames in CategoryMods.Values) AddRange(listNames);
            AddRange(VsmCatalog.ModsForObject(chart?.Obj ?? "obj_base_gimmick").Select(c => c.Name));
            AddRange(VsmCatalog.AllModNames());
        }
        else if (CategoryMods.TryGetValue(category, out var curated))
        {
            AddRange(curated);
        }
        else
        {
            // 其他：base VSM catalog modifiers not listed in the curated categories.
            var known = CategoryMods.Values.SelectMany(x => x).ToHashSet(StringComparer.Ordinal);
            AddRange(VsmCatalog.ModsForObject(chart?.Obj ?? "obj_base_gimmick").Select(c => c.Name).Where(n => !known.Contains(n)));
            AddRange(VsmCatalog.AllModNames().Where(n => !known.Contains(n)));
        }
        loading = true;
        try
        {
            modCombo.ItemsSource = names;
            var preferredIndex = names.IndexOf(selectedModName);
            if (preferredIndex < 0 && names.Count > 0) preferredIndex = 0;
            modCombo.SelectedIndex = preferredIndex;
            modCombo.SelectedItem = preferredIndex >= 0 ? names[preferredIndex] : null;
            if (preferredIndex >= 0) selectedModName = names[preferredIndex];
        }
        finally
        {
            loading = false;
            UpdateComboDisplays();
        }
    }

    /// <summary>
    /// Selecting a mod row makes the 分类 box show that mod's category and
    /// filters the list to it while keeping the clicked row selected. Returns
    /// true when the list was refreshed (callers skip the normal field reload).
    /// </summary>
    private bool SyncCategoryComboToSelectedMod()
    {
        var mod = SelectedMod;
        if (mod == null) return false;
        var category = CategoryOf(mod.ModName);
        // notealp belongs to both 音符类 and 透明度; keep the current filter if it already shows the mod.
        var current = categoryCombo.SelectedItem as string ?? "全部";
        if (string.Equals(current, category, StringComparison.Ordinal) ||
            (CategoryMods.TryGetValue(current, out var shown) && shown.Contains(mod.ModName, StringComparer.Ordinal)))
            return false;
        loading = true;
        try
        {
            categoryCombo.SelectedItem = category;
            categoryCombo.SelectedIndex = Array.IndexOf(Categories, category);
        }
        finally
        {
            loading = false;
        }
        RebuildModChoices();
        RefreshModList(mod);
        loading = true;
        try { ForceComboRefresh(categoryCombo); }
        finally { loading = false; }
        UpdateComboDisplays();
        return true;
    }

    private void UseCustomModName()
    {
        var name = (customNameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            statusText.Text = "请输入自定义 mod 名。";
            return;
        }
        if (name.Contains(',') || name.Contains(':'))
        {
            statusText.Text = "mod 名不能包含逗号或冒号。";
            return;
        }
        var names = (modCombo.ItemsSource as IEnumerable<string> ?? []).ToList();
        if (!names.Contains(name, StringComparer.Ordinal)) names.Insert(0, name);
        loading = true;
        modCombo.ItemsSource = names;
        modCombo.SelectedItem = name;
        loading = false;
        selectedModName = name;
        statusText.Text = $"将写入 mod: {name}";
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
        foreach (var e in document.Timing) top = Math.Max(top, e.Beat.Value);
        foreach (var note in document.Notes)
        {
            top = Math.Max(top, note.Beat.Value);
            if (note.EndBeat is { } end) top = Math.Max(top, end.Value);
        }
        if (chart != null)
            foreach (var mod in chart.Mods) top = Math.Max(top, BeatOf(mod.EffectiveEnd));
        maxBeat = Math.Clamp(top + 1, 16, 5000);
        maxMilliseconds = MsOf(maxBeat);
    }

    private void ModsListUi()
    {
        loading = true;
        mods.Clear();
        items.Clear();
        list.ItemsSource = null;
        list.ItemsSource = items;
        selectedIndex = -1;
        loading = false;
        UpdateButtons();
        LoadFieldsFromSelection();
    }

    private void RefreshModList(VsmMod? preferred = null)
    {
        if (chart == null)
        {
            ModsListUi();
            return;
        }
        var selected = preferred ?? SelectedMod;
        var category = categoryCombo.SelectedItem as string ?? "全部";
        mods.Clear();
        foreach (var mod in chart.Mods.OrderBy(m => m.Time))
        {
            if (category != "全部" && CategoryOf(mod.ModName) != category) continue;
            mods.Add(mod);
        }
        items.Clear();
        for (var i = 0; i < mods.Count; i++) items.Add(ModLine(i, mods[i]));
        loading = true;
        list.ItemsSource = null;
        list.ItemsSource = items;
        if (selected != null) selectedIndex = mods.FindIndex(m => ReferenceEquals(m, selected));
        else selectedIndex = mods.Count > 0 ? 0 : -1;
        if (selectedIndex < 0 && mods.Count > 0) selectedIndex = 0;
        list.SelectedIndex = selectedIndex;
        loading = false;
        UpdateButtons();
        LoadFieldsFromSelection();
        UpdateCurve();
    }

    private string ModLine(int index, VsmMod mod)
    {
        var start = BeatOf(mod.Time);
        var end = BeatOf(mod.Time + Math.Max(0, mod.Duration));
        var proxy = mod.Proxy >= 0 ? $" P{mod.Proxy}" : "";
        var repeat = mod.IsRepeat ? $" ⟳×{mod.Repeat}" : "";
        return $"{index + 1:000} 拍 {start:0.###} (+{Math.Max(0, end - start):0.###})  " +
               $"{VsmText.FormatValue(mod.Value1)}→{VsmText.FormatValue(mod.Value2)}  {mod.ModName}{proxy}{repeat}  [{mod.Easing}]";
    }

    private void LoadFieldsFromSelection()
    {
        var mod = SelectedMod;
        loading = true;
        try
        {
            if (mod == null)
            {
                selectedText.Text = mods.Count == 0 ? "当前分类下没有 Mod。" : "选择一段 Mod 查看/修改。";
                return;
            }
            var start = BeatOf(mod.Time);
            var end = BeatOf(mod.Time + Math.Max(0, mod.Duration));
            // 起始拍默认跟随红线；取消「跟随红线」后才显示并编辑所选 mod 自己的起始拍。
            startBeatBox.Text = followRedlineToggle.IsChecked == true
                ? FormatBeat(currentBeat)
                : FormatBeat(start);
            durationBox.Text = FormatBeat(end);
            value1Box.Text = VsmText.FormatValue(mod.Value1);
            value2Box.Text = VsmText.FormatValue(mod.Value2);
            proxyBox.Text = mod.Proxy.ToString(CultureInfo.InvariantCulture);
            proxiesBox.Text = (chart?.Proxies ?? 0).ToString(CultureInfo.InvariantCulture);
            if (!easingItems.Contains(mod.Easing))
            {
                easingItems.Add(mod.Easing);
                easingCombo.ItemsSource = null;
                easingCombo.ItemsSource = easingItems;
            }
            var easingIndex = easingItems.IndexOf(mod.Easing);
            easingCombo.SelectedIndex = easingIndex;
            easingCombo.SelectedItem = mod.Easing;
            easingPreview.EasingName = mod.Easing;
            selectedModName = mod.ModName;
            var listNames = (modCombo.ItemsSource as IEnumerable<string> ?? []).ToList();
            if (!listNames.Contains(mod.ModName, StringComparer.Ordinal))
            {
                listNames.Insert(0, mod.ModName);
                modCombo.ItemsSource = listNames;
            }
            var modIndex = listNames.IndexOf(mod.ModName);
            modCombo.SelectedIndex = modIndex;
            modCombo.SelectedItem = mod.ModName;
            ForceComboRefresh(easingCombo);
            ForceComboRefresh(modCombo);
            UpdateComboDisplays();
            if (categoryCombo.SelectedItem is string chosen && chosen != "全部")
            {
                var modCategory = CategoryOf(mod.ModName);
                var belongsToChosen = CategoryMods.TryGetValue(chosen, out var chosenNames) &&
                                      chosenNames.Contains(mod.ModName, StringComparer.Ordinal);
                if (!belongsToChosen && !string.Equals(chosen, modCategory, StringComparison.Ordinal))
                {
                    categoryCombo.SelectedItem = modCategory;
                    categoryCombo.SelectedIndex = Array.IndexOf(Categories, modCategory);
                    ForceComboRefresh(categoryCombo);
                }
            }
            var repeat = mod.IsRepeat ? $"  ⟳×{mod.Repeat}（重复段保持私有字段）" : "";
            selectedText.Text = $"选中：{mod.ModName}  拍 {start:0.###} → {end:0.###}  " +
                                $"{VsmText.FormatValue(mod.Value1)}→{VsmText.FormatValue(mod.Value2)}  [{mod.Easing}]" +
                                (mod.Proxy >= 0 ? $"  Proxy {mod.Proxy}" : "  （全局）") + repeat;
        }
        finally
        {
            loading = false;
        }
    }

    private void UpdateButtons()
    {
        var mod = SelectedMod;
        var enabled = editorHost.IsEnabled && chart != null;
        addButton.IsEnabled = enabled;
        updateButton.IsEnabled = enabled && mod != null;
        deleteButton.IsEnabled = enabled && mod != null;
    }

    private void UpdateCurve()
    {
        if (chart == null)
        {
            curve.SetCurve(null, 1, 0, hint: "当前不是 4KSP 谱面");
            return;
        }
        var mod = SelectedMod;
        if (mod == null)
        {
            var all = new List<(double Beat, double Value)>();
            const int n = 160;
            for (var i = 0; i <= n; i++)
            {
                var beat = maxBeat * i / n;
                var state = VsmEvaluator.Evaluate(chart, MsOf(beat), m => m.ModName == VsmSvFile.VelocityModName);
                all.Add((beat, state.Get(VsmSvFile.VelocityModName, 1)));
            }
            curve.SetCurve(all, maxBeat, currentBeat, hint: "选择一段 Mod 查看它的值曲线（空选时显示 velocity 参考曲线）");
            summaryText.Text = $"{mods.Count} 个 mod（{categoryCombo.SelectedItem}） · 拍 0 – {VsmText.FormatNumber(maxBeat)} · 红线 {FormatBeat(currentBeat)}";
            return;
        }
        var startBeat = BeatOf(mod.Time);
        var endBeat = BeatOf(mod.EffectiveEnd);
        var span = Math.Max(0.25, endBeat - startBeat);
        var winStart = Math.Max(0, startBeat - span * 0.15);
        var winEnd = endBeat + span * 0.15;
        var width = winEnd - winStart;
        var samples = new List<(double Beat, double Value)>(66);
        const int count = 64;
        var sel = mod;
        for (var i = 0; i <= count; i++)
        {
            var beat = winStart + width * i / count;
            var state = VsmEvaluator.Evaluate(chart, MsOf(beat), m => ReferenceEquals(m, sel));
            samples.Add((beat - winStart, state.Get(sel.ModName, 1)));
        }
        double? selStart = null, selEnd = null;
        if (chart.Proxies >= 0)
        {
            selStart = startBeat - winStart;
            selEnd = Math.Max(startBeat, mod.Time + Math.Max(0, mod.Duration)) - winStart;
        }
        curve.SetCurve(samples, Math.Max(0.01, width), currentBeat - winStart, selStart, selEnd);
        summaryText.Text = $"选中 {mod.ModName}：拍 {startBeat:0.###} → {endBeat:0.###}（曲线为该 Mod 自身的值）";
    }

    // ------------------------------------------------------------------ actions
    private bool TryReadFields(out double startBeat, out double durationBeats, out double v1, out double v2)
    {
        startBeat = durationBeats = v1 = v2 = 0;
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
            statusText.Text = "结束拍不能早于起始拍；两者相同表示瞬时生效。";
            return false;
        }
        durationBeats = Math.Max(0, endBeat - startBeat);
        v1 = ParseValue(value1Box.Text);
        v2 = ParseValue(value2Box.Text);
        if (double.IsNaN(v1) && double.IsNaN(v2)) { v1 = 0; v2 = 0; }
        if ((!double.IsFinite(v1) && !double.IsNaN(v1)) || (!double.IsFinite(v2) && !double.IsNaN(v2)))
        {
            statusText.Text = "值1 / 值2 需要是数字、_ 或 573613。";
            return false;
        }
        if (double.IsNaN(v1)) v1 = double.NaN;
        if (double.IsNaN(v2)) v2 = double.NaN;
        if (!int.TryParse((proxyBox.Text ?? "").Trim(), NumberStyles.Integer, Inv, out var proxy) || proxy < -1 || proxy > 64)
        {
            statusText.Text = "代理索引需要是 -1 ~ 64 的整数。";
            return false;
        }
        if (!int.TryParse((proxiesBox.Text ?? "").Trim(), NumberStyles.Integer, Inv, out var proxies) || proxies < 0 || proxies > 64)
        {
            statusText.Text = "VSM 代理总数需要是 0 ~ 64 的整数。";
            return false;
        }
        return true;
    }

    private static double ParseValue(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t == "_") return double.NaN;
        return double.TryParse(t, NumberStyles.Float, Inv, out var v) && double.IsFinite(v) ? v : double.NaN;
    }

    private (int Proxy, int Proxies, string Easing) ReadChoiceFields()
    {
        int.TryParse((proxyBox.Text ?? "").Trim(), NumberStyles.Integer, Inv, out var proxy);
        int.TryParse((proxiesBox.Text ?? "").Trim(), NumberStyles.Integer, Inv, out var proxies);
        var easing = easingCombo.SelectedItem as string ?? "linear";
        return (Math.Clamp(proxy, -1, 64), Math.Clamp(proxies, 0, 64), easing);
    }

    private void AddMod()
    {
        if (chart == null) return;
        if (!TryReadFields(out var startBeat, out var durationBeats, out var v1, out var v2)) return;
        var (proxy, proxies, easing) = ReadChoiceFields();
        var name = selectedModName;
        if (string.IsNullOrWhiteSpace(name))
        {
            statusText.Text = "先选择 mod 名（或输入自定义名后点「用此名」）。";
            return;
        }
        var startMs = MsOf(startBeat);
        var durationMs = Math.Max(0, MsOf(startBeat + durationBeats) - startMs);
        var mod = new VsmMod
        {
            Time = startMs, Duration = durationMs, Repeat = 0, Step = 0, Easing = easing,
            Value1 = v1, Value2 = v2, ModName = name, Proxy = proxy
        };
        if (proxy >= 0) chart.Proxies = Math.Max(chart.Proxies, proxy + 1);
        chart.Mods.Add(mod);
        Commit(mod);
        statusText.Text = $"已添加 {name}：拍 {FormatBeat(startBeat)} (+{VsmText.FormatNumber(durationBeats)}) " +
                          $"{VsmText.FormatValue(v1)}→{VsmText.FormatValue(v2)} [缓动 {easing}]，Proxy {proxy}。";
    }

    private void UpdateSelected()
    {
        if (chart == null || SelectedMod == null)
        {
            statusText.Text = "先在列表中选中一个 Mod。";
            return;
        }
        if (!TryReadFields(out var startBeat, out var durationBeats, out var v1, out var v2)) return;
        var (proxy, proxies, easing) = ReadChoiceFields();
        var mod = SelectedMod;
        var name = selectedModName;
        if (string.IsNullOrWhiteSpace(name)) name = mod.ModName;
        var startMs = MsOf(startBeat);
        mod.Time = startMs;
        mod.Duration = Math.Max(0, MsOf(startBeat + durationBeats) - startMs);
        mod.Value1 = v1;
        mod.Value2 = v2;
        mod.Easing = easing;
        mod.ModName = name;
        mod.Proxy = proxy;
        chart.Proxies = Math.Max(proxies, proxy >= 0 ? proxy + 1 : 0);
        Commit(mod);
        statusText.Text = "已更新所选 Mod。";
    }

    private void DeleteSelected()
    {
        if (chart == null || SelectedMod == null) return;
        var mod = SelectedMod;
        if (!VsmSvFile.RemoveMod(chart, mod))
        {
            statusText.Text = "删除失败。";
            return;
        }
        Commit(null, keepIndex: true);
        statusText.Text = "已删除所选 Mod（其前面的指令行已保留）。";
    }

    private void TakeRedline()
    {
        currentBeat = Math.Max(0, currentBeatProvider());
        loading = true;
        try { followRedlineToggle.IsChecked = true; }
        finally { loading = false; }
        startBeatBox.Text = FormatBeat(currentBeat);
        statusText.Text = $"起始拍 = 当前红线拍 {startBeatBox.Text}（跟随红线）。";
    }

    /// <summary>Called by the editor whenever the red line (playhead) moves.</summary>
    internal void SetCurrentBeat(double beat)
    {
        if (!double.IsFinite(beat)) return;
        currentBeat = Math.Max(0, beat);
        if (followRedlineToggle.IsChecked == true && !startBeatBox.IsFocused)
            startBeatBox.Text = FormatBeat(currentBeat);
    }

    private void Commit(VsmMod? selectMod, bool keepIndex = false)
    {
        if (chart == null) return;
        var session = hookedSession ?? sessionProvider();
        if (session == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            statusText.Text = "当前谱面为只读或没有编辑权限，未写回。";
            return;
        }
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
            SyncFromSession(force: true);
            return;
        }
        lastRawText = text;
        rawVsmBox.Text = text.Replace("\r\n", "\n");
        UpdateRange(session.Document);
        RefreshModList();
        if (selectMod != null)
        {
            var idx = mods.FindIndex(m => ReferenceEquals(m, selectMod));
            if (idx >= 0)
            {
                loading = true;
                selectedIndex = idx;
                list.SelectedIndex = idx;
                loading = false;
                LoadFieldsFromSelection();
                UpdateCurve();
            }
        }
        else if (keepIndex)
        {
            foreach (var m in chart.Mods) UpdateRange(session.Document);
            RefreshModList();
        }
        onChanged?.Invoke();
    }

    /// <summary>
    /// Selects the VSM mod whose start beat is nearest to <paramref name="beat"/>
    /// (used when the user clicks a VSM side marker on the timeline).
    /// </summary>
    internal void SelectModNearBeat(double beat)
    {
        SyncFromSession();
        if (chart == null || chart.Mods.Count == 0) return;
        var target = chart.Mods.OrderBy(m => Math.Abs(BeatOf(m.Time) - beat)).First();
        var targetBeat = BeatOf(target.Time);
        loading = true;
        categoryCombo.SelectedIndex = 0;
        loading = false;
        RebuildModChoices();
        RefreshModList();
        var index = mods.FindIndex(m => ReferenceEquals(m, target));
        if (index < 0) return;
        loading = true;
        selectedIndex = index;
        list.SelectedIndex = index;
        loading = false;
        LoadFieldsFromSelection();
        UpdateCurve();
        list.ScrollIntoView(index);
        UpdateButtons();
        statusText.Text = $"已定位到拍 {targetBeat:0.###} 的 mod：{target.ModName}";
    }

    private static readonly (string Title, string Body)[] GeneralHelpSections =
    [
        ("行格式", "每行：起始拍,时长(拍),缓动,值1,值2,mod名,代理索引。.vsm 文件里的拍从 0 起；本页「起始拍」输入框与红线同编号，并默认跟随红线（十进制可直接填）。"),
        ("取值与时长", "时长 > 0：值1 → 值2 按缓动插值；时长 = 0：瞬时生效，取 值2。效果结束后保持最后的值，不会自动恢复——要恢复需再写一行把值改回原值。\n值1 写 573613 = 续接同一 mod（同代理）上一段的结束值；写 _ = 空值。"),
        ("重复段", "开始:结束:步长,... 或 开始(:结束:步长),...，例如 1:4:0.25 表示从第 1 拍起每 0.25 拍重复一次直到第 4 拍；每段时长沿用该行「时长」。"),
        ("缓动", "31 种：linear、in / out / inOut × Sine、Quad、Cubic、Quart、Quint、Expo、Circ、Back、Elastic、Bounce。切换缓动时下方会显示曲线预览，完整图例见「缓动曲线图例」页。"),
        ("代理 proxy", "全局 mod 填 -1；代理变换 / 裁剪类填 0..N-1，且 !proxies: N 的 N 要大于最大代理号+1（本页添加时自动补足）。同代理叠加：X/Y 相加、旋转相加、缩放相乘、不透明度相乘、裁剪 上/左 取 max、下/右 取 min，羽化与波浪取最后赋值。"),
        ("对象 !obj", "基础参数在 obj_base_gimmick 下生效；对象专属参数（多数滤镜、cover、剧情等）需要把「VSM 原始脚本」里的 !obj 改成对应对象（如 obj_angelstar_gimmick、obj_scarletdeath_gimmick，或 obj_custom_gimmick 的自定义着色器），否则不会生效。"),
    ];

    private static readonly (string Title, string Body)[] AccelHelpSections =
    [
        ("加速下落", "velocity / scrollspeed > 1：1.2–1.5 轻加速，2–4 强加速，音符更快落向判定线、间距拉开。例（MooN 谱面第 743–747 拍附近）：\n743,1,linear,1,1.4,velocity,-1\n744,3,linear,1.4,1,velocity,-1\n747.5,1,linear,1,1.4,velocity,-1\n748.5,3,linear,1.4,1,velocity,-1"),
        ("缓速拉长下落（拉长距离）", "velocity / scrollspeed < 1：0.4–0.9，越小越慢；同样时间窗内音符的视觉间距被拉长，像“慢镜头缓速下落”。例（MooN 开头）：\n3,1,linear,1,0.4,velocity,-1\n34,1,outSine,0.4,1,velocity,-1\n（1 拍内从 1 降到 0.4，保持到第 34 拍，再用 1 拍 outSine 回到 1。）\nMooN 中段还有 1→0.75 持续 10.5 拍再 1.5 拍 outCubic 回到 1 的长缓速段（756.5 拍起）。"),
        ("急停 / 滞空", "velocity = 0：音符视觉停住（判定与时间照常走）。例（MooN 第 554 拍）：\n554,3,linear,0,1,velocity,-1\n（3 拍内从 0 线性升回 1：急停后慢慢恢复下落。）"),
        ("快速倒退，然后下落", "把 velocity / scrollspeed 设为负值（如 -2 ~ -4）：滚动积分反向，音符快速向上倒退；随后把值写回正数 1，音符重新下落。例：\nX,0.5,outCubic,1,-3,velocity,-1\nX+0.5,0.5,outCubic,-3,1,velocity,-1\n注意：负值只在持续时间内倒流（可配合 0 做短暂停顿），必须回到正值才会重新下落；数值大小决定倒退速度。试玩里 velocity / scrollspeed 的负值倒流已按近似滚动积分支持。"),
        ("boost 倒退 / 拉长（MooN 的写法）", "MooN 用 boost_distance + boost_time 配合 velocity 变慢，做出“先被拉回/拉长，再下落”的感觉（784.43 拍附近）：\n784.43,1,outCubic,0,20,boost_distance,-1\n784.43,1,outCubic,500,500,boost_time,-1\n784.43,1,outCubic,1,0.75,velocity,-1\n785.43,2,linear,20,0,boost_distance,-1\n785.43,2,linear,0.75,1,velocity,-1\n（1 拍内 boost_distance 0→20、boost_time 设为 500ms，同时 velocity 降到 0.75 放慢；随后 2 拍内 boost_distance 回 0、velocity 回 1，音符恢复下落。）"),
        ("整体位移 / 大跳（yoffset）", "MooN 还用 yoffset 做全局视觉位移：617.4,3,inOutQuad,5000,0,yoffset,-1（3 拍内 5000→0）、623.4,1,linear,311,0,yoffset,-1（快速回弹）等。yoffset 影响全部音符的视觉 Y、不改判定位置；只想改下落节奏时优先用 velocity / scrollspeed。"),
        ("beat 抖动（重鼓点）的真实幅度", "MalodyV / vivid 的实际 X 偏移 = sin((音符时间 − 视觉时间)/60 + π/2) × beat值 × 0.01 × 11 × 交替符号 × 二次包络。包络按「当前拍 + 0.3」取小数：0–0.3 上升、0.3–0.7 下降、其余约 30% 时间不动；符号逐拍交替。也就是说 beat=80 在判定线上约 8.8px（不是 80px）——想达到 Luma 旧版那种强度需要把值设到约 200–700（例如 400 ≈ 44px）。例：\n104,0,linear,400,400,beat,-1\n105,0,linear,0,0,beat,-1"),
        ("4KSP 没有 jump：类 jump 写法", "jump（瞬时快进 n 毫秒）、scroll、hs 是 Malody .mc 的 Timing 效果，只属于 Key / RM 的 .mc；4KSP 的 .vsc/.vsm 不识别也不导出它们：Timing 表上的 jump/scroll/hs 在 4KSP 中无效（只有 BPM 生效），VSM 里写 jump 行同样被 MalodyV 与试玩忽略（文本会保留）。用 VSM 模拟：\n① 快进 jump：短促高速 velocity 脉冲，例如\n16,0.1,linear,20,1,velocity,-1\n（0.1 拍内 20→1 倍，额外滚动 ≈ 0.1×(20+1)/2−0.1 = 0.95 拍，约等于瞬移快进约 1 拍；额外滚动拍数 ≈ 时长 × (起速+终速)/2 − 时长）。\n② 回退 jump：负速度短脉冲，例如\n24,0.1,outCubic,-10,1,velocity,-1\n（短暂倒流后回到 1×，滚动坐标净回退）。\n③ 纯位移不变速：yoffset 瞬时位移，例如\n32,0,linear,300,300,yoffset,-1\n36,0,linear,0,0,yoffset,-1\n（第 32 拍瞬移、第 36 拍复位；只影响全谱视觉 Y、不改判定，数值缩放以试玩 / MalodyV 实测为准，从小值调）。\n120 BPM 时 1 拍 = 500 ms；想让偏移保持，就在后面的拍再写回 0。"),
    ];

    private static readonly (string Title, string Body)[] OtherHelpSections =
    [
        ("粒子（基础对象，proxy -1）", "pburstleft / pburstright：>0 时在屏幕左 / 右侧触发 N 次粒子爆发，随后自动归零；pburstspeed：爆发初速倍率；particlexpower / particleypower：粒子每帧横 / 纵速度；parttimer：粒子计时（仅 astellion）。"),
        ("剧情・故事板（对象专属）", "textalp_N：第 N 段文字透明度 0–1；textX_N / textY_N：文字位置；textsep_N：字间距/行距；jumpto_：剧情跳转目标段；video：背景视频显隐 0/1；sg_endblip / sg_endblip_destroy：段落结束提示层 / 销毁；cover1–3：立绘 / 遮罩显隐。文字内容在 !text / !ct 段或包内 *_text_N.txt。"),
        ("对象专属参数", "各 obj_*_gimmick 的自定义参数（如 obj_custom_gimmick 的 slash_anycol、ditortedBG_alp、set_slash_col、posx / posy / vib 等）只在 !obj 指向对应对象且其 gimmick / 着色器读取该名称时生效；未公开语义的只保存数值并导出。"),
    ];

    private static readonly (string Title, string Body)[] PlaytestHelpSections =
    [
        ("已近似渲染", "velocity / scrollspeed 滚动积分（含负值倒流）、scrollind0–6、yoffset、notealp、noterot、driven、wave、beat、freeze、drawdist；代理的平移 / 缩放 / 旋转 / 斜切 / 不透明度 / 裁剪；屏幕效果 fx_contrast、fx_glow / bloom、wflash、fx_red、gray、vig、static / glitchamp / glitchoffset / fx_film（噪点与故障条带）。"),
        ("仅保存数值与导出（试玩未渲染）", "fx_underwater、fx_hue_*、fx_posterize、fx_twirl、fx_zoom、fx_edge、fx_colorise_*、fx_chroma_distort、fish / barrel / hdistort、abx / aby / aberamp、fx_particleglow、粒子类、shx* 着色器波浪、boost_distance / boost_time、剧情文字 / CG / 视频 / 对话等。实际游玩效果以 vivid/stasis 或 MalodyV 4KSP 运行时为准。"),
    ];

    private Control HelpCard(string? title, string body, string? footer = null)
    {
        var panel = new StackPanel { Spacing = 2 };
        if (!string.IsNullOrEmpty(title))
            panel.Children.Add(new TextBlock
            {
                Text = title, FontSize = 11, FontWeight = FontWeight.SemiBold,
                Foreground = TextBrush, TextWrapping = TextWrapping.Wrap
            });
        panel.Children.Add(new TextBlock
        {
            Text = body, FontSize = 10.3, Foreground = MutedBrush,
            TextWrapping = TextWrapping.Wrap, LineHeight = 15.5
        });
        if (!string.IsNullOrEmpty(footer))
            panel.Children.Add(new TextBlock
            {
                Text = footer, FontSize = 9.8, Foreground = AccentBrush,
                TextWrapping = TextWrapping.Wrap
            });
        var examples = ExtractReferenceLines(body);
        if (examples.Count > 0)
        {
            var copy = MakeButton($"复制到参考栏（{examples.Count} 行）", "Inspector.KspVsm.HelpCopyExample");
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

    private Control HelpModCard(string name)
    {
        var d = VsmCatalog.Describe(name);
        var proxy = VsmCatalog.RequiredProxy(name);
        var scope = proxy == -1 ? "全局 · proxy -1" : proxy == 0 ? "需代理 · proxy 0..N-1" : "对象专属 · 视 !obj";
        var header = new WrapPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = name, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = AccentBrush
        });
        header.Children.Add(new TextBlock
        {
            Text = "  " + d.Title + "  [" + scope + "]", FontSize = 10, Foreground = MutedBrush
        });
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(header);
        panel.Children.Add(new TextBlock
        {
            Text = d.Description, FontSize = 10.3, Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap, LineHeight = 15.5
        });
        panel.Children.Add(new TextBlock
        {
            Text = "值：" + d.ValueHint, FontSize = 9.8, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap
        });
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1A2024")),
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(7, 4, 7, 5),
            Child = panel
        };
    }

    private void PopulateHelp(string category)
    {
        helpBodyHost.Children.Clear();
        if (category == HelpEasing)
        {
            helpBodyHost.Children.Add(HelpCard("缓动曲线图例",
                "横轴 = 时间 0 → 1，纵轴 = 进度 0 → 1；斜线为线性参考。Back / Elastic / Bounce 会越过 0 或 1 再回收（画到框外的部分会裁掉）。"));
            var legend = new EasingLegendSurface();
            AutomationProperties.SetAutomationId(legend, "Inspector.KspVsm.EasingLegend");
            helpBodyHost.Children.Add(legend);
            return;
        }
        IEnumerable<(string Title, string Body)> sections = category switch
        {
            HelpGeneral => GeneralHelpSections,
            HelpAccel => AccelHelpSections,
            HelpOther => OtherHelpSections,
            HelpPlaytest => PlaytestHelpSections,
            _ => []
        };
        foreach (var (title, body) in sections)
            helpBodyHost.Children.Add(HelpCard(title, body));
        if (CategoryMods.TryGetValue(category, out var names))
        {
            foreach (var name in names.Distinct(StringComparer.Ordinal))
                helpBodyHost.Children.Add(HelpModCard(name));
        }
    }

    private static readonly Regex NumericOrXBeat = new(
        @"^(?:[Xx](?:\s*([+-])\s*(\d+(?:\.\d+)?))?|([+-]?\d+(?:\.\d+)?))$", RegexOptions.Compiled);

    private static bool TryParseReferenceBeat(string token, out double beat)
    {
        beat = 0;
        var match = NumericOrXBeat.Match(token.Trim());
        if (!match.Success) return false;
        if (match.Groups[3].Success)
            return double.TryParse(match.Groups[3].Value, NumberStyles.Float, Inv, out beat) && double.IsFinite(beat);
        beat = 0;
        if (match.Groups[1].Success && double.TryParse(match.Groups[2].Value, NumberStyles.Float, Inv, out var offset))
            beat = match.Groups[1].Value == "-" ? -offset : offset;
        return true;
    }

    private static List<string> ExtractReferenceLines(string text)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimEnd(';', '；', '。', ' ');
            if (line.Length == 0 || line.StartsWith("!") || line.StartsWith("//")) continue;
            var parts = line.Split(',');
            if (parts.Length < 7) continue;
            if (!TryParseReferenceBeat(parts[0], out var beat)) continue;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, Inv, out var duration) ||
                !double.IsFinite(duration) || duration < 0) continue;
            var easing = parts[2].Trim();
            if (!VsmCatalog.Easings.Contains(easing, StringComparer.Ordinal)) continue;
            var v1 = parts[3].Trim();
            var v2 = parts[4].Trim();
            if (!IsReferenceValue(v1) || !IsReferenceValue(v2)) continue;
            var modName = parts[5].Trim();
            if (modName.Length == 0) continue;
            if (!int.TryParse(parts[6].Trim(), NumberStyles.Integer, Inv, out var proxy)) continue;
            if (proxy < -1 || proxy > 64) continue;
            result.Add(string.Create(CultureInfo.InvariantCulture,
                $"{beat.ToString("0.#####", Inv)},{duration.ToString("0.#####", Inv)},{easing},{v1},{v2},{modName},{proxy}"));
        }
        return result;
    }

    private static bool IsReferenceValue(string token)
    {
        var t = token.Trim();
        if (t.Length == 0 || t == "_") return true;
        return double.TryParse(t, NumberStyles.Float, Inv, out var v) && double.IsFinite(v);
    }

    private bool ParseReference(bool fillFields)
    {
        referenceRows.Clear();
        var lines = ExtractReferenceLines(referenceBox.Text ?? "");
        if (lines.Count == 0)
        {
            referenceStatusText.Text = "参考栏中没有识别到 VSM mod 行（格式：拍,时长,缓动,值1,值2,mod名,代理；也支持 X / X+0.5 占位拍）。";
            return false;
        }
        try
        {
            var map = new TimingMap([new TimingEvent { Beat = BeatPosition.Zero, Bpm = 120 }]);
            var synthetic = "!obj:obj_base_gimmick\n!proxies:64\n" + string.Join("\n", lines);
            var parsed = VsmText.Parse(synthetic, map, "ref");
            double BeatOfMs(double ms) => map.MillisecondsToBeat(Math.Max(0, ms)).Value;
            foreach (var mod in parsed.Mods.OrderBy(m => m.Time))
            {
                var beat = BeatOfMs(mod.Time);
                var endBeat = BeatOfMs(mod.Time + Math.Max(0, mod.Duration));
                var stepBeat = mod.IsRepeat ? BeatOfMs(mod.Time + mod.Step) - beat : 0;
                referenceRows.Add(new ReferenceModRow(
                    beat, Math.Max(0, endBeat - beat), mod.Easing, mod.Value1, mod.Value2,
                    mod.ModName, mod.Proxy, mod.Repeat, Math.Max(0, stepBeat)));
            }
        }
        catch (Exception exception)
        {
            referenceStatusText.Text = "参考栏解析失败：" + exception.Message;
            return false;
        }
        if (referenceRows.Count == 0)
        {
            referenceStatusText.Text = "参考栏中没有识别到有效的 VSM mod 行。";
            return false;
        }
        var first = referenceRows[0];
        var last = referenceRows[^1];
        var mods = string.Join("、", referenceRows.Select(r => r.ModName).Distinct(StringComparer.Ordinal).Take(4));
        referenceStatusText.Text = $"已识别 {referenceRows.Count} 行（拍 {first.Beat:0.###} → {last.Beat:0.###}，mod：{mods}）。";
        if (fillFields)
        {
            loading = true;
            try
            {
                // Fill the editor fields from the first recognized row (the other
                // template rows are kept for 「按模板加入」).
                FillFieldsFromReferenceRow(referenceRows[0], setStartBeat: true);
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

    private void FillFieldsFromReferenceRow(ReferenceModRow row, bool setStartBeat)
    {
        if (setStartBeat && followRedlineToggle.IsChecked != true)
            startBeatBox.Text = FormatBeat(row.Beat);
        durationBox.Text = VividBeatPoint.Format(row.Beat + row.DurationBeats);
        value1Box.Text = VsmText.FormatValue(row.Value1);
        value2Box.Text = VsmText.FormatValue(row.Value2);
        proxyBox.Text = row.Proxy.ToString(CultureInfo.InvariantCulture);
        proxiesBox.Text = Math.Max(chart?.Proxies ?? 0, row.Proxy + 1).ToString(CultureInfo.InvariantCulture);
        if (!easingItems.Contains(row.Easing))
        {
            easingItems.Add(row.Easing);
            easingCombo.ItemsSource = null;
            easingCombo.ItemsSource = easingItems;
        }
        easingCombo.SelectedIndex = easingItems.IndexOf(row.Easing);
        easingCombo.SelectedItem = row.Easing;
        easingPreview.EasingName = row.Easing;
        selectedModName = row.ModName;
        var listNames = (modCombo.ItemsSource as IEnumerable<string> ?? []).ToList();
        if (!listNames.Contains(row.ModName, StringComparer.Ordinal))
        {
            listNames.Insert(0, row.ModName);
            modCombo.ItemsSource = listNames;
        }
        modCombo.SelectedIndex = listNames.IndexOf(row.ModName);
        modCombo.SelectedItem = row.ModName;
        statusText.Text = $"参考模板：{row.ModName} {VsmText.FormatValue(row.Value1)}→{VsmText.FormatValue(row.Value2)} [{row.Easing}]";
    }

    private void AddReferenceTemplate()
    {
        if (chart == null || !ParseReference(fillFields: false))
        {
            if (chart == null) referenceStatusText.Text = "当前不是可编辑的 4KSP 谱面。";
            return;
        }
        var session = hookedSession ?? sessionProvider();
        if (session == null || session.IsReadOnly || !session.CanEditNotes)
        {
            referenceStatusText.Text = "当前谱面为只读或没有编辑权限，未加入。";
            return;
        }
        if (!WindowsBeatDisplayFormat.TryParse(startBeatBox.Text, out var parsedStart))
        {
            referenceStatusText.Text = "起始拍格式不对：可写 " + FormatBeat(0) + " 或十进制拍号。";
            return;
        }
        var anchorBeat = parsedStart.Value;
        try
        {
            var map = new TimingMap(session.Document.Timing);
            var document = session.Document;
            var current = VsmText.Parse(document.Vivid?.VsmRaw ?? "", map, "vsm");
            double MsOf(double beat) => map.BeatToMilliseconds(BeatPosition.FromDouble(Math.Max(0, beat)));
            var firstBeat = referenceRows[0].Beat;
            var added = new List<VsmMod>();
            foreach (var row in referenceRows)
            {
                var beat = anchorBeat + (row.Beat - firstBeat);
                var time = MsOf(beat);
                var duration = Math.Max(0, MsOf(beat + row.DurationBeats) - time);
                var step = row.Repeat > 1 && row.StepBeats > 0 ? Math.Max(0, MsOf(beat + row.StepBeats) - time) : 0;
                var mod = new VsmMod
                {
                    Time = time,
                    Duration = duration,
                    Step = step,
                    Repeat = row.Repeat,
                    Easing = row.Easing,
                    Value1 = row.Value1,
                    Value2 = row.Value2,
                    ModName = row.ModName,
                    Proxy = row.Proxy
                };
                if (row.Proxy >= 0) current.Proxies = Math.Max(current.Proxies, row.Proxy + 1);
                current.Mods.Add(mod);
                added.Add(mod);
            }
            current.Mods = current.Mods.OrderBy(m => m.Time).ToList();
            var text = VsmText.Serialize(current, map);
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
                referenceStatusText.Text = "写回未生效：当前谱面为只读或修改被拒绝。";
                return;
            }
            lastRawText = text;
            rawVsmBox.Text = text.Replace("\r\n", "\n");
            timing = map;
            chart = current;
            UpdateRange(session.Document);
            loading = true;
            try
            {
                categoryCombo.SelectedIndex = 0;
            }
            finally
            {
                loading = false;
            }
            RebuildModChoices();
            RefreshModList(added[0]);
            LoadFieldsFromSelection();
            UpdateCurve();
            UpdateButtons();
            referenceStatusText.Text = $"已按模板加入 {added.Count} 个 mod：起始拍 {FormatBeat(anchorBeat)}，拍跨度 {referenceRows[^1].Beat - firstBeat:0.###}（原始间隔与数据保留；Ctrl+Z 可撤销）。";
            statusText.Text = referenceStatusText.Text;
            onChanged?.Invoke();
        }
        catch (Exception exception)
        {
            referenceStatusText.Text = "按模板加入失败：" + exception.Message;
        }
    }

    private void ApplyRawScript()
    {
        var session = sessionProvider();
        if (session == null) return;
        if (session.IsReadOnly || !session.CanEditNotes)
        {
            rawStatusText.Text = "当前谱面为只读或没有编辑权限，未写回。";
            return;
        }
        var text = rawVsmBox.Text ?? "";
        // Validate that it parses; unknown lines are preserved as directives, so any text is accepted.
        var probe = VsmText.Parse(text, timing, "vsm");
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
            rawStatusText.Text = "写回未生效：当前谱面为只读或修改被拒绝。";
            return;
        }
        lastRawText = text;
        timing = new TimingMap(session.Document.Timing);
        chart = probe;
        UpdateRange(session.Document);
        RefreshModList();
        rawStatusText.Text = $"已应用 VSM 脚本：{probe.Mods.Count} 个 mod · obj {probe.Obj} · proxies {probe.Proxies}（Ctrl+Z 可撤销）。";
        onChanged?.Invoke();
    }
}
