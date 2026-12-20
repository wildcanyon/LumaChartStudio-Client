using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LumaChart.Avalonia.Infrastructure;

internal sealed record VideoPluginState(
    string? BundledDllPath,
    string? ReadmePath,
    string? MalodyRoot,
    string? InstalledDllPath,
    bool Installed,
    bool UpToDate,
    bool BepInExBundled,
    bool BepInExInstalled,
    string? BundledBepInExRoot)
{
    public string BepInExStatusText => !BepInExBundled
        ? "未随程序找到内置 BepInEx"
        : BepInExInstalled
            ? "已安装 BepInEx（将保留现有配置）"
            : "BepInEx 尚未安装；自动安装会一并写入内置 BepInEx 6 (IL2CPP)";
    public string BundledBepInExDisplay => string.IsNullOrWhiteSpace(BundledBepInExRoot)
        ? "未找到 VideoPlugin/BepInEx"
        : BundledBepInExRoot!;
    public string BundledDisplay => string.IsNullOrWhiteSpace(BundledDllPath) ? "未随程序找到插件文件" : BundledDllPath!;
    public string MalodyDisplay => string.IsNullOrWhiteSpace(MalodyRoot) ? "未自动检测到 MalodyV 目录" : MalodyRoot!;
    public string InstalledDisplay => InstalledDllPath ?? Path.Combine(MalodyRoot ?? "<MalodyV 目录>", "BepInEx", "plugins", "LumaVideoSync", "LumaVideoSync.Plugin.dll");
    public string BundledVersion => VideoPluginSupport.ReadVersion(BundledDllPath);
    public string InstalledVersion => VideoPluginSupport.ReadVersion(InstalledDllPath);
    public string InstallStateText => !Installed
        ? $"尚未安装到 MalodyV（附带版本 {BundledVersion}）"
        : UpToDate
            ? $"已安装，版本 {InstalledVersion}，与附带插件一致"
            : $"已安装，版本 {InstalledVersion}；附带版本 {BundledVersion}，建议更新";
}

internal sealed record VideoPluginInstallResult(bool Success, string Message, string? TargetPath);

/// <summary>
/// Locates the bundled MalodyV BepInEx video-sync plugin, detects a local
/// MalodyV installation and installs/updates the plugin from the insert-video
/// help dialog. Everything is best-effort local file work; a custom MalodyV
/// directory can always be selected in the dialog.
/// </summary>
internal static class VideoPluginSupport
{
    private const string PluginFileName = "LumaVideoSync.Plugin.dll";

    public static string HelpText(VideoPluginState state)
    {
        var builder = new StringBuilder();
        builder.AppendLine("MalodyV 插件（一个 DLL 同时提供两项功能）");
        builder.AppendLine("1. 背景视频同步：用谱面音频时钟驱动 Luma 播放皮肤里的视频，修正偏移/暂停/重试不同步。");
        builder.AppendLine("2. 4KSP Bumper 顶层修复：在 MalodyV 游戏与 4KSP 编辑器中把左右/中间 Bumper 抬到长条头与长条体之上。");
        builder.AppendLine();
        builder.AppendLine("为什么只在 Luma 插入视频还不够");
        builder.AppendLine("Luma 的「背景视频」写入的是 Luma 自己的 meta.video 引用，并把视频复制到谱面目录。MalodyV 原生不会仅凭这个引用播放或跟随谱面音频；它读取的是曲包里的播放皮肤和视频模块。");
        builder.AppendLine();
        builder.AppendLine("在 Luma 端需要完成的步骤");
        builder.AppendLine("1. 在「谱面信息 → 背景视频」点「选择…」导入视频，再点「对轴…」调整偏移并保存。");
        builder.AppendLine("2. 保存谱面并导出 MalodyV 曲包。Luma 会生成 info.asm、info.json，把 mode_ext.skin 写成 info.asm，并把对齐后的视频（luma_aligned_video.mp4）与谱面、音频一起放进曲包。");
        builder.AppendLine("3. 确认 MalodyV 曲目目录中同时存在：谱面 .mc、音频、info.asm、info.json、luma_aligned_video.mp4（或 Luma 导入的 video_*.mp4）。");
        builder.AppendLine();
        builder.AppendLine("在 MalodyV 端一条龙安装（内置 BepInEx + LumaVideoSync）");
        builder.AppendLine("1. 先完全退出 MalodyV（包括托盘/后台进程）。");
        builder.AppendLine("2. 在本窗口点「自动安装/更新到 MalodyV」或「选择 MalodyV 文件夹安装…」。");
        builder.AppendLine("   随 Luma 已附带 BepInEx 6.0.0 IL2CPP 运行时（VideoPlugin\\BepInEx），不需要另装 BepInEx；");
        builder.AppendLine("   插件会写入 <MalodyV 根目录>\\BepInEx\\plugins\\LumaVideoSync\\。");
        builder.AppendLine("3. 重新启动 MalodyV。");
        builder.AppendLine("4. 进入谱面播放：插件用谱面音频时钟驱动视频，纠正皮肤视频独立播放造成的偏移；同步日志在 BepInEx/plugins/LumaVideoSync/sync-debug.log。");
        builder.AppendLine();
        builder.AppendLine("当前文件位置");
        builder.AppendLine("附带插件：" + state.BundledDisplay);
        builder.AppendLine("内置 BepInEx：" + state.BundledBepInExDisplay);
        builder.AppendLine("BepInEx 状态：" + state.BepInExStatusText);
        builder.AppendLine("MalodyV 目录：" + state.MalodyDisplay);
        builder.AppendLine("安装目标：" + state.InstalledDisplay);
        builder.AppendLine("安装状态：" + state.InstallStateText);
        builder.AppendLine("附带版本：" + state.BundledVersion);
        builder.AppendLine("已安装版本：" + state.InstalledVersion);
        builder.AppendLine();
        builder.AppendLine("说明");
        builder.AppendLine("• 4KSP 谱面不使用 meta.video，视频请在 VSM 的 video / 故事板参数中设置。");
        builder.AppendLine("• 仅安装插件、但不保存/导出含播放皮肤和视频文件的曲包，MalodyV 仍看不到视频。");
        builder.AppendLine("• 插件源码与完整说明：Help 文档（MalodyVideoSync/README.md）。");
        return builder.ToString().TrimEnd();
    }

    public static string? FindBundledDll()
    {
        var baseDir = AppContext.BaseDirectory;
        var overridePath = Environment.GetEnvironmentVariable("LUMA_VIDEO_PLUGIN_PATH");
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(overridePath)) candidates.Add(overridePath);
        candidates.AddRange(
        [
            Path.Combine(baseDir, "VideoPlugin", PluginFileName),
            Path.Combine(baseDir, "Plugins", "LumaVideoSync", PluginFileName),
            Path.Combine(baseDir, "MalodyVideoSync", PluginFileName),
            Path.Combine(baseDir, "MalodyVideoSync", "dist", PluginFileName),
            Path.Combine(baseDir, "MalodyVideoSync", "bin", "Release", PluginFileName),
            Path.Combine(baseDir, "..", "MalodyVideoSync", "bin", "Release", PluginFileName),
            Path.Combine(baseDir, "..", "VideoPlugin", PluginFileName)
        ]);
        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    public static string? FindBundledBepInExRoot()
    {
        var baseDir = AppContext.BaseDirectory;
        var overridePath = Environment.GetEnvironmentVariable("LUMA_BEPINEX_BUNDLE_PATH");
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(overridePath)) candidates.Add(overridePath);
        candidates.AddRange(
        [
            Path.Combine(baseDir, "VideoPlugin", "BepInEx"),
            Path.Combine(baseDir, "VideoPlugin", "BepInExBundle"),
            Path.Combine(baseDir, "BepInExBundle"),
            Path.Combine(baseDir, "..", "VideoPlugin", "BepInEx")
        ]);
        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(Path.Combine(full, "core", "BepInEx.Core.dll")) &&
                    File.Exists(Path.Combine(full, "winhttp.dll")) &&
                    File.Exists(Path.Combine(full, "doorstop_config.ini")))
                    return full;
            }
            catch { }
        }
        return null;
    }

    public static bool IsBepInExInstalled(string? malodyRoot)
    {
        if (string.IsNullOrWhiteSpace(malodyRoot) || !Directory.Exists(malodyRoot)) return false;
        return File.Exists(Path.Combine(malodyRoot, "BepInEx", "core", "BepInEx.Core.dll")) &&
               File.Exists(Path.Combine(malodyRoot, "winhttp.dll")) &&
               File.Exists(Path.Combine(malodyRoot, "doorstop_config.ini"));
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)), true);
    }

    private static void CopyIfMissing(string source, string destination)
    {
        if (!File.Exists(source)) return;
        var targetDir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(targetDir)) Directory.CreateDirectory(targetDir);
        if (!File.Exists(destination)) File.Copy(source, destination, false);
    }

    public static string? InstallBepInEx(string malodyRoot, out bool installedNow)
    {
        installedNow = false;
        if (!Directory.Exists(malodyRoot)) return "MalodyV 目录不存在";
        if (IsBepInExInstalled(malodyRoot)) return null;
        var bundle = FindBundledBepInExRoot();
        if (string.IsNullOrWhiteSpace(bundle))
            return "未找到随程序附带的内置 BepInEx（VideoPlugin/BepInEx）。";
        var root = Path.GetFullPath(malodyRoot);
        CopyDirectory(Path.Combine(bundle, "core"), Path.Combine(root, "BepInEx", "core"));
        Directory.CreateDirectory(Path.Combine(root, "BepInEx", "plugins"));
        CopyIfMissing(Path.Combine(bundle, "config", "BepInEx.cfg"), Path.Combine(root, "BepInEx", "config", "BepInEx.cfg"));
        // Doorstop bootstrap files: preserve an existing non-BepInEx loader if
        // present by backing it up before writing the bundled runtime.
        foreach (var name in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
        {
            var source = Path.Combine(bundle, name);
            var destination = Path.Combine(root, name);
            if (!File.Exists(source)) continue;
            if (File.Exists(destination))
            {
                try
                {
                    var backup = destination + ".backup-luma-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Copy(destination, backup, true);
                }
                catch { }
            }
            File.Copy(source, destination, true);
        }
        installedNow = true;
        return null;
    }

    public static string? FindReadme()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "VideoPlugin", "README.md"),
            Path.Combine(baseDir, "MalodyVideoSync", "README.md"),
            Path.Combine(baseDir, "VideoPlugin", "安装说明.md"),
            Path.Combine(baseDir, "..", "MalodyVideoSync", "README.md")
        };
        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    public static string? FindMalodyRoot()
    {
        foreach (var name in new[] { "MALODYV_PATH", "MALODYV_HOME" })
        {
            var configured = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(configured) && LooksLikeMalodyRoot(configured)) return Path.GetFullPath(configured);
        }

        var libraries = new List<string>();
        var steamRoots = new List<string>();
        foreach (var name in new[] { "STEAM_PATH", "STEAM_ROOT" })
        {
            var configured = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(configured)) steamRoots.Add(configured);
        }
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            steamRoots.Add(Path.Combine(programFilesX86, "Steam"));
            steamRoots.Add(Path.Combine(programFilesX86, "SteamLibrary"));
        }
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            steamRoots.Add(Path.Combine(programFiles, "Steam"));
            steamRoots.Add(Path.Combine(programFiles, "SteamLibrary"));
        }
        steamRoots.AddRange([@"D:\Steam", @"D:\SteamLibrary", @"E:\Steam", @"E:\SteamLibrary", @"C:\Steam"]);
        foreach (var root in steamRoots.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var path = match.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(path)) libraries.Add(path);
                }
            }
            catch { }
        }
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var malody = Path.Combine(library, "steamapps", "common", "MalodyV");
            if (LooksLikeMalodyRoot(malody)) return Path.GetFullPath(malody);
        }
        return null;
    }

    public static bool LooksLikeMalodyRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        return File.Exists(Path.Combine(path, "Malody V.exe")) ||
               Directory.Exists(Path.Combine(path, "BepInEx"));
    }

    public static VideoPluginState Inspect(string? rootOverride = null)
    {
        var bundled = FindBundledDll();
        var readme = FindReadme();
        var bepBundle = FindBundledBepInExRoot();
        var root = LooksLikeMalodyRoot(rootOverride) ? Path.GetFullPath(rootOverride!) : FindMalodyRoot();
        var installed = string.IsNullOrWhiteSpace(root)
            ? null
            : Path.Combine(root, "BepInEx", "plugins", "LumaVideoSync", PluginFileName);
        var installedExisting = installed != null && File.Exists(installed) ? installed : null;
        var exists = installedExisting != null;
        var upToDate = exists && !string.IsNullOrWhiteSpace(bundled) &&
                       string.Equals(FileHash(bundled!), FileHash(installedExisting!), StringComparison.OrdinalIgnoreCase);
        return new VideoPluginState(bundled, readme, root, installedExisting, exists, upToDate,
            bepBundle != null, IsBepInExInstalled(root), bepBundle);
    }

    public static VideoPluginInstallResult Install(string malodyRoot, string? bundledDll = null)
    {
        var source = bundledDll ?? FindBundledDll();
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            return new(false, "未找到随程序附带的 VideoPlugin/LumaVideoSync.Plugin.dll。请保持 VideoPlugin 文件夹与 LumaChart 程序在同一目录。", null);
        if (!LooksLikeMalodyRoot(malodyRoot))
            return new(false, "所选目录不是 MalodyV 根目录（应能看到 Malody V.exe 或 BepInEx 文件夹）。", null);
        try
        {
            var root = Path.GetFullPath(malodyRoot);
            var bepError = InstallBepInEx(root, out var bepInstalledNow);
            if (!string.IsNullOrWhiteSpace(bepError))
                return new(false, bepError, null);
            var pluginDir = Path.Combine(root, "BepInEx", "plugins", "LumaVideoSync");
            Directory.CreateDirectory(pluginDir);
            var target = Path.Combine(pluginDir, PluginFileName);
            if (File.Exists(target) &&
                !string.Equals(FileHash(source), FileHash(target), StringComparison.OrdinalIgnoreCase))
            {
                var backup = target + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { File.Copy(target, backup, true); } catch { }
            }
            File.Copy(source, target, true);
            var readme = FindReadme();
            if (!string.IsNullOrWhiteSpace(readme) && File.Exists(readme))
            {
                try { File.Copy(readme, Path.Combine(pluginDir, "README.md"), true); } catch { }
            }
            return new(true,
                (bepInstalledNow ? "内置 BepInEx 与插件已一条龙写入。" : "检测到已安装 BepInEx，插件已写入。") +
                $" 插件位置：{target}。请完全退出并重新启动 MalodyV，再进入含 info.asm / 对齐视频的谱面验证播放。",
                target);
        }
        catch (IOException exception)
        {
            return new(false, "写入插件失败（请先完全退出 MalodyV，再重试）：" + exception.Message, null);
        }
        catch (Exception exception)
        {
            return new(false, "安装插件失败：" + exception.Message, null);
        }
    }

    public static string ReadVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "未知";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var version = !string.IsNullOrWhiteSpace(info.ProductVersion)
                ? info.ProductVersion
                : info.FileVersion;
            if (!string.IsNullOrWhiteSpace(version))
            {
                var plus = version.IndexOf('+');
                return plus > 0 ? version[..plus] : version;
            }
        }
        catch { }
        return "未知";
    }

    private static string FileHash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch { return string.Empty; }
    }
}
