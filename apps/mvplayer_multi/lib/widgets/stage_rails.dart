import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/rail_deck.dart';
import '../screens/playlists_page.dart';
import '../screens/queue_sheet.dart';
import '../screens/track_list_page.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 歌单架条目：平台「我的歌单」与本机自建歌单统一成一份可绘制、可打开的列表。
class ShelfEntry {
  final String key;
  final String title;
  final String subtitle;
  final String? coverUrl;
  final MusicSource? source;
  final Playlist? playlist;
  final LocalPlaylist? local;

  const ShelfEntry({
    required this.key,
    required this.title,
    required this.subtitle,
    this.coverUrl,
    this.source,
    this.playlist,
    this.local,
  });

  factory ShelfEntry.fromPlaylist(Playlist pl) => ShelfEntry(
        key: 'p:${pl.key}',
        title: pl.name,
        subtitle: '${pl.source.shortLabel}${pl.trackCount > 0 ? ' · ${pl.trackCount} 首' : ''}',
        coverUrl: pl.coverUrl,
        source: pl.source,
        playlist: pl,
      );

  factory ShelfEntry.fromLocal(LocalPlaylist lp) => ShelfEntry(
        key: 'l:${lp.id}',
        title: lp.name,
        subtitle: '自建 · ${lp.songs.length} 首',
        local: lp,
      );

  Song get pseudoSong => Song(
        id: key,
        title: title,
        artist: subtitle,
        album: '',
        source: source ?? MusicSource.local,
        coverUrl: coverUrl,
      );
}

/// 播放页两侧滑出栏（Windows v1.0.7 同款）：把舞台包一层，
/// 贴左右边缘悬停 0.5s 呼出「歌单架 / 播放队列」，展开后滚轮切换、单击打开、
/// 双击锁定常显、长按打开全量列表。
class StageRails extends StatefulWidget {
  const StageRails({
    super.key,
    required this.app,
    required this.accent,
    required this.shelf,
    required this.child,
    this.shelfEdgeWidth = kRailEdgeMaxWidth,
    this.queueEdgeWidth = kRailEdgeMaxWidth,
    this.fullHeightEdges = false,
  });

  final AppState app;
  final Color accent;
  final List<ShelfEntry> shelf;
  final Widget child;

  /// 收起态边缘热区宽度（左架要按相邻封面点按区收缩，避免误触）。
  final double shelfEdgeWidth;
  final double queueEdgeWidth;

  /// 没有邻封面冲突（可视化舞台）时整条舞台边缘都可呼出。
  final bool fullHeightEdges;

  @override
  State<StageRails> createState() => _StageRailsState();
}

class _StageRailsState extends State<StageRails> with SingleTickerProviderStateMixin {
  late final Ticker _ticker;
  late final RailDeck _deck;
  Duration _last = Duration.zero;
  Size _stage = Size.zero;
  Offset? _pointer;
  int _tapIndex = -1;
  bool _tapFocused = false;
  bool _panelShowing = false;
  static const RailLockStore _locks = RailLockStore();

  @override
  void initState() {
    super.initState();
    _deck = RailDeck(
      onOpenShelfEntry: (_, index) => unawaited(_openShelfEntry(index)),
      onActivate: (side, index) {
        if (side == RailSide.queue) unawaited(widget.app.playQueueIndex(index));
      },
      onOpenFullList: _openFullList,
      onToggleLock: _toggleLock,
    );
    _ticker = createTicker(_onTick)..start();
    unawaited(_restoreLocks());
  }

  /// 双击锁定的常显状态跨启动保留（独立小键，不动共享偏好文件）。
  Future<void> _restoreLocks() async {
    final (left, right) = await _locks.load();
    if (!mounted) return;
    if (!left && !right) return;
    setState(() {
      _deck.lockedShelf = left;
      _deck.lockedQueue = right;
    });
  }

  Future<void> _persistLocks() => _locks.save(left: _deck.lockedShelf, right: _deck.lockedQueue);

  @override
  void dispose() {
    _ticker.dispose();
    _deck.dispose();
    super.dispose();
  }

  void _onTick(Duration elapsed) {
    final dt = (elapsed - _last).inMicroseconds / 1000000.0;
    _last = elapsed;
    if (dt <= 0) return;
    final now = elapsed.inMicroseconds / 1000000.0;
    _deck.updatePointer(
      position: _pointer,
      stage: _stage,
      openPanel: _panelShowing,
      now: now,
      shelfEdgeWidth: widget.shelfEdgeWidth,
      queueEdgeWidth: widget.queueEdgeWidth,
      fullHeightEdges: widget.fullHeightEdges,
    );
    _deck.tick(math.min(dt, 0.1));
  }

  void _onHover(PointerHoverEvent event) {
    _pointer = event.localPosition;
  }

  void _onExit(PointerExitEvent event) {
    _pointer = null;
  }

  void _toggleLock(RailSide side, bool locked) {
    final shelf = side == RailSide.shelf;
    final app = widget.app;
    unawaited(_persistLocks());
    app.showToast(
      shelf
          ? (locked ? '已锁定歌单架（再双击解锁）' : '已解锁歌单架')
          : (locked ? '已锁定播放队列（再双击解锁）' : '已解锁播放队列'),
    );
  }

  void _openFullList(RailSide side) {
    if (side == RailSide.queue) {
      unawaited(showQueuePanel(context));
      return;
    }
    if (widget.shelf.isEmpty) {
      widget.app.showToast('还没有歌单');
      return;
    }
    unawaited(_showShelfPanel());
  }

  Future<void> _showShelfPanel() async {
    _panelShowing = true;
    try {
      await showGeneralDialog<void>(
        context: context,
        barrierDismissible: true,
        barrierLabel: '歌单架',
        barrierColor: fade(Colors.black, 0.55),
        transitionDuration: const Duration(milliseconds: 220),
        pageBuilder: (ctx, _, __) => _ShelfPanel(entries: widget.shelf),
        transitionBuilder: (ctx, anim, _, child) {
          final curved = CurvedAnimation(parent: anim, curve: Curves.easeOutCubic);
          return SlideTransition(
            position: Tween<Offset>(begin: const Offset(-1, 0), end: Offset.zero).animate(curved),
            child: child,
          );
        },
      );
    } finally {
      _panelShowing = false;
    }
  }

  Future<void> _openShelfEntry(int index) async {
    if (index < 0 || index >= widget.shelf.length) return;
    final entry = widget.shelf[index];
    final app = widget.app;
    if (entry.local != null) {
      final pl = app.localPlaylistById(entry.local!.id);
      if (pl == null) {
        app.showToast('歌单已不存在');
        return;
      }
      await Navigator.of(context).push(fadeSlideRoute(TrackListPage(
        title: pl.name,
        subtitle: '自建歌单 · ${pl.songs.length} 首',
        songs: List<Song>.of(pl.songs),
        localPlaylistId: pl.id,
        emptyText: '这个歌单还没有歌曲',
        enableFilter: true,
      )));
      return;
    }
    final pl = entry.playlist;
    if (pl == null) return;
    await Navigator.of(context).push(fadeSlideRoute(PlaylistDetailPage(playlist: pl)));
  }

  @override
  Widget build(BuildContext context) {
    final app = widget.app;
    _deck.sync(
      shelfCount: widget.shelf.length,
      queueCount: app.queue.length,
      queueIndex: app.queueIndex,
    );
    return LayoutBuilder(
      builder: (context, constraints) {
        _stage = Size(constraints.maxWidth, constraints.maxHeight);
        return MouseRegion(
          opaque: false,
          onHover: _onHover,
          onExit: _onExit,
          child: Stack(
            fit: StackFit.expand,
            children: [
              widget.child,
              ListenableBuilder(
                listenable: _deck,
                builder: (context, _) => Stack(
                  fit: StackFit.expand,
                  children: [
                    _rail(RailSide.shelf),
                    _rail(RailSide.queue),
                  ],
                ),
              ),
            ],
          ),
        );
      },
    );
  }

  Widget _rail(RailSide side) {
    final isShelf = side == RailSide.shelf;
    final t = isShelf ? _deck.tShelf : _deck.tQueue;
    if (t < kRailVisibleThreshold) return const SizedBox.shrink();
    final rect = _deck.railRect(side);
    final locked = isShelf ? _deck.lockedShelf : _deck.lockedQueue;
    final count = isShelf ? _deck.shelfCount : _deck.queueCount;
    final sel = _deck.selection(side);
    final focus = isShelf ? _deck.focusShelf : _deck.focusQueue;
    return Positioned(
      left: rect.left,
      top: rect.top + (1 - t) * 10,
      width: rect.width,
      height: rect.height,
      child: Opacity(
        opacity: t.clamp(0.0, 1.0),
        child: Transform.scale(
          scale: 0.97 + 0.03 * t,
          child: Listener(
            onPointerSignal: (event) {
              if (event is! PointerScrollEvent) return;
              final dy = event.scrollDelta.dy;
              if (dy.abs() < 0.01) return;
              _deck.wheel(side, dy > 0 ? 1 : -1);
            },
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onTapDown: (d) {
                _tapIndex = _deck.hitTest(side, d.localPosition);
                _tapFocused = _tapIndex >= 0 && _tapIndex == _deck.selection(side);
              },
              onTap: () {
                if (_tapIndex < 0) return;
                if (!_tapFocused) {
                  _deck.focus(side, _tapIndex);
                  return;
                }
                _deck.activate(side);
              },
              onDoubleTap: () => _deck.toggleLock(side),
              onLongPress: () => _deck.openFullList(side),
              child: _railBody(
                side: side,
                locked: locked,
                count: count,
                sel: sel,
                focus: focus,
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _railBody({
    required RailSide side,
    required bool locked,
    required int count,
    required int sel,
    required double focus,
  }) {
    final isShelf = side == RailSide.shelf;
    final accent = widget.accent;
    return Container(
      key: ValueKey(isShelf ? 'rail-shelf' : 'rail-queue'),
      decoration: BoxDecoration(
        color: fade(AppColors.card2, 0.96),
        borderRadius: BorderRadius.circular(18),
        border: Border.all(
          color: locked ? fade(accent, 0.55) : fade(Colors.white, 0.10),
          width: locked ? 1.2 : 1,
        ),
        boxShadow: [
          BoxShadow(color: fade(Colors.black, 0.42), blurRadius: 18, offset: const Offset(0, 6)),
        ],
      ),
      child: Column(
        children: [
          SizedBox(
            height: kRailListInsetTop,
            child: Center(
              child: Text(
                locked
                    ? '${isShelf ? '歌单架' : '播放队列'} · 已锁定'
                    : (isShelf ? '歌单架' : '播放队列'),
                style: TextStyle(
                  fontSize: 12.5,
                  fontWeight: FontWeight.w700,
                  color: locked ? accent : fade(AppColors.soft, 0.86),
                ),
              ),
            ),
          ),
          SizedBox(
            height: kRailHeight - kRailListInsetTop - kRailListInsetBottom,
            width: double.infinity,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: kRailListInsetX),
              child: ClipRect(
                child: LayoutBuilder(
                  builder: (context, box) {
                    if (count <= 0) {
                      return Center(
                        child: Text(
                          isShelf ? '还没有歌单' : '队列是空的',
                          style: const TextStyle(fontSize: 11, color: AppColors.muted),
                        ),
                      );
                    }
                    final slots = railCardSlots(
                      listHeight: box.maxHeight,
                      count: count,
                      focus: focus,
                    );
                    return Stack(
                      clipBehavior: Clip.hardEdge,
                      children: [
                        for (final slot in slots)
                          Positioned(
                            left: 0,
                            right: 0,
                            top: slot.centerY - kRailCardHeight / 2,
                            height: kRailCardHeight,
                            child: Transform.scale(
                              scaleX: slot.scaleX,
                              scaleY: slot.scaleY,
                              alignment: Alignment.center,
                              child: Opacity(
                                opacity: slot.opacity.clamp(0.0, 1.0),
                                child: isShelf
                                    ? _shelfCard(slot.index, slot.index == sel)
                                    : _songCard(slot.index, slot.index == sel),
                              ),
                            ),
                          ),
                      ],
                    );
                  },
                ),
              ),
            ),
          ),
          const Spacer(),
          if (count > 0)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Text(
                '滚轮切换 · 左键${isShelf ? '打开' : '播放'}${locked ? ' · 长按查看全部' : ''}',
                style: const TextStyle(fontSize: 9.5, color: AppColors.faint),
              ),
            ),
        ],
      ),
    );
  }

  Widget _shelfCard(int index, bool cur) {
    if (index < 0 || index >= widget.shelf.length) return const SizedBox.shrink();
    final entry = widget.shelf[index];
    return _railCard(
      cover: CoverArt(song: entry.pseudoSong, size: 48, radius: 8),
      title: entry.title,
      subtitle: entry.subtitle,
      cur: cur,
      vip: false,
    );
  }

  Widget _songCard(int index, bool cur) {
    final queue = widget.app.queue;
    if (index < 0 || index >= queue.length) return const SizedBox.shrink();
    final song = queue[index];
    return _railCard(
      cover: CoverArt(song: song, size: 48, radius: 8),
      title: song.title,
      subtitle: song.artist,
      cur: cur,
      vip: song.vip,
    );
  }

  Widget _railCard({
    required Widget cover,
    required String title,
    required String subtitle,
    required bool cur,
    required bool vip,
  }) {
    final accent = widget.accent;
    return Container(
      padding: const EdgeInsets.fromLTRB(8, 9, 10, 9),
      decoration: BoxDecoration(
        color: fade(AppColors.card2, cur ? 0.85 : 0.45),
        borderRadius: BorderRadius.circular(12),
        border: cur ? Border.all(color: fade(accent, 0.55), width: 1.2) : null,
      ),
      child: Row(
        children: [
          SizedBox(width: 48, height: 48, child: ClipRRect(borderRadius: BorderRadius.circular(8), child: cover)),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                          fontSize: 11.5,
                          fontWeight: cur ? FontWeight.w700 : FontWeight.w500,
                          color: cur ? AppColors.text : fade(AppColors.text, 0.82),
                        ),
                      ),
                    ),
                    if (vip) ...[
                      const SizedBox(width: 4),
                      Container(
                        padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 1),
                        decoration: BoxDecoration(
                          color: fade(AppColors.amber, 0.16),
                          borderRadius: BorderRadius.circular(4),
                        ),
                        child: const Text(
                          'VIP',
                          style: TextStyle(fontSize: 7.5, fontWeight: FontWeight.w700, color: AppColors.amber, height: 1.2),
                        ),
                      ),
                    ],
                  ],
                ),
                const SizedBox(height: 3),
                Text(
                  subtitle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 9.5, color: AppColors.muted),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

/// 长按左架呼出的全量歌单面板（Win 的 `PanelKind.Shelf`）。
class _ShelfPanel extends StatefulWidget {
  final List<ShelfEntry> entries;

  const _ShelfPanel({required this.entries});

  @override
  State<_ShelfPanel> createState() => _ShelfPanelState();
}

class _ShelfPanelState extends State<_ShelfPanel> {
  final TextEditingController _filter = TextEditingController();

  @override
  void dispose() {
    _filter.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final screenW = MediaQuery.sizeOf(context).width;
    final width = math.min(screenW * 0.88, 360.0);
    final keyword = _filter.text.trim().toLowerCase();
    final entries = keyword.isEmpty
        ? widget.entries
        : widget.entries.where((e) => e.title.toLowerCase().contains(keyword)).toList();
    return Align(
      alignment: Alignment.topLeft,
      child: Material(
        color: const Color(0xF50E1014),
        child: Container(
          width: width,
          height: double.infinity,
          decoration: const BoxDecoration(
            border: Border(right: BorderSide(color: AppColors.line, width: 0.8)),
          ),
          child: SafeArea(
            right: false,
            child: Column(
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 14, 8, 4),
                  child: Row(
                    children: [
                      const Text('歌单架', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700)),
                      const Spacer(),
                      IconButton(
                        tooltip: '关闭',
                        visualDensity: VisualDensity.compact,
                        onPressed: () => Navigator.of(context).maybePop(),
                        icon: const Icon(Icons.close_rounded, size: 20, color: AppColors.dim),
                      ),
                    ],
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 0, 16, 10),
                  child: Text(
                    '${widget.entries.length} 个歌单 · 悬停架子双击可锁定常显',
                    style: const TextStyle(fontSize: 11, color: AppColors.dim),
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 0, 16, 10),
                  child: TextField(
                    controller: _filter,
                    onChanged: (_) => setState(() {}),
                    decoration: const InputDecoration(
                      isDense: true,
                      hintText: '筛选歌单',
                      prefixIcon: Icon(Icons.search_rounded, size: 17),
                      border: OutlineInputBorder(),
                    ),
                  ),
                ),
                const Divider(height: 1, color: AppColors.line),
                Expanded(
                  child: entries.isEmpty
                      ? const Center(
                          child: Text('没有匹配的歌单', style: TextStyle(fontSize: 12.5, color: AppColors.faint)),
                        )
                      : ListView.builder(
                          padding: const EdgeInsets.fromLTRB(8, 8, 8, 20),
                          itemCount: entries.length,
                          itemBuilder: (context, i) {
                            final e = entries[i];
                            return Padding(
                              padding: const EdgeInsets.only(bottom: 6),
                              child: Material(
                                color: fade(AppColors.card2, 0.6),
                                borderRadius: BorderRadius.circular(12),
                                clipBehavior: Clip.antiAlias,
                                child: InkWell(
                                  onTap: () {
                                    Navigator.of(context).pop();
                                    _open(context, e);
                                  },
                                  child: Padding(
                                    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                                    child: Row(
                                      children: [
                                        CoverArt(song: e.pseudoSong, size: 40, radius: 9),
                                        const SizedBox(width: 10),
                                        Expanded(
                                          child: Column(
                                            crossAxisAlignment: CrossAxisAlignment.start,
                                            children: [
                                              Text(
                                                e.title,
                                                maxLines: 1,
                                                overflow: TextOverflow.ellipsis,
                                                style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                                              ),
                                              const SizedBox(height: 2),
                                              Text(
                                                e.subtitle,
                                                maxLines: 1,
                                                overflow: TextOverflow.ellipsis,
                                                style: const TextStyle(fontSize: 11, color: AppColors.muted),
                                              ),
                                            ],
                                          ),
                                        ),
                                        const Icon(Icons.chevron_right_rounded, size: 18, color: AppColors.muted),
                                      ],
                                    ),
                                  ),
                                ),
                              ),
                            );
                          },
                        ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  void _open(BuildContext context, ShelfEntry entry) {
    final app = AppScope.read(context);
    if (entry.local != null) {
      final pl = app.localPlaylistById(entry.local!.id);
      if (pl == null) {
        app.showToast('歌单已不存在');
        return;
      }
      unawaited(Navigator.of(context).push(fadeSlideRoute(TrackListPage(
        title: pl.name,
        subtitle: '自建歌单 · ${pl.songs.length} 首',
        songs: List<Song>.of(pl.songs),
        localPlaylistId: pl.id,
        emptyText: '这个歌单还没有歌曲',
        enableFilter: true,
      ))));
      return;
    }
    final pl = entry.playlist;
    if (pl == null) return;
    unawaited(Navigator.of(context).push(fadeSlideRoute(PlaylistDetailPage(playlist: pl))));
  }
}
