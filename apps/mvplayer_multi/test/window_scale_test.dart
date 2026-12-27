import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/ui_scale.dart';

/// 对齐 Windows v1.0.7「整窗等比缩放」的参数与行为验证。
void main() {
  group('整窗缩放比例', () {
    test('设计基准 1280×800 为 1.0', () {
      expect(computeWindowScale(const Size(1280, 800)), 1.0);
    });

    test('窗口放大到 1600×1000 等比放大 1.25', () {
      expect(computeWindowScale(const Size(1600, 1000)), closeTo(1.25, 1e-9));
    });

    test('窗口缩到最小尺寸 960×640 时不超过下限', () {
      expect(computeWindowScale(const Size(960, 640)), closeTo(0.85, 1e-9));
    });

    test('超大窗口封顶 1.4，交给布局自适应', () {
      expect(computeWindowScale(const Size(3840, 2160)), 1.4);
    });

    test('取较短边比例，16:9 窗口不裁切', () {
      // 1280×720：高比 0.9、宽比 1.0，应取 0.9
      expect(computeWindowScale(const Size(1280, 720)), closeTo(0.9, 1e-9));
    });

    test('非法尺寸不炸，回落 1.0', () {
      expect(computeWindowScale(const Size(0, 0)), 1.0);
      expect(computeWindowScale(const Size(-10, 100)), 1.0);
    });
  });

  group('WindowScaledSurface', () {
    Future<Size> pumpAt(WidgetTester tester, Size size) async {
      await tester.binding.setSurfaceSize(size);
      addTearDown(() => tester.binding.setSurfaceSize(null));
      await tester.pumpWidget(
        const MaterialApp(
          home: WindowScaledSurface(
            enabled: true,
            child: Center(child: Text('标记')),
          ),
        ),
      );
      await tester.pump();
      final box = tester.renderObject<RenderBox>(find.byType(WindowScaledSurface));
      return box.size;
    }

    testWidgets('放大窗口时整体等比铺满，不出现留黑边或溢出', (tester) async {
      final size = await pumpAt(tester, const Size(1600, 1000));
      expect(size.width, closeTo(1600, 0.5));
      expect(size.height, closeTo(1000, 0.5));
      expect(find.text('标记'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });

    testWidgets('关闭时退化为纯字号缩放，不改变视口', (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      await tester.pumpWidget(
        const MaterialApp(
          home: WindowScaledSurface(
            enabled: false,
            fontScale: 1.2,
            child: Center(child: Text('标记')),
          ),
        ),
      );
      await tester.pump();
      expect(find.byType(FittedBox), findsNothing);
      expect(find.text('标记'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });

    testWidgets('字号缩放仍生效（1.2 倍时文字更高）', (tester) async {
      Future<double> heightAt(double scale) async {
        await tester.binding.setSurfaceSize(const Size(1280, 800));
        await tester.pumpWidget(
          MaterialApp(
            home: WindowScaledSurface(
              enabled: false,
              fontScale: scale,
              child: const Center(child: Text('基准文字')),
            ),
          ),
        );
        await tester.pump();
        return tester.getSize(find.text('基准文字')).height;
      }

      final base = await heightAt(1.0);
      final bigger = await heightAt(1.2);
      expect(bigger, greaterThan(base));
      addTearDown(() => tester.binding.setSurfaceSize(null));
    });
  });
}
