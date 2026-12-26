import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

/// 从音频文件读取到的基础标签（任一字段为空表示文件里没有该标签）。
class LocalAudioTags {
  final String? title;
  final String? artist;
  final String? album;

  const LocalAudioTags({this.title, this.artist, this.album});

  bool get isNotEmpty => !isEmpty;

  bool get isEmpty =>
      (title == null || title!.trim().isEmpty) &&
      (artist == null || artist!.trim().isEmpty) &&
      (album == null || album!.trim().isEmpty);
}

/// 读取本地音频标签：ID3v2（MP3）、FLAC Vorbis Comment、MP4/M4A ilst。
/// 任意解析失败返回 null，由调用方回退到文件名解析，绝不抛出。
LocalAudioTags? readLocalAudioTags(String filePath) {
  try {
    final file = File(filePath);
    if (!file.existsSync()) return null;
    final length = file.lengthSync();
    if (length <= 16) return null;
    final ext = _ext(filePath);
    if (ext == '.mp3') {
      final tags = _readId3v2(file, length);
      if (tags != null && tags.isNotEmpty) return tags;
    }
    if (ext == '.flac') {
      final tags = _readFlac(file, length);
      if (tags != null && tags.isNotEmpty) return tags;
    }
    if (ext == '.m4a' || ext == '.mp4' || ext == '.aac' || ext == '.mov') {
      final tags = _readMp4(file, length);
      if (tags != null && tags.isNotEmpty) return tags;
    }
    // 扩展名不可靠时按魔数兜底。
    final head = _readHead(file, 64);
    if (head.length >= 4) {
      if (head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33) {
        return _readId3v2(file, length);
      }
      if (head[0] == 0x66 && head[1] == 0x4C && head[2] == 0x61 && head[3] == 0x43) {
        return _readFlac(file, length);
      }
    }
  } catch (_) {
    return null;
  }
  return null;
}

String _ext(String path) {
  final dot = path.lastIndexOf('.');
  if (dot < 0) return '';
  final slash = path.lastIndexOf(Platform.pathSeparator);
  if (dot < slash) return '';
  return path.substring(dot).toLowerCase();
}

Uint8List _readHead(File file, int maxBytes) {
  final raf = file.openSync();
  try {
    final len = file.lengthSync().clamp(0, maxBytes).toInt();
    return raf.readSync(len);
  } finally {
    raf.closeSync();
  }
}

String _clean(String s) {
  var out = s.replaceAll('\u0000', ' ').replaceAll(RegExp(r'\s+'), ' ').trim();
  return out;
}

LocalAudioTags? _readId3v2(File file, int fileLength) {
  const maxTag = 1024 * 1024;
  final head = _readHead(file, 10);
  if (head.length < 10 || head[0] != 0x49 || head[1] != 0x44 || head[2] != 0x33) return null;
  final major = head[3];
  if (major != 2 && major != 3 && major != 4) return null;
  final flags = head[5];
  final size = ((head[6] & 0x7F) << 21) |
      ((head[7] & 0x7F) << 14) |
      ((head[8] & 0x7F) << 7) |
      (head[9] & 0x7F);
  if (size <= 0 || size > maxTag) return null;
  final total = (10 + size).clamp(0, fileLength).toInt();
  final raf = file.openSync();
  late Uint8List data;
  try {
    raf.setPositionSync(0);
    data = raf.readSync(total);
  } finally {
    raf.closeSync();
  }
  var offset = 10;
  if ((flags & 0x40) != 0) {
    if (major == 3 && offset + 4 <= data.length) {
      final extSize = _u32be(data, offset);
      offset += 4 + extSize;
    } else if (major == 4 && offset + 4 <= data.length) {
      final extSize = _synchsafe(data, offset);
      offset += extSize;
    }
  }
  String? title;
  String? artist;
  String? album;
  while (offset < data.length) {
    String id;
    int frameSize;
    int headerSize;
    if (major == 2) {
      if (offset + 6 > data.length) break;
      id = String.fromCharCodes(data.sublist(offset, offset + 3));
      if (id.codeUnitAt(0) == 0) break;
      frameSize = (data[offset + 3] << 16) | (data[offset + 4] << 8) | data[offset + 5];
      headerSize = 6;
    } else {
      if (offset + 10 > data.length) break;
      id = String.fromCharCodes(data.sublist(offset, offset + 4));
      if (id.codeUnitAt(0) == 0) break;
      frameSize = major == 4
          ? _synchsafe(data, offset + 4)
          : _u32be(data, offset + 4);
      headerSize = 10;
    }
    if (frameSize <= 0 || offset + headerSize + frameSize > data.length) break;
    final body = data.sublist(offset + headerSize, offset + headerSize + frameSize);
    final targetId = major == 2
        ? (id == 'TT2' ? 'TIT2' : id == 'TP1' ? 'TPE1' : id == 'TAL' ? 'TALB' : id)
        : id;
    if (targetId == 'TIT2' || targetId == 'TPE1' || targetId == 'TALB') {
      final text = _decodeId3Text(body);
      if (text != null && text.isNotEmpty) {
        if (targetId == 'TIT2') title ??= text;
        if (targetId == 'TPE1') artist ??= text;
        if (targetId == 'TALB') album ??= text;
      }
    }
    offset += headerSize + frameSize;
    if (title != null && artist != null && album != null) break;
  }
  return LocalAudioTags(title: title, artist: artist, album: album);
}

int _u32be(Uint8List d, int o) =>
    ((d[o] & 0xFF) << 24) | ((d[o + 1] & 0xFF) << 16) | ((d[o + 2] & 0xFF) << 8) | (d[o + 3] & 0xFF);

int _synchsafe(Uint8List d, int o) =>
    ((d[o] & 0x7F) << 21) |
    ((d[o + 1] & 0x7F) << 14) |
    ((d[o + 2] & 0x7F) << 7) |
    (d[o + 3] & 0x7F);

int _u32le(Uint8List d, int o) =>
    (d[o] & 0xFF) | ((d[o + 1] & 0xFF) << 8) | ((d[o + 2] & 0xFF) << 16) | ((d[o + 3] & 0xFF) << 24);

String? _decodeId3Text(Uint8List body) {
  if (body.isEmpty) return null;
  final encoding = body[0];
  final payload = body.sublist(1);
  String text;
  if (encoding == 0) {
    text = latin1.decode(payload, allowInvalid: true);
  } else if (encoding == 3) {
    text = utf8.decode(payload, allowMalformed: true);
  } else {
    text = _decodeUtf16(payload, bigEndianDefault: encoding == 2);
  }
  text = _clean(text);
  return text.isEmpty ? null : text;
}

String _decodeUtf16(Uint8List bytes, {required bool bigEndianDefault}) {
  var start = 0;
  var bigEndian = bigEndianDefault;
  if (bytes.length >= 2) {
    if (bytes[0] == 0xFF && bytes[1] == 0xFE) {
      bigEndian = false;
      start = 2;
    } else if (bytes[0] == 0xFE && bytes[1] == 0xFF) {
      bigEndian = true;
      start = 2;
    }
  }
  final units = <int>[];
  for (var i = start; i + 1 < bytes.length; i += 2) {
    final u = bigEndian
        ? (bytes[i] << 8) | bytes[i + 1]
        : bytes[i] | (bytes[i + 1] << 8);
    if (u == 0) {
      // 多值标签用 0 分隔，转成 " / "。
      if (units.isNotEmpty && units.last != 0x20) units.addAll([0x20, 0x2F, 0x20]);
      continue;
    }
    units.add(u);
  }
  // 去掉末尾分隔符
  while (units.length >= 3 &&
      units[units.length - 3] == 0x20 &&
      units[units.length - 2] == 0x2F &&
      units[units.length - 1] == 0x20) {
    units.removeRange(units.length - 3, units.length);
  }
  try {
    return String.fromCharCodes(units);
  } catch (_) {
    return '';
  }
}

LocalAudioTags? _readFlac(File file, int fileLength) {
  const maxRead = 1024 * 1024;
  final total = fileLength.clamp(0, maxRead).toInt();
  final raf = file.openSync();
  late Uint8List data;
  try {
    raf.setPositionSync(0);
    data = raf.readSync(total);
  } finally {
    raf.closeSync();
  }
  if (data.length < 8 ||
      data[0] != 0x66 ||
      data[1] != 0x4C ||
      data[2] != 0x61 ||
      data[3] != 0x43) {
    return null;
  }
  var offset = 4;
  while (offset + 4 <= data.length) {
    final header = data[offset];
    final last = (header & 0x80) != 0;
    final type = header & 0x7F;
    final len = ((data[offset + 1] & 0xFF) << 16) |
        ((data[offset + 2] & 0xFF) << 8) |
        (data[offset + 3] & 0xFF);
    offset += 4;
    if (offset + len > data.length) break;
    if (type == 4) {
      return _parseVorbisComment(data.sublist(offset, offset + len));
    }
    offset += len;
    if (last) break;
  }
  return null;
}

LocalAudioTags? _parseVorbisComment(Uint8List block) {
  try {
    var o = 0;
    if (o + 4 > block.length) return null;
    final vendorLen = _u32le(block, o);
    o += 4 + vendorLen;
    if (o + 4 > block.length) return null;
    final count = _u32le(block, o);
    o += 4;
    String? title;
    String? artist;
    String? album;
    for (var i = 0; i < count && o + 4 <= block.length; i++) {
      final len = _u32le(block, o);
      o += 4;
      if (len < 0 || o + len > block.length) break;
      final entry = utf8.decode(block.sublist(o, o + len), allowMalformed: true);
      o += len;
      final eq = entry.indexOf('=');
      if (eq <= 0) continue;
      final key = entry.substring(0, eq).toUpperCase();
      final value = _clean(entry.substring(eq + 1));
      if (value.isEmpty) continue;
      if (key == 'TITLE') title ??= value;
      if (key == 'ARTIST') artist ??= value;
      if (key == 'ALBUM') album ??= value;
    }
    return LocalAudioTags(title: title, artist: artist, album: album);
  } catch (_) {
    return null;
  }
}

LocalAudioTags? _readMp4(File file, int fileLength) {
  const maxRead = 8 * 1024 * 1024;
  final total = fileLength.clamp(0, maxRead).toInt();
  final raf = file.openSync();
  late Uint8List data;
  try {
    raf.setPositionSync(0);
    data = raf.readSync(total);
  } finally {
    raf.closeSync();
  }
  if (data.length < 12) return null;
  final ftyp = String.fromCharCodes(data.sublist(4, 8));
  if (ftyp != 'ftyp') return null;
  final out = <String, String>{};
  _scanAtoms(data, 0, data.length, out, 0);
  final title = _clean(out['©nam'] ?? '');
  final artist = _clean(out['©ART'] ?? '');
  final album = _clean(out['©alb'] ?? '');
  return LocalAudioTags(
    title: title.isEmpty ? null : title,
    artist: artist.isEmpty ? null : artist,
    album: album.isEmpty ? null : album,
  );
}

void _scanAtoms(Uint8List d, int start, int end, Map<String, String> out, int depth) {
  if (depth > 8) return;
  var o = start;
  while (o + 8 <= end) {
    var size = _u32be(d, o);
    final type = String.fromCharCodes(d.sublist(o + 4, o + 8));
    var header = 8;
    if (size == 1) {
      if (o + 16 > end) break;
      final hi = _u32be(d, o + 8);
      final lo = _u32be(d, o + 12);
      size = (hi << 32) | lo;
      header = 16;
    } else if (size == 0) {
      size = end - o;
    }
    if (size < header || o + size > end) break;
    final bodyStart = o + header;
    final bodyEnd = o + size;
    if (type == 'moov' || type == 'udta' || type == 'ilst' || type == 'trak' || type == 'mdia') {
      _scanAtoms(d, bodyStart, bodyEnd, out, depth + 1);
    } else if (type == 'meta') {
      // meta 有 4 字节 version/flags
      _scanAtoms(d, bodyStart + 4, bodyEnd, out, depth + 1);
    } else if (type.startsWith('©') || const {'----', 'aART', 'trkn'}.contains(type)) {
      final value = _extractDataAtom(d, bodyStart, bodyEnd);
      if (value != null && value.isNotEmpty) out[type] = value;
    }
    o = bodyEnd;
  }
}

String? _extractDataAtom(Uint8List d, int start, int end) {
  var o = start;
  while (o + 16 <= end) {
    final size = _u32be(d, o);
    final type = String.fromCharCodes(d.sublist(o + 4, o + 8));
    if (size < 16 || o + size > end) break;
    if (type == 'data') {
      return utf8.decode(d.sublist(o + 16, o + size), allowMalformed: true);
    }
    o += size;
  }
  return null;
}