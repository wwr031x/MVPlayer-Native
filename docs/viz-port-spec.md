# 可视化引擎 C# 移植规格书（README for port）

> 依据源码：`%USERPROFILE%\Downloads\deepseek\mineradio-lite\public\js\`（只读，本次未修改任何文件）
> 目标读者：没见过原源码、要照着这份文档写出等价 C# 实现的人。
> 全文中文，代码标识符保持原样。**每一个数字、每一个系数都能在源码里定位**，行号即证据。

## 0. 先读这一节：三个必须如实记录的事实

这三点与「印象中的设定」不符，但以代码为准，移植前必须知道，否则整个工作量估计会错。

### 0.1 `glviz2.js` 不是 2D canvas 引擎，是**纯 WebGL2 + GLSL 着色器**

`glviz2.js` 第一条注释就写着（`glviz2.js:1-5`）：

```
/* MVPlayer 视觉引擎 v2 —— 按《MineRadio 封面模式 / 音域回响模式 构建规格》实现
 * 纯 WebGL2，无第三方依赖。
 * 模式 A 封面：XY 平面粒子丝绸（Z 轴五分量起伏 + 鼓点涟漪 + 双层点的伪 bloom）
 * 模式 B 音域回响：XZ 平面实例化立方体地形（八频段抬升 + 环形冲击波）
 */
```

文件内只有 3 处非 WebGL 的 2D 用途，都是 CPU 侧预处理、不是绘制模式：

| 位置 | 用途 |
|---|---|
| `glviz2.js:48` `c.getContext('2d')` | `extractPalette()` 把封面缩到 24×24 取平均色 |
| `glviz2.js:424` | `canvas.getContext('webgl2', {antialias:false, alpha:true, premultipliedAlpha:false})`，唯一的渲染上下文 |
| `glviz2.js:685` | `setCover()` 把封面画到 256×256 离屏 canvas 上做 Sobel/盒式模糊，生成两张纹理 |

也就是说 `cover` 和 `bars` 两个模式的**全部可视效果都在 GLSL 里**（顶点着色器算位移、片元着色器算颜色），C# 侧不存在「照着 Context2D 调用翻译」的路径，只能按本文档给出的**逐顶点/逐像素数学式**重写。见 §3、§4、§9 的「与 GDI+ 的差异点」。

### 0.2 `folia-modes.js` 只有 **4 个**模式，不是 5 个

`folia-modes.js:1127-1132` 的注册表就是全部：

```js
const REGISTRY = {
  diorama: DioramaMode,
  nebbia: NebbiaMode,
  flash: FlashMode,
  liquid: LiquidMode,
};
```

`folia-modes.js:1146` 的标签表同样只有 4 项：
`{ diorama: '镜台', nebbia: '雾笺', flash: '霓虹字卡', liquid: '流影' }`

`folia.js:119` 的注释里还提到 `hanabi`（花火）、`machi`（町景），`folia.js:751` 也写「花火/镜台/町景/雾笺」——**这两个模式源码未实现**：`REGISTRY` 无键，`createFoliaMode()` 对未知名字直接 `return null`（`folia-modes.js:1136`）。文档不编造它们。

用户可见的入口是 `app.js:531-539` 的 `PRESETS`，与 4 个模式一一对应：

| preset id | 名称 | 实际渲染实现 |
|---|---|---|
| `cover` | 封面 | `glviz2.js` WebGL2 |
| `bars` | 音域回响 | `glviz2.js` WebGL2 |
| `lyrics` | 歌词运镜 | `folia.js` 自身（`article` 模式，不是 4 个招牌模式） |
| `lyrics-nebbia` | 雾笺 | `folia-modes.js` Canvas2D |
| `lyrics-diorama` | 镜台 | **优先** `folia-gl.js` WebGL2，失败/不可用回退 `folia-modes.js` Canvas2D |
| `lyrics-flash` | 霓虹字卡 | `folia-modes.js` Canvas2D |
| `lyrics-liquid` | 流影 | `folia-modes.js` Canvas2D |
| `wallpaper` | 壁纸 | 与本引擎无关 |

### 0.3 四个歌词模式的调用约定（所有模式共用同一接口）

接口由 `folia-modes.js:8-9` 注释定义，由 `folia.js` 驱动：

```
setPalette(a,b) / resize(w,h,dpr) / setLines(lines) / setTime(t) / setPulse(v) / draw(ctx,W,H,dt)
```

驱动链（必须照这个顺序实现，否则时间/节拍会不同步）：

1. `folia.js:125 setMode(name)`：`name !== 'article'` 时先试 `createGLMode(next,...)`（`folia.js:143`），拿到 null 再 `createFoliaMode(next, this)`；拿到实现后立刻注入 `setPalette / resize / setLines / setTime / setPlaying`（`folia.js:151-155`）。
2. `folia.js:720 frame(now)`：`dt = clamp((now-lastTs)/1000, 0.008, 0.05)`（**folia 自己的 dt 与模式无关**，见下条）；每帧 `this.getTime()` 取值 → `this.time`，`this.getPulse()` → `setPulse`（`folia.js:740-750`）。
3. `folia.js:752-755`：`modeImpl.setTime(this.time)` 后调 `this.draw()`。
4. `folia.js:945-948 _drawInner()`：`ctx.setTransform(dpr,0,0,dpr,0,0)`（**ctx 已被 dpr 缩放，模式收到的是 CSS 像素坐标**），`clearRect`；`folia.js:952-954` 先用 `#070910` 实色铺底。
5. `folia.js:960` `ctx.globalAlpha = this._fadeIn`（切歌淡入，每帧 `+0.34`，见 `folia.js:959`）。
6. `folia.js:963` 调 **`this.modeImpl.draw(ctx, W, H, 1/60)`** —— 注意第三个参数是**写死的 `1/60`**，不是真实 dt。所以模式内部的阻尼/寿命/加速度都以「恒定 60fps」为前提，移植时若用真实 dt，缓动速度会随帧率变；建议 C# 也固定 `dt = 1.0/60`。
7. `folia.js:993-1002`：无歌词时若 `modeImpl.selfEmpty` 为真（`flash`、`liquid` 有该 getter）则不再补歌名作者；否则由 folia 画空状态。

模式基类 `ModeBase`（`folia-modes.js:57-150`）提供、移植时必须照搬的公共逻辑：

- 默认调色板 `this.accent='#7fd8ff'`、`this.secondary='#8b7cf6'`（`folia-modes.js:67-68`），`setPalette` 只覆盖非空值（`72-75`）。
- `setLines`：把每行规范成 `{index, text, time, duration}`，`duration = max(0.4, Number(l.dur) || 3.2)`，并过滤掉 `text` 为空的行（`folia-modes.js:84-96`）。
- `buildSections()`（`111-126`）：句间隙 `> 1.2s` 或相邻行 `time` 差 `> 9s` 就切新段。
- `activeLineIndex()`（`128-137`）：返回**第一个** `t < l.time + l.duration` 的行；若都在过去，返回最后一句的下标。
- `activeSectionIndex()`（`139-147`）：通过行对象反查所属段。
- 工具函数（全部要照抄）：`clamp`（`13`）、`lerp`（`14`）、`easeOutCubic`（`15`）、`easeSeptic`（`16`）、`launch(p)= p<=0?0 : p>=1?1+2*(p-1) : p*p*p*(2-p)`（`18`）、`smoothstep`（`19-22`）、`hash1(n)=fract(sin(n*127.1+311.7)*43758.5453)`（`24-27`）、`hash32` FNV-1a（`28-35`）、`hexToRgb`（`36-41`）、`rgba`（`42-45`）、`mixHex`（`46-51`）、字体栈 `FONT_STACK='"PingFang SC", "Microsoft YaHei", "Segoe UI", system-ui, sans-serif'`（`53`）。

---

## 1. cover / 封面

### 入口

- 主类：`glviz2.js:355 export class GLVisualizer`
- 构造：`glviz2.js:356-397`（初始化 `preset='cover'`、`density=88`、`maxFps=30`、`cam={yaw:0,pitch:0.16,dist:7.4,...}`）
- 每帧循环：`glviz2.js:849 _loop(now)`
- 渲染分派：`glviz2.js:910 _render()` → `glviz2.js:955 _renderCover(proj, view, b, eye)`
- 顶点着色器：`glviz2.js:159-227 const VS_COVER`
- 片元着色器：`glviz2.js:229-245 const FS_COVER`
- 顶点数据：`glviz2.js:471 _buildCover(grid)`；纹理生成：`glviz2.js:678 setCover(img)`

### 每一帧的完整算法

**A. CPU 侧（每帧，按顺序）**

1. 帧节流：`if (now - _lastPaint < 1000/max(24, maxFps||60) - 1) return;`（`glviz2.js:853`）。默认 `maxFps=30`（`glviz2.js:384`；`app.js:3227 fpsMap={30:30,45:45,60:60}`）。
2. `dt = min(0.05, (now - _lastPaint)/1000)`；`time += dt`（`glviz2.js:854-856`）。
3. `_updateAudio(dt)`（见 §9.2）。
4. 涟漪生成：`if (playing && preset==='cover' && onset > 0.12) _spawnRippleBass()`（`glviz2.js:860`）。
5. 涟漪老化：`r.age += dt`，`filter(age < 2.0)`（`glviz2.js:866-867`）。
6. 相机：`cam.yaw/pitch/zoom` 用指数平滑追 `tYaw/tPitch/tZoom`：`k = min(1, 1-exp(-dt/0.30))`（yaw/pitch），`1-exp(-dt/0.24)`（zoom）（`glviz2.js:880-882`）。自转：`if (!drag.active && autoSpin && preset!=='bars') tYaw += dt*0.32`（`873`）。
7. 清屏：`clearColor(0.02, 0.03, 0.05, 1)`（`glviz2.js:929`）。
8. 投影：`perspective(50°, w/h, near=0.1, far=400)`（`glviz2.js:934`）。
9. 眼睛：cover 模式 `eye=[0,0,d]`，`d = 7.4 * zoom * (1 - punchT*0.2)`，`center=[0,0,0]`（`glviz2.js:887-896`）；`lookAt(..., up=[0,1,0])`（`936`）。
10. 背景：画一个全屏三角形（`VS_QUAD`，顶点 `[-1,-1, 3,-1, -1,3]`，`glviz2.js:462`），`gl_Position.z = 0.999`（`137`），uniform 见下；`DEPTH_TEST` 关闭（`938`）。
11. 封面粒子：`_renderCover()`，**同一个点阵画两遍**。

**B. 顶点着色器 VS_COVER 逐顶点（`glviz2.js:174-227`）**

输入：`aGrid=(x/(g-1), 1-y/(g-1))`、`aUv=((x+0.5)/g, 1-(y+0.5)/g)`、`aRand=random()`（`glviz2.js:481-486`）。
网格边长：`g = clamp(grid|1, 88, 183)`，`n = g*g`（`glviz2.js:473-474`）。默认 `density=88` → `n=7744` 个点。

```
g   = aGrid                      # 0..1
面基点 pos = uCenter + uRight*((g.x-0.5)*uPlane) + uUp*((g.y-0.5)*uPlane)
uPlane = 4.8                     # glviz2.js:976
uCenter = (0,0,0)                # glviz2.js:975

# 平面自身的旋转基（相机钉死在 +Z，旋转交给平面）
yaw  = cam.yaw ; tilt = cam.pitch - 0.16          # glviz2.js:964-965，0.16 是初始俯角
rgt = ( cos(yaw),  sin(tilt)*sin(yaw), -cos(tilt)*sin(yaw) )   # 968
upv = ( 0,         cos(tilt),            sin(tilt) )           # 969
fwd = ( sin(yaw), -sin(tilt)*cos(yaw),   cos(tilt)*cos(yaw) )  # 970

# 深度纹理：dtex = (depth, edge, relief, lum)
depth = dtex.r ; edge = dtex.g ; lum = dtex.a      # 179-182

# ① 鼓点涟漪（12 槽，空槽 w<=0.001 跳过）
rippleZ = 0
for i in 0..11:
    (cx, cy, age, str) = uRipples[i]
    if str <= 0.001: continue
    d       = |pos.xy - (cx,cy)|
    life    = 1 - clamp(age/2.0, 0, 1)
    bulgeW  = 0.55 + age*0.55
    bulge   = exp(-(d*d)/(bulgeW*bulgeW)) * life*life * str
    front   = age*2.1
    ringW   = 0.20 + age*0.12
    ring    = exp(-((d-front)/ringW)^2) * life * str
    rippleZ += bulge*0.55 + ring*0.75
z = rippleZ * 1.30                                 # 200

# ② 五分量起伏（叠加次序不可换）
np = (g*2.0, time*0.28)
n1 = snoise(np*1.4)
n2 = snoise(np*2.8 + 13.7)
midMask = 0.55 + 0.45*(snoise((g*0.6, time*0.12))*0.5 + 0.5)
z += (n1*0.6 + n2*0.4) * uMid * 0.55 * midMask                      # 206
z += snoise((g*6.5, time*3.2 + aRand*20.0)) * uTreble * 0.18         # 207
z += snoise((g*0.35, time*0.22)) * uBass * 0.42                      # 208
z += (depth-0.5) * uDepth * depth * 1.40                             # 209，uDepth=0.35
z *= uK                                                              # 210，uK = 1.6*0.85 = 1.36
pos += uFwd * z

# ③ 点大小
dist = max(2.0, |pos - uEye|)
base = 26.0/dist * uPoint * uPixel                  # 216，uPoint=pointSize, uPixel=dpr
gl_PointSize = clamp(base * (uBloom>0.5 ? 2.15 : 1.0) * (0.85 + aRand*0.4), 0.6, 26.0)   # 217
```

音频统一：`uBass = bands[1]`、`uMid = bands[3]`、`uTreble = bands[6]`（`glviz2.js:981-983`）。

**C. 顶点着色器里的颜色（`glviz2.js:219-226`）**

```
col = texture(uColorTex, uv).rgb
col = pow(max(col, 0), 1.10)                        # 220
darkLift = clamp(1 - lum*6.5, 0, 1)                 # 222
liftCol  = (0.22, 0.34, 0.58)                       # 223 冷色兜底
col = mix(col, max(col, liftCol), darkLift*0.82)    # 224
vColor = col * (0.55 + lum*0.45)                     # 225
vLum   = lum                                        # 226
```

**D. 片元着色器 FS_COVER —— 圆形软点（`glviz2.js:236-244`）**

```
p = gl_PointCoord*2 - 1
r = dot(p,p)                       # 到圆心距离的平方
if r > 1.0: discard
a   = pow(1 - r, 2.4)              # 240 软衰减
rim = smoothstep(0.44, 0.94, sqrt(r))                 # 241 边缘环
col = vColor + rim * (vLum > 0.5 ? -0.18 : 0.16) * 0.72   # 242 亮封面上暗边、暗封面上亮边
if uBloom > 0.5:  fragColor = (min(col*1.15, 0.88) * a * uBloomAmt, a*0.15*uBloomAmt)  # 243 加法光晕
else:             fragColor = (col, a*0.92)                                            # 244 主体
```

**E. 两遍绘制（`glviz2.js:997-1005`，这是「伪 bloom」的全部秘密）**

```
enable(BLEND)
blendFunc(SRC_ALPHA, ONE_MINUS_SRC_ALPHA); uBloom=0; drawArrays(POINTS, 0, n)   # 第一遍：正常混合主体
blendFunc(ONE, ONE);                       uBloom=1; uBloomAmt=coverBloomAmt
                                           drawArrays(POINTS, 0, n)            # 第二遍：纯加法叠加，点更大更透
disable(BLEND)
```

`uBloomAmt = clamp(1.16 - mean*0.72, 0.42, 1.12)`（`glviz2.js:699`，`mean` 是封面 256×256 的平均亮度），亮封面自动收敛光晕。

**F. 封面预处理（只在 `setCover` 时跑一次，`glviz2.js:678-759`）—— 移植时不要漏，它决定了整个形变**

```
S = 256，封面 drawImage 到 256×256 → src[]
lum[i] = (r*0.299 + g*0.587 + b*0.114)/255                    # 690
mean   = mean(lum)                                            # 695
ex     = clamp(pow(0.46/max(0.08, mean), 0.55), 0.55, 2.30)   # 696 自适应曝光
r = 4，水平盒式模糊 → b1，再垂直盒式模糊 → b2（半径 4，共 9 次采样）   # 701-713
Sobel（在 b2 上）：
  gx = -b2[ym,xp] -2*b2[y,xp] -b2[yp,xp] + b2[ym,xm] +2*b2[y,xm] + b2[yp,xm]   # 718
  gy =  b2[yp,xm] +2*b2[yp,x ] +b2[yp,xp] - b2[ym,xm] -2*b2[ym,x ] - b2[ym,xp] # 719
edge   = min(1, hypot(gx,gy) * 6 * 1.4)                        # 720
centre = max(0, 1 - hypot(x/S-0.5, y/S-0.5)*2)                 # 721-722 径向
relief = clamp((b2[i] - mean)*1.25 + 0.52, 0, 1)               # 724 用「相对亮度差」
depth  = min(1, relief*0.52 + centre*0.55)                     # 725
纹理 A（深度图）RGBA = (depth*255, edge*255, min(1,depth*0.6+edge*0.5)*255, min(1,lum*ex)*255)  # 726-729
纹理 C（颜色图）：每通道 v = (c/255)*ex；if v>0.86: v = 0.86 + (v-0.86)/(1 + (v-0.86)*3.4)；clamp 到 1  # 735-739
两张纹理都 UNPACK_FLIP_Y_WEBGL=true 上传（746），LINEAR 过滤、CLAMP_TO_EDGE（749-752）
```

### 音频驱动

| 变量 | 来源 | 映射 |
|---|---|---|
| `uMid` | `bands[3]`（420–2600Hz） | 主丝绸起伏，乘 `0.55*midMask`，`midMask∈[0.55,1.0]` |
| `uTreble` | `bands[6]`（9000–14000Hz） | 高频细碎抖动 `*0.18`，内部噪声频率 `g*6.5`、`time*3.2` |
| `uBass` | `bands[1]`（52–165Hz） | 大尺度起伏 `*0.42`，噪声频率 `g*0.35`、`time*0.22` |
| `uRipples[i].str` | `0.65 + bands[1]*1.4 + random*0.25`（`glviz2.js:634`） | 涟漪强度 |
| `uRipples` 生成条件 | `onset > 0.12`（`glviz2.js:860`） | 每 `0.32s` 最多一次（`_ripCd=0.32`，`629-631`） |
| 涟漪数量 | `spots = 2 + (random<0.5 ? 1 : 0)` | 最多 12 个（`637`） |
| 涟漪位置 | `x=(random-0.5)*4.2`，`y=(random-0.5)*3.0`（`635`） | 世界单位 |
| `uBloomAmt` | 封面平均亮度 `mean` | `clamp(1.16-mean*0.72, 0.42, 1.12)`（`699`） |

### 时间驱动

| 用途 | 频率 |
|---|---|
| 丝绸大脉动 | `uTime*0.28`（噪声第三维）、`uTime*0.22`（低频分量） |
| 中频 | `uTime*0.12`（midMask） |
| 高频 | `uTime*3.2`（叠加 `aRand*20.0` 做每点相位差） |
| 涟漪寿命 | `age/2.0`，2 秒后消失；环前缘 `age*2.1` |

### 颜色规则

- 取色：`app.js:1273-1286` 封面 `load` 事件 → `extractPalette(cover)` → `viz.setPalette(primary, secondary)`。
- `extractPalette`（`glviz2.js:43-83`）：
  - 缩到 24×24，跳过 `lum < 0.06` 的像素（`55`），累加一阶/二阶矩。
  - 主色 `p1 = capLum(r*1.12+8, g*1.12+8, b*1.12+8, 0.56)`（`74`）；
  - 副色 `p2 = capLum(r*0.75+24+sqrt(vr), g*0.75+20+sqrt(vg), b*0.75+30+sqrt(vb), 0.62)`（`75`，`vr/vg/vb` 是方差）；
  - `capLum`（`64-69`）：`l = 0.299r+0.587g+0.114b`（0-1），`l > maxLum` 时整体乘 `maxLum/l`，**只压亮度不改色相**；
  - 兜底 `{primary:'#4f6bd8', secondary:'#7b5cd6'}`（`44`）。
- 粒子颜色**不是**用调色板，而是直接采样封面自己那张 256×256 的 `uColorTex`（`219`），再做 `pow(...,1.10)` 与暗封面提亮。
- 调色板只用于背景 `FS_BG`：`uBase=_rgb(palette[0], 0.06)`、`uCool=_rgb(palette[0], 0.5)`、`uWarm=_rgb(palette[1], 0.5)`（`glviz2.js:942-944`，`_rgb` 在 `1050-1056`）。
- 背景公式（`FS_BG`，`glviz2.js:145-157`）：

```
p = vUv - 0.5
r = |p * (1.25, 1.0)|
col  = uBase
glow = smoothstep(0.95, 0, r) * (0.10 + uBass*0.16 + energy*0.06)      # 149
col += mix(uCool, uWarm, 0.35) * glow                                  # 150
col += uCool * smoothstep(0.85, 0, |p-(-0.28, 0.16)|) * 0.035          # 151
col += uWarm * smoothstep(0.85, 0, |p-( 0.30,-0.20)|) * 0.03           # 152
col *= 1 - smoothstep(0.45, 0.95, r)*0.55                              # 153
n    = fract(sin(dot(vUv*(1024,768)+uTime, (12.9898,78.233)))*43758.5453)  # 154
col += (n-0.5)*0.012                                                   # 155 抖动，消 banding
```

### 与 GDI+ 的差异点

| 源码用的东西 | 为什么 GDI+ 没有 | GDI+ 下最接近的替代做法 |
|---|---|---|
| **GLSL 顶点着色器**（`VS_COVER`） | GDI+ 只有 CPU 2D 绘图，没有可编程管线 | 在 C# 里逐点算同样的公式（`n<=183²=33489` 个点，默认 7744 个），算完把屏幕坐标/深度/颜色塞进结构体数组，再光栅化。这是**唯一等价路径** |
| `snoise()` 3D simplex（`glviz2.js:90-131`，Ashima 版） | GLSL 内建库 | 逐行翻译成 C#（`mod289/permute/taylorInvSqrt/snoise` 都是纯算术；`vec4` 用 `float4`）。切勿换成 `Math.Sin` 叠加噪声，会改变形态 |
| `gl_PointSize` + `gl_PointCoord` 圆点 | GDI+ 无点精灵、无 per-vertex 尺寸 | 预生成一张 64×64 的「白点软衰减」`Bitmap`（按 `a = pow(1-r,2.4)` 逐像素生成 + 边缘 rim），`DrawImage` 到按 `dist` 算出的尺寸矩形。要保留 `clamp(...,0.6,26.0)` 的直径范围 |
| `blendFunc(ONE, ONE)`（加法混合）+ `blendFunc(SRC_ALPHA, ONE_MINUS_SRC_ALPHA)` | GDI+ 的 `AlphaBlend` 只有 SRC_OVER，**没有 ONE/ONE** | 走 CPU 累积：`Bitmap.LockBits` 拿 `int*`，自己写 `dst = min(255, dst + src*a)`。或者退一步：把第二遍用「低 alpha SRC_OVER」近似，但亮部会明显变暗（这就是 bloom 的灵魂，别省） |
| `gl_PointSize` 随距离缩放（透视） | 无 | 由 `dist` 反算像素直径，逐点调 `DrawImage` 的矩形大小 |
| `pow(max(col,0), 1.10)`（逐通道） | 无逐通道幂运算 | 用 256 项 LUT：`lut[i] = (int)(255*pow(i/255.0,1.10))`，一次建表全程复用 |
| `discard` + `smoothstep` 抗锯齿 | 无 | 预渲染的软圆 sprite 自带 alpha，无需 discard |
| 两张 256×256 纹理（depth/color）+ 双线性过滤 | 无 GPU 纹理采样 | 直接用 `Bitmap` + `Graphics.Configuration.InterpolationMode.Bilinear`；`depth/edge/lum` 三个通道做成 3 个 `byte[]` 数组查询更快，比 `GetPixel` 快两个数量级 |
| `UNPACK_FLIP_Y_WEBGL` 上下翻转 | GDI+ 无此概念 | `Bitmap` 行 0 是顶部，与源码 `y/S` 一致，**不需要翻转**，但要在移植时明确这一点，否则封面会倒 |
| `gl.clearColor(0.02,0.03,0.05,1)` 每帧清 | 无 | `Graphics.Clear(Color.FromArgb(5,8,13))`（0.02*255≈5，0.03*255≈8，0.05*255≈13） |

## 2. bars / 音域回响

### 入口

- 渲染：`glviz2.js:1008 _renderTerrain(proj, view, b)`
- 顶点着色器：`glviz2.js:247-321 const VS_TERRAIN`（实例化立方体）
- 片元着色器：`glviz2.js:323-353 const FS_TERRAIN`
- 几何：`glviz2.js:509 _buildTerrain(grid=64)`
- 涟漪：`glviz2.js:640 _spawnTerrainRipple(kind)`

### 每一帧的完整算法

**A. 几何（一次构建）**

```
g = clamp(grid - grid%4, 24, 160) → 64                      # 511
spacing = 112/g                                             # 512 → 1.75
boxW    = spacing*0.78                                      # 513 → 1.365，留缝避免糊成一片
n = g*g = 4096 个实例
每实例 aCell = (i, j, random())                             # 517-524
每个立方体 = 6 面 × 2 三角形 = 12 三角形 = 36 顶点：
  面顶点表硬编码在 528-534（前/后/左/右/上/下，均为 ±0.5 立方体）
实例化：aCell 用 vertexAttribDivisor(1)                      # 551
```

**B. 顶点着色器 VS_TERRAIN（`glviz2.js:259-321`）**

```
rnd  = aCell.z
cx   = (aCell.x - uGrid*0.5 + 0.5) * uSpacing               # 261
cz   = (aCell.y - uGrid*0.5 + 0.5) * uSpacing               # 262
dist = |(cx,cz)|                                            # 263
falloff = smoothstep(60.0, 30.0, dist)                      # 264 注意是「反着」的：近处 1、远处 0

# 待机起伏（无音乐也要动）
baseNoise = snoise((cx*0.035, 0.0, cz*0.035 + time*0.05))   # 266
wave      = sin(cx*0.08 + time*0.55) * cos(cz*0.075 - time*0.42)   # 267
idle      = (baseNoise*0.6 + wave*0.4) * 0.8 * falloff      # 268

h = 0
gate = 0.6 + 0.4*snoise((cx*0.06, rnd*3.0, cz*0.06))         # 271 每格随机门限

# ① 岛形山体
island = smoothstep(52.0, 5.0, dist)                        # 275
mtn    = snoise((cx*0.026, 3.0, cz*0.026))*0.5 + 0.5        # 276
mtn2   = snoise((cx*0.062, 7.0, cz*0.062))*0.5 + 0.5        # 277
h += island * (0.30 + mtn*1.05 + mtn2*0.35)                 # 278

# ② 中央尖刺柱（低频驱动）
core = smoothstep(22.0, 1.5, dist)                          # 281
h += uB0 * 7.0 * core                                       # 282
h += uB1 * 5.2 * smoothstep(30.0, 4.0, dist) * gate         # 283
h += uB2 * 3.4 * smoothstep(24.0, 2.0, dist) * gate         # 284
h += uKick * 3.6 * core                                     # 285

# ③ 高频细针：随机 42% 的格子拔成针
needle = step(0.58, rnd) * smoothstep(30.0, 3.0, dist) * (uB3+uB4) * 2.6   # 288
h += needle

# ④ 冲击波（10 槽）
rip = 0
for i in 0..9:
    (rx, rz, age, w) = uRipples[i]
    if |w| <= 0.001: continue
    str   = |w|
    white = step(w, 0.0)                     # w<0 → 1，白色高频环
    speed = mix(13.0, 18.0, white)           # 297
    width = mix(5.5, 1.35, white)            # 298
    fade  = mix(26.0, 12.0, white)           # 299
    k     = mix(3.35, 1.15, white)           # 300
    life  = (1 - clamp(age/4.8,0,1)) * (age > 2.1 ? 1-(age-2.1)/2.7 : 1)    # 302
    front = age*speed
    d     = |(cx,cz) - (rx,rz)|
    ringV = exp(-((d-front)/width)^2) * exp(-d/fade) * life * str           # 305
    rip += max(0, ringV) * k
h += rip

h = max(0, h - 0.12) * uAmp + idle             # 310，uAmp = 0.9*sens（1020）
total = 1.0 + h
local = position                                # 立方体局部坐标（±0.5）
local.y = -0.5 + (position.y + 0.5) * total      # 314 只沿 Y 拉伸，底面钉在 y=-0.5
world = (cx + local.x*uBoxW, local.y, cz + local.z*uBoxW)   # 316
vHeight=h, vWorld=world, vUp=clamp(position.y,0,1)
```

**C. 片元着色器 FS_TERRAIN（`glviz2.js:332-352`）**

```
t = clamp(vHeight/2.4, 0, 1)                       # 334
deep   = (0.15, 0.05, 0.40)                        # 335
bright = (0.70, 0.30, 0.98)                        # 336
col = mix(deep, bright, pow(t, 0.85))              # 337
beat = clamp(uBeat, 0, 1)
col += bright * beat * 0.22                        # 339
spike = smoothstep(1.5, 3.6, vHeight)              # 341 高的打橙
spikeCol = (1.0, 0.58, 0.12)                       # 342
col = mix(col, spikeCol, spike*0.92)               # 343
col *= (0.55 + t*0.75 + beat*0.35) * mix(0.42, 1.0, vUp)   # 344 上表面更亮 = 假光照
topFace = smoothstep(0.78, 1.0, vUp)               # 345
col += spikeCol * topFace * spike * 0.55           # 346
col += bright   * topFace * (1-spike) * 0.10       # 347
fog = smoothstep(54.0, 92.0, |vWorld.xz|)          # 349
col = mix(col, (0.03,0.02,0.08), fog*0.8)          # 350
alpha = 1 - smoothstep(88.0, 116.0, |vWorld.xz|)   # 351 远处淡出
```

**D. 相机（`glviz2.js:887-907`）**

```
base = barsDist(默认 72, 滑块 50..120) * zoom
d    = base * (1 - punchT*0.2)
sideShift = 16
wantPitch = clamp(barsPitch(默认 0.95, 滑块 0.55..1.30))
pitch = clamp(max(wantPitch, cam.pitch*0.6 + wantPitch*0.4), 0.30, 1.45)   # 902
eye    = ( sin(yaw)*d*cos(pitch) + 16,  sin(pitch)*d + 2.2,  cos(yaw)*d*cos(pitch) )
center = ( 16*0.62 = 9.92, 3, 0 )                                          # 905-906
```

**E. 绘制（`glviz2.js:1042-1047`）**：`DEPTH_TEST` **开启** + `BLEND` `SRC_ALPHA/ONE_MINUS_SRC_ALPHA` + `drawArraysInstanced(TRIANGLES, 0, 36, 4096)`。

### 音频驱动

| 变量 | 来源 | 映射 |
|---|---|---|
| `uB0` | `bands[0]`（38–74Hz） | `*7.0*core`，中央柱 |
| `uB1` | `bands[1]`（52–165Hz） | `*5.2*smoothstep(30,4,dist)*gate` |
| `uB2` | `bands[2]`（165–420Hz） | `*3.4*smoothstep(24,2,dist)*gate` |
| `uB3+uB4` | `bands[3]`(420–2600) + `bands[4]`(2600–6200) | 决定细针高度 `*2.6` |
| `uKick` | `_updateAudio` 的 `kick`，上限 1.4，衰减 `exp(-dt*4.2)` | `*3.6*core` 中心轰击 |
| `uBeat` | `_render()` 里单独算的 `beatLevel`（`glviz2.js:912-922`）：前 `min(24, len)` 个 bin 平均 `/170` 夹到 1 | 颜色整体加亮 `*0.22` |
| 冷色涟漪触发 | `kick > 0.58` 且未 latch（`glviz2.js:862`） | `str = min(3, kick*2)`，半径 `random*20` |
| 白色高频环触发 | `(bands[5]>0.52 \|\| bands[6]>0.56) && random<0.55`（`864`） | `str=-1.2`，半径 `10+random*35` |
| 涟漪上限 | 10 个（`641` `shift()` 挤掉最旧） | 寿命 `age<4.8`（`869`） |
| `uAmp` | `0.9 * sens`；`sens = {weak:0.66, normal:1, strong:1.45}`（`app.js:3223`） | 整体振幅 |

### 时间驱动

| 用途 | 频率/式 |
|---|---|
| 待机噪声漂移 | `cz*0.035 + time*0.05` |
| 待机波动 | `sin(cx*0.08+time*0.55) * cos(cz*0.075-time*0.42)` |
| 涟漪前缘 | `front = age*speed`，`speed=13`（冷）/`18`（白） |

### 颜色规则

- **完全不用封面调色板**：`_renderTerrain` 里 `uCool/uWarm/uAccent/uBase` 被写死为 `(0,0.40,1.0)/(1.0,0.24,0.10)/(0.20,0.90,1.0)/(0.02,0.03,0.06)`（`glviz2.js:1033-1036`）；`uWarmth = (b0+b1)/(b0+b1+b4+b5+b6)`（`1037`）、`uBrightness=b[6]`、`uGlow=0.35` 都被赋值但**片元着色器里没有使用**（`FS_TERRAIN` 只读 `uCool/uWarm/uAccent/uBase/uWarmth/uBrightness/uGlow/uBeat` 中实际用到的 `uBeat`）。也就是说：**紫→橙的配色是硬编码常量**，只随 `vHeight` 与 `beat` 变化（`glviz2.js:334-347`）。

### 与 GDI+ 的差异点

| 源码用的东西 | GDI+ 下的替代 |
|---|---|
| 4096 × 36 = 147456 顶点、实例化绘制 | GDI+ 逐三角形调用会极慢。两条路：(a) 把每个立方体在屏幕上近似成 3 个可见面的多边形（只画可见的 2-3 面），用 `Graphics.FillPolygon`；(b) 更实用：把地形当高度场，用 `FillRectangle`/`FillPolygon` 画顶面 + 一个侧面，再按 `dist` 从远到近排序（画家算法） |
| **深度测试**（`DEPTH_TEST`，`glviz2.js:1042`） | GDI+ 无 Z-buffer。必须自己按 `cz`（或到 eye 的距离）降序排序后绘制；立方体之间要保证「后画的在前面」。若出现穿插，需自写软件 Z-buffer（`float[] depth`，逐像素比较） |
| `smoothstep(a, b, x)` 的**反向**用法 `smoothstep(60,30,dist)` | 注意 GLSL 的 `smoothstep` 在 `a>b` 时未定义行为但 NVIDIA/ANGLE 实际按 `t=clamp((x-a)/(b-a))` 计算，等价单调递减。C# 里必须显式写成 `t = clamp((x-a)/(b-a),0,1); t*t*(3-2*t)`，**不要**强行保证 `a<b` 后取反，数值会不同 |
| `step(0.58, rnd)` | 三元表达式即可 |
| `mix(a,b,t)` | `a+(b-a)*t` |
| `exp(-((d-front)/width)^2)` | `Math.Exp(...)` |
| `pow(t, 0.85)` | `Math.Pow` |
| 逐像素 fog/alpha 混合 | GDI+ 逐三角面取平均色即可（同一立方体内 `vHeight` 相同，误差很小）；fog 用 `Color.FromArgb(alpha, r,g,b)` |
| `drawArraysInstanced` 的 36 顶点/箱 | 静态几何可一次性预算成「每箱 3 个可见面」的屏幕多边形缓存 |

---

# 第二部分：`folia-modes.js` 的四个歌词模式（Canvas2D）

四个模式共用 §0.3 的调用约定。再次强调两个移植陷阱：
1. `draw(ctx, W, H, dt)` 的 `dt` 由 `folia.js:963` 固定传 `1/60`，**不是真实帧间隔**；
2. 坐标是 **CSS 像素**（`ctx` 已被 `dpr` 缩放，`folia.js:946`），离屏缓冲才用 `W*dpr`。

## 3. nebbia / 雾笺

> 一句话原理：先把「雨夜街景」画进离屏大图，每帧把它模糊后铺满屏并盖一层雾；再把当前歌词**逐字**用「横带扫开」的矩形 clip 写进半分辨率遮罩，用 `destination-in` 把清晰街景抠出来、以 `lighter` 叠上去——于是歌词像是手指在起雾的玻璃上擦出来的。

### 入口

- 类：`folia-modes.js:353 class NebbiaMode extends ModeBase`
- 每帧：`folia-modes.js:448 draw(ctx, W, H, dt)`
- 街景缓存：`folia-modes.js:374 ensureBuffers()` → `folia-modes.js:395 drawStreetInto(w, h)`
- 水珠：`folia-modes.js:578 buildBeads(W, H)`、`folia-modes.js:597 drawBeads(ctx, maskCanvas, W, H, t)`
- 雨：`folia-modes.js:624 updateRain(ctx, W, H, dt)`
- 聚光：`folia-modes.js:656 drawSpot(ctx, W, H, dt)`
- 注意：`drawBeads` 的第二个形参 `maskCanvas` 在函数体里**完全没用到**（`597-622` 只用 `ctx`）——水珠是画在**主画布**上的，不是遮罩。移植时可以去掉这个参数。

### 每一帧的完整算法（严格按 `folia-modes.js:448-575` 的顺序）

**0. `ensureBuffers()`（`374-393`）**：创建两张离屏画布 `streetCanvas`（街景）、`maskCanvas`（擦痕遮罩），尺寸都是 `W*dpr × H*dpr`；尺寸变化时重跑 `drawStreetInto`。遮罩是**半分辨率**的（`folia-modes.js:473` 注释：「遮罩画布是 (W*dpr)/2 那么大」），所以之后要用 `sx = m.width/W`、`sy = m.height/H` 把 CSS 坐标映射进去。

**1. 街景铺底 + 雾（`453-465`）**

```
ctx.save(); ctx.globalAlpha = 1
ctx.filter = 'blur(' + clamp(W*0.012, 6, 22) + 'px)'      // 456
ctx.drawImage(streetCanvas, -8, -8, W+16, H+16)            // 457，外扩 8px 防模糊露边
ctx.filter = 'none'
fogA = 0.16 + pulse*0.1                                    // 459 ← 节拍驱动
fg = linearGradient(0,0, 0,H)
fg.stops: 0 → rgba(#8fb7e8, fogA*0.6)                      // 461
          1 → rgba(#33507a, fogA)
ctx.fillRect(0,0,W,H)
ctx.restore()
```

**2. 擦痕遮罩（`467-527`）**——整个模式的核心，逐字「扫开」

```
m = maskCanvas; mg = maskCtx
mg.setTransform(1,0,0,1,0,0); mg.clearRect(0,0,m.width,m.height)
if (line):                                  # line = lines[activeLineIndex()]
  sx = m.width/W; sy = m.height/H
  mg.save(); mg.scale(sx, sy)               # 之后全部用 CSS 坐标
  size = round(clamp(H*0.14, 30, 96))       # 478
  mg.font = `700 ${size}px ${FONT_STACK}`   # 字体权重写死 700
  mg.textAlign='center'; mg.textBaseline='middle'; mg.fillStyle='#ffffff'
  chars = Array.from(line.text)             # 按码点拆，emoji 也不会裂
  widths[i] = measureText(chars[i]).width，其中空格固定 sz*0.34   # 485
  total = sum(widths)
  if total > W*0.88:                        # 490-494 太长缩字号，最小 20
     size = max(20, floor(size*W*0.88/total)); 重新测 widths/total
  mg.filter = 'blur(' + size*0.008 + 'px)'  # 495 字缘软化（擦痕边缘才不是硬边）
  per = line.duration / max(1, chars.length)
  x = W/2 - total/2 ; y = H/2               # 497-498
  spotTarget = { x: W/2, y }                # 499 聚光起点
  for i in 0..chars.length-1:
     t0 = line.time + i*per
     if time < t0: break                    # 502 未到时间的字不画
     p = clamp((time - t0) / max(0.08, per*0.9), 0, 1)   # 503 单字进度
     rows = 4; swept = p*rows               # 506-507 每字分 4 条横带
     mg.save(); mg.beginPath()
     for r in 0..3:
        f = clamp(swept - r, 0, 1)
        if f <= 0: break
        bandH = (size*1.7)/4                # 513
        by    = y - size*0.85 + bandH*r     # 514
        bw    = widths[i]*f                 # 515
        bx    = (r 为偶数) ? x-2 : x+widths[i]-bw+2    # 516 偶数带左→右，奇数带右→左
        mg.rect(bx, by, bw+4, bandH*1.06)   # 517
     if p >= 1: mg.rect(x-4, y-size*1.1, widths[i]+8, size*2.2)  # 519 整字补全
     mg.clip()                              # 520 只在这个带子里显字
     mg.fillText(chars[i], x + widths[i]/2, y)
     mg.restore()
     spotTarget = { x: x + widths[i]*p, y } # 523 聚光跟着笔尖走
     x += widths[i]
  mg.restore()
```

**3. 玻璃水珠（`530`）**：`drawBeads(ctx, m, W, H, time)` 画在**主画布**上，参数与（`578-622`）：

```
n = round(W*H/9000)                          # 579 数量随面积，1080p≈220 颗
for i in 0..n-1:
   big = hash1(i*3.7) < 0.08                 # 582 8% 是大水珠
   r   = big ? 4 + hash1(i*5.1)*5            # 583 → 4..9
             : 0.8 + hash1(i*7.3)^2 * 2.2    #      → 0.8..3.0
   x = hash1(i*1.7)*W ; y = hash1(i*2.9)*H ; ph = hash1(i*9.1)*6.28

每帧：
sh = sin(t*1.7)*0.6 + sin(t*0.63 + 1.1)*0.9   # 599 车身轻晃（整排同步横移）
b: x' = b.x + sh ; y' = b.y + cos(t*1.3 + b.ph)*0.5
   radial((x'-r*0.3, y'-r*0.35, r*0.1) → (x', y', r))     # 606 偏心=高光在左上
   0.00 rgba(235,246,255,0.55) ; 0.55 rgba(170,200,235,0.22) ; 1.0 rgba(20,32,52,0.16)
   arc(x', y', r) 填充
   if big: 再画 arc(x'-r*0.3, y'-r*0.35, r*0.22)，rgba(255,255,255,0.55)  # 614-618
```

**4. 合成（`532-562`）**：把「清晰街景」用遮罩抠出来再加法叠回主画布

```
tmp.width = m.width ; tmp.height = m.height         # 半分辨率，省性能
tg.clearRect(...)
tg.filter = 'blur(' + clamp(W*0.0035, 2, 7) + 'px)' # 544 清晰层也带一点虚
tg.drawImage(streetCanvas, -6, -6, tmp.width+12, tmp.height+12)
tg.filter = 'none'
tg.globalCompositeOperation = 'lighter'             # 549
  glow = linearGradient(0,0, 0,tmp.height)
  0 → rgba(150,200,255,0.10) ; 1 → rgba(90,150,220,0.18)   # 551-552
  tg.fillRect(全部)
tg.globalCompositeOperation = 'destination-in'      # 556 用遮罩的 alpha 裁
tg.drawImage(m, 0, 0)
tg.globalCompositeOperation = 'source-over'
ctx.globalCompositeOperation = 'lighter'
ctx.globalAlpha = 0.9
ctx.drawImage(tmp, 0, 0, W, H)                      # 561 放大回 CSS 尺寸
```

**5. 擦痕边缘补光（`564-570`）**：`lighter` + `alpha 0.18` + `filter blur(W*0.006)` 再画一次 `tmp`，让「擦了」与「没擦」之间有过曝过渡。

**6. 雨（`624-654`）**

```
hitClock += dt
while hitClock > 0.02:                       # 每 20ms 生成一个
   hitClock -= 0.02
   if hits.length < 260:                     # 628 上限 260
      push({ x: spotTarget.x + (rand-0.5)*W*0.6,
             y: spotTarget.y + (rand-0.5)*H*0.5,
             life: 1, r: 1 + rand*3 })
ctx.globalCompositeOperation = 'lighter'
从尾部遍历（边删边遍历）：
   h.life -= dt*0.9                          # 641 约 1.1s 消失
   if life <= 0: splice; continue
   alpha = h.life*0.35 ; strokeStyle rgba(200,225,255,0.9) ; lineWidth = 1
   arc(h.x, h.y, h.r*(1 + (1-h.life)*2))     # 650 半径随寿命外扩 ×1..×3
   stroke()
```

**7. 聚光（`656-671`）**

```
tgt = spotTarget || (W/2, H/2)
k = 1 - exp(-dt*6)                          # 658
spot.x += (tgt.x - spot.x)*k ; spot.y 同理
lighter ; r = max(W,H)*0.34
radial(spot.x,spot.y,0 → spot.x,spot.y,r):
   0.00 rgba(accent, 0.22) ; 0.35 rgba(secondary, 0.10) ; 1.0 rgba(0,0,0,0)   # 665-667
fillRect(全屏)
```

### 音频驱动

| 变量 | 来源 | 映射 |
|---|---|---|
| `pulse` | `folia.js` 每帧 `getPulse()` → `setPulse`（`app.js:814-829 pulseLevel`） | 只用在一处：`fogA = 0.16 + pulse*0.1`（`folia-modes.js:459`）——雾随节拍变浓 |
| 无其它 | — | 水珠/雨/聚光**完全不看**频谱，纯时间驱动 |

### 时间驱动

| 用途 | 频率 |
|---|---|
| 水珠晃动 | `sin(t*1.7)*0.6 + sin(t*0.63+1.1)*0.9`（两个不同频率叠加，模仿车身） |
| 水珠微浮 | `cos(t*1.3 + ph)*0.5`，`ph = hash1(i*9.1)*6.28` 每颗不同相位 |
| 逐字擦除 | 由 `line.time + i*(duration/chars.length)` 决定，单字 0.9×per 时长扫完 |
| 雨 | 每帧 `dt`，寿命衰减 `dt*0.9` |
| 聚光跟随 | `1-exp(-dt*6)` |

### 颜色规则

- 调色板只影响聚光：`accent` → `rgba(accent,0.22)`、`secondary` → `rgba(secondary,0.10)`（`665-666`）。
- 街景是**硬编码**的，完整生成参数（`folia-modes.js:395-446`，只在尺寸变化时跑一次）：

```
drawStreetInto(ctx, w, h):                          # w,h = W*dpr, H*dpr
  竖渐变 fillRect：0 → '#050a14'，0.55 → '#0a1220'，1 → '#04070e'      # 397-401

  # 楼群（x 用归一化坐标推进）
  x = -0.05 ; i = 0
  while x < 1.05:
     bw = (0.05 + hash1(i*2.9)*0.09) * w            # 406  宽 5%..14%
     bh = (0.22 + hash1(i*6.1)*0.40) * h            # 407  高 22%..62%
     fillStyle = '#070c17' ; fillRect(x*w, h-bh, bw, bh)
     for r in 0 .. floor(bh/9)-1:                   # 410 窗格行距 9px
       for c in 0 .. floor(bw/7)-1:                 # 411 窗格列距 7px
          if hash1(i*17 + r*5 + c*2) < 0.72: continue        # 412 72% 不亮
          暖 = hash1(i + r + c) > 0.5                            # 413 暖/冷随机
          色 = 暖 ? 'rgba(255,190,120,0.85)' : 'rgba(120,190,255,0.7)'
          fillRect(x*w + 2 + c*7, h-bh + 3 + r*9, 2, 3)          # 414 每格 2×3px
     x += bw/w + 0.004 ; i += 1                     # 417 楼间留 0.4% 缝

  # 7 个街灯光团
  for k in 0..6:
     lx = hash1(k*3.3)*w ; ly = h*(0.55 + hash1(k*8.1)*0.3)     # 422-423
     radial(lx,ly,0 → lx,ly, w*0.16) ; fillRect(全图)           # 424-428
     0 → k%2 ? 'rgba(255,170,90,0.5)' : 'rgba(110,190,255,0.45)'  # 425 冷暖交替
     1 → 'rgba(0,0,0,0)'

  # 13 个霓虹店面（中段，正好在歌词擦开的位置）
  NEON = ['255,86,160','96,220,255','255,196,110','160,255,200']   # 431
  for k in 0..12:
     nx = hash1(k*4.1)*w ; ny = h*(0.42 + hash1(k*6.7)*0.16)      # 433-434
     nw = w*(0.03 + hash1(k*9.3)*0.04)                            # 435
     nh = h*(0.03 + hash1(k*2.2)*0.04)                            # 436
     col = NEON[k % 4]
     fillStyle = rgba(col, 0.85) ; fillRect(nx, ny, nw, nh)       # 438-439
     外发光 radial(nx+nw/2, ny+nh/2, 0 → 半径 w*0.045)            # 440-444
        0 → rgba(col, 0.42) ; 1 → rgba(col, 0)
```
- 雾是蓝灰 `#8fb7e8 / #33507a`；擦开层冷白 `rgba(150,200,255,0.10)→rgba(90,150,220,0.18)`。

### 与 GDI+ 的差异点

| 源码 | GDI+ 下的替代 |
|---|---|
| `ctx.filter = 'blur(Npx)'`（`456`、`495`、`544`、`568`） | **GDI+ 完全没有滤镜**。最接近做法：先 `Bitmap` 缩到 1/4～1/8，再用 `InterpolationMode.HighQualityBilinear` 放大回去（两趟）；或自己写可分离盒式模糊，做 2～3 次迭代逼近 `blur(r)`（高斯半径 r ≈ 盒半径 r/2）。**注意 `blur(size*0.008)` 这种小于 1px 的模糊可近似为「抗锯齿偏移一次」**，直接省掉 |
| `globalCompositeOperation='lighter'`（`534/549/559/566/638/662`） | 无加法混合。用 `LockBits` 自己算 `dst = min(255, dst + src)`；或先把该层画到独立 `Bitmap`，再用 `ImageAttributes` 的 `ColorMatrix`（只能整体缩放/相加有限）近似。**推荐自写加法合成器**，`lighter` 在这个模式里用了 6 次，是画面亮度的来源 |
| `destination-in`（`556`） | GDI+ 没有 alpha 遮罩合成。做法：把清晰街景画到 `Bitmap A`，把遮罩画到 `Bitmap B`（灰度即 alpha），`LockBits` 逐像素做 `A.rgb *= B.a/255`。或者用 `TextureBrush` + 软边 `GraphicsPath` 近似，但擦痕是软梯形，TextureBrush 无法做软 alpha 乘 |
| `createRadialGradient`（`606`、`664`） | `PathGradientBrush`（圆形 `GraphicsPath` + `CenterPoint` + `SetSigmaBellShape`，中心色/边界色各一）。三停渐变就用两张叠加的 PathGradientBrush 近似，或直接预渲染一张 256×256 的径向 sprite 平铺（水珠是大量小半径，**强烈建议做 sprite 缓存**） |
| `createLinearGradient` | `LinearGradientBrush` 一一对应 |
| `measureText` / `fillText` / `clip()` | `Graphics.MeasureString`（注意它默认带 1/6 em 的左右留白，需 `StringFormat.GenericTypographic` 才和 canvas 一致）；`Graphics.FillString`；`Graphics.SetClip(Region)` 可以用，但**半分辨率 + 缩放**的写法在 GDI+ 里更省事：把遮罩画布设成 `Graphics` 的变换目标，用 `GraphicsPath.AddString` 得到字形，再 `Region(path)` |
| `ctx.scale(sx, sy)` 后画字 | `Graphics.ScaleTransform(sx, sy)` |
| 逐字 4 条横带 `mg.rect + clip` | 等价：为每个字构造 4 个 `RectangleF` 的并集 `Region`，`SetClip` 后画字。这是「手写感」的关键，别偷懒用整块矩形 |
| `globalAlpha` | `Graphics` 只有「整体 Alpha」的近似：把该层画到独立 `Bitmap` 再用 `ImageAttributes.SetColorMatrix`（`Matrix33[3][3] = alpha`）绘出。**没有设置全局 alpha 的 API**，必须走离屏 + ColorMatrix |
| `TAU`/`arc` 画圆 | `Graphics.FillEllipse` / `DrawEllipse` |

## 4. diorama / 镜台

> 一句话原理：伪 3D 隧道。歌词被光栅化成小位图（带辉光），沿 −Z 排成一条隧道，用自己写的 `project()` 做透视投影，每行牌子用「三点仿射」贴到屏幕上；前景另有 576 个 `lighter` 点构成纵深隧道，最后盖一层底部雾。

### 入口

- 类：`folia-modes.js:156 class DioramaMode extends ModeBase`
- 行布局：`folia-modes.js:178 lineZ(i) = -(i - ai) * step`，`step = 8`（`folia-modes.js:161`）
- 光栅化：`folia-modes.js:185 rasterFor(line)`（带 26 条缓存）
- 投影：`folia-modes.js:221 project(x, y, z, W, H)`
- 每帧：`folia-modes.js:242 draw(ctx, W, H, dt)`
- **运行时可能不是这份代码**：`folia.js:143` 先试 `createGLMode('diorama', ...)`，而 `folia-gl.js:1124-1126` 恰好**只放行 diorama**，所以 WebGL2 可用时走的是 `folia-gl.js:384 DioramaScene`（见 §8 附录）。本节是它的 Canvas2D 回退实现，两者视觉接近但参数不同（`step 8` vs `7.4`、`heroDist 5.2` vs `5.8`、FOV `58°` vs `42°`）。

### 每一帧的完整算法（`folia-modes.js:242-346`）

**1. 相机阻尼（`244-253`）**

```
ai = max(0, activeLineIndex())
sway = playing ? sin(time*0.21) : 0            # 246 暂停即静止
lift = playing ? sin(time*0.17 + 1.1) : 0      # 247
tgtYaw = sway*0.5 ; tgtPitch = lift*0.32       # 248-249
k = 1 - exp(-dt*2.2)                           # 250 临界阻尼近似（dt 恒 1/60 → k≈0.0359）
cam.yaw   += (tgtYaw   - cam.yaw)  *k
cam.pitch += (tgtPitch - cam.pitch)*k
cam.y      = lerp(cam.y, 0, k)
```

**2. 背景（`255-261`）**：竖向三段线性渐变 `0 → #04070f`、`0.5 → #070c18`、`1 → #02040a`，`fillRect(0,0,W,H)`。

**3. 隧道点云（`263-287`）**：懒创建 576 个点（`265-272`）

```
d.x = (hash1(i*2.3) - 0.5) * 26      # 世界宽 ±13
d.y = (hash1(i*5.1) - 0.5) * 14      # ±7
d.z = -hash1(i*9.7) * 120            # 0..-120 纵深
d.r = 0.6 + hash1(i*4.4)*1.8

每帧：lighter
  z = d.z + ((time*2.4) % 120)       # 276 整体向 +Z 流动，速度 2.4/s
  if z > 4: z -= 120                 # 277 循环
  p = project(d.x, d.y, z, W, H)
  if !p or p.depth > 60: continue
  globalAlpha = clamp(1 - p.depth/60, 0, 1) * 0.5     # 280
  fillStyle = accent
  arc(p.x, p.y, d.r * clamp(p.s*0.02, 0.4, 2.4))      # 284 半径随投影缩放
```

**4. 牌子（`289-338`）**：`ahead = 3`、`behind = 2`（`290-291`），只画 `ai-2 .. ai+3`

```
for i in [ai-2, ai+3]:
  if 越界: continue
  z   = lineZ(i) = -(i-ai)*8
  rel = i - ai
  offY = rel <= 0 ? rel*0.9 : rel*1.95          # 298 前方（即将到来）抬得更高
  offX = (rel == 0) ? 0 : sin(i*1.9)*1.25       # 299 左右交错，避免挡住当前行
  c = project(offX, offY, z, W, H) ; if !c: continue
  depth = c.depth
  alpha = depth < 2.0  ? clamp((depth-0.9)/1.1, 0, 1) * 0.9          # 305 近端溶解
        : depth > 32   ? clamp(1-(depth-32)/8, 0, 1) * 0.32          # 306 远端淡出
        :                clamp(1-(depth-4)/30, 0.18, 1)              # 307
  if i < ai: alpha *= 0.34                       # 308 已唱过很暗
  elif i > ai: alpha *= (i-ai == 1 ? 0.5 : 0.24) # 309 下一行半亮，更远 0.24

  ras = rasterFor(lines[i])                      # 185
  isActive = (i == ai)
  perUnitPx  = max(1, c.s)                        # 314
  maxWorldW  = W * (isActive ? 0.82 : 0.62) / perUnitPx   # 315 当前行最多占 82% 屏宽
  worldW     = min(6.4, maxWorldW)                # 316 世界单位硬上限 6.4
  worldH     = worldW * ras.h / max(1, ras.w)     # 317

  tl  = project(offX - worldW/2, offY + worldH/2, z, W, H)   # 320 顶左
  trp = project(offX + worldW/2, offY + worldH/2, z, W, H)   # 321 顶右
  bl  = project(offX - worldW/2, offY - worldH/2, z, W, H)   # 322 底左
  if 任一为 null: continue
  globalAlpha = clamp(alpha * (isActive ? 1 : 0.9), 0, 1)
  if isActive: ctx.filter = 'drop-shadow(0 0 18px ' + rgba(accent,0.55) + ')'   # 327
  ctx.setTransform((trp.x-tl.x)/ras.w, (trp.y-tl.y)/ras.w,
                   (bl.x-tl.x)/ras.h,  (bl.y-tl.y)/ras.h,
                   tl.x, tl.y)                                     # 328-335
  ctx.drawImage(ras.canvas, 0, 0)                                   # 336
  ctx.restore()   → 恢复 transform 与 alpha
```

**5. 底部雾（`340-345`）**：`linearGradient(0, H*0.35, 0, H)`，`0 → rgba(4,7,15,0)`、`1 → rgba(4,7,15,0.85)`，`fillRect(0,0,W,H)`（从 35% 高度开始渐入，压住隧道尽头）。

### 音频驱动

**没有任何频谱驱动**。`diorama` 的时间参数只受 `playing`（`246-247`）与 `time` 影响；歌词推进由 `activeLineIndex()` 按 `line.time` 决定。`dt` 恒为 `1/60`。

### 时间驱动

| 用途 | 频率/式 |
|---|---|
| 相机偏航 | `sin(time*0.21) * 0.5` |
| 相机俯仰 | `sin(time*0.17 + 1.1) * 0.32` |
| 相机阻尼 | `1 - exp(-dt*2.2)` |
| 点云流动 | `(time*2.4) % 120` |

### 颜色规则

- 背景固定深蓝黑；点云用 `accent`（`folia-modes.js:282`）。
- 牌子文字：`rasterFor` 里 `shadowColor = rgba(accent, 0.9)`、`shadowBlur = size*0.5`，字色纯白（`folia-modes.js:196-215`），因此**整行字的色调由 accent 的辉光决定**。
- 当前行额外 `drop-shadow(0 0 18px rgba(accent,0.55))`。
- 雾色固定 `rgba(4,7,15,·)`。

`rasterFor(line)` 的完整参数（`185-219`），移植时需要逐条对齐：

```
pad  = 28                                          # 光栅图四周留白，给 shadowBlur
size = clamp(H*0.13, 26, 74) ; font = 700 size px FONT_STACK
w = ceil(measureText(text).width) + 56             # 56 = 2*pad
if w > 1400: 按比例缩字号重测（maxW = 1400）
h = ceil(size*1.7)
canvas = w×h ; shadowColor = rgba(accent, 0.9) ; shadowBlur = size*0.5
fillStyle = '#ffffff' ; fillText(text, pad, h*0.5)（textBaseline='middle'）
缓存 Map，上限 26 条，超出删最早（Map 的迭代顺序即插入顺序）
```

### 与 GDI+ 的差异点

| 源码 | GDI+ 下的替代 |
|---|---|
| 自己写的透视投影 `project()`（`221-239`） | 纯算术，可 1:1 翻译。**唯一注意**：`f = (H*0.9) / tan(58°/2)`，是拿 `H` 算的竖向视场；`tan(29°) ≈ 0.5543` |
| **三点仿射 `setTransform`**（`328-335`） | 这是最容易的一处映射：GDI+ 有 `Graphics.DrawImage(Image, Point[] destPoints)` 的三点重载（左上/右上/左下），语义与这里完全相同。点数顺序不能错，也不要用 `Point[]` 的四点版（那是平行四边形，没有透视错切感）。另注意 GDI+ 会做双线性插值，需 `InterpolationMode.HighQualityBilinear`、`PixelOffsetMode.HighQuality` |
| `ctx.filter = 'drop-shadow(...)'`（`327`） | GDI+ 无阴影滤镜。做法：把光栅图预先「加一圈辉光」——在原图下方先用 `PathGradientBrush` 或多次偏移绘制半透明 accent 轮廓；或者用 §4 附录里的软件高斯：把 `ras` 再模糊一次成 `rasGlow`（accent 着色的 alpha 层），合成时先画 `rasGlow` 再画 `ras` |
| `shadowBlur`（`rasterFor` 内） | 同上的软件模糊。**关键点**：`shadowBlur` 只在光栅化时用一次，可以接受较慢的 CPU 实现（有 26 条缓存，一条只算一次） |
| `globalCompositeOperation='lighter'`（`274`） | 576 个小圆，建议自写加法合成器（同 §3） |
| `globalAlpha` 逐点设置 | 同上：GDI+ 无全局 alpha，逐点用 `Color.FromArgb(a, accent)` 即可（点云是单色实心圆，不需要离屏） |
| `ctx.restore()` 恢复变换 | `Graphics.Save()` / `Graphics.Restore(state)` 一一对应；但注意 `Save` 同时保存 clipping，别在循环里泄漏 state |
| `measureText` | `Graphics.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic)`，再 `+56` |
| 缓存 26 条 `canvas` | 缓存 `Bitmap`，并设 `Bitmap` 的 `SetResolution` 一致，避免缩放模糊 |

## 5. flash / 霓虹字卡

> 一句话原理：整屏竖向渐变（顶暗—中段主色—底暗）+ 中央径向辉光，中间一行**衬线大字**用「双描边」（主色粗描边 + 白色细描边）模拟霓虹管，外面套一个随歌词句轮换的几何框，整体随 `pulse` 轻微放大。

### 入口

- 类：`folia-modes.js:681 class FlashMode extends ModeBase`
- 构造：`folia-modes.js:682-691`（`_shape=0`、`_shapeAt=-99`、`_shapeLine=-999`、`_colorStep=0`、`_scale=1`）
- 换形/换色：`folia-modes.js:697 _pickShape(p, t)`
- 取文本：`folia-modes.js:707 _currentText()`
- 圆角矩形路径：`folia-modes.js:730 _roundedBox(ctx, x, y, r, w)`（注意 `w` 是**半宽**，`h = w`）
- 每帧：`folia-modes.js:745 draw(ctx)` —— **注意签名只有 `ctx`**，`W/H/t/p` 都从 `this.W / this.H / this.time / this.pulse` 取（`746-749`）
- 常量：`FLASH_SERIF = 'Georgia, "Songti SC", "SimSun", "Times New Roman", serif'`（`folia-modes.js:679`）；配色表在函数内 `FLASH_PALETTE = ['#2ee6e0', '#ff2f4e', '#3a6bff', '#ffb52e']`（`752`）
- `get selfEmpty() { return true; }`（`694`）：**没有歌词时它也自己画歌名**，`folia.js` 不再叠加空状态

### 每一帧的完整算法（`folia-modes.js:745-900`）

**1. 配色（`752-755`）**

```
FLASH_PALETTE = ['#2ee6e0', '#ff2f4e', '#3a6bff', '#ffb52e']   # 青 / 红 / 蓝 / 金
accent = FLASH_PALETTE[this._colorStep % 4] || this.accent || '#7fd8ff'
second = this.secondary || accent
```

**2. 背景（`757-764`）**：竖向 4 停，全部由 `accent` 与黑色混合

```
bg = linear(0,0, 0,H)
0.00 → mixHex(accent, '#000000', 0.93)
0.30 → mixHex(accent, '#000000', 0.62 + p*0.14)
0.52 → mixHex(accent, '#000000', 0.26 + p*0.28)     # 中段最亮，节拍越强越亮
1.00 → mixHex(accent, '#000000', 0.88)
fillRect(0,0,W,H)
```

**3. 中心辉光（`766-772`）**

```
radial(W*0.5, H*0.5, 0 → W*0.5, H*0.5, max(W,H)*0.62)
0.00 → rgba(accent, 0.24 + p*0.26)
0.50 → rgba(second, 0.08)
1.00 → rgba(0,0,0,0)
fillRect(全屏)
```

**4. 取文本（`774-775`）**：`text = _currentText()`，为空直接 `return`（背景/辉光照画）。`_currentText` 的兜底顺序（`707-728`）：当前行 → 第一句非空行 → `stage.emptyTitle || stage.songTitle` → DOM `#bar-title` 的 `textContent`。

**5. 换形（`777`）**：`_pickShape(p, t)`

```
ai = activeLineIndex()
if ai !== this._shapeLine:            # 只在「换行」时变，不是每帧、也不看节拍
   _shapeLine = ai
   _shape     = (_shape + 1) % 4
   _colorStep = (_colorStep + 1) % 4
   _shapeAt   = t
```

形与色**同步轮换**：shape 0/1/2/3 各配 palette 的一个颜色，所以「青-无框、红-实心块、蓝-菱形、金-方框+圆」会按行号循环。

**6. 缩放（`779-785`）**

```
base   = min(H*0.32, W*0.19)
target = 1 + p*0.055                  # 节拍最多放大 5.5%
_scale += (target - _scale) * 0.24    # 固定系数 0.24，帧率相关（dt 恒 1/60）
ctx.translate(W*0.5, H*0.48) ; ctx.scale(_scale, _scale)
```

**7. 几何框（`787-819`）**

```
box = base*1.42
lineJoin = 'round' ; shadowColor = rgba(accent,0.9)
shadowBlur = 26 + p*44                 # 默认值，各分支会覆盖
strokeStyle = rgba(accent,0.92) ; lineWidth = max(2, base*0.032)

_shape === 0: 什么都不画（只有字）
_shape === 1: shadowBlur = 30 + p*58
              fillStyle = rgba(accent,0.88)
              _roundedBox(0, 0, box*0.3, box*0.94) ; fill()
_shape === 2: shadowBlur = 28 + p*46
              rotate(π/4) ; d = box*0.74 ; strokeRect(-d,-d, 2d,2d)
_shape === 3: shadowBlur = 24 + p*40
              strokeRect(-box, -box*0.94, box*2, box*1.88)
              arc(0,0, box*0.86) ; stroke()
```

`_roundedBox` 路径（`730-743`，`r` 是圆角半径，`w` 是半宽，`h=w`）：四边 + 四个 `quadraticCurveTo` 圆角，顺序为 上边→右上→右边→右下→下边→左下→左边→左上。

**8. 中央大字（`821-882`）**

```
solid = (_shape === 1)                 # 实心块上写字要反白
size  = base * 0.92
font  = `700 ${size}px ${FLASH_SERIF}` ; maxW = W*0.72
w0    = measureText(text).width || 1
lines = [text]
if w0 > maxW:
   size *= maxW / w0
   if size < base*0.42 and text.length > 7:      # 缩太狠就拆两行
      mid  = ceil(len/2)
      cut  = text.lastIndexOf(' ', mid) ; if cut < 3: cut = mid
      a = text.slice(0,cut).trim() ; b = text.slice(cut).trim()
      if a and b: lines = [a,b] ; size = base*0.52
longest = max(len(l) for l in lines)             # 注意：按「字符数」不是像素宽
byChars = (W*0.76 / longest) * 1.32
if size > byChars:  size = byChars
if size > base*0.55: size = base*0.55            # 死线，防止个别字体撑爆
size = max(12, size)                             # 绝对下限 12px
重新设 font = `700 ${size}px ${FLASH_SERIF}`
textAlign='center' ; textBaseline='middle'
lh = size*1.16
y0 = lines.length > 1 ? -lh*0.5 : 0
for li, ln in lines:
   y = y0 + li*lh
   if solid:
      save ; shadowColor='rgba(0,0,0,0.5)' ; shadowBlur=10
      fillStyle = rgba(accent,0.98) ; fillText(ln, 0, y) ; restore
      save ; lineJoin='round' ; lineWidth = max(1.2, size*0.02)
      strokeStyle = rgba('#ffffff',0.5) ; strokeText(ln, 0, y) ; restore
   else:
      save ; lineJoin='round'
      shadowColor = rgba(accent,0.95) ; shadowBlur = 20 + p*32
      lineWidth = max(1.6, size*0.028) ; strokeStyle = rgba(accent,0.96)
      strokeText(ln, 0, y)
      shadowBlur = 0                                  # 第二道白边不带光
      lineWidth = max(0.8, size*0.011)
      strokeStyle = rgba('#ffffff',0.46) ; strokeText(ln, 0, y) ; restore
```

**9. 底部小字（`886-899`）**

```
st     = this.stage || {}
song   = String(st.songTitle || st.emptyTitle || '').trim()
artist = String(st.songArtist || st.emptyArtist || '').trim()
foot   = song && artist ? `${song} · ${artist}` : song || artist
if foot:
   textAlign='center' ; textBaseline='middle'
   font = `500 ${max(10, H*0.021)}px ${FONT_STACK}`
   fillStyle = rgba(accent, 0.5)
   fillText(foot, W*0.5, H*0.87)
```

> 移植提示：`FoliaStage` 上**没有** `songTitle/songArtist` 字段，所以实际运行恒走 `emptyTitle/emptyArtist`（`folia.js` 只在空状态时填这两个），底部小字在正常播放时通常是空的——这是源码行为，照抄不要「修」。

### 音频驱动

| 变量 | 来源 | 映射 |
|---|---|---|
| `p = this.pulse` | `pulseLevel()`（`app.js:814-829`），0..1 | ① 背景中段黑度 `0.62+p*0.14`、`0.26+p*0.28`；② 辉光中心 alpha `0.24+p*0.26`；③ 整体缩放 `1+p*0.055`；④ `shadowBlur` 增量；⑤ 描边第二道亮度 |
| 不依赖节拍 | — | `_pickShape` 用 `activeLineIndex()`，**换形与节拍无关**（源码注释 `696` 明写「不依赖节拍」） |

### 时间驱动

| 用途 | 频率 |
|---|---|
| 缩放阻尼 | 固定系数 `0.24`（不随 dt，`dt` 恒 `1/60`） |
| 其余 | 无时间函数！`t` 只在 `_pickShape` 里记 `_shapeAt`（且后续未被使用） |

### 颜色规则

- **不使用封面调色板**（除 `_colorStep` 越界兜底）：颜色来自 `FLASH_PALETTE` 四色轮换，一句一色。
- 背景/辉光/框/字全部由 `accent`（+ `second`）派生；`second` 只出现在辉光 0.5 停。
- `mixHex(a, b, t)`（`folia-modes.js:46-51`）是按通道线性插值的 RGB 混合，`t=0.93` 表示 93% 的黑。

### 与 GDI+ 的差异点

| 源码 | GDI+ 下的替代 |
|---|---|
| `shadowBlur` + `shadowColor`（框与字，`790-791`、`799/805/813`、`871`） | GDI+ 无阴影。最接近：把形状画到临时 `Bitmap`，自己做可分离高斯模糊（对辉光用 `shadowBlur = 20..84px` 的半径，建议半径缩到 1/4 再放大），再以 `Screen`/加法方式叠回去。**或者**用「多层同心描边」近似：以 `lineWidth` 递增画 6～10 遍低 alpha 的同色描边，成本低、观感接近霓虹 |
| `strokeText`（描边字） | GDI+ **没有**描边文字：`GraphicsPath.AddString(...)` 得到字形路径，再 `Graphics.DrawPath(pen, path)`；白细边就再 `DrawPath` 一次更细的 pen（`lineWidth` 的一半左右） |
| `fillText`（实心块上的反白字） | `Graphics.FillString` 或 `FillPath` |
| `quadraticCurveTo` 圆角矩形 | `GraphicsPath.AddArc` 四个角 + `AddLine`，或 `GraphicsPath.AddRectangle` 后自算贝塞尔（`AddBezier` 二次曲线需转三次：`c1 = p0 + 2/3*(p1-p0)`） |
| `ctx.scale(_scale)` 后画字 | `Graphics.ScaleTransform(s,s)`；注意 GDI+ 的 `ScaleTransform` 会同时缩放 pen 宽度，而 canvas 的 `lineWidth` 是在当前变换下被缩放的——两者行为一致，可接受 |
| `createLinearGradient` 4 停 | `LinearGradientBrush` + `InterpolationColors.ColorBlend`（4 个 `Color` + 4 个 `position`） |
| `createRadialGradient` | `PathGradientBrush`（圆路径 + 中心色 + `SetSigmaBellShape`），三停需两层叠加 |
| `rgba(hex, a)` 工具 | `hexToRgb` + `Color.FromArgb((int)(a*255), r,g,b)` |
| `measureText` 用于排版决策 | `MeasureString` 的宽度与 canvas 有 1～3% 差异，会改变「是否拆两行」的判定。建议把 `maxW` 放宽 2%，或直接固定按字符数（`byChars`）决定 |
| `FLASH_SERIF` | Windows 上 `Georgia` 存在；`Songti SC`/`SimSun` 中文回退到宋体，与 macOS 观感不同——这是平台差异，非移植错误 |

## 6. liquid / 流影

> 一句话原理：墨绿→墨蓝对角渐变底 + 5 个 `lighter` 径向光团缓慢漂移 + 34 条三层正弦叠加的湍流细纹 + 一条更亮的主流向 + 细线取景框 + 中央多行衬线歌词（当前行逐词点亮，上下行按距离缩小变淡）。

### 入口

- 类：`folia-modes.js:907 class LiquidMode extends ModeBase`
- 构造：`folia-modes.js:908-919`，`_blobs` 五团（`910-916`）
- 取文本：`folia-modes.js:925 _currentLine()`（兜底顺序同 flash：当前行 → 首个非空行 → `emptyTitle/songTitle` → DOM `#bar-title`）
- 分词：`folia-modes.js:943 _splitWords(text)`
- 每帧：`folia-modes.js:956 draw(ctx, W, H, dt)`
- 常量：`LIQUID_SERIF = 'Georgia, "Songti SC", "SimSun", "Times New Roman", serif'`（`905`）
- `get selfEmpty() { return true; }`（`921`）

### 每一帧的完整算法（`folia-modes.js:956-1122`）

**1. 底色（`960-966`）**：对角线性渐变 `(0,0) → (W,H)`

```
0.0 → '#071c18'   (深墨绿)
0.5 → '#0a262a'   (墨蓝)
1.0 → '#051714'
```

**2. 液体光团（`968-995`）**：`lighter`，5 团

```
_blobs = [
  { x:0.22, y:0.28, r:0.62, vx: 0.031, vy: 0.019, hue:0 },
  { x:0.74, y:0.36, r:0.58, vx:-0.024, vy: 0.026, hue:1 },
  { x:0.48, y:0.72, r:0.70, vx: 0.017, vy:-0.021, hue:0 },
  { x:0.86, y:0.78, r:0.52, vx:-0.030, vy:-0.014, hue:1 },
  { x:0.10, y:0.66, r:0.56, vx: 0.022, vy:-0.028, hue:2 },
]
for i, b in _blobs:
   bx = ((b.x + sin(t*b.vx*6 + i)*0.09 + 1) % 1)          # 973 归一化坐标 + 9% 摆动
   by = ((b.y + cos(t*b.vy*5 + i*1.7)*0.09 + 1) % 1)      # 974
   r  = max(W,H) * (b.r*0.62) * (1 + p*0.10 + sin(t*0.7+i)*0.05)   # 975
   cx = bx*W ; cy = by*H
   g = radial(cx,cy,0 → cx,cy,r)
   hue 0: 0      rgba(46,168,176, 0.30 + p*0.14)
          0.45   rgba(26,108,122, 0.16)
   hue 1: 0      rgba(58,132,190, 0.24 + p*0.12)
          0.45   rgba(28,74,120, 0.14)
   hue 2: 0      rgba(96,206,190, 0.18 + p*0.10)
          0.45   rgba(38,120,118, 0.10)
   1.0 → rgba(0,0,0,0)                                   # 989 所有 hue 都补这一停
   arc(cx,cy,r) ; fill
```

**3. 湍流细纹（`997-1017`）**：34 条，三层正弦叠加

```
strokeStyle = 'rgb(150, 236, 228)'                      # 1000
bands = 34
for k in 0..33:
   depth = k / 34                                        # 1003，0..0.97
   globalAlpha = (0.105 + p*0.06) * (1 - depth*0.45)     # 1004 越深越淡
   lineWidth   = max(0.6, H*(0.0010 + depth*0.0012))     # 1005
   step = max(5, W/130)                                  # 1007 采样步长
   for x from 0 to W step '+ step':
      u = x/W
      y = H*(0.02 + depth*0.96)                          # 基线按 depth 铺满全屏
        + sin(u*(3.1 + depth*4.4) + t*0.42 + k*0.31) * H*0.045   # 大波
        + sin(u*(9.7 + depth*7.3) - t*0.29 + k*0.13) * H*0.021   # 中波，反向漂移
        + sin(u*17.2 + t*0.17 + k)                  * H*0.008   # 细纹
      moveTo/lineTo
   stroke()
```

**4. 主流向（`1018-1030`）**：一条更亮、更粗的波，给画面视觉重心

```
globalAlpha = 0.20 + p*0.16
lineWidth   = max(1.2, H*0.0030)
strokeStyle = 'rgb(178, 250, 242)'
step = max(6, W/90)
y = H*0.46
  + sin(u*4.4 + t*0.36) * H*0.085
  + sin(u*9.1 - t*0.22) * H*0.032
```

**5. 取景框（`1033-1053`）**

```
pad = min(W,H) * 0.075
strokeStyle = rgba(214,245,240, 0.34 + p*0.22)
lineWidth   = max(1, min(W,H)*0.0016)
strokeRect(pad, pad*0.9, W - 2*pad, H - 1.8*pad)        # 注意上下留白是 0.9 倍
四角标记：arm = min(W,H)*0.045
  corners = [(pad, pad*0.9, 1,1), (W-pad, pad*0.9, -1,1),
             (pad, H-pad*0.9, 1,-1), (W-pad, H-pad*0.9, -1,-1)]
  strokeStyle = rgba(255,255,255, 0.55 + p*0.3)
  每角 moveTo(cx+sx*arm, cy) → lineTo(cx,cy) → lineTo(cx, cy+sy*arm)
```

**6. 正文（`1055-1108`）**：5 行竖向堆叠（`d = -2..2`），当前行逐词点亮

```
all = this.lines
ai  = activeLineIndex()
baseSize = round(clamp(min(W*0.058, H*0.135), 16, 88))   # 1059
cy  = H*0.47
maxW = (W - pad*2) * 0.9
textBaseline='middle' ; textAlign='center'
for d in -2..2:
   idx  = ai + d
   item = 越界 ? null : all[idx]
   text = item ? trim(item.text) : ''
   if !text and d === 0: text = _currentLine()
   if !text: continue
   isCur  = (d === 0)
   shrink = isCur ? 1 : 1 - 0.20*|d|
   size   = baseSize * shrink
   font   = `600 ${size}px ${LIQUID_SERIF}`
   w0 = measureText(text).width || 1
   if w0 > maxW: size *= maxW/w0 ; 重设 font
   y = cy + d * baseSize * 1.42                           # 1077 行距以 baseSize 为准
   alpha = isCur ? 0.95 : max(0.16, 0.46 - 0.14*(|d|-1))  # 1078
   shadowColor = rgba(120,232,224, 0.26 + p*0.24)
   shadowBlur  = isCur ? 16 + p*22 : 8 + p*10
   if isCur:
      # 逐词点亮（缓存 _words / _wordT0，按 text 变化重建）
      if _wordKey !== text:
          _wordKey = text
          _words = _splitWords(text).map((w,i) => ({ w, at: i*0.055 }))
          _wordT0 = t
      words = _words.length ? _words : [{w:text, at:0}]
      gap = size * 0.30
      total = sum(measureText(w).width + gap) - gap
      elapsed = t - _wordT0
      cx = W*0.5 - total*0.5
      textAlign = 'left'                                  # 1094 逐词必须左对齐累加
      for it in words:
         wid = measureText(it.w).width
         k = clamp((elapsed - it.at) / 0.28, 0, 1)        # 1097 每词 0.28s 淡入
         fillStyle = rgba(255,255,255, 0.62 + 0.35*k)     # 1098 亮度随 k
         fillText(it.w, cx, y + (1-k)*size*0.10)          # 1099 由下往上浮 10% 字高
         cx += wid + gap
      textAlign = 'center'
   else:
      fillStyle = rgba(255,255,255, alpha)
      fillText(text, W*0.5, y)
```

`_splitWords`（`943-954`）的规则很关键：若文本含 `[\u4e00-\u9fa5]`（中文），**整句作为一个词**（否则每个字之间会空出 30% 字宽）；否则按空白分词。

**7. 右下细环（`1110-1121`）**

```
ringR   = baseSize * 0.16
ringGap = baseSize * 0.36          # 声明了但只以 *0.0 参与计算（无实际作用）
translate(W*0.5 + baseSize*1.1, cy + baseSize*1.05)
rotate(t * 0.55)
strokeStyle = rgba(150,236,228, 0.35 + p*0.3)
lineWidth   = max(1, baseSize*0.02)
arc(0,0, ringR + ringGap*0.0) ; stroke()
```

### 音频驱动

| 变量 | 来源 | 映射 |
|---|---|---|
| `p = clamp(this.pulse, 0, 1)` | `pulseLevel()` | ① 光团半径 `*(1 + p*0.10 + ...)`；② 三组颜色的 alpha `+p*0.10..0.14`；③ 细纹 alpha `(0.105 + p*0.06)`；④ 主流 alpha `0.20+p*0.16`；⑤ 取景框 `0.34+p*0.22`、四角 `0.55+p*0.3`；⑥ 歌词辉光 `0.26+p*0.24` / `16+p*22`；⑦ 细环 `0.35+p*0.3` |
| 无频谱细分 | — | 只用整体 `pulse`，**不用**任何频段 |

### 时间驱动

| 用途 | 频率/式 |
|---|---|
| 光团摆动 | `sin(t*vx*6 + i)*0.09`、`cos(t*vy*5 + i*1.7)*0.09`（`vx/vy` 约 0.02～0.03，实际频率 ≈0.1～0.18 rad/s） |
| 光团呼吸 | `sin(t*0.7 + i)*0.05` |
| 细纹漂移 | `t*0.42`（大波）、`-t*0.29`（中波）、`+t*0.17`（细纹） |
| 主流 | `t*0.36`、`-t*0.22` |
| 细环旋转 | `t*0.55` |
| 逐词点亮 | `elapsed = t - _wordT0`，词间延迟 `0.055s`，单词淡入 `0.28s` |

### 颜色规则

- **完全硬编码**，不使用 `accent/secondary`。三组色调分别是青（46,168,176）、蓝（58,132,190）、薄荷（96,206,190）。
- 文字恒白，只用 alpha 区分主次（当前 0.95 / 上下 0.46→0.16）。
- 装饰（细纹/主流/框/环）恒 `rgb(150,236,228)` / `rgb(178,250,242)` / `rgba(214,245,240,·)` 白色系。

### 与 GDI+ 的差异点

| 源码 | GDI+ 下的替代 |
|---|---|
| `globalCompositeOperation='lighter'`（5 个光团，`970`） | 自写加法合成（同 §3）。这里只有 5 个两层渐变的圆，也可以退一步：用 `PathGradientBrush` 画到 `Bitmap` 后 `LockBits` 手动加。**不要**用 `SourceOver` 叠，光团交界会变脏 |
| `createRadialGradient` 5× | `PathGradientBrush` + `SetSigmaBellShape`；两停渐变的 0.45 位置用 `InterpolationColors` 精确给 |
| `34 条 × (W/max(5,W/130)+1) 个点的折线` | `Graphics.DrawLines(pen, PointF[])`，点数与源码一致（1080p 时 `step = 1920/130 ≈ 14.8`，每条约 `1920/14.8 + 1 ≈ 131` 点）。**不要**用 `DrawCurve`（会做平滑插值，改了形状） |
| `globalAlpha` 逐条设置 | GDI+ 无全局 alpha：改成给每条线单独的 `Pen`，`Color.FromArgb((int)(alpha*255), r,g,b)`。线宽/alpha 每条都不同，正好不需要离屏 |
| `shadowBlur` 文字辉光（`1079-1080`） | 同 §5：`GraphicsPath.AddString` + 模糊副本，或多遍描边近似 |
| `fillText` 逐词 + `textAlign='left'` 累加 | `MeasureString` 逐词测量后 `DrawString`，注意 `StringFormat.GenericTypographic` 去掉默认留白，否则词间距 `gap = size*0.30` 会偏大 |
| `ctx.rotate(t*0.55)` + `arc` | `Graphics.TranslateTransform` + `RotateTransform` + `DrawEllipse` |
| `measureText(text).width` 决定是否缩字号 | 同 §5，`MeasureString` 与 canvas 有微小差异，建议 `maxW` 放宽 2% |

---

## 频谱分析（`AnalyserNode` 完整链路）

这一节回答「音频数据从哪来、怎么变成 `bands[]` / `onset` / `kick` / `pulse`」。两条链路互不相干，**各模式消费的变量不同**（见 §7.6 对照表）。

## 7.1 音频图（`app.js`）

```
<audio> → MediaElementSource → EQ(bands[0]) → preGain → AnalyserNode → destination
```

- 创建于 `app.js:455-469`。
- **`analyser.fftSize = 2048`**（`app.js:456` 附近）。
- **`analyser.smoothingTimeConstant = 0.76`**（`app.js:457` 附近）。
- 源码**没有**设置 `minDecibels / maxDecibels`，因此取 WebAudio 默认值 **`minDecibels = -100`、`maxDecibels = -30`**（这是 `getByteFrequencyData` 的映射区间，C# 复刻时要用到）。
- 同一个 `analyser` 被两处消费：`viz.attachAnalyser(analyser)`（`glviz2.js:561`）与 `pulseLevel()`（`app.js:814`）。

## 7.2 `glviz2.js` 的取数（`attachAnalyser`，`:561-567`）

```js
attachAnalyser(analyser) {
  this._freq = new Uint8Array(analyser.frequencyBinCount);   // fftSize/2 = 1024
  this._wave = new Uint8Array(analyser.fftSize);             // 2048
  ...
}
```

- `frequencyBinCount = fftSize/2 = 1024` 个频率 bin，每个 bin 宽 `sampleRate/fftSize`。
- `44.1kHz` 采样率下：**每 bin ≈ 21.53Hz**，bin `k` 中心频率 = `k * 21.53`。
- `getByteFrequencyData(freq)` 返回的是 **0..255 的字节**，它已经包含：Blackman 窗 → FFT → 幅度 → dB → 按 `[-100, -30]` 线性映射 → 按 `smoothingTimeConstant` 在 dB 域做平滑。**这些都在浏览器内部，源码里看不到**，但是 C# 要等价复刻就必须自己实现（见 §7.7）。

## 7.3 频段划分（`_bandRange`，`:569-574`）

```js
_bandRange(lo, hi) {
  const hz = this._sr / this._analyser.fftSize;         // 44100/2048 ≈ 21.53
  return [
    Math.max(1, Math.floor(lo / hz)),
    Math.min(this._freq.length - 1, Math.ceil(hi / hz)),
  ];
}
```

- 下限夹到 **1** 而不是 0：**跳过 DC bin**。
- 上限夹到 `1024-1 = 1023`。
- 返回的是**闭区间** `[loBin, hiBin]`，后面按 `i = lo..hi` 求均方根。
- 8 个频段及其「归一化指数」（`:597-598`）：

| 段号 | 频率范围 (Hz) | bin 范围（44.1kHz，`hz=21.533`） | 指数 `exps[b]` | 语义 |
|---|---|---|---|---|
| 0 | 38 – 74 | 1 – 4 | 0.78 | 超低频（sub） |
| 1 | 52 – 165 | 2 – 8 | 0.78 | 低频（bass，**鼓点判定用这条**） |
| 2 | 165 – 420 | 7 – 20 | 0.86 | 低中频 |
| 3 | 420 – 2600 | 19 – 121 | 0.86 | 中频（人声/主旋律） |
| 4 | 2600 – 6200 | 120 – 288 | 0.88 | 中高频 |
| 5 | 6200 – 9000 | 287 – 418 | 0.92 | 高频 |
| 6 | 9000 – 14000 | 417 – 651 | 0.92 | 高频（bars 细针用） |
| 7 | 14000 – 16000 | 650 – 744 | 0.94 | 超高（接近 0，装饰性） |

> 注意：段 0 与段 1 **重叠**（52–74Hz），段 5/6/7 在多数压缩音频上能量很低。这是源码原样，不要"修正"。

## 7.4 每帧能量计算（`_updateAudio(dt)`，`:576-627`）—— 逐行伪代码

```
# ---------- A. 时域 RMS（整个 2048 点波形）----------
rms = sqrt( mean( ((wave[i] - 128) / 128)^2 for i in 0..2047 ) )      # 599-604

# ---------- B. 八个频段 ----------
for b in 0..7:
    (lo, hi) = _bandRange(ranges[b][0], ranges[b][1])
    sum = 0
    for i in lo..hi: sum += freq[i]^2
    raw = sqrt(sum / (hi - lo + 1)) / 255                              # 606-612 先均方根再归一化
    # 各个频段自己的历史峰值（自动增益）
    peaks[b] = max(peaks[b] * 0.993, raw, 0.02)                        # 613 每帧衰减 0.7%
    norm  = min(1, pow(raw / (peaks[b] * 0.70), exps[b]))              # 614 峰值 70% 处就满量程
    target = norm * 0.85                                               # 615 留 15% 余量
    k = 1 - exp(-dt * 14)                                              # 616 一阶低通，τ≈71ms
    smooth[b] += (target - smooth[b]) * k
    bands[b] = smooth[b]                                               # 617 对外输出

# ---------- C. onset（低频起音）与包络 ----------
onset  = max(0, bands[1] - prevBass)                                   # 618 低频的「正向差分」
prevBass = bands[1]
energy = min(1, rms * 3.2)                                             # 619 全频能量

if onset > 0.10 and bands[1] > 0.30:                                   # 620 双门限
    beat = 1
    kick = min(1.4, kick + 0.85)                                       # 621 kick 可累积到 1.4
beat *= exp(-dt * 6.5)                                                 # 623 半衰期 ≈107ms
kick *= exp(-dt * 4.2)                                                 # 624 半衰期 ≈165ms
```

**暂停 / 静音分支**（`:586-593`，`if (!this._playing || !this._analyser)`）：

```
for b in 0..7: smooth[b] += (0 - smooth[b]) * 0.15   # 每帧衰减 15%，不是直接清零
beat *= exp(-dt * 6) ; kick *= exp(-dt * 5)
bands = smooth ; onset = 0 ; energy = 0
```

`peaks[]` 在这条分支里**不更新**，所以恢复播放时能立刻回到「正常响度」（这是好处也是坑：长时间暂停后 `peaks` 保留旧值，若换歌响度差异大，前几帧会偏小）。

## 7.5 `beatLevel`（一个独立于 `bands` 的鼓点量，`:912-922`）

```js
// 在 _render() 里，每次渲染现算
let sum = 0, n = Math.min(24, this._freq.length);
for (let i = 0; i < n; i += 1) sum += this._freq[i];   // 直接用原始字节，不经过 peaks/smooth
const beatLevel = Math.min(1, sum / n / 170);          // 170 ≈ 满量程的 2/3
```

- 用**前 24 个 bin**（0–516Hz，注意含 DC bin 0），均值除以 **170** 夹到 1。
- 这是 `bars` 模式 `uBeat` 的来源（`glviz2.js:1026`），与 `_updateAudio` 的 `beat` **不是同一个量**：`beatLevel` 不衰减、不门限、跟随更快，所以地形颜色闪得比涟漪触发更灵敏。

## 7.6 `pulseLevel()`（歌词模式用的「节拍」，`app.js:814-829`）

```js
// 每帧调用
let sum = 0, n = Math.min(14, freq.length);            // 14 个 bin ≈ 0–300Hz
for (let i = 0; i < n; i += 1) sum += freq[i];
const bass = sum / n / 255;                            // 0..1
const now  = performance.now();
if (bass > 0.45 && now - lastPulseBeat > 240) lastPulseBeat = now;   // 240ms 不应期
const beatAge = (now - lastPulseBeat) / 240;           // 0..1+
const beat    = Math.max(0, 1 - beatAge);              // 线性衰减
const target  = Math.min(1, bass * 1.3 + beat * 0.55);
pulseSmooth  += (target - pulseSmooth) * 0.35;         // 固定系数 0.35（不是 dt 公式）
return audio.paused ? pulseSmooth * 0.6 : pulseSmooth;
```

- **平滑系数 0.35**，一帧一次，`dt` 恒为 60fps 的 1/60 → 时间常数 ≈ 2.8 帧 ≈ 46ms。
- **不应期 240ms**：最多 4.2 次/秒，对应 250BPM 以上的鼓点会被吃掉。
- `tickPulse`（`app.js:855` 附近）另有一个 `gain`：`strong 1.35 / weak 0.75`，作用在返回值上供 UI 用。
- **四个歌词模式只用这个 `pulse`，完全不用 8 段频谱**。这是移植时的重要结论：GDI+ 侧只要复刻 14-bin 均值 + 门限 + 一阶平滑即可让 nebbia/diorama/flash/liquid 跑起来。

## 7.7 C# 侧如何等价复刻 `getByteFrequencyData`

GDI+ 项目里没有 WebAudio，需要自己从 PCM 算。按源码依赖的参数，必须做到：

1. **取 PCM**：`audio.currentTime` 对应位置的最近 2048 个采样（建议环形缓冲，每次渲染 `t` 前进 ~1/60s，取最新窗口）。
2. **加窗**：WebAudio 规范用 **Blackman 窗**：`w[n] = 0.42 - 0.5*cos(2πn/N) + 0.08*cos(4πn/N)`，`N = 2048`。
3. **FFT**：取 `|X[k]|`，`k = 0..1023`。
4. **转 dB 并映射到 0..255**：`db = 20*log10(|X[k]| / N)`（幅度归一化），`byte = round(255 * clamp((db - (-100)) / ((-30) - (-100)), 0, 1))`。
5. **dB 域平滑**：`smoothed[k] = 0.76*prev[k] + 0.24*new[k]`（`smoothingTimeConstant=0.76`，要在**转字节之前**做）。
6. **波形字节**（`_wave`，2048 点）：`wave[i] = round(clamp(sample[i], -1, 1) * 128 + 128)`——注意源码 RMS 用的是 `(v-128)/128`，两边必须一致，否则 `energy = rms*3.2` 的刻度会偏。

> 如果不想自己写 FFT，也可以用现成库（NAudio / NWaves / FFTW），但**第 4 步的 dB 归一化与第 5 步的平滑必须在 dB 域做**，否则 `peaks*0.70` 的自适应增益会失准，`bars` 的柱高与 `cover` 的起伏幅度会明显不对。

## 7.8 变量消费对照表（移植时的接线图）

| 变量 | 产生处 | 消费者 |
|---|---|---|
| `bands[0]` | `glviz2.js:576-627` | `bars` 中央柱 `uB0*7.0*core` |
| `bands[1]` | 同上 | `cover` 大起伏 `uBass*0.42`；`bars uB1`；`onset` 的分子 |
| `bands[2]` | 同上 | `bars uB2*3.4` |
| `bands[3]` | 同上 | `cover` 丝绸主起伏 `uMid`；`bars` 细针 `uB3+uB4` |
| `bands[4]` | 同上 | `bars` 细针 |
| `bands[5]`,`bands[6]` | 同上 | `bars` 白色高频环触发（`>0.52 / >0.56` 且 `random<0.55`）；`cover uTreble` = `bands[6]` |
| `bands[7]` | 同上 | **无人使用** |
| `onset` | `:618` | `cover` 涟漪触发（`>0.12`）；`bars` 冷色环触发（`kick>0.58` 用 kick） |
| `kick` | `:621` | `bars` 冷色环（`kick>0.58`）；`bars uKick` |
| `beat` | `:621` | `cover` 未直接用；主要供内部 |
| `beatLevel` | `:912-922` | `bars uBeat`（颜色闪） |
| `energy` | `:619` | `FS_BG` 背景 glow `+energy*0.06` |
| `rms` | `:599-604` | 只用于 `energy` |
| `pulse` | `app.js:814-829` | **四个歌词模式全部**（`nebbia` 雾浓度、`diorama` 不用、`flash` 缩放/辉光/描边、`liquid` 所有 alpha 与半径） |

> 注意 `diorama`（2D 版）是唯一**完全不看音频**的模式，只受 `playing` 与 `time` 驱动。

---

# 第四部分：附录与移植结论

## 8. 附录：`folia-gl.js`（diorama 的 WebGL2 版本）

- 文件：`folia-gl.js`（1136 行）。
- 工厂：`folia-gl.js:1124 createGLMode(name, stage)` —— 开头就是 `if (name !== 'diorama') return null;`（`1124-1126`），注释解释「雾笺的 GL 合成没调通，先走 2D」。
- 包装类：`folia-gl.js:1041 class GLMode`，`draw()` 只是把 `ctx/W/H/dt` 转给 `scene.render(...)`。
- 声明：`folia-gl.js:1136 const FOLIA_GL_MODES = ['diorama', 'nebbia']` —— **只是声明**，`nebbia` 并没有真正实现 GL 版本。
- 场景实现：`folia-gl.js:384 class DioramaScene`，与 §4 的 Canvas2D 版**视觉接近但参数不同**：

| 参数 | `folia-modes.js` 2D 版 | `folia-gl.js` GL 版（`DioramaScene`） |
|---|---|---|
| 行间距 `step` | `8`（`folia-modes.js:161`） | `7.4` |
| 当前行距离 `heroDist` | `5.2` | `5.8` |
| 视场角 | `58°`（`f = H*0.9/tan(29°)`） | `42°` |
| 文字光栅化 | 每条歌词一张 `w×h` canvas，缓存 26 条 | 图集 1024×1024，8 个 slot |
| 纵深点云 | 576 个 | 520 个 |
| 相机摆动 | `sway=sin(t*0.21)*0.5`、`lift=sin(t*0.17+1.1)*0.32`、平滑 `1-exp(-dt*2.2)` | `orbit=sin(t*0.31)*1.7+sin(t*0.13+0.7)*0.9`、`rise=sin(t*0.23+2.0)*0.6`、`breathe=sin(t*0.17)*1.15`、`roll=sin(t*0.11+1.3)*0.055`、位置平滑 `1-exp(-7.5*dt)` |
| 景深 | 无 | half-res DOF：blur `1.6 → 2.4`，`uDofAmount = 0.55` |
| 泛光 | 无（只有 drop-shadow） | quarter-res bloom：blur `2.2 → 3.4` |
| 雾 | 屏幕底部线性渐变 | 场景内 fog `10 → 40` |
| 远近透明度 | `depth<2` 溶解 / `>32` 淡出 / 中间按 `1-(depth-4)/30` | `hero 1.0 / rel<0 → 0.32 / rel==1 → 0.62 / 其它 0.34` |
| 辉光强度 | `drop-shadow 18px` | `glow: hero 1.0，其它 0.28` |
| 世界宽度 | `min(6.4, W*(isActive?0.82:0.62)/perUnitPx)` | `hero 6.3，其它 5.5` |

**移植建议**：C# + GDI+ 没有 GPU 着色器，直接实现 §4 的 Canvas2D 版即可，**不要**试图照搬 `folia-gl.js`——它需要的双 pass（DOF/bloom）在 CPU 上代价远超收益。若将来切到 `Vortice.Windows`/`SharpDX`，再回来照 `DioramaScene` 的 shader 逐段翻译。

## 9. 移植难点与建议顺序

### 9.1 两个最需要注意的难点

**难点一：加法混合（`lighter` / `blendFunc(ONE,ONE)`）+ 所有"模糊/辉光"都没有 GDI+ 等价物。**
这是全局性问题，不是某个模式的问题：

- `cover` 的第二遍粒子绘制（`glviz2.js:1001`）是纯加法；
- `nebbia` 用了 **6 次** `lighter` + 4 次 `filter: blur` + 1 次 `destination-in`；
- `diorama` 的点云、`liquid` 的 5 个光团、`flash`/`diorama`/`liquid` 的 `shadowBlur`/`drop-shadow` 全都是同类需求。

GDI+ 的 `Graphics` 只有 `SourceOver` 一种合成，**没有全局 alpha，也没有任何滤镜**。最稳妥的做法是**先写一个小的「软件合成层」**：

```csharp
// 建议的公共设施（先做这一步，后面五个模式全部复用）
sealed class Layer : IDisposable {           // 一张 ARGB32 的 Bitmap + 像素访问
    public void Clear(uint argb);
    public void AddPixel(int x, int y, uint src);          // lighter: dst = min(255, dst + src)
    public void AlphaComposite(Bitmap src, byte alpha);    // 等价 globalAlpha + source-over
    public void MaskBy(Bitmap mask);                       // 等价 destination-in
    public void BoxBlur(int radius);                       // 3 次盒式 ≈ 高斯
    public void DrawTo(Graphics g);
}
```

所有模式都在 `Layer` 上画，最后一帧 `DrawTo`。这样 `lighter`、`globalAlpha`、`destination-in`、`blur` 四个缺失能力一次性补齐，且只在 CPU 上做一次。

**难点二：`cover`/`bars` 的 GLSL 数学必须在 CPU 逐点重算，且 `snoise` 不可替代。**
- `cover` 默认 **7744 个点 × 2 遍**，每点要算：12 个涟漪（含 `exp`）+ 4 次 `snoise`（3D simplex，每次 ≈ 60 次浮点运算）+ 透视；
- `bars` 是 **4096 个立方体 × 36 顶点**，需要自写 Z 排序（GDI+ 无深度缓冲）；
- `snoise` 必须**逐行翻译 Ashima 实现**（`glviz2.js:90-131`）：`mod289 / permute / taylorInvSqrt / snoise` 四个函数，`vec4` 用自定义 `float4` 结构。换成 `Math.Sin` 叠加噪声，丝绸形态与地形轮廓会完全变样，这就不是"移植"而是"重画"了。

结论：`cover`/`bars` 建议在 C# 里做成**逐点计算 + 预渲染点精灵/多边形**的 CPU 渲染器，并预留 `unsafe` 的 `LockBits` 直接写像素（比 `Graphics.FillEllipse` 快一个数量级）。

### 9.2 另外三个容易踩的坑

1. **`dt` 恒为 `1/60`**：`folia.js:963` 给模式传的是写死的 `1/60`，不是真实帧间隔。C# 若用真实 `dt`，所有阻尼（`1-exp(-dt*k)`）与固定系数（`0.24`、`0.35`）的速度都会变。**建议 C# 也固定 `dt = 1.0/60`**，与浏览器行为对齐。
2. **坐标是 CSS 像素，不是物理像素**：`folia.js:946` 先 `ctx.setTransform(dpr,0,0,dpr,0,0)`，模式收到的 `W/H` 都是 CSS 像素；而 `nebbia`/`flash`/`liquid` 的离屏缓冲才乘 `dpr`。GDI+ 侧应统一按 DIP 设计，最后用 `Graphics.ScaleTransform(dpr,dpr)` 或直接以 CSS 尺寸建立 `Bitmap` 再缩放输出。
3. **字形测量差异会改变排版判定**：`flash` 用 `measureText` 决定「是否拆两行」「字号多大」，`liquid` 用 `measureText` 决定逐词间距。GDI+ 的 `MeasureString` 默认带 1/6 em 留白，必须用 `StringFormat.GenericTypographic`，否则文字会突然缩成两行或词距拉开。

### 9.3 建议实现顺序

1. `Layer` 软件合成层（`lighter` / `globalAlpha` / `destination-in` / `box blur` / 径向 sprite 缓存）。
2. `diorama`（结构最简单：投影 + 三点仿射 + 点云 + 雾，且不依赖音频）。
3. `liquid`（纯 2D 渐变 + 正弦曲线 + 文字排版，无 `destination-in`）。
4. `flash`（去掉阴影后就是渐变 + 路径描边 + 文字，可先上「多遍描边」近似）。
5. `nebbia`（最复杂：离屏 + 模糊 + 遮罩 + 加法合成，依赖第 1 步的全部能力）。
6. `cover` / `bars`（CPU 版 GLSL：先移植 `snoise` 与 §9.1 的逐点管线，再对齐点大小/颜色/两遍混合）。


