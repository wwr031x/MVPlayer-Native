import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/platform_info.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 设置页：可视化模式、歌词译文、本地数据管理与关于 / 跨端路线图。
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
              const Row(
                children: [
                  BrandMark(size: 32),
                  SizedBox(width: 9),
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('设置', style: TextStyle(fontSize: 20, fontWeight: FontWeight.w900)),
                      Text('播放、可视化与本地数据', style: TextStyle(fontSize: 10.5, color: AppColors.muted)),
                    ],
                  ),
                ],
              ),
              const SizedBox(height: 18),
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
                            children: VisualMode.values.map((m) {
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
                                'MVPlayer 跨端版',
                                style: TextStyle(fontSize: 16, fontWeight: FontWeight.w800),
                              ),
                              const SizedBox(height: 2),
                              Text(
                                '版本 0.2.0（build 2） · 当前平台 $kPlatformLabel',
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
                    const _InfoRow(label: '代码基线', value: '与 Windows 版 MVPlayer v1.0.6 同源设计语言'),
                    const _InfoRow(label: '视觉引擎', value: '3D 舞台 / 莫比乌斯环 / 封面之境'),
                    const _InfoRow(label: '本地存储', value: 'shared_preferences（收藏 / 本地音乐 / 缓存）', last: true),
                    const SizedBox(height: 10),
                    const Text(
                      '这是 Android / iOS / macOS 三端同源版：核心的聚合搜索、歌词平滑滚动、可视化、队列、本地音乐导入与后台播放已经可用。'
                      '由于尚未接入各平台账号登录，QQ音乐与酷狗点播时会自动匹配网易云同名曲播放；汽水音乐跨端签名仍在适配中。',
                      style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.55),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 20),
              const SectionTitle('跨端路线图'),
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
                    _RoadRow(done: false, text: '网易云扫码登录与会员曲目取流'),
                    _RoadRow(done: false, text: 'QQ音乐 / 酷狗 / 汽水音乐跨端登录与取流'),
                    _RoadRow(done: false, text: '官方插件系统（对齐 Windows 版插件协议）'),
                    _RoadRow(done: false, text: 'Windows 端歌单同步', last: true),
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
            child: const Text(
              '确认清空',
              style: TextStyle(color: AppColors.pink, fontWeight: FontWeight.w700),
            ),
          ),
        ],
      ),
    );
    if (ok == true) onOk();
  }
}

class _DataTile extends StatelessWidget {
  final IconData icon;
  final String title;
  final String subtitle;
  final bool enabled;
  final VoidCallback onTap;

  const _DataTile({
    required this.icon,
    required this.title,
    required this.subtitle,
    required this.enabled,
    required this.onTap,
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
        '清空',
        style: TextStyle(
          fontSize: 12.5,
          fontWeight: FontWeight.w700,
          color: enabled ? AppColors.pink : fade(AppColors.muted, 0.4),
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