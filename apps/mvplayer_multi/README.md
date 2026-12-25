# MVPlayer 跨端版（Android / iOS / macOS）

> 版本：`0.2.0 (build 2)` · Flutter 3.24.5 / Dart 3.5.4
> 与 Windows 端 **MVPlayer v1.0.6** 同源设计语言：深空霓虹配色、Logo 图标、3D 舞台与莫比乌斯环可视化。

一套 Flutter 代码同时覆盖 **Android、iOS、macOS** 三个平台（另保留 `web/` 目录用于界面预览与截图验证，不随客户端发布）。

---

## 一、功能清单

### 已完成

- **四页主壳**：发现 / 搜索 / 我的音乐 / 设置。宽屏（≥900dp）左侧导航，窄屏底部导航；底部常驻迷你播放条（封面、歌名、实时进度线、播放/暂停、下一首）。
- **三源聚合搜索**：网易云、QQ 音乐、酷狗并行检索，按来源轮流交错展示；同名曲按「歌名 + 主歌手」软去重合并，优先保留免登录可播的网易云音源，其余来源以「同时上架 QQ/酷狗」标注；支持来源筛选、搜索历史（本机 12 条）、加载骨架屏、空态与错误提示。
- **播放**：
  - 内置原创演示音轨（32 秒，120 BPM，离线可播，含中英对照歌词），带真实音频播放；
  - 网易云免登录外链取流：自动解析 302 并升级为 HTTPS，VIP / 版权受限曲目给出明确提示；
  - **QQ 音乐 / 酷狗自动换源**：这两家取流需要登录，点播时自动到网易云匹配同名曲切换播放；匹配不到时明确提示并支持自动跳过下一首；
  - **汽水音乐**：跨端签名与登录适配中，搜索时给出说明提示（Windows 版 v1.0.6 已完整接入）。
- **后台播放与系统媒体控制**：Android 前台媒体服务 + 媒体通知 / 锁屏控制、iOS 后台音频与控制中心、耳机线控上一首 / 播放暂停 / 下一首；由 `audio_service` + `audio_session` 驱动。
- **本地音乐**：通过系统文件选择器多选导入 MP3 / FLAC / M4A / AAC / WAV / OGG / OPUS，复制到应用文档目录离线播放；自动按「歌手 - 歌名」解析文件名，同目录同名 `.lrc` 歌词自动加载；支持移出并同步清理收藏、最近播放、队列与文件。
- **歌词缓存与预取**：内存 + 本机 LRU 缓存（最多 60 首），切歌前后台预取队列下一首歌词，命中缓存后切换歌词零等待。
- **四种播放模式**：顺序播放 / 单曲循环 / 随机播放 / **无限播放**（队列播完后按当前歌手自动检索并追加相似歌曲，持续连播）。
- **播放队列**：底部弹层，支持点按切歌、长按拖拽排序、移出单曲、清空队列；「下一首播放 / 加入队列」入口在每首歌的更多菜单里。
- **歌词**：LRC 解析（一行多时间戳、排序、译文按时间戳就近合并、HTML 实体解码）；460ms 平滑滚动居中、当前句高亮放大、前后句淡入淡出、译文跟随当前句移动、点击歌词跳转进度；酷狗歌词自动回退网易云同曲映射；可切换是否显示译文。
- **3 种可视化模式**（播放页可随时切换，设置页可设默认值）：
  - **3D 舞台**：透视网格、舞台光束、上升粒子、底部频谱柱；
  - **莫比乌斯环**：参数化半扭转带（60 段 × 3 条带深度排序）、流光边缘点、随节拍呼吸缩放；
  - **封面之境**：圆形封面 + 三圈呼吸光环 + 点环 + 底部频谱弧线；
  - 三种模式均由节拍脉冲与 **封面主色调** 驱动（`palette_generator` 提取封面颜色，失败时回退平台主色）。
- **封面 / 主题**：封面通过网易云歌曲详情 / QQ `album.mid` / 酷狗 `Image` 字段加载，http 自动升级 https，加载失败回退品牌渐变占位。
- **本地资料库**：我的音乐分「我的收藏 / 最近播放 / 本地」三个标签页，收藏、最近播放（最多 60 条）、本地音乐索引、搜索历史、可视化模式、歌词译文开关、播放模式全部用 `shared_preferences` 持久化，支持清空（带二次确认）。
- **适配**：手机竖屏 / 横屏 / 平板 / 桌面宽屏自适应布局；已通过 390×844、844×390、1366×900 三种尺寸的组件测试（无溢出）。
- **全套图标**：Android mipmap、iOS AppIcon、macOS AppIcon 均由同一张 1024 原创图标生成。

### 后续版本（下一阶段）

- 网易云扫码登录与会员曲目取流；
- QQ 音乐 / 酷狗 / 汽水音乐跨端登录与取流；
- 插件系统（Windows 版插件为 .NET DLL，无法在移动端直接复用，需按跨端协议另行实现）；
- Windows 端歌单同步、音效 / EQ。

---

## 二、各平台状态

| 平台 | 工程 | 当前状态 | 说明 |
| --- | --- | --- | --- |
| Android | `android/` | ✅ 可构建 APK | `minSdk 23`、`targetSdk 34`，包名 `com.mvplayer.mvplayer`，已声明 `INTERNET`、`WAKE_LOCK`、`FOREGROUND_SERVICE`、`FOREGROUND_SERVICE_MEDIA_PLAYBACK` 并注册 `AudioService` / `MediaButtonReceiver`，允许明文 HTTP 重定向，release 暂用 debug 签名，便于直接安装测试 |
| iOS | `ios/` | 🧩 源码工程已就绪 | 已配置 `NSAppTransportSecurity`、`UIBackgroundModes: audio`、应用名 `MVPlayer`、全套 AppIcon 与 CocoaPods `Podfile`；需在 **macOS + Xcode** 上执行 `pod install` 与签名构建（本 Windows 环境无法编译/签名 iOS） |
| macOS | `macos/` | 🧩 源码工程已就绪 | 已为 Debug / Release entitlements 添加网络与用户选择文件只读权限，ATS 放行音频 CDN，提供 CocoaPods `Podfile`；需在 **macOS + Xcode** 上执行 `flutter build macos --release` |
| Web（仅预览） | `web/` | 🧩 用于 UI 截图验证 | 浏览器存在 CORS，线上音乐接口会被拦截并给出提示；内置演示音轨与全部界面交互可用，不随安装包发布 |

---

## 三、目录结构

```
lib/
├── main.dart                     # 入口：初始化 audio_service 与 AppState，挂载 AppScope + MaterialApp
├── theme.dart                    # 配色、玻璃卡片、渐变按钮、全局 ThemeData、路由动画
├── core/
│   ├── models.dart               # MusicSource / Song / LyricLine / PlayMode / VisualMode / 播放目标
│   ├── playback_service.dart     # audio_service 处理器与 AppState 命令桥（后台播放 / 锁屏 / 线控）
│   ├── lrc.dart                  # LRC 解析、HTML 实体解码、演示音轨原创歌词
│   ├── format.dart               # 时长格式化
│   ├── platforms.dart            # 网易云 / QQ / 酷狗 / 汽水 / 演示 / 本地 六个平台实现与注册表
│   ├── app_state.dart            # 全局状态：播放器、队列、歌词缓存预取、本地导入、搜索聚合去重、持久化
│   ├── platform_info.dart        # 跨平台平台标识（基于 defaultTargetPlatform）
│   ├── http_transport*.dart      # 条件导入 HTTP：IO(HttpClient) / Web(HttpRequest) / 桩
├── widgets/
│   ├── common.dart               # 霓虹背景、品牌标、封面、来源标签、渐变按钮、玻璃卡片、歌曲行
│   ├── visualizers.dart          # 3D 舞台 / 莫比乌斯环 / 封面之境 三种 CustomPainter 可视化
│   ├── lyric_panel.dart          # 平滑滚动歌词面板
│   └── mini_player.dart          # 底部迷你播放条
└── screens/
    ├── home_shell.dart           # 宽屏侧栏 / 窄屏底栏主壳
    ├── discover_page.dart        # 发现页（主视觉、快速搜索、演示音轨、最近播放、路线图）
    ├── search_page.dart          # 搜索页（聚合搜索、来源筛选、历史、骨架屏、说明）
    ├── library_page.dart         # 我的音乐（收藏 / 最近播放 / 本地音乐）
    ├── settings_page.dart        # 设置（可视化、译文、数据管理、关于、路线图）
    ├── now_playing_page.dart     # 全屏播放页（节拍 Ticker、双栏/单栏自适应、进度、控制）
    └── queue_sheet.dart          # 播放队列底部弹层（ReorderableListView）
assets/
├── audio/demo_loop.m4a           # 原创合成演示音轨（32s，96kbps AAC，约 333 KB）
└── icon/app_icon_1024.png        # 原创 1024 图标（已生成 Android/iOS/macOS 全套尺寸）
test/widget_test.dart             # 逻辑单测 + 三种屏幕尺寸组件测试（共 11 项）
```

---

## 四、接口与取流说明

| 来源 | 搜索 | 封面 | 歌词 | 取流 |
| --- | --- | --- | --- | --- |
| 网易云 | `music.163.com/api/search/get` | `/api/song/detail/?ids=[...]` 批量补齐 | `/api/song/lyric?id=&lv=1&kv=1&tv=-1` | `music.163.com/song/media/outer/url?id=<id>.mp3`（不自动跟随 302，手动读取 Location 并把 `http://` 升级为 `https://`；VIP/版权受限返回 404 时给出明确提示） |
| QQ 音乐 | `c.y.qq.com/soso/fcgi-bin/client_search_cp?...&new_json=1` | `https://y.gtimg.cn/music/photo_new/T002R300x300M000{albumMid}.jpg` | `c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?...&nobase64=1`（HTML 实体解码） | 需登录 vkey；预览版自动换源到网易云同名曲 |
| 酷狗 | `songsearch.kugou.com/song_search_v2?...` | `Image` 字段替换 `{size}`→`240` | 免登录 krcs 接口不稳定 → 自动回退网易云同曲歌词 | 需登录 token；预览版自动换源到网易云同名曲 |
| 汽水音乐 | 跨端签名 / 登录适配中 | — | — | 适配中提示 |
| 内置演示 | 本地资源 | 品牌渐变占位 | `lib/core/lrc.dart` 内置原创中英歌词 | `assets/audio/demo_loop.m4a` |
| 本地音乐 | 不联网 | 品牌渐变占位（绿色来源色） | 同目录同名 `.lrc`（UTF-8） | 复制到应用文档目录 `local_music/` 后本地文件播放 |

公共请求头：桌面 Chrome UA + 对应来源 `Referer`；文本解码使用 `utf8(allowMalformed: true)`，JSONP 包裹自动剥离。

---

## 五、构建与验证

### 环境变量（Windows PowerShell）

```powershell
$env:JAVA_HOME   = 'D:\Jdk\jdk-17.0.21.1+2'
$env:ANDROID_HOME = 'D:\AndroidSdk'
$env:ANDROID_SDK_ROOT = 'D:\AndroidSdk'
$env:GRADLE_USER_HOME = 'D:\GradleHome'
$env:PUB_HOSTED_URL = 'https://pub.flutter-io.cn'
$env:FLUTTER_STORAGE_BASE_URL = 'https://storage.flutter-io.cn'
$env:Path = "D:\Flutter\flutter\bin;$env:JAVA_HOME\bin;$env:ANDROID_HOME\platform-tools;$env:Path"
```

### Android

```powershell
cd apps\mvplayer_multi
flutter pub get
flutter analyze
flutter test
flutter build apk --release
# 产物：build\app\outputs\flutter-apk\app-release.apk
```

> Gradle wrapper 使用腾讯镜像 `gradle-8.3-bin.zip`；若网络环境不同可改回 `services.gradle.org`。
> 正式上架前请把 `android/app/build.gradle` 的 release 签名换成自己的 keystore。

### iOS（需 macOS + Xcode）

```bash
cd apps/mvplayer_multi
flutter pub get
cd ios && pod install && cd ../..
flutter build ios --release --no-codesign
# 如需真机安装：open ios/Runner.xcworkspace，在 Xcode 里配置 Team / Bundle ID 后 Archive
```

### macOS（需 macOS + Xcode）

```bash
cd apps/mvplayer_multi
flutter pub get
cd macos && pod install && cd ../..
flutter build macos --release
# 产物：build/macos/Build/Products/Release/MVPlayer.app
```

> macOS 沙盒网络权限已写入 `DebugProfile.entitlements` / `Release.entitlements`；正式分发仍需 Developer ID 签名与公证。

### Web 预览（可选，仅验证 UI）

```powershell
flutter build web --release --web-renderer html
# 用静态服务器打开 build\web，或 flutter run -d chrome
```

---

## 六、测试覆盖

`flutter test` 共 11 项，全部通过：

- LRC 解析（多时间戳 / 排序 / 译文合并 / 空文本）、跨源软去重键、Song JSON 往返、播放模式循环、演示音轨播放、队列增删 / 下一首 / 拖拽排序 / 当前曲不可移除 / 清空、收藏切换；
- 组件测试：
  - 手机竖屏 390×844：发现 → 搜索 → 我的音乐 → 设置 → 播放演示音轨 → 全屏播放页 → 切换 3 种可视化 → 打开队列弹层 → 返回，全程无溢出；
  - 桌面宽屏 1366×900：双栏播放页 + 3 种可视化；
  - 横屏手机 844×390：紧凑双栏播放页。

---

## 七、素材声明

- 演示音轨 `assets/audio/demo_loop.m4a`：由脚本合成的原创 32 秒 Am7–F–C–G 氛围电子循环（120 BPM，正弦和弦 + 分解琶音 + 轻鼓点），无任何第三方版权素材。
- 应用图标 `assets/icon/app_icon_1024.png`：原创生成（深空底 + 霓虹莫比乌斯环 + 播放入口），已裁切并清理四角用于各平台圆角遮罩。
- 界面视觉沿用 MVPlayer Windows 版 v1.0.5 与官网的深空霓虹设计语言。