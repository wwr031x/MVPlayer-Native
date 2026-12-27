import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/models.dart';
import 'package:mvplayer/core/platforms.dart';

/// 未登录 / 登录态过期时必须给出「可执行」的提示，
/// 而不是把 FormatException、空歌单或 HTTP 500 原文抛到界面上。
/// 这些用例全程不发网络请求（在请求之前就抛出）。
void main() {
  setUp(PlatformCookies.clear);

  test('汽水未登录：我的歌单明确提示登录，而不是解析异常', () async {
    await expectLater(
      QishuiPlatform().fetchMyPlaylists(),
      throwsA(isA<PlaybackUnavailable>().having(
        (e) => e.message,
        'message',
        contains('登录汽水音乐'),
      )),
    );
  });

  test('汽水未登录：打开歌单明确提示登录', () async {
    const playlist =
        Playlist(id: '7400000000000000001', source: MusicSource.qishui, name: '测试歌单');
    await expectLater(
      QishuiPlatform().fetchPlaylistTracks(playlist),
      throwsA(isA<PlaybackUnavailable>().having(
        (e) => e.message,
        'message',
        contains('登录汽水音乐'),
      )),
    );
  });

  test('网易云未登录：我的歌单明确提示登录', () async {
    await expectLater(
      NeteasePlatform().fetchMyPlaylists(),
      throwsA(isA<PlaybackUnavailable>().having(
        (e) => e.message,
        'message',
        contains('登录网易云音乐'),
      )),
    );
  });

  test('QQ 未登录：我的歌单明确提示登录', () async {
    await expectLater(
      QQPlatform().fetchMyPlaylists(),
      throwsA(isA<PlaybackUnavailable>().having(
        (e) => e.message,
        'message',
        contains('登录 QQ 音乐'),
      )),
    );
  });

  test('酷狗未登录：我的歌单明确提示登录', () async {
    await expectLater(
      KugouPlatform().fetchMyPlaylists(),
      throwsA(isA<PlaybackUnavailable>().having(
        (e) => e.message,
        'message',
        contains('登录酷狗音乐'),
      )),
    );
  });

  test('Cookie 归一化：花括号包裹 / 换行 / 多余分号都能被平台读到', () {
    PlatformCookies.set(MusicSource.qishui, '{\n sessionid=abc; csrf=def\n}');
    final cookie = PlatformCookies.of(MusicSource.qishui);
    expect(cookie, contains('sessionid=abc'));
    expect(cookie, isNot(contains('\n')));
    PlatformCookies.set(MusicSource.qishui, '   ');
    expect(PlatformCookies.of(MusicSource.qishui), isEmpty);
  });
}
