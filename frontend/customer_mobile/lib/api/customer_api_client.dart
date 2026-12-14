import 'dart:async';
import 'dart:convert';
import 'dart:io';

import '../configuration/customer_app_config.dart';
import 'customer_api_contracts.dart';

class CustomerApiResponse {
  const CustomerApiResponse(this.statusCode, this.body);
  final int statusCode;
  final String body;
}

abstract interface class CustomerApiTransport {
  Future<CustomerApiResponse> get(Uri uri);
  void close();
}

class IoCustomerApiTransport implements CustomerApiTransport {
  IoCustomerApiTransport({this.requestTimeout = const Duration(seconds: 15)});
  final Duration requestTimeout;
  final Set<HttpClient> _active = {};
  @override
  Future<CustomerApiResponse> get(Uri uri) async {
    final http = HttpClient()..connectionTimeout = requestTimeout;
    _active.add(http);
    var expired = false;
    final deadline = Timer(requestTimeout, () {
      expired = true;
      http.close(force: true);
    });
    try {
      final request = await http.getUrl(uri);
      request.followRedirects = false;
      request.headers.set(HttpHeaders.acceptHeader, 'application/json');
      final response = await request.close();
      final bytes = <int>[];
      await for (final chunk in response) {
        if (bytes.length + chunk.length > 1024 * 1024) {
          throw const CustomerApiException(
            CustomerApiErrorKind.invalidResponse,
          );
        }
        bytes.addAll(chunk);
      }
      return CustomerApiResponse(response.statusCode, utf8.decode(bytes));
    } catch (_) {
      if (expired) throw TimeoutException('Customer API request timed out.');
      rethrow;
    } finally {
      deadline.cancel();
      _active.remove(http);
      http.close(force: true);
    }
  }

  @override
  void close() {
    for (final http in _active.toList()) {
      http.close(force: true);
    }
    _active.clear();
  }
}

/// Read-only integration foundation: no booking/payment writes or staff login.
class CustomerApiClient {
  CustomerApiClient(
    CustomerAppConfig configuration, {
    CustomerApiTransport? transport,
    this.timeout = const Duration(seconds: 15),
  }) : baseUri = _base(configuration.apiBaseUrl),
       _transport =
           transport ?? IoCustomerApiTransport(requestTimeout: timeout) {
    if (configuration.canRunDemo || timeout <= Duration.zero) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
  }
  final Uri baseUri;
  final Duration timeout;
  final CustomerApiTransport _transport;

  static Uri _base(String value) {
    final uri = Uri.tryParse(value);
    if (uri == null ||
        uri.scheme != 'https' ||
        uri.host.isEmpty ||
        uri.userInfo.isNotEmpty ||
        uri.hasQuery ||
        uri.hasFragment) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
    return uri.replace(
      path: uri.path.endsWith('/') ? uri.path : '${uri.path}/',
    );
  }

  Future<T> read<T>(CustomerReadContract<T> contract) async {
    final path = contract.path;
    final parts = path.split('/');
    if (!RegExp(r'^api/v1/[A-Za-z0-9_-]+(?:/[A-Za-z0-9_-]+)*$')
            .hasMatch(path) ||
        parts.length < 3 ||
        const [
          'staff',
          'owner',
          'manager',
          'laundry',
        ].contains(parts[2].toLowerCase())) {
      throw const CustomerApiException(CustomerApiErrorKind.configuration);
    }
    try {
      final response = await _transport
          .get(baseUri.resolve(path))
          .timeout(timeout);
      if (response.statusCode < 200 || response.statusCode >= 300) {
        final kind = switch (response.statusCode) {
          401 => CustomerApiErrorKind.unauthorized,
          403 => CustomerApiErrorKind.forbidden,
          404 => CustomerApiErrorKind.notFound,
          400 || 422 => CustomerApiErrorKind.validation,
          _ => CustomerApiErrorKind.server,
        };
        throw CustomerApiException(kind, statusCode: response.statusCode);
      }
      final json = jsonDecode(response.body);
      if (json is! Map<String, dynamic>) {
        throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
      }
      return contract.decode(json);
    } on CustomerApiException {
      rethrow;
    } on TimeoutException {
      throw const CustomerApiException(CustomerApiErrorKind.timeout);
    } on SocketException {
      throw const CustomerApiException(CustomerApiErrorKind.network);
    } on HttpException {
      throw const CustomerApiException(CustomerApiErrorKind.network);
    } on IOException {
      throw const CustomerApiException(CustomerApiErrorKind.network);
    } on FormatException {
      throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
    } on TypeError {
      throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
    }
  }

  void close() => _transport.close();
}
