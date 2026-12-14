import 'package:material_ui/material_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:customer_mobile/api/development_demo_api.dart';
import 'package:customer_mobile/configuration/customer_app_config.dart';
import 'package:customer_mobile/navigation/customer_app.dart';
import 'package:customer_mobile/repositories/development_demo_repository.dart';

class FailingThenEmptyApi implements DemoApiTransport {
  bool failed = true;
  @override
  Future<DemoJson> request(
    String method,
    String path, {
    DemoJson? body,
    String? token,
  }) async {
    if (failed) throw const DemoApiError('Backend offline — retry');
    return {
      'items': <dynamic>[],
      'cancellationTerms': 'Demo cancellation configuration',
    };
  }

  @override
  void close() {}
}

void main() {
  testWidgets(
    'API errors show retry without fictional catalogue fallback; four tabs remain',
    (tester) async {
      final api = FailingThenEmptyApi();
      final repo = DevelopmentDemoRepository(
        const CustomerAppConfig.developmentDemo(),
        transport: api,
      );
      await tester.pumpWidget(
        CustomerApp(
          repository: repo,
          configuration: const CustomerAppConfig.developmentDemo(),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Backend offline — retry'), findsOneWidget);
      expect(repo.discover(), isEmpty);
      expect(find.text('Retry backend'), findsOneWidget);
      for (final tab in ['Explore', 'Bookings', 'My stay', 'Account']) {
        expect(find.text(tab), findsWidgets);
      }
      api.failed = false;
      await tester.tap(find.text('Retry backend'));
      await tester.pumpAndSettle();
      expect(find.text('Backend offline — retry'), findsNothing);
      expect(repo.discover(), isEmpty);
      expect(repo.bookings, isEmpty);
      await tester.pumpWidget(const SizedBox());
      repo.dispose();
    },
  );
}

