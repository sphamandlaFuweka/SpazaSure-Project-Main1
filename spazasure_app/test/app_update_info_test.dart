import 'package:flutter_test/flutter_test.dart';
import 'package:spazasure_app/core/widgets/play_store_update_prompt.dart';

void main() {
  test('older builds are asked to update, the oldest are required to', () {
    const info = AppUpdateInfo(latestBuild: 32, minimumBuild: 28);

    expect(info.decisionFor(27), 'required');
    expect(info.decisionFor(28), 'available');
    expect(info.decisionFor(31), 'available');
    expect(info.decisionFor(32), isNull);
    expect(info.decisionFor(33), isNull);
  });

  test('nothing is asked when admins have set nothing', () {
    const info = AppUpdateInfo(latestBuild: 0, minimumBuild: 0);
    expect(info.decisionFor(5), isNull);
  });

  test('reads the server settings', () {
    final info = AppUpdateInfo.fromJson({
      'latestBuild': 32,
      'minimumBuild': 0,
      'message': '  Kwazi got smarter  ',
      'iosUrl': 'https://apps.apple.com/za/app/spazasure/id6842252795',
    });

    expect(info.latestBuild, 32);
    expect(info.message, 'Kwazi got smarter');
    expect(info.decisionFor(31), 'available');
    expect(AppUpdateInfo.fromJson({'message': ' '}).message, isNull);
  });
}
