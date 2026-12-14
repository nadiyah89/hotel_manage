# Customer API foundation — incomplete until durable integration

This is a production contract boundary, not a working production customer service.
It does not change the MVC/Razor dashboard or the isolated Development Demo.
The normal host registers a separate `CustomerBearer` authentication scheme whose
default verifier rejects every credential. No customer credential issuer, real
payment method, or `IProductionCustomerGateway` is registered. Public customer
routes return HTTP 503 until a gateway exists; protected routes reject requests
without a separately verified customer bearer credential. A staff Identity
cookie, staff bearer token or Demo session cannot stand in for a customer.

## Version 1 route inventory

| Method | Route | Current status |
|---|---|---|
| GET | `/api/v1/customer/properties` | 503, gateway deferred |
| GET | `/api/v1/customer/properties/{propertyId}` | 503, gateway deferred |
| POST | `/api/v1/customer/availability` | Validates shape; 503, gateway deferred |
| POST | `/api/v1/customer/quotes` | Customer bearer required; 503, gateway deferred |
| POST | `/api/v1/customer/holds` | Customer bearer and idempotency key required; 503 |
| DELETE | `/api/v1/customer/holds/{holdId}` | Customer bearer required; 503 |
| POST | `/api/v1/customer/bookings` | Customer bearer; PayAtHotel only; 503 |
| GET | `/api/v1/customer/bookings` | Customer bearer required; 503 |
| GET | `/api/v1/customer/bookings/{bookingId}` | Customer bearer required; 503 |
| POST | `/api/v1/customer/bookings/{bookingId}/cancellation-requests` | Customer bearer required; 503 |
| GET, PUT | `/api/v1/customer/me` | Customer bearer required; 503 |
| GET | `/api/v1/customer/bookings/{bookingId}/stay` | Customer bearer required; 503 |
| GET | `/api/v1/customer/bookings/{bookingId}/folio` | Customer bearer required; 503 |
| GET | `/api/v1/customer/bookings/{bookingId}/documents` | Customer bearer required; 503 |
| GET | `/api/v1/customer/notifications` | Customer bearer required; 503 |

DTO amounts are integer minor currency units. The client cannot set price, tax,
balance, booking state, payment state or customer ownership. Controller validation
checks date ordering and technical limits; a future gateway must apply the
property's business date and all configured policies. Model validation yields
400 responses; a missing backend yields labelled 503 `ProblemDetails`. Resources
are returned only when their customer, organization and property scope match.
The gateway must repeat ownership checks inside durable write transactions.

## Required deferred implementation and approval

1. Review and approve a durable customer identity model and binding to a
   provider-verified subject. Phone/email matching or a Demo display name must
   never establish booking ownership. Define account linking, token validation,
   revocation, expiry and recovery before replacing the rejecting verifier.
2. Review the schema for customer-to-booking ownership, property/organization
   scope, quote/hold ownership and immutable quote snapshots, idempotency keys,
   cancellation requests and document access. No migration has been created.
3. Implement `IProductionCustomerGateway` using existing property, availability,
   tax, enhancement, reservation, hold, billing and invoice services. It must
   validate active tenant/property, room/category and guest counts; use
   serializable transactions or equivalent locking across processes; reprice and
   recheck capacity at final submission; and make retries idempotent.
4. Project My Bookings, stay status, folio, issued documents and notifications
   from the same durable records as MVC/Razor. Never compute the customer's
   payable amount or invoice in Flutter. Cancellation must use configured
   policy and preserve payment/refund state; online payment remains disabled
   until its separate gateway review.
5. Add focused database integration tests for cross-customer and cross-property
   denial, quote/hold expiry, concurrent last-room booking, idempotent retries,
   cancellation, folio and invoice access. This laptop cannot verify those
   behaviours without an approved database integration.

`frontend/customer_mobile/lib/api/production_customer_api.dart` is an HTTPS-only
transport for these contracts. It has no credential source or screen wiring.
The non-Demo app intentionally remains unavailable until both the verifier and
gateway are installed. The Debug Development Demo continues to use its own
`/demo/api` path and singleton in-memory workspace.
