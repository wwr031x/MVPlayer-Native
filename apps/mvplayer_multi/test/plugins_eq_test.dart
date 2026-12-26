import 'dart:convert';
import 'dart:typed_data';

import 'package:archive/archive.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:mvplayer/core/equalizer.dart';
import 'package:mvplayer/core/plugin_system.dart';

void main() {
  group('声明式插件系统', () {
    test('官方内置 9 个插件对齐 Windows 插件集且 id 唯一', () {
      expect(kBuiltinPlugins.length, 9);
      final ids = kBuiltinPlugins.map((e) => e.id).toSet();
      expect(ids.length, kBuiltinPlugins.length);
      // Windows v1.0.7 的 9 个官方插件：MuseViz / Overlay / Stats / Theme / Tools + 4 个平台音源。
      // lyric 类型不提供官方内置，仅用于第三方声明式插件。
      expect(
        kBuiltinPlugins.map((e) => e.type).toSet(),
        <PluginType>{
          PluginType.visualizer,
          PluginType.platform,
          PluginType.stats,
          PluginType.tools,
          PluginType.theme,
          PluginType.overlay,
        },
      );
      expect(kBuiltinPlugins.map((e) => e.type), isNot(contains(PluginType.lyric)));
      expect(ids, containsAll(<String>[
        'muse-viz',
        'platform-ne',
        'platform-qq',
        'platform-kg',
        'platform-qs',
        'official-stats',
        'official-tools',
        'official-theme-amber',
        'official-overlay',
      ]));
      final tools = kBuiltinPlugins.firstWhere((e) => e.id == 'official-tools');
      expect(tools.actions.map((a) => a.id), containsAll(<String>[
        'mute',
        'copy-title',
        'open-dir',
        'vol-up',
        'vol-down',
      ]));
    });

    test('解析主题插件并截断超限字段', () {
      final def = parsePluginManifest({
        'id': 'com.example.neon',
        'name': '霓虹夜色',
        'version': '1.2.0',
        'author': '测试员',
        'type': 'theme',
        'accent': '#FF4FD8',
        'description': 'x' * 400,
      });
      expect(def.id, 'com.example.neon');
      expect(def.type, PluginType.theme);
      expect(def.accent, const Color(0xFFFF4FD8));
      expect(def.description.length, 260);
    });

    test('歌词 / 可视化参数限幅，未知工具命令被过滤', () {
      final lyric = parsePluginManifest({
        'id': 'com.example.lyric',
        'name': '大歌词',
        'type': 'lyric',
        'lyricScale': 9,
        'lyricGlow': -3,
      });
      expect(lyric.lyricScale, 1.35);
      expect(lyric.lyricGlow, 0.0);

      final visual = parsePluginManifest({
        'id': 'com.example.visual',
        'name': '律动',
        'type': 'visualizer',
        'visualIntensity': 99,
        'palette': ['#FF0000', '#00FF00', 'bad', '#0000FF'],
      });
      expect(visual.visualIntensity, 1.8);
      expect(visual.palette.length, 3);

      final tools = parsePluginManifest({
        'id': 'com.example.tools',
        'name': '工具',
        'type': 'tools',
        'actions': [
          {'id': 'clear_lyric_cache', 'label': '清缓存'},
          {'id': 'rm_rf', 'label': '危险命令'},
          {'id': 'toggle_translation', 'label': '译文'},
        ],
      });
      expect(tools.actions.map((e) => e.id), ['clear_lyric_cache', 'toggle_translation']);
    });

    test('非法清单给出明确错误', () {
      expect(
        () => parsePluginManifest({'id': 'Bad ID', 'name': 'x', 'type': 'stats'}),
        throwsA(isA<PluginFormatException>()),
      );
      expect(
        () => parsePluginManifest({'id': 'official.hack', 'name': 'x', 'type': 'stats'}),
        throwsA(isA<PluginFormatException>()),
      );
      expect(
        () => parsePluginManifest({'id': 'com.example.theme', 'name': 'x', 'type': 'theme'}),
        throwsA(isA<PluginFormatException>()),
      );
      expect(
        () => parsePluginManifest({'id': 'com.example.tools', 'name': 'x', 'type': 'tools', 'actions': [{'id': 'nope', 'label': 'x'}]}),
        throwsA(isA<PluginFormatException>()),
      );
    });

    test('支持纯 JSON 与 zip(mvplugin) 两种导入包', () {
      const manifest = '{"id":"com.example.zip","name":"压缩包插件","type":"stats"}';
      final jsonDef = parsePluginBundleBytes(Uint8List.fromList(utf8.encode(manifest)));
      expect(jsonDef.id, 'com.example.zip');

      final bytes = utf8.encode(manifest);
      final archive = Archive()..addFile(ArchiveFile('myplugin/plugin.json', bytes.length, bytes));
      final zip = Uint8List.fromList(ZipEncoder().encode(archive)!);
      final zipDef = parsePluginBundleBytes(zip);
      expect(zipDef.id, 'com.example.zip');
      expect(zipDef.type, PluginType.stats);
    });

    test('InstalledPlugin 序列化往返保持启用状态', () {
      final p = InstalledPlugin(def: kBuiltinPlugins.first, builtin: true, enabled: false);
      final restored = InstalledPlugin.fromJson(p.toJson());
      expect(restored.def.id, p.def.id);
      expect(restored.enabled, isFalse);
      expect(restored.builtin, isTrue);
      expect(restored.def.accent, p.def.accent);
    });
  });

  group('10 段均衡器参数', () {
    test('预设频率与 Windows 版对齐', () {
      expect(kEqBandLabels, ['31', '62', '125', '250', '500', '1K', '2K', '4K', '8K', '16K']);
      expect(kEqPresets.first.gains.every((g) => g == 0), isTrue);
      expect(kEqPresets.map((p) => p.key).toSet().length, kEqPresets.length);
    });

    test('增益限幅 ±12 dB 且保持 10 段', () {
      final bands = clampEqBands([20, -30, 3]);
      expect(bands.length, 10);
      expect(bands[0], 12);
      expect(bands[1], -12);
      expect(bands[2], 3);
      expect(bands[3], 0);
    });

    test('预衰减 = 最大提升量 × 30%', () {
      expect(eqPreampGain([0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), 0);
      expect(eqPreampGain([6, 5, 4, 2, 0, 0, 0, 0, 0, 0]), closeTo(-1.8, 1e-9));
      expect(eqPreampGain([-2, -1, 0, -3, 0, 0, 0, 0, 0, 0]), 0);
    });
  });
}
