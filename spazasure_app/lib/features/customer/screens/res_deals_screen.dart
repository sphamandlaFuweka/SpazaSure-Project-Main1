import 'package:flutter/material.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/features/profile/screens/onboarding_fee_checkout_screen.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/group_buy_service.dart';
import 'package:url_launcher/url_launcher.dart';

/// Res deals: group buys for the students of one residence. The more of the res joins, the sooner
/// the deal goes through; everything arrives with the residence's next delivery.
class ResDealsScreen extends StatefulWidget {
  final String residenceName;
  const ResDealsScreen({super.key, required this.residenceName});

  @override
  State<ResDealsScreen> createState() => _ResDealsScreenState();
}

class _ResDealsScreenState extends State<ResDealsScreen> {
  List<GroupBuy>? _open;
  List<GroupBuy> _mine = [];
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final results = await Future.wait([
        GroupBuyService.getGroupBuys('other', student: true),
        GroupBuyService.getGroupBuys('my', student: true),
      ]);
      if (!mounted) return;
      setState(() {
        _open = results[0];
        _mine = results[1];
        _error = null;
      });
    } catch (e) {
      if (mounted) {
        setState(
          () => _error = e is ApiException
              ? e.message
              : 'Could not load res deals.',
        );
      }
    }
  }

  Future<void> _openDeal(GroupBuy deal) async {
    final joined = await Navigator.push<bool>(
      context,
      MaterialPageRoute(
        builder: (_) =>
            ResDealScreen(deal: deal, residenceName: widget.residenceName),
      ),
    );
    if (joined == true) _load();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: AppColors.background,
    appBar: BrandAppBar(title: Text('${widget.residenceName} deals')),
    body: RefreshIndicator(
      onRefresh: _load,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(20, 16, 20, 40),
        children: [
          Text(
            'Group up with your res: when enough students join, everyone gets the discount. Buy as little as one item.',
            style: AppTextStyles.body,
          ),
          const SizedBox(height: 16),
          if (_error != null)
            Text(
              _error!,
              style: AppTextStyles.body.copyWith(color: AppColors.error),
            ),
          if (_open == null && _error == null)
            const Padding(
              padding: EdgeInsets.all(32),
              child: Center(child: CircularProgressIndicator()),
            ),
          if (_mine.isNotEmpty) ...[
            Text("You're in", style: AppTextStyles.h3),
            const SizedBox(height: 8),
            ..._mine.map((d) => _dealCard(d, joined: true)),
            const SizedBox(height: 16),
          ],
          if (_open != null) ...[
            Text('Open deals', style: AppTextStyles.h3),
            const SizedBox(height: 8),
            if (_open!.isEmpty)
              Card(
                child: ListTile(
                  leading: const Icon(
                    Icons.local_offer_outlined,
                    color: AppColors.primary,
                  ),
                  title: const Text('No open deals right now'),
                  subtitle: const Text(
                    "We'll let you know when a new deal opens for your res.",
                  ),
                ),
              ),
            ..._open!.map((d) => _dealCard(d)),
          ],
        ],
      ),
    ),
  );

  Widget _dealCard(GroupBuy d, {bool joined = false}) {
    final best = d.products.isEmpty
        ? 0
        : d.products.map((p) => p.discountPct).reduce((a, b) => a > b ? a : b);
    final needed = (d.minShops - d.participantCount).clamp(0, 1 << 30);
    return Card(
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: () => _openDeal(d),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            if (d.bannerImageUrl != null)
              Image.network(
                d.bannerImageUrl!,
                height: 120,
                fit: BoxFit.cover,
                errorBuilder: (_, __, ___) => const SizedBox.shrink(),
              ),
            Padding(
              padding: const EdgeInsets.all(14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Expanded(
                        child: Text(d.title, style: AppTextStyles.subtitle),
                      ),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 4,
                        ),
                        decoration: BoxDecoration(
                          color: AppColors.accent,
                          borderRadius: BorderRadius.circular(8),
                        ),
                        child: Text(
                          'up to $best% off',
                          style: AppTextStyles.caption.copyWith(
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 4),
                  Text(
                    d.supplierName,
                    style: AppTextStyles.caption.copyWith(
                      color: AppColors.textSecondary,
                    ),
                  ),
                  const SizedBox(height: 10),
                  Row(
                    children: [
                      const Icon(
                        Icons.groups_rounded,
                        size: 18,
                        color: AppColors.primary,
                      ),
                      const SizedBox(width: 6),
                      Expanded(
                        child: Text(
                          joined
                              ? "You're in · ${d.participantCount} students joined"
                              : needed > 0
                              ? '${d.participantCount} joined · $needed more needed'
                              : '${d.participantCount} joined · deal is on!',
                          style: AppTextStyles.bodySmall.copyWith(
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// One res deal: choose how many of each product, then join and pay.
class ResDealScreen extends StatefulWidget {
  final GroupBuy deal;
  final String residenceName;
  const ResDealScreen({
    super.key,
    required this.deal,
    required this.residenceName,
  });

  @override
  State<ResDealScreen> createState() => _ResDealScreenState();
}

class _ResDealScreenState extends State<ResDealScreen> {
  late GroupBuy _deal = widget.deal;
  final Map<String, int> _qty = {};
  GroupBuyQuote? _quote;
  bool _busy = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    GroupBuyService.getGroupBuy(_deal.id, student: true)
        .then((d) {
          if (mounted) setState(() => _deal = d);
        })
        .catchError((_) {});
  }

  List<Map<String, dynamic>> get _items => _qty.entries
      .where((e) => e.value > 0)
      .map((e) => {'groupBuyProductId': e.key, 'quantity': e.value})
      .toList();

  Future<void> _requote() async {
    if (_items.isEmpty) return setState(() => _quote = null);
    try {
      final quote = await GroupBuyService.quote(
        _deal.id,
        _items,
        student: true,
      );
      if (mounted) {
        setState(() {
          _quote = quote;
          _error = null;
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _quote = null;
          _error = e is ApiException ? e.message : 'Could not price this.';
        });
      }
    }
  }

  void _change(GroupBuyProduct p, int delta) {
    final next = ((_qty[p.id] ?? 0) + delta).clamp(0, p.remaining);
    setState(() => _qty[p.id] = next);
    _requote();
  }

  Future<void> _join() async {
    final quote = _quote;
    if (quote == null) return;
    setState(() => _busy = true);
    try {
      // A balance from a refunded res deal pays first; otherwise card
      final method = quote.walletBalance >= quote.total ? 'wallet' : 'paystack';
      final result = await GroupBuyService.join(
        _deal.id,
        _items,
        method,
        student: true,
      );
      if (!mounted) return;
      if (result.checkoutUrl != null) {
        await Navigator.push<bool>(
          context,
          MaterialPageRoute(
            builder: (_) => OnboardingFeeCheckoutScreen(
              checkoutUrl: result.checkoutUrl!,
              title: 'Pay for res deal',
            ),
          ),
        );
        var status = 'pending';
        for (var i = 0; i < 5 && status == 'pending'; i++) {
          status = await GroupBuyService.confirmPayment(
            _deal.id,
            student: true,
          );
          if (status == 'pending') {
            await Future.delayed(const Duration(seconds: 2));
          }
        }
        if (!mounted) return;
        if (status == 'pending') {
          setState(
            () => _error =
                "We haven't seen your payment yet. If you paid, you'll be added in a minute.",
          );
          return;
        }
      }
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text(
            "You're in! Share it with your res so the deal goes through.",
          ),
        ),
      );
      Navigator.pop(context, true);
    } catch (e) {
      if (mounted) {
        setState(
          () => _error = e is ApiException
              ? e.message
              : 'Could not join. Try again.',
        );
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _share() async {
    final best = _deal.products.isEmpty
        ? 0
        : _deal.products
              .map((p) => p.discountPct)
              .reduce((a, b) => a > b ? a : b);
    final text =
        '${widget.residenceName} deal on SpazaSure: ${_deal.title}, up to $best% off. '
        'The more of us join, the sooner it\'s on. Open SpazaSure > Students > Res deals to join.';
    await launchUrl(
      Uri.parse('https://wa.me/?text=${Uri.encodeComponent(text)}'),
      mode: LaunchMode.externalApplication,
    );
  }

  @override
  Widget build(BuildContext context) {
    final needed = (_deal.minShops - _deal.participantCount).clamp(0, 1 << 30);
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(
        title: Text(_deal.title),
        actions: [
          IconButton(
            tooltip: 'Share on WhatsApp',
            onPressed: _share,
            icon: const Icon(Icons.share_rounded),
          ),
        ],
      ),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(20, 16, 20, 120),
        children: [
          if (_deal.description.isNotEmpty) ...[
            Text(_deal.description, style: AppTextStyles.body),
            const SizedBox(height: 12),
          ],
          Card(
            color: AppColors.primary.withValues(alpha: 0.06),
            child: ListTile(
              leading: const Icon(
                Icons.groups_rounded,
                color: AppColors.primary,
              ),
              title: Text(
                needed > 0
                    ? '$needed more students needed'
                    : 'Enough students joined: the deal is on!',
              ),
              subtitle: Text(
                '${_deal.participantCount} joined so far. Delivered to ${widget.residenceName} with your next res delivery.',
              ),
            ),
          ),
          const SizedBox(height: 12),
          ..._deal.products.map(
            (p) => Card(
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(p.productName, style: AppTextStyles.subtitle),
                          const SizedBox(height: 4),
                          Text(
                            'R${p.discountPrice.toStringAsFixed(2)} each · ${p.discountPct}% off',
                            style: AppTextStyles.bodySmall.copyWith(
                              color: AppColors.success,
                              fontWeight: FontWeight.w700,
                            ),
                          ),
                          const SizedBox(height: 6),
                          LinearProgressIndicator(
                            value: (p.progress / 100).clamp(0, 1).toDouble(),
                            minHeight: 6,
                            borderRadius: BorderRadius.circular(3),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            '${p.currentQty} of ${p.targetQty} bought',
                            style: AppTextStyles.caption,
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(width: 8),
                    IconButton(
                      onPressed: (_qty[p.id] ?? 0) > 0
                          ? () => _change(p, -1)
                          : null,
                      icon: const Icon(Icons.remove_circle_outline),
                    ),
                    Text('${_qty[p.id] ?? 0}', style: AppTextStyles.subtitle),
                    IconButton(
                      onPressed: (_qty[p.id] ?? 0) < p.remaining
                          ? () => _change(p, 1)
                          : null,
                      icon: const Icon(Icons.add_circle_outline),
                    ),
                  ],
                ),
              ),
            ),
          ),
          if (_error != null) ...[
            const SizedBox(height: 8),
            Text(
              _error!,
              style: AppTextStyles.body.copyWith(color: AppColors.error),
            ),
          ],
        ],
      ),
      bottomNavigationBar: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: FilledButton(
            onPressed: _quote == null || _busy ? null : _join,
            child: _busy
                ? const SizedBox(
                    width: 18,
                    height: 18,
                    child: CircularProgressIndicator(
                      strokeWidth: 2,
                      color: Colors.white,
                    ),
                  )
                : Text(
                    _quote == null
                        ? 'Choose what you want'
                        : 'Join · R${_quote!.total.toStringAsFixed(2)} incl. R${_quote!.deliveryFee.toStringAsFixed(0)} delivery',
                  ),
          ),
        ),
      ),
    );
  }
}
