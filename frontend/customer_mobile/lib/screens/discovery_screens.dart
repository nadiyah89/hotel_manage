import 'package:material_ui/material_ui.dart';

import '../models/customer_models.dart';
import '../repositories/demo_repository.dart';
import '../widgets/components.dart';
import 'booking_screens.dart';
import 'extras_screens.dart';

class DiscoveryScreen extends StatefulWidget {
  const DiscoveryScreen(this.repo, {super.key});
  final DemoRepository repo;
  @override
  State<DiscoveryScreen> createState() => _DiscoveryScreenState();
}

class _DiscoveryScreenState extends State<DiscoveryScreen> {
  final search = TextEditingController();
  String city = 'All', facility = 'All';
  bool sort = false;
  @override
  void dispose() {
    search.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final hotels = widget.repo.discover(
      query: search.text,
      city: city,
      facility: facility,
      priceAscending: sort,
    );
    return AppPage(
      title: 'SharannOS',
      actions: [
        IconButton(
          tooltip: 'Notifications',
          onPressed: () => openPage(context, NotificationsScreen(widget.repo)),
          icon: Badge(
            isLabelVisible: widget.repo.unread > 0,
            label: Text('${widget.repo.unread}'),
            child: const Icon(Icons.notifications_outlined),
          ),
        ),
      ],
      children: [
        if (widget.repo.networkBusy) const LinearProgressIndicator(),
        if (widget.repo.networkError != null) ...[
          Text(widget.repo.networkError!),
          TextButton(
            onPressed: () async {
              try {
                await widget.repo.refreshCore();
              } catch (_) {}
            },
            child: const Text('Retry backend'),
          ),
        ],
        Image.asset(
          'assets/branding/logo.png',
          height: 95,
          semanticLabel: 'SharannOS official legacy logo',
        ),
        const Section(
          'A more human hospitality',
          subtitle: 'Explore local demo stays. All imagery is illustrative.',
        ),
        TextField(
          key: const ValueKey('hotel-search'),
          controller: search,
          onChanged: (_) => setState(() {}),
          decoration: const InputDecoration(
            labelText: 'City or property',
            prefixIcon: Icon(Icons.search),
          ),
        ),
        const SizedBox(height: 12),
        selectField('City', city, [
          'All',
          ...widget.repo.discover().map((h) => h.city).toSet(),
        ], (v) => setState(() => city = v)),
        selectField('Facility', facility, [
          'All',
          ...widget.repo.discover().expand((h) => h.facilities).toSet(),
        ], (v) => setState(() => facility = v)),
        SwitchListTile(
          contentPadding: EdgeInsets.zero,
          title: const Text('Sort by demo base price'),
          value: sort,
          onChanged: (v) => setState(() => sort = v),
        ),
        if (hotels.isEmpty)
          InfoCard(
            children: [
              const Text('No demo stays match these filters.'),
              TextButton(
                onPressed: () => setState(() {
                  search.clear();
                  city = 'All';
                  facility = 'All';
                }),
                child: const Text('Reset filters'),
              ),
            ],
          ),
        for (final hotel in hotels)
          Card(
            clipBehavior: Clip.antiAlias,
            child: InkWell(
              onTap: () =>
                  openPage(context, PropertyScreen(widget.repo, hotel)),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  LocalPhoto(hotel.images.first),
                  Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          hotel.name,
                          style: Theme.of(context).textTheme.titleLarge,
                        ),
                        Text(hotel.city),
                        const Text('Illustrative legacy image · DEMO'),
                        const SizedBox(height: 8),
                        Text(
                          'From ${money(hotel.rooms.first.plans.first.nightlyPaise)} / night · demo base tariff',
                        ),
                        const SizedBox(height: 8),
                        const Text('Explore property →'),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),
      ],
    );
  }
}

class PropertyScreen extends StatefulWidget {
  const PropertyScreen(this.repo, this.hotel, {super.key});
  final DemoRepository repo;
  final DemoHotel hotel;
  @override
  State<PropertyScreen> createState() => _PropertyScreenState();
}

class _PropertyScreenState extends State<PropertyScreen> {
  int photo = 0;
  @override
  Widget build(BuildContext context) {
    final h = widget.hotel;
    return AppPage(
      title: h.name,
      children: [
        SizedBox(
          height: 230,
          child: PageView.builder(
            itemCount: h.images.length,
            onPageChanged: (v) => setState(() => photo = v),
            itemBuilder: (_, i) => Padding(
              padding: const EdgeInsets.symmetric(horizontal: 3),
              child: LocalPhoto(h.images[i], height: 230),
            ),
          ),
        ),
        Text(
          'Illustrative legacy gallery · ${photo + 1}/${h.images.length}',
          textAlign: TextAlign.center,
        ),
        Section(h.name, subtitle: h.description),
        Wrap(
          spacing: 6,
          children: [for (final f in h.facilities) Chip(label: Text(f))],
        ),
        InfoCard(
          children: [
            Text(h.address),
            const Text('Local demo location; not a real hotel listing.'),
            TextButton.icon(
              onPressed: () => openPage(context, HotelInformationScreen(h)),
              icon: const Icon(Icons.info_outline),
              label: const Text('Hotel information & contact'),
            ),
          ],
        ),
        const Section('Your room, your rhythm'),
        for (final room in h.rooms)
          InfoCard(
            children: [
              LocalPhoto(room.images.first, height: 150),
              const SizedBox(height: 12),
              Text(room.name, style: Theme.of(context).textTheme.titleLarge),
              Text(
                'Up to ${room.adults} adults + ${room.children} children per room',
              ),
              Text('${room.plans.length} illustrative category tariff(s)'),
              const SizedBox(height: 12),
              FilledButton(
                key: ValueKey('category-${room.id}'),
                onPressed: () {
                  final d = widget.repo.draft(h);
                  d.room = room;
                  openPage(context, StaySelectionScreen(widget.repo, d));
                },
                child: const Text('Check dates & rates'),
              ),
            ],
          ),
        const Section('Booking terms'),
        const Text(
          'Legacy cancellation example; actual hotel terms must be verified in a future integration.',
        ),
        Text(widget.repo.cancellationTerms),
      ],
    );
  }
}
