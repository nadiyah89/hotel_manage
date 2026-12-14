import 'package:flutter/foundation.dart';

import '../mock_data/demo_catalog.dart';
import '../models/customer_models.dart';
import '../authentication/customer_authentication.dart';
import '../authentication/demo_customer_authentication.dart';
import '../configuration/customer_app_config.dart';

/// Local UI demo contract only, not a production backend or pricing contract.
abstract class CustomerRepository extends ChangeNotifier {
  List<DemoHotel> discover({
    String query = '',
    String city = 'All',
    String facility = 'All',
    bool priceAscending = false,
  });
  int available(DemoHotel hotel, DemoRoom room, DateTime start, DateTime end);
  DemoQuote quote(BookingDraft draft);
  DemoBooking submit(BookingDraft draft);
}

class DemoRepository extends CustomerRepository {
  DemoRepository({
    DateTime Function()? clock,
    CustomerAppConfig? configuration,
    bool seed = true,
  }) : now = clock ?? DateTime.now,
       authentication = DemoCustomerAuthentication(
         configuration ?? CustomerAppConfig.fromEnvironment(),
       ) {
    if (!kDebugMode) {
      throw StateError('Demo data is disabled outside debug builds.');
    }
    if (seed) _seed();
  }
  bool get usesSharedBackend => false;
  bool get networkBusy => false;
  String? get networkError => null;
  String get cancellationTerms => legacyCancellationExample;
  DateTime get propertyToday => day(now());
  Future<void> refreshCore() async {}
  Future<int> loadAvailability(BookingDraft d) async {
    validateStay(d);
    return available(d.hotel, d.room!, d.checkIn, d.checkOut);
  }

  Future<DemoQuote> loadQuote(BookingDraft d) async => quote(d);
  Future<void> releaseReview(BookingDraft d) async {}
  String? reviewNotice(BookingDraft d) => null;
  Future<DemoBooking> submitCore(BookingDraft d) async => submit(d);
  Future<void> cancelCore(String id, String reason) async =>
      cancelBooking(id, reason);
  Future<void> simulateCore(String id, PaymentState state) async =>
      paymentOutcome(id, state);
  Future<void> retryCore(String id) async => retryPayment(id);
  final CustomerAuthenticationRepository authentication;
  final DateTime Function() now;
  final DemoProfile profile = DemoProfile();
  bool get signedIn => authentication.currentSession != null;
  PortalAccess? access;
  int _sequence = 100;
  final List<DemoBooking> _bookings = [];
  final List<DemoOrder> _orders = [];
  final List<DemoRequest> _requests = [];
  final List<DemoNotice> notices = [];
  final Map<String, DemoBooking> _submissions = {};
  List<DemoBooking> get bookings =>
      List.unmodifiable(_bookings.where((b) => b.customerId == profile.id));
  List<DemoOrder> get orders =>
      List.unmodifiable(_orders.where((o) => o.customerId == profile.id));
  List<DemoRequest> get requests =>
      List.unmodifiable(_requests.where((r) => r.customerId == profile.id));
  int get unread => notices.where((n) => !n.read).length;
  String nextId(String prefix) => 'DEMO-$prefix-${++_sequence}';
  BookingDraft draft(DemoHotel hotel) => BookingDraft(nextId('DRAFT'), hotel);

  @override
  List<DemoHotel> discover({
    String query = '',
    String city = 'All',
    String facility = 'All',
    bool priceAscending = false,
  }) {
    final q = query.trim().toLowerCase();
    final rows = demoHotels
        .where(
          (h) =>
              (city == 'All' || h.city == city) &&
              (facility == 'All' || h.facilities.contains(facility)) &&
              '${h.name} ${h.city}'.toLowerCase().contains(q),
        )
        .toList();
    if (priceAscending) {
      int minimum(DemoHotel h) => h.rooms
          .expand((r) => r.plans)
          .map((p) => p.nightlyPaise)
          .reduce((a, b) => a < b ? a : b);
      rows.sort((a, b) => minimum(a).compareTo(minimum(b)));
    }
    return rows;
  }

  @override
  int available(DemoHotel hotel, DemoRoom room, DateTime start, DateTime end) {
    if (!day(end).isAfter(day(start))) {
      throw StateError('Check-out must be after check-in.');
    }
    var minimum = room.inventory;
    for (
      var night = day(start);
      night.isBefore(day(end));
      night = night.add(const Duration(days: 1))
    ) {
      final used = _bookings
          .where(
            (b) =>
                b.hotel.id == hotel.id &&
                b.roomId == room.id &&
                [
                  BookingState.pending,
                  BookingState.confirmed,
                  BookingState.checkedIn,
                ].contains(b.state) &&
                !night.isBefore(day(b.checkIn)) &&
                night.isBefore(day(b.checkOut)),
          )
          .fold(0, (sum, b) => sum + b.rooms);
      if (room.inventory - used < minimum) minimum = room.inventory - used;
    }
    return minimum < 0 ? 0 : minimum;
  }

  void validateStay(BookingDraft d) {
    if (d.room == null || !d.hotel.rooms.contains(d.room)) {
      throw StateError('Select a room category.');
    }
    if (d.plan == null || !d.room!.plans.contains(d.plan)) {
      throw StateError('Choose a rate plan.');
    }
    if (day(d.checkIn).isBefore(day(now())) || d.nights < 1 || d.nights > 365) {
      throw StateError(
        'Choose future dates, with a stay of 1–365 nights in this demo.',
      );
    }
    if (d.adults < 1 ||
        d.adults > 10 ||
        d.children < 0 ||
        d.children > 8 ||
        d.rooms < 1 ||
        d.adults > d.rooms * d.room!.adults ||
        d.children > d.rooms * d.room!.children) {
      throw StateError('Guest counts exceed the selected room capacity.');
    }
    if (d.rooms > available(d.hotel, d.room!, d.checkIn, d.checkOut)) {
      throw StateError('Not enough demo rooms for every selected night.');
    }
  }

  static String? nameError(String? s) =>
      s == null || s.trim().length < 2 || s.trim().length > 100
      ? 'Enter a name of 2–100 characters.'
      : null;
  static String? phoneError(String? s) =>
      !RegExp(r'^\+?[0-9]{10,15}$').hasMatch((s ?? '').trim())
      ? 'Enter 10–15 digits, optionally starting with +.'
      : null;
  static String? emailError(String? s, {bool required = false}) =>
      (s ?? '').trim().isEmpty
      ? (required ? 'Enter an email address.' : null)
      : !RegExp(r'^[^\s@]+@[^\s@]+\.[^\s@]+$').hasMatch(s!.trim())
      ? 'Enter a valid email address.'
      : null;
  static String? gstError(String? s) =>
      (s ?? '').trim().isEmpty ||
          RegExp(r'^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$')
              .hasMatch(s!.trim().toUpperCase())
      ? null
      : 'Enter a 15-character GSTIN or leave blank.';

  @override
  DemoQuote quote(BookingDraft d) {
    if (d.plan == null) throw StateError('Choose a rate plan.');
    final tariff = d.plan!.nightlyPaise;
    final lines = [
      PriceLine(
        '${d.room?.name ?? 'Room'} · ${d.nights} night(s) × ${d.rooms} room(s)',
        tariff * d.nights * d.rooms,
        tariff >= 750000 ? 1800 : 1200,
      ),
    ];
    for (final e in demoEnhancements) {
      final quantity = d.enhancements[e.id] ?? 0;
      if (quantity <= 0) continue;
      final multiplier = switch (e.basis) {
        PriceBasis.booking => 1,
        PriceBasis.night => d.nights,
        PriceBasis.guest => d.adults + d.children,
        PriceBasis.guestNight => (d.adults + d.children) * d.nights,
        PriceBasis.request => 0,
      };
      lines.add(
        PriceLine(
          '${e.name} × $quantity',
          e.price * quantity * multiplier,
          e.taxBps,
          requestOnly: !e.guaranteed || e.basis == PriceBasis.request,
          notes: d.enhancementNotes[e.id] ?? '',
        ),
      );
    }
    return DemoQuote(lines, d.interState);
  }

  @override
  DemoBooking submit(BookingDraft d, {bool roomRequest = false}) {
    final key = '${profile.id}:${d.id}';
    if (_submissions.containsKey(key)) return _submissions[key]!;
    validateStay(d);
    if (nameError(d.guestName) != null ||
        phoneError(d.phone) != null ||
        emailError(d.email) != null ||
        gstError(d.gstin) != null) {
      throw StateError('Check guest contact and billing details.');
    }
    if (!['Pay at Hotel', 'Cashfree demo'].contains(d.paymentMethod)) {
      throw StateError('Choose a supported demo payment method.');
    }
    if (roomRequest &&
        _bookings.any(
          (b) =>
              b.state == BookingState.checkedIn &&
              b.hotel.id == d.hotel.id &&
              b.roomId == d.room!.id &&
              b.checkIn.isBefore(d.checkOut) &&
              d.checkIn.isBefore(b.checkOut),
        )) {
      throw StateError(
        'The demo QR room is occupied during those dates. Choose dates after the resident departs.',
      );
    }
    final online = !roomRequest && d.paymentMethod == 'Cashfree demo';
    final b = DemoBooking(
      id: nextId('BOOK'),
      customerId: profile.id,
      hotel: d.hotel,
      roomName: d.room!.name,
      roomId: d.room!.id,
      planName: d.plan!.name,
      checkIn: day(d.checkIn),
      checkOut: day(d.checkOut),
      rooms: d.rooms,
      adults: d.adults,
      children: d.children,
      guestName: d.guestName.trim(),
      phone: d.phone.trim(),
      email: d.email.trim(),
      requests: d.requests,
      preferences:
          '${d.bed}; ${d.floor}; arrival ${d.arrival.isEmpty ? 'not supplied' : d.arrival}',
      quote: quote(d),
      paymentMethod: d.paymentMethod,
      state: online || roomRequest
          ? BookingState.pending
          : BookingState.confirmed,
      payment: online ? PaymentState.ready : PaymentState.dueAtHotel,
      company: d.company.trim(),
      gstin: d.gstin.trim().toUpperCase(),
    );
    b.timeline.add(
      roomRequest
          ? 'Demo QR room request submitted · awaiting hotel review; not confirmed'
          : online
          ? 'Demo checkout prepared · no payment requested'
          : 'Simulated Pay at Hotel confirmation',
    );
    _bookings.insert(0, b);
    _submissions[key] = b;
    notice(
      'Booking simulation',
      '${b.id} · ${stateLabel(b.state)}',
      'booking',
      b.id,
    );
    notifyListeners();
    return b;
  }

  DemoBooking booking(String id) => bookings.firstWhere(
    (b) => b.id == id,
    orElse: () => throw StateError('Booking not found in this demo profile.'),
  );
  void cancelBooking(String id, String reason) {
    final b = booking(id);
    if (![BookingState.pending, BookingState.confirmed].contains(b.state)) {
      throw StateError(
        'This demo booking cannot be cancelled in its current state.',
      );
    }
    if (reason.trim().isEmpty) throw StateError('Enter a cancellation reason.');
    b.state = BookingState.cancelled;
    b.cancellationReason = reason.trim();
    b.timeline.add('Local cancellation · $reason · no automatic refund');
    notice(
      'Booking cancelled locally',
      'No real reservation or refund was changed.',
      'booking',
      id,
    );
    notifyListeners();
  }

  void paymentOutcome(String id, PaymentState result) {
    final b = booking(id);
    if (b.state != BookingState.pending || b.payment == PaymentState.paid) {
      throw StateError('This checkout is no longer active.');
    }
    if (![PaymentState.ready, PaymentState.pending].contains(b.payment) ||
        ![
          PaymentState.paid,
          PaymentState.pending,
          PaymentState.failed,
          PaymentState.cancelled,
          PaymentState.expired,
        ].contains(result)) {
      throw StateError(
        'Prepare a retry before simulating another payment outcome.',
      );
    }
    b.payment = result;
    if (result == PaymentState.paid) b.state = BookingState.confirmed;
    if (result == PaymentState.expired) b.state = BookingState.expired;
    b.timeline.add(
      'Simulated Cashfree outcome: ${stateLabel(result)} · no gateway contacted',
    );
    notice('Demo payment status', stateLabel(result), 'booking', id);
    notifyListeners();
  }

  void retryPayment(String id) {
    final b = booking(id);
    if (b.state != BookingState.pending ||
        ![PaymentState.failed, PaymentState.cancelled].contains(b.payment)) {
      throw StateError(
        'Retry unavailable; pending verification must not start a second payment.',
      );
    }
    b.payment = PaymentState.ready;
    b.timeline.add('Demo checkout retry prepared');
    notifyListeners();
  }

  PortalAccess openPortal(String code) {
    access = null;
    access = switch (code.trim().toUpperCase()) {
      'DEMO-ROOM-101' => const PortalAccess(
        PortalContext.room,
        'Demo room 101 · resident stay',
      ),
      'DEMO-ROOM-IDLE' => const PortalAccess(
        PortalContext.room,
        'Demo room 102 · no checked-in stay',
        hasStay: false,
      ),
      'DEMO-DISABLED' => const PortalAccess(
        PortalContext.room,
        'Demo room · services disabled',
        servicesEnabled: false,
      ),
      'DEMO-VENUE' => const PortalAccess(
        PortalContext.venue,
        'Maharaja dining · demo venue',
      ),
      'DEMO-TABLE-4' => const PortalAccess(
        PortalContext.table,
        'Royal Café · demo table 4',
      ),
      'DEMO-HOTEL' => const PortalAccess(
        PortalContext.hotel,
        'Public hotel information',
      ),
      'EXPIRED' => throw StateError(
        'This demo access code has expired. Ask Front Desk for a fresh code.',
      ),
      'REVOKED' => throw StateError('This demo access code has been retired.'),
      _ => throw StateError('Invalid demo code. No real QR token is accepted.'),
    };
    notifyListeners();
    return access!;
  }

  void closePortal() {
    access = null;
    notifyListeners();
  }

  void _resident() {
    if (access?.resident != true || access?.servicesEnabled != true) {
      throw StateError(
        'An active demo resident-room context with enabled services is required.',
      );
    }
  }

  DemoOrder placeOrder(
    Map<MenuItem, int> items,
    String notes,
    String method,
    String requestId,
  ) {
    if (access?.canOrder != true) {
      throw StateError(
        'Open a room, venue or table demo code before ordering.',
      );
    }
    final existing = orders.where((o) => o.id == requestId).firstOrNull;
    if (existing != null) return existing;
    if (items.isEmpty ||
        items.entries.any(
          (e) =>
              !demoMenu.contains(e.key) ||
              !e.key.available ||
              e.value < 1 ||
              e.value > 20,
        )) {
      throw StateError('Choose available dishes with quantities from 1 to 20.');
    }
    if (!['Bill to Room', 'UPI QR', 'Cashfree demo'].contains(method)) {
      throw StateError('Unsupported demo payment method.');
    }
    if (method == 'Bill to Room') _resident();
    final o = DemoOrder(
      requestId,
      profile.id,
      access!.context,
      access!.location,
      items,
      notes.trim(),
      method,
    );
    o.payment = method == 'Bill to Room'
        ? 'Added to demo folio'
        : 'Awaiting simulated verification';
    _orders.insert(0, o);
    notice('Demo food order', '${o.id} received locally.', 'order', o.id);
    notifyListeners();
    return o;
  }

  DemoOrder order(String id) => orders.firstWhere(
    (o) => o.id == id,
    orElse: () => throw StateError('Order not found.'),
  );
  void updateOrder(String id) {
    final o = order(id);
    const states = ['New', 'Preparing', 'Ready', 'Delivered'];
    final i = states.indexOf(o.status);
    if (i >= states.length - 1) return;
    o.status = states[i + 1];
    o.timeline.add('Simulated hotel update: ${o.status}');
    notifyListeners();
  }

  void verifyOrder(String id, String reference) {
    final o = order(id);
    if (o.payment.startsWith('Simulated paid')) {
      throw StateError('This demo payment is already complete.');
    }
    if (o.method == 'Bill to Room') {
      throw StateError('This order is billed to the demo room.');
    }
    if (reference.trim().length < 4) {
      throw StateError('Enter a demo reference of at least 4 characters.');
    }
    o.payment = 'Verification pending · demo reference recorded';
    o.timeline.add(
      'Demo reference submitted; never treated as proof of payment',
    );
    notifyListeners();
  }

  void simulateOrderPaid(String id) {
    final o = order(id);
    if (o.method == 'Bill to Room' || o.payment.startsWith('Simulated paid')) {
      throw StateError('No new demo payment is required.');
    }
    o.payment = 'Simulated paid · no real funds';
    o.timeline.add('Explicit local payment simulation');
    notifyListeners();
  }

  void failOrderPayment(String id) {
    final o = order(id);
    if (o.method == 'Bill to Room' || o.payment.startsWith('Simulated paid')) {
      throw StateError('No checkout is active.');
    }
    o.payment = 'Simulated failed · no charge';
    o.timeline.add('Simulated checkout failure');
    notifyListeners();
  }

  void retryOrderPayment(String id) {
    final o = order(id);
    if (!o.payment.startsWith('Simulated failed')) {
      throw StateError('There is no failed demo checkout to retry.');
    }
    o.payment = 'Awaiting simulated verification';
    o.timeline.add('Demo retry prepared · no gateway contacted');
    notifyListeners();
  }

  void trayPickup(String id) {
    _resident();
    final o = order(id);
    if (o.context != PortalContext.room ||
        o.status != 'Delivered' ||
        o.trayRequested) {
      throw StateError(
        'Tray pickup needs a delivered room order and can be requested once.',
      );
    }
    o.trayRequested = true;
    o.timeline.add('Simulated tray pickup requested');
    notifyListeners();
  }

  DemoRequest requestService(
    String service,
    String details, {
    int? estimate,
    DateTime? appointment,
  }) {
    _resident();
    if (details.trim().length < 2) throw StateError('Provide request details.');
    if (appointment != null && !appointment.isAfter(now())) {
      throw StateError('Choose a future appointment time.');
    }
    final r = DemoRequest(
      nextId('REQ'),
      profile.id,
      service,
      details.trim(),
      estimate,
      appointment: appointment,
    );
    _requests.insert(0, r);
    notice('Demo request received', service, 'request', r.id);
    notifyListeners();
    return r;
  }

  DemoRequest request(String id) => requests.firstWhere(
    (r) => r.id == id,
    orElse: () => throw StateError('Request not found.'),
  );
  void advanceRequest(String id) {
    final r = request(id);
    const states = ['Requested', 'Acknowledged', 'In progress', 'Completed'];
    final index = states.indexOf(r.status);
    if (index == states.length - 1) return;
    r.status = states[index + 1];
    r.timeline.add('Simulated hotel update: ${r.status}');
    notifyListeners();
  }

  void notice(
    String title,
    String message,
    String destination,
    String reference,
  ) => notices.insert(0, DemoNotice(title, message, destination, reference));
  void readNotice(DemoNotice n) {
    n.read = true;
    notifyListeners();
  }
  Future<void> readNoticeCore(DemoNotice n) async => readNotice(n);

  void readAll() {
    for (final n in notices) {
      n.read = true;
    }
    notifyListeners();
  }
  Future<void> readAllCore() async => readAll();

  void saveProfile(
    String name,
    String email,
    String phone,
    String company,
    String gstin,
  ) {
    if (nameError(name) != null ||
        emailError(email) != null ||
        phoneError(phone) != null ||
        gstError(gstin) != null) {
      throw StateError('Check the profile fields.');
    }
    profile.name = name.trim();
    profile.email = email.trim();
    profile.phone = phone.trim();
    profile.company = company.trim();
    profile.gstin = gstin.trim().toUpperCase();
    notifyListeners();
  }

  Future<void> enterDemoAccount(String name, String email, String phone,
      {String? password, bool create = false}) async {
    if (nameError(name) != null ||
        emailError(email, required: true) != null ||
        phoneError(phone) != null) {
      throw StateError('Check demo account details.');
    }
    profile.name = name.trim();
    profile.email = email.trim();
    profile.phone = phone.trim();
    await authentication.signIn(CustomerSignInInput(name, email, phone));
    notifyListeners();
  }

  Future<void> saveProfileCore(String name, String email, String phone,
      String company, String gstin) async =>
      saveProfile(name, email, phone, company, gstin);

  Future<void> signOut() async {
    await authentication.signOut();
    access = null;
    notifyListeners();
  }

  int get roomFolio => orders
      .where((o) => o.method == 'Bill to Room')
      .fold(0, (sum, o) => sum + o.total);

  void _seed() {
    final d = draft(demoHotels.first);
    d.room = d.hotel.rooms[1];
    d.plan = d.room!.plans.single;
    d.checkIn = day(now());
    d.checkOut = day(now()).add(const Duration(days: 2));
    d.guestName = 'Demo Guest';
    d.phone = '9999999999';
    final q = quote(d);
    final b = DemoBooking(
      id: 'DEMO-STAY-101',
      customerId: profile.id,
      hotel: d.hotel,
      roomName: d.room!.name,
      roomId: d.room!.id,
      planName: d.plan!.name,
      checkIn: day(now()),
      checkOut: day(now()).add(const Duration(days: 2)),
      rooms: 1,
      adults: 1,
      children: 0,
      guestName: 'Demo Guest',
      phone: '9999999999',
      email: '',
      requests: '',
      preferences: 'Demo fixture',
      quote: q,
      paymentMethod: 'Pay at Hotel',
      state: BookingState.checkedIn,
      payment: PaymentState.dueAtHotel,
    );
    b.timeline.addAll([
      'Demo reservation confirmed',
      'Demo check-in completed · room 101',
    ]);
    _bookings.add(b);
    notice(
      'Welcome to the demo',
      'Explore bookings and open a demo room code to try guest services. Nothing is sent to a hotel.',
      'portal',
      '',
    );
  }
}
