import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/features/shop_verification/shop_verify_screen.dart';

void main() {
  test('phone numbers are read in the common South African forms', () {
    expect(normalizeSaPhone('082 123 4567'), '+27821234567');
    expect(normalizeSaPhone('+27 82 123 4567'), '+27821234567');
    expect(normalizeSaPhone('27821234567'), '+27821234567');
    expect(normalizeSaPhone('(082) 123-4567'), '+27821234567');
    expect(normalizeSaPhone('SS482913'), isNull);
    expect(normalizeSaPhone('482913'), isNull);
    expect(normalizeSaPhone('0921234567'), isNull);
  });
}
