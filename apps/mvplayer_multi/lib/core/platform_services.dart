import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

/// 跨平台原生能力抽象（macOS 走 MethodChannel；其它平台缺失插件时自动降级为无操作，
/// 不影响 Android / iOS 既有功能）。
class SystemInfoData {
  final String osVersion;
  final String model;
  final String arch;
  final double memoryMb;

  const SystemInfoData({
    this.osVersion = '',
    this.model = '',
    this.arch = '',
    this.memoryMb = 0,
  });

  factory SystemInfoData.fromMap(Map<dynamic, dynamic>? m) => SystemInfoData(
        osVersion: '${m?['osVersion'] ?? ''}',
        model: '${m?['model'] ?? ''}',
        arch: '${m?['arch'] ?? ''}',
        memoryMb: (m?['memoryMb'] as num?)?.toDouble() ?? 0,
      );
}

class AudioDeviceInfo {
  final String id;
  final String name;
  final bool isDefault;

  const AudioDeviceInfo({required this.id, required this.name, this.isDefault = false});

  factory AudioDeviceInfo.fromMap(Map<dynamic, dynamic> m) => AudioDeviceInfo(
        id: '${m['id'] ?? ''}',
        name: '${m['name'] ?? ''}',
        isDefault: m['isDefault'] == true,
      );
}

class DesktopLyricState {
  final bool visible;
  final String text;
  final String translation;
  final int accentArgb;
  final double fontPx;

  const DesktopLyricState({
    required this.visible,
    this.text = '',
    this.translation = '',
    this.accentArgb = 0xFF00F5D4,
    this.fontPx = 30,
  });
}

class PlatformEvent {
  final String type; // wake / sleep / deviceChanged / fullscreen
  final dynamic data;

  const PlatformEvent(this.type, [this.data]);
}

class PlatformServices {
  PlatformServices._();
  static final PlatformServices instance = PlatformServices._();

  static const MethodChannel _channel = MethodChannel('com.mvplayer/platform');
  static const EventChannel _eventChannel = EventChannel('com.mvplayer/platform_events');

  StreamSubscription<dynamic>? _eventSub;
  StreamController<PlatformEvent>? _eventController;

  /// 当前是否全屏（原生窗口进入/退出全屏时通过事件校准）。
  final ValueNotifier<bool> fullscreen = ValueNotifier<bool>(false);

  bool get _supported => !kIsWeb && defaultTargetPlatform == TargetPlatform.macOS;

  /// 当前平台是否对接了原生平台通道（macOS）。
  bool get isSupported => _supported;

  /// 是否提供原生桌面歌词窗口（macOS NSPanel）。
  bool get supportsDesktopLyric => _supported;

  Stream<PlatformEvent> get events {
    _eventController ??= StreamController<PlatformEvent>.broadcast();
    return _eventController!.stream;
  }

  /// 开始监听原生事件（仅在 macOS 上真正订阅；重复调用安全）。
  void attach() {
    if (!_supported || _eventSub != null) return;
    _eventController ??= StreamController<PlatformEvent>.broadcast();
    try {
      _eventSub = _eventChannel.receiveBroadcastStream().listen((raw) {
        if (raw is Map) {
          final type = '${raw['event'] ?? ''}';
          final data = raw['data'];
          if (type == 'fullscreen' && data is bool) {
            fullscreen.value = data;
          }
          if (type.isNotEmpty) _eventController?.add(PlatformEvent(type, data));
        }
      }, onError: (_) {}, cancelOnError: false);
    } catch (_) {
      // 测试或非 macOS 环境无原生事件通道。
    }
  }

  Future<T?> _invoke<T>(String method, [dynamic arguments]) async {
    if (!_supported) return null;
    try {
      return await _channel.invokeMethod<T>(method, arguments);
    } on MissingPluginException {
      return null;
    } on PlatformException {
      return null;
    } catch (_) {
      return null;
    }
  }

  Future<bool> toggleFullscreen() async {
    final r = await _invoke<bool>('toggleFullscreen');
    if (r != null) fullscreen.value = r;
    return fullscreen.value;
  }

  Future<bool> setFullscreen(bool value) async {
    final r = await _invoke<bool>('setFullscreen', {'value': value});
    if (r != null) fullscreen.value = r;
    return fullscreen.value;
  }

  Future<void> setWindowTitle(String title) async {
    await _invoke<void>('setWindowTitle', {'title': title});
  }

  Future<void> setMinSize(double width, double height) async {
    await _invoke<void>('setMinSize', {'width': width, 'height': height});
  }

  Future<SystemInfoData> systemInfo() async {
    final r = await _invoke<Map<dynamic, dynamic>>('getSystemInfo');
    return SystemInfoData.fromMap(r);
  }

  Future<List<AudioDeviceInfo>> audioDevices() async {
    final r = await _invoke<List<dynamic>>('listAudioDevices');
    if (r == null) return const [];
    return r
        .whereType<Map>()
        .map(AudioDeviceInfo.fromMap)
        .where((e) => e.id.isNotEmpty)
        .toList();
  }

  Future<bool> setAudioDevice(String id) async {
    final r = await _invoke<bool>('setAudioDevice', {'id': id});
    return r ?? false;
  }

  Future<bool> openPath(String path) async {
    final r = await _invoke<bool>('openPath', {'path': path});
    return r ?? false;
  }

  Future<bool> openUrl(String url) async {
    final r = await _invoke<bool>('openUrl', {'url': url});
    return r ?? false;
  }

  Future<void> setDesktopLyric(DesktopLyricState state) async {
    await _invoke<void>('setDesktopLyric', {
      'visible': state.visible,
      'text': state.text,
      'translation': state.translation,
      'accentArgb': state.accentArgb,
      'fontPx': state.fontPx,
    });
  }

  Future<void> quitApp() async {
    await _invoke<void>('quitApp');
  }

  /// 启用/停用系统媒体键（macOS MPRemoteCommandCenter 的播放/暂停/切歌命令）。
  Future<void> setMediaKeysEnabled(bool enabled) async {
    await _invoke<void>('setMediaKeys', {'enabled': enabled});
  }

  Future<double> memoryMb() async {
    final r = await _invoke<double>('memoryMb');
    return r ?? 0;
  }

  void dispose() {
    _eventSub?.cancel();
    _eventSub = null;
  }
}