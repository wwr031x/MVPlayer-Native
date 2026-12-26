import 'dart:io';

import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

/// 轻量应用日志：写入应用私有数据目录 logs/app.log（1.5MB 轮转一份）。
/// 日志只记录运行事件与错误摘要，绝不写入账号 Cookie / 登录态。
class AppLog {
  AppLog._();

  static File? _file;
  static String _path = '';

  static String get path => _path;

  static Future<void> init() async {
    if (_file != null) return;
    try {
      final support = await getApplicationSupportDirectory();
      final dir = Directory(p.join(support.path, 'MVPlayer', 'logs'));
      if (!await dir.exists()) await dir.create(recursive: true);
      _file = File(p.join(dir.path, 'app.log'));
      _path = _file!.path;
    } catch (_) {
      // 测试环境或缺少路径服务时静默禁用。
    }
  }

  static void info(String message) => _write('INFO', message);

  static void warn(String message) => _write('WARN', message);

  static void error(String message, [Object? error]) =>
      _write('ERROR', error == null ? message : '$message: $error');

  static void _write(String level, String message) {
    final file = _file;
    if (file == null) return;
    try {
      if (file.existsSync() && file.lengthSync() > 1536 * 1024) {
        final old = File('${file.path}.1');
        if (old.existsSync()) old.deleteSync();
        file.renameSync(old.path);
      }
      final now = DateTime.now();
      final ts = '${now.year.toString().padLeft(4, '0')}-'
          '${now.month.toString().padLeft(2, '0')}-'
          '${now.day.toString().padLeft(2, '0')} '
          '${now.hour.toString().padLeft(2, '0')}:'
          '${now.minute.toString().padLeft(2, '0')}:'
          '${now.second.toString().padLeft(2, '0')}';
      final safe = message.replaceAll(RegExp(r'[\r\n]+'), ' ');
      file.writeAsStringSync('$ts [$level] $safe\n', mode: FileMode.append, flush: false);
    } catch (_) {
      // 写日志失败不影响主流程。
    }
  }
}