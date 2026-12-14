import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:customer_mobile/api/development_demo_api.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/models/customer_models.dart';
import 'package:customer_mobile/models/demo_invoice.dart';
import 'package:customer_mobile/repositories/development_demo_repository.dart';

void main() {
  test('Flutter repository and staff HTML share one real running database-free demo host', () async {
    final backend = Directory('../../backend').absolute.path;
    final dll = '$backend/bin/Debug/net8.0/Dotnetdashboard.dll';
    expect(
      File(dll).existsSync(),
      isTrue,
      reason: 'Build the Debug backend first; no download or build is performed by this test.',
    );
    final process = await Process.start('dotnet', [
      dll,
      '--environment',
      'Development',
      '--DevelopmentDemo:Enabled=true',
      '--urls',
      'http://127.0.0.1:0',
    ], workingDirectory: backend);
    final ready = Completer<String>();
    final codes = <String, String>{};
    final output = process.stdout
        .transform(utf8.decoder)
        .transform(const LineSplitter())
        .listen((line) {
          final code = RegExp(
            r'(\w+) access code \(expires on restart\): ([A-F0-9]+)',
          ).firstMatch(line);
          if (code != null) {
            codes[code[1]!] =
                code[2]!; // Ephemeral codes never printed or saved.
          }
          final url = RegExp(r'Now listening on: (http://127\.0\.0\.1:\d+)')
              .firstMatch(line);
          if (url != null && !ready.isCompleted) ready.complete(url[1]!);
        });
    final errors = process.stderr.drain<void>();
    unawaited(
      process.exitCode.then((code) {
        if (!ready.isCompleted) {
          ready.completeError(
            StateError('Demo backend exited before readiness: $code'),
          );
        }
      }),
    );
    DevelopmentDemoRepository? repo;
    final web = HttpClient();
    try {
      final url = await ready.future.timeout(const Duration(seconds: 30));
      final config = CustomerAppConfig(
        environment: CustomerEnvironment.development,
        demoEnabled: true,
        apiBaseUrl: url,
      );
      repo = DevelopmentDemoRepository(config);
      await repo.refreshCore();
      expect(repo.hotels.length, 2);
      await repo.enterDemoAccount(
        'Fictional Flutter guest',
        'demo@example.invalid',
        '9999999999',
        password: 'fictional-password',
        create: true,
      );
      expect((await repo.loadQrContext('DEMO-HOTEL'))['context'],
          'Hotel information and booking');
      final d = repo.draft(repo.hotels.first);
      d.room = d.hotel.rooms.first;
      d.plan = d.room!.plans.single;
      final today = repo.propertyToday;
      d.checkIn = day(today);
      d.checkOut = day(today).add(const Duration(days: 1));
      d.guestName = 'Fictional Flutter guest';
      d.phone = '9999999999';
      expect(await repo.loadAvailability(d), 2);
      final q = await repo.loadQuote(d);
      expect(q.total, 500000);
      expect(q.tax, 0);
      final booking = await repo.submitCore(d);
      expect(booking.id, startsWith('DEMO-'));
      expect(booking.payment, PaymentState.dueAtHotel);
      expect((await repo.submitCore(d)).id, booking.id);
      await expectLater(repo.loadQrContext('DEMO-ROOM-101', bookingId: booking.id),
          throwsA(isA<DemoApiError>()));
      await repo.signOut();
      await repo.enterDemoAccount('', 'demo@example.invalid', '',
          password: 'fictional-password');
      expect(repo.booking(booking.id).id, booking.id);

      Future<(int, String, String?)> request(
        String method,
        String path, {
        String? cookie,
        Map<String, String>? form,
      }) async {
        final r = await web.openUrl(method, Uri.parse(url).resolve(path));
        r.followRedirects = false;
        if (method == 'POST' && path == '/demo/front-desk/login') {
          r.headers.set('Origin', Uri.parse(url).origin);
        }
        if (cookie != null) r.headers.set('Cookie', cookie);
        if (form != null) {
          r.headers.contentType = ContentType(
            'application',
            'x-www-form-urlencoded',
          );
          r.write(Uri(queryParameters: form).query);
        }
        final response = await r.close();
        return (
          response.statusCode,
          await utf8.decoder.bind(response).join(),
          response.headers[HttpHeaders.setCookieHeader]
              ?.where((value) => value.startsWith('SharannOS.DevelopmentDemo.Staff='))
              .firstOrNull
              ?.split(';')
              .first,
        );
      }

      Future<String> login(String role) async {
        final result = await request(
          'POST',
          '/demo/front-desk/login',
          form: {'code': codes[role]!},
        );
        expect(result.$1, 302);
        return result.$3!;
      }

      final staff = await login('FrontDesk');
      final path = '/demo/front-desk/reservations/${booking.id}';
      final detail = await request('GET', path, cookie: staff);
      expect(detail.$1, 200);
      expect(detail.$2, contains(booking.id));
      final csrf = RegExp("name='csrf' value='([^']+)'")
          .firstMatch(detail.$2)![1]!;
      Future<void> op(
        String operation, [
        Map<String, String> data = const {},
      ]) async {
        final result = await request(
          'POST',
          path,
          cookie: staff,
          form: {'csrf': csrf, 'operation': operation, ...data},
        );
        expect(result.$1, 302);
      }

      await op('assign', {'rooms': 'DEMO-ROOM-101'});
      await op('checkin');
      await repo.refreshCore();
      expect(repo.booking(booking.id).state, BookingState.checkedIn);
      expect((await repo.loadQrContext('DEMO-ROOM-101', bookingId: booking.id))
          ['inStayServicesAvailable'], isTrue);
      final guestRequest = await repo.placeGuestRequest(booking.id, 'Extra pillow');
      expect((await repo.loadGuestRequests())['items'], isNotEmpty);
      final concierge = await login('Concierge');
      final guestPage = await request('GET', '/demo/guest-services', cookie: concierge);
      expect(guestPage.$2, contains('Extra pillow'));
      final guestCsrf = RegExp("name='csrf' value='([^']+)'").firstMatch(guestPage.$2)![1]!;
      expect((await request('POST', '/demo/guest-services/requests/${guestRequest['id']}',
          cookie: concierge, form: {'csrf': guestCsrf, 'status': 'In progress'})).$1, 302);
      expect((await request('POST', '/demo/guest-services/requests/${guestRequest['id']}',
          cookie: concierge, form: {'csrf': guestCsrf, 'status': 'Completed'})).$1, 302);
      expect(((await repo.loadGuestRequests())['items'] as List).first['status'], 'Completed');
      final manager = await login('HotelManager');
      final order = await repo.placeRoomServiceOrder(booking.id, 2);
      expect(order['totalMinor'], 20000);
      final kitchen = await login('KitchenChef');
      final kitchenPage = await request('GET', '/demo/kitchen', cookie: kitchen);
      expect(kitchenPage.$2, contains(order['id'] as String));
      final kitchenCsrf = RegExp("name='csrf' value='([^']+)'")
          .firstMatch(kitchenPage.$2)![1]!;
      Future<int> kitchenStep(String status, String cookie) async =>
          (await request('POST', '/demo/kitchen/orders/${order['id']}',
              cookie: cookie, form: {'csrf': kitchenCsrf, 'status': status})).$1;
      expect(await kitchenStep('Preparing', kitchen), 302);
      expect(await kitchenStep('Ready', kitchen), 302);
      expect(await kitchenStep('Delivered', kitchen), 403);
      final dining = await login('FnbService');
      final diningPage = await request('GET', '/demo/kitchen', cookie: dining);
      final diningCsrf = RegExp("name='csrf' value='([^']+)'")
          .firstMatch(diningPage.$2)![1]!;
      expect((await request('POST', '/demo/kitchen/orders/${order['id']}',
          cookie: dining,
          form: {'csrf': diningCsrf, 'status': 'Delivered'})).$1, 302);
      final folio = await repo.loadFolioInfo(booking.id);
      expect(folio['totalMinor'], 520000);
      expect(folio['balanceMinor'], 520000);
      await repo.refreshCore();
      expect(DemoInvoice.fromBooking(repo.booking(booking.id)).total, 520000);
      expect(
        (await request('GET', '/demo/hotel', cookie: manager)).$2,
        contains('Checked in'),
      );
      await op('payment', {
        'amount': '520000',
        'description': 'Fictional cash simulation',
        'key': DevelopmentDemoRepository.key(),
      });
      await op('checkout');
      await repo.refreshCore();
      expect(repo.booking(booking.id).state, BookingState.completed);
      final invoice = DemoInvoice.fromBooking(repo.booking(booking.id));
      expect(invoice.total, 520000);
      expect(invoice.paid, 520000);
      expect(invoice.outstanding, 0);
      final accounts = await login('Accounts');
      expect(
        (await request('GET', '/demo/accounts', cookie: accounts)).$2,
        contains(booking.id),
      );
      expect(
        (await request('GET', '$path/invoice', cookie: accounts)).$2,
        contains('NOT A VALID TAX INVOICE'),
      );
      expect((await request('GET', path, cookie: accounts)).$1, 403);
      final platform = await login('SharannOSSuperAdmin');
      expect(
        (await request('GET', '/demo/platform', cookie: platform)).$1,
        200,
      );
      expect((await request('GET', path, cookie: platform)).$1, 403);
      final organization = await login('OrganizationAdmin');
      final organizationPage = await request(
        'GET',
        '/demo/organization',
        cookie: organization,
      );
      expect(organizationPage.$2, contains('DEMO Jaipur'));
      expect(organizationPage.$2, isNot(contains('DEMO Udaipur')));

      final other = DevelopmentDemoApi(config);
      try {
        final s = await other.request(
          'POST',
          '/demo/api/session',
          body: {'displayName': 'Other fictional guest'},
        );
        await expectLater(
          other.request(
            'GET',
            '/demo/api/bookings/${booking.id}',
            token: s['token'] as String,
          ),
          throwsA(isA<DemoApiError>().having((e) => e.status, 'status', 404)),
        );
        await expectLater(
          other.request(
            'POST',
            '/demo/api/bookings/${booking.id}/cancel',
            token: s['token'] as String,
            body: {'value': 'wrong owner'},
          ),
          throwsA(isA<DemoApiError>().having((e) => e.status, 'status', 404)),
        );
      } finally {
        other.close();
      }
      final online = repo.draft(d.hotel)
        ..room = d.room
        ..plan = d.plan
        ..checkIn = d.checkIn
        ..checkOut = d.checkOut
        ..guestName = d.guestName
        ..phone = d.phone
        ..paymentMethod = 'Simulated online';
      await repo.loadQuote(online);
      final onlineBooking = await repo.submitCore(online);
      await repo.simulateCore(onlineBooking.id, PaymentState.failed);
      await repo.retryCore(onlineBooking.id);
      await repo.simulateCore(onlineBooking.id, PaymentState.paid);
      expect(repo.booking(onlineBooking.id).payment, PaymentState.paid);
      await repo.cancelCore(onlineBooking.id, 'Fictional demo cancellation');
      expect(repo.booking(onlineBooking.id).state, BookingState.cancelled);
      await repo.signOut();
      expect(repo.bookings, isEmpty);
    } finally {
      repo?.dispose();
      web.close(force: true);
      process.kill();
      await process.exitCode.timeout(const Duration(seconds: 10));
      await output.cancel();
      await errors;
    }
  }, timeout: const Timeout(Duration(seconds: 90)));

  test('demo transport rejects production, release-equivalent configuration and arbitrary HTTP hosts', () {
    expect(
      () => DevelopmentDemoApi(
        const CustomerAppConfig(apiBaseUrl: 'http://127.0.0.1:5086'),
      ),
      throwsA(isA<DemoApiError>()),
    );
    expect(
      () => DevelopmentDemoApi(
        const CustomerAppConfig(
          environment: CustomerEnvironment.development,
          demoEnabled: true,
          apiBaseUrl: 'http://192.168.1.10:5086',
        ),
      ),
      throwsA(isA<DemoApiError>()),
    );
    expect(
      DevelopmentDemoApi.validate(
        const CustomerAppConfig(
          environment: CustomerEnvironment.development,
          demoEnabled: true,
          apiBaseUrl: 'http://10.0.2.2:5086',
        ),
      ).host,
      '10.0.2.2',
    );
  });
}
