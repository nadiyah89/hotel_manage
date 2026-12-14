import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:customer_mobile/api/customer_api_client.dart';
import 'package:customer_mobile/api/customer_api_contracts.dart';
import 'package:customer_mobile/authentication/customer_authentication.dart';
import 'package:customer_mobile/authentication/demo_customer_authentication.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/navigation/customer_app.dart';
import 'package:customer_mobile/repositories/demo_repository.dart';

class FakeTransport implements CustomerApiTransport {
  FakeTransport(this.respond);
  final Future<CustomerApiResponse> Function() respond;
  final List<Uri> requests = [];
  @override
  Future<CustomerApiResponse> get(Uri uri) {
    requests.add(uri);
    return respond();
  }

  @override
  void close() {}
}

void main() {
  const demo = CustomerAppConfig.developmentDemo();
  const api = CustomerAppConfig(
    apiBaseUrl: 'https://example.invalid/customer-app/',
  );
  final fixture = CustomerReadContract<int>(
    path: 'api/v1/fixture', // Controlled transport fixture, not an advertised backend route.
    decode: (json) => json['value'] as int,
  );

  test(
    'demo requires explicit development/debug and never profile or release',
    () {
      expect(const CustomerAppConfig().canRunDemo, isFalse);
      expect(demo.canRunDemo, isTrue);
      expect(demo.permitsDemoForBuild(debugBuild: false), isFalse);
      expect(
        const CustomerAppConfig(
          environment: CustomerEnvironment.staging,
          demoEnabled: true,
        ).canRunDemo,
        isFalse,
      );
      expect(const CustomerAppConfig(demoEnabled: true).canRunDemo, isFalse);
      expect(
        () => DemoCustomerAuthentication(const CustomerAppConfig()),
        throwsStateError,
      );
      expect(
        () => DemoRepository(configuration: const CustomerAppConfig()),
        throwsStateError,
      );
    },
  );

  test(
    'demo identity is local, restores only in memory and logs out',
    () async {
      final auth = DemoCustomerAuthentication(demo);
      expect(await auth.restore(), isNull);
      final session = await auth.signIn(
        const CustomerSignInInput(
          'Demo guest',
          'demo@example.invalid',
          '9999999999',
        ),
      );
      expect(session.isDemo, isTrue);
      expect(session.customerId, 'demo-customer');
      expect(await auth.restore(), same(session));
      expect(await DemoCustomerAuthentication(demo).restore(), isNull);
      await auth.signOut();
      expect(auth.currentSession, isNull);
      final unavailable = UnavailableCustomerAuthentication();
      await expectLater(
        unavailable.signIn(const CustomerSignInInput('Demo', '', '')),
        throwsStateError,
      );
      expect(unavailable.currentSession, isNull);
    },
  );

  testWidgets(
    'production and default app show no demo screens or sign-in fallback',
    (tester) async {
      await tester.pumpWidget(
        const CustomerApp(configuration: CustomerAppConfig(demoEnabled: true)),
      );
      await tester.pumpAndSettle();
      expect(
        find.text('Customer services are not enabled in this build.'),
        findsOneWidget,
      );
      expect(find.text('Explore'), findsNothing);
      expect(find.textContaining('DEVELOPMENT DEMO'), findsNothing);
    },
  );

  testWidgets(
    'explicit development keeps the existing four-tab demo navigation',
    (tester) async {
      await tester.pumpWidget(const CustomerApp(configuration: demo));
      await tester.pumpAndSettle();
      for (final label in ['Explore', 'Bookings', 'My stay', 'Account']) {
        expect(find.text(label), findsOneWidget);
      }
      expect(find.textContaining('DEVELOPMENT DEMO'), findsOneWidget);
    },
  );

  test(
    'typed JSON reads preserve configured base path without network access',
    () async {
      final transport = FakeTransport(
        () async => const CustomerApiResponse(200, '{"value":7}'),
      );
      final client = CustomerApiClient(api, transport: transport);
      expect(await client.read(fixture), 7);
      expect(
        transport.requests.single.toString(),
        'https://example.invalid/customer-app/api/v1/fixture',
      );
      client.close();
      final problem = BackendProblem.fromJson({
        'message': 'Denied',
        'status': 403,
      });
      expect(problem.status, 403);
    },
  );

  test(
    'unsafe URL and staff endpoints are rejected before transport',
    () async {
      for (final url in [
        '',
        'http://127.0.0.1:5086',
        'https://user:password@example.invalid',
        'https://example.invalid/#fragment',
      ]) {
        expect(
          () => CustomerApiClient(CustomerAppConfig(apiBaseUrl: url)),
          throwsA(isA<CustomerApiException>()),
        );
      }
      final transport = FakeTransport(
        () async => const CustomerApiResponse(200, '{}'),
      );
      final client = CustomerApiClient(api, transport: transport);
      for (final path in [
        'https://other.invalid/api/v1/fixture',
        '../api/v1/fixture',
        'api/v1/staff/me',
        'api/v1/owner/dashboard',
        'Booking/CreateBooking',
      ]) {
        await expectLater(
          client.read(CustomerReadContract(path: path, decode: (json) => json)),
          throwsA(isA<CustomerApiException>()),
        );
      }
      expect(transport.requests, isEmpty);
      client.close();
    },
  );

  test('API failures stay typed and cannot become demo results', () async {
    for (final entry in {
      401: CustomerApiErrorKind.unauthorized,
      403: CustomerApiErrorKind.forbidden,
      404: CustomerApiErrorKind.notFound,
      503: CustomerApiErrorKind.server,
    }.entries) {
      final client = CustomerApiClient(
        api,
        transport: FakeTransport(
          () async => CustomerApiResponse(entry.key, 'private failure details'),
        ),
      );
      await expectLater(
        client.read(fixture),
        throwsA(
          isA<CustomerApiException>().having(
            (e) => e.kind,
            'kind',
            entry.value,
          ),
        ),
      );
      client.close();
    }
    final malformed = CustomerApiClient(
      api,
      transport: FakeTransport(
        () async => const CustomerApiResponse(200, '<html>not JSON</html>'),
      ),
    );
    await expectLater(
      malformed.read(fixture),
      throwsA(
        isA<CustomerApiException>().having(
          (e) => e.kind,
          'kind',
          CustomerApiErrorKind.invalidResponse,
        ),
      ),
    );
    malformed.close();
    final slow = CustomerApiClient(
      api,
      transport: FakeTransport(() => Completer<CustomerApiResponse>().future),
      timeout: const Duration(milliseconds: 1),
    );
    await expectLater(
      slow.read(fixture),
      throwsA(
        isA<CustomerApiException>().having(
          (e) => e.kind,
          'kind',
          CustomerApiErrorKind.timeout,
        ),
      ),
    );
    slow.close();
  });
}
