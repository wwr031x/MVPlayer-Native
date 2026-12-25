String fmtDuration(Duration d) {
  final neg = d.isNegative;
  final total = d.inSeconds.abs();
  final m = total ~/ 60;
  final s = total % 60;
  final text = '${m.toString().padLeft(2, '0')}:${s.toString().padLeft(2, '0')}';
  return neg ? '-$text' : text;
}

String fmtDurationLong(Duration d) {
  final h = d.inHours;
  final m = d.inMinutes.remainder(60);
  final s = d.inSeconds.remainder(60);
  if (h > 0) {
    return '${h.toString().padLeft(2, '0')}:${m.toString().padLeft(2, '0')}:${s.toString().padLeft(2, '0')}';
  }
  return fmtDuration(d);
}