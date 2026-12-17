import 'package:intl/intl.dart';

class Fmt {
  Fmt._();

  // The company's currency (Malaysia until the company's settings load; see companyCountryProvider)
  static String _symbol = 'RM';
  static bool _symbolSpace = true;
  static NumberFormat _amount = NumberFormat('#,##0.00', 'en_US');
  static final _date = DateFormat('dd MMM yyyy');
  static final _shortDate = DateFormat('dd MMM');
  static final _days = NumberFormat('0.#');

  /// Sets the currency from the company's country: symbol ("RM", "₹"), whether a space follows it,
  /// and the number grouping ("en-IN": 12,34,567.00; otherwise 1,234,567.00).
  static void setCurrency({required String symbol, required bool space, required String numberLocale}) {
    _symbol = symbol;
    _symbolSpace = space;
    _amount = numberLocale == 'en-IN' ? NumberFormat('#,##,##0.00', 'en_IN') : NumberFormat('#,##0.00', 'en_US');
  }

  /// The company's local time, minutes ahead of UTC (Malaysia 480 until the settings load; India 330).
  static int utcOffsetMinutes = 480;

  /// "RM" / "₹", for labels such as "Amount (₹)".
  static String get currencySymbol => _symbol;

  /// "RM " / "₹", in front of an amount box.
  static String get currencyPrefix => _symbolSpace ? '$_symbol ' : _symbol;

  /// "RM 1,234.00" / "₹12,34,567.00"; negative amounts as "-RM 5.00".
  static String money(num value) => '${value < 0 ? '-' : ''}$currencyPrefix${_amount.format(value.abs())}';
  static String date(DateTime? value) =>
      value == null ? '-' : _date.format(value.toLocal());
  static String shortDate(DateTime? value) =>
      value == null ? '-' : _shortDate.format(value.toLocal());

  /// 1 -> "1 day", 2.5 -> "2.5 days"
  static String days(num value) =>
      '${_days.format(value)} ${value == 1 ? 'day' : 'days'}';
}

/// Parses a .NET DateTime string. Values without a zone marker are UTC.
DateTime parseApiDate(String value) {
  final hasZone = RegExp(r'(Z|[+-]\d{2}:?\d{2})$').hasMatch(value);
  return DateTime.parse(hasZone ? value : '${value}Z');
}

DateTime? tryParseApiDate(Object? value) {
  if (value is! String || value.isEmpty) return null;
  try {
    return parseApiDate(value);
  } catch (_) {
    return null;
  }
}

double toDouble(Object? value) => (value as num?)?.toDouble() ?? 0;

/// A calendar date (no time) as the API expects it: UTC midnight,
/// e.g. 2026-11-05 -> "2026-11-05T00:00:00Z" (same as the web app).
String apiDate(DateTime day) =>
    '${day.year.toString().padLeft(4, '0')}-${day.month.toString().padLeft(2, '0')}'
    '-${day.day.toString().padLeft(2, '0')}T00:00:00Z';

/// The calendar date of an API date-only value (stored as UTC midnight),
/// as a local date with no time, so it never shifts a day by timezone.
DateTime calendarDate(DateTime apiValue) {
  final utc = apiValue.toUtc();
  return DateTime(utc.year, utc.month, utc.day);
}

DateTime? tryCalendarDate(Object? value) {
  final parsed = tryParseApiDate(value);
  return parsed == null ? null : calendarDate(parsed);
}

bool isSameDay(DateTime a, DateTime b) =>
    a.year == b.year && a.month == b.month && a.day == b.day;
