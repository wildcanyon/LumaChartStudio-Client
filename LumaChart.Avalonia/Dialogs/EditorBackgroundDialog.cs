using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LumaChart.Application.Workspaces;
using LumaChart.Avalonia.Controls;
using LumaChart.Avalonia.Infrastructure;
using LumaChart.Core.Models;
using LumaChart.Core.Timing;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Dialogs;

internal sealed record EditorBackgroundSettings(
    string MediaFile,
    int OpacityPercent,
    int BrightnessPercent,
    string TintColor,
    int TintPercent,
    bool Loop,
    bool Playing,
    double OffsetMs);

/// <summary>
/// Editor-only looping background media setup: video / animated GIF / image,
/// opacity / brightness / tint percentage, loop & play toggles, and a draggable
/// beat-ruler alignment strip for visual sync (Offset). The media is copied into
/// the chart folder so it travels with the working chart.
/// </summary>
internal sealed class EditorBackgroundDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = new SolidColorBrush(Color.Parse("#101315"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));

    private readonly string workingPath;
    private readonly string? sourcePath;
    private readonly TimingMap timingMap;
    private readonly TextBox mediaBox = new() { IsReadOnly = true };
    private readonly TextBox opacityBox = new();
    private readonly TextBox brightnessBox = new();
    private readonly TextBox tintBox = new();
    private readonly TextBox tintPercentBox = new();
    private readonly CheckBox loopBox = new() { Content = "循环播放", IsChecked = true, FontSize = 11 };
    private readonly CheckBox playingBox = new() { Content = "自动播放", IsChecked = true, FontSize = 11 };
    private readonly TextBlock offsetText = new();
    private readonly TextBlock statusText = new() { Foreground = AccentBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly VideoAlignmentStrip strip = new();
    private string mediaFile = "";

    internal EditorBackgroundSettings? Result { get; private set; }

    internal EditorBackgroundDialog(ChartMetadata metadata, TimingMap timingMap, string workingPath, string? sourcePath)
    {
        this.timingMap = timingMap;
        this.workingPath = workingPath;
        this.sourcePath = sourcePath;
        Title = "编辑器背景视频 / GIF";
        Width = 700;
        Height = 690;
        MinWidth = 600;
        MinHeight = 560;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12;
        AutomationProperties.SetAutomationId(this, "EditorBackground.Dialog");

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var header = new Border
        {
            Background = PanelBrush,
            Padding = new Thickness(14, 9),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new TextBlock { Text = "编辑器背景视频 / GIF（循环）— 透明度 · 亮度 · 染色 · 对轴", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = TextBrush }
        };
        header.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { try { BeginMoveDrag(e); } catch { } } };
        root.Children.Add(header);

        var body = new StackPanel { Spacing = 9, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = "编辑器背景只影响编辑页显示，不写入谱面播放数据；遮蔽 Note 会按形状透出当前视频/GIF 帧。",
            Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock { Text = "媒体文件（视频 / GIF / WebP / 静态图片）", Foreground = MutedBrush, FontSize = 10 });
        var mediaRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        mediaBox.MinHeight = 30;
        mediaBox.FontSize = 11;
        mediaBox.PlaceholderText = "尚未选择：留空时使用谱面静态背景图";
        AutomationProperties.SetAutomationId(mediaBox, "EditorBackground.MediaFile");
        mediaRow.Children.Add(mediaBox);
        var pickButton = MakeButton("选择…", true);
        AutomationProperties.SetAutomationId(pickButton, "EditorBackground.PickMedia");
        pickButton.Click += async (_, _) => await PickMediaAsync();
        Grid.SetColumn(pickButton, 1);
        mediaRow.Children.Add(pickButton);
        var clearButton = MakeButton("清除");
        AutomationProperties.SetAutomationId(clearButton, "EditorBackground.ClearMedia");
        clearButton.Click += (_, _) =>
        {
            mediaFile = "";
            mediaBox.Text = "";
            statusText.Text = "已清除编辑器背景媒体（静态背景图继续作为后备）。";
        };
        Grid.SetColumn(clearButton, 2);
        mediaRow.Children.Add(clearButton);
        body.Children.Add(mediaRow);

        // Appearance rows
        var appearance = new Border
        {
            Background = PanelBrush, BorderBrush = StrokeBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 7,
                Children =
                {
                    new TextBlock { Text = "外观调整", Foreground = TextBrush, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = "不透明度 %（0–100）", Foreground = MutedBrush, FontSize = 10 },
                    NumberField(opacityBox, "EditorBackground.Opacity"),
                    new TextBlock { Text = "亮度 %（0–200，100 = 原始亮度）", Foreground = MutedBrush, FontSize = 10 },
                    NumberField(brightnessBox, "EditorBackground.Brightness"),
                    new TextBlock { Text = "染色颜色（#RRGGBB） / 染色百分比（0–100）", Foreground = MutedBrush, FontSize = 10 },
                    BuildTintRow(),
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 12,
                        Children = { loopBox, playingBox }
                    }
                }
            }
        };
        AutomationProperties.SetAutomationId(loopBox, "EditorBackground.Loop");
        AutomationProperties.SetAutomationId(playingBox, "EditorBackground.Playing");
        body.Children.Add(appearance);

        // Visual alignment
        body.Children.Add(new TextBlock { Text = "可视化对轴：拖动下方视频条，左移 = 媒体提前 / 右移 = 媒体延后；上方为谱面拍网格。", Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        strip.Height = 108;
        strip.OffsetDragged += offset =>
        {
            if (!double.IsFinite(offset)) return;
            if (offsetText != null) offsetText.Text = "当前偏移：" + offset.ToString("0.#", CultureInfo.InvariantCulture) + " ms";
            strip.OffsetMs = offset;
            strip.InvalidateVisual();
        };
        body.Children.Add(strip);
        offsetText.Foreground = TextBrush;
        offsetText.FontSize = 11;
        AutomationProperties.SetAutomationId(offsetText, "EditorBackground.Offset");
        body.Children.Add(offsetText);
        body.Children.Add(statusText);

        root.Children.Add(new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        Grid.SetRow((ScrollViewer)root.Children[^1], 1);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(14, 8), Spacing = 8,
            Children = { }
        };
        var cancel = MakeButton("取消");
        AutomationProperties.SetAutomationId(cancel, "EditorBackground.Cancel");
        cancel.Click += (_, _) => Close();
        var apply = MakeButton("应用到编辑器背景", true);
        AutomationProperties.SetAutomationId(apply, "EditorBackground.Apply");
        apply.Click += (_, _) => ApplyAndClose();
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;

        mediaFile = metadata.EditorBackgroundMediaFile ?? "";
        mediaBox.Text = mediaFile;
        opacityBox.Text = Math.Clamp(metadata.EditorBackgroundOpacity, 0, 100).ToString(CultureInfo.InvariantCulture);
        brightnessBox.Text = Math.Clamp(metadata.EditorBackgroundBrightness, 0, 200).ToString(CultureInfo.InvariantCulture);
        tintBox.Text = metadata.EditorBackgroundTint ?? "#4C8DFF";
        tintPercentBox.Text = Math.Clamp(metadata.EditorBackgroundTintPercent, 0, 100).ToString(CultureInfo.InvariantCulture);
        loopBox.IsChecked = metadata.EditorBackgroundLoop;
        playingBox.IsChecked = metadata.EditorBackgroundPlaying;
        strip.OffsetMs = metadata.VideoOffsetMs;
        SetupStrip(metadata.VideoOffsetMs);
        offsetText.Text = "当前偏移：" + metadata.VideoOffsetMs.ToString("0.#", CultureInfo.InvariantCulture) + " ms";
    }

    private static Control NumberField(TextBox box, string automationId)
    {
        box.MinHeight = 30;
        box.FontSize = 11;
        box.Width = 110;
        box.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(box, automationId);
        return box;
    }

    private Grid BuildTintRow()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*") };
        var colorField = TintColorField(tintBox, "EditorBackground.TintColor");
        var percentField = TintPercentField(tintPercentBox, "EditorBackground.TintPercent");
        grid.Children.Add(colorField);
        Grid.SetColumn(percentField, 2);
        grid.Children.Add(percentField);
        return grid;
    }

    private static Control TintColorField(TextBox box, string automationId)
    {
        box.MinHeight = 30;
        box.FontSize = 11;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        box.PlaceholderText = "#RRGGBB";
        AutomationProperties.SetAutomationId(box, automationId);
        return box;
    }

    private static Control TintPercentField(TextBox box, string automationId)
    {
        box.MinHeight = 30;
        box.FontSize = 11;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(box, automationId);
        return box;
    }

    private static Button MakeButton(string text, bool accent = false) => new()
    {
        Content = text,
        FontSize = 11,
        MinHeight = 30,
        Padding = new Thickness(11, 5),
        Background = accent ? AccentBrush : new SolidColorBrush(Color.Parse("#22282D")),
        Foreground = accent ? new SolidColorBrush(Color.Parse("#101315")) : TextBrush,
        BorderBrush = accent ? AccentBrush : StrokeBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(5)
    };

    private void SetupStrip(double offsetMs)
    {
        var totalBeats = 0.0;
        try
        {
            // Use the chart's own timing map so the ruler aligns with real beats.
            var first = timingMap.BeatToMilliseconds(BeatPosition.Zero);
            var last = timingMap.BeatToMilliseconds(BeatPosition.FromDouble(256));
            totalBeats = Math.Max(1000, last - first);
        }
        catch { totalBeats = 60000; }
        strip.TotalMs = totalBeats;
        strip.VideoDurationMs = totalBeats;
        strip.OffsetMs = offsetMs;
        strip.BeatToMs = beat =>
        {
            try { return timingMap.BeatToMilliseconds(BeatPosition.FromDouble(beat)); }
            catch { return beat * 500; }
        };
        strip.MsToBeat = ms =>
        {
            try { return timingMap.MillisecondsToBeat(ms).Value; }
            catch { return ms / 500; }
        };
        strip.AudioMs = 0;
        strip.PlayheadMs = 0;
    }

    private async Task PickMediaAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择编辑器背景视频 / GIF / 图片",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("视频与动图")
                    {
                        Patterns = ["*.mp4", "*.webm", "*.mov", "*.m4v", "*.ogv", "*.gif", "*.webp", "*.png", "*.jpg", "*.jpeg", "*.bmp"]
                    }
                ]
            });
            var picked = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (string.IsNullOrWhiteSpace(picked)) return;
            var extension = Path.GetExtension(picked);
            var result = await Task.Run(() =>
                ChartAssetImportService.IsSupportedVideoFile(picked)
                    ? ChartAssetImportService.ImportVideo(workingPath, Path.GetFullPath(picked), sourcePath)
                    : ChartAssetImportService.ImportImage(workingPath, Path.GetFullPath(picked), sourcePath));
            mediaFile = result.FileName;
            mediaBox.Text = mediaFile;
            statusText.Text = "已导入到谱面目录：" + mediaFile + "（点击「应用到编辑器背景」生效）。";
        }
        catch (Exception exception)
        {
            statusText.Text = "导入失败：" + exception.Message;
        }
    }

    private void ApplyAndClose()
    {
        var opacity = int.TryParse(opacityBox.Text, out var op) ? Math.Clamp(op, 0, 100) : 100;
        var brightness = int.TryParse(brightnessBox.Text, out var br) ? Math.Clamp(br, 0, 200) : 100;
        var tint = VividNoteStyle.NormalizeColor(tintBox.Text) ?? "#4C8DFF";
        var tintPercent = int.TryParse(tintPercentBox.Text, out var tp) ? Math.Clamp(tp, 0, 100) : 0;
        Result = new EditorBackgroundSettings(mediaFile, opacity, brightness, tint, tintPercent,
            loopBox.IsChecked == true, playingBox.IsChecked == true, strip.OffsetMs);
        // Close(result) is required: Close(true) returns a boxed Boolean and the
        // generic ShowDialog<EditorBackgroundSettings?> then throws InvalidCastException.
        Close(Result);
    }
}
