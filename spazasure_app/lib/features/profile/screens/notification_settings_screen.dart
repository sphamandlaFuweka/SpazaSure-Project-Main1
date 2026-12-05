import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:spazasure_app/core/alert_feedback.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/providers/auth_provider.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/notification_service.dart';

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
  bool? _smsUpdates; // order, payment and account texts; null while loading
  bool _savingSmsUpdates = false;

  /// The kinds of notification and whether each reaches the phone; null while loading
  List<Map<String, dynamic>>? _categories;
  bool _savingCategories = false;

  // Quiet hours: alerts wait in the inbox between these times (South African time)
  bool? _quietOn;
  String _quietFrom = '21:00';
  String _quietTo = '06:00';
  bool _savingQuiet = false;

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
    _loadSmsUpdates();
    _loadCategories();
  }

  Future<void> _loadCategories() async {
    try {
      final res = await ApiService.get('/shop/notifications/preferences');
      final quiet = (res['data'] as Map?)?['quietHours'];
      if (quiet is Map && mounted) {
        setState(() {
          _quietOn = quiet['on'] == true;
          _quietFrom = quiet['from']?.toString() ?? _quietFrom;
          _quietTo = quiet['to']?.toString() ?? _quietTo;
        });
      }
      final list = (res['data'] as Map?)?['categories'];
      if (list is List && mounted) {
        setState(
          () => _categories = [
            for (final c in list) Map<String, dynamic>.from(c as Map),
          ],
        );
      }
    } catch (_) {
      // Leave the section hidden when it can't be loaded
    }
  }

  /// Turns one kind of notification on or off for this phone (and any other the
  /// person signs in on). Saved on the account; put back if it can't be saved.
  Future<void> _setCategory(String key, bool on) async {
    final previous = [
      for (final c in _categories!) Map<String, dynamic>.from(c),
    ];
    setState(() {
      _savingCategories = true;
      for (final c in _categories!) {
        if (c['key'] == key) c['on'] = on;
      }
    });
    try {
      NotificationService.forgetMutedTypes();
      await ApiService.put('/shop/notifications/preferences', {
        'muted': [
          for (final c in _categories!)
            if (c['canMute'] == true && c['on'] != true) c['key'],
        ],
      });
    } catch (_) {
      if (mounted) {
        setState(() => _categories = previous);
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text(
              'Could not save. Check your connection and try again.',
            ),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _savingCategories = false);
    }
  }

  Future<void> _loadSmsUpdates() async {
    try {
      final res = await ApiService.get('/shop/notifications/sms');
      final data = res['data'];
      if (mounted) {
        setState(
          () => _smsUpdates = !(data is Map && data['enabled'] == false),
        );
      }
    } catch (_) {
      // Leave the switch hidden when it can't be loaded
    }
  }

  Future<void> _setSmsUpdates(bool on) async {
    final previous = _smsUpdates;
    setState(() {
      _smsUpdates = on;
      _savingSmsUpdates = true;
    });
    try {
      await ApiService.put('/shop/notifications/sms', {'enabled': on});
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              on
                  ? "SMS updates are on: we'll text you about orders, payments and your account when you don't get our app alerts."
                  : "SMS updates are off. You'll still see updates in the app.",
            ),
          ),
        );
      }
    } catch (_) {
      if (mounted) {
        setState(() => _smsUpdates = previous);
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text(
              'Could not save. Check your connection and try again.',
            ),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _savingSmsUpdates = false);
    }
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

  Future<void> _saveQuiet({bool? on, String? from, String? to}) async {
    final previous = (_quietOn, _quietFrom, _quietTo);
    setState(() {
      _savingQuiet = true;
      _quietOn = on ?? _quietOn;
      _quietFrom = from ?? _quietFrom;
      _quietTo = to ?? _quietTo;
    });
    try {
      await ApiService.put('/shop/notifications/preferences', {
        'quietHoursOn': _quietOn,
        'quietFrom': _quietFrom,
        'quietTo': _quietTo,
      });
    } catch (e) {
      if (mounted) {
        setState(() {
          _quietOn = previous.$1;
          _quietFrom = previous.$2;
          _quietTo = previous.$3;
        });
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Could not save quiet hours. $e')),
        );
      }
    } finally {
      if (mounted) setState(() => _savingQuiet = false);
    }
  }

  Future<void> _pickQuietTime({required bool start}) async {
    final current = (start ? _quietFrom : _quietTo).split(':');
    final picked = await showTimePicker(
      context: context,
      initialTime: TimeOfDay(
        hour: int.tryParse(current.first) ?? (start ? 21 : 6),
        minute: int.tryParse(current.last) ?? 0,
      ),
      helpText: start ? 'Quiet from' : 'Quiet until',
    );
    if (picked == null || !mounted) return;
    final value =
        '${picked.hour.toString().padLeft(2, '0')}:${picked.minute.toString().padLeft(2, '0')}';
    if (value == (start ? _quietTo : _quietFrom)) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text("Start and end can't be the same time.")),
      );
      return;
    }
    await _saveQuiet(from: start ? value : null, to: start ? null : value);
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
                if (_categories != null) ...[
                  const SizedBox(height: 24),
                  _heading('Alerts on my phone'),
                  _card([
                    for (var i = 0; i < _categories!.length; i++) ...[
                      if (i > 0) const Divider(height: 1),
                      SwitchListTile(
                        title: Text(_categories![i]['label']?.toString() ?? ''),
                        subtitle: Text(
                          _categories![i]['description']?.toString() ?? '',
                        ),
                        value: _categories![i]['on'] == true,
                        onChanged:
                            _categories![i]['canMute'] != true ||
                                _savingCategories
                            ? null
                            : (on) => _setCategory(
                                _categories![i]['key'].toString(),
                                on,
                              ),
                      ),
                    ],
                  ]),
                  const SizedBox(height: 12),
                  Text(
                    'Switched-off alerts still appear in your notification inbox. '
                    'Your choice is saved to your account, so it follows you to a new phone.',
                    style: AppTextStyles.caption,
                  ),
                ],
                if (_quietOn != null) ...[
                  const SizedBox(height: 24),
                  _heading('Quiet hours'),
                  _card([
                    SwitchListTile(
                      secondary: const Icon(Icons.bedtime_outlined),
                      title: const Text('Quiet hours'),
                      subtitle: Text(
                        _quietOn!
                            ? 'No alerts or SMS from $_quietFrom to $_quietTo'
                            : 'Hold alerts overnight, e.g. 21:00 to 06:00',
                      ),
                      value: _quietOn!,
                      onChanged: _savingQuiet
                          ? null
                          : (on) => _saveQuiet(on: on),
                    ),
                    if (_quietOn!) ...[
                      const Divider(height: 1),
                      ListTile(
                        leading: const Icon(Icons.nights_stay_outlined),
                        title: const Text('From'),
                        trailing: Text(
                          _quietFrom,
                          style: AppTextStyles.body.copyWith(
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        onTap: _savingQuiet
                            ? null
                            : () => _pickQuietTime(start: true),
                      ),
                      const Divider(height: 1),
                      ListTile(
                        leading: const Icon(Icons.wb_sunny_outlined),
                        title: const Text('Until'),
                        trailing: Text(
                          _quietTo,
                          style: AppTextStyles.body.copyWith(
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        onTap: _savingQuiet
                            ? null
                            : () => _pickQuietTime(start: false),
                      ),
                    ],
                  ]),
                  const SizedBox(height: 12),
                  Text(
                    'Alerts that arrive in quiet hours wait in your inbox. Account and safety '
                    'notices, and urgent alerts, still come through.',
                    style: AppTextStyles.caption,
                  ),
                ],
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
                if (_smsOffers != null || _smsUpdates != null) ...[
                  const SizedBox(height: 24),
                  _heading('SMS'),
                  _card([
                    if (_smsUpdates != null)
                      SwitchListTile(
                        secondary: const Icon(Icons.mark_chat_unread_outlined),
                        title: const Text('SMS updates'),
                        subtitle: const Text(
                          "Texts about your orders, payments and account when our app alerts can't reach you",
                        ),
                        value: _smsUpdates!,
                        onChanged: _savingSmsUpdates ? null : _setSmsUpdates,
                      ),
                    if (_smsUpdates != null && _smsOffers != null)
                      const Divider(height: 1),
                    if (_smsOffers != null)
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
                    'Updates always appear in the app too. You can also reply STOP to any offer SMS.',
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
