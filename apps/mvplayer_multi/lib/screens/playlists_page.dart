import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 平台歌单详情页：展示封面/创建者/曲目数，支持播放全部、加入队列、收藏全部与失败重试。
class PlaylistDetailPage extends StatefulWidget {
  final Playlist playlist;

  const PlaylistDetailPage({super.key, required this.playlist});

  @override
  State<PlaylistDetailPage> createState() => _PlaylistDetailPageState();
}

class _PlaylistDetailPageState extends State<PlaylistDetailPage> {
  bool _started = false;
  bool _loading = true;
  String _error = '';
  List<Song> _songs = const [];

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (!_started) {
      _started = true;
      _load();
    }
  }

  Future<void> _load({bool force = false}) async {
    final app = AppScope.read(context);
    setState(() {
      _loading = true;
      _error = '';
    });
    try {
      final list = await app.fetchPlaylistTracks(widget.playlist, force: force);
      if (!mounted) return;
      setState(() {
        _songs = list;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _error = app.describeError(e);
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final pl = widget.playlist;
    final visible = _songs.where((s) => app.isSourceEnabled(s.source)).toList();
    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        title: Text(
          pl.name,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: const TextStyle(fontSize: 16.5, fontWeight: FontWeight.w700),
        ),
        actions: [
          IconButton(
            tooltip: '刷新歌单',
            onPressed: _loading ? null : () => _load(force: true),
            icon: const Icon(Icons.refresh_rounded, size: 20),
          ),
          const SizedBox(width: 6),
        ],
      ),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 980),
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 10, 20, 32),
            children: [
              GlassCard(
                accent: pl.source.color,
                padding: const EdgeInsets.all(16),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    ClipRRect(
                      borderRadius: BorderRadius.circular(14),
                      child: Container(
                        width: 104,
                        height: 104,
                        color: fade(pl.source.color, 0.22),
                        child: pl.coverUrl != null && pl.coverUrl!.isNotEmpty
                            ? Image.network(
                                pl.coverUrl!,
                                fit: BoxFit.cover,
                                errorBuilder: (_, __, ___) => Icon(
                                  Icons.queue_music_rounded,
                                  size: 42,
                                  color: pl.source.color,
                                ),
                              )
                            : Icon(
                                Icons.queue_music_rounded,
                                size: 42,
                                color: pl.source.color,
                              ),
                      ),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              SourcePill(pl.source, mini: true),
                              const SizedBox(width: 6),
                              if (pl.sub.isNotEmpty)
                                TagPill(pl.sub, color: pl.source.color),
                            ],
                          ),
                          const SizedBox(height: 8),
                          Text(
                            pl.name,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(
                              fontSize: 17,
                              fontWeight: FontWeight.w800,
                              height: 1.25,
                            ),
                          ),
                          const SizedBox(height: 6),
                          Text(
                            [
                              if (pl.creator.isNotEmpty) pl.creator,
                              '${_loading ? (pl.trackCount > 0 ? pl.trackCount : '…') : _songs.length} 首',
                            ].join(' · '),
                            style: const TextStyle(fontSize: 12, color: AppColors.dim),
                          ),
                          const SizedBox(height: 12),
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: [
                              GradientButton(
                                label: '播放全部',
                                icon: Icons.play_arrow_rounded,
                                color: pl.source.color,
                                fontSize: 12.5,
                                padding: const EdgeInsets.symmetric(
                                    horizontal: 16, vertical: 9),
                                onTap: visible.isEmpty
                                    ? null
                                    : () => app.playFromList(visible, 0),
                              ),
                              GhostButton(
                                label: '加入队列',
                                icon: Icons.queue_music_rounded,
                                fontSize: 12,
                                color: pl.source.color,
                                onTap: visible.isEmpty
                                    ? null
                                    : () => app.addAllToQueue(visible),
                              ),
                              GhostButton(
                                label: '收藏全部',
                                icon: Icons.favorite_rounded,
                                fontSize: 12,
                                color: AppColors.gold,
                                onTap: visible.isEmpty
                                    ? null
                                    : () => app.favoriteAll(visible),
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              if (_loading)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 48),
                  child: Column(
                    children: [
                      SizedBox(
                        width: 22,
                        height: 22,
                        child: CircularProgressIndicator(strokeWidth: 2.4),
                      ),
                      SizedBox(height: 12),
                      Text('正在加载歌单曲目…',
                          style: TextStyle(fontSize: 12.5, color: AppColors.dim)),
                    ],
                  ),
                )
              else if (_error.isNotEmpty)
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 36),
                  child: EmptyState(
                    icon: Icons.cloud_off_rounded,
                    title: '歌单加载失败',
                    subtitle: _error,
                    action: GhostButton(
                      label: '重试',
                      icon: Icons.refresh_rounded,
                      fontSize: 12.5,
                      color: pl.source.color,
                      onTap: () => _load(force: true),
                    ),
                  ),
                )
              else if (visible.isEmpty)
                EmptyState(
                  icon: Icons.queue_music_rounded,
                  title: _songs.isEmpty ? '这个歌单还没有歌曲' : '歌单内歌曲均来自已停用的音源',
                  subtitle: _songs.isEmpty ? '换一个歌单看看，或在插件中心启用对应音源插件' : '请到插件中心启用对应平台音源插件',
                )
              else
                for (var i = 0; i < visible.length; i++)
                  SongTile(
                    song: visible[i],
                    onTap: () => app.playFromList(visible, i),
                  ),
            ],
          ),
        ),
      ),
    );
  }
}