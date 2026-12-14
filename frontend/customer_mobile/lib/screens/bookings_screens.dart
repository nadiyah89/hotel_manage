import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';

import '../models/customer_models.dart';
import '../repositories/demo_repository.dart';
import '../theme/brand_theme.dart';
import '../widgets/components.dart';
import 'extras_screens.dart';

class BookingsScreen extends StatefulWidget {
  const BookingsScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<BookingsScreen> createState() => _BookingsScreenState();
}

class _BookingsScreenState extends State<BookingsScreen> {
  String filter = 'All';
  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) {
      final rows = widget.repo.bookings
          .where((b) => filter == 'All' || stateLabel(b.state) == filter)
          .toList();
      return AppPage(
        title: 'My bookings',
        children: [
          const Section(
            'Your stay journal',
            subtitle: 'Backend-owned DEMO records. Refresh for Front Desk changes; backend restart loses data.',
          ),
          if (widget.repo.networkBusy) const LinearProgressIndicator(),
          if (widget.repo.networkError != null) Text(widget.repo.networkError!),
          TextButton(
            onPressed: () async {
              try {
                await widget.repo.refreshCore();
              } catch (_) {}
            },
            child: const Text('Refresh from backend'),
          ),
          selectField('Booking status', filter, [
            'All',
            ...BookingState.values.map(stateLabel),
          ], (v) => setState(() => filter = v)),
          if (rows.isEmpty)
            const InfoCard(
              children: [
                Text(
                  'No demo bookings match this status. Explore a property to simulate a stay.',
                ),
              ],
            ),
          for (final b in rows)
            Card(
              child: ListTile(
                isThreeLine: true,
                title: Text(b.hotel.name),
                subtitle: Text(
                  '${b.id}\n${dateLabel(b.checkIn)} → ${dateLabel(b.checkOut)}\n${stateLabel(b.state)} · ${money(b.quote.total)} demo total',
                ),
                trailing: const Icon(Icons.chevron_right),
                onTap: () =>
                    openPage(context, BookingDetailScreen(widget.repo, b.id)),
              ),
            ),
        ],
      );
    },
  );
}

class BookingDetailScreen extends StatelessWidget {
  const BookingDetailScreen(this.repo, this.id, {super.key});
  final DemoRepository repo;
  final String id;
  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: repo,
    builder: (context, _) {
      if (!repo.bookings.any((b) => b.id == id)) {
        return const AppPage(
          title: 'Demo booking unavailable',
          children: [
            Text(
              'Session expired or booking no longer available. Return to Account and sign in again.',
            ),
          ],
        );
      }
      final b = repo.booking(id);
      return AppPage(
        title: b.state == BookingState.confirmed
            ? 'Booking confirmation'
            : 'Booking details',
        footer: SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(18, 8, 18, 12),
            child: FilledButton.icon(
              onPressed: () =>
                  openPage(context, InvoiceScreen(repo, bookingId: id)),
              icon: const Icon(Icons.receipt_long_outlined),
              label: const Text('View Invoice'),
            ),
          ),
        ),
        children: [
          LocalPhoto(b.hotel.images.first, height: 185),
          const SizedBox(height: 8),
          Text(
            'Illustrative property photograph · local demo',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          Section(
            b.hotel.name,
            subtitle: '${b.hotel.city} · ${b.hotel.address}',
          ),
          Align(
            alignment: Alignment.centerLeft,
            child: Chip(
              avatar: Icon(_statusIcon(b.state), size: 18, color: Brand.wine),
              backgroundColor: Brand.stone,
              label: Text('${stateLabel(b.state).toUpperCase()} · DEMO'),
            ),
          ),
          InfoCard(
            children: [
              Text(
                'BOOKING REFERENCE',
                style: Theme.of(context).textTheme.labelSmall,
              ),
              Wrap(
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                spacing: 10,
                children: [
                  SelectableText(
                    b.id,
                    style: const TextStyle(
                      color: Brand.wine,
                      fontWeight: FontWeight.w700,
                      fontSize: 19,
                    ),
                  ),
                  IconButton(
                    tooltip: 'Copy booking reference',
                    onPressed: () async {
                      await Clipboard.setData(ClipboardData(text: b.id));
                      if (context.mounted) {
                        message(context, 'Booking reference copied.');
                      }
                    },
                    icon: const Icon(Icons.copy_outlined),
                  ),
                ],
              ),
            ],
          ),
          LayoutBuilder(
            builder: (context, constraints) {
              final arrival = _DateCard('CHECK-IN', b.checkIn, Icons.login);
              final departure = _DateCard(
                'CHECK-OUT',
                b.checkOut,
                Icons.logout,
              );
              return constraints.maxWidth < 330
                  ? Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [arrival, departure],
                    )
                  : Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Expanded(child: arrival),
                        const SizedBox(width: 10),
                        Expanded(child: departure),
                      ],
                    );
            },
          ),
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 8),
            child: Text(
              '${day(b.checkOut).difference(day(b.checkIn)).inDays} night(s) · '
              '${b.rooms} room(s) · ${b.adults} adults · ${b.children} children',
              style: const TextStyle(
                color: Brand.wine,
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
          const Section('Your room & guest details'),
          InfoCard(
            children: [
              _DetailValue('Room category', b.roomName),
              _DetailValue('Rate plan', b.planName),
              _DetailValue('Guest', b.guestName),
              _DetailValue('Contact', b.phone),
              if (b.email.isNotEmpty) _DetailValue('Email', b.email),
              if (b.preferences.isNotEmpty)
                _DetailValue('Preferences', b.preferences),
              if (b.requests.isNotEmpty) _DetailValue('Requests', b.requests),
            ],
          ),
          const Section(
            'Price breakdown',
            subtitle: 'Backend Demo quote · all amounts in INR',
          ),
          PriceSummary(b.quote),
          if (repo.networkError != null) Text(repo.networkError!),
          TextButton(
            onPressed: () async {
              try {
                await repo.refreshCore();
              } catch (_) {}
            },
            child: const Text('Refresh booking from backend'),
          ),
          const Section('Payment'),
          InfoCard(
            children: [
              _DetailValue('Payment method', b.paymentMethod),
              _DetailValue('Payment status', stateLabel(b.payment)),
              const Text(
                'Simulated only. No money has been collected.',
                style: TextStyle(fontSize: 12),
              ),
            ],
          ),
          if (b.state == BookingState.pending &&
              b.payment == PaymentState.dueAtHotel)
            const Text(
              'Demo room request awaiting hotel review. This is not a confirmed reservation.',
            ),
          const Section('Booking timeline'),
          InfoCard(
            children: [
              for (final event in b.timeline)
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 7),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Icon(
                        Icons.check_circle_outline,
                        size: 18,
                        color: Brand.gold,
                      ),
                      const SizedBox(width: 10),
                      Expanded(child: Text(event)),
                    ],
                  ),
                ),
            ],
          ),
          if (b.cancellationReason.isNotEmpty)
            InfoCard(
              children: [
                Text('Cancellation reason: ${b.cancellationReason}'),
                const Text('No refund has been calculated or processed.'),
              ],
            ),
          if ((b.paymentMethod == 'Cashfree demo' ||
                  b.paymentMethod == 'Simulated online') &&
              b.state == BookingState.pending)
            FilledButton(
              onPressed: () => openPage(context, DemoPaymentScreen(repo, id)),
              child: const Text('View demo payment status'),
            ),
          const Section('Cancellation & important information'),
          InfoCard(
            children: [
              const Text(
                'Terms · demo scenario',
                style: TextStyle(fontWeight: FontWeight.w600),
              ),
              SizedBox(height: 8),
              Text(repo.cancellationTerms),
              SizedBox(height: 8),
              Text(
                'This is example wording; the demo does not store a booking-specific '
                'accepted policy or calculate cancellation fees/refunds.',
              ),
            ],
          ),
          if ([BookingState.pending, BookingState.confirmed].contains(b.state))
            OutlinedButton.icon(
              onPressed: () => openPage(context, CancellationScreen(repo, id)),
              icon: const Icon(Icons.cancel_outlined),
              label: const Text('Cancel local demo booking'),
            ),
          if (![BookingState.pending, BookingState.confirmed].contains(b.state))
            const Text('Cancellation is unavailable for this demo state.'),
          const Text(
            'No automatic refund, cancellation charge or real reservation is created by this app.',
          ),
        ],
      );
    },
  );

  static IconData _statusIcon(BookingState state) => switch (state) {
    BookingState.cancelled => Icons.cancel_outlined,
    BookingState.expired => Icons.timer_off_outlined,
    BookingState.pending => Icons.schedule,
    BookingState.checkedIn => Icons.hotel_outlined,
    BookingState.completed => Icons.task_alt,
    BookingState.confirmed => Icons.verified_outlined,
  };
}

class _DateCard extends StatelessWidget {
  const _DateCard(this.label, this.date, this.icon);
  final String label;
  final DateTime date;
  final IconData icon;
  @override
  Widget build(BuildContext context) => InfoCard(
    children: [
      Icon(icon, color: Brand.gold, size: 22),
      const SizedBox(height: 8),
      Text(label, style: Theme.of(context).textTheme.labelSmall),
      const SizedBox(height: 5),
      Text(
        dateLabel(date),
        style: const TextStyle(
          color: Brand.wine,
          fontWeight: FontWeight.bold,
          fontSize: 18,
        ),
      ),
    ],
  );
}

class _DetailValue extends StatelessWidget {
  const _DetailValue(this.label, this.value);
  final String label, value;
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 6),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          label,
          style: Theme.of(context).textTheme.labelMedium
              ?.copyWith(color: Brand.wine),
        ),
        const SizedBox(height: 3),
        Text(value),
      ],
    ),
  );
}

class CancellationScreen extends StatefulWidget {
  const CancellationScreen(this.repo, this.id, {super.key});
  final DemoRepository repo;
  final String id;
  @override
  State<CancellationScreen> createState() => _CancellationScreenState();
}

class _CancellationScreenState extends State<CancellationScreen> {
  final form = GlobalKey<FormState>(), reason = TextEditingController();
  bool accepted = false;
  @override
  void dispose() {
    reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AppPage(
    title: 'Cancel demo booking',
    children: [
      const Section(
        'Confirm your decision',
        subtitle: 'This changes only the in-memory demo record.',
      ),
      Text(widget.repo.cancellationTerms),
      const Text(
        'Actual eligibility, fees and refunds require a future verified backend. No refund outcome is promised.',
      ),
      Form(
        key: form,
        child: field(
          reason,
          'Reason for cancellation',
          validator: requiredText,
          lines: 3,
        ),
      ),
      CheckboxListTile(
        title: const Text('Cancel this local demo record only.'),
        value: accepted,
        onChanged: (v) => setState(() => accepted = v ?? false),
      ),
      FilledButton(
        onPressed: accepted
            ? () async {
                if (!form.currentState!.validate()) return;
                try {
                  await widget.repo.cancelCore(widget.id, reason.text);
                  if (context.mounted) Navigator.pop(context);
                } catch (e) {
                  if (context.mounted) message(context, '$e');
                }
              }
            : null,
        child: const Text('Confirm local cancellation'),
      ),
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Keep booking'),
      ),
    ],
  );
}

class DemoPaymentScreen extends StatelessWidget {
  const DemoPaymentScreen(this.repo, this.id, {super.key});
  final DemoRepository repo;
  final String id;
  Future<void> outcome(BuildContext context, PaymentState state) async {
    try {
      await repo.simulateCore(id, state);
      if (!context.mounted) return;
    } catch (e) {
      if (context.mounted) message(context, '$e');
    }
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: repo,
    builder: (context, _) {
      if (!repo.bookings.any((b) => b.id == id)) {
        return const AppPage(
          title: 'Demo booking unavailable',
          children: [
            Text(
              'Session expired or booking no longer available. Return to Account and sign in again.',
            ),
          ],
        );
      }
      final b = repo.booking(id);
      final ready =
          b.state == BookingState.pending && b.payment == PaymentState.ready;
      final pending =
          b.state == BookingState.pending && b.payment == PaymentState.pending;
      return AppPage(
        title: 'Online payment · DEMO simulation',
        children: [
          const Icon(Icons.credit_card_outlined, size: 60),
          Section(
            'No real payment',
            subtitle: '${b.id} · ${money(b.quote.total)} demo amount',
          ),
          const InfoCard(
            children: [
              Text(
                'Cashfree is presented by name only. There is no SDK, gateway session, card form, UPI link or money transfer. Do not enter real financial information.',
              ),
            ],
          ),
          Section(
            'Status: ${stateLabel(b.payment)}',
            subtitle: b.payment == PaymentState.paid
                ? 'SIMULATED SUCCESS · not provider verification'
                : 'Local state only',
          ),
          if (ready && !repo.networkBusy) ...[
            FilledButton(
              onPressed: () => outcome(context, PaymentState.paid),
              child: const Text('Simulate successful verification'),
            ),
            OutlinedButton(
              onPressed: () => outcome(context, PaymentState.failed),
              child: const Text('Simulate failed payment'),
            ),
            if (!repo.usesSharedBackend)
              OutlinedButton(
                onPressed: () => outcome(context, PaymentState.pending),
                child: const Text('Simulate verification pending'),
              ),
            if (!repo.usesSharedBackend)
              OutlinedButton(
                onPressed: () => outcome(context, PaymentState.cancelled),
                child: const Text('Simulate cancelled checkout'),
              ),
            if (!repo.usesSharedBackend)
              OutlinedButton(
                onPressed: () => outcome(context, PaymentState.expired),
                child: const Text('Simulate expired availability'),
              ),
          ],
          if (pending) ...[
            const Text(
              'Do not start another payment while verification is pending.',
            ),
            FilledButton(
              onPressed: () => outcome(context, PaymentState.paid),
              child: const Text('Simulate pending → verified success'),
            ),
            OutlinedButton(
              onPressed: () => outcome(context, PaymentState.failed),
              child: const Text('Simulate pending → failed'),
            ),
            if (!repo.usesSharedBackend)
              OutlinedButton(
                onPressed: () => outcome(context, PaymentState.expired),
                child: const Text('Simulate expiry during verification'),
              ),
          ],
          if ([
                PaymentState.failed,
                PaymentState.cancelled,
              ].contains(b.payment) &&
              b.state == BookingState.pending)
            FilledButton(
              onPressed: () async {
                try {
                  await repo.retryCore(id);
                } catch (e) {
                  if (context.mounted) message(context, '$e');
                }
              },
              child: const Text('Prepare demo retry'),
            ),
          if (b.state == BookingState.expired) ...[
            const Text(
              'This demo availability has expired. A paid-but-expired case requires review in a real system; no refund is simulated.',
            ),
            FilledButton(
              onPressed: () => Navigator.of(context).popUntil((r) => r.isFirst),
              child: const Text('Search stays again'),
            ),
          ],
          OutlinedButton(
            onPressed: () => openPage(context, BookingDetailScreen(repo, id)),
            child: Text(
              b.state == BookingState.confirmed
                  ? 'View booking confirmation'
                  : 'View booking details',
            ),
          ),
        ],
      );
    },
  );
}
