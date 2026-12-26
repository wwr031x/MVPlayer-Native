import 'package:flutter/material.dart';

import '../core/accounts.dart';
import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import 'common.dart';

/// Windows 同款顶栏：品牌光点 + 平台标签 + 搜索框 + 右侧工具按钮 + 头像。
/// 宽屏一行排列，手机竖屏收成两行（工具图标 + 可横滑的平台标签）。
class WindowsTopBar extends StatelessWidget {
  final int activeTab;
  final ValueChanged<int> onOpenTab;
  final VoidCallback onQueue;
  final VoidCallback onAvatar;
  final VoidCallback? onPlugins;
  final VoidCallback? onLyricsToggle;
  final bool lyricsActive;
  final VoidCallback? onHomeOverride;
  final VoidCallback? onSearchOverride;
  final VoidCallback? onSettingsOverride;
  final VoidCallback? onFullscreen;
  final bool isFullscreen;
  final VoidCallback? onChangelog;

  const WindowsTopBar({
    super.key,
    required this.activeTab,
    required this.onOpenTab,
    required this.onQueue,
    required this.onAvatar,
    this.onPlugins,
    this.onLyricsToggle,
    this.lyricsActive = true,
    this.onHomeOverride,
    this.onSearchOverride,
    this.onSettingsOverride,
    this.onFullscreen,
    this.isFullscreen = false,
    this.onChangelog,
  });

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return LayoutBuilder(
      builder: (context, constraints) {
        final wide = constraints.maxWidth >= 760;
        if (wide) {
          return Container(
            height: 56,
            decoration: BoxDecoration(
              color: fade(const Color(0xFF050609), 0.58),
              border: const Border(bottom: BorderSide(color: AppColors.line, width: 0.7)),
            ),
            padding: const EdgeInsets.symmetric(horizontal: 18),
            child: Row(
              children: [
                _brand(app, compact: false),
                const SizedBox(width: 18),
                Flexible(
                  flex: 0,
                  child: SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: _sourceTabs(app, context),
                  ),
                ),
                const Spacer(),
                if (constraints.maxWidth >= 980)
                  SizedBox(width: constraints.maxWidth >= 1180 ? 320 : 210, child: _searchBox(app, context)),
                const SizedBox(width: 8),
                WinIconButton(
                  icon: Icons.home_outlined,
                  tooltip: '首页',
                  active: activeTab == 0,
                  color: activeTab == 0 ? app.accentColor : null,
                  onTap: onHomeOverride ?? () => onOpenTab(0),
                ),
                if (onLyricsToggle != null)
                  WinIconButton(
                    icon: Icons.lyrics_outlined,
                    tooltip: lyricsActive ? '隐藏歌词' : '显示歌词',
                    active: lyricsActive,
                    color: lyricsActive ? app.accentColor : null,
                    onTap: onLyricsToggle,
                  ),
                WinIconButton(icon: Icons.queue_music_rounded, tooltip: '播放队列', onTap: onQueue),
                if (constraints.maxWidth >= 1060 && onPlugins != null)
                  WinIconButton(icon: Icons.extension_outlined, tooltip: '插件', onTap: onPlugins),
                if (onFullscreen != null)
                  WinIconButton(
                    icon: isFullscreen
                        ? Icons.fullscreen_exit_rounded
                        : Icons.fullscreen_rounded,
                    tooltip: isFullscreen ? '退出全屏' : '全屏',
                    active: isFullscreen,
                    color: isFullscreen ? app.accentColor : null,
                    onTap: onFullscreen,
                  ),
                if (onChangelog != null)
                  Stack(
                    clipBehavior: Clip.none,
                    children: [
                      WinIconButton(
                        icon: Icons.campaign_outlined,
                        tooltip: '更新日志与公告',
                        active: app.updateNoticeVisible,
                        color: app.updateNoticeVisible ? app.accentColor : null,
                        onTap: onChangelog,
                      ),
                      if (app.updateNoticeVisible)
                        Positioned(
                          right: 6,
                          top: 6,
                          child: Container(
                            width: 7,
                            height: 7,
                            decoration: BoxDecoration(
                              color: AppColors.pink,
                              shape: BoxShape.circle,
                              border: Border.all(color: AppColors.bg, width: 1),
                            ),
                          ),
                        ),
                    ],
                  ),
                WinIconButton(
                  icon: Icons.settings_outlined,
                  tooltip: '设置',
                  active: activeTab == 3,
                  color: activeTab == 3 ? app.accentColor : null,
                  onTap: onSettingsOverride ?? () => onOpenTab(3),
                ),
                const SizedBox(width: 6),
                _avatar(app, context),
              ],
            ),
          );
        }
        return Container(
          decoration: BoxDecoration(
            color: fade(const Color(0xFF050609), 0.58),
            border: const Border(bottom: BorderSide(color: AppColors.line, width: 0.7)),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              SizedBox(
                height: 46,
                child: Padding(
                  padding: const EdgeInsets.only(left: 14, right: 8),
                  child: Row(
                    children: [
                      Expanded(child: _brand(app, compact: true)),
                      WinIconButton(
                        icon: Icons.search_rounded,
                        tooltip: '搜索',
                        active: activeTab == 1,
                        color: activeTab == 1 ? app.accentColor : null,
                        onTap: onSearchOverride ?? () => onOpenTab(1),
                      ),
                      WinIconButton(icon: Icons.queue_music_rounded, tooltip: '播放队列', onTap: onQueue),
                      if (onChangelog != null)
                        WinIconButton(
                          icon: Icons.campaign_outlined,
                          tooltip: '更新日志与公告',
                          active: app.updateNoticeVisible,
                          color: app.updateNoticeVisible ? app.accentColor : null,
                          onTap: onChangelog,
                        ),
                      WinIconButton(
                        icon: Icons.settings_outlined,
                        tooltip: '设置',
                        active: activeTab == 3,
                        color: activeTab == 3 ? app.accentColor : null,
                        onTap: onSettingsOverride ?? () => onOpenTab(3),
                      ),
                      const SizedBox(width: 2),
                      _avatar(app, context),
                    ],
                  ),
                ),
              ),
              SizedBox(
                height: 36,
                child: SingleChildScrollView(
                  scrollDirection: Axis.horizontal,
                  padding: const EdgeInsets.symmetric(horizontal: 12),
                  child: _sourceTabs(app, context),
                ),
              ),
            ],
          ),
        );
      },
    );
  }

  Widget _brand(AppState app, {required bool compact}) {
    final accent = app.accentColor;
    return InkWell(
      borderRadius: BorderRadius.circular(8),
      onTap: onHomeOverride ?? () => onOpenTab(0),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 2, vertical: 6),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 10,
              height: 10,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: accent,
                boxShadow: [
                  BoxShadow(color: fade(accent, 0.85), blurRadius: 12, spreadRadius: 2),
                ],
              ),
            ),
            const SizedBox(width: 9),
            Text(
              'MVPlayer',
              style: TextStyle(
                fontSize: compact ? 15.5 : 16,
                fontWeight: FontWeight.w800,
                letterSpacing: 0.2,
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _sourceTabs(AppState app, BuildContext context) {
    final entries = <(MusicSource?, String)>[
      (null, '全部'),
      (MusicSource.netease, '网易云'),
      (MusicSource.qq, 'QQ'),
      (MusicSource.kugou, '酷狗'),
      (MusicSource.qishui, '汽水'),
    ];
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: entries.map((e) {
        final selected = app.searchOnly == e.$1;
        final baseColor = e.$1?.color ?? app.accentColor;
        final labelColor = selected ? (e.$1 == null ? AppColors.text : baseColor) : AppColors.dim;
        return Padding(
          padding: const EdgeInsets.only(right: 4),
          child: Material(
            color: selected ? fade(baseColor, 0.16) : Colors.transparent,
            borderRadius: BorderRadius.circular(14),
            clipBehavior: Clip.antiAlias,
            child: InkWell(
              onTap: () {
                app.setSearchOnly(e.$1);
                if (app.searchQuery.isNotEmpty && activeTab != 1) onOpenTab(1);
              },
              child: Container(
                height: 27,
                constraints: const BoxConstraints(minWidth: 44),
                padding: const EdgeInsets.symmetric(horizontal: 11),
                alignment: Alignment.center,
                child: Text(
                  e.$2,
                  style: TextStyle(
                    fontSize: 12,
                    fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                    color: labelColor,
                  ),
                ),
              ),
            ),
          ),
        );
      }).toList(),
    );
  }

  Widget _searchBox(AppState app, BuildContext context) {
    final hasQuery = app.searchQuery.trim().isNotEmpty;
    return Material(
      color: const Color(0x14192224),
      borderRadius: BorderRadius.circular(16),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onSearchOverride ?? () => onOpenTab(1),
        child: Container(
          height: 32,
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(16),
            border: Border.all(color: AppColors.line),
          ),
          padding: const EdgeInsets.symmetric(horizontal: 12),
          child: Row(
            children: [
              const Icon(Icons.search_rounded, size: 15, color: AppColors.dim),
              const SizedBox(width: 7),
              Expanded(
                child: Text(
                  hasQuery ? app.searchQuery : '搜索歌曲、歌手、专辑…',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 12.2,
                    color: hasQuery ? AppColors.soft : AppColors.faint,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _avatar(AppState app, BuildContext context) {
    PlatformAccount? acc;
    for (final a in app.accounts.values) {
      if (a.loggedIn) {
        acc = a;
        break;
      }
    }
    final logged = acc != null;
    return Tooltip(
      message: logged ? '${acc.source.label} · ${acc.displayName}' : '登录 / 账号',
      child: InkWell(
        customBorder: const CircleBorder(),
        onTap: onAvatar,
        child: Container(
          width: 32,
          height: 32,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            shape: BoxShape.circle,
            color: logged ? fade(acc.source.color, 0.78) : fade(Colors.white, 0.06),
            border: Border.all(color: logged ? fade(acc.source.color, 0.9) : AppColors.line),
          ),
          child: Text(
            logged
                ? (acc.displayName.isNotEmpty ? acc.displayName.characters.first : '?')
                : '登',
            style: TextStyle(
              fontSize: logged ? 13 : 12,
              fontWeight: FontWeight.w700,
              color: logged ? Colors.white : AppColors.dim,
            ),
          ),
        ),
      ),
    );
  }
}