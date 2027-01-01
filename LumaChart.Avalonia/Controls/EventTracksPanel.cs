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
/// Timing → 事件轨道: manages up to five event tracks (drawn to the right of the
/// Note field / OOB columns) and the events placed on them: note消失 / note出现 /
/// 单轨变速 / note抖动. Events exist as points or ranges and are persisted in
/// VividChartData.EventTracks / Events.
/// </summary>
internal sealed class EventTracksPanel : UserControl
{
    private readonly Func<EditorSession?> sessionProvider;
    private readonly Func<double> currentBeatProvider;
    private readonly Action onChanged;
    private readonly Action<bool, string, int, double>? placementChanged;
    private readonly Action<string?>? eventSelectedCallback;

    private readonly LumaComboBox trackCombo = new();
    private readonly LumaComboBox typeCombo = new();
    private readonly LumaComboBox shapeCombo = new();
    private readonly LumaComboBox laneCombo = new();
    private readonly TextBox startBox = new();
    private readonly TextBox endBox = new();
    private readonly TextBox ampBox = new();
    private readonly TextBlock ampLabel = new();
    private readonly TextBlock shapeHint = new();
    private readonly CheckBox placementCheck = new();
    private readonly Button hideButton = new();
    private readonly StackPanel listPanel = new() { Spacing = 4 };
    private readonly TextBlock statusText = new();

    private string? selectedId;
    private int selectedTrackIndex = -1;
    private string? loadedSignature;
    private bool syncing;

    private static readonly Brush LabelBrush = new SolidColorBrush(Color.Parse("#9AA4AA"));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.Parse("#D7E0E3"));
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.Parse("#8E9BA0"));
    private static readonly Brush AccentBrush = new SolidColorBrush(Color.Parse("#86C9D0"));

    internal EventTracksPanel(
        Func<EditorSession?> sessionProvider,
        Func<double> currentBeatProvider,
        double fontScale,
        Action onChanged,
        Action<bool, string, int, double>? placementChanged = null,
        Action<string?>? eventSelectedCallback = null)
    {
        this.sessionProvider = sessionProvider;
        this.currentBeatProvider = currentBeatProvider;
        this.onChanged = onChanged;
        this.placementChanged = placementChanged;
        this.eventSelectedCallback = eventSelectedCallback;
        FontSize = 11;

        typeCombo.ItemsSource = VividEventTypes.All;
        typeCombo.SelectedIndex = 0;
        ConfigureCombo(typeCombo, "Inspector.EventTrack.Type");
        typeCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            ApplyTypeDefaults();
            PushPlacementSettings();
        };

        shapeCombo.ItemsSource = new[] { "事件点", "事件区间" };
        shapeCombo.SelectedIndex = 0;
        ConfigureCombo(shapeCombo, "Inspector.EventTrack.Shape");
        shapeCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            UpdateShapeUi();
            PushPlacementSettings();
        };

        trackCombo.SelectedIndex = -1;
        ConfigureCombo(trackCombo, "Inspector.EventTrack.Track");
        trackCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var tracks = CurrentTracks();
            selectedTrackIndex = trackCombo.SelectedIndex >= 0 && trackCombo.SelectedIndex < tracks.Count
                ? tracks[trackCombo.SelectedIndex].Index
                : -1;
            PushPlacementSettings();
        };

        laneCombo.ItemsSource = Enumerable.Range(0, 21)
            .Select(i => i == 0 ? "全部轨道" : $"轨道 {i}")
            .ToArray();
        laneCombo.SelectedIndex = 0;
        ConfigureCombo(laneCombo, "Inspector.EventTrack.Lane");
        laneCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            PushPlacementSettings();
        };

        ConfigureBox(startBox, "Inspector.EventTrack.StartBeat", "如 1 或 234,1/2");
        ConfigureBox(endBox, "Inspector.EventTrack.EndBeat", "如 5 或 234,1/2");
        ConfigureBox(ampBox, "Inspector.EventTrack.Amplitude", "倍率 / 像素");
        ampBox.Text = "1";
        ampBox.TextChanged += (_, _) => PushPlacementSettings();

        var root = new StackPanel { Spacing = 6, Margin = new Thickness(8, 6, 8, 8) };
        root.Children.Add(new TextBlock
        {
            Text = "事件轨道（最多 5 条，独立于超界轨道与主轨 Note）。事件点为单拍事件，事件区间为拍到拍；事件随红线/播放实时生效（MDT 式状态切换）。",
            Foreground = new SolidColorBrush(Color.Parse("#B9C6CA")), FontSize = 10, TextWrapping = TextWrapping.Wrap
        });

        var trackRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var trackField = Field("事件轨道", trackCombo);
        trackCombo.MinWidth = 130;
        trackRow.Children.Add(trackField);
        trackRow.Children.Add(MakeButton("＋ 新建事件轨道", "Inspector.EventTrack.AddTrack", AddTrack));
        trackRow.Children.Add(MakeButton("删除当前轨道", "Inspector.EventTrack.RemoveTrack", RemoveTrack));
        root.Children.Add(trackRow);

        var typeShapeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        var typeField = Field("事件类型", typeCombo);
        var shapeField = Field("事件形状", shapeCombo);
        Grid.SetColumn(shapeField, 2);
        typeShapeRow.Children.Add(typeField);
        typeShapeRow.Children.Add(shapeField);
        root.Children.Add(typeShapeRow);

        var beats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        var startField = Field("起始拍", startBox);
        var endField = Field("结束拍（区间用）", endBox);
        Grid.SetColumn(endField, 2);
        beats.Children.Add(startField);
        beats.Children.Add(endField);
        root.Children.Add(beats);

        var paramsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        var laneField = Field("目标轨道（单轨变速必选）", laneCombo);
        var ampField = Field("幅度", ampBox);
        ampLabel.Text = "倍率";
        ampLabel.Foreground = LabelBrush;
        ampLabel.FontSize = 10;
        ampField.Children.Insert(0, ampLabel);
        Grid.SetColumn(ampField, 2);
        paramsRow.Children.Add(laneField);
        paramsRow.Children.Add(ampField);
        root.Children.Add(paramsRow);

        shapeHint.Foreground = MutedBrush;
        shapeHint.FontSize = 10;
        shapeHint.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(shapeHint);

        var beatButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        beatButtons.Children.Add(MakeButton("起点=红线", "Inspector.EventTrack.StartAtPlayhead", () =>
        {
            startBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
            if (shapeCombo.SelectedIndex == 0) endBox.Text = startBox.Text;
        }));
        beatButtons.Children.Add(MakeButton("终点=红线", "Inspector.EventTrack.EndAtPlayhead", () =>
        {
            if (shapeCombo.SelectedIndex == 0) shapeCombo.SelectedIndex = 1;
            endBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
        }));
        beatButtons.Children.Add(MakeButton("区间 = 起点 + 4 拍", "Inspector.EventTrack.FourBeats", () =>
        {
            if (!VividBeatPoint.TryParseDisplay(startBox.Text, out var start, out _)) start = Math.Max(0, currentBeatProvider());
            if (shapeCombo.SelectedIndex == 0) shapeCombo.SelectedIndex = 1;
            endBox.Text = VividBeatPoint.FormatDisplay(start + 4);
        }));
        root.Children.Add(beatButtons);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(MakeButton("＋ 新建事件", "Inspector.EventTrack.Add", AddEvent));
        actions.Children.Add(MakeButton("应用修改", "Inspector.EventTrack.Apply", () => CommitSelected("已应用事件修改")));
        actions.Children.Add(MakeButton("删除", "Inspector.EventTrack.Delete", DeleteSelected));
        hideButton = MakeButton("隐藏所选", "Inspector.EventTrack.ToggleHidden", ToggleHidden);
        actions.Children.Add(hideButton);
        root.Children.Add(actions);

        placementCheck.Content = "在时间轴事件轨道上点击/拖动放置事件（单击=事件点，拖动=事件区间）";
        placementCheck.Foreground = TextBrush;
        placementCheck.FontSize = 10;
        placementCheck.IsChecked = false;
        AutomationProperties.SetAutomationId(placementCheck, "Inspector.EventTrack.TimelinePlace");
        placementCheck.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            PushPlacementSettings();
        };
        root.Children.Add(placementCheck);

        root.Children.Add(new TextBlock
        {
            Text = "规则（按红线所在拍实时求值，时间轴与试玩预览同步生效）：note消失 / note出现 事件点在红线越过该拍时立即切换显示状态并持续（出现恢复显示，同拍出现优先）；区间只在红线位于区间内时强制隐藏/显示（出现优先）。单轨变速事件点在红线越过时改变目标轨滚动倍率并持续（>1 加速、<1 减速），区间只在红线位于区间内生效。note抖动在红线位于区间内（事件点=该拍起 1 拍）时让目标轨音符实时水平抖动，幅度单位为像素。",
            Foreground = new SolidColorBrush(Color.Parse("#8E9BA0")), FontSize = 10, TextWrapping = TextWrapping.Wrap
        });

        listPanel.Children.Add(new TextBlock { Text = "事件列表", Foreground = TextBrush, FontWeight = FontWeight.SemiBold });
        var listScroll = new ScrollViewer
        {
            Content = listPanel, MaxHeight = 240,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        root.Children.Add(listScroll);
        statusText.Foreground = AccentBrush;
        statusText.FontSize = 10;
        statusText.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(statusText, "Inspector.EventTrack.Status");
        root.Children.Add(statusText);

        Content = new ScrollViewer
        {
            Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        SyncFromSession();
    }

    private static void ConfigureCombo(LumaComboBox combo, string id)
    {
        combo.FontSize = 11;
        combo.MinHeight = 28;
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(combo, id);
    }

    private static void ConfigureBox(TextBox box, string id, string placeholder)
    {
        box.FontSize = 11;
        box.MinHeight = 28;
        box.PlaceholderText = placeholder;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(box, id);
    }

    private static StackPanel Field(string label, Control input) => new()
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = label, Foreground = LabelBrush, FontSize = 10 },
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
            Foreground = TextBrush,
            BorderBrush = new SolidColorBrush(Color.Parse("#364348")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
        };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private VividChartData? CurrentVivid => sessionProvider()?.Document.Vivid;

    private IReadOnlyList<VividEventTrack> CurrentTracks()
    {
        var vivid = CurrentVivid;
        if (vivid == null || sessionProvider()?.Document.IsVivid4Ksp != true) return Array.Empty<VividEventTrack>();
        return vivid.EffectiveEventTracks();
    }

    private static double ParseBeat(string? text, double fallback) =>
        VividBeatPoint.TryParseDisplay(text, out var beat, out _) ? Math.Max(0, beat) : fallback;

    public void SyncFromSession()
    {
        syncing = true;
        try
        {
            var vivid = CurrentVivid;
            var tracks = CurrentTracks();
            trackCombo.ItemsSource = tracks.Select(track => track.DisplayName).ToArray();
            if (selectedTrackIndex < 0 || tracks.All(track => track.Index != selectedTrackIndex))
                selectedTrackIndex = tracks.Count > 0 ? tracks[0].Index : -1;
            trackCombo.SelectedIndex = tracks.ToList().FindIndex(track => track.Index == selectedTrackIndex);

            var events = vivid?.Events;
            if (events == null || events.Count == 0 || selectedId == null || events.All(ev => ev.Id != selectedId))
                selectedId = null;

            RenderList();
        }
        finally { syncing = false; }
        // Only reload the editor fields when the selected event actually changed:
        // UpdateUi → Apply → SyncFromSession runs very often and must not wipe the
        // fields the user is currently typing into.
        var signature = EventSignature(Selected());
        if (signature != loadedSignature)
        {
            loadedSignature = signature;
            LoadSelected();
        }
        PushPlacementSettings();
    }

    private static string EventSignature(VividEvent? ev) => ev == null
        ? "<none>"
        : $"{ev.Id}|{ev.StartBeat:R}|{ev.EndBeat:R}|{ev.Range}|{ev.Type}|{ev.Lane}|{ev.Amplitude:R}|{ev.Hidden}";

    public void SelectEvent(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        var vivid = CurrentVivid;
        var ev = vivid?.Events.FirstOrDefault(item => item.Id == id);
        if (ev == null) return;
        selectedId = ev.Id;
        selectedTrackIndex = ev.Track;
        syncing = true;
        try
        {
            trackCombo.SelectedIndex = CurrentTracks().ToList().FindIndex(track => track.Index == ev.Track);
        }
        finally { syncing = false; }
        RenderList();
        LoadSelected();
    }

    private void RenderList()
    {
        listPanel.Children.Clear();
        var vivid = CurrentVivid;
        var tracks = CurrentTracks();
        if (tracks.Count == 0)
        {
            listPanel.Children.Add(new TextBlock
            {
                Text = "尚无事件轨道：点「＋ 新建事件轨道」（最多 5 条）。",
                Foreground = MutedBrush, FontSize = 10, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        var events = vivid?.Events ?? [];
        if (events.Count == 0)
        {
            listPanel.Children.Add(new TextBlock
            {
                Text = "尚无事件：选择类型与起止拍后点「＋ 新建事件」，或在时间轴事件轨道上点击/拖动放置。",
                Foreground = MutedBrush, FontSize = 10, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        foreach (var ev in events.OrderBy(item => item.Track).ThenBy(item => item.StartBeat).ThenBy(item => item.EndBeat))
        {
            var captured = ev.Id;
            var beats = ev.Range
                ? $"{VividBeatPoint.FormatDisplay(ev.StartBeat)} → {VividBeatPoint.FormatDisplay(ev.EndBeat)}"
                : VividBeatPoint.FormatDisplay(ev.StartBeat);
            var lane = ev.Lane < 0 ? "全部" : $"轨{ev.Lane + 1}";
            var extra = ev.Type == VividEventTypes.LaneSpeed ? $" ×{ev.Amplitude:0.##}"
                : ev.Type == VividEventTypes.NoteShake ? $" {ev.Amplitude:0.#}px" : "";
            var label = $"{(ev.Hidden ? "○ 隐藏" : "● 显示")}  轨{ev.Track + 1} · 拍{beats} · {(ev.Range ? "区间" : "点")} · {ev.Type} · {lane}{extra}";
            var button = new Button
            {
                Content = label, FontSize = 10, MinHeight = 28, Padding = new Thickness(7, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.Parse(ev.Id == selectedId ? "#33464C" : "#20272B")),
                Foreground = new SolidColorBrush(Color.Parse(ev.Hidden ? "#8C979B" : "#DCE7EA")),
                BorderBrush = new SolidColorBrush(Color.Parse(ev.Id == selectedId ? "#6DAAB0" : "#303B40")),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
            };
            AutomationProperties.SetAutomationId(button, "Inspector.EventTrack.Row." + ev.Id);
            button.Click += (_, _) =>
            {
                selectedId = captured;
                selectedTrackIndex = CurrentVivid?.Events.FirstOrDefault(item => item.Id == captured)?.Track ?? selectedTrackIndex;
                syncing = true;
                try
                {
                    trackCombo.SelectedIndex = CurrentTracks().ToList().FindIndex(track => track.Index == selectedTrackIndex);
                }
                finally { syncing = false; }
                RenderList();
                LoadSelected();
                eventSelectedCallback?.Invoke(captured);
            };
            listPanel.Children.Add(button);
        }
    }

    private VividEvent? Selected()
    {
        var events = CurrentVivid?.Events;
        if (events == null || selectedId == null) return null;
        return events.FirstOrDefault(ev => ev.Id == selectedId);
    }

    private void LoadSelected()
    {
        var ev = Selected();
        syncing = true;
        try
        {
            if (ev == null)
            {
                startBox.Text = VividBeatPoint.FormatDisplay(Math.Max(0, currentBeatProvider()));
                if (shapeCombo.SelectedIndex == 0) endBox.Text = startBox.Text;
                hideButton.Content = "隐藏所选";
                UpdateShapeUi();
                return;
            }
            startBox.Text = VividBeatPoint.FormatDisplay(ev.StartBeat);
            endBox.Text = VividBeatPoint.FormatDisplay(ev.EndBeat);
            shapeCombo.SelectedIndex = ev.Range ? 1 : 0;
            typeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(VividEventTypes.All, ev.Type));
            laneCombo.SelectedIndex = Math.Clamp(ev.Lane + 1, 0, 20);
            ampBox.Text = ev.Amplitude.ToString("0.###", CultureInfo.InvariantCulture);
            hideButton.Content = ev.Hidden ? "显示所选" : "隐藏所选";
            UpdateShapeUi();
            UpdateAmpUi();
        }
        finally { syncing = false; }
        loadedSignature = EventSignature(Selected());
    }

    private void UpdateShapeUi()
    {
        var isRange = shapeCombo.SelectedIndex == 1;
        endBox.IsEnabled = isRange;
        if (!isRange && !string.IsNullOrWhiteSpace(startBox.Text)) endBox.Text = startBox.Text;
        shapeHint.Text = isRange
            ? "事件区间：红线位于起止拍之间时实时生效（消失/出现/抖动），或区间内切换单轨倍率。"
            : "事件点：单拍触发。红线越过该拍时切换 note消失/出现 状态或单轨变速倍率（持续到下一个事件）；note抖动覆盖该拍起 1 拍。";
    }

    private void UpdateAmpUi()
    {
        var type = VividEventTypes.All[Math.Clamp(typeCombo.SelectedIndex, 0, VividEventTypes.All.Length - 1)];
        ampBox.IsEnabled = type is VividEventTypes.LaneSpeed or VividEventTypes.NoteShake;
        ampLabel.Text = type == VividEventTypes.LaneSpeed ? "幅度（倍率，>1 加速）"
            : type == VividEventTypes.NoteShake ? "幅度（抖动强度 px）"
            : "幅度（此类型不使用）";
    }

    private void ApplyTypeDefaults()
    {
        if (syncing) return;
        var type = VividEventTypes.All[Math.Clamp(typeCombo.SelectedIndex, 0, VividEventTypes.All.Length - 1)];
        switch (type)
        {
            case VividEventTypes.LaneSpeed:
                ampBox.Text = "1.5";
                if (laneCombo.SelectedIndex <= 0) laneCombo.SelectedIndex = 1;
                break;
            case VividEventTypes.NoteShake:
                ampBox.Text = "8";
                break;
            default:
                ampBox.Text = "1";
                break;
        }
        UpdateAmpUi();
    }

    private void PushPlacementSettings()
    {
        if (syncing) return;
        var type = VividEventTypes.All[Math.Clamp(typeCombo.SelectedIndex, 0, VividEventTypes.All.Length - 1)];
        var lane = Math.Clamp(laneCombo.SelectedIndex - 1, -1, 19);
        if (type == VividEventTypes.LaneSpeed && lane < 0) lane = 0;
        var amp = double.TryParse(ampBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)
            ? parsed
            : 1;
        if (!ampBox.IsEnabled) amp = 1;
        placementChanged?.Invoke(placementCheck.IsChecked == true, type, lane, amp);
    }

    private bool CheckEditable(string operation)
    {
        var session = sessionProvider();
        if (session == null) return false;
        if (session.Document.Vivid is not { IsFlavor4K: true })
        {
            statusText.Text = "事件轨道仅 风味4K 谱面可用：请先在元数据中转为 风味4K。";
            return false;
        }
        if (session.IsReadOnly || !session.CanEditTiming)
        {
            statusText.Text = $"当前谱面没有编辑事件轨道的 Timing 权限（{operation}）。";
            return false;
        }
        return true;
    }

    private bool TryReadFields(out double startBeat, out double endBeat, out string type, out int lane, out double amplitude)
    {
        startBeat = 0;
        endBeat = 0;
        type = VividEventTypes.All[Math.Clamp(typeCombo.SelectedIndex, 0, VividEventTypes.All.Length - 1)];
        lane = Math.Clamp(laneCombo.SelectedIndex - 1, -1, 19);
        amplitude = 1;
        if (!VividBeatPoint.TryParseDisplay(startBox.Text, out startBeat, out _))
        {
            statusText.Text = "起始拍格式无效（界面拍从 1 开始，如 1 或 234,1/2）。";
            return false;
        }
        if (shapeCombo.SelectedIndex == 1)
        {
            if (!VividBeatPoint.TryParseDisplay(endBox.Text, out endBeat, out _))
            {
                statusText.Text = "结束拍格式无效（界面拍从 1 开始，如 5 或 234,1/2）。";
                return false;
            }
            if (endBeat <= startBeat + 1e-6)
            {
                statusText.Text = "事件区间的结束拍必须晚于起始拍。";
                return false;
            }
        }
        else endBeat = startBeat;
        if (!double.TryParse(ampBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out amplitude) || !double.IsFinite(amplitude))
            amplitude = 1;
        if (type == VividEventTypes.LaneSpeed)
        {
            if (lane < 0) lane = 0;
            amplitude = Math.Clamp(amplitude, 0.1, 8);
        }
        else if (type == VividEventTypes.NoteShake) amplitude = Math.Clamp(amplitude, 0, 100);
        else amplitude = 1;
        return true;
    }

    private VividEvent? ReadEventFromFields(VividEvent target)
    {
        if (!TryReadFields(out var start, out var end, out var type, out var lane, out var amplitude)) return null;
        target.Type = type;
        target.Range = shapeCombo.SelectedIndex == 1;
        target.Lane = lane;
        target.Amplitude = amplitude;
        target.SetStartBeat(start);
        target.SetEndBeat(target.Range ? end : start);
        target.Normalize();
        return target;
    }

    private void AddTrack()
    {
        if (!CheckEditable("新建事件轨道")) return;
        var session = sessionProvider()!;
        var vivid = session.Document.Vivid!;
        if (vivid.EffectiveEventTracks().Count >= VividEventTrack.MaxTracks)
        {
            statusText.Text = "最多只能放置 5 条事件轨道。";
            return;
        }
        var index = -1;
        session.Mutate(doc =>
        {
            var v = doc.Vivid!;
            var name = $"事件轨道 {v.EffectiveEventTracks().Count + 1}";
            index = v.AddEventTrack(name);
        });
        if (index < 0) return;
        selectedTrackIndex = index;
        statusText.Text = $"已新建事件轨道 {index + 1}（最多 5 条）。";
        SyncFromSession();
        onChanged();
    }

    private void RemoveTrack()
    {
        if (!CheckEditable("删除事件轨道")) return;
        var session = sessionProvider()!;
        var tracks = CurrentTracks();
        if (tracks.Count == 0 || selectedTrackIndex < 0 || tracks.All(track => track.Index != selectedTrackIndex))
        {
            statusText.Text = "请先选择要删除的事件轨道。";
            return;
        }
        var index = selectedTrackIndex;
        session.Mutate(doc =>
        {
            var v = doc.Vivid!;
            v.EventTracks.RemoveAll(track => track.Index == index);
            v.Events.RemoveAll(ev => ev.Track == index);
        });
        selectedId = null;
        selectedTrackIndex = -1;
        statusText.Text = $"已删除事件轨道 {index + 1} 及其事件。";
        SyncFromSession();
        onChanged();
    }

    private void AddEvent()
    {
        if (!CheckEditable("新建事件")) return;
        var session = sessionProvider()!;
        var vivid = session.Document.Vivid!;
        var tracks = CurrentTracks();
        if (tracks.Count == 0)
        {
            statusText.Text = "请先点「＋ 新建事件轨道」（最多 5 条）。";
            return;
        }
        if (selectedTrackIndex < 0 || tracks.All(track => track.Index != selectedTrackIndex))
        {
            statusText.Text = "请先在上方选择一条事件轨道。";
            return;
        }
        if (!TryReadFields(out _, out _, out _, out _, out _)) return;
        var ev = new VividEvent { Track = selectedTrackIndex, Hidden = false };
        if (ReadEventFromFields(ev) == null) return;
        var trackIndex = selectedTrackIndex;
        session.Mutate(doc =>
        {
            var v = doc.Vivid!;
            if (v.EventTracks.All(track => track.Index != trackIndex)) return;
            v.Events.Add(ev);
        });
        selectedId = ev.Id;
        statusText.Text = $"已新建事件：{Describe(ev)}";
        eventSelectedCallback?.Invoke(ev.Id);
        SyncFromSession();
        onChanged();
    }

    private void CommitSelected(string message)
    {
        var session = sessionProvider();
        var selected = Selected();
        if (session == null || selected == null)
        {
            statusText.Text = "请先在事件列表选择一个事件，或点「＋ 新建事件」。";
            return;
        }
        if (!CheckEditable("修改事件")) return;
        var id = selected.Id;
        if (!TryReadFields(out _, out _, out _, out _, out _)) return;
        session.Mutate(doc =>
        {
            var target = doc.Vivid?.Events.FirstOrDefault(ev => ev.Id == id);
            if (target != null) ReadEventFromFields(target);
        });
        statusText.Text = message;
        SyncFromSession();
        onChanged();
    }

    private void DeleteSelected()
    {
        var session = sessionProvider();
        var selected = Selected();
        if (session == null || selected == null)
        {
            statusText.Text = "请先选择要删除的事件。";
            return;
        }
        if (!CheckEditable("删除事件")) return;
        var id = selected.Id;
        session.Mutate(doc => doc.Vivid?.Events.RemoveAll(ev => ev.Id == id));
        selectedId = null;
        statusText.Text = "已删除所选事件。";
        eventSelectedCallback?.Invoke("");
        SyncFromSession();
        onChanged();
    }

    private void ToggleHidden()
    {
        var session = sessionProvider();
        var selected = Selected();
        if (session == null || selected == null)
        {
            statusText.Text = "请先选择要隐藏/显示的事件。";
            return;
        }
        if (!CheckEditable("隐藏事件")) return;
        var id = selected.Id;
        var hidden = false;
        session.Mutate(doc =>
        {
            var target = doc.Vivid?.Events.FirstOrDefault(ev => ev.Id == id);
            if (target == null) return;
            target.Hidden = !target.Hidden;
            hidden = target.Hidden;
        });
        statusText.Text = hidden ? "已隐藏所选事件（时间轴不预览、不生效）。" : "已显示所选事件。";
        SyncFromSession();
        onChanged();
    }

    private static string Describe(VividEvent ev)
    {
        var beats = ev.Range
            ? $"{VividBeatPoint.FormatDisplay(ev.StartBeat)} → {VividBeatPoint.FormatDisplay(ev.EndBeat)}"
            : VividBeatPoint.FormatDisplay(ev.StartBeat);
        return $"轨{ev.Track + 1} · 拍{beats} · {(ev.Range ? "区间" : "点")} · {ev.Type}";
    }
}
