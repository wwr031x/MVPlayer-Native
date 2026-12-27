import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:mvplayer/core/ui_scale.dart';

/// 在真实 macOS 上验证 Windows v1.0.7「整窗等比缩放」的运行时行为。
///
/// 与 `test/window_scale_test.dart` 的区别：这里跑在 macOS 上，
/// `windowScaleSupported`（`Platform.isMacOS`）为真，且视口尺寸取自
/// runner 真实窗口，能验证「真实平台分支 + 真实窗口尺寸」这条路径。
///
/// 注意：不使用 `pumpAndSettle`——integration_test 的 live binding 下若存在
/// 持续排帧，pumpAndSettle 会一直等（上一版因此 step 超时），这里改为定次 pump。
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  /// 定次 pump，替代 pumpAndSettle。
  Future<void> settle(WidgetTester tester) async {
    for (var i = 0; i < 5; i++) {
      await tester.pump(const Duration(milliseconds: 16));
    }
  }

  testWidgets('macOS 真实窗口下整窗缩放分支生效且比例可解释', (tester) async {
    final view = tester.view;
    final realSize = view.physicalSize / view.devicePixelRatio;
    debugPrint('scale_probe real_window=${realSize.width.toStringAsFixed(1)}x'
        '${realSize.height.toStringAsFixed(1)} '
        'dpr=${view.devicePixelRatio.toStringAsFixed(2)}');

    // 1) 平台分支：macOS 上必须启用整窗缩放
    expect(windowScaleSupported, isTrue);

    // 2) 真实窗口尺寸算出的比例必须落在限幅区间内
    final realScale = computeWindowScale(realSize);
    debugPrint('scale_probe real_scale=${realScale.toStringAsFixed(4)}');
    expect(realScale, greaterThanOrEqualTo(kWindowScaleMin));
    expect(realScale, lessThanOrEqualTo(kWindowScaleMax));

    // 3) 真实窗口尺寸下渲染整窗缩放层：整体铺满、无溢出
    await tester.pumpWidget(
      MaterialApp(
        home: WindowScaledSurface(
          enabled: windowScaleSupported,
          child: const Center(child: Text('窗口缩放探针')),
        ),
      ),
    );
    await settle(tester);
    final hostSize = tester.getSize(find.byType(WindowScaledSurface));
    debugPrint('scale_probe host=${hostSize.width.toStringAsFixed(1)}x'
        '${hostSize.height.toStringAsFixed(1)}');
    expect(hostSize.width, closeTo(realSize.width, 2.0));
    expect(hostSize.height, closeTo(realSize.height, 2.0));
    expect(tester.takeException(), isNull);
  });

  testWidgets('放大窗口后文字同比例变大（1.25 倍）', (tester) async {
    Future<double> textHeightAt(Size size) async {
      await tester.pumpWidget(
        MaterialApp(
          home: MediaQuery(
            data: MediaQueryData(size: size),
            child: const WindowScaledSurface(
              enabled: true,
              child: Center(child: Text('等比基准')),
            ),
          ),
        ),
      );
      await settle(tester);
      return tester.getSize(find.text('等比基准')).height;
    }

    // 1280×800 为设计基准（scale=1.0），1600×1000 为 scale=1.25
    final baseHeight = await textHeightAt(const Size(1280, 800));
    final scaledHeight = await textHeightAt(const Size(1600, 1000));
    final ratio = scaledHeight / baseHeight;
    debugPrint('scale_probe text_base=${baseHeight.toStringAsFixed(2)} '
        'text_scaled=${scaledHeight.toStringAsFixed(2)} '
        'ratio=${ratio.toStringAsFixed(3)}');
    expect(ratio, closeTo(1.25, 0.05));
    expect(tester.takeException(), isNull);
  });
}
