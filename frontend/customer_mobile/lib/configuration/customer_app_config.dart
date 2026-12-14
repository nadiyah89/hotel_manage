import 'package:flutter/foundation.dart';

enum CustomerEnvironment { development, staging, production }

final class CustomerAppConfig {
  const CustomerAppConfig({
    this.environment = CustomerEnvironment.production,
    this.demoEnabled = false,
    this.apiBaseUrl = '',
  });

  const CustomerAppConfig.developmentDemo()
    : environment = CustomerEnvironment.development,
      demoEnabled = true,
      apiBaseUrl = 'http://127.0.0.1:5086';

  factory CustomerAppConfig.fromEnvironment() {
    const name = String.fromEnvironment(
      'CUSTOMER_APP_ENV',
      defaultValue: 'production',
    );
    return CustomerAppConfig(
      environment: switch (name) {
        'development' => CustomerEnvironment.development,
        'staging' => CustomerEnvironment.staging,
        _ => CustomerEnvironment.production,
      },
      demoEnabled: const bool.fromEnvironment('CUSTOMER_DEMO_ENABLED'),
      apiBaseUrl: const String.fromEnvironment(
        'CUSTOMER_API_BASE_URL',
        defaultValue: 'http://127.0.0.1:5086',
      ),
    );
  }

  final CustomerEnvironment environment;
  final bool demoEnabled;
  final String apiBaseUrl;

  bool permitsDemoForBuild({required bool debugBuild}) =>
      debugBuild &&
      environment == CustomerEnvironment.development &&
      demoEnabled;

  bool get canRunDemo => permitsDemoForBuild(debugBuild: kDebugMode);
}
