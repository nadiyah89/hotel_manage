import 'package:material_ui/material_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:customer_mobile/api/development_demo_api.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/models/customer_models.dart';
import 'package:customer_mobile/repositories/development_demo_repository.dart';
import 'package:customer_mobile/screens/booking_screens.dart';

class AvailabilityTransport implements DemoApiTransport {
  int available = 2;
  int requests = 0;
  @override
  Future<DemoJson> request(
    String method,
    String path, {
    DemoJson? body,
    String? token,
  }) async {
    requests++;
    expect(path, '/demo/api/availability');
    return {'available': available};
  }

  @override
  void close() {}
}

const tariff = DemoRatePlan(
  'demo-category-tariff',
  'Demo selected tariff',
  500000,
  'Illustrative server tariff',
);
const room = DemoRoom(
  'DEMO-CATEGORY-1',
  'Demo room',
  2,
  2,
  2,
  ['assets/hotels/bedroom.jpg'],
  [tariff],
);
const hotel = DemoHotel(
  'DEMO-PROPERTY-1',
  'Demo property',
  'Demo city',
  'Illustrative property',
  'Demo address',
  ['assets/hotels/jaipur.jpg'],
  [],
  [room],
);

void main() {
  late AvailabilityTransport api;
  late DevelopmentDemoRepository repo;
  setUp(() {
    api = AvailabilityTransport();
    repo = DevelopmentDemoRepository(
      const CustomerAppConfig.developmentDemo(),
      transport: api,
    );
  });
  tearDown(() => repo.dispose());

  test('missing category or tariff is rejected before API calls; valid selection is accepted', () async {
    final d = BookingDraft('test-draft', hotel);
    expect(
      () => repo.validateStay(d),
      throwsA(
        isA<StateError>().having(
          (e) => e.message,
          'message',
          contains('category'),
        ),
      ),
    );
    d.room = room;
    expect(
      () => repo.validateStay(d),
      throwsA(
        isA<StateError>().having(
          (e) => e.message,
          'message',
          contains('tariff'),
        ),
      ),
    );
    await expectLater(repo.loadAvailability(d), throwsStateError);
    await expectLater(repo.loadQuote(d), throwsStateError);
    await expectLater(repo.submitCore(d), throwsStateError);
    expect(api.requests, 0);
    expect(d.plan, isNull);
    d.plan = tariff;
    expect(() => repo.validateStay(d), returnsNormally);
    expect(await repo.loadAvailability(d), 2);
    expect(api.requests, 1);
  });

  testWidgets(
    'Continue requires selected tariff and sufficient checked availability',
    (tester) async {
      tester.view.physicalSize = const Size(900, 2200);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final d = BookingDraft('test-draft', hotel)..room = room;
      await tester.pumpWidget(MaterialApp(home: StaySelectionScreen(repo, d)));
      final button = find.widgetWithText(
        FilledButton,
        'Continue to guest details',
      );
      expect(tester.widget<FilledButton>(button).onPressed, isNull);
      expect(find.text('Select a tariff before continuing.'), findsOneWidget);
      await tester.ensureVisible(find.text('Check demo availability'));
      await tester.tap(find.text('Check demo availability'));
      await tester.pumpAndSettle();
      expect(api.requests, 0);
      expect(tester.widget<FilledButton>(button).onPressed, isNull);
      await tester.ensureVisible(find.text(tariff.name));
      await tester.tap(find.text(tariff.name));
      await tester.pumpAndSettle();
      expect(d.plan, same(tariff));
      expect(tester.widget<FilledButton>(button).onPressed, isNull);
      await tester.ensureVisible(find.text('Check demo availability'));
      await tester.tap(find.text('Check demo availability'));
      await tester.pumpAndSettle();
      expect(tester.widget<FilledButton>(button).onPressed, isNotNull);
      await tester.ensureVisible(button);
      await tester.tap(button);
      await tester.pumpAndSettle();
      expect(find.text('Guest information'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
    },
  );

  testWidgets(
    'insufficient backend availability keeps Continue disabled despite selected tariff',
    (tester) async {
      tester.view.physicalSize = const Size(900, 2200);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      api.available = 0;
      final d = BookingDraft('test-draft', hotel)
        ..room = room
        ..plan = tariff;
      await tester.pumpWidget(MaterialApp(home: StaySelectionScreen(repo, d)));
      await tester.ensureVisible(find.text('Check demo availability'));
      await tester.tap(find.text('Check demo availability'));
      await tester.pumpAndSettle();
      expect(
        tester
            .widget<FilledButton>(
              find.widgetWithText(FilledButton, 'Continue to guest details'),
            )
            .onPressed,
        isNull,
      );
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
    },
  );

  for (final missingRoom in [false, true]) {
    testWidgets(
      'Review handles missing ${missingRoom ? 'category' : 'tariff'} without crash or invented selection',
      (tester) async {
        final d = BookingDraft('test-draft', hotel);
        if (!missingRoom) d.room = room;
        await tester.pumpWidget(MaterialApp(home: ReviewScreen(repo, d)));
        await tester.pumpAndSettle();
        expect(
          find.text(
            missingRoom
                ? 'Select a category before reviewing your stay.'
                : 'Select a tariff before continuing.',
          ),
          findsOneWidget,
        );
        expect(find.text('Simulate booking'), findsNothing);
        expect(d.plan, isNull);
        expect(api.requests, 0);
        expect(tester.takeException(), isNull);
        await tester.pumpWidget(const SizedBox());
      },
    );
  }
}
