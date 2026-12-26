import 'dart:convert';
import 'dart:typed_data';

import 'package:archive/archive.dart';
import 'package:flutter/material.dart';

import 'models.dart';

/// 跨端插件类型。跨端版不加载 Windows 的 .NET DLL 与 macOS 不能加载的 Windows DLL，
/// 而使用可审计的声明式插件包 + 原生内置能力：平台音源插件控制对应平台是否参与搜索/歌单/取流，
/// MuseViz 插件控制三种沉浸舞台，主题/歌词/工具/统计/时钟叠加均有跨平台等价实现。
enum PluginType { theme, visualizer, lyric, tools, stats, platform, overlay }

/// 允许第三方声明式插件包使用的类型（平台音源与叠加层为官方保留能力）。
const Set<PluginType> kExternalPluginTypes = {
  PluginType.theme,
  PluginType.visualizer,
  PluginType.lyric,
  PluginType.tools,
  PluginType.stats,
};

extension PluginTypeX on PluginType {
  String get id => name;

  String get label {
    switch (this) {
      case PluginType.theme:
        return '主题美化';
      case PluginType.visualizer:
        return '可视化舞台';
      case PluginType.lyric:
        return '歌词样式';
      case PluginType.tools:
        return '工具命令';
      case PluginType.stats:
        return '数据面板';
      case PluginType.platform:
        return '音乐平台';
      case PluginType.overlay:
        return '屏幕叠加';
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
      case PluginType.platform:
        return Icons.public_rounded;
      case PluginType.overlay:
        return Icons.layers_rounded;
    }
  }

  static PluginType? parse(String? raw) {
    for (final t in PluginType.values) {
      if (t.id == raw) return t;
    }
    return null;
  }

  static PluginType? parseExternal(String? raw) {
    final t = parse(raw);
    if (t == null || !kExternalPluginTypes.contains(t)) return null;
    return t;
  }
}

class PluginActionDef {
  final String id;
  final String label;
  final String icon;
  /// 可选快捷键组合，如 "Cmd+Alt+M"（macOS 由全局 Shortcuts 监听）。
  final String shortcut;

  const PluginActionDef({
    required this.id,
    required this.label,
    this.icon = '',
    this.shortcut = '',
  });

  Map<String, dynamic> toJson() => {
        'id': id,
        'label': label,
        'icon': icon,
        if (shortcut.isNotEmpty) 'shortcut': shortcut,
      };

  factory PluginActionDef.fromJson(Map<String, dynamic> json) => PluginActionDef(
        id: '${json['id'] ?? ''}',
        label: '${json['label'] ?? ''}',
        icon: '${json['icon'] ?? ''}',
        shortcut: '${json['shortcut'] ?? ''}',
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
  /// 平台音源插件对应的平台（type == platform 时有效）。
  final MusicSource? source;
  /// 可视化插件提供的舞台模式（MuseViz 提供封面 / 群唱 / 莫比乌斯）。
  final List<VisualMode> visualModes;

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
    this.source,
    this.visualModes = const [],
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
        if (source != null) 'source': source!.name,
        if (visualModes.isNotEmpty)
          'visualModes': visualModes.map((e) => e.name).toList(),
      };

  String get summary {
    switch (type) {
      case PluginType.theme:
        return '强调色 ${accent == null ? '默认' : colorToHex(accent!)}';
      case PluginType.lyric:
        return '字号 ×${(lyricScale ?? 1.0).toStringAsFixed(2)} · 光晕 ×${(lyricGlow ?? 1.0).toStringAsFixed(2)}';
      case PluginType.visualizer:
        final modes = visualModes.isEmpty
            ? ''
            : '${visualModes.map((e) => e.label).join(' / ')} · ';
        return '$modes律动 ×${(visualIntensity ?? 1.0).toStringAsFixed(2)} · ${palette.length} 色色板';
      case PluginType.tools:
        return '${actions.length} 个命令';
      case PluginType.stats:
        return '运行统计页（播放首数 / 累计时长 / 内存占用）';
      case PluginType.platform:
        return '${source?.label ?? '平台'}搜索、歌单与取流';
      case PluginType.overlay:
        return '播放页右上角时钟与节拍脉冲';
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

/// 官方内置 9 个插件：与 Windows v1.0.7 `plugins-src` 官方目录逐项对应。
/// id 与 Windows 保持一致，便于对照；跨端通过原生/Dart 等价能力实现。
const List<MvPluginDef> kBuiltinPlugins = [
  MvPluginDef(
    id: 'muse-viz',
    name: '沉浸舞台 · Muse',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: 'Mineradio 封面、群唱舞台与莫比乌斯环。停用后仅保留内置 3D 舞台。',
    type: PluginType.visualizer,
    visualIntensity: 1.25,
    palette: [Color(0xFFFF4FD8), Color(0xFF46E3FF), Color(0xFF8B5CF6)],
    visualModes: [VisualMode.cover, VisualMode.chorus, VisualMode.mobius],
  ),
  MvPluginDef(
    id: 'platform-ne',
    name: '音源 · 网易云音乐',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '网易云搜索、歌单、歌词与取流（免登录外链 + 登录后 eapi 会员档）。',
    type: PluginType.platform,
    source: MusicSource.netease,
  ),
  MvPluginDef(
    id: 'platform-qq',
    name: '音源 · QQ 音乐',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: 'QQ 音乐搜索、我的歌单、歌词与 CgiGetVkey 取流；失败自动换源网易云。',
    type: PluginType.platform,
    source: MusicSource.qq,
  ),
  MvPluginDef(
    id: 'platform-kg',
    name: '音源 · 酷狗音乐',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '酷狗搜索、我的歌单、歌词映射与 playInfo 取流；失败自动换源网易云。',
    type: PluginType.platform,
    source: MusicSource.kugou,
  ),
  MvPluginDef(
    id: 'platform-qs',
    name: '音源 · 汽水音乐',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '汽水音乐搜索、我的歌单、KRC→LRC 歌词与 seo_track 取流。',
    type: PluginType.platform,
    source: MusicSource.qishui,
  ),
  MvPluginDef(
    id: 'official-stats',
    name: '官方统计页',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '插件页内置「运行统计」整屏页面：本次播放首数、累计聆听时长、内存占用与当前队列。',
    type: PluginType.stats,
  ),
  MvPluginDef(
    id: 'official-tools',
    name: '官方工具',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '一组不占界面空间的快捷键命令：静音 / 复制歌名 / 打开插件目录 / 音量 ±。',
    type: PluginType.tools,
    actions: [
      PluginActionDef(id: 'mute', label: '静音 / 取消静音', icon: 'mute', shortcut: 'Cmd+Alt+M'),
      PluginActionDef(id: 'copy-title', label: '复制当前歌名', icon: 'copy', shortcut: 'Cmd+Alt+C'),
      PluginActionDef(id: 'open-dir', label: '打开插件目录', icon: 'folder', shortcut: 'Cmd+Alt+O'),
      PluginActionDef(id: 'vol-up', label: '音量 +', icon: 'volume_up', shortcut: 'Cmd+Alt+Up'),
      PluginActionDef(id: 'vol-down', label: '音量 -', icon: 'volume_down', shortcut: 'Cmd+Alt+Down'),
    ],
  ),
  MvPluginDef(
    id: 'official-theme-amber',
    name: '官方主题 · 琥珀',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '只替换全局强调色为琥珀 #F5A623，不动背景 / 卡片 / 文字。',
    type: PluginType.theme,
    accent: Color(0xFFF5A623),
  ),
  MvPluginDef(
    id: 'official-overlay',
    name: '官方叠加 · 时钟',
    version: '1.0.0',
    author: 'MVPlayer 官方',
    description: '在播放页右上角叠加实时时钟与随节拍呼吸的脉冲点，不挡任何点击。',
    type: PluginType.overlay,
  ),
];

const Set<String> kSupportedPluginActionIds = {
  // Windows v1.0.7 官方工具命令
  'mute',
  'copy-title',
  'open-dir',
  'vol-up',
  'vol-down',
  // 跨端 0.5.0 已有工具命令（第三方插件兼容保留）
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

/// 统一转成 #AARRGGBB 大写字符串。
String normalizeHexColor(Color c) {
  final argb = c.value;
  return '#${argb.toRadixString(16).padLeft(8, '0').toUpperCase()}';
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
  final rawType = '${json['type'] ?? ''}'.trim();
  final type = PluginTypeX.parseExternal(rawType);
  if (type == null) {
    const allowed = 'theme / visualizer / lyric / tools / stats';
    if (PluginTypeX.parse(rawType) != null) {
      throw const PluginFormatException('platform / overlay 为官方保留插件类型，第三方插件请使用 $allowed');
    }
    throw const PluginFormatException('type 只能是 $allowed');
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
    case PluginType.platform:
    case PluginType.overlay:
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