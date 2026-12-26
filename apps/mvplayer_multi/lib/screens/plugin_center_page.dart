import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/plugin_system.dart';
import '../theme.dart';
import '../widgets/common.dart';
import 'stats_page.dart';

/// 跨端插件中心：按类型分组管理声明式插件（主题 / 可视化 / 歌词 / 工具栏 / 数据面板）。
class PluginCenterPage extends StatefulWidget {
  const PluginCenterPage({super.key});

  @override
  State<PluginCenterPage> createState() => _PluginCenterPageState();
}

class _PluginCenterPageState extends State<PluginCenterPage> {
  bool _busy = false;

  Future<void> _importFile() async {
    if (_busy) return;
    setState(() => _busy = true);
    final app = AppScope.read(context);
    try {
      final msg = await app.installPluginFromFile();
      if (!mounted) return;
      if (msg.isNotEmpty) {
        app.showToast(msg);
        _showSnack(msg);
      }
    } on PluginFormatException catch (e) {
      _showSnack(e.message, error: true);
    } catch (e) {
      _showSnack('导入失败：$e', error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _importUrlDialog() async {
    final app = AppScope.read(context);
    final ctrl = TextEditingController();
    String? error;
    var loading = false;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setDialogState) {
          Future<void> submit() async {
            if (loading) return;
            setDialogState(() {
              loading = true;
              error = null;
            });
            try {
              final msg = await app.installPluginFromUrl(ctrl.text);
              if (ctx.mounted) Navigator.of(ctx).pop(true);
              app.showToast(msg);
              _showSnack(msg);
            } on PluginFormatException catch (e) {
              setDialogState(() {
                loading = false;
                error = e.message;
              });
            } catch (e) {
              setDialogState(() {
                loading = false;
                error = '导入失败：$e';
              });
            }
          }

          return AlertDialog(
            backgroundColor: AppColors.card2,
            title: const Text('从网址导入插件'),
            content: SizedBox(
              width: 420,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    '填写插件清单（.json / .mvplugin）或 zip 插件包的直链地址，支持 GitHub Raw。',
                    style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.45),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: ctrl,
                    enabled: !loading,
                    autofocus: true,
                    keyboardType: TextInputType.url,
                    decoration: InputDecoration(
                      hintText: 'https://example.com/plugin.json',
                      errorText: error,
                      errorMaxLines: 3,
                      border: const OutlineInputBorder(),
                    ),
                    onSubmitted: (_) => submit(),
                  ),
                ],
              ),
            ),
            actions: [
              TextButton(
                onPressed: loading ? null : () => Navigator.of(ctx).pop(false),
                child: const Text('取消'),
              ),
              FilledButton.icon(
                onPressed: loading ? null : submit,
                icon: loading
                    ? const SizedBox(
                        width: 14,
                        height: 14,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : const Icon(Icons.download_rounded, size: 17),
                label: Text(loading ? '导入中…' : '导入'),
              ),
            ],
          );
        },
      ),
    );
    ctrl.dispose();
    if (ok == true && mounted) setState(() {});
  }

  Future<void> _removeExternal(InstalledPlugin p) async {
    final app = AppScope.read(context);
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: AppColors.card2,
        title: Text('移除插件「${p.def.name}」？'),
        content: const Text(
          '只会从本机插件列表移除，不会影响官方内置插件与已下载的插件文件。',
          style: TextStyle(fontSize: 13, color: AppColors.muted, height: 1.5),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('取消'),
          ),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: AppColors.pink),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('移除'),
          ),
        ],
      ),
    );
    if (ok == true) await app.removePlugin(p.def.id);
  }

  void _showSnack(String text, {bool error = false}) {
    if (!mounted) return;
    ScaffoldMessenger.of(context)
      ..clearSnackBars()
      ..showSnackBar(
        SnackBar(
          content: Text(text),
          backgroundColor: error ? AppColors.pink : null,
          behavior: SnackBarBehavior.floating,
        ),
      );
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final accent = app.accentColor;
    final externals = app.plugins.where((p) => !p.builtin).length;

    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        backgroundColor: Colors.transparent,
        elevation: 0,
        title: const Text('插件中心'),
      ),
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(16, 10, 16, 32),
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 700),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  GlassCard(
                    solid: true,
                    accent: accent,
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Container(
                              width: 40,
                              height: 40,
                              decoration: BoxDecoration(
                                color: fade(accent, 0.16),
                                borderRadius: BorderRadius.circular(13),
                              ),
                              child: Icon(Icons.extension_rounded, color: accent, size: 22),
                            ),
                            const SizedBox(width: 11),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  const Text(
                                    '跨端插件中心',
                                    style: TextStyle(fontSize: 16, fontWeight: FontWeight.w800),
                                  ),
                                  const SizedBox(height: 2),
                                  Text(
                                    '已启用 ${app.enabledPluginCount} / ${app.plugins.length} 个插件 · 第三方插件 $externals 个',
                                    style: const TextStyle(fontSize: 11.5, color: AppColors.muted),
                                  ),
                                ],
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 11),
                        const Text(
                          '跨端版使用声明式插件包（JSON / .mvplugin / 含 plugin.json 的 zip），可调整主题强调色、歌词字号与光晕、'
                          '可视化节拍律动色板、工具快捷命令与数据面板；不执行任意代码，安全且可审计。'
                          '同一种类型同时只生效优先级最高的已启用插件；Windows 端 DLL 插件（MuseViz / Overlay / Stats / Theme / Tools / 各平台音源）'
                          '在 macOS 均以官方内置跨端等价实现提供，可单独启停与持久化。',
                          style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
                        ),
                        const SizedBox(height: 13),
                        Wrap(
                          spacing: 9,
                          runSpacing: 9,
                          children: [
                            GradientButton(
                              label: _busy ? '导入中…' : '从文件导入插件',
                              icon: Icons.file_open_rounded,
                              fontSize: 13,
                              padding: const EdgeInsets.symmetric(horizontal: 15, vertical: 11),
                              onTap: _busy ? null : _importFile,
                            ),
                            GhostButton(
                              label: '从网址导入',
                              icon: Icons.link_rounded,
                              fontSize: 13,
                              onTap: _busy ? null : _importUrlDialog,
                            ),
                            GhostButton(
                              label: '打开插件目录',
                              icon: Icons.folder_open_rounded,
                              fontSize: 13,
                              onTap: () => app.openPluginDir(),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 18),
                  _buildOfficialTools(context, app, accent),
                  for (final type in PluginType.values) ..._buildGroup(app, type, accent),
                  const SizedBox(height: 4),
                  const SectionTitle('插件包格式'),
                  GlassCard(
                    solid: true,
                    padding: const EdgeInsets.all(14),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Text(
                          '一个插件就是一个 JSON 清单，或包含 plugin.json 的 zip 压缩包。id 需为 3–64 位小写字母/数字/点/下划线/连字符，'
                          'official.* 为官方保留命名空间。',
                          style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
                        ),
                        const SizedBox(height: 10),
                        Container(
                          width: double.infinity,
                          padding: const EdgeInsets.all(11),
                          decoration: BoxDecoration(
                            color: Colors.black.withAlpha(71),
                            borderRadius: BorderRadius.circular(12),
                            border: Border.all(color: fade(Colors.white, 0.08)),
                          ),
                          child: const SelectableText(
                            '{\n'
                            '  "id": "com.example.neon",\n'
                            '  "name": "霓虹夜色",\n'
                            '  "version": "1.0.0",\n'
                            '  "author": "你的名字",\n'
                            '  "type": "theme",\n'
                            '  "accent": "#FF4FD8",\n'
                            '  "description": "粉紫霓虹主题"\n'
                            '}',
                            style: TextStyle(
                              fontFamily: 'monospace',
                              fontSize: 11.5,
                              height: 1.45,
                              color: Color(0xFFBFD7FF),
                            ),
                          ),
                        ),
                        const SizedBox(height: 10),
                        const Text(
                          'type 可选：theme（accent）· visualizer（visualIntensity、palette）· lyric（lyricScale、lyricGlow）· '
                          'tools（actions：mute / copy-title / open-dir / vol-up / vol-down / clear_lyric_cache / toggle_translation / '
                          'cycle_play_mode / clear_search_history / clear_recent）· stats。platform 与 overlay 为官方保留类型。',
                          style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.5),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  List<Widget> _buildGroup(AppState app, PluginType type, Color accent) {
    final items = app.plugins.where((p) => p.def.type == type).toList();
    if (items.isEmpty) return const [];
    InstalledPlugin? active;
    for (final p in items) {
      if (p.enabled) {
        active = p;
        break;
      }
    }
    return [
      SectionTitle(type.label, subtitle: _typeHint(type)),
      GlassCard(
        solid: true,
        padding: EdgeInsets.zero,
        child: Column(
          children: [
            for (var i = 0; i < items.length; i++) ...[
              if (i > 0) const Divider(height: 1),
              _PluginTile(
                plugin: items[i],
                active: active?.def.id == items[i].def.id,
                accent: accent,
                onToggle: (v) => app.setPluginEnabled(items[i].def.id, v),
                onRemove: items[i].builtin ? null : () => _removeExternal(items[i]),
              ),
            ],
          ],
        ),
      ),
      const SizedBox(height: 18),
    ];
  }

  Widget _buildOfficialTools(BuildContext context, AppState app, Color accent) {
    final actions = app.toolActions;
    final statsOn = app.statsPluginEnabled;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const SectionTitle('官方工具命令', subtitle: '由 Tools 插件提供 · 快捷键 Cmd/Ctrl+Alt+M / C / O / ↑ / ↓'),
        GlassCard(
          solid: true,
          padding: const EdgeInsets.all(14),
          accent: accent,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (actions.isEmpty)
                const Text(
                  '工具插件已全部停用：启用「官方工具 · 快捷命令」后可在此运行静音、复制歌曲信息、打开目录与音量调节命令。',
                  style: TextStyle(fontSize: 12, color: AppColors.muted, height: 1.5),
                )
              else
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    for (final a in actions)
                      GhostButton(
                        label: a.label,
                        icon: _actionIcon(a.id),
                        fontSize: 12,
                        color: accent,
                        onTap: () async {
                          final msg = await app.runPluginAction(a.id);
                          _showSnack(msg);
                        },
                      ),
                  ],
                ),
              const SizedBox(height: 12),
              Row(
                children: [
                  GradientButton(
                    label: '打开运行统计页',
                    icon: Icons.insights_rounded,
                    fontSize: 12.5,
                    color: accent,
                    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 9),
                    onTap: statsOn
                        ? () => Navigator.of(context).push(
                              fadeSlideRoute(const StatsPage()),
                            )
                        : null,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      statsOn
                          ? '官方统计插件已启用：查看本次播放、时长、内存与均衡器 8 段频段增益。'
                          : '官方统计插件已停用：启用「官方统计 · 运行面板」后可打开运行统计页。',
                      style: const TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.4),
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),
        const SizedBox(height: 18),
      ],
    );
  }

  IconData _actionIcon(String id) {
    switch (id) {
      case 'mute':
        return Icons.volume_off_rounded;
      case 'copy-title':
        return Icons.copy_rounded;
      case 'open-dir':
        return Icons.folder_open_rounded;
      case 'vol-up':
        return Icons.volume_up_rounded;
      case 'vol-down':
        return Icons.volume_down_rounded;
      case 'clear_lyric_cache':
        return Icons.cleaning_services_rounded;
      case 'toggle_translation':
        return Icons.translate_rounded;
      case 'cycle_play_mode':
        return Icons.repeat_rounded;
      case 'clear_search_history':
        return Icons.history_toggle_off_rounded;
      case 'clear_recent':
        return Icons.delete_sweep_rounded;
    }
    return Icons.bolt_rounded;
  }

  String _typeHint(PluginType type) {
    switch (type) {
      case PluginType.theme:
        return '覆盖或混入全局强调色（官方默认：琥珀）';
      case PluginType.visualizer:
        return 'MuseViz 官方等价实现：解锁 Mineradio 封面 / 群唱舞台 / 莫比乌斯环与节拍色板';
      case PluginType.lyric:
        return '调整播放页歌词的字号与光晕（第三方插件）';
      case PluginType.tools:
        return '提供静音、复制歌曲信息、打开插件目录、音量调节与快捷命令';
      case PluginType.stats:
        return '在插件中心与设置页展示运行统计面板入口';
      case PluginType.platform:
        return '四平台音源插件：停用后对应平台的搜索、歌单与取流入口隐藏';
      case PluginType.overlay:
        return '官方叠加层：播放页与可视化舞台显示时钟与节拍点';
    }
  }
}

class _PluginTile extends StatelessWidget {
  final InstalledPlugin plugin;
  final bool active;
  final Color accent;
  final ValueChanged<bool> onToggle;
  final VoidCallback? onRemove;

  const _PluginTile({
    required this.plugin,
    required this.active,
    required this.accent,
    required this.onToggle,
    this.onRemove,
  });

  @override
  Widget build(BuildContext context) {
    final def = plugin.def;
    final tint = plugin.enabled ? accent : AppColors.muted;
    return Padding(
      padding: const EdgeInsets.fromLTRB(13, 12, 8, 12),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            width: 38,
            height: 38,
            decoration: BoxDecoration(
              color: fade(tint, 0.14),
              borderRadius: BorderRadius.circular(12),
            ),
            child: Icon(def.type.icon, size: 20, color: tint),
          ),
          const SizedBox(width: 11),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 6,
                  runSpacing: 4,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                      def.name,
                      style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w700),
                    ),
                    TagPill(plugin.builtin ? '官方内置' : '第三方', color: plugin.builtin ? AppColors.cyan : AppColors.violet),
                    if (active) const TagPill('生效中', color: AppColors.green),
                    if (def.accent != null)
                      Container(
                        width: 12,
                        height: 12,
                        decoration: BoxDecoration(
                          color: def.accent,
                          shape: BoxShape.circle,
                          border: Border.all(color: Colors.white70, width: 1),
                        ),
                      ),
                  ],
                ),
                const SizedBox(height: 3),
                Text(
                  'v${def.version}${def.author.isEmpty ? '' : ' · ${def.author}'}',
                  style: const TextStyle(fontSize: 11, color: AppColors.muted),
                ),
                if (def.description.isNotEmpty) ...[
                  const SizedBox(height: 5),
                  Text(
                    def.description,
                    style: const TextStyle(fontSize: 12.2, color: AppColors.muted, height: 1.45),
                  ),
                ],
                const SizedBox(height: 6),
                Text(
                  def.summary,
                  style: TextStyle(fontSize: 11.5, color: fade(accent, plugin.enabled ? 0.95 : 0.5), fontWeight: FontWeight.w600),
                ),
              ],
            ),
          ),
          Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Switch.adaptive(
                value: plugin.enabled,
                activeColor: accent,
                onChanged: onToggle,
              ),
              if (onRemove != null)
                IconButton(
                  tooltip: '移除插件',
                  visualDensity: VisualDensity.compact,
                  icon: const Icon(Icons.delete_outline_rounded, size: 19, color: AppColors.pink),
                  onPressed: onRemove,
                ),
            ],
          ),
        ],
      ),
    );
  }
}