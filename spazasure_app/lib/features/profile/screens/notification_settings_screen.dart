import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:spazasure_app/core/alert_feedback.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/providers/auth_provider.dart';
import 'package:spazasure_app/services/api_service.dart';

/// Sound and vibration for alerts. While the app is open SpazaSure plays them itself (these
/// switches); while it is closed Android does, so those are set in the phone's settings.
/// Also news and offers by SMS (direct marketing, which needs the person's agreement).
class NotificationSettingsScreen extends StatefulWidget {
  const NotificationSettingsScreen({super.key});

  @override
  State<NotificationSettingsScreen> createState() =>
      _NotificationSettingsScreenState();
}

class _NotificationSettingsScreenState
    extends State<NotificationSettingsScreen> {
  bool? _sound;
  bool? _vibrate;
  bool? _smsOffers; // null while loading, or when it couldn't be loaded
  bool _savingSms = false;

  bool get _isCustomer =>
      context.read<AuthProvider>().session?.role == 'customer';

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final sound = await AlertFeedback.soundOn();
    final vibrate = await AlertFeedback.vibrateOn();
    if (mounted) {
      setState(() {
        _sound = sound;
        _vibrate = vibrate;
      });
    }
    _loadSmsOffers();
  }

  Future<void> _loadSmsOffers() async {
    try {
      final res = await ApiService.get(
        _isCustomer ? '/customer/profile' : '/shop/profile/marketing',
      );
      final data = res['data'];
      final on = data is Map && data['marketingOptIn'] == true;
      if (mounted) setState(() => _smsOffers = on);
    } catch (_) {
      // Leave the switch hidden; the rest of the screen still works offline.
    }
  }

  Future<void> _setSmsOffers(bool on) async {
    final previous = _smsOffers;
    setState(() {
      _smsOffers = on;
      _savingSms = true;
    });
    try {
      if (_isCustomer) {
        await ApiService.patch('/customer/profile', {'marketingOptIn': on});
      } else {
        await ApiService.put('/shop/profile/marketing', {'marketingOptIn': on});
      }
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              on
                  ? "You'll get SpazaSure news and offers by SMS."
                  : "You won't get news and offers by SMS.",
            ),
          ),
        );
      }
    } catch (_) {
      if (mounted) {
        setState(() => _smsOffers = previous);
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text(
              'Could not save. Check your connection and try again.',
            ),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _savingSms = false);
    }
  }

  Future<void> _openPhoneSettings() async {
    final opened = await AlertFeedback.openPhoneSettings();
    if (!opened && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text(
            'Open your phone\'s Settings > Apps > SpazaSure > Notifications.',
          ),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(title: const Text('Notifications')),
      body: _sound == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: [
                _heading('While the app is open'),
                _card([
                  SwitchListTile(
                    secondary: const Icon(Icons.vibration_rounded),
                    title: const Text('Vibrate'),
                    subtitle: const Text('Buzz when a new alert pops up'),
                    value: _vibrate!,
                    onChanged: (on) {
                      setState(() => _vibrate = on);
                      AlertFeedback.setVibrate(on);
                      if (on) AlertFeedback.play();
                    },
                  ),
                  const Divider(height: 1),
                  SwitchListTile(
                    secondary: const Icon(Icons.notifications_active_outlined),
                    title: const Text('Sound'),
                    subtitle: const Text('Play the notification tone'),
                    value: _sound!,
                    onChanged: (on) {
                      setState(() => _sound = on);
                      AlertFeedback.setSound(on);
                      if (on) AlertFeedback.play();
                    },
                  ),
                ]),
                const SizedBox(height: 24),
                _heading('While the app is closed'),
                _card([
                  ListTile(
                    leading: const Icon(Icons.settings_outlined),
                    title: const Text('Phone notification settings'),
                    subtitle: const Text(
                      'Turn vibration, sound or pop-ups on or off for SpazaSure alerts',
                    ),
                    trailing: const Icon(Icons.open_in_new_rounded, size: 18),
                    onTap: _openPhoneSettings,
                  ),
                ]),
                const SizedBox(height: 12),
                Text(
                  'Your phone in silent mode stays silent, and in vibrate mode only buzzes.',
                  style: AppTextStyles.caption,
                ),
                if (_smsOffers != null) ...[
                  const SizedBox(height: 24),
                  _heading('SMS'),
                  _card([
                    SwitchListTile(
                      secondary: const Icon(Icons.sms_outlined),
                      title: const Text('News and offers by SMS'),
                      subtitle: Text(
                        _isCustomer
                            ? 'Deals, new shops near you and SpazaSure news'
                            : 'Order reminders, deals from suppliers and SpazaSure news',
                      ),
                      value: _smsOffers!,
                      onChanged: _savingSms ? null : _setSmsOffers,
                    ),
                  ]),
                  const SizedBox(height: 12),
                  Text(
                    'Order, payment and account updates are always sent. You can also reply STOP to any offer SMS.',
                    style: AppTextStyles.caption,
                  ),
                ],
              ],
            ),
    );
  }

  Widget _heading(String text) => Padding(
    padding: const EdgeInsets.fromLTRB(4, 0, 4, 8),
    child: Text(
      text,
      style: AppTextStyles.bodySmall.copyWith(fontWeight: FontWeight.w700),
    ),
  );

  Widget _card(List<Widget> children) => Container(
    decoration: BoxDecoration(
      color: AppColors.surface,
      borderRadius: BorderRadius.circular(14),
    ),
    clipBehavior: Clip.antiAlias,
    child: Column(children: children),
  );
}
