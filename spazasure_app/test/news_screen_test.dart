import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/features/news/screens/news_screen.dart';

void main() {
  testWidgets('tapping a story opens it with links to the full story', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(400, 900);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(const MaterialApp(home: NewsScreen()));

    // Find a story by searching, then open it
    await tester.enterText(find.byType(TextField), 'Africa Check');
    await tester.pump();
    await tester.tap(
      find.text('Africa Check examines viral claims about more child deaths'),
    );
    await tester.pumpAndSettle();

    expect(find.text('Read or watch the full story'), findsOneWidget);
    expect(find.text('Read the fact-check'), findsOneWidget);
  });

  testWidgets('a video story shows its video with a play button', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(400, 900);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(const MaterialApp(home: NewsScreen()));
    await tester.enterText(find.byType(TextField), 'compliance inspections');
    await tester.pump();

    expect(find.text('Watch the SABC report'), findsOneWidget);
    expect(find.byIcon(Icons.play_circle_fill_rounded), findsOneWidget);
  });
}
