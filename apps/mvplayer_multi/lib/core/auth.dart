import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'http_transport.dart';
// 条件导出在测试编译里不会带出 HttpResult，需显式从桩库引入。
// ignore: unnecessary_import
import 'http_transport_stub.dart' show HttpResult;
import 'accounts.dart';
import 'models.dart';
import 'netease_crypto.dart';
import 'qishui_api.dart';

/// 可注入的 HTTP 客户端：生产环境直接走系统网络，测试时可替换为本地假响应。
class AuthHttpClient {
  const AuthHttpClient();

  Future<HttpResult> get(
    String url, {
    Map<String, String>? headers,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) =>
      httpGet(
        url,
        headers: headers,
        timeout: timeout,
        followRedirects: followRedirects,
        maxBytes: maxBytes,
      );

  Future<HttpResult> post(
    String url, {
    Map<String, String>? headers,
    String? body,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) =>
      httpPost(
        url,
        headers: headers,
        body: body,
        timeout: timeout,
        followRedirects: followRedirects,
        maxBytes: maxBytes,
      );
}

/// 每个平台的登录入口。所有登录最终都要拿到能被取流接口复用的 Cookie。
abstract class PlatformAuth {
  MusicSource get source;
  bool get supportsQr;
  String get cookieUrl;
  String get cookieHelp;

  Future<PlatformAccount> loginByCookie(String cookie);
  Future<QrLoginChallenge> createQrChallenge();
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge);
}

class AuthProviderRegistry {
  AuthProviderRegistry._();

  static final Map<MusicSource, PlatformAuth> _providers = {
    MusicSource.netease: NeteaseAuth(),
    MusicSource.qq: QQAuth(),
    MusicSource.kugou: KugouAuth(),
    MusicSource.qishui: QishuiAuth(),
  };

  static PlatformAuth of(MusicSource source) => _providers[source]!;
  static bool supports(MusicSource source) => _providers.containsKey(source);
}

Map<String, dynamic> _map(Object? v) =>
    v is Map ? v.map((k, val) => MapEntry('$k', val)) : <String, dynamic>{};

Map<String, dynamic> _tryJsonMap(String text) {
  try {
    final decoded = jsonDecode(text);
    return _map(decoded);
  } catch (_) {
    return <String, dynamic>{};
  }
}

const Set<String> _cookieAttributeNames = {
  'path',
  'domain',
  'expires',
  'max-age',
  'httponly',
  'secure',
  'samesite',
  'priority',
  'partitioned',
};

/// 把一段普通 Cookie 字符串（`a=1; b=2`）或单条 Set-Cookie 合并进 jar，跳过 Path / Domain 等属性。
void _mergeCookiePairs(Map<String, String> jar, String raw) {
  if (raw.trim().isEmpty) return;
  for (final piece in raw.split(';')) {
    final t = piece.trim();
    final eq = t.indexOf('=');
    if (eq <= 0) continue;
    final name = t.substring(0, eq).trim();
    if (name.isEmpty) continue;
    if (_cookieAttributeNames.contains(name.toLowerCase())) continue;
    final value = t.substring(eq + 1).trim();
    if (value.isEmpty) {
      jar.removeWhere((k, _) => k.toLowerCase() == name.toLowerCase());
    } else {
      jar[name] = value;
    }
  }
}

Uint8List? _decodeDataUrlImage(Object? raw) {
  final s = '${raw ?? ''}'.trim();
  if (!s.startsWith('data:image/')) return null;
  final comma = s.indexOf(',');
  if (comma < 0) return null;
  try {
    final bytes = base64Decode(s.substring(comma + 1).trim());
    if (bytes.isEmpty) return null;
    return Uint8List.fromList(bytes);
  } catch (_) {
    return null;
  }
}

/// 带 Cookie 会话的手动重定向请求：每一跳都收集 Set-Cookie 并在下一跳带上。
/// 多步登录（QQ 互联 OAuth、汽水 redirect_url 收会话）依赖这个行为。
class _JarFlowResult {
  final HttpResult response;
  final String finalUrl;
  final List<String> chain;
  const _JarFlowResult(this.response, this.finalUrl, this.chain);
}

Future<_JarFlowResult> _followWithJar(
  AuthHttpClient http,
  String startUrl,
  Map<String, String> jar, {
  Map<String, String> headers = const {},
  Duration timeout = const Duration(seconds: 12),
  int maxHops = 10,
}) async {
  var url = startUrl;
  final chain = <String>[url];
  HttpResult last = const HttpResult(
    statusCode: 0,
    location: null,
    contentType: '',
    bytes: [],
    text: '',
  );
  for (var hop = 0; hop <= maxHops; hop++) {
    final h = Map<String, String>.from(headers);
    final cookie = cookieMapToString(jar);
    if (cookie.isNotEmpty) {
      final existing = h['Cookie'] ?? h['cookie'] ?? '';
      h['Cookie'] = existing.isEmpty ? cookie : '$existing; $cookie';
    }
    final res = await http.get(
      url,
      headers: h.isEmpty ? null : h,
      timeout: timeout,
      followRedirects: false,
    );
    last = res;
    mergeSetCookies(jar, res.setCookies);
    final location = (res.location ?? '').trim();
    if (res.statusCode >= 300 &&
        res.statusCode < 400 &&
        location.isNotEmpty &&
        hop < maxHops) {
      final normalized = location.replaceAll('&amp;', '&');
      String next;
      try {
        next = Uri.parse(url).resolve(normalized).toString();
      } catch (_) {
        break;
      }
      if (next == url || chain.contains(next)) break;
      url = next;
      chain.add(url);
      continue;
    }
    return _JarFlowResult(res, url, List<String>.unmodifiable(chain));
  }
  return _JarFlowResult(last, url, List<String>.unmodifiable(chain));
}

String _extractQueryParamFromUrls(Iterable<String> urls, String key) {
  for (final raw in urls) {
    try {
      final uri = Uri.parse(raw.replaceAll('&amp;', '&'));
      final v = uri.queryParameters[key];
      if (v != null && v.trim().isNotEmpty) return v.trim();
    } catch (_) {}
  }
  return '';
}

// ---------------------------------------------------------------------------
// 网易云
// ---------------------------------------------------------------------------

class NeteaseAuth implements PlatformAuth {
  final AuthHttpClient _http;
  NeteaseAuth({AuthHttpClient? http}) : _http = http ?? const AuthHttpClient();

  static const String _base = 'https://music.163.com';
  static const Map<String, String> _headers = {
    'User-Agent': kDesktopUserAgent,
    'Referer': 'https://music.163.com/',
    'Origin': 'https://music.163.com',
  };

  @override
  MusicSource get source => MusicSource.netease;

  @override
  bool get supportsQr => true;

  @override
  String get cookieUrl => 'https://music.163.com/';

  @override
  String get cookieHelp =>
      '在浏览器打开 music.163.com 并保持登录，按 F12 → Network → 刷新页面 → 任选一条 music.163.com 请求，复制 Request Headers 里的完整 Cookie（至少包含 MUSIC_U）。';

  @override
  Future<PlatformAccount> loginByCookie(String cookie) async {
    final normalized = normalizeCookieInput(cookie);
    if (normalized.isEmpty) throw const AuthException('请先粘贴 Cookie');
    final res = await _http.get(
      '$_base/api/nuser/account/get',
      headers: {..._headers, 'Cookie': normalized},
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw AuthException('网易云账号校验返回 ${res.statusCode}');
    }
    final root = _tryJsonMap(res.text);
    final profile = _map(root['profile']);
    final account = _map(root['account']);
    if (profile.isEmpty && account.isEmpty) {
      throw const AuthException('网易云 Cookie 无效或已过期，请重新获取包含 MUSIC_U 的完整 Cookie');
    }
    final uid = '${profile['userId'] ?? account['id'] ?? account['userId'] ?? ''}';
    final nickname = '${profile['nickname'] ?? account['userName'] ?? '网易云用户'}';
    final avatar = '${profile['avatarUrl'] ?? ''}';
    final jar = extractCookieJar(res.setCookies);
    final merged = mergeCookieStrings(normalized, jar);
    return PlatformAccount(
      source: source,
      cookie: merged,
      uid: uid,
      nickname: nickname,
      avatarUrl: avatar,
      note: '网易云音乐',
    );
  }

  final Map<String, Map<String, String>> _qrJars = {};
  final Map<String, String> _qrChannels = {};

  /// 网易云风控码：账号或网络级限制，继续扫码只会加重，必须改用 Cookie 登录。
  /// 800 过期 / 801 等待 / 802 已扫待确认 / 803 成功 之外的都是异常码。
  static String? _riskHintFor(int code) {
    switch (code) {
      case 8821:
        return '网易云提示当前网络或账号触发风控（8821），已停止扫码。'
            '请先在手机网易云正常登录，再改用「粘贴 Cookie」登录；24 小时后再尝试扫码。';
      case 8810:
      case -462:
        return '网易云要求安全验证（code=$code），请改用「粘贴 Cookie」登录'
            '（复制浏览器中带 MUSIC_U 的 Cookie）。';
      default:
        return null;
    }
  }

  Map<String, String> get _formHeaders => {
        ..._headers,
        'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
      };

  String _weapiForm(Map<String, dynamic> payload) {
    final built = buildWeapiPayload(payload);
    return 'params=${Uri.encodeQueryComponent(built.params)}'
        '&encSecKey=${Uri.encodeQueryComponent(built.encSecKey)}';
  }

  QrLoginChallenge _challengeFor(String key, String channel) => QrLoginChallenge(
        source: source,
        key: key,
        qrData: 'https://music.163.com/login?codekey=$key',
        hint: '请使用网易云音乐 App 扫码，然后在手机上确认登录',
        context: {'channel': channel},
      );

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    // 通道 1：weapi（与官方网页 music.163.com 完全一致，不带伪造 IP，风控最宽）。
    try {
      final res = await _http.post(
        '$_base/weapi/login/qrcode/unikey',
        headers: _formHeaders,
        body: _weapiForm(const {'type': 1}),
        timeout: const Duration(seconds: 12),
      );
      if (res.statusCode == 200) {
        final root = _tryJsonMap(res.text);
        final code = (root['code'] as num?)?.toInt() ?? -1;
        final key = '${root['unikey'] ?? ''}'.trim();
        if (code == 200 && key.isNotEmpty) {
          final jar = _qrJars.putIfAbsent(key, () => <String, String>{});
          mergeSetCookies(jar, res.setCookies);
          _qrChannels[key] = 'weapi';
          return _challengeFor(key, 'weapi');
        }
        final risk = _riskHintFor(code);
        if (risk != null) throw AuthException(risk);
      }
    } on AuthException {
      rethrow;
    } catch (_) {
      // 网络波动继续走备用通道。
    }

    // 通道 2：interface / api（不再伪造 X-Real-IP，伪造 IP 是风控 8821 的常见诱因）。
    final hosts = ['https://interface.music.163.com', _base];
    Object? lastError;
    for (final host in hosts) {
      try {
        final res = await _http.post(
          '$host/api/login/qrcode/unikey',
          headers: _formHeaders,
          body: 'type=1',
          timeout: const Duration(seconds: 12),
        );
        if (res.statusCode != 200) {
          lastError = AuthException('网易云二维码接口返回 ${res.statusCode}');
          continue;
        }
        final root = _tryJsonMap(res.text);
        final code = (root['code'] as num?)?.toInt() ?? -1;
        final key = '${root['unikey'] ?? ''}'.trim();
        if (code == 200 && key.isNotEmpty) {
          final jar = _qrJars.putIfAbsent(key, () => <String, String>{});
          mergeSetCookies(jar, res.setCookies);
          _qrChannels[key] = 'api';
          return _challengeFor(key, 'api');
        }
        final risk = _riskHintFor(code);
        if (risk != null) throw AuthException(risk);
        lastError = AuthException(
            '取网易云二维码失败 code=$code ${root['message'] ?? ''}');
      } catch (e) {
        lastError = e;
      }
    }
    throw AuthException(lastError is AuthException
        ? lastError.message
        : '取网易云二维码失败，请检查网络后重试');
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    final jar = _qrJars.putIfAbsent(challenge.key, () => <String, String>{});
    // 轮询必须与取码走同一条通道，跨通道 sess 不通用会导致永远 801。
    final channel =
        _qrChannels[challenge.key] ?? challenge.context['channel'] ?? 'api';
    final useWeapi = channel == 'weapi';
    try {
      final jarCookie = cookieMapToString(jar);
      final res = await _http.post(
        useWeapi
            ? '$_base/weapi/login/qrcode/client/login'
            : '$_base/api/login/qrcode/client/login',
        headers: {
          ..._formHeaders,
          if (jarCookie.isNotEmpty) 'Cookie': jarCookie,
        },
        body: useWeapi
            ? _weapiForm({'key': challenge.key, 'type': 1})
            : 'key=${Uri.encodeQueryComponent(challenge.key)}&type=1',
        timeout: const Duration(seconds: 10),
      );
      mergeSetCookies(jar, res.setCookies);
      if (res.statusCode != 200) {
        return QrPollResult(QrPhase.waiting, message: '接口返回 ${res.statusCode}');
      }
      final root = _tryJsonMap(res.text);
      final code = (root['code'] as num?)?.toInt() ?? 0;
      final risk = _riskHintFor(code);
      if (risk != null) {
        _qrJars.remove(challenge.key);
        _qrChannels.remove(challenge.key);
        return QrPollResult(QrPhase.failed, message: risk);
      }
      if (code == 800) {
        _qrJars.remove(challenge.key);
        _qrChannels.remove(challenge.key);
        return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
      }
      if (code == 801) {
        return const QrPollResult(QrPhase.waiting, message: '等待扫码');
      }
      if (code == 802) {
        return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机上确认');
      }
      if (code == 803 || code == 200) {
        // 803 时服务端会把 MUSIC_U 种进 Set-Cookie；响应体里偶尔也直接带 cookie 字符串。
        final bodyCookie = '${root['cookie'] ?? ''}'.trim();
        if (bodyCookie.isNotEmpty) _mergeCookiePairs(jar, bodyCookie);
        final cookie = cookieMapToString(jar);
        if (cookie.isEmpty) {
          _qrJars.remove(challenge.key);
          _qrChannels.remove(challenge.key);
          return const QrPollResult(QrPhase.failed,
              message: '登录已确认，但没有拿到会话 Cookie，请改用粘贴 Cookie');
        }
        try {
          final account = await loginByCookie(cookie);
          _qrJars.remove(challenge.key);
          _qrChannels.remove(challenge.key);
          return QrPollResult(QrPhase.confirmed, account: account, message: '登录成功');
        } on AuthException catch (e) {
          _qrJars.remove(challenge.key);
          _qrChannels.remove(challenge.key);
          return QrPollResult(QrPhase.failed, message: e.message);
        }
      }
      return const QrPollResult(QrPhase.waiting, message: '等待扫码');
    } on AuthException catch (e) {
      return QrPollResult(QrPhase.failed, message: e.message);
    } catch (e) {
      return QrPollResult(QrPhase.waiting, message: '轮询网络波动：$e');
    }
  }
}

// ---------------------------------------------------------------------------
// QQ 音乐
// ---------------------------------------------------------------------------

/// QQ 扫码 `ptqrtoken = hash33(qrsig)`（与 QQ 网页 JS 同算法，31 位正整数）。
int qqPtqrtoken(String qrsig) {
  var e = 0;
  for (final code in qrsig.codeUnits) {
    e = (e + (e << 5) + code) & 0x7fffffff;
  }
  return e & 0x7fffffff;
}

class QqPtuiCb {
  final String code;
  final String jumpUrl;
  final String message;
  final String nickname;
  const QqPtuiCb({
    required this.code,
    required this.jumpUrl,
    required this.message,
    required this.nickname,
  });
}

final RegExp _qqPtuiCbRe = RegExp(
  r"ptuiCB\('(\d+)','(\d+)','([^']*)','(\d+)','([^']*)',\s*'([^']*)'\)",
);

/// 解析 QQ `ptqrlogin` 的 `ptuiCB('0','0','jump','0','登录成功','昵称')` 响应。
QqPtuiCb? parseQqPtuiCb(String body) {
  final m = _qqPtuiCbRe.firstMatch(body);
  if (m == null) return null;
  return QqPtuiCb(
    code: m.group(1) ?? '',
    jumpUrl: m.group(3) ?? '',
    message: m.group(5) ?? '',
    nickname: m.group(6) ?? '',
  );
}

class _QqQrSession {
  final String qrsig;
  final Map<String, String> jar;
  int httpFailStreak = 0;
  _QqQrSession(this.qrsig, this.jar);
}

class QQAuth implements PlatformAuth {
  final AuthHttpClient _http;
  QQAuth({AuthHttpClient? http}) : _http = http ?? const AuthHttpClient();

  static const String _musicU = 'https://u.y.qq.com/cgi-bin/musicu.fcg';
  static const String _ptAppId = '716027609';
  static const String _clientId = '100497308';
  static const String _u1 = 'https://graph.qq.com/oauth2.0/login_jump';
  static const String _ptReferer = 'https://xui.ptlogin2.qq.com/';

  @override
  MusicSource get source => MusicSource.qq;

  @override
  bool get supportsQr => true;

  @override
  String get cookieUrl => 'https://y.qq.com/';

  @override
  String get cookieHelp =>
      '在电脑浏览器打开 y.qq.com 并登录，按 F12 → Network → 刷新页面 → 任选一条 y.qq.com 请求，复制完整 Cookie（至少包含 uin 和 qm_keyst）。手机端建议直接用「扫码登录」（手机 QQ 扫码）。';

  @override
  Future<PlatformAccount> loginByCookie(String cookie) async {
    final normalized = normalizeCookieInput(cookie);
    if (normalized.isEmpty) throw const AuthException('请先粘贴 Cookie');
    final uid = _qqUin(normalized);
    final key = cookieValue(
      normalized,
      const ['qm_keyst', 'qqmusic_key', 'music_key', 'wxskey'],
    );
    if (uid.isEmpty || key.isEmpty) {
      throw const AuthException(
          'QQ Cookie 缺少 uin 或 qm_keyst：请从 y.qq.com 复制完整 Cookie 后再试');
    }
    final res = await _http.post(
      _musicU,
      headers: {
        'User-Agent': kDesktopUserAgent,
        'Referer': 'https://y.qq.com/',
        'Origin': 'https://y.qq.com',
        'Content-Type': 'application/json',
        'Cookie': normalized,
      },
      body:
          '{"comm":{"ct":24,"cv":0},"req":{"module":"music.UserInfo.userInfo","method":"GetLoginUserInfo","param":{}}}',
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw AuthException('QQ Cookie 校验接口返回 ${res.statusCode}');
    }
    final root = _tryJsonMap(res.text);
    final req = _map(root['req']);
    final reqCode = (req['code'] as num?)?.toInt() ?? -1;
    if (reqCode != 0) {
      throw AuthException(
          'QQ Cookie 无效或已过期（校验码 $reqCode），请重新从 y.qq.com 复制完整 Cookie');
    }
    final merged = mergeCookieStrings(normalized, extractCookieJar(res.setCookies));
    return PlatformAccount(
      source: source,
      cookie: merged,
      uid: uid,
      nickname: 'QQ $uid',
      avatarUrl: 'https://q.qlogo.cn/headimg_dl?dst_uin=$uid&spec=100',
      note: 'QQ 音乐',
    );
  }

  String _qqUin(String cookie) {
    final raw = cookieValue(cookie, const ['uin', 'qqmusic_uin', 'p_uin', 'wxuin']);
    return raw.replaceAll(RegExp(r'[^0-9]'), '');
  }

  final Map<String, _QqQrSession> _qrSessions = {};

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    try {
      final u1 = Uri.encodeQueryComponent(_u1);
      final t = DateTime.now().microsecondsSinceEpoch / 1000000.0;
      final url = 'https://ssl.ptlogin2.qq.com/ptqrshow?appid=$_ptAppId'
          '&e=2&l=M&s=3&d=72&v=4&t=$t&daid=383&pt_3rd_aid=$_clientId&u1=$u1';
      final res = await _http.get(
        url,
        headers: const {
          'Referer': _ptReferer,
          'Accept': 'image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8',
        },
        timeout: const Duration(seconds: 12),
      );
      if (res.statusCode != 200 || res.bytes.length < 100) {
        throw AuthException('QQ 取二维码失败（HTTP ${res.statusCode}）');
      }
      final jar = <String, String>{};
      mergeSetCookies(jar, res.setCookies);
      final qrsig = cookieValue(cookieMapToString(jar), const ['qrsig']);
      if (qrsig.isEmpty) {
        throw const AuthException('QQ 取二维码失败：响应未返回 qrsig');
      }
      final key = randomHex(16);
      _qrSessions[key] = _QqQrSession(qrsig, jar);
      return QrLoginChallenge(
        source: source,
        key: key,
        qrData: '',
        qrPng: Uint8List.fromList(res.bytes),
        hint: '请使用手机 QQ 扫码，并在手机上确认登录',
      );
    } on AuthException {
      rethrow;
    } catch (e) {
      throw AuthException('QQ 取二维码失败：$e');
    }
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    final session = _qrSessions[challenge.key];
    if (session == null) {
      return const QrPollResult(QrPhase.expired, message: '二维码已失效，请刷新');
    }
    try {
      final u1 = Uri.encodeQueryComponent(_u1);
      final url = 'https://ssl.ptlogin2.qq.com/ptqrlogin?u1=$u1'
          '&ptqrtoken=${qqPtqrtoken(session.qrsig)}'
          '&ptredirect=0&h=1&t=1&g=1&from_ui=1&ptlang=2052'
          '&action=0-0-${DateTime.now().millisecondsSinceEpoch}'
          '&js_ver=20102616&js_type=1&login_sig=&pt_uistyle=40'
          '&aid=$_ptAppId&daid=383&pt_3rd_aid=$_clientId&has_onekey=1';
      final cookie = cookieMapToString(session.jar);
      final res = await _http.get(
        url,
        headers: {
          'Referer': _ptReferer,
          if (cookie.isNotEmpty) 'Cookie': cookie,
        },
        timeout: const Duration(seconds: 10),
      );
      mergeSetCookies(session.jar, res.setCookies);
      if (res.statusCode != 200) {
        session.httpFailStreak++;
        if (session.httpFailStreak >= 8) {
          _qrSessions.remove(challenge.key);
          return const QrPollResult(QrPhase.failed,
              message: 'QQ 扫码接口暂时被风控拦截，请改用「粘贴 Cookie」登录');
        }
        return const QrPollResult(QrPhase.waiting, message: 'QQ 扫码服务繁忙，稍后自动重试');
      }
      session.httpFailStreak = 0;
      final parsed = parseQqPtuiCb(res.text);
      if (parsed == null) {
        return const QrPollResult(QrPhase.waiting, message: '等待使用手机 QQ 扫码');
      }
      switch (parsed.code) {
        case '66':
          return const QrPollResult(QrPhase.waiting, message: '等待使用手机 QQ 扫码');
        case '67':
          return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机 QQ 上确认登录');
        case '65':
        case '53':
          _qrSessions.remove(challenge.key);
          return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
        case '0':
          _qrSessions.remove(challenge.key);
          final account = await _finishQqScan(parsed.jumpUrl, session.jar);
          return QrPollResult(QrPhase.confirmed, account: account, message: '登录成功');
        default:
          return QrPollResult(QrPhase.waiting,
              message: parsed.message.isEmpty ? '等待扫码' : parsed.message);
      }
    } on AuthException catch (e) {
      _qrSessions.remove(challenge.key);
      return QrPollResult(QrPhase.failed, message: e.message);
    } catch (e) {
      return QrPollResult(QrPhase.waiting, message: '轮询网络波动：$e');
    }
  }

  /// 扫码成功后：同一条 Cookie 会话走 graph.qq.com 授权拿 code，再用 code 换 musickey。
  Future<PlatformAccount> _finishQqScan(String jumpUrl, Map<String, String> jar) async {
    const redirectUri = 'https://y.qq.com/portal/wx_redirect.html?login_type=1&format=json';
    final authUrl = 'https://graph.qq.com/oauth2.0/authorize?response_type=code'
        '&client_id=$_clientId'
        '&redirect_uri=${Uri.encodeQueryComponent(redirectUri)}'
        '&state=${Random().nextInt(1 << 30)}'
        '&scope=${Uri.encodeQueryComponent('get_user_info,get_app_friends')}';
    var code = '';
    try {
      final flow = await _followWithJar(
        _http,
        authUrl,
        jar,
        headers: const {'Referer': 'https://graph.qq.com/'},
      );
      code = _extractQueryParamFromUrls(flow.chain, 'code');
      if (code.isEmpty && jumpUrl.trim().isNotEmpty) {
        final fallback = await _followWithJar(
          _http,
          jumpUrl,
          jar,
          headers: const {'Referer': 'https://graph.qq.com/'},
        );
        code = _extractQueryParamFromUrls(fallback.chain, 'code');
      }
    } catch (_) {
      // 落到下面统一提示，不把底层网络细节直接抛给用户。
    }
    if (code.isEmpty) {
      throw const AuthException('QQ 授权未返回 code，请重新扫码或改用「粘贴 Cookie」登录');
    }
    final res = await _http.post(
      _musicU,
      headers: const {
        'User-Agent': kDesktopUserAgent,
        'Referer': 'https://y.qq.com/',
        'Origin': 'https://y.qq.com',
        'Content-Type': 'application/json',
      },
      body: jsonEncode({
        'comm': {'g_tk': 5381, 'platform': 'yqq', 'ct': 24, 'cv': 0},
        'req': {
          'module': 'QQConnectLogin.LoginServer',
          'method': 'QQLogin',
          'param': {'code': code},
        },
      }),
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw AuthException('QQ 登录态兑换失败：接口返回 ${res.statusCode}');
    }
    final root = _tryJsonMap(res.text);
    final req = _map(root['req']);
    final reqCode = (req['code'] as num?)?.toInt() ?? -1;
    final data = _map(req['data']);
    final musicid = '${data['musicid'] ?? ''}'.trim();
    final musickey = '${data['musickey'] ?? ''}'.trim();
    if (reqCode != 0 || musicid.isEmpty || musickey.isEmpty) {
      throw AuthException('QQ 登录态兑换失败（code=$reqCode），请改用「粘贴 Cookie」登录');
    }
    final cookie =
        'uin=o$musicid; qm_keyst=$musickey; qqmusic_key=$musickey; qqmusic_uin=$musicid; tmeLoginType=1';
    return loginByCookie(cookie);
  }
}

// ---------------------------------------------------------------------------
// 酷狗音乐
// ---------------------------------------------------------------------------

class KugouAuth implements PlatformAuth {
  final AuthHttpClient _http;
  KugouAuth({AuthHttpClient? http}) : _http = http ?? const AuthHttpClient();

  static const String _salt = 'NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt';
  static const String _qrTxt =
      'https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=1014&';
  static const String _appId = '1014';
  static const String _dfid = '-';

  @override
  MusicSource get source => MusicSource.kugou;

  @override
  bool get supportsQr => true;

  @override
  String get cookieUrl => 'https://www.kugou.com/';

  @override
  String get cookieHelp =>
      '在浏览器打开 kugou.com 并登录，按 F12 → Network → 刷新页面 → 任选一条 kugou.com 请求，复制完整 Cookie（必须包含非 0 的 userid 和 token）。';

  static String _cookieUid(String cookie) {
    final v = cookieValue(cookie,
        const ['userid', 'KugooID', 'kugouID', 'UserId', 'uid', 'kg_uid']);
    return v == '0' ? '' : v;
  }

  static String _cookieToken(String cookie) {
    return cookieValue(cookie, const ['t', 'token', 'Token', 'kg_token']);
  }

  @override
  Future<PlatformAccount> loginByCookie(String cookie) async {
    final normalized = normalizeCookieInput(cookie);
    final uid = _cookieUid(normalized);
    final token = _cookieToken(normalized);
    if (uid.isEmpty || token.isEmpty) {
      throw const AuthException(
          '酷狗 Cookie 缺少非 0 的 userid 或 token：请退出游客态、登录后复制完整 Cookie');
    }
    return PlatformAccount(
      source: source,
      cookie: normalized,
      uid: uid,
      nickname: '酷狗 $uid',
      note: '酷狗音乐',
    );
  }

  String _sign(Map<String, String> par) {
    final keys = par.keys.toList()..sort();
    final raw = '$_salt${keys.map((k) => '$k=${par[k] ?? ''}').join()}$_salt';
    return md5Hex(raw).toUpperCase();
  }

  String _query(Map<String, String> par) {
    final keys = par.keys.toList()..sort();
    return keys
        .map((k) =>
            '${Uri.encodeQueryComponent(k)}=${Uri.encodeQueryComponent(par[k] ?? '')}')
        .join('&');
  }

  Map<String, String> _baseParams() {
    final mid = randomHex(16);
    return {
      'appid': _appId,
      'clientver': '20000',
      'clienttime': '${DateTime.now().millisecondsSinceEpoch}',
      'mid': mid,
      'uuid': mid,
      'dfid': _dfid,
    };
  }

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    try {
      final par = _baseParams();
      par.addAll({
        'type': '1',
        'plat': '4',
        'srcappid': '2919',
        'qrcode_txt': _qrTxt,
      });
      par['signature'] = _sign(par);
      final url = 'https://login-user.kugou.com/v2/qrcode?${_query(par)}';
      final res = await _http.get(
        url,
        headers: const {
          'User-Agent': kDesktopUserAgent,
          'Referer': 'https://www.kugou.com/',
        },
        timeout: const Duration(seconds: 12),
      );
      if (res.statusCode != 200) {
        throw AuthException('酷狗取二维码返回 ${res.statusCode}');
      }
      final root = _tryJsonMap(res.text);
      final ec = (root['error_code'] as num?)?.toInt() ?? -1;
      final data = _map(root['data']);
      final key = '${data['qrcode'] ?? ''}'.trim();
      if (ec != 0 || key.isEmpty) {
        throw AuthException('酷狗取二维码失败 error_code=$ec');
      }
      return QrLoginChallenge(
        source: source,
        key: key,
        // 酷狗扫码页要求 appid=...&qrcode=<key>，之前少了 qrcode= 参数，手机扫了也无法登录。
        qrData: '${_qrTxt}qrcode=$key',
        hint: '请使用酷狗音乐 App 扫码并确认登录',
        context: {'mid': par['mid']!, 'dfid': _dfid},
      );
    } on AuthException {
      rethrow;
    } catch (e) {
      throw AuthException('酷狗取二维码失败：$e');
    }
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    try {
      final mid = challenge.context['mid'] ?? randomHex(16);
      final par = <String, String>{
        'appid': _appId,
        'clientver': '20000',
        'clienttime': '${DateTime.now().millisecondsSinceEpoch}',
        'mid': mid,
        'uuid': mid,
        'dfid': _dfid,
        'srcappid': '2919',
        'plat': '4',
        'qrcode': challenge.key,
        'dev': '-',
      };
      par['signature'] = _sign(par);
      final url =
          'https://login-user.kugou.com/v2/get_userinfo_qrcode?${_query(par)}';
      final res = await _http.get(
        url,
        headers: const {
          'User-Agent': kDesktopUserAgent,
          'Referer': 'https://www.kugou.com/',
        },
        timeout: const Duration(seconds: 10),
      );
      if (res.statusCode != 200) {
        return QrPollResult(QrPhase.waiting, message: '接口返回 ${res.statusCode}');
      }
      final root = _tryJsonMap(res.text);
      final ec = (root['error_code'] as num?)?.toInt() ?? 0;
      if (ec != 0) {
        return QrPollResult(QrPhase.waiting, message: '酷狗轮询 error_code=$ec');
      }
      final data = _map(root['data']);
      final status = (data['status'] as num?)?.toInt() ?? 1;
      if (status == 0) {
        return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
      }
      if (status == 1) {
        return const QrPollResult(QrPhase.waiting, message: '等待扫码');
      }
      if (status == 2) {
        return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机上确认');
      }
      if (status == 4) {
        final token = '${data['token'] ?? ''}'.trim();
        final userid = '${data['userid'] ?? ''}'.trim();
        if (token.isEmpty || userid.isEmpty) {
          return const QrPollResult(QrPhase.failed, message: '扫码成功但缺少 token/userid');
        }
        final cookie =
            'token=$token; userid=$userid; KUGOU_API_MID=$mid; dfid=$_dfid';
        final account = await loginByCookie(cookie);
        final nick = '${data['nickname'] ?? data['username'] ?? ''}'.trim();
        return QrPollResult(
          QrPhase.confirmed,
          account: nick.isEmpty ? account : account.copyWith(nickname: nick),
          message: '登录成功',
        );
      }
      return const QrPollResult(QrPhase.waiting, message: '等待扫码');
    } on AuthException catch (e) {
      return QrPollResult(QrPhase.failed, message: e.message);
    } catch (e) {
      return QrPollResult(QrPhase.waiting, message: '轮询网络波动：$e');
    }
  }
}

// ---------------------------------------------------------------------------
// 汽水音乐
// ---------------------------------------------------------------------------

class _QishuiQrState {
  final Map<String, String> jar;
  int busyStreak = 0;
  int confirmedPolls = 0;
  bool redirected = false;
  DateTime? cooldownUntil;
  _QishuiQrState(this.jar);
}

class QishuiAuth implements PlatformAuth {
  final AuthHttpClient _http;
  QishuiAuth({AuthHttpClient? http}) : _http = http ?? const AuthHttpClient();

  @override
  MusicSource get source => MusicSource.qishui;

  @override
  bool get supportsQr => true;

  @override
  String get cookieUrl => 'https://www.qishui.com/';

  @override
  String get cookieHelp =>
      '在汽水音乐网页版或抖音网页版登录后，按 F12 → Network → 刷新页面 → 任选一条 qishui.com 请求，复制完整 Cookie（至少包含 sid_guard 或 sessionid_ss，只有匿名 sessionid 不算登录）。';

  static bool hasStrongLoginCookie(String cookie) {
    for (final n in const ['sessionid_ss=', 'sid_guard=', 'sid_tt=']) {
      final idx = cookie.indexOf(n);
      if (idx < 0) continue;
      final start = idx + n.length;
      final end = cookie.indexOf(';', start);
      final v = (end < 0 ? cookie.substring(start) : cookie.substring(start, end)).trim();
      if (v.isNotEmpty) return true;
    }
    return false;
  }

  @override
  Future<PlatformAccount> loginByCookie(String cookie) async {
    final normalized = normalizeCookieInput(cookie);
    if (normalized.isEmpty) throw const AuthException('请先粘贴 Cookie');
    if (!hasStrongLoginCookie(normalized)) {
      throw const AuthException(
          '汽水 Cookie 缺少登录特征（sid_guard / sessionid_ss）：游客态匿名 sessionid 无法解锁会员取流，请登录汽水音乐后重新复制');
    }
    final res = await _http.get(
      '$kQishuiPcBase/me?aid=386088',
      headers: {
        'User-Agent': kQishuiPcUa,
        'Referer': kQishuiReferer,
        'Cookie': normalized,
      },
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw AuthException('汽水账号校验返回 ${res.statusCode}');
    }
    final root = _tryJsonMap(res.text);
    final statusCode =
        (root['status_code'] as num?)?.toInt() ?? (root['error_code'] as num?)?.toInt() ?? 0;
    if (statusCode == 1000016 || statusCode == 1000008) {
      throw const AuthException('汽水 Cookie 已失效，请重新扫码或粘贴');
    }
    final myInfo = _map(root['my_info'] ?? _map(root['data'])['my_info']);
    final uid = '${myInfo['uid'] ?? myInfo['user_id'] ?? myInfo['sec_uid'] ?? ''}'.trim();
    if (myInfo.isEmpty || uid.isEmpty) {
      throw const AuthException('汽水 Cookie 未能解锁账号资料（可能是游客态或已过期），请重新登录后复制');
    }
    final merged = mergeCookieStrings(normalized, extractCookieJar(res.setCookies));
    return PlatformAccount(
      source: source,
      cookie: merged,
      uid: uid,
      nickname: '${myInfo['nickname'] ?? '汽水用户'}'.trim(),
      avatarUrl: '${myInfo['avatar_url'] ?? myInfo['avatar_thumb'] ?? ''}'.trim(),
      note: '汽水音乐',
    );
  }

  final Map<String, _QishuiQrState> _qrStates = {};

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    try {
      final url =
          'https://api.qishui.com/passport/web/get_qrcode/?${qishuiPassportQuery()}'
          '&next=${Uri.encodeQueryComponent('https://api.qishui.com')}'
          '&need_logo=false&need_short_url=false';
      final res = await _http.get(
        url,
        headers: const {
          'User-Agent': kQishuiOpenUa,
          'Referer': kQishuiDzReferer,
        },
        timeout: const Duration(seconds: 12),
      );
      if (res.statusCode != 200) {
        throw AuthException('汽水取二维码返回 ${res.statusCode}');
      }
      final root = _tryJsonMap(res.text);
      final data = _map(root['data']);
      final ec = (data['error_code'] as num?)?.toInt() ?? -1;
      final token = '${data['token'] ?? ''}'.trim();
      if (ec != 0 || token.isEmpty) {
        throw AuthException(
            '汽水取二维码失败 error_code=$ec ${data['description'] ?? ''}');
      }
      // 二维码内容必须是服务端下发的 qrcode_index_url 原样；改写成
      // light/invoke/scan_login 深链时手机只能上报「已扫码」，确认永远落不了地。
      final indexUrl = '${data['qrcode_index_url'] ?? ''}'.trim().replaceAll('\\u0026', '&');
      final qrPng = _decodeDataUrlImage(data['qrcode']);
      if (indexUrl.isEmpty && qrPng == null) {
        throw const AuthException('汽水取二维码失败：响应缺少 qrcode_index_url 与二维码图片');
      }
      final jar = <String, String>{};
      mergeSetCookies(jar, res.setCookies);
      _qrStates[token] = _QishuiQrState(jar);
      return QrLoginChallenge(
        source: source,
        key: token,
        qrData: indexUrl,
        qrPng: qrPng,
        hint: '请使用汽水音乐或抖音 App 扫码并确认登录（建议每 3 秒刷新状态）',
      );
    } on AuthException {
      rethrow;
    } catch (e) {
      throw AuthException('汽水取二维码失败：$e');
    }
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    final state = _qrStates.putIfAbsent(
        challenge.key, () => _QishuiQrState(<String, String>{}));
    final jar = state.jar;
    final cool = state.cooldownUntil;
    if (cool != null && DateTime.now().isBefore(cool)) {
      return const QrPollResult(QrPhase.waiting, message: '汽水服务繁忙，稍后自动重试');
    }
    try {
      final url =
          'https://api.qishui.com/passport/web/check_qrconnect/?${qishuiPassportQuery()}';
      final jarCookie = cookieMapToString(jar);
      final res = await _http.post(
        url,
        headers: {
          'User-Agent': kQishuiOpenUa,
          'Referer': kQishuiDzReferer,
          'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
          if (jarCookie.isNotEmpty) 'Cookie': jarCookie,
        },
        body: [
          'need_logo=false',
          'need_short_url=false',
          'token=${Uri.encodeQueryComponent(challenge.key)}',
          'is_new_login=1',
          // 与官网 PC 端一致：固定带 is_frontier=true，缺省时手机确认后更容易回 2156。
          'is_frontier=true',
          'next=${Uri.encodeQueryComponent('https://api.qishui.com')}',
        ].join('&'),
        timeout: const Duration(seconds: 10),
      );
      mergeSetCookies(jar, res.setCookies);
      final root = _tryJsonMap(res.text);
      final data = _map(root['data']);
      final code = (data['error_code'] as num?)?.toInt() ??
          (root['status_code'] as num?)?.toInt() ??
          0;
      final status = '${data['status'] ?? ''}'.toLowerCase();
      final accountFlow = '${data['account_flow'] ?? ''}'.toLowerCase();

      Future<QrPollResult?> tryConfirmFromCookie() async {
        final cookie = cookieMapToString(jar);
        if (!hasStrongLoginCookie(cookie)) return null;
        try {
          final account = await loginByCookie(cookie);
          _qrStates.remove(challenge.key);
          return QrPollResult(QrPhase.confirmed, account: account, message: '登录成功');
        } catch (_) {
          return null;
        }
      }

      if (code == 7 || code == 1049 || code == 2156) {
        state.busyStreak++;
        final fromJar = await tryConfirmFromCookie();
        if (fromJar != null) return fromJar;
        // 抖音 passport 对扫码轮询有 IP 级限流，不能连续猛刷；命中风控后按次数退避。
        state.cooldownUntil = DateTime.now().add(Duration(seconds: (2 * state.busyStreak).clamp(2, 8)));
        if (state.busyStreak >= 5) {
          _qrStates.remove(challenge.key);
          return const QrPollResult(
              QrPhase.failed,
              message: '汽水扫码接口繁忙（已触发限流），请等几分钟后重试，或直接粘贴 Cookie 登录');
        }
        return const QrPollResult(QrPhase.waiting, message: '汽水服务繁忙，稍后自动重试');
      }
      state.busyStreak = 0;

      if (code == 2046 || accountFlow == 'verify') {
        _qrStates.remove(challenge.key);
        return const QrPollResult(
            QrPhase.failed,
            message: '汽水要求短信二次验证，当前跨端扫码页暂不支持；请改用「粘贴 Cookie」登录');
      }

      final scanned = status == 'scan' ||
          status == 'scanned' ||
          status == 'scaned' ||
          status == '1' ||
          status == '2';
      final confirmed = status == 'confirmed' ||
          status == 'confirm' ||
          status == '3' ||
          status == 'ok' ||
          status == 'success' ||
          status == 'logged_in' ||
          status == 'loggedin';
      if (status == 'expired' ||
          status == 'timeout' ||
          status == 'cancelled' ||
          status == 'canceled' ||
          code == 2) {
        _qrStates.remove(challenge.key);
        return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
      }
      if (scanned) {
        return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机上确认');
      }
      if (confirmed) {
        final sc = '${data['session_cookie'] ?? data['cookie'] ?? data['sessionid'] ?? data['sid_guard'] ?? data['sid_tt'] ?? ''}';
        if (sc.isNotEmpty) _mergeCookiePairs(jar, sc);
        if (!hasStrongLoginCookie(cookieMapToString(jar))) {
          // 响应体里偶尔直接夹着 session 字段；连同 Set-Cookie 一起尝试。
          final matches = RegExp(r'(?:sessionid_ss|sid_guard|sid_tt|sessionid)=[^"\\\s;&]+')
              .allMatches(res.text);
          for (final m in matches) {
            _mergeCookiePairs(jar, m.group(0)!);
          }
        }
        var fromJar = await tryConfirmFromCookie();
        if (fromJar != null) return fromJar;
        final redirect = '${data['redirect_url'] ?? data['redirect_uri'] ?? ''}'.trim();
        if (!state.redirected && (redirect.startsWith('https://') || redirect.startsWith('http://'))) {
          state.redirected = true;
          try {
            await _followWithJar(
              _http,
              redirect,
              jar,
              headers: const {
                'User-Agent': kQishuiOpenUa,
                'Referer': kQishuiDzReferer,
              },
            );
          } catch (_) {}
          fromJar = await tryConfirmFromCookie();
          if (fromJar != null) return fromJar;
        }
        state.confirmedPolls++;
        if (state.confirmedPolls >= 5) {
          _qrStates.remove(challenge.key);
          return const QrPollResult(
              QrPhase.failed,
              message: '扫码已确认但没拿到汽水登录会话（可能被风控拦截），请改用「粘贴 Cookie」登录');
        }
        return const QrPollResult(QrPhase.waiting, message: '已确认，正在获取汽水登录会话…');
      }
      return const QrPollResult(QrPhase.waiting, message: '等待扫码');
    } on AuthException catch (e) {
      return QrPollResult(QrPhase.failed, message: e.message);
    } catch (e) {
      return QrPollResult(QrPhase.waiting, message: '轮询网络波动：$e');
    }
  }
}