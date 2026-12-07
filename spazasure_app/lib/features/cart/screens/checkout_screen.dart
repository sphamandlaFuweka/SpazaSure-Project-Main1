import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/payments/paystack_fee.dart';
import 'package:spazasure_app/services/analytics_service.dart';
import 'package:spazasure_app/features/cart/screens/order_success_screen.dart';
import 'package:spazasure_app/features/profile/screens/onboarding_fee_checkout_screen.dart';
import 'package:spazasure_app/providers/cart_provider.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/order_service.dart';
import 'package:spazasure_app/services/profile_service.dart';
import 'package:spazasure_app/core/widgets/brand_app_bar.dart';
import 'package:spazasure_app/features/customer/screens/bulk_address_screen.dart';
import 'package:spazasure_app/services/customer_bulk_service.dart';

/// Checkout: where the order goes, how the shop pays, what it costs, and one button to pay.
class CheckoutScreen extends StatefulWidget {
  const CheckoutScreen({super.key});

  @override
  State<CheckoutScreen> createState() => _CheckoutScreenState();
}

class _CheckoutScreenState extends State<CheckoutScreen> {
  String _deliveryOption = 'standard';
  String _paymentMethod = OrderService.paystack;
  bool _placing = false;
  String? _pendingCheckoutUrl;
  String? _pendingOrderNumber;

  /// Shop wallet balance; null until loaded (or if it couldn't be loaded)
  double? _walletBalance;
  ShopProfile? _profile;

  /// A Bulk Buyer shopper: card only, their own address, the Bulk Buyer minimum order.
  final bool _bulk = OrderService.forBulkBuyer;
  BulkAccount? _bulkAccount;

  /// Server quotes per delivery option: real per-km fees from the branch that ships each order.
  final Map<String, CheckoutQuote> _quotes = {};
  String _quotedCart = '';

  @override
  void initState() {
    super.initState();
    if (_bulk) {
      _loadBulkAccount();
      return;
    }
    _loadWalletBalance();
    ProfileService.getProfile()
        .then((p) {
          if (mounted) setState(() => _profile = p);
        })
        .catchError((_) {});
  }

  Future<void> _loadBulkAccount() async {
    try {
      final account = await CustomerBulkService.getAccount();
      if (mounted) setState(() => _bulkAccount = account);
    } catch (_) {
      // The address card offers to add it, and the server checks again at checkout
    }
  }

  Future<void> _changeBulkAddress() async {
    final saved = await Navigator.push<BulkAddress>(
      context,
      MaterialPageRoute(
        builder: (_) => BulkAddressScreen(current: _bulkAccount?.address),
      ),
    );
    if (saved == null || !mounted) return;
    // A new address can change the branch and delivery fee, so quote again
    setState(() => _quotedCart = '');
    await _loadBulkAccount();
  }

  Future<void> _loadWalletBalance() async {
    try {
      final res = await ApiService.get('/shop/wallet');
      final balance = ((res['data'] as Map<String, dynamic>)['balance'] as num?)
          ?.toDouble();
      if (mounted) setState(() => _walletBalance = balance);
    } catch (_) {
      // Paying from the wallet just isn't offered if the balance can't be loaded
    }
  }

  /// Fetches fresh quotes whenever the cart changes. Until they arrive (or if they fail) the
  /// flat fees from the platform settings are shown.
  void _refreshQuotes(CartProvider cart) {
    final signature = [
      for (final i in cart.items) '${i.product.id}x${i.quantity}',
    ].join(',');
    if (signature == _quotedCart || cart.isEmpty) return;
    _quotedCart = signature;
    for (final option in const ['standard', 'express']) {
      OrderService.quote(items: cart.items, deliveryOption: option)
          .then((q) {
            if (mounted && _quotedCart == signature) {
              setState(() => _quotes[option] = q);
            }
          })
          .catchError((_) {});
    }
  }

  double _deliveryFee(CartProvider cart, String option) => option == 'pickup'
      ? 0
      : _quotes[option]?.deliveryFeeTotal ?? cart.deliveryFee(option);

  double _total(CartProvider cart) =>
      cart.subtotal + _deliveryFee(cart, _deliveryOption);

  /// Stock problems at the branch that delivers to the shop; pickup has none to report here.
  List<String> get _problems {
    final quote = _quotes[_deliveryOption];
    final supplierProblems = _deliveryOption == 'pickup'
        ? const <String>[]
        : (quote?.problems ?? const <String>[])
              // The minimum order has its own message (see _belowMinimum)
              .where((p) => !p.startsWith('The minimum order'))
              .toList();
    return [
      ...supplierProblems,
      if (quote?.residenceProblem case final problem?) problem,
    ];
  }

  /// Suppliers whose part of the cart is below the minimum order (products only), with what's missing.
  List<String> _belowMinimum(CartProvider cart) {
    final minimum = _minimumOrderAmount(cart);
    if (minimum <= 0) return const [];
    final bySupplier = <String, double>{};
    final names = <String, String>{};
    for (final item in cart.items) {
      bySupplier.update(
        item.product.supplierId,
        (sum) => sum + item.total,
        ifAbsent: () => item.total,
      );
      names[item.product.supplierId] = item.product.supplierName;
    }
    return [
      for (final entry in bySupplier.entries)
        if (entry.value < minimum)
          '${names[entry.key]!.isEmpty ? 'This supplier' : names[entry.key]}: '
              'add R${(minimum - entry.value).toStringAsFixed(2)} more',
    ];
  }

  double _minimumOrderAmount(CartProvider cart) => _bulk
      ? (_bulkAccount?.minOrderAmount ?? cart.settings.bulkBuyerMinOrderAmount)
      : cart.settings.minOrderAmount;

  /// The wallet can pay only when its balance covers the whole order
  bool _walletAllowed(CartProvider cart) =>
      _walletBalance != null && _walletBalance! >= _total(cart);

  /// Cash on delivery only when the admin allows it and the total is within the limit
  bool _codAllowed(CartProvider cart) =>
      cart.settings.cashOnDeliveryAllowedFor(_total(cart));

  String _effectiveMethod(CartProvider cart) =>
      (_paymentMethod == OrderService.cashOnDelivery && !_codAllowed(cart)) ||
          (_paymentMethod == OrderService.wallet && !_walletAllowed(cart))
      ? OrderService.paystack
      : _paymentMethod;

  void _choosePayment(String method) => setState(() {
    _paymentMethod = method;
    if (method != OrderService.paystack) {
      // A Paystack checkout started earlier is abandoned when paying another way
      _pendingCheckoutUrl = null;
      _pendingOrderNumber = null;
    }
  });

  @override
  Widget build(BuildContext context) {
    final cart = context.watch<CartProvider>();
    _refreshQuotes(cart);
    final method = _effectiveMethod(cart);
    final baseTotal = _total(cart);
    final total = method == OrderService.paystack
        ? PaystackFeeCalculator.grossUp(baseTotal)
        : baseTotal;
    final quote = _deliveryOption == 'pickup' ? null : _quotes[_deliveryOption];

    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: BrandAppBar(
        title: const Text('Checkout'),
        centerTitle: true,
        elevation: 0,
      ),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(16, 4, 16, 24),
        children: [
          _sectionTitle('Deliver to'),
          _addressCard(),
          // A student's order goes with their residence's delivery run
          if (quote?.residenceDelivery != null) ...[
            const SizedBox(height: 8),
            _card(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              child: Row(
                children: [
                  const Icon(Icons.school_rounded, color: AppColors.primary),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'Res delivery: ${quote!.residenceDelivery}',
                      style: const TextStyle(fontWeight: FontWeight.w600),
                    ),
                  ),
                ],
              ),
            ),
          ],
          const SizedBox(height: 12),
          _deliveryChoices(cart),
          if (quote != null &&
              quote.suppliers.any((s) => s.shipsFrom != null)) ...[
            const SizedBox(height: 10),
            _card(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  for (final s in quote.suppliers.where(
                    (s) => s.shipsFrom != null,
                  ))
                    Padding(
                      padding: const EdgeInsets.symmetric(vertical: 3),
                      child: Row(
                        children: [
                          const Icon(
                            Icons.warehouse_outlined,
                            size: 16,
                            color: AppColors.textSecondary,
                          ),
                          const SizedBox(width: 8),
                          Expanded(
                            child: Text(
                              '${s.supplierName}: ships from ${s.shipsFrom}'
                              '${s.shipsFromCity == null || s.shipsFromCity!.isEmpty ? '' : ', ${s.shipsFromCity}'}'
                              '${s.distanceKm == null ? '' : ' · ${s.distanceKm!.toStringAsFixed(0)} km'}',
                              style: AppTextStyles.caption,
                            ),
                          ),
                          if (s.deliveryFee != null)
                            Text(
                              'R${s.deliveryFee!.toStringAsFixed(2)}',
                              style: AppTextStyles.caption.copyWith(
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                        ],
                      ),
                    ),
                ],
              ),
            ),
          ],
          if (_belowMinimum(cart).isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(
                color: AppColors.redTint,
                borderRadius: BorderRadius.circular(14),
                border: Border.all(
                  color: AppColors.error.withValues(alpha: 0.3),
                ),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Minimum order R${_minimumOrderAmount(cart).toStringAsFixed(0)} per supplier',
                    style: AppTextStyles.subtitle.copyWith(
                      color: AppColors.error,
                      fontSize: 14,
                    ),
                  ),
                  const SizedBox(height: 2),
                  Text(
                    'Products only; delivery is not counted.',
                    style: AppTextStyles.caption,
                  ),
                  for (final line in _belowMinimum(cart))
                    Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Text(line, style: AppTextStyles.bodySmall),
                    ),
                ],
              ),
            ),
          ],
          if (_problems.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.all(14),
              decoration: BoxDecoration(
                color: AppColors.redTint,
                borderRadius: BorderRadius.circular(14),
                border: Border.all(
                  color: AppColors.error.withValues(alpha: 0.3),
                ),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      const Icon(
                        Icons.inventory_2_outlined,
                        size: 18,
                        color: AppColors.error,
                      ),
                      const SizedBox(width: 8),
                      Text(
                        'Order requirements',
                        style: AppTextStyles.subtitle.copyWith(
                          color: AppColors.error,
                          fontSize: 14,
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 6),
                  for (final p in _problems)
                    Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Text(p, style: AppTextStyles.bodySmall),
                    ),
                  const SizedBox(height: 6),
                  Text(
                    'Resolve the issue above before placing your order.',
                    style: AppTextStyles.caption,
                  ),
                ],
              ),
            ),
          ],
          const SizedBox(height: 22),
          _sectionTitle('Payment method'),
          _card(
            child: Column(
              children: [
                _paymentRow(
                  method: OrderService.paystack,
                  selected: method == OrderService.paystack,
                  icon: Icons.credit_card_rounded,
                  iconColor: const Color(0xFF0BA4DB),
                  title: 'Card or EFT',
                  subtitle:
                      'Visa, Mastercard, instant EFT · secured by Paystack',
                ),
                if (!_bulk && _walletBalance != null) ...[
                  _divider(),
                  _paymentRow(
                    method: OrderService.wallet,
                    selected: method == OrderService.wallet,
                    icon: Icons.account_balance_wallet_rounded,
                    iconColor: AppColors.secondary,
                    title: 'SpazaSure wallet',
                    subtitle: _walletAllowed(cart)
                        ? 'Balance R${_walletBalance!.toStringAsFixed(2)} · paid instantly'
                        : 'Balance R${_walletBalance!.toStringAsFixed(2)} · top up to use it',
                    enabled: _walletAllowed(cart),
                  ),
                ],
                if (!_bulk) _divider(),
                if (!_bulk)
                  _paymentRow(
                    method: OrderService.cashOnDelivery,
                    selected: method == OrderService.cashOnDelivery,
                    icon: Icons.payments_rounded,
                    iconColor: AppColors.accent,
                    title: 'Cash on delivery',
                    subtitle: _codAllowed(cart)
                        ? 'Pay in cash when your order arrives'
                        : !cart.settings.cashOnDeliveryEnabled
                        ? 'Not available right now'
                        : 'For orders up to R${cart.settings.cashOnDeliveryMaxOrderTotal.toStringAsFixed(0)}',
                    enabled: _codAllowed(cart),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 22),
          _sectionTitle('Amount'),
          _card(
            child: Column(
              children: [
                _amountRow('Items (${cart.count})', cart.subtotal),
                _amountRow('Delivery', _deliveryFee(cart, _deliveryOption)),
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 10),
                  child: Divider(
                    color: AppColors.divider.withValues(alpha: 0.9),
                    height: 1,
                  ),
                ),
                Row(
                  children: [
                    Text(
                      'Total',
                      style: AppTextStyles.subtitle.copyWith(
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                    const Spacer(),
                    Text(
                      'R${total.toStringAsFixed(2)}',
                      style: AppTextStyles.h3.copyWith(
                        color: AppColors.primary,
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
      bottomNavigationBar: SafeArea(
        child: Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 12),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              SizedBox(
                width: double.infinity,
                height: 56,
                child: FilledButton(
                  style: FilledButton.styleFrom(
                    backgroundColor: AppColors.primary,
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(16),
                    ),
                  ),
                  onPressed:
                      _placing ||
                          cart.isEmpty ||
                          _problems.isNotEmpty ||
                          _belowMinimum(cart).isNotEmpty
                      ? null
                      : () => _placeOrder(cart),
                  child: _placing
                      ? const SizedBox(
                          width: 22,
                          height: 22,
                          child: CircularProgressIndicator(
                            strokeWidth: 2.5,
                            color: Colors.white,
                          ),
                        )
                      : Text(
                          _payLabel(method, total),
                          style: const TextStyle(
                            fontSize: 16,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                ),
              ),
              if (method == OrderService.paystack) ...[
                const SizedBox(height: 8),
                Row(
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    const Icon(
                      Icons.lock_outline,
                      size: 13,
                      color: AppColors.textSecondary,
                    ),
                    const SizedBox(width: 4),
                    Text(
                      'Payments are secured by Paystack',
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.textSecondary,
                      ),
                    ),
                  ],
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }

  String _payLabel(String method, double total) {
    final amount = 'R${total.toStringAsFixed(2)}';
    if (method == OrderService.cashOnDelivery) {
      return 'Place order · pay $amount on delivery';
    }
    if (method == OrderService.wallet) return 'Pay $amount from wallet';
    return _pendingCheckoutUrl != null ? 'Continue to payment' : 'Pay $amount';
  }

  // ── Building blocks ──────────────────────────────────────────────────────

  Widget _sectionTitle(String text) => Padding(
    padding: const EdgeInsets.only(left: 4, bottom: 10),
    child: Text(
      text,
      style: AppTextStyles.subtitle.copyWith(fontWeight: FontWeight.w800),
    ),
  );

  Widget _card({
    required Widget child,
    EdgeInsets padding = const EdgeInsets.all(16),
  }) => Container(
    padding: padding,
    decoration: BoxDecoration(
      color: AppColors.surface,
      borderRadius: BorderRadius.circular(20),
      boxShadow: [
        BoxShadow(
          color: AppColors.primary.withValues(alpha: 0.06),
          blurRadius: 18,
          offset: const Offset(0, 6),
        ),
      ],
    ),
    child: child,
  );

  Widget _divider() =>
      Divider(height: 1, color: AppColors.divider.withValues(alpha: 0.8));

  Widget _addressCard() {
    if (_bulk) return _bulkAddressCard();
    final pickup = _deliveryOption == 'pickup';
    final profile = _profile;
    return _card(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _radioDot(true),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  pickup
                      ? 'Collect from suppliers'
                      : (profile?.shopName.isNotEmpty == true
                            ? profile!.shopName
                            : 'Shop address'),
                  style: AppTextStyles.body.copyWith(
                    fontWeight: FontWeight.w700,
                  ),
                ),
                const SizedBox(height: 4),
                if (pickup)
                  Text(
                    'You collect each supplier\'s order yourself. No delivery fee.',
                    style: AppTextStyles.caption.copyWith(
                      color: AppColors.textSecondary,
                    ),
                  )
                else if (profile == null)
                  Text(
                    'Loading your address…',
                    style: AppTextStyles.caption.copyWith(
                      color: AppColors.textSecondary,
                    ),
                  )
                else ...[
                  if (profile.phone.isNotEmpty)
                    Text(
                      profile.phone,
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.textSecondary,
                      ),
                    ),
                  Text(
                    profile.address.isEmpty
                        ? 'No address yet: add it in your Profile'
                        : profile.address,
                    style: AppTextStyles.caption.copyWith(
                      color: profile.address.isEmpty
                          ? AppColors.error
                          : AppColors.textSecondary,
                    ),
                  ),
                ],
              ],
            ),
          ),
          if (!pickup)
            IconButton(
              tooltip: 'Change address',
              icon: const Icon(
                Icons.edit_outlined,
                size: 20,
                color: AppColors.textSecondary,
              ),
              onPressed: () => ScaffoldMessenger.of(context).showSnackBar(
                const SnackBar(
                  content: Text(
                    'Change your delivery address in Profile → Shop details.',
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }

  Widget _bulkAddressCard() {
    final pickup = _deliveryOption == 'pickup';
    final address = _bulkAccount?.address;
    return _card(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _radioDot(true),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  pickup ? 'Collect from suppliers' : 'Deliver to your address',
                  style: AppTextStyles.body.copyWith(
                    fontWeight: FontWeight.w700,
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  pickup
                      ? 'You collect each supplier\'s order from their branch nearest to you. No delivery fee.'
                      : address == null
                      ? 'No address yet: tap to add it'
                      : address.fullLine,
                  style: AppTextStyles.caption.copyWith(
                    color: !pickup && address == null
                        ? AppColors.error
                        : AppColors.textSecondary,
                  ),
                ),
                if (!pickup && address != null && address.phone.isNotEmpty)
                  Text(
                    address.phone,
                    style: AppTextStyles.caption.copyWith(
                      color: AppColors.textSecondary,
                    ),
                  ),
              ],
            ),
          ),
          IconButton(
            tooltip: 'Change address',
            icon: const Icon(
              Icons.edit_outlined,
              size: 20,
              color: AppColors.textSecondary,
            ),
            onPressed: _changeBulkAddress,
          ),
        ],
      ),
    );
  }

  Widget _deliveryChoices(CartProvider cart) {
    final options = [
      ('standard', Icons.local_shipping_outlined, 'Standard', '2–3 days'),
      ('express', Icons.bolt_rounded, 'Express', 'Same day'),
      ('pickup', Icons.storefront_outlined, 'Pickup', 'Collect'),
    ];
    return Row(
      children: [
        for (final (id, icon, title, detail) in options) ...[
          Expanded(
            child: GestureDetector(
              onTap: () => setState(() => _deliveryOption = id),
              child: AnimatedContainer(
                duration: const Duration(milliseconds: 180),
                padding: const EdgeInsets.symmetric(
                  vertical: 12,
                  horizontal: 6,
                ),
                decoration: BoxDecoration(
                  color: _deliveryOption == id
                      ? AppColors.primary
                      : AppColors.surface,
                  borderRadius: BorderRadius.circular(16),
                  border: Border.all(
                    color: _deliveryOption == id
                        ? AppColors.primary
                        : AppColors.divider,
                  ),
                ),
                child: Column(
                  children: [
                    Icon(
                      icon,
                      size: 20,
                      color: _deliveryOption == id
                          ? Colors.white
                          : AppColors.primary,
                    ),
                    const SizedBox(height: 4),
                    Text(
                      title,
                      style: AppTextStyles.caption.copyWith(
                        fontWeight: FontWeight.w700,
                        color: _deliveryOption == id
                            ? Colors.white
                            : AppColors.textPrimary,
                      ),
                    ),
                    Text(
                      _deliveryFee(cart, id) == 0
                          ? detail
                          : 'R${_deliveryFee(cart, id).toStringAsFixed(0)}',
                      style: AppTextStyles.caption.copyWith(
                        fontSize: 11,
                        color: _deliveryOption == id
                            ? Colors.white70
                            : AppColors.textSecondary,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
          if (id != 'pickup') const SizedBox(width: 10),
        ],
      ],
    );
  }

  Widget _paymentRow({
    required String method,
    required bool selected,
    required IconData icon,
    required Color iconColor,
    required String title,
    required String subtitle,
    bool enabled = true,
  }) {
    return Opacity(
      opacity: enabled ? 1 : 0.45,
      child: InkWell(
        borderRadius: BorderRadius.circular(14),
        onTap: enabled ? () => _choosePayment(method) : null,
        child: Padding(
          padding: const EdgeInsets.symmetric(vertical: 12),
          child: Row(
            children: [
              Container(
                width: 44,
                height: 44,
                decoration: BoxDecoration(
                  color: iconColor.withValues(alpha: 0.12),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Icon(icon, color: iconColor, size: 22),
              ),
              const SizedBox(width: 14),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: AppTextStyles.body.copyWith(
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      subtitle,
                      style: AppTextStyles.caption.copyWith(
                        color: AppColors.textSecondary,
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              _radioDot(selected),
            ],
          ),
        ),
      ),
    );
  }

  Widget _radioDot(bool selected) => AnimatedContainer(
    duration: const Duration(milliseconds: 180),
    width: 22,
    height: 22,
    margin: const EdgeInsets.only(top: 2),
    decoration: BoxDecoration(
      shape: BoxShape.circle,
      border: Border.all(
        color: selected ? AppColors.primary : AppColors.divider,
        width: selected ? 6.5 : 2,
      ),
    ),
  );

  Widget _amountRow(String label, double amount) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 5),
    child: Row(
      children: [
        Expanded(
          child: Text(
            label,
            style: AppTextStyles.body.copyWith(color: AppColors.textSecondary),
          ),
        ),
        Text(
          amount == 0 ? 'Free' : 'R${amount.toStringAsFixed(2)}',
          style: AppTextStyles.body.copyWith(fontWeight: FontWeight.w600),
        ),
      ],
    ),
  );

  // ── Paying ───────────────────────────────────────────────────────────────

  Future<void> _placeOrder(CartProvider cart) async {
    if (cart.isEmpty) return;
    setState(() => _placing = true);
    try {
      final String deliveryAddress;
      if (_bulk) {
        final account = _bulkAccount ?? await CustomerBulkService.getAccount();
        if (account.address == null) {
          throw StateError('Add your delivery address before ordering.');
        }
        deliveryAddress = account.address!.fullLine;
      } else {
        final profile = _profile ?? await ProfileService.getProfile();
        deliveryAddress = profile.address.trim();
        if (_deliveryOption != 'pickup' && deliveryAddress.isEmpty) {
          throw StateError(
            'Add a delivery address to your shop profile before ordering.',
          );
        }
      }

      final method = _effectiveMethod(cart);
      final baseTotal = _total(cart);
      final payableTotal = method == OrderService.paystack
          ? PaystackFeeCalculator.grossUp(baseTotal)
          : baseTotal;
      if (method == OrderService.wallet ||
          method == OrderService.cashOnDelivery) {
        final placed = await OrderService.placeOrder(
          items: cart.items.toList(),
          deliveryOption: _deliveryOption,
          deliveryAddress: deliveryAddress,
          paymentMethod: method,
        );
        AnalyticsService.orderPlaced(
          value: baseTotal,
          items: cart.items.length,
        );
        cart.clear();
        if (!mounted) return;
        _showSuccess(
          OrderSuccess(
            orderNumber: placed.orderNumber,
            paymentMethod: method,
            total: placed.totalAmount > 0 ? placed.totalAmount : baseTotal,
          ),
        );
        return;
      }

      final checkout = _pendingCheckoutUrl == null
          ? await OrderService.placeOrder(
              items: cart.items.toList(),
              deliveryOption: _deliveryOption,
              deliveryAddress: deliveryAddress,
            )
          : OrderCheckout(
              orderNumber: _pendingOrderNumber ?? '',
              checkoutUrl: _pendingCheckoutUrl!,
            );
      _pendingCheckoutUrl = checkout.checkoutUrl;
      _pendingOrderNumber = checkout.orderNumber;
      if (!mounted) return;
      final paid = await Navigator.push<bool>(
        context,
        MaterialPageRoute(
          builder: (_) => OnboardingFeeCheckoutScreen(
            checkoutUrl: checkout.checkoutUrl!,
            title: 'Pay for your order',
          ),
        ),
      );
      // Confirm with Paystack straight away, also when the page was closed before it redirected back.
      final confirmed = await OrderService.confirmPayment(checkout.orderNumber);
      if (paid != true && !confirmed) return;
      AnalyticsService.orderPlaced(
        value: payableTotal,
        items: cart.items.length,
      );
      cart.clear();
      _pendingCheckoutUrl = null;
      _pendingOrderNumber = null;
      if (!mounted) return;
      _showSuccess(
        OrderSuccess(
          orderNumber: checkout.orderNumber,
          paymentMethod: OrderService.paystack,
          total: payableTotal,
          confirmed: confirmed,
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            e is ApiException
                ? e.message
                : e.toString().replaceFirst(
                    RegExp(r'^(Exception|Bad state): '),
                    '',
                  ),
          ),
          backgroundColor: AppColors.error,
          behavior: SnackBarBehavior.floating,
          duration: const Duration(seconds: 5),
        ),
      );
    } finally {
      if (mounted) setState(() => _placing = false);
    }
  }

  void _showSuccess(OrderSuccess success) {
    Navigator.pushReplacement(
      context,
      MaterialPageRoute(builder: (_) => OrderSuccessScreen(success: success)),
    );
  }
}
