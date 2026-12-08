import 'package:flutter/material.dart';
import 'package:spazasure_app/features/customer/screens/customer_profile_screen.dart';
import 'package:spazasure_app/features/customer/screens/customer_reports_screen.dart';
import 'package:spazasure_app/features/customer/screens/student_screen.dart';
import 'package:spazasure_app/features/notifications/screens/notification_detail_screen.dart';
import 'package:spazasure_app/features/profile/screens/profile_screen.dart';
import 'package:spazasure_app/services/auth_service.dart';

import 'api_service.dart';
import 'order_service.dart';
import '../models/models.dart';

class NotificationService {
  /// Opens the order an order or delivery notification is about. Falls back to the
  /// orders list when there is no order id or the order can't be loaded.
  static Future<void> openOrder(
    NavigatorState navigator,
    String? orderId,
  ) async {
    if (orderId != null && orderId.isNotEmpty) {
      // A spinner while the order loads, so the tap clearly did something
      showDialog<void>(
        context: navigator.context,
        barrierDismissible: false,
        builder: (_) => const Center(child: CircularProgressIndicator()),
      );
      Order? order;
      try {
        order = await OrderService.getOrder(orderId);
      } catch (_) {
        // Deleted, or not this shop's order: show the list instead
      } finally {
        navigator.pop();
      }
      if (order != null) {
        navigator.pushNamed('/order-detail', arguments: order);
        return;
      }
    }
    navigator.pushNamed('/orders');
  }

  /// Screens notifications without an order or chat open, by type.
  static const _routes = {'wallet': '/wallet', 'compliance': '/compliance'};

  /// Kinds that open straight on the screen where the person acts (the order, the wallet, the
  /// deal, the chat). Others, such as announcements and account notices, open on their own page
  /// so the whole message can be read.
  static const _direct = {
    'order',
    'delivery',
    'chat',
    'wallet',
    'payout',
    'group_buy',
    'compliance',
    'report',
  };

  static bool opensDirectly(String type) => _direct.contains(type);

  /// What happens when someone taps a notification anywhere (inbox, pop-up, phone): it is
  /// marked read and opens straight on what it is about, or on its own page when there is
  /// nothing to open. [notification] or [notificationId] (a phone notification) is required.
  static Future<void> open(
    NavigatorState navigator, {
    AppNotification? notification,
    String? notificationId,
    String? type,
    String? referenceId,
  }) async {
    final id = notification?.id ?? notificationId;
    final kind = notification?.type ?? type ?? 'system';
    final reference = notification?.referenceId ?? referenceId;
    if (opensDirectly(kind)) {
      if (id != null && id.isNotEmpty && notification?.isRead != true) {
        markAsRead(id);
      }
      if (await openTarget(navigator, kind, reference)) return;
    }
    navigator.push(
      MaterialPageRoute(
        builder: (_) => NotificationDetailScreen(
          notification: notification,
          notificationId: notification == null ? notificationId : null,
          fallbackType: type,
          fallbackReferenceId: referenceId,
        ),
      ),
    );
  }

  /// Whether a notification of this type has a screen to open.
  static bool canOpen(String type) =>
      type == 'order' ||
      type == 'delivery' ||
      type == 'chat' ||
      type == 'group_buy' ||
      type == 'account' ||
      type == 'report' ||
      _routes.containsKey(type);

  /// Button text for the screen a notification opens, e.g. "View order".
  static String actionLabel(String type) => switch (type) {
    'order' => 'View order',
    'delivery' => 'Track delivery',
    'chat' => 'Open chat',
    'wallet' => 'Open wallet',
    'group_buy' => 'View the deal',
    'account' => 'Open my profile',
    'report' => 'View my reports',
    'compliance' => 'Open my documents',
    _ => 'Open',
  };

  /// Opens the screen a notification is about. Returns false when it has none.
  static Future<bool> openTarget(
    NavigatorState navigator,
    String type,
    String? referenceId,
  ) async {
    if (type == 'order' || type == 'delivery') {
      await openOrder(navigator, referenceId);
      return true;
    }
    if (type == 'chat') {
      navigator.pushNamed('/inbox', arguments: referenceId);
      return true;
    }
    final customer = (await AuthService.getSession())?.role == 'customer';
    if (type == 'group_buy') {
      // Shops open the exact deal; students see their residence's deals
      if (customer) {
        navigator.push(
          MaterialPageRoute(builder: (_) => const StudentScreen()),
        );
      } else {
        navigator.pushNamed('/group-buy', arguments: referenceId);
      }
      return true;
    }
    if (type == 'account') {
      navigator.push(
        MaterialPageRoute(
          builder: (_) =>
              customer ? const CustomerProfileScreen() : const ProfileScreen(),
        ),
      );
      return true;
    }
    if (type == 'report') {
      navigator.push(
        MaterialPageRoute(builder: (_) => const CustomerReportsScreen()),
      );
      return true;
    }
    final route = _routes[type];
    if (route == null) return false;
    navigator.pushNamed(route);
    return true;
  }

  /// Fetch notifications for the logged-in user (shop owner or supplier).
  /// [throwOnError] lets a screen show "Try again" instead of an empty list.
  static Future<List<AppNotification>> getNotifications({
    int page = 1,
    int pageSize = 20,
    bool throwOnError = false,
  }) async {
    try {
      final res = await ApiService.get(
        '/shop/notifications?page=$page&pageSize=$pageSize',
      );
      final data = res['data'];
      if (data is List) {
        return data
            .map(
              (n) => AppNotification(
                id: n['id']?.toString() ?? '',
                title: n['title'] ?? '',
                body: n['message'] ?? n['body'] ?? '',
                type: n['type'] ?? 'system',
                createdAt:
                    DateTime.tryParse(n['createdAt'] ?? '') ?? DateTime.now(),
                isRead: n['isRead'] ?? false,
                referenceId: n['referenceId']?.toString(),
              ),
            )
            .toList();
      }
      return [];
    } catch (_) {
      if (throwOnError) rethrow;
      return [];
    }
  }

  /// One notification by id (e.g. the one a phone notification was about), or null.
  static Future<AppNotification?> getOne(String id) async {
    try {
      final res = await ApiService.get('/shop/notifications/$id');
      final n = res['data'];
      if (n is! Map) return null;
      return AppNotification(
        id: n['id']?.toString() ?? id,
        title: n['title']?.toString() ?? '',
        body: (n['message'] ?? n['body'] ?? '').toString(),
        type: n['type']?.toString() ?? 'system',
        createdAt:
            DateTime.tryParse(n['createdAt']?.toString() ?? '') ??
            DateTime.now(),
        isRead: n['isRead'] == true,
        referenceId: n['referenceId']?.toString(),
      );
    } catch (_) {
      return null;
    }
  }

  /// Get unread notification count
  static Future<int> getUnreadCount() async {
    try {
      final res = await ApiService.get('/shop/notifications/unread-count');
      // The endpoint returns { count } at the top level (not wrapped in data)
      final data = res['data'];
      final count =
          res['count'] ?? (data is Map<String, dynamic> ? data['count'] : null);
      return (count as num?)?.toInt() ?? 0;
    } catch (_) {
      return 0;
    }
  }

  /// Mark a single notification as read
  static Future<void> markAsRead(String id) async {
    try {
      await ApiService.put('/shop/notifications/$id/read');
    } catch (_) {}
  }

  static Set<String>? _mutedTypes;
  static DateTime? _mutedTypesAt;

  /// The notification types this person switched off in Settings, kept for five minutes.
  /// Empty when they can't be read, so nothing is hidden by mistake.
  static Future<Set<String>> mutedTypes() async {
    final at = _mutedTypesAt;
    if (_mutedTypes != null &&
        at != null &&
        DateTime.now().difference(at) < const Duration(minutes: 5)) {
      return _mutedTypes!;
    }
    try {
      final res = await ApiService.get('/shop/notifications/preferences');
      final list = (res['data'] as Map?)?['categories'] as List? ?? const [];
      _mutedTypes = {
        for (final c in list)
          if (c is Map && c['on'] == false)
            for (final t in (c['types'] as List? ?? const [])) t.toString(),
      };
      _mutedTypesAt = DateTime.now();
      return _mutedTypes!;
    } catch (_) {
      return _mutedTypes ?? const {};
    }
  }

  /// Read the choices again next time (after they change in Settings).
  static void forgetMutedTypes() => _mutedTypesAt = null;

  /// Puts a notification back to unread
  static Future<void> markAsUnread(String id) async {
    try {
      await ApiService.put('/shop/notifications/$id/unread');
    } catch (_) {}
  }

  /// Removes a notification from the list. Returns false when it couldn't be removed.
  static Future<bool> delete(String id) async {
    try {
      await ApiService.delete('/shop/notifications/$id');
      return true;
    } catch (_) {
      return false;
    }
  }

  /// Mark all notifications as read
  static Future<void> markAllAsRead() async {
    try {
      await ApiService.put('/shop/notifications/read-all');
    } catch (_) {}
  }
}
