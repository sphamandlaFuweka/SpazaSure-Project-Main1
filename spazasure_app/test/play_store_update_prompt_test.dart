import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/core/widgets/play_store_update_prompt.dart';

void main() {
  const updateChannel = MethodChannel('de.ffuf.in_app_update/methods');

  testWidgets('shows an optional prompt when Play reports an Android update', (
    tester,
  ) async {
    addTearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(updateChannel, null);
    });

    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(updateChannel, (call) async {
          expect(call.method, 'checkForUpdate');
          return {
            'updateAvailability': 2,
            'immediateAllowed': false,
            'immediateAllowedPreconditions': null,
            'flexibleAllowed': true,
            'flexibleAllowedPreconditions': null,
            'availableVersionCode': 27,
            'installStatus': 0,
            'packageName': 'com.spazasure.spazasure_app',
            'clientVersionStalenessDays': 1,
            'updatePriority': 0,
          };
        });

    final navigatorKey = GlobalKey<NavigatorState>();
    await tester.pumpWidget(
      MaterialApp(
        navigatorKey: navigatorKey,
        builder: (context, child) => PlayStoreUpdatePrompt(
          navigatorKey: navigatorKey,
          // Admins haven't set a latest build, so Google Play's own check is used
          fetchInfo: () async => null,
          currentBuild: () async => 1,
          child: child ?? const SizedBox.shrink(),
        ),
        home: const Scaffold(body: Text('Home')),
      ),
    );
    await tester.pump(const Duration(seconds: 4));
    await tester.pumpAndSettle();

    expect(find.text('Update available'), findsOneWidget);
    expect(find.text('Not now'), findsOneWidget);
    expect(find.text('Update'), findsOneWidget);
    await tester.tap(find.text('Not now'));
    await tester.pumpAndSettle();
    expect(find.text('Update available'), findsNothing);
  }, variant: TargetPlatformVariant({TargetPlatform.android}));

  Future<void> pumpWith(
    WidgetTester tester,
    AppUpdateInfo info,
    int build,
  ) async {
    SharedPreferences.setMockInitialValues({});
    final navigatorKey = GlobalKey<NavigatorState>();
    await tester.pumpWidget(
      MaterialApp(
        navigatorKey: navigatorKey,
        builder: (context, child) => PlayStoreUpdatePrompt(
          navigatorKey: navigatorKey,
          fetchInfo: () async => info,
          currentBuild: () async => build,
          child: child ?? const SizedBox.shrink(),
        ),
        home: const Scaffold(body: Text('Home')),
      ),
    );
    await tester.pump(const Duration(seconds: 4));
    await tester.pumpAndSettle();
  }

  testWidgets(
    'an iPhone on an older build is asked to update, with the admin message',
    (tester) async {
      await pumpWith(
        tester,
        const AppUpdateInfo(
          latestBuild: 32,
          minimumBuild: 0,
          message: 'Kwazi got smarter',
        ),
        31,
      );

      expect(find.text('Update available'), findsOneWidget);
      expect(find.text('Kwazi got smarter'), findsOneWidget);
      await tester.tap(find.text('Not now'));
      await tester.pumpAndSettle();
      expect(find.text('Update available'), findsNothing);
    },
    variant: TargetPlatformVariant({TargetPlatform.iOS}),
  );

  testWidgets(
    'a build older than the minimum must update and cannot dismiss it',
    (tester) async {
      await pumpWith(
        tester,
        const AppUpdateInfo(latestBuild: 32, minimumBuild: 30),
        29,
      );

      expect(find.text('Please update SpazaSure'), findsOneWidget);
      expect(find.text('Not now'), findsNothing);
    },
    variant: TargetPlatformVariant({TargetPlatform.iOS}),
  );

  testWidgets('the latest build is not asked anything', (tester) async {
    await pumpWith(
      tester,
      const AppUpdateInfo(latestBuild: 32, minimumBuild: 30),
      32,
    );
    expect(find.byType(AlertDialog), findsNothing);
  }, variant: TargetPlatformVariant({TargetPlatform.iOS}));
}
