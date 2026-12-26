import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 从右侧滑出 Windows 同款「播放队列」抽屉。
Future<void> showQueuePanel(BuildContext context) {
  return showGeneralDialog<void>(
    context: context,
    barrierDismissible: true,
    barrierLabel: '播放队列',
    barrierColor: fade(Colors.black, 0.55),
    transitionDuration: const Duration(milliseconds: 220),
    pageBuilder: (ctx, _, __) => const _QueuePanel(),
    transitionBuilder: (ctx, anim, _, child) {
      final curved = CurvedAnimation(parent: anim, curve: Curves.easeOutCubic);
      return SlideTransition(
        position: Tween<Offset>(begin: const Offset(1, 0), end: Offset.zero).animate(curved),
        child: child,
      );
    },
  );
}

class _QueuePanel extends StatelessWidget {
  const _QueuePanel();

  @override
  Widget build(BuildContext context) {
    final screenW = MediaQuery.sizeOf(context).width;
    final width = math.min(screenW * 0.88, 340.0);
    return Align(
      alignment: Alignment.topRight,
      child: Material(
        color: const Color(0xF50E1014),
        child: Container(
          width: width,
          height: double.infinity,
          decoration: const BoxDecoration(
            border: Border(left: BorderSide(color: AppColors.line, width: 0.8)),
          ),
          child: const SafeArea(left: false, child: QueueSheet()),
        ),
      ),
    );
  }
}

/// 播放队列面板：点按切歌、拖拽排序、移除单曲、清空队列。
class QueueSheet extends StatelessWidget {
  const QueueSheet({super.key});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final queue = app.queue;
    final accent = app.accentColor;
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 14, 8, 4),
          child: Row(
            children: [
              const Text(
                '播放队列',
                style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700),
              ),
              const Spacer(),
              IconButton(
                tooltip: '关闭',
                visualDensity: VisualDensity.compact,
                onPressed: () => Navigator.of(context).maybePop(),
                icon: const Icon(Icons.close_rounded, size: 20, color: AppColors.dim),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 12, 10),
          child: Row(
            children: [
              InkWell(
                borderRadius: BorderRadius.circular(12),
                onTap: app.cyclePlayMode,
                child: Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4),
                  child: Text(
                    '${queue.length} 首 · ${app.playMode.label}',
                    style: const TextStyle(fontSize: 11, color: AppColors.dim),
                  ),
                ),
              ),
              const Spacer(),
              TextButton(
                onPressed: queue.isEmpty ? null : app.clearQueue,
                style: TextButton.styleFrom(
                  foregroundColor: AppColors.dim,
                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                  minimumSize: Size.zero,
                  tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                ),
                child: const Text('清空', style: TextStyle(fontSize: 11)),
              ),
            ],
          ),
        ),
        const Divider(height: 1, color: AppColors.line),
        Expanded(
          child: queue.isEmpty
              ? const Center(
                  child: Text('队列是空的', style: TextStyle(fontSize: 12.5, color: AppColors.faint)),
                )
              : ReorderableListView.builder(
                  padding: const EdgeInsets.fromLTRB(8, 8, 8, 20),
                  buildDefaultDragHandles: false,
                  itemCount: queue.length,
                  onReorder: app.reorderQueue,
                  proxyDecorator: (child, index, animation) => Material(
                    color: Colors.transparent,
                    child: child,
                  ),
                  itemBuilder: (context, index) {
                    final song = queue[index];
                    final isCurrent = index == app.queueIndex;
                    return Padding(
                      key: ValueKey('${song.key}#$index'),
                      padding: const EdgeInsets.only(bottom: 2),
                      child: Material(
                        color: isCurrent ? fade(accent, 0.12) : Colors.transparent,
                        borderRadius: BorderRadius.circular(10),
                        clipBehavior: Clip.antiAlias,
                        child: InkWell(
                          onTap: () => app.playQueueIndex(index),
                          child: SizedBox(
                            height: 52,
                            child: Row(
                              children: [
                                const SizedBox(width: 4),
                                ReorderableDragStartListener(
                                  index: index,
                                  child: const Padding(
                                    padding: EdgeInsets.symmetric(horizontal: 2),
                                    child: Icon(Icons.drag_indicator_rounded, size: 15, color: AppColors.faint),
                                  ),
                                ),
                                const SizedBox(width: 4),
                                CoverArt(song: song, size: 34, radius: 8),
                                const SizedBox(width: 10),
                                Expanded(
                                  child: Column(
                                    mainAxisAlignment: MainAxisAlignment.center,
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      Row(
                                        children: [
                                          Flexible(
                                            child: Text(
                                              song.title,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: TextStyle(
                                                fontSize: 12.5,
                                                fontWeight: FontWeight.w600,
                                                color: isCurrent ? accent : AppColors.soft,
                                              ),
                                            ),
                                          ),
                                          if (song.vip) ...[
                                            const SizedBox(width: 4),
                                            const TagPill('VIP', color: AppColors.amber),
                                          ],
                                        ],
                                      ),
                                      const SizedBox(height: 2),
                                      Text(
                                        song.artist,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                        style: const TextStyle(fontSize: 10.5, color: AppColors.dim),
                                      ),
                                    ],
                                  ),
                                ),
                                if (song.duration > Duration.zero)
                                  Text(
                                    fmtDuration(song.duration),
                                    style: const TextStyle(fontSize: 10, color: AppColors.faint),
                                  ),
                                InkWell(
                                  borderRadius: BorderRadius.circular(12),
                                  onTap: isCurrent ? null : () => app.removeFromQueue(index),
                                  child: Padding(
                                    padding: const EdgeInsets.all(6),
                                    child: Icon(
                                      Icons.close_rounded,
                                      size: 16,
                                      color: isCurrent ? fade(AppColors.faint, 0.4) : AppColors.faint,
                                    ),
                                  ),
                                ),
                                const SizedBox(width: 2),
                              ],
                            ),
                          ),
                        ),
                      ),
                    );
                  },
                ),
        ),
      ],
    );
  }
}