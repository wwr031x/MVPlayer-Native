import 'package:audio_service/audio_service.dart';

/// AppState 与系统媒体服务之间的命令桥。
///
/// 播放器状态由 AppState 持有；系统通知栏 / 锁屏 / 耳机按键发来的
/// 播放、暂停、上一首、下一首、停止与拖动命令都通过这里回传。
class PlaybackBridge {
  Future<void> Function()? play;
  Future<void> Function()? pause;
  Future<void> Function()? stop;
  Future<void> Function()? next;
  Future<void> Function()? previous;
  Future<void> Function(Duration position)? seek;
}

/// 系统媒体会话处理器：把 Android 媒体通知 / 锁屏与 iOS 控制中心事件
/// 转发给 AppState，并承载当前媒体元数据与播放进度。
class MvAudioHandler extends BaseAudioHandler {
  MvAudioHandler(this.bridge);

  final PlaybackBridge bridge;

  @override
  Future<void> play() async => bridge.play?.call();

  @override
  Future<void> pause() async => bridge.pause?.call();

  @override
  Future<void> stop() async => bridge.stop?.call();

  @override
  Future<void> skipToNext() async => bridge.next?.call();

  @override
  Future<void> skipToPrevious() async => bridge.previous?.call();

  @override
  Future<void> seek(Duration position) async => bridge.seek?.call(position);
}

/// 初始化后台音频服务。桌面预览 / 测试环境不支持时静默降级为前台播放。
Future<MvAudioHandler?> initPlaybackService(PlaybackBridge bridge) async {
  try {
    return await AudioService.init<MvAudioHandler>(
      builder: () => MvAudioHandler(bridge),
      config: const AudioServiceConfig(
        androidNotificationChannelId: 'com.mvplayer.mvplayer.audio',
        androidNotificationChannelName: 'MVPlayer 正在播放',
        androidNotificationChannelDescription: '后台播放、锁屏与耳机线控',
        androidNotificationOngoing: true,
        androidStopForegroundOnPause: true,
      ),
    );
  } catch (_) {
    return null;
  }
}