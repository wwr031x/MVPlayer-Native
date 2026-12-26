import 'package:flutter/material.dart';

/// Windows v1.0.7 同源色板：黑灰底 + 封面动态强调色 + 香槟金收藏。
class AppColors {
  static const Color bg = Color(0xFF08090B);
  static const Color bg2 = Color(0xFF0E1014);
  static const Color card = Color(0xFF14171D);
  static const Color card2 = Color(0xFF1B1F27);
  static const Color line = Color(0x1CFFFFFF);
  static const Color cyan = Color(0xFF00F5D4);
  static const Color violet = Color(0xFF4AA8FF);
  static const Color pink = Color(0xFFFF5C8A);
  static const Color green = Color(0xFF31C27C);
  static const Color amber = Color(0xFFF4D28A);
  static const Color gold = Color(0xFFF4D28A);
  static const Color text = Color(0xFFFFFFFF);
  static const Color muted = Color(0xFF98A0B0);
  static const Color soft = Color(0xFFC4CAD6);
  static const Color dim = Color(0xFF7E8594);
  static const Color faint = Color(0xFF585E6A);
  static const Color surfaceCapsule = Color(0xE6171A21);
  static const Color surfaceElevated = Color(0xF4161920);
}

Color fade(Color c, double opacity) =>
    c.withAlpha((opacity.clamp(0.0, 1.0) * 255).round());

const LinearGradient kBrandGradient = LinearGradient(
  colors: [AppColors.cyan, AppColors.cyan],
  begin: Alignment.topLeft,
  end: Alignment.bottomRight,
);

const LinearGradient kCyanViolet = LinearGradient(
  colors: [AppColors.cyan, AppColors.cyan],
  begin: Alignment.topLeft,
  end: Alignment.bottomRight,
);

BoxDecoration glassBox({
  Color? accent,
  double radius = 14,
  bool solid = false,
  bool shadow = false,
}) {
  final base = solid ? AppColors.card2 : AppColors.card;
  final tinted = accent == null
      ? base
      : Color.alphaBlend(fade(accent, 0.06), base);
  return BoxDecoration(
    color: tinted,
    borderRadius: BorderRadius.circular(radius),
    border: Border.all(
      color: accent == null ? AppColors.line : fade(accent, 0.36),
      width: 1,
    ),
    boxShadow: shadow
        ? [
            BoxShadow(
              color: fade(Colors.black, 0.38),
              blurRadius: 22,
              offset: const Offset(0, 10),
            ),
          ]
        : null,
  );
}

ThemeData buildAppTheme() {
  final baseScheme = ColorScheme.fromSeed(
    seedColor: AppColors.cyan,
    brightness: Brightness.dark,
  ).copyWith(
    primary: AppColors.cyan,
    secondary: AppColors.cyan,
    surface: AppColors.bg2,
    onSurface: AppColors.text,
  );

  final textTheme = ThemeData.dark().textTheme.apply(
        bodyColor: AppColors.text,
        displayColor: AppColors.text,
      );

  return ThemeData(
    useMaterial3: true,
    brightness: Brightness.dark,
    fontFamilyFallback: const ['Microsoft YaHei UI', 'PingFang SC', 'Noto Sans CJK SC'],
    colorScheme: baseScheme,
    scaffoldBackgroundColor: AppColors.bg,
    canvasColor: AppColors.bg,
    dividerColor: AppColors.line,
    textTheme: textTheme,
    splashColor: fade(Colors.white, 0.06),
    highlightColor: fade(Colors.white, 0.04),
    hoverColor: fade(Colors.white, 0.06),
    appBarTheme: const AppBarTheme(
      backgroundColor: Colors.transparent,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      scrolledUnderElevation: 0,
      foregroundColor: AppColors.text,
      centerTitle: false,
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: const Color(0xFF0D1117),
      hintStyle: const TextStyle(color: AppColors.faint, fontSize: 13),
      contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 11),
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(14),
        borderSide: const BorderSide(color: AppColors.line),
      ),
      enabledBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(14),
        borderSide: const BorderSide(color: AppColors.line),
      ),
      focusedBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(14),
        borderSide: BorderSide(color: fade(AppColors.cyan, 0.55), width: 1.2),
      ),
    ),
    snackBarTheme: SnackBarThemeData(
      behavior: SnackBarBehavior.floating,
      backgroundColor: const Color(0xF0161C28),
      contentTextStyle: const TextStyle(color: AppColors.soft, fontSize: 12.5),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(20),
        side: const BorderSide(color: AppColors.line),
      ),
      insetPadding: const EdgeInsets.fromLTRB(16, 0, 16, 112),
      elevation: 8,
    ),
    sliderTheme: SliderThemeData(
      trackHeight: 3,
      activeTrackColor: AppColors.cyan,
      inactiveTrackColor: fade(Colors.white, 0.12),
      thumbColor: Colors.white,
      overlayColor: fade(AppColors.cyan, 0.16),
      thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 5),
      overlayShape: const RoundSliderOverlayShape(overlayRadius: 14),
    ),
    bottomSheetTheme: const BottomSheetThemeData(
      backgroundColor: AppColors.bg2,
      surfaceTintColor: Colors.transparent,
      modalBackgroundColor: AppColors.bg2,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(18)),
      ),
    ),
    dialogTheme: DialogTheme(
      backgroundColor: AppColors.card,
      surfaceTintColor: Colors.transparent,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(16)),
      titleTextStyle: const TextStyle(
        color: AppColors.text,
        fontSize: 16,
        fontWeight: FontWeight.w700,
      ),
      contentTextStyle: const TextStyle(
        color: AppColors.muted,
        fontSize: 13,
        height: 1.5,
      ),
    ),
    tabBarTheme: const TabBarTheme(
      labelColor: AppColors.text,
      unselectedLabelColor: AppColors.dim,
      indicator: UnderlineTabIndicator(
        borderSide: BorderSide(color: AppColors.cyan, width: 2),
      ),
      dividerColor: Colors.transparent,
      labelStyle: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w700),
      unselectedLabelStyle: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w500),
    ),
    progressIndicatorTheme: const ProgressIndicatorThemeData(
      color: AppColors.cyan,
      linearTrackColor: Color(0x1EFFFFFF),
    ),
  );
}

/// 淡入 + 轻微上移的页面切换动画。
Route<T> fadeSlideRoute<T>(Widget page) {
  return PageRouteBuilder<T>(
    transitionDuration: const Duration(milliseconds: 280),
    reverseTransitionDuration: const Duration(milliseconds: 220),
    pageBuilder: (_, animation, __) => page,
    transitionsBuilder: (_, animation, __, child) {
      final curved = CurvedAnimation(parent: animation, curve: Curves.easeOutCubic);
      return FadeTransition(
        opacity: curved,
        child: SlideTransition(
          position: Tween<Offset>(
            begin: const Offset(0, 0.025),
            end: Offset.zero,
          ).animate(curved),
          child: child,
        ),
      );
    },
  );
}