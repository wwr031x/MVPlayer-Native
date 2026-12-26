import 'dart:convert';
import 'dart:math' as math;
import 'dart:ui' show Offset, Rect, Size;

import 'package:flutter/foundation.dart';
import 'package:shared_preferences/shared_preferences.dart';

/// Windows v1.0.7 `src/UI/MainForm.Rails.cs` 的跨端移植：播放页两侧滑出栏。
///
/// 左栏「歌单架」、右栏「播放队列」，收起时贴屏幕左右极窄边缘、悬停 0.5s 呼出；
/// 展开后滚轮切换卡片、单击聚焦/打开、双击锁定常显、长按 0.62s 打开全量列表；
/// 鼠标离开时把焦点回位到当前歌单 / 当前歌曲。
enum RailSide { shelf, queue }

// ---- 尺寸 / 立体排布参数（与 Win 端常量一一对应）----
const double kRailWidth = 198;
const double kRailHeight = 372;
const double kRailCardHeight = 66;
const double kRailMargin = 14;
const double kRailStepY = 76;
const double kRailZStep = 44;
const double kRailPerspective = 760;
const double kRailSideScale = 0.88;
const double kRailRotXDeg = 12;
const double kRailFadePer = 0.15;
const double kRailFadeMin = 0.34;
const int kRailMaxDist = 6;
const double kRailHoverPadX = 26;
const double kRailHoverPadY = 12;
const double kRailEdgeMaxWidth = 72;
const double kRailCoverSafetyGap = 4;
const double kRailHoverDwell = 0.5;
const double kRailLongPress = 0.62;
const double kRailVisibleThreshold = 0.02;

/// 架子内列表区相对底板的内缩（Win：x+10 / y+34 / w-20 / h-66）。
const double kRailListInsetX = 10;
const double kRailListInsetTop = 34;
const double kRailListInsetBottom = 66;

/// 一侧滑出栏的几何：舞台尺寸 → 底板矩形。
Rect railBoxRect({required Size stage, required RailSide side}) {
  final maxTop = math.max(0.0, stage.height - kRailHeight);
  // +2 让顶边离开标题栏双击判定区（Win 同款偏移）。
  final top = (2 + (stage.height - kRailHeight) / 2).clamp(0.0, maxTop);
  final left = side == RailSide.shelf
      ? kRailMargin
      : math.max(kRailMargin, stage.width - kRailMargin - kRailWidth);
  return Rect.fromLTWH(left, top, kRailWidth, kRailHeight);
}

/// 收起态边缘热区宽度：3D 舞台下以相邻封面点击区为硬边界，再留 4px 安全间距。
/// [coverEdge] 是「舞台边 → 封面点按区」的可用距离；null 表示该侧没有封面占位。
double railEdgeWidth({double? coverEdge, double edgeMax = kRailEdgeMaxWidth}) {
  if (coverEdge == null) return edgeMax;
  final available = coverEdge - kRailCoverSafetyGap;
  if (available <= 0) return 0;
  return math.min(edgeMax, available);
}

/// 一张卡片的立体排布结果（照 Win `layoutRail`：translateY(d*76) / translateZ(-|d|*44)
/// / rotateX(-d*12deg) / scale(.88)，透视 760px）。
class RailCardSlot {
  final int index;

  /// 卡片中心相对列表区顶部的纵向位置（已含透视缩短）。
  final double centerY;
  final double scaleX;
  final double scaleY;
  final double opacity;

  /// 距焦点的层数，用来决定绘制顺序（越远越先画）。
  final int depth;

  const RailCardSlot({
    required this.index,
    required this.centerY,
    required this.scaleX,
    required this.scaleY,
    required this.opacity,
    required this.depth,
  });
}

double railPerspectiveScale(double distance) {
  final d = distance.abs();
  return kRailPerspective / (kRailPerspective + d * kRailZStep);
}

/// 按焦点位置计算可见卡片，返回值已按「从远到近」排序，选中卡最后绘制。
List<RailCardSlot> railCardSlots({
  required double listHeight,
  required int count,
  required double focus,
  int maxDist = kRailMaxDist,
}) {
  if (count <= 0 || listHeight <= 0) return const [];
  final cy = listHeight / 2;
  final slots = <RailCardSlot>[];
  for (var i = 0; i < count; i++) {
    final d = i - focus;
    final ad = d.abs();
    if (ad > maxDist + 0.001) continue;
    final persp = railPerspectiveScale(ad);
    final s = (ad < 0.001 ? 1.0 : kRailSideScale) * persp;
    final cosX = math.cos(kRailRotXDeg * ad * math.pi / 180.0);
    slots.add(RailCardSlot(
      index: i,
      centerY: cy + d * kRailStepY * persp,
      scaleX: s,
      scaleY: s * cosX,
      opacity: math.max(kRailFadeMin, 1 - ad * kRailFadePer),
      depth: ad.round(),
    ));
  }
  // 从最远一层往中心画，选中项最后画（Win: zIndex = 60-|d|）。
  slots.sort((a, b) {
    final byDepth = b.depth.compareTo(a.depth);
    if (byDepth != 0) return byDepth;
    return a.index.compareTo(b.index);
  });
  return slots;
}

/// 把列表区内的纵向点击位置换算成卡片索引（取立体排布下中心最近的一张）。
int railHitIndex({
  required double listHeight,
  required int count,
  required int sel,
  required double y,
}) {
  if (count <= 0) return -1;
  final clamped = sel.clamp(0, count - 1);
  final cy = listHeight / 2;
  var best = -1;
  var bestDy = double.infinity;
  for (var i = 0; i < count; i++) {
    final d = i - clamped;
    if (d.abs() > kRailMaxDist) continue;
    final at = cy + d * kRailStepY * railPerspectiveScale(d.toDouble());
    final dy = (y - at).abs();
    if (dy < bestDy) {
      bestDy = dy;
      best = i;
    }
  }
  return best;
}

/// 滑出栏的交互状态机：悬停 / 停留计时 / 渐显 / 焦点 / 锁定，全部是纯逻辑，
/// 时间由调用方传入（秒），便于单元测试与逐帧驱动。
class RailDeck extends ChangeNotifier {
  RailDeck({
    this.onActivate,
    this.onOpenFullList,
    this.onToggleLock,
    this.onOpenShelfEntry,
  });

  /// 单击已聚焦卡片：左架打开歌单，右架播放队列项。
  final void Function(RailSide side, int index)? onActivate;

  /// 长按展开全量列表（左架→歌单面板，右架→播放队列面板）。
  final void Function(RailSide side)? onOpenFullList;

  /// 双击锁定 / 解锁。
  final void Function(RailSide side, bool locked)? onToggleLock;

  /// 左架换焦点后打开对应歌单（Widget 层负责导航与锚点记录）。
  final void Function(RailSide side, int index)? onOpenShelfEntry;

  int _shelfCount = 0;
  int _queueCount = 0;

  int shelfSel = 0;
  int queueSel = 0;

  /// 收起时回位目标：当前打开的歌单（-1 = 没有）与当前播放曲在队列中的位置。
  int shelfAnchor = -1;
  int queueAnchor = -1;

  bool lockedShelf = false;
  bool lockedQueue = false;
  bool hoverShelf = false;
  bool hoverQueue = false;
  bool panelOpen = false;

  double tShelf = 0;
  double tQueue = 0;
  double focusShelf = 0;
  double focusQueue = 0;

  double dwellShelf = -1;
  double dwellQueue = -1;

  Size stageSize = Size.zero;

  int get shelfCount => _shelfCount;
  int get queueCount => _queueCount;
  bool get shelfVisible => tShelf >= kRailVisibleThreshold;
  bool get queueVisible => tQueue >= kRailVisibleThreshold;
  double get reveal => math.max(tShelf, tQueue);

  Rect railRect(RailSide side) => railBoxRect(stage: stageSize, side: side);

  /// 列表区尺寸（底板内缩后）。
  static Size listSize(RailSide side) => const Size(
        kRailWidth - kRailListInsetX * 2,
        kRailHeight - kRailListInsetTop - kRailListInsetBottom,
      );

  /// 计数 / 当前曲同步（只在队列长度变化时把焦点对到当前曲，同 Win `RailSyncQueue`）。
  void sync({
    required int shelfCount,
    required int queueCount,
    required int queueIndex,
    bool? lockedShelf,
    bool? lockedQueue,
  }) {
    final queueChanged = queueCount != _queueCount;
    _shelfCount = math.max(0, shelfCount);
    _queueCount = math.max(0, queueCount);
    shelfSel = _shelfCount == 0 ? 0 : shelfSel.clamp(0, _shelfCount - 1);
    queueSel = _queueCount == 0 ? 0 : queueSel.clamp(0, _queueCount - 1);
    if (queueChanged) {
      if (_queueCount == 0) {
        queueSel = 0;
      } else if (queueIndex >= 0) {
        queueSel = math.min(queueIndex, _queueCount - 1);
      }
    }
    queueAnchor = queueIndex >= 0 && queueIndex < _queueCount ? queueIndex : -1;
    if (lockedShelf != null) this.lockedShelf = lockedShelf;
    if (lockedQueue != null) this.lockedQueue = lockedQueue;
  }

  /// 鼠标位置驱动：计算两侧边缘热区 / 保持区 / 停留计时。
  void updatePointer({
    required Offset? position,
    required Size stage,
    required bool openPanel,
    required double now,
    double shelfEdgeWidth = kRailEdgeMaxWidth,
    double queueEdgeWidth = kRailEdgeMaxWidth,
    bool fullHeightEdges = false,
  }) {
    stageSize = stage;
    final wasPanelOpen = panelOpen;
    panelOpen = openPanel;
    final prevShelf = hoverShelf;
    final prevQueue = hoverQueue;

    if (position == null || openPanel) {
      hoverShelf = false;
      hoverQueue = false;
      dwellShelf = -1;
      dwellQueue = -1;
    } else {
      final shelfRect = railBoxRect(stage: stage, side: RailSide.shelf);
      final queueRect = railBoxRect(stage: stage, side: RailSide.queue);

      // 纵向范围：有邻封面时只在架子高度附近响应（±12），否则整条舞台边缘都可呼出。
      final edgeTopShelf = fullHeightEdges ? 0.0 : math.max(0.0, shelfRect.top - kRailHoverPadY);
      final edgeBottomShelf = fullHeightEdges
          ? stage.height
          : math.min(stage.height, shelfRect.bottom + kRailHoverPadY);
      final edgeTopQueue = fullHeightEdges ? 0.0 : math.max(0.0, queueRect.top - kRailHoverPadY);
      final edgeBottomQueue = fullHeightEdges
          ? stage.height
          : math.min(stage.height, queueRect.bottom + kRailHoverPadY);

      final inStage = position.dx >= 0 &&
          position.dy >= 0 &&
          position.dx <= stage.width &&
          position.dy <= stage.height;

      final edgeShelf = inStage &&
          position.dy >= edgeTopShelf &&
          position.dy <= edgeBottomShelf &&
          position.dx <= shelfEdgeWidth;
      final edgeQueue = inStage &&
          position.dy >= edgeTopQueue &&
          position.dy <= edgeBottomQueue &&
          position.dx >= stage.width - queueEdgeWidth;

      // 展开保持区：仅在已展开/展开中生效，外扩 26/12，鼠标在卡片附近移动不会立刻收起。
      final keepShelf = tShelf >= kRailVisibleThreshold && _padded(shelfRect).contains(position);
      final keepQueue = tQueue >= kRailVisibleThreshold && _padded(queueRect).contains(position);

      hoverShelf = _dwelled(RailSide.shelf, edgeHit: edgeShelf, keep: keepShelf, now: now);
      hoverQueue = _dwelled(RailSide.queue, edgeHit: edgeQueue, keep: keepQueue, now: now);
    }

    // 5.6 鼠标离开的那一刻把焦点拉回去，而不是停在随手滚到的位置。
    if (prevShelf && !hoverShelf) _restoreFocus(RailSide.shelf);
    if (prevQueue && !hoverQueue) _restoreFocus(RailSide.queue);
    if (prevShelf != hoverShelf || prevQueue != hoverQueue || wasPanelOpen != panelOpen) {
      notifyListeners();
    }
  }

  static Rect _padded(Rect box) => Rect.fromLTRB(
        box.left - kRailHoverPadX,
        box.top - kRailHoverPadY,
        box.right + kRailHoverPadX,
        box.bottom + kRailHoverPadY,
      );

  bool _dwelled(RailSide side, {required bool edgeHit, required bool keep, required double now}) {
    if (keep) {
      if (side == RailSide.shelf) {
        dwellShelf = -1;
      } else {
        dwellQueue = -1;
      }
      return true;
    }
    if (!edgeHit) {
      if (side == RailSide.shelf) {
        dwellShelf = -1;
      } else {
        dwellQueue = -1;
      }
      return false;
    }
    if (side == RailSide.shelf) {
      if (dwellShelf < 0) dwellShelf = now;
      return now - dwellShelf >= kRailHoverDwell;
    }
    if (dwellQueue < 0) dwellQueue = now;
    return now - dwellQueue >= kRailHoverDwell;
  }

  void _restoreFocus(RailSide side) {
    if (side == RailSide.shelf) {
      if (_shelfCount > 0 && shelfAnchor >= 0) {
        shelfSel = shelfAnchor.clamp(0, _shelfCount - 1);
      }
    } else if (_queueCount > 0 && queueAnchor >= 0) {
      queueSel = queueAnchor.clamp(0, _queueCount - 1);
    }
  }

  /// 逐帧渐显 / 焦点动画（Win：k = Delta*9，焦点 kf = Delta*6.5）。
  void tick(double dt, {double revealSpeed = 9.0, double focusSpeed = 6.5}) {
    if (dt <= 0) return;
    final k = math.min(1.0, dt * revealSpeed);
    final kf = math.min(1.0, dt * focusSpeed);
    final wantShelf = (lockedShelf || hoverShelf) && !panelOpen ? 1.0 : 0.0;
    final wantQueue = (lockedQueue || hoverQueue) && !panelOpen ? 1.0 : 0.0;

    final before = [tShelf, tQueue, focusShelf, focusQueue];

    tShelf += (wantShelf - tShelf) * k;
    tQueue += (wantQueue - tQueue) * k;
    if (tShelf < 0.05) {
      focusShelf = shelfSel.toDouble();
    } else {
      focusShelf += (shelfSel - focusShelf) * kf;
    }
    if (tQueue < 0.05) {
      focusQueue = queueSel.toDouble();
    } else {
      focusQueue += (queueSel - focusQueue) * kf;
    }
    if ((before[0] - tShelf).abs() > 1e-5 ||
        (before[1] - tQueue).abs() > 1e-5 ||
        (before[2] - focusShelf).abs() > 1e-4 ||
        (before[3] - focusQueue).abs() > 1e-4) {
      notifyListeners();
    }
  }

  int selection(RailSide side) => side == RailSide.shelf ? shelfSel : queueSel;

  /// 把底板内的点按位置换算成卡片索引；不是卡片的空白处返回 -1。
  int hitTest(RailSide side, Offset boxLocal) {
    const listTop = kRailListInsetTop;
    const listHeight = kRailHeight - kRailListInsetTop - kRailListInsetBottom;
    if (boxLocal.dx < kRailListInsetX ||
        boxLocal.dx > kRailWidth - kRailListInsetX ||
        boxLocal.dy < listTop ||
        boxLocal.dy > listTop + listHeight) {
      return -1;
    }
    final count = side == RailSide.shelf ? _shelfCount : _queueCount;
    return railHitIndex(
      listHeight: listHeight,
      count: count,
      sel: selection(side),
      y: boxLocal.dy - listTop,
    );
  }

  /// 只换焦点（Win：点非当前卡只移动焦点，不触发打开）。
  void focus(RailSide side, int index) {
    final count = side == RailSide.shelf ? _shelfCount : _queueCount;
    if (index < 0 || index >= count) return;
    if (side == RailSide.shelf) {
      if (shelfSel == index) return;
      shelfSel = index;
    } else {
      if (queueSel == index) return;
      queueSel = index;
    }
    notifyListeners();
  }

  /// 单击已聚焦卡片：左架打开歌单，右架播放该曲。
  void activate(RailSide side) {
    if (side == RailSide.shelf) {
      if (_shelfCount == 0) return;
      shelfAnchor = shelfSel;
      final open = onOpenShelfEntry;
      if (open != null) {
        open(side, shelfSel);
      } else {
        onActivate?.call(side, shelfSel);
      }
      return;
    }
    if (_queueCount == 0) return;
    onActivate?.call(side, queueSel);
  }

  /// 滚轮切换焦点。
  void wheel(RailSide side, int dir) {
    if (dir == 0) return;
    final count = side == RailSide.shelf ? _shelfCount : _queueCount;
    if (count <= 0) return;
    final next = (selection(side) + dir).clamp(0, count - 1);
    if (next == selection(side)) return;
    if (side == RailSide.shelf) {
      shelfSel = next;
    } else {
      queueSel = next;
    }
    notifyListeners();
  }

  void toggleLock(RailSide side) {
    final locked = !(side == RailSide.shelf ? lockedShelf : lockedQueue);
    if (side == RailSide.shelf) {
      lockedShelf = locked;
    } else {
      lockedQueue = locked;
    }
    onToggleLock?.call(side, locked);
    notifyListeners();
  }

  void openFullList(RailSide side) {
    final count = side == RailSide.shelf ? _shelfCount : _queueCount;
    if (count <= 0) return;
    onOpenFullList?.call(side);
  }

  /// 歌单打开后把收起回位的锚点记到它上面（Win: OpenPlaylist）。
  void markShelfAnchor(int index) {
    shelfAnchor = index;
  }
}

/// 滑出栏锁定状态的持久化：独立小键，避免改共享的 `AppState` 偏好文件
/// （iOS / Android 端不加载本模块，互不影响）。
class RailLockStore {
  static const String storageKey = 'mvp_rail_locks_v1';

  const RailLockStore();

  /// 读取 (左架锁定, 右架锁定)；缺失或损坏时回落到未锁定。
  Future<(bool, bool)> load() async {
    try {
      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString(storageKey);
      if (raw == null || raw.isEmpty) return (false, false);
      final decoded = jsonDecode(raw);
      if (decoded is! Map) return (false, false);
      return (decoded['left'] == true, decoded['right'] == true);
    } catch (_) {
      return (false, false);
    }
  }

  Future<void> save({required bool left, required bool right}) async {
    try {
      final prefs = await SharedPreferences.getInstance();
      await prefs.setString(storageKey, jsonEncode({'left': left, 'right': right}));
    } catch (_) {}
  }
}
