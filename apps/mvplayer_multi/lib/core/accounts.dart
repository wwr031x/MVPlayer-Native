import 'dart:typed_data';

import 'models.dart';

/// 用户主动在设置里导入的账号登录态。
/// Cookie 只保存在当前设备的应用私有存储里，不会写入安装包、日志或任何上传通道。
class PlatformAccount {
  final MusicSource source;
  final String cookie;
  final String uid;
  final String nickname;
  final String avatarUrl;
  final String note;

  const PlatformAccount({
    required this.source,
    required this.cookie,
    this.uid = '',
    this.nickname = '',
    this.avatarUrl = '',
    this.note = '',
  });

  bool get loggedIn => cookie.trim().isNotEmpty;
  String get displayName => nickname.trim().isNotEmpty ? nickname.trim() : source.label;

  PlatformAccount copyWith({
    String? cookie,
    String? uid,
    String? nickname,
    String? avatarUrl,
    String? note,
  }) {
    return PlatformAccount(
      source: source,
      cookie: cookie ?? this.cookie,
      uid: uid ?? this.uid,
      nickname: nickname ?? this.nickname,
      avatarUrl: avatarUrl ?? this.avatarUrl,
      note: note ?? this.note,
    );
  }

  Map<String, dynamic> toJson() => {
        'source': source.name,
        'cookie': cookie,
        'uid': uid,
        'nickname': nickname,
        'avatarUrl': avatarUrl,
        'note': note,
      };

  factory PlatformAccount.fromJson(Map<String, dynamic> json) {
    return PlatformAccount(
      source: MusicSourceX.fromStorage(json['source'] as String?),
      cookie: '${json['cookie'] ?? ''}',
      uid: '${json['uid'] ?? ''}',
      nickname: '${json['nickname'] ?? ''}',
      avatarUrl: '${json['avatarUrl'] ?? ''}',
      note: '${json['note'] ?? ''}',
    );
  }
}

class AuthException implements Exception {
  final String message;
  const AuthException(this.message);
  @override
  String toString() => message;
}

/// 登录方式枚举：用于界面提示哪些平台支持扫码、哪些需要粘贴 Cookie。
enum LoginMethod { qr, cookie }

enum QrPhase { waiting, scanned, confirmed, expired, failed }

class QrLoginChallenge {
  final MusicSource source;
  final String key;
  final String qrData;

  /// 服务端直接下发的二维码图片（QQ 扫码的 key 只存在于图片里，无法用字符串重画）。
  /// 有值时登录页优先展示图片，否则用 [qrData] 本地生成二维码。
  final Uint8List? qrPng;
  final String hint;
  final Map<String, String> context;

  const QrLoginChallenge({
    required this.source,
    required this.key,
    required this.qrData,
    this.qrPng,
    this.hint = '请使用对应手机 App 扫码',
    this.context = const {},
  });
}

class QrPollResult {
  final QrPhase phase;
  final PlatformAccount? account;
  final String message;

  const QrPollResult(this.phase, {this.account, this.message = ''});
}

// ---------------------------------------------------------------------------
// Cookie 字符串与 Set-Cookie 响应头工具
// ---------------------------------------------------------------------------

/// 统一处理用户从浏览器复制出来的 Cookie：
/// - 去掉误带的 `Cookie:` 前缀
/// - 把换行拆成多条 cookie
/// - 去掉首尾空白和多余分号
String normalizeCookieInput(String raw) {
  var s = raw.trim();
  s = s.replaceFirst(RegExp(r'^cookie\s*:\s*', caseSensitive: false), '');
  s = s.replaceAll('\r', ';').replaceAll('\n', ';');
  final parts = <String>[];
  for (final piece in s.split(';')) {
    final t = piece.trim();
    if (t.isEmpty) continue;
    final eq = t.indexOf('=');
    if (eq <= 0) continue;
    parts.add('${t.substring(0, eq).trim()}=${t.substring(eq + 1).trim()}');
  }
  return parts.join('; ');
}

Map<String, String> parseCookieMap(String? cookie) {
  final out = <String, String>{};
  if (cookie == null || cookie.isEmpty) return out;
  for (final part in cookie.split(';')) {
    final t = part.trim();
    final eq = t.indexOf('=');
    if (eq <= 0) continue;
    out[t.substring(0, eq).trim()] = t.substring(eq + 1).trim();
  }
  return out;
}

String cookieValue(String? cookie, List<String> names) {
  final map = parseCookieMap(cookie);
  final lowerNames = names.map((e) => e.toLowerCase()).toSet();
  for (final entry in map.entries) {
    if (lowerNames.contains(entry.key.toLowerCase())) return entry.value;
  }
  return '';
}

/// 把 HTTP 响应的多条 Set-Cookie 合并进一个 cookie 字典。
/// 仅保留 name=value；忽略 Path/Expires 等属性；Max-Age=0 时移除该键。
void mergeSetCookies(Map<String, String> jar, List<String> setCookies) {
  for (final raw in setCookies) {
    final first = raw.split(';').first.trim();
    final eq = first.indexOf('=');
    if (eq <= 0) continue;
    final name = first.substring(0, eq).trim();
    final value = first.substring(eq + 1).trim();
    if (name.isEmpty) continue;
    final lower = raw.toLowerCase();
    final expired = lower.contains('max-age=0') ||
        RegExp(r'max-age=-\d+').hasMatch(lower) ||
        lower.contains('expires=thu, 01 jan 1970');
    if (value.isEmpty || expired) {
      jar.removeWhere((k, _) => k.toLowerCase() == name.toLowerCase());
    } else {
      jar[name] = value;
    }
  }
}

String cookieMapToString(Map<String, String> jar) =>
    jar.entries.map((e) => '${e.key}=${e.value}').join('; ');

/// 合并旧 cookie 与新 cookie 字典（新值优先）。
String mergeCookieStrings(String oldCookie, Map<String, String> incoming) {
  if (incoming.isEmpty) return oldCookie;
  final jar = parseCookieMap(oldCookie);
  jar.addAll(incoming);
  return cookieMapToString(jar);
}

/// 从 Set-Cookie 响应头中只挑选需要持久化的登录字段，避免把服务端临时埋点带进账号存储。
Map<String, String> extractCookieJar(Iterable<String> setCookies) {
  final jar = <String, String>{};
  mergeSetCookies(jar, setCookies.toList());
  return jar;
}