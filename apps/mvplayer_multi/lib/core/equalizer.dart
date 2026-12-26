/// 跨端 10 段均衡器：频率与预设与 Windows 端 Equalizer.cs / Settings.cs 对齐。
library;

const List<double> kEqFrequencies = [
  31,
  62,
  125,
  250,
  500,
  1000,
  2000,
  4000,
  8000,
  16000,
];

const List<String> kEqBandLabels = [
  '31',
  '62',
  '125',
  '250',
  '500',
  '1K',
  '2K',
  '4K',
  '8K',
  '16K',
];

const double kEqMinGain = -12;
const double kEqMaxGain = 12;

class EqPreset {
  final String key;
  final String label;
  final List<double> gains;

  const EqPreset(this.key, this.label, this.gains);
}

/// 22 个预设逐项对齐 Windows v1.0.7 `Settings.Presets`（键名保持跨端旧键以兼容已有本地数据）。
const List<EqPreset> kEqPresets = [
  EqPreset('flat', '平直', [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
  EqPreset('pop', '流行', [-1, -1, 0, 2, 4, 4, 2, 0, -1, -1]),
  EqPreset('rock', '摇滚', [4, 3, 2, 0, -1, -1, 0, 2, 3, 4]),
  EqPreset('vocal', '人声', [-2, -2, -1, 1, 3, 4, 4, 2, 0, -2]),
  EqPreset('bass', '低音增强', [6, 5, 4, 2, 0, 0, 0, 0, 0, 0]),
  EqPreset('treble', '高音增强', [0, 0, 0, 0, 0, 1, 2, 4, 5, 6]),
  EqPreset('soft', '柔和', [2, 1, 0, -1, -2, -2, -1, 0, 1, 2]),
  EqPreset('electronic', '电子', [5, 4, 1, 0, -1, 1, 0, 2, 4, 5]),
  EqPreset('classical', '古典', [3, 2, 1, 0, 0, 0, -1, 1, 2, 3]),
  EqPreset('jazz', '爵士', [3, 2, 1, 2, -1, -1, 0, 1, 2, 3]),
  EqPreset('acoustic', '原声', [-1, 0, 1, 2, 2, 2, 1, 0, -1, -1]),
  EqPreset('midnight', '深夜', [-3, -2, -1, 0, 1, 2, 1, 0, -2, -3]),
  EqPreset('heavybass', '重低音', [8, 7, 5, 2, 0, -1, 0, 0, 0, 0]),
  EqPreset('party', '派对', [5, 4, 2, 0, 1, 2, 3, 4, 4, 3]),
  EqPreset('hiphop', '嘻哈', [7, 6, 3, 0, -1, 1, 2, 3, 4, 3]),
  EqPreset('folk', '民谣', [-1, -1, 0, 1, 3, 3, 2, 1, 0, -1]),
  EqPreset('metal', '金属', [5, 4, 1, -2, -3, -1, 2, 4, 5, 5]),
  EqPreset('light', '轻音乐', [2, 1, 0, 0, 1, 2, 2, 1, 0, 1]),
  EqPreset('car', '车载', [4, 3, 2, -1, -2, 0, 1, 2, 3, 4]),
  EqPreset('headphone', '耳机', [2, 3, 1, 0, 1, 2, 1, 2, 3, 2]),
  EqPreset('speaker', '外放', [-3, -2, 0, 2, 5, 5, 3, 1, 0, -1]),
  EqPreset('midnightvocal', '深夜人声', [-4, -3, -1, 1, 3, 4, 3, 1, -1, -3]),
];

EqPreset? eqPresetByKey(String key) {
  for (final p in kEqPresets) {
    if (p.key == key) return p;
  }
  return null;
}

List<double> clampEqBands(Iterable<double> raw) {
  final out = List<double>.filled(10, 0);
  var i = 0;
  for (final v in raw) {
    if (i >= out.length) break;
    out[i++] = v.clamp(kEqMinGain, kEqMaxGain).toDouble();
  }
  return out;
}

/// 与 Windows 端一致：按最大提升量的 30% 做预衰减，降低削波风险。
double eqPreampGain(List<double> gains) {
  var maxGain = 0.0;
  for (final g in gains) {
    if (g > maxGain) maxGain = g;
  }
  return -(maxGain * 0.3);
}