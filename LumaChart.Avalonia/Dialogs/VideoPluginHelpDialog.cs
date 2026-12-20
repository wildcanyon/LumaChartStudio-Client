using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LumaChart.Avalonia.Infrastructure;

namespace LumaChart.Avalonia.Dialogs;

/// <summary>
/// Insert-video companion help: explains why meta.video alone does not play
/// natively in MalodyV, where the bundled LumaVideoSync BepInEx plugin lives,
/// and installs/updates it into a detected or user-selected MalodyV folder.
/// </summary>
internal sealed class VideoPluginHelpDialog : PlatformWindow
{
    private static readonly IBrush WindowBrush = new SolidColorBrush(Color.Parse("#101315"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#181C1F"));
    private static readonly IBrush StrokeBrush = new SolidColorBrush(Color.Parse("#3B474D"));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#E3E8E9"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#93A0A5"));
    private static readonly IBrush AccentBrush = new SolidColorBrush(Color.Parse("#79B8BD"));
    private static readonly IBrush OkBrush = new SolidColorBrush(Color.Parse("#8FC4A5"));
    private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#D39A88"));

    private readonly TextBlock statusText = new();
    private readonly TextBlock pathsText = new();
    private readonly TextBlock detailText = new();
    private string? manualRoot;

    public VideoPluginHelpDialog(double uiScale = 1, double fontScale = 1)
    {
        uiScale = double.IsFinite(uiScale) ? Math.Clamp(uiScale, .8, 1.6) : 1;
        fontScale = double.IsFinite(fontScale) ? Math.Clamp(fontScale, .8, 1.6) : 1;
        Title = "MalodyV 插件";
        Width = 760;
        Height = 680;
        MinWidth = 620;
        MinHeight = 520;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowDecorations = WindowDecorations.None;
        Background = WindowBrush;
        FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        FontSize = 12 * fontScale;
        AutomationProperties.SetAutomationId(this, "VideoPluginHelp.Dialog");
        AutomationProperties.SetName(this, "MalodyV 插件下载与状态检测");

        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(new TextBlock
        {
            Text = "MalodyV 插件",
            FontSize = 18 * fontScale, FontWeight = FontWeight.SemiBold, Foreground = TextBrush
        });
        header.Children.Add(new TextBlock
        {
            Text = "内置 BepInEx 6 (IL2CPP) + LumaVideoSync：一条龙完成背景视频同步与 4KSP Bumper 顶层修复，无需另装 BepInEx。",
            FontSize = 11 * fontScale, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap
        });

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(MakePanel(
            "插件功能",
            "• 背景视频同步：用谱面真实音频时钟驱动 MalodyV 播放皮肤中的视频，修正偏移、暂停/重试不同步。\n" +
            "• 4KSP Bumper 顶层修复：游戏和 4KSP 编辑器中把左/中/右 Bumper 抬到长条头与长条体之上，避免 Bumper 被压住。\n" +
            "• 只需要安装同一个 LumaVideoSync.Plugin.dll，不需要另装“播放背景视频”插件。",
            WarnBrush));
        body.Children.Add(MakePanel(
            "第 1 步 · 在 Luma 端",
            "1. 视频：在「谱面信息 → 背景视频」点「选择…」导入视频，再点「对轴…」调整偏移并保存。\n" +
            "2. 4KSP：直接保存/导出 VSC 谱面即可，无需额外设置。\n" +
            "3. 保存谱面并导出 MalodyV 曲包；视频谱面确认目录内有谱面 .mc、音频、info.asm、info.json、luma_aligned_video.mp4。",
            TextBrush));
        body.Children.Add(MakePanel(
            "第 2 步 · 在 MalodyV 端一条龙安装",
            "1. 完全退出 MalodyV（包括后台进程），无需另装 BepInEx，内置 BepInEx 6 (IL2CPP) 会一并安装。\n" +
            "2. 点下方「一键安装 / 更新（含内置 BepInEx）」；未检测到目录时点「选择 MalodyV 文件夹…」。\n" +
            "   手动安装位置：<MalodyV 根目录>\\BepInEx\\plugins\\LumaVideoSync\\LumaVideoSync.Plugin.dll\n" +
            "3. 重新启动 MalodyV，打开视频谱面或 4KSP 谱面验证。\n" +
            "4. 日志位于 <MalodyV 根目录>\\BepInEx\\plugins\\LumaVideoSync\\sync-debug.log；如仍有问题，把该日志提供给谱师排查。",
            TextBrush));

        var stateBorder = new Border
        {
            Background = PanelBrush,
            BorderBrush = StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    new TextBlock { Text = "当前状态", FontWeight = FontWeight.SemiBold, Foreground = TextBrush },
                    statusText,
                    pathsText,
                    detailText
                }
            }
        };
        statusText.FontSize = 12 * fontScale;
        statusText.TextWrapping = TextWrapping.Wrap;
        pathsText.FontSize = 10.5 * fontScale;
        pathsText.Foreground = MutedBrush;
        pathsText.TextWrapping = TextWrapping.Wrap;
        detailText.FontSize = 10.5 * fontScale;
        detailText.Foreground = MutedBrush;
        detailText.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(statusText, "VideoPluginHelp.Status");
        body.Children.Add(stateBorder);

        body.Children.Add(new TextBlock
        {
            Text = "说明：4KSP 谱面不使用 meta.video，视频请在 VSM 的 video / 故事板参数中设置。插件源码与完整说明见随程序附带的 VideoPlugin/README.md。",
            FontSize = 10.5 * fontScale, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap
        });

        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var installButton = MakeButton("一键安装 / 更新（含内置 BepInEx）", accent: true);
        installButton.Click += async (_, _) => await InstallToDetectedAsync();
        var downloadButton = MakeButton("下载插件 DLL…");
        downloadButton.Click += async (_, _) => await DownloadPluginAsync();
        var chooseButton = MakeButton("选择 MalodyV 文件夹…");
        chooseButton.Click += async (_, _) => await ChooseAndInstallAsync();
        var openFolderButton = MakeButton("打开插件所在文件夹");
        openFolderButton.Click += (_, _) => OpenBundledFolder();
        var openReadmeButton = MakeButton("打开帮助文档");
        openReadmeButton.Click += (_, _) => OpenReadme();
        var copyButton = MakeButton("复制说明");
        copyButton.Click += async (_, _) => await CopyHelpAsync();
        var closeButton = MakeButton("关闭");
        closeButton.Click += (_, _) => Close();
        AutomationProperties.SetAutomationId(installButton, "VideoPluginHelp.Install");
        AutomationProperties.SetAutomationId(downloadButton, "VideoPluginHelp.Download");
        AutomationProperties.SetAutomationId(chooseButton, "VideoPluginHelp.ChooseFolder");
        AutomationProperties.SetAutomationId(openFolderButton, "VideoPluginHelp.OpenFolder");
        AutomationProperties.SetAutomationId(openReadmeButton, "VideoPluginHelp.OpenReadme");
        AutomationProperties.SetAutomationId(copyButton, "VideoPluginHelp.Copy");
        AutomationProperties.SetAutomationId(closeButton, "VideoPluginHelp.Close");

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { downloadButton, installButton, chooseButton, openFolderButton, openReadmeButton, copyButton, closeButton })
            buttons.Children.Add(button);

        var root = new Grid
        {
            Margin = new Thickness(16),
            RowDefinitions = new RowDefinitions("Auto,10,*,10,Auto")
        };
        root.Children.Add(header);
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);
        Grid.SetRow(buttons, 4);
        root.Children.Add(buttons);
        Content = root;

        RefreshState();
    }

    private static Control MakePanel(string title, string body, IBrush titleBrush) => new Border
    {
        Background = PanelBrush,
        BorderBrush = StrokeBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(12),
        Child = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Foreground = titleBrush },
                new TextBlock { Text = body, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, LineHeight = 20 }
            }
        }
    };

    private static Button MakeButton(string text, bool accent = false)
    {
        var button = new Button
        {
            Content = text,
            FontSize = 12,
            MinHeight = 34,
            Padding = new Thickness(12, 6),
            Margin = new Thickness(0, 0, 6, 6),
            Background = accent ? AccentBrush : new SolidColorBrush(Color.Parse("#22282D")),
            Foreground = accent ? new SolidColorBrush(Color.Parse("#101315")) : TextBrush,
            BorderBrush = accent ? AccentBrush : StrokeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6)
        };
        return button;
    }

    private void RefreshState(string? message = null, bool? success = null)
    {
        var state = VideoPluginSupport.Inspect(manualRoot);
        statusText.Text = (message ?? "请先完全退出 MalodyV，再点「一键安装 / 更新（含内置 BepInEx）」。") +
                          "\n安装状态：" + state.InstallStateText;
        statusText.Foreground = success == null ? TextBrush : success.Value ? OkBrush : WarnBrush;
        var readme = state.ReadmePath ?? "未找到 VideoPlugin/README.md";
        pathsText.Text =
            "附带插件：" + state.BundledDisplay + "（版本 " + state.BundledVersion + "）\n" +
            "内置 BepInEx：" + state.BundledBepInExDisplay + "\n" +
            "BepInEx 状态：" + state.BepInExStatusText + "\n" +
            "MalodyV 目录：" + state.MalodyDisplay + "\n" +
            "安装目标：" + state.InstalledDisplay + "（版本 " + state.InstalledVersion + "）\n" +
            "帮助文档：" + readme;
        detailText.Text = "如 MalodyV 正在运行，插件 DLL 会被占用而写入失败；请完全退出后重试。一键安装会先补齐内置 BepInEx，再写入 LumaVideoSync（背景视频同步 + 4KSP Bumper 顶层修复）。";
    }

    private async Task DownloadPluginAsync()
    {
        var source = VideoPluginSupport.FindBundledDll();
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            RefreshState("未找到随程序附带的 VideoPlugin/LumaVideoSync.Plugin.dll。", false);
            return;
        }
        try
        {
            var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "下载 MalodyV 插件",
                SuggestedFileName = "LumaVideoSync.Plugin.dll",
                DefaultExtension = "dll",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("MalodyV 插件 DLL") { Patterns = new[] { "*.dll" } }
                }
            });
            var destination = picked?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(destination)) return;
            File.Copy(source, destination, true);
            RefreshState("插件已下载到：" + destination, true);
        }
        catch (Exception exception)
        {
            RefreshState("下载插件失败：" + exception.Message, false);
        }
    }

    private async Task InstallToDetectedAsync()
    {
        var state = VideoPluginSupport.Inspect(manualRoot);
        if (string.IsNullOrWhiteSpace(state.MalodyRoot))
        {
            RefreshState("未自动检测到 MalodyV 目录，请点「选择 MalodyV 文件夹…」手动选择根目录。", false);
            await ChooseAndInstallAsync();
            return;
        }
        InstallTo(state.MalodyRoot);
    }

    private async Task ChooseAndInstallAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择 MalodyV 根目录（含 Malody V.exe）",
            AllowMultiple = false
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!VideoPluginSupport.LooksLikeMalodyRoot(path))
        {
            RefreshState("所选目录不是 MalodyV 根目录（应能看到 Malody V.exe 或 BepInEx 文件夹）。", false);
            return;
        }
        manualRoot = path;
        InstallTo(path);
    }

    private void InstallTo(string root)
    {
        var result = VideoPluginSupport.Install(root);
        RefreshState(result.Message, result.Success);
    }

    private void OpenBundledFolder()
    {
        var path = VideoPluginSupport.FindBundledDll();
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppContext.BaseDirectory + "\"") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            RefreshState("打开文件夹失败：" + exception.Message, false);
        }
    }

    private void OpenReadme()
    {
        var path = VideoPluginSupport.FindReadme();
        if (string.IsNullOrWhiteSpace(path))
        {
            RefreshState("未找到随程序附带的 VideoPlugin/README.md；可点「复制说明」把步骤复制出来。", false);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            RefreshState("打开帮助文档失败：" + exception.Message, false);
        }
    }

    private async Task CopyHelpAsync()
    {
        var text = VideoPluginSupport.HelpText(VideoPluginSupport.Inspect(manualRoot));
        try
        {
            await Clipboard!.SetTextAsync(text);
            RefreshState("安装说明已复制到剪贴板。", null);
        }
        catch (Exception exception)
        {
            RefreshState("复制失败：" + exception.Message, false);
        }
    }
}
