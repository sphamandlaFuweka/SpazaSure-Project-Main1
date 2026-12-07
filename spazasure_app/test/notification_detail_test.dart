import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/features/notifications/widgets/notification_subject.dart';
import 'package:spazasure_app/features/notifications/screens/notification_detail_screen.dart';
import 'package:spazasure_app/models/models.dart';

void main() {
  testWidgets('an order notification opens with the order inside it', (
    tester,
  ) async {
    final notif = AppNotification(
      id: 'n1',
      title: 'Order SS-1042 dispatched',
      body: 'Your order is on its way with Thabo. Expected before 14:00.',
      type: 'order',
      createdAt: DateTime(2026, 12, 6, 9, 30),
      isRead: true,
      referenceId: 'order-1',
    );

    await tester.pumpWidget(
      MaterialApp(home: NotificationDetailScreen(notification: notif)),
    );

    expect(find.text('Order SS-1042 dispatched'), findsOneWidget);
    expect(find.textContaining('on its way with Thabo'), findsOneWidget);
    // The order itself loads inside the notification, with its own actions
    expect(find.byType(NotificationSubject), findsOneWidget);
    expect(find.byTooltip('Mark as unread'), findsOneWidget);
    expect(find.byTooltip('Delete'), findsOneWidget);
  });

  testWidgets('an announcement has no action button', (tester) async {
    final notif = AppNotification(
      id: 'n2',
      title: 'Order by Friday',
      body: 'Order your stock by Friday for weekend delivery.',
      type: 'system',
      createdAt: DateTime(2026, 12, 6),
      isRead: true,
    );
    await tester.pumpWidget(
      MaterialApp(home: NotificationDetailScreen(notification: notif)),
    );
    expect(find.text('Order by Friday'), findsOneWidget);
    expect(find.byType(FilledButton), findsNothing);
  });
}
