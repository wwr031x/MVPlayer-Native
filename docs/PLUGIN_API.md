# MVPlayer 插件开发文档

> 目标是让 AI 能直接读懂并写出可用的插件。所有接口都在 `src\Core\Plugin.cs` 里。

## 一、插件是什么

一个插件就是一个 **.NET 程序集（dll）**，放在：

```
C:\Users\<你>\AppData\Local\MVPlayerNative\plugins\
```

启动时自动加载，加载失败只会在日志里记一条，不会影响主程序。
插件日志前缀是 `[plugin]`，日志文件在 `...\MVPlayerNative\logs\app.log`。

## 二、最小插件（10 行）

```csharp
using System.Drawing;
using MVPlayerNative.Core;

[MVPlugin("hello", "打个招呼")]
public sealed class HelloPlugin : MVPluginBase
{
    public override void Load(IPluginHost host)
    {
        base.Load(host);
        Host.Toast("Hello from plugin!");
    }
}
```

## 三、扩展点：实现哪个接口就能干哪种事

`MVPluginBase` 是所有插件的基类，下面这些接口**按需实现**，没实现的能力就不生效。

| 接口 | 能力 | 关键成员 |
|---|---|---|
| `MVPluginBase.VizPaint` | **可视化模式** | `VizIds` / `VizNames` / `VizHints` / `VizPaint(id, g, w, h, frame)`；需要拖动/滚轮交互可重写 `VizMouseDown/Move/Up/Wheel(id, x, y[, delta])`，坐标是画布局部坐标 |
| `IViewPlugin` | **自定义页面/UI** | `ViewIds` / `ViewNames` / `PaintView(id, g, area, frame)` / `OnViewClick(id, x, y, button)` |
| `ISourcePlugin` | **新音乐平台/数据源** | `SourceId` / `SourceName` / `SourceColor` / `Search(kw, limit)` / `ResolveStreamUrl(song)` |
| `IAuthPlugin` | **登录/鉴权** | `AuthId` / `IsLoggedIn` / `LoginUrl()` / `OnLoginResult(payload)` / `Logout()` |
| `ICommandPlugin` | **命令/快捷键** | `CommandIds` / `CommandNames` / `Execute(id)` |
| `IDspPlugin` | **音频后处理** | `Process(float[] samples, int channels)` |
| `IThemePlugin` | **主题/皮肤** | `Background` / `Card` / `Text` / `Accent` / `CornerRadius` |
| `IGlassSurfacePlugin` | **玻璃面板渲染** | `PaintGlass(Graphics g, Bitmap frame, GlassSurface surface)`；宿主把当前帧缓冲与每个玻璃面的位置 / 圆角 / 缩放 / 染色 / 按压 / 透明度传入，返回 `true` 表示接管该面板绘制（v1.0.11+） |
| `MVPluginBase.Tick` | **每帧回调** | `Tick(double dt)` |
| `MVPluginBase.PaintOverlay` | **全局浮层** | `PaintOverlay(g, area, frame)` |

一个插件可以同时实现多个接口。例如「网易云插件」可以同时是 `ISourcePlugin` + `IAuthPlugin`。

## 四、画可视化：VizFrame 里有什么

```csharp
public sealed class VizFrame
{
    public float Time;      // 秒
    public float Energy;    // 0..1 总能量
    public float Bass;      // 0..1 低频
    public float Mid;       // 0..1 中频
    public float Treble;    // 0..1 高频
    public float Beat;      // 0..1 节拍脉冲（鼓点那帧跳到高位再衰减）
    public float[] Level8;  // 8 段频谱 0..1
    public Image Cover;     // 当前封面，可能为 null
    public Color Tint;      // 主题色
    public int Width, Height;
    public float UiScale;   // 整窗 UI 缩放（逻辑像素 -> 物理像素）；满铺模式下画布为物理像素
}
```

声明 `public bool VizFullBleed => true`（普通公开属性，不要写 `override`；不要在插件里直接引用 `VizFrame.UiScale`，用反射读取）可以让该模式在新版宿主上铺满整个窗口（含液态玻璃顶栏与悬浮播放胶囊背后，消除上下黑边），
新版宿主会按物理像素 1:1 渲染并把 `w/h`、鼠标坐标换算为物理画布坐标；旧版宿主没有满铺通道，会自动退回可视化舞台区域按普通逻辑坐标渲染，同一份 DLL 全版本可装。
新版宿主优先读取虚属性 / 反射读取插件声明的 `VizFullBleed`；默认不声明则保持原舞台区域与逻辑坐标不变。参考实现见 `plugins-src/SilkFlow/`。

`Level8` 频率分法：
`[0]` 20-60Hz `[1]` 60-150 `[2]` 150-400 `[3]` 400-1k `[4]` 1k-2.5k `[5]` 2.5k-5k `[6]` 5k-10k `[7]` 10k-16k

## 五、宿主能干什么：IPluginHost

```csharp
Host.NowPlaying      // 当前歌曲（Song，可能 null）
Host.PositionSec     // 播放位置（秒）
Host.Volume          // 0..1
Host.IsPlaying       // 是否在播
Host.Play(song)      // 播一首
Host.TogglePause()   // 暂停/继续
Host.Next() / Prev()
Host.SetVolume(v)
Host.Search(keyword) // 聚合搜索，返回 List<Song>
Host.Toast(msg)      // 右下角提示
Host.Invalidate()    // 请求重绘
Host.Log(msg)        // 写日志
Host.DataDir         // 插件私有目录（已创建）
```

## 六、编译插件

在项目根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-plugin.ps1 plugins-src\你的插件目录
```

它会：
1. 找 `plugins-src\<目录>\**\*.cs`
2. 用 `csc.exe /target:library /r:MVPlayer.exe` 编成 dll
3. 输出到 `%LOCALAPPDATA%\MVPlayerNative\plugins\<目录名>.dll`

**前提：主程序 `MVPlayer.exe` 必须先编译过一次**（插件引用它的契约类型）。

然后重启 MVPlayer，日志里搜 `[plugin]` 就能看到加载结果。

## 七、写插件必须注意（踩过的坑）

1. **C# 5 语法**：禁用 `$""`、`nameof`、`?.`、表达式体、自动属性初始化、`out var`
2. **源码存成 UTF-8 带 BOM**，否则中文乱码
3. **`Pen2.RoundRect` 返回的 GraphicsPath 有缓存陷阱** —— 可能返回已 Dispose 的对象，`g.SetClip(path)` 会抛 `ArgumentException 参数无效`。要裁剪就用 `g.SetClip(rect, CombineMode.Intersect)`
4. **别用 `MeasureString` 逐字符测宽度** —— 长句 60 字就是 60 次调用，会卡死 UI。等宽字体用 `lw / line.Length` 估算
5. **`VizPaint` 每帧都会调用**，别在里面做 IO、下载、`Thread.Sleep`
6. **不要在插件里抛异常**（宿主会兜住，但那段绘制就没了）；需要报错用 `Host.Log`

## 八、给 AI 的提示词模板

```
你给 MVPlayer 写一个插件。项目 API 定义在 src\Core\Plugin.cs（只读参考，不要改）。

要求：
- 插件类继承 MVPluginBase，加 [MVPlugin("唯一id", "中文名")]
- 实现 <需要的接口，比如 VizPaint 做可视化>
- 严格遵守 C# 5 语法（禁 $""、?.、nameof、表达式体、自动属性初始化）
- 源码放 plugins-src\<插件名>\<类名>.cs，UTF-8 带 BOM

功能：<描述你要的效果>

画图可用：Graphics 的 FillRectangle/FillPolygon/DrawLine、Host.Tint 做配色、
VizFrame.Level8 做频谱驱动。参考示例：plugins-src\OfficialViz（极光/粒子歌词/光谱带/星云四个模式都在这个工程里）。
```

> 可视化约定（2026-12-09 起）：`VizPaint` 拿到的 Graphics 已经 `Clear(Theme.Bg)`，
> 画面整块归插件所有，宿主管线不会再压封面模糊或黑遮罩。
> 想用现成的封面点云就调 `Host.PollCloud()` + `Host.CloudCount`，别再自己采样封面。

## 九、现有示例

`plugins-src\OfficialViz\` —— 同一个工程里四个模式，按复杂度从低到高：
`OfficialVizSpectrum.cs`（八段柱 + 倒影，最适合当模板）→ `OfficialVizNebula.cs`（封面点云三维投影）。
编译后可视化面板里会多出「光谱带」「星云」两个模式。

## 十、数据源 / 登录插件（示例：SampleSource）

`plugins-src\SampleSource\SampleSource.cs` 演示了怎么把一个新的音乐平台接进来：

```csharp
[MVPlugin("sample-source", "示例数据源")]
public sealed class SampleSourcePlugin : MVPluginBase, ISourcePlugin, IAuthPlugin
{
    public string SourceId    { get { return "demo"; } }
    public string SourceName  { get { return "示例源"; } }
    public Color  SourceColor { get { return Color.FromArgb(255,120,200,255); } }

    public List<Song> Search(string keyword, int limit) { ... }
    public string ResolveStreamUrl(Song song) { ... }   // 返回直链，null 表示解析不了
}
```

接进去之后宿主会自动做这些事：
1. 插件源的 `SourceId` 加进「可搜索平台」列表
2. **顶栏多出一个 tab**（显示 `SourceName`，用 `SourceColor` 上色）
3. `SrcTab = 全部` 的聚合搜索把插件源也算进去
4. 播放时主源解析失败会尝试插件源

登录接口（`IAuthPlugin`）：宿主拿到 `LoginUrl()` 后自己决定怎么展示（弹窗/浏览器），
拿到的结果原样回调 `OnLoginResult(payload)`，payload 格式由插件自己定（token / cookie / 二维码 key 都行）。

## 十一、四个平台是四个独立插件

网易云 / QQ / 酷狗 / 汽水各自编成独立 dll，宿主里**一个平台类都没有**：

| 插件 id | dll | 职责 |
|---|---|---|
| `platform-ne` | `platform-ne.dll` | 网易云：搜索 / 歌单 / 日推 / 扫码登录 / 账号刷新 |
| `platform-qq` | `platform-qq.dll` | QQ 音乐：搜索 / 歌单 / 日推 / 登录 |
| `platform-kg` | `platform-kg.dll` | 酷狗：搜索 / 歌单 / 日推 / 登录 |
| `platform-qs` | `platform-qs.dll` | 汽水：搜索 / 歌单 / 日推 / 扫码登录 |

每个插件只做一件事：在 `Load()` 里 `Host.RegisterPlatform(new XxxPlatform(Host.St))`。

**这意味着：**
- 删掉 `platform-qq.dll` 就等于彻底移除 QQ 音乐，顶栏 tab 会自动少一个
- 想接新平台，照 `platform-qq` 的样子写一个插件即可，不需要改主程序一行代码
- 登录能力（`IQrLoginProvider`）由平台插件自己实现，宿主只按接口调用——所以每个平台的登录方式可以完全不同

宿主侧留的接口（`src\Platforms\`）：`IQrLoginProvider`、`IRecommendProvider`、`IAccountRefresher`、`IDailySource`、`IPlatform`、`Aggregator`。
## 十二、架构：所有功能都走插件通道

现在的启动顺序（`MainForm` 构造函数）是这样的：

```
1. PluginManager.SetDisabled(St.DisabledPlugins)  // 先把上次关掉的插件标记成禁用
2. PluginManager.LoadAll(this)                     // 扫 plugins\*.dll
   └─ platform-ne / platform-qq / platform-kg / platform-qs 各自注册自己的平台
   └─ 其它插件注册可视化模式 / 命令 / 页面 / 主题 / 数据源
3. PluginManager.LogSummary()
4. RefreshPresetsFromPlugins()                     // 可视化模式 = classic + 插件提供的
5. PluginSourceRegistry.AttachAll(agg)             // ISourcePlugin 挂到聚合器
```

**主程序里已经没有任何平台类**——`src\Platforms\` 只剩接口和聚合器。

也就是说：**没有任何功能是"硬编码"进去的**，全部来自插件的注册调用：

| 功能 | 注册方式 |
|---|---|
| 可视化模式 | `VizIds` / `VizPaint` |
| 音乐平台 | `IPluginHost.RegisterPlatform(new XxxPlatform(st))` |
| 搜索源 tab | `ISourcePlugin.SourceId/SourceName` |
| 登录 | `IAuthPlugin` |
| 页面 / 命令 / 音频 / 主题 | 对应接口 |

### 内置插件 vs 外部插件

四个内置平台（网易云/QQ/酷狗/汽水）是**内置插件**：代码在主程序里、不发 dll，但注册方式与外部插件完全一致
（`BuiltinPlatformsPlugin : MVPluginBase`，在 `Load()` 里调 `Host.RegisterPlatform(...)`）。

这么做而不是拆成 dll 的原因见第十一节：它们和登录态、cookie、日推、歌单强耦合，
硬拆要先公开 `Settings`/`Http`/`Json`/`Cache` 并改写 `MainForm.Login.cs` 的扫码轮询，
收益小、回归风险大。**新功能一律外部插件，内置功能走同一条通道。**

## 十三、插件管理页

顶栏 `◫` 图标打开，能做的事：

- **列出所有插件**：名称、id、版本、能力标签、加载状态（失败会标红并显示原因）
- **导入插件**：选 dll（可多选）复制进插件目录
- **删除插件**：点卡片右上角 `×`
- **重载**：重新扫描插件目录

**注意**：.NET 无法卸载已加载的程序集，所以导入/删除后**必须重启程序**才真正生效，页面上有这句提示。
## 十四、宿主扩展点接入状态

| 扩展点 | 宿主是否已接入 | 说明 |
|---|---|---|
| `VizIds` / `VizPaint` | ✅ | 可视化模式，出现在预设面板。宿主已清成 `Theme.Bg` 并把整屏交给插件，**不会再叠封面模糊/遮罩**（2026-12-09 修） |
| `IPluginHost.PollCloud` / `CloudCount` | ✅ | 封面点云（每 5 个 float 一个点：nx,ny,z,亮度,保留），星云模式在用 |
| `ISourcePlugin` | ✅ | 搜索源，出现在顶栏 tab |
| `ICommandPlugin` | ✅ | 命令 + 快捷键（`CommandKeys`，格式 `"Ctrl+Alt+M"`） |
| `IThemePlugin` | ⚠️ | 已接入 `Theme.ApplyFromPlugin`，但改色后部分预渲染缓存（封面模糊底图、渐变笔刷）没跟着重建，画面会重影。暂未启用官方主题插件 |
| `IViewPlugin` | ✅ | 整屏页面，入口在插件管理页的「插件页面」区 |
| `PaintOverlay` | ✅ | 每帧画在所有 UI 之上，适合时钟/悬浮提示 |
| `IGlassSurfacePlugin` | ✅ | v1.0.11 新增；顶栏胶囊、头像菜单、底部播放胶囊、搜索下拉与右侧抽屉都先询问插件；插件未启用或返回 `false` 时自动回退磨砂实底 |
| `IDspPlugin` | ❌ | 音频用 WPF `MediaPlayer` 播放，没有 PCM 输出回调，无法插入后处理 |

### 快捷命令怎么写

```csharp
[MVPlugin("my-tools", "我的工具")]
public sealed class MyTools : MVPluginBase, ICommandPlugin
{
    public string[] CommandIds   { get { return new[] { "hello" }; } }
    public string[] CommandNames { get { return new[] { "打个招呼" }; } }
    public string[] CommandKeys  { get { return new[] { "Ctrl+Alt+H" }; } }
    public void Execute(string id) { Host.Toast("你好"); }
}
```

### 插件页面怎么写

```csharp
public sealed class MyPage : MVPluginBase, IViewPlugin
{
    public string[] ViewIds   { get { return new[] { "mypage" }; } }
    public string[] ViewNames { get { return new[] { "我的页面" }; } }
    public bool OnViewClick(string id, int x, int y, int button) { return false; }
    public void PaintView(string id, Graphics g, Rectangle area, VizFrame f)
    {
        // area 是内容区，直接在上面画
    }
}
```

### 叠加层怎么写

重写 `MVPluginBase.PaintOverlay(Graphics g, Rectangle area, VizFrame frame)` 即可，宿主每帧都会调，
画在所有 UI 之上。注意别挡住交互区域（宿主不会为叠加层注册点击）。

### 玻璃面板怎么写（v1.0.11+）

实现 `IGlassSurfacePlugin.PaintGlass` 即可接管宿主传入的玻璃面：

```csharp
[MVPlugin("my-glass", "我的玻璃面板")]
public sealed class MyGlass : MVPluginBase, IGlassSurfacePlugin
{
    public bool PaintGlass(Graphics g, Bitmap frame, GlassSurface surface)
    {
        // surface.Slot（topbar / player / drawer / popover / menu）标识面板类型；
        // surface.Bounds / Radius / Tint / TintMix / Press / Opacity / UiScale 由宿主传入；
        // frame 是当前帧的完整画面，可用于采样模糊与折射。
        // 返回 true 表示已绘制，宿主不再画默认实底；返回 false 则回退默认绘制。
        return false;
    }
}
```

参考实现见 `plugins-src/OfficialLiquidGlass/`。

## 十五、官方插件

`plugins-src\` 下是官方插件源码，`build-plugin.ps1` 编译后装到插件目录：

| 目录 | 插件 id | 能力 |
|---|---|---|
| `platform-ne` / `-qq` / `-kg` / `-qs` | 四个独立平台插件 | 网易云 / QQ / 酷狗 / 汽水 |
| `OfficialTools` | `official-tools` | 5 条快捷键命令（静音、复制歌名、打开插件目录、音量±） |
| `OfficialOverlay` | `official-overlay` | 右上角时钟 + 节拍脉冲点 |
| `OfficialStats` | `official-stats` | 整屏统计页（播放数、时长、内存、实时频谱） |
| `OfficialTheme` | `official-theme-amber` | 琥珀配色（仅替换强调色） |
| `OfficialLiquidGlass` | `official-liquid-glass` | 实时折射液态玻璃面板（顶栏 / 播放胶囊 / 抽屉 / 搜索 / 头像菜单，需 v1.0.11+） |
| `SilkFlow` | `silk-flow-plugin` | 「流光」真丝绸缎可视化，绸面波纹随鼓点与频谱起伏，支持点击涟漪 / 拖动拨绸 / 滚轮调密度 / 双击复位；全版本宿主兼容（旧版自动在舞台区域渲染，新版自动整窗满铺） |

### 官网一键直装协议（v1.0.5+）

官网「官方插件」页（<https://mvplayer.localhost.cc>）的安装按钮会打开 `mvplayer://install-plugin?id=<插件 id>`。
主程序启动时会注册 `HKCU\Software\Classes\mvplayer` 协议；收到请求后只接受内置官方目录里的插件 id，
从官方 CDN（失败回退 GitHub `plugins-dist/`）下载 dll，强制校验内置 SHA-256 后安装到
`%LOCALAPPDATA%\MVPlayerNative\plugins`。若目标 dll 正被运行中的 MVPlayer 占用，会先暂存到 `plugins\pending\`，
下次启动时自动覆盖生效。运行中安装时只弹出提示，不会启动第二个播放器窗口。