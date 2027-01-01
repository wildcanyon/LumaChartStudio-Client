# LumaChart Studio wildcanyon 0.2.9 交接总结（新对话用）

更新时间：2027-01-01  
当前版本：**wildcanyon.0.2.9**（桌面 `1.3.0.0-wildcanyon.0.2.9`，Android `versionCode 13058`）  
本轮主题：**RM 折线 Key 音开关改为全局有效；修复未选中折线时右键误删折点**。

## 1. 环境（同 0.2.8）

- 源码：`C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo`（git 最新提交 = 0.2.9）
- SDK：`%LOCALAPPDATA%\Temp\luma_plugin_build\dotnet10`（10.0.405，android workload 已装）
- 构建桌面：`dotnet build LumaChart.Avalonia/LumaChart.Avalonia.csproj -c Release -v:minimal -p:NuGetAudit=false`
- 规格：`dotnet run --project LumaChart.RmFree.Specs/LumaChart.RmFree.Specs.csproj -c Release -v:quiet -p:NuGetAudit=false`
- Android：`dotnet build LumaChart.Android/LumaChart.Android.csproj -c Release -r android-arm64 -v:minimal -p:NuGetAudit=false -p:AndroidSdkDirectory=C:/Users/wildcanyon/AppData/Local/Android/Sdk -p:JavaSdkDirectory="C:/Program Files/Microsoft/jdk-21.0.8.9-hotspot"`
- 部署根：`D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer`；旧 DLL 备份 `RMFreeNativePlugin/backup-0.2.8-pre-0.2.9/`
- 冒烟脚本：`%LOCALAPPDATA%\Temp\luma_sv\smoke_029.ps1`（右键未选中折线）、`smoke_027_settings.ps1`（设置页）

## 2. 本轮改动（0.2.9）

### 2.1 RM 折线 Key 音开关改为全局有效
- 新文件 `LumaChart.Core/RmSlideKeysoundPreferences.cs`：`public static class RmSlideKeysoundPreferences { Head, Node, Tail = true }`——全局三开关（开头 / 折线节点 / 尾部，可多选）。
- `RmFreeEditingService.GetSlideKeysoundSteps(note, keyCount)` 改为读取 `RmSlideKeysoundPreferences`（不再读 note 的 `RmKeysoundHead/Middle/Tail`）。语义不变：Head=cues 头拍；Node=中间折点拍（跳过≤头拍）；Tail=最后折点拍；同拍合并（Head 优先→Node→Tail）。
- `WindowsKeySoundPlaybackCoordinator`、`RecordingAudioMixer` 都调用 `GetSlideKeysoundSteps`，因此自动全局。
- `PlaytestWindow`（试玩 AutoPlay）：`ScheduleAutoPlaySounds` 的 chord 循环跳过 `RmKind == Slide && !RmSlideKeysoundPreferences.Head` 的起始音；新增字段 `autoSlideCues`/`autoSlideCueIndex`，`ResetAutoSoundCursor` 末尾调用 `RebuildAutoSlideCues()`（遍历 `session.Notes` 去重 Guid，`GetSlideKeysoundSteps` 过滤掉 Head，用 `session.TimingMap.BeatToMilliseconds` 换算并排序），调度循环末尾按 lookAhead 播放 cue（`WindowsKeySoundService.ChordVoiceGain(1)`、`keySounds.PlayThrough/Play`，计入 autoKeySoundAccepted 等计数）。`using LumaChart.Core; using LumaChart.RmFree.Core;` 已加。
- `MalodyMcSerializer` 写 RM 折线 `ksh/ksm/kst` 改为按 `RmSlideKeysoundPreferences`（开=Remove 键、关=0），不再看 note 旧标记。读取仍解析到 note 字段（仅作旧数据/兼容）。
- `MainWindow`：`ApplyGlobalDisplaySettings` 同步 `RmSlideKeysoundPreferences.* = globalRmKeysound*`（启动加载与切换都走它）；`SetRmSlideKeysoundDefault(part,value)` 更新全局字段+prefs → `ApplyGlobalDisplaySettings(save:true)`（同步 timeline 属性、设置页复选框和持久化）→ `RefreshRmInspectorExtras` + `timeline.InvalidateVisual()`；状态文本「RM 折线 Key 音（全局）：… · 对所有 RM 折线生效（含已放置的折线）」。
- 检查器：`RefreshRmInspectorExtras` 三个 `rmKeysound*Toggle` 改为显示 `RmSlideKeysoundPreferences.Head/Node/Tail`（仅选中折线时可点）；`SetSelectedRmSlideKeysound` 改为直接调用 `SetRmSlideKeysoundDefault`（即也改全局）。设置页与检查器 tooltip / 行标题改为「（全局，可多选）」。`SetSelectedRmSlideKeysound` 旧的 session.Mutate 逐条修改逻辑已删除。
- 新放置折线仍把当前全局值写进 note.RmKeysound*（`TimelineSurface` 的 `RmSlideKeysound*` 属性照旧传递），但回放/导出已不以它为准；`luma_rm` 备份仍会保留这些旧字段。

### 2.2 修复未选中折线时右键误删折点
- 根因：`TimelineSurface.TryPopRmSlidePointAt(point, geometry)` 在 `session.Selection.Count == 1` 但不满足时回退 `HitTestRmDisplayedNote(point)` 命中鼠标下折线并**把选区改成它**，随后 `DeleteSelectedRmWaypoint()`（或 points.Count<=1 时删整条）。所以一条未选中的折线被右键时会先被自动选中，再被删掉最后一个折点/整条。
- 修复：`TryPopRmSlidePointAt` 现在要求 `session.Selection.Count == 1`、选中项是 `RmNoteKind.Slide` 且有折点、并且 `HitTestRmDisplayedNote(point)?.Id == 选中折线.Id`（右键落在选中的这条折线上）；否则直接 `return false`（不选中、不删除、不改选区、无状态提示）。其余删除逻辑（points.Count<=1 删整条、否则 DeleteSelectedRmWaypoint）保持不变；草稿内的 `PopRmSlideDraftPoint()` 不动。
- 冒烟（`smoke_029.ps1`）：放置折线 → Select 点空白（「已选择 0 个 Note」）→ 切回折线工具右键该折线（坐标 870,520）→ 状态仅为光标拍位「L3 · 0:3/4」，无删除提示；Ctrl+S 后文件 678 条（677+1 新折线），新折线 `beat [0,3,4] x159 seg [dx 64]` 完整。

## 3. 验证（0.2.9）

- RmFree.Specs：**87 passed / 0 failed**。用例「0.2.9 RM polyline Key-sound switches are GLOBAL (head/node/tail apply to every slide, old or new)」：旧 per-note 标记全关但全局全开 → Head@0/Node@1,@2/Tail@3；各全局组合；竖直直滑条（旧标记开、全局 Head/Tail 关 → 静音）；单点横向折线；导出 ksh/ksm/kst 跟随全局（旧标记全开但全局 node/tail 关 → 写出 ksm=0、kst=0；解析后所有旧标记关，全局全开再导出 → 三个字段全省略）。0.2.7 用例的 MC 往返断言改为在全局 (Head=true,Node=false,Tail=false) 下序列化再恢复。
- 桌面 Release：0 警告 0 错误。Android arm64 Release：0 警告 0 错误。
- UIA 冒烟（`smoke_027_settings.ps1` 在 0.2.9 构建上）：设置页三开关状态文本「RM 折线 Key 音（全局）：折线节点 不播放 · 当前：开头✓ 节点× 尾部✓ · 对所有 RM 折线生效（含已放置的折线）」等，其余控件正常；冒烟后已把真实 `editor-display-settings.json` 的 4 个新键删掉恢复默认。
- 听感未自动化（播放/试玩自动播报依赖真实音频）；逻辑层由规格保证。

## 4. 遗留 / 注意

- `ChartNote.RmKeysoundHead/Middle/Tail` 现为旧数据（放置时仍写、`luma_rm` 备份读写、联机同步字段保留），不再影响回放/导出；如后续觉得冗余可清理。
- `source/patch/rmfree-native.patch` 仍是旧 0.2.6 补丁（base 0.2.2 源丢失）。
- 构建/部署流程、冒烟坐标与 0.2.7/0.2.8 相同；`smoke_027_settings.ps1` / `smoke_028.ps1` 会改真实 `editor-display-settings.json`，跑完删掉 `rmSlideThinStyle/rmKeysoundHead/Middle/Tail` 恢复默认。

## 5. 新对话起始提示词

```
源码：C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo（git 最新提交=0.2.9）
部署：D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer
先读 HANDOFF_0.2.9_NEW_CHAT.md 与 CHANGELOG-wildcanyon.md。
本轮（0.2.9）：RM 折线 Key 音三开关改为全局（RmSlideKeysoundPreferences：回放/试玩 AutoPlay/录制混音/导出/设置页+检查器同源）；修复未选中折线时右键自动选中并删折点（TryPopRmSlidePointAt 现在要求单选中且右键命中该选中折线）。
```
