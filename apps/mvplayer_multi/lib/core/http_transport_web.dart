// ignore_for_file: avoid_web_libraries_in_flutter
import 'dart:async';
import 'dart:convert';
import 'dart:html' as html;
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
  try {
    final request = await html.HttpRequest.request(
      url,
      method: 'GET',
      requestHeaders: headers,
      responseType: 'arraybuffer',
    ).timeout(timeout);
    final buffer = request.response as ByteBuffer?;
    final bytes = buffer == null ? <int>[] : buffer.asUint8List();
    final contentType = request.getResponseHeader('content-type') ?? '';
    String text = '';
    if (!contentType.contains('audio/') && !contentType.contains('image/')) {
      try {
        text = utf8.decode(bytes, allowMalformed: true);
      } catch (_) {
        text = '';
      }
    }
    return HttpResult(
      statusCode: request.status ?? 0,
      location: request.getResponseHeader('location'),
      contentType: contentType,
      bytes: bytes,
      text: text,
    );
  } on TimeoutException {
    throw const HttpFetchException('网络请求超时，请检查网络后重试');
  } catch (_) {
    throw const HttpFetchException('浏览器预览模式受跨域限制，无法直接请求音乐接口；请使用 Android / iOS / macOS 客户端');
  }
}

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
  try {
    final request = await html.HttpRequest.request(
      url,
      method: 'POST',
      requestHeaders: headers,
      sendData: body,
      responseType: 'arraybuffer',
    ).timeout(timeout);
    final buffer = request.response as ByteBuffer?;
    final bytes = buffer == null ? <int>[] : buffer.asUint8List();
    final contentType = request.getResponseHeader('content-type') ?? '';
    final text = (contentType.contains('audio/') || contentType.contains('image/'))
        ? ''
        : utf8.decode(bytes, allowMalformed: true);
    return HttpResult(
      statusCode: request.status ?? 0,
      location: request.getResponseHeader('location'),
      contentType: contentType,
      bytes: bytes,
      text: text,
    );
  } on TimeoutException {
    throw const HttpFetchException('网络请求超时，请检查网络后重试');
  } catch (_) {
    throw const HttpFetchException('浏览器预览模式受跨域限制，无法直接请求音乐接口；请使用 Android / iOS / macOS 客户端');
  }
}
