import 'package:material_ui/material_ui.dart';

import '../repositories/demo_repository.dart';
import '../repositories/development_demo_repository.dart';
import '../screens/auth_screens.dart';
import '../screens/bookings_screens.dart';
import '../screens/discovery_screens.dart';
import '../screens/extras_screens.dart';
import '../screens/services_screens.dart';
import '../theme/brand_theme.dart';
import '../widgets/components.dart';
import '../configuration/customer_app_config.dart';
import '../api/development_demo_api.dart';
import '../models/customer_models.dart';

class CustomerApp extends StatefulWidget {
  const CustomerApp({super.key, this.repository, this.configuration});
  final DemoRepository? repository;
  final CustomerAppConfig? configuration;
  @override
  State<CustomerApp> createState() => _CustomerAppState();
}

class _CustomerAppState extends State<CustomerApp> {
  late final CustomerAppConfig configuration =
      widget.configuration ?? CustomerAppConfig.fromEnvironment();
  String? configurationError;
  late final DemoRepository? repo = createRepository();
  DemoRepository? createRepository() {
    if (!configuration.canRunDemo) return null;
    try {
      return widget.repository ?? DevelopmentDemoRepository(configuration);
    } on DemoApiError catch (e) {
      configurationError = e.message;
      return null;
    }
  }

  @override
  void initState() {
    super.initState();
    final r = repo;
    if (r != null) {
      Future.microtask(() => r.refreshCore().catchError((Object _) {}));
      if (r is DevelopmentDemoRepository) r.startPolling();
    }
  }

  @override
  void dispose() {
    if (widget.repository == null) repo?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: configuration.canRunDemo ? 'SharannOS · Customer Demo' : 'SharannOS',
    debugShowCheckedModeBanner: false,
    theme: Brand.theme,
    home: repo != null
        ? CustomerShell(repo!)
        : CustomerUnavailableScreen(message: configurationError),
  );
}

class CustomerUnavailableScreen extends StatelessWidget {
  const CustomerUnavailableScreen({super.key, this.message});
  final String? message;
  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: Center(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Image.asset('assets/branding/logo.png', height: 120),
              const SizedBox(height: 24),
              const Text('SharannOS', style: TextStyle(fontSize: 24)),
              const SizedBox(height: 12),
              Text(
                message ?? 'Customer services are not enabled in this build.',
                textAlign: TextAlign.center,
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class CustomerShell extends StatefulWidget {
  const CustomerShell(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<CustomerShell> createState() => _CustomerShellState();
}

class _CustomerShellState extends State<CustomerShell> {
  int tab = 0;
  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) => Scaffold(
      body: IndexedStack(
        index: tab,
        children: [
          DiscoveryScreen(widget.repo),
          BookingsScreen(widget.repo),
          widget.repo.usesSharedBackend
              ? SharedStayScreen(widget.repo as DevelopmentDemoRepository)
              : PortalScreen(widget.repo),
          ProfileScreen(
            widget.repo,
            enterAccount: () async {
              await openPage(context, DemoAuthScreen(widget.repo));
            },
          ),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: tab,
        onDestinationSelected: (v) => setState(() => tab = v),
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.travel_explore),
            label: 'Explore',
          ),
          NavigationDestination(
            icon: Icon(Icons.luggage_outlined),
            label: 'Bookings',
          ),
          NavigationDestination(icon: Icon(Icons.qr_code_2), label: 'My stay'),
          NavigationDestination(
            icon: Icon(Icons.person_outline),
            label: 'Account',
          ),
        ],
      ),
    ),
  );
}

class SharedStayScreen extends StatefulWidget {
  const SharedStayScreen(this.repo, {super.key});
  final DevelopmentDemoRepository repo;
  @override
  State<SharedStayScreen> createState() => _SharedStayScreenState();
}

class _SharedStayScreenState extends State<SharedStayScreen> {
  String? selected;
  Future<List<DemoJson>>? detail;
  final qrCode = TextEditingController();
  Future<DemoJson>? qrContext;

  @override
  void dispose() {
    qrCode.dispose();
    super.dispose();
  }

  void openQrContext(String code) {
    if (code.trim().isEmpty) return;
    setState(() {
      qrContext = widget.repo.loadQrContext(code.trim(), bookingId: selected);
    });
  }

  void select(String id) {
    setState(() {
      selected = id;
      qrContext = null;
      detail = Future.wait([
        widget.repo.loadStayInfo(id),
        widget.repo.loadFolioInfo(id),
        widget.repo.loadDocumentInfo(id),
        widget.repo.loadDiningMenu(),
        widget.repo.loadDiningOrders(),
        widget.repo.loadGuestRequests(),
      ]);
    });
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) => AppPage(
      title: 'My stay · DEMO',
      children: [
        const Icon(Icons.qr_code_scanner, size: 75),
        const Section('Guest QR portal · DEMO',
            subtitle: 'Enter a simulated hotel or room code. The code grants no booking access; the backend checks your signed-in account and assigned, checked-in room.'),
        TextField(
          controller: qrCode,
          decoration: const InputDecoration(labelText: 'Demo QR context code'),
          onSubmitted: openQrContext,
        ),
        FilledButton(onPressed: widget.repo.signedIn ? () => openQrContext(qrCode.text) : null,
            child: const Text('Open Demo QR context')),
        if (qrContext != null) FutureBuilder<DemoJson>(
          future: qrContext,
          builder: (context, snapshot) {
            if (snapshot.hasError) return Text('QR access unavailable: ${snapshot.error}');
            if (!snapshot.hasData) return const CircularProgressIndicator();
            final contextData = snapshot.data!;
            final property = contextData['property'] as DemoJson;
            return InfoCard(children: [
              Text('${property['name']} · ${contextData['context']}'),
              Text(property['description'] as String),
              Text(contextData['label'] as String),
              Text(contextData['inStayServicesAvailable'] == true
                  ? 'Your owned stay is checked in. Dining and service requests are below.'
                  : 'Explore hotel details and book through the backend. In-stay services require Front Desk check-in.'),
            ]);
          },
        ),
        const Section('Backend stay and folio',
            subtitle: 'Front Desk and customer app read the same in-memory Demo workspace.'),
        TextButton(onPressed: () async {
          try {
            await widget.repo.refreshCore();
            if (selected != null) select(selected!);
          } on Exception catch (e) {
            if (context.mounted) message(context, '$e');
          }
        }, child: const Text('Refresh from backend')),
        if (!widget.repo.signedIn) const Text('Sign in to see your Demo stay.'),
        for (final booking in widget.repo.bookings)
          ListTile(
            title: Text('${booking.hotel.name} · ${stateLabel(booking.state)}'),
            subtitle: Text(booking.id),
            onTap: () => select(booking.id),
          ),
        if (detail != null) FutureBuilder<List<DemoJson>>(
          future: detail,
          builder: (context, snapshot) {
            if (snapshot.hasError) return Text('${snapshot.error}');
            if (!snapshot.hasData) return const CircularProgressIndicator();
            final stay = snapshot.data![0], folio = snapshot.data![1];
            final documents = snapshot.data![2];
            final menu = snapshot.data![3], orders = snapshot.data![4];
            final requests = snapshot.data![5];
            return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('Stay: ${stay['status']} · Rooms: ${(stay['assignedRooms'] as List).join(', ')}'),
              Text('Room: ${money(folio['roomSubtotalMinor'] as int)} · Demo tax: ${money(folio['roomTaxMinor'] as int)}'),
              for (final line in folio['charges'] as List)
                Text('${(line as DemoJson)['description']}: ${money(line['amount'] as int)}'),
              for (final line in folio['payments'] as List)
                Text('SIMULATED payment ${(line as DemoJson)['description']}: ${money(line['amount'] as int)}'),
              Text('Backend folio total: ${money(folio['totalMinor'] as int)}'),
              Text('Backend balance: ${money(folio['balanceMinor'] as int)}'),
              Text((documents['items'] as List).isEmpty ? 'No Demo document.' :
                  (documents['items'] as List).first['label'] as String),
              if (stay['status'] == 'Checked in') ...[
                const Section('Demo room service',
                    subtitle: 'A backend priced order enters the shared Kitchen ticket queue. The folio is charged on delivery.'),
                Text('Room service meal: ${money(((menu['items'] as List).firstWhere((item) => (item as DemoJson)['code'] == 'room-service-meal') as DemoJson)['priceMinor'] as int)}'),
                FilledButton(onPressed: () async {
                  try {
                    await widget.repo.placeRoomServiceOrder(selected!, 1);
                    select(selected!);
                    if (context.mounted) message(context, 'Demo order sent to Kitchen.');
                  } on Exception catch (e) {
                    if (context.mounted) message(context, '$e');
                  }
                }, child: const Text('Order Demo room service meal')),
                const Section('Guest Services · DEMO'),
                FilledButton(onPressed: () async {
                  final entry = TextEditingController();
                  var category = 'Other';
                  try {
                    final request = await showDialog<Map<String, String>>(context: context, builder: (dialog) =>
                      StatefulBuilder(builder: (dialog, setDialogState) => AlertDialog(
                        title: const Text('Fictional guest request'),
                        content: Column(mainAxisSize: MainAxisSize.min, children: [
                          DropdownButtonFormField<String>(
                            initialValue: category,
                            decoration: const InputDecoration(labelText: 'Department request'),
                            items: const [
                              DropdownMenuItem(value: 'Other', child: Text('Front Desk / other')),
                              DropdownMenuItem(value: 'Water', child: Text('Amenity · water')),
                              DropdownMenuItem(value: 'ExtraTowels', child: Text('Amenity · extra towels')),
                              DropdownMenuItem(value: 'Housekeeping', child: Text('Housekeeping')),
                              DropdownMenuItem(value: 'Laundry', child: Text('Laundry')),
                              DropdownMenuItem(value: 'Maintenance', child: Text('Maintenance')),
                              DropdownMenuItem(value: 'Concierge', child: Text('Concierge')),
                            ],
                            onChanged: (value) => setDialogState(() => category = value ?? 'Other'),
                          ),
                          TextField(controller: entry, maxLength: 200,
                            decoration: const InputDecoration(hintText: 'Describe the request')),
                        ]),
                        actions: [
                          TextButton(onPressed: () => Navigator.pop(dialog), child: const Text('Cancel')),
                          FilledButton(onPressed: () => Navigator.pop(dialog, {
                            'category': category, 'description': entry.text.trim(),
                          }), child: const Text('Send request')),
                        ],
                      )),
                    );
                    if (request == null || (request['description'] ?? '').isEmpty) return;
                    await widget.repo.placeGuestRequest(selected!, request['description']!,
                        category: request['category']!);
                    select(selected!);
                    if (context.mounted) message(context, 'Demo request sent to Guest Services.');
                  } on Exception catch (e) {
                    if (context.mounted) message(context, '$e');
                  } finally {
                    entry.dispose();
                  }
                }, child: const Text('Request Guest Services')),
              ],
              const Section('Kitchen tickets'),
              for (final order in (orders['items'] as List).where((item) => (item as DemoJson)['bookingId'] == selected))
                Text('${(order as DemoJson)['itemName']} × ${order['quantity']} · ${order['status']}'),
              const Section('Guest requests'),
              for (final request in (requests['items'] as List).where((item) => (item as DemoJson)['bookingId'] == selected))
                Text('${(request as DemoJson)['category']} · ${request['description']} · ${request['status']}'),
              TextButton(onPressed: () => openPage(context, InvoiceScreen(widget.repo, bookingId: selected)),
                  child: const Text('View Demo invoice preview')),
            ]);
          },
        ),
      ],
    ),
  );
}
