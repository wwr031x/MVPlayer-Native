import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'package:crypto/crypto.dart' as crypto;
import 'package:pointycastle/export.dart' as pc;

const String _presetKey = '0CoJUm6Qyw8W8jud';
const String _ivText = '0102030405060708';
const String _eapiKey = 'e82ckenh8dichen8';
const String _eapiSep = '-36cd479b6b5-';
const String _modulusHex =
    '00e0b509f6259df8642dbc35662901477df22677ec152b5ff68ace615bb7b725152b3ab17a876aea8a5aa76d2e417629ec4ee341f56135fccf695280104e0312ecbda92557c93870114af6c9d05c4f7f0c3685b7a46bee255932575cce10b424d813cfe4875d3e82047b97ddef52741d546b8e289dc6935b3ece0462db0a22b8e7';
final BigInt _rsaModulus = BigInt.parse(_modulusHex, radix: 16);
final BigInt _rsaExponent = BigInt.from(65537);

String md5Hex(String text) =>
    crypto.md5.convert(utf8.encode(text)).toString();

String randomHex(int bytes) {
  final rnd = Random.secure();
  final sb = StringBuffer();
  for (var i = 0; i < bytes; i++) {
    sb.write(rnd.nextInt(256).toRadixString(16).padLeft(2, '0'));
  }
  return sb.toString();
}

Uint8List _aesEncryptPkcs7(
  List<int> data,
  List<int> key, {
  Uint8List? iv,
}) {
  final cipher = iv == null
      ? pc.ECBBlockCipher(pc.AESEngine())
      : pc.CBCBlockCipher(pc.AESEngine());
  final padded = pc.PaddedBlockCipherImpl(pc.PKCS7Padding(), cipher);
  final params = iv == null
      ? pc.PaddedBlockCipherParameters(pc.KeyParameter(Uint8List.fromList(key)), null)
      : pc.PaddedBlockCipherParameters(
          pc.ParametersWithIV(pc.KeyParameter(Uint8List.fromList(key)), iv),
          null,
        );
  padded.init(true, params);
  return padded.process(Uint8List.fromList(data));
}

String _aesBase64(String text, String key) {
  final out = _aesEncryptPkcs7(
    utf8.encode(text),
    utf8.encode(key),
    iv: Uint8List.fromList(utf8.encode(_ivText)),
  );
  return base64.encode(out);
}

String _aesEcbHex(String text) {
  final out = _aesEncryptPkcs7(utf8.encode(text), utf8.encode(_eapiKey));
  final sb = StringBuffer();
  for (final b in out) {
    sb.write(b.toRadixString(16).padLeft(2, '0'));
  }
  return sb.toString();
}

/// 网易云 weapi 的裸模幂 RSA：明文是 secret 反转后的 UTF-8 字节，输出定长 256 位十六进制。
String _rsaEncryptSecret(String secret) {
  final reversed = secret.split('').reversed.join();
  final bytes = utf8.encode(reversed);
  var m = BigInt.zero;
  for (final b in bytes) {
    m = (m << 8) | BigInt.from(b);
  }
  final c = m.modPow(_rsaExponent, _rsaModulus);
  return c.toRadixString(16).padLeft(256, '0');
}

class WeapiPayload {
  final String params;
  final String encSecKey;
  const WeapiPayload(this.params, this.encSecKey);
}

/// 生成网易云 weapi 表单：
/// 外层 AES(内层 AES(json, presetKey), randomSecret) + RSA(randomSecret)。
WeapiPayload buildWeapiPayload(
  Map<String, dynamic> payload, {
  String csrfToken = '',
}) {
  final body = <String, dynamic>{...payload, 'csrf_token': csrfToken};
  final secret = randomHex(8);
  final json = jsonEncode(body);
  final p1 = _aesBase64(json, _presetKey);
  final p2 = _aesBase64(p1, secret);
  return WeapiPayload(p2, _rsaEncryptSecret(secret));
}

class EapiPayload {
  final String params;
  const EapiPayload(this.params);
}

/// 生成网易云 eapi 表单：AES-128-ECB(path-sep-json-sep-md5, eapiKey) 的十六进制。
EapiPayload buildEapiPayload(String path, Map<String, dynamic> payload) {
  final json = jsonEncode(payload);
  final digest = md5Hex('nobody${path}use${json}md5forencrypt');
  final raw = '$path$_eapiSep$json$_eapiSep$digest';
  return EapiPayload(_aesEcbHex(raw));
}

// 仅用于单元测试核验：把关键中间值暴露为纯函数。
String debugWeapiEcbBase64(String text, String key) => _aesBase64(text, key);

String debugRsaEncryptSecret(String secret) => _rsaEncryptSecret(secret);
