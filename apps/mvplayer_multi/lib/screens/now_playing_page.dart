import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/lyric_panel.dart';
import '../widgets/mini_player.dart';
import '../widgets/top_bar.dart';
import '../widgets/visualizers.dart';
import 'plugin_center_page.dart';
import 'queue_sheet.dart';

/// 打开全屏播放页（淡入 + 轻微上移过渡）。
void openNowPlayingPage(BuildContext context) {
  Navigator.of(context).push(fadeSlideRoute(const NowPlayingPage()));
}

/// Windows 同款播放页：左侧三张斜放封面 + 歌名歌手，右侧左对齐大字歌词，
/// 底部悬浮播放胶囊；顶栏保持一致，可切换到可视化舞台。
class NowPlayingPage extends StatefulWidget {
  const NowPlayingPage({super.key});

  @override
  State<NowPlayingPage> createState() => _NowPlayingPageState();
}

class _NowPlayingPageState extends State<NowPlayingPage> with SingleTickerProviderStateMixin {
  late final Ticker _ticker;
  final ValueNotifier<double> _beat = ValueNotifier(0.08);
  final ValueNotifier<double> _phase = ValueNotifier(0.0);
  bool _showVisual = false;
  Duration _lastTick = Duration.zero;

  @override
  void initState() {
    super.initState();
    _ticker = createTicker(_onTick)..start();
  }

  void _onTick(Duration elapsed) {
    if (!_showVisual) {
      _lastTick = elapsed;
      return;
    }
    final dtMs = (elapsed - _lastTick).inMicroseconds / 1000.0;
    if (dtMs < 32) return;
    _lastTick = elapsed;
    final t = elapsed.inMilliseconds / 1000.0;
    _phase.value = (t / 9.0) % 1.0;
    final app = AppScope.read(context);
    _beat.value = app.playing ? 0.10 + 0.20 * math.pow(math.sin(t * math.pi * 1.7).abs(), 2).toDouble() : 0.06;
  }

  @override
  void dispose() {
    _ticker.dispose();
    _beat.dispose();
    _phase.dispose();
    super.dispose();
  }

  void _backToTab(int index) {
    final app = AppScope.read(context);
    Navigator.of(context).maybePop();
    WidgetsBinding.instance.addPostFrameCallback((_) => app.openShellTab(index));
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final song = app.current;
    final accent = app.accentColor;
    return Scaffold(
      backgroundColor: AppColors.bg,
      body: Stack(
        fit: StackFit.expand,
        children: [
          AppBackground(coverUrl: song?.coverUrl, accent: accent, child: const SizedBox.shrink()),
          SafeArea(
            bottom: false,
            child: Column(
              children: [
                WindowsTopBar(
                  activeTab: -1,
                  onOpenTab: _backToTab,
                  onQueue: () => showQueuePanel(context),
                  onAvatar: () => _backToTab(3),
                  onPlugins: () => Navigator.of(context).push(
                    fadeSlideRoute(const PluginCenterPage()),
                  ),
                  lyricsActive: !_showVisual,
                  onLyricsToggle: () => setState(() => _showVisual = false),
                ),
                Expanded(
                  child: song == null
                      ? const EmptyState(
                          icon: Icons.music_note_rounded,
                          title: '还没有正在播放的歌曲',
                          subtitle: '回到首页挑一首歌开始播放',
                        )
                      : _showVisual
                          ? _buildVisual(app, accent)
                          : _buildStage(app, song, accent),
                ),
                const MiniPlayer(),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildVisual(AppState app, Color accent) {
    const modes = VisualMode.values;
    final idx = modes.indexOf(app.visualMode);
    final next = modes[(idx + 1) % modes.length];
    return Stack(
      fit: StackFit.expand,
      children: [
        VisualizerPanel(
          mode: app.visualMode,
          beat: _beat,
          phase: _phase,
          accent: app.accentNotifier,
          song: app.current,
          playing: app.playing,
        ),
        Positioned(
          left: 18,
          top: 14,
          child: Row(
            children: [
              WinIconButton(
                icon: Icons.arrow_back_rounded,
                tooltip: '返回歌词舞台',
                onTap: () => setState(() => _showVisual = false),
              ),
              const SizedBox(width: 6),
              GhostButton(
                label: '${app.visualMode.label} · 切换',
                icon: Icons.auto_awesome_rounded,
                onTap: () => app.setVisualMode(next),
              ),
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildStage(AppState app, Song song, Color accent) {
    return LayoutBuilder(
      builder: (context, constraints) {
        final wide = constraints.maxWidth >= 760;
        if (wide && constraints.maxHeight < 440) {
          // 横屏手机 / 矮窗口：三段封面缩小并收进左侧，右侧只留歌词区，避免纵向溢出。
          final cover = (constraints.maxHeight * 0.44).clamp(56.0, 104.0);
          return Padding(
            padding: const EdgeInsets.fromLTRB(22, 4, 20, 2),
            child: Row(
              children: [
                SizedBox(
                  width: cover * 1.5,
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      _CoverStage(song: song, accent: accent, mainSize: cover),
                      const SizedBox(height: 6),
                      Text(
                        song.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        textAlign: TextAlign.center,
                        style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w700),
                      ),
                      const SizedBox(height: 2),
                      Text(
                        song.artist,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        textAlign: TextAlign.center,
                        style: const TextStyle(fontSize: 11, color: AppColors.soft),
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: 16),
                Expanded(child: _lyricColumn(app, accent, compact: true)),
              ],
            ),
          );
        }
        if (wide) {
          return Padding(
            padding: const EdgeInsets.fromLTRB(46, 10, 40, 6),
            child: Row(
              children: [
                SizedBox(
                  width: math.min(330, constraints.maxWidth * 0.36),
                  child: _leftColumn(app, song, accent, mainCover: 188, titleSize: 26),
                ),
                const SizedBox(width: 20),
                Expanded(
                  child: LayoutBuilder(
                    builder: (context, box) => Align(
                      alignment: Alignment.centerLeft,
                      child: SizedBox(
                        width: math.min(640, box.maxWidth),
                        height: box.maxHeight,
                        child: _lyricColumn(app, accent, compact: false),
                      ),
                    ),
                  ),
                ),
              ],
            ),
          );
        }
        final tiny = constraints.maxHeight < 420;
        return Column(
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 10, 12, 2),
              child: Row(
                children: [
                  _CoverStage(
                    song: song,
                    accent: accent,
                    mainSize: tiny ? 64 : 88,
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          song.title,
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                          style: TextStyle(
                            fontSize: tiny ? 16 : 18.5,
                            fontWeight: FontWeight.w800,
                            height: 1.18,
                          ),
                        ),
                        const SizedBox(height: 4),
                        Text(
                          song.artist,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(fontSize: 12, color: AppColors.soft),
                        ),
                        const SizedBox(height: 6),
                        Row(
                          children: [
                            SourcePill(song.source),
                            if (song.vip) ...[
                              const SizedBox(width: 5),
                              const TagPill('VIP', color: AppColors.amber),
                            ],
                          ],
                        ),
                      ],
                    ),
                  ),
                  Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      WinIconButton(
                        icon: app.isFavorite(song)
                            ? Icons.favorite_rounded
                            : Icons.favorite_border_rounded,
                        tooltip: app.isFavorite(song) ? '取消喜欢' : '加入我喜欢',
                        color: app.isFavorite(song) ? AppColors.gold : AppColors.soft,
                        onTap: () => app.toggleFavorite(song),
                      ),
                      WinIconButton(
                        icon: Icons.auto_awesome_rounded,
                        tooltip: '可视化',
                        onTap: () => setState(() => _showVisual = true),
                      ),
                    ],
                  ),
                ],
              ),
            ),
            Expanded(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(16, 0, 14, 0),
                child: _lyricColumn(app, accent, compact: true),
              ),
            ),
          ],
        );
      },
    );
  }

  Widget _leftColumn(AppState app, Song song, Color accent,
      {required double mainCover, required double titleSize}) {
    return Column(
      mainAxisAlignment: MainAxisAlignment.center,
      children: [
        SizedBox(
          height: mainCover * 1.22,
          child: Center(child: _CoverStage(song: song, accent: accent, mainSize: mainCover)),
        ),
        const SizedBox(height: 18),
        Text(
          song.title,
          textAlign: TextAlign.center,
          maxLines: 2,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(fontSize: titleSize, fontWeight: FontWeight.w800, height: 1.16),
        ),
        const SizedBox(height: 8),
        Text(
          song.artist,
          textAlign: TextAlign.center,
          maxLines: 2,
          overflow: TextOverflow.ellipsis,
          style: const TextStyle(fontSize: 13.5, color: AppColors.soft),
        ),
        if (song.album.trim().isNotEmpty) ...[
          const SizedBox(height: 4),
          Text(
            song.album,
            textAlign: TextAlign.center,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(fontSize: 11.5, color: AppColors.dim),
          ),
        ],
        const SizedBox(height: 16),
        Wrap(
          alignment: WrapAlignment.center,
          spacing: 8,
          runSpacing: 8,
          children: [
            SourcePill(song.source),
            if (song.vip) const TagPill('VIP', color: AppColors.amber),
            GhostButton(
              label: '可视化',
              icon: Icons.auto_awesome_rounded,
              onTap: () => setState(() => _showVisual = true),
            ),
          ],
        ),
      ],
    );
  }

  Widget _lyricColumn(AppState app, Color accent, {required bool compact}) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (!compact)
          Padding(
            padding: const EdgeInsets.only(bottom: 4),
            child: Row(
              children: [
                const Text(
                  '歌词',
                  style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w700, color: AppColors.soft),
                ),
                const Spacer(),
                WinIconButton(
                  icon: Icons.translate_rounded,
                  tooltip: app.showTranslation ? '隐藏翻译' : '显示翻译',
                  active: app.showTranslation,
                  onTap: () => app.setShowTranslation(!app.showTranslation),
                ),
              ],
            ),
          ),
        Expanded(
          child: Stack(
            children: [
              LyricPanel(
                lyrics: app.lyrics,
                currentIndex: app.currentLyricIndex,
                accent: accent,
                showTranslation: app.showTranslation,
                loading: app.loading,
                songKey: app.current?.key ?? '',
                onSeek: app.seek,
                scale: compact ? 0.95 : 1.0,
              ),
              if (compact)
                Positioned(
                  right: 0,
                  top: 4,
                  child: WinIconButton(
                    icon: Icons.translate_rounded,
                    tooltip: app.showTranslation ? '隐藏翻译' : '显示翻译',
                    active: app.showTranslation,
                    size: 30,
                    onTap: () => app.setShowTranslation(!app.showTranslation),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }
}

/// 三张斜放封面卡：主封面居中，两侧彩色封面探出并微旋转。
class _CoverStage extends StatelessWidget {
  final Song song;
  final Color accent;
  final double mainSize;

  const _CoverStage({required this.song, required this.accent, required this.mainSize});

  @override
  Widget build(BuildContext context) {
    final side = mainSize * 0.78;
    return SizedBox(
      width: mainSize * 1.52,
      height: mainSize * 1.2,
      child: Stack(
        alignment: Alignment.center,
        clipBehavior: Clip.none,
        children: [
          Positioned(
            left: 0,
            child: Transform.translate(
              offset: Offset(-mainSize * 0.05, mainSize * 0.08),
              child: Transform.rotate(
                angle: -0.17,
                child: Opacity(
                  opacity: 0.58,
                  child: CoverArt(song: song, size: side, radius: 16),
                ),
              ),
            ),
          ),
          Positioned(
            right: 0,
            child: Transform.translate(
              offset: Offset(mainSize * 0.05, mainSize * 0.08),
              child: Transform.rotate(
                angle: 0.17,
                child: Opacity(
                  opacity: 0.58,
                  child: CoverArt(song: song, size: side, radius: 16),
                ),
              ),
            ),
          ),
          Container(
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(mainSize * 0.12),
              boxShadow: [
                BoxShadow(
                  color: fade(accent, 0.34),
                  blurRadius: mainSize * 0.34,
                  spreadRadius: 2,
                ),
                BoxShadow(
                  color: fade(Colors.black, 0.55),
                  blurRadius: 24,
                  offset: Offset(0, mainSize * 0.08),
                ),
              ],
            ),
            child: CoverArt(song: song, size: mainSize, radius: mainSize * 0.115),
          ),
        ],
      ),
    );
  }
}