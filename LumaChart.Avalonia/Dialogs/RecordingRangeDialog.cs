using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Dialogs;

internal sealed record RecordingRangeSettings(
    string Format, int Fps, int Width, int Height, double StartBeat, double EndBeat);

/// <summary>
/// Screenshot-region recording options. Output size is fixed to the selected
/// region (1:1); format is chosen with three toggle buttons (not a fixed combo),
/// start/end beats are editable beat-to-beat and can be filled from the redline.
/// </summary>
internal sealed class RecordingRangeDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = new SolidColorBrush(Color.Parse("#101315"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));

    private readonly TextBox fpsBox = new() { Text = "30", FontSize = 11 };
    private readonly TextBox startBeatBox = new() { FontSize = 11 };
    private readonly TextBox endBeatBox = new() { FontSize = 11 };
    private readonly TextBlock status = new() { Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly Button[] formatButtons;
    private string format = "mp4";
    private readonly int outputWidth;
    private readonly int outputHeight;
    private readonly double initialStartBeat;
    private readonly double initialEndBeat;

    internal RecordingRangeSettings? Result { get; private set; }

    internal RecordingRangeDialog(Rect region, double startBeat, double endBeat, double durationMs, double? currentBeat = null)
    {
        initialStartBeat = Math.Max(0, startBeat);
        initialEndBeat = Math.Max(initialStartBeat + 0.01, endBeat);
        outputWidth = Math.Max(2, (int)Math.Round(region.Width));
        outputHeight = Math.Max(2, (int)Math.Round(region.Height));
        Title = "录制截屏区域";
        Width = 560;
        Height = 600;
        MinWidth = 480;
        MinHeight = 520;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12;
        AutomationProperties.SetAutomationId(this, "RecordingRange.Dialog");

        var header = new Border
        {
            Background = PanelBrush, Padding = new Thickness(14, 9),
            Child = new TextBlock { Text = "录制截屏区域并渲染", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = TextBrush }
        };

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = $"截屏区域：{outputWidth}×{outputHeight} px（输出固定为截屏尺寸 1:1，可包含轨道及周边）。只录制该矩形，按下方拍范围逐帧滚动拍摄。",
            Foreground = TextBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = "起止拍为拍到拍（支持 234,1/2 或 234.5）。可在时间轴录制模式下单击两次取红线作为起点/终点，再按 Enter 回来。",
            Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap
        });

        // ---- format as explicit toggle buttons (always visible, never a fixed combo) ----
        body.Children.Add(new TextBlock { Text = "输出格式", Foreground = MutedBrush, FontSize = 10 });
        formatButtons = new Button[3];
        var formatRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var formats = new[] { ("MP4 视频（含音频）", "mp4"), ("GIF 动图（无音轨）", "gif"), ("PNG 序列 + WAV 音频", "png") };
        for (var i = 0; i < formats.Length; i++)
        {
            var (label, key) = formats[i];
            var button = new Button
            {
                Content = label, FontSize = 11, MinHeight = 32, Padding = new Thickness(10, 5),
                Margin = new Thickness(0, 0, 6, 4),
                Background = new SolidColorBrush(Color.Parse("#22282D")),
                Foreground = TextBrush, BorderBrush = StrokeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5)
            };
            var captured = key;
            AutomationProperties.SetAutomationId(button, "RecordingRange.Format." + key.ToUpperInvariant());
            button.Click += (_, _) => SelectFormat(captured);
            formatButtons[i] = button;
            formatRow.Children.Add(button);
        }
        body.Children.Add(formatRow);
        SelectFormat("mp4");

        // ---- beat-to-beat range ----
        var beatRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*") };
        var startField = Field("起始拍", startBeatBox, "RecordingRange.StartBeat");
        var endField = Field("结束拍（拍到拍）", endBeatBox, "RecordingRange.EndBeat");
        Grid.SetColumn(endField, 2);
        beatRow.Children.Add(startField);
        beatRow.Children.Add(endField);
        body.Children.Add(beatRow);
        startBeatBox.Text = VividBeatPoint.FormatDisplay(initialStartBeat);
        endBeatBox.Text = VividBeatPoint.FormatDisplay(initialEndBeat);
        startBeatBox.TextChanged += (_, _) => UpdateDurationLabel();
        endBeatBox.TextChanged += (_, _) => UpdateDurationLabel();

        var quickRow = new WrapPanel { Orientation = Orientation.Horizontal };
        quickRow.Children.Add(MiniButton("快捷填入：起点→终点（默认区域范围）", "RecordingRange.FillDefault", () =>
        {
            startBeatBox.Text = VividBeatPoint.FormatDisplay(initialStartBeat);
            endBeatBox.Text = VividBeatPoint.FormatDisplay(initialEndBeat);
            status.Text = "已填回框选区域对应的起止拍。";
            status.Foreground = MutedBrush;
        }));
        if (currentBeat.HasValue)
        {
            var redline = Math.Max(0, currentBeat.Value);
            quickRow.Children.Add(MiniButton("起点=当前红线", "RecordingRange.StartAtRedline", () =>
            {
                startBeatBox.Text = VividBeatPoint.FormatDisplay(redline);
                status.Text = $"起始拍已设为红线拍 {VividBeatPoint.FormatDisplay(redline)}。";
                status.Foreground = MutedBrush;
            }));
            quickRow.Children.Add(MiniButton("终点=当前红线", "RecordingRange.EndAtRedline", () =>
            {
                endBeatBox.Text = VividBeatPoint.FormatDisplay(redline);
                status.Text = $"结束拍已设为红线拍 {VividBeatPoint.FormatDisplay(redline)}。";
                status.Foreground = MutedBrush;
            }));
        }
        quickRow.Children.Add(MiniButton("终点=起点+4拍", "RecordingRange.FourBeats", () =>
        {
            var s = VividBeatPoint.TryParseDisplay(startBeatBox.Text, out var parsed, out _) ? parsed : initialStartBeat;
            endBeatBox.Text = VividBeatPoint.FormatDisplay(s + 4);
        }));
        body.Children.Add(quickRow);

        var fpsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        fpsRow.Children.Add(new TextBlock { Text = "帧率 FPS（5–60）", Foreground = MutedBrush, FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        fpsBox.Width = 64; fpsBox.MinHeight = 28;
        AutomationProperties.SetAutomationId(fpsBox, "RecordingRange.Fps");
        fpsRow.Children.Add(fpsBox);
        fpsRow.Children.Add(new TextBlock { Text = $"输出：{outputWidth}×{outputHeight}（截屏尺寸）", Foreground = MutedBrush, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        body.Children.Add(fpsRow);

        body.Children.Add(status);
        status.Text = "MP4 含歌曲音频 + Key 音（遵守 Key 音策略：隐藏组/关闭 Key 音的 Note/长条尾音开关等）。";

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(14, 0, 14, 12) };
        var cancel = MakeButton("取消");
        AutomationProperties.SetAutomationId(cancel, "RecordingRange.Cancel");
        cancel.Click += (_, _) => Close();
        var start = MakeButton("开始录制并渲染", true);
        AutomationProperties.SetAutomationId(start, "RecordingRange.Start");
        start.Click += (_, _) =>
        {
            if (!int.TryParse(fpsBox.Text, out var fps)) fps = 30;
            fps = Math.Clamp(fps, 5, 60);
            if (!VividBeatPoint.TryParseDisplay(startBeatBox.Text, out var parsedStart, out _)) parsedStart = initialStartBeat;
            if (!VividBeatPoint.TryParseDisplay(endBeatBox.Text, out var parsedEnd, out _)) parsedEnd = initialEndBeat;
            parsedStart = Math.Max(0, parsedStart);
            if (parsedEnd <= parsedStart + 0.01)
            {
                status.Text = "结束拍必须晚于起始拍。";
                status.Foreground = Brushes.OrangeRed;
                return;
            }
            Result = new RecordingRangeSettings(format, fps, outputWidth, outputHeight, parsedStart, parsedEnd);
            Close(Result);
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(start);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(header);
        var scroll = new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;
        UpdateDurationLabel();
    }

    private void SelectFormat(string selected)
    {
        format = selected;
        var keys = new[] { "mp4", "gif", "png" };
        for (var i = 0; i < formatButtons.Length; i++)
        {
            var active = keys[i] == selected;
            formatButtons[i].Background = new SolidColorBrush(Color.Parse(active ? "#3B5A60" : "#22282D"));
            formatButtons[i].BorderBrush = new SolidColorBrush(Color.Parse(active ? "#9BDCE3" : "#3B474D"));
            formatButtons[i].Foreground = new SolidColorBrush(Color.Parse(active ? "#F2FBFC" : "#C8D2D5"));
            formatButtons[i].BorderThickness = new Thickness(active ? 1.5 : 1);
        }
        if (status != null)
            status.Text = selected switch
            {
                "mp4" => "MP4 含歌曲音频 + Key 音（遵守 Key 音策略）；输出固定为截屏尺寸。",
                "gif" => "GIF 动图无音轨；如需声音请选择 MP4 或 PNG+WAV。",
                _ => "PNG 序列输出到所选目录，并在同目录写入混音后的 audio_mix.wav。"
            };
    }

    private void UpdateDurationLabel()
    {
        // Keep status readable while editing the beat range; actual duration is computed on start.
        if (status == null || !VividBeatPoint.TryParseDisplay(startBeatBox.Text, out var s, out _) ||
            !VividBeatPoint.TryParseDisplay(endBeatBox.Text, out var e, out _) || e <= s) return;
        if (format == "mp4")
            status.Text = $"MP4（{outputWidth}×{outputHeight}）· 范围 {VividBeatPoint.FormatDisplay(s)} → {VividBeatPoint.FormatDisplay(e)}（{e - s:0.###} 拍），含歌曲音频 + Key 音。";
    }

    private static Control Field(string label, TextBox box, string id)
    {
        box.MinHeight = 30;
        box.FontSize = 11;
        AutomationProperties.SetAutomationId(box, id);
        return new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label, Foreground = MutedBrush, FontSize = 10 }, box } };
    }

    private static Button MiniButton(string text, string id, Action click)
    {
        var button = new Button
        {
            Content = text, FontSize = 10, MinHeight = 28, Padding = new Thickness(8, 3),
            Margin = new Thickness(0, 0, 6, 5),
            Background = new SolidColorBrush(Color.Parse("#22282D")), Foreground = TextBrush,
            BorderBrush = StrokeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4)
        };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button MakeButton(string text, bool accent = false) => new()
    {
        Content = text,
        FontSize = 11,
        MinHeight = 32,
        Padding = new Thickness(12, 5),
        Background = accent ? AccentBrush : new SolidColorBrush(Color.Parse("#22282D")),
        Foreground = accent ? new SolidColorBrush(Color.Parse("#101315")) : TextBrush,
        BorderBrush = accent ? AccentBrush : StrokeBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5)
    };
}
