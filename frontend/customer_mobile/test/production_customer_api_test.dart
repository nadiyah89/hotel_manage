import 'package:customer_mobile/api/customer_api_contracts.dart';
import 'package:customer_mobile/api/production_customer_api.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/repositories/production_customer_repository.dart';
import 'package:flutter_test/flutter_test.dart';

class FakeProductionTransport implements ProductionCustomerTransport {
  final calls = <(String, Uri, String?, CustomerJson?)>[];
  ProductionCustomerResponse response = const ProductionCustomerResponse(200, '{}');

  @override
  Future<ProductionCustomerResponse> send(
    String method,
    Uri uri, {
    String? token,
    CustomerJson? body,
  }) async {
    calls.add((method, uri, token, body));
    return response;
  }

  @override
  void close() {}
}

void main() {
  const config = CustomerAppConfig(
    environment: CustomerEnvironment.production,
    apiBaseUrl: 'https://customer.example.test/',
  );

  test('public discovery uses production route and does not send customer token', () async {
    final transport = FakeProductionTransport()
      ..response = const ProductionCustomerResponse(200, '[{"id":7}]');
    final api = ProductionCustomerApi(config, customerToken: () => null, transport: transport);
    expect((await api.properties()).single['id'], 7);
    expect(transport.calls.single.$1, 'GET');
    expect(transport.calls.single.$2.toString(), 'https://customer.example.test/api/v1/customer/properties');
    expect(transport.calls.single.$3, isNull);
  });

  test('private booking route requires an externally supplied customer token', () async {
    final transport = FakeProductionTransport();
    final api = ProductionCustomerApi(config, customerToken: () => null, transport: transport);
    await expectLater(api.bookings(), throwsA(isA<CustomerApiException>()));
    expect(transport.calls, isEmpty);
    final signed = ProductionCustomerApi(config, customerToken: () => 'verified-token', transport: transport);
    transport.response = const ProductionCustomerResponse(200, '[{"id":"b-1"}]');
    expect((await signed.bookings()).single['id'], 'b-1');
    expect(transport.calls.single.$3, 'verified-token');
  });

  test('server unavailable and malformed responses cannot fall back to local data', () async {
    final transport = FakeProductionTransport()
      ..response = const ProductionCustomerResponse(503, '{"title":"Unavailable"}');
    final api = ProductionCustomerApi(config, customerToken: () => 'verified-token', transport: transport);
    await expectLater(api.bookings(), throwsA(isA<CustomerApiException>()
        .having((error) => error.statusCode, 'statusCode', 503)));
    transport.response = const ProductionCustomerResponse(200, '{"wrong":"shape"}');
    await expectLater(api.bookings(), throwsA(isA<CustomerApiException>()));
  });

  test('production client rejects insecure base URL and unrelated paths', () async {
    expect(() => ProductionCustomerApi(
      const CustomerAppConfig(apiBaseUrl: 'http://127.0.0.1:5086'),
      customerToken: () => null,
    ), throwsA(isA<CustomerApiException>()));
    final api = ProductionCustomerApi(config, customerToken: () => 'verified-token',
      transport: FakeProductionTransport());
    await expectLater(api.request('GET', 'api/v1/staff/me'),
      throwsA(isA<CustomerApiException>()));
    await expectLater(api.request('GET', 'api/v1/customer/bookings/../me'),
      throwsA(isA<CustomerApiException>()));
  });

  test('repository parses server projections without calculating prices', () async {
    final transport = FakeProductionTransport()
      ..response = const ProductionCustomerResponse(200,
        '[{"id":7,"organizationId":2,"name":"Hotel","city":"Jaipur",'
        '"address":"Demo address","currency":"INR","categories":['
        '{"id":4,"name":"Suite","description":"Suite",'
        '"maxAdults":2,"maxChildren":1,"facilities":["Wi-Fi"],"media":[]}]}]');
    final repo = ProductionCustomerRepository(ProductionCustomerApi(config,
      customerToken: () => 'verified-token', transport: transport));
    final properties = await repo.properties();
    expect(properties.single.organizationId, 2);
    expect(properties.single.categories.single.facilities, ['Wi-Fi']);
    transport.response = const ProductionCustomerResponse(200,
      '{"id":"q-1","currency":"INR","subtotalMinor":500000,'
      '"taxMinor":60000,"totalMinor":560000,"cancellationTerms":"Configured",'
      '"expiresAt":"2026-12-13T12:00:00Z"}');
    final quote = await repo.quote({'stay': {'propertyId': 7}});
    expect(quote.totalMinor, 560000);
    expect(quote.taxMinor, 60000);
    expect(transport.calls.last.$3, 'verified-token');
  });
}
