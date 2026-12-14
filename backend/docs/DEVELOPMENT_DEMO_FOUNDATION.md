# Phase 4A — shared Development Demo

## Isolation and startup

From `backend/`, build once into an isolated output (avoids overwriting an already-running normal executable):

```powershell
dotnet build Dotnetdashboard.csproj -c Debug --no-restore -p:UseAppHost=false -p:BaseOutputPath=bin/Phase4ADemo/
dotnet bin/Phase4ADemo/Debug/net8.0/Dotnetdashboard.dll --environment Development --DevelopmentDemo:Enabled=true --urls http://127.0.0.1:5086
```

The early Program branch runs before EF/Identity stores, Data Protection filesystem creation, schema upgrades, seeders, database health checks, automation/hold workers and real payment clients. These are not registered or executed. Absent/false retains normal startup, including its existing database initialization. Explicit true requires Development AND a Debug binary; malformed flags and Staging/Production/Profile/Release fail closed. Never deploy a Debug artifact as production.

The host prints a freshly generated ephemeral access code for each of the five primary staff roles and Housekeeping, KitchenChef, FnbService, Maintenance and Concierge. Use only fictional input. Codes/sessions are memory-only, not Identity credentials and not valid on normal MVC routes. Do not save/share console codes or use production passwords. Sessions last eight hours, can be logged out, and all expire on restart. Keep the host bound to loopback; use USB reverse for a physical phone.

Health: `http://127.0.0.1:5086/health` (process/demo readiness, not SQL readiness).

## Shared state, rules and contracts

One singleton `DemoWorkspace` implements `IDemoBookingLifecycle` for BOTH customer and staff adapters. Flutter caches API projections only. The previous local repository remains a UI-test fixture and is not selected by application startup. No mock fallback occurs on network/API failure. Primitive 4A.1 draft/fixture interfaces remain separate from real lifecycle operations; inserting a draft never reserves inventory.

All lifecycle mutations share one lock: validate category/property and guest input, checkout-exclusive nightly capacity, quote, hold, booking, assignment, cancellation, dining ticket delivery, payment simulation and checkout. Snapshots are immutable copies. Stable `DEMO-` references are identifiers, not ownership credentials. Customer ownership comes exclusively from server-created, random bearer sessions. Staff scope/role comes from a separate server-owned demo session and is evaluated with the existing approved HotelAuthorizationRules/role defaults.

Explicit illustrative scenario (NOT production policy): two demo properties in separate demo organizations; two physical rooms per category; 2 adults and 2 children per room; category tariff INR 5,000/night; zero demo tax, no discounts/enhancements/rate-plan products; 1–31-night technical request bound; existing ten-minute hold duration. Quote/hold expiry is fixed, retry does not extend it. A new review releases the previous unsubmitted hold. Cancellation of pending/confirmed demo bookings requires a reason, releases capacity and never initiates a refund. Disable this scenario rule with `--DevelopmentDemo:AllowCancellation=false`; terms are returned and snapshotted by the server.

Pay at Hotel confirms with the full amount outstanding. Simulated online success creates ONLY an isolated demo credit; failure can retry inside the original window. Pending online bookings expire and release capacity. No gateway is called. Submission/hold and payment duplicates cannot create another booking/credit. Mismatched reused keys are rejected. Final submission revalidates dates, guest occupancy, prices, hold and capacity; idempotent repeats return the existing booking.

Assignment validates physical-room category, scope and overlaps. Check-in requires today's valid stay window, confirmed booking, a Ready room assignment and successful simulated online result where applicable. Checkout requires an in-house stay and zero demo balance under the same lock; it marks the assigned room Dirty. The Demo Housekeeping workflow moves Dirty → Cleaning → Inspected → Ready (or back to Dirty after failed inspection), with existing Housekeeping.Work and Housekeeping.Inspect grants. Fixed-price Demo breakfast, restaurant and room-service items can be posted by staff with existing dining permissions. A customer room-service order enters a shared Kitchen ticket queue; F&B delivery posts the server-calculated amount to the stay folio. Other departmental workflows remain blocked until explicitly adapted; normal checkout prerequisites are unchanged outside demo mode. Invoice GET is a labelled read-only preview, never genuine issuance.

### Customer routes

All routes exist ONLY in this isolated host:

| Method / route | Contract |
|---|---|
| POST `/demo/api/session` | `{displayName}` -> opaque demo token, server customer ID, expiry |
| POST `/demo/api/accounts`; POST `/demo/api/accounts/login` | fictional in-memory account registration and re-login to the same customer ID |
| GET, PUT `/demo/api/profile` | owned in-memory account profile |
| DELETE `/demo/api/session` | bearer token -> revoke session |
| GET `/demo/api/properties` | properties with nested room categories, image references, demo tariffs/capacities, backend business date, cancellation terms |
| POST `/demo/api/availability` | StayInput -> `{available}` |
| POST `/demo/api/quotes` | StayInput + customer bearer -> immutable quote ID, price breakdown, expiry, terms |
| POST `/demo/api/holds` | `{quoteId,requestKey:UUID}` + bearer -> fixed-expiry hold |
| POST `/demo/api/holds/{id}/release` | owned unsubmitted hold -> release; consumed holds unchanged |
| POST `/demo/api/bookings` | `{holdId,paymentMethod}` + bearer -> authoritative booking |
| GET `/demo/api/bookings` | bearer -> owned list |
| GET `/demo/api/bookings/{id}` | bearer -> owned detail/confirmation/folio projection |
| POST `/demo/api/bookings/{id}/cancel` | `{value:reason}` + bearer |
| POST `/demo/api/bookings/{id}/simulation` | `{value:success|failure|retry}` + bearer |
| GET `/demo/api/bookings/{id}/stay`; GET `/demo/api/bookings/{id}/folio` | owned status, assigned room, charges, simulated payments and backend balance |
| GET `/demo/api/bookings/{id}/documents` | owned Demo invoice preview data; no valid tax invoice |
| GET `/demo/api/notifications`; POST `/demo/api/notifications/{id}/read` | owned booking/dining updates and backend-held read state |
| GET `/demo/api/dining/menu`; GET, POST `/demo/api/dining/orders` | fixed backend menu, owned tickets, in-house room-service order |
| GET, POST `/demo/api/guest-requests` | owned in-house guest requests; no outside service or charge |

StayInput: propertyId, categoryId, checkIn/checkOut (`yyyy-MM-dd`), rooms, adults, children, guestName, phone, email, requests. No trusted client prices, taxes, customer IDs or status. Price amounts are integer paise; INR only in this illustrative scenario. Expected errors use ProblemDetails with a demo code; 400 validation, 401 expired/missing session, 403 forbidden, 404 ownership/resource mismatch, 409 stale/competing state, 429 session rate limit. Unavailable normal routes return labelled 503. Requests are bounded and sessions rate-limited.

## Staff sessions and dashboard integration

Open `http://127.0.0.1:5086/demo/front-desk/login`; paste the desired role's ephemeral console code. Explicit simulation, not silent impersonation. The demo session cookie is HttpOnly/SameSite Strict; the selected MVC routes also use a demo sign-in cookie for the existing authentication scheme, without Identity stores. Mutations require antiforgery validation. HTTPS sets Secure. The host serves existing static assets for the Razor pages.

| Role | Sign-in landing / scope |
|---|---|
| SharannOSSuperAdmin | `/demo/platform`; platform overview, no implicit property operations |
| OrganizationAdmin | `/demo/organization`; DEMO-ORG-1 and compatible approved property operations |
| HotelManager | `/Dashboard`; DEMO-PROPERTY-1 operational/reservation visibility; `/demo/hotel` remains available |
| FrontDesk | `/GuestBookings`; reservations, assignment and check-in/out; `/demo/front-desk` remains available |
| Accounts | `/Finance`; scoped folio/payment status and invoice preview; `/demo/accounts` and simulated stores receipts are available |
| KitchenChef | `/demo/kitchen`; may move Demo tickets through Preparing and Ready, cannot deliver or post folio charges |
| FnbService | `/demo/dining`; may place Demo dining orders and deliver Ready tickets through `/demo/kitchen` |
| Housekeeping | `/demo/housekeeping`; starts room turnover after checkout; manager inspection marks Ready |
| Maintenance | `/demo/maintenance`; reports/resolves fictional work orders. Existing manager approval blocks vacant room inventory and releases it to Housekeeping |
| Concierge | `/demo/guest-services`; advances in-house customer requests within the staff property |

The separate `/demo/stores` board holds illustrative menu stock by property. Creating a dining ticket consumes stock; a receipt with a fictional supplier and idempotency key restores it. The existing Purchases.Manage grant controls receipts. This is not a purchasing, accounts payable or real supplier workflow. Customer Guest Services requests are submitted only for owned in-house bookings; the Concierge board advances them under the existing GuestServices.Work permission. Requests have no external fulfillment or financial effect.

Details: `/demo/front-desk/reservations/{id}`. Read-only preview: `/demo/front-desk/reservations/{id}/invoice`. Logout POST: `/demo/front-desk/logout` (CSRF required). Property/organization 2 is deliberately outside property-staff sessions to exercise isolation. These staff sessions are separate from customer bearer sessions and normal Identity credentials.

Phase 4A.4 also renders selected existing MVC/Razor pages through the isolated host: Dashboard, GuestBookings, RoomService Check-In/Departures and Finance. `DemoMvcSafety` allowlists actions before controller activation; `DemoMvcAdapter` maps the same singleton `DemoWorkspace` into the existing view models. Demo tenant, authorization and antiforgery services are registered without EF or Identity stores. The existing `_AdminLayout`, sidebar, branding and views render for these supported actions; unsupported database-backed actions are rejected. This does not make every normal dashboard route available in Demo mode.

The Finance ledger and folio drawer show the same in-memory stay state as the customer API. A Check-In or Departures link with `stayId` opens the requested stay's existing folio drawer on the Finance page. Invalid IDs are ignored by the page; the folio endpoint enforces property scope and read permission, and inaccessible IDs return a generic unavailable message. Payment recording remains simulated; invoice output is a labelled preview, not a real tax invoice.

## Flutter / Android

From `frontend/customer_mobile/`:

```powershell
# Physical USB phone: use your installed platform-tools adb executable.
& "$env:LOCALAPPDATA\Android\sdk\platform-tools\adb.exe" reverse tcp:5086 tcp:5086
flutter run --debug --dart-define=CUSTOMER_APP_ENV=development --dart-define=CUSTOMER_DEMO_ENABLED=true --dart-define=CUSTOMER_API_BASE_URL=http://127.0.0.1:5086
# Emulator: same flags, API base URL http://10.0.2.2:5086
```

Desktop loopback uses http://127.0.0.1:5086. No developer LAN IP is hardcoded. HTTP is allowed only in explicit Debug Development demo mode to localhost/127.0.0.1/10.0.2.2. Android debug network security permits only these hosts; main/profile/release keep cleartext disabled. TLS validation is never bypassed. Production/profile builds cannot select the demo repository. Future production HTTPS API integration stays separate.

Four tabs and existing booking/branding components remain. My stay reads owned backend stay, folio, invoice preview and Kitchen ticket state, and lets an in-house customer place the fixed-price Demo room-service item. Sign in with a fictional in-memory account via Account. Registration, login, profile and logout call the backend; passwords are salted and hashed in process memory. Only server-supported category tariff is shown, explicitly not a rate-plan product. Quotes/holds are loaded at review; no local pricing is trusted. Bookings poll every five seconds and have manual refresh/error/retry. Front Desk and Kitchen changes appear through the same backend. Flutter restart requires re-login while the backend process stays up; backend restart loses all accounts, bookings and sessions. Firebase/persistent restoration is deferred.

Walkthrough: create a fictional Demo account; choose DEMO Jaipur and the backend property business date as arrival, select category tariff and valid fictional guest counts, review and submit Pay at Hotel. FrontDesk sees the same ID, assigns DEMO-ROOM-101 and checks in. Customer My stay places a guest request; Concierge completes it. Customer places a room-service order. KitchenChef moves its ticket to Ready; FnbService delivers it, which posts the backend menu price to the folio. FrontDesk records a SIMULATED payment matching the new backend balance and checks out. Accounts sees the same folio and preview; Flutter refresh shows completed with a labelled Demo invoice. For online simulation, use only success/failure/retry controls; no card/UPI/provider form exists.

## Verification and boundaries

Focused backend tests cover the configuration gate, absence of DB/payment services/production controller mappings, shared singleton state, ownership/scope, immutable copies, capacity races, hold expiry/idempotency, cancellation configuration, simulation, folio settlement and an HTTP customer/staff/manager/accounts workflow. Flutter's shared_demo_http_test starts one isolated Debug host and drives the REAL Dart repository and staff HTML/form endpoints; it captures ephemeral codes only in memory and stops its own host. shared_demo_ui_test covers network failure/retry, empty results without fallback and four-tab preservation. No database is used by these tests.

No browser or physical-device acceptance is implied by HTTP/widget tests. Backend restart loses ALL records, sessions and codes. Multiple backend processes do NOT share state. Use one process for both clients. Old UI-test fixtures are not integration evidence. Only approved demo routes can access this workspace; no production booking/payment/EF conversion path exists. SQL Server integration, Firebase Phone OTP and real payment gateway configuration are outside Phase 4A.

The Demo invoice PDF is rendered on the phone from backend booking, charge, payment and balance projections. It is a preview, not an issued financial document. The normal `/api/v1/customer` production contract remains unregistered and returns 503 in the normal host; the working in-memory Demo uses `/demo/api` only. The existing MVC/Razor Housekeeping, FoodOrders/KOT, Inventory, Stores, Maintenance, Guest Services and administration workflows still require explicit Demo adapters; the separate `/demo/housekeeping`, `/demo/kitchen`, `/demo/dining`, `/demo/stores`, `/demo/maintenance` and `/demo/guest-services` boards do not prove those legacy department screens work without a database. Supplier purchasing, real maintenance dispatch and actual guest-service fulfillment remain outside these fixed Demo scenarios. Phase 4A acceptance for the full hotel project remains pending those adapters and a new department-level walkthrough.

Phase 4B remains separate: reviewed SQL schema/adapters, durable customer ownership, transactions/locking/concurrency across hosts, persistent idempotency, real tax/cancellation configuration, deployment secrets and actual integration acceptance. Firebase and live payment providers remain deferred. Demo data must never be promoted into genuine reservation/financial history.

## Source files changed for 4A.2 + 4A.3

Backend (10):
- Program.cs
- Controllers/BookingController.cs
- Application/DevelopmentDemo/DemoWorkspace.cs
- Application/DevelopmentDemo/DevelopmentDemoHost.cs
- Application/DevelopmentDemo/DemoBookingLifecycle.cs (new)
- Application/DevelopmentDemo/DemoSessions.cs (new)
- Application/DevelopmentDemo/DemoEndpoints.cs (new)
- SharannOS.Tests/DevelopmentDemoFoundationTests.cs
- SharannOS.Tests/DevelopmentDemoLifecycleTests.cs (new)
- docs/DEVELOPMENT_DEMO_FOUNDATION.md

Flutter (18):
- lib/api/development_demo_api.dart (new)
- lib/configuration/customer_app_config.dart
- lib/models/customer_models.dart
- lib/models/demo_invoice.dart
- lib/navigation/customer_app.dart
- lib/repositories/demo_repository.dart
- lib/repositories/development_demo_repository.dart (new)
- lib/screens/booking_screens.dart
- lib/screens/bookings_screens.dart
- lib/screens/discovery_screens.dart
- lib/screens/extras_screens.dart
- lib/widgets/components.dart
- android/app/src/main/AndroidManifest.xml
- android/app/src/debug/AndroidManifest.xml
- android/app/src/debug/res/xml/development_demo_network.xml (new)
- test/shared_demo_http_test.dart (new)
- test/shared_demo_ui_test.dart (new)
- test/customer_foundation_test.dart

The file lists above record the original 4A.2/4A.3 changes, not the entire current Phase 4A implementation. Phase 4A.4 additionally uses `DemoMvcAdapter.cs`, `DemoMvcSafety.cs`, selected legacy controllers and Razor views, and their focused `Demo*Tests.cs` files. Build/test outputs remain generated artifacts. No database schema change or production readiness is implied.
