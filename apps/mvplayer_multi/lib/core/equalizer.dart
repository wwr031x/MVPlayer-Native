/// 跨端 10 段均衡器：频率与预设与 Windows 端 Equalizer.cs 对齐。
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

const List<EqPreset> kEqPresets = [
  EqPreset('flat', '默认', [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
  EqPreset('bass', '低音增强', [6, 5, 4, 2, 0, 0, 0, 0, 0, 0]),
  EqPreset('vocal', '人声清晰', [-2, -1, 0, 2, 4, 4, 3, 1, 0, 0]),
  EqPreset('classical', '古典', [4, 3, 1, 0, 0, 0, 0, 2, 3, 4]),
  EqPreset('rock', '摇滚', [5, 4, 2, 0, -1, 0, 2, 3, 4, 4]),
  EqPreset('electronic', '电子', [5, 3, 0, -1, 1, 2, 3, 5, 5, 4]),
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