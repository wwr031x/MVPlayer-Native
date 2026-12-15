# Folia（上游 `chthollyphile/folia-major`）可视化源码移植规格

> **适用对象**：`D:\MVPlayer-Native`（C# / GDI+ 原生播放器）的歌词可视化模块重写。
> **取码来源**：`https://github.com/chthollyphile/folia-major`，分支 `main`，2026-11-15 取码。
> **取码方式**（供复核）：本机无 git，`raw.githubusercontent.com` 直连超时，GitHub API 未认证限流（60 次/时）用尽，最终统一走 jsDelivr：
> `https://cdn.jsdelivr.net/gh/chthollyphile/folia-major@main/<path>`，落盘镜像到 `C:\Users\User\Downloads\deepseek\.folia-src\<path>`（共 760 个文件，27 个 5xx 重试失败，缺失文件在正文中逐一标注）。
> **本文所有 `文件:行号` 都相对于仓库根目录**，路径中的 `src/components/visualizer/` 为可视化根目录。
>
> **口径声明**（避免误读）：
> 1. 17 个内建模式 + 2 个示例 mod 模式 = 19 个真实存在的可视化模式，清单见第一章。仓库里**没有**其它可视化模式；`src/library/suites/`（bravais/grid/tui）是 library 页面的 UI 套件，**不是**可视化，已排除。
> 2. 每个模式一节，固定五小节。**Canvas2D/DOM 类模式给出可直接照抄的算法与全部魔数**；PixiJS/three.js/裸 WebGL 类模式的"每帧算法"给到**管线级 + 关键参数**（GLSL 全文不逐行转抄，但每个管线的入口、混合模式、shader 文件与音频输入点都给到行号），因为这批模式在 GDI+ 上不可能像素级重放，只能重做观感。
> 3. 文中"源码未实现"= 该功能在仓库里只有类型/接口/开关，没有渲染实现。

---

# 第一部分 模式清单与全局架构

## 一、模式清单表

模式 id 来自 `src/types/visualizerModes.ts:15-33`（`BUILTIN_VISUALIZER_MODES`，共 17 个）+ 两个 mod 注册的 `mod:<modId>:<modeId>`；`order` 与中文名/一句观感来自各 `entry.tsx` 的 `entry` 定义（`order`、`labelFallback` 与作者自写注释）。

| 模式 id | 中文 / 英文名 | order | 源码主目录 | 一句话观感（取自 `entry.tsx` 注释） | 渲染技术栈 |
| --- | --- | --- | --- | --- | --- |
| `sonnet` | 商籁 / Sonnet | 10 | `src/components/visualizer/sonnet/` | 海报式边框与角标 | **PixiJS(WebGL2)**，`createSonnetPixiRuntime.ts` |
| `tempera` | 凝彩 / Tempera | 20 | `.../tempera/` | 上下色块分割与分割线 | **PixiJS(WebGL2)** + 自定义 `Program`（`temperaProgram.ts`）+ Canvas2D 墨闪叠加（`temperaInkFlash.ts:144`） |
| `lumiere` | 绘光 / Lumiere | 25 | `.../lumiere/` | 自顶而下的光柱照亮一行字 | **PixiJS(WebGL2)**（`createLumierePixiRuntime.ts`）+ 自定义 bloom filter |
| `hanabi` | 花火 / Hanabi | 26 | `.../hanabi/` | 一道升空尾迹，顶上开一朵花 | **PixiJS(WebGL2)** + bloom（`createHanabiPixiRuntime.ts:418`）+ Canvas2D 星空底（`hanabiSky.ts:54`） |
| `machi` | 町景 / Machi | 27 | `.../machi/` | 一间小店，屋顶一块牌子，斜斜的雨 | **three.js `THREE.WebGLRenderer`**（`createMachiRuntime.ts:185,312`），经 `pixi/pixiRuntimeHost.ts` 托管 |
| `nebbia` | 雾笺 / Nebbia | 29 | `.../nebbia/` | 一扇窗，雾上手指写的一笔，几颗水珠 | **裸 WebGL2**（`nebbiaGl.ts:78`，六套 shader、`RGBA16F` 预渲染） |
| `classic` | Luminous | 30 | `.../classic/` | 单行居中歌词，逐字点亮 | **DOM/CSS + framer-motion**（无 canvas） |
| `cadenza` | Mindscape | 40 | `.../cadenza/` | 字符散落成云，焦点字被光圈套住 | **Canvas2D 画字形 + DOM 覆盖层画发光**（`VisualizerCadenza.tsx:94,228`） |
| `partita` | 云阶 / Partita | 50 | `.../partita/` | 逐行向右下错落的阶梯 | **DOM/CSS**（复用 `GlowWord`，无 canvas） |
| `fume` | 浮名 / Fume | 60 | `.../fume/` | 主歌词超出画面边界，背后叠着淡化的上下文 | **Canvas2D 文字光栅 + DOM**（`fumeCanvasText.ts:84`、`fumeLiveRaster.ts:99`） |
| `tilt` | 倾诉 / Tilt | 70 | `.../tilt/` | 主行水平，副行倾斜 | **DOM/CSS**（`VisualizerTilt.tsx` 29KB，无 canvas） |
| `claddagh` | 回环 / Claddagh | 80 | `.../claddagh/` | 倾斜的椭圆轨道 | **DOM/CSS 3D transform**（`CladdaghRingLine.tsx` 35KB，无 canvas） |
| `monet` | 莫奈 / Monet | 90 | `.../monet/` | 左侧关键字，右侧立绘 | **DOM/CSS + Canvas2D 背景（worker 里画）**（`monetBackground.worker.ts:28`） |
| `pendolo` | 时计 / Pendolo | 100 | `.../pendolo/` | 左侧齿轮，右侧歌词 | **WebGL2 优先 + Canvas2D 回退**（`pendoloClockworkWebGL.ts` / `pendoloClockworkDraw2d.ts:172-459`） |
| `cappella` | 群唱 / Cappella | 110 | `.../cappella/` | 左右交替的对话气泡 | **DOM/CSS**（无 canvas） |
| `diorama` | 镜台 / Diorama | 120 | `.../diorama/` | 不同景深上的方块 | **three.js / R3F**（`DioramaScene.tsx`）+ Canvas2D 文字光栅（`dioramaTextRaster.ts:117`） |
| `still` | 静止 / Still | 130 | `.../still/` | 三行静态歌词 | **DOM/CSS**，`background: false` |
| `mod:sample-aurora-visualizer:aurora-text` | 虹光 / Aurora | 420 | `mods/sample-aurora-visualizer/` | 逐字 HSL 渐变 + textShadow 的文字模组 | **DOM/CSS**（非 canvas） |
| `mod:visualizer52hz:rings` | 52Hz / 52Hz | 430 | `mods/visualizer52hz/` | 写字处扩散出的年轮 | **PixiJS + 自定义 GLSL filter**（`rippleFilter.mjs:189-200`） |

**图例 / 移植分级**（GDI+ 侧的判定依据）：

| 等级 | 含义 | 模式 |
| --- | --- | --- |
| **A：可直接照抄** | 布局与绘制都是 CPU 数学，GDI+ 用 `Graphics`/`DrawString`/`LockBits` 能 1:1 还原 | `classic`、`partita`、`tilt`、`still`、`cadenza`（字形部分）、`cappella`、`claddagh`、`monet`、`aurora-text` |
| **B：需重做绘制但算法可搬** | 有 blend/blur/glow 之类的合成效果，需用 `LockBits` 叠加或预渲染精灵替代 | `pendolo`（自带 2D 回退）、`fume`、`52hz`、`tempera`（墨闪层）、`hanabi`（星空层）、`diorama`（文字层） |
| **C：只能重做观感** | 依赖 GPU 着色器/3D 场景，逐帧状态无法在 GDI+ 重建 | `sonnet`、`lumiere`、`nebbia`、`machi`、`tempera` 主体、`hanabi` 主体、`diorama` 主体、`lumiere` |

---

## 二、全局架构（读各模式前的必要背景）

- **统一入口**：`src/components/visualizer/registry.tsx` 用 `import.meta.glob('./*/entry.tsx', { eager: true })` 发现模式（:15），按 `order` 排序（:36），并用 `assertBuiltinModeList` 在启动时校验与 `BUILTIN_VISUALIZER_MODES` 一致（:48）。mod 贡献的模式经 `appendVisualizerEntry` 追加（:85-93），id 自动带 `mod:<modId>:` 前缀。
- **共同输入**：`definition.ts` 的 `VisualizerSharedProps` 是所有模式的入参契约（`README.md:110-112`）：`MotionValue<number> currentTime`（歌曲时钟，秒）、`Line` 歌词（含 `words[]`、`renderHints`）、`Theme`、`audioPower: MotionValue<number>`（0..255）、`audioBands: AudioBands`（`bass/lowMid/mid/vocal/treble`，均为 `MotionValue<number>`，0..255）、`staticMode`、`lyricRenderScale` 等。
- **音频量的单位统一约定**：`audioPower` / `audioBands.*` 都是 **0..255**，模式里普遍写成 `xxx.get() / 255` 再 clamp 到 0..1（例：`cadenza/VisualizerCadenza.tsx:295`、`diorama/DioramaScene.tsx:434-435`）。52Hz mod 是例外，宿主给 mod 的 `ctx.audio.getPower()` 已经是 0..1（`mods/visualizer52hz/stage.mjs:71`）。
- **节拍不是从音频现算的**：内建模式的"动感"来自 `src/services/beatFx/` 预分析的节拍轨。模式侧只读 `getBeatEffectStrength(id)` / `getBeatFxEvents()` / `beatImpact` / `downbeatImpact`（`createHanabiPixiRuntime.ts:5-16`、`createNebbiaRuntime.ts:27-32`、`tempera/createTemperaPixiRuntime.ts:222,574`），效果 id 见 `services/beatFx/beatEffects.ts` 的 `BEAT_EFFECT_IDS`。**移植时必须自建节拍检测器**，52Hz 的 `beatDetector.mjs`（见其小节）是最小可用实现。
- **换模式时的过渡**：柔焦过渡在 `styleTransition/softFocus.ts`（`README.md:321`），各模式的入场/离场在自身 variants 里。


---

# 第二部分 各模式详解

> 按渲染技术栈分组，组内按仓库 order 排列。标注 **A** 的模式可 1:1 照抄算法与魔数；**B** 需重做绘制但算法可搬；**C** 只能重做观感（依赖 GPU 着色器/3D 场景）。

## sonnet（商籁，order 10）

> 源码：`src/components/visualizer/sonnet/`（`createSonnetPixiRuntime.ts` 等）。**PixiJS（WebGL）**——场景图 + 自定义 GLSL。观感：海报式边框与角标，歌词像印刷品一样摆在版面里。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `sonnet/entry.tsx` | `modeId: 'sonnet'`、`order: 10`、`labelFallback: '商籁'` |
| `sonnet/createSonnetPixiRuntime.ts:87-88` | 构造参数里的 `audioPower`、`audioBands`（可选，`staticMode` 下不接） |
| `sonnet/createSonnetPixiRuntime.ts:132` | `private readonly readBeatFx = createSonnetBeatFxReader()` —— 每帧把 beat 事件读成一份快照 |
| `sonnet/createSonnetPixiRuntime.ts:413` | `const beatFx = this.options.staticMode ? null : this.readBeatFx(this.options.audioBands, this.options…)` |
| `sonnet/createSonnetPixiRuntime.ts:277` | `creditsContainer.addChild(buildSonnetCreditsPoster(...))`（结尾字幕海报） |
| 渲染：**WebGL** | PixiJS `Application` + 多张 RenderTexture |

### 每帧算法

```text
1. beatFx = readBeatFx(audioBands)                        // :413，每帧一次
2. 更新版面：标题框/正文行/角标/页码/分割线（场景图节点属性）
3. 文字层：每个文本对象 → 一张 RenderTexture → 后处理
   后处理层 blendMode = 'screen'                          // sonnetPostProcess.ts:84
   色差：caCyan / caRed 两层，blendMode = 'screen'         // sonnetTextViewBuilder.ts:278,284
4. credits 海报（结尾）：creditsContainer.alpha = posterAlpha   // :499
5. beatFx 叠加在版面上（边框脉冲/墨点）
```

### 颜色规则

- 主色 `theme.primaryColor`，强调 `theme.accentColor`；`screen` 混合用来做"印刷油墨叠印"和色差（青/红两通道）。
- 文字颜色由主题逐词色提供（`theme.wordColors`），与 classic/cadenza 同源。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 版面换行 | 行时序（`currentTime`） |
| 边框/角标脉冲 | **beatFx**（`source: 'beats' \| 'drums' \| 'stems'`，见 `src/services/beatFx/`） |
| 色差强度 | `audioPower` |
| 结尾海报 | `posterAlpha` 随时间淡入 |

### GDI+ 落地难点

- **不可直接移植**：核心是 PixiJS 场景图 + `screen` 混合 + 逐帧 RenderTexture 后处理。
- **可移植的部分**：海报版式（边框、角标、页码、分割线、多栏文本）是纯排版，用 GDI+ `DrawRectangle`/`DrawLine`/`DrawString` 完全能做出 90% 观感；`screen` 混合可用 `LockBits` 自己实现（`out = 255 - (255-a)*(255-b)/255`）。
- 色差可用"同一文本绘制三次、R/B 通道偏移 1–2px、加色叠加"近似。

---

## tempera（凝彩，order 20）

> 源码：`src/components/visualizer/tempera/`。**PixiJS（WebGL）** + 一个专门的逐像素 filter。观感：画面被上下两块色域分割，中间一条分割线，文字像颜料压印。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `tempera/entry.tsx` | `modeId: 'tempera'`、`order: 20`、`labelFallback: 'Tempera'` |
| `tempera/createTemperaPixiRuntime.ts:20` | `import { linkPixiPrograms } from '../pixi/pixiProgramLinks'`（多 program 链） |
| `tempera/createTemperaPixiRuntime.ts:26-27` | `TemperaInkFlash` + `getBeatEffectStrength` / `getBeatFxHeard`（beat 强度与"被听见"判定） |
| `tempera/createTemperaPixiRuntime.ts:157-158` | 注释原文："智能动感模式「墨染奥行」's ink: the stain and the ink flash, between the scenes and the overlay"，字段 `private inkFlash!: TemperaInkFlash` |
| `tempera/createTemperaPixiRuntime.ts:222,574` | `inkFlash` 的触发与绘制调用 |
| `tempera/createTemperaPixiRuntime.ts:594-595` | `strength` / `heard` 传给墨染 |
| `tempera/temperaInkFlash.ts:144` | `getContext('2d')` —— **墨染这一层是 Canvas2D**，可直接移植 |
| 缺失文件 | `tempera/temperaCamera.ts`、`tempera/temperaMotionEasing.ts`（jsdelivr 取不到，**文件缺失**；被 `createTemperaPixiRuntime.ts` import） |

### 每帧算法

```text
1. beatStrength = getBeatEffectStrength(...)；heard = getBeatFxHeard(...)   // :594-595
2. 场景重绘（PixiJS）：
   - 上色块 / 下色块 / 分割线（几何按视口比例，随行切换变化）
   - 文字层
3. temperaDifferenceFilter 逐像素处理：把某区域做反色/差值（`temperaDifferenceFilter.ts`）
4. inkFlash（Canvas2D）叠在最上层：墨点扩散 → 淡出
   ink 由 beatStrength 触发，heard 决定是否实际画
```

### 颜色规则

- 两色域来自主题（`primaryColor`/`accentColor` 的明暗变体），中间分割线为对比色。
- 墨染颜色 = 主题色 × `strength`；逐像素 filter 做反色，所以部分区域看起来像负片。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 色块分割位置 | 行进度 + 相机弹簧（`temperaCamera.ts`，**文件缺失**，只能从调用点反推参数） |
| 墨染 | **beatFx**：`getBeatEffectStrength`（0..1）+ `getBeatFxHeard`（布尔） |
| 反色强度 | `audioPower` |

### GDI+ 落地难点

- 主体是 PixiJS + 自定义 filter → **不可直接移植**；两个 filter 的效果（逐像素反色、墨染）中，**墨染本身是 Canvas2D，可 1:1 移植到 GDI+**（`Bitmap.LockBits` 做径向 alpha 扩散即可）。
- 逐像素反色在 GDI+ 里必须用 `LockBits`（`Graphics` 无颜色矩阵反相），或用 `ImageAttributes.SetColorMatrix` 的 `-1` 系数矩阵（更快）。
- 色块分割是纯几何 → 直接 `FillRectangle`。

---

## lumiere（绘光，order 25）

> 源码：`src/components/visualizer/lumiere/`。**PixiJS（WebGL），WebGL only**（无 Canvas2D 回退）。观感：自顶而下的光柱照亮一行字。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `lumiere/entry.tsx:14-17` | `modeId: 'lumiere'`、`order: 25`、`labelFallback: '绘光'` |
| `lumiere/createLumierePixiRuntime.ts:62-63,127` | `createLumiereAudioSampler` 建立音频采样器 |
| `lumiere/createLumierePixiRuntime.ts:465-466` | `setAudioSources(...)` 把 `audioPower`/`audioBands` 接进去 |
| `lumiere/lumiereAudio.ts:75-76` | 采样器读 `bass` 与 `treble` |
| `lumiere/createLumierePixiRuntime.ts:76-78` | `REBUILD_DEBOUNCE_MS = 220`、`MIN_WIDTH = 320`、`MIN_HEIGHT = 240` |
| `lumiere/credits.ts:180-181` | `createBloomFilter(...)`（结尾字幕后处理泛光） |

### 每帧算法

```text
1. sampler.sample(audioBands) → { bass, treble }（0..1 归一化）
2. 光柱：若干条从画布顶部向下的锥形/柱状高光，位置按歌词行的字素列
   长度、亮度受 bass 调制，抖动受 treble 调制
3. 文字：PixiJS Text → RenderTexture，叠在光柱之上（加色/滤色）
4. bloom：晕光后处理（阈值提亮 + 多级模糊叠加）
```

### 颜色规则

- 光柱 = 主题强调色的加色变体（`screen`/`add` 混合），文字 = 主题正文色。
- 亮度随 bass 上升，色相不随能量变（只变强弱）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 光柱长度/亮度 | `bass`（低频能量） |
| 光柱抖动 | `treble` |
| 行切换 | 行时序 |
| 节拍 | 无独立 beat 事件，走 audioBands |

### GDI+ 落地难点

- **不可直接移植**（WebGL only + bloom）。但"光柱"本质是**预渲染的软边矩形/锥形位图 + 加色叠加**，GDI+ 完全能做：
  1. 预生成一张"从上到下 alpha 渐隐"的白色条带位图；
  2. 每帧用 `ColorMatrix` 染色成主题色、按 bass 改整体 alpha；
  3. 用 `LockBits` 做加色叠加（`out = min(255, a+b)`），或多条低 alpha 叠画近似。
- bloom 用"高斯模糊 + 提亮阈值 + 加色叠加"三步即可，模糊用可分离盒式模糊 ×3。

---

## hanabi（花火，order 26）

> 源码：`src/components/visualizer/hanabi/`。**PixiJS（WebGL）+ bloom**，WebGL only。观感：一道升空尾迹，顶上开一朵花。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `hanabi/entry.tsx:17-20` | `modeId: 'hanabi'`、`order: 26`、`labelFallback: '花火'` |
| `hanabi/createHanabiPixiRuntime.ts:73-75` | `REBUILD_DEBOUNCE_MS = 220`、`MIN_WIDTH = 320`、`MIN_HEIGHT = 240` |
| `hanabi/createHanabiPixiRuntime.ts:77-78` | `DARK_SKY = 0.5`、`NIGHT_BACKGROUND = '#0b0d24'`（夜空配色） |
| `hanabi/createHanabiPixiRuntime.ts:81` | `resolveRenderResolution(devicePixelRatio, renderScale)` |
| `hanabi/createHanabiPixiRuntime.ts:418` | `createBloomFilter({ strength: …, threshold: 0.5, knee: 0.3, levels: 5, spread: 0.85, tint: [1,...] })` |
| `hanabi/hanabiSky.ts:54` | `getContext('2d')` —— 夜空/星点层是 **Canvas2D**，可移植（**文件缺失**：`hanabi/credits.ts`） |

### 每帧算法

```text
1. 夜空：DARK_SKY = 0.5 的暗底 + #0b0d24，星点闪烁（Canvas2D 层，hanabiSky.ts）
2. 火箭尾迹：粒子从底部升空（位置/速度积分），尾迹用渐变线段
3. 开花：到顶点后生成若干粒子，向四周扩散并受重力下坠，亮度衰减
4. 文字层：歌词（随行出现）
5. bloom 后处理：threshold 0.5 / knee 0.3 / levels 5 / spread 0.85 → 把亮部晕开
```

### 颜色规则

- 天空 `#0b0d24`；花火粒子按主题 `accentColor` → `primaryColor` 的渐变，随粒子寿命从亮到暗。
- `tint` 数组与 bloom 一起调色（`bloomFilter.ts:109` 的 `strength` 定义处）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 开花时机 | 行/段边界 + 音频峰值 |
| 粒子寿命/亮度 | 纯时间积分（每帧 `dt`） |
| 节拍 | beatFx（`hanabi.*` 效果 id） |

### GDI+ 落地难点

- **不可直接移植**（PixiJS + bloom）。可移植的是"夜空层 + 粒子系统"：粒子就是 `FillEllipse` + alpha 衰减，用 `LockBits` 做加色叠加即可。
- bloom 同 lumiere：模糊 + 阈值提亮 + 加色。
- 粒子数多时（几百个）GDI+ 逐粒子 `FillEllipse` 可接受，但**必须**关掉平滑模式或用预渲染 sprite（8×8 软边圆点）——`DrawImage` 比 `FillEllipse` 快一个数量级。

---

## machi（町景，order 27）

> 源码：`src/components/visualizer/machi/`（`engine/` 子目录 30+ 文件）。**three.js（WebGL）**，由 `pixi/pixiRuntimeHost.ts` 的 `useVisualizerPixiHost` 托管生命周期。观感：一间小店，屋顶一块牌子，斜斜的雨。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `machi/entry.tsx:44-47` | `modeId: 'machi'`、`order: 27`、`labelFallback: '町景'` |
| `machi/createMachiRuntime.ts:185` | 类型声明 `renderer: THREE.WebGLRenderer` |
| `machi/createMachiRuntime.ts:312` | `new THREE.WebGLRenderer({ antialias: false, alpha: …, powerPreference: 'high-performance' })` |
| `machi/createMachiRuntime.ts:821` | `audio.step(audioPower.get(), clock.delta)` —— 音频驱动每帧场景状态机 |
| `machi/engine/camera.ts`（22.8KB） | 相机轨道/呼吸 |
| `machi/engine/fx/lensPass.ts`（21.4KB） | 镜头后处理（色差/暗角/雨滴折射） |
| 缺失文件 | `machi/engine/environment.ts`（**文件缺失**） |

### 每帧算法

```text
1. clock.delta 推进
2. audio.step(audioPower.get(), delta) → 场景状态（招牌摆动/灯光明暗/雨强）   // :821
3. 相机：轨道微动 + 呼吸（engine/camera.ts）
4. 场景：招牌 mesh、店面、雨（实例化线段）、地面反射
5. 后处理：lensPass（暗角、色差、雨滴扰动）
```

### 颜色规则

- 夜景暖光：招牌 = `accentColor` 发光；背景 = `primaryColor` 的暗调；雨/地面积水反射场景色。
- 颜色几乎全在 shader 里算（发光用 add 混合）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 招牌摆动 | `audioPower` → `audio.step` |
| 雨强/风向 | 时间 + 能量 |
| 相机 | 时间（正弦） |
| 节拍 | beatFx（`machi.*`） |

### GDI+ 落地难点

- **完全不可移植**：真 3D（three.js + 透视投影 + 深度缓冲 + 后处理）。
- 若要 GDI+ 复刻，只能**预渲染**：把场景烘焙成一张静态背景（或几层视差图），招牌单独画一个发光矩形，雨用 2D 线段粒子近似。观感能到 60%，但失去镜头运动。

---

## nebbia（雾笺，order 29）

> 源码：`src/components/visualizer/nebbia/`（20+ 文件）。**裸 WebGL2**（`nebbiaGl.ts:78` `getContext('webgl2', { antialias: false, … })`），六个着色器程序、RGBA16F 预渲染、楼群缓存。观感：一扇窗，雾上手指写的一笔，几颗水珠。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `nebbia/entry.tsx:36-39` | `modeId: 'nebbia'`、`order: 29`、`labelFallback: '雾笺'` |
| `nebbia/nebbiaGl.ts:8` | `import { canRenderFogToFloat, NebbiaProgramBuild } from './nebbiaPrograms'` |
| `nebbia/nebbiaGl.ts:37,43,82,87` | `locate()` 取 uniform/attrib 位置；`NebbiaProgramBuild(gl, fogOK, scene, glass)`；attribute 绑定写死："`aPos 0`；`aCorner 0、aRect 1、aParam 2`；遮罩 `aCorner 0、aSeg 1、aParam 2`" |
| `nebbia/nebbiaGlUtils.ts:46` | `createProgram(...)`（着色器编译/链接工具） |
| `nebbia/createNebbiaRuntime.ts:30-32` | beat 效果 id：`AQUA_BEAT = BEAT_EFFECT_IDS.nebbiaAquaBeat`，部件 `jelly` / `weed` / `spot` |
| `nebbia/createNebbiaRuntime.ts:228` | `aquaBeats()` 取一次 beat 快照 |
| `nebbia/VisualizerNebbia.tsx:75` | 读 `vocal` 频段（人声触发雾气扰动） |
| `nebbia/nebbiaBreath.ts:59` | `getContext('2d')` —— 呼吸/水珠层是 **Canvas2D**，可移植 |
| 缺失文件 | `nebbia/nebbiaSceneCommonGlsl.ts`、`nebbia/nebbiaSnow.ts`（**文件缺失**） |

### 每帧算法

```text
1. 背景楼群（缓存纹理）→ 玻璃窗
2. 雾：RGBA16F 浮点预渲染（canRenderFogToFloat 为真时），否则 8bit 回退
3. 手指写的一笔：沿字素路径的雾被擦开（mask 程序）
4. 水珠：呼吸/凝结（nebbiaBreath.ts，Canvas2D）
5. 鱼缸装饰：jelly / weed / spot 三个部件的 beat 动画
6. 合成：玻璃 + 雾 + 水珠 的固定顺序（nebbiaPrograms.ts 里绑定的 program 顺序）
```

### 颜色规则

- 冷色雾（主题 primary 稀释），楼群暖色点点灯光；`vocal` 高时雾被推开发亮。
- 所有颜色在 shader 里以 uniform 传入，主题切换=重传 uniform。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 雾呼吸 | 时间正弦 + 极缓慢噪声 |
| 雾被擦开 | 字素显现进度（行时序） |
| 水珠 | 时间 + `vocal` |
| 鱼缸 | `aquaBeats()`（beat 快照） |

### GDI+ 落地难点

- **不可直接移植**（WebGL2 + RGBA16F + 多 program）。
- 可移植的替代：GDI+ 画"雾玻璃窗"= 一张带噪声 alpha 的位图 + 文字作为 mask 擦除（`LockBits` 相加/相乘），加几个水珠软边圆点。**"雾上写字"的观感用 2D 能还原到 80%**。

---

## diorama（镜台，order 120）

> 源码：`src/components/visualizer/diorama/`（`DioramaScene.tsx` 大文件 + `cameraPath.ts` + `dioramaTextRaster.ts`）。**three.js / React Three Fiber**。观感：不同景深上的方块，像看进一个陈列盒。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `diorama/entry.tsx:15-18` | `modeId: 'diorama'`、`order: 120`、`labelFallback: '镜台'` |
| `diorama/DioramaScene.tsx:42` | `getBeatFxFiredCounts` / `isBeatFxReady`（beat 事件计数） |
| `diorama/DioramaScene.tsx:94` | 注释：粒子按"圆周 = 每环的光点数，径向 = 壳厚方向的层数"分布 |
| `diorama/DioramaScene.tsx:153-159` | `lineMeshRefs` / `lineMatRefs`（每行一个 mesh + 材质）、`unitsGroupRef` |
| `diorama/DioramaScene.tsx:434-435` | `treble01`/`power01` = `min(1, x/255) * audioK`（**0..255 → 0..1 归一化 + 可调系数**） |
| `diorama/DioramaParticleField.tsx:276-278` | `bass`/`treble` 同样 `/255` 归一化 |
| `diorama/dioramaTextRaster.ts:46,117,163` | `getContext('2d')` —— 文字先光栅成纹理（**这部分可移植**） |

### 每帧算法

```text
1. treble01/power01 = clamp(x/255, 0, 1) * audioK            // :434-435
2. 相机沿 cameraPath.ts 的样条移动
3. 每个歌词行 → 一个 mesh（平面），贴 dioramaTextRaster 生成的文字纹理
4. 粒子场：按圆周/径向分布，受 bass/treble 缩放
5. beatFx：getBeatFxFiredCounts → 触发方块脉冲
```

### 颜色规则

- 每个方块按景深给不同亮度（雾气衰减）；文字纹理本身是主题色。
- bass 提升近处方块亮度，treble 提升粒子闪烁。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 相机路径 | `currentTime` 归一化到整首（`cameraPath.ts`） |
| 方块脉冲 | beatFx 计数 |
| 粒子 | bass/treble（0..1） |

### GDI+ 落地难点

- **不可直接移植**（真 3D + R3F）。
- 可移植部分：`dioramaTextRaster.ts` 的文字纹理生成（Canvas2D → 位图），GDI+ 直接 `DrawString` 到 `Bitmap` 即可。
- 2D 近似：按 `cameraPath` 的 z 值做**透视缩放 + 模糊分层**，方块用 `FillRectangle` + alpha 叠加，能做出"镜台"错觉。

---

## aurora-text（虹光，order 420，示例 mod）

> 源码：`mods/sample-aurora-visualizer/client.mjs`（4792B）+ `mod.json`（406B）。**纯 DOM/CSS**，逐字 `<span>` + `hsl` 渐变 + `textShadow`。这是仓库里唯一一个"用 mod 接口注册可视化模式"的完整示例，**也是最小可移植样板**。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `mods/sample-aurora-visualizer/mod.json` | `folium: 1`、`id`、`name`、`version`、`client: "client.mjs"`、`preview`（字段集合与 52Hz 同构，见 `## 通用基础设施`） |
| `mods/sample-aurora-visualizer/client.mjs:120-125` | `folium.registries.visualizers.register({ id: 'aurora-text', label: { 'zh-CN': '虹光', en: 'Aurora' }, order: 420, mount, settings })` |
| 模式 id 前缀 | 宿主侧拼成 `mod:<modId>:aurora-text`（`src/components/visualizer/registry.tsx:80-93`） |
| 音频 | `mount(container, ctx)` 的 `ctx` 提供当前行/时间/音频；**不是 canvas 渲染，全部是 DOM 节点样式** |

### 每帧算法

```text
1. 把当前行按字素拆成 <span>（每个字一个）
2. 每个字素的样式：
   color = hsl(色相, 饱和度%, 亮度%)，色相按字素索引在基色附近循环
   textShadow = 多层发光（软边）
3. 随歌词行进度推进，逐字亮起（切换 color/textShadow/opacity）
4. 无 canvas，无 WebGL
```

### 颜色规则

- `hsl` 循环彩虹：色相随字素索引递增、随行号偏移，形成"虹光"。
- 发光颜色 = 字色本身（`textShadow` 同色），亮度较高。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 逐字点亮 | 行/字时序（`ctx` 提供的当前时间） |
| 色相漂移 | 时间（缓慢）或字素索引 |
| 节拍 | 无 |

### GDI+ 落地难点

- **最简单可移植**：`DrawString` 逐字素绘制 + 每字一个 `hsl→RGB` 换算（`Color.FromArgb`）。
- 发光 = 同 classic 的模糊 alpha 贴图；"虹光"= HSV 色相环（`Color.FromArgb` 前把 HSV 转 RGB）。
- 注意：这是 **mod 贡献的模式**，C# 侧没有 mod 系统时，应把它**内建**成一个普通模式。


---

# 第三部分 Canvas2D / DOM 文字类模式（A 级主力）

## classic（Luminous，order 30）

> 源码：`src/components/visualizer/classic/`（`entry.tsx` 1598B、`tuning.ts` 2.9KB、`Visualizer.tsx` 22KB / 446 行）。DOM/CSS + framer-motion，**无 canvas**（全目录 `getContext(` 零命中）。逐词布局复用 `../GlowWord.tsx`、`glowWordVariants.ts`、`wordGlow.ts`、`glowWordTiming.ts`。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `classic/entry.tsx:13-16` | `modeId: 'classic'`、`order: 30`、`labelFallback: 'Luminous'`、`previewSeed: 'classic'` |
| `classic/Visualizer.tsx:80-81` | 从 `sharedProps` 取 `audioPower`、`audioBands`，但**只透传给 `VisualizerShell`**（`:346-347`）用于背景光晕；歌词文字的动画**完全不读音频**（全目录只有这两处出现 `audio`） |
| `classic/Visualizer.tsx:288`（cadenza 同款）| 唯一的时间源：`currentTime`（`MotionValue<number>`，歌曲秒），逐词比较 `word.startTime`/`word.endTime` |
| `classic/Visualizer.tsx:136-145` | 字号由 `lineFontScale` 决定：主行 `clamp(2.25*lineFontScale rem, 6*lineFontScale vw, 4.5*lineFontScale rem)`；空行/间奏 `clamp(1.5, 3.5, 2.25)`；翻译/下一行另有阶梯（见 `partita` 一节同构写法） |
| `classic/Visualizer.tsx:181-188` | 与 CSS 等价的像素字号函数 `getPixelFontSize`：`rem = 16`、`minPx = 2.25*fontScale*16`、`valPx = 6*fontScale*width/100`、`maxPx = 4.5*fontScale*16`，返回 `max(minPx, min(valPx, maxPx))` |

### 每帧算法

classic **没有逐帧绘制循环**：几何在换行时一次性算好（`useMemo`，`:177-300`），每帧只有 framer-motion 在动画（CSS transform/opacity/filter）。所以移植时"每帧"= 用 `currentTime` 求每个词的三态与包络。

**1. 逐词基础几何（确定性随机，换行后固定）**（`:191-217`）：

```text
baseSpread = chaotic ? 60 : calm ? 0 : 20          // :191
baseRotate = chaotic ? 30 : calm ? 0 : 5           // :192
random(offset) = frac(sin(seed + i + offset) * 10000)     // :204-207，seed 来自 activeLine（换行变）
scale        = chaotic ? 0.8 + random(4)*0.6 : 1.1 + random(4)*0.2      // :211
rotate       = enableWordRotation ? (random(3)-0.5) * baseRotate * 2 : 0 // :212
passedRotate = enableWordRotation ? (random(8)-0.5) * 45 : 0             // :213
offset.x     = (random(1)-0.5) * baseSpread * 2    // :215
offset.y     = (random(2)-0.5) * baseSpread * 2    // :215
```

**2. 间奏行特例**（`:230-241`）：`isInterlude` 时该词 `x:0`、`y:(random(2)-0.5)*15`、`rotate:0`、`scale:1.5`、`marginRight:'3rem'`、`alignSelf:'center'`、`passedRotate:0`。

**3. 词间距（防重叠）**（`:248-288`）：

```text
marginRight = chaotic ? `${random(5) * 1.5}rem` : '0.8rem'      // :248 legacy 路径
// 新布局（默认，useLegacyLayout=false）：
s_i    = scale_i * 1.4                          // active 最大放大
s_next = scale_{i+1} * 1.4
gap    = 0.05 * pxFontSize                      // :267
spacingMultiplier = tuning.wordSpacing ?? 0.7   // :266，滑杆 0..2
calculatedMargin = (w_i*(s_i-1)/2 + w_next*(s_next-1)/2 + xOffsetDiff + gap) * spacingMultiplier   // :272
minMargin = (chaotic ? 0.08 : 0.12) * pxFontSize * spacingMultiplier                              // :273
finalMargin = max(minMargin, calculatedMargin)  // :274
// avoidOverlap 打开时（:276-285）再取 max(finalMargin, getGlowWordPairGap(...) + gap)，并累计行上下"伸出的最大高度"
rowGap = ceil(rowReachTop + rowReachBottom)     // :303
```

`xOffsetDiff` 在 RTL 行取反（`:195`、`:270`）。

**4. 三态与包络（每帧，来自共用模块）**：

```text
status: latest >= word.startTime - wordLookahead && latest <= activeEndTime → 'active'
        latest > activeEndTime → 'passed'，否则 'waiting'                      // GlowWord.tsx:53-61
wordLookahead = instant 0.03 / fast 0.08 / normal 0.15                         // glowWordTiming.ts:31
activeEndTime = instant ? lineRenderEndTime
              : fast ? min(lineRenderEndTime, max(word.endTime, word.startTime+0.12))
              : word.endTime                                                   // glowWordTiming.ts:35-45
```

**5. 每个词的入场/出场 motion（framer variants，`glowWordVariants.ts:12-51`）**：

```text
waiting: opacity 0, scale 0.5, x = config.x + sin(config.y)*100, y = config.y + cos(config.x)*50,
         rotate = config.rotate + 20, duration 0.4
active : opacity 1, scale = config.scale * 1.4（GLOW_WORD_ACTIVE_SCALE）,
         x/y/rotate = config.*, spring stiffness 200 / damping 20, opacity duration 0.1
passed : opacity = chaotic ? 0.9 : 0.82, scale = config.scale||1, rotate = config.rotate + passedRotate,
         duration 0.5, rotate duration 5（linear）
正文层（glowWordBodyVariants）：waiting color=baseColor + filter blur(10px)；
         active color=activeColor + filter none（color duration=duration，filter 0.08/0.12/0.2）；
         passed color=baseColor + blur(0px)（color 0.12/0.24/0.8）
```

**6. 整行呼吸浮动**（`Visualizer.tsx:314-341`）：`calm {distance:10, duration:8.5}`、`normal {14, 7}`、`chaotic {18, 5.8}`，`scaledDistance = distance * tuning.breathingFloatMultiplier`（滑杆 0..2，`tuning.ts:13` clamp）；`y` 在 `±scaledDistance` 间往复，`repeat: Infinity`。

**7. 副歌涟漪**：每个 active 词在中心渲染一个 `h-[150%] aspect-square rounded-full border-1` 圆环（`GlowWord.tsx:135-141`），`borderColor = activeColor`、`filter: blur(1px)`，`scale 0.2 → 1.5 + Math.random()*2`（`:45`）、`opacity 0.8 → 0`、`duration 0.5 easeOut`。

### 颜色规则

- 只有两个颜色：正文 `baseColor`（= 主题正文/`theme.wordColors` 解析结果）与 `activeColor`（主题强调色，`GlowWord.tsx` 的 `baseColor`/`activeColor` 入参，由 `classic/Visualizer.tsx` 从主题算）。
- 颜色只在正文层做 `baseColor → activeColor → baseColor` 的三态过渡（见上表 duration），**不做逐字彩虹**；逐字差异全部由 `theme.wordColors`（按词解析）提供。
- 发光颜色 = `activeColor`，半径由 `wordGlow.ts:61-63` 的 `glowRadii` 决定：`instant [14,24] px`、`fast [18,32] px`、`normal [20,40] px`（inner/outer 两层 text-shadow）。
- 背景光晕由 `VisualizerShell` 用 `audioPower`/`audioBands` 画（`Visualizer.tsx:346-347`），属于壳体而非本模式。

### 时间/节拍驱动

| 量 | 驱动源 |
| --- | --- |
| 词的三态 | `currentTime` 与 `word.startTime/endTime` 比较 |
| 入场/出场 | framer 时间轴（duration/spring），由状态切换触发，不走歌曲时钟 |
| 逐字扫光 | 见 `## 通用基础设施` 的 `wordGlow.ts` 一节：`charDuration = charEnd-charStart`，`duration = charDuration * 6`、`times [0,0.3,1]`、`delay = charStartTime - wordStartTime`（`wordGlow.ts:124-143`） |
| 呼吸浮动 | 纯墙钟循环（duration 8.5/7/5.8 s），与 beat 无关 |
| 节拍 | **无**——classic 不接 beatFx，也不读音频驱动文字。唯一动感来源是 `theme.animationIntensity`（calm/normal/chaotic） |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 等价方案 |
| --- | --- | --- |
| **双层 text-shadow 光晕**（`0 0 20px c, 0 0 40px c`） | `wordGlow.ts:50-52` | GDI+ 无 text-shadow。**用预渲染软边字形精灵**：把字形画进 32bpp `Bitmap`，用 `LockBits` 对 alpha 通道做**可分离盒式模糊** x3 次（近似高斯，σ ≈ r/2），得到半径 r 的模糊层；再以 `activeColor` 染色（把 RGB 全填成该色，保留模糊 alpha），最后以 `SourceOver` 叠在正文下。`inner 20px` + `outer 40px` 各一层，即 r1/r2 双层。**不要**用 `Graphics.DrawString` 的 `GraphicsPath` 外发光近似（会变成硬边） |
| 逐字扫光（每个字素独立动画、`delay` 递增） | `GlowWord.tsx:90-118` + `wordGlow.ts:124-143` | 逐字素一个精灵缓存 + 逐字 `alpha` 曲线：`peak` 在 `times 0.3` 处，寿命 `charDuration*6`。GDI+ 侧就是"每个字素维护一个 0..1 的 glow 强度值，每帧画一次染色模糊层"，成本 = 字数 × 一层模糊贴图（贴图可缓存，只有 alpha 变） |
| `filter: blur(10px)`（waiting → active 的清晰化） | `glowWordBodyVariants` | 同上模糊层，但作用在**正文**上：`blurPx` 从 10 → 0 做 0.2s 线性插值。GDI+ 用同一张模糊贴图按 t 混合清晰版/模糊版（`alpha = t` 的两次 `DrawImage`）即可 |
| `rounded-full border-1` + `filter: blur(1px)` 的副歌涟漪 | `GlowWord.tsx:135-141` | `Graphics.DrawEllipse` 画 1px 圆环，再用 3×3 盒式模糊或直接画 2–3 圈不同 alpha 的同心圆模拟 1px 软边 |
| 弹簧动画（stiffness 200 / damping 20） | `glowWordVariants.ts:30-35` | 用标准阻尼弹簧积分：`v += (-k*(x-target) - c*v)*dt`，`k = 200`、`c = 20`（k/c 为 framer 的物理量，按 `mass=1` 换算：`ω=√200≈14.1`，临界阻尼 `c_crit=28.3`，故 `damping 20` 是欠阻尼、会轻微过冲） |
| `clamp()` 字号 + `vw` 单位 | `Visualizer.tsx:145` | `pxFontSize = max(2.25*f*16, min(6*f*viewportW/100, 4.5*f*16))`（`:181-187` 已给出等价像素函数，直接抄） |

> **一句话结论**：classic 是**最容易移植**的模式——几何与颜色全是 CPU 数学，唯一难点是双层文字光晕，用"模糊 alpha 贴图染色"即可完整还原。

---

## cadenza（Mindscape，order 40）

> 源码：`src/components/visualizer/cadenza/`（`VisualizerCadenza.tsx` 573 行、`cadenzaPlacements.ts` 361 行、`cadenzaPreparedState.ts`、`cadenzaEnvelopes.ts`、`cadenzaFragments.ts`、`cadenzaOverlayNodes.ts`）。**混合渲染**：字形用 **Canvas2D**（`VisualizerCadenza.tsx:94` `textCanvasRef`、`:228` `getContext('2d')`），发光/模糊/颜色用 **DOM 覆盖层**（`:92` `overlayRef`，每个词一组 `outer/inner/body/glow` DOM 节点，`cadenzaOverlayNodes.ts:6-25`）。GPU 只需一遍普通 2D canvas。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `cadenza/entry.tsx:26-29` | `modeId: 'cadenza'`、`order: 40`、`labelFallback: 'Mindscape'` |
| `cadenza/VisualizerCadenza.tsx:258-487` | `draw()` —— RAF 主循环（`:486` 自递归） |
| `cadenza/VisualizerCadenza.tsx:288` | `time = currentTime.get()`（歌曲秒） |
| `cadenza/VisualizerCadenza.tsx:295` | `energy = clamp(audioPower.get() / 255, 0, 1)` —— **只用一个标量总能量**，不用 `audioBands` |
| `cadenza/VisualizerCadenza.tsx:266` | `dpr = resolveLyricPixelRatio(devicePixelRatio, renderScale)`（画布物理像素 = CSS 尺寸 × dpr） |
| `cadenza/VisualizerCadenza.tsx:130` 附近 | 词色来自 `theme.wordColors`（`preparedStateContextKey` 里把 `theme.wordColors` 拼成签名，`:126`），未命中回退主题色 |

### 每帧算法

```text
1. dt = clamp((now - last)/1000, 1/240, 0.05)                     // :260-262
2. 若画布物理尺寸变了 → 重设 width/height 并同步 style 尺寸        // :268-273
3. textContext.setTransform(dpr,0,0,dpr,0,0); clearRect(0,0,w,h)  // :275-276
4. 若无歌词/隐藏 → 清空 overlay 节点，return 下一帧               // :278-286
5. lineEnvelope = getClassicLineEnvelope(time, activeLine, lineTiming)   // :290
   lineLayer.style.opacity = lineEnvelope.opacity                 // :300
   lineLayer.style.filter  = blur > 0.05 ? `blur(${blur}px)` : 'none'    // :301
   lineLayer.style.transform = `scale(${lineEnvelope.scale})`     // :302
   lineLayer.style.perspective = `${linePerspective}px`           // :303
6. 全局动感（:293-298）：
   lineSeed        = |sin(activeLine.startTime * 997.1)|
   linePerspective = chaotic ? 500 + round(lineSeed*500) : 1000
   motionEnergy    = energy * tuning.motionAmount
   verticalLift    = sin(time * 2.3) * (3 + motionEnergy * 8)
   focusY          = height * 0.42 + verticalLift
7. 按三态分组后按 STATUS_DRAW_ORDER = ['waiting','passed','active'] 顺序绘制（:58, :320）
8. 每个 placement：
   progress        = getWordProgress(time, mode, word)             // :323
   passedAlpha     = instant ? 0 : (chaotic ? 0.9 : 0.82)          // :324-328
   pulse           = active && !instant
                     ? 1 + sin(time*ACTIVE_PULSE_FREQUENCY(10) + word.startTime*5) * 0.04 * motionAmount
                     : 1                                            // :329-332
   targetScale     = waiting ? max(placement.scale*0.5, 0.5)
                   : active  ? placement.scale * 1.3 * pulse
                   : placement.scale                                 // :334-342
   targetRotation  = waiting ? placement.rotate + 20
                   : passed  ? placement.rotate + placement.passedRotate * passedDriftProgress
                   : placement.rotate                                // :343-351
   localFloatX     = sin(time*1.2 + placementIndex*0.6) * motionEnergy * 4    // :352
   localFloatY     = cos(time*1.5 + placementIndex*0.4) * motionEnergy * 2.5  // :353
   targetX = width/2 + placement.x + localFloatX + passedDriftX + (waiting ? entryOffsetX : 0)  // :356
   targetY = focusY  + placement.y + localFloatY + passedDriftY + (waiting ? entryOffsetY : 0)  // :357
   targetBodyAlpha = waiting ? 0 : active ? 1 : passedAlpha        // :358
   targetBlur      = waiting && !instant ? 10 : 0                  // :359
   targetActiveMix = getClassicBodyMix(time, lineTiming, word)     // :360
   targetGlowAlpha = getClassicGlowEnvelope(time, lineTiming, word)// :361
9. 指数平滑（:362-385）：
   transformAmount = 1 - exp(-11*dt)   // x, y, rotation, scale
   visualAmount    = 1 - exp(-14*dt)   // bodyAlpha, blur, activeMix
   glowAmount      = 1 - exp(-16*dt)   // glowAlpha
   （首次出现的 placement 以 waiting 初始态起算：rotation +16、blur 10、alpha 0，:367-376）
10. 若 bodyAlpha < 0.015 且 glowAlpha < 0.015 → 跳过（:388-390）
11. 副歌涟漪（仅 active 且 !isInterlude 且 line.isChorus，:398-413）：
    rippleRadius = max(visualWidth, highlightHeight) * (0.55 + progress*0.45)
    highlightHeight = visualHeight * (active ? 1.08 : 1)
    strokeStyle = colorWithAlpha(placement.color, 0.45*(1-progress)*bodyAlpha)
    lineWidth = 1.2；arc(cx = scaledLeft + visualWidth/2, cy = drawBaselineY - visualHeight*0.42)
12. 文字颜色 textColor = mixColors(theme.primaryColor, placement.color, activeMix)   // :417
13. DOM 覆盖层（:438-473）：写入
    outerTransform = translate3d(drawX, drawBaselineY,0) rotate(rotation deg) scale(scale)
    color = textColor, opacity = bodyAlpha, filter = blur>0.05 ? `blur(blur px)` : 'none'
    发光：shouldSplitGlow = mode==='normal' && !cjk && glyphs.length>1（:428）
          intensity = getClassicCharGlow(...) * clamp(glowAlpha,0,1) * max(tuning.glowIntensity,0)  // :459-465
          buildDomTextShadow(placement.color, intensity, blurScale = 1 + energy*0.22)               // :429, :467
14. 清掉本帧未写入的 overlay 节点（:479-484）
```

**几何准备（换行时一次，`cadenzaPreparedState.ts`）**：

```text
fontPx = clamp(chooseFontPx(viewport.width, line) * tuning.fontScale, 24, 132)     // :33
chooseFontPx = clamp(width*0.086, 34, 94) - 长词罚 - 词组罚                        // :15-17
   lengthPenalty  = graphemeCount > 12 ? min((graphemeCount-12)*1.8, 34) : 0
   densityPenalty = wordCount     > 7  ? min((wordCount-7)*1.5, 18) : 0
lineHeight = round(fontPx * (isCJK ? 1.22 : 1.1))                                  // :40
availableWidth = max(viewport.width - 48, 120)；minWidth = min(220, availableWidth) // :41-42
wrapCompression = graphemes > 12 ? …
maxWidth = clamp(min(viewport.width * tuning.widthRatio * wrapCompression, 820), minWidth, availableWidth)  // :47
```

**词位置（`cadenzaPlacements.ts`）**：

```text
totalHeight = max(lineData.length,1) * lineHeight      // :69
baseMargin  = calm ? 4 : 6                              // :70
baseScale   = chaotic ? 1.02 : calm ? 1 : 1.01          // :71-75
collisionBandSize = max(24, round(lineHeight*0.9))      // :85（纵向分带加速碰撞查询）
每个 fragment 的候选位置在椭圆上采样（:258-294）：
  sampleCount = …, angle = baseAngle + (i/sampleCount)*2π,
  ellipseY = radius * (emphasis > 1 ? 0.8 : 0.92),
  score = collision.overlapArea * 2.2 + travel              // :294
hero（最强调的词）与其他词的最小间距（:235）：
  minHeroSeparation = heroMetrics.width*0.34 + width*0.52 + padding*2
越界范围（:246-249）：x ∈ [-(maxWidth/2)-72, +(maxWidth/2)+72]；
  y ∈ [-max(totalHeight*0.9, lineHeight*1.6), +max(totalHeight*0.9, lineHeight*1.45)]
passed 漂移（:319-332）：方向 = 从画面中心指向词的单位向量，
  driftAmount（间奏更大）；passedDriftX = outwardUnitX*driftAmount + (random(7)-0.5)*2.4
                                 passedDriftY = outwardUnitY*driftAmount*0.72 + (random(8)-0.5)*2
```

### 颜色规则

- 词色：`resolveWordColor(wordText, theme.wordColors, …)` 逐词解析（`cadenzaFragments.ts:11` 的 `getActiveColor`），未命中回退主题色。
- 正文本色 = `theme.primaryColor`，随 `activeMix`（0..1，由 `getClassicBodyMix` 逐帧给）向 `placement.color` 混合：`mixColors(theme.primaryColor, placement.color, activeMix)`（`VisualizerCadenza.tsx:417`）。
- 发光颜色 = `placement.color`（不是主题强调色），强度 = `getClassicCharGlow` 包络 × `glowAlpha` × `tuning.glowIntensity`，半径 = `glowRadii(wordRevealMode)`（inner/outer，见下表）。
- 涟漪颜色 = `colorWithAlpha(placement.color, 0.45*(1-progress)*bodyAlpha)`（`:401`）。
- 无背景绘制（背景由宿主壳 `VisualizerShell` 提供）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 词的三态 | `getWordStatus(time, lineTiming, word)`（`cadenzaEnvelopes.ts:35-52`），`wordRevealMode` 给 lookahead |
| active 脉冲 | `sin(time * 10 + word.startTime*5) * 0.04 * motionAmount`（`:331`，`ACTIVE_PULSE_FREQUENCY = 10` 见 `cadenzaEnvelopes.ts:31`） |
| 整行上下浮动 | `sin(time * 2.3) * (3 + motionEnergy*8)`（`:297`） |
| 词内漂浮 | `sin(time*1.2 + idx*0.6) * motionEnergy * 4` / `cos(time*1.5 + idx*0.4) * motionEnergy * 2.5`（`:352-353`） |
| 能量 | `audioPower/255`，作用于漂浮幅度、发光模糊 `blurScale = 1 + energy*0.22`、`motionEnergy` |
| 节拍 | **不直接读 beat**；"动感"由 `audioPower` 推导。仓里没有 `beatFx` 挂到 cadenza 上 |
| 平滑 | 全部用 `1 - exp(-k*dt)` 指数平滑（11/14/16），**这是移植关键**：不要用固定 lerp 系数 |

**逐字发光包络（`cadenzaEnvelopes.ts`，与 classic 共用同一套公式）**：

```text
getClassicCharGlow（:136-158）：
  duration = max(word.endTime - word.startTime, 0.1)
  singleDuration = duration / max(glyphCount, 1)
  charDuration = timing ? max(timing.end - timing.start, 0.001) : singleDuration
  animationDuration = charDuration * 6
  elapsed = time - charStartTime
  activeGlow = elapsed <= 0 ? 0 : getClassicKeyframedGlow(elapsed / animationDuration)   // 峰值在 30%
  fadeOut = pow(1 - clamp((time - word.endTime)/0.9, 0, 1), 2)
  返回 activeGlow * fadeOut（与主题强度一起缩放）
getClassicGlowEnvelope（:76-134）：instant 分支 0.067 起步脉冲 + 0.14s 淡出；
  fast 分支 0.045 起步 + 0.14s 淡出；normal 分支 0.1 起步 + 0.9s 淡出
buildDomTextShadow(color, intensity, blurScale)（:280-289，与 wordGlow.ts 相同公式）：
  glow = clamp(intensity, 0, 1.6)
  text-shadow = 0 0 (inner*blurScale)px color, 0 0 (outer*blurScale)px color
  inner/outer = instant [14,24] / fast [18,32] / normal [20,40]
```

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 方案 |
| --- | --- | --- |
| **Canvas2D 只画字形，DOM 画发光**（两层叠加） | `VisualizerCadenza.tsx:275-276`（canvas）、`:438-451`（DOM） | GDI+ 侧合并成一层：字形用 `Graphics.DrawString`（`GraphicsPath.AddString` 更好，能拿到轮廓），发光用"染色模糊字形精灵"（同 classic 方案）。原文的两层分离**只是因为 CSS 的 text-shadow 比 canvas 的 shadowBlur 更便宜**，GDI+ 没有这个约束 |
| `translate3d(...) rotate(deg) scale(...)` 的 DOM 变换 | `:439` | `Graphics.TranslateTransform/RotateTransform/ScaleTransform`，顺序 = 先移到锚点、再旋转、再缩放；锚点是词的左上（`overlayAnchorX = drawX + width/2`、`overlayAnchorY = drawBaselineY - height*0.42`，`:419-420`） |
| `filter: blur(px)` 做 waiting→active 的清晰化 | `:450` | 同 classic：同一张字形贴图的模糊版/清晰版按 alpha 混合 |
| `mix-blend` / `globalCompositeOperation` | **无**（cadenza 的 canvas 只画字形和 1.2px 弧线，没有合成模式） | 无需特殊处理，直接 `SourceOver` |
| `RadialGradient` 类效果 | **无**（`rhythmLift`/光圈是 DOM 边框） | — |
| `ctx.arc` 画副歌涟漪 | `:404-411` | `Graphics.DrawEllipse`（`Pen.Width = 1.2`、`Pen.Color = colorWithAlpha(color, 0.45*(1-progress)*bodyAlpha)`） |
| `textContext.measureText(...).actualBoundingBoxAscent` 取字体上沿 | `:424-426` | GDI+ 用 `FontFamily.GetCellAscent` / `StringFormat` 的 baseline 计算等价量；原作者也允许回退 `fontPx * 0.78`（`:425`） |
| 逐字发光（每个字素独立精灵） | `:456-468` | 逐字素预渲染字形位图并缓存（key = 字素 + 字号 + 字重），每帧只改 alpha 与染色 |

> **结论**：cadenza 是"文字云 + 焦点字发光"模式，**几何算法（碰撞避让、椭圆采样、指数平滑）与所有魔数都可直接搬**；绘制侧 GDI+ 反而更简单（一层即可）。

---

## still（Still，order 130）

> 源码：`src/components/visualizer/still/`（只有 `entry.tsx` 1006B 与 `VisualizerStill.tsx` 4620B，DOM 极简）。`entry.tsx` 的 `background: false`（`README.md:94` 提到该字段控制是否由宿主画背景）。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `still/entry.tsx:9-12` | `modeId: 'still'`、`order: 130`、`labelFallback: 'Still'` |
| `still/VisualizerStill.tsx:32` | `resolvedSubtitleTheme = subtitleTheme ?? theme` |
| `still/VisualizerStill.tsx:48-58` | 取 `[-1, 0, 1]` 三行：`lineIndex = effectiveIndex + offset`，`isCurrent = offset === 0` |
| `still/VisualizerStill.tsx:21-31` | `effectiveIndex` 只在 `currentLineIndex !== -1` 时更新，否则保持（**行间没有过渡**） |

### 每帧算法

无逐帧循环，三行静态渲染（`VisualizerStill.tsx:44-100`）：

```text
容器：absolute inset-0 flex-col items-center justify-center px-12 pb-16 gap-8
背景叠层：radial-gradient(ellipse at center, transparent 0%, #000 100%)
          daylight → opacity-30 mix-blend-multiply；否则 opacity-[0.65]     // :41-43
三行各自 flex-col items-center w-full max-w-4xl：
  当前行（offset 0）：text-[2.5rem] opacity-100 leading-tight
  上下行（±1）：text-3xl opacity-30
  正文 tracking-[0.02em]、drop-shadow-md
  空行占位：h-20                                                          // :54
```

### 颜色规则

- 只有 `resolvedSubtitleTheme` 的字色 + 固定黑色径向渐变遮罩（`#000`，0.65 或 daylight 0.3 + multiply）。
- 无音频响应、无逐词颜色。

### 时间/节拍驱动

- 只有"当前行索引"随播放变化；**行内逐字、逐词无动画**。这是它被称为 Still 的原因。
- `audioPower`/`audioBands` 仅透传给 `VisualizerShell`（`:46-47`），不影响文字。

### GDI+ 落地难点

- 几乎没有难点：`DrawString` + `StringFormat` 居中 + 一个径向渐变（`GraphicsPath.AddEllipse` + `PathGradientBrush` 从 `Color.FromArgb(0,0,0,0)` 到 `#000`）。
- `drop-shadow-md` 可用一层偏移 2px、alpha 0.25 的黑色字形精灵模拟。
- **`background: false`** 的语义要保留：该模式下宿主不画背景，由播放器自身的背景/壁纸层显示（`README.md:94`）。


## partita（云阶，order 50）

> 源码：`src/components/visualizer/partita/`（`VisualizerPartita.tsx` 9.4KB、`partitaLayout.ts`、`partitaOverlap.ts`、`PartitaChunk.tsx`、`tuning.ts`、`README.md` 9.4KB）。**DOM/CSS**，逐词复用 `../GlowWord.tsx`，所以三态、发光、副歌涟漪与 classic **完全同一套代码**（见 classic 一节），本节只写 partita 独有的"阶梯排版"。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `partita/entry.tsx:13-16` | `modeId: 'partita'`、`order: 50`、`labelFallback: '云阶'` |
| `partita/VisualizerPartita.tsx:88-89` | `activeLineRenderProfile = resolveGlowWordRenderProfile(activeLine)`、`activeLineContainerMotion = getGlowWordLineContainerMotion(...)`（与 classic 共用 `glowWordTiming.ts`） |
| `partita/partitaLayout.ts:139-157` | 布局入口 `buildSequentialColumns`：按**屏高**决定行数，不读音频 |
| `partita/VisualizerPartita.tsx:145` | `densityScale = (sequentialLayout.totalGraphemes > 40 ? 0.8 : 1) * overlapFit` —— 唯一的"拥挤自适应"因子，`overlapFit` 来自 `useOverlapFit`（`:139`） |
| 音频 | `VisualizerPartita.tsx` 不读 `audioPower`/`audioBands` 驱动文字（与 classic 相同）；动感只来自 `theme.animationIntensity` |

### 每帧算法

**1. 行数（chunk 数）**（`partitaLayout.ts:154-157`）：

```text
baseRowHeight   = 100
availableHeight = windowHeight * 0.65
targetRowCount  = max(1, floor(availableHeight / 100))
actualRowCount  = min(layoutUnits.length, targetRowCount)
```

**2. 把一行歌词切成 chunk**（`partitaLayout.ts:160-200`）：逐 chunk 取 `avg = remainingUnits / remainingChunks`，`max = ceil(avg*1.5)`、`min = 1`，`randVal = random()` 决定本 chunk 取几个 unit（注释称"逐行向右下错落的阶梯"）。

**3. 行内词配置**（`partitaLayout.ts:97-125` `buildPartitaWordConfigs`）：

```text
isCalm/isChaotic 来自 theme.animationIntensity
baseSpread = chaotic ? 15 : calm ? 0 : 6                       // :104
baseRotate = chaotic ? 8  : calm ? 0 : 3                       // :105
wordSeed   = displayWords[0].startTime + idx * 7.13            // :108
```

**4. 行列错位**（`partitaLayout.ts:201-215`）：

```text
rowBias        = rowIndex - (actualRowCount - 1) / 2
isStaggeredLeft = rowIndex % 2 === 0
staggerMagnitude = tuning.staggerMin + random() * max(tuning.staggerMax - tuning.staggerMin, 0)   // :207
staggerX       = isStaggeredLeft ? -staggerMagnitude : +staggerMagnitude                          // :208
staggerScale   = isCalm ? 1 : 0.8 + random() * 0.9                                                // :210
```

`staggerMin/staggerMax` 在 `tuning.ts:13` 里被 clamp 到 `0..180`。

**5. 行间避让**（`partitaOverlap.ts:11-92`）：`WORD_GAP = '0.8rem'`、`BREATH_EM = 0.05`、`WORD_GAP_EM_AT_MOST = 0.8`、`CHUNK_PADDING_Y = '0.2rem'`；每行按 `getGlowWordReach(widthEm, 1, wordConfig)` 求"伸出高度"`reach.halfHeight`，`overHeight = halfHeight - GLOW_WORD_LINE_HEIGHT/2`；转角带来的横向占用 `turnEm = (rowWidthEm/2) * |sin(rotate * π/180)|`（`:62`）；相邻行的 `marginBottom` 取两行 reach 的较大者（`:89-92`）。

**6. 字号**（`VisualizerPartita.tsx:145-149`）：

```text
mainFontSize        = clamp(2.5*ds*fs rem, 5.5*ds*fs vw, 4.5*ds*fs rem)     // ds=densityScale, fs=lyricsFontScale
emptyFontSize       = clamp(1.2*fs, 2.8*fs vw, 1.9*fs)
translationFontSize = clamp(1.05*fs, 2.2*fs vw, 1.2*fs)
upcomingFontSize    = clamp(0.875*fs, 1.8*fs vw, 1.0*fs)
```

**7. 每帧**：无自绘循环。三态/发光/涟漪全部由 `GlowWord` 内的 framer 动画完成；整块歌词容器做呼吸浮动（`VisualizerPartita.tsx:154-174`）：`calm{10, 8.5s} / normal{14, 7s} / chaotic{18, 5.8s}`，关键帧 `y: [0, -d, 0, d*0.45, 0]`、`scale: [1, 1.01, 1, 0.995, 1]`，`easeInOut`、`repeat: Infinity`。

### 颜色规则

- 与 classic 完全相同：`baseColor`、`activeColor` 由主题 + `theme.wordColors` 逐词解析；发光颜色 = `activeColor`，半径按 `wordRevealMode` 取 `[14,24]/[18,32]/[20,40]` px（`wordGlow.ts:61-63`）。
- 每行颜色由 `PartitaChunk.tsx:50` 的 `getActiveColor(displayWords.map(w=>w.text).join(' '), theme)` 决定（`partitaLayout.ts:127`），即**整行取一个强调色**，行内不再逐词变色。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 词的三态 | `currentTime` vs `word.startTime/endTime`（同 classic） |
| 行容器入场/离场 | `getGlowWordLineContainerMotion`（`glowWordTiming.ts:58-91`，blur 6/10/20px 三档） |
| 呼吸浮动 | 纯墙钟循环，与节拍无关 |
| 节拍 | **无** |

### GDI+ 落地难点

与 classic 相同（双层 text-shadow 光晕 → 模糊 alpha 贴图染色）。**额外**要处理的是"行间 reach 避让"：GDI+ 侧需要对每个词算 `halfHeight`（= `fontSize/2 * scale + |sin(rotate)| * width/2`），再按行取 max 作为行距下限——这部分是纯几何，可直接照抄 `partitaOverlap.ts`。

---

## tilt（倾诉，order 70）

> 源码：`src/components/visualizer/tilt/`（`VisualizerTilt.tsx` 29KB / 700 行、`tuning.ts`）。**纯 DOM/CSS，全目录 `getContext(` 零命中**。一行歌词被切成若干 segment，**普通段水平排、倾斜段整句倾斜 + 斜体**。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `tilt/entry.tsx:20-23` | `modeId: 'tilt'`、`order: 70`、`labelFallback: 'Tilt'` |
| `tilt/VisualizerTilt.tsx:540-560` | 组件入口，取 `currentTime`、`lines`、`theme`、`audioPower`/`audioBands`（后者仅透传壳体） |
| `tilt/VisualizerTilt.tsx:378-381` | 逐字时序 `buildCharTimings(segment.charOffset, segment.text, segmentStartTime, segmentEndTime, activeLine)`（用 `Intl.Segmenter` 按字素切，`:59`） |
| `tilt/VisualizerTilt.tsx:214` | 字号基准 `measureMaxPx = max(viewportWidth*0.06875, 5.625*16*fontScale)` |
| `tilt/VisualizerTilt.tsx:217-218` | 普通段 `weight = resolveThemeFontWeight(theme, 400)`；倾斜段 `weight 300 + italic` |

### 每帧算法

**1. 切段（换行时一次）**（`VisualizerTilt.tsx:211-310` `buildTiltLayout`）：

```text
charCount = fullText.trim().length
isEllipsisOnly = /^[\s.…·。]+$/.test(fullText.trim())          // :222（间奏 "…" 特判，直接单段）
numLines = determineLineCount(charCount, lineSeed, tuning.splitProbability)   // :20-23
    normalized = log(charCount + 4) / log(20 + 4)               // CHAR_REF_LENGTH 20, LOG_OFFSET 4
    jitter     = seededRandom(seed, 1) * 0.6 + 0.7
    score      = normalized * jitter * splitProbability
    → score 落在 [0.45, 1.05, 1.7] 三档（LINE_THRESHOLDS）决定 1/2/3 段
layoutUnits = SentenceLayout.splitIntoSentences(fullText, numLines, lineSeed)   // :229
再按 arc/宽度检查：若最宽段宽度 / availableWidth > RESPLIT_THRESHOLD(1.6)   // :285
   targetWidth = availableWidth * (1.6 - 0.15)
   extraSplitsNeeded = min(4, max(segments.length + 1, ceil(totalEstWidth / targetWidth)))  // :287
   重新切分后再随机挑一段标为 isTilt（:299-301）
短末行 → isShortLastLine = true（:272-280）
```

**2. 字号与错位**（`:346-352`）：

```text
baseFontScale  = fontScale * scaleMultiplier
shortLastBoost = isShortLastLine ? 1.18 : 1
tiltFontPx     = min(viewportWidth * 0.06875 * baseFontScale, 5.625 * 16 * baseFontScale)
yOffset        = tiltFontPx / 6
normalFontSize = clamp(3.125*baseFontScale*shortLastBoost rem, 6.875*… vw, 5.625*… rem)
tiltFontSize   = clamp(3.125*baseFontScale rem, 6.875*… vw, 5.625*… rem)
```

**3. 逐字脉冲（每帧）**（`:180-198` `getCharPulseIntensity`，由 `currentTime.on('change')` 触发，`:397-429`）：

```text
rawDuration = max(endTime - startTime, 0.05)
duration    = clamp(rawDuration, 0.2, 0.9)
elapsed     = currentTime - startTime
elapsed < 0            → 0
elapsed <= duration    → sin(progress * π)          // 0→1→0 的脉冲
afterElapsed = elapsed - duration
afterglowRamp = duration * 1.2
afterElapsed >= afterglowRamp → 0.25                // 余辉定格在 0.25
否则                            → 0.25 * (afterElapsed / afterglowRamp)   // 0→0.25 线性上升
```

应用到字号：`charScale = 1 + intensity * (isTilt ? 0.18 : 0.15)`（`:423`），通过 `MotionValue` 绑到 `style.scale`，CSS `transition: transform 0.06s ease-out`（`:527-528`）。

**4. 逐字纵向错台阶梯（入场动画）**（`:499-533`）：

```text
isEven   = visualIndex % 2 === 0
yStagger = isEven ? -1 : +1                              // :502
隐藏态 y = yStagger * yOffset * 2；可见态 y = yStagger * yOffset    // :511, :515
opacity 0 → 1，duration 0.5，delay = 字序 * 0.05（空格不参与）      // :520-523
ease [0.25, 0.46, 0.45, 0.94]
letterSpacing 0.15em（倾斜段容器，:496）；空格 minWidth 0.35em（:529）
```

**5. 普通段容器**（`:431-440`）：`initial {opacity 0, y 20} → animate {opacity 1, y 0}`。

### 颜色规则

- 两色制，由 `colorScheme` 决定（`:357-368`）：
  - `default`：普通段 `theme.primaryColor`，倾斜段 `theme.accentColor || theme.primaryColor`
  - `swap`：两者对调
  - `accentAll`：两段都用 `accentColor || primaryColor`
  - `primaryAll`：两段都用 `primaryColor`
- 无逐词彩虹、无能量调色；字号脉冲**只改大小不改颜色**。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 段可见性 | 段行 `currentLineIndex` + `visible`（容器 opacity 过渡） |
| 逐字脉冲 | `currentTime` 与 `charTiming.startTime/endTime`，形状 `sin(π·progress)`，余辉 0.25 |
| 入场阶梯 | `delay = 字序 * 0.05s` + `yStagger ±yOffset` |
| 节拍 | **无** |
| 倾斜角度 | 倾斜段整句 CSS `rotate`（由 `TiltSegment` 的容器样式给，非逐字） |

### GDI+ 落地难点

- 全部是文字排版：`DrawString` + 逐字素位置计算。**难点只有两个**：
  1. **字素切分**：原文用 `Intl.Segmenter(granularity:'grapheme')`（`:59`），C# 侧用 `StringInfo.GetTextElementEnumerator` 等价；
  2. **CSS `letterSpacing: 0.15em` + 逐字 `scale` 过渡**：GDI+ 里没有"scale 但占位不变"的语义，需要自己按 `fontSize * 1.0` 的字宽排版、画的时候再 `ScaleTransform` 以字心为锚（否则字距会抖）。原文靠 `inline-block` 保持布局宽度、只改 transform 缩放，**坐标不动**，所以 C# 侧也应"排版用基准字号，绘制用缩放字号"。
- `yStagger` 阶梯、`sin(π·progress)` 脉冲、`1.18` 短末行放大、`0.05s` 阶梯延迟都是纯数学，直接抄。


## fume（浮名，order 60）

> 源码：`src/components/visualizer/fume/`（33 个文件）。**混合渲染**：文字块是 DOM（article layout），大范围静态文字块被光栅化成 **Canvas2D** 快照再贴回（`useFumeCanvasStage.ts:260,278` 的 `context.drawImage`；`fumeCanvasText.ts:84`、`fumeLiveRaster.ts:99` 的 `getContext('2d')`），背景是 Canvas2D 绘制的"纸上物件"（`FumeBackground.ts:419` `createLinearGradient`）。观感：主歌词故意超出画面边界，背后叠着淡化的上下文，镜头缓慢漂移。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `fume/entry.tsx` | `modeId: 'fume'`、`order: 60`、`labelFallback: 'Fume'` |
| `fume/fumeStage.ts:11-28` | `FumeStageScene`：场景参数（`article`、`lines`、`theme`、`viewport`、`backgroundScene`、`overviewCamera`、`overviewStartTime`、`passedFadeDuration`、`cameraSpeed`、`cameraTrackingMode: 'stepped' \| 'smooth'`、`glowIntensity`、`backgroundObjectOpacity`、`showPrintStamp`、`textHoldRatio`、`showText`、`staticMode`）——**换行/换主题/换视口才重建** |
| `fume/fumeStage.ts:30-39` | `FumeStageDriver`：每帧读取的驱动源 `currentTime`、`audioPower`、`audioBands`、`cameraState`、`getLineIndex()`、`onPrintedContent()` |
| `fume/fumeStage.ts:41-48` | `readFumeAudioLevels` 把音频拍成 `{ power, bass, lowMid, mid, vocal, treble }`，**全部是 MotionValue 原始值 0..255**（不在这里归一化） |
| `fume/fumeArticleLayout.ts:29` | `LAYOUT_SLICE_MS = 8`（排版分片执行，避免长任务卡帧） |
| `fume/VisualizerFume.tsx:44,54` | `FUME_LAYOUT_CACHE_SIZE = 4`、`LAYOUT_REBUILD_DEBOUNCE_MS = 96` |
| `fume/fumeTextMeasure.ts` | 测量缓存 `SEGMENT_MEASURE_CACHE_LIMIT = 2048`(:185)；二分拟合 `FIT_GUESS_MARGIN = 0.001`(:275)、`LINEAR_FROM_PX = 24`(:284)、`PIXEL_EDGE_PX = 0.02`(:290) |

### 每帧算法

**1. 镜头（camera）**（`fumeCamera.ts` + `fumeCameraStep.ts`）：

```text
缩放范围 CAMERA_SCALE_MIN = 0.22 / CAMERA_SCALE_MAX = 2.24        // fumeCamera.ts:11-12
传送阈值 FUME_CAMERA_TELEPORT_TRIGGER_SCREENS = 2.75             // fumeCamera.ts:15
跨行混合窗口 crossLineBlendWindow = 0.7（秒）                      // fumeCamera.ts:91
视差：PARALLAX_X = 0.9、PARALLAX_Y = 0.74、SCALE_FACTOR = 0.94、
      VERTICAL_OFFSET_RATIO = 0.22                                 // fumeCameraStep.ts:377-380
平滑：一律 1 - exp(-dt * k) 指数趋近（fumeCameraStep.ts:312、:334）
```

镜头目标由 `getLineIndex()` 决定：跟随当前行对应 block 的位置，`cameraTrackingMode` 为 `'stepped'` 时只在换行瞬间跳，`'smooth'` 时每帧插值。

**2. 背景物件（Canvas2D）**（`FumeBackground.ts`）：

```text
shapes 先按 depth 排序（远→近）再绘制            // :374
每个 shape 用 createLinearGradient 做纸面渐变   // :419
LINE_GRADIENT_LIMIT = 256（渐变缓存上限）        // :387
不透明度 = theme 色 × backgroundObjectOpacity × depth 视差
```

**3. 文本光栅化（性能关键）**：

```text
useFumeCanvasStage.ts:29  SNAPSHOT_IDLE_MS = 15_000      // 快照空闲 15s 回收
useFumeCanvasStage.ts:222 margin = 32 / screenScale       // 快照留边
useFumeCanvasStage.ts:260,278 context.drawImage(快照, worldRect)
useFumeCanvasStage.ts:300 releaseSnapshots(cache, now)    // 按 lastUsed 淘汰
fumeLiveRaster.ts:17  LIVE_IDLE_MS = 5000
fumeLiveRaster.ts:19  LIVE_CANVAS_GRANULE = 256           // 光栅块尺寸
fumeLiveRaster.ts:21  LIVE_RASTER_LEVELS_PER_OCTAVE = 48  // 每个缩放倍频 48 级预渲染
```

即：**视野内、正在"印刷"的文字块用真实 DOM；其余巨大的上下文文字全部贴 canvas 快照**，并按缩放级别缓存多分辨率版本。

**4. 逐字印刷感（print）**：由 `line` 的 `startTime` 与 `textHoldRatio` 驱动，`passedFadeDuration` 控制已唱行的淡出；具体逐字时序走公共 `buildLineGraphemeTimeline`（见 `## 通用基础设施`）。

### 颜色规则

- `theme.primaryColor` 系为主；发光/描边色由 `theme.accentColor` 兜底。
- 印刷印章 `showPrintStamp`（`fumeStage.ts:24`）为可选静态装饰。
- 背景物件颜色 = 主题色 × `backgroundObjectOpacity`（`fumeStage.ts:23`），随 `depth` 递减亮度。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 镜头位置/缩放 | `currentTime` → 当前行 → block 位置；指数平滑，速度受 `cameraSpeed` 缩放 |
| 音频 | `power/bass/lowMid/mid/vocal/treble`（0..255）参与背景亮度与轻微镜头抖动（`readFumeAudioLevels`） |
| 印刷进度 | 行/字的 `startTime`、`endTime` |
| `passed` 淡出 | `passedFadeDuration`（场景参数，单位秒） |
| 节拍 | 不直接读 beat detector；`audioBands` 已由宿主做过多频段分解（见基础设施一节） |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 方案 |
| --- | --- | --- |
| DOM 文字块 + canvas 快照混合 | `useFumeCanvasStage.ts:260-278` | GDI+ 全部用 `Graphics.DrawString`；"快照"优化在 GDI+ 里对应 **预渲染到 `Bitmap` 缓存**（按 block + 缩放级别），每帧只 `DrawImage`。这是 GDI+ 唯一可行的做法（`DrawString` 大文本很慢） |
| 每倍频 48 级光栅（多分辨率 LoD） | `fumeLiveRaster.ts:21` | 用 2–3 级即可（0.5/1/2 倍），按当前 `cameraScreenScale` 选最近级，比原文省内存 |
| `createLinearGradient` 纸面渐变 | `FumeBackground.ts:419` | `LinearGradientBrush`（GDI+ 原生支持 2 色渐变，多色需 `ColorBlend` 插值） |
| 大面积 DOM 的 `transform: scale()` 抗锯齿 | 镜头缩放 | GDI+ 缩放位图默认双线性，需 `InterpolationMode.HighQualityBicubic` + `PixelOffsetMode.HighQuality`，否则文字快照缩放会糊 |
| 30 个源文件的排版状态机 | `fume/` 全目录 | **本模式是 17 个里工程量最大的**：建议只移植"镜头 + 印刷 + 上下文淡化"三条主线，放弃 `fumeTextMeasure` 的逐段二分拟合 |

> **移植建议**：fume 的核心观感 = **超出边界的超大歌词 + 缓慢视差镜头**。用 GDI+ 实现时，把"歌词渲染成一张大 `Bitmap`（世界坐标），镜头只是一个 `Matrix` 缩放平移"，其余细节（多级光栅、分段测量）都是为浏览器 DOM 性能服务的，**可以整体砍掉**。

---

## claddagh（回环，order 80）

> 源码：`src/components/visualizer/claddagh/`（7 个文件：`CladdaghRingLine.tsx` 35KB / 683 行、`VisualizerCladdagh.tsx` 16KB、`claddaghGlow.ts` 1.9KB、`claddaghLayout.ts` 4.1KB、`claddaghTimeline.ts` 7.8KB、`tuning.ts` 4.1KB）。**纯 DOM**（全目录无 `getContext`）：一行歌词的字素沿一个**倾斜的扁椭圆轨道**排布，带前后景深（`D`）、缩放、模糊、透明度。观感：一条斜着的椭圆环，字沿环流动。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `claddagh/entry.tsx` | `modeId: 'claddagh'`、`order: 80` |
| `claddagh/VisualizerCladdagh.tsx:181-182` | 椭圆半径：`Rx = (dimensions.width > 0 ? min(dimensions.width*0.44, 560) : 360) * radiusScale`；`Ry = Rx * 0.707`（45° 投影比例，注释原文 "45-degree angle projection ratio"） |
| `claddagh/VisualizerCladdagh.tsx:306-307` | `Rx`/`Ry` 作为 prop 传给 `CladdaghRingLine` |
| `claddagh/claddaghLayout.ts:13` | `CLADDAGH_NEXT_LINE_ENTRY_LEAD_SECONDS = 0.34` |
| `claddagh/CladdaghRingLine.tsx:138-141` | `baseFontSize = 72 * lyricsFontScale`；`fontSpec = ${fontWeight} ${baseFontSize}px ${fontStack}` |
| `claddagh/CladdaghRingLine.tsx:147-153` | 音频归一键 `normalizePower`：若某个值 `> 1.0` 则**从此按 0..255 解释**（`power / 255`），否则按 0..1 |
| `claddagh/CladdaghRingLine.tsx:156-180` | 排版：`adjustCladdaghTimeline(buildLineGraphemeTimeline(line), line)` 得到逐字素时序，再用 `buildMeasuredSpacingInfo(data, fontSpec, baseFontSize, Rx, textSpacingScale, letterSpacingOffset)` 摊到椭圆弧上 |

### 每帧算法

逐字素的变换（`CladdaghRingLine.tsx:319-430`，在 `useLayoutEffect`/`currentTime` 订阅里直接写 DOM style）：

```text
R_ref   = currentRx = Rx * scaleFactor          // :248, :319
R_major = currentRx                              // :320
R_minor = currentRx * 0.09                       // :321（压得很扁的椭圆）
theta   = lineIndex * Math.PI + nominalAngle     // :330（相邻行错开 180°）
psi     = theta - curLineOffset - wordOffset     // :331（滚动偏移：行/词进度）
deltaDist = psi * R_ref                          // :334（弧长，像素）
thetaCurve = deltaDist / R_major                 // :337
localCos   = cos(thetaCurve)                     // :340
D          = (localCos + 1) / 2                  // :341（1 = 正前方，0 = 背面）
spacingFactor = 0.35 + 0.65 * D^1.2              // :344（背面字距收拢）
rawX = sin(thetaCurve) * R_major * spacingFactor // :348
rawY = localCos * R_minor                        // :350
若 line.isChorus（副歌）：
    staggerAmount = baseFontSize * (0.06 + power * 0.12)        // :353
    rawY += (i % 2 === 0 ? +1 : -1) * staggerAmount             // :354
thetaRot = -(ellipseTiltDeg ?? 45) * π/180        // :359
x = rawX*cos θ - rawY*sin θ                       // :366
y = rawX*sin θ + rawY*cos θ                       // :367
tangentAngle = normalizeReadableAngle(atan2(rotatedTangentY, rotatedTangentX)*180/π)  // :373
```

可见范围与透明度（`:380-430`）：

```text
maxVisibleDist = currentRx * 0.48                  // :380（焦点带宽度）
distRatio      = min(1, |deltaDist| / maxVisibleDist)   // :381
distanceOpacity = 0.68 + 0.32 * D^1.9              // :387
finalOpacity = (0.35 + 0.65 * D^1.5 * (0.35 + 0.65*F)) * distanceOpacity   // :388
cosThreshold = 1.0 - 1.2 * progress                // :411（背面边界淡出）
若 localCos > cosThreshold：
    boundaryFade = clamp(1 - (localCos - cosThreshold)/0.15, 0, 1)   // :413
    finalOpacity *= boundaryFade                                    // :416
blur = 8.0 * (1 - D) * (1 - 0.5*F)                 // :426（背面模糊，单位 px）
```

行切换的"长度淡入/缩放"（`:271-277`）：

```text
targetMinOpacity = 1 - combinedStrength            // :271
targetMinScale   = 1 - combinedStrength * 0.25     // :272
lengthFadeFactor = 1 - (1 - targetMinOpacity) * transitionProgress   // :276
lengthScaleFactor = 1 - (1 - targetMinScale) * transitionProgress    // :277
```

翻译文字走同一套椭圆几何但另有一套测量（`:183-191`，`CLADDAGH_TRANSLATION_FONT_RATIO = 0.5`），并有 `gapPx * depthScale` 的下沉（`:550`，`depthScale = 0.22 + 0.98*D^1.5`，`:547`）。

### 颜色规则

- `baseColor = colorWithAlpha(theme.primaryColor, 0.55)`（`CladdaghRingLine.tsx:143`）。
- `highlightColor = theme.accentColor || theme.primaryColor`（`:144`）；逐字若命中 `theme.wordColors` 的区间，则用该词颜色（`:168-171`、`:449` `finalHighlightColor = item.charColor || highlightColor`）。
- 节拍染色（`VisualizerCladdagh.tsx:101-111`）：bass 包络 → `mixColors` 在 primary/accent 间混合，`alpha` 从 0.2 提到 0.95。
- 发光：`claddaghGlow.ts` 的 `claddaghGlowStyle`：`DROP_SHADOW_SCALE = 0.5`、副歌 `0.4`、`CHORUS_MIDDLE_ALPHA = 0.2`（多层 `text-shadow`/`filter: drop-shadow`）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 环形滚动 | `curLineOffset`/`wordOffset` ← 行/词进度（`currentTime` 归一化到弧长），速度由 `claddaghTuning` 控制 |
| 副歌抖动 | `power`（bass，0..1）× `baseFontSize * 0.12`，奇偶字符上下交替（`:353-354`） |
| 节拍染色 | `visualizerCladdagh` 的 bass 平方 `bassSqr` → `scaleX = 1 + bassSqr*1.5`、`scaleY = 1 + bassSqr*0.5`（整环缩放脉冲） |
| 换行过渡 | `CLADDAGH_NEXT_LINE_ENTRY_LEAD_SECONDS = 0.34`，新行提前 0.34s 入场（`:252-253`） |
| 节拍 | 用 **bass**，不用 beat 事件 |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 方案 |
| --- | --- | --- |
| 每个字素一个 `<span>` + `filter: blur(px)` | `:426` | GDI+ 无逐元素模糊。**必须预渲染软边字形精灵**：每个字素（字 + 字号 + 颜色）画进 `Bitmap`，按 `blur` 值从一组预生成的模糊级别（0/1/2/4/8 px）中选最近的一张；`blur` 连续变化时用两级交叉淡入 |
| `text-shadow`/`drop-shadow` 发光 | `claddaghGlow.ts` | 同 classic：模糊 alpha 贴图染色叠加 |
| 逐字 `transform: rotate(tangentAngle)` | `:373` | `Graphics.RotateTransform(tangentAngle)`，注意 GDI+ 的旋转是顺时针为正、角度单位度 |
| `opacity` 逐字 | `:388` | `Color.FromArgb((int)(255*opacity), r,g,b)`；若追求正确叠加，用 `LockBits` 逐像素 alpha 合成（字数不多时 `SourceOver` 已足够） |
| 椭圆几何 | `:334-367` | 纯数学，**可直接照抄**：GDI+ 的 `Matrix` 做 `rotate(-ellipseTiltDeg)` 后画字即可 |

> **结论**：claddagh 的几何是 17 个模式里**最值得抄**的一段（椭圆的"字距投影 + 深度前缩"用一个 `D = (cos+1)/2` 全解决）；绘制侧的难点只有"逐字模糊"，用 5 级预渲染模糊精灵即可。


## cappella（群唱，order 110）

> 源码：`src/components/visualizer/cappella/`（18 个文件）。**纯 DOM/CSS**（无 `getContext`）。把每一行歌词变成"群聊里的一条消息"：气泡 + 头像 + 可选表情图，左右交替出现。观感：左右交替的对话气泡。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `cappella/entry.tsx` | `modeId: 'cappella'`、`order: 110`、`labelFallback: 'Cappella'` |
| `cappella/cappellaConstants.ts:8-9` | `MAX_VISIBLE_MESSAGES = 20`、`AVATAR_GRID_SIZE = 3`（头像取 3×3 网格中的一个） |
| `cappella/cappellaMessages.ts:36` | `buildCappellaMessages(...)`：把 `lines` 转成消息数组（一次性，换歌/换主题才重建） |
| `cappella/cappellaMessages.ts:80-136` | 左右侧分配：`baseSide = sideSequence[cursor % sideSequence.length]`（:100）、`shouldFlipSide = seededUnit('flip', line.startTime, lineIndex) < sideFlipChance`（:101-102）、`shouldForceRight = (lineIndex+1) % forceRightEveryLines === 0`（:95）；`avatarIndex = resolvedSide === 'left' ? ... : rightAvatarIndex`（:119） |
| `cappella/cappellaReveal.ts:32-60` | `buildCharacterRevealTimes(line, characters)`：逐字素的显现时间。**优先**按 `buildLineGraphemeTimeline(line)` 对齐（长度相等时直接取 `timing.startTime`，:35-39）；否则按词区间回填，未定字符保持 `Number.POSITIVE_INFINITY`（:33），两个有词之间的空格/标点跟随下一个词（:57-59） |
| `cappella/cappellaBubbleMetrics.ts:12-38` | 气泡测量 `measureBubbleText`：`bubbleBorderWidth = 1`，用 `@chenglou/pretext` 的 `layoutWithLines(prepared, maxTextWidth, round(lineHeightPx))`，`textWidth = max(每行宽, fontSize)`，`textHeight = max(行数,1) * lineHeightPx` |
| 音频 | `VisualizerCappella.tsx:30-31,168-169` 取 `audioPower`/`audioBands`，但仅传给 `VisualizerShell`（背景），**气泡动画由行时序驱动** |

### 每帧算法

**1. 三档动画配置**（`cappellaIntensity.ts`，按 `theme.animationIntensity`）：

| | `calm`（:8-49） | `normal`（:95-） | `chaotic`（:51-） |
| --- | --- | --- | --- |
| `sideSequence` | `['left','left','right','left','right']`（:13） | `['left','right','left','right','right']`（:98） | `['left','right','right','left','right','left']`（:56） |
| `sideFlipChance` | `0.08`（:14） | `0.18`（:99） | `0.42`（:57） |
| `activeScale` | `1.07`（:27） | `1.12`（:112） | `1.18`（:70） |
| `activePaddingX` / `inactivePaddingX` | `18` / `16`（:32,34） | `20` / `16`（:117,119） | `22` / `15`（:75,77） |
| `emoActiveSize` | `132`（:43） | `160`（:128） | `178`（:86） |

（`forceRightEveryLines`、`shortLineCarryChance`、`maxRandomEmoRatio` 同在这些 `sequencing` 块里，`cappellaMessages.ts:95,99,85` 使用。）

**2. 可见消息窗口**（`cappellaMessageLayout.ts:70-94` `getVisibleMessages`）：按 `usableHeight = max(200, viewportHeight - 240)`（:94）从当前行向前取若干条，上限 `MAX_VISIBLE_MESSAGES = 20`。

**3. 气泡高度**（`cappellaMessageLayout.ts:24-60` `getEstimatedMessageHeight`）：

```text
fontSize  = message.kind === 'title' ? … : …            // :40
paddingX  = isActive ? activePaddingX : inactivePaddingX // :43
paddingY  = isActive ? activePaddingY : inactivePaddingY // :44
lineHeightPx = fontSize * 1.45                           // :45
measuredHeight = measureBubbleText({...})                 // :46
scaleOverflow  = isActive && activeScale > 1 ? ...        // :60（放大后不裁切的额外高度）
renderedHeight = max(measuredHeight, minHeight)
```

**4. 逐字显现**：每个字素按 `revealTimes[i]` 与 `currentTime` 比较，`revealTimes[i] > currentTime` 时不显示；气泡宽度随显现推进（宽度用 `maxTextWidth` 预测量，避免抖动）。

**5. 头像**（`cappellaMessageLayout.ts:10-13` `getAvatarPosition`）：

```text
safeIndex = ((avatarIndex % 9) + 9) % 9
col = safeIndex % AVATAR_GRID_SIZE(3)
row = floor(safeIndex / 3)
```

### 颜色规则

- 气泡底色/字色/头像边框全部来自 `theme`（primary/accent/background 的 `colorWithAlpha` 变体），无逐帧调色。
- 表情图（emo）按 `pickStableEmoImage(emoPool, key, text, seed)` 确定性挑选（`cappellaMessages.ts:56`）。
- 节拍**不参与**颜色。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 消息出现/退场 | 行的 `startTime`/`endTime`；新行出现时旧行上移（framer layout 动画） |
| 逐字显现 | `buildCharacterRevealTimes` 的逐字素 `startTime` |
| 侧别与翻转 | **确定性随机**（`seededUnit('flip', line.startTime, lineIndex)`），与时间无关，换歌同输入必同结果 |
| 节拍 | 无 |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 方案 |
| --- | --- | --- |
| 圆角气泡 + 小尾巴（`rounded-2xl` + 三角形） | `CappellaMessageRow.tsx`、`CappellaBubbleParts.tsx` | `GraphicsPath`：圆角矩形用 `AddArc`×4 或 `AddRoundedRect` 自写，尾巴用 `AddPolygon`；一次画填充 + 描边（`bubbleBorderWidth = 1`） |
| 聊天气泡的"逐字显现导致宽度变化" | `cappellaReveal.ts` | 用**预测量宽度**（`measureBubbleText`）固定气泡尺寸，只在内部裁切文字——否则 GDI+ 每帧重排会抖 |
| 布局动画（framer `layout`） | `CappellaMessageRow.tsx` | 自己维护每条消息的 `y` 目标值 + 指数平滑（`1-exp(-k*dt)`），不要尝试复刻 framer 的 layout projection |
| 文本换行（`layoutWithLines`） | `cappellaBubbleMetrics.ts:36` | GDI+ 用 `StringFormat` + `RectangleF` 自动换行（`DrawString` 的 `sRect`），但**行高必须自己按 `fontSize*1.45` 控制**，GDI+ 默认行距与之不同 |
| 头像图片圆裁 | `avatarImages.ts` | `GraphicsPath.AddEllipse` + `SetClip` |

---

## monet（莫奈，order 90）

> 源码：`src/components/visualizer/monet/`（21 个文件，最大的三个：`VisualizerMonet.tsx` 40KB、`monetLyricsModel.ts` 27KB、`MonetLyricsRail.tsx` 14.8KB）。**混合**：主歌词是 DOM 轨道（`MonetLyricsRail`），右侧立绘是 `<img>` 交叉淡入（`MonetPortraitImage`），背景是 **Canvas2D 全屏绘制**（`monetBackground.worker.ts:28` 的 `OffscreenCanvas.getContext('2d')`），频谱条是 **Canvas2D**（`AudioOverlay.tsx`）。观感：左侧关键字、右侧立绘、背景像莫奈的笔触。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `monet/entry.tsx` | `modeId: 'monet'`、`order: 90`、`labelFallback: 'Monet'` |
| `monet/monetLyricsModel.ts:150-154` | 尺寸基准：`MONET_RAIL_BASE_MAX_WIDTH_PX = 780`、`BASE_MAX_HEIGHT_PX = 520`、`MONET_PORTRAIT_BASE_MAX_PX = 430`、`MONET_PORTRAIT_INNER_BASE_MAX_PX = 380` |
| `monet/monetRailLayout.ts:34-49` | `MONET_RAIL_WIDTH_FALLBACK_PX = 680`、`HEIGHT_FALLBACK_PX = 340`、`MONET_ACTIVE_GAP_PX = 18`、`MONET_RAIL_MIN_ROWS = 7`、`MONET_SCROLL_STEP_PX = 72` |
| `monet/monetBackgroundPaint.ts:8-12` | 背景画布基准 `1920 × 1080`；绘制颜色只看 `Pick<Theme,'backgroundColor'\|'primaryColor'\|'accentColor'>` |
| `monet/AudioOverlay.tsx:19-20` | `BAR_COUNT = 72`、`MIN_RAW_SPECTRUM_BIN = 6` |

### 每帧算法

**1. 背景（2D canvas，worker 里画）**：

```text
画布 1920×1080 → 每帧（或按需）把莫奈笔触层重绘到 OffscreenCanvas
颜色 = backgroundColor 打底 + primaryColor/accentColor 笔触
主线程只贴图（monetBackgroundPipeline.ts 负责 worker 与主线程的帧同步）
```

**2. 频谱条（`AudioOverlay.tsx`，每帧）**：

```text
对每条 i ∈ [0, 72)：
  c = i / (BAR_COUNT - 1)                                     // 归一化 0..1（低频→高频）
  raw = sampleRawSpectrumProfile(rawSpectrum, c)              // :59-95，Uint8Array 频域
        usableBinCount = max(1, rawSpectrum.length - 6)
        mappedIndex = expm1(c * ln(usableBinCount + 1))       // :66 对数映射
        centerIndex = 6 + mappedIndex
        edgeSoftness = 1 - |c - 0.5|*2
        windowRadius = max(1, round(5 - edgeSoftness*3))      // :69（两端窗口更宽）
        weight = max(0.1, 1 - distance/(windowRadius+1))      // :77 三角窗
        averaged = Σ(value*weight)/Σweight
        noiseFloor = 16 + (1 - c)*12                          // :85
        normalized = clamp((averaged - noiseFloor)/(255 - noiseFloor), 0, 1)
        power = 1.8 + (1 - c)*0.4                             // :89 幂压缩
        processed = normalized^power
        lowFrequencyCompensation = 0.52 + c*0.62              // :92
        presenceLift = 0.92 + sqrt(c)*0.14                    // :93
        value = processed * lowFrequencyCompensation * presenceLift
  （bands 版 `sampleSpectrumProfile` :39-57 用 log10(1+c*9) 在 bands 锚点间插值，
    并加轮廓 `sin(c*π*9.2 + π*0.2)*0.035`）
画法（drawStaticBars :97-102）：
  strokeStyle = colorWithAlpha(theme.primaryColor, 0.96)
  fillStyle   = colorWithAlpha(theme.primaryColor, 0.9)
  lineWidth   = 1.5、lineCap = 'round'
  条高 = value * 可用高度，几何位置按 BAR_COUNT 等分
```

**3. 歌词轨道（DOM）**：`MonetLyricsRail` 每个 token 一个 `MonetRailLine`/`MonetRailTokens`，当前行通过 `monetLyricMotion.ts` 的弹簧跟随（`monetLyricMotion.ts:5-6` 两组参数 `142/28/0.82` 与 `150/30/0.78`，分别用于活动行与整轨滚动）；行距下限 `MONET_ACTIVE_GAP_PX = 18`（或 `lyricFontPx * MONET_ACTIVE_GAP_RATIO`，`monetRailLayout.ts:117`），最少显示 `MONET_RAIL_MIN_ROWS = 7` 行；滚动步长 `MONET_SCROLL_STEP_PX = 72`（滚轮）。

**4. 立绘交叉淡入**（`monetPortraitCrossfade.ts`）：最多保留 `MONET_PORTRAIT_MAX_LAYERS = 4` 层（:33），每层淡入/淡出 `MONET_PORTRAIT_FADE_MS = 900`（:25）。

**5. 浮动装饰**（`MonetFloatingDecor.tsx:29`）：`PARTICLE_COUNT = 10` 个粒子，慢速漂浮。

### 颜色规则

- 背景：`theme.backgroundColor` 为底，`primaryColor`/`accentColor` 为笔触（`monetBackgroundPaint.ts:12`）。
- 频谱条：单色 `theme.primaryColor`，alpha 0.96（描边）/0.9（填充）。
- 歌词：活动行在 primary/accent 间随 `accentMix` 混合（`monetLyricsModel.ts` 的 `buildMonetLyricsModel`，`:162` 的注释表明 `accentMix` 是主题/强调色混合比）。
- 立绘无调色（原图 + 淡入）。

### 时间/节拍驱动

| 量 | 驱动 |
| --- | --- |
| 轨道滚动 | `currentTime` → 当前行 → 弹簧目标位置 |
| 频谱条 | `audioBands`（7 段）+ `rawSpectrum`（原生 FFT，Uint8Array 0..255） |
| 背景笔触 | `audioPower`/低频，缓慢变化 |
| 立绘切换 | 行/段落边界（`monetSongHandoff.ts` 处理换歌） |
| 节拍 | 不读 beat detector，只用频谱与能量 |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 方案 |
| --- | --- | --- |
| `OffscreenCanvas` + worker 画背景 | `monetBackground.worker.ts:28` | GDI+ 侧不需要 worker：用后台线程画到 `Bitmap`，主线程 `DrawImage`；或用 `Bitmap` 池双缓冲。莫奈笔触本质是**大量半透明椭圆/短笔划**，用 `PathGradientBrush`/`TextureBrush` 均可，但要注意 `Graphics.SmoothingMode = AntiAlias` 否则笔触生硬 |
| 全屏 1920×1080 背景缩放到视口 | `monetBackgroundPaint.ts:8` | 预渲染一张固定分辨率位图，按视口 `DrawImage` 缩放（`InterpolationMode.HighQualityBicubic`）；**不要**每帧重画 |
| `lineCap: 'round'` 频谱条 | `AudioOverlay.tsx:102` | `Pen.StartCap/EndCap = LineCap.Round` |
| 频谱条的幂压缩 + 噪声底 | `AudioOverlay.tsx:85-93` | 纯数学，直接照抄；注意 `rawSpectrum` 在 C# 侧要自己从 FFT 拿（`Math.Pow`、`Math.Exp` 一一对应） |
| DOM 滚动 + 弹簧 | `monetLyricMotion.ts:5-6` | 弹簧积分同 classic（`v += (-k*(x-target) - c*v)*dt`）；轨道用 `Matrix` 平移整块文本位图 |
| 立绘圆角/遮罩渐隐 | `monetRailMasks.ts`、`MonetPortraitImage.tsx` | `GraphicsPath` + `LinearGradientBrush` 做 alpha 遮罩（`SetClip` 后叠渐变） |


---

# 第四部分 混合渲染：pendolo（WebGL2 优先 + Canvas2D 回退）

## pendolo（时计 / Pendolo，order 100）

**这是 17 个内建模式里唯一自带 Canvas2D 渲染路径的模式**，而且这条路径被作者当作 WebGL 不可用时的正式回退（不是半成品）：`src/components/visualizer/pendolo/pendoloClockworkDraw2d.ts:172-459`（459 行，纯 `CanvasRenderingContext2D`）。**GDI+ 移植优先级最高**。

引擎：WebGL2 优先（`pendoloClockworkWebGL.ts`，`PendoloClockworkRenderer`），检测失败或封面跨域时整帧退到 Canvas2D（`PendoloClockworkCanvas.tsx:282-296`、`:418-483`）。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `src/components/visualizer/pendolo/entry.tsx:21-24` | `modeId: 'pendolo'`、`order: 100`、`labelFallback: 'Pendolo'` |
| `src/components/visualizer/pendolo/VisualizerPendolo.tsx`（47KB） | 模式主组件：排版、歌词、弹簧 |
| `pendolo/VisualizerPendolo.tsx:72-76` | 从 `VisualizerSharedProps` 解构出 `currentTime`（`MotionValue<number>`，秒）、`audioBands` |
| `pendolo/VisualizerPendolo.tsx:631` | `audioBassMotionValue={audioBands.bass}` —— **只用 `.bass` 一个频段**，单位 0..1（宿主归一），但代码防了 0..255 字节尺度：`normalizePendoloBass`（`pendoloClockworkMotion.ts:84-87`）`value > 1 ? value/255 : value` 再 clamp 0..1 |
| `pendolo/PendoloClockworkCanvas.tsx:91` | `audioBass = 0.18` 是缺省值（拿不到 MotionValue 时恒定 0.18） |
| `pendolo/PendoloClockworkCanvas.tsx:322` | `const rawBass = audioBassMotionValue ? audioBassMotionValue.get() : p.audioBass` |
| `pendolo/VisualizerPendolo.tsx:375` | `baseRadius = Math.min(viewportSize.width, viewportSize.height) * pendoloTuning.arcRadius`，`arcRadius` 默认见 `types` 的 `DEFAULT_PENDOLO_TUNING`，范围 0.25–0.80（`pendolo/tuning.ts:18`） |
| `pendolo/VisualizerPendolo.tsx:377-378` | `lyricRadiusOffset = Math.min(vw, vh) * 0.06`；`lyricRingRadius = baseRadius + lyricRadiusOffset` |
| `pendolo/VisualizerPendolo.tsx:380-384` | `availableTextWidth = max(140, min(vw * 0.46, mirrored ? centerX - baseRadius - 48 : vw - (centerX + baseRadius) - 48))` |
| `pendolo/pendoloGeometry.ts:20-24` | `resolvePendoloWheelCenterX`：镜像时 `vw * (1 - wheelCenterX)`，否则 `vw * wheelCenterX` |
| `pendolo/VisualizerPendolo.tsx:452` | `gearRotationAngleRad = useTransform(tickSpring, v => v * angleStepRad)` —— 主齿轮转角就是"当前滚到第几行"乘角度步长 |

**音频与时间驱动量的取法（重要，决定了什么能动）**：

- 低音 `audioBands.bass` → `smoothedBass` → 摆轮振幅、相位速度（见下节）。
- 主齿轮转角**不接受音频**，只接受**换行**（`VisualizerPendolo.tsx:55` 注释：`Advance of song lines triggers a springy mechanical escapement ratchet step`）。
- 秒齿轮：无节拍时按**歌曲秒**拨动（`dt` 累加），有 `齿轮随拍` 时改为按节拍拨动。
- 歌词行位置：`calculatePendoloWheelLayout`（`pendoloGeometry.ts:29-124`）把行索引映射成弧上的角度 → 屏幕坐标。

### 每帧算法

**阶段 A：运动积分**（`pendolo/PendoloClockworkCanvas.tsx:312-348`，`render(timestamp)`）

```text
dt = min((timestamp - lastTimestamp) / 1000, 0.05)          // :319 上限 50 ms，防后台回来暴走
motion = stepPendoloClockworkMotion(state, dt, rawBass, paused, profile, beatInput)   // :341-348
escapementAngle = escapementAngleMotionValue.get()          // :351 换行弹簧的当前值 × angleStepRad
frame = { centerX: cx - box.left, centerY: cy - box.top, baseRadius, lyricRingRadius,
          escapementAngle, phase, bassOscillation, secondGearAngle, transBeatAngle,
          primaryTextColor, accentTextColor, backgroundColor, showGearDecor,
          showCenterGradient, showCover, coverImage, ... }  // :354-377
```

**阶段 A1：弹簧积分**（`pendolo/pendoloClockworkMotion.ts:93-168` `stepPendoloClockworkMotion`）

```text
clampedBass = normalizePendoloBass(rawBass)
state.smoothedBass += (clampedBass - state.smoothedBass) * min(0.24, 0.12 * profile.bassResponseMultiplier)  // :103-104 固定混合系数，不乘 dt
bass = state.smoothedBass
if (!paused):
    state.phase += dt * (2.8 + bass * 3.5 * profile.bassResponseMultiplier) * profile.balanceSpeedMultiplier   // :109-111
    if (beat):   // 齿轮随拍
        if (downbeats > 0)      { transBeatTarget += 2π;        secondGearStep -= 15 }
        else if (beats > 0)     { transBeatTarget += 2π / 24;   secondGearStep -= 1 }        // :116-122
        // 两个齿轮朝相反方向、一根弹簧欠阻尼：
        secondGearVelocity += (secondTarget - secondGearAngle) * 260 * dt                       // BEAT_GEAR_STIFFNESS = 260
        secondGearVelocity *= exp(-19 * dt)                                                    // BEAT_GEAR_DAMPING = 19
        secondGearAngle    += secondGearVelocity * dt
        transBeatVelocity  += (transBeatTarget - transBeatAngle) * 260 * dt
        transBeatVelocity  *= exp(-19 * dt)
        transBeatAngle     += transBeatVelocity * dt
        if (beats || downbeats):                                                              // :131-135
            balanceDirection = -balanceDirection
            gain = downbeats > 0 ? downbeatGain : beatGain
            balanceAmplitude = (SWING_BASE 0.25 + SWING_GAIN 0.6 * min(1, gain)) * profile.balanceAmplitudeMultiplier
        balanceVelocity += (balanceDirection * balanceAmplitude - balanceAngle) * 140 * dt     // SWING_STIFFNESS = 140
        balanceVelocity *= exp(-9 * dt)                                                        // SWING_DAMPING = 9
        balanceAngle    += balanceVelocity * dt
    else:                                                                                      // 无节拍：秒齿轮按秒走
        secondGearElapsed += dt
        completedSteps = floor(secondGearElapsed)                                              // :141-146
        secondGearStep += completedSteps;  secondGearElapsed -= completedSteps
        secondGearTarget = secondGearStep * (2π / 15)
        secondGearVelocity += (secondGearTarget - secondGearAngle) * 92 * profile.escapementSpringMultiplier * dt
        secondGearVelocity *= exp(-13 * profile.escapementDampingMultiplier * dt)
        secondGearAngle    += secondGearVelocity * dt
bassOscillation = beat ? balanceAngle
                        : sin(phase) * (0.15 + bass * 0.70 * profile.bassResponseMultiplier) * profile.balanceAmplitudeMultiplier  // :155-159
return { bass, bassOscillation, secondGearAngle, transBeatAngle, phase }
```

`PendoloMotionProfile` 三档（`pendolo/pendoloMotionProfile.ts:17-51`）：`calm` = balanceSpeed 0.72 / Amplitude 0.58 / bass 0.62 / spring 0.72 / damping 1.2；`normal` = 全 1；`chaotic` = 1.3 / 1.42 / 1.38 / 1.3 / 0.84。

**阶段 A2：换行时的擒纵棘爪**（`pendolo/VisualizerPendolo.tsx:356-360`）

```text
tickSpring = useSpring(targetLineIndex, {
    stiffness: 180 * tickSnappiness * profile.escapementSpringMultiplier,
    damping:   (18 + 4 / max(0.5, tickSnappiness)) * profile.escapementDampingMultiplier,
    mass:      0.8,
})
gearRotationAngleRad = tickSpring * angleStepRad        // :452
angleStepRad = (arcAngleDeg * π / 180) / (visibleWindowCount - 1)     // pendoloGeometry.ts:47-49，visibleWindowCount = 9
```

**阶段 B：Canvas2D 绘制顺序**（`pendolo/pendoloClockworkDraw2d.ts:173-459` `drawPendoloClockwork2d`，**严格按此顺序画**）

```text
transform：ctx.setTransform(dpr,0,0,dpr,0,0) → clearRect → 可选投影仿射（PendoloClockworkCanvas.tsx:457-471）

0)  中央径向渐变（showCenterGradient 时，:198-211）
    createRadialGradient(cx, cy, 0, cx, cy, gradientR = baseRadius * 1.65)
    stop 0    = backgroundColor alpha 0.72
    stop 0.35 = 0.52
    stop 0.7  = 0.20
    stop 1    = 0
    填充半径 gradientR 的圆
0.5) 表盘封面图（showCover 时，:214-232）
    clip 圆半径 coverRadius = baseRadius * 0.88
    globalAlpha = 0.42 * (showGearDecor === 'full' ? 1.0 : 0.6)
    镜像时先 translate(cx,0)/scale(-1,1)/translate(-cx,0)，把图翻回来（:225-229）
    drawImage(cover, cx - coverRadius, cy - coverRadius, 2*coverRadius, 2*coverRadius)
if (showGearDecor === 'none') return                                        // :234 只画上面两层
palette = buildPendoloClockworkPalette(...)  // 见"颜色规则"

1)  同心导引环 + 刻度（:239-267）
    strokeStyle = primaryAlpha15，lineWidth = 1
    5 个环半径 = baseRadius * [0.3, 0.6, 0.85, 1.15, 1.4]
    外圈刻度 60 根（每 6°），角度 = i*2π/60 + escapementAngle * 0.2
      i % 5 == 0 → 主刻度：长 12，strokeStyle = accentAlpha35，lineWidth = 1.5
      否则        → 短刻度：长 6， primaryAlpha15，1
    起点半径 outerTickR = baseRadius * 1.15

2)  主擒纵齿轮（:269-320）
    drawGearTeeth(cx, cy, baseRadius + 8, teeth 36, depth 10, rot escapementAngle, gearAccentAlpha, lw 2.2, fill mainGearFill)
    drawSpokedWheel(cx, cy, hub 0.20R, rim 0.85R, spokes 6, rot escapementAngle, gearPrimaryAlpha, lw 1.8)
    倒角双环：半径 0.88R、0.92R，bevelRing，lw 0.8
    玑镂放射纹 48 根（:296-308）：内半径 0.62R，外半径 0.83R；
        偶数根从 0.62R 起，奇数根从 0.62R + (0.83R-0.62R)*0.3 起
        偶数 primaryAlpha10 / 奇数 guillocheAlt，lw 0.7
    铆钉 12 个：半径 0.96R，圆心半径 2.2，rivetStroke，lw 0.8

3)  中心轮毂与太阳轮小齿（:322-328）
    drawGearTeeth(cx, cy, baseRadius * 0.22, teeth 12, depth 6, rot -escapementAngle * 2.5, gearAccentStrongAlpha, lw 2.1)
    drawJewel(cx, cy, outer 4.5, inner 2.5, jewelStroke, jewelFill, lw 1.2, 0.8)

4)  行星轮组（:330-343）：3 个
    orbitAngleBase = escapementAngle * 0.4
    planetAngle = orbitAngleBase + i * 2π / 3，位置 (cx + orbitR cos, cy + orbitR sin)，orbitR = baseRadius * 0.52
    drawGearTeeth(px, py, planetR = baseRadius * 0.16, teeth 14, depth 5, rot -escapementAngle*3 + i*0.5, planetGearAlpha, lw 1.7)
    drawJewel(px, py, 3.5, 1.8, lw 1, 0.7)

5)  左上摆轮组件（:345-368）
    balanceGearAngle = phase * 0.1
    drawGearTeeth(balanceCx, balanceCy, balanceR, teeth 20, depth 7, balanceGearAngle, gearAccentStrongAlpha, lw 2.1, fill balanceGearFill)
    内圈保留环：半径 balanceR * 0.52，gearPrimarySubtleAlpha，lw 1.8
    游丝 drawHairspring(balanceCx, balanceCy, startR 0.56*balanceR, endR 0.88*balanceR, coils 3.5,
                       rot bassOscillation * 0.6 + balanceGearAngle * 0.3, accentTextColor alpha 0.30*m, lw 0.8)
    drawJewel(3.5, 1.8, lw 1, 0.7)

    中层传动齿轮（:370-407）
    transAngle = -escapementAngle * 1.4 + transBeatAngle
    drawGearTeeth(transCx, transCy, transR, teeth 24, depth 7, transAngle, gearPrimaryAlpha, lw 1.8)
    drawSpokedWheel(transCx, transCy, hub 0.25*transR, rim 0.85*transR, spokes 5, transAngle, gearPrimarySubtleAlpha, lw 1.5)
    Geneva 直纹（:383-402）：clip 半径 0.80*transR，span = transR*1.6，step = span/10，画 i=1..9 九条；
        偶数 primaryAlpha10 / 奇数 genevaAlt，lw 0.7
    drawJewel(3.5, 1.8, 1, 0.7)

    秒齿轮（:409-423）
    drawGearTeeth(secondGearCx, secondGearCy, secondGearR, teeth 15, depth 5, secondGearAngle, gearAccentAlpha, lw 1.8, fill secondGearFill)
    drawSpokedWheel(..., hub 0.28, rim 0.76, spokes 4, rot -secondGearAngle, gearPrimarySubtleAlpha, lw 1.3)   // 反向转
    drawJewel(2.8, 1.5, 0.8, 0.6)

    惰轮（:425-440）
    drawGearTeeth(idlerCx, idlerCy, idlerR, teeth 10, depth 3.5, rot escapementAngle * 2.2, idlerStroke, lw 1.3)
    内环 0.45*idlerR，idlerInner，lw 0.8；drawJewel(2.2, 1.2, 0.7, 0.5)

6)  焦点轴与箭头（:442-458）
    strokeStyle = gearAccentStrongAlpha，lw 2，水平线从 (cx + 0.8*baseRadius, cy) 到 (cx + focalAxisEndRadius, cy)
    箭头：三点三角 (fx, cy-4) → (fx+8, cy) → (fx, cy+4)，fill = gearAccentStrongAlpha
```

**各锚点位置**（`pendolo/pendoloClockworkScene.ts:104-140` `resolvePendoloClockworkAnchors`，R = baseRadius）：

| 锚点 | 公式 |
| --- | --- |
| 摆轮 | `balanceCx = cx + 0.2R`、`balanceCy = cy - 0.75R`、`balanceR = 0.28R` |
| 传动轮 | `transCx = cx + 0.32R`、`transCy = cy + 0.78R`、`transR = 0.34R` |
| 秒轮 | `secondGearCx = cx + 0.68R`、`secondGearCy = cy + 0.76R`、`secondGearR = 0.16R` |
| 惰轮 | `idlerCx = (transCx + secondGearCx)/2 + 0.04R`、`idlerCy = (transCy + secondGearCy)/2 - 0.02R`、`idlerR = 0.08R` |
| 焦点轴末端 | `focalAxisEndRadius = lyricRingRadius - max(14, baseRadius * 0.025)`（`Math.min` 包一层） |
| 行星轮 | `orbitR = 0.52R`、`planetR = 0.16R` |
| 封面 / 渐变 | `coverRadius = 0.88R`、`gradientR = 1.65R` |

**齿形几何**（`pendoloClockworkDraw2d.ts:12-65` `drawGearTeeth`，GDI+ 要照抄这段）：

```text
innerR = radius - toothDepth;  outerR = radius;  step = 2π / teethCount
对每个齿 i：base = i * step
    a0 = base - step*0.22 → 内径点
    a1 = base - step*0.12 → 外径点
    a2 = base + step*0.12 → 外径点
    a3 = base + step*0.22 → 内径点
    路径：moveTo(a0) → lineTo(a1) → lineTo(a2) → lineTo(a3) → 下一齿 lineTo(a0') … closePath
先 fill（有 fillColor 时）再 stroke —— 梯形齿，四分之一齿距的斜边
```

**辐条轮**（`:68-113` `drawSpokedWheel`）：hub 圆 + rim 圆各描一次；spokeCount 根从 hubR 到 rimR 的径向线；**减重孔** = 在 `midR = (hubR + rimR) * 0.5`、孔半径 `holeR = (rimR - hubR) * 0.22` 上，按 `i * step + step * 0.5` 错开半个齿距画圆（描边，不填充）。

**游丝**（`:116-147` `drawHairspring`）：`totalAngle = coils * 2π`，`steps = coils * 60` 段折线，半径按 `r = startR + (endR - startR) * pow(t, 0.9)` 增长（`t = i/steps`）——**不是对数螺旋，是 0.9 次幂螺旋**。

**宝石轴承**（`:149-170` `drawJewel`）：两个同心圆描边（外圈用 `jewelStrokeColor`，内圈用 `jewelFillColor`），半径与线宽都由调用处给（见上表 `3.5/1.8/1/0.7` 之类）。

**歌词文字层**（不在 canvas 里，是 HTML/React 层，`VisualizerPendolo.tsx:780-840` 附近）：

```text
每行一个 <div>，位置由 calculatePendoloWheelLayout 给的 item.x / item.y / item.angleRad 决定
字号：焦点行 28 * lyricsFontScale，其余 22 * lyricsFontScale（:697，Math.round）
行高：fontPx * 1.2（:469-473 buildPendoloTextLayout 传入）
颜色：colorWithAlpha(primaryTextColor, 0.75)（:812）
letterSpacing：'0.01em'（:813）
透明度：item.alpha = max(0.12, cos(angle * 0.75)^2.5 * (1 - absDistance * 0.18))（pendoloGeometry.ts:102）
缩放：焦点 item.scale = activeScale（1.00–1.60），否则 max(0.7, 1 - absDistance * 0.08)（:105-107）
最大宽度：availableTextWidth / item.scale（:697）
```

### 颜色规则

调色板**完全由主题的两个字色派生**，没有独立色值表：`buildPendoloClockworkPalette(primaryTextColor, accentTextColor, showGearDecor)`（`pendolo/pendoloClockworkScene.ts:71-101`）。强度系数 `m = showGearDecor === 'full' ? 1.0 : 0.6`（`:77`）。

| 字段 | 值 |
| --- | --- |
| `primaryAlpha10` | primary α `0.10 * m` |
| `primaryAlpha15` | primary α `0.15 * m` |
| `accentAlpha35` | accent α `0.35 * m` |
| `gearPrimaryAlpha` | primary α `0.42 * m` |
| `gearPrimarySubtleAlpha` | primary α `0.32 * m` |
| `gearAccentAlpha` | accent α `0.58 * m` |
| `gearAccentStrongAlpha` | accent α `0.72 * m` |
| `planetGearAlpha` | primary α `0.24 * m` |
| `jewelFillColor` | accent α `0.28 * m` |
| `jewelStrokeColor` | accent α `0.65 * m` |
| `mainGearFill` / `balanceGearFill` / `secondGearFill` | accent α `0.08 * m` / `0.10 * m` / `0.06 * m` |
| `bevelRing` / `rivetStroke` | primary α `0.18 * m` / `0.25 * m` |
| `guillocheAlt` / `genevaAlt` | primary α `0.07 * m` / `0.06 * m` |
| `idlerStroke` / `idlerInner` | primary α `0.28 * m` / `0.18 * m` |

- 中央渐变用 `backgroundColor`（主题背景色）从 α 0.72 衰减到 0（`pendoloClockworkDraw2d.ts:200-207`）——**是"压暗中央"而不是加色**。
- 封面图 α = `0.42 * (full ? 1.0 : 0.6)`（`:221`）。
- 游丝 α = `0.30 * m`（`:362`）。
- **颜色不随能量变化**：没有任何一处把 `bass` 乘进颜色。能量只改几何（相位速度、摆幅、振荡角）。
- 副歌（chorus）例外：`resolvePendoloChorusPresentation`（`pendoloMotionProfile.ts:70-84`）给出 `accentMix = 0.58`（副歌）/`0.32`（常态）、`haloOpacity` 0.22/0.34/0.5、`haloScale` 1.012/1.026/1.045、`glowMultiplier` 0.72/1/1.42，作用在**文字层**而非齿轮。

### 时间/节拍驱动

| 量 | 驱动源 |
| --- | --- |
| `dt` | `min((timestamp - lastTimestamp)/1000, 0.05)`（`PendoloClockworkCanvas.tsx:319`） |
| `phase`（摆轮相位、装饰齿轮转角） | `+= dt * (2.8 + bass * 3.5 * mult) * profile.balanceSpeedMultiplier`（`pendoloClockworkMotion.ts:109-111`）→ 低音可以把它推到 2.8~6.3 rad/s |
| `bassOscillation`（游丝摆动角） | 无节拍：`sin(phase) * (0.15 + bass*0.70*mult) * ampMult`（`:157-159`）；有节拍：`balanceAngle`（节拍弹簧） |
| 秒齿轮角 | 无节拍：**按歌曲秒**拨（`secondGearElapsed += dt`，满 1 秒进 1 齿，`:141-146`）；有节拍：**按节拍/重拍**拨（1 齿 / 整圈，`:116-122`） |
| 主齿轮转角 | **只跟换行**：`tickSpring(lineIndex) * angleStepRad`（`VisualizerPendolo.tsx:452`），弹簧 stiffness 180、damping 18+4/snappiness、mass 0.8 |
| 中心小齿轮/行星轮/惰轮 | 全部是 `escapementAngle` 的整数或半整数倍（`-2.5×`、`-3× + i*0.5`、`2.2×`）→ 它们跟着主轮"反着快转" |
| 铆钉圈、玑镂、Geneva 纹 | 跟着 `escapementAngle` 整体旋转 |
| 暂停 | `paused` 时只跳过积分（`:108`），`bassOscillation` 仍按冻结的 `phase` 输出 → 画面静止不动 |

### GDI+ 落地难点

**总体判断：这是全套模式里唯一能几乎 1:1 移植到 GDI+ 的**——全部是"圆 + 折线 + 多边形描边/填充"，Canvas2D API 与 `System.Drawing` 一一对应。

| 原文用法 | 位置 | GDI+ 等价 |
| --- | --- | --- |
| `ctx.save/translate/rotate/restore` 画齿轮 | 全文件 | `Graphics.Save()` + `TranslateTransform` + `RotateTransform` + `Restore`，语义完全一致；注意 `rotate` 用弧度，`RotateTransform` 用度 |
| `ctx.beginPath/moveTo/lineTo/closePath` + `fill` + `stroke` | `:32-63` | `GraphicsPath` + `AddLine`，先 `FillPath` 再 `DrawPath`（顺序不能反：原文也是先 fill 后 stroke） |
| `ctx.arc(0,0,r,0,2π)` 描边圆 | 多处 | `GraphicsPath.AddEllipse(x-r, y-r, 2r, 2r)` + `DrawPath`；**不要用 `DrawEllipse`**——它在半径 < 1 px 时和 stroke 抗锯齿行为不同，用 `AddEllipse` 走 path 更接近 |
| `ctx.lineWidth` 小数（0.7、0.8、1.2、1.3、1.5、1.7、1.8、2.1、2.2） | 全文件 | `Pen.Width = 0.7f` 等，GDI+ 支持小数线宽；`Pen.LineJoin = LineJoin.Round`（原文 `lineJoin` 默认 miter，但齿轮齿是锐角，用 Round 更接近抗锯齿观感）、`Pen.StartCap/EndCap = LineCap.Round` |
| `strokeStyle = rgba(r,g,b,alpha)` 大量半透明描边 | palette | `Color.FromArgb(alpha255, r, g, b)` + `new Pen(color, width)`；**一条 Pen 一个颜色**，所以每个 palette 字段都要预先建好 Pen |
| `createRadialGradient` + 4 个 alpha stop（中央压暗） | `:200-211` | `GraphicsPath.AddEllipse` → `PathGradientBrush`，`CenterColor = Color.FromArgb(0.72*255, bg)`，`SurroundColors` 只能是单色/每点色，**做不出 0.35/0.7 两个中间 stop**。两种替代：① 把 4 个 stop 拆成 4 个同心 `PathGradientBrush` 叠加（α 0.72→0.52、0.52→0.20、0.20→0）——标准做法，观感几乎一致；② 离屏 `Bitmap` + `LockBits` 逐像素算 `lerp(0.72, 0, r/R)` 曲线，一次性生成 256×256 精灵后 `DrawImage` 拉伸（更快，适合每帧复用） |
| `globalAlpha = 0.42 * k` 后 `drawImage` 封面 | `:216-232` | `ImageAttributes.SetColorMatrix`（α 行乘 0.42k）或 `Graphics.CompositingMode` + 先画到临时 Bitmap 再用 `ColorMatrix` 缩放 α；`Graphics.SetClip(new GraphicsPath(ellipse))` 做圆形裁剪 |
| 镜像 `translate/scale(-1,1)` 翻图 | `:225-229` | `Graphics.ScaleTransform(-1, 1)` 配合 `TranslateTransform`，或 `DrawImage(image, destRect, srcRect, GraphicsUnit.Pixel)` + `RotateFlip` 预处理 |
| `ctx.clip()` | `:219`、`:390` | `Graphics.SetClip(path, CombineMode.Intersect)`；用完必须 `Restore` |
| 齿形多边形的**锐角 miter** | `:55` closePath 后 stroke | GDI+ 默认 miter 会在极锐角处拉长尖刺（miter limit 默认 4），原文锯齿顶角约 90°，不会触发；若出现尖刺设 `Pen.MiterLimit = 2` |
| DPR 缩放 `setTransform(dpr,0,0,dpr,0,0)` | `PendoloClockworkCanvas.tsx:458` | `Graphics.ScaleTransform(dpr, dpr)`；画布尺寸 `Math.Round(width * dpr)`（`:451-456`）——**像素对齐要自己 round**，否则细线（0.7–1.2 px）会糊 |
| 文字层 `text-shadow`/CSS glow：`drop-shadow(0 0 4px accent α0.65) drop-shadow(0 0 12px accent α0.3)` | `PendoloClockworkCanvas.tsx:515-517` | 预渲染软边精灵：把整行文字画进临时 Bitmap → `LockBits` 做两次高斯近似（半径 4 px、12 px）→ 以 accent 着色 → 底层叠原文。或用"描边多层"近似：同一 `GraphicsPath` 以 lw 8/24 的 accent 半透明 Pen 画 2 遍再画实字 |
| WebGL 路径（`pendoloClockworkMeshes.ts` 把齿轮三角化后 instancing） | `pendoloClockworkWebGL.ts` | 不需要移植：GDI+ 直接走 2D 路径即可 |
| 倾斜/透视（`pendoloDialProjection.ts`） | `PendoloClockworkCanvas.tsx:461-467` | Canvas2D 回退本身**就只取矩阵的仿射部分、丢掉透视**（`:460` 注释 + `ctx.transform(m[0], m[3], m[1], m[4], 0, 0)`）→ GDI+ 用 `Matrix(m0, m1, m2, m3, 0, 0)` 同样只支持仿射，**和原文回退路径行为一致**，透视效果明确放弃即可 |
| 分层视差（`parallaxScalePx`/`parallaxLift`/`parallaxInvFocal`） | `pendoloClockworkScene.ts:38-45` | 仅 WebGL 与倾斜共用；Canvas2D 路径未使用（`draw2d` 内无引用）→ 移植时可省略并注明 |

> **移植建议顺序**：① 先把 `drawGearTeeth`/`drawSpokedWheel`/`drawHairspring`/`drawJewel` 四个原语照抄（纯数学 + `GraphicsPath`）；② 抄 `resolvePendoloClockworkAnchors` 的锚点表；③ 抄 `buildPendoloClockworkPalette`；④ 抄 `stepPendoloClockworkMotion`（弹簧积分，注意 `smoothedBass` 那行**没有乘 dt**）；⑤ 抄 `calculatePendoloWheelLayout` 的行→弧角映射；⑥ 最后接歌词层（`DrawString` + 逐行旋转/缩放）


---

# 第五部分 示例 mod：52Hz（PixiJS + 自定义 GLSL filter）

## mod 模式：52Hz（`mod:visualizer52hz:rings`）

> 源码：`mods/visualizer52hz/`（示例 mod，不在 `src/` 内）。引擎：**PixiJS + 自定义 GLSL filter**（`mods/visualizer52hz/stage.mjs:11` `import * as PIXI from './vendor/pixi.min.mjs'`，`rippleFilter.mjs:189-200` 的 `new pixi.Filter({ glProgram: ... })`）。画面上只有两样东西：一张全屏白色 sprite 上挂的一个片元着色器（画年轮），和一层 DOM 之外的 Pixi 文字层（画歌词字形）。

### 入口与数据

| 位置 | 内容 |
| --- | --- |
| `mods/visualizer52hz/client.mjs:69-81` | `export default function activate(folium)`，`folium.registries.visualizers.register({ id: 'rings', label: { 'zh-CN': '52Hz', en: '52Hz' }, order: 430, mount: (container, ctx) => mount52Hz(folium, container, ctx), settings })` |
| `mods/visualizer52hz/client.mjs:18-67` | 五个设置项：`reach`（0.4–2，步 0.05，默认 1）、`beatSensitivity`（0.4–2.5，默认 1）、`sensitivity`（0.2–3，默认 1）、`opacity`（0.1–1，默认 0.8）、`fontScale`（0.6–1.6，默认 1） |
| `mods/visualizer52hz/stage.mjs:82` | `export const mount52Hz = (folium, container, ctx)`；返回 dispose 函数（`:416-420`） |
| `mods/visualizer52hz/stage.mjs:350-372` | `const tick = ()` —— 由 `ctx.onFrame(tick)`（`:401`）每帧驱动 |

**音频特征**（全部来自宿主注入的 `ctx.audio`）：

- `mods/visualizer52hz/stage.mjs:71-72`：`const bands = audio.getBands(); const raw = 0.6 * audio.getPower() + 0.4 * bands.bass;` —— `getPower()` 与 `getBands()` 的 `.bass`/`.lowMid` 都是 **0..1** 归一量。
- `mods/visualizer52hz/beatDetector.mjs:24-42` `lowFlux(audio)`：优先用频谱，`audio.getSpectrum()` 返回 **0..255** 的字节谱；取 bins `LOW_BIN_START = 1` 到 `LOW_BIN_END = 12`（`beatDetector.mjs:10-11` 注释：宿主 FFT size 下约 21 Hz/bin，1–12 约 21–260 Hz，底鼓与贝斯）。无频谱时退回 `0.7 * bands.bass + 0.3 * bands.lowMid` 的正向差分（`:37-41`）。
- `mods/visualizer52hz/stage.mjs:351`：时间一律取 `ctx.lyricTime.get()`（歌词时钟，秒），不是 `performance.now()`。

### 每帧算法

按执行顺序（`mods/visualizer52hz/stage.mjs:350-372`）：

1. `const time = ctx.lyricTime.get()`。
2. 非静态预览时：`recordAudio(time, performance.now())`，然后 `lastTime = time; lastWall = wall`。
3. `const source = sourceAt(time)`；若 `source?.key` 与 `shownKey` 不同 → `switchSource(source, time)`、`applyWindows()`、`dirty = true`。
4. 若 `!dirty && time === renderedTime` → 直接返回（暂停时不重绘）。
5. `const fading = text.update(time, ctx.staticMode)`；`ring.uniforms.uTime = time`；`ring.uniforms.uHistoryStart = historyStart`；`app.render()`；`dirty = fading`。

**2a. 把音频录进两条 1024 格的历史条**（`stage.mjs:316-345` `recordAudio(time, wall)`）：

```text
dt      = lastTime === null ? 0 : time - lastTime
wallDt  = lastWall === null ? 0 : (wall - lastWall) / 1000
jumped  = lastTime === null || dt < -1e-3 || abs(dt - wallDt) > SEEK_JUMP_SEC(0.5)   // :319 跳转判定
if (jumped) { resetRecord(time); return }                                            // :320-323
sampleIndex = floor(time * HISTORY_RATE)      // HISTORY_RATE = 60（rippleFilter.mjs:16）
if (sampleIndex === lastSampleIndex) return
value  = follower.step(ctx.audio, settings.sensitivity ?? 1, dt)                     // :327
first  = max(lastSampleIndex + 1, sampleIndex - HISTORY_SIZE + 1)                    // HISTORY_SIZE = 1024
for index in first..sampleIndex:                                                     // :330-333
    historyData[cellOf(index)] = value
    beatData[cellOf(index)]    = min(FAR_FROM_BEAT(99), index / HISTORY_RATE - lastBeatTime)
if (beats.step(ctx.audio, time, dt, settings.beatSensitivity ?? 1)):                 // :334
    lastBeatTime = sampleIndex / HISTORY_RATE
    oldest = max(sampleIndex - BEAT_LOOKBACK_SAMPLES(30), ceil(historyStart * HISTORY_RATE))
    for index in sampleIndex..oldest step -1:                                        // :337-340
        beatData[cellOf(index)] = min(beatData[cellOf(index)], (sampleIndex - index) / HISTORY_RATE)
historySource.update(); beatSource.update()
```

`cellOf(index) = ((index % 1024) + 1024) % 1024`（`stage.mjs:123`）—— 环形缓冲。

**2b. 响度包络**（`stage.mjs:62-80` `createEnergyFollower`）：

```text
peak     = 0.2                    // 初始
envelope = 0
step(audio, sensitivity, dt):
    if (!audio) return ENERGY_FLOOR(0.06)
    raw    = 0.6 * audio.getPower() + 0.4 * bands.bass
    peak   = max(raw, peak * exp(-dt / 8), 0.08)        // :73 慢衰减峰值，8 秒
    target = min(1, (raw / peak) * sensitivity)
    rate   = target > envelope ? 1 - exp(-dt / 0.03)    // 起音 30 ms
                               : 1 - exp(-dt / 0.35)    // 释放 350 ms
    envelope += (target - envelope) * rate
    return ENERGY_FLOOR + (1 - ENERGY_FLOOR) * envelope  // 0.06 + 0.94 * envelope
```

**2c. 节拍检测**（`mods/visualizer52hz/beatDetector.mjs:57-71`）：

```text
flux      = audio ? lowFlux(audio) : 0
alpha     = 1 - exp(-max(dt, 0) / TRACK_SEC(1.2))
deviation = sqrt(max(variance, 0))
threshold = max(FLOOR(0.012), mean + (1.8 / max(sensitivity, 0.1)) * deviation)   // :61
sinceLast = time - lastBeat
onset     = flux > threshold && sinceLast >= MIN_GAP_SEC(0.28)                    // ~214 BPM 上限
mean     += alpha * (flux - mean);      // 指数均值
variance += alpha * ((flux - mean) ** 2 - variance);
if (onset || sinceLast >= MAX_GAP_SEC(2)) { lastBeat = time; return true }        // :66-69 静音补拍
```

`lowFlux`：`flux += max(0, spectrum[1 + i] / 255 - previousBins[i])`，最后 `return flux / count`（`beatDetector.mjs:30-35`），即**只统计上升的谱通量**。

**3. 片元着色器**（`mods/visualizer52hz/rippleFilter.mjs:136-149`，全屏一遍，GLSL ES 3.00）：

```glsl
vec2 screenUv = vTextureCoord * uInputSize.xy / max(uOutputFrame.zw, vec2(1.0));
vec2 cell     = screenUv * uScreen / uCell;
vec2 grainUv  = screenUv * uScreen / 260.0;
float grain   = valueNoise(grainUv) * 0.7 + valueNoise(grainUv * 2.3 + 7.1) * 0.3 - 0.5;   // :140
float nearest = 1e9;
float total   = rings(uField0, uWindow0, ...) + rings(uField1..) + rings(uField2..) + rings(uField3..); // :142-145
float alpha   = (1.0 - exp(-total * 1.6)) * uOpacity;                                      // :146
vec3  color   = mix(uColorNear, uColorFar, clamp(nearest / uFadeDistance * 1.6, 0.0, 1.0)); // :147
finalColor    = vec4(color * alpha, alpha);                                                // 预乘 alpha
```

单个 slot 的 `rings()`（`rippleFilter.mjs:105-134`）：

```text
if (window.y < window.x) return 0                        // 该 slot 没在发射
rawDistance = fieldAt(field, cell) * uCell               // 距离场单位=格，乘 uCell 换成 CSS px；<0 是"字形外留白"内部
if (rawDistance < 0.0) return 0
distancePx  = rawDistance + grain * min(rawDistance, 600.0) * 0.22   // :112 木纹式不均匀生长
if (distancePx >= uFadeDistance) return 0
age   = distancePx / uSpeed
birth = uTime - age                                       // :115 关键：年轮的"出生时刻"由距离反推
if (birth < uHistoryStart) return 0
inWindow = smoothstep(window.x - 0.02, window.x + 0.25, birth)
         * (1.0 - smoothstep(window.y - 0.25, window.y + 0.02, birth))   // :118-119
if (inWindow <= 0.0) return 0
energy     = stripAt(uHistory, birth)                     // 那时刻的响度
fromLinePx = stripAt(uBeats, birth) * uSpeed              // 那时刻离开最近节拍多少秒 → px
halfWidthPx = mix(0.5, 2.4, pow(energy, 1.5))             // :126 年轮半宽 0.5–2.4 px
line        = 1.0 - smoothstep(halfWidthPx, halfWidthPx + 1.2, fromLinePx)  // :127
band        = energy * energy * 0.05                      // :128 底色增长带
fade        = pow(1.0 - distancePx / uFadeDistance, 1.8)  // :130 按距离淡出
            * smoothstep(0.0, 24.0, rawDistance)          // :131 出字后 24 px 内浮现
nearest = min(nearest, distancePx)
return (line * (0.25 + 0.75 * energy) + band) * fade * inWindow
```

`fieldAt` 是双线性手写插值（`rippleFilter.mjs:70-81`，因为 `r32float` 不保证可过滤），`stripAt` 是环形历史条上的线性插值（`:83-90`），`valueNoise` 是标准 value noise：`hash(p) = fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453)`，`u = f*f*(3.0-2.0*f)`（`:92-102`）。

**4. 舞台几何**（`stage.mjs:270-297` `rebuildGeometry`）：

```text
width/height = host.clientWidth/Height（至少 1）
cell        = max(2, max(width, height) / TARGET_GRID)   // TARGET_GRID = 480（:31）
gridWidth   = ceil(width / cell);  gridHeight = ceil(height / cell)
uScreen = [width, height]; uCell = cell
4 个 slot 各自一张 r32float 距离场 buffer（createFieldSource，rippleFilter.mjs:163-166，初始填 1e6）
```

**5. 颜色/速度 uniform**（`stage.mjs:299-309` `applyLook`）：

```text
halfDiagonal   = hypot(width, height) / 2
uSpeed         = (halfDiagonal / 10) * settings.reach        // :304 速度 1 时 10 秒到屏幕边缘
uFadeDistance  = halfDiagonal                                // :305 到边缘即淡尽
uOpacity       = settings.opacity ?? 0.8
uColorNear     = toRgb(theme.accentColor, theme.isDaylight ? '#000' : '#fff')
uColorFar      = toRgb(theme.primaryColor, theme.isDaylight ? '#000' : '#fff')
```

**6. 文字层**（`mods/visualizer52hz/lyricText.mjs:104-133` `update(time, staticMode)`）：

```text
每个字形 holder 里两张 sprite：base（暗底，alpha = DIM_ALPHA 0.3）与 lit（发光字，初始 alpha 0）
appear  = staticMode ? 1 : fadeProgress(time, shownAt, shownAtWall)      // :107
container.alpha = appear
progress = min(1, max(0, (time - timing.start) / duration))              // :114
duration = min(LIGHT_MAX_SEC 0.45, max(LIGHT_MIN_SEC 0.12, timing.end - timing.start))  // :113
litSprite.alpha = easeOutCubic(progress)                                 // :116
swell = (0 < progress < 1) ? SWELL(0.12) * sin(PI * progress) : 0        // :117
holder.scale.set(glyph.scale * (1 + swell))                              // :118
```

`fadeProgress = min(1, max(0, (time - songStart)/LINE_FADE_SEC(0.45), (performance.now() - wallStart)/1000/LINE_FADE_SEC))`（`lyricText.mjs:22-26`）——**歌曲时钟与墙钟取较大者**，所以暂停时淡入淡出也能走完。旧行淡出同理（`:121-131`，`entry.container.alpha = min(alpha, 1 - progress)`）。

**7. 字形排版**（`mods/visualizer52hz/lineLayout.mjs:72-128` `layoutLine`）：

```text
size = min(width * 0.058, height * 0.1) * fontScale                     // :75
最多 6 次尝试（:77），每次 rows.length > MAX_ROWS(3) 就把 size *= 0.88   // :84-85
换行宽度 = width * 0.8（:83），行距 step = size * LINE_HEIGHT(1.34)（:89）
首行 top = height/2 - step*(rows.length-1)/2（:90）
逐字间距 gap = size * (本字或下一字是 CJK ? 0.06 : 0.02)（:101）
行首 cursor = width/2 - total/2 + between(-0.04, 0.04) * size（:105）
拉丁词整体偏移 word.dy ∈ [-0.1,0.1]、word.rotation ∈ [-0.05,0.05]、word.scale ∈ [0.94,1.06]（:112）
单字抖动（CJK jitter=1，拉丁 jitter=0.2）：
  x       += between(-0.035, 0.035) * size * jitter
  y       += (word.dy + between(-0.11, 0.11)) * jitter * size
  rotation = word.rotation + between(-0.075, 0.075) * jitter
  scale    = word.scale * between(1 - 0.07*jitter, 1 + 0.07*jitter)
宽字符正则 WIDE_CHAR = /[\u1100-\u11ff\u2e80-\u9fff\uac00-\ud7af\uf900-\ufaff\ufe30-\ufe4f\uff00-\uffef]/u（:15）
随机源 = createRandom(hashString(text))（:88），FNV-1a + mulberry32（random.mjs）
```

**8. 距离场**（`mods/visualizer52hz/lineLayout.mjs:169-190` `buildLineField`）：

```text
canvas = gridWidth × gridHeight，ctx.scale(1/cell, 1/cell)（在自己的坐标系里按 CSS px 画）
fillStyle/strokeStyle = '#fff'，lineWidth = cell * 1.2，lineJoin = 'round'
每个字形：save → translate(x,y) → rotate(rotation) → scale(scale) → fillText + strokeText → restore（:130-138）
alpha[i] = data[i*4+3]，field = computeDistanceField(alpha, gridWidth, gridHeight)   // 单位：格
gap = (size * RING_GAP(0.55)) / cell
field[i] -= gap            // :188 整体外扩 0.55 个字号，字形本体读成负值 → 不发射年轮
```

`computeDistanceField`（`mods/visualizer52hz/distanceField.mjs:40-64`）是 **Felzenszwalb & Huttenlocher 精确欧氏距离变换**：先把 `alpha >= 128` 置 0、其余置 `INF = 1e20`，对每一列做一次 1D 平方距离变换（`:11-34` 的 `transform1d`，抛物线下包络法），再对每一行做一次，最后 `sqrt`。复杂度 O(N)，注释称「~5 ms for a 480x270 grid」（`:6`）。

**9. 无歌词时的"髓心"**（`mods/visualizer52hz/pithShape.mjs`）：

```text
PITH_PERIOD_SEC = 11（stage.mjs:39）—— 每 11 秒换一个髓心
seed = (songSeed ^ imul(period + 1, 0x9e3779b1)) >>> 0      // stage.mjs:170
POINTS = 120（pithShape.mjs:10）
cx = width/2  + between(-0.14, 0.14) * width
cy = height/2 + between(-0.14, 0.14) * height
radius = minSide * between(0.035, 0.07)
stretch = between(0.75, 1.35);  tilt = between(0, PI)
谐波 k ∈ {2,3,4,5,7}，amplitude = between(0, 0.32) / sqrt(k)，phase = between(0, 2π)
r = max(0.35, 1 + Σ amplitude*sin(k*theta + phase)) * radius
x = cos(theta) * r * stretch;  y = sin(theta) * r;  再按 tilt 旋转（:35-40）
```

### 颜色规则

- **只用主题的两个颜色**，没有调色板数组：近处 `uColorNear = theme.accentColor`，远处 `uColorFar = theme.primaryColor`（`stage.mjs:307-308`）。主题色缺失时退回 `theme.isDaylight ? '#000' : '#fff'`。
- 每个像素的混合系数 = `clamp(nearest / uFadeDistance * 1.6, 0, 1)`（`rippleFilter.mjs:147`），`nearest` 是该像素到最近一圈年轮的距离（CSS px）——**离年轮越远越偏向 primaryColor**。
- `toRgb()` 用 `<canvas>` 的 `fillStyle` 解析任意 CSS 颜色到 0..1（`stage.mjs:44-55`），因此主题色可以是 `hsl()`/`rgba()`。
- 亮度：年轮亮度 `0.25 + 0.75 * energy`（`rippleFilter.mjs:133`），粗细 `mix(0.5, 2.4, pow(energy, 1.5))`（`:126`），另有 `energy² * 0.05` 的底带（`:128`）。
- 文字：暗底字形用 `theme.primaryColor`（`lyricText.mjs:54`）、整体 alpha 0.3；点亮字形同样 `theme.primaryColor` 填充 + `shadowColor = theme.accentColor`、`shadowBlur = size * 0.45` 的光晕（`lineLayout.mjs:144-161`）。

### 时间/节拍驱动

| 量 | 由什么驱动 |
| --- | --- |
| 年轮的半径/位置 | `age = distancePx / uSpeed`，`birth = uTime - age` —— **没有逐圈的状态**，位置只由"出生时刻"反推（`rippleFilter.mjs:114-115`）。因此暂停时 uTime 不动，年轮全部冻结；拖进度只会改变读到的历史 |
| 年轮是否出现 | 出生时刻必须落在该 slot 的发射窗口 `[uWindow0..3]` 内（`:118-119`），窗口在切行时改写（`stage.mjs:209-230`） |
| 年轮明暗/粗细 | 出生时刻的 `energy`（历史条） |
| 年轮**节奏** | 出生时刻离最近节拍的秒数 `stripAt(uBeats, birth)`（`stage.mjs:332-340` 写入），`line = 1 - smoothstep(halfWidth, halfWidth+1.2, fromLinePx)` |
| 全局速度 | `uSpeed = (屏幕半对角线 / 10) * reach`，与 `settings.reach` 线性 |
| 文字点亮 | 逐字时序 `charTimings.mjs`：有词级 timing 时按 `word.startTime + duration*i/len` 均分（`:17-22`），否则 `line.startTime + (line.endTime-line.startTime)*0.85 * i/visible`（`:27,35-37`），`span = max(0.2, (end-start)*0.85)` |
| 静态预览 | 无播放时钟时用合成记录：`historyData[i] = 0.2 + 0.45*(0.5+0.5*sin(i*0.13))*(0.5+0.5*sin(i*0.031))`，`beatData[i]` 按 `STATIC_BEAT_SEC = 0.72` 的节拍相位算（`stage.mjs:259-268`） |
| 拖进度 | `recordAudio` 检测 `|dt - wallDt| > SEEK_JUMP_SEC(0.5)` → `resetRecord(time)` 清空历史并让当前源从现在重新发射（`stage.mjs:234-256`） |

### GDI+ 落地难点

| 原文用法 | 位置 | GDI+ 等价方案 |
| --- | --- | --- |
| 全屏 GLSL 片段着色器（`#version 300 es`，`texelFetch` 读 4 张 `r32float` 距离场 + 2 条 1024×1 历史条） | `rippleFilter.mjs:20-150` | **不要逐像素搬**。GDI+ 没有着色器，480×270 网格逐像素跑 JS 级的每像素 4 次场插值在 60 fps 下不可行。可行路径：① 保留 CPU 端的距离场（`computeDistanceField` 是纯 CPU 算法，可直接照抄成 C#，见下）；② 把"画一圈年轮"改成**等距线（iso-contour）提取**：对距离场做 marching squares，取 `d ≈ target` 的那条等值线，用 `Graphics.DrawPath` 以 `halfWidthPx*2` 为笔宽描边，颜色 = `mix(near, far, clamp(target/uFadeDistance*1.6))`，alpha = `pow(1 - target/uFadeDistance, 1.8) * (0.25+0.75*energy)`。比逐像素正确且快，代价是圆角处笔宽不随法线变化 |
| `smoothstep(halfWidthPx, halfWidthPx + 1.2, fromLinePx)` 做软边 | `:127` | 等值线方案里"软边"变成笔宽的 alpha 阶梯：同一目标距离画 2–3 条，外宽内窄（`LockBits` 叠加或 `Graphics` 多次 `DrawPath` 带 alpha）。要线性软边就用 `PathGradientBrush` 沿垂直于笔迹的方向不好做，改用**预渲染的软边笔刷精灵**（见下一行） |
| `uHistory` / `uBeats` 两条 1024 格浮点历史 | `:122-124` | 直接搬：两个 `float[1024]` 环形缓冲 + 线性插值取样函数，纯 CPU，逐等值线取一次即可（每帧几十次取样，不是逐像素） |
| `shadowBlur = size * 0.45` 的文字光晕 | `lineLayout.mjs:155-158` | GDI+ 没有 shadowBlur。两条路：① 把字形画进 `Bitmap`，用 `LockBits` 做 3 次可分离盒式模糊（半径 ≈ `0.45*size`），再 `DrawImage` 叠加；② 预渲染一张**软边径向精灵**（256×256，alpha = `pow(1-r/R, 2)`），逐字 `DrawImage` 到字形中心并染色——作者本人就用"每字一张 canvas"的思路（`renderGlyphCanvas`），这正好是 GDI+ 的预渲染精灵 |
| 字形抖动/旋转/缩放（`ctx.rotate` + `ctx.scale` 后 `fillText`） | `lineLayout.mjs:130-138` | `Graphics.TranslateTransform` + `RotateTransform` + `ScaleTransform` + `DrawString`，一一对应 |
| `ctx.scale(1/cell, 1/cell)` 后按 CSS px 画字形再 `getImageData` 下采样得到掩膜 | `lineLayout.mjs:169-190` | 建一张 `gridWidth × gridHeight` 的 32bpp ARGB `Bitmap`，`Graphics.FromImage`，`g.ScaleTransform(1f/cell, 1f/cell)`，`DrawString` + `DrawPath`/`GraphicsPath.AddString` 描边（`Pen.Width = cell*1.2`），`LockBits` 取 alpha 通道 → 交给距离场算法 |
| 精确欧氏距离变换（Felzenszwalb 两次 1D 抛物线下包络） | `distanceField.mjs:11-34` | **可 1:1 移植**：`float[] f, d; int[] v; float[] z`；每列/每行调用一次。这是本模式最值得抄的部分（`fsqrt` 只在最后一步） |
| `format: 'r32float'` 纹理（浮点距离场） | `rippleFilter.mjs:152-160` | 无需浮点纹理：等值线方案只需要 CPU 侧的 `float[]` 场；若坚持栅格化，用 `Format16bppGrayScale`（GDI+ 支持有限）或直接 `float[]` + 自绘 |
| 预乘 alpha 输出 `vec4(color*alpha, alpha)` | `:148` | GDI+ 是 straight alpha。混合时用 `CompositingMode.SourceOver` 并自行乘好 `alpha`，不要用 `SourceCopy` |
| `#version 300 es` + `preferredFragmentPrecision = 'highp'` | `:29`、`rippleFilter.mjs:20` | 无关；但**提醒**：作者明确说 mediump 在部分驱动上是真 fp16，会把时间算歪（`stage.mjs:27-29`）——这是 GPU 侧的坑，CPU 移植天然没有 |

> **一句话结论**：52Hz 的"年轮"在数学上只依赖三样东西——距离场、两条历史条、等值线。前两样 CPU 可直接搬，第三样把"着色器逐像素判定"换成"marching squares 提等值线 + 描边"，GDI+ 可完整还原观感（线条略硬，边缘软度用多笔宽模拟）。


---

# 第六部分 通用基础设施

本节把所有模式共用的东西集中写一遍，C#/GDI+ 侧应当**先把这一节实现成基础设施，再写各模式**——17 个内建模式里有 10 个是 DOM 文字模式，它们的差异只在排版与动效参数，底层全是同一套"文字三态 + 双层发光 + 指数平滑"。

### 1. mod 接口约定（供参考，C# 侧不必实现 mod 系统）

**`mod.json` 字段**（`mods/visualizer52hz/mod.json:1-13`，`mods/sample-aurora-visualizer/mod.json` 同构）：

```json
{
  "folium": 1,                        // 协议版本，必须
  "id": "visualizer52hz",
  "name": "52Hz",
  "version": "…",
  "author": "…",
  "description": "中文描述",
  "client": "client.mjs",             // 浏览器端入口
  "preview": "preview.jpg",
  "experimental": ["ponder.targets"]  // 可选：启用的实验能力
}
```

其余可选字段由运行时类型给出（`src/mods/types.ts:65-104` 的 `ModRuntimeInfo`，注释 `:88-93`）：`main`（是否有 Node 侧主进程）、`permissions`、`embedOrigins`、`folia`（要求的最低 Folium 版本）、`dependencies`。状态枚举：`ModStatus = 'loaded' | 'disabled' | 'error' | 'dependency-failed' | 'skipped'`（`types.ts:14`）；签名状态 `ModSignatureStatus = 'verified' | 'beta' | 'unsigned' | 'invalid'`（`types.ts:45`）；多语言标签 `ModLabelMap` 支持 zh-CN / zh-TW / en / in / vi（`types.ts:28-35`）。

**`client.mjs` 导出**（`mods/visualizer52hz/client.mjs:69-80`）：

```js
export default function activate(folium) {
  folium.registries.visualizers.register({
    id: 'rings',                       // 宿主会拼成 mod:<modId>:rings
    label: { 'zh-CN': '52Hz', … },
    order: 430,
    mount(container, ctx) { … return dispose; },   // 必须返回清理函数
    settings: { … }                    // 可选：主题面板
  });
  // 仅主界面上下文：
  if (folium.env.context === 'main') folium.experimental['ponder.targets'].register(…);
}
```

- **模式 id 前缀**：`mod:<modId>:<modeId>`（`src/components/visualizer/registry.tsx:80-83` 注释、`:85-93` `appendVisualizerEntry`）。
- **背景归属**：mod 模式自己画背景就给 `hostLayers.background = false`，否则宿主用主题渐变（`src/components/visualizer/README.md:94`，`src/mods/folium/registries/visualizers.tsx` 填充）。
- **发现/排序**：宿主用 `import.meta.glob('./*/entry.tsx', { eager: true })` 扫内建模式（`registry.tsx:15`），按 `order` 排序（`:36`），启动时 `assertBuiltinModeList` 自检（`:48`）。
- 内建模式清单的权威定义：`src/types/visualizerModes.ts:15-33` 的 `BUILTIN_VISUALIZER_MODES`（17 个）与 `:35-42` 的 `BUILTIN_VISUALIZER_BACKGROUND_MODES`（6 个），默认模式 `DEFAULT_VISUALIZER_MODE = 'classic'`（`:44`）。
- **`mount(container, ctx)` 的 `ctx`** 提供当前行/时间/主题/音频等运行时数据；返回的函数在卸载时被调用（52Hz 用它销毁 PixiJS 应用）。

### 2. 音频特征管线

**宿主给模式的特征**（`src/components/visualizer/definition.ts` 的 `VisualizerSharedProps`，`README.md:110-112`）：

| 特征 | 类型/范围 | 说明 |
| --- | --- | --- |
| `audioPower` | `MotionValue<number>`，**0..255** | 总能量。绝大多数模式自己 `/255` 归一化：`cadenza/VisualizerCadenza.tsx:295`、`diorama/DioramaScene.tsx:434-435`、`claddagh/CladdaghRingLine.tsx:147-153`（`normalizePower`：值 > 1.0 即按 0..255 解释） |
| `audioBands.bass / lowMid / mid / vocal / treble` | 同上 **0..255** | 五段频段。`diorama/DioramaParticleField.tsx:276-278` 直接 `/255`；`lumiere/lumiereAudio.ts:75-76` 读 bass/treble；`nebbia/VisualizerNebbia.tsx:75` 读 vocal |
| `rawSpectrum` | `Uint8Array`（0..255，原生 FFT bin） | 只有少数模式用（`monet/AudioOverlay.tsx`，`MIN_RAW_SPECTRUM_BIN = 6` 跳过 DC/极低频） |
| `currentTime` | `MotionValue<number>`，歌曲秒 | 所有动画的唯一时间源 |

**beatFx 体系**（`src/services/beatFx/`，`README.md:114-132`）：

- 三档开关：`off | cached | on`。
- 效果 id 规则：`<模式>.<名字>`，例如 `nebbiaAquaBeat` 的三部件由 `beatEffectPartId(AQUA_BEAT, 'jelly' | 'weed' | 'spot')` 生成（`nebbia/createNebbiaRuntime.ts:30-32`）。
- 事件源：`source: 'beats' | 'drums' | 'stems'`。
- 每帧读取 API：`getBeatEffectStrength(...)`、`getBeatFxHeard(...)`（`tempera/createTemperaPixiRuntime.ts:27,594-595`）、`getBeatFxFiredCounts(...)`、`isBeatFxReady()`（`diorama/DioramaScene.tsx:42`）、`createSonnetBeatFxReader()`（`sonnet/createSonnetPixiRuntime.ts:132`）。
- 强度折算：`resolveBeatFxAccentGain = (0.35 + 0.65 × 强度) × 动感系数`（`README.md:114-132`）。

**C# 侧等价**：把音频分析做成 `AudioFeatures { float Power; float Bass, LowMid, Mid, Vocal, Treble; float[] Spectrum; double Time; }`，其中 `Power`/`Bass` 等保持 **0..255** 语义（与源码一致，便于逐个公式照抄），需要 0..1 时在调用点 `/255`。

### 3. 公共工具

**确定性随机**（每次换行结果固定，同一时间点必得同一值——这是所有 DOM 模式"不抖动"的基础）：

```js
// 形式 1：Math.sin 哈希（classic/partita/cadenza 通用）
frac(x) = x - floor(x)
rand(seed, i, offset) = frac(sin(seed + i + offset) * 10000)          // classic/Visualizer.tsx:204-207
// 形式 2：seededUnit（cappella 用于侧别翻转）
seededUnit('flip', line.startTime, lineIndex) < sideFlipChance         // cappella/cappellaMessages.ts:101-102
// 形式 3：mod 里的独立 PRNG
mods/visualizer52hz/random.mjs（859B，mulberry32 类实现）              // 见 parts/20-mod-52hz
```

C# 等价：`static float Frac(double x) => (float)(x - Math.Floor(x));`，`static float Rand(double seed, int i, double offset) => Frac(Math.Sin(seed + i + offset) * 10000);` —— **必须用 `double`**，`float` 会在 `sin` 大参数下失去精度导致与网页结果不同。

**缓动/平滑**（三种，别混用）：

| 工具 | 用法 | 出处 |
| --- | --- | --- |
| 指数平滑 | `value += (target - value) * (1 - exp(-k*dt))`，`k` 常用 **11 / 14 / 16** | `cadenza/VisualizerCadenza.tsx:362-385`；`fume/fumeCameraStep.ts:312,334` |
| 弹簧 | `v += (-k*(x-target) - c*v)*dt; x += v*dt`，`k=200, c=20`（词入场）；`k=142, c=28, m=0.82` / `k=150, c=30, m=0.78`（monet 轨道） | `glowWordVariants.ts:30-35`；`monet/monetLyricMotion.ts:5-6` |
| CSS 三次贝塞尔 | `cubic-bezier(0.25, 0.46, 0.45, 0.94)`（tilt 逐字入场）；`easeInOut`（呼吸浮动） | `tilt/VisualizerTilt.tsx:523`；`partita/VisualizerPartita.tsx:171` |

**距离场**（52Hz 的描边/光晕）：

- `mods/visualizer52hz/distanceField.mjs`（2207B）：把字形光栅成 alpha 后做**距离变换**，得到到字形边界的有符号距离，用于按距离染色描边与柔边。**C# 直接可移植**（两遍扫描的 8 邻域 chamfer 距离变换）。
- 完整实现要点与魔数见 `20-mod-52hz.md`。

**节拍检测**：

- mod 侧：`mods/visualizer52hz/beatDetector.mjs`（2800B）——时域能量 + 阈值/迟滞的简易 beat detector，可移植。
- 宿主侧：`src/services/beatFx/` 的完整体系（三档、效果 id、事件源）。**C# 侧建议**：只实现"低频能量 > 均值 × 系数 + 最短间隔"的简单检测，能驱动 90% 的观感；`beatFx` 的多源（drums/stems）依赖音源分离，可放弃。

### 4. 文字三态 + 双层发光（10 个 DOM 模式共用）

**三态判定**（`GlowWord.tsx:53-61`）：

```text
if (t >= word.startTime - wordLookahead && t <= activeEndTime) → active
else if (t > activeEndTime) → passed
else → waiting
wordLookahead = instant 0.03 / fast 0.08 / normal 0.15                // glowWordTiming.ts:31
activeEndTime = instant ? lineRenderEndTime
              : fast    ? min(lineRenderEndTime, max(word.endTime, word.startTime + 0.12))
              : word.endTime                                          // glowWordTiming.ts:35-45
```

**尺寸/动效三档**（`theme.animationIntensity` = calm/normal/chaotic）：

| | calm | normal | chaotic |
| --- | --- | --- | --- |
| active 缩放 | 1.07 | 1.12 | 1.18（cappella 配置） |
| `baseSpread`（classic） | 0 | 20 | 60 |
| `baseRotate`（classic） | 0 | 5 | 30 |
| passed alpha | 0.82 | 0.82 | 0.9 |
| 呼吸浮动（classic/partita） | 10px / 8.5s | 14px / 7s | 18px / 5.8s |

**双层发光**（`wordGlow.ts:50-63`）：

```text
inner/outer 半径 = instant [14,24] / fast [18,32] / normal [20,40] px
text-shadow: 0 0 {inner}px color, 0 0 {outer}px color
（DOM drop-shadow 版：半径 × DROP_SHADOW_RADIUS_SCALE(0.4)，内层 alpha DROP_SHADOW_INNER_ALPHA(0.7)）
逐字扫光：keyframes [0,1,0] / times [0,0.3,1] / duration = charDuration*6 / delay = charStart - wordStart
整词：keyframes [0,1,1] / times [0,0.9,1]
passed 淡出：instant 0.12 / fast 0.22 / normal 0.9 秒
```

**行容器过渡**（`glowWordTiming.ts:58-91`）：`normal` 进场 `opacity 0, scale 0.9, blur(10px)`、出场 `opacity 0, scale 1.1, blur(20px)`，0.3s。

### 5. GDI+ 通用实现清单（把上面的东西落到 .NET）

| 需求 | 推荐实现 | 备注 |
| --- | --- | --- |
| 文字光晕（任意半径） | 预渲染字形 → 取 alpha → 可分离盒式模糊 ×3（近似高斯）→ 按色染色 → `DrawImage` 叠底 | **唯一正确做法**；`GraphicsPath` 外发光会变成硬边 |
| 加色混合（`screen`/`add`） | `LockBits` 手写：`screen: 255-(255-a)(255-b)/255`，`add: min(255,a+b)` | `ImageAttributes` 只支持矩阵（相乘/相加），screen 必须手写 |
| 逐像素反色（tempera） | `ImageAttributes.SetColorMatrix` 用 `-1` 系数矩阵，或 `LockBits` `255-a` | 前者快很多 |
| 软边圆/粒子 | 预生成 32×32 软边圆 `Bitmap`，`DrawImage` 缩放 | 比 `FillEllipse` 快一个数量级 |
| 确定性随机 | `double` 版 `frac(sin(seed+i+offset)*10000)` | 别用 `float` |
| DPR | `dpr = devicePixelRatio × renderScale`，画布 = CSS 尺寸 × dpr，绘制前 `SetTransform(dpr,0,0,dpr,0,0)` | 对应 `resolveLyricPixelRatio`（`cadenza/VisualizerCadenza.tsx:266`） |
| 字体 | `resolveThemeFontStack` → `FontFamily`；字重 400/700 | `tilt` 用 300 + italic |
| 字素切分 | `StringInfo.GetTextElementEnumerator` 对应 `Intl.Segmenter` | CJK 下按"字"而非"词" |
| 行距 | 自己按 `fontSize × 1.45`（cappella）/ `1.22`(CJK)`/1.1`（cadenza）控制 | GDI+ 默认行距与 CSS 不同 |
| 时钟 | 用 `Stopwatch` 的 `dt` 做指数平滑，**不要**用帧计数 | 源码全部是 `dt` 驱动的 |

### 6. 还有哪些"源码未实现"

- `tempera/temperaCamera.ts`、`tempera/temperaMotionEasing.ts`、`nebbia/nebbiaSceneCommonGlsl.ts`、`nebbia/nebbiaSnow.ts`、`machi/engine/environment.ts`、`hanabi/credits.ts`：**在 GitHub 仓库里存在（tree 可见），但本次 HTTP 取码失败，文件缺失**——文中只按调用点写了接口级事实，未做逐行展开。
- `src/library/suites/`（bravais / grid / tui）是 **library 界面的 UI 套件**，不是可视化模式；用户提到的"内置视觉套件"实际在 `src/components/visualizer/`。
- beatFx 的 **效果实现**（每个 `<模式>.<名字>` 的具体运动曲线）分散在各模式目录里，未逐一展开；本文档只在对应模式章节标注了"用了 beatFx"与可追到的读取点。
