import 'package:spazasure_app/features/settings/settings_screen.dart';
import 'package:spazasure_app/features/auth/screens/password_screens.dart';
import 'package:spazasure_app/features/feedback/send_feedback_screen.dart';
import 'package:spazasure_app/services/feedback_service.dart';
import 'package:spazasure_app/core/widgets/privacy_widgets.dart';
import 'package:spazasure_app/services/privacy_service.dart';
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/widgets/brand_pattern.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/editable_avatar.dart';
import 'package:spazasure_app/features/customer/screens/customer_rewards_screen.dart';
import 'package:spazasure_app/features/customer/screens/customer_scan_history_screen.dart';
import 'package:spazasure_app/features/customer/screens/customer_subscription_screen.dart';
import 'package:spazasure_app/providers/auth_provider.dart';
import 'package:spazasure_app/services/customer_profile_service.dart';
import 'package:spazasure_app/core/i18n/app_language.dart';
import 'package:spazasure_app/core/widgets/language_picker.dart';
import 'package:spazasure_app/features/customer/screens/student_screen.dart';
import 'package:spazasure_app/features/customer/plus_gate.dart';
import 'package:spazasure_app/features/customer/screens/edit_shopper_profile_screen.dart';
import 'package:spazasure_app/features/customer/shopper_options.dart';

/// The customer role's own Profile tab — deliberately distinct from the
/// shop-owner ProfileScreen: a customer isn't running a shop, so this shows
/// personal details (name, email, phone, age) and declared allergies
/// instead of shop/compliance fields.
class CustomerProfileScreen extends StatefulWidget {
  const CustomerProfileScreen({super.key});

  @override
  State<CustomerProfileScreen> createState() => _CustomerProfileScreenState();
}

class _CustomerProfileScreenState extends State<CustomerProfileScreen> {
  CustomerProfile? _profile;
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    try {
      final profile = await CustomerProfileService.getProfile();
      if (mounted) setState(() => _profile = profile);
    } catch (_) {
      // Fall back to whatever the session already has cached.
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _showEdit() async {
    final profile = _profile;
    if (profile == null) {
      await _load();
      if (_profile == null) return;
    }
    if (!mounted) return;
    final saved = await Navigator.push<bool>(
      context,
      MaterialPageRoute(
        builder: (_) => EditShopperProfileScreen(profile: _profile!),
      ),
    );
    if (saved == true) {
      await _load();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Profile saved'),
          backgroundColor: AppColors.success,
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final auth = context.watch<AuthProvider>();
    final firstName = _profile?.firstName ?? auth.firstName;
    final lastName = _profile?.lastName ?? auth.lastName;
    final fullName = [firstName, lastName].where((s) => s.isNotEmpty).join(' ');
    final preferredName = _profile?.preferredName ?? auth.preferredName ?? '';
    final displayName = preferredName.trim().isNotEmpty
        ? preferredName.trim()
        : fullName.isNotEmpty
        ? fullName
        : (auth.fullName.isNotEmpty ? auth.fullName : 'Customer');
    final email = _profile?.email ?? auth.email;
    final phone = _profile?.phone ?? auth.phone;
    final age = _profile?.age ?? auth.age;
    final allergies = _profile?.allergies ?? auth.allergies;
    final initials = displayName.trim().isNotEmpty
        ? displayName
              .trim()
              .split(' ')
              .where((w) => w.isNotEmpty)
              .take(2)
              .map((w) => w[0].toUpperCase())
              .join()
        : 'C';

    return Scaffold(
      backgroundColor: const Color(0xFFF5F7FF),
      body: _loading
          ? const Center(child: CircularProgressIndicator())
          : RefreshIndicator(
              onRefresh: _load,
              child: CustomScrollView(
                physics: const AlwaysScrollableScrollPhysics(),
                slivers: [
                  SliverToBoxAdapter(
                    child: _buildHeader(initials, displayName, phone),
                  ),
                  SliverToBoxAdapter(
                    child: _buildAccountSection(
                      firstName,
                      lastName,
                      email,
                      phone,
                      age,
                    ),
                  ),
                  SliverToBoxAdapter(child: _buildAboutSection()),
                  SliverToBoxAdapter(child: _buildAllergiesSection(allergies)),
                  SliverToBoxAdapter(child: _buildMenuSection()),
                  const SliverToBoxAdapter(
                    child: FeedbackCard(service: FeedbackService.customer),
                  ),
                  const SliverToBoxAdapter(
                    child: Padding(
                      padding: EdgeInsets.symmetric(horizontal: 16),
                      child: PrivacySection(
                        service: PrivacyService.customer,
                        deletionExplanation:
                            'We will erase your name, age, contact details, location and preferences, and '
                            'remove your name from reports and reviews. Reward records are kept without '
                            'your details. A Plus subscription that renews must be cancelled first. '
                            'This cannot be undone once done.',
                      ),
                    ),
                  ),
                  SliverToBoxAdapter(child: _buildLogoutButton()),
                  const SliverToBoxAdapter(child: SizedBox(height: 32)),
                ],
              ),
            ),
    );
  }

  Widget _buildHeader(String initials, String displayName, String phone) {
    return Container(
      decoration: const BoxDecoration(
        image: brandPatternImage,
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [Color(0xFF1A3278), Color(0xFF25449A)],
        ),
        borderRadius: BorderRadius.vertical(bottom: Radius.circular(32)),
      ),
      child: SafeArea(
        bottom: false,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(20, 12, 20, 28),
          child: Column(
            children: [
              Row(
                children: [
                  // Opened from the home screen's avatar, so it needs a way back
                  if (Navigator.of(context).canPop())
                    IconButton(
                      onPressed: () => Navigator.of(context).pop(),
                      tooltip: 'Back',
                      icon: const Icon(
                        Icons.arrow_back_rounded,
                        color: Colors.white,
                      ),
                    ),
                  IconButton(
                    tooltip: tr('profile.edit'),
                    onPressed: _showEdit,
                    icon: const Icon(
                      Icons.edit_rounded,
                      color: Colors.white70,
                      size: 22,
                    ),
                  ),
                  const Spacer(),
                  Text(
                    tr('profile.title'),
                    style: TextStyle(
                      color: Colors.white,
                      fontSize: 18,
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                  const Spacer(),
                  if (Navigator.of(context).canPop()) const SizedBox(width: 48),
                  IconButton(
                    onPressed: _load,
                    icon: const Icon(
                      Icons.refresh_rounded,
                      color: Colors.white70,
                      size: 22,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 20),
              EditableAvatar(
                initials: initials,
                photoUrl: _profile?.profilePhotoUrl,
                uploadPath: '/customer/profile/photo',
                onUploaded: (_) => _load(),
              ),
              const SizedBox(height: 14),
              Text(
                displayName,
                style: const TextStyle(
                  color: Colors.white,
                  fontSize: 20,
                  fontWeight: FontWeight.w700,
                ),
              ),
              if (phone.isNotEmpty) ...[
                const SizedBox(height: 6),
                Text(
                  phone,
                  style: const TextStyle(color: Colors.white60, fontSize: 12),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildAccountSection(
    String firstName,
    String lastName,
    String email,
    String phone,
    int? age,
  ) {
    return _sectionCard(
      title: tr('profile.account'),
      children: [
        _infoTile(
          Icons.badge_rounded,
          tr('profile.firstName'),
          firstName.isNotEmpty ? firstName : '—',
        ),
        _infoTile(
          Icons.badge_rounded,
          tr('profile.lastName'),
          lastName.isNotEmpty ? lastName : '—',
        ),
        _infoTile(
          Icons.email_rounded,
          tr('profile.email'),
          email.isNotEmpty ? email : '—',
        ),
        _infoTile(
          Icons.phone_rounded,
          tr('profile.phone'),
          phone.isNotEmpty ? phone : '—',
        ),
        _infoTile(Icons.cake_rounded, 'Age', age != null ? '$age' : '—'),
        _infoTile(
          Icons.work_outline_rounded,
          'What you do',
          ShopperOptions.occupationLabel(_profile?.occupation),
        ),
      ],
    );
  }

  /// Where they shop, what they use SpazaSure for and the updates they want.
  Widget _buildAboutSection() {
    final p = _profile;
    final area = [
      p?.suburb,
      p?.city,
      p?.province,
    ].where((v) => v != null && v.trim().isNotEmpty).join(', ');
    Widget chips(List<String> values, String empty) => Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
      child: values.isEmpty
          ? Text(empty, style: TextStyle(color: AppColors.textHint))
          : Wrap(
              spacing: 8,
              runSpacing: 8,
              children: values
                  .map(
                    (v) => Chip(
                      label: Text(v),
                      backgroundColor: AppColors.primary.withValues(
                        alpha: 0.08,
                      ),
                    ),
                  )
                  .toList(),
            ),
    );
    return _sectionCard(
      title: 'About you',
      subtitle: 'Tap the pencil at the top to change any of this.',
      children: [
        if ((p?.preferredName ?? '').trim().isNotEmpty)
          _infoTile(
            Icons.waving_hand_rounded,
            'We call you',
            p!.preferredName!.trim(),
          ),
        _infoTile(
          Icons.place_rounded,
          'Where you shop',
          area.isNotEmpty ? area : '—',
        ),
        _infoTile(
          Icons.near_me_rounded,
          'Nearby shops and deals',
          p?.nearbyRecommendationsEnabled == true ? 'On' : 'Off',
        ),
        _infoTile(
          Icons.sms_outlined,
          'SMS news and offers',
          p?.marketingOptIn == true ? 'On' : 'Off (change under Notifications)',
        ),
        const Padding(
          padding: EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: Text(
            'What you use SpazaSure for',
            style: TextStyle(fontWeight: FontWeight.w700),
          ),
        ),
        chips(p?.interests ?? const [], 'Nothing chosen yet'),
        const Padding(
          padding: EdgeInsets.fromLTRB(16, 4, 16, 0),
          child: Text(
            'Updates you want',
            style: TextStyle(fontWeight: FontWeight.w700),
          ),
        ),
        chips(p?.notificationPreferences ?? const [], 'Nothing chosen yet'),
      ],
    );
  }

  Widget _buildAllergiesSection(List<String> allergies) {
    return _sectionCard(
      title: tr('profile.allergies'),
      subtitle:
          'Every product you scan is checked against these automatically.',
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
          child: allergies.isEmpty
              ? Text(
                  tr('profile.noAllergies'),
                  style: TextStyle(color: AppColors.textHint),
                )
              : Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: allergies
                      .map(
                        (a) => Chip(
                          label: Text(a),
                          backgroundColor: AppColors.primary.withValues(
                            alpha: 0.12,
                          ),
                        ),
                      )
                      .toList(),
                ),
        ),
      ],
    );
  }

  Widget _buildMenuSection() {
    return _sectionCard(
      title: tr('profile.activity'),
      children: [
        ListTile(
          leading: const Icon(Icons.settings_rounded, color: AppColors.primary),
          title: const Text('Settings'),
          subtitle: const Text(
            'Account, notifications, privacy, data and support',
          ),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute(builder: (_) => const SettingsScreen()),
          ),
        ),
        ListTile(
          leading: const Icon(
            Icons.workspace_premium_rounded,
            color: AppColors.primary,
          ),
          title: Text(tr('profile.membership')),
          subtitle: Text(tr('profile.membershipSub')),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute(
              builder: (_) => const CustomerSubscriptionScreen(),
            ),
          ),
        ),
        ListTile(
          leading: const Icon(
            Icons.credit_card_rounded,
            color: AppColors.primary,
          ),
          title: Text(tr('shop.billing')),
          subtitle: Text(tr('profile.billingSub')),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.pushNamed(context, '/billing'),
        ),
        ListTile(
          leading: const Icon(
            Icons.lock_reset_rounded,
            color: AppColors.primary,
          ),
          title: const Text('Change password'),
          subtitle: const Text('Choose a new password for signing in'),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute(builder: (_) => const ChangePasswordScreen()),
          ),
        ),
        ListTile(
          leading: const Icon(Icons.history_rounded, color: AppColors.primary),
          title: Text(tr('profile.scanHistory')),
          subtitle: Text(tr('profile.scanHistorySub')),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => PlusGate.open(
            context,
            feature: tr('profile.scanHistory'),
            builder: (_) => const CustomerScanHistoryScreen(),
          ),
        ),
        ListTile(
          leading: const Icon(Icons.redeem_rounded, color: AppColors.primary),
          title: Text(tr('home.rewards')),
          subtitle: Text(tr('profile.rewardsSub')),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => PlusGate.open(
            context,
            feature: tr('home.rewards'),
            builder: (_) => const CustomerRewardsScreen(),
          ),
        ),
        ListTile(
          leading: const Icon(Icons.school_rounded, color: AppColors.primary),
          title: const Text('Student account'),
          subtitle: const Text('Deliveries to your res, from a lower minimum'),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.push(
            context,
            MaterialPageRoute(builder: (_) => const StudentScreen()),
          ),
        ),
        ListTile(
          leading: const Icon(
            Icons.vibration_rounded,
            color: AppColors.primary,
          ),
          title: Text(tr('shop.alerts')),
          subtitle: Text(tr('shop.alertsSub')),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => Navigator.pushNamed(context, '/notification-settings'),
        ),
        // Also saved as the customer's preferred language, so it follows them to a new phone
        LanguagePickerTile(
          onChanged: (code) => CustomerProfileService.updateProfile(
            preferredLanguage: AppLanguage.supported[code],
          ).catchError((_) {}),
        ),
      ],
    );
  }

  Widget _buildLogoutButton() {
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 8, 20, 0),
      child: SizedBox(
        width: double.infinity,
        child: OutlinedButton.icon(
          onPressed: () async {
            await context.read<AuthProvider>().logout();
            if (!mounted) return;
            Navigator.pushNamedAndRemoveUntil(context, '/login', (r) => false);
          },
          icon: const Icon(Icons.logout_rounded),
          label: Text(tr('profile.signOut')),
          style: OutlinedButton.styleFrom(
            foregroundColor: AppColors.error,
            side: const BorderSide(color: AppColors.error),
          ),
        ),
      ),
    );
  }

  Widget _sectionCard({
    required String title,
    String? subtitle,
    required List<Widget> children,
  }) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(20, 16, 20, 0),
      child: Container(
        decoration: BoxDecoration(
          color: Colors.white,
          borderRadius: BorderRadius.circular(20),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 16, 16, 4),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(title, style: AppTextStyles.subtitle),
                  if (subtitle != null) ...[
                    const SizedBox(height: 4),
                    Text(
                      subtitle,
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.textSecondary,
                      ),
                    ),
                  ],
                ],
              ),
            ),
            ...children,
          ],
        ),
      ),
    );
  }

  Widget _infoTile(IconData icon, String label, String value) {
    return ListTile(
      leading: Icon(icon, color: AppColors.textSecondary),
      title: Text(
        label,
        style: AppTextStyles.caption.copyWith(color: AppColors.textSecondary),
      ),
      subtitle: Text(value, style: AppTextStyles.body),
    );
  }
}
