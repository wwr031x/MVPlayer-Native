import 'package:flutter/material.dart';

class AppColors {
  static const Color bg = Color(0xFF060814);
  static const Color bg2 = Color(0xFF0A1026);
  static const Color card = Color(0xFF111833);
  static const Color card2 = Color(0xFF161F42);
  static const Color line = Color(0x1FFFFFFF);
  static const Color cyan = Color(0xFF46E3FF);
  static const Color violet = Color(0xFF8B5CF6);
  static const Color pink = Color(0xFFFF5DB1);
  static const Color green = Color(0xFF3DDC97);
  static const Color amber = Color(0xFFFFC857);
  static const Color text = Color(0xFFF4F6FF);
  static const Color muted = Color(0xFF9AA5C4);
}

Color fade(Color c, double opacity) =>
    c.withAlpha((opacity.clamp(0.0, 1.0) * 255).round());

const LinearGradient kBrandGradient = LinearGradient(
  colors: [AppColors.cyan, AppColors.violet, AppColors.pink],
  begin: Alignment.topLeft,
  end: Alignment.bottomRight,
);

const LinearGradient kCyanViolet = LinearGradient(
  colors: [AppColors.cyan, AppColors.violet],
  begin: Alignment.topLeft,
  end: Alignment.bottomRight,
);

BoxDecoration glassBox({
  Color? accent,
  double radius = 20,
  bool solid = false,
  bool shadow = false,
}) {
  final base = solid ? AppColors.card2 : AppColors.card;
  return BoxDecoration(
    color: accent == null
        ? fade(base, solid ? 0.96 : 0.72)
        : Color.alphaBlend(fade(accent, 0.08), fade(base, solid ? 0.96 : 0.78)),
    borderRadius: BorderRadius.circular(radius),
    border: Border.all(
      color: accent == null ? AppColors.line : fade(accent, 0.38),
      width: 1,
    ),
    boxShadow: shadow
        ? [
            BoxShadow(
              color: fade(accent ?? Colors.black, accent == null ? 0.25 : 0.22),
              blurRadius: 26,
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
    secondary: AppColors.violet,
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
    colorScheme: baseScheme,
    scaffoldBackgroundColor: AppColors.bg,
    canvasColor: AppColors.bg,
    dividerColor: AppColors.line,
    textTheme: textTheme,
    splashColor: fade(AppColors.cyan, 0.10),
    highlightColor: fade(Colors.white, 0.04),
    hoverColor: fade(AppColors.cyan, 0.06),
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
      fillColor: fade(Colors.white, 0.05),
      hintStyle: const TextStyle(color: AppColors.muted, fontSize: 14.5),
      contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(16),
        borderSide: BorderSide.none,
      ),
      enabledBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(16),
        borderSide: const BorderSide(color: AppColors.line),
      ),
      focusedBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(16),
        borderSide: const BorderSide(color: AppColors.cyan, width: 1.4),
      ),
    ),
    snackBarTheme: SnackBarThemeData(
      behavior: SnackBarBehavior.floating,
      backgroundColor: AppColors.card2,
      contentTextStyle: const TextStyle(color: AppColors.text, fontSize: 13.5),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(14),
        side: const BorderSide(color: AppColors.line),
      ),
      insetPadding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
      elevation: 8,
    ),
    sliderTheme: SliderThemeData(
      trackHeight: 3.5,
      activeTrackColor: AppColors.cyan,
      inactiveTrackColor: fade(Colors.white, 0.12),
      thumbColor: Colors.white,
      overlayColor: fade(AppColors.cyan, 0.18),
      thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 6),
      overlayShape: const RoundSliderOverlayShape(overlayRadius: 15),
    ),
    bottomSheetTheme: const BottomSheetThemeData(
      backgroundColor: AppColors.bg2,
      surfaceTintColor: Colors.transparent,
      modalBackgroundColor: AppColors.bg2,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(26)),
      ),
    ),
    dialogTheme: DialogTheme(
      backgroundColor: AppColors.card,
      surfaceTintColor: Colors.transparent,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(22)),
      titleTextStyle: const TextStyle(
        color: AppColors.text,
        fontSize: 17,
        fontWeight: FontWeight.w700,
      ),
      contentTextStyle: const TextStyle(
        color: AppColors.muted,
        fontSize: 14,
        height: 1.5,
      ),
    ),
    tabBarTheme: const TabBarTheme(
      labelColor: AppColors.cyan,
      unselectedLabelColor: AppColors.muted,
      indicator: UnderlineTabIndicator(
        borderSide: BorderSide(color: AppColors.cyan, width: 2.5),
      ),
      dividerColor: Colors.transparent,
      labelStyle: TextStyle(fontSize: 14.5, fontWeight: FontWeight.w700),
      unselectedLabelStyle: TextStyle(fontSize: 14.5),
    ),
    progressIndicatorTheme: const ProgressIndicatorThemeData(
      color: AppColors.cyan,
      linearTrackColor: Color(0x14FFFFFF),
    ),
  );
}

/// 淡入 + 轻微上移的页面切换动画。
Route<T> fadeSlideRoute<T>(Widget page) {
  return PageRouteBuilder<T>(
    transitionDuration: const Duration(milliseconds: 320),
    reverseTransitionDuration: const Duration(milliseconds: 240),
    pageBuilder: (_, animation, __) => page,
    transitionsBuilder: (_, animation, __, child) {
      final curved = CurvedAnimation(parent: animation, curve: Curves.easeOutCubic);
      return FadeTransition(
        opacity: curved,
        child: SlideTransition(
          position: Tween<Offset>(
            begin: const Offset(0, 0.035),
            end: Offset.zero,
          ).animate(curved),
          child: child,
        ),
      );
    },
  );
}