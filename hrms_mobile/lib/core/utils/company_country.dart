import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../features/auth/application/auth_controller.dart';
import '../network/api_client.dart';
import 'formatters.dart';

/// The company's country from company-settings/public (the same profile the web app uses):
/// currency, number grouping and phone code. Loading it also sets [Fmt]'s currency, so every
/// amount in the app shows "₹12,34,567.00" for an Indian company and "RM 1,234.00" for a Malaysian one.
/// Malaysia when it can't be loaded (the old behaviour).
class CompanyCountry {
  const CompanyCountry({required this.code, required this.currencySymbol, required this.symbolSpace,
      required this.numberLocale, required this.phoneCode, this.utcOffsetMinutes = 480});

  final String code; // "MY", "IN"
  final String currencySymbol;
  final bool symbolSpace;
  final String numberLocale;
  final String phoneCode; // without "+"
  /// The country's time, minutes ahead of UTC (school dates follow it).
  final int utcOffsetMinutes;

  static const malaysia =
      CompanyCountry(code: 'MY', currencySymbol: 'RM', symbolSpace: true, numberLocale: 'en-US', phoneCode: '60');

  bool get isIndia => code == 'IN';

  factory CompanyCountry.fromJson(Map<String, dynamic> j) => CompanyCountry(
        code: j['code'] as String? ?? 'MY',
        currencySymbol: (j['currencySymbol'] as String?)?.isNotEmpty == true ? j['currencySymbol'] as String : 'RM',
        symbolSpace: j['symbolSpace'] as bool? ?? true,
        numberLocale: j['numberLocale'] as String? ?? 'en-US',
        phoneCode: (j['phoneCode'] as String?)?.isNotEmpty == true ? j['phoneCode'] as String : '60',
        utcOffsetMinutes: (j['utcOffsetMinutes'] as num?)?.toInt() ?? 480,
      );
}

final companyCountryProvider = FutureProvider<CompanyCountry>((ref) async {
  ref.watch(authControllerProvider); // reload after logging in to another company
  var country = CompanyCountry.malaysia;
  try {
    final r = await ref.watch(dioProvider).get<Map<String, dynamic>>('company-settings/public');
    final c = r.data?['country'];
    if (c is Map) country = CompanyCountry.fromJson(c.cast<String, dynamic>());
  } catch (_) {
    // keep Malaysia
  }
  Fmt.setCurrency(symbol: country.currencySymbol, space: country.symbolSpace, numberLocale: country.numberLocale);
  StatLabels.current = country.isIndia ? StatLabels.india : StatLabels.malaysia;
  Fmt.utcOffsetMinutes = country.utcOffsetMinutes;
  return country;
});

/// Names of the statutory deductions in payroll screens. India stores PF / ESI / Professional Tax / TDS
/// in the same payroll fields as EPF / SOCSO / EIS / PCB (the web's statLabels()).
class StatLabels {
  const StatLabels({required this.epf, required this.socso, required this.eis, required this.tax,
      required this.taxLong, required this.hasEmployerEis});

  final String epf;
  final String socso;
  final String eis;
  final String tax;
  /// "Tax (PCB)" / "TDS"
  final String taxLong;
  /// India has no employer share in the third slot (Professional Tax).
  final bool hasEmployerEis;

  bool get isIndia => this == india;

  static const malaysia =
      StatLabels(epf: 'EPF', socso: 'SOCSO', eis: 'EIS', tax: 'PCB', taxLong: 'Tax (PCB)', hasEmployerEis: true);
  static const india =
      StatLabels(epf: 'PF', socso: 'ESI', eis: 'Prof. Tax', tax: 'TDS', taxLong: 'TDS', hasEmployerEis: false);

  /// Set when the company's country loads (Malaysia until then).
  static StatLabels current = malaysia;
}
