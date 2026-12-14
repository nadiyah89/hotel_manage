import '../api/customer_api_contracts.dart';
import '../api/production_customer_api.dart';

int _int(Object? value) => value is int
    ? value
    : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
String _text(Object? value) => value is String
    ? value
    : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
CustomerJson _json(Object? value) => value is CustomerJson
    ? value
    : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
List<CustomerJson> _jsonList(Object? value) => value is List &&
        value.every((element) => element is CustomerJson)
    ? value.cast<CustomerJson>()
    : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
List<String> _strings(Object? value) => value is List &&
        value.every((element) => element is String)
    ? List<String>.unmodifiable(value.cast<String>())
    : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
DateTime _date(Object? value) => DateTime.tryParse(_text(value)) ??
    (throw const CustomerApiException(CustomerApiErrorKind.invalidResponse));

class ProductionCategory {
  ProductionCategory.fromJson(CustomerJson value)
      : id = _int(value['id']),
        name = _text(value['name']),
        description = _text(value['description']),
        maxAdults = _int(value['maxAdults']),
        maxChildren = _int(value['maxChildren']),
        facilities = _strings(value['facilities']),
        media = _strings(value['media']);
  final int id, maxAdults, maxChildren;
  final String name, description;
  final List<String> facilities, media;
}

class ProductionProperty {
  ProductionProperty.fromJson(CustomerJson value)
      : id = _int(value['id']),
        organizationId = _int(value['organizationId']),
        name = _text(value['name']),
        city = _text(value['city']),
        address = _text(value['address']),
        currency = _text(value['currency']),
        categories = List.unmodifiable(
          _jsonList(value['categories']).map(ProductionCategory.fromJson),
        );
  final int id, organizationId;
  final String name, city, address, currency;
  final List<ProductionCategory> categories;
}

class ProductionAvailability {
  ProductionAvailability.fromJson(CustomerJson value)
      : propertyId = _int(value['propertyId']),
        categoryId = _int(value['categoryId']),
        availableRooms = _int(value['availableRooms']),
        isAvailable = value['isAvailable'] is bool
            ? value['isAvailable'] as bool
            : throw const CustomerApiException(CustomerApiErrorKind.invalidResponse);
  final int propertyId, categoryId, availableRooms;
  final bool isAvailable;
}

class ProductionQuote {
  ProductionQuote.fromJson(CustomerJson value)
      : id = _text(value['id']),
        currency = _text(value['currency']),
        subtotalMinor = _int(value['subtotalMinor']),
        taxMinor = _int(value['taxMinor']),
        totalMinor = _int(value['totalMinor']),
        cancellationTerms = _text(value['cancellationTerms']),
        expiresAt = _date(value['expiresAt']);
  final String id, currency, cancellationTerms;
  final int subtotalMinor, taxMinor, totalMinor;
  final DateTime expiresAt;
}

class ProductionBooking {
  ProductionBooking.fromJson(CustomerJson value)
      : id = _text(value['id']),
        organizationId = _int(value['organizationId']),
        propertyId = _int(value['propertyId']),
        status = _text(value['status']),
        paymentStatus = _text(value['paymentStatus']),
        paymentMethod = _text(value['paymentMethod']),
        bookedQuote = ProductionQuote.fromJson(_json(value['bookedQuote']));
  final String id, status, paymentStatus, paymentMethod;
  final int organizationId, propertyId;
  final ProductionQuote bookedQuote;
}

/// Typed projections only. Every availability, quote, booking and financial
/// amount is obtained from the backend. This repository is not selected by the
/// app until a real customer credential provider and durable gateway exist.
class ProductionCustomerRepository {
  ProductionCustomerRepository(this.api);
  final ProductionCustomerApi api;

  Future<List<ProductionProperty>> properties() async =>
      List.unmodifiable((await api.properties()).map(ProductionProperty.fromJson));
  Future<ProductionAvailability> availability(CustomerJson stay) async =>
      ProductionAvailability.fromJson(await api.availability(stay));
  Future<ProductionQuote> quote(CustomerJson request) async =>
      ProductionQuote.fromJson(await api.quote(request));
  Future<ProductionBooking> book(CustomerJson request) async =>
      ProductionBooking.fromJson(await api.book(request));
  Future<List<ProductionBooking>> bookings() async =>
      List.unmodifiable((await api.bookings()).map(ProductionBooking.fromJson));
  Future<ProductionBooking> booking(String id) async =>
      ProductionBooking.fromJson(await api.booking(id));
  Future<CustomerJson> profile() => api.profile();
  Future<CustomerJson> stay(String id) => api.stay(id);
  Future<CustomerJson> folio(String id) => api.folio(id);
  Future<List<CustomerJson>> documents(String id) => api.documents(id);
  Future<List<CustomerJson>> notifications() => api.notifications();
}
