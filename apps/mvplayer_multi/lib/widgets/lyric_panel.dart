import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart' show ScrollDirection;

import '../core/models.dart';
import '../theme.dart';

/// Windows 同款左对齐歌词：当前句高亮加粗放大（可配置颜色），上下句随距离渐隐，
/// 译文跟随当前句；点击任意句跳转；用户手动滚动后暂停跟随并显示「回到当前句」。
class LyricPanel extends StatefulWidget {
  final List<LyricLine> lyrics;
  final int currentIndex;
  final Color accent;
  final bool showTranslation;
  final bool loading;
  final String songKey;
  final ValueChanged<Duration>? onSeek;
  final double scale;
  final double glow;

  /// 当前句高亮颜色（默认纯白，设置页可选 10 色预设或自定义 Hex）。
  final Color color;

  /// 歌词加载失败（与「暂无歌词」区分），提供重试。
  final bool failed;
  final VoidCallback? onRetry;

  /// 传入后在右上角显示「译文/单语」切换按钮。
  final VoidCallback? onToggleTranslation;

  const LyricPanel({
    super.key,
    required this.lyrics,
    required this.currentIndex,
    required this.accent,
    required this.showTranslation,
    required this.loading,
    required this.songKey,
    this.onSeek,
    this.scale = 1.0,
    this.glow = 1.0,
    this.color = Colors.white,
    this.failed = false,
    this.onRetry,
    this.onToggleTranslation,
  });

  @override
  State<LyricPanel> createState() => _LyricPanelState();
}

class _LyricPanelState extends State<LyricPanel> {
  static const double _itemHeight = 78;
  final ScrollController _controller = ScrollController();
  int _lastScrolledIndex = -99;
  String _lastSongKey = '';
  int _lastLyricCount = -1;
  bool _userScrolled = false;
  bool _programmaticScroll = false;
  Timer? _scrollSettle;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _autoScroll());
  }

  @override
  void didUpdateWidget(covariant LyricPanel oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.songKey != _lastSongKey || widget.lyrics.length != _lastLyricCount) {
      _lastSongKey = widget.songKey;
      _lastLyricCount = widget.lyrics.length;
      _lastScrolledIndex = -99;
      _userScrolled = false;
      if (_controller.hasClients) _controller.jumpTo(0);
    }
    if (oldWidget.currentIndex != widget.currentIndex && _userScrolled) {
      // 切到新的一句后仍允许用户继续浏览，点「回到当前句」再恢复跟随。
    }
    WidgetsBinding.instance.addPostFrameCallback((_) => _autoScroll());
  }

  @override
  void dispose() {
    _scrollSettle?.cancel();
    _controller.dispose();
    super.dispose();
  }

  void _autoScroll({bool force = false}) {
    if (!mounted || !_controller.hasClients) return;
    if (_userScrolled && !force) return;
    final idx = widget.currentIndex;
    if (idx < 0 || idx >= widget.lyrics.length) return;
    if (idx == _lastScrolledIndex && !force) return;
    _lastScrolledIndex = idx;
    final position = _controller.position;
    final target = (idx * _itemHeight).clamp(0.0, position.maxScrollExtent).toDouble();
    if ((position.pixels - target).abs() < 0.5) return;
    _programmaticScroll = true;
    _controller
        .animateTo(
          target,
          duration: const Duration(milliseconds: 560),
          curve: Curves.easeOutCubic,
        )
        .whenComplete(() {
      _programmaticScroll = false;
    });
  }

  void _jumpToCurrent() {
    setState(() => _userScrolled = false);
    _lastScrolledIndex = -99;
    _autoScroll(force: true);
  }

  void _onUserScroll() {
    if (_programmaticScroll) return;
    if (!_userScrolled) {
      setState(() => _userScrolled = true);
    }
    _scrollSettle?.cancel();
    _scrollSettle = Timer(const Duration(seconds: 3), () {
      // 仅隐藏提示交由用户操作，不自动恢复跟随，避免与用户滚动打架。
    });
  }

  @override
  Widget build(BuildContext context) {
    if (widget.lyrics.isEmpty) {
      return Align(
        alignment: Alignment.centerLeft,
        child: Padding(
          padding: const EdgeInsets.only(left: 8),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (widget.loading)
                const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              else if (widget.failed)
                const Icon(Icons.cloud_off_rounded, size: 18, color: AppColors.amber)
              else
                const Icon(Icons.lyrics_outlined, size: 18, color: AppColors.faint),
              const SizedBox(width: 8),
              Flexible(
                child: Text(
                  widget.loading
                      ? '歌词加载中…'
                      : widget.failed
                          ? '歌词加载失败，请检查网络后重试'
                          : '暂无歌词',
                  style: const TextStyle(fontSize: 14, color: AppColors.muted),
                ),
              ),
              if (widget.failed && widget.onRetry != null) ...[
                const SizedBox(width: 8),
                TextButton.icon(
                  onPressed: widget.onRetry,
                  icon: const Icon(Icons.refresh_rounded, size: 15),
                  label: const Text('重试', style: TextStyle(fontSize: 12.5)),
                  style: TextButton.styleFrom(
                    foregroundColor: widget.accent,
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                    minimumSize: const Size(0, 28),
                    tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  ),
                ),
              ],
            ],
          ),
        ),
      );
    }

    return LayoutBuilder(
      builder: (context, constraints) {
        final viewport = constraints.maxHeight;
        final pad = ((viewport - _itemHeight) / 2).clamp(0.0, 420.0).toDouble();
        final narrow = constraints.maxWidth < 460;
        final curSize = (narrow ? 21.0 : 28.0) * widget.scale;
        final otherSize = (narrow ? 14.2 : 16.5) * (0.7 + 0.3 * widget.scale);
        return Stack(
          children: [
            NotificationListener<ScrollNotification>(
              onNotification: (n) {
                if (n is UserScrollNotification) {
                  if (n.direction != ScrollDirection.idle) _onUserScroll();
                }
                return false;
              },
              child: ShaderMask(
                blendMode: BlendMode.dstIn,
                shaderCallback: (rect) => const LinearGradient(
                  begin: Alignment.topCenter,
                  end: Alignment.bottomCenter,
                  colors: [
                    Colors.transparent,
                    Colors.white,
                    Colors.white,
                    Colors.transparent,
                  ],
                  stops: [0.0, 0.10, 0.90, 1.0],
                ).createShader(rect),
                child: ListView.builder(
                  controller: _controller,
                  physics: const BouncingScrollPhysics(),
                  padding: EdgeInsets.symmetric(vertical: pad),
                  itemExtent: _itemHeight,
                  itemCount: widget.lyrics.length,
                  itemBuilder: (context, index) {
                    final line = widget.lyrics[index];
                    final current = index == widget.currentIndex;
                    final dist = (index - widget.currentIndex).abs();
                    final alpha = current ? 1.0 : (0.62 - dist * 0.075).clamp(0.16, 0.62);
                    final highlight = current ? widget.color : fade(AppColors.soft, alpha);
                    return GestureDetector(
                      behavior: HitTestBehavior.opaque,
                      onTap: widget.onSeek == null ? null : () => widget.onSeek!(line.time),
                      child: Align(
                        alignment: Alignment.centerLeft,
                        child: Padding(
                          padding: const EdgeInsets.only(left: 8, right: 8),
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                line.text,
                                maxLines: 2,
                                overflow: TextOverflow.ellipsis,
                                style: TextStyle(
                                  fontSize: current ? curSize : otherSize,
                                  fontWeight: current ? FontWeight.w800 : FontWeight.w500,
                                  color: highlight,
                                  height: 1.2,
                                  letterSpacing: current ? 0.2 : 0,
                                  shadows: current
                                      ? [
                                          Shadow(
                                            color: fade(
                                              widget.accent,
                                              (0.34 * widget.glow).clamp(0.0, 0.8),
                                            ),
                                            blurRadius: 18 * widget.glow,
                                          ),
                                        ]
                                      : null,
                                ),
                              ),
                              if (widget.showTranslation &&
                                  line.translation != null &&
                                  line.translation!.trim().isNotEmpty) ...[
                                SizedBox(height: current ? 5 : 2),
                                Text(
                                  line.translation!,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    fontSize: current ? (narrow ? 11.5 : 13.0) : 10.5,
                                    fontWeight: current ? FontWeight.w600 : FontWeight.w400,
                                    color: current ? AppColors.soft : fade(AppColors.dim, alpha),
                                    height: 1.2,
                                  ),
                                ),
                              ],
                            ],
                          ),
                        ),
                      ),
                    );
                  },
                ),
              ),
            ),
            if (widget.onToggleTranslation != null)
              Positioned(
                right: 4,
                top: 4,
                child: Tooltip(
                  message: widget.showTranslation ? '切换为单语歌词' : '切换为双语歌词',
                  child: Material(
                    color: fade(Colors.black, 0.28),
                    borderRadius: BorderRadius.circular(14),
                    child: InkWell(
                      borderRadius: BorderRadius.circular(14),
                      onTap: widget.onToggleTranslation,
                      child: Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 4),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Icon(
                              Icons.translate_rounded,
                              size: 13,
                              color: widget.showTranslation ? widget.accent : AppColors.dim,
                            ),
                            const SizedBox(width: 4),
                            Text(
                              widget.showTranslation ? '双语' : '单语',
                              style: TextStyle(
                                fontSize: 11,
                                fontWeight: FontWeight.w600,
                                color: widget.showTranslation
                                    ? AppColors.soft
                                    : AppColors.dim,
                              ),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
              ),
            if (_userScrolled)
              Positioned(
                right: 8,
                bottom: 10,
                child: Material(
                  color: fade(AppColors.card2, 0.92),
                  borderRadius: BorderRadius.circular(18),
                  elevation: 3,
                  child: InkWell(
                    borderRadius: BorderRadius.circular(18),
                    onTap: _jumpToCurrent,
                    child: Container(
                      padding: const EdgeInsets.symmetric(horizontal: 11, vertical: 7),
                      decoration: BoxDecoration(
                        borderRadius: BorderRadius.circular(18),
                        border: Border.all(color: fade(widget.accent, 0.4)),
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(Icons.my_location_rounded, size: 14, color: widget.accent),
                          const SizedBox(width: 5),
                          Text(
                            '回到当前句',
                            style: TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w600,
                              color: widget.accent,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
          ],
        );
      },
    );
  }
}