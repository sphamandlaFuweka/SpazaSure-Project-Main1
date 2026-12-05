import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/core/widgets/offline_banner.dart';
import 'package:spazasure_app/services/api_service.dart';

void main() {
  testWidgets('shows while offline and clears once the server answers', (
    tester,
  ) async {
    var reachable = false;
    await tester.pumpWidget(
      MaterialApp(
        home: OfflineBanner(
          ping: () async => reachable,
          child: const Scaffold(body: Text('Home')),
        ),
      ),
    );
    expect(find.textContaining('offline'), findsNothing);

    ApiService.offline.value = true;
    await tester.pumpAndSettle();
    expect(find.text('You\'re offline. We\'ll keep trying.'), findsOneWidget);

    await tester.tap(find.text('Try now'));
    await tester.pumpAndSettle();
    expect(find.text('You\'re offline. We\'ll keep trying.'), findsOneWidget);

    reachable = true;
    await tester.tap(find.text('Try now'));
    await tester.pump();
    await tester.pump();
    expect(find.text('Back online'), findsOneWidget);

    await tester.pump(const Duration(seconds: 4));
    await tester.pumpAndSettle();
    expect(find.text('Back online'), findsNothing);
    expect(find.text('Home'), findsOneWidget);
  });
}
