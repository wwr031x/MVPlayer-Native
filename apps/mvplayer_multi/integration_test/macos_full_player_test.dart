// macOS 真机集成测试：在 macOS 桌面环境中启动应用引擎，验证真实声音输出、
// 10 段均衡器接入、状态持久化、原生平台通道与连续播放稳定性。
//
// 运行：
//   flutter test integration_test/macos_full_player_test.dart -d macos
//   长稳（30 分钟）：
//   flutter test integration_test/macos_full_player_test.dart -d macos \
//     --dart-define=MVP_SOAK_SECONDS=1800
import 'dart:async';
import 'dart:io';

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:just_audio/just_audio.dart';
import 'package:mvplayer/core/app_log.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/platform_services.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:mvplayer/core/rail_deck.dart';
import 'package:mvplayer/screens/now_playing_page.dart';
import 'package:mvplayer/theme.dart';
import 'package:mvplayer/widgets/stage_rails.dart';
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

Future<void> _waitFor(
  bool Function() condition, {
  Duration timeout = const Duration(seconds: 25),
  required String label,
}) async {
  final sw = Stopwatch()..start();
  while (!condition()) {
    if (sw.elapsed > timeout) {
      fail('等待超时(${timeout.inSeconds}s)：$label');
    }
    await Future<void>.delayed(const Duration(milliseconds: 100));
  }
}

Future<AppState> _newState({bool audio = true}) async {
  final s = AppState(audioEnabled: audio);
  await s.init();
  await s.completeOnboarding();
  return s;
}

Future<void> _waitNativeFullscreen(
  MethodChannel platform,
  bool expected, {
  required String label,
  Duration timeout = const Duration(seconds: 6),
}) async {
  final sw = Stopwatch()..start();
  while (true) {
    final cur = await platform.invokeMethod<bool>('getFullscreen');
    if (cur == expected) return;
    if (sw.elapsed > timeout) {
      fail('原生全屏状态未在 ${timeout.inSeconds}s 内变为 $expected（当前 $cur）：$label');
    }
    await Future<void>.delayed(const Duration(milliseconds: 120));
  }
}

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  test('macOS 平台通道：系统信息 / 窗口全屏 / 输出设备 / 桌面歌词 / 媒体键 / 内存', () async {
    // ignore: avoid_print
    print('MACOS_EVIDENCE test_start platform_channels');
    final ps = PlatformServices.instance;
    expect(ps.isSupported, isTrue, reason: '集成测试必须运行在 macOS 桌面端');
    expect(ps.supportsDesktopLyric, isTrue);
    await AppLog.init();

    final info = await ps.systemInfo();
    // ignore: avoid_print
    print('MACOS_EVIDENCE system_info os="${info.osVersion}" model="${info.model}" '
        'arch="${info.arch}" mem=${info.memoryMb.toStringAsFixed(1)}MB');
    expect(info.osVersion, isNotEmpty);
    expect(info.osVersion.toLowerCase(), contains('macos'));
    expect(info.arch, isNotEmpty);
    expect(info.memoryMb, greaterThan(0));

    final mem = await ps.memoryMb();
    expect(mem, greaterThan(0));

    await ps.setWindowTitle('MVPlayer Native · 集成测试');
    await ps.setMinSize(960, 640);

    const platform = MethodChannel('com.mvplayer/platform');
    // runner 会复用窗口，上一次运行可能残留全屏状态：先归位再验证，避免误判。
    if (await platform.invokeMethod<bool>('getFullscreen') == true) {
      await ps.setFullscreen(false);
      await _waitNativeFullscreen(platform, false, label: '归一化退出全屏');
    }
    expect(await platform.invokeMethod<bool>('getFullscreen'), isFalse);
    expect(await ps.setFullscreen(true), isTrue);
    // macOS 全屏切换带系统动画，固定 350ms 在慢 runner 上会读到旧状态，改为轮询原生值。
    await _waitNativeFullscreen(platform, true, label: '进入全屏后原生状态同步');
    expect(await ps.toggleFullscreen(), isFalse);
    await _waitNativeFullscreen(platform, false, label: '退出全屏后原生状态同步');

    final devices = await ps.audioDevices();
    // ignore: avoid_print
    print('MACOS_EVIDENCE audio_devices count=${devices.length} '
        '${devices.map((d) => '${d.name}${d.isDefault ? '(default)' : ''}').join(' | ')}');
    for (final d in devices) {
      expect(d.id, isNotEmpty);
      expect(d.name, isNotEmpty);
    }
    final def = devices.where((d) => d.isDefault).toList();
    if (def.isNotEmpty) {
      expect(await ps.setAudioDevice(def.first.id), isTrue);
    }

    await ps.setDesktopLyric(const DesktopLyricState(
      visible: true,
      text: '桌面歌词集成测试 · 第一句',
      translation: 'Desktop lyric smoke line',
      fontPx: 30,
    ));
    await Future<void>.delayed(const Duration(milliseconds: 400));
    await ps.setDesktopLyric(const DesktopLyricState(visible: false));
    await Future<void>.delayed(const Duration(milliseconds: 150));

    await ps.setMediaKeysEnabled(false);
    await ps.setMediaKeysEnabled(true);

    final tmp = await getTemporaryDirectory();
    final dir = Directory('${tmp.path}/mvp_open_dir_test');
    if (!await dir.exists()) await dir.create(recursive: true);
    expect(await ps.openPath(dir.path), isTrue);
    expect(await ps.openUrl('https://github.com/wwr031x/MVPlayer-Native'), isTrue);

    // 事件通道：全屏切换应触发 fullscreen 事件。
    final gotEvent = Completer<bool>();
    final sub = ps.events.listen((e) {
      if (e.type == 'fullscreen' && !gotEvent.isCompleted) {
        gotEvent.complete(e.data == true);
      }
    });
    ps.attach();
    // 等待原生 EventChannel 的 onListen 建立后再触发事件。
    await Future<void>.delayed(const Duration(milliseconds: 250));
    await ps.setFullscreen(true);
    final value = await gotEvent.future.timeout(const Duration(seconds: 4));
    expect(value, isTrue);
    // ignore: avoid_print
    print('MACOS_EVIDENCE event_channel fullscreen=true received');
    await ps.setFullscreen(false);
    await _waitNativeFullscreen(platform, false, label: '事件通道验证后退出全屏');
    await sub.cancel();
    await Future<void>.delayed(const Duration(milliseconds: 300));
  });

  test('真实音频引擎：播放演示音轨输出声音并推进进度，10 段 EQ 真实接入', () async {
    // ignore: avoid_print
    print('MACOS_EVIDENCE test_start real_audio');
    final s = await _newState();
    try {
      await s.playSingle(DemoPlatform.demoSong);
      await _waitFor(
        () => s.loadError == null && s.playing && s.position > const Duration(milliseconds: 900),
        label: '演示音轨开始出声并推进进度 (loadError=${s.loadError}, playing=${s.playing}, pos=${s.position})',
      );
      final p = s.player!;
      expect(p.duration, isNotNull);
      expect(p.duration!.inSeconds, inInclusiveRange(30, 34));
      final pos1 = s.position;
      await Future<void>.delayed(const Duration(milliseconds: 1600));
      final pos2 = s.position;
      final advanced = (pos2 - pos1).inMilliseconds / 1000.0;
      // ignore: avoid_print
      print('MACOS_EVIDENCE real_audio duration=${p.duration!.inMilliseconds}ms '
          'pos1=${pos1.inMilliseconds}ms pos2=${pos2.inMilliseconds}ms '
          'advanced=${advanced.toStringAsFixed(2)}s state=${p.processingState} playing=${p.playing}');
      expect(advanced, greaterThanOrEqualTo(1.0), reason: '真实播放进度必须由音频引擎推进');
      expect(advanced, lessThanOrEqualTo(2.6), reason: '进度不能异常漂移');
      expect(p.processingState, ProcessingState.ready);
      expect(s.loadError, isNull);

      // 10 段 EQ 真实应用到音频输出（MTAudioProcessingTap）。
      s.setEqPreset('rock');
      await Future<void>.delayed(const Duration(milliseconds: 260));
      // ignore: avoid_print
      print('MACOS_EVIDENCE eq supported=${s.eqNativeSupported} status="${s.eqStatus}"');
      expect(s.eqEnabled, isTrue);
      expect(s.eqNativeSupported, isTrue, reason: 'macOS 必须由 MTAudioProcessingTap 真实接入 EQ');
      expect(s.eqStatus, contains('MTAudioProcessingTap'));
      final posA = s.position;
      await Future<void>.delayed(const Duration(milliseconds: 1200));
      expect(s.position - posA, greaterThan(const Duration(milliseconds: 700)),
          reason: 'EQ 开启后播放不得中断');
      s.setEqEnabled(false);
      await Future<void>.delayed(const Duration(milliseconds: 180));
      expect(s.eqStatus, '均衡器已关闭');

      // 拖动进度（seek）真实生效。
      await s.seek(const Duration(seconds: 12));
      await _waitFor(
        () => s.position >= const Duration(seconds: 12) && s.playing,
        label: 'seek 12s 后继续播放',
      );
      final seekPos = s.position;
      await Future<void>.delayed(const Duration(milliseconds: 900));
      expect(s.position, greaterThan(seekPos + const Duration(milliseconds: 400)));

      // 暂停后进度停止。
      await s.togglePlay();
      await Future<void>.delayed(const Duration(milliseconds: 350));
      final pausedPos = s.position;
      await Future<void>.delayed(const Duration(milliseconds: 900));
      expect(s.playing, isFalse);
      expect((s.position - pausedPos).abs(), lessThan(const Duration(milliseconds: 250)));
      // ignore: avoid_print
      print('MACOS_EVIDENCE seek_pause seekPos=${seekPos.inMilliseconds}ms pausedPos=${pausedPos.inMilliseconds}ms');
    } finally {
      if (s.playing) await s.togglePlay();
      s.dispose();
    }
  });

  test('状态持久化：设置 / EQ / 播放断点在“重启”后恢复并继续真实播放', () async {
    // ignore: avoid_print
    print('MACOS_EVIDENCE test_start restore');
    SharedPreferences.setMockInitialValues({});
    final s1 = await _newState();
    await s1.setQuality('lossless');
    await s1.setFontScale(1.2);
    await s1.setLyricOffsetMs(120);
    await s1.setFpsCap(60);
    await s1.setBootStyle('ring');
    await s1.setDesktopLyricFont(36);
    await s1.setVolume(0.42);
    s1.setEqPreset('jazz');
    await s1.playSingle(DemoPlatform.demoSong);
    await _waitFor(() => s1.playing && s1.position > const Duration(milliseconds: 600),
        label: '首次播放开始');
    await s1.seek(const Duration(seconds: 7));
    await Future<void>.delayed(const Duration(milliseconds: 600));
    await s1.flushPersistence();
    if (s1.playing) await s1.togglePlay();
    s1.dispose();

    final s2 = await _newState();
    try {
      expect(s2.quality, 'lossless');
      expect(s2.fontScale, closeTo(1.2, 0.001));
      expect(s2.lyricOffsetMs, 120);
      expect(s2.fpsCap, 60);
      expect(s2.bootStyle, 'ring');
      expect(s2.desktopLyricFont, 36);
      expect(s2.volume, closeTo(0.42, 0.001));
      expect(s2.eqPreset, 'jazz');
      expect(s2.eqEnabled, isTrue);
      expect(s2.current?.id, DemoPlatform.demoSong.id);
      await _waitFor(
        () => s2.current?.id == DemoPlatform.demoSong.id &&
            s2.position >= const Duration(milliseconds: 6500) &&
            !s2.playing,
        label: '重启后恢复断点位置且不自动播放 (pos=${s2.position})',
      );
      // ignore: avoid_print
      print('MACOS_EVIDENCE restore pos=${s2.position.inMilliseconds}ms playing=${s2.playing} '
          'quality=${s2.quality} eq=${s2.eqPreset}');
      // 恢复后继续播放应真实出声。
      await s2.togglePlay();
      await _waitFor(
        () => s2.playing && s2.position > const Duration(milliseconds: 7500),
        label: '断点恢复后继续播放',
      );
      final p1 = s2.position;
      await Future<void>.delayed(const Duration(milliseconds: 1200));
      expect(s2.position, greaterThan(p1 + const Duration(milliseconds: 500)));
      // ignore: avoid_print
      print('MACOS_EVIDENCE restore_resume pos=${p1.inMilliseconds}ms->${s2.position.inMilliseconds}ms');
    } finally {
      if (s2.playing) await s2.togglePlay();
      s2.dispose();
    }
  });

  test('连续播放稳定性（默认 45 秒；MVP_SOAK_SECONDS=1800 即 30 分钟长稳）', () async {
    // ignore: avoid_print
    print('MACOS_EVIDENCE test_start soak');
    const soakSeconds = int.fromEnvironment('MVP_SOAK_SECONDS', defaultValue: 45);
    final s = await _newState();
    final ps = PlatformServices.instance;
    final memStart = await ps.memoryMb();
    try {
      // 队列放入 2 首演示音轨，列表循环模式下应跨曲无缝续播。
      const demo = DemoPlatform.demoSong;
      await s.playSingle(demo);
      await _waitFor(() => s.playing && s.position > const Duration(milliseconds: 500),
          label: '长稳播放开始');
      // ignore: avoid_print
      print('MACOS_EVIDENCE soak_start soakSeconds=$soakSeconds');
      final sw = Stopwatch()..start();
      var lastPos = s.position;
      var maxStallMs = 0;
      var stallStart = DateTime.now();
      var totalAdvanceMs = 0;
      var wraps = 0;
      var ticks = 0;
      while (sw.elapsed.inSeconds < soakSeconds) {
        await Future<void>.delayed(const Duration(milliseconds: 500));
        if (s.loadError != null) {
          fail('长稳期间出现播放错误：${s.loadError}');
        }
        if (s.current?.id != demo.id) {
          fail('长稳期间当前歌曲异常变化：${s.current?.id}');
        }
        final pos = s.position;
        final delta = pos - lastPos;
        if (delta > Duration.zero && delta < const Duration(seconds: 4)) {
          totalAdvanceMs += delta.inMilliseconds;
          stallStart = DateTime.now();
        } else if (delta < Duration.zero) {
          // 曲目播放完毕自动循环回到开头。
          wraps++;
          totalAdvanceMs += pos.inMilliseconds;
          stallStart = DateTime.now();
        } else if (delta == Duration.zero) {
          // 正常的短暂停顿（如循环换源）允许，但超过 8 秒视为停滞。
          final stall = DateTime.now().difference(stallStart).inMilliseconds;
          if (stall > maxStallMs) maxStallMs = stall;
          if (stall > 8000) {
            // ignore: avoid_print
            print('MACOS_EVIDENCE soak_stall pos=${pos.inMilliseconds}ms playing=${s.playing} '
                'processingState=${s.player?.processingState} stall=${stall}ms '
                'elapsed=${(sw.elapsedMilliseconds / 1000).toStringAsFixed(1)}s');
            fail('长稳期间进度停滞超过 8 秒：pos=${pos.inMilliseconds}ms '
                'playing=${s.playing} state=${s.player?.processingState}');
          }
        }
        lastPos = pos;
        ticks++;
        if (ticks % 120 == 0) {
          // ignore: avoid_print
          print('MACOS_EVIDENCE soak_progress elapsed=${(sw.elapsedMilliseconds / 1000).toStringAsFixed(0)}s '
              'pos=${pos.inMilliseconds}ms media=${(totalAdvanceMs / 1000).toStringAsFixed(1)}s '
              'wraps=$wraps maxStall=${maxStallMs}ms playing=${s.playing}');
        }
      }
      final elapsedMs = sw.elapsed.inMilliseconds;
      final ratio = totalAdvanceMs / (elapsedMs - 600).clamp(1, 1 << 62);
      final memEnd = await ps.memoryMb();
      // ignore: avoid_print
      print('MACOS_EVIDENCE soak elapsed=${(elapsedMs / 1000).toStringAsFixed(1)}s '
          'media=${(totalAdvanceMs / 1000).toStringAsFixed(1)}s ratio=${ratio.toStringAsFixed(3)} '
          'maxStall=${maxStallMs}ms wraps=$wraps ticks=$ticks '
          'mem=${memStart.toStringAsFixed(1)}->${memEnd.toStringAsFixed(1)}MB '
          'playing=${s.playing} loadError=${s.loadError}');
      expect(s.playing, isTrue, reason: '长稳结束时仍在播放');
      expect(s.loadError, isNull);
      expect(ratio, greaterThanOrEqualTo(0.85), reason: '媒体进度/真实时间比不能明显偏低（无进度漂移/卡顿）');
      expect(maxStallMs, lessThan(6000), reason: '单次进度停滞不得超过 6 秒');
    } finally {
      if (s.playing) await s.togglePlay();
      s.dispose();
    }
  }, timeout: const Timeout(Duration(hours: 1)));

  testWidgets('macOS 播放页滑出栏：贴边悬停呼出歌单架 / 播放队列，双击锁定', (tester) async {
    // ignore: avoid_print
    print('MACOS_EVIDENCE test_start rails');
    SharedPreferences.setMockInitialValues({});
    final s = AppState(audioEnabled: false);
    await s.init();
    await s.completeOnboarding();
    await s.createLocalPlaylist('集成测试歌单 A');
    await s.createLocalPlaylist('集成测试歌单 B');
    await s.playSingle(DemoPlatform.demoSong);

    await tester.pumpWidget(AppScope(
      state: s,
      child: MaterialApp(
        debugShowCheckedModeBanner: false,
        theme: buildAppTheme(),
        home: const NowPlayingPage(),
      ),
    ));
    await tester.pump(const Duration(milliseconds: 400));

    final size = tester.view.physicalSize / tester.view.devicePixelRatio;
    expect(size.width, greaterThanOrEqualTo(900), reason: '滑出栏只在桌面宽窗启用');
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_window ${size.width.toStringAsFixed(0)}x'
        '${size.height.toStringAsFixed(0)}');

    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_step page_pumped');

    const shelfKey = ValueKey('rail-shelf');
    final shelfRail = find.byKey(shelfKey);
    final railsHost = find.byType(StageRails);
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_host=${railsHost.evaluate().length}');
    if (railsHost.evaluate().isNotEmpty) {
      // ignore: avoid_print
      print('MACOS_EVIDENCE rails_host_rect=${tester.getRect(railsHost.first)}');
    }

    Future<void> waitReal(int ms) async {
      final sw = Stopwatch()..start();
      while (sw.elapsedMilliseconds < ms) {
        await tester.pump(const Duration(milliseconds: 50));
      }
    }

    // live binding 下 TestGesture 的 hover 不进入应用（实测 API 层收不到），
    // 因此第一段仍先试 TestGesture，收不到时改用直接向 binding 派发 mouse 的
    // Added + Hover 事件（与应用运行时鼠标事件同一条路由）。
    final mouse = await tester.createGesture(kind: PointerDeviceKind.mouse);
    await mouse.addPointer(location: Offset(4, size.height * 0.5));
    await mouse.moveTo(Offset(5, size.height * 0.5 + 1));
    addTearDown(mouse.removePointer);
    await waitReal(1600);
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_after_gesture_hover='
        '${shelfRail.evaluate().length}');

    if (shelfRail.evaluate().isEmpty) {
      tester.binding.handlePointerEvent(PointerAddedEvent(
        position: Offset(6, size.height * 0.5),
        kind: PointerDeviceKind.mouse,
      ));
      tester.binding.handlePointerEvent(PointerHoverEvent(
        position: Offset(7, size.height * 0.5 + 1),
        kind: PointerDeviceKind.mouse,
      ));
      await waitReal(1600);
      // ignore: avoid_print
      print('MACOS_EVIDENCE rails_after_raw_hover='
          '${shelfRail.evaluate().length}');
    }

    expect(shelfRail, findsOneWidget, reason: '悬停左边缘应呼出歌单架');
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails shelf_visible=true');

    // 双击锁定：鼠标移开后仍常显，并写入设置。
    final rect = tester.getRect(shelfRail);
    await tester.tapAt(rect.center);
    await tester.pump(const Duration(milliseconds: 60));
    await tester.tapAt(rect.center);
    await tester.pump(const Duration(milliseconds: 400));
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_step double_tap_done');
    expect((await const RailLockStore().load()).$1, isTrue, reason: '双击应锁定歌单架');
    await mouse.moveTo(Offset(size.width * 0.5, size.height * 0.5));
    for (var i = 0; i < 20; i++) {
      await tester.pump(const Duration(milliseconds: 50));
    }
    expect(find.byKey(const ValueKey('rail-shelf')), findsOneWidget, reason: '锁定后移开鼠标不收起');
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails shelf_locked=true persisted='
        '${(await const RailLockStore().load()).$1}');

    // 右边缘呼出播放队列
    await mouse.moveTo(Offset(size.width - 4, size.height * 0.5));
    final sw2 = Stopwatch()..start();
    while (sw2.elapsedMilliseconds < 1400) {
      await tester.pump(const Duration(milliseconds: 50));
    }
    expect(find.byKey(const ValueKey('rail-queue')), findsOneWidget, reason: '悬停右边缘应呼出播放队列');
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails queue_visible=true');

    await const RailLockStore().save(left: false, right: false);
    // 先卸掉页面再释放状态，避免 InheritedNotifier 继续监听已 dispose 的 AppState。
    await tester.pumpWidget(const SizedBox.shrink());
    await tester.pump();
    s.dispose();
    // ignore: avoid_print
    print('MACOS_EVIDENCE rails_done ok');
  }, timeout: const Timeout(Duration(minutes: 5)));
}
