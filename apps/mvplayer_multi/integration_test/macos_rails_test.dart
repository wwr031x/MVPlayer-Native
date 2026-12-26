// macOS 播放页滑出栏真机集成测试：单独一个测试文件，保证在全新的应用进程里
// （不与音频长稳用例同进程）验证贴边悬停呼出歌单架 / 播放队列、双击锁定。
//
// 运行：
//   flutter test integration_test/macos_rails_test.dart -d macos
import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:mvplayer/core/rail_deck.dart';
import 'package:mvplayer/screens/now_playing_page.dart';
import 'package:mvplayer/theme.dart';
import 'package:mvplayer/widgets/stage_rails.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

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
