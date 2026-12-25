import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../core/format.dart';
import '../core/models.dart';
import '../theme.dart';
import '../widgets/common.dart';

/// 播放队列底部弹层：点按切歌、拖拽排序、移除单曲、清空队列。
class QueueSheet extends StatelessWidget {
  const QueueSheet({super.key});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final screenH = MediaQuery.sizeOf(context).height;
    final maxH = math.min(screenH * 0.74, 640.0);
    final queue = app.queue;

    return Container(
      height: maxH,
      decoration: const BoxDecoration(
        color: AppColors.bg2,
        borderRadius: BorderRadius.vertical(top: Radius.circular(26)),
        border: Border(
          top: BorderSide(color: AppColors.line),
          left: BorderSide(color: AppColors.line),
          right: BorderSide(color: AppColors.line),
        ),
      ),
      child: Column(
        children: [
          const SizedBox(height: 10),
          Container(
            width: 40,
            height: 4,
            decoration: BoxDecoration(
              color: fade(Colors.white, 0.22),
              borderRadius: BorderRadius.circular(2),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(20, 14, 12, 8),
            child: Row(
              children: [
                const Icon(Icons.queue_music_rounded, color: AppColors.cyan, size: 22),
                const SizedBox(width: 8),
                const Text(
                  '播放队列',
                  style: TextStyle(fontSize: 17, fontWeight: FontWeight.w800),
                ),
                const SizedBox(width: 8),
                Container(
                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                  decoration: BoxDecoration(
                    color: fade(AppColors.cyan, 0.14),
                    borderRadius: BorderRadius.circular(10),
                  ),
                  child: Text(
                    '${queue.length} 首',
                    style: const TextStyle(
                      fontSize: 11.5,
                      color: AppColors.cyan,
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                ),
                const Spacer(),
                if (queue.isNotEmpty)
                  TextButton.icon(
                    onPressed: app.clearQueue,
                    icon: const Icon(Icons.clear_all_rounded, size: 18),
                    label: const Text('清空', style: TextStyle(fontSize: 12.5)),
                    style: TextButton.styleFrom(foregroundColor: AppColors.muted),
                  ),
              ],
            ),
          ),
          const Divider(height: 1),
          Expanded(
            child: queue.isEmpty
                ? const EmptyState(
                    icon: Icons.queue_music_rounded,
                    title: '播放队列是空的',
                    subtitle: '去搜索页挑几首歌，或者点按歌曲加入队列吧',
                  )
                : ReorderableListView.builder(
                    padding: const EdgeInsets.fromLTRB(12, 8, 12, 16),
                    buildDefaultDragHandles: false,
                    itemCount: queue.length,
                    onReorder: app.reorderQueue,
                    proxyDecorator: (child, index, animation) {
                      return Material(
                        color: Colors.transparent,
                        elevation: 0,
                        child: child,
                      );
                    },
                    itemBuilder: (context, index) {
                      final song = queue[index];
                      final isCurrent = index == app.queueIndex;
                      final accent = app.accentColor;
                      return Padding(
                        key: ValueKey('${song.key}#$index'),
                        padding: const EdgeInsets.only(bottom: 6),
                        child: Material(
                          color: Colors.transparent,
                          borderRadius: BorderRadius.circular(14),
                          clipBehavior: Clip.antiAlias,
                          child: InkWell(
                            onTap: () => app.playQueueIndex(index),
                            child: Container(
                              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 7),
                              decoration: BoxDecoration(
                                color: isCurrent ? fade(accent, 0.10) : fade(Colors.white, 0.035),
                                borderRadius: BorderRadius.circular(14),
                                border: Border.all(
                                  color: isCurrent ? fade(accent, 0.4) : AppColors.line,
                                ),
                              ),
                              child: Row(
                                children: [
                                  ReorderableDragStartListener(
                                    index: index,
                                    child: const Padding(
                                      padding: EdgeInsets.symmetric(horizontal: 4),
                                      child: Icon(
                                        Icons.drag_indicator_rounded,
                                        size: 20,
                                        color: AppColors.muted,
                                      ),
                                    ),
                                  ),
                                  const SizedBox(width: 4),
                                  if (isCurrent)
                                    Padding(
                                      padding: const EdgeInsets.only(right: 6),
                                      child: Icon(
                                        app.playing ? Icons.graphic_eq_rounded : Icons.pause_rounded,
                                        size: 16,
                                        color: accent,
                                      ),
                                    )
                                  else
                                    SizedBox(
                                      width: 26,
                                      child: Text(
                                        '${index + 1}',
                                        style: const TextStyle(
                                          fontSize: 11.5,
                                          color: AppColors.muted,
                                        ),
                                      ),
                                    ),
                                  CoverArt(song: song, size: 40, radius: 9),
                                  const SizedBox(width: 10),
                                  Expanded(
                                    child: Column(
                                      crossAxisAlignment: CrossAxisAlignment.start,
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Text(
                                          song.title,
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: TextStyle(
                                            fontSize: 13.5,
                                            fontWeight: FontWeight.w700,
                                            color: isCurrent ? accent : AppColors.text,
                                          ),
                                        ),
                                        const SizedBox(height: 2),
                                        Text(
                                          '${song.source.shortLabel} · ${song.artist}',
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: const TextStyle(
                                            fontSize: 11.2,
                                            color: AppColors.muted,
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),
                                  Text(
                                    fmtDuration(song.duration),
                                    style: const TextStyle(
                                      fontSize: 10.5,
                                      color: AppColors.muted,
                                    ),
                                  ),
                                  IconButton(
                                    visualDensity: VisualDensity.compact,
                                    tooltip: '移出队列',
                                    onPressed: isCurrent
                                        ? null
                                        : () => app.removeFromQueue(index),
                                    icon: Icon(
                                      Icons.close_rounded,
                                      size: 18,
                                      color: isCurrent
                                          ? fade(AppColors.muted, 0.3)
                                          : AppColors.muted,
                                    ),
                                  ),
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
      ),
    );
  }
}