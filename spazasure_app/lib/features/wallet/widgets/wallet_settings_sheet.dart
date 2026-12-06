import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/services/wallet_settings_service.dart';

/// Opens the wallet settings: wallet PIN, wallet alerts, daily limit, linked bank and the
/// password check for large withdrawals. Every setting is saved on the server and enforced there.
Future<void> showWalletSettingsSheet(BuildContext context) {
  return showModalBottomSheet(
    context: context,
    backgroundColor: Colors.transparent,
    isScrollControlled: true,
    builder: (_) => const _WalletSettingsSheet(),
  );
}

class _WalletSettingsSheet extends StatefulWidget {
  const _WalletSettingsSheet();

  @override
  State<_WalletSettingsSheet> createState() => _WalletSettingsSheetState();
}

class _WalletSettingsSheetState extends State<_WalletSettingsSheet> {
  WalletSettings? _s;
  String? _error;
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    try {
      final s = await WalletSettingsService.load();
      if (mounted) setState(() => _s = s);
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    }
  }

  static String _rand(double v) =>
      'R ${v.toStringAsFixed(v == v.roundToDouble() ? 0 : 2)}';

  /// Runs a save, shows what happened, and keeps the new settings.
  Future<void> _save(
    Future<WalletSettings> Function() action,
    String done,
  ) async {
    setState(() => _busy = true);
    final messenger = ScaffoldMessenger.of(context);
    try {
      final s = await action();
      if (!mounted) return;
      setState(() => _s = s);
      messenger.showSnackBar(
        SnackBar(content: Text(done), backgroundColor: AppColors.success),
      );
    } catch (e) {
      messenger.showSnackBar(SnackBar(content: Text('$e')));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  // ── PIN ──

  Future<void> _editPin() async {
    final s = _s!;
    final result = await showDialog<_PinResult>(
      context: context,
      builder: (_) => _PinDialog(pinSet: s.pinSet),
    );
    if (result == null) return;
    if (result.remove) {
      await _save(
        () => WalletSettingsService.removePin(result.password!),
        'Wallet PIN removed.',
      );
    } else {
      await _save(
        () => WalletSettingsService.setPin(
          newPin: result.newPin!,
          currentPin: result.currentPin,
          password: result.password,
        ),
        s.pinSet ? 'Wallet PIN changed.' : 'Wallet PIN set.',
      );
    }
  }

  // ── Daily limit ──

  Future<void> _editLimit() async {
    final s = _s!;
    final result = await showDialog<_LimitResult>(
      context: context,
      builder: (_) => _LimitDialog(current: s.dailyLimit, pinSet: s.pinSet),
    );
    if (result == null) return;
    await _save(
      () => WalletSettingsService.setDailyLimit(result.limit, pin: result.pin),
      result.limit == null
          ? 'Daily limit removed.'
          : 'Daily limit set to ${_rand(result.limit!)}.',
    );
  }

  // ── Large withdrawals ──

  Future<void> _toggleLarge(bool on) async {
    String? password;
    if (!on) {
      password = await _askPassword(
        'Turn off the password check',
        'Enter your account password to turn this off.',
      );
      if (password == null) return;
    }
    await _save(
      () =>
          WalletSettingsService.setLargeWithdrawalCheck(on, password: password),
      on
          ? 'Large withdrawals now need your password.'
          : 'Password check turned off.',
    );
  }

  Future<String?> _askPassword(String title, String message) {
    final ctrl = TextEditingController();
    return showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(title),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(message, style: AppTextStyles.bodySmall),
            const SizedBox(height: 12),
            TextField(
              controller: ctrl,
              obscureText: true,
              autofocus: true,
              decoration: const InputDecoration(labelText: 'Account password'),
            ),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () {
              if (ctrl.text.isNotEmpty) Navigator.pop(ctx, ctrl.text);
            },
            child: const Text('Continue'),
          ),
        ],
      ),
    );
  }

  Future<void> _openBilling() async {
    await Navigator.of(context).pushNamed('/billing');
    _load();
  }

  @override
  Widget build(BuildContext context) {
    final s = _s;
    return Container(
      decoration: const BoxDecoration(
        color: Colors.white,
        borderRadius: BorderRadius.vertical(top: Radius.circular(28)),
      ),
      padding: EdgeInsets.fromLTRB(
        24,
        24,
        24,
        MediaQuery.of(context).viewPadding.bottom + 24,
      ),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 40,
              height: 4,
              decoration: BoxDecoration(
                color: AppColors.divider,
                borderRadius: BorderRadius.circular(2),
              ),
            ),
            const SizedBox(height: 20),
            Row(
              children: [
                Container(
                  width: 40,
                  height: 40,
                  decoration: BoxDecoration(
                    color: AppColors.primary.withValues(alpha: 0.1),
                    borderRadius: BorderRadius.circular(12),
                  ),
                  child: const Icon(
                    Icons.settings_outlined,
                    color: AppColors.primary,
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: Text('Wallet Settings', style: AppTextStyles.h3),
                ),
                if (_busy)
                  const SizedBox(
                    width: 18,
                    height: 18,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  ),
              ],
            ),
            const SizedBox(height: 20),
            if (s == null && _error == null)
              const Padding(
                padding: EdgeInsets.all(24),
                child: CircularProgressIndicator(),
              )
            else if (s == null)
              Column(
                children: [
                  Text(
                    _error ?? 'Could not load your wallet settings.',
                    textAlign: TextAlign.center,
                    style: AppTextStyles.bodySmall,
                  ),
                  TextButton(onPressed: _load, child: const Text('Try again')),
                ],
              )
            else ...[
              _row(
                icon: Icons.lock_outline,
                title: 'Wallet PIN',
                subtitle: s.pinLockedUntil != null
                    ? 'Locked after wrong PINs. Try again later.'
                    : s.pinSet
                    ? 'On. Needed to withdraw money.'
                    : 'Off. Set a PIN to protect withdrawals.',
                trailing: Text(
                  s.pinSet ? 'Change' : 'Set up',
                  style: AppTextStyles.bodySmall.copyWith(
                    color: AppColors.primary,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                onTap: _busy ? null : _editPin,
              ),
              const SizedBox(height: 10),
              _row(
                icon: Icons.notifications_outlined,
                title: 'Transaction alerts',
                subtitle: s.alertsOn
                    ? 'Phone alerts for top-ups, payments and withdrawals.'
                    : 'Off. Wallet activity still shows in Notifications.',
                trailing: Switch(
                  value: s.alertsOn,
                  onChanged: _busy
                      ? null
                      : (on) => _save(
                          () => WalletSettingsService.setAlerts(on),
                          on
                              ? 'Wallet alerts are on.'
                              : 'Wallet alerts are off.',
                        ),
                ),
              ),
              const SizedBox(height: 10),
              _row(
                icon: Icons.speed,
                title: 'Daily limit',
                subtitle: s.dailyLimit == null
                    ? 'No limit. ${_rand(s.spentToday)} used today.'
                    : '${_rand(s.dailyLimit!)} a day. ${_rand(s.spentToday)} used today.',
                trailing: Text(
                  s.dailyLimit == null ? 'Set' : 'Change',
                  style: AppTextStyles.bodySmall.copyWith(
                    color: AppColors.primary,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                onTap: _busy ? null : _editLimit,
              ),
              const SizedBox(height: 10),
              _row(
                icon: Icons.account_balance,
                title: 'Linked bank',
                subtitle: s.linkedBank == null
                    ? 'No bank linked yet. Withdrawals ask for bank details.'
                    : '${s.linkedBank!.label}. Withdrawals are paid here.',
                trailing: Text(
                  s.linkedBank == null ? 'Link' : 'Edit',
                  style: AppTextStyles.bodySmall.copyWith(
                    color: AppColors.primary,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                onTap: _busy ? null : _openBilling,
              ),
              const SizedBox(height: 10),
              _row(
                icon: Icons.security,
                title: 'Password for large withdrawals',
                subtitle:
                    'Withdrawals of ${_rand(s.largeWithdrawal)} or more also need your account password.',
                trailing: Switch(
                  value: s.passwordForLargeWithdrawals,
                  onChanged: _busy ? null : _toggleLarge,
                ),
              ),
            ],
            const SizedBox(height: 20),
            SizedBox(
              width: double.infinity,
              height: 48,
              child: ElevatedButton(
                onPressed: () => Navigator.pop(context),
                style: ElevatedButton.styleFrom(
                  backgroundColor: AppColors.primary,
                  foregroundColor: Colors.white,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                  ),
                ),
                child: const Text('Done'),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _row({
    required IconData icon,
    required String title,
    required String subtitle,
    required Widget trailing,
    VoidCallback? onTap,
  }) {
    return Material(
      color: const Color(0xFFF8F9FA),
      borderRadius: BorderRadius.circular(12),
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(14, 10, 8, 10),
          child: Row(
            children: [
              Icon(icon, size: 20, color: AppColors.textSecondary),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: AppTextStyles.bodySmall.copyWith(
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      subtitle,
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.textHint,
                        fontSize: 11,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              trailing,
            ],
          ),
        ),
      ),
    );
  }
}

class _PinResult {
  final String? newPin;
  final String? currentPin;
  final String? password;
  final bool remove;
  const _PinResult({
    this.newPin,
    this.currentPin,
    this.password,
    this.remove = false,
  });
}

/// Set a new PIN (needs the account password), change it (old PIN or password), or remove it.
class _PinDialog extends StatefulWidget {
  const _PinDialog({required this.pinSet});
  final bool pinSet;

  @override
  State<_PinDialog> createState() => _PinDialogState();
}

class _PinDialogState extends State<_PinDialog> {
  final _newPin = TextEditingController();
  final _confirm = TextEditingController();
  final _current = TextEditingController();
  final _password = TextEditingController();
  bool _usePassword = false;
  bool _removing = false;
  String? _problem;

  static final _digits = [FilteringTextInputFormatter.digitsOnly];

  void _submit() {
    String? problem;
    if (_removing) {
      if (_password.text.isEmpty) problem = 'Enter your account password.';
      if (problem == null) {
        Navigator.pop(
          context,
          _PinResult(password: _password.text, remove: true),
        );
        return;
      }
    } else {
      final pin = _newPin.text;
      if (pin.length < 4 || pin.length > 6) {
        problem = 'Your PIN must be 4 to 6 digits.';
      } else if (pin != _confirm.text) {
        problem = 'The two PINs are not the same.';
      } else if (!widget.pinSet || _usePassword) {
        if (_password.text.isEmpty) problem = 'Enter your account password.';
      } else if (_current.text.isEmpty) {
        problem = 'Enter your current PIN.';
      }
      if (problem == null) {
        final byPassword = !widget.pinSet || _usePassword;
        Navigator.pop(
          context,
          _PinResult(
            newPin: pin,
            currentPin: byPassword ? null : _current.text,
            password: byPassword ? _password.text : null,
          ),
        );
        return;
      }
    }
    setState(() => _problem = problem);
  }

  Widget _pinField(TextEditingController c, String label) => TextField(
    controller: c,
    obscureText: true,
    keyboardType: TextInputType.number,
    inputFormatters: _digits,
    maxLength: 6,
    decoration: InputDecoration(labelText: label, counterText: ''),
  );

  @override
  Widget build(BuildContext context) {
    final needsPassword = !widget.pinSet || _usePassword || _removing;
    return AlertDialog(
      title: Text(
        _removing
            ? 'Remove wallet PIN'
            : widget.pinSet
            ? 'Change wallet PIN'
            : 'Set a wallet PIN',
      ),
      content: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              _removing
                  ? 'Withdrawals will no longer ask for a PIN.'
                  : 'You will enter this PIN every time you withdraw money. '
                        'Avoid easy PINs like 1234 or 1111.',
              style: AppTextStyles.bodySmall,
            ),
            const SizedBox(height: 8),
            if (!_removing) ...[
              if (widget.pinSet && !_usePassword)
                _pinField(_current, 'Current PIN'),
              _pinField(_newPin, 'New PIN (4 to 6 digits)'),
              _pinField(_confirm, 'New PIN again'),
            ],
            if (needsPassword)
              TextField(
                controller: _password,
                obscureText: true,
                decoration: const InputDecoration(
                  labelText: 'Account password',
                ),
              ),
            if (widget.pinSet && !_removing)
              TextButton(
                onPressed: () => setState(() => _usePassword = !_usePassword),
                child: Text(
                  _usePassword
                      ? 'Use my current PIN instead'
                      : 'Forgot your PIN? Use your password',
                ),
              ),
            if (_problem != null)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(
                  _problem!,
                  style: AppTextStyles.caption.copyWith(color: AppColors.error),
                ),
              ),
          ],
        ),
      ),
      actions: [
        if (widget.pinSet && !_removing)
          TextButton(
            onPressed: () => setState(() {
              _removing = true;
              _problem = null;
            }),
            child: const Text(
              'Remove PIN',
              style: TextStyle(color: AppColors.error),
            ),
          ),
        TextButton(
          onPressed: () => Navigator.pop(context),
          child: const Text('Cancel'),
        ),
        FilledButton(
          onPressed: _submit,
          child: Text(_removing ? 'Remove' : 'Save'),
        ),
      ],
    );
  }
}

class _LimitResult {
  final double? limit;
  final String? pin;
  const _LimitResult(this.limit, this.pin);
}

/// Set, change or remove the daily limit. Raising or removing it needs the PIN when one is set.
class _LimitDialog extends StatefulWidget {
  const _LimitDialog({required this.current, required this.pinSet});
  final double? current;
  final bool pinSet;

  @override
  State<_LimitDialog> createState() => _LimitDialogState();
}

class _LimitDialogState extends State<_LimitDialog> {
  late final _amount = TextEditingController(
    text: widget.current?.toStringAsFixed(0) ?? '',
  );
  final _pin = TextEditingController();
  String? _problem;

  bool _loosens(double? limit) {
    final current = widget.current;
    if (current == null) return false;
    return limit == null || limit > current;
  }

  void _finish(double? limit) {
    if (widget.pinSet && _loosens(limit) && _pin.text.isEmpty) {
      setState(
        () => _problem = 'Enter your wallet PIN to raise or remove the limit.',
      );
      return;
    }
    Navigator.pop(
      context,
      _LimitResult(limit, _pin.text.isEmpty ? null : _pin.text),
    );
  }

  void _save() {
    final limit = double.tryParse(_amount.text.trim().replaceAll(',', '.'));
    if (limit == null || limit < 50) {
      setState(() => _problem = 'Enter an amount of R 50 or more.');
      return;
    }
    _finish(limit);
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Daily limit'),
      content: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'The most that can leave your wallet in one day, for orders paid '
              'from the wallet and withdrawals together. Resets at midnight.',
              style: AppTextStyles.bodySmall,
            ),
            const SizedBox(height: 8),
            TextField(
              controller: _amount,
              keyboardType: const TextInputType.numberWithOptions(
                decimal: true,
              ),
              decoration: const InputDecoration(
                labelText: 'Limit per day',
                prefixText: 'R ',
              ),
            ),
            if (widget.pinSet && widget.current != null)
              TextField(
                controller: _pin,
                obscureText: true,
                keyboardType: TextInputType.number,
                inputFormatters: [FilteringTextInputFormatter.digitsOnly],
                maxLength: 6,
                decoration: const InputDecoration(
                  labelText: 'Wallet PIN (to raise or remove it)',
                  counterText: '',
                ),
              ),
            if (_problem != null)
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(
                  _problem!,
                  style: AppTextStyles.caption.copyWith(color: AppColors.error),
                ),
              ),
          ],
        ),
      ),
      actions: [
        if (widget.current != null)
          TextButton(
            onPressed: () => _finish(null),
            child: const Text('No limit'),
          ),
        TextButton(
          onPressed: () => Navigator.pop(context),
          child: const Text('Cancel'),
        ),
        FilledButton(onPressed: _save, child: const Text('Save')),
      ],
    );
  }
}
