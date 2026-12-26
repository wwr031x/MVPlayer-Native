import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'now_playing_page.dart';

/// 我的音乐：收藏夹与最近播放两个标签页，均支持本地持久化与一键播放全部。
class LibraryPage extends StatefulWidget {
  final VoidCallback? onGoSearch;
  const LibraryPage({super.key, this.onGoSearch});

  @override
  State<LibraryPage> createState() => LibraryPageState();
}

class LibraryPageState extends State<LibraryPage> with SingleTickerProviderStateMixin {
  late final TabController _tabController;

  @override
  void initState() {
    super.initState();
    _tabController = TabController(length: 3, vsync: this);
  }

  @override
  void dispose() {
    _tabController.dispose();
    super.dispose();
  }

  /// 供首页卡片跳转到指定标签页（0 收藏 / 1 最近 / 2 本地）。
  void selectTab(int index) {
    if (index >= 0 && index < _tabController.length) {
      _tabController.animateTo(index);
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 12, 16, 4),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  '我的音乐',
                  style: TextStyle(fontSize: 20, fontWeight: FontWeight.w800),
                ),
                const SizedBox(height: 2),
                Text(
                  '${app.favorites.length} 首收藏 · ${app.recent.length} 条最近播放 · ${app.localSongs.length} 首本地，均保存在本机',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 10.5, color: AppColors.dim),
                ),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8),
            child: TabBar(
              controller: _tabController,
              labelColor: AppColors.cyan,
              unselectedLabelColor: AppColors.dim,
              indicatorColor: AppColors.cyan,
              labelPadding: const EdgeInsets.symmetric(horizontal: 6),
              labelStyle: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
              unselectedLabelStyle: const TextStyle(fontSize: 13),
              tabs: [
                Tab(text: '我的收藏 (${app.favorites.length})'),
                Tab(text: '最近播放 (${app.recent.length})'),
                Tab(text: '本地 (${app.localSongs.length})'),
              ],
            ),
          ),
          Expanded(
            child: TabBarView(
              controller: _tabController,
              children: [
                _buildList(
                  context,
                  app,
                  app.favorites,
                  emptyIcon: Icons.favorite_border_rounded,
                  emptyTitle: '还没有收藏歌曲',
                  emptySubtitle: '在搜索列表或播放页点一下爱心，收藏的歌曲会保存在本机',
                  showGoSearch: true,
                ),
                _buildList(
                  context,
                  app,
                  app.recent,
                  emptyIcon: Icons.history_rounded,
                  emptyTitle: '还没有播放记录',
                  emptySubtitle: '播放过的歌曲会自动记录在这里，最多保留最近 60 首',
                  showGoSearch: true,
                ),
                _buildLocal(context, app),
              ],
            ),
          ),
        ],
      );
  }

  Widget _buildList(
    BuildContext context,
    AppState app,
    List<Song> rawList, {
    required IconData emptyIcon,
    required String emptyTitle,
    required String emptySubtitle,
    bool showGoSearch = false,
  }) {
    final list = rawList;
    if (list.isEmpty) {
      return EmptyState(
        icon: emptyIcon,
        title: emptyTitle,
        subtitle: emptySubtitle,
        action: showGoSearch && widget.onGoSearch != null
            ? GradientButton(
                label: '去搜索歌曲',
                icon: Icons.search_rounded,
                onTap: widget.onGoSearch,
              )
            : null,
      );
    }
    final isFav = identical(rawList, app.favorites);
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 10, 16, 24),
      children: [
        Row(
          children: [
            GradientButton(
              label: '播放全部',
              icon: Icons.play_arrow_rounded,
              fontSize: 13,
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
              onTap: () {
                app.playFromList(list, 0);
                openNowPlayingPage(context);
              },
            ),
            const SizedBox(width: 10),
            GhostButton(
              label: isFav ? '清空收藏' : '清空记录',
              icon: Icons.delete_sweep_rounded,
              fontSize: 12.5,
              color: AppColors.muted,
              onTap: () {
                if (isFav) {
                  _confirm(
                    context,
                    title: '清空收藏？',
                    body: '将移除本机保存的全部收藏歌曲，操作无法撤销。',
                    onOk: app.clearFavorites,
                  );
                } else {
                  app.clearRecent();
                }
              },
            ),
            const Spacer(),
            Text(
              '共 ${list.length} 首',
              style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
            ),
          ],
        ),
        const SizedBox(height: 12),
        ...list.asMap().entries.map((entry) {
          final song = entry.value;
          return SongTile(
            song: song,
            onTap: () {
              app.playFromList(list, entry.key);
              openNowPlayingPage(context);
            },
          );
        }),
      ],
    );
  }

  Widget _buildLocal(BuildContext context, AppState app) {
    final list = app.localSongs;
    if (list.isEmpty) {
      return EmptyState(
        icon: Icons.folder_open_rounded,
        title: '还没有本地音乐',
        subtitle: '从设备导入 MP3 / FLAC / M4A / AAC / WAV / OGG / OPUS 音频，'
            '文件会复制到应用目录，离线也能播放；同目录同名 .lrc 歌词会自动加载',
        action: GradientButton(
          label: app.importingLocal ? '正在导入…' : '导入本地音频',
          icon: Icons.library_add_rounded,
          onTap: app.importingLocal ? null : () => app.importLocalAudio(),
        ),
      );
    }
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 10, 16, 24),
      children: [
        Row(
          children: [
            GradientButton(
              label: app.importingLocal ? '导入中…' : '导入音频',
              icon: Icons.library_add_rounded,
              fontSize: 13,
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              onTap: app.importingLocal ? null : () => app.importLocalAudio(),
            ),
            const SizedBox(width: 8),
            GhostButton(
              label: '播放全部',
              icon: Icons.play_arrow_rounded,
              fontSize: 12.5,
              onTap: () {
                app.playFromList(list, 0);
                openNowPlayingPage(context);
              },
            ),
            const Spacer(),
            Text(
              '共 ${list.length} 首',
              style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
            ),
          ],
        ),
        const SizedBox(height: 12),
        ...list.asMap().entries.map((entry) {
          final song = entry.value;
          return SongTile(
            song: song,
            onRemove: () => app.removeLocalSong(song),
            onTap: () {
              app.playFromList(list, entry.key);
              openNowPlayingPage(context);
            },
          );
        }),
      ],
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