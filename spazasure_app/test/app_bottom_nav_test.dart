import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/core/widgets/app_bottom_nav.dart';

void main() {
  // The shopper bar: five tabs around a raised Verify button in the middle
  const items = [
    AppNavItem(Icons.home, Icons.home, 'Home'),
    AppNavItem(Icons.store, Icons.store, 'Shops'),
    AppNavItem(Icons.qr_code, Icons.qr_code, 'Verify'),
    AppNavItem(Icons.newspaper, Icons.newspaper, 'News'),
    AppNavItem(Icons.flag, Icons.flag, 'Reports'),
    AppNavItem(Icons.person, Icons.person, 'Profile'),
  ];

  testWidgets('no tab sits under the centre button on a small phone', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(360, 720);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          bottomNavigationBar: AppBottomNav(
            items: items,
            currentIndex: 0,
            onTap: (_) {},
            centerIndex: 2,
          ),
        ),
      ),
    );

    final verify = tester.getRect(find.text('Verify'));
    final button = Rect.fromCenter(
      center: Offset(verify.center.dx, verify.top - 30),
      width: 60,
      height: 60,
    );
    // The button is centred on the screen
    expect(verify.center.dx, closeTo(180, 1));
    for (final label in ['Home', 'Shops', 'News', 'Reports', 'Profile']) {
      final rect = tester.getRect(find.text(label));
      expect(
        rect.overlaps(button.inflate(4)),
        isFalse,
        reason: '$label is under the Verify button',
      );
      expect(
        rect.overlaps(verify),
        isFalse,
        reason: '$label overlaps the Verify label',
      );
    }
  });
}
