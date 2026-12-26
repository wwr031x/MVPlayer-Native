import 'package:flutter/material.dart';

import '../core/accounts.dart';
import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/mini_player.dart';
import '../widgets/top_bar.dart';
import 'account_login_page.dart';
import 'discover_page.dart';
import 'library_page.dart';
import 'plugin_center_page.dart';
import 'queue_sheet.dart';
import 'search_page.dart';
import 'settings_page.dart';

/// 应用主壳：Windows 同款顶栏（平台标签 + 搜索 + 工具图标 + 头像）+
/// 保活四页（首页 / 搜索 / 我的音乐 / 设置）+ 底部悬浮播放胶囊。
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _index = 0;
  AppState? _app;
  final GlobalKey<LibraryPageState> _libraryKey = GlobalKey<LibraryPageState>();
  late final List<Widget> _pages;

  @override
  void initState() {
    super.initState();
    _pages = [
      DiscoverPage(onOpenTab: _goTab, onOpenLibraryTab: _openLibraryTab),
      const SearchPage(),
      LibraryPage(key: _libraryKey, onGoSearch: () => _goTab(1)),
      const SettingsPage(),
    ];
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

  @override
  void dispose() {
    _app?.shellTabRequest.removeListener(_onTabRequest);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final content = IndexedStack(index: _index, children: _pages);
    return Scaffold(
      backgroundColor: AppColors.bg,
      body: AppBackground(
        coverUrl: app.current?.coverUrl,
        accent: app.accentColor,
        child: SafeArea(
          bottom: false,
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
              ),
              Expanded(child: content),
              const MiniPlayer(),
            ],
          ),
        ),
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