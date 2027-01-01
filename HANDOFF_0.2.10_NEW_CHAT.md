# LumaChart Studio wildcanyon 0.2.10 交接总结（新对话用）

更新时间：2027-01-01  
当前版本：**wildcanyon.0.2.10**（桌面 `1.3.0.0-wildcanyon.0.2.10`，Android `versionCode 13059`）  
本轮主题：**修复 RM 折线 Key 音开关切换后不立即生效（要退出/重进才生效）**。

## 1. 环境（同 0.2.9）

- 源码：`C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo`（git 最新提交=0.2.10）
- SDK：`%LOCALAPPDATA%\Temp\luma_plugin_build\dotnet10`（10.0.405，android workload 已装）
- 桌面：`dotnet build LumaChart.Avalonia/LumaChart.Avalonia.csproj -c Release -v:minimal -p:NuGetAudit=false`
- 规格：`dotnet run --project LumaChart.RmFree.Specs/LumaChart.RmFree.Specs.csproj -c Release -v:quiet -p:NuGetAudit=false`
- Android：`dotnet build LumaChart.Android/LumaChart.Android.csproj -c Release -r android-arm64 -v:minimal -p:NuGetAudit=false -p:AndroidSdkDirectory=C:/Users/wildcanyon/AppData/Local/Android/Sdk -p:JavaSdkDirectory="C:/Program Files/Microsoft/jdk-21.0.8.9-hotspot"`
- 部署根：`D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer`；旧 DLL 备份 `RMFreeNativePlugin/backup-0.2.9-pre-0.2.10/`

## 2. 本轮改动（0.2.10）

- 根因：`WindowsKeySoundPlaybackCoordinator` 在构造时把 Key 音计划算成不可变 `events` 数组；编辑器回放用 `WindowsKeySoundPlaybackRuntime`，只在 `ScheduleKeySoundPlanRebuild()` 被调用时（文档 ChangeSerial 变化、隐藏组变化、`ApplyKeySoundSettings`）才重建计划。0.2.9 的全局折线 Key 音开关（`RmSlideKeysoundPreferences`）在 `SetRmSlideKeysoundDefault` 里只改了偏好与设置持久化，没有触发重建 → 旧快照继续用旧 cues，必须退出/重开（或做别的触发重建的操作）才生效。
- `MainWindow.SetRmSlideKeysoundDefault`（设置页三个复选框与检查器 RM 折线 Key 音三个开关的共同入口）在 `ApplyGlobalDisplaySettings(save:true)` + `RefreshRmInspectorExtras` 之后新增 `ScheduleKeySoundPlanRebuild();`（内部：`keySoundPlanRebuildPending=true; keySoundRuntime.InvalidatePlayback(); keySoundPlanDebounceTimer.Stop(); Start();`，50ms 后 `RequestKeySoundPlanNow()` 用 `tab.Session.CaptureCommittedDocument()` 与当前偏好重新 `RequestPlanAsync`）。与 `ApplyKeySoundSettings` 走同一路径。
- `PlaytestWindow`：新增字段 `autoSlideCueSignature`；`RebuildAutoSlideCues()` 记录 `(Head, Node, Tail)` 签名；`ScheduleAutoPlaySounds` 开头若签名与当前 `RmSlideKeysoundPreferences` 不同就立即 `RebuildAutoSlideCues()`（折线节点/尾部 cues 立即按新全局值重建，开头音本就在 chord 循环里每拍读全局 `Head`）。播放中切换全局开关即时生效。
- `RecordingAudioMixer` / `MalodyMcSerializer` 每次调用实时读取偏好，无需改动。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.10`，Android `13059 / wildcanyon.0.2.10`。

## 3. 验证（0.2.10）

- RmFree.Specs：**87 passed / 0 failed**。
- 桌面 Release：0 警告 0 错误。Android arm64 Release：0 警告 0 错误。
- UIA 冒烟：(见下，使用 `smoke_027_settings.ps1` 切换三个 Key 音开关、状态文本更新正常、无 fatal；冒烟后删除 `editor-display-settings.json` 中的 4 个新键恢复默认)。
- 说明：音频听感需人工验证：在编辑器开启回放（有 Key 音的谱面）时切换「开头 / 折线节点 / 尾部」，应立即改变后续（含当前播放重排后）的发声，无需退出。

## 4. 遗留

- `source/patch/rmfree-native.patch` 仍为旧 0.2.6 补丁（base 0.2.2 源已丢失）。
- 冒烟脚本会改真实 `%LocalAppData%\LumaChart Studio\Avalonia\editor-display-settings.json`，跑完删 `rmSlideThinStyle/rmKeysoundHead/Middle/Tail` 恢复。

## 5. 新对话起始提示词

```
源码：C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo（git 最新提交=0.2.10）
部署：D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer
先读 HANDOFF_0.2.10_NEW_CHAT.md 与 CHANGELOG-wildcanyon.md。
本轮（0.2.10）：修复折线 Key 音全局开关切换后不立即生效——MainWindow.SetRmSlideKeysoundDefault 末尾调用 ScheduleKeySoundPlanRebuild() 重建编辑器回放计划；PlaytestWindow 播放中检测全局开关签名变化即时重建 AutoPlay cues。
```
