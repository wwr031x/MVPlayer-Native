import 'package:flutter/material.dart';

import '../core/models.dart';
import '../theme.dart';

/// Windows 同款左对齐歌词：当前句白色加粗放大，上下句随距离渐隐，译文跟随当前句。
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
      if (_controller.hasClients) _controller.jumpTo(0);
    }
    WidgetsBinding.instance.addPostFrameCallback((_) => _autoScroll());
  }

  void _autoScroll() {
    if (!mounted || !_controller.hasClients) return;
    final idx = widget.currentIndex;
    if (idx < 0 || idx >= widget.lyrics.length) return;
    if (idx == _lastScrolledIndex) return;
    _lastScrolledIndex = idx;
    final position = _controller.position;
    final target = (idx * _itemHeight).clamp(0.0, position.maxScrollExtent).toDouble();
    if ((position.pixels - target).abs() < 0.5) return;
    _controller.animateTo(
      target,
      duration: const Duration(milliseconds: 420),
      curve: Curves.easeOutCubic,
    );
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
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
              else
                const Icon(Icons.lyrics_outlined, size: 18, color: AppColors.faint),
              const SizedBox(width: 8),
              Text(
                widget.loading ? '歌词加载中…' : '暂无歌词',
                style: const TextStyle(fontSize: 14, color: AppColors.muted),
              ),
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
        return ShaderMask(
          blendMode: BlendMode.dstIn,
          shaderCallback: (rect) => const LinearGradient(
            begin: Alignment.topCenter,
            end: Alignment.bottomCenter,
            colors: [Colors.transparent, Colors.white, Colors.white, Colors.transparent],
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
                            color: current
                                ? Colors.white
                                : fade(AppColors.soft, alpha),
                            height: 1.2,
                            letterSpacing: current ? 0.2 : 0,
                            shadows: current
                                ? [
                                    Shadow(
                                      color: fade(widget.accent, (0.34 * widget.glow).clamp(0.0, 0.8)),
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
        );
      },
    );
  }
}