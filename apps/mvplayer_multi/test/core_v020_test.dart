import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/models.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:shared_preferences/shared_preferences.dart';

Future<AppState> _makeState() async {
  SharedPreferences.setMockInitialValues({});
  final state = AppState(audioEnabled: false);
  await state.init();
  return state;
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v0.2.0 本地音乐与队列修复', () {
    test('本地文件名解析：曲目号、歌手 - 歌名与兜底', () {
      final a = parseLocalFileName(r'C:\Music\01. 周杰伦 - 晴天.mp3');
      expect(a.title, '晴天');
      expect(a.artist, '周杰伦');
      final b = parseLocalFileName('/music/03 - 夜曲.flac');
      expect(b.title, '夜曲');
      expect(b.artist, '未知歌手');
      final c = parseLocalFileName('/music/Demo Song.m4a');
      expect(c.title, 'Demo Song');
      expect(c.artist, '未知歌手');
    });

    test('本地平台：缺失文件明确报错，存在文件返回本地路径并读取外挂 LRC', () async {
      final tmp = await Directory.systemTemp.createTemp('mvp_local_test_');
      addTearDown(() => tmp.delete(recursive: true));
      final audio = File('${tmp.path}/歌手 - 歌名.mp3');
      await audio.writeAsBytes([0, 1, 2]);
      final lrc = File('${tmp.path}/歌手 - 歌名.lrc');
      await lrc.writeAsString('[00:01.00]第一句\n[00:03.50]第二句');

      final local = LocalPlatform();
      final song = Song(
        id: audio.path,
        source: MusicSource.local,
        title: '歌名',
        artist: '歌手',
        album: '本地音乐',
        localPath: audio.path,
        playable: true,
      );
      final target = await local.resolvePlayback(song);
      expect(target.filePath, audio.path);
      expect(target.url, isNull);
      final lines = await local.fetchLyrics(song);
      expect(lines.length, 2);
      expect(lines.first.text, '第一句');

      final missing = song.copyWith(localPath: '${tmp.path}/missing.mp3');
      await expectLater(
        local.resolvePlayback(missing),
        throwsA(isA<PlaybackUnavailable>()),
      );
    });

    test('单曲循环下手动下一首仍顺序切歌', () async {
      final state = await _makeState();
      addTearDown(state.dispose);
      const s1 = Song(
        id: '1',
        source: MusicSource.netease,
        title: '第一首',
        artist: 'A',
        album: '',
      );
      const s2 = Song(
        id: '2',
        source: MusicSource.netease,
        title: '第二首',
        artist: 'B',
        album: '',
      );
      await state.playFromList([s1, s2], 0);
      state.cyclePlayMode();
      expect(state.playMode, PlayMode.repeatOne);
      await state.next();
      expect(state.current?.id, '2');
      // 手动从队尾下一首回到第一首。
      await state.next();
      expect(state.current?.id, '1');
    });

    test('移出本地音乐同步清理收藏、最近播放与当前播放状态', () async {
      final tmp = await Directory.systemTemp.createTemp('mvp_local_remove_');
      addTearDown(() => tmp.delete(recursive: true));
      final file = File('${tmp.path}/a.mp3');
      await file.writeAsBytes([1, 2, 3]);
      final state = await _makeState();
      addTearDown(state.dispose);
      final song = Song(
        id: file.path,
        source: MusicSource.local,
        title: 'a',
        artist: 'b',
        album: '本地音乐',
        localPath: file.path,
        playable: true,
      );
      state.favorites.add(song);
      state.recent.add(song);
      await state.playSingle(song);
      await state.removeLocalSong(song);
      expect(state.localSongs, isEmpty);
      expect(state.favorites, isEmpty);
      expect(state.recent, isEmpty);
      expect(state.current, isNull);
      expect(file.existsSync(), isFalse);
    });
  });
}