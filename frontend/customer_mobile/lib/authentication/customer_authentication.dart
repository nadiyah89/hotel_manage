class CustomerSignInInput {
  const CustomerSignInInput(this.displayName, this.email, this.phone);
  final String displayName, email, phone;
}

/// Application session, not a staff Identity token or an invented backend DTO.
class CustomerSession {
  const CustomerSession({
    required this.customerId,
    required this.displayName,
    required this.isDemo,
  });
  final String customerId, displayName;
  final bool isDemo;
  // Deliberately no bearer token, staff role, password or Firebase credential.
}

abstract interface class CustomerAuthenticationRepository {
  CustomerSession? get currentSession;
  Future<CustomerSession> signIn(CustomerSignInInput input);
  Future<CustomerSession?> restore();
  Future<void> signOut();
}

/// Real authentication stays unavailable until its backend contract is approved.
class UnavailableCustomerAuthentication
    implements CustomerAuthenticationRepository {
  @override
  CustomerSession? get currentSession => null;
  @override
  Future<CustomerSession> signIn(CustomerSignInInput input) =>
      Future.error(StateError('Customer authentication is not configured.'));
  @override
  Future<CustomerSession?> restore() async => null;
  @override
  Future<void> signOut() async {}
}
