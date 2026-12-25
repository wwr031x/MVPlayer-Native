import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../theme.dart';

class NeonBackground extends StatelessWidget {
  final Widget child;
  const NeonBackground({super.key, required this.child});

  @override
  Widget build(BuildContext context) {
    return Stack(
      children: [
        const Positioned.fill(
          child: DecoratedBox(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topLeft,
                end: Alignment.bottomRight,
                colors: [Color(0xFF060814), Color(0xFF0A1026), Color(0xFF070A18)],
                stops: [0, 0.55, 1],
              ),
            ),
          ),
        ),
        Positioned(
          top: -140,
          right: -110,
          child: IgnorePointer(
            child: Container(
              width: 380,
              height: 380,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                gradient: RadialGradient(
                  colors: [fade(AppColors.cyan, 0.17), fade(AppColors.cyan, 0.0)],
                ),
              ),
            ),
          ),
        ),
        Positioned(
          bottom: -160,
          left: -120,
          child: IgnorePointer(
            child: Container(
              width: 420,
              height: 420,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                gradient: RadialGradient(
                  colors: [fade(AppColors.violet, 0.17), fade(AppColors.violet, 0.0)],
                ),
              ),
            ),
          ),
        ),
        Positioned.fill(child: child),
      ],
    );
  }
}

class BrandMark extends StatelessWidget {
  final double size;
  const BrandMark({super.key, this.size = 36});

  @override
  Widget build(BuildContext context) {
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        gradient: kBrandGradient,
        borderRadius: BorderRadius.circular(size * 0.29),
        boxShadow: [
          BoxShadow(
            color: fade(AppColors.cyan, 0.32),
            blurRadius: size * 0.5,
            offset: Offset(0, size * 0.12),
          ),
        ],
      ),
      child: Icon(
        Icons.graphic_eq_rounded,
        color: const Color(0xFF06101F),
        size: size * 0.62,
      ),
    );
  }
}

class CoverArt extends StatelessWidget {
  final Song? song;
  final double size;
  final double radius;
  final bool circle;

  const CoverArt({
    super.key,
    required this.song,
    this.size = 52,
    this.radius = 12,
    this.circle = false,
  });

  @override
  Widget build(BuildContext context) {
    final s = song;
    final sourceColor = s?.source.color ?? AppColors.violet;
    final icon = s?.source == MusicSource.demo
        ? Icons.all_inclusive_rounded
        : Icons.music_note_rounded;
    Widget fallback = Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [fade(sourceColor, 0.85), fade(AppColors.violet, 0.72)],
        ),
      ),
      child: Center(
        child: Icon(icon, color: fade(Colors.white, 0.88), size: size * 0.42),
      ),
    );
    String? url = s?.coverUrl?.trim();
    if (url != null && url.startsWith('http://')) {
      url = 'https://${url.substring(7)}';
    }
    Widget child = fallback;
    if (url != null && url.isNotEmpty) {
      child = Image.network(
        url,
        width: size,
        height: size,
        fit: BoxFit.cover,
        gaplessPlayback: true,
        errorBuilder: (_, __, ___) => fallback,
        loadingBuilder: (_, widget, event) {
          if (event == null) return widget;
          return Stack(
            alignment: Alignment.center,
            children: [
              fallback,
              SizedBox(
                width: size * 0.28,
                height: size * 0.28,
                child: CircularProgressIndicator(
                  strokeWidth: 2,
                  color: fade(Colors.white, 0.75),
                ),
              ),
            ],
          );
        },
      );
    }
    return ClipRRect(
      borderRadius: circle ? BorderRadius.circular(size / 2) : BorderRadius.circular(radius),
      child: SizedBox(width: size, height: size, child: child),
    );
  }
}

class SourcePill extends StatelessWidget {
  final MusicSource source;
  final bool mini;
  const SourcePill(this.source, {super.key, this.mini = false});

  @override
  Widget build(BuildContext context) {
    final c = source.color;
    return Container(
      padding: EdgeInsets.symmetric(horizontal: mini ? 6 : 8, vertical: mini ? 1.5 : 2.5),
      decoration: BoxDecoration(
        color: fade(c, 0.15),
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: fade(c, 0.38), width: 0.7),
      ),
      child: Text(
        source.label,
        style: TextStyle(
          color: c,
          fontSize: mini ? 9.5 : 10.5,
          fontWeight: FontWeight.w700,
          height: 1.2,
        ),
      ),
    );
  }
}

class TagPill extends StatelessWidget {
  final String text;
  final Color color;
  const TagPill(this.text, {super.key, this.color = AppColors.amber});

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1.5),
      decoration: BoxDecoration(
        color: fade(color, 0.14),
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: fade(color, 0.35), width: 0.7),
      ),
      child: Text(
        text,
        style: TextStyle(color: color, fontSize: 9.5, fontWeight: FontWeight.w700, height: 1.2),
      ),
    );
  }
}

class GradientButton extends StatelessWidget {
  final String label;
  final IconData? icon;
  final VoidCallback? onTap;
  final Gradient gradient;
  final EdgeInsets padding;
  final double fontSize;
  final bool expanded;

  const GradientButton({
    super.key,
    required this.label,
    this.icon,
    this.onTap,
    this.gradient = kBrandGradient,
    this.padding = const EdgeInsets.symmetric(horizontal: 20, vertical: 13),
    this.fontSize = 14.5,
    this.expanded = false,
  });

  @override
  Widget build(BuildContext context) {
    final content = Padding(
      padding: padding,
      child: Row(
        mainAxisSize: expanded ? MainAxisSize.max : MainAxisSize.min,
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (icon != null) ...[
            Icon(icon, size: fontSize + 4, color: const Color(0xFF06101F)),
            const SizedBox(width: 7),
          ],
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(
                color: const Color(0xFF06101F),
                fontSize: fontSize,
                fontWeight: FontWeight.w800,
                letterSpacing: 0.2,
              ),
            ),
          ),
        ],
      ),
    );
    final box = DecoratedBox(
      decoration: BoxDecoration(
        gradient: gradient,
        borderRadius: BorderRadius.circular(16),
        boxShadow: [
          BoxShadow(
            color: fade(AppColors.cyan, 0.26),
            blurRadius: 20,
            offset: const Offset(0, 8),
          ),
        ],
      ),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(16),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: content,
        ),
      ),
    );
    return Opacity(
      opacity: onTap == null ? 0.45 : 1,
      child: expanded ? SizedBox(width: double.infinity, child: box) : box,
    );
  }
}

class GhostButton extends StatelessWidget {
  final String label;
  final IconData? icon;
  final VoidCallback? onTap;
  final Color? color;
  final double fontSize;

  const GhostButton({
    super.key,
    required this.label,
    this.icon,
    this.onTap,
    this.color,
    this.fontSize = 14,
  });

  @override
  Widget build(BuildContext context) {
    final c = color ?? AppColors.cyan;
    return Material(
      color: fade(c, 0.08),
      borderRadius: BorderRadius.circular(15),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(15),
            border: Border.all(color: fade(c, 0.34), width: 1),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (icon != null) ...[
                Icon(icon, size: fontSize + 3, color: c),
                const SizedBox(width: 6),
              ],
              Flexible(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(color: c, fontSize: fontSize, fontWeight: FontWeight.w700),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class GlassCard extends StatelessWidget {
  final Widget child;
  final EdgeInsets padding;
  final Color? accent;
  final double radius;
  final bool solid;
  final VoidCallback? onTap;

  const GlassCard({
    super.key,
    required this.child,
    this.padding = const EdgeInsets.all(16),
    this.accent,
    this.radius = 20,
    this.solid = false,
    this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    final decorated = AnimatedContainer(
      duration: const Duration(milliseconds: 220),
      padding: padding,
      decoration: glassBox(accent: accent, radius: radius, solid: solid),
      child: child,
    );
    if (onTap == null) return decorated;
    return Material(
      color: Colors.transparent,
      borderRadius: BorderRadius.circular(radius),
      clipBehavior: Clip.antiAlias,
      child: InkWell(onTap: onTap, child: decorated),
    );
  }
}

class SectionTitle extends StatelessWidget {
  final String title;
  final String? subtitle;
  final Widget? trailing;
  const SectionTitle(this.title, {super.key, this.subtitle, this.trailing});

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 12),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.end,
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: const TextStyle(
                    fontSize: 17.5,
                    fontWeight: FontWeight.w800,
                    letterSpacing: 0.2,
                  ),
                ),
                if (subtitle != null) ...[
                  const SizedBox(height: 3),
                  Text(
                    subtitle!,
                    style: const TextStyle(fontSize: 12.5, color: AppColors.muted),
                  ),
                ],
              ],
            ),
          ),
          if (trailing != null) trailing!,
        ],
      ),
    );
  }
}

class EmptyState extends StatelessWidget {
  final IconData icon;
  final String title;
  final String subtitle;
  final Widget? action;

  const EmptyState({
    super.key,
    required this.icon,
    required this.title,
    required this.subtitle,
    this.action,
  });

  @override
  Widget build(BuildContext context) {
    return Center(
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 28, vertical: 36),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 72,
              height: 72,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                gradient: LinearGradient(
                  colors: [fade(AppColors.cyan, 0.2), fade(AppColors.violet, 0.2)],
                  begin: Alignment.topLeft,
                  end: Alignment.bottomRight,
                ),
                border: Border.all(color: fade(AppColors.cyan, 0.25)),
              ),
              child: Icon(icon, size: 32, color: AppColors.cyan),
            ),
            const SizedBox(height: 16),
            Text(
              title,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 6),
            Text(
              subtitle,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 13, color: AppColors.muted, height: 1.5),
            ),
            if (action != null) ...[
              const SizedBox(height: 18),
              action!,
            ],
          ],
        ),
      ),
    );
  }
}

class SongTile extends StatelessWidget {
  final Song song;
  final VoidCallback onTap;
  final bool compact;
  final VoidCallback? onRemove;

  const SongTile({
    super.key,
    required this.song,
    required this.onTap,
    this.compact = false,
    this.onRemove,
  });

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final active = app.current?.key == song.key;
    final fav = app.isFavorite(song);
    final alsoText = song.alsoOn.isEmpty
        ? ''
        : ' · 同时上架 ${song.alsoOn.map((e) => e.shortLabel).join('/')}';

    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(18),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: AnimatedContainer(
            duration: const Duration(milliseconds: 220),
            padding: EdgeInsets.symmetric(horizontal: 10, vertical: compact ? 7 : 9),
            decoration: glassBox(
              accent: active ? app.accentColor : null,
              radius: 18,
              solid: active,
            ),
            child: Row(
              children: [
                Stack(
                  children: [
                    CoverArt(song: song, size: compact ? 46 : 52, radius: 12),
                    if (active)
                      Positioned(
                        right: 3,
                        bottom: 3,
                        child: Container(
                          padding: const EdgeInsets.all(3),
                          decoration: BoxDecoration(
                            color: AppColors.bg,
                            shape: BoxShape.circle,
                            border: Border.all(color: fade(app.accentColor, 0.6), width: 0.8),
                          ),
                          child: Icon(
                            app.playing ? Icons.graphic_eq_rounded : Icons.pause_rounded,
                            size: 10,
                            color: app.accentColor,
                          ),
                        ),
                      ),
                  ],
                ),
                const SizedBox(width: 11),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Row(
                        children: [
                          Flexible(
                            child: Text(
                              song.title,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: TextStyle(
                                fontSize: compact ? 13.8 : 14.5,
                                fontWeight: FontWeight.w700,
                                color: active ? app.accentColor : AppColors.text,
                              ),
                            ),
                          ),
                          if (song.vip) ...[
                            const SizedBox(width: 5),
                            const TagPill('VIP', color: AppColors.amber),
                          ],
                          if (!song.playable) ...[
                            const SizedBox(width: 5),
                            const TagPill('需登录', color: AppColors.muted),
                          ],
                        ],
                      ),
                      const SizedBox(height: 3),
                      Text(
                        '${song.artist}${song.album.isEmpty ? '' : ' · ${song.album}'}',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(fontSize: 11.8, color: AppColors.muted),
                      ),
                      const SizedBox(height: 5),
                      Row(
                        children: [
                          SourcePill(song.source, mini: true),
                          if (alsoText.isNotEmpty)
                            Expanded(
                              child: Padding(
                                padding: const EdgeInsets.only(left: 6),
                                child: Text(
                                  alsoText,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(fontSize: 10, color: AppColors.muted),
                                ),
                              ),
                            )
                          else
                            const Spacer(),
                          if (song.duration > Duration.zero)
                            Text(
                              fmtDuration(song.duration),
                              style: const TextStyle(fontSize: 10.5, color: AppColors.muted),
                            ),
                        ],
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: 4),
                IconButton(
                  visualDensity: VisualDensity.compact,
                  tooltip: fav ? '取消收藏' : '收藏',
                  onPressed: () => app.toggleFavorite(song),
                  icon: Icon(
                    fav ? Icons.favorite_rounded : Icons.favorite_border_rounded,
                    size: 20,
                    color: fav ? AppColors.pink : AppColors.muted,
                  ),
                ),
                PopupMenuButton<String>(
                  tooltip: '更多操作',
                  padding: EdgeInsets.zero,
                  icon: const Icon(Icons.more_vert_rounded, size: 20, color: AppColors.muted),
                  color: AppColors.card2,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                    side: const BorderSide(color: AppColors.line),
                  ),
                  onSelected: (v) {
                    switch (v) {
                      case 'next':
                        app.playNext(song);
                        break;
                      case 'queue':
                        app.addToQueue(song);
                        break;
                      case 'fav':
                        app.toggleFavorite(song);
                        break;
                      case 'remove':
                        onRemove?.call();
                        break;
                    }
                  },
                  itemBuilder: (_) => [
                    const PopupMenuItem(
                      value: 'next',
                      child: Row(children: [
                        Icon(Icons.playlist_play_rounded, size: 19, color: AppColors.cyan),
                        SizedBox(width: 8),
                        Text('下一首播放'),
                      ]),
                    ),
                    const PopupMenuItem(
                      value: 'queue',
                      child: Row(children: [
                        Icon(Icons.queue_music_rounded, size: 19, color: AppColors.cyan),
                        SizedBox(width: 8),
                        Text('加入播放队列'),
                      ]),
                    ),
                    PopupMenuItem(
                      value: 'fav',
                      child: Row(children: [
                        Icon(
                          fav ? Icons.heart_broken_rounded : Icons.favorite_rounded,
                          size: 19,
                          color: AppColors.pink,
                        ),
                        const SizedBox(width: 8),
                        Text(fav ? '取消收藏' : '加入收藏'),
                      ]),
                    ),
                    if (onRemove != null)
                      const PopupMenuItem(
                        value: 'remove',
                        child: Row(children: [
                          Icon(Icons.delete_outline_rounded, size: 19, color: AppColors.amber),
                          SizedBox(width: 8),
                          Text('移出本地音乐'),
                        ]),
                      ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}