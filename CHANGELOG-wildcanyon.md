# 改动清单（wildcanyon 分支）

当前显示版本：**`wildcanyon.0.1`**  
By wildcanyon，基于Kusb123的改版制作。

- Kusb123 版仓库：<https://github.com/kusb114514/LumaChartStudio-Client>
- 本分支仓库：<https://github.com/wildcanyon/LumaChartStudio-Client>
- 上游原仓库：<https://github.com/cux-rn/LumaChartStudio-Client>

本分支以 Kusb123 的 LumaChart Studio（`1.3.0.0-kusb.1.0` 后续本地改版）为基础，
协议版本仍为 `1.3.0.0`（登录 / 在线服务按此识别，不受显示版本改名影响）。
下面列出本版本相对 **Kusb123 版** 的主要改动（1–20K、RM Free、4KSP 等），
Kusb123 分支自身相对上游的改动见 [`CHANGELOG-kusb.md`](CHANGELOG-kusb.md)。

## 版本对应

| 版本 | 内容 |
| --- | --- |
| `wildcanyon.0.1` | 首个 wildcanyon 版本（1–20K / RM Free / 4KSP / SV·VSM / wildcanyonSV 等，见下） |

## 一、普通 Key 模式：支持 1K–20K

- **新建谱面可选 1K–20K**：新建 Key 谱面对话框中的轨道数选择扩展到 20
  （BetterMalodyV MC 扩展口径），不再局限于 4K/5K/6K 等少数轨道数。
- **20K 谱面的完整编辑**：时间轴、Note（单键 / 长条）放置、选择、移动、复制粘贴、
  镜像、分组与批注、校验均可处理 20 轨；`ChartDocument.Normalize` 的 KeyCount 范围
  为 1..20，Lane 校验覆盖全部 20 轨。
- **20K Malody `.mc` 导入 / 编辑 / 导出**：导出保留 `column: 20` 与第 20 轨
  （Lane 19）等全部轨道数据，导入后轨道数不丢失；4KSP 模式固定 4K 的例外不影响普通谱。
- **20K 试玩 / 自动演奏**：试玩渲染、判定与自动演奏按实际轨道数布局（含 20K）。

## 二、RM Free（MalodyV Slide Free RM 模式 7）

- **Key ↔ RM Free 就地互转**：`转为 RM Free` / 转回普通 Key（均支持撤销；RM 转换限
  4K/5K/6K，7K 会被拒绝；普通长条变为直滑条，Tap / Flick 对应转换）。
- **RM Note 类型与编辑**：
  - Tap / Hold / Slide（折线，带绝对路径点） / Flick（方向 + 长度 1..9） / 地雷 / EX；
  - 自由 X 坐标（RM X 0..255，`-1` 取轨道中心）；
  - 放置、选择、拖动、微调（Nudge）时路径点保持同步；
  - 镜像翻转 Flick 与折线 X；复制 / 粘贴带路径点偏移；
  - 折线键音开关（头 / 中间 / 尾三段横向步进 `ksh/ksm/kst`）可独立控制；
  - 折线每一步为水平 / 垂直，并生成首尾方向。
- **MalodyV RM `.mc` / `.mcz` 导入与导出**：
  - 原生解析 mode 7 RM 谱面（`Candy_Cat` 兼容），非 RM 的 mode 7 与不支持的模式仍按原规则拒绝；
  - 导出 Slide Free RM JSON（含 BGM 偏移由 timing delay 补全的毫秒值）；
  - 未知 `meta / song / mode_ext / note / root` 字段在往返中保留；
  - `导出 RM MCZ` 生成可被 MalodyV 导入的 RM 谱包。
- **RM 校验与试玩**：RM 校验允许滑条交叉、只标记同拍同 X 的完全重复；普通 Key 校验逻辑不变；
  试玩按 RM 语义渲染 / 自动演奏。

## 三、4KSP（vivid/stasis）支持

- **MCZ 包导入 / 导出**：读写 `.mcz` 中的 `info.json`、`.vsc`（谱面）、`.vsm`
  （SV / 特效 / 故事板脚本）、`!text / !ct / !txt` 等文本资源、音频与封面；
  4KSP 导出使用右上角「导出 4KSP MCZ」。
- **转为 4KSP**：4K 普通谱可一键转为 4KSP（不可逆提示），谱面走 vivid/stasis 格式。
- **4KSP 音符类型与样式面板**（「4KSP 音符」浮动面板）：
  - 普通单键、长条（可跨 1–4 轨）、bumper、长 bumper、单键 bumper、flick 划键、
    EX 发光键、背景装饰；
  - Note 宽度 1–4、标记 S（严判）/ B（地雷）、自定义颜色与预设色盘 / 屏幕吸色；
  - 左右染色、拉长放置长条、背景装饰的 Key 音 / 透明度 / 形状节点 / 曲线 / 自由边界 /
    任意位置、flick 方向与跟随全局染色、EX 标识等开关；
  - 选中 Note 可直接转换到当前画笔样式；面板可按音符类型记住各自开关状态。
- **导出时的 MalodyV 转换规则**：单键 / 多轨 bumper / 长条等按规则拆分为 MalodyV 可用音符；
  EX → 严判两轨 bumper；背景装饰不导出；Luma 专属样式（颜色 / 严判 / 地雷 / 左右染色等）
  保存在本地元数据，不污染 MalodyV 格式。
- **4KSP 校验与试玩**：重复 Note 校验只标记完全重复（不误报部分重叠与背景装饰）；
  试玩支持 4KSP 自动演奏，并应用 VSM 视觉/流速（近似渲染）。
- **4KSP 开关修复**：左右染色改为**整张谱全局开关**——已放置与之后放置的所有普通单键
  都跟随它；开关状态写入文档（`Vivid.SingleSideColor`），保存退出再进入后仍保持并可继续切换；
  旧存档中按 Note 保存的 `luma_vivid_side` 会自动迁移为全局开关。

## 四、SV / VSM 编辑（Timing → 4KSPSV）

- **4KSPSV 标签页**内分两页：
  - **SV 变速**：编辑 `velocity` / `scrollspeed` 段（起点拍、时长、起速 / 止速、缓动、代理），
    带速度曲线预览与红线定位；支持 `.vsv`（Custom Gimmicks addVelo / addVeloTween 格式）
    导入导出；`velocity` 与 4KSP 的 SV 对应，修改即时写入 `VSM`。
  - **VSM 效果与脚本**：
    - 音符类（`yoffset` `notealp` `noterot` `driven` `wave` `beat` `freeze` `drawdist` …）、
      分轨流速（`scrollspeed` `velocity` `scrollind0–6`）、代理变换（`prx/pry/przm/przx/prrx/przy/prry/prsx/prrz/pra/prvib/spin*` …）、
      裁剪（`prct/prcb/prcl/prcr`、`shct/shcb/shcl/shcr`、`shft/shfb/shfl/shfr`、`shxs/shxp/shxa/shys/shyp/shya`）、
      透明度（`uialpha/notealp/bgalph/scorealph/...`）、后期（`fx_contrast/fx_glow/fx_film/fx_chroma_distort/...`）、
      滤镜（`gray/bloom/fx_underwater/fx_hue_*/fx_posterize/fx_twirl/fx_zoom/fx_red/fish/barrel/glitch*/static/...`）分类筛选与自定义 mod 名；
    - 多代理（proxy -1 全局或 0..64，自动补足代理数）、29 种缓动、值 1 / 值 2、重复段保持；
    - 选中 mod 的值曲线预览（含缓动 / 重复 / `573613` 续接求值和 proxy 累积）；
    - **完整 VSM 原始脚本编辑**：`!obj` / `!comment` / `!text` / `!ct` / `!Part` / `!content` 指令原样保留；
      支持 `_`（空值）、`573613`（续接）、`开始:结束:步长,...` 重复语法；整表修改一次写回、可撤销。
- **VSM 求值器**：`VsmText` 解析/序列化、`VsmEvaluator`（缓动、重复、续接值、proxy 叠加与裁剪）、
  `VsmScrollMap` 对 `scrollspeed × velocity` 积分得到滚动坐标；供曲线预览与试玩使用。

## 五、wildcanyonSV（Timing → wildcanyonSV）

- 把 MalodyV **Scroll Studio v1.4**（`Scroll.lua` 插件）的核心功能移植进 LumaChart：
  - 基础曲线（平滑加速 / 平滑减速 / 波浪 / 呼吸 / 弹簧）；
  - 等距卡顿（标准 / 细碎 / 重卡顿 / 自定义，带与底层速度积分对齐的 jump 距离补偿）；
  - 冲击（Bump / Inverse / 双击 / 三击）；
  - 三角曲线（sin / cos / tan × 加速 / 减速 / 波动）；
  - 视觉特效（抽帧、冻结、闪烁、节奏切片、交替卡顿、渐强卡顿、Jump 视觉 7–14、心跳脉冲）；
  - 谱面预制 1–19（律动、轻微摇摆、高低交替、微切脉冲、爬升+尖峰、阶梯下降、V 字扫描、
    八连爆发、低谷、高门、数字阶梯、巨峰类、基线阶梯、二次增长、峰值放大等）；
  - 工具（删除全部 / scroll / jump / hs，单点 scroll / jump / hs）；
  - 音符触发 7–14（每个选中音符头生成一组 Jump 序列，HS 仅 14 使用）。
- **模式自动识别**：Key / RM Free 写 Timing 的 `scroll / jump / hs` Effect 行；
  **4KSP** 只支持纯 scroll 模板，写入 VSM `velocity` 点（替换区间内旧 velocity、保留故事板指令），
  含 jump/hs 的模板会提示仅纯 scroll 模板可用。
- 应用区间：选中 Note 时取选中音符（含长尾）区间，否则当前红线拍起 1 拍。
- 未移植（本版）：Scroll Studio 的「翻页变速(15)」「长条闪烁(16)」与 Effect 复制/粘贴工具
  （时间轴自带复制粘贴可用）。

## 六、其它

- **4KSP 音符面板开关记忆**：切换音符类型（如单键 → 长条 → 单键）后再切回，
  左右染色、拉长放置长条、严判 / 地雷、flick 方向与全局染色、EX 标识、背景 Key 音 /
  透明度 / 形状参数等不再被重置。
- **「关于修改者」**：设置 → 关于修改者 显示 `By wildcanyon，基于Kusb123的改版制作。`，
  并列 Kusb123 版仓库与本分支仓库链接；改动清单文件指向本文件。
- **移动端共享编译修复**：`NewChartKeyDialog` 改为继承 `PlatformWindow`，
  修复 Android / iOS 共享源码在 `PlatformWindow : UserControl` 下 `ShowDialog` 类型不匹配；
  新增的 4KSPSV / VSM / wildcanyonSV 控件随 `LumaChart.Avalonia/**/*.cs` 自动编译进移动端。
- **版本与更新检查**：显示版本改为 `wildcanyon.0.1`；更新检查把该显示版本映射回
  `1.3.0.0` 协议基线，避免误报上游有新版本；Android `versionCode` 13001。
- **测试**：`LumaChart.RmFree.Specs` 32 项全部通过（含 RM / 4KSP / VSM / 4KSPSV / wildcanyonSV）；
  Windows 桌面版与 Android arm64 APK 构建通过。
