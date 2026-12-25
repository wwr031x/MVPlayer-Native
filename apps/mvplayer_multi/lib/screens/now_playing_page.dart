import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../core/platforms.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/lyric_panel.dart';
import '../widgets/visualizers.dart';
import 'queue_sheet.dart';

/// 打开全屏播放页（淡入 + 轻微上移过渡）。
void openNowPlayingPage(BuildContext context) {
  Navigator.of(context).push(fadeSlideRoute(const NowPlayingPage()));
}

/// 全屏播放页：封面主色调驱动背景光晕与三种可视化模式，歌词平滑滚动。
class NowPlayingPage extends StatefulWidget {
  const NowPlayingPage({super.key});

  @override
  State<NowPlayingPage> createState() => _NowPlayingPageState();
}

class _NowPlayingPageState extends State<NowPlayingPage>
    with SingleTickerProviderStateMixin {
  late final Ticker _ticker;
  final ValueNotifier<double> _beat = ValueNotifier(0.06);
  final ValueNotifier<double> _phase = ValueNotifier(0.0);
  Duration _lastElapsed = Duration.zero;
  double _smoothMs = 0;
  int _lastStreamMs = 0;
  String _lastSongKey = '';
  AppState? _app;
  double? _dragMs;

  @override
  void initState() {
    super.initState();
    _ticker = createTicker(_onTick)..start();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _app = AppScope.read(context);
  }

  void _onTick(Duration elapsed) {
    final dt = elapsed - _lastElapsed;
    _lastElapsed = elapsed;
    final rawMs = dt.inMicroseconds / 1000.0;
    if (rawMs <= 0) return;
    final dtMs = rawMs.clamp(0.0, 48.0);
    final sec = dtMs / 1000.0;
    _phase.value = (_phase.value + sec / 9.0) % 1.0;

    final app = _app;
    if (app == null) return;
    final songKey = app.current?.key ?? '';
    if (songKey != _lastSongKey) {
      _lastSongKey = songKey;
      _smoothMs = 0;
      _lastStreamMs = 0;
      _beat.value = 0.06;
    }
    if (app.playing) {
      final streamMs = app.position.inMilliseconds;
      if ((streamMs - _smoothMs).abs() > 650 || streamMs < _lastStreamMs - 250) {
        _smoothMs = streamMs.toDouble();
      } else {
        _smoothMs += dtMs;
      }
      _lastStreamMs = streamMs;
      const beatLen = 500.0;
      final frac = (_smoothMs % beatLen) / beatLen;
      final pulse = math.pow(1 - frac, 2.4).toDouble();
      final target = 0.16 + 0.84 * pulse;
      _beat.value = _beat.value * 0.5 + target * 0.5;
    } else {
      _beat.value += (0.06 - _beat.value) * 0.08;
    }
  }

  @override
  void dispose() {
    _ticker.dispose();
    _beat.dispose();
    _phase.dispose();
    super.dispose();
  }

  void _openQueue(BuildContext context) {
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      backgroundColor: Colors.transparent,
      builder: (_) => const QueueSheet(),
    );
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final song = app.current;
    return Scaffold(
      backgroundColor: AppColors.bg,
      body: NeonBackground(
        child: SafeArea(
          child: song == null
              ? _buildEmpty(context, app)
              : LayoutBuilder(
                  builder: (context, constraints) {
                    final wide = constraints.maxWidth >= 760 ||
                        (constraints.maxWidth > constraints.maxHeight &&
                            constraints.maxWidth >= 560);
                    final compactH = constraints.maxHeight < 520;
                    return wide
                        ? _buildWide(context, app, song, compactH)
                        : _buildNarrow(context, app, song, compactH);
                  },
                ),
        ),
      ),
    );
  }

  Widget _buildEmpty(BuildContext context, AppState app) {
    return Column(
      children: [
        _topBar(context, app, null),
        Expanded(
          child: EmptyState(
            icon: Icons.music_note_rounded,
            title: '还没有正在播放的歌曲',
            subtitle: '先播放内置演示音轨，或者去搜索页挑一首喜欢的歌',
            action: GradientButton(
              label: '播放演示音轨',
              icon: Icons.play_arrow_rounded,
              onTap: () => app.playSingle(DemoPlatform.demoSong),
            ),
          ),
        ),
      ],
    );
  }

  Widget _topBar(BuildContext context, AppState app, Song? song) {
    final fav = song != null && app.isFavorite(song);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      child: Row(
        children: [
          IconButton(
            tooltip: '返回',
            onPressed: () => Navigator.of(context).maybePop(),
            icon: const Icon(Icons.keyboard_arrow_down_rounded, size: 30),
          ),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                const Text(
                  '正在播放',
                  style: TextStyle(fontSize: 15, fontWeight: FontWeight.w800),
                ),
                Text(
                  song == null
                      ? 'MVPlayer'
                      : '${song.source.label} · 队列 ${app.queue.length} 首 · ${app.playMode.label}',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 10.5, color: AppColors.muted),
                ),
              ],
            ),
          ),
          if (song != null)
            IconButton(
              tooltip: fav ? '取消收藏' : '收藏',
              onPressed: () => app.toggleFavorite(song),
              icon: Icon(
                fav ? Icons.favorite_rounded : Icons.favorite_border_rounded,
                color: fav ? AppColors.pink : AppColors.text,
              ),
            ),
          _QueueButton(app: app, onTap: () => _openQueue(context)),
        ],
      ),
    );
  }

  Widget _songHeader(Song song, {double padH = 16}) {
    final also = song.alsoOn.isEmpty
        ? ''
        : '同时上架 ${song.alsoOn.map((e) => e.shortLabel).join('/')}';
    return Padding(
      padding: EdgeInsets.symmetric(horizontal: padH, vertical: 2),
      child: Row(
        children: [
          CoverArt(song: song, size: 54, radius: 14),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  song.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w800),
                ),
                const SizedBox(height: 2),
                Text(
                  song.artist,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 12.5, color: AppColors.muted),
                ),
                const SizedBox(height: 5),
                Row(
                  children: [
                    SourcePill(song.source, mini: true),
                    if (song.vip) ...[
                      const SizedBox(width: 5),
                      const TagPill('VIP', color: AppColors.amber),
                    ],
                    if (also.isNotEmpty) ...[
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          also,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(fontSize: 10, color: AppColors.muted),
                        ),
                      ),
                    ],
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _modeChips(AppState app, Color accent) {
    return Wrap(
      spacing: 6,
      runSpacing: 6,
      children: VisualMode.values.map((m) {
        final selected = app.visualMode == m;
        return Material(
          color: selected ? fade(accent, 0.16) : fade(Colors.white, 0.04),
          borderRadius: BorderRadius.circular(10),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            onTap: () => app.setVisualMode(m),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 6),
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(10),
                border: Border.all(
                  color: selected ? fade(accent, 0.55) : AppColors.line,
                ),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(
                    m.icon,
                    size: 13,
                    color: selected ? accent : AppColors.muted,
                  ),
                  const SizedBox(width: 4),
                  Text(
                    m.label,
                    style: TextStyle(
                      fontSize: 11.5,
                      fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                      color: selected ? accent : AppColors.muted,
                    ),
                  ),
                ],
              ),
            ),
          ),
        );
      }).toList(),
    );
  }

  Widget _visualizer(AppState app, Song song) {
    return VisualizerPanel(
      mode: app.visualMode,
      beat: _beat,
      phase: _phase,
      accent: app.accentNotifier,
      song: song,
      playing: app.playing,
    );
  }

  Widget _lyricsArea(AppState app, Song song) {
    final panel = LyricPanel(
      lyrics: app.lyrics,
      currentIndex: app.currentLyricIndex,
      accent: app.accentColor,
      showTranslation: app.showTranslation,
      loading: app.lyricsLoading,
      songKey: song.key,
      onSeek: app.seek,
    );
    if (app.loadError == null) return panel;
    return Column(
      children: [
        GlassCard(
          accent: AppColors.amber,
          radius: 14,
          padding: const EdgeInsets.fromLTRB(10, 4, 4, 4),
          child: Row(
            children: [
              const Icon(Icons.error_outline_rounded, size: 17, color: AppColors.amber),
              const SizedBox(width: 7),
              Expanded(
                child: Text(
                  app.loadError!,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 11.5, color: AppColors.text),
                ),
              ),
              TextButton(
                onPressed: app.togglePlay,
                style: TextButton.styleFrom(
                  foregroundColor: AppColors.amber,
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                child: const Text('重试', style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700)),
              ),
            ],
          ),
        ),
        const SizedBox(height: 4),
        Expanded(child: panel),
      ],
    );
  }

  Widget _visualChipsRow(AppState app, Color accent) {
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 16),
      child: Align(
        alignment: Alignment.centerLeft,
        child: _modeChips(app, accent),
      ),
    );
  }

  Widget _buildNarrow(BuildContext context, AppState app, Song song, bool compact) {
    final accent = app.accentColor;
    final screenH = MediaQuery.sizeOf(context).height;
    final vh = (screenH * 0.235).clamp(130.0, 230.0).toDouble();
    return Column(
      children: [
        _topBar(context, app, song),
        _songHeader(song),
        const SizedBox(height: 6),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: SizedBox(height: vh, child: _visualizer(app, song)),
        ),
        const SizedBox(height: 8),
        _visualChipsRow(app, accent),
        const SizedBox(height: 2),
        Expanded(
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8),
            child: _lyricsArea(app, song),
          ),
        ),
        _seekBar(app, accent),
        _controls(context, app, accent, compact: compact),
      ],
    );
  }

  Widget _buildWide(BuildContext context, AppState app, Song song, bool compact) {
    final accent = app.accentColor;
    final padH = compact ? 18.0 : 28.0;
    return Column(
      children: [
        Padding(
          padding: EdgeInsets.symmetric(horizontal: math.max(padH - 8, 0)),
          child: _topBar(context, app, song),
        ),
        Expanded(
          child: Padding(
            padding: EdgeInsets.fromLTRB(padH, 2, padH, 0),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Expanded(
                  flex: 5,
                  child: Column(
                    children: [
                      _songHeader(song, padH: 0),
                      const SizedBox(height: 10),
                      Expanded(child: _visualizer(app, song)),
                      const SizedBox(height: 8),
                      Align(
                        alignment: Alignment.centerLeft,
                        child: _modeChips(app, accent),
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: 24),
                Expanded(
                  flex: 6,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Padding(
                        padding: EdgeInsets.only(left: 8, bottom: 2),
                        child: Text(
                          '歌词',
                          style: TextStyle(
                            fontSize: 13,
                            fontWeight: FontWeight.w700,
                            color: AppColors.muted,
                          ),
                        ),
                      ),
                      Expanded(child: _lyricsArea(app, song)),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
        _seekBar(app, accent),
        _controls(context, app, accent, compact: compact),
      ],
    );
  }

  Widget _seekBar(AppState app, Color accent) {
    return ValueListenableBuilder<Duration>(
      valueListenable: app.positionNotifier,
      builder: (context, pos, _) {
        final durMs = app.duration.inMilliseconds > 0
            ? app.duration.inMilliseconds.toDouble()
            : 1000.0;
        final raw = _dragMs ?? pos.inMilliseconds.toDouble();
        final value = raw.clamp(0.0, durMs).toDouble();
        return Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: Row(
            children: [
              SizedBox(
                width: 40,
                child: Text(
                  fmtDuration(Duration(milliseconds: value.round())),
                  style: const TextStyle(fontSize: 11, color: AppColors.muted),
                ),
              ),
              Expanded(
                child: SliderTheme(
                  data: SliderTheme.of(context).copyWith(
                    activeTrackColor: accent,
                    overlayColor: fade(accent, 0.18),
                  ),
                  child: Slider(
                    value: value,
                    max: durMs,
                    onChangeStart: (v) => setState(() => _dragMs = v),
                    onChanged: (v) => setState(() => _dragMs = v),
                    onChangeEnd: (v) {
                      setState(() => _dragMs = null);
                      app.seek(Duration(milliseconds: v.round()));
                    },
                  ),
                ),
              ),
              SizedBox(
                width: 40,
                child: Text(
                  fmtDuration(app.duration),
                  textAlign: TextAlign.right,
                  style: const TextStyle(fontSize: 11, color: AppColors.muted),
                ),
              ),
            ],
          ),
        );
      },
    );
  }

  Widget _controls(BuildContext context, AppState app, Color accent, {bool compact = false}) {
    final playSize = compact ? 48.0 : 62.0;
    return Padding(
      padding: EdgeInsets.fromLTRB(10, 0, 10, compact ? 4 : 10),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceEvenly,
        children: [
          _IconLabelButton(
            icon: app.playMode.icon,
            label: app.playMode.label,
            color: accent,
            tooltip: '切换播放模式（当前：${app.playMode.label}）',
            onTap: app.cyclePlayMode,
          ),
          IconButton(
            tooltip: '上一首',
            onPressed: () => app.previous(),
            iconSize: compact ? 26 : 30,
            icon: const Icon(Icons.skip_previous_rounded),
          ),
          _PlayButton(app: app, accent: accent, size: playSize),
          IconButton(
            tooltip: '下一首',
            onPressed: () => app.next(),
            iconSize: compact ? 26 : 30,
            icon: const Icon(Icons.skip_next_rounded),
          ),
          _QueueButton(
            app: app,
            showLabel: true,
            accent: accent,
            onTap: () => _openQueue(context),
          ),
        ],
      ),
    );
  }
}

class _PlayButton extends StatelessWidget {
  final AppState app;
  final Color accent;
  final double size;

  const _PlayButton({required this.app, required this.accent, required this.size});

  @override
  Widget build(BuildContext context) {
    final IconData icon;
    if (app.loading) {
      icon = Icons.hourglass_top_rounded;
    } else if (app.loadError != null) {
      icon = Icons.refresh_rounded;
    } else {
      icon = app.playing ? Icons.pause_rounded : Icons.play_arrow_rounded;
    }
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        gradient: kBrandGradient,
        boxShadow: [
          BoxShadow(
            color: fade(accent, 0.42),
            blurRadius: 26,
            offset: const Offset(0, 8),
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
            child: app.loading
                ? SizedBox(
                    width: size * 0.38,
                    height: size * 0.38,
                    child: const CircularProgressIndicator(
                      strokeWidth: 2.4,
                      color: Color(0xFF06101F),
                    ),
                  )
                : Icon(icon, size: size * 0.54, color: const Color(0xFF06101F)),
          ),
        ),
      ),
    );
  }
}

class _QueueButton extends StatelessWidget {
  final AppState app;
  final VoidCallback onTap;
  final bool showLabel;
  final Color? accent;

  const _QueueButton({
    required this.app,
    required this.onTap,
    this.showLabel = false,
    this.accent,
  });

  @override
  Widget build(BuildContext context) {
    final count = app.queue.length;
    final color = accent ?? AppColors.text;
    final icon = Stack(
      clipBehavior: Clip.none,
      children: [
        Icon(Icons.queue_music_rounded, color: color, size: showLabel ? 23 : 24),
        if (count > 0)
          Positioned(
            right: -6,
            top: -5,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 1),
              decoration: BoxDecoration(
                color: accent ?? AppColors.cyan,
                borderRadius: BorderRadius.circular(8),
              ),
              child: Text(
                count > 99 ? '99+' : '$count',
                style: const TextStyle(
                  fontSize: 8.5,
                  fontWeight: FontWeight.w800,
                  color: Color(0xFF06101F),
                  height: 1.2,
                ),
              ),
            ),
          ),
      ],
    );
    if (!showLabel) {
      return IconButton(
        tooltip: '播放队列',
        onPressed: onTap,
        icon: icon,
      );
    }
    return InkWell(
      borderRadius: BorderRadius.circular(12),
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            icon,
            const SizedBox(height: 3),
            Text(
              '队列',
              style: TextStyle(
                fontSize: 9.5,
                color: color,
                fontWeight: FontWeight.w600,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _IconLabelButton extends StatelessWidget {
  final IconData icon;
  final String label;
  final Color color;
  final String tooltip;
  final VoidCallback onTap;

  const _IconLabelButton({
    required this.icon,
    required this.label,
    required this.color,
    required this.tooltip,
    required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return Tooltip(
      message: tooltip,
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 5),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(icon, size: 23, color: color),
              const SizedBox(height: 3),
              Text(
                label,
                style: TextStyle(
                  fontSize: 9.5,
                  fontWeight: FontWeight.w700,
                  color: color,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}