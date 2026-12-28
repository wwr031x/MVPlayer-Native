import 'dart:io';
import 'dart:typed_data';

import 'accounts.dart';
import 'auth.dart';
import 'http_transport.dart';
import 'models.dart';
import 'platforms.dart';

/// 一次自检的单行结果。
class DoctorLine {
  final String label;
  final bool ok;
  final String detail;
  final Duration elapsed;

  const DoctorLine({
    required this.label,
    required this.ok,
    required this.detail,
    this.elapsed = Duration.zero,
  });

  String get reportLine =>
      '${ok ? '[OK]' : '[FAIL]'} $label · ${elapsed.inMilliseconds}ms · $detail';
}

/// 一次取封面的结果（可注入，便于离线单测）。
class DoctorCover {
  const DoctorCover(this.statusCode, this.bytes);

  final int statusCode;
  final Uint8List bytes;
}

typedef DoctorAuthLookup = PlatformAuth Function(MusicSource source);
typedef DoctorPlatformLookup = MusicPlatform Function(MusicSource source);
typedef DoctorCoverFetcher = Future<DoctorCover> Function(
  String url,
  Map<String, String> headers,
  Duration timeout,
);

/// 网络与接口自检：在「用户真实设备与网络」上逐项跑一遍
/// 二维码创建 → 轮询 → 搜索 → 封面取图，把失败点变成可读结论。
///
/// 用途：安卓端出现「四个平台都登录不了 / 封面拿不到」时，
/// 用户点一次自检就能定位是 DNS/HTTPS 不通、二维码接口失败、轮询失败、
/// 还是封面 CDN 拒绝请求，不必靠猜。
class NetDoctor {
  NetDoctor({
    this.timeout = const Duration(seconds: 12),
    DoctorAuthLookup? authOf,
    DoctorPlatformLookup? platformOf,
    DoctorCoverFetcher? coverFetch,
  })  : _authOf = authOf,
        _platformOf = platformOf,
        _coverFetch = coverFetch;

  final Duration timeout;
  final DoctorAuthLookup? _authOf;
  final DoctorPlatformLookup? _platformOf;
  final DoctorCoverFetcher? _coverFetch;

  /// 封面 CDN 需要的 Referer（按域名推导）；无需 Referer 时返回 null。
  static String? coverRefererFor(String url) {
    final host = Uri.tryParse(url)?.host.toLowerCase() ?? '';
    if (host.contains('126.net') || host.contains('163.com')) return 'https://music.163.com/';
    if (host.contains('qq.com') || host.contains('gtimg.cn')) return 'https://y.qq.com/';
    if (host.contains('kugou.com')) return 'https://www.kugou.com/';
    return null;
  }

  static Future<DoctorCover> _httpCoverFetch(
    String url,
    Map<String, String> headers,
    Duration timeout,
  ) async {
    final res = await httpGet(url, headers: headers, timeout: timeout, maxBytes: 8 << 20);
    return DoctorCover(res.statusCode, Uint8List.fromList(res.bytes));
  }

  static const List<MusicSource> platforms = [
    MusicSource.netease,
    MusicSource.qq,
    MusicSource.kugou,
    MusicSource.qishui,
  ];

  /// [onLine] 每完成一项就回调一次，界面可以边跑边显示。
  Future<List<DoctorLine>> run({void Function(DoctorLine)? onLine}) async {
    final lines = <DoctorLine>[];

    void emit(DoctorLine line) {
      lines.add(line);
      onLine?.call(line);
    }

    emit(DoctorLine(
      label: '运行环境',
      ok: true,
      detail: '${Platform.operatingSystem} ${Platform.operatingSystemVersion}',
    ));

    for (final source in platforms) {
      await _checkPlatform(source, emit);
    }
    return lines;
  }

  Future<void> _checkPlatform(MusicSource source, void Function(DoctorLine) emit) async {
    final auth = _authOf?.call(source) ?? AuthProviderRegistry.of(source);
    final label = source.label;

    // 1) 二维码创建（登录第一步）
    QrLoginChallenge? challenge;
    final t0 = DateTime.now();
    try {
      challenge = await auth.createQrChallenge();
      emit(DoctorLine(
        label: '$label · 取二维码',
        ok: true,
        elapsed: DateTime.now().difference(t0),
        detail: 'key=${challenge.key.isEmpty ? '(空)' : '${challenge.key.substring(0, challenge.key.length > 10 ? 10 : challenge.key.length)}…'} '
            'png=${challenge.qrPng?.length ?? 0}B data=${challenge.qrData.isEmpty ? '(无)' : '有'}',
      ));
    } catch (e) {
      emit(DoctorLine(
        label: '$label · 取二维码',
        ok: false,
        elapsed: DateTime.now().difference(t0),
        detail: '$e',
      ));
    }

    // 2) 轮询一次（扫码后拿 Cookie 的通道）
    if (challenge != null) {
      final t1 = DateTime.now();
      try {
        final poll = await auth.pollQrChallenge(challenge);
        emit(DoctorLine(
          label: '$label · 轮询',
          ok: poll.phase == QrPhase.waiting || poll.phase == QrPhase.scanned,
          elapsed: DateTime.now().difference(t1),
          detail: 'phase=${poll.phase} msg=${poll.message}',
        ));
      } catch (e) {
        emit(DoctorLine(
          label: '$label · 轮询',
          ok: false,
          elapsed: DateTime.now().difference(t1),
          detail: '$e',
        ));
      }
    }

    // 3) 搜索（曲库接口）
    final t2 = DateTime.now();
    List<Song> songs = const [];
    try {
      songs = await (_platformOf?.call(source) ?? PlatformRegistry.of(source))
          .search('周杰伦', limit: 2);
      emit(DoctorLine(
        label: '$label · 搜索',
        ok: songs.isNotEmpty,
        elapsed: DateTime.now().difference(t2),
        detail: songs.isEmpty ? '返回 0 条' : '${songs.length} 条 · ${songs.first.title}',
      ));
    } catch (e) {
      emit(DoctorLine(
        label: '$label · 搜索',
        ok: false,
        elapsed: DateTime.now().difference(t2),
        detail: '$e',
      ));
    }

    // 4) 封面取图（带浏览器 UA 的 CoverCache 通道）
    final coverUrl = songs.isEmpty ? '' : (songs.first.coverUrl ?? '');
    if (coverUrl.isEmpty) {
      emit(DoctorLine(
        label: '$label · 封面',
        ok: false,
        detail: songs.isEmpty ? '搜索无结果，跳过' : '搜索结果没有封面地址',
      ));
      return;
    }
    final t3 = DateTime.now();
    Uint8List? bytes;
    String failure = '';
    try {
      // 与界面同一条链路：带浏览器 UA（网易云 CDN 会拒绝 dart:io 默认 UA）。
      final referer = coverRefererFor(coverUrl);
      final res = await (_coverFetch ?? _httpCoverFetch)(
        coverUrl,
        {
          if (referer != null) 'Referer': referer,
          'Accept': 'image/*,*/*;q=0.8',
        },
        timeout,
      );
      bytes = res.bytes;
      if (res.statusCode != 200 || bytes.length <= 64) {
        failure = 'HTTP ${res.statusCode} · ${bytes.length}B';
        bytes = null;
      }
    } catch (e) {
      failure = '$e';
    }
    emit(DoctorLine(
      label: '$label · 封面',
      ok: bytes != null,
      elapsed: DateTime.now().difference(t3),
      detail: bytes == null
          ? '取图失败 · $failure · $coverUrl'
          : '${bytes.length}B · ${coverUrl.substring(0, coverUrl.length > 56 ? 56 : coverUrl.length)}',
    ));
  }

  /// 供「复制报告」使用。
  static String toReport(Iterable<DoctorLine> lines) {
    final buffer = StringBuffer()
      ..writeln('MVPlayer 网络自检报告')
      ..writeln('时间：${DateTime.now().toIso8601String()}');
    for (final line in lines) {
      buffer.writeln(line.reportLine);
    }
    return buffer.toString();
  }
}
