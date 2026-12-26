import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../screens/now_playing_page.dart';
import '../theme.dart';
import 'common.dart';

/// Windows 同款悬浮播放胶囊：进度条悬浮在胶囊上方 8px，胶囊内左侧封面歌名、
/// 中间上一首/播放/下一首、右侧播放模式 / 喜欢 / 音量。窄屏自动收起音量与模式。
class MiniPlayer extends StatefulWidget {
  const MiniPlayer({super.key});

  @override
  State<MiniPlayer> createState() => _MiniPlayerState();
}

class _MiniPlayerState extends State<MiniPlayer> {
  double? _dragMs;

  void _openNowPlaying(BuildContext context) {
    final app = AppScope.read(context);
    if (app.current == null) return;
    Navigator.of(context).push(fadeSlideRoute(const NowPlayingPage()));
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final song = app.current;
    if (song == null) return const SizedBox.shrink();
    final accent = app.accentColor;
    final screenW = MediaQuery.sizeOf(context).width;
    final wide = screenW >= 620;
    final veryWide = screenW >= 900;
    final sideMargin = wide ? 28.0 : 8.0;
    final capsuleH = wide ? 86.0 : 70.0;
    final playSize = wide ? 56.0 : 44.0;

    return Padding(
      padding: EdgeInsets.fromLTRB(sideMargin, 0, sideMargin, wide ? 16 : 10),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (app.loadError != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 6, left: 8, right: 8),
              child: Container(
                padding: const EdgeInsets.fromLTRB(11, 5, 6, 5),
                decoration: BoxDecoration(
                  color: fade(AppColors.pink, 0.14),
                  borderRadius: BorderRadius.circular(12),
                  border: Border.all(color: fade(AppColors.pink, 0.42)),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(Icons.error_outline_rounded, size: 15, color: AppColors.pink),
                    const SizedBox(width: 6),
                    Flexible(
                      child: Text(
                        '播放失败：${app.loadError}',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(fontSize: 11.5, color: AppColors.soft),
                      ),
                    ),
                    TextButton(
                      style: TextButton.styleFrom(
                        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 0),
                        minimumSize: Size.zero,
                        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                      ),
                      onPressed: () => app.retryPlayback(),
                      child: const Text('重试', style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: AppColors.pink)),
                    ),
                  ],
                ),
              ),
            ),
          ValueListenableBuilder<Duration>(
            valueListenable: app.positionNotifier,
            builder: (context, pos, __) {
              final total = app.duration.inMilliseconds;
              final durMs = total > 0 ? total : song.duration.inMilliseconds;
              final shownMs = _dragMs ?? pos.inMilliseconds.toDouble();
              final value = durMs > 0 ? (shownMs / durMs).clamp(0.0, 1.0) : 0.0;
              return Column(
                children: [
                  Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 14),
                    child: Row(
                      children: [
                        Text(
                          fmtDuration(Duration(milliseconds: shownMs.round())),
                          style: const TextStyle(
                            fontSize: 10.5,
                            color: AppColors.soft,
                            fontFeatures: [FontFeature.tabularFigures()],
                          ),
                        ),
                        const Spacer(),
                        Text(
                          fmtDuration(Duration(milliseconds: durMs)),
                          style: const TextStyle(
                            fontSize: 10.5,
                            color: AppColors.soft,
                            fontFeatures: [FontFeature.tabularFigures()],
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 4),
                  Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 14),
                    child: LayoutBuilder(
                      builder: (_, box) {
                        void seekAt(double x) {
                          if (durMs <= 0) return;
                          final ratio = (x / box.maxWidth).clamp(0.0, 1.0);
                          setState(() => _dragMs = ratio * durMs);
                        }

                        return GestureDetector(
                          behavior: HitTestBehavior.opaque,
                          onTapDown: (d) {
                            seekAt(d.localPosition.dx);
                            app.seek(Duration(milliseconds: _dragMs!.round()));
                            setState(() => _dragMs = null);
                          },
                          onHorizontalDragStart: (d) => seekAt(d.localPosition.dx),
                          onHorizontalDragUpdate: (d) => seekAt(d.localPosition.dx),
                          onHorizontalDragEnd: (_) {
                            if (_dragMs != null) {
                              app.seek(Duration(milliseconds: _dragMs!.round()));
                            }
                            setState(() => _dragMs = null);
                          },
                          child: SizedBox(
                            height: 12,
                            child: Center(
                              child: Stack(
                                clipBehavior: Clip.none,
                                children: [
                                  Container(
                                    height: 3,
                                    decoration: BoxDecoration(
                                      color: fade(Colors.white, 0.12),
                                      borderRadius: BorderRadius.circular(2),
                                    ),
                                  ),
                                  FractionallySizedBox(
                                    widthFactor: value,
                                    child: Container(
                                      height: 3,
                                      decoration: BoxDecoration(
                                        color: accent,
                                        borderRadius: BorderRadius.circular(2),
                                      ),
                                    ),
                                  ),
                                  if (_dragMs != null)
                                    Positioned(
                                      left: (box.maxWidth * value - 5).clamp(0.0, box.maxWidth - 10),
                                      top: -3.5,
                                      child: Container(
                                        width: 10,
                                        height: 10,
                                        decoration: const BoxDecoration(
                                          shape: BoxShape.circle,
                                          color: Colors.white,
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
                  const SizedBox(height: 6),
                ],
              );
            },
          ),
          Container(
            height: capsuleH,
            decoration: BoxDecoration(
              gradient: const LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [Color(0xF6171A21), Color(0xFC0E1014)],
              ),
              borderRadius: BorderRadius.circular(capsuleH / 2),
              border: Border.all(color: fade(Colors.white, 0.28), width: 1),
              boxShadow: [
                BoxShadow(
                  color: fade(Colors.black, 0.45),
                  blurRadius: 22,
                  offset: const Offset(0, 8),
                ),
              ],
            ),
            child: LayoutBuilder(
              builder: (context, box) {
                if (!wide) {
                  return _narrowCapsule(context, app, song, accent, playSize);
                }
                final leftW = math.min(340.0, math.max(120.0, box.maxWidth / 2 - 78));
                return Stack(
                  fit: StackFit.expand,
                  children: [
                    Positioned(
                      left: 0,
                      top: 0,
                      bottom: 0,
                      width: leftW,
                      child: Padding(
                        padding: const EdgeInsets.only(left: 16, right: 8),
                        child: _leftInfo(context, song, wide: true, coverSize: 54),
                      ),
                    ),
                    Center(
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          WinIconButton(
                            icon: Icons.skip_previous_rounded,
                            tooltip: '上一首',
                            size: 38,
                            color: AppColors.soft,
                            onTap: () => app.previous(),
                          ),
                          const SizedBox(width: 2),
                          _playButton(app, accent, playSize),
                          const SizedBox(width: 2),
                          WinIconButton(
                            icon: Icons.skip_next_rounded,
                            tooltip: '下一首',
                            size: 38,
                            color: AppColors.soft,
                            onTap: () => app.next(),
                          ),
                        ],
                      ),
                    ),
                    Align(
                      alignment: Alignment.centerRight,
                      child: Padding(
                        padding: const EdgeInsets.only(right: 12),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            _ModeButton(
                              app: app,
                              compact: !veryWide,
                              onTap: () => _showModeMenu(context, app),
                            ),
                            const SizedBox(width: 2),
                            WinIconButton(
                              icon: app.isFavorite(song)
                                  ? Icons.favorite_rounded
                                  : Icons.favorite_border_rounded,
                              tooltip: app.isFavorite(song) ? '取消喜欢' : '加入我喜欢',
                              size: 34,
                              color: app.isFavorite(song) ? AppColors.gold : AppColors.dim,
                              onTap: () => app.toggleFavorite(song),
                            ),
                            if (veryWide) ...[
                              const SizedBox(width: 4),
                              WinIconButton(
                                icon: app.muted || app.volume <= 0.001
                                    ? Icons.volume_off_rounded
                                    : (app.volume < 0.5
                                        ? Icons.volume_down_rounded
                                        : Icons.volume_up_rounded),
                                tooltip: app.muted ? '取消静音' : '静音',
                                size: 30,
                                color: app.muted ? AppColors.pink : AppColors.soft,
                                onTap: () => app.toggleMute(),
                              ),
                              SizedBox(
                                width: 86,
                                child: SliderTheme(
                                  data: SliderTheme.of(context).copyWith(
                                    trackHeight: 3,
                                    activeTrackColor: fade(Colors.white, 0.82),
                                    inactiveTrackColor: fade(Colors.white, 0.12),
                                    thumbColor: Colors.white,
                                    thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 4.5),
                                    overlayShape: const RoundSliderOverlayShape(overlayRadius: 12),
                                  ),
                                  child: Slider(
                                    value: (app.muted ? 0.0 : app.volume).clamp(0.0, 1.0),
                                    onChanged: (v) {
                                      if (app.muted) app.toggleMute();
                                      app.setVolume(v);
                                    },
                                  ),
                                ),
                              ),
                              const SizedBox(width: 2),
                              SizedBox(
                                width: 30,
                                child: Text(
                                  '${((app.muted ? 0 : app.volume) * 100).round()}%',
                                  style: const TextStyle(fontSize: 10, color: AppColors.dim),
                                ),
                              ),
                            ],
                          ],
                        ),
                      ),
                    ),
                  ],
                );
              },
            ),
          ),
        ],
      ),
    );
  }

  Widget _narrowCapsule(
      BuildContext context, AppState app, Song song, Color accent, double playSize) {
    return Row(
      children: [
        const SizedBox(width: 10),
        Expanded(child: _leftInfo(context, song, wide: false, coverSize: 44)),
        WinIconButton(
          icon: Icons.skip_previous_rounded,
          tooltip: '上一首',
          size: 30,
          color: AppColors.soft,
          onTap: () => app.previous(),
        ),
        const SizedBox(width: 2),
        _playButton(app, accent, playSize),
        const SizedBox(width: 2),
        WinIconButton(
          icon: Icons.skip_next_rounded,
          tooltip: '下一首',
          size: 30,
          color: AppColors.soft,
          onTap: () => app.next(),
        ),
        const SizedBox(width: 6),
      ],
    );
  }

  Widget _leftInfo(BuildContext context, Song song,
      {required bool wide, required double coverSize}) {
    return Row(
      children: [
        InkWell(
          customBorder: const CircleBorder(),
          onTap: () => _openNowPlaying(context),
          child: CoverArt(song: song, size: coverSize, radius: 12),
        ),
        SizedBox(width: wide ? 14 : 9),
        Expanded(
          child: GestureDetector(
            behavior: HitTestBehavior.opaque,
            onTap: () => _openNowPlaying(context),
            onSecondaryTapDown: (d) => showSongContextMenu(context, song, position: d.globalPosition),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Flexible(
                      child: Text(
                        song.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                          fontSize: wide ? 13.6 : 12.6,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                    ),
                    if (song.vip) ...[
                      const SizedBox(width: 5),
                      const TagPill('VIP', color: AppColors.amber),
                    ],
                  ],
                ),
                const SizedBox(height: 3),
                Text(
                  song.artist,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: wide ? 11.5 : 10.6,
                    color: AppColors.dim,
                  ),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _playButton(AppState app, Color accent, double size) {
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        color: accent,
        boxShadow: [
          BoxShadow(
            color: fade(accent, app.playing ? 0.46 : 0.22),
            blurRadius: 20,
            spreadRadius: 1,
          ),
        ],
      ),
      child: Material(
        color: Colors.transparent,
        shape: const CircleBorder(),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: app.togglePlay,
          child: Center(
            child: (app.loading || app.buffering)
                ? SizedBox(
                    width: size * 0.38,
                    height: size * 0.38,
                    child: const CircularProgressIndicator(
                      strokeWidth: 2.2,
                      color: Color(0xFF021614),
                    ),
                  )
                : Icon(
                    app.playing
                        ? Icons.pause_rounded
                        : (app.loadError != null ? Icons.refresh_rounded : Icons.play_arrow_rounded),
                    size: size * 0.56,
                    color: const Color(0xFF021614),
                  ),
          ),
        ),
      ),
    );
  }

  void _showModeMenu(BuildContext context, AppState app) {
    showModalBottomSheet<void>(
      context: context,
      backgroundColor: AppColors.card,
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(18)),
      ),
      builder: (ctx) => SafeArea(
        top: false,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(12, 12, 12, 14),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: PlayMode.values.map((mode) {
              final selected = app.playMode == mode;
              return ListTile(
                dense: true,
                leading: Icon(
                  selected ? Icons.radio_button_checked_rounded : Icons.radio_button_off_rounded,
                  size: 20,
                  color: selected ? app.accentColor : AppColors.dim,
                ),
                title: Text(
                  mode.label,
                  style: TextStyle(
                    fontSize: 13.5,
                    fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                  ),
                ),
                subtitle: Text(
                  mode.hint,
                  style: const TextStyle(fontSize: 11, color: AppColors.dim),
                ),
                onTap: () {
                  Navigator.of(ctx).pop();
                  if (!selected) {
                    while (app.playMode != mode) {
                      app.cyclePlayMode();
                    }
                  }
                },
              );
            }).toList(),
          ),
        ),
      ),
    );
  }
}

class _ModeButton extends StatelessWidget {
  final AppState app;
  final bool compact;
  final VoidCallback onTap;
  const _ModeButton({required this.app, required this.compact, required this.onTap});

  @override
  Widget build(BuildContext context) {
    final label = app.playMode.label;
    return Tooltip(
      message: '播放模式：$label（点击切换）',
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(15),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: Container(
            height: 30,
            constraints: BoxConstraints(minWidth: compact ? 38 : 72),
            padding: const EdgeInsets.symmetric(horizontal: 10),
            alignment: Alignment.center,
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(15),
              border: Border.all(color: AppColors.line),
            ),
            child: Text(
              compact ? label.substring(0, 2) : label,
              style: const TextStyle(fontSize: 11, color: AppColors.soft),
            ),
          ),
        ),
      ),
    );
  }
}