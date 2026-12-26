# MVPlayer 跨端版（Android / iOS / macOS）

> 版本：`0.5.0 (build 5)` · Flutter 3.24.5 / Dart 3.5.4
> 与 Windows 端 **MVPlayer v1.0.7** 对齐：黑灰配色、同款顶栏与平台标签、首页每日推荐、三封面播放页、悬浮播放胶囊、右侧播放队列，以及 Windows 同款黑底白 M 应用图标。

一套 Flutter 代码覆盖 **Android、iOS、macOS** 三个平台。

---

## 一、0.5.0 功能清单

- **界面与图标对齐 Windows**：黑灰配色与同款顶栏（平台标签：全部 / 网易云 / QQ / 酷狗 / 汽水、搜索框、主页 / 歌词 / 队列 / 设置 / 头像）；首页按时段问候与时钟、继续播放、我喜欢、本地音乐、网易云每日推荐 Hero 卡与最近播放；播放页三张斜放封面、左对齐大字歌词（译文可切换）、底部悬浮播放胶囊；右侧滑出播放队列抽屉；Android / iOS / macOS 图标统一为 Windows 同款黑底白 M。
- **四平台聚合搜索**：网易云、QQ 音乐、酷狗、汽水音乐并行检索，round-robin 交错展示；同名曲按「歌名 + 主歌手」软去重合并，优先保留免登录可播的网易云音源；支持来源筛选、搜索历史（本机 12 条）、骨架屏、空态与错误提示。
- **多平台账号登录（设置 → 账号登录，0.5.0 起四平台全部支持应用内扫码 + 粘贴 Cookie）**：
  - 网易云：扫码（`unikey` 的 `NMTID` 会话随轮询带上 → `client/login` 803 合并 `MUSIC_U` / `__csrf`）或粘贴 Cookie；登录后 `resolvePlayback` 优先走 eapi `/eapi/api/song/enhance/player/url/v1`（exhigh → higher → standard），失败回落外链。
  - QQ 音乐：**扫码登录已实现完整 QQ 互联 OAuth**：`ptqrshow` 服务端 PNG（展示原图）+ `qrsig` → `ptqrlogin`（`ptqrtoken = hash33(qrsig)`，66 等待 / 67 已扫 / 65 过期 / 0 成功）→ 带同一 Cookie 会话跟随 `graph.qq.com/oauth2.0/authorize` 取 `code` → `QQConnectLogin.LoginServer/QQLogin` 换 `musicid + musickey` → 拼 `uin/qm_keyst/qqmusic_key/qqmusic_uin/tmeLoginType` Cookie；也支持粘贴 Cookie（必须含 `uin` 与 `qm_keyst / qqmusic_key / music_key / wxskey`），通过 `music.UserInfo.userInfo` 的 `req.code == 0` 严格校验；取流使用 `CgiGetVkey`（M800 / F000 / RS01 / C400 / M500，`http://` 升级 `https://`），区分 VIP 无权限（104003）与一般失败。
  - 酷狗：扫码（`login-user.kugou.com/v2/qrcode`，MD5 双夹盐签名；二维码内容修正为 `...?appid=1014&qrcode=<key>`，此前缺少 `qrcode=` 导致扫码无效）或粘贴 Cookie（非 0 `userid` + `token`）；取流 `getSongInfo.php?cmd=playInfo`，`key = md5(hash + 'kgcloud')`；歌词回退网易云同曲。
  - 汽水音乐：扫码（`passport/web/get_qrcode` 拿到服务端 `qrcode_index_url` 与二维码 PNG，轮询带 `passport_csrf_token` 等会话 Cookie；`check_qrconnect` 确认后合并 `session_cookie` / Set-Cookie，必要时跟随 `redirect_url` 收会话）或粘贴 Cookie（强特征 `sessionid_ss / sid_guard / sid_tt`）；校验 `luna/pc/me?aid=386088`。遇到 2046 短信二次验证会明确提示改用粘贴 Cookie。
  - 所有多步登录统一使用手动重定向 + 持久 Cookie jar 的 HTTP 会话（`_followWithJar`），解决此前每次请求新建 `HttpClient` 导致 `qrsig / passport_csrf_token / redirect_url` 会话丢失的问题。
  - Cookie / 登录态仅保存在本机 `shared_preferences`，不会写入安装包或上传。
- **汽水音乐**：免登录车机通道（`platform/client/token/get` 缓存 25 分钟，`platform` 开放接口搜索，`seo_track` api 3.5s → beta 2.8s 双通道取流与 KRC→LRC 歌词），过滤加密视频与加密音质。
- **失败自动换源**：QQ / 酷狗 / 汽水不可播（`PlaybackUnavailable` / `HttpFetchException`）时自动检索网易云同名曲替换队列项播放，无替代则明确报错。
- **后台播放与系统媒体控制**：Android 前台媒体服务 + 媒体通知 / 锁屏控制、iOS 后台音频与控制中心、耳机线控；由 `audio_service` + `audio_session` 驱动。
- **本地音乐**：系统文件选择器多选导入 MP3 / FLAC / M4A / AAC / WAV / OGG / OPUS，复制到应用文档目录离线播放；解析「歌手 - 歌名」；同目录同名 `.lrc` 自动加载。
- **歌词**：LRC 解析（一行多时间戳、译文合并、HTML 实体解码）、460ms 平滑滚动居中、当前句高亮放大、译文跟随、点击跳转；内存 + 本机 LRU 缓存（最多 60 首）与队列下一首后台预取。
- **3 种可视化**：3D 舞台、莫比乌斯环、封面之境；随节拍脉冲与封面主色调驱动；支持插件注入律动强度与三色色板（MuseViz 插件）。
- **跨端插件中心（设置 → 插件与扩展 → 插件中心）**：
  - 官方内置 5 个声明式插件：`官方主题 · 极光紫`、`官方可视化 · MuseViz 律动`、`官方歌词 · 舞台悬浮`、`官方数据 · 聆听统计`、`官方工具 · 快捷合集`。
  - 插件包为 JSON 清单，或包含 `plugin.json` 的 zip（扩展名可为 `.json / .mvplugin / .zip`）；支持从文件或 URL（含 GitHub Raw）导入、启停、移除。
  - 同一类型同时只生效排序最靠前的已启用插件；插件不执行任意代码。
  - 插件清单字段：`id`（3–64 位 `[a-z0-9._-]`，`official.*` 保留）、`name`、`version`、`author`、`description`、`type`（`theme / visualizer / lyric / tools / stats`）；效果字段：`accent`（theme）、`visualIntensity` + `palette`（visualizer）、`lyricScale` + `lyricGlow`（lyric）、`actions`（tools，支持 `clear_lyric_cache / toggle_translation / cycle_play_mode / clear_search_history / clear_recent`）。
- **10 段 EQ 均衡器（设置 → 均衡器 EQ）**：
  - 频段 31 / 62 / 125 / 250 / 500 / 1K / 2K / 4K / 8K / 16K Hz，±12 dB，24 档；预设：默认、低音增强、人声清晰、古典、摇滚、电子；支持自定义推子与全部归零。
  - 参数保存在 `mvp_eq_v1`，实时下发原生通道 `com.mvplayer/eq`（`apply`，携带 `enabled / gains / sessionId`）。
  - **Android**：`EqController.kt` 在 API 28+ 使用 `DynamicsProcessing`（10 段 postEq + 输入预衰减）；低版本或厂商不支持时回退系统 `Equalizer` 并高亮提示；监听 `just_audio` 的 `androidAudioSessionIdStream`，会话变化自动重建效果。
  - **iOS / macOS**：工程内置 `packages/just_audio`（path 依赖，0.9.42 + EQ patch），`UriAudioSource` 创建每个 `IndexedPlayerItem` 时挂载 `MTAudioProcessingTap`（`kMTAudioProcessingTapCreationFlag_PostEffects`）到 `audioMix`，在 `MVEQProcessor.m` 中实现 10 段 RBJ peaking biquad（Q=1.41）+ 30% 最大提升预衰减 + tanh 软限幅；`AppDelegate.swift` / `MainFlutterWindow.swift` 注册 `com.mvplayer/eq` 通道。全部 0 dB 时比特级旁路。
  - 原生返回 `{supported, engine, message}`，设置页实时展示状态；如果设备不支持会显示黄色提示而非静默失败。
- **四种播放模式**：顺序 / 单曲循环 / 随机 / 无限播放（自动扩池）。
- **本地资料库**：收藏、最近播放（最多 60 条）、本地音乐、搜索历史、可视化模式、歌词译文、播放模式全部本机持久化。
- **适配**：390×844、844×390、1366×900 三种尺寸组件测试无溢出；离线逻辑、插件/EQ、四平台登录状态机单测共 33 项。

### 已知限制

- 汽水扫码若触发抖音 2046 短信二次验证，跨端版会提示改用「粘贴 Cookie」登录（Windows 端已支持短信验证，跨端暂未内置验证码输入页）。
- 真实账号登录后的 VIP 取流（网易云 eapi 加密路径、QQ / 酷狗 / 汽水会员曲目）依赖各自账号与风控，未用真实账号在 CI 中验证；免费曲目 / 免登录汽水取流已联网实测。
- 跨端版无法加载 Windows 的 .NET DLL 插件；跨端使用声明式插件协议。
- iOS IPA 为未签名构建，需要自签安装。

---

## 二、各平台状态

| 平台 | 工程 | 当前状态 | 说明 |
| --- | --- | --- | --- |
| Android | `android/` | ✅ 可构建 APK | `minSdk 23`、`targetSdk 34`，包名 `com.mvplayer.mvplayer`；`MainActivity` 注册 EQ 通道 |
| iOS | `ios/` | ✅ GitHub Actions macOS runner 编译 + 单测 | `AppDelegate.swift` 注册 EQ 通道；`MVEQProcessor` 通过 `packages/just_audio/ios` 编译 |
| macOS | `macos/` | ✅ GitHub Actions macOS runner 编译 + 单测 + 启动冒烟 | `MainFlutterWindow.swift` 注册 EQ 通道；`MVEQProcessor` 通过 `packages/just_audio/macos` 编译 |

---

## 三、目录结构

```
lib/
├── main.dart                     # 入口：audio_service、AppState、AppScope
├── theme.dart                    # 配色、玻璃卡片、渐变按钮、主题
├── core/
│   ├── models.dart               # MusicSource / Song / LyricLine / PlayMode / VisualMode
│   ├── playback_service.dart     # audio_service 处理器与命令桥
│   ├── lrc.dart                  # LRC 解析、HTML 实体、演示歌词
│   ├── platforms.dart            # 四平台真实实现 + 本地/演示平台
│   ├── accounts.dart             # 账号模型、Cookie 工具、扫码登录类型
│   ├── auth.dart                 # 四平台 Cookie 校验与扫码登录流程
│   ├── netease_crypto.dart       # weapi / eapi AES + RSA 加密
│   ├── qishui_api.dart           # 汽水公开 API、token 缓存与 KRC→LRC
│   ├── equalizer.dart            # 10 段频率、预设、预衰减计算
│   ├── plugin_system.dart        # 声明式插件模型、内置插件、解析与校验
│   ├── app_state.dart            # 全局状态：播放、队列、歌词、插件、EQ、持久化
│   └── http_transport*.dart      # 条件 HTTP：IO / Web / 桩
├── widgets/                      # 通用组件、可视化、歌词面板、迷你播放条
└── screens/                      # 主壳、发现、搜索、我的音乐、设置、播放页、账号登录、插件中心、队列
packages/just_audio/              # 本地 vendored just_audio（Apple EQ MTAudioProcessingTap patch）
test/
├── widget_test.dart              # 基线与三尺寸布局测试
├── core_v020_test.dart           # 本地音乐 / 平台 / 队列等
├── plugins_eq_test.dart          # 插件解析、序列化、EQ 参数测试
└── auth_flow_test.dart           # 四平台扫码登录状态机（网易云 / QQ OAuth / 酷狗 / 汽水）
```

---

## 四、构建与测试

```bash
cd apps/mvplayer_multi
flutter pub get
flutter analyze
flutter test

# Android
flutter build apk --release

# Apple（需要 macOS + Xcode；CI 使用 .github/workflows/apple-release-050.yml 的 macos-15-intel runner）
flutter build macos --release
flutter build ios --release --no-codesign
flutter build ios --simulator --debug   # 验证模拟器架构编译
```

提交前请确认没有把真实 Cookie、`settings.json` 或日志文件打进安装包（本项目源码不包含任何账号登录态）。
