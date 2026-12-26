/// 应用内「更新日志 / 公告」的内置数据（离线兜底）。
/// 公告文案与 Windows v1.0.7 `ChangelogData.cs` 对齐，并补充跨端 0.6.0 条目。
library;

class AppAnnouncement {
  final String date;
  final String tag;
  final String title;
  final String body;

  const AppAnnouncement({
    required this.date,
    this.tag = '公告',
    required this.title,
    required this.body,
  });
}

class ChangelogLine {
  final bool bullet;
  final String text;

  const ChangelogLine(this.text, {this.bullet = true});
}

class ChangelogEntry {
  final String version;
  final String date;
  final String title;
  final List<ChangelogLine> lines;

  const ChangelogEntry({
    required this.version,
    required this.date,
    required this.title,
    required this.lines,
  });
}

/// 最新公告排在最前。
const List<AppAnnouncement> kAnnouncements = [
  AppAnnouncement(
    date: '2026-12-26',
    tag: '版本',
    title: '跨端 macOS 0.6.0 发布：与 Windows v1.0.7 功能对齐',
    body: 'macOS 端补齐完整播放器：本地音乐/文件夹导入与标签解析、我的歌单与自建歌单、断点恢复、'
        '22 个均衡器预设、4 种可视化舞台（含群唱舞台）、9 个官方插件等价实现、桌面歌词、'
        '全屏与桌面快捷键、输出设备切换、更新日志与公告、自动检查更新以及休眠唤醒/设备切换恢复。',
  ),
  AppAnnouncement(
    date: '2026-12-26',
    tag: '版本',
    title: 'MVPlayer v1.0.7 更新说明',
    body: '本次更新新增整窗等比缩放：拖动窗口右下角握把或窗口边缘改变大小时，标题栏、页面、设置面板、'
        '按钮图标与全部文字字体都会按同一比例放大或缩小；同时适配鼠标点击、滚轮、搜索框与拖动条命中，'
        '播放页与全屏画面也保持清晰等比显示。',
  ),
  AppAnnouncement(
    date: '2026-12-26',
    tag: '版本',
    title: 'MVPlayer v1.0.6 更新说明',
    body: '本次更新加入应用内「更新日志 / 公告」与启动自动检查更新：每次打开软件都会自动检查 GitHub 新版本，'
        '发现更新时可直接查看说明并一键下载安装。同时修复部分网络下更新下载失败的问题，'
        '自动切换可用线路并校验文件完整性。',
  ),
  AppAnnouncement(
    date: '2026-12-24',
    tag: '平台',
    title: '汽水音乐已正式接入',
    body: '支持扫码登录，歌单、搜索、播放、歌词全链路可用；可在登录面板选择汽水音乐扫码或粘贴 Cookie 登录。',
  ),
  AppAnnouncement(
    date: '2026-12-24',
    tag: '插件',
    title: '官方插件支持一键直装',
    body: '官网「官方插件」页按分类展示全部官方插件，点击即可通过 mvplayer:// 协议直装到 MVPlayer，'
        '也可以在软件内导入插件。',
  ),
];

/// 内置更新日志（新版本在前）。
const List<ChangelogEntry> kChangelogEntries = [
  ChangelogEntry(
    version: '0.6.0',
    date: '2026-12-26',
    title: '跨端 macOS 端功能对齐 Windows v1.0.7',
    lines: [
      ChangelogLine('完整播放器：列表循环 / 顺序 / 单曲循环 / 随机 / 无限播放，断点恢复、音量持久化、'
          '睡眠定时、输出设备切换与失败重试'),
      ChangelogLine('本地音乐：导入音频 / 文件夹递归扫描、ID3v2 / FLAC / MP4 标签解析、歌曲 / 专辑 / 歌手 / 歌单与自建歌单'),
      ChangelogLine('四平台账号：保留 0.5.0 四平台扫码与 Cookie 登录修复；新增我的歌单与歌单详情（网易云 / QQ / 酷狗 / 汽水）'),
      ChangelogLine('歌词：零等待缓存（文件持久缓存 + 前后多首预热 + 请求去重）、拖动定位、偏移 / 字号 / 11 色自定义与桌面歌词'),
      ChangelogLine('插件中心：9 个官方插件等价实现（MuseViz / 四平台音源 / 统计页 / 官方工具 / 琥珀主题 / 叠加时钟），启停与参数持久化'),
      ChangelogLine('均衡器 22 个预设对齐 Windows；可视化新增群唱舞台，支持拖动旋转、滚轮缩放、双击回正与全屏'),
      ChangelogLine('设置 / 关于 / 更新日志与公告 / 数据目录 / 检查更新 / 启动动画 / 新手引导 / 字号缩放'),
      ChangelogLine('稳定性：沙箱最小权限、休眠唤醒与音频设备切换恢复、播放 watchdog、30 分钟连续播放集成测试'),
    ],
  ),
  ChangelogEntry(
    version: '0.5.0',
    date: '2026-12-24',
    title: '四平台扫码登录全链路修复',
    lines: [
      ChangelogLine('网易云 unikey 会话 Cookie 随轮询携带，803 合并 MUSIC_U / __csrf 并校验账号'),
      ChangelogLine('QQ 音乐扫码登录完整 QQ 互联 OAuth → musickey；酷狗二维码补全 qrcode= 参数'),
      ChangelogLine('汽水音乐改用服务端原图与 qrcode_index_url，确认后合并会话 Cookie，2046 给出降级提示'),
      ChangelogLine('统一持久 Cookie 会话与手动重定向，修复多步登录跨请求 Cookie 丢失'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.7',
    date: '2026-12-26',
    title: '整窗等比缩放（含字体）',
    lines: [
      ChangelogLine('拖动窗口右下角握把或窗口边缘调整大小时，整个界面按同一比例等比放大 / 缩小'),
      ChangelogLine('右下角新增可视化缩放握把；全屏模式下自动隐藏'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.6',
    date: '2026-12-26',
    title: '更新日志与启动自动检查更新',
    lines: [
      ChangelogLine('应用内「更新日志 / 公告」入口，启动自动检查 GitHub 新版本'),
      ChangelogLine('更新下载自动切换可用线路并校验 SHA-256'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.5',
    date: '2026-12-24',
    title: '全屏按钮与官方插件中心',
    lines: [
      ChangelogLine('播放器顶栏新增全屏按钮与 F11 / Esc 切换'),
      ChangelogLine('官方插件中心独立视图，支持启用 / 停用与密钥参数'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.4',
    date: '2026-12-24',
    title: '十段均衡器与 MuseViz 模式修复',
    lines: [
      ChangelogLine('10 段均衡器 22 个预设 + 预衰减 + 软限幅，实时作用于 PCM 输出'),
      ChangelogLine('MuseViz：Mineradio 封面 / 群唱舞台 / 莫比乌斯环，拖动旋转、滚轮缩放、双击回正'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.3',
    date: '2026-12-24',
    title: '汽水音乐接入与歌词零等待',
    lines: [
      ChangelogLine('汽水音乐扫码 / Cookie 登录、搜索、歌单、取流与 KRC 歌词转换'),
      ChangelogLine('歌词磁盘缓存 + 后台预热 + 共享取词去重，点歌零等待显示'),
    ],
  ),
  ChangelogEntry(
    version: '1.0.2',
    date: '2026-12-15',
    title: '修复应用内更新资产解析',
    lines: [ChangelogLine('修复更新说明解析与部分网络下资产下载失败问题')],
  ),
  ChangelogEntry(
    version: '1.0.1',
    date: '2026-12-15',
    title: '稳定性更新',
    lines: [ChangelogLine('修复播放卡顿与异常退出，优化音频设备切换恢复')],
  ),
  ChangelogEntry(
    version: '1.0.0',
    date: '2026-12-14',
    title: '首个公开测试版',
    lines: [
      ChangelogLine('网易云 / QQ 音乐 / 酷狗 / 汽水音乐四平台汇成一张歌单'),
      ChangelogLine('本地音乐、歌词同步、10 段均衡器、MuseViz 可视化与官方插件中心'),
    ],
  ),
];