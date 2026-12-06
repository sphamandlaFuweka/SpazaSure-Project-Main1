import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/features/wallet/widgets/statement_sheet.dart';
import 'package:spazasure_app/services/wallet_settings_service.dart';

void main() {
  test('statement periods end today and cover whole months', () {
    final p = StatementPeriod.presets(DateTime(2026, 3, 15, 10));
    expect(p[0].from, DateTime(2026, 3, 1));
    expect(p[0].to, DateTime(2026, 3, 15));
    expect(p[1].from, DateTime(2026, 2, 1));
    expect(p[1].to, DateTime(2026, 2, 28));
    expect(p[3].from, DateTime(2025, 3, 16));
  });

  test('last month in January is December of the year before', () {
    final p = StatementPeriod.presets(DateTime(2026, 1, 10));
    expect(p[1].from, DateTime(2025, 12, 1));
    expect(p[1].to, DateTime(2025, 12, 31));
  });

  test('wallet settings read the server shape', () {
    final s = WalletSettings.fromJson({
      'pinSet': true,
      'dailyLimit': 500,
      'spentToday': 120.5,
      'passwordForLargeWithdrawals': false,
      'largeWithdrawal': 1000,
      'alertsOn': false,
      'linkedBank': {'bankName': 'FNB', 'accountNumberEnding': '7890'},
    });
    expect(s.pinSet, isTrue);
    expect(s.dailyLimit, 500);
    expect(s.alertsOn, isFalse);
    expect(s.linkedBank!.label, 'FNB ····7890');
  });
}
