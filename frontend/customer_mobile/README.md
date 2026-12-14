# SharannOS customer mobile — legacy UI demo

## Phase 3 customer foundation

Demo access requires both `CUSTOMER_APP_ENV=development` and
`CUSTOMER_DEMO_ENABLED=true` in a debug build. Default, staging, profile and release
configurations never open demo screens, even when a repository is injected.
They show the branded unavailable screen until the approved customer integration
is implemented. Real API/authentication failure never falls back to local data.

Customer authentication has its own asynchronous interface and in-memory demo
implementation. No staff Identity login, bearer token, Firebase, OTP or credential
persistence is used. Restore only returns the current process-local persona;
restart resets it. Sign-out clears that session and guest-service access.

`lib/api/` provides a separate read-only typed transport/decoder contract, safe API
errors and existing message/ProblemDetails error-envelope types. Set
`CUSTOMER_API_BASE_URL` to an HTTPS base URL for future integration. No customer
resource route, production login DTO or booking/payment write is invented or
connected. Known staff API prefixes and MVC paths are rejected. Requests have a
15-second technical timeout, a 1 MiB response bound and no redirects or certificate
bypass. These are transport limits, not booking or authentication policy.

Backend inspection confirms `/api/v1/staff/*`, `/api/v1/owner/*`,
`/api/v1/manager/*` and laundry APIs are staff-facing. Existing `/Booking/*`
actions are MVC workflows, not a customer JSON contract. Phase 4 must define and
approve customer resource/authentication DTOs and reuse backend business services;
this foundation does not duplicate production pricing or booking logic.

Complete local customer presentation in the existing Android Flutter project.
All frontend changes are confined to this folder. The legacy ASP.NET Core
application, configuration, database files and solution are not modified.

## Experiences

- Explore: local property search, city/facility filters, price sorting, galleries,
  hotel information, categories, rate-plan selection and availability.
- Booking: dates/occupancy, enhancements and notes, guest/preferences/billing
  fields, integer-paise demo GST breakdown, review, Pay at Hotel, Cashfree
  presentation, payment pending/failure/retry/expiry, confirmation and cancellation.
- Bookings: local owned records, status filters, immutable price/policy context,
  timelines, demo invoice/confirmation preview and clipboard copy.
- My stay: room/venue/table/public QR contexts, invalid/expired/revoked/idle/disabled
  access states, legacy pending room-booking requests, dining filters/cart,
  room billing/UPI reference presentation, orders, tray pickup, laundry, spa,
  housekeeping, water, linen/pillows, concierge, transport, valet, luggage,
  wake-up, maintenance and Front Desk requests with tracking.
- Account: local profile and notification read/link states; sign-in, registration
  and recovery UI implemented last, without OTP or real authentication.

Every screen carries a LOCAL UI DEMO banner. Property records, tariffs and tax
examples are fixtures. Photos/logo/icon are copies of original legacy assets;
photographs are labelled illustrative. No real booking, payment, dispatch,
invoice, notification, account or hotel claim is made.

## Architecture

- lib/models/customer_models.dart — frontend models and integer-paise totals.
- lib/mock_data/demo_catalog.dart — explicit fictional catalogue and demo rules.
- lib/repositories/demo_repository.dart — in-memory state, validation and transitions.
- lib/screens/ — customer feature groups, including authentication presentation.
- lib/navigation/customer_app.dart — four-tab shell and route navigation.
- lib/theme/brand_theme.dart — original burgundy/gold/ivory brand tokens.
- lib/widgets/components.dart — shared pages, forms, pricing and image fallback.
- docs/FEATURE_CHECKLIST.md — legacy inventory, source boundaries and completion.
- docs/ASSET_SOURCES.md — original asset paths; copies retain original bytes.

## Try the UI

Use Flutter 3.50.0 stable / Dart 3.14.0 from this directory:

```powershell
flutter pub get --offline
flutter analyze --no-pub
flutter test --no-pub test/demo_repository_test.dart test/customer_ui_test.dart
flutter run --debug --dart-define=CUSTOMER_APP_ENV=development --dart-define=CUSTOMER_DEMO_ENABLED=true
```

The final command is optional and was not executed during implementation.
No backend needs to be running. Android application ID remains
com.sharannos.customer_mobile; launcher label is SharannOS Demo. Legacy raster
and adaptive launcher resources use the original SharannOS artwork.

In My stay use DEMO-ROOM-101, DEMO-VENUE, DEMO-TABLE-4 or DEMO-HOTEL. Also try
DEMO-ROOM-IDLE, DEMO-DISABLED, EXPIRED and REVOKED. Simulate QR scan chooses
only these local fixture codes; it never opens the camera or accepts real tokens.

For booking: select a property/category, explicitly choose a rate plan, check
availability, select optional enhancements, enter fictional guest details and
review. Acknowledgement is required before a simulated submission. Cashfree
outcome controls are explicitly local. A payment reference alone never means paid.

Guest-service screens allow labelled simulated hotel status updates, so the full
tracking flow can be exercised without staff endpoints. Laundry/spa prices remain
estimates and are not silently posted to the guest folio.

## Verification and remaining boundaries

Phase 3 verification: Dart analysis reports no issues. The focused customer
foundation, UI and repository selection initially passed 43 tests; one branding
fixture still referenced the pre-restructure logo path. It now references the
backend copy. The focused foundation/branding retest passed all 8 tests. These
selections overlap. Cached SDK tools were invoked directly after the Flutter batch
launcher stalled; no application, backend, APK or phone installation was launched.

Historical UI verification: 37 passed, 0 failed (22 repository/branding + 15 UI/navigation).
No APK/device build or installation is part of Phase 3 verification.

State lives only in memory and resets on app restart. Demo screens have no HTTP,
Firebase, OTP, payment SDK, database, camera permission or real credentials.
The API transport foundation is separate and is not invoked by demo repositories.
Invoice generation/viewing/downloading remains local demo PDF functionality;
no valid tax invoice is issued.
Production rates, policies, account isolation, availability and payment verification
must come from a separately approved backend integration. Staff-only legacy
administration is outside this customer application.
