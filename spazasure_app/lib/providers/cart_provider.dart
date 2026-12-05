import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../models/models.dart';
import '../services/auth_service.dart';
import '../services/group_buy_service.dart';
import '../services/platform_settings_service.dart';

/// The shopping cart. It is saved on the phone whenever it changes and comes back when
/// the app is opened again, for the same signed-in person only. Prices and stock are
/// checked again by the server at checkout, so a saved cart never charges an old price.
class CartProvider extends ChangeNotifier {
  CartProvider({bool restore = true}) {
    if (restore) _restore();
  }

  static const _storageKey = 'cart_v1';

  final List<CartItem> _items = [];

  @override
  void notifyListeners() {
    super.notifyListeners();
    _save();
  }

  Future<void> _save() async {
    try {
      final prefs = await SharedPreferences.getInstance();
      if (_items.isEmpty) {
        await prefs.remove(_storageKey);
        return;
      }
      final owner = (await AuthService.getSession())?.userId;
      await prefs.setString(
        _storageKey,
        jsonEncode({
          'owner': owner,
          'items': [
            for (final i in _items)
              {'product': _productToJson(i.product), 'quantity': i.quantity},
          ],
        }),
      );
    } catch (_) {
      // Saving is a convenience; the cart still works without it
    }
  }

  Future<void> _restore() async {
    try {
      final prefs = await SharedPreferences.getInstance();
      final raw = prefs.getString(_storageKey);
      if (raw == null || _items.isNotEmpty) return;
      final saved = jsonDecode(raw) as Map<String, dynamic>;
      final owner = (await AuthService.getSession())?.userId;
      // Someone else's cart on a shared phone stays theirs
      if (saved['owner'] != owner) return;
      for (final entry in (saved['items'] as List? ?? const [])) {
        final map = Map<String, dynamic>.from(entry as Map);
        final quantity = (map['quantity'] as num?)?.toInt() ?? 0;
        if (quantity < 1) continue;
        _items.add(
          CartItem(
            product: _productFromJson(
              Map<String, dynamic>.from(map['product'] as Map),
            ),
            quantity: quantity,
          ),
        );
      }
      if (_items.isNotEmpty) super.notifyListeners();
    } catch (_) {
      // A cart saved by an older version, or damaged: start empty
    }
  }

  static Map<String, dynamic> _productToJson(Product p) => {
    'id': p.id,
    'name': p.name,
    'description': p.description,
    'sku': p.sku,
    'price': p.price,
    'discountPrice': p.discountPrice,
    'imageUrl': p.imageUrl,
    'images': p.images,
    'categoryId': p.categoryId,
    'categoryName': p.categoryName,
    'supplierId': p.supplierId,
    'supplierName': p.supplierName,
    'stockQuantity': p.stockQuantity,
    'minOrderQty': p.minOrderQty,
    'isAvailable': p.isAvailable,
    'supplierCity': p.supplierCity,
    'supplierTier': p.supplierTier,
    'supplierCommissionRate': p.supplierCommissionRate,
    'branchStockNote': p.branchStockNote,
  };

  static Product _productFromJson(Map<String, dynamic> j) => Product(
    id: j['id'] as String,
    name: j['name'] as String? ?? '',
    description: j['description'] as String? ?? '',
    sku: j['sku'] as String? ?? '',
    price: (j['price'] as num?)?.toDouble() ?? 0,
    discountPrice: (j['discountPrice'] as num?)?.toDouble(),
    imageUrl: j['imageUrl'] as String? ?? '',
    images: [for (final i in (j['images'] as List? ?? const [])) i.toString()],
    categoryId: j['categoryId'] as String? ?? '',
    categoryName: j['categoryName'] as String? ?? '',
    supplierId: j['supplierId'] as String? ?? '',
    supplierName: j['supplierName'] as String? ?? '',
    stockQuantity: (j['stockQuantity'] as num?)?.toInt() ?? 0,
    minOrderQty: (j['minOrderQty'] as num?)?.toInt() ?? 1,
    isAvailable: j['isAvailable'] as bool? ?? true,
    supplierCity: j['supplierCity'] as String?,
    supplierTier: j['supplierTier'] as String?,
    supplierCommissionRate:
        (j['supplierCommissionRate'] as num?)?.toDouble() ?? 5,
    branchStockNote: j['branchStockNote'] as String?,
  );
  PlatformSettings _settings = PlatformSettings.defaults;
  GroupBuyCartEntry? _groupBuy;

  PlatformSettings get settings => _settings;

  /// The group buy waiting to be paid, kept apart from the normal order. One at a time.
  GroupBuyCartEntry? get groupBuy => _groupBuy;

  void setGroupBuy(GroupBuyCartEntry entry) {
    _groupBuy = entry;
    notifyListeners();
  }

  void clearGroupBuy() {
    _groupBuy = null;
    notifyListeners();
  }

  /// Use the admin-configured fees so the cart total matches the server's charge.
  void applySettings(PlatformSettings settings) {
    _settings = settings;
    notifyListeners();
  }

  List<CartItem> get items => List.unmodifiable(_items);
  int get count => _items.fold(0, (s, i) => s + i.quantity);
  bool get isEmpty => _items.isEmpty;

  /// Everything in the cart, the group buy included.
  int get badgeCount => count + (_groupBuy?.itemCount ?? 0);

  double get subtotal => _items.fold(0, (s, i) => s + i.total);

  double deliveryFee(String option) {
    final perSupplier = switch (option) {
      'express' => _settings.expressDeliveryFee,
      'pickup' => 0.0,
      _ => _settings.standardDeliveryFee,
    };
    return perSupplier *
        _items.map((item) => item.product.supplierId).toSet().length;
  }

  // Product prices from the server already include SpazaSure's fee, so the total is
  // just the items plus delivery: shops never see a separate fee.
  double total(String option) => subtotal + deliveryFee(option);

  bool add(Product product, int quantity) {
    if (quantity < 1 || product.stockQuantity < quantity) return false;

    final idx = _items.indexWhere((i) => i.product.id == product.id);
    if (idx >= 0) {
      if (_items[idx].quantity + quantity > product.stockQuantity) {
        return false;
      }
      _items[idx].quantity += quantity;
    } else {
      _items.add(CartItem(product: product, quantity: quantity));
    }
    notifyListeners();
    return true;
  }

  void updateQuantity(String productId, int quantity) {
    final idx = _items.indexWhere((i) => i.product.id == productId);
    if (idx < 0) return;
    if (quantity <= 0) {
      _items.removeAt(idx);
    } else {
      final stock = _items[idx].product.stockQuantity;
      if (stock < 1) {
        _items.removeAt(idx);
      } else {
        _items[idx].quantity = quantity > stock ? stock : quantity;
      }
    }
    notifyListeners();
  }

  void remove(String productId) {
    _items.removeWhere((i) => i.product.id == productId);
    notifyListeners();
  }

  void clear() {
    _items.clear();
    notifyListeners();
  }
}
