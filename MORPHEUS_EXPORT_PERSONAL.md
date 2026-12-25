# Luma Key → MorpheusStudio 原生曲库个人导出

## 功能入口

打开一个 **Luma Key 模式**谱面后，顶部文件工具栏在「导出」右侧会出现 **「导出 Morpheus」** 按钮。该按钮只在本人授权校验通过时创建；其他 Windows 用户或设备看不到该入口。

导出不再生成 MCZ，也不需要 MorpheusStudio 有“导入 MCZ”功能。它直接在 MorpheusStudio 的曲库目录里创建一个原生曲目文件夹：

```
K:\SteamLibrary\steamapps\common\Morpheus\CustomMusicCollection\luma-xxxxxxxx\
```

可在启动前用环境变量 `MORPHEUS_STUDIO_CUSTOM_MUSIC` 覆盖曲库目录。

## 生成的曲目文件夹

- 音频：`<标题>[<轨道数>].mp3` 或 `.wav`
  - MorpheusStudio 只扫描 `.mp3` / `.wav`。
  - 源音频若为 `.mp3` / `.wav` 直接复制；若为 Luma 常见的 `.ogg` 等，使用 `tools/ffmpeg.exe` 的 `libmp3lame` 转为 MP3（`-q:a 2`）。
  - 文件名中的 `[轨道数]` 是 MorpheusStudio 读取轨道配置的约定。
- 封面：`<副标题>.jpg` / `.png`
  - 源封面为 jpg/jpeg/png 时直接复制；其他格式用 ffmpeg 转 jpg。
  - 源封面缺失或不可用时写入一个 64×64 的占位 PNG，保证曲库扫描仍完整。
  - 副标题取 Luma 谱面的 Artist。
- 谱面：`Normal[5].csv` 与 `Hard[8].csv`
  - 两份是同一份当前 Key 谱面，星级使用 MorpheusStudio 新建曲目的默认值（Normal 5 星、Hard 8 星）。
  - 直接遵循 MorpheusStudio 的原生 CSV 格式：
    - 表头 `NoteTrackName,NoteTime,IsRelease,NoteCategory`
    - `#BPM,<秒>,false,<bpm>|<网格相位>` 时间行
    - `<轨道>,<秒>,False,Other` 按压行
    - `<轨道>,<秒>,True,Other` 长条松开行（仅长条）
  - 时间由 Luma 的 TimingMap 换算为秒，包含曲目偏移；BPM 变化照常写入。

## 曲目轨道映射

MorpheusStudio 曲库使用 2 / 4 / 6 / 8 轨配置，字母轨按中心对称排布：

| Luma Key 轨数 | MorpheusStudio 轨道数 | 写入的轨道字母 |
| --- | --- | --- |
| 1–2 | 2 | D, E |
| 3–4 | 4 | C, D, E, F |
| 5–6 | 6 | B, C, D, E, F, G |
| 7–8 | 8 | A, B, C, D, E, F, G, H |

源谱超过 8 轨时会提示先改为 8K 或更低轨数，不执行导出。

## 模式限制

**仅 Luma Key 模式允许导出。**

以下谱面会被明确拒绝，不会生成任何曲库文件夹：

- RM Free（含 5K/6K RM）
- 4KSP（MAV）
- 风味 4K
- 任何带 RM 字段或 `VividType` 的 Luma 扩展音符

Key 模式下的普通 Tap 与长条（`endbeat`）会被完整写入；草稿音符不导出。这里不做 RM 滑条转换、4KSP 装饰/染色/SV/脚本转换。

## 使用步骤

1. 在 LumaChart Studio 打开一个 Luma Key 模式谱面（不是 RM、4KSP 或风味 4K）。
2. 点顶部 **「导出 Morpheus」**。成功后会显示曲目文件夹路径、轨道数、音符数及资源处理结果；资源管理器会选中生成的 CSV。
3. 打开 MorpheusStudio，在曲库中点击刷新（如果曲库已经打开）；新曲目会以 `<标题>` 出现，轨道数、副标题、封面、双难度 CSV 均为完整状态。
4. 进入 `谱面 · 普通难度` 或 `谱面 · 困难难度` 即可编辑或保存；两份 CSV 初始内容相同。

> 不需要点击任何“导入 MCZ”；MorpheusStudio 的曲库扫描器会直接发现该曲目文件夹。

## 仅本人授权

- 授权文件：
  `%LocalAppData%\LumaChart Studio\Avalonia\morpheus-personal-export.license`
- 绑定内容：当前 Windows 用户 SID + 本机 `MachineGuid` 的哈希。
- 签名算法：ECDSA P-256 / SHA-256；客户端只内置公钥。
- 校验时机：创建按钮时、每次点击导出时、控制器执行导出前。
- 私钥不进入客户端或部署包，保存在：
  `C:\Users\wildcanyon\.luma-personal-export\morpheus-export-issuer.pem`
- 本次签发的授权有效期至 `2036-12-20T09:40:49Z`。

修改机器、重装 Windows 用户或更换 MachineGuid 后需要重新签发授权；没有有效授权时按钮不会出现，直接调用导出入口也会被拦截。

## 构建与验证

- 源码仓库：`C:\Users\wildcanyon\AppData\Local\Temp\luma_plugin_build\src\repo`
- 新增/修改：
  - `LumaChart.Application/Exporting/MorpheusExportService.cs`
  - `LumaChart.Avalonia/Infrastructure/MorpheusPersonalExportGate.cs`
  - `LumaChart.Avalonia/MainWindow.cs`
  - `LumaChart.Avalonia/Services/AvaloniaWorkspaceController.cs`
  - `LumaChart.Avalonia/ViewModels/MainWindowViewModel.cs`
  - `LumaChart.RmFree.Specs/Program.cs`
- Windows 构建：0 警告 / 0 错误。
- `LumaChart.RmFree.Specs`：77 passed / 0 failed（含原生曲目导出 4 项测试）。
- 使用真实的 MorpheusStudio `SongLibraryService.ScanSongs()` 验证：
  - 真实 Luma 谱面 `Ambiguous Morality` 导出到临时 `CustomMusicCollection`；
  - OGG 音频经 ffmpeg 转为 `Ambiguous Morality[4].mp3`；
  - 生成封面与 `Normal[5].csv` / `Hard[8].csv`；
  - MorpheusStudio 扫描结果：`Title=Ambiguous Morality`、`TrackCount=4`、`HasNormal=true`、`HasHard=true`、`NormalRate=5`、`HardRate=8`、`IsComplete=true`、`Missing=[]`；
  - 导出 295 个可游玩音符，生成 CSV 包含对应的按压/松开行。
- 授权校验：本人环境通过；无授权文件的隔离本地目录返回未检测到授权并拦截。

## 回滚

旧版程序集备份在：

- `.morpheus-re/backup/pre-deploy/LumaChart.Application.dll`
- `.morpheus-re/backup/pre-deploy/LumaChart.Avalonia.dll`

覆盖部署根目录同名 DLL 即可回滚。授权的签发与验证仅控制「导出 Morpheus」入口，不影响 LumaChart 的其他导出与编辑功能。
