import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/accounts.dart';
import '../core/app_info.dart';
import '../core/app_state.dart';
import '../core/models.dart';
import '../core/platform_services.dart';
import '../core/update_service.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/mini_player.dart';
import '../widgets/top_bar.dart';
import 'account_login_page.dart';
import 'changelog_page.dart';
import 'discover_page.dart';
import 'library_page.dart';
import 'onboarding_overlay.dart';
import 'plugin_center_page.dart';
import 'queue_sheet.dart';
import 'search_page.dart';
import 'settings_page.dart';

/// 应用主壳：Windows 同款顶栏（平台标签 + 搜索 + 工具图标 + 头像）+
/// 保活四页（首页 / 搜索 / 我的音乐 / 设置）+ 底部悬浮播放胶囊。
/// 桌面端接入全局快捷键、全屏与公告提示、启动动画与首次新手引导。
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _index = 0;
  AppState? _app;
  final GlobalKey<LibraryPageState> _libraryKey = GlobalKey<LibraryPageState>();
  final FocusNode _focusNode = FocusNode(debugLabel: 'home-shortcuts');
  late final List<Widget> _pages;
  bool _bootVisible = true;
  Timer? _bootTimer;

  @override
  void initState() {
    super.initState();
    _pages = [
      DiscoverPage(onOpenTab: _goTab, onOpenLibraryTab: _openLibraryTab),
      const SearchPage(),
      LibraryPage(key: _libraryKey, onGoSearch: () => _goTab(1)),
      const SettingsPage(),
    ];
    _bootTimer = Timer(const Duration(milliseconds: 1400), () {
      if (mounted) setState(() => _bootVisible = false);
    });
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final app = AppScope.of(context);
    if (!identical(app, _app)) {
      _app?.shellTabRequest.removeListener(_onTabRequest);
      _app = app;
      app.shellTabRequest.addListener(_onTabRequest);
    }
  }

  @override
  void dispose() {
    _bootTimer?.cancel();
    _focusNode.dispose();
    _app?.shellTabRequest.removeListener(_onTabRequest);
    super.dispose();
  }

  void _onTabRequest() {
    final req = _app?.shellTabRequest.value;
    if (req != null && mounted) {
      _goTab(req);
      _app?.shellTabRequest.value = null;
    }
  }

  void _openLibraryTab(int tab) {
    _libraryKey.currentState?.selectTab(tab);
    _goTab(2);
  }

  void _goTab(int index) {
    if (index < 0 || index >= _pages.length) return;
    if (index == _index) return;
    setState(() => _index = index);
  }

  void _openChangelog() {
    Navigator.of(context).push(fadeSlideRoute(const ChangelogPage()));
  }

  Future<void> _toggleFullscreen() async {
    final app = AppScope.read(context);
    final isFs = await PlatformServices.instance.toggleFullscreen();
    if (!mounted) return;
    if (!isMacOSClient) {
      app.showToast('当前平台窗口由系统管理全屏');
    } else {
      app.showToast(isFs ? '已进入全屏（F11 / Esc 退出）' : '已退出全屏');
    }
  }

  KeyEventResult _onKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
      return KeyEventResult.ignored;
    }
    final app = _app;
    if (app == null) return KeyEventResult.ignored;
    final key = event.logicalKey;
    final hk = HardwareKeyboard.instance;
    final ctrl = hk.isControlPressed || hk.isMetaPressed;
    final alt = hk.isAltPressed;
    final primary = FocusManager.instance.primaryFocus?.context?.widget;
    final editing = primary is EditableText;

    // 官方工具插件快捷键（与 Windows v1.0.7 工具命令一致）。
    if (ctrl && alt) {
      if (key == LogicalKeyboardKey.keyM) {
        unawaited(app.runPluginAction('mute'));
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.keyC) {
        unawaited(app.runPluginAction('copy-title'));
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.keyO) {
        unawaited(app.runPluginAction('open-dir'));
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.arrowUp) {
        unawaited(app.runPluginAction('vol-up'));
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.arrowDown) {
        unawaited(app.runPluginAction('vol-down'));
        return KeyEventResult.handled;
      }
    }

    if (key == LogicalKeyboardKey.escape) {
      final nav = Navigator.of(context);
      if (nav.canPop()) {
        nav.maybePop();
        return KeyEventResult.handled;
      }
      if (PlatformServices.instance.fullscreen.value) {
        unawaited(PlatformServices.instance.setFullscreen(false));
        return KeyEventResult.handled;
      }
      return KeyEventResult.ignored;
    }
    if (key == LogicalKeyboardKey.f11) {
      unawaited(_toggleFullscreen());
      return KeyEventResult.handled;
    }
    if (editing) return KeyEventResult.ignored;

    if (ctrl) {
      if (key == LogicalKeyboardKey.keyI) {
        app.toggleInfiniteMode();
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.keyF) {
        _goTab(1);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.keyM) {
        app.toggleMute();
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit1) {
        _goTab(0);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit2) {
        _goTab(1);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit3) {
        _goTab(2);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit4) {
        _goTab(3);
        return KeyEventResult.handled;
      }
      return KeyEventResult.ignored;
    }
    if (alt) return KeyEventResult.ignored;
    if (key == LogicalKeyboardKey.space) {
      unawaited(app.togglePlay());
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowLeft) {
      unawaited(app.seek(app.position - const Duration(seconds: 5)));
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowRight) {
      unawaited(app.seek(app.position + const Duration(seconds: 5)));
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowUp) {
      unawaited(app.setVolume(app.volume + 0.05));
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowDown) {
      unawaited(app.setVolume(app.volume - 0.05));
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.keyM) {
      app.toggleMute();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  void _showAccountSheet(BuildContext context) {
    final app = AppScope.read(context);
    showModalBottomSheet<void>(
      context: context,
      backgroundColor: AppColors.card,
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(18)),
      ),
      builder: (ctx) {
        return SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 14, 16, 16),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text('账号', style: TextStyle(fontSize: 16, fontWeight: FontWeight.w700)),
                const SizedBox(height: 4),
                const Text(
                  '登录态只保存在本机，不会写入安装包或上传。',
                  style: TextStyle(fontSize: 11.5, color: AppColors.dim),
                ),
                const SizedBox(height: 10),
                for (final source in MusicSource.values)
                  _AccountRow(
                    source: source,
                    account: app.accounts[source],
                    onTap: () {
                      Navigator.of(ctx).pop();
                      Navigator.of(context).push(
                        fadeSlideRoute(AccountLoginPage(source: source)),
                      );
                    },
                  ),
              ],
            ),
          ),
        );
      },
    );
  }

  Widget _bootOverlay(AppState app) {
    if (app.bootStyle == 'none' && !_bootVisible) return const SizedBox.shrink();
    final accent = app.accentColor;
    return Positioned.fill(
      child: IgnorePointer(
        child: AnimatedOpacity(
          opacity: _bootVisible && app.bootStyle != 'none' ? 1 : 0,
          duration: const Duration(milliseconds: 600),
          curve: Curves.easeOut,
          child: Container(
            color: AppColors.bg,
            alignment: Alignment.center,
            child: TweenAnimationBuilder<double>(
              tween: Tween(begin: 0, end: 1),
              duration: const Duration(milliseconds: 1200),
              curve: Curves.easeOutCubic,
              builder: (_, t, __) {
                if (app.bootStyle == 'ring') {
                  return Transform.scale(
                    scale: 0.7 + 0.3 * t,
                    child: Container(
                      width: 136,
                      height: 136,
                      alignment: Alignment.center,
                      decoration: BoxDecoration(
                        shape: BoxShape.circle,
                        border: Border.all(color: fade(accent, 0.75), width: 2),
                        boxShadow: [
                          BoxShadow(
                            color: fade(accent, 0.45),
                            blurRadius: 36 * t,
                            spreadRadius: 4 * t,
                          ),
                        ],
                      ),
                      child: const BrandMark(size: 64),
                    ),
                  );
                }
                return Transform(
                  alignment: Alignment.center,
                  transform: Matrix4.identity()
                    ..setEntry(3, 2, 0.0012)
                    ..rotateY((1 - t) * 1.1)
                    ..rotateX((1 - t) * 0.25)
                    ..scale(0.72 + 0.28 * t),
                  child: Container(
                    decoration: BoxDecoration(
                      borderRadius: BorderRadius.circular(24),
                      boxShadow: [
                        BoxShadow(
                          color: fade(accent, 0.5 * t),
                          blurRadius: 44,
                          spreadRadius: 2,
                        ),
                      ],
                    ),
                    child: const BrandMark(size: 92),
                  ),
                );
              },
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final content = IndexedStack(index: _index, children: _pages);
    return ValueListenableBuilder<bool>(
      valueListenable: PlatformServices.instance.fullscreen,
      builder: (context, isFs, _) {
        return Scaffold(
          backgroundColor: AppColors.bg,
          body: AppBackground(
            coverUrl: app.current?.coverUrl,
            accent: app.accentColor,
            child: SafeArea(
              bottom: false,
              child: Stack(
                fit: StackFit.expand,
                children: [
                  Focus(
                    focusNode: _focusNode,
                    autofocus: true,
                    onKeyEvent: _onKey,
                    child: Column(
                      children: [
                        WindowsTopBar(
                          activeTab: _index,
                          onOpenTab: _goTab,
                          onQueue: () => showQueuePanel(context),
                          onAvatar: () => _showAccountSheet(context),
                          onPlugins: () => Navigator.of(context).push(
                            fadeSlideRoute(const PluginCenterPage()),
                          ),
                          onFullscreen: _toggleFullscreen,
                          isFullscreen: isFs,
                          onChangelog: _openChangelog,
                        ),
                        if (app.updateNoticeVisible)
                          _UpdateBanner(
                            app: app,
                            onOpen: _openChangelog,
                          ),
                        Expanded(child: content),
                        const MiniPlayer(),
                      ],
                    ),
                  ),
                  _bootOverlay(app),
                  if (app.initialized && !app.onboardingDone)
                    OnboardingOverlay(onDone: () => app.completeOnboarding()),
                ],
              ),
            ),
          ),
        );
      },
    );
  }
}

class _UpdateBanner extends StatelessWidget {
  final AppState app;
  final VoidCallback onOpen;

  const _UpdateBanner({required this.app, required this.onOpen});

  @override
  Widget build(BuildContext context) {
    final latest = app.updateCheck?.latest;
    if (latest == null) return const SizedBox.shrink();
    final title = latest.name.trim().isEmpty ? latest.tagName : latest.name.trim();
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
      decoration: BoxDecoration(
        color: fade(app.accentColor, 0.12),
        border: Border(
          bottom: BorderSide(color: fade(app.accentColor, 0.28), width: 0.7),
        ),
      ),
      child: Row(
        children: [
          Icon(Icons.system_update_alt_rounded, size: 15, color: app.accentColor),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              '发现新版本 v${normalizeVersion(latest.version)} · $title',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontSize: 12, color: AppColors.soft),
            ),
          ),
          TextButton(
            onPressed: onOpen,
            style: TextButton.styleFrom(
              foregroundColor: app.accentColor,
              padding: const EdgeInsets.symmetric(horizontal: 8),
              minimumSize: const Size(0, 26),
              tapTargetSize: MaterialTapTargetSize.shrinkWrap,
            ),
            child: const Text('查看更新日志', style: TextStyle(fontSize: 12)),
          ),
          IconButton(
            tooltip: '忽略此版本提示',
            onPressed: app.dismissUpdateNotice,
            icon: const Icon(Icons.close_rounded, size: 15, color: AppColors.dim),
            padding: EdgeInsets.zero,
            constraints: const BoxConstraints(minWidth: 28, minHeight: 28),
          ),
        ],
      ),
    );
  }
}

class _AccountRow extends StatelessWidget {
  final MusicSource source;
  final PlatformAccount? account;
  final VoidCallback onTap;

  const _AccountRow({required this.source, required this.account, required this.onTap});

  @override
  Widget build(BuildContext context) {
    final logged = account?.loggedIn ?? false;
    return Material(
      color: Colors.transparent,
      borderRadius: BorderRadius.circular(12),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 10, horizontal: 4),
          child: Row(
            children: [
              Container(
                width: 10,
                height: 10,
                decoration: BoxDecoration(shape: BoxShape.circle, color: source.color),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(source.label, style: const TextStyle(fontSize: 13.5)),
              ),
              Text(
                logged ? account!.displayName : '未登录',
                style: TextStyle(
                  fontSize: 11.5,
                  color: logged ? AppColors.soft : AppColors.dim,
                ),
              ),
              const SizedBox(width: 4),
              const Icon(Icons.chevron_right_rounded, size: 18, color: AppColors.faint),
            ],
          ),
        ),
      ),
    );
  }
}