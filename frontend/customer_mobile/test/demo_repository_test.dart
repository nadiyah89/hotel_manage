import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter_test/flutter_test.dart';
import 'package:customer_mobile/models/customer_models.dart';
import 'package:customer_mobile/mock_data/demo_catalog.dart';
import 'package:customer_mobile/repositories/demo_repository.dart';

final today = day(DateTime.now());
BookingDraft validDraft(DemoRepository repo, {bool online = false}) {
  final d = repo.draft(demoHotels.first);
  d.room = d.hotel.rooms.first;
  d.plan = d.room!.plans.first;
  d.checkIn = today.add(const Duration(days: 10));
  d.checkOut = today.add(const Duration(days: 12));
  d.guestName = 'Fictional Guest';
  d.phone = '9999999999';
  d.email = 'guest@example.invalid';
  d.paymentMethod = online ? 'Cashfree demo' : 'Pay at Hotel';
  return d;
}

void main() {
  late DemoRepository repo;
  setUp(() => repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo()));
  tearDown(() => repo.dispose());

  test('discovery search, city/facility filters, sort and empty results', () {
    expect(repo.discover(query: 'jaipur').single.id, 'jaipur');
    expect(
      repo.discover(city: 'Udaipur', facility: 'Pool').single.id,
      'udaipur',
    );
    expect(repo.discover(city: 'Udaipur', facility: 'Spa'), isEmpty);
    expect(repo.discover(query: 'no-such-hotel'), isEmpty);
    final prices = repo
        .discover(priceAscending: true)
        .map(
          (h) => h.rooms
              .expand((r) => r.plans)
              .map((p) => p.nightlyPaise)
              .reduce((a, b) => a < b ? a : b),
        )
        .toList();
    expect(prices, orderedEquals([...prices]..sort()));
  });

  test(
    'no implicit rate plan and strict date/occupancy/availability validation',
    () {
      final d = validDraft(repo);
      d.plan = null;
      expect(() => repo.validateStay(d), throwsStateError);
      d.plan = d.room!.plans.first;
      d.checkOut = d.checkIn;
      expect(() => repo.validateStay(d), throwsStateError);
      d.checkOut = d.checkIn.add(const Duration(days: 2));
      d.adults = 3;
      expect(() => repo.validateStay(d), throwsStateError);
      d.adults = 1;
      d.room = d.hotel.rooms.last;
      d.plan = d.room!.plans.first;
      expect(() => repo.validateStay(d), throwsStateError);
    },
  );

  test(
    'five enhancement bases match legacy formulas, request-only is not charged',
    () {
      final d = validDraft(repo)
        ..adults = 2
        ..children = 1;
      for (final e in demoEnhancements) {
        d.enhancements[e.id] = 2;
      }
      final q = repo.quote(d), lines = q.lines;
      expect(lines.first.base, 450000 * 2);
      expect(
        lines.firstWhere((l) => l.title.startsWith('Airport')).base,
        180000 * 2,
      );
      expect(
        lines.firstWhere((l) => l.title.startsWith('Reserved')).base,
        25000 * 2 * 2,
      );
      expect(
        lines.firstWhere((l) => l.title.startsWith('Welcome')).base,
        40000 * 3 * 2,
      );
      expect(
        lines.firstWhere((l) => l.title.startsWith('Dinner')).base,
        90000 * 3 * 2 * 2,
      );
      expect(lines.where((l) => l.requestOnly).length, 3);
      expect(
        lines.where((l) => l.requestOnly).every((l) => l.total == 0),
        isTrue,
      );
      expect(q.total, q.subtotal + q.tax);
    },
  );

  test('GST threshold, half-up paise rounding and CGST/SGST/IGST balance', () {
    final d = validDraft(repo);
    expect(repo.quote(d).lines.first.taxBps, 1200);
    d.room = d.hotel.rooms[1];
    d.plan = d.room!.plans.single;
    expect(repo.quote(d).lines.first.taxBps, 1800);
    final q = DemoQuote([const PriceLine('Odd tax', 101, 500)], false);
    expect(q.tax, 5);
    expect(q.cgst, 3);
    expect(q.sgst, 2);
    final inter = DemoQuote(q.lines, true);
    expect(inter.total, q.total);
    expect(inter.igst, q.tax);
    expect(inter.cgst + inter.sgst, 0);
  });

  test('idempotent local submission and immutable quote/contact snapshots', () {
    final d = validDraft(repo)
      ..company = 'Fictional company'
      ..gstin = '27ABCDE1234F1Z5';
    final before = repo.bookings.length;
    final b = repo.submit(d);
    expect(identical(repo.submit(d), b), isTrue);
    expect(repo.bookings.length, before + 1);
    d.guestName = 'Changed';
    d.plan = d.room!.plans.last;
    d.enhancements['transfer'] = 3;
    expect(b.guestName, 'Fictional Guest');
    expect(b.planName, 'Room only');
    expect(b.company, 'Fictional company');
    expect(b.gstin, '27ABCDE1234F1Z5');
    expect(b.quote.lines.length, 1);
    expect(b.state, BookingState.confirmed);
  });

  test('last-room attempts, checkout-exclusive capacity and cancellation release once', () {
    final records = [for (var i = 0; i < 3; i++) repo.submit(validDraft(repo))];
    final d = validDraft(repo);
    expect(repo.available(d.hotel, d.room!, d.checkIn, d.checkOut), 0);
    expect(() => repo.submit(d), throwsStateError);
    expect(
      repo.available(
        d.hotel,
        d.room!,
        d.checkOut,
        d.checkOut.add(const Duration(days: 1)),
      ),
      3,
    );
    repo.cancelBooking(records.first.id, 'Demo change of plans');
    expect(repo.available(d.hotel, d.room!, d.checkIn, d.checkOut), 1);
    expect(
      () => repo.cancelBooking(records.first.id, 'Again'),
      throwsStateError,
    );
    expect(repo.available(d.hotel, d.room!, d.checkIn, d.checkOut), 1);
  });

  test('Cashfree simulation pending blocks retry; failure/retry/success is explicit', () {
    final b = repo.submit(validDraft(repo, online: true));
    expect(b.state, BookingState.pending);
    repo.paymentOutcome(b.id, PaymentState.pending);
    expect(() => repo.retryPayment(b.id), throwsStateError);
    repo.paymentOutcome(b.id, PaymentState.failed);
    expect(
      () => repo.paymentOutcome(b.id, PaymentState.paid),
      throwsStateError,
    );
    repo.retryPayment(b.id);
    expect(b.payment, PaymentState.ready);
    repo.paymentOutcome(b.id, PaymentState.paid);
    expect(b.state, BookingState.confirmed);
    expect(
      () => repo.paymentOutcome(b.id, PaymentState.paid),
      throwsStateError,
    );
    repo.cancelBooking(b.id, 'Local cancellation');
    expect(b.payment, PaymentState.paid); // No invented refund.
  });

  test('expired checkout releases local inventory and cannot be replayed', () {
    final d = validDraft(repo, online: true),
        b = repo.submit(validDraft(repo, online: true));
    repo.paymentOutcome(b.id, PaymentState.expired);
    expect(b.state, BookingState.expired);
    expect(repo.available(d.hotel, d.room!, d.checkIn, d.checkOut), 3);
    expect(() => repo.retryPayment(b.id), throwsStateError);
    expect(
      () => repo.paymentOutcome(b.id, PaymentState.paid),
      throwsStateError,
    );
  });

  test('customer ownership lookup refuses unknown booking/order/request', () {
    expect(() => repo.booking('another-customer-booking'), throwsStateError);
    expect(() => repo.order('another-customer-order'), throwsStateError);
    expect(() => repo.request('another-customer-request'), throwsStateError);
  });

  test(
    'legacy QR room request remains pending and rejects an occupied room',
    () {
      final d = validDraft(repo)..room = demoHotels.first.rooms[1];
      d.plan = d.room!.plans.single;
      d.checkIn = today;
      d.checkOut = today.add(const Duration(days: 1));
      expect(() => repo.submit(d, roomRequest: true), throwsStateError);
      d.checkIn = today.add(const Duration(days: 3));
      d.checkOut = today.add(const Duration(days: 4));
      final b = repo.submit(d, roomRequest: true);
      expect(b.state, BookingState.pending);
      expect(b.payment, PaymentState.dueAtHotel);
      expect(b.timeline.single, contains('not confirmed'));
    },
  );

  test(
    'invalid, expired and revoked demo access never retain resident access',
    () {
      for (final code in ['INVALID', 'EXPIRED', 'REVOKED']) {
        repo.openPortal('DEMO-ROOM-101');
        expect(() => repo.openPortal(code), throwsStateError);
        expect(repo.access, isNull);
      }
    },
  );

  for (final code in [
    'DEMO-HOTEL',
    'DEMO-VENUE',
    'DEMO-TABLE-4',
    'DEMO-ROOM-IDLE',
    'DEMO-DISABLED',
  ]) {
    test('$code cannot submit resident requests or room-billed orders', () {
      repo.openPortal(code);
      expect(
        () => repo.requestService('Laundry', 'One shirt'),
        throwsStateError,
      );
      expect(
        () => repo.placeOrder(
          {demoMenu.first: 1},
          '',
          'Bill to Room',
          'scope-test',
        ),
        throwsStateError,
      );
      expect(repo.orders, isEmpty);
      expect(repo.requests, isEmpty);
    });
  }

  test('food cart limits, sold-out rejection, idempotency and immutable quantities', () {
    repo.openPortal('DEMO-ROOM-101');
    expect(
      () => repo.placeOrder({}, '', 'Bill to Room', 'a'),
      throwsStateError,
    );
    expect(
      () => repo.placeOrder({demoMenu.last: 1}, '', 'Bill to Room', 'b'),
      throwsStateError,
    );
    expect(
      () => repo.placeOrder({demoMenu.first: 21}, '', 'Bill to Room', 'c'),
      throwsStateError,
    );
    final cart = {demoMenu.first: 2};
    final o = repo.placeOrder(
      cart,
      'Fictional preference',
      'Bill to Room',
      'one',
    );
    cart.clear();
    expect(o.items.values.single, 2);
    expect(
      identical(
        repo.placeOrder({demoMenu.first: 2}, '', 'Bill to Room', 'one'),
        o,
      ),
      isTrue,
    );
    expect(repo.orders.length, 1);
    expect(repo.roomFolio, o.total);
  });

  test(
    'UPI reference is never proof of payment; explicit failure/retry/success',
    () {
      repo.openPortal('DEMO-TABLE-4');
      final o = repo.placeOrder({demoMenu.first: 1}, '', 'UPI QR', 'upi');
      repo.verifyOrder(o.id, 'DEMO-REFERENCE');
      expect(o.payment, contains('pending'));
      expect(o.payment, isNot(contains('Simulated paid')));
      repo.failOrderPayment(o.id);
      expect(o.payment, contains('failed'));
      repo.retryOrderPayment(o.id);
      expect(o.payment, contains('Awaiting'));
      repo.simulateOrderPaid(o.id);
      expect(o.payment, startsWith('Simulated paid'));
      expect(() => repo.verifyOrder(o.id, 'another'), throwsStateError);
      expect(repo.roomFolio, 0);
    },
  );

  test('tray pickup requires a delivered room order and is single use', () {
    repo.openPortal('DEMO-ROOM-101');
    final o = repo.placeOrder({demoMenu.first: 1}, '', 'Bill to Room', 'tray');
    expect(() => repo.trayPickup(o.id), throwsStateError);
    for (var i = 0; i < 3; i++) {
      repo.updateOrder(o.id);
    }
    expect(o.status, 'Delivered');
    repo.trayPickup(o.id);
    expect(o.trayRequested, isTrue);
    expect(() => repo.trayPickup(o.id), throwsStateError);
  });

  test(
    'laundry/spa requests, past appointment rejection and status tracking',
    () {
      repo.openPortal('DEMO-ROOM-101');
      expect(
        () => repo.requestService(
          'Spa',
          'Massage',
          appointment: DateTime.now().subtract(const Duration(hours: 1)),
        ),
        throwsStateError,
      );
      final r = repo.requestService('Laundry', '2 shirts', estimate: 23600);
      final spa = repo.requestService(
        'Spa',
        'Relaxation',
        appointment: DateTime.now().add(const Duration(days: 1)),
      );
      expect(r.estimate, 23600);
      expect(spa.status, 'Requested');
      for (var i = 0; i < 3; i++) {
        repo.advanceRequest(r.id);
      }
      expect(r.status, 'Completed');
      expect(r.timeline.length, 4);
    },
  );

  test('profile validation, notification read state and demo logout', () async {
    expect(DemoRepository.phoneError('123'), isNotNull);
    expect(DemoRepository.emailError('bad'), isNotNull);
    expect(DemoRepository.gstError('bad'), isNotNull);
    repo.saveProfile('Demo Name', 'demo@example.invalid', '9999999999', '', '');
    await repo.enterDemoAccount('Demo Name', 'demo@example.invalid', '9999999999');
    expect(repo.signedIn, isTrue);
    expect(repo.unread, greaterThan(0));
    repo.readAll();
    expect(repo.unread, 0);
    repo.openPortal('DEMO-ROOM-101');
    await repo.signOut();
    expect(repo.access, isNull);
    expect(repo.signedIn, isFalse);
  });

  test(
    'official launcher has density-correct padded icons and adaptive safe area',
    () async {
      for (final entry in {
        'mdpi': 48,
        'hdpi': 72,
        'xhdpi': 96,
        'xxhdpi': 144,
        'xxxhdpi': 192,
      }.entries) {
        final codec = await ui.instantiateImageCodec(
          File('android/app/src/main/res/mipmap-${entry.key}/ic_launcher.png')
              .readAsBytesSync(),
        );
        final image = (await codec.getNextFrame()).image;
        expect(image.width, entry.value);
        expect(image.height, entry.value);
        final pixels = (await image.toByteData())!;
        expect(pixels.buffer.asUint8List().take(4), [250, 248, 245, 255]);
        image.dispose();
        codec.dispose();
      }
      final foregroundCodec = await ui.instantiateImageCodec(
        File('android/app/src/main/res/drawable/brand_launcher.png')
            .readAsBytesSync(),
      );
      final foreground = (await foregroundCodec.getNextFrame()).image;
      expect(foreground.width, 432);
      final rgba = (await foreground.toByteData())!.buffer.asUint8List();
      for (var y = 0; y < 432; y++) {
        for (var x = 0; x < 432; x++) {
          if (x < 124 || x >= 308 || y < 124 || y >= 308) {
            expect(rgba[(y * 432 + x) * 4 + 3], 0);
          }
        }
      }
      foreground.dispose();
      foregroundCodec.dispose();
      expect(
        File('android/app/src/main/res/mipmap-anydpi-v26/ic_launcher.xml')
            .readAsStringSync(),
        contains('adaptive-icon'),
      );
      expect(
        File('android/app/src/main/AndroidManifest.xml').readAsStringSync(),
        contains('SharannOS Demo'),
      );
      expect(
        File('assets/branding/logo.png').readAsBytesSync(),
        orderedEquals(
          File('../../backend/wwwroot/uploads/brand/sharannos-logo-transparent.png')
              .readAsBytesSync(),
        ),
      );
    },
  );
}
