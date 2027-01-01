# 改动清单（wildcanyon 分支）

当前显示版本：**`wildcanyon.0.2.10`**  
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
| `wildcanyon.0.2.10` | **修复 RM 折线 Key 音开关切换后不立即生效**：全局 Key 音开关（开头 / 折线节点 / 尾部）切换后，编辑器回放的 Key 音计划是不可变快照，原先要等文档变化或退出重开才重建；现在切换即 `ScheduleKeySoundPlanRebuild()` 立即重建并重排当前播放（50ms 防抖），试玩 AutoPlay 播放中也即时重建 折线节点 / 尾部 cues。 |
| `wildcanyon.0.2.9` | **RM 折线 Key 音开关改为全局有效；修复未选中折线时右键误删折点**：三个开关（开头 / 折线节点 / 尾部，可多选）不再是“只对新放置折线生效”的放置选项，而是全局开关（`RmSlideKeysoundPreferences`）——编辑回放、试玩 AutoPlay、录制混音、MalodyV 导出（ksh/ksm/kst）以及检查器里的同名开关全部按全局值实时生效，对已放置的旧折线和之后新放置的折线一视同仁；修复折线工具右键会先自动命中/选中鼠标下的折线再删掉它最后一个折点（把未选中的、尤其是最后放置的折线按部分删除）的问题：现在只对**当前已选中且右键落在其上**的那一条折线撤回折点/删折线。 |
| `wildcanyon.0.2.8` | **修复 RM 折线 Key 音开关不生效；细线外观与节拍线对齐；折线分组自定义色号**：Key 音三开关按部位真正生效——`开头`=滑条头拍、`折线节点`=每个中间折点拍、`尾部`=终点拍（竖直收尾/直滑条同样受控，同拍只响一声；编辑器回放与录制混音一致遵守）。细线外观下折线直接画在拍线上（扣掉 Note 对齐锚点造成的上移缝隙，命中与绘制一致）。折线分组颜色新增自定义色号（`#RRGGBB`/`RRGGBB`/`#RGB`/`#AARRGGBB`），写入 `meta._luma_rm_slide_color`，颜色仍在放头时锁定。 |
| `wildcanyon.0.2.7` | **RM 折线 Key 音开关（放置）/ 细线外观 / 折线分组颜色**：设置 → 编辑器设置 →「吸附与视图」新增「RM 折线 Key 音（放置，可多选）：开头 / 折线节点 / 尾部」（三个独立复选，写入折线的 `ksh/ksm/kst`）与第二种外观「细线」（更细、方形端点/方角、小方块头尾与节点手柄；默认关闭，保留现有造型）；新增「RM 折线分组」按谱面开关：开启后可选择放置颜色（蓝 #4C8DFF 默认 / 红 #FF5C5C），颜色只在放下滑条头那一刻决定、直到折线结束不变，折线整条按该色绘制，并可勾选「放置时同时加入当前分组（分组 Note）」。 |
| `wildcanyon.0.2.6` | **折线超界、Ctrl+M 镜像选中、折线草稿撤销**：设置 → 编辑器设置 → 吸附与视图 新增「折线超界」（RM / 风味4K+RM 可用，按谱面保存 `meta._luma_rm_slide_oob`）：RM 折线头/折点可在轨道左右各一轨宽度内放置（X −256..511），时间轴放置/悬停/绘制、校验、镜像、移动、MC 读写与 RM↔Key 备份都保留超界坐标；快捷键新增「镜像选中的 Note」（`Mirror`，默认 `Ctrl+M`）；RM 折线草稿（绘制/续画）时 Ctrl+Z 撤回上一草稿折点、Ctrl+Y 重做，草稿步骤用完再按取消草稿。 |
| `wildcanyon.0.2.5` | **事件轨道改为 MDT 式实时状态**：Timing「事件轨道」（最多 5 条）的 note消失 / note出现 / 单轨变速 / note抖动 按红线/播放头所在拍实时求值，并同步到试玩预览（事件点 / 事件区间）。 |
| `wildcanyon.0.2.4` | **事件轨道、联机待放置修复、折线续画修复、SDVX 音弧曲线**：Timing 移除「风味4K」脚本页改为「事件轨道」（note消失 / note出现 / 单轨变速 / note抖动，最多 5 条；旧 kind50 与 flavorScripts 的单轨变速自动迁移）；联机时他人放置不再取消本地折线/Flick 草稿；修复 RM 折线点击尾部续画同拍横向段被判无改动而丢弃；SDVX 音弧（kind 20）支持 SI/SO 及组合曲线。 |
| `wildcanyon.0.2.3`（个人附加） | **Luma Key → MorpheusStudio 原生曲库导出（仅本人）**：新增“导出 Morpheus”按钮，仅接受 Luma Key 模式（拒绝 RM / 4KSP / 风味4K，最多 8 轨）。不再走 MCZ 导入流程，而是直接写入 MorpheusStudio 的 `CustomMusicCollection\luma-xxxxxxxx\`：命名音频 `<标题>[<2/4/6/8>].mp3|wav`、封面 `<副标题>.jpg|png`（缺失时生成占位封面）、`Normal[5].csv` 与 `Hard[8].csv`（同一份原生 CSV，含 `#BPM`、Tap、按压/松开行长条）。源音频为 OGG 等格式时用 tools/ffmpeg 转 MP3。功能仅在本人 Windows SID + 设备指纹 + ECDSA 授权校验通过时显示与执行，授权文件为 `%LocalAppData%\LumaChart Studio\Avalonia\morpheus-personal-export.license`，私钥不进客户端。 |
| `wildcanyon.0.1` | 首个 wildcanyon 版本（1–20K / RM Free / 4KSP / SV·VSM / wildcanyonSV 等，见下） |
| `wildcanyon.0.1.1` | 修复保存弹窗（跨线程）、VSM 时间轴侧边标记与跳转、VSM 页内置帮助、bumper 绘制/点击优先于长条；染色 bumper 识别探索 |
| `wildcanyon.0.1.2` | VSM 起始拍跟随红线；标记右键选择/框选与 Ctrl+C/V 复制粘贴（保留数据与间隔）；修复分类/mod/缓动栏显示不刷新；缓动曲线预览与图例；结构化帮助 + 加速/倒退/缓速说明（参考 MooN 谱面） |
| `wildcanyon.0.1.3` | 帮助示例一键复制到参考栏并自动识别各列、按模板加入（保留拍间隔/数据）；修复导出的 4KSP 中 bumper 被长条头挡住（同拍输出顺序 hold 在前、bumper 在后）；beat 抖动公式改为 MalodyV 实测实现（×0.11 缩放、二次包络、交替符号） |
| `wildcanyon.0.1.4` | Key / RM 模式背景视频（meta.video）与故事板 BGA 编辑（meta.bga / .uis，便捷图层生成器 + 原始脚本）；确认 4KSP 不支持 jump/scroll/hs 并给出类 jump 的 velocity 脉冲 / yoffset 写法（帮助卡片可复制到参考栏） |
| `wildcanyon.0.1.5` | 4KSP 难度信息编辑（info.json 槽位/难度名/定数/谱师，默认槽位 1 不再显示 encore 0，导出按槽位命名 vsc/vsm）；4KSPSV 页 velocity/scrollspeed 栏显示修复 + 本页帮助；视频对轴对话框（Windows Media Foundation 预览帧跟随主音频/红线、偏移写入 meta._luma_video_offset、立即持久化）；故事板编辑器重做（图层列表 + 预览画面/时间条 + 结构化编辑 + 高级脚本 + 帮助页）；Epistrofi 视频未播放原因查明（.mc 无 meta.video + MalodyV 本版本播放场景不读取 Video/BGA 元数据） |
| `wildcanyon.0.1.6` | 4KSP 槽位下拉显示修复（不再一直显示 4 · encore）；4KSPSV 帮助页卡片化 + 分类下拉 + 示例「复制到参考栏」+ 参考栏识别填入/按模板加入 + 起始拍跟随红线（与 VSM 页一致）；视频对轴 v2（后台线程解码、两步对轴：选视频帧 V + 基准时间 A → 偏移 = V − A + 对齐检查/试播）；**让 MalodyV 播放故事板**：新增 MalodyV SkinFile(.asm) 生成并写入 `meta.mode_ext.skin`（MalodyV ScenePlay.PrepareSkin → Skin.CreateFromASMFile 实际读取）；故事板编辑器标题拖动、运动下拉显示修复 |
| `wildcanyon.0.1.7` | 视频对轴 v3：修复卡顿（顺序读帧、限频、防抖、预览缩小）；修复窗口移动（标题 Border 拖动手柄）；**让 MalodyV 播放背景视频**：新增 CustomVideo 模块（usage=99、type=5005，Module.Image.file、fps=100→1×、repeat=1 循环），`chart_playback.asm` 统一生成并写 `meta.mode_ext.skin`；依据 MalodyV `SkinRuntimeVideo.Setup` 反汇编字段映射 |
| `wildcanyon.0.1.8` | 查明 MalodyV `always_skin=true` 使谱面皮肤跳过并设 false；新增 SDVX 音弧 & 大音符 FX、SDVX 音效目录与预览、working.mc 持久化；测试 40 项 |
| `wildcanyon.0.1.9` | MalodyV 视频最终修复（info.asm+info.json）；SDVX 横向/无缝/颜色/超界/Key 音/实时音效/方形+不透明度/面板优化；LumaComboBox 全局下拉修复；测试 40 项 |
| `wildcanyon.0.2.3` | **编辑器背景视频/GIF、Alt+Tab录制范围渲染、4KSP(MAV)与风味4K拆分、颜色工具重构、超界16轨输入、便捷装饰“其他”、脚本效果修复**：编辑器背景支持视频/GIF/WebP/图片循环播放与透明度/亮度/染色/可视化对轴，遮蔽透出当前媒体帧；Alt+Tab 打开时间轴范围选择并在范围内逐帧录制渲染 GIF/MP4/PNG；4KSP=官方兼容MAV子集，其余扩展归入风味4K并支持RM共存与旧谱迁移；颜色工具改为可移动窗口，新增基本颜色/色号盘/自定义色及头/尾/渐变停靠点分段不透明度，移除音符面板颜色选择；16轨输入对超界轨按同一轨道内1/4区间放置；便捷装饰背景/遮蔽/染色适配「其他→音乐波形/锯齿」及密度/幅度；脚本效果改为预设+幅度/时间/曲线/恢复并在编辑页始终生效。 |
| `wildcanyon.0.2.2` | **颜色工具/渐变、16轨超界轨修复、背景波形/锯齿、媒体移动镜像、脚本Note效果**：快捷工具新增“颜色工具”（查看/复制色号、批量同色/同类、多色渐变与位置/不透明度、应用到选中）；16轨切换时重映射超界轨Note列；背景装饰新增音乐波形/锯齿（密度/中心/前后幅度）；修复多媒体装饰移动与镜像；新增kind50脚本效果Note（区域倒转/单轨静止/扩大视角/音符横向移动/滤镜黑白反色霓虹），受设置“编辑器内实现SV及VSM效果”控制。 | 
| `wildcanyon.0.2.1` | **超界轨道拍号修正、拖动放置超界轨、遮蔽/染色曲线形状**：OOB 拍号改为与时间轴一致（1 起，`234,1/2`=时间轴第234.5拍），JSON v6 并迁移 v5/旧版；快捷工具栏新增“拖动超界轨”，按面板所选槽位/宽度在超界列拖动创建轨道；遮蔽/染色新增 B/S/SO/SI/SOSO/SISI/SISO/SOSI 曲线条带形状，曲线值存 `VividCurve`。暂不上传 GitHub。 | 
| `wildcanyon.0.2.0` | **0.2.0 里程碑**：汇总 0.1.28→0.1.47 的 Emoji/整段文字、几何/彩色与旋转、媒体染色层、超界轨道1/4槽位与96轨、视距适配、拍到拍时间单位、SV/FX区间显示开关与横向避让、SV/FX结束拍编辑、4KSP齿轮导出、统一模式转换入口等全部改版；上传 GitHub `wildcanyon/LumaChartStudio-Client`。 | 
| `wildcanyon.0.1.47` | **SV/FX区间显示开关与横向避让、统一模式转换入口、4KSP导出归入齿轮导出**：快捷工具栏新增 `SV/FX 开/关`（仅4KSP）并同步VSM面板复选框；重叠SV/FX区间与徽标按横向列自动避让；删除标题栏与编辑器工具箱的RM/4KSP转换按钮；在谱面信息底部新增唯一“模式转换”面板（RM↔Key可逆、4KSP单向不可回滚）；4KSP导出合并进原版齿轮「导出」按钮（4KSP时自动导出4KSP MCZ），移除标题栏4KSP导出按钮。 | 
| `wildcanyon.0.1.46` | **SV区间滚出屏幕仍显示、VSM编辑结束拍、4KSP隐藏RM快捷工具**：SV/FX区间标记按区间与可视范围相交判断，起始徽标滚出屏幕时钉在视口边缘、区间条裁剪到视口内持续显示；`FourKspVsmEditor`（VSM 效果与脚本）的“时长（拍）”也改为“结束拍（拍到拍）”（234,1/2/234.5，内部换算duration），与SV面板一致；快捷工具栏的折线/左滑/右滑默认隐藏，仅当前谱面进入RM Free模式才显示，防4KSP误触转换。 | 
| `wildcanyon.0.1.45` | **SV/FX标识区间显示修复 & 4KSPSV结束拍**：单击SV标记后信息卡不再盖住区间条/徽标（改为先画信息卡后画标记），区间条加入点击命中，点击区间不再落到时间轴导致标记“消失”；FX标记也有结束拍区间条与 `FX 起始→结束` 文本；4KSPSV 面板把“时长”字段改为“结束拍”，按起始拍→结束拍直接输入/显示（支持234,1/2/234.5），内部换算 duration 写VSM；列表/详情/状态统一拍到拍。 | 
| `wildcanyon.0.1.44` | **4KSP时间单位改为拍到拍 & SV标识区间化**：新增 `VividBeatPoint`，OOB轨道起止与快捷装饰持续时间轴统一为直接拍数，`234,1/2`/`234.5` 等价（不再按标尺线1-based +1换算）；超界段JSON schema v5，旧v2-v4自动换算并转存拍数文本。时间轴右侧SV/Velocity标记由单点改为显示 `SV 起始→结束` 区间徽标、右侧竖向区间条与起止端线；SV变速列表/选中详情/信息卡同步显示 `起始→结束` 拍区间。 | 
| `wildcanyon.0.1.43` | **修复 Emoji/整段文字不可见与 GIF 暂停不动**：自动模式对 Emoji 与多字素字符串改用彩色文本绘制（轮廓字体/混合脚本回退），解决几何为空或几何存在但绘制为空白的问题；新增 `TryCreateAnyTypeface` 放宽混合字符基字体选择；GIF 动画定时器在停止后当再次存在动画媒体时重新 Start，修复取消预览/暂停后 GIF 不再播放；彩色文本支持水平拉伸 | 
| `wildcanyon.0.1.42` | **Emoji/几何彩色模式、整段文字装饰、旋转、多媒体改染色层、背景横移、超界轨道升级、快捷装饰视距适配**：字符形式可选自动/几何/彩色，Emoji 以彩色文本绘制；自定义文字支持任意 Unicode 字素或整段作为一个装饰；旋转数值与 Ctrl+Shift+Alt+滚轮（±5°）；VividType40 不再视为背景装饰，改走染色 Note 图层；修复 BgFreeBounds 背景/多媒体选中后横向拖动无效；超界轨道位置扩至左右各10标准轨、增加槽位/宽度（1/4–1 标准轨），删除拉伸/缩短按钮，最多40/40/16=96个1/4轨；快捷鬼影应用与落点一致的视距透视变换 | 
| `wildcanyon.0.1.41` | **选择工具修复、Emoji显示、表格式选择器、多媒体装饰**：切换/再次点击选择工具会取消快捷装饰鬼影预览，恢复 Note 选择；Emoji 字形几何为空时回退 `DrawText` 并用 cmap 覆盖检查选择 Segoe UI Emoji/Symbol；类型/类别/预设由下拉框改为按钮表格，多语言将平假名/片假名/藏文/韩文/俄文/注音整合为分节表格，Emoji/特殊符号独立表格；快捷装饰新增「多媒体」，可导入 PNG/JPG/BMP/WebP/GIF/TIFF/ICO，base64 内嵌保存，GIF 多帧播放；支持缩放/宽高（含持续时间轴）/透明度、染色开关与0–100%浓度；`VividType=40`、`VividMediaData/Name/Tint/TintStrength` 保存往返 | 
| `wildcanyon.0.1.40` | **修复打开卡死/闪退（自定义字体缺失崩溃）**：根因是谱面字符引用的导入字体文件被移除/不可解析时，Avalonia `FormattedText.BuildGeometry` 在渲染线程抛出 `InvalidOperationException: Could not create glyphTypeface. Font family: Consolas (key: fonts:Imported...)`，未被捕获导致进程终止。新增字体可用性预检与多级回退（显式字体→Normal 字重回退→按字符类型的 CJK/系统字体→默认字体），几何构建加异常保护；字体预览对未安装/失效字体改用安全默认字体；打开含失效自定义字体引用的谱面稳定回退显示，不再卡死/闪退 | 
| `wildcanyon.0.1.39` | **字体预览/自定义字体导入/多文字支持**：字体下拉旁新增实时多语言预览（`Aa 汉字 かな 한 Я ཀ ㄅ ★ 😀 🎵`）和真实字符覆盖率标签；选择字体后自动从默认形状切到大写字母预设，鬼影立即体现字体变化；修正字体显式传给字符/字符形状渲染（`CreateVividGlyphText`/`BuildVividGlyphFit`）；支持导入 `.ttf/.otf` 自定义字体（路径框直导或文件选择器），复制到 `%APPDATA%/LumaChart Studio/CustomFonts`，以哈希 URI 注册并在重启后自动加载，谱面保存 `fonts:Imported...#Family` 字体引用；新增多语言/Emoji 快捷字符类别；覆盖率实测拉丁/汉字/假名/韩语/俄语/藏文/注音/Emoji/符号 | 
| `wildcanyon.0.1.38` | **快捷装饰：字符形状遮蔽/染色、字体选择器、持续时间轴与宽度有序修改**：遮蔽/染色可用基本五形状或类别中的字符（字母/数字/符号/假名/汉字/自定义文字）作为形状，字符几何按落点框拟合，遮蔽为字符镂空并显示曲绘、染色为字符填色；取消平直模式，改为字体下拉（自动+枚举本机系统字体+免费网络字体候选，标注拉丁/汉字/假名覆盖与未安装状态）；字号/整体接受小数，持续时间轴起点→终点支持 24,1/2/24.5 与 25,1/4/25.25 并取区间差作为高度；宽度增加有序修改（0.25 轨步进，0.25–4 轨共16档）；字符字体保存到 `luma_vivid_glyph_font` | 
| `wildcanyon.0.1.37` | **便捷装饰尺寸/透明度/字体/汉字增强**：遮蔽/染色改用显式形状按钮（方形/左上/左下/右上/右下），不再依赖被类别下拉覆盖的形状预设；Ctrl+滚轮=整体缩放、Ctrl+Shift+滚轮=仅高度、Ctrl+Alt+滚轮=仅宽度，缩放范围 0.05–16x，字符不再被半格槽限制；快捷面板增加 9 色预设、自定义颜色、透明度预设/数值、整体缩放/宽度(轨)/高度(拍号起止，支持 24,1/2 或 24.5)/透明度输入；染色渲染与 Normalize 保留透明度，背景允许任意 5–100%；平直模式改为仅切换字符字体（Latin Impact、假名 MS Gothic、汉字 SimHei）；新增汉字/假名输入转快捷字符预设，支持简繁日字符 | 
| `wildcanyon.0.1.36` | **修复便捷放置装饰的交互与分类**：鬼影纵向恢复跟随鼠标，单击时按当前分度吸附并贴住最近小节/节拍线；快捷面板新增颜色预设与自定义颜色（背景装饰/染色取色）；类型切换同步主画笔，遮蔽/染色显示形状按钮且可选取形状；Ctrl+滚轮缩放修复（有序字符缩小基准并保留缩放余量、任意遮罩宽度改为连续数值、选项变化实时刷新鬼影）；任意放置/平直模式在预览中切换即刻生效；快捷装饰移入「轨道类 → 便捷装饰」并新增子标签「便捷装饰 / 超界 / 音弧实验」 | 
| `wildcanyon.0.1.35` | **便捷放置装饰增强**：鬼影与成品底部贴住当前判定线（字形按墨迹几何对齐）；新增装饰类型（背景装饰/遮蔽/染色）、有序放置（默认，4轨每轨1/2共8个半轨槽，不可超界）、任意放置（横向自由、可无条件超出轨道，纵向仍贴判定线）、平直模式（背景装饰去曲线并梯形收口、字形改用棱角字体，`VividGlyphStraight`/`luma_vivid_glyph_straight` 持久化）；新增平假名/片假名各46个预设；任意放置的遮蔽/染色用 `BgFreeBounds` + `BgStartX/BgStartWidth` 持久化自由位置；MC 序列化补齐自由装饰的 `luma_bg_*` 字段 | 
| `wildcanyon.0.1.34` | **选择判定收紧 + 镜像修复 + 隐藏小节刻度线 + 便捷放置装饰**：选择命中带改为可见 Note 半高 +1px（RM 头/面身判定同步收紧），避免放置误触；镜像翻转 Flick 左右与遮蔽/染色三角方向（左上↔右上、左下↔右下），16 轨自定义宽度按 1/4 槽位整体镜像到另一侧；设置中新增「隐藏小节刻度线」开关，隐藏轨道左侧刻度底板/竖线/小节数字；Vivid 面板新增「便捷放置装饰」，含遮蔽/染色/背景装饰以及 A–Z、a–z、0–9、特殊符号预设，选择后点「预览放置」进入鬼影预览，鼠标移动、Ctrl+滚轮缩放、左键单击放置、右键/Esc 退出；字符装饰存为背景装饰 Note（`luma_vivid_glyph`/`luma_vivid_glyph_scale`），可保存往返且不参与可玩判定/导出 | 
| `wildcanyon.0.1.33` | **遮蔽 Note 改为轨道镂空**：遮蔽不再用纯色黑块覆盖，而是擦除轨道表面/轨道线/节拍线/波形/染色后，按同一背景图位置裁剪显示被遮住的曲绘；形状向外扩展约 0.8px，隐藏轨道边界、超界/相邻遮蔽之间的接缝线；无曲绘时仍显示编辑器底色 | 
| `wildcanyon.0.1.32` | **4KSP 复制粘贴同时支持 SV 与 Note**：修复选中 VSM 标记后 Ctrl+C/Ctrl+V 只处理 SV、忽略 Note 的提前返回；复制时同时收集 Note/Effect 与所选 VSM 标记 mod，粘贴时同时粘贴两者并汇总状态；每次复制替换/清空 VSM 剪贴板，Note-only 复制不会带出旧 SV，SV-only 复制不会带出旧 Note；新增 VSM 复制/粘贴计数供状态显示 | 
| `wildcanyon.0.1.31` | **16 轨宽度修复 + 四角三角形 + 遮蔽/染色放置对齐 + Key 音对齐背景装饰**：16 轨放置宽度改为 1–16 数字下拉选择，修复宽度无效（不再依赖隐藏的横向拉伸开关）；16 轨放置关闭后已放置的 16 轨 Note 仍按自身子列/宽度渲染与命中；遮蔽/染色主轨横向错位修复（16 轨关闭时从轨道边界开始、开启时从点击的 1/4 子列开始，预览与提交同一范围）；斜切形状改为「左上/左下/右上/右下」四个半格三角形并同时支持遮蔽和染色，移除整格切角方案，按钮保持当前 kind；遮蔽/染色也支持 16 轨任意宽度放置；Key 音开关改为与背景装饰一致：控制遮蔽/染色自身在起点（长条终点）是否播放 Key 音，全局应用到所有遮蔽/染色，不再静音覆盖的可玩 Note | 
| `wildcanyon.0.1.30` | **遮蔽/染色贴合、斜切形补全、Key 音开关、自定义 1/4 轨宽度、拖动预览、16 轨宽度方案与 4KSP 面板重排**：遮蔽/染色改用网格节拍坐标渲染，消除与节拍线缝隙；斜切A/B改为整格并切去对角 45° 三角形，删除 1/4 四角形；新增「关闭覆盖 Note 的 Key 音」开关（编辑器 Key 音、试听自动播放、即时命中音一致生效，装饰不再作为可玩 Note）；新增遮蔽/染色自定义宽度（1/4 轨起，1–16 个 1/4 轨单位，无需选中）；16 轨宽度改为「预设 + 自定义」方案，选 >1/4 轨自动开拉伸；拖动遮蔽/染色加入实时预览并移到 OOB/轨道外仍可见；4KSP 音符窗口去掉 Viewbox 缩放，固定版式 + 内部滚动，修复拉伸与文字遮挡 | 
| `wildcanyon.0.1.29` | **轨道遮蔽/染色修复 + 收藏夹外置大菜单 + OOB 保存/复制粘贴重做 + 16 轨宽度放置 + 宽体命中修复**：修复遮蔽形状被 Normalize 重置为方形；遮蔽/染色支持主轨任意 K 与任意超界轨道单击整格/拖动长条，叠放在已有 Note 上，显式形状按钮；超界轨道整体染色层级修正；曲库首页改为「谱库工程 + 顶部大收藏夹卡片」，收藏夹页使用与曲库相同的带图工程大卡片并保持 `<收藏夹>/<分类>/<工程>` 层级；修复 ChartNote.Clone 丢失 OverflowColumn 导致 OOB Note 保存重开回主轨；超界轨道复制改为复制整条轨道（含音符/遮蔽/染色），「轨道粘贴」按当前红线、相同侧向与轨道位置粘贴；16 轨宽度输入即成为当前放置宽度（无需选中），新放置自动应用并保留「应用到选中」；宽体/子轨拉伸 Note 用同一渲染水平范围做点击、框选与拖动命中 | 
| `wildcanyon.0.1.28` | **遮蔽/染色轨道 Note + 收藏夹分层菜单 + OOB 持久化/粘贴修复 + 16 轨放置宽度**：新增轨道遮蔽/染色 Note（方形、两方向45°、四方向四角三角形，主轨与超界轨均可）；超界轨整体染色；曲库顶部区分「未分类工程 / 收藏夹」；修复超界 Note 保存后掉回主轨；OOB 轨道复制后在当前红线位置粘贴；子轨宽度作为当前放置宽度；修复宽体 Note 任意部位点选 |
| `wildcanyon.0.1.27` | **收藏夹目录化 + 移动修复 + OOB 增强 + 16 轨拉伸**：收藏夹统一放在 `收藏夹/<名称>/` 下并作为工程父目录；修复加入收藏夹无反馈；超界段支持小数 `24.5`（=`24,1/2`）、复制、粘贴、拉伸×2、缩短/2；16 轨模式新增任意 Note 横向跨子轨拉伸开关与 1-16 子轨宽度应用 |
| `wildcanyon.0.1.26` | **收藏夹可见化 + MCZ 类型检测 + 4KSP 实验 16 轨**：新建收藏夹即使为空也显示，谱面/工程右键均可加入；导入 MCZ 前检测 4KSP / mode7 RM Free / mode7 其他 / Malody Key / osu 并在结果页显示；4KSP 轨道面板新增实验 16 轨（每轨 1/4 槽）放置，仅限 Luma 预览/自动游玩且禁止导出 |
| `wildcanyon.0.1.25` | **谱面文件夹管理 + MalodyV 插件下载页 + Bumper 顶层补全**：主页可新建/重命名/删除文件夹，右键谱面可移动到文件夹或新建文件夹并移动；将“播放背景视频”插件页并入统一的「MalodyV 插件」下载/状态检测页；插件修复长条/池复用导致的右 Bumper 残留遮挡 |
| `wildcanyon.0.1.24` | **MalodyV Bumper 顶层修复**：同时间戳行序不足以改变 MalodyV 编辑器/游戏的长条层级，改为在 MalodyV 插件中按 SpriteRenderer 尺寸识别 2 轨 Bumper 头并把其抬到长条 body 之上（同时覆盖游戏与编辑器场景）；保留 0.1.23 的导出排序 |
| `wildcanyon.0.1.23` | **MalodyV 4KSP 导出层级适配**：同时间戳改按 Bumper（type 1/7/8）→ 单键 → 长条（type 2）顺序写出，修正 MalodyV 中长条头盖住 Bumper 的问题，让 Bumper 始终显示在长条之上；测试 51 项 |
| `wildcanyon.0.1.22` | **视距改为视角升高+拉远透视 + 编辑器内 SV/VSM 补全**：视距正值按透视曲线压缩远端拍距，轨道/轨道线/虚影轨向上方收窄成梯形，远端 Note 等比缩小（旧版整体缩放仍可勾选保留）；编辑器内 SV/VSM 新增原生 HS 音符流速（轨道流速×音符hs）、sign 小节线密度、showbar 显示/隐藏、VSM `beat` 水平抖动、Note 透明度/旋转/YOffset/Wave、VSM 着色器叠加（wflash/red/gray/对比度/饱和度/色相/暗角/噪点/glitch 等）；测试 51 项 |
| `wildcanyon.0.1.21` | **视距远近景 + 编辑器内 SV/VSM 预览**：视距默认改为远近景（正值离远看：纵向拍距变密、Note 略小，轨道宽度不缩；负值靠近看），旧版整体缩放保留为可选勾选（`viewDistanceMode=scale` 持久化）；新增「编辑器内实现 SV 及 VSM 效果」选项（4KSP 轨道类面板 + 编辑器设置，保存到 `editor-scroll-effects.json`），开启后原生 timing Scroll/Jump 与 4KSP VSM scrollspeed/velocity 按滚动坐标在编辑页生效（`EditorScrollPreviewMap`，与播放测试一致，含指针反向映射）；测试 51 项 |
| `wildcanyon.0.1.20` | **超界方向/线号修复**：横线只画在常规轨和用户超界段内（超界轨道内=轨道框+小节线，轨道外不画任何东西）；线号改回与时间轴标尺 1:1（输入 5→7 = 内部拍 4→6，修复变成 17–25）；1–8 改为轨道**位置**（第1轨最靠近主轨，第8轨最远，单段只画该位置一条）；超界背景新增手动输入中心X/宽度、恢复放置点，修复恢复原始跑到主轨中间；新增选中 Note 整体宽度批量修改（1–4轨）；测试 49 项 |
| `wildcanyon.0.1.19` | **超界与视频修复**：小节/拍线横跨整个工作区（含虚影列，未配置区域不再出现默认超界框）；取消全轨道默认超界段，改为按用户输入的小节线 `32,1/4` 添加（精确保存 `startPoint/endPoint`，无默认添加，旧 0..32 自动段迁移清除）；超界背景装饰保留自定义形状/宽度并可改中心与宽度（中心滑块范围随超界列扩展）；视频「插件/帮助」对话框 + 随包附带 `LumaVideoSync` 插件与安装说明；插件日志路径初始化修复；测试 49 项 |
| `wildcanyon.0.1.18` | **视频同步收紧**：容差150→40ms、冷却0.5→0.3s，继续用 ChartPlayer.IsPlaying/音频 OR + sync-debug.log；**网格小节线仅画在常规轨道**，超界列不再出现无段区域小节线；**超界多段编辑器**界面加宽控件（左侧/右侧84、列100、起拍/止拍76）、回车/失焦提交并显示0基拍位说明；**超界背景装饰**渲染强制固定虚影列 X、忽略节点X偏差，保持竖直；**组合音效**已在前版写入各创建路径；测试46项 |
| `wildcanyon.0.1.17` | **Malody 视频偏移进一步修复**：插件改用 `ChartPlayer.IsPlaying`（szd）或音频 IsPlaying 作为播放判定，并修复 Length 缺失时毫秒→秒误判、150ms 容差+0.5s seek 冷却；写入 `BepInEx/plugins/LumaVideoSync/sync-debug.log` 记录实际音频/视频时间用于定位；**组合音效放置后退化**：新建音弧/FX/续画段现在赋值 `SdvxEffectMask`；**UI 移动端优化**：调色板加宽至360、触控按钮最小32/36高、圆角与间距增大；**多条超界轨道段**：`VividOobTrack`（左/右、1–8列、起止拍）列表，可添加/删除/编辑，按段渲染/遮罩/放置/隐藏，段范围外不显示；**超界背景装饰折线修复**：超界列强制 BgFreeBounds、节点拖放列按 KeyCount/OverflowColumn；测试 46 项 |
| `wildcanyon.0.1.16` | **视频同步插件修复时间单位误判/频繁 seek 导致卡住**（默认毫秒，Length 缺失不切秒；0.15s 容差 + 0.5s seek 冷却；仅在播放时同步）；**标签页重构**：标准note（六类标准预设）/其他note（含标准note）/轨道类（SDVX/Arc/天键+超界/1-20K/视距）；**音效改为单一多选叠加面板**（点击即切换 bit，取消主/附加替换，选中态高亮明确）；**超界轨道**每边最多8列、仅配置拍范围显示并隐藏范围外超界音符/列线、超界音符可多键不参与常规重叠、新增视距 -200%..+200% 滑块；**1-20K**：音弧/Arc 槽位改为 2×KeyCount 半轨槽、宽度/命中按 KeyCount、大音符左右半区自适应；背景装饰超界可渲染；测试 46 项 |
| `wildcanyon.0.1.15` | **视频同步插件不再暂停视频**（仅在音频就绪且播放时 seek/Play，修复 MalodyV 背景视频消失；识别最新插件 0.1.15）；**Arc/SDVX/天键面板增加自定义色号与色彩环**（任意颜色）；**Freeze 骤停保持 180ms 淡出**；**特殊音效可组合**（`luma_sdvx_effects` 掩码/界面「叠加效果」/运行时多 span 叠加）；**Arc 曲线按段落独立**（续画段采用当前选中曲线，不选中不改已有段）；**4KSP 实验功能**：任意音符超界放置（虚影轨道左/右列数+可见拍范围，独立保存 `luma_oob_col`，可放置/渲染/移动/删除）、1-20K 适配（1-20 轨实时切换与 bumper 奇中紫/左蓝右红、偶中分左蓝右红；自染色优先）；测试 46 项 |
| `wildcanyon.0.1.14` | **MalodyV 视频统一到实际音频时钟**：新增 BepInEx 插件 `LumaVideoSync`（`BepInEx/plugins/LumaVideoSync`），发现 Luma 导出的对齐视频（`luma_aligned_video*.mp4` 或 `video_*.mp4`）后，在播放场景按 `ChartPlayer` 的真实音频 `bso.Time` 逐帧驱动 `VideoPlayer.time`，加载/暂停/恢复/重试/跳转都以音频为准，解决 Malody SkinRuntimeVideo 在皮肤 Setup 时提前 Play、独立时钟不 seek 导致的错位；**骤停 Freeze** 改为 180ms 快速淡出至静音、结束后 120ms 恢复，不再瞬间置零；**新增 Arc 音弧（VividType 22）**：与 SDVX 音弧同交互/面板，新增 B/S/SO/SI/SOSO/SISI/SISO/SOSI 8 种曲线渲染与持久化 `luma_sdvx_curve`，命中按曲线采样；**新增天键（VividType 23）**：任意 X 放置/拖动/悬停预览/渲染，只有同拍同 X 同宽才判完全重叠，不参与普通重叠检测；测试 46 项 |
| `wildcanyon.0.1.13` | **修复完整包导出/导入 MalodyV 后仍从视频头播放**（播放皮肤三件套 `info.asm`/`info.json`/`luma_aligned_video.mp4` 在完整包与倍速包归一化时固定名覆盖，不再生成 `info_3.asm` + `luma_aligned_video_2.mp4` 且 skin 内部仍指旧视频；`VideoAlignmentService.CanonicalPlaybackAssetName` 由工作区与导出共用）；**SDVX 音弧暂停时鬼影/续画预览实时刷新**（暂停时鼠标移动也会 InvalidateVisual、离开立即清除、按下即显示拖放/移动预览）；已修复当前 Epistrofi 谱面目录为 `info.asm` + 规范化对齐视频，并新增完整包回归测试（45 项通过） |
| `wildcanyon.0.1.12` | **视频对轴预览不再快进**（ffmpeg 试播流加 `-re` 限速，调整偏移时立刻按新目标重开流）；**修复保存/打开谱面时 `info.asm` 被重命名为 `info_2.asm` 导致 MalodyV 仍加载旧 `info.asm`/原视频**（`info.asm`、`info.json`、`luma_aligned_video.mp4` 固定名覆盖并治愈旧后缀，`info.json` 纳入本地化）；**SDVX 音弧改为 RM 折线式点击续画**（单击定起点、逐次点击追加折线、双击/Enter 完成、右键撤回、Esc 取消；单击已有弧从尾续画；保留按下拖动直弧）；未开「任意位置放置」时音弧横向拖动按 8 个半轨槽步进并对齐，不再任意移动；选择工具下不再绘制 SDVX 放置/续画鬼影；测试 44 项 |
| `wildcanyon.0.1.11` | **MalodyV 视频对齐真正落地**：导出（单谱 / 倍速包 / 完整包）时自动烘焙 `luma_aligned_video.mp4` 并把 `info.asm`+`info.json` 写入谱面目录，谱面 meta 自动指向 info.asm / 对齐视频，`info.json` 纳入引用复制（修复上版导出不带 info.json、不重新对齐、MalodyV 仍从 0ms 播放）；**视频对轴窗口**：不再按 DPI 放大超出屏幕（960×700，内容滚动；预览 210 高、两列控件、底部按钮固定），换用 **ffmpeg 预览引擎**（暂停按需单帧 `-ss` 快跳；试播低帧率 480×270 rawvideo 流，单进程顺序读帧），移除慢的 MediaFoundation 逐帧解码；**SDVX**：放置只允许「单键」工具+音弧/大音符画笔（Select 工具用于选中/移动弧）；无缝模式学习 RM 折线「续画」：点击已有音弧续画，逐次点击添加无缝连接段（同拍横向/更晚拍纵向），点击其它音弧起点直接接入，双击/Enter 完成、右键撤回、Esc 取消；新弧头/尾在无缝开启时可自动吸附并连接已有弧尾/弧头；连续弧仍合并圆角单束；**修复放置后特别淡**（此前对开放路径用填充+细白描边，现改为彩色粗描边发光/主体/白芯）；选中工具拖动弧：左右整体移 X，上下整体移拍并按拍网格 Snapping；超界音弧在轨道外右键/擦除也能命中删除（lane==NoColumn 时仍走弧距离命中）；音弧/续画悬停 ghost 预览在暂停时也能显示（PointerEntered/Press 更新悬停点）；**音效强度** 50/100/150/200% 可选（`luma_sdvx_strength`，按音符保存并实时作用于增益/滤波深度/Freeze/Stutter）；测试 42 项 |
| `wildcanyon.0.1.10` | **视频对轴**：偏移通过 ffmpeg 烘焙到 `luma_aligned_video.mp4`（trim/pad，info.asm 引用它）使 MalodyV 与谱面真正对齐；新增可拖动“视频轴+拍网格”对轴条；视频解码缓冲复用/单次拷贝/预览缩至 480/限频，播放更顺。**SDVX**：横拖保持同一拍（按按下 Y 判定）、空白区任意工具直接放置、点击空白取消选中、重复同色覆盖检查；无缝连接仅从音弧终点开始并**原地延长该弧**；连续无缝弧合并为一条圆角连接光束（端点仅外侧）；音弧整体左右/上下拖动（带 ghost 预览）、右键任意处/超界弧可选中删除（实际指针 X 命中）；全音符播放预览/悬停预览修复；实时音效扩展：新增 13 卡顿 Stutter（循环当前片段）、14 骤停 Freeze（淡出静音）、15 激光随位置扫描；8/9/12/15 随音弧进度连续变化，Slam 仅起点 280ms；镜像音弧反射 X、粘贴按 X/颜色/横向弧去重不误删；Key 音大音符/音弧在自动试听与编辑器按各自开关生效（音弧只起点发声）。**界面**：默认不透明度 50%、方角、隐藏大音符宽度等已在上版基础上继续；全部下拉框仍由 LumaComboBox 修复。测试 41 项 |

## wildcanyon.0.2.10 功能 / 修复

- **修复 RM 折线 Key 音开关（开头 / 折线节点 / 尾部）切换后不能立即生效**：
  - 根因：0.2.9 把三开关做成全局（`RmSlideKeysoundPreferences`，cues 计算 `GetSlideKeysoundSteps` 实时读取），但编辑器 Key 音回放计划 `WindowsKeySoundPlaybackCoordinator` 是构造时拍下的不可变快照（`events`），由 `WindowsKeySoundPlaybackRuntime` 只在文档变化 / 隐藏组变化 / Key 音设置变化时经 `ScheduleKeySoundPlanRebuild()` 重建；切换折线 Key 音开关走 `SetRmSlideKeysoundDefault`，只更新了偏好与持久化，没有触发计划重建 → 旧快照里还是旧 cues，要退出（重开或其它触发重建）才生效。
  - 修复：`MainWindow.SetRmSlideKeysoundDefault` 在更新 `RmSlideKeysoundPreferences` 并 `ApplyGlobalDisplaySettings(save:true)` 之后调用 `ScheduleKeySoundPlanRebuild()`（与 `ApplyKeySoundSettings` 同一路径：`keySoundPlanRebuildPending = true` + `keySoundRuntime.InvalidatePlayback()` + 50ms 防抖 → `RequestKeySoundPlanNow()` 用当前谱面与偏好重新生成计划并重排当前播放）。设置页复选框与检查器里选中折线时的同名开关都走这里。
  - 试玩 AutoPlay：`PlaytestWindow.ScheduleAutoPlaySounds` 每次调度前对比 `autoSlideCueSignature = (Head, Node, Tail)`，全局开关一变就 `RebuildAutoSlideCues()`（折线节点 / 尾部 cues 即时重建；开头音每拍读全局），播放中途切换也立即生效。
  - 录制混音（`RecordingAudioMixer`）与 MalodyV 导出（`MalodyMcSerializer`）本就是调用时实时读取，无需改动。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.10`，Android `versionCode 13059 / wildcanyon.0.2.10`。
- 验证：RmFree.Specs **87 passed / 0 failed**；桌面 Release 0 警告 0 错误；Android arm64 Release 0 警告 0 错误；UIA 冒烟（设置页切换开关后编辑器回放计划立即重建、无异常）。

## wildcanyon.0.2.9 功能 / 修复

- **RM 折线 Key 音开关改为全局有效**：
  - 新增 `LumaChart.Core.RmSlideKeysoundPreferences`（`Head / Node / Tail`，默认全开），由 设置 → 编辑器设置 → 吸附与视图 的三个复选框（`Settings.RmSlideKeysound.Head/Middle/Tail`）与检查器里选中折线时的同名开关共同读写，持久化在 `editor-display-settings.json`。
  - `RmFreeEditingService.GetSlideKeysoundSteps` 改为读取全局开关（不再读取单条 Note 的旧 `RmKeysoundHead/Middle/Tail` 标记）：开头=滑条头拍、折线节点=每个中间折点拍、尾部=最后折点（终点）拍，同拍合并一声。因此切换开关立刻作用于**所有** RM 折线（包括之前已放置的旧折线），不限新放置的折线。
  - `WindowsKeySoundPlaybackCoordinator`（编辑器回放）与 `RecordingAudioMixer`（录制混音）继续走 `GetSlideKeysoundSteps` → 自动全局生效。
  - `PlaytestWindow.ScheduleAutoPlaySounds`（试玩 AutoPlay）新增：折线开头音服从全局 `Head`；按 `session.TimingMap` 预先收集所有 RM 折线的 折线节点/尾部 cues（`RebuildAutoSlideCues`，随 `ResetAutoSoundCursor` 重建）并按全局开关播放。
  - `MalodyMcSerializer` 写 RM 折线时 `ksh/ksm/kst` 一律按全局开关输出（开=省略、关=0），旧谱面的陈旧 per-note 标记不会再让已关闭的声音在导出里复活。
  - 检查器「折线 Key 音」三开关与设置页三个复选框状态同源：任一处置切换，另一处同步刷新，状态文本改为「RM 折线 Key 音（全局）：… · 对所有 RM 折线生效（含已放置的折线）」；设置页行标题改为「RM 折线 Key 音（全局，可多选）」。
  - 新放置折线仍按当前全局开关写入 note 的 `RmKeysound*`（与 `luma_rm` 备份保持兼容），但回放与导出已不以它为准。
- **修复：未选中折线时右键把最后放置的折线按部分删除**：
  - 根因：`TimelineSurface.TryPopRmSlidePointAt` 在没有选中折线时会 `HitTestRmDisplayedNote` 命中鼠标下的折线、**自动选中它**，然后 `DeleteSelectedRmWaypoint()` 删掉它的最后一个折点（或整条删除）。
  - 现在：只有 `session.Selection.Count == 1` 且该选中项是带折点的 RM 折线、并且右键位置命中这条**选中的**折线时才撤回最后一个折点/删除整条折线；未选中或右键落在未选中的折线上时不做任何事（不自动选中、不删除、不改选区）。草稿阶段的右键撤回上一折点（`PopRmSlideDraftPoint`）不变。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.9`，Android `versionCode 13058 / wildcanyon.0.2.9`。
- 验证：RmFree.Specs **87 passed / 0 failed**（Key 音用例改写为全局语义：旧 per-note 标记全关仍按全局发声、三种全局组合、竖直直滑条/单点折线、导出 ksh/ksm/kst 跟随全局且旧标记不会复活）；桌面 Release 0 警告 0 错误；Android arm64 Release（同上）；UIA 冒烟：设置页三开关状态文本显示「（全局）…对所有 RM 折线生效（含已放置的折线）」；放置折线（677 Note）→ Select 工具点空白取消选中（「已选择 0 个 Note」）→ 切回折线工具在未选中的折线上右键：状态不变、未出现删除提示，Ctrl+S 后折线仍在（seg 完整）；保存的折线仍带按全局开关写入的 ksh/ksm/kst。

## wildcanyon.0.2.8 功能 / 修复

- **修复 RM 折线 Key 音开关不生效**：
  - 根因：`GetSlideKeysoundSteps` / `WindowsKeySoundPlaybackCoordinator` 旧实现只在「横向步」上应用 ksh/ksm/kst；大多数折线以竖直段开头/收尾，于是开关（尤其 开头 / 尾部）按了也听不出变化，竖直直滑条更是完全没有事件。
  - 新语义：`RmSlideKeysoundPart` 改为 `Head / Node / Tail`；`GetSlideKeysoundSteps` 返回：开头（`RmKeysoundHead`）→ 滑条头拍 `note.Beat`；折线节点（`RmKeysoundMiddle`）→ 每个中间折点拍（最后一个折点之前的所有折点；头拍上的节点归开头）；尾部（`RmKeysoundTail`）→ 最后一个折点（终点）拍。同拍只响一声（开头优先，其次节点，最后尾部；单点横向折线头拍=尾拍时只响一声）。
  - `WindowsKeySoundPlaybackCoordinator` 直接按上述 cues 排程（尾部 cue 仍标记为长条尾音 `IsLongNoteEnd`），去掉旧的「base head / LN-end 无视开关」兜底分支；`RecordingAudioMixer` 同样按三开关（含折线节点）混音。
  - 规格用例重写：竖直直滑条 = 开头@头拍 + 尾部@尾拍（关掉即静音）；楼梯折线含中间节点，验证 开头 / 节点 / 尾部 各开关独立生效。
- **修复细线外观与节拍线的小缝隙**：
  - 根因：折线绘制/命中用 `NoteYAtBeat`（含 Note 对齐锚点偏移——`贴在线上` 上移半个 Note 高、`格内靠下` 上移半个 Note 高 + 3px）；粗色带时被大色带遮住，细线 / 小方块时锚点上移量就露成和拍线之间的缝隙。
  - 新增 `TimelineSurface.RmSlideYAtBeat`：细线外观开启时把锚点偏移扣掉，折线直接画在拍线本身（`DrawRmSlidePath`、`BuildRmSlideGeometry`、`DrawRmSlideWaypointHandles`、`TrySelectRmWaypoint`、`HitTestRmDisplayedNote`（折线部分）、`DrawRmNote` 的折线分支全部使用，命中与绘制一致）；Tap / Flick 仍按锚点位置。默认造型（细线关闭）保持原样。
- **RM 折线分组颜色：自定义色号**：
  - 设置页「折线分组颜色」一行新增色号输入框（`Settings.RmSlideGroupColor.Custom`，占位 `#RRGGBB`）与「自定义色号」按钮（`Settings.RmSlideGroupColor.Apply`，输入框回车也可应用）；`RmFreeRules.TryNormalizeSlideColor` 接受 `#RRGGBB` / `RRGGBB` / `#RGB` 简写 / `#AARRGGBB`（忽略透明度）/ `0xRRGGBB`，非法输入提示并不生效。
  - 颜色写入 `meta._luma_rm_slide_color`（只有默认蓝省略；红与任意自定义色显式写入，读回时 `NormalizeSlideColor` 规范化），仍保存在折线 `luma_rm_color` 上；颜色依旧只在放下滑条头那一刻锁定进草稿，改色只影响之后开始的新折线。蓝/红按钮在自定义色激活时都不高亮，「自定义色号」按钮高亮。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.8`，Android `versionCode 13057 / wildcanyon.0.2.8`。
- 验证：RmFree.Specs **87 passed / 0 failed**（重写 Key 音用例为新部位语义；0.2.7 用例追加自定义色号解析/规范化/往返断言）；桌面 Release 0 警告 0 错误；Android arm64 Release 0 警告 0 错误；UIA 冒烟：开启细线 + 关闭节点音 + 分组自定义色 `#7cffb2` + 加入分组后放置，状态「已创建 RM 折线滑条 · 1 个折点（Key 音 头尾；自定义分组色 #7CFFB2）」，保存文件 `meta._luma_rm_slide_group=1 / _luma_rm_slide_color=#7CFFB2 / _luma_rm_slide_group_add=1`，新折线 `luma_rm_color=#7CFFB2`、`ksm:0`；截图确认细线落在拍线上、自定义色渲染正确。

## wildcanyon.0.2.7 功能 / 修复

- **RM 折线可选 Key 音播放开关（开头、折线节点、尾部，可多选）**：
  - 新增全局放置选项（设置 → 编辑器设置 → 吸附与视图 → 「RM 折线 Key 音（放置，可多选）」）：`开头`、`折线节点`、`尾部` 三个独立复选框，任意多选组合（默认全开）；持久化到 `editor-display-settings.json`（`rmKeysoundHead/Middle/Tail`）。
  - 新建折线时写入该折线的 `RmKeysoundHead/RmKeysoundMiddle/RmKeysoundTail`（MC 字段 `ksh/ksm/kst`，开启时省略 = 默认 1）；选中一条折线时检查器「折线 Key 音」三个同名开关显示该折线实际状态并可逐条修改。
  - `RmFreeEditingService.CreateRmSlide/PlaceRmSlide` 新增 keysound 参数；编辑器 Key 音回放与录制混音继续按这三个开关决定横向步的发声（行为不变）。
  - 状态文本：`已创建 RM 折线滑条 · N 个折点（Key 音 头节/…；默认绿色/蓝色分组/红色分组）`。
- **RM 折线第二种外观「细线」**：
  - 设置 → 编辑器设置 → 吸附与视图 → 「RM 折线细线外观（更细、方形、更直观）」；全局显示设置（`rmSlideThinStyle`），默认关闭，现有造型（绿色宽色带、圆角）完整保留为默认。
  - 细线外观：线宽约为原色带 0.35 倍（≥2.6px）、方形端帽 + 斜接方角（`PenLineCap.Square` / `PenLineJoin.Miter`）、更小的方形滑条头与尾标记、小号方形节点手柄、方形比例的方向箭头；草稿与悬停预览同样使用；仅影响编辑器时间轴绘制，不影响导出数据与 MalodyV 显示。
- **RM 折线分组功能（按颜色放置 + 可选加入分组 Note）**：
  - 设置 → 编辑器设置 → 吸附与视图 → 「RM 折线分组：按颜色放置折线」（按谱面 `meta._luma_rm_slide_group`，仅 RM / 风味4K+RM 可用，可撤销）；开启后显示「折线分组颜色：蓝色（默认）/ 红色」（`_luma_rm_slide_color`，蓝=#4C8DFF，红=#FF5C5C）与「放置时同时加入当前分组（分组 Note）」（`_luma_rm_slide_group_add`）。
  - 颜色只在开始放置折线（放下滑条头）那一刻锁定进草稿（`rmSlideDraftColor`），之后直到折线结束都不改变：中途切换颜色/设置只影响之后开始的新折线；续画已有折线沿用其原色，不改色也不改分组。
  - 新折线写入 `UnknownData["luma_rm_color"]`（`ChartNote.RmSlideColor`），时间轴整条折线按该颜色绘制（色带、头/尾方块、方向箭头、节点手柄；不再叠加默认绿色头尾渐变）；关闭分组后新折线恢复默认绿色外观，已放置的颜色保留。
  - 勾选「加入当前分组」时新折线 `Group = 当前放置分组`（PlacementGroup），否则为 0（未分组）；RM 谱面序列化现在会读写 `group` 字段，分组徽标照常显示。
  - `MalodyMcSerializer`：读写 `_luma_rm_slide_group/_luma_rm_slide_color/_luma_rm_slide_group_add`；RM note 读写 `group`；`luma_rm_color` 随 UnknownData 往返。`ChartDocument.Normalize` 规范化折线颜色并清理非折线 RM Note 上的颜色键；`EditorSession.MetadataState` 纳入三个新元数据字段（切换可撤销 / 计入脏标记与联机局部撤销）；RM↔Key 转换把颜色收进 `luma_rm` 备份并在转回时恢复。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.7`，Android `versionCode 13056 / wildcanyon.0.2.7`。
- 验证：RmFree.Specs **87 passed / 0 failed**（新增 0.2.7 用例：Key 音开关独立多选、折线颜色/分组 Note 往返 MC、meta 开关/蓝色默认/红色显式写入、Normalize 颜色规范化与非折线清理、RM↔Key 颜色备份恢复、颜色规范助手）；桌面 Release 0 警告 0 错误；Android arm64 Release 0 警告 0 错误；UIA 冒烟（构建输出 exe）：设置页全部新控件出现并可切换，状态文本正确；开启红色分组 + 细线后放置折线得到「已创建 RM 折线滑条 · 1 个折点（Key 音 头节尾；红色分组）」，保存文件 `meta._luma_rm_slide_group=1`、`_luma_rm_slide_color=#FF5C5C`、`_luma_rm_slide_group_add=1`，新折线 `luma_rm_color=#FF5C5C`、`kst=0`（关闭尾部时）；截图确认红色折线与细线外观渲染正确。

## wildcanyon.0.2.6 功能 / 修复（摘要）

- **折线超界**（`meta._luma_rm_slide_oob`，X −256..511）：设置 → 编辑器设置 → 吸附与视图 的「折线超界」开关（RM / 风味4K+RM 谱面可用）；`RmFreeRules` 新增 `SlideOobMinX/MaxX`、`ClampSlideX`、`XForLaneExtended`、`TrySlideXForColumn`，`PlaceRmSlide` 增加 `headX`，`TryAppendOrthogonalStep` 增加 `allowSlideOutOfBounds`；时间轴落点/悬停/草稿/绘制、镜像、ProEditor 移动、校验、RM↔Key 备份与 MC 读写都保留超界坐标；关闭开关只阻止新的超界放置，不丢已保存的超界折线。
- **Ctrl+M 镜像选中**：快捷键目录新增 `Mirror`（默认 `Ctrl+M`，可改键），路由到 `MirrorVisibleSelection()`（与快捷面板镜像按钮同一实现、单次撤销）；镜像时 RM 折线按 `255 − X` 翻转（含超界 X）。
- **折线草稿 Ctrl+Z/Ctrl+Y**：`TimelineSurface.TryUndoRmSlideDraftStep/TryRedoRmSlideDraftStep` 与草稿快照栈；草稿阶段 Ctrl+Z 撤回上一草稿步骤（折点 / 同拍横向改尾 / 右键撤回的折点），无步骤时取消草稿；`MainWindow.ExecuteShortcutAsync` 在 Delete 折点处理旁接入。
- 版本：桌面 `1.3.0.0-wildcanyon.0.2.6`，Android `13055 / wildcanyon.0.2.6`；RmFree.Specs 86 passed。

## wildcanyon.0.2.5 功能 / 修复（摘要）

- **事件轨道实时化**：`VividEventEvaluator` 改为播放头实时状态：`IsNoteHidden/LaneSpeedFactor/ShakeAmplitudeAt/ShakeOffsetPx/EvaluateFrame`；note消失/note出现按红线越过事件点切换并持续（区间内强制、出现优先）；单轨变速点越过后持续、区间内生效；note抖动区间内随播放头摆动；时间轴 `DrawNotes` 与 `PlaytestSurface` 同步实时求值；`EventTracksPanel` 文案更新。版本桌面 `0.2.5` / Android 13054；RmFree.Specs 84 passed。

## wildcanyon.0.2.4 功能 / 修复（摘要）

- **Timing 页重构**：移除「风味4K」脚本页、`Flavor4KSvPanel`、`VividFlavorScript`、`FlavorScripts` 与时间轴脚本特效渲染；新增事件轨道模型 `VividEvents.cs`（`VividEventTrack`/`VividEvent`，最多 5 条，四类事件，点/区间）与 `EventTracksPanel`；时间轴事件轨道栏绘制、单击/拖动放置、点击选中/右键删除；`EditorSession` 纳入 Vivid 与视频/背景等元数据字段的编辑比较与撤销补丁。
- **联机**：`Session_Changed` 不再因他人/远端文档变更取消 RM 折线草稿（新建/续画）与 RM Flick 待放置；续画目标被远端删除时提示「原折线已不存在」。
- **RM 折线续画**：保存原始折点快照，提交以 `WaypointsEqual` 比较几何（同拍横向改尾不再被判「无改动」丢弃）。
- **SDVX 音弧曲线**：kind 20 支持 `S/SO/SI/SOSO/SISI/SISO/SOSI` 曲线（默认 B 仍直线渲染），绘制、命中、续画段与 `luma_sdvx_curve` MC 往返。
- 版本：桌面 `0.2.4` / Android 13053；RmFree.Specs 84 passed。

## wildcanyon.0.2.3 功能 / 修复

- **编辑器背景视频 / GIF（循环）**：新增 `EditorBackgroundDialog`（`Metadata.EditorBackground`），支持选择视频（MP4/WEBM/MOV/M4V/OGV）、GIF/WebP/静态图片并复制到谱面目录；`EditorBackgroundPlayer` 使用 Media Foundation 解码视频、`VividMediaCache` 解码 GIF 帧，默认循环播放；支持不透明度 0–100%、亮度 0–200%、染色颜色与百分比、循环/自动播放开关；`VideoAlignmentStrip` 可拖动媒体条设置偏移（ms，写入 `meta._luma_video_offset`）；`TimelineSurface.DrawChartBackground` 统一绘制媒体帧与静态图后备，遮蔽 Note 与字形遮蔽的镂空都会透出当前媒体帧。字段：`EditorBackgroundMediaFile/Opacity/Brightness/Tint/TintPercent/Loop/Playing`，序列化为 `meta._luma_editor_bg_*`。
- **Alt+Tab 录制范围与渲染**：Windows 低层键盘钩子 `WindowsAltTabRecordingHook` 仅在 LumaChart 为前台窗口时接管 Alt+Tab，并保留窗口 KeyDown 回退；顶栏新增 `Editor.RecordRange`「录制范围」按钮。`TimelineSurface` 进入范围选择后可在时间轴拖出起止拍（覆盖层显示起止拍与拍数），Enter 确认、Esc 取消；`RecordingRangeDialog` 选择 GIF/MP4/PNG 序列、FPS 与输出尺寸，`MainWindow.BeginRecordingRangeRenderAsync` 按范围逐帧渲染时间轴并通过 `tools/ffmpeg.exe` 编码 GIF/MP4（缺失时回退 PNG 序列）。
- **4KSP(MAV) 与 风味4K 拆分**：`VividChartVariant`（`mav` / `flavor4k`），持久化为 `_luma_vivid.mode`。4KSP 模式仅保留官方兼容音符与 4 键，颜色工具/背景编辑仍可用，但音符面板隐藏背景/遮蔽/染色/脚本/SDVX/超界/16轨等扩展；其余全部整合为「风味4K」，支持 `IsRmFree` 与 RM 工具共存（RM 序列化同时保留 luma_vivid 字段与 `_luma_vivid` 载荷）。旧 `_luma_vivid` 无 mode 的谱面按扩展开关/扩展 Note 自动迁移为风味4K，纯官方内容留在 4KSP。`VividChartSerializer.ExportMcz` 拒绝风味4K/RM谱面直接按 MAV 导出。
- **颜色工具重构**：`ColorToolDialog` 改为非模态可移动窗口（自绘标题栏拖动、置顶），新增基本颜色 16 色、色号盘 64 色、颜色环、自定义颜色（会话内色板）；不透明度改为整体/头部/尾部 + 渐变每个色标的独立位置与不透明度（`VividOpacityHead/Tail`、`VividGradientOpacities` 字段及序列化）；`VividGradientBrush` 按渐变停靠点/头尾分段生成带透明度的画笔。4KSP 音符编辑面板（主调色板、便捷装饰、SDVX 区）的颜色按钮/色号框/色环不再显示，保留指向颜色工具的提示。
- **超界轨道 16 轨输入**：开启 16 轨放置或 1–20K 宽轨时，同一超界轨道保持一个 `OverflowColumn`，按点击位置在该轨道内部解析 1/4 子区间与宽度（`VividSubColumn/VividSubWidth`，限制在轨道段范围内），不再整条或复制成四份；主轨与超界轨共用同一套 1/4 槽位语义。
- **便捷装饰「其他」分类**：便捷装饰的类型仍为背景装饰/遮蔽/染色/多媒体，背景、遮蔽、染色三类均适配新增的「其他」分类，表格填入「音乐波形」「锯齿」；选其他形状时 `VividCurve` 存 7/8，`BuildVividDecalGeometries` 为遮蔽/染色生成波形/锯齿条带，背景沿用 `DrawVividBackgroundWaveShape`；新增波形密度（1–64）与起始/结束幅度（0–200%）快捷输入，修改时实时刷新鬼影并同步到选中装饰；`VividNoteStyle.Normalized` 与 MC 序列化保留 kind30/31 的曲线与波形参数。
- **脚本效果编辑简化 / 修复**：调色板脚本面板改为下拉预设（区域倒转/单轨静止/扩大视角/音符横向移动/滤镜黑白/反色/霓虹）+ 幅度/时间/曲线/恢复秒输入 + 一键应用，不再要求手写长脚本；`ActiveScriptEffect` 不再依赖「编辑器内实现 SV 及 VSM 效果」开关，优先使用选中脚本 Note → 播放头下脚本 Note → 可视区最近脚本 Note，放下即在编辑页生效；选中脚本 Note 改参数会实时更新；`恢复=N 秒` 按 TimingMap 自动结束效果；「单轨静止」通过轨内裁剪与反向滚动变换实际冻结目标轨道；同时修复 `VividNoteStyle.FromNote` 缺少 `50 => 50` 映射导致 `ChartDocument.Normalize` 把脚本 Note 还原为普通单键的根本问题。
### 0.2.3 修复补充（用户实测反馈）
- **闪退修复**：`EditorBackgroundDialog` 与 `RecordingRangeDialog` 使用 `ShowDialog<T>` 时改为 `Close(Result)`（此前 `Close(true)` 返回 Boolean，泛型结果强制转换抛 `InvalidCastException`，插入背景视频后关闭对话框即闪退）；`ColorToolDialog.RebuildStopsPanel` 重建渐变表前先解除复用的色块/色号/位置/不透明度控件的旧父级，修复增删渐变色标时 `Border/TextBox already has a visual parent` 闪退。
- **编辑页背景对轴（可隐藏）**：新增 `EditorBackgroundAlignOverlay`（`Editor.BackgroundAlign.Overlay`）加入 `timelineHost`，直接显示拍网格/媒体条/当前谱面与媒体时间；拖动媒体条实时改偏移，松手提交一次可撤销编辑；提供“对齐红线（媒体 0 点对齐当前红线）”“归零”“±100ms”和数值输入；右上角「隐藏」收起为「背景对轴」小按钮，随时恢复。原对话框对轴保留。
- **Alt+Tab 截屏式录制区域**：`TimelineSurface` 的录制范围改为矩形框选（任意位置、可包含轨道左右/上下周边），覆盖层四向压暗、虚线边框与实时尺寸/拍范围提示；`RecordingRegionConfirmed` 传出矩形与默认起止拍；`RecordingRangeDialog` 可修改起止拍、GIF/MP4/PNG、FPS 与输出尺寸；`BeginRecordingRangeRenderAsync` 先按输出比例离屏渲染整张时间轴，再裁剪所选矩形输出，帧序列只包含框选画面。
- **超界轨道 16 轨竖向分度**：`DrawOobGhostLane` 在开启 16 轨放置或 1–20K 时，为超界轨道段内每个标准 1/4 边界绘制竖向分度线（与主轨同色系；仅在该段内部，宽度不足 2 格时不额外细分）。
- **音乐波形 / 锯齿放置修复**：`VividNoteStyle.Normalized` 保留 kind10 的 `VividCurve` 7/8（此前 kind10 被清零，Normalize 后变回小方块）；便捷装饰遮蔽/染色落点补齐 `VividCurve/BgWaveDensity/BgAmpBefore/BgAmpAfter`；`BuildVividDecalGeometries` 接收并使用密度与前后幅度，不再固定 4 个周期；便捷装饰「其他」新增独立「长度(拍)」「宽度(轨)」输入（默认 2 拍 / 1 轨），不点通用「应用字号」也直接生效；密度/幅度修改实时刷新鬼影并随新 Note 保存。
- **脚本效果重做**：以脚本 Note 的 `[Beat, EndBeat]` 作为效果时空范围；`时间`=缓入秒数（横向移动时为一个完整摆动周期），`恢复`=到达终点后的平滑恢复秒数，`曲线`真正用于缓动；`扩大视角` 围绕轨道中心与判定线缩放、`区域倒转` 按包络平滑 0→180° 翻转、`音符横向移动` 按秒/周期相位移动、`单轨静止` 按包络在目标轨内反向滚动冻结；`滤镜:黑白/反色/霓虹` 改为真正的 Skia 颜色矩阵像素滤镜（先离屏绘制场景再按包络叠回，不再只是纯色蒙层）。脚本 Note 点击默认时长由 1 分度改为 4 拍，旧版 <0.5 拍的脚本 Note 在 Normalize 时自动升到 4 拍；HUD 徽标显示 当前秒/总秒、强度%、幅度、时间、恢复、曲线。
- **隐藏超界轨道提示文字**：`VividChartData.HideOobLabels`（`_luma_vivid.hideOobLabels`，随谱面保存）与调色板「超界」页 `VividNotePicker.Oob.HideLabels` 复选框；开启后 `DrawOobGhostLane` 不绘制每条轨道上方的「超界 -1 / 超界 5」文字，轨道框、分度线与放置不受影响。
- **验证补充**：RmFree.Specs **70 passed / 0 failed**（新增 kind10/30/31 波形曲线与参数往返、HideOobLabels 持久化等断言）；隔离 UIA 冒烟确认「颜色工具」增删渐变色标不再闪退、`EditorBackground.Apply` 正常关闭且进程存活。

### 0.2.3 修复补充（第四轮）
- **颜色工具渐变重做**：色标位置由 0..1 改为「占比%」，增加/删除色标、修改某个色标占比时其余色标自动按比例重算，总和始终 100%；渐变文本由占比累加生成累计位置（0..1）。新增色标不再只给白色：优先用当前色号，若与末色相同则与互补色混合得到明显不同的颜色。所有复用控件重建前解除旧父级。新增 `ColorTool.NoOutline`「取消轮廓线（默认开）」，应用时写入 `ChartNote.VividNoOutline`（`luma_no_outline`）；普通/长条/bumper/地雷等 Note 外描边与选中描边不再绘制。
- **编辑器背景视频时钟修复**：`EditorBackgroundPlayer` 改为完全跟随谱面播放头（CurrentBeat → TimingMap 毫秒）+ 偏移取帧，移除独立墙钟与 `CurrentFrame` 内推进时钟；暂停时视频/GIF 冻结在当前帧，恢复播放与谱面同一时钟，修复暂停仍播放与越播越快。`SetEditorBackgroundMedia` 接收缓存的 TimingMap。
- **Alt+Tab 截屏区域录制增强**：矩形框选后可继续在时间轴单击两次取红线位置作为起始/结束拍（第一次起点、第二次终点、第三次重新取起点），标注覆盖层实时显示；`RecordingRangeDialog` 改为 MP4/GIF/PNG 三个明确格式按钮（不再依赖固定的下拉栏），支持起止拍输入、快捷填入默认区域范围、起点/终点=当前红线、终点=起点+4拍；输出尺寸固定为截屏区域像素（偶数化）。渲染写入改为 BGRA `WriteableBitmap.CopyPixels` + ffmpeg rawvideo stdin 管道，省去逐帧 PNG 编解码与临时文件，录制捕获用静默 `SetCaptureBeatSilent` 避免 UI 事件开销。
- **录制音频 + Key 音**：新增 `Media/RecordingAudioMixer.cs`，按范围离线合成 Key 音 WAV 并混入 MP4（歌曲原音频按 `-ss/-t` 截取 + Key 音 amix）；遵守 Key 音策略：全局 Enable/Volume/Global+Chart 偏移、PlayLongNoteEndSound、隐藏组、`VividPlaySound=false` 的 Note 静音、RM 滑条头/尾开关、Note 音量。PNG 序列输出同目录 `audio_mix.wav`；GIF 无音轨并标注。默认格式 MP4（含音频）。
- **删除脚本 Note → Timing「风味4K」SV 标签页**：调色板不再提供脚本 Note，旧 kind50 在 `ChartDocument.Normalize` 中自动迁移为 `VividChartData.FlavorScripts` 并移出 Note 列表（旧 <0.5 拍脚本按 4 拍迁移）；`VividFlavorScript`/`VividScriptCodec` 新模型持久化到 `_luma_vivid.flavorScripts`（id/startPoint/endPoint/type/amp/time/curve/restore/lane/hidden）。`Flavor4KSvPanel` 仅在 `IsVividFlavor4K` 时显示为 Timing 的「风味4K」子标签（`Inspector.Timing.SubTab.Flavor4K`），含类型/拍到拍起止/幅度/时间/曲线/恢复/目标轨、起点=红线/终点=红线/终点=起点+4拍、新建/应用/删除/隐藏显示、脚本列表；新增「单轨变速」脚本类型。`ActiveScriptEffect` 只读取启用的风味4K脚本与未隐藏条目，并仅在「编辑器内实现 SV 及 VSM 效果」开启时预览。
- **脚本解析与性能修复**：`VividScriptCodec.Parse` 改为同时按 `|` 与 `;` 分割，修复旧脚本只读到类型、时间/曲线/恢复丢失的问题；TimingMap 按 ChangeSerial 缓存，不再每帧重建；滤镜改为离屏渲染 → `Bitmap.CopyPixels` 到 WriteableBitmap → 原地颜色矩阵处理，不再逐帧 PNG/Skia 编解码；单轨变速通过轨内裁剪 + 绕判定线缩放实现，单轨静止保留并同样受隐藏/预览开关约束。
- **新显示设置**：`Vivid.HideVerticalGuides`（`VividNotePicker.HideVerticalGuides`）隐藏主轨/超界轨 1/4 竖直分度线；`Vivid.ShowNotesAboveMask`（默认 true，`VividNotePicker.NotesAboveMask`）控制其他 Note 显示在遮蔽/染色 Note 上方，关闭后装饰层重绘到 Note 上方；两者随谱面保存。
- **验证补充**：RmFree.Specs **70 passed / 0 failed**（新增风味4K脚本迁移/往返/隐藏/单轨变速、HideVerticalGuides/ShowNotesAboveMask、VividNoOutline 测试）；隔离 UIA 冒烟验证颜色工具增删色标、背景 Apply 关闭、风味4K Timing 标签页新建脚本与隐藏脚本均无崩溃。ffmpeg rawvideo+双音轨混音命令已单独验证成功。

### 0.2.3 修复补充（第五轮）
- **颜色/透明度/轮廓线**：修复渐变色标占比在修改/归一后文本框仍显示 0 且总和不为 100 的问题（任意修改/增删都调用 `RebuildGradientTextFromEditors` 刷新百分比与累计位置）；`VividGradientBrush` 对重复/非法停靠点做严格递增兜底（`#A@1,#B@1` 不再生成空/透明渐变）；长条/长条bumper 绘制现在把 `VividOpacity` 应用到面身（210×透明度）与头/尾（255×透明度），并支持渐变；`VividNoOutline` 只取消常规外描边（长条面身/头、普通/宽键/bumper/地雷/flick），选中与校验轮廓线始终保留。
- **染色 Note 宽度与曲线方向**：新增 `ChartNote.DecalWidthStartQuarters/EndQuarters`（`luma_decal_w0/w1`，1/4 轨单位，1..16），染色前/后宽度围绕同一轨道中心绘制（梯形/波形/曲线均可变宽）；主轨放置染色时写入前/后宽度，调色板「遮蔽/染色选项」新增前宽/后宽下拉（`VividNotePicker.Decal.FrontWidth/BackWidth`），修改时同时应用到选中的染色 Note 与下一次放置；选中染色 Note 或染色快捷鬼影预览时，`Ctrl+Q+滚轮` 调前宽、`Ctrl+W+滚轮` 调后宽（1/4 轨/档）。曲线形状（1..8）放置时根据鼠标在落点中心的左侧/右侧写入 `VividDirection=1/0` 镜像，不再永远向左偏；快捷鬼影预览同样跟随。
- **Alt+Tab 截屏区域可见/可确认**：`DrawRecordingRangeOverlay` 在脚本滤镜激活的二次合成路径也会重绘；覆盖层新增顶部可见按钮「确认录制 (Enter)」「取消 (Esc)」，`OnPointerPressed` 优先命中按钮，拖动松手后可直接点击确认，不再“无反应”；滤镜渲染包装层重绘录制 HUD。
- **Timing 标签溢出**：Timing 子标签条由固定列 Grid 改为 `WrapPanel`，`Timing 表 / SV 变速 / 4KSPSV / wildcanyonSV / 风味4K` 在检查器宽度内自动换行，不再超出屏幕。
- **显示设置移至 设置→编辑器设置**：新增 `Settings.HideOobLabels`、`Settings.HideVerticalGuides`、`Settings.NotesAboveMask` 三个复选框（位于「编辑器设置 → 吸附与视图」分组，随当前 4KSP/风味4K 谱面保存并同步回调色板「超界」页）。
- **验证补充**：RmFree.Specs **71 passed / 0 failed**（新增染色前后宽度 + 曲线方向往返）；颜色工具/背景 Apply/风味4K Timing 脚本 UIA 冒烟继续通过；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第六轮）
- **长条外观恢复**：`VividNoOutline`「取消轮廓线」默认改为关（`ColorTool.NoOutline` 默认 false，刷新选中 Note 时同步其真实值）；普通长条恢复实色头/正常边框，不再使用渐变头；`ChartNote.VividOpacityExplicit`（`luma_opacity_explicit`）区分默认 50 与用户显式设置的透明度：未在颜色工具改过透明度的长条/普通 Note 仍按不透明显示（保留既有 50 默认外观），只有显式编辑过（或非 50）才应用真实 alpha，避免“没动透明度也变透明”；ColorTool 只有在透明度输入框被实际修改、已有显式标记或数值非 50 时才写显式 marker。
- **染色 Note 重做**：修复 `BuildVividDecalGeometries` 的顶/底语义（t=0 为终点拍端、t=1 为起点拍端），前后宽度现在正确落在起点/终点；染色形状改为满宽（halfBand=0.5×宽度）并叠加较小曲线偏移，曲线/波形/锯齿不再显示成半宽细条；曲线方向按鼠标在落点中心左右写入 `VividDirection=1/0` 并镜像（鬼影同样），不再永远向左；快捷鬼影使用前/后宽度与满宽填充。原有 `DecalWidthStartQuarters/EndQuarters`、Ctrl+Q/W+滚轮、调色板前宽/后宽下拉与选中/放置同步保持。
- **Alt+Tab 截屏区域**：新增常驻可见按钮「截屏录制 (Alt+Tab)」（`Editor.RecordRangeOverlay`，timeline 左上角）；低层键盘钩子改用 `GetAncestor(GA_ROOT)` 比较前台根窗口并在初始 HWND 为空时延迟重试；录制覆盖层确认/取消按钮下移到 y=46，避开中央时间徽标；`DrawRecordingRangeOverlay` 在脚本滤镜二次合成路径也绘制。已用 UIA 端到端验证：点击按钮/真实 Alt+Tab → 拖动框选显示范围 → 点击「确认录制」→ 打开 MP4/GIF/PNG 对话框 → 取消，全流程正常。
- **编辑器显示设置全局化**：三个设置改为全局持久化（`%LocalAppData%/LumaChart Studio/Avalonia/editor-display-settings.json`，字段 hideOobLabels/hideVerticalGuides/showNotesAboveMask），启动加载并应用到时间轴/色板/设置复选框，对所有谱面立即生效，不再依赖当前谱面是否为 4KSP 或是否可编辑；设置页与色板双向同步。
- **新增脚本**：`VividFlavorScript.PresetTypes` 新增「整体发光」「自定义颜色滤镜」，并新增脚本 `Color`（JSON `color`）与面板输入框 `Inspector.Flavor4K.Color`。整体发光：按幅度/包络叠加彩色发光蒙层与中心亮区；自定义颜色滤镜：加入离屏像素滤镜管线，按 `Color` 与幅度生成乘算+提亮矩阵。两者受现有隐藏/起止拍/时间恢复/仅风味4K+SV/VSM预览开关约束。
- **验证**：RmFree.Specs **72 passed / 0 failed**（新增显式透明度标志 + 新脚本颜色/类型往返）；UIA 冒烟颜色工具/背景、风味4K Timing 脚本、截屏按钮/Alt+Tab 全流程、设置三项切换与全局文件写入均通过；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第七轮）
- **渐变解析/顺序**：修复 `ParseGradientIntoEditors` 份额反推使用 `positions[i+1]` 导致整条色带错位（色标 1 跑到后、色标 2 跑到前）的问题：占比改为 `(本段累计位置 - 上一段累计位置)`；旧格式重复位置（如 `#A@1,#B@1`）或从 0 开始的标准停靠点自动按等分累计位置回退（两色标 0.5/1），并回写规范渐变文本。`ColorTool` 新增 `gradientActive` 纯色/渐变模式：点选纯色或输入颜色会清空旧渐变与头尾段不透明度；应用时只有渐变模式才写 `VividGradient`，纯色会清掉渐变与停靠点、重置显式透明度与头尾段（避免“先改渐变再选纯色仍透明”）；头/尾透明度框各自记录 edited 状态。`VividGradientBrush` 新增 `reverse`：长条/染色等沿时间方向的渐变反转上下位置，色标 1（起点/前端）在下、色标 2（终点/后端）在上；有渐变的长条 alphaScale 用显式整体不透明度，不再额外乘 210，因此色标不透明度 100 时正常不透明。
- **染色预览/曲线**：快捷/主轨染色预览不再把 `VividGlyph` 拷入 Note（原先鬼影走字形分支，看起来是小方块）；鬼影曲线/波形使用满宽填充（`fillWidth=kind31`），前/后宽度按终点/起点端正确绑定；方向改为跟随鼠标横向移动方向（左移=镜像）而非固定侧；`DrawQuickDecorationPreview` 与 `DrawVividPlacementPreview` 均使用 `fillWidth`。
- **整体发光着色器**：`整体发光` 改为 SkiaSharp `SKRuntimeEffect` 的 SkSL 运行时着色器（离屏 0.4× 场景 → 5×5 采样阈值提取亮部并叠加彩色辉光，按幅度/包络/颜色控制），不再使用简单半透明矩形；着色器不可用时回退轻量蒙层。SkSL 已独立运行验证可编译、可 ToShader。
- **隐藏轨道分隔线**：`hideVerticalGuides` 改为隐藏主轨各轨道之间的竖直分隔线（外边框保留），不再用于隐藏 1/4 子轨分度线；设置页/色板文字与提示同步改为「隐藏轨道与轨道之间的竖直分隔线」。
- **验证**：RmFree.Specs **72 passed / 0 failed**；UIA 冒烟颜色工具/背景、风味4K 脚本、整体发光着色器渲染（截图无 fatal）、隐藏分隔线设置截图（内部竖线消失）通过；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第八轮）
- **背景装饰复制粘贴**：确认 `MixedSelectionEditingService.CreatePastedNote` 会随粘贴头偏移全部 `BgNodes` 并回写起止拍/首尾节点；`Deduplicate` 对背景装饰使用唯一 Id 永不去重，保证多节点形状完整粘贴。
- **背景装饰多选与直接编辑**：修复背景手柄分支忽略修饰键的问题：`Shift+点击` 切换、`Ctrl+点击` 追加到当前多选；普通点击背景本体不再只“显示控制点”，直接进入选择/拖动；通用 `Ctrl+点击` 未选中 Note 也会追加到选择（不再塌缩成单选）。
- **取消装饰自定义**：移除快捷工具栏「装饰自定义」按钮（`TimelineTool.VividBackgroundEdit` 不再暴露入口），保留「节点创建」；背景装饰改由选择工具直接操作。
- **背景节点拖动/起终点/宽度/镜像**：背景每个节点手柄都可拖动（`BeginVividBackgroundEndDrag(note, nodeIndex, point)`），首/尾节点拖动同时修改起点/落点拍与中心 X，中间节点在相邻节点拍之间移动；拖动时手柄跟随指针。`Alt+滚轮` 对选中的背景装饰按 5% 步进调全部节点宽度（便捷宽度）；背景面板「当前节点→下一节点曲线」从轮流点击按钮改为 `LumaComboBox`（`VividNotePicker.Background.NextCurve`）直接选择；镜像修复为对全部 `BgNodes.X`/`BgStartX`/`BgEndX` 绕轨道中心翻转后直接返回（不再被通用轨道逻辑二次改道）。
- **实验性「取消定轨」**：`VividChartData.LaneDetachEnabled`（`laneDetach`）与色板实验复选框 `VividNotePicker.Experimental.LaneDetach`；开启后主轨放置普通 Note（单键/长条/flick/EX 等）写 `ChartNote.FreeX`（`luma_free_x`，归一化横向中心，-1..2）；绘制时按 FreeX 平移整个 Note 及分组标记；命中测试预扫描 FreeX Note；复制/粘贴与 JSON 往返保留 FreeX；镜像同步翻转 FreeX；背景/遮蔽/染色/多媒体/弧类已有自由 X 的 Note 不写 FreeX。
- **验证**：RmFree.Specs **73 passed / 0 failed**（新增背景装饰复制粘贴节点随头偏移、镜像翻转节点 X、FreeX 与 laneDetach 往返测试）；桌面 Release 0 错误；Android arm64 0 警告 0 错误；颜色工具/风味4K 脚本 UIA 冒烟继续通过。

### 0.2.3 修复补充（第九轮）
- **粘贴背景装饰变透明**：`IsOobNoteVisible` 对 `VividBackground` 超界装饰在 OOB 放置开启时不再因原 OOB 轨段范围把它剔除（复制到其他拍位/轨段也能显示）；移除同透明度背景组的离屏 `RenderTargetBitmap` 合成路径，改为按各自 alpha 直接绘制，避免复制后组从 1 变 2 走离屏路径导致整体/粘贴项不可见；新增断言粘贴后背景 `VividOpacity=50` 保留。
- **背景节点拖动分度**：垂直方向改为按当前 `SnapDivision` 吸附（`BeatAtY → round(beat*snap)/snap`，再钳制在相邻节点之间的分度位置）；横向未开启「取消定轨」时按每轨 1/4 分度 `1/(KeyCount*4)` 吸附，并允许超界（`BackgroundCenterBounds`，越界自动设 `BgFreeBounds=true`）；开启实验性「取消定轨」后横向不吸附、使用原始自由 X（仍钳制在背景中心范围）。
- **验证**：RmFree.Specs **73 passed / 0 failed**；桌面 Release 0 错误；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第十轮）
- **音乐波形/染色曲线还原**：移除 `BuildVividDecalGeometries` 的满宽填充效果，恢复为平滑波形条带（`amplitude = 0.42×宽度`、`halfBand = 0.11×宽度`）与平滑曲线条带（`halfBand = 0.28×宽度`、`amplitude = 0.16×宽度`），不再出现两侧锯齿尖刺；前后宽度边界仍按起点/终点正确缩放。
- **右键删除背景装饰**：`OnPointerPressed` 在选择工具下右键命中 `VividBackground` 时删除该背景装饰并清理选中状态/焦点（仍检查只读与编辑权限）；不依赖必须先选中。
- **遮罩层显示顺序**：复核 `RenderScene` 中 `DrawVividTrackDecals → DrawNotes` 的顺序；`showNotesAboveMask=true` 时遮罩/染色只预绘制在 Note 下方，`false` 时才会在 Note 之后二次绘制。
- **验证**：RmFree.Specs **73 passed / 0 failed**；桌面 Release 0 错误；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第十一轮）
- **音弧/Arc 重叠校验**：`ChartValidator.ValidateVivid` 将 VividType 20/22 从普通 Note 分组中拆出，按 `(Beat, EndBeat, Type, OverflowColumn, StartX, EndX, SdvxWidthLanes, SdvxCurveType)` 判断「完全重叠」；不同起止 X、不同宽度/曲线或普通交叉、部分重叠均不再报错，只有完全相同几何的音弧才提示完全重叠。
- **16K 相邻键误报**：Vivid 普通 Note 的完全重叠校验键从 `(Beat, End, Lane, Width)` 改为 `(Beat, End, OverflowColumn, StartSlot, WidthQ)`，其中 `StartSlot = Lane*4 + VividSubColumn`、`WidthQ = VividSubWidth 或 VividWidth*4`；同一轨相邻 1/4 子列的键不再被判为完全重叠。放置时的重复检查 `WindowsProEditorCommand.Place` 同步接收 `vividSubColumn/vividSubWidth`，相邻 16K 键可正常放置；遮挡/染色装饰的重复判断也加入子列/宽度。
- **超界 Note 重叠校验**：移除 `OverflowColumn == 0` 过滤；普通 Note 的完全重叠键包含 `OverflowColumn`（OOB 使用子列 0..3 与宽度槽位），天键同样包含 `OverflowColumn + BgStartX + SdvxWidthLanes`；超界列上完全重叠的 Note 现在会被 `OverlappingNotes` 报出（部分重叠仍允许）。
- **验证**：RmFree.Specs **78 passed / 0 failed**（新增：不同 X 音弧部分重叠合法、16K 同轨相邻子列键不误报、OOB 完全重叠被报出、完全相同音弧几何仍报出）；桌面 Release 0 错误；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第十二轮）
- **渐变系统**：普通键/宽键/bumper/flick/地雷/EX 的填充统一改用 `NoteFill`（`VividGradientBrush` 优先，回退纯色）；此前这些分支只画 `SolidColorBrush`，所以颜色工具设置的渐变在普通 Note 上完全不生效。渐变使用 `VividOpacityExplicit` 决定整体 alpha（默认 50 不再影响普通 Note），保留渐变停靠点与头/尾透明度。
- **SDVX 音弧超界放置**：`BeginSdvxDrag` / `UpdateSdvxDrag` 在指针位于主轨外时自动将样式设为 `SdvxOutOfBounds=true, SdvxFreePlacement=true`；`SnapSdvxX`、`ResolveSdvxHorizontalMove` 与超界槽位范围从 ±1 轨扩大到 -4..5 轨；`ChartDocument.Normalize` 对超界音弧 X 的钳制改用 `BackgroundCenterBounds`（不再仅 -1..2）；超界放置时保留实际 `OverflowColumn`（不再强制 clamp 回主轨）。
- **长条设置颜色时透明度异常**：颜色工具点选纯色只清除旧渐变，不再清除头/尾段不透明度输入；应用颜色时若用户未编辑本次透明度且数值为 50，则保留 Note 原有 `VividOpacityExplicit`，不再重置已有显式透明度；仅当本次编辑透明度或数值非 50 时置显式标记。`NoteFill` 与长条 `holdOpacity` 统一使用显式标记，默认 50 保持不透明。
- **验证**：RmFree.Specs **79 passed / 0 failed**（新增 SdvxOutOfBounds 宽 X 归一化与 MC 往返断言）；桌面 Release 0 错误；Android arm64 0 警告 0 错误。

### 0.2.3 修复补充（第十三轮）
- **联机 Note 降级为原生 Note**：`OnlineChartSyncCodec.ToOnline` 原本只上传 Lane/Beat/EndBeat/Sound/Volume/Group 等原生字段，RM 的 `RmKind/RmX/RmFlickUnits/RmSlidePoints/RmKeysound*`、4KSP/风味4K 的 `VividType/VividWidth/VividSubColumn/VividSubWidth/` 颜色/渐变/透明度/字形/多媒体、`Bg*` 装饰节点、SDVX 标志/特效/宽度/曲线、`OverflowColumn/FreeX/DecalWidth*` 全部丢失，远端重建时退化成普通 Tap/LN。现在把这些字段打包进已有 `UnknownJson` 的保留键 `__lumaOnlineNoteState`（该字段由服务器原样保存），`FromOnline` 解析还原并从 UnknownData 中移除该键，保留用户原有未知 JSON。
- **联机增量**：仅修改 Luma 扩展字段（如渐变、颜色、背景节点、RM 折线点）现在也会产生 Upsert（此前 ToOnline 看不到这些字段导致无同步）；`ApplyBatch` 更新已存在 Note 时改为整对象替换，避免旧的 `CopyNote` 只复制原生字段再次丢扩展数据。
- **兼容**：旧服务器/旧客户端没有保留键时行为保持原样；JSON 仍使用既有 UnknownJson 字段，无需服务端改表。
- **验证**：RmFree.Specs 新增联机往返用例（RM 折线/按键音开关、4KSP 音弧 OOB/特效/曲线、染色前后宽度/透明度/渐变/背景节点、仅渐变修改产生 upsert），**80 passed / 0 failed**；桌面 Release 0 错误；Android arm64 0 警告 0 错误。

- **版本 / 验证**：桌面 `1.3.0.0-wildcanyon.0.2.3`，Android `versionCode 13052 / wildcanyon.0.2.3`；RmFree.Specs 新增迁移/模式/RM共存/颜色分段/背景元数据/装饰曲线/导出限制测试，**70 passed / 0 failed**（含后续修复补充）。

## wildcanyon.0.2.2 功能 / 修复

- **颜色工具**：快捷编辑新增 `Editor.QuickColorTool`，打开 `ColorToolDialog`：显示选中 Note 的色号/渐变/不透明度；`ColorTool.CopyToCreation` 复制颜色到创建工具；`ColorTool.Apply` 按选中或“同类全部”批量修改颜色、多色渐变（`颜色@位置`，支持 #RGB/#RRGGBB/#AARRGGBB）、渐变位置与不透明度；`ColorTool.ClearGradient` 清除渐变；`ColorTool.Refresh` 读取当前选中。
- **渐变颜色**：`ChartNote.VividGradient` 持久化为 `luma_vivid_gradient`；`VividGradientBrush` 生成多色 LinearGradientBrush，应用于长条/长条bumper、背景装饰、遮蔽/染色、音弧主体与端点等。
- **16轨超界轨修复**：`OnVividWideKeySettingsRequested` 切换 KeyCount 时按 `VividOobTrack.ColumnFor(old/new)` 重映射已有超界 Note 的 `OverflowColumn/Lane`，避免旧4K右侧超界列（4..13）在16K下落入正式轨道。
- **背景装饰新形状**：`VividCurve` 7=音乐波形、8=锯齿；新增 `BgWaveDensity/BgAmpBefore/BgAmpAfter` 字段并序列化；调色板 `VividNotePicker.Background.Shape0/7/8` 按钮与密度/前幅度/后幅度滑块；`DrawVividBackgroundWaveShape` 按曲线/密度/中心/前后幅度绘制。
- **多媒体装饰移动/镜像修复**：kind40 强制 `BgFreeBounds`，移动命令对 kind40 横移 `BgStartX/BgEndX/BgNodes`；镜像服务 `WouldChange/Mirror` 支持 kind40，翻转节点与中心X。
- **脚本Note效果**：新增 kind50（调色板“脚本效果”），字段 `VividScriptEffect` 持久化为 `luma_script_effect`；提供区域倒转、单轨静止、扩大视角、音符横向移动、滤镜黑白/反色/霓虹预设及自定义参数（幅度/时间/曲线/恢复）。`TimelineSurface` 仅在 `editorScrollEffectsEnabled` 开启时应用变换与滤镜叠加层；关闭设置即恢复线性编辑预览。
- **其他**：新增 `ColorToolDialog.cs`；新增文件 `VideoPlugin/BepInEx` 与既有BepInEx保持一致。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**；Android arm64 构建中/已构建；本地部署 0.2.2，未上传 GitHub。

## wildcanyon.0.2.1 功能 / 修复

- **超界轨道设定拍数偏差 1**：`VividBeatPoint` 新增 `TryParseDisplay/FormatDisplay`，OOB 轨道 UI 使用时间轴 1 起拍号（`1`=内部 beat 0，`234,1/2`=内部 beat 233.5）；`VividOobTrack.SetStartBeat/SetEndBeat/EnsureMeasurePoints` 与调色板 OOB 字段全部切换。OOB JSON schema 升到 v6；v5 的 0 起拍文本和 v2–v4 的标尺线文本自动换算迁移。
- **拖动放置超界轨道**：`TimelineTool.VividOobTrackDrag` + 快捷工具栏按钮 `Editor.QuickTool.VividOobTrackDrag`（仅4KSP显示）。先在 4KSP 超界面板选择槽位/宽度（`OobNewSubColumn/OobNewWidthQuarters` 同步到时间轴），在左右超界列按住拖动设定拍范围，松开创建 `VividOobTrack` 并自动启用超界放置；拖动时显示半透明轨道预览。
- **遮蔽/染色曲线形状**：调色板新增 `VividNotePicker.MaskCurve.0..8`（无/B/S/SO/SI/SOSO/SISI/SISO/SOSI），曲线值存 `VividCurve`（kind30/31 保留并序列化）；`BuildVividDecalGeometries` 新增曲线条带几何，按 B/S/SO/SI 及两半组合弯折，普通覆盖/预览/超界放置共用。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**；Android arm64 构建通过；暂不推送 GitHub。

## wildcanyon.0.2.0 里程碑

- 版本号升级为 `wildcanyon.0.2.0`（桌面 `1.3.0.0-wildcanyon.0.2.0`，Android versionCode 13049）。
- 汇总 0.1.28 → 0.1.47 全部 wildcanyon 改版：字符/Emoji/整段文字、几何与彩色绘制、旋转、多媒体染色层、背景横向移动、超界轨道1/4槽位与96轨、视距适配、拍到拍时间单位、SV/FX 区间标记开关与横向避让、4KSPSV 结束拍输入、RM/4KSP 统一模式转换入口、4KSP 导出入原版齿轮导出。
- 源码推送至 GitHub `wildcanyon/LumaChartStudio-Client`。

## wildcanyon.0.1.47 功能 / 修复

- **SV/FX 区间显示开关**：快捷编辑新增 `Editor.VsmMarkers.Toggle`（显示 `SV/FX 开` / `SV/FX 关`，仅4KSP谱面可见），点击切换 `timeline.ShowVsmEffectMarkers`；同步 `FourKspVsmEditor.SetTimelineMarkersVisible` 更新VSM面板复选框；VSM面板复选框文案改为“显示 SV / FX 区间标记”。
- **SV/FX 区间横向避让**：`LayoutVsmEffectMarkers` 增加横向列布局：先收集当前可见标记的竖向span（点状徽标高度或区间Y范围），重叠的标记分配到不同列，列宽取本次可见标记最大徽标宽+6；`visibleVsmEffectMarkers` 记录列号；区间条X随徽标列左移，点击命中区间条也按列位置计算；起点/终点滚出屏幕仍按区间裁剪显示。
- **统一模式转换入口**：删除标题栏 `Title.RmConvert` / `Title.VividConvert`，删除编辑器工具箱 `Editor.Toolbox.Item.RmFreeConvert` 及其RM分组；`RefreshRmModeUi`/`RefreshVividModeUi` 不再显示标题栏转换按钮。谱面信息底部新增唯一 `Metadata.ModeConversion` 面板：
  - `Metadata.Mode.RmConvert`：普通谱面显示“转为 RM Free”，RM模式显示“转回 Key 模式”（可逆）。
  - `Metadata.Mode.VividConvert`：仅普通4K显示“转为 4KSP”，4KSP后隐藏且状态提示“单向转换，不可回滚”。
- **4KSP导出内置齿轮导出**：原版齿轮菜单 `Editor.Export` 点击时检测当前文档是否4KSP，是则调用 `ExportVividMczAsync()`，否则走原 `BeginChartExportAsync()`；标题栏 `Title.VividExportMcz` 不再加入界面（隐藏）。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**；Android arm64 0 警告 0 错误；实机 UIA 确认 `Editor.VsmMarkers.Toggle` 可见（4KSP测试谱）。

## wildcanyon.0.1.46 功能 / 修复

- **SV区间滚出屏幕后消失**：`LayoutVsmEffectMarkers` 现在用 `[Beat, EndBeat]` 与可视拍范围求交，任一部分可见就保留；起始徽标 Y 坐标限制在视口内（滚出时钉在上下边缘），区间条绘制区域裁剪到视口（`visibleRangeTop/Bottom`），不再因为起点离开屏幕而整段消失。点状FX保持原去重逻辑，区间标记不参与去重。
- **VSM 效果与脚本面板“时长”改“结束拍”**：用户截图对应的 `FourKspVsmEditor` 是另一套编辑面板；其 `时长（拍）` 字段改为 `结束拍（拍到拍）`（`Inspector.KspVsm.EndBeat`），起始拍/结束拍使用 `VividBeatPoint` 直接拍数（支持 `234,1/2`/`234.5`），选择显示结束拍、参考模板按 `start+duration` 填结束拍，`TryReadFields` 由 end-start 换算 duration；列表/详情/帮助文案同步。
- **4KSP防误触RM工具**：快捷工具栏中的 `左滑/右滑/折线`（RmFlickLeft/RmFlickRight/RmSlide）初始隐藏；`UpdateTimelineToolButtons` 仅在 `session.Document.IsRmFree == true` 时显示，4KSP/普通Key谱面不再因点击快捷按钮自动转换；显式RM模式转换入口保留。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**；Android arm64 0 警告 0 错误。

## wildcanyon.0.1.45 功能 / 修复

- **SV区间点击后不消失**：
  - 根因1：选中标记后绘制的信息卡位于标记左侧，正好盖住 TrackRight 旁的竖向区间条。
  - 修复：`DrawVsmEffectMarkers` 先绘制信息卡，再绘制标记徽标和区间条，确保区间始终在最上层。
  - 根因2：区间条未加入命中测试，点击区间条会落到时间轴并滚动视图。`TryHitVsmEffectMarker` 现将竖向区间条（TrackRight-2..+11，起止拍Y范围）也作为标记命中目标，点击区间任意位置选中该标记并打开VSM面板。
- **FX也区间化**：`VsmMarkerText` 与竖向区间条对所有 `EndBeat>Beat` 的标记生效，不再只限于SV；FX-only 区间显示 `FX 起始→结束`，SV+FX 用紫色区间，SV 用青色，FX 用橙色。
- **4KSPSV“结束拍”替换“时长”**：
  - 编辑界面字段从 `时长（拍）` 改为 `结束拍（拍到拍）`，输入/显示直接拍数（支持 `234,1/2` 与 `234.5`）；`Inspector.KspSv.EndBeat`。
  - `LoadFieldsFromSelection` 显示结束拍；`TryReadFields` 解析起始拍与结束拍，结束拍更早报错，相同为瞬时，差值换算为 VSM duration。
  - 参考模板填入字段时把 `start + duration` 写成结束拍；列表、选中详情、状态/帮助文本统一为拍到拍。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**；Android arm64 0 警告 0 错误。

## wildcanyon.0.1.44 功能 / 修复

- **4KSP 时间单位改为“拍到拍”**：
  - 新增 `VividBeatPoint`：直接以拍数解析/格式化，`234,1/2`、`234.5` 都等于第 234.5 拍；支持全角逗号、拍 0。
  - OOB 超界段起点/终点输入、行内编辑、复制/拉伸状态、帮助文本全部改为拍数；占位示例改为 `234,1/2` 与 `234.5`。
  - 快捷装饰“持续时间轴”标签改为“拍到拍”，示例同步为 `234,1/2 或 234.5 → 235,1/4 或 235.25`（计算仍为终点−起点）。
  - `VividOobTrack` 默认点文本改为 `0`/`16`，`EnsureMeasurePoints/SetStartBeat/SetEndBeat` 全部使用拍数；超界段 JSON schema 升至 v5（`OobTracksCurrentVersion=5`）。
  - 兼容旧 v2–v4：读入旧标尺线文本时继续按 `VividMeasureLine` 还原内部拍（如 `5`→beat 4），再转换为新拍数文本（`4`）；新文件直接按拍数解析。
- **SV/VSM 标识由点改为区间**：
  - `VsmEffectMarker` 增加 `EndBeat`，重建标记时记录每条 mod 的 `EffectiveEnd` 拍；SV/velocity 标记文本改为 `SV 起始拍→结束拍`（如 `SV 544→549`），FX 标记保持点状。
  - 时间轴右侧新增竖向区间条（从起始拍到结束拍）与上下端线，徽标选中/信息卡同步显示 `拍 起始→结束`。
  - `FourKspSvPanel` 列表项与选中详情改为 `起始拍→结束拍` 区间显示；曲线仍按所选区间高亮。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **60 passed / 0 failed**（新增 0.1.44 拍数解析/格式化及 OOB 拍文本测试，并更新旧OOB断言）；Android arm64 0 警告 0 错误。

## wildcanyon.0.1.43 功能 / 修复

- **Emoji/整段文字不可见修复**：
  - 根因：彩色 Emoji 字体或混合文字经 `FormattedText.BuildGeometry` 可能返回非空但无可见路径的几何，0.1.42 自动模式优先走几何分支，导致鬼影/落点“有 key 音却看不到”；混合字符的严格 `GlyphCoversText` 又可能找不到覆盖全部字符的单一字体。
  - `DrawVividGlyphDecoration`：自动模式下 `ContainsEmoji(glyph)` 或 `HasMultipleTextElements(glyph)` 强制走彩色文本 `DrawText`；显式“几何”仍走几何（失败回退彩色），显式“彩色”始终走文本。
  - `ResolveVividGlyphTypeface`：先按完整覆盖挑选，失败后用新增 `TryCreateAnyTypeface` 选可用基字体（混合 CJK+Emoji 优先 CJK 字体，Emoji-only 优先 Segoe UI Emoji），剩余脚本由 Avalonia 逐字符回退。
  - 彩色文本也应用旋转与水平拉伸（宽度控制生效），鬼影/落点使用相同路径。
  - UI 实测：Emoji 鬼影可见；整段 `Hello 汉字 😀` 鬼影可见（截图确认 Hello 汉字 部分）。
- **GIF 暂停不动修复**：
  - 根因：`EnsureMediaAnimationTimer` 在预览取消/切到无动画场景时 `Stop()` 了 `mediaAnimationTimer`，但之后再次有动画媒体时仅检查 `timer == null`，不会重新 `Start()`。
  - 现在动画存在且 `!mediaAnimationTimer.IsEnabled` 时重新启动；无动画时才停止。预览 GIF 后取消再放置/暂停编辑也会持续按帧播放。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **59 passed / 0 failed**；Android arm64 0 警告 0 错误。UI 截图验证 Emoji 与整段文字鬼影；GIF 计时器逻辑修复（重启后动画恢复）。

## wildcanyon.0.1.42 功能 / 修复

- **Emoji 与字符形式**：快捷面板新增 `QuickDecoration.GlyphMode.0/1/2`（自动/几何/彩色）。`ChartNote.VividGlyphRenderMode`（0自动/1几何/2彩色）保存到 `luma_vivid_glyph_mode`；彩色模式强制走 `DrawText`，自动/几何在轮廓几何为空（Emoji/彩色字体）时回退 `DrawText`；`ResolveVividGlyphTypeface` 仍按 cmap 覆盖选择 Segoe UI Emoji。彩色文本也应用旋转。
- **任意 Unicode / 整段文字**：自定义文字按 `StringInfo.GetTextElementEnumerator` 拆分字素（代理对、ZWJ Emoji、组合字符不再被截断）；新增 `QuickDecoration.CustomTextWhole`「整段」：勾选后整段输入作为一个多字符 Glyph 装饰（`FormattedText`/几何均支持整段字符串）；不勾选时逐字素生成去重预设。
- **旋转**：新增 `QuickDecoration.Rotation` 数值框（度，支持小数）；`QuickDecorationPreset.Rotation` → 时间轴 `quickDecorationRotation` → `ChartNote.VividAngle`。`Ctrl+Shift+Alt+滚轮` 每次 ±5°；`Normalize` 不再把背景/多媒体角度清零（10/40/30/31 保留角度，范围±360）。字符（含几何/彩色文本）、字符形状遮蔽/染色、多媒体装饰旋转生效；背景形状/基本遮蔽染色暂未加旋转。
- **多媒体改染色 Note 层**：`ChartNote.VividBackground` 恢复为仅 `VividType==10`，媒体 `VividType=40` 不再被当作背景装饰；选择/命中测试通过 `VividNoteHorizontalBounds` 的 30/31/40 分支按自由位置/宽度处理，渲染仍在装饰层但按染色 Note 语义（不导出、支持拖动/选择）。修复 0.1.41 规格断言。
- **背景装饰横向拖动修复**：`WindowsProEditorCommand.MoveSelection` 之前仅在 `!note.BgFreeBounds` 时更新 `BgNodes.X`，而快捷放置的背景/字符/多媒体均为 `BgFreeBounds=true`，导致选择工具拖动只改列号不改实际位置。现在自由装饰按 `columnDelta / keyCount` 平移 `BgStartX/BgEndX/BgNodes.X`（无节点时也平移），并保持同一次 undo。
- **超界轨道升级**：
  - `VividOobTrack` 新增 `SubColumn`（0..3 的1/4槽位）与 `WidthQuarters`（1..4 宽度）；`Position` 支持 1..10 标准轨；`MaxOverflowColumnsPerSide=10`，`MaxOobQuarterTracksPerSide=40`；JSON 版本4，读写 `subColumn/widthQuarters`；旧文件默认槽位0、宽度4。
  - UI：添加区位置 1–10、槽位 1/4–4/4、宽度 1/4–1；每条记录卡片新增槽位/宽度选择；**删除拉伸×2/缩短/2按钮**；状态文本与提示更新为96轨容量；管理区改为紧凑分组（侧向/位置/删除；槽位/宽度；起止；复制/粘贴/染色）。
  - 渲染：新增 `OobTrackBounds`，遮罩、网格线、超界虚影轨道按 `SubColumn/WidthQuarters` 绘制；`DrawOobGhostLane` 支持1/4宽度；超界放置优先按指针X匹配具体1/4轨道，并把槽位/宽度写入音符 `VividSubColumn/VividSubWidth`；`VividNoteHorizontalBounds`/`VividDecalHorizontalBounds` 对超界音符/装饰按1/4槽位与宽度计算。
- **快捷装饰视距适配**：`DrawQuickDecorationPreview` 对字符/背景鬼影应用与 `DrawVividNote` 相同的前景透视变换（`PerspectiveScaleAtY`、`PerspectiveCenterX`、`NoteYAtBeat`），改变视距时鬼影与落点位置一致，不再偏移。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **59 passed / 0 failed**（新增 0.1.42 超界10轨/槽位/宽度 JSON 往返，补充旋转/彩色模式字段断言）；Android arm64 0 警告 0 错误。UI 实测：整段输入 `Hello 汉字 😀` 生成单一预设；旋转数值30 + Ctrl+Shift+Alt滚轮 → 35°；Emoji 鬼影可见；超界面板出现 NewPosition(1–10)/NewSubColumn/NewWidth 且无 Stretch2/Shrink2；媒体与背景拖动逻辑更新。

## wildcanyon.0.1.41 功能 / 修复

- **选择工具失效修复**：根因是快捷装饰预览激活时，`TimelineSurface.Tool` setter 对相同工具直接 `return`，未取消 `quickDecorationActive`，时间轴左键仍被鬼影预览截获。现在进入 setter 先取消快捷预览（相同工具也执行），并刷新状态“当前工具：选择”；`Editor.QuickTool.Select` 实测从预览状态恢复选择工具。
- **Emoji 不显示修复**：`FormattedText.BuildGeometry` 对彩色/位图 Emoji 字体可能返回空几何；`DrawVividGlyphDecoration` 仅在几何宽高 >0.5 时走几何绘制，否则回退 `context.DrawText` 渲染彩色 Emoji。`ResolveVividGlyphTypeface` 新增 `ContainsEmoji` 与 `GlyphCoversText`（按 `CharacterToGlyphMap` 检查实际覆盖），优先选择 Segoe UI Emoji/Segoe UI Symbol/Noto Color Emoji/Apple Color Emoji；不支持的字体自动回退，不再空显示。实测选择 Emoji 预设 😀 后鬼影可见。
- **下拉列表重构为表格式选择器**：
  - 类型：`QuickDecoration.Type.0..3` 按钮表格（背景装饰/遮蔽/染色/多媒体）。
  - 类别：`QuickDecoration.Category.0..7` 按钮表格（默认形状/大写/小写/数字/特殊符号/多语言/Emoji/自定义文字）。
  - 预设：`QuickDecoration.PresetTable` 内可滚动表格，按分节显示每个字符按钮 `QuickDecoration.Preset.N`，选中高亮；类型/类别/预设仍保留隐藏状态驱动以兼容原有保存/预览逻辑。
  - 多语言整合：移除独立“平假名/片假名”，合并为“多语言”表格，分节：平假名、片假名、藏文、韩文、俄文、注音符号（共 260 个字符表项）；Emoji 与特殊符号独立分节表格。特殊符号补充 ★☆♠♣♥♦♪♫→←↑↓✓✗※℃©®™。
- **快捷装饰新增“多媒体”**：
  - 类型 `VividType=40`，新增 `ChartNote.VividMediaData`（base64 内嵌图片/GIF）、`VividMediaName`、`VividMediaTint`、`VividMediaTintStrength`；`VividBackground` 纳入 40 以便沿用背景装饰选择/拖动/归一化/禁止导出；`ChartDocument.Normalize` 的 needsEnd 与背景归一化包含 40，EndBeat 不再被清空。
  - 导入：`QuickDecoration.MediaImport` + `MediaPath` 路径框；留空打开文件选择器，支持 PNG/JPG/JPEG/BMP/GIF/WebP/TIF/TIFF/ICO；导入文件读取字节转 base64，解码成功才算成功，状态提示“图片/GIF 动画”。内容内嵌保存，不依赖原路径。
  - 渲染：`VividMediaCache` 按 SHA-256 缓存解码；GIF 用 SkiaSharp `SKCodec` 提取全部帧及帧时长，`DispatcherTimer` 40ms 刷新播放；普通图片用 Avalonia Bitmap。未找到媒体时显示占位虚框，不崩溃。
  - 缩放/宽高/透明度：沿用 `ScaleX/ScaleY/WidthLanes/HeightBeats` 与持续时间轴区间（如 24,1/2→24,3/4），宽度有序修改同样量化；透明度通过 `VividOpacity` 生效。
  - 染色/不染色与浓度：`MediaTint` 开关与 `MediaTintStrength` 0–100，颜色取快捷颜色；通过 SkiaSharp 逐像素按 alpha 混合生成染色帧缓存（保留透明通道），修复 `PushOpacityMask` 无效的问题。实测 PNG 染色50%像素由橙红变为蓝紫；GIF 导入提示“GIF 动画”。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **58 passed / 0 failed**（新增 0.1.41 多媒体内嵌数据/持续时间/透明度/染色/自由几何往返）；Android arm64 0 警告 0 错误。UI 实测：类型/类别/预设表格出现，多语言表含260个字符；选择工具取消预览；😀 鬼影可见；PNG 导入后保存 `VividType=40`、`opacity=70`、`media_tint=true`、`media_tint_strength=50`、`media_name=media_test.png`；GIF 导入后保存 `media_name=media_test.gif`、拍长 0.25（24.5→24.75）。
- **遗留说明**：GIF 帧合成使用 SkiaSharp 逐帧解码；极少数使用特殊处置方式的 GIF 可能显示不完整，后续可根据样本继续完善。

## wildcanyon.0.1.40 功能 / 修复

- **崩溃根因**：Windows 事件日志 `.NET Runtime` 显示未处理异常：
  `System.InvalidOperationException: Could not create glyphTypeface. Font family: Consolas (key: fonts:ImportedCF00B507B3286870). Style: Normal. Weight: Bold. Stretch: Normal`，
  堆栈位于 `TimelineSurface.DrawVividGlyphDecoration → FormattedText.BuildGeometry → TextRunProperties.get_CachedGlyphTypeface → Typeface.get_GlyphTypeface`。
  即谱面保存的导入字体引用在字体文件被删除/缺失后仍被直接传给渲染，Avalonia 在渲染线程抛异常导致进程退出；先显示窗口后恢复谱面，因此表现为“打开后卡死闪退”。
- **修复**：
  - `TimelineSurface` 新增 `TryCreateAvailableTypeface` / `ResolveVividGlyphTypeface`：显式字体先用 `FontManager.Current.TryGetGlyphTypeface` 预检；优先期望字重，失败后尝试 Normal/SemiBold/Bold；仍不可用则按字符类型回退（汉字：微软雅黑/SimHei/SimSun；假名：Yu Gothic UI/MS Gothic；拉丁：Segoe UI/Arial 等），最后回退 `FontFamily.Default`。缺失的自定义字体 URI（含 `#Family`）和非法 family 全部安全回退。
  - `BuildVividGlyphGeometry` 包裹 `FormattedText.BuildGeometry`，任何字形几何异常返回 null，避免渲染线程未处理异常。
  - `DrawVividGlyphDecoration`、`BuildVividGlyphFit`、快捷字符测量全部改用安全几何构建；回退字体仍按原谱/原尺寸保存，不修改用户数据。
  - `UpdateQuickFontPreview` 先计算覆盖/可用性，未安装或失效字体在预览中使用 `FontFamily.Default`，不把坏 FontFamily 传给 TextBlock。
  - 测试谱面中的失效自定义字体引用用于复现验证；修复后启动并保持运行 >8 秒，事件日志无新崩溃；已验证在字体文件缺失情况下正常打开并回退显示。
- **验证与部署**：桌面 Release 0 警告 0 错误；RmFree.Specs **57 passed / 0 failed**；Android arm64 0 警告 0 错误；旧 DLL 备份 `backup-0.1.39-pre-0.1.40`。

## wildcanyon.0.1.39 功能 / 修复

- **为什么之前看起来“没用”与修复**：
  - 字体只在字符/字符形状遮蔽/染色上生效；当前预设是“默认形状”时看不到变化。现在选择任何真实字体时，若类别仍是“默认形状”，会自动切到大写字母预设并刷新鬼影。
  - 字体选择器下方新增实时预览 `FontPreview`（样例 `Aa 汉字 かな 한 Я ཀ ㄅ ★ 😀 🎵`）和 `FontCoverage`（按字体 cmap 实测覆盖：拉丁/汉字/假名/韩语/俄语/藏文/注音/Emoji/符号）。未安装/无法解析的字体明确提示“未安装/无法解析（使用系统回退）”。
  - 确认字体确实传入渲染与落盘：快捷预设→`quickDecorationFontFamily`→`ResolveQuickDecorationPlacement`→`ChartNote.VividGlyphFontFamily`→`CreateVividGlyphText`/`BuildVividGlyphFit`。实测选择 Arial 后放置字符 A 保存 `luma_vivid_glyph_font="Arial"`；导入 Consolas 后放置字符 A 保存 `luma_vivid_glyph_font="fonts:ImportedCF00B507B3286870#Consolas"`，预览/覆盖标签同步刷新。
- **导入自定义字体（可保存）**：
  - 新增 `VividNotePicker.QuickDecoration.FontImport` 按钮与 `FontPath` 路径框；路径框有内容时直接导入该 `.ttf/.otf`，留空则打开系统文件选择器。
  - 新增 `CustomFontRegistry`/`ImportedFontCollection`：用 `FontCollectionBase + TryAddGlyphTypeface(stream, out glyph)` 在运行时注册字体，`FontManager.Current.AddFontCollection` 加入；文件复制到 `%APPDATA%\LumaChart Studio\CustomFonts`，以 SHA-256 前16位生成稳定 `fonts:ImportedHASH` key，字体引用 `fonts:ImportedHASH#FamilyName` 写入谱面；重启时 `EnsureLoaded()` 重新注册并出现在字体下拉中（已验证重启后自定义 Consolas 仍可选中，覆盖标签为拉丁/俄语）。
  - 导入后字体自动选中并刷新预览；同文件重复导入复用已有条目；损坏文件不影响启动。
- **多文字支持**：
  - 新增快捷字符类别“多语言”（藏文 `ཀཁགང...`、韩文 `한글...`、俄文 `АБВ...`、注音 `ㄅㄆㄇ...`）与“Emoji”（😀😃...🎵🎶）；原自定义文字输入仍支持任意 Unicode。
  - 字体覆盖标签按实际 GlyphTypeface cmap 检查这些文字，不是仅按字体名下结论；例如 Arial 实测“拉丁/俄语”，Consolas 实测“拉丁/俄语”，Microsoft YaHei UI 会显示其实际覆盖。
  - 字体列表仍枚举本机全部系统字体并追加免费网络字体候选；未安装的网络字体继续明确标注“未安装”，不会伪装成可用。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **57 passed / 0 failed**（补充韩文/俄文/藏文/注音/符号/Emoji 与自定义字体 URI 往返断言）；Android arm64 0 警告 0 错误。UI 实测：字体预览和覆盖标签出现；Arial/Consolas 选择后覆盖标签变化；通过路径框导入 Consolas 成功保存文件并显示“已导入并保存自定义字体：Consolas · 覆盖：拉丁/俄语”；放置字符 A 分别落盘 Arial 与 `fonts:Imported...#Consolas`。

## wildcanyon.0.1.38 功能 / 修复

- **遮蔽/染色支持字符形状**：快捷面板的类别/预设下拉对遮蔽(30)与染色(31)重新可用；选择「默认形状」时使用显式五形状按钮（方形/左上/左下/右上/右下），选择大写/小写/数字/符号/平假名/片假名/自定义文字时把该字符写入 `VividGlyph` 作为装饰形状。`ResolveQuickDecorationPlacement` 对 30/31 写入 `VividGlyph` 与 `VividGlyphFontFamily`；`DrawVividTrackDecals` 用 `BuildVividGlyphFit` 把字符墨迹几何按当前足迹（`BgStartX/BgStartWidth` + 持续时间轴高度）拟合，遮蔽在字符内擦除轨道并显示曲绘，染色在字符内填色；鬼影与选中框同样按字符几何绘制。点击五形状按钮会自动把类别切回「默认形状」，避免残留字符覆盖基本形状。
- **取消平直模式，改为字体选择**：UI 移除平直模式复选框与背景梯形/去曲线逻辑；新增 `QuickDecoration.Font` 下拉。首项「自动（按字符回退）」，随后枚举 `FontManager.Current.SystemFonts` 的本机字体，并追加免费网络字体候选（Noto Sans/Serif SC/JP、思源黑/宋、霞鹜文楷、得意黑、阿里普惠体、HarmonyOS Sans、MiSans、JetBrains Mono、Fira Code、BIZ UDPGothic、M PLUS 1、Kosugi Maru 等）。每项显示字体覆盖（拉丁/汉字/假名；未知显示“覆盖由字体决定”），未安装网络字体标注「未安装」；显式字体保存在 `ChartNote.VividGlyphFontFamily` → `luma_vivid_glyph_font`，字符/遮蔽均使用所选字体，旧 `VividGlyphStraight` 只作老谱面兼容回退。
- **字号与持续时间轴**：
  - 「字号/整体」接受小数与数字（`ScaleX/ScaleY`，0.05–16x），提示与标签更新为字号语义。
  - 「持续时间轴」两输入框（`HeightStart/HeightEnd`）支持两种写法：`24,1/2` 或 `24.5`、`25,1/4` 或 `25.25`；解析后以终点−起点作为高度拍数（`HeightBeats`），再乘高度缩放。留空/非法恢复默认 1 分度。字号/整体、宽度、透明度仍可数值输入。
- **宽度有序修改**：快捷字号设置新增「有序修改」复选框（`QuickDecoration.WidthOrdered`）；开启后宽度按 4 轨各 1/4（每档0.25轨，共16档，0.25–4轨）四舍五入量化，作用于遮蔽/染色/背景/字符的所有宽度（含缩放后）；`QuickDecorationPreset` 新增 `WidthOrdered/FontFamily`，`Begin/UpdateQuickDecorationPreview` 转传。
- **撤销/兼容与验证**：`VividGlyphFontFamily`/`VividGlyphScaleX` 在 Clone 与 MC 保存往返保留；0.1.37 的 `luma_vivid_glyph_scale/scalex`、染色透明度、自由位置保持不变。桌面 Release 0 警告 0 错误；RmFree.Specs **57 passed / 0 failed**；Android arm64 0 警告 0 错误。UI 实测：快捷面板字体下拉显示本机字体并带覆盖标注，平直模式控件已消失；遮蔽类型仍可选择大写 A 生成字符 A 鬼影（状态“字符「A」”）；宽度有序修改与字号输入控件可见，字号2/宽0.6/透明30可应用。

## wildcanyon.0.1.37 功能 / 修复

- **遮蔽/染色形状选择修复**：快捷面板在类型为遮蔽/染色时隐藏类别/字符预设行，改为显示 5 个显式形状按钮（`VividNotePicker.QuickDecoration.Shape.0..4`：方形/左上/左下/右上/右下），点击直接写入 `style.Direction`；主 `MaskShape.*` 也保留。`BuildQuickPreset` 始终读取当前 `style.Direction`，不再从可能过期的类别预设推断形状。
- **独立缩放轴 / 更大缩放**：
  - `TimelineSurface` 用 `quickDecorationScaleX`、`quickDecorationScaleY` 取代单一缩放值；范围 0.05–16x。
  - `Ctrl+滚轮` 同时改 X/Y；`Ctrl+Shift+滚轮` 只改 Y（高度）；`Ctrl+Alt+滚轮` 只改 X（宽度）。
  - 有序字符取消半格槽字号封顶，基础字号 1.55 轨并按 X/Y 实际缩放，可放大到多格高度；自由/有序背景与遮蔽的宽度/高度也由独立轴控制。
- **透明度选择修复**：
  - 快捷面板新增透明度 15/25/50/75/100% 预设按钮和 0–100 数值输入框（`VividNotePicker.QuickDecoration.Opacity`），另保留「应用字号」统一提交；`quickOpacityValue` 跨类型切换保留。
  - `VividNoteStyle.Normalized` 背景装饰透明度由档位吸附改为 `Math.Clamp(5,100)`；`if (kind !=10)` 的透明度重置改为 `if (kind is not (10 or 31))`，染色保留 `VividOpacity`。
  - `DrawVividTrackDecals` 染色 alpha 改为 `255 * VividOpacity / 100`；鬼影染色/背景透明度同步使用当前样式。
- **平直模式=字符换字体**：`CreateVividGlyphText` 不再改变背景装饰曲线/形状（移除背景梯形收口）；平直模式仅切换字符字体：Latin=`Impact`、假名=`MS Gothic`、汉字=`SimHei`；普通模式 `Segoe UI` / `Yu Gothic UI` / `Microsoft YaHei UI`。背景装饰继续使用画笔曲线/形状。
- **汉字输入**：快捷面板新增 `QuickDecoration.CustomText` 输入框与「转为装饰」按钮；输入任意汉字/假名/字符后按 UTF-16 逐字去重生成「自定义文字」类别预设（简繁日字形均由字体回退支持），预览/放置为背景装饰字符 Note。
- **便捷字号设置**：
  - 新增整体缩放（2.0 等倍数）、宽度（轨单位，留空自动）、透明度（数值/预设）、高度拍号区间输入（起点/终点）与「应用字号」按钮。
  - 高度支持数字或 `小节,分度`：如 `24,1/2` 等价 24.5、`25,1/4` 等价 25.25；取终点−起点作为高度拍数，再乘高度缩放；留空/非法时恢复默认 1 分度。
  - `QuickDecorationPreset` 携带 `ScaleX/ScaleY/WidthLanes/HeightBeats`；`Begin/UpdateQuickDecorationPreview` 接收并实时刷新当前鬼影；`MainWindow` 转传。
- **字符双轴持久化**：`ChartNote` 新增 `VividGlyphScaleX`（默认1），`Clone`/MC `luma_vivid_glyph_scalex` 读写，字符缩放上限提升到 16；渲染用 `Matrix.CreateScale(stretchX,1)` 对墨迹几何做水平拉伸、底边仍贴格线。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **57 passed / 0 failed**（新增 0.1.37 染色透明度/自由几何/汉字字形 X/Y 缩放/平直标志往返）；Android arm64 0 警告 0 错误。UI 实测：快捷面板显式形状按钮出现；Ctrl+滚轮→`X1.1/Y1.1`、Ctrl+Shift→`X1.1/Y1.21`、Ctrl+Alt→`X1.21/Y1.21`；汉字输入「汉字」预览字符「汉」并落盘 `luma_vivid_glyph="汉"`、`glyph_scale≈3.98`、`glyph_scalex≈0.33`、`opacity=30`；字号 2x/宽度1轨/高度 24.5→25.25 落盘宽度 0.5、拍长 1.5。

## wildcanyon.0.1.36 功能 / 修复

- **纵向恢复跟随鼠标、放置吸附小节线**：`ResolveQuickDecorationPlacement` 用 `BeatAtY(pointer.Y)` 取鼠标下的格线拍位并按 `SnapDivision` 四舍五入；不再固定在 `CurrentBeat`。鬼影和落点的底边使用同一 `YAtBeat(beat)`，字形按墨迹边界对齐，因此跟随鼠标的同时始终贴住最近的格线/小节线，无缝隙。
- **快捷装饰颜色**：便捷装饰面板新增 9 个颜色预设（白/红/橙/黄/绿/青/蓝/紫/粉，`VividNotePicker.QuickDecoration.Color.0..8`）与自定义 `#RRGGBB` 输入 +「应用颜色」；写入当前 `style.Color`，背景装饰与染色在预览和落点时都会使用该颜色。
- **类型/形状不再锁死**：快捷「类型」切换同时把主画笔 `style.Kind` 切到 10/30/31 并 `NormalizeState/NotifyChanged`，因此主面板的染色颜色区、背景装饰选项和遮蔽/染色形状按钮同步显示；遮蔽/染色预设列表为方形/左上/左下/右上/右下，主形状按钮与快捷形状下拉都会写入 `style.Direction` 并实时刷新预览。
- **Ctrl+滚轮缩放修复**：有序字符的基础字号从 1.55 轨改为 0.40 轨再按半轨槽宽度封顶，保留可见缩放空间；任意遮罩宽度改为连续 1/4 轨单位（不再每格取整，1.1x 即可见）；`UpdateQuickDecorationPreview` 更新选项时保留鬼影指针位置；遮罩/染色/背景装饰的缩放会改变纵向高度或宽度，字符改变字号。
- **任意放置/平直模式实时生效**：新增 `QuickDecorationOptionsChanged` 与 `TimelineSurface.UpdateQuickDecorationPreview`；切换有序/任意/平直、类别/预设、颜色/形状时，如果鬼影预览已激活，立即更新当前鬼影，无需重新点「预览放置」。任意放置仍允许横向越出轨道，纵向跟随鼠标吸附格线；平直模式仍为去曲线的梯形背景/棱角字体。
- **轨道类重新分类**：便捷放置装饰从面板顶部移到「轨道类」内，并新增子标签：**便捷装饰 / 超界 / 音弧·实验**（`VividNotePicker.TrackTab.0..2`）。`音弧/实验` 收纳 SDVX、1–20K、视距、SV/VSM 预览、16 轨放置等；`超界` 独立放 OOB 设置；`便捷装饰` 放快捷装饰面板。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **56 passed / 0 failed**；Android arm64 0 警告 0 错误。UI 实测：快捷装饰位于 轨道类→便捷装饰；选择染色→红色→右上形状后预览状态为「染色 Note · 有序」，Ctrl+滚轮显示 1.1x；单击时间轴落盘 `luma_vivid_type=31`、`luma_vivid_color=#FF5C68`、`luma_vivid_dir=3`、`luma_vivid_sub=0`、`luma_vivid_subw=2`，拍位 0.5 落在格线；鬼影纵向随鼠标移动。任意/平直切换到激活预览时状态即时更新为「任意 · 平直模式」。

## wildcanyon.0.1.35 功能 / 修复

- **鬼影/成品贴住当前判定线**：
  - `ResolveQuickDecorationPlacement` 不再用鼠标 Y 定位，纵向固定为 `CurrentBeat`（当前红线/判定线）；遮蔽/染色/背景装饰从当前线向上覆盖一个分度格（缩放时改变高度），底部边界正好在 `YAtBeat(CurrentBeat)`。
  - 字符装饰通过 `FormattedText.BuildGeometry` 的墨迹 `Bounds` 对齐：`bottomY - gb.Bottom` 平移，消除字体上升/下降留白导致的可视缝隙；鬼影虚线框底边同样落在判定线上。旧版用已保存 `Beat` 重新渲染时也按墨迹底部对齐。
- **便捷放置装饰类型与模式**：
  - 面板新增「类型」下拉：`背景装饰 / 遮蔽 / 染色`；背景装饰下提供类别（默认形状、大写字母、小写字母、数字、特殊符号、平假名、片假名）与对应预设；遮蔽/染色下类别禁用、预设列表为形状（方形/左上/左下/右上/右下）。
  - **有序放置（默认开启）**：横向按 `keyCount*2` 个半轨槽（4轨=8槽）对齐，槽位夹在轨道内；遮蔽/染色固定半轨宽（2 个 1/4 槽）且 `VividSubColumn` 为槽起点，背景装饰宽度=半轨槽宽，字符按槽宽自动缩小以留在槽内；Ctrl+滚轮有序模式下调整纵向长度（背景/遮蔽/染色）或字号（字符），均不越出所属槽。
  - **任意放置**：开启后取消槽限制，横向随鼠标自由移动，可越出轨道（不受 OOB 开关约束）；纵向仍固定当前判定线。遮蔽/染色以 `BgFreeBounds=true` + 归一化 `BgStartX/BgStartWidth` 存储自由中心/宽度，`VividDecalHorizontalBounds` 优先读取自由坐标；背景/字符同样使用自由归一化 X。
  - 有序/任意复选框互斥且至少一个生效；`QuickDecorationPreset` 新增 `Ordered`/`Straight` 并传入 `TimelineSurface.BeginQuickDecorationPreview(kind, style, glyph, scale, ordered, straight)`。
- **平直模式**：
  - 背景装饰形状：`BgCurveBefore/BgCurveAfter=0`，起始（下）宽度保持槽/设定宽度，结束（上）宽度收为 72%，形成直边梯形/棱角分明的轮廓；`VividCurve=0`。
  - 字符装饰：改用棱角字体（字母 `Bahnschrift` Bold/Black，假名 `MS Gothic`），普通模式仍为 `Segoe UI`/`Yu Gothic UI`；新增 `ChartNote.VividGlyphStraight` 并序列化为 `luma_vivid_glyph_straight`（Clone/往返保留）。
  - 遮蔽/染色本身几何为直线方形/三角形，平直模式下保持不变。
- **新增日语预设**：类别新增「平假名」「片假名」，各 46 个基础假名（あ–ん / ア–ン）。
- **持久化修复**：`MalodyMcSerializer` 对 `VividType 30/31` 且 `BgFreeBounds` 的装饰写出 `luma_bg_sx/ex/sw/ew/free`，解决任意放置的遮蔽/染色保存后丢失自由坐标的问题。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **56 passed / 0 failed**（新增 0.1.35 自由位置遮蔽 Normalize/镜像/MC 往返断言；0.1.34 字形测试补平直标志）。UI 实测：平假名「あ」有序鬼影底边贴当前红线且缩放 1x 时位于半轨槽；任意+平直 A 鬼影位于轨道外、棱角字形并贴线；有序遮蔽鬼影固定半轨宽且底部贴线；状态提示类型/有序/任意/平直与缩放正常。Android arm64 0 警告 0 错误。

## wildcanyon.0.1.34 功能 / 修复

- **Note 选择工具判定范围收紧**：
  - `TimelineSurface.HitTestDisplayedNote` 的垂直命中带从 `±noteHeight`（约 3 倍可见高度）改为 `±(noteHeight/2 + 1px)`，并同步缩短空间查询窗口；长条面身仍按起点/终点的垂直范围完整命中。
  - RM 命中测试同步收紧：头部矩形边距 5→2px，面身/横向连接判定厚度由 `noteHeight*0.9+8` 降至 `noteHeight*0.65+3`，避免放置时误触已有 Note。
- **镜像修复（含三角形状）**：
  - `NoteMirrorEditingService`：Flick 方向左右互换（0↔1，上下不变）；遮蔽/染色三角 `VividDirection` 1↔3、2↔4（方形不变）；16 轨 `VividSubColumn`/`VividSubWidth` 在完整 4×轨道数 的 1/4 槽位网格中镜像起始位置并保持宽度，不再只移动父轨道。
  - `WouldChange` 对遮蔽/染色、左右 Flick、带 1/4 子列/宽度的 Note 始终视为可镜像，修复对称列时镜像看似无效的问题；普通宽 Note/背景/SDVX 既有逻辑保持不变。
- **隐藏小节刻度线开关**：
  - `TimelineSurface.ShowMeasureNumberRail` 控制 `DrawMeasureNumberRail` 与 `DrawMeasureNumber`；关闭后不再绘制轨道左侧的刻度底板、竖线与小节数字，轨道内的章节/分度线不受影响。
  - 设置 → 编辑器设置 → 吸附与视图 新增「隐藏小节刻度线」（`Settings.HideMeasureNumberRail`），切换即刷新并显示状态。
- **便捷放置装饰（鬼影放置）**：
  - Vivid 音符面板新增「便捷放置装饰」区：类别（基础装饰 / 大写字母 / 小写字母 / 数字 / 特殊符号）与预设下拉；基础含遮蔽 Note、染色 Note、背景装饰 Note，字母 A–Z/a–z、数字 0–9、特殊符号 `!@#$%^&*()-_=+[]{};:'",.<>/?\|~\``。
  - 点击「预览放置」（`VividNotePicker.QuickDecoration.Preview`）后进入 `TimelineSurface` 鬼影预览：鼠标移动实时显示半透明遮罩/染色形状、背景装饰形状或字符轮廓；Ctrl+滚轮调整缩放（0.25x–8x，0.25 步进倍率 1.1/次），左键单击在鼠标位置放置一份并继续预览，右键/Esc 退出。
  - 遮罩/染色在 16 轨模式下按点击的 1/4 子列起始并使用当前宽度×缩放；背景装饰/字符自由跟随鼠标 X（归一化到轨道）并按当前分度吸附 Y；底色/透明度/Key 音沿用当前画笔。
  - 字符装饰存为 kind=10 背景装饰 Note，新增 `ChartNote.VividGlyph`、`VividGlyphScale`，序列化为 `luma_vivid_glyph` / `luma_vivid_glyph_scale`，`Clone`/MC 保存往返保留；渲染使用 `FormattedText` 居中绘制（非可玩、导出排除），带虚线鬼影框与选中框。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **55 passed / 0 failed**（新增镜像断言：三角方向、染色方向、Flick、1/4 槽位在 lane3 sub1 保持 width2、字符 scale 往返）。UI 实测：便捷装饰面板可见；字符 A 鬼影预览并单击放置，保存后带 `luma_vivid_glyph:"A"`；遮蔽 Note 快捷放置成功；Ctrl+滚轮显示缩放 1.1x；「隐藏小节刻度线」切换状态正常。Android arm64 0 警告 0 错误。

## wildcanyon.0.1.33 功能 / 修复

- **遮蔽 Note 视觉改为“轨道被扣下一块”**：
  - `TimelineSurface.DrawVividTrackDecals` 的 kind 30 分支不再仅画一个不透明 `SurfaceBrush` 色块（看起来像纯黑贴纸）；先以不透明底色擦除阴影区域下的轨道表面、纵向子轨线、横向节拍线、超界轨道虚线、owner 标记、波形/频谱编辑辅助和底色染色，再把 `chartBackgroundImage` 用与 `DrawChartBackground` 相同的 cover 缩放/居中矩形、裁剪到遮蔽形状重绘一次，露出被遮住的曲绘。
  - 无曲绘或图片未覆盖该区域时，镂空内保持编辑器底色，不再是实心黑色块。
  - 每个镂空形状在基坐标向外扩展约 0.8 屏幕像素（横向按当前透视比例换算），盖住形状边界上的节拍线/轨道线以及相邻遮蔽 Note 之间的接缝线；相邻矩形遮蔽整格渲染后内部无横线，三角形遮蔽只保留形状外轨道线不动。
  - 主轨、自定义宽度、16 轨子列与 OOB 轨道遮蔽共用该路径；OOB 轨道上的遮盖区域同样不显示 OOB 虚线/节拍线。
  - 选中/校验描边仍用原始未扩展形状，保持点击范围与视觉一致；Note 本体在遮蔽之后绘制，不会被镂空遮住。
- **验证**：使用带 `BackgroundFile` 的彩色测试曲绘 + 相邻方格遮蔽 + 四个方向三角形遮蔽 + 染色/Note 的测试谱，实机截图确认：遮蔽内显示与背景连续对齐的彩色曲绘（黄色椭圆/紫红图形/蓝橙条带），相邻方格遮蔽间无横线，三角形边缘无节拍线穿出，染色和可玩 Note 仍正常叠放。桌面 Release 0 警告 0 错误；RmFree.Specs 54 passed / 0 failed；Android arm64 0 警告 0 错误。

## wildcanyon.0.1.32 功能 / 修复

- **4KSP 复制粘贴：SV 与 Note 一起处理**：
  - 移除 `CopyMixedSelection` / `PasteMixedSelection` 中“VSM 剪贴板非空就提前 return”的分支；Ctrl+C 现在同时执行 `MainWindowViewModel.CopyMixedSelection`（选中的 Note / Effect）和 `TimelineSurface.CopySelectedVsmMods`（所选 VSM 标记的 mod），Ctrl+V 同时粘贴两者。
  - `CopyMixedSelection` 生成合并状态（如「已复制 1 个 Note、1 个 VSM mod（1 拍）」）；`PasteMixedSelection` 汇总粘贴结果（如「已在红线位置粘贴 1 个 Note、1 个 VSM mod」），只有 VSM 失败/为空时保留 VSM 的具体状态。
  - `TimelineSurface.CopySelectedVsmMods` 每次调用都会替换/清空 VSM 剪贴板（无论是否有 VSM 标记选中）；因此仅复制 Note 不会再粘贴旧 SV，仅复制 SV 也不会沿用旧 Note。新增 `LastCopiedVsmModCount` / `LastCopiedVsmMarkerBeatCount` / `LastPastedVsmModCount` 供合并状态使用。
  - 选区来自同一次框选（Note 与侧边 VSM 标记同时选中）或各自已有选区；粘贴时 Note/Effect 在红线对齐、VSM mod 按同一红线与复制时的相对拍间隔放置。
- **验证**：UI 框选 1 个 Note + 1 个 VSM 标记（同拍）后 Ctrl+C 状态显示「已复制 1 个 Note、1 个 VSM mod（1 拍）」；Ctrl+V 状态显示「已在红线位置粘贴 1 个 Note、1 个 VSM mod」，保存后谱面 Note 从 1 变 2、VSM mod 从 1 变 2（0 拍与 1 拍各一）。仅复制 Note 时状态只含 Note，不携带旧 VSM。桌面 Release 0 警告 0 错误；RmFree.Specs 54 passed / 0 failed；Android arm64 0 警告 0 错误。

## wildcanyon.0.1.31 功能 / 修复

- **16 轨放置宽度修复与数字选择**：
  - 16 轨「放置宽度」改为直接选择数字 **1–16**（单位 1/4 轨）的下拉框（`VividNotePicker.SubColumnWidthPreset`），隐藏/移除独立的横向拉伸开关；宽度控件在启用 16 轨放置后可用，选择即生效，无需选中 Note。
  - `TimelineSurface.FinishPlacement` 在 16 轨放置开启时总是写入 `VividSubWidth`（不再依赖 `SubColumnStretchEnabled`），`BeginPlacement` 按点击 X 写入 `VividSubColumn`；修复宽度选择后放置无效的问题。
  - 屏蔽/染色宽度选择与 16 轨宽度共用一个数值（`MainWindow.subColumnPlacementWidth` / `trackDecalPlacementWidth` 同步），两个面板控件互相更新。
- **16 轨关闭后已放置的 16 轨 Note 依然生效**：
  - `VividNoteHorizontalBounds`、`DrawVividNote` 不再用 `SubColumnPlacementEnabled` / `SubColumnStretchEnabled` 门控；只要 Note 自身带 `VividSubColumn`/`VividSubWidth`，渲染、点击、框选、移动、Playtest 都按保存的 1/4 子列和宽度处理。全局 16 轨开关只控制之后的放置行为。
  - 轨道遮蔽/染色的自定义宽度本来存于 `VividSubColumn` + `VividSubWidth`，同样在 16 轨关闭后继续生效（OOB 装饰仍占整条 OOB 列）。
- **主轨遮蔽/染色横向错位修复**：
  - 16 轨放置关闭时，遮蔽/染色放置起始子列固定为 0（从当前轨道左边界开始），宽度由当前数字宽度决定（默认 4 = 整轨）；开启时从鼠标点击的 1/4 子列开始。`DrawPlacementPreview` 对 30/31 使用与提交完全相同的 `YAtBeat` 范围、起始子列、宽度和形状，不再出现预览/落点/成品错位。
  - 主轨装饰的形状用同一 cell 的 `left/right/top/bottom`，方向固定不自动翻转。
- **四角三角形与染色形状**：
  - 形状选项为「方形 / 左上 / 左下 / 右上 / 右下」五个：后四个分别是直角在左上、左下、右上、右下角的半格 45° 三角形（`VividDirection=1..4`）。0.1.30 的整格切角形被移除；`VividDirection=5+` 归为方形。
  - `maskShapePanel` 对 **遮蔽(30) 与染色(31)** 都显示；点击形状按钮只修改 `Direction`，不改变当前 kind；切回另一装饰 kind 会沿用当前形状。
  - `VividNoteStyle.Normalized` 对 30/31 保留方向 0..4（修正此前方向被 clamp 到 3 的问题），染色与遮蔽共用同一几何生成器。
- **遮蔽/染色支持 16 轨任意宽度放置**：
  - 开启 16 轨放置后，点击遮蔽/染色画笔可在主轨任意 1/4 子列落点，使用共享的 1–16 数字宽度，可跨任意数量子轨/轨道；关闭时仍按轨道左边界对齐并应用所选宽度。
  - 形状随宽度缩放/裁切，OOB 轨道仍使用整条 OOB 轨道宽度。
- **遮蔽/染色 Key 音对齐背景装饰**：
  - 修正 0.1.30 的覆盖 Note 静音方案：移除 `IsKeySoundSuppressedByTrackDecal` 及 Key 音协调器/试听中的覆盖静音逻辑；`WindowsKeySoundPlaybackCoordinator` 不再跳过 kind30/31，`VividPlaySound=true` 时遮蔽/染色像背景装饰一样在自身起点（长条在终点）发出 Key 音，`VividPlaySound=false` 时自身静音。
  - 面板复选框改为「播放 Key 音（全局：应用到所有遮蔽/染色）」（`VividNotePicker.Decal.PlayKeySound`），与背景装饰的全局 Key 音开关一致；切换写入全部 30/31 装饰，新建装饰沿用当前设置。`PlaytestSession` 仍不把装饰当可玩 Note。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **54 passed / 0 failed**（覆盖形状 0..4 归一化、1/4 宽度+关闭开关后的持久字段、装饰 Key 音开关/序列化、Playtest 排除装饰）；Android arm64 构建；UI 验证了 16 轨数字宽度 6 放置落盘、16 轨关闭后已放置 Note 仍渲染、16 轨关闭时遮蔽落点子列为 0 且宽度 4、四角形状与染色形状面板。

## wildcanyon.0.1.30 功能 / 修复

- **轨道遮蔽 / 染色贴合节拍线**：`DrawVividTrackDecals` 改用与网格线相同的 `YAtBeat` 坐标（不再使用带回弹锚点偏移的 `NoteYAtBeat`），遮盖/染色区域与当前分度格上下边完全贴合，消除与节拍线之间的缝隙。
- **斜切形状补全 / 删除 1/4 形状**：
  - 斜切A/B 从原先只画半格三角形改为**整格斜切形状**：A 切去左上角与右下角两个 45° 三角缺口，B 切去右上角与左下角两个 45° 三角缺口，其余整格填充；三角缺口处保留轨道可见，其余部分遮蔽/染色。
  - 移除「1/4 四角」按钮与绘制；旧工程里的 `Direction=3` 在 Normalize 时自动映射为方形，界面只保留「方形 / 斜切A / 斜切B」。
- **遮蔽 / 染色 Key 音开关**：
  - 面板新增「关闭覆盖 Note 的 Key 音（试听 / 自动播放）」（`VividNotePicker.Decal.MuteCoveredKeySound`，对应 `ChartNote.VividPlaySound=false` 持久化到 `luma_vivid_sound`）。
  - `VividChartData.IsKeySoundSuppressedByTrackDecal` 计算覆盖关系（支持主轨、自定义 1/4 轨宽度、OOB 列）；编辑器 Key 音播放、试听自动播放、手动命中即时音都会跳过被关闭的 Note；`PlaytestSession` 不再把遮蔽/染色当可玩 Note；装饰自身也不发出 Key 音。
  - 选中同一类遮蔽/染色时切换开关会立即应用到选中项，新放置沿用当前画笔设置。
- **遮蔽 / 染色自定义宽度**：
  - 面板新增「宽度(1/4轨单位 1-16)」（`VividNotePicker.Decal.Width`），最小 1 = 1/4 轨，4 = 1 轨，16 = 4 轨；输入即成为当前放置宽度，无需选中 Note。
  - 放置时按点击 X 解析起始 1/4 子列，写入 `VividSubColumn` + `VividSubWidth`；`VividDecalHorizontalBounds` 独立于 16 轨实验开关计算范围，渲染/命中/框选/移动/Key 音覆盖统一使用；OOB 轨道保持整条虚影轨道宽度。
- **16 轨放置宽度方案优化**：
  - 新增预设下拉（1/4、1/2、3/4、1、1½、2、3、4 轨）与自定义 1/4 轨单位输入；宽度控件在启用 16 轨放置后即可用，不再要求先勾选拉伸。
  - 选择大于 1/4 轨的宽度会自动开启「允许横向跨越子轨」；「应用到选中」仅在横向跨越开启时可用且只影响选中项；当前宽度同步到面板并显示状态提示。
- **遮蔽 / 染色拖动预览与移出轨道**：
  - `DrawVividTrackDecals` 在拖动选中项时使用 `previewLaneDelta` / `previewBeatMove` 实时绘制预览，选中轮廓跟随；拖动方向、吸附拍与最终提交一致。
  - 遮蔽/染色不再套用普通 OOB Note 的“必须位于 OOB 段内且启用 OOB”可见性过滤；移入超界列或移到 OOB 段外的工作区列时仍然显示，不再消失。普通 OOB Note 行为保持不变。
- **4KSP 音符窗口版式**：
  - 移除 `Viewbox` 等比缩放宿主，改为固定度量 `Border` 宿主（默认 372×640 DIP）+ 内部 `ScrollViewer` 填充剩余高度；文字、复选框、按钮不再被异常拉伸，滚动条可访问全部内容，底部说明/转换按钮不再被遮挡。窗口仍可拖动/折叠/调整尺寸，缩放时只重排与滚动。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **54 passed / 0 failed**（新增 0.1.30 斜切形状归一化、1/4 轨宽度/Key 音静音覆盖、Playtest 排除装饰等断言）；Android arm64 构建 0 警告 0 错误。实机 UI 验证节拍线贴合、整格斜切形、面板无重叠、宽度 2/4 轨放置、拖动到 OOB 的实时预览与保持可见、16 轨预设选择自动开拉伸。

## wildcanyon.0.1.29 功能 / 修复

- **轨道遮蔽 / 染色（0.1.28 的问题修复）**：
  - 修复 `VividNoteStyle.Normalized()` 把所有非划键 kind 的 `Direction` 归零，导致遮蔽形状永远回到方形的问题；30/31 的拖动范围纳入 `ChartDocument.Normalize()`，拖动长条不再被压成单格。
  - More → 轨道遮蔽新增独立的「方形 / 斜切A / 斜切B / 1/4 四角」按钮与说明；选择遮蔽/染色画笔时如当前为选择工具会自动切到放置工具，直接单击即可放置；再次单击/拖动时优先作为叠层放置，不被已有 Note 抢走，也不会被重复判定拒绝。
  - 单击按当前 Snap 分度覆盖一整格；鼠标向上/向下拖动均生成遮蔽/染色长条。主轨支持任意 1–20K；超界轨道的单击/拖动走同一套整格/长条逻辑，并写入可持久化的 `OverflowColumn`。
  - `DrawVividTrackDecals` 先画染色再画遮蔽，使遮蔽必定盖住底板/小节线/网格/频谱图/超界虚影；超界轨道整体染色保持在虚线轮廓与标签下方；绘制尊重隐藏分组与 OOB 段可见性；选中装饰显示轮廓。
- **收藏夹菜单与页面**：
  - 谱库首页保持现有工程目录层级，并在最上方增加一个整行大「收藏夹」导航卡（显示收藏工程数与谱面数，不展开小列表）；单击或「打开收藏夹」进入收藏夹页。
  - 收藏夹页使用与曲库相同的带图工程大卡片（可展开谱面），不再把收藏夹容器压扁成一张聚合卡或把内部工程变成小目录；`DesktopChartLibraryService` 对 `收藏夹/<分类>/<工程>/...` 按工程层分组；空分类仅显示空占位卡。
  - 谱库页（原「未分类工程」按钮改为「谱库」）只显示未分类工程和顶部收藏夹菜单；工程右键移动/加入收藏夹继续可用；虚拟收藏夹卡不参与删除/重命名右键菜单。
- **超界 Note 保存后回到主轨**：
  - 根因是 `ChartNote.Clone()` 未复制 `OverflowColumn`，保存前快照与撤销快照都会丢失它；现已补齐，规格测试改为先 Clone 再序列化/反序列化。
  - `ApplyWorkspaceColumn` 对 4KSP 工作区内任意 ±8 超界列都持久化为 `OverflowColumn`，即使超界段之后被移动也不会掉回主轨草稿。
- **超界轨道复制 / 粘贴重做**：
  - 行内按钮改为「复制轨道」，复制该轨道的范围、整体染色、以及落在该轨道范围内的全部 Note / 遮蔽 / 染色（跨越段边界的对象按范围裁剪）；「轨道粘贴（当前红线位置）」把整条轨道与内容放入当前 `timeline.CurrentBeat`，保持同侧向、同轨道位置，写入新段落和偏移后的 Note（一次撤销）。
  - 粘贴后的段落/音符/遮蔽/染色可继续编辑并随谱面保存。
- **16 轨宽度放置**：
  - 「放置子轨宽度(1-16)」输入合法数值即更新当前放置宽度，不需要先选中 Note；新放置的 Note 自动写入 `VividSubWidth`（以及子列），不再只修改选中对象；单独的「应用到选中」按钮保留批量修改用途。
  - 宽度输入框随「16轨放置 + 横向跨越子轨」开关启用；主窗口同步当前宽度到面板，状态栏提示当前放置宽度。
- **宽体音符任意位置可选中**：
  - `VividNoteHorizontalBounds` 统一按实际渲染顺序计算（跨轨宽度 → 16 轨子列 → 子轨拉伸，子轨逻辑仅在对应实验开关开启时生效）；`DrawVividNote`、点击命中、`GetNoteBounds`（框选/面尾判定）共用该范围。
  - `HitTestDisplayedNote` 对所有 4KSP 非背景 Note（含铺满多轨的 bumper / 长 bumper / 子轨拉伸 / 超界列）最终按渲染水平范围命中，修复点击宽体非首轨区域选不中的问题。
- **验证**：桌面 Release 0 警告 0 错误；RmFree.Specs **53 passed / 0 failed**（新增 0.1.29 遮蔽/染色保存/形状与收藏夹工程层级断言）；Android arm64 构建；实机 UI 验证点击/拖动遮蔽、OOB 遮蔽/染色、宽体右半点击、16 轨宽度 3 放置、OOB 整轨复制粘贴、收藏夹大卡进入带图工程页。

## wildcanyon.0.1.28 功能 / 修复

- **轨道遮蔽/染色 Note（Luma-only，禁止导出）**：新增 `VividType 30` 轨道遮蔽、`VividType 31` 轨道染色；More 页新增「轨道遮蔽」「轨道染色」按钮。单击按当前 Snap 分度放置一整格；`VividDirection` 选择形状：0 方形、1 两方向斜切 45° A、2 斜切 B、3 四方向四角斜切。主轨与超界列都支持（超界写 `OverflowColumn`）。`TimelineSurface.DrawVividTrackDecals` 在网格/背景/频谱/超界虚影之后、Note 之前绘制：遮蔽用不透明 SurfaceBrush 盖住该格（轨道/小节线/底板/频谱图消失），染色用当前颜色半透明叠加；`DrawVividNote`、PlaytestSurface 跳过这两类装饰，导出被阻止。
- **超界轨道整体染色**：`VividOobTrack.TintColor`（JSON `tintColor`），OOB 行新增 `#RRGGBB` 输入；`DrawOobGhostLane` 对整个 OOB 段填充半透明染色。
- **收藏夹分层视图**：新增曲库作用域 `unclassified / favorites / all`，头部新增「未分类工程」「收藏夹」两个入口；默认只显示未分类工程（不再把收藏夹与项目目录混在一起），点「收藏夹」只显示收藏夹目录；新建收藏夹后自动切到收藏夹视图。
- **超界 Note 保存回主轨修复**：`WindowsProEditorCommand.ApplyWorkspaceColumn` 在 4KSP 中把非主轨列映射为持久化 `OverflowColumn`（而不是仅编辑器 `DraftColumn`）；保存/加载后保留 `luma_oob_col`，移动回主轨时清空 `OverflowColumn`。
- **OOB 轨道复制/粘贴重做**：复制某条 OOB 段后，点击顶部「轨道粘贴（当前红线位置）」，在当前 `timeline.CurrentBeat` 处粘贴同侧向、同位置、同时长的段；原行内粘贴同步改为该行为。
- **16 轨放置宽度**：子轨宽度输入与「应用到选中」改为同时设置当前放置宽度；`OnSubColumnWidthRequested` 更新 `subColumnPlacementWidth` 并让之后新放置的 Note 自动带 `VividSubWidth`；有选中时仍同步应用到选中。
- **宽体 Note 点选修复**：`HitTestDisplayedNote` 增加渲染水平范围命中（`VividNoteHorizontalBounds`，含宽度跨轨、子列、子轨拉伸），点击宽体任意部位都能选中。
- **验证**：Luma 0.1.28 桌面构建 0 警告 0 错误；RmFree specs 51 passed（含 OOB column 持久化断言）。

## wildcanyon.0.1.27 功能 / 修复

- **收藏夹目录化**：新建收藏夹统一创建在 `<工作目录>/收藏夹/<名称>/`，工程移动后成为 `收藏夹/<名称>/<工程>/`；曲库按 `收藏夹/<名称>` 聚合谱面为一个收藏夹卡片。保留对旧版顶层收藏夹的识别/迁移兼容（旧顶层空目录仍可作为目标）。
- **修复加入收藏夹无反应**：谱面右键与歌曲工程/收藏夹卡片右键的「加入收藏夹 / 移动」都会枚举 `收藏夹` 下的收藏夹（以及旧版顶层收藏夹），点击后移动整个工程目录并刷新、显示状态；空收藏夹也能出现在目标列表。
- **OOB 超界轨道增强**：
  - `VividMeasurePoint.TryParse` 支持小数线号：`24.5` 与 `24,1/2` 等价（均指向标尺 24.5 = 内部拍 23.5），也支持 `24,0.5`；规范显示仍为 `24,1/2`。
  - 每条超界段新增「复制」「粘贴」「拉伸×2」「缩短/2」按钮；粘贴会在当前段末尾之后插入同位置、同时长的副本；拉伸保持起点、按倍率调整终点。
  - 列表文案更新为支持小数示例。
- **16 轨任意横向拉伸**：新增 `VividChartData.SubColumnStretchEnabled`（`subColumnStretch`）与 `ChartNote.VividSubWidth`（`luma_vivid_subw`，1..16 子轨宽度）；轨道面板在 16 轨实验中增加「任意 note 可横向拉伸跨子轨」开关与「子轨宽度(1-16) / 应用到选中」。Timeline 与 Playtest 按起始子列 + 子轨宽度渲染；开启拉伸或存在子列宽度时同样禁止导出。
- **验证**：OOB 规格增加小数等价断言；Luma 0.1.27 构建/规格测试通过；Android 构建通过。

## wildcanyon.0.1.26 功能 / 修复

- **收藏夹（原“文件夹”）**：新建的收藏夹目录写入 `.lumachart-collection` 标记；即使还没有谱面也会以空收藏夹卡片显示，不再因为空目录被过滤而“找不到”。谱面卡片右键「加入收藏夹 / 移动」与歌曲工程/收藏夹卡片右键「加入收藏夹 / 移动」都提供目标收藏夹列表，不再只依赖谱面行右键；支持新建收藏夹并移动、重命名、删除、打开目录。移动对象仍是整个歌曲工程目录，保证音频/封面一起移动。
- **导入 MCZ 类型检测**：`ChartArchiveImportService.InspectArchive` 在解压前检测 `.vsc`（4KSP）、mode 7 `.mc` 的 Free RM 音符（`x/w` + 类型 0/5/7/2048，mode7RM）、mode7 其他、普通 Malody Key、osu!；导入状态栏先显示检测结果，`ArchiveImportDialog` 结果页也显示检测摘要。4KSP MCZ 进入既有 4KSP 导入流程。
- **4KSP 实验 16 轨放置**：轨道面板新增「实验：16 轨放置（每轨再分 1/4，开启后不能导出）」；`ChartNote.VividSubColumn`（-1 默认居中，0..3 子列）持久化到 MC（`luma_vivid_sub`），`VividChartData.SubColumnPlacementEnabled` 持久化到 `_luma_vivid.subColumnPlacement`。编辑时间轴绘制 1/4 细线，点击放置时按 X 计算子列，Note 渲染为 1/4 轨宽；PlaytestSurface 同步按子列绘制，自动游玩仍走原轨道判定。启用后 `ExportVividMczAsync` 与含子列位置的谱面会被阻止导出并提示。
- **验证**：Luma 0.1.26 构建通过（0 警告 0 错误）；RmFree specs 51 passed。GUI 新增收藏夹空卡片/移动菜单与 16 轨面板未做自动化点击测试。

## wildcanyon.0.1.25 功能 / 修复

- **谱面文件夹管理**：曲库页头部新增「新建文件夹」；文件夹右键菜单新增「重命名文件夹…」「在文件资源管理器中打开」，保留原有删除（回收站）；谱面右键菜单新增「移动到文件夹」子列表与「新建文件夹并移动…」。移动的是谱面所在的整个歌曲/工程文件夹（.mc、音频、封面等一起移动），目标重名、目标位于源文件夹内部、或工程有打开中的标签页时会拒绝并提示。
- **MalodyV 插件下载页**：曲库页新增「MalodyV 插件」入口，谱面信息里的按钮也改为「MalodyV 插件」；原「播放背景视频」插件帮助页合并为统一的 MalodyV 插件页，同时说明背景视频同步与 4KSP Bumper 顶层修复，提供下载插件 DLL、自动安装/更新、选择 MalodyV 文件夹、打开目录/说明、复制说明与状态检测（附带版本、已安装版本、是否一致）。
- **Bumper 顶层补全**：修复对象池复用：插件的 Bumper 渲染器被提升到 30000 后，池化成 Hold 头时仍保留 30000，与 Bumper 同序导致右侧 Bumper 仍被盖。插件现在跟踪被提升的 renderer，每帧对不再属于 Bumper 的 renderer 恢复原始 sortingOrder/sortingLayer；Bumper 仍提升到 30000（精确 Kind 路径 + 宽高兜底）。
- **验证**：Luma 构建 0 警告 0 错误；RmFree specs 51 passed；插件 0.1.25 构建通过。

## 插件 0.1.25（随 Luma 0.1.24 包更新）

- **Bumper 顶层修复补全**：0.1.24 的像素/宽度识别在用户测试中仍有少量 Bumper 被长条头压住（`sync-debug.log` 显示原生长条头 `AGnote.png` 的 sortingOrder 为 208，而 Bumper 提升到 102/106 仍低于长条头）。0.1.25 改为通过 `PlayNoteKey.szw` 直接读取 `NoteVivid.Kind`，精确识别 `NoteSp`、`MineNoteSp`、`SpecialNoteSp` 三种 Bumper，并把其 head/body/tail 的 sortingLayer 设为长条层、sortingOrder 设为 30000，确保高于长条头 208 和长条体；宽高启发式保留为编辑器/非 PlayNoteKey 场景兜底。
- **文件层结论（VSC）**：MalodyV 的 VSC 行仅 `time,type,lane,extra`，没有 z-order/layer 字段；Bumper（type 1/7/8，`NoteSp` 系列）与 Hold（type 2）的层级由引擎按 `VividNoteKind` 固定分配，修改行顺序无效。纯文件层若要避免遮挡，只能改变玩法/外观（如把 Bumper 拆成普通单键、或切分/错开长条），这些会改变判定或长条完整性。无损保留 Bumper 与长条只能说由皮肤/插件改变排序层。

## wildcanyon.0.1.24 修复 / 优化

- **确认根因**：用户 MalodyV 编辑器截图显示 4KSP 长条为带白色描边/橙色端头的竖条，Bumper 与长条同拍时被长条头和长条体完全盖住；同时间戳行顺序（0.1.23）不能改变该层级，因为 MalodyV 的 4KSP 渲染按类型/图层决定。
- **MalodyV 插件适配**：`LumaVideoSync.Plugin` 新增 `BumperLayerBehaviour`（每帧 LateUpdate 扫描 `SpriteRenderer`）：测量长条 body 的宽度得到单轨宽度，将宽约 2 轨、短高度的 Bumper 头像素提升到长条同一 sortingLayer 的最高排序 +100，并统一到长条所在 sortingLayer；长条体（竖向高宽比 >1.6）不动。游戏与 MalodyV 4KSP 编辑器的 sprite 渲染都走该逻辑；诊断输出 `bumper-layer` 到 `BepInEx/plugins/LumaVideoSync/sync-debug.log`。
- **安装**：新插件已尝试覆盖 `BepInEx/plugins/LumaVideoSync/LumaVideoSync.Plugin.dll`（旧文件备份 `.backup-20261219_2320`）；MalodyV 正在运行，需完全退出后重启才会加载 0.1.24 插件。
- **导出**：保留 0.1.23 的 `SerializeVsc` 同时间戳 Bumper 优先排序；但最终显示层级由插件保证。

## wildcanyon.0.1.23 修复 / 优化

- **MalodyV 4KSP Bumper 层级适配**：`VividChartData.SerializeVsc` 的同一时间戳排序由「长条在前、Bumper 在后」改为 **BPM → Bumper（type 1/7/8）→ 普通单键 → 长条（type 2）**。MalodyV 4KSP 对同一时间戳内先写出的行绘制在更上层，旧顺序使长条头压在 Bumper 上；新顺序让 Bumper 始终盖在长条上（含 2 轨 Bumper、严格 Bumper、Mine Bumper）。
- **工程文件适配**：已用同一规则重排 `D:\Niflheimr - wildcanyon.mcz` 的 `0/encore.vsc`（82 个同时间戳分组），生成 `D:\Niflheimr - wildcanyon - MaV bumper-top.mcz`；原工程已备份为 `D:\Niflheimr - wildcanyon.mcz.bak-0.1.22`，MalodyV 已导入谱面目录的 VSC 也已更新并保留 `encore.vsc.bak-0.1.22`。
- **验证**：规格测试 51 passed；测试用例改为构造 hold 先于 bumper 的文档顺序并断言导出后 bumper 行在 hold 行之前。

## wildcanyon.0.1.22 修复 / 优化

- **视距改为「视角升高 + 拉远」透视（默认）**：不再是简单的前后/上下伸缩。`VividChartData.ViewDistanceProjectVertical/UnprojectVertical` 将近判定线的线性距离按 `span*q/(1+k*q)`（`k=0.65*percent/100`）压向地平线，正值越大远端拍距越密、同屏看到更多拍；负值靠近放大（`2^(-percent/100)`）。`ViewDistancePerspectiveScale(percent, progress)` 让轨道、轨道线、小节线横线、OOB 虚影轨道框以及每个 Note 随其屏幕 Y 向轨道中心收窄/等比缩小（`TimelineSurface.PerspectiveScaleAtY`、`FillPerspectiveQuad`、`DrawPerspectiveTrackLine`、`DrawVividNote` 透视变换），形成梯形跑道 + 高处更小的视角效果。指针/碰撞通过 `PerspectiveUnscaleX` 反向换算。`ViewDistanceMode=Scale` 复选框仍保留旧版整体缩放轨道。
- **HS（音符流速）**：`EditorScrollPreviewMap` 解析原生 timing `hs`（从事件到下一事件，0 忽略、支持负数），`NotePositionAtBeat = PositionAtBeat * HsAtBeat`；编辑时间轴网格/判定线仍用轨道流速，Note 用自身 HS 坐标（与 Malody「轨道流速 × 音符 hs」一致）；命中查询窗口按最小 |HS| 自动扩大。
- **sign / showbar（小节线）**：解析原生 `sign`（每 n 拍一根小节线，默认 4）与 custom `showbar`（0 隐藏/1 显示）；编辑时间轴开启 SV/VSM 预览后按 `BarSegments` 逐段重绘小节线并隐藏/恢复，不再固定 4 拍。
- **VSM `beat` / 着色器预览**：`EditorScrollPreviewMap` 保留解析后的 `VsmChart`，提供 `EvaluateVsmAtBeat`；编辑页新增 VSM `beat` 水平抖动（公式与 PlaytestSurface 一致）、Note `notealp` 透明度、`noterot` 旋转、`yoffset`+`wave` 纵向偏移；`TimelineSurface.DrawEditorVsmOverlay` 叠加 `wflash`/`fx_red`/`gray`/`fx_contrast`/`fx_hue_saturation`/`fx_hue_hue`/`vig`/`static`+`glitch`/`fx_film` 等屏幕着色器近似效果（与 PlaytestSurface 同公式，额外加入饱和度/色相近似）。
- **验证**：RmFree specs 51 passed；Perspective +100% 截图确认梯形收窄跑道、远端拍距压缩和轨道宽度底部不变；隔离 profile 选项与 VSM/HS/sign 状态通过核心测试。

## wildcanyon.0.1.21 修复 / 优化

- **视距大小改为远近景（默认）**：不再整体缩小轨道宽度。`ViewDistancePercent` 正值 = 离远看（同样屏幕高度看到更多拍、拍距纵向变密、Note 高度按 0.45 次幂略缩小、轨道横向宽度保持不变）；负值 = 靠近看（拍距更疏、Note 略大）。因子：`2^(-percent/100)`（+100% 拍距减半、+200% 到 1/4、-100% 加倍），Note 高度缩放夹在 0.55..1.45。
- **旧版整体缩放保留为可选项**：`VividChartData.ViewDistanceMode`（`perspective` 默认 / `scale` 旧版）持久化到 `_luma_vivid.viewDistanceMode`；面板「轨道类 → 4KSP 实验功能」新增「旧版：视距整体缩放轨道（可选）」复选框，开启后恢复原横向缩放行为（轨道宽度 × max(0.2, 1+percent/100)）。旧文件无该字段时默认 perspective。
- **编辑器内 SV / VSM 效果选项**：新增全局设置「编辑器内实现 SV 及 VSM 效果」，同时出现在 4KSP「轨道类」面板和「设置 → 编辑器设置」，保存到 `%LocalAppData%/LumaChart Studio/Avalonia/editor-scroll-effects.json`。开启后：
  - 原生 timing 的 `Scroll`（SV）和 `Jump` 通过 `ScrollSpeedMap + JumpOffsetMap` 生效（-100 下限保留倒流/跳转）；
  - 4KSP 的 VSM 在原生滚动坐标之上叠加 `VsmScrollMap`（scrollspeed/velocity，含重复/缓动/代理求值），与 `PlaytestSurface` 使用同一套坐标；
  - 编辑时间轴的网格、Note、长条、判定线、命中测试/拖动/指针反向映射统一改用 `EditorScrollPreviewMap` 的滚动坐标（`TimelineSurface.YAtBeat/BeatAtY/NoteYAtBeat`，缓存按 `session.ChangeSerial` 失效；指针 BeatAtY 用局部斜率牛顿反解，倒流/跳变时回退线性猜测）；
  - 关闭时完全保持原线性时间轴；非滚动类 VSM 效果不改变滚动坐标。
- **验证**：RmFree specs 51 passed / 0 failed；桌面/Android/插件 0.1.21 构建；透视视距 +100% 截图确认拍距减半而轨道宽度不变；隔离 profile 启用 SV 选项与 VSM `scrollspeed 0.5` 截图确认编辑页生效。

## wildcanyon.0.1.20 修复 / 优化

- **超界轨道内：小节线 + 轨道框；超界轨道外：不画任何东西**：`TimelineSurface.DrawGrid` 改为按有效区域 `BuildGridLineSpans` 逐段绘制横线：常规轨全高 + 每条用户超界段自己的列宽和拍范围内；未配置的虚影列位置和段外区域不再出现横线/轨道框。
- **线号范围错乱（输入 5→7 跑到 17–25）**：根因是 0.1.19 将输入当作 4/4 小节号并乘以 4（5→内部拍16，标尺显示17；7→内部拍24，标尺显示25）。0.1.20 的 `VividMeasureLine`/`VividMeasurePoint` 改为与时间轴标尺 1:1 的 1 基线号：`storedBeat = (Line - 1) + Numerator / Denominator`；`5→7` = 内部拍 4→6（标尺显示 5→7），`32,1/4` = 内部拍 31.25。0.1.19 保存的 v2 `startPoint/endPoint` 在读取时按新语义重新换算（自动把 5..7 修回 4..6）。
- **1–8 是位置，不是数量**：`VividOobTrack.Columns` 改为 `Position`（1..8）。左侧位置 N = 列 `-N`，右侧位置 N = 列 `KeyCount + N - 1`；第1轨最靠近主轨，第8轨最远。一条段只画所选位置的一条虚影轨道/一个轨道框，需要多条轨道请分别添加不同位置的段。持久化 `oobTracksVersion: 3`，写入 `position`（同时保留旧 `columns` 键镜像为位置值，读取优先 `position`）。
- **背景装饰「恢复放置点」/「恢复原始」**：新增两个事件按钮。`恢复放置点` 把选中背景的全部节点中心与宽度恢复到放置锚点（超界背景=所在虚影列中心与 1 列宽；常规=原轨道区域），保留曲线；`恢复原始` 对超界背景使用自身虚影列中心/列宽并清曲线和宽度默认，修复原来把中心写死 0.5 导致超界背景跳到主轨中间的问题。
- **背景中心/宽度手动输入 + Note 整体宽度**：背景面板新增 `中心X%`、`宽度%` 输入框和「应用」（Enter 也可提交，校验 2–400% 与当前超界可编辑中心范围）；调色板顶部新增 `Note整体宽度（1–4轨）` 输入 +「应用到选中」，批量修改所有选中 Note（普通/长条/bumper/flick/EX 改 `VividWidth`，SDVX/Arc/天键改 `SdvxWidthLanes`，背景装饰同步改全部节点宽度、保留中心与曲线）。
- **验证**：RmFree specs 49 passed / 0 failed；桌面/Android/插件 0.1.20 构建；UI 与打包验证见交接摘要。

## wildcanyon.0.1.19 修复 / 优化

- **超界区域小节线 / 虚影轨道**：`DrawGrid` 的小节线和拍线横线改为从 `geometry.GridLeft` 画到 `geometry.GridRight`，超界列内与超界区域外都恢复完整横线；虚影轨道和遮罩仍严格只画在用户配置的段范围内。
- **超界轨道按小节线添加（不再默认全轨道）**：删除旧「左/右虚影轨 + 显示拍范围」自动生成全轨道段的入口和 `FromJson` 兜底迁移；新面板中启用超界后不会自动出现任何轨道，必须填写起点/终点小节线并点「＋添加超界段」。输入格式 `小节,拍内位置`（4/4，小节从 1 起）：`32,1/4` = 第 32 小节 1/4 位置 = 内部拍 125，`32` = 第 32 小节起点 = 内部拍 124；支持全角逗号。无效格式、终点不晚于起点、重复段均不写入。
- **持久化**：`_luma_vivid` 增加 `oobTracksVersion: 2`，每段保存 `start/end` 精确拍值和 `startPoint/endPoint` 原文（规范化分数）；`MalodyMcSerializer` 保存/读取往返测试通过。旧版自动生成的 0..32 全轨道段（无版本标记）在读取时清除；版本 2 中用户显式添加的 0..32 段保留。
- **超界背景装饰**：去掉渲染时把节点 X 强制固定到虚影列中心、曲线清零的逻辑；`ChartDocument.Normalize` 对超界背景使用该虚影列中心和 1 轨宽度作缺失值兜底，保留用户节点 X/宽度/曲线，并把自由坐标范围扩到实际超界列。背景中心 X 滑块范围随超界列数扩展，中心/宽度/形状预设修改可实时作用于选中背景；形状预设对超界段以当前中心为锚点，不再跳回常规轨。
- **视频插入界面与插件**：「谱面信息 → 背景视频」新增提示文字与「插件/帮助」按钮，明确仅插入视频不等于 MalodyV 原生同步播放；新帮助窗口说明 Luma 保存/导出生成 `info.asm` + `info.json` + `mode_ext.skin` + 对齐视频的流程，并可自动检测/手动选择 MalodyV 目录安装或更新随程序附带的 `VideoPlugin/LumaVideoSync.Plugin.dll`，提供打开插件目录、打开帮助文档、复制说明。插件版本 0.1.19，同时修复 `DebugLogPath` 从未初始化导致 `sync-debug.log` 不写入的问题。
- **验证**：RmFree specs 49 passed / 0 failed；桌面 0.1.19、插件 0.1.19 重新构建；UI 冒烟验证 OOB 小节线增删、非法值拒绝与视频帮助对话框。

## wildcanyon.0.1.18 修复 / 优化

- **Malody 小偏移**：视频插件 seek 容差从 150ms 收紧到 **40ms**、冷却 0.5s→0.3s；仍用 `ChartPlayer.IsPlaying || bso.IsPlaying` 判定，`bso.Time` 为唯一时钟；sync-debug.log 持续记录状态与时间。需重启 MalodyV 加载 0.1.18 插件。
- **超界区域小节线**：`DrawGrid` 的横线（小节/拍线）从 `geometry.GridLeft..GridRight` 改为 **`geometry.TrackLeft..TrackRight`**，不再延伸到虚影列；超界列只保留 `DrawOobGhostLanes` 在配置拍范围内绘制的虚影轨道与遮罩，未配置段区域无小节线。
- **超界段编辑体验/拍位**：段列表控件加宽（侧 84、列 100、起止拍各 76、MinHeight 32），不再裁字；起止拍改为 Enter/失焦提交（避免逐字输入把中间值写入文档）；增加“0 基拍位，小节=拍/4+1”的说明，避免把时间轴小节号与字段拍位混淆。
- **超界背景装饰**：渲染背景 Kind10 且 `OverflowColumn != 0` 时，强制把本地节点副本的 X 全部固定为 `(OverflowColumn+0.5)/KeyCount`、曲线设 0，并强制 `BgFreeBounds` 裁剪，保证在虚影列上是竖直矩形；即使历史数据中节点 X 被改偏也不会显示成斜线/折线。
- **验证**：RmFree specs 46 passed / 0 failed；桌面 0.1.18、Android 13019 重新构建并重打包；视频插件 0.1.18。

## wildcanyon.0.1.17 修复 / 优化

- **Luma 对得上但 Malody 有偏移**：在 0.1.16 单位修复与 seek 冷却基础上，插件用 `ChartPlayer.IsPlaying`（字段 `szd`，游戏谱面时钟）+ `bso.IsPlaying` 的 OR 作为同步开关（此前只依赖音频适配器 `bend`，在 FMOD 后端可能始终 false，插件实际未同步）；同步时 `VideoPlayer.Play()` 并按 `bso.Time` seek。插件写入 `<插件目录>/sync-debug.log` 记录 `state ready/chartPlaying/audioPlaying/time/len/vp` 及首次 sync 行，便于再次排查。
- **特殊音效组合放置后变一个**：新建音弧（FinishSdvxDrag）、FX 大音符、续画/折线追加段（CreateSdvxChainSegment）原先只写 `SdvxEffect` 未写 `SdvxEffectMask`，选中新音符回填面板时由旧单效果字段回退成 0/单 bit。现在全部创建路径写入 `SdvxEffectMask = style.EffectiveSdvxEffectMask` / 继承父音符 mask，组合不再丢失。
- **移动端 UI 优化**：`VividNotePalette` 按钮统一最小高度 32、圆角 6、选择按钮触控内边距 10×5（标签 13pt），面板宽 360、内宽 350、最大高 640、间距增大；按钮用 WrapPanel 自适应换行。
- **多条超界轨道段**：新增 `VividChartData.OutOfBoundsTracks`（`List<VividOobTrack>`：Side=-1/+1、Columns 1..8、StartBeat、EndBeat，持久化 `oobTracks`；旧 Left/Right/Start/End 自动迁移为段）。面板轨道类新增「＋左超界段」「＋右超界段」，每条段可编辑侧、列数、起止拍、删除；`GetWorkspaceColumnRange/GetGeometry` 取左右最大列数；`DrawOobGhostLanes/DrawTrackMask/OobGhostRanges` 按每条段的拍范围绘制；`TryFindOobTrackAt/IsOobNoteVisible` 按段判断列与拍，范围外隐藏轨道线与超界音符；放置时按段拍范围校验。可同时创建多个段，支持同拍多键（超界音符不参与常规重叠校验）。
- **超界背景装饰变折线**：`ChartDocument.Normalize` 对 Kind10 且 `OverflowColumn != 0` 强制 `BgFreeBounds=true`（避免 X 被夹回 0..1 造成一端在轨道外、一端在轨道内的斜线）；fallback 中心/宽度除以 `KeyCount`；背景拖放/四点形状创建按 `x*KeyCount` 计算 `OverflowColumn` 并取消草稿，保持超界 X 与节点形状为竖直矩形。
- **验证**：RmFree specs **46 passed / 0 failed**；视频插件 0.1.17；桌面/Android 构建发布见下。
## wildcanyon.0.1.16 修复 / 优化

- **MalodyV 背景视频卡住**：插件修复 `bso.Length` 缺失/异常时把毫秒误判为秒，导致目标时间超过视频长度而被钳到片尾/0；现在默认按毫秒，仅当 Length 在 0.5..1000 之间才按秒，并对异常大值再除以 1000 兜底；seek 容差 150ms、同一视频 0.5s seek 冷却，避免每帧 seek 卡死；仍然只在音频确实播放时同步，不主动 Pause。插件版本 0.1.16，需重启 MalodyV。
- **特殊音效改为单一多选叠加**：移除「特殊音频效果」单选下拉与「叠加效果」附加下拉的替换关系；现有面板是效果按钮组（WrapPanel），每个按钮直接切换 `SdvxEffectMask` 的一个 bit（选中高亮 `ApplyChosen`），当前组合实时显示在说明行；「清空全部效果」清空 mask。`NormalizeState` 重建按钮时按掩码高亮，解决下拉永远不变与选中状态不明确。
- **标签页分类**：4KSP 面板改为三标签：`标准note`（单轨单键、长条、bumper、严判bumper、单轨地雷、bumper地雷 = UsablePresets 六项）；`其他note`（顶部重复显示六项标准note + 全部其他 kind：划键/EX/背景装饰/自定义宽度严判地雷等）；`轨道类`（SDVX 音弧/FX、Arc、天键、超界实验、1-20K、视距滑块）。标签按钮用 `ApplyChosen` 高亮。
- **任意音符超界放置增强**：超界列上限 4→**8/边**（UI 0–8 轨、`_luma_vivid` clamp 8、geometry/range clamp 8）；修复显示拍外仍有超界轨道：`DrawLaneLines` 只画常规轨道全高线，`DrawTrackMask` 的虚影列只填配置拍范围，`DrawOobGhostLanes` 仅画范围；`IsOobNoteVisible` 过滤范围外/关闭时的超界音符（含 Arc 渲染列表、背景组与普通绘制）；`ChartValidator` 中 `OverflowColumn!=0` 音符不参与常规重叠与天键重叠，可多键叠加；新增 `ViewDistancePercent`（-200..200）滑块，`GetGeometry` 用 `1 + percent/100`（最低 0.2）缩放 `gridLaneWidth` 后再按总列数约束，`OnVividViewDistanceRequested` 写入图表设置。
- **背景装饰**：通过超界放置创建时支持 `OverflowColumn`、`BgFreeBounds=true`、自由 X 节点与拍范围拖拽，可在虚影列显示；原有节点/形状/曲线编辑保留。
- **1-20K 音弧/Arc 修复**：`SnapSdvxX(style, rawX, keyCount)` 改为每轨 2 个半轨槽（`2*KeyCount`，4K=8、8K=16、20K=40），超界时左右各延一轨的槽；`SdvxXIsOnSlotGrid/ResolveSdvxHorizontalMove` 同步按 KeyCount 步进；音弧/天键/大音符的宽度、命中半宽、拖放预览全部改用 `widthLanes / KeyCount * trackWidth`；新建弧/续画段的 Lane 由 `centerX * KeyCount` 计算；SDVX 大音符左右半区为 `0` 与 `KeyCount-2`。 
- **验证**：RmFree specs **46 passed / 0 failed**；桌面/Android 构建及重打包见部署记录。
## wildcanyon.0.1.15 新增 / 修复

- **背景视频不显示**：上版视频同步插件在音频未就绪/暂停时会主动 `VideoPlayer.Pause()`；若音频状态判断与实际不一致就会让视频永久停住。现在插件保留皮肤自身 Play/Pause 行为，仅在 `ChartPlayer.szb` 已加载且确实在播放时执行 `VideoPlayer.Play()` + 偏差 seek，并把首个同步日志写为 `Luma video synced to chart audio...`。需要在 MalodyV 中重启一次加载 0.1.15 插件。
- **颜色随意选择**：4KSP 的 SDVX/Arc/天键面板新增自定义色号输入框（`#RRGGBB` / `#AARRGGBB`）与可展开 `VividColorRing` 色彩环（外环色相 + 内方块饱和度/明度）；普通音符原有色彩环与自定义色保留。选择结果写入 `VividNoteStyle.Color`，不受自染色/固定预设限制。
- **Arc 曲线按段落独立**：续画/点击新增的每个 Arc 段使用当前调色板选中的曲线类型（B/S/SO/SI/SOSO/SISI/SISO/SOSI），不再继承首段曲线；历史段各自保存/渲染自己的 `SdvxCurveType`，不被未选中操作改写；只有选中某段并在面板修改曲线时才更新该选中段。
- **特殊音效可组合**：`ChartNote/ VividNoteStyle` 新增 `SdvxEffectMask`（`EffectiveSdvxEffectMask` 兼容旧 `SdvxEffect`）；MC 持久化 `luma_sdvx_effects`。面板新增「叠加效果」下拉（用 `SdvxEffectMask |= 1<<id` 逐个叠加）与「清空组合」；`SdvxEffectRuntimeState.SetChart` 为每个开启的效果生成 span；`SdvxEffectAudioProvider.Evaluate` 聚合所有同时生效的效果：增益相乘、滤波取最后一个有效滤波、Stutter/Freeze 各自仍为独立时间包络，因此可同时叠加（如 Stutter+Freeze、Freeze+滤波、多个增益/滤波）。
- **任意音符超界放置（4KSP 实验）**：`VividChartData` 新增 `OutOfBoundsPlacementEnabled/LeftColumns/RightColumns/StartBeat/EndBeat` 并在 `_luma_vivid` 持久化；面板实验区可设置左/右虚影轨道数量（0–4）与显示拍范围。`GetWorkspaceColumnRange/GetGeometry` 为虚影列扩展并缩小轨道宽度以留出空间；`DrawOobGhostLanes` 在指定拍范围绘制半透明虚影轨道和「超界 n」标签。开启后，Tap/Hold 在虚影列点击即可放置（`oobPlacing` 拖出拍长度），音符以 `ChartNote.OverflowColumn`（`luma_oob_col`）保存，`ProEditorWorkspaceGeometry.GetColumn` 优先返回该列，绘制/命中/删除均使用虚影列；支持普通/长条/bumper/EX/flick/FX/背景与 Arc/天键（Arc/天键用轨道外归一化 X）。`DrawOobPlacementPreview` 提供拖放预览。仅 4KSP 实验功能生效。
- **4KSP 1-20K 适配（实验）**：`VividChartData.Experimental1To20K`；面板实验区开关 + 1–20K 下拉，`OnVividWideKeySettingsRequested` 实时修改 `doc.KeyCount`（关闭恢复 4）；`ChartDocument.Normalize` 在实验开启时允许 1–20K、关闭时强制 4，音符合法列范围使用 `KeyCount - style.Width`。`VividNoteVisuals.BumperColorForLayout` 实现 bumper 规则：奇数列中列→紫色，其余左蓝右红；偶数列中间分界左蓝右红；显式自染色优先（仅 4KSP 实验开启时启用）；`GetGeometry`/列范围随轨道数自适应，`VividNoteStyle`/bumper 布局支持 1–20K。
- **说明**：1-20K 目前为实验适配：普通/长条/bumper 等按 `KeyCount` 实时布局与放置；Arc/SDVX 仍是按整轨归一化 X 的自由激光，4 半轨槽位吸附暂按 8 槽（后续可扩展为 2×KeyCount 槽）。 
- **测试/构建**：RmFree specs 46 passed / 0 failed；视频插件 0.1.15 需在 MalodyV 重启加载；本版根目录 DLL 与 Android 13016 待最终构建发布。

## wildcanyon.0.1.14 新增 / 修复

- **统一 Luma 与 MalodyV 的视频系统**：经反汇编 MalodyV `SkinRuntimeVideo` 确认：`Setup` 在皮肤加载时直接 `VideoPlayer.Play()`，`cdh/cdi` 只 Play/Pause，不 seek 到谱面音频时间，因此视频是独立时钟，启动提前量、暂停恢复、重试和跳转后都会与音频错位；仅改视频文件/皮肤引用无法统一。新增 MalodyV BepInEx 插件 `LumaVideoSync.Plugin.dll`（源码在 `MalodyVideoSync/`，安装到 `BepInEx/plugins/LumaVideoSync/`）：每 0.25s 扫描播放场景的 `ChartPlayer` 和 `SkinRuntimeVideo`，以 `ChartPlayer.szb`（`bso` 音频播放器）的 `Time` 为唯一时钟；音频未就绪/暂停时暂停对齐视频，音频播放时用 `VideoPlayer.time` 每帧驱动（>80ms 偏差即 seek）并保持 Play。识别 `luma_aligned_video*.mp4` 与 Luma 导入的 `video_*.mp4`；`bso.Time/Length` 单位通过长度自动判断（ms/s）。已在 MalodyV 16:53 实例日志确认插件成功加载。
- **骤停 Freeze（效果 14）**：`SdvxEffectAudioProvider` 不再把增益直接置 0；新增 `freezeMix` 线性包络：180ms 淡出到 `1-strength`（100% 强度最终静音，50% 衰减一半），效果结束后 120ms 恢复，与其它效果/Stutter 共享输出。独立反射测试：10ms=0.944、50ms=0.722、250ms=0、结束后+50ms=0.417、+375ms=1.000。
- **新增 Arc 音弧（VividType 22 / Kind 22）**：4KSP 面板新按钮「Arc 音弧（多曲线）」，复用 SDVX 音弧的点击折线/拖动/无缝/整体移动/命中；新增 `SdvxCurveType`（`luma_sdvx_curve`）支持 B、S、SO、SI、SOSO、SISI、SISO、SOSI；`AppendArciveCurvePoints` 用三次贝塞尔/两半组合分段采样渲染，Arc 链与 SDVX 链按 VividType 隔离，曲线上按采样段距离命中；实时音效与 SDVX 弧一样可作用于 Arc（Kind22）。
- **新增天键（VividType 23 / Kind 23）**：4KSP 面板新按钮「天键（任意 X）」；Tap 点击在 4 轨内任意 X 放置，`BgStartX` 保存自由 X、`BgEndX` 同步、Lane 仅取整列用于导出；渲染为圆角天空胶囊 + 中心菱形；Select 拖动可自由改 X/拍，右侧命中可选中/右键删除；`ChartValidator.ValidateVivid` 中天键不参与普通/跨轨重叠分组，只有同拍+同 X+同宽的天键之间才报「完全重叠的天键」，普通音符/其它位置的天键不参与；MC 读写 `luma_bg_sx` 等字段与粘贴去重键同步扩展。
- **测试**：RmFree specs 新增 Arc 8 曲线/天键 MC 往返、自由 X、非重叠校验与完全重叠校验测试，**46 passed / 0 failed**；独立验证骤停包络；MalodyV BepInEx 日志确认插件加载。

## wildcanyon.0.1.13 新增 / 修复

- **完整包导出后 MalodyV 仍不对轴（第二个根因）**：用户 16:06 的目录里，`.mc` 已是 `mode_ext.skin=info_3.asm`、`_luma_playback_video=luma_aligned_video_2.mp4`，但 `info_3.asm` 内部仍写 `luma_aligned_video.mp4`；而 `luma_aligned_video.mp4` 是之前旧偏移的文件，所以 MalodyV 读取 `info_3.asm` → 旧对齐视频，看起来从头开始/错位。根因在 `MalodyFullPackageExportService.NormalizeReference`（以及 `ChartExportService.NormalizeReference`）：工作文档引用通常指向工作缓存，而完整包先复制原谱面目录（其中已有旧 `info.asm`/`info_2.asm`/`luma_aligned_video.mp4`），随后缓存引用走 `UniqueFile` 生成 `info_3.asm` 和 `luma_aligned_video_2.mp4`，但皮肤文件内部视频名不会随之改名，造成 metadata 与 skin 不一致。
- **修复**：新增 `VideoAlignmentService.CanonicalPlaybackAssetName`（工作区本地化与两个导出服务共用）；完整包/倍速包归一化时，`info.asm`、`info.json`、`luma_aligned_video.mp4` 及其旧后缀一律映射到固定名并**覆盖**包内旧文件，确保 `.mc` 的 `mode_ext.skin=info.asm`、`_luma_playback_video=luma_aligned_video.mp4` 与 `info.asm` 内部引用三者完全一致。原音频/图片/视频仍保留重名后缀保护。
- **当前 Epistrofi - wildcanyon 目录已修复**：以 16:06 生成的新对齐视频（`luma_aligned_video_2.mp4`，时长约 1:53.70，对应 offset 448ms）覆盖为规范名 `luma_aligned_video.mp4`；用新 `info_3.asm` 覆盖为 `info.asm`；`.mc` 中 `mode_ext.skin` 改回 `info.asm`、`_luma_playback_video` 改回 `luma_aligned_video.mp4`（`_luma_video_offset=448` 保持不变）；删除 `info_2.asm`/`info_3.asm`/`luma_aligned_video_2.mp4`。旧文件备份在 `%LOCALAPPDATA%\\LumaChart Studio\\Avalonia\\Backups\\Epistrofi_manual_fix_20261219_1615`。
- **SDVX 暂停/操作预览刷新**：`TimelineSurface.OnPointerMoved` 的无交互分支原先 32ms 节流命中后直接 return，虽然更新了 `sdvxHoverPoint` 却不 `InvalidateVisual`，暂停时没有播放定时器触发重绘，所以鬼影停在旧位置；`OnPointerExited` 也未重绘，离开轨道后鬼影残留。现在保留重命中测试的节流，但每次指针移动在 SDVX 显示/续画草稿状态下都重绘，离开立即重绘清除。
- **SDVX 操作实时预览**：在 Tap/音弧按下开始拖放、靠近终点拖长、Select 拖动音弧时，按下即 `InvalidateVisual`，不等第一次移动才出现预览；配合上述指针移动重绘，点击折线续画的光束和端点方块会紧跟鼠标实时变化。
- **测试**：新增「Full package export overwrites canonical info.asm/aligned video with the working copy (no info_3/old-video mismatch)」真实 ffmpeg + 完整包导出回归测试；RmFree specs **45 passed / 0 failed**。

## wildcanyon.0.1.12 新增 / 修复

- **视频对轴预览快进**：`FfmpegVideoPreview.PlaybackSession` 的 ffmpeg 试播流原本没有输入限速，会以 CPU 速度把剩余视频解完，UI 只保留 latest 帧，所以一开试播画面就瞬间快进到后面。现在 ffmpeg 输入加 `-re`（实测同一视频 2.5 秒：416.8fps → 9.6fps，匹配 10fps 流），画面与主音频/滑块同步推进；在播放中改偏移、拖对轴条或点对齐时立即关闭旧流，下一 tick 按新的 视频时间=音频+偏移 重开，避免小幅调偏移后画面仍停在旧流位置。
- **对轴后 MalodyV 视频仍不对齐（根因）**：保存/打开谱面走 `DesktopChartAssetLocalizer.LocalizeAsync` 时，通用资源唯一命名把改变的 `info.asm` 写成 `info_2.asm`，旧的 `info.asm` 留在谱面目录仍指原视频；而且 `info.json` 从未纳入本地化。MalodyV 只读固定名 `info.asm`，所以实际播放旧引用。现在 `info.asm` / `info.json` / `luma_aligned_video.mp4` 及其旧冲突后缀（`info_2.asm` 等）一律规范化到固定名并覆盖目标旧文件，`info.json` 随 `info.asm` 同步复制/覆盖；同时保留普通音频/视频/图片的重名后缀保护。本例 `Epistrofi - wildcanyon` 目录的 `info.asm` 已修复为指向 `luma_aligned_video.mp4`（旧件备份 `info.asm.old-video-backup`）。
- **SDVX 音弧交互（参考 RM 折线）**：Tap 工具 + 音弧画笔下，空白处单击只定起点（不立即放置），之后每次点击追加一段连接折线（同拍横向 / 更晚拍纵向，按 8 个半轨槽或自由/超界规则吸附）；Enter 或双击完成、右键依次撤回上一段、Esc 取消并删除本次追加段；单击已有音弧会从它的尾部开始续画（同样逐次点击加折点，点击另一条弧起点直接接入）；保留原有的空白处按下拖动直接画单段直弧，以及无缝/不无缝状态下的编辑行为。追加段沿用起始弧或当前画笔的颜色/宽度/透明度/音效/自由/超界属性，不跟随中途改画笔的其它 Kind 样式。
- **水平移动受 8 槽约束**：Select 工具拖动音弧时，未开「任意位置放置」则按 8 个半轨槽（0.125 步长）整体平移并对齐槽心，到轨道边界停住；旧自由模式弧在关闭该选项移动时会吸附回 8 槽；开启「任意位置放置」才允许连续 X；「超界」时 8 槽网格扩展到 -4..11 槽，而不是任意像素平移。
- **Select 工具鬼影**：`DrawSdvxHoverPreview` 现在只对单键（Tap）工具绘制 SDVX 放置鬼影；选择/擦除等工具不再出现跟随指针的半透明音弧/大音符预览。切换工具会完成当前 SDVX 续画，不会把续画鬼影带到选择工具。
- **测试**：新增两项 `DesktopChartAssetLocalizer` 回归测试（固定名覆盖、`info.json` 同步、旧 `info_2.asm` 治愈），**44 passed / 0 failed**；另以独立校验程序确认 SDVX 8 槽移动/吸附与折线续画状态机（起点、追加、撤回、取消、编辑已有弧）通过。

## wildcanyon.0.1.11 新增 / 修复

- **修复 MalodyV 导出后视频仍从 0ms 播放**：上版只在 Luma“保存对轴”时处理；用户直接从 Luma 导出或工作空目录被重新导入后，导出目录缺少 info.json/对齐视频或 meta 未指向它们。本版新增 `ChartPlaybackSkinWriter.ApplyExportAsync`（Application/Exporting）：在 Malody 单谱、倍速包、完整包导出**开始前**于工作谱面目录生成 `luma_aligned_video.mp4`（offset>0 裁剪开头、offset<0 tpad 补黑、0 用原文件），写 `info.asm`+`info.json`，设置 `StoryboardSkinFile="info.asm"`、`PlaybackVideoFile=luma_aligned_video.mp4`（或空=原视频）——随后快照/归一化/引用收集自然带上这些文件；完整包保护目录路径还会单独归一化复制 `info.json`；单谱导出到其它目录时额外复制 info.asm/info.json/对齐视频。MalodyMcC 序列化写入 `mode_ext.skin=info.asm`。`VideoAlignmentService` 移到 Application.Exporting 共用；MainWindow 继续使用。
- **视频对轴窗口重做**：窗口尺寸固定 960×700 DIP（不再乘 uiScale，150% 缩放时也不再高过屏幕；最小 760×520），标题/底部操作栏固定、中间 ScrollViewer；预览区 210 高，①/② 两列并排，按钮用 WrapPanel；偏移/对齐/状态挤压问题解决。新 `Media/FfmpegVideoPreview`：ffmpeg 探测宽高时长；暂停/步进时 `-ss ... -frames:v 1 -vf scale=480:H -f rawvideo -pix_fmt bgra` 按需单帧（后台任务 + 合并最新请求）；试播时起一个 `-ss ... -vf fps=10,scale=...` 低帧率 rawvideo 流整段读，UI 只取最新帧，大幅降低预览卡顿；文本注明 ffmpeg 预览。原 VideoSyncDialog 的 45ms 定时刷新逻辑改为驱动该引擎，播放时随 音频+偏移 重启/跟随，暂停时防抖单帧。
- **SDVX 交互**：
  - 放置只允许 **单键（Tap）工具 + 音弧/大音符画笔**；其它工具不再误放置。Select 工具点击音弧 = 选中并可专用拖动（左右整体平移 X、不改拍；上下整体移拍，按 `session.SnapDivision` 节拍网格吸附并保持弧长），拖动中 ghost 预览，松开一次 Undo。右键/Delete 仍删除。
  - 无缝连接学习 RM 折线「续画」：单键画笔+无缝开启时，点击已有音弧（非终点）→ 进入续画模式；再点击依次追加**连接段**（新音弧，SdvxSeamless=true；同拍横向 / 更晚拍纵向）；点击另一个音弧起点附近 → 自动吸附并接入该弧（两端 SdvxSeamless=true）后完成；双击或 Enter 完成、右键撤回上一段（无段可撤则退出）、Esc 取消并删除本次追加段。悬停时绘制将追加段的 ghost 光束。
  - 新弧拖动（无缝开启）时：起点靠近已有弧尾 → 吸附到该弧尾并把它标记无缝；终点靠近已有弧起点 → 吸附并标记对方无缝，松开即形成无缝链。已有弧终点拖动靠近另一弧起点时同样吸附并连接。
  - 连续无缝弧仍由 `DrawSdvxArcChain` 合并为一条圆角（Round join）单束；**修复音弧渲染过淡**：之前对开放路径用 `DrawGeometry(brush, pen, path)`，填充只覆盖闭合细条、主体是 1.1px 白边；现在改为三层**粗描边 Pen**（外发光 thickness+10 / 主体 thickness 彩色 / 白芯 0.16×thickness），端点仅链两端画方形标记，选中 halo 保留。
  - **超界音弧删除**：指针在轨道外时 `lane == NoWorkspaceColumn`，右键/擦除/悬停之前直接跳过命中；现在 4KSP 且显示 SDVX 时仍调用 `HitTestDisplayedNote`（带实际 pointerX），因此轨道外左/右/上/下的音弧都可以选中、右键删除与擦除。
  - **ghost 预览暂停可用**：PointerEntered、PointerPressed、PointerMoved 都更新悬停点并重绘；暂停时不再因缺少播放定时器刷新而消失；`DrawSdvxHoverPreview` 支持续画模式的光束 ghost。
- **SDVX 音效强度**：`ChartNote`/`VividNoteStyle` 新增 `SdvxEffectStrength`（50..200，默认 100），持久化 `luma_sdvx_strength`；面板新增「音效强度」下拉（50%/100%/150%/200%），`VividNoteStyle.Normalized`/`FromNote`/Normalize/Clone/粘贴与新建音弧/大音符/续画段均复制；运行时 Span 带 Strength，`SdvxEffectAudioProvider` 按强度缩放增益（`1+(g-1)*s`）、滤波截止点向中性频率混合、Q、PEAK dB、Freeze 深度（`1-s`）与 Stutter 混合量。
- **测试**：新增「Export helper bakes video offset, writes info.asm/info.json and sets playback video meta」真实调用 ffmpeg 生成测试视频并验证裁剪与皮肤文件；`SDVX ... style` 补充强度默认/持久化断言；**42 passed / 0 failed**。

## wildcanyon.0.1.10 新增 / 修复

- **视频与谱面真正对齐（MalodyV 内）**：
  - 真因：MalodyV 的 SkinRuntimeVideo 从文件 0ms 开始播放，不读取 `_luma_video_offset`；所以在 Luma 对齐后进入游戏仍错位。现在保存对轴偏移/保存故事板/选择视频重建播放皮肤时，通过新 `Services/VideoAlignmentService.cs` 调用随包提供的 **`tools/ffmpeg.exe`**（已下载 ffmpeg 9.1 essentials 放到部署目录 `tools/ffmpeg.exe`，并进入打包 zip）生成 `luma_aligned_video.mp4`：`offset>0` → `-ss offset` 裁掉视频开头；`offset<0` → `tpad=start_duration=|offset|` 补黑延迟开头；`offset=0` 直接用原视频。信息写入 `meta._luma_playback_video`（ChartMetadata.PlaybackVideoFile；workspace 本地化、导出规范化与引用收集已接入）；`info.asm` 的 CustomVideo 模块引用该对齐文件。ffmpeg 路径查找：程序目录/tools、程序目录、上级/tools、%LOCALAPPDATA%/LumaChart Studio/tools、PATH。带 stamp 文件缓存，同一源/偏移不重复转码；失败时回退原视频并在状态中提示。已实测 ffmpeg 命令 trim(1s) 与 tpad(1.5s) 正确输出对应时长。
  - 对轴操作：`VideoSyncDialog` 新增 `VideoAlignmentStrip`（可拖动视频轴）：上方为按 TimingMap 生成的拍/小节网格（自动稀疏标签防重叠），下方为视频条（起点在音频时间轴 = -偏移）；**按住视频条左右拖动即可改偏移**（右移=视频延后=偏移变小；左移=提前），与 A 基准绿线/播放头对照；原有 V/A 两步法、±步进、对齐检查、试播保留。拖动更新偏移框、检查行与预览帧。
  - 视频播放优化：`MediaFoundationVideoSource` 缓冲读取改为一次 bulk `Marshal.Copy` + 复用 rawScratch（负 stride 按行拷贝），像素转换在托管缓冲完成；`AsyncVideoFrameDecoder` 预览宽度降到 480 并用 3 个循环复用缓冲做最近邻缩小（不再每帧分配 8MB），播放请求 80ms 限频（~12.5fps），文本 120ms 刷新；`VideoSyncDialog` 状态行注明"预览缩至 ≤480 宽"。
- **SDVX 放置/交互重做（简化）**：
  - 横向：`BeginSdvxDrag` 记录按下时指针 Y；`UpdateSdvxDrag` 以 |当前 Y - 按下 Y| ≤ max(10px, 0.75×noteHeight) 判定同一行 → 保持 `sdvxDragRefBeat`（新弧=起点拍；无缝=锚点终点拍）只改 X，不再按 YAtBeat 估算导致跑拍。
  - 放置不再依赖"单键/长键"工具：只要当前画笔是 SDVX 音弧/大音符，在**空白处按下拖动即可放置**（任意工具）；按在已有音弧上 = 选中并可拖动；按在其它音符上 = 普通选择/移动。无拖动点击空白：音弧取消选中不放置（提示已取消选中）；大音符点击=放置单发。空白按下时先清空旧选区，再开始新音弧。`Erase` 工具仍用于擦除。
  - 无缝连接：只在**按在音弧终点 20px 内**（`FindSdvxArcEndNear`）时触发（不再因选中某弧而从任意位置强接）；拖动从该弧原起点显示到指针，松开只更新该弧的 `EndBeat/BgEndX/SdvxSeamless=true`，**原地延长，不创建新弧**；不再把新弧接在已有同色弧后面。
  - 重复/覆盖：新音弧若与已有**同色**音弧同起点（拍与 X 一致）或被其区段完全覆盖，拒绝创建并提示"已有同色音弧，不能在它后面重复放置"。
  - 已有音弧整体移动：新增专用拖动（`BeginSdvxArcMove/UpdateSdvxArcMove/FinishSdvxArcMove`）：鼠标左右移动 → 整体平移 BgStartX/BgEndX（不改拍，按超界开关限制范围）；上下移动 → 整体平移起止拍（不改 X）；拖动时 `DrawSdvxMovePreview` 半透明 ghost 预览，松开一次性 `session.Mutate` 应用（可撤销）。右键/Delete 仍删除。
  - 命中/删除/超界：`HitTestDisplayedNote` 新增 `pointerX` 参数，所有调用传入实际指针 X；弧命中用实际点到线段的距离（包括轨道外 X），右键音弧任意处/超界音弧即可命中并删除；另新增 `TryHitSdvxNote` 精确命中弧/大音符（也用于放置分支判断）。`Erase` 划线擦除同样使用 pointerX。
  - 无缝接缝：`DrawSdvxArcChain` 将首尾相接且同色/宽/透明度的无缝弧合并成**一条圆角连接（Round join）的连续光束**（单次描边：外发光/主体/白芯），只在链两端画方形端点；消除原两段 flat 端帽造成的菱形叠影/断缝；选中 halo 沿整条链。单段弧仍是平头方端。
  - 悬停/更改样式预览：新增 `DrawSdvxHoverPreview`（悬停时按当前画笔显示方头光束/橙色 FX 预览）；拖放中的 `DrawSdvxDragPreview` 保留；样式改动后 `timeline.InvalidateVisual()`；选择 SDVX 音符时 `SyncVividPaletteFromSdvxSelection` 把该音符真实 Kind/颜色/透明度/Key 音/音效/开关载入面板与时间轴画笔（修正之前面板与所选音符不同步导致 Key 音/改色开关"对不上"）。
  - Key 音：`WindowsKeySoundPlaybackCoordinator` 音弧只在起点发一声（不再发长条尾音），大音符/音弧都遵从 VividPlaySound；`PlaytestWindow.ScheduleAutoPlaySounds` 自动试听按每个 4KSP 音符的 VividPlaySound 计数，关闭的不发声、开启的正常发声（此前自动试听忽略该开关）。
- **SDVX 实时音效扩展（16 项预设）**：
  - `SdvxEffectCatalog` 新增：13「卡顿 · Stutter」（激活期间把当前音乐截取约 85ms 片段循环重放，产生卡顿/冻结节奏）、14「骤停 · Freeze」（激活期间音乐快速淡出到静音，区间结束恢复）、15「激光音 · 随位置扫描」（按音弧进度变化的 HPF 上扫 + 音量脉冲）；常规 8/9 激光增益也改为随进度扫低通/高通 + 音量波动，12 为原 PEAK 380→5200Hz 扫频；10/11 Slam 只作用于音弧起点约 280ms（`SdvxEffectRuntimeState` 截短 Span），不再持续整条弧。
  - `SdvxEffectAudioProvider` 重写：保留每声道双二阶滤波（LPF/HPF/BPF/PEAK）与 64 帧参数更新/湿声平滑；新增 stutter 捕获循环缓冲与 freeze 增益 0 淡出路径；所有效果增益按 Evaluate 结果统一乘到湿声；无活动 span 直通。面板下拉框已验证显示 16 项（含 Stutter / Freeze / 随位置扫描），仍只作用于播放中的音乐（无合成试听）。
- **镜像 / 粘贴修复**：
  - `NoteMirrorEditingService`：VividType 20 音弧以 X 镜像（`1 - BgStartX/BgEndX`，BgNodes.X 同步），并按镜像后的中心重算存储 Lane（之前只换 Lane 不换自由 X，视觉上"镜像无效"）；大音符仍按宽度 2 镜像（左 FX↔右 FX）。
  - `MixedSelectionEditingService.CreatePastedNote`：横向音弧（EndBeat==Beat）粘贴后保持 end==beat，不再被强制延长；`NoteKey` 去重键加入 VividKind + 弧起止 X + 颜色，避免同拍同轨不同 X 的弧被误去重；`BasicChartEditingService.Paste` 同样把 kind/X/颜色/End 纳入去重键并按精确偏移计算 EndBeat。
  - `ChartDocument.Normalize`：音弧允许 EndBeat==Beat（横向）；仅缺失/反向终点才修正；通用清理不再把横向音弧 EndBeat 清空。
- **测试**：新增 spec「SDVX arcs/big notes: paste keeps overlapping-X arcs, mirror reflects X, playback video meta round-trips」；**41 passed / 0 failed**。

## wildcanyon.0.1.9 新增 / 修复

- **MalodyV 背景视频仍不播放的最终原因与修复**：
  - 反汇编 `Skin.CreateFromASMFile`（0x60cc10）：它只取传入文件的所在**文件夹**，调用 `Skin.Setup(dir,false)`；`Skin.LoadASM`（0x60ce10）固定加载 `<dir>/info.asm`，`Skin.Setup` 还读取 `<dir>/info.json`（参照真实谱面 `_song_18743/0` 同时有 info.asm 与 info.json）。因此之前生成 `chart_playback.asm` 被 MalodyV **完全忽略**（`Setup` 找不到 info.asm 返回 false → PrepareSkin 回退默认皮肤）；`always_skin=false` 只是让它进入谱面皮肤分支，仍然找不到文件。
  - Luma 的 `RegenerateChartPlaybackSkinAsync` 改为：备份已有 info.asm/info.json（`.luma-backup`）→ 写入 **info.asm**（CustomVideo/CustomImage 模块）+ **info.json**（title/desc/creator/mode=0/key=4/feature=2/skinid=0/updatedTime/special:null）→ `mode_ext.skin="info.asm"`。
  - 已直接修补 `D:\Steam\steamapps\common\MalodyV\chart\Epistrofi - wildcanyon`：chart_playback.asm 复制为 info.asm，创建 info.json，`1793196700.mc` 的 `meta.mode_ext.skin` 设为 `info.asm`（原 .mc 备份 `1793196700.mc.luma-backup-before-info-asm`）；`always_skin` 保持 false（config 备份此前已有）。**请重启 MalodyV 再测试 Epistrofi**；若仍不显示，请提供新 log（本次仍未能在客户端内实机确认）。
- **SDVX 音弧交互修复**：
  - 横向拖动：`UpdateSdvxDrag` 在指针距参考行（新弧=起点拍；无缝=被延长弧的终点拍）±max(9px, 0.75×noteHeight) 内保持同一拍只改 X → 不再"往后移动"；拖出该带才改变拍。
  - 无缝连接改为**延长已有音弧**：开启「无缝连接」后，优先取当前选中的音弧，否则取鼠标 36px 内最近的音弧终点作为锚点；拖动实时预览该弧从原起点延伸到鼠标终点；松开只修改原音弧的 EndBeat/BgEndX（并置 SdvxSeamless=true），**不创建新音弧**；回到起点/起点 X 时提示无变化。
  - 颜色：删除"左蓝右红"自动判定与「默认蓝/红」项。`VividNoteStyle.Normalized()` 给音弧默认明确蓝色 `#3EC7FF`、大音符默认明确橙色 `#FF9A2E`，之后完全以所选颜色为准（SDVX 色块：蓝/红/橙/紫 + 通用色环/hex/吸色）；无缝延长保留被延长音弧原色。
  - 超界放置：修复此前仅在「任意位置」开启时生效的问题。关闭任意位置时槽位网格在「允许超界」下扩展到 -4..11（X ≈ -0.4375..1.4375），任意位置模式允许 [-0.5,1.5]；关闭超界时限制 8 槽 / [0,1]；渲染按超界开关裁剪（超界不裁剪）；`Normalize` 对超界弧保留 BgFreeBounds 与 [-1,2] 范围。
  - 关闭 Key 音：`WindowsKeySoundPlaybackCoordinator` 由仅跳过背景装饰改为对 **所有 4KSP 音符**遵守 `VividPlaySound`（音弧、大音符关闭后不再发出编辑/试听 Key 音）。
- **SDVX 实时音频效果（真正的"对音乐产生反应"）**：
  - 新 `Audio/SdvxEffectRuntimeState.cs`：在编辑播放/音效变更时把当前 4KSP 文档里带 `SdvxEffect` 的音弧/大音符按 TimingMap 换算成毫秒区间（长条/音弧取 [Beat, EndBeat]；单发大音符取起点后 260ms）。
  - 新 `Audio/SdvxEffectAudioProvider.cs`（ISampleProvider）：插入 `WindowsAudioDeviceEngine` 的 BGM 采样链（Rate/时间拉伸后、Volume 前），每 64 帧读取当前激活区间，实时对**音乐本身**施加双二阶滤波/增益，并做混音平滑防爆音：
    * FX SFX：Impact = 低通 500→6000Hz 扫频 + 增益 1.25；Clap = 带通 1500Hz Q2.2 + 增益；Riser = 高通 500→7000Hz 扫频；
    * FX 长条滤波：LPF 1100Hz / HPF 1500Hz / BPF 900Hz Q1.1 / PEAK 1100Hz +12dB；
    * 激光 Gain Soft = 低通 3600Hz + 增益 1.3；Gain Hard = 高通 1300Hz + 增益 1.35；
    * Slam A = 低通 420Hz + 增益 1.35；Slam B = 带通 1800Hz Q2 + 增益；
    * 激光 PEAK = 峰值滤波中心 380→5200Hz 随音弧进度扫频 +12dB。
  - 面板「实时音频效果作用于音乐」复选框（默认开）控制 `SdvxEffectRuntimeState.Enabled`；移除旧的合成音试听 (`SdvxEffectPreviewPlayer`)。播放主音频（编辑播放/试听）时即按当前播放位置生效；无激活区间时直通。
  - 启动播放前 `ToggleAudioPlaybackAsync`、应用 SDVX 样式/实时选项、放置音符后都会刷新 effect spans；播放中修改也会在下一块生效。
- **SDVX 音符外观与面板优化**：
  - 方形样式：音弧改为平头矩形光束（法线方向四角 quad，Flat 端帽）、方形端点标记、方形外发光；大音符直角矩形（去圆角）+ 方角长条；保留 FX 标签与 ♪ 标记。
  - 新增不透明度：`SdvxOpacity`（默认 **50%**，25/50/75/100 按钮，`luma_sdvx_opacity` 持久化；同时作用于音弧/大音符主体、发光、端点与预览；正文/长条按比例 alpha）。
  - 大音符不显示宽度/任意位置/超界/无缝等无关选项（`sdvxWidthRow` 等仅 Kind 20 可见；`note宽` 行仅常规种类显示；摘要不再显示宽）；大音符只显示颜色/不透明度/Key 音/实时音效/预览开关；音效下拉直接显示名称（去重复分类前缀）；摘要按类型显示颜色、透明度、Key 音状态。
- **全局修复所有下拉框选择后显示不更新**：
  - 根因：Avalonia 12 默认 ComboBox 的 SelectionBoxItem / face 容器在选项切换后可能保持旧内容（尤其 ComboBoxItem / 程序或 UIA 选择）。
  - 新 `LumaComboBox : ComboBox`（`StyleKeyOverride => typeof(ComboBox)` 保留 Fluent 主题）：在 `SelectionChanged`/`SelectedItem`/`SelectedIndex`/加载/模板应用后，直接找到模板内名为 `ContentPresenter` 的内部文本宿主并写入 `SelectedItem` 文本（兼容 ComboBoxItem.Content、string、LabeledChoice 等 ToString），不破坏外框/箭头/Popup。全工程所有 `new ComboBox` 与 `= new()` 字段/局部变量（MainWindow、VividNotePalette、FourKspSvPanel、FourKspVsmEditor、WildcanyonSvPanel、SvTemplatePanel、StoryboardEditorDialog、各对话框等）统一改为 `LumaComboBox`；`divisionPicker` 改用字符串标签项并按索引映射到拍分度。UIA 冒烟验证音弧宽度 0.75、音效 Gain Soft 在面板显示并随选择刷新。
- **测试**：SDVX spec 增加默认颜色/不透明度/用户改色保持断言；**40 passed / 0 failed**。

## wildcanyon.0.1.8 新增 / 修复

- **Epistrofi 背景视频不播放：真因是 MalodyV 的 always_skin 设置**
  - 检查 `D:\Steam\steamapps\common\MalodyV\config.json` 发现 **`always_skin: true`**。反汇编 `ScenePlay.<PrepareSkin>d__30.MoveNext`：在加载谱面皮肤前会调用 `cgp.Value<bool>(...)`，为 true 时直接跳到默认皮肤分支（0x64832e → `SkinRuntime.Prepare(mode, chart)`），完全跳过 `GetSpecialMeta(Skin=8)` → `GetAbsFilePath` → `Skin.CreateFromASMFile` 的谱面自带皮肤分支；因此 `chart_playback.asm`（CustomVideo type=5005 视频模块）**从未被加载**。这也解释了 0.1.6 的故事板皮肤也未在游戏中生效。
  - 已将 `config.json` 的 `always_skin` 设为 `false`（MalodyV 未运行；备份 `D:\Steam\steamapps\common\MalodyV\config.json.luma-backup-before-always-skin-fix`；`show_bga` 本就 true）。重启 MalodyV 后再播放 Epistrofi，`meta.mode_ext.skin=chart_playback.asm` 中的视频模块应被加载（`SkinRuntimeVideo.Setup` 用 `Module.Image.file`、`repeat=1` 循环、`fps=100` → 播放速度 1.0）。
  - 提醒：MalodyV 设置界面若有「总是使用皮肤 / 始终使用全局皮肤」类选项需保持关闭，否则始终跳过谱面自带皮肤；若游戏退出时改写回 true，请关掉该设置或重新应用。Luma 不再改动游戏配置。若关闭后视频仍不显示，请提供新日志/谱面目录继续查（CustomVideo 模块字段已与 0.1.7 反汇编一致）。
- **SDVX 音弧（模拟激光，Luma 专属）**：
  - 新画笔「SDVX 音弧」（`VividNotePicker.Kind.SdvxArc`，Kind=20 / VividType=20）：用单键/长键工具在时间轴**按住拖动放置**，起点=按下位置，**终点=鼠标松开位置**（终点 X 与拍由松开点决定）；向上/向下均可（自动按拍序归一），同拍不同 X 也会创建 **横向音弧**（EndBeat=Beat，BgStartX/BgEndX 不同）；均为 **B 曲线**（BgCurveBefore/After=0，X 随拍线性变化）。
  - 宽度：默认 **0.5 轨宽**（轨道宽度的 1/8）；宽度可选 0.25/0.5/0.75/1/1.5/2 轨（`VividNotePicker.Sdvx.Width`）；任意位置关闭时吸附 **8 个半轨槽**（4 轨可放 8 个相邻音弧），开启「任意位置放置」后 X 连续；「允许超界放置」开启后可放在 4 轨左右边界外（-0.5..1.5 轨道宽度），关闭时端点限制在 [0,1] 且预览裁剪在轨道内。
  - 颜色：未指定颜色时按位置自动 **左蓝 (#3EC7FF) / 右红 (#FF5C68)**；SDVX 颜色按钮可改 默认蓝红/蓝/红/橙，也可用通用颜色环/自定义 hex/吸色；选中音弧后在面板改色/音效/宽度立即应用到该音弧（无需转换）。
  - Key 音开关：`播放 Key 音（关闭：静音）`（VividPlaySound，独立于背景装饰，持久化）。
  - 无缝连接开关：开启后新音弧优先从**当前选中的音弧终点**或**鼠标附近 (≤34px) 的音弧终点**接续（起点拍/BgStartX 自动接上），外观使用平头端帽、起点不画端点圆帽，形成连续光束；`SdvxSeamless` 标记**仅 Luma 生效、不导出 MalodyV**。
  - 渲染：时间轴 `TimelineSurface.DrawSdvxArc` 绘制外发光+主体+白色芯线+起终圆点（发光的颜色/宽度随样式），选中高亮；音效非 0 时起点显示 ♪ 标记；可命中选中（按到线段的距离）、支持删除/撤销/复制等通用操作；`ShowSdvxNotes` 开关（画板勾选「在编辑界面显示 SDVX 音符预览」）可关闭预览（数据保留）。
  - 导出：**音弧为 Luma 专属，不导出 MalodyV**（`SerializeVsc` 跳过 Kind=20；无缝/B 曲线/自由位置/超界/音效也仅 Luma）。working.mc 通过 `luma_vivid_type=20`、`luma_bg_sx/ex`、`luma_sdvx_free/oob/seamless/effect/w` 持久化，Luma 重新打开保留；`Normalize` 对音弧保留 EndBeat/端点并夹取范围。
- **SDVX 大音符 FX（左右各跨两轨的橙色音符）**：
  - 新画笔「SDVX 大音符 FX（跨两轨橙）」（Kind=21 / VividType=21）：点击放置为单发大音符（按点击所在半区自动放左 FX=轨 0-1 或右 FX=轨 2-3，固定两轨宽）；用单键/长键工具**向上拖动**可拉成长条（EndBeat=松开拍；普通点击仍为单发）；默认橙色（#FF9A2E），可改色、可关 Key 音、可设特殊音效。
  - 渲染：橙色两轨宽圆角板（带 FX 标签）；长条画橙色半透明长条体+亮色头部；选中高亮；命中/拖动/删除沿用通用 Note 操作。
  - 导出 MalodyV 4KSP (.vsc)：单发 → **两轨 bumper（type 1，lane 0 或 2）**；长条 → **两条普通长条（type 2，覆盖两条轨）**；颜色/音效仅 Luma（vsc 无对应字段）。working.mc 持久化 `luma_vivid_type=21` 等字段；`Normalize` 固定宽 2、lane 0/2。
- **SDVX 特殊音频效果（研究 + 编辑 + 预览）**：
  - 资料：SDVX 的 FX-Note 可单独配置 **FX SFX**（自定义打击音效）；FX-Long 可配置**滤波器**（KSM 元数据 `filtertype=peak/lpf/hpf/bpf`，`pfiltergain`，`plength`）；激光有 **Laser-L(蓝)/Laser-R(红)**、**Laser sounds/gain type**（激光持续音增益类型）、**Laser slam sounds**（起点 slam 音效/音量）以及 **PEAK filter / peaking filter delay**（参考 sdvx.org Charting Guide 与 .ksh 格式说明）。
  - 内置 `SdvxEffectCatalog`（13 项）：0 无；1–3 FX SFX（Impact/Clap/Riser）；4–7 FX 长条滤波（LPF/HPF/BPF/PEAK）；8–9 激光音（Gain Soft/Hard）；10–11 Slam（A/B）；12 激光 PEAK 滤波。音弧可选 8–12，大音符可选 1–7（其余项按类型过滤）。
  - 编辑：面板「特殊音频效果」下拉 + 说明；选择/试听会播放**合成音**（`Audio/SdvxEffectPreviewPlayer`，NAudio 生成短 WAV：低频冲击/拍手噪声/上扬扫频/各滤波近似音/激光持续音/slam/扫频），可取消勾选「试听特殊音频效果（合成音）」；勾选「在编辑界面显示 SDVX 音符预览」控制时间轴显示开关（可关闭）。
  - 适配说明：MalodyV 4KSP 无 SDVX 音符与特效字段，这些音效为 **Luma 编辑/试听预览元数据**（`luma_sdvx_effect` 持久化）；导出后不进入 .vsc/.vsm。若要真实 SDVX 游戏内音效需另做 SDVX 格式导出（本次未做）。
- **测试 / 构建**：新增 spec「SDVX arc/big notes: style, Luma round-trip and MalodyV conversions」覆盖样式规范化、working.mc 往返（音弧端点/开关/音效/宽度/Key 音、横向音弧）、vsc 导出映射（大音符单发/长条→bumper/两条长条，音弧不导出）与音效目录；**40 passed, 0 failed**。Desktop/Android 构建待本轮打包（Android `13009 / wildcanyon.0.1.8`）。

## wildcanyon.0.1.7 新增 / 修复

- **视频对轴 v3（修复「还是很卡、没法播放、窗口不能移动」）**：
  - 卡顿根因 1：每帧请求都 `IMFSourceReader.SetCurrentPosition`（seek 到关键帧再解码），长 GOP 视频每帧要等几十~几百毫秒。现在 `MediaFoundationVideoSource.TryDecodeBgra` 在时间向前小步移动（<800ms）时**顺序读帧**，只有回退/远跳才 seek；播放时匹配实时帧率大幅降低解码开销。
  - 根因 2：旧 Tick 每 16ms 请求一次帧、播放时每 45ms 修改 Slider.Value 与多处文本导致布局/渲染抖动。现在：播放时约 70ms 请求一次（≈14fps）；暂停拖动视频滑块 80ms 防抖，只解码停下的帧；播放期间不再逐帧改滑块，状态文本每 120ms 更新；UI 每 45ms 只轮询最新帧。
  - 根因 3：大分辨率帧（1080p/4K）整帧拷贝到 WriteableBitmap 开销大；后台线程把预览帧缩到最大 640 宽（最近邻）再交给 UI，预览更轻（只影响预览，不影响对轴时间值）。
  - 窗口移动：标题/提示区改为整条 `Border`（有背景、SizeAll 光标）绑定 `PointerPressed → BeginMoveDrag`；之前挂在 TextBlock 上只有文字字形命中，且顶部边距点不到，导致拖不动。Smoke 实测拖动标题 (+90,+55) 后窗口位置从 545,119 变为 635,174（moved=True），对话框保持打开。
  - 冒烟：播放中 1.2s 后状态显示「试播中：音频 2420 ms（拍 4.84） → 视频 3020 ms」，UI 探测（查找关闭按钮）29ms 响应；V=1000 / A=400 对齐偏移 600、对齐检查差 0ms；保存偏移成功。
- **让 MalodyV 播放背景视频（CustomVideo SkinFile 模块）**：
  - 逆向 `SkinRuntimeVideo.Setup`（RVA 0x353a70，来自 SkinFile.Module type=5005）：读取 `get_Image(mod)`（即 Module.Image 字段）→ `image.file`（+0x10）作为视频路径（与 Skin BaseDir 即谱面目录拼接）→ 存在则 `VideoPlayer.url = path`；`image.repeat == 1`（+0x24）→ `set_isLooping(true)`；`image.fps`（+0x20）→ `set_playbackSpeed(fps / 100.0)`（0x2309bd4 常量 = 100.0）。配合 `get_Width/Height/Alpha` 与 param（中心、100%、alpha=100、背景层）。
  - `MalodySkinFile.Build(layers, creator, title, videoFile)` 新增：当收到 videoFile 时追加一个 CustomVideo 模块：`usage=99, type=5005, meta{creator=LumaChart, desc=bgvideo}, param{pivot=4 Middle, x=50,y=50, alpha=100, layer=1 Background, order=8000（在故事板图片层 order 10000+zindex 之下）}, image{file=videoFile, fps=100, repeat=1, width=100, height=100}`。模块字段布局与反汇编一致。
  - MainWindow 统一 `RegenerateChartPlaybackSkinAsync`：根据当前 `meta.video` 与 `meta.bga` 的简单图层生成 **chart_playback.asm**（固定文件名），写入谱面目录并设置 `metadata.StoryboardSkinFile`（→ `meta.mode_ext.skin`）：
    * 选择/导入视频（`ImportChartBackgroundVideoAsync`）→ 立刻生成（视频模块 + 若存在可解析故事板则也包含图层模块），并 PersistAsync；
    * 保存故事板 → 生成（图层模块 + 视频模块，若有视频）；
    * 清除故事板 → 保留视频模块重建（仅视频皮肤）；
    * 清除视频 → 按故事板重建；无故事板且无视频 → 清空 `mode_ext.skin`；
    * 高级原始 `.uis`（不可解析）→ 保留已有皮肤（避免丢）；空视频但故事板可解析时只生成图层模块。
  - 导出时 `.asm` 资源已纳入规范化/引用收集（0.1.6 已有），视频文件也随 meta.video 打包。
  - 验证（隔离谱面 key chart，meta.video=clip.mp4 + 故事板 bg1）：保存故事板 → working.mc `meta.bga=storyboard.uis`、`meta.mode_ext.skin=chart_playback.asm`，chart_playback.asm 267 字节含 2 个模块：type=5000（bg1/bg.png 100%×100%）与 type=5005（image file=clip.mp4、fps=100、repeat=1、100%×100%、param layer=1/order=8000/alpha=100）；清除故事板后 skin 仍在，chart_playback.asm 107 字节仅 1 个 type=5005 视频模块；再清除视频 → `meta.video=""`、`mode_ext.skin` 被移除。
  - **限制**：仍无法在此进入 MalodyV 客户端实机确认渲染（需你在游戏中验证）。若视频不显示：确认谱面目录同时有 `chart_playback.asm` 与 mp4 文件、`.mc` 的 `meta.mode_ext.skin="chart_playback.asm"`、`meta.video` 指向该 mp4；MalodyV 视频从谱面开始播放，Luma 的 `_luma_video_offset` 不会被 MalodyV 读取（偏移不会带入游戏；如视频起点与音乐差 >数百 ms，建议先在 Luma 里对好再烘焙/剪视频或反馈是否需要在生成时改用可延迟的方式）。故事板为高级脚本（文字层/@if 等）时不自动生成图片模块（保留已有皮肤）。
- **测试**：spec 的 `Malody skin .asm builder…` 增加 video 模块结构断言（usage=99/type=5005、bgvideo、param、image.file/fps=100/repeat=1/size）；**39 passed, 0 failed**。Android 13008 / wildcanyon.0.1.7。

## wildcanyon.0.1.6 新增 / 修复

- **4KSP「难度栏」切换后仍显示 4 · encore（显示层）**：
  - 问题：`MainWindow` 的槽位 ComboBox（1 opening / 2 middle / 3 finale / 4 encore）与 VSM/SV 页同类——Avalonia 12 在 SelectedIndex 变化后仍绘制旧文本，虽然内部已切到 opening 并载入了对应字段，但界面上一直显示「4 · encore」，看起来像切换未生效。
  - 修复：槽位切换与难度信息「应用」逻辑本身正确；给槽位下拉增加覆盖显示文本层（`Vivid.SlotDisplay`，不拦截鼠标），在 SelectionChanged / RefreshVividDifficultyUi 同步显示当前槽位文字。截图验证选 opening 后界面显示「1 · opening」、难度名框同步变为该槽位原值。
  - 使用：选好槽位 → 填难度名/定数/谱师 →「应用 4KSP 难度信息」→ 保存谱面/导出 MCZ（信息写入 vivid.info 的 difficulty_display_N / difficulty_constant_N / note_designer_N 与 Luma 工作副本 working.mc 内嵌的 info.json；详细见 0.1.5 说明）。
- **4KSPSV 帮助美化 + 复制示例到参考栏 + 模板导入 + 实时红线**：
  - 帮助改为结构化：分类下拉（快速上手 / velocity 是什么 / 行格式与规则 / 常用配方（可复制）/ velocity 与 scrollspeed / 本页操作与 .vsv）+ 卡片列表（标题/正文/示例），分类下拉也加了显示覆盖层，避免同样的 ComboBox 显示滞后。
  - 「常用配方」卡片带「复制到参考栏（N 行）」按钮：一键把示例（如 `X,1,linear,1,2,velocity,-1`、`X+1,1,linear,2,1,velocity,-1`）写入参考栏。
  - 参考栏（`Inspector.KspSv.Reference`，多行）+「识别并填入字段」+「按模板加入（起始拍起）」：解析 `拍,时长,缓动,值1,值2,mod,proxy`（7 列，mod 限 velocity/scrollspeed，首列支持 X / X+n 占位符）；识别后把第 1 行填入时长/起止速度/缓动（mod 不匹配时自动切换 mod 类型），按模板加入会从起始拍开始按原始拍间隔添加全部行（时长 0 为点、>0 为渐变），保留缓动与数值，可 Ctrl+Z 撤销；写入后 status/参考栏状态给出段数与起始拍。
  - 起始拍实时红线：新增「起始拍跟随红线（与 VSM 页一致，红线移动时自动更新）」复选框（默认开）。`Timeline_CurrentBeatChanged` 现在同时驱动 VSM 编辑器与 4KSPSV 面板；取消勾选可固定手填起始拍，点「取红线」会重新开启跟随。移除选择/载入段时对起始拍的覆盖（跟随模式下保持红线拍）。
  - 冒烟验证：Kai 4KSP 页选「常用配方」→ 复制「加快下落」→ 参考栏出现 `0,1,linear,1,2,velocity,-1` / `1,1,linear,2,1,velocity,-1`，字段填入 dur=1 v1=1 v2=2；按模板加入后 working.mc 的 vsmRaw 确有 `0,1,linear,1,2,velocity,-1` 与 `1,1,linear,2,1,velocity,-1`；播放时红线从 1:0/1 移动到 5:1493/1920，起始拍跟随更新。
- **视频对轴 v2（不卡、可移动、看得见对没对上）**：
  - 卡顿原因：旧对话框在 UI 线程每 40ms 同步 seek+解码（Media Foundation SourceReader + COM Lock）并在 UI 线程转换位图；大视频/关键帧间隔长时界面卡死。
  - 新架构：新增 `AsyncVideoFrameDecoder`（独立 MTA 后台线程，请求合并只解码最新时间；UI 每 45ms 只轮询最新帧并拷贝到 WriteableBitmap）；`MediaFoundationVideoSource.TryDecodeBgra` 输出紧凑 BGRA 字节，解码不再阻塞界面。实测 49520ms 视频打开与拖动帧正常。
  - 窗口可移动：标题/提示行绑定 `BeginMoveDrag`（光标 SizeAll），按住拖动即可移动窗口。
  - 换一种对轴方式：两步对轴工作台（不依赖实时看视频听歌）：
    1) ①「视频对齐帧」：拖动视频时间滑块 / −1s、−1帧(33ms)、+1帧、+1s，找到要对齐的画面 V；
    2) ②「音频/谱面基准时间」：滑块或 −1s/−100ms/+100ms/+1s 设基准 A（可「用当前红线时间」或「在主编辑器定位」）；
    3) 点「✓ 对齐：视频当前帧 ↔ 基准时间」→ 自动算 **偏移 = V − A** 并写入偏移框；
    4) 对齐检查行实时显示 `当前视频帧 V 对应音频 (V − 偏移) 的拍`、与基准 A 的差（≤25ms 显示绿色「✓ 已对齐」，否则显示差多少 ms）——直接知道对没对上；
    5) 可选「▶ 试播对齐」：播放主音频，预览帧按 音频时间 + 偏移 跟随；再点暂停。
    偏移仍保存为 `meta._luma_video_offset`（MalodyV 忽略，仅 Luma 使用）。冒烟：V=1000ms、A=400ms → 偏移 600ms，对齐检查显示「✓ 已对齐 … 差 0 ms」，保存成功。
- **让 MalodyV 读取并播放 BGA/故事板（重点）**：
  - 逆向依据：`ScenePlay.<PrepareSkin>` 读取 `mode_ext.skin`（SpecialMetaType.Skin=8）→ `iqy.GetAbsFilePath(file)` → `Skin.CreateFromASMFile(absPath)`（RVA 0x6481CC / 0x959100 / 0x60cc10）。即 MalodyV 的播放场景不读 `meta.bga`，但会读 **谱面自带的 SkinFile 文件（.asm，protobuf）**，该文件中的自定义图片模块会被播放场景加载并渲染。已分析 MalodyV 的 SkinFile proto 字段（dump.cs）：`SkinFile{meta=1, modules=3}`，`module{usage=1, type=2, meta=3, param=6, image=7, animations=20}`；自定义图片模块 `usage=99 (Custom), type=5000 (CustomImage)`；param 含 pivot(枚举 Middle=4)、x/y(%)、alpha(%)、layer(Background=1)、order；image 含 file、宽/高百分比；动画 `ModuleAnimation{type(AnimateType: MoveX=1, MoveY=2, Alpha=10), startTime=2, endTime=3, fromVal0=4, toVal0=5, ease=11, nid=12}`。对照真实谱面 `_song_18743/0/info.asm`（55 个 usage=99 / type=5000 模块）与皮肤 info.asm（如 4K_RM_Future 的 accbg，Alpha 动画 100→70、重复）验证字段布局。
  - 新 `LumaChart.Core/IO/MalodySkinFile.cs`：无第三方依赖的 protobuf wire 写入器 `Build(layers, creator, title)`：每层 → 一个 Module（usage=99、type=5000、meta desc=图层名、pivot=4、x/y=位置%、alpha 基值、layer=1 背景、order=10000+zindex、image{file,width%,height%}、animations）。动画：
    * 淡入：Alpha 0→opacity [Start, Start+FadeIn]（无淡入且 Start>0 时在 Start 处瞬时显示；Start=0 用 base alpha=opacity）；
    * 淡出：Alpha opacity→0 [End−FadeOut, End]（无淡出时在 End 处瞬时隐藏）；
    * 运动：上浮/下滑 → MoveY，左右滑入 → MoveX，从「中心 ± 距离折算百分比」过渡到中心（距离按 720 高 / 1280 宽折算为百分比），时长=淡入时长或 min(时长,1000ms)，线性。
  - 集成：`ChartMetadata.StoryboardSkinFile`（新）↔ `meta.mode_ext.skin` 读写（`MalodyMcSerializer`；UnknownModeExt 不再保留 skin 键避免重复）；`DesktopDocumentWorkspace` 本地化收集；`ChartExportService`/`MalodyFullPackageExportService` 规范化并在「仅引用资源」导出时收集 `meta.mode_ext.skin`；`MainWindow` 保存故事板时自动把简单图层编译成同名 `.asm`（如 storyboard.asm）写到谱面目录并写入 `mode_ext.skin`（`PersistAsync` 立即保存）；清除故事板同时清除 `meta.bga` 与 `mode_ext.skin`（文件保留）。
  - 故事板对话框：保存提示「已同时生成/更新 MalodyV 播放皮肤 .asm 并写入 mode_ext.skin」；帮助页第 5 节说明该机制与限制（高级原始脚本含文字层/@if 等无法自动转 .asm，会保留此前已生成的皮肤；普通图片图层走便捷模式）。标题也可拖动移动窗口；「运动」下拉加显示覆盖层。
  - 验证：冒烟添加 bg1（bg.png，0–16000ms，淡入 400、淡出 400、上浮 50px）→ 保存得到 storyboard.asm（190 字节，独立解码：top meta + 1 个 module，usage=99、type=5000，param pivot=4/x=50/y=50/alpha=0/layer=1/order=9999，image bg.png 100%×100%，3 个动画：Alpha 0→100 [0,400]、Alpha 100→0 [15600,16000]、MoveY 56.94→50 [0,400]），working.mc `meta.bga=storyboard.uis`、`meta.mode_ext.skin=storyboard.asm`；导出资源收集已覆盖。**尚未在 MalodyV 客户端内进行实机逐帧验收**，但 proto 字段与 MalodyV 现网谱面/皮肤的 .asm 结构一致，并有 ScenePlay 读取路径依据；若游戏内仍不显示，请提供该谱面目录的 `.mc`/`storyboard.asm` 与 MalodyV 日志继续核验。
- **测试**：specs 新增「Malody skin .asm builder writes custom image modules with fade/move animations」（结构/字段/动画/锚点）与 meta.mode_ext.skin 读写/清除断言；**39 passed, 0 failed**。Android arm64 APK 版本 `wildcanyon.0.1.6` / versionCode 13007。

## wildcanyon.0.1.5 新增 / 修复

- **4KSP 难度信息可编辑，修复 MalodyV 一直显示 encore 0**：
  - 原因：4KSP 的槽位/难度名/定数/谱师在 vivid/stasis `info.json`（difficulty_display_N / difficulty_constant_N / note_designer_N，N=1..4 对应 opening/middle/finale/encore）。旧版 `VividChartData` 默认 `SlotIndex = 4`，`CreateDefault` 预填 `has_encore=true`、`difficulty_display_4="0"`、`note_designer_4=creator`，且没有编辑入口；导出 SyncInfo 不覆盖已有字段 → MalodyV 显示「encore 0」。
  - 新 `LumaChart.Core/Vivid/VividDifficulty.cs`：`Read/ReadSlot/Write`；写入所选槽位并清空其他槽位（display "0"、constant 0、designer "N/A"），`has_encore = slot==4`，同步把槽位命名的 vsc/vsm 文件（`opening/middle/finale/encore.vsc/.vsm`）改名到所选槽位。
  - 默认修正：`SlotIndex` 默认 1；`CreateDefault` 的 info.json 初始为 slot 1（display=Metadata.Version、designer=creator、其他槽位 N/A、has_encore=false）；`SyncInfo` 缺省值时使用版本/作者并保留用户填写的 designer；写入 `info["slot"]`；`ExportMcz` 按所选槽位命名 vsc/vsm 并在复制源包时跳过其他槽位同名文件（避免导出后仍被识别为旧槽位）；`ImportMcz` 优先读取 `info.slot`。
  - 谱面信息页（4KSP 时显示）新增「4KSP 难度信息」区块：槽位（1 opening / 2 middle / 3 finale / 4 encore）、难度名、定数、谱师 + 「应用 4KSP 难度信息」按钮；切换槽位会载入该槽位原本的字段；应用后写 info、持久化并刷新。截图验证 Kai：原为 slot 4（15 / 15.5 / 001Creeper_），切到 slot 1 应用 wildKai / 12.5 / wildcanyon 后 working.mc 的 info：has_encore=false、difficulty_display_1=wildKai、difficulty_constant_1=12.5、note_designer_1=wildcanyon，其他槽位清空。
  - 新增 spec：默认槽位/导出 info 字段、槽位切换与清空、槽位命名 vsc/vsm 的导出/重新导入检测（38 项测试全通过）。
- **4KSPSV 页：velocity/scrollspeed 栏始终显示 velocity 修复 + 帮助说明**：
  - 原因同 VSM 编辑器：Avalonia 12 的 ComboBox 在重载/切换后仍绘制旧 SelectionBoxItem 文本。`FourKspSvPanel` 对 modTypeCombo 与 easingCombo 叠加显示当前选中值的文本层（不拦截鼠标），`UpdateComboDisplays` 在会话同步、切换类型、载入字段、缓动变化时更新，并把 modTypeCombo.SelectedIndex 同步到当前 modName。截图验证：切到 scrollspeed 后栏中显示 scrollspeed、曲线/列表切到 scrollspeed 段。
  - 新增帮助按钮/面板（`Inspector.KspSv.HelpToggle` / `HelpPanel`）：说明 velocity 是什么（VSM 速度倍率，最终流速 = 基础 × scrollspeed × velocity；1 正常、0.5 慢、0 停、负值倒流）、行格式与时长 0 / >0 的区别、效果保持、573613 / _ 续接、常用配方（加速、放慢、急停、倒退、类 jump 快进、重复段）、velocity 与 scrollspeed 的关系（效果相同，velocity 为 4KSP 标准常用字段，切换仅选择编辑哪类段）、分轨 scrollind、本页操作与 .vsv 仅用于 Custom Gimmicks、4KSP 不支持 Timing jump/scroll/hs。
- **背景视频在 MalodyV 不播放：原因查明 + Luma 侧修复与对轴**：
  - 检查用户目录 `D:\Steam\steamapps\common\MalodyV\chart\Epistrofi - wildcanyon`：`1793196700.mc` 的 meta **没有 `video` 字段**（只有旧 10-28 内容）；Luma 工作缓存 working.mc（00:05）也没有 video，仅 00:10 的自动备份含 `"video": "video_【BOFXVII】Epistro..._0.mp4"` → 设置视频后未及时写入工作副本/被 MalodyV 读到的 .mc 没有引用。
  - 反汇编 MalodyV `GameAssembly.dll`（ParserMC.FillChartMeta / iqy.GetSpecialMeta / ScenePlay / SceneReplay）：`ParserMC.FillChartMeta` 确实把 meta.video 存入 SpecialMetaType.Video(7)（.bga → BGAV4(6)/BGA(9)），但 `ScenePlay`、`SceneReplay` 的 GetSpecialMeta 只读取 Skin(8) 与 Freenote(16)，从不读取 Video(7)/BGA(9)；场景中的 VideoPlayer 只用于 FC/FAIL 过场视频（WidgetVideo）与皮肤运行时模块（SkinRuntimeVideo，且现有皮肤脚本无使用）。结论：**当前 MalodyV 版本的 Key/RM 播放场景不会显示 meta.video（也不会消费 legacy BGA .uis）**，这是 MalodyV 侧限制；LumaChart 即使写对 meta.video 也无法让游戏播放背景视频。
  - Luma 侧改进：选择/清除视频与保存/清除故事板后立即 `viewModel.PersistAsync()`，确保 meta.video/meta.bga 立刻写入 working.mc；导出路径已确认保留 meta.video/bga 并打包视频/uis（探针测试验证）。
  - 新增视频对轴（仅 Luma 侧预览）：`MediaFoundationVideoSource`（Windows Media Foundation SourceReader + 原始 COM vtable 调用 Lock 获取 RGB32 帧，转 BGRA 写入 WriteableBitmap）+ `VideoSyncDialog`。Metadata 页视频行新增「对轴…」按钮；对话框预览视频帧并跟随主编辑器音频时间（播放时取音频位置，否则取红线经 TimingMap 换算的毫秒），预览时间 = 音频时间 + 偏移；滑块移动主红线/音频；±10/±100 按钮与文本框调整偏移；偏移写入 `ChartMetadata.VideoOffsetMs` 并持久化为 `meta._luma_video_offset`（MalodyV 忽略该键，仅供 Luma 对轴）；播放/暂停按钮调用主编辑器音频播放。冒烟用 438 KB MP4 验证：852×480、49520 ms、帧成功解码显示、保存 500 ms → working.mc meta._luma_video_offset=500。
  - 说明：对轴偏移不会让 MalodyV 播放视频；若需要视频与音乐对齐后另行使用（外部播放/后续版本支持），可在 Luma 中先对轴并记录偏移。
- **故事板编辑器重做（更好用）+ 帮助页**：
  - `StoryboardEditorDialog` 重写为结构化模式：打开时用 `UisStoryboard.TryParseSimpleLayers` 解析简易脚本；左侧图层列表（`Storyboard.LayerList`）显示「名字 · 图片 · 起止 ms · 运动 · 淡入淡出」，可选中编辑、＋添加为新图层、保存修改到所选图层、复制所选、删除所选；图层字段同前（图片、名称、开始/结束、淡入/淡出、运动、位移、不透明度、Z 序、尺寸、位置）；右侧上方为近似合成预览 `StoryboardPreviewSurface`（16:9 画面 + 按时间显示图层淡入淡出/上浮下滑左右滑入位置 + 底部时间条与播放头）及预览时间滑块/「▶ 预览动画」；右侧下方保留高级原始 .uis 脚本（可直接改，编辑后点「从原始脚本载入图层」解析回结构化模式；复杂脚本含文字层/范围层/@if/未知动作时自动以原始脚本模式打开，保存原样写回不丢数据）。
  - 生成方式：`UisStoryboard.BuildScript(layers)` 每次由图层列表重建脚本，保存前校验（图层引用、重复名、缺失图片、空脚本），新增/更新/复制/删除均实时刷新列表、预览与脚本；冒烟添加 bg1（bg.png，500–5000ms，淡入 400 淡出 600，上浮 50px）成功、列表框显示条目、保存 storyboard.uis 且 meta.bga=storyboard.uis。
  - 帮助页：编辑器头部「帮助：故事板怎么写」切换覆盖面板，含 5 节卡片：快速上手、生成的文件格式（附示例）、图层属性说明、动作行说明（fade/my/movex/show/hide、from/to、atime 两种写法）、高级模式与注意事项（含近似预览与 MalodyV 实际支持范围提示）。另 4KSPSV 页也新增帮助（见上）。
  - 新 spec：UisStoryboard.BuildScript ↔ TryParseSimpleLayers 往返（起止、淡入淡出、运动方向/距离、Z 序、不透明度；无淡入图层；高级脚本回退）。

## wildcanyon.0.1.4 新增 / 修复

- **Key / RM 模式便捷背景视频与故事板（BGA .uis）**：
  - `ChartMetadata` 新增 `VideoFile`（meta.video）与 `StoryboardFile`（meta.bga）；`MalodyMcSerializer` 读写在 Key（mode 0）与 RM Free（mode 7）两条保存路径都支持；清空时移除对应键；旧谱面的 video/bga 字段读入并纳入 `UnknownMeta` 排除列表避免重复。
  - 谱面信息（Metadata）页在「背景图片」下新增两行（仅 Key / RM 模式可操作，4KSP 提示改用 VSM）：
    - **背景视频（meta.video）**：选择…（复制到谱面目录的 mp4 / webm / mov / m4v / ogv；`ChartAssetImportService.ImportVideo`）+ 清除（仅去引用，文件保留）；写入 meta.video。
    - **故事板 BGA（meta.bga）**：编辑… 打开故事板编辑器；清除（仅去引用）。
  - 新对话框 `Dialogs/StoryboardEditorDialog.cs`：
    - 左侧「便捷图层生成器」：选择图片（复制到谱面目录）、图层名（留空自动 bgN）、开始/结束（ms）、淡入/淡出时长（ms）、运动（上浮/下滑/从右滑入/从左滑入/无）、位移像素、不透明度、Z 序、尺寸、位置；点「生成图层并插入脚本」按 MalodyV 旧版 BGA 语法追加 `:bgN_m` 动作段（`name=fade` / `name=my` / `name=movex` / `show`）和 `_bgN` 图层段（tex/size/pos/anchor=5/opacity/zindex/motion）。
    - 右侧完整原始 `.uis` 脚本可直接编辑/粘贴；「校验脚本」检查空动作段、重复图层、未定义的 motion 引用、缺失的 tex 图片；「保存故事板」写入谱面目录 .uis 并设置 meta.bga（一次撤销，支持任意文件名，默认 storyboard.uis）。
    - 新脚本自动带 `@texpack main` 头部与注释；已有 `.uis` 打开时加载原文（复杂文件如 ame.uis 可通过原始脚本方式保留）。
    - 说明：编辑器内不播放视频、不渲染 .uis 预览；实际画面由 MalodyV 的 Key/RM 播放器读取 meta.video / meta.bga 后呈现。
  - 资源流：`DesktopDocumentWorkspace` 打开谱面时本地化 video/bga；`ChartExportService`、`MalodyFullPackageExportService`（含 referenced-only 的 `ReadMalodyReferences`）规范化并收集 video/bga/视频。
  - 新 `LumaChart.Core/IO/UisStoryboard.cs`：图层名生成、片段生成、文件名校验、脚本结构校验、tex 引用提取；`LumaChart.RmFree.Specs` 新增 metadata video/bga round-trip（Key + RM + 旧文件 + 清除）与 UIS builder/校验测试。
  - 冒烟（自制 key 测试谱 test.mc：meta.video=clip.mp4）：打开后 Metadata.VideoFile 显示 clip.mp4；故事板编辑器生成 bg1（上浮 50px、1000–4000ms、淡入 500 / 淡出 600）→ 保存 storyboard.uis；随后通过系统文件对话框把 pickvideo.mp4 设为背景视频；保存后 working.mc 的 meta.video=pickvideo.mp4、meta.bga=storyboard.uis，且谱面目录包含 storyboard.uis 与 pickvideo.mp4。
- **确认 4KSP 不支持 jump 等 Timing 效果 + 类 jump 写法**：
  - 确认：`jump` / `scroll` / `hs` 属于 Malody `.mc` 的 Timing `effect`（仅 Key / RM 模式使用）；4KSP 导出 `VividChartSerializer.SerializeVsc` 只把 Timing 的 BPM 写成 `type 3` 行、不导出 `Effect`；4KSP 试玩只求值 VSM mod（`VsmEvaluator` 不含 jump/scroll/hs），VSM 名单中也没有 `jump`。VSM 脚本文本中的未知行（如 `...,jump,-1`）会被解析保留（序列化不丢失），但 MalodyV 与 Luma 试玩都会忽略。Timing 表上给 4KSP 添加 jump/scroll/hs 也不会生效。
  - 类 jump 配方（已写入 VSM 帮助「变速手法」新卡片《4KSP 没有 jump：类 jump 写法》，示例行可点「复制到参考栏」）：
    - 快进：短促高速 velocity 脉冲 `16,0.1,linear,20,1,velocity,-1` —— 额外滚动 ≈ 时长 × (起速+终速)/2 − 时长 = 0.1×10.5−0.1 = 0.95 拍，约等于瞬移快进 1 拍后回到 1×。
    - 回退：负速度短脉冲 `24,0.1,outCubic,-10,1,velocity,-1`（短暂倒流后恢复 1×，滚动坐标净回退）。
    - 纯静态位移：`32,0,linear,300,300,yoffset,-1`（瞬时）与 `36,0,linear,0,0,yoffset,-1`（复位）——全谱视觉 Y 偏移、不改判定；数值缩放以试玩 / MalodyV 实测为准，从小值调。
    - 120 BPM 时 1 拍 = 500 ms；要偏移保持到某拍就在那里再写回 0。
  - `VsmCatalog.Describe("jump")` 返回专门说明（4KSP 不支持 + 模拟方式），未知 mod 行在 VSM 编辑器里选中时也能看到；VsmCatalog 版本保持协议 1.3.0.0。
- **版本 / 测试**：`wildcanyon.0.1.4`；Android `wildcanyon.0.1.4` / versionCode `13005`；`LumaChart.RmFree.Specs` **36 passed, 0 failed**（新增 2 项）。

## wildcanyon.0.1.3 新增 / 修复

- **VSM 帮助示例 → 参考栏 → 模板化加入**：
  - VSM 页新增「参考栏」多行文本框（`Inspector.KspVsm.Reference`）+「识别并填入字段」（`ParseReference`）+「按模板加入（起始拍起）」（`AddTemplate`）。
  - 帮助中带 VSM mod 行的示例卡片（变速/倒退/缓速等）自动出现「复制到参考栏（N 行）」按钮；点击把示例行写入参考栏并立即识别。
  - 识别规则：`拍,时长,缓动,值1,值2,mod名,代理`（缓动需为 31 种内置缓动，值支持数字/`_`，拍支持数字或 `X` / `X+0.5` / `X-...` 占位），乱文本/中文说明行自动忽略；校验失败的行不采用。
  - 「识别并填入字段」把第 1 行填入下方的时长/值1/值2/mod 名/缓动/代理（起始拍仍按红线或手动起始拍），并显示「已识别 N 行（拍 A→B，mod：…）」。
  - 「按模板加入」把参考栏全部行以当前起始拍为锚点加入：每行 `新拍 = 起始拍 + (原拍 − 首行拍)`，保留时长、缓动、值 1/值 2、mod 名、代理、重复段（Repeat/Step 换算为拍）与原始拍间隔；代理≥0 自动补足 `!proxies`，一次撤销记录，加入后选中第 1 个新 mod。
  - 实测：帮助「加速下落」示例（4 行）→ 复制到参考栏 → 字段填入第 1 行；自查 `X,0.5,outCubic,1,-3,velocity,-1` / `X+0.5,0.5,outCubic,-3,1,velocity,-1` → 识别 2 行 → 按模板加入（起始拍 0）→ 保存的 `VsmRaw` 出现 `0,0.5,outCubic,1,-3,velocity,-1` 与 `0.5,0.5,outCubic,-3,1,velocity,-1`，保存无报错。
- **修复导出的 4KSP 中 bumper 被长条头挡住**（检查 `Niflheimr - wildcanyon.mcz`）：
  - 该导出 `.vsc` 共 427 个 Note（type1 bumper 190、type0 172、type2 hold 65），其中 27 个时间点存在「hold 与 bumper 同拍重叠」；原导出按文档 Note 顺序写行，部分时间点 hold 行在 bumper 行之后。MalodyV 按 .vsc 行顺序（稳定时间序）创建/绘制 Note，后写的 hold 头就盖住了 bumper。
  - 修复 `VividChartSerializer.SerializeVsc`：同一时间戳的行排序改为 时间 → 优先级 → 原顺序，优先级：timing(3)=0、hold(2)=1、普通单键/地雷(0/6)=2、bumper(1/7/8)=3（后写者在上层）。hold 的尾在更晚时间/跨时间时由于整体按时间排序也会先于其后的 bumper 写入。
  - 用用户提供的 `Niflheimr - wildcanyon.mcz` 重新导入并导出验证：Note 数/类型数保持不变（427；1:190/0:172/2:65），27 个同拍 hold+bumper 时间点中 bumper 行先于 hold 行的情况为 0（全部 hold 在前、bumper 在后）；Luma 编辑器自身自 0.1.1 起已按「长条先画、bumper 后画」绘制与命中。需要重新导出旧 MCZe 才能让 MalodyV 侧生效。
- **beat 抖动强度与 MalodyV 不一致（Luma 试玩过强）**：
  - 通过反汇编 MalodyV `GameAssembly.dll` 的 `iqy.kre.GetDisplayXOffset(objectTime, visualTime, lane)`（RVA 0x95DB90）还原真实公式：
    `phase = currentBeat + 0.3; t = phase % 1 (负值 +1); t ≥ 0.7 时无位移；包络 = t<0.3 ? (t/0.3)^2 : 1 − ((t−0.3)/0.4)^2；符号 = (phase % 2.0) < 1 ? +1 : −1；X 偏移 = sin((objectTime − phaseTime)/60 + π/2) × beat × 0.01 × 11 × 符号 × 包络`（phaseTime 冻结时取冻结时间戳，否则取视觉时间）。
  - 原 Luma 试玩公式为「幅度(值) 直接当像素、按整拍线性衰减、每拍交替」，比 MalodyV 强约 9 倍且波形/相位不同；现改为逐 Note 按上面的 MalodyV 公式计算（`PlaytestSurface.VsmBeatJitterX(PlaytestRuntimeNote)`，phaseTime 冻结时用冻结时刻）。
  - 含义：beat 值 80 在判定线上约 8.8px（不是 80px）；想达到明显重鼓力量感，值应设到约 200–700（如 400 ≈ 44px）。帮助「变速手法」新增『beat 抖动（重鼓点）的真实幅度』卡片，`VsmCatalog` 中 `beat` 说明/取值提示同步更新。Niflheimr 的 beat 行为 `136,0.2,outCubic,80,0,beat,-1` 等，按新公式 Luma 试玩将与 MalodyV 强度一致。
- **版本号**：显示版本 `wildcanyon.0.1.3`（协议版本仍 1.3.0.0）；Android versionName `wildcanyon.0.1.3`，versionCode `13004`；测试 34 项（新增 vsc 导出 hold 先于 bumper 的测试）。

## wildcanyon.0.1.2 新增 / 修复

- **VSM 起始拍跟随红线**：VSM 效果与脚本页新增「起始拍跟随红线」开关（默认开启）；红线（播放 / 跳转）移动时起始拍输入框自动更新为当前红线拍。取消勾选后可编辑所选 mod 自己的起始拍（选择 mod 行/取消勾选时载入其起始拍，点「红线」按钮重新跟随）。
- **时间轴 VSM 标记选择 / 复制粘贴**：
  - 右键 SV/FX 徽章：选中该标记（Shift/Ctrl+右键加选或取消），画布上显示该拍的 VSM mod 信息卡片（mod 名、值1→值2、缓动、代理），状态栏同步显示 mod 列表。
  - 框选（Timeline 选择工具在空白处拖框，Shift 为追加）会同时选中与选框相交的 VSM 标记；选中标记加粗高亮。
  - Ctrl+C：复制所有选中标记拍上的 VSM mod 行（时长、缓动、值 1/值 2、mod 名、代理、重复段 Step/Repeat、注释指令行与拍之间相对间隔全部保留）；未选标记时仍走原来的音符/Timing 复制。
  - Ctrl+V：在红线处粘贴（整组按「红线拍 − 复制时最早拍」平移，保持相对间隔与每条数据；代理≥0 时自动补足 !proxies），粘贴后可 Ctrl+Z 撤销；未复制过 VSM mod 时走原来的粘贴。
  - 实测：右键选择并 Ctrl+C 后播放使红线移动到 5.41875 拍，Ctrl+V 生成 `5.41875,0,inSine,0,6932735,fx_colorise_col_rgb,-1`（与原行 `0,0,inSine,0,6932735,fx_colorise_col_rgb,-1` 数据一致）。
- **修复 VSM 分类 / mod 名 / 缓动栏显示不刷新**：选择列表中的行（或从红线标记跳转）时，实际选中项已更新但 Avalonia 12 的下拉框仍绘制旧的选中文本（一直显示「全部 / vig / linear」）。现在给这几个下拉框叠加一层显示当前选中值的文本（下拉与交互仍由 ComboBox 负责），并让列表行选择时「分类」自动切到该 mod 所属分类（如 vig → 滤镜）且过滤列表保持该行选中；所有修改路径（行选择、添加/更新、撤销、脚本应用、标记跳转）都会刷新显示。
- **缓动曲线图例 / 预览**：新增 `EasingCurveSurface`（缓动选择框下方实时显示所选缓动的 0→1 轨迹，含 Over/Back/Elastic/Bounce 越界）与 `EasingLegendSurface`（帮助页「缓动曲线图例」分类下列出全部 31 种缓动的小曲线图）。
- **帮助页重做**：原来的大段纯文本改为「分类下拉 + 结构化卡片」：每个分类（通用规则 / 变速手法 / 音符类 / 分轨流速 / 代理变换 / 裁剪 / 透明度 / 后期 / 滤镜 / 其他 / 试玩支持 / 缓动曲线图例）一个页面；mod 条目为卡片：mod 名 + 中文标题 + 作用域徽标（全局 -1 / 需代理 / 对象专属）+ 说明 + 取值提示。
- **加速 / 倒退 / 缓速拉长说明（参考 `☾ ◐ ◯ ◑ ☽(MooN).zip` 的 Encore.vsm）**：帮助新增「变速手法」分类：
  - 加速下落：velocity / scrollspeed > 1（MooN：`743,1,linear,1,1.4,velocity,-1`、`744,3,linear,1.4,1,velocity,-1` 等 1→1.4→1 的短促加速）；
  - 缓速拉长下落：velocity < 1（MooN 开头 `3,1,linear,1,0.4,velocity,-1`、`34,1,outSine,0.4,1,velocity,-1`；中段 1→0.75 持续 10.5 拍再 1.5 拍回 1）；
  - 急停 / 滞空：velocity = 0（MooN `554,3,linear,0,1,velocity,-1`）；
  - 快速倒退然后下落：把 velocity / scrollspeed 设为负值（如 -3）使滚动反向、再回到 1（示例 `X,0.5,outCubic,1,-3,velocity,-1` / `X+0.5,0.5,outCubic,-3,1,velocity,-1`；试玩按近似滚动积分支持负值倒流）；
  - MooN 的 boost 写法：`784.43,1,outCubic,0,20,boost_distance,-1` + `boost_time 500` + `velocity 1→0.75`，随后 `785.43,2,linear,20,0,boost_distance,-1` / `velocity 0.75→1`（先拉回/拉长再下落）；
  - 大位移：MooN 用 `yoffset`（如 `617.4,3,inOutQuad,5000,0,yoffset,-1`、`623.4,1,linear,311,0,yoffset,-1`），提醒 yoffset 影响全部音符视觉位置、不改判定。
- **版本号**：显示版本 `wildcanyon.0.1.2`（协议版本仍 1.3.0.0）；Android versionName `wildcanyon.0.1.2`，versionCode `13003`。

## wildcanyon.0.1.1 新增 / 修复

- **修复保存谱面弹窗**（“无法保存原谱面；软件缓存已保留 / The calling thread cannot access this object because a different thread owns it.”）：保存流程在后台线程回写保存状态时触发 `EditorSession.Changed`，新面板的事件处理直接操作了 Avalonia 控件。`FourKspSvPanel` / `FourKspVsmEditor` / `WildcanyonSvPanel` 的 `Changed` 处理改为经 `Dispatcher.UIThread` 派发到 UI 线程后再更新界面。
- **VSM 效果在编辑器内的侧边表示**：时间轴右侧（轨道右边）按拍显示 VSM 标记：`SV`（velocity / scrollspeed / scrollind*）、`FX`（其他 VSM mod）、`SV+FX`，同一拍多行显示 `×数量`；点击标记自动打开右侧 Timing → 4KSPSV → VSM 效果与脚本并定位到该拍附近的 mod。VSM 页顶部有「时间轴右侧显示 VSM 效果标记」开关，可随时关闭/打开显示（默认开启）。
  标记随 VsmRaw 变化（修改/撤销/换谱面）自动重建，重叠过近的标记会去重显示。
- **VSM 页内置帮助**：4KSPSV → VSM 效果与脚本 顶部新增「帮助：VSM 效果详解（按分类）」按钮/折叠面板，内置通用规则（行格式、值/缓动/重复/573613、proxy 与 !obj）、按分类的各 mod 说明（音符类/分轨流速/代理变换/裁剪/透明度/后期/滤镜，含取值、代理要求、对象归属）、其他（粒子/剧情故事板/对象专属）、以及 LumaChart 试玩近似渲染范围，可随时查阅。
- **bumper 优先级高于长条**：时间轴 4KSP 绘制顺序改为先画长条（hold 头尾/体、长 bumper），后画普通音符（bumper / 单键 / flick / EX），长条头和尾不再盖住 bumper；点击重叠处时优先级为 短音符（bumper 等）> 长条 > 背景装饰。试玩渲染同样先画长条再画 bumper。
- **染色 bumper 的 Malody 识别探索**：检查 MalodyV 4KSP 数据模型（`NoteVivid`：Width / Kind / HoldParts / HoldMsPerBeat；基类无颜色字段）与 `.vsc` 行结构（`Time, Type, Lane, Extra` 四列，Extra 仅 hold 尾时间/BPM 数据），MalodyV 4KSP 没有逐 Note 颜色字段，**染色 bumper 无法被 Malody 识别**，因此不写入导出（颜色仍只保存在 LumaChart 本地元数据与编辑器显示中）。
- **版本号**：显示版本 `wildcanyon.0.1.1`（协议版本仍 1.3.0.0，更新检查映射到 1.3.0.0 基线）；Android versionName `wildcanyon.0.1.1`，versionCode `13002`。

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
