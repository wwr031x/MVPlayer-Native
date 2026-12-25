import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/lrc.dart';
import 'package:mvplayer/core/models.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:mvplayer/main.dart';
import 'package:mvplayer/screens/now_playing_page.dart';
import 'package:mvplayer/screens/queue_sheet.dart';
import 'package:mvplayer/theme.dart';
import 'package:shared_preferences/shared_preferences.dart';

Future<AppState> _makeState() async {
  SharedPreferences.setMockInitialValues({});
  final state = AppState(audioEnabled: false);
  await state.init();
  return state;
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('核心逻辑', () {
    test('LRC 解析：多时间戳、排序与译文合并', () {
      const lrc = '[ti:测试]\n[00:01.00][00:03.50]第一句\n[00:06.20]第二句\n[00:10.00]第三句';
      const trans = '[00:01.05]Line one\n[00:06.20]Line two\n[00:10.00]Line three';
      final lines = LrcParser.parse(lrc, translationRaw: trans);
      expect(lines.length, 4);
      expect(lines[0].time, const Duration(milliseconds: 1000));
      expect(lines[0].text, '第一句');
      expect(lines[0].translation, 'Line one');
      expect(lines[1].time, const Duration(milliseconds: 3500));
      expect(lines[2].text, '第二句');
      expect(lines[2].translation, 'Line two');
      expect(lines[3].translation, 'Line three');
    });

    test('LRC 解析：空文本与纯元信息返回空', () {
      expect(LrcParser.parse(null), isEmpty);
      expect(LrcParser.parse('[ti:xxx]\n[ar:yyy]'), isEmpty);
      expect(LrcParser.parse('[00:01.00]   '), isEmpty);
    });

    test('Song 跨源软去重键：忽略大小写、括号后缀与空格', () {
      const a = Song(
        id: '1',
        source: MusicSource.netease,
        title: '起风了 (Live)',
        artist: '买辣椒也用券 / 某歌手',
        album: '',
      );
      const b = Song(
        id: '2',
        source: MusicSource.qq,
        title: '起风了',
        artist: '买辣椒也用券',
        album: '',
      );
      expect(a.softKey, b.softKey);
    });

    test('Song JSON 序列化往返', () {
      const song = Song(
        id: '123',
        source: MusicSource.netease,
        title: '测试歌曲',
        artist: '测试歌手',
        album: '测试专辑',
        coverUrl: 'https://example.com/a.jpg',
        duration: Duration(seconds: 123),
        vip: true,
        alsoOn: [MusicSource.qq, MusicSource.kugou],
      );
      final back = Song.fromJson(song.toJson());
      expect(back.key, song.key);
      expect(back.title, song.title);
      expect(back.artist, song.artist);
      expect(back.duration, song.duration);
      expect(back.vip, isTrue);
      expect(back.alsoOn, [MusicSource.qq, MusicSource.kugou]);
    });

    test('播放模式循环：顺序 → 单曲 → 随机 → 无限 → 顺序', () {
      expect(PlayMode.sequence.nextMode, PlayMode.repeatOne);
      expect(PlayMode.repeatOne.nextMode, PlayMode.shuffle);
      expect(PlayMode.shuffle.nextMode, PlayMode.infinite);
      expect(PlayMode.infinite.nextMode, PlayMode.sequence);
      expect(PlayMode.values.map((e) => e.label).toList(), ['顺序播放', '单曲循环', '随机播放', '无限播放']);
    });

    test('演示音轨：设置为当前歌曲、写入最近播放、加载内置歌词', () async {
      final state = await _makeState();
      await state.playSingle(DemoPlatform.demoSong);
      expect(state.current?.key, DemoPlatform.demoSong.key);
      expect(state.playing, isTrue);
      expect(state.queue.length, 1);
      expect(state.recent.first.key, DemoPlatform.demoSong.key);
      await Future<void>.delayed(Duration.zero);
      expect(state.lyrics.length, demoLyrics().length);
      expect(state.lyricsLoading, isFalse);
      state.dispose();
    });

    test('队列操作：加入、下一首、拖拽排序、移除与清空', () async {
      final state = await _makeState();
      const s1 = DemoPlatform.demoSong;
      const s2 = Song(
        id: '2',
        source: MusicSource.netease,
        title: '第二首',
        artist: '歌手B',
        album: '',
      );
      const s3 = Song(
        id: '3',
        source: MusicSource.netease,
        title: '第三首',
        artist: '歌手C',
        album: '',
      );
      await state.playSingle(s1);
      await state.addToQueue(s2);
      state.playNext(s3);
      expect(state.queue.map((e) => e.id).toList(), ['neon-loop-demo', '3', '2']);
      expect(state.queueIndex, 0);

      state.reorderQueue(2, 0);
      expect(state.queue.map((e) => e.id).toList(), ['2', 'neon-loop-demo', '3']);
      expect(state.queueIndex, 1);

      state.removeFromQueue(0);
      expect(state.queue.map((e) => e.id).toList(), ['neon-loop-demo', '3']);
      expect(state.queueIndex, 0);

      // 当前歌曲不可移除。
      state.removeFromQueue(0);
      expect(state.queue.length, 2);

      state.clearQueue();
      expect(state.queue.length, 1);
      expect(state.queue.first.id, 'neon-loop-demo');
      state.dispose();
    });

    test('收藏切换与取消', () async {
      final state = await _makeState();
      const song = Song(
        id: '9',
        source: MusicSource.qq,
        title: '收藏测试',
        artist: '歌手',
        album: '',
      );
      expect(state.isFavorite(song), isFalse);
      state.toggleFavorite(song);
      expect(state.isFavorite(song), isTrue);
      state.toggleFavorite(song);
      expect(state.isFavorite(song), isFalse);
      state.dispose();
    });
  });

  group('界面与布局', () {
    testWidgets('手机竖屏 390x844：首页、四个标签页与全屏播放页无溢出', (tester) async {
      tester.view.physicalSize = const Size(390 * 2, 844 * 2);
      tester.view.devicePixelRatio = 2.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await _makeState();
      addTearDown(state.dispose);
      await tester.pumpWidget(MvPlayerApp(state: state));
      await tester.pump();

      expect(find.text('MVPlayer'), findsOneWidget);
      expect(find.text('把音乐可视化\n装进口袋'), findsOneWidget);
      expect(find.text('播放演示音轨'), findsOneWidget);

      // 切到搜索页
      await tester.tap(find.text('搜索').last);
      await tester.pump(const Duration(milliseconds: 250));
      expect(find.text('试试这些'), findsOneWidget);

      // 切到我的音乐
      await tester.tap(find.text('我的音乐').last);
      await tester.pump(const Duration(milliseconds: 250));
      expect(find.text('我的音乐'), findsWidgets);
      expect(find.text('还没有收藏歌曲'), findsOneWidget);

      // 切到设置
      await tester.tap(find.text('设置').last);
      await tester.pump(const Duration(milliseconds: 250));
      expect(find.text('播放与可视化'), findsOneWidget);

      // 回发现页并播放演示音轨，进入全屏播放页
      await tester.tap(find.text('发现').last);
      await tester.pump(const Duration(milliseconds: 250));
      await tester.tap(find.text('播放演示音轨'));
      await tester.pump(const Duration(milliseconds: 400));
      await tester.pump(const Duration(milliseconds: 600));

      expect(find.text('正在播放'), findsOneWidget);
      expect(find.text(DemoPlatform.demoSong.title), findsWidgets);
      expect(tester.takeException(), isNull);

      // 切换三种可视化模式
      for (final mode in VisualMode.values) {
        state.setVisualMode(mode);
        await tester.pump(const Duration(milliseconds: 120));
        expect(tester.takeException(), isNull);
      }

      // 打开队列弹层
      await tester.tap(find.byTooltip('播放队列'));
      await tester.pump(const Duration(milliseconds: 350));
      expect(find.text('播放队列'), findsOneWidget);
      expect(find.byType(QueueSheet), findsOneWidget);

      // 关闭播放页
      Navigator.of(tester.element(find.byType(NowPlayingPage))).pop();
      await tester.pump(const Duration(milliseconds: 400));
      expect(tester.takeException(), isNull);
    });

    testWidgets('桌面宽屏 1366x900：侧边导航 + 双栏播放页', (tester) async {
      tester.view.physicalSize = const Size(1366, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await _makeState();
      addTearDown(state.dispose);
      await state.playSingle(DemoPlatform.demoSong);
      await tester.pumpWidget(
        AppScope(
          state: state,
          child: MaterialApp(
            debugShowCheckedModeBanner: false,
            theme: buildAppTheme(),
            home: const NowPlayingPage(),
          ),
        ),
      );
      await tester.pump(const Duration(milliseconds: 300));
      expect(find.text('正在播放'), findsOneWidget);
      expect(find.text('歌词'), findsOneWidget);
      for (final mode in VisualMode.values) {
        state.setVisualMode(mode);
        await tester.pump(const Duration(milliseconds: 120));
        expect(tester.takeException(), isNull);
      }
      expect(tester.takeException(), isNull);
    });

    testWidgets('横屏手机 844x390：紧凑双栏不溢出', (tester) async {
      tester.view.physicalSize = const Size(844 * 2, 390 * 2);
      tester.view.devicePixelRatio = 2.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await _makeState();
      addTearDown(state.dispose);
      await state.playSingle(DemoPlatform.demoSong);
      await tester.pumpWidget(
        AppScope(
          state: state,
          child: MaterialApp(
            debugShowCheckedModeBanner: false,
            theme: buildAppTheme(),
            home: const NowPlayingPage(),
          ),
        ),
      );
      await tester.pump(const Duration(milliseconds: 300));
      expect(find.text('正在播放'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  });
}