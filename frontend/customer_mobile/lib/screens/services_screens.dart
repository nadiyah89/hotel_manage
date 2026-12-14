import 'package:material_ui/material_ui.dart';

import '../models/customer_models.dart';
import '../mock_data/demo_catalog.dart';
import '../repositories/demo_repository.dart';
import '../widgets/components.dart';
import 'extras_screens.dart';
import 'room_inquiry_screen.dart';

class PortalScreen extends StatefulWidget {
  const PortalScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<PortalScreen> createState() => _PortalScreenState();
}

class _PortalScreenState extends State<PortalScreen> {
  final code = TextEditingController();
  String? error;
  @override
  void dispose() {
    code.dispose();
    super.dispose();
  }

  void access(String value) {
    try {
      widget.repo.openPortal(value);
      setState(() => error = null);
    } catch (e) {
      setState(() => error = '$e');
    }
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) {
      final a = widget.repo.access;
      if (a == null) {
        return AppPage(
          title: 'Guest QR portal',
          children: [
            const Icon(Icons.qr_code_scanner, size: 75),
            const Section(
              'Your digital compendium',
              subtitle: 'Simulate a QR scan or type a local code. Camera and real guest tokens are not connected.',
            ),
            TextField(
              key: const ValueKey('portal-code'),
              controller: code,
              decoration: const InputDecoration(labelText: 'Demo access code'),
              onSubmitted: access,
            ),
            const SizedBox(height: 12),
            FilledButton(
              onPressed: () => access(code.text),
              child: const Text('Open demo access'),
            ),
            OutlinedButton.icon(
              onPressed: () => showModalBottomSheet(
                context: context,
                isScrollControlled: true,
                builder: (sheet) => SafeArea(
                  child: SingleChildScrollView(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const ListTile(
                          title: Text('SIMULATED SCAN · choose a fixture'),
                        ),
                        for (final fixture in {
                          'Resident room': 'DEMO-ROOM-101',
                          'Unoccupied room': 'DEMO-ROOM-IDLE',
                          'Disabled services': 'DEMO-DISABLED',
                          'Dining venue': 'DEMO-VENUE',
                          'Dining table': 'DEMO-TABLE-4',
                          'Public hotel information': 'DEMO-HOTEL',
                          'Expired access': 'EXPIRED',
                          'Retired access': 'REVOKED',
                        }.entries)
                          ListTile(
                            title: Text(fixture.key),
                            subtitle: Text(fixture.value),
                            onTap: () {
                              Navigator.pop(sheet);
                              code.text = fixture.value;
                              access(fixture.value);
                            },
                          ),
                      ],
                    ),
                  ),
                ),
              ),
              icon: const Icon(Icons.qr_code_2),
              label: const Text('Simulate QR scan'),
            ),
            if (error != null)
              InfoCard(
                children: [
                  const Text(
                    'Guest access unavailable',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  Text(error!),
                  const Text(
                    'No guest details were opened. Use a valid demo code; a real hotel must issue real guest access.',
                  ),
                ],
              ),
            const Section('Local demo codes'),
            const SelectableText(
              'DEMO-ROOM-101\nDEMO-VENUE\nDEMO-TABLE-4\nDEMO-HOTEL',
            ),
          ],
        );
      }
      final orders = widget.repo.orders
          .where((o) => o.context == a.context && o.location == a.location)
          .toList();
      return AppPage(
        title: 'Your stay',
        actions: [
          IconButton(
            tooltip: 'Close demo access',
            onPressed: widget.repo.closePortal,
            icon: const Icon(Icons.logout),
          ),
        ],
        children: [
          Section(
            a.location,
            subtitle: a.resident
                ? 'Active resident demo · Palace Suite · no real stay linked'
                : '${stateLabel(a.context)} context · no resident records exposed',
          ),
          ListTile(
            leading: const Icon(Icons.info_outline),
            title: const Text('Hotel information & facilities'),
            trailing: const Icon(Icons.chevron_right),
            onTap: () =>
                openPage(context, HotelInformationScreen(demoHotels.first)),
          ),
          if (a.context == PortalContext.room && a.servicesEnabled)
            ListTile(
              leading: const Icon(Icons.hotel_outlined),
              title: const Text('Legacy QR room booking request'),
              subtitle: const Text(
                'Request a future stay; pending hotel review, not confirmed.',
              ),
              onTap: () => openPage(context, RoomInquiryScreen(widget.repo)),
            ),
          if (a.canOrder)
            ListTile(
              leading: const Icon(Icons.restaurant_menu),
              title: Text(
                a.resident ? 'In-room dining' : 'Venue / table dining',
              ),
              subtitle: const Text(
                'Menu, cart, payment presentation and order tracking',
              ),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => openPage(context, FoodMenuScreen(widget.repo)),
            ),
          if (!a.resident)
            const InfoCard(
              children: [
                Text(
                  'Room billing, laundry, spa and resident requests require DEMO-ROOM-101. Public hotel context is information-only.',
                ),
              ],
            ),
          if (!a.servicesEnabled)
            const InfoCard(
              children: [
                Text(
                  'Guest services are disabled in this demo property configuration. No request can be submitted.',
                ),
              ],
            ),
          if (a.resident && a.servicesEnabled) ...[
            ListTile(
              leading: const Icon(Icons.local_laundry_service_outlined),
              title: const Text('Laundry, dry cleaning & pressing'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => openPage(context, LaundryScreen(widget.repo)),
            ),
            ListTile(
              leading: const Icon(Icons.spa_outlined),
              title: const Text('Spa & wellness appointments'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => openPage(context, SpaScreen(widget.repo)),
            ),
            ListTile(
              leading: const Icon(Icons.receipt_long_outlined),
              title: const Text('Guest folio & invoices'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => openPage(context, InvoiceScreen(widget.repo)),
            ),
            const Section('How may we help?'),
            for (final spec in serviceSpecs)
              Card(
                child: ListTile(
                  leading: const Icon(Icons.room_service_outlined),
                  title: Text(spec.title),
                  subtitle: Text(spec.description),
                  trailing: const Icon(Icons.chevron_right),
                  onTap: () => openPage(
                    context,
                    ServiceRequestScreen(widget.repo, spec),
                  ),
                ),
              ),
            const Section('Requests & appointments'),
            if (widget.repo.requests.isEmpty)
              const Text('No local requests yet.'),
            for (final r in widget.repo.requests)
              ListTile(
                title: Text(r.service),
                subtitle: Text('${r.id} · ${r.status}'),
                trailing: const Icon(Icons.chevron_right),
                onTap: () =>
                    openPage(context, RequestDetailScreen(widget.repo, r.id)),
              ),
          ],
          if (a.canOrder) ...[
            const Section('Recent dining orders'),
            if (orders.isEmpty)
              const Text('No demo orders in this room / venue context.'),
            for (final o in orders)
              ListTile(
                title: Text(o.id),
                subtitle: Text('${o.status} · ${money(o.total)}'),
                trailing: const Icon(Icons.chevron_right),
                onTap: () =>
                    openPage(context, OrderDetailScreen(widget.repo, o.id)),
              ),
          ],
          OutlinedButton(
            onPressed: widget.repo.closePortal,
            child: const Text('Use another demo code'),
          ),
        ],
      );
    },
  );
}

class FoodMenuScreen extends StatefulWidget {
  const FoodMenuScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<FoodMenuScreen> createState() => _FoodMenuScreenState();
}

class _FoodMenuScreenState extends State<FoodMenuScreen> {
  final search = TextEditingController();
  final Map<MenuItem, int> cart = {};
  String category = 'All', menu = 'In-room dining';
  bool veg = false;
  @override
  void dispose() {
    search.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final rows = demoMenu
        .where(
          (m) =>
              (category == 'All' || m.category == category) &&
              (!veg || m.vegetarian) &&
              (menu != 'Royal Café' || m.category != 'Indian') &&
              m.name.toLowerCase().contains(search.text.trim().toLowerCase()),
        )
        .toList();
    return AppPage(
      title: 'Dining menu',
      children: [
        Text(widget.repo.access?.location ?? 'Demo context no longer active'),
        const Text(
          'All dishes, prices, allergens and availability are illustrative. Real dietary needs must be discussed with the hotel.',
        ),
        TextField(
          controller: search,
          onChanged: (_) => setState(() {}),
          decoration: const InputDecoration(
            labelText: 'Search dishes',
            prefixIcon: Icon(Icons.search),
          ),
        ),
        const SizedBox(height: 12),
        selectField('Menu', menu, const [
          'In-room dining',
          'Maharaja dining',
          'Royal Café',
        ], (v) => setState(() => menu = v)),
        selectField('Food category', category, const [
          'All',
          'Indian',
          'Breads',
          'Desserts',
        ], (v) => setState(() => category = v)),
        SwitchListTile(
          title: const Text('Vegetarian only'),
          value: veg,
          onChanged: (v) => setState(() => veg = v),
        ),
        if (rows.isEmpty)
          const InfoCard(
            children: [
              Text(
                'No dishes match these filters. Change the category or search.',
              ),
            ],
          ),
        for (final item in rows)
          InfoCard(
            children: [
              LocalPhoto(item.image, height: 130),
              Text(item.name, style: Theme.of(context).textTheme.titleLarge),
              Text(
                '${item.vegetarian ? 'Vegetarian' : 'Non-vegetarian'} · ${money(item.price)} demo',
              ),
              Text('Allergens: ${item.allergens}'),
              if (!item.available)
                const Text('Sold out in this demo')
              else
                CountControl(
                  item.name,
                  cart[item] ?? 0,
                  (v) => setState(() {
                    if (v == 0) {
                      cart.remove(item);
                    } else {
                      cart[item] = v;
                    }
                  }),
                ),
            ],
          ),
        FilledButton(
          onPressed: cart.isEmpty
              ? null
              : () async {
                  await openPage(context, CartScreen(widget.repo, cart));
                  if (mounted) setState(() {});
                },
          child: Text(
            'View cart · ${cart.values.fold(0, (a, b) => a + b)} item(s)',
          ),
        ),
        if (cart.isEmpty)
          const Text('Select an available dish to open the cart.'),
      ],
    );
  }
}

class CartScreen extends StatefulWidget {
  const CartScreen(this.repo, this.cart, {super.key});
  final DemoRepository repo;
  final Map<MenuItem, int> cart;
  @override
  State<CartScreen> createState() => _CartScreenState();
}

class _CartScreenState extends State<CartScreen> {
  final notes = TextEditingController();
  late String method, requestId;
  bool busy = false;
  @override
  void initState() {
    super.initState();
    method = widget.repo.access?.resident == true ? 'Bill to Room' : 'UPI QR';
    requestId = widget.repo.nextId('FOOD');
  }

  @override
  void dispose() {
    notes.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final base = widget.cart.entries.fold(
          0,
          (sum, e) => sum + e.key.price * e.value,
        ),
        tax = (base * 500 + 5000) ~/ 10000;
    return AppPage(
      title: 'Your dining cart',
      children: [
        if (widget.cart.isEmpty)
          const Text(
            'Your cart is empty. Return to the menu to choose dishes.',
          ),
        for (final e in widget.cart.entries.toList())
          CountControl(
            '${e.key.name} · ${money(e.key.price)}',
            e.value,
            (v) => setState(() {
              if (v == 0) {
                widget.cart.remove(e.key);
              } else {
                widget.cart[e.key] = v;
              }
            }),
          ),
        InfoCard(
          children: [
            Text('Demo subtotal: ${money(base)}'),
            Text('Demo food GST 5%: ${money(tax)}'),
            Text('Demo total: ${money(base + tax)}'),
          ],
        ),
        field(notes, 'Dietary preferences / order notes (optional)', lines: 3),
        selectField('Dining payment', method, [
          if (widget.repo.access?.resident == true) 'Bill to Room',
          'UPI QR',
          'Cashfree demo',
        ], (v) => setState(() => method = v)),
        const Text(
          'Bill to Room adds a local folio entry. A UPI reference is not proof of payment. Gateway and QR are presentations only.',
        ),
        FilledButton(
          onPressed: busy || widget.cart.isEmpty
              ? null
              : () {
                  if (busy) return;
                  setState(() => busy = true);
                  try {
                    final o = widget.repo.placeOrder(
                      widget.cart,
                      notes.text,
                      method,
                      requestId,
                    );
                    widget.cart.clear();
                    Navigator.of(context).pushReplacement(
                      MaterialPageRoute(
                        builder: (_) => OrderDetailScreen(widget.repo, o.id),
                      ),
                    );
                  } catch (e) {
                    setState(() => busy = false);
                    message(context, '$e');
                  }
                },
          child: const Text('Simulate food order'),
        ),
      ],
    );
  }
}

class OrderDetailScreen extends StatefulWidget {
  const OrderDetailScreen(this.repo, this.id, {super.key});
  final DemoRepository repo;
  final String id;
  @override
  State<OrderDetailScreen> createState() => _OrderDetailScreenState();
}

class _OrderDetailScreenState extends State<OrderDetailScreen> {
  final reference = TextEditingController();
  @override
  void dispose() {
    reference.dispose();
    super.dispose();
  }

  void act(VoidCallback action) {
    try {
      action();
    } catch (e) {
      message(context, '$e');
    }
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) {
      final o = widget.repo.order(widget.id);
      return AppPage(
        title: 'Dining order',
        children: [
          Section(o.id, subtitle: '${o.location} · ${o.status}'),
          InfoCard(
            children: [
              for (final e in o.items.entries)
                Text(
                  '${e.key.name} × ${e.value}: ${money(e.key.price * e.value)}',
                ),
              Text('Demo subtotal: ${money(o.subtotal)}'),
              Text('Demo GST 5%: ${money(o.tax)}'),
              Text('Demo total: ${money(o.total)}'),
              Text('Method: ${o.method}'),
              Text('Payment: ${o.payment}'),
              if (o.notes.isNotEmpty) Text('Notes: ${o.notes}'),
            ],
          ),
          const Section('Order tracking'),
          for (final line in o.timeline)
            ListTile(leading: const Icon(Icons.history), title: Text(line)),
          if (o.status != 'Delivered')
            OutlinedButton(
              onPressed: () => act(() => widget.repo.updateOrder(o.id)),
              child: const Text('Simulate next hotel order update'),
            ),
          if (o.status == 'Delivered' && o.context == PortalContext.room) ...[
            if (!o.trayRequested)
              FilledButton(
                onPressed: () => act(() => widget.repo.trayPickup(o.id)),
                child: const Text('Request demo tray pickup'),
              )
            else
              const Text('Tray pickup requested locally.'),
          ],
          if (o.method != 'Bill to Room' &&
              !o.payment.startsWith('Simulated paid')) ...[
            const Section('Payment presentation'),
            const Icon(Icons.qr_code_2, size: 75),
            Text(
              o.method == 'UPI QR'
                  ? 'Illustrative QR icon only · not a payable UPI QR.'
                  : 'Cashfree presentation only · no checkout session exists.',
            ),
            field(
              reference,
              'Demo payment reference (not real bank information)',
            ),
            OutlinedButton(
              onPressed: () =>
                  act(() => widget.repo.verifyOrder(o.id, reference.text)),
              child: const Text('Simulate reference submission'),
            ),
            const Text(
              'Submitting a reference leaves payment pending. Only an explicit local simulation below changes the demo outcome.',
            ),
            OutlinedButton(
              onPressed: () => act(() => widget.repo.simulateOrderPaid(o.id)),
              child: const Text('Simulate payment verification success'),
            ),
            OutlinedButton(
              onPressed: () => act(() => widget.repo.failOrderPayment(o.id)),
              child: const Text('Simulate checkout failure'),
            ),
            if (o.payment.startsWith('Simulated failed'))
              OutlinedButton(
                onPressed: () => act(() => widget.repo.retryOrderPayment(o.id)),
                child: const Text('Prepare demo dining payment retry'),
              ),
          ],
          if (o.payment.startsWith('Simulated paid'))
            const Text(
              'Local payment simulation complete; no actual funds were received.',
            ),
          if (o.method == 'Bill to Room')
            OutlinedButton(
              onPressed: () => openPage(context, InvoiceScreen(widget.repo)),
              child: const Text('View demo room folio'),
            ),
        ],
      );
    },
  );
}

class LaundryScreen extends StatefulWidget {
  const LaundryScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<LaundryScreen> createState() => _LaundryScreenState();
}

class _LaundryScreenState extends State<LaundryScreen> {
  final notes = TextEditingController();
  final Map<String, int> items = {};
  String service = 'Laundry';
  @override
  void dispose() {
    notes.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final subtotal = items.entries.fold(
      0,
      (sum, e) => sum + laundryItems[e.key]! * e.value,
    );
    final base = service == 'Dry Cleaning'
        ? subtotal * 3 ~/ 2
        : service == 'Pressing'
        ? subtotal ~/ 2
        : subtotal;
    final tax = (base * 1800 + 5000) ~/ 10000;
    return AppPage(
      title: 'Laundry care',
      children: [
        const Section(
          'Fresh, folded, effortless',
          subtitle: 'Demo estimates only; no pickup is dispatched.',
        ),
        selectField('Service type', service, const [
          'Laundry',
          'Dry Cleaning',
          'Pressing',
        ], (v) => setState(() => service = v)),
        for (final e in laundryItems.entries)
          CountControl(
            '${e.key} · ${money(e.value)} demo base',
            items[e.key] ?? 0,
            (v) => setState(() {
              if (v == 0) {
                items.remove(e.key);
              } else {
                items[e.key] = v;
              }
            }),
          ),
        field(
          notes,
          'Item details, fabric care or pickup preferences (optional)',
          lines: 3,
        ),
        InfoCard(
          children: [
            Text('Illustrative $service estimate: ${money(base)}'),
            Text('Demo service GST 18%: ${money(tax)}'),
            Text('Total estimate: ${money(base + tax)}'),
            const Text(
              'Demo multipliers: laundry ×1, dry cleaning ×1.5, pressing ×0.5. Estimates are not posted to the folio.',
            ),
          ],
        ),
        FilledButton(
          onPressed: items.isEmpty
              ? null
              : () {
                  try {
                    final r = widget.repo.requestService(
                      service,
                      '${items.entries.map((e) => '${e.key} × ${e.value}').join(', ')}\n${notes.text}',
                      estimate: base + tax,
                    );
                    Navigator.of(context).pushReplacement(
                      MaterialPageRoute(
                        builder: (_) => RequestDetailScreen(widget.repo, r.id),
                      ),
                    );
                  } catch (e) {
                    message(context, '$e');
                  }
                },
          child: const Text('Simulate laundry request'),
        ),
        if (items.isEmpty)
          const Text('Select at least one item to request collection.'),
      ],
    );
  }
}

class SpaScreen extends StatefulWidget {
  const SpaScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<SpaScreen> createState() => _SpaScreenState();
}

class _SpaScreenState extends State<SpaScreen> {
  String treatment = spaTreatments.keys.first;
  DateTime? time;
  final notes = TextEditingController();
  @override
  void dispose() {
    notes.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final base = spaTreatments[treatment]!, tax = (base * 1800 + 5000) ~/ 10000;
    return AppPage(
      title: 'Spa & wellness',
      children: [
        const Icon(Icons.spa_outlined, size: 65),
        const Section(
          'A moment of stillness',
          subtitle: 'Therapy requests are simulated and require hotel confirmation in a real system.',
        ),
        selectField(
          'Treatment',
          treatment,
          spaTreatments.keys.toList(),
          (v) => setState(() => treatment = v),
        ),
        ListTile(
          title: const Text('Preferred appointment'),
          subtitle: Text(
            time == null
                ? 'Choose a future date and time'
                : '${dateLabel(time!)} ${TimeOfDay.fromDateTime(time!).format(context)}',
          ),
          trailing: const Icon(Icons.event),
          onTap: () async {
            final picked = await pickDateTime(context, initial: time);
            if (picked != null && mounted) setState(() => time = picked);
          },
        ),
        field(
          notes,
          'Pressure, therapist or wellness preferences (optional)',
          lines: 3,
        ),
        InfoCard(
          children: [
            Text('Demo base: ${money(base)}'),
            Text('Demo GST 18%: ${money(tax)}'),
            Text('Illustrative estimate: ${money(base + tax)}'),
            const Text(
              'No therapist, treatment room or appointment is actually reserved.',
            ),
          ],
        ),
        FilledButton(
          onPressed: time == null
              ? null
              : () {
                  try {
                    final r = widget.repo.requestService(
                      'Spa · $treatment',
                      notes.text.trim().isEmpty
                          ? 'Preferred treatment: $treatment'
                          : notes.text,
                      estimate: base + tax,
                      appointment: time,
                    );
                    Navigator.of(context).pushReplacement(
                      MaterialPageRoute(
                        builder: (_) => RequestDetailScreen(widget.repo, r.id),
                      ),
                    );
                  } catch (e) {
                    message(context, '$e');
                  }
                },
          child: const Text('Simulate spa appointment request'),
        ),
      ],
    );
  }
}

class ServiceRequestScreen extends StatefulWidget {
  const ServiceRequestScreen(this.repo, this.spec, {super.key});
  final DemoRepository repo;
  final ServiceSpec spec;
  @override
  State<ServiceRequestScreen> createState() => _ServiceRequestScreenState();
}

class _ServiceRequestScreenState extends State<ServiceRequestScreen> {
  final form = GlobalKey<FormState>();
  late final Map<String, TextEditingController> fields;
  @override
  void initState() {
    super.initState();
    fields = {for (final f in widget.spec.fields) f: TextEditingController()};
  }

  @override
  void dispose() {
    for (final c in fields.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> selectTime(String label) async {
    final now = DateTime.now();
    if (label == 'Last seen date') {
      final picked = await showDatePicker(
        context: context,
        initialDate: now,
        firstDate: DateTime(2020),
        lastDate: now,
      );
      if (picked != null && mounted) {
        setState(() => fields[label]!.text = dateLabel(picked));
      }
    } else {
      final picked = await pickDateTime(context);
      if (picked != null && mounted) {
        setState(
          () => fields[label]!.text =
              '${dateLabel(picked)} ${TimeOfDay.fromDateTime(picked).format(context)}',
        );
      }
    }
  }

  @override
  Widget build(BuildContext context) => AppPage(
    title: widget.spec.title,
    children: [
      Section(widget.spec.title, subtitle: widget.spec.description),
      Form(
        key: form,
        child: Column(
          children: [
            for (final e in fields.entries)
              Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: TextFormField(
                  controller: e.value,
                  decoration: InputDecoration(
                    labelText: e.key,
                    suffixIcon:
                        e.key.toLowerCase().contains('time') ||
                            e.key.toLowerCase().contains('date')
                        ? const Icon(Icons.event)
                        : null,
                  ),
                  readOnly:
                      e.key.toLowerCase().contains('time') ||
                      e.key.toLowerCase().contains('date'),
                  onTap:
                      e.key.toLowerCase().contains('time') ||
                          e.key.toLowerCase().contains('date')
                      ? () => selectTime(e.key)
                      : null,
                  keyboardType:
                      [
                        'Quantity',
                        'Passengers',
                        'Number of bags',
                      ].contains(e.key)
                      ? TextInputType.number
                      : TextInputType.text,
                  validator: (v) {
                    if (e.key.contains('(optional)')) return null;
                    if ((v ?? '').trim().isEmpty) {
                      return 'Enter ${e.key.toLowerCase()}.';
                    }
                    if ([
                          'Quantity',
                          'Passengers',
                          'Number of bags',
                        ].contains(e.key) &&
                        ((int.tryParse(v!) ?? 0) < 1 ||
                            (int.tryParse(v) ?? 0) > 20)) {
                      return 'Use a demo quantity from 1 to 20.';
                    }
                    return null;
                  },
                ),
              ),
          ],
        ),
      ),
      const Text(
        'This sends nothing to the hotel. No price, vehicle, arrival time or service completion is guaranteed.',
      ),
      if (widget.spec.code == 'complaint')
        const Text(
          'For urgent real assistance, contact Front Desk directly; this app cannot notify anyone.',
        ),
      FilledButton(
        onPressed: () {
          if (!form.currentState!.validate()) return;
          try {
            final r = widget.repo.requestService(
              widget.spec.title,
              fields.entries
                  .map((e) => '${e.key}: ${e.value.text.trim()}')
                  .join('\n'),
            );
            Navigator.of(context).pushReplacement(
              MaterialPageRoute(
                builder: (_) => RequestDetailScreen(widget.repo, r.id),
              ),
            );
          } catch (e) {
            message(context, '$e');
          }
        },
        child: const Text('Submit local demo request'),
      ),
    ],
  );
}

class RequestDetailScreen extends StatelessWidget {
  const RequestDetailScreen(this.repo, this.id, {super.key});
  final DemoRepository repo;
  final String id;
  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: repo,
    builder: (context, _) {
      final r = repo.request(id);
      return AppPage(
        title: 'Request tracking',
        children: [
          Section(r.service, subtitle: '${r.id} · ${r.status}'),
          InfoCard(
            children: [
              Text(r.details),
              if (r.appointment != null)
                Text(
                  'Requested appointment: ${dateLabel(r.appointment!)} ${TimeOfDay.fromDateTime(r.appointment!).format(context)}',
                ),
              Text(
                'Estimate: ${r.estimate == null ? 'Requires hotel confirmation' : money(r.estimate!)}',
              ),
              const Text(
                'Local request only. Not booked, dispatched or charged.',
              ),
            ],
          ),
          const Section('Timeline'),
          for (final event in r.timeline)
            ListTile(leading: const Icon(Icons.history), title: Text(event)),
          if (r.status != 'Completed')
            OutlinedButton(
              onPressed: () => repo.advanceRequest(r.id),
              child: const Text('Simulate next hotel request update'),
            ),
          if (r.status == 'Completed')
            const Text(
              'Demo completion reached. No real hotel operation took place.',
            ),
        ],
      );
    },
  );
}
