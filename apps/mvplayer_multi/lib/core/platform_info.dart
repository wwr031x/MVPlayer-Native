import 'package:flutter/foundation.dart';

/// 当前运行平台信息（基于 Flutter 的 defaultTargetPlatform，Web 预览单独区分）。
const bool kIsWebPreview = kIsWeb;
final bool kIsAndroidClient = !kIsWeb && defaultTargetPlatform == TargetPlatform.android;
final bool kIsIOSClient = !kIsWeb && defaultTargetPlatform == TargetPlatform.iOS;
final bool kIsMacOSClient = !kIsWeb && defaultTargetPlatform == TargetPlatform.macOS;

String get kPlatformLabel {
  if (kIsWeb) return 'Web 预览';
  switch (defaultTargetPlatform) {
    case TargetPlatform.android:
      return 'Android';
    case TargetPlatform.iOS:
      return 'iOS';
    case TargetPlatform.macOS:
      return 'macOS';
    case TargetPlatform.windows:
      return 'Windows';
    case TargetPlatform.linux:
      return 'Linux';
    case TargetPlatform.fuchsia:
      return 'Fuchsia';
  }
}

String get kTargetBadge {
  if (kIsWeb) return '跨端预览版';
  if (kIsAndroidClient) return 'Android 预览版';
  if (kIsIOSClient) return 'iOS 预览版';
  if (kIsMacOSClient) return 'macOS 预览版';
  return '跨端预览版';
}