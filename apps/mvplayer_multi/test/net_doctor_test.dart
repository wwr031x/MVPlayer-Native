import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/accounts.dart';
import 'package:mvplayer/core/auth.dart';
import 'package:mvplayer/core/models.dart';
import 'package:mvplayer/core/net_doctor.dart';
import 'package:mvplayer/core/platforms.dart';

/// 假的登录入口：可控地「成功取码 / 取码失败 / 轮询失败」。
class _FakeAuth implements PlatformAuth {
  _FakeAuth(this.source, {this.qrThrows = false, this.pollThrows = false});

  @override
  final MusicSource source;
  final bool qrThrows;
  final bool pollThrows;

  @override
  bool get supportsQr => true;

  @override
  String get cookieUrl => 'https://example.com/login';

  @override
  String get cookieHelp => 'help';

  @override
  Future<PlatformAccount> loginByCookie(String cookie) async =>
      throw UnimplementedError();

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    if (qrThrows) throw Exception('取码接口 500');
    return QrLoginChallenge(
      source: source,
      key: 'abcdefghijklmn',
      qrData: 'https://qr.example/${source.name}',
    );
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    if (pollThrows) throw Exception('轮询接口超时');
    return const QrPollResult(QrPhase.waiting, message: '等待扫码');
  }
}

/// 假的曲库：可控地「有结果 + 有封面 / 空结果 / 抛异常」。
class _FakePlatform implements MusicPlatform {
  _FakePlatform(
    this.source, {
    this.coverUrl,
    this.empty = false,
    this.throws = false,
  });

  @override
  final MusicSource source;
  final String? coverUrl;
  final bool empty;
  final bool throws;

  @override
  Future<List<Song>> search(String keyword, {int limit = 12}) async {
    if (throws) throw Exception('搜索接口 500');
    if (empty) return const [];
    return [
      Song(
        id: '1',
        source: source,
        title: '晴天',
        artist: '周杰伦',
        album: '叶惠美',
        coverUrl: coverUrl,
      ),
    ];
  }

  @override
  Future<PlaybackTarget> resolvePlayback(Song song) async =>
      throw UnimplementedError();

  @override
  Future<List<LyricLine>> fetchLyrics(Song song) async =>
      throw UnimplementedError();

  @override
  Future<List<Playlist>> fetchMyPlaylists() async => const [];

  @override
  Future<List<Song>> fetchPlaylistTracks(Playlist playlist) async => const [];
}

NetDoctor _doctor({
  bool qrThrows = false,
  bool pollThrows = false,
  String? coverUrl = 'https://p1.music.126.net/a.jpg',
  bool searchEmpty = false,
  bool searchThrows = false,
  DoctorCover? coverResponse,
  Object? coverThrows,
  void Function(String url, Map<String, String> headers)? onCover,
}) {
  return NetDoctor(
    timeout: const Duration(seconds: 2),
    authOf: (source) => _FakeAuth(
      source,
      qrThrows: qrThrows,
      pollThrows: pollThrows,
    ),
    platformOf: (source) => _FakePlatform(
      source,
      coverUrl: coverUrl,
      empty: searchEmpty,
      throws: searchThrows,
    ),
    coverFetch: (url, headers, timeout) async {
      onCover?.call(url, headers);
      if (coverThrows != null) throw coverThrows;
      return coverResponse ??
          DoctorCover(200, Uint8List.fromList(List<int>.filled(2048, 7)));
    },
  );
}

void main() {
  group('NetDoctor 逐项自检', () {
    test('四平台全绿：运行环境 + 每平台 4 行，共 17 行', () async {
      final lines = await _doctor().run();

      expect(lines.length, 1 + NetDoctor.platforms.length * 4);
      expect(lines.every((l) => l.ok), isTrue);
      expect(lines.first.label, '运行环境');
      for (final source in NetDoctor.platforms) {
        final labels = lines.map((l) => l.label).where((l) => l.startsWith(source.label));
        expect(
          labels.toList(),
          [
            '${source.label} · 取二维码',
            '${source.label} · 轮询',
            '${source.label} · 搜索',
            '${source.label} · 封面',
          ],
        );
      }
    });

    test('取二维码失败：不再轮询，失败项带原始错误文本', () async {
      final lines = await _doctor(qrThrows: true).run();

      final qr = lines.where((l) => l.label.endsWith('· 取二维码'));
      expect(qr, hasLength(NetDoctor.platforms.length));
      expect(qr.every((l) => !l.ok && l.detail.contains('取码接口 500')), isTrue);
      expect(lines.where((l) => l.label.endsWith('· 轮询')), isEmpty);
    });

    test('轮询失败：判为 FAIL 并给出异常信息', () async {
      final lines = await _doctor(pollThrows: true).run();

      final poll = lines.where((l) => l.label.endsWith('· 轮询'));
      expect(poll, hasLength(NetDoctor.platforms.length));
      expect(poll.every((l) => !l.ok && l.detail.contains('轮询接口超时')), isTrue);
    });

    test('搜索抛异常：搜索 FAIL，封面行说明「搜索无结果，跳过」', () async {
      final lines = await _doctor(searchThrows: true).run();

      final search = lines.where((l) => l.label.endsWith('· 搜索'));
      expect(search.every((l) => !l.ok && l.detail.contains('搜索接口 500')), isTrue);
      final cover = lines.where((l) => l.label.endsWith('· 封面'));
      expect(cover.every((l) => !l.ok && l.detail == '搜索无结果，跳过'), isTrue);
    });

    test('封面非 200：判为 FAIL，detail 带 HTTP 状态与字节数', () async {
      final lines = await _doctor(
        coverResponse: DoctorCover(403, Uint8List(0)),
      ).run();

      final cover = lines.where((l) => l.label.endsWith('· 封面'));
      expect(cover, hasLength(NetDoctor.platforms.length));
      expect(cover.every((l) => !l.ok && l.detail.contains('HTTP 403')), isTrue);
    });

    test('封面过小（<=64B，常见于拦截页）：判为 FAIL', () async {
      final lines = await _doctor(
        coverResponse: DoctorCover(200, Uint8List.fromList(List<int>.filled(32, 1))),
      ).run();

      final cover = lines.where((l) => l.label.endsWith('· 封面'));
      expect(cover.every((l) => !l.ok), isTrue);
    });

    test('封面取图异常不抛出，转成 FAIL 行', () async {
      final lines = await _doctor(coverThrows: Exception('Socket 拒绝')).run();

      final cover = lines.where((l) => l.label.endsWith('· 封面'));
      expect(cover.every((l) => !l.ok && l.detail.contains('Socket 拒绝')), isTrue);
    });

    test('封面请求带上与域名匹配的 Referer 与图片 Accept', () async {
      final seen = <Map<String, String>>[];
      await _doctor(
        onCover: (url, headers) => seen.add(headers),
      ).run();

      expect(seen, isNotEmpty);
      expect(seen.first['Referer'], 'https://music.163.com/');
      expect(seen.first['Accept'], contains('image/'));
    });

    test('onLine 边跑边回调，最终列表与回调一致', () async {
      final streamed = <DoctorLine>[];
      final lines = await _doctor().run(onLine: streamed.add);

      expect(streamed.length, lines.length);
      expect(streamed.map((l) => l.label), lines.map((l) => l.label));
    });
  });

  group('NetDoctor 纯函数', () {
    test('coverRefererFor 按 CDN 域名给 Referer', () {
      expect(NetDoctor.coverRefererFor('https://p1.music.126.net/a.jpg'),
          'https://music.163.com/');
      expect(NetDoctor.coverRefererFor('https://y.gtimg.cn/music/a.jpg'),
          'https://y.qq.com/');
      expect(NetDoctor.coverRefererFor('https://imge.kugou.com/a.jpg'),
          'https://www.kugou.com/');
      expect(NetDoctor.coverRefererFor('https://p3.douyinpic.com/a.jpg'), isNull);
      expect(NetDoctor.coverRefererFor('not a url'), isNull);
    });

    test('reportLine 含状态、标签、耗时与详情', () {
      const line = DoctorLine(
        label: '网易云 · 封面',
        ok: false,
        elapsed: Duration(milliseconds: 137),
        detail: 'HTTP 403',
      );
      expect(line.reportLine, '[FAIL] 网易云 · 封面 · 137ms · HTTP 403');
    });

    test('toReport 带标题、全部行与 ISO 时间', () {
      final report = NetDoctor.toReport(const [
        DoctorLine(label: '运行环境', ok: true, detail: 'linux'),
        DoctorLine(label: 'QQ · 搜索', ok: true, elapsed: Duration(milliseconds: 9), detail: '2 条'),
      ]);

      expect(report, startsWith('MVPlayer 网络自检报告'));
      expect(report, contains('时间：'));
      expect(report, contains('[OK] 运行环境'));
      expect(report, contains('[OK] QQ · 搜索 · 9ms · 2 条'));
      expect(report.split('\n').where((l) => l.isNotEmpty).length, 4);
    });
  });
}
