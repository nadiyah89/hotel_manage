import 'package:material_ui/material_ui.dart';

import '../mock_data/demo_catalog.dart';
import '../models/customer_models.dart';
import '../repositories/demo_repository.dart';
import '../widgets/components.dart';
import 'bookings_screens.dart';

/// The older Guest/Room -> BookRoom flow is a request, not checkout confirmation.
class RoomInquiryScreen extends StatefulWidget {
  const RoomInquiryScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<RoomInquiryScreen> createState() => _RoomInquiryScreenState();
}

class _RoomInquiryScreenState extends State<RoomInquiryScreen> {
  final form = GlobalKey<FormState>();
  final name = TextEditingController(),
      phone = TextEditingController(),
      email = TextEditingController(),
      notes = TextEditingController();
  late final BookingDraft draft;
  String? error;
  bool busy = false;
  @override
  void initState() {
    super.initState();
    draft = widget.repo.draft(demoHotels.first);
    draft.room = draft.hotel.rooms[1];
    draft.plan = draft.room!.plans.single;
    draft.checkIn = day(DateTime.now()).add(const Duration(days: 3));
    draft.checkOut = draft.checkIn.add(const Duration(days: 1));
    name.text = widget.repo.profile.name;
    phone.text = widget.repo.profile.phone;
    email.text = widget.repo.profile.email;
  }

  @override
  void dispose() {
    for (final c in [name, phone, email, notes]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> pick(bool arrival) async {
    final now = day(DateTime.now());
    final date = await showDatePicker(
      context: context,
      initialDate: arrival ? draft.checkIn : draft.checkOut,
      firstDate: now,
      lastDate: now.add(const Duration(days: 365)),
    );
    if (date != null && mounted) {
      setState(() {
        if (arrival) {
          draft.checkIn = date;
        } else {
          draft.checkOut = date;
        }
      });
    }
  }

  @override
  Widget build(BuildContext context) => AppPage(
    title: 'QR room booking request',
    children: [
      const Section(
        'Request a future stay',
        subtitle: 'Legacy Guest/BookRoom presentation. The hotel must review the request; no confirmed reservation or payment is made.',
      ),
      Text('${draft.hotel.name} · demo QR room 101 · ${draft.room!.name}'),
      ListTile(
        title: const Text('Arrival'),
        subtitle: Text(dateLabel(draft.checkIn)),
        trailing: const Icon(Icons.calendar_month),
        onTap: () => pick(true),
      ),
      ListTile(
        title: const Text('Departure'),
        subtitle: Text(dateLabel(draft.checkOut)),
        trailing: const Icon(Icons.calendar_month),
        onTap: () => pick(false),
      ),
      CountControl(
        'Adults',
        draft.adults,
        (v) => setState(() => draft.adults = v),
        minimum: 1,
        maximum: 3,
      ),
      CountControl(
        'Children',
        draft.children,
        (v) => setState(() => draft.children = v),
        maximum: 2,
      ),
      Form(
        key: form,
        child: Column(
          children: [
            field(name, 'Guest name', validator: DemoRepository.nameError),
            field(
              phone,
              'Mobile number',
              validator: DemoRepository.phoneError,
              keyboard: TextInputType.phone,
            ),
            field(
              email,
              'Email (optional)',
              validator: (s) => DemoRepository.emailError(s),
              keyboard: TextInputType.emailAddress,
            ),
            field(notes, 'Special request (optional)', lines: 3),
          ],
        ),
      ),
      if (error != null)
        Text(error!, style: const TextStyle(color: Colors.red)),
      FilledButton(
        onPressed: busy
            ? null
            : () {
                if (!form.currentState!.validate()) return;
                setState(() {
                  busy = true;
                  error = null;
                });
                try {
                  if (widget.repo.access?.context != PortalContext.room ||
                      widget.repo.access?.servicesEnabled != true) {
                    throw StateError('Open a valid demo room context first.');
                  }
                  draft.guestName = name.text;
                  draft.phone = phone.text;
                  draft.email = email.text;
                  draft.requests = notes.text;
                  final b = widget.repo.submit(draft, roomRequest: true);
                  Navigator.of(context).pushReplacement(
                    MaterialPageRoute(
                      builder: (_) => BookingDetailScreen(widget.repo, b.id),
                    ),
                  );
                } catch (e) {
                  setState(() {
                    error = '$e';
                    busy = false;
                  });
                }
              },
        child: const Text('Simulate pending room request'),
      ),
    ],
  );
}
