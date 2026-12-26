import 'package:flutter/material.dart';

import '../theme.dart';
import '../widgets/common.dart';

/// 首次启动 4 页新手引导，全部可跳过；完成后写入 onboardingDone。
class OnboardingOverlay extends StatefulWidget {
  final VoidCallback onDone;

  const OnboardingOverlay({super.key, required this.onDone});

  @override
  State<OnboardingOverlay> createState() => _OnboardingOverlayState();
}

class _OnboardingPageData {
  final IconData icon;
  final Color color;
  final String title;
  final String body;

  const _OnboardingPageData({
    required this.icon,
    required this.color,
    required this.title,
    required this.body,
  });
}

class _OnboardingOverlayState extends State<OnboardingOverlay> {
  int _page = 0;

  static const List<_OnboardingPageData> _pages = [
    _OnboardingPageData(
      icon: Icons.library_music_rounded,
      color: AppColors.cyan,
      title: '四个平台汇成一张歌单',
      body: '网易云、QQ 音乐、酷狗、汽水音乐扫码或 Cookie 登录后，搜索、歌单与取流统一在一个播放器里；'
          'QQ / 酷狗播放失败时自动换源到网易云同名曲，收藏与最近播放跨源去重合并。',
    ),
    _OnboardingPageData(
      icon: Icons.folder_copy_rounded,
      color: AppColors.violet,
      title: '本地音乐与自建歌单',
      body: '可一次导入多首音频或整个音乐文件夹，自动读取 ID3v2 / FLAC / MP4 标签并按专辑、歌手归类；'
          '也能新建本机歌单，把任何平台的歌曲混合收藏，所有数据只保存在本机。',
    ),
    _OnboardingPageData(
      icon: Icons.graphic_eq_rounded,
      color: AppColors.pink,
      title: '完整播放、歌词与可视化',
      body: '列表循环 / 顺序 / 单曲 / 随机 / 无限五种模式，22 个均衡器预设真实作用于输出；'
          '歌词持久缓存并后台预热实现切歌可见零等待，支持双语、着色、偏移与桌面歌词；'
          '3D 舞台、Mineradio 封面、群唱舞台、莫比乌斯环四种舞台随节拍律动。',
    ),
    _OnboardingPageData(
      icon: Icons.keyboard_rounded,
      color: AppColors.amber,
      title: '桌面快捷键与稳定守护',
      body: 'F11 全屏 · 空格播放/暂停 · ←/→ 快退快进 5 秒 · ↑/↓ 音量 · Ctrl/Cmd+I 无限播放；'
          '启动自动恢复上次播放进度，休眠唤醒与音频设备切换自动恢复输出，'
          '30 分钟连续播放看门狗实时巡检。',
    ),
  ];

  void _finish() {
    widget.onDone();
  }

  @override
  Widget build(BuildContext context) {
    final data = _pages[_page];
    final last = _page == _pages.length - 1;
    return Positioned.fill(
      child: Material(
        color: const Color(0xE6060709),
        child: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(20),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 480),
                child: GlassCard(
                  accent: data.color,
                  radius: 22,
                  padding: const EdgeInsets.fromLTRB(24, 26, 24, 18),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Container(
                        width: 74,
                        height: 74,
                        decoration: BoxDecoration(
                          shape: BoxShape.circle,
                          color: fade(data.color, 0.16),
                          border: Border.all(color: fade(data.color, 0.5), width: 1.4),
                          boxShadow: [
                            BoxShadow(
                              color: fade(data.color, 0.32),
                              blurRadius: 28,
                              spreadRadius: 2,
                            ),
                          ],
                        ),
                        child: Icon(data.icon, size: 34, color: data.color),
                      ),
                      const SizedBox(height: 18),
                      Text(
                        data.title,
                        textAlign: TextAlign.center,
                        style: const TextStyle(
                          fontSize: 19,
                          fontWeight: FontWeight.w800,
                          letterSpacing: 0.2,
                        ),
                      ),
                      const SizedBox(height: 12),
                      Text(
                        data.body,
                        textAlign: TextAlign.center,
                        style: const TextStyle(
                          fontSize: 13,
                          height: 1.65,
                          color: AppColors.soft,
                        ),
                      ),
                      const SizedBox(height: 20),
                      Row(
                        mainAxisAlignment: MainAxisAlignment.center,
                        children: [
                          for (var i = 0; i < _pages.length; i++)
                            AnimatedContainer(
                              duration: const Duration(milliseconds: 220),
                              margin: const EdgeInsets.symmetric(horizontal: 3),
                              width: i == _page ? 18 : 6,
                              height: 6,
                              decoration: BoxDecoration(
                                borderRadius: BorderRadius.circular(3),
                                color: i == _page ? data.color : fade(Colors.white, 0.2),
                              ),
                            ),
                        ],
                      ),
                      const SizedBox(height: 20),
                      Row(
                        children: [
                          TextButton(
                            onPressed: _finish,
                            child: const Text('跳过',
                                style: TextStyle(fontSize: 13, color: AppColors.dim)),
                          ),
                          const Spacer(),
                          if (_page > 0)
                            TextButton.icon(
                              onPressed: () => setState(() => _page--),
                              icon: const Icon(Icons.arrow_back_rounded, size: 16),
                              label: const Text('上一步', style: TextStyle(fontSize: 13)),
                            ),
                          const SizedBox(width: 6),
                          GradientButton(
                            label: last ? '开始使用' : '下一步',
                            icon: last ? Icons.check_rounded : Icons.arrow_forward_rounded,
                            color: data.color,
                            onTap: () {
                              if (last) {
                                _finish();
                              } else {
                                setState(() => _page++);
                              }
                            },
                          ),
                        ],
                      ),
                      const SizedBox(height: 8),
                      Text(
                        '${_page + 1} / ${_pages.length} · 可随时在 设置 → 关于 中重看新手引导',
                        style: const TextStyle(fontSize: 10.5, color: AppColors.faint),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}