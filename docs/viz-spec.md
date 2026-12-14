# MVPlayer 可视化预设 · 视觉规格书

> 目的：把 Electron 版 MVPlayer 的全部可视化预设，精确还原到 C# WinForms + GDI+（无 WebGL）原生版。
> 本文所有数值均从源码抄录，并标注出处（`文件:行号`）。可对照源码复核。
>
> 源码基线：`D:\MVPlayer\app\public\js\`，`index.html` 引用 `app.js?v=202611132230`。
> 调研范围：`app.js`(171178 B)、`glviz2.js`(42002 B)、`folia.js`(48298 B)、`folia-gl.js`(40370 B)、`folia-modes.js`(40499 B)、`lyrics.js`(15822 B)、`boot3d.js`(10840 B)；`viz.js`、`glviz.js` 为**废弃实现**（无人 import），仅在附录 B 作为 GDI+ 移植参考。

---

## 目录

- [0. 全局约定（音频特征 / 调色板 / 设置项）](#0-全局约定)
  - [0.1 预设总表（权威）](#01-预设总表权威)
  - [0.2 音频总线与频谱语义](#02-音频总线与频谱语义)
  - [0.3 八段频段特征（glviz2 公式）](#03-八段频段特征glviz2-公式)
  - [0.4 全局节拍 pulseLevel（app.js 公式）](#04-全局节拍-pulselevelappjs-公式)
  - [0.5 封面调色板提取 extractPalette](#05-封面调色板提取-extractpalette)
  - [0.6 用户可调项 → 内部参数映射](#06-用户可调项--内部参数映射)
  - [0.7 C# 侧数据通路落地建议](#07-c-侧数据通路落地建议)
- [1. 预设 cover · 封面粒子](#1-预设-cover--封面粒子)
- [2. 预设 bars · 音域回响](#2-预设-bars--音域回响)
- [3. 预设 lyrics · 歌词运镜（Folia 文章运镜）](#3-预设-lyrics--歌词运镜folia-文章运镜)
- [4. 预设 lyrics-nebbia · 雾笺](#4-预设-lyrics-nebbia--雾笺)
- [5. 预设 lyrics-diorama · 镜台](#5-预设-lyrics-diorama--镜台)
- [6. 预设 lyrics-flash · 霓虹字卡](#6-预设-lyrics-flash--霓虹字卡)
- [7. 预设 lyrics-liquid · 流影](#7-预设-lyrics-liquid--流影)
- [8. 预设 wallpaper · 壁纸](#8-预设-wallpaper--壁纸)
- [9. 启动动画 boot3d](#9-启动动画-boot3d)
- [附录 A 共用数学与算法](#附录-a-共用算法与工具)
- [附录 B 旧 Canvas2D 实现参考（viz.js）](#附录-b-vizjs-旧实现7-预设已废弃)
- [附录 C 必须还原 vs 可简化](#附录-c-必须还原-vs-可简化总表)
- [附录 D GDI+ 渲染工程总纲](#附录-d-gdi-工程总纲)
- [附录 E 快速索引：源码 → 规格](#附录-e-快速索引源码--规格)

> 读法建议：只想看图怎么动 → 每章第 2 节；想写代码 → 第 4 节 + 附录 A/D；想排期 → 附录 C/D.4。

---

## 0. 全局约定

### 0.1 预设总表（权威）

注册表在 `app.js:529-539`：先取 `BASE_PRESETS = viz.presets`（`viz` 是 `glviz2.js` 的 `GLVisualizer` 实例），剔除 `off`，再拼上 folia 系与壁纸。最终 UI 里一共 **8 项**（`app.js:1288` 起「视觉预设」面板）：

| # | id | 中文名 | hint（面板副标题，原文） | 实现文件 | 实现类/函数 | 渲染技术 |
|---|----|--------|--------------------------|----------|-------------|----------|
| 1 | `cover` | **封面**（旧版叫「封面粒子」） | — | `glviz2.js` | `GLVisualizer._renderCover` / `VS_COVER`+`FS_COVER` | WebGL2 点阵（7921 点） |
| 2 | `bars` | **音域回响** | — | `glviz2.js` | `GLVisualizer._renderTerrain` / `VS_TERRAIN`+`FS_TERRAIN` | WebGL2 实例化立方体（4096） |
| 3 | `lyrics` | **歌词运镜** | 文字静止，镜头在歌词文章间飞行 | `folia.js` | `FoliaStage`（`article` 模式） | Canvas2D 文字排版 + 相机弹簧 |
| 4 | `lyrics-nebbia` | **雾笺** | 雨夜车窗，手指抹开雾气才看得见歌词 | `folia-gl.js` → `NebbiaScene`（GL 可用时）<br>`folia-modes.js` → `NebbiaMode`（回退） | 全屏 shader / Canvas2D 离屏合成 |
| 5 | `lyrics-diorama` | **镜台** | 歌词立成一行行发光牌匾，隧道纵深 | `folia-gl.js` → `DioramaScene`<br>`folia-modes.js` → `DioramaMode` | 透视图集 quad + 点云 / Canvas2D 仿射贴图 |
| 6 | `lyrics-flash` | **霓虹字卡** | 整屏随封面发光，中央衬线大字，几何框跟着鼓点变形 | `folia-modes.js` → `FlashMode` | **只有 Canvas2D 版** |
| 7 | `lyrics-liquid` | **流影** | 液体流动的墨绿背景，白色衬线歌词逐词亮起，细线取景框 | `folia-modes.js` → `LiquidMode` | **只有 Canvas2D 版** |
| 8 | `wallpaper` | **壁纸** | 用你自己的视频壁纸当主视觉（可叠加贴纸） | `app.js` | 视频层 + 贴纸，非可视化预设 | HTML video |

> 注 1：`glviz2.js:7-11` 的 `PRESETS` 只有 `cover`(名「封面」)、`bars`(名「音域回响」)、`off`(名「关闭」)，`off` 在 `app.js:529` 被过滤，只作「关闭可视化」用。
> 注 2：「**封面粒子**」这个名字来自废弃的 `viz.js:8`（`{id:'cover', name:'封面粒子', hint:'封面炸成 3D 粒子云'}`）。当前 Electron 版实际显示的是「封面」。原生版若想沿用用户记忆，UI 标签写「封面粒子」也无妨，但**实现必须按第 1 章**，不是 `viz.js`。
> 注 3：`app.js:1374` 的 `setPreset(id)` 分流：`lyrics` → folia `article`；`lyrics-*` → `id.slice(7)` 交给 `foliaStage.setMode()`；`dsh:` 前缀 → 用户自定义模式；`wallpaper` → CSS `mode-wallpaper`；其余交给 `viz.setPreset(id)`。
> 注 4：`folia.js:140-147` 里 `setMode` **优先** `createGLMode(next,...)`（`folia-gl.js`），抛错才退回 `createFoliaMode(next)`（`folia-modes.js`）；GL 连续失效 2 次后本次运行强制 2D（`folia.js` 的 `_glDisabled`）。所以线上「镜台/雾笺」默认跑 WebGL 版，2D 版是降级路径——**GDI+ 复刻应以 2D 版为蓝本**，GL 版的差异单独标注。

### 0.2 音频总线与频谱语义

Electron 端（`app.js:433-479`）：

```
mediaSource(HTMLAudio) → 10 段 EQ(BiquadFilter) → preGain → AnalyserNode → destination
AnalyserNode: fftSize = 2048, smoothingTimeConstant = 0.76,
              minDecibels = -100, maxDecibels = -30（默认值，未改动）
frequencyBinCount = 1024
bin 带宽 = sampleRate / fftSize ≈ 44100/2048 = 21.53 Hz（48k 时 23.44 Hz）
```

可视化每帧读三样东西：

| 数据 | 调用 | 用途 |
|------|------|------|
| 幅值谱 | `getByteFrequencyData(Uint8Array(1024))` | 分段能量 → 起伏/颜色 |
| 时域波形 | `getByteTimeDomainData(Uint8Array(2048))` | RMS 音量 |
| 全局节拍 | `pulseLevel()`（见 0.4） | 呼吸、发光、字卡缩放 |

**C# 侧语义对齐（重要）**：`getByteFrequencyData` 的语义是

```
mag[k] = |FFT_k| / fftSize            （归一化幅值，0..1 上下）
db[k]  = 20 * log10(mag[k])            （clamp 到 [minDecibels, maxDecibels]）
byte[k]= round(255 * (db[k] + 100) / 70)
并且逐 bin 做一阶平滑：mag = τ*mag_prev + (1-τ)*mag，τ = 0.76（线性幅度域）
```

原生版不接 WebAudio，建议在 `AudioEngine` 旁边挂一个 **WASAPI 环回采集 + 自写 FFT**（`WasapiLoopbackCapture` → 48kHz float 交织 → 下混单声道 → 2048 点 Blackman-Harris 窗 → real FFT → 同上映射）。参数取 `fftSize=2048`、`sr=48000`（bin=23.44 Hz）、`τ=0.76`、`dbFloor=-100`、`dbCeil=-30`，并在设置里留 `dbFloor/dbCeil` 两个隐藏标定值，方便用 1 kHz 正弦把峰值对到 255。

> 为什么必须真频谱：现有 `D:\MVPlayer-Native\src\Program.cs:512` 是时间驱动的伪脉冲（`_pulse += 0.06` + 两条正弦相乘），观感与音乐无关。所有预设的「灵魂」都建立在频谱分段与 onset 上，伪数据只能做「呼吸」，做不出「低频砸下去、高频针爆起来」。这是复刻的第一优先级工程项。

### 0.3 八段频段特征（glviz2 公式）

`glviz2.js:576-627`，封面与音域回响共用。`ranges` 是物理频率（Hz），运行时按 `sampleRate/fftSize` 换算成 bin：

```js
ranges = [[38,74],[52,165],[165,420],[420,2600],[2600,6200],[6200,9000],[9000,14000],[14000,16000]]
exps   = [0.78, 0.78, 0.86, 0.86, 0.88, 0.92, 0.92, 0.94]
```

逐段：

```
raw[b]    = sqrt( mean( freq[i]^2 ) ) / 255        // 段内 RMS，i ∈ 该段 bin 区间
peaks[b]  = max(peaks[b] * 0.993, raw[b], 0.02)    // 自适应峰值，慢衰减 0.993/帧
norm[b]   = min(1, ( raw[b] / (peaks[b] * 0.70) ) ^ exps[b])
target[b] = norm[b] * 0.85
smooth[b] += (target[b] - smooth[b]) * (1 - exp(-dt*14))   // 与帧率无关的平滑
bands[b]  = smooth[b]
```

其余全局量：

```
rms    = sqrt( mean( ((wave[i]-128)/128)^2 ) )
energy = min(1, rms * 3.2)
onset  = max(0, bands[1] - prevBands[1])           // 低频上升沿
beat/kick 触发： if (onset > 0.10 && bands[1] > 0.30) { beat = 1; kick = min(1.4, kick + 0.85); }
衰减： beat *= exp(-dt * 6.5)      kick *= exp(-dt * 4.2)
不播放时： smooth[b] += (0 - smooth[b]) * 0.15    beat *= exp(-dt*6)   kick *= exp(-dt*5)
另有一份「配色用低频」：beatLevel = min(1, mean(freq[0..23]) / 170)   （glviz2.js:911-923）
```

`bands[0]`=38–74 Hz（超低音/底鼓身体）、`bands[1]`=52–165 Hz（**节拍主判据**）、`bands[2]`=165–420（低中）、`bands[3]`=420–2600（人声/主旋律）、`bands[4]`=2600–6200（齿音）、`bands[5..7]`=高频（针状细节、白色涟漪）。

### 0.4 全局节拍 pulseLevel（app.js 公式）

`app.js:814-829`，喂给 FoliaStage（`app.js:522` 的 `getPulse: () => pulseLevel()`）与 UI 呼吸灯。它比 glviz2 的 `beat` 更「音乐化」：

```js
bass      = mean(freq[0 .. min(14,n)]) / 255          // 前 14 个 bin ≈ 0–300 Hz
if (bass > 0.45 && now - lastPulseBeat > 240) lastPulseBeat = now
beatAge   = (now - lastPulseBeat) / 240
beat      = max(0, 1 - beatAge)                       // 240ms 硬衰减
pulseSmooth += (min(1, bass*1.3 + beat*0.55) - pulseSmooth) * 0.35
return pulseSmooth                                     // 不播放时 *0.6
```

FoliaStage 内部再平滑一次：`setPulse(v)` → `pulse += (v - pulse) * 0.45`（`folia.js:248-252`）。

### 0.5 封面调色板提取 extractPalette

`glviz2.js:43-83`。做法：封面缩到 **24×24**，丢弃 `lum < 0.06` 的像素，然后

```
mean  = 有效像素 RGB 均值
var   = 方差（每通道）
primary   = capLum(mean * 1.12 + 8,                        maxLum 0.56)
secondary = capLum(mean * 0.75 + [24,20,30] + sqrt(var),   maxLum 0.62)
capLum：按亮度封顶，不改色相（o = lum/maxLum, 若 o>1 则 so = (1 - 1/o)/o, rgb *= so）
fallback：{ primary:'#4f6bd8', secondary:'#7b5cd6' }
```

结果用途：`viz.setPalette(primary, secondary)`（着色器的 `uCool/uWarm`、folia 的 `accent/secondary`）、CSS 变量 `--accent/--accent2`、`stageGlow` 的径向渐变。

> 原生版建议：同样的 24×24 缩略 + 均值/方差，输出两个 `Color`。**必须做**，因为「整屏随封面发光」是这套视觉的魂；纯黑/纯白封面要能退化到默认配色（`#4f6bd8`/`#7b5cd6`）。

### 0.6 用户可调项 → 内部参数映射

设置面板在 `app.js:3464-3499`（「可视化」组）与 `app.js:3222-3266`（applySettings）。

| UI 标签 | 选项 | 内部值 | 作用点 |
|---------|------|--------|--------|
| 灵敏度 | 弱 / 标准 / 强 | `sens = 0.66 / 1 / 1.45` | `uAmp = 0.9 * sens`（音域回响平均起伏幅度） |
| 帧率上限 | 30 / 45 / 60 | `maxFps` | 主循环节流（`glviz2.js:853`） |
| 封面粒子密度 | 疏 / 标准 / 密 | `density = 72 / 88 / 128` | 封面点阵网格边长（clamp 到 88..183） |
| 粒子大小 | 小 / 标准 / 大 | `pointSize = 0.72 / 1 / 1.45` | 点精灵基准尺寸倍率 |
| 清屏亮度 | 暗 / 中 / 亮 | — | 清屏模式背景明暗（非预设内） |
| 音域回响·俯角 | 0.55–1.30 步 0.05（默认 **0.95**） | `barsPitch` | 音域回响相机俯角 |
| 音域回响·远近 | 50–120 步 2（默认 **72**） | `barsDist` | 音域回响相机距离 |
| 封面自转 | 开/关 | `autoSpin`（默认 **false**） | `tYaw += dt * 0.32` |
| 歌词字号 | 11–34 px（默认 **17.5**） | CSS `--lyric-px` | 仅 DOM 歌词层，不影响 folia |
| 歌词颜色 | 色板 | `lyricColorHex`（默认 `#e8ecf6`） | `foliaStage.setLyricTint()` |

密度细节（源码行为，注意有个坑）：`setDensity(g)` 只做 `clamp(88,183)`，`_buildCover` 额外做 `g|1` 取奇数，而构造函数直接初始化为 `density=88 → _buildCover(88) → 89 → 89² = 7921` 点。默认设置下 `setDensity(88)` 因 `g === this.density` 提前返回，**保持 7921 点**；只有「密」(128) 会真正重建（128² = 16384 点）；「疏」(72) 被下限夹到 88，若从「密」切回「疏」会重建为 89²（因为 `_buildCover` 里再 `|1`）。原生版不要复制这个歧义，直接按 88×88 / 96×96 / 128×128 三档固定。

### 0.7 C# 侧数据通路落地建议

目标：数据流形状与 JS 一致，预设代码可以「照抄公式」。

```csharp
// 新增 src/Visual/VizData.cs
public struct BandState {                 // 与 glviz2 一一对应
    public float[] Bands;                 // 8 段，0..1（已 smooth）
    public float[] Peaks;                 // 8 段自适应峰值
    public float Rms, Energy;             // energy = min(1, rms*3.2)
    public float Bass, Mid, Treble;       // 旧 viz.js 用（可留）
    public float Onset, Beat, Kick;       // 节拍
    public float BeatLevel;               // 配色低频 = mean(freq[0..23])/170
    public float Pulse;                   // app.js pulseLevel()，0..1
    public float[] Freq;                  // 长度 1024 的 byte 谱（0..255）
    public float[] Wave;                  // 长度 2048 的 0..255 波形
}

// 新增 src/Visual/SpectrumTap.cs
// WasapiLoopbackCapture(48k float) → ring buffer 2048 → Blackman 窗 → FFT →
// mag=2*sqrt(re²+im²)/N → byte 映射（0.2 节的公式）→ 平滑 τ=0.76
// 每帧 Update(dt) 计算 BandState（公式见 0.3/0.4）
```

`AudioEngine` 不需要改动，`SpectrumTap` 独立采集系统混音即可（WPF MediaPlayer 的声音会进环回）。注意「暂停时视觉应停」：用 `_player.State == Playing` 门控 `Update()` 的音频分支，走「不播放」衰减路径。

---

## 1. 预设 cover · 封面粒子

### 1.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `cover` / **封面**（旧版 `viz.js` 里叫「封面粒子」） |
| 实现 | `glviz2.js`：`GLVisualizer`，`setCover()` 生成贴图，`_renderCover()` 绘制 |
| 主着色器 | `VS_COVER`（`glviz2.js:159-227`）、`FS_COVER`（`229-245`） |
| 点阵 | 网格 `g = 89`（默认）→ **7921 个点**；高密度 128² = 16384 |
| 贴图 | 256×256 RGBA：`r=depth`、`g=edge`、`b=混合`、`a=lum*ex`（A 通道贴图）+ 同尺寸调色贴图 |
| 世界平面 | `uPlane = 4.8` × 4.8，位于 z≈0，正对镜头 |
| 起伏总增益 | `uK = 1.6 * 0.85 = 1.36` |
| 深度浮雕 | `uDepth = 0.35` |
| 点大小 | `26.0 / dist * pointSize * dpr`，clamp **0.6 .. 26.0**；bloom 层 **×2.15**；再 × `(0.85 + rand*0.4)` |
| 相机 | `eye = [0, 0, 7.4*zoom*(1 - punchT*0.2)]`，`center = [0,0,0]`，`fovy = 50°`，near 0.1 / far 400 |
| 初始俯角 | `cam.pitch = 0.16`（UI 切到 cover 时把 `tPitch` 夹到 ≤0.30） |
| 调色板 | `palette[0]/[1]` 来自封面提取；背景 `uBase=palette0*0.06`、`uCool=palette0*0.5`、`uWarm=palette1*0.5` |
| 自适应曝光 | `ex = clamp(pow(0.46/max(0.08,mean), 0.55), 0.55, 2.30)` |
| bloom 强度 | `coverBloomAmt = clamp(1.16 - mean*0.72, 0.42, 1.12)` |
| 默认帧率 | 30（`maxFps`） |

**前提**：`_render` 里是 `if (preset==='cover' && this.depthTex)`（`glviz2.js:950`）。没加载封面时**只画背景**，不画任何粒子。原生版建议给无封面时一个兜底：用调色板渐变的抽象点阵（可选，不属于原行为）。

### 1.2 视觉描述

**静态观感**：一张专辑封面被拆成近 8000 个**圆形发光点**，铺成一块正对镜头的方阵。每个点的颜色就是封面该位置的颜色（gamma 1.10），但深色像素被「抬亮」成冷蓝（`vec3(0.22,0.34,0.58)`，混合量 `darkLift*0.82`），所以纯黑封面也能看见一片幽蓝星点，不会糊成黑洞。点尺寸随距离变化，画面中心略大、边缘略小；每个点的边缘有 `rim` 提亮/压暗，看起来像小玻璃珠而不是平贴圆片。

背景：以调色板主色为中心的径向辉光（强度约 `0.10 + bass*0.16 + energy*0.06`），加两团偏移光斑（`(-0.28,0.16)` 强度 0.035、`(0.3,-0.2)` 0.03），加暗角（边缘压暗 55%），加 1.2% 的胶片噪点。整体是「深蓝黑房间里，一块发光的封面点云悬浮着」。

深度：贴图的 `depth` 通道（0..1）直接乘进 z（`(depth-0.5)*0.35*depth*1.40`），所以**封面上亮的地方往前凸、暗的地方往里凹**，像浮雕。这就是它比「平面图片」像 3D 的关键。

**动态行为**：
- **待机**：点阵像一层被微风吹过的水面——低频给一层大尺度的慢起伏（`snoise(g*0.35, t*0.22) * bass * 0.42`），中频给局部涌动（两层噪声 `n1*0.6+n2*0.4`，乘 `0.55*midMask`），高频给每个点独立的细碎抖动（`snoise(g*6.5, t*3.2 + rand*20) * treble * 0.18`）。
- **低频砸下**：每次 `onset > 0.12`（低频上升沿）生成 2~3 个涟漪，从封面上随机一点扩散——先是一个「鼓包」往前顶（宽 `0.55+age*0.55`，随年龄变宽变浅），随后一道环状波纹向外推（前沿 `age*2.1`，环宽 `0.20+age*0.12`），存活 2 秒，最多 12 个并存。看起来像往水面丢石子。
- **推镜（punch）**：点击封面 / 切歌会 `punch(1)`，相机瞬间推近 20%，0.6 秒内线性恢复（`punchT -= dt*1.6`）。
- **旋转**：默认不转；开「封面自转」后 `tYaw += dt*0.32`。拖动时整个点阵绕自身 yaw/pitch 转（相机不动，平面用相机基向量做 billboard），松手有惯性（`spinVel *= 0.90^(dt*60)`）。
- **光晕**：每个点画两遍——第一遍正常 alpha（`a*0.92`），第二遍加法混合、点尺寸放大 2.15 倍、颜色压到 0.88 上限，形成「实心核 + 大光晕」的伪 bloom。亮色封面会自动收 bloom（`coverBloomAmt` 最低 0.42），避免白底专辑糊成一片白。

### 1.3 数据通路

| 输入 | 取自 | 用法（原文公式） |
|------|------|------------------|
| `uBass` | `bands[1]`（52–165 Hz） | 大尺度起伏 `z += snoise(vec3(g*0.35, t*0.22)) * bass * 0.42` |
| `uMid` | `bands[3]`（420–2600 Hz） | 中尺度涌动 `z += (n1*0.6 + n2*0.4) * mid * 0.55 * midMask`，`midMask = 0.55+0.45*(snoise(vec3(g*0.6, t*0.12))*0.5+0.5)` |
| `uTreble` | `bands[6]`（9000–14000 Hz） | 每点细碎抖动 `z += snoise(vec3(g*6.5, t*3.2 + rand*20)) * treble * 0.18` |
| `uRipples[12]` | 低频 onset 触发 | `x,y,age,str`；`str = 0.65 + bands[1]*1.4 + rand*0.25`，寿命 2.0s，冷却 0.32s，容量 12 |
| `punchT` | UI/切歌 | 相机距离 ×(1 - punchT*0.2) |
| `time` | 播放器时间 | 所有噪声的第三维 |
| `rand` | 每点固定随机 0..1 | 相位去相关 |
| 贴图四通道 | `setCover` 预计算 | r=depth, g=edge, b=mix, a=lum*ex（见 1.4.1） |

**注意**：点阵的 y 起伏是纯 GPU 顶点位移，与音频段一一对应，但**音频到视觉的映射是非线性的**：`bands[b]` 已经过 `pow(raw/(peak*0.7), exp)` 归一化（0.3 节），所以视觉上是「每段自己的相对强度」而不是绝对音量。

### 1.4 渲染算法核心

#### 1.4.1 封面贴图预处理（`setCover`，`glviz2.js:678-759`）

这是整个预设最重要的预处理，决定了「像不像」。

```
1) 封面 → 256×256 OffscreenCanvas，取 RGBA
2) lum[i] = (r*0.299 + g*0.587 + b*0.114) / 255
3) mean = mean(lum)；ex   = clamp(pow(0.46/max(0.08,mean), 0.55), 0.55, 2.30)
                    bloomAmt = clamp(1.16 - mean*0.72, 0.42, 1.12)
4) b2 = 对 lum 做两次「半径 4 的盒式模糊」（先横后竖，各 9 像素）   → 局部平均亮度
5) Sobel：
     gx = Σ sobelX * lum, gy = Σ sobelY * lum
     edge[i] = min(1, hypot(gx,gy) * 6 * 1.4)
6) relief[i] = clamp((b2[i] - mean) * 1.25 + 0.52, 0, 1)
   centre    = max(0, 1 - hypot(u-0.5, v-0.5))          // 0..1 中心权重
   depth[i]  = min(1, relief*0.52 + centre*0.55)
7) A 通道贴图 = [ depth, edge, min(1, depth*0.6 + edge*0.5), min(1, lum*ex) ]
8) C 通道贴图（调色）：每个通道先乘 ex，再做高光软膝：
     if (v > 0.86) v = 0.86 + (v-0.86) / (1 + (v-0.86)*3.4)
```

> 细节：`depth` 混了 0.55 的「中心权重」，所以即使封面完全平坦，中心也会整体前凸一点，点阵不会像一张纸。

#### 1.4.2 每点顶点位移（`VS_COVER`）

```glsl
pos = uCenter + uRight*((g.x-0.5)*uPlane) + uUp*((g.y-0.5)*uPlane);   // 平面上的世界位置
z = 0;

// (a) 涟漪：12 个槽位
for i in 0..11:
    if (rp.w <= 0.001) continue;
    d      = length(pos.xy - rp.xy);
    life   = 1 - clamp(age/2.0, 0, 1);
    bulgeW = 0.55 + age*0.55;
    bulge  = exp(-(d*d)/(bulgeW*bulgeW)) * life*life * rp.w;      // 中心鼓包
    front  = age*2.1;
    ringW  = 0.20 + age*0.12;
    ring   = exp(-pow((d-front)/ringW, 2)) * life * rp.w;          // 扩散环
    z += (bulge*0.55 + ring*0.75);
z *= 1.30;

// (b) 中频涌动
n1 = snoise(vec3(g*2.0, time*0.28) * 1.4);
n2 = snoise(vec3(g*2.0, time*0.28) * 2.8 + 13.7);
midMask = 0.55 + 0.45*(snoise(vec3(g*0.6, time*0.12))*0.5+0.5);
z += (n1*0.6 + n2*0.4) * uMid * 0.55 * midMask;

// (c) 高频细抖
z += snoise(vec3(g*6.5, time*3.2 + rand*20)) * uTreble * 0.18;

// (d) 低频大起伏
z += snoise(vec3(g*0.35, time*0.22)) * uBass * 0.42;

// (e) 封面浮雕
z += (depth - 0.5) * uDepth * depth * 1.40;

z *= uK;                       // uK = 1.36
pos += uFwd * z;

// 投影 & 点大小
dist = max(2.0, length(pos - uEye));
base = 26.0 / dist * uPoint * uPixel;
gl_PointSize = clamp(base * (uBloom>0.5 ? 2.15 : 1.0) * (0.85 + rand*0.4), 0.6, 26.0);

// 颜色
col  = pow(texture(uColorTex, uv).rgb, 1.10);
darkLift = clamp(1.0 - lum*6.5, 0, 1);
col  = mix(col, max(col, vec3(0.22,0.34,0.58)), darkLift*0.82);
vColor = col * (0.55 + lum*0.45);
```

#### 1.4.3 点精灵与两遍混合（`FS_COVER`）

```glsl
p = gl_PointCoord*2 - 1;  r = dot(p,p);
if (r > 1.0) discard;
a   = pow(1.0 - r, 2.4);                         // 中心亮、边缘快速衰减
rim = smoothstep(0.44, 0.94, sqrt(r));
col = vColor + rim * (vLum > 0.5 ? -0.18 : 0.16) * 0.72;  // 亮封面压暗边、暗封面提亮边

if (uBloom > 0.5)  // 第二遍：加法
    frag = vec4( min(col*1.15, vec3(0.88)) * a * uBloomAmt,
                 a * 0.15 * uBloomAmt );
else               // 第一遍：正常混合
    frag = vec4( col, a * 0.92 );
```

绘制顺序（`glviz2.js:997-1005`）：`SRC_ALPHA/ONE_MINUS_SRC_ALPHA` 画一遍 → 切 `ONE/ONE` 再画一遍（同一个 VBO，同一个 draw call 参数，只是 uniforms 不同）。

#### 1.4.4 背景（`FS_BG`，`glviz2.js:139-157`）

```
r    = length(uv - 0.5)
glow = smoothstep(0.95, 0.0, r) * (0.10 + uBass*0.16 + uEnergy*0.06)
col  = uBase + mix(uCool, uWarm, 0.35) * glow
col += uCool * smoothstep(0.85,0.0,length(p - vec2(-0.28,0.16))) * 0.035
col += uWarm * smoothstep(0.80,0.0,length(p - vec2( 0.30,-0.20))) * 0.030
col *= 1 - smoothstep(0.45,0.95,r)*0.55                      // 暗角
col += (hash(uv*uRes + time) - 0.5) * 0.012                    // 胶片噪点
```

### 1.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. 点阵拼出封面（颜色逐点来自封面，不是单色粒子）。
2. 深色封面抬亮 + 亮色封面压曝光（否则白底封面直接糊死）。
3. 低频大起伏 + 中频涌动 + 高频细抖三层叠加形成的「呼吸感」。
4. 点核 + 大光晕的两层观感（伪 bloom）。
5. 低频涟漪扩散。
6. 背景调色板辉光 + 暗角。

**可简化**：
- 真实 3D 透视：封面是正对镜头的平面，`eye=[0,0,7.4]`、`center=0`，所以投影等价于 `s = f / (dist - z)`，`f = (H/2)/tan(25°) ≈ 0.466*H`（H=720 时 f≈1072）。不需要矩阵。
- `snoise` → 预生成 **value noise 查表**（256×256 随机格 + 双线性插值），或直接预计算 4 组「时间-空间」正弦叠层：`n = 0.5*sin(a*x+b*y+c*t) + 0.3*sin(...) + 0.2*sin(...)`。视觉差异可接受。
- 每点独立的高频抖动：不需要每帧每点噪声，可用 `sin(phase[i] + t*7.3)`（预生成 phase 数组）。
- 第二遍 bloom：不重画点，改为「主点阵渲染到 1/2 分辨率位图 → 双向盒式模糊（半径 2、3 各一次）→ 双线性放大 → 加法叠加」。比第二遍点绘制便宜得多，光晕更均匀。

**GDI+ 具体方案**：

```
【数据结构】PointSpr[i] = { x, y, z0, depth, lum, rand, Color col, int sizeBucket }
  x,y 世界平面坐标（±2.4）；z0 = 浮雕项（预计算）；col = 预乘曝光与 gamma 的 Color

【每帧】
  1) 清屏为 #05060A（clearColor 0.02,0.03,0.05）
  2) 背景：RadialGradientBrush ×1（主辉光）+ 2 个偏心径向渐变 + 暗角渐变（PathGradientBrush 或四边 LinearGradientBrush）
  3) 对每个点：z = z0 + 涟漪(纯算术) + 0.42*bass*n1 + 0.55*mid*(...) + 0.18*treble*jitter
     s = f / (7.4 - z*0.35?)  ← 精确用 s = f/(dist - z)，z 已是世界单位，dist=7.4
     屏幕 = (W/2 + x*s, H/2 - y*s)，半径 = clamp(26/dist*pointSize*dpr*(0.85+rand*0.4), 0.6, 26)/2
  4) 画点：
     A. 精灵法（简单）：预生成 8 档尺寸 × 12 档亮度的 32×32 预乘精灵，
        用 Graphics.DrawImage(img, destRect) + ImageAttributes 调色 → 每点一次调用
        预估 8000 次/帧 ≈ 8-12 ms（1080p，GDI+ 软件光栅）→ 目标 30fps 稳定
     B. 软件混合器（推荐）：LockBits 一张 32bppPArgb 帧缓冲，
        每点只写 4×4 或 6×6 像素（半径 ≤3 时用 4×4 近似），
        直接做 src + dst*(1-a) 与加法两遍 → 8000 点 × 16-36 px ≈ 13-29 万像素操作/帧
        C# unsafe 下 ≈ 0.6-1.2 ms，60fps 无压力
  5) bloom：把帧缓冲降到 1/2 → BoxBlur(半径 2) → BoxBlur(半径 3) → 放大回屏，加法叠加（alpha 0.45*bloomAmt）
  6) 噪点：128×128 预生成噪点纹理，StretchDraw 平铺，alpha 0.012
```

**降级红线**：不要用 `Graphics.FillEllipse` 逐点画（每点一次 GDI+ 路径光栅，8000 点会到 30ms+）。也不要每帧新建 `LinearGradientBrush`（GC 抖动明显）——全部缓存。

### 1.6 性能预算

| 项 | 原实现（WebGL2） | GDI+ 目标 |
|----|------------------|-----------|
| 粒子数 | 7921（默认）/ 16384（密） | 5184 / 7921 / 9216（88² / 89² / 96²） |
| 每帧点绘制 | 2 次 drawArrays（15842 点精灵，GPU 一次提交） | 精灵法 7921 次 DrawImage；混合器 7921×16 px |
| 背景 | 1 个全屏 quad | 1 个全屏位图（预烘焙）+ 4 个渐变 |
| bloom | 无独立 pass（靠第二遍点） | 1/2 降采样 + 2 次盒式 + 1 次放大（≈ 4 次全屏 Blit） |
| 预算 | 30 fps 上限 | 30 fps @1080p：混合器 ~1.2ms 点 + 1.5ms bloom ≈ 3ms；精灵法 ~10ms |
| 建议 | — | 默认 89²，低配 72²（5184），高配 96²；60fps 只在混合器方案下开放 |

---

## 2. 预设 bars · 音域回响

### 2.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `bars` / **音域回响** |
| 实现 | `glviz2.js`：`_buildTerrain()` 建实例，`_renderTerrain()` 绘制，`VS_TERRAIN`+`FS_TERRAIN` |
| 网格 | `g = 64`（clamp 24..160 且取 4 的倍数）→ **4096 个立方体**，每立方体 36 顶点 |
| 世界尺度 | `spacing = 112 / g = 1.75`；坐标 `cx = (i - g/2 + 0.5)*spacing ∈ ±55.1`；`boxW = spacing*0.78 = 1.365`（留缝） |
| 相机 | `dist = barsDist`（默认 **72**，范围 50–120）；`pitch = clamp(max(barsPitch, cam.pitch*0.6 + barsPitch*0.4), 0.30, 1.45)`，`barsPitch` 默认 **0.95**；`eye = [sin(yaw)*d*cos(pitch)+16, sin(pitch)*d+2.2, cos(yaw)*d*cos(pitch)]`；`center = [9.92, 3, 0]` |
| 高度增益 | `uAmp = 0.9 * sens`（sens 0.66/1/1.45） |
| 配色 | 深紫 `vec3(0.15,0.05,0.40)` → 亮紫 `vec3(0.70,0.30,0.98)`；尖刺橙 `vec3(1.0,0.58,0.12)`；雾 `vec3(0.03,0.02,0.08)` |
| 背景 | 同 `FS_BG`，`uBass = bands[1]` |
| 调色板 | **不吃封面调色板**（颜色硬编码）。JS 仍上传 `uCool/uWarm/uAccent/uWarmth/uBrightness/uGlow`，但 shader 里**没有使用**（遗留 uniform），复刻时忽略 |
| 默认帧率 | 30 |

> 这是唯一「封面换了画面不变色」的预设——不要试图把它接到调色板上，会偏离原观感。

### 2.2 视觉描述

**静态观感**：一片 **64×64 的紫色发光方块阵列**，铺满 112×112 世界单位的方形区域。中间隆起成一座「岛」：靠中心高、到半径 52 以外沉进黑暗。中央还有一圈更陡的尖刺，像从山里长出来的水晶柱。方块之间留 22% 的缝（`boxW=0.78*spacing`），所以近处能看清一个个立方体，不会糊成一整片墙。

相机在斜上方约 54°（默认 `barsPitch=0.95`）俯视，且整体偏向 +x 16 单位、看向 `(9.92,3,0)`——所以画面不是正中对称，而是「从侧后方眺望一座发光山城」。远处方块被紫色雾吞掉（54→92 渐隐，88→116 彻底透明），形成可信的空气透视。

颜色：方块侧面按高度从**深紫**（底部）渐变到**亮紫**（顶部，`pow(t,0.85)`），顶面额外提亮；高过 1.5 的部分渐变成**橙金色**（`smoothstep(1.5,3.6,h)`），所以「拔起来的针」是橙色，和紫山形成强对比。高度越高整体越亮（`0.55 + t*0.75 + beat*0.35`），侧面暗到 42%，顶面全亮——立体感全靠这个明暗差。

**动态行为**：
- **低频（bands[0]，38–74 Hz）**：把中央半径 22 内的方块整体拔高 `h += b0*7.0*core`（core 从中心 1 衰减到 22 处 0）——底鼓一踩，中间那根「山」整体弹起。
- **低频到中低频（bands[1] 52–165 / bands[2] 165–420）**：分别给半径 30 / 24 内的方块加 `5.2*gate` / `3.4*gate` 的高度，`gate = 0.6 + 0.4*snoise(...)` 让每一列的响应不同（避免整片一起动，像一块板）。
- **kick**：额外给中心 `3.6*core` 的瞬时高度。
- **高频（bands[3]+bands[4]）**：随机 42% 的格子（`step(0.58, rand)`）被拔成细长针，高度 `(b3+b4)*2.6`，只在半径 30 内生效 → 高频一起来，山上冒出一片橙色芒刺。
- **涟漪**：
  - 蓝色（kick > 0.58 触发）：从中心随机半径 0..20 处发出一道环，速度 **13**、宽 **5.5**、距离衰减 **26**、增益 **3.35**，寿命 4.8s（2.1s 后开始二次衰减）。
  - 白色（`bands[5]>0.52 || bands[6]>0.56`，55% 概率/帧）：在半径 10..45 处发一道**细白环**，速度 **18**、宽 **1.35**、衰减 **12**、增益 **1.15** → 高频「叮」的一下像音波扫过地面。
  - 环的高度是 `exp(-((d-front)/width)^2) * exp(-d/fade) * life * str`，最多 10 个并存。
- **待机起伏**：即使没有音乐，`idle = (snoise*0.6 + sin/cos 波*0.4) * 0.8 * falloff` 也让整片地形缓慢呼吸（不受灵敏度影响）。
- **beat 配色**：`beatLevel = min(1, mean(freq[0..23])/170)`，把整体亮度 +0.22。

### 2.3 数据通路

| 输入 | 段 | 用途 |
|------|----|------|
| `uB0` | bands[0] 38–74 | `h += uB0*7.0*core` |
| `uB1` | bands[1] 52–165 | `h += uB1*5.2*smoothstep(30,4,dist)*gate` |
| `uB2` | bands[2] 165–420 | `h += uB2*3.4*smoothstep(24,2,dist)*gate` |
| `uB3`+`uB4` | bands[3] 420–2600、bands[4] 2600–6200 | 细针 `step(0.58,rand)*smoothstep(30,3,dist)*(uB3+uB4)*2.6` |
| `uKick` | 低频 onset | `h += uKick*3.6*core`，并触发蓝色涟漪 |
| `uBeat`(=beatLevel) | mean(freq[0..23])/170 | 全局提亮 +0.22 |
| `uRipples[10]` | kick / 高频 | 环状高度 |
| `uAmp` | 0.9*sens | 乘 `max(0,h-0.12)`（idle 不乘） |
| `uEnergy` | RMS*3.2 | 只用于背景辉光 |

### 2.4 渲染算法核心

#### 2.4.1 每格高度（`VS_TERRAIN`）

```glsl
rnd = aCell.z;                                   // 每格固定随机
cx = (aCell.x - grid*0.5 + 0.5) * spacing;
cz = (aCell.y - grid*0.5 + 0.5) * spacing;
dist = length(vec2(cx,cz));
falloff = smoothstep(60.0, 30.0, dist);          // 60 外为 0，30 内为 1

baseNoise = snoise(vec3(cx*0.035, 0.0, cz*0.035 + time*0.05));
wave      = sin(cx*0.08 + time*0.55) * cos(cz*0.075 - time*0.42);
idle      = (baseNoise*0.6 + wave*0.4) * 0.8 * falloff;

h = 0;
gate = 0.6 + 0.4*snoise(vec3(cx*0.06, rnd*3.0, cz*0.06));

island = smoothstep(52.0, 5.0, dist);
mtn    = snoise(vec3(cx*0.026, 3.0, cz*0.026)) * 0.5 + 0.5;
mtn2   = snoise(vec3(cx*0.062, 7.0, cz*0.062)) * 0.5 + 0.5;
h += island * (0.30 + mtn*1.05 + mtn2*0.35);

core = smoothstep(22.0, 1.5, dist);
h += uB0 * 7.0 * core;
h += uB1 * 5.2 * smoothstep(30.0, 4.0, dist) * gate;
h += uB2 * 3.4 * smoothstep(24.0, 2.0, dist) * gate;
h += uKick * 3.6 * core;

h += step(0.58, rnd) * smoothstep(30.0, 3.0, dist) * (uB3+uB4) * 2.6;

// 10 个涟漪
for each ripple:  speed = mix(13,18,white); width = mix(5.5,1.35,white);
                  fade = mix(26,12,white);  k = mix(3.35,1.15,white);
                  life = (1 - clamp(age/4.8,0,1)) * (age>2.1 ? 1-(age-2.1)/2.7 : 1);
                  front = age*speed; d = length(cz - rp);
                  ringV = exp(-((d-front)/width)^2) * exp(-d/fade) * life * str;
                  rip += max(0, ringV) * k;
h += rip;

h = max(0, h - 0.12) * uAmp + idle;
total = 1 + h;

// 立方体：底面钉住，顶面抬到 (1+h)
local.y = -0.5 + (position.y + 0.5) * total;
world   = vec3(cx + local.x*boxW, local.y, cz + local.z*boxW);
vHeight = h;  vWorld = world;  vUp = clamp(position.y, 0, 1);
```

> 「底面钉住」很重要：`position.y ∈ [-0.5,0.5]` 时 `local.y = -0.5 + (y+0.5)*(1+h)`，`y=-0.5` 永远留在 -0.5，`y=+0.5` 到 `-0.5+1+h = h+0.5`。立方体从地面往上长，而不是整体平移。

#### 2.4.2 每片颜色（`FS_TERRAIN`）

```glsl
t     = clamp(vHeight / 2.4, 0, 1);
deep  = vec3(0.15, 0.05, 0.40);
bright= vec3(0.70, 0.30, 0.98);
col   = mix(deep, bright, pow(t, 0.85));
col  += bright * beat * 0.22;
spike = smoothstep(1.5, 3.6, vHeight);
spikeCol = vec3(1.0, 0.58, 0.12);
col   = mix(col, spikeCol, spike * 0.92);
col  *= (0.55 + t*0.75 + beat*0.35) * mix(0.42, 1.0, vUp);   // 侧面 42% 亮度
topFace = smoothstep(0.78, 1.0, vUp);
col  += spikeCol * topFace * spike * 0.55;
col  += bright  * topFace * (1.0 - spike) * 0.10;
d     = length(vWorld.xz);
col   = mix(col, vec3(0.03,0.02,0.08), smoothstep(54,92,d) * 0.8);   // 雾
alpha = 1.0 - smoothstep(88,116,d);                                   // 边缘淡出
```

渲染状态：**开深度测试**、`SRC_ALPHA/ONE_MINUS_SRC_ALPHA`、`drawArraysInstanced(TRIANGLES, 36, 4096)`。深度测试保证了 4096 个立方体互相遮挡正确（不需要排序）。

相机控制：`setPreset('bars')` 把 `tPitch` 抬到 ≥0.68；切回 cover 时压到 ≤0.30。`punch` 会拉近 20%。

### 2.5 可移植性评估（GDI+）

**必须还原**：
1. 64×64（或至少 48×48）规则的**方块阵列**，有缝、有透视，而不是一串竖条。
2. 中央岛状隆起 + 中央尖刺立体感。
3. 紫→橙的高度配色 + 侧面暗/顶面亮的明暗差（否则立体感全失）。
4. 紫色雾 + 边缘淡出（这是「纵深」的来源）。
5. 低频把中心拔起、高频长针、kick 涟漪。

**可简化**：
- 立方体 → **只画顶面 + 朝向相机的两个侧面**（每格最多 3 个四边形 = 12 顶点）。背面永远不可见。
- 真深度缓冲 → 规则网格的**画家算法**：因为高度只改 y、不改 xz，可以按「沿相机视线的深度」从远到近遍历。设相机水平方向 `(sin(yaw), cos(yaw))`，格子深度 `dep = cx*sin(yaw) + cz*cos(yaw)`（加上俯视时 `-y*sin(pitch)` 的修正）。由于 xz 是规则网格，**按 i,j 的对角线扫描顺序遍历即可**，无需排序（`i*sin + j*cos` 单调的对角线）。这是 GDI+ 版能跑到 60fps 的关键。
- 高度噪声：预计算每格的 `mtn/mtn2/gate/falloff/island/core` 到静态数组（占 4096×5 float，一次性），运行时只算音频项 + 涟漪。
- 涟漪：每格每帧算 10 个 exp（4096×10 = 4 万次 exp/帧，约 1ms）。优化：涟漪按「环形影响区」只遍历附近格子，或用「每格只累加最近 3 个涟漪」（视觉几乎无差）。

**GDI+ 具体方案**：

```
【预计算】Cell[i] = { cx, cz, rnd, mtn, mtn2, gate, falloff, island, core, idxTop... }
【每帧】
  1) 背景：径向辉光 + 暗角（缓存 Bitmap）
  2) 按对角线从远到近遍历格子（预计算索引顺序表，按 yaw 分 8 档缓存）：
       h = 音频项 + 涟漪项（纯算术）
       顶面四点投影 → 若屏幕面积 < 2 px² 则只画一个点/跳过（远处 60% 可直接跳过）
       FillPolygon(顶面)  // 颜色 = LUT[clip(h/2.4,0,1)*255]
       近处（dist < 35）再画 1~2 个侧面（更暗的 LUT）
  3) 高频针：h > 2.0 的格子改画细长四边形（宽 boxW*0.25），橙金色
  4) 雾：颜色按 dist 向 (7,5,20) 混合；alpha 按 88..116 淡出
【投影】与 WebGL 等价的手写透视：
  eye/center 用上面的公式；视线基向量 zAxis=normalize(eye-center), xAxis=normalize(cross(up,z)), yAxis=cross(z,x)
  s = f / dot(p-eye, -zAxis)（f = (H/2)/tan(25°)）
```

**必须注意**：GDI+ `FillPolygon` 在 4 顶点小四边形上开销约 2–5 µs；4096 格 × 3 面 = 12288 次 ≈ 30-60 ms，**不可能 60fps**。所以必须做「远距跳过 + 只画顶面 + 低配降网格」。建议默认 48×48 = 2304 格。

### 2.6 性能预算

| 项 | 原实现 | GDI+ |
|----|--------|------|
| 实例/格子 | 4096 立方体 × 36 顶点 = 147456 顶点 | 2304 格（48²）或 4096（64²） |
| 每帧多边形 | 1 次 instanced draw | 顶面 2304 + 近侧 ~600 + 针 ~200 ≈ 3100 |
| 深度处理 | z-buffer | 对角线遍历（无排序） |
| 预算 | 30 fps | 3100 FillPolygon ≈ 8-14 ms → **30fps 稳，60fps 不行** |
| 建议上限 | — | 48×48 默认；低配 32×32（1024 格，~4ms）；高配 64×64 仅顶面（4096 个，~15ms） |
| 每帧绘制调用 | — | ~3100 FillPolygon + 1 背景 + 1 暗角 ≈ 3102 |

---
## 3. 预设 lyrics · 歌词运镜（Folia 文章运镜）

### 3.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `lyrics` / **歌词运镜**；内部 mode = `article` |
| 实现 | `folia.js`：`FoliaStage`（1205 行），`_layoutInner` 排版、`updateCamera` 运镜、`_drawInner`+`drawBlock`+`drawBloom` 绘制 |
| 依赖 | `lyrics.js`（`parseLrc` 解析时间轴）、`app.js`（`pulseLevel` 提供节拍） |
| 舞台尺寸 | 逻辑像素 = canvas CSS 尺寸（dpr 独立），`this.width/height` |
| 默认字号 | `bodySize = clamp(round(colW*0.075), 15, 25)`；hero = `round(bodySize*1.85)` |
| 栏数 | `cols = W>1180 ? 4 : W>820 ? 3 : 2` |
| 机位 | 文章空间像素坐标（不是 3D 世界）；`cam = {x,y,s,vx,vy}`，`s ∈ [0.16, 2.38]` |
| 颜色 | `accent = palette0`（CSS `--accent`）、`secondary = palette1`；活动行文字**硬编码 `#ffffff`** |
| 背景 | `secondary+22` / `accent+11` / 透明 的径向渐变（8 位 hex alpha 后缀） |
| 默认帧率 | 30（但相机用时间驱动，不受帧率影响） |

> **关键认知**：这是**唯一一个「镜头在文章上飞」的预设——文字本身是静止的，动的只有相机**。所有 block 的 `x,y,w,h` 在排版时一次性算好，永不改变；`targetFor` 只决定「镜头看哪儿、多远」。

### 3.2 视觉描述

**静态观感**：整首歌词被排成一篇**多栏杂志文章**——2 栏（窄屏）/ 3 栏（常规）/ 4 栏（宽屏），每栏之间 1.6% 屏宽的沟，页边距 5.5% 屏宽。每行歌词是一个「块」：普通块是 15–25 px 的小字，**hero 块**（约 1/8 的行，字数 4–22、位置居中、hash 命中）用 1.85 倍大的粗体，并占两栏宽——所以文章看起来有「大标题 + 正文」的版式节奏，而不是均匀的清单。

行序**不是**歌词顺序，而是 `hash32("行号:文本")` 排序后的伪随机顺序——同一首歌每次排版完全一致，但视觉上像被「洗过牌」，相邻的两句歌词在版面上可能隔得很远。这是 Folia 风格的核心：**文章是一个空间，歌词是散落在里面的句子**。

底色是近黑蓝 `#070910`（模式层）或纯黑（article 模式由 canvas 外部决定），文字颜色是调色板 accent（一般是封面的主色，蓝紫系），活动行是纯白 + accent 光晕。

**动态行为**：
- **镜头跟随当前行**：当前句在唱的时候，镜头中心贴在「当前行正在唱的那个字」附近，缩放推近到「字高约为屏高 11.5%」——所以屏幕上始终是**一两句大字**，其余文章在画面外。随着一行唱完（`p` 从 0→1），镜头沿这一行的排版行**逐行下移**（多行块时），并沿行宽从 25% 处滑到 85% 处（`rowW*(0.25+p*0.6)`）。
- **呼吸**：每唱出一个字，`breathLevel` 从 0 冲到 1（70ms 攻击），再指数衰减（时间常数 340ms）；镜头缩放 +6%，当前行的光斑放大 45%。
- **段落过场**：换段（间奏 >1.15s 或步长 >4.6s）且下一句还剩 ≥0.55s 时，镜头不会直推，而是先**拉升**（屏幕上方 H*0.12，同时横向偏 W*0.03、缩放 −12%），再**俯冲**回来（H*0.06，缩放 +10%），全程 0.3–0.82s，两条正弦包络（`sin(π*u/0.5)` 上升、`sin(π*(u-0.42)/0.58)` 下降）。
- **长距离桥接**：目标在屏幕上离当前位置超过 2.75 个短边时，走二次贝塞尔：控制点 = 两端中点向文章中心收 45%，中途缩放压到 `min(当前, 目标)*0.5`——镜头「跃」过去而不是直线穿过去，避免一路扫过十几行字。
- **片尾总览**：最后一句唱到一半后，`overviewT` 在 1.1s 内升到 1，镜头拉远到「整篇文章刚好装进屏幕」（缩放 clamp 0.16–0.72），并在 0.6s 内落位。这时所有块都按纵深缩放（当前行 1.0、隔 1–2 行 0.94、更远 0.88）从远到近叠着画，像一页悬浮的、有层次的纸。
- **空闲浮动**：非总览时，镜头叠加两个非整数倍正弦（0.897/1.613 Hz 和 0.743/1.31 Hz，幅度 18 px），让人觉得「手持摄影机在轻微呼吸」。幅度随 `overviewT` 归零。
- **切歌淡入**：`_fadeIn` 每帧 +0.34（约 3 帧）从 0 到 1，用于模式层的整体淡入。

### 3.3 数据通路

| 输入 | 来源 | 用途 |
|------|------|------|
| `lines[] = {time, text, dur?}` | `parseLrc` | 排版的唯一依据 |
| 逐字时间 `chars[] = {ch, t0, t1}` | `buildChars(text, line.time, line.time+dur)` | 逐字亮起、breathLevel |
| `this.time` | `audio.currentTime`（每帧 setTime） | 所有状态判断 |
| `pulse` | `app.js pulseLevel()` | 光斑强度 |
| `accent/secondary` | `extractPalette(cover)` | 光晕色、非活动行字色 |
| `lyricTint` | 设置 `#e8ecf6` | **实际被 `#ffffff` 覆盖（quirk）** |

**逐字时间分配（`buildChars`，`folia.js:51-84`）**：

```
total = max(0.35, end - start)
权重 w(c):  空白 → 0
            CJK（/[\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFF60]/）→ 2.1
            英文/数字/撇号 连续串 → 合并成一个「单元」，weight 随串长递增
            其他（标点）→ 1
累计权重 → 归一化 → 每个单元分到 [t0,t1] 区间（线性）
```

> CJK 权重 2.1 意味着「一个字 ≈ 两个拉丁字母的时长」，所以中英混排时逐字亮起速度看起来一致。

**breathLevel（`folia.js:466-481`）**：

```
last = 最后一个 t0 <= time 的非空白字
age  = time - last.t0
breath = age < 0.07 ? age/0.07 : exp(-(age-0.07)/0.34)
```

**pulseLevel（`folia.js:484-489`）**：

```
quiet = 1 - overviewT*0.75
pulseLevel = max(pulse * quiet, breathLevel(activeBlock) * 0.88)
```

### 3.4 渲染算法核心

#### 3.4.1 排版（`_layoutInner`，`folia.js:285-388`）

```
cols     = W>1180 ? 4 : W>820 ? 3 : 2
gapX     = round(W*0.016)      gapY = round(H*0.026)
marginX  = round(W*0.055)      marginY = round(H*0.06)
colW     = (W - 2*marginX - gapX*(cols-1)) / cols
bodySize = clamp(round(colW*0.075), 15, 25)
heroSize = round(bodySize*1.85)

// 1) 确定性洗牌
order = lines.map((l,i) => ({i, k: hash32(`${i}:${l.text}`)})).sort(by k)
//    hash32 = FNV-1a 32bit，除以 4294967295 归一化

// 2) 选 hero（最多 8 个）
for i in 0..n-1:
  len = 字符数
  if 4 <= len <= 22:
    center = 1 - |i/(n-1) - 0.5|*2        // 越靠中间越 1
    h = hash32(`hero:${i}:${text}`)/2^32
    if center > 0.45 && h > 0.82 → hero
    else if i%6==0 && center > 0.3 → hero
  if hero 数 >= 8: break
if 一个都没有: 取 score = center*0.62 + (1-|len-11|/11)*0.34 最高者

// 3) 贪心装箱
colHeights = [marginY]*cols
for (i of order):
  span  = hero && cols>=3 ? 2 : 1
  col   = argmin(colHeights[0 .. cols-span])      // 只看能放下 span 的起始列
  size  = hero ? heroSize : bodySize
  width = span==1 ? colW : colW*span + gapX
  x     = marginX + col*(colW+gapX)
  y     = colHeights[col]

  // 折行：逐字累加 measureText，超 maxW 就断
  maxW  = width - size*0.4
  rows  = 折行(text, maxW)

  lineH = round(size*1.34)
  h     = rows.length*lineH + size*0.5
  block = {x, y, w:width, h, size, lineH, rows, chars, hero, span}
  for c in col..col+span-1: colHeights[c] = y + h + gapY

// 4) 短尾补偿
if blocks.length >= 2:
  last=blocks[n-1], prev=blocks[n-2]
  if last.text.length<=2 && last.text.length*2 <= prev.text.length:
     last.size = round(last.size*1.18)
```

> **注意 `block.h` 比文字实际高度多 `size*0.5`**——这是给光斑和下一块留的呼吸空间。
> **注意贪心的 bug 兼容**：`argmin` 只在 `0..cols-span` 里找，所以 span=2 的 hero 不会放到最后一列，否则会溢出。复刻时保持一致。

#### 3.4.2 段落划分（`computeSections`）

```
for i in 1..n-1:
  step   = lines[i].time - lines[i-1].time
  prevDur= lines[i-1].dur || max(1.4, step)
  gap    = lines[i].time - (lines[i-1].time + prevDur)
  if (gap > 1.15 || step > 4.6) sec += 1
  sectionOf[i] = sec
```

#### 3.4.3 相机目标（`targetFor`）

```
dur = line.dur || 3
p   = clamp((time - line.time) / max(0.4,dur), 0, 1)

// 块内逐行推进
rowsF = min(rows, p*rows)
r0 = min(rows-1, floor(rowsF));  r1 = min(rows-1, r0+1)
fr = clamp(rowsF - r0, 0, 1)
rowW = lerp(measure(rows[r0]), measure(rows[r1]), fr)

x = block.x + min(block.w - size, rowW * (0.25 + p*0.6))   // 沿行滑
y = block.y + lineH * (r0 + 0.5 + (r1-r0)*fr)               // 行中心

desired = H * 0.115
base    = clamp(desired / max(12, size*1.2), 0.5, 2.24)
shortK  = clamp((dur - 0.35)/1.2, 0, 1)
wideK   = 1 - 0.26*(1 - shortK)        // 短句额外拉远 26%：防止镜头追不上导致打摆
scale   = min(2.38, base*wideK*(1 + 0.06*breathLevel(block)))
```

**解读**：`base` 是「让一个字高占屏高 11.5%」所需的缩放。bodySize=17 时 `base = 0.115*H/(17*1.2) ≈ H*0.00564`——1080p 下 `base≈6.1`，又被 clamp 到 2.24。**所以实际上所有 body 行都用 2.24 缩放**（H=1080 时字高 ≈ 17*2.24 = 38 px = 3.5% 屏高）。hero 行 size=31.5 时 `base=0.115*1080/(31.5*1.2)=3.28` 也超上限。**结论：`desired/max(12,size*1.2)` 在 720p 以上几乎总是 > 2.24，缩放恒为 2.24×wideK**（wideK ∈ [0.74,1]）。这解释了「为什么画面里就是一两句大字」——缩放上限只有 2.38。

#### 3.4.4 相机状态机（`updateCamera`，`folia.js:540-717`）

```
时间回跳 > 1.0s（换歌/重播/拖动）：
    lastAi=-1, _fadeIn=0, flight=null, bridge=null, overviewT=0
    _resetTween = {t:0, dur:0.35, from: cam}      // 0.35s 落位
    （若 _snapCam 置位：直接 cam = target，清空速度）

inOverview = time > lastLine.time + lastLine.dur*0.5
overviewT += inOverview ? dt/1.1 : -dt/0.6   // 上升慢、下降快
k = smoothstep(overviewT)
target = lerp(lineTarget, overviewTarget, k)
         但 s 用几何插值：s = lineTarget.s * pow(max(.05,over.s)/max(.05,lineTarget.s), k)

空闲浮动（叠加在 target 上）：
  amp = 18 * (1 - overviewT)
  fx = (sin(t*0.897)*0.6 + sin(t*1.613+1.7)*0.4) * amp
  fy = (sin(t*0.743+0.9)*0.55 + sin(t*1.31+2.3)*0.45) * amp
  fs = 1 + sin(t*0.55+1.1)*0.011*(1 - overviewT*0.64)

空战（flight，仅换段时）：
  条件：!inOverview && lastAi>=0 && ai!==lastAi && !bridge && !flight
        && |ai-lastAi| <= 6 && 段变了 && remain >= 0.55
        && distPx < minSide*2.4
  dur  = clamp(remain*0.72, 0.30, 0.82)
  u    = clamp(t/dur)
  lift = sin(π * min(1, u/0.5))                 // 0→1→0
  dive = u>0.42 ? sin(π*(u-0.42)/0.58) : 0      // 0→1→0
  x += dir * W*0.03 * lift
  y -= H*0.12 * lift + H*0.06 * dive
  s *= (1 - 0.12*lift + 0.10*dive)

远距桥接（bridge）：
  条件：!inOverview && !flight && screenDist > minSide*2.75 && !bridge
  dur   = min(0.68, 0.30 + (screenDist/minSide)*0.09)
  ctrl  = { x: midX*0.55 + 文章中心x*0.45, y: 同, s: min(cam.s,target.s)*0.5 }
  e = smoothstep(t) → 二次贝塞尔(from, ctrl, to)，直接写 cam，跳过弹簧

弹簧-阻尼（子步积分，抗 dt 尖峰）：
  spring  = inOverview ? 260 : 208
  damping = inOverview ? 2*sqrt(260)=32.25 : 26
  sSpring = inOverview ? 60 : 96
  sDamping= 17
  steps   = clamp(ceil(dt/0.0125), 1, 4);  h = dt/steps
  for steps:
    vx += (tx - x)*spring*h;  vx -= vx*min(0.9, damping*h);  vx = clamp(±2200)
    x  += vx*h                            // y 同
    sv += (ts - s)*sSpring*h; sv -= sv*min(0.9, sDamping*h)
    s  += sv*h
  s = clamp(s, 0.16, 2.38)
```

> 这两个注释是原作者踩过的坑，务必保留语义：① overview 如果用 spring 1248 会因显式欧拉发散（`ω=137 rad/s`，dt 钳 0.05 时爆炸）→ 改成 260 + 子步；② 原来是欠阻尼 ζ≈0.37，片尾拉远会一直振铃 → 改成临界阻尼 `2√k`。

#### 3.4.5 绘制（`_drawInner` + `drawBlock` + `drawBloom`）

```
setTransform(dpr); clearRect 全屏
if (modeImpl) { fillRect #070910; globalAlpha=_fadeIn; modeImpl.draw(); return }   // 其他四模式走这里

// —— 背景视差（比文字层慢 6%/26%）——
bx = cam.x*0.9 + W*0.05
by = cam.y*0.74 + H*0.13 + H*0.06
bs = cam.s*0.94
translate(W/2,H/2); scale(bs); translate(-bx,-by)
radialGradient(bx,by,0, bx,by, max(W,H)/max(0.3,bs)*0.5)
   stop 0    = secondary + '22'      // alpha 0x22 = 13%
   stop 0.55 = accent   + '11'       // 6.5%
   stop 1    = transparent
fillRect(bx-W, by-H, 2W, 2H)

// —— 文字层 ——
translate(W/2,H/2); scale(cam.s); translate(-cam.x,-cam.y)
drawBloom(activeBlock)

// —— 可见裁剪 + 纵深排序 ——
overscan = 420 px
visible = blocks where 屏幕 AABB 与 [-overscan, W+overscan]×[-overscan, H+overscan] 相交
sort by |lineIndex-ai| 降序（远→近）
for b in visible:
  d = |b.lineIndex - ai|
  depth = d==0 ? 1 : d<=2 ? 0.94 : 0.88
  绕块中心 scale(depth) 后 drawBlock
```

**drawBlock 逐字绘制（`folia.js:1101-1182`）**：

```
状态 → (alpha, glow)
  WAIT   : hero 0.06 / body 0.035, glow 0
  ACTIVE : hero 1.00 / body 0.96, glow 1
  PASSED : hero 0.52 / body 0.40, glow 0.30

font = `${hero?700:500} ${size}px "Segoe UI","Microsoft YaHei",system-ui,sans-serif`
textBaseline = middle
fillStyle = ACTIVE ? lyricTint : accent      // 但 ACTIVE 逐字时又被改成 #ffffff

for r in rows:
  rowY = block.y + lineH*(r+0.5)
  x = block.x
  for ch in chars(row):
    w = measureText(ch).width
    if ACTIVE && info:
      reach = time >= t0
      prog  = clamp((time-t0)/max(0.08, t1-t0), 0, 1)
      a     = reach ? 0.92 : 0.14
      scl   = 1 + sin(prog*π) * (hero ? 0.18 : 0.15)     // 打出瞬间放大 15~18%
      translate(x+w/2, rowY); scale(scl); fillStyle='#ffffff'
      if glow>0: shadowColor=accent; shadowBlur = 8 + glow*10
      fillText(ch, -w/2, 0)
    else:
      globalAlpha = a
      fillText(ch, x, rowY)                              // 不开 shadowBlur（性能红线）
    x += w
  if ai == block.lineIndex && p > 0:
     // 当前行下划线：1px accent，随 p 正弦淡入淡出
     stroke from (block.x, rowY+lineH*0.42) 到 (block.x + min(block.w, measureText(row)), 同y)
     globalAlpha = 0.18 + 0.18*sin(p*π)
```

**drawBloom（`folia.js:1069-1099`）**：

```
p = pulseLevel();  if (p <= 0.01) return
cx = b.x + b.w/2;  cy = b.y + b.h/2
R  = max(b.w*0.55, b.h*2.0) * (0.8 + p*0.45)
composite = 'lighter'
radialGradient(cx,cy,0, cx,cy,R):
   0    accent  0.20 + 0.26p
   0.38 accent  0.08 + 0.14p
   0.68 secondary 0.04 + 0.08p
   1    transparent
fill circle R

r2 = max(b.h*0.9, 26) * (0.6 + p*0.9)          // 内核
radialGradient(cx,cy,0, cx,cy,r2):
   0    #ffffff 0.10 + 0.22p
   0.6  accent   0.06 + 0.14p
   1    transparent
fill circle r2
```

> **光斑半径 `b.h*2.0` 是关键**：它让光晕垂向拉伸（因为 `max(w*0.55, h*2)` 几乎总是 h*2 胜出），形成一条竖向的柔和光柱，而不是圆斑。

### 3.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. **多栏文章版式** + 伪随机行序（视觉上「句子散落在空间里」）。
2. **镜头贴字**：缩放恒在 2.24×（body）附近 → 屏幕上只有一两句大字，其余在画面外。
3. **当前行逐字亮起 + 逐字弹一下（sin 包络放大 15–18%）+ 单字光晕**。
4. **段落过场的拉升→俯冲**（这是 Folia 的签名动作，不能省）。
5. **片尾总览拉远** + 纵深缩放（0.94/0.88）层次感。
6. 背景视差径向渐变（比文字慢，制造「纸在后方」）。
7. 当前行背后的竖向光柱（`b.h*2` 的椭圆光斑）。

**可简化**：
- 弹簧用**半隐式欧拉**即可（原文已是半隐式），GDI+ 无 rAF，用 `Stopwatch` 的 dt，同样做 `steps=clamp(ceil(dt/0.0125),1,4)`。
- hash32 用 FNV-1a 的 C# 实现（`unchecked { hash = (hash ^ b) * 16777619; }`），保证排版与 Electron 版完全一致（如果要「同一首歌看起来一样」）。
- 逐字 `shadowBlur` → **不能用 GDI+ 的 `PathGradientBrush`**（那要先把字转 GraphicsPath，太慢）。用下面三选一：
  - **A. 偏移描边法（推荐，最便宜）**：同一字用 accent 色、alpha 0.25 画 8 次（8 个方向 offset 2px）+ 1 次 offset 0 alpha 0.4 → 模拟 ~4px 模糊；再叠白字。每字 9 次 DrawString 太多 → **只对当前行的字做**（≤40 字 → 360 次 DrawString ≈ 6-9 ms，偏高）。
  - **B. 离屏模糊（推荐，质量最好）**：当前行先画到一张「块大小 + 2*blur」的 32bpp 位图（白字），降到 1/4 尺寸做 2 次盒式模糊（半径 2），再放大回来用 `Plus`（GDI+ 的 `CompositingMode.SourceCopy` 不支持加法，用 `ImageAttributes` 的 ColorMatrix 不行）——GDI+ 没有加法混合，**必须手写 LockBits 或改用 `Screen` 近似**。
  - **C. 三层半透明大偏移**：只画 3 个偏移（±3px 对角），alpha 0.2。视觉上「有一圈光」即可，成本 3×。
- 加法混合（`lighter`）在 GDI+ 里没有原生对应。**必须自己实现**：`LockBits` + 逐像素 `dst = min(255, dst + src*alpha)`。所有需要发光叠加的地方（光斑、雾笺的灯光、流影的光团）都走同一个「手写加法混合器」。
- 字体：`new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Pixel)`；`Graphics.MeasureString(ch, font, PointF.Empty, StringFormat.GenericTypographic)` 的 width 与浏览器 `measureText` 差异约 1-3%（CJK 更小）。排版时用**统一字体**并接受 ±2% 的折行差异；或直接用 `TextRenderer.MeasureText` 但要去掉 padding（`TextRenderer.MeasureText` 会加 ~1px 边框，用 `TextFormatFlags.NoPadding`）。

**GDI+ 结构建议**：

```csharp
class FoliaBlock { int X,Y,W,H,Size,LineH; bool Hero; int Span;
                   string[] Rows; CharInfo[] Chars; int LineIndex; }
class FoliaStage {
  List<FoliaBlock> blocks; int[] sectionOf; CamState cam; float overviewT;
  FlightState flight; BridgeState bridge;
  void Layout();          // 一次性
  void UpdateCamera(dt);  // 弹簧/飞行/桥接
  void Draw(Graphics g);  // 背景 → 光斑 → 排序 → 逐块
}
```

**性能红线（GDI+ 特有）**：
- 每帧**不要** `new Font(...)`（字体构造极贵）。用 4 个缓存 Font：body-500 / body-700 / hero-500 / hero-700，按 size 分组缓存（同一首歌 size 只有 2-3 种）。
- 每帧**不要** `new LinearGradientBrush` 多个：背景 1 个渐变 + 光斑 2 个，其余全部缓存成 Bitmap。
- **非当前行禁止逐字绘制**：直接 `DrawString(整行)`，否则 40 块 × 20 字 = 800 次文本调用，掉到 15 fps。
- 当前行的逐字缩放：用 `g.ScaleTransform` 会污染矩阵，务必 `Save/Restore` 或用 `Matrix` + `DrawString` 的 `StringFormat` 无法缩放 —— 只能 `g.Transform`，每字一次 Save/Restore（40 次，可接受）。

### 3.6 性能预算

| 项 | 原实现（Canvas2D） | GDI+ 目标 |
|----|--------------------|-----------|
| 块数 | 一首歌 40–120 块 | 同 |
| 每帧可见块 | 裁剪后 3–8 块（缩放 2.24 时） | 同 |
| 文字绘制调用 | 当前行逐字（≤40）+ 其他行整行（≤8） | 同，~48 次 DrawString |
| 光斑 | 2 个径向渐变 + lighter | 2 个预烘焙 Bitmap + 手写加法 |
| 背景 | 1 个径向渐变 | 1 个预烘焙 Bitmap（随 cam 平移，或 1/2 尺寸位图变换） |
| 帧率 | 60（rAF，受 maxFps 限制） | 30 稳，60 可行（文字层 ~4-6 ms） |
| 最大隐患 | 非当前行 shadowBlur → 10 fps | 逐字缩放 + 每字 Save/Restore；字体构造 |

**建议**：GDI+ 版把「当前行逐字」限制为最多 **64 字**（超长行整体绘制），光晕只做一层（缓存好的模糊位图，按行宽缩放）。

---
## 4. 预设 lyrics-nebbia · 雾笺

### 4.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `lyrics-nebbia` / **雾笺**（"Nebbia" = 意大利语「雾」） |
| 运行时实现 | **`folia-gl.js` 的 `NebbiaScene`（WebGL2，默认）**；失败才回退 `folia-modes.js` 的 `NebbiaMode`（Canvas2D） |
| 舞台容器 | `folia.js` 的 `FoliaStage.setMode('nebbia')` → `createGLMode('nebbia')` |
| 街景纹理 | 与画布同尺寸（1:1，`W×H`），由 `drawStreet()` 程序化生成 |
| 水珠纹理 | 同尺寸，`drawDrops()` 程序化生成，`n = round(W*H/8000)` 颗 |
| 掩码纹理 | 同尺寸，`drawMask()` 每帧重画 |
| 字号 | GL：`size = clamp(H*0.14, 30, 110)`，超 `W*0.9` 按比例缩（下限 18）；2D：`clamp(H*0.14, 30, 96)` |
| 颜色 | 雾 = `mix(fog1, fog2, 0.55) * (0.55,0.72,0.95)`；聚光灯暖白 `(1,0.86,0.72)`；目标光斑冷白 `(0.7,0.88,1)` |
| 背景底色 | `#070910`（folia 容器统一垫底） |
| 默认帧率 | 30 |

> 两套实现观感接近但细节不同：**GL 版有水珠折射、双聚光灯、程序化雨丝、两层雾**；2D 版有逐字横带 clip、单聚光灯跟笔尖、雨点命中环、车身晃动。**本文档以 GL 版为主规格**（它是运行时默认），2D 差异在 4.4.5 单列。

### 4.2 视觉描述

**静态观感**：你在**雨夜的车里，隔着一层起雾的车窗**看街。窗外是：近黑的深蓝天空，一排排参差的楼影（比背景更黑），楼上零星亮着 2×3 像素的窗灯（暖橙 / 冷蓝随机），8 团街灯光晕（橙 / 蓝交替），中段有 13 块霓虹招牌（品红 / 青 / 琥珀 / 薄荷绿四色）各自带一团同色光晕。整片街景**被磨砂玻璃糊开**——不是均匀模糊，而是「能看出楼和灯的位置，但看不清边缘」，像一滴水落在镜片上。

车窗上密布**水珠**：10% 是大珠（半径 5–12 px），90% 是小珠（1–3.6 px），每颗都有左上高光 + 中心亮 + 边缘暗环，隔着水珠能看见街景被**放大扭曲**了一点点。

歌词是**被手指在雾上抹出来的**：字是「清晰街道 + 冷白光」被擦掉的雾里透出来的，字的边缘有雾的毛边。**每个字由 4 条横带组成，擦的时候横带交替从左、从右扫开**——所以一个字不是一下出现，而是像被横向抹了 4 下才完整。字是粗体，白色偏冷（叠加的冷白光 `rgba(150,200,255,0.10)→rgba(90,150,220,0.18)`）。

**动态行为**：
- **车在动**：街景与玻璃**以不同幅度晃动**（车身悬挂）——`sx = sin(t*1.7)*0.6 + sin(t*0.63+1.1)*0.9`，玻璃位移 `sx*0.0015`（几乎不动），街景位移 `sx*0.0042`（约 ±0.4% 屏宽）。所以字（在玻璃上）稳，街（在玻璃外）在轻微地摆——这一层视差是「在车里」的关键。
- **雨丝**：整屏斜向细线，`uv.x*90` 的横向密度、纵向以 `2.2+fi*1.1` 的速度下落，亮度 0.4，只在 hash 命中 1.4% 的位置出现。
- **雨点打窗**：2D 版有——命中处扩出一圈水环，半径 `r*(1+(1-life)*2)`，生命 1→0 衰减 `dt*0.9`，alpha 0.35。
- **聚光灯跟随**：两团暖白光斑从左右下方照上来（模拟路灯/车灯），位置由弹簧跟随（`k=34, c=2√34`），左右交替摆动（`targetX = 0.28 + 0.44*(0.5+0.5*sin(t*0.5))`）。
- **当前字的目标光斑**：正在擦的那个字位置有一团冷白高光，亮度 `0.30 + pulse*0.35`，且**只在已擦开的区域可见**（乘 mask：`0.35 + 0.65*mask`）——所以歌词是一路「被光照着浮出来」的。
- **节拍**：`pulse` 只影响两处：目标光斑亮度、雾的透明度（2D 版 `fogA = 0.16 + pulse*0.1`）。**雾笺对音乐的反应是最弱的**（它不是频谱可视化，是氛围片）。

### 4.3 数据通路

| 输入 | 来源 | 用途 |
|------|------|------|
| `lines` / 当前行 | folia 传入 | 决定刻哪些字 |
| 逐字时间 | `t0 = line.time + i*per`，`per = lineDur/chars.length` | 横带扫开的进度 `p` |
| `time` | 播放时间 | 车晃、雨、聚光灯摆动 |
| `pulse` | `app.js pulseLevel()` | 光斑亮度、雾浓度 |
| `mask` 覆盖率 | 已擦区域 | 聚光灯（乘 mask） |
| `drops` | 预生成水珠纹理 | 折射与高光 |

**逐字擦开公式（GL 版 `drawMask`，`folia-gl.js:906-959`）**：

```
size = clamp(H*0.14, 30, 110)
per  = lineDur / chars.length
t0   = line.time + i*per
p    = clamp((time - t0) / max(0.08, per*0.9), 0, 1)

4 条横带：bandH = (size*1.7)/4
每条带：
  r % 2 == 0  → 从 x-2 向右扫：宽 = width*p
  r % 2 == 1  → 从 x+width-bw+2 向左扫：宽 = width*p
p >= 1 时补一整块矩形（x-4, y-size*1.1, width+8, size*2.2）
```

> 注意 `per*0.9` 让擦开速度比「字被唱出来」快 10%，看起来是「字先擦开，声音随后到」。

### 4.4 渲染算法核心

#### 4.4.1 街景生成（`drawStreet`，只跑一次）

```
背景：竖向渐变 #050a14 → #0a1220 (55%) → #03060c
楼群：x 从 -3% 开始，每栋
        bw = (0.05 + hash1(i*2.9)*0.08) * W      // 5%..13% 屏宽
        bh = (0.26 + hash1(i*6.1)*0.42) * H      // 26%..68% 屏高
        填充 #070c17
      窗灯：每 7px 一列、每 9px 一行，
        跳过 hash1(i*17 + r*5 + c*2) < 0.7 的格子（约 70% 是暗的）
        亮灯：2×3 px，hash1(i+r+c)>0.5 ? rgba(255,190,120,0.9) : rgba(120,190,255,0.75)
街灯：8 团，位置 (hash1(k*3.3)*W, H*(0.5+hash1(k*8.1)*0.35))，半径 W*0.09
      颜色 k%2 ? rgba(255,175,95,0.55) : rgba(110,190,255,0.5)
霓虹：13 块，nx=hash1(k*4.1)*W, ny=H*(0.4+hash1(k*6.7)*0.2)
      nw=W*(0.03+hash1(k*9.3)*0.05), nh=H*(0.03+hash1(k*2.2)*0.05)
      颜色 ['255,86,160','96,220,255','255,196,110','160,255,200'][k%4]，alpha 0.9
      + 同色径向光晕（半径 W*0.05，alpha 0.35→0）
```

#### 4.4.2 水珠生成（`drawDrops`）

```
n = round(W*H / 8000)          // 1920×1080 → 259 颗
big = hash1(i*3.7) < 0.10      // 10% 大珠
r   = big ? 5 + hash1(i*5.1)*7        // 5..12 px
          : 1 + hash1(i*7.3)^2 * 2.6  // 1..3.6 px
径向渐变（中心偏左上 r*0.3, r*0.35 处）：
  0    rgba(255,255,255,1)
  0.5  rgba(190,215,245,0.5)
  1    rgba(20,30,50,0.28)
最后把 RGB 全写成 A（把 alpha 复制到 rgb）→ 纹理里 r=g=b=覆盖率
```

> 这个「把 alpha 写进 rgb」的手法用于 shader 里同时取「高光」与「本体」。

#### 4.4.3 雾与合成（`FS_NEBBIA`，`folia-gl.js:691-757`）

```glsl
// 1) 两级模糊的街景
fog1 = blur(streetTex, 2.2)        // 1/2 尺寸 RT
fog2 = blur(streetTex, 3.4)        // 1/2 尺寸
fog  = mix(fog1, fog2, 0.55) * uFogTint        // uFogTint = (0.55,0.72,0.95) 冷蓝
// 2) 清晰街景
sharp = texture(uStreet, uv + sceneShift).rgb
// 3) 玻璃/车身晃动
sx        = sin(t*1.7)*0.6 + sin(t*0.63+1.1)*0.9
glassShift= vec2(sx*0.0015, sin(t*1.3)*0.0012)
sceneShift= vec2(sx*0.0042, sin(t*1.3)*0.0026)
// 4) 水珠折射
dropsRaw = texture(uDrops, uv + glassShift).r
refr     = vec2(cos(uv.y*320.0), sin(uv.x*280.0)) * dropsRaw * 0.006
dropHi   = texture(uDrops, uv + refr + vec2(-0.004,-0.005)).r
// 5) 擦开：mask 决定「雾 / 清晰」
mask = texture(uMask, uv).a
col  = mix(fog, sharp*1.35, mask)
col += vec3(0.75,0.85,1)*dropHi*0.35            // 水珠高光
col -= vec3(0.05,0.07,0.10)*dropsRaw*0.35        // 水珠暗边
// 6) 双聚光灯
a = uv - spotA;  b = uv - spotB
coneA = exp(-dot(a,a)*5.5);  coneB = exp(-dot(b,b)*5.5)
col += vec3(1,0.86,0.72) * (coneA*0.10 + coneB*0.08)
// 7) 当前字的目标光斑
glow = exp(-dot(uv-spot, uv-spot)*26.0)
col += vec3(0.7,0.88,1) * glow * (0.30 + pulse*0.35) * (0.35 + 0.65*mask)
// 8) 雨
ruv = vec2(uv.x*90 + fi*13.7, uv.y*6 - t*(2.2 + fi*1.1))
rain += step(0.986, hash(floor(ruv))) * (0.5 - fi*0.12)
col += vec3(0.62,0.76,1) * rain * 0.4
// 9) 暗角
col *= 0.55 + 0.45*smoothstep(1.5, 0.35, length(uv-0.5)*1.6)
```

绘制顺序（`folia-gl.js:967-1033`）：
1. `street` RT ← 原街景（用 blur 程序 + 0 位移做拷贝）
2. `fog1` RT（1/2 尺寸）← blur(street, 2.2,2.2)；`fog1b` ← blur(fog1,3.4,3.4)
3. `fog2` RT（1/4 尺寸）← blur(street,1.6,1.6)；`fog2b` ← blur(fog2,2.6,2.6)
4. 合成到屏幕（FS_NEBBIA）
5. 释放 5 个 RT

#### 4.4.4 聚光灯弹簧（`NebbiaScene`）

```
k = 34, c = 2*sqrt(34) = 11.66          // 临界阻尼
targetX = 0.28 + 0.44*(0.5 + 0.5*sin(t*0.5))
spotA = 弹簧跟随 (targetX, 0.60)
spotB = 弹簧跟随 (1-targetX, 0.60)
```

#### 4.4.5 2D 回退版差异（`NebbiaMode`，`folia-modes.js:353-672`）

| 项 | GL 版 | 2D 版 |
|----|-------|-------|
| 雾 | 两级 RT 模糊 | `ctx.filter='blur(clamp(W*0.012,6,22)px)'` 画街景 |
| 清晰层 | `sharp`（未模糊）乘 mask | tmp 层画 `blur clamp(W*0.0035,2,7)px` 的街景 + 冷白光，`destination-in` 乘遮罩，`lighter` alpha 0.9 叠回 |
| 边缘雾光 | 无 | 再叠一次 `blur W*0.006`、alpha 0.18 |
| 水珠 | 折射 + 高光在 shader | 逐颗径向渐变画出，**整体随车身晃动**（`sin(t*1.7)*0.6+sin(t*0.63+1.1)*0.9`） |
| 雨 | shader 程序化 | 每 0.02s 生成 1 个「命中环」，上限 260，生命 1→0（`dt*0.9`），半径 `r*(1+(1-life)*2)` |
| 聚光灯 | 双灯弹簧 | 单灯跟随**最后一个字的笔尖**，`k=1-exp(-dt*6)`，`r=max(W,H)*0.34`，accent 0.22→secondary 0.1，lighter |

### 4.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. **「雾里擦出字」**——清晰层与雾层的 mask 合成。这是这个预设的名字来源，不能改成「普通模糊背景 + 清晰字」。
2. **逐字 4 条横带交替扫开**。这是它区别于其他歌词模式的签名动作。
3. **街景的层次**：楼影 + 窗灯 + 街灯光团 + 霓虹四色光晕（缺一层就像一块灰板）。
4. **车晃视差**：街景晃 0.42%、玻璃晃 0.15%，两者不同步。
5. 水珠（可降级为「高光点 + 暗环」，但仍需存在）。
6. 冷蓝调（不是黑白，是整个预设的色温）。

**可简化**：
- **水珠折射必须降级**：GDI+ 做不了逐像素 UV 扭曲（除非手写 resample 循环，每颗珠几十像素 × 数百颗，太贵）。替代：预生成 3 档水珠精灵（大/中/小），「精灵内部」画好一份**模糊街景的小块**（从雾层位图里取一小块，缩放 1.15× 画进圆内，再叠白色高光弧 + 暗环）→ 静止时和原版几乎一样；晃动时因为整块街景在动、水珠不动，看起来依然正确。**这是最优解**。
- **两级模糊 → 一次降采样 + 两次盒式**：`streetBitmap` 缩到 1/4 → `BoxBlur(半径 2)` → `BoxBlur(半径 3)` → 放大。因为街景是静止的，**这层雾可以只算一次并缓存**；只有「车身晃动」需要每帧偏移（用 `Graphics.DrawImage` 的源矩形偏移即可，无需重算模糊）。
- 雨丝：40 条线，每帧 40 次 `DrawLine`（或一条缓存位图平铺 + 偏移）。
- 双聚光灯：2 个径向渐变（预烘焙 128×128 精灵，`DrawImage` 拉伸）。

**GDI+ 合成方案（关键）**：

GDI+ **没有** `destination-in`、也没有加法混合。雾笺的「mask 合成」必须手写：

```
每帧：
  fogBmp   = 缓存的雾层（1/4 尺寸模糊后放大，已含冷蓝 tint）
  clearBmp = 缓存的清晰街景（含偏移）
  1) g.DrawImage(fogBmp, 全屏)                       // 底：雾
  2) 手写 LockBits 合成（只在 mask 包围盒内）：
       for each pixel in maskBBox:
          a = mask.A
          out = fog*(1-a) + clear*1.35*a
  3) 回贴
  4) 水珠精灵：逐个 DrawImage（259 颗 → 259 次，可接受）
  5) 聚光灯 + 光斑：手写加法（或 Graphics 的 `CompositingMode.SourceOver` 近似，因为都是亮色叠加）
  6) 雨：DrawLine 40 次
  7) 暗角：预烘焙位图
```

> **优化**：mask 只有当前一行（≤ 30 字 × 4 带 = 120 个矩形），包围盒约 90% 屏宽 × 20% 屏高 ≈ 0.18 屏面积。只在这个包围盒里做像素合成 → 1920×1080 的 18% ≈ 37 万像素，C# unsafe 约 1.5-2.5 ms。可接受。

**另一个更省的做法**：因为 mask 是**矩形并集**，可以直接 `g.SetClip(new Region(rects))` 然后画「清晰街景 − 雾」的差异图（预乘好的），完全不用 LockBits。缺点是边缘是硬边（原版也因此偏硬）。**推荐先用这个，视觉 95% 接近**，需要柔边再加 1px 羽化。

### 4.6 性能预算

| 项 | 原实现（GL） | GDI+ 目标 |
|----|--------------|-----------|
| 每帧 RT | 5 个（street + fog1/fog1b + fog2/fog2b） | 0（全部预烘焙） |
| 全屏 pass | ~6 次 | 3 次（雾 / 合成 / 暗角） |
| 水珠 | 纹理采样 | 259 次 DrawImage（或 1 次整图） |
| 雨 | shader | 40 次 DrawLine |
| 文字 | mask 纹理（Canvas2D 绘制） | 120 个 FillRectangle + 30 次 DrawString（用于 mask 位图） |
| 预算 | 30 fps | 30 fps @1080p：合成 2ms + 水珠 1ms + 其余 2ms ≈ 5ms |
| 建议 | — | mask 包围盒裁剪；水珠用整图缓存（晃动时只平移整图） |

---

## 5. 预设 lyrics-diorama · 镜台

### 5.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `lyrics-diorama` / **镜台**（"Diorama" = 立体透视模型） |
| 运行时实现 | **`folia-gl.js` 的 `DioramaScene`（WebGL2，默认）**；回退 `folia-modes.js` 的 `DioramaMode`（Canvas2D） |
| 核心创意 | 每行歌词是一块**发光牌匾**，沿 -Z 排成一条隧道；相机在隧道里跟着当前行往前滑 |
| 文字图集 | 1024×1024，8 个槽（`slotH=128`），覆盖 `[ai-2, ai+5]` |
| 槽内字号 | `slotH*0.52 = 66.56 px`；超 94% 槽宽按比例缩 |
| 牌匾尺寸 | 宽：hero `6.3` / 普通 `5.5`（世界单位）；高 `bandH = min(slotH, size*1.42)` |
| 间距 | GL：`step = 7.4`，hero 偏移 `5.8`；2D：`step = 8`，`heroDist = 5.2` |
| 相机 | `perspective(42°, w/h, 0.1, 160)`；eye = `[orbit, 1+rise, camZ+breathe]` |
| 雾 | `1 - smoothstep(10, 40, depth)` |
| 点云 | 520 个（GL）/ 576 个（2D） |
| 背景 | `clearColor(0.015,0.02,0.035)` + 地面透视网格 + 光晕 + 暗角 + 噪点 |
| 颜色 | `tint = palette0`；已唱字 `#ffffff` + `rgba(160,215,255,0.85)` 光晕；未唱 `rgba(168,190,220,0.62)` |
| 默认帧率 | 30 |

### 5.2 视觉描述

**静态观感**：歌词被一块块做成**竖立的发光牌匾**，排在一条笔直的隧道里，每块间距 7.4 个单位，越远越沉进蓝黑色的雾。牌匾本身是「贴在空间里的平面」——不是 3D 立体字，而是**一个字块被做成灯箱**：白字 + 围绕字的青色光晕（`shadowBlur = size*0.28`），整块牌匾带一点 tint 色的底色，亮度随「是否已唱」变化。

地面是一张**发光的透视网格**（`horizon=0.40`，向消失点收敛，网格线随 `time*0.06` 缓慢向后流动），像站在一个巨大的虚拟舞台上。画面上方有中心光晕（`(0.5,0.44)` 处的椭圆辉光），四周压暗。

**动态行为**：
- **往前滑**：当前行变化时，相机目标 z 是 `-ai*step + hero`，用 `1-exp(-7.5*dt)` 平滑追（约 0.13s 时间常数）；如果跳变超过 `step*1.6 = 11.8` 就直接吸附（换段/跳句时避免「瞬移感」变「滑行感」）。所以**唱到下一句时，整条隧道往后刷**——牌匾一块块从画面里掠过。
- **镜头永不静止**：`orbit = sin(t*0.31)*1.7 + sin(t*0.13+0.7)*0.9`（横向 ±2.6），`rise = sin(t*0.23+2)*0.6`，`breathe = sin(t*0.17)*1.15`（前后 ±1.15），`roll = sin(t*0.11+1.3)*0.055`（约 ±3.2° 的滚转）——像一台在轨道上缓慢环绕的摄影机。
- **看向当前行但偏一点**：`lookAt = [lineX(ai)*0.45, lineY(ai)*0.45, -ai*step - 1.6]`，其中 `lineX(i)=sin(i*0.9)*1.7`、`lineY(i)=sin(i*0.75)*0.55`——**每块牌匾的 x/y 位置有轻微的正弦偏移**，所以隧道不是一条完美的直线，而是「挂歪了一点点」，像手工摆的灯箱。
- **逐字擦亮**：`reveal = clamp((t - line.time)/max(0.5, lineDur*0.72), 0, 1)`——当前行的字从左往右被打亮（图集按 reveal 重绘：已唱白字 + 青光，未唱灰蓝）。
- **点云**：520 个微光点从远处向相机漂来（z 用 `mod(aPos.z - camZ, 44) - 44` 循环），每个是 1–4 px 的圆点，alpha 随距离衰减——给「隧道里有空气」的体感。
- **后处理**：`dof`（1/2 尺寸，模糊半径 1.6 + 2.4）把远近压糊一点；`bloom`（1/4 尺寸，半径 2.2 + 3.4）让牌匾的光晕溢出。**这两层后处理是「灯箱感」的核心**。
- **节拍**：`pulse` 加到 bloom 强度（`*(0.85 + pulse*0.4)`）。除此之外镜台对音频几乎不反应——它是「歌词的展示容器」，不是频谱。

### 5.3 数据通路

| 输入 | 来源 | 用途 |
|------|------|------|
| `lines` | folia 传入 | 决定块数、z 位置、图集内容 |
| `ai` | `indexAt(time)`：最后一个 `time <= t` 的行 | 当前行 z、图集窗口、lookAt |
| `reveal` | `(t - line.time)/(lineDur*0.72)` | 逐字擦亮（影响图集重建） |
| `time` | 播放时间 | orbit/rise/breathe/roll、网格流动 |
| `pulse` | `pulseLevel()` | bloom 亮度 |
| `tint` | `palette0` | 牌匾底色、光晕 |

**注意**：`reveal` 是**图集缓存键的一半**（`atlasKey = "${ai}:${reveal.toFixed(2)}"`）——每 0.01 的 reveal 变化都可能触发一次 1024×1024 图集重绘。原实现已因此踩过「第二首黑屏」的坑（`setLines` 换数组才失效），复刻时用「每帧检查当前行变化 + 只在需要时重绘一行」的策略。

### 5.4 渲染算法核心

#### 5.4.1 世界布局

```
lineZ(i) = -i * step          // step = 7.4
lineX(i) = sin(i*0.9) * 1.7
lineY(i) = sin(i*0.75) * 0.55

牌匾 quad（实例化）：
  世界位置 = [lineX(i) + local.x*width,  lineY(i) + local.y*height,  lineZ(i)]
  width = hero ? 6.3 : 5.5
  height = bandH/1024（图集槽高归一化后的比例）
```

#### 5.4.2 牌匾着色（`FS_DIORAMA`）

```glsl
col   = mix(uTint*1.15, vec3(1.0,0.985,0.96), clamp(vGlow));
col  *= 0.70 + 0.60*texel.a;          // 图集 alpha（字形）调制亮度
alpha = texel.a * (1 - smoothstep(10.0, 40.0, vDepth));   // 雾 = 透明度衰减
```

> **不用加法混合**：牌匾是 `SRC_ALPHA/ONE_MINUS_SRC_ALPHA` 正常混合，靠颜色本身够亮 + bloom 产生「发光」。这比真加法省一半填充率。

#### 5.4.3 图集生成（`DioramaScene`，`drawAtlas`）

```
1024×1024，槽高 128，共 8 槽（ai-2 .. ai+5）
每槽：
  size  = 128*0.52 = 66.56
  字宽超 0.94*1024 时按比例缩
  y 基线 = 槽中心
  已唱（i < ai，或 i==ai 且字 t0<=time）：
     fillStyle #ffffff
     shadowColor rgba(160,215,255,0.85)
     shadowBlur  = size*0.28 = 18.6
  未唱：
     fillStyle rgba(168,190,220,0.62)
  bandH = min(128, size*1.42) = 94.5
```

#### 5.4.4 相机（`render`，`folia-gl.js:538-685`）

```
// 目标 z（相机沿 +Z 后退，牌匾在 -Z）
targetZ = -ai*step + heroZ            // heroZ = 5.8
camZ   += (targetZ - camZ) * (1 - exp(-7.5*dt))
if (|targetZ - camZ| > step*1.6) camZ = targetZ    // 吸附

orbit   = sin(t*0.31)*1.7 + sin(t*0.13+0.7)*0.9
rise    = sin(t*0.23+2.0)*0.6
breathe = sin(t*0.17)*1.15
roll    = sin(t*0.11+1.3)*0.055

eye    = [orbit, 1.0 + rise, camZ + breathe]
lookAt = [lineX(ai)*0.45, lineY(ai)*0.45, -ai*step - 1.6]
up     = rotate(roll) 绕视线方向的滚转
persp  = 42° 垂直 FOV，aspect = w/h，near 0.1，far 160.0
```

#### 5.4.5 每块亮度与透明度

```
rel = i - ai
alpha = rel == 0 ? 1.0
      : rel < 0  ? 0.32        // 已唱过：压暗
      : rel == 1 ? 0.62        // 下一句：稍亮（预告）
      : 0.34                   // 更远：暗
glow  = rel == 0 ? 1.0 : 0.28
```

#### 5.4.6 后处理

```
dofRT   = 1/2 尺寸；blur(dofRT, 1.6) → blur(2.4)
bloomRT = 1/4 尺寸；blur(bloomRT, 2.2) → blur(3.4)

FS_COMPOSITE_SIMPLE:
  band = smoothstep(0.12, 0.42, abs(uv.y-0.5)*2) * 0.55      // 屏幕上下缘额外模糊
  col  = scene + bloom*(0.85 + pulse*0.4)
  col *= 0.6 + 0.4*vig                                        // 暗角
  // 地面网格（见下）
  // 雾、光晕、噪点
```

**地面网格（这个预设的「舞台」）**：

```glsl
horizon = 0.40
if (uv.y < horizon):
  dy = horizon - uv.y
  gp = vec2((uv.x-0.5)/dy, 1.0/dy)            // 透视除法
  lx = abs(fract(gp.x*2.6) - 0.5)
  lz = abs(fract(gp.y*0.55 - time*0.06) - 0.5)
  grid = (1 - smoothstep(0.02,0.075,lx)) + (1 - smoothstep(0.02,0.075,lz))
  grid *= smoothstep(0.0,0.12,dy) * (1 - smoothstep(0.45,0.85,dy))
  col += uHalo * grid * 0.09
```

**雾 / 光晕 / 噪点**：

```glsl
col += smoothstep(0.62, 0.0, vUv.y) * 0.10 * vec3(0.16,0.22,0.34)     // 下方雾
halo = exp(-pow(length((uv - vec2(0.5,0.44)) * vec2(1.0,1.45)), 2.0) * 3.2)
col += uHalo * halo * 0.16
col += (hash(uv*uRes + t) - 0.5) * 0.02
```

### 5.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. **隧道纵深**：牌匾沿 -Z 排列 + 透视缩小 + 雾衰减。这是「镜台」的全部。
2. **当前块最亮、上一块压暗、下一块半亮**（0.32 / 1.0 / 0.62 / 0.34 的层次）。
3. **相机永远在飘**（orbit/rise/breathe/roll），不是死盯着。
4. **牌匾位置的正弦偏移**（`lineX/lineY`），让隧道「不直」。
5. **地面透视网格**（向消失点收敛 + 向后流动）。
6. **bloom 溢光**（灯箱感）。
7. 点云微光。

**可简化**：
- 牌匾的「图集」→ GDI+ 里直接用 `DrawString` 画到**离屏位图**（每块一张，缓存；当前行随 reveal 每 0.1 重画一次即可，不必每帧）。
- 3D 投影 → 手写：`eye/lookAt` 建基向量，`project(p)` 返回屏幕点 + 深度。牌匾是**轴对齐的平面**，只需投影 4 个角点 → 用 `Matrix` 仿射映射（GDI+ 的 `DrawImage` 支持 3 点仿射：`g.Transform = new Matrix(m11,m12,m21,m22,dx,dy)`）。
  - 关键：4 个角点投影后是**梯形**（有透视），仿射只能变平行四边形。原 2D 回退版也是用 3 点仿射（top-left/top-right/bottom-left）近似 → **视觉可接受**（牌匾小、透视弱）。
  - 若要更准：把牌匾切成 4 条横条分别仿射（成本 ×4）。**建议不切**。
- 雾 → 每块按深度混背景色 + alpha（牌匾层面），不做逐像素。
- dof/bloom → 全屏降采样 + 盒式模糊；GDI+ 可用 `graphics.DrawImage` 的 `InterpolationMode.HighQualityBilinear` 做 1/4 降采样 + 手动 box blur（BoxBlur 用 LockBits，半径 2-3，1/4 尺寸下很快）。
- **深度排序**：牌匾沿 z 排，远→近直接按 `|i-ai|` 降序画即可（和 folia 文章一样）。点云穿插在牌匾之间 → 先画远点云、再画牌匾、再画近点云（按 z 分两半）。

**GDI+ 具体方案**：

```
1) 背景：预烘焙「网格 + 光晕 + 暗角 + 噪点」位图（网格随 time 流动 → 用两张位图交替偏移，
   或直接每帧画 20 条向消失点收敛的线，很便宜）
2) 点云：520 个小圆点，按 z 排序后分两批（牌匾之后 / 之前）画
3) 牌匾（i 从 ai-2 到 ai+5）：
     p0..p3 = project(四角)
     if 深度 < 0.5 或超出屏幕: skip
     g.Transform = 3 点仿射
     g.DrawImage(牌匾位图, 目标矩形)
     g.ResetTransform()
4) bloom：取整帧 1/4 降采样 → BoxBlur(2) + BoxBlur(3) → 放大 → 加法叠加（手写）
5) dof：1/2 降采样模糊后按 `band` 权重混合上下缘（可用两条渐变遮罩，很便宜）
```

**必须注意**：GDI+ 的 `DrawImage` 仿射**不做透视校正**，牌匾在近处（大角度）会轻微变形。原版 2D 回退也是这么做的，所以「像」不是问题。

### 5.6 性能预算

| 项 | 原实现（GL） | GDI+ 目标 |
|----|--------------|-----------|
| 牌匾 | 8 个实例化 quad | 8 次 DrawImage（仿射） |
| 点云 | 520 点 | 520 次 FillEllipse（或 8 档精灵 ×520） |
| 背景网格 | shader | 20 条 DrawLine |
| 后处理 | dof + bloom（6 个 RT） | 2 次降采样 + 4 次盒式 + 2 次合成 |
| 每帧绘制调用 | 1 实例化 + 1 全屏 + 4 pass | 8 + 520 + 20 + 6 ≈ 554 |
| 预算 | 30 fps | 30 fps 稳（点云 520 次 DrawImage ≈ 1ms；牌匾 8 次 ≈ 0.1ms；bloom ≈ 2ms） |
| 建议 | — | 点云可降到 300；牌匾位图缓存上限 8 张（不要 26 张） |

---
## 6. 预设 lyrics-flash · 霓虹字卡

### 6.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `lyrics-flash` / **霓虹字卡** |
| 实现 | `folia-modes.js`：`FlashMode`（**只有 Canvas2D 版，没有 GL 版**） |
| 布局 | 单句大字，居中于 `(W*0.5, H*0.48)` |
| 字号 | `base = min(H*0.32, W*0.19)`；字 `size = base*0.92`（最终 clamp 到 `base*0.55`） |
| 字体 | **衬线**：`700 ${size}px Georgia, "Songti SC", "SimSun", "Times New Roman", serif` |
| 配色 | `FLASH_PALETTE = ['#2ee6e0','#ff2f4e','#3a6bff','#ffb52e']`（青/红/蓝/金），**每换一行轮换一个**，与封面调色板无关 |
| 背景 | 竖向渐变，主色向黑混合 93% / 62%+14%p / 26%+28%p / 88% |
| 几何框 | 4 种，**每换一行轮换**：无框 / 实心圆角方块 / 45° 菱形 / 方框+内切圆 |
| 缩放 | `_scale += ((1 + p*0.055) - _scale) * 0.24`（每帧趋近，约 4 帧到位） |
| 自绘空态 | `selfEmpty = true`（没歌词时也画歌名，不显示「无歌词」提示） |
| 默认帧率 | 30 |

> 这是唯一**完全不吃封面调色板**的歌词模式——颜色由 `FLASH_PALETTE` 轮换决定。`accent` 只在 paletteHex 取不到时兜底。

### 6.2 视觉描述

**静态观感**：一张**霓虹灯牌海报**。整屏被主色染色：顶部几乎全黑，中间（30%–52% 高度）最亮、几乎就是主色本身，底部又压暗——像一块从背后打光的彩色亚克力板。中央有一团大范围的主色辉光（半径 `max(W,H)*0.62`，中心 alpha `0.24+0.26p`）。

中间是**一句巨大的衬线字**（Georgia / 宋体），**不是填充色，而是「描边空心字」**——外面一圈粗的主色描边（`lineWidth = max(1.6, size*0.028)`）+ 主色光晕（`shadowBlur = 20+32p`），里面再一圈细的白色描边（`lineWidth = max(0.8, size*0.011)`，alpha 0.46）。所以字看起来是「霓虹灯管弯出来的」，中空、双层、带光晕。

字外围有**几何框**，每换一句换一种：
- **无框**：只有字，最干净。
- **实心圆角方块**：一块 `box = base*1.42` 见方的大色块（圆角 `box*0.3`），alpha 0.88，字变成**反白**（主色填充 + 白描边 + 黑色投影）。
- **45° 菱形框**：旋转 45° 的空心方框，边长 `box*0.74*2`。
- **方框 + 内切圆**：一个矩形（`2box × 1.88box`）加一个内切圆（`r = box*0.86`），像霓虹招牌的「取景框」。

底部 87% 高度处有一行小字：`歌名 · 歌手`，主色、alpha 0.5、字号 `max(10, H*0.021)`。

**动态行为**：
- **每句换色换框**：行变化时 `_shape = (_shape+1)%4`、`_colorStep = (_colorStep+1)%4`，所以整屏颜色和框型**逐句轮换**——这是「字卡」的节奏来源。
- **节拍鼓包**：`p`（pulse）把整组元素（框 + 字）缩放 `1 + p*0.055`，用 `*0.24` 的低通跟随，所以鼓点来时整张卡「胀」一下，约 4 帧到位、之后缓慢回落。
- **辉光呼吸**：框的 `shadowBlur` 从 26（静）到 70（强拍），背景中段亮度也从 0.62 到 0.76——整个画面随低频呼吸。
- **长句自动降级**：一句话太宽（> `W*0.72`）就先缩字号；缩到 `base*0.42` 以下且字数 >7 时**拆成两行**（`size = base*0.52`，行高 `size*1.16`）；再按字数限宽 `byChars = (W*0.76)/最长行字数 * 1.32`；最后硬限 `base*0.55`。三道保险保证任何一句话都不会溢出。

### 6.3 数据通路

| 输入 | 来源 | 用途 |
|------|------|------|
| 当前行文本 | `activeLineIndex()` → `lines[ai].text` | 唯一内容；空则回退到第一句非空、再回退到歌名 |
| `time` | 播放时间 | 形状/颜色轮换的判定 |
| `pulse` | `pulseLevel()` | 缩放、辉光、背景亮度 |
| 调色板 | **不使用**（仅兜底） | — |

**无逐字时间**：霓虹字卡是「整句同时呈现」，没有逐字点亮。

### 6.4 渲染算法核心

```
// 1) 背景
bg = linearGradient(0,0 → 0,H):
   0    mixHex(accent, '#000000', 0.93)
   0.30 mixHex(accent, '#000000', 0.62 + p*0.14)
   0.52 mixHex(accent, '#000000', 0.26 + p*0.28)
   1.0  mixHex(accent, '#000000', 0.88)
fillRect(0,0,W,H)

glow = radialGradient(W/2,H/2, 0 → max(W,H)*0.62):
   0   rgba(accent, 0.24 + 0.26p)
   0.5 rgba(second, 0.08)
   1   transparent
fillRect(0,0,W,H)

// 2) 形状轮换（每换行一次）
if (ai !== _shapeLine):
    _shapeLine = ai
    _shape = (_shape + 1) % 4
    _colorStep = (_colorStep + 1) % 4
    _shapeAt = t
accent = FLASH_PALETTE[_colorStep]

// 3) 整体缩放
_scale += ((1 + p*0.055) - _scale) * 0.24
translate(W/2, H*0.48); scale(_scale)

box = base*1.42
lineJoin = round
shadowColor = rgba(accent, 0.9)
lineWidth  = max(2, base*0.032)
strokeStyle= rgba(accent, 0.92)

switch (_shape):
  case 0:  // 无框
     break
  case 1:  // 实心圆角方块
     shadowBlur = 30 + 58p
     fillStyle  = rgba(accent, 0.88)
     roundedBox(cx=0, cy=0, r=box*0.30, half=box*0.94); fill()
  case 2:  // 45° 菱形
     shadowBlur = 28 + 46p
     rotate(π/4);  d = box*0.74;  strokeRect(-d,-d, 2d, 2d)
  case 3:  // 方框 + 内切圆
     shadowBlur = 24 + 40p
     strokeRect(-box, -box*0.94, box*2, box*1.88)
     arc(0,0, box*0.86); stroke()

// 4) 文字
solid = (_shape === 1)
size  = base*0.92
font  = `700 ${size}px Georgia,"Songti SC","SimSun","Times New Roman",serif`
if (measure(text) > W*0.72):
    size *= W*0.72 / measure
    if (size < base*0.42 && len > 7):
        拆两行（优先在最后一个空格处切，找不到就中分），size = base*0.52
byChars = (W*0.76 / 最长行字数) * 1.32
size = min(size, byChars, base*0.55, ...)；size = max(12, size)
textAlign = center; textBaseline = middle
lineH = size*1.16;  y0 = (两行 ? -lineH*0.5 : 0)

for each line:
    y = y0 + i*lineH
    if (solid):
        shadowColor = rgba(0,0,0,0.5); shadowBlur = 10
        fillStyle = rgba(accent, 0.98); fillText(line, 0, y)
        lineWidth = max(1.2, size*0.02); strokeStyle = rgba(#fff, 0.5); strokeText(line, 0, y)
    else:
        shadowColor = rgba(accent, 0.95); shadowBlur = 20 + 32p
        lineWidth = max(1.6, size*0.028); strokeStyle = rgba(accent, 0.96); strokeText(line, 0, y)
        shadowBlur = 0
        lineWidth = max(0.8, size*0.011); strokeStyle = rgba(#fff, 0.46); strokeText(line, 0, y)

// 5) 底部小字
font = `500 ${max(10, H*0.021)}px "PingFang SC","Microsoft YaHei","Segoe UI",system-ui,sans-serif`
fillStyle = rgba(accent, 0.5);  fillText("歌名 · 歌手", W/2, H*0.87)
```

> **核心是「stroke 而不是 fill」**：非实心模式下文字是空心描边。复刻时如果用 `DrawString` 填充，观感会完全不同（变成实心粗字）。GDI+ 里用 `GraphicsPath.AddString` + `DrawPath` 得到轮廓，再 `Pen` 描边——但 `AddString` 本身要先「填充路径」，所以要 `g.DrawString` 到透明位图取轮廓，或用 `GraphicsPath.AddString` 后 `g.DrawPath(pen, path)`（GDI+ 的 AddString 返回的是**文本轮廓**，DrawPath 直接描边即可，不需要填充）。

### 6.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. **空心描边衬线字**（双层：粗主色 + 细白），这是「霓虹灯管」的全部。
2. **每句轮换配色/框型**（4 种框 × 4 色）。
3. **整屏主色染色**（渐变 + 中心辉光），不是黑底白字。
4. 节拍鼓包（整组缩放 5.5%）。

**可简化**：
- `shadowBlur` 光晕 → 预烘焙「发光字位图」：把当前句渲染到一张 `W×H` 的位图（只含主色描边），降采样到 1/4 做 2 次盒式模糊（半径 4、6），再放大按 `alpha = 0.35 + 0.3p` 叠加 → 得到柔和的大范围光晕。**这是 GDI+ 里最接近 shadowBlur 的做法**，比「多重偏移描边」干净得多。
- 圆角矩形：GDI+ 有 `GraphicsPath` + `AddArc`，或直接用 `FillPath` 四角圆弧（`radius = box*0.3`）。
- 菱形：`g.RotateTransform(45)` + `DrawRectangle`，或旋转到临时位图。
- 字体：Georgia 在 Windows 上存在；中文回退 `SimSun`（宋体）或 `Microsoft YaHei`（但雅黑是黑体，不是衬线）。**建议：英文用 Georgia，中文用 SimSun（宋体）——这才是「衬线」观感**。

**GDI+ 具体方案**：

```
缓存：字卡层位图（W×H，含框 + 文字 + 光晕），只在「行变化 / p 变化超过 0.15 / _scale 变化超过 0.01」时重绘。
      鼓包缩放用 g.ScaleTransform 直接缩放整张缓存位图（画质略糊但省）。
      光晕：单独的 1/4 位图，模糊后叠加。

每帧：
  1) 背景渐变（1 次 LinearGradientBrush，缓存）
  2) 中心辉光（1 次 RadialGradientBrush，缓存成位图）
  3) DrawImage(字卡位图, 目标矩形（按 _scale 缩放）)
  4) DrawImage(光晕位图, 加法近似：用白色半透明叠加 or 手写加法)
  5) 底部小字（1 次 DrawString，缓存）
```

### 6.6 性能预算

| 项 | 原实现（Canvas2D） | GDI+ 目标 |
|----|--------------------|-----------|
| 每帧绘制 | 1 背景 + 1 辉光 + ≤4 个路径 + ≤4 次 strokeText | 5 次 DrawImage |
| 重绘频率 | 每帧 | 只在 p/scale/行变化时重绘字卡层（约 10–20 次/秒） |
| 预算 | 60 fps | 60 fps 轻松（缓存命中时 <1ms；重绘帧 ~8ms） |
| 建议 | — | 字卡层缓存 + 光晕层缓存；`_scale` 用位图缩放而不是重画 |

---

## 7. 预设 lyrics-liquid · 流影

### 7.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `lyrics-liquid` / **流影** |
| 实现 | `folia-modes.js`：`LiquidMode`（**只有 Canvas2D 版**） |
| 背景 | 对角渐变 `#071c18 → #0a262a → #051714`（墨绿） |
| 液体光团 | **5 个**大半径径向渐变球，`lighter` 混合，缓慢漂移 |
| 湍流 | **34 条**正弦细带，从屏幕底部向上升起 |
| 取景框 | 细线矩形（`pad = min(W,H)*0.075`）+ 四角 L 形标记 |
| 正文 | **5 行**竖向堆叠（当前行 ±2），衬线 600，当前行**逐词**亮起 |
| 字号 | `baseSize = clamp(min(W*0.058, H*0.135), 16, 88)`；居中 `cy = H*0.47`；行距 `baseSize*1.42` |
| 字体 | `600 ${size}px Georgia, "Songti SC", "SimSun", "Times New Roman", serif` |
| 配色 | 青 `46,168,176` / 蓝 `58,132,190` / 亮青 `96,206,190`；正文纯白 |
| 默认帧率 | 30 |

### 7.2 视觉描述

**静态观感**：一块**墨绿色的液体**在缓缓流动。底色是从左上到右下的深墨绿渐变，上面浮着 5 团大而柔的光斑（半径可达 `max(W,H)*0.62*0.7 ≈ 0.43 屏宽`），颜色只有三种：青、蓝、亮青，全部用 `lighter` 叠加——所以重叠处会变得更亮更白，像液体里的光被搅在一起。

液面有**湍流纹理**：34 条几乎水平的细正弦带，从屏幕底部（`depth=1`）往顶部（`depth=0`）铺，每条由 3 个不同频率的正弦叠加而成（3.1+4.4d、9.7+7.3d、17.2），并且**越靠下越亮越粗**（`alpha*(1-depth*0.45)`）——看起来像缓慢流动的水纹/丝绸。

画面四周有**细线取景框**：一个内缩 7.5% 短边的矩形（alpha 0.34），四角各有一段 L 形白色标记（长 `min(W,H)*0.045`，alpha 0.55）——像摄影机的取景器/取景框，给画面一种「被观看」的精致感。

中间是**5 行衬线歌词**竖向排列，当前行在正中（约 47% 高度），上下各 2 行。当前行最大最亮（纯白，alpha 0.95），上下行按距离缩小（每级 ×0.8）并变淡（alpha 0.46 / 0.32）；行距约 1.42 倍字号，所以整体像一列竖向滚动的字幕。

右下角有一个**旋转的细环**（半径 `baseSize*0.16`，转速 `t*0.55` rad/s，青色 alpha 0.35~0.65）——纯粹的装饰细节，但少了会显得「空」。

**动态行为**：
- **液体漂移**：每个光团的中心按自己的频率做椭圆漂移（`x + sin(t*vx*6+i)*0.09`、`y + cos(t*vy*5+i*1.7)*0.09`，幅度 9% 屏宽），半径随 `p` 呼吸（`*(1 + p*0.10 + sin(t*0.7+i)*0.05)`）——所以液体是「活的」，但非常慢。
- **逐词亮起**：当前行的词**平均间隔 55ms** 依次亮起（`at = i*0.055`），每个词在 280ms 内从 alpha 0.62 升到 0.97，并从下方 10% 字高的位置浮上来（`y + (1-k)*size*0.10`）。**注意：这是固定 55ms/词，不是按音频音节**——所以长句会一字一字「刷」出来，节奏与歌不完全同步。
- **换句滚动**：`ai` 变了，整列 5 行就换内容——视觉上像字幕往上一行滚（因为没有位移插值，是硬切，靠 5 行的层级差异掩盖）。
- **呼吸**：`p` 影响光团半径（+10%）、湍流亮度（+0.06）、取景框（+0.22）、正文光晕（16+22p）。

### 7.3 数据通路

| 输入 | 来源 | 用途 |
|------|------|------|
| `lines[ai-2 .. ai+2]` | 歌词数组 | 5 行正文 |
| `pulse` | `pulseLevel()` | 光团半径、湍流亮度、取景框、光晕 |
| `time` | 播放时间 | 光团漂移、湍流动画、细环旋转、逐词计时 |
| 封面调色板 | **不使用** | 全部固定青色系 |

**逐词点亮公式**：

```
words = splitWords(text)          // 中文：整句当一个词；拉丁：按空格切
at[i] = i * 0.055                 // 第 i 个词的起始时间（秒，自本行开始）
elapsed = t - wordT0
k = clamp((elapsed - at[i]) / 0.28, 0, 1)
alpha = 0.62 + 0.35*k
yOffset = (1 - k) * size * 0.10    // 从下往上浮 10% 字高
```

### 7.4 渲染算法核心

#### 7.4.1 背景与光团

```
// 底
linearGradient(0,0 → W,H):
   0   #071c18
   0.55 #0a262a
   1   #051714

// 5 个光团（参数表：x, y, r, vx, vy, hue）
BLOBS = [
 { x:0.22, y:0.28, r:0.62, vx: 0.031, vy: 0.019, hue:0 },
 { x:0.74, y:0.36, r:0.58, vx:-0.024, vy: 0.026, hue:1 },
 { x:0.48, y:0.72, r:0.70, vx: 0.017, vy:-0.021, hue:0 },
 { x:0.86, y:0.78, r:0.52, vx:-0.030, vy:-0.014, hue:1 },
 { x:0.10, y:0.66, r:0.56, vx: 0.022, vy:-0.028, hue:2 },
]
COLORS = [ '46,168,176',  '58,132,190',  '96,206,190' ]
ALPHA  = [ 0.30 + 0.14p,  0.24 + 0.12p,  0.18 + 0.10p ]

for b in BLOBS:
  cx = (b.x + sin(t*b.vx*6 + i) * 0.09) * W
  cy = (b.y + cos(t*b.vy*5 + i*1.7) * 0.09) * H
  R  = max(W,H) * b.r * 0.62 * (1 + p*0.10 + sin(t*0.7 + i)*0.05)
  composite = 'lighter'
  radialGradient(cx,cy,0 → R):  0: rgba(COLORS[hue], ALPHA[hue])  → 1: transparent
  fillRect(0,0,W,H)
```

#### 7.4.2 湍流（34 条）

```
for depth = 0 .. 33:
  k = depth
  baseY = H * (0.02 + depth*0.96/33)
  for x from 0 to W step max(5, W/130):
     u = x / W
     y = baseY
       + sin(u*(3.1 + 4.4*depthN) + t*0.42 + k*0.31) * H*0.045
       + sin(u*(9.7 + 7.3*depthN) - t*0.29 + k*0.13) * H*0.021
       + sin(u*17.2 + t*0.17 + k) * H*0.008
     lineWidth = max(0.6, H*(0.0010 + 0.0012*depthN))
     alpha = (0.105 + 0.06p) * (1 - depthN*0.45)
```

> 每条带用 `moveTo/lineTo` 连成折线（步长 `max(5, W/130)` ≈ 14.8 px @1920）。

#### 7.4.3 取景框

```
pad = min(W,H) * 0.075
lineWidth = max(1, min(W,H)*0.0016)
strokeStyle = rgba(255,255,255, 0.34 + 0.22p)
strokeRect(pad, pad*0.9, W - pad*2, H - pad*1.8)

arm = min(W,H) * 0.045
四角 L 形：从 (cx + sx*arm, cy) 到 (cx, cy) 到 (cx, cy + sy*arm)
strokeStyle = rgba(255,255,255, 0.55 + 0.30p)
```

#### 7.4.4 正文

```
baseSize = clamp(min(W*0.058, H*0.135), 16, 88)
cy       = H*0.47
maxW     = (W - pad*2) * 0.9

for d in -2..2:
  idx = ai + d
  text = lines[idx]?.text.trim() ?? (d==0 ? currentLine() : '')
  if (!text) continue
  isCur = (d == 0)
  shrink = isCur ? 1 : 1 - 0.20*|d|
  size = baseSize * shrink
  if (measure(text) > maxW) size *= maxW / measure
  y = cy + d * baseSize * 1.42
  alpha = isCur ? 0.95 : max(0.16, 0.46 - 0.14*(|d|-1))
  shadowColor = rgba(120,232,224, 0.26 + 0.24p)
  shadowBlur  = isCur ? 16 + 22p : 8 + 10p

  if (isCur):
      words = splitWords(text)                 // 中文整句一词；拉丁按空格
      gap   = size * 0.30
      total = Σ measure(w) + gap*(n-1)
      cx0   = W/2 - total/2
      for i, it in words:
          k = clamp((elapsed - i*0.055)/0.28, 0, 1)
          fillStyle = rgba(255,255,255, 0.62 + 0.35k)
          fillText(it, cx0, y + (1-k)*size*0.10)
          cx0 += measure(it) + gap
  else:
      fillStyle = rgba(255,255,255, alpha)
      fillText(text, W/2, y)

// 右下细环
ringR = baseSize * 0.16
translate(W/2 + baseSize*1.1, cy + baseSize*1.05)
rotate(t * 0.55)
lineWidth = max(1, baseSize*0.02)
strokeStyle = rgba(150,236,228, 0.35 + 0.3p)
arc(0,0, ringR); stroke()
```

> 注意 `textAlign` 在循环里被改成 `left` 画逐词，然后恢复 `center`——这是作者注释里明确写过的坑（「用 center 会让每个词各自居中重叠」）。

### 7.5 可移植性评估（GDI+）

**必须还原的灵魂特征**：
1. **墨绿液体背景** + 5 团 `lighter` 光斑（这是「流影」的底色，不能换成蓝紫）。
2. **34 条正弦湍流带**（越靠下越亮越粗）。
3. **细线取景框 + 四角 L 标记**（辨识度极高的「摄影机取景」语言）。
4. 5 行竖向歌词 + 当前行逐词亮起 + 上下行缩小变淡。
5. 右下旋转细环。

**可简化 / 替代**：
- `lighter` 加法 → GDI+ **没有加法混合**。三种做法：
  - **A. 手写加法**（`LockBits` + `dst = min(255, dst + src*alpha)`）：质量最好，成本约 1–2 ms/帧（全屏 1 次）。5 个光团 + 34 条带可以合并到一张「液体层」位图里，只做 1 次加法合成。
  - **B. 预乘贴图 + `DrawImage` 多次**：用 `SourceOver` 近似加法，重叠处偏暗，需要把光团 alpha 调高补偿。
  - **C. 预烘焙整张背景**：5 个光团位置每帧变，不能缓存；但**漂移幅度只有 9%**，可以预烘焙 3 帧 × 循环插值 —— 不建议（会看出循环）。
  - **推荐 A**：GDI+ 手写加法在 1080p 全屏约 1.5 ms，完全可接受。
- 34 条湍流：每帧 34 条 × 130 段 = 4420 个点 → `DrawLines` 34 次（每次 130 点）≈ 0.5 ms。**注意不能用 `DrawLines` 逐段**（会 4420 次调用），要一次传整个 `PointF[]`。
- `shadowBlur` → 同上：文字先画到 1/4 位图，模糊后加法叠加。
- 字体：Georgia + SimSun（衬线）。

### 7.6 性能预算

| 项 | 原实现（Canvas2D） | GDI+ 目标 |
|----|--------------------|-----------|
| 光团 | 5 个全屏径向渐变 | 5 个预烘焙精灵（256×256）拉伸，或 5 次 RadialGradientBrush（缓存 brush 不行，位置在变） |
| 湍流 | 34 条折线（~4420 点） | 34 次 `DrawLines`（PointF[] 预分配复用） |
| 正文 | 5 行 + 当前行逐词（≤20 词） | 5 次 DrawString + ≤20 次 DrawString |
| 取景框 | 1 次 strokeRect + 4 次折线 | 1 次 DrawRectangle + 4 次 DrawLines |
| 每帧调用 | — | 5 + 34 + 25 + 5 ≈ 70 |
| 预算 | 60 fps | 60 fps 可行（加 1 次全屏加法 ≈ 2ms） |
| 建议 | — | 全屏加法合成 1 次；光团用精灵而不是 `RadialGradientBrush`（后者每次构造要建渐变对象，GC 压力大） |

---
## 8. 预设 wallpaper · 壁纸

### 8.1 预设身份

| 项 | 值 |
|----|----|
| id / UI 名 | `wallpaper` / **壁纸**（图标 🖼） |
| 实现 | **不是 canvas 可视化**。`app.js:1410-1418`：`viz.setPreset('off')` + `body.classList.add('mode-wallpaper')` |
| 显示层 | `<video class="wallpaper">` 全屏 + DOM 歌词（`.lyrics`）+ 贴纸层（`.sticker-layer`） |
| 壁纸视频 | 用户选择的本地视频（`/api/wallpaper` 或 blob URL），循环播放，静音 |
| 不透明度 | `.wallpaper.on { opacity: 0.66 }`，`transition: opacity 0.9s ease` |
| 滤镜 | `body.has-wallpaper .wallpaper { filter: saturate(1.05) brightness(0.92) }` |
| 层级 | `z-index: 0`（普通模式）/ `1`（`mode-wallpaper` 时）；`#viz / #folia / #dsh-viz` 全部 `display:none` |
| 覆盖范围 | `position: fixed; inset: 0; width/height 100%; object-fit: cover` |
| 音频反应 | **无**（仅歌词逐字进度） |

> **重要**：壁纸模式是「把 3D 全部关掉，只剩你的视频 + 歌词」。它不是粒子系统，也没有任何频谱可视化。原生版可以**完全不做渲染**，只要一个视频控件 + 歌词层。

### 8.2 视觉描述

**静态观感**：整个窗口就是**你选的那段视频**，以 `cover` 方式铺满（会裁切，不变形），饱和度 +5%、亮度 −8%（`saturate(1.05) brightness(0.92)`），整体不透明度 66%——所以视频是**偏暗的、退到后面的**，上面浮着歌词。这层压暗是刻意的：保证白字歌词在任何视频上都够对比。

歌词是**网页式滚动歌词**：屏幕下方（`.now .lyrics` 高 152 px，宽 `min(760px, 86vw)`），上下两端用 `mask-image` 做渐隐（18% / 78% 处开始透明），像被雾切掉两头。当前行比其他行大 12%、加粗、纯白；上下相邻行略小（`scale 0.975`）且清晰；更远的行缩到 0.945、模糊 0.45–1.1 px、透明度降到 0.34–0.6 —— **用「缩放 + 模糊 + 透明度」三件事做景深**。

当前行有**卡拉OK 逐字填充**：文字用 `background-image` 的线性渐变 + `background-clip: text`，渐变在 `--p*100%` 处从高亮色（`--ly-hi`，默认白）切到暗色（`--ly-fg` 的 50%）——所以是「左边已唱亮、右边未唱暗」的横向扫过。外面还有一圈 `drop-shadow(0 0 9px rgba(79,209,197,0.42))`（青色辉光）。

**动态行为**：
- **滚动**：行切换时 `.lyrics-inner` 整体 `translateY`，`transition: transform 0.5s cubic-bezier(0.22,0.75,0.2,1)`——有回弹感的缓动。
- **逐字进度**：`--p` 由 `LyricStage.update()` 每帧写（`p = clamp((t - cur.time)/span)`，取整到 0.01），驱动渐变位置。
- **壁纸本身**：视频自己播放，和音乐**不同步**（用户可能选了任意视频）。
- **贴纸**：可拖动/缩放/旋转的 emoji / 图片 / 文字，`drop-shadow(0 6px 18px rgba(0,0,0,.45))`。

### 8.3 可移植性评估（GDI+ / WinForms）

**这是最容易复刻的预设，因为几乎没有算法**。但 WinForms 做视频播放要选对控件：

| 方案 | 评价 |
|------|------|
| `Windows.Media.Playback.MediaPlayer` + `MediaPlayerElement`（WinUI） | 不适合纯 WinForms |
| **LibVLCSharp**（`VideoView` 控件） | **推荐**：支持任意格式、可循环、可静音、性能好 |
| `WPF MediaElement` 宿主（`ElementHost`） | 可行（原生版已有 WPF `MediaPlayer` 依赖） |
| `ffmpeg` 解码到 GDI+ 位图 | 最麻烦，但完全可控（能做滤镜/透明度混合） |

**GDI+ 图层顺序**：

```
1) 视频帧（LibVLC 的 VideoView 占满客户区）
2) 压暗层：半透明黑 or 在视频控件上叠一个 66% 不透明的黑色 Panel（因为 WinForms 控件不能直接改视频亮度）
   —— 若用 ffmpeg 解码，可以在像素层做 saturate/brightness（等价 CSS filter）
3) 歌词层：自绘 Panel（双缓冲），按 8.2 的规则画
4) 贴纸层：另一个透明 Panel
```

**歌词层 GDI+ 实现**：
- 行高 = `fontSize * 1.55 + 12`（padding 6+6）
- 非活动行：`g.ScaleTransform(0.945)` + 半透明 + **模糊**（GDI+ 无文字模糊 → 用「画两遍、第二遍偏移 1px、alpha 0.3」近似，或干脆去掉模糊，视觉差异很小）
- 活动行：字号 ×1.12、`FontStyle.Bold`、白色，逐字渐变 = **用 `LinearGradientBrush` 做 `FillString` 的刷子**（GDI+ 的 `DrawString(text, font, brush, ...)` 直接支持渐变刷！这一处比 Canvas 还简单）。
  - 但 Canvas 是「按字符进度横向扫」，GDI+ 的 `LinearGradientBrush` 也能做（`ColorBlend` 两段，位置 = `--p`）。**完全等价**。
- `drop-shadow` 辉光：无原生 → 用 `GraphicsPath.AddString` 得到轮廓，`Pen` 用 4-6px 半透明青色描边 2 次（外粗内细），再填充。成本可控（只有一行）。

**壁纸压暗**：
- 若用 LibVLC，视频渲染层通常不接受 GDI+ 合成 → 在视频上盖一个 `BackColor = 黑色, BackColor 不透明度 34%` 的 Panel（WinForms 的 `Opacity` 属性是整窗的，不能单独用）→ **需要分层窗口或自绘**。
- **更简单**：在视频上盖一个自绘 `Panel`，`OnPaint` 里 `g.FillRectangle(new SolidBrush(Color.FromArgb(86,0,0,0)), ClientRectangle)`。这会挡住视频吗？不会——WinForms 子控件背景透明需要 `SupportsTransparentBackColor` + 父控件绘制；视频控件是原生窗口（hwnd），**GDI+ 无法在其上绘制**。
- **结论**：壁纸压暗必须由**视频解码管线**完成（ffmpeg 滤镜 `eq=brightness=-0.08:saturation=1.05`），或用 **Direct2D/D3D 互操作**。这是原生版的一个真实工程约束，建议：**MVP 阶段不做压暗**（视频原样播放），歌词用深色描边保证可读性。

### 8.4 性能预算

| 项 | 原实现 | GDI+ / WinForms |
|----|--------|-----------------|
| 视频解码 | `<video>` 硬件解码 | LibVLC / ffmpeg（硬件加速） |
| 歌词重绘 | 浏览器合成 | 每帧 1 次自绘 Panel（10–20 行文字） |
| 音频反应 | 无 | 无 |
| 预算 | 无压力 | 无压力（瓶颈在视频解码，不在绘制） |

---

## 9. 启动动画 boot3d（非预设，但建议复刻）

### 9.1 身份

| 项 | 值 |
|----|----|
| 入口 | `app.js`：`playBoot3D(canvas, {duration: 2100})`（设置项 `boot: '3d'`） |
| 实现 | `boot3d.js`，10.8 KB，纯 Canvas2D |
| 时长 | **2100 ms** |
| 构成 | 1 个发光立方体 + 3 个光环 + 30 个漂浮光点 + 歌名标题（带光扫） |
| 画布 | 全屏，`requestAnimationFrame` |

### 9.2 视觉描述

**观感**：黑底上一个**半透明的发光立方体**在空中缓慢自转（`spin = t*2π*0.55`，约 0.55 圈/秒），俯仰角 0.32 rad 并轻微摆动（`0.32 + sin(t*1.6)*0.06`）。立方体不是实体，六个面是**半透明的彩色玻璃**（前 150,214,255 / 后 96,150,220 / 右 188,168,255 / 左 78,116,190 / 上 222,240,255 / 下 66,96,160），每个面用线性渐变从「亮」到「暗」，alpha 只有 0.02–0.26——**像一块薄玻璃/全息投影**。六个面按中心 z 排序绘制，棱边用发光白线描（`shadowBlur 12`，`lineWidth 1.3`）。

立方体外面套 **3 个倾斜的光环**：内环青（r=1.02, tilt 0.42, 转速 0.9）、中环紫（r=1.28, tilt −0.62, 转速 −0.62）、外环蓝（r=1.55, tilt 0.9, 转速 0.42），每个环 96 段，**后半圈先画、alpha ×0.55，前半圈后画**——这样环会「穿过」立方体，有真实的 3D 遮挡感。

周围 30 个光点从下往上升（`y = (y0 + t*speed) % 1.2 - 0.6`），越靠中间越亮（`(1-|y|/0.6)*0.34`）。

**节奏**：
- `t ∈ [0, 0.18]`：立方体 `easeOutBack` 弹入（`scale = pop`），背景辉光从 0 升到 `0.16+0.14`。
- `t ∈ [0.16, 0.46]`：标题「MVPlayer」在立方体下方淡入并从下浮 14px 就位。
- `t ∈ [0.34, 0.70]`：一道白色高光从标题左侧扫到右侧（`lightX = W*0.5 + (sweep*1.2-0.6)*W*0.5`），扫过字时提亮。
- `t ∈ [0.82, 1]`：整体 `easeOutCubic` 淡出，同时立方体放大 1.55 倍（`scale = pop*(1+outro*0.55)`）——「镜头穿过它」的感觉。

### 9.3 渲染算法核心

```
t = elapsed / duration
intro = t/0.18;  outro = (t-0.82)/0.18
pop   = easeOutBack(intro)                 // 回弹
fade  = 1 - easeOutCubic(outro)
scale = pop * (1 + outro*0.55)
spin  = t*2π*0.55
tilt  = 0.32 + sin(t*1.6)*0.06

// 背景辉光
radialGradient(W/2, H*0.46, 0 → max(W,H)*0.62):
   0   rgba(120,180,255, (0.16 + sin(t*π)*0.14) * fade)
   0.45 rgba(70,110,190, a*0.4)
   1   transparent

// 立方体（投影 f=3.2）
S = 0.62                                   // 半边长（以高度为单位）
for face in 6 个面（按中心 z 排序）:
   k = (H*scale) / max(0.001, p[2] + 3.2)
   screen = (W/2 + p[0]*k, H*0.46 + p[1]*k)
   每面 4 个顶点 → 线性渐变填充
   a1 = 0.06*fade + lit*0.20*fade
   a2 = 0.02*fade + lit*0.09*fade
   描边：shadowColor rgba(150,200,255,0.9*fade), shadowBlur 12,
         strokeStyle rgba(216,238,255,0.9*fade), lineWidth 1.3

// 3 个光环（每环 96 段，后半圈先画）
RINGS = [
  { r:1.02, tilt: 0.42, spin: 0.90, color:[120,200,255], width:2.2, alpha:0.50 },
  { r:1.28, tilt:-0.62, spin:-0.62, color:[176,150,255], width:1.5, alpha:0.38 },
  { r:1.55, tilt: 0.90, spin: 0.42, color:[ 90,140,210], width:1.1, alpha:0.22 },
]
// 每段角度 θ：p = (cos θ, sin θ*sin(tilt), sin θ*cos(tilt)) 旋转 → 投影
// 后半圈（sin 部分 <0）先画，alpha*0.55

// 30 个光点
y = ((y0 + t*sp) % 1.2) - 0.6
alpha = (1 - |y|/0.6) * 0.34 * fade
rgba(186,220,255, alpha)

// 标题
nameA = clamp((t-0.16)/0.3) * fade
lift  = (1 - easeOutCubic(nameA)) * 14
size  = clamp(H*0.062, 20, 52)
逐字绘制，letterSpacing = size*0.1
基线  = H*0.46 + S*H*0.62*scale + size*1.05 + lift
色    = rgba(232,240,252, nameA)
光扫：lightX 距字心 < size*1.6 时提亮
```

### 9.4 可移植性评估（GDI+）

**完全可在 GDI+ 复刻**（这本就是 Canvas2D 实现）：
- 6 个面 → `FillPolygon` + `LinearGradientBrush`（每面一个，构造 6 次/帧，可接受）。
- 发光棱边 → `Pen` + 多层描边（无 `shadowBlur`）：用 3 层逐渐变粗、alpha 递减的 Pen 模拟。
- 光环 → 96 段 `DrawLine`/`DrawCurve`，每环 2 次（后半圈 + 前半圈）。
- 光点 → `FillEllipse` 30 次。
- 标题光扫 → `LinearGradientBrush` 的 `ColorBlend` 动态改位置（或画一层白色半透明矩形 + 用 `Region` 裁到字形轮廓）。
- 背景辉光 → `PathGradientBrush`（GDI+ 原生支持径向渐变）。

**总绘制调用**：~6 面 + 6 描边 + 6 光环 + 30 点 + 20 字 ≈ 70 次/帧，60fps 无压力（<2ms）。

**建议**：这个动画值得 1:1 复刻——它是「产品第一印象」，而且成本极低。

---
## 附录 A. 共用算法与工具

### A.1 hash1 / hash32

```js
hash1(n)  = frac(sin(n*127.1 + 311.7) * 43758.5453)     // 0..1，浮点哈希
hash32(s) = FNV-1a 32bit(string) / 4294967295           // 确定性字符串哈希
```

C# 复刻：

```csharp
static float Hash1(float n) {
    double s = Math.Sin(n * 127.1 + 311.7) * 43758.5453;
    return (float)(s - Math.Floor(s));
}
static uint Hash32(string s) {
    uint h = 2166136261;
    foreach (char c in s) { h ^= (byte)c; h = unchecked(h * 16777619); }
    return h;
}
```

> `hash32` 用于**排版洗牌**（同一首歌必须每次一致），`hash1` 用于**视觉随机**（点云/楼群/水珠）。两者不能混用。

### A.2 噪声

原实现用 GLSL 的 `snoise`（3D simplex noise）。GDI+ 版**不需要**同样的噪声：

| 用途 | 推荐替代 |
|------|----------|
| 封面起伏（cover） | 4 层正弦叠加：`n = 0.5*sin(a*x+b*y+c*t) + 0.3*sin(...) + 0.2*sin(...)`，或 value noise 查表 + 双线性 |
| 地形起伏（bars） | **预计算**：`mtn/mtn2/gate/falloff/island/core` 只在排版时算一次，存 float 数组 |
| 湍流（liquid） | 已是正弦叠加，直接用 |

**value noise 查表**（推荐）：

```csharp
// 256×256 随机格（固定种子），双线性插值 + 2 层 fbm
float Noise2(float x, float y, float t) {
    int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
    float xf = x - xi, yf = y - yi;
    float u = xf*xf*(3-2*xf), v = yf*yf*(3-2*yf);
    float a = Grid[Hash(xi,yi)],   b = Grid[Hash(xi+1,yi)];
    float c = Grid[Hash(xi,yi+1)], d = Grid[Hash(xi+1,yi+1)];
    return Lerp(Lerp(a,b,u), Lerp(c,d,u), v);
}
```

### A.3 盒式模糊（GDI+ 手写）

```csharp
// 对 32bppPArgb 位图做一次水平（或垂直）盒式模糊，半径 r
// 用「滑动窗口求和」O(N)，不是 O(N*r)
static void BoxBlurH(Bitmap bmp, int r) {
    var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
    // for each row: sum = 窗口内 alpha/颜色之和；输出 = sum / (2r+1)
    // 边界用 clamp
}
```

> 原实现所有模糊都是「两次 box blur（先横后竖）」——因为高斯模糊 ≈ 3 次盒式，2 次半径 4 的盒式在视觉上足够。**成本**：1/4 尺寸位图上 2 次盒式 ≈ 0.3 ms @1080p。

### A.4 加法混合（`lighter`）的 GDI+ 实现

GDI+ **没有**加法混合，必须手写：

```csharp
// dst = min(255, dst + src*alpha)  —— 对 RGB 各自计算，alpha 保持 255
static unsafe void AddBlend(Bitmap dst, Bitmap src, float globalAlpha) {
    var d = dst.LockBits(...); var s = src.LockBits(...);
    byte* pd = (byte*)d.Scan0; byte* ps = (byte*)s.Scan0;
    for (int y = 0; y < h; y++) {
      uint* rd = (uint*)(pd + y*d.Stride);
      uint* rs = (uint*)(ps + y*s.Stride);
      for (int x = 0; x < w; x++) {
        uint c = rs[x];
        int sa = (int)((c >> 24) * globalAlpha);
        if (sa == 0) continue;
        int r = (int)((c >> 16) & 255) * sa / 255;
        int g = (int)((c >>  8) & 255) * sa / 255;
        int b = (int)( c        & 255) * sa / 255;
        uint o = rd[x];
        int dr = Math.Min(255, (int)((o>>16)&255) + r);
        int dg = Math.Min(255, (int)((o>> 8)&255) + g);
        int db = Math.Min(255, (int)( o     &255) + b);
        rd[x] = 0xFF000000u | ((uint)dr<<16) | ((uint)dg<<8) | (uint)db;
      }
    }
}
```

**用在哪**：cover 的伪 bloom、folia 光斑、雾笺聚光灯、流影光团、镜台 bloom、boot3d 光环。**统一一个加法器**。

### A.5 音频特征（原生版必须补）

Electron 版：`AnalyserNode(fftSize=2048, smoothing=0.76)` → `getByteFrequencyData`（0..255 的 dB 映射，浏览器内部 `20*log10` 后归一化）。
原生版（`AudioEngine` 目前**没有** FFT）：

```
1) WASAPI loopback（WASAPI 环回）捕获播放的 PCM（48 kHz / 立体声 / float32）
   —— 或直接从解码器分叉一份 PCM（更稳，避免环回设备切换问题）
2) 每 1024 或 2048 采样做一次 FFT（Hann 窗）
3) 幅度 → dB → 归一化到 0..255，模拟浏览器的 getByteFrequencyData：
     mag   = sqrt(re² + im²) / N
     db    = 20*log10(mag + 1e-8)
     byte  = clamp((db - dp) / (dn - dp) * 255, 0, 255)
   其中 dp = -90 dB（静音）、dn = -10 dB（满幅）——近似浏览器的 minDecibels=-100/maxDecibels=-30，需按实际调
4) smoothing：out = out*0.76 + new*0.24（对应 AnalyserNode 的 0.76）
5) 8 段按 0.3 节的频率区间取 sqrt(mean(v²))，再走 peaks/norm/exp 公式
```

**验收标准**：放一首鼓点明显的歌，`bands[0]`（38–74 Hz）应该在每下底鼓出现一次尖峰，`onset` 能稳定检出（>0.10），`kick` 在 0.6–1.4 之间跳。

### A.6 帧率控制

```csharp
// 原实现：1000/max(24,maxFps) - 1 的 rAF 节流
// C#：用 Stopwatch + Application.Idle / 定时器，每帧 dt = min(0.05, 实际间隔)
// UI 线程不要做重活：渲染到 Bitmap 后一次 Blit 到窗口（双缓冲）
```

---

## 附录 B. viz.js 旧实现（7 预设，已废弃）

`viz.js`（27407 B，`Visualizer` 类）**未被任何文件 import**，是 glviz2 之前的 Canvas2D 实现。它的 7 个预设 id 与名字：

| id | 名字 | hint |
|----|------|------|
| `disc` | 唱片 | 悬浮唱片 + 立体频谱环 |
| `cover` | 封面粒子 | 封面炸成 3D 粒子云 |
| `bars` | 音域回响 | 环绕一圈的立体均衡器 · 音域回响 |
| `tunnel` | 隧道 | 穿越粒子隧道 |
| `nebula` | 星河 | 深邃星云与近景光尘 |
| `orb` | 星球 | 音乐驱动的星球与光环 |
| `void` | 虚空 | 只留一团会呼吸的光 |

已知差异（与现行 glviz2 对比）：

- `viz.js` 的音频特征在 `viz.js:257-288`：`freq → bass/mid/treble → energy`，`beat *= 0.9`（按帧衰减，不是按 dt → 帧率相关，这是它的缺陷）。
- 现在是 **WebGL2 引擎（glviz2）+ 8 个预设**；旧版的 `disc/tunnel/nebula/orb/void` 已从 UI 移除，`cover/bars` 被 glviz2 重写（本规格第 1/2 章就是新版）。
- **本规格不覆盖旧版的 5 个已删预设**。如果产品想恢复「隧道/星河/星球/虚空」，需要另行精读 `viz.js`（27407 B，其中 `_drawVoid` 等大约各 100–200 行），本文档不臆测其参数。

> 保留这一节是为了：① 说明「封面粒子」这个名字来自旧版（用户可能仍这么叫）；② 避免复刻者以为漏了 5 个预设。

---

## 附录 C. 必须还原 vs 可简化（总表）

### C.1 灵魂特征（缺了就不像）

| 预设 | 灵魂特征 |
|------|----------|
| cover | ① 点阵拼出封面且深色抬亮 ② 低频大起伏 + 涟漪 ③ 点核 + 大光晕两层观感 ④ 背景调色板辉光 |
| bars | ① 规则方块阵列 + 缝 + 透视 ② 中央岛状隆起 + 橙色尖刺 ③ 紫→橙高度配色 + 侧暗顶亮 ④ 紫色雾吞掉边缘 |
| lyrics | ① 多栏文章版式 + 伪随机行序 ② 镜头贴字（2.24×） ③ 逐字弹跳 + 单字光晕 ④ 拉升→俯冲过场 ⑤ 片尾拉远总览 |
| nebbia | ① 雾里擦出字（清晰层 × mask） ② 逐字 4 条横带交替扫开 ③ 街景四层（楼/窗/街灯/霓虹） ④ 车晃视差 ⑤ 冷蓝色温 |
| diorama | ① 牌匾隧道 + 透视 + 雾 ② 当前/上/下块亮度层次 ③ 相机永远在飘 ④ 地面透视网格 ⑤ bloom 溢光 |
| flash | ① 空心描边衬线字（粗主色 + 细白） ② 每句轮换 4 色 × 4 框 ③ 整屏主色染色 ④ 节拍鼓包 |
| liquid | ① 墨绿底 + 5 团加法光斑 ② 34 条正弦湍流 ③ 取景框 + 四角标记 ④ 5 行歌词逐词亮起 |
| wallpaper | ① 视频铺满 + 压暗 ② 卡拉OK 逐字渐变 ③ 上下渐隐 + 景深（缩放/模糊/透明度） |
| boot3d | ① 玻璃立方体 + 3 环遮挡 ② easeOutBack 弹入 ③ 标题光扫 |

### C.2 可简化（省 80% 成本、掉 5% 观感）

| 项 | 简化方案 |
|----|----------|
| 真 3D 透视（cover） | 平面正对镜头，`s = f/(dist-z)` 一维缩放 |
| 封面浮雕 | 用 `depth` 通道预计算到点表，运行时只乘 |
| snoise | value noise 查表 / 正弦叠加 |
| bars 立方体 | 只画顶面 + 近处 1–2 个侧面 |
| bars 深度缓冲 | 规则网格对角线遍历（无排序） |
| 真实 bloom | 降采样 + 2 次盒式 + 加法叠加（比逐点第二遍便宜 10×） |
| 文字 shadowBlur | 预烘焙「发光字」1/4 位图 + 模糊 + 加法 |
| 雾笺水珠折射 | 精灵内嵌一小块模糊街景（预生成） |
| 镜台图集 | 每块一张小 Bitmap 缓存（8 张够了） |
| dof | 上下缘渐变遮罩混合一张模糊图 |
| 加法混合 | 统一手写 `AddBlend`（A.4） |
| 雪花/雨丝 | 预生成纹理平铺 + 偏移 |

**不能简化掉的**：① 调色板提取（封面主色决定整个 UI 气质）；② 逐字时间（CJK 权重 2.1，否则中英混排节奏错）；③ 8 段频率映射（换成整条频谱就没有「分段呼吸」）；④ `pulse` 的平滑（`*0.35`）与 `beat` 衰减（`exp(-dt*6.5)`）——去掉会变成抽风。

---

## 附录 D. GDI+ 工程总纲

### D.1 建议的类结构

```
src/Visual/
  VizHost.cs            渲染循环 / 双缓冲 / 60 或 30 fps / dt 钳制
  SpectrumTap.cs        WASAPI 环回 + FFT + 8 段 + pulse（替掉 Program.cs 的伪脉冲）
  VizData.cs            struct：bands[8], rms, energy, beat, kick, pulse, onset, peaks[8]
  PaletteExtractor.cs   封面 → primary/secondary（0.5 节算法）
  AddBlend.cs           手写加法混合（A.4）
  Noise.cs              value noise / hash1 / hash32
  Bitmaps.cs            各种预烘焙精灵（点、光团、水珠、噪声）
  Presets/
    CoverField.cs       cover：7921 点 + 位移 + 伪 bloom
    TerrainBars.cs      bars：48² 格 + 透视 + 对角线遍历
    FoliaStage.cs       lyrics：排版 + 相机 + 逐字
    NebbiaScene.cs      nebbia：雾/清晰/mask/水珠
    DioramaScene.cs     diorama：仿射牌匾 + 点云 + bloom
    FlashCard.cs        flash：空心描边字 + 4 色 4 框
    LiquidScene.cs      liquid：5 光团 + 34 带 + 取景框
    WallpaperMode.cs    wallpaper：视频 + DOM 等价歌词
    Boot3D.cs           boot3d：70 次绘制调用
```

### D.2 渲染主循环

```csharp
void Tick() {
    double now = sw.Elapsed.TotalSeconds;
    float dt = (float)Math.Min(0.05, now - last); last = now;
    tap.Update(dt);                              // FFT → bands/pulse/beat
    using (var g = Graphics.FromImage(back)) {
        g.Clear(Color.Black);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        preset.Draw(g, data, dt);
    }
    using (var g = Graphics.FromHwnd(Handle)) {
        g.DrawImageUnscaled(back, 0, 0);         // 一次 Blit
    }
}
```

**要点**：
- 所有 `Brush` / `Pen` / `Font` / 预烘焙 `Bitmap` 都**缓存到字段**，`using` 只包一次性的。
- `back` 位图 = `32bppPArgb`（预乘 alpha，GDI+ 最快）。
- 需要加法混合的预设：先画不透明层到 `back`，再 `AddBlend(back, glowLayer, alpha)`，最后 Blit。

### D.3 性能预算总表（1080p / 60fps 目标）

| 预设 | 原实现每帧元素 | GDI+ 绘制调用 | 预估耗时 | 60fps | 建议上限 |
|------|----------------|---------------|----------|-------|----------|
| cover | 7921 点 × 2 遍 | 7921 DrawImage（或混合器 7921×16px） | 精灵 8–12 ms / 混合器 1.2 ms | 混合器可 | 89²，混合器 |
| bars | 4096 立方体 × 36 顶点 | 2304–3100 FillPolygon | 8–14 ms | ✗（30fps） | 48²（低配 32²） |
| lyrics | 3–8 块，≤48 次文本 | ~48 DrawString + 2 光斑 | 4–6 ms | ✓ | 当前行 ≤64 字 |
| nebbia | 5 RT + 6 全屏 pass | 1 合成 + 259 水珠 + 40 线 | 5 ms | ✓ | mask 包围盒裁剪 |
| diorama | 8 块 + 520 点 + 2 尺寸后处理 | 8 + 520 + 20 + 6 | 3–4 ms | ✓ | 点云 300 |
| flash | 4 路径 + 4 文本 | 5 DrawImage（缓存） | 1 ms（未重绘） | ✓ | 缓存重绘 |
| liquid | 5 光团 + 34 带 + 25 文本 | 70 | 2 ms + 1 全屏加法 | ✓ | — |
| wallpaper | 视频 + DOM 歌词 | 1 视频 + ~20 文本 | 解码主导 | ✓ | — |
| boot3d | 70 元素 | ~70 | <2 ms | ✓ | — |

**总原则**：GDI+ 在 1080p 下 `DrawImage`（小精灵）约 **60–100 万/秒**，`FillPolygon`（4 点）约 **20–40 万/秒**，`DrawString` 约 **3–8 万/秒**。超过这些量级就要换手写混合或降元素数。

### D.4 推荐实现顺序

1. **VizHost + SpectrumTap**（没有真频谱，后面全是假的）→ 用 8 段柱状图验证。
2. **lyrics 运镜**（纯 2D 文本 + 相机，最容易出效果，且是产品主视觉）。
3. **flash / liquid**（2D，无 3D，1–2 天各一个）。
4. **cover**（点阵 + 位移，GDI+ 混合器是共用基建）。
5. **diorama**（仿射 + 深度排序，验证 3D 管线）。
6. **bars**（网格透视，最难但最不像 GDI+ 该做的事，放后面）。
7. **nebbia**（mask 合成，验证手写像素级合成）。
8. **wallpaper / boot3d**（装饰件）。

### D.5 已知风险

| 风险 | 影响 | 对策 |
|------|------|------|
| WASAPI 环回独占/设备切换 | 没声音就没可视化 | 优先从解码器分叉 PCM；环回作 fallback；无频谱时用 `pulse` 兜底（原版不播放时也是 `pulseSmooth*0.6`） |
| GDI+ 无加法混合 | 发光全废 | 统一 `AddBlend`（A.4），只在必要时做全屏一次 |
| `DrawString` 太慢 | 歌词掉帧 | 非当前行整行绘制；当前行逐字；字体/字串缓存 |
| 视频叠字（wallpaper） | 无法在视频上绘制 | 用分层窗口 / 或不做视频压暗（见 8.3） |
| 中文衬线字体 | flash/liquid 的「衬线」变黑体 | 显式指定 `SimSun`（宋体）/ `Microsoft YaHei` 兜底；或用 `Georgia` + 中文 `SimSun` 混排 |
| 100% 缩放 vs 高 DPI | 布局错位 | 所有尺寸以「逻辑像素」算，绘制前 `g.ScaleTransform(dpi/96)` |

---

## 附录 E. 快速索引：源码 → 规格

| 源码位置 | 内容 | 本文档章节 |
|----------|------|-----------|
| `app.js:529-539` | 预设注册表（权威清单） | 0.1 |
| `app.js:3222-3266` | 设置映射（sens/density/pointSize 等） | 0.3 / 0.6 |
| `app.js:814-829` | `pulseLevel()` | 0.4 |
| `app.js:433-479` | AnalyserNode / EQ 链 | 0.2 |
| `glviz2.js:43-83` | `extractPalette` | 0.5 |
| `glviz2.js:576-627` | 8 段频谱 + peaks + beat/kick | 0.3 |
| `glviz2.js:678-759` | `setCover`（贴图预处理） | 1.4.1 |
| `glviz2.js:159-245` | `VS_COVER` / `FS_COVER` | 1.4.2 / 1.4.3 |
| `glviz2.js:247-353` | `VS_TERRAIN` / `FS_TERRAIN` | 2.4 |
| `glviz2.js:955-1006` | `_renderCover` | 1.4.3 |
| `folia.js:51-84` | `buildChars`（逐字时间） | 3.3 |
| `folia.js:285-388` | `_layoutInner`（排版） | 3.4.1 |
| `folia.js:491-515` | `targetFor`（镜头目标） | 3.4.3 |
| `folia.js:540-717` | `updateCamera`（弹簧/飞行/桥接） | 3.4.4 |
| `folia.js:945-1182` | `_drawInner` / `drawBloom` / `drawBlock` | 3.4.5 |
| `folia-modes.js:156-347` | `DioramaMode`（2D 回退） | 5.4 |
| `folia-modes.js:353-672` | `NebbiaMode`（2D 回退） | 4.4.5 |
| `folia-modes.js:681-901` | `FlashMode` | 6.4 |
| `folia-modes.js:907-1123` | `LiquidMode` | 7.4 |
| `folia-gl.js:265-382` | 镜台 GL 着色器 | 5.4 |
| `folia-gl.js:691-1033` | 雾笺 GL | 4.4 |
| `lyrics.js:5-37` | `parseLrc` | 3.3 |
| `boot3d.js` | 启动动画 | 9.3 |
| `style.css:32-44` | 壁纸层 | 8.1 |
| `style.css:692-808` | DOM 歌词 | 8.2 |

---

*本文档基于 `D:\MVPlayer\app\public\js\` 的源码静态分析（版本 `?v=202611132230`）。所有数值均来自源码常量，未做主观估值；标注「近似 / 建议」的项是 GDI+ 移植方案，非原实现。*
