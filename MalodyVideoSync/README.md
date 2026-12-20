# LumaChart Video Sync（MalodyV BepInEx 插件）安装与帮助

## 这个插件解决什么

MalodyV 的 `SkinRuntimeVideo` 在皮肤 Setup 时启动 Unity `VideoPlayer`，之后只做 `Play/Pause`，不会主动 seek 到谱面音频时间；因此皮肤视频是独立时钟，容易和谱面音频产生偏移。

`LumaVideoSync.Plugin.dll` 会：

- 通过 `ChartPlayer` 的真实音频时间（`Malody.Audio.bso.Time`，毫秒）驱动视频时钟；
- 在偏差超过约 40ms 时 seek 对齐（带冷却，避免每帧抖动）；
- 识别 `luma_aligned_video*` 以及 Luma 导入的 `video_*` 视频文件；
- 把同步状态写入 `BepInEx/plugins/LumaVideoSync/sync-debug.log`，方便排查残余偏移；
- **4KSP Bumper 顶层修复（0.1.25）**：扫描游戏/编辑器中 4KSP 的 `SpriteRenderer`，用长条 body 宽度判断单轨宽度，把 2 轨宽、短高度的 Bumper 头抬到长条所在 sortingLayer 的最上层（sortingOrder 30000），并对对象池复用做恢复，避免池化成 Hold 的 renderer 继续压住 Bumper；诊断信息写入 `sync-debug.log` 的 `bumper-layer` 行。

## 只插入视频为什么不能在 MalodyV 原生播放

在 Luma 的「谱面信息 → 背景视频」选择视频，会写 `meta.video` 并把视频复制到谱面目录；这表示 Luma 自己知道这个视频，**不代表 MalodyV 会原生播放**。

MalodyV 播放 Luma 视频还需要两件事：

1. **曲包内有 Luma 生成的播放皮肤和视频资源**：保存/导出曲包时 Luma 会生成 `info.asm`、`info.json`，把 `mode_ext.skin` 写成 `info.asm`，并把对齐后的 `luma_aligned_video.mp4` 随谱面、音频一起放进曲目目录。只有 `meta.video` 没有这些文件时，MalodyV 看不到视频。
2. **MalodyV 端安装本插件并重启**：让皮肤视频跟随谱面音频时钟播放；不安装插件时，即使皮肤能显示视频，也可能出现偏移、暂停/重试后不同步。

## 安装步骤

1. 先**完全退出 MalodyV**（包括后台进程，否则 DLL 被占用无法覆盖）。
2. 在 Luma 中打开「谱面信息 → 背景视频」旁边的 **「插件/帮助」**：
   - 点「自动安装 / 更新到 MalodyV」；或
   - 点「选择 MalodyV 文件夹…」手动选择含 `Malody V.exe` 的根目录。
3. 也可以手动复制：把随 Luma 附带的 `VideoPlugin/LumaVideoSync.Plugin.dll` 复制到

   ```text
   <MalodyV 根目录>\BepInEx\plugins\LumaVideoSync\LumaVideoSync.Plugin.dll
   ```

   确认 MalodyV 已安装并能正常加载 BepInEx。
4. 重新启动 MalodyV，进入带有 `info.asm` / 对齐视频的谱面播放。
5. 需要排查时查看：

   ```text
   <MalodyV 根目录>\BepInEx\plugins\LumaVideoSync\sync-debug.log
   ```

   日志里的 `time`（音频毫秒）与 `vp.time`（视频秒）可用于判断残余偏移。

## Luma 端操作清单

1. 「谱面信息 → 背景视频」→「选择…」导入视频。
2. 「对轴…」调整偏移并保存。
3. 保存谱面并导出 MalodyV 曲包。
4. 确认曲目目录同时存在：谱面 `.mc`、音频、`info.asm`、`info.json`、`luma_aligned_video.mp4`（或 Luma 导入的 `video_*.mp4`）。
5. 在 MalodyV 端完成上面的插件安装并重启。

## 说明

- 4KSP 谱面不使用 `meta.video`，视频请在 VSM 的 `video` / 故事板参数中设置。
- 旧版 Luma 生成的重复 `info_2.asm` 不是必需的；以 `.mc` 的 `mode_ext.skin = "info.asm"` 和实际视频文件为准。
- 插件源码：`MalodyVideoSync/Plugin.cs`。

## 构建（开发者）

```bash
dotnet build MalodyVideoSync/LumaVideoSync.Plugin.csproj -c Release
```

产物：`MalodyVideoSync/bin/Release/LumaVideoSync.Plugin.dll`，发布时复制到部署根目录的 `VideoPlugin/`。
