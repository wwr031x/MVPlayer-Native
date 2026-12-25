import 'models.dart';

/// 解析 LRC 歌词文本，支持一行多时间戳，并把译文按时间戳就近合并。
class LrcParser {
  static final RegExp _timeTag = RegExp(r'\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]');

  static List<LyricLine> parse(String? raw, {String? translationRaw}) {
    final lines = _parseSingle(raw);
    if (lines.isEmpty) return const [];
    final trans = _parseSingle(translationRaw);
    if (trans.isEmpty) return lines;

    final result = <LyricLine>[];
    var ti = 0;
    for (final line in lines) {
      String? t;
      while (ti < trans.length && trans[ti].time <= line.time) {
        final cur = trans[ti];
        final diff = (line.time - cur.time).abs();
        if (cur.text.isNotEmpty && diff <= const Duration(milliseconds: 350)) {
          t = cur.text;
        } else if (diff > const Duration(milliseconds: 350) &&
            cur.time < line.time - const Duration(seconds: 1)) {
          ti++;
          continue;
        }
        break;
      }
      if (t == null && ti < trans.length && trans[ti].text.isNotEmpty) {
        final diff = (trans[ti].time - line.time).abs();
        if (diff <= const Duration(milliseconds: 350)) t = trans[ti].text;
      }
      result.add(line.withTranslation(t));
    }
    return result;
  }

  static List<LyricLine> _parseSingle(String? raw) {
    if (raw == null || raw.trim().isEmpty) return const [];
    final out = <LyricLine>[];
    for (final rawLine in raw.split('\n')) {
      final line = rawLine.trim();
      if (line.isEmpty) continue;
      final matches = _timeTag.allMatches(line).toList();
      if (matches.isEmpty) continue;
      final text = line.replaceAll(_timeTag, '').trim();
      // 过滤纯 "作词: xx" 这类元信息行仍保留（部分用户喜欢看），空文本跳过。
      if (text.isEmpty) continue;
      for (final m in matches) {
        final min = int.tryParse(m.group(1) ?? '') ?? 0;
        final sec = int.tryParse(m.group(2) ?? '') ?? 0;
        final fracRaw = m.group(3) ?? '';
        final ms = fracRaw.isEmpty
            ? 0
            : int.parse(fracRaw.padRight(3, '0').substring(0, 3));
        out.add(LyricLine(
          time: Duration(minutes: min, seconds: sec, milliseconds: ms),
          text: text,
        ));
      }
    }
    out.sort((a, b) => a.time.compareTo(b.time));
    return out;
  }
}

/// 解码 HTML 实体（QQ 歌词接口返回实体转义文本）。
String decodeHtmlEntities(String input) {
  var s = input;
  s = s.replaceAll('&apos;', "'").replaceAll('&#39;', "'");
  s = s.replaceAll('&quot;', '"').replaceAll('&ldquo;', '“').replaceAll('&rdquo;', '”');
  s = s.replaceAll('&nbsp;', ' ');
  s = s.replaceAllMapped(RegExp(r'&#(\d+);'), (m) {
    final code = int.tryParse(m.group(1) ?? '');
    return code == null ? m.group(0)! : String.fromCharCode(code);
  });
  s = s.replaceAllMapped(RegExp(r'&#x([0-9a-fA-F]+);'), (m) {
    final code = int.tryParse(m.group(1) ?? '', radix: 16);
    return code == null ? m.group(0)! : String.fromCharCode(code);
  });
  s = s.replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&amp;', '&');
  return s;
}

/// 演示音轨的内置原创歌词（中英对照，用于展示滚动歌词效果）。
List<LyricLine> demoLyrics() {
  const data = <List<String>>[
    ['0.0', '霓虹在表盘上缓缓苏醒', 'Neon wakes slowly on the dial'],
    ['2.5', '把夜色折成一圈光晕', 'Folding the night into a halo of light'],
    ['5.0', '指尖划过莫比乌斯的边界', 'Fingertips trace the edge of Möbius'],
    ['7.5', '旋律沿着环面无限延伸', 'The melody runs endless along the loop'],
    ['10.0', '节拍落下 像星尘散开', 'The beat drops, stardust scatters'],
    ['12.5', '每一次呼吸都与鼓点重合', 'Every breath aligns with the drum'],
    ['15.0', '封面里的色彩开始流动', 'Colors inside the cover start to flow'],
    ['17.5', '把此刻的心跳写成副歌', 'Turn this heartbeat into a chorus'],
    ['20.0', '穿过声场 穿过城市的光', 'Through the sound field and city lights'],
    ['22.5', '让音乐在掌心里发烫', 'Let the music burn in your palm'],
    ['25.0', '当最后一个音符落下', 'When the final note falls'],
    ['27.5', '循环仍在继续 不曾停下', 'The loop keeps turning, never ends'],
    ['30.0', 'MVPlayer · 让每一帧音乐可见', 'MVPlayer · Make every note visible'],
  ];
  return data.map((e) {
    final sec = double.tryParse(e[0]) ?? 0;
    return LyricLine(
      time: Duration(milliseconds: (sec * 1000).round()),
      text: e[1],
      translation: e[2],
    );
  }).toList();
}