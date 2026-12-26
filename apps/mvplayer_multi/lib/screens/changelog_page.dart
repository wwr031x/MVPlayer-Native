import 'dart:async';

import 'package:flutter/material.dart';

import '../core/app_info.dart';
import '../core/app_state.dart';
import '../core/changelog_data.dart';
import '../core/update_service.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 更新日志与公告：内置公告 + 内置版本日志 + 在线 GitHub Releases 合并展示。
class ChangelogPage extends StatefulWidget {
  const ChangelogPage({super.key});

  @override
  State<ChangelogPage> createState() => _ChangelogPageState();
}

class _ChangelogPageState extends State<ChangelogPage> {
  bool _loading = true;
  String _onlineError = '';
  List<ChangelogEntry> _entries = List<ChangelogEntry>.of(kChangelogEntries);

  @override
  void initState() {
    super.initState();
    unawaited(_loadOnline());
  }

  Future<void> _loadOnline() async {
    if (mounted) {
      setState(() {
        _loading = true;
        _onlineError = '';
      });
    }
    try {
      final releases = await fetchGithubReleases();
      final merged = <ChangelogEntry>[...kChangelogEntries];
      final known = merged.map((e) => normalizeVersion(e.version)).toSet();
      for (final r in releases) {
        final tag = r.tagName.toLowerCase();
        final isCross = tag.contains('v0.') ||
            tag.contains('macos') ||
            r.assetNames.any((a) => a.toLowerCase().contains('macos'));
        if (!isCross) {
          // Windows 版本以 1.x 发布：仅用于补全版本历史里的日期/正文标题，不覆盖内置主日志。
          continue;
        }
        final ver = r.version;
        if (!known.add(normalizeVersion(ver))) continue;
        final lines = <ChangelogLine>[];
        for (final raw in r.body.split(RegExp(r'\r?\n'))) {
          final line = raw.trim();
          if (line.isEmpty) continue;
          lines.add(ChangelogLine(line.replaceFirst(RegExp(r'^[-*#\s]+'), '')));
        }
        merged.add(ChangelogEntry(
          version: 'v${normalizeVersion(ver)}',
          date: r.publishedAt.length >= 10 ? r.publishedAt.substring(0, 10) : '',
          title: r.name.trim().isEmpty ? 'GitHub Release ${r.tagName}' : r.name.trim(),
          lines: lines.isEmpty ? const [ChangelogLine('详见 GitHub Release 页面')] : lines,
        ));
      }
      merged.sort((a, b) => compareVersions(b.version, a.version));
      if (!mounted) return;
      setState(() {
        _entries = merged;
        _loading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _onlineError = '在线版本获取失败（已展示内置更新日志与公告）';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        title: const Text('更新日志与公告',
            style: TextStyle(fontSize: 17, fontWeight: FontWeight.w700)),
        actions: [
          IconButton(
            tooltip: '刷新在线版本',
            onPressed: _loading ? null : _loadOnline,
            icon: const Icon(Icons.refresh_rounded, size: 20),
          ),
          TextButton.icon(
            onPressed: app.checkingUpdate
                ? null
                : () async {
                    final res = await app.checkForUpdate();
                    if (!context.mounted) return;
                    if (res.hasUpdate) {
                      showDialog<void>(
                        context: context,
                        builder: (ctx) => AlertDialog(
                          title: const Text('发现新版本'),
                          content: Text(
                            '${res.message}\n当前版本：v${normalizeVersion(kAppVersion)}'
                            '${res.latest != null && res.latest!.tagName.isNotEmpty ? '\n最新发布：${res.latest!.tagName}' : ''}',
                          ),
                          actions: [
                            TextButton(
                              onPressed: () => Navigator.of(ctx).pop(),
                              child: const Text('稍后'),
                            ),
                            FilledButton(
                              onPressed: () {
                                Navigator.of(ctx).pop();
                                app.openReleasePage();
                              },
                              child: const Text('前往下载'),
                            ),
                          ],
                        ),
                      );
                    }
                  },
            icon: app.checkingUpdate
                ? const SizedBox(
                    width: 14,
                    height: 14,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  )
                : const Icon(Icons.system_update_alt_rounded, size: 18),
            label: const Text('检查更新', style: TextStyle(fontSize: 12.5)),
          ),
          const SizedBox(width: 6),
        ],
      ),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 920),
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              GlassCard(
                accent: app.accentColor,
                padding: const EdgeInsets.all(16),
                child: Row(
                  children: [
                    const BrandMark(size: 46),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          const Text(
                            '$kAppProduct · 当前版本 v$kAppVersion',
                            style: TextStyle(fontSize: 15, fontWeight: FontWeight.w800),
                          ),
                          const SizedBox(height: 4),
                          const Text(
                            '$kAppTagline · build $kAppBuild',
                            style: TextStyle(fontSize: 12, color: AppColors.dim),
                          ),
                          if (app.updateCheck != null && app.updateCheck!.message.isNotEmpty) ...[
                            const SizedBox(height: 4),
                            Text(
                              app.updateCheck!.message,
                              style: TextStyle(
                                fontSize: 11.5,
                                color: app.updateCheck!.hasUpdate
                                    ? app.accentColor
                                    : AppColors.dim,
                              ),
                            ),
                          ],
                        ],
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 18),
              const SectionTitle('公告', subtitle: '来自 MVPlayer 团队的版本与功能公告'),
              const SizedBox(height: 8),
              for (final a in kAnnouncements) ...[
                GlassCard(
                  padding: const EdgeInsets.all(14),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(
                        children: [
                          TagPill(a.tag, color: app.accentColor),
                          const SizedBox(width: 8),
                          Expanded(
                            child: Text(
                              a.title,
                              style: const TextStyle(
                                fontSize: 14,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                          ),
                          Text(
                            a.date,
                            style: const TextStyle(fontSize: 11, color: AppColors.faint),
                          ),
                        ],
                      ),
                      const SizedBox(height: 8),
                      Text(
                        a.body,
                        style: const TextStyle(
                          fontSize: 12.5,
                          height: 1.55,
                          color: AppColors.soft,
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 8),
              ],
              const SizedBox(height: 12),
              SectionTitle(
                '更新日志',
                subtitle: _loading ? '正在同步 GitHub Releases…' : '当前版本与历史版本改动',
                trailing: _onlineError.isEmpty
                    ? null
                    : Tooltip(
                        message: _onlineError,
                        child: const Icon(Icons.cloud_off_rounded,
                            size: 16, color: AppColors.amber),
                      ),
              ),
              const SizedBox(height: 8),
              for (final e in _entries) ...[
                _ChangelogCard(entry: e, accent: app.accentColor),
                const SizedBox(height: 8),
              ],
              const SizedBox(height: 8),
              Center(
                child: TextButton.icon(
                  onPressed: app.openReleasePage,
                  icon: const Icon(Icons.open_in_new_rounded, size: 15),
                  label: const Text('在 GitHub 查看全部 Release',
                      style: TextStyle(fontSize: 12)),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ChangelogCard extends StatelessWidget {
  final ChangelogEntry entry;
  final Color accent;

  const _ChangelogCard({required this.entry, required this.accent});

  @override
  Widget build(BuildContext context) {
    return GlassCard(
      padding: const EdgeInsets.all(14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 3),
                decoration: BoxDecoration(
                  color: fade(accent, 0.14),
                  borderRadius: BorderRadius.circular(14),
                  border: Border.all(color: fade(accent, 0.4)),
                ),
                child: Text(
                  entry.version,
                  style: TextStyle(
                    fontSize: 11.5,
                    fontWeight: FontWeight.w700,
                    color: accent,
                  ),
                ),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  entry.title,
                  style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w700),
                ),
              ),
              if (entry.date.isNotEmpty)
                Text(
                  entry.date,
                  style: const TextStyle(fontSize: 11, color: AppColors.faint),
                ),
            ],
          ),
          const SizedBox(height: 8),
          for (final line in entry.lines)
            Padding(
              padding: const EdgeInsets.only(bottom: 4),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  if (line.bullet)
                    Padding(
                      padding: const EdgeInsets.only(top: 6, right: 7),
                      child: Container(
                        width: 4,
                        height: 4,
                        decoration: BoxDecoration(
                          shape: BoxShape.circle,
                          color: fade(accent, 0.8),
                        ),
                      ),
                    ),
                  Expanded(
                    child: Text(
                      line.text,
                      style: const TextStyle(
                        fontSize: 12.2,
                        height: 1.5,
                        color: AppColors.soft,
                      ),
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}