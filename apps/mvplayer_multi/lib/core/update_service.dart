import 'dart:convert';

import 'http_transport.dart';

/// GitHub Release 信息（用于「检查更新」与「更新日志 / 公告」在线合并）。
class ReleaseInfo {
  final String tagName;
  final String name;
  final String body;
  final String htmlUrl;
  final String publishedAt;
  final bool prerelease;
  final List<String> assetNames;

  const ReleaseInfo({
    required this.tagName,
    this.name = '',
    this.body = '',
    this.htmlUrl = '',
    this.publishedAt = '',
    this.prerelease = false,
    this.assetNames = const [],
  });

  String get version => normalizeVersion(tagName);

  factory ReleaseInfo.fromJson(Map<String, dynamic> json) {
    final assets = <String>[];
    final rawAssets = json['assets'];
    if (rawAssets is List) {
      for (final a in rawAssets) {
        if (a is Map && a['name'] != null) assets.add('${a['name']}');
      }
    }
    return ReleaseInfo(
      tagName: '${json['tag_name'] ?? ''}',
      name: '${json['name'] ?? ''}',
      body: '${json['body'] ?? ''}',
      htmlUrl: '${json['html_url'] ?? ''}',
      publishedAt: '${json['published_at'] ?? ''}',
      prerelease: json['prerelease'] == true,
      assetNames: assets,
    );
  }
}

/// 把 "v1.0.7" / "V0.6.0" / "release-0.6.0" 规整为 "1.0.7"。
String normalizeVersion(String raw) {
  var s = raw.trim();
  if (s.startsWith('v') || s.startsWith('V')) s = s.substring(1);
  final m = RegExp(r'(\d+)\.(\d+)(?:\.(\d+))?').firstMatch(s);
  if (m == null) return s;
  final major = m.group(1)!;
  final minor = m.group(2)!;
  final patch = m.group(3) ?? '0';
  return '$major.$minor.$patch';
}

int compareVersions(String a, String b) {
  final pa = normalizeVersion(a).split('.').map((e) => int.tryParse(e) ?? 0).toList();
  final pb = normalizeVersion(b).split('.').map((e) => int.tryParse(e) ?? 0).toList();
  final n = pa.length > pb.length ? pa.length : pb.length;
  for (var i = 0; i < n; i++) {
    final x = i < pa.length ? pa[i] : 0;
    final y = i < pb.length ? pb[i] : 0;
    if (x != y) return x.compareTo(y);
  }
  return 0;
}

List<ReleaseInfo> parseReleases(String body) {
  try {
    final decoded = jsonDecode(body);
    if (decoded is! List) return const [];
    return decoded
        .whereType<Map>()
        .map((e) => ReleaseInfo.fromJson(e.map((k, v) => MapEntry('$k', v))))
        .where((r) => r.tagName.isNotEmpty)
        .toList();
  } catch (_) {
    return const [];
  }
}

/// 从 Release 列表里挑选跨端（macOS / Android / iOS）更新：
/// 只考虑 tag 以 v0. 开头或资产包含 macOS zip 的 Release，取版本号最大者。
ReleaseInfo? pickCrossRelease(List<ReleaseInfo> releases) {
  ReleaseInfo? best;
  for (final r in releases) {
    final tag = r.tagName.toLowerCase();
    final isCross = tag.contains('v0.') ||
        tag.contains('macos') ||
        r.assetNames.any((a) => a.toLowerCase().contains('macos'));
    if (!isCross) continue;
    if (best == null || compareVersions(r.version, best.version) > 0) {
      best = r;
    }
  }
  return best;
}

class UpdateCheckResult {
  final bool hasUpdate;
  final String currentVersion;
  final ReleaseInfo? latest;
  final String message;

  const UpdateCheckResult({
    required this.hasUpdate,
    required this.currentVersion,
    this.latest,
    this.message = '',
  });
}

UpdateCheckResult evaluateUpdate(List<ReleaseInfo> releases, String currentVersion) {
  final latest = pickCrossRelease(releases);
  if (latest == null) {
    return UpdateCheckResult(
      hasUpdate: false,
      currentVersion: currentVersion,
      message: '暂未找到跨端版本发布记录',
    );
  }
  final newer = compareVersions(latest.version, currentVersion) > 0;
  return UpdateCheckResult(
    hasUpdate: newer,
    currentVersion: currentVersion,
    latest: latest,
    message: newer
        ? '发现新版本 v${latest.version}'
        : '当前已是最新版本 v${normalizeVersion(currentVersion)}',
  );
}

/// 拉取 GitHub Releases（失败时返回空列表，由调用方给出提示）。
Future<List<ReleaseInfo>> fetchGithubReleases({
  String repo = 'wwr031x/MVPlayer-Native',
  int perPage = 20,
}) async {
  final res = await httpGet(
    'https://api.github.com/repos/$repo/releases?per_page=$perPage',
    headers: const {
      'Accept': 'application/vnd.github+json',
      'User-Agent': 'MVPlayer-Native',
    },
    timeout: const Duration(seconds: 8),
  );
  if (res.statusCode < 200 || res.statusCode >= 300) {
    throw HttpFetchException('GitHub Releases 接口返回 ${res.statusCode}');
  }
  return parseReleases(res.text);
}