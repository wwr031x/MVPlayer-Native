import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/platform_info.dart';
import '../core/platforms.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'now_playing_page.dart';

/// 发现页：品牌头部、主视觉卡片、快速搜索、内置演示音轨、最近播放与跨端能力说明。
class DiscoverPage extends StatelessWidget {
  final ValueChanged<int> onOpenTab;

  const DiscoverPage({super.key, required this.onOpenTab});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(16, 14, 16, 26),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 1040),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              _header(context, app),
              const SizedBox(height: 14),
              _heroCard(context, app),
              const SizedBox(height: 24),
              const SectionTitle('快速搜索', subtitle: '点一下，三源并行聚合搜索'),
              _quickSearch(app),
              const SizedBox(height: 24),
              const SectionTitle('内置演示音轨', subtitle: '免登录 · 原创合成 · 离线可播 · 32 秒'),
              _demoCard(context, app),
              if (app.recent.isNotEmpty) ...[
                const SizedBox(height: 24),
                SectionTitle(
                  '最近播放',
                  subtitle: '共 ${app.recent.length} 首记录',
                  trailing: TextButton(
                    onPressed: () => onOpenTab(2),
                    style: TextButton.styleFrom(foregroundColor: AppColors.cyan),
                    child: const Text('查看全部'),
                  ),
                ),
                ...app.recent.take(3).toList().asMap().entries.map((entry) {
                  return SongTile(
                    song: entry.value,
                    onTap: () {
                      app.playFromList(app.recent, entry.key);
                      openNowPlayingPage(context);
                    },
                  );
                }),
              ],
              const SizedBox(height: 24),
              const SectionTitle('跨端能力', subtitle: '与 Windows 版 v1.0.6 同源设计语言'),
              _featureGrid(context),
              const SizedBox(height: 24),
              _platformCard(app),
            ],
          ),
        ),
      ),
    );
  }

  Widget _header(BuildContext context, AppState app) {
    return Row(
      children: [
        const BrandMark(size: 40),
        const SizedBox(width: 11),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              FittedBox(
                fit: BoxFit.scaleDown,
                alignment: Alignment.centerLeft,
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Text(
                      'MVPlayer',
                      maxLines: 1,
                      style: TextStyle(
                        fontSize: 21,
                        fontWeight: FontWeight.w900,
                        letterSpacing: 0.3,
                      ),
                    ),
                    const SizedBox(width: 7),
                    Container(
                      padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
                      decoration: BoxDecoration(
                        color: fade(AppColors.cyan, 0.14),
                        borderRadius: BorderRadius.circular(7),
                        border: Border.all(color: fade(AppColors.cyan, 0.36), width: 0.7),
                      ),
                      child: const Text(
                        'v0.2.0 预览版',
                        maxLines: 1,
                        style: TextStyle(
                          fontSize: 9.5,
                          fontWeight: FontWeight.w700,
                          color: AppColors.cyan,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 2),
              const Text(
                '跨端音乐播放器 · Android / iOS / macOS',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: TextStyle(fontSize: 11.5, color: AppColors.muted),
              ),
            ],
          ),
        ),
        IconButton(
          tooltip: '设置',
          onPressed: () => onOpenTab(3),
          icon: const Icon(Icons.tune_rounded, color: AppColors.muted),
        ),
      ],
    );
  }

  Widget _heroCard(BuildContext context, AppState app) {
    return Container(
      decoration: BoxDecoration(
        gradient: kBrandGradient,
        borderRadius: BorderRadius.circular(26),
        boxShadow: [
          BoxShadow(
            color: fade(AppColors.violet, 0.24),
            blurRadius: 34,
            offset: const Offset(0, 14),
          ),
        ],
      ),
      padding: const EdgeInsets.all(1.3),
      child: Container(
        decoration: BoxDecoration(
          color: const Color(0xFF0A1026),
          borderRadius: BorderRadius.circular(24.7),
        ),
        clipBehavior: Clip.antiAlias,
        child: Stack(
          children: [
            Positioned(
              right: -60,
              top: -70,
              child: IgnorePointer(
                child: Container(
                  width: 220,
                  height: 220,
                  decoration: BoxDecoration(
                    shape: BoxShape.circle,
                    gradient: RadialGradient(
                      colors: [fade(AppColors.cyan, 0.24), fade(AppColors.cyan, 0.0)],
                    ),
                  ),
                ),
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 20, 20, 18),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      TagPill('跨端预览版', color: AppColors.cyan),
                      TagPill('Flutter 同源', color: AppColors.violet),
                      TagPill('三端开发中', color: AppColors.green),
                    ],
                  ),
                  const SizedBox(height: 14),
                  const Text(
                    '把音乐可视化\n装进口袋',
                    style: TextStyle(
                      fontSize: 27,
                      height: 1.22,
                      fontWeight: FontWeight.w900,
                      letterSpacing: 0.4,
                    ),
                  ),
                  const SizedBox(height: 9),
                  const Text(
                    '聚合网易云 / QQ音乐 / 酷狗搜索，平滑滚动歌词、封面主色调驱动的可视化舞台、可拖拽队列与无限连播。',
                    style: TextStyle(
                      fontSize: 13,
                      color: AppColors.muted,
                      height: 1.55,
                    ),
                  ),
                  const SizedBox(height: 17),
                  Wrap(
                    spacing: 10,
                    runSpacing: 10,
                    children: [
                      GradientButton(
                        label: '播放演示音轨',
                        icon: Icons.play_arrow_rounded,
                        onTap: () async {
                          await app.playSingle(DemoPlatform.demoSong);
                          if (context.mounted) openNowPlayingPage(context);
                        },
                      ),
                      GhostButton(
                        label: '搜索歌曲',
                        icon: Icons.search_rounded,
                        onTap: () => onOpenTab(1),
                      ),
                    ],
                  ),
                  const SizedBox(height: 14),
                  Row(
                    children: [
                      const Icon(Icons.verified_rounded, size: 14, color: AppColors.green),
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          '免登录即可试听内置演示音轨与网易云部分免费曲目',
                          style: TextStyle(
                            fontSize: 11.5,
                            color: fade(AppColors.text, 0.72),
                          ),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _quickSearch(AppState app) {
    const keywords = ['起风了', '晴天', '孤勇者', 'Faded', 'phonk', '夜曲'];
    return Wrap(
      spacing: 8,
      runSpacing: 8,
      children: keywords.map((k) {
        return Material(
          color: fade(Colors.white, 0.045),
          borderRadius: BorderRadius.circular(12),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            onTap: () {
              app.search(k);
              onOpenTab(1);
            },
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 13, vertical: 9),
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(12),
                border: Border.all(color: AppColors.line),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  const Icon(Icons.north_west_rounded, size: 12, color: AppColors.muted),
                  const SizedBox(width: 5),
                  Text(
                    k,
                    style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                  ),
                ],
              ),
            ),
          ),
        );
      }).toList(),
    );
  }

  Widget _demoCard(BuildContext context, AppState app) {
    const demo = DemoPlatform.demoSong;
    final isCurrent = app.current?.key == demo.key;
    final isPlaying = isCurrent && app.playing;
    return GlassCard(
      accent: AppColors.violet,
      solid: true,
      padding: const EdgeInsets.all(13),
      onTap: () async {
        if (isCurrent) {
          await app.togglePlay();
          if (context.mounted) openNowPlayingPage(context);
        } else {
          await app.playSingle(demo);
          if (context.mounted) openNowPlayingPage(context);
        }
      },
      child: Row(
        children: [
          const CoverArt(song: demo, size: 58, radius: 16),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  demo.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 14.5,
                    fontWeight: FontWeight.w800,
                    color: isCurrent ? app.accentColor : AppColors.text,
                  ),
                ),
                const SizedBox(height: 3),
                Text(
                  '${demo.artist} · ${demo.album}',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 11.8, color: AppColors.muted),
                ),
                const SizedBox(height: 7),
                const Wrap(
                  spacing: 5,
                  runSpacing: 4,
                  children: [
                    TagPill('32 秒', color: AppColors.cyan),
                    TagPill('120 BPM', color: AppColors.violet),
                    TagPill('原创合成', color: AppColors.green),
                    TagPill('中英歌词', color: AppColors.amber),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Container(
            width: 44,
            height: 44,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              gradient: kBrandGradient,
              boxShadow: [
                BoxShadow(
                  color: fade(AppColors.violet, 0.35),
                  blurRadius: 16,
                  offset: const Offset(0, 6),
                ),
              ],
            ),
            child: Icon(
              isPlaying ? Icons.pause_rounded : Icons.play_arrow_rounded,
              color: const Color(0xFF06101F),
              size: 26,
            ),
          ),
        ],
      ),
    );
  }

  Widget _featureGrid(BuildContext context) {
    const features = [
      (
        Icons.travel_explore_rounded,
        AppColors.cyan,
        '三源聚合搜索',
        '网易云、QQ音乐、酷狗并行检索，同名曲跨源软去重合并，优先保留可免登录播放的网易云音源。',
      ),
      (
        Icons.auto_awesome_rounded,
        AppColors.violet,
        '歌词与 3 种可视化',
        '3D 舞台、莫比乌斯环、封面之境随节拍与封面主色调实时呼吸；歌词 460ms 平滑滚动居中。',
      ),
      (
        Icons.queue_music_rounded,
        AppColors.pink,
        '队列与四种播放模式',
        '顺序 / 单曲循环 / 随机 / 无限播放；队列可拖拽排序，无限模式播完自动按当前歌手补充相似曲目。',
      ),
      (
        Icons.swap_horiz_rounded,
        AppColors.green,
        '失败自动换源',
        'QQ音乐、酷狗需登录取流的歌曲，点播时自动到网易云匹配同名曲切换播放，减少点空。',
      ),
    ];
    return LayoutBuilder(
      builder: (context, constraints) {
        final w = constraints.maxWidth;
        final columns = w >= 760 ? 3 : (w >= 520 ? 2 : 1);
        final itemW = (w - (columns - 1) * 10) / columns;
        return Wrap(
          spacing: 10,
          runSpacing: 10,
          children: features.map((f) {
            return SizedBox(
              width: itemW,
              child: GlassCard(
                solid: true,
                padding: const EdgeInsets.all(14),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Container(
                      width: 34,
                      height: 34,
                      decoration: BoxDecoration(
                        color: fade(f.$2, 0.14),
                        borderRadius: BorderRadius.circular(11),
                        border: Border.all(color: fade(f.$2, 0.32), width: 0.8),
                      ),
                      child: Icon(f.$1, size: 18, color: f.$2),
                    ),
                    const SizedBox(height: 10),
                    Text(
                      f.$3,
                      style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w800),
                    ),
                    const SizedBox(height: 5),
                    Text(
                      f.$4,
                      style: const TextStyle(
                        fontSize: 12,
                        color: AppColors.muted,
                        height: 1.55,
                      ),
                    ),
                  ],
                ),
              ),
            );
          }).toList(),
        );
      },
    );
  }

  Widget _platformCard(AppState app) {
    return GlassCard(
      solid: true,
      padding: const EdgeInsets.all(15),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const BrandMark(size: 34),
              const SizedBox(width: 11),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '当前平台：$kPlatformLabel',
                      style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w800),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      '$kTargetBadge · Flutter 3.24.5 · 同一套代码覆盖 Android / iOS / macOS',
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                    ),
                  ],
                ),
              ),
              const TagPill('在线', color: AppColors.green),
            ],
          ),
          const SizedBox(height: 13),
          const Divider(height: 1),
          const SizedBox(height: 12),
          const Text(
            '跨端路线图',
            style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w800, color: AppColors.cyan),
          ),
          const SizedBox(height: 8),
          _roadRow(Icons.check_circle_rounded, AppColors.green, '已完成：聚合搜索、歌词、3 种可视化、队列、收藏与最近播放、本地持久化'),
          const SizedBox(height: 6),
          _roadRow(Icons.pending_rounded, AppColors.amber, '下一阶段：网易云扫码登录、QQ/酷狗/汽水取流登录、插件系统、后台播放与系统媒体控制'),
          const SizedBox(height: 6),
          _roadRow(Icons.info_outline_rounded, AppColors.muted, '预览版：QQ/酷狗点播会自动换源到网易云同名曲；汽水音乐跨端签名适配中'),
        ],
      ),
    );
  }

  Widget _roadRow(IconData icon, Color color, String text) {
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Padding(
          padding: const EdgeInsets.only(top: 1.5),
          child: Icon(icon, size: 14, color: color),
        ),
        const SizedBox(width: 7),
        Expanded(
          child: Text(
            text,
            style: const TextStyle(fontSize: 11.8, color: AppColors.muted, height: 1.5),
          ),
        ),
      ],
    );
  }
}