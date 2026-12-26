import 'package:flutter/material.dart';

import '../core/models.dart';
import '../theme.dart';

/// 平滑滚动歌词面板：当前句高亮放大，前后句淡出，译文跟随当前句移动。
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
  static const double _itemHeight = 84;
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
    // 列表上下各有 (viewport - itemHeight)/2 的留白，因此第 idx 句居中对应偏移 idx * itemHeight。
    final target = (idx * _itemHeight)
        .clamp(0.0, position.maxScrollExtent)
        .toDouble();
    if ((position.pixels - target).abs() < 0.5) return;
    _controller.animateTo(
      target,
      duration: const Duration(milliseconds: 460),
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
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (widget.loading)
              const SizedBox(
                width: 20,
                height: 20,
                child: CircularProgressIndicator(strokeWidth: 2),
              )
            else
              Icon(Icons.lyrics_outlined, size: 30, color: fade(AppColors.muted, 0.7)),
            const SizedBox(height: 10),
            Text(
              widget.loading ? '歌词加载中…' : '暂无歌词',
              textAlign: TextAlign.center,
              style: TextStyle(
                fontSize: 14.5,
                fontWeight: FontWeight.w600,
                color: fade(AppColors.text, 0.82),
              ),
            ),
            if (!widget.loading) ...[
              const SizedBox(height: 4),
              const Text(
                '纯音乐，或该歌曲暂未收录歌词',
                textAlign: TextAlign.center,
                style: TextStyle(fontSize: 12, color: AppColors.muted),
              ),
            ],
          ],
        ),
      );
    }

    return LayoutBuilder(
      builder: (context, constraints) {
        final viewport = constraints.maxHeight;
        final pad = ((viewport - _itemHeight) / 2).clamp(0.0, 400.0).toDouble();
        return ShaderMask(
          blendMode: BlendMode.dstIn,
          shaderCallback: (rect) {
            return const LinearGradient(
              begin: Alignment.topCenter,
              end: Alignment.bottomCenter,
              colors: [
                Colors.transparent,
                Colors.white,
                Colors.white,
                Colors.transparent,
              ],
              stops: [0.0, 0.14, 0.86, 1.0],
            ).createShader(rect);
          },
          child: ListView.builder(
            controller: _controller,
            physics: const BouncingScrollPhysics(),
            padding: EdgeInsets.symmetric(vertical: pad),
            itemExtent: _itemHeight,
            itemCount: widget.lyrics.length,
            itemBuilder: (context, index) {
              final line = widget.lyrics[index];
              final current = index == widget.currentIndex;
              final accent = widget.accent;
              final textColor = current
                  ? accent
                  : fade(AppColors.text, index < widget.currentIndex ? 0.42 : 0.66);
              return GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: widget.onSeek == null ? null : () => widget.onSeek!(line.time),
                child: Center(
                  child: Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 14),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        AnimatedDefaultTextStyle(
                          duration: const Duration(milliseconds: 280),
                          curve: Curves.easeOutCubic,
                          style: TextStyle(
                            fontSize: current
                                ? 18.5 * widget.scale
                                : 13.6 * (0.55 + 0.45 * widget.scale),
                            fontWeight: current ? FontWeight.w800 : FontWeight.w500,
                            color: textColor,
                            height: 1.28,
                            letterSpacing: current ? 0.2 : 0,
                            shadows: current
                                ? [
                                    Shadow(
                                      color: fade(accent, (0.45 * widget.glow).clamp(0.0, 0.95)),
                                      blurRadius: 16 * widget.glow,
                                    ),
                                  ]
                                : null,
                          ),
                          child: Text(
                            line.text,
                            textAlign: TextAlign.center,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ),
                        if (widget.showTranslation && line.translation != null) ...[
                          const SizedBox(height: 3),
                          AnimatedOpacity(
                            duration: const Duration(milliseconds: 280),
                            opacity: current ? 0.92 : 0.34,
                            child: Text(
                              line.translation!,
                              textAlign: TextAlign.center,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: TextStyle(
                                fontSize: current
                                    ? 12.2 * (0.75 + 0.25 * widget.scale)
                                    : 10.8,
                                fontWeight: current ? FontWeight.w600 : FontWeight.w400,
                                color: current
                                    ? Color.lerp(accent, Colors.white, 0.55)
                                    : AppColors.muted,
                                height: 1.2,
                              ),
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