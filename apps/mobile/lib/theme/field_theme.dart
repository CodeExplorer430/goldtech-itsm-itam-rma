import 'package:flutter/material.dart';

/// Semantic status colors adapted for both Light and Dark Material 3 themes.
@immutable
class FieldStatusColors extends ThemeExtension<FieldStatusColors> {
  final Color success;
  final Color warning;
  final Color danger;
  final Color brandGold;

  const FieldStatusColors({
    required this.success,
    required this.warning,
    required this.danger,
    required this.brandGold,
  });

  static const light = FieldStatusColors(
    success: Color(0xFF1F6B48),
    warning: Color(0xFF8C530A),
    danger: Color(0xFFB63C45),
    brandGold: Color(0xFF765A09),
  );

  static const dark = FieldStatusColors(
    success: Color(0xFF7AD9A8),
    warning: Color(0xFFF2B863),
    danger: Color(0xFFFFB4AB),
    brandGold: Color(0xFFE7C26B),
  );

  static FieldStatusColors of(BuildContext context) {
    return Theme.of(context).extension<FieldStatusColors>() ??
        (Theme.of(context).brightness == Brightness.dark ? dark : light);
  }

  /// Resolves semantic color and icon for a condition string without relying on color alone.
  (Color color, IconData icon) styleForCondition(String? condition, ColorScheme colorScheme) {
    switch ((condition ?? '').trim().toLowerCase()) {
      case 'good':
      case 'excellent':
      case 'inservice':
        return (success, Icons.check_circle_outline);
      case 'fair':
        return (warning, Icons.warning_amber_rounded);
      case 'poor':
      case 'needsrepair':
      case 'damaged':
        return (danger, Icons.error_outline);
      default:
        return (colorScheme.onSurfaceVariant, Icons.help_outline);
    }
  }

  @override
  FieldStatusColors copyWith({Color? success, Color? warning, Color? danger, Color? brandGold}) {
    return FieldStatusColors(
      success: success ?? this.success,
      warning: warning ?? this.warning,
      danger: danger ?? this.danger,
      brandGold: brandGold ?? this.brandGold,
    );
  }

  @override
  FieldStatusColors lerp(ThemeExtension<FieldStatusColors>? other, double t) {
    if (other is! FieldStatusColors) return this;
    return FieldStatusColors(
      success: Color.lerp(success, other.success, t) ?? success,
      warning: Color.lerp(warning, other.warning, t) ?? warning,
      danger: Color.lerp(danger, other.danger, t) ?? danger,
      brandGold: Color.lerp(brandGold, other.brandGold, t) ?? brandGold,
    );
  }
}

class _ReducedMotionPageTransitionsBuilder extends PageTransitionsBuilder {
  const _ReducedMotionPageTransitionsBuilder();

  @override
  Widget buildTransitions<T>(
    PageRoute<T> route,
    BuildContext context,
    Animation<double> animation,
    Animation<double> secondaryAnimation,
    Widget child,
  ) {
    if (MediaQuery.disableAnimationsOf(context)) return child;
    return const FadeUpwardsPageTransitionsBuilder().buildTransitions(
      route,
      context,
      animation,
      secondaryAnimation,
      child,
    );
  }
}

ThemeData buildFieldLightTheme() => _buildFieldThemeData(
      scaffoldBackgroundColor: const Color(0xFFF5F8FC),
      statusColors: FieldStatusColors.light,
      colorScheme: const ColorScheme(
        brightness: Brightness.light,
        primary: Color(0xFF13548F),
        onPrimary: Colors.white,
        primaryContainer: Color(0xFFD3E4FF),
        onPrimaryContainer: Color(0xFF001C38),
        secondary: Color(0xFF765A09),
        onSecondary: Colors.white,
        secondaryContainer: Color(0xFFF6F0E0),
        onSecondaryContainer: Color(0xFF5A4300),
        error: Color(0xFFB63C45),
        onError: Colors.white,
        errorContainer: Color(0xFFFFDAD6),
        onErrorContainer: Color(0xFF93000A),
        surface: Color(0xFFFFFFFF),
        onSurface: Color(0xFF233449),
        onSurfaceVariant: Color(0xFF4A5A6E),
        surfaceContainerHighest: Color(0xFFEAF1F8),
        outline: Color(0xFFD9E3EF),
        outlineVariant: Color(0xFFC2C7D1),
      ),
    );

ThemeData buildFieldDarkTheme() => _buildFieldThemeData(
      scaffoldBackgroundColor: const Color(0xFF0A1C30),
      statusColors: FieldStatusColors.dark,
      colorScheme: const ColorScheme(
        brightness: Brightness.dark,
        primary: Color(0xFFA2C9FF),
        onPrimary: Color(0xFF00315B),
        primaryContainer: Color(0xFF13548F),
        onPrimaryContainer: Color(0xFFD3E4FF),
        secondary: Color(0xFFE7C26B),
        onSecondary: Color(0xFF3F2E00),
        secondaryContainer: Color(0xFF5A4300),
        onSecondaryContainer: Color(0xFFFFDF98),
        error: Color(0xFFFFB4AB),
        onError: Color(0xFF690005),
        errorContainer: Color(0xFF93000A),
        onErrorContainer: Color(0xFFFFDAD6),
        surface: Color(0xFF152438),
        onSurface: Color(0xFFEAF1FF),
        onSurfaceVariant: Color(0xFFB6C4D8),
        surfaceContainerHighest: Color(0xFF203146),
        outline: Color(0xFF42536A),
        outlineVariant: Color(0xFF314257),
      ),
    );

ThemeData _buildFieldThemeData({
  required ColorScheme colorScheme,
  required Color scaffoldBackgroundColor,
  required FieldStatusColors statusColors,
}) {
  return ThemeData(
    useMaterial3: true,
    brightness: colorScheme.brightness,
    colorScheme: colorScheme,
    scaffoldBackgroundColor: scaffoldBackgroundColor,
    extensions: [statusColors],
    pageTransitionsTheme: const PageTransitionsTheme(
      builders: {
        TargetPlatform.android: _ReducedMotionPageTransitionsBuilder(),
        TargetPlatform.linux: _ReducedMotionPageTransitionsBuilder(),
      },
    ),
    appBarTheme: AppBarTheme(
      backgroundColor: colorScheme.surface,
      foregroundColor: colorScheme.onSurface,
      elevation: 0,
      scrolledUnderElevation: 1,
      iconTheme: IconThemeData(color: colorScheme.primary),
      titleTextStyle: TextStyle(color: colorScheme.onSurface, fontSize: 16, fontWeight: FontWeight.bold),
    ),
  );
}
