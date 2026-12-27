import 'dart:io';

import 'http_transport_common.dart';

/// 让 `dart:io` 发起的一切请求（尤其是 Flutter `Image.network` 的封面图）
/// 带上桌面浏览器 UA。
///
/// 背景：网易云封面 CDN（`p*.music.126.net`）对 dart:io 默认的
/// `Dart/x.y (dart:io)` UA 直接返回 **403**（实测同一 URL：不带 UA 200 / Dart UA 403），
/// 而 `Image.network` 用的正是默认 UA，于是网易云封面在 Android、macOS 上全部空白。
/// 进程入口设置一次 [BrowserUaHttpOverrides]，界面层所有 `Image.network` 立即恢复正常。
class BrowserUaHttpOverrides extends HttpOverrides {
  @override
  HttpClient createHttpClient(SecurityContext? context) =>
      super.createHttpClient(context)..userAgent = kDesktopUserAgent;
}
