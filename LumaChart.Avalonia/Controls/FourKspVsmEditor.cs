using System.Collections.ObjectModel;
using System.Globalization;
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
    private readonly ComboBox categoryCombo = new();
    private readonly ComboBox modCombo = new();
    private readonly TextBox customNameBox = new();
    private readonly ComboBox easingCombo = new();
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
        Action? onChanged = null)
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

        Content = BuildContent();
        RebuildModChoices();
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
        };
        body.Children.Add(Field("分类", categoryCombo));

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
        };
        body.Children.Add(Field("mod 名（新增/改类型用）", modCombo));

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
            LoadFieldsFromSelection();
            UpdateCurve();
            UpdateButtons();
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
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        var startRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        startRow.Children.Add(startBeatBox);
        Grid.SetColumn(takeRedlineButton, 1);
        startRow.Children.Add(takeRedlineButton);
        var startField = Field("起始拍（与红线同编号）", startRow);
        var durField = Field("时长（拍）", durationBox);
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
        panel.Children.Add(Field("缓动（时长 > 0 时生效）", easingCombo));

        foreach (var box in new[] { startBeatBox, durationBox, value1Box, value2Box, proxyBox, proxiesBox })
        {
            StyleInput(box);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        AutomationProperties.SetAutomationId(startBeatBox, "Inspector.KspVsm.StartBeat");
        AutomationProperties.SetAutomationId(durationBox, "Inspector.KspVsm.Duration");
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
        modCombo.ItemsSource = names;
        var preferred = names.Contains(selectedModName) ? selectedModName : names.FirstOrDefault();
        modCombo.SelectedItem = preferred;
        if (preferred != null) selectedModName = preferred;
        loading = false;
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
        WindowsBeatDisplayFormat.Format(BeatPosition.FromDouble(Math.Max(0, storedBeat)));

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

    private void RefreshModList()
    {
        if (chart == null)
        {
            ModsListUi();
            return;
        }
        var selected = SelectedMod;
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
            startBeatBox.Text = FormatBeat(start);
            durationBox.Text = VsmText.FormatNumber(Math.Max(0, end - start));
            value1Box.Text = VsmText.FormatValue(mod.Value1);
            value2Box.Text = VsmText.FormatValue(mod.Value2);
            proxyBox.Text = mod.Proxy.ToString(CultureInfo.InvariantCulture);
            proxiesBox.Text = (chart?.Proxies ?? 0).ToString(CultureInfo.InvariantCulture);
            if (!easingItems.Contains(mod.Easing)) easingItems.Add(mod.Easing);
            easingCombo.ItemsSource = null;
            easingCombo.ItemsSource = easingItems;
            easingCombo.SelectedItem = mod.Easing;
            selectedModName = mod.ModName;
            if (modCombo.ItemsSource is IEnumerable<string> names)
            {
                var listNames = names.ToList();
                if (!listNames.Contains(mod.ModName, StringComparer.Ordinal))
                {
                    listNames.Insert(0, mod.ModName);
                    modCombo.ItemsSource = listNames;
                }
            }
            modCombo.SelectedItem = mod.ModName;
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
        if (!WindowsBeatDisplayFormat.TryParse(startBeatBox.Text, out var parsed))
        {
            statusText.Text = "起始拍格式不对：可写 " + FormatBeat(0) + " 或十进制拍号。";
            return false;
        }
        startBeat = parsed.Value;
        if (!double.TryParse((durationBox.Text ?? "").Trim(), NumberStyles.Float, Inv, out durationBeats) ||
            !double.IsFinite(durationBeats) || durationBeats < 0)
        {
            statusText.Text = "时长（拍）需要是不小于 0 的数字。";
            return false;
        }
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
        startBeatBox.Text = FormatBeat(currentBeat);
        statusText.Text = $"起始拍 = 当前红线拍 {startBeatBox.Text}。";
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
