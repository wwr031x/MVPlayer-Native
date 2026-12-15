# Mineradio / Folia 可视化模式源码规格

> 调研对象：**Mineradio**（Electron 音乐播放器，three.js 视觉预设体系）与 **Folia**（沉浸式歌词播放器，React/Pixi/three 的「歌词样式」体系）两个开源项目的**全部可视化模式**，含源码位置、算法常数、颜色、运动公式、参数默认值与音频数据用法。
>
> 产物只此一份文档；未修改任何 `.cs`、未编译、未运行程序。

## 0. 调研的四个代码基与版本

| 代号 | 仓库 / 路径 | 分支与时间 | 说明 |
|---|---|---|---|
| **M-P** | `https://github.com/XxHuberrr/Mineradio-paused` | `main`，pushed 2026-11-09T07:02:59Z（11420★，GPL-3.0） | Mineradio v2.2.0 末版上游。已模块化拆分，**不存在** `viz.js`/`folia.js` 单文件 |
| **M-V** | `https://github.com/moli-lihuashi/Mineradio-Vision` | `main`，pushed 2026-11-14T06:20:44Z | 维护中 fork。比本地副本新；在 M-P 之上移植了 Folia 世界（`public/js/modules/12-folia/`）与 `public/folia-mods/`。**注意 `folia-mods/{hanabi,machi,nebbia}` 是 folium mod 格式**而非内建模式：`mod.json` 字段为 `folium:1 / folia:">=0.7.24 <0.8.0" / id / name / version / author / description / client:"client.mjs"`，加载后 order 为 460/470/480（与 F-L 内建模式的 26/27/29 不同，是 mod 清单的独立排序空间） |
| **F-L** | `https://github.com/chthollyphile/folia-major` | `main` | Folia 上游本体（TS + React + Pixi + three，Web/Electron）。**许可证 AGPL-3.0**（M-V mod 清单 `author` 字段原文「原实现，AGPL-3.0」，版本线 0.7.2x：`folia: ">=0.7.21 <0.8.0"` / `">=0.7.24 <0.8.0"`，hanabi 声明移植自 `Folia v0.7.25`）。模式权威定义在 `src/types/visualizerModes.ts` + `src/components/visualizer/*/entry.tsx` |
| **L-L** | `C:\Users\User\Downloads\deepseek\mineradio-lite\public\js\` | — | 本地 MVPlayer lite 重写副本（Node 静态服务，纯 ESM）：`viz.js` 803 行、`glviz.js` 838 行、`glviz2.js` 1057 行、`folia.js` 1127 行、`folia-gl.js` 1112 行、`folia-modes.js` 1146 行 |

**GitHub 可达性结论**：三个仓库全部 HTTP 200 可读。**M-V 与 F-L 都比本地副本新**（M-V 有 `12-folia` 27 个文件 + `folia-mods/{hanabi,machi,nebbia}`；F-L 有 17 个模式目录），但 L-L 的 `viz.js`、`glviz.js`、`glviz2.js` 三套引擎在三个上游仓库里**均不存在**，是 MVPlayer 自研。

**抓取通道实测（2026-11-14）**：`raw.githubusercontent.com` 大量 `Connection was reset` / 90 s 超时，不可靠；**`cdn.jsdelivr.net/gh/<owner>/<repo>@main/<path>` 稳定可用**（个别大文件返回 403，可换 `fastly.jsdelivr.net` 同一路径），本机无 git，只靠 `curl.exe` 下载、无 clone。**许可证提示**：M-P 是 **GPL-3.0**，F-L 是 **AGPL-3.0**——两者不同：AGPL 的网络服务条款会覆盖到把它并入后的整个可执行体。M-V 同时包含两方来源代码，其分发条件应按更严格的 AGPL-3.0 理解；本文档只做规格描述与常数摘录（用于按规格重写），不构成对 M-V 合规性的判断。

---

## 1. 模式总表（55 个）

统计口径：Mineradio 上游 13 个视觉预设 + Folia 上游 17 个歌词样式（二者交集为空，共 30 个）+ **Mineradio 的 3D 歌词舞台 15 个模式项**（5 显示模式 + 4 译文档位 + 6 动效风格，见 §4.14）+ 本地 lite 额外独有 10 个自研模式；`diorama`/`nebbia` 两个模式在 Folia 与本地 lite 中**同名同源**，只计一次。

> 13 个视觉预设改的是「粒子 shader」，15 个歌词舞台模式改的是「歌词怎么排、怎么进场」——两者在 M-P 面板里是两个独立层（`07-fx` 预设网格 vs `02-visual/08-lyrics-display-modes.js`），可以任意组合。

### 1.1 Mineradio（M-P `presetMeta`，`uPreset` 索引即模式号）

| # | 中文名 | 英文名 | 源码 | 归属 |
|---|---|---|---|---|
| 0 | emily专辑封面 | SILK | `public/js/modules/02-visual/00-pointer-cover-particles.js:506-525` | M-P 独有 |
| 1 | 滚筒 | TUNNEL | 同文件 `:527-553` | M-P 独有 |
| 2 | 星球 | ORBIT | 同文件 `:555-574` | M-P 独有 |
| 3 | 虚空 | VOID | 同文件 `:576-584` | M-P 独有 |
| 4 | 唱片 | VINYL RECORD | 同文件 `:586-647` | M-P 独有 |
| 5 | 星河 | WALLPAPER PULSE | 同文件 `:654-723`（`uPreset < 8.5`，预设 5–8 共用） | M-P 独有 |
| 6 | 安魂 | SKULL | `public/js/modules/02-visual/01-float-skull-backcover.js`（`SKULL_PRESET_INDEX = 6`，`:121`） | M-P 独有 |
| 7 | 音域回响 | Sonic-Topography（作者 Ajin） | `07-fx/00-preset-archive-data.js:10`；实现走 `window.MineradioSonicTopography`（`11-main-loop.js:585`） | M-P 独有 |
| 8 | 音域回响 | Sonic Workshop / Wallpaper Engine（作者 CmzYa） | `00-preset-archive-data.js:11`；实现走 `window.MineradioSonicWorkshop` + `public/vendor/sonic-workshop/`（`mineradio-bridge.html`、`project.json`、`bundle/index-Z-j1MQ-r.js`） | M-P 独有 |
| 9 | 月蚀圣环 | ECLIPSE HALO | `00-pointer-cover-particles.js:728-753` | M-P 独有（`premiumVisual`） |
| 10 | 雨幕霓虹 | NEON DRIZZLE | 同文件 `:758-784` | M-P 独有（`premiumVisual`） |
| 11 | 折光蝶群 | PRISM FLOCK | 同文件 `:789-818` | M-P 独有（`premiumVisual`） |
| 12 | 深海绽放 | ABYSSAL BLOOM | 同文件 `:823-848` | M-P 独有（`premiumVisual`） |

预设展示顺序 `presetDisplayOrder = [0, 9, 10, 11, 12, 6, 7, 8, 5, 4, 2, 1, 3]`（`07-fx/00-preset-archive-data.js:32`）。

### 1.2 Folia（F-L `src/components/visualizer/<mode>/entry.tsx`，order 即面板排序）

| order | 中文名 | 英文 id | entry.tsx 位置 | `labelFallback` | 归属 |
|---|---|---|---|---|---|
| 10 | 商籁 | `sonnet` | `sonnet/entry.tsx:24-27` | `'商籁'` | F-L 独有 |
| 20 | 凝彩 | `tempera` | `tempera/entry.tsx:21-24` | `'Tempera'` | F-L 独有 |
| 25 | 绘光 | `lumiere` | `lumiere/entry.tsx:14-17` | `'绘光'` | F-L 独有 |
| 26 | 花火 | `hanabi` | `hanabi/entry.tsx:17-20` | `'花火'` | F-L 独有（M-V 有 `public/folia-mods/hanabi/` 移植） |
| 27 | 町景 | `machi` | `machi/entry.tsx:44-47` | `'町景'` | F-L 独有（M-V 有 `public/folia-mods/machi/` 移植） |
| 29 | 雾笺 | `nebbia` | `nebbia/entry.tsx:36-39` | `'雾笺'` | **共有**（F-L + M-V + L-L） |
| 30 | 流光 | `classic` | `classic/entry.tsx:13-16` | `'Luminous'` | F-L 独有 |
| 40 | 心象 | `cadenza` | `cadenza/entry.tsx:26-29` | `'Mindscape'` | F-L 独有 |
| 50 | 云阶 | `partita` | `partita/entry.tsx:13-16` | `'云阶'` | F-L 独有 |
| 60 | 浮名 | `fume` | `fume/entry.tsx:20-23` | `'Fume'` | F-L 独有 |
| 70 | 倾诉 | `tilt` | `tilt/entry.tsx:20-23` | `'Tilt'` | F-L 独有 |
| 80 | 回环 | `claddagh` | `claddagh/entry.tsx:13-16` | `'Claddagh'` | F-L 独有 |
| 90 | 莫奈 | `monet` | `monet/entry.tsx:20-23` | `'Monet'` | F-L 独有 |
| 100 | 时计 | `pendolo` | `pendolo/entry.tsx:21-24` | `'Pendolo'` | F-L 独有 |
| 110 | 群唱 | `cappella` | `cappella/entry.tsx:22-25` | `'Cappella'` | F-L 独有 |
| 120 | 镜台 | `diorama` | `diorama/entry.tsx:15-18` | `'镜台'` | **共有**（F-L + M-V + L-L） |
| 130 | 静止 | `still` | `still/entry.tsx:9-12` | `'Still'` | F-L 独有 |

中文名权威来源：`src/i18n/locales/zh-CN.ts:1191-1207`（`"visualizerStill": "静止"` … `"visualizerMachi": "町景"`）。注册表用 `import.meta.glob('./*/entry.tsx', { eager: true })` 自动发现（`registry.tsx:15`），并在启动时 `assertBuiltinModeList('VisualizerRegistry', …)` 校验清单完整性（`registry.tsx:48`）。

### 1.3 Folia 背景（6 种，不是「模式」但同属可视化面板）

| order | 中文名 | id | 注册处 |
|---|---|---|---|
| 10 | 通用 | `common` | `01-folia-mode-registry.js` 注释 / `src/components/visualizer/backgrounds/registry.tsx` |
| 20 | 莫奈 | `monet` | 同上 |
| 30 | 漫游 | `nomand` | 同上 |
| 35 | 隐现 | `latent` | 同上 |
| 40 | 嵌入 | `url` | 同上 |
| 50 | 空 | `sora` | 同上 |
| — | 无背景 | `none` | M-V 额外 `registerFoliaBackground('none', {name:'无背景', desc:'纯色暗场', order:0})` |

这 6 种背景是独立的 `bgMode` 维度（`src/types.ts:1119`），**不计入 55 个模式**；它们的逐条实现规格（数量、公式、配色、与音频的关系）见 **§3.16**。

### 1.4 本地 lite（L-L）自研模式

| 中文名 | id | 引擎 | 源码 |
|---|---|---|---|
| 唱片 | `disc` | Canvas2D | `public/js/viz.js:6` PRESETS |
| 封面粒子 | `cover` | Canvas2D / WebGL2 / WebGL2-v2 | `viz.js:6`、`glviz.js:6`、`glviz2.js:7` |
| 音域回响 | `bars` | Canvas2D / WebGL2 / WebGL2-v2 | 同上 |
| 隧道 | `tunnel` | Canvas2D | `viz.js:6` |
| 星河 | `nebula` | Canvas2D | `viz.js:6` |
| 星球 | `orb` | Canvas2D | `viz.js:6` |
| 虚空 | `void` | Canvas2D | `viz.js:6` |
| 歌词运镜 | `lyrics` | WebGL2 | `glviz.js:6`（3D 歌词） |
| 镜台 | `diorama` | Canvas2D + WebGL | `folia-modes.js:152`、`folia-gl.js` |
| 雾笺 | `nebbia` | Canvas2D + WebGL | `folia-modes.js:349`、`folia-gl.js:1136` |
| 霓虹字卡 | `flash` | Canvas2D | `folia-modes.js:674` |
| 流影 | `liquid` | Canvas2D | `folia-modes.js:903` |

模式注册 API（本地）：`folia-modes.js:1127 const REGISTRY = {...}`、`:1134 export function createFoliaMode(name, stage)`、`:1145 FOLIA_MODE_NAMES`、`:1146 FOLIA_MODE_LABELS = { diorama:'镜台', nebbia:'雾笺', flash:'霓虹字卡', liquid:'流影' }`；`folia-gl.js:1136 export const FOLIA_GL_MODES = ['diorama','nebbia']`。

### 1.5 Mineradio 的 3D 歌词舞台（15 个，与 13 预设正交）

源码 `public/js/modules/02-visual/08-lyrics-display-modes.js`（171 行），完整规格见 **§4.14**。

**显示模式（5）**：`single` 单行 / `dual` 双行 / `triple` 三行 / `cinema` 影院（5 行）/ `custom` 自定义（1–10 行）——`:2`、`:19-26`。

**译文档位（4）**：`off` 关闭 / `current` 仅当前 / `dual` 双语 / `multi` 多行——`:3`、`:55-72`。

**动效风格（6）**：`glass` 玻璃（基准）/ `smooth` 平滑 / `float` 浮动（默认）/ `quick` 迅捷 / `shine` 流光 / `glitch` 故障——`:4`、`:131-171`。

**附加粒子层**：星河歌词（`lyricGlowParticles`）420 点、5 条泳道，源码 `02-visual/03-lyrics-star-river.js`，见 §4.14-D。

---

## 2. 共有模式（Folia 与本地 lite 同源）

### 2.1 镜台 Diorama（`diorama`）

**三个实现**：F-L（TS，three.js，`diorama/`，含 `dioramaMoteField.ts`、`dioramaBeatRipples.ts`、`dioramaShaderWarmup.ts`）／M-V（JS，`12-folia/0f-folia-mode-diorama.js` 167411 B）／L-L（Canvas2D 自绘 `folia-modes.js:152-347` + WebGL 版 `folia-gl.js`）。

F-L 定位注释（`diorama/entry.tsx:21`）：`// 镜台：不同景深上的方块`。F-L 参数（`src/types.ts:1082-1103` `DEFAULT_DIORAMA_TUNING`）——

```ts
render: { scale: 'global', antialias: 'global' },
cameraSpeed: 1,
motionAmount: 1,
audioReactivity: 1,
geometryVisibility: DEFAULT_DIORAMA_GEOMETRY_VISIBILITY,
particleDensity: 576,          // 与本地副本 n=576 完全一致，证明 L-L 由 F-L 移植
particleScale: 1,
particleGlowEnabled: true,
particleGlowIntensity: 0.65,
showParticles: true,
backgroundParticleCircumference: 28,
backgroundParticleRadial: 2,
glowEnabled: true, glowIntensity: 1,
soulEnabled: true, soulIntensity: 1, soulActiveEnabled: false,
gradientEnabled: false, gradientIntensity: 1,
keywordColoringEnabled: true,
```

F-L 参数范围钳制（`diorama/tuning.ts:15-56` `resolveStoredDioramaTuning`）：`cameraSpeed ∈ [0.55, 1.85]`、`motionAmount ∈ [0.4, 1.6]`、`audioReactivity ∈ [0, 1.5]`、`glowIntensity ∈ [0.1, 1.5]`；`geometryVisibility` 子项 `{enabled, mode, strands, blobs, ribbons, rings}`。

F-L 智能动感：`beatEffects` 读 `beat_this` 的拍点生成粒子涟漪与呼吸（`diorama/dioramaBeatRipples.ts`，见 `diorama/entry.tsx:34`）。

**L-L 完整算法**（`mineradio-lite/public/js/folia-modes.js:152-347`，全部为 3D 透视投影 + 画布仿射贴字）：

- 参数（构造函数 `:156`）：`fogNear=12`、`fogFar=30`、`step=8`、`heroDist=5.2`；`lineZ(i) = -(i - activeLineIndex()) * this.step`。
- 投影（`:221-240`）FOV 58°：
  ```js
  depth = -rz + heroDist; if (depth < 0.8) return null;
  const f = (H * 0.9) / Math.tan((58 * Math.PI) / 180 / 2);
  // 返回 {x: W/2 + rx/depth*f, y: H/2 - ry/depth*f, s: f/depth, depth}
  ```
- 相机（`:244-253`）：
  ```js
  sway = Math.sin(this.time * 0.21);  lift = Math.sin(this.time * 0.17 + 1.1);
  tgtYaw = sway*0.5;  tgtPitch = lift*0.32;  k = 1 - Math.exp(-dt * 2.2);
  ```
- 背景三段渐变（`:256-259`）：`#04070f` → `#070c18` → `#02040a`。
- 粒子云（`:264-272`）：**n = 576**，
  ```js
  x:(hash1(i*2.3)-0.5)*26, y:(hash1(i*5.1)-0.5)*14, z:-hash1(i*9.7)*120, r:0.6+hash1(i*4.4)*1.8
  let z = d.z + ((this.time * 2.4) % 120); if (z > 4) z -= 120;   // 每帧推进 2.4 单位
  ```
  粒子 alpha `clamp(1 - p.depth/60,0,1)*0.5`，半径 `d.r * clamp(p.s * 0.02, 0.4, 2.4)`，`globalCompositeOperation='lighter'`，颜色 `this.accent`（默认 `#7fd8ff`）。
- 歌词牌（`:289-338`）：`ahead=3` 张在前、`behind=2` 张在后；
  ```js
  offY = rel <= 0 ? rel*0.9 : rel*1.95;   offX = rel===0 ? 0 : Math.sin(i*1.9)*1.25;
  ```
  alpha 三段：`depth<2.0 → clamp((depth-0.9)/1.1,0,1)*0.9`；`depth>32 → clamp(1-(depth-32)/8,0,1)*0.32`；否则 `clamp(1-(depth-4)/30,0.18,1)`；离焦行再乘 `i<ai → 0.34`、`i>ai → (i-ai===1 ? 0.5 : 0.24)`。
  字面用离屏 canvas 缓存 `rasterFor(line)`（字号 `clamp(this.H*0.13,26,74)`、`700 ${size}px`、宽上限 1400、缓存上限 26 张、白色字 + `shadowColor: rgba(accent,0.9)`、`shadowBlur: size*0.5`），再三点仿射：
  ```js
  ctx.setTransform((trp.x-tl.x)/ras.w, (trp.y-tl.y)/ras.w,
                   (bl.x-tl.x)/ras.h, (bl.y-tl.y)/ras.h, tl.x, tl.y);
  ```
  当前行 `ctx.filter='drop-shadow(0 0 18px '+rgba(accent,0.55)+')'`；世界宽 `worldW = Math.min(6.4, (W*(isActive?0.82:0.62))/perUnitPx)`。
- 结尾雾（`:340-347`）：`rgba(4,7,15,0)` → `rgba(4,7,15,0.85)`，覆盖 `H*0.35 → H`。

### 2.2 雾笺 Nebbia（`nebbia`）

**三个实现**：F-L（TS，WebGL，`nebbia/`，含 `nebbiaShaderWarmup.ts`、`nebbiaBehind.ts`、`nebbiaDrumBumps.ts`、`nebbiaAquarium.ts`、`neb/nebbiaConstants.mjs`）／M-V（JS，`12-folia/0c-folia-mode-fume.js` 等）／L-L（Canvas2D `folia-modes.js:349-672`）。

F-L 定位（`nebbia/entry.tsx:13`）：*"writing lyrics with a fingertip on the fogged-up window of a bus on a rainy night"*；画面自绘雨夜车窗，6 组常用搭配（`:18` 注释），窗外可共用背景（`:55`）。
F-L 智能动感（`nebbia/entry.tsx:59-67`）：
- **疏雨轻车**（`source: 'stems'`）：`rain` 雨点跟随人声 stem（`analysis/vocalEnvelope.ts`）——小雨滴随人声出现、大雨滴随底鼓；`bump` 颠簸随底鼓（`nebbiaDrumBumps.ts`）而不是随机。
- **舞潮踏拍**（`beat_this`）：水母脉动、海草摆动（`nebbiaAquarium.ts`），只在选了水族箱背景且非透明页时生效。

**L-L 完整算法**（`folia-modes.js:349-672`）：

- 街景（`:395 drawStreetInto`）：底色渐变 `#050a14` → `#0a1220` → `#04070e`；楼群 `bw=(0.05+hash1(i*2.9)*0.09)*w`、`bh=(0.22+hash1(i*6.1)*0.4)*h`，填充 `#070c17`；
  ```js
  if (hash1(i*17 + r*5 + c*2) < 0.72) continue;          // 窗格亮灯比例 28%
  ctx.fillStyle = hash1(i+r+c) > 0.5 ? 'rgba(255,190,120,0.85)' : 'rgba(120,190,255,0.7)';
  ```
  7 个街灯光团 `rgba(255,170,90,0.5)` / `rgba(110,190,255,0.45)`；霓虹色板
  ```js
  const NEON = ['255,86,160', '96,220,255', '255,196,110', '160,255,200'];  // 13 块店面
  ```
  店面 `rgba(${col},0.85)` + 径向光晕 0.42。
- 雾（`:456`）：`ctx.filter = \`blur(${clamp(W*0.012,6,22).toFixed(1)}px)\``；`fogA = 0.16 + this.pulse * 0.1`，渐变 `#8fb7e8`(@fogA*0.6) → `#33507a`(@fogA)。
- 擦写遮罩（`:467-527`，半分辨率 `m.width = W*dpr`）：字号 `clamp(H*0.14,30,96)`，超屏宽 88% 自动缩 `size = Math.max(20, Math.floor((size * W * 0.88) / total))`；逐字进度
  ```js
  per = line.duration / chars.length;
  p = clamp((this.time - t0)/Math.max(0.08, per*0.9), 0, 1);
  const rows = 4;  const swept = p * rows;                 // 4 条横带扫过
  bx = r % 2 === 0 ? x - 2 : x + widths[i] - bw + 2;       // 交替方向擦除
  ```
  完成后整字矩形 `mg.rect(x-4, y-size*1.1, widths[i]+8, size*2.2)`；`mg.filter='blur(size*0.008 px)'`。
- 合成（`:533-570`）：临时层画清晰街景 `blur(clamp(W*0.0035,2,7))` + 冷白雾光 `rgba(150,200,255,0.10)` → `rgba(90,150,220,0.18)`，`destination-in` 乘遮罩后主画布 `globalCompositeOperation='lighter'`、`globalAlpha=0.9` 叠加；再补 `globalAlpha=0.18`、`blur(W*0.006)` 的边缘雾光。
- 水珠（`:578`）：**n = Math.round((W*H)/9000)**（1080p ≈ 230 颗），8% 是大珠
  ```js
  r = 4 + hash1(i*5.1)*5;                        // 大珠
  r = 0.8 + hash1(i*7.3)**2*2.2;                 // 小珠
  sh = Math.sin(t*1.7)*0.6 + Math.sin(t*0.63+1.1)*0.9;
  ```
  径向渐变 `rgba(235,246,255,0.55)` → `rgba(170,200,235,0.22)` → `rgba(20,32,52,0.16)`。
- 雨（`:624`）：每 0.02s 生成一次，**上限 260 颗**，位置以擦写点为中心 `±W*0.6 / ±H*0.5`；`life -= dt*0.9`；描边 `rgba(200,225,255,0.9)`、`alpha=life*0.35`、半径 `r*(1+(1-life)*2)`。
- 聚光（`:656`）：`k = 1 - Math.exp(-dt*6)` 追随擦写点，半径 `Math.max(W,H)*0.34`，`rgba(accent,0.22)` → `rgba(secondary,0.1)` → 透明。

---

## 3. Folia 独有模式（15 个）

> F-L 统一契约：模式只读 `ctx`/props，不改状态。props 见 `src/components/visualizer/definition.ts:65-134`（`VisualizerSharedProps`：`currentTime`、`duration`、`currentLineIndex`、`lines`、`theme`、`audioPower`、`audioBands`、`showText`、`coverUrl`、`seed`、`visualizerTunings` …）；注册项字段见同文件 `:177-270`（`mode`/`order`/`labelKey`/`labelFallback`/`previewSeed`/`previewStartOffset`/`glyph`/`command`/`render`/`renderSettingsPanel`/`renderQuickControls`/`beatEffects`/`prewarm`）。
> **颜色约定**：F-L 的 17 个模式几乎不硬编码 hex，颜色一律取自 `theme.primaryColor` / `theme.secondaryColor` / `theme.wordColors` / `theme.lyricsIcons`（主题色板），这是与 Mineradio 硬编码色板的最本质差异。
>
> **M-V 侧注册核对（抓取 `12-folia` 模式文件后逐条比对，2026-11-14）**：M-V 每个模式文件末尾都用 `registerFoliaMode(id, { name, desc, order })` 注册，且注释里写明「名字/描述/排序一律取 Folia 的权威值……自己另起中文名会和 Folia 面板对不上」（`07-folia-mode-tilt.js:538-539`）。已实取 16 个模式（17 个中仅 `sonnet` 未取到——文件 254 KB 且 CDN 反复断连）的注册值，`name`/`order` 与本章完全一致，一手 `desc`（比 F-L 注释更口语、可直接用作规格摘要）如下：
>
> | id | name | order | desc（原文） |
> |---|---|---|---|
> | `lumiere` | 绘光 | 25 | 体积光穿过烟雾与浮尘，歌词像被光一点点照亮的刻字 |
> | `classic` | 流光 | 30 | 单行大字居中，逐字旋转点亮，整行随呼吸轻浮 |
> | `cadenza` | 心象 | 40 | 整句拆成单字散落画面，像脑海里浮起的碎片 |
> | `partita` | 云阶 | 50 | 歌词沿引导线逐块错落下行，像一级级云中阶梯 |
> | `fume` | 浮名 | 60 | 满屏歌词层层堆叠，镜头追着当前句推移，虚实之间浮沉 |
> | `tilt` | 倾诉 | 70 | 长句自动断行、随机斜体强调，像有人凑近低声说话 |
> | `claddagh` | 回环 | 80 | 歌词沿倾斜圆环轨道循环推进，大小对比拉开纵深 |
> | `pendolo` | 时计 | 100 | 封面嵌进钟表盘，歌词沿弧线随擒纵一格格推过 |
> | `cappella` | 群唱 | 110 | 歌词化成聊天气泡左右往返，配头像与表情，像一场对唱 |
> | `still` | 静止 | 130 | 歌词静止在画面中央，不做动画也不渲染背景，最省资源 |
>
>
> 其余 6 个（补齐）：
>
> | id | name | order | desc（原文） |
> |---|---|---|---|
> | `tempera` | 凝彩 | 20 | 成片的色块与细密网点缓缓重组，歌词压过颜色时翻出反色 |
> | `monet` | 莫奈 | 90 | 海报式版面：左侧歌词轨、右侧肖像、底部频谱 |
> | `diorama` | 镜台 | 120 | 点阵化的文字在 3D 空间里穿行，镜头跟着歌词运镜 |
> | `hanabi` | 花火 | 26（mod 460） | 日式歌词 PV：字块一块块弹进画面，烟花沿着词一路升空，镜头一场一场往上抬 |
> | `machi` | 町景 | 27（mod 470） | 三套夜色街区的实时 3D 场景：便利店、站台、九龙城寨。歌词是一块挂在街边的招牌，雨雪雾与地面湿反光都跟着歌走 |
> | `nebbia` | 雾笺 | 29（mod 480） | 雨夜的公交车上，手指在起雾的车窗上按笔顺一笔一笔写出歌词，写过的地方露出窗外夜景，水珠顺着笔画淌下 |
>
> `hanabi`/`machi`/`nebbia` 在 M-V 里**不是内建模式而是 folium mod**（`public/folia-mods/<id>/mod.json` + `client.mjs`），它们自己声明 `order: 460/470/480`；F-L 内建体系里同三个模式的 order 是 26/27/29（本章按后者叙述）。`sonnet`(10) 未取到实物注册行，其 `labelFallback` 仍以 F-L `entry.tsx` 为准。
>
> M-V 的默认值是 `mode: 'classic'`（流光）、`background: 'none'`、`intensity: 'normal'`（见 `00-folia-state.js:17-19`）。

### 3.0 M-V 移植源码里的核心算法（逐模式）

F-L 用 Tailwind + motion 声明式描述几何，M-V 的 `public/js/modules/12-folia/*.js` 把它们编译成 JS 常数 + 纯函数。下面是从移植源码逐文件提取的**可复现参数与原文公式**（行号均指 M-V 文件）。**Folia 全系不硬编码颜色**——颜色一律取 `theme.primaryColor / secondaryColor / accentColor / wordColors`，所以下文的「颜色」只标取色字段。

**classic 流光**（`05-folia-mode-classic.js`）
- 字号 `classicPixelFontSize`（`:58-64`）：`minPx = 2.25*fontScale*16`、`valPx = 6*fontScale*viewportWidth/100`、`maxPx = 4.5*fontScale*16` → `clamp(valPx, minPx, maxPx)`，即 **2.25rem–4.5rem、偏好 6vw**。
- 确定性随机（`:53-56`）：`function classicRandom(seed, offset) { var x = Math.sin(seed + offset) * 10000; return x - Math.floor(x); }`，`seed = line.startTime`。
- 分档常数（`:74-95`）：
```js
var justifyOptions = isCalm ? ['justify-center']
  : ['justify-start','justify-center','justify-end','justify-around','justify-between'];
var alignOptions = isCalm ? ['items-center'] : ['items-start','items-center','items-end'];
perspective: isChaotic ? 500 + (seed % 500) : 1000
var baseSpread = isChaotic ? 60 : (isCalm ? 0 : 20);
var baseRotate = isChaotic ? 30 : (isCalm ? 0 : 5);
```
- 每词（`:114-157`）：`x = (rnd(1)-0.5)*baseSpread*2`、`y = (rnd(2)-0.5)*baseSpread*2`、`scale = isChaotic ? 0.8+rnd(4)*0.6 : 1.1+rnd(4)*0.2`、`rotate = (rnd(3)-0.5)*baseRotate*2`、`passedRotate = (rnd(8)-0.5)*45`。
- 词距（`!useLegacyLayout`，`:136-145`）：`gap = 0.05*pxFontSize`、`halfOverflow = w*(s-1)/2`、`calculatedMargin = (halfOverflowI + halfOverflowNext + (xVal - x_next) + gap) * wordSpacing`、`minMargin = (isChaotic ? 0.08 : 0.12) * pxFontSize * wordSpacing`，取二者较大值。
- 呼吸浮动关键帧（`:164-193`）：
```js
var CLASSIC_FLOAT = { calm:{distance:10,duration:8.5}, normal:{distance:14,duration:7}, chaotic:{distance:18,duration:5.8} };
// y 关键帧 [0, -distance, 0, distance*0.45, 0] @ [0,0.25,0.5,0.75,1]，easeInOut
// scale 关键帧 [1, 1+0.01*multiplier, 1, 1-0.005*multiplier, 1]
// stage.style.transform = 'translate3d(0, ' + y + 'px, 0) scale(' + sc + ')'
```
- 插句（`fullText === '......'`）：`y = (rnd(2)-0.5)*15`、`scale 1.5`、`marginRight '3rem'`。
- 颜色：`baseColor = theme.primaryColor`、`activeColor = foliaResolveWordColor(word.text, theme.wordColors, theme.accentColor)`（`:227-228`）。

**cadenza 心象**（`09b-folia-mode-cadenza.js`）
- 关键帧辉光（`:108-113`）：`if (progress <= 0 || progress >= 1) return 0; if (progress < 0.3) return easeOutCubic(progress/0.3); return 1 - clamp((progress-0.3)/0.7,0,1);`
- 逐词包络（`:115-145`，三档 `instant`/`fast`/默认）：默认档 `duration = max(word.endTime-word.startTime, 0.1)`，进度 `<0.18` 用 easeOutCubic 升起、`<0.9` 保持 1、之后降到 0.9；词结束后 `0.9*Math.pow(1-clamp((time-endTime)/0.9,0,1), 2)`。fast 档把 0.18/0.9/0.9 换成 **0.14/0.82/0.14s**。
- 逐字辉光（`:148-160`）：`animationDuration = charDuration * 6`（动画时长 = 该字时长×6），结束后乘 `(1-fade)^2`。
- 正文混色 `cadenzaBodyMix`（`:163-172`）：0 = 主题主色（未唱）→ 1 = 该词高亮色，词后 fade（fast 0.12s / 默认 0.8s）。
- 常数（`:50-56`）：`ACTIVE_PULSE_FREQUENCY = 10`、`WORD_COLLISION_MARGIN = 6`（calm 4）、空行字号 `EMPTY_FONT_MIN 1.5rem / EMPTY_FONT_VW 3.5 / EMPTY_FONT_MAX 2.25rem`、绘制顺序 `['waiting','passed','active']`。

**partita 云阶**（`06-folia-mode-partita.js`）
- 行数（`:82-85`）：`baseRowHeight = 100`、`availableHeight = windowHeight * 0.65`、`targetRowCount = max(1, floor(availableHeight/100))`、`actualRowCount = min(layoutUnits.length, targetRowCount)`。
- 分块（`:98-114`）：`avg = remainingUnits/remainingChunks`；非末块 `chunkLength = max(1, min(ceil(avg*1.5), round(avg + (random()-0.5)*avg)))`，末块吃掉剩余。
- 每行错落（`:128-151`）：`rowBias = rowIndex - (actualRowCount-1)/2`、`isStaggeredLeft = rowIndex % 2 === 0`、`staggerMagnitude = staggerMin + random()*max(staggerMax-staggerMin,0)`、`staggerX = ±staggerMagnitude`、`y = isCalm ? 0 : rowBias*2.5`、`rotate = isChaotic ? ±3 : 0`、`scale = (isChaotic ? 1+min(graphemeCount*0.01,0.05) : 1) * (isCalm ? 1 : 0.8+random()*0.9)`、`marginBottom 0.4rem/0.6rem`、`passedRotate = ±(isChaotic?6:3)`、`perspective = isChaotic ? 720 : 1000`（`:157`）。
- 引导线三态颜色（`:161-165`）：active = 该行高亮色；passed `rgba(255,255,255,0.22)`；future `rgba(255,255,255,0.14)`。

**tilt 倾诉**（`07-folia-mode-tilt.js`）
- 断行数（`:70-78`）：
```js
var normalized = Math.log(charCount + LOG_OFFSET) / Math.log(CHAR_REF_LENGTH + LOG_OFFSET);
var jitter = foliaTiltRandom(seed, 1) * 0.6 + 0.7;      // 0.7~1.3
var score = normalized * jitter * splitProbability;      // splitProbability 默认 0.75
if (score < 0.45) return 1; if (score < 1.05) return 2; if (score < 1.7) return 3; return 4;
```
- 常数（`:45-51`）：`CHAR_REF_LENGTH = 20`、`LOG_OFFSET = 4`、`LINE_THRESHOLDS = [0.45, 1.05, 1.7]`、`RESPLIT_THRESHOLD = 1.6`、`SCALE_FLOOR_NORMAL = 0.55`、`SCALE_FLOOR_TILT = 0.5`、`REMPX = 16`。
- 可用宽度（`:80-83`）：`Math.max(320, innerWidth) * 0.85`。
- 随机哈希（`:65-68`）：`fract(sin(seed*1000 + offset)*10000)`；`tiltStyleProbability` 默认 0.35 决定副行是否斜体倾斜。
- 量宽（`:88-105`）：pretext 排版后取 `lines[0].width`；失败兜底 `text.length * pxSize * 0.6`；缓存上限 400 条。

**claddagh 回环**（`08-folia-mode-claddagh.js`）
- 时间→小数下标（`:218-254`）：行间线性插值 `i + (t - tStart)/(tEnd - tStart)`；末行之后外插 `lastIdx + progress*2.0`（renderEnd 已知）或 `lastIdx + min(overshootProgress, 1.8)`——注释原话「末尾之后允许外插（环继续转），否则长间奏时整环会卡住」。
- 角度插值（`:256-272`）：`angleA + (angleB-angleA)*fracPart`（在相邻行的 `nominalAngle` 之间）。
- 可读角归一化（`:294-300`）：
```js
function normalizeReadableAngle(degrees) {
  var normalized = degrees;
  while (normalized > 90) normalized -= 180;
  while (normalized < -90) normalized += 180;
  return normalized;
}
```
- 常数（`:39-53`）：`DEFAULT_FOCUS_SCALE_RATIO = 0.65`、`MAX_ARC_SPAN = 4.25`、`LETTER_SPACING_EM = 0.04`、`BASE_TRACKING_EM = 0.18`、`BACK_FOLLOW_RATIO = 0.28`、`BACK_ORBIT_FOLLOW_RATIO = 0.52`、`NEXT_LINE_ENTRY_LEAD_SECONDS = 0.34`；tuning 另有 `ellipseTiltDeg 45`、`radiusScale 1.0`。
- 播放重置保护（`:286-288`）：`centerLineIndex > 0 && currentTime <= 0.5 && currentTime < previousTime - 0.5` 时保持上一帧。

**fume 浮名**（`0c-folia-mode-fume.js`）
- 镜头漂浮（`:1476-1482`）：
```js
var screenFloatX = Math.sin(floatPhase * 0.74 + 0.8) * floatConfig.distance * 0.34;
var screenFloatY = (Math.sin(floatPhase) * floatConfig.distance
                  + Math.sin(floatPhase * 0.5 + 1.1) * floatConfig.distance * 0.30);
targetCameraScale * (1 + Math.sin(floatPhase + 0.9) * floatConfig.scaleAmplitude * overviewAttenuation)
```
- 块脉冲（`:1087`）：`foliaMix(0.18, 1, Math.pow(dropProgress, 0.78))`（词落位时）；`entryFocusBias = Math.pow(retargetBoost, 0.58)`（`:1463`）。
- 光栅层级（`:1610`）：`Math.pow(2, Math.ceil(Math.log2(max(scale,1e-3)) * FUME_LIVE_RASTER_LEVELS_PER_OCTAVE - 1e-9))`——按缩放选位图层级。
- 逐词揭示进度 `fumeResolveWordRevealProgress`（`:101`）、已印字素数 `fumeResolvePrintedGraphemeCount`（`:146`）、行截止 `fumeResolveLinePassCutoffTime`（`:134`）。

**monet 莫奈**（`0d-folia-mode-monet.js`）
- 字号度量（`:173-213`）：`monetClampFontPx(minRem, preferredVw, maxRem)`（min/max 用 rem×`ROOT_FONT_PX=16`，中间项按 vw）；`MONET_VIEWPORT_FALLBACK_PX = 1280`。
- 非当前行缩放（`:758`）：`monetClamp(inactiveScale * Math.pow(0.9, distance - 1), 0.68, 0.92)`。
- 频谱条（`:1227-1228`、`:1322-1323`、`:1357`）：
```js
// 每根条的相位微扰
var x = ... + Math.sin(index * Math.PI * 3.4 - Math.PI * 0.3) * 0.08
              + Math.sin(index * Math.PI * 9.2 + Math.PI * 0.2) * 0.035;
var wave = Math.sin(i * 0.24 + now * 0.004) * 0.08 + Math.sin(i * 0.68 + now * 0.0028) * 0.05;
var envelope = Math.sin(spectrumIndex * Math.PI);
var pulse = Math.sin(i * 0.45 + now * 0.006) * 0.5 + 0.5;
```
- 行数限制（`:96-99`）：当前行最多 **14** 行、非当前行 **2** 行、译文 **2** 行；最小量宽 `180 px`。
- 颜色：由封面取色派生（`MonetBackgroundSource: 'cover-derived'|'uploaded-global'`），`monetLuminance`（`:157`）用于对比度选择。

**pendolo 时计**（`0e-folia-mode-pendolo.js`）
- 圆盘排布（`:474-478`）：
```js
x: centerX + baseRadius * Math.cos(rawAngleRad),
y: centerY + baseRadius * Math.sin(rawAngleRad),
alpha: Math.max(0.12, Math.pow(Math.cos(rawAngleRad * 0.75), 2.5) * (1 - absDistance * 0.18))
```
- 圆形歌词的扇区（`:629-631`）：`x0 = innerR*cos(a0)`、`y0 = innerR*sin(a0)`、`x1 = outerR*cos(a1)`。
- 低频摆动（`:603`）：`bassOscillation = Math.sin(state.phase) * (0.15 + bass * 0.70 * profile.bassResponseMultiplier) * profile.*`。
- tuning（F-L `types.ts:642-661`）+ M-V `pendoloTuning()`（`:62`）；运动档 `pendoloResolveMotionProfile(intensity)`（`:133`）、副歌表现 `pendoloResolveChorusPresentation`（`:139`）、按角度淡出 `pendoloRotatingLineOpacity(baseAngleDeg, wheelRotation)`（`:227`）。

**cappella 群唱**（`09-folia-mode-cappella.js`）
- 常数（`:50-57`）：`SHORT_LINE_CHAR_LIMIT = 12`、`MAX_VISIBLE_MESSAGES = 20`、`AVATAR_GRID_SIZE = 3`、`LEFT_AVATAR_INDICES = [0,3,6,1,4]`、`RIGHT_AVATAR_INDEX = 8`、`PREHEAT_MIN_LEAD = 0.18`、`PREHEAT_MAX_LEAD = 1.1`。
- 强弱档 `cappellaIntensityConfig(intensity)`（`:161`）给出气泡间距/字号/动画幅度；说话人解析 `cappellaCreateAgentSenderResolver(lines, opts)`（`:258`）按行内 `[A]`/`[B]` 或奇偶分配左右；表情/头像为 3×3 图集（`AVATAR_GRID_SIZE`），稳定选取 `cappellaPickStableEmoImage`（`:129`）用种子哈希。
- 颜色：气泡 = `theme.backgroundColor` 派生，文字 = `theme.primaryColor`，强调 = `theme.accentColor`。

**diorama 镜台**（M-V `0f-folia-mode-diorama.js` + F-L `diorama/`）
- 常数（`:57-64`）：`DIORAMA_STEP_DISTANCE = 8`、`DIORAMA_MAX_YAW = 0.5`、`DIORAMA_MAX_PITCH = 0.32`、`DIORAMA_HERO_DISTANCE = 5.2`、`DIORAMA_CAMERA_LIFT = 0.5`、`DIORAMA_SAFE_FRAME_FRACTION = 0.92`、`DIORAMA_SWAY_AMP = 0.4`、`DIORAMA_LIFT_AMP = 0.4`——与本地 lite `folia-modes.js:156` 的 `step 8 / heroDist 5.2 / tgtYaw sway*0.5 / tgtPitch lift*0.32` 完全同源。
- 相机朝向（`:424-427`）：
```js
var yaw = DIORAMA_MAX_YAW * (Math.sin(i * 0.23 + base * 0.017) * 0.62 + Math.sin(i * 0.11 + base * 0.041) * 0.38);
var pitch = DIORAMA_MAX_PITCH * Math.sin(i * 0.17 + base * 0.029 + 0.7);
var dir = { x: Math.sin(yaw) * cp, y: Math.sin(pitch), z: -Math.cos(yaw) * cp };
```
- 颜色空间：`dioramaSrgbToLinear`（`:266-269`）`c <= 0.04045 ? c/12.92 : Math.pow((c+0.055)/1.055, 2.4)`、`dioramaLinearToSrgb`（`:271-274`）、对比度 `dioramaContrastRatio`（`:316`）用于前景/背景可读性。
- 点阵密度：F-L `DEFAULT_DIORAMA_TUNING.particleDensity = 576`（`src/types.ts:1082`）＝本地 lite 实测 `n = 576`。

**tempera 凝彩**（M-V `0h-folia-mode-tempera.js` 编排层 + `0i-folia-mode-tempera-stage.js`）
- 镜头平移（`:1253-1254`）：`travelX = Math.cos(flowAngle) * camera.travel`、`travelY = Math.sin(flowAngle) * camera.travel`。
- 竖直主轴（`:1332` 注释原文「竖直是凝彩的主轴：构图靠互相滑过来交接，竖直方向的流动才读成『穿过场景』而不是横向幻灯片」）；转场轴 `(Math.sin(previous) >= 0 ? 1 : -1) * Math.PI/2`（`:1339`）。
- 构图层：13 组 `tempera*Compositions`（Aperture/Band/Charm/Cinema/Corridor/Frame/Monogatari/Monolith/Poster/Signal/Sparse/Split/Terrain），按歌词行确定性选构图（`seedValue` 缺省 `'tempera'`，`:1502`）。
- 颜色：`colorMode: 'duo'`（默认）用 `theme.primaryColor` + `secondaryColor` 双色；`textInversion` 打开时歌词压过色块翻反色（`temperaDifferenceFilter`）。

**lumiere 绘光**（M-V `0k-folia-mode-lumiere-stage.js` + 10 个 `0j-folia-lumiere-*.js`）
- 常数（`:81-82`）：`INSTRUMENTAL_COMMIT_SECONDS = 2`（判定纯音乐）、`READY_GRACE_MS = 3000`（换歌宽限）。
- 11 种光位 rig：`astral / base / botany / caustic / lattice / motes / optics / prism / stage / wave / zenith`（F-L `lumiere/light/rigs/`），每 rig 给一组灯位与光锥参数；烟雾用 5 阶 fbm（`fogOctaves: 5`）。
- 歌切换决策 `lumiereDecideSongCommit`（`:131`）、主题指纹 `lumiereThemeKey`（`:170`）、段落哈希 `lumiereHashWordSegments`（`:110`）——决定「歌词像被光一点点照亮的刻字」的逐词点亮顺序。
- 颜色：光柱 = `theme.primaryColor`（可 `themeColorMix 0.3` 混入 `secondaryColor`），未照亮文字 `unlitOpacity 0.22`。

**hanabi 花火 / machi 町景**：M-V 里是 folium mod（`public/folia-mods/{hanabi,machi}/client.mjs`），算法在 mod 的 `hb/*.mjs` / `mc/*.mjs`；`mc/` 含 `createMachiRuntime`、`scenes/{konbini,kowloon,station}`、`engine/{camera,betaFx,lightCones,weather,snow,post}`。两者用 `registerFoliaMode` 兼容接口但 `order` 走 mod 清单（470/480），逐帧公式未全部提取（见 §8.4）。

**sonnet 商籁**：M-V 的 `0g-folia-mode-sonnet.js`（254 993 B）+ `0g-folia-sonnet-mg.js`（211 988 B）未取到（CDN 断连），算法以 F-L `sonnet/*` 的 TS 文件清单与 tuning 为准（见 3.1）。

### 3.1 商籁 `sonnet`（order 10，商籁 = 十四行诗）

- 定位（`sonnet/entry.tsx:15`）：*"the deterministic Japanese MG lyric-PV director"*；画面 = 海报式边框与角标（`:30`）。
- 规模：F-L 最大模式，**101 个源文件**、`0g-folia-mode-sonnet.js` 254 993 B + `0g-folia-sonnet-mg.js` 211 988 B（M-V 移植）。实现核心：`sonnet/createSonnetPixiRuntime.ts`、`sonnetProgram.ts`、`sonnetSceneBuilder.ts`、`sonnetShotFlowLayouts.ts`、`sonnetShotMg*.ts`（Architecture/Botanical/Celestial/Craft/Flora/Kinetic/Landscape/Marine/Music/Viewport 共 9 组镜头 MG 变体）、`sonnetPrintFilters.ts`、`sonnetLensFilter.ts`、`sonnetGlitchFilter.ts`、`sonnetOutroBlur.ts`。
- 参数（`src/types.ts:697-720` 起 `DEFAULT_SONNET_TUNING`）：`cameraIntensity: 1`、`typographyMotion: 1`、`mgDensity: 1`、`textureResolution`、`outerFrameMode: 'none'|'frame'|'full'`、后处理栈 `postProcessEnabled/postProcessGrain/postProcessContrast/postProcessRgbShift/postProcessHalftone/postProcessVignette/postProcessLensDistortion/postProcessLensDispersion`。
- 音频：`智能动感模式: beat_this' beats drive the camera, tear and glow (sonnetBeatFx.ts)`（`:43`）。
- 时间：绝对时间驱动（`sonnetSceneFrame.ts`），`showOnlyText`/`showGuide`/`showBackgroundMg`/`showFixedGeo`/`showGiantDecorativeText` 分开关闭各层。

### 3.2 凝彩 `tempera`（order 20）

- 定位（`tempera/entry.tsx:12`）：*"the deterministic block-composition lyric-PV director"*；画面 = 上下色块分割与分割线（`:27`）。
- 实现：`tempera/temperaSceneBuilder.ts`、`temperaBlocks.ts`、`temperaCompositions.ts` + `tempera/compositions/tempera*Compositions.ts`（Aperture/Band/Charm/Cinema/Corridor/Frame/Monogatari/Monolith/Poster/Signal/Sparse/Split/Terrain 共 13 组构图）、`temperaShotProfiles.ts`、`temperaPalette.ts`、`temperaDepth.ts`、`temperaHatch.ts`、`temperaCurves.ts`、`temperaImageLayer.ts`、`temperaSceneFilters.ts`、`temperaDifferenceFilter.ts`、`temperaInkFlash.ts`；M-V 版 69 719 B + 10 个 `0h-folia-tempera-*.js`。
- 参数默认值（`src/types.ts:864-890`）：
  ```ts
  render: { scale:'global', antialias:'global' }, cameraIntensity: 1, glyphMotion: 1,
  wholeLineLyrics: false, glyphSettleStretch: 0.5, depthOfField: 1, depthPan: 1, glyphDepth: 1,
  colorMode: 'duo', showBlocks: true, showDecor: true, showCornerMarks: true, textInversion: true,
  layerImages: [], layerImageDepth: 'back', layerImageFrequency: 0.6, enableTransitions: true,
  textureResolution: 1.5, postProcessEnabled: true, postProcessTextureCompression: false,
  postProcessGrain: 0.2, postProcessContrast: 0, postProcessRgbShift: 0,
  postProcessVignette: 0.85, postProcessLensDistortion: 0.3,
  ```
- 音频：`智能动感模式「墨染奥行」`——纸面上淡灰污渍 + 调色板强调色的墨点在拍点上扩散（`:41`）。

### 3.3 绘光 `lumiere`（order 25）

- 定位（`lumiere/entry.tsx:12`）：*"the stage-lighting lyric director: volumetric light, fog, line art and lyrics lit by the beams"*；画面 = 自顶而下的光柱照亮一行字（`:20`）。
- 实现：`lumiere/createLumierePixiRuntime.ts`、`lumiereProgram.ts`、`lumiereKernel.ts`、`lumiereSceneEntry.ts`、`lumiereSceneFrames.ts`、`lumiereSeamless.ts`、`light/{lightFieldShader,crossBurst,motes,rig,sprites,starfall}.ts`、`rigs/{astral,base,botany,caustic,lattice,motes,optics,prism,stage,wave,zenith}.ts`（**11 种光位**）、`lineart/{diagrams,iconPaths,lineArt,recipes,themeIcons}.ts`、`text/`（13 个排版文件）；M-V 移植 10 个 `0j-folia-lumiere-*.js` + `0k-folia-mode-lumiere-stage.js` 26 056 B。
- 参数默认值（`src/types.ts:957-982`）：
  ```ts
  lightIntensity: 1, audioResponse: 1, fogDensity: 1, darkField: 0.75, moteAmount: 1,
  bloom: 1, textBloom: 1, unlitOpacity: 0.22, windowNeighbors: 2, decay: 1, echo: 1,
  fogOctaves: 5, lineArt: true, frontBokeh: true, trails: true, hideTrails: false,
  seamlessTransitions: true, overlayFrame: true, textOnly: false, keywordColors: true,
  themeIcons: true, themeColorMix: 0.3, renderQuality: 'full',
  ```
- 音频：`audioResponse: 0..2`「随音乐变亮」，`0 = 不随音乐变」；画质档 `'full'|'balanced'|'low'`（`:892-895`：balanced/low 把光场与辉光降采样、烟雾倍频数封顶）。

### 3.4 花火 `hanabi`（order 26）

- 定位（`hanabi/entry.tsx:14`）：*"the Japanese lyric-PV director: lyrics pop in on bright colour blocks, fireworks and MG"*；画面 = 一道升空尾迹，顶上开一朵花（`:23`）。
- 实现：`hanabi/types.ts`（`HANABI_*` 常数）、`hanabi/tuning.ts`；M-V 移植在 `public/folia-mods/hanabi/`（`mod.json`、`client.mjs`、`hb/*.mjs` 含 graphics/shader）。
- 音频：`智能动感模式: beat_this' beat list schedules shells that burst on the beats, and the beat envelopes …`（`:35`）——烟花炮弹由拍点列表调度、在拍上炸开。

### 3.5 町景 `machi`（order 27）

- 定位（`machi/entry.tsx:20`）：*"an experimental three.js style: procedural miniature dioramas of a Japanese town"*；画面 = 一间小店，屋顶一块牌子，斜斜的雨（`:50`）。
- 实现：`machi/types.ts`、`machi/tuning.ts`；M-V 移植 `public/folia-mods/machi/`（`client.mjs` 15 186 B + `mc/`：`createMachiRuntime` 40 274 B、`scenes/{konbini,kowloon,station}`、`engine/{camera,betaFx,lightCones,weather,snow,post}`）——**便利店 / 九龙 / 车站**三个场景。
- 音频：`智能动感模式 (engine/beatFx.ts): the neon and the lights swell on the beats; each kick rings a ripple out over …`（`:66`）。

### 3.6 流光 `classic`（order 30）

- 定位（`classic/entry.tsx:19`）：`// 流光：单行居中歌词，逐字点亮`；`usesWordSegmentation: true`。
- 参数默认值（`src/types.ts:483-489`）：`enableWordRotation: true`、`breathingFloatMultiplier: 1`、`useLegacyLayout: false`、`wordSpacing: 0.7`、`avoidOverlap: false`。
- 快捷控件：`QuickControlToggle` 开关 `enableWordRotation`（`entry.tsx:34-42`）。

### 3.7 心象 `cadenza`（order 40）

- 定位（`cadenza/entry.tsx:32`）：`// 心象：字符散落成云，焦点字被光圈套住`。
- 参数默认值（`src/types.ts:501-508`）：`render: {scale:'global', antialias:'global'}`、`fontScale: 1.12`、`widthRatio: 0.72`、`motionAmount: 1`、`glowIntensity: 1`、`beamIntensity: 0`。
- 注意 i18n 键拼写为 `visualizerCadenze`（`zh-CN.ts:1193`），tuning 存储兼容旧键 `olderKeys: ['cadenze_tuning']`（`cadenza/tuning.ts:30`）。

### 3.8 云阶 `partita`（order 50）

- 定位（`partita/entry.tsx:19`）：`// 云阶：逐行向右下错落的阶梯`。
- 参数默认值（`src/types.ts:519-525`）：`showGuideLines: true`、`useSemanticLayout: true`、`staggerMin: 20`、`staggerMax: 100`、`avoidOverlap: false`。
- 音频：`src/components/visualizer/paragraphStructure.ts` 提供语义分段（`useSemanticLayout`）。

### 3.9 浮名 `fume`（order 60）

- 定位（`fume/entry.tsx:26`）：`// 浮名：主歌词超出画面边界，背后叠着淡化的上下文`。
- 参数默认值（`src/types.ts:540-550`）：`hidePrintSymbols: false`、`disableGeometricBackground: true`、`backgroundObjectOpacity: 0.5`、`textHoldRatio: 1`、`cameraTrackingMode: 'smooth'|'stepped'`、`cameraSpeed: 1`、`glowIntensity: 1`、`heroScale: 1`。

### 3.10 倾诉 `tilt`（order 70）

- 定位（`tilt/entry.tsx:26`）：`// 倾诉：主行水平，副行倾斜`。
- 参数默认值（`src/types.ts:607-611`）：`splitProbability: 0.75`、`tiltStyleProbability: 0.35`、`colorScheme: 'default'|'swap'|'accentAll'|'primaryAll'`。

### 3.11 回环 `claddagh`（order 80）

- 定位（`claddagh/entry.tsx:19`）：`// 回环：倾斜的椭圆轨道`。
- 参数默认值（`src/types.ts:571-582`）：`focusScaleRatio: 0.65`、`radiusScale: 1.0`、`ellipseTiltDeg: 45`、`showAxisLine: true`、`letterSpacingOffset: 0`、`positionX: 0`、`positionY: 0`、`showTranslation: false`、`translationScale: 1`、`translationLetterSpacingOffset: 0`。

### 3.12 莫奈 `monet`（order 90）

- 定位（`monet/entry.tsx:26`）：`// 莫奈：左侧关键字，右侧立绘`；混音过渡时背景与封面随过渡换歌、文字在交叉点换（`:40`）。
- 参数默认值（`src/types.ts:1282-1297`）：`keywordColoringEnabled: true`、`showDescription: true`、`descriptionVisibility: 'auto'`、`showAudioVisualization: true`、`audioStyle: 'bar'|'line'`、`fontScale: 1.2`、`portraitSource: 'cover'|'custom'|'none'`、`portraitOffsetX: 0`、`portraitStyle: 'square'`、`showPortraitDragHanger: true`、`portraitHangerVisibility: 'auto'`、`mirrorLayout: false`、`customDescription: ''`。
- 背景联动：`src/types.ts:1105-1117` 定义 `MonetBackgroundSource: 'cover-derived'|'uploaded-global'`、`MonetBackgroundLayout: 'full-overlay'|'half-pane-gradient'`、`MonetChromeVisibility: 'auto'|'always'|'hidden'`。

### 3.13 时计 `pendolo`（order 100）

- 定位（`pendolo/entry.tsx:27`）：`// 时计：左侧齿轮，右侧歌词`。
- 参数默认值（`src/types.ts:642-661`）：
  ```ts
  arcRadius: 0.42, arcAngleDeg: 100, wheelCenterX: 0.0, wheelCenterY: 0.50,
  tickSnappiness: 2.0, activeScale: 1.25, showGearDecor: 'subtle',
  showCenterGradient: true, showCoverOnWatchFace: false, enableLineGlow: false,
  mirrorLayout: false, tiltDeg: 0, tiltAxisDeg: 0, parallaxDepth: 1,
  hubView: false, hubViewHeight: 1.4, hubViewBack: 1.2,
  ```
  `hubView` 是「相机在轮心后上方、顺着刻度针看向焦点句」，只在 WebGL 下生效（`types.ts:634-639`）。
- 音频：`智能动感模式: the dial plays the track's drum hits once its drum stem is read (htdemucs_gpu, …)`（`entry.tsx:42`），实现 `pendolo/usePendoloBeatFx.ts`。

### 3.14 群唱 `cappella`（order 110）

- 定位（`cappella/entry.tsx:28`）：`// 群唱：左右交替的对话气泡`。
- 参数默认值（`src/types.ts:593-597`）：`showEmoMessages: true`、`emojiPackSource: 'builtin'|'custom'`、`avatarSource: 'cover'|'builtin'|'color'|'custom'`；自定义表情/头像类型见 `definition.ts:123-124`（`cappellaCustomEmojiImages`/`cappellaCustomAvatarImages`）。

### 3.15 静止 `still`（order 130）

- 定位（`still/entry.tsx:15`）：`// 静止：三行静态歌词`；`registerFoliaMode('still', { name:'静止', desc:'歌词静止在画面中央，不做动画也不渲染背景，最省资源', order:130, … })`（M-V `02-folia-mode-still.js:88-92`）。
- **唯一 `background: false` 的模式**（`definition.ts:196-201` 注释：*"false for none at all (Still)"*）。
- M-V 移植实现（`12-folia/02-folia-mode-still.js:1-119`）逐条对齐 F-L：上/中/下三行、当前行 40px 不透明、其余 30px 透明度 0.3；译文当前 24px/0.8、其余 20px/0.3；空行占 80px（F-L 的 `h-20`）；四周径向暗角透明度 0.65；不挂背景。逐帧只在「行/配色/字体/译文」签名变化时重建 DOM（`:56-86` `foliaStillSignature`），本身无逐帧动画。

### 3.16 Folia 的 6 种背景（不是「模式」，但同属可视化面板）

Folia 的 `bgMode` 与 `visualizerMode` 是两个独立维度（`src/types.ts:1119`），背景也走注册表（`registerFoliaBackground` → `listFoliaBackgrounds()`，order 决定面板顺序）。M-V 已把它们逐个移植成 `12-folia/01a~01g-*.js`，每个文件开头都写有「必须照抄的判据」，以下为逐条摘录。

**common 通用（order 10）** — `01b-folia-bg-common.js`
- 结构：主题纯色底 + 15 个几何图形 + 20 个浮尘 + 暗角（`SHAPE_COUNT = 15`、`PARTICLE_COUNT = 20`、`SHAPE_TYPES = ['circle','square','triangle','cross']`，`:38-40`）。
- 图形参数（Folia `GeometricBackground.tsx:303-344`）：`size 40~140`、`duration 30~60`（图标 20~40）、`delay 0~5`、`opacity 0.11~0.19`、`reverse` 五成、`filled` 三成、`initialRotation 0~360`；浮尘 `size 1~5`、`left/top 0~100%`、`opacity 0~0.3`、`duration 15~35`、`delay 0~10`。
- 形状→频段：`circle→bass`、`square→lowMid`、`triangle→mid`、`cross→treble`、`icon→vocal`。
- 弹簧：`useSpring(stiffness 300, damping 30)` + `useTransform([10,200] → [0.95,1.45])`（M-V 把 0..255 换算成 0..1 的 `FOLIA_BAND_SCALE`）。
- 动画语言：`y 30→-30→30`、`x -15→15→-15`（reverse 取反）、`rotate` 恒速 +360°/周期、线性无限；浮尘 `y 0→-100px`、`opacity 0→op→0`；暂停切静态场景。
- 配色：图形 `theme.secondaryColor`（圆/方未填充时 1px 描边，其余实心）、浮尘与图标 `theme.accentColor`、底色 `theme.backgroundColor`；暗角 `radial-gradient(transparent 40%, rgba(0,0,0,.6) 100%)`。

**monet 莫奈（order 20）** — `01d-folia-bg-monet.js`
- 管线（Folia `monetBackgroundPipeline.ts`）：封面 → **1920×1080** 画布（cover 裁切 + 可选 canvas blur）→ 逐像素后处理 → 叠渐变与 1px 竖纹 → `toDataURL('image/jpeg', 0.92)`。
- 逐像素顺序不可换：**先灰度 → 再饱和度 → 最后洗色**；洗色按「本像素亮度」查 shadow→accent→highlight 三段线性（折点 0.55），shadow/highlight 由主题背景色与主色的亮度排序决定（暗的当 shadow）。
- 两条布局：`full-overlay`（背景铺满 + `backgroundSize: cover` + center）、`half-pane-gradient`（底色块 + 图贴左侧 **72%**，`sm:68%` / `lg:60%`；蒙版 `linear-gradient(90deg, 1 → .94@48% → .46@74% → 0@100%)`；图透明度 `0.3(夜) + overlay*0.16`；位置 `clamp(50+offset, 10, 90)%`；scrim `.14/.28@28%/.62@64%/.86` + bloom `18% 34%` 的 accent `0.18` + readabilityGradient）。
- 烘焙 overlay：`135°` 线性（accent `.08+.62·o` / bg `.16+.58·o` / primary `.06+.36·o`）+ `18% 34%` 的 accent 径向（`o*0.42`）+ 右缘竖幕（`0 → .18+.38·o`）。
- 漂移：`monetBackgroundDrift.ts` 把 AE-wiggle 噪声采样成 **157 帧**关键帧循环。

**nomand 漫游（order 30）** — `01f-folia-bg-nomand.js`
- 把封面喂给五种 `@paper-design/shaders 0.0.80` 图片效果：`image-dithering`（2×2/4×4/8×8 Bayer + 色阶量化）、`fluted-glass`（线条 + prism 扭曲 + 竖直高斯模糊）、`paper-texture`（折痕/褶皱/水滴/纤维法线）、`halftone-dots`（hex 网格 gooey 网点）、`lens-distortion`（20 次色散采样 + tan 凸透镜）。
- 固定参数（不可调，Folia `NomandBackgroundLayer.tsx:64-145`）：`fluted-glass` → `shape=lines / distortionShape=prism / shadows .25 / highlights .1 / edges .25`；`paper-texture` → `fiberSize .2 / crumples .35 / crumpleSize .35 / folds .65 / foldCount 5 / drops .2 / seed 5.8`；`halftone-dots` → `grid=hex / type=gooey / grainMixer .12 / grainOverlay .06 / grainSize .5`。
- 尺寸换算：`minPixelRatio 1` / `maxPixelCount 1920×1080`，`u_imageAspectRatio = naturalWidth/naturalHeight`，`u_image` 带 mipmap；噪声贴图 128×128（`01e-folia-bg-noise-texture.js`）。

**latent 隐现（order 35，Folia 默认背景）** — `01c-folia-bg-latent.js`
- 双层 Paper 着色器：`meshGradientFragmentShader`（6 色网格渐变）在下、`ditheringFragmentShader`（warp + 4×4 Bayer）在上；顶点着色器共用，算 `v_objectUV` / `v_patternUV`。
- 混合：像素层在「有流体」时 `mix-blend-mode: soft-light` + `tuning.ditheringOpacity`，只有像素时 `normal` + 满透明；`overlay` 是最后一层纯色压暗。
- 音频响应（Folia `LatentBackground.tsx:189-269`，逐条）：
```js
宽带能量 = bass*.22 + lowMid*.18 + mid*.22 + vocal*.28 + treble*.1，再开 0.55 次方
起音脉冲 = Math.max(上一帧*0.84, clamp((本帧-上一帧)*7))
节拍目标 = 宽带*0.42 + 脉冲*0.85        （增强节拍响应关掉时直接用宽带）
平滑速度 = ease(smoothed, target, target>smoothed ? 0.42 : 0.14)
平滑系数：power .12 / bass .16 / mid .13；暂停时目标归零、速度降到 0.12×
像素 u_pxSize = Math.max(0.5, size - bass*size*0.34)
流体 u_distortion = distortion + power*0.62；u_swirl = swirl + mid*0.38
```
- 层变换：像素 `scale(1.015 + bass*0.025)`、流体 `scale(1.025 + power*0.018)`；`firstFrameOffset 41.5`、`grainOverlay 0.01` 为着色器固定常数。

**url 嵌入（order 40）** — `01g-folia-bg-url.js`
- `normalizeUrl`：trim → 无 `://` 补 `https://` → URL 解析 → 只收 `http:`/`https:`，其余 `null`。
- `sanitizeItem`：必须有非空 id + 合法 url；note 为空回落 url。`sanitizeList`：逐条 + 按 id 去重（保首个）。
- `update`：`{...item, ...patch, id: 原 id}` 再 sanitize，失败**保留旧条目**；`delete` 删选中项则选中列表第一项；`mergeList` 按 id 合并、**不夺走旧表独有条目**（「导入是合而不是替换」）。
- iframe：`sandbox="allow-scripts"` + `allowFullScreen` + `pointer-events:none` + 无边框全幅；**换 url 必须整元素重建**（等价 `key={url}`）；容器尺寸 > 0 才挂；遮罩恒为 `linear-gradient(to bottom, rgba(0,0,0,0.15), rgba(0,0,0,0.35))`。

**sora 空（order 50）** — `01a-folia-bg-sora.js`
- `PARTICLE_COUNT = 150`，`gl.POINTS` 一次画完；位置/大小/闪烁全部由 `a_index` 哈希：`hash2 = fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123)`，**没有随机表**。
- 颜色：5% 的点（`color_type_rand > 0.90`）取 `theme.accentColor`，其余取 `theme.primaryColor`；混合 `gl.ONE / gl.ONE_MINUS_SRC_ALPHA`（片元输出已预乘 alpha）。
- 底色：深色主题纯黑、浅色主题纯白（`isDaylight` 由主题背景亮度 > 0.6 判定）；`tuning.blank = true` 时整个星空不挂载，只剩静态纯色帧。

> 另：M-V 额外注册了 `none`（无背景，纯色暗场，order 0），作为「关掉背景」的显式选项。

---

## 4. Mineradio 独有：13 个视觉预设 + 15 个歌词舞台模式（M-P 完整算法规格）

所有 13 个预设共用**同一套 GPU 粒子系统与同一份 uniforms**；「模式」只是顶点着色器里一个 `uPreset` 分支（`if/else if` 链，从 `uPreset < 0.5` 起）。片元着色器同一份，负责点精灵、bloom、色调。

### 4.0 公共基础设施

**粒子网格与数量**（`public/js/modules/02-visual/00-pointer-cover-particles.js` + `02-visual/04-visual-settings-persistence.js`）：

```js
// 04-visual-settings-persistence.js:41-43
function normalizeCoverResolution(v) { return clampRange(Number(v) || 1, 0.75, 1.55); }
// :72-76
function coverParticleGridForResolution(v) {
  var grid = Math.round(118 * normalizeCoverResolution(v));
  grid = Math.max(88, Math.min(183, grid));
  return grid % 2 ? grid : grid + 1;
}
// :81-86  封面纹理边长
function coverTextureSizeForResolution(v) { return v >= 1.32 ? 512 : (v >= 1.10 ? 384 : 256); }
```

| 分辨率档位 | grid | 粒子数 |
|---|---|---|
| 0.75（最低） | 89 | 7 921 |
| **1.00（默认）** | **119** | **14 161** |
| 1.32 | 155 | 24 025 |
| 1.55（最高） | 183 | 33 489 |

- `PLANE_SIZE = 4.8`（粒子平面边长，`:218`）；`RIPPLE_MAX = 12`（最多 12 个涟漪通道，`:219`）；涟漪数据 `Float32Array(12*4)` → 1×12 RGBA `DataTexture`（`Nearest` 过滤，`:292`）。
- 顶点属性：`position`（`(px-0.5)*PLANE_SIZE, (py-0.5)*PLANE_SIZE, 0`）、`aUv`（每点 uv）、`aRand`（`Math.random()` 常量随机，用于相位）。
- 点精灵贴图 `makeDotTexture()`（`:195-211`）：64×64 canvas 径向渐变 `rgba(255,255,255,0.96)`@0 → `0.78`@0.42 → `0.22`@0.72 → `0`@1。

**uniforms 默认值**（`:325-370`）：

```
uTime 0        uBass 0        uMid 0         uTreble 0      uBeat 0
uEnergy 0      uBurstAmt 0    uVinylSpin 0   uPreset 0      uIntensity 0.85
uDepth 1.0     uPointScale 1.0  uSpeed 1.0   uTwist 0       uColorBoost 1.1
uScatter 0     uCoverRes 1.0  uBgFade 0.20   uBloomStrength 0.62  uBloomSize 2.65
uTintColor '#9db8cf'           uTintStrength 0    uColorMixT 1.0     uRippleCount 0
uHasCover 0    uHasDepth 0     uEdgeEnabled 1 uAiBoost 0     uMouseXY (-999,-999)
uMouseActive 0 uHandXY (-999,-999)  uHandActive 0  uGestureGrip 0  uPixel {pixelRatio}
uAlpha 0       uParticleDim 1  uBackdropAdapt 0.72  uFloatAlpha 0  uLoading 0
```

**顶点着色器公共前置**（`:480-503`）：

```glsl
vec3 defaultColor = mix(
  vec3(0.36, 0.28, 0.72),
  mix(vec3(0.85, 0.55, 0.95), vec3(0.45, 0.78, 0.95), aUv.x),
  aUv.y
);
vColor = mix(defaultColor, coverColor, uHasCover);
float K = uIntensity * 1.6;   // 滑块 1.0 → K=1.6；滑块 1.6 → K=2.56
```

**公共尾部：颜色与亮度合成**（`:900-919`，所有预设共用）：

```glsl
float edgePenalty = uEdgeEnabled * edgeVal * mix(1.0, 0.42, vinylHiResGuard);
vSourceLum = dot(max(vColor, vec3(0.0)), vec3(0.299, 0.587, 0.114));
float blackParticleGuard = 1.0 - smoothstep(0.025, 0.115, vSourceLum);   // 纯黑粒子保护
vEdgeBoost = edgeBoost * (uPreset > 3.5 ? 0.22 : 1.0) * (1.0 - blackParticleGuard);
vColor = pow(max(vColor, vec3(0.0)), vec3(1.0 / max(0.35, uColorBoost)));  // 饱和度提升
vColor = mix(vColor, vColor + vec3(0.20), edgeColorMix);                    // 边缘提亮
vec3 tintedColor = uTintColor * max(0.24, tintLum * 1.12);
vColor = mix(vColor, tintedColor, clamp(uTintStrength, 0.0, 1.0) * (1.0 - blackParticleGuard));

vBright = 0.82 + maxRippleAmp * 0.55 + uBass * 0.10 + edgeBoost * 0.30 + uEnergy * 0.05 + uBurstAmt * 0.40;
if (uPreset > 4.5) {                       // 5–8 星河/音域回响
  vBright = 0.94 + maxRippleAmp * 0.34 + uBass * 0.020 + uEnergy * 0.026 + uBurstAmt * 0.025;
  if (uPreset > 8.5)                       // 9–12 premium 四款
    vBright = 0.86 + maxRippleAmp * 0.52 + uEnergy * 0.045 + uBeat * 0.055;
} else if (uPreset > 3.5) {                // 4 唱片
  vBright = 0.94 + maxRippleAmp * 0.64 + uBass * 0.08 + edgeBoost * 0.12 + uEnergy * 0.05 + uBeat * 0.16 + uBurstAmt * 0.16;
}
vRipple = clamp(maxRippleAmp * 1.5, 0.0, 1.0);
if (uHasDepth > 0.5 && uPreset < 0.5) vBright *= mix(1.0, 0.55, uBgFade * (1.0 - fgMask));
vBright += uGestureGrip * 0.22;
```

**交互与通用形变**（`:853-897`）：

```glsl
// 鼠标推（只对 SILK，uPreset < 0.5）
if (uMouseActive > 0.5 && uPreset < 0.5) {
  float md = sqrt(mdx*mdx + mdy*mdy);
  if (md < 1.0) { float push = (1.0 - md) * (1.0 - md); pos.z += push * 0.55; }
}
// 手势遮挡：半径 1.55 内向 z 推 1.10、向径向外推 0.28
float rad = 1.55;
if (hd < rad) { float push = (hd,rad 归一后平方 * uHandActive); pos.z += push * 1.10; pos.xy += outDir * push * 0.28; }
// 捏合
pos.xy *= mix(1.0, 0.66 + gripWave * 0.035, grip);   pos.z += grip * (0.18 + uBass * 0.22 + gripWave * 0.10);
// 离散感
if (uScatter > 0.001) pos.xy += vec2(cos(aRand*6.2831), sin(aRand*6.2831)) * uScatter * (0.05 + uTreble * 0.10);
// 扭曲（只对 SILK）
if (uTwist > 0.001 && uPreset < 0.5) { float ta = uTwist * pos.z * 0.6; pos.xy = mat2(cs,-sn,sn,cs) * pos.xy; }
```

**加载形态**（`:929+`，`uLoading > 0.001` 时替换全部预设位置）：4 层雾状微尘流，`mistAngle = aRand*6.2831 + uTime*(0.16+mistSeed*0.18) + snoise(...)*1.85`，`mistR = mix(1.35,3.15,sqrt(hash11(aRand*127.3)))*(1+sin(uTime*0.42+aRand*7.0)*0.13)`，每层 z 间隔 `(layerN-0.5)*4.85`。

### 4.1 emily专辑封面 / SILK 丝绸（`uPreset < 0.5`，`:506-525`）

唯一支持鼠标推挤与扭曲的模式。xy 平面上的丝绸，z 位移由「涟漪 + 中频噪声 + 高频抖动 + 底鼓呼吸 + AI 深度图」五分量叠加，v7.1 起全部位移乘 2.5。

```glsl
float midN  = snoise(vec3(pos.x*1.4, pos.y*1.4, t*0.55)) * 0.6
            + snoise(vec3(pos.x*2.8+5.0, pos.y*2.8-3.0, t*0.85)) * 0.4;
float midMask  = 0.55 + 0.45 * snoise(vec3(pos.x*0.4, pos.y*0.4, t*0.18));
float midDisp  = midN * uMid * 0.55 * midMask * K;
float trebleJ  = snoise(vec3(pos.x*6.5, pos.y*6.5, t*3.5 + aRand*4.0)) * uTreble * 0.18 * K;
float bassBreath = snoise(vec3(pos.x*0.35, pos.y*0.35, t*0.4)) * uBass * 0.42 * K;
float depthZ   = (depthVal - 0.5) * uAiBoost * uDepth * 1.40 * uHasDepth;
pos.z = rippleZ * 1.30 + midDisp + trebleJ + bassBreath + depthZ;
```

频段权重：中频 `0.55`（+ 0.45 掩膜）、高频 `0.18`、低频 `0.42`；涟漪增益 `1.30`。

### 4.2 滚筒 / TUNNEL（`:527-553`）

柱面隧道：`aUv.y` 沿 z 流动，`aUv.x` 绕圈；底鼓收缩半径、中/高频叠加 5 波瓣径向波纹；颜色按 z 深度衰减。

```glsl
float spin  = t * 0.12;
float angle = aUv.x * 2.0 * PI + spin;
float flow  = fract(aUv.y - t * 0.08 * (1.0 + uBass * 0.55));
float zPos  = (flow - 0.5) * 9.0;
float baseR = 2.0 - uBass * 0.28 * K;
float ripG  = sin(angle * 5.0 + zPos * 1.4 + t * 2.2) * 0.10 * (uMid + uTreble) * K;
float r     = baseR + ripG;
pos = vec3(cos(angle) * r, sin(angle) * r, zPos);
float depthFade = smoothstep(-4.5, 4.5, zPos);
vColor *= 0.4 + depthFade * 0.7;
```

隧道长度 9.0、转速 0.12 rad/s、流速 `0.08*(1+0.55*bass)`、5 波瓣、深度衰减区间 `[-4.5, 4.5]`。

### 4.3 星球 / ORBIT（`:555-574`）

球面参数化（θ 全周、φ 半周），底鼓整体膨胀、高频噪声flare，绕 y 轴自转。

```glsl
float theta = aUv.x * 2.0 * PI;
float phi   = (aUv.y - 0.5) * PI;
float baseR = 2.2;
float trebFlare  = snoise(vec3(theta*1.5, phi*1.5, t*0.7)) * uTreble * 0.85 * K;
float bassExpand = uBass * 0.35 * K;
float r = baseR * (1.0 + bassExpand) + trebFlare;
pos = vec3(r*cos(phi)*cos(theta), r*sin(phi), r*cos(phi)*sin(theta));
float yaw = t * 0.18;  pos.xz = mat2(cy,-sy,sy,cy) * pos.xz;
```

半径 2.2、高频权重 0.85、低频膨胀 0.35、自转 0.18 rad/s。

### 4.4 虚空 / VOID（`:576-584`）

不画粒子：

```glsl
pos = vec3((aUv.x-0.5)*0.01, (aUv.y-0.5)*0.01, -90.0);
vAlpha = 0.0;  vColor = vec3(0.0);  maxRippleAmp = 0.0;
```

### 4.5 唱片 / VINYL RECORD（`:586-647`）

极坐标唱片：中心封面盘（半径 1.18）+ 黑胶纹路区（外径 2.46）+ 边缘高光带 + 外圈环。`uVinylSpin` 由 JS 逐帧累积（见 §6.1）。

```glsl
vec2  p  = (aUv - 0.5) * 5.12;
vec2  rp = mat2(cos(uVinylSpin), -sin(uVinylSpin), sin(uVinylSpin), cos(uVinylSpin)) * p;
float d = length(p);  float angle0 = atan(p.y, p.x);
float recordR = 2.46;  float coverR = 1.18;
float border   = exp(-pow((d-coverR)/0.064, 2.0)) * edgeGuard;            // 封面白边
float outerRim = exp(-pow((d-(recordR-0.050))/0.055, 2.0)) * edgeGuard;   // 外圈
pos = vec3(rp * (1.0 + bassDrive*0.012*beatGuard + uBeat*0.026*beatGuard), 0.0);
// 纹路区
float groove     = 0.5 + 0.5*sin((d-coverR)*mix(98.0,58.0,hiResGuard));                       // 主纹
float fineGroove = 0.5 + 0.5*sin((d-coverR)*mix(170.0,92.0,hiResGuard) + aRand*3.0);          // 细纹
float tick = smoothstep(0.82, 0.995, hash11(floor((angle0+PI)*38.0) + floor(d*72.0)*2.1));    // 高光刻痕
vec3 vinyl = vec3(0.052,0.054,0.058) + vec3(0.052*grooveGuard)*groove + vec3(0.026*grooveGuard)*fineGroove;
vColor = mix(vinyl, vec3(0.92,0.94,0.94), max(border*0.92, outerRim*0.26));
```

高分辨率保护：`uCoverRes ≥ 1.08` 起 `edgeGuard→0.38`、`grooveGuard→0.48`、`beatGuard→0.36`、纹路频率 98→58 / 170→92（防摩尔纹）。

### 4.6 星河 / WALLPAPER PULSE（`uPreset < 8.5`，覆盖预设 5–8，`:654-723`）

双层结构，按 `aUv.y` 分成两条通道：

- **极光带**（`lane < 0.80`）：5.65 条螺旋带，带内 `ridge = exp(-pow((local - 0.5)/(0.25+seed*0.04), 2.0))` 形成脊线；
  ```glsl
  float flow = fract(aUv.x + t*(0.0034 + bandN*0.0038 + seed*0.0022) + seed*0.53);
  float spiralRadius = 9.2 + bandN*11.8 + seed*6.0 + local*2.9;
  float zLayer = mix(-23.5, 15.5, bandN) + (seed - 0.5) * 6.0;
  vec3 aurora = mix(vec3(0.52,0.86,1.0), vec3(0.70,0.58,1.0), bandN);   // 冰蓝 → 紫
  ```
- **深度尘埃**（`lane ≥ 0.80`）：`depth = mix(-32.0, 18.0, seed)`、`twinkle = pow(0.5+0.5*sin(t*(0.24+seed*0.42)+aRand*17.0), 5.0)`（5 次幂尖闪）、`dust = smoothstep(0.22,0.98,hash11(...))`。
- 过渡脉冲（`uBurstAmt > 0.001`）：沿径向炸开 `pos.xy += burstDir*bloom*0.026` + 噪声抖动 `*0.06` + `pos.z += (hash11(aRand*123.0)-0.5)*bloom*0.18`。

频段权重（`bandN` 分区）：`bassGlow = smoothstep(0.07,0.78,uBass)*0.34 + uBeat*0.014`、`midGlow = smoothstep(0.07,0.62,uMid)*0.42`、`highGlow = smoothstep(0.04,0.46,uTreble)*0.46`。

### 4.7 安魂 / SKULL（预设 6）

骷髅点云预设，独立于上面那套网格粒子：

- `SKULL_PRESET_INDEX = 6`（`02-visual/01-float-skull-backcover.js:121`），实现文件 39 630 B；粒子资产 `public/assets/skull-decimation-points.bin`（**1 048 320 B**，减面点云二进制）。
- 进入该预设时 `loadSkullParticleAsset()`，离开时 `clearSkullPresetResidue()`（`07-fx/04-preset-grid-uniforms.js:77-78`）。
- 联动：背景变暗 `skullBackdropDim = 0.58`（`11-main-loop.js:587`）；3D 歌词星河在骷髅预设下让位（`03-lyrics-star-river.js:118`）；滚轮缩放走 `skullWheelZoomTarget`（`00-pointer-cover-particles.js:166`）；粒子透明度系数 0.38（`:1165`）。
- 描述标注作者 `YUI7W`（`presetMeta[6].descHtml`）。

实现是**程序化点云**（`public/js/modules/02-visual/01-float-skull-backcover.js`，826 行），不是直接渲染 `.bin`——资产载入失败会 fallback 到程序化几何：

```js
// :121-131  模型基准
var SKULL_PRESET_INDEX = 6;
var SKULL_MODEL_BASE_ROTATION_X = -0.26;   var SKULL_MODEL_BASE_ROTATION_Y = 0.00;
var SKULL_MODEL_SCALE = 2.34;
var SKULL_MODEL_BASE_POSITION = { x: 0, y: 0.22, z: 0.10 };
```

三层粒子：

| 层 | 数量 | 说明 |
|---|---|---|
| 骷髅本体 `skullParticleGroup` | 资产决定：`count = points.length / 5`，1 048 320 B / 4 / 5 = **52 416 点** | 每点 5 float：`x,y,z,kind,seed`（`:203-220`） |
| 漂浮光尘 `floatGroup` | **`FLOAT_COUNT = 1300`**（`:2`），其中 76 % 聚成光环 | 光环：`r = 0.62 + pow(rand,0.72) * 2.75`、`by = sin(a)*r*0.54 + lane`、`lane = (rand-0.5)*0.62`、`bz ∈ ±1.2-0.25`；其余散在 `±4.2 × ±2.9 × ±2.8`；颜色纯白 `0.88 + rand*0.12`；漂移幅度 `0.15-0.45` 存在 `aAmp/aPhase` 属性里，由 shader 计算 |
| 背封面粒子 `backCoverGroup` | **`BACK_COVER_COUNT = 3000`**（`:691`） | 带 `aUv` 镜像 UV，`refreshBackCoverColorsFromCanvas()` 直接采封面像素着色 |

关键运动与音频映射（原件）：

```glsl
// 漂浮层顶点（:73/:80）
pos.z += sin(uTime * (0.11 + aRand * 0.04) + aPhase.z) * aAmp * 0.68 + uBass * 0.10 * sin(aRand * 12.0);
gl_PointSize = sz * uPixel;

// 骷髅本体顶点（:454/:464-465/:486）
float jawAngle = uJawOpen * 0.52 * jawMotion;
float openDrive = clamp(uJawOpen, 0.0, 1.25);
float ampDrive  = smoothstep(0.20, 0.82, uBass * 0.44 + uMid * 0.22 + uBeat * 0.72);
float ampPhase  = 0.50 + 0.50 * sin(uTime * (1.05 + uMid * 0.30) + seed * 6.2831);
gl_PointSize = clamp(size * uPixel * scaleCtl * 128.0 / dist, 0.95, 7.60);

// 背封面层（:732/:738）
pos.z += sin(uTime * 0.12 + aRand * 5.0) * 0.18 + uBass * 0.12 * sin(aRand * 11.0);
```

JS 每帧驱动的目标值（`:650-668`）：

```js
var beatTransient = clampRange(Math.max(0, beatPulse - 0.16) / 0.84, 0, 1.35);
var flashTarget = clampRange(Math.pow(beatTransient, 1.34) * 1.08 + Math.max(0, bass - 0.60) * 0.18 * beatTransient, 0, 1);
var jawTarget = clampRange(0.60 + (0.5 + 0.5 * Math.sin(uniforms.uTime.value * 0.50)) * 0.050 + bass * 0.060 + skullBeatFlash * 0.090, 0.52, 0.88);
var ampTarget = clampRange(bass * 0.006 + mid * 0.004 + skullBeatFlash * 0.070, 0, 0.090);
```

下颌开合区间 `[0.52, 0.88]`（1.0 ≈ 全张），呼吸式缩放 `1 + skullAmpPulse`，滚轮缩放系数 `0.92–1.08`。相机「电影运镜」（`:589-601`）：

```js
var lateral  = Math.sin(cinemaT * 0.08) * 0.030 * idleDamp + beatCam.thetaKick * 0.78 * beatDamp;
var vertical = Math.sin(cinemaT * 0.06 + 1.0) * 0.024 * idleDamp + beatCam.phiKick * 0.68 * beatDamp;
var depth    = Math.sin(cinemaT * 0.04 + 2.0) * 0.075 * idleDamp - beatCam.radiusKick * 0.58 * beatDamp;
```

「书架构图」（`shelf composition`）把骷髅侧移：`scale 3.02`、`x -1.18`、`y 0.32`（`:662-666`）；歌词对准嘴部锚点 `skullLyricMouthLocal = (0.025, -0.72, 0.62)`（`:143`）。

程序化几何的五官（`:274-405`）：眼窝 `almond = pow(|x|/0.34, 1.70) + pow(|y|/0.215, 1.34)`；鼻梁 `half = 0.050 + t*0.185`；牙齿 `tx = tooth*0.082`、高度 `0.30`（中间）或 `0.25 + (4-|tooth|)*0.012`；颧骨 `cheekCarve` 概率 0.36；下颌环 `rx = 0.32 + taper*0.31`。

音色：`effectiveSkullVisualTint()`（`:172-181`）跟随封面调色板，`visualTintMode === 'custom'` 时强度 0.98，否则 0.30/0.14。

### 4.8 音域回响 / Sonic-Topography（预设 7，作者 Ajin）

- 元数据 `00-preset-archive-data.js:10`，`nameHtml` 带英文副名 `Sonic-Topography`。
- 实现不在模块文件里，而是挂 `window.MineradioSonicTopography`，主循环每次切预设调 `onPresetChange`，并用 `isActive(fx)` 判定是否接管画面（`11-main-loop.js:585`）；处于激活态时基础粒子层变暗 `0.82`（`:587`）。
- 音频：与主循环共用同一次三频段分析结果（§6.1），自身实现细节封装在上游模块内（未在 `public/js/modules/**` 找到实现文件，属外部/内联实现）。

虽无源码，但**面板暴露的完整参数集**可从 `public/index.html:476-575` 反推它的结构（`id` 即持久化键）：

**音域地形**（`fx-sonic-ground-section`，`:476-489`）：

| 参数 id | 中文名 | 范围 |
|---|---|---|
| `fx-sonicamp` | 地面起伏 | 0–100 |
| `fx-sonicspeed` | 起伏速度 | 0–100 |
| `fx-sonicdensity` | 地形密度 | 0–100 |
| `fx-sonicrange` | 地面范围 | 0–100 |
| `fx-soniclower` | 歌词避让 | 0–100 |
| `fx-sonicdepth` | 地面远近 | 0–100 |
| `fx-sonicautorotate` | 地形自转 | 0–100 |

**音域频谱**（`fx-sonic-audio-section`，`:491-534`）——**这是一张 9 段频段映射表**，每个滑块对应一个频段的视觉响应：

| 参数 id | 中文名 | 范围 | 对应频段位置 |
|---|---|---|---|
| `fx-sonicaudiosensitivity` | Kick 灵敏 | 0–100 | 触发阈值 |
| `fx-sonicaudiobandstart` | 范围起点 | 0–510 | FFT bin 起点 |
| `fx-sonicaudiobandend` | 范围终点 | 2–512 | FFT bin 终点 |
| `fx-sonicaudiothreshold` | （阈值） | 0–100 | 门限 |
| `fx-sonicaudiopulse` | 触发力度 | 0–100 | 脉冲强度 |
| `fx-sonicsubbass` | 中心低频 | 0–100 | sub-bass |
| `fx-sonicbass` | 低频重量 | 0–100 | bass |
| `fx-soniclowmid` | 慢波流动 | 0–100 | low-mid |
| `fx-sonicmid` | （中频） | 0–100 | mid |
| `fx-sonichighmid` | 尖峰 | 0–100 | high-mid |
| `fx-sonicpresence` | 闪光触发 | 0–100 | presence |
| `fx-sonicbrilliance` | 边缘微闪 | 0–100 | brilliance |
| `fx-sonicair` | 空气颗粒 | 0–100 | air |

另有实时频谱监视器画布 `sonic-audio-monitor-canvas` + 电平条 `sonic-audio-meter-fill`（`:500-507`）。

**音域配色**（`fx-sonic-color-section`，`:536-557`）四色，默认值即调色板：

| 键 | 语义 | 默认 hex |
|---|---|---|
| `sonicGroundBaseColor` | 地面基色 | `#05070c` |
| `sonicGroundCoolColor` | 冷色 | `#0066ff` |
| `sonicGroundWarmColor` | 暖色 | `#ff3c19` |
| `sonicGroundAccentColor` | 强调色 | `#33e6ff` |

外加 `fx-sonicglow` 音域光强 0–100。

**漂浮方块**（`fx-sonic-floating-section`，`:559-575`）——叠加在地形上的实例化方块层：`fx-sonicfloatcount` 方块数量、`fx-sonicfloatintensity` 方块强度、`fx-sonicfloatmin` / `fx-sonicfloatmax`（高低限）、`fx-sonicfloatspeed` 方块速度，全部 0–100。

### 4.9 音域回响 / Sonic Workshop（预设 8，作者 CmzYa，Wallpaper Engine 版）

- 元数据 `00-preset-archive-data.js:11`，副名 `Wallpaper Engine`。
- 实现为 **Wallpaper Engine 工程**：`public/vendor/sonic-workshop/`（`mineradio-bridge.html`、`project.json`、打包产物 `bundle/index-Z-j1MQ-r.js`），通过 `window.MineradioSonicWorkshop` 桥接 + `onPresetChange`。
- UI 提供 5 套主题（`index.html` 的 Sonic Workshop 主题按钮）：`coral-mirage 珊瑚`、`ocean-deep 深海`、`arctic-aurora 冰蓝`、`cyber-forest 翠绿`、`minimal-monochrome 极简`。
- 该预设的音频响应按 `preset === 5`（星河）/`9–12`（premium）/其它三档分别给不同增益与上限（见 §6.1 ring 分支）。

面板区「音域回响·WE」（`public/index.html:577-620`，`fx-sonic-workshop-section`）暴露了它的可调面：

| 参数 id | 中文名 | 范围 / 步长 |
|---|---|---|
| `fx-sonicwegain` | 输入压制 | 40–100，step 1 |
| `fx-sonicweaudio` | 音频响应 | 0.3–2.5，step 0.01 |
| `fx-sonicwerange` | 响应范围 | 0.3–2，step 0.01 |
| `fx-sonicwepeak` | 中心高光 | 0–1.4，step 0.01 |

六路颜色（每个都能用 `setSonicWorkshopRegionColorMode(<region>,'cover')` 从封面取色，默认值即官方配色）：

| region 键 | 语义 | 默认 hex |
|---|---|---|
| `theme`（`sonic-workshop-cover-picker`） | WE 主题基色 | `#cb6c89` |
| `base`（`sonic-workshop-base-picker`） | 地形底色 | `#16060f` |
| `warm`（`sonic-workshop-warm-picker`） | 暖色主体 | `#cb6c89` |
| `cool`（`sonic-workshop-cool-picker`） | 上层高光 | `#99c4ff` |
| `ripple`（`sonic-workshop-ripple-picker`） | 涟漪色 | `#f8d8ff` |
| `peak`（`sonic-workshop-peak-picker`） | 中心高光色 | `#99c4ff` |

主题按钮另提供 5 套整体配色：`coral-mirage 珊瑚`、`ocean-deep 深海`、`arctic-aurora 冰蓝`、`cyber-forest 翠绿`、`minimal-monochrome 极简`。渲染本体在 `public/vendor/sonic-workshop/bundle/index-Z-j1MQ-r.js`（压缩产物），桥接层 `public/vendor/sonic-workshop/mineradio-bridge.html` + `project.json`。

### 4.10 月蚀圣环 / ECLIPSE HALO（`uPreset < 9.5`，`:728-753`）

8 条倾斜同心环组成「黑曜轨道 + 冷金日冕」，环上粒子按 `aUv.y` 分层。

```glsl
float ringIndex = floor(aUv.y * 8.0);   float ringLocal = fract(aUv.y * 8.0);
float ringN = (ringIndex + 0.5) / 8.0;  float ringSeed = hash11(ringIndex*19.73 + 2.1);
float theta = aUv.x*2.0*PI + ringIndex*0.47 + t*(0.035 + ringN*0.026);
float eclipseDrive = smoothstep(0.06,0.76,uBass)*0.17 + uBeat*0.08;
float ridge   = exp(-pow((ringLocal-0.5)/(0.17+ringSeed*0.045), 2.0));
float radius  = 0.92 + ringN*3.18 + (ringLocal-0.5)*0.24 + eclipseDrive*(0.18+ringN*0.34);
float xh = cos(theta)*radius*(1.18+ringN*0.10);
float yh = sin(theta)*radius*(0.49+ringN*0.20);       // 椭圆压扁
float zh = (ringN-0.5)*1.34 + sin(theta*2.0+ringSeed*6.0)*(0.10+ringN*0.09);
float tilt = -0.34 + ringN*0.72;                     // 逐环倾角
pos = vec3(xh, yh*ct - zh*st, yh*st + zh*ct);
vec3 coldRim = vec3(0.48,0.82,1.0);     // 冷蓝
vec3 antiqueGold = vec3(0.93,0.72,0.38);// 古金
vec3 haloColor = mix(coldRim, antiqueGold, smoothstep(0.18,0.84, ringN + sin(theta)*0.08));
float corona = pow(0.5 + 0.5*sin(theta*(13.0+ringIndex) - t*0.52 + ringSeed*9.0), 8.0);
```

色板 hex：`accent #e8c98d`（冷金）、`accent2 #8fd8ff`（冷蓝）；着色器内对应 `vec3(0.93,0.72,0.38)` ≈ `#edb861`、`vec3(0.48,0.82,1.0)` ≈ `#7ad1ff`。

### 4.11 雨幕霓虹 / NEON DRIZZLE（`uPreset < 10.5`，`:758-784`）

52 根雨柱沿 `aUv.x` 分列，`aUv.y` 控制下落，柱深决定透视缩放与霓虹色。

```glsl
float column = floor(aUv.x * 52.0);   float columnN = (column+0.5)/52.0;
float rainSpeed = 0.026 + rainSeed*0.052 + smoothstep(0.08,0.76,uBass)*0.014;
float fall = fract(1.0 - aUv.y + t*rainSpeed + rainSeed*0.87);
float xRain = (columnN-0.5)*11.8 + (columnLocal-0.5)*0.11;
float yRain = (0.5 - fall) * 8.8;
float cityDepth = mix(-3.8, 2.6, hash11(column*11.3 + 0.7));
float perspective = 0.76 + smoothstep(-3.8,2.6,cityDepth)*0.34;
float dash     = pow(0.5+0.5*sin(fall*(52.0+rainSeed*38.0) - t*0.32), 10.0);   // 雨丝断点
float dropHead = pow(0.5+0.5*sin(fall*17.0 + rainSeed*12.0), 18.0);             // 雨滴头部高光
vec3 neonA = vec3(0.20,0.88,1.0);   // 青
vec3 neonB = vec3(1.0,0.26,0.63);   // 品红
vec3 neonC = vec3(1.0,0.72,0.30);   // 琥珀
```

色板 hex：`accent #67efff`（青）、`accent2 #ff6bb5`（品红）。

### 4.12 折光蝶群 / PRISM FLOCK（`uPreset < 11.5`，`:789-818`）

12 只折纸蝶（4×3 阵列），每只由 `wingMask`（三角翼）与 `bodyMask`（高斯躯干）拼出，`flap` 控制扇翅幅度。

```glsl
float flockIndex = floor(aUv.y * 12.0);   float wingY = fract(aUv.y*12.0)*2.0-1.0;
float wingX = aUv.x*2.0 - 1.0;
float gx = mod(flockIndex,4.0) - 1.5;     float gy = floor(flockIndex/4.0) - 1.0;
float migrate = t * (0.018 + flockSeed*0.018);
vec2 flockCenter = vec2(gx*2.42 + sin(migrate + flockSeed*8.0)*0.48,
                        gy*2.10 + cos(migrate*0.83 + flockSeed*9.0)*0.36);
float ax = abs(wingX);
float wingMask = 1.0 - smoothstep(0.72, 1.18, abs(wingY) + ax*0.38);
float bodyMask = exp(-pow(wingX/0.075, 2.0)) * (1.0 - smoothstep(0.62, 1.0, abs(wingY)));
float flap = sin(t*(0.72 + flockSeed*0.35) + flockIndex*1.7) * (0.34 + uMid*0.42 + uBeat*0.16);
float lz   = ax * (0.42 + flap) + (1.0 - abs(wingY)) * 0.08;
float heading = -0.20 + (flockSeed - 0.5) * 0.70;
pos = vec3(flockCenter + mat2(ch,-sh,sh,ch)*vec2(lx,ly), (flockSeed-0.5)*3.4 + lz);
vec3 prismLeft  = vec3(0.42,0.94,0.82);   // 青绿
vec3 prismRight = vec3(0.96,0.62,0.92);   // 藕粉
```

色板 hex：`accent #f0d7ff`、`accent2 #75e6d1`；翅膀高光 `vec3(1.0,0.91,0.64)`（香槟）。

### 4.13 深海绽放 / ABYSSAL BLOOM（`else`，`:823-848`）

由 `aUv.y` 当半径（`bloomR = pow(aUv.y, 0.72)`）的碗状花冠，9 瓣波与发光边缘。

```glsl
float bloomR = pow(aUv.y, 0.72);
float bloomTheta = aUv.x*2.0*PI + bloomR*0.72 + t*0.018;
float petalWave = 0.5 + 0.5*cos(bloomTheta*9.0 - bloomR*3.8);
float bloomDrive = smoothstep(0.06,0.74,uBass)*0.26 + uBeat*0.10;
float radiusBloom = bloomR * (3.30 + bloomDrive) * (0.78 + petalWave*0.34);
float bowl = (1.0 - bloomR)*1.12 - bloomR*bloomR*0.52;                  // 碗形 z
pos = vec3(cos(bloomTheta)*radiusBloom, sin(bloomTheta)*radiusBloom*0.82, bowl + petalFold*(0.13+bloomR*0.47));
pos.yz = mat2(cb,-sb,sb,cb) * pos.yz;                                    // 倾斜 -0.30 rad
vec3 abyss = vec3(0.12,0.58,0.56);   // 深海青
vec3 violet = vec3(0.38,0.32,0.95);  // 荧光紫
vec3 pearl  = vec3(0.82,1.0,0.94);   // 珠光
float filament = pow(0.5+0.5*sin(bloomTheta*18.0 + bloomR*19.0 - t*0.26), 7.0);   // 18 条触须
```

色板 hex：`accent #75f0d0`、`accent2 #8178ff`。

### 4.14 Mineradio 的 3D 歌词舞台（3 个维度、15 个模式项）

M-P 的可视化面板是**两层**的：上层是 §4.1–4.13 的 13 个「视觉预设」（改粒子 shader），下层是**3D 歌词舞台**——它不改粒子，而是控制歌词本体的排布、译文与出入场动效。舞台的模式定义全部集中在 `public/js/modules/02-visual/08-lyrics-display-modes.js`（171 行），由三个独立的枚举维度组成：

```js
var STAGE_LYRIC_DISPLAY_MODES = { single: 1, dual: 1, triple: 1, cinema: 1, custom: 1 };
var STAGE_LYRIC_TRANSLATION_MODES = { off: 1, current: 1, dual: 1, multi: 1 };
var STAGE_LYRIC_MOTION_STYLES = { glass: 1, smooth: 1, float: 1, quick: 1, shine: 1, glitch: 1 };
```
（`:2-4`；三个 `normalize*` 兜底分别是 `single` / `off` / `float`。）

#### A. 显示模式（同时可见几行歌词）

| 中文名 | id | 行数 | 槽位偏移 | 源码 |
|---|---|---|---|---|
| 单行 | `single` | 1 | `[0]` | `:19-26`、`:29` |
| 双行 | `dual` | 2 | `[0, 1]` | `:22`、`:30` |
| 三行 | `triple` | 3 | `[-1, 0, 1]` | `:23`、`:31-35` |
| 影院 | `cinema` | 5 | `[-2, -1, 0, 1, 2]` | `:24` |
| 自定义 | `custom` | 1–10 | 居中 | `:14-18`（`clampRange(Math.round(raw), 1, 10)`） |

偏移算法（`:27-36`）：`var activeSlot = Math.floor(count / 2); offsets.push(i - activeSlot)` —— 当前行永远在中间槽。`dual` 是特例，偏移写死 `[0, 1]`（当前行在上）。

#### B. 译文档位（译文怎么排）

| 中文名 | id | 语义 | 源码 |
|---|---|---|---|
| 关闭 | `off` | 不排译文槽，主行步距恒为 1 | `:55-57`、`:59` |
| 仅当前 | `current` | 只有当前行带译文槽 | `:56`（`!== 'off'` 即激活） |
| 双语 | `dual` | 主行 + 译文成对占槽 | `:67-72` |
| 多行 | `multi` | 连续多行都留译文槽 | `:70`（`n` 或 `n+1` 有译文即占槽） |

槽位几何（`:50-72`，全部 clamp）：
```js
lyricTranslationVisualGapValue = clampRange(0.98 + (gap - 0.28) * 0.36 + Math.max(0, scale - 0.66) * 0.12, 0.92, 2.20)
lyricPrimarySlotStepValue     = clampRange(gapVisual + 0.82 + scale * 0.14, 1.78, 2.88)   // 有译文时
lyricLineSlotStepValue(i)     = 有译文 ? primarySlotStep : clampRange(1.04 + (spread - 1) * 0.10, 0.96, 1.24)
lyricTranslationVirtualIndex  = lyricPrimaryVirtualIndex(parent) + gapVisual
```
`lyricPrimaryVirtualIndex`（`:73-100`）用**前缀和缓存**：`values[i] = values[i-1] + lyricLineSlotStepValue(i-1)`，缓存键由「译文是否激活 + gap/scale/spread 千分位整数 + 行数 + 首末行译文前 12 字」拼成（`:74-87`），避免每帧重算。

滑杆范围（`:41-130`）：`lyricContextOpacity 0.25–1`、`lyricContextSpread 0.60–2.40`、`lyricTranslationGap 0.28–2.20`、`lyricTranslationScale 0.46–1.12`、`lyricTranslationOpacity 0.20–1`、`lyricEdgeFade 0–1`、`lyricMotionSoftness 0.15–1.2`。

#### C. 动效风格（出入场运动曲线）

`lyricMotionProfile()`（`:131-171`）先取基准档，再按风格整组覆盖，最后统一乘柔化系数 `soft = lyricMotionSoftnessValue()`：

| 中文名 | id | enter | exit | slide | progressEase | contextDrift | edgeBoost | sweep | shimmer | glowLift | floatAmp |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 玻璃（基准） | `glass` | 0.62 | 0.52 | 0.38 | ×0.90 | 0.066 | 1.18 | 0.72 | 0.22 | 1.00 | 1.00 |
| 平滑 | `smooth` | 0.72 | 0.62 | 0.24 | ×0.72 | 0.030 | 0.62 | 0.18 | 0.05 | 0.74 | 0.55 |
| 浮动（默认） | `float` | 0.86 | 0.76 | 0.54 | ×0.66 | 0.120 | 1.04 | 0.36 | 0.14 | 1.16 | 1.45 |
| 迅捷 | `quick` | 0.36 | 0.32 | 0.22 | ×1.34 | 0.034 | 0.70 | 0.28 | 0.10 | 0.86 | 0.62 |
| 流光 | `shine` | 0.50 | 0.44 | 0.34 | ×1.02 | 0.052 | 1.42 | 1.22 | 0.34 | 1.30 | 0.82 |
| 故障 | `glitch` | 0.40 | 0.36 | 0.30 | ×1.24 | 0.035 | 1.18 | 0.54 | 0.28 | 1.08+glitch×0.10 | 0.70 |

基准值原文（`:136-151`）：`enter 0.54 / exit 0.46 / slide 0.34 / progressEase = lyricsHasNativeKaraoke ? 0.34 : 0.18 / contextDrift 0.060 / edgeBoost 1.0 / sweep 0.62 / shimmer 0.24 / glowLift 1.0 / floatAmp 1.0`。
统一柔化（`:166-169`）：
```js
profile.enter *= soft;
profile.exit  *= soft;
profile.slide *= clampRange(0.80 + soft * 0.35, 0.75, 1.28);
profile.progressEase = clampRange(profile.progressEase / clampRange(soft, 0.35, 1.2), 0.08, 0.72);
```
`glitch` 档额外绑定 5 个故障滑杆（`:116-130`、`:160`）：`lyricGlitchIntensity 0–1.5`、`Slice 0–1.4`、`Chroma 0–1.6`、`Rate 0.45–2.2`、`Jitter 0–1.8`，以及布尔 `lyricGlitchCameraBind`（故障同时震镜头）。

#### D. 星河歌词（`lyricGlowParticles`，跟 13 预设并列的一个粒子开关）

`02-visual/03-lyrics-star-river.js`（214 行）在歌词后方铺一条跟着行宽收缩的粒子星河：

- **420 个点**（`:22` `var count = 420;`），三个随机 attribute `seed` / `lane` / `depthSeed`（`:24-34`）。
- 顶点着色器原文（`:53-72`）：
```glsl
float hash(float n){return fract(sin(n)*43758.5453123);}
float laneBand = floor(lane * 5.0);            // 5 条泳道
float laneLocal = fract(lane * 5.0);
float speed = 0.030 + hash(seed * 1.71) * 0.055 + laneBand * 0.005;
float flow = fract(hash(seed * 2.13) + uTime * speed);
float x = (flow - 0.5) * uWidth * (1.08 + hash(seed * 5.1) * 0.18);
float curve = sin(flow * 6.2831853 * (0.92 + hash(seed * 4.0) * 0.46) + seed * 0.071 + uTime * 0.34);
float breath = sin(uTime * (0.42 + hash(seed * 6.9) * 0.42) + seed * 0.093);
float y = (laneBand - 2.0) * uHeight * 0.135 + curve * uHeight * (0.20 + hash(seed * 9.0) * 0.18)
        + (laneLocal - 0.5) * uHeight * 0.16 + breath * uHeight * 0.10;
float z = -0.08 + (depthSeed - 0.5) * 0.44 + sin(uTime * (0.18 + hash(seed) * 0.24) + seed) * 0.08;
float edge = smoothstep(0.0, 0.18, flow) * (1.0 - smoothstep(0.82, 1.0, flow));
float size = (0.030 + hash(seed * 12.0) * 0.040 + vGlow * 0.024 + uBeat * 0.010) * (1.0 + uBass * 0.18);
gl_PointSize = clamp(size * uPixel * 120.0 / dist, 1.0, 7.2);
```
- 片元着色器（`:85-88`）：`tw = pow(0.5 + 0.5*sin(uTime*(0.55+fract(vSeed)*0.35)+vSeed), 4.0)`；`col = mix(uColorA, uColorB, smoothstep(0.12,0.92,vLane)*0.45 + tw*0.42 + vGlow*0.26)`；`alpha = tex.a * uOpacity * (0.20 + vGlow*0.78 + tw*0.32 + uBeat*0.10)`；加法混合（`THREE.AdditiveBlending`）、`depthTest:false`、`depthWrite:false`。
- 宽度/高度**跟随当前行包围盒**（`:125-128`）：`targetW = clamp((textWorldW||worldW||4.2)*1.12 + 0.80, 2.25, 7.20)`、`targetH = clamp((textWorldH||worldH||0.58)*1.85 + 0.18, 0.52, 1.35)`，分别以 `min(1, dt*5.2)` / `min(1, dt*4.6)` 追赶。
- 不透明度（`:131-135`）：`targetOpacity = clamp(0.22 + lyricGlowStrength*0.58 + highBloom*0.16 + beatGlow*0.12, 0.16, 0.86)`，缓动分快慢两档（`target > 当前 ? 0.10 : 0.055`）。
- 颜色：`uColorA = lyricThreeColor(palette.secondary, '#9cffdf', 0.42)`、`uColorB = lyricThreeColor(palette.highlight, '#fff7d2', 0.44/0.46)`（`:45-46`、`:136-137`）。
- 整条银河的漂浮（`:140-142`）：`y → 0.18 + sin(t*0.44)*0.035 + sin(t*0.91+1.7)*0.018`、`z → 1.54 + cos(t*0.31)*0.060`、`rotation.z = sin(t*0.22)*0.012`。
- 骷髅预设（`fx.preset === SKULL_PRESET_INDEX`）下强制隐藏并淡出（`:118-122`）。

---

## 5. 本地 lite 独有模式（M-P / M-V / F-L 均无）

### 5.1 `viz.js` —— Canvas2D 自写透视投影，7 个预设

`viz.js:6` `export const PRESETS`（`id / name / hint`）：

| id | 中文名 | hint | 机制 |
|---|---|---|---|
| `disc` | 唱片 | 悬浮唱片 + 立体频谱环 | 圆盘 + 环形频谱（默认预设，`viz.js:92 this.preset='disc'`） |
| `cover` | 封面粒子 | 封面炸成 3D 粒子云 | 封面降采样成粒子点（`_buildCoverPoints()`，`:216`，网格 `n = 46`） |
| `bars` | 音域回响 | 环绕一圈的立体均衡器 | 环形柱状频谱 |
| `tunnel` | 隧道 | 穿越粒子隧道 | 26 个环，`z = -i*0.42`（`:150-153`），每环独立相位/自旋 |
| `nebula` | 星河 | 深邃星云与近景光尘 | 520 星点，`x ±7`、`y ±4.5`、`z ∈ [-10,-1]`（`:139-149`） |
| `orb` | 星球 | 音乐驱动的星球与光环 | 球体 + 5 颗卫星（`:154-164`：`r=1.5-2.2`、`tilt ±0.45`、`speed 0.12-0.37`） |
| `void` | 虚空 | 只留一团会呼吸的光 | 仅有呼吸光团，无粒子 |

公共机制：相机 `cam = { yaw: 0, pitch: -0.16, dist: 7.1, fov: 52° }`（`:102`），`cy = h*0.28`、`focal = (h/2)/tan(fov/2)`（`:178-179`）；通用粒子 **260** 个（`:125-138`：`r = 1.05+rand*1.55`、`y ±0.95`、`speed 0.05-0.25`、`size 0.006-0.026`、`band` 随机分频）；`dpr = min(devicePixelRatio, 2)`（`:168`）。切到 `nebula` 时相机 `pitch = -0.05`、`void` 时 `pitch = 0`（`:201-202`）。

调色板 `extractPalette(img)`（`viz.js:27`）：缩到 24×24 后 k-means（k=2，8 次迭代），丢弃 `lum < 0.08 || lum > 0.97` 的极端像素，fallback `{primary:'#4fd1c5', secondary:'#8b7cf6'}`。

### 5.2 `glviz.js` —— 原生 WebGL2，3 个预设

`glviz.js:6` `export const PRESETS`：`cover`（封面）、`bars`（音域回响）、`lyrics`（歌词运镜，3D 歌词）。粒子缓冲在 `_buildParticles(mode)`（`:487`）构建，`gl.POINTS` 绘制在 `:808-826`。颜色 fallback `#4fd1c5` → `[79,209,197]`。

### 5.3 `glviz2.js` —— 视觉引擎 v2（WebGL2），3 个预设

`glviz2.js:7` `export const PRESETS`：`cover`（封面）、`bars`（音域回响）、`off`（关闭，只保留模糊封面背景）。文件头注释给出算法定位：

> 模式 A 封面：XY 平面粒子丝绸（Z 轴五分量起伏 + 鼓点涟漪 + 双层点的伪 bloom）；模式 B 音域回响：XZ 平面实例化立方体地形（八频段抬升 + 环形冲击波）。

- 调色板 `extractPalette(img)`（`glviz2.js:43`）：fallback `{primary:'#4f6bd8', secondary:'#7b5cd6'}`；`capLum(..., maxLum = 0.58)` 亮色封顶；`p1 = pr*1.12 + 8`（cap 0.56）、`p2 = pr*0.75 + 24 + sqrt(vr)`（cap 0.62）。
- SIMPLEX 噪声 GLSL 内联在 `glviz2.js:85` 起。

### 5.4 `folia-modes.js` 独有：霓虹字卡 flash / 流影 liquid

（`diorama`/`nebbia` 见第 2 章。）

**霓虹字卡 flash**（`folia-modes.js:674-901`，圆体衬线 `FLASH_SERIF = 'Georgia,"Songti SC","SimSun","Times New Roman",serif'`，`selfEmpty = true` 表示不自绘空场）：

- 四色轮换 `const FLASH_PALETTE = ['#2ee6e0', '#ff2f4e', '#3a6bff', '#ffb52e'];`（青 / 红 / 蓝 / 金），换行时 `this._colorStep = (this._colorStep+1)%4`，同时 `this._shape = (this._shape+1)%4` 换形状（`:697`）。
- 背景 4 段竖向渐变：`mixHex(accent,'#000000', 0.93) → 0.62+p*0.14 → 0.26+p*0.28 → 0.88`（`:757-771`），中心辉光半径 `Math.max(W,H)*0.62`。
- 字号：`base = Math.min(H*0.32, W*0.19)`；随拍放大 `target = 1 + p*0.055`，`this._scale += (target-this._scale)*0.24`；字框 `box = base*1.42`。
- 四形状（`:795-818`）：① 无框；② 实心圆角方块 `_roundedBox(ctx,0,0,box*0.3,box*0.94)` 填充 `rgba(accent,0.88)`、字反白；③ 菱形（`ctx.rotate(PI/4)` + `strokeRect(-d,-d,d*2,d*2)`，`d=box*0.74`）；④ 方框 + 内切圆（`strokeRect(-box,-box*0.94,box*2,box*1.88)`、`arc(0,0,box*0.86)`）。
- 排版：`size = base*0.92`，超 `maxW = W*0.72` 则缩放；`size < base*0.42 && text.length > 7` 时拆两行（中点优先空格）；硬上限 `base*0.55`；行高 `size*1.16`。描边 `shadowBlur = 20 + p*32`、`lineWidth = max(1.6, size*0.028)`、内层白描 `max(0.8, size*0.011)` / `rgba(255,255,255,0.46)`。
- 页脚 `${song} · ${artist}`：`Math.max(10, H*0.021)px`、`rgba(accent,0.5)`、`(W*0.5, H*0.87)`。

**流影 liquid**（`folia-modes.js:903-1123`）：

- 底色对角渐变 `#071c18` → `#0a262a` → `#051714`（深墨绿 → 墨蓝，`:961`）。
- 5 团流体（`:910-916`，归一化坐标）：

  | # | x | y | r | vx | vy | hue |
  |---|---|---|---|---|---|---|
  | 1 | 0.22 | 0.28 | 0.62 | 0.031 | 0.019 | 0 |
  | 2 | 0.74 | 0.36 | 0.58 | -0.024 | 0.026 | 1 |
  | 3 | 0.48 | 0.72 | 0.70 | 0.017 | -0.021 | 0 |
  | 4 | 0.86 | 0.78 | 0.52 | -0.030 | -0.014 | 1 |
  | 5 | 0.10 | 0.66 | 0.56 | 0.022 | -0.028 | 2 |

  运动与半径（`:973`）：
  ```js
  bx = ((b.x + Math.sin(t*b.vx*6 + i)*0.09 + 1) % 1);
  by = ((b.y + Math.cos(t*b.vy*5 + i*1.7)*0.09 + 1) % 1);
  r  = Math.max(W,H)*(b.r*0.62)*(1 + p*0.10 + Math.sin(t*0.7+i)*0.05);
  ```
  着色：hue0 `rgba(46,168,176,0.30+p*0.14)` → `rgba(26,108,122,0.16)`；hue1 `rgba(58,132,190,0.24+p*0.12)` → `rgba(28,74,120,0.14)`；hue2 `rgba(96,206,190,0.18+p*0.10)` → `rgba(38,120,118,0.10)`。
- 湍流细纹 34 条（`:999-1031`），三层正弦叠加：
  ```js
  const y = H*(0.02 + depth*0.96)
    + Math.sin(u*(3.1 + depth*4.4) + t*0.42 + k*0.31) * H*0.045
    + Math.sin(u*(9.7 + depth*7.3) - t*0.29 + k*0.13) * H*0.021
    + Math.sin(u*17.2 + t*0.17 + k) * H*0.008;
  ```
  `alpha = (0.105 + p*0.06)*(1 - depth*0.45)`、`lineWidth = max(0.6, H*(0.0010 + depth*0.0012))`、步长 `max(5, W/130)`；主干流向 `rgb(178,250,242)`。
- 取景框（`:1034`）：`pad = min(W,H)*0.075`、角臂 `arm = min(W,H)*0.045`、`rgba(214,245,240,0.34+p*0.22)`。
- 正文 5 行（`d ∈ [-2,2]`）：`baseSize = round(clamp(min(W*0.058, H*0.135), 16, 88))`、`cy = H*0.47`、行距 `baseSize*1.42`、离焦行缩小 `1 - 0.20*|d|`、透明度 `isCur ? 0.95 : max(0.16, 0.46 - 0.14*(|d|-1))`；当前行逐词点亮 `at = i*0.055`、`k = clamp((elapsed-at)/0.28, 0, 1)`、`rgba(255,255,255, 0.62 + 0.35*k)`、词上浮 `(1-k)*size*0.10`、词距 `size*0.30`。中文整句当一个词、拉丁按空格切（`:943 _splitWords`）。
- 装饰：右下旋转细环，`ctx.rotate(t*0.55)`、半径 `baseSize*0.16`（`:1110`）。

### 5.5 `folia.js` 的 article 模式（文章式歌词运镜）

`export class FoliaStage`（`folia.js:86`），默认 `this.mode = (opts && opts.mode) || 'article'`（`:120`）。文件头注释（`:6-7`）：

> mode='article' 是上面这套；另有 hanabi/diorama/machi/nebbia 四个招牌模式，由 folia-modes.js 用 Canvas2D 自绘。

`article` 分支用 `articleBounds/computeBounds` 算每行包围盒后做镜头推移；逐帧 `modeImpl.draw(ctx, W, H, 1/60)`（`:963`）；WebGL 失败时降级回 2D（`:978-1001`）。本地实际只落地了 `diorama`/`nebbia` 两个招牌模式（另加自研 `flash`/`liquid`），`hanabi`/`machi` 未实现。

---

## 6. 音频数据怎么用：两条完全不同的管线

### 6.1 Mineradio（M-P）：实时三频段 + 拍点，按预设分档增益

**主循环写入 uniforms 的归一化（`public/js/modules/11-main-loop.js:536-564`，原文）**：

```js
audioEnergy = Math.max(smoothEnergy, beatPulse * 0.30);
bass   = Math.min(0.90, smoothBass  * 1.05 + beatPulse * 0.18) * fx.intensity;
mid    = Math.min(0.72, smoothMid   * 1.12) * fx.intensity;
treble = Math.min(0.62, smoothTreb  * 1.20) * fx.intensity;
if (fx.preset >= 4) {                       // 4 及以上换一套「环形驱动」曲线
  var wallpaperAudio   = fx.preset === 5;                    // 星河
  var authoredParticles = fx.preset >= 9 && fx.preset <= 12; // premium 四款
  var ringBassGain   = wallpaperAudio ? 1.10 : (authoredParticles ? 1.32 : 1.58);
  var ringMidGain    = wallpaperAudio ? 1.16 : (authoredParticles ? 1.48 : 1.82);
  var ringTrebleGain = wallpaperAudio ? 1.34 : (authoredParticles ? 1.72 : 2.28);
  var ringBeatGain   = wallpaperAudio ? 0.18 : (authoredParticles ? 0.31 : 0.42);
  var ringBass = smoothBass * ringBassGain + beatPulse * ringBeatGain - smoothMid * 0.16 - smoothTreb * 0.06;
  var ringMid  = smoothMid  * ringMidGain  - smoothBass * 0.14 - smoothTreb * 0.07;
  var ringTreb = smoothTreb * ringTrebleGain - smoothMid * 0.10 - smoothBass * 0.05;
  bass   = Math.pow(clamp01((ringBass - 0.050) / 0.58), 0.72) * fx.intensity;
  mid    = Math.pow(clamp01((ringMid  - 0.045) / 0.46), 0.78) * fx.intensity;
  treble = Math.pow(clamp01((ringTreb - 0.030) / 0.34), 0.84) * fx.intensity;
  if (wallpaperAudio) {          // 星河上限最保守
    bass = Math.min(bass, 0.46*fx.intensity); mid = Math.min(mid, 0.40*fx.intensity);
    treble = Math.min(treble, 0.36*fx.intensity); beatPulse *= 0.34;
  } else if (authoredParticles) {
    bass = Math.min(bass, 0.72*fx.intensity); mid = Math.min(mid, 0.62*fx.intensity);
    treble = Math.min(treble, 0.58*fx.intensity); beatPulse *= 0.72;
  }
}
uniforms.uBass.value   = bass;
uniforms.uMid.value    = mid;
uniforms.uTreble.value = treble;
uniforms.uBeat.value   = beatPulse;
uniforms.uEnergy.value = audioEnergy;
```

要点：
- 上限固定：三频段分别封顶 0.90 / 0.72 / 0.62，再乘 `fx.intensity`（用户强度滑块，默认 0.85）。
- `fx.preset >= 4` 的「软膝」重映射：先去底噪（0.050 / 0.045 / 0.030），再除满量程（0.58 / 0.46 / 0.34），clamp 后开 0.72 / 0.78 / 0.84 次幂——**幂 < 1 抬升小信号**，让安静段落也有动静；同时减去其它频段串扰（正交化）。
- 低频优先感：`bass` 额外叠加 `beatPulse * 0.18`；`audioEnergy` 取 `max(平滑能量, beatPulse*0.30)`。
- 黑胶转速（`:572-574`）：
  ```js
  var vinylSpeedMul = isFinite(fx.speed) ? Math.max(0.05, fx.speed) : 1;
  var vinylSpinSpeed = (0.40 + smoothBass * 0.09) * vinylSpeedMul;
  uniforms.uVinylSpin.value = (uniforms.uVinylSpin.value + dt * vinylSpinSpeed) % (Math.PI * 2);
  ```
  即转速 = `0.40 + 0.09*smoothBass` rad/s（乘用户 speed 倍率），低频越快转。

**离线 stem 分析**（`public/js/modules/03-beat/01-audio-beat-analysis.js`）：把音轨拆成 `low / body / vocal / snap` 四条 PCM，各自算逐帧能量与 onset；归一化基准取**该曲自身分位数**而不是固定阈值：

```js
var bodyRef  = Math.max(0.0008, percentile(bodyEnergy, 0.86));
var vocalRef = Math.max(0.0008, percentile(vocalEnergy, 0.86));
var snapRef  = Math.max(0.0008, percentile(snapEnergy, 0.86));
var bodyOnsetRef  = Math.max(0.00025, percentile(bodyOnset, 0.88));
var bodyTone = Math.min(2.2, bandAt(bodyEnergy, sf) / bodyRef);   // 音色
var bodyRise = Math.min(2.6, (bodyOnset[sf] || 0) / bodyOnsetRef); // 起音
var drumRise = lowRise * 0.52 + bodyRise * 0.42 + snapRise * 0.08;
var drumTone = lowTone * 0.24 + bodyTone * 0.22 + snapTone * 0.05;
var vocalLeak = Math.max(0, vocalRise + vocalTone * 0.30 - (lowRise + bodyRise) * 0.54 - 0.18);
return Math.max(0, drumRise + drumTone - vocalLeak * 0.18);        // 去人声泄漏的鼓点强度
```

**实时监视器**（`03-beat/06-sonic-audio-monitor.js`）：输出 `bands = { lowDrive, lowDominance, kickSub, body, vocal, snap }`，拍点判定（`:341-380`）：

```js
var vocalMask = bands ? (bands.vocal * 0.62 + bands.snap * 0.16) : 0;
var drumGate = lowGate > 0.045 && (lowDominance > 0.78 || lowGate > vocalMask * 1.04 || bands.kickSub > 0.085);
var kickLevel = Math.max(windowLevels[activeWindowIndex], bands.lowDrive || 0);
```

对外 `window.stepSonicAudioMonitor` / `getSonicAudioMonitorSnapshot`（`:731-734`），供音域回响等外部预设取值。

### 6.2 Folia（F-L）：`audioBands` + `audioPower` 两个只读通道，无固定频段表

`definition.ts:65-90` 的 `VisualizerSharedProps` 里只有两个音频入口：

```ts
audioPower: MotionValue<number>;
audioBands: AudioBands;
```

`AudioBands` 定义在 `src/types.ts`（与 `beat_this`、`htdemucs` 分析结果同源），各模式自行取用**但不做统一归一化**——面板上的强度旋钮（如 lumiere 的 `audioResponse: 0..2`、diorama 的 `audioReactivity: 0..1.5`）就是各模式自己的映射系数。

**`AudioBands` 的确切形状**（由 M-V 移植层 `12-folia/00-folia-state.js:242-270` 反证）：Folia 的 `audioBands` 是 **5 段 + 一条原始频谱**：

| 字段 | 含义 | 频段 |
|---|---|---|
| `bands.bass` | 低频 | sub/bass |
| `bands.lowMid` | 中低 | low-mid（**Folia 有、Mineradio legacy 三段没有**） |
| `bands.mid` | 中频 | mid |
| `bands.vocal` | 人声 | 人声段，M-V 从 `audioVocal`（200–3000 Hz 归一化）取 |
| `bands.treble` | 高频 | treble |
| `spectrum` | 原始频谱数组 | FFT bins |
| `power` | 总能量 | 对应 M-V 的 `audioEnergy` |
| `beat` | 拍点脉冲 | 对应 M-V 的 `beatPulse` |

M-V 适配层的关键取舍（`00-folia-state.js:244-251` 注释原文）：

```js
/* Folia 的 audioBands 是 5 段（bass/lowMid/mid/vocal/treble）+ 一条原始频谱。
 * 本项目 legacy 三段里没有 lowMid：优先取 sonicBandSmooth.lowMid（11-main-loop 的
 * 七段平滑），没有时用 bass/mid 的几何均值兜底 —— 直接抄 bass 会让音频条中段塌陷。 */
if (!(lowMid > 0)) lowMid = Math.sqrt(Math.max(bass, 0) * Math.max(mid, 0));
```

即：**`lowMid = sqrt(bass × mid)` 的几何均值兜底**，比直接复制 `bass` 更平顺。

**主题契约**（同一文件 `:100-154`，每个模式每帧都读）：`primaryColor / secondaryColor / accentColor / backgroundColor / fontStack / translationFontStack / weight / fontStyle / animationIntensity / wordColors`。默认值：

```js
primaryColor   '#d6f8ff'     secondaryColor '#9cffdf'    accentColor '#eef7ff'
backgroundColor '#05070b'    weight 700（clamp 100-900，取 10 的倍数）
animationIntensity: 'calm' | 'normal' | 'chaotic'      // Folia 主题级动效强度
wordColors: []                                         // M-V 无关键词着色表，交 accentColor 兜底
```

字体类别从实际字体栈猜一次：`/serif|Songti|SimSun|Georgia|宋/` → serif、`/mono|Consolas|Menlo|Mono/` → mono、否则 sans；对应三套译文栈（`foliaTranslationFontStack()`）：

- serif：`"Iowan Old Style", "Noto Serif CJK SC", "Source Han Serif SC", "Songti SC", "STSong", Georgia, serif`
- mono：`Consolas, "IBM Plex Mono", "SFMono-Regular", Menlo, Monaco, "Sarasa Mono SC", "Noto Sans Mono CJK SC", monospace`
- sans：`system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", "Inter", "Helvetica Neue", Arial, "Noto Sans CJK SC", "Source Han Sans SC", "PingFang SC", "Hiragino Sans GB", "Microsoft YaHei", sans-serif`

**歌词行契约**（`:171-214`）：每行 `{ startTime, endTime, fullText, translation, words: [{ text, startTime, endTime }] }`；`endTime` 取下一行 `startTime`，最后一行兜底 **4.8 秒**；词级 `endTime` 缺失时用 `startTime + max(0.08, w.d)`（无 `d` 则 0.24）；当前行判定容差 **0.05 秒**（`:235` `lines[i].startTime <= time + 0.05`）。时钟复用原生歌词时间轴（含校时偏移）。

另有历史模式线索：`00-folia-state.js:41-43` 注释提到「棱镜、星潮已移除」，即 Folia 曾经还有 `prism`/`starTide` 一类模式，现已被裁掉。此外每个模式可以声明 `beatEffects` 自己驱动：

- `sonnet`：`beat_this` 拍点驱动镜头、撕裂与辉光（`sonnetBeatFx.ts`）。
- `diorama`：`beat_this` 拍点生成粒子涟漪与呼吸（`dioramaBeatRipples.ts`），`beatEffects` 读 `'beats'` → 共享 `beatImpact` / `downbeatImpact` 信号。
- `pendolo`：读 `htdemucs` 的鼓 stem（`services/analysis/drumHits.ts`），`beatEffects` 读 `'drums'`。
- `nebbia`：`source: 'stems'` 双效果——雨点随人声包络（`analysis/vocalEnvelope.ts`）、颠簸随底鼓（`nebbiaDrumBumps.ts`）；另有水母/海草随 `beat_this`。
- `tempera`：墨点随拍扩散（「墨染奥行」）。

性能开关：只播当前在屏效果所读的模型才跑（`beatClockTargets.ts`，`definition.ts:249-255`）。

### 6.3 本地 lite：WebAudio `AnalyserNode` 直读

`viz.js:183-186`：

```js
attachAnalyser(analyser) {
  this.analyser = analyser;
  if (analyser) this.freq = new Uint8Array(analyser.frequencyBinCount);
}
```

每个模式按 `band` 字段（`Math.random()` 分配，`:136`）从 `freq` 取自己的一段；`glviz2.js` 的「八频段抬升」即把 `freq` 切成 8 段做立方体地形高度。

---

## 7. 共有 / 独有对照矩阵

| 模式 | M-P | M-V | F-L | L-L | 结论 |
|---|---|---|---|---|---|
| 镜台 `diorama` | — | 有（`12-folia/0f-folia-mode-diorama.js` 167 411 B） | 有（`diorama/`，three.js） | 有（Canvas2D + WebGL） | **Folia 系共有**：M-V 与 F-L 同源，L-L 是其 Canvas2D 轻量复刻 |
| 雾笺 `nebbia` | — | 有（`12-folia`，另 `folia-mods/nebbia/`） | 有（WebGL） | 有（Canvas2D） | **Folia 系共有**，同源 |
| 花火 `hanabi` | — | 有（`folia-mods/hanabi/`） | 有 | 无（仅注释提及） | Folia 系，L-L 未落地 |
| 町景 `machi` | — | 有（`folia-mods/machi/`） | 有 | 无（仅注释提及） | Folia 系，L-L 未落地 |
| 其余 13 个 Folia 模式 | — | 有（`12-folia` 全套） | 有 | 无 | Folia 独有 |
| 13 个 Mineradio 预设 | 有 | 有（原样保留） | — | 部分概念对应（见下） | **Mineradio 独有** |
| `disc/cover/bars/tunnel/nebula/orb/void/lyrics` | — | — | — | 有（三套引擎） | **MVPlayer 独有** |
| 霓虹字卡 `flash` / 流影 `liquid` | — | — | — | 有 | **MVPlayer 独有** |
| 歌词舞台 15 项（5 显示 + 4 译文 + 6 动效） | 有（§4.14） | 有（原样保留） | — | 部分概念对应（Folia 的 `subtitleFontSizes`/逐字动画） | **Mineradio 独有** |
| 星河歌词（420 点粒子） | 有（§4.14-D） | 有 | — | 无 | **Mineradio 独有** |

**跨项目同名 ≠ 同源**（易混点）：

| Mineradio 预设 | 本地 lite 同名模式 | 关系 |
|---|---|---|
| 唱片（预设 4，VINYL RECORD） | `disc`（viz.js） | 概念相近、实现不同：M-P 是 GPU 粒子极坐标贴图（`uVinylSpin` 驱动），L-L 是 Canvas2D 圆盘 + 环形频谱 |
| 星球（预设 2） | `orb` | 同上：M-P 球面参数化 snoise，L-L 球体 + 5 卫星 |
| 隧道（预设 1） | `tunnel` | M-P 是柱面 `aUv` 流（9.0 长度），L-L 是 26 个实体环 |
| 星河（预设 5） | `nebula` | M-P 是 5.65 条极光带 + 尘埃双层，L-L 是 520 星点 |
| 虚空（预设 3） | `void` | M-P 是 `vAlpha=0` 彻底不画，L-L 保留呼吸光团 |
| 音域回响（预设 7/8） | `bars` | M-P 走外部 Wallpaper Engine 工程，L-L 是自写环形柱状频谱 |

**结论**：两个项目的可视化体系互不相干——Mineradio 是「一本封面拆成 GPU 粒子 + 13 个顶点着色器分支」，Folia 是「17 个歌词导演样式 + 6 背景，颜色全部来自主题色」，唯一的技术交集是 **Folia 的 `diorama`/`nebbia` 被 MVPlayer 用 Canvas2D 复刻**（粒子数 576 与 Folia 默认值 `particleDensity: 576` 完全一致，是移植的直接证据）。

---

## 8. 附录

### 8.1 关键文件行号速查

**Mineradio（M-P）**
- 预设元数据与顺序：`public/js/modules/07-fx/00-preset-archive-data.js:2`、`:32`
- **3D 歌词舞台模式**：`public/js/modules/02-visual/08-lyrics-display-modes.js:2-4`（三个枚举）、`:14-36`（行数与槽位偏移）、`:41-130`（滑杆 clamp）、`:131-171`（动效 profile）
- **星河歌词**：`public/js/modules/02-visual/03-lyrics-star-river.js:22`（420 点）、`:48-90`（顶点/片元 shader）、`:114-143`（宽高与不透明度跟随）
- 预设切换装配（图标网格、toast、骷髅残留清理）：`public/js/modules/07-fx/04-preset-grid-uniforms.js:5-14`、`:73-95`
- 粒子几何与全部预设 shader：`public/js/modules/02-visual/00-pointer-cover-particles.js:195`（点贴图）、`:218`（PLANE_SIZE）、`:219`（RIPPLE_MAX）、`:221-222`（GRID/PCOUNT）、`:228-256`（几何）、`:325-370`（uniforms）、`:480-503`（公共前置）、`:506`/`:527`/`:555`/`:576`/`:586`/`:654`/`:728`/`:758`/`:789`/`:823`（预设 0/1/2/3/4/5-8/9/10/11/12）、`:853-897`（交互）、`:900-919`（颜色与亮度）、`:929`（加载形态）
- 分辨率→网格/纹理：`public/js/modules/02-visual/04-visual-settings-persistence.js:41`、`:72`、`:81`
- 骷髅预设：`public/js/modules/02-visual/01-float-skull-backcover.js:2`（`FLOAT_COUNT`）、`:121-131`（模型常数）、`:203`（资产→几何）、`:274-405`（程序化五官）、`:411`（点云材质）、`:533`（残留清理）、`:571`（呼吸）、`:589`（电影运镜）、`:691`（`BACK_COVER_COUNT`）
- 预设 7/8 的面板参数面：`public/index.html:476-575`（音域地形/音域频谱/音域配色/漂浮方块）、`:577-620`（音域回响·WE）
- 3D 歌词星河：`public/js/modules/02-visual/03-lyrics-star-river.js:20-60`（`count = 420`、5 lane、`uColorA` 混 `#9cffdf` 0.42、`uColorB` 混 `#fff7d2` 0.44）
- 音频：`public/js/modules/11-main-loop.js:536-564`、`:572-574`、`:585-587`；`03-beat/01-audio-beat-analysis.js:121-155`；`03-beat/06-sonic-audio-monitor.js:341-380`、`:731-734`
- 依赖：`public/index.html:12-14`（`vendor/three.r128.min.js`、`vendor/music-tempo.min.js`、`vendor/gsap.min.js`）

**Mineradio-Vision（M-V）**
- Folia 注册表与模式契约：`public/js/modules/12-folia/01-folia-mode-registry.js`（`registerFoliaMode`、`listFoliaModes`、`registerFoliaBackground`、`ctx` 契约注释）
- 面板：`12-folia/04-folia-panel.js:30-76`（模式/背景网格）、`:83-118`（状态同步）
- 世界运行时：`12-folia/03-folia-world-runtime.js`（每帧构造 `ctx = { now, dt, time, index, lines, theme, audio, paused, showText, showTranslation, fontScale }`）

**Folia（F-L）**
- 契约：`src/components/visualizer/definition.ts:65-134`（props）、`:177-270`（注册项）
- 注册表：`src/components/visualizer/registry.tsx:15`（glob 自动发现）、`:48`（清单自检）、`:60-75`（label/preview seed）
- 模式清单权威：`src/types/visualizerModes.ts`（`BUILTIN_VISUALIZER_MODES`、`DEFAULT_VISUALIZER_MODE`）
- 默认值：`src/types.ts:483`（classic）、`:501`（cadenza）、`:519`（partita）、`:540`（fume）、`:571`（claddagh）、`:593`（cappella）、`:607`（tilt）、`:642`（pendolo）、`:697`（sonnet）、`:864`（tempera）、`:957`（lumiere）、`:1082`（diorama）、`:1282`（monet）
- 中文名：`src/i18n/locales/zh-CN.ts:1191-1207`
- 背景类型：`src/types.ts:1105-1120`

**本地 lite（L-L）**
- 引擎入口：`public/js/viz.js:6`/`:27`/`:102`/`:125-164`/`:183`；`glviz.js:6`/`:487`/`:808-826`；`glviz2.js:7`/`:43`/`:85`
- Folia：`public/js/folia.js:86`/`:120`/`:963`/`:978-1001`；`folia-modes.js:12-53`（工具）/`:57`（基类）/`:152`/`:349`/`:674`/`:903`/`:1127-1146`；`folia-gl.js:1136`

### 8.2 `folia-modes.js` 公共工具（4 个自研/复刻模式共用）

```js
const launch = (p) => (p <= 0 ? 0 : p >= 1 ? 1 + 2 * (p - 1) : p * p * p * (2 - p));   // :18
const hash1 = (n) => { const x = Math.sin(n * 127.1 + 311.7) * 43758.5453; return x - Math.floor(x); }; // :24
const FONT_STACK = '"PingFang SC","Microsoft YaHei","Segoe UI",system-ui,sans-serif';   // :53
```

`easeOutCubic = 1-(1-p)^3`（`:15`）、`easeSeptic = 1-(1-p)^7`（`:16`）；`hash32` 为 FNV-1a（2166136261 / 16777619）；`hexToRgb` 非法值 fallback `[127,216,255]`；基类 `ModeBase` 默认 `accent = '#7fd8ff'`、`secondary = '#8b7cf6'`（`:57`）。

### 8.3 复现这些结论用的抓取方式

```powershell
# 上游 raw（本机无 git，用 curl）
curl.exe -sfSL -o out.js "https://raw.githubusercontent.com/XxHuberrr/Mineradio-paused/main/public/js/modules/02-visual/00-pointer-cover-particles.js"
curl.exe -sfSL -o entry.tsx "https://raw.githubusercontent.com/chthollyphile/folia-major/main/src/components/visualizer/diorama/entry.tsx"
# GitHub API（列目录）
# https://api.github.com/repos/<owner>/<repo>/git/trees/main?recursive=1
```

注意：`Invoke-WebRequest` 需加 `-UseBasicParsing`；大 JSON 不要整块回显（会撑爆终端）。

**2026-11-14 实测更稳的通道（raw 频繁 `Connection reset`）**：

```powershell
# 1) jsDelivr 镜像（实测唯一稳定；jsDelivr 对个别文件返 403）
curl.exe -sfSL -o 00-folia-state.js "https://cdn.jsdelivr.net/gh/moli-lihuashi/Mineradio-Vision@main/public/js/modules/12-folia/00-folia-state.js"
# 2) 403 时换 fastly 同路径
curl.exe -sfSL -o 0k-folia-mode-lumiere-stage.js "https://fastly.jsdelivr.net/gh/moli-lihuashi/Mineradio-Vision@main/public/js/modules/12-folia/0k-folia-mode-lumiere-stage.js"
# 3) 大文件（>100 KB）常被截断，用 -C - 断点续传 + 循环重试直到字节数达标
curl.exe -sfSL --max-time 140 -C - -o 0f-folia-mode-diorama.js "https://fastly.jsdelivr.net/gh/moli-lihuashi/Mineradio-Vision@main/public/js/modules/12-folia/0f-folia-mode-diorama.js"
```

### 8.4 缺口与待补

1. **预设 7「Sonic-Topography」仍无实现源码**：M-P 仓库内只有调用点（`11-main-loop.js:585` 的 `isActive(fx)`、`:652-653` 的 `update(dt, …)`、`04-preset-grid-uniforms.js` 的 `onPresetChange`）。已通过面板补齐它的**完整参数面**（§4.8：13 个频段/形变滑块 + 4 色默认值 + 漂浮方块 5 参数），但顶点/片元数学不可得——`public/index.html` 内也无内联实现，推测在未列入 tree 的构建产物里。
2. **预设 8「Sonic Workshop」确认是外部压缩工程**：`public/vendor/sonic-workshop/bundle/index-Z-j1MQ-r.js` 不可读；已通过面板补齐 4 个滑块 + 6 路颜色默认值（§4.9）与桥接文件构成，算法不可得。
3. **预设 6「安魂」已补全**（§4.7）：程序化点云 + 三层粒子（骷髅本体 52 416 点 / 漂浮 1300 / 背封面 3000）、`gl_PointSize` 与下颌/振幅/闪光的原文公式、书架构图与电影运镜常数均已记录。剩 `.bin` 点云本身的采样算法（离线减面工具）不可得。
4. **Folia 各模式的内部算法**：F-L 单个模式是多文件工程（sonnet 101 个文件、tempera 60+、lumiere 70+）。本文档已通过 **§3.0** 把 M-V 移植源码（`12-folia/*.js`）里的核心几何/运动公式与常数逐条提取出来（字号公式、哈希随机、关键帧、包络、分块算法、角度外插等），并按 §3.1–3.15 给出 F-L 侧 tuning 默认值；**仍缺**的只有 sonnet（源码未取到）与 MG 镜头的逐镜头几何参数（如 sonnet 的 9 组 MG 变体内部构图）。
5. **M-V 的 `12-folia` 是 JS 移植**，与 F-L 的 TS 实现逐文件对应（`0f-folia-mode-diorama.js` ↔ `diorama/`），但其 Canvas 层是自绘而非 Pixi，性能特性不同。
6. **M-V 模式注册值已取 16/17**：`registerFoliaMode(id, {name, desc, order})` 的 name/desc/order 已逐条核对（见 §3 头表），全部与 F-L 一致；仅 `sonnet`（`0g-folia-mode-sonnet.js`，254 993 B）因 CDN 反复断连未取到注册行。`folia-mods/{hanabi,machi,nebbia}/mod.json` 三份已取全文，字段与 mod 体系 order（460/470/480）记入 §0/§3。
7. **M-V 的 `12-folia` 里 `0h-folia-mode-tempera.js` 只是「节目编排层」**（文件头注释「把歌词编译成 seek-safe 的确定性时间轴」），真正注册在 `0i-folia-mode-tempera-stage.js`；同理 lumiere 的注册在 `0k-folia-mode-lumiere-stage.js`。按文件名找注册行时要注意这类 `*-stage.js` 分层。
8. **6 种 Folia 背景已全部取到并写入 §3.16**：`12-folia/01a-sora(16 030 B) / 01b-common(18 227) / 01c-latent(56 496) / 01d-monet(44 664) / 01f-nomand(97 431) / 01g-url(13 302)`，每个文件头都写了「必须照抄的判据」，其数量、公式、配色与音频映射已逐条摘录。仍未取的是 `01e-folia-bg-noise-texture.js`（24 259 B，被 nomand 引用）与 `0l-folia-tuning-panel.js` / `0l1-folia-mode-panels.js` 的面板实现（只影响面板 UI，不影响画面算法）。
9. **M-P 的 3D 歌词舞台已补进 §4.14**（`02-visual/08-lyrics-display-modes.js` 全 171 行已读完，5 显示模式 / 4 译文档位 / 6 动效风格 / 全部滑杆范围与 `lyricMotionProfile` 参数表均为原文），星河歌词 `02-visual/03-lyrics-star-river.js` 的 420 点 shader 与跟随逻辑也已摘录。**仍缺**的是真正的渲染层 `02-visual/14-stage-lyrics-rendering.js`（154 424 B）——它把 profile 里的 `enter/exit/slide/sweep/shimmer` 逐一用起来并做 3D 网格/描边/遮罩，本文档只给了参数语义，没给逐行实现；同批未读的还有 `10-lyrics-mask-textures.js`(42 012 B)、`13-lyrics-mesh-build.js`(25 153 B)、`11-lyrics-shaders.js`(7 869 B)。


