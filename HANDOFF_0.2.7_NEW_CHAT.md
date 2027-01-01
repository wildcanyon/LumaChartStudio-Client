# LumaChart Studio wildcanyon 0.2.7 交接总结（新对话用）

更新时间：2027-01-01  
当前版本：**wildcanyon.0.2.7**（桌面 `1.3.0.0-wildcanyon.0.2.7`，Android `versionCode 13056`）  
本轮主题：**RM 折线 Key 音放置开关（开头 / 折线节点 / 尾部，可多选）、第二种外观「细线」、RM 折线分组（按颜色放置 + 可选加入分组 Note）**。

> ⚠ 本轮开始前 `%LOCALAPPDATA%\Temp\luma_plugin_build` 被系统临时目录清理掉了（源码、.NET SDK、patch 副本全部丢失）。
> 已重建：`src/repo` = GitHub `wildcanyon/LumaChartStudio-Client` main（0.2.3 快照） + 从会话日志（`.dsh/sessions/.../session.v4.jsonl.zstd`，含 0.2.4~0.2.6 全部编辑命令）按顺序回放得到的 0.2.6 源码；
> 新 SDK 10.0.405 用 dotnet-install 重装到 `%LOCALAPPDATA%\Temp\luma_plugin_build\dotnet10`（**Android workload 需重新 `dotnet workload install android`**；NuGet 全局缓存 `~/.nuget/packages` 仍在）。
> 重建后的 0.2.6 基线可编译（0 警告 0 错误）并通过 86 项 RmFree.Specs，但**构建产物 DLL 与 0.2.6 部署 DLL 的哈希不一致**（构建路径/时间戳或个别未回放的无害改动），基线已在 `src/repo` 建 git 提交便于 diff。旧 `src/patch/{a,b,check2}` 已随 temp 丢失，旧 `source/patch/rmfree-native.patch` 仍为 0.2.6 版（基于已丢失的 0.2.2 源），本轮未重生成。

## 1. 路径

- 部署根：`D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer`
- 源码：`C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo`（已 `git init` + 基线提交；github 0.2.3 压缩包在 `src\gh_main.tar.gz`）
- SDK：`%LOCALAPPDATA%\Temp\luma_plugin_build\dotnet10`（10.0.405，dotnet-install 重装）
- 构建：桌面 `dotnet build LumaChart.Avalonia/LumaChart.Avalonia.csproj -c Release -v:minimal -p:NuGetAudit=false`
- 规格：`dotnet run --project LumaChart.RmFree.Specs/LumaChart.RmFree.Specs.csproj -c Release -v:quiet -p:NuGetAudit=false`
- Android：`dotnet build LumaChart.Android/LumaChart.Android.csproj -c Release -r android-arm64 -v:minimal -p:NuGetAudit=false -p:AndroidSdkDirectory=C:/Users/wildcanyon/AppData/Local/Android/Sdk -p:JavaSdkDirectory="C:/Program Files/Microsoft/jdk-21.0.8.9-hotspot"`（需先装 android workload）
- 旧 DLL 备份：`RMFreeNativePlugin/backup-0.2.6-pre-0.2.7/`

## 2. 本轮改动（0.2.7）

### 2.1 RM 折线可选 Key 音播放开关（开头 / 折线节点 / 尾部）
- 模型沿用 `ChartNote.RmKeysoundHead/Middle/Tail`（MC `ksh/ksm/kst`，开=默认省略，关=0）。
- `RmFreeRules` 无改动；`RmFreeEditingService.CreateRmSlide(..., bool keysoundHead=true, bool keysoundMiddle=true, bool keysoundTail=true)`；`PlaceRmSlide(..., int? headX=null, bool keysoundHead=true, bool keysoundMiddle=true, bool keysoundTail=true, string? slideColor=null)`，放置时写入三开关与 `SetRmSlideColor`。
- `TimelineSurface` 新增属性 `RmSlideKeysoundHead/Middle/Tail`（放置默认值，MainWindow 同步）。
- 设置 → 编辑器设置 →「吸附与视图」新增「RM 折线 Key 音（放置，可多选）：开头 / 折线节点 / 尾部」三个复选框（`Settings.RmSlideKeysound.Head/.Middle/.Tail`，全局持久化 `editor-display-settings.json` 的 `rmKeysoundHead/Middle/Tail`，默认全开）。MainWindow：`SetRmSlideKeysoundDefault(part,value)`、`ApplyGlobalDisplaySettings/Load/Save` 同步。
- 检查器里选中折线的「折线 Key 音」开关改名/提示为 开头 / 折线节点 / 尾部（`Inspector.Note.RmKeysound.Head/Middle/Tail`，仍可逐条修改当前折线的 ksh/ksm/kst），`SetSelectedRmSlideKeysound` 状态文本同步。
- 回放/录制仍由 `RmFreeEditingService.GetSlideKeysoundSteps` + `WindowsKeySoundPlaybackCoordinator` 按横向步与三开关决定发声（本次未改语义）。

### 2.2 第二种外观「细线」
- 全局显示设置 `rmSlideThinStyle`（`editor-display-settings.json`，默认 false=现有造型）；`TimelineSurface.RmSlideThinStyle` 属性；设置页复选框「RM 折线细线外观（更细、方形、更直观；关闭保持现有造型）」（`Settings.RmSlideThin`）。
- `DrawRmSlidePath`：`thin = rmSlideThinStyle`；色带粗 `thin ? max(2.6, width*0.13) : max(6, width*0.30)`；`DrawRmRibbon(..., thin, accent)` 用 `PenLineCap.Square` + `PenLineJoin.Miter` 且描边减薄；`DrawRmDirectionArrow` 细线时更小更方；`DrawRmSlideHead/TailCap` 细线时为小方块（CornerRadius 0）；`DrawRmSlideWaypointHandles` 细线时方形手柄；`DrawRmSlideDraft`/`DrawRmSlidePreviewTail` 同样生效。默认（关闭）路径完全保持旧代码分支。
- 只影响编辑器时间轴绘制；不写入谱面数据。

### 2.3 RM 折线分组（按颜色放置 + 可选加入分组 Note）
- 模型：`ChartMetadata.RmSlideGroupingEnabled / RmSlideGroupColor / RmSlideGroupAddToGroup`（MC meta `_luma_rm_slide_group` / `_luma_rm_slide_color`（仅红显式写，#FF5C5C；缺失=蓝 #4C8DFF）/ `_luma_rm_slide_group_add`）。`ChartNote.RmSlideColor` 读 `UnknownData["luma_rm_color"]`（`RmFreeRules.SlideColorKey`），`SetRmSlideColor(string?)` 写入/清除；`RmFreeRules.NormalizeSlideColor / IsSlideGroupRed / SlideColorKey / SlideGroupBlue / SlideGroupRed`。
- `MalodyMcSerializer`：meta 读写上述三键；RM note 读 `group`（此前被排除却未读）并写 `group`；`luma_rm_color` 随 UnknownData 往返。
- `ChartDocument.Normalize`：折线颜色规范化为 #RRGGBB；非折线 RM Note 删除 `luma_rm_color`。
- `RmFreeEditingService`：`CreateRmBackup` 写入 `"c"` 颜色、`TryRestoreRmBackup` 恢复；`ConvertToKeyMode` 把颜色从 UnknownData 移入 `luma_rm` 备份。
- `EditorSession.MetadataState` 加三字段（切换计入 undo/dirty/联机局部撤销）。
- `TimelineSurface`：字段 `rmSlideThinStyle/rmSlideKeysound*/rmSlidePlacementColor/rmSlideGroupAddToGroup/rmSlideDraftColor`；属性 `RmSlideThinStyle/RmSlideKeysoundHead/Middle/Tail/RmSlidePlacementColor/RmSlideGroupAddToGroup`。
  - 放新头时 `rmSlideDraftColor = RmSlidePlacementColor`（**颜色只在放头那一刻锁定**，之后改设置/改颜色不影响当前草稿）；续画既有折线 `rmSlideDraftColor = slide.RmSlideColor`；`CancelRmSlideDraft` 清空。
  - `FinishRmSlideDraft`：`placementGroup = rmSlideGroupAddToGroup ? PlacementGroup : 0`；`PlaceRmSlide(..., placementGroup, headX, rmSlideKeysoundHead, rmSlideKeysoundMiddle, rmSlideKeysoundTail, draftColor)`；状态文本「已创建 RM 折线滑条 · N 个折点（Key 音 头节尾/…；默认绿色/蓝色分组/红色分组）」。
  - 绘制：`DrawRmSlidePath(..., string? colorHex=null)` → `ResolveRmSlideAccent(colorHex)`（`RmBlueSlideAccent`/`RmRedSlideAccent`/自定义；含 body/head/node/arrow/draft/edge/handle 笔刷），带颜色的折线不叠加默认绿色头尾渐变；`DrawRmNote` 传 `note.RmSlideColor`；`DrawRmSlideDraft`/`DrawRmSlidePreviewTail` 传 `rmSlideDraftColor`。
- `MainWindow`：设置页新增「RM 折线分组：按颜色放置折线…」（`Settings.RmSlideGrouping`）、「折线分组颜色：蓝色（默认）/ 红色」（`Settings.RmSlideGroupColor.Blue/.Red`，Button）与「放置时同时加入当前分组（分组 Note）」（`Settings.RmSlideGroupAdd`）；`UpdateRmSlideGroupMetadata`、`StyleRmSlideColorButton`；`RefreshRmModeUi` 按当前谱面（仅 IsRmFree 可用）同步并回填 `timeline.RmSlidePlacementColor / RmSlideGroupAddToGroup`；关闭分组后新折线恢复默认绿色，已放置的颜色保留。

## 3. 验证（0.2.7）

- RmFree.Specs：**87 passed / 0 failed**（新增「0.2.7 RM 折线 Key 音开关（开头/节点/尾部）/ 折线分组颜色 / 分组 Note 往返」：PlaceRmSlide keysound 多选 → ksh/ksm/kst、luma_rm_color、group；默认无颜色/组 0/三开；meta 往返 enabled/red/add；默认蓝不显式写；Normalize 颜色大写规范化与非折线清键；RM→Key→RM 颜色备份恢复；NormalizeSlideColor 助手）。
- 桌面 Release：0 警告 0 错误（`LumaChart.Avalonia.csproj` Version `1.3.0.0-wildcanyon.0.2.7`，`AvaloniaClientBuildInfo.DisplayVersion = wildcanyon.0.2.7`）。
- Android arm64 Release：**已成功构建，0 警告 0 错误**（重装 SDK 后先执行了 `dotnet workload install android` 装好 android workload；csproj `13056 / wildcanyon.0.2.7`）。
- UIA 冒烟（构建输出 exe，fixture `TestFiles\RMFree_CandyCat.mc` 的临时副本）：
  - 设置页 `Settings.RmSlideThin`（Off→On）、`Settings.RmSlideKeysound.Head/Middle/Tail`（默认 On，可任意关）、`Settings.RmSlideGrouping`（Off→On 后颜色按钮/加入分组才可用）、`Settings.RmSlideGroupColor.Blue/Red`、`Settings.RmSlideGroupAdd` 全部存在并与状态文本一致；
  - 开启分组 + 红色（+细线、关闭尾部）放置折线：状态「已创建 RM 折线滑条 · 1 个折点（Key 音 头节；红色分组）」；保存的 mc：`meta._luma_rm_slide_group=1`、`meta._luma_rm_slide_color=#FF5C5C`、`meta._luma_rm_slide_group_add=1`；新折线 `{'luma_rm_color':'#FF5C5C','beat':[0,3,4],'x':159,'w':64,'seg':[{'beat':[0,1,4],'x':64}],'kst':0}`；
  - 截图确认：关闭细线时红色折线为默认宽色带外观（红头/红箭头）；开启细线时同一折线为更细的方形线条（细色带 + 小方形头 + 方形小箭头）；
  - 冒烟脚本在 `%LOCALAPPDATA%\Temp\luma_sv\`（`smoke_027_settings.ps1`、`smoke_027_place.ps1`、`smoke_027_thin.ps1`、`smoke_027_thinplace.ps1`）；注意冒烟会改真实 `%LocalAppData%\LumaChart Studio\Avalonia\editor-display-settings.json`，已恢复（新键删除=默认）。
  - 注：冒烟中"Inspector.Note"逐条三开关只做了代码/规格级确认，未单独 UIA 点选（其名字由 横向头/中间/横向尾 改为 开头/折线节点/尾部）。

## 4. 已知限制 / 下一步

- **Android**：workload 已安装（`dotnet workload install android` 成功），构建通过。
- **部署**：0.2.7 DLL 已复制到部署根（Core/Application/Online/Avalonia/RmFree.Core）与 `RMFreeNativePlugin/dist`（Core/Application/Avalonia/RmFree.Core），旧 0.2.6 备份在 `backup-0.2.6-pre-0.2.7/`；`source/patch/rmfree-native.patch` 仍是 0.2.6 旧补丁（base 源已丢失，未重生成）。
- 折线分组颜色目前只有 蓝/红 两个预设；颜色只影响编辑器绘制，MalodyV 不识别 `luma_rm_color`（未知字段会被 MaV 忽略/可能不保留——未经 MaV 实测）。
- `group` 字段此前 RM 谱面不写不读；本版开始读写，MalodyV 对 mode 7 的 `group` 字段未知（按 Key 模式同名字段写出，风险低）。
- `GetSlideKeysoundSteps` 仍按「横向步」归属 ksh/ksm/kst；若 MaV 实测发现 ksm 是对每个节点（含纵向节点）发声，需要再改 `GetSlideKeysoundSteps` 与 `WindowsKeySoundPlaybackCoordinator`。
- 全局显示设置（细线/Key 音默认）在 `editor-display-settings.json`；分组三开关按谱面元数据。

## 5. 新对话起始提示词

```
源码：C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo（git 基线=重建的 0.2.6，工作区=0.2.7）
部署：D:\LumaChart Studio Avalonia Preview KusbVer - 2026-11-13\LumaChart Studio Avalonia Preview KusbVer
先读 HANDOFF_0.2.7_NEW_CHAT.md 与 CHANGELOG-wildcanyon.md（注意 temp 曾丢失、源码为 GitHub 0.2.3 + 会话日志回放重建）。
本轮（0.2.7）：RM 折线 Key 音放置开关（开头/折线节点/尾部）、细线外观（全局）、折线分组（蓝/红颜色在放头时锁定 + 可选加入分组 Note）。
```
