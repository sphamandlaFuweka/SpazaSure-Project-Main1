import 'package:flutter/material.dart';
import 'package:package_info_plus/package_info_plus.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:spazasure_app/core/alert_feedback.dart';
import 'package:spazasure_app/core/app_store_channel.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/core/widgets/in_app_browser_screen.dart';
import 'package:spazasure_app/core/widgets/language_picker.dart';
import 'package:spazasure_app/core/widgets/privacy_widgets.dart';
import 'package:spazasure_app/features/auth/screens/password_screens.dart';
import 'package:spazasure_app/features/customer/screens/ask_spazasure_sheet.dart';
import 'package:spazasure_app/features/customer/screens/customer_profile_screen.dart';
import 'package:spazasure_app/features/feedback/send_feedback_screen.dart';
import 'package:spazasure_app/features/profile/screens/profile_screen.dart';
import 'package:spazasure_app/providers/auth_provider.dart';
import 'package:spazasure_app/services/feedback_service.dart';
import 'package:spazasure_app/services/privacy_service.dart';

/// Everything a person can set, in one place, grouped the way people expect:
/// Account, Notifications & alerts, Privacy & security, Preferences, Data & storage,
/// About & support. The same screen for shop owners and shoppers.
class SettingsScreen extends StatefulWidget {
  const SettingsScreen({super.key});

  @override
  State<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends State<SettingsScreen> {
  String? _version;
  bool _sound = true;
  bool _vibrate = true;

  @override
  void initState() {
    super.initState();
    _loadLocal();
  }

  Future<void> _loadLocal() async {
    // The saved choices first, so the switches are right straight away
    final sound = await AlertFeedback.soundOn();
    final vibrate = await AlertFeedback.vibrateOn();
    if (!mounted) return;
    setState(() {
      _sound = sound;
      _vibrate = vibrate;
    });
    final info = await PackageInfo.fromPlatform().catchError(
      (_) => PackageInfo(
        appName: 'SpazaSure',
        packageName: '',
        version: '',
        buildNumber: '',
      ),
    );
    if (!mounted) return;
    setState(
      () => _version = info.version.isEmpty
          ? null
          : '${info.version} (${info.buildNumber})',
    );
  }

  bool get _customer =>
      context.read<AuthProvider>().session?.role == 'customer';

  void _push(Widget screen) =>
      Navigator.of(context).push(MaterialPageRoute(builder: (_) => screen));

  void _snack(String text) => ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(content: Text(text)));

  Future<void> _clearCache() async {
    PaintingBinding.instance.imageCache
      ..clear()
      ..clearLiveImages();
    _snack('Saved images cleared. They download again when needed.');
  }

  /// Puts this phone's app settings back to how they start. Account details, orders
  /// and messages are not touched.
  Future<void> _resetSettings() async {
    final yes = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Reset app settings?'),
        content: const Text(
          'Sound, vibration and dismissed reminders on this phone go back to their defaults. '
          'Your account, orders and messages stay as they are.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Reset'),
          ),
        ],
      ),
    );
    if (yes != true) return;
    final prefs = await SharedPreferences.getInstance();
    for (final key in ['alert_sound', 'alert_vibrate', 'app_update_snoozed']) {
      await prefs.remove(key);
    }
    await _loadLocal();
    _snack('App settings are back to their defaults.');
  }

  Future<void> _signOut() async {
    final yes = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Sign out?'),
        content: const Text(
          'You can sign in again with your phone number and password.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: AppColors.error),
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Sign out'),
          ),
        ],
      ),
    );
    if (yes != true || !mounted) return;
    final navigator = Navigator.of(context);
    await context.read<AuthProvider>().logout();
    navigator.pushNamedAndRemoveUntil('/login', (route) => false);
  }

  @override
  Widget build(BuildContext context) {
    final customer = _customer;
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(title: const Text('Settings')),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(16, 12, 16, 32),
        children: [
          _Group('Account', [
            _Tile(
              Icons.person_outline_rounded,
              'My details',
              customer
                  ? 'Name, contact details and preferences'
                  : 'Shop, owner and contact details',
              () => _push(
                customer
                    ? const CustomerProfileScreen()
                    : const ProfileScreen(),
              ),
            ),
            _Tile(
              Icons.lock_reset_rounded,
              'Change password',
              'Other phones are signed out when you change it',
              () => _push(const ChangePasswordScreen()),
            ),
          ]),
          _Group('Notifications & alerts', [
            _Tile(
              Icons.tune_rounded,
              'Notification preferences',
              'SMS updates, news and offers, and phone settings',
              () => Navigator.pushNamed(context, '/notification-settings'),
            ),
            SwitchListTile(
              secondary: const Icon(Icons.volume_up_outlined),
              title: const Text('Sound'),
              subtitle: const Text('Play a tone for new alerts'),
              value: _sound,
              onChanged: (on) {
                setState(() => _sound = on);
                AlertFeedback.setSound(on);
              },
            ),
            SwitchListTile(
              secondary: const Icon(Icons.vibration_rounded),
              title: const Text('Vibrate'),
              subtitle: const Text('Buzz for new alerts'),
              value: _vibrate,
              onChanged: (on) {
                setState(() => _vibrate = on);
                AlertFeedback.setVibrate(on);
              },
            ),
            _Tile(
              Icons.notifications_outlined,
              'Notification inbox',
              'Everything you were sent',
              () => Navigator.pushNamed(context, '/notifications'),
            ),
          ]),
          _Group('Privacy & security', [
            _Tile(
              Icons.policy_outlined,
              'Privacy notice',
              'How SpazaSure uses your information',
              () => InAppBrowserScreen.open(
                context,
                '$privacyNoticeUrl?app=1',
                title: 'Privacy notice',
              ),
            ),
            Padding(
              padding: const EdgeInsets.fromLTRB(4, 4, 4, 8),
              child: PrivacySection(
                service: customer
                    ? PrivacyService.customer
                    : PrivacyService.shop,
                deletionExplanation: customer
                    ? 'We will erase your name, contact details, location and preferences. '
                          'Reward records are kept without your details. This cannot be undone.'
                    : 'We will erase your shop and owner details and documents. Orders and '
                          'payments are kept without your details, as the law requires. This cannot be undone.',
              ),
            ),
          ]),
          _Group('Preferences', const [LanguagePickerTile()]),
          _Group('Data & storage', [
            _Tile(
              Icons.image_outlined,
              'Clear saved images',
              'Frees space; images download again when needed',
              _clearCache,
            ),
            _Tile(
              Icons.restart_alt_rounded,
              'Reset app settings',
              'Sound, vibration and reminders on this phone',
              _resetSettings,
            ),
          ]),
          _Group('About & support', [
            if (customer)
              _Tile(
                Icons.support_agent_rounded,
                'Ask SpazaSure',
                'Quick help with the app',
                () => showAskSpazaSure(context),
              ),
            _Tile(
              Icons.feedback_outlined,
              'Send feedback or report a problem',
              'Tell us what to fix or improve',
              () => _push(
                SendFeedbackScreen(
                  service: customer
                      ? FeedbackService.customer
                      : FeedbackService.shop,
                  fromScreen: 'Settings',
                ),
              ),
            ),
            _Tile(
              Icons.star_outline_rounded,
              'Rate SpazaSure',
              'On the Play Store or App Store',
              // AppGallery's link only opens in the AppGallery app, not in a web view
              () => isHuaweiBuild &&
                      Theme.of(context).platform != TargetPlatform.iOS
                  ? launchUrl(
                      Uri.parse(appGalleryUrl),
                      mode: LaunchMode.externalApplication,
                    )
                  : InAppBrowserScreen.open(
                      context,
                      Theme.of(context).platform == TargetPlatform.iOS
                          ? 'https://apps.apple.com/za/app/spazasure/id6842252795'
                          : playStoreUrl,
                      title: 'Rate SpazaSure',
                    ),
            ),
            ListTile(
              leading: const Icon(Icons.info_outline_rounded),
              title: const Text('App version'),
              subtitle: Text(_version ?? '…'),
            ),
          ]),
          const SizedBox(height: 8),
          OutlinedButton.icon(
            onPressed: _signOut,
            style: OutlinedButton.styleFrom(
              foregroundColor: AppColors.error,
              side: BorderSide(color: AppColors.error.withValues(alpha: 0.4)),
              padding: const EdgeInsets.symmetric(vertical: 14),
            ),
            icon: const Icon(Icons.logout_rounded),
            label: const Text('Sign out'),
          ),
        ],
      ),
    );
  }
}

/// A titled card of settings.
class _Group extends StatelessWidget {
  final String title;
  final List<Widget> children;
  const _Group(this.title, this.children);

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 16),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(4, 0, 4, 8),
          child: Text(
            title.toUpperCase(),
            style: AppTextStyles.caption.copyWith(
              fontWeight: FontWeight.w800,
              color: AppColors.ink2,
              letterSpacing: 0.8,
            ),
          ),
        ),
        Material(
          color: AppColors.surface,
          borderRadius: BorderRadius.circular(16),
          clipBehavior: Clip.antiAlias,
          child: Column(children: children),
        ),
      ],
    ),
  );
}

class _Tile extends StatelessWidget {
  final IconData icon;
  final String title;
  final String subtitle;
  final VoidCallback onTap;
  const _Tile(this.icon, this.title, this.subtitle, this.onTap);

  @override
  Widget build(BuildContext context) => ListTile(
    leading: Icon(icon, color: AppColors.primary),
    title: Text(title),
    subtitle: Text(subtitle),
    trailing: const Icon(Icons.chevron_right_rounded),
    onTap: onTap,
  );
}
