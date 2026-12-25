import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'now_playing_page.dart';

/// 搜索页：三源聚合搜索、来源筛选、搜索历史、结果交错展示与跨源去重提示。
class SearchPage extends StatefulWidget {
  const SearchPage({super.key});

  @override
  State<SearchPage> createState() => _SearchPageState();
}

class _SearchPageState extends State<SearchPage> {
  final TextEditingController _controller = TextEditingController();
  final FocusNode _focus = FocusNode();
  MusicSource? _only;
  String _lastExternalQuery = '';

  @override
  void initState() {
    super.initState();
    _controller.addListener(_onTextChanged);
    _focus.addListener(_onFocusChanged);
  }

  void _onTextChanged() {
    if (mounted) setState(() {});
  }

  void _onFocusChanged() {
    if (mounted) setState(() {});
  }

  @override
  void dispose() {
    _controller.removeListener(_onTextChanged);
    _focus.removeListener(_onFocusChanged);
    _controller.dispose();
    _focus.dispose();
    super.dispose();
  }

  Future<void> _submit([String? raw]) async {
    final text = (raw ?? _controller.text).trim();
    if (text.isEmpty) {
      AppScope.read(context).showToast('请输入搜索关键词');
      return;
    }
    if (_controller.text != text) {
      _controller.value = TextEditingValue(
        text: text,
        selection: TextSelection.collapsed(offset: text.length),
      );
    }
    _focus.unfocus();
    await AppScope.read(context).search(text, only: _only);
  }

  void _searchKeyword(String keyword) {
    _controller.value = TextEditingValue(
      text: keyword,
      selection: TextSelection.collapsed(offset: keyword.length),
    );
    _submit(keyword);
  }

  void _selectSource(MusicSource? src) {
    setState(() => _only = src);
    final q = _controller.text.trim();
    if (q.isNotEmpty) {
      _focus.unfocus();
      AppScope.read(context).search(q, only: src);
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    if (app.searchQuery.isNotEmpty && app.searchQuery != _lastExternalQuery) {
      _lastExternalQuery = app.searchQuery;
      if (_controller.text != app.searchQuery) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (!mounted) return;
          if (_controller.text != app.searchQuery) {
            _controller.value = TextEditingValue(
              text: app.searchQuery,
              selection: TextSelection.collapsed(offset: app.searchQuery.length),
            );
          }
          if (_only != null) setState(() => _only = null);
        });
      }
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Padding(
          padding: EdgeInsets.fromLTRB(16, 12, 16, 8),
          child: Row(
            children: [
              BrandMark(size: 32),
              SizedBox(width: 9),
              Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    '搜索',
                    style: TextStyle(fontSize: 20, fontWeight: FontWeight.w900),
                  ),
                  Text(
                    '网易云 · QQ音乐 · 酷狗 三源聚合',
                    style: TextStyle(fontSize: 10.5, color: AppColors.muted),
                  ),
                ],
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: _searchBar(app),
        ),
        const SizedBox(height: 8),
        SizedBox(height: 36, child: _filterBar(app)),
        const SizedBox(height: 2),
        Expanded(child: _body(context, app)),
      ],
    );
  }

  Widget _searchBar(AppState app) {
    final hasText = _controller.text.isNotEmpty;
    final focused = _focus.hasFocus;
    return Container(
      padding: const EdgeInsets.fromLTRB(13, 3, 5, 3),
      decoration: glassBox(
        accent: focused ? AppColors.cyan : null,
        radius: 17,
        solid: true,
        shadow: focused,
      ),
      child: Row(
        children: [
          Icon(Icons.search_rounded, size: 20, color: focused ? AppColors.cyan : AppColors.muted),
          const SizedBox(width: 7),
          Expanded(
            child: TextField(
              controller: _controller,
              focusNode: _focus,
              textInputAction: TextInputAction.search,
              onSubmitted: (_) => _submit(),
              cursorColor: AppColors.cyan,
              style: const TextStyle(fontSize: 14.5, color: AppColors.text),
              decoration: const InputDecoration(
                isCollapsed: true,
                filled: false,
                border: InputBorder.none,
                enabledBorder: InputBorder.none,
                focusedBorder: InputBorder.none,
                hintText: '搜索歌曲 / 歌手 / 专辑',
                contentPadding: EdgeInsets.symmetric(vertical: 12),
              ),
            ),
          ),
          if (hasText)
            IconButton(
              tooltip: '清空',
              visualDensity: VisualDensity.compact,
              onPressed: () {
                _controller.clear();
                _focus.requestFocus();
              },
              icon: const Icon(Icons.cancel_rounded, size: 18, color: AppColors.muted),
            ),
          GradientButton(
            label: '搜索',
            fontSize: 12.5,
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 9),
            onTap: () => _submit(),
          ),
        ],
      ),
    );
  }

  Widget _filterBar(AppState app) {
    final items = <(MusicSource?, String)>[
      (null, '全部'),
      (MusicSource.netease, '网易云'),
      (MusicSource.qq, 'QQ音乐'),
      (MusicSource.kugou, '酷狗'),
      (MusicSource.qishui, '汽水 · 适配中'),
    ];
    return ListView.separated(
      scrollDirection: Axis.horizontal,
      padding: const EdgeInsets.symmetric(horizontal: 16),
      itemCount: items.length,
      separatorBuilder: (_, __) => const SizedBox(width: 7),
      itemBuilder: (context, index) {
        final item = items[index];
        final selected = _only == item.$1;
        final color = item.$1?.color ?? AppColors.cyan;
        return Material(
          color: selected ? fade(color, 0.16) : fade(Colors.white, 0.04),
          borderRadius: BorderRadius.circular(11),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            onTap: () => _selectSource(item.$1),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 12),
              alignment: Alignment.center,
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(11),
                border: Border.all(
                  color: selected ? fade(color, 0.5) : AppColors.line,
                ),
              ),
              child: Text(
                item.$2,
                style: TextStyle(
                  fontSize: 12.2,
                  fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                  color: selected ? color : AppColors.muted,
                ),
              ),
            ),
          ),
        );
      },
    );
  }

  Widget _body(BuildContext context, AppState app) {
    final typedEmpty = _controller.text.trim().isEmpty && !app.searching;
    if (typedEmpty) return _exploreView(app);
    if (app.searching && app.results.isEmpty) return _loadingView();
    if (app.results.isEmpty) return _emptyResultView(app);
    return _resultView(context, app);
  }

  Widget _exploreView(AppState app) {
    const suggestions = ['起风了', '晴天', '孤勇者', 'Faded', 'phonk', '夜曲', 'counting stars', '周杰伦'];
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
      children: [
        if (app.searchHistory.isNotEmpty) ...[
          SectionTitle(
            '搜索历史',
            trailing: TextButton(
              onPressed: app.clearSearchHistory,
              style: TextButton.styleFrom(foregroundColor: AppColors.muted),
              child: const Text('清空', style: TextStyle(fontSize: 12.5)),
            ),
          ),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: app.searchHistory.map((kw) => _historyChip(app, kw)).toList(),
          ),
          const SizedBox(height: 22),
        ] else ...[
          const GlassCard(
            solid: true,
            padding: EdgeInsets.all(14),
            child: Row(
              children: [
                Icon(Icons.tips_and_updates_rounded, size: 19, color: AppColors.cyan),
                SizedBox(width: 9),
                Expanded(
                  child: Text(
                    '输入歌名、歌手或专辑开始搜索；搜索历史会自动保存在本机。',
                    style: TextStyle(fontSize: 12.5, color: AppColors.muted, height: 1.45),
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 22),
        ],
        const SectionTitle('试试这些', subtitle: '点击关键词即刻三源聚合搜索'),
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: suggestions.map((kw) {
            return Material(
              color: fade(Colors.white, 0.045),
              borderRadius: BorderRadius.circular(12),
              clipBehavior: Clip.antiAlias,
              child: InkWell(
                onTap: () => _searchKeyword(kw),
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 13, vertical: 9),
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(12),
                    border: Border.all(color: AppColors.line),
                  ),
                  child: Text(
                    kw,
                    style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                  ),
                ),
              ),
            );
          }).toList(),
        ),
        const SizedBox(height: 24),
        const GlassCard(
          accent: AppColors.violet,
          solid: true,
          padding: EdgeInsets.all(15),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Icon(Icons.hub_rounded, size: 17, color: AppColors.violet),
                  SizedBox(width: 7),
                  Text(
                    '搜索结果说明',
                    style: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w800),
                  ),
                ],
              ),
              SizedBox(height: 9),
              _Bullet(text: '各来源结果轮流交错展示，完整看完三个平台的命中'),
              _Bullet(text: '同名歌曲按“歌名 + 主歌手”软去重合并，优先保留可直接播放的网易云音源'),
              _Bullet(text: '带 VIP 标签的歌曲需要会员；带“需登录”标签的 QQ / 酷狗歌曲点播时会自动到网易云匹配同名曲'),
              _Bullet(text: '汽水音乐跨端签名与登录仍在适配中，Windows 版已完整接入'),
            ],
          ),
        ),
      ],
    );
  }

  Widget _historyChip(AppState app, String kw) {
    return Material(
      color: fade(AppColors.cyan, 0.07),
      borderRadius: BorderRadius.circular(12),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: () => _searchKeyword(kw),
        child: Container(
          padding: const EdgeInsets.fromLTRB(11, 7, 5, 7),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: fade(AppColors.cyan, 0.2)),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Icon(Icons.history_rounded, size: 13, color: AppColors.muted),
              const SizedBox(width: 5),
              Text(
                kw,
                style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
              ),
              const SizedBox(width: 3),
              InkWell(
                borderRadius: BorderRadius.circular(10),
                onTap: () => app.removeSearchHistory(kw),
                child: const Padding(
                  padding: EdgeInsets.all(3),
                  child: Icon(Icons.close_rounded, size: 13, color: AppColors.muted),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _loadingView() {
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
      children: [
        const Row(
          children: [
            SizedBox(width: 14, height: 14, child: CircularProgressIndicator(strokeWidth: 2)),
            SizedBox(width: 8),
            Text(
              '正在并行搜索网易云、QQ音乐、酷狗…',
              style: TextStyle(fontSize: 12.5, color: AppColors.muted),
            ),
          ],
        ),
        const SizedBox(height: 14),
        ...List.generate(6, (i) => Padding(
          padding: const EdgeInsets.only(bottom: 8),
          child: GlassCard(
            radius: 18,
            solid: true,
            padding: const EdgeInsets.all(11),
            child: Row(
              children: [
                Container(
                  width: 52,
                  height: 52,
                  decoration: BoxDecoration(
                    color: fade(Colors.white, 0.06),
                    borderRadius: BorderRadius.circular(12),
                  ),
                ),
                const SizedBox(width: 11),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Container(
                        width: 140.0 + (i % 3) * 28,
                        height: 12,
                        decoration: BoxDecoration(
                          color: fade(Colors.white, 0.08),
                          borderRadius: BorderRadius.circular(6),
                        ),
                      ),
                      const SizedBox(height: 8),
                      Container(
                        width: 96.0 + (i % 2) * 30,
                        height: 10,
                        decoration: BoxDecoration(
                          color: fade(Colors.white, 0.05),
                          borderRadius: BorderRadius.circular(5),
                        ),
                      ),
                      const SizedBox(height: 8),
                      Container(
                        width: 54,
                        height: 10,
                        decoration: BoxDecoration(
                          color: fade(AppColors.cyan, 0.10),
                          borderRadius: BorderRadius.circular(5),
                        ),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        )),
      ],
    );
  }

  Widget _notices(List<SearchNotice> notices) {
    if (notices.isEmpty) return const SizedBox.shrink();
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Column(
        children: notices.map((n) {
          final color = n.error ? AppColors.amber : AppColors.cyan;
          return Padding(
            padding: const EdgeInsets.only(bottom: 6),
            child: GlassCard(
              accent: color,
              radius: 12,
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Padding(
                    padding: const EdgeInsets.only(top: 1),
                    child: Icon(
                      n.error ? Icons.wifi_off_rounded : Icons.info_outline_rounded,
                      size: 14,
                      color: color,
                    ),
                  ),
                  const SizedBox(width: 7),
                  Expanded(
                    child: Text(
                      '${n.source}：${n.message}',
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.45),
                    ),
                  ),
                ],
              ),
            ),
          );
        }).toList(),
      ),
    );
  }

  Widget _emptyResultView(AppState app) {
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
      children: [
        if (app.notices.isNotEmpty) _notices(app.notices),
        const SizedBox(height: 8),
        EmptyState(
          icon: Icons.search_off_rounded,
          title: '没有找到「${app.searchQuery}」',
          subtitle: app.notices.isNotEmpty
              ? '部分来源请求失败或仍在适配，可检查网络后重试，或切换到“全部”来源'
              : '换个关键词试试，比如只输入歌名或歌手的一部分',
          action: GradientButton(
            label: '重新搜索',
            icon: Icons.refresh_rounded,
            onTap: () => app.search(app.searchQuery, only: _only),
          ),
        ),
      ],
    );
  }

  Widget _resultView(BuildContext context, AppState app) {
    final results = app.results;
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 6, 16, 24),
      children: [
        Padding(
          padding: const EdgeInsets.only(bottom: 8),
          child: Row(
            children: [
              Text(
                '找到 ${results.length} 首',
                style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w700),
              ),
              const SizedBox(width: 6),
              Text(
                '「${app.searchQuery}」',
                style: const TextStyle(fontSize: 12, color: AppColors.muted),
              ),
              const Spacer(),
              if (app.searching)
                const Row(
                  children: [
                    SizedBox(width: 11, height: 11, child: CircularProgressIndicator(strokeWidth: 1.8)),
                    SizedBox(width: 6),
                    Text('加载中', style: TextStyle(fontSize: 11, color: AppColors.muted)),
                  ],
                )
              else
                Text(
                  _sourceSummary(results),
                  style: const TextStyle(fontSize: 11, color: AppColors.muted),
                ),
            ],
          ),
        ),
        _notices(app.notices),
        ...results.asMap().entries.map((entry) {
          final index = entry.key;
          final song = entry.value;
          return SongTile(
            song: song,
            onTap: () {
              app.playFromList(results, index);
              openNowPlayingPage(context);
            },
          );
        }),
        if (results.isNotEmpty) ...[
          const SizedBox(height: 8),
          Center(
            child: Text(
              '已展示全部 ${results.length} 首结果 · 跨源同名曲已自动合并',
              style: TextStyle(fontSize: 11, color: fade(AppColors.muted, 0.8)),
            ),
          ),
        ],
      ],
    );
  }

  String _sourceSummary(List<Song> results) {
    final counts = <MusicSource, int>{};
    for (final s in results) {
      counts[s.source] = (counts[s.source] ?? 0) + 1;
    }
    final parts = <String>[];
    for (final src in kSearchSources) {
      final c = counts[src];
      if (c != null && c > 0) parts.add('${src.shortLabel} $c');
    }
    return parts.join(' · ');
  }
}

class _Bullet extends StatelessWidget {
  final String text;
  const _Bullet({required this.text});

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(bottom: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Padding(
            padding: EdgeInsets.only(top: 6),
            child: Icon(Icons.circle, size: 4, color: AppColors.cyan),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              text,
              style: const TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
            ),
          ),
        ],
      ),
    );
  }
}