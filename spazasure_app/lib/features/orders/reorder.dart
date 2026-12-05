import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/providers/cart_provider.dart';
import 'package:spazasure_app/services/product_service.dart';

/// Orders that can be placed again: finished ones, and not group buys (those are joined, not ordered).
bool canReorder(Order order) =>
    !order.isGroupBuy &&
    const {
      'delivered',
      'completed',
      'cancelled',
      'rejected',
    }.contains(order.status);

/// Puts the items of a past order back in the cart, at today's prices and up to what is in
/// stock, and says what couldn't be added. Shows "View cart" to go straight to checkout.
Future<void> reorder(BuildContext context, Order order) async {
  final cart = context.read<CartProvider>();
  final messenger = ScaffoldMessenger.of(context);
  final navigator = Navigator.of(context);
  messenger
    ..hideCurrentSnackBar()
    ..showSnackBar(const SnackBar(content: Text('Adding to your cart…')));

  var added = 0;
  final missing = <String>[];
  for (final item in order.items) {
    try {
      final product = await ProductService.getProduct(item.productId);
      final inCart = cart.items
          .where((i) => i.product.id == product.id)
          .fold<int>(0, (sum, i) => sum + i.quantity);
      final room = product.stockQuantity - inCart;
      final quantity = item.quantity > room ? room : item.quantity;
      if (!product.isAvailable ||
          quantity < 1 ||
          !cart.add(product, quantity)) {
        missing.add(item.productName);
        continue;
      }
      added += quantity;
      if (quantity < item.quantity) {
        missing.add('${item.productName} (only $quantity in stock)');
      }
    } catch (_) {
      missing.add(item.productName);
    }
  }

  messenger
    ..hideCurrentSnackBar()
    ..showSnackBar(
      SnackBar(
        duration: Duration(seconds: missing.isEmpty ? 4 : 7),
        content: Text(
          added == 0
              ? 'None of these items can be ordered right now.'
              : missing.isEmpty
              ? 'Added $added item${added == 1 ? '' : 's'} to your cart.'
              : 'Added $added item${added == 1 ? '' : 's'}. Not available: ${missing.join(', ')}.',
        ),
        action: added == 0
            ? null
            : SnackBarAction(
                label: 'View cart',
                onPressed: () => navigator.pushNamed('/cart'),
              ),
      ),
    );
}
