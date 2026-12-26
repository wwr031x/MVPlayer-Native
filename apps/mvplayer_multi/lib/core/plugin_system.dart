import 'dart:convert';
import 'dart:typed_data';

import 'package:archive/archive.dart';
import 'package:flutter/material.dart';

/// 跨端插件类型。跨端版不加载 Windows 的 .NET DLL，而使用可审计的声明式插件包：
/// 插件只能声明主题色、歌词样式、可视化参数与内置工具命令，不执行任意代码。
enum PluginType { theme, visualizer, lyric, tools, stats }

extension PluginTypeX on PluginType {
  String get id => name;

  String get label {
    switch (this) {
      case PluginType.theme:
        return '主题美化';
      case PluginType.visualizer:
        return '可视化';
      case PluginType.lyric:
        return '歌词样式';
      case PluginType.tools:
        return '工具栏';
      case PluginType.stats:
        return '数据面板';
    }
  }

  IconData get icon {
    switch (this) {
      case PluginType.theme:
        return Icons.palette_rounded;
      case PluginType.visualizer:
        return Icons.auto_awesome_rounded;
      case PluginType.lyric:
        return Icons.lyrics_rounded;
      case PluginType.tools:
        return Icons.build_circle_rounded;
      case PluginType.stats:
        return Icons.insights_rounded;
    }
  }

  static PluginType? parse(String? raw) {
    for (final t in PluginType.values) {
      if (t.id == raw) return t;
    }
    return null;
  }
}

class PluginActionDef {
  final String id;
  final String label;
  final String icon;

  const PluginActionDef({required this.id, required this.label, this.icon = ''});

  Map<String, dynamic> toJson() => {'id': id, 'label': label, 'icon': icon};

  factory PluginActionDef.fromJson(Map<String, dynamic> json) => PluginActionDef(
        id: '${json['id'] ?? ''}',
        label: '${json['label'] ?? ''}',
        icon: '${json['icon'] ?? ''}',
      );
}

/// 插件声明的全部能力；同一时间同一种类型只有排序最靠前的已启用插件生效。
class MvPluginDef {
  final String id;
  final String name;
  final String version;
  final String author;
  final String description;
  final PluginType type;
  final Color? accent;
  final double? lyricScale;
  final double? lyricGlow;
  final double? visualIntensity;
  final List<Color> palette;
  final List<PluginActionDef> actions;

  const MvPluginDef({
    required this.id,
    required this.name,
    this.version = '1.0.0',
    this.author = '',
    this.description = '',
    required this.type,
    this.accent,
    this.lyricScale,
    this.lyricGlow,
    this.visualIntensity,
    this.palette = const [],
    this.actions = const [],
  });

  Map<String, dynamic> toJson() => {
        'id': id,
        'name': name,
        'version': version,
        'author': author,
        'description': description,
        'type': type.id,
        if (accent != null) 'accent': colorToHex(accent!),
        if (lyricScale != null) 'lyricScale': lyricScale,
        if (lyricGlow != null) 'lyricGlow': lyricGlow,
        if (visualIntensity != null) 'visualIntensity': visualIntensity,
        if (palette.isNotEmpty) 'palette': palette.map(colorToHex).toList(),
        if (actions.isNotEmpty) 'actions': actions.map((e) => e.toJson()).toList(),
      };

  String get summary {
    switch (type) {
      case PluginType.theme:
        return '强调色 ${accent == null ? '默认' : colorToHex(accent!)}';
      case PluginType.lyric:
        return '字号 ×${(lyricScale ?? 1.0).toStringAsFixed(2)} · 光晕 ×${(lyricGlow ?? 1.0).toStringAsFixed(2)}';
      case PluginType.visualizer:
        return '律动强度 ×${(visualIntensity ?? 1.0).toStringAsFixed(2)} · ${palette.length} 色律动色板';
      case PluginType.tools:
        return '${actions.length} 个快捷命令';
      case PluginType.stats:
        return '在设置与发现页展示本机聆听统计';
    }
  }
}

class InstalledPlugin {
  final MvPluginDef def;
  final bool builtin;
  final bool enabled;

  const InstalledPlugin({
    required this.def,
    required this.builtin,
    required this.enabled,
  });

  InstalledPlugin copyWith({bool? enabled}) =>
      InstalledPlugin(def: def, builtin: builtin, enabled: enabled ?? this.enabled);

  Map<String, dynamic> toJson() => {
        ...def.toJson(),
        'builtin': builtin,
        'enabled': enabled,
      };

  factory InstalledPlugin.fromJson(Map<String, dynamic> json) {
    final def = MvPluginDef(
      id: '${json['id'] ?? ''}',
      name: '${json['name'] ?? ''}',
      version: '${json['version'] ?? '1.0.0'}',
      author: '${json['author'] ?? ''}',
      description: '${json['description'] ?? ''}',
      type: PluginTypeX.parse(json['type'] as String?) ?? PluginType.tools,
      accent: parseHexColor(json['accent'] as String?),
      lyricScale: (json['lyricScale'] as num?)?.toDouble(),
      lyricGlow: (json['lyricGlow'] as num?)?.toDouble(),
      visualIntensity: (json['visualIntensity'] as num?)?.toDouble(),
      palette: ((json['palette'] as List?) ?? const [])
          .map((e) => parseHexColor('$e'))
          .whereType<Color>()
          .toList(),
      actions: ((json['actions'] as List?) ?? const [])
          .whereType<Map>()
          .map((e) => PluginActionDef.fromJson(e.map((k, v) => MapEntry('$k', v))))
          .toList(),
    );
    return InstalledPlugin(
      def: def,
      builtin: json['builtin'] == true,
      enabled: json['enabled'] != false,
    );
  }
}

const List<MvPluginDef> kBuiltinPlugins = [
  MvPluginDef(
    id: 'official.theme.aurora',
    name: '官方主题 · 极光紫',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '将全局强调色与可视化高光切换为极光紫，适合夜间聆听；封面主色仍会参与混合。',
    type: PluginType.theme,
    accent: Color(0xFFB388FF),
  ),
  MvPluginDef(
    id: 'official.visual.museviz',
    name: '官方可视化 · MuseViz 律动',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '为 3D 舞台、莫比乌斯环和封面之境注入更强的节拍律动与粉青紫三色霓虹色板。',
    type: PluginType.visualizer,
    visualIntensity: 1.35,
    palette: [Color(0xFFFF4FD8), Color(0xFF46E3FF), Color(0xFF8B5CF6)],
  ),
  MvPluginDef(
    id: 'official.lyric.overlay',
    name: '官方歌词 · 舞台悬浮',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '放大当前歌词并加强光晕，形成舞台悬浮式歌词焦点，长句自动两行省略保持版面。',
    type: PluginType.lyric,
    lyricScale: 1.15,
    lyricGlow: 1.85,
  ),
  MvPluginDef(
    id: 'official.stats.panel',
    name: '官方数据 · 聆听统计',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '在本机统计收藏、最近播放、本地曲库、搜索历史与队列数量，并在设置页展示数据面板。',
    type: PluginType.stats,
  ),
  MvPluginDef(
    id: 'official.tools.quick',
    name: '官方工具 · 快捷合集',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '在设置页增加快捷工具栏：清理歌词缓存、切换译文、切换播放模式、清空搜索历史 / 最近播放。',
    type: PluginType.tools,
    actions: [
      PluginActionDef(id: 'clear_lyric_cache', label: '清理歌词缓存', icon: 'delete'),
      PluginActionDef(id: 'toggle_translation', label: '切换歌词译文', icon: 'translate'),
      PluginActionDef(id: 'cycle_play_mode', label: '切换播放模式', icon: 'play'),
      PluginActionDef(id: 'clear_search_history', label: '清空搜索历史', icon: 'history'),
      PluginActionDef(id: 'clear_recent', label: '清空最近播放', icon: 'schedule'),
    ],
  ),
];

const Set<String> kSupportedPluginActionIds = {
  'clear_lyric_cache',
  'toggle_translation',
  'cycle_play_mode',
  'clear_search_history',
  'clear_recent',
};

String colorToHex(Color c) {
  final argb = c.value;
  return '#${argb.toRadixString(16).padLeft(8, '0').toUpperCase()}';
}

Color? parseHexColor(String? raw) {
  if (raw == null) return null;
  var s = raw.trim();
  if (s.startsWith('#')) s = s.substring(1);
  if (s.length == 6) s = 'FF$s';
  if (s.length != 8) return null;
  final v = int.tryParse(s, radix: 16);
  return v == null ? null : Color(v);
}

class PluginFormatException implements Exception {
  final String message;
  const PluginFormatException(this.message);
  @override
  String toString() => message;
}

String _clip(String s, int max) => s.length <= max ? s : s.substring(0, max);

/// 解析单个插件 JSON 清单；字段超限会被截断，未知命令会被过滤。
MvPluginDef parsePluginManifest(Map<String, dynamic> json) {
  final id = '${json['id'] ?? ''}'.trim();
  if (!RegExp(r'^[a-z0-9][a-z0-9._-]{2,63}$').hasMatch(id)) {
    throw const PluginFormatException('插件 id 不合法：需 3–64 位小写字母、数字、点、下划线或连字符');
  }
  if (id.startsWith('official.')) {
    throw const PluginFormatException('official.* 为官方保留命名空间，第三方插件请换一个 id');
  }
  final name = _clip('${json['name'] ?? ''}'.trim(), 40);
  if (name.isEmpty) throw const PluginFormatException('插件缺少 name');
  final type = PluginTypeX.parse('${json['type'] ?? ''}'.trim());
  if (type == null) {
    throw const PluginFormatException('type 只能是 theme / visualizer / lyric / tools / stats');
  }
  final accent = parseHexColor(json['accent'] as String?);
  final scaleRaw = (json['lyricScale'] as num?)?.toDouble();
  final glowRaw = (json['lyricGlow'] as num?)?.toDouble();
  final intensityRaw = (json['visualIntensity'] as num?)?.toDouble();
  final palette = ((json['palette'] as List?) ?? const [])
      .map((e) => parseHexColor('$e'))
      .whereType<Color>()
      .take(8)
      .toList();
  final actions = <PluginActionDef>[];
  for (final raw in ((json['actions'] as List?) ?? const [])) {
    if (raw is! Map) continue;
    final m = raw.map((k, v) => MapEntry('$k', v));
    final actionId = '${m['id'] ?? ''}'.trim();
    if (!kSupportedPluginActionIds.contains(actionId)) continue;
    final label = _clip('${m['label'] ?? ''}'.trim(), 20);
    if (label.isEmpty) continue;
    actions.add(PluginActionDef(id: actionId, label: label, icon: '${m['icon'] ?? ''}'));
    if (actions.length >= 12) break;
  }
  switch (type) {
    case PluginType.theme:
      if (accent == null) {
        throw const PluginFormatException('theme 插件必须提供 #RRGGBB 格式的 accent 颜色');
      }
      break;
    case PluginType.lyric:
      if (scaleRaw == null && glowRaw == null) {
        throw const PluginFormatException('lyric 插件至少要提供 lyricScale 或 lyricGlow');
      }
      break;
    case PluginType.visualizer:
      if (intensityRaw == null && palette.isEmpty) {
        throw const PluginFormatException('visualizer 插件至少要提供 visualIntensity 或 palette');
      }
      break;
    case PluginType.tools:
      if (actions.isEmpty) {
        throw const PluginFormatException('tools 插件至少需要一个受支持的 actions 命令');
      }
      break;
    case PluginType.stats:
      break;
  }
  return MvPluginDef(
    id: id,
    name: name,
    version: _clip('${json['version'] ?? '1.0.0'}'.trim(), 20),
    author: _clip('${json['author'] ?? ''}'.trim(), 40),
    description: _clip('${json['description'] ?? ''}'.trim(), 260),
    type: type,
    accent: accent,
    lyricScale: scaleRaw?.clamp(0.85, 1.35).toDouble(),
    lyricGlow: glowRaw?.clamp(0.0, 2.4).toDouble(),
    visualIntensity: intensityRaw?.clamp(0.7, 1.8).toDouble(),
    palette: palette,
    actions: actions,
  );
}

/// 从文件字节解析插件：支持纯 JSON 文本、zip 压缩包（内含 plugin.json / *.mvplugin）。
MvPluginDef parsePluginBundleBytes(Uint8List bytes) {
  if (bytes.isEmpty) throw const PluginFormatException('插件文件为空');
  // 先按 JSON 文本解析。
  try {
    final text = utf8.decode(bytes);
    final decoded = jsonDecode(text);
    if (decoded is Map) {
      return parsePluginManifest(decoded.map((k, v) => MapEntry('$k', v)));
    }
  } catch (_) {
    // 继续尝试按 zip 解包。
  }
  try {
    final archive = ZipDecoder().decodeBytes(bytes);
    ArchiveFile? manifest;
    for (final f in archive.files) {
      if (!f.isFile) continue;
      final lower = f.name.toLowerCase();
      if (lower.endsWith('plugin.json') || lower.endsWith('.mvplugin') || lower.endsWith('.json')) {
        manifest = f;
        if (lower.endsWith('plugin.json')) break;
      }
    }
    if (manifest == null) {
      throw const PluginFormatException('压缩包里没有 plugin.json');
    }
    final content = manifest.content;
    final Uint8List data;
    if (content is Uint8List) {
      data = content;
    } else if (content is List<int>) {
      data = Uint8List.fromList(content);
    } else {
      data = Uint8List.fromList(utf8.encode('$content'));
    }
    final decoded = jsonDecode(utf8.decode(data));
    if (decoded is! Map) {
      throw const PluginFormatException('plugin.json 顶层必须是对象');
    }
    return parsePluginManifest(decoded.map((k, v) => MapEntry('$k', v)));
  } on PluginFormatException {
    rethrow;
  } catch (e) {
    throw PluginFormatException('无法解析插件文件：$e');
  }
}