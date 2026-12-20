using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LumaChart.Avalonia.Controls;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Avalonia.Media;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>
/// Background video alignment workbench (v2). Frames are decoded asynchronously
/// on a worker thread; the window is movable via its header. Instead of trying
/// to judge a laggy live video while music plays, the user picks the video
/// frame (V) and the matching audio/chart time (A) and clicks one button:
/// offset = V − A. A live check line shows which audio time the current video
/// frame maps to (and whether it matches A). "试播" optionally plays the main
/// audio while frames follow audioTime + offset.
/// </summary>
internal sealed class VideoSyncDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = Brush("#101315");
    private static readonly IBrush PanelBrush = Brush("#181C1F");
    private static readonly IBrush StrokeBrush = Brush("#3B474D");
    private static readonly IBrush AccentBrush = Brush("#79B8BD");
    private static readonly IBrush TextBrush = Brush("#E3E8E9");
    private static readonly IBrush MutedBrush = Brush("#93A0A5");
    private static readonly IBrush WarnBrush = Brush("#D39A88");
    private static readonly IBrush OkBrush = Brush("#8FC4A5");

    private readonly string videoFileName;
    private readonly Func<double> audioMsProvider;
    private readonly Func<double> totalMsProvider;
    private readonly Func<double> redlineMsProvider;
    private readonly Func<bool> isPlayingProvider;
    private readonly Func<double, double> msToBeat;
    private readonly Func<double, double> beatToMs;
    private readonly VideoAlignmentStrip alignStrip = new();
    private readonly Func<Task> togglePlayAsync;
    private readonly Func<double, Task> seekAsync;
    private readonly Func<double, Task<string?>> saveOffsetAsync;
    private readonly double fontScale;
    private readonly FfmpegVideoPreview decoder;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(45) };

    private readonly Image previewImage = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock previewInfo = new();
    private readonly TextBlock videoTimeText = new();
    private readonly TextBlock audioTimeText = new();
    private readonly TextBlock audioLiveText = new();
    private readonly TextBlock alignResultText = new();
    private readonly TextBlock offsetHint = new();
    private readonly TextBlock statusText = new();
    private readonly Slider videoSlider = new();
    private readonly Slider audioSlider = new();
    private readonly TextBox offsetBox = new();
    private readonly Button playButton = new() { Content = "▶ 试播对齐（播放主音频）" };
    private readonly Button saveButton = new() { Content = "保存对轴" };
    private readonly Button closeButton = new() { Content = "关闭" };

    private WriteableBitmap? bitmap;
    private double lastRequestedVideoMs = double.NaN;
    private double offsetMs;
    private bool syncingOffset;
    private bool syncingSliders;
    private bool disposed;
    private bool infoUpdated;
    private DateTime lastVideoChangeUtc = DateTime.MinValue;
    private DateTime lastTextRefreshUtc = DateTime.MinValue;
    private bool wasPlaying;
    private string lastLiveText = "";
    private double lastLiveVideoShown = double.NaN;
    private readonly object pausedGate = new();
    private FfmpegVideoPreview.PlaybackSession? playSession;
    private DateTime playSessionStartUtc;
    private long playFrameSerial;
    private bool pausedDecodeInFlight;
    private double pausedPendingTarget = double.NaN;
    private long pausedFrameSerial;
    private long shownPausedFrameSerial;
    private byte[]? pausedFrameBytes;
    private int pausedFrameW, pausedFrameH;
    private int previewW, previewH;

    internal VideoSyncDialog(
        string videoFileName,
        string videoPath,
        double initialOffsetMs,
        double uiScale,
        double fontScale,
        Func<double> audioMsProvider,
        Func<double> totalMsProvider,
        Func<double> redlineMsProvider,
        Func<bool> isPlayingProvider,
        Func<double, double> msToBeat,
        Func<double, double> beatToMs,
        Func<Task> togglePlayAsync,
        Func<double, Task> seekAsync,
        Func<double, Task<string?>> saveOffsetAsync)
    {
        this.videoFileName = videoFileName;
        this.audioMsProvider = audioMsProvider;
        this.totalMsProvider = totalMsProvider;
        this.redlineMsProvider = redlineMsProvider;
        this.isPlayingProvider = isPlayingProvider;
        this.msToBeat = msToBeat;
        this.beatToMs = beatToMs;
        this.togglePlayAsync = togglePlayAsync;
        alignStrip.BeatToMs = beatToMs;
        alignStrip.MsToBeat = msToBeat;
        this.seekAsync = seekAsync;
        this.saveOffsetAsync = saveOffsetAsync;
        this.fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        this.offsetMs = double.IsFinite(initialOffsetMs) ? initialOffsetMs : 0;
        uiScale = double.IsFinite(uiScale) ? Math.Clamp(uiScale, .8, 1.6) : 1;
        decoder = new FfmpegVideoPreview(videoPath);

        Title = "背景视频对轴";
        // Stay inside the screen at every DPI scale; the body scrolls if the
        // owner window is very short. (Multiplying by uiScale made the dialog
        // taller than a 1080p screen at 150% scaling.)
        Width = 960;
        Height = 700;
        MinWidth = 760;
        MinHeight = 520;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12 * this.fontScale;
        AutomationProperties.SetAutomationId(this, "VideoSync.Dialog");
        AutomationProperties.SetName(this, "背景视频对轴");

        offsetBox.Text = this.offsetMs.ToString("0.###", CultureInfo.InvariantCulture);
        offsetBox.Width = 110 * this.fontScale;
        StyleInput(offsetBox);
        AutomationProperties.SetAutomationId(offsetBox, "VideoSync.Offset");
        AutomationProperties.SetAutomationId(videoSlider, "VideoSync.VideoSlider");
        AutomationProperties.SetAutomationId(audioSlider, "VideoSync.AudioSlider");
        AutomationProperties.SetAutomationId(previewImage, "VideoSync.Preview");
        AutomationProperties.SetAutomationId(statusText, "VideoSync.Status");
        AutomationProperties.SetAutomationId(alignResultText, "VideoSync.AlignResult");
        AutomationProperties.SetAutomationId(playButton, "VideoSync.Play");
        AutomationProperties.SetAutomationId(saveButton, "VideoSync.Save");
        AutomationProperties.SetAutomationId(closeButton, "VideoSync.Close");
        AutomationProperties.SetAutomationId(videoTimeText, "VideoSync.VideoTime");
        AutomationProperties.SetAutomationId(audioTimeText, "VideoSync.AudioTime");

        StyleButton(playButton);
        StyleButton(saveButton);
        saveButton.Background = AccentBrush;
        saveButton.Foreground = new SolidColorBrush(Color.Parse("#101315"));
        saveButton.BorderThickness = new Thickness(0);
        saveButton.FontWeight = FontWeight.SemiBold;
        StyleButton(closeButton);

        var defaultTotal = Math.Max(1000, SafeTotal());
        var defaultVideoDuration = 60000.0;
        videoSlider.Minimum = 0;
        videoSlider.Maximum = defaultVideoDuration;
        videoSlider.Value = Math.Clamp(0, 0, defaultVideoDuration);
        videoSlider.HorizontalAlignment = HorizontalAlignment.Stretch;
        videoSlider.ValueChanged += (_, _) =>
        {
            if (syncingSliders) return;
            lastVideoChangeUtc = DateTime.UtcNow;
            UpdateAlignmentCheck();
        };
        audioSlider.Minimum = 0;
        audioSlider.Maximum = defaultTotal;
        audioSlider.Value = Math.Clamp(SafeRedlineMs(), 0, defaultTotal);
        audioSlider.HorizontalAlignment = HorizontalAlignment.Stretch;
        audioSlider.ValueChanged += (_, _) =>
        {
            if (syncingSliders) return;
            UpdateAlignmentCheck();
        };

        offsetBox.TextChanged += (_, _) =>
        {
            if (syncingOffset) return;
            if (double.TryParse((offsetBox.Text ?? string.Empty).Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
            {
                offsetMs = Math.Clamp(parsed, -600_000, 600_000);
                ResetPreviewForOffsetChange();
                UpdateAlignmentCheck();
            }
            else
            {
                offsetHint.Foreground = WarnBrush;
                offsetHint.Text = "偏移需为毫秒数（可正可负）。";
            }
        };

        playButton.Click += async (_, _) =>
        {
            try
            {
                await togglePlayAsync();
                lastRequestedVideoMs = double.NaN;
                playButton.Content = SafeIsPlaying() ? "⏸ 暂停试播" : "▶ 试播对齐（播放主音频）";
            }
            catch (Exception exception) { ShowStatus("播放控制失败：" + exception.Message, WarnBrush); }
        };
        saveButton.Click += async (_, _) => await SaveAsync();
        closeButton.Click += (_, _) => Close(false);

        previewInfo.Foreground = MutedBrush;
        previewInfo.FontSize = 10.5 * this.fontScale;
        previewInfo.TextWrapping = TextWrapping.Wrap;
        previewInfo.Text = "正在后台线程打开视频…";
        videoTimeText.Foreground = TextBrush;
        videoTimeText.FontSize = 11.5 * this.fontScale;
        audioTimeText.Foreground = TextBrush;
        audioTimeText.FontSize = 11.5 * this.fontScale;
        audioLiveText.Foreground = MutedBrush;
        audioLiveText.FontSize = 10.5 * this.fontScale;
        alignResultText.Foreground = AccentBrush;
        alignResultText.FontSize = 11.5 * this.fontScale;
        alignResultText.FontWeight = FontWeight.SemiBold;
        alignResultText.TextWrapping = TextWrapping.Wrap;
        offsetHint.Foreground = MutedBrush;
        offsetHint.FontSize = 11 * this.fontScale;
        offsetHint.TextWrapping = TextWrapping.Wrap;
        statusText.Foreground = MutedBrush;
        statusText.FontSize = 11 * this.fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.Text = "拖动顶部标题可移动窗口。先选「视频对齐帧」，再设「音频/谱面基准时间」，点「对齐」即可；偏移 = 视频时间 − 基准时间。";

        alignStrip.OffsetDragged += next =>
        {
            offsetMs = Math.Clamp(next, -600_000, 600_000);
            UpdateOffsetText();
            ResetPreviewForOffsetChange();
            UpdateAlignmentCheck();
            ShowStatus("拖动视频轴：偏移 = " + offsetMs.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) +
                       " ms（松开后可点「保存对轴」烘焙到 MalodyV 视频）。", AccentBrush);
        };
        Content = BuildContent();
        AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, true);
        UpdateOffsetText();
        UpdateAlignmentCheck();
        timer.Tick += async (_, _) => await TickAsync();
        timer.Start();
        Closed += (_, _) => DisposeDecoder();
        _ = TickAsync();
    }

    private double SafeTotal()
    {
        try { return Math.Max(1000, totalMsProvider()); } catch { return 60000; }
    }

    private double SafeAudioMs()
    {
        try
        {
            var v = audioMsProvider();
            return double.IsFinite(v) ? Math.Max(0, v) : 0;
        }
        catch { return 0; }
    }

    private double SafeRedlineMs()
    {
        try
        {
            var v = redlineMsProvider();
            return double.IsFinite(v) ? Math.Max(0, v) : 0;
        }
        catch { return 0; }
    }

    private bool SafeIsPlaying()
    {
        try { return isPlayingProvider(); } catch { return false; }
    }

    private double BeatOf(double ms)
    {
        try { var b = msToBeat(Math.Max(0, ms)); return double.IsFinite(b) ? b : 0; } catch { return 0; }
    }

    private Control BuildContent()
    {
        var headerTitle = new TextBlock
        {
            Text = "视频对轴 — " + videoFileName,
            Foreground = TextBrush,
            FontSize = 15.5 * fontScale,
            FontWeight = FontWeight.SemiBold,
            Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        var headerHint = new TextBlock
        {
            Text = "两步对轴：① 选视频帧 V ② 选它对应的音频/谱面时间 A → 对齐（偏移 = V − A）；也可直接拖动下方视频轴。",
            Foreground = MutedBrush,
            FontSize = 10.5 * fontScale,
            TextWrapping = TextWrapping.Wrap,
            Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        var headerBar = new Border
        {
            Background = PanelBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 6),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new StackPanel { Spacing = 3, Children = { headerTitle, headerHint } }
        };
        headerBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                try { BeginMoveDrag(e); } catch { }
            }
        };

        var previewBorder = new Border
        {
            Background = Brushes.Black,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Height = 210,
            Child = previewImage
        };

        // ① video position
        var videoControls = new WrapPanel
        {
            Children =
            {
                MakeSmallButton("−1s", () => ShiftVideo(-1000)),
                MakeSmallButton("−1帧", () => ShiftVideo(-33)),
                MakeSmallButton("+1帧", () => ShiftVideo(33)),
                MakeSmallButton("+1s", () => ShiftVideo(1000))
            }
        };
        var videoSection = Section("① 视频对齐帧（拖动滑块或用 −/+ 按钮找到要对齐的画面）", videoTimeText, videoSlider, videoControls);

        // ② audio reference
        var redlineButton = MakeSmallButton("用当前红线时间", () => SetAudioBaseline(SafeRedlineMs()));
        var audioControls = new WrapPanel
        {
            Children =
            {
                MakeSmallButton("−1s", () => ShiftAudio(-1000)),
                MakeSmallButton("−100ms", () => ShiftAudio(-100)),
                MakeSmallButton("+100ms", () => ShiftAudio(100)),
                MakeSmallButton("+1s", () => ShiftAudio(1000)),
                redlineButton,
                MakeSmallButton("在主编辑器定位", async () => { await seekAsync(audioSlider.Value); })
            }
        };
        var audioSection = Section("② 音频 / 谱面基准时间（这一帧应对应哪一刻音乐）", audioTimeText, audioLiveText, audioSlider, audioControls);

        // ③ align button
        var alignButton = new Button
        {
            Content = "✓ 对齐：视频当前帧 ↔ 基准时间（偏移 = V − A）",
            Background = AccentBrush,
            Foreground = new SolidColorBrush(Color.Parse("#101315")),
            BorderThickness = new Thickness(0),
            FontWeight = FontWeight.SemiBold,
            FontSize = 12.5 * fontScale,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAutomationId(alignButton, "VideoSync.Align");
        alignButton.Click += (_, _) => ApplyOneClickAlignment();

        // offset row
        var offsetRow = new WrapPanel
        {
            Children =
            {
                new TextBlock { Text = "视频偏移 (ms) = V − A", Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center },
                MakeSmallButton("−100", () => NudgeOffset(-100)),
                MakeSmallButton("−10", () => NudgeOffset(-10)),
                offsetBox,
                MakeSmallButton("+10", () => NudgeOffset(10)),
                MakeSmallButton("+100", () => NudgeOffset(100))
            }
        };

        var buttons = new WrapPanel
        {
            Children = { playButton, saveButton, closeButton }
        };
        previewInfo.TextWrapping = TextWrapping.Wrap;
        previewInfo.FontSize = 10.5 * fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;

        var sectionsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8
        };
        var videoCard = Card(videoSection);
        var audioCard = Card(audioSection);
        Grid.SetColumn(videoCard, 0);
        Grid.SetColumn(audioCard, 1);
        sectionsGrid.Children.Add(videoCard);
        sectionsGrid.Children.Add(audioCard);

        var alignCard = Card(new StackPanel
        {
            Spacing = 6,
            Children = { alignButton, alignResultText, offsetRow, offsetHint }
        });

        var body = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                previewBorder,
                previewInfo,
                alignStrip,
                sectionsGrid,
                alignCard
            }
        };
        var footer = new StackPanel
        {
            Spacing = 4,
            Children = { buttons, statusText }
        };
        var root = new Grid
        {
            Margin = new Thickness(12),
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 6
        };
        Grid.SetRow(headerBar, 0);
        root.Children.Add(headerBar);
        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    private static Control Card(Control content) => new Border
    {
        Background = PanelBrush,
        BorderBrush = StrokeBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(10, 8),
        Child = content
    };

    private Control Section(string title, params Control[] children)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(new TextBlock { Text = title, Foreground = MutedBrush, FontSize = 10.5 * fontScale, TextWrapping = TextWrapping.Wrap });
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private Button MakeSmallButton(string label, Action onClick)
    {
        var button = new Button { Content = label };
        StyleButton(button);
        button.Padding = new Thickness(8, 3);
        button.Margin = new Thickness(0, 0, 5, 4);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Click += (_, _) => onClick();
        return button;
    }

    private void ShiftVideo(double deltaMs)
    {
        var max = Math.Max(1000, decoder.DurationMs > 0 ? decoder.DurationMs : videoSlider.Maximum);
        lastVideoChangeUtc = DateTime.UtcNow;
        videoSlider.Value = Math.Clamp(videoSlider.Value + deltaMs, 0, max);
    }

    private void ShiftAudio(double deltaMs)
    {
        audioSlider.Value = Math.Clamp(audioSlider.Value + deltaMs, 0, Math.Max(1000, audioSlider.Maximum));
        UpdateAlignmentCheck();
    }

    private void SetAudioBaseline(double ms)
    {
        audioSlider.Value = Math.Clamp(ms, 0, Math.Max(1000, audioSlider.Maximum));
        UpdateAlignmentCheck();
    }

    private void NudgeOffset(double delta)
    {
        offsetMs = Math.Clamp(offsetMs + delta, -600_000, 600_000);
        UpdateOffsetText();
        ResetPreviewForOffsetChange();
        UpdateAlignmentCheck();
    }

    private void ResetPreviewForOffsetChange()
    {
        lastRequestedVideoMs = double.NaN;
        if (!SafeIsPlaying() || playSession == null) return;
        // The live stream was opened at the previous target video time. Reopen
        // it at the new target so a small offset edit does not leave the picture
        // trailing behind the aligned slider/audio until the 900ms jump guard.
        decoder.StopPlaybackSession();
        playSession = null;
    }

    private void UpdateOffsetText()
    {
        syncingOffset = true;
        try { offsetBox.Text = offsetMs.ToString("0.###", CultureInfo.InvariantCulture); }
        finally { syncingOffset = false; }
        offsetHint.Foreground = MutedBrush;
        offsetHint.Text = "当前偏移 = " + offsetMs.ToString("0.###", CultureInfo.InvariantCulture) +
                          " ms（视频时间 = 音频时间 + 偏移；正数跳过视频开头，负数开头黑屏等待）";
    }

    private void ApplyOneClickAlignment()
    {
        var videoMs = videoSlider.Value;
        var audioMs = audioSlider.Value;
        offsetMs = Math.Clamp(videoMs - audioMs, -600_000, 600_000);
        UpdateOffsetText();
        ResetPreviewForOffsetChange();
        UpdateAlignmentCheck();
        ShowStatus("已计算偏移：V − A = " + offsetMs.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) +
                   " ms；点「保存对轴」写入谱面。", OkBrush);
    }

    private void UpdateAlignmentCheck()
    {
        var v = videoSlider.Value;
        var a = audioSlider.Value;
        videoTimeText.Text = $"视频时间 V = {v.ToString("0.###", CultureInfo.InvariantCulture)} ms（帧步进 33ms；共 " +
                             (decoder.DurationMs > 0 ? decoder.DurationMs.ToString("0", CultureInfo.InvariantCulture) : "?") + " ms）";
        audioTimeText.Text = $"基准时间 A = {a.ToString("0.###", CultureInfo.InvariantCulture)} ms · 拍 " +
                             BeatOf(a).ToString("0.###", CultureInfo.InvariantCulture) +
                             "（红线当前 " + SafeRedlineMs().ToString("0", CultureInfo.InvariantCulture) + " ms）";
        var mappedAudio = v - offsetMs;
        var mappedBeat = BeatOf(mappedAudio);
        var diff = mappedAudio - a;
        var aligned = Math.Abs(diff) <= 25;
        alignResultText.Foreground = aligned ? OkBrush : AccentBrush;
        alignResultText.Text = (aligned ? "✓ 已对齐：" : "对齐检查：") +
                               $"当前视频帧 V={v:0.###} ms 对应音频 {mappedAudio:0.###} ms（拍 {mappedBeat:0.###}）；" +
                               $"基准 A={a:0.###} ms，差 {diff:+0.###;-0.###;0} ms";
    }

    private async Task TickAsync()
    {
        if (disposed) return;
        try
        {
            var now = DateTime.UtcNow;
            var total = SafeTotal();
            var maxAudio = Math.Max(1000, total);
            if (audioSlider.Maximum < maxAudio - 1 || audioSlider.Maximum > maxAudio + 5000)
            {
                syncingSliders = true;
                try { audioSlider.Maximum = maxAudio; } finally { syncingSliders = false; }
            }
            if (!infoUpdated && decoder.ProbeFinished)
            {
                infoUpdated = true;
                if (decoder.Width <= 0 || decoder.Height <= 0)
                {
                    previewInfo.Text = "视频预览不可用：" + (decoder.ProbeError ?? "ffmpeg 无法读取视频") + "（仍可手动输入偏移）";
                    ShowStatus("视频预览不可用：" + (decoder.ProbeError ?? "ffmpeg 无法读取视频"), WarnBrush);
                }
                else
                {
                    var videoDuration = decoder.DurationMs > 1 ? decoder.DurationMs : 60000;
                    syncingSliders = true;
                    try { videoSlider.Maximum = videoDuration; } finally { syncingSliders = false; }
                    (previewW, previewH) = decoder.GetPreviewSize(480);
                    previewInfo.Text = $"视频：{videoFileName} · {decoder.Width}×{decoder.Height} · " +
                                       (decoder.DurationMs > 1 ? decoder.DurationMs.ToString("0", CultureInfo.InvariantCulture) + " ms" : "时长未知") +
                                       $"（ffmpeg 预览：{previewW}×{previewH}，暂停按需单帧 / 试播低帧率流）";
                }
            }

            alignStrip.TotalMs = maxAudio;
            alignStrip.VideoDurationMs = Math.Max(1000, videoSlider.Maximum);
            alignStrip.OffsetMs = offsetMs;
            alignStrip.AudioMs = audioSlider.Value;
            alignStrip.PlayheadMs = Math.Clamp(SafeAudioMs(), 0, maxAudio);
            alignStrip.InvalidateVisual();
            var playing = SafeIsPlaying();
            if (playing != wasPlaying)
            {
                wasPlaying = playing;
                lastRequestedVideoMs = double.NaN;
                lastTextRefreshUtc = DateTime.MinValue;
                if (!playing)
                {
                    decoder.StopPlaybackSession();
                    playSession = null;
                    UpdateAlignmentCheck();
                }
            }
            playButton.Content = playing ? "⏸ 暂停试播" : "▶ 试播对齐（播放主音频）";
            var liveAudio = SafeAudioMs();
            var refreshText = (now - lastTextRefreshUtc).TotalMilliseconds >= 120;
            if (refreshText) lastTextRefreshUtc = now;

            if (playing)
            {
                var targetVideoMs = liveAudio + offsetMs;
                if (refreshText)
                {
                    var live = $"试播中：音频 {liveAudio:0} ms（拍 {BeatOf(liveAudio):0.###}） → 视频 {Math.Max(0, targetVideoMs):0} ms";
                    if (live != lastLiveText) { audioLiveText.Text = live; lastLiveText = live; }
                    if (double.IsNaN(lastLiveVideoShown) || Math.Abs(lastLiveVideoShown - targetVideoMs) >= 60)
                    {
                        lastLiveVideoShown = targetVideoMs;
                        videoTimeText.Text = $"试播中：视频时间（音频 + 偏移）= {Math.Max(0, targetVideoMs):0} ms";
                    }
                }
                targetVideoMs = Math.Clamp(targetVideoMs, 0, Math.Max(1, videoSlider.Maximum));
                if (previewW > 0)
                {
                    if (playSession == null) StartPlaybackSession(targetVideoMs);
                    else
                    {
                        // Restart the stream if the playhead jumped away from it.
                        var elapsed = (now - playSessionStartUtc).TotalMilliseconds;
                        if (Math.Abs(playSession.StartMs + elapsed - targetVideoMs) > 900)
                            StartPlaybackSession(targetVideoMs);
                    }
                }
                syncingSliders = true;
                try
                {
                    if (Math.Abs(videoSlider.Value - targetVideoMs) >= 15) videoSlider.Value = targetVideoMs;
                }
                finally { syncingSliders = false; }
                if (playSession != null &&
                    playSession.TryTakeLatest(ref playFrameSerial, out var pixels, out var fw, out var fh) && pixels != null)
                {
                    ApplyFrame(pixels, fw, fh);
                }
            }
            else
            {
                if (refreshText)
                {
                    var live = $"主编辑器当前音频/红线时间：{liveAudio:0} ms（拍 {BeatOf(liveAudio):0.###}）；试播时视频将按 音频时间 + 偏移 跟随";
                    if (live != lastLiveText) { audioLiveText.Text = live; lastLiveText = live; }
                }
                var targetVideoMs = videoSlider.Value;
                // Paused / manual scrub: debounce, then one fast ffmpeg single-frame decode.
                if (previewW > 0 &&
                    (now - lastVideoChangeUtc).TotalMilliseconds >= 70 &&
                    (double.IsNaN(lastRequestedVideoMs) || Math.Abs(lastRequestedVideoMs - targetVideoMs) >= 4))
                {
                    lastRequestedVideoMs = targetVideoMs;
                    RequestPausedFrame(targetVideoMs);
                }
                if (pausedFrameSerial != shownPausedFrameSerial)
                {
                    var bytes = pausedFrameBytes;
                    var w = pausedFrameW;
                    var h = pausedFrameH;
                    var serial = pausedFrameSerial;
                    if (bytes != null && w > 0 && h > 0)
                    {
                        ApplyFrame(bytes, w, h);
                        shownPausedFrameSerial = serial;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            ShowStatus("刷新预览失败：" + exception.Message, WarnBrush);
        }
        await Task.CompletedTask;
    }

    private void StartPlaybackSession(double targetVideoMs)
    {
        if (previewW <= 0 || previewH <= 0) return;
        var target = Math.Clamp(targetVideoMs, 0, Math.Max(1, videoSlider.Maximum));
        playFrameSerial = 0;
        playSession = decoder.CreatePlaybackSession(target, previewW, previewH, 10);
        playSessionStartUtc = DateTime.UtcNow;
        pausedDecodeInFlight = false;
    }

    private void RequestPausedFrame(double targetVideoMs)
    {
        if (previewW <= 0 || previewH <= 0) return;
        if (pausedDecodeInFlight)
        {
            pausedPendingTarget = targetVideoMs;
            return;
        }
        pausedDecodeInFlight = true;
        var w = previewW;
        var h = previewH;
        _ = Task.Run(async () =>
        {
            try
            {
                var t = targetVideoMs;
                for (var guard = 0; guard < 4; guard++)
                {
                    var bytes = await decoder.DecodeFrameAsync(t, w, h, CancellationToken.None).ConfigureAwait(false);
                    if (bytes != null && bytes.Length == w * h * 4)
                    {
                        lock (pausedGate)
                        {
                            pausedFrameBytes = bytes;
                            pausedFrameW = w;
                            pausedFrameH = h;
                            pausedFrameSerial++;
                        }
                    }
                    var pending = pausedPendingTarget;
                    pausedPendingTarget = double.NaN;
                    if (double.IsNaN(pending) || Math.Abs(pending - t) < 4) break;
                    t = pending;
                }
            }
            catch { }
            finally
            {
                pausedDecodeInFlight = false;
            }
        });
    }

    private void ApplyFrame(byte[] pixels, int width, int height)
    {
        if (bitmap == null || bitmap.PixelSize.Width != width || bitmap.PixelSize.Height != height)
            bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
        {
            var rowBytes = width * 4;
            for (var y = 0; y < height; y++)
                Marshal.Copy(pixels, y * rowBytes, IntPtr.Add(fb.Address, y * fb.RowBytes), rowBytes);
        }
        previewImage.Source = bitmap;
        previewImage.InvalidateVisual();
    }

    private void StyleInput(TextBox box)
    {
        box.FontSize = 12 * fontScale;
        box.Background = new SolidColorBrush(Color.Parse("#141A1D"));
        box.Foreground = TextBrush;
        box.BorderBrush = StrokeBrush;
        box.BorderThickness = new Thickness(1);
        box.CornerRadius = new CornerRadius(3);
        box.MinHeight = 28;
    }

    private void StyleButton(Button button)
    {
        button.Background = new SolidColorBrush(Color.Parse("#242C31"));
        button.Foreground = TextBrush;
        button.BorderBrush = StrokeBrush;
        button.BorderThickness = new Thickness(1);
        button.CornerRadius = new CornerRadius(4);
        button.Padding = new Thickness(12, 5);
        button.FontSize = 12 * fontScale;
    }

    private async Task SaveAsync()
    {
        if (!double.TryParse((offsetBox.Text ?? string.Empty).Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed))
        {
            ShowStatus("偏移需为有效毫秒数，未保存。", WarnBrush);
            return;
        }
        offsetMs = Math.Clamp(parsed, -600_000, 600_000);
        ShowStatus("正在保存偏移并生成 MalodyV 对齐视频…", AccentBrush);
        try
        {
            var error = await saveOffsetAsync(offsetMs);
            if (!string.IsNullOrWhiteSpace(error)) { ShowStatus("保存失败：" + error, WarnBrush); return; }
            ShowStatus("已保存视频对轴偏移：" + offsetMs.ToString("0.###", CultureInfo.InvariantCulture) +
                       " ms（写入谱面 meta._luma_video_offset，仅 LumaChart 视频对轴使用）。", OkBrush);
        }
        catch (Exception exception)
        {
            ShowStatus("保存失败：" + exception.Message, WarnBrush);
        }
    }

    private void ShowStatus(string text, IBrush brush)
    {
        statusText.Text = text;
        statusText.Foreground = brush;
    }

    private void DisposeDecoder()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        playSession = null;
        decoder.Dispose();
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
