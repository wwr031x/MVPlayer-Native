# MVPlayer Native 视觉美化规范与协作交接（v1）

> 2026-12-09 由豆包完成第一波「现有风格精致化」。
> 本文件可直接转发给 DeepSeek：豆包负责视觉/绘制层，DeepSeek 负责取流、音频、登录、接口等技术问题。
> 原始文件备份在 `docs/_backup_v1/`（仅 `Theme.cs`、`MainForm.Paint.cs`）。

---

## 1. 设计方向

- 保留现有「深色 + 青色强调（#00F5D4）+ 封面模糊背景 + 悬浮胶囊播放条」的 Mineradio 风格，不做推倒重来。
- 第一波目标：**可读性、统一性、细节质感**。不改变任何交互逻辑、命中区域和数据流程。
- 后续可选方向（待用户确认）：玻璃拟态强化 / 浅色主题 / 播放页布局重构 / 动效升级。

## 2. 设计令牌（`src/Core/Theme.cs`）

所有新绘制代码优先使用令牌，不要再写散落的魔数。

### 文字色阶

| 令牌 | 值 | 用途 |
|---|---|---|
| `Text` | #FFFFFF | 主标题、当前歌名 |
| `TextSoft` | 196,202,214 | 次级标题、hover 态歌名 |
| `TextSub` | **152,160,176（新增）** | 副标题、时间、歌手、辅助说明。比 TextDim 亮一档，保证压在模糊封面上可读 |
| `TextDim` | 126,133,148 | 一般弱化文字 |
| `TextFaint` | **88,94,106（原 74，全局提亮）** | 最次要的装饰文字、序号、占位符 |

> 注意：`TextFaint` 是全局改动，所有引用处都会略微变亮，属于预期内的可读性提升。
> 插件主题 `ApplyFromPlugin` 已同步覆盖 `TextSub` 与新的 `TextFaint`，浅色主题插件不会漏色。

### 字号阶梯（px，`FsXs` ~ `Fs3Xl`）

`10 / 11 / 12.5 / 13.5 / 15 / 17 / 22 / 25`

- 正文基准 12.5；卡片标题 15；页面大标题 25；播放页歌名 22。
- 现有代码里仍有大量字面量（14f、11.5f 等），后续迭代时逐步替换，**不要求一次性全改**。

### 间距阶梯（px，`SpXs` ~ `Sp2Xl`）

`4 / 8 / 12 / 16 / 24 / 32`

### 圆角

- `RadiusSm=10`（小封面、徽章、小按钮）
- `RadiusMd=14`（卡片、输入框、播放条封面）
- `RadiusLg=18`（大卡片、播放页封面）
- `CapsuleRadius=46`（播放胶囊）

### 表面层级（新增，跟随插件主题）

- `SurfaceCapsule`：播放胶囊渐变顶色（默认 23,26,33，alpha 228）。
- `SurfaceElevated`：悬浮面板/弹层（默认 22,25,32，alpha 244）。

### 版本号

`Theme.Version` 由 1 改为 **2**。`PaintSignature()` 把它纳入签名，改色后静态帧缓存会自动失效重绘。

## 3. 第一波具体改动

### `src/Core/Theme.cs`

1. 新增 `TextSub`；`TextFaint` 74→88。
2. 新增字号/间距/圆角令牌与 `SurfaceCapsule`、`SurfaceElevated`。
3. `ApplyFromPlugin` 同步新文字色与表面色；`Version=2`。

### `src/UI/MainForm.Paint.cs`

**播放胶囊 `PaintPlayerBar`**

- 胶囊渐变改为 `SurfaceCapsule → BgLift`，不透明度 232/244 → **246/252**，避免后面的歌单卡片透出来显脏；内高光 alpha 18→22。
- 左侧封面圆角 16→`RadiusMd(14)`；歌名 y 微调，歌手字号 11.5→12、颜色 `TextDim→TextSub`。
- 播放/暂停图标由 Unicode `▶/⏸` 改为**矢量多边形**（新增 `DrawPlayGlyph` / `DrawPauseGlyph`），跨 Windows 版本字形与居中一致；播放辉光略增强。
- 音量图标、播放模式文字 `TextDim→TextSub`。
- 进度时间字号 10→10.5、颜色 `TextFaint→TextSub`，位置上移 2px 贴近进度条。

**播放页 `PaintNow`（经典布局）**

- 歌名 20→22、歌手 12.5→13 且用 `TextSub`。
- 快捷键提示原来贴 `r.Bottom-20`，与悬浮进度条/时间重叠；移到封面信息组下方（`art.Bottom+88`），颜色用 `TextFaint`。
- 非经典（可视化）模式不再常驻该提示。
- 无歌词/加载中提示 `TextDim→TextSub`（`PaintLyricsPlain`）。
- 播放页背景遮罩 196→212，保证底部进度区在亮封面上清晰。

**首页 `PaintHome` / `PaintStage`**

- 首页背景遮罩 112→158；问候语副标题 `TextDim→TextSoft`；时钟日期 `TextDim→TextSub`。
- 「继续播放」「我喜欢」卡片内辅助文字提亮（`TextSub`/`TextDim`），行距微调。
- 「每日推荐」缩略图：高度由公式推导改为固定 46（窄宽时按比例收缩），**标题/描述位置改为按缩略图实际底部计算**，修复缩略图与文字间距过小/潜在重叠；描述用 `TextSub`。
- 平台日推小卡「N 首」、右下「滚轮查看更多」提亮。

### 验证截图

`docs/ui-v1/`：`before-playing.png`、`after-playing.png`、`before-home.png`、`after-home.png`、`after-search.png`。

## 4. 给 DeepSeek 的技术注意事项（重要）

1. **编译器是 C# 5**（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）。
   禁止：字符串插值 `$""`、`nameof()`、`?.`、表达式体成员、自动属性初始化器、`using static`。
   构建：在项目根目录执行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1`（约 5 秒，输出 `build\MVPlayer.exe`）。脚本会先杀掉运行中的 MVPlayer 进程。

2. **所有 UI 绘制集中在 `src/UI/MainForm*.cs` 与 `VizEngine.cs`**，`Theme.cs` 是唯一色板来源。新增颜色优先加令牌，不要在绘制代码里写 `Color.FromArgb` 魔数（品牌色、平台色除外）。

3. **静态帧缓存机制**：`MainForm.PaintSignature()` 决定是否复用离屏位图。
   - 改了颜色/字号/布局后，若界面"没刷新"，先确认 `Theme.Version` 或签名里的状态是否覆盖；
   - 新增需要逐帧变化的状态（动画、hover、拖拽）时，要把它加进 `PaintSignature()`，或把对应条件加入 `OnPaint` 的 `dynamicFrame` 判断，否则会贴旧帧。

4. **命中区域（Hit）**：每个可点区域通过 `AddHit(rect, action, tip)` 注册，倒序命中（后画的在上层）。
   调整绘制坐标时必须同步调整对应 `AddHit` 的矩形；纯视觉改动不要动 `AddHit` 与交互逻辑。

5. **GDI+ 性能约束**（这是自绘软件，不是 WPF）：
   - 不要在 `OnPaint` 里 `new Font/Brush/Pen`（`Pen2` 已缓存字体/画刷/圆角路径/阴影/辉光）；
   - 不要每帧 `new Bitmap`（`_backBuf` 已复用）；
   - 封面缩放走 `DrawCoverFill`，模糊/辉光走 `Gfx`/`Pen2` 的缓存接口；
   - 单块绘制异常会被 `Guard` 隔离，改完注意看 `%LOCALAPPDATA%\MVPlayerNative\logs\app.log` 有没有 `界面重绘出错`。

6. **主题插件兼容**：`IThemePlugin.ApplyFromPlugin` 会覆盖 `Theme` 静态字段。新增令牌若需要跟随主题，必须在该方法里同步赋值；`SurfaceCapsule/SurfaceElevated/TextSub` 已处理，后续新增同类字段照做。

7. **不要在美化中改动的已知技术限制**（README 已声明，属于接口/音频层问题，不是 UI bug）：
   - QQ/酷狗未登录不能播放；网易云免费账号仅 30 秒试听；
   - 酷狗我的歌单被 WAF 拒绝；汽水扫码依赖混淆签名、歌词接口返回 null；
   - WPF `MediaPlayer` 无法插入 DSP，均衡器只保存状态、不改变音频。

8. **真实控件**：搜索框是原生 `TextBox`（`MainForm.cs` 中创建，`ForeColor=Theme.Text`），不是 GDI 自绘；改其颜色/字体要改控件属性，且主题切换后需手动同步（当前主题插件不会回写 TextBox）。

## 5. 后续美化路线图（建议优先级，待用户拍板）

1. **设置面板 / 调音台 / 登录面板**：统一卡片、开关、滑块、分段控件的视觉（目前功能完整但样式偏旧）。
2. **歌单详情页（`PaintTracks`）与队列/歌单架滑出面板**：行高、hover、播放中状态、平台徽章统一。
3. **播放页布局重构**：封面与歌词的比例/对齐、歌词特效与经典模式的一致性、底部进度区与胶囊的关系（可考虑进度条内嵌胶囊顶部）。
4. **动效体系**：页面切换、面板滑入、卡片 hover、播放状态过渡的统一缓动（`Ease` 已有 OutCubic/InOutCubic/OutBack）。
5. **浅色主题**：`Theme` 已具备插件覆盖能力，主要工作量在写一套浅色 `IThemePlugin` 并核对所有半透明叠加（`Theme.White/Black/Alpha`）。
6. **窗口与图标**：标题栏按钮、应用图标、空状态插画/占位图。

## 6. 回滚

- 直接用 `docs/_backup_v1/` 下的两个文件覆盖 `src/Core/Theme.cs`、`src/UI/MainForm.Paint.cs`，重新 `build.ps1` 即可。
- 本次只改了这两个源文件，未改任何接口、数据结构、设置项与资源文件。
