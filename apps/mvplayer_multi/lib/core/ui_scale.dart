import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';

/// Windows v1.0.7 的「整窗等比缩放」在跨端的等价实现。
///
/// Win 端行为：拖动窗口右下角握把或窗口边缘改变大小时，标题栏、页面、设置面板、
/// 按钮图标与全部文字都按同一比例放大/缩小，鼠标命中与滚轮也随之等比。
///
/// 跨端实现方式：把整个应用放在一个按窗口尺寸算出的等比缩放层里——
/// 子树的逻辑视口 = 真实窗口 / scale，再由 FittedBox 按 scale 还原，
/// 因此布局尺寸、图标、间距、文字、命中区域全部走同一个比例。
///
/// 仅在 macOS 桌面端启用：移动端本来就按屏宽自适应，整体缩放反而会让手机屏被压小。
bool get windowScaleSupported => !kIsWeb && Platform.isMacOS;

/// 设计基准：与 Win 端主窗口默认尺寸对齐（1280 × 800）。
const Size kWindowDesignSize = Size(1280, 800);

/// 缩放上下限：低于下限只缩不裁，高于上限后交给布局自适应，避免超大窗口元素失控。
const double kWindowScaleMin = 0.85;
const double kWindowScaleMax = 1.4;

/// 由窗口尺寸算出整窗缩放比例（取较短边比例，保证 16:9 / 16:10 窗口都不裁切）。
double computeWindowScale(Size window, {Size design = kWindowDesignSize}) {
  if (window.width <= 0 || window.height <= 0) return 1;
  if (design.width <= 0 || design.height <= 0) return 1;
  final byWidth = window.width / design.width;
  final byHeight = window.height / design.height;
  final raw = byWidth < byHeight ? byWidth : byHeight;
  return raw.clamp(kWindowScaleMin, kWindowScaleMax).toDouble();
}

/// 包住整个应用，按窗口尺寸整窗等比缩放，并叠加用户设置的「界面字号缩放」。
class WindowScaledSurface extends StatelessWidget {
  const WindowScaledSurface({
    super.key,
    required this.child,
    this.fontScale = 1.0,
    this.enabled = true,
  });

  final Widget child;
  final double fontScale;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final mq = MediaQuery.of(context);
    final textScaler = TextScaler.linear(fontScale.clamp(0.5, 2.0).toDouble());
    Widget plain = MediaQuery(
      data: mq.copyWith(textScaler: textScaler),
      child: child,
    );
    if (!enabled) return plain;

    final scale = computeWindowScale(mq.size);
    if ((scale - 1).abs() < 0.01) return plain;

    final logical = Size(mq.size.width / scale, mq.size.height / scale);
    return FittedBox(
      fit: BoxFit.contain,
      alignment: Alignment.topLeft,
      child: SizedBox(
        width: logical.width,
        height: logical.height,
        child: MediaQuery(
          data: mq.copyWith(size: logical, textScaler: textScaler),
          child: child,
        ),
      ),
    );
  }
}
