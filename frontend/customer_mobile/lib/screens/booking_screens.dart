import 'package:material_ui/material_ui.dart';

import '../models/customer_models.dart';
import '../mock_data/demo_catalog.dart';
import '../repositories/demo_repository.dart';
import '../widgets/components.dart';
import 'bookings_screens.dart';
import 'auth_screens.dart';

class StaySelectionScreen extends StatefulWidget {
  const StaySelectionScreen(this.repo, this.draft, {super.key});
  final DemoRepository repo;
  final BookingDraft draft;
  @override
  State<StaySelectionScreen> createState() => _StaySelectionScreenState();
}

class _StaySelectionScreenState extends State<StaySelectionScreen> {
  String? error;
  int? available;
  bool checking = false;
  Future<void> pick(bool arrival) async {
    final d = widget.draft, first = widget.repo.propertyToday;
    final chosen = await showDatePicker(
      context: context,
      initialDate: arrival ? d.checkIn : d.checkOut,
      firstDate: first,
      lastDate: first.add(const Duration(days: 365)),
    );
    if (chosen == null || !mounted) return;
    setState(() {
      if (arrival) {
        d.checkIn = chosen;
      } else {
        d.checkOut = chosen;
      }
      available = null;
      error = null;
    });
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.draft, room = d.room!;
    return AppPage(
      title: 'Dates & guests',
      children: [
        Section(room.name, subtitle: d.hotel.name),
        InfoCard(
          children: [
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: const Text('Check-in'),
              subtitle: Text(dateLabel(d.checkIn)),
              trailing: const Icon(Icons.calendar_month),
              onTap: () => pick(true),
            ),
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: const Text('Check-out'),
              subtitle: Text(dateLabel(d.checkOut)),
              trailing: const Icon(Icons.calendar_month),
              onTap: () => pick(false),
            ),
          ],
        ),
        const Section(
          'Choose your demo tariff',
          subtitle: 'No plan is selected automatically.',
        ),
        if (d.plan == null) const Text('Select a tariff before continuing.'),
        for (final plan in room.plans)
          Card(
            child: ListTile(
              title: Text(plan.name),
              subtitle: Text(
                '${money(plan.nightlyPaise)} / night · demo\n${plan.description}',
              ),
              trailing: Icon(
                d.plan == plan
                    ? Icons.radio_button_checked
                    : Icons.radio_button_off,
              ),
              onTap: () => setState(() {
                d.plan = plan;
                available = null;
                error = null;
              }),
            ),
          ),
        CountControl(
          'Rooms',
          d.rooms,
          (v) => setState(() {
            d.rooms = v;
            available = null;
          }),
          minimum: 1,
          maximum: 10,
        ),
        CountControl(
          'Adults',
          d.adults,
          (v) => setState(() {
            d.adults = v;
            available = null;
          }),
          minimum: 1,
          maximum: 10,
        ),
        CountControl(
          'Children',
          d.children,
          (v) => setState(() {
            d.children = v;
            available = null;
          }),
          maximum: 8,
        ),
        const Text(
          'Departure is exclusive: a departing room may be used by an arriving demo guest on the same date.',
        ),
        if (error != null)
          Text(error!, style: const TextStyle(color: Colors.red)),
        OutlinedButton(
          onPressed: checking
              ? null
              : () async {
                  setState(() {
                    checking = true;
                    error = null;
                    available = null;
                  });
                  try {
                    final result = await widget.repo.loadAvailability(d);
                    if (mounted) setState(() => available = result);
                  } catch (e) {
                    if (mounted) setState(() => error = '$e');
                  } finally {
                    if (mounted) setState(() => checking = false);
                  }
                },
          child: checking
              ? const CircularProgressIndicator()
              : const Text('Check demo availability'),
        ),
        if (available != null)
          Text('$available demo rooms available for all ${d.nights} night(s).'),
        const SizedBox(height: 12),
        FilledButton(
          onPressed:
              !checking &&
                  d.plan != null &&
                  available != null &&
                  available! >= d.rooms
              ? () => openPage(
                  context,
                  widget.repo.usesSharedBackend
                      ? GuestDetailsScreen(widget.repo, d)
                      : EnhancementsScreen(widget.repo, d),
                )
              : null,
          child: Text(
            widget.repo.usesSharedBackend
                ? 'Continue to guest details'
                : 'Choose enhancements',
          ),
        ),
        if (available == null) const Text('Check availability to continue.'),
      ],
    );
  }
}

class EnhancementsScreen extends StatefulWidget {
  const EnhancementsScreen(this.repo, this.draft, {super.key});
  final DemoRepository repo;
  final BookingDraft draft;
  @override
  State<EnhancementsScreen> createState() => _EnhancementsScreenState();
}

class _EnhancementsScreenState extends State<EnhancementsScreen> {
  final Map<String, TextEditingController> notes = {};
  @override
  void dispose() {
    for (final c in notes.values) {
      c.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.draft;
    return AppPage(
      title: 'Enhance your stay',
      children: [
        const Section(
          'Thoughtful additions',
          subtitle: 'All prices are illustrative. Request-only items are not charged.',
        ),
        for (final e in demoEnhancements)
          InfoCard(
            children: [
              Text(e.name, style: Theme.of(context).textTheme.titleLarge),
              Text(e.description),
              Text(
                '${e.basis == PriceBasis.request ? 'Not priced' : money(e.price)} · ${e.pricingLabel}',
              ),
              CountControl(
                'Quantity for ${e.name}',
                d.enhancements[e.id] ?? 0,
                (v) => setState(() => d.enhancements[e.id] = v),
                maximum: 5,
              ),
              if ((d.enhancements[e.id] ?? 0) > 0)
                TextField(
                  controller: notes.putIfAbsent(
                    e.id,
                    () => TextEditingController(text: d.enhancementNotes[e.id]),
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Preference / notes (optional)',
                  ),
                  onChanged: (v) => d.enhancementNotes[e.id] = v,
                ),
            ],
          ),
        PriceSummary(widget.repo.quote(d)),
        FilledButton(
          onPressed: () =>
              openPage(context, GuestDetailsScreen(widget.repo, d)),
          child: const Text('Continue to guest details'),
        ),
      ],
    );
  }
}

class GuestDetailsScreen extends StatefulWidget {
  const GuestDetailsScreen(this.repo, this.draft, {super.key});
  final DemoRepository repo;
  final BookingDraft draft;
  @override
  State<GuestDetailsScreen> createState() => _GuestDetailsScreenState();
}

class _GuestDetailsScreenState extends State<GuestDetailsScreen> {
  final form = GlobalKey<FormState>();
  late final Map<String, TextEditingController> c;
  @override
  void initState() {
    super.initState();
    final d = widget.draft, p = widget.repo.profile;
    c = {
      for (final e in {
        'name': d.guestName.isEmpty ? p.name : d.guestName,
        'phone': d.phone.isEmpty ? p.phone : d.phone,
        'email': d.email.isEmpty ? p.email : d.email,
        'requests': d.requests,
        'arrival': d.arrival,
        'company': d.company,
        'gst': d.gstin,
      }.entries)
        e.key: TextEditingController(text: e.value),
    };
  }

  @override
  void dispose() {
    for (final x in c.values) {
      x.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.draft;
    return AppPage(
      title: 'Guest information',
      children: [
        Form(
          key: form,
          child: Column(
            children: [
              const Section('Make yourself at home'),
              field(
                c['name']!,
                'Full name',
                validator: DemoRepository.nameError,
              ),
              field(
                c['phone']!,
                'Mobile number',
                validator: DemoRepository.phoneError,
                keyboard: TextInputType.phone,
              ),
              field(
                c['email']!,
                'Email (optional)',
                validator: (s) => DemoRepository.emailError(s),
                keyboard: TextInputType.emailAddress,
              ),
              field(c['arrival']!, 'Estimated arrival time (optional)'),
              selectField('Bed preference', d.bed, const [
                'No preference',
                'King bed',
                'Twin beds',
              ], (v) => setState(() => d.bed = v)),
              selectField('Floor preference', d.floor, const [
                'No preference',
                'Low floor',
                'High floor',
              ], (v) => setState(() => d.floor = v)),
              field(c['requests']!, 'Special requests (optional)', lines: 3),
              field(c['company']!, 'Company for demo billing (optional)'),
              field(
                c['gst']!,
                'GSTIN (optional; format only)',
                validator: DemoRepository.gstError,
              ),
              const Text(
                'Preferences are requests, not guarantees. Do not enter real payment or identity-document details.',
              ),
              FilledButton(
                onPressed: () {
                  if (!form.currentState!.validate()) return;
                  d.guestName = c['name']!.text;
                  d.phone = c['phone']!.text;
                  d.email = c['email']!.text;
                  d.arrival = c['arrival']!.text;
                  d.requests = c['requests']!.text;
                  d.company = c['company']!.text;
                  d.gstin = c['gst']!.text.trim().toUpperCase();
                  openPage(context, ReviewScreen(widget.repo, d));
                },
                child: const Text('Review demo booking'),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class ReviewScreen extends StatefulWidget {
  const ReviewScreen(this.repo, this.draft, {super.key});
  final DemoRepository repo;
  final BookingDraft draft;
  @override
  State<ReviewScreen> createState() => _ReviewScreenState();
}

class _ReviewScreenState extends State<ReviewScreen> {
  bool accepted = false, busy = false, quoting = true;
  DemoQuote? serverQuote;
  @override
  void initState() {
    super.initState();
    loadReview();
  }

  Future<void> loadReview() async {
    setState(() {
      quoting = true;
      error = null;
      serverQuote = null;
    });
    try {
      widget.repo.validateStay(widget.draft);
      final q = await widget.repo.loadQuote(widget.draft);
      if (mounted) setState(() => serverQuote = q);
    } catch (e) {
      if (mounted) setState(() => error = '$e');
    } finally {
      if (mounted) setState(() => quoting = false);
    }
  }

  @override
  void dispose() {
    widget.repo.releaseReview(widget.draft).catchError((Object _) {});
    super.dispose();
  }

  String? error;
  Future<void> submit() async {
    if (busy || !accepted) return;
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final b = await widget.repo.submitCore(widget.draft);
      if (!mounted) return;
      await Navigator.of(context).pushReplacement(
        MaterialPageRoute(
          builder: (_) => b.payment == PaymentState.ready
              ? DemoPaymentScreen(widget.repo, b.id)
              : BookingDetailScreen(widget.repo, b.id),
        ),
      );
    } catch (e) {
      if (mounted) {
        setState(() {
          error = '$e';
          busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.draft;
    if (d.room == null || d.plan == null) {
      return AppPage(
        title: 'Review your stay',
        children: [
          Text(
            d.room == null
                ? 'Select a category before reviewing your stay.'
                : 'Select a tariff before continuing.',
          ),
          TextButton(
            onPressed: () => Navigator.of(context).maybePop(),
            child: const Text('Back to selection'),
          ),
        ],
      );
    }
    return AppPage(
      title: 'Review your stay',
      children: [
        Section(d.hotel.name, subtitle: '${d.room!.name} · ${d.plan!.name}'),
        InfoCard(
          children: [
            Text(
              '${dateLabel(d.checkIn)} → ${dateLabel(d.checkOut)} · ${d.nights} night(s)',
            ),
            Text(
              '${d.rooms} room(s) · ${d.adults} adults · ${d.children} children',
            ),
            Text(d.guestName),
            Text(d.phone),
            if (d.email.isNotEmpty) Text(d.email),
            if (d.requests.isNotEmpty) Text('Requests: ${d.requests}'),
            Text('Preferences: ${d.bed}, ${d.floor}'),
            if (d.gstin.isNotEmpty)
              Text('Demo billing: ${d.company} · ${d.gstin}'),
          ],
        ),
        if (!widget.repo.usesSharedBackend)
          SwitchListTile(
            title: const Text('Demo inter-state tax presentation'),
            subtitle: const Text(
              'Switches CGST/SGST to IGST; total is unchanged.',
            ),
            value: d.interState,
            onChanged: busy ? null : (v) => setState(() => d.interState = v),
          ),
        if (quoting) const Center(child: CircularProgressIndicator()),
        if (serverQuote != null) PriceSummary(serverQuote!),
        if (widget.repo.reviewNotice(d) != null)
          Text(widget.repo.reviewNotice(d)!),
        if (!quoting && serverQuote == null)
          TextButton(
            onPressed: loadReview,
            child: const Text('Retry backend quote / hold'),
          ),
        if (!widget.repo.signedIn && widget.repo.usesSharedBackend)
          TextButton(
            onPressed: () async {
              await openPage(context, DemoAuthScreen(widget.repo));
              if (mounted && widget.repo.signedIn) await loadReview();
            },
            child: const Text('Sign in to DEMO customer session'),
          ),
        const Section('Payment preference'),
        selectField('Payment', d.paymentMethod, [
          'Pay at Hotel',
          if (!widget.repo.usesSharedBackend)
            'Cashfree demo'
          else
            'Simulated online',
        ], (v) => setState(() => d.paymentMethod = v)),
        const Text(
          'Pay at Hotel simulates a confirmed record. Online uses the backend DEMO simulator; no gateway or genuine settlement is involved.',
        ),
        const Section('Cancellation · legacy example'),
        Text(widget.repo.cancellationTerms),
        CheckboxListTile(
          contentPadding: EdgeInsets.zero,
          title: const Text(
            'I understand this is a development simulation, not a real booking.',
          ),
          value: accepted,
          onChanged: busy ? null : (v) => setState(() => accepted = v ?? false),
        ),
        if (error != null)
          Text(error!, style: const TextStyle(color: Colors.red)),
        if (error != null && !busy && !quoting)
          TextButton(
            onPressed: loadReview,
            child: const Text('Refresh quote and hold'),
          ),
        FilledButton(
          onPressed: !busy && !quoting && serverQuote != null && accepted
              ? submit
              : null,
          child: busy
              ? const Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    ),
                    SizedBox(width: 12),
                    Text('Simulating…'),
                  ],
                )
              : const Text('Simulate booking'),
        ),
      ],
    );
  }
}
