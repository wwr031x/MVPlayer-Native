import 'dart:async';

import 'package:flutter/material.dart';

import '../core/app_info.dart';
import '../core/app_state.dart';
import '../core/equalizer.dart';
import '../core/models.dart';
import '../core/platform_info.dart';
import '../core/platform_services.dart';
import '../core/plugin_system.dart' show normalizeHexColor;
import '../theme.dart';
import '../widgets/common.dart';
import 'account_login_page.dart';
import 'changelog_page.dart';
import 'plugin_center_page.dart';

/// 设置页：播放行为、歌词外观、音频输出、本地音乐、均衡器、账号、插件、数据与关于。
class SettingsPage extends StatelessWidget {
  const SettingsPage({super.key});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 28),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 820),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                '设置',
                style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800),
              ),
              const SizedBox(height: 2),
              const Text(
                '播放、歌词、音质、本地数据与关于 · 对齐 Windows v1.0.7',
                style: TextStyle(fontSize: 10.5, color: AppColors.dim),
              ),
              const SizedBox(height: 16),
              const SectionTitle('播放与可视化'),
              GlassCard(
                solid: true,
                padding: EdgeInsets.zero,
                child: Column(
                  children: [
                    Padding(
                      padding: const EdgeInsets.fromLTRB(15, 14, 15, 14),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          const Text(
                            '默认可视化模式',
                            style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                          ),
                          const SizedBox(height: 3),
                          const Text(
                            '进入播放页时使用的可视化效果，也可以在播放页随时切换',
                            style: TextStyle(fontSize: 11.5, color: AppColors.muted),
                          ),
                          const SizedBox(height: 11),
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: app.availableVisualModes.map((m) {
                              final selected = app.visualMode == m;
                              return Material(
                                color: selected
                                    ? fade(app.accentColor, 0.16)
                                    : fade(Colors.white, 0.04),
                                borderRadius: BorderRadius.circular(12),
                                clipBehavior: Clip.antiAlias,
                                child: InkWell(
                                  onTap: () => app.setVisualMode(m),
                                  child: Container(
                                    padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 9),
                                    decoration: BoxDecoration(
                                      borderRadius: BorderRadius.circular(12),
                                      border: Border.all(
                                        color: selected
                                            ? fade(app.accentColor, 0.55)
                                            : AppColors.line,
                                      ),
                                    ),
                                    child: Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Icon(
                                          m.icon,
                                          size: 16,
                                          color: selected ? app.accentColor : AppColors.muted,
                                        ),
                                        const SizedBox(width: 6),
                                        Text(
                                          m.label,
                                          style: TextStyle(
                                            fontSize: 12.5,
                                            fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                                            color: selected ? app.accentColor : AppColors.muted,
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),
                                ),
                              );
                            }).toList(),
                          ),
                        ],
                      ),
                    ),
                    const Divider(height: 1),
                    Padding(
                      padding: const EdgeInsets.fromLTRB(15, 6, 8, 6),
                      child: Row(
                        children: [
                          const Icon(Icons.translate_rounded, size: 19, color: AppColors.cyan),
                          const SizedBox(width: 10),
                          const Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text('显示歌词译文', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                                SizedBox(height: 2),
                                Text(
                                  '中英对照歌词随当前句移动，可在播放页实时切换',
                                  style: TextStyle(fontSize: 11.5, color: AppColors.muted),
                                ),
                              ],
                            ),
                          ),
                          Switch(
                            value: app.showTranslation,
                            activeColor: AppColors.cyan,
                            onChanged: app.setShowTranslation,
                          ),
                        ],
                      ),
                    ),
                    const Divider(height: 1),
                    Padding(
                      padding: const EdgeInsets.fromLTRB(15, 12, 15, 12),
                      child: Row(
                        children: [
                          Icon(app.playMode.icon, size: 19, color: AppColors.cyan),
                          const SizedBox(width: 10),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                const Text('当前播放模式', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                                const SizedBox(height: 2),
                                Text(
                                  '${app.playMode.label} · ${app.playMode.hint}',
                                  style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4),
                                ),
                              ],
                            ),
                          ),
                          const SizedBox(width: 8),
                          TagPill(app.playMode.label, color: AppColors.cyan),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('播放行为', subtitle: '断点恢复、随封面取色、音质、媒体键、睡眠定时、缩放与启动'),
              const _PlaybackBehaviorCard(),
              const SizedBox(height: 20),
              const SectionTitle('歌词显示', subtitle: '颜色、字号缩放、时间偏移、译文与桌面歌词'),
              const _LyricAppearanceCard(),
              const SizedBox(height: 20),
              const SectionTitle('外观与背景'),
              const _AppearanceCard(),
              const SizedBox(height: 20),
              const SectionTitle('音频输出', subtitle: '输出设备切换与当前状态（macOS CoreAudio）'),
              const _AudioOutputCard(),
              const SizedBox(height: 20),
              const SectionTitle('本地音乐', subtitle: '导入本机音频文件或整个文件夹，离线播放与外挂歌词'),
              const _LocalMusicCard(),
              const SizedBox(height: 20),
              const SectionTitle('均衡器 EQ', subtitle: '10 段参数均衡 · 实时作用于当前播放输出'),
              const _EqualizerCard(),
              const SizedBox(height: 20),
              const SectionTitle('账号登录', subtitle: '解锁 QQ音乐 / 酷狗 / 汽水音乐与网易云会员曲目取流'),
              GlassCard(
                solid: true,
                padding: EdgeInsets.zero,
                child: Column(
                  children: [
                    for (var i = 0; i < 4; i++) ...[
                      if (i > 0) const Divider(height: 1),
                      _AccountTile(source: const [
                        MusicSource.netease,
                        MusicSource.qq,
                        MusicSource.kugou,
                        MusicSource.qishui,
                      ][i]),
                    ],
                  ],
                ),
              ),
              const Padding(
                padding: EdgeInsets.fromLTRB(4, 8, 4, 0),
                child: Text(
                  'Cookie 仅保存在本机应用私有存储中，不会写入安装包或上传。网易云 / QQ 音乐 / 酷狗 / 汽水音乐四平台均支持扫码与粘贴 Cookie 登录。',
                  style: TextStyle(fontSize: 11.3, color: AppColors.muted, height: 1.45),
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('插件与扩展', subtitle: '官方内置 9 个插件（含 MuseViz / Overlay / Stats / Theme / Tools 与四平台音源），并支持导入第三方声明式插件'),
              GlassCard(
                solid: true,
                padding: EdgeInsets.zero,
                child: Column(
                  children: [
                    ListTile(
                      dense: true,
                      contentPadding: const EdgeInsets.symmetric(horizontal: 15, vertical: 4),
                      leading: Container(
                        width: 34,
                        height: 34,
                        decoration: BoxDecoration(
                          color: fade(app.accentColor, 0.16),
                          borderRadius: BorderRadius.circular(11),
                        ),
                        child: Icon(Icons.extension_rounded, size: 19, color: app.accentColor),
                      ),
                      title: const Text('插件中心', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                      subtitle: Text(
                        '已启用 ${app.enabledPluginCount} / ${app.plugins.length} 个 · 主题 / 可视化 / 歌词 / 工具 / 数据 / 平台 / 叠加',
                        style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                      ),
                      trailing: const Icon(Icons.chevron_right_rounded, size: 20, color: AppColors.muted),
                      onTap: () {
                        Navigator.of(context).push(MaterialPageRoute(
                          builder: (_) => const PluginCenterPage(),
                        ));
                      },
                    ),
                    if (app.statsPluginEnabled) ...[
                      const Divider(height: 1),
                      Padding(
                        padding: const EdgeInsets.fromLTRB(15, 12, 15, 13),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Row(
                              children: [
                                Icon(Icons.insights_rounded, size: 16, color: AppColors.cyan),
                                SizedBox(width: 6),
                                Text('聆听统计（插件）', style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w700)),
                                Spacer(),
                                Text('仅统计本机', style: TextStyle(fontSize: 10.5, color: AppColors.muted)),
                              ],
                            ),
                            const SizedBox(height: 9),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                _StatChip(label: '收藏', value: app.favorites.length),
                                _StatChip(label: '最近播放', value: app.recent.length),
                                _StatChip(label: '本地音乐', value: app.localSongs.length),
                                _StatChip(label: '搜索历史', value: app.searchHistory.length),
                                _StatChip(label: '当前队列', value: app.queue.length),
                                _StatChip(label: '歌词缓存', value: app.cachedLyricCount),
                              ],
                            ),
                          ],
                        ),
                      ),
                    ],
                    if (app.toolActions.isNotEmpty) ...[
                      const Divider(height: 1),
                      Padding(
                        padding: const EdgeInsets.fromLTRB(15, 12, 15, 13),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Row(
                              children: [
                                Icon(Icons.build_circle_rounded, size: 16, color: AppColors.violet),
                                SizedBox(width: 6),
                                Text('插件快捷工具', style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w700)),
                              ],
                            ),
                            const SizedBox(height: 9),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                for (final a in app.toolActions)
                                  GhostButton(
                                    label: a.label,
                                    icon: _actionIcon(a.icon),
                                    fontSize: 12,
                                    onTap: () => app.runPluginAction(a.id),
                                  ),
                              ],
                            ),
                          ],
                        ),
                      ),
                    ],
                  ],
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('数据管理', subtitle: '所有数据仅保存在当前设备，不上传云端'),
              GlassCard(
                solid: true,
                padding: EdgeInsets.zero,
                child: Column(
                  children: [
                    _DataTile(
                      icon: Icons.history_rounded,
                      title: '搜索历史',
                      subtitle: '${app.searchHistory.length} 条记录',
                      enabled: app.searchHistory.isNotEmpty,
                      onTap: () => _confirm(
                        context,
                        title: '清空搜索历史？',
                        body: '将移除本机保存的全部搜索历史关键词。',
                        onOk: app.clearSearchHistory,
                      ),
                    ),
                    const Divider(height: 1),
                    _DataTile(
                      icon: Icons.schedule_rounded,
                      title: '最近播放',
                      subtitle: '${app.recent.length} 条记录（最多保留 60 首）',
                      enabled: app.recent.isNotEmpty,
                      onTap: () => _confirm(
                        context,
                        title: '清空最近播放？',
                        body: '将移除本机保存的全部最近播放记录。',
                        onOk: app.clearRecent,
                      ),
                    ),
                    const Divider(height: 1),
                    _DataTile(
                      icon: Icons.favorite_rounded,
                      title: '我的收藏',
                      subtitle: '${app.favorites.length} 首歌曲',
                      enabled: app.favorites.isNotEmpty,
                      onTap: () => _confirm(
                        context,
                        title: '清空收藏？',
                        body: '将移除本机保存的全部收藏歌曲，操作无法撤销。',
                        onOk: app.clearFavorites,
                      ),
                    ),
                    const Divider(height: 1),
                    _DataTile(
                      icon: Icons.lyrics_rounded,
                      title: '歌词缓存',
                      subtitle: '${app.cachedLyricCount} 首 · 持久化文件缓存（零等待命中）',
                      enabled: app.cachedLyricCount > 0,
                      trailingText: '清理',
                      onTap: () => _confirm(
                        context,
                        title: '清理歌词缓存？',
                        body: '将删除本机持久保存的歌词缓存，下次播放时重新从网络获取。',
                        confirmLabel: '确认清理',
                        onOk: () => unawaited(app.clearLyricCache()),
                      ),
                    ),
                    const Divider(height: 1),
                    _DataTile(
                      icon: Icons.folder_rounded,
                      title: '应用数据目录',
                      subtitle: app.dataDir.isEmpty ? '正在初始化…' : app.dataDir,
                      enabled: app.dataDir.isNotEmpty,
                      trailingText: '打开',
                      onTap: () => app.openDataDir(),
                    ),
                    const Divider(height: 1),
                    _DataTile(
                      icon: Icons.restart_alt_rounded,
                      title: '恢复默认设置',
                      subtitle: '重置偏好、均衡器、播放模式与内置插件启停（保留账号、收藏与本地歌单）',
                      enabled: true,
                      trailingText: '重置',
                      onTap: () => _confirm(
                        context,
                        title: '恢复默认设置？',
                        body: '将恢复 Windows v1.0.7 默认偏好（音量 0.85、列表循环、自动音质、30fps 上限等），'
                            '并保留已登录账号、收藏、本地音乐与自建歌单。',
                        confirmLabel: '确认重置',
                        onOk: () => unawaited(app.resetPreferences()),
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('关于'),
              GlassCard(
                solid: true,
                padding: const EdgeInsets.all(15),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        const BrandMark(size: 44),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              const Text(
                                kAppProduct,
                                style: TextStyle(fontSize: 16, fontWeight: FontWeight.w800),
                              ),
                              const SizedBox(height: 2),
                              Text(
                                '版本 $kAppVersionLabel · 当前平台 $kPlatformLabel',
                                style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 13),
                    const Divider(height: 1),
                    const SizedBox(height: 11),
                    const _InfoRow(
                      label: '技术栈',
                      value: 'Flutter 3.24.5 · Dart 3.5.4 · just_audio · audio_service'),
                    const _InfoRow(label: '功能基线', value: 'Windows 版 MVPlayer v1.0.7（界面、播放、曲库、歌词、插件、EQ 与设置全量对齐）'),
                    const _InfoRow(label: '视觉引擎', value: '3D 舞台 / 莫比乌斯环 / 封面之境 / 群唱舞台'),
                    const _InfoRow(label: '音频输出', value: 'just_audio + macOS AVPlayer 10 段 MTAudioProcessingTap EQ'),
                    const _InfoRow(label: '本地存储', value: 'shared_preferences + 应用数据目录（歌词缓存 / 插件 / 设置，仅保存在本机）'),
                    _InfoRow(
                      label: '数据目录',
                      value: app.dataDir.isEmpty ? '正在初始化…' : app.dataDir,
                      last: true,
                    ),
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: [
                        GhostButton(
                          label: app.checkingUpdate ? '检查更新中…' : '检查更新',
                          icon: Icons.system_update_rounded,
                          fontSize: 12,
                          onTap: app.checkingUpdate
                              ? null
                              : () async {
                                  final r = await app.checkForUpdate();
                                  if (!context.mounted) return;
                                  await showDialog<void>(
                                    context: context,
                                    builder: (ctx) => AlertDialog(
                                      title: const Text('检查更新'),
                                      content: Text(r.message, style: const TextStyle(height: 1.5)),
                                      actions: [
                                        if (r.hasUpdate)
                                          TextButton(
                                            onPressed: () {
                                              Navigator.of(ctx).pop();
                                              unawaited(app.openReleasePage());
                                            },
                                            child: const Text('前往下载'),
                                          ),
                                        FilledButton(
                                          onPressed: () => Navigator.of(ctx).pop(),
                                          child: const Text('好的'),
                                        ),
                                      ],
                                    ),
                                  );
                                },
                        ),
                        GhostButton(
                          label: '更新日志与公告',
                          icon: Icons.campaign_rounded,
                          fontSize: 12,
                          onTap: () => Navigator.of(context).push(
                            MaterialPageRoute(builder: (_) => const ChangelogPage()),
                          ),
                        ),
                        GhostButton(
                          label: '重看新手引导',
                          icon: Icons.help_outline_rounded,
                          fontSize: 12,
                          onTap: () {
                            Navigator.of(context).popUntil((r) => r.isFirst);
                            unawaited(app.replayOnboarding());
                          },
                        ),
                        GhostButton(
                          label: '退出应用',
                          icon: Icons.power_settings_new_rounded,
                          fontSize: 12,
                          onTap: () => app.quitApp(),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    const Text(
                      'MVPlayer Native 跨端版与 Windows v1.0.7 功能对等：本地音乐/文件夹导入与扫描、歌曲/专辑/歌手/歌单、播放队列、'
                      '随机/循环、断点恢复、四平台扫码与 Cookie 登录、歌单同步与取流、QQ/酷狗自动换源网易云、逐行双语歌词与持久缓存预热、'
                      '10 段均衡器、插件中心（MuseViz/Overlay/Stats/Theme/Tools/平台音源）、3D 舞台/莫比乌斯环/封面之境/群唱舞台、'
                      '桌面歌词、睡眠定时、音质偏好、输出设备切换、更新日志与公告、检查更新。',
                      style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.55),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('macOS 功能对等清单', subtitle: '对照 Windows v1.0.7 逐项补齐'),
              const GlassCard(
                accent: AppColors.cyan,
                solid: true,
                padding: EdgeInsets.all(15),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    _RoadRow(done: true, text: '三源聚合搜索、跨源软去重合并与结果交错展示'),
                    _RoadRow(done: true, text: '460ms 平滑滚动歌词、译文跟随、点击歌词跳转'),
                    _RoadRow(done: true, text: '3 种可视化模式随节拍与封面主色调实时呼吸'),
                    _RoadRow(done: true, text: '顺序 / 单曲循环 / 随机 / 无限播放（自动扩池）'),
                    _RoadRow(done: true, text: '收藏、最近播放、搜索历史与设置本地持久化'),
                    _RoadRow(done: true, text: 'QQ / 酷狗不可播歌曲自动换源到网易云同名曲'),
                    _RoadRow(done: true, text: '歌词本地缓存与队列下一首后台预取'),
                    _RoadRow(done: true, text: '后台播放、锁屏 / 控制中心媒体控制与耳机线控'),
                    _RoadRow(done: true, text: '本地音频导入、离线播放与外挂 LRC 歌词'),
                    _RoadRow(done: true, text: '网易云扫码登录与会员曲目取流'),
                    _RoadRow(done: true, text: 'QQ音乐 / 酷狗 / 汽水音乐跨端搜索、登录与取流'),
                    _RoadRow(done: true, text: '0.5.0：四平台扫码登录全链路修复（QQ OAuth / 酷狗二维码 / 汽水会话 / 网易云 Cookie）'),
                    _RoadRow(done: true, text: '跨端插件中心（主题 / 可视化 / 歌词 / 工具 / 数据五大类）'),
                    _RoadRow(done: true, text: '全平台 10 段 EQ 均衡器与 22 个预设'),
                    _RoadRow(done: true, text: '我的歌单同步（网易云 / QQ 音乐 / 酷狗 / 汽水音乐）与歌单详情'),
                    _RoadRow(done: true, text: '专辑 / 歌手 / 本地自建歌单、右键菜单与播放队列管理'),
                    _RoadRow(done: true, text: '桌面歌词、睡眠定时、音质偏好、输出设备切换与启动动画'),
                    _RoadRow(done: true, text: '更新日志与公告、应用内检查更新、新手引导与完整设置项'),
                    _RoadRow(done: true, text: 'macOS 原生窗口 / 全屏 / CoreAudio 设备监听 / 休眠唤醒恢复', last: true),
                  ],
                ),
              ),
              const SizedBox(height: 22),
              const Center(
                child: Text(
                  'MVPlayer · 让每一帧音乐可见',
                  style: TextStyle(fontSize: 11.5, color: AppColors.muted, letterSpacing: 0.4),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Future<void> _confirm(
    BuildContext context, {
    required String title,
    required String body,
    required VoidCallback onOk,
    String confirmLabel = '确认清空',
  }) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(title),
        content: Text(body),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('取消', style: TextStyle(color: AppColors.muted)),
          ),
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(true),
            child: Text(
              confirmLabel,
              style: const TextStyle(color: AppColors.pink, fontWeight: FontWeight.w700),
            ),
          ),
        ],
      ),
    );
    if (ok == true) onOk();
  }
}

class _SettingSwitchRow extends StatelessWidget {
  final IconData icon;
  final Color color;
  final String title;
  final String subtitle;
  final bool value;
  final ValueChanged<bool> onChanged;
  final bool enabled;

  const _SettingSwitchRow({
    required this.icon,
    required this.color,
    required this.title,
    required this.subtitle,
    required this.value,
    required this.onChanged,
    this.enabled = true,
  });

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(15, 6, 8, 6),
      child: Row(
        children: [
          Icon(icon, size: 19, color: enabled ? color : fade(AppColors.muted, 0.5)),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: TextStyle(
                    fontSize: 14,
                    fontWeight: FontWeight.w700,
                    color: enabled ? AppColors.text : AppColors.muted,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  subtitle,
                  style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4),
                ),
              ],
            ),
          ),
          Switch(
            value: value,
            activeColor: color,
            onChanged: enabled ? onChanged : null,
          ),
        ],
      ),
    );
  }
}

class _SettingChoiceRow extends StatelessWidget {
  final String title;
  final String subtitle;
  final List<String> labels;
  final List<String> values;
  final String selected;
  final ValueChanged<String> onSelected;

  const _SettingChoiceRow({
    required this.title,
    required this.subtitle,
    required this.labels,
    required this.values,
    required this.selected,
    required this.onSelected,
  });

  @override
  Widget build(BuildContext context) {
    final accent = AppScope.of(context).accentColor;
    final chips = <Widget>[];
    for (var i = 0; i < values.length; i++) {
      final v = values[i];
      final on = v == selected;
      chips.add(Material(
        color: on ? fade(accent, 0.16) : fade(Colors.white, 0.04),
        borderRadius: BorderRadius.circular(10),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: () => onSelected(v),
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 7),
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(10),
              border: Border.all(color: on ? fade(accent, 0.55) : AppColors.line),
            ),
            child: Text(
              labels[i],
              style: TextStyle(
                fontSize: 12,
                fontWeight: on ? FontWeight.w700 : FontWeight.w500,
                color: on ? accent : AppColors.muted,
              ),
            ),
          ),
        ),
      ));
    }
    return Padding(
      padding: const EdgeInsets.fromLTRB(15, 12, 15, 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(title, style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
          const SizedBox(height: 3),
          Text(subtitle, style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4)),
          const SizedBox(height: 9),
          Wrap(spacing: 7, runSpacing: 7, children: chips),
        ],
      ),
    );
  }
}

class _SliderRow extends StatelessWidget {
  final String title;
  final String valueLabel;
  final double value;
  final double min;
  final double max;
  final int divisions;
  final ValueChanged<double> onChanged;

  const _SliderRow({
    required this.title,
    required this.valueLabel,
    required this.value,
    required this.min,
    required this.max,
    required this.divisions,
    required this.onChanged,
  });

  @override
  Widget build(BuildContext context) {
    final accent = AppScope.of(context).accentColor;
    return Padding(
      padding: const EdgeInsets.fromLTRB(15, 8, 15, 8),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(title, style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w700)),
              ),
              Text(valueLabel, style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: accent)),
            ],
          ),
          SliderTheme(
            data: SliderTheme.of(context).copyWith(
              trackHeight: 3,
              activeTrackColor: accent,
              inactiveTrackColor: fade(accent, 0.2),
              thumbColor: accent,
              overlayColor: fade(accent, 0.18),
            ),
            child: Slider(
              value: value.clamp(min, max).toDouble(),
              min: min,
              max: max,
              divisions: divisions,
              onChanged: onChanged,
            ),
          ),
        ],
      ),
    );
  }
}

class _PlaybackBehaviorCard extends StatelessWidget {
  const _PlaybackBehaviorCard();

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return GlassCard(
      solid: true,
      padding: EdgeInsets.zero,
      child: Column(
        children: [
          _SettingSwitchRow(
            icon: Icons.restore_rounded,
            color: AppColors.cyan,
            title: '启动时继续上次播放',
            subtitle: '恢复上次的歌曲、队列、进度与音量；关闭后每次启动为空白播放状态',
            value: app.resumeLast,
            onChanged: (v) => unawaited(app.setResumeLast(v)),
          ),
          const Divider(height: 1),
          _SettingSwitchRow(
            icon: Icons.palette_rounded,
            color: app.accentColor,
            title: '随封面自动取色',
            subtitle: '从当前歌曲封面提取主色调作为强调色；关闭后使用插件或默认琥珀色',
            value: app.autoTheme,
            onChanged: (v) => unawaited(app.setAutoTheme(v)),
          ),
          const Divider(height: 1),
          _SettingSwitchRow(
            icon: Icons.keyboard_alt_rounded,
            color: AppColors.violet,
            title: '接管全局媒体键',
            subtitle: 'macOS：响应 F7/F8/F9 与耳机上一首/播放暂停/下一首；空间键、方向键等快捷键始终可用',
            value: app.globalMediaKeys,
            onChanged: (v) => unawaited(app.setGlobalMediaKeys(v)),
          ),
          const Divider(height: 1),
          _SettingChoiceRow(
            title: '音质偏好',
            subtitle: '当前：${app.qualityLabel} · 影响四平台取流格式选择与换源顺序（无损需对应平台会员）',
            labels: const ['自动', '标准', '较高', '无损'],
            values: const ['auto', 'standard', 'higher', 'lossless'],
            selected: app.quality,
            onSelected: (v) => unawaited(app.setQuality(v)),
          ),
          const Divider(height: 1),
          Padding(
            padding: const EdgeInsets.fromLTRB(15, 12, 15, 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(Icons.bedtime_rounded, size: 19, color: AppColors.violet),
                    const SizedBox(width: 10),
                    const Expanded(
                      child: Text('睡眠定时', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                    ),
                    if (app.sleepFireAt != null)
                      TagPill('剩余 ${app.sleepRemainingLabel}', color: AppColors.green),
                  ],
                ),
                const SizedBox(height: 3),
                const Text(
                  '到点后自动暂停播放或退出应用；可随时关闭',
                  style: TextStyle(fontSize: 11.5, color: AppColors.muted),
                ),
                const SizedBox(height: 9),
                Wrap(
                  spacing: 7,
                  runSpacing: 7,
                  children: [
                    for (final m in const [0, 15, 30, 45, 60, 90])
                      _MiniChip(
                        label: m == 0 ? '关闭' : '$m 分钟',
                        selected: app.sleepMinutes == m && (m == 0 || app.sleepFireAt != null),
                        onTap: () => app.setSleepTimer(m),
                      ),
                  ],
                ),
                const SizedBox(height: 8),
                Row(
                  children: [
                    const Text('到点动作', style: TextStyle(fontSize: 12, color: AppColors.muted)),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Wrap(
                        spacing: 7,
                        runSpacing: 7,
                        children: [
                          _MiniChip(
                            label: '暂停播放',
                            selected: app.sleepAction == 0,
                            onTap: () => app.setSleepTimer(app.sleepFireAt == null ? 0 : app.sleepMinutes, action: 0),
                          ),
                          _MiniChip(
                            label: '退出应用',
                            selected: app.sleepAction == 1,
                            onTap: () => app.setSleepTimer(app.sleepFireAt == null ? 0 : app.sleepMinutes, action: 1),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const Divider(height: 1),
          _SliderRow(
            title: '界面字号缩放',
            valueLabel: '${(app.fontScale * 100).round()}%',
            value: app.fontScale,
            min: 0.85,
            max: 1.35,
            divisions: 10,
            onChanged: (v) => unawaited(app.setFontScale(v)),
          ),
          const Divider(height: 1),
          _SettingChoiceRow(
            title: '帧率上限',
            subtitle: '可视化渲染刷新上限；默认跟随显示器刷新率（macOS 由 CVDisplayLink 控制）',
            labels: const ['默认', '30 fps', '60 fps'],
            values: const ['0', '30', '60'],
            selected: '${app.fpsCap}',
            onSelected: (v) => unawaited(app.setFpsCap(int.parse(v))),
          ),
          const Divider(height: 1),
          _SettingChoiceRow(
            title: '启动动画',
            subtitle: '应用启动时的品牌入场动画，约 1.4 秒后淡出',
            labels: const ['3D 标志', '环形涟漪', '关闭'],
            values: const ['3d', 'ring', 'none'],
            selected: app.bootStyle,
            onSelected: (v) => unawaited(app.setBootStyle(v)),
          ),
        ],
      ),
    );
  }
}

class _MiniChip extends StatelessWidget {
  final String label;
  final bool selected;
  final VoidCallback onTap;

  const _MiniChip({required this.label, required this.selected, required this.onTap});

  @override
  Widget build(BuildContext context) {
    final accent = AppScope.of(context).accentColor;
    return Material(
      color: selected ? fade(accent, 0.18) : fade(Colors.white, 0.045),
      borderRadius: BorderRadius.circular(10),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(10),
            border: Border.all(color: selected ? fade(accent, 0.6) : fade(Colors.white, 0.08)),
          ),
          child: Text(
            label,
            style: TextStyle(
              fontSize: 11.5,
              fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
              color: selected ? accent : AppColors.text,
            ),
          ),
        ),
      ),
    );
  }
}

class _LyricAppearanceCard extends StatefulWidget {
  const _LyricAppearanceCard();

  @override
  State<_LyricAppearanceCard> createState() => _LyricAppearanceCardState();
}

class _LyricAppearanceCardState extends State<_LyricAppearanceCard> {
  late final TextEditingController _hexCtrl;

  @override
  void initState() {
    super.initState();
    _hexCtrl = TextEditingController(text: AppScope.read(context).lyricColorHex);
  }

  @override
  void dispose() {
    _hexCtrl.dispose();
    super.dispose();
  }

  Future<void> _applyHex() async {
    final app = AppScope.read(context);
    final ok = await app.setLyricColorHex(_hexCtrl.text.trim());
    if (ok && mounted) {
      _hexCtrl.text = app.lyricColorHex;
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final accent = app.accentColor;
    return GlassCard(
      solid: true,
      padding: EdgeInsets.zero,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(15, 13, 15, 5),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text('歌词高亮颜色', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                const SizedBox(height: 3),
                const Text(
                  '当前句与进度高亮使用的颜色；10 个预设，也可输入自定义 Hex',
                  style: TextStyle(fontSize: 11.5, color: AppColors.muted),
                ),
                const SizedBox(height: 10),
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    for (final c in kLyricColorPresets)
                      InkWell(
                        borderRadius: BorderRadius.circular(20),
                        onTap: () {
                          unawaited(app.setLyricColor(c));
                          _hexCtrl.text = normalizeHexColor(c);
                        },
                        child: Container(
                          width: 28,
                          height: 28,
                          decoration: BoxDecoration(
                            color: c,
                            shape: BoxShape.circle,
                            border: Border.all(
                              color: app.lyricColor.value == c.value
                                  ? accent
                                  : Colors.white24,
                              width: app.lyricColor.value == c.value ? 3 : 1,
                            ),
                          ),
                        ),
                      ),
                  ],
                ),
                const SizedBox(height: 10),
                Row(
                  children: [
                    Expanded(
                      child: TextField(
                        controller: _hexCtrl,
                        style: const TextStyle(fontSize: 12.5, fontFamily: 'monospace'),
                        decoration: const InputDecoration(
                          isDense: true,
                          labelText: '自定义颜色（#RRGGBB / #AARRGGBB）',
                          border: OutlineInputBorder(),
                        ),
                        onSubmitted: (_) => _applyHex(),
                      ),
                    ),
                    const SizedBox(width: 8),
                    GhostButton(
                      label: '应用',
                      icon: Icons.colorize_rounded,
                      fontSize: 12,
                      onTap: _applyHex,
                    ),
                  ],
                ),
              ],
            ),
          ),
          const Divider(height: 1),
          _SliderRow(
            title: '歌词字号缩放',
            valueLabel: '×${app.lyricFontScale.toStringAsFixed(2)}',
            value: app.lyricFontScale,
            min: 0.8,
            max: 1.5,
            divisions: 14,
            onChanged: (v) => unawaited(app.setLyricFontScale(v)),
          ),
          const Divider(height: 1),
          _SliderRow(
            title: '歌词时间偏移',
            valueLabel: '${app.lyricOffsetMs >= 0 ? '+' : ''}${app.lyricOffsetMs.round()} ms',
            value: app.lyricOffsetMs,
            min: -5000,
            max: 5000,
            divisions: 100,
            onChanged: (v) => unawaited(app.setLyricOffsetMs(v)),
          ),
          const Padding(
            padding: EdgeInsets.fromLTRB(15, 0, 15, 10),
            child: Text(
              '正数表示歌词延后出现、负数表示提前；用于补偿蓝牙耳机或音箱延迟',
              style: TextStyle(fontSize: 11, color: AppColors.muted),
            ),
          ),
          const Divider(height: 1),
          _SettingSwitchRow(
            icon: Icons.translate_rounded,
            color: AppColors.cyan,
            title: '显示歌词译文',
            subtitle: '逐行双语显示，可在播放页实时切换',
            value: app.showTranslation,
            onChanged: app.setShowTranslation,
          ),
          const Divider(height: 1),
          _SettingSwitchRow(
            icon: Icons.picture_in_picture_alt_rounded,
            color: AppColors.violet,
            title: '桌面歌词',
            subtitle: 'macOS：置顶悬浮无边框歌词窗（可拖动），显示当前句原文与译文；切换歌曲实时更新',
            value: app.desktopLyric,
            enabled: PlatformServices.instance.supportsDesktopLyric,
            onChanged: (v) => unawaited(app.setDesktopLyric(v)),
          ),
          if (!PlatformServices.instance.supportsDesktopLyric)
            const Padding(
              padding: EdgeInsets.fromLTRB(44, 0, 15, 8),
              child: Text(
                '当前平台不支持原生桌面歌词窗口（仅 macOS / Windows 原生端提供）。',
                style: TextStyle(fontSize: 11, color: AppColors.muted),
              ),
            ),
          Opacity(
            opacity: app.desktopLyric ? 1 : 0.5,
            child: _SliderRow(
              title: '桌面歌词字号',
              valueLabel: '${app.desktopLyricFont.round()} px',
              value: app.desktopLyricFont,
              min: 20,
              max: 48,
              divisions: 14,
              onChanged: (v) => unawaited(app.setDesktopLyricFont(v)),
            ),
          ),
        ],
      ),
    );
  }
}

class _AppearanceCard extends StatelessWidget {
  const _AppearanceCard();

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final hasBg = app.backgroundImagePath.isNotEmpty;
    return GlassCard(
      solid: true,
      padding: const EdgeInsets.all(15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(Icons.wallpaper_rounded, size: 19, color: AppColors.cyan),
              const SizedBox(width: 10),
              const Expanded(
                child: Text('播放器背景图', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
              ),
              if (hasBg) const TagPill('已设置', color: AppColors.green),
            ],
          ),
          const SizedBox(height: 3),
          Text(
            hasBg ? '当前背景：${app.backgroundImagePath}' : '默认为黑灰渐变背景，可选择本机图片作为播放页与首页背景（≤ 4 MB，自动复制到应用数据目录）',
            style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4),
          ),
          const SizedBox(height: 10),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              GradientButton(
                label: hasBg ? '更换背景图' : '选择背景图',
                icon: Icons.image_rounded,
                fontSize: 12,
                color: app.accentColor,
                padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 9),
                onTap: () async {
                  final ok = await app.pickBackgroundImage();
                  if (context.mounted) {
                    ScaffoldMessenger.of(context)
                      ..clearSnackBars()
                      ..showSnackBar(SnackBar(
                        content: Text(ok ? '已应用背景图' : '未选择背景图'),
                        behavior: SnackBarBehavior.floating,
                      ));
                  }
                },
              ),
              if (hasBg)
                GhostButton(
                  label: '清除背景图',
                  icon: Icons.hide_image_rounded,
                  fontSize: 12,
                  onTap: () => unawaited(app.clearBackgroundImage()),
                ),
            ],
          ),
        ],
      ),
    );
  }
}

class _AudioOutputCard extends StatelessWidget {
  const _AudioOutputCard();

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final devices = app.audioDevices;
    final ids = devices.map((d) => d.id).toList();
    final selected = ids.contains(app.audioDeviceId)
        ? app.audioDeviceId
        : (ids.isEmpty ? null : ids.first);
    return GlassCard(
      solid: true,
      padding: const EdgeInsets.all(15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(Icons.speaker_rounded, size: 19, color: AppColors.green),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('输出设备', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                    const SizedBox(height: 2),
                    Text(
                      app.currentAudioDeviceName.isEmpty
                          ? '当前：系统默认输出'
                          : '当前：${app.currentAudioDeviceName}',
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                    ),
                  ],
                ),
              ),
              GhostButton(
                label: '刷新设备',
                icon: Icons.refresh_rounded,
                fontSize: 12,
                onTap: () => unawaited(app.refreshAudioDevices()),
              ),
            ],
          ),
          const SizedBox(height: 10),
          if (devices.isEmpty)
            Text(
              PlatformServices.instance.isSupported
                  ? '未检测到音频输出设备（点击「刷新设备」重试；插拔耳机/蓝牙后会自动刷新）。'
                  : '当前平台不支持枚举系统音频输出设备；播放仍使用系统默认输出。',
              style: const TextStyle(fontSize: 12, color: AppColors.muted, height: 1.45),
            )
          else
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12),
              decoration: BoxDecoration(
                color: fade(Colors.white, 0.04),
                borderRadius: BorderRadius.circular(12),
                border: Border.all(color: AppColors.line),
              ),
              child: DropdownButtonHideUnderline(
                child: DropdownButton<String>(
                  isExpanded: true,
                  dropdownColor: AppColors.card2,
                  value: selected,
                  icon: const Icon(Icons.expand_more_rounded),
                  style: const TextStyle(fontSize: 13, color: AppColors.text),
                  items: [
                    for (final d in devices)
                      DropdownMenuItem<String>(
                        value: d.id,
                        child: Row(
                          children: [
                            Icon(
                              d.name.toLowerCase().contains('airpods') ||
                                      d.name.toLowerCase().contains('bluetooth') ||
                                      d.name.toLowerCase().contains('蓝牙')
                                  ? Icons.bluetooth_audio_rounded
                                  : Icons.speaker_rounded,
                              size: 17,
                              color: AppColors.muted,
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              child: Text(
                                '${d.name}${d.isDefault ? '（系统默认）' : ''}',
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(fontSize: 13, color: AppColors.text),
                              ),
                            ),
                          ],
                        ),
                      ),
                  ],
                  onChanged: (v) {
                    if (v != null && v != app.audioDeviceId) {
                      unawaited(app.selectAudioDevice(v));
                    }
                  },
                ),
              ),
            ),
          const SizedBox(height: 8),
          const Text(
            '切换设备或蓝牙/耳机连接断开时，播放器会自动暂停并续播当前进度，避免卡顿或断播（watchdog 看门狗检测停滞）。',
            style: TextStyle(fontSize: 11, color: AppColors.muted, height: 1.45),
          ),
        ],
      ),
    );
  }
}

class _LocalMusicCard extends StatelessWidget {
  const _LocalMusicCard();

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final busy = app.importingLocal || app.importingLocalFolder;
    return GlassCard(
      solid: true,
      padding: const EdgeInsets.all(15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(Icons.library_music_rounded, size: 19, color: AppColors.gold),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '已导入 ${app.localSongs.length} 首本地音乐',
                      style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 2),
                    const Text(
                      '支持 MP3 / FLAC / WAV / M4A / AAC / OGG / OPUS；读取 ID3/FLAC 标签与同名 .lrc 歌词，文件夹会递归扫描子目录',
                      style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4),
                    ),
                  ],
                ),
              ),
            ],
          ),
          const SizedBox(height: 11),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              GradientButton(
                label: app.importingLocal ? '导入中…' : '导入音频文件',
                icon: Icons.audio_file_rounded,
                fontSize: 12,
                color: app.accentColor,
                padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 9),
                onTap: busy
                    ? null
                    : () async {
                        final n = await app.importLocalAudio();
                        if (context.mounted && n > 0) {
                          ScaffoldMessenger.of(context)
                            ..clearSnackBars()
                            ..showSnackBar(SnackBar(
                              content: Text('已导入 $n 首本地音乐'),
                              behavior: SnackBarBehavior.floating,
                            ));
                        }
                      },
              ),
              GhostButton(
                label: app.importingLocalFolder ? '扫描中…' : '导入文件夹',
                icon: Icons.folder_copy_rounded,
                fontSize: 12,
                onTap: busy
                    ? null
                    : () async {
                        final n = await app.importLocalFolder();
                        if (context.mounted && n > 0) {
                          ScaffoldMessenger.of(context)
                            ..clearSnackBars()
                            ..showSnackBar(SnackBar(
                              content: Text('已从文件夹扫描 $n 首本地音乐'),
                              behavior: SnackBarBehavior.floating,
                            ));
                        }
                      },
              ),
              if (app.localSongs.isNotEmpty)
                GhostButton(
                  label: '清空本地列表',
                  icon: Icons.playlist_remove_rounded,
                  fontSize: 12,
                  color: AppColors.pink,
                  onTap: () async {
                    final ok = await showDialog<bool>(
                      context: context,
                      builder: (ctx) => AlertDialog(
                        title: const Text('清空本地音乐列表？'),
                        content: const Text('仅移除列表记录与自建歌单中的引用，不会删除磁盘上的原始音频文件。'),
                        actions: [
                          TextButton(
                            onPressed: () => Navigator.of(ctx).pop(false),
                            child: const Text('取消', style: TextStyle(color: AppColors.muted)),
                          ),
                          TextButton(
                            onPressed: () => Navigator.of(ctx).pop(true),
                            child: const Text('确认清空', style: TextStyle(color: AppColors.pink, fontWeight: FontWeight.w700)),
                          ),
                        ],
                      ),
                    );
                    if (ok == true) await app.clearLocalSongs();
                  },
                ),
            ],
          ),
        ],
      ),
    );
  }
}

class _EqualizerCard extends StatelessWidget {
  const _EqualizerCard();

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final accent = app.accentColor;
    final enabled = app.eqEnabled;
    final statusColor = !enabled
        ? AppColors.muted
        : (app.eqNativeSupported ? AppColors.green : AppColors.amber);
    return GlassCard(
      solid: true,
      accent: enabled ? accent : null,
      padding: const EdgeInsets.fromLTRB(14, 13, 14, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                width: 36,
                height: 36,
                decoration: BoxDecoration(
                  color: fade(enabled ? accent : AppColors.muted, 0.14),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Icon(
                  Icons.equalizer_rounded,
                  size: 20,
                  color: enabled ? accent : AppColors.muted,
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('10 段均衡器', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
                    const SizedBox(height: 2),
                    Row(
                      children: [
                        Container(
                          width: 6,
                          height: 6,
                          decoration: BoxDecoration(color: statusColor, shape: BoxShape.circle),
                        ),
                        const SizedBox(width: 5),
                        Expanded(
                          child: Text(
                            app.eqStatus,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(fontSize: 11, color: statusColor),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              Switch.adaptive(
                value: enabled,
                activeColor: accent,
                onChanged: app.setEqEnabled,
              ),
            ],
          ),
          const SizedBox(height: 10),
          Opacity(
            opacity: enabled ? 1 : 0.48,
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: [
                for (var i = 0; i < kEqFrequencies.length; i++)
                  Expanded(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Text(
                          app.eqBands[i] == 0
                              ? '0'
                              : '${app.eqBands[i] > 0 ? '+' : ''}${app.eqBands[i].toStringAsFixed(0)}',
                          style: TextStyle(
                            fontSize: 9.5,
                            fontWeight: FontWeight.w700,
                            color: enabled && app.eqBands[i] != 0 ? accent : AppColors.muted,
                          ),
                        ),
                        const SizedBox(height: 2),
                        SizedBox(
                          height: 112,
                          child: RotatedBox(
                            quarterTurns: 3,
                            child: SliderTheme(
                              data: SliderTheme.of(context).copyWith(
                                trackHeight: 3,
                                thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 6),
                                overlayShape: const RoundSliderOverlayShape(overlayRadius: 10),
                                activeTrackColor: accent,
                                inactiveTrackColor: fade(enabled ? accent : AppColors.muted, 0.22),
                                thumbColor: enabled ? accent : AppColors.muted,
                                disabledActiveTrackColor: fade(accent, 0.4),
                                disabledInactiveTrackColor: fade(AppColors.muted, 0.25),
                                disabledThumbColor: fade(AppColors.muted, 0.8),
                              ),
                              child: Slider(
                                value: app.eqBands[i],
                                min: kEqMinGain,
                                max: kEqMaxGain,
                                divisions: 24,
                                onChanged: enabled ? (v) => app.setEqBand(i, v) : null,
                              ),
                            ),
                          ),
                        ),
                        const SizedBox(height: 1),
                        Text(
                          kEqBandLabels[i],
                          style: const TextStyle(fontSize: 9.5, color: AppColors.muted, fontWeight: FontWeight.w600),
                        ),
                      ],
                    ),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              for (final preset in kEqPresets)
                _EqPresetChip(
                  label: preset.label,
                  selected: app.eqPreset == preset.key,
                  accent: accent,
                  onTap: () => app.setEqPreset(preset.key),
                ),
              if (app.eqPreset == 'custom')
                TagPill('自定义', color: enabled ? accent : AppColors.muted),
              TextButton(
                style: TextButton.styleFrom(
                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                onPressed: app.resetEq,
                child: const Text('全部归零', style: TextStyle(fontSize: 11.5, color: AppColors.muted)),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Text(
            enabled
                ? '预衰减 ${eqPreampGain(app.eqBands).toStringAsFixed(1)} dB（按最大提升量的 30% 自动衰减，避免削波）。'
                    'Android 使用系统 DynamicsProcessing / 均衡器，Apple 端使用 AVPlayer MTAudioProcessingTap 10 段双二阶峰值滤波。'
                : '开启后可选择预设或拖动 10 段滑块（±12 dB），设置会保存在本机并实时作用于播放输出。',
            style: const TextStyle(fontSize: 10.8, color: AppColors.muted, height: 1.45),
          ),
        ],
      ),
    );
  }
}

class _EqPresetChip extends StatelessWidget {
  final String label;
  final bool selected;
  final Color accent;
  final VoidCallback onTap;

  const _EqPresetChip({
    required this.label,
    required this.selected,
    required this.accent,
    required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return Material(
      color: selected ? fade(accent, 0.18) : fade(Colors.white, 0.045),
      borderRadius: BorderRadius.circular(10),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(10),
            border: Border.all(color: selected ? fade(accent, 0.6) : fade(Colors.white, 0.08)),
          ),
          child: Text(
            label,
            style: TextStyle(
              fontSize: 11.5,
              fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
              color: selected ? accent : AppColors.text,
            ),
          ),
        ),
      ),
    );
  }
}

IconData _actionIcon(String name) {
  switch (name) {
    case 'delete':
      return Icons.delete_sweep_rounded;
    case 'translate':
      return Icons.translate_rounded;
    case 'play':
      return Icons.play_circle_rounded;
    case 'history':
      return Icons.history_toggle_off_rounded;
    case 'schedule':
      return Icons.schedule_rounded;
    case 'mute':
      return Icons.volume_off_rounded;
    case 'copy':
      return Icons.copy_rounded;
    case 'folder':
      return Icons.folder_open_rounded;
    case 'volume_up':
      return Icons.volume_up_rounded;
    case 'volume_down':
      return Icons.volume_down_rounded;
    default:
      return Icons.bolt_rounded;
  }
}

class _StatChip extends StatelessWidget {
  final String label;
  final int value;
  const _StatChip({required this.label, required this.value});

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 7),
      decoration: BoxDecoration(
        color: fade(Colors.white, 0.045),
        borderRadius: BorderRadius.circular(11),
        border: Border.all(color: fade(Colors.white, 0.08)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            '$value',
            style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w800),
          ),
          const SizedBox(width: 5),
          Text(label, style: const TextStyle(fontSize: 11, color: AppColors.muted)),
        ],
      ),
    );
  }
}

class _AccountTile extends StatelessWidget {
  final MusicSource source;
  const _AccountTile({required this.source});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final acc = app.accountOf(source);
    return ListTile(
      dense: true,
      contentPadding: const EdgeInsets.symmetric(horizontal: 15, vertical: 3),
      leading: CircleAvatar(
        radius: 17,
        backgroundColor: fade(source.color, 0.18),
        child: Text(
          source.shortLabel.substring(0, 1),
          style: TextStyle(fontSize: 13, fontWeight: FontWeight.w900, color: source.color),
        ),
      ),
      title: Row(
        children: [
          Text(source.label, style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
          const SizedBox(width: 7),
          if (acc != null)
            const TagPill('已登录', color: AppColors.green)
          else
            const TagPill('扫码 / Cookie', color: AppColors.muted),
        ],
      ),
      subtitle: Text(
        acc == null
            ? '未登录 · 支持扫码与 Cookie 登录'
            : '${acc.displayName}${acc.uid.isEmpty ? '' : ' · ${acc.uid}'}',
        maxLines: 1,
        overflow: TextOverflow.ellipsis,
        style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
      ),
      trailing: Icon(
        acc == null ? Icons.chevron_right_rounded : Icons.verified_rounded,
        size: 20,
        color: acc == null ? AppColors.muted : AppColors.green,
      ),
      onTap: () {
        Navigator.of(context).push(MaterialPageRoute(
          builder: (_) => AccountLoginPage(source: source),
        ));
      },
    );
  }
}

class _DataTile extends StatelessWidget {
  final IconData icon;
  final String title;
  final String subtitle;
  final bool enabled;
  final VoidCallback onTap;
  final String trailingText;

  const _DataTile({
    required this.icon,
    required this.title,
    required this.subtitle,
    required this.enabled,
    required this.onTap,
    this.trailingText = '清空',
  });

  @override
  Widget build(BuildContext context) {
    return ListTile(
      dense: true,
      contentPadding: const EdgeInsets.symmetric(horizontal: 15, vertical: 2),
      leading: Icon(icon, size: 20, color: enabled ? AppColors.cyan : fade(AppColors.muted, 0.5)),
      title: Text(
        title,
        style: TextStyle(
          fontSize: 14,
          fontWeight: FontWeight.w700,
          color: enabled ? AppColors.text : AppColors.muted,
        ),
      ),
      subtitle: Text(
        subtitle,
        style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
      ),
      trailing: Text(
        trailingText,
        style: TextStyle(
          fontSize: 12.5,
          fontWeight: FontWeight.w700,
          color: enabled
              ? (trailingText == '打开' ? AppColors.cyan : AppColors.pink)
              : fade(AppColors.muted, 0.4),
        ),
      ),
      onTap: enabled ? onTap : null,
    );
  }
}

class _InfoRow extends StatelessWidget {
  final String label;
  final String value;
  final bool last;

  const _InfoRow({required this.label, required this.value, this.last = false});

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: EdgeInsets.only(bottom: last ? 0 : 8),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 68,
            child: Text(
              label,
              style: const TextStyle(fontSize: 12, color: AppColors.muted),
            ),
          ),
          Expanded(
            child: Text(
              value,
              style: const TextStyle(fontSize: 12.2, fontWeight: FontWeight.w600, height: 1.4),
            ),
          ),
        ],
      ),
    );
  }
}

class _RoadRow extends StatelessWidget {
  final bool done;
  final String text;
  final bool last;

  const _RoadRow({required this.done, required this.text, this.last = false});

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: EdgeInsets.only(bottom: last ? 0 : 8),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.only(top: 1),
            child: Icon(
              done ? Icons.check_circle_rounded : Icons.radio_button_unchecked_rounded,
              size: 15,
              color: done ? AppColors.green : AppColors.amber,
            ),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              text,
              style: TextStyle(
                fontSize: 12.2,
                color: done ? AppColors.text : AppColors.muted,
                height: 1.45,
              ),
            ),
          ),
        ],
      ),
    );
  }
}