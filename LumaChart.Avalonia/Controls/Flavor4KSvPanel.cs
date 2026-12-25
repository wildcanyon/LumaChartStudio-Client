using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using LumaChart.Application.Editing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// Timing → 风味4K: the 风味4K-only SV script editor. Scripts are stored in
/// VividChartData.FlavorScripts (no more kind-50 script Notes); they preview in
/// the timeline only while the editor SV/VSM preview switch is on, can be
/// hidden individually, and use beat-to-beat start/end fields like the VSM editor.
/// </summary>
internal sealed class Flavor4KSvPanel : UserControl
{
    private readonly Func<EditorSession?> sessionProvider;
    private readonly Func<double> currentBeatProvider;
    private readonly Action onChanged;
    private readonly StackPanel listPanel = new() { Spacing = 4 };
    private readonly LumaComboBox presetCombo = new();
    private readonly LumaComboBox curveCombo = new();
    private readonly LumaComboBox laneCombo = new();
    private readonly TextBox startBox = new();
    private readonly TextBox endBox = new();
    private readonly TextBox ampBox = new();
    private readonly TextBox timeBox = new();
    private readonly TextBox restoreBox = new();
    private readonly TextBox colorBox = new() { Text = "#FFFFFF" };
    private readonly TextBlock statusText = new();
    private readonly Button hideButton = new();
    private readonly List<Button> rowButtons = [];
    private string? selectedId;
    private bool syncing;

    internal Flavor4KSvPanel(Func<EditorSession?> sessionProvider, Func<double> currentBeatProvider, double fontScale, Action onChanged)
    {
        this.sessionProvider = sessionProvider;
        this.currentBeatProvider = currentBeatProvider;
        this.onChanged = onChanged;
        FontSize = 11;

        presetCombo.ItemsSource = VividFlavorScript.PresetTypes;
        presetCombo.SelectedIndex = 0;
        presetCombo.FontSize = 11;
        presetCombo.MinHeight = 28;
        presetCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(presetCombo, "Inspector.Flavor4K.Type");
        presetCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            ApplyTypeDefaults();
        };

        curveCombo.ItemsSource = VividNoteStyle.ArcCurveTypes;
        curveCombo.SelectedIndex = 0;
        curveCombo.FontSize = 11;
        curveCombo.MinHeight = 28;
        AutomationProperties.SetAutomationId(curveCombo, "Inspector.Flavor4K.Curve");

        laneCombo.ItemsSource = Enumerable.Range(1, 20).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        laneCombo.SelectedIndex = 0;
        laneCombo.FontSize = 11;
        laneCombo.MinHeight = 28;
        AutomationProperties.SetAutomationId(laneCombo, "Inspector.Flavor4K.Lane");

        ConfigureBox(startBox, "Inspector.Flavor4K.StartBeat", "如 1 或 234,1/2");
        ConfigureBox(endBox, "Inspector.Flavor4K.EndBeat", "如 5 或 234,1/2");
        ConfigureBox(ampBox, "Inspector.Flavor4K.Amplitude", "幅度");
        ConfigureBox(timeBox, "Inspector.Flavor4K.Time", "秒");
        ConfigureBox(restoreBox, "Inspector.Flavor4K.Restore", "秒");
        ampBox.Text = "1";
        timeBox.Text = "0.5";
        restoreBox.Text = "0";
        ConfigureBox(colorBox, "Inspector.Flavor4K.Color", "#RRGGBB");

        var root = new StackPanel { Spacing = 6, Margin = new Thickness(8, 6, 8, 8) };
        root.Children.Add(new TextBlock
        {
            Text = "风味4K SV 脚本（仅 风味4K 与 1–20K/超界等扩展共用；需开启「编辑器内实现 SV 及 VSM 效果」才在时间轴预览）",
            Foreground = new SolidColorBrush(Color.Parse("#B9C6CA")), FontSize = 10, TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(Field("脚本类型", presetCombo));
        var beats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        var startField = Field("起始拍", startBox);
        var endField = Field("结束拍（拍到拍）", endBox);
        Grid.SetColumn(endField, 2);
        beats.Children.Add(startField);
        beats.Children.Add(endField);
        root.Children.Add(beats);
        var paramsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,*,5,*") };
        var ampField = Field("幅度", ampBox);
        var timeField = Field("时间(秒)", timeBox);
        var restoreField = Field("恢复(秒)", restoreBox);
        Grid.SetColumn(timeField, 2);
        Grid.SetColumn(restoreField, 4);
        paramsRow.Children.Add(ampField);
        paramsRow.Children.Add(timeField);
        paramsRow.Children.Add(restoreField);
        root.Children.Add(paramsRow);
        var curveLane = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        var curveField = Field("曲线（缓动）", curveCombo);
        var laneField = Field("目标轨道（1起，单轨脚本用）", laneCombo);
        Grid.SetColumn(laneField, 2);
        curveLane.Children.Add(curveField);
        curveLane.Children.Add(laneField);
        root.Children.Add(curveLane);
        root.Children.Add(Field("颜色（整体发光 / 自定义颜色滤镜用）", colorBox));

        var beatButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        beatButtons.Children.Add(MakeButton("起点=红线", "Inspector.Flavor4K.StartAtPlayhead", () =>
        {
            startBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
            Commit("已把起始拍设为当前红线");
        }));
        beatButtons.Children.Add(MakeButton("终点=红线", "Inspector.Flavor4K.EndAtPlayhead", () =>
        {
            endBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
            Commit("已把结束拍设为当前红线");
        }));
        beatButtons.Children.Add(MakeButton("终点=起点+4拍", "Inspector.Flavor4K.FourBeats", () =>
        {
            var start = ParseBeat(startBox.Text, 0);
            endBox.Text = VividBeatPoint.FormatDisplay(start + 4);
        }));
        root.Children.Add(beatButtons);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(MakeButton("＋ 新建脚本", "Inspector.Flavor4K.Add", AddScript));
        actions.Children.Add(MakeButton("应用修改", "Inspector.Flavor4K.Apply", () => Commit("已应用脚本修改")));
        actions.Children.Add(MakeButton("删除", "Inspector.Flavor4K.Delete", DeleteSelected));
        hideButton = MakeButton("隐藏所选", "Inspector.Flavor4K.ToggleHidden", ToggleHidden);
        actions.Children.Add(hideButton);
        root.Children.Add(actions);

        root.Children.Add(new TextBlock
        {
            Text = $"{VividFlavorScript.PresetTypes.Length} 种脚本：{string.Join(" / ", VividFlavorScript.PresetTypes)}。单轨变速：幅度>1 加速、<1 减速，仅作用于目标轨道；滤镜为编辑页真实像素滤镜。",
            Foreground = new SolidColorBrush(Color.Parse("#8E9BA0")), FontSize = 10, TextWrapping = TextWrapping.Wrap
        });

        listPanel.Children.Add(new TextBlock { Text = "脚本列表", Foreground = new SolidColorBrush(Color.Parse("#D7E0E3")), FontWeight = FontWeight.SemiBold });
        var listScroll = new ScrollViewer
        {
            Content = listPanel, MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        root.Children.Add(listScroll);
        statusText.Foreground = new SolidColorBrush(Color.Parse("#86C9D0"));
        statusText.FontSize = 10;
        statusText.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(statusText, "Inspector.Flavor4K.Status");
        root.Children.Add(statusText);

        Content = new ScrollViewer
        {
            Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        SyncFromSession();
    }

    private static void ConfigureBox(TextBox box, string id, string placeholder)
    {
        box.FontSize = 11;
        box.MinHeight = 28;
        box.PlaceholderText = placeholder;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(box, id);
    }

    private static Control Field(string label, Control input) => new StackPanel
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), FontSize = 10 },
            input
        }
    };

    private static Button MakeButton(string text, string id, Action click)
    {
        var button = new Button
        {
            Content = text, FontSize = 11, MinHeight = 28, Padding = new Thickness(8, 4),
            Margin = new Thickness(0, 0, 5, 5),
            Background = new SolidColorBrush(Color.Parse("#22282D")),
            Foreground = new SolidColorBrush(Color.Parse("#D7E0E3")),
            BorderBrush = new SolidColorBrush(Color.Parse("#364348")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
        };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private VividChartData? CurrentVivid => sessionProvider()?.Document.Vivid;

    private static double ParseBeat(string? text, double fallback) =>
        VividBeatPoint.TryParseDisplay(text, out var beat, out _) ? Math.Max(0, beat) : fallback;

    public void SyncFromSession()
    {
        syncing = true;
        try
        {
            var scripts = CurrentVivid?.FlavorScripts;
            if (scripts == null || scripts.Count == 0)
                selectedId = null;
            else if (selectedId == null || scripts.All(s => s.Id != selectedId))
                selectedId = scripts[0].Id;
            RenderList();
            LoadSelected();
        }
        finally { syncing = false; }
    }

    private void RenderList()
    {
        listPanel.Children.Clear();
        rowButtons.Clear();
        var scripts = CurrentVivid?.FlavorScripts;
        if (scripts == null || scripts.Count == 0)
        {
            listPanel.Children.Add(new TextBlock
            {
                Text = "尚无脚本：设置类型与起止拍后点「＋ 新建脚本」。",
                Foreground = new SolidColorBrush(Color.Parse("#8E9BA0")), FontSize = 10, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        foreach (var script in scripts.OrderBy(s => s.StartBeat).ThenBy(s => s.EndBeat))
        {
            var captured = script.Id;
            var label = $"{(script.Hidden ? "○ 已隐藏" : "● 显示")}  {VividBeatPoint.FormatDisplay(script.StartBeat)} → {VividBeatPoint.FormatDisplay(script.EndBeat)}  {script.Type}" +
                        (script.Type.Contains("单轨", StringComparison.Ordinal) ? $" 轨道{script.Lane + 1}" : "") +
                        $"  幅度{script.Amplitude:0.##} 时间{script.Time:0.##}s 恢复{script.Restore:0.##}s {script.Curve}";
            var button = new Button
            {
                Content = label, FontSize = 10, MinHeight = 28, Padding = new Thickness(7, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.Parse(script.Id == selectedId ? "#33464C" : "#20272B")),
                Foreground = new SolidColorBrush(Color.Parse(script.Hidden ? "#8C979B" : "#DCE7EA")),
                BorderBrush = new SolidColorBrush(Color.Parse(script.Id == selectedId ? "#6DAAB0" : "#303B40")),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
            };
            AutomationProperties.SetAutomationId(button, "Inspector.Flavor4K.Row." + script.Id);
            button.Click += (_, _) =>
            {
                selectedId = captured;
                RenderList();
                LoadSelected();
            };
            rowButtons.Add(button);
            listPanel.Children.Add(button);
        }
    }

    private VividFlavorScript? Selected()
    {
        var scripts = CurrentVivid?.FlavorScripts;
        if (scripts == null || selectedId == null) return null;
        return scripts.FirstOrDefault(s => s.Id == selectedId);
    }

    private void LoadSelected()
    {
        var script = Selected();
        syncing = true;
        try
        {
            if (script == null)
            {
                startBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
                endBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()) + 4);
                ampBox.Text = "1"; timeBox.Text = "0.5"; restoreBox.Text = "0"; colorBox.Text = "#FFFFFF";
                presetCombo.SelectedIndex = 0; curveCombo.SelectedIndex = 0; laneCombo.SelectedIndex = 0;
                hideButton.Content = "隐藏所选";
                return;
            }
            startBox.Text = VividBeatPoint.FormatDisplay(script.StartBeat);
            endBox.Text = VividBeatPoint.FormatDisplay(script.EndBeat);
            ampBox.Text = script.Amplitude.ToString("0.###", CultureInfo.InvariantCulture);
            timeBox.Text = script.Time.ToString("0.###", CultureInfo.InvariantCulture);
            restoreBox.Text = script.Restore.ToString("0.###", CultureInfo.InvariantCulture);
            colorBox.Text = string.IsNullOrWhiteSpace(script.Color) ? "#FFFFFF" : script.Color;
            presetCombo.SelectedIndex = Math.Max(0, Array.IndexOf(VividFlavorScript.PresetTypes, script.Type));
            curveCombo.SelectedIndex = Math.Max(0, Array.IndexOf(VividNoteStyle.ArcCurveTypes, VividNoteStyle.NormalizeArcCurveType(script.Curve)));
            laneCombo.SelectedIndex = Math.Clamp(script.Lane, 0, 19);
            hideButton.Content = script.Hidden ? "显示所选" : "隐藏所选";
        }
        finally { syncing = false; }
    }

    private void ApplyTypeDefaults()
    {
        if (syncing) return;
        var type = VividFlavorScript.PresetTypes[Math.Clamp(presetCombo.SelectedIndex, 0, VividFlavorScript.PresetTypes.Length - 1)];
        ampBox.Text = type switch { "扩大视角" => "1.35", "单轨变速" => "1.5", "整体发光" => "1.2", "音符横向移动" => "1", _ => "1" };
        timeBox.Text = type == "音符横向移动" ? "1" : "0.5";
        restoreBox.Text = type is "扩大视角" or "音符横向移动" or "单轨变速" or "整体发光" ? "2" : "0";
        if (type == "自定义颜色滤镜") { colorBox.Text = "#FF9A2E"; restoreBox.Text = "0"; curveCombo.SelectedIndex = 1; }
        else if (type == "整体发光") { colorBox.Text = "#FFFFFF"; curveCombo.SelectedIndex = 0; }
        else if (type.Contains("滤镜", StringComparison.Ordinal)) { colorBox.Text = "#FFFFFF"; restoreBox.Text = "0"; curveCombo.SelectedIndex = 1; }
        else curveCombo.SelectedIndex = 0;
    }

    private bool TryRead(out double startBeat, out double endBeat, out double amplitude, out double time, out double restore)
    {
        startBeat = ParseBeat(startBox.Text, 0);
        endBeat = ParseBeat(endBox.Text, startBeat + 4);
        if (!double.TryParse(ampBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out amplitude) || !double.IsFinite(amplitude)) amplitude = 1;
        if (!double.TryParse(timeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out time) || !double.IsFinite(time)) time = 0.5;
        if (!double.TryParse(restoreBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out restore) || !double.IsFinite(restore)) restore = 0;
        if (endBeat <= startBeat + 0.01)
        {
            statusText.Text = "结束拍必须晚于起始拍（拍到拍，支持 234,1/2 或 234.5）。";
            return false;
        }
        amplitude = Math.Clamp(amplitude, 0.05, 8);
        time = Math.Clamp(time, 0.05, 60);
        restore = Math.Clamp(restore, 0, 600);
        return true;
    }

    private VividFlavorScript ReadScriptFromFields(VividFlavorScript target)
    {
        if (!TryRead(out var start, out var end, out var amp, out var time, out var restore)) return target;
        target.SetStartBeat(start);
        target.SetEndBeat(end);
        target.Type = VividFlavorScript.PresetTypes[Math.Clamp(presetCombo.SelectedIndex, 0, VividFlavorScript.PresetTypes.Length - 1)];
        target.Amplitude = amp;
        target.Time = time;
        target.Restore = restore;
        target.Curve = VividNoteStyle.ArcCurveTypes[Math.Clamp(curveCombo.SelectedIndex, 0, VividNoteStyle.ArcCurveTypes.Length - 1)];
        target.Lane = Math.Clamp(laneCombo.SelectedIndex, 0, 19);
        target.Color = VividNoteStyle.NormalizeColor(colorBox.Text) ??
                       (target.Type == "整体发光" ? "#FFFFFF" : "#4C8DFF");
        target.Normalize();
        return target;
    }

    private void AddScript()
    {
        var session = sessionProvider();
        if (session == null || session.Document.Vivid is not { IsFlavor4K: true } vivid)
        {
            statusText.Text = "仅 风味4K 谱面可添加风味4K SV 脚本。";
            return;
        }
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            statusText.Text = "当前谱面没有编辑 Timing 的权限。";
            return;
        }
        var template = new VividFlavorScript();
        // default range starts at current redline
        var startBeat = Math.Max(0, currentBeatProvider());
        template.StartBeat = startBeat;
        template.EndBeat = startBeat + 4;
        ReadScriptFromFields(template);
        session.Mutate(doc => doc.Vivid?.FlavorScripts.Add(template));
        selectedId = template.Id;
        statusText.Text = $"已新建脚本：{VividBeatPoint.FormatDisplay(template.StartBeat)} → {VividBeatPoint.FormatDisplay(template.EndBeat)} {template.Type}";
        SyncFromSession();
        onChanged();
    }

    private void Commit(string message)
    {
        var session = sessionProvider();
        var script = Selected();
        if (session == null || script == null)
        {
            statusText.Text = "请先在脚本列表选择一个脚本，或点「＋ 新建脚本」。";
            return;
        }
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            statusText.Text = "当前谱面没有编辑 Timing 的权限。";
            return;
        }
        var id = script.Id;
        if (!TryRead(out _, out _, out _, out _, out _)) return;
        session.Mutate(doc =>
        {
            var target = doc.Vivid?.FlavorScripts.FirstOrDefault(s => s.Id == id);
            if (target != null) ReadScriptFromFields(target);
        });
        statusText.Text = message;
        SyncFromSession();
        onChanged();
    }

    private void DeleteSelected()
    {
        var session = sessionProvider();
        var id = selectedId;
        if (session == null || id == null)
        {
            statusText.Text = "请先选择要删除的脚本。";
            return;
        }
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            statusText.Text = "当前谱面没有编辑 Timing 的权限。";
            return;
        }
        session.Mutate(doc => doc.Vivid?.FlavorScripts.RemoveAll(s => s.Id == id));
        selectedId = null;
        statusText.Text = "已删除所选脚本。";
        SyncFromSession();
        onChanged();
    }

    private void ToggleHidden()
    {
        var session = sessionProvider();
        var id = selectedId;
        if (session == null || id == null)
        {
            statusText.Text = "请先选择要隐藏/显示的脚本。";
            return;
        }
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            statusText.Text = "当前谱面没有编辑 Timing 的权限。";
            return;
        }
        var hidden = false;
        session.Mutate(doc =>
        {
            var target = doc.Vivid?.FlavorScripts.FirstOrDefault(s => s.Id == id);
            if (target == null) return;
            target.Hidden = !target.Hidden;
            hidden = target.Hidden;
        });
        statusText.Text = hidden ? "已隐藏所选脚本（不在时间轴预览/不生效）。" : "已显示所选脚本。";
        SyncFromSession();
        onChanged();
    }
}
