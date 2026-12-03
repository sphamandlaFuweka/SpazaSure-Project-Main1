import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/features/customer/screens/bulk_shop_screen.dart';
import 'package:spazasure_app/features/customer/screens/res_deals_screen.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/student_service.dart';

/// Students: pick your campus and residence, upload your student card, and your orders are
/// delivered to your res on its delivery day, with a lower minimum order.
class StudentScreen extends StatefulWidget {
  const StudentScreen({super.key});

  @override
  State<StudentScreen> createState() => _StudentScreenState();
}

class _StudentScreenState extends State<StudentScreen> {
  StudentOverview? _overview;
  String? _error;
  bool _saving = false;
  bool _uploading = false;
  bool _editing = false;

  String? _campus;
  List<StudentResidence> _residences = [];
  String? _residenceId;
  final _room = TextEditingController();
  final _number = TextEditingController();

  StudentInfo? get _student => _overview?.student;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _room.dispose();
    _number.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    try {
      final overview = await StudentService.get();
      if (!mounted) return;
      setState(() {
        _overview = overview;
        _error = null;
        final s = overview.student;
        if (s != null && _campus == null) {
          _campus = s.campus;
          _residenceId = s.residence?.id;
          _room.text = s.room ?? '';
          _number.text = s.studentNumber;
        }
      });
      if (_campus != null) await _loadResidences(_campus!);
    } catch (e) {
      if (mounted) {
        setState(
          () => _error = e is ApiException
              ? e.message
              : 'Could not load. Pull down to try again.',
        );
      }
    }
  }

  Future<void> _loadResidences(String campus) async {
    try {
      final list = await StudentService.residences(campus);
      if (!mounted) return;
      setState(() {
        _residences = list;
        if (!list.any((r) => r.id == _residenceId)) _residenceId = null;
      });
    } catch (_) {}
  }

  void _toast(String text, {bool error = false}) =>
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(text),
          backgroundColor: error ? AppColors.error : null,
        ),
      );

  Future<void> _save() async {
    if (_campus == null) return _toast('Choose your campus', error: true);
    if (_number.text.trim().length < 3) {
      return _toast('Enter your student number', error: true);
    }
    if (_residenceId == null) {
      return _toast('Choose your residence', error: true);
    }
    setState(() => _saving = true);
    try {
      await StudentService.save(
        campus: _campus!,
        studentNumber: _number.text.trim(),
        residenceId: _residenceId,
        room: _room.text.trim().isEmpty ? null : _room.text.trim(),
      );
      _editing = false;
      await _load();
      if (mounted) {
        _toast(
          _student?.hasCard == true
              ? 'Saved'
              : 'Saved. Now upload your student card.',
        );
      }
    } catch (e) {
      if (mounted) {
        _toast(
          e is ApiException ? e.message : 'Could not save. Try again.',
          error: true,
        );
      }
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _uploadCard() async {
    final picked = await FilePicker.platform.pickFiles(
      type: FileType.custom,
      allowedExtensions: ['jpg', 'jpeg', 'png', 'webp', 'pdf'],
      withData: true,
    );
    final file = picked?.files.firstOrNull;
    if (file?.bytes == null) return;
    if (file!.size > 10 * 1024 * 1024) {
      return _toast('That file is over 10MB', error: true);
    }
    setState(() => _uploading = true);
    try {
      await StudentService.uploadCard(file.bytes!, file.name);
      await _load();
      if (mounted) {
        _toast('Got it! Checking your card, usually under a minute.');
      }
    } catch (e) {
      if (mounted) {
        _toast(
          e is ApiException ? e.message : 'Upload failed. Try again.',
          error: true,
        );
      }
    } finally {
      if (mounted) setState(() => _uploading = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: const Text('Students')),
    body: RefreshIndicator(
      onRefresh: _load,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(20, 16, 20, 40),
        children: [
          _hero(),
          const SizedBox(height: 16),
          if (_overview == null && _error == null)
            const Padding(
              padding: EdgeInsets.all(32),
              child: Center(child: CircularProgressIndicator()),
            ),
          if (_error != null)
            Text(
              _error!,
              style: AppTextStyles.body.copyWith(color: AppColors.error),
            ),
          if (_overview != null) ...[
            if (_student?.approved == true && !_editing) ...[
              _nextDelivery(_student!),
              const SizedBox(height: 16),
              _perks(),
            ] else ...[
              _perks(),
              const SizedBox(height: 20),
              _step(
                1,
                'Your campus and res',
                done: _student != null && !_editing,
                child: _detailsForm(),
              ),
              _step(
                2,
                'Your student card',
                done: _student?.hasCard == true && _student?.rejected != true,
                child: _cardStep(),
              ),
              _step(
                3,
                'Verified',
                done: _student?.approved == true,
                child: _statusText(),
              ),
            ],
          ],
        ],
      ),
    ),
  );

  Widget _hero() => Container(
    padding: const EdgeInsets.all(20),
    decoration: BoxDecoration(
      borderRadius: BorderRadius.circular(24),
      gradient: const LinearGradient(
        begin: Alignment.topLeft,
        end: Alignment.bottomRight,
        colors: [AppColors.primary, AppColors.secondary],
      ),
    ),
    child: Row(
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text.rich(
                TextSpan(
                  text: 'Res life, ',
                  children: [
                    TextSpan(
                      text: 'sorted.',
                      style: TextStyle(color: AppColors.accent),
                    ),
                  ],
                ),
                style: AppTextStyles.h1.copyWith(
                  color: Colors.white,
                  fontSize: 24,
                ),
              ),
              const SizedBox(height: 8),
              Text(
                'Groceries, toiletries and snacks delivered to your res. Order with your friends and it all arrives together.',
                style: AppTextStyles.body.copyWith(
                  color: Colors.white.withValues(alpha: 0.85),
                ),
              ),
            ],
          ),
        ),
        const SizedBox(width: 12),
        const Icon(Icons.school_rounded, color: Colors.white, size: 56),
      ],
    ),
  );

  Widget _perks() {
    final min = _overview?.minOrderAmount ?? 150;
    final day = _student?.residence?.deliveryDayName;
    final perks = [
      (
        Icons.home_work_rounded,
        'Delivered to your res',
        'No street address needed: the driver comes to your residence.',
      ),
      (
        Icons.savings_rounded,
        'Order from R${min.toStringAsFixed(0)}',
        'A much lower minimum than other bulk orders, just for students. Ordering uses the monthly Bulk Buyer plan.',
      ),
      (
        Icons.event_available_rounded,
        day == null ? 'A set delivery day' : 'Every $day',
        'Everyone in your res gets their order on the same day, so delivery stays cheap.',
      ),
      (
        Icons.groups_rounded,
        'Res deals',
        'Group up with your res for bigger discounts, from a single item. No plan needed.',
      ),
    ];
    return Column(
      children: perks
          .map(
            (p) => Card(
              child: ListTile(
                leading: CircleAvatar(
                  backgroundColor: AppColors.primary.withValues(alpha: 0.1),
                  child: Icon(p.$1, color: AppColors.primary),
                ),
                title: Text(p.$2, style: AppTextStyles.subtitle),
                subtitle: Text(p.$3),
              ),
            ),
          )
          .toList(),
    );
  }

  Widget _nextDelivery(StudentInfo s) {
    final r = s.residence;
    return Card(
      color: AppColors.success.withValues(alpha: 0.08),
      child: Padding(
        padding: const EdgeInsets.all(18),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(Icons.verified_rounded, color: AppColors.success),
                const SizedBox(width: 8),
                Text(
                  'Verified student · ${s.campus}',
                  style: AppTextStyles.bodySmall.copyWith(
                    fontWeight: FontWeight.w700,
                  ),
                ),
              ],
            ),
            const SizedBox(height: 14),
            if (r == null)
              Text(
                'Choose your residence so we know where to deliver.',
                style: AppTextStyles.body,
              )
            else ...[
              Text(
                'Next delivery to ${r.name}',
                style: AppTextStyles.caption.copyWith(
                  color: AppColors.textSecondary,
                ),
              ),
              const SizedBox(height: 4),
              Text(
                r.nextDeliveryText,
                style: AppTextStyles.h1.copyWith(fontSize: 26),
              ),
              const SizedBox(height: 4),
              Text(
                'Order by ${r.orderBy}${s.room != null ? ' · ${s.room}' : ''}',
                style: AppTextStyles.body,
              ),
            ],
            const SizedBox(height: 16),
            Row(
              children: [
                Expanded(
                  child: FilledButton.icon(
                    onPressed: () => Navigator.push(
                      context,
                      MaterialPageRoute(builder: (_) => const BulkShopScreen()),
                    ),
                    icon: const Icon(Icons.shopping_bag_rounded),
                    label: const Text('Shop now'),
                  ),
                ),
                const SizedBox(width: 8),
                TextButton(
                  onPressed: () => setState(() => _editing = true),
                  child: const Text('Change res'),
                ),
              ],
            ),
            if (r != null) ...[
              const SizedBox(height: 8),
              OutlinedButton.icon(
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute(
                    builder: (_) => ResDealsScreen(residenceName: r.name),
                  ),
                ),
                icon: const Icon(Icons.local_offer_rounded),
                label: Text('${r.name} deals'),
              ),
            ],
          ],
        ),
      ),
    );
  }

  Widget _step(
    int n,
    String title, {
    required bool done,
    required Widget child,
  }) => Card(
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              CircleAvatar(
                radius: 14,
                backgroundColor: done ? AppColors.success : AppColors.primary,
                child: done
                    ? const Icon(
                        Icons.check_rounded,
                        size: 16,
                        color: Colors.white,
                      )
                    : Text(
                        '$n',
                        style: const TextStyle(
                          color: Colors.white,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
              ),
              const SizedBox(width: 10),
              Text(title, style: AppTextStyles.subtitle),
            ],
          ),
          const SizedBox(height: 12),
          child,
        ],
      ),
    ),
  );

  Widget _detailsForm() {
    final campuses = _overview?.campuses ?? const <String>[];
    if (campuses.isEmpty) {
      return Text(
        "SpazaSure isn't delivering to residences yet. We're adding campuses soon. Check back, or ask your res committee to get in touch with SpazaSure.",
        style: AppTextStyles.body,
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        DropdownButtonFormField<String>(
          initialValue: campuses.contains(_campus) ? _campus : null,
          isExpanded: true,
          decoration: const InputDecoration(labelText: 'Campus'),
          items: campuses
              .map(
                (c) => DropdownMenuItem(
                  value: c,
                  child: Text(c, overflow: TextOverflow.ellipsis),
                ),
              )
              .toList(),
          onChanged: (c) {
            if (c == null) return;
            setState(() {
              _campus = c;
              _residenceId = null;
              _residences = [];
            });
            _loadResidences(c);
          },
        ),
        const SizedBox(height: 12),
        DropdownButtonFormField<String>(
          initialValue: _residences.any((r) => r.id == _residenceId)
              ? _residenceId
              : null,
          isExpanded: true,
          decoration: InputDecoration(
            labelText: 'Residence',
            helperText: _campus == null
                ? 'Choose your campus first'
                : "Not listed? We don't deliver there yet.",
          ),
          items: _residences
              .map(
                (r) => DropdownMenuItem(
                  value: r.id,
                  child: Text(
                    '${r.name} · delivers ${r.deliveryDayName}s',
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
              )
              .toList(),
          onChanged: (id) => setState(() => _residenceId = id),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _room,
          decoration: const InputDecoration(
            labelText: 'Room or block (optional)',
            hintText: 'e.g. Block C, room 12',
          ),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _number,
          decoration: const InputDecoration(labelText: 'Student number'),
        ),
        const SizedBox(height: 16),
        FilledButton(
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
              : const Text('Save'),
        ),
      ],
    );
  }

  Widget _cardStep() {
    final s = _student;
    if (s == null) {
      return Text(
        'Save your campus and residence first.',
        style: AppTextStyles.caption,
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          'A clear photo of the front of your student card. We check your name and student number, usually in under a minute.',
          style: AppTextStyles.bodySmall,
        ),
        const SizedBox(height: 12),
        OutlinedButton.icon(
          onPressed: _uploading ? null : _uploadCard,
          icon: _uploading
              ? const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Icon(Icons.badge_outlined),
          label: Text(s.hasCard ? 'Upload a new card' : 'Upload student card'),
        ),
      ],
    );
  }

  Widget _statusText() {
    final s = _student;
    if (s == null || !s.hasCard) {
      return Text(
        'After your card is checked, your orders go to your res.',
        style: AppTextStyles.caption,
      );
    }
    if (s.approved) {
      return Text(
        "You're verified. Your orders go to your residence.",
        style: AppTextStyles.body.copyWith(color: AppColors.success),
      );
    }
    if (s.checking) {
      return Row(
        children: [
          const SizedBox(
            width: 16,
            height: 16,
            child: CircularProgressIndicator(strokeWidth: 2),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Text('Checking your card…', style: AppTextStyles.body),
          ),
          TextButton(onPressed: _load, child: const Text('Refresh')),
        ],
      );
    }
    if (s.rejected) {
      return Text(
        s.reviewNote ??
            s.checkSummary ??
            "Your card wasn't accepted. Upload a clear, current card.",
        style: AppTextStyles.body.copyWith(color: AppColors.error),
      );
    }
    return Text(
      'SpazaSure is checking your card by hand. You will get a notification once you are verified, usually within a day.',
      style: AppTextStyles.body,
    );
  }
}

/// On the shopper home screen: a verified student's next residence delivery, or an invite to
/// join as a student. Stays hidden if it can't load, so it never gets in the way.
class StudentHomeCard extends StatefulWidget {
  const StudentHomeCard({super.key});

  @override
  State<StudentHomeCard> createState() => _StudentHomeCardState();
}

class _StudentHomeCardState extends State<StudentHomeCard> {
  StudentOverview? _overview;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final overview = await StudentService.get();
      if (mounted) setState(() => _overview = overview);
    } catch (_) {}
  }

  Future<void> _open() async {
    await Navigator.push(
      context,
      MaterialPageRoute(builder: (_) => const StudentScreen()),
    );
    _load();
  }

  @override
  Widget build(BuildContext context) {
    final overview = _overview;
    if (overview == null) return const SizedBox.shrink();
    final s = overview.student;
    final r = s?.residence;
    final verified = s?.approved == true && r != null;
    // Nothing to offer where SpazaSure doesn't deliver to residences yet
    if (!verified && overview.campuses.isEmpty) return const SizedBox.shrink();

    return Padding(
      padding: const EdgeInsets.only(top: 16),
      child: Card(
        color: verified
            ? AppColors.success.withValues(alpha: 0.08)
            : AppColors.accent.withValues(alpha: 0.15),
        child: ListTile(
          onTap: _open,
          contentPadding: const EdgeInsets.all(16),
          leading: Icon(
            verified ? Icons.local_shipping_rounded : Icons.school_rounded,
            color: verified ? AppColors.success : AppColors.primary,
            size: 32,
          ),
          title: Text(
            verified
                ? 'Next delivery to ${r.name}: ${r.nextDeliveryText}'
                : 'Student? Get it delivered to your res',
            style: AppTextStyles.subtitle,
          ),
          subtitle: Text(
            verified
                ? 'Order by ${r.orderBy}'
                : s == null
                ? 'Orders from R${overview.minOrderAmount.toStringAsFixed(0)}, delivered on your res day'
                : 'Finish setting up your student account',
          ),
          trailing: const Icon(Icons.chevron_right_rounded),
        ),
      ),
    );
  }
}
