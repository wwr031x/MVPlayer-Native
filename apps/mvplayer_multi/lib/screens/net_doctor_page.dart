import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/net_doctor.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 网络与接口自检页：一键在真机上跑完「取二维码 → 轮询 → 搜索 → 取封面」，
/// 把「登录不了 / 封面拿不到」变成可复制的逐项结论。
class NetDoctorPage extends StatefulWidget {
  const NetDoctorPage({super.key});

  @override
  State<NetDoctorPage> createState() => _NetDoctorPageState();
}

class _NetDoctorPageState extends State<NetDoctorPage> {
  final List<DoctorLine> _lines = [];
  bool _running = false;
  bool _done = false;

  @override
  void initState() {
    super.initState();
    unawaited(_run());
  }

  Future<void> _run() async {
    if (_running) return;
    setState(() {
      _running = true;
      _done = false;
      _lines.clear();
    });
    try {
      await NetDoctor().run(onLine: (line) {
        if (!mounted) return;
        setState(() => _lines.add(line));
      });
    } finally {
      if (mounted) {
        setState(() {
          _running = false;
          _done = true;
        });
      }
    }
  }

  Future<void> _copy() async {
    await Clipboard.setData(ClipboardData(text: NetDoctor.toReport(_lines)));
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      const SnackBar(content: Text('自检报告已复制，可直接发给开发者定位问题')),
    );
  }

  @override
  Widget build(BuildContext context) {
    final failed = _lines.where((l) => !l.ok).length;
    return Scaffold(
      backgroundColor: AppColors.bg,
      appBar: AppBar(
        backgroundColor: Colors.transparent,
        elevation: 0,
        title: const Text('网络与接口自检'),
        actions: [
          TextButton.icon(
            onPressed: _lines.isEmpty ? null : _copy,
            icon: const Icon(Icons.copy_rounded, size: 18),
            label: const Text('复制报告'),
          ),
          const SizedBox(width: 6),
        ],
      ),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(18, 14, 18, 28),
          children: [
            GlassCard(
              solid: true,
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Icon(
                        _running
                            ? Icons.hourglass_top_rounded
                            : (failed == 0 && _done
                                ? Icons.verified_rounded
                                : Icons.warning_amber_rounded),
                        color: _running
                            ? AppColors.cyan
                            : (failed == 0 && _done ? const Color(0xFF41D18B) : AppColors.pink),
                        size: 20,
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          _running
                              ? '正在检测…（约 20 秒）'
                              : (_done
                                  ? (failed == 0 ? '全部通过' : '$failed 项异常')
                                  : '等待开始'),
                          style: const TextStyle(fontSize: 14, fontWeight: FontWeight.w800),
                        ),
                      ),
                      if (!_running)
                        GhostButton(
                          label: '重新检测',
                          icon: Icons.refresh_rounded,
                          fontSize: 12,
                          onTap: _run,
                        ),
                    ],
                  ),
                  const SizedBox(height: 10),
                  const Text(
                    '检测项：运行环境 · 四平台取二维码 · 二维码轮询 · 搜索接口 · 封面取图。'
                    '任一项失败即为该功能的真实失败点，可复制报告反馈。',
                    style: TextStyle(fontSize: 11.5, color: AppColors.muted, height: 1.55),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 12),
            for (final line in _lines) ...[
              _DoctorRow(line: line),
              const SizedBox(height: 8),
            ],
            if (_running)
              const Padding(
                padding: EdgeInsets.symmetric(vertical: 14),
                child: Center(
                  child: SizedBox(
                    width: 18,
                    height: 18,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}

class _DoctorRow extends StatelessWidget {
  final DoctorLine line;
  const _DoctorRow({required this.line});

  @override
  Widget build(BuildContext context) {
    final color = line.ok ? const Color(0xFF41D18B) : AppColors.pink;
    return GlassCard(
      padding: const EdgeInsets.fromLTRB(13, 11, 13, 11),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(
            line.ok ? Icons.check_circle_rounded : Icons.error_rounded,
            color: color,
            size: 17,
          ),
          const SizedBox(width: 9),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        line.label,
                        style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w800),
                      ),
                    ),
                    if (line.elapsed > Duration.zero)
                      Text(
                        '${line.elapsed.inMilliseconds}ms',
                        style: const TextStyle(fontSize: 10.5, color: AppColors.faint),
                      ),
                  ],
                ),
                const SizedBox(height: 3),
                SelectableText(
                  line.detail,
                  style: TextStyle(fontSize: 11.5, color: color, height: 1.45),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
