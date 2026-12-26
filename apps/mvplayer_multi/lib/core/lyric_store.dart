import 'dart:async';
import 'dart:collection';
import 'dart:convert';
import 'dart:io';

import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'models.dart';

class _LyricEntry {
  int at;
  final List<LyricLine> lines;

  _LyricEntry(this.at, this.lines);
}

/// 歌词持久缓存（可见零等待的底座）：
/// - 内存 LRU（默认 240 首），命中即同步返回，不等待磁盘 / 网络；
/// - 磁盘文件 `Application Support/MVPlayer/lyrics_cache.json`，原子写 + 250ms 合并写；
/// - 首次启动自动迁移旧版 shared_preferences 缓存；
/// - 平台不支持 path_provider（如单元测试）时退回 shared_preferences。
class LyricStore {
  final int capacity;
  final LinkedHashMap<String, _LyricEntry> _entries = LinkedHashMap();
  File? _file;
  SharedPreferences? _prefs;
  Timer? _writeTimer;
  bool _dirty = false;

  static const String _prefsKey = 'mvp_lyric_cache_v1';

  LyricStore({this.capacity = 240});

  int get length => _entries.length;

  bool get usingFile => _file != null;

  String get filePath => _file?.path ?? '';

  Future<void> load({SharedPreferences? prefs, Directory? directory}) async {
    _prefs = prefs;
    Directory? dir = directory;
    if (dir == null) {
      try {
        dir = await getApplicationSupportDirectory();
      } catch (_) {
        dir = null;
      }
    }
    if (dir != null) {
      try {
        final dataDir = Directory(p.join(dir.path, 'MVPlayer'));
        if (!await dataDir.exists()) await dataDir.create(recursive: true);
        _file = File(p.join(dataDir.path, 'lyrics_cache.json'));
      } catch (_) {
        _file = null;
      }
    }
    var loadedFromFile = false;
    final file = _file;
    if (file != null) {
      try {
        if (await file.exists()) {
          final text = await file.readAsString();
          if (text.trim().isNotEmpty) {
            _decodeFile(text);
            loadedFromFile = _entries.isNotEmpty;
          }
        }
      } catch (_) {
        // 文件损坏时忽略并从 prefs / 空缓存重新开始。
        _entries.clear();
      }
    }
    if (!loadedFromFile) {
      _loadFromPrefs();
      if (_file != null && _entries.isNotEmpty) {
        // 旧版 prefs 缓存迁移到文件：必须标记脏，否则 flush() 会直接返回，迁移永远落不了盘。
        _dirty = true;
        _scheduleWrite();
      }
    } else {
      // 已迁移到文件后清理旧 prefs，避免两处缓存长期分叉。
      try {
        await _prefs?.remove(_prefsKey);
      } catch (_) {}
    }
    // 清理超出容量的旧条目（加载时可能超过新上限）。
    while (_entries.length > capacity) {
      _entries.remove(_entries.keys.first);
    }
  }

  void _loadFromPrefs() {
    final raw = _prefs?.getString(_prefsKey);
    if (raw == null || raw.isEmpty) return;
    try {
      final decoded = jsonDecode(raw);
      if (decoded is! Map) return;
      var stamp = DateTime.now().millisecondsSinceEpoch;
      decoded.forEach((key, value) {
        if (key is! String || value is! List) return;
        final lines = _decodeLines(value);
        if (lines.isNotEmpty) {
          _entries[key] = _LyricEntry(stamp++, lines);
        }
      });
    } catch (_) {
      // 旧缓存损坏时直接丢弃。
    }
  }

  void _decodeFile(String text) {
    final decoded = jsonDecode(text);
    if (decoded is! Map) return;
    final raw = decoded['entries'];
    if (raw is! List) return;
    for (final item in raw) {
      if (item is! Map) continue;
      final key = '${item['k'] ?? ''}';
      if (key.isEmpty) continue;
      final lines = _decodeLines((item['l'] as List?) ?? const []);
      if (lines.isEmpty) continue;
      _entries.remove(key);
      _entries[key] = _LyricEntry((item['t'] as num?)?.toInt() ?? 0, lines);
    }
  }

  List<LyricLine> _decodeLines(List<dynamic> raw) {
    final lines = <LyricLine>[];
    for (final item in raw) {
      if (item is List && item.length >= 2) {
        lines.add(LyricLine(
          time: Duration(milliseconds: (item[0] as num?)?.toInt() ?? 0),
          text: '${item[1] ?? ''}',
          translation:
              item.length >= 3 && item[2] != null ? '${item[2]}' : null,
        ));
      }
    }
    return lines;
  }

  /// 同步命中：命中后移到 LRU 最新位置。
  List<LyricLine>? get(String key) {
    final entry = _entries.remove(key);
    if (entry == null) return null;
    _entries[key] = entry;
    return entry.lines;
  }

  bool contains(String key) => _entries.containsKey(key);

  /// 写入并移到 LRU 最新于末尾；超出容量淘汰最久未用条目。
  void put(String key, List<LyricLine> lines) {
    if (key.isEmpty || lines.isEmpty) return;
    _entries.remove(key);
    _entries[key] = _LyricEntry(DateTime.now().millisecondsSinceEpoch, lines);
    while (_entries.length > capacity) {
      _entries.remove(_entries.keys.first);
    }
    _dirty = true;
    _scheduleWrite();
  }

  void clear() {
    _entries.clear();
    _dirty = true;
    _scheduleWrite();
  }

  void _scheduleWrite() {
    _writeTimer?.cancel();
    _writeTimer = Timer(const Duration(milliseconds: 250), () {
      unawaited(flush());
    });
  }

  String _encode() {
    final list = <Map<String, dynamic>>[];
    _entries.forEach((key, entry) {
      list.add({
        'k': key,
        't': entry.at,
        'l': entry.lines
            .map((l) => [l.time.inMilliseconds, l.text, l.translation])
            .toList(),
      });
    });
    return jsonEncode({'version': 1, 'entries': list});
  }

  /// 立即落盘（原子写：先写 .tmp 再 rename；平台无文件时写 shared_preferences）。
  Future<void> flush() async {
    _writeTimer?.cancel();
    _writeTimer = null;
    if (!_dirty) return;
    _dirty = false;
    final raw = _encode();
    final file = _file;
    if (file != null) {
      try {
        final tmp = File('${file.path}.tmp');
        await tmp.writeAsString(raw, flush: true);
        if (await file.exists()) await file.delete();
        await tmp.rename(file.path);
        return;
      } catch (_) {
        // 写文件失败时退回 prefs。
      }
    }
    try {
      await _prefs?.setString(_prefsKey, raw);
    } catch (_) {}
  }

  Future<void> dispose() async {
    await flush();
    _writeTimer?.cancel();
  }
}