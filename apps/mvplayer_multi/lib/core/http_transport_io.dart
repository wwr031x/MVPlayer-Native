import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'http_transport_common.dart';
import 'http_transport_stub.dart' show HttpResult;

Future<HttpResult> httpGet(
  String url, {
  Map<String, String>? headers,
  Duration timeout = const Duration(seconds: 15),
  bool followRedirects = true,
  int maxBytes = 0,
}) async {
  final client = HttpClient()
    ..connectionTimeout = timeout
    ..idleTimeout = const Duration(seconds: 10);
  try {
    final request = await client.getUrl(Uri.parse(url)).timeout(timeout);
    request.followRedirects = followRedirects;
    request.headers.set(HttpHeaders.userAgentHeader, kDesktopUserAgent);
    request.headers.set(HttpHeaders.acceptEncodingHeader, 'gzip, identity');
    headers?.forEach((k, v) => request.headers.set(k, v));
    final response = await request.close().timeout(timeout);
    final builder = BytesBuilder(copy: false);
    await for (final chunk in response.timeout(timeout)) {
      builder.add(chunk);
      if (maxBytes > 0 && builder.length >= maxBytes) break;
    }
    final bytes = builder.takeBytes();
    final contentType = response.headers.value(HttpHeaders.contentTypeHeader) ?? '';
    final text = _decode(bytes, contentType);
    final cookies = response.headers[HttpHeaders.setCookieHeader] ?? const <String>[];
    return HttpResult(
      statusCode: response.statusCode,
      location: response.headers.value(HttpHeaders.locationHeader),
      contentType: contentType,
      bytes: bytes,
      text: text,
      setCookies: List<String>.unmodifiable(cookies),
    );
  } on TimeoutException {
    throw const HttpFetchException('网络请求超时，请检查网络后重试');
  } on SocketException catch (e) {
    throw HttpFetchException('网络连接失败：${e.message}');
  } on HandshakeException {
    throw const HttpFetchException('HTTPS 握手失败，请检查系统时间或网络环境');
  } on HttpException catch (e) {
    throw HttpFetchException('网络请求异常：${e.message}');
  } finally {
    client.close(force: true);
  }
}

String _decode(Uint8List bytes, String contentType) {
  final lower = contentType.toLowerCase();
  if (lower.contains('audio/') || lower.contains('image/') || lower.contains('octet-stream')) {
    return '';
  }
  return utf8.decode(bytes, allowMalformed: true);
}

/// 尝试请求并读取文本，非 2xx 状态码抛出带状态码的异常信息。
Future<String> httpGetText(
  String url, {
  Map<String, String>? headers,
  Duration timeout = const Duration(seconds: 15),
}) async {
  final r = await httpGet(url, headers: headers, timeout: timeout);
  if (r.statusCode < 200 || r.statusCode >= 300) {
    throw HttpFetchException('接口返回 ${r.statusCode}');
  }
  return r.text;
}
Future<HttpResult> httpPost(
  String url, {
  Map<String, String>? headers,
  String? body,
  Duration timeout = const Duration(seconds: 15),
  bool followRedirects = true,
  int maxBytes = 0,
}) async {
  final client = HttpClient()
    ..connectionTimeout = timeout
    ..idleTimeout = const Duration(seconds: 10);
  try {
    final request = await client.postUrl(Uri.parse(url)).timeout(timeout);
    request.followRedirects = followRedirects;
    request.headers.set(HttpHeaders.userAgentHeader, kDesktopUserAgent);
    request.headers.set(HttpHeaders.acceptEncodingHeader, 'gzip, identity');
    headers?.forEach((k, v) => request.headers.set(k, v));
    if (body != null) {
      final bytes = utf8.encode(body);
      request.headers.set(HttpHeaders.contentLengthHeader, bytes.length);
      request.add(bytes);
    }
    final response = await request.close().timeout(timeout);
    final builder = BytesBuilder(copy: false);
    await for (final chunk in response.timeout(timeout)) {
      builder.add(chunk);
      if (maxBytes > 0 && builder.length >= maxBytes) break;
    }
    final bytes = builder.takeBytes();
    final contentType = response.headers.value(HttpHeaders.contentTypeHeader) ?? '';
    final cookies = response.headers[HttpHeaders.setCookieHeader] ?? const <String>[];
    return HttpResult(
      statusCode: response.statusCode,
      location: response.headers.value(HttpHeaders.locationHeader),
      contentType: contentType,
      bytes: bytes,
      text: _decode(bytes, contentType),
      setCookies: List<String>.unmodifiable(cookies),
    );
  } on TimeoutException {
    throw const HttpFetchException('网络请求超时，请检查网络后重试');
  } on SocketException catch (e) {
    throw HttpFetchException('网络连接失败：${e.message}');
  } on HandshakeException {
    throw const HttpFetchException('HTTPS 握手失败，请检查系统时间或网络环境');
  } on HttpException catch (e) {
    throw HttpFetchException('网络请求异常：${e.message}');
  } finally {
    client.close(force: true);
  }
}

Future<String> httpPostForm(
  String url, {
  required Map<String, String> form,
  Map<String, String>? headers,
  Duration timeout = const Duration(seconds: 15),
}) async {
  final h = <String, String>{
    'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
    ...?headers,
  };
  final body = form.entries
      .map((e) => '${Uri.encodeQueryComponent(e.key)}=${Uri.encodeQueryComponent(e.value)}')
      .join('&');
  final r = await httpPost(url, headers: h, body: body, timeout: timeout);
  if (r.statusCode < 200 || r.statusCode >= 300) {
    throw HttpFetchException('接口返回 ${r.statusCode}');
  }
  return r.text;
}
