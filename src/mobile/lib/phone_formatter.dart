import 'package:flutter/services.dart';

class PhoneFormatter extends TextInputFormatter {
  static String format(String value) {
    final digits = value.replaceAll(RegExp(r'\D'), '');
    final phone = digits.length > 11 ? digits.substring(0, 11) : digits;
    if (phone.isEmpty) return '';
    if (phone.length <= 2) return '($phone';
    if (phone.length <= 7) {
      return '(${phone.substring(0, 2)}) ${phone.substring(2)}';
    }
    return '(${phone.substring(0, 2)}) ${phone.substring(2, 7)}-${phone.substring(7)}';
  }

  @override
  TextEditingValue formatEditUpdate(
    TextEditingValue oldValue,
    TextEditingValue newValue,
  ) {
    final formatted = format(newValue.text);
    final before = newValue.text
        .substring(
          0,
          newValue.selection.extentOffset.clamp(0, newValue.text.length),
        )
        .replaceAll(RegExp(r'\D'), '')
        .length;
    var cursor = 0, seen = 0;
    while (cursor < formatted.length && seen < before) {
      if (RegExp(r'\d').hasMatch(formatted[cursor])) seen++;
      cursor++;
    }
    return TextEditingValue(
      text: formatted,
      selection: TextSelection.collapsed(offset: cursor),
    );
  }
}
