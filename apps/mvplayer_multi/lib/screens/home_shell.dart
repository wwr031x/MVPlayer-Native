import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/platform_info.dart';
import '../theme.dart';
import '../widgets/common.dart';
import '../widgets/mini_player.dart';
import 'discover_page.dart';
import 'library_page.dart';
import 'search_page.dart';
import 'settings_page.dart';

/// 应用主壳：宽屏左侧导航 / 窄屏底部导航 + 底部迷你播放条 + 保活四页。
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _index = 0;
  late final List<Widget> _pages;

  @override
  void initState() {
    super.initState();
    _pages = [
      DiscoverPage(onOpenTab: _goTab),
      const SearchPage(),
      LibraryPage(onGoSearch: () => _goTab(1)),
      const SettingsPage(),
    ];
  }

  void _goTab(int index) {
    if (index == _index) return;
    setState(() => _index = index);
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final content = IndexedStack(index: _index, children: _pages);
    return Scaffold(
      backgroundColor: AppColors.bg,
      body: NeonBackground(
        child: SafeArea(
          bottom: false,
          child: LayoutBuilder(
            builder: (context, constraints) {
              final wide = constraints.maxWidth >= 900;
              if (wide) {
                return Row(
                  children: [
                    _SideNav(
                      index: _index,
                      onSelect: _goTab,
                      accent: app.accentColor,
                    ),
                    const VerticalDivider(width: 1, color: AppColors.line),
                    Expanded(
                      child: SafeArea(
                        top: false,
                        left: false,
                        child: Column(
                          children: [
                            Expanded(child: content),
                            const MiniPlayer(),
                            const SizedBox(height: 4),
                          ],
                        ),
                      ),
                    ),
                  ],
                );
              }
              return Column(
                children: [
                  Expanded(child: content),
                  const MiniPlayer(),
                  SafeArea(
                    top: false,
                    child: _BottomNav(
                      index: _index,
                      onSelect: _goTab,
                      accent: app.accentColor,
                    ),
                  ),
                ],
              );
            },
          ),
        ),
      ),
    );
  }
}

class _NavItemData {
  final IconData icon;
  final String label;
  const _NavItemData(this.icon, this.label);
}

const List<_NavItemData> _navItems = [
  _NavItemData(Icons.explore_rounded, '发现'),
  _NavItemData(Icons.search_rounded, '搜索'),
  _NavItemData(Icons.library_music_rounded, '我的音乐'),
  _NavItemData(Icons.tune_rounded, '设置'),
];

class _SideNav extends StatelessWidget {
  final int index;
  final ValueChanged<int> onSelect;
  final Color accent;

  const _SideNav({required this.index, required this.onSelect, required this.accent});

  @override
  Widget build(BuildContext context) {
    return Container(
      width: 196,
      color: fade(const Color(0xFF080D1F), 0.55),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Padding(
            padding: EdgeInsets.fromLTRB(16, 20, 12, 18),
            child: Row(
              children: [
                BrandMark(size: 34),
                SizedBox(width: 10),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'MVPlayer',
                        style: TextStyle(fontSize: 16.5, fontWeight: FontWeight.w900, letterSpacing: 0.3),
                      ),
                      SizedBox(height: 1),
                      Text(
                        '跨端预览版',
                        style: TextStyle(fontSize: 10, color: AppColors.muted),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
          for (var i = 0; i < _navItems.length; i++) _navButton(i),
          const Spacer(),
          Padding(
            padding: const EdgeInsets.fromLTRB(18, 0, 14, 18),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'v0.2.0 · $kPlatformLabel',
                  style: const TextStyle(fontSize: 10.5, color: AppColors.muted),
                ),
                const SizedBox(height: 3),
                Text(
                  'Android / iOS / macOS 同源',
                  style: TextStyle(fontSize: 9.5, color: fade(AppColors.muted, 0.75)),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _navButton(int i) {
    final item = _navItems[i];
    final selected = index == i;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 2.5),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(14),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: () => onSelect(i),
          child: AnimatedContainer(
            duration: const Duration(milliseconds: 200),
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 11),
            decoration: BoxDecoration(
              color: selected ? fade(accent, 0.14) : Colors.transparent,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(
                color: selected ? fade(accent, 0.32) : Colors.transparent,
              ),
            ),
            child: Row(
              children: [
                Icon(item.icon, size: 21, color: selected ? accent : AppColors.muted),
                const SizedBox(width: 11),
                Text(
                  item.label,
                  style: TextStyle(
                    fontSize: 13.5,
                    fontWeight: selected ? FontWeight.w800 : FontWeight.w500,
                    color: selected ? AppColors.text : AppColors.muted,
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _BottomNav extends StatelessWidget {
  final int index;
  final ValueChanged<int> onSelect;
  final Color accent;

  const _BottomNav({required this.index, required this.onSelect, required this.accent});

  @override
  Widget build(BuildContext context) {
    return Container(
      decoration: BoxDecoration(
        color: fade(const Color(0xFF080D1F), 0.94),
        border: const Border(top: BorderSide(color: AppColors.line)),
      ),
      padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceEvenly,
        children: List.generate(_navItems.length, (i) {
          final item = _navItems[i];
          final selected = index == i;
          return Expanded(
            child: InkWell(
              borderRadius: BorderRadius.circular(14),
              onTap: () => onSelect(i),
              child: Padding(
                padding: const EdgeInsets.symmetric(vertical: 3),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    AnimatedContainer(
                      duration: const Duration(milliseconds: 200),
                      padding: const EdgeInsets.symmetric(horizontal: 15, vertical: 3),
                      decoration: BoxDecoration(
                        color: selected ? fade(accent, 0.16) : Colors.transparent,
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: Icon(
                        item.icon,
                        size: 23,
                        color: selected ? accent : AppColors.muted,
                      ),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      item.label,
                      style: TextStyle(
                        fontSize: 10.5,
                        fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                        color: selected ? accent : AppColors.muted,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          );
        }),
      ),
    );
  }
}