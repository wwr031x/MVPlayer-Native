import 'dart:async';

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'now_playing_page.dart';
import 'playlists_page.dart';
import 'track_list_page.dart';

/// 我的音乐：收藏 / 最近播放 / 本地 / 专辑 / 歌手 / 歌单六个标签页，均支持本地持久化与一键播放全部。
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
    _tabController = TabController(length: 6, vsync: this);
  }

  @override
  void dispose() {
    _tabController.dispose();
    super.dispose();
  }

  /// 供首页卡片跳转到指定标签页（0 收藏 / 1 最近 / 2 本地 / 3 专辑 / 4 歌手 / 5 歌单）。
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
                  '${app.favorites.length} 首收藏 · ${app.recent.length} 条最近播放 · ${app.localSongs.length} 首本地 · '
                  '${app.localPlaylists.length} 个自建歌单 · ${app.myPlaylists.length} 个平台歌单',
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
              isScrollable: true,
              tabAlignment: TabAlignment.start,
              labelColor: app.accentColor,
              unselectedLabelColor: AppColors.dim,
              indicatorColor: app.accentColor,
              labelPadding: const EdgeInsets.symmetric(horizontal: 10),
              labelStyle: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
              unselectedLabelStyle: const TextStyle(fontSize: 13),
              tabs: [
                Tab(text: '我的收藏 (${app.favorites.length})'),
                Tab(text: '最近播放 (${app.recent.length})'),
                Tab(text: '本地 (${app.localSongs.length})'),
                Tab(text: '专辑 (${app.libraryAlbums.length})'),
                Tab(text: '歌手 (${app.libraryArtists.length})'),
                Tab(text: '歌单 (${app.localPlaylists.length + app.myPlaylists.length})'),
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
                _buildAlbums(context, app),
                _buildArtists(context, app),
                _buildPlaylists(context, app),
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
        action: Wrap(
          alignment: WrapAlignment.center,
          spacing: 10,
          runSpacing: 10,
          children: [
            GradientButton(
              label: app.importingLocal ? '正在导入…' : '导入本地音频',
              icon: Icons.library_add_rounded,
              onTap: app.importingLocal ? null : () => app.importLocalAudio(),
            ),
            GhostButton(
              label: app.importingLocalFolder ? '扫描中…' : '导入文件夹',
              icon: Icons.folder_copy_rounded,
              onTap: (app.importingLocal || app.importingLocalFolder)
                  ? null
                  : () => app.importLocalFolder(),
            ),
          ],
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
              label: app.importingLocalFolder ? '扫描中…' : '导入文件夹',
              icon: Icons.folder_copy_rounded,
              fontSize: 12.5,
              onTap: (app.importingLocal || app.importingLocalFolder)
                  ? null
                  : () => app.importLocalFolder(),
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

  Widget _buildAlbums(BuildContext context, AppState app) {
    final albums = app.libraryAlbums;
    if (albums.isEmpty) {
      return const EmptyState(
        icon: Icons.album_rounded,
        title: '还没有专辑',
        subtitle: '收藏、最近播放与本地音乐中带有专辑标签的歌曲会自动归入专辑',
      );
    }
    final keys = albums.keys.toList();
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 10, 16, 24),
      children: [
        for (final name in keys)
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: _groupTile(
              context,
              title: name,
              subtitle: '${albums[name]!.length} 首 · ${albums[name]!.first.artist}',
              icon: Icons.album_rounded,
              color: app.accentColor,
              onTap: () => Navigator.of(context).push(
                fadeSlideRoute(TrackListPage(
                  title: name,
                  subtitle: '专辑 · ${albums[name]!.length} 首',
                  songs: albums[name]!,
                  enableFilter: true,
                )),
              ),
            ),
          ),
      ],
    );
  }

  Widget _buildArtists(BuildContext context, AppState app) {
    final artists = app.libraryArtists;
    if (artists.isEmpty) {
      return const EmptyState(
        icon: Icons.mic_external_on_rounded,
        title: '还没有歌手',
        subtitle: '收藏、最近播放与本地音乐中的歌手会自动归入这里',
      );
    }
    final keys = artists.keys.toList();
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 10, 16, 24),
      children: [
        for (final name in keys)
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: _groupTile(
              context,
              title: name,
              subtitle: '${artists[name]!.length} 首歌曲',
              icon: Icons.mic_external_on_rounded,
              color: AppColors.violet,
              onTap: () => Navigator.of(context).push(
                fadeSlideRoute(TrackListPage(
                  title: name,
                  subtitle: '歌手 · ${artists[name]!.length} 首',
                  songs: artists[name]!,
                  enableFilter: true,
                )),
              ),
            ),
          ),
      ],
    );
  }

  Widget _groupTile(
    BuildContext context, {
    required String title,
    required String subtitle,
    required IconData icon,
    required Color color,
    required VoidCallback onTap,
  }) {
    return Material(
      color: const Color(0xCC14171D),
      borderRadius: BorderRadius.circular(14),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(14),
            border: Border.all(color: AppColors.line),
          ),
          child: Row(
            children: [
              Container(
                width: 40,
                height: 40,
                decoration: BoxDecoration(
                  color: fade(color, 0.15),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Icon(icon, color: color, size: 21),
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      subtitle,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                    ),
                  ],
                ),
              ),
              const Icon(Icons.chevron_right_rounded, size: 20, color: AppColors.muted),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildPlaylists(BuildContext context, AppState app) {
    final locals = app.localPlaylists;
    final platforms = app.myPlaylists;
    final accent = app.accentColor;
    final loggedIn = app.accounts.values.any((a) => a.loggedIn);
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 28),
      children: [
        Row(
          children: [
            const Text('自建歌单', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
            const SizedBox(width: 6),
            Text('${locals.length} 个', style: const TextStyle(fontSize: 11.5, color: AppColors.muted)),
            const Spacer(),
            GradientButton(
              label: '新建歌单',
              icon: Icons.playlist_add_rounded,
              fontSize: 12.5,
              color: accent,
              padding: const EdgeInsets.symmetric(horizontal: 13, vertical: 8),
              onTap: () => _createPlaylistDialog(context, app),
            ),
          ],
        ),
        const SizedBox(height: 10),
        if (locals.isEmpty)
          Container(
            padding: const EdgeInsets.all(14),
            margin: const EdgeInsets.only(bottom: 8),
            decoration: BoxDecoration(
              color: const Color(0xCC14171D),
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: AppColors.line),
            ),
            child: const Text(
              '还没有自建歌单：点击「新建歌单」，或在任意歌曲上右键「添加到歌单…」把歌曲收进来。歌单保存在本机并支持重命名、删除与导出顺序播放。',
              style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
            ),
          )
        else
          for (final pl in locals)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Material(
                color: const Color(0xCC14171D),
                borderRadius: BorderRadius.circular(14),
                clipBehavior: Clip.antiAlias,
                child: InkWell(
                  onTap: () => Navigator.of(context).push(
                    fadeSlideRoute(TrackListPage(
                      title: pl.name,
                      subtitle: '自建歌单 · ${pl.songs.length} 首',
                      songs: List<Song>.of(pl.songs),
                      localPlaylistId: pl.id,
                      emptyText: '这个歌单还没有歌曲',
                      enableFilter: true,
                    )),
                  ),
                  child: Container(
                    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 11),
                    decoration: BoxDecoration(
                      borderRadius: BorderRadius.circular(14),
                      border: Border.all(color: AppColors.line),
                    ),
                    child: Row(
                      children: [
                        Container(
                          width: 40,
                          height: 40,
                          decoration: BoxDecoration(
                            color: fade(accent, 0.15),
                            borderRadius: BorderRadius.circular(12),
                          ),
                          child: Icon(Icons.queue_music_rounded, color: accent, size: 21),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                pl.name,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                              ),
                              const SizedBox(height: 2),
                              Text(
                                '${pl.songs.length} 首歌曲 · 本机自建',
                                style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                              ),
                            ],
                          ),
                        ),
                        PopupMenuButton<String>(
                          tooltip: '歌单操作',
                          color: AppColors.card2,
                          icon: const Icon(Icons.more_horiz_rounded, color: AppColors.muted),
                          onSelected: (v) {
                            if (v == 'rename') unawaited(_renamePlaylistDialog(context, app, pl));
                            if (v == 'delete') unawaited(_deletePlaylistDialog(context, app, pl));
                          },
                          itemBuilder: (_) => const [
                            PopupMenuItem(
                              value: 'rename',
                              child: ListTile(
                                dense: true,
                                contentPadding: EdgeInsets.zero,
                                leading: Icon(Icons.edit_rounded, size: 18),
                                title: Text('重命名', style: TextStyle(fontSize: 13)),
                              ),
                            ),
                            PopupMenuItem(
                              value: 'delete',
                              child: ListTile(
                                dense: true,
                                contentPadding: EdgeInsets.zero,
                                leading: Icon(Icons.delete_outline_rounded, size: 18, color: AppColors.pink),
                                title: Text('删除歌单', style: TextStyle(fontSize: 13, color: AppColors.pink)),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
        const SizedBox(height: 18),
        Row(
          children: [
            const Text('平台我的歌单', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w700)),
            const SizedBox(width: 6),
            Text('${platforms.length} 个', style: const TextStyle(fontSize: 11.5, color: AppColors.muted)),
            if (app.myPlaylistsLoading) ...[
              const SizedBox(width: 8),
              const SizedBox(width: 12, height: 12, child: CircularProgressIndicator(strokeWidth: 2)),
            ],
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
        if (platforms.isEmpty)
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: const Color(0xCC14171D),
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: AppColors.line),
            ),
            child: Text(
              loggedIn
                  ? '暂无平台歌单：点击「刷新歌单」重新同步网易云 / QQ 音乐 / 酷狗 / 汽水音乐的「我的歌单」与「我喜欢」。'
                  : '在「设置 → 账号登录」扫描二维码或粘贴 Cookie 登录网易云 / QQ 音乐 / 酷狗 / 汽水音乐后，这里会同步你的全部歌单。',
              style: const TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
            ),
          )
        else
          for (final pl in platforms)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Material(
                color: const Color(0xCC14171D),
                borderRadius: BorderRadius.circular(14),
                clipBehavior: Clip.antiAlias,
                child: InkWell(
                  onTap: () => Navigator.of(context).push(
                    fadeSlideRoute(PlaylistDetailPage(playlist: pl)),
                  ),
                  child: Container(
                    padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
                    decoration: BoxDecoration(
                      borderRadius: BorderRadius.circular(14),
                      border: Border.all(color: AppColors.line),
                    ),
                    child: Row(
                      children: [
                        CoverArt(
                          song: Song(
                            id: 'playlist:${pl.id}',
                            title: pl.name,
                            artist: pl.creator,
                            album: '',
                            source: pl.source,
                            coverUrl: pl.coverUrl,
                          ),
                          size: 44,
                          radius: 10,
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                pl.name,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                              ),
                              const SizedBox(height: 3),
                              Text(
                                '${pl.trackCount > 0 ? '${pl.trackCount} 首' : '点击查看曲目'}${pl.creator.isEmpty ? '' : ' · ${pl.creator}'}',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                              ),
                            ],
                          ),
                        ),
                        const SizedBox(width: 6),
                        SourcePill(pl.source),
                        const SizedBox(width: 4),
                        const Icon(Icons.chevron_right_rounded, size: 20, color: AppColors.muted),
                      ],
                    ),
                  ),
                ),
              ),
            ),
      ],
    );
  }

  Future<void> _createPlaylistDialog(BuildContext context, AppState app) async {
    final ctrl = TextEditingController();
    String? error;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          backgroundColor: AppColors.card2,
          title: const Text('新建歌单'),
          content: SizedBox(
            width: 360,
            child: TextField(
              controller: ctrl,
              autofocus: true,
              maxLength: 40,
              decoration: InputDecoration(
                hintText: '输入歌单名称',
                errorText: error,
                border: const OutlineInputBorder(),
              ),
              onSubmitted: (_) => Navigator.of(ctx).pop(true),
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(ctx).pop(false),
              child: const Text('取消'),
            ),
            FilledButton(
              onPressed: () {
                if (ctrl.text.trim().isEmpty) {
                  setLocal(() => error = '歌单名称不能为空');
                  return;
                }
                Navigator.of(ctx).pop(true);
              },
              child: const Text('创建'),
            ),
          ],
        ),
      ),
    );
    if (ok == true) {
      await app.createLocalPlaylist(ctrl.text);
    }
    ctrl.dispose();
  }

  Future<void> _renamePlaylistDialog(BuildContext context, AppState app, LocalPlaylist pl) async {
    final ctrl = TextEditingController(text: pl.name);
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: AppColors.card2,
        title: const Text('重命名歌单'),
        content: SizedBox(
          width: 360,
          child: TextField(
            controller: ctrl,
            autofocus: true,
            maxLength: 40,
            decoration: const InputDecoration(border: OutlineInputBorder()),
            onSubmitted: (_) => Navigator.of(ctx).pop(true),
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: const Text('取消')),
          FilledButton(onPressed: () => Navigator.of(ctx).pop(true), child: const Text('保存')),
        ],
      ),
    );
    if (ok == true) await app.renameLocalPlaylist(pl.id, ctrl.text);
    ctrl.dispose();
  }

  Future<void> _deletePlaylistDialog(BuildContext context, AppState app, LocalPlaylist pl) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: AppColors.card2,
        title: Text('删除歌单「${pl.name}」？'),
        content: const Text('只删除歌单本身，不会删除其中歌曲的收藏或本地文件。'),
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
    if (ok == true) await app.deleteLocalPlaylist(pl.id);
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