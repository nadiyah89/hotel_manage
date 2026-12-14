import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter/rendering.dart';
import 'package:material_ui/material_ui.dart';
import 'package:customer_mobile/mock_data/demo_catalog.dart';
import 'package:customer_mobile/models/customer_models.dart';
import 'package:customer_mobile/models/demo_invoice.dart';
import 'package:customer_mobile/repositories/demo_invoice_pdf.dart';
import 'package:customer_mobile/repositories/demo_repository.dart';
import 'package:customer_mobile/screens/bookings_screens.dart';
import 'package:customer_mobile/screens/extras_screens.dart';
import 'package:customer_mobile/theme/brand_theme.dart';

DemoBooking selectedBooking(DemoRepository repo) {
  final draft = repo.draft(demoHotels[1]);
  draft.room = draft.hotel.rooms.first;
  draft.plan = draft.room!.plans.first;
  draft.guestName = 'Asha Demo';
  draft.phone = '9999999999';
  draft.email = 'asha@example.invalid';
  draft.enhancements[demoEnhancements.first.id] = 2;
  draft.enhancements[demoEnhancements.last.id] = 1;
  draft.requests = 'Quiet room requested, not guaranteed.';
  draft.company = 'Demo Company';
  draft.paymentMethod = 'Cashfree demo';
  final b = repo.submit(draft);
  repo.paymentOutcome(b.id, PaymentState.paid);
  return b;
}

DemoBooking presentationBooking(
  DemoBooking source,
  List<PriceLine> lines, {
  bool missingGuest = false,
}) => DemoBooking(
  id: source.id,
  customerId: source.customerId,
  hotel: source.hotel,
  roomName: source.roomName,
  roomId: source.roomId,
  planName: source.planName,
  checkIn: source.checkIn,
  checkOut: source.checkOut,
  rooms: source.rooms,
  adults: source.adults,
  children: source.children,
  guestName: missingGuest ? '' : source.guestName,
  phone: missingGuest ? '' : source.phone,
  email: missingGuest ? '' : source.email,
  requests: source.requests,
  preferences: source.preferences,
  quote: DemoQuote(lines, source.quote.interState),
  paymentMethod: source.paymentMethod,
  state: source.state,
  payment: source.payment,
);

class ControlledPdf extends DemoInvoicePdf {
  final pending = Completer<Uint8List>();
  int calls = 0;
  DemoInvoice? input;
  @override
  Future<Uint8List> generate(DemoInvoice invoice) {
    calls++;
    input = invoice;
    return pending.future;
  }
}

Future<void> mount(
  WidgetTester tester,
  Widget screen, {
  double width = 390,
}) async {
  tester.view.physicalSize = Size(width, 844);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.resetPhysicalSize);
  addTearDown(tester.view.resetDevicePixelRatio);
  await tester.pumpWidget(
    MaterialApp(
      theme: Brand.theme,
      home: RepaintBoundary(
        key: const ValueKey('verification-screen'),
        child: screen,
      ),
    ),
  );
  await tester.pumpAndSettle();
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  setUpAll(() async {
    if (const bool.fromEnvironment('WRITE_INVOICE_VERIFICATION')) {
      for (final family in ['Roboto', 'serif']) {
        await (FontLoader(
          family,
        )..addFont(rootBundle.load('assets/fonts/Lato-Regular.ttf'))).load();
      }
      await (FontLoader(
        'MaterialIcons',
      )..addFont(rootBundle.load('fonts/MaterialIcons-Regular.otf'))).load();
    }
  });

  test(
    'selected booking snapshot reconciles charges, taxes and paid balance',
    () {
      final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
      final b = selectedBooking(repo);
      final invoice = DemoInvoice.fromBooking(b);
      expect(invoice.reference, b.id);
      expect(invoice.hotelName, demoHotels[1].name);
      expect(invoice.guestName, 'Asha Demo');
      expect(invoice.dining, isEmpty);
      expect(invoice.total, b.quote.total);
      expect(invoice.subtotal + invoice.tax, invoice.total);
      expect(
        invoice.quote.cgst + invoice.quote.sgst + invoice.quote.igst,
        invoice.tax,
      );
      expect(invoice.outstanding, 0);
      expect(invoice.suppliedGstin, isEmpty);
      expect(invoice.number, 'DEMO-INV-${b.id}');
      expect(invoice.summary, contains(DemoInvoice.disclaimer));
      repo.cancelBooking(b.id, 'Local cancellation');
      expect(
        invoice.bookingStatus,
        'confirmed',
      ); // immutable generated snapshot
      expect(DemoInvoice.fromBooking(b).cancelled, isTrue);
    },
  );

  test('folio dining totals reconcile without adding estimates or unrelated orders', () {
    final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
    final b = repo.bookings.first;
    final order = DemoOrder(
      'DEMO-FOOD-ONLY',
      repo.profile.id,
      PortalContext.room,
      '101',
      {demoMenu.first: 2},
      '',
      'Bill to Room',
    );
    final invoice = DemoInvoice.fromBooking(b, roomDining: [order]);
    expect(invoice.total, b.quote.total + order.total);
    expect(invoice.tax, b.quote.tax + order.tax);
    expect(invoice.subtotal + invoice.tax, invoice.total);
    expect(invoice.paid + invoice.outstanding, invoice.total);
    expect(DemoInvoice.fromBooking(b).total, b.quote.total);
  });

  test('real branded PDF is generated from selected data, with no fake identifiers', () async {
    final invoice = DemoInvoice.fromBooking(selectedBooking(DemoRepository(configuration: const CustomerAppConfig.developmentDemo())));
    final bytes = await const DemoInvoicePdf().generate(invoice);
    expect(ascii.decode(bytes.take(5).toList()), '%PDF-');
    expect(bytes.length, greaterThan(10000));
    expect(invoice.summary, contains('Asha Demo'));
    if (const bool.fromEnvironment('WRITE_INVOICE_VERIFICATION')) {
      final directory = Directory('build/verification')
        ..createSync(recursive: true);
      File('${directory.path}/selected-booking-invoice.pdf')
          .writeAsBytesSync(bytes);
      File('${directory.path}/invoice-expected.json').writeAsStringSync(
        jsonEncode({
          'reference': invoice.reference,
          'number': invoice.number,
          'hotel': invoice.hotelName,
          'guest': invoice.guestName,
          'total': money(invoice.total),
          'tax': money(invoice.tax),
          'paid': money(invoice.paid),
          'outstanding': money(invoice.outstanding),
        }),
      );
    }
  });

  test('invoice presentation mapping preserves quantities and never reapplies adjustments', () {
    final booking = selectedBooking(DemoRepository(configuration: const CustomerAppConfig.developmentDemo()));
    final invoice = DemoInvoice.fromBooking(
      booking,
      generatedAt: DateTime(2026, 12, 11),
    );
    final airport = invoice.charges.firstWhere(
      (row) => row.description == 'Airport transfer',
    );
    expect(airport.quantity, 2);
    expect(airport.rate! * airport.quantity!, airport.base);
    expect(
      invoice.charges.fold<int>(0, (sum, row) => sum + row.total),
      invoice.total,
    );
    expect(invoice.discount, 0);
    expect(invoice.generatedAt, DateTime(2026, 12, 11));
    final adjusted = DemoInvoice.fromBooking(
      presentationBooking(booking, [
        ...booking.quote.lines,
        const PriceLine('Stored adjustment', -20000, 0),
      ]),
    );
    expect(adjusted.discount, 0);
    expect(adjusted.total, booking.quote.total - 20000);
    expect(adjusted.charges.last.quantity, isNull);
    expect(adjusted.charges.last.rate, isNull);
  });

  test(
    'invoice presentation paginates item rows and handles missing guest fields',
    () async {
      final source = selectedBooking(DemoRepository(configuration: const CustomerAppConfig.developmentDemo()));
      final invoice = DemoInvoice.fromBooking(
        presentationBooking(source, [
          ...source.quote.lines,
          for (var i = 1; i <= 60; i++)
            PriceLine('Pagination test service $i × 1', i * 10000, 1800),
        ], missingGuest: true),
        generatedAt: DateTime(2026, 12, 11),
      );
      final bytes = await const DemoInvoicePdf().generate(invoice);
      expect(ascii.decode(bytes.take(5).toList()), '%PDF-');
      expect(invoice.charges.length, 62);
      expect(
        invoice.total,
        invoice.charges.fold<int>(0, (sum, row) => sum + row.total),
      );
      if (const bool.fromEnvironment('WRITE_INVOICE_VERIFICATION')) {
        File('build/verification/invoice-pagination-check.pdf')
          ..parent.createSync(recursive: true)
          ..writeAsBytesSync(bytes);
      }
    },
  );

  test(
    'Android bridge sends PDF bytes and filename, preserving save cancellation',
    () async {
      final calls = <MethodCall>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(DemoInvoiceFiles.channel, (call) async {
            calls.add(call);
            return null;
          });
      addTearDown(
        () => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(DemoInvoiceFiles.channel, null),
      );
      final bytes = Uint8List.fromList('%PDF-test'.codeUnits);
      await const DemoInvoiceFiles().open(bytes, 'DEMO.pdf');
      expect(
        await const DemoInvoiceFiles().download(bytes, 'DEMO.pdf'),
        isNull,
      );
      expect(calls.map((c) => c.method), ['openPdf', 'downloadPdf']);
      expect((calls.first.arguments as Map)['bytes'], bytes);
      expect((calls.last.arguments as Map)['fileName'], 'DEMO.pdf');
    },
  );

  testWidgets(
    'generate prevents duplicates and enables actual PDF open/save with feedback',
    (tester) async {
      final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
      final b = selectedBooking(repo);
      final pdf = ControlledPdf();
      final calls = <MethodCall>[];
      var cancel = false;
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        DemoInvoiceFiles.channel,
        (call) async {
          calls.add(call);
          if (call.method == 'downloadPdf') {
            return cancel ? null : 'content://documents/DEMO.pdf';
          }
          return null;
        },
      );
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          DemoInvoiceFiles.channel,
          null,
        ),
      );
      await mount(tester, InvoiceScreen(repo, bookingId: b.id, pdf: pdf));
      await tester.tap(find.text('Generate PDF'));
      await tester.pump();
      expect(find.byType(CircularProgressIndicator), findsOneWidget);
      expect(
        tester
            .widget<FilledButton>(
              find.byKey(const ValueKey('generate-invoice-pdf')),
            )
            .onPressed,
        isNull,
      );
      await tester.tap(find.text('Please wait…'));
      expect(pdf.calls, 1);
      expect(pdf.input!.reference, b.id);
      pdf.pending.complete(Uint8List.fromList('%PDF-test'.codeUnits));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Open PDF'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Download PDF'));
      await tester.pumpAndSettle();
      expect(
        find.text('PDF saved to your selected Android location.'),
        findsOneWidget,
      );
      expect(calls.map((c) => c.method), ['openPdf', 'downloadPdf']);
      expect((calls.last.arguments as Map)['fileName'], contains(b.id));
      cancel = true;
      await tester.tap(find.text('Download PDF'));
      await tester.pumpAndSettle(const Duration(seconds: 5));
      expect(
        find.text('Download cancelled. No PDF was saved.'),
        findsOneWidget,
      );
    },
  );

  testWidgets(
    'PDF generation failure shows retry and does not offer fake download',
    (tester) async {
      final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
      final pdf = ControlledPdf();
      await mount(
        tester,
        InvoiceScreen(repo, bookingId: repo.bookings.first.id, pdf: pdf),
      );
      await tester.tap(find.text('Generate PDF'));
      await tester.pump();
      pdf.pending.completeError(StateError('test generation failure'));
      await tester.pumpAndSettle();
      expect(
        find.text('Could not generate the PDF. Please retry.'),
        findsOneWidget,
      );
      expect(find.text('Download PDF'), findsNothing);
      expect(
        tester
            .widget<FilledButton>(
              find.byKey(const ValueKey('generate-invoice-pdf')),
            )
            .onPressed,
        isNotNull,
      );
    },
  );

  testWidgets('viewer unavailable and download failures remain retryable', (
    tester,
  ) async {
    final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
    final pdf = ControlledPdf();
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
      DemoInvoiceFiles.channel,
      (call) async => throw PlatformException(
        code: call.method == 'openPdf'
            ? 'PDF_VIEWER_UNAVAILABLE'
            : 'PDF_IO_FAILED',
      ),
    );
    addTearDown(
      () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        DemoInvoiceFiles.channel,
        null,
      ),
    );
    await mount(
      tester,
      InvoiceScreen(repo, bookingId: repo.bookings.first.id, pdf: pdf),
    );
    await tester.tap(find.text('Generate PDF'));
    pdf.pending.complete(Uint8List.fromList('%PDF-test'.codeUnits));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Open PDF'));
    await tester.pumpAndSettle();
    expect(find.textContaining('No PDF viewer is installed.'), findsOneWidget);
    await tester.tap(find.text('Download PDF'));
    await tester.pumpAndSettle();
    expect(find.text('Could not save the PDF. Please retry.'), findsOneWidget);
    expect(
      tester
          .widget<OutlinedButton>(
            find.widgetWithText(OutlinedButton, 'Download PDF'),
          )
          .onPressed,
      isNotNull,
    );
  });

  testWidgets('booking changes invalidate a generated PDF snapshot', (
    tester,
  ) async {
    final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
    final b = selectedBooking(repo);
    final pdf = ControlledPdf();
    await mount(tester, InvoiceScreen(repo, bookingId: b.id, pdf: pdf));
    await tester.tap(find.text('Generate PDF'));
    pdf.pending.complete(Uint8List.fromList('%PDF-test'.codeUnits));
    await tester.pumpAndSettle();
    expect(find.text('Open PDF'), findsOneWidget);
    repo.cancelBooking(b.id, 'Demo only');
    await tester.pumpAndSettle();
    expect(find.text('Open PDF'), findsNothing);
    expect(find.text('Generate PDF'), findsOneWidget);
  });

  for (final width in [320.0, 390.0]) {
    testWidgets(
      'Booking Details keeps selected data and invoice navigation at $width px',
      (tester) async {
        final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
        final b = selectedBooking(repo);
        await mount(tester, BookingDetailScreen(repo, b.id), width: width);
        expect(find.text(b.hotel.name), findsOneWidget);
        expect(find.text(b.id), findsOneWidget);
        expect(find.text('View Invoice'), findsOneWidget);
        if (const bool.fromEnvironment('WRITE_INVOICE_VERIFICATION')) {
          await tester.runAsync(
            () => precacheImage(
              AssetImage(b.hotel.images.first),
              tester.element(find.byType(BookingDetailScreen)),
            ),
          );
          await tester.pumpAndSettle();
          final boundary = tester.renderObject<RenderRepaintBoundary>(
            find.byKey(const ValueKey('verification-screen')),
          );
          await tester.runAsync(() async {
            final image = await boundary.toImage();
            final data = (await image.toByteData(
              format: ui.ImageByteFormat.png,
            ))!;
            File('build/verification/booking-details-${width.toInt()}.png')
              ..parent.createSync(recursive: true)
              ..writeAsBytesSync(data.buffer.asUint8List());
            image.dispose();
          });
        }
        await tester.ensureVisible(find.text('View Invoice'));
        await tester.tap(find.text('View Invoice'));
        await tester.pumpAndSettle();
        expect(find.text(DemoInvoice.disclaimer), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  }

  testWidgets('booking reference copy uses the selected booking', (
    tester,
  ) async {
    final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
    final b = selectedBooking(repo);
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
    await mount(tester, BookingDetailScreen(repo, b.id));
    await tester.tap(find.byTooltip('Copy booking reference'));
    await tester.pumpAndSettle();
    expect(copied, b.id);
    expect(find.text('Booking reference copied.'), findsOneWidget);
  });

  testWidgets('320px Booking Details supports enlarged text and scrolling', (
    tester,
  ) async {
    final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
    final b = selectedBooking(repo);
    tester.view.physicalSize = const Size(320, 844);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    await tester.pumpWidget(
      MaterialApp(
        theme: Brand.theme,
        builder: (context, child) => MediaQuery(
          data: MediaQuery.of(context)
              .copyWith(textScaler: const TextScaler.linear(1.5)),
          child: child!,
        ),
        home: BookingDetailScreen(repo, b.id),
      ),
    );
    await tester.pumpAndSettle();
    for (var i = 0; i < 8; i++) {
      await tester.drag(find.byType(Scrollable).first, const Offset(0, -350));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
    }
    expect(find.text('View Invoice'), findsOneWidget);
  });

  testWidgets(
    'cancelled booking does not expose payment retry or staff operations',
    (tester) async {
      final repo = DemoRepository(configuration: const CustomerAppConfig.developmentDemo());
      final b = selectedBooking(repo);
      repo.cancelBooking(b.id, 'Changed demo plans');
      await mount(tester, BookingDetailScreen(repo, b.id));
      expect(find.text('CANCELLED · DEMO'), findsOneWidget);
      expect(find.text('View demo payment status'), findsNothing);
      expect(find.text('Cancel local demo booking'), findsNothing);
    },
  );
}
