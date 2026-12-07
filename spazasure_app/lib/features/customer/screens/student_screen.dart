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
  bool _requestingDay = false;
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
          _howItWorks(),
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
                'Choose your campus and res, verify with your student card, then shop groceries and essentials for your residence delivery.',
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
    final min = _overview?.minOrderAmount ?? 500;
    final day = _student?.residence?.deliveryDayName;
    final perks = [
      (
        Icons.home_work_rounded,
        'Delivered to your res',
        'No street address needed: the driver comes to your residence.',
        false,
      ),
      (
        Icons.savings_rounded,
        'R${min.toStringAsFixed(0)} minimum per supplier',
        'Add at least R${min.toStringAsFixed(0)} of products from each supplier. Delivery is extra. Browse products and add them to your cart; ordering requires the monthly Bulk Buyer plan.',
        true,
      ),
      (
        Icons.event_available_rounded,
        day == null ? 'Delivery day' : 'Every $day',
        day == null
            ? 'See your scheduled day after verification, or request one if your residence has no schedule.'
            : 'Everyone in your res gets their order on the same day, so delivery stays cheap.',
        false,
      ),
      (
        Icons.groups_rounded,
        'Res deals',
        'Group up with your res for bigger discounts, from a single item. No plan needed.',
        false,
      ),
    ];
    return Column(
      children: perks
          .map(
            (p) => Card(
              child: ListTile(
                onTap: p.$4 ? _openStudentShop : null,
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

  Widget _howItWorks() => Card(
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text('How student ordering works', style: AppTextStyles.subtitle),
          const SizedBox(height: 10),
          for (final (index, text) in [
            'Choose your campus and residence, and enter your student number.',
            'Upload a clear photo of your student card. After verification and joining the Bulk Buyer plan, you can shop.',
            'Browse products, add what you need to your cart, and meet the R${(_overview?.minOrderAmount ?? 500).toStringAsFixed(0)} product minimum for each supplier.',
            'Your order joins your residence delivery run. Check the delivery date and order cut-off before checkout.',
          ].indexed)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  CircleAvatar(
                    radius: 11,
                    backgroundColor: AppColors.primary.withValues(alpha: 0.1),
                    child: Text(
                      '${index + 1}',
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.primary,
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(child: Text(text, style: AppTextStyles.bodySmall)),
                ],
              ),
            ),
        ],
      ),
    ),
  );

  Future<void> _openStudentShop() async {
    final student = _student;
    if (student?.approved != true) {
      setState(() => _editing = true);
      _toast(
        'Set up your campus and residence, then upload your student card to shop.',
      );
      return;
    }
    final residence = student!.residence;
    if (residence == null) {
      setState(() => _editing = true);
      _toast('Choose your residence before shopping.');
      return;
    }
    if (residence.deliveryDayName == null) {
      await _requestDeliveryDay(student);
      return;
    }
    await Navigator.push(
      context,
      MaterialPageRoute(builder: (_) => const BulkShopScreen()),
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
            else if (r.deliveryDayName == null)
              Text(
                s.deliveryDayRequest?.status == 'pending'
                    ? 'Your request for ${s.deliveryDayRequest!.preferredDayName} is awaiting review.'
                    : 'No delivery day is scheduled for ${r.name} yet.',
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
                r.nextDeliveryText!,
                style: AppTextStyles.h1.copyWith(fontSize: 26),
              ),
              const SizedBox(height: 4),
              Text(
                'Order by ${r.orderBy ?? 'the cut-off shown at checkout'}${s.room != null ? ' · ${s.room}' : ''}',
                style: AppTextStyles.body,
              ),
            ],
            const SizedBox(height: 16),
            Row(
              children: [
                if (r != null && r.deliveryDayName != null)
                  Expanded(
                    child: FilledButton.icon(
                      onPressed: _openStudentShop,
                      icon: const Icon(Icons.shopping_bag_rounded),
                      label: const Text('Browse products'),
                    ),
                  )
                else if (r != null && s.deliveryDayRequest?.status != 'pending')
                  Expanded(
                    child: FilledButton.icon(
                      onPressed: _requestingDay
                          ? null
                          : () => _requestDeliveryDay(s),
                      icon: const Icon(Icons.event_available_rounded),
                      label: Text(
                        _requestingDay ? 'Sending request…' : 'Request a day',
                      ),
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

  Future<void> _requestDeliveryDay(StudentInfo student) async {
    const days = [
      'Sunday',
      'Monday',
      'Tuesday',
      'Wednesday',
      'Thursday',
      'Friday',
      'Saturday',
    ];
    final preferredDay = await showDialog<int>(
      context: context,
      builder: (context) => SimpleDialog(
        title: const Text('Request a delivery day'),
        children: [
          for (var i = 0; i < days.length; i++)
            SimpleDialogOption(
              onPressed: () => Navigator.pop(context, i),
              child: Text(days[i]),
            ),
        ],
      ),
    );
    if (preferredDay == null) return;
    setState(() => _requestingDay = true);
    try {
      final response = await StudentService.requestDeliveryDay(preferredDay);
      if (!mounted) return;
      _toast(response['message']?.toString() ?? 'Request sent for review.');
      await _load();
    } catch (error) {
      if (mounted) _toast(error.toString(), error: true);
    } finally {
      if (mounted) setState(() => _requestingDay = false);
    }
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
                    '${r.name} · ${r.deliveryDayName == null ? 'delivery day not set' : 'delivers ${r.deliveryDayName}s'}',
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
      final request = s.deliveryDayRequest;
      if (request?.status == 'pending') {
        return Text(
          'Your request for ${request!.preferredDayName} is awaiting review.',
          style: AppTextStyles.body,
        );
      }
      if (request?.status == 'declined') {
        return Text(
          request!.reviewNote ??
              'Your delivery day request was declined. You can request another day.',
          style: AppTextStyles.body.copyWith(color: AppColors.error),
        );
      }
      if (request?.status == 'cancelled' &&
          s.residence?.deliveryDayName == null) {
        return Text(
          'Your previous delivery day request was closed. You can submit another request.',
          style: AppTextStyles.body,
        );
      }
      return Text(
        s.residence?.deliveryDayName == null
            ? "You're verified. Request a delivery day for your residence before ordering."
            : "You're verified. Your orders go to your residence.",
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
            s?.approved == true && r != null && r.deliveryDayName != null
                ? 'Next delivery to ${r.name}: ${r.nextDeliveryText}'
                : s?.approved == true && r != null
                ? 'Delivery day needed for ${r.name}'
                : 'Student? Get it delivered to your res',
            style: AppTextStyles.subtitle,
          ),
          subtitle: Text(
            s?.approved == true && r != null && r.deliveryDayName != null
                ? 'Order by ${r.orderBy ?? 'the cut-off shown at checkout'}'
                : s?.approved == true && r != null
                ? 'No day is scheduled yet. Tap to request one.'
                : s == null
                ? 'From R${overview.minOrderAmount.toStringAsFixed(0)} per supplier · delivered to your res'
                : 'Set up your campus and residence, then upload your student card',
          ),
          trailing: const Icon(Icons.chevron_right_rounded),
        ),
      ),
    );
  }
}
