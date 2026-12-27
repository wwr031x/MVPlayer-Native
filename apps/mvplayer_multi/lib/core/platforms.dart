import 'dart:convert';
import 'dart:io';

import 'package:path/path.dart' as p;

import 'accounts.dart';
import 'http_transport.dart';
import 'lrc.dart';
import 'models.dart';
import 'netease_crypto.dart';
import 'qishui_api.dart';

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

/// 统一把响应体解析成 JSON 对象。
/// 非 JSON（HTML 错误页、空体、被劫持）时给出可读错误，而不是把 FormatException
/// 直接抛到界面上（汽水未登录/登录态过期时就会返回非 JSON）。
Map<String, dynamic> _jsonObject(String body, String label) {
  try {
    return _asMap(jsonDecode(_decodeLoose(body)));
  } on FormatException {
    throw HttpFetchException('$label 返回了非 JSON 内容（可能是登录态失效、被风控或网络劫持）');
  }
}

String _joinArtists(Object? raw) {
  final names = _asList(raw)
      .map((e) => '${_asMap(e)['name'] ?? ''}'.trim())
      .where((e) => e.isNotEmpty)
      .toList();
  return names.isEmpty ? '未知歌手' : names.join(' / ');
}

/// 当前用户在设置里导入的账号 Cookie。
/// 按 source 动态读取：登录 / 退出后立即影响所有平台请求，不需要重启。
class PlatformCookies {
  PlatformCookies._();
  static final Map<MusicSource, String> _cookies = {};

  static String of(MusicSource source) => _cookies[source] ?? '';

  static void set(MusicSource source, String? cookie) {
    final normalized = cookie == null ? '' : normalizeCookieInput(cookie);
    if (normalized.isEmpty) {
      _cookies.remove(source);
    } else {
      _cookies[source] = normalized;
    }
  }

  static void clear() => _cookies.clear();
}

/// 当前登录会话的附加信息（UID / 音质偏好），由 AppState 随账号状态同步。
/// Cookie 本身仍只存放在 PlatformCookies 中，本类不落盘。
class PlatformSession {
  PlatformSession._();
  static final Map<MusicSource, String> _uids = {};
  static String quality = 'auto';

  static String uidOf(MusicSource source) => _uids[source] ?? '';

  static void setUid(MusicSource source, String? uid) {
    final v = (uid ?? '').trim();
    if (v.isEmpty) {
      _uids.remove(source);
    } else {
      _uids[source] = v;
    }
  }

  static void clear() => _uids.clear();
}

abstract class MusicPlatform {
  MusicSource get source;
  Future<List<Song>> search(String keyword, {int limit = 12});
  Future<PlaybackTarget> resolvePlayback(Song song);
  Future<List<LyricLine>> fetchLyrics(Song song);

  /// 登录后的「我的歌单」（默认无歌单能力）。
  Future<List<Playlist>> fetchMyPlaylists() async => const [];

  /// 歌单详情曲目。
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async => const [];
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

  @override
  Future<List<Playlist>> fetchMyPlaylists() async => const [];

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async => const [];
}

/// 网易云音乐：搜索 / 歌曲详情补封面 / 歌词 / 免登录外链或登录后 eapi 取流。
class NeteasePlatform implements MusicPlatform {
  NeteasePlatform();

  static const Map<String, String> _baseHeaders = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://music.163.com/',
  };

  Map<String, String> _headers({bool withCookie = true}) {
    final cookie = PlatformCookies.of(MusicSource.netease);
    return {
      ..._baseHeaders,
      if (withCookie && cookie.isNotEmpty) 'Cookie': cookie,
    };
  }

  @override
  MusicSource get source => MusicSource.netease;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final url = 'https://music.163.com/api/search/get'
        '?s=${Uri.encodeQueryComponent(keyword)}&type=1&limit=$limit&offset=0';
    final res = await httpGet(url, headers: _headers());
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
        headers: _headers(),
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

  PlaybackTarget _targetFor(String url) {
    final cookie = PlatformCookies.of(MusicSource.netease);
    return PlaybackTarget(
      url: url,
      headers: {
        ..._baseHeaders,
        if (cookie.isNotEmpty) 'Cookie': cookie,
      },
    );
  }

  /// 登录后走 App 端 eapi 取流，可拿到会员曲目的完整地址；失败再回落免登录外链。
  Future<PlaybackTarget?> _resolveByEapi(Song song) async {
    final cookie = PlatformCookies.of(MusicSource.netease);
    if (cookie.isEmpty) return null;
    final device = randomHex(16);
    final csrf = cookieValue(cookie, const ['__csrf']);
    final levels = switch (PlatformSession.quality) {
      'standard' => const ['standard'],
      'higher' => const ['higher', 'standard'],
      'lossless' => const ['lossless', 'exhigh', 'higher', 'standard'],
      _ => const ['exhigh', 'higher', 'standard'],
    };
    for (final level in levels) {
      try {
        final payload = <String, dynamic>{
          'ids': '[${song.id}]',
          'level': level,
          'encodeType': 'aac',
          'header': {
            'os': 'android',
            'appver': '8.9.70',
            'osver': '13',
            'deviceId': device,
            'requestId': device,
            'channel': 'netease',
            'mobilename': 'Android',
            'resolution': '1920x1080',
            'versioncode': '140',
            'buildver': '${DateTime.now().millisecondsSinceEpoch ~/ 1000}',
          },
        };
        final enc = buildEapiPayload('/api/song/enhance/player/url/v1', payload);
        final res = await httpPost(
          'https://music.163.com/eapi/api/song/enhance/player/url/v1'
          '${csrf.isEmpty ? '' : '?csrf_token=${Uri.encodeQueryComponent(csrf)}'}',
          headers: {
            ..._baseHeaders,
            'Origin': 'https://music.163.com',
            'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
            'Cookie': cookie,
          },
          body: 'params=${Uri.encodeQueryComponent(enc.params)}',
          timeout: const Duration(seconds: 10),
        );
        if (res.statusCode != 200) continue;
        final root = _asMap(jsonDecode(_decodeLoose(res.text)));
        final data = _asList(root['data']);
        if (data.isEmpty) continue;
        final item = _asMap(data.first);
        final url = '${item['url'] ?? ''}'.trim();
        if (url.isEmpty) continue;
        return _targetFor(url);
      } catch (_) {
        // 尝试下一档音质。
      }
    }
    return null;
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    final fromEapi = await _resolveByEapi(song);
    if (fromEapi != null) return fromEapi;

    final outer = 'https://music.163.com/song/media/outer/url?id=${song.id}.mp3';
    final res = await httpGet(
      outer,
      headers: _headers(),
      followRedirects: false,
      timeout: const Duration(seconds: 12),
      maxBytes: 1024,
    );
    var loc = res.location ?? '';
    if (res.statusCode >= 300 && res.statusCode < 400 && loc.isNotEmpty) {
      if (loc.contains('/404') || loc.contains('music.163.com/404')) {
        throw const PlaybackUnavailable('该歌曲需要 VIP 或版权受限，请在设置中登录网易云音乐后重试');
      }
      if (loc.startsWith('http://')) loc = 'https://${loc.substring(7)}';
      return _targetFor(loc);
    }
    if (res.statusCode == 200 && res.contentType.toLowerCase().startsWith('audio/')) {
      return _targetFor(outer);
    }
    throw const PlaybackUnavailable('该歌曲需要 VIP 或版权受限，请在设置中登录网易云音乐后重试');
  }

  Future<Map<String, dynamic>> _weapiJson(
    String path,
    Map<String, dynamic> payload, {
    String? cookieOverride,
  }) async {
    final cookie = cookieOverride ?? PlatformCookies.of(MusicSource.netease);
    if (cookie.trim().isEmpty) {
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录网易云音乐后重试');
    }
    final csrf = cookieValue(cookie, const ['__csrf']);
    final built = buildWeapiPayload(payload, csrfToken: csrf);
    final res = await httpPost(
      'https://music.163.com$path',
      headers: {
        ..._baseHeaders,
        'Origin': 'https://music.163.com',
        'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
        'Cookie': cookie,
      },
      body: 'params=${Uri.encodeQueryComponent(built.params)}'
          '&encSecKey=${Uri.encodeQueryComponent(built.encSecKey)}',
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw HttpFetchException('网易云接口返回 ${res.statusCode}');
    }
    final root = _jsonObject(res.text, '网易云接口');
    final code = (root['code'] as num?)?.toInt() ?? 0;
    if (code == 301 || code == 401) {
      throw const PlaybackUnavailable('网易云登录态已失效，请重新登录网易云音乐');
    }
    return root;
  }

  Song? _songFromTrackRaw(Object? raw) {
    final m = _asMap(raw);
    final id = '${m['id'] ?? ''}'.trim();
    if (id.isEmpty) return null;
    final album = _asMap(m['al'] ?? m['album']);
    final artists = m['ar'] ?? m['artists'];
    var cover = '${album['picUrl'] ?? ''}'.trim();
    if (cover.startsWith('http://')) cover = 'https://${cover.substring(7)}';
    final fee = (m['fee'] as num?)?.toInt() ?? 0;
    var durMs = (m['dt'] as num?)?.toInt() ?? 0;
    if (durMs == 0) durMs = (m['duration'] as num?)?.toInt() ?? 0;
    return Song(
      id: id,
      source: MusicSource.netease,
      title: '${m['name'] ?? '未知歌曲'}'.trim(),
      artist: _joinArtists(artists),
      album: '${album['name'] ?? ''}'.trim(),
      coverUrl: cover.isEmpty ? null : cover,
      duration: Duration(milliseconds: durMs),
      vip: fee == 1 || fee == 4,
      playable: true,
    );
  }

  Future<String> _ensureUid() async {
    var uid = PlatformSession.uidOf(MusicSource.netease);
    if (uid.isNotEmpty) return uid;
    try {
      final root = await _weapiJson('/weapi/w/nuser/account/get', {});
      final account = _asMap(root['account']);
      final profile = _asMap(root['profile']);
      uid = '${account['id'] ?? profile['userId'] ?? ''}'.trim();
      if (uid.isNotEmpty) PlatformSession.setUid(MusicSource.netease, uid);
    } catch (_) {}
    if (uid.isEmpty) {
      throw const PlaybackUnavailable('未能获取网易云 UID，请重新登录网易云音乐');
    }
    return uid;
  }

  @override
  Future<List<Playlist>> fetchMyPlaylists() async {
    final uid = await _ensureUid();
    final root = await _weapiJson('/weapi/user/playlist', {
      'uid': uid,
      'limit': 100,
      'offset': 0,
      'includeVideo': true,
    });
    final out = <Playlist>[];
    final favs = <Playlist>[];
    for (final raw in _asList(root['playlist'])) {
      final m = _asMap(raw);
      final id = '${m['id'] ?? ''}'.trim();
      if (id.isEmpty) continue;
      var cover = '${m['coverImgUrl'] ?? ''}'.trim();
      if (cover.startsWith('http://')) cover = 'https://${cover.substring(7)}';
      final creator = '${_asMap(m['creator'])['nickname'] ?? ''}'.trim();
      final isFav = (m['specialType'] as num?)?.toInt() == 5;
      var name = '${m['name'] ?? ''}'.trim();
      if (name.isEmpty) name = isFav ? '我喜欢的音乐' : '未命名歌单';
      final pl = Playlist(
        id: id,
        source: MusicSource.netease,
        name: name,
        coverUrl: cover.isEmpty ? null : cover,
        trackCount: (m['trackCount'] as num?)?.toInt() ?? 0,
        creator: creator,
        kind: 'mine',
        sub: isFav ? '喜欢' : '',
      );
      if (isFav) {
        favs.add(pl);
      } else {
        out.add(pl);
      }
    }
    if (out.isEmpty && favs.isEmpty) {
      // 接口在 Cookie 过期时不报错、只返回空歌单，这里显式提示，避免显示成「无歌单」。
      throw const PlaybackUnavailable('未取到网易云歌单，登录态可能已过期，请重新登录网易云音乐');
    }
    return [...favs, ...out];
  }

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async {
    if (playlist.id.trim().isEmpty) return const [];
    final root = await _weapiJson('/weapi/v6/playlist/detail', {
      'id': playlist.id,
      'n': 1000,
      's': 8,
    });
    final pl = _asMap(root['playlist']);
    final out = <Song>[];
    for (final raw in _asList(pl['tracks'])) {
      final song = _songFromTrackRaw(raw);
      if (song != null) out.add(song);
    }
    return out;
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    final url =
        'https://music.163.com/api/song/lyric?id=${song.id}&lv=1&kv=1&tv=-1';
    final res = await httpGet(url, headers: _headers());
    if (res.statusCode != 200) {
      throw HttpFetchException('网易云歌词接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lrc = '${_asMap(root['lrc'])['lyric'] ?? ''}';
    final tlyric = '${_asMap(root['tlyric'])['lyric'] ?? ''}';
    return LrcParser.parse(lrc, translationRaw: tlyric);
  }
}

/// 网易云「每日推荐」歌曲（/api/v3/discovery/recommend/songs 免登录可用）。
Future<List<Song>> fetchNeteaseDailySongs({int limit = 30}) async {
  final cookie = PlatformCookies.of(MusicSource.netease);
  final res = await httpGet(
    'https://music.163.com/api/v3/discovery/recommend/songs?limit=$limit',
    headers: {
      'User-Agent': kDesktopUserAgent,
      'Referer': 'https://music.163.com/',
      if (cookie.isNotEmpty) 'Cookie': cookie,
    },
    timeout: const Duration(seconds: 10),
  );
  if (res.statusCode != 200) {
    throw HttpFetchException('网易云每日推荐接口返回 ${res.statusCode}');
  }
  final root = _asMap(jsonDecode(_decodeLoose(res.text)));
  final data = _asMap(root['data']);
  final list = _asList(data['dailySongs']);
  final out = <Song>[];
  for (final raw in list) {
    final m = _asMap(raw);
    final id = '${m['id'] ?? ''}';
    if (id.isEmpty) continue;
    final album = _asMap(m['al']);
    var cover = '${album['picUrl'] ?? ''}'.trim();
    if (cover.startsWith('http://')) cover = 'https://${cover.substring(7)}';
    final fee = (m['fee'] as num?)?.toInt() ?? 0;
    out.add(Song(
      id: id,
      source: MusicSource.netease,
      title: '${m['name'] ?? '未知歌曲'}'.trim(),
      artist: _joinArtists(m['ar']),
      album: '${album['name'] ?? ''}'.trim(),
      coverUrl: cover.isEmpty ? null : cover,
      duration: Duration(milliseconds: (m['dt'] as num?)?.toInt() ?? 0),
      vip: fee == 1 || fee == 4,
      playable: true,
    ));
    if (out.length >= limit) break;
  }
  return out;
}

/// QQ 音乐：搜索 / 歌词免登录；取流走 musicu CgiGetVkey，登录后可拿会员档 vkey。
class QQPlatform implements MusicPlatform {
  QQPlatform();

  static const Map<String, String> _baseHeaders = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://y.qq.com/',
  };
  static const String _musicU = 'https://u.y.qq.com/cgi-bin/musicu.fcg';

  @override
  MusicSource get source => MusicSource.qq;

  Map<String, String> _headers({bool withCookie = true}) {
    final cookie = PlatformCookies.of(MusicSource.qq);
    return {
      ..._baseHeaders,
      if (withCookie && cookie.isNotEmpty) 'Cookie': cookie,
    };
  }

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    // 主通道：c.y.qq.com 综合搜索，字段最全，但会偶发 500（服务端限流/风控）。
    Object? primaryError;
    try {
      final out = await _searchByCgi(keyword, limit: limit);
      if (out.isNotEmpty) return out;
    } catch (e) {
      primaryError = e;
    }
    // 兜底 1：smartbox 联想搜索（主通道 500 时仍稳定可用），再批量补详情拿封面/时长/媒体 mid。
    try {
      final out = await _searchBySmartbox(keyword, limit: limit);
      if (out.isNotEmpty) return out;
    } catch (e) {
      primaryError ??= e;
    }
    // 兜底 2：musicu 移动端搜索（部分网络环境下只有这条通道能出结果）。
    try {
      final out = await _searchByMusicU(keyword, limit: limit);
      if (out.isNotEmpty) return out;
    } catch (e) {
      primaryError ??= e;
    }
    if (primaryError != null) {
      throw HttpFetchException(
          'QQ音乐搜索暂时不可用（$primaryError），备用通道也没有结果；可先切换到网易云搜索');
    }
    return const <Song>[];
  }

  Future<List<Song>> _searchByCgi(String keyword, {required int limit}) async {
    final url = 'https://c.y.qq.com/soso/fcgi-bin/client_search_cp'
        '?w=${Uri.encodeQueryComponent(keyword)}&format=json&p=1&n=$limit&cr=1&new_json=1';
    final res = await httpGet(url, headers: _headers());
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐搜索接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final list = _asList(_asMap(_asMap(root['data'])['song'])['list']);
    final out = <Song>[];
    for (final raw in list) {
      final song = _songFromTrack(_asMap(raw), null);
      if (song != null) out.add(song);
    }
    return out;
  }

  /// smartbox 只返回 名称/歌手/songmid，需要再批量查一次详情才有封面、时长与媒体 mid。
  Future<List<Song>> _searchBySmartbox(String keyword, {required int limit}) async {
    if (limit <= 0) return const <Song>[];
    final url = 'https://c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg'
        '?key=${Uri.encodeQueryComponent(keyword)}&format=json';
    final res = await httpGet(url, headers: _headers());
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐联想搜索返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final items = _asList(_asMap(_asMap(root['data'])['song'])['itemlist']);
    final mids = <String>[];
    for (final raw in items) {
      final mid = '${_asMap(raw)['mid'] ?? ''}'.trim();
      if (mid.isNotEmpty && !mids.contains(mid)) mids.add(mid);
      if (mids.length >= limit) break;
    }
    if (mids.isEmpty) return const <Song>[];
    return _songDetailsBatch(mids);
  }

  /// 一次请求批量取多首歌详情：musicu 支持 req_0/req_1/... 多模块并行，避免 N 次往返。
  Future<List<Song>> _songDetailsBatch(List<String> mids) async {
    final body = <String, dynamic>{
      'comm': {'ct': 24, 'cv': 0},
    };
    for (var i = 0; i < mids.length; i++) {
      body['req_$i'] = {
        'module': 'music.pf_song_detail_svr',
        'method': 'get_song_detail',
        'param': {'song_mid': mids[i]},
      };
    }
    final text = await _musicUPost(jsonEncode(body));
    final root = _jsonObject(text, 'QQ音乐接口');
    final out = <Song>[];
    for (var i = 0; i < mids.length; i++) {
      final track = _asMap(_asMap(_asMap(root['req_$i'])['data'])['track_info']);
      if (track.isEmpty) continue;
      final song = _songFromTrack(track, mids[i]);
      if (song != null) out.add(song);
    }
    return out;
  }

  Future<List<Song>> _searchByMusicU(String keyword, {required int limit}) async {
    final body = jsonEncode({
      'comm': {'ct': 24, 'cv': 0},
      'req_1': {
        'module': 'music.search.SearchCgiService',
        'method': 'DoSearchForQQMusicMobile',
        'param': {
          'query': keyword,
          'num_per_page': limit,
          'page_num': 1,
          'search_type': 0,
          'grp': 1,
        },
      },
    });
    final text = await _musicUPost(body);
    final root = _jsonObject(text, 'QQ音乐接口');
    final box = _asMap(_asMap(_asMap(root['req_1'])['data'])['body'])['item_song'];
    final list = box is Map ? _asList(_asMap(box)['list']) : _asList(box);
    final out = <Song>[];
    for (final raw in list) {
      final song = _songFromTrack(_asMap(raw), null);
      if (song != null) out.add(song);
    }
    return out;
  }

  /// 把 QQ 的 track 结构（综合搜索 / 详情接口 / 移动搜索）统一转成 [Song]。
  Song? _songFromTrack(Map<String, dynamic> m, String? fallbackMid) {
    final mid = '${m['mid'] ?? fallbackMid ?? ''}'.trim();
    if (mid.isEmpty) return null;
    final title = '${m['name'] ?? m['title'] ?? ''}'.trim();
    if (title.isEmpty) return null;
    final album = _asMap(m['album']);
    final albumMid = '${album['mid'] ?? ''}'.trim();
    final pay = _asMap(m['pay']);
    final payPlay =
        (pay['payplay'] as num?)?.toInt() ?? (pay['pay_play'] as num?)?.toInt() ?? 0;
    final fileInfo = _asMap(m['file']);
    final mediaMid =
        '${m['media_mid'] ?? fileInfo['media_mid'] ?? fileInfo['strMediaMid'] ?? ''}'.trim();
    return Song(
      id: mid,
      source: MusicSource.qq,
      title: title,
      artist: _joinArtists(m['singer']),
      album: '${album['name'] ?? ''}'.trim(),
      coverUrl: albumMid.isEmpty
          ? null
          : 'https://y.gtimg.cn/music/photo_new/T002R300x300M000$albumMid.jpg',
      duration: Duration(seconds: (m['interval'] as num?)?.toInt() ?? 0),
      vip: payPlay != 0,
      playable: true,
      mediaMid: mediaMid.isEmpty ? null : mediaMid,
    );
  }

  Future<String> _musicUPost(String body, {String? cookieOverride}) async {
    final cookie = cookieOverride ?? PlatformCookies.of(MusicSource.qq);
    final res = await httpPost(
      _musicU,
      headers: {
        ..._baseHeaders,
        'Origin': 'https://y.qq.com',
        'Content-Type': 'application/json',
        if (cookie.isNotEmpty) 'Cookie': cookie,
      },
      body: body,
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐取流接口返回 ${res.statusCode}');
    }
    return res.text;
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    final cookie = PlatformCookies.of(MusicSource.qq);
    final logged = cookie.isNotEmpty;
    final uin = logged
        ? cookieValue(cookie, const ['uin', 'qqmusic_uin', 'p_uin', 'wxuin'])
            .replaceAll(RegExp(r'[^0-9]'), '')
        : '';
    final key = logged
        ? cookieValue(cookie,
            const ['qm_keyst', 'qqmusic_key', 'music_key', 'wxskey'])
        : '';
    final mid = song.mediaMid ?? song.id;
    final songmid = song.id;
    final guid = '${1000000000 + (DateTime.now().microsecondsSinceEpoch % 900000000)}';
    final formats = switch (PlatformSession.quality) {
      'standard' => const ['C400', 'M500', 'M800', 'F000', 'RS01'],
      'higher' => const ['M800', 'F000', 'RS01', 'C400', 'M500'],
      'lossless' => const ['F000', 'RS01', 'M800', 'C400', 'M500'],
      _ => const ['M800', 'F000', 'RS01', 'C400', 'M500'],
    };
    const exts = ['.mp3', '.flac', '.flac', '.m4a', '.mp3'];
    final filenames = <String>[];
    final mids = <String>[];
    final types = <int>[];
    for (var i = 0; i < formats.length; i++) {
      filenames.add('${formats[i]}$mid${exts[i]}');
      mids.add(songmid);
      types.add(0);
    }
    final body = jsonEncode({
      'comm': {
        'uin': logged && uin.isNotEmpty ? uin : '0',
        'format': 'json',
        'ct': 19,
        'cv': 0,
        'authst': logged ? key : '',
      },
      'req_0': {
        'module': 'vkey.GetVkeyServer',
        'method': 'CgiGetVkey',
        'param': {
          'guid': guid,
          'songmid': mids,
          'songtype': types,
          'uin': logged && uin.isNotEmpty ? uin : '0',
          'loginflag': 1,
          'platform': '20',
          'filename': filenames,
        },
      },
    });
    final text = await _musicUPost(body);
    final root = _jsonObject(text, 'QQ音乐接口');
    final req0 = _asMap(root['req_0']);
    final data = _asMap(req0['data']);
    final sipList = _asList(data['sip']);
    var sip = sipList.isEmpty ? '' : '${sipList.first}'.trim();
    if (sip.isEmpty) sip = 'https://ws.stream.qqmusic.qq.com/';
    if (!sip.endsWith('/')) sip = '$sip/';
    var allNoRight = true;
    for (final raw in _asList(data['midurlinfo'])) {
      final item = _asMap(raw);
      final purl = '${item['purl'] ?? ''}'.trim();
      if (purl.isNotEmpty) {
        var streamUrl = '$sip$purl';
        // Android 9+ 默认禁止明文 HTTP；QQ 音乐 CDN 同时支持 HTTPS，统一升级。
        if (streamUrl.startsWith('http://')) {
          streamUrl = 'https://${streamUrl.substring(7)}';
        }
        return PlaybackTarget(
          url: streamUrl,
          headers: {
            ..._baseHeaders,
            if (cookie.isNotEmpty) 'Cookie': cookie,
          },
        );
      }
      final resultCode = (item['result'] as num?)?.toInt() ?? 0;
      if (resultCode != 104003) allNoRight = false;
    }
    final base = allNoRight
        ? 'QQ 音乐：这首歌各档音质均需要 VIP 权限'
        : 'QQ 音乐：未返回可用播放地址（可能是版权受限或登录态已过期）';
    throw PlaybackUnavailable(
        logged ? '$base，请检查会员或重新登录 QQ 音乐' : '$base，请在设置中登录 QQ 音乐后重试');
  }

  static String _hash33(String key) {
    var hash = 5381;
    for (final code in key.codeUnits) {
      hash = ((hash << 5) + hash + code) & 0x7FFFFFFF;
    }
    return '$hash';
  }

  String _uinFromCookie(String cookie) => cookieValue(
        cookie,
        const ['uin', 'qqmusic_uin', 'p_uin', 'wxuin'],
      ).replaceAll(RegExp(r'[^0-9]'), '');

  String _keyFromCookie(String cookie) => cookieValue(
        cookie,
        const ['qm_keyst', 'qqmusic_key', 'music_key', 'wxskey'],
      );

  Map<String, dynamic> _comm(String uin, String key, int ct) => {
        'ct': ct,
        'cv': 0,
        'format': 'json',
        'uin': uin,
        'tmeLoginType': uin.length >= 19 ? '1' : '0',
        'g_tk': _hash33(key),
        'authst': key,
      };

  Song? _songFromPlaylistRaw(Object? raw) {
    final m = _asMap(raw);
    final mid = '${m['mid'] ?? ''}'.trim();
    if (mid.isEmpty) return null;
    final album = _asMap(m['album']);
    final albumMid = '${album['mid'] ?? ''}'.trim();
    final pay = _asMap(m['pay']);
    final payPlay =
        (pay['payplay'] as num?)?.toInt() ?? (pay['pay_play'] as num?)?.toInt() ?? 0;
    final fileInfo = _asMap(m['file']);
    final mediaMid =
        '${m['media_mid'] ?? fileInfo['media_mid'] ?? fileInfo['strMediaMid'] ?? ''}'.trim();
    var title = '${m['name'] ?? m['title'] ?? ''}'.trim();
    if (title.isEmpty) title = '未知歌曲';
    return Song(
      id: mid,
      source: MusicSource.qq,
      title: title,
      artist: _joinArtists(m['singer']),
      album: '${album['name'] ?? ''}'.trim(),
      coverUrl: albumMid.isEmpty
          ? null
          : 'https://y.gtimg.cn/music/photo_new/T002R300x300M000$albumMid.jpg',
      duration: Duration(seconds: (m['interval'] as num?)?.toInt() ?? 0),
      vip: payPlay != 0,
      playable: true,
      mediaMid: mediaMid.isEmpty ? null : mediaMid,
    );
  }

  @override
  Future<List<Playlist>> fetchMyPlaylists() async {
    final cookie = PlatformCookies.of(MusicSource.qq);
    final uin = _uinFromCookie(cookie);
    final key = _keyFromCookie(cookie);
    if (uin.isEmpty || key.isEmpty) {
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录 QQ 音乐后查看我的歌单');
    }
    final body = jsonEncode({
      'comm': _comm(uin, key, 24),
      'req_0': {
        'module': 'music.musicasset.PlaylistBaseRead',
        'method': 'GetPlaylistByUin',
        'param': {'uin': uin},
      },
    });
    final text = await _musicUPost(body, cookieOverride: cookie);
    final root = _jsonObject(text, 'QQ音乐接口');
    final req0 = _asMap(root['req_0']);
    final code = (req0['code'] as num?)?.toInt() ?? -1;
    if (code == 80030) {
      // 实测未登录 / 凭据无效时固定返回 80030。
      throw const PlaybackUnavailable('QQ 音乐登录态无效或已过期，请重新登录 QQ 音乐');
    }
    if (code != 0) {
      throw PlaybackUnavailable('QQ 音乐歌单接口返回 code=$code，请检查登录态是否过期');
    }
    final data = _asMap(req0['data']);
    final list = <Playlist>[];
    final seen = <String>{};
    for (final raw in _asList(data['v_playlist'])) {
      final m = _asMap(raw);
      var id = '${m['tid'] ?? ''}'.trim();
      if (id.isEmpty) id = '${m['disstid'] ?? ''}'.trim();
      final isLiked = '${m['dirId'] ?? ''}' == '201';
      var name = '${m['dirName'] ?? m['title'] ?? ''}'.trim();
      if (isLiked) {
        if (id.isEmpty) id = 'liked-$uin';
        if (name.isEmpty) name = '我喜欢';
      }
      if (id.isEmpty || !seen.add(id)) continue;
      var cover = '${m['picUrl'] ?? m['cover'] ?? ''}'.trim();
      if (cover.startsWith('http://')) cover = 'https://${cover.substring(7)}';
      var creator = '${m['nickname'] ?? m['creator'] ?? ''}'.trim();
      if (creator.isEmpty) creator = 'QQ $uin';
      list.add(Playlist(
        id: id,
        source: MusicSource.qq,
        name: name.isEmpty ? '未命名歌单' : name,
        coverUrl: cover.isEmpty ? null : cover,
        trackCount: (m['songNum'] as num?)?.toInt() ?? 0,
        creator: creator,
        kind: 'mine',
        meta: isLiked ? 'liked' : '',
        sub: isLiked ? '喜欢' : '',
      ));
    }
    if (!list.any((p) => p.meta == 'liked')) {
      list.insert(
        0,
        Playlist(
          id: 'liked-$uin',
          source: MusicSource.qq,
          name: '我喜欢',
          creator: 'QQ $uin',
          kind: 'mine',
          meta: 'liked',
          sub: '喜欢',
        ),
      );
    }
    return list;
  }

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async {
    final cookie = PlatformCookies.of(MusicSource.qq);
    final uin = _uinFromCookie(cookie);
    final key = _keyFromCookie(cookie);
    if (uin.isEmpty || key.isEmpty) {
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录 QQ 音乐后查看歌单');
    }
    final out = <Song>[];
    if (playlist.meta == 'liked') {
      for (var page = 0; page < 20; page++) {
        final body = jsonEncode({
          'comm': _comm(uin, key, 24),
          'req_0': {
            'module': 'music.srfDissInfo.SpecialSong',
            'method': 'GetSongList',
            'param': {'uin': uin, 'dirid': 201, 'page': page, 'num': 100},
          },
        });
        final text = await _musicUPost(body, cookieOverride: cookie);
        final root = _jsonObject(text, 'QQ音乐接口');
        final data = _asMap(_asMap(root['req_0'])['data']);
        if (data.isEmpty) break;
        var got = 0;
        for (final raw in _asList(data['songlist'])) {
          final s = _songFromPlaylistRaw(raw);
          if (s != null) {
            out.add(s);
            got++;
          }
        }
        final total = (data['total'] as num?)?.toInt() ?? 0;
        if (got == 0 || (total > 0 && out.length >= total)) break;
      }
      return out;
    }
    if (playlist.id.trim().isEmpty) return out;
    var begin = 0;
    for (var page = 0; page < 20; page++) {
      final body = jsonEncode({
        'comm': _comm(uin, key, 24),
        'req_0': {
          'module': 'music.srfDissInfo.DissInfo',
          'method': 'CgiGetDiss',
          'param': {
            'disstid': int.tryParse(playlist.id) ?? playlist.id,
            'dirid': 0,
            'tag': 1,
            'song_begin': begin,
            'song_num': 100,
            'userinfo': 1,
          },
        },
      });
      final text = await _musicUPost(body, cookieOverride: cookie);
      final root = _jsonObject(text, 'QQ音乐接口');
      final data = _asMap(_asMap(root['req_0'])['data']);
      if (data.isEmpty) break;
      var got = 0;
      for (final raw in _asList(data['songlist'])) {
        final s = _songFromPlaylistRaw(raw);
        if (s != null) {
          out.add(s);
          got++;
        }
      }
      if (got < 100) break;
      begin += 100;
    }
    return out;
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    final url = 'https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg'
        '?songmid=${song.id}&format=json&nobase64=1&g_tk=5381';
    final res = await httpGet(url, headers: _headers());
    if (res.statusCode != 200) {
      throw HttpFetchException('QQ音乐歌词接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lrc = decodeHtmlEntities('${root['lyric'] ?? ''}');
    final trans = decodeHtmlEntities('${root['trans'] ?? ''}');
    return LrcParser.parse(lrc, translationRaw: trans);
  }
}

/// 酷狗音乐：搜索免登录；取流使用登录后的 userid/token + md5 签名。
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
    final cookie = PlatformCookies.of(MusicSource.kugou);
    final url = 'https://songsearch.kugou.com/song_search_v2'
        '?keyword=${Uri.encodeQueryComponent(keyword)}&page=1&pagesize=$limit'
        '&platform=WebFilter&userid=0&clientver=2000&iscorrection=1'
        '&privilege_filter=0&filter=10';
    final res = await httpGet(
      url,
      headers: {..._headers, if (cookie.isNotEmpty) 'Cookie': cookie},
    );
    if (res.statusCode != 200) {
      throw HttpFetchException('酷狗搜索接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    final lists = _asList(_asMap(root['data'])['lists']);
    final out = <Song>[];
    for (final raw in lists) {
      final m = _asMap(raw);
      final hash = '${m['FileHash'] ?? m['HQFileHash'] ?? m['SQFileHash'] ?? m['ResFileHash'] ?? ''}'.trim();
      if (hash.isEmpty) continue;
      var img = '${m['Image'] ?? ''}'.trim();
      if (img.contains('{size}')) img = img.replaceAll('{size}', '240');
      if (img.startsWith('http://')) img = 'https://${img.substring(7)}';
      final privilege = (m['Privilege'] as num?)?.toInt() ?? 0;
      final payType = (m['PayType'] as num?)?.toInt() ?? 0;
      var dur = (m['Duration'] as num?)?.toDouble() ?? 0;
      if (dur <= 0) dur = (m['FileDuration'] as num?)?.toDouble() ?? 0;
      out.add(Song(
        id: hash,
        source: MusicSource.kugou,
        title: '${m['SongName'] ?? m['FileName'] ?? '未知歌曲'}'.trim(),
        artist: '${m['SingerName'] ?? '未知歌手'}'.trim(),
        album: '${m['AlbumName'] ?? ''}'.trim(),
        coverUrl: img.isEmpty ? null : img,
        duration: Duration(seconds: dur.round()),
        vip: payType != 0 || (privilege >= 10 && privilege != 0),
        playable: true,
      ));
    }
    return out;
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    final cookie = PlatformCookies.of(MusicSource.kugou);
    final uidRaw = cookieValue(
        cookie, const ['userid', 'KugooID', 'kugouID', 'UserId', 'uid', 'kg_uid']);
    final uid = uidRaw == '0' ? '' : uidRaw;
    final token = cookieValue(cookie, const ['t', 'token', 'Token', 'kg_token']);
    if (uid.isEmpty || token.isEmpty) {
      throw const PlaybackUnavailable('酷狗音乐：请先在「设置 → 账号登录」登录酷狗后重试');
    }
    final hash = song.id.toLowerCase();
    final key = md5Hex('${hash}kgcloud');
    final url = 'https://m.kugou.com/app/i/getSongInfo.php?cmd=playInfo'
        '&hash=$hash&key=$key&userid=$uid&token=${Uri.encodeQueryComponent(token)}';
    final res = await httpGet(
      url,
      headers: {..._headers, 'Referer': 'https://m.kugou.com/', 'Cookie': cookie},
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw HttpFetchException('酷狗取流接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    var stream = '${root['url'] ?? ''}'.trim();
    if (stream.isEmpty) {
      for (final backup in _asList(root['backup_url'])) {
        final s = '$backup'.trim();
        if (s.isNotEmpty) {
          stream = s;
          break;
        }
      }
    }
    if (stream.isEmpty) {
      final err = '${root['error'] ?? ''}'.trim();
      throw PlaybackUnavailable(
          '酷狗音乐：未返回播放地址${err.isEmpty ? '' : '（$err）'}，可能需要 VIP 或登录态已过期');
    }
    return PlaybackTarget(
      url: stream,
      headers: {..._headers, 'Referer': 'https://m.kugou.com/', 'Cookie': cookie},
    );
  }

  @override
  Future<List<Playlist>> fetchMyPlaylists() async {
    final cookie = PlatformCookies.of(MusicSource.kugou);
    var uid = PlatformSession.uidOf(MusicSource.kugou);
    if (uid.isEmpty) {
      uid = cookieValue(
        cookie,
        const ['userid', 'KugooID', 'kugouID', 'UserId', 'uid', 'kg_uid'],
      );
    }
    if (uid.isEmpty || uid == '0') {
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录酷狗音乐后查看我的歌单');
    }
    final res = await httpGet(
      'https://m.kugou.com/plist/index/$uid?json=true',
      headers: {..._headers, 'Referer': 'https://m.kugou.com/', if (cookie.isNotEmpty) 'Cookie': cookie},
      timeout: const Duration(seconds: 10),
    );
    if (res.statusCode != 200) {
      throw HttpFetchException('酷狗歌单接口返回 ${res.statusCode}');
    }
    final root = _asMap(jsonDecode(_decodeLoose(res.text)));
    List<dynamic> arr = _asList(_asMap(_asMap(_asMap(root['list'])['list'])['info']));
    if (arr.isEmpty) {
      arr = _asList(_asMap(_asMap(_asMap(root['plist'])['list'])['info']));
    }
    if (arr.isEmpty) arr = _asList(_asMap(root['data'])['info']);
    var total = (_asMap(_asMap(root['list'])['list'])['total'] as num?)?.toInt() ?? 0;
    if (total == 0) {
      total = (_asMap(_asMap(root['plist'])['list'])['total'] as num?)?.toInt() ?? 0;
    }
    String pickStr(Map<String, dynamic> m, List<String> keys) {
      for (final k in keys) {
        final v = '${m[k] ?? ''}'.trim();
        if (v.isNotEmpty) return v;
      }
      return '';
    }
    String pickId(Map<String, dynamic> m) => pickStr(m, const [
          'specialid', 'special_id', 'global_collection_id', 'gcid', 'listid', 'plistid', 'id',
        ]);
    if (total == 600 && arr.isNotEmpty) {
      final firstId = pickId(_asMap(arr.first));
      if (firstId == '3900117') {
        throw const PlaybackUnavailable('酷狗登录态无效或账号没有公开歌单，请重新登录酷狗音乐');
      }
    }
    final out = <Playlist>[];
    for (final raw in arr) {
      final m = _asMap(raw);
      final id = pickId(m);
      if (id.isEmpty) continue;
      var img = pickStr(m, const ['imgurl', 'img_url', 'img', 'cover', 'banner_url', 'pic']);
      if (img.contains('{size}')) img = img.replaceAll('{size}', '240');
      if (img.startsWith('http://')) img = 'https://${img.substring(7)}';
      var count = 0;
      for (final k in const ['songcount', 'song_count', 'total_count', 'total', 'songnum', 'count']) {
        final v = (m[k] as num?)?.toInt() ?? 0;
        if (v != 0) {
          count = v;
          break;
        }
      }
      out.add(Playlist(
        id: id,
        source: MusicSource.kugou,
        name: pickStr(m, const ['specialname', 'special_name', 'listname', 'playlistname', 'name', 'title']),
        coverUrl: img.isEmpty ? null : img,
        trackCount: count,
        creator: pickStr(m, const ['username', 'nickname', 'singername']),
        kind: 'mine',
      ));
    }
    return out;
  }

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async {
    if (playlist.id.trim().isEmpty) return const [];
    final cookie = PlatformCookies.of(MusicSource.kugou);
    final out = <Song>[];
    var total = 0x7fffffff;
    for (var page = 1; page <= 20 && out.length < total; page++) {
      final url = 'https://mobiles.kugou.com/api/v3/special/song'
          '?specialid=${Uri.encodeQueryComponent(playlist.id)}'
          '&page=$page&pagesize=100&plat=0&version=8000&area_code=1&mid=1';
      final res = await httpGet(
        url,
        headers: {..._headers, if (cookie.isNotEmpty) 'Cookie': cookie},
        timeout: const Duration(seconds: 12),
      );
      if (res.statusCode != 200) {
        throw HttpFetchException('酷狗歌单曲目接口返回 ${res.statusCode}');
      }
      final root = _asMap(jsonDecode(_decodeLoose(res.text)));
      final data = _asMap(root['data']);
      final t = (data['total'] as num?)?.toInt() ?? 0;
      if (t > 0) total = t;
      final info = _asList(data['info']);
      if (info.isEmpty) break;
      for (final raw in info) {
        final m = _asMap(raw);
        final hash = '${m['hash'] ?? ''}'.trim();
        if (hash.isEmpty) continue;
        final fn = '${m['filename'] ?? ''}'.trim();
        var artist = '';
        var name = fn;
        final dash = fn.indexOf(' - ');
        if (dash > 0) {
          artist = fn.substring(0, dash).trim();
          name = fn.substring(dash + 3).trim();
        }
        final aid = (m['album_id'] as num?)?.toInt() ?? 0;
        final priv = (m['privilege'] as num?)?.toInt() ?? 0;
        final dur = (m['duration'] as num?)?.toDouble() ?? 0;
        out.add(Song(
          id: hash,
          source: MusicSource.kugou,
          title: name.isEmpty ? '未知歌曲' : name,
          artist: artist.isEmpty ? '未知歌手' : artist,
          album: '',
          coverUrl: aid > 0 ? 'https://imge.kugou.com/stdmusic/240/$aid.jpg' : null,
          duration: Duration(seconds: dur.round()),
          vip: priv >= 10 && priv != 0,
          playable: true,
        ));
      }
      if (info.length < 100) break;
    }
    return out;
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

/// 汽水音乐：车机开放平台免登录搜索，seo_track 取流与歌词；登录后可复用 Cookie。
class QishuiPlatform implements MusicPlatform {
  QishuiPlatform();

  @override
  MusicSource get source => MusicSource.qishui;

  static String _coverOf(Map<String, dynamic> display) {
    for (final key in const ['cover_url', 'url_cover', 'cover']) {
      final candidate = display[key];
      if (candidate is Map) {
        final built = _buildCover(_asMap(candidate));
        if (built.isNotEmpty) return built;
      } else if (candidate is String && candidate.trim().isNotEmpty) {
        return candidate.trim();
      }
    }
    return _buildCover(display);
  }

  static String _buildCover(Map<String, dynamic> c) {
    final urls = _asList(c['urls']);
    final host = urls.isNotEmpty
        ? '${urls.first}'.trim()
        : '${c['url'] ?? ''}'.trim();
    final uri = '${c['uri'] ?? ''}'.trim();
    final tpl = '${c['template_prefix'] ?? ''}'.trim();
    if (host.isEmpty || uri.isEmpty) return '';
    if (tpl.isEmpty) return '$host$uri';
    // 抖音图床支持直接换后缀转成 JPEG，避免 Flutter 部分平台不认 webp。
    return '$host$uri~$tpl-image.jpeg';
  }

  String _artistNames(Object? links) {
    final names = _asList(links)
        .map((e) => '${_asMap(e)['name'] ?? ''}'.trim())
        .where((e) => e.isNotEmpty)
        .toList();
    return names.isEmpty ? '未知歌手' : names.join(' / ');
  }

  Song? _toSong(Object? rawTrack) {
    final track = _asMap(rawTrack);
    if (track.isEmpty) return null;
    final base = track['base_info'] is Map ? _asMap(track['base_info']) : track;
    final id = '${base['id'] ?? ''}'.trim();
    if (id.isEmpty) return null;
    final related = _asMap(track['related_info']);
    final display = _asMap(track['display_info']);
    final commerce = _asMap(track['commerce_info']);
    final label = _asMap(track['label_info']);
    final condition = '${commerce['playable_condition'] ?? ''}'.trim();
    var vip = condition.isNotEmpty && condition != '1 == 1';
    if (label['only_vip_playable'] == true) vip = true;
    final artistLinks = related['artist_links'] ?? track['artist_links'];
    final albumLink = _asMap(related['album_link']);
    var durationMs = (base['duration_ms'] as num?)?.toInt() ?? 0;
    if (durationMs == 0) durationMs = (track['duration_ms'] as num?)?.toInt() ?? 0;
    if (durationMs == 0) durationMs = (track['duration'] as num?)?.toInt() ?? 0;
    return Song(
      id: id,
      source: MusicSource.qishui,
      title: '${base['name'] ?? track['name'] ?? '未知歌曲'}'.trim(),
      artist: _artistNames(artistLinks),
      album: '${albumLink['name'] ?? ''}'.trim(),
      coverUrl: _coverOf(display).isEmpty ? null : _coverOf(display),
      duration: Duration(milliseconds: durationMs),
      vip: vip,
      playable: true,
    );
  }

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    final q = keyword.trim();
    if (q.isEmpty) return const [];
    final body = <String, dynamic>{
      'q': q,
      'cursor': 0,
      'search_id': '',
      'from_search_id': '',
      'search_method': 'input',
      'search_type': 'track',
      'search_scene': 'normal',
      'scene_name': 'search',
      'ab_param': '',
      'last_viewed_media': <String, dynamic>{},
      'common_params': <String, dynamic>{},
    };
    final data = await qishuiOpenCall('/search/', body);
    final out = <Song>[];
    for (final rawGroup in _asList(data['result_groups'])) {
      final group = _asMap(rawGroup);
      if ('${group['id'] ?? ''}' != 'tracks') continue;
      for (final rawRow in _asList(group['data'])) {
        final row = _asMap(rawRow);
        final tr = row['entity'] is Map
            ? _asMap(row['entity'])['track']
            : null;
        final track = tr ?? row['track_entity'] ?? (row['entity'] is Map ? _asMap(row['entity'])['track_entity'] : null);
        final song = _toSong(track);
        if (song != null) out.add(song);
        if (out.length >= limit) return out;
      }
    }
    return out;
  }

  Map<String, dynamic> _parseVideoModel(Object? vm) {
    if (vm is Map) return _asMap(vm);
    if (vm is String && vm.trim().isNotEmpty) {
      try {
        return _asMap(jsonDecode(vm));
      } catch (_) {}
    }
    return <String, dynamic>{};
  }

  bool _isEncryptedVideo(Map<String, dynamic> v) {
    final enc = _asMap(v['encrypt_info']);
    if (enc['encrypt'] == true) return true;
    if ('${enc['spade_a'] ?? ''}'.trim().isNotEmpty) return true;
    if ('${v['PlayAuth'] ?? ''}'.trim().isNotEmpty) return true;
    final encFlag = (v['Encrypt'] as num?)?.toInt() ?? 0;
    return encFlag != 0;
  }

  ({String url, double duration}) _bestVideoUrl(Map<String, dynamic> vm) {
    var best = '';
    var bestScore = -1.0;
    final duration = (vm['video_duration'] as num?)?.toDouble() ?? 0;
    for (final raw in _asList(vm['video_list'])) {
      final v = _asMap(raw);
      if (_isEncryptedVideo(v)) continue;
      var url = '${v['main_url'] ?? ''}'.trim();
      if (url.isEmpty) url = '${v['backup_url'] ?? ''}'.trim();
      if (url.isEmpty) continue;
      final meta = _asMap(v['video_meta']);
      final q = '${meta['quality'] ?? ''}';
      final rank = q == 'highest' ? 3 : (q == 'higher' ? 2 : (q == 'medium' ? 1 : 0));
      final score = rank * 1000000000.0 + ((meta['bitrate'] as num?)?.toDouble() ?? 0);
      if (score > bestScore) {
        bestScore = score;
        best = url;
      }
    }
    return (url: best, duration: duration);
  }

  bool _isPreviewTrack(Object? track, double vidDurSec) {
    final t = _asMap(track);
    if (t.isEmpty) return false;
    final pv = _asMap(t['preview']);
    if (((pv['duration'] as num?)?.toInt() ?? 0) > 0) return true;
    final trackMs = (t['duration'] as num?)?.toInt() ?? 0;
    if (trackMs > 5000 &&
        vidDurSec > 0 &&
        vidDurSec < (trackMs / 1000.0) * 0.85 - 0.5) {
      return true;
    }
    return false;
  }

  Map<String, String> _playHeaders({String? cookie}) => {
        'User-Agent': kDesktopUserAgent,
        'Referer': kQishuiReferer,
        if (cookie != null && cookie.isNotEmpty) 'Cookie': cookie,
      };

  String _qualityNote = '';

  String get lastQualityNote => _qualityNote;

  Future<String> _vodUrl(String vod, String cookie) async {
    try {
      final res = await httpGet(
        vod,
        headers: _playHeaders(cookie: cookie),
        timeout: const Duration(milliseconds: 2600),
      );
      if (res.statusCode != 200) return '';
      final root = _asMap(jsonDecode(res.text));
      final resultNode = _asMap(root['Result']);
      final dataNode = _asMap(root['data']);
      final list = _asList(_asMap(resultNode['Data'])['PlayInfoList'] ??
          dataNode['PlayInfoList'] ??
          root['PlayInfoList']);
      for (final it in list) {
        final url = '${_asMap(it)['MainPlayUrl'] ?? ''}'.trim();
        if (url.isNotEmpty) return url;
      }
    } catch (_) {}
    return '';
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async {
    if (song.id.trim().isEmpty) {
      throw const PlaybackUnavailable('汽水音乐歌曲 ID 为空');
    }
    _qualityNote = '';
    final cookie = PlatformCookies.of(MusicSource.qishui);

    // 1) Web seo_track 主通道：免费曲返回完整 AAC，会员曲返回试听片段。
    final seo = await qishuiFetchSeoTrack(song.id);
    if (seo != null) {
      final tp = _asMap(seo['track_player']);
      if (tp.isNotEmpty) {
        final vm = _parseVideoModel(tp['video_model']);
        var best = _bestVideoUrl(vm);
        var url = best.url;
        if (url.isEmpty) {
          final vod = '${tp['url_player_info'] ?? ''}'.trim();
          if (vod.isNotEmpty) url = await _vodUrl(vod, cookie);
        }
        if (url.isNotEmpty) {
          final preview = _isPreviewTrack(qishuiAt(seo, 'seo_track.track'), best.duration);
          _qualityNote = preview ? 'VIP 试听' : 'standard';
          return PlaybackTarget(url: url, headers: _playHeaders(cookie: cookie));
        }
      }
    }

    // 2) 旧车机 mget 兜底。
    try {
      final data = await qishuiOpenCall('/media/mget/', {
        'media_list': [
          {'id': song.id, 'type': 'track'}
        ],
        'card_context': <String, dynamic>{},
        'common_params': <String, dynamic>{},
      });
      Map<String, dynamic> track = <String, dynamic>{};
      for (final raw in _asList(data['media_list'])) {
        final m = _asMap(raw);
        final t = m['track'] ?? m['track_entity'] ?? (_asMap(m['media'])['track_entity']) ?? m;
        if (t is Map && t.isNotEmpty) {
          track = _asMap(t);
          break;
        }
      }
      if (track.isNotEmpty) {
        final pi = _asMap(track['player_info']);
        for (final variant in const ['full', 'preview']) {
          final vmi = _asMap(_asMap(pi[variant])['video_model_info']);
          if (vmi.isEmpty) continue;
          var best = _bestVideoUrl(_parseVideoModel(vmi['video_model']));
          var url = best.url;
          if (url.isEmpty) {
            final vod = '${vmi['url_player_info'] ?? ''}'.trim();
            if (vod.isNotEmpty) url = await _vodUrl(vod, cookie);
          }
          if (url.isNotEmpty) {
            _qualityNote = variant == 'preview' ? 'VIP 试听' : 'standard';
            return PlaybackTarget(url: url, headers: _playHeaders(cookie: cookie));
          }
        }
      }
    } catch (_) {
      // 忽略兜底异常，统一在下面给用户明确提示。
    }
    throw const PlaybackUnavailable('汽水音乐未返回可用音源（可能受 VIP 保护或歌曲已下架）');
  }

  Future<Map<String, dynamic>> _pcGet(String url, {String? cookieOverride}) async {
    final cookie = cookieOverride ?? PlatformCookies.of(MusicSource.qishui);
    final res = await httpGet(
      url,
      headers: {
        'User-Agent': kQishuiPcUa,
        'Referer': kQishuiReferer,
        if (cookie.isNotEmpty) 'Cookie': cookie,
      },
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode == 401 || res.statusCode == 403) {
      throw const PlaybackUnavailable('汽水音乐登录态已失效，请重新登录汽水音乐');
    }
    if (res.statusCode != 200) {
      throw HttpFetchException('汽水音乐接口返回 ${res.statusCode}');
    }
    // 实测未登录 / 登录态过期时该接口返回的不是 JSON（HTML 或空体），
    // 必须在这里转成可读提示，否则界面上会直接显示 FormatException。
    final root = _jsonObject(res.text, '汽水音乐接口');
    final statusRaw = root['status_code'] ?? _asMap(root['status_info'])['status_code'];
    final status = (statusRaw as num?)?.toInt() ?? 0;
    if (status == 8 || status == 401) {
      throw const PlaybackUnavailable('汽水音乐登录态已失效，请重新登录汽水音乐');
    }
    return root;
  }

  static String _lunaCover(Object? raw) {
    if (raw is! Map) return '';
    return _buildCover(raw.map((k, v) => MapEntry('$k', v)));
  }

  Song? _songFromLunaTrack(Object? raw) {
    final t = _asMap(raw);
    final id = '${t['id'] ?? ''}'.trim();
    final name = '${t['name'] ?? ''}'.trim();
    if (id.isEmpty || name.isEmpty) return null;
    final artists = _asList(t['artists'])
        .map((e) => '${_asMap(e)['name'] ?? ''}'.trim())
        .where((e) => e.isNotEmpty)
        .toList();
    final album = _asMap(t['album']);
    final cover = _lunaCover(album['url_cover']);
    final label = _asMap(t['label_info']);
    return Song(
      id: id,
      source: MusicSource.qishui,
      title: name,
      artist: artists.isEmpty ? '未知歌手' : artists.join(' / '),
      album: '${album['name'] ?? ''}'.trim(),
      coverUrl: cover.isEmpty ? null : cover,
      duration: Duration(milliseconds: (t['duration'] as num?)?.toInt() ?? 0),
      vip: label['only_vip_playable'] == true,
      playable: true,
      mediaMid: id,
    );
  }

  @override
  Future<List<Playlist>> fetchMyPlaylists() async {
    final cookie = PlatformCookies.of(MusicSource.qishui);
    if (cookie.trim().isEmpty) {
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录汽水音乐后查看我的歌单');
    }
    final root = await _pcGet('$kQishuiPcBase/me/playlist?aid=386088');
    final statusRaw = root['status_code'] ?? _asMap(root['status_info'])['status_code'];
    final code = (statusRaw as num?)?.toInt() ?? 0;
    if (code != 0) {
      throw PlaybackUnavailable('汽水音乐歌单接口返回 status_code=$code，请检查登录态是否过期');
    }
    final out = <Playlist>[];
    for (final raw in _asList(root['playlists'])) {
      final m = _asMap(raw);
      final id = '${m['id'] ?? ''}'.trim();
      if (id.isEmpty) continue;
      var name = '${m['title'] ?? ''}'.trim();
      if (name.isEmpty) name = '${m['public_title'] ?? ''}'.trim();
      var cover = _coverOf(_asMap(m['cover_url']));
      if (cover.isEmpty) cover = _coverOf(_asMap(m['url_cover']));
      var count = (m['stats'] is Map)
          ? ((_asMap(m['stats'])['count'] as num?)?.toInt() ?? 0)
          : 0;
      if (count <= 0 && m['resource_cnt'] is Map) {
        count = (_asMap(m['resource_cnt'])['count'] as num?)?.toInt() ?? 0;
      }
      out.add(Playlist(
        id: id,
        source: MusicSource.qishui,
        name: name.isEmpty ? '未命名歌单' : name,
        coverUrl: cover.isEmpty ? null : cover,
        trackCount: count,
        creator: '${_asMap(m['owner'])['nickname'] ?? ''}'.trim(),
        kind: 'mine',
      ));
    }
    return out;
  }

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async {
    if (playlist.id.trim().isEmpty) return const [];
    if (PlatformCookies.of(MusicSource.qishui).trim().isEmpty) {
      // 未登录时该接口返回非 JSON，先给出可执行提示，避免抛出解析异常。
      throw const PlaybackUnavailable('请先在「设置 → 账号登录」登录汽水音乐后打开歌单');
    }
    final seen = <String>{};
    final out = <Song>[];
    var cursor = 0;
    var target = playlist.trackCount;
    for (var page = 0; page < 12; page++) {
      var url = 'https://api.qishui.com/luna/playlist/detail'
          '?aid=386088&count=100&playlist_id=${Uri.encodeQueryComponent(playlist.id)}';
      if (cursor > 0) url += '&cursor=$cursor';
      final root = await _pcGet(url);
      if (page == 0) {
        final pl = _asMap(root['playlist']);
        final tracks = (pl['count_tracks'] as num?)?.toInt() ??
            (_asMap(pl['stats'])['count_visible'] as num?)?.toInt() ??
            0;
        if (tracks > 0) target = tracks;
      }
      var rawCount = 0;
      var added = 0;
      for (final raw in _asList(root['media_resources'])) {
        rawCount++;
        final m = _asMap(raw);
        final entity = _asMap(m['entity']);
        final wrapper = _asMap(entity['track_wrapper']);
        final track = wrapper['track'] ?? entity['track'];
        final song = _songFromLunaTrack(track);
        if (song == null) continue;
        if (!seen.add(song.id)) continue;
        out.add(song);
        added++;
      }
      final next = (root['next_cursor'] as num?)?.toInt() ?? 0;
      if (rawCount == 0 || added == 0 || next <= cursor) break;
      if (target > 0 && out.length >= target) break;
      cursor = next;
    }
    return out;
  }

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async {
    try {
      final seo = await qishuiFetchSeoTrack(song.id);
      if (seo != null) {
        final krc = '${qishuiAt(seo, 'lyric.content') ?? ''}';
        if (krc.trim().isNotEmpty) {
          final type = '${qishuiAt(seo, 'lyric.type') ?? ''}'.toLowerCase();
          if (type == 'lrc' || type == 'text') return LrcParser.parse(krc);
          final lrc = krcToLrc(krc);
          if (lrc.trim().isNotEmpty) return LrcParser.parse(lrc);
        }
      }
    } catch (_) {}
    try {
      final data = await qishuiOpenCall('/media/mget/', {
        'media_list': [
          {'id': song.id, 'type': 'track'}
        ],
        'card_context': <String, dynamic>{},
        'common_params': <String, dynamic>{},
      }, retry: true);
      for (final raw in _asList(data['media_list'])) {
        final m = _asMap(raw);
        final t = m['track'] ?? m['track_entity'] ?? (_asMap(m['media'])['track_entity']);
        if (t is! Map) continue;
        final krc = '${qishuiAt(t, 'display_info.lyric_info.lyric_entity.content') ?? ''}';
        if (krc.trim().isNotEmpty) return LrcParser.parse(krcToLrc(krc));
      }
    } catch (_) {}
    // 最后兜底：用网易云同曲歌词。
    try {
      final ne = NeteasePlatform();
      final candidates = await ne.search('${song.title} ${song.artist}'.trim(), limit: 3);
      if (candidates.isEmpty) return const [];
      final match = candidates.firstWhere((c) => c.softKey == song.softKey,
          orElse: () => candidates.first);
      return await ne.fetchLyrics(match);
    } catch (_) {
      return const [];
    }
  }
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

  @override
  Future<List<Playlist>> fetchMyPlaylists() async => const [];

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async => const [];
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
