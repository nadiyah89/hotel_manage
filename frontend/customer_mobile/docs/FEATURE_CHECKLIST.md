# Legacy customer UI feature checklist

Scope: local, in-memory Flutter simulation only. No HTTP, database, Firebase,
camera access, OTP, payment SDK, real bookings or real payment verification.
All amounts are explicitly labelled demonstration fixtures, not hotel offers.

## Inventory completed before screen implementation

Inspected customer entry points and their supporting contracts:

- `Controllers/BookingController.cs`: Index 73, Rooms 103, Enhancements 144,
  ProceedToGuestDetails 186, GuestDetails 217, Review 266, CreateBooking 493,
  Pay 767, RetryPayment 783, PaymentReturn 802, Confirmation 817.
- All seven `Views/Booking/*.cshtml`; `ViewModels/Booking/BookingViewModels.cs`;
  availability, booking enhancements, handoff, reservation payment and Tax services.
- `Controllers/GuestController.cs`: Room 27, Qr 65, BookRoom 78, OrderFood 119,
  Pay 199, VerifyPayment 215; `Views/Guest/{Room,Pay}.cshtml`.
- `Controllers/GuestPortalController.cs`: Access 135, OrderFood 253,
  RequestLaundry 397, BookSpaTreatment 455, VerifyPayment 637,
  RequestTrayPickup 687, RequestService 732; its context/feature validation.
- `Views/GuestPortal/{Access,Invalid}.cshtml`, QR presentation partials,
  `ViewModels/GuestPortal/GuestPortalViewModels.cs`, guest-portal JS/CSS,
  guest layout, food/laundry/spa/request models and services.
- `Controllers/AutomationController.cs:406` public token-based ViewDocument;
  document services; Notifications/Profile controllers (staff-only boundaries).
- Original `wwwroot/uploads/{brand,palace,rooms,venues,food}` assets,
  `wwwroot/css/sharannos-tokens.css`, booking/guest portal styles and scripts.

All controller actions in the Booking, Guest and GuestPortal controllers were
enumerated. QR printing/rotation, catalog editing, KDS, operational dispatch,
finance administration, company-profile editing and staff Identity are staff
features and are intentionally not customer screens. Their presentation data is
represented only where the guest portal actually exposes it.

## Implementation tracker

| Group | Features / secondary flows | Status |
|---|---|---|
| Discovery | hotel search, city/facility filters, sorting, empty results | Implemented (offline demo) |
| Property | gallery, facilities, location/contact, hotel information | Implemented (offline demo) |
| Rooms | categories, capacity, explicit demo rate plans, availability | Implemented (offline demo) |
| Stay | checkout-exclusive dates, adults/children/rooms validation | Implemented (offline demo) |
| Enhancements | fixed/per-night/per-guest/per-guest-night/request-only, notes | Implemented (offline demo) |
| Guests | full name, mobile, email, arrival, bed/floor, requests | Implemented (offline demo) |
| Price | integer-paise arithmetic, demo GST/CGST/SGST, totals, policy review | Implemented (offline demo) |
| Booking | review, Pay at Hotel simulation, duplicate-submit guard, confirmation | Implemented (offline demo) |
| Payments | Cashfree presentation, pending/success/failure/cancel/expired/retry | Implemented (offline demo) |
| My bookings | filters, details, status timeline, cancellation confirmation | Implemented (offline demo) |
| Documents | demo confirmation/invoice preview and copy, no real tax invoice | Implemented (offline demo) |
| Notifications | read/unread, mark all read, linked destination | Implemented (offline demo) |
| QR access | manual/simulated scan, invalid/expired/revoked/idle/disabled codes, context scopes | Implemented (offline demo) |
| Guest stay | room summary, resident-only services, public hotel info, pending legacy QR room booking request | Implemented (offline demo) |
| Dining | room/venue/table, categories/search/vegetarian/allergens/sold-out | Implemented (offline demo) |
| Cart | quantities, notes, subtotal/GST, Bill to Room/UPI/Cashfree presentation | Implemented (offline demo) |
| Food tracking | order details, payment verification pending, tray pickup | Implemented (offline demo) |
| Laundry | Laundry/Dry Cleaning/Pressing, item quantities, estimate, tracking | Implemented (offline demo) |
| Spa | treatment/duration, future appointment, preferences, confirmation tracking | Implemented (offline demo) |
| Housekeeping | water, towels, toiletries, linen/pillows, turndown, room cleaning | Implemented (offline demo) |
| Concierge | dining help, local recommendations, wellness inquiry | Implemented (offline demo) |
| Mobility | airport/local transfer, valet retrieval, luggage assistance | Implemented (offline demo) |
| Assistance | wake-up call, maintenance, request status/history | Implemented (offline demo) |
| Other guest requests | lost item, special occasion, complaint; explicit demo extensions | Implemented (offline demo) |
| Guest folio | room and service lines, outstanding balance, demo invoice | Implemented (offline demo) |
| Profile | edit/validate local customer, sign-out, local state explanation | Implemented (offline demo) |
| Authentication LAST | sign-in/registration/recovery presentation; no real identity/OTP | Implemented (offline demo) |
| Branding | original logo/photos, tokens, legacy/adaptive Android launcher | Implemented (offline demo) |
| Verification | focused model/repository/widget tests, analysis | Implemented (offline demo) |

## Source boundaries and decisions

The legacy does not expose a complete customer-account discovery/history/profile
API. Those requested mobile experiences are local UI extensions, not assertions
that backend endpoints exist. Rate-plan options are demo choices (legacy booking
uses category base tariffs). Notifications are guest-local demo events, not the
staff notification controller. Guest cancellation has no invented refund result.

Tax fixtures follow the legacy demo defaults: room 12% below INR 7,500 / 18% at
or above, food 5%, ancillary services 18%, exclusive pricing, half-up paise
rounding. These are UI calculation examples, not production GST advice. Legacy
booking cancellation text is displayed as a legacy example, never a promise of
an automatic refund. Request-only enhancements are excluded from charged totals.

Demo access codes are local constants, never real guest credentials or signed QR
tokens. Public hotel context has no guest records; venue/table contexts cannot
bill a resident room or use room-only services. Simulated hotel updates are
labelled and never represent real staff actions. State resets on app restart.

## Verification results

- Focused repository/branding tests: 22 passed.
- Focused customer widget/navigation tests: 15 passed.
- Total: 37 passed, 0 failed. Tests use local state only; no live services.
- Static analysis is run separately; see README for the final result.
- Five density launcher icons match the original legacy launcher PNG byte-for-byte.
- Adaptive icon XML and original transparent logo are covered by offline checks.

No APK build, emulator/phone installation or physical-device acceptance was performed. QR scanning is an explicit simulation/manual code entry; there is no camera permission or token verification. Invoices are demo previews/copies, not issued financial documents or PDF exports. App state intentionally resets on restart. Real authentication, OTP, reservations, payment/provider verification, notifications and data persistence remain excluded.
