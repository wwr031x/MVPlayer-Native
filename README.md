# MVPlayer Native

> 当前版本：**v1.0.6 测试版**（Windows） · macOS / iOS / Android 跨端版 **v0.3.0** · MIT License

Windows 端使用纯 .NET Framework 4.8 / WinForms 原生编写，通过 `csc.exe` 单文件编译，**不依赖 Electron / Node / WebView2 运行时**。界面全部由 GDI+ 即时模式自绘，音频走 WPF `MediaPlayer` / waveOut 双后端与本地代理。macOS / iOS / Android 使用同源 Flutter 工程（`apps/mvplayer_multi`），支持四平台搜索与账号登录（扫码 / Cookie）、汽水音乐免登录取流、本地音乐、后台播放、锁屏控制、声明式插件中心与 10 段 EQ 均衡器。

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
| 可视化 | 已实现 | 共 4 种：宿主内置 3D 舞台；官方 MuseViz 插件提供 Mineradio 封面（低灵敏度拖动、滚轮缩放、双击回正）、群唱舞台、莫比乌斯环（节拍驱动形变与辉光、双击回正）；三种插件模式长歌词自动缩字号/折行完整显示，并统一跟随「歌词颜色」设置 |
| 频谱 | 已实现 | WASAPI loopback 环回采集 + 自写 radix-2 FFT，失败降级伪频谱 |
| 队列 / 歌单架 | 已实现 | 播放页左右边缘热区滑出的卡片轮盘，滚轮切换、左键打开/播放；左侧封面单架与右侧队列架热区贴近边缘并限制在单架高度附近 |
| 音频设备 | 已实现 | 输出设备枚举与切换、蓝牙音频接入提示；部分后端下切换可能不生效（见已知问题） |
| 设置 | 已实现 | 恢复上次播放、桌面歌词、随封面取色、歌词颜色自定义、启动动画、统一「恢复默认」字典等 |
| 调音台 | 已实现 | 10 段均衡（±12 dB 峰值滤波、软限幅、多套预设）；默认自渲染 waveOut 后端在 PCM 输出链路实时处理，启停与拖动推子即时生效 |
| 插件系统 | 已实现 | 当前 9 个官方插件：4 个音乐平台、MuseViz、时钟叠加、运行统计、官方工具、官方主题 · 琥珀；官网「官方插件」页按可视化 / 音乐平台 / 界面与工具 / 主题与叠加分类，可一键直装（`mvplayer://install-plugin?id=...`，自动下载 + SHA-256 校验，运行中安装会提示重启生效）；支持可视化 / 数据源 / 登录 / 命令快捷键 / 主题 / 叠加层 / 自定义页面等扩展点，详见 [插件开发文档](docs/PLUGIN_API.md) |
| 全屏 | 已实现 | 顶栏右上角全屏按钮（最小化左侧），一键切换无边框全屏；`F11` 切换、`Esc` 退出，进入/退出均有提示 |
| 自动更新 | 已实现 | 关于页检查 GitHub Release，支持下载 zip 并在退出后自动替换重启；GitHub 直连不稳定时自动切换镜像线路，并用 Release 资产 SHA-256 校验完整性（v1.0.6 已发布） |
| 本地音乐 | 开发中 | 文件夹扫描与本地播放仍在完善，可能不稳定 |
| 其他 | 已实现 | 全局媒体键、托盘、定时关闭、本地推荐与无限连播、首次启动引导 |

## 下载与运行

1. 到 [Releases](../../releases) 下载 `MVPlayer-<版本>-win64.zip`，或访问官网 <https://mvplayer.localhost.cc>。
2. **解压整个文件夹**（不要只拖出 `MVPlayer.exe`，`plugins` 目录需要一起保留）。
3. 双击 `MVPlayer.exe`。首次启动会把内置插件复制到 `%LOCALAPPDATA%\MVPlayerNative\plugins`（已有同名文件不会覆盖，用户自己的插件优先）。
4. 官网「官方插件」页可查看全部 9 个官方插件并一键直装；若 MVPlayer 正在运行，安装完成后需关闭并重新打开软件让插件生效。

系统要求：Windows 10 及以上（自带 .NET Framework 4.8 与 WPF 程序集），无需额外安装运行时。

### 跨端版本（v0.3.0）

到 [Releases](../../releases) 或官网「多端下载」查看对应安装包：

- **macOS**：下载 `MVPlayer-0.3.0-macos.zip`，解压得到 `MVPlayer.app`；首次打开若被 Gatekeeper 拦截，请右键选择「打开」，或执行 `xattr -dr com.apple.quarantine MVPlayer.app`。
- **iOS**：下载 `MVPlayer-0.3.0-ios-unsigned.ipa`（未签名构建），需要借助 AltStore / Sideloadly 等工具使用自己的 Apple ID 自签安装。
- **Android**：下载 `MVPlayer-0.3.0-android.apk`，允许「安装未知来源应用」后直接安装（最低 Android 6.0）。

跨端版 v0.3.0 新增：

- **汽水音乐**：免登录搜索 / 取流 / 歌词（API 3.5s → beta 2.8s 双通道），支持抖音扫码或粘贴 Cookie 登录；
- **多平台账号登录**：网易云（扫码 / Cookie，登录后 eapi 会员取流）、QQ 音乐（Cookie，CgiGetVkey 取流）、酷狗（扫码 / Cookie，kgcloud 取流）、汽水（扫码 / Cookie）；Cookie 只保存在本机应用私有存储，不随安装包分发；
- **跨端插件中心**：官方内置 5 个声明式插件（主题 / 可视化 / 歌词 / 工具栏 / 数据面板），支持从文件（JSON / `.mvplugin` / zip）或网址导入第三方插件，效果实时生效；
- **10 段 EQ 均衡器**：Android 使用 `DynamicsProcessing`（10 段，低版本回退系统 `Equalizer`）；iOS / macOS 通过随工程携带的 `packages/just_audio` 注入 `MTAudioProcessingTap` 10 段峰值滤波 + 自动预衰减 + tanh 软限幅；6 套预设与自定义推子，参数本机持久化；
- QQ / 酷狗 / 汽水不可播时仍会自动换源到网易云同名曲。跨端版不支持加载 Windows 的 .NET DLL 插件，插件格式见 `apps/mvplayer_multi/README.md`。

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

## 已知问题与限制

本项目是个人维护的非官方客户端，平台接口随时可能变化，以下问题已知且部分仍在修复：

1. **登录与取流受平台风控影响**：QQ / 酷狗未登录通常无法播放；网易云免费账号多为 30 秒试听，VIP 歌曲需要会员账号；酷狗部分歌单接口被 WAF 拒绝。四个平台均支持应用内扫码与粘贴 Cookie（汽水用手机抖音 App 扫码），网易云 / QQ / 酷狗另有浏览器登录入口，汽水另有浏览器扫码；若平台风控导致登录态过期或扫码验证失败，重新扫码、改用浏览器或粘贴 Cookie 即可。歌词接口在少数歌曲上可能返回空。
2. **均衡器使用说明**：程序默认使用支持 DSP 的自渲染 waveOut 后端，在「设置 → 调音台」打开「启用」后拖动推子或切换预设即可实时改变声音。若个别歌曲因声卡打开失败临时回退到内置 MediaPlayer，该首期间均衡不生效，下一首会自动重新尝试 waveOut。
3. **输出设备切换**：waveOut 后端已修复并可切换；若当前走 MediaPlayer 回退路径，切换输出设备可能不生效。蓝牙设备连接/断开的弹窗与轮询在部分机型上可能延迟。
4. **本地音乐功能开发中**：文件夹扫描、标签与播放仍可能有问题。
5. **自动更新**：依赖 GitHub Release 中存在命名含 `win64` 的 zip 资产；GitHub 直连失败时会依次尝试镜像线路并校验官方 SHA-256。若安装在 `Program Files` 等受保护目录，替换文件可能需要管理员权限。更新脚本会等待程序退出后覆盖 `MVPlayer.exe` 与发布包内的官方插件，**不会删除或覆盖用户自建插件与 `settings.json`**。自动替换流程尚未在所有 Windows 环境真机验证，全部线路失败时可一键打开 Release 页手动下载覆盖。
6. **主题插件**：官方主题插件（官方主题 · 琥珀）默认启用，仅覆盖强调色；改色后部分预渲染缓存可能不会立即重建，手动停用后需重启才能完全恢复内置默认配色。
7. **插件热卸载**：.NET 程序集加载后无法卸载；插件管理中的启用 / 停用开关即时生效，导入、删除或替换 dll 仍需重启生效。
8. **无代码签名**：SmartScreen / 杀软可能误报，属未签名个人软件的常见现象。

反馈问题时请附上 `logs\app.log` 最后约 200 行、Windows 版本与复现步骤。

## 第三方代码与许可

- 本项目主要代码以 [MIT](LICENSE) 协议开放。
- 曾参考 Mineradio（GPL-3.0-only）的离线节拍分析代码，因许可冲突已从编译源码中移出，归档说明见 [docs/third-party/README.md](docs/third-party/README.md)。
- 各音乐平台的接口、歌词、封面与音频版权归原平台及权利人所有。

## 仓库地址

- 源码仓库：<https://github.com/wwr031x/MVPlayer-Native>
- 应用内更新地址在 [`src/Core/UpdateService.cs`](src/Core/UpdateService.cs) 的 `Owner` / `Repo` 常量中配置（已指向本仓库）。
