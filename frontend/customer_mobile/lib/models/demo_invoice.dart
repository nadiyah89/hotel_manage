import '../mock_data/demo_catalog.dart';
import 'customer_models.dart';

/// A document snapshot only: creating an invoice never changes a booking/folio.
class DemoInvoice {
  DemoInvoice.fromBooking(
    DemoBooking booking, {
    List<DemoOrder> roomDining = const [],
    DateTime? generatedAt,
  }) : generatedAt = generatedAt ?? DateTime.now(),
       reference = booking.id,
       hotelName = booking.hotel.name,
       address = booking.hotel.address,
       guestName = booking.guestName,
       phone = booking.phone,
       email = booking.email,
       company = booking.company,
       suppliedGstin = booking.gstin,
       room = booking.roomName,
       plan = booking.planName,
       checkIn = booking.checkIn,
       checkOut = booking.checkOut,
       nights = day(booking.checkOut).difference(day(booking.checkIn)).inDays,
       rooms = booking.rooms,
       adults = booking.adults,
       children = booking.children,
       bookingStatus = stateLabel(booking.state),
       paymentMethod = booking.paymentMethod,
       paymentStatus = stateLabel(booking.payment),
       cancelled = booking.state == BookingState.cancelled,
       cancellationReason = booking.cancellationReason,
       requests = booking.requests,
       preferences = booking.preferences,
       quote = DemoQuote(booking.quote.lines, booking.quote.interState),
       dining = List.unmodifiable([
         for (final order in roomDining)
           InvoiceDiningLine(order.id, order.subtotal, order.tax),
       ]),
       extraCharges = List.unmodifiable([
         for (final charge in booking.serverCharges)
           InvoiceChargeLine(charge.description, charge.amount, 0),
       ]),
       paid =
           booking.serverPaid ??
           (booking.payment == PaymentState.paid ? booking.quote.total : 0),
       serverBalance = booking.serverBalance,
       serverPolicy = booking.serverPolicy;

  static const disclaimer = 'DEMO INVOICE — NOT A VALID TAX INVOICE';
  final String reference, hotelName, address, guestName, phone, email;
  final String company, suppliedGstin, room, plan;
  final String bookingStatus, paymentMethod, paymentStatus;
  final String cancellationReason, requests, preferences;
  final DateTime checkIn, checkOut, generatedAt;
  final int nights, rooms, adults, children, paid;
  final int? serverBalance;
  final bool cancelled;
  final DemoQuote quote;
  final List<InvoiceDiningLine> dining;
  final List<InvoiceChargeLine> extraCharges;

  String get number => 'DEMO-INV-$reference';
  String get fileName =>
      'SharannOS_${number.replaceAll(RegExp(r'[^A-Za-z0-9_-]'), '_')}.pdf';
  int get diningSubtotal => dining.fold(0, (sum, row) => sum + row.base);
  int get diningTax => dining.fold(0, (sum, row) => sum + row.tax);
  int get subtotal => quote.subtotal + diningSubtotal +
      extraCharges.fold(0, (sum, line) => sum + line.base);
  int get tax => quote.tax + diningTax;
  // No separate discount exists in the demo snapshot. Any stored line
  // adjustment is already included in subtotal; never deduct it twice.
  int get discount => 0;
  int get total => subtotal + tax;
  int get outstanding => serverBalance ?? total - paid;
  List<InvoiceChargeLine> get charges {
    final rows = <InvoiceChargeLine>[];
    for (var index = 0; index < quote.lines.length; index++) {
      final line = quote.lines[index];
      if (line.requestOnly) continue;
      final suffix = RegExp(r' × (\d+)$').firstMatch(line.title);
      final quantity = index == 0 && nights > 0 && rooms > 0
          ? nights * rooms
          : suffix == null
          ? null
          : int.tryParse(suffix.group(1)!);
      rows.add(
        InvoiceChargeLine(
          index == 0
              ? '$room — $nights night(s), $rooms room(s)'
              : suffix == null
              ? line.title
              : line.title.substring(0, suffix.start),
          line.base,
          line.tax,
          quantity: quantity,
        ),
      );
    }
    for (final line in dining) {
      rows.add(
        InvoiceChargeLine(
          'Room-billed dining ${line.reference}',
          line.base,
          line.tax,
        ),
      );
    }
    rows.addAll(extraCharges);
    return List.unmodifiable(rows);
  }

  final String? serverPolicy;
  String get policy => serverPolicy ?? legacyCancellationExample;
  String get policyNote =>
      'Legacy demo example only; no booking-specific accepted policy is stored. '
      'No cancellation charge or automatic refund is calculated.';

  String get summary =>
      '$disclaimer\n$hotelName\n$address\nInvoice: $number\n'
      'Reference: $reference\nGuest: $guestName\nRoom: $room\n'
      '${dateLabel(checkIn)} → ${dateLabel(checkOut)} · $nights night(s)\n'
      'Subtotal: ${money(subtotal)}\nDemo tax: ${money(tax)}\n'
      'Demo document total: ${money(total)}\n'
      'Simulated paid: ${money(paid)}\nDemo outstanding: ${money(outstanding)}\n'
      'Payment: $paymentMethod · $paymentStatus\nBooking: $bookingStatus\n'
      'No real payment or tax document.';
}

class InvoiceChargeLine {
  const InvoiceChargeLine(
    this.description,
    this.base,
    this.tax, {
    this.quantity,
  });
  final String description;
  final int base, tax;
  final int? quantity;
  int get total => base + tax;
  int? get rate => quantity != null && quantity! > 0 && base % quantity! == 0
      ? base ~/ quantity!
      : null;
}

class InvoiceDiningLine {
  const InvoiceDiningLine(this.reference, this.base, this.tax);
  final String reference;
  final int base, tax;
  int get total => base + tax;
}
