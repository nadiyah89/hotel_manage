import 'package:flutter/services.dart';

import 'package:material_ui/material_ui.dart';

import '../models/customer_models.dart';
import '../models/demo_invoice.dart';
import '../repositories/demo_repository.dart';
import '../repositories/demo_invoice_pdf.dart';
import '../widgets/components.dart';
import 'bookings_screens.dart';
import 'services_screens.dart';

class HotelInformationScreen extends StatelessWidget {
  const HotelInformationScreen(this.hotel, {super.key});
  final DemoHotel hotel;
  @override
  Widget build(BuildContext context) => AppPage(
    title: 'Hotel information',
    children: [
      LocalPhoto(hotel.images.first),
      Section(hotel.name, subtitle: hotel.description),
      const Text(
        'Illustrative legacy image. Hotel names, address and tariffs are local demo fixtures.',
      ),
      InfoCard(
        children: [
          Text(hotel.address),
          const Text('Time zone: Asia/Kolkata'),
          const Text(
            'Front Desk: contact details are not configured for this fictional property.',
          ),
          TextButton(
            onPressed: () {
              Clipboard.setData(
                ClipboardData(
                  text:
                      '${hotel.name}\n${hotel.address}\nDEMO PROPERTY — no actual booking or contact',
                ),
              );
              message(context, 'Demo property details copied.');
            },
            child: const Text('Copy demo property information'),
          ),
        ],
      ),
      const Section('Facilities'),
      Wrap(
        spacing: 6,
        children: [
          for (final facility in hotel.facilities) Chip(label: Text(facility)),
        ],
      ),
      const Section('Guest privacy'),
      const Text(
        'Demo QR contexts expose only local fixtures. Real guest links, access-token verification, contacting a hotel and live availability are not connected.',
      ),
    ],
  );
}

class ProfileScreen extends StatefulWidget {
  const ProfileScreen(this.repo, {super.key, required this.enterAccount});
  final DemoRepository repo;
  final Future<void> Function() enterAccount;
  @override
  State<ProfileScreen> createState() => _ProfileScreenState();
}

class _ProfileScreenState extends State<ProfileScreen> {
  final form = GlobalKey<FormState>();
  late final Map<String, TextEditingController> c;
  @override
  void initState() {
    super.initState();
    final p = widget.repo.profile;
    c = {
      for (final e in {
        'name': p.name,
        'email': p.email,
        'phone': p.phone,
        'company': p.company,
        'gst': p.gstin,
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
  Widget build(BuildContext context) => AppPage(
    title: 'Your account',
    children: [
      const Icon(Icons.person_outline, size: 56),
      Section(
        widget.repo.profile.name,
        subtitle: widget.repo.signedIn
            ? 'In-memory backend Demo customer session'
            : 'Guest preview · no real identity',
      ),
      const Text(
        'Demo profile is held by the backend until restart. Use fictional details and a separate staff account.',
      ),
      Form(
        key: form,
        child: Column(
          children: [
            field(
              c['name']!,
              'Display name',
              validator: DemoRepository.nameError,
            ),
            field(
              c['email']!,
              'Email (optional)',
              validator: (s) => DemoRepository.emailError(s),
              keyboard: TextInputType.emailAddress,
            ),
            field(
              c['phone']!,
              'Mobile number',
              validator: DemoRepository.phoneError,
              keyboard: TextInputType.phone,
            ),
            field(c['company']!, 'Company (optional)'),
            field(
              c['gst']!,
              'GSTIN (optional)',
              validator: DemoRepository.gstError,
            ),
            FilledButton(
              onPressed: () async {
                if (!form.currentState!.validate()) return;
                try {
                  await widget.repo.saveProfileCore(
                    c['name']!.text, c['email']!.text, c['phone']!.text,
                    c['company']!.text, c['gst']!.text);
                  if (context.mounted) message(context, 'Demo profile saved.');
                } on Exception catch (e) {
                  if (context.mounted) message(context, '$e');
                }
              },
              child: const Text('Save demo profile'),
            ),
          ],
        ),
      ),
      const SizedBox(height: 12),
      OutlinedButton(
        onPressed: () async {
          await widget.enterAccount();
          if (!mounted) return;
          final p = widget.repo.profile;
          setState(() {
            c['name']!.text = p.name;
            c['email']!.text = p.email;
            c['phone']!.text = p.phone;
          });
        },
        child: const Text('Demo sign-in / registration'),
      ),
      OutlinedButton(
        onPressed: () async {
          await widget.repo.signOut();
          if (!context.mounted) return;
          message(
            context,
            'Demo sign-out complete. This customer session is revoked; demo records remain on the backend until its restart.',
          );
        },
        child: const Text('Sign out of demo account'),
      ),
      ListTile(
        leading: const Icon(Icons.notifications_outlined),
        title: const Text('Notifications'),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => openPage(context, NotificationsScreen(widget.repo)),
      ),
      ListTile(
        leading: const Icon(Icons.receipt_long),
        title: const Text('Demo invoices & folio'),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => openPage(context, InvoiceScreen(widget.repo)),
      ),
      ListTile(
        leading: const Icon(Icons.privacy_tip_outlined),
        title: const Text('Privacy & simulation details'),
        onTap: () => showDialog(
          context: context,
          builder: (_) => AlertDialog(
            title: const Text('Local-only demonstration'),
            content: const SingleChildScrollView(
              child: Text(
                'The configured development backend owns demo accounts, sessions and bookings in process memory. No database, analytics, Firebase, SMS, payment gateway or real hotel is connected. Uploaded documents are not collected. Use fictional credentials. Illustrative assets come from the existing legacy repository.',
              ),
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.pop(context),
                child: const Text('Close'),
              ),
            ],
          ),
        ),
      ),
    ],
  );
}

class NotificationsScreen extends StatefulWidget {
  const NotificationsScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<NotificationsScreen> createState() => _NotificationsScreenState();
}

class _NotificationsScreenState extends State<NotificationsScreen> {
  bool unreadOnly = false;
  Future<void> visit(DemoNotice n) async {
    try {
      await widget.repo.readNoticeCore(n);
    } on Exception catch (e) {
      if (mounted) message(context, '$e');
      return;
    }
    if (!mounted) return;
    openPage(context, switch (n.destination) {
      'booking' => BookingDetailScreen(widget.repo, n.reference),
      'order' => OrderDetailScreen(widget.repo, n.reference),
      'request' => RequestDetailScreen(widget.repo, n.reference),
      _ => PortalScreen(widget.repo),
    });
  }

  @override
  Widget build(BuildContext context) => AnimatedBuilder(
    animation: widget.repo,
    builder: (context, _) {
      final rows = widget.repo.notices
          .where((n) => !unreadOnly || !n.read)
          .toList();
      return AppPage(
        title: 'Notifications',
        children: [
          SwitchListTile(
            title: const Text('Unread only'),
            value: unreadOnly,
            onChanged: (v) => setState(() => unreadOnly = v),
          ),
          TextButton(
            onPressed: widget.repo.unread > 0 ? () async {
              try { await widget.repo.readAllCore(); }
              on Exception catch (e) { if (context.mounted) message(context, '$e'); }
            } : null,
            child: const Text('Mark all as read'),
          ),
          if (rows.isEmpty)
            const InfoCard(
              children: [
                Text(
                  'No notifications in this view. Demo booking updates come from the backend.',
                ),
              ],
            ),
          for (final n in rows)
            Card(
              child: ListTile(
                leading: Icon(
                  n.read
                      ? Icons.notifications_none
                      : Icons.notifications_active,
                ),
                title: Text(n.title),
                subtitle: Text(n.message),
                trailing: const Icon(Icons.chevron_right),
                onTap: () => visit(n),
              ),
            ),
        ],
      );
    },
  );
}

class InvoiceScreen extends StatefulWidget {
  const InvoiceScreen(
    this.repo, {
    super.key,
    this.bookingId,
    this.pdf = const DemoInvoicePdf(),
    this.files = const DemoInvoiceFiles(),
  });
  final DemoRepository repo;
  final String? bookingId;
  final DemoInvoicePdf pdf;
  final DemoInvoiceFiles files;
  @override
  State<InvoiceScreen> createState() => _InvoiceScreenState();
}

class _InvoiceScreenState extends State<InvoiceScreen> {
  Uint8List? bytes;
  DemoInvoice? generated;
  String? error;
  bool busy = false;
  int revision = 0;

  @override
  void initState() {
    super.initState();
    widget.repo.addListener(invalidate);
  }

  void invalidate() {
    revision++;
    if (mounted) {
      setState(() {
        bytes = null;
        generated = null;
        error = null;
      });
    }
  }

  @override
  void didUpdateWidget(covariant InvoiceScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.repo != widget.repo) {
      oldWidget.repo.removeListener(invalidate);
      widget.repo.addListener(invalidate);
    }
    if (oldWidget.repo != widget.repo ||
        oldWidget.bookingId != widget.bookingId) {
      revision++;
      bytes = null;
      generated = null;
    }
  }

  @override
  void dispose() {
    widget.repo.removeListener(invalidate);
    super.dispose();
  }

  Future<void> generate(DemoInvoice invoice) async {
    if (busy) return;
    final version = revision;
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final result = await widget.pdf.generate(invoice);
      if (mounted && version == revision) {
        setState(() {
          bytes = result;
          generated = invoice;
        });
      }
    } catch (_) {
      if (mounted) {
        setState(() => error = 'Could not generate the PDF. Please retry.');
      }
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> usePdf({required bool download}) async {
    if (busy || bytes == null || generated == null) return;
    final data = bytes!;
    final name = generated!.fileName;
    setState(() {
      busy = true;
      error = null;
    });
    try {
      if (download) {
        final uri = await widget.files.download(data, name);
        if (mounted) {
          message(
            context,
            uri == null
                ? 'Download cancelled. No PDF was saved.'
                : 'PDF saved to your selected Android location.',
          );
        }
      } else {
        await widget.files.open(data, name);
      }
    } on PlatformException catch (e) {
      if (mounted) {
        setState(
          () => error = e.code == 'PDF_VIEWER_UNAVAILABLE'
              ? 'No PDF viewer is installed. Download PDF and open it with a PDF reader.'
              : 'Could not ${download ? 'save' : 'open'} the PDF. Please retry.',
        );
      }
    } on MissingPluginException catch (_) {
      if (mounted) {
        setState(
          () => error = 'Open and download are available in the Android app.',
        );
      }
    } catch (_) {
      if (mounted) {
        setState(
          () => error =
              'Could not ${download ? 'save' : 'open'} the PDF. Please retry.',
        );
      }
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final b = widget.bookingId == null
        ? widget.repo.bookings
              .where((b) => b.state == BookingState.checkedIn)
              .firstOrNull
        : widget.repo.booking(widget.bookingId!);
    if (b == null) {
      return const AppPage(
        title: 'Demo invoice',
        children: [
          InfoCard(
            children: [Text('Select a demo booking to generate its invoice.')],
          ),
        ],
      );
    }
    final invoice = DemoInvoice.fromBooking(
      b,
      roomDining: widget.bookingId == null
          ? widget.repo.orders.where((o) => o.method == 'Bill to Room').toList()
          : const [],
    );
    return AppPage(
      title: widget.bookingId == null ? 'Guest folio' : 'Demo invoice',
      children: [
        Image.asset('assets/branding/logo.png', height: 90),
        const Section('Demo invoice', subtitle: DemoInvoice.disclaimer),
        Text('A real PDF generated locally. Nothing is sent to a hotel.'),
        const SizedBox(height: 12),
        FilledButton.icon(
          key: const ValueKey('generate-invoice-pdf'),
          onPressed: busy ? null : () => generate(invoice),
          icon: busy
              ? const SizedBox(
                  width: 18,
                  height: 18,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Icon(Icons.picture_as_pdf),
          label: Text(
            busy
                ? 'Please wait…'
                : bytes == null
                ? 'Generate PDF'
                : 'Regenerate PDF',
          ),
        ),
        if (bytes != null) ...[
          const SizedBox(height: 8),
          Text('PDF ready · ${generated!.fileName}'),
          OutlinedButton.icon(
            onPressed: busy ? null : () => usePdf(download: false),
            icon: const Icon(Icons.open_in_new),
            label: const Text('Open PDF'),
          ),
          OutlinedButton.icon(
            onPressed: busy ? null : () => usePdf(download: true),
            icon: const Icon(Icons.download_outlined),
            label: const Text('Download PDF'),
          ),
          const Text(
            'Choose Downloads or another folder in the Android Save As picker. '
            'An installed PDF reader opens the generated file.',
          ),
        ],
        if (error != null)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 10),
            child: Text(
              error!,
              style: TextStyle(color: Theme.of(context).colorScheme.error),
            ),
          ),
        const Section('Document summary'),
        SelectableText(invoice.summary),
        if (b.company.isNotEmpty) Text('Demo billing company: ${b.company}'),
        if (b.gstin.isNotEmpty)
          Text('Supplied GSTIN (format only): ${b.gstin}'),
        PriceSummary(b.quote),
        if (widget.bookingId == null) ...[
          const Section('Room-billed dining'),
          if (invoice.dining.isEmpty) const Text('No room-billed demo orders.'),
          for (final o in widget.repo.orders.where(
            (o) => o.method == 'Bill to Room',
          ))
            ListTile(
              title: Text(o.id),
              subtitle: Text('${money(o.total)} · ${o.status}'),
              onTap: () =>
                  openPage(context, OrderDetailScreen(widget.repo, o.id)),
            ),
          const Section('Service estimates · not posted as charges'),
          for (final r in widget.repo.requests)
            Text(
              '${r.service}: ${r.estimate == null ? 'Price requires hotel confirmation' : money(r.estimate!)} · ${r.status}',
            ),
        ],
        if (invoice.cancelled)
          const Text(
            'Cancelled demo record. No refund or credit note has been issued.',
          ),
        const SizedBox(height: 16),
        TextButton.icon(
          onPressed: () {
            Clipboard.setData(ClipboardData(text: invoice.summary));
            message(
              context,
              'Demo document copied. Use Download PDF to save the actual PDF.',
            );
          },
          icon: const Icon(Icons.copy),
          label: const Text('Copy demo document'),
        ),
      ],
    );
  }
}
