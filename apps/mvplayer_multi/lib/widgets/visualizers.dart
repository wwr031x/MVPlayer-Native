import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../core/models.dart';
import '../theme.dart';
import 'common.dart';

/// 可视化舞台：3D 舞台 / 莫比乌斯环 / 封面之境（由封面主色调与节拍驱动）。
class VisualizerPanel extends StatelessWidget {
  final VisualMode mode;
  final ValueNotifier<double> beat;
  final ValueNotifier<double> phase;
  final ValueNotifier<Color> accent;
  final Song? song;
  final bool playing;
  final double intensity;
  final List<Color>? palette;
  final String? pluginLabel;

  const VisualizerPanel({
    super.key,
    required this.mode,
    required this.beat,
    required this.phase,
    required this.accent,
    required this.song,
    required this.playing,
    this.intensity = 1.0,
    this.palette,
    this.pluginLabel,
  });

  @override
  Widget build(BuildContext context) {
    Widget canvas;
    switch (mode) {
      case VisualMode.stage:
        canvas = CustomPaint(
          painter: StagePainter(
            beat: beat,
            phase: phase,
            accent: accent,
            intensity: intensity,
            palette: palette,
          ),
          size: Size.infinite,
        );
        break;
      case VisualMode.mobius:
        canvas = CustomPaint(
          painter: MobiusPainter(
            beat: beat,
            phase: phase,
            accent: accent,
            intensity: intensity,
            palette: palette,
          ),
          size: Size.infinite,
        );
        break;
      case VisualMode.cover:
        canvas = CoverHalo(
          mode: mode,
          beat: beat,
          phase: phase,
          accent: accent,
          song: song,
          playing: playing,
          intensity: intensity,
          palette: palette,
        );
        break;
    }
    return ValueListenableBuilder<Color>(
      valueListenable: accent,
      builder: (_, color, __) {
        return Container(
          decoration: BoxDecoration(
            color: const Color(0xFF070B1E),
            borderRadius: BorderRadius.circular(24),
            border: Border.all(color: fade(color, 0.28), width: 1),
            boxShadow: [
              BoxShadow(
                color: fade(color, 0.20),
                blurRadius: 32,
                offset: const Offset(0, 12),
              ),
            ],
          ),
          clipBehavior: Clip.antiAlias,
          child: Stack(
            fit: StackFit.expand,
            children: [
              RepaintBoundary(child: canvas),
              Positioned(
                left: 12,
                top: 12,
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 4),
                  decoration: BoxDecoration(
                    color: fade(Colors.black, 0.35),
                    borderRadius: BorderRadius.circular(20),
                    border: Border.all(color: fade(Colors.white, 0.12)),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(mode.icon, size: 12, color: color),
                      const SizedBox(width: 5),
                      ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 210),
                        child: Text(
                          pluginLabel == null
                              ? '${mode.label} · 节拍驱动'
                              : '${mode.label} · $pluginLabel',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: TextStyle(
                          fontSize: 10.5,
                            color: fade(Colors.white, 0.86),
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}

class CoverHalo extends StatelessWidget {
  final VisualMode mode;
  final ValueNotifier<double> beat;
  final ValueNotifier<double> phase;
  final ValueNotifier<Color> accent;
  final Song? song;
  final bool playing;
  final double intensity;
  final List<Color>? palette;

  const CoverHalo({
    super.key,
    required this.mode,
    required this.beat,
    required this.phase,
    required this.accent,
    required this.song,
    required this.playing,
    this.intensity = 1.0,
    this.palette,
  });

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (_, constraints) {
        final side = math.min(constraints.maxWidth, constraints.maxHeight);
        final coverSize = (side * 0.52).clamp(96.0, 168.0).toDouble();
        return Stack(
          alignment: Alignment.center,
          children: [
            Positioned.fill(
              child: CustomPaint(
                painter: _CoverHaloPainter(beat: beat, phase: phase, accent: accent, palette: palette, intensity: intensity),
              ),
            ),
            ValueListenableBuilder<double>(
              valueListenable: beat,
              builder: (_, b, child) {
                return Transform.scale(scale: 1.0 + 0.045 * b * intensity, child: child);
              },
              child: Container(
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  boxShadow: [
                    BoxShadow(
                      color: fade(accent.value, 0.45),
                      blurRadius: 42,
                      spreadRadius: 2,
                    ),
                  ],
                ),
                child: CoverArt(song: song, size: coverSize, circle: true),
              ),
            ),
          ],
        );
      },
    );
  }
}

class _CoverHaloPainter extends CustomPainter {
  final ValueNotifier<double> beat;
  final ValueNotifier<double> phase;
  final ValueNotifier<Color> accent;
  final List<Color>? palette;
  final double intensity;

  _CoverHaloPainter({
    required this.beat,
    required this.phase,
    required this.accent,
    this.palette,
    this.intensity = 1.0,
  }) : super(repaint: Listenable.merge([beat, phase, accent]));

  @override
  void paint(Canvas canvas, Size size) {
    final c = accent.value;
    final b = (beat.value * intensity).clamp(0.0, 1.35);
    final ph = phase.value;
    final center = Offset(size.width / 2, size.height / 2);
    final baseR = math.min(size.width, size.height) * 0.30;

    final rect = Offset.zero & size;
    canvas.drawRect(
      rect,
      Paint()
        ..shader = RadialGradient(
          center: const Alignment(0, -0.1),
          radius: 0.9,
          colors: [fade(c, 0.20), const Color(0xFF070B1E), const Color(0xFF05060F)],
          stops: const [0.0, 0.62, 1.0],
        ).createShader(rect),
    );

    // 三圈呼吸光环
    for (var i = 0; i < 3; i++) {
      final t = (ph + i / 3) % 1.0;
      final r = baseR * (1.10 + t * 0.62 + 0.08 * b);
      final a = (1 - t) * (0.30 + 0.32 * b);
      final ringBase = (palette != null && palette!.isNotEmpty)
          ? palette![i % palette!.length]
          : c;
      canvas.drawCircle(
        center,
        r,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = 1.4 + 1.8 * (1 - t)
          ..color = fade(
              (palette != null && palette!.isNotEmpty)
                  ? ringBase
                  : Color.lerp(c, Colors.white, 0.25 * (1 - t))!,
              a)
          ..blendMode = BlendMode.plus,
      );
    }

    // 外圈细点环
    const dots = 28;
    for (var i = 0; i < dots; i++) {
      final ang = i / dots * math.pi * 2 + ph * math.pi * 2;
      final r = baseR * 1.62 + 6 * math.sin(ph * math.pi * 2 + i * 0.7);
      final p = center + Offset(math.cos(ang), math.sin(ang)) * r;
      final bright = 0.25 + 0.55 * b * (0.5 + 0.5 * math.sin(i * 1.9 + ph * 20));
      canvas.drawCircle(p, 1.3 + 1.2 * b, Paint()..color = fade(Colors.white, bright));
    }

    // 底部频谱弧线
    const bars = 26;
    final barBase = size.height * 0.93;
    for (var i = 0; i < bars; i++) {
      final x = size.width * (i + 0.5) / bars;
      final n = 0.3 + 0.7 * math.sin(i * 0.9 + ph * math.pi * 6).abs();
      final h = 6 + 24 * n * (0.35 + 0.65 * b);
      canvas.drawRRect(
        RRect.fromRectAndRadius(
          Rect.fromLTWH(x - 1.6, barBase - h, 3.2, h),
          const Radius.circular(2),
        ),
        Paint()
          ..color = fade(
              (palette != null && palette!.isNotEmpty) ? palette![i % palette!.length] : c,
              0.38 + 0.35 * n * b),
      );
    }
  }

  @override
  bool shouldRepaint(covariant _CoverHaloPainter oldDelegate) =>
      oldDelegate.palette != palette || oldDelegate.intensity != intensity;
}

/// 3D 舞台：透视网格 + 光束 + 频谱柱 + 上升粒子。
class StagePainter extends CustomPainter {
  final ValueNotifier<double> beat;
  final ValueNotifier<double> phase;
  final ValueNotifier<Color> accent;
  final List<Color>? palette;
  final double intensity;

  StagePainter({
    required this.beat,
    required this.phase,
    required this.accent,
    this.palette,
    this.intensity = 1.0,
  }) : super(repaint: Listenable.merge([beat, phase, accent]));

  Color _paletteColor(Color fallback, int index) {
    if (palette == null || palette!.isEmpty) return fallback;
    return palette![index % palette!.length];
  }

  @override
  void paint(Canvas canvas, Size size) {
    final c = accent.value;
    final b = (beat.value * intensity).clamp(0.0, 1.35);
    final ph = phase.value;
    final w = size.width;
    final h = size.height;
    final rect = Offset.zero & size;

    canvas.drawRect(
      rect,
      Paint()
        ..shader = const LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [Color(0xFF070B20), Color(0xFF0B1236), Color(0xFF05060F)],
          stops: [0.0, 0.58, 1.0],
        ).createShader(rect),
    );

    final horizon = Offset(w / 2, h * 0.56);

    // 地平线光晕
    canvas.drawCircle(
      horizon,
      w * 0.46,
      Paint()
        ..shader = RadialGradient(
          colors: [fade(c, 0.30 + 0.20 * b), fade(c, 0.0)],
        ).createShader(Rect.fromCircle(center: horizon, radius: w * 0.46))
        ..blendMode = BlendMode.plus,
    );

    // 透视地板网格
    final grid = Paint()
      ..color = fade(c, 0.20)
      ..strokeWidth = 0.9;
    final bottomY = h * 0.96;
    for (var i = -7; i <= 7; i++) {
      final bx = w / 2 + i * w * 0.14;
      canvas.drawLine(horizon, Offset(bx, bottomY), grid);
    }
    for (var i = 0; i < 8; i++) {
      final t = ((i + (ph * 2) % 1.0) / 8.0);
      final y = horizon.dy + (bottomY - horizon.dy) * t * t;
      canvas.drawLine(
        Offset(0, y),
        Offset(w, y),
        Paint()
          ..color = fade(c, 0.06 + 0.18 * t)
          ..strokeWidth = 0.8 + t,
      );
    }

    // 舞台光束
    for (var i = 0; i < 6; i++) {
      final dir = -1.0 + i * 0.4 + math.sin(ph * math.pi * 2 + i * 1.3) * 0.12;
      final spread = w * (0.10 + 0.03 * (i % 3));
      final bx = w / 2 + dir * w * 0.34;
      final beamColor = _paletteColor(
          i.isEven ? c : Color.lerp(c, AppColors.violet, 0.55)!, i);
      final path = Path()
        ..moveTo(w / 2 + dir * 18, -12)
        ..lineTo(bx - spread, bottomY)
        ..lineTo(bx + spread, bottomY)
        ..close();
      canvas.drawPath(
        path,
        Paint()
          ..shader = LinearGradient(
            begin: Alignment.topCenter,
            end: Alignment.bottomCenter,
            colors: [
              fade(beamColor, 0.20 + 0.20 * b),
              fade(beamColor, 0.05 + 0.05 * b),
              fade(beamColor, 0.0),
            ],
            stops: const [0.0, 0.62, 1.0],
          ).createShader(rect)
          ..blendMode = BlendMode.plus,
      );
    }

    // 上升粒子
    for (var i = 0; i < 22; i++) {
      final seed = (i * 0.6180339) % 1.0;
      final seed2 = (i * 0.7548776) % 1.0;
      final t = (seed2 + ph * (0.35 + seed * 0.5)) % 1.0;
      final px = w * (0.06 + seed * 0.88) + math.sin(ph * math.pi * 2 + i) * 8;
      final py = h * 0.92 - t * h * 0.82;
      final a = (math.sin(t * math.pi) * (0.35 + 0.45 * b)).clamp(0.0, 1.0);
      canvas.drawCircle(
        Offset(px, py),
        1.0 + seed * 1.8,
        Paint()
          ..color = fade(Color.lerp(_paletteColor(c, i), Colors.white, seed)!, a)
          ..blendMode = BlendMode.plus,
      );
    }

    // 底部频谱柱
    const bars = 38;
    final slot = w / bars;
    final baseline = h * 0.94;
    for (var i = 0; i < bars; i++) {
      final centerFactor = 1 - ((i - bars / 2).abs() / (bars / 2)) * 0.55;
      final wave = (math.sin(i * 1.37 + ph * math.pi * 6).abs() * 0.65 +
              math.sin(i * 0.53 + ph * math.pi * 2).abs() * 0.35);
      final amp = (6 + h * 0.22 * wave * centerFactor * (0.32 + 0.68 * b));
      final x = slot * i + slot / 2;
      final barRect = Rect.fromLTRB(x - slot * 0.24, baseline - amp, x + slot * 0.24, baseline);
      final paint = Paint()
        ..shader = LinearGradient(
          begin: Alignment.bottomCenter,
          end: Alignment.topCenter,
          colors: [
            fade(_paletteColor(c, i), 0.92),
            fade(
                (palette != null && palette!.isNotEmpty)
                    ? _paletteColor(c, i + 1)
                    : Color.lerp(c, AppColors.pink, 0.35)!,
                0.55),
            fade(_paletteColor(c, i), 0.05),
          ],
        ).createShader(barRect)
        ..blendMode = BlendMode.plus;
      canvas.drawRRect(
        RRect.fromRectAndRadius(barRect, const Radius.circular(3)),
        paint,
      );
      // 倒影
      final refl = Rect.fromLTRB(x - slot * 0.24, baseline + 2, x + slot * 0.24, baseline + 2 + amp * 0.28);
      canvas.drawRRect(
        RRect.fromRectAndRadius(refl, const Radius.circular(3)),
        Paint()..color = fade(c, 0.16),
      );
    }
  }

  @override
  bool shouldRepaint(covariant StagePainter oldDelegate) =>
      oldDelegate.palette != palette || oldDelegate.intensity != intensity;
}

/// 莫比乌斯环：参数化半扭转带 + 深度排序着色 + 节拍呼吸缩放。
class MobiusPainter extends CustomPainter {
  final ValueNotifier<double> beat;
  final ValueNotifier<double> phase;
  final ValueNotifier<Color> accent;
  final List<Color>? palette;
  final double intensity;

  MobiusPainter({
    required this.beat,
    required this.phase,
    required this.accent,
    this.palette,
    this.intensity = 1.0,
  }) : super(repaint: Listenable.merge([beat, phase, accent]));

  static const int _segs = 60;
  static const int _strips = 3;

  @override
  void paint(Canvas canvas, Size size) {
    final c = accent.value;
    final b = (beat.value * intensity).clamp(0.0, 1.35);
    final ph = phase.value;
    final w = size.width;
    final h = size.height;
    final rect = Offset.zero & size;

    canvas.drawRect(
      rect,
      Paint()
        ..shader = const RadialGradient(
          center: Alignment(0, -0.08),
          radius: 0.95,
          colors: [Color(0xFF0C1338), Color(0xFF070B20), Color(0xFF04050E)],
          stops: [0.0, 0.55, 1.0],
        ).createShader(rect),
    );

    final center = Offset(w / 2, h * 0.5);
    final R = math.min(w, h) * 0.235 * (1.0 + 0.045 * b);
    final ribbon = R * 0.52;
    final fov = R * 6.2;

    // 背景辉光与轨道环
    canvas.drawCircle(
      center,
      R * 2.1,
      Paint()
        ..shader = RadialGradient(
          colors: [fade(c, 0.22 + 0.16 * b), fade(c, 0.0)],
        ).createShader(Rect.fromCircle(center: center, radius: R * 2.1))
        ..blendMode = BlendMode.plus,
    );
    canvas.drawOval(
      Rect.fromCenter(center: center, width: R * 4.6, height: R * 1.15),
      Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 1.0
        ..color = fade(c, 0.22),
    );

    final ry = ph * math.pi * 2;
    final rx = -0.62 + math.sin(ph * math.pi * 2) * 0.10;
    final rz = 0.32 + math.sin(ph * math.pi * 2 + 0.8) * 0.12;

    Offset project(double x, double y, double z) {
      final x1 = x * math.cos(ry) + z * math.sin(ry);
      final z1 = -x * math.sin(ry) + z * math.cos(ry);
      final y2 = y * math.cos(rx) - z1 * math.sin(rx);
      final z2 = y * math.sin(rx) + z1 * math.cos(rx);
      final x3 = x1 * math.cos(rz) - y2 * math.sin(rz);
      final y3 = x1 * math.sin(rz) + y2 * math.cos(rz);
      final scale = fov / (fov + z2);
      return Offset(center.dx + x3 * scale, center.dy + y3 * scale);
    }

    // 计算每个四边形的 4 个投影点与平均深度
    final quads = <_Quad>[];
    for (var i = 0; i < _segs; i++) {
      final u0 = i / _segs * math.pi * 2;
      final u1 = (i + 1) / _segs * math.pi * 2;
      for (var j = 0; j < _strips; j++) {
        final v0 = -ribbon + (j / _strips) * ribbon * 2;
        final v1 = -ribbon + ((j + 1) / _strips) * ribbon * 2;
        Offset param(double u, double v) {
          final rr = R + v * math.cos(u / 2);
          return project(rr * math.cos(u), rr * math.sin(u), v * math.sin(u / 2));
        }

        final p00 = param(u0, v0);
        final p01 = param(u0, v1);
        final p11 = param(u1, v1);
        final p10 = param(u1, v0);
        final midX = (p00.dx + p01.dx + p11.dx + p10.dx) / 4;
        final midY = (p00.dy + p01.dy + p11.dy + p10.dy) / 4;
        final uMid = (u0 + u1) / 2;
        final vMid = (v0 + v1) / 2;
        final depth = vMid * math.sin(uMid / 2) * math.cos(ry) +
            ((R + vMid * math.cos(uMid / 2)) * math.sin(uMid)) * math.sin(rx);
        quads.add(_Quad(
          points: [p00, p01, p11, p10],
          depth: depth,
          u: i / _segs,
          edge: j == 0 || j == _strips - 1,
          centerDist: ((Offset(midX, midY) - center).distance) / (R * 2.4),
        ));
      }
    }
    quads.sort((a, b) => a.depth.compareTo(b.depth));

    for (final q in quads) {
      final baseHue = (palette != null && palette!.isNotEmpty)
          ? palette![((q.u % 1.0) * palette!.length).floor() % palette!.length]
          : Color.lerp(c, AppColors.violet, 0.5 + 0.5 * math.sin(q.u * math.pi * 2))!;
      final hued = baseHue;
      final shimmer = 0.55 + 0.45 * math.sin(q.u * math.pi * 4 + ph * math.pi * 2);
      final brightness = (1.0 - q.centerDist.clamp(0.0, 1.0) * 0.55);
      final alpha = (0.11 + 0.20 * shimmer * (0.45 + 0.55 * b)) * brightness;
      final path = Path()
        ..moveTo(q.points[0].dx, q.points[0].dy)
        ..lineTo(q.points[1].dx, q.points[1].dy)
        ..lineTo(q.points[2].dx, q.points[2].dy)
        ..lineTo(q.points[3].dx, q.points[3].dy)
        ..close();
      canvas.drawPath(
        path,
        Paint()
          ..color = fade(hued, alpha)
          ..blendMode = BlendMode.plus,
      );
      canvas.drawPath(
        path,
        Paint()
          ..style = PaintingStyle.stroke
          ..strokeWidth = q.edge ? 1.35 : 0.55
          ..color = fade(Color.lerp(hued, Colors.white, q.edge ? 0.45 : 0.1)!,
              q.edge ? (0.38 + 0.42 * b) : 0.12)
          ..blendMode = BlendMode.plus,
      );
    }

    // 沿环面外缘的流光点
    for (var i = 0; i < _segs; i += 3) {
      final u = i / _segs * math.pi * 2;
      final v = (i % 2 == 0) ? ribbon : -ribbon;
      final rr = R + v * math.cos(u / 2);
      final p = project(rr * math.cos(u), rr * math.sin(u), v * math.sin(u / 2));
      final tw = 0.35 + 0.65 * (0.5 + 0.5 * math.sin(u * 3 + ph * math.pi * 4));
      canvas.drawCircle(
        p,
        1.1 + 1.5 * b * tw,
        Paint()
          ..color = fade(Colors.white, 0.35 + 0.5 * tw * b)
          ..blendMode = BlendMode.plus,
      );
    }
  }

  @override
  bool shouldRepaint(covariant MobiusPainter oldDelegate) =>
      oldDelegate.palette != palette || oldDelegate.intensity != intensity;
}

class _Quad {
  final List<Offset> points;
  final double depth;
  final double u;
  final bool edge;
  final double centerDist;

  _Quad({
    required this.points,
    required this.depth,
    required this.u,
    required this.edge,
    required this.centerDist,
  });
}