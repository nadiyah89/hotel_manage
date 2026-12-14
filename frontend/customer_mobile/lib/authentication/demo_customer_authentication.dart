import '../configuration/customer_app_config.dart';
import 'customer_authentication.dart';

/// Process-local persona only; cannot issue credentials for any backend.
class DemoCustomerAuthentication implements CustomerAuthenticationRepository {
  DemoCustomerAuthentication(this.configuration) {
    if (!configuration.canRunDemo) {
      throw StateError(
        'Demo authentication requires an explicit debug development mode.',
      );
    }
  }
  final CustomerAppConfig configuration;
  CustomerSession? _session;
  @override
  CustomerSession? get currentSession => _session;
  @override
  Future<CustomerSession> signIn(CustomerSignInInput input) async {
    if (!configuration.canRunDemo || input.displayName.trim().isEmpty) {
      throw StateError('Demo authentication is unavailable.');
    }
    return _session = CustomerSession(
      customerId: 'demo-customer',
      displayName: input.displayName.trim(),
      isDemo: true,
    );
  }

  @override
  Future<CustomerSession?> restore() async => _session;
  @override
  Future<void> signOut() async => _session = null;
}
