import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:customer_mobile/navigation/customer_app.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/models/customer_models.dart';
import 'package:customer_mobile/mock_data/demo_catalog.dart';
import 'package:customer_mobile/repositories/demo_repository.dart';
import 'package:customer_mobile/screens/booking_screens.dart';
import 'package:customer_mobile/screens/bookings_screens.dart';
import 'package:customer_mobile/screens/discovery_screens.dart';
import 'package:customer_mobile/screens/extras_screens.dart';
import 'package:customer_mobile/screens/services_screens.dart';
import 'package:customer_mobile/screens/auth_screens.dart';
import 'package:customer_mobile/theme/brand_theme.dart';
import 'package:customer_mobile/widgets/components.dart';

Future<void> mount(WidgetTester tester, Widget page) async {
  tester.view.physicalSize = const Size(390, 844);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.resetPhysicalSize);
  addTearDown(tester.view.resetDevicePixelRatio);
  await tester.pumpWidget(MaterialApp(theme: Brand.theme, home: page));
  await tester.pumpAndSettle();
}

Future<void> tapVisible(WidgetTester tester, Finder finder) async {
  FocusManager.instance.primaryFocus?.unfocus();
  await tester.pumpAndSettle();
  await tester.scrollUntilVisible(
    finder,
    220,
    scrollable: find.byType(Scrollable).first,
    maxScrolls: 50,
  );
  await tester.ensureVisible(finder);
  await tester.pumpAndSettle();
  await tester.tap(finder);
  await tester.pumpAndSettle();
}

BookingDraft draft(DemoRepository repo, {bool online = false}) {
  final d = repo.draft(demoHotels.first);
  d.room = d.hotel.rooms.first;
  d.plan = d.room!.plans.first;
  d.guestName = 'Fictional Guest';
  d.phone = '9999999999';
  d.paymentMethod = online ? 'Cashfree demo' : 'Pay at Hotel';
  return d;
}

void main() {
  late DemoRepository repo;
  setUp(() => repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo()));
  tearDown(() => repo.dispose());

  testWidgets(
    'root navigation has four working destinations and persistent demo banner',
    (tester) async {
      await tester.pumpWidget(CustomerApp(repository: repo, configuration: const CustomerAppConfig.developmentDemo()));
      await tester.pumpAndSettle();
      expect(find.text('SharannOS'), findsOneWidget);
      for (final label in ['Bookings', 'My stay', 'Account', 'Explore']) {
        await tester.tap(find.text(label));
        await tester.pumpAndSettle();
        expect(find.textContaining('DEVELOPMENT DEMO'), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );

  testWidgets('search has honest empty results and a working reset', (
    tester,
  ) async {
    await mount(tester, DiscoveryScreen(repo));
    await tester.enterText(
      find.byKey(const ValueKey('hotel-search')),
      'no-matching-property',
    );
    await tester.pumpAndSettle();
    await tapVisible(tester, find.text('Reset filters'));
    expect(repo.discover().length, 3);
    expect(find.textContaining('No demo stays match'), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'property gallery swipes and room selection has no implicit rate plan',
    (tester) async {
      await mount(tester, PropertyScreen(repo, demoHotels.first));
      await tester.drag(find.byType(PageView), const Offset(-300, 0));
      await tester.pumpAndSettle();
      expect(find.text('Illustrative legacy gallery · 2/3'), findsOneWidget);
      await tapVisible(
        tester,
        find.byKey(const ValueKey('category-courtyard')),
      );
      expect(find.text('Choose your demo tariff'), findsOneWidget);
      await tapVisible(tester, find.text('Check demo availability'));
      expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Choose enhancements')).onPressed, isNull);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'booking journey validates guests and reaches local Pay at Hotel confirmation',
    (tester) async {
      final d = repo.draft(demoHotels.first)
        ..room = demoHotels.first.rooms.first;
      await mount(tester, StaySelectionScreen(repo, d));
      await tester.tap(find.text('Room only'));
      await tester.pumpAndSettle();
      await tapVisible(tester, find.text('Check demo availability'));
      await tapVisible(tester, find.text('Choose enhancements'));
      await tapVisible(tester, find.text('Continue to guest details'));
      await tapVisible(tester, find.text('Review demo booking'));
      expect(find.textContaining('Enter 10–15 digits'), findsOneWidget);
      final phone = find.widgetWithText(TextFormField, 'Mobile number');
      await tester.ensureVisible(phone);
      await tester.pumpAndSettle();
      await tester.enterText(phone, '9999999999');
      await tapVisible(tester, find.text('Review demo booking'));
      await tapVisible(tester, find.byType(CheckboxListTile));
      await tapVisible(tester, find.text('Simulate booking'));
      expect(find.text('Booking confirmation'), findsOneWidget);
      expect(
        repo.bookings.where((b) => b.state == BookingState.confirmed).length,
        1,
      );
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'Cashfree failure, retry and success are local state changes with confirmation',
    (tester) async {
      final b = repo.submit(draft(repo, online: true));
      await mount(tester, DemoPaymentScreen(repo, b.id));
      await tapVisible(tester, find.text('Simulate failed payment'));
      expect(b.payment, PaymentState.failed);
      await tapVisible(tester, find.text('Prepare demo retry'));
      await tapVisible(tester, find.text('Simulate successful verification'));
      expect(b.state, BookingState.confirmed);
      await tapVisible(tester, find.text('View booking confirmation'));
      expect(find.text('Booking confirmation'), findsOneWidget);
    },
  );

  testWidgets('cancellation requires a reason and refreshes booking details', (
    tester,
  ) async {
    final b = repo.submit(draft(repo));
    await mount(tester, BookingDetailScreen(repo, b.id));
    await tapVisible(tester, find.text('Cancel local demo booking'));
    await tester.enterText(find.byType(TextFormField), 'Demo plans changed');
    await tester.tap(find.byType(CheckboxListTile));
    await tester.pumpAndSettle();
    await tapVisible(tester, find.text('Confirm local cancellation'));
    expect(b.state, BookingState.cancelled);
    expect(find.textContaining('DEMO'), findsWidgets);
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'QR access rejects invalid code and exposes only public information for hotel code',
    (tester) async {
      await mount(tester, PortalScreen(repo));
      final code = find.byKey(const ValueKey('portal-code'));
      await tester.enterText(code, 'EXPIRED');
      await tester.tap(find.text('Open demo access'));
      await tester.pumpAndSettle();
      expect(find.text('Guest access unavailable'), findsOneWidget);
      await tester.enterText(code, 'DEMO-HOTEL');
      await tester.tap(find.text('Open demo access'));
      await tester.pumpAndSettle();
      expect(find.text('Hotel information & facilities'), findsOneWidget);
      expect(find.text('Laundry, dry cleaning & pressing'), findsNothing);
      expect(find.text('In-room dining'), findsNothing);
    },
  );

  testWidgets(
    'resident dining cart, order tracking and single tray pickup work',
    (tester) async {
      repo.openPortal('DEMO-ROOM-101');
      await mount(tester, FoodMenuScreen(repo));
      await tapVisible(tester, find.byTooltip('Increase Dal Makhani'));
      await tapVisible(tester, find.text('View cart · 1 item(s)'));
      await tapVisible(tester, find.text('Simulate food order'));
      expect(repo.orders.length, 1);
      final o = repo.orders.single;
      for (var i = 0; i < 3; i++) {
        await tapVisible(tester, find.text('Simulate next hotel order update'));
      }
      await tapVisible(tester, find.text('Request demo tray pickup'));
      expect(o.trayRequested, isTrue);
      expect(repo.roomFolio, o.total);
      expect(find.text('Request demo tray pickup'), findsNothing);
    },
  );

  testWidgets('laundry selection produces an estimated tracked request', (
    tester,
  ) async {
    repo.openPortal('DEMO-ROOM-101');
    await mount(tester, LaundryScreen(repo));
    await tapVisible(
      tester,
      find.byTooltip('Increase Shirt · ₹100.00 demo base'),
    );
    await tapVisible(tester, find.text('Simulate laundry request'));
    expect(repo.requests.single.estimate, 11800);
    expect(find.text('Request tracking'), findsOneWidget);
    await tapVisible(tester, find.text('Simulate next hotel request update'));
    expect(repo.requests.single.status, 'Acknowledged');
  });

  testWidgets(
    'spa requires an appointment and service forms reject missing details',
    (tester) async {
      repo.openPortal('DEMO-ROOM-101');
      await mount(tester, SpaScreen(repo));
      await tester.scrollUntilVisible(
        find.text('Simulate spa appointment request'),
        200,
        scrollable: find.byType(Scrollable).first,
      );
      expect(
        tester
            .widget<FilledButton>(
              find.widgetWithText(
                FilledButton,
                'Simulate spa appointment request',
              ),
            )
            .onPressed,
        isNull,
      );
      await mount(
        tester,
        ServiceRequestScreen(
          repo,
          serviceSpecs.firstWhere((s) => s.code == 'valet'),
        ),
      );
      await tapVisible(tester, find.text('Submit local demo request'));
      expect(find.text('Enter ticket number.'), findsOneWidget);
      expect(repo.requests, isEmpty);
    },
  );

  testWidgets(
    'notifications link to the correct record and can be marked read',
    (tester) async {
      final b = repo.submit(draft(repo));
      await mount(tester, NotificationsScreen(repo));
      await tester.tap(find.text('Booking simulation'));
      await tester.pumpAndSettle();
      expect(find.textContaining(b.id), findsWidgets);
      expect(repo.notices.first.read, isTrue);
    },
  );

  testWidgets(
    'invoice summary copy remains available beside the actual PDF workflow',
    (tester) async {
      String? copied;
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        SystemChannels.platform,
        (call) async {
          if (call.method == 'Clipboard.setData') {
            copied = (call.arguments as Map)['text'] as String;
          }
          return null;
        },
      );
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          SystemChannels.platform,
          null,
        ),
      );
      await mount(tester, InvoiceScreen(repo));
      await tapVisible(tester, find.text('Copy demo document'));
      expect(copied, contains('NOT A VALID TAX INVOICE'));
      expect(copied, contains('DEMO-STAY-101'));
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'Demo account form validates fields and submits the selected action',
    (tester) async {
      await mount(tester, DemoAuthScreen(repo, initialMode: 'Create account'));
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Demo email'),
        'demo@example.invalid',
      );
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Demo mobile number'),
        '9999999999',
      );
      await tapVisible(tester, find.byKey(const ValueKey('demo-password')));
      await tester.enterText(
        find.byKey(const ValueKey('demo-password')),
        'fictional-only',
      );
      final confirm = find.widgetWithText(
        TextFormField,
        'Confirm fictional password',
      );
      await tester.ensureVisible(confirm);
      await tester.pumpAndSettle();
      await tester.enterText(confirm, 'fictional-only');
      await tapVisible(tester, find.byType(CheckboxListTile));
      await tapVisible(tester, find.text('Create Demo account'));
      expect(repo.signedIn, isTrue);
      expect(repo.profile.email, 'demo@example.invalid');
    },
  );

  testWidgets('missing image uses the local brand fallback', (tester) async {
    await mount(
      tester,
      const AppPage(
        title: 'Fallback verification',
        children: [LocalPhoto('assets/not-present.png')],
      ),
    );
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
    expect(
      find.byWidgetPredicate(
        (w) =>
            w is Image &&
            w.image is AssetImage &&
            (w.image as AssetImage).assetName == 'assets/branding/logo.png',
      ),
      findsOneWidget,
    );
  });

  test('all static service inventory entries have unique routes and nonempty forms', () {
    expect(serviceSpecs.map((s) => s.code).toSet().length, serviceSpecs.length);
    for (final code in [
      'water',
      'linen',
      'towels',
      'toiletries',
      'turndown',
      'cleaning',
      'concierge',
      'dining',
      'transfer',
      'valet',
      'wake',
      'luggage',
      'maintenance',
      'frontdesk',
      'wellness',
      'lost',
      'occasion',
      'complaint',
    ]) {
      expect(serviceSpecs.firstWhere((s) => s.code == code).fields, isNotEmpty);
    }
  });
}
