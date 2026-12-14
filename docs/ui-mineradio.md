# Mineradio UI 规格文档（GDI+ 复刻用）

> 调研对象：**Mineradio**（Windows 桌面沉浸式音乐播放器，Electron）
> 调研日期：2026-11-14
> 证据等级：**一手源码**（作者公开仓库，CSS 436 KB / HTML 129 KB 实读）
> 复刻目标：原生 Windows 播放器，用 GDI+ 手绘同等视觉

---

## 0. 调研结论（先读这一段）

### 0.1 找到了，而且是真开源

| 项目 | 地址 | 说明 |
|---|---|---|
| 上游主仓库 | <https://github.com/XxHuberrr/Mineradio-paused> | 原名 `Mineradio`，v2.2.0 为最后正式版，作者 2026-09 宣布**长期停更**；GPL-3.0 |
| 官网 | <https://mineradio.cn/> | 下载页 <https://mineradio.cn/download.html> |
| 活跃二创 | <https://github.com/moli-lihuashi/Mineradio-Vision> | fork，v3.3.0，仍在维护（加了液态玻璃/桌面歌词） |
| 本地化二创 | <https://github.com/oirge/Mineradio> | 基于 Mineradio + Folia 的纯本地播放器 |

**本次抠 token 使用的源码文件**（均从 `XxHuberrr/Mineradio-paused` master 分支取）：

- `public/css/index.css` — 18,576 行，436 KB，全部样式与设计 token
- `public/index.html` — 1,932 行，DOM 结构与 SVG 滤镜定义
- `public/js/modules/00-state/04-fx-defaults.js` — 视觉参数默认值（色值来源）
- `docs/GLASS_SVG_TEXTURE.md` — 作者亲自写的「液态玻璃」基线规范（最关键的一份文档）
- `docs/3D_PLAYLIST_SHELF_MEMORY.md` — 3D 歌单架的交互/层级边界

技术栈：**Electron + 原生 JavaScript（无 React/Vue）+ Three.js r128 + GSAP**。样式是手写 CSS + CSS 变量，没有 Tailwind / SCSS，所以下面所有值都是「最终生效值」，可直接抄。

### 0.2 三个必须纠正的常见误判

复刻前先记住这三条，否则骨架会做歪：

1. **没有左侧导航栏。** 不是「64 px 贴左图标列」那种结构。整个程序是一个全屏画布，所有 UI 都是 `position: fixed` 的**浮动玻璃层**，默认几乎全部隐藏，靠鼠标靠近边缘 / 悬停 / 右键才「peek」浮现。
2. **没有圆形旋转唱片。** 封面区域是 WebGL 实时粒子重建（把封面图采样成 3D 点云，随节拍运镜），不是一个圆盘在转。CSS 里出现的 `rotate(360deg)` 全部是加载圈/图标旋转，不是唱片。
3. **主色不是霓虹紫/赛博蓝。** 强调色是**白色为主**（`--fc-accent: #FFFFFF`），辅以**香槟金 `#f4d28a`** 和**青绿 `#00f5d4`**，再配一条**青蓝歌词辉光 `#8fe9ff / #73a7ff`**。整体是「黑底 + 银白 UI + 一点点暖金/青绿点缀」。

---

## 1. 整体布局骨架

### 1.1 图层栈（z-index 从低到高）

```
z 0    #custom-bg / #wallpaper-engine-layer   自定义视频/图片/WE 壁纸（可选）
z 1    #album-bg       封面主色的柔化大色块（背景氛围）
z 1    #canvas-container  Three.js 粒子封面画布（视觉主体）
z 3    #hint          居中英文提示（"SCROLL TO BROWSE" 之类）
z 4    #empty-home     首页仪表盘（每日推荐/继续听/我的歌单）
z 6    #bottom-bar     底部播放条（悬浮胶囊）
z 6    #thumb-wrap     左下角小封面 + 曲目信息
z 10   #search-area    顶部居中的搜索框（从屏幕外滑下）
z 10   #top-right      右上角圆形工具按钮组
z 17   #playlist-panel 左侧歌单/队列面板
z 300  #splash         启动页（最后退出）
```

### 1.2 全屏示意图（1920×1080 参考）

```
┌──────────────────────────────────────────────────────────────────────────┐
│                                                    (●)(●)(●)(●)  ← 右上 │
│  z10 #top-right: top 24 / right 24, gap 10, 按钮 44×44 圆形              │
│                                                                          │
│            ┌──────────────────────────────┐                              │
│            │ ⌕ 搜索歌曲、歌手...          │  ← z10 #search-box           │
│            └──────────────────────────────┘     top 24 (peek 时)        │
│              (All)(NE)(QQ)(KG)(QS)(Podcast)      58h / 圆角 22 / 宽      │
│                                                    min(520,58vw)          │
│  ┌─────────────┐                                                         │
│  │ 歌单面板     │         ████████████████████████████                    │
│  │ z17 340×可变 │         █  3D 粒子封面 / 歌词舞台  █  ← 视觉主体        │
│  │ top 78       │         █  (canvas，无边框，占满)  █                    │
│  │ left 32      │         ████████████████████████████                    │
│  │ 圆角 20      │                                                         │
│  └─────────────┘                                                         │
│                                                                          │
│ ┌────┐                                                                   │
│ │封面│ 曲名                                                              │
│ └────┘ 艺人   ← z6 #thumb-wrap: left 24 / bottom 24, 封面 64×64 r8       │
│                                                                          │
│      ┌──────────────────────────────────────────────────────┐            │
│      │ ────────────────────────────────────────────────────  │ 进度 4px   │
│      │ [封面] 曲名 / 艺人      ⏮ ▶(58) ⏭    ♪ ♥ ⋯  12:34   │ 62px 行    │
│      └──────────────────────────────────────────────────────┘            │
│        ↑ z6 #bottom-bar: 居中, bottom 16, 宽 min(1120, 100vw-72)         │
│          圆角 50, 半透明黑玻璃, 双内发光边                                  │
└──────────────────────────────────────────────────────────────────────────┘
```

### 1.3 各区域精确几何

| 区域 | 选择器 | 定位 / 尺寸 | 关键样式 |
|---|---|---|---|
| 底部播放条 | `#bottom-bar` | `fixed; bottom:16px; left:50%; translateX(-50%)`<br>宽 `min(1120px, calc(100vw - clamp(20px,5vw,72px)))`<br>`padding: clamp(8px,1.2vw,11px) clamp(12px,2.2vw,24px) clamp(10px,1.35vw,14px)`<br>`flex-column; align-items:center; gap:10px` | 圆角 **50px**，背景 `rgba(0,0,0,.10)`，`backdrop-filter: blur(12px) saturate(1.8) brightness(1.16)`，可见态 `opacity:.91` |
| 顶部搜索 | `#search-area` | `fixed; top:-76px`（隐藏）→ `top:24px`（`.peek`）<br>`left:50%; translateX(-50%)`，`gap:12px` | 过渡 `.45s cubic-bezier(.2,.7,.2,1)` |
| 搜索输入框 | `#search-box` | 高 **58px**，宽 `min(520px, 58vw)`，`padding: 0 20px` | 圆角 **22px** |
| 搜索模式条 | `.search-mode-tabs` | `width:max-content; padding:3px; gap:4px; margin-top:8px` | 圆角 999px（胶囊） |
| 右上工具组 | `#top-right` | `fixed; top:24px; right:24px; gap:10px` | 单个 `.icon-btn` **44×44** 圆形 |
| 左下小封面 | `#thumb-wrap` | `fixed; left:24px; bottom:24px`，`gap:14px` | 封面 **64×64**，圆角 8px |
| 首页仪表盘 | `#empty-home` | `fixed; top:158px; bottom:58px; left:50%; translateX(-50%)`<br>宽 `min(1240px, calc(100vw - 72px))` | 两列 grid：`minmax(370px,.94fr) minmax(520px,1.06fr)`，`gap:14px` |
| 歌单/队列面板 | `#playlist-panel` | `fixed; top:78px; left:32px; width:340px`<br>`max-height: calc(100vh - 120px)`，`padding:18px` | 圆角 20px；全屏时宽 `clamp(340px,21vw,430px)` |

### 1.4 三种界面状态

| 状态 | 触发 | 可见元素 |
|---|---|---|
| **空场 Home** | 未播放 / 点主页 | `#empty-home` 仪表盘（英雄卡 + 推荐网格）、搜索、右上按钮；播放条隐藏 |
| **播放舞台** | 开始播放 | `#canvas-container` 粒子封面 + 舞台歌词 + 底部播放条；Home 淡出（`.72s`） |
| **歌单架** | 右键 / 悬停右侧热区 | 3D 卡片侧栏从右侧浮出，视角 -15° 侧倾；打开期间抑制底部播放条热区 |

---

## 2. 设计 token

### 2.1 中性色阶（`--fc-*`，`:root` 实测）

| 变量 | 值 | 用途 |
|---|---|---|
| `--fc-bg` | `#08090B` | 应用底色（近黑，略偏蓝） |
| `--fc-paper` | `#0E1014` | 卡片/面板底色 |
| `--fc-ink` | `#E8ECEF` | 主文字（冷白） |
| `--fc-ink-2` | `#D2D7DC` | 次级文字 |
| `--fc-muted` | `#8A9099` | 弱文字 |
| `--fc-hair` | `#1A1D22` | 一级分割线 |
| `--fc-hair-2` | `#262A31` | 二级分割线 |
| `--fc-accent` | `#FFFFFF` | **主强调色 = 纯白** |
| `--fc-accent-rgb` | `255, 255, 255` | 用于 `rgba()` 拼装 |
| `--fc-blue` | `#2442ff` | 冷蓝强调（少量） |
| `--fc-warm` | `#f8f4ee` | 暖白（纸质感） |

**实际文字色更常用 CSS 里的白 + alpha**（比 token 更准）：

| 层级 | 实际值 | 出现位置 |
|---|---|---|
| 标题 | `rgba(255,255,255,.92)` | `.control-title` 13.5px/700 |
| 正文次 | `rgba(255,255,255,.50)` | `#time-display` 12px |
| 艺人/说明 | `rgba(255,255,255,.45)` | `#thumb-artist` 11px/300 |
| 图标 | `rgba(255,255,255,.70)` | `.ctrl-btn` |
| 弱/装饰 | `rgba(255,255,255,.18)` | `#hint` 居中提示 |
| 搜索占位/图标 | `rgba(255,255,255,.30)` | `#search-icon` |

### 2.2 强调色系（三套并存，别混用）

| 系 | 值 | 用在 |
|---|---|---|
| **白（主 UI）** | `#FFFFFF` | 播放条控件、进度填充、边框高光、focus ring |
| **香槟金** | `#f4d28a` / 深 `#9a6f2c` | 激活态图标（`.icon-btn.active`）、首页图标、悬停文字 `#fff0bf` |
| **青绿** | `#00f5d4`（`--home-accent`，rgb `0,245,212`） | 搜索聚焦边框、上传按钮、首页 hero/卡片描边、玻璃边框 |
| **青蓝（歌词/视觉）** | `#8fe9ff` / `#73a7ff` / `#9cffdf` / `#9db8cf` | 歌词渐变与辉光、视觉图标、本地源标记 |

平台来源色：网易 `#d95b67`、QQ `#00F5D4`、汽水 `#45d68f`、Spotify `#1ed760`、本地 `#9db8cf`。

歌词默认值（`fxDefaults`）：文字 `#7ec8d8`、高亮 `#fff0b8`、辉光 `#9db8cf`；v1.1.0 发行说明另给了默认预设 **高亮 `#fac900`、发光 `#008aff`**（金色高亮 + 宝蓝辉光，二选一按你喜好）。

### 2.3 玻璃材质（这是 Mineradio 的灵魂，必须精确）

**A. 播放条 / 搜索框 / 主按钮（"saved glass"）**

```css
--saved-panel-glass-bg:     rgba(0, 0, 0, .10);
--saved-panel-glass-filter: blur(12px) saturate(1.8) brightness(1.16);
--saved-panel-glass-radius: 50px;
--saved-panel-glass-shadow:
  inset 0 0 2px 1px rgba(255,255,255,.35),      /* 内 1px 高光边 */
  inset 0 0 10px 4px rgba(255,255,255,.15),     /* 内柔光晕   */
  0 4px 16px  rgba(17,17,26,.05),               /* 外部五段递减投影 */
  0 8px 24px  rgba(17,17,26,.05),
  0 16px 56px rgba(17,17,26,.05),
  inset 0 4px 16px  rgba(17,17,26,.05),
  inset 0 8px 24px  rgba(17,17,26,.05),
  inset 0 16px 56px rgba(17,17,26,.05);

/* 小按钮版 */
--saved-button-glass-shadow:
  inset 0 0 2px 1px rgba(255,255,255,.34),
  inset 0 0 10px 4px rgba(255,255,255,.13),
  0 10px 30px rgba(0,0,0,.18);
--saved-button-glass-hover-bg: rgba(255,255,255,.055);
```

**B. 面板级玻璃（搜索结果 / 首页卡 / 弹窗，全局统一）**

```css
--panel-glass-filter: blur(22px) saturate(1.22) brightness(1.04);
--panel-glass-bg:
  radial-gradient(circle at 16% 0%, rgba(255,255,255,.10), transparent 34%),
  radial-gradient(circle at 88% 8%, rgba(0,245,212,.12), transparent 36%),
  linear-gradient(145deg, rgba(0,245,212,.115), rgba(12,13,18,.70) 42%, rgba(2,3,5,.66));
--panel-glass-shadow:
  0 24px 78px rgba(0,0,0,.44),
  0 0 0 1px rgba(255,255,255,.045),
  inset 0 1px 0 rgba(255,255,255,.18),
  inset 0 -18px 42px rgba(0,0,0,.16);
```

**C. 各组件实际模糊强度一览**

| 组件 | blur | saturate | brightness | 说明 |
|---|---|---|---|---|
| 底部播放条 / 播放按钮 | `12px` | `1.8` | `1.16` | 有 SVG 色散时改用 `url(#filter) saturate(1)` |
| 搜索框 | `34px` | `1.34` | `1.08` | 聚焦时边框转 `rgba(255,255,255,.50)` |
| 搜索结果面板 | `34px` | `1.34` | `1.08` | 圆角 18px |
| 面板通用 | `22px` | `1.22` | `1.04` | — |
| 首页 hero | `30px` | `1.16` | — | 圆角 28px |
| 歌单卡片 | `24px` | `1.12` | — | 圆角 22px |
| 歌单/队列面板 | `40px` | `1.4` | — | 圆角 20px，背景 `rgba(12,12,18,.42)` |
| 右上圆形按钮 | `20px` | — | — | 44×44 |

### 2.4 圆角体系

| 半径 | 用途 |
|---|---|
| `999px` | 胶囊：模式 tab、进度条轨道、滚动条 |
| `50px` | 底部播放条、搜索框玻璃面板 |
| `28px` | 首页 hero 卡 |
| `22px` | 首页卡片、搜索输入框 |
| `20px` | 歌单/队列面板 |
| `18px` | 搜索结果面板 |
| `14px` | 搜索结果（默认态） |
| `12px` | 播放条内封面、桌面提示卡 |
| `11px` | 播放条控件按钮 |
| `8px` | 左下角 64px 封面 |
| `4px` / `3px` | 音源标签、VIP 角标 |

### 2.5 间距栅格

基准 `4px`，实际常用值：`3、4、5、6、8、10、12、13、14、17、18、22、24、28`。

- 控件间距 `gap: 13px`（播放条左侧簇）、`10px`（播放条纵向、右上按钮组）、`12px`（搜索区）
- 面板内边距 `18px`（歌单面板）、`17px`（首页卡）、`28px`（hero）
- 页面安全边距 `24px`（左右上）、`16px`（播放条离底）、`32px`（歌单面板左边）

### 2.6 阴影体系（三层意图）

1. **内高光**（左上 1px 白）：`inset 0 1px 0 rgba(255,255,255,.06~.20)` → 制造玻璃厚度
2. **外投影**（大而淡，多段叠加）：`0 20px 64px rgba(0,0,0,.28)` / `0 24px 78px rgba(0,0,0,.44)`
3. **彩色辉光**（悬浮/焦点）：`0 0 34px color-mix(in srgb, var(--tone-a) 16%, transparent)`、`0 0 18px rgba(178,229,255,.28)`

### 2.7 字体与字号阶梯

```css
--font-sans: "Noto Sans SC","PingFang SC","HarmonyOS Sans SC",
             "Alibaba PuHuiTi","Inter",-apple-system,system-ui,sans-serif;
--font-mono: "JetBrains Mono","Geist Mono","SF Mono",ui-monospace,monospace;
```

> 另外 Google Fonts 还预加载了 `Cinzel Decorative`(700/900)、`UnifrakturCook`(700)、`Inter`(200–700) —— 这是启动页 wordmark 的花体/衬线装饰字体，**正文一律用 Noto Sans SC**。

| 场景 | 字号 | 字重 | 字距 |
|---|---|---|---|
| 舞台歌词 | `clamp(34px, 5.6vw, 76px)` | 700 | `2px` |
| 启动页 wordmark | `clamp(52px, 8.8vw, 112px)` | 720 | `-.055em` |
| 首页分区标题 | `13px` | 760 | `.04em` |
| 曲名（播放条） | `13.5px` | 700 | — |
| 搜索输入 | `13.5px` | — | — |
| 时间戳 | `12px` | — | `.35px` |
| 艺人（播放条/左下） | `11px` | 300 | `.5px` |
| 分区注释 | `11px` | — | — |
| 搜索模式 tab | `10.5px` | 650 | `.7px` |
| 音量数值 / 滑杆标签 | `10px` | — | — |
| 音源角标 | `8px` | — | — |

数字全部启用 `font-variant-numeric: tabular-nums`（等宽数字，跳秒不抖）。

### 2.8 动效曲线与时长

| 用途 | 曲线 | 时长 |
|---|---|---|
| **主进场**（最常用） | `cubic-bezier(.16, 1, .3, 1)` | `.34s ~ .72s` |
| 次级进场 | `cubic-bezier(.22, 1, .36, 1)` | `560ms` |
| 搜索展开 | `cubic-bezier(.2, .7, .2, 1)` | `.45s` |
| 歌词入场 | `cubic-bezier(.16, .84, .32, 1.02)`（轻微过冲） | `900ms` |
| 歌词出场 | `cubic-bezier(.55, 0, .85, .45)`（加速离开） | `700ms` |
| 启动页出场 | `cubic-bezier(.32, 0, .1, 1)` | `620ms` |
| 按钮 hover | `ease` | `.18s` |
| 进度条填充 | `linear` | `.12s` |
| 歌单面板开/关 | `cubic-bezier(.16, 1, .3, 1)` | `280ms` / `180ms` |

`cubic-bezier(.16, 1, .3, 1)` 就是 expo-out：GDI+ 里用 `1 - 2^(-10t)` 近似即可。

---

## 3. 关键组件

### 3.1 底部播放条（全项目最重要的组件）

结构（flex 纵向两行）：

```
#bottom-bar  (圆角 50 胶囊 / 半透明黑玻璃 / 双内发光边)
├── #progress-bar          高 4px，宽 calc(100% - clamp(86px,10vw,156px))，居中
│   ├── #progress-fill     渐变填充 + 16px 辉光
│   └── #progress-thumb    13×13 白球（仅 hover/拖拽时 opacity 1，scale 1）
└── #controls              3 列 grid
    ├── .control-cluster.actions   左：封面 52×52 + 曲名/艺人 + 音质角标
    ├── .control-cluster.transport 中：⏮ ▶ ⏭
    └── .control-cluster.modes     右：播放模式 / 音量 / 更多 / 时间
```

精确值：

| 元素 | 值 |
|---|---|
| 播放条可见态 | `opacity: .91`（**不是全不透明**） |
| 进场 | `translateY(36px) scale(.972)` → `0 / 1`，`.46s cubic-bezier(.16,1,.3,1)` |
| 隐藏 | `translateY(88px) scale(.972)` |
| 三列 grid | `minmax(0,1fr) max-content minmax(0,1fr)`，`gap: clamp(8px,1.7vw,18px)` |
| 簇行高 | `.control-cluster { height: 62px; gap: 13px }` |
| 内封面 | `52×52`，`border-radius: 12px`，阴影 `0 10px 28px rgba(0,0,0,.24), inset 0 1px 0 rgba(255,255,255,.20), inset 0 0 0 1px rgba(255,255,255,.08)` |
| 曲名 | `13.5px / 700 / rgba(255,255,255,.92)`，最大宽 `min(320px,100%)` |
| 艺人 | `11px / 300 / rgba(255,255,255,.45)`，`letter-spacing:.5px` |

### 3.2 进度条

| 状态 | 值 |
|---|---|
| 常态 | 高 **4px**，轨道 `rgba(255,255,255,.095)`，圆角 999px |
| 轨道内阴影 | `inset 0 1px 1px rgba(255,255,255,.12), inset 0 -1px 1px rgba(0,0,0,.20)` |
| hover / 拖拽 | 高 **5px**，轨道 `rgba(255,255,255,.14)`，外发光 `0 0 18px rgba(255,255,255,.10)` |
| 填充 | `linear-gradient(90deg, rgba(255,255,255,.92), rgba(255,255,255,.74))` + `box-shadow: 0 0 16px rgba(255,255,255,.18)` |
| 手柄 | 13×13 圆，`radial-gradient(circle at 34% 28%, #fff 0, #fff 28%, rgba(194,235,255,.86) 74%)`，环 `0 0 0 1px rgba(255,255,255,.34)`，晕 `0 0 18px rgba(178,229,255,.28)`；常态 `scale(.72) opacity 0` → hover `scale(1) opacity 1` |

**要点：手柄默认完全不可见**，只有鼠标在进度条上才出现。这条很关键，否则视觉会变成"圆头滑块播放器"，就俗了。

### 3.3 传输控件

| 控件 | 尺寸 | 样式 |
|---|---|---|
| 普通按钮 `.ctrl-btn` | **36×36** | 透明底，圆角 11px，图标 `21×21`，色 `rgba(255,255,255,.70)`；hover：`color:#fff; background:rgba(255,255,255,.045); translateY(-1px)` |
| 播放键 `#play-btn` | **58×58** | **正圆**，图标 `24×24`；背景 `rgba(0,0,0,.10)` + `blur(12px) saturate(1.8) brightness(1.16)`；内高光同播放条；hover `translateY(-1px) scale(1.012)`；active `scale(.965)` |
| 时间 `#time-display` | 高 36，`min-width:86px` | 12px，`rgba(255,255,255,.50)`，等宽数字 |

### 3.4 封面区域

- **播放条内**：52×52 圆角矩形（r12）。
- **左下角**：64×64 圆角矩形（r8），旁边曲名 13px/500、艺人 11px/300；向左下角对齐，`left:24 bottom:24`。
- **主视觉**：不是图片，是 Three.js 把封面采样成**数万点云**，在 3D 空间随节拍推拉/旋转/抖动（参数：`coverResolution:1.55`、`cinemaShake:.5`、`bloomStrength:.62`）。GDI+ 阶段建议：**用一张模糊放大的封面做底 + 少量漂浮光点**，不做真点云。
- 没有环形光晕环，也**没有黑胶圆盘**。存在的"环"是进度手柄的 1px 环，以及 `.update-ring`（更新按钮一圈 SVG 弧）。

### 3.5 歌词区

**A. 舞台歌词（大字模式）**

```css
.stage-lyric-line{
  font-family: var(--font-sans);
  font-weight: 700;
  font-size: clamp(34px, 5.6vw, 76px);
  letter-spacing: 2px;                 /* 中文加大字距显高级 */
  text-align: center;
  white-space: nowrap;
  max-width: 92vw; padding: 0 24px;
  /* 渐变文字：白 → 青 → 蓝 */
  background: linear-gradient(180deg,
      rgba(246,253,255,1) 0%,
      rgba(168,246,255,1) 55%,
      rgba(126,205,255,1) 100%);
  -webkit-background-clip: text;
  -webkit-text-fill-color: transparent;
  /* 三层青蓝辉光 */
  text-shadow: 0 0 14px rgba(168,246,255,.38),
               0 0 36px rgba(143,233,255,.30),
               0 0 80px rgba(115,167,255,.16);
  filter: drop-shadow(0 4px 22px rgba(143,233,255,.30));
}
```

- **入场动画**：从 `translate3d(-60px,40px,-160px) rotateX(28deg) rotateY(-22deg) scale(.7)` + `blur(14px)` 飞到正面，`900ms cubic-bezier(.16,.84,.32,1.02)`。
- **驻留呼吸**：`5.6s ease-in-out` 循环，位移 ±6px、Z 轴 ±12px、`rotateX 2deg / rotateY 1.5deg`、`scale .99~1.01`。
- **出场**：`translate3d(60px,-40px,-120px) rotateX(-22deg) rotateY(18deg) scale(.78)` + `blur(10px)`，`700ms` 加速离开。
- **上下文行**：默认 `opacity .54`，行距扩散 `1.96` 倍，边缘淡出 `0.32`。
- **是否逐字**：默认**逐行**（`lyricDisplayMode:'cinema'`）。逐字是另一个功能层（`particleLyrics:true`，粒子歌词，WebGL 实现），CSS 里没有逐字卡拉 OK 填充。
- **渲染层级**：歌词在 3D 画布内部（Three.js Mesh），不是 DOM 文本——所以它能跟着封面一起 3D 倾斜。GDI+ 里可用 2D 近似（见第 6 节）。

**B. 桌面歌词**（独立窗口 `public/desktop-lyrics.html`）：默认字号 `1.0`、透明度 `0.92`、垂直位置 `0.76`（屏高 76%）。

### 3.6 搜索框

| 部分 | 值 |
|---|---|
| 容器 | `#search-box` 高 58，圆角 22，`padding:0 20px`，`gap` 内 `<svg>` 图标 17×17 |
| 图标 | `rgba(255,255,255,.30)`，`margin-right:10px`，stroke-width 2 |
| 输入 | 13.5px，色 `#fff`，无边框无背景 |
| 聚焦 | 边框 `rgba(255,255,255,.50)`；背景换成 `--glass-bg-focus`；`translateY(-1px)`；阴影增强 |
| 默认玻璃 | `--glass-bg: linear-gradient(112deg, rgba(72,74,76,.62), rgba(24,27,30,.70) 48%, rgba(8,12,14,.74))`，边框 `rgba(0,245,212,.30)`（**青绿细边**） |
| 模式 tab | 胶囊轨道 `padding:3px; gap:4px; radius:999px; bg rgba(255,255,255,.045); 边框 rgba(255,255,255,.12)`；按钮高 **24px**、`0 12px`、10.5px/650、`letter-spacing .7px`，色 `rgba(255,255,255,.42)` |
| tab 激活 | 文字 `#eafffb`，底 `rgba(0,245,212,.11)`，内描边 `inset 0 0 0 1px rgba(0,245,212,.22)`，辉光 `0 8px 24px rgba(0,245,212,.055)` |
| 结果面板 | `margin-top:8px`，圆角 18，`max-height:360px`，背景 `linear-gradient(145deg, rgba(255,255,255,.11), rgba(18,20,26,.28) 42%, rgba(0,0,0,.18))`，边框 `1px rgba(255,255,255,.12)`（**上边更亮 `.22`**），`blur(34px) saturate(1.34) brightness(1.08)`，滚动条 3px |

**交互要点**：搜索框平时完全在屏幕外（`top:-76px`），鼠标移到顶部 / 按快捷键才滑下；滑下时玻璃质感必须**首帧就带上**（作者专门为此写了预热的 `prepareSearchGlassBeforePeek()`），不允许"先出现空框再加载模糊"。

### 3.7 右上工具按钮

```css
.icon-btn{
  width:44px; height:44px; border-radius:50%;
  border:1px solid rgba(255,255,255,.08);
  background:rgba(255,255,255,.035);
  backdrop-filter:blur(20px);
  color:rgba(255,255,255,.55);
  transition:all .3s;
}
.icon-btn:hover{ background:rgba(255,255,255,.09); border-color:rgba(255,255,255,.18);
                 color:#fff; transform:scale(1.04) }
.icon-btn.active{ color:var(--champagne);                 /* #f4d28a */
                  border-color:rgba(244,210,138,.44);
                  background:rgba(244,210,138,.10) }
```

上传按钮额外带青绿边：`border-color: rgba(0,245,212,.24)`，hover 到 `.50`。

### 3.8 首页卡片（歌单卡片）

```css
.home-card{
  min-height:152px;
  border-radius:22px;
  padding:17px;
  border:1px solid color-mix(in srgb, var(--home-accent) 10%, rgba(255,255,255,.085));
  background:linear-gradient(142deg, rgba(18,21,26,.66), rgba(8,9,13,.76));
  box-shadow:0 20px 64px rgba(0,0,0,.28), inset 0 1px 0 rgba(255,255,255,.060);
  backdrop-filter:blur(24px) saturate(1.12);
  transition:transform .22s cubic-bezier(.16,1,.3,1), ...;
}
.home-card:hover{
  transform:translateY(-3px);
  box-shadow:0 28px 84px rgba(0,0,0,.36),
             0 0 34px color-mix(in srgb, var(--tone-a) 16%, transparent),
             inset 0 1px 0 rgba(255,255,255,.085);
}
```

装饰层（可抄的廉价"高级感"）：

- `::before`：`linear-gradient(118deg, tone-a 22%, transparent 38%, tone-b 16% 74%, transparent)` + **1px 网格线**（`repeating-linear-gradient(90deg, rgba(255,255,255,.035) 0 1px, transparent 1px 38px)`），`opacity .86`
- `::after`：右下角一个小斜条纹装饰条（`38×70`，`repeating-linear-gradient(0deg, ... 0 4px, transparent 4px 10px)`，`skewX(-10deg)`，`opacity .20`）

网格：`.home-grid { grid-template-columns: repeat(2, minmax(0,1fr)); gap:12px }`。

### 3.9 歌单/队列面板

```css
#playlist-panel{
  top:78px; left:32px; width:340px;      /* 全屏时 clamp(340px,21vw,430px) */
  max-height:calc(100vh - 120px);
  padding:18px; border-radius:20px;
  background:rgba(12,12,18,.42);
  border:1px solid rgba(255,255,255,.08);
  backdrop-filter:blur(40px) saturate(1.4);
  box-shadow:0 24px 80px rgba(0,0,0,.45);
  transform:translate3d(calc(-100% - 64px), 0, 0);   /* 完全移出左侧 */
  transition:opacity 280ms cubic-bezier(.16,1,.3,1), transform 280ms ...;
}
#playlist-panel.show{ transform:translate3d(0,0,0) }
```

滚动条：`width:3px`，thumb `rgba(255,255,255,.20)`，圆角 3px。

### 3.10 3D 歌单架（侧栏导航的替代品）

- 形态：一排 **3D 斜置卡片**，默认侧向角度 **-15°**（静态镜头），大小 `0.92`，位置 `offsetX -0.34 / offsetY -0.2 / offsetZ 0.12`，背景不透明度 `.79`。
- 交互：右键右侧唤起；滚轮逐卡滚动，中心卡高亮；选中卡片 `floatMix` 上浮到歌词前面，未选中退到歌词后层；详情页打开时歌词自动降到 `opacity .38` 避让。
- 音效：滚轮切卡时播放合成音效——「清脆、偏 PSP 的机械齿轮咔哒」。
- GDI+ 复刻：用 2D 伪 3D（固定菱形透视 + 逐卡偏移），或直接做成一列竖向卡片 + 轻微透视倾斜。

---

## 4. 视觉特效

### 4.1 液态玻璃（Liquid Glass）— 核心差异点

Mineradio 的玻璃**不是普通毛玻璃**，是带 **RGB 色散 + 边缘折射扭曲**的真实玻璃。作者在 `docs/GLASS_SVG_TEXTURE.md` 里冻结了参数（原话：不要随意重写核心质感）。

三层叠加：

1. **底色**：`rgba(0,0,0,.10)`（10% 黑，压暗但不遮死）
2. **背景处理**：`backdrop-filter: blur(12px) saturate(1.8) brightness(1.16)`（提饱和 + 提亮，让壁纸/封面色透出来更艳）
3. **SVG 位移滤镜**（有 GPU 时启用）：

```
feDisplacementMap
  R 通道 scale = 180
  G 通道 scale = 170
  B 通道 scale = 160
  dx = -90, dy = 0        ← 三通道共同对齐中心
  混合模式 screen
  最后 feGaussianBlur stdDeviation = 0.5
filter 区域: x=-12% y=-28% width=124% height=156%
```

4. **位移贴图**的生成（决定了"水波"形状）：`borderWidth = 0.07`，`edge = min(W,H) * borderWidth * 0.5`；
   - 红通道：`linearGradient x1=100% → x2=0%`，`#0000 → red`
   - 蓝通道：`linearGradient y1=0% → y2=100%`，`#0000 → blue`
   - 蓝层 `mix-blend-mode: difference`
   - 内嵌一个 `blur(11px)` 的中灰矩形（`hsl(0 0% 50%)`）做平坦区

用户明确否决过：「普通毛玻璃，没有扭曲质感」「中间糊成一团的毛玻璃」「大面积白色渐变扫过去的廉价质感」。所以**宁可少一点模糊，也要保住边缘那一圈歪折和色差**。

### 4.2 噪点纹理

```css
.splash-bg-noise{
  opacity:.038;              /* 极淡 */
  background-image:url("data:image/svg+xml,%3Csvg viewBox='0 0 180 180' ...%3E
     %3CfeTurbulence type='fractalNoise' baseFrequency='.9' numOctaves='2' stitchTiles='stitch'/%3E
     %3CfeColorMatrix type='saturate' values='0'/%3E ...");
  background-size:180px 180px;
  mix-blend-mode:screen;
}
```

即：180×180 平铺的**灰阶分形噪声**，`screen` 混合，`opacity 3.8%`。作用只是消掉渐变的塑料感，几乎看不见但一拿掉就"假"。

### 4.3 辉光层级

| 对象 | 辉光 |
|---|---|
| 歌词 | 三层 `text-shadow`（14px/36px/80px）+ `drop-shadow(4px 22px)`，青蓝系 |
| 进度填充 | `0 0 16px rgba(255,255,255,.18)` |
| 进度手柄 | `0 0 18px rgba(178,229,255,.28)` |
| 播放键 hover | `0 0 18px rgba(255,255,255,.10)` |
| 卡片 hover | `0 0 34px tone-a 16%` |
| 搜索聚焦 | 边框发光 + 玻璃更亮 |
| 粒子 | `bloomStrength .62`（WebGL 后处理） |

规律：**辉光只在 hover / 活跃 / 唱词时出现，静止状态一律不发光**。这是"高级 vs 廉价"的分水岭。

### 4.4 渐变边框与内高光

- 边框用 `border: 1px solid color-mix(in srgb, var(--home-accent) 10%, rgba(255,255,255,.085))` —— 一条几乎看不出青色的白线。
- 内高光统一 `inset 0 1px 0 rgba(255,255,255,.06~.20)`，且**上边亮、下边暗**：`inset 0 -18px 42px rgba(0,0,0,.16)`。
- 不用 `border-image` / 双色渐变描边，靠"白线 + 内高光 + 外辉光"三件套营造厚度。

### 4.5 3D 入场与呼吸

标签入场姿态（`lyr-in`）：`translate3d(-60px, 40px, -160px) rotateX(28°) rotateY(-22°) scale(.7) blur(14px)`，900ms 飞到正面；驻留期间 5.6s 循环微幅浮动。这是 Mineradio "电影感"的主要来源——**动的是 Z 轴和旋转，不是平移**。

### 4.6 动效总表（可直接照抄）

| 交互 | 数值 |
|---|---|
| 播放条显隐 | 位移 36→0 / 88px 出，`.34~.46s`，expo-out |
| 播放键按下 | `scale(.965)`，`.20s` |
| 普通按钮 hover | `translateY(-1px)`，`.18s` |
| 卡片 hover | `translateY(-3px)`，`.22s`，同时加彩色辉光 |
| 搜索框下探 | `top -76 → 24`，`.45s cubic-bezier(.2,.7,.2,1)` |
| 首页出现 | `translateY(18px) scale(.992)` → `0/1`，`.72s` |
| 歌单面板 | `translateX(-100%-64px)` → `0`，`280ms` 开 / `180ms` 关 |
| 启动页退出 | `scale(1.010)` + `opacity 0`，`620ms` |

---

## 5. 响应式断点

| 断点 | 变化 |
|---|---|
| `> 1180px` | 完整三列播放条；`.control-meta` 最大宽 320px |
| `≤ 1180px` | 曲名区收窄到 220px；DIY 模式播放条变窄 |
| `≤ 920px` | 播放条宽改 `calc(100vw - 28px)`；曲名区 170px |
| `≤ 760px`（高度） | 歌单面板 `top:56px`，高度收紧 |
| `≤ 720px` | **隐藏播放条内封面**；曲名区 132px；歌单面板改为左右各 12px 全宽 |
| `≥ 2200px 且 ≥ 1100px` | 歌单面板加宽到 `clamp(380px,19vw,460px)` |

---

## 6. GDI+ 复刻映射（逐条落地）

GDI+ 没有 `backdrop-filter`、没有 SVG 滤镜、没有 GPU。以下是等价实现路线：

| CSS 效果 | GDI+ 实现 |
|---|---|
| `border-radius: 50px` 胶囊 | `GraphicsPath::AddArc(x,y,d,d,180,90)`×4 + `CloseFigure()`，再用这个 path 做 `SetClip` |
| `backdrop-filter: blur(12px)` | ① 从窗口背景（壁纸/封面）截取该矩形区域；② 缩小到 1/4；③ **三次 box blur** 近似高斯（半径 ≈ `blur*0.6`，累计 3 次 ≈ 高斯 σ）；④ 放大回原尺寸并 `AlphaBlend` |
| `saturate(1.8)` | `ColorMatrix`（ImageAttributes::SetColorMatrix）用标准 SVG 饱和度矩阵，s=1.8：<br>`1.6296 -0.5720 -0.0576`<br>`-0.1704 1.2280 -0.0576`<br>`-0.1704 -0.5720 1.7424`（其余为单位行） |
| `brightness(1.16)` | 同一 ColorMatrix 再叠一层对角 `1.16`，或直接偏移 `+40.8/255` |
| 玻璃底色 `rgba(0,0,0,.10)` | 在模糊后的图上 `AlphaBlend` 一层 alpha=26 的黑色 |
| `inset 0 0 2px 1px rgba(255,255,255,.35)` | 沿 GraphicsPath 用 `DrawPath` 画 1~2 次半透明白边（笔宽 1px，alpha 90）；或画一条 1px 白线在 clip 内边缘 |
| `inset 0 4px 16px rgba(17,17,26,.05)` | 顶部往下画一个 `LinearGradientBrush`（alpha 13 → 0），高度 16px，裁剪在圆角内 |
| 外投影 `0 24px 78px rgba(0,0,0,.44)` | 先画 shadow：取形状 path，`PathGradientBrush` 或多次偏移 + 模糊位图；推荐：把形状渲染到离屏 bitmap → blur → 偏移绘制 → 再画本体 |
| 渐变文字（歌词） | `GraphicsPath::AddString()` 拿到字形轮廓 → `LinearGradientBrush`（`LinearGradientModeVertical`，#F6FDFF → #A8F6FF@55% → #7ECDFF）填充 path |
| 文字辉光 | 同一 path 用 `PathGradientBrush`/纯色多次绘制：先大 blur（模糊位图绘制 2~3 次，alpha 递增），再叠清晰文字。或直接 3 层 `DrawString` 到离屏位图做位移+模糊叠加 |
| 噪点 | 预生成一张 180×180 灰度噪声 PNG（一次），`TextureBrush` 平铺，`AlphaBlend` alpha=10（`.038×255≈9.7`），混合模式 screen 用 `CompositingModeSourceOver` 近似即可 |
| `mix-blend-mode: screen` | GDI+ 无混合模式 → 手写逐像素：`out = 255 - (255-a)*(255-b)/255`（CompositingModeSourceCopy + 手动合成） |
| 位移扭曲（RGB 色差） | ① 把该区域分三次，分别按 R/G/B 单通道平移 -90/0/+90 × 不同 scale 采样；② 每通道用正弦扰动（`sin(θ)` 沿边缘衰减）近似 displacement map；③ 三通道合并回 ARGB。性能上建议只在 128px 高度条上做，并缓存 |
| `cubic-bezier(.16,1,.3,1)` | 定时器 60fps + `t' = 1 - pow(2, -10t)`（expo-out），或预计算 33 点 LUT 线性插值 |
| 3D 旋转文字 | GDI+ `Matrix` 支持 2D 仿射 → 用「水平错切 + 垂直缩放」伪造 rotateX/rotateY 透视，别追求真 3D |
| 圆形按钮抗锯齿 | `SmoothingModeAntiAlias` + `PixelOffsetModeHalf` + `TextRenderingHintClearTypeGridFit` |

**性能红线**（作者原话）：不允许为性能删掉色差/扭曲，要靠节流、缓存尺寸、减少实时重算。GDI+ 同理——把模糊结果缓存到 `Bitmap`，只在尺寸变化或切换壁纸时重算。

---

## 7. 复刻时的取舍建议

1. **保留**：底部 50px 圆角悬浮玻璃条 + 双内发光边 + 进度手柄默认隐藏 → 这是辨识度最高的 30%。
2. **保留**：黑底 + 银白 UI + 一点点香槟金/青绿的配色；**不要**换成紫蓝赛博朋克。
3. **保留**：歌词做成巨型渐变字 + 青蓝三重辉光 + Z 轴入场；这是"高级感"的主要来源。
4. **可简化**：3D 粒子封面 → 模糊放大的封面 + 光点 + 呼吸缩放。
5. **可简化**：SVG 位移色散 → 只在播放条上做三通道 ±2px 错位 + 缓存。
6. **不要做**：左侧常驻 64px 导航栏、圆形唱片、进度条常显圆形手柄、大面积白色渐变反光。

---

## 8. 未取到 / 待确认

- 逐字歌词（卡拉 OK 填充）的 DOM 层参数：源码里是 WebGL 粒子歌词（`particleLyrics`），CSS 无对应实现，未取到纯 CSS 版。
- 视觉控制台（`#fx-panel`）内部控件细节：本次只取了外框玻璃与滑块命名，未逐条抠参数。
- 图标以外的插画资源（Logo、骷髅预设点云 `.bin`）为二进制，未解析。
