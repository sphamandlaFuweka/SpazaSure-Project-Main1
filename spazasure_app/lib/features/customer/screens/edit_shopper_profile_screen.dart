import 'package:flutter/material.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/features/customer/screens/student_screen.dart';
import 'package:spazasure_app/features/customer/shopper_options.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/customer_profile_service.dart';

/// Everything a shopper can change about themselves, on one page: who they are, what they do,
/// where they shop, what they're interested in, what we tell them about, and allergies.
/// Returns true when saved.
class EditShopperProfileScreen extends StatefulWidget {
  final CustomerProfile profile;
  const EditShopperProfileScreen({super.key, required this.profile});

  @override
  State<EditShopperProfileScreen> createState() =>
      _EditShopperProfileScreenState();
}

class _EditShopperProfileScreenState extends State<EditShopperProfileScreen> {
  final _form = GlobalKey<FormState>();
  late final _first = TextEditingController(text: widget.profile.firstName);
  late final _last = TextEditingController(text: widget.profile.lastName);
  late final _preferred = TextEditingController(
    text: widget.profile.preferredName ?? '',
  );
  late final _email = TextEditingController(text: widget.profile.email);
  late final _age = TextEditingController(
    text: widget.profile.age?.toString() ?? '',
  );
  late final _city = TextEditingController(text: widget.profile.city ?? '');
  late final _suburb = TextEditingController(text: widget.profile.suburb ?? '');
  late final _otherAllergy = TextEditingController(
    text: widget.profile.allergies
        .where(
          (a) => !ShopperOptions.allergies
              .map((o) => o.toLowerCase())
              .contains(a.toLowerCase()),
        )
        .join(', '),
  );

  late String? _occupation = widget.profile.occupation;
  late String? _province =
      ShopperOptions.provinces.contains(widget.profile.province)
      ? widget.profile.province
      : null;
  late bool _nearby = widget.profile.nearbyRecommendationsEnabled;
  late final Set<String> _interests = widget.profile.interests.toSet();
  late final Set<String> _notifications = widget.profile.notificationPreferences
      .toSet();
  late final Set<String> _allergies = ShopperOptions.allergies
      .where(
        (o) => widget.profile.allergies.any(
          (a) => a.toLowerCase() == o.toLowerCase(),
        ),
      )
      .toSet();
  bool _saving = false;

  @override
  void dispose() {
    for (final c in [
      _first,
      _last,
      _preferred,
      _email,
      _age,
      _city,
      _suburb,
      _otherAllergy,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _save() async {
    if (!_form.currentState!.validate()) return;
    setState(() => _saving = true);
    final becameStudent =
        _occupation == 'student' && widget.profile.occupation != 'student';
    try {
      final allergies = {
        ..._allergies.map((a) => a.toLowerCase()),
        ..._otherAllergy.text
            .split(',')
            .map((a) => a.trim().toLowerCase())
            .where((a) => a.isNotEmpty),
      }.toList();
      await CustomerProfileService.updateProfile(
        firstName: _first.text.trim(),
        lastName: _last.text.trim(),
        preferredName: _preferred.text.trim(),
        email: _email.text.trim(),
        age: int.tryParse(_age.text.trim()),
        occupation: _occupation ?? '',
        province: _province,
        city: _city.text.trim(),
        suburb: _suburb.text.trim(),
        nearbyRecommendationsEnabled: _nearby,
        interests: _interests.toList(),
        notificationPreferences: _notifications.toList(),
        allergies: allergies,
      );
      if (!mounted) return;
      Navigator.pop(context, true);
      // Just told us they're a student: take them to the student setup
      if (becameStudent) {
        Navigator.push(
          context,
          MaterialPageRoute(builder: (_) => const StudentScreen()),
        );
      }
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            e is ApiException ? e.message : 'Could not save. Try again.',
          ),
          backgroundColor: AppColors.error,
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: const Text('Edit profile')),
    body: Form(
      key: _form,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(16, 12, 16, 100),
        children: [
          _section('About you', [
            _field(_first, 'First name', required: true, words: true),
            _field(_last, 'Last name', required: true, words: true),
            _field(
              _preferred,
              'What should we call you? (optional)',
              words: true,
            ),
            _field(
              _age,
              'Age (optional)',
              number: true,
              validator: (v) {
                final t = (v ?? '').trim();
                if (t.isEmpty) return null;
                final n = int.tryParse(t);
                return n == null || n < 13 || n > 120
                    ? 'Enter a valid age'
                    : null;
              },
            ),
            const SizedBox(height: 4),
            Text(
              'What do you do?',
              style: AppTextStyles.bodySmall.copyWith(
                fontWeight: FontWeight.w700,
              ),
            ),
            const SizedBox(height: 8),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: ShopperOptions.occupations
                  .map(
                    (o) => ChoiceChip(
                      avatar: Icon(o.icon, size: 18),
                      label: Text(o.label),
                      selected: _occupation == o.value,
                      onSelected: (on) =>
                          setState(() => _occupation = on ? o.value : null),
                    ),
                  )
                  .toList(),
            ),
            if (_occupation == 'student' &&
                widget.profile.occupation != 'student')
              Padding(
                padding: const EdgeInsets.only(top: 8),
                child: Text(
                  "After saving you'll add your residence and student card to unlock student perks.",
                  style: AppTextStyles.caption.copyWith(
                    color: AppColors.primary,
                  ),
                ),
              ),
          ]),
          _section('Contact', [
            _field(
              _email,
              'Email (optional)',
              email: true,
              validator: (v) {
                final t = (v ?? '').trim();
                if (t.isEmpty) return null;
                return RegExp(r'^[^@\s]+@[^@\s]+\.[^@\s]+$').hasMatch(t)
                    ? null
                    : 'Enter a valid email';
              },
            ),
            Text(
              'Your phone number is your login. To change it, contact SpazaSure support.',
              style: AppTextStyles.caption.copyWith(
                color: AppColors.textSecondary,
              ),
            ),
          ]),
          _section('Where you shop', [
            DropdownButtonFormField<String>(
              initialValue: _province,
              isExpanded: true,
              decoration: const InputDecoration(labelText: 'Province'),
              items: ShopperOptions.provinces
                  .map((p) => DropdownMenuItem(value: p, child: Text(p)))
                  .toList(),
              onChanged: (p) => setState(() => _province = p),
            ),
            const SizedBox(height: 12),
            _field(_city, 'City or town', words: true),
            _field(_suburb, 'Suburb or township', words: true),
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              value: _nearby,
              onChanged: (on) => setState(() => _nearby = on),
              title: const Text('Show me nearby shops and deals'),
              subtitle: const Text(
                'Uses your area to suggest spaza shops close to you',
              ),
            ),
          ]),
          _section('What you use SpazaSure for', [
            _chips(ShopperOptions.interests, _interests),
          ]),
          _section('Updates you want', [
            _chips(ShopperOptions.notifications, _notifications),
            const SizedBox(height: 8),
            Text(
              'SMS news and offers are switched on or off under Notifications.',
              style: AppTextStyles.caption.copyWith(
                color: AppColors.textSecondary,
              ),
            ),
          ]),
          _section('Food allergies', [
            Text(
              'Every product you scan is checked against these.',
              style: AppTextStyles.caption.copyWith(
                color: AppColors.textSecondary,
              ),
            ),
            const SizedBox(height: 8),
            _chips(ShopperOptions.allergies, _allergies),
            const SizedBox(height: 8),
            _field(_otherAllergy, 'Other allergies (separate with commas)'),
          ]),
        ],
      ),
    ),
    bottomNavigationBar: SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: FilledButton(
          onPressed: _saving ? null : _save,
          child: _saving
              ? const SizedBox(
                  width: 18,
                  height: 18,
                  child: CircularProgressIndicator(
                    strokeWidth: 2,
                    color: Colors.white,
                  ),
                )
              : const Text('Save changes'),
        ),
      ),
    ),
  );

  Widget _section(String title, List<Widget> children) => Card(
    margin: const EdgeInsets.only(bottom: 12),
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(title, style: AppTextStyles.subtitle),
          const SizedBox(height: 12),
          ...children,
        ],
      ),
    ),
  );

  Widget _field(
    TextEditingController controller,
    String label, {
    bool required = false,
    bool words = false,
    bool number = false,
    bool email = false,
    String? Function(String?)? validator,
  }) => Padding(
    padding: const EdgeInsets.only(bottom: 12),
    child: TextFormField(
      controller: controller,
      textCapitalization: words
          ? TextCapitalization.words
          : TextCapitalization.none,
      keyboardType: number
          ? TextInputType.number
          : email
          ? TextInputType.emailAddress
          : TextInputType.text,
      decoration: InputDecoration(labelText: label),
      validator:
          validator ??
          (required
              ? (v) => (v ?? '').trim().isEmpty
                    ? 'Enter your ${label.toLowerCase()}'
                    : null
              : null),
    ),
  );

  Widget _chips(List<String> options, Set<String> selected) => Wrap(
    spacing: 8,
    runSpacing: 8,
    children: options
        .map(
          (o) => FilterChip(
            label: Text(o),
            selected: selected.contains(o),
            onSelected: (on) =>
                setState(() => on ? selected.add(o) : selected.remove(o)),
          ),
        )
        .toList(),
  );
}
