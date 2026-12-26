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
  /// QQ 音乐取流用的 media_mid（filename 用 mediaMid，songmid 仍是 id）。
  final String? mediaMid;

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
    this.mediaMid,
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
    String? mediaMid,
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
      mediaMid: mediaMid ?? this.mediaMid,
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
        'mediaMid': mediaMid,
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
      mediaMid: json['mediaMid'] as String?,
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

/// 播放模式。与 Windows v1.0.7 对齐：列表循环（默认）/ 单曲循环 / 随机播放 / 顺序播放，
/// 另保留跨端既有「无限播放」（播完自动扩充相似歌曲，Windows 为 Ctrl+I 独立开关）。
enum PlayMode { listLoop, sequence, repeatOne, shuffle, infinite }

extension PlayModeX on PlayMode {
  String get label {
    switch (this) {
      case PlayMode.listLoop:
        return '列表循环';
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
      case PlayMode.listLoop:
        return '按队列顺序播放，播完从头循环';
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
      case PlayMode.listLoop:
        return Icons.repeat_rounded;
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
      case PlayMode.listLoop:
        return PlayMode.repeatOne;
      case PlayMode.repeatOne:
        return PlayMode.shuffle;
      case PlayMode.shuffle:
        return PlayMode.sequence;
      case PlayMode.sequence:
        return PlayMode.infinite;
      case PlayMode.infinite:
        return PlayMode.listLoop;
    }
  }

  static PlayMode fromName(String? raw) {
    for (final m in PlayMode.values) {
      if (m.name == raw) return m;
    }
    return PlayMode.listLoop;
  }
}

enum VisualMode { stage, cover, chorus, mobius }

extension VisualModeX on VisualMode {
  String get label {
    switch (this) {
      case VisualMode.stage:
        return '3D 舞台';
      case VisualMode.cover:
        return 'Mineradio 封面';
      case VisualMode.chorus:
        return '群唱舞台';
      case VisualMode.mobius:
        return '莫比乌斯环';
    }
  }

  String get hint {
    switch (this) {
      case VisualMode.stage:
        return '内置 3D 舞台，三封面随节拍起伏';
      case VisualMode.cover:
        return '专辑封面化成粒子丝绸，随节拍起伏与涟漪';
      case VisualMode.chorus:
        return '歌词固定在三维声场，换句时镜头飞跃到下一句';
      case VisualMode.mobius:
        return '全息霓光莫比乌斯环，随节拍起伏与流光巡行';
    }
  }

  IconData get icon {
    switch (this) {
      case VisualMode.stage:
        return Icons.auto_awesome_rounded;
      case VisualMode.cover:
        return Icons.album_rounded;
      case VisualMode.chorus:
        return Icons.groups_rounded;
      case VisualMode.mobius:
        return Icons.all_inclusive_rounded;
    }
  }

  /// MuseViz 官方插件提供的三种舞台模式（停用插件时回退到内置 3D 舞台）。
  bool get requiresMuseViz =>
      this == VisualMode.cover || this == VisualMode.chorus || this == VisualMode.mobius;

  static VisualMode fromName(String? raw) {
    for (final m in VisualMode.values) {
      if (m.name == raw) return m;
    }
    return VisualMode.stage;
  }
}

/// 平台歌单（我的歌单 / 搜索结果）。
class Playlist {
  final String id;
  final MusicSource source;
  final String name;
  final String? coverUrl;
  final int trackCount;
  final String creator;
  final String kind; // mine / search
  final String meta; // liked 表示「我喜欢」虚拟歌单
  final String sub;

  const Playlist({
    required this.id,
    required this.source,
    required this.name,
    this.coverUrl,
    this.trackCount = 0,
    this.creator = '',
    this.kind = 'mine',
    this.meta = '',
    this.sub = '',
  });

  String get key => '${source.name}:$id';

  Playlist copyWith({
    String? name,
    String? coverUrl,
    int? trackCount,
    String? creator,
    String? sub,
  }) {
    return Playlist(
      id: id,
      source: source,
      name: name ?? this.name,
      coverUrl: coverUrl ?? this.coverUrl,
      trackCount: trackCount ?? this.trackCount,
      creator: creator ?? this.creator,
      kind: kind,
      meta: meta,
      sub: sub ?? this.sub,
    );
  }

  Map<String, dynamic> toJson() => {
        'id': id,
        'source': source.name,
        'name': name,
        'coverUrl': coverUrl,
        'trackCount': trackCount,
        'creator': creator,
        'kind': kind,
        'meta': meta,
        'sub': sub,
      };

  factory Playlist.fromJson(Map<String, dynamic> json) => Playlist(
        id: '${json['id'] ?? ''}',
        source: MusicSourceX.fromStorage(json['source'] as String?),
        name: '${json['name'] ?? '未命名歌单'}',
        coverUrl: json['coverUrl'] as String?,
        trackCount: (json['trackCount'] as num?)?.toInt() ?? 0,
        creator: '${json['creator'] ?? ''}',
        kind: '${json['kind'] ?? 'mine'}',
        meta: '${json['meta'] ?? ''}',
        sub: '${json['sub'] ?? ''}',
      );
}

/// 本机自建歌单（持久化在应用私有存储，不随安装包分发）。
class LocalPlaylist {
  final String id;
  String name;
  final List<Song> songs;
  final int createdAt;

  LocalPlaylist({
    required this.id,
    required this.name,
    List<Song>? songs,
    int? createdAt,
  })  : songs = songs ?? [],
        createdAt = createdAt ?? DateTime.now().millisecondsSinceEpoch;

  Map<String, dynamic> toJson() => {
        'id': id,
        'name': name,
        'songs': songs.map((e) => e.toJson()).toList(),
        'createdAt': createdAt,
      };

  factory LocalPlaylist.fromJson(Map<String, dynamic> json) => LocalPlaylist(
        id: '${json['id'] ?? ''}',
        name: '${json['name'] ?? '未命名歌单'}',
        songs: ((json['songs'] as List?) ?? const [])
            .whereType<Map>()
            .map((e) => Song.fromJson(e.map((k, v) => MapEntry('$k', v))))
            .toList(),
        createdAt: (json['createdAt'] as num?)?.toInt(),
      );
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