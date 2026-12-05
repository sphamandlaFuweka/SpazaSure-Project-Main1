import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:spazasure_app/core/form_draft.dart';

void main() {
  test('a draft is kept, offered back, and gone once cleared', () async {
    SharedPreferences.setMockInitialValues({});
    final draft = FormDraft('test_form');

    await draft.saveNow({'shopName': 'Mama Thandi', 'description': 'Seal broken'});
    final back = await FormDraft('test_form').load();
    expect(back?['shopName'], 'Mama Thandi');

    await draft.clear();
    expect(await FormDraft('test_form').load(), isNull);
  });

  test('an empty draft is not offered back', () async {
    SharedPreferences.setMockInitialValues({});
    await FormDraft('test_form').saveNow({'shopName': '', 'type': null});
    expect(await FormDraft('test_form').load(), isNull);
  });

  test('an old draft expires', () async {
    SharedPreferences.setMockInitialValues({});
    final draft = FormDraft('test_form', expiresAfter: Duration.zero);
    await draft.saveNow({'shopName': 'Old'});
    await Future<void>.delayed(const Duration(milliseconds: 5));
    expect(await draft.load(), isNull);
  });
}
