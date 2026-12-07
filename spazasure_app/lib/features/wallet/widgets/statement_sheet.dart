import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/services/wallet_settings_service.dart';

/// A statement period the person can pick.
class StatementPeriod {
  final String label;
  final DateTime from;
  final DateTime to;
  const StatementPeriod(this.label, this.from, this.to);

  /// This month, last month, the last 3 months and the last 12 months, ending today.
  static List<StatementPeriod> presets(DateTime today) {
    final day = DateTime(today.year, today.month, today.day);
    final monthStart = DateTime(day.year, day.month);
    final lastMonthStart = DateTime(day.year, day.month - 1);
    return [
      StatementPeriod('This month', monthStart, day),
      StatementPeriod(
        'Last month',
        lastMonthStart,
        monthStart.subtract(const Duration(days: 1)),
      ),
      StatementPeriod(
        'Last 3 months',
        DateTime(day.year, day.month - 3, day.day + 1),
        day,
      ),
      StatementPeriod(
        'Last 12 months',
        DateTime(day.year - 1, day.month, day.day + 1),
        day,
      ),
    ];
  }
}

/// Opens a bottom sheet to download an account statement PDF (orders and wallet movements)
/// for a chosen period. The PDF opens in the phone's browser, where it can be saved or shared.
Future<void> showStatementSheet(
  BuildContext context, {
  String? summaryLabel,
  String? summaryValue,
}) {
  return showModalBottomSheet(
    context: context,
    backgroundColor: Colors.transparent,
    isScrollControlled: true,
    builder: (_) =>
        _StatementSheet(summaryLabel: summaryLabel, summaryValue: summaryValue),
  );
}

class _StatementSheet extends StatefulWidget {
  const _StatementSheet({this.summaryLabel, this.summaryValue});

  final String? summaryLabel;
  final String? summaryValue;

  @override
  State<_StatementSheet> createState() => _StatementSheetState();
}

class _StatementSheetState extends State<_StatementSheet> {
  late final List<StatementPeriod> _periods = StatementPeriod.presets(
    DateTime.now(),
  );
  late StatementPeriod _period = _periods.first;
  DateTimeRange? _custom;
  bool _opening = false;

  String _fmt(DateTime d) {
    const months = [
      'Jan',
      'Feb',
      'Mar',
      'Apr',
      'May',
      'Jun',
      'Jul',
      'Aug',
      'Sep',
      'Oct',
      'Nov',
      'Dec',
    ];
    return '${d.day} ${months[d.month - 1]} ${d.year}';
  }

  DateTime get _from => _custom?.start ?? _period.from;
  DateTime get _to => _custom?.end ?? _period.to;

  Future<void> _pickCustom() async {
    final now = DateTime.now();
    final range = await showDateRangePicker(
      context: context,
      firstDate: DateTime(now.year - 2, now.month, now.day + 1),
      lastDate: now,
      initialDateRange: DateTimeRange(start: _from, end: _to),
      helpText: 'Statement period',
    );
    if (range != null && mounted) setState(() => _custom = range);
  }

  Future<void> _download() async {
    setState(() => _opening = true);
    final messenger = ScaffoldMessenger.of(context);
    try {
      final url = await StatementService.link(_from, _to);
      final opened = await launchUrl(
        Uri.parse(url),
        mode: LaunchMode.externalApplication,
      );
      if (!opened) throw Exception('Could not open the statement.');
      if (mounted) Navigator.of(context).pop();
    } catch (e) {
      messenger.showSnackBar(
        SnackBar(content: Text('$e'.replaceFirst('Exception: ', ''))),
      );
    } finally {
      if (mounted) setState(() => _opening = false);
    }
  }

  @override
  Widget build(BuildContext context) {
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
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Center(
              child: Container(
                width: 40,
                height: 4,
                decoration: BoxDecoration(
                  color: AppColors.divider,
                  borderRadius: BorderRadius.circular(2),
                ),
              ),
            ),
            const SizedBox(height: 20),
            Row(
              children: [
                Container(
                  width: 40,
                  height: 40,
                  decoration: BoxDecoration(
                    color: AppColors.accent.withValues(alpha: 0.1),
                    borderRadius: BorderRadius.circular(12),
                  ),
                  child: Icon(
                    Icons.receipt_long_rounded,
                    color: AppColors.accent,
                  ),
                ),
                const SizedBox(width: 12),
                Text('Statements', style: AppTextStyles.h3),
              ],
            ),
            if (widget.summaryLabel != null) ...[
              const SizedBox(height: 16),
              Container(
                width: double.infinity,
                padding: const EdgeInsets.all(14),
                decoration: BoxDecoration(
                  color: const Color(0xFFF8F9FA),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Row(
                  children: [
                    Expanded(
                      child: Text(
                        widget.summaryLabel!,
                        style: AppTextStyles.bodySmall,
                      ),
                    ),
                    Text(
                      widget.summaryValue ?? '',
                      style: AppTextStyles.body.copyWith(
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                  ],
                ),
              ),
            ],
            const SizedBox(height: 18),
            Text(
              'Statement period',
              style: AppTextStyles.bodySmall.copyWith(
                fontWeight: FontWeight.w700,
              ),
            ),
            const SizedBox(height: 10),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final p in _periods)
                  ChoiceChip(
                    label: Text(p.label),
                    selected: _custom == null && _period == p,
                    onSelected: (_) => setState(() {
                      _custom = null;
                      _period = p;
                    }),
                  ),
                ChoiceChip(
                  avatar: const Icon(Icons.date_range, size: 16),
                  label: const Text('Choose dates'),
                  selected: _custom != null,
                  onSelected: (_) => _pickCustom(),
                ),
              ],
            ),
            const SizedBox(height: 12),
            Text(
              '${_fmt(_from)} to ${_fmt(_to)}',
              style: AppTextStyles.body.copyWith(fontWeight: FontWeight.w600),
            ),
            const SizedBox(height: 4),
            Text(
              'Every order you placed and every wallet movement, with your balance. '
              'The PDF opens in your browser, where you can save or share it.',
              style: AppTextStyles.caption,
            ),
            const SizedBox(height: 20),
            SizedBox(
              width: double.infinity,
              height: 50,
              child: FilledButton.icon(
                onPressed: _opening ? null : _download,
                style: FilledButton.styleFrom(
                  backgroundColor: AppColors.primary,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                  ),
                ),
                icon: _opening
                    ? const SizedBox(
                        width: 18,
                        height: 18,
                        child: CircularProgressIndicator(
                          strokeWidth: 2,
                          color: Colors.white,
                        ),
                      )
                    : const Icon(Icons.picture_as_pdf_outlined),
                label: Text(
                  _opening ? 'Preparing...' : 'Download PDF statement',
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
