import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/accounts.dart';
import 'package:mvplayer/core/auth.dart';

import 'package:mvplayer/core/http_transport_stub.dart' show HttpResult;

class _Req {
  final String method;
  final String url;
  final Map<String, String>? headers;
  final String? body;
  const _Req(this.method, this.url, this.headers, this.body);
  String get cookie => headers?['Cookie'] ?? headers?['cookie'] ?? '';
}

HttpResult _res(
  int status,
  String body, {
  List<String> setCookies = const [],
  String? location,
  List<int>? bytes,
  String contentType = 'application/json; charset=utf-8',
}) {
  return HttpResult(
    statusCode: status,
    location: location,
    contentType: contentType,
    bytes: bytes ?? utf8.encode(body),
    text: body,
    setCookies: setCookies,
  );
}

class _FakeHttp extends AuthHttpClient {
  final List<_Req> log = [];
  final Future<HttpResult> Function(_Req req) handler;

  _FakeHttp(this.handler);

  @override
  Future<HttpResult> get(
    String url, {
    Map<String, String>? headers,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) {
    final req = _Req('GET', url, headers, null);
    log.add(req);
    return handler(req);
  }

  @override
  Future<HttpResult> post(
    String url, {
    Map<String, String>? headers,
    String? body,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) {
    final req = _Req('POST', url, headers, body);
    log.add(req);
    return handler(req);
  }
}

void main() {
  group('QQ 扫码辅助算法', () {
    test('ptqrtoken hash33 与 QQ 网页算法一致', () {
      expect(qqPtqrtoken('abc'), 108966);
      expect(qqPtqrtoken('qrsig123'), 610575516);
    });

    test('ptuiCB 解析等待/已扫/成功/过期/风控文本', () {
      final wait = parseQqPtuiCb("ptuiCB('66','0','','0','二维码未失效。', '')");
      expect(wait?.code, '66');
      final scanned = parseQqPtuiCb("ptuiCB('67','0','','0','二维码认证中。', '')");
      expect(scanned?.code, '67');
      final ok = parseQqPtuiCb(
          "ptuiCB('0','0','https://ptlogin2.qq.com/check_sig?x=1','0','登录成功！', '昵称')");
      expect(ok?.code, '0');
      expect(ok?.jumpUrl, contains('check_sig'));
      expect(ok?.nickname, '昵称');
      expect(parseQqPtuiCb('not a ptuiCB response'), isNull);
    });
  });

  group('四平台跨端扫码完整状态机', () {
    test('网易云：unikey 的 NMTID 会随轮询带上，803 合并 MUSIC_U 并校验账号', () async {
      final http = _FakeHttp((req) async {
        if (req.url.contains('/api/login/qrcode/unikey')) {
          return _res(200, '{"code":200,"unikey":"NEKEY"}',
              setCookies: ['NMTID=NMT123; Max-Age=315360000; Path=/; Domain=.music.163.com']);
        }
        if (req.url.contains('/api/login/qrcode/client/login')) {
          expect(req.cookie, contains('NMTID=NMT123'));
          expect(req.body, contains('key=NEKEY'));
          return _res(
            200,
            '{"code":803,"cookie":"__csrf=CSRF123;"}',
            setCookies: [
              'MUSIC_U=MUSIC123; Max-Age=1296000; Path=/; Domain=.music.163.com; HttpOnly; Secure',
            ],
          );
        }
        if (req.url.contains('/api/nuser/account/get')) {
          expect(req.cookie, contains('MUSIC_U=MUSIC123'));
          expect(req.cookie, contains('__csrf=CSRF123'));
          return _res(200,
              '{"code":200,"account":{"id":42},"profile":{"userId":42,"nickname":"网易测试","avatarUrl":"https://a/b.png"}}');
        }
        fail('unexpected ${req.method} ${req.url}');
      });
      final auth = NeteaseAuth(http: http);
      final challenge = await auth.createQrChallenge();
      expect(challenge.qrData, 'https://music.163.com/login?codekey=NEKEY');
      final result = await auth.pollQrChallenge(challenge);
      expect(result.phase, QrPhase.confirmed);
      expect(result.account?.uid, '42');
      expect(result.account?.nickname, '网易测试');
      expect(result.account?.cookie, contains('MUSIC_U=MUSIC123'));
    });

    test('QQ 音乐：ptqrshow 图片登录 → 67 已扫码 → OAuth 换 code → 换 musickey → 账号校验', () async {
      const qrsig = 'testqrsig';
      var pollCount = 0;
      final http = _FakeHttp((req) async {
        if (req.url.contains('ptqrshow')) {
          return _res(
            200,
            '',
            bytes: List<int>.generate(180, (i) => i % 256),
            contentType: 'image/png',
            setCookies: ['qrsig=$qrsig;Path=/;Domain=ptlogin2.qq.com;Secure;'],
          );
        }
        if (req.url.contains('ptqrlogin')) {
          expect(req.cookie, contains('qrsig=$qrsig'));
          expect(req.url, contains('ptqrtoken=${qqPtqrtoken(qrsig)}'));
          pollCount++;
          if (pollCount == 1) {
            return _res(200, "ptuiCB('67','0','','0','二维码认证中。', '')");
          }
          return _res(
            200,
            "ptuiCB('0','0','https://ptlogin2.qq.com/check_sig?code=jump','0','登录成功！', 'QQNick')",
            setCookies: ['skey=@SKEY1; Path=/; Domain=qq.com', 'p_skey=PSKEY1; Path=/; Domain=qq.com'],
          );
        }
        if (req.url.startsWith('https://graph.qq.com/oauth2.0/authorize')) {
          expect(req.cookie, contains('skey=@SKEY1'));
          expect(req.cookie, contains('p_skey=PSKEY1'));
          return _res(
            302,
            '',
            location: 'https://y.qq.com/portal/wx_redirect.html?login_type=1&format=json&code=OAUTHCODE123',
            setCookies: ['graph_cookie=G1; Domain=graph.qq.com; Path=/'],
          );
        }
        if (req.url.startsWith('https://y.qq.com/portal/wx_redirect.html')) {
          expect(req.cookie, contains('graph_cookie=G1'));
          return _res(200, '{}', contentType: 'text/html');
        }
        if (req.url == 'https://u.y.qq.com/cgi-bin/musicu.fcg') {
          if (req.body!.contains('QQConnectLogin.LoginServer')) {
            expect(req.body, contains('"code":"OAUTHCODE123"'));
            return _res(200,
                '{"code":0,"req":{"code":0,"data":{"musicid":"123456","musickey":"MUSICKEY123"}}}');
          }
          if (req.body!.contains('GetLoginUserInfo')) {
            expect(req.cookie, contains('qm_keyst=MUSICKEY123'));
            expect(req.cookie, contains('qqmusic_uin=123456'));
            return _res(200, '{"code":0,"req":{"code":0,"data":{"uin":123456}}}');
          }
        }
        fail('unexpected ${req.method} ${req.url} body=${req.body}');
      });
      final auth = QQAuth(http: http);
      expect(auth.supportsQr, isTrue);
      final challenge = await auth.createQrChallenge();
      expect(challenge.qrPng?.length, 180);
      expect(challenge.qrData, isEmpty);

      final first = await auth.pollQrChallenge(challenge);
      expect(first.phase, QrPhase.scanned);

      final second = await auth.pollQrChallenge(challenge);
      expect(second.phase, QrPhase.confirmed, reason: second.message);
      expect(second.account?.uid, '123456');
      expect(second.account?.nickname, 'QQ 123456');
      expect(second.account?.cookie, contains('qm_keyst=MUSICKEY123'));
      expect(second.account?.cookie, contains('uin=o123456'));
    });

    test('酷狗：二维码内容包含 qrcode=，status=4 后直接拿到 token/userid', () async {
      final http = _FakeHttp((req) async {
        if (req.url.startsWith('https://login-user.kugou.com/v2/qrcode?')) {
          expect(req.url, contains('qrcode_txt='));
          expect(req.url, contains('signature='));
          return _res(200, '{"error_code":0,"data":{"qrcode":"KGKEY001"}}');
        }
        if (req.url.startsWith('https://login-user.kugou.com/v2/get_userinfo_qrcode?')) {
          expect(req.url, contains('qrcode=KGKEY001'));
          expect(req.url, contains('signature='));
          return _res(
              200,
              '{"error_code":0,"data":{"status":4,"token":"KGTOKEN","userid":"5566","nickname":"酷狗测试"}}');
        }
        fail('unexpected ${req.method} ${req.url}');
      });
      final auth = KugouAuth(http: http);
      final challenge = await auth.createQrChallenge();
      expect(challenge.qrData,
          'https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=1014&qrcode=KGKEY001');
      final result = await auth.pollQrChallenge(challenge);
      expect(result.phase, QrPhase.confirmed);
      expect(result.account?.uid, '5566');
      expect(result.account?.nickname, '酷狗测试');
      expect(result.account?.cookie, contains('token=KGTOKEN'));
      expect(result.account?.cookie, contains('userid=5566'));
    });

    test('汽水：使用 qrcode_index_url + 服务端 PNG，轮询带 csrf Cookie，确认后拿会话并校验 /me', () async {
      const idxUrl =
          'https://bff-pc.qishui.com/ucenter_web/app/sdk-next?device_platform=PC&token=TOK_lf&uc_sdk=scan-auth';
      var polls = 0;
      final http = _FakeHttp((req) async {
        if (req.url.contains('/passport/web/get_qrcode/')) {
          return _res(
            200,
            jsonEncode({
              'data': {
                'error_code': 0,
                'token': 'TOK_lf',
                'is_frontier': false,
                'qrcode': 'data:image/png;base64,${base64Encode([137, 80, 78, 71, 1, 2, 3])}',
                'qrcode_index_url': idxUrl,
              }
            }),
            setCookies: [
              'passport_csrf_token=CSRF1; Domain=.qishui.com; Path=/',
            ],
          );
        }
        if (req.url.contains('/passport/web/check_qrconnect/')) {
          expect(req.cookie, contains('passport_csrf_token=CSRF1'));
          expect(req.body, contains('token=TOK_lf'));
          expect(req.body, contains('is_frontier=true'));
          polls++;
          if (polls == 1) {
            return _res(200, '{"data":{"error_code":0,"status":"scan"}}');
          }
          return _res(
            200,
            jsonEncode({
              'data': {
                'error_code': 0,
                'status': 'confirmed',
                'session_cookie': 'sid_guard=SID1; sessionid_ss=SS1; sessionid=S1',
              }
            }),
          );
        }
        if (req.url.startsWith('https://api.qishui.com/luna/pc/me?aid=386088')) {
          expect(req.cookie, contains('sid_guard=SID1'));
          expect(req.cookie, contains('sessionid_ss=SS1'));
          return _res(200, '{"my_info":{"uid":"9988","nickname":"汽水测试","avatar_url":"https://x/y.png"}}');
        }
        fail('unexpected ${req.method} ${req.url}');
      });
      final auth = QishuiAuth(http: http);
      final challenge = await auth.createQrChallenge();
      expect(challenge.qrData, idxUrl);
      expect(challenge.qrPng, [137, 80, 78, 71, 1, 2, 3]);

      final first = await auth.pollQrChallenge(challenge);
      expect(first.phase, QrPhase.scanned);

      final second = await auth.pollQrChallenge(challenge);
      expect(second.phase, QrPhase.confirmed, reason: second.message);
      expect(second.account?.uid, '9988');
      expect(second.account?.nickname, '汽水测试');
      expect(second.account?.cookie, contains('sid_guard=SID1'));
      expect(second.account?.cookie, contains('sessionid_ss=SS1'));
    });

    test('汽水：确认后没有 session_cookie 时跟随 redirect_url 收 Cookie 重试', () async {
      const idxUrl = 'https://bff-pc.qishui.com/ucenter_web/app/sdk-next?token=T2';
      const redirect = 'https://bff-pc.qishui.com/ucenter_web/passport/redirect?next=https://api.qishui.com';
      final http = _FakeHttp((req) async {
        if (req.url.contains('/passport/web/get_qrcode/')) {
          return _res(200,
              '{"data":{"error_code":0,"token":"T2","is_frontier":true,"qrcode_index_url":"$idxUrl"}}');
        }
        if (req.url.contains('/passport/web/check_qrconnect/')) {
          return _res(200,
              '{"data":{"error_code":0,"status":"confirmed","redirect_url":"$redirect"}}');
        }
        if (req.url == redirect) {
          expect(req.cookie, contains('passport_csrf_token=CSRF2'));
          return _res(302, '', location: 'https://api.qishui.com/', setCookies: [
            'sessionid_ss=SESSION2; Domain=.qishui.com; Path=/',
            'sid_guard=SIDGUARD2; Domain=.qishui.com; Path=/',
          ]);
        }
        if (req.url == 'https://api.qishui.com/') {
          return _res(200, 'ok', contentType: 'text/html');
        }
        if (req.url.startsWith('https://api.qishui.com/luna/pc/me?aid=386088')) {
          expect(req.cookie, contains('sessionid_ss=SESSION2'));
          return _res(200, '{"my_info":{"uid":"77","nickname":"RedirectUser"}}');
        }
        fail('unexpected ${req.method} ${req.url}');
      });
      // 先注入 csrf Cookie：重新模拟一次带 Set-Cookie 的出码。
      final wrapped = _FakeHttp((req) async {
        if (req.url.contains('/passport/web/get_qrcode/')) {
          final r = await http.get(req.url, headers: req.headers);
          return HttpResult(
            statusCode: r.statusCode,
            location: r.location,
            contentType: r.contentType,
            bytes: r.bytes,
            text: r.text,
            setCookies: const ['passport_csrf_token=CSRF2; Domain=.qishui.com; Path=/'],
          );
        }
        return http.get(req.url,
            headers: req.headers, followRedirects: false);
      });
      final auth = QishuiAuth(http: _MethodForwardHttp(wrapped, http));
      final challenge = await auth.createQrChallenge();
      final result = await auth.pollQrChallenge(challenge);
      expect(result.phase, QrPhase.confirmed, reason: result.message);
      expect(result.account?.uid, '77');
      expect(result.account?.cookie, contains('sessionid_ss=SESSION2'));
      expect(result.account?.cookie, contains('sid_guard=SIDGUARD2'));
    });
  });

  test('汽水 2046 短信二次验证给出明确降级提示而非一直等待', () async {
    final http = _FakeHttp((req) async {
      if (req.url.contains('/passport/web/get_qrcode/')) {
        return _res(200,
            '{"data":{"error_code":0,"token":"T3","is_frontier":false,"qrcode_index_url":"https://bff-pc.qishui.com/x?token=T3"}}');
      }
      if (req.url.contains('/passport/web/check_qrconnect/')) {
        return _res(200,
            '{"data":{"error_code":2046,"status":"scanned","account_flow":"verify","description":"短信验证"}}');
      }
      fail('unexpected ${req.method} ${req.url}');
    });
    final auth = QishuiAuth(http: http);
    final challenge = await auth.createQrChallenge();
    final result = await auth.pollQrChallenge(challenge);
    expect(result.phase, QrPhase.failed);
    expect(result.message, contains('二次验证'));
  });
}

class _MethodForwardHttp extends AuthHttpClient {
  final AuthHttpClient getOnly;
  final AuthHttpClient postOnly;
  _MethodForwardHttp(this.getOnly, this.postOnly);

  @override
  Future<HttpResult> get(
    String url, {
    Map<String, String>? headers,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) =>
      getOnly.get(url, headers: headers, timeout: timeout, followRedirects: followRedirects);

  @override
  Future<HttpResult> post(
    String url, {
    Map<String, String>? headers,
    String? body,
    Duration timeout = const Duration(seconds: 15),
    bool followRedirects = true,
    int maxBytes = 0,
  }) =>
      postOnly.post(url, headers: headers, body: body, timeout: timeout);
}