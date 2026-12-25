import 'package:flutter/material.dart';

/// 音乐来源。顺序与搜索聚合优先级一致：网易云优先（跨端免登录可播曲目最多）。
enum MusicSource { netease, qq, kugou, qishui, demo, local }

extension MusicSourceX on MusicSource {
  String get label {
    switch (this) {
      case MusicSource.netease:
        return '网易云';
      case MusicSource.qq:
        return 'QQ音乐';
      case MusicSource.kugou:
        return '酷狗';
      case MusicSource.qishui:
        return '汽水音乐';
      case MusicSource.demo:
        return '内置演示';
      case MusicSource.local:
        return '本地音乐';
    }
  }

  String get shortLabel {
    switch (this) {
      case MusicSource.netease:
        return '网易云';
      case MusicSource.qq:
        return 'QQ';
      case MusicSource.kugou:
        return '酷狗';
      case MusicSource.qishui:
        return '汽水';
      case MusicSource.demo:
        return '演示';
      case MusicSource.local:
        return '本地';
    }
  }

  Color get color {
    switch (this) {
      case MusicSource.netease:
        return const Color(0xFFFF4D6D);
      case MusicSource.qq:
        return const Color(0xFF3DDC97);
      case MusicSource.kugou:
        return const Color(0xFF4AA8FF);
      case MusicSource.qishui:
        return const Color(0xFFFFC857);
      case MusicSource.demo:
        return const Color(0xFF8B5CF6);
      case MusicSource.local:
        return const Color(0xFF3DDC97);
    }
  }

  String get storageKey => name;

  static MusicSource fromStorage(String? raw) {
    for (final s in MusicSource.values) {
      if (s.name == raw) return s;
    }
    return MusicSource.netease;
  }
}

/// 搜索聚合时参与的平台顺序（汽水仅做适配提示，不参与实际搜索）。
const List<MusicSource> kSearchSources = [
  MusicSource.netease,
  MusicSource.qq,
  MusicSource.kugou,
  MusicSource.qishui,
];

class Song {
  final String id;
  final MusicSource source;
  final String title;
  final String artist;
  final String album;
  final String? coverUrl;
  final Duration duration;
  final bool vip;
  final bool playable;
  final List<MusicSource> alsoOn;
  final String? assetPath;
  final String? localPath;

  const Song({
    required this.id,
    required this.source,
    required this.title,
    required this.artist,
    required this.album,
    this.coverUrl,
    this.duration = Duration.zero,
    this.vip = false,
    this.playable = true,
    this.alsoOn = const [],
    this.assetPath,
    this.localPath,
  });

  String get key => '${source.name}:$id';

  /// 跨平台软去重键：歌名 + 主歌手，忽略大小写、空格与常见括号后缀。
  String get softKey {
    String norm(String s) {
      var t = s.toLowerCase();
      t = t.replaceAll(RegExp(r'[（(\[【].*?[）)\]】]'), '');
      t = t.replaceAll(RegExp(r'[\s·•\-_/]+'), '');
      return t;
    }

    final firstArtist = artist.split(RegExp(r'[/、,&]')).first;
    return '${norm(title)}|${norm(firstArtist)}';
  }

  Song copyWith({
    String? coverUrl,
    Duration? duration,
    bool? vip,
    bool? playable,
    List<MusicSource>? alsoOn,
    String? localPath,
  }) {
    return Song(
      id: id,
      source: source,
      title: title,
      artist: artist,
      album: album,
      coverUrl: coverUrl ?? this.coverUrl,
      duration: duration ?? this.duration,
      vip: vip ?? this.vip,
      playable: playable ?? this.playable,
      alsoOn: alsoOn ?? this.alsoOn,
      assetPath: assetPath,
      localPath: localPath ?? this.localPath,
    );
  }

  Map<String, dynamic> toJson() => {
        'id': id,
        'source': source.name,
        'title': title,
        'artist': artist,
        'album': album,
        'coverUrl': coverUrl,
        'durationMs': duration.inMilliseconds,
        'vip': vip,
        'playable': playable,
        'alsoOn': alsoOn.map((e) => e.name).toList(),
        'assetPath': assetPath,
        'localPath': localPath,
      };

  factory Song.fromJson(Map<String, dynamic> json) {
    return Song(
      id: '${json['id'] ?? ''}',
      source: MusicSourceX.fromStorage(json['source'] as String?),
      title: '${json['title'] ?? '未知歌曲'}',
      artist: '${json['artist'] ?? '未知歌手'}',
      album: '${json['album'] ?? ''}',
      coverUrl: json['coverUrl'] as String?,
      duration: Duration(milliseconds: (json['durationMs'] as num?)?.toInt() ?? 0),
      vip: json['vip'] == true,
      playable: json['playable'] != false,
      alsoOn: ((json['alsoOn'] as List?) ?? const [])
          .map((e) => MusicSourceX.fromStorage('$e'))
          .toList(),
      assetPath: json['assetPath'] as String?,
      localPath: json['localPath'] as String?,
    );
  }
}

class LyricLine {
  final Duration time;
  final String text;
  final String? translation;

  const LyricLine({required this.time, required this.text, this.translation});

  LyricLine withTranslation(String? t) =>
      LyricLine(time: time, text: text, translation: t);
}

enum PlayMode { sequence, repeatOne, shuffle, infinite }

extension PlayModeX on PlayMode {
  String get label {
    switch (this) {
      case PlayMode.sequence:
        return '顺序播放';
      case PlayMode.repeatOne:
        return '单曲循环';
      case PlayMode.shuffle:
        return '随机播放';
      case PlayMode.infinite:
        return '无限播放';
    }
  }

  String get hint {
    switch (this) {
      case PlayMode.sequence:
        return '按队列顺序播放，播完停止';
      case PlayMode.repeatOne:
        return '单曲循环，一直重复当前歌曲';
      case PlayMode.shuffle:
        return '随机打乱队列顺序播放';
      case PlayMode.infinite:
        return '播完自动按当前歌手补充相似歌曲，永不停播';
    }
  }

  IconData get icon {
    switch (this) {
      case PlayMode.sequence:
        return Icons.format_list_numbered_rounded;
      case PlayMode.repeatOne:
        return Icons.repeat_one_rounded;
      case PlayMode.shuffle:
        return Icons.shuffle_rounded;
      case PlayMode.infinite:
        return Icons.all_inclusive_rounded;
    }
  }

  PlayMode get nextMode {
    switch (this) {
      case PlayMode.sequence:
        return PlayMode.repeatOne;
      case PlayMode.repeatOne:
        return PlayMode.shuffle;
      case PlayMode.shuffle:
        return PlayMode.infinite;
      case PlayMode.infinite:
        return PlayMode.sequence;
    }
  }
}

enum VisualMode { stage, mobius, cover }

extension VisualModeX on VisualMode {
  String get label {
    switch (this) {
      case VisualMode.stage:
        return '3D 舞台';
      case VisualMode.mobius:
        return '莫比乌斯环';
      case VisualMode.cover:
        return '封面之境';
    }
  }

  IconData get icon {
    switch (this) {
      case VisualMode.stage:
        return Icons.auto_awesome_rounded;
      case VisualMode.mobius:
        return Icons.all_inclusive_rounded;
      case VisualMode.cover:
        return Icons.album_rounded;
    }
  }

  static VisualMode fromName(String? raw) {
    for (final m in VisualMode.values) {
      if (m.name == raw) return m;
    }
    return VisualMode.stage;
  }
}

class SearchNotice {
  final String source;
  final String message;
  final bool error;

  const SearchNotice(this.source, this.message, {this.error = false});
}

class PlaybackTarget {
  final String? url;
  final Map<String, String>? headers;
  final String? assetPath;
  final String? filePath;

  const PlaybackTarget({this.url, this.headers, this.assetPath, this.filePath});
}

class PlaybackUnavailable implements Exception {
  final String message;
  const PlaybackUnavailable(this.message);
  @override
  String toString() => message;
}