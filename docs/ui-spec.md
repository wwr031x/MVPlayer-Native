# MVPlayer 界面规格（Electron 版 → C# WinForms 复刻）

> 调研对象：`D:\MVPlayer\app\public\`（只读）
> 依据文件：`index.html`（353 行）、`style.css`（2965 行）、`js\app.js`（4492 行）、`js\lyrics.js`（461 行）、`js\ui-motion.js`（196 行）、`lyrics.html`（161 行）、`js\api.js`（53 行）
> 本文所有数值直接取自上面这些文件的 CSS 规则与 JS 常量，不是估读。
> 标记约定：**【核心】**＝不复刻就看出不是同一个产品；**【加分】**＝锦上添花，可后做或降级。

---

## 0. 先读这一节：任务书与源码不一致的 6 处

复刻前必须知道，否则会做出"任务书里有、原版里没有"的功能：

| 任务书提到的 | 源码实际情况 | 证据 |
|---|---|---|
| 右键菜单 | **不存在**。全项目 `contextmenu` 监听 0 处 | `grep contextmenu` app.js 无命中 |
| 队列拖动排序 | **不存在**。`queue-item` 无 draggable / dragstart / mouse 拖拽 | `grep draggable\|dragstart` 无命中 |
| 队列「插播」 | **不存在**。只有"整表替换队列"和"删除单行" | `renderQueue()`；`state.queue.splice(i,1)`（app.js:1859） |
| 队列「清空」按钮 | **不存在**。清空只能靠关软件或重新搜索 | 队列面板只有 `ul#queue-list` 与 `✕` 删除 |
| 点击歌词跳转播放位置 | **不存在**。歌词区只绑了 wheel 与 dblclick，没有 click | `js\lyrics.js:127-142` |
| 窗口初始尺寸 | `public\` 内**没有**定义（在 Electron 主进程里，不在本次只读范围） | `index.html` 无尺寸声明 |

另外两处容易搞错的品牌色：

- **CSS 里的"来源色标"是浅色调标签色**，不是品牌主色：网易云 `#fca5a5`、QQ `#7fdbff`、酷狗 `#a7f3d0`、汽水（无专属，走默认灰 `var(--dim)`）。见 `style.css:342-344`。
- 品牌主色（红/绿/蓝/粉）在 Electron CSS 里**并不存在**，是 Native 版 `src\Core\Theme.cs:33-36` 自己定的（`#EC4141 / #31C27C / #2BA8FF / #FF5A82`）。任务书写的"QQ 蓝/酷狗绿"与实际相反：**QQ 是绿色、酷狗是蓝色**。建议沿用 `Theme.cs` 现有值，搜索行徽标仍用 CSS 的浅色标签色，两套不要混。

---

## 1. 整体布局

### 1.1 建议窗口与断点

`public\` 内无窗口尺寸，以下由 CSS 断点反推，作为 WinForms 起点：

| 项 | 值 | 依据 |
|---|---|---|
| 设计基准 | 1440 × 900 | 主页 1120px 内容宽 + 两侧留白、播放页歌词 760px |
| 最小可用 | 1024 × 700 | `@media (max-width:1100px)` 与 `(max-height:700px)` 是最后的收敛档 |
| 窗口模式 | 无边框自绘 + 启动默认全屏 | `settings.fullscreen = true`；顶栏右上角有自绘 `–` `×`（`.win-btns` 仅 `body.electron` 显示） |

响应式收敛点（照抄即可）：
- `max-width: 1100px`：主页 hero 卡改单列，搜索结果 `max-height: min(420px, 50vh)`
- `max-width: 900px`：hero 单列、封面改 100% 方图
- `max-width: 720px`：登录四宫格改单列
- `max-height: 720px`：`--bar-h` 108 → 96，封面 232 → 176，歌词 232 → 186
- `max-height: 700px`：`--bar-h: clamp(78px, 13vh, 108px)`，歌词 `max-height: 42vh`，hero 标题 22 → 20px

### 1.2 垂直三行结构（`.app`）

```
.app  z-index:1  display:flex  flex-direction:column  height:100%
├── header.topbar     高约 58px（padding 16px 26px 10px + 内容 34px）
├── main.stage        flex:1   （#home 与 #now 是同一块区域的互斥两层）
└── footer.player     高约 108px（--bar-h；margin 0 20px 16px）
```

- `.topbar`：`display:flex; align-items:center; gap:16px; padding:16px 26px 10px`；`-webkit-app-region: drag`（WinForms 里对应该区域可拖动窗口）
- `body.electron` 下顶栏额外 `padding-right:156px; padding-top:20px`，`::after` 留 160×46 的 no-drag 区给窗口按钮
- `.stage`：`position:relative; flex:1; min-height:0; display:flex; align-items:center; justify-content:center; padding:0 26px`
- `.player`：`margin:0 20px 16px; padding:12px 20px 14px; border-radius:22px`

### 1.3 层级（z-index 全表，照抄）

| z | 元素 | 说明 |
|---|---|---|
| 0 | `.wallpaper`（video）、`#viz`（canvas）、`#bg-cover`（模糊封面） | 三层背景；壁纸 opacity .66，模糊封面 opacity .22 |
| 1 | `.app` | 全部 UI |
| 2 | `#folia`（3D 歌词画布） | 后覆盖为 **30** |
| 6 | `#dsh-viz`（自定义可视化画布） | 仅 `body.mode-dsh` 显示 |
| 30 | `#folia.folia` | `style.css:2072` |
| 40 | `.rails`（左右歌单架） | 必须压过 folia 画布 |
| 45 | `#sticker-layer`（贴纸层） | `pointer-events:none`，子项 auto |
| 50/60 | `.searchbox`、`.search-results` | 搜索下拉必须高于架子 |
| 90 → **300** | `.side-panel`（右侧全部面板） | 后覆盖 `z-index:300 !important` |
| 100 | `#toast` | |
| 200 | `.boot`（启动动画遮罩） | 全屏盖住一切 |
| 400 | `.win-btns` | 必须在面板之上才点得到 |
| 500 | `.modal` / `#login-modal` | 最顶 |

### 1.4 显隐条件（一组状态类，全部挂在 `<body>` 上）

| body 类 | 效果 |
|---|---|
| `searching` | `.rails` 淡出并禁用指针（搜索时别被架子挡） |
| `clearscreen` | 隐藏 `.topbar / .player / .rails / .search-results / .toast`；`.now` 下留白 24px；歌词 `height:min(46vh,380px)`；模糊封面 opacity .5 |
| `settings-open` / `mixer-open` / `sticker-open` / `panel-open` | `.rails` 强制淡出（避免和列表互压） |
| `mode-folia` | `#viz` 隐藏、`.glass-layer` 隐藏、`.now .lyrics` 隐藏、`.meta`/`.cover-wrap` 透明度 .55、`#folia` 显示 |
| `mode-dsh` | 显示 `#dsh-viz` |
| `mode-wallpaper` | 隐藏 `#viz`/`#folia`/`#dsh-viz`，壁纸 z=1；**壁纸与贴纸层只在这个模式下出现** |
| `has-wallpaper` | `#viz` opacity .72 + `mix-blend-mode:screen`；壁纸 `saturate(1.05) brightness(.92)` |
| `low-gpu` | 关掉所有 `backdrop-filter`，大模糊降到 26px，歌词去 text-shadow |
| `glass-hi` | 由帧率自适应加上，见 §8.4 |
| `electron` | 显示 `.win-btns`、加顶栏内边距与 no-drag 区 |
| `no-glass` | 全局去毛玻璃（设置里开关已移除，代码强制移除此类） |

`#home` 与 `#now` 互斥：`showHome()` 给 `#home` 加 `.show`、`#btn-home` 加 `.on`、可视化进入 idle；`showNow()` 相反。

---

## 2. 配色与设计语言

### 2.1 核心令牌（`style.css:1-30`，逐字抄）

```
--bg:#05070d  --fg:#e8ecf6  --dim:#7c879e
--accent:#4fd1c5  --accent2:#8b7cf6
--glass:rgba(17,22,34,.52)   --glass-strong:rgba(11,15,24,.9)
--line:rgba(255,255,255,.09)
--radius:18px  --bar-h:108px
```

派生/实际使用的值（CSS 里散落出现，建议 WinForms 一并纳入 `Theme`）：

| 用途 | 值 |
|---|---|
| 页面底色 | `#05070d`；深一层 `#03050a`；台面 `#0b0f18`（面板/列表底色） |
| 卡片底 | `rgba(17,22,34,.52)`（--glass）；实心卡 `#161b27`；高亮卡 `#202736` |
| 浮层底 | `#0b0f18`（搜索下拉，**故意不用 blur**）／`#131824`（modal-box）／`rgba(12,16,26,.82)`（用户菜单） |
| 分隔线 | `rgba(255,255,255,.09)`；弱 `rgba(255,255,255,.07)` |
| 文字主 | `#e8ecf6`；次 `rgba(232,236,246,.58~.78)`；弱 `#7c879e`；极弱 `rgba(232,236,246,.34~.42)` |
| 强调 | `#4fd1c5`；第二强调 `#8b7cf6`；强调底色 `rgba(79,209,197,.12)`；边框 `rgba(79,209,197,.5~.55)` |
| 成功/在线 | `#6ee7b7`；蓝色等待 `#7fd8ff`；紫色忙碌 `#c4b5fd`；失败 `#fca5a5`；错误文字 `#ffb4a8` |
| VIP | `#f5c451`，边框 `rgba(245,196,81,.45)` |
| 喜欢 | `#f472b6` |
| 光标焦点环 | `2px solid rgba(79,209,197,.78)`，offset 2px（`:focus-visible`） |

### 2.2 平台色（两套，别混）

**A. 搜索/队列行内的来源徽标**（`style.css:333-344`，浅色调，9.5px 小字 + 细边框）：

| 平台 | 文字色 | 边框色 | 文案 |
|---|---|---|---|
| 网易云 `ne` | `#fca5a5` | `rgba(252,165,165,.38)` | 网易云 |
| QQ `qq` | `#7fdbff` | `rgba(127,219,255,.4)` | QQ |
| 酷狗 `kg` | `#a7f3d0` | `rgba(167,243,208,.4)` | 酷狗 |
| 汽水 `qs` | 继承 `var(--dim)` | `rgba(255,255,255,.16)` | 汽水 |

**B. 品牌主色**（Native 已有，`src\Core\Theme.cs:33-36`）：网易云 `#EC4141`、QQ `#31C27C`、酷狗 `#2BA8FF`、汽水 `#FF5A82`。Electron 版没用这些，建议只在需要"品牌感"的地方（登录四宫格标题旁的圆点、平台图标底色）使用。

### 2.3 字体与字号阶梯

字体族：`"Segoe UI","PingFang SC","Microsoft YaHei",system-ui,sans-serif`；`html,body{overflow:hidden; user-select:none}`；数字用 `font-variant-numeric: tabular-nums`。

| 字号 | 用在哪 |
|---|---|
| 62px | 启动动画中央字母 "M" |
| 34px | 桌面组件时钟 |
| 30px | 桌面歌词主行（长句自动降到最小 15px） |
| 25px | 首页问候 `h2`（weight 650，letter-spacing .4） |
| 22px | hero 卡标题（weight 640） |
| 20px | 播放页标题（`.meta` 已 `display:none`，实际不显示） |
| 17.5px | 歌词默认字号（可调 11–34px，激活行 ×1.12） |
| 17px | 播放器主按钮 |
| 15px | 品牌 "MV"、窗口按钮、桌面歌词译文 |
| 13px | 搜索输入框、header 标题、登录卡标题、`.pc-main` |
| 12.5px | 按钮/标签主字号（ghost、列表行、设置标签） |
| 12px | 次级说明、徽标内文、`.pc-hint` |
| 11.5px | 设置开关标签、调音台说明、搜索历史头 |
| 11px | 面板分组标题（letter-spacing 1.4）、`.rail-hint` 附近说明 |
| 10.5px | 架子底部提示 |
| 10px | 卡片角标、调音台 dB 与频率 |
| 9.5px | VIP / 来源徽标（聚合徽标 9px） |

### 2.4 圆角 / 阴影 / 模糊

**圆角**（radius 体系）：4（小标签）· 6（badge）· 8（封面缩略图）· 9–10（列表行/按钮）· 11–12（设置行/卡片）· 14（卡片/架子卡/封面框）· 16（卡片/登录卡/组件卡）· 18（面板/下拉/架子框/`--radius`）· 20（modal）· 22（播放条）· 26（boot logo）· 999（胶囊）· 50%（头像、圆形按钮）。

**阴影**：

| 元素 | box-shadow |
|---|---|
| 首页卡片 hover | `0 20px 44px rgba(0,0,0,.55)` |
| 搜索下拉 | `0 24px 60px rgba(0,0,0,.65)` |
| 播放条 | `0 18px 50px rgba(0,0,0,.45)` |
| 右侧面板 | `0 18px 48px rgba(0,0,0,.45)` + `inset 0 1px 0 rgba(255,255,255,.06)` |
| 架子卡片 | `0 12px 34px rgba(0,0,0,.5)`；当前项 `0 16px 44px rgba(0,0,0,.62), 0 0 0 2px rgba(79,209,197,.85)` |
| toast | `0 18px 40px rgba(0,0,0,.5)` |
| 播放条静态玻璃 | `inset 0 1px 0 rgba(255,255,255,.2), 0 18px 44px rgba(0,0,0,.45)` |

**模糊（backdrop-filter）**：

| 元素 | 参数 |
|---|---|
| 顶部栏 / 播放条 / 架子（基础层） | **不用实时模糊**：`rgba(10,14,22,.62)` + 双层白渐变 + `1px rgba(255,255,255,.14)` 描边（"静态液态玻璃"） |
| 同上，`body.glass-hi` | `blur(14px) saturate(155%)` |
| 右侧面板 / modal / 搜索弹层 | `blur(16px) saturate(150%)` |
| 播放条（早期规则） | `blur(9px) saturate(1.2)` |
| 架子（早期规则） | `blur(18px) saturate(150%)` |
| modal 遮罩 | `rgba(0,0,0,.62)` + `blur(6px)` |
| 壁纸模糊封面 `.bg-cover` | `blur(90px) saturate(130~150%)`，`inset:-12%`，opacity .22 |

> WinForms 没有 `backdrop-filter`。最小可行替代：把背景（壁纸+可视化）渲染到离屏 Bitmap，对需要玻璃的区域做**一次**降采样高斯模糊（1/4 尺寸 → 3 次 box blur → 放大），再做半透明覆盖 + 顶部 1px 亮线 + 内部渐变。静态部分缓存成位图，只在窗口尺寸变化时重算。

---

## 3. 面板与浮层完整规格

### 3.1 登录面板（四宫格）【核心】

**容器**：`#login-modal.modal.hidden`，遮罩 `rgba(0,0,0,.62)` + `blur(6px)`，`z-index:500`。`.login-box`：`width:min(880px,94vw); max-height:93vh; overflow:auto; padding:20px 24px 18px; border-radius:20px; background:#131824`，正文左对齐（`h2`、`.modal-tip` 都是 `text-align:left`），`h2` 下 `margin-bottom:14px`。

**布局**：`#login-grid` → `display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:10px`；`@media (max-width:720px)` 改单列。四张卡顺序为 `ne`（网易云音乐）、`qs`（汽水音乐）、`qq`（QQ 音乐）、`kg`（酷狗音乐）——JS 常量 `LOGIN_ORDER = ['ne','qs','qq','kg']`，**是"先汽水后 QQ"的顺序，不是按 id 字母**。

**卡片**：`padding:12px 14px; border:1px solid var(--line); border-radius:16px; background:rgba(255,255,255,.028); display:flex; flex-direction:column; gap:8px`。
- `header`：flex space-between，`.pc-title` 13px/600 letter-spacing .3；`.pc-badge` 11px、`padding:2px 9px`、radius 999、边框 `rgba(255,255,255,.14)`、色 `var(--dim)`。
- `body`：`min-height:136px`，纵向居中，gap 10。
- `footer`：横排居中，gap 8。

**九种状态机**（`data-state` + badge `data-tone`，源码 `app.js:2660` 起）：

| state | badge 文案 | tone（色） | body 内容 | 主按钮 |
|---|---|---|---|---|
| `idle` | 未登录 | `idle`（dim 灰） | 提示「显示二维码 / 打开登录窗口」 | 「显示二维码」（ne/qs）或「打开登录窗口」（qq/kg） |
| `loading` | 获取中 | `busy`（`#c4b5fd`） | 18px 转圈 `.pc-spin`（border 2px，顶边 `#7fd8ff`，`.8s linear infinite`） | disabled（opacity .5） |
| `waiting` | 待扫码 | `wait`（`#7fd8ff`） | 176×176 二维码（白底 `padding:8px; border-radius:12px`） | 「刷新二维码」 |
| `scanned` | 已扫码 | `wait` | 二维码 `.dim`（`opacity:.28; filter:grayscale(1)`）+ 提示「已扫码，请在手机上确认」 | 「刷新二维码」 |
| `expired` | 已过期 | `warn`（`#fca5a5`） | 二维码变暗 + 「二维码已过期」 | 「显示二维码」 |
| `opening` | 窗口登录中 | `busy` | 文案「已打开官方登录窗口，完成后会自动同步」 | 「重新打开窗口」 |
| `logged` | 已登录 | `ok`（`#6ee7b7`） | 46px 圆形头像 `.pc-avatar`（渐变 `135deg, rgba(127,216,255,.38), rgba(139,124,246,.38)`，18px 白色首字）+ 昵称（`.pc-strong` 14px/600）+ 平台 ID | 隐藏，显示 `.pc-sub`「退出登录」 |
| `partial` | 缺播放授权 | `warn` | 提示"登录成功但拿不到播放地址，需要重新授权" | 「重新登录」+「退出登录」 |
| `error` | 失败 | `warn` | `.pc-err` `#fca5a5` 显示错误原因 | 「重试」+「退出登录」 |

状态的外观差异：卡片边框 `logged` → `rgba(110,231,183,.42)` 背景 `rgba(110,231,183,.055)`；`opening` → `rgba(127,216,255,.42)`；`error` → `rgba(252,165,165,.34)`；`expired` → `rgba(252,165,165,.26)`。

**其它参数**：
- 二维码有效期 `QR_TTL = 3 分钟`；轮询间隔：`waiting` 1600ms、`scanned` 1000ms、失败退避 2000ms
- 汽水有**两种码**（`rewrite` ⇄ `passport`），用 `.pc-alt` 小胶囊按钮切换：`padding:5px 12px; radius:999; border:1px solid var(--line); 12px; color:var(--dim)`，hover 变 `var(--fg)` + 边框 accent + `translateY(-1px)`
- 打开面板时自动给网易云出码（其余按需）
- 入场：遮罩 `.24s ease-soft` 淡入；`.modal-box` `.42s cubic-bezier(.34,1.56,.64,1)` 从 `translateY(18px) scale(.955)` 弹入；四张卡 `riseIn .42s` 依次延迟 `0.04 / 0.09 / 0.14 / 0.19s`
- 卡片 hover：`translateY(-2px)` + `0 12px 28px rgba(0,0,0,.32)`

### 3.2 搜索区【核心】

**触发**：`.searchbox` 内聚焦时显示来源标签条（`.src-tabs` 默认 `opacity:0; translateY(-2px)`，`:focus-within` 变 1）。**没有独立的搜索页面/浮层**，结果就从搜索框下方落下。

**来源标签**：5 个按钮 `全部 / 网易云 / QQ / 酷狗 / 汽水`（`data-src = all/ne/qq/kg/qs`），默认选中 **全部**（`app.js:1546`，持久化 key `mvplayer.searchSrc`）。样式：11px、`padding:4px 10px`、radius 999、底 `rgba(255,255,255,.05)`、边框 `var(--line)`、色 `var(--dim)`；hover 底 `.1`；选中：边框 `rgba(79,209,197,.55)`、底 `.14`、色 `var(--fg)`、`translateY(-1px)`。

**输入框**：`padding:10px 16px; radius:999; 13px; 边框 var(--line); 底 rgba(255,255,255,.05)`；focus 时底 `.08` + 边框 `rgba(79,209,197,.5)` + `0 0 0 3px rgba(79,209,197,.08)`，外层再叠 `0 0 26px rgba(79,209,197,.08)`。placeholder「搜索歌曲 / 歌手 / 专辑」。

**结果行结构**（`.sr-item`，`app.js:1559-1630`）：

```
[36×36 圆角8 封面] [ 歌名 13px 单行省略        ]  [来源徽标组] [VIP]
                   [ 歌手 · 专辑 11px dim       ]
```

- 行：`display:flex; gap:11px; padding:8px 10px; radius:10px`
- hover：`background:rgba(255,255,255,.07)` + `translateX(2px)`
- 按下：`background:rgba(79,209,197,.22); transform:scale(.985)`，60ms
- 已点选（`.picked`）：`background:rgba(79,209,197,.26)` + `box-shadow:inset 3px 0 0 var(--accent)`，副标题后缀「 · 正在加载…」（accent 色）
- 键盘选中（`.kb-active`）：`rgba(79,209,197,.16)` + `inset 2px 0 0 rgba(79,209,197,.85)` + `translateX(2px)`
- 来源徽标组：一条聚合结果可能来自多个平台，按 `sources[]` 去重横排，`gap:3px`，组内字号降到 9px
- VIP：`song.fee===1` 或任一 source 的 fee 为 1 → 9.5px `#f5c451` 描边徽标
- **不显示时长**（源码里没有 duration 节点，任务书提到的"时长列"实际不存在）

**行为**：
- 输入 340ms 防抖 → `api.search(q, 30, 0, src)`
- 同 `src|q` 2 分钟内命中内存缓存（`searchCache`）
- 空结果：插入一条 `.sr-item`，只有「没找到相关歌曲」（不是整块空态）
- 出结果时 `body.searching`，两侧架子淡出
- 点行：先加 `.picked` + toast「正在解析播放地址…」(1600ms)，**120ms 后**收起下拉，把整个结果表设成 `state.queue`，`playAt(点击索引)`
- 搜索历史：key `mvplayer.searchHistory.v1`，最多 10 条，聚焦且输入为空时展示；头部 `.sr-history-head` 11.5px 右侧「清空」

### 3.3 底部播放栏【核心】

容器：`margin:0 20px 16px; padding:12px 20px 14px; radius:22px; background:var(--glass); border:1px solid var(--line); backdrop-filter:blur(9px) saturate(1.2); box-shadow:0 18px 50px rgba(0,0,0,.45)`（后覆盖为静态玻璃，见 §2.4）。

自上而下三条：

1. **呼吸灯 `.pulse`**：绝对定位 `top:-2px`、高 3px、圆角随容器；`linear-gradient(90deg, transparent, accent 22%, #fff 50%, accent2 78%, transparent)`；`box-shadow:0 0 10px rgba(79,209,197,.75), 0 0 26px rgba(139,124,246,.45)`；默认 `scaleX(.35)`、opacity .55；`.hot` 时阴影加倍（`0 0 16px .95 / 0 0 40px .7`）。
2. **进度行 `.progress-row`**：`display:flex; gap:12px`。左右时间各 11px、`var(--dim)`、宽 38px、`tabular-nums`，右侧右对齐（`00:00`）。中间 `.progress`：高 16px 的点击区，轨 3px `rgba(255,255,255,.13)`，填充 3px 渐变 `90deg accent→accent2` + `0 0 14px rgba(79,209,197,.45)`；拖柄 10px 白色圆，`opacity:0` 默认隐藏，`translateX(-50%)`。hover 时轨变 5px、拖柄 `opacity:1 + scale(1.15)`；按住 `scale(1.32)`。
   - 拖动：`pointerdown` 抓取（`setPointerCapture`）→ `pointermove` 按 `(x - rect.left)/rect.width` 直接写 `audio.currentTime`（**实时 seek，不是松手才跳**），`state.seeking` 期间禁止 tick 回写进度。
3. **控制行 `.controls`**：`display:flex; align-items:center; gap:10px; margin-top:9px`

| 元素 | 规格 | 行为 |
|---|---|---|
| `.now-card`（左） | `margin-right:16px; max-width:30%`，封面 38×38 radius 10，标题 12.5px/600 省略（max 250px），歌手 11px dim | 源码未给它绑点击事件（纯展示） |
| `#bar-loading` | 胶囊：底 `rgba(79,209,197,.14)`、色 accent .95、11px、`padding:2px 9px 2px 7px`、radius 999；转圈 10×10、border 1.6px、顶边 accent、`.7s linear infinite` | 文案「解析播放地址…」→「加载音频…」→「加载 N%」（读 buffered）→ 完成后隐藏 |
| `#btn-prev` ⏮ | `.ctrl` 38×38、17px、圆形、透明 | `currentTime>3s` 时回到开头，否则上一首 |
| `#btn-play` ▶/⏸ | `.ctrl.play` 44×44、14px、底 `rgba(255,255,255,.11)`、边框 `var(--line)`；hover 底 `rgba(79,209,197,.22)` + `0 0 22px rgba(79,209,197,.25)`；active `scale(.92)` | 空队列 → toast「队列是空的，先搜一首歌吧」；无当前项 → `playAt(0)` |
| `#btn-next` ⏭ | 同 `.ctrl` | `playAt(nextIndex(1))` |
| `.spacer` | `flex:1` | |
| `#btn-mode` | `.ctrl.small`：宽自适应、11.5px、dim、`padding:6px 12px`、radius 999 | 文案**就是**模式名（「列表循环」），点击循环三种模式并 toast 模式名 |
| `#btn-like` ♡/♥ | 同上；喜欢后 `color:#f472b6` | 仅网易云 + 已登录可用，否则 toast 说明原因 |
| `.volume` | 喇叭 12px opacity .6 + `input[type=range]` 88×3、轨 `rgba(255,255,255,.16)`、滑块 11×11 白色 + `0 0 8px` | 默认值 **0.85**，范围 0–1，步进 .01；点喇叭 = 静音/恢复（记忆上次音量） |

**「即将播放」预告 `.up-next`**：绝对定位于播放条右上方（`right:18px; bottom:calc(100% + 10px)`），胶囊：底 `rgba(10,14,22,.78)` + `blur(18px)`、`padding:6px 12px`、11.5px；`.up-label` 10.5px accent 文案「即将播放」。**触发条件：剩余 ≤15 秒且有下一首且在播放**，每首歌只弹一次（`upNextShownFor`）。

> 任务书里的「全屏可视化切换」「设置入口」「队列入口」**不在播放条内**，全在顶栏右侧 `userbox`。播放条只有：封面/曲名/歌手、进度、上一首/播放/下一首、模式、喜欢、音量。

### 3.4 左侧歌单架【核心】（3D 卡片列）

**结构**：`section.rail#rail-left` → 头「歌单架」+ `.rail-stage > .rail-track`（JS 动态插卡）+ 底提示「滚轮切换 · 左键确认」。
另有一个 `.rail-empty` 空态层：「登录后显示你的歌单」。

**尺寸（注意两套值，以后者为准）**：早期 `198×372`；`style.css:2906` 覆盖为 **`width:232px; height:396px`**。定位：`.rails{position:absolute; inset:0; display:flex; justify-content:space-between; padding:0 14px 96px; pointer-events:none; z-index:40}`。

- 框：`border-radius:18px; border:1px solid var(--line); background:radial-gradient(120% 80% at 50% 0%, rgba(79,209,197,.10), transparent 60%), rgba(255,255,255,.022); backdrop-filter:blur(18px) saturate(150%)`
- 头 `.rail-head`：绝对 `top:10px` 居中、12.5px、letter-spacing 1.4、`var(--dim)`、`z-index:3`、不接收指针
- 底提示 `.rail-hint`：`bottom:8px` 居中、10.5px、`rgba(232,236,246,.34)`
- 舞台 `.rail-stage`：`inset:34px 0 26px`、`perspective:760px`、`transform-style:preserve-3d`、上下渐隐 mask（`transparent → #000 16% → #000 84% → transparent`）
- 卡片 `.rail-card`：**128×128**、居中绝对定位（`left/top 50%`，`margin:-64px`）、radius 14、`background:#0b0f19`（`style.css:2917` 后覆盖为 `linear-gradient(150deg,#1b2434,#0c1119)`）、`box-shadow:0 12px 34px rgba(0,0,0,.5)`；底部 `.rc-name` 11px 单行省略，`padding:16px 8px 7px`，底渐变 `transparent → rgba(0,0,0,.88)`
- 当前项 `.cur`：`0 16px 44px rgba(0,0,0,.62), 0 0 0 2px rgba(79,209,197,.85)`，名字变纯白

3D 排布（`app.js:2016-2130`，`layoutRail`）——照抄这个公式就是原版观感：

```
d  = i - focusIndex
translateY(d * 76px) translateZ(-|d| * 44px) rotateX(-d * 12deg) scale(d==0 ? 1 : .88)
opacity = max(.34, 1 - |d| * .15)
zIndex  = 60 - |d|
|d| > 6 → display:none
transition: transform .42s cubic-bezier(.22,.8,.3,1), opacity .32s ease, box-shadow .32s ease
```

**显隐**：默认 `.rail{opacity:0; transform:translateY(10px) scale(.97); pointer-events:none; filter:saturate(.92)}`；鼠标进入"热区"后加 `.visible`（`opacity:1; transform:none; pointer-events:auto`）。
热区判定（`bindRailHover`）：鼠标落在 `rail.getBoundingClientRect()` 外扩 `padX=26px / padY=34px` 的范围内，**或**距屏幕左/右边缘 16% 内。鼠标离开 → 焦点回到当前曲目，架子淡出。
两条例外：`.rails.keep` 常显；任一 `.rail.locked` 时容器常显（`:has(.rail.locked)`）。

**悬停**：`.rail:hover{opacity:1; filter:saturate(1.05)}`。

**锁定**：`filter` 不变，加 `box-shadow:0 0 0 1px rgba(79,209,197,.55), 0 12px 40px rgba(0,0,0,.45)`；头部追加文案「 · 已锁定」（accent 10px），底部追加「 · 长按查看全部」。

**交互（`bindRailWheel` / `bindRailGestures`，`app.js:2130-2274`）**：

| 操作 | 左架 | 右架 |
|---|---|---|
| 滚轮 | 焦点 ±1（`deltaY>0` 向后），只移动焦点不播放 | 同 |
| 单击非焦点卡 | 把焦点移到该卡（不触发播放/跳转） | 同 |
| 单击焦点卡 | 打开歌单详情（`openPlaylist`） | `playAt(该曲)` |
| 双击 | 切换锁定（toast「已锁定歌单架（再双击解锁）」） | 同 |
| 长按 620ms | **仅在已锁定时**生效：面板打开「全部歌单」+N 个 | 仅在已锁定时：打开播放队列面板 |
| 鼠标移出 | 焦点回当前曲目，架子淡出 | 同 |

### 3.5 右侧播放队列（3D 架，不是列表面板！）【核心】

`section.rail#rail-right`，视觉与左架**完全同款**（同尺寸/同 3D 公式/同锁定样式），头文案「播放队列」，底提示「滚轮切换 · 左键播放」，空态「队列是空的，先去挑一首歌」。

内容 = 当前 `state.queue`，焦点跟随 `state.index`；切换歌曲后 `focusRightRailToCurrent()` + `focusLeftRailToCurrent()` 自动把焦点滚到当前项。卡片封面 + 曲名。

> 注意区分：**右侧架子（3D）** 与 **播放队列面板（列表）** 是两个东西。后者是 `#queue-panel`，由顶栏 ☰ 按钮打开。

### 3.6 播放队列面板（列表浮层）

`aside#queue-panel.queue-panel.side-panel`
- 面板通用：`position:fixed; top:58px; right:0; bottom:0; width:340px; background:var(--glass-strong); backdrop-filter:blur(12px); border-left:1px solid var(--line); border-top-left-radius:18px; transform:translateX(102%); transition:transform .34s cubic-bezier(.22,.8,.3,1); z-index:300`
- 打开：加 `.open` → `transform:none`；同时 `body.panel-open`，其它面板自动关闭（`closeAllPanels()`）
- 头 `.panel-head`：`padding:18px 16px 12px 20px`、13px/600、底边框 `var(--line)`；右侧 ✕ 按钮 hover 旋转 90°（`.22s cubic-bezier(.34,1.56,.64,1)`）
- 标题「播放队列」+ `em#queue-count`（数量）
- 列表 `ul#queue-list.queue-list`：`padding:8px`
- 行 `.queue-item`：`display:flex; align-items:center; gap:10px; padding:9px 11px; radius:9px; 12.5px`；带 34×34 封面（`.qi-cover`，radius 8）、序号（`.qi-idx` 宽 20、11px、dim）、`.qi-name`（省略）、可选 VIP、`.qi-artist`（11px dim 省略）、`.qi-del`（✕）
- hover：`background:rgba(255,255,255,.06)` + `translateX(3px)`；`.qi-del` 默认 `scale(.8)` 且低透明，行 hover 时 `scale(1)` 显现
- 当前项：`background:rgba(79,209,197,.1); border-radius:10px`，`qi-name` 用 accent 色；另有 `.active` 语义类
- 空队列：「队列是空的」居中 dim
- 行为：点行 `playAt(i)`；点 ✕ `splice` 删除并修正 `state.index`；**无拖拽、无清空、无插播**

### 3.7 歌单详情面板（列表浮层，左架单击进入）

`#playlist-panel.playlist-panel`：头显示 `#playlist-name`「歌单」、`.playlist-meta`（`padding:12px 20px; 11.5px; dim; max-height:120px`）、`ul#playlist-list`（同 `.queue-list` 样式，行内是封面 34 + 序号 + 名 + VIP + 歌手）。
点行：把整个歌单设成队列（`state.queue = list.slice()`）并 `playAt(i)`。
缓存：同一歌单 10 分钟内不重复拉取。

### 3.8 视觉预设面板

`#preset-panel.preset-panel`
- 头「视觉预设」+ ✕；`.panel-foot` 在底部，`border-top:1px solid var(--line)`，放「导入视频壁纸」按钮与「移除壁纸」（`hidden` 时不可见）
- 列表 `#preset-list`：`padding:12px; gap:8px`，纵向
- 行 `.preset-item`：`padding:11px 13px; radius:12px; background:rgba(255,255,255,.035); border:1px solid transparent`
  - `.p-name` 12.5px、`.p-hint` 11px dim
  - hover：`translateX(2px)` + 底 `.06`；active（当前模式）：边框 `rgba(79,209,197,.5)`、底 `rgba(79,209,197,.11)`、`0 0 0 1px rgba(79,209,197,.18), 0 8px 22px rgba(79,209,197,.12)`
- 内容顺序：内置可视化模式（`GL_PRESETS` 去掉 off）+ 歌词运镜族（`lyrics 歌词运镜 / lyrics-nebbia 雾笺 / lyrics-diorama 镜台 / lyrics-flash 霓虹字卡 / lyrics-liquid 流影`）+ `wallpaper 壁纸 🖼`，然后插入分组标题「DSH 自定义」+ 已注册的 DSH 模式 + 「＋ 接入 DSH 自定义模式」+「🖼 贴纸工作室」两个虚线卡片入口（`.preset-dsh-add`：虚线 `rgba(79,209,197,.4)`、底 `.06`，hover 边框 `.75`、底 `.12`）
- 选择后 `setPreset(id)` 写 `localStorage['mvplayer.preset']`，切换 body 的 `mode-folia / mode-dsh / mode-wallpaper`，并 toast「视觉模式：<名字>」(1400ms)

### 3.9 设置面板【核心】——逐项默认值与作用

容器 `#settings-panel`（宽 340），`.settings-body{padding:6px 14px 18px; display:flex; flex-direction:column; gap:6px; overflow-y:auto}`。

行样式：`.set-row{display:flex; align-items:center; justify-content:space-between; gap:10px; padding:9px 12px; radius:12px; background:rgba(255,255,255,.035); border:1px solid var(--line)}`；`.set-label` 12.5px `--fg`，`.set-desc` 11px `--dim`。
分组标题 `.set-group-title`：`margin:12px 2px 4px; font-size:11px; letter-spacing:1.4; color:var(--dim)`。

控件三种：
- **分段 `.set-seg`**：`display:flex; gap:4px`；按钮 `padding:5px 7px; 11.5px; radius:9px; 底 rgba(255,255,255,.05); 色 dim`；选中 `.on` → 底 `var(--accent)`、字 `#04121a`、600、`border-color:accent`
- **开关 `.set-switch`**：`40×22; radius:999; 底 rgba(255,255,255,.12); border:1px solid var(--line)`；滑块 `16×16`，`top/left:2px`，`background:#cfd8e8`，`transition transform .18s`；开 → 底 `rgba(79,209,197,.35)`、边框 `rgba(79,209,197,.6)`、滑块 `translateX(18px)` + accent
- **滑块 `.set-range`**：高 4px、radius 2、轨 `rgba(255,255,255,.16)`；拇指 14×14 圆形 accent + 2px `#0b111c` 描边 + `0 0 10px rgba(79,209,197,.5)`；右侧数值 11.5px dim、宽 46px 右对齐
- **XY 十字板 `.set-xy`**：`height:92px; radius:12px; cursor:crosshair`；底 `radial-gradient(circle at 50% 50%, rgba(79,209,197,.10), transparent 62%), rgba(255,255,255,.05)`；中心十字线 `rgba(255,255,255,.08)`（各 8% 内缩）；圆点 16px accent + `0 0 12px rgba(79,209,197,.7)`
- **色板 `.set-sw`**：22×22 圆，选中加 2px 白边；末尾原生取色器 30×24、radius 8

**完整项表（渲染顺序即视觉顺序）**：

| 分组 | 项 | 控件 | 默认值（`DEFAULT_SETTINGS`） | 作用 | 备注 |
|---|---|---|---|---|---|
| 外观 | 启动动画 | 分段 `3D / 唱片 / 标准` | `boot:'3d'` | 决定开机遮罩的动画形态 | 切换后立即重播（`replayBoot()`） |
| 外观 | 呼吸灯 | 分段 `关 / 弱 / 强` | `pulse:'strong'` | 控制播放条顶部节拍灯强弱 | `weak` 增益 ×.75、`strong` ×1.35、`off` opacity 0 |
| 外观 | 预览启动动画 | 按钮 `.set-btn`（宽 100%、`padding:9px`、radius 11、底 `rgba(255,255,255,.06)`、hover 边框 `.5` accent） | — | 重播启动动画 | 与设置面板同时可见（不会真盖住 6 秒） |
| 可视化 | 灵敏度 | 分段 `弱/标准/强` | `sens:'normal'` | 频谱跳动幅度倍率 | 映射 `weak .66 / normal 1 / strong 1.45` |
| 可视化 | 帧率上限 | 分段 `30/45/60` | `fps:'30'` | 可视化渲染上限 | 映射 `{30:30,45:45,60:60}`，默认只要 30 |
| 可视化 | 封面粒子密度 | 分段 `疏/标准/密` | `density:'normal'` | 点阵网格边长 | 映射 `low 72 / normal 88 / high 128` |
| 可视化 | 粒子大小 | 分段 `小/标准/大` | `pointSize:'normal'` | 点大小倍率 | 映射 `small .72 / normal 1 / large 1.45` |
| 可视化 | 清屏亮度 | 分段 `暗/中/亮` | `clearDim:'mid'` | 清屏模式背景明暗 | CSS 变量：`low .18/.55`、`mid .34/.66`、`high .5/.82` |
| 音域回响视角 | 俯角 | 滑块 0.55–1.30 步 .05 | `barsPitch:0.95` | 频谱柱俯视角度 | 传给可视化 |
| 音域回响视角 | 远近 | 滑块 50–120 步 2 | `barsDist:72` | 频谱柱距离 | 同上 |
| 歌词 | 歌词字号 | 滑块 11–34 步 0.5 px | `lyricPx:17.5` | 歌词基础字号（无级） | 写 `--lyric-px`，激活行 +2px（CSS 变量版）或 ×1.12（早期版） |
| 歌词 | 歌词颜色 | 10 色圆点 + 原生取色 | `lyricColorHex:'#e8ecf6'` | 歌词主色 | 色板：`#e8ecf6 #ffffff #ffd9a8 #ffb066 #d9c2ff #a882ff #a8ffd8 #5ee0b4 #ff9ab6 #7fd8ff`；高亮色 = 主色向白插值 72% |
| 歌词 | 歌词位置 | XY 十字板（双击回中） | `lyricX:0, lyricY:0`（范围 −100…100） | 歌词整体平移 | 输出夹到 ±62 / ±48，再换算 `×0.30vw / ×0.22vh` |
| 歌词 | 启动即全屏 | 开关 | `fullscreen:true` | 开机全屏 | 关闭后窗口模式启动 |
| 播放 | 记住播放进度 | 开关 | `autoResume:true` | 下次打开续播（队列+曲目+秒数） | key `mvplayer.resume` |
| 播放 | 清除播放记录 | 危险按钮（`color:#ffb4b4`） | — | 删除续播记录 | toast「已清除播放记录」 |
| 播放 | 恢复默认设置 | 按钮 | — | 全部恢复 `DEFAULT_SETTINGS` | toast「已恢复默认设置」 |
| 尾部 | 版本 | `.set-note` 11.5px `rgba(232,236,246,.42)` | — | `MVPlayer v1.0.0 · 构建 202611080100` | |
| 尾部 | 标准值说明 | `.set-note` | — | 「标准值：3D 启动 · 灵敏度标准 · 30 帧 · 粒子标准 · 歌词 17.5 px · 冷白 · 位置居中」 | |

**已从 UI 移除但仍在默认值里的项**：`lyricSize / lyricColor / lyricPos`（被无级调节取代）、`glass`（强制开启，`applySettings` 里 `body.classList.remove('no-glass')`）。复刻时可直接不建这些控件，但**接受旧配置文件里存在这些键**。

### 3.10 调音台（均衡器）【核心-简化可做】

`#mixer-panel`，宽度 **356px**（比其它面板宽 16px）。
`.mixer-body{padding:12px 16px 20px; display:flex; flex-direction:column; gap:12px}`

- **预设**：7 个胶囊（`padding:5px 10px; 12px; radius:999`，底 `rgba(255,255,255,.05)`，边框 `rgba(255,255,255,.12)`）；选中用 `color-mix(accent 26%)` 底 + `62%` 边框。文案：`平直 / 流行 / 摇滚 / 电子 / 人声 / 低音增强 / 深夜`
- **频段**：**10 段**，`31 / 62 / 125 / 250 / 500 / 1k / 2k / 4k / 8k / 16k` Hz（数组 `EQ_FREQS=[31,62,125,250,500,1000,2000,4000,8000,16000]`）
  - 网格 `grid-template-columns:repeat(10,1fr); gap:4px; align-items:end`
  - 每个推子：顶部 dB 数值 10px、竖排 range **22×132px**（`writing-mode:vertical-lr; direction:rtl`）、底部频率 10px
  - 范围 **−9 … +9 dB**，步进 **0.5**，显示带正负号与一位小数
  - 拖动任一推子 → 预设标记变 `custom`（清除所有 `.on`）
- **总增益**：`−9…+9 dB` 步 .5，行内标签 12.5px / 滑块 flex:1 / 值 12px 宽 56px 右对齐
- **说明**：「均衡器作用于播放与可视化分析（先开始播放才会真正出声）。」11.5px
- **动作**：「恢复平直」（= flat 预设）、「全部归零」（bands 全 0 + gain 0，但保留预设名）两个等宽 `.set-btn`
- **DSP 细节（音频实现，不是 UI）**：10 个 `BiquadFilterNode` 串联，首段 `lowshelf`、末段 `highshelf`、中间 `peaking`，`Q=0.7`；前置补偿 `headroom = 1/(1+maxBoost/16)`，再乘总增益线性值，钳制 `0…1.8`；持久化 key `mvplayer.eq`

### 3.11 DSH 自定义可视化面板

`#dsh-panel`，宽 340。字段：名称输入 `height:34px; padding:0 10px; radius:9px; 底 rgba(255,255,255,.06); 13px`（focus 边框 `rgba(79,209,197,.7)`）、模板网格 2 列（`频谱光环 / 频谱柱 / 波形线 / 节拍星云`，`.dsh-tpl` padding 9 10 radius 10，选中边框 accent .85 + 底 .12）、主色 6 个 26×26 圆、两个按钮（创建并使用 / 导出代码）、底部「已保存 N 个自定义模式」。

### 3.12 贴纸 / 桌面组件面板

`#sticker-panel`，宽 320。按钮：图片（文件选择，实为 dataURL）、表情（随机取 `✨🌈⭐💫🎵🔥💖🌸🌙☁️🎧🎀`）、文字（prompt，最多 40 字）、清空；组件：播放队列 / 正在播放 / 时钟 / 歌词。
贴纸层 `#sticker-layer`：`position:fixed; inset:0; z-index:45; pointer-events:none`；子项 `pointer-events:auto`，`filter:drop-shadow(0 6px 18px rgba(0,0,0,.45))`，选中描边 `1.5px dashed rgba(79,209,197,.9)` offset 4px。
- 拖动改位置；滚轮缩放（`×0.92 / ×1.08`，钳制 `0.25–4`）；双击删除；右上角 ✕ 22px（`rgba(240,80,100,.92)`）+ 右下角缩放手柄 18px（accent）仅 hover 显示
- 桌面组件卡：`min-width:190px; padding:12px 14px 13px; radius:16px; background:linear-gradient(165deg, rgba(24,30,44,.86), rgba(12,16,26,.9)); border:1px solid rgba(150,180,220,.16)`；头部 11px uppercase letter-spacing .16em `rgba(160,200,230,.62)`；时钟 34px/600；队列行 12.5px、当前项 `#7ff2e0`；进度条 3px 渐变 `#4fd1c5 → #7dd3fc`
- 刷新节拍 600ms

### 3.13 桌面歌词窗（`lyrics.html`）【核心可选】

独立透明窗口，`background:transparent; overflow:hidden`；`.wrap{-webkit-app-region:drag; flex column; 居中; gap:6px; padding:8px 24px}`。
- 主行 `.line`：**30px / 700 / letter-spacing .5 / 行高 1.35 / 纯白 / nowrap + 省略**，三重文字阴影 `0 0 10px rgba(0,0,0,.85), 0 0 24px rgba(0,0,0,.7), 0 2px 6px rgba(0,0,0,.9)`
- 译文 `.trans`：15px `rgba(255,255,255,.72)`
- 左下角 `.title`：`left:14px; bottom:6px`、11px `rgba(255,255,255,.35)`、`曲名 — 歌手`
- 无歌词：`♪`（播放中）或「MVPlayer 桌面歌词」；`.idle .line` 变 `rgba(255,255,255,.5)`
- 换行过渡：加 `.swap`（`opacity:.15; translateY(4px)`）→ **130ms** 后换文本并移除类
- 长句自适应：从 30px 起，`while (scrollWidth > clientWidth && size > 15) size -= 2`
- 数据：`fetch('/api/state')` 每 **260ms**；主窗口侧 250ms 推一次（桌面歌词并不直接拿播放器对象）

### 3.14 右键菜单 / 长按菜单

- **右键菜单：无**（见 §0）。
- **长按菜单**：只有两侧架子在"已锁定"状态下长按 620ms 才触发（右架 → 打开 `#queue-panel`；左架 → 打开 `#playlist-panel` 并填「全部歌单」+ N 个）。普通状态长按无反应。
- **贴纸**长按无反应，只有拖动/滚轮/双击删除。

### 3.15 空状态 / 错误态 / 加载态

| 场景 | 呈现 | 文案 |
|---|---|---|
| 搜索中（未出结果） | 无骨架，下拉保持上次内容或关闭 | — |
| 搜索无结果 | 一条 `.sr-item`（不是整块空态） | 「没找到相关歌曲」 |
| 搜索失败 | toast | 「搜索失败：<message>」 |
| 首页加载中 | 灰色占位条（`.mine-group-note` 的灰条变体） | 「正在加载…」 |
| 首页重试中 | 同上 | 「网络好像有点慢，正在重试…」 |
| 首页失败 | 虚线框、`#ffb4a8`、可点击 | 「加载失败了，点这里重试」 |
| 未登录首页 | 虚线说明卡 | 「还没有登录 · 点右上角「登录」扫码，就能同步自己的歌单与每日推荐」 |
| 首页全空 | `.home-empty`（padding 40px 0、居中、12.5px、行高 1.9） | 「暂时没有拿到首页数据，检查一下网络或稍后再试」 |
| 队列空（面板/架子） | 居中 dim 12px | 「队列是空的」／「队列是空的，先去挑一首歌」 |
| 左架未登录 | 居中 dim 12px | 「登录后显示你的歌单」 |
| 歌词无内容 | 三段式占位（见 §9.5） | 歌名 / 歌手 / 提示 |
| 歌词加载中 | placeholder 单行 | 「歌词加载中…」 |
| 无播放 | 播放页标题区 | 「还没有播放任何歌曲」／「搜索一首歌开始播放」 |
| 播放地址失败 | toast 4800ms（未登录时追加括号说明） | 「这首歌暂时无法播放：<原因>（当前未登录，点右上角「登录」扫码后再试）」／「这首歌只能试听片段」 |
| 音频元素报错 | toast 2000ms + 700ms 后自动下一首 | 「音频加载失败，跳过这首」 |
| 后端断开 | toast 4000ms | 「后端连接失败：<message>」 |
| 切歌等待 | 播放条胶囊 | 「解析播放地址…」→「加载音频…」→「加载 N%」 |

**首页骨架（灰条）**：`style.css:510` 段是"我的歌单"加载态，形态为圆角灰条 `rgba(255,255,255,.03)` + 虚线边框，高约 36–40px，行内左对齐 12px dim 文案。WinForms 里用 Panel + 文案切换即可，不必逐帧动画。**没有 shimmer 流光骨架**。

---

## 4. 快捷键表（全部）

来源：`app.js:3035-3060` + `ui-motion.js:38-155`。

| 键 | 作用 | 生效条件 |
|---|---|---|
| `Space` | 播放 / 暂停 | 焦点不在 `input/textarea`（全局 Esc/Space 处理器会跳过输入框） |
| `→` | 快进 **5 秒** | 同上；无音频时无效果 |
| `←` | 后退 **5 秒** | 同上 |
| `↑` | 音量 **+0.05** | 同上 |
| `↓` | 音量 **−0.05** | 同上 |
| `Esc` | ① 退出清屏模式；② 关闭搜索下拉；③ 关闭队列/预设/歌单/登录面板；④（ui-motion 补）关闭设置面板与用户菜单 | 全局；输入框内只清空搜索 |
| `Ctrl+K` / `Cmd+K` | 聚焦并全选搜索框 | 全局 |
| `↑ / ↓`（搜索框内） | 在结果间循环移动高亮（`.kb-active`），并 `scrollIntoView(nearest)` | 下拉有结果 |
| `Enter`（搜索框内） | 播放当前高亮项（无高亮则第一项），并清除高亮 | 同上 |
| `Esc`（搜索框内） | 清空输入 + 收起下拉 + 清高亮 | 输入非空 |
| `Enter` / `Space`（卡片聚焦时） | 等同点击该卡片 | 焦点**正好在**卡片本身（不在内部按钮上） |

面板打开时点空白处也会关闭（`pointerdown` 捕获阶段，排除 `.side-panel` 与四个入口按钮），并移除 `mixer-open / settings-open`。

---

## 5. 播放模式

只有 **3 种**，不是 4 种（没有独立的"顺序播放一次"）。

| mode | 文案 | 图标 | 行为 |
|---|---|---|---|
| 0 | 列表循环 | 文字按钮（无图标） | `nextIndex(1) = (index+1+n) % n`，到尾部回到第一首 |
| 1 | 单曲循环 | 同上 | **自动**播完：`currentTime = 0` 再 `play()`（不重新解析地址）；**手动**点下一首仍按顺序切 |
| 2 | 随机播放 | 同上 | `n===1` 返回 0；否则 `rand(n)` 且不等于当前，直到取到不同 |

- 按钮初始文案在 HTML 里就写死「列表循环」，点击 `(mode+1)%3` 并 `toast(MODES[mode])`
- 上一首：`currentTime > 3s` → 回到 0；否则 `nextIndex(-1)`
- 随机模式下"上一首"也是随机（同一个 `nextIndex(-1)`，随机分支忽略 dir）
- 播完自动下一首走 `playNext(true)`；`ended` 事件触发；`error` 事件 700ms 后也走它

---

## 6. 队列行为

**队列的来源只有 4 种，且都是"整表替换"**：

1. 搜索结果点击 → `state.queue = 全部结果`，播点击的那条（索引即位置）
2. 首页/歌单详情点行 → `state.queue = 该歌单曲目`，播该行
3. 酷狗歌单/榜单链接导入（`importKgPlaylist`）→ 替换队列、`index=0`、自动播第一首，toast「已导入 N 首」
4. 续播恢复 → 从 `localStorage['mvplayer.resume']` 恢复 `queue + index + currentTime`

**已有操作**：

| 操作 | 效果 |
|---|---|
| 点队列面板行 | `playAt(i)`，当前项高亮（左 3px accent 条 + 底 `rgba(79,209,197,.1)` + 名字变 accent） |
| 点行内 ✕ | 从数组 `splice`，若删除项在当前项之前 `state.index--`，随后重渲染、更新计数 |
| 右侧 3D 架滚轮/点击 | 移动焦点；点焦点项 = 播放 |
| 切歌 | 双架焦点自动同步到新曲目；`up-next` 预告复位；歌词清空重载；播放条进入 loading |

**没有**：加入队列（追加）、插播、拖动排序、清空、去重、持久化（除续播快照外队列不落盘）。

> WinForms 若想补这些功能，属于**超出原版**的增强，建议先按原版复刻，再加"右键 → 加入队列 / 插播 / 上移下移 / 清空"。

---

## 7. 歌单架行为（汇总）

| | 左架「歌单架」 | 右架「播放队列」 |
|---|---|---|
| 内容 | 我的歌单（跨平台聚合：网易云/QQ/酷狗/汽水；含"每日推荐"入口） | `state.queue` |
| 数据源 | `api.meOverview()` / `api.minePlaylists(src)` | `state.queue` |
| 空态 | 「登录后显示你的歌单」 | 「队列是空的，先去挑一首歌」 |
| 滚轮 | 焦点 ±1，仅视觉 | 焦点 ±1，仅视觉 |
| 单击非焦点 | 焦点移过去 | 焦点移过去 |
| 单击焦点 | 打开歌单详情面板，整表替换队列 | `playAt` 播放当前焦点 |
| 双击 | 锁定 / 解锁（toast） | 锁定 / 解锁（toast） |
| 长按 620ms | 已锁定才生效 → 打开「全部歌单」列表 | 已锁定才生效 → 打开队列面板 |
| 悬停 | 架子浮出（`opacity 0→1`，`translateY(10px)→0`，`scale .97→1`） | 同 |
| 锁定后 | 常显 + accent 外环 + 头尾追加锁定文案 | 同 |

**呼出热区**：架子外扩 `26px / 34px` 的矩形，或屏幕左右边缘 16% 宽的竖带；`padY` 取 34 是为了避开顶栏与播放条。

---

## 8. 视觉反馈与动效

### 8.1 动效令牌（改节奏只改这里）

```
--ease-out:    cubic-bezier(.22,.8,.3,1)     /* 最常用：位移、缩放 */
--ease-spring: cubic-bezier(.34,1.56,.64,1)  /* 弹入、切换 */
--ease-soft:   cubic-bezier(.4,0,.2,1)       /* 淡入淡出 */
--t-fast:.14s  --t-mid:.24s  --t-slow:.42s
```

### 8.2 逐元素 hover / active / transition

| 元素 | hover | active | transition |
|---|---|---|---|
| 首页卡片 `.card` | `translateY(-4px)` + 阴影 + accent 边框；封面 `scale(1.045)` + `saturate(1.1) brightness(1.04)` | `translateY(-1px) scale(.993)` | transform .25s ease-out，封面 .55s |
| hero 卡 | 扫光 `::after`（`linear-gradient(105deg, transparent 34%, rgba(255,255,255,.09) 47%, transparent 60%)`，`2.6s linear infinite`） | — | opacity .3s |
| 搜索行 | `translateX(2px)` + 底 `.07` | `scale(.985)` + accent .22 | .14s |
| 队列行 | `translateX(3px)` + 底 `.06`；✕ 由 `scale(.8)` 变 1 | — | .16s |
| 预设行 | `translateX(2px)` | — | .18s |
| 通用按钮 `.ghost` | `translateY(-1px)`、底 `.11`、边框 `.2` | `scale(.97)` | .14s + transform .12s |
| 播放主按钮 | 底 accent .22 + `0 0 22px rgba(79,209,197,.25)` | `scale(.92)` | .12s |
| 来源标签 | `translateY(-1px)` | `scale(.96)` | .12s |
| 登录卡 | `translateY(-2px)` + 阴影 | — | .2s |
| 面板关闭按钮 | `rotate(90deg)` + 变白 | `scale(.95)` | .22s spring |
| 进度条 | 轨 3→5px，拖柄显现并 `scale(1.15)` | 拖柄 `scale(1.32)` | height .16s，knob .18s |
| 音量条 | 轨变 `rgba(255,255,255,.28)`；滑块 `scale(1.18)` | `scale(1.3)` | .16s |
| 喇叭图标 | `scale(1.12)` | 点击触发 `volPop`（50% 时 `scale(1.35)`，全程 .32s） | .16s spring |
| toast | — | — | 出入 .24s；`toastPop` .34s 从 `translate(-50%,14px) scale(.94)` |

### 8.3 呼吸灯（`tickPulse`，随 `timeupdate` 驱动）

- 取频谱前 **14 个 bin**（≈ 低频）平均，归一化 `bass`
- 节拍检测：`bass > .45` 且距上次节拍 > **240ms** → 记一次 beat
- `beat = max(0, 1 - (now - lastBeat)/240)`；`pulseSmooth += (min(1, bass*1.3 + beat*.55) - pulseSmooth) * .35`（平滑系数 .35）
- 强度：`pulse = min(1, smooth × gain)`，`gain = strong 1.35 / weak .75`
- 渲染：`scaleX(0.35 + pulse*0.65)`，`opacity = 0.35 + pulse*0.62`，`pulse > .62` 加 `.hot`（阴影加倍）
- 关闭：`opacity = 0`

**平滑灯的目视效果**：一条 3px 高频亮线，随低频鼓点从 35% 宽度胀到 100%，亮度随之上升，峰值时外发光明显。

### 8.4 液态玻璃（两套：静态 + 自适应）

静态玻璃（默认，零成本）——顶栏 / 播放条 / 架子：

```
background-color: rgba(10,14,22,.62)
background-image:
  radial-gradient(120% 160% at 12% -30%, rgba(255,255,255,.16), transparent 58%),
  linear-gradient(180deg, rgba(255,255,255,.12), rgba(255,255,255,.02) 46%, rgba(255,255,255,.07))
border: 1px solid rgba(255,255,255,.14)
box-shadow: inset 0 1px 0 rgba(255,255,255,.2), 0 18px 44px rgba(0,0,0,.45)
```

自适应升级（`initGlassAdaptive`）：每 60 帧算一次平均帧间隔——
- 平均 **≤17.0ms（≈57fps）** 连续 **6** 次 → 加 `body.glass-hi`，改用 `blur(14px) saturate(155%)`
- 平均 **≥20.5ms（<33fps）** 连续 **2** 次 → 移除，退回静态玻璃

> WinForms 对应：要么全用静态玻璃（推荐，性能稳），要么在窗口尺寸稳定后用缓存位图做一次模糊，别每帧算。

### 8.5 启动动画（三形态 + 兜底）

遮罩 `.boot`：`position:fixed; inset:0; z-index:200; display:grid; place-items:center`，背景 `radial-gradient(60% 50% at 50% 45%, #11182a, #05070d 70%)`，`transition:opacity .55s`；加 `.gone` → `opacity:0`，700ms 后 `display:none`。

| 形态 | 关键参数 |
|---|---|
| `3d`（默认） | canvas 动画，`playBoot3D(cv, {duration:2100, onDone})`；隐藏 DOM logo 与名称 |
| `disc` 唱片 | logo 108×108 变圆形黑胶（`radial-gradient(circle at 50% 50%, #1b2330 0 17%, #0b0f19 18% 100%)`），`discSpin 3.6s linear infinite`；光环 `ringBreath 2.6s ease-in-out infinite`；内圈虚线 `discSpin 8s reverse` |
| `standard` 标准 | 隐藏光环与粒子，只留 logo 弹入 + 进度线 |

- logo：108×108、radius 26、`#0b0f17`、边框 `rgba(255,255,255,.1)`、`0 0 60px rgba(79,209,197,.18)`，字母 "M" 62px `#eef2fa`
- 名称 "MVPlayer" 14px letter-spacing 6；进度线 156×2，内部 `i` 40% 宽 accent 渐变，`1.1s`
- 粒子点 `.boot-dots i`：4px 圆点、`background:var(--accent)`、`box-shadow:0 0 10px rgba(79,209,197,.9)`，从 `translate(var(--dx),var(--dy))` 汇聚到中心（`bootDotIn 1.15s cubic-bezier(.2,.8,.25,1)`，随机延迟 ≤.32s，`--dx/--dy` 由 `buildBootDots()` 按半径随机生成）。**设置里只暴露 3D / 唱片 / 标准三档**；CSS 另有 `data-style='particle'` 形态（logo 由 `bootAssemble 1.15s` 缩放旋转淡入 + `0 0 60px rgba(139,124,246,.55)` 紫色光晕 + 显示粒子点），只在旧配置残留时才会出现，复刻可忽略
- **兜底**：动画时长 +1.4s，即 `setTimeout(hideBoot, 3600)`；HTML 里另有 6 秒强制隐藏脚本。3D 抛错 → 回退到 `disc` 并 1.8s 后收起

### 8.6 `ui-motion.js` 到底做了什么（6 件事）

1. **键盘可达**：给 `.card / .sr-item / .queue-item / .preset-item` 补 `tabindex=0`、`role=button`（MutationObserver 增量扫描），并在焦点位于卡片本身时把 Enter/Space 转成 click
2. **搜索结果键盘导航**：↑↓ 循环、Enter 打开、Esc 清空输入；重渲染时自动收回高亮
3. **Ctrl/Cmd+K** 聚焦并全选搜索框
4. **Toast 重播动画**：监听内容变化，移除 `.show` → 强制 reflow → 再加回，避免连发时"硬闪"
5. **侧栏按钮 on 态同步**：监听 `preset/queue/settings` 面板的 class，同步顶部按钮的 `.on`（app.js 的"点外部关闭"没清按钮态）
6. **Esc 关设置面板与用户菜单**；**喇叭图标一键静音**（记忆上次音量，切图标 🔊/🔇，点击弹一下 `volPop`）

### 8.7 其它小细节（易漏）

- 全局滚动条：10px，滑块 `rgba(255,255,255,.1)` + 3px 透明边框（视觉宽 4px）+ radius 8，hover 变 `rgba(79,209,197,.45)`
- 所有可聚焦元素 `:focus-visible` 才有 2px 青环（鼠标点击不出环）
- `prefers-reduced-motion` 时全部动画/过渡压到 `0.01ms`
- 窗口控制按钮：30×30、radius 9、15px；关闭按钮 hover `rgba(255,74,92,.85)`
- 首页时钟 `HH:MM` 每 **15 秒**刷新
- 客户端 time 与服务端校正：问候语优先用 `/api/health` 返回的 `nowHour`（10 分钟内有效）
- 问候分档：<5 夜深了 / <11 上午好 / <13 中午好 / <18 下午好 / <23 晚上好 / 其余 夜深了
- 封面取色：封面加载完成后提取主/次色，实时改写 `--accent` / `--accent2` 与舞台辉光（WinForms 可用 GDI+ 取平均色 + 饱和度加权实现）

---

## 9. 歌词区交互

### 9.1 容器与布局（plain 模式，默认）

- `.lyrics`：`width:min(760px,86vw); height:232px; overflow:hidden`；播放页被覆写为 **`height:152px; flex:0 0 152px`**；上下渐隐 mask `transparent → #000 18% → #000 78% → transparent`
- `.lyrics-inner`：`position:absolute; left/right:0; top:0; transition:transform .5s cubic-bezier(.22,.75,.2,1)`；`will-change:transform`
- 居中方式：`inner.style.transform = translateY(box/2 - (lineTop + lineHeight/2) + manualY)`，即**当前行中心对齐容器中心**

### 9.2 行的四种状态（CSS 类）

| 类 | 视觉 |
|---|---|
| 普通（未到） | 字号 `var(--lyric-px,17.5px)`、行高 1.55、色 `rgba(--ly-fg,.58)`、`opacity:.78`、`scale(.945)`、`blur(.45px)`、垂直 padding 6px 横向 8px、居中 |
| `.near`（±1 行） | `opacity:1`、色 .95、`scale(.975)`、无模糊 |
| `.far`（≥3 行） | `opacity:.6`、色 .6、`blur(1.1px)` |
| `.past`（已过） | `opacity:.34`（色 .30） |
| `.active` | `opacity:1`、`scale(1)`、无模糊、字号 **+2px 或 ×1.12**、`font-weight:600`；文字用**卡拉 OK 渐变**（见 9.3）；`text-shadow` 在播放页为 `0 2px 14px rgba(0,0,0,.85), 0 0 30px rgba(0,0,0,.5)` |

### 9.3 卡拉 OK 逐字高亮（CSS 变量 `--p`）

激活行 `.ly-text` 的 `background-image`：

```
linear-gradient(90deg,
  rgb(var(--ly-hi)) 0%,
  rgb(var(--ly-hi)) calc(var(--p,0) * 100%),
  rgba(var(--ly-fg),.34~.5) calc(var(--p,0) * 100%),
  rgba(var(--ly-fg),.46~.62) 100%)
background-clip:text; color:transparent;
filter:drop-shadow(0 0 9~14px rgba(var(--ly-glow),.32~.42))
```

- `--ly-fg` = 当前行字体色 RGB 分量（如 `232,236,246`）
- `--ly-hi` = 主色向白插值 **72%**：`v + (255-v)*0.72`
- `--ly-glow` = 主色本身
- `--p` 每帧由 JS 写：`p = (currentTime - line.time) / (next.time - line.time)`，钳 0–1，钳底时长 **0.35s**，四舍五入到 **0.01**（值不变就不写 DOM）
- 另有 folia 模式的**逐字点亮**：目标 `prog >= (charIndex + 0.5)/charCount`，用指数包络 `cur += (target-cur) * (1-exp(-k*dt))`，`ATTACK=14 / RELEASE=4.5`，未唱字 opacity .5 → 唱到 .92

### 9.4 滚动与当前行（`js\lyrics.js`）

- 时间→行：**二分查找**最后一个 `line.time <= currentTime + 0.08`（80ms 提前量，跟手感）
- 行变化时：移除旧 `.active`，重算 `near/far/past`，`_layout()` 重排，`--p` 归零，回调 `onLine`
- plain 模式 `.lyrics-inner` 过渡 **0.5s** `cubic-bezier(.22,.75,.2,1)`（瞬时定位时加 `.no-anim` 去掉过渡）
- 多行滚动：一次只滚"当前行居中"，不预滚多行；上下各显示约 4–5 行（容器 152px / 行高约 27px）

### 9.5 手动滚动（原版唯一的歌词手势）

- **滚轮**：`manualY -= deltaY * 0.85`（`deltaMode===1` 时 `deltaY*16`），钳制 `±(scrollHeight - box*0.5)`，直接改 transform（带 `.no-anim` 避免 0.5s 拖尾）；停止滚动 **1.8 秒**后（或换行时）恢复自动居中
- **双击**：`manualY = 0` 并立即 `centerOn(active)`
- **没有点击行**、没有拖动进度、没有右键

### 9.6 翻译行

- 位置：主歌词下方 `margin-top:3px`；字号 **12px**；色 `var(--dim)`（激活行时 `rgba(--ly-hi,.72)`）；行高 1.4
- 合并规则：译文同样按 LRC 解析，对每一行主歌词取时间差 **< 1.2 秒**的最近一条译文，否则该行无译文
- 网易云特殊时间戳 `[00:00.00-1]` 的后缀 `-序号` 必须兼容（正则里带 `(?:-\d+)?`）；小数位按"百分秒/毫秒"补零到 3 位再除 1000

### 9.7 无歌词 / 纯音乐态（三段式）

主歌名 + 歌手 + 提示，三行分别用不同类：

| 行 | 类 | 样式 |
|---|---|---|
| 歌名 | `.ph-title` | 17px / 600 / `#eef2fa` |
| 歌手 | `.ph-artist` | 13px / 色 `.62` |
| 提示 | `.ph-hint` | 12.5px / 色 `.4` / letter-spacing .6 |

提示文案按来源决定：`纯音乐，请欣赏`（无歌词或只有制作署名）／`暂无歌词`／`该平台暂不支持歌词`（非网易云且映射失败）／`歌词加载失败`。整块 `.placeholder` 用 `14px`、`opacity:.7`、`line-height:1.7`。
判定规则（照抄才能不错判）：
- 制作署名正则 `CREDIT_RE = ^(作词|作曲|编曲|制作人|混音|母带|录音|出品|监制|吉他|贝斯|鼓|和声|弦乐|艺术|演唱|原唱|OP|SP|发行|统筹|封面|视觉|文案|策划)\s*[:：\-–—]?\s*\S`
- 占位文案正则 `LYRIC_PLACEHOLDER_RE = ^(纯音乐…|请欣赏|暂无歌词|无歌词|没有歌词|纯音乐|instrumental|music|♪+|\.{3,}|…+)$`（长度 >24 的句子不算）
- `isCreditOnly`：≤4 行且每行都是署名/占位 → 当纯音乐
- 过滤后行数为 0 但原始有行 → 也按纯音乐

**跨平台无歌词兜底**：非网易云的歌先用"歌名（不中再补歌手）"去网易云搜同名曲目取词，命中就复用；都没命中才显示"该平台暂不支持歌词"。

### 9.8 歌词外观可调（设置驱动）

- 字号：`--lyric-px` 直接写 `body.style`（11–34px）
- 颜色：`--ly-fg`（RGB 分量）、`--ly-hi`（插值）、`--ly-glow`
- 位置：`--lyric-x: lyricX*0.30 vw`、`--lyric-y: lyricY*0.22 vh`，作用于 `.now .lyrics{translate: var(--lyric-x) var(--lyric-y)}`
- 旧的 `data-lyric-size="small|large|huge"` 只作为 `--lyric-scale` 的倍数存在（0.88 / 1 / 1.16 / 1.34），滑块才是真值来源

---

## 10. WinForms 复刻指南（三个最大难点 + 控件映射）

### 10.1 三个最大难点（按风险排序）

**① 半透明 / 毛玻璃 / 多层背景的合成**
Electron 靠 CSS `backdrop-filter` + `mix-blend-mode`；WinForms 没有。可行方案：一个全窗口 `BufferedGraphics`/自定义 `OnPaint` 主画布，按 z 顺序逐层绘制：
`壁纸帧 → 3D 可视化（可降级为静态渐变+简化频谱）→ 顶部 120px 渐变暗角 → 各面板的半透明填充（预乘 alpha）`。
面板玻璃 = 「底色 62% + 顶部 1px 白 20% 线 + 内部径向高光」——**别做真模糊**；若要模糊，先把背景区域 Bitmap 缩到 1/8 做 3 次 box blur 再拉伸，并缓存，只在尺寸/壁纸变化时重算。
坑：`Control.BackColor` 不支持逐像素 alpha，必须自绘；子控件很多时用 `SetStyle(ControlStyles.OptimizedDoubleBuffer | AllPaintingInWmPaint | UserPaint, true)`，并考虑把静态面板预先画进 Bitmap。

**② 右侧/左侧 3D 卡片架的透视与命中测试**
原版是 CSS 3D `perspective:760px` + 每张卡独立 `translateZ/rotateX/scale`。WinForms 可用两种：
- 简单版：手算投影 —— 每张卡按 `d` 算 `y、scale、opacity、blur`，用 `Graphics.DrawImage` 绘到换算后的矩形，图层顺序按 `|d|` 逆序，**不做真 3D 旋转**（观感 90% 接近，成本极低）
- 精确版：`System.Drawing.Drawing2D.Matrix` 做 2D 仿射 + 自己算伪透视（`scale = hero/(hero + |d|*k)`），仍无法 `rotateX`（GDI+ 没有透视变换）；真正需要透视时引入 `System.Numerics` 手动投影 + 顶点绘制，成本高
命中测试：不要用 `Control` 子项，全在一个画布上按"卡片矩形"判定，`MouseWheel` 改焦点、`MouseDown` 记时间做 620ms 长按、`MouseDoubleClick` 切锁定。**长按要用 Timer 自测，WinForms 没有 pointer 长按语义。**

**③ 歌词：卡拉 OK 渐变 + 逐行居中 + 平滑滚动**
- 测量：`TextRenderer.MeasureText`（比 `Graphics.MeasureString` 更贴近 Win32 排版）；每行单独测宽高，缓存
- 绘制激活行的渐变文字：先 `GraphicsPath.AddString` 得到字形路径，`PathGradientBrush` 或 `LinearGradientBrush` + `SetClip(path)`，线性渐变取色标：0%→`--ly-hi`、`p*100%`→`--ly-hi`、`p*100%`→`--ly-fg@34%`、100%→`--ly-fg@46%`；发光用 `DrawString` 偏移多次低透明度实现（GDI+ 无 drop-shadow）
- 滚动：不要用 Timer 逐帧插值，直接用 `System.Windows.Forms.Timer` 30ms 做缓动（`easeOutCubic`，时长 500ms，起始值=当前偏移），或用 `Vector2.Lerp` 每帧逼近 0.15——注意原版是 CSS transition，观感是"500ms 平滑到位"，WinForms 需自己补这段
- 逐行状态：维护 `activeIndex`，每次变化时只重算 5 行的 class → 转为每行一个 `LyricLineStyle` 结构（透明度、缩放、模糊半径、是否 active）
- 模糊：GDI+ 不能模糊文字；`far` 行的 `blur(1.1px)` 可用"画两遍偏移 1px 的低透明副本"近似，或直接省略（属【加分】）

### 10.2 控件/绘制映射表

| Electron | WinForms 建议 |
|---|---|
| `body` 背景三层 | 主窗体 `OnPaint` 自绘（壁纸帧 + 渐变 + 暗角） |
| `.topbar` | 自绘 58px 顶栏 + 无边框窗体拖动（`WM_NCHITTEST` 返回 `HTCAPTION`，按钮区域返回 `HTCLIENT`） |
| 搜索框 | `TextBox`（无边框，`BackColor` 用自绘圆角 Panel 垫底）或完全自绘 + 隐藏的输入框承接输入法 |
| 搜索下拉 | 无边框 `Form`（`ShowInTaskbar=false`、`TopMost`）或主窗体顶层自绘面板（后者简单但会遮住输入光标层级） |
| 右侧面板 | 自绘 Panel + 用 `Timer` 做 340ms 位移缓动（或用 60fps 自算 `easeOutCubic`） |
| 播放条 | 自绘 Panel（含进度条、按钮热区、文字） |
| 进度条拖动 | 自绘 + `MouseDown/Move/Up`，按下即 seek（不要松手才 seek） |
| 音量 | 自绘滑块（`TrackBar` 样式无法做到 3px 细轨） |
| 左右 3D 架 | 自绘画布（见 10.1②） |
| 队列列表 | `ListBox` 自绘（`DrawMode=OwnerDrawFixed`，项高 46–52px）或 `FlowLayoutPanel` + 自绘行 |
| 设置面板 | `FlowLayoutPanel` + 自绘行控件（开关/分段/滑块三种自定义控件） |
| 调音台推子 | 10 个自绘竖向滑块（22×132） |
| Toast | 无边框 `Form`（`TransparencyKey` 不行，用 `Opacity` + 分层窗体）或主窗体顶层自绘 |
| 桌面歌词 | 独立无边框 `Form`：`TransparencyKey` + `TopMost` + 每 260ms 轮询 |
| 启动动画 | 全屏无边框 `Form` + 定时器绘制（3D 版可降级为唱片/标准） |

### 10.3 建议实施顺序

1. **骨架**：无边框窗口 + 三行布局 + 自绘顶栏/播放条 + 静态玻璃质感 + 设计令牌常量（对齐 `Theme.cs`）
2. **播放链路**：搜索下拉（先用 `ListBox` 保证能用）→ 队列 → 进度/音量/模式/快捷键
3. **歌词**：plain 模式 + 当前行渐变 + 双击回中/滚轮
4. **面板**：队列/预设/设置/登录（四宫格状态机是"最重的一块 UI"，可先只做 `idle/waiting/logged/error` 四态）
5. **3D 架**（视觉大招，但工作量集中）
6. **加分项**：调音台、贴纸、桌面歌词、DSH、启动动画三形态、呼吸灯

---

## 附录 A：源码→本文对照（便于复核）

| 主题 | 位置 |
|---|---|
| 设计令牌 | `style.css:1-30` |
| 顶栏/搜索/来源徽标 | `style.css:78-394` |
| 首页卡片/hero | `style.css:415-604` |
| 播放页与歌词 | `style.css:605-810` |
| 播放条 | `style.css:811-953` |
| 侧面板/队列/预设/modal/toast | `style.css:954-1295` |
| v0.6 层（boot/pulse/now-card/up-next/queue 行/头像菜单） | `style.css:1370-1565` |
| 播放页 3D 架 / 双架 | `style.css:1622-1900` |
| 设置面板 | `style.css:1903-1938` |
| 登录四宫格 | `style.css:2076-2195` |
| 动效层（ease/t-fast/逐元素 hover） | `style.css:2197-2418` |
| 调音台样式 | `style.css:2577-2638` |
| 静态液态玻璃 / glass-hi | `style.css:2672-2712` |
| 贴纸与桌面组件 | `style.css:2733-2903` |
| 层级表 / 低性能 / 小屏收敛 | `style.css:2905-2965` |
| 设置项定义与渲染 | `app.js:7-18`、`app.js:3167-3558` |
| 播放/解析/加载态 | `app.js:594-810` |
| 呼吸灯 | `app.js:811-865`、`882-925` |
| 搜索/历史/缓存 | `app.js:1537-1835` |
| 队列面板 | `app.js:1836-1886` |
| 首页渲染 | `app.js:1887-2015` |
| 双 3D 架布局与交互 | `app.js:2016-2273` |
| 清屏 | `app.js:2298-2340` |
| 歌单详情 | `app.js:2535-2604` |
| 桌面歌词同步 | `app.js:2605-2658` |
| 登录状态机 | `app.js:2659-3034` |
| 快捷键 | `app.js:3035-3060` |
| 调音台逻辑 | `app.js:3588-3776` |
| 贴纸/组件 | `app.js:3936-4253` |
| 液态玻璃自适应 | `app.js:4453-4492` |
| 歌词解析/排版/滚动 | `js\lyrics.js` 全文（`FOLIA` 参数在 68-76） |
| 键盘可达/搜索导航/静音 | `js\ui-motion.js` 全文 |
| 桌面歌词窗 | `lyrics.html` 全文 |
