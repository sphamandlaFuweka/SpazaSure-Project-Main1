import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:spazasure_app/core/constants/app_colors.dart';
import 'package:spazasure_app/core/constants/app_text_styles.dart';
import 'package:spazasure_app/core/widgets/status_badge.dart';
import 'package:spazasure_app/features/orders/reorder.dart';
import 'package:spazasure_app/features/orders/widgets/unpaid_order_actions.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/services/api_service.dart';
import 'package:spazasure_app/services/notification_service.dart';
import 'package:spazasure_app/services/order_service.dart';

/// What a notification is about, shown inside the notification itself with the actions
/// that fit: an order (status, items, delivery code, pay, track, order again) or a wallet
/// movement (amount, status, balance). Shows nothing when there is nothing to load.
class NotificationSubject extends StatelessWidget {
  const NotificationSubject({
    super.key,
    required this.type,
    required this.referenceId,
  });

  final String type;
  final String? referenceId;

  static bool shows(String type, String? referenceId) =>
      (referenceId?.isNotEmpty ?? false) &&
      (type == 'order' ||
          type == 'delivery' ||
          type == 'wallet' ||
          type == 'payout');

  @override
  Widget build(BuildContext context) {
    if (!shows(type, referenceId)) return const SizedBox.shrink();
    return type == 'wallet' || type == 'payout'
        ? _WalletSubject(referenceId: referenceId!)
        : _OrderSubject(orderId: referenceId!);
  }
}

final _money = NumberFormat.currency(
  locale: 'en_ZA',
  symbol: 'R ',
  decimalDigits: 2,
);

class _Shell extends StatelessWidget {
  const _Shell({required this.child});
  final Widget child;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.all(16),
    decoration: BoxDecoration(
      color: AppColors.surface,
      borderRadius: BorderRadius.circular(18),
      border: Border.all(color: AppColors.divider),
    ),
    child: child,
  );
}

class _Loading extends StatelessWidget {
  const _Loading();

  @override
  Widget build(BuildContext context) => const _Shell(
    child: SizedBox(
      height: 72,
      child: Center(child: CircularProgressIndicator(strokeWidth: 2.5)),
    ),
  );
}

// ── Orders ──

class _OrderSubject extends StatefulWidget {
  const _OrderSubject({required this.orderId});
  final String orderId;

  @override
  State<_OrderSubject> createState() => _OrderSubjectState();
}

class _OrderSubjectState extends State<_OrderSubject> {
  late Future<Order> _order = OrderService.getOrder(widget.orderId);

  void _reload() =>
      setState(() => _order = OrderService.getOrder(widget.orderId));

  @override
  Widget build(BuildContext context) {
    return FutureBuilder<Order>(
      future: _order,
      builder: (context, snap) {
        if (snap.connectionState != ConnectionState.done) {
          return const _Loading();
        }
        final order = snap.data;
        if (order == null) {
          return _Shell(
            child: Row(
              children: [
                const Icon(Icons.info_outline, color: AppColors.textHint),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    'The order could not be loaded.',
                    style: AppTextStyles.bodySmall,
                  ),
                ),
                TextButton(onPressed: _reload, child: const Text('Try again')),
                TextButton(
                  onPressed: () => NotificationService.openOrder(
                    Navigator.of(context),
                    widget.orderId,
                  ),
                  child: const Text('View order'),
                ),
              ],
            ),
          );
        }
        return _OrderCard(order: order, onChanged: _reload);
      },
    );
  }
}

class _OrderCard extends StatelessWidget {
  const _OrderCard({required this.order, required this.onChanged});
  final Order order;
  final VoidCallback onChanged;

  bool get _trackable =>
      order.deliveryOption != 'pickup' &&
      (order.status == 'confirmed' ||
          order.status == 'processing' ||
          order.status == 'ready' ||
          order.status == 'dispatched');

  bool get _finished =>
      order.status == 'delivered' || order.status == 'cancelled';

  @override
  Widget build(BuildContext context) {
    final shown = order.items.take(4).toList();
    final more = order.items.length - shown.length;
    return _Shell(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Order ${order.orderNumber}',
                      style: AppTextStyles.body.copyWith(
                        fontWeight: FontWeight.w800,
                      ),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      '${order.supplierName} · ${DateFormat('d MMM, HH:mm').format(order.createdAt.toLocal())}',
                      style: AppTextStyles.caption,
                    ),
                  ],
                ),
              ),
              StatusBadge(status: order.status),
            ],
          ),
          const SizedBox(height: 12),
          for (final item in shown)
            Padding(
              padding: const EdgeInsets.only(bottom: 6),
              child: Row(
                children: [
                  Text(
                    '${item.quantity}×',
                    style: AppTextStyles.bodySmall.copyWith(
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      item.productName,
                      style: AppTextStyles.bodySmall,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  Text(
                    _money.format(item.price * item.quantity),
                    style: AppTextStyles.bodySmall,
                  ),
                ],
              ),
            ),
          if (more > 0)
            Text(
              'and $more more item${more == 1 ? '' : 's'}',
              style: AppTextStyles.caption,
            ),
          const Divider(height: 20),
          Row(
            children: [
              Text(
                'Total',
                style: AppTextStyles.body.copyWith(fontWeight: FontWeight.w700),
              ),
              const Spacer(),
              Text(
                _money.format(order.total),
                style: AppTextStyles.body.copyWith(fontWeight: FontWeight.w900),
              ),
            ],
          ),
          if (order.deliveryCode != null && !_finished) ...[
            const SizedBox(height: 12),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.symmetric(vertical: 10, horizontal: 12),
              decoration: BoxDecoration(
                color: AppColors.primary.withValues(alpha: 0.08),
                borderRadius: BorderRadius.circular(12),
              ),
              child: Row(
                children: [
                  const Icon(
                    Icons.pin_outlined,
                    color: AppColors.primary,
                    size: 20,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Text(
                      'Delivery code: show it to the driver',
                      style: AppTextStyles.caption,
                    ),
                  ),
                  SelectableText(
                    order.deliveryCode!,
                    style: AppTextStyles.h3.copyWith(
                      color: AppColors.primary,
                      letterSpacing: 3,
                      fontWeight: FontWeight.w900,
                    ),
                  ),
                ],
              ),
            ),
          ],
          if (order.driverName != null && order.status == 'dispatched') ...[
            const SizedBox(height: 8),
            Text('Driver: ${order.driverName}', style: AppTextStyles.bodySmall),
          ],
          if (UnpaidOrderActions.appliesTo(order)) ...[
            const SizedBox(height: 12),
            UnpaidOrderActions(order: order),
          ],
          const SizedBox(height: 14),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              FilledButton.icon(
                onPressed: () async {
                  await Navigator.of(
                    context,
                  ).pushNamed('/order-detail', arguments: order);
                  onChanged();
                },
                icon: const Icon(Icons.receipt_long_outlined, size: 18),
                label: const Text('Full order'),
              ),
              if (_trackable)
                OutlinedButton.icon(
                  onPressed: () => Navigator.of(
                    context,
                  ).pushNamed('/delivery-tracking', arguments: order),
                  icon: const Icon(Icons.local_shipping_outlined, size: 18),
                  label: const Text('Track delivery'),
                ),
              if (_finished && order.items.isNotEmpty && !order.isGroupBuy)
                OutlinedButton.icon(
                  onPressed: () => reorder(context, order),
                  icon: const Icon(Icons.replay_rounded, size: 18),
                  label: const Text('Order again'),
                ),
            ],
          ),
        ],
      ),
    );
  }
}

// ── Wallet ──

class _WalletSubject extends StatefulWidget {
  const _WalletSubject({required this.referenceId});
  final String referenceId;

  @override
  State<_WalletSubject> createState() => _WalletSubjectState();
}

class _WalletSubjectState extends State<_WalletSubject> {
  late final Future<Map<String, dynamic>?> _wallet = _load();

  Future<Map<String, dynamic>?> _load() async {
    try {
      final res = await ApiService.get(
        '/shop/wallet/transactions?pageSize=100',
      );
      final data = res['data'] as Map<String, dynamic>;
      final items = (data['items'] as List? ?? const [])
          .cast<Map<String, dynamic>>();
      final wallet = await ApiService.get('/shop/wallet');
      final balance = (wallet['data'] as Map?)?['balance'];
      final match = items
          .where((t) => '${t['id']}' == widget.referenceId)
          .firstOrNull;
      return {'balance': balance, 'entry': match};
    } catch (_) {
      return null; // not a shop, or offline: the button to the wallet is enough
    }
  }

  @override
  Widget build(BuildContext context) {
    return FutureBuilder<Map<String, dynamic>?>(
      future: _wallet,
      builder: (context, snap) {
        if (snap.connectionState != ConnectionState.done) {
          return const _Loading();
        }
        final data = snap.data;
        if (data == null) return const SizedBox.shrink();
        final entry = data['entry'] as Map<String, dynamic>?;
        final balance = (data['balance'] as num?)?.toDouble();
        final credit = entry?['type'] == 'credit';
        final status = '${entry?['status'] ?? ''}';
        return _Shell(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (entry != null) ...[
                Row(
                  children: [
                    Container(
                      width: 40,
                      height: 40,
                      decoration: BoxDecoration(
                        color: (credit ? AppColors.success : AppColors.info)
                            .withValues(alpha: 0.12),
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: Icon(
                        credit
                            ? Icons.south_west_rounded
                            : Icons.north_east_rounded,
                        color: credit ? AppColors.success : AppColors.info,
                      ),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            '${entry['description'] ?? 'Wallet'}',
                            style: AppTextStyles.bodySmall.copyWith(
                              fontWeight: FontWeight.w700,
                            ),
                          ),
                          if (status.isNotEmpty)
                            Text(
                              status[0].toUpperCase() +
                                  status.substring(1).replaceAll('_', ' '),
                              style: AppTextStyles.caption,
                            ),
                        ],
                      ),
                    ),
                    Text(
                      '${credit ? '+' : '−'}${_money.format((entry['amount'] as num?)?.toDouble() ?? 0)}',
                      style: AppTextStyles.body.copyWith(
                        fontWeight: FontWeight.w900,
                        color: credit
                            ? AppColors.success
                            : AppColors.textPrimary,
                      ),
                    ),
                  ],
                ),
                const Divider(height: 22),
              ],
              Row(
                children: [
                  Text('Wallet balance', style: AppTextStyles.bodySmall),
                  const Spacer(),
                  Text(
                    balance == null ? '—' : _money.format(balance),
                    style: AppTextStyles.body.copyWith(
                      fontWeight: FontWeight.w900,
                    ),
                  ),
                ],
              ),
            ],
          ),
        );
      },
    );
  }
}
