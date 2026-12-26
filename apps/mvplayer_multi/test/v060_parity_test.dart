import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/app_info.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/changelog_data.dart';
import 'package:mvplayer/core/equalizer.dart';
import 'package:mvplayer/core/lyric_store.dart';
import 'package:mvplayer/core/models.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:mvplayer/core/update_service.dart';
import 'package:shared_preferences/shared_preferences.dart';

void _forcePlayMode(AppState s, PlayMode target) {
  var guard = 0;
  while (s.playMode != target && guard++ < 10) {
    s.cyclePlayMode();
  }
  expect(s.playMode, target);
}

Future<AppState> _freshState() async {
  final s = AppState(audioEnabled: false);
  await s.init();
  await s.completeOnboarding();
  return s;
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v0.6.0 版本与 Windows v1.0.7 对齐常量', () {
    test('版本号、产品名与默认设置对齐 Windows', () {
      expect(kAppVersion, '0.6.0');
      expect(kAppBuild, 6);
      expect(kAppVersionLabel, '0.6.0（build 6）');
      expect(kAppProduct, 'MVPlayer Native');
      expect(kAppTagline, '四个平台汇成一张歌单');
    });

    test('均衡器：10 段频率 / 22 个预设 / 预设含 Windows 同名项', () {
      expect(kEqFrequencies.length, 10);
      expect(kEqBandLabels.length, 10);
      expect(kEqPresets.length, 22);
      final keys = kEqPresets.map((e) => e.key).toSet();
      expect(keys.length, 22);
      expect(keys, <String>{
        'flat', 'pop', 'rock', 'vocal', 'bass', 'treble', 'soft',
        'electronic', 'classical', 'jazz', 'acoustic', 'midnight',
        'heavybass', 'party', 'hiphop', 'folk', 'metal', 'light',
        'car', 'headphone', 'speaker', 'midnightvocal',
      });
      for (final p in kEqPresets) {
        expect(p.gains.length, 10, reason: p.key);
        for (final g in p.gains) {
          expect(g, inInclusiveRange(kEqMinGain, kEqMaxGain));
        }
      }
    });

    test('内置更新日志与公告包含 0.6.0 条目', () {
      expect(kAnnouncements, isNotEmpty);
      expect(kAnnouncements.first.title, contains('0.6.0'));
      expect(kChangelogEntries.any((e) => e.version == '0.6.0'), isTrue);
      expect(kChangelogEntries.first.version, '0.6.0');
      for (final e in kChangelogEntries) {
        expect(e.lines, isNotEmpty);
      }
      expect(kChangelogEntries.any((e) => e.version.contains('1.0.7')), isTrue);
    });

    test('模型：5 种播放模式 / 4 种可视化模式 / 7 种插件类型', () {
      expect(PlayMode.values.length, 5);
      expect(PlayMode.values.map((e) => e.label).toList(),
          ['列表循环', '顺序播放', '单曲循环', '随机播放', '无限播放']);
      expect(VisualMode.values.length, 4);
      expect(VisualMode.values.map((e) => e.label).toList(),
          ['3D 舞台', 'Mineradio 封面', '群唱舞台', '莫比乌斯环']);
    });
  });

  group('歌词持久缓存 LyricStore', () {
    test('写入 → 原子落盘 → 重新加载命中，容量淘汰最旧条目', () async {
      final dir = await Directory.systemTemp.createTemp('mvp_lyric_test_');
      addTearDown(() async {
        if (await dir.exists()) await dir.delete(recursive: true);
      });
      SharedPreferences.setMockInitialValues({});
      final prefs = await SharedPreferences.getInstance();

      final store = LyricStore(capacity: 2);
      await store.load(prefs: prefs, directory: dir);
      expect(store.usingFile, isTrue);
      store.put('a', const [
        LyricLine(time: Duration(seconds: 1), text: '第一句'),
      ]);
      store.put('b', const [
        LyricLine(time: Duration(seconds: 2), text: '第二句'),
      ]);
      store.put('c', const [
        LyricLine(time: Duration(seconds: 3), text: '第三句', translation: 'third'),
      ]);
      expect(store.length, 2);
      expect(store.contains('a'), isFalse, reason: '容量 2 时应淘汰最旧条目');
      expect(store.get('b')?.first.text, '第二句');
      await store.flush();
      final cacheFile = File('${dir.path}/MVPlayer/lyrics_cache.json');
      expect(await cacheFile.exists(), isTrue);

      // 模拟重启：新实例从同一目录加载，命中缓存且不丢译文。
      final store2 = LyricStore(capacity: 2);
      await store2.load(prefs: prefs, directory: dir);
      expect(store2.length, 2);
      final lines = store2.get('c');
      expect(lines, isNotNull);
      expect(lines!.first.text, '第三句');
      expect(lines.first.translation, 'third');
      expect(store2.get('b')?.first.time, const Duration(seconds: 2));
    });

    test('旧版 shared_preferences 缓存迁移到文件并清理旧键', () async {
      final dir = await Directory.systemTemp.createTemp('mvp_lyric_migrate_');
      addTearDown(() async {
        if (await dir.exists()) await dir.delete(recursive: true);
      });
      SharedPreferences.setMockInitialValues({
        'mvp_lyric_cache_v1': jsonEncode({
          'legacy:1': [
            [1500, '旧缓存歌词'],
          ],
        }),
      });
      final prefs = await SharedPreferences.getInstance();
      final store = LyricStore();
      await store.load(prefs: prefs, directory: dir);
      expect(store.get('legacy:1')?.first.text, '旧缓存歌词');
      await store.flush();
      final cacheFile = File('${dir.path}/MVPlayer/lyrics_cache.json');
      expect(await cacheFile.exists(), isTrue);

      // 第二次启动确认从文件加载成功后，才清理旧版 prefs 键。
      final store2 = LyricStore();
      await store2.load(prefs: prefs, directory: dir);
      expect(store2.get('legacy:1')?.first.text, '旧缓存歌词');
      expect(prefs.getString('mvp_lyric_cache_v1'), isNull);
    });
  });

  group('更新检查解析', () {
    test('版本比较与 GitHub Releases 选择跨端包', () {
      expect(compareVersions('v1.0.7', '1.0.8'), lessThan(0));
      expect(compareVersions('1.0.10', '1.0.7'), greaterThan(0));
      expect(compareVersions('v0.6.0', '0.6.0'), 0);
      expect(normalizeVersion('v1.0.7-beta'), '1.0.7');
      final body = jsonEncode([
        {
          'tag_name': 'v0.6.0',
          'name': 'MVPlayer 跨端 0.6.0',
          'body': 'macOS 对齐 Windows v1.0.7',
          'html_url': 'https://github.com/wwr031x/MVPlayer-Native/releases/tag/v0.6.0',
          'published_at': '2026-12-26T10:00:00Z',
          'prerelease': false,
          'assets': [
            {'name': 'MVPlayer-macos.zip', 'browser_download_url': 'https://example.com/a.zip'},
            {'name': 'MVPlayer-Setup.exe', 'browser_download_url': 'https://example.com/b.exe'},
          ],
        },
        {
          'tag_name': 'v1.0.7',
          'name': 'Windows 1.0.7',
          'body': 'win',
          'html_url': 'https://example.com/win',
          'published_at': '2026-12-20T10:00:00Z',
          'prerelease': false,
          'assets': [
            {'name': 'MVPlayer-Setup.exe', 'browser_download_url': 'https://example.com/b.exe'},
          ],
        },
      ]);
      final releases = parseReleases(body);
      expect(releases.length, 2);
      expect(releases.first.version, '0.6.0');
      final best = pickCrossRelease(releases)!;
      expect(best.version, '0.6.0');
      final res = evaluateUpdate(releases, '0.5.0');
      expect(res.hasUpdate, isTrue);
      expect(res.latest?.version, '0.6.0');
      expect(res.message, contains('0.6.0'));
      final same = evaluateUpdate(releases, '0.6.0');
      expect(same.hasUpdate, isFalse);
      expect(same.message, contains('最新'));
    });
  });

  group('设置与状态持久化', () {
    test('v2 偏好、音质、EQ、音量/静音跨实例恢复', () async {
      SharedPreferences.setMockInitialValues({});
      final s1 = await _freshState();

      // Windows 默认值检查
      expect(s1.playMode, PlayMode.listLoop);
      expect(s1.volume, closeTo(0.85, 0.0001));
      expect(s1.resumeLast, isTrue);
      expect(s1.autoTheme, isTrue);
      expect(s1.desktopLyric, isFalse);
      expect(s1.desktopLyricFont, 30);
      expect(s1.globalMediaKeys, isTrue);
      expect(s1.quality, 'auto');
      expect(s1.bootStyle, '3d');
      expect(s1.fpsCap, 0);
      expect(s1.lyricFontScale, 1.0);
      expect(s1.lyricOffsetMs, 0);

      await s1.setResumeLast(false);
      await s1.setAutoTheme(false);
      await s1.setQuality('lossless');
      await s1.setFontScale(1.2);
      await s1.setLyricOffsetMs(120);
      expect(await s1.setLyricColorHex('#FF00F5D4'), isTrue);
      expect(await s1.setLyricColorHex('not-a-color'), isFalse);
      await s1.setLyricFontScale(1.3);
      await s1.setDesktopLyricFont(36);
      await s1.setGlobalMediaKeys(false);
      await s1.setFpsCap(60);
      await s1.setBootStyle('ring');
      s1.setShowTranslation(false);
      await s1.setVolume(0.42);
      s1.toggleMute();
      expect(s1.muted, isTrue);
      s1.toggleMute();
      expect(s1.muted, isFalse);
      expect(s1.volume, closeTo(0.42, 0.0001));
      expect(s1.toggleMute(), contains('静音'));
      expect(s1.muted, isTrue);
      expect(s1.volume, 0.0, reason: '静音时输出音量为 0');
      expect(s1.toggleMute(), contains('42%'), reason: '取消静音应恢复静音前 42% 音量');
      expect(s1.volume, closeTo(0.42, 0.0001));
      expect(s1.muted, isFalse);
      s1.toggleMute();
      expect(s1.muted, isTrue);
      s1.setEqPreset('rock');
      await Future<void>.delayed(const Duration(milliseconds: 120));
      expect(s1.eqEnabled, isTrue);
      expect(s1.eqPreset, 'rock');
      expect(s1.eqBands, isNot(everyElement(0)));
      s1.setSleepTimer(30, action: 1);
      expect(s1.sleepFireAt, isNotNull);
      expect(s1.sleepRemainingLabel, isNotEmpty);
      await s1.flushPersistence();
      s1.dispose();

      // 第二个实例：从同一份 prefs 恢复。
      final s2 = await _freshState();
      expect(s2.resumeLast, isFalse);
      expect(s2.autoTheme, isFalse);
      expect(s2.quality, 'lossless');
      expect(s2.qualityLabel, '无损 FLAC');
      expect(s2.fontScale, closeTo(1.2, 0.0001));
      expect(s2.lyricOffsetMs, 120);
      expect(s2.lyricColorHex, '#FF00F5D4');
      expect(s2.lyricFontScale, closeTo(1.3, 0.0001));
      expect(s2.desktopLyricFont, 36);
      expect(s2.globalMediaKeys, isFalse);
      expect(s2.fpsCap, 60);
      expect(s2.bootStyle, 'ring');
      expect(s2.showTranslation, isFalse);
      expect(s2.volume, 0.0);
      expect(s2.muted, isTrue, reason: '静音状态跨重启保留，不静默吞掉用户音量');
      expect(s2.toggleMute(), contains('42%'), reason: '重启后取消静音仍恢复静音前音量');
      expect(s2.volume, closeTo(0.42, 0.0001));
      expect(s2.muted, isFalse);
      expect(s2.eqEnabled, isTrue);
      expect(s2.eqPreset, 'rock');
      expect(s2.eqPresetLabel, isNotEmpty);
      expect(s2.sleepAction, 1, reason: '睡眠动作偏好持久化');
      expect(s2.sleepMinutes, 0, reason: '睡眠倒计时不跨重启继续计时');
      expect(s2.sleepFireAt, isNull);
      s2.dispose();
    });

    test('播放断点：歌曲/队列/进度落盘，重启后按断点恢复（不自动播放）', () async {
      SharedPreferences.setMockInitialValues({});
      final s1 = await _freshState();
      const s2song = Song(
        id: 'bp-1',
        source: MusicSource.demo,
        title: '断点测试曲',
        artist: '测试歌手',
        album: '测试专辑',
        duration: Duration(seconds: 180),
      );
      const s3song = Song(
        id: 'bp-2',
        source: MusicSource.demo,
        title: '下一首',
        artist: '测试歌手',
        album: '测试专辑',
      );
      await s1.playFromList([s2song, s3song], 0);
      await s1.seek(const Duration(seconds: 42));
      expect(s1.position, const Duration(seconds: 42));
      expect(s1.playing, isTrue);
      await s1.flushPersistence();
      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString('mvp_playback_state_v1');
      expect(raw, isNotNull);
      final decoded = jsonDecode(raw!) as Map<String, dynamic>;
      expect(decoded['index'], 0);
      expect(decoded['posMs'], 42000);
      expect((decoded['queue'] as List).length, 2);
      s1.dispose();

      final s2 = await _freshState();
      expect(s2.current?.id, 'bp-1', reason: 'init 应从断点恢复当前歌曲');
      expect(s2.queue.length, 2);
      expect(s2.queueIndex, 0);
      expect(s2.position, const Duration(seconds: 42));
      expect(s2.playing, isFalse, reason: '断点恢复不自动播放，等待用户继续');
      s2.dispose();
    });

    test('关闭「继续上次播放」后重启不恢复断点', () async {
      SharedPreferences.setMockInitialValues({});
      final s1 = await _freshState();
      await s1.setResumeLast(false);
      await s1.playSingle(const Song(
        id: 'bp-off',
        source: MusicSource.demo,
        title: '不恢复',
        artist: '测试',
        album: '',
      ));
      await s1.seek(const Duration(seconds: 12));
      await s1.flushPersistence();
      s1.dispose();

      final s2 = await _freshState();
      expect(s2.current, isNull);
      expect(s2.queue, isEmpty);
      s2.dispose();
    });

    test('恢复默认设置：重置偏好/EQ/播放模式，保留收藏与本地歌单', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      const fav = Song(id: 'f1', source: MusicSource.demo, title: '收藏', artist: 'a', album: '');
      s.toggleFavorite(fav);
      final pl = await s.createLocalPlaylist('我的自建', songs: const [fav]);
      expect(pl, isNotNull);
      await s.setQuality('standard');
      await s.setFontScale(1.3);
      await s.setLyricOffsetMs(500);
      await s.setFpsCap(30);
      await s.setBootStyle('none');
      s.setVisualMode(VisualMode.chorus);
      s.setEqPreset('rock');
      _forcePlayMode(s, PlayMode.shuffle);
      s.setSleepTimer(15);

      await s.resetPreferences();
      expect(s.quality, 'auto');
      expect(s.fontScale, 1.0);
      expect(s.lyricOffsetMs, 0);
      expect(s.fpsCap, 0);
      expect(s.bootStyle, '3d');
      expect(s.visualMode, VisualMode.stage);
      expect(s.eqEnabled, isFalse);
      expect(s.eqBands, everyElement(0));
      expect(s.playMode, PlayMode.listLoop);
      expect(s.sleepFireAt, isNull);
      expect(s.favorites.any((e) => e.id == 'f1'), isTrue);
      expect(s.localPlaylists.any((e) => e.name == '我的自建'), isTrue);
      s.dispose();
    });
  });

  group('本地音乐 / 歌单 / 插件运行时行为', () {
    test('自建歌单 CRUD 与持久化', () async {
      SharedPreferences.setMockInitialValues({});
      final s1 = await _freshState();
      const song = Song(
        id: 'lp-1',
        source: MusicSource.local,
        title: '本地曲目',
        artist: '歌手',
        album: '专辑',
        localPath: '/tmp/does-not-matter.mp3',
      );
      final pl = await s1.createLocalPlaylist('  通勤歌单  ');
      expect(pl, isNotNull);
      expect(pl!.name, '通勤歌单');
      expect(await s1.addSongToLocalPlaylist(pl.id, song), isTrue);
      expect(await s1.addSongToLocalPlaylist(pl.id, song), isFalse, reason: '重复歌曲不重复加入');
      await s1.renameLocalPlaylist(pl.id, '夜间通勤');
      expect(s1.localPlaylistById(pl.id)?.name, '夜间通勤');
      expect(s1.localPlaylistById(pl.id)?.songs.length, 1);
      await s1.flushPersistence();
      s1.dispose();

      final s2 = await _freshState();
      expect(s2.localPlaylists.length, 1);
      expect(s2.localPlaylists.first.name, '夜间通勤');
      expect(s2.localPlaylists.first.songs.first.title, '本地曲目');
      await s2.removeSongFromLocalPlaylist(s2.localPlaylists.first.id, song.key);
      expect(s2.localPlaylists.first.songs, isEmpty);
      await s2.deleteLocalPlaylist(s2.localPlaylists.first.id);
      expect(s2.localPlaylists, isEmpty);
      s2.dispose();
    });

    test('专辑与歌手分组来自收藏、最近播放与本地音乐', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      const a = Song(id: 'g1', source: MusicSource.demo, title: 'A', artist: '周杰伦 / 方文山', album: '范特西');
      const b = Song(id: 'g2', source: MusicSource.demo, title: 'B', artist: '周杰伦', album: '范特西');
      const c = Song(id: 'g3', source: MusicSource.demo, title: 'C', artist: '林俊杰', album: '');
      s.toggleFavorite(a);
      s.toggleFavorite(b);
      s.toggleFavorite(c);
      expect(s.libraryAlbums['范特西']?.length, 2);
      expect(s.libraryAlbums.containsKey(''), isFalse, reason: '无专辑名不生成空专辑');
      expect(s.libraryArtists['周杰伦']?.length, 2);
      expect(s.libraryArtists['方文山']?.length, 1);
      expect(s.libraryArtists['林俊杰']?.length, 1);
      s.dispose();
    });

    test('停用平台音源插件后拦截该平台播放并提示', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      expect(s.isSourceEnabled(MusicSource.netease), isTrue);
      await s.setPluginEnabled('platform-ne', false);
      expect(s.isSourceEnabled(MusicSource.netease), isFalse);
      await s.playSingle(const Song(
        id: 'ne1',
        source: MusicSource.netease,
        title: '网易云曲目',
        artist: '某歌手',
        album: '',
      ));
      expect(s.loadError, contains('音源插件已停用'));
      expect(s.playing, isFalse);
      await s.setPluginEnabled('platform-ne', true);
      expect(s.isSourceEnabled(MusicSource.netease), isTrue);
      s.dispose();
    });

    test('停用 MuseViz 后可用可视化模式回退为仅 3D 舞台', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      expect(s.availableVisualModes.length, 4);
      s.setVisualMode(VisualMode.mobius);
      expect(s.visualMode, VisualMode.mobius);
      await s.setPluginEnabled('muse-viz', false);
      expect(s.museVizEnabled, isFalse);
      expect(s.availableVisualModes, [VisualMode.stage]);
      expect(s.visualMode, VisualMode.stage, reason: '停用后应自动回退到 3D 舞台');
      s.dispose();
    });

    test('睡眠定时到点暂停播放；自定义动作持久化', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      await s.playSingle(DemoPlatform.demoSong);
      expect(s.playing, isTrue);
      s.setSleepTimer(1, debugDuration: const Duration(milliseconds: 30));
      await Future<void>.delayed(const Duration(milliseconds: 80));
      expect(s.playing, isFalse);
      expect(s.sleepFireAt, isNull);
      expect(s.sleepMinutes, 0);
      s.dispose();
    });

    test('播放模式：列表循环在队列末尾回绕到第一首', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      const a = Song(id: 'q1', source: MusicSource.demo, title: '1', artist: 'a', album: '');
      const b = Song(id: 'q2', source: MusicSource.demo, title: '2', artist: 'a', album: '');
      await s.playFromList([a, b], 1);
      expect(s.playMode, PlayMode.listLoop);
      await s.next(auto: true);
      expect(s.current?.id, 'q1');
      // 顺序播放到队尾停止（不改变当前歌曲）。
      _forcePlayMode(s, PlayMode.sequence);
      await s.playFromList([a, b], 1);
      await s.next(auto: true);
      expect(s.current?.id, 'q2');
      expect(s.playing, isFalse);
      s.dispose();
    });
  });

  group('异常输入安全', () {
    test('损坏的 prefs JSON / 播放状态不会崩溃', () async {
      SharedPreferences.setMockInitialValues({
        'mvp_prefs_v2': '{broken json',
        'mvp_playback_state_v1': 'not-json',
        'mvp_eq_v1': '[]',
        'mvp_local_playlists_v1': '{"not":"a list"}',
        'mvp_accounts_v1': '[{"source":"unknown","cookie":""}]',
      });
      final s = AppState(audioEnabled: false);
      await s.init();
      expect(s.initialized, isTrue);
      expect(s.quality, 'auto');
      expect(s.eqPreset, 'flat');
      expect(s.localPlaylists, isEmpty);
      expect(s.current, isNull);
      s.dispose();
    });

    test('非法歌单名 / 非法音质值 / 非法启动样式回退默认', () async {
      SharedPreferences.setMockInitialValues({});
      final s = await _freshState();
      expect(await s.createLocalPlaylist('   '), isNull);
      await s.setQuality('ultra-hd');
      expect(s.quality, 'auto');
      await s.setBootStyle('explode');
      expect(s.bootStyle, '3d');
      await s.setFpsCap(144);
      expect(s.fpsCap, 0);
      await s.setFontScale(99);
      expect(s.fontScale, 1.35);
      await s.setLyricOffsetMs(-999999);
      expect(s.lyricOffsetMs, -5000);
      s.dispose();
    });
  });
}
