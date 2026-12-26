import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:audio_service/audio_service.dart';
import 'package:audio_session/audio_session.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:just_audio/just_audio.dart';
import 'package:palette_generator/palette_generator.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'accounts.dart';
import 'equalizer.dart';
import 'auth.dart';
import 'http_transport.dart';
import 'lrc.dart';
import 'models.dart';
import 'platforms.dart';
import 'playback_service.dart';
import 'plugin_system.dart';

const Color kDefaultAccent = Color(0xFF00F5D4);

class AppState extends ChangeNotifier {
  AppState({
    bool audioEnabled = true,
    PlaybackBridge? playbackBridge,
    MvAudioHandler? audioHandler,
  })  : _audioEnabled = audioEnabled,
        _playbackBridge = playbackBridge,
        _audioHandler = audioHandler;

  final bool _audioEnabled;
  final PlaybackBridge? _playbackBridge;
  final MvAudioHandler? _audioHandler;

  AudioPlayer? _player;
  bool _playerInitFailed = false;
  final List<StreamSubscription<dynamic>> _subs = [];

  SharedPreferences? _prefs;
  bool _initialized = false;
  bool get initialized => _initialized;

  // 播放状态
  Song? current;
  List<Song> queue = [];
  int queueIndex = -1;
  PlayMode playMode = PlayMode.sequence;
  bool playing = false;
  bool loading = false;
  bool buffering = false;
  String? loadError;
  Duration duration = Duration.zero;
  final ValueNotifier<Duration> positionNotifier = ValueNotifier(Duration.zero);
  Duration get position => positionNotifier.value;

  // 歌词
  List<LyricLine> lyrics = const [];
  bool lyricsLoading = false;
  int currentLyricIndex = -1;

  // 视觉与色调
  VisualMode visualMode = VisualMode.stage;
  bool showTranslation = true;
  Color accentColor = kDefaultAccent;
  final ValueNotifier<Color> accentNotifier = ValueNotifier(kDefaultAccent);

  // 搜索
  String searchQuery = '';
  bool searching = false;
  List<Song> results = [];
  List<SearchNotice> notices = [];
  final Map<MusicSource, List<Song>> _searchBuckets = {};
  int _searchToken = 0;
  int _playToken = 0;
  bool _completionHandled = false;
  bool _disposed = false;
  int _failStreak = 0;

  // 账号登录态（只保存在本机应用私有存储，不随安装包分发）
  final Map<MusicSource, PlatformAccount> accounts = {};
  bool loggingIn = false;

  // 跨端插件（声明式，不执行任意代码）
  final List<InstalledPlugin> plugins = [];

  // 10 段均衡器（Dart 侧参数；原生侧接入 just_audio 播放链路）
  static const MethodChannel _eqChannel = MethodChannel('com.mvplayer/eq');
  bool eqEnabled = false;
  List<double> eqBands = List<double>.filled(10, 0.0);
  String eqPreset = 'flat';
  bool eqNativeSupported = true;
  String eqStatus = '均衡器已关闭';
  Timer? _eqDebounce;

  // 资料库
  final List<String> searchHistory = [];
  final List<Song> favorites = [];
  final List<Song> recent = [];
  final List<Song> localSongs = [];
  bool importingLocal = false;

  // 每日推荐（网易云免登录接口）
  final List<Song> dailySongs = [];
  bool dailyLoading = false;

  // 顶栏平台筛选（null=全部）
  MusicSource? searchOnly;

  // 跨页面导航请求（HomeShell 监听，用于从播放页返回并切换页面）
  final ValueNotifier<int?> shellTabRequest = ValueNotifier<int?>(null);

  // 音量
  double volume = 1.0;

  // 歌词缓存（内存 LRU + 本地持久化），并预取下一首
  final Map<String, List<LyricLine>> _lyricCache = {};
  static const int _lyricCacheLimit = 60;

  final GlobalKey<ScaffoldMessengerState> messengerKey =
      GlobalKey<ScaffoldMessengerState>();

  AudioPlayer? get player {
    if (!_audioEnabled || _playerInitFailed) return null;
    if (_player == null) {
      try {
        _player = AudioPlayer();
        _bindPlayer(_player!);
      } catch (_) {
        _playerInitFailed = true;
        return null;
      }
    }
    return _player;
  }

  Future<void> init() async {
    if (_initialized) return;
    try {
      _prefs = await SharedPreferences.getInstance();
    } catch (_) {
      _prefs = null;
    }
    _loadPersisted();
    _loadLocalMusic();
    _loadLyricCache();
    _wirePlaybackBridge();
    if (_audioEnabled) {
      try {
        final session = await AudioSession.instance;
        await session.configure(const AudioSessionConfiguration.music());
      } catch (_) {
        // 音频会话配置失败时使用系统默认，不影响播放。
      }
      // 提前初始化播放器并绑定流。
      if (player == null) _playerInitFailed = true;
    }
    accentColor = pluginAccent ?? kDefaultAccent;
    accentNotifier.value = accentColor;
    _initialized = true;
    _syncPlaybackState();
    notifyListeners();
    if (_audioEnabled) unawaited(loadDailyRecommendations());
  }

  /// 统一状态变更出口：同步系统媒体通知 / 锁屏状态后再通知界面刷新。
  void _notify() {
    if (_disposed) return;
    _syncPlaybackState();
    notifyListeners();
  }

  void _wirePlaybackBridge() {
    final bridge = _playbackBridge;
    if (bridge == null) return;
    bridge.play = _servicePlay;
    bridge.pause = _servicePause;
    bridge.stop = _serviceStop;
    bridge.next = () => next();
    bridge.previous = previous;
    bridge.seek = seek;
  }

  Future<void> _servicePlay() async {
    final song = current;
    if (song == null) {
      await playSingle(DemoPlatform.demoSong);
      return;
    }
    if (loadError != null) {
      await _startSong(song);
      return;
    }
    final p = player;
    if (p == null) return;
    try {
      if (p.processingState == ProcessingState.completed) {
        await p.seek(Duration.zero);
      }
      unawaited(p.play().catchError((Object e) {
        if (current?.key == song.key) {
          _failWithMessage(_playToken, '播放失败：${_friendlyError(e)}',
              skipOnFailure: false);
        }
      }));
    } catch (_) {}
  }

  Future<void> _servicePause() async {
    final p = player;
    if (p == null) return;
    try {
      await p.pause();
    } catch (_) {}
  }

  Future<void> _serviceStop() async {
    final p = player;
    if (p != null) {
      try {
        await p.stop();
      } catch (_) {}
    }
    playing = false;
    buffering = false;
    _notify();
  }

  void _syncMediaItem(Song song, {Duration? durationOverride}) {
    final handler = _audioHandler;
    if (handler == null) return;
    final cover = song.coverUrl?.trim();
    Uri? artUri;
    if (cover != null && cover.isNotEmpty) {
      var url = cover;
      if (url.startsWith('http://')) url = 'https://${url.substring(7)}';
      artUri = Uri.tryParse(url);
    }
    final total = durationOverride ?? song.duration;
    handler.mediaItem.add(MediaItem(
      id: song.key,
      album: song.album.isEmpty ? 'MVPlayer' : song.album,
      title: song.title,
      artist: song.artist,
      duration: total > Duration.zero ? total : null,
      artUri: artUri,
    ));
  }

  AudioProcessingState _serviceProcessingState() {
    if (current == null) return AudioProcessingState.idle;
    if (loading) return AudioProcessingState.loading;
    if (loadError != null) return AudioProcessingState.error;
    final proc = _player?.processingState;
    switch (proc) {
      case ProcessingState.loading:
        return AudioProcessingState.loading;
      case ProcessingState.buffering:
        return AudioProcessingState.buffering;
      case ProcessingState.ready:
        return AudioProcessingState.ready;
      case ProcessingState.completed:
        return AudioProcessingState.completed;
      case ProcessingState.idle:
      case null:
        return _player == null
            ? (_audioEnabled ? AudioProcessingState.idle : AudioProcessingState.ready)
            : AudioProcessingState.idle;
    }
  }

  void _syncPlaybackState() {
    final handler = _audioHandler;
    if (handler == null) return;
    final hasSong = current != null;
    final controls = hasSong
        ? <MediaControl>[
            MediaControl.skipToPrevious,
            playing ? MediaControl.pause : MediaControl.play,
            MediaControl.skipToNext,
          ]
        : const <MediaControl>[];
    AudioServiceRepeatMode repeat = AudioServiceRepeatMode.none;
    AudioServiceShuffleMode shuffle = AudioServiceShuffleMode.none;
    switch (playMode) {
      case PlayMode.sequence:
        break;
      case PlayMode.repeatOne:
        repeat = AudioServiceRepeatMode.one;
        break;
      case PlayMode.shuffle:
        shuffle = AudioServiceShuffleMode.all;
        break;
      case PlayMode.infinite:
        break;
    }
    handler.playbackState.add(PlaybackState(
      controls: controls,
      systemActions: hasSong
          ? const {
              MediaAction.seek,
              MediaAction.seekForward,
              MediaAction.seekBackward,
            }
          : const {},
      androidCompactActionIndices: hasSong ? const [0, 1, 2] : null,
      processingState: _serviceProcessingState(),
      playing: playing,
      updatePosition: position,
      bufferedPosition: Duration.zero,
      speed: 1.0,
      repeatMode: repeat,
      shuffleMode: shuffle,
      queueIndex: queueIndex >= 0 ? queueIndex : null,
    ));
  }

  void showToast(String message) {
    final messenger = messengerKey.currentState;
    if (messenger == null) return;
    messenger
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(
        content: Text(message),
        duration: const Duration(milliseconds: 2400),
      ));
  }

  // ---------------------------------------------------------------------------
  // 持久化
  // ---------------------------------------------------------------------------

  void _loadPersisted() {
    final p = _prefs;
    if (p == null) return;
    try {
      final favRaw = p.getString('mvp_fav_v1');
      if (favRaw != null && favRaw.isNotEmpty) {
        favorites
          ..clear()
          ..addAll(_decodeSongs(favRaw));
      }
      final recentRaw = p.getString('mvp_recent_v1');
      if (recentRaw != null && recentRaw.isNotEmpty) {
        recent
          ..clear()
          ..addAll(_decodeSongs(recentRaw));
      }
      final histRaw = p.getStringList('mvp_search_history_v1');
      if (histRaw != null) {
        searchHistory
          ..clear()
          ..addAll(histRaw.take(12));
      }
      visualMode = VisualModeX.fromName(p.getString('mvp_visual_mode_v1'));
      showTranslation = p.getBool('mvp_show_translation_v1') ?? true;
      playMode = _playModeFromName(p.getString('mvp_play_mode_v1'));
      _loadAccounts();
    } catch (_) {
      // 本地数据损坏时忽略，使用默认值。
    }
    _loadPlugins();
    _loadEq();
  }

  // ---------------------------------------------------------------------------
  // 均衡器 EQ
  // ---------------------------------------------------------------------------

  void _loadEq() {
    final raw = _prefs?.getString('mvp_eq_v1');
    if (raw == null || raw.isEmpty) {
      eqBands = List<double>.filled(10, 0.0);
      eqPreset = 'flat';
      eqEnabled = false;
      return;
    }
    try {
      final decoded = jsonDecode(raw);
      if (decoded is Map) {
        final gains = (decoded['gains'] as List?) ?? const [];
        eqBands = clampEqBands(gains.map((e) => (e as num).toDouble()));
        eqPreset = '${decoded['preset'] ?? 'custom'}';
        eqEnabled = decoded['enabled'] == true;
      }
    } catch (_) {
      eqBands = List<double>.filled(10, 0.0);
      eqPreset = 'flat';
      eqEnabled = false;
    }
  }

  Future<void> _saveEq() async {
    try {
      await _prefs?.setString(
        'mvp_eq_v1',
        jsonEncode({
          'enabled': eqEnabled,
          'gains': eqBands,
          'preset': eqPreset,
        }),
      );
    } catch (_) {}
  }

  Future<void> _applyEqToNative({int? sessionId, bool persist = false}) async {
    try {
      final res = await _eqChannel.invokeMethod<Map<dynamic, dynamic>>('apply', {
        'enabled': eqEnabled,
        'gains': eqBands,
        'sessionId': sessionId ?? 0,
      });
      final supported = res?['supported'] != false;
      final engine = '${res?['engine'] ?? ''}'.trim();
      final message = '${res?['message'] ?? ''}'.trim();
      eqNativeSupported = supported;
      if (!eqEnabled) {
        eqStatus = '均衡器已关闭';
      } else if (message.isNotEmpty) {
        eqStatus = message;
      } else if (engine.isNotEmpty) {
        eqStatus = engine;
      } else if (supported) {
        eqStatus = '10 段 EQ 已接入播放输出';
      } else {
        eqStatus = '当前输出设备暂不支持系统 EQ';
      }
      if (!_disposed) _notify();
    } on MissingPluginException {
      eqNativeSupported = false;
      eqStatus = '当前平台未提供原生 EQ 通道';
      if (!_disposed) _notify();
    } catch (_) {
      eqStatus = 'EQ 应用失败，请稍后重试';
      if (!_disposed) _notify();
    }
    if (persist) await _saveEq();
  }

  void _scheduleEqApply({bool immediate = false}) {
    _eqDebounce?.cancel();
    if (immediate) {
      unawaited(_applyEqToNative(persist: true));
    } else {
      _eqDebounce = Timer(const Duration(milliseconds: 90), () {
        unawaited(_applyEqToNative(persist: true));
      });
    }
  }

  void setEqEnabled(bool value) {
    eqEnabled = value;
    _notify();
    _scheduleEqApply(immediate: true);
  }

  void setEqBand(int index, double db) {
    if (index < 0 || index >= eqBands.length) return;
    final next = List<double>.from(eqBands);
    next[index] = db.clamp(kEqMinGain, kEqMaxGain).toDouble();
    eqBands = next;
    eqPreset = 'custom';
    _notify();
    _scheduleEqApply();
  }

  void setEqPreset(String key) {
    final preset = eqPresetByKey(key);
    if (preset == null) return;
    eqBands = clampEqBands(preset.gains);
    eqPreset = preset.key;
    eqEnabled = true;
    _notify();
    _scheduleEqApply(immediate: true);
  }

  void resetEq() {
    eqBands = List<double>.filled(10, 0.0);
    eqPreset = 'flat';
    _notify();
    _scheduleEqApply(immediate: true);
  }

  void _loadAccounts() {
    final raw = _prefs?.getString('mvp_accounts_v1');
    accounts.clear();
    PlatformCookies.clear();
    if (raw != null && raw.isNotEmpty) {
      try {
        final decoded = jsonDecode(raw);
        if (decoded is List) {
          for (final item in decoded.whereType<Map>()) {
            final acc = PlatformAccount.fromJson(
                item.map((k, v) => MapEntry('$k', v)));
            if (acc.loggedIn && AuthProviderRegistry.supports(acc.source)) {
              accounts[acc.source] = acc;
              PlatformCookies.set(acc.source, acc.cookie);
            }
          }
        }
      } catch (_) {
        // 账号缓存损坏时按未登录处理，用户重新登录即可。
      }
    }
  }

  Future<void> _saveAccounts() async {
    try {
      final raw = jsonEncode(accounts.values.map((e) => e.toJson()).toList());
      await _prefs?.setString('mvp_accounts_v1', raw);
    } catch (_) {}
  }

  PlatformAccount? accountOf(MusicSource source) => accounts[source];

  bool isLoggedIn(MusicSource source) => accounts[source]?.loggedIn ?? false;

  Future<PlatformAccount> loginByCookie(MusicSource source, String cookie) async {
    final acc = await AuthProviderRegistry.of(source).loginByCookie(cookie);
    await saveAccount(acc);
    return acc;
  }

  /// 扫码流程拿到账号后由界面调用：落盘并让所有平台请求立即带上新 Cookie。
  Future<void> saveAccount(PlatformAccount account) async {
    accounts[account.source] = account;
    PlatformCookies.set(account.source, account.cookie);
    await _saveAccounts();
    _notify();
  }

  Future<void> logoutAccount(MusicSource source) async {
    accounts.remove(source);
    PlatformCookies.set(source, null);
    await _saveAccounts();
    _notify();
    showToast('已退出${source.label}，本机保存的 Cookie 已清除');
  }

  // ---------------------------------------------------------------------------
  // 插件系统
  // ---------------------------------------------------------------------------

  InstalledPlugin? _activePlugin(PluginType type) {
    for (final p in plugins) {
      if (p.enabled && p.def.type == type) return p;
    }
    return null;
  }

  Color? get pluginAccent => _activePlugin(PluginType.theme)?.def.accent;

  double get lyricScale => _activePlugin(PluginType.lyric)?.def.lyricScale ?? 1.0;

  double get lyricGlow => _activePlugin(PluginType.lyric)?.def.lyricGlow ?? 1.0;

  double get visualIntensity =>
      _activePlugin(PluginType.visualizer)?.def.visualIntensity ?? 1.0;

  List<Color>? get visualPalette {
    final palette = _activePlugin(PluginType.visualizer)?.def.palette;
    return (palette == null || palette.isEmpty) ? null : palette;
  }

  bool get statsPluginEnabled => _activePlugin(PluginType.stats) != null;

  List<PluginActionDef> get toolActions {
    final out = <PluginActionDef>[];
    final seen = <String>{};
    for (final p in plugins) {
      if (!p.enabled || p.def.type != PluginType.tools) continue;
      for (final a in p.def.actions) {
        if (seen.add(a.id)) out.add(a);
      }
    }
    return out;
  }

  int get enabledPluginCount => plugins.where((p) => p.enabled).length;

  int get cachedLyricCount => _lyricCache.length;

  void _loadPlugins() {
    // 先放入官方内置插件（默认启用），再合并本机保存的启用状态与外部插件。
    final persisted = <String, InstalledPlugin>{};
    final raw = _prefs?.getString('mvp_plugins_v1');
    if (raw != null && raw.isNotEmpty) {
      try {
        final decoded = jsonDecode(raw);
        if (decoded is List) {
          for (final item in decoded.whereType<Map>()) {
            try {
              final p = InstalledPlugin.fromJson(item.map((k, v) => MapEntry('$k', v)));
              if (p.def.id.isNotEmpty) persisted[p.def.id] = p;
            } catch (_) {
              // 单条损坏不影响其它插件。
            }
          }
        }
      } catch (_) {}
    }
    plugins.clear();
    for (final def in kBuiltinPlugins) {
      final saved = persisted.remove(def.id);
      plugins.add(InstalledPlugin(
        def: def,
        builtin: true,
        enabled: saved?.enabled ?? true,
      ));
    }
    for (final p in persisted.values) {
      if (p.def.id.startsWith('official.')) continue;
      plugins.add(InstalledPlugin(def: p.def, builtin: false, enabled: p.enabled));
    }
  }

  Future<void> _savePlugins() async {
    try {
      await _prefs?.setString(
        'mvp_plugins_v1',
        jsonEncode(plugins.map((p) => p.toJson()).toList()),
      );
    } catch (_) {}
  }

  Future<void> _refreshAccentForPlugins() async {
    final song = current;
    if (song != null) {
      await _loadAccentAsync(_playToken, song.coverUrl);
    } else {
      accentColor = pluginAccent ?? kDefaultAccent;
      accentNotifier.value = accentColor;
      _notify();
    }
  }

  Future<void> setPluginEnabled(String id, bool enabled) async {
    final idx = plugins.indexWhere((p) => p.def.id == id);
    if (idx < 0) return;
    plugins[idx] = plugins[idx].copyWith(enabled: enabled);
    await _savePlugins();
    await _refreshAccentForPlugins();
    showToast('${enabled ? '已启用' : '已停用'}插件「${plugins[idx].def.name}」');
  }

  Future<void> removePlugin(String id) async {
    final idx = plugins.indexWhere((p) => p.def.id == id);
    if (idx < 0 || plugins[idx].builtin) return;
    final name = plugins[idx].def.name;
    plugins.removeAt(idx);
    await _savePlugins();
    await _refreshAccentForPlugins();
    showToast('已移除插件「$name」');
  }

  Future<String> _installPluginDef(MvPluginDef def) async {
    final existing = plugins.indexWhere((p) => p.def.id == def.id);
    if (existing >= 0 && plugins[existing].builtin) {
      throw const PluginFormatException('该 id 与官方内置插件冲突，无法覆盖');
    }
    if (existing >= 0) {
      plugins[existing] = InstalledPlugin(def: def, builtin: false, enabled: true);
    } else {
      plugins.add(InstalledPlugin(def: def, builtin: false, enabled: true));
    }
    await _savePlugins();
    await _refreshAccentForPlugins();
    return existing >= 0 ? '已更新并启用插件「${def.name}」' : '已安装并启用插件「${def.name}」';
  }

  Future<String> installPluginFromFile() async {
    final result = await FilePicker.platform.pickFiles(
      type: FileType.custom,
      allowedExtensions: ['json', 'mvplugin', 'zip'],
      withData: true,
    );
    if (result == null || result.files.isEmpty) return '';
    final file = result.files.first;
    final bytes = file.bytes;
    if (bytes == null || bytes.isEmpty) {
      throw const PluginFormatException('无法读取插件文件内容');
    }
    final def = parsePluginBundleBytes(bytes);
    return _installPluginDef(def);
  }

  Future<String> installPluginFromUrl(String rawUrl) async {
    var url = rawUrl.trim();
    if (url.isEmpty) throw const PluginFormatException('请输入插件清单或压缩包网址');
    if (url.startsWith('//')) url = 'https:$url';
    if (!url.startsWith('http://') && !url.startsWith('https://')) {
      url = 'https://$url';
    }
    if (url.startsWith('http://')) url = 'https://${url.substring(7)}';
    final res = await httpGet(
      url,
      timeout: const Duration(seconds: 12),
      maxBytes: 256 * 1024,
    );
    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw PluginFormatException('下载插件失败：HTTP ${res.statusCode}');
    }
    final bytes = res.bytes is Uint8List
        ? res.bytes as Uint8List
        : Uint8List.fromList(res.bytes);
    if (bytes.isEmpty) throw const PluginFormatException('下载到的插件文件为空');
    final def = parsePluginBundleBytes(bytes);
    return _installPluginDef(def);
  }

  Future<String> runPluginAction(String id) async {
    switch (id) {
      case 'clear_lyric_cache':
        _lyricCache.clear();
        try {
          await _prefs?.remove('mvp_lyric_cache_v1');
        } catch (_) {}
        showToast('已清理全部歌词缓存');
        return '已清理全部歌词缓存';
      case 'toggle_translation':
        setShowTranslation(!showTranslation);
        final msg = showTranslation ? '已开启歌词译文' : '已关闭歌词译文';
        showToast(msg);
        return msg;
      case 'cycle_play_mode':
        cyclePlayMode();
        return '当前模式：${playMode.label}';
      case 'clear_search_history':
        clearSearchHistory();
        return '已清空搜索历史';
      case 'clear_recent':
        clearRecent();
        return '已清空最近播放';
    }
    return '未知命令';
  }

  List<Song> _decodeSongs(String raw) {
    final decoded = jsonDecode(raw);
    if (decoded is! List) return const [];
    return decoded
        .whereType<Map>()
        .map((e) => Song.fromJson(e.map((k, v) => MapEntry('$k', v))))
        .toList();
  }

  PlayMode _playModeFromName(String? raw) {
    for (final m in PlayMode.values) {
      if (m.name == raw) return m;
    }
    return PlayMode.sequence;
  }

  Future<void> _saveFavorites() async {
    try {
      await _prefs?.setString(
        'mvp_fav_v1',
        jsonEncode(favorites.map((e) => e.toJson()).toList()),
      );
    } catch (_) {}
  }

  Future<void> _saveRecent() async {
    try {
      await _prefs?.setString(
        'mvp_recent_v1',
        jsonEncode(recent.map((e) => e.toJson()).toList()),
      );
    } catch (_) {}
  }

  Future<void> _saveSearchHistory() async {
    try {
      await _prefs?.setStringList('mvp_search_history_v1', searchHistory);
    } catch (_) {}
  }

  void _loadLocalMusic() {
    final raw = _prefs?.getString('mvp_local_songs_v1');
    if (raw == null || raw.isEmpty) return;
    try {
      final list = _decodeSongs(raw)
          .where((s) =>
              s.source == MusicSource.local &&
              s.localPath != null &&
              s.localPath!.isNotEmpty)
          .toList();
      localSongs
        ..clear()
        ..addAll(list);
    } catch (_) {
      // 本地音乐索引损坏时忽略，用户可重新导入。
    }
  }

  Future<void> _saveLocalMusic() async {
    try {
      await _prefs?.setString(
        'mvp_local_songs_v1',
        jsonEncode(localSongs.map((e) => e.toJson()).toList()),
      );
    } catch (_) {}
  }

  /// 打开系统文件选择器导入本地音频，复制到应用文档目录并写入本地资料库。
  Future<int> importLocalAudio() async {
    if (importingLocal) return 0;
    importingLocal = true;
    _notify();
    try {
      final result = await FilePicker.platform.pickFiles(
        type: FileType.custom,
        allowedExtensions:
            LocalPlatform.allowedExtensions.map((e) => e.substring(1)).toList(),
        allowMultiple: true,
        withData: false,
      );
      if (result == null || result.files.isEmpty) return 0;
      final docs = await getApplicationDocumentsDirectory();
      final dir = Directory(p.join(docs.path, 'local_music'));
      if (!await dir.exists()) await dir.create(recursive: true);
      var added = 0;
      for (final picked in result.files) {
        final srcPath = picked.path;
        if (srcPath == null || srcPath.isEmpty) continue;
        final src = File(srcPath);
        if (!await src.exists()) continue;
        final ext = p.extension(srcPath).toLowerCase();
        if (!LocalPlatform.allowedExtensions.contains(ext)) continue;
        final baseName = p.basename(srcPath);
        var destPath = p.join(dir.path, baseName);
        final dest = File(destPath);
        if (await dest.exists()) {
          final sameSize = await dest.length() == await src.length();
          if (!sameSize) {
            final stem = p.basenameWithoutExtension(baseName);
            var i = 1;
            do {
              destPath = p.join(dir.path, '$stem ($i)$ext');
              i++;
            } while (await File(destPath).exists());
          }
        }
        final target = File(destPath);
        if (!await target.exists()) {
          await src.copy(destPath);
        }
        if (localSongs.any((s) => s.localPath == destPath)) continue;
        final meta = parseLocalFileName(destPath);
        localSongs.insert(
          0,
          Song(
            id: destPath,
            source: MusicSource.local,
            title: meta.title,
            artist: meta.artist,
            album: '本地音乐',
            localPath: destPath,
            playable: true,
          ),
        );
        added++;
      }
      if (added > 0) {
        await _saveLocalMusic();
        showToast('已导入 $added 首本地歌曲');
      } else {
        showToast('没有新增本地歌曲');
      }
      return added;
    } catch (e) {
      showToast('导入本地音乐失败：${_friendlyError(e)}');
      return 0;
    } finally {
      importingLocal = false;
      _notify();
    }
  }

  Future<void> removeLocalSong(Song song) async {
    final wasCurrent = current?.key == song.key;
    if (wasCurrent) {
      final p = player;
      if (p != null) {
        try {
          await p.stop();
        } catch (_) {}
      }
      current = null;
      playing = false;
      loading = false;
      buffering = false;
      duration = Duration.zero;
      positionNotifier.value = Duration.zero;
      lyrics = const [];
      lyricsLoading = false;
      currentLyricIndex = -1;
      queue.removeWhere((s) => s.key == song.key);
      queueIndex = -1;
      _notify();
    } else if (queue.isNotEmpty) {
      final removedIndex = queue.indexWhere((s) => s.key == song.key);
      if (removedIndex >= 0) {
        queue.removeAt(removedIndex);
        if (queue.isEmpty) {
          queueIndex = -1;
        } else {
          if (queueIndex > removedIndex) queueIndex--;
          if (queueIndex >= queue.length) queueIndex = queue.length - 1;
        }
      }
    }
    localSongs.removeWhere((s) => s.key == song.key);
    await _saveLocalMusic();
    if (favorites.any((s) => s.key == song.key)) {
      favorites.removeWhere((s) => s.key == song.key);
      await _saveFavorites();
    }
    if (recent.any((s) => s.key == song.key)) {
      recent.removeWhere((s) => s.key == song.key);
      await _saveRecent();
    }
    final path = song.localPath;
    if (path != null && path.isNotEmpty) {
      try {
        final file = File(path);
        if (await file.exists()) await file.delete();
      } catch (_) {}
    }
    showToast('已移出本地音乐：《${song.title}》');
    _notify();
  }

  void _loadLyricCache() {
    final raw = _prefs?.getString('mvp_lyric_cache_v1');
    if (raw == null || raw.isEmpty) return;
    try {
      final decoded = jsonDecode(raw);
      if (decoded is! Map) return;
      decoded.forEach((key, value) {
        if (key is! String || value is! List) return;
        final lines = <LyricLine>[];
        for (final item in value) {
          if (item is List && item.length >= 2) {
            lines.add(LyricLine(
              time: Duration(milliseconds: (item[0] as num?)?.toInt() ?? 0),
              text: '${item[1] ?? ''}',
              translation:
                  item.length >= 3 && item[2] != null ? '${item[2]}' : null,
            ));
          }
        }
        if (lines.isNotEmpty) _lyricCache[key] = lines;
      });
    } catch (_) {
      // 歌词缓存损坏时直接丢弃。
    }
  }

  Future<void> _saveLyricCache() async {
    try {
      while (_lyricCache.length > _lyricCacheLimit) {
        _lyricCache.remove(_lyricCache.keys.first);
      }
      final raw = <String, dynamic>{};
      _lyricCache.forEach((key, lines) {
        raw[key] = lines
            .map((l) => [l.time.inMilliseconds, l.text, l.translation])
            .toList();
      });
      await _prefs?.setString('mvp_lyric_cache_v1', jsonEncode(raw));
    } catch (_) {}
  }

  void _cacheLyrics(String key, List<LyricLine> lines) {
    if (lines.isEmpty) return;
    _lyricCache.remove(key);
    _lyricCache[key] = lines;
    unawaited(_saveLyricCache());
  }

  // ---------------------------------------------------------------------------
  // 播放器事件
  // ---------------------------------------------------------------------------

  void _wireEq(AudioPlayer p) {
    if (defaultTargetPlatform == TargetPlatform.android) {
      try {
        _subs.add(p.androidAudioSessionIdStream.listen((id) {
          if (id != null && id > 0) {
            unawaited(_applyEqToNative(sessionId: id));
          }
        }, onError: (_) {}));
        final id = p.androidAudioSessionId;
        if (id != null && id > 0) {
          unawaited(_applyEqToNative(sessionId: id));
          return;
        }
      } catch (_) {}
    }
    unawaited(_applyEqToNative());
  }

  void _bindPlayer(AudioPlayer p) {
    _wireEq(p);
    _subs.add(p.playerStateStream.listen((state) {
      final newPlaying = state.playing;
      final proc = state.processingState;
      final newBuffering = proc == ProcessingState.loading ||
          proc == ProcessingState.buffering;
      final wasPlaying = playing;
      playing = newPlaying;
      buffering = newBuffering;
      if (proc == ProcessingState.completed) {
        _handleCompleted();
      }
      if (wasPlaying != playing || newBuffering != buffering) {
        _notify();
      }
    }));
    _subs.add(p.positionStream.listen(_onPosition));
    _subs.add(p.durationStream.listen((d) {
      if (d != null && d > Duration.zero && d != duration) {
        duration = d;
        final song = current;
        if (song != null) _syncMediaItem(song, durationOverride: d);
        _notify();
      }
    }));
    _subs.add(p.playbackEventStream.listen(
      (_) {},
      onError: (Object error, StackTrace st) {
        if (loading) {
          loading = false;
          buffering = false;
          loadError = '播放出错：${_friendlyError(error)}';
          _notify();
        }
      },
    ));
  }

  void _onPosition(Duration pos) {
    positionNotifier.value = pos;
    if (lyrics.isNotEmpty) {
      final idx = _indexFor(pos);
      if (idx != currentLyricIndex) {
        currentLyricIndex = idx;
        _notify();
      }
    }
  }

  int _indexFor(Duration pos) {
    if (lyrics.isEmpty) return -1;
    if (pos < lyrics.first.time) return 0;
    var lo = 0;
    var hi = lyrics.length - 1;
    while (lo < hi) {
      final mid = (lo + hi + 1) >> 1;
      if (lyrics[mid].time <= pos) {
        lo = mid;
      } else {
        hi = mid - 1;
      }
    }
    return lo;
  }

  void _handleCompleted() {
    if (_completionHandled) return;
    _completionHandled = true;
    if (!_audioEnabled) return;
    if (playMode == PlayMode.repeatOne) {
      _replayCurrent();
    } else {
      next(auto: true, skipOnFailure: true);
    }
  }

  void _replayCurrent() {
    final p = player;
    _completionHandled = false;
    positionNotifier.value = Duration.zero;
    currentLyricIndex = lyrics.isEmpty ? -1 : 0;
    _notify();
    if (p != null) {
      p.seek(Duration.zero).then((_) => p.play()).catchError((_) {});
    } else if (!_audioEnabled) {
      playing = true;
    }
    _notify();
  }

  // ---------------------------------------------------------------------------
  // 播放控制
  // ---------------------------------------------------------------------------

  bool _queueContains(Song song) => queue.any((s) => s.key == song.key);

  Future<void> playFromList(List<Song> list, int index) async {
    if (list.isEmpty || index < 0 || index >= list.length) return;
    queue = List<Song>.of(list);
    queueIndex = index;
    await _startSong(queue[index]);
  }

  Future<void> playSingle(Song song) async {
    queue = [song];
    queueIndex = 0;
    await _startSong(song);
  }

  Future<void> playQueueIndex(int index) async {
    if (index < 0 || index >= queue.length) return;
    queueIndex = index;
    await _startSong(queue[index]);
  }

  Future<void> _startSong(
    Song song, {
    bool skipOnFailure = false,
    bool allowFallback = true,
  }) async {
    final token = ++_playToken;
    _completionHandled = false;
    if (!skipOnFailure) _failStreak = 0;

    current = song;
    if (queueIndex < 0 || queueIndex >= queue.length || queue[queueIndex].key != song.key) {
      final i = queue.indexWhere((s) => s.key == song.key);
      if (i >= 0) queueIndex = i;
    }
    final cachedLyrics = _lyricCache.remove(song.key);
    if (cachedLyrics != null && cachedLyrics.isNotEmpty) {
      _lyricCache[song.key] = cachedLyrics;
      lyrics = cachedLyrics;
      lyricsLoading = false;
    } else {
      lyrics = const [];
      lyricsLoading = true;
    }
    currentLyricIndex = lyrics.isEmpty ? -1 : _indexFor(positionNotifier.value);
    loading = true;
    buffering = false;
    loadError = null;
    duration = song.duration;
    positionNotifier.value = Duration.zero;
    _syncMediaItem(song);
    _notify();

    if (lyrics.isEmpty) _loadLyricsAsync(token, song);
    _loadAccentAsync(token, song.coverUrl);
    _prefetchNextLyrics(song);

    if (!_audioEnabled) {
      loading = false;
      playing = true;
      _failStreak = 0;
      if (duration == Duration.zero) duration = const Duration(seconds: 32);
      _pushRecent(song);
      _notify();
      return;
    }

    try {
      final target = await PlatformRegistry.of(song.source).resolvePlayback(song);
      if (token != _playToken) return;
      final p = player;
      if (p == null) {
        throw const PlaybackUnavailable('当前设备音频引擎不可用');
      }
      if (target.assetPath != null) {
        await p.setAudioSource(AudioSource.asset(target.assetPath!));
      } else if (target.filePath != null) {
        await p.setAudioSource(AudioSource.uri(Uri.file(target.filePath!)));
      } else if (target.url != null && target.url!.isNotEmpty) {
        await p.setAudioSource(AudioSource.uri(
          Uri.parse(target.url!),
          headers: target.headers,
        ));
      } else {
        throw const PlaybackUnavailable('未获取到可播放的音频地址');
      }
      if (token != _playToken) return;
      loading = false;
      _failStreak = 0;
      _notify();
      unawaited(p.play().catchError((Object e) {
        if (token == _playToken) {
          _failWithMessage(token, '播放失败：${_friendlyError(e)}', skipOnFailure: skipOnFailure);
        }
      }));
      _pushRecent(song);
    } on PlaybackUnavailable catch (e) {
      if (token != _playToken) return;
      await _failOrFallback(token, song, e.message,
          skipOnFailure: skipOnFailure, allowFallback: allowFallback);
    } catch (e) {
      if (token != _playToken) return;
      final msg = _friendlyError(e);
      if (e is HttpFetchException) {
        await _failOrFallback(token, song, msg,
            skipOnFailure: skipOnFailure, allowFallback: allowFallback);
      } else {
        _failWithMessage(token, '播放失败：$msg', skipOnFailure: skipOnFailure);
      }
    }
  }

  /// 非网易云歌曲取流失败时尝试换源到网易云同名曲；找不到可播替代再抛出原始错误。
  Future<void> _failOrFallback(
    int token,
    Song song,
    String message, {
    required bool skipOnFailure,
    required bool allowFallback,
  }) async {
    if (allowFallback &&
        song.source != MusicSource.netease &&
        song.source != MusicSource.local &&
        song.source != MusicSource.demo) {
      Song? alt;
      try {
        alt = await _findNeteaseAlternative(song);
      } catch (_) {
        alt = null;
      }
      if (token != _playToken) return;
      if (alt != null) {
        if (queueIndex >= 0 &&
            queueIndex < queue.length &&
            queue[queueIndex].key == song.key) {
          queue[queueIndex] = alt;
        }
        showToast(
            '${song.source.shortLabel} 暂不可播，已自动切换到网易云同名曲播放');
        await _startSong(alt,
            skipOnFailure: skipOnFailure, allowFallback: false);
        return;
      }
    }
    _failWithMessage(token, message, skipOnFailure: skipOnFailure);
  }

  Future<Song?> _findNeteaseAlternative(Song song) async {
    final kw = '${song.title} ${song.artist}'.trim();
    final list = await PlatformRegistry.of(MusicSource.netease).search(kw, limit: 5);
    if (list.isEmpty) return null;
    for (final s in list) {
      if (s.softKey == song.softKey) return s;
    }
    return list.first;
  }

  void _failWithMessage(int token, String message, {required bool skipOnFailure}) {
    if (token != _playToken) return;
    loading = false;
    playing = false;
    buffering = false;
    loadError = message;
    _notify();
    showToast(message);
    if (skipOnFailure && queue.length > 1) {
      _failStreak++;
      if (_failStreak < queue.length) {
        Future.delayed(const Duration(milliseconds: 350), () {
          if (token == _playToken) next(auto: true, skipOnFailure: true);
        });
      }
    }
  }

  Future<void> _loadLyricsAsync(int token, Song song) async {
    List<LyricLine> lines = const [];
    try {
      lines = await PlatformRegistry.of(song.source).fetchLyrics(song);
    } catch (_) {
      lines = const [];
    }
    if (song.source == MusicSource.demo && lines.isEmpty) {
      lines = demoLyrics();
    }
    if (lines.isNotEmpty) _cacheLyrics(song.key, lines);
    if (token != _playToken) return;
    lyrics = lines;
    lyricsLoading = false;
    currentLyricIndex = _indexFor(position);
    _notify();
  }

  /// 后台预取队列下一首歌词，命中缓存后切歌时无需等待网络。
  Future<void> _prefetchNextLyrics(Song currentSong) async {
    if (queue.isEmpty || queueIndex < 0 || queueIndex >= queue.length) return;
    if (playMode == PlayMode.repeatOne) return;
    final nextIndex = queueIndex + 1;
    if (nextIndex >= queue.length) {
      if (playMode != PlayMode.sequence) return;
      if (queue.length <= 1) return;
      final wrapped = queue.first;
      if (wrapped.key == currentSong.key || _lyricCache.containsKey(wrapped.key)) {
        return;
      }
      await _fetchAndCacheLyrics(wrapped);
      return;
    }
    final nextSong = queue[nextIndex];
    if (nextSong.key == currentSong.key ||
        _lyricCache.containsKey(nextSong.key)) {
      return;
    }
    await _fetchAndCacheLyrics(nextSong);
  }

  Future<void> _fetchAndCacheLyrics(Song song) async {
    try {
      var lines =
          await PlatformRegistry.of(song.source).fetchLyrics(song);
      if (song.source == MusicSource.demo && lines.isEmpty) {
        lines = demoLyrics();
      }
      if (lines.isNotEmpty) _cacheLyrics(song.key, lines);
    } catch (_) {
      // 预取失败不影响当前播放，真正切歌时会再次请求。
    }
  }

  Future<void> _loadAccentAsync(int token, String? coverUrl) async {
    final source = current?.source ?? MusicSource.netease;
    final base = pluginAccent ??
        (source == MusicSource.demo
            ? kDefaultAccent
            : Color.lerp(source.color, kDefaultAccent, 0.35)!);
    accentColor = base;
    accentNotifier.value = base;
    _notify();
    if (coverUrl == null || coverUrl.isEmpty) return;
    try {
      final palette = await PaletteGenerator.fromImageProvider(
        NetworkImage(coverUrl),
        size: const Size(96, 96),
        maximumColorCount: 6,
      ).timeout(const Duration(seconds: 5));
      if (token != _playToken) return;
      final raw = palette.vibrantColor?.color ??
          palette.darkVibrantColor?.color ??
          palette.mutedColor?.color ??
          palette.dominantColor?.color;
      if (raw == null) return;
      final hsl = HSLColor.fromColor(raw);
      if (hsl.lightness < 0.18 || hsl.lightness > 0.9) return;
      var tuned = hsl
          .withSaturation(hsl.saturation.clamp(0.45, 0.95))
          .withLightness(hsl.lightness.clamp(0.52, 0.68))
          .toColor();
      final override = pluginAccent;
      if (override != null) tuned = Color.lerp(tuned, override, 0.55)!;
      accentColor = tuned;
      accentNotifier.value = tuned;
      _notify();
    } catch (_) {
      // 封面加载失败或跨域时沿用平台主色。
    }
  }

  Future<void> togglePlay() async {
    final song = current;
    if (song == null) {
      await playSingle(DemoPlatform.demoSong);
      return;
    }
    if (loadError != null) {
      await _startSong(song);
      return;
    }
    if (!_audioEnabled) {
      playing = !playing;
      _notify();
      return;
    }
    final p = player;
    if (p == null) return;
    try {
      if (p.playing) {
        await p.pause();
      } else {
        if (p.processingState == ProcessingState.completed) {
          await p.seek(Duration.zero);
        }
        // just_audio 的 play() 要等整首歌播完才完成，不能 await，否则会阻塞控制调用。
        unawaited(p.play().catchError((Object e) {
          if (current?.key == song.key) {
            _failWithMessage(_playToken, '播放失败：${_friendlyError(e)}',
                skipOnFailure: false);
          }
        }));
      }
    } catch (e) {
      showToast('播放控制失败：${_friendlyError(e)}');
    }
  }

  Future<void> seek(Duration pos) async {
    final total = duration;
    var target = pos;
    if (target < Duration.zero) target = Duration.zero;
    if (total > Duration.zero && target > total) target = total;
    positionNotifier.value = target;
    if (lyrics.isNotEmpty) {
      final idx = _indexFor(target);
      if (idx != currentLyricIndex) {
        currentLyricIndex = idx;
        _notify();
      }
    }
    final p = player;
    if (p != null) {
      try {
        await p.seek(target);
      } catch (_) {}
    }
    _syncPlaybackState();
  }

  Future<void> next({bool auto = false, bool skipOnFailure = false}) async {
    if (queue.isEmpty || current == null) return;
    if (auto && playMode == PlayMode.repeatOne) {
      _replayCurrent();
      return;
    }
    var newIndex = queueIndex;
    switch (playMode) {
      case PlayMode.shuffle:
        if (queue.length <= 1) {
          newIndex = 0;
        } else {
          final rnd = Random();
          do {
            newIndex = rnd.nextInt(queue.length);
          } while (newIndex == queueIndex);
        }
        break;
      case PlayMode.repeatOne:
      case PlayMode.sequence:
        if (queueIndex + 1 < queue.length) {
          newIndex = queueIndex + 1;
        } else if (auto) {
          _stopAtEnd();
          return;
        } else {
          newIndex = 0;
        }
        break;
      case PlayMode.infinite:
        if (queueIndex + 1 < queue.length) {
          newIndex = queueIndex + 1;
        } else {
          final added = await _extendInfiniteQueue();
          newIndex = added > 0 ? queueIndex + 1 : 0;
        }
        break;
    }
    if (newIndex < 0 || newIndex >= queue.length) return;
    queueIndex = newIndex;
    await _startSong(queue[queueIndex], skipOnFailure: skipOnFailure);
  }

  Future<void> previous() async {
    if (queue.isEmpty || current == null) return;
    if (position > const Duration(seconds: 3)) {
      await seek(Duration.zero);
      return;
    }
    var newIndex = queueIndex - 1;
    if (newIndex < 0) newIndex = queue.length - 1;
    if (newIndex < 0 || newIndex >= queue.length) return;
    queueIndex = newIndex;
    await _startSong(queue[queueIndex]);
  }

  void _stopAtEnd() {
    playing = false;
    loading = false;
    buffering = false;
    _notify();
  }

  Future<int> _extendInfiniteQueue() async {
    final seed = current;
    if (seed == null) return 0;
    try {
      final firstArtist = seed.artist.split(RegExp(r'[/、,&]')).first.trim();
      final list = await PlatformRegistry.of(MusicSource.netease)
          .search(firstArtist.isEmpty ? seed.title : firstArtist, limit: 10);
      final keys = queue.map((s) => s.key).toSet();
      final softs = queue.map((s) => s.softKey).toSet();
      final added = <Song>[];
      for (final s in list) {
        if (added.length >= 5) break;
        if (keys.contains(s.key) || softs.contains(s.softKey)) continue;
        keys.add(s.key);
        softs.add(s.softKey);
        added.add(s);
      }
      if (added.isEmpty) return 0;
      queue = [...queue, ...added];
      _notify();
      showToast('无限播放：已按「${firstArtist.isEmpty ? seed.artist : firstArtist}」补充 ${added.length} 首相似歌曲');
      return added.length;
    } catch (_) {
      return 0;
    }
  }

  void cyclePlayMode() {
    playMode = playMode.nextMode;
    _prefs?.setString('mvp_play_mode_v1', playMode.name);
    _notify();
    showToast('${playMode.label} · ${playMode.hint}');
  }

  Future<void> addToQueue(Song song) async {
    if (current == null && queue.isEmpty) {
      await playSingle(song);
      return;
    }
    if (_queueContains(song)) {
      showToast('《${song.title}》已在播放队列中');
      return;
    }
    queue = [...queue, song];
    if (queueIndex < 0) queueIndex = 0;
    _notify();
    showToast('已加入播放队列：《${song.title}》');
  }

  void playNext(Song song) {
    if (current == null) {
      playSingle(song);
      return;
    }
    if (_queueContains(song)) {
      showToast('《${song.title}》已在播放队列中');
      return;
    }
    final insertAt = (queueIndex + 1).clamp(0, queue.length);
    queue = [...queue]..insert(insertAt, song);
    _notify();
    showToast('已设为下一首播放：《${song.title}》');
  }

  void removeFromQueue(int index) {
    if (index < 0 || index >= queue.length) return;
    if (index == queueIndex) {
      showToast('当前正在播放的歌曲不可移除');
      return;
    }
    queue = [...queue]..removeAt(index);
    if (index < queueIndex) queueIndex--;
    _notify();
  }

  void reorderQueue(int oldIndex, int newIndex) {
    if (oldIndex < 0 || oldIndex >= queue.length) return;
    var target = newIndex;
    if (target > oldIndex) target--;
    if (target < 0 || target >= queue.length || target == oldIndex) return;
    final currentKey = current?.key;
    final list = [...queue];
    final moved = list.removeAt(oldIndex);
    list.insert(target, moved);
    queue = list;
    if (currentKey != null) {
      final idx = queue.indexWhere((s) => s.key == currentKey);
      if (idx >= 0) queueIndex = idx;
    }
    _notify();
  }

  void clearQueue() {
    if (current != null) {
      queue = [current!];
      queueIndex = 0;
    } else {
      queue = [];
      queueIndex = -1;
    }
    _notify();
    showToast('已清空播放队列');
  }

  // ---------------------------------------------------------------------------
  // 每日推荐 / 顶栏状态 / 音量
  // ---------------------------------------------------------------------------

  Future<void> loadDailyRecommendations() async {
    if (dailyLoading) return;
    dailyLoading = true;
    _notify();
    try {
      final list = await fetchNeteaseDailySongs(limit: 30);
      if (!_disposed && list.isNotEmpty) {
        dailySongs
          ..clear()
          ..addAll(list);
      }
    } catch (_) {
      // 网络不可用时静默失败，首页隐藏每日推荐区块。
    } finally {
      if (!_disposed) {
        dailyLoading = false;
        _notify();
      }
    }
  }

  Future<void> setSearchOnly(MusicSource? source) async {
    if (searchOnly == source) return;
    searchOnly = source;
    _notify();
    if (searchQuery.trim().isNotEmpty) {
      await search(searchQuery, only: source);
    }
  }

  void openShellTab(int index) {
    shellTabRequest.value = index;
  }

  Future<void> setVolume(double v) async {
    volume = v.clamp(0.0, 1.0);
    try {
      await _player?.setVolume(volume);
    } catch (_) {}
    _notify();
  }

  // ---------------------------------------------------------------------------
  // 搜索
  // ---------------------------------------------------------------------------

  Future<void> search(String keyword, {MusicSource? only}) async {
    final q = keyword.trim();
    if (q.isEmpty) {
      showToast('请输入搜索关键词');
      return;
    }
    searchQuery = q;
    _addSearchHistory(q);
    final token = ++_searchToken;
    searching = true;
    results = [];
    notices = [];
    _searchBuckets.clear();
    _notify();

    final sources = only != null ? [only] : kSearchSources;
    await Future.wait(sources.map((src) async {
      try {
        final list = await PlatformRegistry.of(src).search(q, limit: 12);
        if (token != _searchToken) return;
        _searchBuckets[src] = list;
        _rebuildResults();
        _notify();
      } catch (e) {
        if (token != _searchToken) return;
        final infoOnly = e is PlaybackUnavailable;
        notices = [
          ...notices,
          SearchNotice(src.shortLabel, _friendlyError(e), error: !infoOnly),
        ];
        _rebuildResults();
        _notify();
      }
    }));
    if (token == _searchToken) {
      searching = false;
      _notify();
    }
  }

  void _rebuildResults() {
    final merged = <Song>[];
    final indexBySoft = <String, int>{};
    final activeSources = kSearchSources.where((s) => _searchBuckets.containsKey(s)).toList();
    var round = 0;
    var anyLeft = true;
    while (anyLeft) {
      anyLeft = false;
      for (final src in activeSources) {
        final bucket = _searchBuckets[src]!;
        if (round >= bucket.length) continue;
        anyLeft = true;
        final incoming = bucket[round];
        final key = incoming.softKey;
        final existingIdx = indexBySoft[key];
        if (existingIdx == null) {
          indexBySoft[key] = merged.length;
          merged.add(incoming);
        } else {
          final existing = merged[existingIdx];
          if (existing.source == incoming.source) continue;
          if (existing.source != MusicSource.netease &&
              incoming.source == MusicSource.netease) {
            final also = <MusicSource>{
              ...existing.alsoOn,
              existing.source,
              ...incoming.alsoOn,
            }..remove(MusicSource.netease);
            merged[existingIdx] = incoming.copyWith(alsoOn: also.toList());
          } else {
            final also = <MusicSource>{
              ...existing.alsoOn,
              incoming.source,
              ...incoming.alsoOn,
            }..remove(existing.source);
            merged[existingIdx] = existing.copyWith(alsoOn: also.toList());
          }
        }
      }
      round++;
    }
    results = merged;
  }

  void _addSearchHistory(String keyword) {
    searchHistory.remove(keyword);
    searchHistory.insert(0, keyword);
    if (searchHistory.length > 12) searchHistory.removeRange(12, searchHistory.length);
    _saveSearchHistory();
  }

  void removeSearchHistory(String keyword) {
    searchHistory.remove(keyword);
    _saveSearchHistory();
    _notify();
  }

  void clearSearchHistory() {
    searchHistory.clear();
    _saveSearchHistory();
    _notify();
    showToast('已清空搜索历史');
  }

  // ---------------------------------------------------------------------------
  // 收藏 / 最近播放
  // ---------------------------------------------------------------------------

  bool isFavorite(Song song) => favorites.any((e) => e.key == song.key);

  void toggleFavorite(Song song) {
    final idx = favorites.indexWhere((e) => e.key == song.key);
    if (idx >= 0) {
      favorites.removeAt(idx);
      showToast('已取消收藏：《${song.title}》');
    } else {
      favorites.insert(0, song);
      showToast('已加入收藏：《${song.title}》');
    }
    _saveFavorites();
    _notify();
  }

  void removeFavorite(Song song) {
    favorites.removeWhere((e) => e.key == song.key);
    _saveFavorites();
    _notify();
  }

  void clearFavorites() {
    favorites.clear();
    _saveFavorites();
    _notify();
    showToast('已清空收藏夹');
  }

  void _pushRecent(Song song) {
    recent.removeWhere((e) => e.key == song.key);
    recent.insert(0, song);
    if (recent.length > 60) recent.removeRange(60, recent.length);
    _saveRecent();
  }

  void clearRecent() {
    recent.clear();
    _saveRecent();
    _notify();
    showToast('已清空最近播放');
  }

  // ---------------------------------------------------------------------------
  // 设置
  // ---------------------------------------------------------------------------

  void setVisualMode(VisualMode mode) {
    visualMode = mode;
    _prefs?.setString('mvp_visual_mode_v1', mode.name);
    _notify();
  }

  void setShowTranslation(bool value) {
    showTranslation = value;
    _prefs?.setBool('mvp_show_translation_v1', value);
    _notify();
  }

  // ---------------------------------------------------------------------------

  String _friendlyError(Object e) {
    if (e is HttpFetchException) return e.message;
    if (e is PlaybackUnavailable) return e.message;
    if (e is TimeoutException) return '请求超时，请检查网络后重试';
    final s = e.toString();
    return s.startsWith('Exception: ') ? s.substring(11) : s;
  }

  @override
  void dispose() {
    _disposed = true;
    _playToken++;
    _searchToken++;
    final bridge = _playbackBridge;
    if (bridge != null) {
      bridge
        ..play = null
        ..pause = null
        ..stop = null
        ..next = null
        ..previous = null
        ..seek = null;
    }
    for (final s in _subs) {
      s.cancel();
    }
    _eqDebounce?.cancel();
    _player?.dispose();
    positionNotifier.dispose();
    accentNotifier.dispose();
    shellTabRequest.dispose();
    super.dispose();
  }
}

/// 通过 InheritedNotifier 向整棵组件树提供 AppState，状态变化时自动重建依赖页面。
class AppScope extends InheritedNotifier<AppState> {
  const AppScope({super.key, required AppState state, required super.child})
      : super(notifier: state);

  static AppState of(BuildContext context) {
    final scope = context.dependOnInheritedWidgetOfExactType<AppScope>();
    assert(scope != null, 'AppScope 未在组件树中找到');
    return scope!.notifier!;
  }

  static AppState read(BuildContext context) {
    final scope = context.getInheritedWidgetOfExactType<AppScope>();
    assert(scope != null, 'AppScope 未在组件树中找到');
    return scope!.notifier!;
  }
}