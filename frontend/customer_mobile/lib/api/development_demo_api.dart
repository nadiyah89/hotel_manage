import 'dart:async';
import 'dart:convert';
import 'dart:io';

import '../configuration/customer_app_config.dart';

typedef DemoJson = Map<String, dynamic>;

class DemoApiError implements Exception {
  const DemoApiError(this.message, [this.status]);
  final String message;
  final int? status;
  @override
  String toString() => message;
}

abstract interface class DemoApiTransport {
  Future<DemoJson> request(
    String method,
    String path, {
    DemoJson? body,
    String? token,
  });
  void close();
}

/// Development-only transport; never a production-auth or API failure fallback.
class DevelopmentDemoApi implements DemoApiTransport {
  DevelopmentDemoApi(CustomerAppConfig config) : base = validate(config);
  final Uri base;
  final Set<HttpClient> active = {};
  static Uri validate(CustomerAppConfig c) {
    final u = Uri.tryParse(c.apiBaseUrl);
    if (!c.canRunDemo ||
        u == null ||
        u.host.isEmpty ||
        u.userInfo.isNotEmpty ||
        u.hasQuery ||
        u.hasFragment ||
        (u.path.isNotEmpty && u.path != '/') ||
        !(u.scheme == 'https' ||
            (u.scheme == 'http' &&
                const [
                  '127.0.0.1',
                  'localhost',
                  '10.0.2.2',
                ].contains(u.host)))) {
      throw const DemoApiError(
        'Set a Development Debug demo backend URL. HTTP is limited to loopback or Android emulator host.',
      );
    }
    return u;
  }

  @override
  Future<DemoJson> request(
    String method,
    String path, {
    DemoJson? body,
    String? token,
  }) async {
    final route = Uri.tryParse(path);
    final qrQuery = route?.path == '/demo/api/qr/context' &&
        route!.queryParametersAll.containsKey('code') &&
        route.queryParametersAll.keys.every((key) =>
            const {'code', 'bookingId'}.contains(key) &&
            route.queryParametersAll[key]!.length == 1);
    if (route == null ||
        route.hasScheme ||
        route.hasAuthority ||
        route.hasFragment ||
        !RegExp(r'^/demo/api/[A-Za-z0-9/-]+$').hasMatch(route.path) ||
        (route.hasQuery && !qrQuery)) {
      throw const DemoApiError('Invalid demo route.');
    }
    final client = HttpClient()
      ..connectionTimeout = const Duration(seconds: 15);
    active.add(client);
    final timer = Timer(
      const Duration(seconds: 15),
      () => client.close(force: true),
    );
    try {
      final r = await client.openUrl(method, base.resolve(path));
      r.followRedirects = false;
      r.headers.contentType = ContentType.json;
      if (token != null) r.headers.set('Authorization', 'Bearer $token');
      if (body != null) r.write(jsonEncode(body));
      final response = await r.close();
      final bytes = <int>[];
      await for (final chunk in response) {
        if (bytes.length + chunk.length > 1024 * 1024) {
          throw const DemoApiError('Demo response exceeds size limit.');
        }
        bytes.addAll(chunk);
      }
      final decoded = bytes.isEmpty
          ? <String, dynamic>{}
          : jsonDecode(utf8.decode(bytes)) as DemoJson;
      if (response.statusCode < 200 || response.statusCode >= 300) {
        throw DemoApiError(
          decoded['detail'] as String? ?? 'Demo request rejected.',
          response.statusCode,
        );
      }
      return decoded;
    } on DemoApiError {
      rethrow;
    } on FormatException {
      throw const DemoApiError('Invalid backend response.');
    } on TypeError {
      throw const DemoApiError('Unexpected backend contract.');
    } on IOException {
      throw const DemoApiError(
        'Cannot reach demo backend. Check URL and connection, then retry.',
      );
    } finally {
      timer.cancel();
      active.remove(client);
      client.close(force: true);
    }
  }

  @override
  void close() {
    for (final c in active.toList()) {
      c.close(force: true);
    }
    active.clear();
  }
}
