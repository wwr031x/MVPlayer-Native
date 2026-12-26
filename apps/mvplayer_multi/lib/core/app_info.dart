import 'dart:io';

import 'package:flutter/foundation.dart' show kIsWeb, defaultTargetPlatform, TargetPlatform;
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

/// 跨端应用版本信息（0.6.0 起 macOS 端与 Windows v1.0.7 功能对齐）。
const String kAppVersion = '0.6.0';
const int kAppBuild = 6;
const String kAppVersionLabel = '0.6.0（build 6）';
const String kAppProduct = 'MVPlayer Native';
const String kAppTagline = '四个平台汇成一张歌单';
const String kGithubRepo = 'wwr031x/MVPlayer-Native';

/// 是否处于 macOS 桌面端。
bool get isMacOSClient =>
    !kIsWeb && defaultTargetPlatform == TargetPlatform.macOS;

/// 应用私有数据目录：Application Support/MVPlayer（歌词缓存、插件清单导出、日志、自建配置）。
/// 测试或平台不支持 path_provider 时返回 null，调用方需降级处理。
Future<Directory?> appDataDirectory() async {
  try {
    final support = await getApplicationSupportDirectory();
    final dir = Directory(p.join(support.path, 'MVPlayer'));
    if (!await dir.exists()) await dir.create(recursive: true);
    return dir;
  } catch (_) {
    return null;
  }
}

/// 读取数据目录路径（不可用时返回空字符串）。
Future<String> appDataDirPath() async => (await appDataDirectory())?.path ?? '';

/// 粗略估算目录占用字节数（用于设置页缓存大小展示）。
Future<int> directorySizeBytes(String path) async {
  if (path.isEmpty) return 0;
  try {
    final dir = Directory(path);
    if (!await dir.exists()) return 0;
    var total = 0;
    await for (final entity in dir.list(recursive: true, followLinks: false)) {
      if (entity is File) {
        try {
          total += await entity.length();
        } catch (_) {}
      }
    }
    return total;
  } catch (_) {
    return 0;
  }
}

String formatBytes(int bytes) {
  if (bytes < 1024) return '$bytes B';
  if (bytes < 1024 * 1024) return '${(bytes / 1024).toStringAsFixed(1)} KB';
  if (bytes < 1024 * 1024 * 1024) {
    return '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB';
  }
  return '${(bytes / (1024 * 1024 * 1024)).toStringAsFixed(2)} GB';
}
