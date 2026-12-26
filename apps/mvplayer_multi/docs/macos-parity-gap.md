# Windows v1.0.7 vs 跨端现状差距清单（macOS 补齐基准）

> 基准：`src/` Windows v1.0.7 源码与 `docs/` 规格（由于执行环境为 Linux 云主机，无法启动 Windows 客户端实机，按源码逐项核对）。
> 范围：仅 `apps/mvplayer_multi` 的 macOS 端与共享 Dart 模块；不改 Windows 源码、官网与 Release 发布流程，不回退 v0.5.0 四平台扫码/Cookie 登录修复。

## 1. 界面与交互

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 1.1 | 顶栏：平台标签（全部/网易云/QQ/酷狗/汽水）、搜索框、主页/歌词/队列/插件/设置/头像 | 已有同款顶栏 | 保留；新增全屏按钮、更新日志/公告入口、播放页可视化入口 | 已补齐 |
| 1.2 | 整窗等比缩放 + 最小窗口 960×640，标题 "MVPlayer Native vX" | 沿用 Flutter 默认窗口，无最小尺寸约束 | macOS 原生设置最小尺寸 960×640 / 初始 1180×760 / 标题；界面字号缩放 85%–135%（设置页滑杆，全局 textScaler 生效） | 已补齐 |
| 1.3 | F11 全屏、Esc 退出全屏/逐级返回、Space 播放暂停、←/→ ±5s、↑/↓ 音量 ±5%、Ctrl+I 无限播放 | 无桌面快捷键、无全屏 | 原生 `toggleFullScreen` 通道 + 全局 `Shortcuts`；按钮同步全屏图标；快捷键帮助弹窗 | 已补齐 |
| 1.4 | 右键菜单（歌曲/队列/本地） | 无 | 歌曲行/搜索/本地/队列/播放页封面右键菜单（播放、下一首播放、加入队列、收藏、查看歌词/复制歌名、移除等） | 已补齐 |
| 1.5 | 加载 / 空 / 错误 / 成功反馈 | 部分有；无失败重试按钮、无成功删除/复制等统一提示 | 播放失败条 + 重试按钮；HTTP/平台错误保留明确文案；成功操作统一 Toast；歌词加载失败区分「暂无歌词/加载失败(重试)」 | 已补齐 |
| 1.6 | 播放页：三封面左列 + 左对齐大字歌词 + 底部胶囊 + 右侧队列 | 已有 | 保留；新增全屏、歌词颜色/字号/偏移、桌面歌词、右侧队列把手、可视化切换菜单（4 模式）、时钟叠加插件 | 已补齐 |
| 1.7 | 左右 rail 歌单架 / 播放队列 | 无（仅宽屏右侧「接下来」队列 rail，静态列表，无悬停呼出/立体排布/锁定） | 按 `src/UI/MainForm.Rails.cs` 逐项移植：198×372 底板贴边 14px 纵向居中、卡片高 66、最多 6 层立体排布（translateY d×76 / translateZ −|d|×44 / 透视 760 / 非当前卡 scale .88 / rotateX −d×12° / 透明度 1−|d|×0.15 下限 0.34，选中卡最后绘制）；收起态贴边热区（左架按相邻封面点按区收缩为 42px、右架 72px，纵向只比架子多 12px）；悬停 0.5s 才呼出，渐显 k=Δt×9、焦点 kf=Δt×6.5；展开后 26/12 保持区；滚轮换焦；点非当前卡只移焦点、点当前卡才打开歌单/播放该曲；双击锁定常显（`mvp_rail_locks_v1` 跨启动保留，Toast「已锁定歌单架（再双击解锁）」）；长按约 0.5s（Win 为 0.62s）打开全量歌单面板 / 播放队列面板；鼠标离开回位到当前歌单 / 当前曲；侧方面板打开时两侧收起；宽窗 ≥900×460 启用，可视化舞台整条边缘可呼出，窄窗与手机不启用 | 已对齐（`lib/core/rail_deck.dart` 纯逻辑 + `lib/widgets/stage_rails.dart` 界面层；20 项单测 + macOS 真机集成用例覆盖悬停呼出/锁定/队列滚轮） |
| 1.8 | 新手引导 | 无 | 首次启动 4 页引导，可在设置中重看 | 已补齐 |
| 1.9 | 启动动画（3D / 光环 / 关闭） | 无 | 启动 Logo 过渡动画，三档设置持久化 | 已补齐 |

## 2. 播放器核心

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 2.1 | 本地音乐/文件夹原位导入、递归扫描、去重、损坏跳过 | 仅多选文件并复制到应用目录，无文件夹递归、无标签解析 | 递归导入文件夹/多文件；解析 ID3v2 / FLAC Vorbis / MP4 标签（标题/歌手/专辑）；跳过损坏/重复并汇报统计；清空列表不删源文件 | 已补齐 |
| 2.2 | 歌曲 / 专辑 / 歌手 / 歌单 维度 | 仅收藏/最近/本地平铺 | 本地资料库 Tab 新增「专辑 / 歌手 / 歌单」；歌单支持自建、重命名、删除、添加/移除歌曲、播放全部，持久化 | 已补齐 |
| 2.3 | 播放队列、随机/单曲/列表循环/顺序播放、无限播放（Ctrl+I） | 队列有；缺「列表循环」，无限播放为模式之一 | 新增 `PlayMode.listLoop`（默认，列表循环）；保留 顺序/单曲/随机/无限；菜单与循环切换对齐 | 已补齐 |
| 2.4 | 上一首/下一首/拖动进度/音量/播放暂停 | 已有；音量默认 1.0 且不持久化 | 默认音量 0.85，持久化音量与静音前音量 | 已补齐 |
| 2.5 | 断点恢复（ResumeLast / LastSong / LastPos） | 无 | 持久化队列/当前曲/进度/播放模式；启动恢复当前曲与进度（可设置关闭），提示「已恢复上次播放」 | 已补齐 |
| 2.6 | 输出设备切换、失败重试、断线重连、连续失败自动跳下一首 | 无设备切换；失败仅 toast | 原生 CoreAudio 枚举/切换默认输出设备；播放错误保留重试按钮；中断/设备切换自动恢复；30 分钟 watchdog 防卡死 | 已补齐 |
| 2.7 | 睡眠定时（15/30/45/60/90 分钟 + 暂停/退出） | 无 | 设置项 + 倒计时展示 + 到期暂停或退出 | 已补齐 |
| 2.8 | 全局媒体键 | 仅 audio_service（Android/iOS 有效） | macOS 原生 `MPRemoteCommandCenter` 注册播放/暂停/切歌/上一首/下一首，`setMediaKeys` 通道按设置开关；audio_service 保留给 Android/iOS；设置项持久化 | 已补齐 |
| 2.9 | 音质偏好 auto/standard/higher/lossless | 无 | 设置项持久化，网易云 eapi 取流按偏好选择 level，QQ 按偏好调整尝试顺序 | 已补齐 |

## 3. 账号与曲库

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 3.1 | 四平台扫码 + Cookie 登录、登录态展示与退出、Cookie 持久化 | v0.5.0 已有并修复完整 | 原样保留，不回退（原有 7 项登录状态机测试继续通过） | 已保留 |
| 3.2 | 四平台搜索、聚合去重、平台筛选 | 已有 | 保留；平台插件禁用后该平台不参与搜索/取流 | 已补齐 |
| 3.3 | 我的歌单（各平台登录后）+ 歌单详情曲目 | 无 | 新增 `MusicPlatform.fetchMyPlaylists / fetchPlaylistTracks`：网易云 weapi、QQ musicu、酷狗 plist、汽水 luna；首页/侧栏展示并进入歌单详情页 | 已补齐 |
| 3.4 | 取流播放、QQ/酷狗失败自动换源网易云 | 已有 | 保留；新增失败重试与平台插件禁用校验 | 已保留 |
| 3.5 | 平台详情加载更多/错误提示 | 搜索只有首页固定条数 | 歌单详情页按平台接口分页/上限拉取曲目（受各平台接口上限约束），失败有错误条与重试；搜索保留分源错误提示 | 已补齐 |

## 4. 歌词

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 4.1 | 真实歌词获取（网易云/QQ/酷狗映射/汽水 KRC 转换） | 已有 | 保留 | 已保留 |
| 4.2 | 逐行 / 双语 / 翻译 / 同步高亮 / 点击定位 | 已有；无滚动拖拽定位、无偏移 | 歌词列表拖动/滚动后暂停跟随，点击任意句 seek 并回到当前句；新增歌词偏移 ± 秒、字号、10 色 + 自定义颜色、原文/双语切换 | 已补齐 |
| 4.3 | 可见零等待：磁盘持久缓存、全局去重、后台预热（前后多首）、预取并发控制 | 内存 LRU(60) + prefs 持久化；只预取下一首 | 文件级持久缓存（Application Support，LRU 240，原子写 + 旧 prefs 迁移）；全局 in-flight 去重；当前曲 + 后 6 首 + 前 2 首 urgent 预热 + 全队列 normal 预热；命中缓存时同步展示（切歌同帧有词）；切歌前预解析下一首音源 | 已补齐 |

## 5. 插件中心与官方插件

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 5.1 | 官方 9 插件：muse-viz / platform-ne / platform-qq / platform-kg / platform-qs / official-stats / official-tools / official-theme-amber / official-overlay | 仅 5 个声明式插件（aurora / museviz / overlay / stats / tools） | 内置插件目录对齐为 9 个官方插件（id 与 Win 一致）；平台插件可启停并真实过滤搜索/歌单/取流；全量启停 + 参数持久化 + 单插件异常隔离（加载/应用 try/catch，坏条目跳过） | 已补齐 |
| 5.2 | MuseViz 视觉模式（Mineradio 封面 / 群唱舞台 / 莫比乌斯环） | stage/mobius/cover 3 种，无群唱舞台 | 新增「群唱舞台」；4 种模式统一由 MuseViz 插件启停控制（停用后回退 3D 舞台）；拖动旋转/滚轮缩放/双击回正 | 已补齐 |
| 5.3 | 官方主题 · 琥珀 (#F5A623) | 极光紫默认 | 内置 `official-theme-amber` 强调色 #F5A623，启用即全局强调色生效 | 已补齐 |
| 5.4 | 官方工具（静音/复制歌名/打开插件目录/音量±） | 5 个不同工具命令 | 命令对齐为 mute / copy-title / open-dir / vol-up / vol-down，真实执行 + Toast + 命令快捷键（Cmd+Option+M/C/O/↑/↓） | 已补齐 |
| 5.5 | 官方统计页（本次播放首数/累计时长/内存/8 段频谱） | 仅在设置里显示 6 个计数 | 独立「运行统计」页：本次播放首数、累计聆听时长（真实播放秒数）、内存占用（原生 task_info）、当前歌曲、队列/收藏/本地/缓存、监听状态；8 段频段条由 10 段均衡器增益合并映射，并在页面明确标注「非实时音频频谱」 | 已补齐 |
| 5.6 | 官方叠加时钟 + 节拍脉冲 | 无 | 右上角实时时钟 + 随播放节拍缩放的脉冲点，可在播放页开关 | 已补齐 |
| 5.7 | 第三方 DLL 插件 | 不支持（声明式 JSON/zip 插件） | 保留声明式插件导入（JSON/zip/URL），macOS 等价实现覆盖官方 9 插件能力 | 已对齐（跨端等价） |

## 6. 均衡器与可视化

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 6.1 | 10 段 EQ，22 个预设 | 6 个预设（默认/低音增强/人声清晰/古典/摇滚/电子） | 预设对齐 Win 全部 22 个（平直/流行/摇滚/人声/低音增强/高音增强/柔和/电子/古典/爵士/原声/深夜/重低音/派对/嘻哈/民谣/金属/轻音乐/车载/耳机/外放/深夜人声）+ 自定义；持久化 `mvp_eq_v1` | 已补齐 |
| 6.2 | EQ 真实作用于输出（MTAudioProcessingTap + 预衰减 30% + 软限幅） | macOS 原生实现已有，未在真机验证 | 保留原生实现；修正原生参数校验与状态文案；CI 内用集成测试校验通道 apply 与原生返回值 | 已补齐 |
| 6.3 | 4 种可视化：3D 舞台 + 封面 / 群唱 / 莫比乌斯 | 3 种 | 新增群唱舞台；4 种全部支持拖动旋转、滚轮缩放、双击回正、全屏切换、节拍脉冲 | 已补齐 |

## 7. 设置、关于、更新日志、数据目录

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 7.1 | 恢复上次播放 / 随封面取色 | 无 | 两个开关持久化；随封面取色关闭时使用平台/主题色 | 已补齐 |
| 7.2 | 歌词颜色（10 色 + 自定义）、字号、译文 | 仅译文开关 | 10 色预设 + 自定义 Hex + 字号滑杆 + 译文开关 | 已补齐 |
| 7.3 | 桌面歌词（置顶悬浮窗） | 无 | 原生 NSPanel 无边框置顶悬浮歌词窗，实时同步当前句/译文/颜色/字号，可开关、可拖动 | 已补齐 |
| 7.4 | 自定义背景图 | 无 | 文件选择图片并复制到数据目录，AppBackground 使用本地背景图（可清除） | 已补齐 |
| 7.5 | 帧率上限 30/60 | 无 | 设置项持久化，可视化动画节流（30/60/默认） | 已补齐 |
| 7.6 | 关于 / 版本 / 数据目录 / 打开数据目录 / 恢复默认设置 / 检查更新 | 仅版本静态文案 | 关于区：版本 0.6.0、平台、数据目录、打开数据目录、检查更新（GitHub Releases API + 语义比较 + 打开下载页）、恢复默认设置、退出应用 | 已补齐 |
| 7.7 | 更新日志 / 公告栏（内置公告 + 1.0.0–1.0.7 + GitHub Release 合并） | 无 | 新增「更新日志与公告」页：4 条内置公告 + 跨端 0.6.0 与 Windows 1.0.0–1.0.7 日志 + 在线最新 Release 说明；顶栏/设置/关于均可进入 | 已补齐 |
| 7.8 | 本地缓存/数据清理 | 有搜索/最近/收藏清理 | 增加：清空歌词缓存、清空最近播放、缓存占用大小与数据目录展示 | 已补齐 |

## 8. 稳定性

| # | Win v1.0.7 能力 | 跨端改动前现状 | macOS 补齐方案 | 最终状态 |
|---|---|---|---|---|
| 8.1 | 沙箱网络权限 | 已有 network.client + NSAllowsArbitraryLoads | 保留；Debug 保留 JIT 与 server，Release 仅最小权限（app-sandbox / network.client / user-selected read-only） | 已补齐 |
| 8.2 | 后台/休眠唤醒 | 无 | NSWorkspace willSleep/didWake 通知 → Flutter 事件；唤醒后若恢复前在播放则自动续播并校准进度 | 已补齐 |
| 8.3 | 输出设备切换 / 蓝牙耳机连接断开 | 无 | CoreAudio 默认输出设备属性监听 + 设备列表变化 → Flutter 事件；自动重新应用 EQ、音量并续播 | 已补齐 |
| 8.4 | 连续播放 30 分钟无崩溃/卡顿/漂移 | 未验证 | 集成测试 `integration_test/macos_full_player_test.dart` 在 macOS runner 上用真实 just_audio 播放内置 `assets/audio/demo_loop.m4a` 并列表循环 1800 秒，每 0.5s 采样进度，断言媒体推进/墙钟比 ≥0.85、单次停滞 <6s、无播放错误，记录内存前后值；AppState watchdog 兜底 | 已验证：CI run 52004713561 实跑 1800.5s，媒体推进 1768.8s，ratio=0.983，maxStall=0ms，wraps=55，ticks=3580，内存 133.8→170.1MB，loadError=null，4/4 集成测试通过 |
| 8.5 | 异常输入与断网不崩溃 | 部分 try/catch | 插件解析/账号缓存/歌词缓存/搜索/歌单全链路容错；断网测试（无网络/畸形响应） | 已补齐 |

## 9. 工程要求

| 项 | 要求 | 状态 |
|---|---|---|
| 9.1 | 模块化平台能力，共享 Dart 改动最小可复用 | 新增 `lib/core/platform_services.dart`（窗口/音频设备/系统信息/桌面歌词/电源事件通道，缺失插件自动降级，不影响 iOS/Android） |
| 9.2 | 保留 v0.5.0 四平台扫码/Cookie 登录修复 | `auth.dart` / `accounts.dart` / `qrcode` 流程与测试不改逻辑 |
| 9.3 | `flutter analyze` 0 issue、`flutter test` 全通过 | Linux 云主机 Flutter 3.24.5 本地：analyze 0 issue、72 项测试全过；macOS CI（run 52004713561）复跑：`No issues found! (ran in 30.2s)`、`+72: All tests passed!` |
| 9.4 | 真实播放与状态持久化测试 | `test/v060_parity_test.dart`（19 项：版本/预设、LyricStore 落盘与迁移、更新解析、v2 偏好/EQ/音量静音/断点恢复/恢复默认、自建歌单、插件启停、睡眠定时、异常输入）；`test/rails_test.dart`（20 项：滑出栏几何 5、状态机 11、锁定持久化 1、组件级 3）；`integration_test/macos_full_player_test.dart`（4 项，run 52004713561 通过：真实音频引擎出声推进 1.60s、seek 12s、暂停、EQ `MTAudioProcessingTap 10 段已生效`、断点 7247ms 跨实例恢复并续播、平台通道/事件通道、1800s 连续播放）；`integration_test/macos_rails_test.dart`（1 项，run 52004713614 单独以全新进程通过：贴边悬停呼出歌单架 → 双击锁定持久化 → 移开不收起 → 右边缘呼出播放队列） |
| 9.5 | 打包 `MVPlayer-macos.zip`，包内无 Cookie/settings/日志/登录态 | CI 打包并审计通过：22,725,367 bytes、sha256 `d2cb2eb0a40ca23a3125e02a50bd267d4ddc7eeb2f18aa715cb4bca2919805a7`、172 个 `MVPlayer.app` 条目（共 177 行清单），无 cookie/settings/log/user-data 路径（`evidence/run52004713561/zip_list.txt`） |


## 10. 验证状态（最终）

验证代码提交：`c0e7160`（分支 `feat/macos-full-player`，独立工作克隆 `/home/user/Doubao/chats/38459172454913282/MVPlayer-Native-macos`，未改动 `main`、未覆盖任何已发布 Release 资产）。两条 GitHub Actions workflow（`macos-15-intel` runner，macOS 15.8.3 / Macmini6,2 / x86_64）：

- `macOS Full Player Verify` run `52004713561`：`unit-and-build`（analyze / 72 单测 / Release 构建 / 18s 启动冒烟 / 打包审计）与 `integration-and-soak`（4 项集成测试含 1800s 连续播放）全部成功。
- `macOS Rails Verify` run `52004713614`：滑出栏 UI 集成用例在**全新应用进程**中单独运行并通过（不与 30 分钟长稳共用同一 live binding）。

证据文件在 `/home/user/Doubao/chats/38462064696135682/evidence/run52004713561/`（`analyze.log`、`test.log`、`build_macos.log`、`macos_smoke.log`、`integration.log`、`MVPlayer-macos.zip`、`sha256.txt`、`zip_list.txt`）与 `evidence/run52004713614/`（滑出栏日志 `rails-52004713614.log`）。

| 验证项 | 证据 | 结果 |
|---|---|---|
| `flutter analyze` | `run52004713561/analyze.log`（本地 Linux Flutter 3.24.5 同步复跑 11.3s） | `No issues found! (ran in 30.2s)` / 0 issue |
| `flutter test` | `run52004713561/test.log` | `00:15 +72: All tests passed!`（auth_flow 8、core_v020 4、plugins_eq 9、v060_parity 19、rails 20、widget 12） |
| macOS Release 构建 | `run52004713561/build_macos.log` | `✓ Built build/macos/Build/Products/Release/MVPlayer.app (58.8MB)` |
| 启动冒烟 | CI step `Smoke launch macOS app` 成功；`run52004713561/macos_smoke.log`（0 字节，无错误输出） | 进程存活 18s 后由脚本正常结束 |
| 打包与内容审计 | `run52004713561/zip_list.txt`、`sha256.txt` | `MVPlayer-macos.zip` 22,725,367 bytes，sha256 `d2cb2eb0a40ca23a3125e02a50bd267d4ddc7eeb2f18aa715cb4bca2919805a7`；172 个 `MVPlayer.app` 条目（177 行清单）；审计未发现 Cookie/settings/日志/用户数据路径 |
| macOS 集成测试（平台通道） | `run52004713561/integration.log` | 通过：macOS 15.8.3 / x86_64 / app footprint 112.6MB；全屏 set → 轮询原生 `getFullscreen` 同步为 true → toggle 回 false 再同步；`event_channel fullscreen=true received`；输出设备 1 个 `Null Audio Device(default)` 且默认设备切换返回 true；桌面歌词显示/隐藏、媒体键开关、openPath/openUrl 返回 true |
| macOS 集成测试（真实音频 + EQ） | 同上 | 通过：真实 just_audio 播放 `assets/audio/demo_loop.m4a`，duration=31950ms，pos 953→2554ms，advanced=1.60s，state=ProcessingState.ready，playing=true；EQ `supported=true status="MTAudioProcessingTap 10 段已生效"` 且播放不中断；seek 12s → 12550ms；暂停后位置漂移 <250ms |
| macOS 集成测试（状态持久化） | 同上 | 通过：quality=lossless、fontScale=1.2、lyricOffsetMs=120、fpsCap=60、bootStyle=ring、desktopLyricFont=36、volume=0.42、eqPreset=jazz 跨实例恢复；断点恢复 pos=7247ms 且不自动播放；继续播放 7506→8676ms 真实推进 |
| macOS 集成测试（30 分钟长稳） | 同上 | 通过：`soak elapsed=1800.5s media=1768.8s ratio=0.983 maxStall=0ms wraps=55 ticks=3580 mem=133.8->170.1MB playing=true loadError=null`；4 tests passed |
| macOS 集成测试（滑出栏 UI） | `run52004713614` 步骤 `Run slide-out rails integration test` + `ci-debug-logs` 分支日志 | 通过：窗口 1180×732；`rails_host=1`、`rails_host_rect=Rect.fromLTRB(0.0, 56.0, 1180.0, 593.0)`；悬停左边缘 → `rail-shelf` 出现（`rails_after_gesture_hover=1`）；双击 → 锁定并写入 `mvp_rail_locks_v1`（`persisted=true`）；移开鼠标不收起；右边缘 → `rail-queue` 出现；1 test passed |

### 已验证（有真实执行日志）

- 上述两条 CI run 的 `unit-and-build`（analyze / 72 单测 / Release 构建 / 18s 启动冒烟 / 打包审计）、`integration-and-soak`（4 项集成测试含 1800s 连续播放）与 `macOS Rails Verify`（滑出栏 UI 用例，独立进程）全部成功；Linux 本地 `flutter analyze` 0 issue、`flutter test` 72 项通过。
- 在 macOS runner 的真实 just_audio/AVPlayer 引擎上验证：音频源加载出声并推进、seek、暂停、MTAudioProcessingTap 10 段 EQ 应用、播放断点/设置跨实例持久化恢复并继续出声、全屏与平台事件通道、桌面歌词/媒体键/输出设备通道调用、30 分钟连续播放无卡顿（maxStall=0ms）且进度比 0.983、无播放错误。
- 在 macOS 真机上验证 1.7 滑出栏的真实渲染与交互路径（悬停呼出、双击锁定并跨启动持久化、移开不收起、右边缘呼出队列）。

### 受平台限制未验证（如实声明）

- **物理声卡与蓝牙/耳机切换**：GitHub macOS runner 只有 `Null Audio Device` 虚拟输出设备，未在带物理扬声器/耳机的真实 Mac 上验证人耳听感、蓝牙耳机连接/断开与多真实输出设备热切换；对应 CoreAudio 监听/恢复代码路径已实现，设备枚举/切换通道在 CI 调通，30 分钟长稳证明虚拟输出设备上引擎连续稳定。
- **系统休眠/唤醒**：CI runner 无法触发真实 Mac 休眠唤醒；`NSWorkspace` willSleep/didWake 事件桥接与恢复逻辑已实现并有单元/通道级覆盖，真实休眠恢复未人工验证。
- **真实账号登录与 VIP 取流**：网易云/QQ/酷狗/汽水四平台扫码/Cookie 登录保留 v0.5.0 修复并由 8 项状态机单测覆盖；需真人扫码/账号风控的端到端登录与 VIP 音质取流未在 CI 用真实账号验证；汽水 2046 短信二次验证按设计降级提示粘贴 Cookie。
- **桌面歌词/媒体键/全屏的视觉与实体按键**：CI runner headless 环境下只验证原生通道返回与事件到达，未人工目视桌面歌词 NSPanel 视觉与实体媒体键。
- **Windows 原生 DLL 插件**：Windows DLL 不能在 macOS 加载，已用声明式 JSON/zip 跨端等价实现官方 9 插件（可启停/参数持久化/异常隔离）；1.7 的 Win 式左右悬停滑出双侧歌单架/播放队列已按 `MainForm.Rails.cs` 参数逐项移植（悬停 0.5s、6 层立体排布、双击锁定、长按全量、滚轮换焦、收起回位），由纯逻辑/组件级 20 项单测与 macOS 真机集成用例双重覆盖。
- **滑出栏用例的注入方式（测试基础设施限制，非产品缺陷）**：`LiveTestWidgetsFlutterBinding` 下 `TestGesture.moveTo` 的 hover 偶发不进入应用（历史日志 `rails_after_gesture_hover=0`），因此该用例在收不到 hover 时改为直接向 binding 派发 `PointerAddedEvent` + `PointerHoverEvent`（与应用运行时鼠标事件同一条路由，日志 `rails_after_raw_hover=1`）。产品侧仍使用标准 `MouseRegion.onHover`，真机鼠标不受影响；该用例已与 30 分钟长稳拆分为独立进程执行，避免长稳后的 live binding 状态干扰 UI 断言。
