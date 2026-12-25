import 'package:flutter/material.dart';

import '../core/app_state.dart';
import '../screens/now_playing_page.dart';
import '../theme.dart';
import 'common.dart';

/// 底部迷你播放条：封面、歌名、播放/暂停、下一首，顶部有实时进度线。
class MiniPlayer extends StatelessWidget {
  const MiniPlayer({super.key});

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final song = app.current;
    if (song == null) return const SizedBox.shrink();
    final accent = app.accentColor;

    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 4, 12, 6),
      child: Material(
        color: Colors.transparent,
        borderRadius: BorderRadius.circular(20),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: () => Navigator.of(context).push(fadeSlideRoute(const NowPlayingPage())),
          child: Container(
            height: 64,
            decoration: glassBox(accent: accent, radius: 20, solid: true, shadow: true),
            child: Column(
              children: [
                ValueListenableBuilder<Duration>(
                  valueListenable: app.positionNotifier,
                  builder: (_, pos, __) {
                    final total = app.duration.inMilliseconds;
                    final value = total > 0
                        ? (pos.inMilliseconds / total).clamp(0.0, 1.0).toDouble()
                        : 0.0;
                    return SizedBox(
                      height: 2.4,
                      child: LinearProgressIndicator(
                        value: value,
                        minHeight: 2.4,
                        backgroundColor: Colors.transparent,
                        color: accent,
                      ),
                    );
                  },
                ),
                Expanded(
                  child: Padding(
                    padding: const EdgeInsets.fromLTRB(8, 0, 4, 0),
                    child: Row(
                      children: [
                        InkWell(
                          borderRadius: BorderRadius.circular(12),
                          onTap: () => Navigator.of(context)
                              .push(fadeSlideRoute(const NowPlayingPage())),
                          child: CoverArt(song: song, size: 44, radius: 11),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            mainAxisAlignment: MainAxisAlignment.center,
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                song.title,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(
                                  fontSize: 13.5,
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                              const SizedBox(height: 2),
                              Row(
                                children: [
                                  SourcePill(song.source, mini: true),
                                  const SizedBox(width: 5),
                                  Expanded(
                                    child: Text(
                                      song.artist,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: const TextStyle(
                                        fontSize: 11.2,
                                        color: AppColors.muted,
                                      ),
                                    ),
                                  ),
                                ],
                              ),
                            ],
                          ),
                        ),
                        if (app.loading)
                          const Padding(
                            padding: EdgeInsets.symmetric(horizontal: 12),
                            child: SizedBox(
                              width: 20,
                              height: 20,
                              child: CircularProgressIndicator(strokeWidth: 2),
                            ),
                          )
                        else
                          IconButton(
                            tooltip: app.playing ? '暂停' : '播放',
                            onPressed: app.togglePlay,
                            icon: Icon(
                              app.playing
                                  ? Icons.pause_rounded
                                  : (app.loadError != null
                                      ? Icons.refresh_rounded
                                      : Icons.play_arrow_rounded),
                              size: 28,
                              color: app.loadError != null ? AppColors.amber : accent,
                            ),
                          ),
                        IconButton(
                          tooltip: '下一首',
                          onPressed: () => app.next(),
                          icon: const Icon(
                            Icons.skip_next_rounded,
                            size: 26,
                            color: AppColors.text,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}