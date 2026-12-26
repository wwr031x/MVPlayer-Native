# MVPlayer 跨端版（Android / iOS / macOS）

> 版本：`0.6.0 (build 6)` · Flutter 3.24.5 / Dart 3.5.4
> **macOS 端**已从空壳补齐为与 Windows 端 **MVPlayer v1.0.7** 功能对等的完整播放器；Android / iOS 共用同一套 Dart 代码，原有能力保持不变。

一套 Flutter 代码覆盖 **Android、iOS、macOS** 三个平台。

---

## 一、macOS 0.6.0 核心能力（对齐 Windows v1.0.7）

详细逐项差距与状态见 [`docs/macos-parity-gap.md`](docs/macos-parity-gap.md)。

- **界面与交互**：黑灰配色与同款顶栏（平台标签 / 搜索 / 主页 / 歌词 / 队列 / 插件 / 设置 / 头像）、首页每日推荐与「我的歌单」、宽屏双栏播放页（三封面 + 左对齐大字歌词 + 右侧「接下来」队列 rail）、悬浮播放胶囊；macOS 原生窗口 1180×760 居中、最小 960×640、标题 `MVPlayer Native`；原生全屏（F11 / Esc）、界面字号 85%–135%；桌面快捷键（空格播放暂停、←/→ ±5s、↑/↓ 音量、Ctrl/⌘+I 无限播放、Ctrl/⌘+1–4 切页、F/M、Ctrl+Alt+M/C/O/↑/↓ 官方工具命令、F11 全屏）；歌曲/本地/队列右键菜单；加载 / 空 / 错误重试 / 成功 Toast 全状态反馈；首次 4 页新手引导与 3 档启动动画（3D / 光环 / 关闭）。
- **播放器核心**：本地音乐与文件夹递归导入（ID3v2 / FLAC Vorbis / MP4 标签解析、去重、损坏跳过）、收藏 / 最近 / 本地 / 专辑 / 歌手 / 歌单 6 个资料库页签、自建歌单 CRUD；播放队列、5 种播放模式（列表循环 / 顺序 / 单曲 / 随机 / 无限扩池）、上一首 / 下一首、拖动进度、音量与静音记忆（默认 0.85）、播放/暂停、断点恢复（可关闭「启动时继续上次播放」）、睡眠定时（15–90 分钟 + 暂停/退出动作）、全局媒体键。
- **账号与曲库（保留 0.5.0 四平台修复）**：网易云 / QQ 音乐 / 酷狗 / 汽水音乐扫码 + 粘贴 Cookie 登录、登录态展示与退出、Cookie 持久化于本机 `shared_preferences`；四平台聚合搜索去重；我的歌单与歌单详情；取流播放；QQ / 酷狗失败自动换源网易云；错误重试与明确文案；平台音源插件可启停并真实过滤搜索 / 歌单 / 取流。
- **歌词（可见零等待）**：真实歌词获取（网易云 / QQ / 酷狗映射 / 汽水 KRC→LRC），逐行 / 双语 / 翻译、同步高亮、点击与拖动定位、歌词偏移 ±5s、10 色预设 + Hex 自定义、字号缩放；文件级持久缓存 `Application Support/MVPlayer/lyrics_cache.json`（LRU 240、原子写、旧 prefs 自动迁移）+ 内存 LRU 同步命中 + 当前 / 后 6 首 / 前 2 首 / 全队列分级后台预热 + in-flight 去重。
- **插件中心与官方 9 插件**：`muse-viz`、`platform-ne / qq / kg / qs`、`official-stats`、`official-tools`、`official-theme-amber`、`official-overlay` 全部内置为跨端等价实现（非 Windows DLL）：启用/禁用、参数持久化、异常隔离；支持 JSON / zip(`.mvplugin`) 导入第三方声明式插件与 URL 导入；官方工具命令（静音 / 复制歌名 / 打开插件目录 / 音量±）；独立「运行统计」页；叠加时钟与节拍脉冲。
- **10 段均衡器与 4 种可视化**：31–16KHz ±12dB、22 个 Windows 对齐预设 + 自定义；macOS 原生经 `MVEQProcessor`（`MTAudioProcessingTap` + 10 段 RBJ peaking biquad + 30% 预衰减 + tanh 软限幅）真实作用于音频输出并持久化；4 种可视化：3D 舞台 / Mineradio 封面 / 群唱舞台 / 莫比乌斯环，支持拖动旋转、滚轮缩放、双击回正、全屏与节拍脉冲。
- **设置 / 关于 / 更新日志 / 数据**：播放行为、歌词外观、桌面歌词（原生 NSPanel 置顶悬浮窗）、自定义背景图、音频输出设备切换（CoreAudio）、帧率上限、音质偏好、缓存与数据目录（清歌词缓存、打开数据目录）、恢复默认设置（保留收藏 / 歌单 / 账号）、关于与检查更新（GitHub Releases 语义比较）、内置「更新日志与公告」页（含 Windows 1.0.0–1.0.7 与跨端 0.6.0）、退出应用。
- **稳定性**：macOS App Sandbox + `network.client` + `NSAllowsArbitraryLoads`；NSWorkspace 休眠 / 唤醒事件保存断点并恢复播放；CoreAudio 默认输出设备监听（350ms 去抖）→ 自动刷新设备、重挂 EQ / 音量并续播；AppState watchdog 防卡死；异常 prefs / 播放状态 / 歌词缓存 / 账号缓存损坏均容错不崩溃。

### 已知限制（如实说明）

- 汽水扫码若触发抖音 2046 短信二次验证，跨端版提示改用「粘贴 Cookie」（Windows 端已内置短信验证码页，跨端未内置）。
- 真实账号登录后的 VIP 取流依赖各自账号与风控，未在 CI 中用真实账号验证；免登录 / 汽水公开通道已联网实测。
- Windows `.NET DLL` 插件无法在 macOS 加载；macOS 使用上述跨端等价实现 + 声明式插件协议。
- Windows 式左右边缘悬停滑出的「歌单架」双侧 rail 未单独实现；宽屏播放页提供右侧队列 rail，歌单入口由首页「我的歌单」与资料库歌单页签承载。
- 真实声音输出、设备切换、蓝牙耳机断连、休眠唤醒与 30 分钟长稳由 macOS CI 集成测试验证（Linux 开发环境无法运行 macOS 二进制）；详见差距文档「验证状态」。
- iOS IPA 为未签名构建，需要自签安装。

---

## 二、各平台状态

| 平台 | 工程 | 当前状态 | 说明 |
| --- | --- | --- | --- |
| Android | `android/` | ✅ 可构建 APK | `minSdk 23`、`targetSdk 34`，包名 `com.mvplayer.mvplayer`；`MainActivity` 注册 EQ 通道 |
| iOS | `ios/` | ✅ GitHub Actions macOS runner 编译 + 单测 | `AppDelegate.swift` 注册 EQ 通道；`MVEQProcessor` 通过 `packages/just_audio/ios` 编译 |
| macOS | `macos/` | ✅ 0.6.0 完整播放器（CI：analyze / 单测 / 集成 + 30 分钟长稳 / 启动冒烟 / 打包审计） | `MainFlutterWindow.swift` 实现 `com.mvplayer/platform`、`platform_events`、`eq` 通道、CoreAudio、桌面歌词 NSPanel、MPRemoteCommandCenter；`MVEQProcessor` 由 `packages/just_audio/macos` 编译 |

---

## 三、目录结构

```
lib/
├── main.dart                     # 入口：audio_service、AppState、AppScope、窗口标题/最小尺寸
├── theme.dart                    # 配色、玻璃卡片、渐变按钮、主题
├── core/
│   ├── models.dart               # MusicSource / Song / LyricLine / PlayMode(5) / VisualMode(4) / 歌单
│   ├── playback_service.dart     # audio_service 处理器与命令桥（Android/iOS）
│   ├── lrc.dart                  # LRC 解析、HTML 实体、演示歌词
│   ├── platforms.dart            # 四平台 + 本地/演示平台（取流、歌单、搜索）
│   ├── accounts.dart / auth.dart # 四平台账号、扫码与 Cookie 校验（0.5.0 修复保留）
│   ├── netease_crypto.dart       # weapi / eapi AES + RSA 加密
│   ├── qishui_api.dart           # 汽水公开 API、token 缓存与 KRC→LRC
│   ├── equalizer.dart            # 10 段频率、22 预设、预衰减计算
│   ├── plugin_system.dart        # 声明式插件模型、9 官方插件、解析与校验
│   ├── platform_services.dart    # macOS 原生平台通道抽象（非 macOS 自动降级）
│   ├── lyric_store.dart          # 文件级歌词持久缓存（LRU 240 + 旧 prefs 迁移）
│   ├── local_metadata.dart       # ID3v2 / FLAC / MP4 标签解析
│   ├── changelog_data.dart       # 内置公告与更新日志
│   ├── update_service.dart       # GitHub Releases 更新检查
│   ├── app_log.dart              # 应用私有日志（1.5MB 轮转，不写 Cookie）
│   ├── app_info.dart             # 版本与数据目录
│   ├── app_state.dart            # 全局状态：播放/队列/歌词/插件/EQ/平台服务/持久化
│   └── http_transport*.dart      # 条件 HTTP：IO / Web / 桩
├── widgets/                      # 通用组件、4 种可视化、歌词面板、迷你播放条、顶栏
└── screens/                      # 主壳、发现、搜索、资料库、设置、播放页、账号登录、插件中心、队列、更新日志、统计、引导
packages/just_audio/              # 本地 vendored just_audio（Apple EQ MTAudioProcessingTap patch）
macos/Runner/                     # MainFlutterWindow.swift（平台通道）+ AppDelegate.swift
docs/macos-parity-gap.md          # Windows v1.0.7 vs 跨端差距清单与完成/验证状态
test/                             # 52 项单元/组件测试
integration_test/                 # macOS 真实音频 / 平台通道 / 持久化 / 30 分钟长稳集成测试
```

---

## 四、构建与测试

```bash
cd apps/mvplayer_multi
flutter pub get
flutter analyze          # 0 issue
flutter test             # 52 项单元/组件测试

# macOS 构建（需要 macOS + Xcode）
flutter build macos --release

# macOS 集成测试（真实音频引擎 / 平台通道 / 断点恢复 / 45s 短长稳）
flutter config --enable-macos-desktop
flutter test integration_test/macos_full_player_test.dart -d macos

# 30 分钟连续播放长稳（CI 默认执行此命令）
flutter test integration_test/macos_full_player_test.dart -d macos \
  --dart-define=MVP_SOAK_SECONDS=1800

# Android / iOS
flutter build apk --release
flutter build ios --release --no-codesign
```

CI：`.github/workflows/macos-full-verify.yml`（分支 `feat/macos-full-player`）
- `unit-and-build`：analyze → 单测 → `flutter build macos --release` → 18s 启动冒烟 → 打包 `dist/MVPlayer-macos.zip` 并审计 zip 不含 Cookie / settings / 日志 / 登录态。
- `integration-and-soak`：macOS runner 上跑 `integration_test/macos_full_player_test.dart`，含真实音频播放与 1800 秒连续播放采样。

提交前请确认没有把真实 Cookie、`settings.json` 或日志文件打进安装包（本项目源码不包含任何账号登录态）。
