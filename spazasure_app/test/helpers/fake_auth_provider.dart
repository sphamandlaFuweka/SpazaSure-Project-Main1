import 'package:spazasure_app/providers/auth_provider.dart';

class FakeAuthProvider extends AuthProvider {
  @override
  Future<bool> isPhoneVerificationEnabled({required bool customer}) async =>
      false;
}
