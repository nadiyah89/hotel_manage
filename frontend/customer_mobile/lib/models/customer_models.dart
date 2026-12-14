enum BookingState {
  pending,
  confirmed,
  checkedIn,
  completed,
  cancelled,
  expired,
}

enum PaymentState {
  dueAtHotel,
  ready,
  pending,
  paid,
  failed,
  cancelled,
  expired,
}

enum PortalContext { room, venue, table, hotel }

enum PriceBasis { booking, night, guest, guestNight, request }

// Calendar-date arithmetic must not lose a night across device DST changes.
DateTime day(DateTime d) => DateTime.utc(d.year, d.month, d.day);
String dateLabel(DateTime d) =>
    '${d.day.toString().padLeft(2, '0')}/${d.month.toString().padLeft(2, '0')}/${d.year}';
String money(int paise) => '₹${(paise / 100).toStringAsFixed(2)}';
String stateLabel(Enum value) => value.name.replaceAllMapped(
  RegExp('[A-Z]'),
  (m) => ' ${m[0]!.toLowerCase()}',
);

class DemoHotel {
  const DemoHotel(
    this.id,
    this.name,
    this.city,
    this.description,
    this.address,
    this.images,
    this.facilities,
    this.rooms,
  );
  final String id, name, city, description, address;
  final List<String> images, facilities;
  final List<DemoRoom> rooms;
}

class DemoRoom {
  const DemoRoom(
    this.id,
    this.name,
    this.adults,
    this.children,
    this.inventory,
    this.images,
    this.plans,
  );
  final String id, name;
  final int adults, children, inventory;
  final List<String> images;
  final List<DemoRatePlan> plans;
}

class DemoRatePlan {
  const DemoRatePlan(this.id, this.name, this.nightlyPaise, this.description);
  final String id, name, description;
  final int nightlyPaise;
}

class Enhancement {
  const Enhancement(
    this.id,
    this.name,
    this.description,
    this.price,
    this.basis, {
    this.guaranteed = true,
    this.taxBps = 1800,
  });
  final String id, name, description;
  final int price, taxBps;
  final PriceBasis basis;
  final bool guaranteed;
  String get pricingLabel => switch (basis) {
    PriceBasis.booking => 'per booking',
    PriceBasis.night => 'per night',
    PriceBasis.guest => 'per guest',
    PriceBasis.guestNight => 'per guest / night',
    PriceBasis.request => 'request only · not charged',
  };
}

class DemoProfile {
  DemoProfile({
    this.id = 'demo-customer',
    this.name = 'Demo Guest',
    this.email = '',
    this.phone = '',
    this.company = '',
    this.gstin = '',
  });
  final String id;
  String name, email, phone, company, gstin;
}

class BookingDraft {
  BookingDraft(this.id, this.hotel)
    : checkIn = day(DateTime.now()).add(const Duration(days: 1)),
      checkOut = day(DateTime.now()).add(const Duration(days: 2));
  final String id;
  final DemoHotel hotel;
  DemoRoom? room;
  DemoRatePlan? plan;
  DateTime checkIn, checkOut;
  int adults = 1, children = 0, rooms = 1;
  final Map<String, int> enhancements = {};
  final Map<String, String> enhancementNotes = {};
  String guestName = '',
      phone = '',
      email = '',
      requests = '',
      arrival = '',
      bed = 'No preference',
      floor = 'No preference',
      company = '',
      gstin = '';
  String paymentMethod = 'Pay at Hotel';
  bool interState = false;
  int get nights => day(checkOut).difference(day(checkIn)).inDays;
}

class PriceLine {
  const PriceLine(
    this.title,
    this.base,
    this.taxBps, {
    this.requestOnly = false,
    this.notes = '',
    this.authoritativeTax,
  });
  final String title, notes;
  final int base, taxBps;
  final bool requestOnly;
  final int? authoritativeTax;
  int get tax =>
      authoritativeTax ?? (requestOnly ? 0 : (base * taxBps + 5000) ~/ 10000);
  int get total => requestOnly ? 0 : base + tax;
}

class DemoQuote {
  DemoQuote(List<PriceLine> lines, this.interState)
    : lines = List.unmodifiable(lines);
  final List<PriceLine> lines;
  final bool interState;
  int get subtotal =>
      lines.where((l) => !l.requestOnly).fold(0, (sum, l) => sum + l.base);
  int get tax => lines.fold(0, (sum, l) => sum + l.tax);
  int get cgst => interState ? 0 : (tax + 1) ~/ 2;
  int get sgst => interState ? 0 : tax - cgst;
  int get igst => interState ? tax : 0;
  int get total => subtotal + tax;
}

class DemoBooking {
  DemoBooking({
    required this.id,
    required this.customerId,
    required this.hotel,
    required this.roomName,
    required this.roomId,
    required this.planName,
    required this.checkIn,
    required this.checkOut,
    required this.rooms,
    required this.adults,
    required this.children,
    required this.guestName,
    required this.phone,
    required this.email,
    required this.requests,
    required this.preferences,
    required this.quote,
    required this.paymentMethod,
    required this.state,
    required this.payment,
    this.company = '',
    this.gstin = '',
    this.serverPaid,
    this.serverCharges = const [],
    this.serverBalance,
    this.serverPolicy,
  });
  final String id,
      customerId,
      roomName,
      roomId,
      planName,
      guestName,
      phone,
      email,
      requests,
      preferences,
      paymentMethod;
  final DemoHotel hotel;
  final int? serverPaid;
  final int? serverBalance;
  final List<DemoServerCharge> serverCharges;
  final String? serverPolicy;
  final String company, gstin;
  final DateTime checkIn, checkOut;
  final int rooms, adults, children;
  final DemoQuote quote;
  BookingState state;
  PaymentState payment;
  String cancellationReason = '';
  final List<String> timeline = [];
}

class DemoServerCharge {
  const DemoServerCharge(this.description, this.amount);
  final String description;
  final int amount;
}

class MenuItem {
  const MenuItem(
    this.id,
    this.name,
    this.category,
    this.price,
    this.image, {
    this.vegetarian = true,
    this.available = true,
    this.allergens = '',
  });
  final String id, name, category, image, allergens;
  final int price;
  final bool vegetarian, available;
}

class DemoOrder {
  DemoOrder(
    this.id,
    this.customerId,
    this.context,
    this.location,
    Map<MenuItem, int> items,
    this.notes,
    this.method,
  ) : items = Map.unmodifiable(items);
  final String id, customerId, location, notes, method;
  final PortalContext context;
  final Map<MenuItem, int> items;
  String status = 'New';
  String payment = 'Pending';
  bool trayRequested = false;
  final List<String> timeline = ['Simulated order received'];
  int get subtotal =>
      items.entries.fold(0, (sum, e) => sum + e.key.price * e.value);
  int get tax => (subtotal * 500 + 5000) ~/ 10000;
  int get total => subtotal + tax;
}

class ServiceSpec {
  const ServiceSpec(this.code, this.title, this.description, this.fields);
  final String code, title, description;
  final List<String> fields;
}

class DemoRequest {
  DemoRequest(
    this.id,
    this.customerId,
    this.service,
    this.details,
    this.estimate, {
    this.appointment,
  });
  final String id, customerId, service, details;
  final int? estimate;
  final DateTime? appointment;
  String status = 'Requested';
  final List<String> timeline = ['Simulated request received'];
}

class DemoNotice {
  DemoNotice(this.title, this.message, this.destination, this.reference,
      {this.id});
  final String title, message, destination, reference;
  final String? id;
  bool read = false;
}

class PortalAccess {
  const PortalAccess(
    this.context,
    this.location, {
    this.hasStay = true,
    this.servicesEnabled = true,
  });
  final PortalContext context;
  final String location;
  final bool hasStay, servicesEnabled;
  bool get resident => context == PortalContext.room && hasStay;
  bool get canOrder =>
      servicesEnabled &&
      (resident ||
          context == PortalContext.venue ||
          context == PortalContext.table);
}
