import 'dart:async';
import 'dart:convert';
import 'dart:io';

import '../configuration/customer_app_config.dart';
import 'customer_api_contracts.dart';

typedef CustomerJson = Map<String, dynamic>;

class ProductionCustomerResponse {
  const ProductionCustomerResponse(this.status, this.body);
  final int status;
  final String body;
}

abstract interface class ProductionCustomerTransport {
  Future<ProductionCustomerResponse> send(
    String method,
    Uri uri, {
    String? token,
    CustomerJson? body,
  });
  void close();
}

class IoProductionCustomerTransport implements ProductionCustomerTransport {
  IoProductionCustomerTransport({this.timeout = const Duration(seconds: 15)});
  final Duration timeout;
  final Set<HttpClient> active = {};

  @override
  Future<ProductionCustomerResponse> send(
    String method,
    Uri uri, {
    String? token,
    CustomerJson? body,
  }) async {
    final client = HttpClient()..connectionTimeout = timeout;
    active.add(client);
    try {
      final request = await client.openUrl(method, uri).timeout(timeout);
      request.followRedirects = false;
      request.headers.set(HttpHeaders.acceptHeader, 'application/json');
      if (token != null) {
        request.headers.set(HttpHeaders.authorizationHeader, 'Bearer $token');
      }
      if (body != null) {
        request.headers.contentType = ContentType.json;
        request.write(jsonEncode(body));
      }
      final response = await request.close().timeout(timeout);
      final bytes = <int>[];
      await for (final chunk in response.timeout(timeout)) {
        if (bytes.length + chunk.length > 1024 * 1024) {
          throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
        }
        bytes.addAll(chunk);
      }
      return ProductionCustomerResponse(response.statusCode, utf8.decode(bytes));
    } finally {
      active.remove(client);
      client.close(force: true);
    }
  }

  @override
  void close() {
    for (final client in active.toList()) {
      client.close(force: true);
    }
    active.clear();
  }
}

/// A transport and contract adapter only. No fixture fallback, token issuance,
/// price calculation, booking cache or local financial state is provided.
/// A reviewed customer identity provider must supply the token separately.
class ProductionCustomerApi {
  ProductionCustomerApi(
    CustomerAppConfig config, {
    required this.customerToken,
    ProductionCustomerTransport? transport,
  }) : baseUri = _base(config.apiBaseUrl),
       _transport = transport ?? IoProductionCustomerTransport() {
    if (config.canRunDemo) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
  }

  final Uri baseUri;
  final String? Function() customerToken;
  final ProductionCustomerTransport _transport;

  static Uri _base(String value) {
    final uri = Uri.tryParse(value);
    if (uri == null || uri.scheme != 'https' || uri.host.isEmpty ||
        uri.userInfo.isNotEmpty || uri.hasQuery || uri.hasFragment) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
    return uri.replace(path: uri.path.endsWith('/') ? uri.path : '${uri.path}/');
  }

  Future<Object?> request(
    String method,
    String path, {
    CustomerJson? body,
    bool authenticated = true,
  }) async {
    if (!RegExp(r'^api/v1/customer/[A-Za-z0-9/_-]+$').hasMatch(path) ||
        !const ['GET', 'POST', 'PUT', 'DELETE'].contains(method)) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
    final token = authenticated ? customerToken() : null;
    if (authenticated && (token == null || token.trim().isEmpty)) {
      throw const CustomerApiException(CustomerApiErrorKind.unauthorized);
    }
    try {
      final response = await _transport.send(
        method,
        baseUri.resolve(path),
        token: token,
        body: body,
      );
      if (response.status < 200 || response.status >= 300) {
        throw CustomerApiException(
          switch (response.status) {
            401 => CustomerApiErrorKind.unauthorized,
            403 => CustomerApiErrorKind.forbidden,
            404 => CustomerApiErrorKind.notFound,
            400 || 422 => CustomerApiErrorKind.validation,
            _ => CustomerApiErrorKind.server,
          },
          statusCode: response.status,
        );
      }
      if (response.status == 204) return null;
      final value = jsonDecode(response.body);
      if (value is! CustomerJson && value is! List) {
        throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
      }
      return value;
    } on CustomerApiException {
      rethrow;
    } on TimeoutException {
      throw const CustomerApiException(CustomerApiErrorKind.timeout);
    } on SocketException {
      throw const CustomerApiException(CustomerApiErrorKind.network);
    } on IOException {
      throw const CustomerApiException(CustomerApiErrorKind.network);
    } on FormatException {
      throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
    }
  }

  Future<List<CustomerJson>> properties() async =>
      _list(await request('GET', 'api/v1/customer/properties', authenticated: false));
  Future<CustomerJson> property(int id) async =>
      _map(await request('GET', 'api/v1/customer/properties/$id', authenticated: false));
  Future<CustomerJson> availability(CustomerJson stay) async =>
      _map(await request('POST', 'api/v1/customer/availability', body: stay, authenticated: false));
  Future<CustomerJson> quote(CustomerJson input) async =>
      _map(await request('POST', 'api/v1/customer/quotes', body: input));
  Future<CustomerJson> hold(String quoteId, String requestKey) async =>
      _map(await request('POST', 'api/v1/customer/holds', body: {
        'quoteId': quoteId,
        'requestKey': requestKey,
      }));
  Future<void> releaseHold(String id) async {
    await request('DELETE', 'api/v1/customer/holds/${Uri.encodeComponent(id)}');
  }
  Future<CustomerJson> book(CustomerJson input) async =>
      _map(await request('POST', 'api/v1/customer/bookings', body: input));
  Future<List<CustomerJson>> bookings() async =>
      _list(await request('GET', 'api/v1/customer/bookings'));
  Future<CustomerJson> booking(String id) async =>
      _map(await request('GET', 'api/v1/customer/bookings/${Uri.encodeComponent(id)}'));
  Future<CustomerJson> requestCancellation(String id, String reason) async =>
      _map(await request('POST',
        'api/v1/customer/bookings/${Uri.encodeComponent(id)}/cancellation-requests',
        body: {'reason': reason}));
  Future<CustomerJson> profile() async =>
      _map(await request('GET', 'api/v1/customer/me'));
  Future<CustomerJson> updateProfile(String displayName, String? email) async =>
      _map(await request('PUT', 'api/v1/customer/me', body: {
        'displayName': displayName,
        'email': email,
      }));
  Future<CustomerJson> stay(String id) async =>
      _map(await request('GET', 'api/v1/customer/bookings/${Uri.encodeComponent(id)}/stay'));
  Future<CustomerJson> folio(String id) async =>
      _map(await request('GET', 'api/v1/customer/bookings/${Uri.encodeComponent(id)}/folio'));
  Future<List<CustomerJson>> documents(String id) async =>
      _list(await request('GET', 'api/v1/customer/bookings/${Uri.encodeComponent(id)}/documents'));
  Future<List<CustomerJson>> notifications() async =>
      _list(await request('GET', 'api/v1/customer/notifications'));

  static CustomerJson _map(Object? value) => value is CustomerJson
      ? value
      : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
  static List<CustomerJson> _list(Object? value) => value is List &&
          value.every((element) => element is CustomerJson)
      ? value.cast<CustomerJson>()
      : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);

  void close() => _transport.close();
}
