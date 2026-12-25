import 'dart:convert';
import 'dart:io';

import 'package:path/path.dart' as p;

import 'http_transport.dart';
import 'lrc.dart';
import 'models.dart';

String _decodeLoose(String body) {
  var s = body.trim();
  if (s.startsWith('\uFEFF')) s = s.substring(1);
  // JSONP 兜底：callback({...});
  if (s.isNotEmpty && s[0] != '{' && s[0] != '[') {
    final start = s.indexOf('{');
    final end = s.lastIndexOf('}');
    if (start >= 0 && end > start) s = s.substring(start, end + 1);
  }
  return s;
}

Map<String, dynamic> _asMap(Object? v) =>
    v is Map ? v.map((k, val) => MapEntry('$k', val)) : <String, dynamic>{};

List<dynamic> _asList(Object? v) => v is List ? v : const [];

String _joinArtists(Object? raw) {
  final names = _asList(raw)
      .map((e) => '${_asMap(e)['name'] ?? ''}'.trim())
      .where((e) => e.isNotEmpty)
      .toList();
  return names.isEmpty ? '未知歌手' : names.join(' / ');
}

abstract class MusicPlatform {
  MusicSource get source;
  Future<List<Song>> search(String keyword, {int limit = 12});
  Future<PlaybackTarget> resolvePlayback(Song song);
  Future<List<LyricLine>> fetchLyrics(Song song);
}

/// 内置原创演示音轨（离线可用，用于验证播放器与可视化，无需登录）。
class DemoPlatform implements MusicPlatform {
  const DemoPlatform();

  static const String assetPath = 'assets/audio/demo_loop.m4a';

  static const Song demoSong = Song(
    id: 'neon-loop-demo',
    source: MusicSource.demo,
    title: '霓虹环面 · Neon Loop (Demo)',
    artist: 'MVPlayer Studio',
    album: '跨端预览版内置演示音轨',
    duration: Duration(seconds: 32),
    playable: true,
    assetPath: assetPath,
  );

  @override
  MusicSource get source => MusicSource.demo;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final q = keyword.toLowerCase();
    if (q.isEmpty || q.contains('demo') || q.contains('演示') || q.contains('霓虹')) {
      return const [demoSong];
    }
    return const [];
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    return const PlaybackTarget(assetPath: assetPath);
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async => demoLyrics();
}

/// 网易云音乐：搜索 / 歌曲详情补封面 / 歌词 / 免登录外链取流（部分免费曲目可播）。
class NeteasePlatform implements MusicPlatform {
  NeteasePlatform();

  static const Map<String, String> _headers = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://music.163.com/',
  };

  @override
  MusicSource get source => MusicSource.netease;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final url = 'https://music.163.com/api/search/get'
        '?s=${Uri.encodeQueryComponent(keyword)}&type=1&limit=$limit&offset=0';
    final res = await httpGet(url, headers: _headers);
    if (res.statusCode != 200) {
      throw HttpFetchException('网易云搜索接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final songs = _asList(_asMap(root['result'])['songs']);
    if (songs.isEmpty) return const [];

    final result = <Song>[];
    for (final raw in songs) {
      final m = _asMap(raw);
      final id = '${m['id'] ?? ''}';
      if (id.isEmpty) continue;
      final album = _asMap(m['album']);
      final fee = (m['fee'] as num?)?.toInt() ?? 0;
      var cover = _asMap(m['album'])['picUrl'] as String?;
      if (cover != null && cover.startsWith('http://')) {
        cover = 'https://${cover.substring(7)}';
      }
      result.add(Song(
        id: id,
        source: MusicSource.netease,
        title: '${m['name'] ?? '未知歌曲'}'.trim(),
        artist: _joinArtists(m['artists']),
        album: '${album['name'] ?? ''}'.trim(),
        coverUrl: cover,
        duration: Duration(milliseconds: (m['duration'] as num?)?.toInt() ?? 0),
        vip: fee == 1 || fee == 4,
        playable: true,
      ));
    }

    // 搜索结果默认不含封面，批量查详情补齐。
    final covers = await _fetchCovers(result.map((e) => e.id).toList());
    if (covers.isEmpty) return result;
    return result
        .map((s) => covers[s.id] == null ? s : s.copyWith(coverUrl: covers[s.id]))
        .toList();
  }

  Future<Map<String, String>> _fetchCovers(List<String> ids) async {
    if (ids.isEmpty) return const {};
    try {
      final idsParam = Uri.encodeQueryComponent('[${ids.join(',')}]');
      final res = await httpGet(
        'https://music.163.com/api/song/detail/?ids=$idsParam',
        headers: _headers,
        timeout: const Duration(seconds: 8),
      );
      if (res.statusCode != 200) return const {};
      final root = _asMap(jsonDecode(_decodeLoose(res.text)));
      final out = <String, String>{};
      for (final raw in _asList(root['songs'])) {
        final m = _asMap(raw);
        var pic = '${_asMap(m['album'])['picUrl'] ?? ''}'.trim();
        if (pic.isEmpty) continue;
        if (pic.startsWith('http://')) pic = 'https://${pic.substring(7)}';
        out['${m['id']}'] = pic;
      }
      return out;
    } catch (_) {
      return const {};
    }
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    final outer = 'https://music.163.com/song/media/outer/url?id=${song.id}.mp3';
    final res = await httpGet(
      outer,
      headers: _headers,
      followRedirects: false,
      timeout: const Duration(seconds: 12),
      maxBytes: 1024,
    );
    var loc = res.location ?? '';
    if (res.statusCode >= 300 && res.statusCode < 400 && loc.isNotEmpty) {
      if (loc.contains('/404') || loc.contains('music.163.com/404')) {
        throw const PlaybackUnavailable('该歌曲需要 VIP 或版权受限，免登录暂不可播');
      }
      if (loc.startsWith('http://')) loc = 'https://${loc.substring(7)}';
      return PlaybackTarget(
        url: loc,
        headers: const {
          'User-Agent': kDesktopUserAgent,
          'Referer': 'https://music.163.com/',
        },
      );
    }
    if (res.statusCode == 200 && res.contentType.toLowerCase().startsWith('audio/')) {
      return PlaybackTarget(
        url: outer,
        headers: const {
          'User-Agent': kDesktopUserAgent,
          'Referer': 'https://music.163.com/',
        },
      );
    }
    throw const PlaybackUnavailable('该歌曲需要 VIP 或版权受限，免登录暂不可播');
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    final url =
        'https://music.163.com/api/song/lyric?id=${song.id}&lv=1&kv=1&tv=-1';
    final res = await httpGet(url, headers: _headers);
    if (res.statusCode != 200) {
      throw HttpFetchException('网易云歌词接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lrc = '${_asMap(root['lrc'])['lyric'] ?? ''}';
    final tlyric = '${_asMap(root['tlyric'])['lyric'] ?? ''}';
    return LrcParser.parse(lrc, translationRaw: tlyric);
  }
}

/// QQ 音乐：搜索 / 歌词（免登录）；取流需要登录态，本预览版暂不解析。
class QQPlatform implements MusicPlatform {
  QQPlatform();

  static const Map<String, String> _headers = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://y.qq.com/',
  };

  @override
  MusicSource get source => MusicSource.qq;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final url = 'https://c.y.qq.com/soso/fcgi-bin/client_search_cp'
        '?w=${Uri.encodeQueryComponent(keyword)}&format=json&p=1&n=$limit&cr=1&new_json=1';
    final res = await httpGet(url, headers: _headers);
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐搜索接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final list = _asList(_asMap(_asMap(_asMap(root['data'])['song'])['list']));
    final out = <Song>[];
    for (final raw in list) {
      final m = _asMap(raw);
      final mid = '${m['mid'] ?? ''}'.trim();
      if (mid.isEmpty) continue;
      final album = _asMap(m['album']);
      final albumMid = '${album['mid'] ?? ''}'.trim();
      final pay = _asMap(m['pay']);
      final payPlay = (pay['payplay'] as num?)?.toInt() ?? 0;
      out.add(Song(
        id: mid,
        source: MusicSource.qq,
        title: '${m['name'] ?? m['title'] ?? '未知歌曲'}'.trim(),
        artist: _joinArtists(m['singer']),
        album: '${album['name'] ?? ''}'.trim(),
        coverUrl: albumMid.isEmpty
            ? null
            : 'https://y.gtimg.cn/music/photo_new/T002R300x300M000$albumMid.jpg',
        duration: Duration(seconds: (m['interval'] as num?)?.toInt() ?? 0),
        vip: payPlay != 0,
        playable: false,
      ));
    }
    return out;
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    throw const PlaybackUnavailable('QQ 音乐取流需要登录，跨端登录将在下一阶段接入');
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    final url = 'https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg'
        '?songmid=${song.id}&format=json&nobase64=1&g_tk=5381';
    final res = await httpGet(url, headers: _headers);
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐歌词接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lrc = decodeHtmlEntities('${root['lyric'] ?? ''}');
    final trans = decodeHtmlEntities('${root['trans'] ?? ''}');
    return LrcParser.parse(lrc, translationRaw: trans);
  }
}

/// 酷狗音乐：搜索免登录；取流需要登录态；歌词未命中时回退到网易云同曲歌词。
class KugouPlatform implements MusicPlatform {
  KugouPlatform();

  static const Map<String, String> _headers = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://www.kugou.com/',
  };

  @override
  MusicSource get source => MusicSource.kugou;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final url = 'https://songsearch.kugou.com/song_search_v2'
        '?keyword=${Uri.encodeQueryComponent(keyword)}&page=1&pagesize=$limit'
        '&platform=WebFilter&userid=-1&clientver=2000';
    final res = await httpGet(url, headers: _headers);
    if (res.statusCode != 200) {
      throw HttpFetchException('酷狗搜索接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lists = _asList(_asMap(root['data'])['lists']);
    final out = <Song>[];
    for (final raw in lists) {
      final m = _asMap(raw);
      final hash = '${m['FileHash'] ?? ''}'.trim();
      if (hash.isEmpty) continue;
      var img = '${m['Image'] ?? ''}'.trim();
      if (img.contains('{size}')) img = img.replaceAll('{size}', '240');
      if (img.startsWith('http://')) img = 'https://${img.substring(7)}';
      final privilege = (m['Privilege'] as num?)?.toInt() ?? 0;
      final payType = (m['PayType'] as num?)?.toInt() ?? 0;
      out.add(Song(
        id: hash,
        source: MusicSource.kugou,
        title: '${m['SongName'] ?? '未知歌曲'}'.trim(),
        artist: '${m['SingerName'] ?? '未知歌手'}'.trim(),
        album: '${m['AlbumName'] ?? ''}'.trim(),
        coverUrl: img.isEmpty ? null : img,
        duration: Duration(seconds: (m['Duration'] as num?)?.toInt() ?? 0),
        vip: payType != 0 || privilege != 0,
        playable: false,
      ));
    }
    return out;
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    throw const PlaybackUnavailable('酷狗音乐取流需要登录，跨端登录将在下一阶段接入');
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    // 免登录 krcs 歌词接口返回值不稳定，统一用网易云同曲歌词做跨源映射。
    try {
      final ne = NeteasePlatform();
      final candidates = await ne.search('${song.title} ${song.artist}'.trim(), limit: 3);
      if (candidates.isEmpty) return const [];
      final match = candidates.firstWhere(
        (c) => c.softKey == song.softKey,
        orElse: () => candidates.first,
      );
      return await ne.fetchLyrics(match);
    } catch (_) {
      return const [];
    }
  }
}

/// 汽水音乐：Windows 端已通过签名/登录接入；跨端签名与登录适配中。
class QishuiPlatform implements MusicPlatform {
  QishuiPlatform();

  @override
  MusicSource get source => MusicSource.qishui;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    throw const PlaybackUnavailable('汽水音乐跨端签名与登录适配中，将在后续版本开放');
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    throw const PlaybackUnavailable('汽水音乐跨端签名与登录适配中，将在后续版本开放');
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async => const [];
}

/// 本地导入音频：不走网络搜索；播放时直接读取应用文档目录内的文件，
/// 并尝试读取同目录同名的 .lrc 外挂歌词。
class LocalPlatform implements MusicPlatform {
  LocalPlatform();

  static const Set<String> allowedExtensions = {
    '.mp3',
    '.flac',
    '.m4a',
    '.aac',
    '.wav',
    '.ogg',
    '.opus',
  };

  @override
  MusicSource get source => MusicSource.local;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async => const [];

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    final path = song.localPath;
    if (path == null || path.isEmpty) {
      throw const PlaybackUnavailable('本地音乐文件路径无效');
    }
    if (!await File(path).exists()) {
      throw const PlaybackUnavailable('本地文件不存在或已被移动，请重新导入');
    }
    return PlaybackTarget(filePath: path);
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    final path = song.localPath;
    if (path == null || path.isEmpty) return const [];
    try {
      final lrcFile = File(p.setExtension(path, '.lrc'));
      if (!await lrcFile.exists()) return const [];
      var text = utf8.decode(await lrcFile.readAsBytes(), allowMalformed: true);
      if (text.startsWith('\uFEFF')) text = text.substring(1);
      return LrcParser.parse(text);
    } catch (_) {
      return const [];
    }
  }
}

/// 从本地文件名拆出「歌手 - 歌名」；无法识别时整段作为歌名。
({String title, String artist}) parseLocalFileName(String path) {
  // 跨平台统一分隔符：在 macOS/Linux 上也能解析 Windows 风格本地路径。
  var base = p
      .basenameWithoutExtension(path.replaceAll('\\', '/'))
      .trim();
  base = base.replaceFirst(RegExp(r'^\s*\d{1,3}\s*[.\-_、]\s*'), '');
  final m = RegExp(r'^(.+?)\s+-\s+(.+)$').firstMatch(base);
  if (m != null) {
    final artist = m.group(1)!.trim();
    final title = m.group(2)!.trim();
    if (artist.isNotEmpty && title.isNotEmpty) {
      return (title: title, artist: artist);
    }
  }
  return (title: base.isEmpty ? '未知歌曲' : base, artist: '未知歌手');
}

class PlatformRegistry {
  PlatformRegistry._();

  static final Map<MusicSource, MusicPlatform> _platforms = {
    MusicSource.netease: NeteasePlatform(),
    MusicSource.qq: QQPlatform(),
    MusicSource.kugou: KugouPlatform(),
    MusicSource.qishui: QishuiPlatform(),
    MusicSource.demo: const DemoPlatform(),
    MusicSource.local: LocalPlatform(),
  };

  static MusicPlatform of(MusicSource source) => _platforms[source]!;
}