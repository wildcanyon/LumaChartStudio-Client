using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LumaChart.Application.Editing;
using LumaChart.Core.Effects;
using LumaChart.Core.Models;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// wildcanyonSV: C# port of the MalodyV Scroll Studio v1.4 Lua plugin (Scroll.lua),
/// living under the Timing inspector tab. It writes scroll / jump / hs Timing
/// effects for Key and RM charts, and translates pure-scroll templates to VSM
/// velocity points for 4KSP charts.
/// </summary>
internal sealed class WildcanyonSvPanel : UserControl
{
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));
    private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#D39A88"));
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record ParamDef(string Label, double Default);
    private sealed record TemplateDef(string Category, string Name, ParamDef[] Params, Action<WildcanyonTarget, double[]> Apply);

    private readonly Func<EditorSession?> sessionProvider;
    private readonly Func<double> currentBeatProvider;
    private readonly double fontScale;
    private readonly Action? onChanged;
    private readonly LumaComboBox categoryCombo = new();
    private readonly LumaComboBox templateCombo = new();
    private readonly StackPanel paramHost = new() { Spacing = 4 };
    private readonly TextBlock modeText = new();
    private readonly TextBlock rangeText = new();
    private readonly TextBlock statusText = new();
    private readonly TextBlock hintText = new();
    private readonly List<TextBox> paramBoxes = [];
    private readonly Button applyButton;
    private EditorSession? hookedSession;
    private TemplateDef? selectedTemplate;
    private bool syncing;

    private static readonly string[] Categories =
    [
        "1 基础曲线", "2 等距卡顿", "3 冲击", "4 三角曲线", "5 视觉特效",
        "6 谱面预制", "7 工具", "8 音符触发"
    ];

    internal WildcanyonSvPanel(
        Func<EditorSession?> sessionProvider,
        Func<double> currentBeatProvider,
        double fontScale,
        Action? onChanged = null)
    {
        this.sessionProvider = sessionProvider ?? throw new ArgumentNullException(nameof(sessionProvider));
        this.currentBeatProvider = currentBeatProvider ?? throw new ArgumentNullException(nameof(currentBeatProvider));
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        this.onChanged = onChanged;
        AutomationProperties.SetAutomationId(this, "Inspector.WildcanyonSv.Root");
        applyButton = MakeButton("应用到谱面", "Inspector.WildcanyonSv.Apply");
        applyButton.Click += (_, _) => ApplySelected();
        Content = BuildContent();
        RebuildTemplateList();
        SyncFromSession();
    }

    internal void SyncFromSession()
    {
        var session = sessionProvider();
        if (!ReferenceEquals(session, hookedSession))
        {
            if (hookedSession != null) hookedSession.Changed -= OnSessionChanged;
            hookedSession = session;
            if (hookedSession != null) hookedSession.Changed += OnSessionChanged;
        }
        UpdateInfo();
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSessionChanged(sender, e));
            return;
        }
        if (!IsVisible) return;
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var session = sessionProvider();
        if (session == null)
        {
            modeText.Text = "没有活动谱面。";
            rangeText.Text = "";
            applyButton.IsEnabled = false;
            return;
        }
        var document = session.Document;
        var mode = WildcanyonSvService.DetectMode(document);
        modeText.Text = mode switch
        {
            WildcanyonChartMode.Vivid4Ksp => "当前模式：4KSP（仅纯 scroll 模板 → VSM velocity）",
            WildcanyonChartMode.RmFree => "当前模式：RM Free（写 Timing scroll / jump / hs）",
            _ => "当前模式：Key（写 Timing scroll / jump / hs）"
        };
        var (a, b, fromNotes) = WildcanyonSvService.ResolveRange(session, currentBeatProvider());
        rangeText.Text = $"应用区间：拍 {a:0.###} → {b:0.###}（{(fromNotes ? "选中 Note 区间" : "当前红线 + 1 拍")}）";
        var editable = !session.IsReadOnly && session.CanEditTiming;
        applyButton.IsEnabled = editable;
        if (!editable) statusText.Text = "当前谱面为只读或没有编辑 Timing / Effect 的权限。";
    }

    // ------------------------------------------------------------------ UI
    private Control BuildContent()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 2, 0, 8) };
        body.Children.Add(new TextBlock
        {
            Text = "wildcanyonSV：MalodyV Scroll Studio v1.4 的移植（选模板 → 改参数 → 应用）。",
            Foreground = MutedBrush, FontSize = 10 * fontScale, TextWrapping = TextWrapping.Wrap
        });

        modeText.Foreground = TextBrush;
        modeText.FontSize = 10.5 * fontScale;
        modeText.TextWrapping = TextWrapping.Wrap;
        rangeText.Foreground = MutedBrush;
        rangeText.FontSize = 10 * fontScale;
        rangeText.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(modeText);
        body.Children.Add(rangeText);

        categoryCombo.ItemsSource = Categories;
        categoryCombo.SelectedIndex = 0;
        categoryCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(categoryCombo);
        AutomationProperties.SetAutomationId(categoryCombo, "Inspector.WildcanyonSv.Category");
        categoryCombo.SelectionChanged += (_, _) => RebuildTemplateList();
        body.Children.Add(Field("分类", categoryCombo));

        templateCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        StyleInput(templateCombo);
        AutomationProperties.SetAutomationId(templateCombo, "Inspector.WildcanyonSv.Template");
        templateCombo.SelectionChanged += (_, _) => OnTemplateChanged();
        body.Children.Add(Field("模板", templateCombo));

        body.Children.Add(new TextBlock
        {
            Text = "参数（拍可写小数，如 0.5 = 1/2 拍）",
            Foreground = MutedBrush, FontSize = 10 * fontScale
        });
        body.Children.Add(paramHost);

        applyButton.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(applyButton);

        hintText.Foreground = MutedBrush;
        hintText.FontSize = 10 * fontScale;
        hintText.TextWrapping = TextWrapping.Wrap;
        hintText.Text = "范围：有选中 Note 时 = 选中音符（含长条尾）区间；否则 = 当前红线起 1 拍。" +
                        "已移植：基础曲线、等距卡顿、冲击、三角曲线、抽帧/冻结/闪烁/节奏切片/交替卡顿/渐强卡顿/Jump视觉7–14/心跳脉冲、谱面预制1–19、工具（删除 / 单点 Effect）、音符触发7–14。" +
                        "未移植：翻页变速(15)、长条闪烁(16)、Effect 复制/粘贴（可用时间轴自带复制粘贴）。" +
                        "4KSP 模式只支持纯 scroll 模板，结果写入 VSM velocity（jump/hs 无法写入 4KSP）。";
        body.Children.Add(hintText);

        statusText.Foreground = AccentBrush;
        statusText.FontSize = 10.5 * fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.Text = "还没有执行任何操作。";

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0),
            Content = body
        };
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

    private void RebuildTemplateList()
    {
        if (syncing) return;
        var category = categoryCombo.SelectedItem as string ?? Categories[0];
        var templates = Catalog.Where(t => t.Category == category).ToList();
        syncing = true;
        templateCombo.ItemsSource = templates.Select(t => t.Name).ToList();
        templateCombo.SelectedIndex = templates.Count > 0 ? 0 : -1;
        syncing = false;
        OnTemplateChanged();
    }

    private void OnTemplateChanged()
    {
        if (syncing) return;
        var category = categoryCombo.SelectedItem as string ?? Categories[0];
        var index = templateCombo.SelectedIndex;
        var templates = Catalog.Where(t => t.Category == category).ToList();
        selectedTemplate = index >= 0 && index < templates.Count ? templates[index] : null;
        paramHost.Children.Clear();
        paramBoxes.Clear();
        if (selectedTemplate == null) return;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        for (var i = 0; i < selectedTemplate.Params.Length; i++)
        {
            var def = selectedTemplate.Params[i];
            var box = new TextBox
            {
                Text = def.Default.ToString("0.#####", Inv),
                MinHeight = 26,
                FontSize = 11.5
            };
            StyleInput(box);
            AutomationProperties.SetAutomationId(box, "Inspector.WildcanyonSv.Param" + i);
            paramBoxes.Add(box);
            var field = Field(def.Label, box);
            Grid.SetColumn(field, i % 2 == 0 ? 0 : 2);
            Grid.SetRow(field, i / 2);
            if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(field);
        }
        paramHost.Children.Add(grid);
    }

    private void ApplySelected()
    {
        if (selectedTemplate == null)
        {
            statusText.Text = "请选择一个模板。";
            return;
        }
        var session = sessionProvider();
        if (session == null)
        {
            statusText.Text = "没有活动谱面。";
            return;
        }
        var values = new double[paramBoxes.Count];
        for (var i = 0; i < paramBoxes.Count; i++)
        {
            var text = (paramBoxes[i].Text ?? "").Trim();
            if (!double.TryParse(text, NumberStyles.Float, Inv, out values[i]) || !double.IsFinite(values[i]))
            {
                statusText.Text = $"参数「{selectedTemplate.Params[i].Label}」不是有效数字：{text}";
                return;
            }
        }
        var template = selectedTemplate;
        var result = WildcanyonSvService.Apply(session, target => template.Apply(target, values),
            currentBeatProvider(), template.Name);
        statusText.Foreground = result.Applied ? AccentBrush : WarnBrush;
        statusText.Text = result.Message;
        if (result.Applied)
        {
            onChanged?.Invoke();
            UpdateInfo();
        }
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
            Padding = new Thickness(10, 4), FontSize = 11 * fontScale, MinHeight = 26
        };
        AutomationProperties.SetAutomationId(button, automationId);
        return button;
    }

    // ------------------------------------------------------------------ catalog
    private static ParamDef P(string label, double value) => new(label, value);
    private static TemplateDef T(string category, string name, Action<WildcanyonTarget, double[]> apply, params ParamDef[] parameters) =>
        new(category, name, parameters, apply);

    private static readonly TemplateDef[] Catalog = BuildCatalog();

    private static TemplateDef[] BuildCatalog()
    {
        var list = new List<TemplateDef>();
        const string c1 = "1 基础曲线";
        list.Add(T(c1, "1 平滑加速", (t, p) => WildcanyonSvEngine.Smooth(t, p[0], p[1], false, p[2]), P("最小", .65), P("最大", 1.0), P("点密度", 48)));
        list.Add(T(c1, "2 平滑减速", (t, p) => WildcanyonSvEngine.Smooth(t, p[0], p[1], true, p[2]), P("最小", .65), P("最大", 1.0), P("点密度", 48)));
        list.Add(T(c1, "3 波浪", (t, p) => WildcanyonSvEngine.Wave(t, p[0], p[1], p[2], p[3], 0.16),
            P("最小", .72), P("最大", 1.28), P("每X拍循环", 1), P("点密度", 56)));
        list.Add(T(c1, "4 呼吸", (t, p) => WildcanyonSvEngine.Wave(t, p[0], p[1], p[2], p[3], 0),
            P("最小", .82), P("最大", 1.18), P("每X拍循环", 2), P("点密度", 56)));
        list.Add(T(c1, "5 弹簧", (t, p) => WildcanyonSvEngine.Elastic(t, p[0], p[1], p[2], p[3]),
            P("最小", .45), P("最大", 1.55), P("每X拍循环", .5), P("点密度", 64)));

        const string c2 = "2 等距卡顿";
        ParamDef[] ST(double cycle, double hold) =>
            [P("每X拍循环", cycle), P("停顿比例", hold), P("最低速度", 0), P("最高速度", 1)];
        list.Add(T(c2, "1 标准卡顿", (t, p) => WildcanyonSvEngine.StutterOverlay(t, p[0], p[1], p[2], p[3]), ST(0.5, 0.42)));
        list.Add(T(c2, "2 细碎卡顿", (t, p) => WildcanyonSvEngine.StutterOverlay(t, p[0], p[1], p[2], p[3]), ST(0.25, 0.38)));
        list.Add(T(c2, "3 重卡顿", (t, p) => WildcanyonSvEngine.StutterOverlay(t, p[0], p[1], p[2], p[3]), ST(1, 0.62)));
        list.Add(T(c2, "4 自定义卡顿", (t, p) => WildcanyonSvEngine.StutterOverlay(t, p[0], p[1], p[2], p[3]), ST(0.5, 0.42)));

        const string c3 = "3 冲击";
        ParamDef[] IM(double cycle) => [P("最小", .45), P("最大", 1.55), P("每X拍循环", cycle), P("点密度", 64)];
        list.Add(T(c3, "1 Bump", (t, p) => WildcanyonSvEngine.Impact(t, p[0], p[1], p[2], p[3], false), IM(1)));
        list.Add(T(c3, "2 Inverse", (t, p) => WildcanyonSvEngine.Impact(t, p[0], p[1], p[2], p[3], true), IM(1)));
        list.Add(T(c3, "3 双击", (t, p) => WildcanyonSvEngine.Impact(t, p[0], p[1], p[2], p[3], false), IM(0.5)));
        list.Add(T(c3, "4 三击", (t, p) => WildcanyonSvEngine.Impact(t, p[0], p[1], p[2], p[3], false), IM(1.0 / 3)));

        const string c4 = "4 三角曲线";
        ParamDef[] TR() =>
            [P("最小", .65), P("最大", 1.35), P("每X拍循环", 1), P("点密度", 72), P("相位角°", 0)];
        var trigs = new (string Name, string Func, string Mode)[]
        {
            ("1 sin加速", "sin", "accel"), ("2 sin减速", "sin", "decel"), ("3 cos加速", "cos", "accel"),
            ("4 cos减速", "cos", "decel"), ("5 tan加速", "tan", "accel"), ("6 tan减速", "tan", "decel"),
            ("7 sin波", "sin", "wave"), ("8 cos波", "cos", "wave"), ("9 tan波", "tan", "wave")
        };
        foreach (var (name, func, mode) in trigs)
        {
            var localFunc = func;
            var localMode = mode;
            list.Add(T(c4, name, (t, p) => WildcanyonSvEngine.Trig(t, localFunc, localMode, p[0], p[1], p[2], p[3], p[4]), TR()));
        }

        const string c5 = "5 视觉特效";
        ParamDef[] JB() => [P("每X拍一次", .125), P("jump毫秒", 9999), P("返回延迟比例", .22), P("方向±1", -1)];
        list.Add(T(c5, "1 抽帧", (t, p) => WildcanyonSvEngine.JumpBlink(t, p[0], p[1], p[2], p[3]), JB()));
        list.Add(T(c5, "2 冻结", (t, p) => WildcanyonSvEngine.FreezeEffect(t, p[0], p[1], p[2]), P("冻结比例", .68), P("最低速度", 0), P("最高速度", 1)));
        list.Add(T(c5, "3 闪烁", (t, p) => WildcanyonSvEngine.JumpBlink(t, p[0], p[1], p[2], p[3]),
            P("每X拍一次", .25), P("jump毫秒", 2500), P("返回延迟比例", .10), P("方向±1", -1)));
        list.Add(T(c5, "4 节奏切片", (t, p) => WildcanyonSvEngine.RhythmSlice(t, p[0], p[1]), P("每X拍一格", .25), P("停顿比例", .38)));
        list.Add(T(c5, "5 交替卡顿", (t, p) => WildcanyonSvEngine.AlternatingStutter(t, p[0], p[1], p[2]), P("每X拍", .5), P("停顿A", .24), P("停顿B", .58)));
        list.Add(T(c5, "6 渐强卡顿", (t, p) => WildcanyonSvEngine.CrescendoStutter(t, p[0], p[1], p[2]), P("每X拍", .5), P("起始停顿", .10), P("结束停顿", .72)));
        foreach (var kv in WildcanyonSvEngine.JumpPatterns.OrderBy(k => k.Key))
        {
            var idx = kv.Key;
            var jumpDefault = idx == 10 ? 3200 : 1800;
            list.Add(T(c5, $"{idx} {kv.Value.Name}", (t, p) => WildcanyonSvEngine.JumpPatternRange(t, idx, p[0], p[1], p[2]),
                P("每X拍一组", .5), P("jump毫秒", jumpDefault), P("HS倍率(仅14)", 1)));
        }
        list.Add(T(c5, "17 心跳脉冲", (t, p) => WildcanyonSvEngine.HeartPulse(t, p[0], p[1]), P("脉冲倍数", 2), P("快段占比", .4)));

        const string c6 = "6 谱面预制";
        list.Add(T(c6, "1 律动（高-低-中）", (t, p) => WildcanyonSvEngine.Groove(t, p[0], p[1], p[2]), P("最低", .8), P("最高", 1.2), P("每X拍循环", 1)));
        list.Add(T(c6, "2 轻微摇摆", (t, p) => WildcanyonSvEngine.GentleSwing(t, p[0], p[1], p[2], p[3]), P("低", .9), P("中", 1), P("高", 1.1), P("每X拍循环", 1)));
        list.Add(T(c6, "3 高低交替", (t, p) => WildcanyonSvEngine.Alternating(t, p[0], p[1], p[2]), P("最低", .5), P("最高", 1.5), P("每X拍循环", .25)));
        list.Add(T(c6, "4 微切脉冲", (t, p) => WildcanyonSvEngine.Alternating(t, p[0], p[1], p[2]), P("最低", .01), P("最高", 2), P("每X拍循环", .125)));
        list.Add(T(c6, "5 密集爬升+末端尖峰", (t, p) => WildcanyonSvEngine.Rise(t, p[0], p[1], p[2], p[3], p[4]), P("最低", .01), P("最高", 1.4), P("末端Spike", 4), P("步数", 17), P("每X拍循环", 1)));
        list.Add(T(c6, "6 阶梯下降", (t, p) => WildcanyonSvEngine.Fall(t, p[0], p[1], p[2], p[3]), P("最低", .01), P("最高", 2), P("步数", 9), P("每X拍循环", 1)));
        list.Add(T(c6, "7 V字扫描", (t, p) => WildcanyonSvEngine.VScan(t, p[0], p[1]), P("每X拍循环", 1), P("整体倍率", 1)));
        list.Add(T(c6, "8 阶梯下降（短周期）", (t, p) => WildcanyonSvEngine.LadderDown(t, p[0], p[1]), P("每X拍循环", .5), P("整体倍率", 1)));
        list.Add(T(c6, "9 八连爆发", (t, p) => WildcanyonSvEngine.Burst8(t, p[0], p[1]), P("每X拍循环", 1), P("整体倍率", 1)));
        list.Add(T(c6, "10 低谷", (t, p) => WildcanyonSvEngine.Valley(t, p[0], p[1]), P("每X拍循环", 1), P("整体倍率", 1)));
        list.Add(T(c6, "11 高门", (t, p) => WildcanyonSvEngine.HighGate(t, p[0], p[1]), P("每X拍循环", 1), P("高峰倍率", 1)));
        list.Add(T(c6, "12 数字阶梯", (t, p) => WildcanyonSvEngine.Stair(t, p[0], p[1], p[2], p[3]), P("最低", 0), P("最高", 1.4), P("级数", 8), P("每X拍循环", 1)));
        list.Add(T(c6, "13 循环高峰", (t, p) => WildcanyonSvEngine.TriangleStair(t, p[0], p[1]), P("每X拍循环", 2), P("最高值", 1.4)));
        list.Add(T(c6, "14 单点巨峰", (t, p) => WildcanyonSvEngine.MicroWarp(t, p[0], p[1], p[2], p[3]), P("网格", .25), P("峰值", 49152), P("回落值", 0), P("epsilon", 1.0 / 262144)));
        list.Add(T(c6, "15 巨峰（长周期）", (t, p) => WildcanyonSvEngine.MicroWarp(t, p[0], p[1], p[2], p[3]), P("网格", 1), P("峰值", 157286.4), P("回落值", 0), P("epsilon", 1.0 / 262144)));
        list.Add(T(c6, "16 基线阶梯", (t, p) => WildcanyonSvEngine.ReverseFlash(t, p[0], p[1], p[2], p[3]), P("步长", .125), P("峰值", 200000), P("基线", .1), P("epsilon", 1.0 / 262144)));
        list.Add(T(c6, "17 双基线阶梯", (t, p) => WildcanyonSvEngine.RampFlash(t, p[0], p[1], p[2], p[3], p[4]), P("步长", .125), P("峰值", 200000), P("基线起", -1.5), P("基线终", 1.2), P("epsilon", 1.0 / 262144)));
        list.Add(T(c6, "18 二次增长", (t, p) => WildcanyonSvEngine.ExpandingSpiral(t, p[0], p[1], p[2], p[3], p[4], p[5], p[6]),
            P("步长", 1.0 / 16), P("初始峰", 1000), P("二次增长", 1200), P("正基线", .05), P("负基线起", -.0625), P("负步进", .125), P("epsilon", 1.0 / 262144)));
        list.Add(T(c6, "19 峰值放大", (t, p) => WildcanyonSvEngine.RhythmBurst(t, p[0], p[1]), P("每X拍循环", 3), P("峰值倍率", 1)));

        const string c7 = "7 工具";
        list.Add(T(c7, "1 删除 Effect（全部）", (t, _) => WildcanyonSvEngine.DeleteEffects(t, new HashSet<TimingEffectKind> { TimingEffectKind.Scroll, TimingEffectKind.Jump, TimingEffectKind.HS })));
        list.Add(T(c7, "2 删除 scroll", (t, _) => WildcanyonSvEngine.DeleteEffects(t, new HashSet<TimingEffectKind> { TimingEffectKind.Scroll })));
        list.Add(T(c7, "3 删除 jump", (t, _) => WildcanyonSvEngine.DeleteEffects(t, new HashSet<TimingEffectKind> { TimingEffectKind.Jump })));
        list.Add(T(c7, "4 删除 hs", (t, _) => WildcanyonSvEngine.DeleteEffects(t, new HashSet<TimingEffectKind> { TimingEffectKind.HS })));
        list.Add(T(c7, "5 单点 scroll（红线）", (t, p) => WildcanyonSvEngine.SingleEffect(t, t.A, TimingEffectKind.Scroll, p[0]), P("值", 1)));
        list.Add(T(c7, "6 单点 jump（红线）", (t, p) => WildcanyonSvEngine.SingleEffect(t, t.A, TimingEffectKind.Jump, p[0]), P("值(ms)", 1000)));
        list.Add(T(c7, "7 单点 hs（红线）", (t, p) => WildcanyonSvEngine.SingleEffect(t, t.A, TimingEffectKind.HS, p[0]), P("值", 1)));

        const string c8 = "8 音符触发";
        foreach (var kv in WildcanyonSvEngine.JumpPatterns.OrderBy(k => k.Key))
        {
            var idx = kv.Key;
            var jumpDefault = idx == 10 ? 3200 : 1800;
            list.Add(T(c8, $"{idx} {kv.Value.Name}", (t, p) => WildcanyonSvEngine.JumpPatternOnNotes(t, idx, p[0], p[1], p[2]),
                P("组长度Beat", .5), P("jump毫秒", jumpDefault), P("HS倍率(仅14)", 1)));
        }
        return list.ToArray();
    }
}
