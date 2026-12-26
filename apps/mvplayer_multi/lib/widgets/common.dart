import 'dart:ui' as ui;

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../theme.dart';

/// Windows 风格深色背景：当前封面高斯模糊 + 暗色遮罩，无封面时退回纯黑灰底。
class AppBackground extends StatelessWidget {
  final Widget child;
  final String? coverUrl;
  final Color? accent;
  const AppBackground({super.key, required this.child, this.coverUrl, this.accent});

  @override
  Widget build(BuildContext context) {
    var url = coverUrl?.trim();
    if (url != null && url.startsWith('http://')) {
      url = 'https://${url.substring(7)}';
    }
    final glow = accent ?? AppColors.cyan;
    return Stack(
      fit: StackFit.expand,
      children: [
        const ColoredBox(color: AppColors.bg),
        if (url != null && url.isNotEmpty)
          Positioned.fill(
            child: ImageFiltered(
              imageFilter: ui.ImageFilter.blur(sigmaX: 56, sigmaY: 56),
              child: Transform.scale(
                scale: 1.16,
                child: Image.network(
                  url,
                  fit: BoxFit.cover,
                  gaplessPlayback: true,
                  filterQuality: FilterQuality.low,
                  errorBuilder: (_, __, ___) => const SizedBox.shrink(),
                ),
              ),
            ),
          )
        else
          Positioned.fill(
            child: DecoratedBox(
              decoration: BoxDecoration(
                gradient: RadialGradient(
                  center: const Alignment(0.75, -0.8),
                  radius: 1.1,
                  colors: [fade(glow, 0.10), fade(glow, 0.0)],
                ),
              ),
            ),
          ),
        const Positioned.fill(
          child: DecoratedBox(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [
                  Color(0xCC08090B),
                  Color(0xB308090B),
                  Color(0xEB08090B),
                ],
                stops: [0, 0.45, 1],
              ),
            ),
          ),
        ),
        Positioned.fill(child: child),
      ],
    );
  }
}

/// 兼容旧命名，效果与 AppBackground 一致。
class NeonBackground extends StatelessWidget {
  final Widget child;
  const NeonBackground({super.key, required this.child});

  @override
  Widget build(BuildContext context) => AppBackground(child: child);
}

/// 软件图标：与 Windows 端 app.ico 同款黑底白 M。
class BrandMark extends StatelessWidget {
  final double size;
  const BrandMark({super.key, this.size = 36});

  @override
  Widget build(BuildContext context) {
    return ClipRRect(
      borderRadius: BorderRadius.circular(size * 0.22),
      child: Image.asset(
        'assets/icon/app_icon_1024.png',
        width: size,
        height: size,
        fit: BoxFit.cover,
        filterQuality: FilterQuality.medium,
        errorBuilder: (_, __, ___) => Container(
          width: size,
          height: size,
          color: Colors.black,
          alignment: Alignment.center,
          child: Text(
            'M',
            style: TextStyle(
              color: Colors.white,
              fontWeight: FontWeight.w900,
              fontSize: size * 0.54,
              height: 1,
            ),
          ),
        ),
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
    Widget fallback = Container(
      width: size,
      height: size,
      color: Colors.black,
      alignment: Alignment.center,
      child: s?.source == MusicSource.demo
          ? Icon(Icons.graphic_eq_rounded, color: fade(Colors.white, 0.72), size: size * 0.40)
          : Text(
              'M',
              style: TextStyle(
                color: Colors.white,
                fontWeight: FontWeight.w900,
                fontSize: size * 0.48,
                height: 1,
              ),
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
                width: size * 0.24,
                height: size * 0.24,
                child: CircularProgressIndicator(
                  strokeWidth: 1.8,
                  color: fade(Colors.white, 0.65),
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
      padding: EdgeInsets.symmetric(horizontal: mini ? 5 : 6, vertical: mini ? 1 : 1.6),
      decoration: BoxDecoration(
        color: fade(c, 0.14),
        borderRadius: BorderRadius.circular(5),
        border: Border.all(color: fade(c, 0.34), width: 0.7),
      ),
      child: Text(
        source.shortLabel,
        style: TextStyle(
          color: c,
          fontSize: mini ? 8.6 : 9.6,
          fontWeight: FontWeight.w700,
          height: 1.15,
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
      padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 1),
      decoration: BoxDecoration(
        color: fade(color, 0.11),
        borderRadius: BorderRadius.circular(5),
        border: Border.all(color: fade(color, 0.28), width: 0.7),
      ),
      child: Text(
        text,
        style: TextStyle(color: color, fontSize: 8.8, fontWeight: FontWeight.w700, height: 1.15),
      ),
    );
  }
}

/// 主操作按钮：Windows 同款实底强调色胶囊，深色文字。
class GradientButton extends StatelessWidget {
  final String label;
  final IconData? icon;
  final VoidCallback? onTap;
  final Gradient gradient;
  final EdgeInsets padding;
  final double fontSize;
  final bool expanded;
  final Color? color;

  const GradientButton({
    super.key,
    required this.label,
    this.icon,
    this.onTap,
    this.gradient = kBrandGradient,
    this.padding = const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
    this.fontSize = 13,
    this.expanded = false,
    this.color,
  });

  @override
  Widget build(BuildContext context) {
    final bg = color ?? AppColors.cyan;
    final content = Padding(
      padding: padding,
      child: Row(
        mainAxisSize: expanded ? MainAxisSize.max : MainAxisSize.min,
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          if (icon != null) ...[
            Icon(icon, size: fontSize + 3, color: const Color(0xFF021614)),
            const SizedBox(width: 6),
          ],
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(
                color: const Color(0xFF021614),
                fontSize: fontSize,
                fontWeight: FontWeight.w800,
                letterSpacing: 0.1,
              ),
            ),
          ),
        ],
      ),
    );
    final box = DecoratedBox(
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(14),
        boxShadow: [
          BoxShadow(
            color: fade(bg, 0.24),
            blurRadius: 16,
            offset: const Offset(0, 5),
          ),
        ],
      ),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(14),
        clipBehavior: Clip.antiAlias,
        child: InkWell(onTap: onTap, child: content),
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
    this.fontSize = 12.5,
  });

  @override
  Widget build(BuildContext context) {
    final c = color ?? AppColors.soft;
    return Material(
      color: AppColors.card2,
      borderRadius: BorderRadius.circular(13),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 13, vertical: 9),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(13),
            border: Border.all(color: AppColors.line, width: 1),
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
                  style: TextStyle(color: c, fontSize: fontSize, fontWeight: FontWeight.w600),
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
    this.padding = const EdgeInsets.all(14),
    this.accent,
    this.radius = 14,
    this.solid = false,
    this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    final decorated = Container(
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
      padding: const EdgeInsets.only(bottom: 10),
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
                    fontSize: 16,
                    fontWeight: FontWeight.w700,
                    letterSpacing: 0.1,
                  ),
                ),
                if (subtitle != null) ...[
                  const SizedBox(height: 2),
                  Text(
                    subtitle!,
                    style: const TextStyle(fontSize: 11.5, color: AppColors.dim),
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
        padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 32),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 56,
              height: 56,
              decoration: BoxDecoration(
                color: AppColors.card2,
                borderRadius: BorderRadius.circular(16),
                border: Border.all(color: AppColors.line),
              ),
              child: Icon(icon, size: 26, color: AppColors.dim),
            ),
            const SizedBox(height: 14),
            Text(
              title,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 5),
            Text(
              subtitle,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 12, color: AppColors.dim, height: 1.5),
            ),
            if (action != null) ...[
              const SizedBox(height: 16),
              action!,
            ],
          ],
        ),
      ),
    );
  }
}

/// Windows 列表行：透明底 + 40px 封面 + 歌名/歌手 + 右侧收藏与更多。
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
    return Padding(
      padding: const EdgeInsets.only(bottom: 2),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(10),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: Container(
            padding: EdgeInsets.symmetric(horizontal: 8, vertical: compact ? 5 : 6),
            decoration: BoxDecoration(
              color: active ? fade(app.accentColor, 0.10) : Colors.transparent,
              borderRadius: BorderRadius.circular(10),
            ),
            child: Row(
              children: [
                CoverArt(song: song, size: compact ? 38 : 42, radius: 8),
                const SizedBox(width: 10),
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
                                fontSize: compact ? 12.6 : 13.2,
                                fontWeight: FontWeight.w600,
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
                            const TagPill('需登录', color: AppColors.dim),
                          ],
                          if (song.alsoOn.isNotEmpty) ...[
                            const SizedBox(width: 5),
                            Text(
                              '+${song.alsoOn.length}',
                              style: const TextStyle(fontSize: 9.5, color: AppColors.dim),
                            ),
                          ],
                        ],
                      ),
                      const SizedBox(height: 2),
                      Text(
                        song.artist,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(fontSize: 11.2, color: AppColors.dim),
                      ),
                    ],
                  ),
                ),
                const SizedBox(width: 6),
                SourcePill(song.source, mini: true),
                if (song.duration > Duration.zero) ...[
                  const SizedBox(width: 8),
                  Text(
                    fmtDuration(song.duration),
                    style: const TextStyle(fontSize: 10.5, color: AppColors.dim),
                  ),
                ],
                IconButton(
                  visualDensity: VisualDensity.compact,
                  tooltip: fav ? '取消收藏' : '收藏',
                  onPressed: () => app.toggleFavorite(song),
                  icon: Icon(
                    fav ? Icons.favorite_rounded : Icons.favorite_border_rounded,
                    size: 18,
                    color: fav ? AppColors.gold : AppColors.dim,
                  ),
                ),
                PopupMenuButton<String>(
                  tooltip: '更多操作',
                  padding: EdgeInsets.zero,
                  icon: const Icon(Icons.more_vert_rounded, size: 18, color: AppColors.dim),
                  color: AppColors.card2,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(12),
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
                        Icon(Icons.playlist_play_rounded, size: 18, color: AppColors.cyan),
                        SizedBox(width: 8),
                        Text('下一首播放', style: TextStyle(fontSize: 12.5)),
                      ]),
                    ),
                    const PopupMenuItem(
                      value: 'queue',
                      child: Row(children: [
                        Icon(Icons.queue_music_rounded, size: 18, color: AppColors.cyan),
                        SizedBox(width: 8),
                        Text('加入播放队列', style: TextStyle(fontSize: 12.5)),
                      ]),
                    ),
                    PopupMenuItem(
                      value: 'fav',
                      child: Row(children: [
                        Icon(
                          fav ? Icons.heart_broken_rounded : Icons.favorite_rounded,
                          size: 18,
                          color: AppColors.gold,
                        ),
                        const SizedBox(width: 8),
                        Text(fav ? '取消收藏' : '加入收藏', style: const TextStyle(fontSize: 12.5)),
                      ]),
                    ),
                    if (onRemove != null)
                      const PopupMenuItem(
                        value: 'remove',
                        child: Row(children: [
                          Icon(Icons.delete_outline_rounded, size: 18, color: AppColors.dim),
                          SizedBox(width: 8),
                          Text('移出本地音乐', style: TextStyle(fontSize: 12.5)),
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

/// Windows 顶栏 34×34 图标按钮。
class WinIconButton extends StatelessWidget {
  final IconData icon;
  final String tooltip;
  final VoidCallback? onTap;
  final bool active;
  final Color? color;
  final double size;
  const WinIconButton({
    super.key,
    required this.icon,
    required this.tooltip,
    this.onTap,
    this.active = false,
    this.color,
    this.size = 34,
  });

  @override
  Widget build(BuildContext context) {
    final c = active ? (color ?? AppColors.cyan) : (color ?? AppColors.soft);
    return Tooltip(
      message: tooltip,
      child: Material(
        color: active ? fade(c, 0.16) : Colors.transparent,
        borderRadius: BorderRadius.circular(9),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: onTap,
          child: SizedBox(
            width: size,
            height: size,
            child: Icon(icon, size: size * 0.56, color: c),
          ),
        ),
      ),
    );
  }
}