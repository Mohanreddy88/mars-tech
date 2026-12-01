import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../features/auth/application/auth_controller.dart';
import '../network/api_client.dart';

/// The company's phone code without "+" ("60" Malaysia, "91" India), from company-settings/public.
/// Malaysia when it can't be loaded (the old behaviour).
final companyPhoneCodeProvider = FutureProvider<String>((ref) async {
  ref.watch(authControllerProvider); // reload after logging in to another company
  try {
    final r = await ref.watch(dioProvider).get<Map<String, dynamic>>('company-settings/public');
    final code = (r.data?['country'] as Map<String, dynamic>?)?['phoneCode'] as String?;
    return code == null || code.isEmpty ? '60' : code;
  } catch (_) {
    return '60';
  }
});

/// An Indian company: phone boxes show "+91" and take 10 digits. The API stores numbers typed
/// without a code under the company's own country, so the boxes send just the digits.
final indiaPhonesProvider = Provider<bool>((ref) => ref.watch(companyPhoneCodeProvider).valueOrNull == '91');

/// Indian numbers while typing: digits only, a leading 0 dropped, at most 10 digits, shown "98765 43210".
class IndianPhoneFormatter extends TextInputFormatter {
  @override
  TextEditingValue formatEditUpdate(TextEditingValue oldValue, TextEditingValue newValue) {
    var d = newValue.text.replaceAll(RegExp(r'\D'), '');
    if (d.startsWith('0')) d = d.substring(1);
    if (d.length > 10) d = d.substring(0, 10);
    final text = d.length > 5 ? '${d.substring(0, 5)} ${d.substring(5)}' : d;
    return TextEditingValue(text: text, selection: TextSelection.collapsed(offset: text.length));
  }
}

/// Input formatters for a phone box (none for Malaysia: the API checks those numbers).
List<TextInputFormatter> phoneFormatters(bool india) => india ? [IndianPhoneFormatter()] : const [];

/// A phone box's decoration for the company's country: "+91" in front and an Indian example.
InputDecoration phoneDecoration(InputDecoration base, bool india) =>
    india ? base.copyWith(prefixText: '+91 ', hintText: '98765 43210', counterText: '') : base;

/// Max length for a phone box: 11 for India ("98765 43210"), 20 otherwise.
int phoneMaxLength(bool india) => india ? 11 : 20;

/// Whether an Indian number in a box is complete (empty counts as complete: optional boxes).
bool indianPhoneComplete(String text) {
  final d = text.replaceAll(RegExp(r'\D'), '');
  return d.isEmpty || d.length == 10;
}
