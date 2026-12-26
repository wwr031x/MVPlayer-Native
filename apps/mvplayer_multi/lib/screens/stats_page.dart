import 'package:flutter/material.dart';

import '../core/app_info.dart';
import '../core/app_state.dart';
import '../core/equalizer.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'changelog_page.dart';

/// 官方统计插件等价页：三张统计卡 + 当前运行状态 + 均衡器 8 段频段增益可视化。
class StatsPage extends StatelessWidget {
  const StatsPage({super.key});

  static String _fmtListened(int seconds) {
    final h = seconds ~/ 3600;
    final m = (seconds % 3600) ~/ 60;
    final s = seconds % 60;
    if (h > 0) return '$h 小时 $m 分';
    if (m > 0) return '$m 分 $s 秒';
    return '$s 秒';
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final song = app.current;
    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        title: const Text('运行统计',
            style: TextStyle(fontSize: 17, fontWeight: FontWeight.w700)),
        actions: [
          IconButton(
            tooltip: '刷新内存与系统信息',
            onPressed: () async {
              await app.refreshSystemInfo();
              app.showToast('已刷新运行状态');
            },
            icon: const Icon(Icons.refresh_rounded, size: 20),
          ),
          IconButton(
            tooltip: '更新日志与公告',
            onPressed: () => Navigator.of(context).push(fadeSlideRoute(const ChangelogPage())),
            icon: const Icon(Icons.campaign_outlined, size: 20),
          ),
          const SizedBox(width: 6),
        ],
      ),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 920),
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              LayoutBuilder(
                builder: (context, c) {
                  final cards = [
                    _StatCard(
                      icon: Icons.music_note_rounded,
                      label: '本次播放',
                      value: '${app.playedCount}',
                      unit: '首',
                      accent: app.accentColor,
                    ),
                    _StatCard(
                      icon: Icons.timer_outlined,
                      label: '累计播放时长',
                      value: _fmtListened(app.listenedSeconds),
                      unit: '',
                      accent: AppColors.cyan,
                    ),
                    _StatCard(
                      icon: Icons.memory_rounded,
                      label: '内存占用',
                      value: app.memoryMb > 0 ? app.memoryMb.toStringAsFixed(1) : '—',
                      unit: app.memoryMb > 0 ? 'MB' : '',
                      accent: AppColors.pink,
                    ),
                  ];
                  if (c.maxWidth < 560) {
                    return Column(
                      children: [
                        for (var i = 0; i < cards.length; i++) ...[
                          if (i > 0) const SizedBox(height: 8),
                          cards[i],
                        ],
                      ],
                    );
                  }
                  return Row(
                    children: [
                      Expanded(child: cards[0]),
                      const SizedBox(width: 10),
                      Expanded(child: cards[1]),
                      const SizedBox(width: 10),
                      Expanded(child: cards[2]),
                    ],
                  );
                },
              ),
              const SizedBox(height: 14),
              const SectionTitle('当前状态', subtitle: '实时反映播放器、曲库、缓存与插件状态'),
              const SizedBox(height: 8),
              GlassCard(
                padding: const EdgeInsets.all(14),
                child: Column(
                  children: [
                    _InfoRow(
                      label: '当前歌曲',
                      value: song == null ? '未播放' : '${song.title} — ${song.artist}',
                    ),
                    _InfoRow(
                      label: '播放状态',
                      value: app.playing
                          ? (app.buffering ? '缓冲中' : '正在播放')
                          : (app.loading ? '加载中' : '已暂停'),
                    ),
                    _InfoRow(label: '播放模式', value: app.playMode.label),
                    _InfoRow(
                      label: '播放队列',
                      value: '${app.queue.length} 首'
                          '${app.queueIndex >= 0 && app.queueIndex < app.queue.length ? ' · 第 ${app.queueIndex + 1} 首' : ''}',
                    ),
                    _InfoRow(label: '已收藏', value: '${app.favorites.length} 首'),
                    _InfoRow(label: '本地音乐', value: '${app.localSongs.length} 首'),
                    _InfoRow(label: '自建歌单', value: '${app.localPlaylists.length} 个'),
                    _InfoRow(label: '歌词缓存', value: '${app.cachedLyricCount} 首（持久化文件缓存）'),
                    _InfoRow(
                      label: '实时监听',
                      value: app.playing && !app.loading && !app.buffering ? '正在监听播放输出' : '空闲',
                    ),
                    _InfoRow(
                      label: '音频输出设备',
                      value: app.currentAudioDeviceName.isEmpty ? '系统默认输出' : app.currentAudioDeviceName,
                    ),
                    const _InfoRow(
                      label: '版本信息',
                      value: '$kAppProduct $kAppVersionLabel',
                      last: true,
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 14),
              SectionTitle(
                '均衡器 8 段频段增益',
                subtitle: app.eqEnabled
                    ? '当前 EQ 已开启 · 由 10 段均衡器合并映射为 8 个频段增益条（非实时音频频谱）'
                    : '当前 EQ 已关闭 · 显示的是均衡器各频段增益设定（非实时音频频谱）',
                trailing: Text(
                  app.eqPresetLabel,
                  style: TextStyle(fontSize: 12, color: app.accentColor),
                ),
              ),
              const SizedBox(height: 8),
              GlassCard(
                padding: const EdgeInsets.fromLTRB(14, 16, 14, 12),
                accent: app.accentColor,
                child: _EqBandBars(app: app),
              ),
              const SizedBox(height: 14),
              GlassCard(
                padding: const EdgeInsets.all(14),
                child: Row(
                  children: [
                    Icon(Icons.info_outline_rounded, size: 16, color: app.accentColor),
                    const SizedBox(width: 8),
                    const Expanded(
                      child: Text(
                        '「本次播放」与「累计播放时长」统计本次应用运行期间的真实播放；'
                        '内存占用来自 macOS 原生任务信息接口（task_info resident_size）。',
                        style: TextStyle(fontSize: 11.5, color: AppColors.dim, height: 1.45),
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _StatCard extends StatelessWidget {
  final IconData icon;
  final String label;
  final String value;
  final String unit;
  final Color accent;

  const _StatCard({
    required this.icon,
    required this.label,
    required this.value,
    required this.unit,
    required this.accent,
  });

  @override
  Widget build(BuildContext context) {
    return GlassCard(
      padding: const EdgeInsets.all(14),
      accent: accent,
      child: Row(
        children: [
          Container(
            width: 38,
            height: 38,
            decoration: BoxDecoration(
              shape: BoxShape.circle,
              color: fade(accent, 0.16),
              border: Border.all(color: fade(accent, 0.4)),
            ),
            child: Icon(icon, size: 19, color: accent),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(label, style: const TextStyle(fontSize: 11.5, color: AppColors.dim)),
                const SizedBox(height: 2),
                Row(
                  crossAxisAlignment: CrossAxisAlignment.baseline,
                  textBaseline: TextBaseline.alphabetic,
                  children: [
                    Flexible(
                      child: Text(
                        value,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(
                          fontSize: 18,
                          fontWeight: FontWeight.w800,
                          color: AppColors.text,
                        ),
                      ),
                    ),
                    if (unit.isNotEmpty) ...[
                      const SizedBox(width: 4),
                      Text(unit, style: const TextStyle(fontSize: 11, color: AppColors.soft)),
                    ],
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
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
      padding: EdgeInsets.only(bottom: last ? 0 : 9),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 94,
            child: Text(label, style: const TextStyle(fontSize: 12, color: AppColors.dim)),
          ),
          Expanded(
            child: Text(
              value,
              style: const TextStyle(fontSize: 12.5, color: AppColors.soft, height: 1.35),
            ),
          ),
        ],
      ),
    );
  }
}

class _EqBandBars extends StatelessWidget {
  final AppState app;

  const _EqBandBars({required this.app});

  static const List<List<int>> _groups = [
    [0],
    [1],
    [2],
    [3],
    [4],
    [5, 6],
    [7, 8],
    [9],
  ];

  static const List<String> _labels = ['31', '62', '125', '250', '500', '1k-2k', '4k-8k', '16k'];

  @override
  Widget build(BuildContext context) {
    final bands = app.eqBands.length == kEqFrequencies.length
        ? app.eqBands
        : List<double>.filled(kEqFrequencies.length, 0);
    final mapped = <double>[];
    for (final g in _groups) {
      var sum = 0.0;
      for (final i in g) {
        sum += bands[i];
      }
      mapped.add(sum / g.length);
    }
    final accent = app.eqEnabled ? app.accentColor : AppColors.dim;
    return SizedBox(
      height: 150,
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.end,
        children: [
          for (var i = 0; i < mapped.length; i++)
            Expanded(
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 4),
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.end,
                  children: [
                    Text(
                      '${mapped[i] >= 0 ? '+' : ''}${mapped[i].toStringAsFixed(1)}',
                      style: TextStyle(
                        fontSize: 9.5,
                        color: app.eqEnabled ? AppColors.soft : AppColors.faint,
                      ),
                    ),
                    const SizedBox(height: 3),
                    Expanded(
                      child: LayoutBuilder(
                        builder: (_, c) {
                          final norm = ((mapped[i] + kEqMaxGain) / (kEqMaxGain - kEqMinGain))
                              .clamp(0.0, 1.0)
                              .toDouble();
                          final h = (c.maxHeight * norm).clamp(4.0, c.maxHeight);
                          return Align(
                            alignment: Alignment.bottomCenter,
                            child: Container(
                              height: h,
                              decoration: BoxDecoration(
                                borderRadius: BorderRadius.circular(6),
                                gradient: LinearGradient(
                                  begin: Alignment.bottomCenter,
                                  end: Alignment.topCenter,
                                  colors: [fade(accent, 0.55), accent],
                                ),
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                    const SizedBox(height: 5),
                    Text(
                      _labels[i],
                      style: const TextStyle(fontSize: 9.5, color: AppColors.dim),
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}