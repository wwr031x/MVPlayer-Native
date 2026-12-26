import 'dart:convert';
import 'http_transport.dart';
import 'accounts.dart';
import 'models.dart';
import 'netease_crypto.dart';
import 'qishui_api.dart';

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

// ---------------------------------------------------------------------------
// 网易云
// ---------------------------------------------------------------------------

class NeteaseAuth implements PlatformAuth {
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
    final res = await httpGet(
      '$_base/api/nuser/account/get',
      headers: {..._headers, 'Cookie': normalized},
      timeout: const Duration(seconds: 12),
    );
    if (res.statusCode != 200) {
      throw AuthException('网易云账号校验返回 ${res.statusCode}');
    }
    final root = _map(jsonDecode(res.text));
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

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    final hosts = ['https://interface.music.163.com', _base];
    Object? lastError;
    for (final host in hosts) {
      try {
        final res = await httpPost(
          '$host/api/login/qrcode/unikey',
          headers: {
            ..._headers,
            'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
            'X-Real-IP': '116.25.146.177',
            'X-Forwarded-For': '116.25.146.177',
          },
          body: 'type=1',
          timeout: const Duration(seconds: 12),
        );
        if (res.statusCode != 200) continue;
        final root = _map(jsonDecode(res.text));
        final code = (root['code'] as num?)?.toInt() ?? -1;
        final key = '${root['unikey'] ?? ''}'.trim();
        if (code == 200 && key.isNotEmpty) {
          return QrLoginChallenge(
            source: source,
            key: key,
            qrData: 'https://music.163.com/login?codekey=$key',
            hint: '请使用网易云音乐 App 扫码，然后在手机上确认登录',
          );
        }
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

  final Map<String, Map<String, String>> _qrJars = {};

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    final jar = _qrJars.putIfAbsent(challenge.key, () => {});
    try {
      final res = await httpPost(
        '$_base/api/login/qrcode/client/login',
        headers: {
          ..._headers,
          'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
        },
        body:
            'key=${Uri.encodeQueryComponent(challenge.key)}&type=1',
        timeout: const Duration(seconds: 10),
      );
      mergeSetCookies(jar, res.setCookies);
      if (res.statusCode != 200) {
        return QrPollResult(QrPhase.waiting, message: '接口返回 ${res.statusCode}');
      }
      final root = _map(jsonDecode(res.text));
      final code = (root['code'] as num?)?.toInt() ?? 0;
      if (code == 800) {
        _qrJars.remove(challenge.key);
        return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
      }
      if (code == 801) {
        return const QrPollResult(QrPhase.waiting, message: '等待扫码');
      }
      if (code == 802) {
        return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机上确认');
      }
      if (code == 803 || code == 200) {
        final cookieFromJar = cookieMapToString(jar);
        // 803 的响应体里有时也直接带 cookie 字符串，合并两处来源以防遗漏 MUSIC_U。
        final bodyCookie = '${root['cookie'] ?? ''}';
        var cookie = cookieFromJar;
        if (bodyCookie.isNotEmpty) {
          cookie = mergeCookieStrings(normalizeCookieInput(bodyCookie), jar);
        }
        if (cookie.isEmpty) {
          return const QrPollResult(QrPhase.failed, message: '登录已确认，但没有拿到会话 Cookie，请改用粘贴 Cookie');
        }
        final account = await loginByCookie(cookie);
        _qrJars.remove(challenge.key);
        return QrPollResult(QrPhase.confirmed, account: account, message: '登录成功');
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

class QQAuth implements PlatformAuth {
  static const String _musicU = 'https://u.y.qq.com/cgi-bin/musicu.fcg';

  @override
  MusicSource get source => MusicSource.qq;

  @override
  bool get supportsQr => false;

  @override
  String get cookieUrl => 'https://y.qq.com/';

  @override
  String get cookieHelp =>
      '在电脑浏览器打开 y.qq.com 并登录，按 F12 → Network → 刷新页面 → 任选一条 y.qq.com 请求，复制完整 Cookie（至少包含 uin 和 qm_keyst；如果只有 p_skey/skey，QQ 音乐取流会受限）。';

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
    final res = await httpPost(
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
    final root = _map(jsonDecode(res.text));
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
      avatarUrl:
          'https://q.qlogo.cn/headimg_dl?dst_uin=$uid&spec=100',
      note: 'QQ 音乐',
    );
  }

  String _qqUin(String cookie) {
    final raw = cookieValue(cookie, const ['uin', 'qqmusic_uin', 'p_uin', 'wxuin']);
    return raw.replaceAll(RegExp(r'[^0-9]'), '');
  }

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    throw const AuthException('QQ 音乐暂不支持跨端扫码登录，请使用「粘贴 Cookie」');
  }

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    return const QrPollResult(QrPhase.failed, message: 'QQ 音乐请使用粘贴 Cookie 登录');
  }
}

// ---------------------------------------------------------------------------
// 酷狗音乐
// ---------------------------------------------------------------------------

class KugouAuth implements PlatformAuth {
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
      final res = await httpGet(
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
      final root = _map(jsonDecode(res.text));
      final ec = (root['error_code'] as num?)?.toInt() ?? -1;
      final data = _map(root['data']);
      final key = '${data['qrcode'] ?? ''}'.trim();
      if (ec != 0 || key.isEmpty) {
        throw AuthException('酷狗取二维码失败 error_code=$ec');
      }
      return QrLoginChallenge(
        source: source,
        key: key,
        qrData: '$_qrTxt$key',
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
      final res = await httpGet(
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
      final root = _map(jsonDecode(res.text));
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

class QishuiAuth implements PlatformAuth {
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
    final res = await httpGet(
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
    final root = _map(jsonDecode(res.text));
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

  final Map<String, Map<String, String>> _qrJars = {};

  @override
  Future<QrLoginChallenge> createQrChallenge() async {
    try {
      final url =
          'https://api.qishui.com/passport/web/get_qrcode/?${qishuiPassportQuery()}'
          '&next=${Uri.encodeQueryComponent('https://api.qishui.com')}'
          '&need_logo=false&need_short_url=false';
      final res = await httpGet(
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
      final root = _map(jsonDecode(res.text));
      final data = _map(root['data']);
      final ec = (data['error_code'] as num?)?.toInt() ?? -1;
      final token = '${data['token'] ?? ''}'.trim();
      if (ec != 0 || token.isEmpty) {
        throw AuthException(
            '汽水取二维码失败 error_code=$ec ${data['description'] ?? ''}');
      }
      final jar = _qrJars.putIfAbsent(token, () => {});
      mergeSetCookies(jar, res.setCookies);
      final qrData =
          'https://bff-pc.qishui.com/light/invoke/scan_login?token=${Uri.encodeQueryComponent(token)}&os=Android&computer_name=MVPlayer';
      return QrLoginChallenge(
        source: source,
        key: token,
        qrData: qrData,
        hint: '请使用汽水音乐或抖音 App 扫码并确认登录（建议每 3 秒刷新状态）',
      );
    } on AuthException {
      rethrow;
    } catch (e) {
      throw AuthException('汽水取二维码失败：$e');
    }
  }

  int _busyStreak = 0;

  @override
  Future<QrPollResult> pollQrChallenge(QrLoginChallenge challenge) async {
    final jar = _qrJars.putIfAbsent(challenge.key, () => {});
    try {
      final url =
          'https://api.qishui.com/passport/web/check_qrconnect/?${qishuiPassportQuery()}';
      final res = await httpPost(
        url,
        headers: const {
          'User-Agent': kQishuiOpenUa,
          'Referer': kQishuiDzReferer,
          'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
        },
        body: [
          'need_logo=false',
          'need_short_url=false',
          'token=${Uri.encodeQueryComponent(challenge.key)}',
          'is_new_login=1',
          'is_frontier=true',
          'next=${Uri.encodeQueryComponent('https://api.qishui.com')}',
        ].join('&'),
        timeout: const Duration(seconds: 10),
      );
      mergeSetCookies(jar, res.setCookies);
      Map<String, dynamic> root = <String, dynamic>{};
      try {
        root = _map(jsonDecode(res.text));
      } catch (_) {}
      final data = _map(root['data']);
      final code = (data['error_code'] as num?)?.toInt() ??
          (root['status_code'] as num?)?.toInt() ??
          0;
      final status = '${data['status'] ?? ''}'.toLowerCase();

      Future<QrPollResult?> tryConfirmFromCookie() async {
        final cookie = cookieMapToString(jar);
        if (!hasStrongLoginCookie(cookie)) return null;
        try {
          final account = await loginByCookie(cookie);
          _qrJars.remove(challenge.key);
          _busyStreak = 0;
          return QrPollResult(QrPhase.confirmed, account: account, message: '登录成功');
        } catch (_) {
          return null;
        }
      }

      if (code == 7 || code == 2156) {
        _busyStreak++;
        final fromJar = await tryConfirmFromCookie();
        if (fromJar != null) return fromJar;
        // 抖音 passport 对扫码轮询有 IP 级限流，不能连续猛刷。
        if (_busyStreak >= 5) {
          _busyStreak = 0;
          return const QrPollResult(
              QrPhase.failed,
              message: '汽水扫码接口繁忙（已触发限流），请等几分钟后重试，或直接粘贴 Cookie 登录');
        }
        return const QrPollResult(QrPhase.waiting, message: '汽水服务繁忙，稍后自动重试');
      }
      _busyStreak = 0;

      final scanned = status == 'scan' || status == 'scanned' || status == '2';
      final confirmed = status == 'confirmed' ||
          status == '3' ||
          status == 'ok' ||
          status == 'success';
      if (status == 'expired' || status == 'timeout') {
        _qrJars.remove(challenge.key);
        return const QrPollResult(QrPhase.expired, message: '二维码已过期，请刷新');
      }
      if (scanned) {
        return const QrPollResult(QrPhase.scanned, message: '已扫码，请在手机上确认');
      }
      if (confirmed) {
        var sc = '${data['session_cookie'] ?? data['cookie'] ?? data['sessionid'] ?? data['sid_guard'] ?? data['sid_tt'] ?? ''}';
        if (sc.isEmpty) {
          final m = RegExp(r'sessionid=[^"}\\ ;]+').firstMatch(res.text);
          if (m != null) sc = m.group(0)!;
        }
        if (sc.isNotEmpty) {
          mergeSetCookies(jar, [sc]);
        }
        final fromJar = await tryConfirmFromCookie();
        if (fromJar != null) return fromJar;
        return const QrPollResult(
            QrPhase.failed,
            message: '扫码已确认但没拿到汽水会话 Cookie，请改用粘贴 Cookie 登录');
      }
      return const QrPollResult(QrPhase.waiting, message: '等待扫码');
    } on AuthException catch (e) {
      return QrPollResult(QrPhase.failed, message: e.message);
    } catch (e) {
      return QrPollResult(QrPhase.waiting, message: '轮询网络波动：$e');
    }
  }
}