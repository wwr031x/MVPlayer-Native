import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/platforms.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'now_playing_page.dart';
import 'playlists_page.dart';

String _greeting(int hour) {
  if (hour >= 5 && hour < 9) return '早安，来点晨间轻音乐';
  if (hour >= 9 && hour < 12) return '上午好，今天听点什么';
  if (hour >= 12 && hour < 14) return '午间小憩，放首慢歌';
  if (hour >= 14 && hour < 18) return '下午好，继续加油';
  if (hour >= 18 && hour < 23) return '晚上好，夜深了放点喜欢的';
  return '夜猫子，注意休息';
}

String _weekday(int weekday) {
  const names = ['星期一', '星期二', '星期三', '星期四', '星期五', '星期六', '星期日'];
  return names[(weekday - 1).clamp(0, 6)];
}

/// Windows 同款首页：问候语 + 时钟、继续播放、我喜欢、本地音乐、每日推荐 Hero 卡、最近播放。
class DiscoverPage extends StatelessWidget {
  final ValueChanged<int> onOpenTab;
  final ValueChanged<int>? onOpenLibraryTab;

  const DiscoverPage({super.key, required this.onOpenTab, this.onOpenLibraryTab});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final accent = app.accentColor;
    final now = DateTime.now();
    final wide = MediaQuery.sizeOf(context).width >= 760;
    final side = wide ? 48.0 : 16.0;
    String who = '访客';
    for (final acc in app.accounts.values) {
      if (acc.loggedIn) {
        who = acc.displayName;
        break;
      }
    }
    final daily = app.dailySongs;
    final recent = app.recent;
    final localCount = app.localSongs.length;
    final favCount = app.favorites.length;

    return SingleChildScrollView(
      padding: EdgeInsets.fromLTRB(side, wide ? 26 : 16, side, 20),
      child: Align(
        alignment: Alignment.topLeft,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 1280),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          _greeting(now.hour),
                          style: TextStyle(
                            fontSize: wide ? 25 : 20.5,
                            fontWeight: FontWeight.w800,
                            height: 1.2,
                          ),
                        ),
                        const SizedBox(height: 6),
                        Text(
                          '$who · 从四个平台汇成一张歌单',
                          style: TextStyle(
                            fontSize: wide ? 12.5 : 11.5,
                            color: AppColors.soft,
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(width: 12),
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.end,
                    children: [
                      Text(
                        '${now.hour.toString().padLeft(2, '0')}:${now.minute.toString().padLeft(2, '0')}',
                        style: TextStyle(
                          fontSize: wide ? 34 : 27,
                          fontWeight: FontWeight.w800,
                          height: 1.0,
                          fontFeatures: const [FontFeature.tabularFigures()],
                          color: fade(Colors.white, 0.88),
                        ),
                      ),
                      const SizedBox(height: 5),
                      Text(
                        '${now.month}月${now.day}日 ${_weekday(now.weekday)}',
                        style: const TextStyle(fontSize: 11.5, color: AppColors.soft),
                      ),
                    ],
                  ),
                ],
              ),
              const SizedBox(height: 18),
              if (app.current != null) ...[
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 560),
                  child: _ContinueCard(app: app, accent: accent, wide: wide),
                ),
                const SizedBox(height: 14),
              ],
              Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  _MiniCard(
                    width: wide ? 340 : double.infinity,
                    icon: Icons.favorite_rounded,
                    iconColor: AppColors.gold,
                    title: '我喜欢',
                    subtitle: '$favCount 首 · 本地收藏 · 点播放条 ♥ 加入',
                    onTap: () => (onOpenLibraryTab ?? onOpenTab)(onOpenLibraryTab != null ? 0 : 2),
                  ),
                  const SizedBox(height: 12),
                  _MiniCard(
                    width: wide ? 340 : double.infinity,
                    icon: Icons.music_note_rounded,
                    iconColor: accent,
                    title: '本地音乐',
                    subtitle: localCount > 0
                        ? '$localCount 首 · 本机文件 · 断网也能播'
                        : '导入文件夹或音频，离线也能听',
                    onTap: () {
                      if (localCount > 0) {
                        (onOpenLibraryTab ?? onOpenTab)(2);
                      } else {
                        app.importLocalAudio();
                      }
                    },
                  ),
                ],
              ),
              _MyPlaylistsSection(app: app, accent: accent, wide: wide, onOpenTab: onOpenTab),
              if (daily.isNotEmpty || app.dailyLoading) ...[
                const SizedBox(height: 22),
                const Text(
                  '每日推荐',
                  style: TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
                ),
                const SizedBox(height: 10),
                if (daily.isNotEmpty)
                  _DailyHero(
                    songs: daily,
                    accent: accent,
                    wide: wide,
                    onTap: () {
                      app.playFromList(daily, 0);
                      openNowPlayingPage(context);
                    },
                  )
                else
                  const Padding(
                    padding: EdgeInsets.symmetric(vertical: 18),
                    child: Row(
                      children: [
                        SizedBox(
                          width: 14,
                          height: 14,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        ),
                        SizedBox(width: 9),
                        Text(
                          '正在加载每日推荐…',
                          style: TextStyle(fontSize: 12, color: AppColors.dim),
                        ),
                      ],
                    ),
                  ),
              ],
              if (recent.isNotEmpty) ...[
                const SizedBox(height: 24),
                Row(
                  children: [
                    const Text(
                      '最近播放',
                      style: TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
                    ),
                    const Spacer(),
                    TextButton(
                      onPressed: () => onOpenTab(2),
                      style: TextButton.styleFrom(
                        foregroundColor: accent,
                        padding: const EdgeInsets.symmetric(horizontal: 6),
                        minimumSize: Size.zero,
                        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                      ),
                      child: const Text('查看全部', style: TextStyle(fontSize: 11.5)),
                    ),
                  ],
                ),
                const SizedBox(height: 4),
                ...recent.take(5).toList().asMap().entries.map((e) {
                  return SongTile(
                    song: e.value,
                    onTap: () {
                      app.playFromList(recent, e.key);
                      openNowPlayingPage(context);
                    },
                  );
                }),
              ],
              if (daily.isEmpty && recent.isEmpty) ...[
                const SizedBox(height: 28),
                _QuickStartHint(app: app, accent: accent),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _ContinueCard extends StatelessWidget {
  final AppState app;
  final Color accent;
  final bool wide;

  const _ContinueCard({required this.app, required this.accent, required this.wide});

  @override
  Widget build(BuildContext context) {
    final song = app.current!;
    return Material(
      color: const Color(0xF014171D),
      borderRadius: BorderRadius.circular(16),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: () => openNowPlayingPage(context),
        child: Container(
          height: 96,
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(16),
            border: Border.all(color: fade(accent, 0.20)),
          ),
          padding: const EdgeInsets.all(10),
          child: Row(
            children: [
              CoverArt(song: song, size: 76, radius: 10),
              const SizedBox(width: 16),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    Text(
                      '继续播放',
                      style: TextStyle(
                        fontSize: 10.5,
                        height: 1.0,
                        fontWeight: FontWeight.w700,
                        color: accent,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      song.title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 15, height: 1.05, fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      song.artist,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 11.5, height: 1.0, color: AppColors.soft),
                    ),
                    if (wide) ...[
                      const SizedBox(height: 2),
                      const Text(
                        '点这里回到播放页',
                        style: TextStyle(fontSize: 10, height: 1.0, color: AppColors.dim),
                      ),
                    ],
                  ],
                ),
              ),
              const SizedBox(width: 8),
              if (wide)
                Icon(Icons.chevron_right_rounded, size: 20, color: fade(accent, 0.8)),
            ],
          ),
        ),
      ),
    );
  }
}

class _MiniCard extends StatelessWidget {
  final double width;
  final IconData icon;
  final Color iconColor;
  final String title;
  final String subtitle;
  final VoidCallback onTap;

  const _MiniCard({
    required this.width,
    required this.icon,
    required this.iconColor,
    required this.title,
    required this.subtitle,
    required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return SizedBox(
      width: width,
      child: Material(
        color: const Color(0xEC14171D),
        borderRadius: BorderRadius.circular(14),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: Container(
            height: 68,
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: fade(iconColor, 0.26)),
            ),
            padding: const EdgeInsets.symmetric(horizontal: 16),
            child: Row(
              children: [
                Icon(icon, size: 21, color: iconColor),
                const SizedBox(width: 12),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      Text(title, style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w700)),
                      const SizedBox(height: 4),
                      Text(
                        subtitle,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(fontSize: 10.5, color: AppColors.soft),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _DailyHero extends StatelessWidget {
  final List<Song> songs;
  final Color accent;
  final bool wide;
  final VoidCallback onTap;

  const _DailyHero({
    required this.songs,
    required this.accent,
    required this.wide,
    required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return Align(
      alignment: Alignment.centerLeft,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 660),
        child: LayoutBuilder(
          builder: (context, constraints) {
            final w = constraints.maxWidth;
            final big = w >= 520 ? 172.0 : (w >= 380 ? 122.0 : 104.0);
            final thumbN = (songs.length - 1).clamp(0, 6);
            const cols = 3;
            const gap = 8.0;
            final avail = w - big - 36;
            final tcw = ((avail - gap * (cols - 1)) / cols).clamp(24.0, 120.0);
            final tch = (tcw * 0.52).clamp(26.0, 46.0);
            final rows = thumbN == 0 ? 0 : ((thumbN + cols - 1) / cols).ceil();
            final thumbBottom = rows == 0 ? (big < 150 ? 48.0 : 58.0) : rows * tch + (rows - 1) * gap;
            final rightH = thumbBottom + 46;
            final innerH = rightH > big ? rightH : big;
            final height = innerH + 24;
            return Material(
              color: const Color(0xF214171D),
              borderRadius: BorderRadius.circular(18),
              clipBehavior: Clip.antiAlias,
              child: InkWell(
                onTap: onTap,
                child: Container(
                  height: height,
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(18),
                    border: Border.all(color: fade(accent, 0.24)),
                  ),
                  padding: const EdgeInsets.all(12),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      CoverArt(song: songs.first, size: big, radius: 12),
                      const SizedBox(width: 12),
                      Expanded(
                        child: SizedBox(
                          height: innerH,
                          child: Stack(
                            children: [
                              if (thumbN > 0)
                                Wrap(
                                  spacing: gap,
                                  runSpacing: gap,
                                  children: List.generate(
                                    thumbN,
                                    (i) => _Thumb(
                                      song: songs[i + 1],
                                      width: tcw,
                                      height: tch,
                                    ),
                                  ),
                                ),
                              Positioned(
                                left: 0,
                                right: 0,
                                top: thumbBottom + (big >= 150 ? 8 : 4),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Row(
                                      children: [
                                        const Flexible(
                                          child: Text(
                                            '每日推荐',
                                            maxLines: 1,
                                            overflow: TextOverflow.ellipsis,
                                            style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w700),
                                          ),
                                        ),
                                        const SizedBox(width: 6),
                                        Container(
                                          padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
                                          decoration: BoxDecoration(
                                            color: fade(accent, 0.18),
                                            borderRadius: BorderRadius.circular(8),
                                          ),
                                          child: Text(
                                            '每日',
                                            style: TextStyle(
                                              fontSize: 9,
                                              fontWeight: FontWeight.w700,
                                              color: accent,
                                            ),
                                          ),
                                        ),
                                      ],
                                    ),
                                    const SizedBox(height: 4),
                                    Text(
                                      '${songs.length} 首 · 根据你的口味生成',
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: const TextStyle(fontSize: 11.2, color: AppColors.soft),
                                    ),
                                  ],
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}

class _Thumb extends StatelessWidget {
  final Song song;
  final double width;
  final double height;

  const _Thumb({required this.song, required this.width, required this.height});

  @override
  Widget build(BuildContext context) {
    var url = song.coverUrl?.trim();
    if (url != null && url.startsWith('http://')) url = 'https://${url.substring(7)}';
    return ClipRRect(
      borderRadius: BorderRadius.circular(8),
      child: SizedBox(
        width: width,
        height: height,
        child: url == null || url.isEmpty
            ? const ColoredBox(color: AppColors.card2)
            : Image.network(
                url,
                fit: BoxFit.cover,
                gaplessPlayback: true,
                errorBuilder: (_, __, ___) => const ColoredBox(
                  color: AppColors.card2,
                  child: Icon(Icons.music_note_rounded, size: 16, color: AppColors.faint),
                ),
              ),
      ),
    );
  }
}

class _QuickStartHint extends StatelessWidget {
  final AppState app;
  final Color accent;
  const _QuickStartHint({required this.app, required this.accent});

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 18, vertical: 22),
      decoration: BoxDecoration(
        color: const Color(0xB814171D),
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: AppColors.line),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Row(
            children: [
              Icon(Icons.explore_outlined, size: 18, color: AppColors.soft),
              SizedBox(width: 8),
              Text('还没开始听歌', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
            ],
          ),
          const SizedBox(height: 8),
          const Text(
            '点顶栏的搜索框找歌，或直接播放内置演示音轨；每日推荐会自动加载。',
            style: TextStyle(fontSize: 12, color: AppColors.dim, height: 1.5),
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 10,
            runSpacing: 10,
            children: [
              GradientButton(
                label: '播放演示音轨',
                icon: Icons.play_arrow_rounded,
                color: accent,
                onTap: () {
                  app.playSingle(DemoPlatform.demoSong);
                  openNowPlayingPage(context);
                },
              ),
              GhostButton(
                label: '导入本地音乐',
                icon: Icons.folder_open_rounded,
                onTap: app.importLocalAudio,
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _MyPlaylistsSection extends StatelessWidget {
  final AppState app;
  final Color accent;
  final bool wide;
  final ValueChanged<int> onOpenTab;

  const _MyPlaylistsSection({
    required this.app,
    required this.accent,
    required this.wide,
    required this.onOpenTab,
  });

  @override
  Widget build(BuildContext context) {
    final loggedIn = app.accounts.values.any((a) => a.loggedIn);
    final lists = app.myPlaylists;
    if (!loggedIn && lists.isEmpty && app.playlistsError.isEmpty) {
      return const SizedBox.shrink();
    }
    final cardW = wide ? 196.0 : 152.0;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const SizedBox(height: 24),
        Row(
          children: [
            const Text('我的歌单', style: TextStyle(fontSize: 15, fontWeight: FontWeight.w700)),
            const SizedBox(width: 8),
            if (app.myPlaylistsLoading)
              const SizedBox(width: 13, height: 13, child: CircularProgressIndicator(strokeWidth: 2)),
            const Spacer(),
            TextButton.icon(
              onPressed: app.myPlaylistsLoading ? null : () => app.refreshMyPlaylists(),
              style: TextButton.styleFrom(
                foregroundColor: accent,
                padding: const EdgeInsets.symmetric(horizontal: 6),
                minimumSize: Size.zero,
                tapTargetSize: MaterialTapTargetSize.shrinkWrap,
              ),
              icon: const Icon(Icons.refresh_rounded, size: 15),
              label: const Text('刷新歌单', style: TextStyle(fontSize: 11.5)),
            ),
          ],
        ),
        const SizedBox(height: 8),
        if (app.playlistsError.isNotEmpty)
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: Row(
              children: [
                const Icon(Icons.error_outline_rounded, size: 15, color: AppColors.pink),
                const SizedBox(width: 6),
                Expanded(
                  child: Text(
                    '歌单同步失败：${app.playlistsError}',
                    style: const TextStyle(fontSize: 11.5, color: AppColors.pink),
                  ),
                ),
                TextButton(
                  onPressed: () => app.refreshMyPlaylists(),
                  child: const Text('重试', style: TextStyle(fontSize: 11.5, color: AppColors.pink)),
                ),
              ],
            ),
          ),
        if (lists.isEmpty && !app.myPlaylistsLoading)
          Container(
            width: double.infinity,
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
            decoration: BoxDecoration(
              color: const Color(0xCC14171D),
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: AppColors.line),
            ),
            child: Row(
              children: [
                Icon(Icons.queue_music_rounded, size: 20, color: accent),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    loggedIn
                        ? '已登录的账号还没有公开歌单，或歌单仍在加载；点击「刷新歌单」重新同步。'
                        : '登录网易云 / QQ 音乐 / 酷狗 / 汽水音乐后，这里会同步你的「我的歌单」并支持一键取流播放。',
                    style: const TextStyle(fontSize: 12, color: AppColors.muted, height: 1.45),
                  ),
                ),
                const SizedBox(width: 8),
                GhostButton(
                  label: loggedIn ? '刷新歌单' : '去登录',
                  icon: loggedIn ? Icons.refresh_rounded : Icons.login_rounded,
                  fontSize: 12,
                  onTap: () {
                    if (loggedIn) {
                      app.refreshMyPlaylists();
                    } else {
                      onOpenTab(3);
                    }
                  },
                ),
              ],
            ),
          )
        else
          Wrap(
            spacing: 12,
            runSpacing: 12,
            children: [
              for (final pl in lists)
                SizedBox(
                  width: cardW,
                  child: Material(
                    color: const Color(0xEC14171D),
                    borderRadius: BorderRadius.circular(14),
                    clipBehavior: Clip.antiAlias,
                    child: InkWell(
                      onTap: () => Navigator.of(context).push(
                        fadeSlideRoute(PlaylistDetailPage(playlist: pl)),
                      ),
                      child: Padding(
                        padding: const EdgeInsets.all(9),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Stack(
                              children: [
                                CoverArt(song: Song(
                                      id: 'playlist:${pl.id}',
                                      title: pl.name,
                                      artist: pl.creator,
                                      album: '',
                                      source: pl.source,
                                      coverUrl: pl.coverUrl,
                                    ), size: cardW - 18, radius: 10),
                                Positioned(
                                  left: 6,
                                  top: 6,
                                  child: SourcePill(pl.source),
                                ),
                              ],
                            ),
                            const SizedBox(height: 7),
                            Text(
                              pl.name,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: const TextStyle(fontSize: 12.8, fontWeight: FontWeight.w700),
                            ),
                            const SizedBox(height: 2),
                            Text(
                              '${pl.trackCount > 0 ? '${pl.trackCount} 首' : '点击查看曲目'}${pl.creator.isEmpty ? '' : ' · ${pl.creator}'}',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: const TextStyle(fontSize: 10.5, color: AppColors.muted),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
            ],
          ),
      ],
    );
  }
}
