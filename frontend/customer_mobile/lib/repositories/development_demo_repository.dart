import 'dart:async';
import 'dart:math';

import '../api/development_demo_api.dart';
import '../configuration/customer_app_config.dart';
import '../models/customer_models.dart';
import 'demo_repository.dart';

/// Cached API projections only. No local booking, tax, capacity or settlement engine.
class DevelopmentDemoRepository extends DemoRepository {
  DevelopmentDemoRepository(
    CustomerAppConfig config, {
    DemoApiTransport? transport,
  }) : api = transport ?? DevelopmentDemoApi(config),
       super(configuration: config, seed: false) {
    if (!config.canRunDemo) {
      throw const DemoApiError('Development Debug demo required.');
    }
  }
  final DemoApiTransport api;
  String? token;
  String customer = '';
  String policy = 'Load the backend demo scenario to view cancellation terms.';
  List<DemoHotel> hotels = [];
  DateTime? backendBusinessDate;
  List<DemoBooking> rows = [];
  final Map<String, DemoJson> reviews = {};
  final Map<String, ({DemoJson quote, String requestKey})> _pendingHolds = {};
  bool busy = false;
  bool actionBusy = false;
  String? error;
  bool disposed = false;
  int generation = 0;
  Timer? poller;
  @override
  bool get usesSharedBackend => true;
  @override
  bool get signedIn => token != null;
  @override
  bool get networkBusy => busy || actionBusy;
  @override
  String? get networkError => error;
  @override
  String get cancellationTerms => policy;
  @override
  DateTime get propertyToday => backendBusinessDate ?? day(DateTime.now());
  @override
  List<DemoBooking> get bookings => List.unmodifiable(rows);
  static String key() => List.generate(16, (_) => Random.secure().nextInt(256))
      .asMap()
      .entries
      .map(
        (e) =>
            '${[4, 6, 8, 10].contains(e.key) ? '-' : ''}${e.value.toRadixString(16).padLeft(2, '0')}',
      )
      .join();
  @override
  BookingDraft draft(DemoHotel hotel) {
    final d = BookingDraft(key(), hotel);
    d.checkIn = propertyToday.add(const Duration(days: 1));
    d.checkOut = propertyToday.add(const Duration(days: 2));
    return d;
  }
  void changed() {
    if (!disposed) notifyListeners();
  }

  Future<T> mutation<T>(Future<T> Function() work) async {
    if (actionBusy) {
      throw const DemoApiError('A demo request is already in progress.');
    }
    actionBusy = true;
    changed();
    try {
      return await work();
    } finally {
      actionBusy = false;
      changed();
    }
  }

  Future<DemoJson> call(String method, String path, [DemoJson? body]) async {
    final requestToken = token;
    try {
      return await api.request(method, path, body: body, token: requestToken);
    } on DemoApiError catch (e) {
      if (e.status == 401 && token == requestToken) {
        token = null;
        rows = [];
        reviews.clear();
        generation++;
      }
      error = e.message;
      changed();
      rethrow;
    }
  }

  @override
  Future<void> refreshCore() async {
    if (busy) return;
    busy = true;
    error = null;
    changed();
    final version = generation;
    try {
      final data = await call('GET', '/demo/api/properties');
      if (version != generation || disposed) return;
      hotels = (data['items'] as List)
          .map((p) => hotel(p as DemoJson))
          .toList();
      backendBusinessDate = DateTime.parse(data['businessDate'] as String);
      policy = data['cancellationTerms'] as String;
      if (signedIn) {
        final list = await call('GET', '/demo/api/bookings');
        if (version != generation || disposed) return;
        rows = (list['items'] as List)
            .map((b) => bookingFrom(b as DemoJson))
            .toList();
        final updates = await call('GET', '/demo/api/notifications');
        if (version != generation || disposed) return;
        notices
          ..clear()
          ..addAll((updates['items'] as List).map((item) {
            final n = item as DemoJson;
            return DemoNotice(n['title'] as String, n['body'] as String,
                'booking', n['bookingId'] as String, id: n['id'] as String)
              ..read = n['isRead'] as bool;
          }));
      }
    } finally {
      busy = false;
      changed();
    }
  }

  @override
  Future<void> readNoticeCore(DemoNotice n) async {
    if (n.id == null) return super.readNoticeCore(n);
    await call('POST', '/demo/api/notifications/${n.id}/read');
    n.read = true;
    changed();
  }

  @override
  Future<void> readAllCore() async {
    for (final n in notices.where((n) => !n.read).toList()) {
      await readNoticeCore(n);
    }
  }

  void startPolling() {
    if (!signedIn) return;
    poller ??= Timer.periodic(const Duration(seconds: 5), (_) {
      refreshCore().catchError((Object _) {});
    });
  }

  static DemoHotel hotel(DemoJson p) => DemoHotel(
    p['id'] as String,
    p['name'] as String,
    p['city'] as String,
    p['description'] as String,
    p['address'] as String,
    List<String>.from(p['images'] as List),
    List<String>.from(p['facilities'] as List),
    (p['rooms'] as List)
        .map(
          (r) => DemoRoom(
            r['id'] as String,
            r['name'] as String,
            r['adults'] as int,
            r['children'] as int,
            (r['roomIds'] as List).length,
            ['assets/hotels/bedroom.jpg'],
            [
              DemoRatePlan(
                'demo-category-tariff',
                'DEMO category tariff (not a rate-plan product)',
                r['nightlyPaise'] as int,
                'Server-configured illustrative tariff; 0% demo tax',
              ),
            ],
          ),
        )
        .toList(),
  );
  DemoBooking bookingFrom(DemoJson b) {
    final s = b['stay'] as DemoJson, p = b['price'] as DemoJson;
    final h = hotels.firstWhere((h) => h.id == s['propertyId']);
    final room = h.rooms.firstWhere((r) => r.id == s['categoryId']);
    final state = switch (b['status']) {
      'Confirmed' => BookingState.confirmed,
      'Checked in' => BookingState.checkedIn,
      'Checked out' => BookingState.completed,
      'Cancelled' => BookingState.cancelled,
      'Expired' => BookingState.expired,
      _ => BookingState.pending,
    };
    final result = DemoBooking(
      id: b['id'] as String,
      customerId: b['customer'] as String,
      hotel: h,
      roomName: room.name,
      roomId: room.id,
      planName: room.plans.single.name,
      checkIn: DateTime.parse(s['checkIn'] as String),
      checkOut: DateTime.parse(s['checkOut'] as String),
      rooms: s['rooms'] as int,
      adults: s['adults'] as int,
      children: s['children'] as int,
      guestName: s['guestName'] as String,
      phone: s['phone'] as String,
      email: s['email'] as String,
      requests: s['requests'] as String,
      preferences: 'Assigned: ${(b['assignedRooms'] as List).join(', ')}',
      quote: price(p),
      paymentMethod: b['paymentMethod'] as String,
      state: state,
      serverPaid: (b['payments'] as List).fold<int>(
        0,
        (sum, x) => sum + (x['amount'] as int),
      ),
      serverCharges: (b['charges'] as List).map((x) {
        final line = x as DemoJson;
        return DemoServerCharge(line['description'] as String, line['amount'] as int);
      }).toList(),
      serverBalance: b['balance'] as int,
      serverPolicy: b['cancellationTerms'] as String,
      payment: switch (b['payment']) {
        'Simulated paid' => PaymentState.paid,
        'Ready' => PaymentState.ready,
        'Failed' => PaymentState.failed,
        'Expired' => PaymentState.expired,
        _ => PaymentState.dueAtHotel,
      },
    );
    result.timeline.addAll(List<String>.from(b['history'] as List));
    return result;
  }

  static DemoQuote price(DemoJson p) => DemoQuote([
    PriceLine(
      'Backend DEMO room charges',
      p['subtotal'] as int,
      0,
      authoritativeTax: p['tax'] as int,
    ),
  ], false);
  DemoJson stay(BookingDraft d) => {
    'propertyId': d.hotel.id,
    'categoryId': d.room!.id,
    'checkIn': day(d.checkIn).toIso8601String().substring(0, 10),
    'checkOut': day(d.checkOut).toIso8601String().substring(0, 10),
    'rooms': d.rooms,
    'adults': d.adults,
    'children': d.children,
    'guestName': d.guestName,
    'phone': d.phone,
    'email': d.email,
    'requests': d.requests,
  };
  @override
  List<DemoHotel> discover({
    String query = '',
    String city = 'All',
    String facility = 'All',
    bool priceAscending = false,
  }) {
    final result = hotels
        .where(
          (h) =>
              '${h.name} ${h.city}'.toLowerCase().contains(
                query.toLowerCase(),
              ) &&
              (city == 'All' || h.city == city) &&
              (facility == 'All' || h.facilities.contains(facility)),
        )
        .toList();
    if (priceAscending) {
      result.sort(
        (a, b) => a.rooms.first.plans.first.nightlyPaise.compareTo(
          b.rooms.first.plans.first.nightlyPaise,
        ),
      );
    }
    return result;
  }

  @override
  int available(DemoHotel hotel, DemoRoom room, DateTime start, DateTime end) =>
      throw StateError('Request server availability.');
  @override
  void validateStay(BookingDraft d) {
    if (d.room == null) throw StateError('Select a category.');
    if (d.plan == null) throw StateError('Select a tariff before continuing.');
  }

  @override
  Future<int> loadAvailability(BookingDraft d) async {
    validateStay(d);
    return (await call('POST', '/demo/api/availability', stay(d)))['available']
        as int;
  }

  @override
  DemoQuote quote(BookingDraft d) {
    final q = reviews[d.id];
    if (q == null) throw StateError('Request a backend quote first.');
    return price(q['price'] as DemoJson);
  }

  @override
  Future<DemoQuote> loadQuote(BookingDraft d) async {
    validateStay(d);
    if (!signedIn) {
      throw const DemoApiError(
        'Sign in to a fictional demo account using the Account tab before booking.',
      );
    }
    await releaseReview(d);
    var pending = _pendingHolds[d.id];
    if (pending == null) {
      final q = await call('POST', '/demo/api/quotes', stay(d));
      pending = (quote: q, requestKey: key());
      _pendingHolds[d.id] = pending;
    }
    try {
      final hold = await call('POST', '/demo/api/holds', {
        'quoteId': pending.quote['id'],
        'requestKey': pending.requestKey,
      });
      _pendingHolds.remove(d.id);
      reviews[d.id] = {...pending.quote, 'holdId': hold['id']};
      return price(pending.quote['price'] as DemoJson);
    } on DemoApiError catch (e) {
      if (e.status == 404 || e.status == 409) {
        _pendingHolds.remove(d.id);
      }
      rethrow;
    }
  }

  @override
  Future<void> releaseReview(BookingDraft d) async {
    _pendingHolds.remove(d.id);
    final q = reviews[d.id];
    if (q != null) {
      await call('POST', '/demo/api/holds/${q['holdId']}/release');
      reviews.remove(d.id);
    }
  }

  @override
  String? reviewNotice(BookingDraft d) => reviews[d.id] == null
      ? null
      : 'DEMO hold expires ${reviews[d.id]!['expires']}. Stale holds require a fresh review.';
  @override
  DemoBooking submit(BookingDraft d, {bool roomRequest = false}) =>
      throw StateError('Use shared backend submission.');
  @override
  Future<DemoBooking> submitCore(BookingDraft d) => mutation(() async {
    validateStay(d);
    final q = reviews[d.id];
    if (q == null) throw const DemoApiError('Review the backend quote first.');
    final b = await call('POST', '/demo/api/bookings', {
      'holdId': q['holdId'],
      'paymentMethod': d.paymentMethod == 'Pay at Hotel'
          ? 'Pay at Hotel'
          : 'Simulated online',
    });
    return acceptBooking(b);
  });
  DemoBooking acceptBooking(DemoJson json) {
    if (token == null || json['customer'] != customer) {
      throw const DemoApiError(
        'Demo session changed; refresh your current bookings.',
      );
    }
    generation++;
    final b = bookingFrom(json);
    rows = [b, ...rows.where((x) => x.id != b.id)];
    error = null;
    changed();
    return b;
  }

  Future<DemoJson> loadStayInfo(String bookingId) =>
      call('GET', '/demo/api/bookings/$bookingId/stay');
  Future<DemoJson> loadFolioInfo(String bookingId) =>
      call('GET', '/demo/api/bookings/$bookingId/folio');
  Future<DemoJson> loadDocumentInfo(String bookingId) =>
      call('GET', '/demo/api/bookings/$bookingId/documents');
  Future<DemoJson> loadDiningMenu() => call('GET', '/demo/api/dining/menu');
  Future<DemoJson> loadQrContext(String code, {String? bookingId}) {
    final query = <String, String>{'code': code};
    if (bookingId != null) query['bookingId'] = bookingId;
    return call('GET', '/demo/api/qr/context?${Uri(queryParameters: query).query}');
  }
  Future<DemoJson> loadDiningOrders() => call('GET', '/demo/api/dining/orders');
  Future<DemoJson> placeRoomServiceOrder(String bookingId, int quantity) =>
      call('POST', '/demo/api/dining/orders',
          {'bookingId': bookingId, 'itemCode': 'room-service-meal', 'quantity': quantity});
  Future<DemoJson> loadGuestRequests() => call('GET', '/demo/api/guest-requests');
  Future<DemoJson> placeGuestRequest(String bookingId, String description,
      {String category = 'Other'}) =>
      call('POST', '/demo/api/guest-requests',
          {'bookingId': bookingId, 'description': description, 'category': category});

  @override
  DemoBooking booking(String id) => rows.firstWhere((b) => b.id == id);
  @override
  void cancelBooking(String id, String reason) =>
      throw StateError('Use server cancellation.');
  @override
  Future<void> cancelCore(String id, String reason) => mutation(() async {
    acceptBooking(
      await call('POST', '/demo/api/bookings/$id/cancel', {'value': reason}),
    );
  });
  @override
  void paymentOutcome(String id, PaymentState result) =>
      throw StateError('Use server simulation.');
  @override
  Future<void> simulateCore(String id, PaymentState state) =>
      mutation(() async {
        if (state != PaymentState.paid && state != PaymentState.failed) {
          throw const DemoApiError(
            'Only explicit success and failure simulations are supported.',
          );
        }
        acceptBooking(
          await call('POST', '/demo/api/bookings/$id/simulation', {
            'value': state == PaymentState.paid ? 'success' : 'failure',
          }),
        );
      });
  @override
  void retryPayment(String id) => throw StateError('Use server retry.');
  @override
  Future<void> retryCore(String id) => mutation(() async {
    acceptBooking(
      await call('POST', '/demo/api/bookings/$id/simulation', {
        'value': 'retry',
      }),
    );
  });
  @override
  Future<void> enterDemoAccount(String name, String email, String phone,
      {String? password, bool create = false}) async {
    if (password == null || password.length < 8) {
      throw const DemoApiError('Enter a fictional demo password.');
    }
    final s = await call('POST', create ? '/demo/api/accounts' : '/demo/api/accounts/login',
        create ? {'displayName': name, 'email': email, 'phone': phone, 'password': password}
            : {'email': email, 'password': password});
    generation++;
    token = s['token'] as String;
    customer = s['customer'] as String;
    final saved = s['profile'] as DemoJson;
    profile.name = saved['displayName'] as String;
    profile.email = saved['email'] as String;
    profile.phone = saved['phone'] as String;
    rows = [];
    reviews.clear();
    await refreshCore();
    startPolling();
  }

  @override
  Future<void> saveProfileCore(String name, String email, String phone,
      String company, String gstin) async {
    if (!signedIn) throw const DemoApiError('Sign in before updating the demo profile.');
    final saved = await call('PUT', '/demo/api/profile',
        {'displayName': name, 'email': email, 'phone': phone});
    super.saveProfile(saved['displayName'] as String, saved['email'] as String,
        saved['phone'] as String, company, gstin);
  }

  @override
  Future<void> signOut() async {
    try {
      if (token != null) await call('DELETE', '/demo/api/session');
    } finally {
      generation++;
      token = null;
      rows = [];
      reviews.clear();
      poller?.cancel();
      poller = null;
      changed();
    }
  }

  @override
  void dispose() {
    disposed = true;
    poller?.cancel();
    api.close();
    super.dispose();
  }
}
