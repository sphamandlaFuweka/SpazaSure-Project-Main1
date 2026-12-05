import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/features/settings/settings_screen.dart';
import 'package:spazasure_app/providers/auth_provider.dart';

import 'helpers/fake_auth_provider.dart';

void main() {
  testWidgets('settings are grouped the standard way', (tester) async {
    SharedPreferences.setMockInitialValues({'alert_sound': false});
    tester.view.physicalSize = const Size(420, 3200);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(
      ChangeNotifierProvider<AuthProvider>(
        create: (_) => FakeAuthProvider(),
        child: const MaterialApp(home: SettingsScreen()),
      ),
    );
    await tester.pump();

    for (final group in [
      'ACCOUNT',
      'NOTIFICATIONS & ALERTS',
      'PRIVACY & SECURITY',
      'PREFERENCES',
      'DATA & STORAGE',
      'ABOUT & SUPPORT',
    ]) {
      expect(find.text(group), findsOneWidget, reason: group);
    }
    expect(find.text('Change password'), findsOneWidget);
    expect(find.text('Sign out'), findsOneWidget);
    // The saved choice is shown: sound was switched off on this phone
    final sound = tester.widget<SwitchListTile>(
      find.widgetWithText(SwitchListTile, 'Sound'),
    );
    expect(sound.value, isFalse);
  });
}
