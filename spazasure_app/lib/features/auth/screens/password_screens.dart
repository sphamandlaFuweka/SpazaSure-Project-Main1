import 'package:flutter/material.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/services/auth_service.dart';

/// Why a new password isn't good enough, or null. Matches the server's rule.
String? weakPassword(String password) {
  if (password.length < 8) return 'Use at least 8 characters.';
  if (!RegExp(r'[A-Za-z]').hasMatch(password) ||
      !RegExp(r'\d').hasMatch(password)) {
    return 'Use letters and at least one number.';
  }
  return null;
}

class _PasswordField extends StatelessWidget {
  final TextEditingController controller;
  final String label;
  final bool obscure;
  final VoidCallback onToggle;
  final String? Function(String?)? validator;
  final String autofill;

  const _PasswordField({
    required this.controller,
    required this.label,
    required this.obscure,
    required this.onToggle,
    required this.autofill,
    this.validator,
  });

  @override
  Widget build(BuildContext context) => TextFormField(
    controller: controller,
    obscureText: obscure,
    autofillHints: [autofill],
    validator: validator,
    decoration: InputDecoration(
      labelText: label,
      suffixIcon: IconButton(
        tooltip: obscure ? 'Show password' : 'Hide password',
        onPressed: onToggle,
        icon: Icon(
          obscure ? Icons.visibility_outlined : Icons.visibility_off_outlined,
        ),
      ),
    ),
  );
}

/// Change the password while signed in (shop owners and shoppers).
class ChangePasswordScreen extends StatefulWidget {
  const ChangePasswordScreen({super.key});

  @override
  State<ChangePasswordScreen> createState() => _ChangePasswordScreenState();
}

class _ChangePasswordScreenState extends State<ChangePasswordScreen> {
  final _form = GlobalKey<FormState>();
  final _current = TextEditingController();
  final _next = TextEditingController();
  final _confirm = TextEditingController();
  bool _obscure = true;
  bool _saving = false;
  String? _error;

  @override
  void dispose() {
    _current.dispose();
    _next.dispose();
    _confirm.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      final message = await AuthService.changePassword(
        currentPassword: _current.text,
        newPassword: _next.text,
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(message), backgroundColor: AppColors.success),
      );
      Navigator.of(context).pop();
    } catch (e) {
      if (mounted) setState(() => _error = e.toString());
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: const Text('Change password')),
    body: Form(
      key: _form,
      child: ListView(
        padding: const EdgeInsets.all(20),
        children: [
          const Text(
            'Enter your current password, then choose a new one. You\'ll stay signed in on this phone; other phones are signed out.',
            style: TextStyle(color: AppColors.textSecondary, height: 1.4),
          ),
          const SizedBox(height: 20),
          _PasswordField(
            controller: _current,
            label: 'Current password',
            obscure: _obscure,
            onToggle: () => setState(() => _obscure = !_obscure),
            autofill: AutofillHints.password,
            validator: (v) =>
                (v ?? '').isEmpty ? 'Enter your current password' : null,
          ),
          const SizedBox(height: 14),
          _PasswordField(
            controller: _next,
            label: 'New password',
            obscure: _obscure,
            onToggle: () => setState(() => _obscure = !_obscure),
            autofill: AutofillHints.newPassword,
            validator: (v) => weakPassword(v ?? ''),
          ),
          const SizedBox(height: 14),
          _PasswordField(
            controller: _confirm,
            label: 'Confirm new password',
            obscure: _obscure,
            onToggle: () => setState(() => _obscure = !_obscure),
            autofill: AutofillHints.newPassword,
            validator: (v) =>
                v != _next.text ? 'The passwords don\'t match' : null,
          ),
          if (_error != null) ...[
            const SizedBox(height: 14),
            Text(_error!, style: const TextStyle(color: AppColors.error)),
          ],
          const SizedBox(height: 24),
          FilledButton(
            onPressed: _saving ? null : _save,
            child: _saving
                ? const SizedBox(
                    width: 20,
                    height: 20,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  )
                : const Text('Change password'),
          ),
        ],
      ),
    ),
  );
}

/// Forgot password: a code by SMS to the account's phone number, then a new password.
class ForgotPasswordScreen extends StatefulWidget {
  final bool customer;
  final String? phone;

  const ForgotPasswordScreen({super.key, required this.customer, this.phone});

  @override
  State<ForgotPasswordScreen> createState() => _ForgotPasswordScreenState();
}

class _ForgotPasswordScreenState extends State<ForgotPasswordScreen> {
  final _form = GlobalKey<FormState>();
  late final _phone = TextEditingController(text: widget.phone ?? '');
  final _code = TextEditingController();
  final _next = TextEditingController();
  final _confirm = TextEditingController();
  bool _codeSent = false;
  bool _obscure = true;
  bool _busy = false;
  String? _error;
  String? _info;

  @override
  void dispose() {
    _phone.dispose();
    _code.dispose();
    _next.dispose();
    _confirm.dispose();
    super.dispose();
  }

  Future<void> _sendCode() async {
    if (_phone.text.trim().length < 9) {
      setState(() => _error = 'Enter the phone number you sign in with.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final message = await AuthService.sendPasswordResetCode(
        phone: _phone.text.trim(),
        customer: widget.customer,
      );
      if (mounted) {
        setState(() {
          _codeSent = true;
          _info = message;
        });
      }
    } catch (e) {
      if (mounted) setState(() => _error = e.toString());
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reset() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final message = await AuthService.resetPassword(
        phone: _phone.text.trim(),
        code: _code.text.trim(),
        newPassword: _next.text,
        customer: widget.customer,
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(message), backgroundColor: AppColors.success),
      );
      Navigator.of(context).pop();
    } catch (e) {
      if (mounted) setState(() => _error = e.toString());
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: const Text('Reset your password')),
    body: Form(
      key: _form,
      child: ListView(
        padding: const EdgeInsets.all(20),
        children: [
          Text(
            _codeSent
                ? 'Enter the 6-digit code we sent by SMS, and choose a new password.'
                : 'Enter the phone number you sign in with. We\'ll send you a code by SMS.',
            style: const TextStyle(color: AppColors.textSecondary, height: 1.4),
          ),
          const SizedBox(height: 20),
          TextFormField(
            controller: _phone,
            enabled: !_codeSent,
            keyboardType: TextInputType.phone,
            autofillHints: const [AutofillHints.telephoneNumber],
            decoration: const InputDecoration(
              labelText: 'Phone number',
              hintText: '082 123 4567',
            ),
          ),
          if (_codeSent) ...[
            const SizedBox(height: 14),
            TextFormField(
              controller: _code,
              keyboardType: TextInputType.number,
              maxLength: 6,
              autofillHints: const [AutofillHints.oneTimeCode],
              decoration: const InputDecoration(labelText: 'Code from the SMS'),
              validator: (v) => RegExp(r'^\d{6}$').hasMatch((v ?? '').trim())
                  ? null
                  : 'Enter the 6-digit code',
            ),
            const SizedBox(height: 6),
            _PasswordField(
              controller: _next,
              label: 'New password',
              obscure: _obscure,
              onToggle: () => setState(() => _obscure = !_obscure),
              autofill: AutofillHints.newPassword,
              validator: (v) => weakPassword(v ?? ''),
            ),
            const SizedBox(height: 14),
            _PasswordField(
              controller: _confirm,
              label: 'Confirm new password',
              obscure: _obscure,
              onToggle: () => setState(() => _obscure = !_obscure),
              autofill: AutofillHints.newPassword,
              validator: (v) =>
                  v != _next.text ? 'The passwords don\'t match' : null,
            ),
          ],
          if (_info != null && _error == null) ...[
            const SizedBox(height: 14),
            Text(_info!, style: const TextStyle(color: AppColors.ink2)),
          ],
          if (_error != null) ...[
            const SizedBox(height: 14),
            Text(_error!, style: const TextStyle(color: AppColors.error)),
          ],
          const SizedBox(height: 24),
          FilledButton(
            onPressed: _busy ? null : (_codeSent ? _reset : _sendCode),
            child: _busy
                ? const SizedBox(
                    width: 20,
                    height: 20,
                    child: CircularProgressIndicator(strokeWidth: 2),
                  )
                : Text(_codeSent ? 'Reset password' : 'Send code'),
          ),
          if (_codeSent)
            TextButton(
              onPressed: _busy ? null : _sendCode,
              child: const Text('Didn\'t get it? Send a new code'),
            ),
          const SizedBox(height: 8),
          const Text(
            'Still stuck? Contact SpazaSure support and we\'ll help you get back in.',
            textAlign: TextAlign.center,
            style: TextStyle(color: AppColors.ink3, fontSize: 12),
          ),
        ],
      ),
    ),
  );
}
