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
import 'app_info.dart';
import 'app_log.dart';
import 'equalizer.dart';
import 'auth.dart';
import 'http_transport.dart';
import 'local_metadata.dart';
import 'lrc.dart';
import 'lyric_store.dart';
import 'models.dart';
import 'platform_services.dart';
import 'platforms.dart';
import 'playback_service.dart';
import 'plugin_system.dart';
import 'update_service.dart';

const Color kDefaultAccent = Color(0xFF00F5D4);

/// 歌词颜色预设（与 Win 端 10 色 + 自定义 Hex 对齐）。
const List<Color> kLyricColorPresets = [
  Color(0xFFFFFFFF),
  Color(0xFFF5A623),
  Color(0xFFFF6B6B),
  Color(0xFF00F5D4),
  Color(0xFF46E3FF),
  Color(0xFFB388FF),
  Color(0xFFFF7AD9),
  Color(0xFFE9FF70),
  Color(0xFF7CF29C),
  Color(0xFFFF9F5A),
];

class _CachedTarget {
  final PlaybackTarget target;
  final DateTime expiresAt;
  const _CachedTarget(this.target, this.expiresAt);
}

class AppState extends ChangeNotifier with WidgetsBindingObserver {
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
  PlayMode playMode = PlayMode.listLoop;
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

  // 音量（Windows 默认 0.85，持久化并支持静音前音量恢复）
  double volume = 0.85;
  bool muted = false;
  double _volumeBeforeMute = 0.85;

  // 歌词持久缓存（内存 LRU + 文件原子写 + 旧 prefs 迁移），前后多首后台预热
  final LyricStore _lyricStore = LyricStore(capacity: 240);
  final Map<String, Future<List<LyricLine>>> _lyricInflight = {};
  final Map<String, DateTime> _lyricEmptyUntil = {};
  final List<Song> _warmQueue = [];
  final Set<String> _warmQueued = {};
  bool _warming = false;
  bool lyricsFailed = false;
  static const int _warmAhead = 6;
  static const int _warmBehind = 2;
  static const int _warmMax = 96;
  String _lastDesktopLyricSig = '';
  Timer? _desktopLyricDebounce;

  // 设置（Windows v1.0.7 对齐项，统一持久化在 mvp_prefs_v2）
  bool resumeLast = true;
  bool autoTheme = true;
  bool desktopLyric = false;
  double desktopLyricFont = 30;
  bool globalMediaKeys = true;
  int fpsCap = 0; // 0=默认 / 30 / 60
  String bootStyle = '3d'; // 3d / ring / none
  int sleepAction = 0; // 0=暂停播放 1=退出应用
  String quality = 'auto'; // auto / standard / higher / lossless
  double fontScale = 1.0; // 0.85 – 1.35
  Color lyricColor = Colors.white;
  String lyricColorHex = '#FFFFFFFF';
  double lyricFontScale = 1.0; // 0.8 – 1.5
  double lyricOffsetMs = 0; // 正数 = 歌词延后出现
  String backgroundImagePath = '';
  bool onboardingDone = false;

  // 播放断点 / 音源预热 / 看门狗
  Timer? _watchdogTimer;
  Timer? _statsTimer;
  Timer? _savePlaybackTimer;
  Timer? _sleepTimer;
  DateTime? sleepFireAt;
  int sleepMinutes = 0;
  Duration _lastWatchdogPos = Duration.zero;
  int _stallTicks = 0;
  bool _recovering = false;
  DateTime _lastRecoveryAt = DateTime.fromMillisecondsSinceEpoch(0);
  bool _shouldBePlaying = false;
  bool _prefetchingTarget = false;
  final Map<String, _CachedTarget> _targetCache = {};

  // 运行统计（本次运行）
  int playedCount = 0;
  int listenedSeconds = 0;
  double memoryMb = 0;
  SystemInfoData systemInfo = const SystemInfoData();
  String dataDir = '';

  // 音频输出设备
  List<AudioDeviceInfo> audioDevices = const [];
  String audioDeviceId = '';
  StreamSubscription<PlatformEvent>? _platformSub;

  // 我的歌单（四平台登录账号）+ 本机自建歌单
  final List<Playlist> myPlaylists = [];
  bool myPlaylistsLoading = false;
  String playlistsError = '';
  final Map<String, List<Song>> _playlistTracks = {};
  final Map<String, DateTime> _playlistTracksAt = {};
  final List<LocalPlaylist> localPlaylists = [];
  bool importingLocalFolder = false;

  // 检查更新
  UpdateCheckResult? updateCheck;
  bool checkingUpdate = false;
  bool updateNoticeDismissed = false;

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
    await AppLog.init();
    await _lyricStore.load(prefs: _prefs);
    _dataDirInit();
    _loadPersisted();
    _loadLocalMusic();
    _loadLocalPlaylists();
    _wirePlaybackBridge();
    _wirePlatformServices();
    try {
      WidgetsBinding.instance.addObserver(this);
    } catch (_) {}
    if (_audioEnabled) {
      try {
        final session = await AudioSession.instance;
        await session.configure(const AudioSessionConfiguration.music());
      } catch (_) {
        // 音频会话配置失败时使用系统默认，不影响播放。
      }
      // 提前初始化播放器并绑定流。
      final p = player;
      if (p == null) {
        _playerInitFailed = true;
      } else {
        try {
          await p.setVolume(volume);
        } catch (_) {}
      }
      _startTimers();
    }
    accentColor = _baseAccent();
    accentNotifier.value = accentColor;
    _sanitizeVisualMode();
    _initialized = true;
    _syncPlaybackState();
    _maybeUpdateDesktopLyric(force: true);
    notifyListeners();
    AppLog.info('启动 $kAppProduct $kAppVersionLabel（音频=${_audioEnabled ? '开' : '关'}，平台=${defaultTargetPlatform.name}）');
    if (_audioEnabled) {
      unawaited(loadDailyRecommendations());
      unawaited(_refreshSystemInfo());
      unawaited(refreshAudioDevices(silent: true));
      unawaited(_restorePlaybackAfterInit());
      unawaited(autoCheckForUpdate());
    }
  }

  Future<void> _dataDirInit() async {
    try {
      dataDir = await appDataDirPath();
    } catch (_) {
      dataDir = '';
    }
  }

  Color _baseAccent() {
    final source = current?.source ?? MusicSource.netease;
    return pluginAccent ??
        (source == MusicSource.demo
            ? kDefaultAccent
            : Color.lerp(source.color, kDefaultAccent, 0.35)!);
  }

  void _sanitizeVisualMode() {
    if (visualMode.requiresMuseViz && !museVizEnabled) {
      visualMode = VisualMode.stage;
      _prefs?.setString('mvp_visual_mode_v1', visualMode.name);
    }
  }

  void _startTimers() {
    _watchdogTimer?.cancel();
    _statsTimer?.cancel();
    _watchdogTimer = Timer.periodic(const Duration(seconds: 3), (_) => _watchdogTick());
    _statsTimer = Timer.periodic(const Duration(seconds: 1), (_) => _statsTick());
  }

  Future<void> _restorePlaybackAfterInit() async {
    final song = current;
    if (!resumeLast || song == null) return;
    final pos = position;
    await _startSong(
      song,
      startAt: pos,
      autoPlay: false,
      recordRecent: false,
      persist: false,
      restoring: true,
    );
    if (_disposed || current?.key != song.key) return;
    if (loadError == null) {
      AppLog.info('断点恢复：${song.title} @ ${pos.inSeconds}s');
      showToast('已恢复上次播放：《${song.title}》 @ ${_fmtClock(pos)}');
    }
  }

  String _fmtClock(Duration d) {
    final m = d.inMinutes;
    final s = d.inSeconds % 60;
    return '$m:${s.toString().padLeft(2, '0')}';
  }

  /// 统一状态变更出口：同步系统媒体通知 / 锁屏状态后再通知界面刷新。
  void _notify() {
    if (_disposed) return;
    _syncPlaybackState();
    _maybeUpdateDesktopLyric();
    notifyListeners();
  }

  void _maybeUpdateDesktopLyric({bool force = false}) {
    final song = current;
    LyricLine? line;
    if (lyrics.isNotEmpty && currentLyricIndex >= 0 && currentLyricIndex < lyrics.length) {
      line = lyrics[currentLyricIndex];
    }
    final text = line?.text ?? song?.title ?? '';
    final trans = showTranslation ? (line?.translation ?? '') : '';
    final sig = '$desktopLyric|$text|$trans|${accentColor.value}|$desktopLyricFont|$showTranslation';
    if (!force && sig == _lastDesktopLyricSig) return;
    _lastDesktopLyricSig = sig;
    _desktopLyricDebounce?.cancel();
    _desktopLyricDebounce = Timer(const Duration(milliseconds: 40), () {
      if (_disposed) return;
      unawaited(PlatformServices.instance.setDesktopLyric(DesktopLyricState(
        visible: desktopLyric,
        text: text,
        translation: trans,
        accentArgb: accentColor.value,
        fontPx: desktopLyricFont,
      )));
    });
  }

  // ---------------------------------------------------------------------------
  // 平台事件（休眠唤醒 / 音频设备变化 / 全屏）
  // ---------------------------------------------------------------------------

  void _wirePlatformServices() {
    final services = PlatformServices.instance;
    services.attach();
    _platformSub?.cancel();
    _platformSub = services.events.listen(_onPlatformEvent);
    if (services.isSupported) {
      unawaited(services.setMediaKeysEnabled(globalMediaKeys));
    }
  }

  void _onPlatformEvent(PlatformEvent ev) {
    switch (ev.type) {
      case 'sleep':
        AppLog.info('系统即将休眠，保存播放断点');
        unawaited(_persistPlaybackNow());
        unawaited(_lyricStore.flush());
        break;
      case 'wake':
        AppLog.info('系统唤醒');
        unawaited(_recoverAfterInterruption('休眠唤醒'));
        break;
      case 'deviceChanged':
        AppLog.info('音频输出设备变化');
        unawaited(refreshAudioDevices(silent: true));
        unawaited(_recoverAfterInterruption('音频设备切换'));
        break;
      case 'fullscreen':
      case 'audioRoute':
        if (!_disposed) _notify();
        break;
    }
  }

  Future<void> _recoverAfterInterruption(String reason) async {
    if (!_audioEnabled || _disposed) return;
    await Future<void>.delayed(const Duration(milliseconds: 320));
    if (_disposed) return;
    unawaited(_applyEqToNative());
    try {
      await _player?.setVolume(volume);
    } catch (_) {}
    if (_shouldBePlaying) {
      await _ensurePlaying(reason: reason);
    }
  }

  Future<void> _ensurePlaying({required String reason, bool allowRestart = true}) async {
    if (_recovering || _disposed || !_audioEnabled) return;
    final now = DateTime.now();
    if (now.difference(_lastRecoveryAt) < const Duration(milliseconds: 700)) return;
    _lastRecoveryAt = now;
    final song = current;
    final p = _player;
    if (song == null || p == null) return;
    _recovering = true;
    try {
      if (p.processingState == ProcessingState.completed) {
        _handleCompleted();
        return;
      }
      if (!p.playing) {
        if (p.processingState == ProcessingState.ready) {
          unawaited(p.play().catchError((Object e) {
            AppLog.warn('播放恢复继续失败($reason)：$e');
          }));
          AppLog.info('播放恢复($reason)：继续播放');
        } else if (allowRestart) {
          final pos = position;
          _targetCache.remove(song.key);
          AppLog.info('播放恢复($reason)：重新载入音源 @ ${pos.inSeconds}s');
          await _startSong(
            song,
            startAt: pos,
            autoPlay: true,
            recordRecent: false,
          );
        }
      } else {
        _shouldBePlaying = true;
      }
      try {
        await _player?.setVolume(volume);
      } catch (_) {}
      await _applyEqToNative();
    } catch (e) {
      AppLog.warn('播放恢复失败($reason)：$e');
    } finally {
      _recovering = false;
    }
  }

  void _watchdogTick() {
    if (!_audioEnabled || !playing || loading || buffering) {
      _stallTicks = 0;
      return;
    }
    final p = _player;
    if (p == null) return;
    final pos = position;
    if (p.processingState != ProcessingState.completed && pos == _lastWatchdogPos) {
      _stallTicks++;
      if (_stallTicks >= 2) {
        _stallTicks = 0;
        AppLog.warn('播放看门狗：进度停滞于 ${pos.inSeconds}s，尝试恢复');
        unawaited(_ensurePlaying(reason: '进度停滞'));
      }
    } else {
      _stallTicks = 0;
    }
    _lastWatchdogPos = pos;
  }

  void _statsTick() {
    if (!_audioEnabled) return;
    if (playing && !loading && !buffering && _player != null) {
      listenedSeconds++;
    }
    if (sleepFireAt != null && !_disposed) {
      notifyListeners();
    }
  }

  String get sleepRemainingLabel {
    final at = sleepFireAt;
    if (at == null) return '';
    var left = at.difference(DateTime.now()).inSeconds;
    if (left < 0) left = 0;
    final m = left ~/ 60;
    final s = left % 60;
    return '${m.toString().padLeft(2, '0')}:${s.toString().padLeft(2, '0')}';
  }

  void setSleepTimer(int minutes, {int? action, Duration? debugDuration}) {
    if (action != null) sleepAction = action.clamp(0, 1);
    _sleepTimer?.cancel();
    _sleepTimer = null;
    if (minutes <= 0) {
      sleepMinutes = 0;
      sleepFireAt = null;
      _savePrefsV2();
      _notify();
      showToast('已关闭睡眠定时');
      return;
    }
    sleepMinutes = minutes;
    final duration = debugDuration ?? Duration(minutes: minutes);
    sleepFireAt = DateTime.now().add(duration);
    _sleepTimer = Timer(duration, () {
      unawaited(_fireSleepTimer());
    });
    _savePrefsV2();
    _notify();
    showToast('睡眠定时：$minutes 分钟后${sleepAction == 1 ? '退出应用' : '暂停播放'}');
  }

  Future<void> _fireSleepTimer() async {
    _sleepTimer = null;
    sleepFireAt = null;
    sleepMinutes = 0;
    _savePrefsV2();
    if (_disposed) return;
    if (sleepAction == 1) {
      AppLog.info('睡眠定时触发：退出应用');
      await _persistPlaybackNow();
      await PlatformServices.instance.quitApp();
      return;
    }
    _shouldBePlaying = false;
    await _servicePause();
    try {
      await _player?.pause();
    } catch (_) {}
    playing = false;
    showToast('睡眠定时已到：已暂停播放');
    _notify();
    unawaited(_persistPlaybackNow());
  }

  @visibleForTesting
  Future<void> triggerSleepTimerForTest() => _fireSleepTimer();

  /// 测试用：手动触发与启动时相同的断点恢复流程。
  @visibleForTesting
  Future<void> restorePlaybackForTest() => _restorePlaybackAfterInit();

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.paused ||
        state == AppLifecycleState.inactive ||
        state == AppLifecycleState.detached) {
      unawaited(_persistPlaybackNow());
      unawaited(_lyricStore.flush());
    }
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
      _shouldBePlaying = true;
      unawaited(p.play().catchError((Object e) {
        if (current?.key == song.key) {
          _failWithMessage(_playToken, '播放失败：${_friendlyError(e)}',
              skipOnFailure: false);
        }
      }));
    } catch (_) {}
  }

  Future<void> _servicePause() async {
    _shouldBePlaying = false;
    final p = player;
    if (p == null) return;
    try {
      await p.pause();
    } catch (_) {}
  }

  Future<void> _serviceStop() async {
    _shouldBePlaying = false;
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
      case PlayMode.listLoop:
        repeat = AudioServiceRepeatMode.all;
        break;
      case PlayMode.sequence:
        break;
      case PlayMode.repeatOne:
        repeat = AudioServiceRepeatMode.one;
        break;
      case PlayMode.shuffle:
        shuffle = AudioServiceShuffleMode.all;
        break;
      case PlayMode.infinite:
        repeat = AudioServiceRepeatMode.all;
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
      final savedVolume = p.getDouble('mvp_volume_v1');
      if (savedVolume != null) {
        volume = savedVolume.clamp(0.0, 1.0).toDouble();
      }
      final savedBeforeMute = p.getDouble('mvp_volume_before_mute_v1');
      if (savedBeforeMute != null && savedBeforeMute > 0.01) {
        _volumeBeforeMute = savedBeforeMute.clamp(0.05, 1.0).toDouble();
      }
      final savedMuted = p.getBool('mvp_muted_v1') ?? false;
      if (volume > 0.01) {
        _volumeBeforeMute = volume;
        muted = false;
      } else {
        muted = savedMuted;
      }
      _loadAccounts();
    } catch (_) {
      // 本地数据损坏时忽略，使用默认值。
    }
    _loadPrefsV2();
    _loadPlugins();
    _loadEq();
    _loadPlaybackState();
  }

  static const List<String> _kBootStyles = ['3d', 'ring', 'none'];
  static const List<String> _kQualities = ['auto', 'standard', 'higher', 'lossless'];

  void _loadPrefsV2() {
    final p = _prefs;
    if (p == null) return;
    try {
      final raw = p.getString('mvp_prefs_v2');
      if (raw == null || raw.isEmpty) return;
      final m = jsonDecode(raw);
      if (m is! Map) return;
      bool b(String k, bool def) => m[k] is bool ? m[k] as bool : def;
      String str(String k, String def) => m[k] is String ? (m[k] as String) : def;
      double dbl(String k, double def) {
        final v = m[k];
        return v is num ? v.toDouble() : def;
      }
      int integer(String k, int def) {
        final v = m[k];
        return v is num ? v.toInt() : def;
      }
      resumeLast = b('resumeLast', resumeLast);
      autoTheme = b('autoTheme', autoTheme);
      desktopLyric = b('desktopLyric', desktopLyric);
      desktopLyricFont = dbl('desktopLyricFont', desktopLyricFont).clamp(20, 48).toDouble();
      globalMediaKeys = b('globalMediaKeys', globalMediaKeys);
      final fps = integer('fpsCap', fpsCap);
      fpsCap = (fps == 30 || fps == 60) ? fps : 0;
      final bs = str('bootStyle', bootStyle);
      bootStyle = _kBootStyles.contains(bs) ? bs : bootStyle;
      sleepAction = integer('sleepAction', sleepAction) == 1 ? 1 : 0;
      final q = str('quality', quality);
      quality = _kQualities.contains(q) ? q : quality;
      fontScale = dbl('fontScale', fontScale).clamp(0.85, 1.35).toDouble();
      lyricFontScale = dbl('lyricFontScale', lyricFontScale).clamp(0.8, 1.5).toDouble();
      lyricOffsetMs = dbl('lyricOffsetMs', lyricOffsetMs).clamp(-5000, 5000).toDouble();
      final hex = str('lyricColorHex', lyricColorHex);
      final parsed = parseHexColor(hex);
      if (parsed != null) {
        lyricColor = parsed;
        lyricColorHex = normalizeHexColor(parsed);
      }
      backgroundImagePath = str('backgroundImagePath', backgroundImagePath);
      onboardingDone = b('onboardingDone', onboardingDone);
    } catch (_) {}
    PlatformSession.quality = quality;
  }

  Future<void> _savePrefsV2() async {
    final p = _prefs;
    if (p == null) return;
    try {
      await p.setString(
        'mvp_prefs_v2',
        jsonEncode({
          'resumeLast': resumeLast,
          'autoTheme': autoTheme,
          'desktopLyric': desktopLyric,
          'desktopLyricFont': desktopLyricFont,
          'globalMediaKeys': globalMediaKeys,
          'fpsCap': fpsCap,
          'bootStyle': bootStyle,
          'sleepAction': sleepAction,
          'quality': quality,
          'fontScale': fontScale,
          'lyricFontScale': lyricFontScale,
          'lyricOffsetMs': lyricOffsetMs,
          'lyricColorHex': lyricColorHex,
          'backgroundImagePath': backgroundImagePath,
          'onboardingDone': onboardingDone,
        }),
      );
    } catch (_) {}
  }

  void _loadPlaybackState() {
    // 关闭「启动时继续上次播放」时不恢复上次队列/断点，避免误触发续播。
    if (!resumeLast) return;
    final raw = _prefs?.getString('mvp_playback_state_v1');
    if (raw == null || raw.isEmpty) return;
    try {
      final m = jsonDecode(raw);
      if (m is! Map) return;
      final restored = <Song>[];
      final qRaw = m['queue'];
      if (qRaw is List) {
        for (final item in qRaw.whereType<Map>()) {
          try {
            restored.add(Song.fromJson(item.map((k, v) => MapEntry('$k', v))));
          } catch (_) {}
        }
      }
      if (restored.isEmpty) return;
      var idx = (m['index'] as num?)?.toInt() ?? 0;
      if (idx < 0 || idx >= restored.length) idx = 0;
      queue = restored;
      queueIndex = idx;
      current = queue[idx];
      final savedMs = (m['posMs'] as num?)?.toInt() ?? 0;
      var pos = Duration(milliseconds: savedMs < 0 ? 0 : savedMs);
      if (current!.duration > Duration.zero && pos > current!.duration) {
        pos = current!.duration;
      }
      duration = current!.duration;
      positionNotifier.value = pos;
      final cached = _lyricStore.get(current!.key);
      if (cached != null) {
        lyrics = cached;
      } else {
        lyrics = const [];
      }
      lyricsLoading = false;
      currentLyricIndex = lyrics.isEmpty ? -1 : _indexFor(pos);
      playing = false;
    } catch (_) {
      // 断点数据损坏时忽略。
    }
  }

  Future<void> _persistPlaybackNow() async {
    final p = _prefs;
    if (p == null) return;
    _savePlaybackTimer?.cancel();
    _savePlaybackTimer = null;
    try {
      await p.setString(
        'mvp_playback_state_v1',
        jsonEncode({
          'queue': queue.map((s) => s.toJson()).toList(),
          'index': queueIndex,
          'posMs': position.inMilliseconds,
          'savedAt': DateTime.now().millisecondsSinceEpoch,
        }),
      );
    } catch (_) {}
  }

  void _scheduleSavePlayback() {
    if (_disposed) return;
    _savePlaybackTimer?.cancel();
    _savePlaybackTimer = Timer(const Duration(milliseconds: 800), () {
      _savePlaybackTimer = null;
      unawaited(_persistPlaybackNow());
    });
  }

  void _onQueueChanged({bool songChanged = false}) {
    _scheduleSavePlayback();
    _scheduleLyricWarm();
    if (songChanged) unawaited(_prefetchNextTarget());
  }

  // ---------------------------------------------------------------------------
  // 均衡器 EQ
  // ---------------------------------------------------------------------------

  String get eqPresetLabel {
    final preset = eqPresetByKey(eqPreset);
    if (preset != null) return preset.label;
    return eqPreset == 'custom' ? '自定义' : eqPreset;
  }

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
              if (acc.uid.trim().isNotEmpty) {
                PlatformSession.setUid(acc.source, acc.uid);
              }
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
    PlatformSession.setUid(account.source, account.uid);
    await _saveAccounts();
    if (isSourceEnabled(account.source)) {
      unawaited(refreshMyPlaylists());
    }
    _notify();
  }

  Future<void> logoutAccount(MusicSource source) async {
    accounts.remove(source);
    PlatformCookies.set(source, null);
    PlatformSession.setUid(source, null);
    myPlaylists.removeWhere((p) => p.source == source);
    _playlistTracks.removeWhere((k, _) => k.startsWith('${source.name}:'));
    _playlistTracksAt.removeWhere((k, _) => k.startsWith('${source.name}:'));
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

  /// 当前生效的可视化强度（MuseViz 官方插件默认 1.25）。
  double get visualIntensity {
    for (final p in plugins) {
      if (p.enabled && (p.def.id == 'muse-viz' || p.def.type == PluginType.visualizer)) {
        return p.def.visualIntensity ?? 1.0;
      }
    }
    return 1.0;
  }

  List<Color>? get visualPalette {
    final palette = _activePlugin(PluginType.visualizer)?.def.palette;
    return (palette == null || palette.isEmpty) ? null : palette;
  }

  /// MuseViz 官方插件（3D 舞台之外的 Mineradio 封面 / 群唱舞台 / 莫比乌斯环）。
  bool get museVizEnabled => isPluginEnabled('muse-viz');

  /// 官方叠加插件：时钟 + 节拍点。
  bool get overlayPluginEnabled => isPluginEnabled('official-overlay');

  bool get statsPluginEnabled => _activePlugin(PluginType.stats) != null;

  /// 可视化菜单可用模式：3D 舞台始终可用，其余模式由 muse-viz 插件提供。
  List<VisualMode> get availableVisualModes {
    final muse = _enabledPluginDef('muse-viz');
    if (muse == null || muse.visualModes.isEmpty) return const [VisualMode.stage];
    final out = <VisualMode>[VisualMode.stage];
    for (final m in muse.visualModes) {
      if (!out.contains(m)) out.add(m);
    }
    return out;
  }

  bool isPluginEnabled(String id) => plugins.any((p) => p.def.id == id && p.enabled);

  MvPluginDef? _enabledPluginDef(String id) {
    for (final p in plugins) {
      if (p.enabled && p.def.id == id) return p.def;
    }
    return null;
  }

  /// 按平台音源插件（platform-ne/qq/kg/qs）过滤搜索、歌单与取流。
  bool isSourceEnabled(MusicSource source) {
    if (source == MusicSource.demo || source == MusicSource.local) return true;
    for (final p in plugins) {
      if (p.def.type == PluginType.platform && p.def.source == source) {
        return p.enabled;
      }
    }
    return true;
  }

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

  int get cachedLyricCount => _lyricStore.length;

  static const Set<String> _kLegacyBuiltinIds = {
    'official.theme.aurora',
    'official.visual.museviz',
    'official.lyric.overlay',
    'official.stats.panel',
    'official.tools.quick',
  };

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
    final builtinIds = kBuiltinPlugins.map((d) => d.id).toSet();
    for (final def in kBuiltinPlugins) {
      final saved = persisted.remove(def.id);
      plugins.add(InstalledPlugin(
        def: def,
        builtin: true,
        enabled: saved?.enabled ?? true,
      ));
    }
    for (final p in persisted.values) {
      if (p.def.id.startsWith('official.') ||
          builtinIds.contains(p.def.id) ||
          _kLegacyBuiltinIds.contains(p.def.id)) {
        continue;
      }
      try {
        plugins.add(InstalledPlugin(def: p.def, builtin: false, enabled: p.enabled));
      } catch (_) {}
    }
  }

  String get pluginDir => dataDir.isEmpty ? '' : p.join(dataDir, 'plugins');

  Future<void> _savePlugins() async {
    try {
      await _prefs?.setString(
        'mvp_plugins_v1',
        jsonEncode(plugins.map((p) => p.toJson()).toList()),
      );
    } catch (_) {}
    unawaited(_exportInstalledPlugins());
  }

  /// 导出已安装插件清单到数据目录 plugins/installed_plugins.json（不含任何 Cookie）。
  Future<String> _exportInstalledPlugins() async {
    if (pluginDir.isEmpty) return '';
    try {
      final dir = Directory(pluginDir);
      if (!await dir.exists()) await dir.create(recursive: true);
      final file = File(p.join(dir.path, 'installed_plugins.json'));
      await file.writeAsString(jsonEncode({
        'version': kAppVersion,
        'plugins': plugins
            .map((pl) => {
                  'id': pl.def.id,
                  'name': pl.def.name,
                  'type': pl.def.type.name,
                  'builtin': pl.builtin,
                  'enabled': pl.enabled,
                  'source': pl.def.source?.name,
                })
            .toList(),
      }));
      return file.path;
    } catch (_) {
      return '';
    }
  }

  Future<void> _refreshAccentForPlugins() async {
    _sanitizeVisualMode();
    final song = current;
    if (song != null) {
      await _loadAccentAsync(_playToken, song.coverUrl);
    } else {
      accentColor = _baseAccent();
      accentNotifier.value = accentColor;
      _notify();
    }
  }

  Future<void> setPluginEnabled(String id, bool enabled) async {
    final idx = plugins.indexWhere((p) => p.def.id == id);
    if (idx < 0) return;
    try {
      plugins[idx] = plugins[idx].copyWith(enabled: enabled);
      await _savePlugins();
      await _refreshAccentForPlugins();
      if (!_disposed) _notify();
      showToast('${enabled ? '已启用' : '已停用'}插件「${plugins[idx].def.name}」');
    } catch (e) {
      AppLog.warn('插件启停异常($id)：$e');
      showToast('插件操作失败：${_friendlyError(e)}');
    }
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
    String msg;
    switch (id) {
      case 'mute':
        msg = toggleMute();
        return msg;
      case 'copy-title':
        final song = current;
        if (song == null) {
          msg = '当前没有正在播放的歌曲';
        } else {
          final text = '${song.title} - ${song.artist}';
          try {
            await Clipboard.setData(ClipboardData(text: text));
          } catch (_) {}
          msg = '已复制歌曲信息：$text';
        }
        showToast(msg);
        return msg;
      case 'open-dir':
        final ok = await openPluginDir();
        return ok ? '已打开插件数据目录' : '已导出插件清单installed_plugins.json';
      case 'vol-up':
        final next = ((volume > 0.001 ? volume : _volumeBeforeMute) + 0.05).clamp(0.0, 1.0);
        await setVolume(next);
        msg = '音量 ${(next * 100).round()}%';
        showToast(msg);
        return msg;
      case 'vol-down':
        final base = volume > 0.001 ? volume : _volumeBeforeMute;
        final next = (base - 0.05).clamp(0.0, 1.0);
        await setVolume(next);
        msg = '音量 ${(next * 100).round()}%';
        showToast(msg);
        return msg;
      case 'clear_lyric_cache':
        await clearLyricCache();
        return '已清理全部歌词缓存';
      case 'toggle_translation':
        setShowTranslation(!showTranslation);
        msg = showTranslation ? '已开启歌词译文' : '已关闭歌词译文';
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

  /// 打开插件数据目录（导出已安装插件清单后由系统文件管理器打开）。
  Future<bool> openPluginDir() async {
    if (pluginDir.isEmpty) {
      showToast('当前平台无法定位应用数据目录');
      return false;
    }
    try {
      final dir = Directory(pluginDir);
      if (!await dir.exists()) await dir.create(recursive: true);
      final exported = await _exportInstalledPlugins();
      final ok = await PlatformServices.instance.openPath(dir.path);
      if (!ok && exported.isNotEmpty) {
        showToast('插件清单已导出：$exported');
      }
      return ok;
    } catch (e) {
      showToast('打开插件目录失败：${_friendlyError(e)}');
      return false;
    }
  }

  List<Song> _decodeSongs(String raw) {
    final decoded = jsonDecode(raw);
    if (decoded is! List) return const [];
    return decoded
        .whereType<Map>()
        .map((e) => Song.fromJson(e.map((k, v) => MapEntry('$k', v))))
        .toList();
  }

  PlayMode _playModeFromName(String? raw) => PlayModeX.fromName(raw);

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

  static bool isAudioPath(String path) =>
      LocalPlatform.allowedExtensions.contains(p.extension(path).toLowerCase());

  /// 读取标签 + 文件名回退，构造本地歌曲条目。
  Song buildLocalSong(String path, {String fallbackAlbum = '本地音乐'}) {
    var title = '';
    var artist = '';
    var album = fallbackAlbum;
    try {
      final tags = readLocalAudioTags(path);
      if (tags != null) {
        title = tags.title ?? '';
        artist = tags.artist ?? '';
        final tagAlbum = tags.album ?? '';
        if (tagAlbum.trim().isNotEmpty) album = tagAlbum.trim();
      }
    } catch (_) {}
    if (title.trim().isEmpty || artist.trim().isEmpty) {
      final meta = parseLocalFileName(path);
      if (title.trim().isEmpty) title = meta.title;
      if (artist.trim().isEmpty) artist = meta.artist;
    }
    return Song(
      id: path,
      source: MusicSource.local,
      title: title.trim().isEmpty ? '未知歌曲' : title.trim(),
      artist: artist.trim().isEmpty ? '未知歌手' : artist.trim(),
      album: album,
      localPath: path,
      playable: true,
    );
  }

  /// 打开系统文件选择器导入本地音频，复制到应用文档目录并写入本地资料库。
  Future<int> importLocalAudio() async {
    if (importingLocal || importingLocalFolder) return 0;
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
      final paths = result.files
          .map((f) => f.path)
          .whereType<String>()
          .where((x) => x.isNotEmpty)
          .toList();
      return await _importLocalPaths(paths);
    } catch (e) {
      showToast('导入本地音乐失败：${_friendlyError(e)}');
      return 0;
    } finally {
      importingLocal = false;
      _notify();
    }
  }

  /// 选择整个音乐文件夹：递归扫描音频文件，保留子目录结构复制到应用目录并合并标签元数据。
  Future<int> importLocalFolder() async {
    if (importingLocal || importingLocalFolder) return 0;
    String? dirPath;
    try {
      dirPath = await FilePicker.platform.getDirectoryPath(dialogTitle: '选择音乐文件夹');
    } catch (e) {
      showToast('无法打开文件夹选择器：${_friendlyError(e)}');
      return 0;
    }
    if (dirPath == null || dirPath.isEmpty) return 0;
    importingLocalFolder = true;
    _notify();
    try {
      final paths = <String>[];
      await for (final entity
          in Directory(dirPath).list(recursive: true, followLinks: false)) {
        if (entity is File && isAudioPath(entity.path)) {
          paths.add(entity.path);
        }
      }
      paths.sort();
      if (paths.isEmpty) {
        showToast('该文件夹内没有找到支持的音频文件');
        return 0;
      }
      return await _importLocalPaths(paths, baseDir: dirPath);
    } catch (e) {
      showToast('扫描本地文件夹失败：${_friendlyError(e)}');
      return 0;
    } finally {
      importingLocalFolder = false;
      _notify();
    }
  }

  String _sanitizeRelPath(String rel) {
    final parts = rel
        .split(RegExp(r'[\\/]+'))
        .where((seg) => seg.isNotEmpty && seg != '.' && seg != '..')
        .toList();
    return parts.isEmpty ? 'audio' : p.joinAll(parts);
  }

  Future<int> _importLocalPaths(List<String> paths, {String? baseDir}) async {
    final docs = await getApplicationDocumentsDirectory();
    final dir = Directory(p.join(docs.path, 'local_music'));
    if (!await dir.exists()) await dir.create(recursive: true);
    final existing = localSongs
        .map((s) => s.localPath)
        .whereType<String>()
        .toSet();
    var added = 0;
    var duplicates = 0;
    var damaged = 0;
    for (final srcPath in paths) {
      final src = File(srcPath);
      if (!isAudioPath(srcPath)) continue;
      try {
        if (!await src.exists()) {
          damaged++;
          continue;
        }
        final len = await src.length();
        if (len < 128) {
          damaged++;
          continue;
        }
        final rel = baseDir != null
            ? _sanitizeRelPath(p.relative(srcPath, from: baseDir))
            : p.basename(srcPath);
        final ext = p.extension(rel);
        final stem = p.withoutExtension(rel);
        var destPath = p.join(dir.path, rel);
        if (existing.contains(destPath)) {
          duplicates++;
          continue;
        }
        if (await File(destPath).exists()) {
          final sameSize = await File(destPath).length() == len;
          if (!sameSize) {
            var i = 1;
            do {
              destPath = p.join(dir.path, '$stem ($i)$ext');
              i++;
            } while (await File(destPath).exists() || existing.contains(destPath));
          }
        }
        if (existing.contains(destPath)) {
          duplicates++;
          continue;
        }
        final target = File(destPath);
        if (!await target.exists()) {
          await target.parent.create(recursive: true);
          await src.copy(destPath);
        }
        final song = buildLocalSong(
          destPath,
          fallbackAlbum: baseDir != null ? '本地文件夹' : '本地音乐',
        );
        localSongs.insert(0, song);
        existing.add(destPath);
        added++;
      } catch (_) {
        damaged++;
      }
    }
    localSongs.sort((a, b) => a.title.compareTo(b.title));
    if (added > 0) {
      await _saveLocalMusic();
      final extra = [
        if (duplicates > 0) '跳过重复 $duplicates 首',
        if (damaged > 0) '跳过损坏文件 $damaged 个',
      ];
      showToast('已导入 $added 首本地歌曲${extra.isEmpty ? '' : '（${extra.join('，')}）'}');
      AppLog.info('导入本地音乐：新增 $added，重复 $duplicates，损坏 $damaged');
    } else if (duplicates > 0 || damaged > 0) {
      final extra = [
        if (duplicates > 0) '重复 $duplicates 首',
        if (damaged > 0) '损坏 $damaged 个',
      ];
      showToast('没有新增本地歌曲（${extra.join('，')}）');
    } else {
      showToast('没有新增本地歌曲');
    }
    return added;
  }

  /// 清空本地音乐列表（保留应用目录中的音频文件，可再次导入）。
  Future<void> clearLocalSongs() async {
    final keys = localSongs.map((s) => s.key).toSet();
    if (keys.isEmpty) {
      showToast('本地音乐列表已是空的');
      return;
    }
    localSongs.clear();
    if (current != null && keys.contains(current!.key) && current!.source == MusicSource.local) {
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
    }
    queue.removeWhere((s) => keys.contains(s.key) && s.key != current?.key);
    if (queue.isEmpty) {
      queueIndex = current == null ? -1 : 0;
    } else {
      final idx = current == null ? -1 : queue.indexWhere((s) => s.key == current!.key);
      queueIndex = idx;
    }
    await _saveLocalMusic();
    unawaited(_persistPlaybackNow());
    showToast('已清空本地音乐列表（音频文件仍保留在磁盘）');
    _notify();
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
    for (final pl in localPlaylists) {
      pl.songs.removeWhere((s) => s.key == song.key);
    }
    await _saveLocalMusic();
    await _saveLocalPlaylists();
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
        String? root;
        try {
          final docs = await getApplicationDocumentsDirectory();
          root = p.join(docs.path, 'local_music');
        } catch (_) {
          root = null;
        }
        if (root == null || p.isWithin(root, path)) {
          final file = File(path);
          if (await file.exists()) await file.delete();
        }
      } catch (_) {}
    }
    unawaited(_persistPlaybackNow());
    showToast('已移出本地音乐：《${song.title}》');
    _notify();
  }

  // ---------------------------------------------------------------------------
  // 本机自建歌单
  // ---------------------------------------------------------------------------

  void _loadLocalPlaylists() {
    final raw = _prefs?.getString('mvp_local_playlists_v1');
    if (raw != null && raw.isNotEmpty) {
      try {
        final decoded = jsonDecode(raw);
        if (decoded is List) {
          localPlaylists
            ..clear()
            ..addAll(decoded.whereType<Map>().map((e) {
              try {
                return LocalPlaylist.fromJson(e.map((k, v) => MapEntry('$k', v)));
              } catch (_) {
                return LocalPlaylist(id: '', name: '');
              }
            }).where((pl) => pl.id.isNotEmpty));
        }
      } catch (_) {
        localPlaylists.clear();
      }
    }
  }

  Future<void> _saveLocalPlaylists() async {
    try {
      await _prefs?.setString(
        'mvp_local_playlists_v1',
        jsonEncode(localPlaylists.map((e) => e.toJson()).toList()),
      );
    } catch (_) {}
  }

  LocalPlaylist? localPlaylistById(String id) {
    for (final pl in localPlaylists) {
      if (pl.id == id) return pl;
    }
    return null;
  }

  Future<LocalPlaylist?> createLocalPlaylist(String rawName, {List<Song> songs = const []}) async {
    final name = rawName.trim();
    if (name.isEmpty) {
      showToast('请输入歌单名称');
      return null;
    }
    final pl = LocalPlaylist(
      id: 'lp_${DateTime.now().microsecondsSinceEpoch}',
      name: name,
      songs: List<Song>.of(songs),
    );
    localPlaylists.insert(0, pl);
    await _saveLocalPlaylists();
    _notify();
    showToast('已新建歌单「$name」');
    return pl;
  }

  Future<void> renameLocalPlaylist(String id, String rawName) async {
    final pl = localPlaylistById(id);
    final name = rawName.trim();
    if (pl == null || name.isEmpty) return;
    pl.name = name;
    await _saveLocalPlaylists();
    _notify();
    showToast('歌单已重命名为「$name」');
  }

  Future<void> deleteLocalPlaylist(String id) async {
    final idx = localPlaylists.indexWhere((pl) => pl.id == id);
    if (idx < 0) return;
    final name = localPlaylists[idx].name;
    localPlaylists.removeAt(idx);
    await _saveLocalPlaylists();
    _notify();
    showToast('已删除歌单「$name」');
  }

  Future<bool> addSongToLocalPlaylist(String id, Song song) async {
    final pl = localPlaylistById(id);
    if (pl == null) return false;
    if (pl.songs.any((s) => s.key == song.key)) {
      showToast('《${song.title}》已在歌单「${pl.name}」中');
      return false;
    }
    pl.songs.add(song);
    await _saveLocalPlaylists();
    _notify();
    showToast('已添加到歌单「${pl.name}」：《${song.title}》');
    return true;
  }

  Future<void> removeSongFromLocalPlaylist(String id, String songKey) async {
    final pl = localPlaylistById(id);
    if (pl == null) return;
    pl.songs.removeWhere((s) => s.key == songKey);
    await _saveLocalPlaylists();
    _notify();
  }

  // ---------------------------------------------------------------------------
  // 本地资料库分组（专辑 / 歌手）
  // ---------------------------------------------------------------------------

  List<Song> get librarySongs {
    final seen = <String>{};
    final out = <Song>[];
    for (final list in [favorites, recent, localSongs]) {
      for (final s in list) {
        if (seen.add(s.key)) out.add(s);
      }
    }
    return out;
  }

  Map<String, List<Song>> get libraryAlbums {
    final map = <String, List<Song>>{};
    for (final s in librarySongs) {
      final album = s.album.trim();
      if (album.isEmpty) continue;
      map.putIfAbsent(album, () => []).add(s);
    }
    final keys = map.keys.toList()..sort();
    return {for (final k in keys) k: map[k]!};
  }

  Map<String, List<Song>> get libraryArtists {
    final map = <String, List<Song>>{};
    for (final s in librarySongs) {
      final names = s.artist
          .split(RegExp(r'[/、,&]'))
          .map((e) => e.trim())
          .where((e) => e.isNotEmpty)
          .toSet();
      if (names.isEmpty) {
        map.putIfAbsent('未知歌手', () => []).add(s);
      } else {
        for (final n in names) {
          map.putIfAbsent(n, () => []).add(s);
        }
      }
    }
    final keys = map.keys.toList()..sort();
    return {for (final k in keys) k: map[k]!};
  }

  // ---------------------------------------------------------------------------
  // 我的歌单（四平台登录账号）
  // ---------------------------------------------------------------------------

  Future<void> refreshMyPlaylists({bool silent = false}) async {
    if (myPlaylistsLoading) return;
    myPlaylistsLoading = true;
    playlistsError = '';
    _notify();
    final out = <Playlist>[];
    final errors = <String>[];
    final sources = kSearchSources.where(isSourceEnabled).toList();
    for (final src in sources) {
      if (!isLoggedIn(src)) continue;
      try {
        out.addAll(await PlatformRegistry.of(src).fetchMyPlaylists());
      } catch (e) {
        errors.add('${src.shortLabel}：${_friendlyError(e)}');
      }
    }
    out.sort((a, b) {
      final ia = kSearchSources.indexOf(a.source);
      final ib = kSearchSources.indexOf(b.source);
      return ia.compareTo(ib);
    });
    myPlaylists
      ..clear()
      ..addAll(out);
    myPlaylistsLoading = false;
    playlistsError = errors.join('；');
    if (!_disposed) _notify();
    if (errors.isNotEmpty && !silent) {
      showToast('部分歌单获取失败：$playlistsError');
    }
  }

  Future<List<Song>> fetchPlaylistTracks(Playlist playlist, {bool force = false}) async {
    if (!isSourceEnabled(playlist.source)) {
      throw PlaybackUnavailable('${playlist.source.label} 音源插件已停用，请到插件中心启用后重试');
    }
    final key = playlist.key;
    final at = _playlistTracksAt[key];
    if (!force && at != null && _playlistTracks.containsKey(key)) {
      if (DateTime.now().difference(at) < const Duration(minutes: 10)) {
        return _playlistTracks[key]!;
      }
    }
    final songs = await PlatformRegistry.of(playlist.source).fetchPlaylistTracks(playlist);
    _playlistTracks[key] = songs;
    _playlistTracksAt[key] = DateTime.now();
    if (_audioEnabled && songs.isNotEmpty) warmLyrics(songs, max: 12);
    return songs;
  }

  Future<void> clearLyricCache() async {
    _lyricStore.clear();
    _lyricEmptyUntil.clear();
    _lyricInflight.clear();
    try {
      await _prefs?.remove('mvp_lyric_cache_v1');
    } catch (_) {}
    await _lyricStore.flush();
    if (!_disposed) _notify();
    showToast('已清理全部歌词缓存');
  }

  /// 清除全部缓存（歌词缓存 + 封面网络缓存由系统管理）。
  Future<void> clearAllCaches() async {
    await clearLyricCache();
    try {
      await _prefs?.remove('mvp_lyric_cache_v1');
    } catch (_) {}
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
      if (newPlaying) {
        _shouldBePlaying = true;
        _stallTicks = 0;
        _lastWatchdogPos = position;
      }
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
    _scheduleSavePlayback();
  }

  /// 歌词偏移：正数（用户延后歌词）时用更早的播放位置匹配当前行。
  Duration _lyricLookupPos(Duration pos) {
    final ms = pos.inMilliseconds - lyricOffsetMs.round();
    return Duration(milliseconds: ms < 0 ? 0 : ms);
  }

  int _indexFor(Duration pos) {
    if (lyrics.isEmpty) return -1;
    final p = _lyricLookupPos(pos);
    if (p < lyrics.first.time) return 0;
    var lo = 0;
    var hi = lyrics.length - 1;
    while (lo < hi) {
      final mid = (lo + hi + 1) >> 1;
      if (lyrics[mid].time <= p) {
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
    _shouldBePlaying = true;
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

  bool _takeCachedTarget(Song song, void Function(PlaybackTarget) onHit) {
    final cached = _targetCache.remove(song.key);
    if (cached != null && cached.expiresAt.isAfter(DateTime.now())) {
      onHit(cached.target);
      return true;
    }
    return false;
  }

  Future<void> _applyAudioTarget(AudioPlayer p, PlaybackTarget target) async {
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
    try {
      await p.setVolume(volume);
    } catch (_) {}
  }

  Future<void> _startSong(
    Song song, {
    bool skipOnFailure = false,
    bool allowFallback = true,
    Duration? startAt,
    bool autoPlay = true,
    bool recordRecent = true,
    bool persist = true,
    bool restoring = false,
  }) async {
    final token = ++_playToken;
    _completionHandled = false;
    if (!skipOnFailure) _failStreak = 0;

    if (!isSourceEnabled(song.source)) {
      current = song;
      positionNotifier.value = startAt ?? Duration.zero;
      _failWithMessage(
        token,
        '${song.source.label} 音源插件已停用，请到插件中心启用后重试',
        skipOnFailure: skipOnFailure,
      );
      return;
    }

    current = song;
    if (queueIndex < 0 ||
        queueIndex >= queue.length ||
        queue[queueIndex].key != song.key) {
      final i = queue.indexWhere((s) => s.key == song.key);
      if (i >= 0) queueIndex = i;
    }
    final cachedLyrics = _lyricStore.get(song.key);
    if (cachedLyrics != null && cachedLyrics.isNotEmpty) {
      lyrics = cachedLyrics;
      lyricsLoading = false;
      lyricsFailed = false;
    } else {
      lyrics = const [];
      lyricsLoading = true;
      lyricsFailed = false;
    }
    var startPos = startAt ?? Duration.zero;
    if (startPos < Duration.zero) startPos = Duration.zero;
    if (song.duration > Duration.zero && startPos > song.duration) {
      startPos = song.duration;
    }
    positionNotifier.value = startPos;
    currentLyricIndex = lyrics.isEmpty ? -1 : _indexFor(startPos);
    loading = true;
    buffering = false;
    loadError = null;
    duration = song.duration;
    _syncMediaItem(song);
    _notify();
    _onQueueChanged(songChanged: true);

    if (lyrics.isEmpty) unawaited(_loadLyricsAsync(token, song));
    unawaited(_loadAccentAsync(token, song.coverUrl));

    if (!_audioEnabled) {
      loading = false;
      playing = autoPlay;
      _shouldBePlaying = autoPlay;
      _failStreak = 0;
      if (duration == Duration.zero) duration = const Duration(seconds: 32);
      if (autoPlay) playedCount++;
      if (recordRecent) _pushRecent(song);
      if (persist) _scheduleSavePlayback();
      _notify();
      return;
    }

    try {
      final p = player;
      if (p == null) {
        throw const PlaybackUnavailable('当前设备音频引擎不可用');
      }
      PlaybackTarget? cachedTarget;
      final fromCache = _takeCachedTarget(song, (t) => cachedTarget = t);
      final target = cachedTarget ??
          await PlatformRegistry.of(song.source).resolvePlayback(song);
      if (token != _playToken) return;
      try {
        await _applyAudioTarget(p, target);
      } catch (_) {
        // 预解析缓存链接可能已过期，现场重新解析一次再试。
        if (!fromCache) rethrow;
        final fresh = await PlatformRegistry.of(song.source).resolvePlayback(song);
        if (token != _playToken) return;
        await _applyAudioTarget(p, fresh);
      }
      if (token != _playToken) return;
      if (startPos > Duration.zero) {
        try {
          await p.seek(startPos);
        } catch (_) {}
      }
      loading = false;
      _failStreak = 0;
      _stallTicks = 0;
      _lastWatchdogPos = startPos;
      if (autoPlay) {
        _shouldBePlaying = true;
        playedCount++;
        unawaited(p.play().catchError((Object e) {
          if (token == _playToken) {
            _failWithMessage(token, '播放失败：${_friendlyError(e)}',
                skipOnFailure: skipOnFailure);
          }
        }));
      } else {
        _shouldBePlaying = false;
        playing = false;
      }
      if (recordRecent) _pushRecent(song);
      if (persist) _scheduleSavePlayback();
      _notify();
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

  /// 预解析队列下一首音源链接，切歌时可立即命中（TTL 4 分钟）。
  Future<void> _prefetchNextTarget() async {
    if (!_audioEnabled || _prefetchingTarget) return;
    final song = current;
    if (song == null || queue.length <= 1) return;
    if (playMode == PlayMode.repeatOne || playMode == PlayMode.shuffle) return;
    if (queueIndex < 0 || queueIndex >= queue.length) return;
    Song? nextSong;
    var idx = queueIndex + 1;
    if (idx >= queue.length) {
      if (playMode == PlayMode.listLoop || playMode == PlayMode.infinite) {
        idx = 0;
      } else {
        return;
      }
    }
    nextSong = queue[idx];
    if (nextSong.key == song.key) return;
    if (nextSong.source == MusicSource.local ||
        nextSong.source == MusicSource.demo ||
        !isSourceEnabled(nextSong.source)) {
      return;
    }
    final cached = _targetCache[nextSong.key];
    if (cached != null && cached.expiresAt.isAfter(DateTime.now())) return;
    _prefetchingTarget = true;
    final key = nextSong.key;
    try {
      final target = await PlatformRegistry.of(nextSong.source).resolvePlayback(nextSong);
      if (!_disposed && current?.key != key) {
        _targetCache[key] = _CachedTarget(
          target,
          DateTime.now().add(const Duration(minutes: 4)),
        );
        if (_targetCache.length > 8) {
          _targetCache.remove(_targetCache.keys.first);
        }
      }
    } catch (_) {
      // 预解析失败不影响当前播放，真正切歌时会重新解析或触发换源。
    } finally {
      _prefetchingTarget = false;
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
        song.source != MusicSource.demo &&
        isSourceEnabled(MusicSource.netease)) {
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
        AppLog.info('${song.source.shortLabel} 暂不可播，换源到网易云：${alt.title} - ${alt.artist}');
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
    _shouldBePlaying = false;
    loadError = message;
    AppLog.warn('播放失败：$message');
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

  /// 歌词统一获取入口：命中持久化缓存同步返回（零等待），未命中 Share in-flight 请求。
  Future<List<LyricLine>> _loadLyricsFromNetwork(Song song) async {
    final key = song.key;
    final cached = _lyricStore.get(key);
    if (cached != null) return cached;
    final inflight = _lyricInflight[key];
    if (inflight != null) return inflight;
    final emptyUntil = _lyricEmptyUntil[key];
    if (emptyUntil != null && emptyUntil.isAfter(DateTime.now())) return const [];
    final future = () async {
      List<LyricLine> lines = const [];
      if (song.source == MusicSource.demo) {
        lines = demoLyrics();
      } else {
        lines = await PlatformRegistry.of(song.source).fetchLyrics(song);
      }
      if (lines.isNotEmpty) {
        _lyricStore.put(key, lines);
        _lyricEmptyUntil.remove(key);
      } else {
        _lyricEmptyUntil[key] = DateTime.now().add(const Duration(minutes: 5));
      }
      return lines;
    }();
    _lyricInflight[key] = future;
    try {
      return await future;
    } finally {
      if (identical(_lyricInflight[key], future)) _lyricInflight.remove(key);
    }
  }

  Future<void> _loadLyricsAsync(int token, Song song) async {
    final key = song.key;
    lyricsFailed = false;
    List<LyricLine>? lines;
    var failed = false;
    final cached = _lyricStore.get(key);
    if (cached != null) {
      lines = cached;
    } else {
      try {
        lines = await _loadLyricsFromNetwork(song);
      } catch (_) {
        failed = true;
        lines = const [];
      }
    }
    if (token != _playToken) return;
    if (lines.isNotEmpty) {
      lyrics = lines;
      lyricsFailed = false;
    } else {
      lyrics = const [];
      lyricsFailed = failed;
    }
    lyricsLoading = false;
    currentLyricIndex = _indexFor(position);
    _notify();
  }

  /// 歌词加载失败后重试（清除空结果冷却并重新请求）。
  Future<void> retryLyrics() async {
    final song = current;
    if (song == null) return;
    final key = song.key;
    _lyricEmptyUntil.remove(key);
    _lyricInflight.remove(key);
    lyricsFailed = false;
    lyricsLoading = true;
    _notify();
    final token = _playToken;
    await _loadLyricsAsync(token, song);
  }

  /// 普通优先级预热（歌单 / 搜索结果 / 每日推荐 / 收藏），单并发后台排队。
  void warmLyrics(List<Song> songs, {int max = 24}) {
    if (!_audioEnabled || _disposed) return;
    var added = 0;
    for (final s in songs) {
      if (added >= max) break;
      if (s.source == MusicSource.local || s.source == MusicSource.demo) continue;
      if (!isSourceEnabled(s.source)) continue;
      final key = s.key;
      if (_lyricStore.contains(key) || _warmQueued.contains(key)) continue;
      _warmQueued.add(key);
      _warmQueue.add(s);
      added++;
    }
    if (added > 0) unawaited(_pumpWarm());
  }

  /// 当前歌曲切换时重建紧急预热队列：当前 + 后 6 首 + 前 2 首 + 队列其余（上限 96）。
  void _scheduleLyricWarm() {
    if (!_audioEnabled || _disposed) return;
    _warmQueue.clear();
    _warmQueued.clear();
    final n = queue.length;
    if (n == 0 || queueIndex < 0 || queueIndex >= n) return;
    final seen = <String>{};
    void addAt(int idx) {
      if (idx < 0 || idx >= n || _warmQueue.length >= _warmMax) return;
      final s = queue[idx];
      if (s.source == MusicSource.local || s.source == MusicSource.demo) return;
      if (!isSourceEnabled(s.source)) return;
      final key = s.key;
      if (_lyricStore.contains(key) || !seen.add(key)) return;
      _warmQueued.add(key);
      _warmQueue.add(s);
    }

    final wraps = playMode == PlayMode.listLoop ||
        playMode == PlayMode.infinite ||
        playMode == PlayMode.repeatOne;
    addAt(queueIndex);
    for (var k = 1; k <= _warmAhead && _warmQueue.length < _warmMax; k++) {
      var idx = queueIndex + k;
      if (idx >= n) {
        if (!wraps) break;
        idx %= n;
      }
      addAt(idx);
    }
    for (var k = 1; k <= _warmBehind && _warmQueue.length < _warmMax; k++) {
      var idx = queueIndex - k;
      if (idx < 0) {
        if (!wraps) break;
        idx = n + idx;
      }
      addAt(idx);
    }
    for (var i = 0; i < n && _warmQueue.length < _warmMax; i++) {
      addAt(i);
    }
    if (_warmQueue.isNotEmpty) unawaited(_pumpWarm());
  }

  Future<void> _pumpWarm() async {
    if (_warming || !_audioEnabled || _disposed) return;
    _warming = true;
    try {
      while (!_disposed && _warmQueue.isNotEmpty) {
        final song = _warmQueue.removeAt(0);
        _warmQueued.remove(song.key);
        if (_lyricStore.contains(song.key)) continue;
        try {
          await _loadLyricsFromNetwork(song);
        } catch (_) {
          // 单首预热失败不影响队列中其它歌曲。
        }
        await Future<void>.delayed(const Duration(milliseconds: 60));
      }
    } finally {
      _warming = false;
    }
  }

  Future<void> _loadAccentAsync(int token, String? coverUrl) async {
    final base = _baseAccent();
    accentColor = base;
    accentNotifier.value = base;
    _notify();
    if (!autoTheme) return;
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
      await retryPlayback();
      return;
    }
    if (!_audioEnabled) {
      playing = !playing;
      _shouldBePlaying = playing;
      _notify();
      return;
    }
    final p = player;
    if (p == null) {
      showToast('当前设备音频引擎不可用，请查看更新日志或重启应用');
      return;
    }
    try {
      if (p.playing) {
        _shouldBePlaying = false;
        await p.pause();
        unawaited(_persistPlaybackNow());
      } else {
        if (p.processingState == ProcessingState.completed) {
          await p.seek(Duration.zero);
        }
        if (p.processingState == ProcessingState.idle) {
          // 引擎被系统回收或中断后音源已卸载：按当前位置重新载入。
          await _startSong(
            song,
            startAt: position,
            autoPlay: true,
            recordRecent: false,
          );
          return;
        }
        _shouldBePlaying = true;
        _stallTicks = 0;
        _lastWatchdogPos = position;
        // just_audio 的 play() 要等整首歌播完才完成，不能 await，否则会阻塞控制调用。
        unawaited(p.play().catchError((Object e) {
          if (current?.key == song.key) {
            unawaited(_ensurePlaying(reason: '播放启动失败', allowRestart: true));
          }
        }));
      }
    } catch (e) {
      showToast('播放控制失败：${_friendlyError(e)}');
      unawaited(_ensurePlaying(reason: '播放控制异常'));
    }
    _notify();
  }

  /// 播放失败后的手动/自动重试（清除缓存链接并按当前位置重新加载）。
  Future<void> retryPlayback() async {
    final song = current;
    if (song == null) return;
    _targetCache.remove(song.key);
    _lyricEmptyUntil.remove(song.key);
    final resumePos = position;
    await _startSong(
      song,
      startAt: resumePos,
      autoPlay: true,
      recordRecent: false,
    );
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
    _scheduleSavePlayback();
    _maybeUpdateDesktopLyric();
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
      case PlayMode.listLoop:
        if (queueIndex + 1 < queue.length) {
          newIndex = queueIndex + 1;
        } else {
          newIndex = 0;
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
    _shouldBePlaying = false;
    _notify();
    unawaited(_persistPlaybackNow());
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
    _onQueueChanged();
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
    _onQueueChanged();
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
    _onQueueChanged();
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
    _onQueueChanged();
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
    _onQueueChanged();
    _notify();
  }

  /// 批量加入播放队列（歌单详情页「加入队列」），自动跳过当前/队列内已有歌曲。
  Future<int> addAllToQueue(List<Song> songs) async {
    if (songs.isEmpty) return 0;
    if (current == null && queue.isEmpty) {
      queue = List<Song>.of(songs);
      queueIndex = 0;
      await _startSong(queue[0]);
      showToast('已开始播放 ${songs.length} 首歌曲');
      return songs.length;
    }
    final keys = queue.map((s) => s.key).toSet();
    var added = 0;
    final next = [...queue];
    for (final s in songs) {
      if (keys.add(s.key)) {
        next.add(s);
        added++;
      }
    }
    if (added == 0) {
      showToast('这些歌曲已在播放队列中');
      return 0;
    }
    queue = next;
    if (queueIndex < 0) queueIndex = 0;
    _onQueueChanged();
    _notify();
    showToast('已加入 $added 首歌曲到播放队列');
    return added;
  }

  /// 批量收藏（歌单详情页「收藏全部」）。
  int favoriteAll(List<Song> songs) {
    var added = 0;
    for (final s in songs) {
      if (!favorites.any((e) => e.key == s.key)) {
        favorites.insert(0, s);
        added++;
      }
    }
    if (added > 0) {
      _saveFavorites();
      _notify();
      showToast('已收藏 $added 首歌曲');
    } else if (songs.isNotEmpty) {
      showToast('这些歌曲已经全部收藏');
    }
    return added;
  }

  /// 切换无限播放模式（Ctrl/Cmd+I 快捷键）。
  void toggleInfiniteMode() {
    playMode = playMode == PlayMode.infinite ? PlayMode.listLoop : PlayMode.infinite;
    _prefs?.setString('mvp_play_mode_v1', playMode.name);
    _onQueueChanged();
    _notify();
    showToast(playMode == PlayMode.infinite ? '已开启无限播放模式' : '已关闭无限播放，切换为列表循环');
  }

  void clearQueue() {
    if (current != null) {
      queue = [current!];
      queueIndex = 0;
    } else {
      queue = [];
      queueIndex = -1;
    }
    _onQueueChanged();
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
        warmLyrics(list, max: 12);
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
    final next = v.clamp(0.0, 1.0).toDouble();
    volume = next;
    if (next > 0.001) {
      muted = false;
      _volumeBeforeMute = next;
    } else {
      muted = true;
    }
    await _applyPlayerVolume();
    try {
      await _prefs?.setDouble('mvp_volume_v1', next);
      await _prefs?.setBool('mvp_muted_v1', muted);
      await _prefs?.setDouble('mvp_volume_before_mute_v1', _volumeBeforeMute);
    } catch (_) {}
    _notify();
  }

  Future<void> _applyPlayerVolume() async {
    try {
      await _player?.setVolume(volume);
    } catch (_) {}
  }

  /// 静音 / 取消静音，取消时恢复静音前音量。
  String toggleMute() {
    if (volume > 0.001) {
      _volumeBeforeMute = volume;
      volume = 0;
      muted = true;
    } else {
      volume = _volumeBeforeMute.clamp(0.05, 1.0).toDouble();
      muted = false;
    }
    unawaited(_applyPlayerVolume());
    try {
      _prefs?.setDouble('mvp_volume_v1', volume);
      _prefs?.setBool('mvp_muted_v1', muted);
      _prefs?.setDouble('mvp_volume_before_mute_v1', _volumeBeforeMute);
    } catch (_) {}
    _notify();
    final msg = muted ? '已静音' : '已恢复音量 ${(volume * 100).round()}%';
    showToast(msg);
    return msg;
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

    final sources = (only != null ? [only] : kSearchSources)
        .where(isSourceEnabled)
        .toList();
    if (sources.isEmpty) {
      searching = false;
      _notify();
      showToast('当前已停用全部平台音源插件，请到插件中心启用');
      return;
    }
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
      if (results.isNotEmpty) warmLyrics(results, max: 10);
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

  Future<void> setResumeLast(bool value) async {
    resumeLast = value;
    await _savePrefsV2();
    _notify();
  }

  Future<void> setAutoTheme(bool value) async {
    autoTheme = value;
    await _savePrefsV2();
    final song = current;
    if (song != null) {
      unawaited(_loadAccentAsync(_playToken, autoTheme ? song.coverUrl : null));
    } else {
      accentColor = _baseAccent();
      accentNotifier.value = accentColor;
      _notify();
    }
  }

  Future<void> setLyricColor(Color color) async {
    lyricColor = color;
    lyricColorHex = normalizeHexColor(color);
    await _savePrefsV2();
    _maybeUpdateDesktopLyric(force: true);
    _notify();
  }

  /// 返回是否解析并应用成功。
  Future<bool> setLyricColorHex(String raw) async {
    final parsed = parseHexColor(raw);
    if (parsed == null) {
      showToast('颜色格式无效，请输入 #RRGGBB 或 #AARRGGBB');
      return false;
    }
    await setLyricColor(parsed);
    showToast('已应用歌词颜色 ${normalizeHexColor(parsed)}');
    return true;
  }

  Future<void> setLyricFontScale(double value) async {
    lyricFontScale = value.clamp(0.8, 1.5).toDouble();
    await _savePrefsV2();
    _notify();
  }

  Future<void> setLyricOffsetMs(double ms) async {
    lyricOffsetMs = ms.clamp(-5000, 5000).toDouble();
    if (lyrics.isNotEmpty) {
      currentLyricIndex = _indexFor(position);
    }
    await _savePrefsV2();
    _notify();
  }

  Future<void> setDesktopLyric(bool value) async {
    desktopLyric = value;
    await _savePrefsV2();
    _maybeUpdateDesktopLyric(force: true);
    _notify();
    showToast(value ? '已开启桌面歌词' : '已关闭桌面歌词');
  }

  Future<void> setDesktopLyricFont(double px) async {
    desktopLyricFont = px.clamp(20, 48).toDouble();
    await _savePrefsV2();
    _maybeUpdateDesktopLyric(force: true);
    _notify();
  }

  Future<void> setGlobalMediaKeys(bool value) async {
    globalMediaKeys = value;
    await _savePrefsV2();
    if (PlatformServices.instance.isSupported) {
      unawaited(PlatformServices.instance.setMediaKeysEnabled(value));
    }
    _notify();
    showToast(value ? '已启用媒体键支持' : '已关闭媒体键接管');
  }

  Future<void> setFpsCap(int cap) async {
    fpsCap = (cap == 30 || cap == 60) ? cap : 0;
    await _savePrefsV2();
    _notify();
  }

  Future<void> setBootStyle(String style) async {
    bootStyle = _kBootStyles.contains(style) ? style : '3d';
    await _savePrefsV2();
    _notify();
  }

  String get qualityLabel {
    switch (quality) {
      case 'standard':
        return '标准 128k';
      case 'higher':
        return '较高 192k';
      case 'lossless':
        return '无损 FLAC';
      default:
        return '自动';
    }
  }

  Future<void> setQuality(String value) async {
    quality = _kQualities.contains(value) ? value : 'auto';
    PlatformSession.quality = quality;
    _targetCache.clear();
    await _savePrefsV2();
    _notify();
    showToast('音质偏好：$qualityLabel');
  }

  Future<void> setFontScale(double value) async {
    fontScale = value.clamp(0.85, 1.35).toDouble();
    await _savePrefsV2();
    _notify();
  }

  Future<void> setBackgroundImagePath(String path) async {
    backgroundImagePath = path;
    await _savePrefsV2();
    _notify();
  }

  Future<bool> pickBackgroundImage() async {
    try {
      final res = await FilePicker.platform.pickFiles(
        type: FileType.image,
        allowMultiple: false,
        withData: false,
      );
      final src = res?.files.first.path;
      if (src == null || src.isEmpty) return false;
      if (dataDir.isEmpty) {
        showToast('当前平台无法定位应用数据目录');
        return false;
      }
      final ext = p.extension(src).toLowerCase();
      final safeExt =
          const ['.jpg', '.jpeg', '.png', '.webp', '.bmp'].contains(ext) ? ext : '.jpg';
      final dir = Directory(p.join(dataDir, 'background'));
      if (!await dir.exists()) await dir.create(recursive: true);
      final dest = p.join(dir.path, 'background$safeExt');
      final destFile = File(dest);
      if (await destFile.exists()) await destFile.delete();
      await File(src).copy(dest);
      backgroundImagePath = dest;
      await _savePrefsV2();
      _notify();
      showToast('已设置播放器背景图');
      return true;
    } catch (e) {
      showToast('设置背景图失败：${_friendlyError(e)}');
      return false;
    }
  }

  Future<void> clearBackgroundImage() async {
    final old = backgroundImagePath;
    backgroundImagePath = '';
    await _savePrefsV2();
    if (old.isNotEmpty && dataDir.isNotEmpty) {
      try {
        final file = File(old);
        if (p.isWithin(p.join(dataDir, 'background'), old) && await file.exists()) {
          await file.delete();
        }
      } catch (_) {}
    }
    _notify();
    showToast('已清除背景图');
  }

  Future<void> resetPreferences() async {
    resumeLast = true;
    autoTheme = true;
    desktopLyric = false;
    desktopLyricFont = 30;
    globalMediaKeys = true;
    fpsCap = 0;
    bootStyle = '3d';
    sleepAction = 0;
    quality = 'auto';
    PlatformSession.quality = quality;
    fontScale = 1.0;
    lyricColor = Colors.white;
    lyricColorHex = '#FFFFFFFF';
    lyricFontScale = 1.0;
    lyricOffsetMs = 0;
    backgroundImagePath = '';
    visualMode = VisualMode.stage;
    showTranslation = true;
    playMode = PlayMode.listLoop;
    volume = 0.85;
    muted = false;
    _volumeBeforeMute = 0.85;
    eqEnabled = false;
    eqPreset = 'flat';
    eqBands = List<double>.filled(10, 0.0);
    _sleepTimer?.cancel();
    _sleepTimer = null;
    sleepFireAt = null;
    sleepMinutes = 0;
    _targetCache.clear();
    for (var i = 0; i < plugins.length; i++) {
      if (plugins[i].builtin) plugins[i] = plugins[i].copyWith(enabled: true);
    }
    try {
      await _prefs?.setString('mvp_play_mode_v1', playMode.name);
      await _prefs?.setString('mvp_visual_mode_v1', visualMode.name);
      await _prefs?.setBool('mvp_show_translation_v1', true);
      await _prefs?.setDouble('mvp_volume_v1', volume);
      await _prefs?.setBool('mvp_muted_v1', false);
      await _prefs?.setDouble('mvp_volume_before_mute_v1', _volumeBeforeMute);
    } catch (_) {}
    await _savePrefsV2();
    await _savePlugins();
    await _saveEq();
    await _applyPlayerVolume();
    await _applyEqToNative();
    _maybeUpdateDesktopLyric(force: true);
    accentColor = _baseAccent();
    accentNotifier.value = accentColor;
    _notify();
    showToast('已恢复默认设置（收藏、本地音乐、歌单与账号保留）');
  }

  Future<void> completeOnboarding() async {
    onboardingDone = true;
    await _savePrefsV2();
    _notify();
  }

  Future<void> replayOnboarding() async {
    onboardingDone = false;
    await _savePrefsV2();
    _notify();
  }

  bool get updateNoticeVisible =>
      updateCheck?.hasUpdate == true && !updateNoticeDismissed && !checkingUpdate;

  Future<UpdateCheckResult> checkForUpdate({bool manual = true}) async {
    if (checkingUpdate) {
      return updateCheck ??
          const UpdateCheckResult(
            hasUpdate: false,
            currentVersion: kAppVersion,
            message: '正在检查更新…',
          );
    }
    checkingUpdate = true;
    _notify();
    UpdateCheckResult result;
    try {
      final releases = await fetchGithubReleases();
      result = evaluateUpdate(releases, kAppVersion);
    } catch (e) {
      result = UpdateCheckResult(
        hasUpdate: false,
        currentVersion: kAppVersion,
        message: '检查更新失败：${_friendlyError(e)}',
      );
    }
    checkingUpdate = false;
    updateCheck = result;
    updateNoticeDismissed = !result.hasUpdate;
    AppLog.info('检查更新：${result.message}');
    if (!_disposed) _notify();
    if (manual) showToast(result.message);
    return result;
  }

  bool _autoUpdateChecked = false;

  Future<void> autoCheckForUpdate() async {
    if (_autoUpdateChecked) return;
    _autoUpdateChecked = true;
    try {
      final releases = await fetchGithubReleases();
      final result = evaluateUpdate(releases, kAppVersion);
      if (!_disposed && result.hasUpdate) {
        updateCheck = result;
        updateNoticeDismissed = false;
        _notify();
      }
    } catch (_) {
      // 启动自动检查失败静默忽略，手动检查时会提示。
    }
  }

  void dismissUpdateNotice() {
    updateNoticeDismissed = true;
    _notify();
  }

  Future<bool> openUrl(String url) => PlatformServices.instance.openUrl(url);

  Future<bool> openReleasePage() {
    final url = updateCheck?.latest?.htmlUrl;
    final target = (url != null && url.isNotEmpty)
        ? url
        : 'https://github.com/$kGithubRepo/releases';
    return openUrl(target);
  }

  Future<bool> openDataDir() async {
    if (dataDir.isEmpty) {
      showToast('当前平台无法定位应用数据目录');
      return false;
    }
    try {
      final dir = Directory(dataDir);
      if (!await dir.exists()) await dir.create(recursive: true);
      final ok = await PlatformServices.instance.openPath(dataDir);
      if (!ok) showToast('数据目录：$dataDir');
      return ok;
    } catch (e) {
      showToast('打开数据目录失败：${_friendlyError(e)}');
      return false;
    }
  }

  /// 供统计页/设置页手动刷新内存占用与系统信息。
  Future<void> refreshSystemInfo() => _refreshSystemInfo();

  Future<void> _refreshSystemInfo() async {
    try {
      final info = await PlatformServices.instance.systemInfo();
      if (_disposed) return;
      if (info.osVersion.isNotEmpty || info.model.isNotEmpty || info.memoryMb > 0) {
        systemInfo = info;
        if (info.memoryMb > 0) memoryMb = info.memoryMb;
      }
      if (memoryMb <= 0) {
        final mb = await PlatformServices.instance.memoryMb();
        if (mb > 0) memoryMb = mb;
      }
      if (!_disposed) _notify();
    } catch (_) {}
  }

  Future<void> refreshAudioDevices({bool silent = false}) async {
    final list = await PlatformServices.instance.audioDevices();
    if (_disposed) return;
    audioDevices = list;
    String cur = '';
    for (final d in list) {
      if (d.isDefault) {
        cur = d.id;
        break;
      }
    }
    if (cur.isNotEmpty) audioDeviceId = cur;
    _notify();
    if (!silent && list.isEmpty) showToast('未发现可用的音频输出设备');
  }

  String get currentAudioDeviceName {
    for (final d in audioDevices) {
      if (d.id == audioDeviceId && d.name.isNotEmpty) return d.name;
    }
    for (final d in audioDevices) {
      if (d.isDefault && d.name.isNotEmpty) return d.name;
    }
    return '';
  }

  Future<bool> selectAudioDevice(String id) async {
    final ok = await PlatformServices.instance.setAudioDevice(id);
    if (!ok) {
      showToast('切换音频输出设备失败');
      return false;
    }
    audioDeviceId = id;
    await refreshAudioDevices(silent: true);
    var name = id;
    for (final d in audioDevices) {
      if (d.id == id && d.name.isNotEmpty) {
        name = d.name;
        break;
      }
    }
    showToast('已切换音频输出设备：$name');
    unawaited(_recoverAfterInterruption('手动切换输出设备'));
    return true;
  }

  Future<void> quitApp() async {
    _shouldBePlaying = false;
    await _persistPlaybackNow();
    await _lyricStore.flush();
    await PlatformServices.instance.quitApp();
  }

  /// 测试/退出前强制落盘所有运行态（播放断点、设置、歌词缓存）。
  Future<void> flushPersistence() async {
    await _persistPlaybackNow();
    await _savePrefsV2();
    await _lyricStore.flush();
  }

  /// 对外暴露的统一错误文案（供页面展示网络/平台异常）。
  String describeError(Object e) => _friendlyError(e);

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
    _watchdogTimer?.cancel();
    _statsTimer?.cancel();
    _savePlaybackTimer?.cancel();
    _sleepTimer?.cancel();
    _desktopLyricDebounce?.cancel();
    _platformSub?.cancel();
    try {
      WidgetsBinding.instance.removeObserver(this);
    } catch (_) {}
    unawaited(_lyricStore.flush());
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