using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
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
    private readonly ComboBox modTypeCombo = new();
    private readonly ComboBox easingCombo = new();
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
        addButton.Click += (_, _) => AddSegment();
        updateButton.Click += (_, _) => UpdateSelected();
        deleteButton.Click += (_, _) => DeleteSelected();
        clearButton.Click += (_, _) => ClearAll();
        takeRedlineButton.Click += (_, _) => TakeRedline();
        importVsvButton.Click += async (_, _) => await ImportVsvAsync();
        exportVsvButton.Click += async (_, _) => await ExportVsvAsync();

        Content = BuildContent();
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
        RefreshFromChart(-1);
        statusText.Text = "修改会立即写回 .vsm（Ctrl+Z 可撤销）。";
    }

    internal void SetCurrentBeat(double beat)
    {
        if (!double.IsFinite(beat)) return;
        currentBeat = Math.Max(0, beat);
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
            Text = "4KSPSV：在红线处加一段变速（类似 Malody 的 SV 点：时长 0 = 瞬时切速；有时长则按缓动从起速渐变到止速）。",
            Foreground = MutedBrush,
            FontSize = 10 * fontScale,
            TextWrapping = TextWrapping.Wrap
        });

        modTypeCombo.ItemsSource = new[] { "velocity", "scrollspeed" };
        modTypeCombo.SelectedIndex = 0;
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
            statusText.Text = $"已切换到 {modName} SV 段。";
        };
        body.Children.Add(Field("SV 参数（4KSP 速度字段）", modTypeCombo));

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

    private void BuildEditor(StackPanel panel)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        var startRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        startRow.Children.Add(startBeatBox);
        Grid.SetColumn(takeRedlineButton, 1);
        startRow.Children.Add(takeRedlineButton);
        var startField = Field("起始拍（与红线同编号）", startRow);
        var durationField = Field("时长（拍）", durationBox);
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
        panel.Children.Add(Field("缓动（时长 > 0 时生效）", easingCombo));

        foreach (var box in new[] { startBeatBox, durationBox, startValueBox, endValueBox })
        {
            StyleInput(box);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        AutomationProperties.SetAutomationId(startBeatBox, "Inspector.KspSv.StartBeat");
        AutomationProperties.SetAutomationId(durationBox, "Inspector.KspSv.Duration");
        AutomationProperties.SetAutomationId(startValueBox, "Inspector.KspSv.StartValue");
        AutomationProperties.SetAutomationId(endValueBox, "Inspector.KspSv.EndValue");
        startValueBox.Text = "1";
        endValueBox.Text = "2";
        durationBox.Text = "1";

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
            Text = "Malody 风格瞬时点：时长填 0（开始/结束速度相同）；连续渐变：时长 > 0 并选缓动。",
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
        WindowsBeatDisplayFormat.Format(BeatPosition.FromDouble(Math.Max(0, storedBeat)));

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
            startBeatBox.Text = FormatBeat(startBeat);
            durationBox.Text = VsmText.FormatNumber(Math.Max(0, endBeat - startBeat));
            startValueBox.Text = VsmText.FormatValue(mod.Value1);
            endValueBox.Text = VsmText.FormatValue(mod.Value2);
            if (!easingItems.Contains(mod.Easing)) easingItems.Add(mod.Easing);
            easingCombo.ItemsSource = null;
            easingCombo.ItemsSource = easingItems;
            easingCombo.SelectedItem = mod.Easing;
            selectedText.Text = $"选中：{FormatBeat(startBeat)} 拍 (+{VsmText.FormatNumber(Math.Max(0, endBeat - startBeat))} 拍)  " +
                                $"{VsmText.FormatValue(mod.Value1)} → {VsmText.FormatValue(mod.Value2)}  {mod.Easing}" +
                                (mod.IsRepeat ? $"  ⟳×{mod.Repeat}" : "") +
                                (mod.IsRepeat ? "（重复段：仅修改起始、时长、速度与缓动）" : "");
        }
        finally
        {
            loading = false;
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
        return $"{index + 1:00}  拍 {startBeat:0.###} (+{Math.Max(0, endBeat - startBeat):0.###})  " +
               $"{VsmText.FormatValue(mod.Value1)}→{VsmText.FormatValue(mod.Value2)}  [{mod.Easing}]{repeat}";
    }

    // ------------------------------------------------------------------ actions
    private bool TryReadFields(out double startBeat, out double durationBeats, out double v1, out double v2, out string easing)
    {
        startBeat = durationBeats = v1 = v2 = 0;
        easing = easingCombo.SelectedItem as string ?? "linear";
        if (!WindowsBeatDisplayFormat.TryParse(startBeatBox.Text, out var parsedStart))
        {
            statusText.Text = "起始拍格式不对：可以写 " + FormatBeat(0) + " 或十进制拍号。";
            return false;
        }
        startBeat = parsedStart.Value;
        if (!double.TryParse((durationBox.Text ?? "").Trim(), NumberStyles.Float, Inv, out durationBeats) ||
            !double.IsFinite(durationBeats) || durationBeats < 0)
        {
            statusText.Text = "时长（拍）需要是不小于 0 的数字；0 表示瞬时切速。";
            return false;
        }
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
        startBeatBox.Text = FormatBeat(currentBeat);
        curve.SetCurrentBeat(currentBeat);
        UpdateSummary();
        statusText.Text = $"起始拍 = 当前红线拍 {startBeatBox.Text}。";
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
