import 'dart:convert';
import 'dart:math';

import 'http_transport.dart';

const String kQishuiOpenBase = 'https://open.douyin.com/api/luna/v1/platform';
const String kQishuiTokenUrl =
    'https://open.qishui.com/api/luna/v1/platform/client/token/get/';
const String kQishuiPcBase = 'https://api.qishui.com/luna/pc';
const String kQishuiSeoUrl = 'https://api.qishui.com/luna/h5/seo_track';
const String kQishuiSeoBetaUrl = 'https://beta-luna.douyin.com/luna/h5/seo_track';
const String kQishuiDzReferer = 'https://www.douyin.com/';
const String kQishuiReferer = 'https://www.qishui.com/';
const String kQishuiOpenUa = 'LunaOpenSDK/1.0.10';
const String kQishuiPcUa = 'LunaPC/3.0.0(290101097)';

final String qishuiDeviceId = () {
  final rnd = Random.secure();
  final sb = StringBuffer();
  sb.write(1 + rnd.nextInt(8));
  for (var i = 0; i < 18; i++) {
    sb.write(rnd.nextInt(10));
  }
  return sb.toString();
}();

String qishuiCommonQuery() {
  final now = DateTime.now().millisecondsSinceEpoch ~/ 1000;
  final nonce = Random().nextInt(65536);
  final params = <String, String>{
    'aid': '765213',
    'app_id': '765213',
    'app_name': 'byte_autoservice_lite',
    'version_code': '100010',
    'version_name': '1.0.10',
    'channel': 'bydSong',
    'sdk_aid': '753999',
    'caller_name': 'luna_open_sdk',
    'sdk_version_code': '100000100',
    'sdk_version_name': '0.0.1',
    'sdk_channel': 'Test',
    'vehicle_type': 'BYD',
    'device_brand': 'BYD',
    'device_type': 'BYD',
    'device_platform': 'android',
    'resolution': '1920x1080',
    'os_version': '13',
    'ac': 'wifi',
    'device_id': qishuiDeviceId,
    'did': qishuiDeviceId,
    'iid': qishuiDeviceId,
    'vehicle_id': 'qishui-$qishuiDeviceId',
    '_timestamp': '$now',
    '_nonce': '$nonce',
  };
  return params.entries
      .map((e) =>
          '${Uri.encodeQueryComponent(e.key)}=${Uri.encodeQueryComponent(e.value)}')
      .join('&');
}

/// 抖音/汽水 passport 网页接口所需的固定参数。
/// 不要附加伪造的 msToken / device_id，否则会触发 error_code=7 风控。
String qishuiPassportQuery() => const [
      'passport_jssdk_version=2.4.13',
      'passport_jssdk_type=normal',
      'is_from_ttaccountsdk=1',
      'aid=386088',
      'language=zh',
      'account_sdk_source=web',
      'p_js_v=2.4.13',
      'p_js_t=pro',
      'p_zt=3.3.5',
      'p_ver=1.0.29',
      'device_platform=PC',
      'version_code=3.5.2',
    ].join('&');

class QishuiTokenMissing implements Exception {
  final String message;
  const QishuiTokenMissing(this.message);
  @override
  String toString() => message;
}

String? _token;
DateTime _tokenAt = DateTime.fromMillisecondsSinceEpoch(0);

Future<void> resetQishuiTokenForTest() async {
  _token = null;
  _tokenAt = DateTime.fromMillisecondsSinceEpoch(0);
}

Future<String> qishuiClientToken({bool force = false}) async {
  if (!force &&
      _token != null &&
      DateTime.now().difference(_tokenAt).inMinutes < 25) {
    return _token!;
  }
  final url =
      '$kQishuiTokenUrl?${qishuiCommonQuery()}&trigger_type=cold_start';
  final res = await httpGet(
    url,
    headers: const {
      'User-Agent': kQishuiOpenUa,
      'Referer': kQishuiDzReferer,
    },
    timeout: const Duration(seconds: 10),
  );
  if (res.statusCode != 200) {
    throw QishuiTokenMissing('汽水 token 接口返回 ${res.statusCode}');
  }
  final root = _asMap(jsonDecode(res.text));
  final body = _asMap(root['body']);
  final token = '${body['client_token'] ?? root['client_token'] ?? ''}'.trim();
  if (token.isEmpty) {
    throw const QishuiTokenMissing('汽水 client_token 为空');
  }
  _token = token;
  _tokenAt = DateTime.now();
  return token;
}

Future<Map<String, dynamic>> qishuiOpenCall(
  String endpoint,
  Map<String, dynamic> body, {
  bool retry = true,
}) async {
  final token = await qishuiClientToken();
  final url = '$kQishuiOpenBase$endpoint?${qishuiCommonQuery()}';
  final res = await httpPost(
    url,
    headers: {
      'User-Agent': kQishuiOpenUa,
      'Referer': kQishuiDzReferer,
      'Content-Type': 'application/json; charset=UTF-8',
      'access-token': token,
    },
    body: jsonEncode(body),
    timeout: const Duration(seconds: 10),
  );
  if (res.statusCode < 200 || res.statusCode >= 300) {
    throw HttpFetchException('汽水接口返回 ${res.statusCode}');
  }
  final root = _asMap(jsonDecode(res.text));
  final data = _asMap(root['data']);
  final errNo = (root['err_no'] as num?)?.toInt() ?? 0;
  final dataErr = (data['error_code'] as num?)?.toInt() ?? 0;
  final code = errNo != 0 ? errNo : dataErr;
  if (code == 28001008 && retry) {
    await qishuiClientToken(force: true);
    return qishuiOpenCall(endpoint, body, retry: false);
  }
  if (code != 0) {
    throw HttpFetchException(
        '汽水接口 $endpoint 返回 err_no=$code ${root['err_msg'] ?? data['status_msg'] ?? ''}');
  }
  return data;
}

Future<Map<String, dynamic>?> qishuiFetchSeoTrack(String trackId) async {
  final id = Uri.encodeQueryComponent(trackId);
  final urls = [
    '$kQishuiSeoUrl?track_id=$id&device_platform=web&aid=386088',
    '$kQishuiSeoBetaUrl?track_id=$id&device_platform=web',
  ];
  for (var i = 0; i < urls.length; i++) {
    try {
      final res = await httpGet(
        urls[i],
        headers: const {
          'User-Agent': kDesktopUserAgent,
          'Referer': kQishuiReferer,
        },
        timeout: Duration(milliseconds: i == 0 ? 3500 : 2800),
      );
      if (res.statusCode != 200 || res.text.trim().isEmpty) continue;
      final root = _asMap(jsonDecode(res.text));
      final hasPlayer = root['track_player'] is Map;
      final seoTrack = _asMap(root['seo_track'])['track'];
      if (hasPlayer || seoTrack != null) return root;
    } catch (_) {
      // 主通道失败时继续尝试 beta 通道。
    }
  }
  return null;
}

Map<String, dynamic> qishuiAsMap(Object? v) => _asMap(v);
List<dynamic> qishuiAsList(Object? v) => v is List ? v : const [];

dynamic qishuiAt(dynamic node, String path) {
  dynamic cur = node;
  for (final key in path.split('.')) {
    if (cur is Map) {
      cur = cur[key];
    } else {
      return null;
    }
  }
  return cur;
}

String qishuiStr(dynamic node, String path) => '${qishuiAt(node, path) ?? ''}'.trim();

Map<String, dynamic> _asMap(Object? v) =>
    v is Map ? v.map((k, val) => MapEntry('$k', val)) : <String, dynamic>{};

final RegExp _krcLine = RegExp(r'^\[(\d+),(\d+)\](.*)$');
final RegExp _krcWord = RegExp(r'<\d+,\d+,\d+>');

/// 汽水 krc 逐字歌词转标准 LRC。
String krcToLrc(String krc) {
  final sb = StringBuffer();
  for (final line in krc.replaceAll('\r', '').split('\n')) {
    final m = _krcLine.firstMatch(line);
    if (m == null) continue;
    final ms = int.tryParse(m.group(1) ?? '');
    if (ms == null) continue;
    final clean = m.group(3)!.replaceAll(_krcWord, '').trim();
    if (clean.isEmpty) continue;
    final min = ms ~/ 60000;
    final sec = (ms ~/ 1000) % 60;
    final cs = (ms % 1000) ~/ 10;
    sb.write('[${min.toString().padLeft(2, '0')}:${sec.toString().padLeft(2, '0')}.${cs.toString().padLeft(2, '0')}]$clean\r\n');
  }
  return sb.toString();
}
