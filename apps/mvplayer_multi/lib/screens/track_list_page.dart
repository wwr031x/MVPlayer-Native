import 'dart:async';

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 曲目列表页：本地自建歌单 / 本地专辑 / 本地歌手 共用。
class TrackListPage extends StatelessWidget {
  final String title;
  final String? subtitle;
  final List<Song> songs;
  final String? localPlaylistId;
  final String emptyText;
  final bool enableFilter;

  const TrackListPage({
    super.key,
    required this.title,
    this.subtitle,
    required this.songs,
    this.localPlaylistId,
    this.emptyText = '这里还没有歌曲',
    this.enableFilter = false,
  });

  Future<void> _rename(BuildContext context, AppState app) async {
    final pl = localPlaylistId == null ? null : app.localPlaylistById(localPlaylistId!);
    if (pl == null) return;
    final controller = TextEditingController(text: pl.name);
    final name = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('重命名歌单'),
        content: TextField(
          controller: controller,
          autofocus: true,
          decoration: const InputDecoration(hintText: '歌单名称'),
          onSubmitted: (v) => Navigator.of(ctx).pop(v),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(), child: const Text('取消')),
          FilledButton(
            onPressed: () => Navigator.of(ctx).pop(controller.text),
            child: const Text('保存'),
          ),
        ],
      ),
    );
    controller.dispose();
    if (name != null && name.trim().isNotEmpty) {
      await app.renameLocalPlaylist(pl.id, name);
    }
  }

  Future<void> _delete(BuildContext context, AppState app) async {
    final pl = localPlaylistId == null ? null : app.localPlaylistById(localPlaylistId!);
    if (pl == null) return;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('删除歌单'),
        content: Text('确定删除歌单「${pl.name}」吗？歌单内的歌曲不会从曲库或本地文件中删除。'),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: const Text('取消')),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: AppColors.pink),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('删除'),
          ),
        ],
      ),
    );
    if (ok == true) {
      await app.deleteLocalPlaylist(pl.id);
      if (context.mounted) Navigator.of(context).pop();
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final localPl = localPlaylistId == null ? null : app.localPlaylistById(localPlaylistId!);
    // 自建歌单实时读取最新曲目，其它来源使用传入列表。
    final list = localPl != null ? List<Song>.of(localPl.songs) : songs;
    final shown = list.where((s) => app.isSourceEnabled(s.source)).toList();
    final hidden = list.length - shown.length;
    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              localPl?.name ?? title,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontSize: 16.5, fontWeight: FontWeight.w700),
            ),
            Text(
              subtitle ?? '${shown.length} 首',
              style: const TextStyle(fontSize: 11, color: AppColors.dim),
            ),
          ],
        ),
        actions: [
          if (localPl != null)
            PopupMenuButton<String>(
              tooltip: '歌单操作',
              icon: const Icon(Icons.more_horiz_rounded, size: 20),
              color: AppColors.card2,
              onSelected: (v) {
                if (v == 'rename') unawaited(_rename(context, app));
                if (v == 'delete') unawaited(_delete(context, app));
              },
              itemBuilder: (_) => const [
                PopupMenuItem(value: 'rename', child: Text('重命名歌单', style: TextStyle(fontSize: 13))),
                PopupMenuItem(value: 'delete', child: Text('删除歌单', style: TextStyle(fontSize: 13))),
              ],
            ),
          const SizedBox(width: 6),
        ],
      ),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 980),
          child: Column(
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 10, 20, 8),
                child: Row(
                  children: [
                    GradientButton(
                      label: '播放全部',
                      icon: Icons.play_arrow_rounded,
                      color: app.accentColor,
                      fontSize: 12.5,
                      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 9),
                      onTap: shown.isEmpty ? null : () => app.playFromList(shown, 0),
                    ),
                    const SizedBox(width: 8),
                    GhostButton(
                      label: '打乱播放',
                      icon: Icons.shuffle_rounded,
                      fontSize: 12,
                      onTap: shown.isEmpty
                          ? null
                          : () {
                              final copy = [...shown]..shuffle();
                              app.playFromList(copy, 0);
                              app.showToast('已打乱并开始播放 ${copy.length} 首');
                            },
                    ),
                    const SizedBox(width: 8),
                    GhostButton(
                      label: '加入队列',
                      icon: Icons.queue_music_rounded,
                      fontSize: 12,
                      onTap: shown.isEmpty ? null : () => app.addAllToQueue(shown),
                    ),
                    const Spacer(),
                    if (hidden > 0)
                      Text(
                        '$hidden 首来自已停用音源',
                        style: const TextStyle(fontSize: 11, color: AppColors.amber),
                      ),
                  ],
                ),
              ),
              Expanded(
                child: shown.isEmpty
                    ? Center(
                        child: EmptyState(
                          icon: localPl != null
                              ? Icons.playlist_add_rounded
                              : Icons.library_music_outlined,
                          title: emptyText,
                          subtitle: localPl != null
                              ? '在任意歌曲的「更多操作 → 添加到歌单…」或右键菜单里加入这首歌'
                              : '从搜索、每日推荐、本地音乐或歌单里添加歌曲后再回来看看',
                          action: GhostButton(
                            label: '去首页找歌',
                            icon: Icons.explore_rounded,
                            fontSize: 12,
                            onTap: () {
                              app.openShellTab(0);
                              Navigator.of(context).maybePop();
                            },
                          ),
                        ),
                      )
                    : ListView.builder(
                        padding: const EdgeInsets.fromLTRB(14, 4, 14, 28),
                        itemCount: shown.length,
                        itemBuilder: (context, i) {
                          final song = shown[i];
                          return SongTile(
                            song: song,
                            playlistId: localPl?.id,
                            onTap: () => app.playFromList(shown, i),
                            onRemove: localPl != null
                                ? () => app.removeSongFromLocalPlaylist(localPl.id, song.key)
                                : null,
                            removeLabel: '从该歌单移除',
                          );
                        },
                      ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}