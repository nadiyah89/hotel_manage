import 'package:material_ui/material_ui.dart';

abstract final class Brand {
  static const wine = Color(0xFF590817),
      gold = Color(0xFFC69654),
      ivory = Color(0xFFFAF8F5),
      stone = Color(0xFFF4EFEB),
      ink = Color(0xFF1C1815);
  static ThemeData get theme => ThemeData(
    useMaterial3: true,
    colorScheme: ColorScheme.fromSeed(seedColor: wine, surface: ivory),
    scaffoldBackgroundColor: ivory,
    appBarTheme: const AppBarTheme(
      backgroundColor: ivory,
      foregroundColor: wine,
      centerTitle: false,
    ),
    cardTheme: CardThemeData(
      color: Colors.white,
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(18),
        side: const BorderSide(color: Color(0xFFEDE6DC)),
      ),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: Colors.white,
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(12)),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        backgroundColor: wine,
        minimumSize: const Size(120, 48),
      ),
    ),
    textTheme: const TextTheme(
      headlineMedium: TextStyle(fontFamily: 'serif', color: wine, fontSize: 28),
      titleLarge: TextStyle(fontFamily: 'serif', color: wine, fontSize: 22),
    ),
  );
}
