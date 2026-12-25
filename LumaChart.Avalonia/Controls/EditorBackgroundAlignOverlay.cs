using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>
/// In-editor background alignment overlay (lives inside the chart edit page,
/// not in a modal dialog). It shows the beat ruler vs. media bar for the current
/// chart time, lets the user drag the media bar, nudge the offset, align media
/// time zero to the playhead, and hides itself down to a tiny restore chip.
/// </summary>
internal sealed class EditorBackgroundAlignOverlay : UserControl
{
    private readonly Border fullPanel;
    private readonly Button showChip;
    private readonly VideoAlignmentStrip strip = new();
    private readonly TextBlock titleText = new();
    private readonly TextBlock timeText = new();
    private readonly TextBox offsetBox = new();
    private TimingMap? timingMap;
    private double totalMs = 180000;
    private double chartMs;
    private double offsetMs;
    private bool syncing;

    public event Action<double>? OffsetPreviewRequested;
    public event Action<double>? OffsetCommitted;

    public bool IsCollapsed { get; private set; }
    public double OffsetMs => offsetMs;

    public EditorBackgroundAlignOverlay()
    {
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, 8, 10, 0);
        this.SetValue(Panel.ZIndexProperty, 180);
        IsVisible = false;

        // ---- collapsed chip ----
        showChip = new Button
        {
            Content = "背景对轴",
            FontSize = 11,
            MinHeight = 26,
            Padding = new Thickness(9, 3),
            Background = new SolidColorBrush(Color.Parse("#E51B2023")),
            Foreground = new SolidColorBrush(Color.Parse("#E8F6FF")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4C6266")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(showChip, "Editor.BackgroundAlign.Show");
        ToolTip.SetTip(showChip, "显示编辑器背景对轴浮层");
        showChip.Click += (_, _) => SetCollapsed(false);

        // ---- full overlay ----
        titleText.Text = "背景对轴";
        titleText.FontSize = 12;
        titleText.FontWeight = FontWeight.SemiBold;
        titleText.Foreground = new SolidColorBrush(Color.Parse("#E8F6FF"));
        titleText.VerticalAlignment = VerticalAlignment.Center;
        var hideButton = MakeButton("隐藏", "Editor.BackgroundAlign.Hide");
        hideButton.Click += (_, _) => SetCollapsed(true);
        var resetButton = MakeButton("归零", "Editor.BackgroundAlign.ResetOffset");
        resetButton.Click += (_, _) => CommitOffset(0);
        ToolTip.SetTip(resetButton, "把媒体偏移重置为 0ms");
        var alignButton = MakeButton("对齐红线", "Editor.BackgroundAlign.AlignToPlayhead");
        alignButton.Click += (_, _) => CommitOffset(-chartMs);
        ToolTip.SetTip(alignButton, "让媒体时间 0（视频开头/GIF 第一帧）对齐当前红线（谱面时间 0 点）");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        var titleBlock = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { titleText } };
        header.Children.Add(titleBlock);
        Grid.SetColumn(resetButton, 1);
        header.Children.Add(resetButton);
        Grid.SetColumn(alignButton, 2);
        header.Children.Add(alignButton);
        Grid.SetColumn(hideButton, 3);
        header.Children.Add(hideButton);

        timeText.FontSize = 10;
        timeText.Foreground = new SolidColorBrush(Color.Parse("#B8C4C8"));
        timeText.TextWrapping = TextWrapping.Wrap;

        strip.Height = 78;
        AutomationProperties.SetAutomationId(strip, "Editor.BackgroundAlign.Strip");
        strip.OffsetDragged += offset => ApplyOffset(offset, commit: false);
        strip.OffsetDragCompleted += offset => ApplyOffset(offset, commit: true);

        var nudgeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        nudgeRow.Children.Add(new TextBlock
        {
            Text = "偏移 ms", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#B8C4C8")),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0)
        });
        offsetBox.Width = 74;
        offsetBox.Height = 26;
        offsetBox.FontSize = 11;
        AutomationProperties.SetAutomationId(offsetBox, "Editor.BackgroundAlign.Offset");
        nudgeRow.Children.Add(offsetBox);
        var applyButton = MakeButton("应用", "Editor.BackgroundAlign.Apply");
        applyButton.Click += (_, _) =>
        {
            if (double.TryParse(offsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
                CommitOffset(value);
            else
                UpdateTexts();
        };
        offsetBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                if (double.TryParse(offsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
                    CommitOffset(value);
                e.Handled = true;
            }
        };
        nudgeRow.Children.Add(applyButton);
        var minus = MakeButton("-100", "Editor.BackgroundAlign.NudgeMinus");
        minus.Click += (_, _) => CommitOffset(offsetMs - 100);
        nudgeRow.Children.Add(minus);
        var plus = MakeButton("+100", "Editor.BackgroundAlign.NudgePlus");
        plus.Click += (_, _) => CommitOffset(offsetMs + 100);
        nudgeRow.Children.Add(plus);
        nudgeRow.Children.Add(new TextBlock
        {
            Text = "拖动下方视频条：左移提前 / 右移延后", FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#8FA0A6")), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        });

        fullPanel = new Border
        {
            Width = 392,
            Background = new SolidColorBrush(Color.Parse("#E6151A1D")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4C6266")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9),
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    header,
                    timeText,
                    strip,
                    nudgeRow
                }
            }
        };
        AutomationProperties.SetAutomationId(fullPanel, "Editor.BackgroundAlign.Overlay");

        Content = new StackPanel { Children = { fullPanel, showChip } };
    }

    private static Button MakeButton(string text, string automationId)
    {
        var button = new Button
        {
            Content = text,
            FontSize = 10,
            MinHeight = 26,
            Padding = new Thickness(7, 3),
            Margin = new Thickness(4, 0, 0, 0),
            Background = new SolidColorBrush(Color.Parse("#22282D")),
            Foreground = new SolidColorBrush(Color.Parse("#DDE6E8")),
            BorderBrush = new SolidColorBrush(Color.Parse("#3B4A4F")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4)
        };
        AutomationProperties.SetAutomationId(button, automationId);
        return button;
    }

    public void SetCollapsed(bool collapsed)
    {
        IsCollapsed = collapsed;
        fullPanel.IsVisible = !collapsed;
        showChip.IsVisible = collapsed;
    }

    /// <summary>Updates the media context for the active chart and shows/hides the overlay.</summary>
    public void SetMedia(string? mediaName, TimingMap map, double offsetMs, double mediaDurationMs, bool visible)
    {
        IsVisible = visible;
        if (!visible) return;
        timingMap = map;
        try
        {
            var endMs = map.BeatToMilliseconds(BeatPosition.FromDouble(256));
            totalMs = Math.Clamp(endMs, 30_000, 3_600_000);
        }
        catch { totalMs = 180_000; }
        strip.TotalMs = totalMs;
        strip.VideoDurationMs = mediaDurationMs > 100 && double.IsFinite(mediaDurationMs)
            ? Math.Min(mediaDurationMs, totalMs)
            : totalMs;
        strip.BeatToMs = beat =>
        {
            try { return map.BeatToMilliseconds(BeatPosition.FromDouble(beat)); }
            catch { return beat * 500; }
        };
        strip.MsToBeat = ms =>
        {
            try { return map.MillisecondsToBeat(ms).Value; }
            catch { return ms / 500; }
        };
        this.offsetMs = double.IsFinite(offsetMs) ? offsetMs : 0;
        strip.OffsetMs = this.offsetMs;
        titleText.Text = string.IsNullOrWhiteSpace(mediaName) ? "背景对轴" : "背景对轴 · " + mediaName;
        UpdateTexts();
        SetCollapsed(IsCollapsed);
    }

    public void SetChartTime(double ms)
    {
        if (!IsVisible) return;
        chartMs = Math.Max(0, ms);
        strip.PlayheadMs = chartMs;
        strip.AudioMs = chartMs;
        strip.InvalidateVisual();
        UpdateTexts();
    }

    private void ApplyOffset(double offset, bool commit)
    {
        if (!double.IsFinite(offset)) return;
        offsetMs = Math.Clamp(Math.Round(offset), -600_000, 600_000);
        strip.OffsetMs = offsetMs;
        UpdateTexts();
        if (commit) OffsetCommitted?.Invoke(offsetMs);
        else OffsetPreviewRequested?.Invoke(offsetMs);
        strip.InvalidateVisual();
    }

    private void CommitOffset(double offset) => ApplyOffset(offset, commit: true);

    private void UpdateTexts()
    {
        if (syncing) return;
        syncing = true;
        try { offsetBox.Text = offsetMs.ToString("0.#", CultureInfo.InvariantCulture); }
        finally { syncing = false; }
        timeText.Text = $"谱面 {chartMs / 1000.0:0.000}s  →  媒体 {(chartMs + offsetMs) / 1000.0:0.000}s  （偏移 {offsetMs:+0.#;-0.#;0}ms）";
    }
}
