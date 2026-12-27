import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/http_transport_common.dart';
import 'package:mvplayer/core/http_ua.dart';

void main() {
  group('全局 UA 覆盖（修复网易云封面 403）', () {
    test('覆盖后 HttpClient 使用桌面浏览器 UA，而不是 Dart 默认 UA', () {
      final overrides = BrowserUaHttpOverrides();
      final client = overrides.createHttpClient(null);
      addTearDown(client.close);
      expect(client.userAgent, kDesktopUserAgent);
      expect(client.userAgent, contains('Mozilla/5.0'));
      expect(client.userAgent, isNot(contains('Dart')));
    });

    test('桌面 UA 常量与各平台 UA 约定一致', () {
      expect(kDesktopUserAgent, contains('Chrome/'));
      expect(kDesktopUserAgent, contains('Windows NT 10.0'));
    });
  });
}
