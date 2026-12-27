import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';

import 'core/app_info.dart';
import 'core/app_state.dart';
import 'core/http_ua.dart';
import 'core/platform_services.dart';
import 'core/playback_service.dart';
import 'core/ui_scale.dart';
import 'screens/home_shell.dart';
import 'theme.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  // 全局把 dart:io 的 UA 换成桌面浏览器 UA：网易云封面 CDN 对 `Dart/... (dart:io)`
  // 直接 403，而 `Image.network` 正是用它，导致封面全部空白（详见 core/http_ua.dart）。
  HttpOverrides.global = BrowserUaHttpOverrides();
  unawaited(PlatformServices.instance.setWindowTitle(kAppProduct));
  unawaited(PlatformServices.instance.setMinSize(960, 640));
  final bridge = PlaybackBridge();
  final handler = await initPlaybackService(bridge);
  final state = AppState(playbackBridge: bridge, audioHandler: handler);
  await state.init();
  runApp(MvPlayerApp(state: state));
}

class MvPlayerApp extends StatefulWidget {
  final AppState? state;

  const MvPlayerApp({super.key, this.state});

  @override
  State<MvPlayerApp> createState() => _MvPlayerAppState();
}

class _MvPlayerAppState extends State<MvPlayerApp> {
  late final AppState _state;
  late final bool _ownsState;

  @override
  void initState() {
    super.initState();
    _ownsState = widget.state == null;
    _state = widget.state ?? AppState();
    if (!_state.initialized) {
      unawaited(_state.init());
    }
  }

  @override
  void dispose() {
    if (_ownsState) _state.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AppScope(
      state: _state,
      child: MaterialApp(
        title: kAppProduct,
        debugShowCheckedModeBanner: false,
        theme: buildAppTheme(),
        scaffoldMessengerKey: _state.messengerKey,
        builder: (context, child) {
          final app = AppScope.of(context);
          // 对齐 Windows v1.0.7「整窗等比缩放」：窗口改变大小时布局、图标、字号同比例。
          // macOS 端启用；移动端仍走屏幕自适应，避免整屏被压小。
          return WindowScaledSurface(
            fontScale: app.fontScale,
            enabled: windowScaleSupported,
            child: child ?? const SizedBox.shrink(),
          );
        },
        home: const HomeShell(),
      ),
    );
  }
}
