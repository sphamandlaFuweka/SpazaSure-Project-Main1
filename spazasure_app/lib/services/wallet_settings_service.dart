import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/order_service.dart';

/// The bank account withdrawals go to (the payout account saved under Billing).
class LinkedBank {
  final String? bankName;
  final String? accountHolder;
  final String accountNumberEnding;
  final String? branchCode;

  const LinkedBank({
    this.bankName,
    this.accountHolder,
    required this.accountNumberEnding,
    this.branchCode,
  });

  String get label => '${bankName ?? 'Bank account'} ····$accountNumberEnding';
}

/// The shop's wallet settings as the server holds them.
class WalletSettings {
  final bool pinSet;
  final DateTime? pinLockedUntil;
  final double? dailyLimit;
  final double spentToday;
  final bool passwordForLargeWithdrawals;
  final double largeWithdrawal;
  final bool alertsOn;
  final LinkedBank? linkedBank;

  const WalletSettings({
    required this.pinSet,
    this.pinLockedUntil,
    this.dailyLimit,
    required this.spentToday,
    required this.passwordForLargeWithdrawals,
    required this.largeWithdrawal,
    required this.alertsOn,
    this.linkedBank,
  });

  factory WalletSettings.fromJson(Map<String, dynamic> j) {
    final bank = j['linkedBank'];
    return WalletSettings(
      pinSet: j['pinSet'] == true,
      pinLockedUntil: DateTime.tryParse(j['pinLockedUntil']?.toString() ?? ''),
      dailyLimit: (j['dailyLimit'] as num?)?.toDouble(),
      spentToday: (j['spentToday'] as num?)?.toDouble() ?? 0,
      passwordForLargeWithdrawals: j['passwordForLargeWithdrawals'] == true,
      largeWithdrawal: (j['largeWithdrawal'] as num?)?.toDouble() ?? 1000,
      alertsOn: j['alertsOn'] != false,
      linkedBank: bank is Map<String, dynamic>
          ? LinkedBank(
              bankName: bank['bankName'] as String?,
              accountHolder: bank['accountHolder'] as String?,
              accountNumberEnding: '${bank['accountNumberEnding'] ?? ''}',
              branchCode: bank['branchCode'] as String?,
            )
          : null,
    );
  }
}

class WalletSettingsService {
  static const _base = '/shop/wallet/settings';

  static WalletSettings _read(Map<String, dynamic> res) =>
      WalletSettings.fromJson(res['data'] as Map<String, dynamic>);

  static Future<WalletSettings> load() async =>
      _read(await ApiService.get(_base));

  static Future<WalletSettings> setPin({
    required String newPin,
    String? currentPin,
    String? password,
  }) async => _read(
    await ApiService.put('$_base/pin', {
      'newPin': newPin,
      'currentPin': currentPin,
      'password': password,
    }),
  );

  static Future<WalletSettings> removePin(String password) async =>
      _read(await ApiService.post('$_base/pin/remove', {'password': password}));

  /// [limit] null removes the limit. Raising or removing it needs the PIN when one is set.
  static Future<WalletSettings> setDailyLimit(
    double? limit, {
    String? pin,
  }) async => _read(
    await ApiService.put('$_base/daily-limit', {'limit': limit, 'pin': pin}),
  );

  static Future<WalletSettings> setLargeWithdrawalCheck(
    bool on, {
    String? password,
  }) async => _read(
    await ApiService.put('$_base/large-withdrawal-check', {
      'on': on,
      'password': password,
    }),
  );

  static Future<WalletSettings> setAlerts(bool on) async =>
      _read(await ApiService.put('$_base/alerts', {'on': on}));
}

/// Account statements (orders and wallet movements) as PDF.
class StatementService {
  /// Shops use the wallet route; Bulk Buyer shoppers their account route.
  static String get _base => OrderService.forBulkBuyer
      ? '/customer/bulk/account/statement'
      : '/shop/wallet/statement';

  static String _day(DateTime d) =>
      '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

  /// A link to the PDF for [from]..[to] (both days included), valid for 30 minutes.
  static Future<String> link(DateTime from, DateTime to) async {
    final res = await ApiService.get(
      '$_base/link?from=${_day(from)}&to=${_day(to)}',
    );
    final path = (res['data'] as Map<String, dynamic>)['path'] as String;
    return '${ApiService.baseUrl}$path';
  }
}
