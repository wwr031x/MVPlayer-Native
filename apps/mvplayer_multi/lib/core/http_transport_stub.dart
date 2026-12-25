import 'http_transport_common.dart';

class HttpResult {
  final int statusCode;
  final String? location;
  final String contentType;
  final List<int> bytes;
  final String text;

  const HttpResult({
    required this.statusCode,
    required this.location,
    required this.contentType,
    required this.bytes,
    required this.text,
  });
}

Future<HttpResult> httpGet(
  String url, {
  Map<String, String>? headers,
  Duration timeout = const Duration(seconds: 15),
  bool followRedirects = true,
  int maxBytes = 0,
}) async {
  throw const HttpFetchException('当前平台不支持网络请求');
}