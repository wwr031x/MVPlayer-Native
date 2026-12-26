// Windows v1.0.7 双侧滑出栏（歌单架 / 播放队列）的跨端实现测试：
// 立体排布几何、贴边热区、停留计时、锁定、焦点回位、滚轮与点击语义，
// 以及播放页在宽窗下真实悬停呼出、双击锁定、窄窗不受影响的组件级验证。
import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/app_state.dart';
import 'package:mvplayer/core/platforms.dart';
import 'package:mvplayer/core/rail_deck.dart';
import 'package:mvplayer/screens/now_playing_page.dart';
import 'package:mvplayer/theme.dart';
import 'package:shared_preferences/shared_preferences.dart';

RailDeck _deck({required int shelf, required int queue, int queueIndex = 0}) {
  return RailDeck()..sync(shelfCount: shelf, queueCount: queue, queueIndex: queueIndex);
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('滑出栏几何（对齐 Win MainForm.Rails.cs）', () {
    test('底板贴边居中：左架 14 边距，右架镜像，纵向居中', () {
      const stage = Size(1180, 640);
      final left = railBoxRect(stage: stage, side: RailSide.shelf);
      final right = railBoxRect(stage: stage, side: RailSide.queue);
      expect(kRailWidth, 198);
      expect(kRailHeight, 372);
      expect(left.left, kRailMargin);
      expect(left.width, kRailWidth);
      expect(left.height, kRailHeight);
      expect(right.right, stage.width - kRailMargin);
      // +2 离开标题栏双击判定线，再纵向居中
      expect(left.top, 2 + (640 - 372) / 2);
      expect(left.top, right.top);
    });

    test('窗口比架子还矮时不会被推到负坐标', () {
      final r = railBoxRect(stage: const Size(300, 260), side: RailSide.shelf);
      expect(r.top, greaterThanOrEqualTo(0));
    });

    test('收起态热区按相邻封面收缩并保留 4px 安全间距', () {
      expect(railEdgeWidth(coverEdge: null), kRailEdgeMaxWidth);
      expect(railEdgeWidth(coverEdge: 200), kRailEdgeMaxWidth);
      expect(railEdgeWidth(coverEdge: 46), 42);
      expect(railEdgeWidth(coverEdge: 3), 0);
      expect(railEdgeWidth(coverEdge: 0), 0);
    });

    test('立体排布：最多 6 层、选中卡最大、越远越小越淡、选中卡最后绘制', () {
      final slots = railCardSlots(listHeight: 272, count: 12, focus: 4);
      expect(slots, isNotEmpty);
      expect(slots.map((s) => s.index).toSet().length, slots.length);
      expect(slots.any((s) => s.index == 4), isTrue);
      // 距焦点超过 6 层不出现
      expect(slots.every((s) => (s.index - 4).abs() <= kRailMaxDist), isTrue);

      final center = slots.firstWhere((s) => s.index == 4);
      expect(center.centerY, 136); // 列表区中线
      expect(center.scaleX, closeTo(1.0, 1e-9));
      expect(center.opacity, 1.0);
      expect(slots.last.index, 4, reason: '选中卡必须最后绘制（在其它卡之上）');

      final far = slots.firstWhere((s) => (s.index - 4).abs() == 6);
      final near = slots.firstWhere((s) => (s.index - 4).abs() == 1);
      expect(far.scaleX, lessThan(near.scaleX));
      expect(far.opacity, lessThan(near.opacity));
      expect(far.opacity, greaterThanOrEqualTo(kRailFadeMin));
      expect(near.scaleY, lessThan(near.scaleX), reason: 'rotateX 让卡片纵向变扁');
    });

    test('点击换算：命中最近卡片，空白处返回 -1', () {
      const listHeight = 272.0;
      const count = 8;
      expect(railHitIndex(listHeight: listHeight, count: count, sel: 3, y: listHeight / 2), 3);
      expect(railHitIndex(listHeight: listHeight, count: count, sel: 3, y: listHeight / 2 + 76), 4);
      expect(railHitIndex(listHeight: listHeight, count: count, sel: 3, y: listHeight / 2 - 76), 2);
      expect(railHitIndex(listHeight: listHeight, count: 0, sel: 0, y: 10), -1);
    });
  });

  group('滑出栏交互状态机', () {
    const stage = Size(1180, 640);

    test('悬停 0.5s 才呼出，未满则保持收起', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0);
      expect(deck.hoverShelf, isFalse);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.3);
      expect(deck.hoverShelf, isFalse);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.49);
      expect(deck.hoverShelf, isFalse);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.5);
      expect(deck.hoverShelf, isTrue);
      expect(deck.hoverQueue, isFalse);
    });

    test('离开边缘立刻取消计时，再次进入重新计时', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0);
      deck.updatePointer(position: const Offset(600, 200), stage: stage, openPanel: false, now: 0.4);
      expect(deck.hoverShelf, isFalse);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.6);
      expect(deck.hoverShelf, isFalse, reason: '中间离开过，计时重来');
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 1.1);
      expect(deck.hoverShelf, isTrue);
    });

    test('右边缘呼出播放队列；面板打开时两侧都收起', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.updatePointer(position: const Offset(1172, 200), stage: stage, openPanel: false, now: 0);
      deck.updatePointer(position: const Offset(1172, 200), stage: stage, openPanel: false, now: 0.6);
      expect(deck.hoverQueue, isTrue);
      expect(deck.hoverShelf, isFalse);
      deck.updatePointer(position: const Offset(1172, 200), stage: stage, openPanel: true, now: 0.8);
      expect(deck.hoverQueue, isFalse);
      deck.tick(0.2);
      for (var i = 0; i < 40; i++) {
        deck.tick(0.016);
      }
      expect(deck.queueVisible, isFalse);
    });

    test('展开后有 26/12 的保持区，移出才收起', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.6);
      expect(deck.hoverShelf, isTrue);
      deck.tick(0.016); // 展开动画开始后保持区才生效（同 Win：_railTL >= 0.02）
      // 架子左侧外 20px（在 26 的保持区内）
      deck.updatePointer(position: const Offset(14 - 20, 200), stage: stage, openPanel: false, now: 0.8);
      expect(deck.hoverShelf, isTrue);
      // 走到舞台中间
      deck.updatePointer(position: const Offset(600, 200), stage: stage, openPanel: false, now: 1.0);
      expect(deck.hoverShelf, isFalse);
    });

    test('渐显到 1 再收到 0（不是瞬间出现/消失）', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.6);
      deck.tick(0.016);
      expect(deck.tShelf, greaterThan(0));
      expect(deck.tShelf, lessThan(0.3));
      for (var i = 0; i < 60; i++) {
        deck.tick(0.016);
      }
      expect(deck.tShelf, greaterThan(0.95));
      expect(deck.shelfVisible, isTrue);

      deck.updatePointer(position: null, stage: stage, openPanel: false, now: 2);
      for (var i = 0; i < 60; i++) {
        deck.tick(0.016);
      }
      expect(deck.tShelf, lessThan(kRailVisibleThreshold));
      expect(deck.shelfVisible, isFalse);
    });

    test('锁定后即使鼠标离开也常显（跨收起/展开）', () {
      final deck = _deck(shelf: 3, queue: 3);
      deck.toggleLock(RailSide.queue);
      expect(deck.lockedQueue, isTrue);
      deck.updatePointer(position: null, stage: stage, openPanel: false, now: 0);
      for (var i = 0; i < 60; i++) {
        deck.tick(0.016);
      }
      expect(deck.queueVisible, isTrue);
      deck.toggleLock(RailSide.queue);
      expect(deck.lockedQueue, isFalse);
      for (var i = 0; i < 60; i++) {
        deck.tick(0.016);
      }
      expect(deck.queueVisible, isFalse);
    });

    test('收起时焦点回位：左架回到当前歌单、右架回到当前播放曲', () {
      final deck = _deck(shelf: 5, queue: 6, queueIndex: 4);
      deck.markShelfAnchor(2);
      deck.shelfSel = 2;
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0);
      deck.updatePointer(position: const Offset(8, 200), stage: stage, openPanel: false, now: 0.6);
      expect(deck.hoverShelf, isTrue);
      deck.wheel(RailSide.shelf, 1);
      deck.wheel(RailSide.shelf, 1); // 滚到第 4 张
      expect(deck.shelfSel, 4);
      deck.updatePointer(position: const Offset(600, 300), stage: stage, openPanel: false, now: 1.0);
      expect(deck.hoverShelf, isFalse);
      expect(deck.shelfSel, 2, reason: '收起时焦点应回到当前歌单');

      // 右架同理：滚走之后收起回到当前曲
      expect(deck.queueSel, 4);
      deck.updatePointer(position: const Offset(1172, 200), stage: stage, openPanel: false, now: 2);
      deck.updatePointer(position: const Offset(1172, 200), stage: stage, openPanel: false, now: 2.6);
      expect(deck.hoverQueue, isTrue);
      deck.wheel(RailSide.queue, -1);
      deck.wheel(RailSide.queue, -1);
      expect(deck.queueSel, 2);
      deck.updatePointer(position: const Offset(600, 300), stage: stage, openPanel: false, now: 3.0);
      expect(deck.queueSel, 4);
    });

    test('队列长度变化才把焦点对到当前曲，长度不变保持用户滚动位置', () {
      final deck = _deck(shelf: 4, queue: 5, queueIndex: 0);
      deck.wheel(RailSide.queue, 1);
      deck.wheel(RailSide.queue, 1);
      expect(deck.queueSel, 2);
      deck.sync(shelfCount: 4, queueCount: 5, queueIndex: 1);
      expect(deck.queueSel, 2, reason: '队列长度没变，不抢用户滚到的位置');
      deck.sync(shelfCount: 4, queueCount: 7, queueIndex: 5);
      expect(deck.queueSel, 5, reason: '队列变了，焦点对准当前曲');
      deck.sync(shelfCount: 4, queueCount: 0, queueIndex: -1);
      expect(deck.queueSel, 0);
    });

    test('滚轮在两端不越界；换焦点与单击打开分开', () {
      final deck = RailDeck()
        ..sync(shelfCount: 2, queueCount: 2, queueIndex: 0);
      deck.wheel(RailSide.shelf, -1);
      expect(deck.shelfSel, 0);
      deck.wheel(RailSide.shelf, 5);
      expect(deck.shelfSel, 1);

      final activated = <String>[];
      final d2 = RailDeck(
        onOpenShelfEntry: (side, i) => activated.add('shelf:$i'),
        onActivate: (side, i) => activated.add('${side.name}:$i'),
      )..sync(shelfCount: 3, queueCount: 3, queueIndex: 1);
      d2.focus(RailSide.shelf, 2);
      expect(activated, isEmpty, reason: '只换焦点不触发打开');
      d2.activate(RailSide.shelf);
      expect(activated, ['shelf:2']);
      activated.clear();
      d2.activate(RailSide.queue);
      expect(activated, ['queue:1']);
    });

    test('底板点按换算：卡片区域命中、表头与页脚不命中', () {
      final deck = _deck(shelf: 6, queue: 6);
      deck.focus(RailSide.shelf, 2);
      const listHeight = kRailHeight - kRailListInsetTop - kRailListInsetBottom;
      const center = Offset(kRailWidth / 2, kRailListInsetTop + listHeight / 2);
      expect(deck.hitTest(RailSide.shelf, center), 2);
      expect(deck.hitTest(RailSide.shelf, const Offset(kRailWidth / 2, 12)), -1);
      expect(deck.hitTest(RailSide.shelf, const Offset(kRailWidth / 2, kRailHeight - 12)), -1);
      expect(deck.hitTest(RailSide.shelf, const Offset(2, 170)), -1);
    });

    test('锁定 / 解锁回调与空列表保护', () {
      final toggles = <String>[];
      final deck = RailDeck(onToggleLock: (side, locked) => toggles.add('${side.name}:$locked'))
        ..sync(shelfCount: 0, queueCount: 0, queueIndex: -1);
      deck.toggleLock(RailSide.shelf);
      deck.toggleLock(RailSide.shelf);
      expect(toggles, ['shelf:true', 'shelf:false']);
      var full = 0;
      final d2 = RailDeck(onOpenFullList: (_) => full++)..sync(shelfCount: 0, queueCount: 0, queueIndex: -1);
      d2.openFullList(RailSide.shelf);
      d2.openFullList(RailSide.queue);
      expect(full, 0, reason: '空列表长按不弹面板');
      d2.sync(shelfCount: 1, queueCount: 1, queueIndex: 0);
      d2.openFullList(RailSide.queue);
      expect(full, 1);
    });
  });

  group('锁定状态持久化', () {
    test('RailLockStore 写入 mvp_rail_locks_v1 并在新实例恢复', () async {
      SharedPreferences.setMockInitialValues({});
      const store = RailLockStore();
      expect(await store.load(), (false, false));

      await store.save(left: true, right: false);
      expect(await store.load(), (true, false));
      await store.save(left: false, right: true);
      expect(await store.load(), (false, true));

      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString(RailLockStore.storageKey);
      expect(raw, isNotNull);
      expect(raw, contains('"left"'));
      expect(raw, contains('"right"'));

      // 损坏数据不影响启动
      await prefs.setString(RailLockStore.storageKey, '{not-json');
      expect(await store.load(), (false, false));
      await prefs.setString(RailLockStore.storageKey, '[]');
      expect(await store.load(), (false, false));
    });
  });

  group('播放页滑出栏（组件级）', () {
    Future<AppState> makeState(WidgetTester tester) async {
      final state = await tester.runAsync(() async {
        SharedPreferences.setMockInitialValues({});
        final s = AppState(audioEnabled: false);
        await s.init();
        await s.completeOnboarding();
        await s.createLocalPlaylist('晨跑歌单');
        await s.createLocalPlaylist('夜间歌单');
        await s.playSingle(DemoPlatform.demoSong);
        return s;
      });
      return state!;
    }

    Future<void> pumpPage(WidgetTester tester, AppState state) async {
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
    }

    Future<void> pumpFrames(WidgetTester tester, int frames) async {
      for (var i = 0; i < frames; i++) {
        await tester.pump(const Duration(milliseconds: 25));
      }
    }

    testWidgets('1280×800：悬停左边缘 0.5s 呼出歌单架，双击锁定常显', (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await makeState(tester);
      addTearDown(() async {
        await tester.runAsync(() async => state.dispose());
      });
      await pumpPage(tester, state);

      expect(find.byKey(const ValueKey('rail-shelf')), findsNothing);

      final mouse = await tester.createGesture(kind: PointerDeviceKind.mouse);
      await mouse.addPointer(location: const Offset(3, 420));
      addTearDown(mouse.removePointer);
      await mouse.moveTo(const Offset(4, 421));
      await tester.pump();
      await pumpFrames(tester, 40); // 1s：越过 0.5s 停留计时并完成渐显

      expect(find.byKey(const ValueKey('rail-shelf')), findsOneWidget);
      expect(
        find.descendant(
          of: find.byKey(const ValueKey('rail-shelf')),
          matching: find.text('歌单架'),
        ),
        findsOneWidget,
      );
      expect(find.text('滚轮切换 · 左键打开'), findsOneWidget);

      // 双击锁定：鼠标移到舞台中间也不再收起
      final rect = tester.getRect(find.byKey(const ValueKey('rail-shelf')));
      await tester.tapAt(rect.center);
      await tester.pump(const Duration(milliseconds: 40));
      await tester.tapAt(rect.center);
      await tester.pump(const Duration(milliseconds: 300));
      await mouse.moveTo(const Offset(640, 400));
      await pumpFrames(tester, 40);
      expect(await tester.runAsync(() => const RailLockStore().load()), (true, false));
      expect(find.byKey(const ValueKey('rail-shelf')), findsOneWidget);
      expect(find.text('歌单架 · 已锁定'), findsOneWidget);

      // 再双击解锁后收起
      final rect2 = tester.getRect(find.byKey(const ValueKey('rail-shelf')));
      await tester.tapAt(rect2.center);
      await tester.pump(const Duration(milliseconds: 40));
      await tester.tapAt(rect2.center);
      await tester.pump(const Duration(milliseconds: 300));
      await pumpFrames(tester, 40);
      expect(await tester.runAsync(() => const RailLockStore().load()), (false, false));
      expect(find.byKey(const ValueKey('rail-shelf')), findsNothing);
      expect(tester.takeException(), isNull);
    });

    testWidgets('右边缘呼出播放队列，滚轮切换不越界', (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await makeState(tester);
      addTearDown(() async {
        await tester.runAsync(() async => state.dispose());
      });
      await pumpPage(tester, state);

      final mouse = await tester.createGesture(kind: PointerDeviceKind.mouse);
      await mouse.addPointer(location: const Offset(1276, 420));
      addTearDown(mouse.removePointer);
      await mouse.moveTo(const Offset(1275, 421));
      await tester.pump();
      await pumpFrames(tester, 40);
      expect(find.byKey(const ValueKey('rail-queue')), findsOneWidget);
      expect(
        find.descendant(
          of: find.byKey(const ValueKey('rail-queue')),
          matching: find.text('滚轮切换 · 左键播放'),
        ),
        findsOneWidget,
      );

      final railCenter = tester.getCenter(find.byKey(const ValueKey('rail-queue')));
      final scroll = TestPointer(2, PointerDeviceKind.mouse);
      scroll.hover(railCenter);
      for (var i = 0; i < 6; i++) {
        await tester.sendEventToBinding(scroll.scroll(const Offset(0, 80)));
        await tester.pump(const Duration(milliseconds: 40));
      }
      expect(tester.takeException(), isNull);
    });

    testWidgets('窄窗（小窗口/手机）不启用滑出栏', (tester) async {
      tester.view.physicalSize = const Size(720, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final state = await makeState(tester);
      addTearDown(() async {
        await tester.runAsync(() async => state.dispose());
      });
      await pumpPage(tester, state);

      final mouse = await tester.createGesture(kind: PointerDeviceKind.mouse);
      await mouse.addPointer(location: const Offset(3, 300));
      addTearDown(mouse.removePointer);
      await mouse.moveTo(const Offset(4, 301));
      await tester.pump();
      await pumpFrames(tester, 40);
      expect(find.byKey(const ValueKey('rail-shelf')), findsNothing);
      expect(find.byKey(const ValueKey('rail-queue')), findsNothing);
      expect(tester.takeException(), isNull);
    });
  });
}
