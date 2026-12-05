import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/models/models.dart';
import 'package:spazasure_app/providers/cart_provider.dart';

const _product = Product(
  id: 'p1',
  name: 'Maize meal 10kg',
  description: '',
  sku: 'MM10',
  price: 120,
  imageUrl: '',
  categoryId: 'c1',
  categoryName: 'Staples',
  supplierId: 's1',
  supplierName: 'Joburg Wholesale',
  stockQuantity: 50,
);

Future<void> _settle() =>
    Future<void>.delayed(const Duration(milliseconds: 50));

void main() {
  test('the cart comes back after the app is closed and opened', () async {
    SharedPreferences.setMockInitialValues({
      'access_token': 't',
      'user_id': 'shop-1',
    });
    final before = CartProvider()..add(_product, 3);
    await _settle();
    expect(before.count, 3);

    final after = CartProvider();
    await _settle();
    expect(after.count, 3);
    expect(after.items.single.product.name, 'Maize meal 10kg');
    expect(after.subtotal, 360);
  });

  test('another person on the same phone does not see it', () async {
    SharedPreferences.setMockInitialValues({
      'access_token': 't',
      'user_id': 'shop-1',
    });
    CartProvider().add(_product, 2);
    await _settle();

    final prefs = await SharedPreferences.getInstance();
    await prefs.setString('user_id', 'shop-2');
    final other = CartProvider();
    await _settle();
    expect(other.isEmpty, isTrue);
  });

  test('an emptied cart stays empty', () async {
    SharedPreferences.setMockInitialValues({
      'access_token': 't',
      'user_id': 'shop-1',
    });
    final cart = CartProvider()..add(_product, 2);
    await _settle();
    cart.clear();
    await _settle();

    final after = CartProvider();
    await _settle();
    expect(after.isEmpty, isTrue);
  });
}
