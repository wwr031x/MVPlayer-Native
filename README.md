# MVPlayer Native

> 当前版本：**v1.0.12 测试版** · Windows 10/11 · macOS / iOS / Android 跨端测试版 v0.4.0 · MIT License

Windows 端使用纯 .NET Framework 4.8 / WinForms 原生编写，通过 `csc.exe` 单文件编译，**不依赖 Electron / Node / WebView2 运行时**。界面全部由 GDI+ 即时模式自绘，音频走 WPF `MediaPlayer` / waveOut 双后端与本地代理。macOS / iOS / Android 使用同源 Flutter 工程（`apps/mvplayer_multi`），支持本地音乐、后台播放、锁屏控制、汽水音乐、跨端多平台账号登录、插件中心与 10 段均衡器。

> ⚠️ **免责声明**
> 本项目仅用于个人学习、研究与界面/音频技术交流，**不提供、不存储、不传播任何音乐音频资源**。
> 所有歌曲、歌词、封面与登录态均来自各音乐平台的公开接口或用户本人的账号。请遵守各平台用户协议、版权法及当地法律法规；因使用本软件产生的任何纠纷由使用者自行承担。
> 本项目与网易云音乐、QQ 音乐、酷狗音乐、汽水音乐等平台**无任何官方关联、授权或背书**。

## 功能

| 模块 | 状态 | 说明 |
|---|---|---|
| 多平台搜索 | 已实现 | 网易云 / QQ / 酷狗 / 汽水，可单平台或「全部」交叉聚合（round-robin 交错） |
| 主页推荐 | 已实现 | 未登录也可拉取推荐歌单，支持整单播放 |
| 登录 | 已实现 | 四个平台均支持应用内扫码与粘贴 Cookie：网易云（手机网易云 App）、QQ（手机 QQ）、酷狗（酷狗音乐 App）、汽水（手机抖音 App，走抖音账号体系）；网易云 / QQ / 酷狗另有浏览器登录入口，汽水另有浏览器扫码 |
| 播放 | 已实现 | 取流 → 本地代理注入 Referer/Cookie/Range → waveOut / MediaPlayer；失败重试、中断重连、拖进度、音量、上下首、列表循环 / 单曲循环 / 随机播放 / 顺序播放、无限播放 |
| 歌词 | 已实现 | LRC 解析（翻译行合并、制作人员过滤）、多行滚动高亮、持久缓存 + 后台预热（进播放页与切歌零等待）、0.56 秒平滑滚动、前后句淡入淡出、译文随句移动、颜色自定义、偏移调节 |
| 可视化 | 已实现 | 共 6 种：宿主内置 3D 舞台；官方 MuseViz 插件提供 Mineradio 封面（低灵敏度拖动、滚轮缩放、双击回正）、群唱舞台、镜台（Folia diorama 风格：点云几何体 + 三维巨幅歌词 + 跟随运镜 + 逐字点亮/灵魂残影）、莫比乌斯环（节拍驱动形变与辉光、双击回正）；官方 SilkFlow 插件提供「流光」真丝绸缎可视化（绸面波纹随鼓点与频谱起伏，全版本宿主兼容：旧版自动在可视化舞台区域渲染，新版自动整窗满铺）；各模式统一跟随「歌词颜色」设置 |
| 频谱 | 已实现 | WASAPI loopback 环回采集 + 自写 radix-2 FFT，失败降级伪频谱 |
| 队列 / 歌单架 | 已实现 | 播放页左右边缘热区滑出的卡片轮盘，滚轮切换、左键打开/播放；左侧封面单架与右侧队列架热区贴近边缘并限制在单架高度附近 |
| 音频设备 | 已实现 | 输出设备枚举与切换、蓝牙音频接入提示；部分后端下切换可能不生效（见已知问题） |
| 设置 | 已实现 | 恢复上次播放、桌面歌词（记住拖动位置并按当前屏幕夹回可见区）、随封面取色、歌词颜色自定义、启动动画、三组可自定义全局快捷键（播放/暂停默认 `Ctrl+Alt+P`、上一首 `Ctrl+Alt+←`、下一首 `Ctrl+Alt+→`，槽位互斥并支持清除）、记住主窗口位置、统一「恢复默认」字典等 |
| 调音台 | 已实现 | 10 段均衡（±12 dB 峰值滤波，精选 10 个常用预设，自动前级补偿 + 平滑软限幅防破音/防嗡嗡）；新增「设备适配」：内置 80 条按近三年热门蓝牙耳机/音箱频响缺陷整理的温和修正曲线（覆盖 Apple、Beats、Sony、Bose、JBL、Soundcore、小米/Redmi、华为、OPPO、三星、Nothing、Google、OnePlus、森海塞尔、Technics、Marshall、Bowers & Wilkins、B&O、漫步者、UE 等；含 2025–2026 新旗舰 AirPods Pro 3、Powerbeats Pro 2、Sony WF-1000XM6、Bose QC Ultra 二代、Samsung Galaxy Buds4 Pro、Sennheiser MTW5、Technics EAH-AZ100、Soundcore Liberty 5 Pro、Nothing Ear (3) / Headphone (1)、JBL Live Beam 4 / Tour One M3、华为 FreeBuds Pro 5、OPPO Enco X4、OnePlus Buds 4、小米 Buds 6、Redmi Buds 8 Pro、Marshall Monitor III 等；按品牌分组的应用内液态玻璃选择器，可一键识别当前输出设备，适配后仍可拖动推子微调）；默认自渲染 waveOut 后端在 PCM 输出链路实时处理，启停与拖动推子即时生效 |
| 音质优化 | 已实现 | 自动档优先各平台最高音源（汽水含无损/加密档，失败自动降档重试）；检测到有损/低码率流时启用增强版后优化 DSP（85Hz 低架 +2.5dB、55–110Hz 低频谐波修复、2.2–6.5kHz 细节激励、11kHz 高架 +3.5dB 空气感、Side 展宽 +14%、软限幅），无损 FLAC 源自动直通；设置 → 渲染可开关 |
| AI 音质重制（实验） | 实验性 | 内置 Python 运行时与 Overtone small 权重，无需手动配置；后台 3 线程低优先级把有损流重制为 48kHz/24-bit FLAC 并显示进度，首播直接放原音源不等待，缓存就绪后下次播放自动走本地 FLAC（零网络 + 零模型等待），无损源自动跳过；设置 → 渲染可开关 |
| 插件系统 | 已实现 | 当前 11 个官方插件：4 个音乐平台、MuseViz、SilkFlow（流光）、时钟叠加、运行统计、官方工具、官方主题 · 琥珀、官方主题 · 液态玻璃；官网「官方插件」页按可视化 / 音乐平台 / 界面与工具 / 主题与叠加分类，可一键直装（`mvplayer://install-plugin?id=...`，自动下载 + SHA-256 校验，运行中安装会提示重启生效）；支持可视化 / 数据源 / 登录 / 命令快捷键 / 主题 / 叠加层 / 玻璃面板 / 自定义页面等扩展点，详见 [插件开发文档](docs/PLUGIN_API.md) |
| 液态玻璃 | 已实现 | 官方插件「官方主题 · 液态玻璃」（v1.0.11）移植 Kyant0/AndroidLiquidGlass 的实时折射效果：顶栏胶囊、底部播放胶囊、右侧抽屉、搜索下拉与头像菜单均透出背景并带边缘折射、高光描边与按压回弹；插件页可即时启停，停用后自动回退磨砂实底 |
| 全屏 | 已实现 | 顶栏右上角全屏按钮（最小化左侧），一键切换无边框全屏；`F11` 切换、`Esc` 退出，进入/退出均有提示 |
| 界面缩放 | 已实现 | 拖动窗口右下角缩放握把或窗口边缘时，整个界面（标题、卡片、播放条、设置面板、播放页、图标与全部字体）按同一比例等比放大 / 缩小；鼠标点击、滚轮、搜索框与拖动条命中同步适配，更新日志与引导弹窗保持一致缩放 |
| 自动更新 | 已实现 | 关于页检查 GitHub Release，支持下载 zip 并在退出后自动替换重启；GitHub 直连不稳定时自动切换镜像线路，并用 Release 资产 SHA-256 校验完整性（v1.0.6 起） |
| 本地音乐 | 开发中 | 文件夹扫描与本地播放仍在完善，可能不稳定 |
| 其他 | 已实现 | 全局媒体键、托盘、定时关闭、本地推荐与无限连播、首次启动引导 |

## 下载与运行

1. 到 [Releases](../../releases) 下载 `MVPlayer-<版本>-win64.zip`，或访问官网 <https://mvplayer.localhost.cc>。
2. **解压整个文件夹**（不要只拖出 `MVPlayer.exe`，`plugins` 目录需要一起保留）。
3. 双击 `MVPlayer.exe`。首次启动会把内置插件复制到 `%LOCALAPPDATA%\MVPlayerNative\plugins`（已有同名文件不会覆盖，用户自己的插件优先）。
4. 官网「官方插件」页可查看全部 11 个官方插件并一键直装；若 MVPlayer 正在运行，安装完成后需关闭并重新打开软件让插件生效。

系统要求：Windows 10 及以上（自带 .NET Framework 4.8 与 WPF 程序集），无需额外安装运行时。

### 跨端版本（v0.4.0 测试版）

界面与图标全面对齐 Windows 版：黑灰配色与顶栏平台标签（全部 / 网易云 / QQ / 酷狗 / 汽水）、首页问候与继续播放 / 我喜欢 / 本地音乐 / 每日推荐卡片、三封面播放页与左对齐大字歌词、悬浮播放胶囊、右侧播放队列抽屉；三端应用图标统一为 Windows 同款黑底白 M 图标，并补齐网易云每日推荐免登录加载。

同时保留原有能力：本地音乐导入播放、后台播放与锁屏控制、网易云 / QQ / 酷狗 / 汽水四平台搜索与账号登录（扫码或 Cookie，Cookie 仅保存在本机）、跨端插件中心与 10 段均衡器。

到 [Releases](../../releases) 或官网「多端下载」查看对应安装包（发布在 `v0.4.0` 标签下，Windows 用户请继续使用 `v1.0.12`）：

- **macOS**：下载 `MVPlayer-0.4.0-macos.zip`，解压得到 `MVPlayer.app`；首次打开若被 Gatekeeper 拦截，请右键选择「打开」，或执行 `xattr -dr com.apple.quarantine MVPlayer.app`。
- **iOS**：下载 `MVPlayer-0.4.0-ios-unsigned.ipa`（未签名构建），需要借助 AltStore / Sideloadly 等工具使用自己的 Apple ID 自签安装。
- **Android**：下载 `MVPlayer-0.4.0-android.apk`，允许「安装未知来源应用」后直接安装（最低 Android 6.0）。

> 跨端版为测试版，部分平台接口可能随官方调整而变化；所有发布包均不包含用户登录态、Cookie 或本地设置文件。

> 程序未做代码签名，首次运行 SmartScreen 可能提示「未知发布者」，选择「更多信息 → 仍要运行」即可。

## 编译

环境：Windows + .NET Framework 4.8（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`），无需 MSBuild / NuGet / 第三方 DLL。

```powershell
# 编译主程序到 build\MVPlayer.exe（会先结束正在运行的 MVPlayer）
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 编译单个插件
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-plugin.ps1 plugins-src\MuseViz

# 打绿色发布包（主程序 + 全部插件 + 使用说明 + zip）
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1
```

编译器语言版本为 **C# 5**：不能使用字符串插值 `$""`、`nameof`、`?.`、表达式体成员、自动属性初始化器、`out var`。含中文的 `.cs` 文件需保存为 **UTF-8 带 BOM**。

版本号唯一来源是 [`src/AppInfo.cs`](src/AppInfo.cs) 的 `AssemblyVersion` / `AppInfo.Version`。

## 插件开发

完整接口、示例与踩坑记录见 **[docs/PLUGIN_API.md](docs/PLUGIN_API.md)**。最小示例：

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

插件编译为 dll 后放入 `%LOCALAPPDATA%\MVPlayerNative\plugins\`，重启程序即可。.NET 无法在运行中卸载程序集，导入/删除插件后需要重启。

## 数据目录与隐私

所有数据保存在 `%LOCALAPPDATA%\MVPlayerNative\`：

- `settings.json`：音量、队列、上次播放、账号 Cookie、均衡器与界面偏好。
- `logs\app.log`：运行日志（超过约 1.5 MB 自动轮转）。
- `cache\`：封面、歌词、音频缓存。
- `plugins\`：插件 dll 与各插件私有数据。

Cookie 与登录态仅保存在本机，不会上传到任何第三方服务器；卸载程序不会自动删除该目录，需要手动清理。

## AI 音质重制（实验性）

设置 → 渲染 → 开启「AI 音质重制（实验）」。这条链路**不阻塞播放**：

1. 当前歌曲/下一首在后台排队，由 Overtone 生成 48 kHz / 24-bit FLAC 到 `%LOCALAPPDATA%\MVPlayerNative\cache\ai\`；
2. 只有配置的 AI 运行时具备 CUDA GPU 时才会启动模型；内置 Python 3.13 + PyTorch CPU 运行时（无 CUDA）会自动跳过，避免 CPU 长时间满载却赶不上当前歌曲，不阻塞播放，仍可正常使用「低音质音源后优化」的增强版实时 DSP；
3. 缓存就绪后再次播放会自动改走本地 FLAC（零网络、零模型延迟）；无损/FLAC 音源会被跳过；
4. 缓存最多保留 16 首、约 1.5 GB，超出自动淘汰最旧文件。

> 本机实测（2 核 4 线程 i3-6006U）：2.72 秒片段需约 43 秒（约 15 倍时长），一首 2 分钟歌曲约需 35–40 分钟；内置的 PyTorch CPU 运行时没有 CUDA，因此默认自动跳过 Overtone。若需 GPU 加速，可在 `%LOCALAPPDATA%\MVPlayerNative\settings.json` 把 `AiEnhancePython` 指向安装了 CUDA 版 PyTorch 的 Python，`AiEnhanceModel` 默认 `small`（`base` 质量更接近官方参考但约慢 3 倍）。`tools/overtone_enhance.py` 是独立 sidecar 脚本（运行时也会内嵌写出到缓存目录，单 exe 构建不依赖 tools 目录）。

## 已知问题与限制

本项目是个人维护的非官方客户端，平台接口随时可能变化，以下问题已知且部分仍在修复：

1. **登录与取流受平台风控影响**：QQ / 酷狗未登录通常无法播放；网易云免费账号多为 30 秒试听，VIP 歌曲需要会员账号；酷狗部分歌单接口被 WAF 拒绝。四个平台均支持应用内扫码与粘贴 Cookie（汽水用手机抖音 App 扫码），网易云 / QQ / 酷狗另有浏览器登录入口，汽水另有浏览器扫码；若平台风控导致登录态过期或扫码验证失败，重新扫码、改用浏览器或粘贴 Cookie 即可。歌词接口在少数歌曲上可能返回空。
2. **均衡器使用说明**：程序默认使用支持 DSP 的自渲染 waveOut 后端，在「设置 → 调音台」打开「启用」后拖动推子或切换预设即可实时改变声音。若个别歌曲因声卡打开失败临时回退到内置 MediaPlayer，该首期间均衡不生效，下一首会自动重新尝试 waveOut。
3. **输出设备切换**：waveOut 后端已修复并可切换；若当前走 MediaPlayer 回退路径，切换输出设备可能不生效。蓝牙设备连接/断开的弹窗与轮询在部分机型上可能延迟。
4. **本地音乐功能开发中**：文件夹扫描、标签与播放仍可能有问题。
5. **自动更新**：依赖 GitHub Release 中存在命名含 `win64` 的 zip 资产；GitHub 直连失败时会依次尝试镜像线路并校验官方 SHA-256。若安装在 `Program Files` 等受保护目录，替换文件可能需要管理员权限。更新脚本会等待程序退出后覆盖 `MVPlayer.exe` 与发布包内的官方插件，**不会删除或覆盖用户自建插件与 `settings.json`**。自动替换流程尚未在所有 Windows 环境真机验证，全部线路失败时可一键打开 Release 页手动下载覆盖。
6. **主题与玻璃插件**：官方主题插件（官方主题 · 琥珀）默认启用，仅覆盖强调色；改色后部分预渲染缓存可能不会立即重建，手动停用后需重启才能完全恢复内置默认配色。官方主题 · 液态玻璃（v1.0.11）默认启用，可在插件页即时启停（停用后回退磨砂实底）；旧版客户端（v1.0.10 及更早）不支持玻璃面板扩展点，需先更新到 v1.0.11 或更高版本。
7. **插件热卸载**：.NET 程序集加载后无法卸载；插件管理中的启用 / 停用开关即时生效，导入、删除或替换 dll 仍需重启生效。
8. **无代码签名**：SmartScreen / 杀软可能误报，属未签名个人软件的常见现象。

反馈问题时请附上 `logs\app.log` 最后约 200 行、Windows 版本与复现步骤。

## 第三方代码与许可

- 本项目主要代码以 [MIT](LICENSE) 协议开放。
- 液态玻璃效果的渲染思路移植并改写自 [Kyant0/AndroidLiquidGlass](https://github.com/Kyant0/AndroidLiquidGlass)（Apache-2.0）；源码位于 `plugins-src/OfficialLiquidGlass/`，许可与署名见该目录下的 `NOTICE.txt` 与 `LICENSE-APACHE-2.0.txt`。
- 曾参考 Mineradio（GPL-3.0-only）的离线节拍分析代码，因许可冲突已从编译源码中移出，归档说明见 [docs/third-party/README.md](docs/third-party/README.md)。
- 各音乐平台的接口、歌词、封面与音频版权归原平台及权利人所有。

## 仓库地址

- 源码仓库：<https://github.com/wwr031x/MVPlayer-Native>
- 应用内更新地址在 [`src/Core/UpdateService.cs`](src/Core/UpdateService.cs) 的 `Owner` / `Repo` 常量中配置（已指向本仓库）。
