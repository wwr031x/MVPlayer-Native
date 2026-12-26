import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/platform_services.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/lyric_panel.dart';
import '../widgets/mini_player.dart';
import '../widgets/top_bar.dart';
import '../widgets/visualizers.dart';
import 'changelog_page.dart';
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
                ValueListenableBuilder<bool>(
                  valueListenable: PlatformServices.instance.fullscreen,
                  builder: (context, isFull, _) => WindowsTopBar(
                    activeTab: -1,
                    onOpenTab: _backToTab,
                    onQueue: () => showQueuePanel(context),
                    onAvatar: () => _backToTab(3),
                    onPlugins: () => Navigator.of(context).push(
                      fadeSlideRoute(const PluginCenterPage()),
                    ),
                    lyricsActive: !_showVisual,
                    onLyricsToggle: () => setState(() => _showVisual = false),
                    isFullscreen: isFull,
                    onFullscreen: () => unawaited(PlatformServices.instance.toggleFullscreen()),
                    onChangelog: () => Navigator.of(context).push(
                      MaterialPageRoute(builder: (_) => const ChangelogPage()),
                    ),
                  ),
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
    final modes = app.availableVisualModes;
    final next = modes[(modes.indexOf(app.visualMode) + 1) % modes.length];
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
          intensity: app.visualIntensity,
          palette: app.visualPalette,
          pluginLabel: app.museVizEnabled ? 'MuseViz' : null,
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
              const SizedBox(width: 6),
              PopupMenuButton<VisualMode>(
                tooltip: '选择可视化模式',
                color: AppColors.card2,
                onSelected: app.setVisualMode,
                itemBuilder: (_) => [
                  for (final m in modes)
                    PopupMenuItem<VisualMode>(
                      value: m,
                      child: Row(
                        children: [
                          Icon(m.icon, size: 17, color: m == app.visualMode ? accent : AppColors.muted),
                          const SizedBox(width: 8),
                          Text(
                            m.label,
                            style: TextStyle(
                              fontSize: 13,
                              fontWeight: m == app.visualMode ? FontWeight.w700 : FontWeight.w500,
                              color: m == app.visualMode ? accent : AppColors.text,
                            ),
                          ),
                          if (m == app.visualMode) ...[
                            const Spacer(),
                            Icon(Icons.check_rounded, size: 16, color: accent),
                          ],
                        ],
                      ),
                    ),
                ],
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                  decoration: BoxDecoration(
                    color: AppColors.card2,
                    borderRadius: BorderRadius.circular(13),
                    border: Border.all(color: AppColors.line),
                  ),
                  child: const Icon(Icons.expand_more_rounded, size: 18, color: AppColors.soft),
                ),
              ),
            ],
          ),
        ),
        if (app.overlayPluginEnabled)
          Positioned(right: 18, top: 14, child: _OverlayClock(beat: _beat, accent: accent)),
        Positioned(
          right: 18,
          bottom: 14,
          child: ValueListenableBuilder<bool>(
            valueListenable: PlatformServices.instance.fullscreen,
            builder: (_, isFull, __) => WinIconButton(
              icon: isFull ? Icons.fullscreen_exit_rounded : Icons.fullscreen_rounded,
              tooltip: isFull ? '退出全屏' : '全屏',
              onTap: () => unawaited(PlatformServices.instance.toggleFullscreen()),
            ),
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
          final showRail = constraints.maxWidth >= 1080 && constraints.maxHeight >= 480;
          return Padding(
            padding: EdgeInsets.fromLTRB(46, 10, showRail ? 18 : 40, 6),
            child: Row(
              children: [
                SizedBox(
                  width: math.min(330, constraints.maxWidth * 0.32),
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
                if (showRail) ...[
                  const SizedBox(width: 12),
                  SizedBox(width: 190, child: _QueueRail(app: app, accent: accent)),
                ],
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
          child: Center(
            child: GestureDetector(
              onSecondaryTapDown: (d) => showSongContextMenu(context, song, position: d.globalPosition),
              child: _CoverStage(song: song, accent: accent, mainSize: mainCover),
            ),
          ),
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
        if (app.loading || app.buffering) ...[
          const SizedBox(height: 10),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              SizedBox(
                width: 13,
                height: 13,
                child: CircularProgressIndicator(strokeWidth: 2, color: accent),
              ),
              const SizedBox(width: 7),
              Text(
                app.loading ? '正在解析音源…' : '缓冲中…',
                style: TextStyle(fontSize: 11.5, color: fade(accent, 0.9)),
              ),
            ],
          ),
        ],
        if (app.loadError != null) ...[
          const SizedBox(height: 10),
          _ErrorStrip(
            text: '播放失败：${app.loadError}',
            actionLabel: '重试',
            onAction: () => unawaited(app.retryPlayback()),
          ),
        ],
        if (app.lyricsFailed && !app.lyricsLoading && app.lyrics.isEmpty) ...[
          const SizedBox(height: 8),
          _ErrorStrip(
            text: '歌词加载失败，请检查网络后重试',
            actionLabel: '重试',
            onAction: () => unawaited(app.retryLyrics()),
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
            if (PlatformServices.instance.supportsDesktopLyric)
              GhostButton(
                label: app.desktopLyric ? '关闭桌面歌词' : '桌面歌词',
                icon: Icons.picture_in_picture_alt_rounded,
                color: app.desktopLyric ? accent : null,
                onTap: () => unawaited(app.setDesktopLyric(!app.desktopLyric)),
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
                if (app.lyricsLoading && app.lyrics.isNotEmpty) ...[
                  const SizedBox(width: 8),
                  SizedBox(
                    width: 11,
                    height: 11,
                    child: CircularProgressIndicator(strokeWidth: 1.8, color: accent),
                  ),
                ],
                if (app.lyricOffsetMs.round() != 0) ...[
                  const SizedBox(width: 8),
                  TagPill('偏移 ${app.lyricOffsetMs.round()}ms', color: AppColors.violet),
                ],
                const Spacer(),
                if (PlatformServices.instance.supportsDesktopLyric)
                  WinIconButton(
                    icon: Icons.picture_in_picture_alt_rounded,
                    tooltip: app.desktopLyric ? '关闭桌面歌词' : '开启桌面歌词',
                    active: app.desktopLyric,
                    onTap: () => unawaited(app.setDesktopLyric(!app.desktopLyric)),
                  ),
                WinIconButton(
                  icon: Icons.translate_rounded,
                  tooltip: app.showTranslation ? '隐藏翻译' : '显示翻译',
                  active: app.showTranslation,
                  onTap: () => app.setShowTranslation(!app.showTranslation),
                ),
                WinIconButton(
                  icon: Icons.tune_rounded,
                  tooltip: '歌词设置',
                  onTap: () => showDialog<void>(
                    context: context,
                    builder: (ctx) => AlertDialog(
                      backgroundColor: AppColors.card2,
                      title: const Text('歌词设置'),
                      content: Column(
                        mainAxisSize: MainAxisSize.min,
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text('颜色 ${app.lyricColorHex} · 字号 ×${app.lyricFontScale.toStringAsFixed(2)} · 偏移 ${app.lyricOffsetMs.round()} ms',
                              style: const TextStyle(fontSize: 12.5, color: AppColors.muted, height: 1.5)),
                          const SizedBox(height: 10),
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: [
                              GhostButton(
                                label: '歌词提前 0.1s',
                                icon: Icons.fast_rewind_rounded,
                                fontSize: 12,
                                onTap: () => unawaited(app.setLyricOffsetMs(app.lyricOffsetMs - 100)),
                              ),
                              GhostButton(
                                label: '歌词延后 0.1s',
                                icon: Icons.fast_forward_rounded,
                                fontSize: 12,
                                onTap: () => unawaited(app.setLyricOffsetMs(app.lyricOffsetMs + 100)),
                              ),
                              GhostButton(
                                label: '偏移归零',
                                icon: Icons.restart_alt_rounded,
                                fontSize: 12,
                                onTap: () => unawaited(app.setLyricOffsetMs(0)),
                              ),
                              GhostButton(
                                label: '重置歌词设置',
                                icon: Icons.settings_backup_restore_rounded,
                                fontSize: 12,
                                onTap: () {
                                  unawaited(app.setLyricOffsetMs(0));
                                  unawaited(app.setLyricFontScale(1.0));
                                  app.setShowTranslation(true);
                                  Navigator.of(ctx).pop();
                                },
                              ),
                            ],
                          ),
                        ],
                      ),
                      actions: [
                        FilledButton(onPressed: () => Navigator.of(ctx).pop(), child: const Text('完成')),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
        if (app.loadError != null)
          Padding(
            padding: const EdgeInsets.only(bottom: 6),
            child: _ErrorStrip(
              text: '播放失败：${app.loadError}',
              actionLabel: '重试',
              onAction: () => unawaited(app.retryPlayback()),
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
                scale: (compact ? 0.95 : 1.0) * app.lyricFontScale,
                glow: app.lyricGlow,
                color: app.lyricColor,
                failed: app.lyricsFailed,
                onRetry: () => unawaited(app.retryLyrics()),
              ),
              if (compact)
                Positioned(
                  right: 0,
                  top: 4,
                  child: Row(
                    children: [
                      if (PlatformServices.instance.supportsDesktopLyric)
                        WinIconButton(
                          icon: Icons.picture_in_picture_alt_rounded,
                          tooltip: app.desktopLyric ? '关闭桌面歌词' : '开启桌面歌词',
                          active: app.desktopLyric,
                          size: 30,
                          onTap: () => unawaited(app.setDesktopLyric(!app.desktopLyric)),
                        ),
                      WinIconButton(
                        icon: Icons.translate_rounded,
                        tooltip: app.showTranslation ? '隐藏翻译' : '显示翻译',
                        active: app.showTranslation,
                        size: 30,
                        onTap: () => app.setShowTranslation(!app.showTranslation),
                      ),
                    ],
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

class _ErrorStrip extends StatelessWidget {
  final String text;
  final String actionLabel;
  final VoidCallback onAction;

  const _ErrorStrip({required this.text, required this.actionLabel, required this.onAction});

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.fromLTRB(11, 7, 6, 7),
      decoration: BoxDecoration(
        color: fade(AppColors.pink, 0.12),
        borderRadius: BorderRadius.circular(11),
        border: Border.all(color: fade(AppColors.pink, 0.4)),
      ),
      child: Row(
        children: [
          const Icon(Icons.error_outline_rounded, size: 16, color: AppColors.pink),
          const SizedBox(width: 7),
          Expanded(
            child: Text(
              text,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontSize: 11.5, color: AppColors.soft, height: 1.35),
            ),
          ),
          TextButton(
            style: TextButton.styleFrom(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
              minimumSize: Size.zero,
              tapTargetSize: MaterialTapTargetSize.shrinkWrap,
            ),
            onPressed: onAction,
            child: Text(
              actionLabel,
              style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: AppColors.pink),
            ),
          ),
        ],
      ),
    );
  }
}

class _OverlayClock extends StatefulWidget {
  final ValueNotifier<double> beat;
  final Color accent;

  const _OverlayClock({required this.beat, required this.accent});

  @override
  State<_OverlayClock> createState() => _OverlayClockState();
}

class _OverlayClockState extends State<_OverlayClock> {
  Timer? _timer;
  DateTime _now = DateTime.now();

  @override
  void initState() {
    super.initState();
    _timer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (mounted) setState(() => _now = DateTime.now());
    });
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    String two(int v) => v.toString().padLeft(2, '0');
    final text = '${two(_now.hour)}:${two(_now.minute)}:${two(_now.second)}';
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: fade(Colors.black, 0.45),
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: fade(Colors.white, 0.12)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          ValueListenableBuilder<double>(
            valueListenable: widget.beat,
            builder: (_, b, __) => Container(
              width: 8,
              height: 8,
              decoration: BoxDecoration(
                color: widget.accent.withOpacity((0.35 + b * 2.2).clamp(0.35, 1.0).toDouble()),
                shape: BoxShape.circle,
                boxShadow: [
                  BoxShadow(color: fade(widget.accent, (0.25 + b * 2.0).clamp(0.1, 0.9)), blurRadius: 8),
                ],
              ),
            ),
          ),
          const SizedBox(width: 8),
          Text(
            text,
            style: const TextStyle(
              fontSize: 13,
              fontWeight: FontWeight.w700,
              color: Colors.white,
              fontFeatures: [FontFeature.tabularFigures()],
            ),
          ),
          const SizedBox(width: 6),
          const Text('Overlay', style: TextStyle(fontSize: 10, color: AppColors.muted)),
        ],
      ),
    );
  }
}

class _QueueRail extends StatelessWidget {
  final AppState app;
  final Color accent;

  const _QueueRail({required this.app, required this.accent});

  @override
  Widget build(BuildContext context) {
    final q = app.queue;
    final cur = app.queueIndex;
    final upcoming = <MapEntry<int, Song>>[];
    for (var step = 1; step <= q.length && upcoming.length < 8; step++) {
      final i = (cur + step) % q.length;
      if (i == cur && q.length > 1) continue;
      if (i < 0 || i >= q.length) continue;
      upcoming.add(MapEntry(i, q[i]));
    }
    return Container(
      padding: const EdgeInsets.fromLTRB(11, 10, 11, 6),
      decoration: BoxDecoration(
        color: fade(AppColors.card, 0.72),
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: AppColors.line),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Icon(Icons.queue_music_rounded, size: 15, color: accent),
              const SizedBox(width: 5),
              const Text('接下来播放', style: TextStyle(fontSize: 11.5, fontWeight: FontWeight.w700, color: AppColors.soft)),
              const Spacer(),
              Text('${q.length} 首', style: const TextStyle(fontSize: 10.5, color: AppColors.muted)),
            ],
          ),
          const SizedBox(height: 7),
          Expanded(
            child: upcoming.isEmpty
                ? const Center(
                    child: Text('播放队列为空', style: TextStyle(fontSize: 11, color: AppColors.muted)),
                  )
                : ListView.builder(
                    padding: EdgeInsets.zero,
                    itemCount: upcoming.length,
                    itemBuilder: (_, i) {
                      final e = upcoming[i];
                      final s = e.value;
                      return InkWell(
                        borderRadius: BorderRadius.circular(10),
                        onTap: () => app.playQueueIndex(e.key),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(vertical: 5, horizontal: 2),
                          child: Row(
                            children: [
                              CoverArt(song: s, size: 30, radius: 8),
                              const SizedBox(width: 7),
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(
                                      s.title,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: const TextStyle(fontSize: 11.5, fontWeight: FontWeight.w600),
                                    ),
                                    Text(
                                      s.artist,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: const TextStyle(fontSize: 10, color: AppColors.muted),
                                    ),
                                  ],
                                ),
                              ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
          ),
          TextButton(
            style: TextButton.styleFrom(
              minimumSize: const Size.fromHeight(28),
              padding: EdgeInsets.zero,
            ),
            onPressed: () => showQueuePanel(context),
            child: Text('打开完整队列', style: TextStyle(fontSize: 11, fontWeight: FontWeight.w700, color: accent)),
          ),
        ],
      ),
    );
  }
}
