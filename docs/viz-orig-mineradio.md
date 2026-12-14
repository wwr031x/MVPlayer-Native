# 原版 Mineradio 可视化模式移植规格（C# / GDI+ 版）

> 本文只描述 **GitHub 源码里真实存在** 的实现，逐条给出 `文件:行号`。凡是原仓库没有的，明确写「源码未实现」。
>
> 取证来源与版本锚点：
> - 主仓库 `XxHuberrr/Mineradio-paused`，commit `649c787`（zipball 下载，本地解压根为 `paused-src/XxHuberrr-Mineradio-paused-649c787/`）。下文所有路径都相对于该根的 `public/` 目录。
> - 参考仓库 `moli-lihuashi/Mineradio-Vision`（在维护的 fork）。该 fork 的 `public/` 下已无 `js/` 与 `index.html`，可视化被重构成 `public/folia-mods/{hanabi,machi}/` 的 Pixi/Machi 插件，另加 `native/mineradio-bpm/src/` 原生节拍分析，**与 paused 的渲染代码不是同一套**。本文的主线规格一律以 paused 为准；fork 只用于确认「模式名与设计意图没有变」。
>
> 全文中文，代码标识符、shader 变量名、魔数保持原样。

---

## 0. 渲染栈总览（读下面每一节前必须先看）

### 0.1 不是 WebGL 引擎文件，是 three.js r128 + 单个 ShaderMaterial

原仓库没有 `glviz2.js` / `viz.js` 之类的手写 WebGL 引擎。真正的渲染全部基于 `public/vendor/three.r128.min.js`（603,445 B，r128）里的 `THREE.Points` + `THREE.ShaderMaterial`。

模式 0/1/2/3/4/5/9/10/11/12 是 **同一个顶点着色器里的 10 个 `uPreset` 分支**：

- 顶点着色器 `vs`：`public/js/modules/02-visual/00-pointer-cover-particles.js:376-977`
- 片元着色器 `fs`：`public/js/modules/02-visual/00-pointer-cover-particles.js:980-1008`
- 分支入口：`00-pointer-cover-particles.js:509`（`if (uPreset < 0.5)`）到 `:848`（`else { /* preset 12 */ }` 结束）
- 材质：`00-pointer-cover-particles.js:1010-1013`，`transparent: true, depthWrite: false, blending: THREE.NormalBlending`

另有第二套完全相同的几何体 + 放大版着色器，做「辉光」副本：

- `bloomVs` / `bloomFs`：`00-pointer-cover-particles.js:1015-1043`
- 材质：`00-pointer-cover-particles.js:1044-1047`，`blending: THREE.AdditiveBlending, depthTest: false`
- 两个 Points 的渲染顺序：`bloomParticles.renderOrder = 0`、`particles.renderOrder = 1`（`:1050`、`:1054`）

模式 6（安魂/SKULL）由 `01-float-skull-backcover.js` 的独立 `THREE.Points` 接管（`01-float-skull-backcover.js:261-525`）。
模式 7（音域回响 Sonic-Topography）由 `public/sonic-topography-preset.js` 的 `THREE.InstancedMesh` 场景接管（`:609-647`）。
模式 8（音域回响 Wallpaper Engine）是 **iframe 桥接**，渲染代码不在主仓库 JS 里（见 §8）。

### 0.2 粒子网格：GRID_X × GRID_X

- `PLANE_SIZE = 4.8`：`00-pointer-cover-particles.js:218`
- `RIPPLE_MAX = 12`：`:219`
- `GRID_X = coverParticleGridForResolution(fx.coverResolution)`，`GRID_Y = GRID_X`：`:221-222`
- 网格函数：`public/js/modules/02-visual/04-visual-settings-persistence.js:72-78`

```js
function coverParticleGridForResolution(v) {
  var grid = Math.round(118 * normalizeCoverResolution(v));
  grid = Math.max(88, Math.min(183, grid));
  return grid % 2 ? grid : grid + 1;   // 强制奇数
}
```

默认 `coverResolution = 1.55`（`public/js/modules/00-state/04-fx-defaults.js`，`coverResolution: 1.55`）→ `round(118*1.55)=183` → **GRID=183，PCOUNT=183²=33489**。
下限 88（7744 点），上限 183（33489 点）。

几何体构建：`00-pointer-cover-particles.js:228-256`

```
texelStep = 1/grid
for i in 0..grid²-1:
  gx = i % grid; gy = i / grid
  u  = (gx+0.5)*texelStep;  v = (gy+0.5)*texelStep   // aUv：纹素中心
  px = gx/(grid-1);         py = gy/(grid-1)
  position = ((px-0.5)*4.8, (py-0.5)*4.8, 0)          // 即 ±2.4 的平面
  aRand[i] = Math.random()                            // 每粒子固定随机数，0..1
```

`aRand` 是全局唯一随机源，所有 shader 里的 `hash11(aRand*…)` 都由它派生（`:245`）。

### 0.3 两张贴图决定一切颜色

1. **圆点纹理 `uDotTex`**：`00-pointer-cover-particles.js:197-210`，64×64 canvas，`createRadialGradient(32,32,0, 32,32,31)`，四个色标：

   | offset | 颜色 |
   |---|---|
   | 0.00 | `rgba(255,255,255,0.96)` |
   | 0.42 | `rgba(255,255,255,0.78)` |
   | 0.72 | `rgba(255,255,255,0.22)` |
   | 1.00 | `rgba(255,255,255,0)` |

   过滤 `LinearFilter`。这就是「粒子长什么样」的全部规格 —— 一个没有外发光的柔和圆点。

2. **封面/边缘纹理 `uCoverTex` / `uEdgeTex`**：`coverEdgeTex` 的通道约定见 `00-pointer-cover-particles.js:303` 注释：`R=depth, G=edge, B=fg-mask, A=lum`。着色器里 `:486-490` 明确读出 `depthVal=edge.r; edgeVal=edge.g; fgMask=edge.b; lumVal=edge.a`。

### 0.4 每个分支都共享的前 30 行（必须先算）

`00-pointer-cover-particles.js:478-503`

```glsl
float t = uTime * uSpeed;
vec3 newCol  = texture2D(uCoverTex,     safeCoverUv(aUv)).rgb;
vec3 prevCol = texture2D(uPrevCoverTex, safeCoverUv(aUv)).rgb;
vec3 coverColor = mix(prevCol, newCol, clamp(uColorMixT,0,1));   // 切歌渐变
vec4 edge = texture2D(uEdgeTex, safeCoverUv(aUv));
float depthVal = edge.r; float edgeVal = edge.g;
float fgMask = edge.b;   float lumVal = edge.a;

vec3 defaultColor = mix(
  vec3(0.36,0.28,0.72),
  mix(vec3(0.85,0.55,0.95), vec3(0.45,0.78,0.95), aUv.x),
  aUv.y);
vColor = mix(defaultColor, coverColor, uHasCover);
vAlpha = 1.0;
float K = uIntensity * 1.6;        // 滑块 1.0 → K=1.6
```

`safeCoverUv` = `clamp(uv, 0.0012, 0.9988)`（`:434-436`）。`K` 是所有音频位移的总增益。

### 0.5 分支之后还有一段公共后处理（决定亮度/边缘/描边）

`00-pointer-cover-particles.js:899-925`

```glsl
float vinylHiResGuard = smoothstep(1.08,1.55,uCoverRes) * step(3.5,uPreset) * (1.0-step(4.5,uPreset));
float edgeBoost  = uEdgeEnabled * edgeVal * mix(1.0, 0.42, vinylHiResGuard);
vSourceLum = dot(max(vColor,0.0), vec3(0.299,0.587,0.114));
float blackParticleGuard = 1.0 - smoothstep(0.025, 0.115, vSourceLum);
vEdgeBoost = edgeBoost * (uPreset>3.5 ? 0.22 : 1.0) * (1.0-blackParticleGuard);
vColor = pow(max(vColor,0.0), vec3(1.0/max(0.35,uColorBoost)));      // uColorBoost 默认 1.10
float edgeColorMix = edgeBoost * (uPreset>3.5 ? 0.20 : 0.50) * (1.0-blackParticleGuard);
vColor = mix(vColor, vColor+vec3(0.20), edgeColorMix);
float tintLum = max(max(vColor.r,vColor.g),vColor.b);
vec3 tintedColor = uTintColor * max(0.24, tintLum*1.12);
vColor = mix(vColor, tintedColor, clamp(uTintStrength,0,1)*(1.0-blackParticleGuard));
vBright = 0.82 + maxRippleAmp*0.55 + uBass*0.10 + edgeBoost*0.30 + uEnergy*0.05 + uBurstAmt*0.40;
if (uPreset > 4.5) { vBright = 0.94 + maxRippleAmp*0.34 + uBass*0.020 + uEnergy*0.026 + uBurstAmt*0.025;
                     if (uPreset > 8.5) vBright = 0.86 + maxRippleAmp*0.52 + uEnergy*0.045 + uBeat*0.055; }
else if (uPreset > 3.5) vBright = 0.94 + maxRippleAmp*0.64 + uBass*0.08 + edgeBoost*0.12 + uEnergy*0.05 + uBeat*0.16 + uBurstAmt*0.16;
vRipple = clamp(maxRippleAmp*1.5, 0.0, 1.0);
if (uHasDepth > 0.5 && uPreset < 0.5) { float bgMul = mix(1.0,0.55, uBgFade*(1.0-fgMask)); vBright *= bgMul; }
vBright += uGestureGrip*0.22;
```

**GDI+ 移植要点**：`vBright` 是每条粒子的亮度乘子，喂给片元 `col = vColor*vBright`。`pow(...,1/uColorBoost)` 是 gamma 提亮；`uTintColor` 默认 `#9db8cf`，`uTintStrength` 默认 0。

### 0.6 片元着色器（所有分支共用，20 行）

`00-pointer-cover-particles.js:987-1007`

```glsl
vec4 tex = texture2D(uDotTex, gl_PointCoord);
if (tex.a < 0.02) discard;
vec3 col = vColor * vBright;
col = mix(col, col*1.3 + vec3(0.05), vEdgeBoost*0.35);   // 边缘提亮
col = mix(col, col*1.2, vRipple*0.4);                    // 涟漪提亮
float keepBlack = 1.0 - smoothstep(0.025,0.115,vSourceLum);
float nonBlack  = 1.0 - keepBlack;
float dotDist = length(gl_PointCoord-0.5)*2.0;
float readableRim = smoothstep(0.44,0.94,dotDist) * (1-smoothstep(0.94,1.08,dotDist)) * tex.a;
float outLum = dot(col, vec3(0.299,0.587,0.114));
float lightParticle = smoothstep(0.50,0.82,outLum) * nonBlack;
float darkParticle  = (1-smoothstep(0.20,0.50,outLum)) * nonBlack;
if (uBackdropAdapt > 0.001) {                            // 默认 0.72
  col = mix(col, vec3(0.0), readableRim*lightParticle*(0.38 + uBackdropAdapt*0.30));
  col = mix(col, vec3(1.0), readableRim*darkParticle *(0.20 + uBackdropAdapt*0.12));
}
col = clamp(col, 0.0, 1.6);
gl_FragColor = vec4(col, tex.a * uAlpha * uParticleDim * vAlpha);
```

`uBackdropAdapt` 这一段是「亮背景上给粒子描暗环、暗背景上给粒子描亮环」的抗糊化处理（`uBackdropAdapt` 默认 `0.72`：`00-pointer-cover-particles.js:367`）。

### 0.7 辉光副本（`uBloomStrength` / `uBloomSize`）

`00-pointer-cover-particles.js:1015-1043`，做法是字符串替换顶点着色器里的两处：

```js
bloomVs = vs
  .replace('uniform float uMouseActive, uPixel, uColorMixT, uLoading;',
           'uniform float uMouseActive, uPixel, uColorMixT, uLoading, uBloomSize;')
  .replace('gl_PointSize = sz * uPixel * uPointScale;',
           'gl_PointSize = sz * uPixel * uPointScale * uBloomSize;');
```

`uBloomSize` 默认 `2.65`（`:345`），`uBloomStrength` 默认 `0.62`（`:344`）。辉光片元把 `tex.a` 平方（`float soft = tex.a*tex.a;`），颜色乘 `(0.55 + vBright*0.62)`，alpha 再乘 `uBloomStrength * pulse * 0.55`，其中 `pulse = 1.0 + vRipple*0.65`（`:1028-1041`）。

### 0.8 每帧驱动顺序（主循环）

`public/js/modules/11-main-loop.js:346-703`。与可视化有关的关键片段：

- 音频分析：`:349-534`（详见 §13）
- 写 uniform：`:578-582`

```js
uniforms.uBass.value   = bass;
uniforms.uMid.value    = mid;
uniforms.uTreble.value = treble;
uniforms.uBeat.value   = beatPulse;
uniforms.uEnergy.value = audioEnergy;
```

- 留声机自转：`:572-574`

```js
var vinylSpeedMul = isFinite(fx.speed) ? Math.max(0.05, fx.speed) : 1;
var vinylSpinSpeed = (0.40 + smoothBass * 0.09) * vinylSpeedMul;
uniforms.uVinylSpin.value = (uniforms.uVinylSpin.value + dt * vinylSpinSpeed) % (Math.PI*2);
```

- `uParticleDim`（预设级压低粒子）：`:587-590`，SKULL 时目标 `0.58`，sonic 两个模式 `0.82`，其余 `1`
- `uBurstAmt *= 0.90`：`:594`（切预设的短促提亮，逐帧衰减 10%）
- 可见性总开关：`:629-632`

```js
particles.visible = !skullPresetActive && !workshopPresetActive && !presetStarRiverMuted;
if (bloomParticles) bloomParticles.visible = ... && fx.bloom && fx.bloomStrength > 0.01;
```

---

## 1. 模式清单表

`public/js/modules/07-fx/00-preset-archive-data.js:2-16` 定义了 13 项 `presetMeta`，数组下标就是 `fx.preset` 的取值。`presetDisplayOrder`（同文件 `:32`）只是 UI 排序：`[0, 9, 10, 11, 12, 6, 7, 8, 5, 4, 2, 1, 3]`。

| 模式 id | 名称（源码原文） | 源码文件:行号 | 一句话观感 | Canvas2D/WebGL |
|---|---|---|---|---|
| `0` | emily专辑封面（封面粒子 · 快速入场） | `02-visual/00-pointer-cover-particles.js:505-525`（分支 `:509`） | 封面图被离散成丝状粒子面，中频让它起伏、低频让它呼吸，形成「丝绸」 | WebGL（顶点着色器） |
| `1` | 滚筒（隧道 · 沉浸感） | 同上 `:527-553`（分支 `:530`） | 封面卷成一根缓慢自旋的圆筒隧道，从远处流来 | WebGL |
| `2` | 星球（星球 · 雕塑感） | 同上 `:555-574`（分支 `:559`） | 封面贴到球面，treble 让表面起刺、bass 让球膨胀，整体自转 | WebGL |
| `3` | 虚空（无粒子 · 自定义背景） | 同上 `:576-584`（分支 `:579`） | 粒子全部移到 z=-90 且 alpha=0，画面只剩背景 | WebGL（实际不画） |
| `4` | 唱片（唱片 · 圆形封面） | 同上 `:586-647`（分支 `:591`） | 中央圆封面 + 外圈黑胶纹 + 完整白色边缘环，持续旋转 | WebGL |
| `5` | 星河（壁纸粒子 · 音乐律动） | 同上 `:649-723`（分支 `:654`，与 6/7/8 共享阈值但被接管） | 极光带 + 纵深星尘的分层壁纸，缓慢横向流动 | WebGL |
| `6` | 安魂（骷髅·YUI7W） | `02-visual/01-float-skull-backcover.js:261-525` + 每帧 `:633-681` | 十几万点构成的骷髅点云，随低频开合下颌、随 beat 闪光 | WebGL |
| `7` | 音域回响（Sonic-Topography，作者 Ajin） | `public/sonic-topography-preset.js:310-1081` | 由方块堆成的地形，随 8 个音域各自抬升，踩点落流星并激起涟漪 | WebGL（InstancedMesh） |
| `8` | 音域回响（Wallpaper Engine，作者 CmzYa） | `public/sonic-workshop-preset.js:1-818`（渲染在 `public/vendor/sonic-workshop/`） | 同题材的 Wallpaper Engine 移植作品，以 iframe 嵌入，主程序只推 512 点音频 | WebGL（vendor 打包件内，主仓库无源码） |
| `9` | 月蚀圣环（ECLIPSE HALO） | `00-pointer-cover-particles.js:725-753`（分支 `:728`） | 8 圈倾斜的椭圆轨道环，冷蓝→冷金的日冕脉动 | WebGL |
| `10` | 雨幕霓虹（NEON DRIZZLE） | 同上 `:755-784`（分支 `:758`） | 52 列霓虹雨丝按城市纵深分层下落 | WebGL |
| `11` | 折光蝶群（PRISM FLOCK） | 同上 `:786-818`（分支 `:789`） | 12 只折纸蝴蝶的翼阵，整群缓慢迁徙并振动翅膀 | WebGL |
| `12` | 深海绽放（ABYSSAL BLOOM） | 同上 `:820-848`（分支 `:823`） | 生物荧光的花冠状结构，花瓣随低频张开、边缘发光 | WebGL |

**仓库里没有的模式**（不要凭记忆补）：源码全文检索 `PRESETS`、`createVisualizer`、`GLVIZ`、`SONIC_TOPOGRAAPHY` 等均无独立引擎；`SILK / TUNNEL / ORBIT / VOID / VINYL / WALLPAPER PULSE / SKULL` 这些英文名只是 `00-preset-archive-data.js` 与 shader 注释里的**别名**，不是独立文件。除上表 13 项外，`presetMeta` 再没有第 14 项；`fx.preset` 越界时顶点着色器走 `else`（即 preset 12 的 ABYSSAL BLOOM）。

> 说明：`uPreset < 8.5` 分支（`:654`）名义上覆盖 5/6/7/8，但 6/7/8 时 `particles.visible=false`（`11-main-loop.js:629`），所以这段代码实际只服务 preset 5。这是「共享分支」而非「四个模式同一实现」。

---

## 2. 模式 0 — emily专辑封面（SILK，封面粒子）

### 入口与数据

- 分支：`public/js/modules/02-visual/00-pointer-cover-particles.js:505-525`（判据 `uPreset < 0.5`，`:509`）
- 注释原文：`// Preset 0: SILK — 丝绸 (xy 平面, z 涟漪)`，`:506`；`// v7.1: 全部位移 ×2.5`，`:507`
- 音频特征：`uMid`（中频）、`uTreble`（高频）、`uBass`（低频）、`uIntensity`（强度滑块）、`uDepth` + `uAiBoost` + `uHasDepth`（AI 深度图位移）
- 几何体：GRID×GRID 平面，默认 183×183（见 §0.2）

### 每帧算法

```glsl
pos = position;                       // 平面坐标，x,y ∈ [-2.4, 2.4]，z=0
rippleZ = rippleSumAt(pos.xy, maxRippleAmp);   // 见下

float midN    = snoise(vec3(pos.x*1.4,            pos.y*1.4,            t*0.55)) * 0.6
              + snoise(vec3(pos.x*2.8+5.0,        pos.y*2.8-3.0,        t*0.85)) * 0.4;
float midMask = 0.55 + 0.45*snoise(vec3(pos.x*0.4, pos.y*0.4, t*0.18));
float midDisp = midN * uMid * 0.55 * midMask * K;

float trebleJ    = snoise(vec3(pos.x*6.5,  pos.y*6.5,  t*3.5 + aRand*4.0)) * uTreble * 0.18 * K;
float bassBreath = snoise(vec3(pos.x*0.35, pos.y*0.35, t*0.4))             * uBass   * 0.42 * K;

float depthZ = (depthVal - 0.5) * uAiBoost * uDepth * 1.40 * uHasDepth;

pos.z = rippleZ*1.30 + midDisp + trebleJ + bassBreath + depthZ;
```

`rippleSumAt` 的完整魔数（`00-pointer-cover-particles.js:450-476`）：

```glsl
float rippleSumAt(vec2 p, out float maxAmp) {
  float sum = 0.0; maxAmp = 0.0;
  for (int ri = 0; ri < 12; ri++) {          // 12 = RIPPLE_MAX
    if (ri >= uRippleCount) break;
    float vCoord = (float(ri) + 0.5) / 12.0; // 从 1×N DataTexture 取第 ri 条
    vec4 rd = texture2D(uRippleTex, vec2(0.5, vCoord));  // r=rd.x=R? 实为 (x, y, age, str)
    float age = rd.z; float str = rd.w;
    if (str < 0.005 || age < 0.0 || age > 2.0) continue;
    float dx = p.x - rd.x, dy = p.y - rd.y;
    float dist = sqrt(dx*dx + dy*dy);
    float lifeN   = age / 2.0;
    float fadeIn  = smoothstep(0.0, 0.06, age);
    float fadeOut = 1.0 - smoothstep(0.7, 1.0, lifeN);
    float env     = fadeIn * fadeOut;
    float bulgeW  = 0.55 + age*0.80;
    float bulge   = exp(-dist*dist/(2.0*bulgeW*bulgeW)) * (1.0 - smoothstep(0.0, 0.55, lifeN));
    float waveR   = age * 2.10;
    float ringW   = 0.40 + age*0.22;
    float ring    = exp(-pow((dist-waveR)/ringW, 2.0));
    float local   = (bulge*2.4 + ring*1.30) * env * str;
    sum += local;
    maxAmp = max(maxAmp, abs(local));
  }
  return sum;
}
```

涟漪缓冲区规格（`:291-296`）：`rippleData = new Float32Array(RIPPLE_MAX*4)`，`THREE.DataTexture(…, 1, RIPPLE_MAX, RGBAFormat, FloatType)`，`NearestFilter`，每项结构 `{x, y, age:-10, str:0}`。

鼠标交互（`:853-861`，仅 SILK）：

```glsl
if (uMouseActive > 0.5 && uPreset < 0.5) {
  float md = distance(pos.xy, uMouseXY.xy);
  if (md < 1.0) { float push = (1.0-md)*(1.0-md); pos.z += push*0.55; }
}
```

粒子大小（`:957-960`）：

```glsl
vec4 mvPos = modelViewMatrix * vec4(pos,1.0);
float depthSize  = 36.0 / max(0.5, -mvPos.z);
float audioBoost = 1.0 + maxRippleAmp*0.7 + edgeBoost*0.55 + uBeat*0.30 + uBurstAmt*0.5;
float sz = clamp(depthSize*audioBoost, 1.05, 4.95);
gl_PointSize = sz * uPixel * uPointScale;
```

### 颜色规则

- 底色：`vColor = mix(defaultColor, coverColor, uHasCover)`（`:499`），`defaultColor` 是紫→粉→蓝的双线性渐变（`:494-498`）
- 亮度：`vBright = 0.82 + maxRippleAmp*0.55 + uBass*0.10 + edgeBoost*0.30 + uEnergy*0.05 + uBurstAmt*0.40`（`:912`）
- 深度（AI 深度图）稀释背景：`bgMul = mix(1.0, 0.55, uBgFade*(1.0-fgMask))`，`uBgFade` 默认 `0.20`（`:921-924`、`:343`）
- 涟漪亮度：`vRipple = clamp(maxRippleAmp*1.5, 0, 1)` → 片元 `col = mix(col, col*1.2, vRipple*0.4)`（`:919`、`:992`）

### 时间与节拍驱动

- `t = uTime * uSpeed`，`uSpeed` 默认 `1.0`
- 三层噪声时间频率各不相同：`t*0.55` / `t*0.85`（mid）、`t*3.5 + aRand*4.0`（treble 抖动）、`t*0.4`（bass 呼吸）
- 位移系数：mid `0.55`、treble `0.18`、bass `0.42`，全部再乘 `K = uIntensity*1.6`
- **SILK 是唯一受 `uTwist` 影响的模式**（`:893`：`if (uTwist > 0.001 && uPreset < 0.5)`，绕 z 旋转 `ta = uTwist * pos.z * 0.6`）
- 涟漪由 `updateRipples(dt)`（主循环 `:599`）推进 age，未在 shader 外按 beat 自动生成 —— 源码里涟漪主要由点击/手势触发（`sonic-topography-preset.js:143-149` 是 sonic 的，SILK 的涟漪触发在别处，未在本次取证行范围内；`uRippleCount` 由 JS 维护）

### GDI+ 落地难点

- **`snoise` 3D 单纯形噪声**：必须移植原版 GLSL 的 `snoise`（`00-pointer-cover-particles.js:400-428`，`mod289/perm` 版本）。C# 用单精度 `float` 实现，参数与返回值域完全一致（返回约 `[-1,1]`，内部 `42.0 * dot(m*m, …)`）。每粒子每帧调用 4 次（3D 噪声），183²=33489 粒子 → 每帧 13.4 万次噪声，GDI+ 下必须降采样（见 §15）。
- **逐粒子 z 位移 + 透视缩放**：`depthSize = 36.0/max(0.5,-mvPos.z)` 依赖相机空间 z。GDI+ 没有相机，等价实现是把 `pos` 用同一套透视公式投影：`screenX = cx + pos.x*scale/(-z_cam)`，`radius = depthSize*audioBoost` 夹在 `[1.05,4.95]` 再乘 `uPixel*uPointScale`。
- **圆点纹理的柔和边**：GDI+ 不要用 `FillEllipse` 硬边，用 `PathGradientBrush`（中心 `Color.FromArgb(245,255,255,255)`，`SurroundColors` 全透明）或预生成一张 64×64 的 ARGB 贴图，再 `DrawImage` 缩放 —— 后者性能好得多，且能精确复刻四个色标。
- **`DataTexture` 涟漪**：GDI+ 用 `float[12*4]` 数组 + 同样的 `exp(-d²/…)` 公式即可，无需贴图。

---

## 3. 模式 1 — 滚筒（TUNNEL，隧道 + 自旋）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:527-553`（判据 `uPreset < 1.5`，`:530`）
- 注释：`// Preset 1: TUNNEL — 隧道 + 自旋`（`:528`）、`// v7.1: 整体自旋 — 整管缓慢绕 Z 轴`（`:531`）
- 输入：`aUv.x`（周向）、`aUv.y`（沿管方向 = 深度）、`uBass`、`uMid`、`uTreble`、封面纹理（沿管重采样）

### 每帧算法

```glsl
float spin  = t * 0.12;                              // 整管绕 Z 轴自旋
float angle = aUv.x * 2.0 * PI + spin;
float flow  = fract(aUv.y - t * 0.08 * (1.0 + uBass*0.55));   // 沿管流动，bass 加速
float zPos  = (flow - 0.5) * 9.0;                    // 管长 9.0
float baseR = 2.0 - uBass*0.28*K;                    // bass 收缩半径
float ripG  = sin(angle*5.0 + zPos*1.4 + t*2.2) * 0.10 * (uMid + uTreble) * K;
float r     = baseR + ripG;
pos.x = cos(angle) * r;
pos.y = sin(angle) * r;
pos.z = zPos;

// 关键：颜色沿 flow 重采样（不是原 aUv），这样封面纹理会跟着流动
sampleUv = safeCoverUv(vec2(aUv.x, flow));
newCol = sampleNewCoverColor(sampleUv);
prevCol = samplePrevCoverColor(sampleUv);
coverColor = mix(prevCol, newCol, clamp(uColorMixT,0,1));
vColor = mix(defaultColor, coverColor, uHasCover);

float depthFade = smoothstep(-4.5, 4.5, zPos);       // 近亮远暗
vColor *= 0.4 + depthFade*0.7;
```

### 颜色规则

- 颜色 100% 来自封面纹理，在圆周 `aUv.x` 与流动坐标 `flow` 处双线性采样
- 深度调制：`0.4 + smoothstep(-4.5,4.5,zPos)*0.7`，即最近端 ×1.1、最远端 ×0.4（`:551-552`）
- 没有额外调色板；`defaultColor` 仅在无封面时兜底

### 时间与节拍驱动

| 参数 | 系数 | 说明 |
|---|---|---|
| 自旋 | `t*0.12` | 约 52 秒转一圈 |
| 流动 | `t*0.08*(1+uBass*0.55)` | bass 最大加速 1.55 倍 |
| 周向波纹 | `sin(angle*5.0 + zPos*1.4 + t*2.2)` | 5 条纵向棱 + 时间 2.2 rad/s |
| 半径收缩 | `uBass*0.28*K` | |
| 波纹幅度 | `0.10*(uMid+uTreble)*K` | |

### GDI+ 落地难点

- **逐粒子 UV 重采样 = 每个粒子一次纹理采样**：GDI+ 没有可编程 shader，若每粒子都 `GetPixel` 会慢到不可用。做法：预先把封面缩到 `GRID×GRID`（183×183）的 `Bitmap`，用 `LockBits` 一次读进 `int[]`，每个粒子直接查表（和 GPU 的线性过滤等价，只是自己写浮点双线性插值）。
- **`fract()` 环面接管**：`flow` 是 `fract` 出来的，粒子在管口会从远端瞬移到近端；GDI+ 不需要特殊处理，因为每帧本来全量重算，没有累积状态。
- **透视不是真的透视**：这里 `pos.z` 是「沿管深度」，但相机仍在原点朝 -z 看（three.js 场景相机在 `orbit` 上）。GDI+ 要复刻观感，先按 `depthSize = 36.0/max(0.5,-mvPos.z)` 把 `zPos∈[-4.5,4.5]` 映射到屏幕缩放，再叠加相机绕 y/x 的旋转。原版粒子大小分支：`uPreset ≤ 4.5` 走通用公式，`sz` 夹在 `[1.05,4.95]`。
- **自旋伴随的相机拖拽**：`particlePointerSpin` / `orbit` 会给 `particles.rotation` 叠加惯性（`11-main-loop.js:635-639`）。GDI+ 若不做相机，可用同样的 `rotation.y += (targetY - rotation.y)*0.055` 一阶滤波近似。

---

## 4. 模式 2 — 星球（ORBIT，保留自转）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:555-574`（判据 `uPreset < 2.5`，`:559`）
- 注释：`// Preset 2: ORBIT — 星球 (保留自转)`（`:556`）、`// v7.1: 律动幅度加大`（`:557`）
- 输入：`aUv.x`→经度 θ、`aUv.y`→纬度 φ、`uTreble`（表面起刺）、`uBass`（膨胀）

### 每帧算法

```glsl
float theta = aUv.x * 2.0 * PI;          // 经度 0..2π
float phi   = (aUv.y - 0.5) * PI;        // 纬度 -π/2..π/2
float baseR = 2.2;                        // 球半径固定 2.2
float trebFlare  = snoise(vec3(theta*1.5, phi*1.5, t*0.7)) * uTreble * 0.85 * K;
float bassExpand = uBass * 0.35 * K;
float r = baseR * (1.0 + bassExpand) + trebFlare;

pos.x = r * cos(phi) * cos(theta);
pos.y = r * sin(phi);
pos.z = r * cos(phi) * sin(theta);

float yaw = t * 0.18;                     // 自转
float cy = cos(yaw), sy = sin(yaw);
pos.xz = mat2(cy, -sy, sy, cy) * pos.xz;  // 绕 Y 轴再转一次
```

> 注意：`pos.xz` 那次 `mat2` 乘是**在球面坐标之外再绕 Y 轴旋转**，等于把整个球体慢慢自转。`theta` 本身不带时间项，所以纹理是贴死在球上的，靠这一行转。

### 颜色规则

- 颜色仍为 `vColor = mix(defaultColor, coverColor, uHasCover)`（`:499`，未在分支内改写，除了公共后处理）
- `vBright` 走 `uPreset>3.5?...` 与 `>4.5?...` 都不命中 → 用通用 `0.82 + maxRippleAmp*0.55 + uBass*0.10 + edgeBoost*0.30 + uEnergy*0.05 + uBurstAmt*0.40`（`:912`）
- 因为是球面而非平面，粒子密度在极点自然聚集（`cos(phi)` 收缩），原版没有做面积补偿

### 时间与节拍驱动

| 参数 | 值 |
|---|---|
| 自转 | `yaw = t*0.18`（约 35 秒一圈） |
| treble 起刺 | `snoise(theta*1.5, phi*1.5, t*0.7) * uTreble * 0.85 * K` |
| bass 膨胀 | `baseR*(1 + uBass*0.35*K)` |

### GDI+ 落地难点

- 球面投影：GDI+ 需要自己算 3D→2D。`pos` 是模型空间，还要再乘相机矩阵。建议直接复刻 three.js 默认透视：`screen = (pos.x*f/-pos.z, pos.y*f/-pos.z)`，`f = 0.5*H/tan(fov/2)`；`BASE_FOV` 默认在 `01-scene/01-orbit-free-camera.js` 里。
- **极点处的密度爆炸**：183×183 网格的 `aUv.y` 等距分布，映射到 `phi` 后极点像素会重叠。GDI+ 叠加上 `NormalBlending` 时，极点会先被画得很亮；原版因为 radius 固定 2.2、`sz` 有上限 `4.95`，所以只是变亮。移植时注意不要改成 additive，否则极点会爆白。
- `snoise` 里带 `theta/phi`（极坐标）作为噪声输入，会产生接缝（θ 在 0/2π 处不连续）。原版接受这个接缝；GDI+ 若想消掉，不能简单改用 `vec3(cos θ, sin θ, …)`，否则观感就不一样了。

---

## 5. 模式 3 — 虚空（VOID）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:576-584`（判据 `uPreset < 3.5`，`:579`）
- 注释：`// Preset 3: VOID — 虚空 (无粒子, 适合自定义背景)`（`:577`）

### 每帧算法

```glsl
pos = vec3((aUv.x - 0.5) * 0.01, (aUv.y - 0.5) * 0.01, -90.0);
vAlpha = 0.0;
vColor = vec3(0.0);
maxRippleAmp = 0.0;
```

即：全部粒子缩到原点附近 0.01 范围、推到 z=-90、alpha 归零。片元里 `gl_FragColor.a = tex.a * uAlpha * uParticleDim * 0.0 = 0`，整层粒子不可见。

### 颜色规则

无。`vColor` 被显式置 0；背景完全由 `#bg` / 自定义背景图决定。

### 时间与节拍驱动

无。这个分支连 `t` 都不读。

### GDI+ 落地难点

- 最省事的模式：**GDI+ 直接跳过粒子层**，只画背景（`fx.bgFade` 控制背景不透明度）。
- 注意它仍然消费一次完整的顶点计算（33489 次）——这是原版的一个性能浪费，GDI+ 不必复刻这个浪费。
- 背景星尘层 `backgroundStarRiverParticles` 在这个模式仍会画（`00-pointer-cover-particles.js:1160-1171`，默认目标 alpha 走 `return 0.34` 分支）。要 1:1 复刻「纯背景」观感，记得把星尘层也按 `backgroundStarRiver` 开关关掉。

---

## 6. 模式 4 — 唱片（VINYL RECORD）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:586-647`（判据 `uPreset < 4.5`，`:591`）
- 注释：`// Preset 4: VINYL RECORD`、`// A real record layout: circular album cover in the center, black vinyl grooves outside, and a complete white particle rim.`（`:587-590`）
- 几何：仍是 183×183 的 `aUv` 网格，但**这里不再用平面坐标**，而是把 `aUv` 映射到一张 5.12×5.12 的方片上再用半径 `d` 划分同心区域
- 输入：`uBass`/`uBeat`（鼓点让唱片轻微胀缩）、`uTreble`（纹路高频闪烁）、`uCoverRes`（高清封面守卫）、`uVinylSpin`（自转角）

### 每帧算法

```glsl
float bassDrive  = smoothstep(0.08, 0.78, uBass + uBeat*0.82);
float highDrive  = smoothstep(0.05, 0.46, uTreble);
float hiResGuard = smoothstep(1.08, 1.55, uCoverRes);
float edgeGuard   = mix(1.0, 0.38, hiResGuard);
float depthGuard  = mix(1.0, 0.44, hiResGuard);
float grooveGuard = mix(1.0, 0.48, hiResGuard);
float beatGuard   = mix(1.0, 0.36, hiResGuard);

vec2  p = (aUv - 0.5) * 5.12;
float spin = uVinylSpin;
vec2 rp = mat2(cos(spin), -sin(spin), sin(spin), cos(spin)) * p;

float d       = length(p);
float angle0  = atan(p.y, p.x);
float recordR = 2.46;   // 黑胶外径
float coverR  = 1.18;   // 中心封面半径

float recordAlpha = 1.0 - smoothstep(recordR-0.02, recordR+0.05, d);
float coverMask   = 1.0 - smoothstep(coverR-0.012, coverR+0.018, d);
float border   = exp(-pow((d - coverR)/0.064, 2.0)) * edgeGuard;          // 封面白边
float outerRim = exp(-pow((d - (recordR-0.050))/0.055, 2.0)) * edgeGuard; // 外圈白环
float vinylN   = clamp((d-coverR)/max(0.001, recordR-coverR), 0.0, 1.0);  // 0=贴封面,1=最外

pos = vec3(rp * (1.0 + bassDrive*0.012*beatGuard + uBeat*0.026*beatGuard), 0.0);
vAlpha = recordAlpha;

if (coverMask > 0.02) {          // ---- 中心封面区 ----
  vec2 coverUv = p/(coverR*2.0) + 0.5;                 // 用未旋转的 p
  newCol  = sampleNewCoverColor(coverUv);
  prevCol = samplePrevCoverColor(coverUv);
  coverColor = mix(prevCol, newCol, clamp(uColorMixT,0,1));
  if (hiResGuard > 0.001) {                             // 高清时 4 抽样软封面
    vec2 sx = vec2(0.0026,0.0), sy = vec2(0.0,0.0026);
    vec3 softNew  = (sampleNewCoverColor(coverUv+sx) + sampleNewCoverColor(coverUv-sx)
                   + sampleNewCoverColor(coverUv+sy) + sampleNewCoverColor(coverUv-sy)) * 0.25;
    vec3 softPrev = (samplePrevCoverColor(coverUv+sx) + samplePrevCoverColor(coverUv-sx)
                   + samplePrevCoverColor(coverUv+sy) + samplePrevCoverColor(coverUv-sy)) * 0.25;
    coverColor = mix(coverColor, mix(softPrev, softNew, clamp(uColorMixT,0,1)), hiResGuard*0.42);
  }
  vColor = mix(defaultColor, coverColor, uHasCover);
  float coverShade = 1.02 + 0.10*(1.0 - smoothstep(0.0, coverR, d));
  vColor *= coverShade;
  vColor = mix(vColor, vec3(1.0), border*0.54);                       // 白边压在封面上
  pos.z  = 0.040 + border*0.026*depthGuard + uBeat*0.018*beatGuard;
  maxRippleAmp = max(maxRippleAmp, border*0.30 + bassDrive*0.075*beatGuard + uBeat*0.075*beatGuard);
} else {                          // ---- 黑胶区 ----
  float groove     = 0.5 + 0.5*sin((d-coverR)*mix(98.0, 58.0, hiResGuard));
  float fineGroove = 0.5 + 0.5*sin((d-coverR)*mix(170.0, 92.0, hiResGuard) + aRand*3.0);
  float tick = smoothstep(0.82, 0.995,
        hash11(floor((angle0+PI)*38.0) + floor(d*72.0)*2.1));
  vec3 vinyl = vec3(0.052,0.054,0.058)
             + vec3(0.052*grooveGuard)*groove
             + vec3(0.026*grooveGuard)*fineGroove;
  vinyl = mix(vinyl, coverColor*0.32, 0.18*(1.0-vinylN));    // 内圈染一点封面色
  float whiteRing = max(border*0.92, outerRim*0.26);
  vColor = mix(vinyl, vec3(0.92,0.94,0.94), whiteRing);
  vColor = mix(vColor, vec3(1.0), tick*highDrive*(0.06 + border*0.12)*grooveGuard);
  pos.z = groove*0.010*grooveGuard
        + border*0.024*depthGuard
        + bassDrive*vinylN*0.016*K*beatGuard
        + tick*highDrive*0.010*grooveGuard;
  maxRippleAmp = max(maxRippleAmp,
        border*0.32 + outerRim*0.12 + bassDrive*vinylN*0.11*beatGuard
        + tick*highDrive*0.10*grooveGuard + uBeat*vinylN*0.08*beatGuard);
}
```

### 颜色规则

- **没有封面时**中央区退回 `defaultColor`（紫/粉/蓝渐变），黑胶区仍是黑灰
- 黑胶基色 `vec3(0.052,0.054,0.058)` ≈ `#0D0E0F`，纹路提亮项 `0.052`、`0.026`（`:639`）
- 白环 `vec3(0.92,0.94,0.94)`（`:642`）、高光 `vec3(1.0)`
- 高清封面守卫 `hiResGuard = smoothstep(1.08,1.55,uCoverRes)`：`coverResolution > 1.08` 时开始把纹路对比、白环、点大小都降下来（`mix(1.0, 0.38~0.48, hiResGuard)`），防止高分辨率网格上纹路出现摩尔纹
- 唱片外沿之外（`d > recordR+0.05`）`vAlpha=0`，所以画面是「圆盘 + 透明外圈」

### 时间与节拍驱动

- 自转角 `uVinylSpin` 由 JS 维护（`11-main-loop.js:572-574`）：

```js
var vinylSpinSpeed = (0.40 + smoothBass*0.09) * speedMultiplier;  // speedMultiplier = max(0.05, fx.speed)
uniforms.uVinylSpin.value = (uniforms.uVinylSpin.value + dt*vinylSpinSpeed) % (Math.PI*2);
```

即基础 0.40 rad/s（约 15.7 秒一圈），bass 最多再加 0.09 rad/s。
- 唱片「呼吸」：`bassDrive*0.012 + uBeat*0.026` —— 半径最多 ±3.8%
- 纹路位置完全静态（`d-coverR)` 与 `angle0`），只有 `tick` 的 `hash11` 是按格子离散的静态噪点，靠 `highDrive` 提亮才「闪」

### GDI+ 落地难点

- **这是 13 个模式里最适合直接用 GDI+ 画的**：整张唱片是二维同心圆盘，没有真 3D。
  - 中心封面：`DrawImage` 一张圆形裁剪过的封面（`SetClip(new GraphicsPath().AddEllipse(...))`）
  - 黑胶纹路：逐粒子画点太贵（33489 点），正确做法是**直接画同心圆环**：对每个像素半径 `r∈[coverR, recordR]` 求 `groove = 0.5+0.5*sin((r-coverR)*98.0)`，用 `DrawArc`/`FillEllipse` 扫描线逐半径填充 —— 但这会产生 98 rad/单位的正弦，一圈约 0.064 单位一个周期，183 网格下每个环只有 ~2 个粒子宽，所以**用粒子画反而才是原版观感**（高频纹理会摩尔纹化）。
  - 建议折中：GDI+ 用「33489 个 1~5 px 方点」在 32bpp 位图上用 `LockBits` 直写像素（比 `FillRectangle` 快一个数量级），纹路公式照抄。
- **`hash11(floor(angle0*38.0) + floor(d*72.0)*2.1)`** 是极坐标格子哈希，GDI+ 需自己实现 `fract(sin(p*127.1)*43758.5453123)`（`:430-432`），注意 `sin` 用 `Math.Sin` 单精度误差会让 `fract` 结果与 GPU 有轻微差异——可接受。
- **`uVinylSpin` 的累积**：GDI+ 必须保存 `double vinylSpin` 状态并每帧 `+= dt*speed` 后 `fmod 2π`，不能从 `uTime` 直接算（否则 speed 变化时会跳变）。
- `outerRim` 与 `border` 的 `exp(-(x/w)²)` 高斯环：GDI+ 逐点算即可，`w=0.064`（封面白边）、`0.055`（外圈）。

---

## 7. 模式 5 — 星河（WALLPAPER PULSE）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:649-723`（判据 `uPreset < 8.5`，`:654`）
- 注释：`// Preset 5: WALLPAPER PULSE`、`// Layered music-particle wallpaper: aurora ribbons, depth sparks, and cover-colored audio flow.`（`:650-653`）
- 输入：`aUv.y` 被分成两段：`lane < 0.80` = 极光带（占 80% 粒子），否则 = 纵深星尘（占 20%）
- 音频：`uBass`/`uMid`/`uTreble`/`uBeat`/`uBurstAmt`（切换脉冲）
- 注意：**preset 5 会强制关掉背景星尘层**（`00-pointer-cover-particles.js:1162`：`if (Number(fx.preset) === 5) return 0;`），因为星河自己就带星尘

### 每帧算法

```glsl
float bassGlow = smoothstep(0.07,0.78,uBass)*0.34 + uBeat*0.014;
float midGlow  = smoothstep(0.07,0.62,uMid)*0.42;
float highGlow = smoothstep(0.04,0.46,uTreble)*0.46;
float lane = aUv.y;
float transition = clamp(uBurstAmt, 0.0, 1.0);

if (lane < 0.80) {                       // ---------- 极光带 ----------
  float laneWarp = snoise(vec3(aUv.x*0.42, lane*1.7, t*0.026))*0.11
                 + (hash11(aRand*73.1)-0.5)*0.045;
  float warpedLane = clamp(lane + laneWarp, 0.0, 0.80);
  float bandCoord  = warpedLane/0.80*5.65 + snoise(vec3(aUv.x*0.82, lane*2.25, t*0.032))*0.62;
  float band = floor(bandCoord);
  float local = fract(bandCoord + hash11(band*9.13 + aRand*2.4)*0.18);
  float bandN = clamp((band+0.5)/5.65, 0.0, 1.0);
  float seed  = hash11(band*19.17 + aRand*31.0);
  float flow  = fract(aUv.x + t*(0.0034 + bandN*0.0038 + seed*0.0022) + seed*0.53);
  float arc   = (flow-0.5)*PI*(1.35 + bandN*0.72 + seed*0.24);
  float armCurve = sin(arc + bandN*2.2 + seed*5.3);
  float spiralRadius = 9.2 + bandN*11.8 + seed*6.0 + local*2.9;
  float x = cos(arc*0.72 + bandN*0.92 + seed*1.3)*spiralRadius + (flow-0.5)*(13.5 + bandN*9.5);
  float ribbonPhase = flow*PI*2.0*(0.55 + bandN*0.24 + seed*0.10) + t*(0.010 + bandN*0.007) + seed*5.7;
  float broadWave = sin(ribbonPhase)*0.92;
  float fineWave  = sin(ribbonPhase*(1.36 + seed*0.62) - t*0.044 + seed*5.0)*0.045;
  float yBase = (bandN-0.5)*13.2 + armCurve*(2.3 + bandN*1.6)
              + (seed-0.5)*1.85 + snoise(vec3(bandN*2.0, flow*0.62, seed))*0.92;
  float ridgeCenter = 0.43 + (seed-0.5)*0.18;
  float ridge = exp(-pow((local-ridgeCenter)/(0.25 + seed*0.04), 2.0));
  float softMask = smoothstep(0.010,0.12,lane) * (1.0 - smoothstep(0.72,0.81,lane));
  float ribbonNoise = snoise(vec3(flow*1.18 + seed, bandN*2.0, t*0.018))*0.74;
  float zLayer = mix(-23.5, 15.5, bandN) + (seed-0.5)*6.0;

  pos.x = x + ribbonNoise*1.40 + sin(t*0.012 + seed*8.0)*0.22;
  pos.y = yBase + broadWave + fineWave + (local-0.5)*(0.58 + ridge*0.14);
  pos.z = zLayer + broadWave*1.35 + ribbonNoise*1.85;

  float pulseLine = 0.5 + 0.5*sin(ribbonPhase*(1.7 + seed*0.9) - t*0.32 + seed*6.0);
  vec3 aurora = mix(vec3(0.52,0.86,1.0), vec3(0.70,0.58,1.0), bandN);
  aurora = mix(aurora, vec3(0.96,0.98,0.92), bassGlow*0.05);
  vAlpha = (0.18 + ridge*0.78 + pulseLine*highGlow*0.035 + bassGlow*0.025)
         * softMask * (0.96 + transition*0.02);
  vColor = mix(coverColor, aurora, 0.62 + ridge*0.22)
         * (0.76 + ridge*0.86 + pulseLine*highGlow*0.05 + bassGlow*0.04);
  maxRippleAmp = max(maxRippleAmp, ridge*(0.12+midGlow*0.05) + pulseLine*highGlow*0.045 + bassGlow*0.030);
} else {                                  // ---------- 纵深星尘 ----------
  float q    = (lane - 0.80)/0.20;
  float seed = hash11(aRand*917.0 + floor(q*130.0));
  float depth   = mix(-32.0, 18.0, seed);
  float drift   = fract(aUv.x + t*(0.0014 + seed*0.0048) + seed*0.63);
  float cluster = snoise(vec3(seed*2.0, q*3.2, t*0.007));
  float x = (drift-0.5)*(45.0 + seed*22.0) + cluster*3.4;
  float y = (hash11(aRand*331.0 + seed*5.0)-0.5)*22.0 + sin(t*(0.018+seed*0.028) + seed*7.0)*0.86;
  float z = depth + sin(t*(0.020+seed*0.032) + aRand*8.0)*1.05;
  float twinkle = pow(0.5 + 0.5*sin(t*(0.24+seed*0.42) + aRand*17.0), 5.0);
  float dust = smoothstep(0.22, 0.98, hash11(aRand*661.0 + floor(q*160.0)));
  pos = vec3(x,y,z);
  vAlpha = dust*(0.16 + twinkle*0.46 + highGlow*0.025 + bassGlow*0.018)*(1.0 - q*0.06);
  vColor = mix(coverColor, vec3(0.92,0.97,1.0), 0.62 + twinkle*0.14)
         * (0.72 + twinkle*0.62 + bassGlow*0.025);
  maxRippleAmp = max(maxRippleAmp, twinkle*highGlow*0.055 + dust*bassGlow*0.030);
}

// ---- 切预设时的爆散转场 ----
if (transition > 0.001) {
  float bloom = smoothstep(0.0, 1.0, transition);
  vec2 burstVec = pos.xy + vec2(hash11(aRand*31.0)-0.5, hash11(aRand*47.0)-0.5)*0.75;
  vec2 burstDir = burstVec / max(length(burstVec), 0.001);
  pos.xy += burstDir * bloom * 0.026;
  pos.xy += vec2(snoise(vec3(aRand, t*0.014, 1.0)), snoise(vec3(aRand, t*0.014, 5.0))) * bloom * 0.06;
  pos.xy *= 1.0 + bloom*0.014;
  pos.z  += (hash11(aRand*123.0)-0.5) * bloom * 0.18;
  vAlpha *= 0.86 + bloom*0.22;
  maxRippleAmp = max(maxRippleAmp, bloom*0.10);
}
```

### 颜色规则

- 极光带：`mix(vec3(0.52,0.86,1.0) 天蓝, vec3(0.70,0.58,1.0) 淡紫, bandN)`，再按 `bassGlow*0.05` 混入 `vec3(0.96,0.98,0.92)` 米白
- 极光带与封面色的混合权重 `0.62 + ridge*0.22` —— **封面只占约 4 成**，这是它区别于其他模式的关键
- 星尘：`mix(coverColor, vec3(0.92,0.97,1.0) 冷白, 0.62 + twinkle*0.14)`
- 亮度乘子：极光带 `0.76 + ridge*0.86 + pulseLine*highGlow*0.05 + bassGlow*0.04`；星尘 `0.72 + twinkle*0.62 + bassGlow*0.025`
- 粒子大小走 `uPreset>4.5` 分支（`:961-967`，因为 5 > 4.5）：`flowDrive = uBass*0.070 + uMid*0.046 + uTreble*0.060 + uBurstAmt*0.090 + uBeat*0.055`，`sz = clamp(depthSize*(1.05+flowDrive), 1.00, 5.45)`

### 时间与节拍驱动

- 这是**最慢**的模式：极光流动 `t*0.0034~0.0075`/秒，星尘漂移 `t*0.0014~0.0062`/秒
- `t*0.026` / `t*0.032` 的噪声是「带形」缓慢变形；`t*0.010~0.044` 的相位是缎带波动
- 唯一快的是 `twinkle`：`sin(t*(0.24+seed*0.42) + …)^5`，即 5~20 秒周期的闪烁
- `uBurstAmt` 在切模式时置为 ≥0.18（`00-pointer-cover-particles.js:273`），每帧 `*=0.90`（`11-main-loop.js:594`），约 40 帧（0.7 秒）衰减完

### GDI+ 落地难点

- **极光带是「沿 band 分层的缎带」**，`band = floor(bandCoord)` 只取 5.65 个 band（因为 `bandN = (band+0.5)/5.65`），所以整条星河只有 **6 层缎带**。GDI+ 移植时千万不要按粒子逐个画成点阵——应当每层缎带用 `Graphics.DrawCurve` / `LinearGradientBrush` 画一条半透明带，再把粒子点稀疏地叠上去。
- `vAlpha` 上限约 `0.18+0.78+…≈1.0`，配合 `NormalBlending` 会显得很淡。GDI+ 用 `Color.FromArgb((int)(255*vAlpha), r,g,b)` 直写 alpha 即可。
- 星尘的 `pos.z ∈ [-32, 18]` 很远，`depthSize = 36/max(0.5,-z)` 会把远处压到 1px。GDI+ 里应把 `z` 直接换算成尺寸与亮度，而不是做真实透视。
- `hash11(aRand*917.0 + floor(q*130.0))`：`q` 是连续量，`floor(q*130)` 把星尘切成 130 个深度层。复刻时注意每个粒子的 `seed` 是**按层共享**的，所以同层星尘运动一致——这是它看起来「成团」的原因。

---

## 8. 模式 6 — 安魂（SKULL，骷髅点云）

### 入口与数据

- 独立模块：`public/js/modules/02-visual/01-float-skull-backcover.js`
- 常量：`SKULL_PRESET_INDEX = 6`（`:121`）、`SKULL_MODEL_BASE_ROTATION_X = -0.26`、`SKULL_MODEL_BASE_ROTATION_Y = 0.00`、`SKULL_MODEL_SCALE = 2.34`、`SKULL_MODEL_BASE_POSITION = {x:0, y:0.22, z:0.10}`（`:122-125`）
- 素材：`public/assets/skull-decimation-points.bin`，1,048,320 字节；加载见 `:221-245`，校验 `byteLength % 20 === 0`，即**每点 5 个 float = 20 字节**
- 布局（`:203-217`）：`points[i*5+0..2]` = position，`points[i*5+3]` = `kind`，`points[i*5+4]` = `seed`
  - `1,048,320 / 20 = 52,416` 点
  - `kind` 语义：`float jawGroup = step(1.0, kind);` `float boneKind = fract(kind);`（`01-float-skull-backcover.js:439-440`）——**整数部分标记是否下颌，小数部分标记骨骼种类（牙齿/骨面）**
- 每帧入口：`updateSkullParticleLayer(dt)`，`11-main-loop.js:648-650` 调用，`01-float-skull-backcover.js:633-681` 实现
- 主粒子层在 preset 6 时被关闭：`particles.visible = !skullPresetActive && …`（`11-main-loop.js:629`）；`uParticleDim` 目标降到 `0.58`（`:587`）

### 每帧算法

**(a) JS 侧每帧状态**（`01-float-skull-backcover.js:633-681`）

```js
active = (fx.preset === 6)
skullParticleOpacity += (target - skullParticleOpacity) * min(1, dt*(active ? 3.2 : 2.4));
uOpacity = skullParticleOpacity * clampRange(0.78 + intensity*0.18, 0.56, 1.0);

beatTransient = clampRange(max(0, beatPulse - 0.16)/0.84, 0, 1.35);
flashTarget   = clampRange(pow(beatTransient, 1.34)*1.08
                          + max(0, bass-0.60)*0.18*beatTransient, 0, 1);
skullBeatFlash += (flashTarget - skullBeatFlash) * min(1, dt*(flashTarget>skullBeatFlash ? 24.0 : 6.2));
uSkullFlash = skullBeatFlash;

jawTarget = clampRange(0.60
          + (0.5 + 0.5*sin(uTime*0.50))*0.050     // 呼吸
          + bass*0.060 + skullBeatFlash*0.090,   // 低频 + 闪光
          0.52, 0.88);
skullJawOpen += (jawTarget - skullJawOpen) * min(1, dt*(jawTarget>skullJawOpen ? 7.8 : 3.4));
uJawOpen = skullJawOpen;

ampTarget = clampRange(bass*0.006 + mid*0.004 + skullBeatFlash*0.070, 0, 0.090);
skullAmpPulse += (ampTarget - skullAmpPulse) * min(1, dt*(ampTarget>skullAmpPulse ? 11.0 : 4.0));

targetScale = (2.34 + (3.02-2.34)*shelfMix) * (1 + skullAmpPulse)
            * clampRange(1 - skullWheelZoom*0.055, 0.92, 1.08);
位置 easing: x dt*4.2, y dt*4.8, z dt*4.2；缩放 easing dt*4.6
旋转: rotY = -0.00 + headParallax/gesture；rotX = -0.26 + …；easing dt*7.4；rotZ 回 0 easing dt*6.0
```

**(b) 顶点着色器**（`:431-488`，全部魔数）

```glsl
attribute float seed, kind;
jawGroup = step(1.0, kind);  boneKind = fract(kind);

// 法线：把点坐标当球面法线用，再压扁
vec3 n = normalize(vec3(position.x*0.82, position.y*0.68, position.z*1.22 + 0.16));

// 牙齿带：z 在 0.48..0.70、|x| 窄、y 在 -0.72 附近的区域
float toothBand = smoothstep(0.48,0.70,position.z)
                * (1.0-smoothstep(0.27,0.48,abs(position.x)))
                * (1.0-smoothstep(0.18,0.46,abs(position.y+0.72)));
float toothNoise = fract(sin(seed*21.731 + floor((position.x+0.52)*21.0)*5.137)*43758.5453);
pos.y += toothBand*(toothNoise-0.5)*0.020;
pos.z += toothBand*(fract(sin(seed*17.923 + position.y*31.0)*24634.6345)-0.5)*0.012;

// 下颌：绕左侧铰链 (-0.45, 0.18) 在 yz 平面旋转
float jawAngle = uJawOpen*0.52*jawMotion;
vec2 jr = pos.yz - vec2(-0.45, 0.18);
pos.yz = mix(pos.yz, rotate(jr, jawAngle)+vec2(-0.45,0.18), jawMotion);
float jawDrop = jawMotion*smoothstep(-0.32,-0.88,position.y)*(0.58 + smoothstep(0.18,0.62,abs(position.x))*0.04);
pos.y -= jawDrop*(0.038 + clamp(uJawOpen,0,1.25)*0.100);
pos.z += jawDrop*(0.003 + clamp(uJawOpen,0,1.25)*0.014);

// 音频驱动的点云「呼吸」
float ampDrive = smoothstep(0.20,0.82, uBass*0.44 + uMid*0.22 + uBeat*0.72);
float ampPhase = 0.50+0.50*sin(uTime*(1.05 + uMid*0.30) + seed*6.2831);
vFlash = clamp(uSkullFlash*(0.68 + ampPhase*0.32), 0, 1);
vAmp   = clamp(ampDrive*0.045 + vFlash*0.92 + uTreble*0.012, 0, 1);

// 四点式布光（全部是方向光点积，没有阴影贴图）
vec3 vn = normalize(normalMatrix*n);
keyDir  = (-0.48, 0.64, 0.60);   key  = pow(max(dot(vn,keyDir),0), 1.18);
lowDir  = (-0.10,-0.78, 0.34);   low  = pow(max(dot(vn,lowDir),0), 1.34)*0.10;
fillDir = ( 0.36,-0.04, 0.64);   fill = max(dot(vn,fillDir),0)*0.055;
rimDir  = ( 0.88, 0.18,-0.44);   vRim = pow(max(dot(vn,rimDir),0), 2.50)
                                   *(0.24 + uBloomStrength*0.08 + vFlash*0.62);
gothicShadow = smoothstep(-0.10,0.36, dot(vn, normalize(vec3(0.44,-0.06,-0.58))));
dentalLift   = smoothstep(0.48,0.72,position.z)*(1-smoothstep(0.30,0.54,abs(position.x)))
             *(1-smoothstep(0.18,0.48,abs(position.y+0.70)))*(0.62+toothNoise*0.20);
dust = fract(sin(seed*13.871 + position.x*19.7 + position.y*7.1)*43758.5453);

vDensity = clamp(0.30 + key*0.70 + vRim*0.24 - gothicShadow*0.24 + dust*0.025 + vFlash*0.08, 0.16, 1.20);
vLight   = clamp(0.115 + key*1.02 + low + fill + dentalLift*0.20 + boneKind*0.070
                 + vAmp*0.56 - gothicShadow*0.08, 0.035, 1.72);

float size = (0.035 + boneKind*0.026)
           * (0.84 + vDensity*0.22 + vLight*0.13 + uBloomStrength*0.030 + vFlash*0.18);
gl_PointSize = clamp(size * uPixel * clamp(uPointScale,0.48,2.35) * 128.0/dist, 0.95, 7.60);
```

**(c) 片元着色器**（`:490-508`）

```glsl
if (tex.a < 0.070) discard;                       // 硬切
float contrast = clamp(uColorBoost, 0.50, 2.00);
float lit = clamp(pow(vLight, mix(1.18, 0.74, (contrast-0.50)/1.50)), 0, 1.28);
vec3 bone = mix(uColorA, uColorB, clamp((vKind-0.34)*2.0 + lit*0.18, 0, 1));
vec3 col  = mix(uShadow, bone, clamp(lit,0,1));
col = mix(col, uLight, clamp(vRim*(0.14 + uBloomStrength*0.035 + vFlash*0.40), 0, 0.54));
col = mix(col, uLight, clamp(vAmp*(0.09 + uBloomStrength*0.025) + vFlash*0.56, 0, 0.68));
float alpha = tex.a * uOpacity * clamp(0.20 + lit*0.44 + vDensity*0.40 + vRim*0.10 + vFlash*0.46, 0.12, 1.56);
```

### 颜色规则

固定四色（`:426-429`）：

| uniform | 默认值 | 用途 |
|---|---|---|
| `uColorA` | `#b8ae98` 骨灰 | 暗部骨骼 |
| `uColorB` | `#fff4d8` 象牙白 | 亮部骨骼 |
| `uShadow` | `#100d0d` 近黑 | 阴影底 |
| `uLight` | `#ffe3a0` 暖金 | 边缘光 / 闪光 |

- 骨骼基色按 `vKind`（骨种类）+ `lit` 在 A→B 之间过渡
- 冷金色边缘光 `uLight` 只出现在 rim 与 flash 上，平时几乎不可见 —— 这就是「安魂」的圣像感来源
- 这是**唯一不走 `defaultColor`/封面取色**的模式（完全没有封面参与）

### 时间与节拍驱动

| 项 | 数据源 | 系数 |
|---|---|---|
| 下颌开合 | `uJackOpen`=0.60 基线 + `sin(uTime*0.50)*0.050` + `bass*0.060` + `skullBeatFlash*0.090` | 每拍最多张 ~0.09 |
| 闪光 | `beatPulse`（阈值 0.16）+ `bass>0.60` 的修正 | 攻击 24、释放 6.2（每帧插值速率） |
| 点云脉动 | `bass*0.006 + mid*0.004 + flash*0.070` | 缩放上限 +9% |
| 抖动频率 | `sin(uTime*(1.05 + uMid*0.30))` | mid 会让抖动变快 |
| 呼吸漂移 | `skullBreathOffset(uTime, shelfComposition)`（`:659`） | 未在本次取证行内展开 |

### GDI+ 落地难点

- **52,416 个点的点云 + 每点一次四点布光**：这是全仓库最重的单帧计算。GDI+ 的 `LockBits` 直写像素可行，但要预烘焙：
  1. 点云是**静态几何**（除了 `uJawOpen` 让下颌旋转）。可以预先把 52,416 个点的位置烘焙成 `float[]`，下颌部分（`kind` 的整数位 ≥1）单独存一份，运行时只对这一部分做 2D 旋转。
  2. 每点法线 `n` 与四个 `dot` 只依赖静态 position（`normalMatrix` 随相机变，但本模式相机基本固定），可在加载时预算出 `key/low/fill/vRim/vDensity/vLight` 的**基值**，运行时只按 `vFlash`/`vAmp` 做线性重映射。这一步能把 52k×4 次点积降到 0。
- **`gl_PointSize = clamp(size*uPixel*scaleCtl*128.0/dist, 0.95, 7.60)`**：注意 128 这个系数，比主粒子层（36）大 3.5 倍。GDI+ 画点时必须按 `1/dist` 缩放，否则近处骷髅会塌成一片。
- **`step(1.0, kind)` + `fract(kind)`** 的打包方式必须在 C# 里原样保留（`int jaw = (int)kind; float boneKind = kind - jaw;`），否则下颌不会动。
- **`discard` 阈值 0.070**（比主粒子的 0.02 高）：圆形贴图边缘更早被切掉，所以骷髅点观感更「实」。GDI+ 用同样的圆点贴图时，alpha < 0.070 的像素不画。
- 素材 `skull-decimation-points.bin` 是外部二进制，移植时**必须一起拷贝**（1MB），并在 C# 里用 `BinaryReader.ReadSingle()` 顺序读 5 个 float/点。

---

## 9. 模式 7 — 音域回响（Sonic-Topography，作者 Ajin）

### 入口与数据

- 独立模块：`public/sonic-topography-preset.js`（1081 行），`INDEX = 7`（`:9`）
- 由主循环每帧驱动：`11-main-loop.js:652-663`

```js
MineradioSonicTopography.update(dt, {
  scene, fx, time: uniforms.uTime.value,
  screenHeight: innerHeight, dpr: renderer.getPixelRatio(),
  visualRotation: particles.rotation,       // 地形跟着主粒子一起转
  visualRotationActive: !!orbit.rotating,
  audio: sonicAudioFrame || { bass, mid, treble, beat: beatPulse, energy: audioEnergy }
});
```

- 音频特征：优先用 `getSonicAudioMonitorSnapshot().frame`（`11-main-loop.js:358-360`），即**8 个音域**（subBass/bass/lowMid/mid/highMid/presence/brilliance/air）+ `kickEnvelope`；若监视器关闭，则用 `readMineradioAudio` 从 5 个粗粒度值反推 8 段（`sonic-topography-preset.js:237-281`）

### 顶层常量（`sonic-topography-preset.js:9-51`，全部原样）

```js
var INDEX = 7;
var RIPPLE_MAX = 10;
var RIPPLE_LIFETIME = 4.8;
var RIPPLE_SOFT_FADE_START = 2.1;
var METEOR_MAX = 20;
var TRAIL_MAX = 200;
var DEFAULT_FLOATING_BLOCK_COUNT = 80;
var FLOATING_BLOCK_MIN_COUNT = 0;
var FLOATING_BLOCK_MAX_COUNT = 100;
var DEFAULT_GROUND_MOTION_SPEED = 50;
var DEFAULT_GROUND_AMPLITUDE = 50;
var DEFAULT_TERRAIN_DENSITY = 46;
var DEFAULT_GROUND_RANGE = 82;
var DEFAULT_GROUND_LOWER = 68;
var DEFAULT_GROUND_DEPTH = 62;
var DEFAULT_GROUND_AUTO_ROTATE = 50;
var DEFAULT_GROUND_GLOW = 68;
var DEFAULT_GROUND_BASE_COLOR = '#05070c';
var DEFAULT_GROUND_COOL_COLOR = '#0066ff';
var DEFAULT_GROUND_WARM_COLOR = '#ff3c19';
var DEFAULT_GROUND_ACCENT_COLOR = '#33e6ff';
var TERRAIN_BASE_SIZE = 168;
var TERRAIN_MIN_GRID_SIZE = 96;
var TERRAIN_MAX_GRID_SIZE = 224;
var QUALITY_GRID_CAP = { eco: 112, balanced: 160, high: 192, ultra: 224 };
var DEFAULT_FLOATING_BLOCK_INTENSITY = 55;
var DEFAULT_FLOATING_BLOCK_MIN_SIZE = 9;
var DEFAULT_FLOATING_BLOCK_MAX_SIZE = 26;
var DEFAULT_FLOATING_BLOCK_SPEED = 77;
var MAX_SHADER_SUB_BASS = 1.2;
var MAX_SHADER_BASS = 1.15;
var MAX_KICK_DEFORM = 0.75;
var GROUND_BAND_KEYS = [ ... ];                          // 8 个 EQ 键，:41-50
var DEFAULT_GROUND_BANDS = [90, 92, 50, 50, 50, 50, 50, 48];
```

地形网格（`:222-235`）：

```js
raw      = 96 + (224-96) * density/100;          // density 默认 46 → 154.88
cap      = QUALITY_GRID_CAP[performanceQuality] || 160;
gridSize = clamp(round(raw/4)*4, 96, cap);       // 默认 → 156
spacing  = 168 / gridSize;                        // → 1.0769
boxWidth = spacing * (0.9/1.05);                  // → 0.9231
instanceCount = gridSize*gridSize;                // 默认 156² = 24,336 个盒子
```

每个方块 `THREE.BoxGeometry(boxWidth, 1, boxWidth)`，实例位置 `(x*spacing - offset, 0.5, z*spacing - offset)`，`offset = gridSize*spacing/2`（`:609-631`）。

### 时间与节拍驱动

```js
state.sonicTime += dt * (0.45 + sonicNumber(fx,'sonicGroundMotionSpeed',50,0,100)*0.017);
// 默认 50 → 每秒 +1.30
```

8 个音域 → uniform 的完整链路：

```
raw[8 段]  --readMineradioAudio-->  audio.{subBass..air, kickEnvelope, sharpness, smoothness, density}
           --applyGroundEqBandValue(每个音域再过一次 EQ 增益)-->  target[8]
           --deriveKickFollowLowBands: subBass/bass 改成 kick 跟随-->  target.subBass, target.bass
           --smoothGroundAudio(一阶低通，速率 2.2..60/秒)-->  smoothed[8]  -->  uSubBass..uAir
```

关键公式（`:283-308`）：

```js
// kick 跟随（低频不再直接吃 FFT，而是被 kick 包络主导）
safeKick = clamp(kickEnvelope, 0, 0.75);  normalizedKick = safeKick/0.75;
subBassInput = clamp01(audio.subBass)*0.22 + normalizedKick*1.28;   // 结果夹在 [0, 1.2]
bassInput    = clamp01(audio.bass)*0.20    + normalizedKick*1.15;   // 结果夹在 [0, 1.15]

// EQ（0..100，50 为中性）
delta = (eq-50)/50;
if (delta >= 0) return clamp(value*(1 + delta*1.8), 0, max);
else { dullness = abs(delta); return clamp(max(0, value - dullness*0.35)*(1-dullness*0.35), 0, max); }

// 平滑
motionSpeed  = fx.sonicGroundMotionSpeed (默认 50)
responseRate = lerp(2.2, 60, motionSpeed/100);            // 默认 34.1 /秒
responseBlend= 1 - exp(-responseRate*dt);
s += (target - s) * responseBlend;
```

振幅映射（`:789-790`）：

```js
amplitude = fx.sonicGroundAmplitude (默认 50)
ampMul = amplitude <= 50 ? amplitude/50
                         : 1 + pow((amplitude-50)/50, 2)*14;   // 100 → 15
uAmplitude = ampMul;
eqEnergy = clamp(audio.energy * (0.25 + (eqAverage/50)*0.75), 0, 1);   // eqAverage = 8 段 EQ 平均
```

### 每帧算法

地形顶点着色器（`sonic-topography-preset.js:310-421`，盒子高度被改写成 `totalHeight = 1 + elevation`）：

```glsl
pos2D = instancePos.xz;
centerDist = length(pos2D);
rnd = random(pos2D);                                  // fract(sin(dot(st,(12.9898,78.233)))*43758.5453123)

// 1) 静止起伏
movingPos = pos2D*0.05 + vec2(uTime*0.1, uTime*0.05);
baseNoise = (snoise(movingPos)+1)*0.5;
wave      = sin(pos2D.x*0.15 + pos2D.y*0.1 - uTime*0.6)*0.5+0.5;
globalFalloff = smoothstep(60.0, 30.0, centerDist);   // 半径 60 外归零
idleElevation = mix(baseNoise, wave, uSmoothness*0.5+0.2)*0.8*globalFalloff;

// 2) 八个音域各自抬升（系数全部原样）
subLift   = uSubBass * smoothstep(25.0, 0.0, centerDist) * 5.0;
bassNoise = snoise(pos2D*0.1 - vec2(0.0, uTime*0.2));
bassRegion= smoothstep(35.0, 5.0, centerDist + bassNoise*5.0);
bassLift  = uBass * bassRegion * smoothstep(0.0,1.0, rnd + uDensity*0.5) * 4.0;
lowMidLift= uLowMid * (snoise(pos2D*0.05 + vec2(uTime*0.1,0.0))*0.5+0.5) * 2.5;
riverFlow = sin(pos2D.x*0.2 + pos2D.y*0.2 + snoise(pos2D*0.1)*2.0 - uTime*2.0);
midLift   = uMid * max(0.0, riverFlow) * 3.0;
highMidRegion = smoothstep(10.0, 45.0, centerDist);
if (fract(rnd*13.3) > 0.8) highMidLift = uHighMid * highMidRegion * fract(rnd*7.7) * 2.5;   // 只有 20% 的方块
audioElevation = subLift + bassLift + lowMidLift + midLift + highMidLift;
if (rnd > 0.99) audioElevation += uEnergy * 5.0;       // 1% 方块吃整体能量
audioElevation *= globalFalloff;
audioElevation = max(0.0, audioElevation - 0.2);
audioElevation *= uAmplitude;

// 3) 10 条涟漪（每条一个 vec4: x, z, startTime, ±strength；负数 = 白色涟漪）
for (int i=0; i<10; i++) {
  if (rd.w == 0.0) continue;
  white  = rd.w < 0.0;  strength = abs(rd.w);
  dist   = length(pos2D - rd.xy);
  age    = uTime - rd.z;
  curSpeed     = white ? 18.0 : 13.0;
  curWidth     = white ? 1.35 : 5.5;
  curFadeDist  = white ? 12.0 : 26.0;
  elevationScale = white ? 1.15 : 3.35;
  waveRadius = age*curSpeed;
  d = dist - waveRadius;
  rippleWave = exp(-d*d/curWidth);
  fade       = exp(-waveRadius/curFadeDist);
  lifeFade   = 1.0 - smoothstep(2.10, 4.80, age);
  rPulse     = rippleWave*fade*lifeFade*strength;
  rippleElevation += rPulse*elevationScale;
  white ? rippleIntensityWhite += rPulse : rippleIntensityNormal += rPulse;
}
elevation = idleElevation + audioElevation + rippleElevation;
pos.y = -0.5 + (position.y+0.5) * (1.0 + elevation);    // 盒子从底部拉高
```

地形片元着色器（`:423-505`）关键分支：

```glsl
bool isTop = vNormal.y > 0.5;
normElevation = clamp(vElevation/8.0, 0, 1);
warmBlend = smoothstep(0.0, 1.0, uWarmth*1.5 + (0.5 - centerDist/80.0));
zoneCore  = mix(uCoolCore, uWarmCore, warmBlend);
zoneEdge  = mix(uCoolEdge, uWarmEdge, warmBlend);
targetGlow= mix(zoneCore, zoneEdge, fract(rnd*11.0));
distFade  = 1.0 - smoothstep(40.0, 75.0, centerDist);
targetGlow= mix(targetGlow, mix(uCoolCore, vec3(1.0), 0.24), uBrightness*0.6);
currentGlow = mix(cBase2, targetGlow, normElevation) * uGlowIntensity * distFade;
currentGlow = mix(currentGlow, uRippleColor, clamp(vRippleAnim.x*0.82, 0, 0.72));
currentGlow = mix(currentGlow, vec3(1.0), vRippleAnim.y);
if (isTop) {
  topIntensity = smoothstep(0.0, 0.4, normElevation);
  if (fract(rnd*31.0) > 0.95 && normElevation < 0.1) topIntensity += uAir*2.0*twinkleMultiplier;
  edge = min(smoothstep(0.05,0.01,vUv.x)+smoothstep(0.95,0.99,vUv.x)
           + smoothstep(0.05,0.01,vUv.y)+smoothstep(0.95,0.99,vUv.y), 1.0);
  finalColor += currentGlow*edge*0.8*(topIntensity+0.3);
  if (fract(rnd*53.0) > 0.98 - smoothstep(0.3,1.0,uPresence)*0.1) {
    flashSync = sin(uTime*40.0 + rnd*100.0)*0.5+0.5;
    finalColor += mix(vec3(1.0), vec3(0.5,1.0,1.0), rnd)*flashSync*uPresence*(1.0+uSharpness*2.0)*twinkleMultiplier;
  }
  if (edge > 0.5 && fract(rnd*89.0 + uTime*2.0) > 0.98) finalColor += vec3(1.0)*uBrilliance*3.0*twinkleMultiplier;
} else {
  verticalFalloff = mix(1.0, 3.0, uSharpness);
  sideGlow = smoothstep(0.5/verticalFalloff, 0.0, distFromTop)*normElevation;   // 侧面只有顶部发光
  rimGlow  = smoothstep(0.03, 0.0, distFromTop)*normElevation;
}
aerialFog = smoothstep(30.0, 65.0, vDistance);
finalColor = mix(finalColor, mix(cBase1,cBase2,0.4), aerialFog*0.35);
alphaFade  = 1.0 - smoothstep(55.0, 78.0, vDistance);    // 边缘 55..78 淡出
```

浮空方块（`:913-944`）：`BoxGeometry(1,1,1)` × `floatingCount`（默认 80，范围 0..100）。每个块有固定 `x,y,z, baseScale, rotationSpeed, phase`（`initData`，`:581-608`）：

```js
pulseBlend = 1 - exp(-speedRate*dt),  speedRate = lerp(3.0, 36.0, speed/100);
floatingPulse += (kickEnvelope - floatingPulse) * pulseBlend;
sizeMix    = clamp(pulse*(0.5 + intensity*1.7), 0, 1);
pulseScale = lerp(lerp(0.12,0.75,minSize/100), lerp(0.45,3.2,maxSize/100), sizeMix);
每个块:
  bob = sin(time*(0.55 + rotationSpeed) + phase) * 0.45;
  pos = (x, y + bob + pulse*intensity*1.4, z);
  euler = (time*rs + phase, time*rs*0.7 + phase, time*rs*0.45);
  scale = baseScale * pulseScale;
```

流星与拖尾（`:946-997`、`:862-893`）：

```js
addMeteor(strength):  冷却 0.55s；x,z 随机半径 25 内；y = 30 + random*10；
                      speed = 1.0 + random*0.5 + strength*1.5
每帧: m.y -= m.speed*60*dt;  y<=0 时 addRipple(x,z,min(strength,1.2),true) + 10 个尾迹粒子
拖尾: TRAIL_MAX=200，每帧 70% 概率从流星位置生成；life += dt；scale 随 (1-life/maxLife) 线性衰减
```

### 颜色规则

- 主题来源二选一（`:741`）：`sonicUsesCustomGroundColors(fx)` 为真时用用户自定义四色（`sonicCustomGroundTheme`，`:178-189`），否则从**当前封面调色板**推导（`sonicCoverGroundTheme`，`:160-177`）：

```js
primary/secondary/highlight 来自 global.stageLyrics.coverPalette（或 palette）
base1   = primary.lerp('#05070c', 0.84)      // 封面色 ×16% + 近黑
base2   = base1.lerp(highlight, 0.14)
coolCore= primary.lerp('#ffffff', 0.08)
warmCore= secondary.lerp('#ffb15a', 0.18)
ripple  = highlight.lerp('#ffffff', 0.10)
coolEdge= coolCore.lerp(base1, 0.34)         // :745
warmEdge= warmCore.lerp(base1, 0.26)         // :747
```

- 全局发光强度（`:757-758`）：

```js
glow = fx.sonicGroundGlow (默认 68, 0..100)
uGlowIntensity = lerp(旧值, clamp(0.55 + glow*0.014 + fx.bloomStrength*0.22, 0.45, 2.2), 1-exp(-3*dt))
// glow=68, bloom=0.62 → 0.55+0.952+0.136 = 1.638
```

- 冷暖配比由音频动态决定：`uWarmth = low/(low+high)`，`uBrightness = high/(low+high)`，其中 `low = subBass+bass+lowMid+mid`、`high = presence+brilliance+air`（`:759-763`）
- 流星颜色 = `warmCore.lerp(#ffffff, 0.7)`；拖尾颜色 = `ripple`（`:767-768`）

### GDI+ 落地难点

- **24,336 个立方体，每个要 8 个顶点**：GDI+ 不能画 3D 盒子。正确做法是把每个方块**当成一个竖直四边形（billboard）或一个实心竖条**：屏幕上它其实就是「底部固定、顶部抬高的一条竖线/窄矩形」。因为相机俯角不大，可以用 `FillRectangle(x, yTop, w, h)` + 顶面用一条更亮的高光线近似 —— 观感能对上 90%。
- **`snoise(vec2)`**：这里是 2D 版（`:334-351`，`130.0*dot(m,g)` 版本），不是主粒子的 3D 版。C# 要两份实现，别混用。
- **10 条涟漪的 `exp(-d²/w)`**：GDI+ 直接算就行，但要注意 `w` 在白色涟漪时只有 1.35（很窄），需要足够的方块密度才有环形效果。
- **`gl_FragColor` 的 alpha 依赖 `vDistance`**：边缘 55..78 才淡出，所以地形必须有「雾化边界」。GDI+ 用逐方块 alpha 即可，不需要真雾。
- 这套东西**没有一处 is Canvas2D 可直接照搬**，是 13 个里移植成本最高的之一（仅次于模式 6）。若目标是「能跑」，建议先做只有 `idleElevation + subLift + bassLift` 的简化版。

---

## 10. 模式 8 — 音域回响（Wallpaper Engine，作者 CmzYa）

### 入口与数据

**这个模式在主仓库里没有渲染源码。** 它把 Wallpaper Engine 的移植作品用 `<iframe>` 嵌进来，主程序只负责推数据：

- `public/sonic-workshop-preset.js:1-818`，`INDEX = 8`（`:4`）
- 常量（`:5-17`）：

```js
var BRIDGE_SRC = 'vendor/sonic-workshop/mineradio-bridge.html';
var MOUNT_ID = 'sonic-workshop-layer';
var AUDIO_PUSH_INTERVAL_MS = 33;        // ~30Hz 推音频
var MEDIA_PUSH_INTERVAL_MS = 250;
var PROPERTIES_PUSH_INTERVAL_MS = 1000;
var WORKSHOP_THEME_TRANSITION_MS = 1280;
var WORKSHOP_AUDIO_TARGET_MAX_SAMPLE = 0.52;
var WORKSHOP_AUDIO_BODY_GAIN = 0.33;
var WORKSHOP_AUDIO_PEAK_GAIN = 0.12;
var WORKSHOP_AUDIO_GAMMA = 1.55;
var WORKSHOP_AUDIO_MIN_FLOOR = 0.035;
var WORKSHOP_AUDIO_LOW_LIFT = 0.035;
var WORKSHOP_AUDIO_PAUSED_GAIN = 0.12;
```

- 桥接页：`public/vendor/sonic-workshop/mineradio-bridge.html`（13,909 B）
- 真正的渲染代码：`public/vendor/sonic-workshop/assets/index-Z-j1MQ-r.js`（**1,262,837 B 打包产物**，WebGL）。主仓库**没有它的未压缩源码**，只在 `public/vendor/sonic-workshop/project.json`（8,615 B）里留了工程描述。
- 因此：**本模式的「每帧算法」在 paused 仓库内不可取证**（打包件已压缩混淆）。下面只写主程序侧的接口契约 —— 这才是移植时需要复刻的部分。

### 每帧算法（主程序侧：512 点音频整形）

`sonic-workshop-preset.js:708-749`：

```js
raw = 512 维 Uint8Array（analyser 频率数据）
inputGain = clamp(fx.sonicWorkshopInputGain ?? 82, 40, 100) / 100;
beat      = max(audioFrame.beat, audioFrame.kickEnvelope, audioFrame.triggerPulse);
bassDrive = max(audioFrame.subBass, audioFrame.bass);

for (i = 0; i < 512; i++) {
  idx = min(len-1, floor(i*len/512));          // 最近邻降采样到 512
  out[i] = shapeWorkshopAudioValue(rawBinValue(raw, idx), i, stats, beat, bassDrive) * inputGain;
}
if (!(playing && audio && !audio.paused)) out[k] *= 0.12;   // 暂停时压到 12%
```

单样本整形（`:700-706`）：

```js
body    = pow(clamp01((value - floor) / max(0.001, 1-floor)), 1.55);          // GAMMA
peak    = pow(clamp01((value - peakFloor) / max(0.001, 1-peakFloor)), 1.08);  // peakFloor 默认 0.38
lowLift = i < 36 ? (1 - i/36) * (beat*0.035 + bassDrive*0.022) : 0;
shaped  = body*0.33 + peak*0.12 + lowLift;
return clamp(shaped, 0, 0.52);
```

即：**512 个 0..0.52 的浮点样本，30 Hz 通过 `postMessage('mineradio-sonic-workshop-audio', {samples})` 推给 iframe**（`:751-757`）。

无 `raw` 时的降级（`:722-743`）：用 8 段（subBass/bass/lowMid/mid/highMid/presence/brilliance/air）线性插值到 512 点，`pow(clamp01(v), 1.35)*0.30 + lowLift`。

### 颜色规则

由 iframe 内部（打包件）决定，主程序只下发主题与调色属性。默认属性（`:18-48`）：

```js
theme: 'coral-mirage',
schemecolor: '0.3333333333333333 0.0196078431372549 0.3333333333333333',
peakColorEnabled: true, peakColorIntensity: 0.62, themeCycleInterval: 50,
gridSize: 320, audioIntensity: 1.15, responseRange: 1.3,
pulseEnabled: true, pulseSensitivity: 0.05, pulseCooldown: 0,
meteorEnabled: true, meteorSensitivity: 0.3, meteorCooldown: 60, meteorClickEnabled: true,
idleWaveEnabled: true, idleWaveDebounce: 1, idleWaveFadeDuration: 1,
cameraDistance: 80, autoRotateEnabled: true, autoRotateSpeed: 7,
cameraAngleX: 150, cameraAngleY: 30, showAlbumCover: true
```

主题切换有 `WORKSHOP_THEME_TRANSITION_MS = 1280` 的过渡（`:474-482`）。

### 时间与节拍驱动

- 音频：33 ms 一次（~30 Hz），推的是**已整形的 512 点包络**，不是原始频谱
- 媒体信息：250 ms 一次；属性（主题/参数）：1000 ms 一次
- 图层淡入淡出：一阶滤波，进 `7.5` / 出 `5.0`（`:765-768`）
- 暂停时整体 ×0.12 而不是停摆（`:744-746`）

### GDI+ 落地难点

- **不要试图移植这个模式**：渲染器是第三方打包件，主仓库拿不到可读源码，只能靠 `preview.gif`（914,209 B）反推观感。明确标注「源码未实现（主仓库内）」。
- 若一定要「像」：它的可见特征是 `gridSize: 320` 网格地形 + `cameraDistance: 80` + `cameraAngleX: 150 / cameraAngleY: 30` + `autoRotateSpeed: 7` + 可点爆的流星（`meteorSensitivity: 0.3`、`meteorCooldown: 60`）—— 骨架与模式 7 同类，可用模式 7 的移植版套这套参数近似。
- 唯一硬契约是那 512 个样本的整形公式（上面已给全），要接别的实现就按它喂数据。

---

## 11. 模式 9 — 月蚀圣环（ECLIPSE HALO）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:725-753`（判据 `uPreset < 9.5`，`:728`）
- 注释：`// Preset 9: ECLIPSE HALO — obsidian orbital reliquary`（`:726`）
- 输入：`aUv.y` 切成 **8 圈**（`floor(aUv.y*8.0)` = 圈号，`fract` = 圈内相对位置）、`aUv.x` = 每圈周向角
- 音频：`uBass`（日冕膨胀）、`uBeat`（冲击）、`uTreble`（闪烁/日冕亮度）
- 元数据：`presetMeta[9]` 的 accent `#e8c98d` / `#8fd8ff`（`00-preset-archive-data.js:12`）

### 每帧算法

```glsl
float ringIndex = floor(aUv.y * 8.0);
float ringLocal = fract(aUv.y * 8.0);
float ringN     = (ringIndex + 0.5) / 8.0;
float ringSeed  = hash11(ringIndex*19.73 + 2.1);
float theta     = aUv.x*2.0*PI + ringIndex*0.47 + t*(0.035 + ringN*0.026);   // 每圈转速不同

float eclipseDrive = smoothstep(0.06,0.76,uBass)*0.17 + uBeat*0.08;
float ridge = exp(-pow((ringLocal-0.5)/(0.17 + ringSeed*0.045), 2.0));       // 圈内中脊

float radius    = 0.92 + ringN*3.18 + (ringLocal-0.5)*0.24
                + eclipseDrive*(0.18 + ringN*0.34);
float eccentric = 0.49 + ringN*0.20;                    // 越外圈越扁
float xh = cos(theta)*radius*(1.18 + ringN*0.10);
float yh = sin(theta)*radius*eccentric;
float zh = (ringN-0.5)*1.34 + sin(theta*2.0 + ringSeed*6.0)*(0.10 + ringN*0.09);
float tilt = -0.34 + ringN*0.72;                        // 每圈倾角不同
float ct = cos(tilt), st = sin(tilt);
pos = vec3(xh, yh*ct - zh*st, yh*st + zh*ct);

vec3 coldRim     = vec3(0.48,0.82,1.0);                 // #7AD1FF 冷蓝
vec3 antiqueGold = vec3(0.93,0.72,0.38);                // #EDB861 冷金
vec3 haloColor = mix(coldRim, antiqueGold, smoothstep(0.18,0.84, ringN + sin(theta)*0.08));
haloColor = mix(haloColor, vec3(0.98,0.96,0.88), ridge*(0.28 + uTreble*0.18));
vColor = mix(coverColor*0.72, haloColor, 0.62 + ridge*0.20);

float corona = pow(0.5 + 0.5*sin(theta*(13.0 + ringIndex) - t*0.52 + ringSeed*9.0), 8.0);
vAlpha = (0.18 + ridge*0.74 + corona*(0.08 + uTreble*0.18))
       * smoothstep(0.02,0.14,aUv.y)
       * (1.0 - smoothstep(0.93,1.0,aUv.y));
maxRippleAmp = max(maxRippleAmp, ridge*(0.12 + eclipseDrive*0.20) + corona*uTreble*0.13);
```

### 颜色规则

- 冷蓝（`coldRim`）→ 金色（`antiqueGold`）的渐变由 `ringN + sin(theta)*0.08` 决定：**同一圈内沿周向还有微小的冷暖摆动**
- 冷金偏白 `vec3(0.98,0.96,0.88)` 只在 `ridge`（圈中脊）+ treble 时叠加
- 封面只占 28% 底色：`mix(coverColor*0.72, haloColor, 0.62 + ridge*0.20)`
- 亮度走 `uPreset > 8.5` 分支：`vBright = 0.86 + maxRippleAmp*0.52 + uEnergy*0.045 + uBeat*0.055`（`:915`）
- 粒子大小也走 `> 8.5` 分支：`authoredDrive = uBass*0.10 + uMid*0.08 + uTreble*0.12 + uBeat*0.10`，`sz = clamp(depthSize*(0.98+authoredDrive), 1.00, 4.85)`（`:964-967`）

### 时间与节拍驱动

| 参数 | 值 |
|---|---|
| 第 N 圈自转 | `t*(0.035 + ringN*0.026)`，外圈更快（0.035→0.061 rad/s） |
| 日冕脉动 | `sin(theta*(13+ringIndex) - t*0.52)` 的 8 次幂 → 极窄光弧 |
| 冲击 | `uBeat*0.08` 加到 `eclipseDrive`，使半径外扩最多 `0.34×(0.18+ringN*0.34)` |
| 波形层 | `sin(theta*2.0 + ringSeed*6.0)` 让每圈在 z 方向轻微起伏 |

### GDI+ 落地难点

- **8 个倾斜椭圆环**：GDI+ 用 `Graphics.Transform` 做旋转矩阵即可（每圈一个 `Matrix`：绕 y 轴倾斜 `tilt`，再绕 y 轴自转 `theta`）。但原版是 3D 点云叠加，不是描边椭圆——要点画成椭圆环上的点才有「圣环」质感。
- `eccentric = 0.49 + ringN*0.20` 是 y 方向压缩比，配合 `xh` 的 `(1.18+ringN*0.10)` 水平拉伸，得到扁而宽的轨环。
- `corona = pow(..., 8.0)` 是**只有很短的弧段会亮**，GDI+ 必须真的取 8 次幂，否则整圈都亮，观感差很多。
- 颜色为 `mix(coverColor*0.72, haloColor, 0.62+…)`：即使没有封面也必须有冷金环，`coverColor` 此时是 `defaultColor`（紫/粉/蓝），画面会偏紫 —— 原版就是这样。

---

## 12. 模式 10 — 雨幕霓虹（NEON DRIZZLE）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:755-784`（判据 `uPreset < 10.5`，`:758`）
- 注释：`// Preset 10: NEON DRIZZLE — refracted city rain`（`:756`）
- 输入：`aUv.x` → **52 列**雨丝（`floor(aUv.x*52.0)`），`aUv.y` → 沿雨丝的下落相位
- 音频：`uBass`（雨速）、`uTreble`（雨滴头部/抖动）、`uMid`（亮度）
- 元数据：accent `#67efff` / `#ff6bb5`（`00-pointer-archive-data.js:13`，即 `07-fx/00-preset-archive-data.js:13`）

### 每帧算法

```glsl
float column      = floor(aUv.x * 52.0);
float columnN     = (column + 0.5) / 52.0;
float columnLocal = fract(aUv.x * 52.0);
float rainSeed    = hash11(column*41.17 + floor(columnLocal*5.0)*7.9);

float rainSpeed = 0.026 + rainSeed*0.052 + smoothstep(0.08,0.76,uBass)*0.014;
float fall = fract(1.0 - aUv.y + t*rainSpeed + rainSeed*0.87);   // 下落相位 0..1

float xRain = (columnN - 0.5)*11.8 + (columnLocal - 0.5)*0.11;    // 左右 ±5.9
float yRain = (0.5 - fall) * 8.8;                                 // 上下 ±4.4
float cityDepth = mix(-3.8, 2.6, hash11(column*11.3 + 0.7));      // 每列固定景深
float wind    = sin(t*0.17 + column*0.63 + fall*3.4) * (0.08 + rainSeed*0.12);
float perspective = 0.76 + smoothstep(-3.8,2.6,cityDepth)*0.34;   // 0.76..1.10

pos = vec3((xRain + wind)*perspective,
           yRain,
           cityDepth + sin(fall*PI*2.0 + rainSeed*7.0)*0.05);

float dash     = pow(0.5 + 0.5*sin(fall*(52.0 + rainSeed*38.0) - t*0.32), 10.0);  // 雨丝断点
float dropHead = pow(0.5 + 0.5*sin(fall*17.0 + rainSeed*12.0), 18.0);             // 雨滴头部

vec3 neonA = vec3(0.20,0.88,1.0);   // 青
vec3 neonB = vec3(1.0,0.26,0.63);   // 品红
vec3 neonC = vec3(1.0,0.72,0.30);   // 琥珀
vec3 rainColor = mix(neonA, neonB, smoothstep(0.18,0.78,rainSeed));
rainColor = mix(rainColor, neonC, smoothstep(0.84,0.99,rainSeed));   // 约 16% 雨丝偏琥珀

vColor = mix(coverColor*0.82, rainColor, 0.58 + dash*0.18);
vAlpha = 0.09 + dash*0.40 + dropHead*(0.22 + uTreble*0.30);
vAlpha *= 0.58 + perspective*0.42;                       // 远处更淡
pos.x += dropHead*sin(t*0.8 + rainSeed*8.0)*uTreble*0.055;   // 头部横向抖动
maxRippleAmp = max(maxRippleAmp, dash*uMid*0.10 + dropHead*(0.10 + uTreble*0.22));
```

### 颜色规则

- 三条霓虹：青 `vec3(0.20,0.88,1.0)`、品红 `vec3(1.0,0.26,0.63)`、琥珀 `vec3(1.0,0.72,0.30)`
- 每列颜色由 `rainSeed` 一次定死（不随时间变色）；`smoothstep(0.18,0.78,rainSeed)` 让多数列落在青→品红之间，`smoothstep(0.84,0.99,rainSeed)` 只挑少数列成琥珀
- 封面占 42%：`mix(coverColor*0.82, rainColor, 0.58+dash*0.18)`
- `perspective` 同时压暗：`vAlpha *= 0.58 + perspective*0.42`（近 1.0、远 0.90）
- 亮度走 `uPreset > 8.5` 分支（同 §11）

### 时间与节拍驱动

| 参数 | 值 |
|---|---|
| 下落 | `t*rainSpeed`，`rainSpeed ∈ [0.026, 0.092]`（bass 最多 +0.014） |
| 断点频率 | `52.0 + rainSeed*38.0` rad/相位 |
| 雨滴头 | `17.0` rad/相位，18 次幂 |
| 风 | `sin(t*0.17 + column*0.63 + fall*3.4)`，幅度 `0.08~0.20` |
| 头部抖动 | `t*0.8` × treble |

### GDI+ 落地难点

- **这个模式最适合 Canvas2D/GDI+ 直接画**：本质是 52 条竖直短线段（每列 183 个粒子沿 `fall` 分布）。
  - 画法：对每列算 `xRain`，画一条半透明竖线，用 `LinearGradientBrush` 或分段 `DrawLine` 模拟 `dash` 断点
  - `dash = pow(sin(...), 10)` 意味着**一亮一暗占空比约 1:4**，用点画会得到虚线感，非常契合 GDI+
- 52 列 × 183 粒子 = 9516 个有效点（`aUv.x` 落到 52 个离散列，其余都在同一列内）
- `cityDepth` 决定透视缩放，GDI+ 等价于「越远的列越细、越淡、越短」——分三档参数即可（宽 1/2/3 px、alpha 0.5/0.75/1.0）
- `hash11(column*11.3 + 0.7)` 是每列一次的静态哈希，可初始化时算好存表

---

## 13. 模式 11 — 折光蝶群（PRISM FLOCK）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:786-818`（判据 `uPreset < 11.5`，`:789`）
- 注释：`// Preset 11: PRISM FLOCK — folded spectral migration`（`:787`）
- 输入：`aUv.y` 切成 **12 只蝴蝶**（`floor(aUv.y*12.0)` = 蝶号，`fract*2-1` = 翼展 y），`aUv.x*2-1` = 翼展 x
- 音频：`uMid`（振翅频率/幅度）、`uBeat`（振翅冲击）、`uTreble`（翼尖亮度）、`uBass`（蝶身亮度）
- 元数据：accent `#f0d7ff` / `#75e6d1`（`07-fx/00-preset-archive-data.js:14`）

### 每帧算法

```glsl
float flockIndex = floor(aUv.y * 12.0);
float wingY = fract(aUv.y*12.0)*2.0 - 1.0;      // -1..1
float wingX = aUv.x*2.0 - 1.0;                  // -1..1
float flockSeed = hash11(flockIndex*23.73 + 4.0);

// 12 只蝶按 4×3 排阵
float gx = mod(flockIndex, 4.0) - 1.5;          // -1.5,-0.5,0.5,1.5
float gy = floor(flockIndex / 4.0) - 1.0;       // -1,0,1
float migrate = t * (0.018 + flockSeed*0.018);  // 整群迁徙
vec2 flockCenter = vec2(gx*2.42 + sin(migrate + flockSeed*8.0)*0.48,
                        gy*2.10 + cos(migrate*0.83 + flockSeed*9.0)*0.36);

float ax = abs(wingX);
float wingMask = 1.0 - smoothstep(0.72, 1.18, abs(wingY) + ax*0.38);   // 翼形遮罩
float bodyMask = exp(-pow(wingX/0.075, 2.0)) * (1.0 - smoothstep(0.62,1.0,abs(wingY)));  // 躯干

float flap = sin(t*(0.72 + flockSeed*0.35) + flockIndex*1.7)
           * (0.34 + uMid*0.42 + uBeat*0.16);

float lx = sign(wingX) * (0.12 + pow(ax, 0.76)*0.88);   // 折纸翼径向分布
float ly = wingY * (0.48 + (1.0-ax)*0.22);
float lz = ax*(0.42 + flap) + (1.0 - abs(wingY))*0.08;  // 振翅 = z 位移
float heading = -0.20 + (flockSeed - 0.5)*0.70;         // 每只朝向不同
vec2 folded = mat2(cos(heading), -sin(heading), sin(heading), cos(heading)) * vec2(lx, ly);
pos = vec3(flockCenter + folded, (flockSeed-0.5)*3.4 + lz);

vec3 prismLeft  = vec3(0.42,0.94,0.82);   // 薄荷绿
vec3 prismRight = vec3(0.96,0.62,0.92);   // 淡紫粉
vec3 prism = mix(prismLeft, prismRight, smoothstep(-0.8,0.8,wingX));
prism = mix(prism, vec3(1.0,0.91,0.64), smoothstep(0.72,1.0,ax));   // 翼尖转金

vColor = mix(coverColor*0.78, prism, 0.60 + wingMask*0.18);
vAlpha = wingMask*(0.22 + (1.0-ax)*0.42 + uTreble*0.16) + bodyMask*0.68;
maxRippleAmp = max(maxRippleAmp, wingMask*(0.07 + abs(flap)*0.12) + bodyMask*uBass*0.12);
```

### 颜色规则

- 翼展从左到右：薄荷绿 `vec3(0.42,0.94,0.82)` → 淡紫粉 `vec3(0.96,0.62,0.92)`，映射为 `smoothstep(-0.8,0.8,wingX)`
- 翼尖（`ax > 0.72`）渐变到金 `vec3(1.0,0.91,0.64)`
- 躯干 `bodyMask` 单独加 0.68 的 alpha（`:816`），所以躯干比翼面更实
- 封面占 40%：`mix(coverColor*0.78, prism, 0.60+wingMask*0.18)`

### 时间与节拍驱动

| 参数 | 值 |
|---|---|
| 整群迁徙 | `t*(0.018~0.036)`，即 27~55 秒一个来回 |
| 振翅 | `sin(t*(0.72~1.07) + flockIndex*1.7)` |
| 振翅幅度 | `0.34 + uMid*0.42 + uBeat*0.16`，最大 0.92 |
| 振翅位移 | `lz = ax*(0.42+flap)` —— **翼尖（ax→1）扇动幅度最大**，躯干（ax→0）几乎不动，这就是「折纸」感的来源 |

### GDI+ 落地难点

- 12 只蝶 × 每只 183²/12 ≈ 2794 点。每只蝶本质是一个**局部 2D 翼形**（`lx, ly` 先在局部坐标算，再整体旋转 `heading`），完全可用 GDI+ 的 `Matrix.Rotate`。
- `flap` 只影响 `lz`（垂直翼面位移），2D 里等价于「翼面亮度/宽度随 `flap` 变化」。原版靠 3D 点前后错位产生「折痕」；GDI+ 可用 `flap > 0` 变亮、`flap < 0` 变暗近似。
- **12 只蝶的位置是 4×3 网格 + 正弦漂移**（`gx*2.42`, `gy*2.10`），整体观感是「阵列迁徙」而非「自由群飞」。改成随机位置就不像原版了。
- `bodyMask = exp(-(wingX/0.075)²)` 的 0.075 极窄，躯干只有中轴约 7% 宽；GDI+ 用一条 2px 竖线即可。

---

## 14. 模式 12 — 深海绽放（ABYSSAL BLOOM）

### 入口与数据

- 分支：`00-pointer-cover-particles.js:820-848`（判据 `else`，即所有 `≥ 11.5` 的值，`:823`）
- 注释：`// Preset 12: ABYSSAL BLOOM — bioluminescent tide crown`（`:821`）
- 输入：`aUv.y` = 花瓣径向（0=花心，1=花边），`aUv.x` = 周向角；`bloomR = pow(aUv.y, 0.72)` 做**非线性径向分布**（靠近花心更密）
- 音频：`uBass`（花冠张开）、`uBeat`（冲击）、`uTreble`（边缘发光）、`uMid`（丝状纹路）
- 元数据：accent `#75f0d0` / `#8178ff`（`07-fx/00-preset-archive-data.js:15`）

### 每帧算法

```glsl
float bloomR     = pow(aUv.y, 0.72);
float bloomTheta = aUv.x*2.0*PI + bloomR*0.72 + t*0.018;        // 螺旋扭转
float petalWave  = 0.5 + 0.5*cos(bloomTheta*9.0 - bloomR*3.8);  // 9 瓣
float bloomDrive = smoothstep(0.06,0.74,uBass)*0.26 + uBeat*0.10;
float radiusBloom= bloomR*(3.30 + bloomDrive)*(0.78 + petalWave*0.34);
float petalFold  = sin(bloomTheta*9.0 - bloomR*5.4 + t*0.13);
float bowl       = (1.0-bloomR)*1.12 - bloomR*bloomR*0.52;      // 碗状凹面

pos.x = cos(bloomTheta)*radiusBloom;
pos.y = sin(bloomTheta)*radiusBloom*0.82;                       // y 压扁 18%
pos.z = bowl + petalFold*(0.13 + bloomR*0.47) + sin(bloomTheta*3.0 + t*0.07)*0.08;
float bloomTilt = -0.30;                                        // 整体前倾
pos.yz = rotate(pos.yz, bloomTilt);

vec3 abyss  = vec3(0.12,0.58,0.56);   // 深海绿
vec3 violet = vec3(0.38,0.32,0.95);   // 紫罗兰
vec3 pearl  = vec3(0.82,1.0,0.94);    // 珍珠白
vec3 bloomColor = mix(abyss, violet, smoothstep(0.18,0.88, bloomR + petalWave*0.10));
float luminousEdge = smoothstep(0.64,0.98,bloomR) * (0.55 + petalWave*0.45);
bloomColor = mix(bloomColor, pearl, luminousEdge*(0.32 + uTreble*0.22));
vColor = mix(coverColor*0.72, bloomColor, 0.68);

float filament = pow(0.5 + 0.5*sin(bloomTheta*18.0 + bloomR*19.0 - t*0.26), 7.0);  // 生物荧光丝
vAlpha = (0.16 + petalWave*0.31 + filament*0.26 + luminousEdge*0.30)
       * smoothstep(0.01,0.10,bloomR);
maxRippleAmp = max(maxRippleAmp,
      petalWave*bloomDrive*0.18 + filament*uTreble*0.17 + luminousEdge*uMid*0.09);
```

### 颜色规则

- 三段色带：花心深海绿 `vec3(0.12,0.58,0.56)` → 中部紫罗兰 `vec3(0.38,0.32,0.95)` → 花边珍珠白 `vec3(0.82,1.0,0.94)`
- 绿/紫分界由 `bloomR + petalWave*0.10` 决定（`smoothstep(0.18,0.88)`），**分界随 `petalWave` 抖动**，形成生物荧光的不均匀感
- 珍珠白只在花边（`bloomR > 0.64`），强度 `0.32 + uTreble*0.22`
- 封面只占 32%（`0.68` 权重要给 `bloomColor`），是 13 个模式里**封面最弱**的
- 亮度/尺寸走 `uPreset > 8.5` 分支（`:915`、`:964-967`）

### 时间与节拍驱动

| 参数 | 值 |
|---|---|
| 螺旋 | `bloomR*0.72` 静态扭转 + `t*0.018` 缓慢旋转（约 5.8 分钟一圈） |
| 花瓣脉动 | `cos(bloomTheta*9.0 - bloomR*3.8)` 静态（无时间项），只有 `bloomDrive` 让它开合 |
| 花瓣折叠 | `sin(bloomTheta*9.0 - bloomR*5.4 + t*0.13)` |
| 荧光丝 | `sin(bloomTheta*18.0 + bloomR*19.0 - t*0.26)` 的 7 次幂 → 沿花瓣放射的细纹 |
| 低频开合 | `radiusBloom ∝ (3.30 + bloomDrive)`，bass 最大 +0.26 |

### GDI+ 落地难点

- **这是纯 2D 极坐标图案**（`pos.x/y` 由 `bloomTheta`/`radiusBloom` 直接给出，只有 z 做碗状/倾斜），最适合 GDI+：直接用 `GraphicsPath` 画 9 瓣花，或用 `PathGradientBrush` + 花瓣路径。
- `bowl = (1-bloomR)*1.12 - bloomR²*0.52` 让花心凹、花边上翘；`bloomTilt = -0.30` 是整体倾斜。GDI+ 等价于「y 方向压缩 + 整体 -17° 旋转」。
- `filament` 的 7 次幂 = 极窄亮线，GDI+ 必须用真实 `Math.Pow`，不能用 `sin` 近似。
- `petalWave` 用 `cos` 而非 `sin`，且**没有时间项**——花瓣形状是静态的，只有整体半径随 bass 缩放。移植时别加时间进去。

---

## 15. 频谱与节拍

### 15.1 AnalyserNode 配置（两套）

`public/js/modules/00-state/00-core-stores.js:8-11`：

```js
var FFT_SIZE = 2048;
var BEAT_FFT_SIZE = 2048;
```

`public/js/modules/05-playback/08-audio-graph-controls.js:175-183`：

```js
analyser     = audioCtx.createAnalyser();
beatAnalyser = audioCtx.createAnalyser();
analyser.fftSize = FFT_SIZE;                 // 2048
analyser.smoothingTimeConstant = 0.58;
beatAnalyser.fftSize = BEAT_FFT_SIZE;        // 2048
beatAnalyser.smoothingTimeConstant = 0.10;
```

（`18-cuefield-automix-integration.js:445-448` 是同一套配置的重复创建；那里 `beatAnalyser` 的默认值写成 `1024`，但实际用的是 `BEAT_FFT_SIZE`＝2048。）

- **`fftSize = 2048` → `frequencyBinCount = 1024`**，`binHz = sampleRate/2048`，44.1 kHz 下 **≈ 21.53 Hz/bin**
- 主 `analyser` 的 `smoothingTimeConstant = 0.58`（平滑，给画面用）
- `beatAnalyser` 的 `smoothingTimeConstant = 0.10`（几乎不平滑，给鼓点检测用）—— **两个 analyser 分工是这套节拍系统的关键**
- 取数：`analyser.getByteFrequencyData(frequencyData)`（`11-main-loop.js:364`）+ `analyser.getByteTimeDomainData(timeDomainData)`（`:365`）

### 15.2 主循环的六个频段（`11-main-loop.js:366-391`）

注释先给了旧划分（`:350-354`）：

```
bin = sampleRate / fftSize = 44100/2048 ≈ 21.5Hz
kick 60-150Hz → bin 3-7 (用前 5 个 bin)
vocal 200-3000Hz → bin 9-140
mid 乐器 3000-6000Hz → bin 140-280
treble 6000Hz+ → bin 280+
```

实际代码用 `beatBandRms` 的频率边界版：

```js
kickEnd  = 7;                         // 60-150 Hz
vocalEnd = Math.min(len, 140);        // 200-3000 Hz
midEnd   = Math.min(len, 280);        // 3-6 kHz

subKick  = beatBandRms(frequencyData, sampleRate, fftSize, 38,   74);      // 超低
kickCore = beatBandRms(frequencyData, sampleRate, fftSize, 52,   165);     // kick 核心
kickBody = beatBandRms(frequencyData, sampleRate, fftSize, 165,  420);     // kick 身体
bKick    = Math.min(1, kickCore*0.86 + subKick*0.42 + kickBody*0.10);
voc      = beatBandRms(frequencyData, sampleRate, fftSize, 420,  2600);     // 人声
mInst    = beatBandRms(frequencyData, sampleRate, fftSize, 2600, 6200);     // 中高乐器
tHigh    = beatBandRms(frequencyData, sampleRate, fftSize, 6200, Math.min(16000, sampleRate/2));
```

`beatBandRms` 实现（`public/js/modules/01-scene/02-beat-camera-runtime.js:366-390`）：

```js
binHz = sampleRate/fftSize;
a = Math.max(1, Math.floor(hz0/binHz));
b = Math.min(data.length-1, Math.ceil(hz1/binHz));
for (i = a..b step stride) { v = data[i]/255; sum += v*v; count++; }
return Math.sqrt(sum/count);        // 该频段 RMS，范围 0..1
```

即：**不是能量求和，是 RMS**；且 `data[i]` 先除 255 归一。

RMS 能量（时域，`11-main-loop.js:373-380`）：

```js
for (j = 0; j < timeDomainData.length; j += stride) {
  tv = (timeDomainData[j] - 128) / 128;
  rms += tv*tv;
}
rms = Math.sqrt(rms / rmsCount);
```

### 15.3 峰值跟踪与归一化（`11-main-loop.js:393-402`）

```js
bassPeak   = Math.max(bassPeak  *0.994, bKick, 0.030);   // 每秒衰减 0.6%
midPeak    = Math.max(midPeak   *0.993, mInst, 0.026);
treblePeak = Math.max(treblePeak*0.992, tHigh, 0.018);
energyPeak = Math.max(energyPeak*0.995, rms,   0.030);

rb = Math.min(1, Math.pow(bKick / Math.max(0.038, bassPeak*0.66),   0.78));
rm = Math.min(1, Math.pow(mInst / Math.max(0.025, midPeak*0.70),    0.86));
rt = Math.min(1, Math.pow(tHigh / Math.max(0.020, treblePeak*0.74), 0.92));
re = Math.min(1, Math.pow(rms   / Math.max(0.034, energyPeak*0.68), 0.82));
```

四个指数 `0.78 / 0.86 / 0.92 / 0.82` 是各自的压缩曲线（<1 表示放大弱信号），分母里的 `0.66 / 0.70 / 0.74 / 0.68` 是「相对峰值」而非绝对峰值 —— 安静段落也有起伏。

### 15.4 包络与 onset（`11-main-loop.js:404-406`、`:479-488`）

```js
bassOnset   = Math.max(0, rb - smoothBass);        // 上升沿
energyOnset = Math.max(0, re - prevEnergy);
prevEnergy  = prevEnergy*0.88 + re*0.12;           // 慢跟随

function env(prev, next, attack, release) {
  var k = next > prev ? attack : release;
  return prev + (next - prev) * k;
}
smoothBass   = env(smoothBass,   Math.min(0.82, rb*0.78 + re*0.025), 0.28, 0.075);
smoothMid    = env(smoothMid,    Math.min(0.68, rm*0.64 + re*0.025), 0.18, 0.060);
smoothTreb   = env(smoothTreb,   Math.min(0.56, rt*0.54),            0.18, 0.055);
smoothEnergy = env(smoothEnergy, Math.min(0.72, re),                 0.16, 0.055);
```

**这四个 (attack, release) 就是全局包络系数**：

| 通道 | attack | release | 上限 |
|---|---|---|---|
| bass | 0.28 | 0.075 | 0.82 |
| mid | 0.18 | 0.060 | 0.68 |
| treble | 0.18 | 0.055 | 0.56 |
| energy | 0.16 | 0.055 | 0.72 |

> 这些是**每帧插值系数**，不是时间常数。音频分析跑在 `audioStepDt` 上（`consumeFrameGate`，`11-main-loop.js:357`），30/60 fps 下实际攻击时间约 2~4 帧。

节拍脉冲（`11-main-loop.js:455`）：

```js
beatPulse *= Math.pow(0.36, audioStepDt);      // 每帧衰减到 36%
```

半衰期 `ln(0.5)/ln(0.36) ≈ 0.68` 帧（60fps 下约 11 ms，非常快）。无音频时（`:524`）：`beatPulse *= Math.pow(0.82, dt*60)`。

### 15.5 输出到 uniform 的值（`11-main-loop.js:536-564`）

```js
audioEnergy = Math.max(smoothEnergy, beatPulse*0.30);
bass   = Math.min(0.90, smoothBass*1.05 + beatPulse*0.18) * fx.intensity;
mid    = Math.min(0.72, smoothMid*1.12)                   * fx.intensity;
treble = Math.min(0.62, smoothTreb*1.20)                  * fx.intensity;

if (fx.preset >= 4) {                          // 4..12 走重映射
  wallpaperAudio    = (fx.preset === 5);
  authoredParticles = (fx.preset >= 9 && fx.preset <= 12);
  ringBassGain   = wallpaperAudio ? 1.10 : (authoredParticles ? 1.32 : 1.58);
  ringMidGain    = wallpaperAudio ? 1.16 : (authoredParticles ? 1.48 : 1.82);
  ringTrebleGain = wallpaperAudio ? 1.34 : (authoredParticles ? 1.72 : 2.28);
  ringBeatGain   = wallpaperAudio ? 0.18 : (authoredParticles ? 0.31 : 0.42);
  ringBass   = smoothBass*ringBassGain + beatPulse*ringBeatGain - smoothMid*0.16 - smoothTreb*0.06;
  ringMid    = smoothMid*ringMidGain   - smoothBass*0.14 - smoothTreb*0.07;
  ringTreble = smoothTreb*ringTrebleGain - smoothMid*0.10 - smoothBass*0.05;
  bass   = Math.pow(clamp01((ringBass  -0.050)/0.58), 0.72) * fx.intensity;
  mid    = Math.pow(clamp01((ringMid   -0.045)/0.46), 0.78) * fx.intensity;
  treble = Math.pow(clamp01((ringTreble-0.030)/0.34), 0.84) * fx.intensity;
  if (wallpaperAudio)         { bass=min(bass,0.46*I); mid=min(mid,0.40*I); treble=min(treble,0.36*I); beatPulse*=0.34; }
  else if (authoredParticles) { bass=min(bass,0.72*I); mid=min(mid,0.62*I); treble=min(treble,0.58*I); beatPulse*=0.72; }
}
```

`I = fx.intensity`（默认 `0.85`）。**这就是为什么同一个音频输入，preset 0-3 与 preset 9-12 看起来强弱完全不同**：4 以上用带交叉抑制（`- smoothMid*0.16` 等）的重映射，且指数从线性变成 `0.72/0.78/0.84` 压缩。

### 15.6 8 段音域监视器（sonic 模式专用）

`public/js/modules/03-beat/06-sonic-audio-monitor.js`。频段定义 `:43-52`：

```js
var SONIC_AUDIO_BAND_EDGES = [
  ['subBass',      32,    58],
  ['bass',         58,   118],
  ['lowMid',      118,   260],
  ['mid',         260,   720],
  ['highMid',     720,  1800],
  ['presence',   1800,  4200],
  ['brilliance', 4200,  9000],
  ['air',        9000, 16000]
];
var SONIC_AUDIO_BASE_BINS = 512;          // 内部把频谱重采样到 512 个基 bin
```

另有 6 个鼓点窗口（`:53-60`）：`Deep 36-82(bias 1.04)`、`Club 46-118(1.22)`、`Kick 54-142(1.16)`、`Punch 68-156(1.02)`、`Body 86-190(0.86)`、`Wide 38-155(0.78)`。

鼓点包络（`:321-339`）：

```js
noiseFloor += (raw - noiseFloor) * blend(raw > noiseFloor ? 1.15 : 0.35, dt);
kickLevel   = clamp01(raw - noiseFloor - 0.025);      // 减底噪再扣 0.025
breathTarget= Math.min(0.11, kickLevel*0.18);          // 呼吸下限
onsetTarget = onset ? Math.max(0.48, kickLevel*0.95) : 0;
targetEnvelope = Math.max(breathTarget, onsetTarget);
envelopeRate = targetEnvelope > kickEnvelope ? 42 : 11.5;   // 攻击 42 / 释放 11.5（每秒）
kickEnvelope = max(breathTarget, kickEnvelope + (targetEnvelope-kickEnvelope)*blend(envelopeRate, dt));
```

鼓点检测链（`:341-402`）：

```
windowLevels[6] = 6 个窗口的加权 RMS
nextScores[i]   = prevScore[i]*0.945 + flux_i * bias_i * (0.70 + dominanceBoost*0.70)
activeWindow    = argmax(nextScores)（需超过当前 1.10 倍才切换）
rawFlux         = max(0, level[active] - prevLevel[active])
smoothedFlux    = smoothedFlux + (rawFlux-smoothedFlux)*0.46
threshold       = max(thresholdFloor, avg(fluxHistory 40 帧) + stdDev*thresholdStdDevGain)
drumGate        = lowGate > 0.045 && (lowDominance > 0.78 || lowGate > vocalMask*1.04 || kickSub > 0.085)
onset           = cooldown<=0 && drumGate && (instantRise || peakConfirm)
cooldownRemaining = onset ? 0.12 : cooldownRemaining
```

灵敏度参数（`:278-296`）：`strict {2.6, 0.05, 0.07}` / `normal {1.8, 0.028, 0.045}` / `sensitive {1.1, 0.016, 0.025}`（`{thresholdStdDevGain, thresholdFloor, minTriggerFlux}`），按 `sensitivity` 在 strict→normal→sensitive 间插值。

### 15.7 C# 侧需要复刻的最小集合

如果目标只是「让 13 个模式动起来」，C# 必须实现的只有：

1. `AnalyserNode` 等价物：`fftSize=2048`、`smoothing=0.58` 的 FFT（1024 bin）+ 时域 RMS
2. `beatBandRms(hz0, hz1)`：6 个频段（38-74 / 52-165 / 165-420 / 420-2600 / 2600-6200 / 6200-16000）
3. 4 个峰值跟踪 + 4 条归一化曲线（§15.3 全部常数）
4. 4 条 `env(attack, release)` 包络（§15.4 表）
5. `beatPulse`（`*= pow(0.36, dt)`）+ 可选的鼓点检测（§15.6）
6. `preset >= 4` 的重映射表（§15.5）

这 6 项加起来不到 200 行 C#，是整份规格里性价比最高的部分 —— **所有 12 个模式共用它**。

---

## 16. 附录

### 16.1 主粒子 uniform 默认值（`00-pointer-cover-particles.js:325-370`）

| uniform | 默认值 | 含义 |
|---|---|---|
| `uTime` | 0 | 秒 |
| `uBass` / `uMid` / `uTreble` | 0 | §15.5 输出 |
| `uBeat` | 0 | beatPulse |
| `uEnergy` | 0 | audioEnergy |
| `uBurstAmt` | 0 | 切预设脉冲 0..1，每帧 ×0.90 |
| `uVinylSpin` | 0 | 唱片自转角 |
| `uPreset` | 0 | 0..12 |
| `uIntensity` | 0.85 | 强度滑块 |
| `uDepth` | 1.0 | AI 深度位移 |
| `uPointScale` | 1.0 | 点大小 |
| `uSpeed` | 1.0 | 全局时间倍速 |
| `uTwist` | 0 | 仅 SILK 生效 |
| `uColorBoost` | 1.1 | gamma 提亮 |
| `uScatter` | 0 | 离散抖动 |
| `uCoverRes` | 1.0 | 实际 = `coverResolution` 1.55 |
| `uBgFade` | 0.20 | 背景压暗 |
| `uBloomStrength` | 0.62 | 辉光强度 |
| `uBloomSize` | 2.65 | 辉光点大小倍数 |
| `uTintColor` | `#9db8cf` | 冷蓝 |
| `uTintStrength` | 0 | 染色强度 |
| `uColorMixT` | 1.0 | 切歌颜色过渡 |
| `uHasCover` | 0 | 有无封面 |
| `uHasDepth` | 0 | 有无深度图 |
| `uEdgeEnabled` | 1 | 边缘增强开关 |
| `uAiBoost` | 0 | AI 深度增益 |
| `uPixel` | devicePixelRatio | |
| `uAlpha` | 0 | 启动淡入 |
| `uParticleDim` | 1 | 预设级压暗 |
| `uBackdropAdapt` | 0.72 | 亮底抗糊 |
| `uLoading` | 0 | 加载形态混合 |

FX 根默认值（`public/js/modules/00-state/04-fx-defaults.js:10-16`）：

```js
preset: 0,            // 0..8 legacy series; 9=halo, 10=neon rain, 11=prism flock, 12=abyssal bloom
intensity: 0.85,
depth: 0.2,
coverResolution: 1.55,
point: 1.0, speed: 1.0, twist: 0.0, color: 1.10, scatter: 0.0, bgFade: 0.20,
bloomStrength: 0.62,
```

同文件 sonic 相关默认：`sonicGroundMotionSpeed: 50`（`:99`）、`sonicGroundDepth: 62`（`:103`）、`sonicGroundFloatingIntensity: 36`（`:120`）、`sonicGroundFloatingSpeed: 59`（`:123`）、`sonicWorkshopAudioIntensity: 1.15`（`:133`）、`sonicWorkshopPeakIntensity: 0.62`（`:135`）。

### 16.2 三个跨模式的辅助层

| 层 | 常量 | 源码 | 何时可见 |
|---|---|---|---|
| 背景星河 | `BACKGROUND_STAR_RIVER_COUNT = 1400` | `00-pointer-cover-particles.js:1057-1183` | 除 preset 5、7 外都有；preset 8 = 0.28 / 6 = 0.38 / 9 = 0.12 / 10 = 0.18 / 11 = 0.10 / 12 = 0.16 / 其余 0.34（`:1160-1171`） |
| 浮空粒子 | `FLOAT_COUNT = 1300` | `01-float-skull-backcover.js:2-148` | preset 6/8 时关闭（`11-main-loop.js:631`） |
| 封面背面粒子 | `BACK_COVER_COUNT = 3000`，放在 z = -1.5…-1.9 | `01-float-skull-backcover.js:691-737+` | 同浮空层 |

这三层都是 `THREE.Points` + 低透明度混合，GDI+ 移植优先级最低（只贡献「氛围」）。

### 16.3 GDI+ 通用落地策略

**① `THREE.AdditiveBlending`（canvas 的 `lighter`）没有直接等价物**
GDI+ 只有 `CompositingMode.SourceOver` / `SourceCopy`，没有加法。三种做法：
- `LockBits` 逐像素手算 `dst = min(255, dst + src*alpha)` —— 最准，只对辉光层用
- `ImageAttributes.SetColorMatrix` 把黑色变透明再 `SourceCopy` —— 只能近似
- 最实用：**辉光层单独渲染到一张 32bppArgb 位图，再整张以「黑底加法」合成**（`LockBits` 一次算完整张）

**② `shadowBlur` / 辉光**
原版根本没有 `shadowBlur`。辉光来自「同一几何体、点大小 ×2.65、`tex.a²`、加法混合」的 bloom 副本（§0.7）。GDI+ 等价做法：
- 预生成一张放大的模糊圆点贴图（对 64×64 做两次盒式模糊）
- 或用 `PathGradientBrush` 画大半径低透明度圆

**③ `createRadialGradient`**
原版只有一处（圆点贴图，`00-pointer-cover-particles.js:197-210`）。GDI+ 用 `PathGradientBrush`：

```csharp
var pg = new PathGradientBrush(ellipsePath);
pg.CenterColor   = Color.FromArgb(245, 255, 255, 255);
pg.SurroundColors = new[]{ Color.FromArgb(0, 255, 255, 255) };
```

但更推荐直接烘焙成 64×64 PNG 资源，零运行时开销。

**④ WebGL 顶点着色器**
所有位移都是逐粒子可算的算术。GDI+ 的性能红线约 **每帧 2~4 万个点的简单运算**（用 `LockBits` + `unsafe` 直写像素）。183²=33489 已在红线边缘，建议：
- 主粒子层用 88~120 的网格（7744~14400 点）而不是 183
- 或 `Parallel.For` 分行并行写像素

**⑤ 颜色空间**
shader 全程是线性 0..1 的 `vec3`，没有做 sRGB 转换；`clamp(col, 0, 1.6)` 允许超亮（靠显示器裁切）。GDI+ 对应 `Color.FromArgb(a, Clamp255(r*255), …)`，超过 255 直接夹断 —— 原版也是这样被裁的。

### 16.4 与维护中 fork（Mineradio-Vision）的差异

- fork 的 `public/` 下**没有** `js/`、`index.html`、`sonic-topography-preset.js`、`sonic-workshop-preset.js`
- 新增 `public/folia-mods/hanabi/`、`public/folia-mods/machi/` 两套 **Pixi/Machi** 可视化插件（大量 `components_visualizer_*` 文件）
- 新增 `native/mineradio-bpm/src/{bpm.h, dj_beatmap.h, dj_energy.h, fft.h, wasapi_sink.h, bpm_native.cpp}` —— 把节拍分析搬到了原生层（WASAPI 环回）
- 结论：**fork 是另一套架构，不能作为「源码行号」的取证对象**。本文所有行号只对 paused 的 commit `649c787` 有效。

### 16.5 本次取证的已知空白（明确标注，不猜）

以下位置没有展开到行级细节，移植时如需 1:1 复刻要再查一次源码：

| 位置 | 内容 | 影响 |
|---|---|---|
| `00-pointer-cover-particles.js` 未展开段 | `updateRipples(dt)`、`updateFloatLayer(dt)`、`tickPresetTransition()` 的实现 | SILK 涟漪的触发来源与浮空层算法 |
| `01-float-skull-backcover.js:659` | `skullBreathOffset(uTime, shelfComposition)` | 骷髅轻微呼吸漂移 |
| `sonic-topography-preset.js:581-608` | `initData(floatingCount)` 的随机分布 | 浮空方块初始位置（观感，不影响公式） |
| `sonic-workshop-preset.js:130-700` | 主题色映射、`pushProperties/pushMedia` 属性表 | 模式 8 的 iframe 契约细节 |
| `public/vendor/sonic-workshop/assets/index-Z-j1MQ-r.js` | 模式 8 的真实渲染 | **不可取证（1.26MB 打包件）** |
| `00-pointer-cover-particles.js:929-955` | 加载形态（雾状微尘流） | 魔数已全部记录，但仅在加载时生效，非稳态观感 |



