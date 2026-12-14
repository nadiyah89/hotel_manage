# Customer App / Legacy Alignment Audit

Audit date: 11 December 2026. Source inspection only.

Legacy root (`L`): `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS`

Flutter root (`F`): `L\frontend\customer_mobile`

All legacy paths below are relative to `L`; Flutter paths beginning `lib/`, `test/`, `assets/` or `docs/` are relative to `F`. Line references identify inspected declarations or relevant logic, not runtime verification.

## Overall assessment

**Partially aligned customer UI demonstration; not complete legacy functional parity.**

The Flutter app has a substantial, navigable local simulation: search, property cards, booking steps, payment states, bookings, QR-context demonstrations, food/cart, laundry, spa and assistance. It reuses legacy branding and illustrates several calculations correctly. However:

- Eleven public Palace pages were not comprehensively included in the original feature inventory. Experiences, events, about, contact, public wellness content, categorized gallery and interactive room exploration are missing or only superficially represented.
- There are verified differences in occupancy validation, room/rate selection, enhancement limits, tax presentation, cancellation guards, venue payment methods and service status models.
- Review-time inventory holds, authoritative quote acceptance, persisted reservations, verified Cashfree capture, scoped QR tokens, operational handoffs and secure documents are not implemented in Flutter. They are replaced by explicitly labelled local simulations.
- Customer identity, profile, booking history and notifications are mobile demo extensions; similarly named legacy staff controllers do not establish equivalent customer contracts.

The UI-only scope explains the absence of live integration. It does **not** establish that the simulation follows all legacy rules. No end-to-end workflow is certified production-ready by this audit.

## Evidence and classification

Inspected public `PalaceController`, `BookingController`, `GuestController`, customer-facing actions in `GuestPortalController`, their views/ViewModels, public document handling, supporting availability/hold/tax/payment/room-service services, public JavaScript/CSS, and the complete Flutter `lib/` and focused test files. Staff controller authorization declarations were checked only to distinguish staff contracts from customer functionality; staff dashboard views were outside scope.

No application launch, database access, migrations, seeders, Git commands, builds, tests or device operations were performed. The only created file is this requested report. Source inspection cannot prove database concurrency, provider availability, payment settlement, deployed configuration or device behavior.

Classification meanings:

- **Fully aligned:** the specific inspected concept or rule agrees; not a claim of live integration.
- **Partially aligned:** recognizable implementation with missing behavior or detail.
- **Missing:** no corresponding customer UI/workflow found.
- **Different from legacy:** a verified behavior or contract difference.
- **Demo-only / not yet integrated:** explicitly simulated, without the authoritative backend operation.
- **Not applicable:** staff-only or infrastructure functionality that should not become a customer screen.

## 1. Public MVC page inventory and UI concepts

All eleven routes are explicitly declared in `Controllers/PalaceController.cs:7–68`. `Program.cs:282,352–361` registers MVC/controller routes; these pages are separate from the transactional Booking flow. Their presence does not mean their promotional content is a live hotel offer.

| Legacy page and evidence | Flutter counterpart | Classification | Difference and correction |
|---|---|---|---|
| `/Palace` — `Index`, `Views/Palace/Index.cshtml:41,101,171,320,370,396` | `lib/screens/discovery_screens.dart:10` `DiscoveryScreen`, `:140` `PropertyScreen` | Partially aligned | Discovery replaces the public landing experience. Arrival/lounge, courtyard/pool storytelling, room-flow exploration and public section links are absent. Inventory these concepts explicitly and decide their mobile presentation before claiming full parity. |
| `/Palace/Suites` — `Suites`, `Views/Palace/Suites.cshtml:37–150` | `PropertyScreen` room cards; `StaySelectionScreen` | Partially aligned | Legacy presents five named room/suite offerings and enquiry links; Flutter uses different fixture categories/rate plans. Preserve the distinction between promotional suites and actually bookable category records. |
| `/Palace/Room` — `Room`, `Views/Palace/Room.cshtml:29–99` | `PropertyScreen`, no equivalent room-exploration screen | Missing | Illustrative 360 scene selection/fullscreen and interactive spatial-zone diagram are absent. `wwwroot/js/sharann-public-site.js:76,241,274` implements these interactions. A photograph carousel does not provide this workflow. |
| `/Palace/Dining` — `Dining`, `Views/Palace/Dining.cshtml:33,57,81` | `FoodMenuScreen`, `services_screens.dart:250` | Partially aligned | Public Verandah/Royal Cafe/in-room dining information and enquiry navigation are not equivalent to a guest food-order menu. Add the missing public information journey separately from ordering. |
| `/Palace/Dining/Signature` — `DiningDetail`, `Views/Palace/DiningDetail.cshtml:17,83` | Fixture food menu only | Missing | Public sample selections and reservation/enquiry CTA have no equivalent. Preserve their sample/promotional status; do not treat them as a live order catalog. |
| `/Palace/Wellness` — `Wellness`, `Views/Palace/Wellness.cshtml:28,41,54,67,76` | `SpaScreen`, `services_screens.dart:670` | Partially aligned | Resident treatment requests omit the public therapeutic, thermal/steam and yoga/meditation information and contact journey. |
| `/Palace/Experiences` — `Experiences`, `Views/Palace/Experiences.cshtml:28–76` | No dedicated counterpart | Missing | Lake excursions, heritage walks and private dining occasions with contact CTA were omitted. Generic concierge text is not a complete replacement. |
| `/Palace/Events` — `Events`, `Views/Palace/Events.cshtml:28–76` | No counterpart | Missing | Gardens/lawn, banquet hall, boardroom and enquiry journey omitted. |
| `/Palace/Gallery` — `Gallery`, `Views/Palace/Gallery.cshtml:26–92` | `PropertyScreen` image pager | Partially aligned | Architecture/rooms/dining/wellness filters, captions and fullscreen lightbox navigation are absent. Legacy filtering/lightbox behavior is in `wwwroot/js/sharann-public-site.js:363–432`. |
| `/Palace/About` — `About`, `Views/Palace/About.cshtml:17–53` | Hotel-information card only | Missing | Brand story, acoustic serenity, regional materiality and service content omitted. |
| `/Palace/Contact` — `Contact`, `Views/Palace/Contact.cshtml:29–84,99` | `HotelInformationScreen`, `extras_screens.dart:10` | Missing | Reservation enquiry form, room preference, dates and notes are absent. **Legacy form itself is client-only:** its inline submit handler displays a success alert without a persistence action. Reproduce its presentation honestly, not as a working reservation API. |
| Original logo, photographs and visual tokens — `wwwroot/`, `wwwroot/css/sharann-public-site.css:18–41` | Local `assets/`, `lib/theme/brand_theme.dart`, Android launcher resources | Partially aligned | Original imagery/logo and burgundy/gold identity are reused. Legacy public typography specifies Cormorant Garamond/Cinzel; Flutter is not a complete visual reproduction. Launcher presence does not establish screen/workflow parity. No branding change is required by this audit. |

**Accidental inventory omission:** `docs/FEATURE_CHECKLIST.md` lists the Booking/Guest/GuestPortal workflows and labels their offline implementation, but does not inventory these eleven Palace pages comprehensively. Its “inventory completed” statement must not be used as evidence that every customer-facing page was covered.

## 2. Discovery, booking, pricing and payment comparison

Legacy Booking pages inspected: `Views/Booking/Index.cshtml`, `Rooms.cshtml`, `Enhancements.cshtml`, `GuestDetails.cshtml`, `Review.cshtml`, `Pay.cshtml`, `Confirmation.cshtml`.

| Feature / legacy source | Flutter source / screen | Classification | Verified difference and correction |
|---|---|---|---|
| Property selection/search — `BookingController.Index:73`, `Rooms:103`, `ResolvePropertyAsync`; public Palace pages | `discovery_screens.dart` `DiscoveryScreen`; `demo_repository.dart:44` `discover` | Demo-only / not yet integrated | Three fixture hotels, city/facility filters and sorting are mobile demo features, not records returned by legacy discovery. Separate fixture content from actual property availability/configuration. |
| Property details, facilities, photos — Palace views and `Views/Booking/Rooms.cshtml` | `PropertyScreen` | Partially aligned | Core photo/facility concepts exist, but fixture hotels/details are not authoritative; public architectural/detail content and category-specific information are reduced. Map actual legacy fields before integration. |
| Category choice and tariff — `BookingController.Review:284–290`, `RoomCategory.BasePrice` | `StaySelectionScreen`, `demo_repository.dart:147` `quote` | Different from legacy | Flutter adds explicit room-only/breakfast rate plans and room quantity. Inspected legacy checkout uses one selected category and its base tariff, not this multi-room/rate-plan contract. Do not imply these demo choices are supported backend products. |
| Checkout-exclusive dates — `RoomAvailabilityService`, `BookingController.Review` | `customer_models.dart` date helpers; `demo_repository.dart:70` `available` | Fully aligned | Both treat checkout as the exclusive boundary and require a positive stay. This agreement covers date-overlap semantics only. |
| Stay length and date inputs — `BookingController.Index`, `Review:281`; `BookingSearchViewModel` | `StaySelectionScreen`; `validateStay:99` | Different from legacy | Flutter imposes a 365-night maximum and picker horizon. That exact business maximum is not defined by the inspected legacy booking validation. Treat it as a demo/UI restriction requiring approval, not inherited policy. |
| Adult/child occupancy — `RoomAvailabilityService.GetAvailableCategoriesAsync:308–321` | `demo_repository.dart:99–121` | Different from legacy | Legacy checks adults against MaxAdults and total guests against MaxAdults+MaxChildren. Flutter separately caps children at rooms × child capacity. Example: capacity 2 adults + 1 child, input 1 adult + 2 children passes legacy combined capacity but fails Flutter. Align deliberately, including single-room versus multi-room semantics. |
| Availability / physical rooms — `RoomAvailabilityService.CheckAsync`, category-capacity logic | `demo_repository.dart:70` | Demo-only / not yet integrated | Flutter subtracts local active bookings from static per-category inventory. No physical-room state, maintenance, real assignments or other sessions' reservations/holds are considered. Local last-room tests do not prove real availability guarantees. |
| Review hold — `BookingController.Review:435–467`; `InventoryHoldService.TryCreateAsync:11–69`, `ExpireDueAsync:77` | `ReviewScreen:333`, `DemoRepository.submit:181` | Missing | Legacy creates/reuses a 10-minute, persisted review-key/quote-bound hold; Flutter does not hold inventory during review or expire it by a clock. Manually simulating “expired payment” is not hold expiry. Model hold identity, expiry, reprice/review and release before live checkout. |
| Enhancement selection — `PropertyBookingEnhancementService`; `BookingController.Review:302–375` | `EnhancementsScreen:159`; `demo_catalog.dart`; `quote:147` | Partially aligned | Fixed/per-night/per-guest/per-guest-night and request-only concepts exist. Flutter uses a global fixture catalog rather than property enablement, visibility, dependent-feature flags and terms. Connect only explicitly available choices. |
| Enhancement validation | `booking_screens.dart` `EnhancementsScreen` | Different from legacy | Legacy validates selected quantity 1–10 and guest notes ≤500 characters. Flutter selection stops at 5 and notes have no matching 500-character limit. Align limits and validation messages. |
| Per-guest enhancement basis — `CalculateEnhancementPrice`, `BookingController.Review:284–285` | `demo_repository.dart:163–164`; `demo_catalog.dart:147,154` | Partially aligned | Calculation includes adults **and children**, matching legacy. Fixture descriptions say “per-adult,” contradicting the calculation. Correct the copy or obtain approval for a different basis; do not silently change pricing. |
| Guaranteed/requested enhancements — `Review:360–393`, snapshot and handoff creation | `PriceLine`, `DemoQuote`; `EnhancementsScreen` | Partially aligned | Request-only choices are visibly excluded from charged totals, which agrees conceptually. Fixtures do not exercise all configurable non-guaranteed priced options; no operational handoff or fulfillment state exists. Preserve requested/guaranteed distinction and accepted terms. |
| Guest details — `ViewModels/Booking/BookingViewModels.cs:70–87`; `GuestDetails:217` | `GuestDetailsScreen:225`, repository validators | Partially aligned | Name, phone, optional email, arrival, bed/floor preference and requests exist. Flutter requires name length ≥2 and a different phone regex; legacy uses Required/StringLength(100)/Phone. Company/GSTIN are added mobile fields without a matching inspected booking-input contract. Map approved fields and validation explicitly. |
| Room tax defaults — `TaxOptions`, `TaxService.CalculateRoomTax:41`; recorded `appsettings.json` Tax section | `demo_repository.dart:147`; `PriceLine.tax` | Partially aligned | Fixed INR 12% below ₹7,500 and 18% at/above matches recorded demo defaults; food 5%/service 18% are also illustrative defaults. Legacy rates/precision are configurable; Flutter hardcodes them. Do not present fixtures as current hotel pricing/tax authority. |
| CGST/SGST/IGST and rounding — `TaxService.ComputeBreakdown`; `Review` room/enhancement calculations | `DemoQuote.cgst/sgst/igst`, `customer_models.dart:157–159`; `ReviewScreen` | Different from legacy | Flutter lets the customer toggle interstate tax and splits aggregate tax; legacy Booking flow does not supply this customer-selected interstate flag and tax breakdown rounding occurs within individual calculations. Odd-paise multi-line splits can differ. Preserve authoritative server breakdowns; do not infer GST treatment from an unrestricted toggle. |
| Quote acceptance/snapshot — `Review:376–467`; `CreateBooking:540–575` | `ReviewScreen`; `submit:181`; `DemoBooking` | Partially aligned | Flutter snapshots quote/contact at local submission, but review is recalculated from mutable draft fixtures, not tied to a persisted immutable hold/accepted policy. Cancellation terms are not stored on `DemoBooking`. Bind eventual checkout to the accepted quote and policy version. |
| Pay at Hotel — `CreateBooking:493–656` | `ReviewScreen`; `submit` | Demo-only / not yet integrated | Local confirmation/due-at-hotel resembles the visible outcome. Legacy consumes a matching active hold, rechecks availability, creates guest/reservation records in a serializable transaction and triggers downstream handoffs. None of these guarantees comes from the local confirmed label. |
| Cashfree option availability — `Review:487`; `Pay`, gateway availability | `ReviewScreen` payment choices | Different from legacy | Flutter always offers Cashfree demonstration. Legacy gates online checkout on configured payment availability. Preserve clear demo wording; a real payment choice must reflect backend capability. |
| Online reservation lifecycle — `StartOnlineCheckoutAsync`; `ReservationPaymentService.CreateCheckoutAsync:22`, `ApplyCaptureAsync:100` | `submit:181`, `paymentOutcome:278`, `DemoPaymentScreen:216` | Different from legacy | Flutter immediately creates a pending local booking for online payment. Legacy first creates a hold/payment intent and materializes the reservation through verified capture handling. Model checkout intent separately from a persisted booking. |
| Payment status, retry, return — `Pay:767`, `RetryPayment:783`, `PaymentReturn:802`, `Views/Booking/Pay.cshtml` | `DemoPaymentScreen`, `retryPayment:305` | Demo-only / not yet integrated | Success/failure/pending/cancel/expiry/retry are customer-operated simulations. Legacy return is not proof of payment; provider identity, amount/currency, duplicate capture and review cases are handled server-side. The app has no such integration. Never expose simulation controls in live payment mode. |
| Confirmation — `Confirmation:817–870`, `BookingConfirmationViewModel` | `BookingDetailScreen:63` | Partially aligned | Reference, guest, dates, totals and timeline concepts exist. Actual booking/reference, property contact, structured guaranteed/requested snapshots and secure document token are absent or replaced with fixtures. Preserve confirmation snapshot fields rather than reconstructing them from current catalog data. |
| My Bookings / history | `BookingsScreen:9`; local fixed customer ID | Demo-only / not yet integrated | Legacy `GuestBookingsController.Index:122` is staff-authorized, not a customer-owned history API. No inspected complete customer account/history contract backs Flutter. Requires an approved ownership/authentication design before connection. |
| Cancellation — `GuestBookingsController.CancelBooking:390`; `ReservationService.CancelAsync:272` | `CancellationScreen:151`; `cancelBooking:258` | Different from legacy | Reason and Pending/Confirmed guards agree, but Flutter lacks legacy unresolved-refund and arrived-folio blocks, cancellation handoffs, amendment supersession and prepaid refund-review flagging. The legacy action is staff-only; do not reuse it as a customer endpoint. No automatic refund is promised by either the demo UI or this audit. |
| Cancellation text / historical terms — `BookingController:35`, `Review` quote snapshot, `Confirmation` | `BookingDetailScreen`, global `legacyCancellationExample` | Partially aligned | The text is copied and labelled an example, but rendered from a global constant rather than a booking's accepted policy snapshot. The 48-hour sentence alone is not an implemented refund/charge engine. |

## 3. Guest QR portal, dining and all guest-service groups

Legacy customer views inspected: `Views/Guest/Room.cshtml`, `Pay.cshtml`, `Views/GuestPortal/Index.cshtml`, `Access.cshtml`, `Invalid.cshtml`. QR generation/printing/rotation administration is not itself a customer screen, but validation of issued tokens is part of the customer boundary.

| Feature / legacy source | Flutter source / screen | Classification | Difference and correction |
|---|---|---|---|
| Guest room entry and booking request — `GuestController.Room:27`, `BookRoom:78` | `room_inquiry_screen.dart:10` `RoomInquiryScreen` | Partially aligned | Flutter correctly distinguishes a pending room request from confirmed checkout. However, it always chooses the first fixture hotel's second category, not the requested physical room. `DEMO-ROOM-IDLE` identifies a different room context but does not bind the form to that room. Pass a validated room/property context and preserve physical-room availability semantics. |
| Legacy quick food checkout — `GuestController.OrderFood:119`, `Pay:199`, `VerifyPayment:215`; `Views/Guest/Pay.cshtml` | Shared food/cart/payment demonstrations | Partially aligned | The dedicated older room-page food/payment journey is folded into the newer portal simulation. Real order access token, server price and gateway verification are not represented end-to-end. Do not assume the two legacy food paths have identical contracts. |
| QR access, invalid/expired/revoked states — `GuestPortalController.Access:135`, token validation helpers | `PortalScreen:10`; `DemoRepository.openPortal:318` | Demo-only / not yet integrated | Manual predefined codes simulate outcomes. No camera scan, protected token decoding, real expiration, property/room lookup or key-version validation exists. A fixture code test proves only that fixture branch. |
| Service-specific QR entry — `Application/GuestPortal/GuestServiceQrRegistry.cs`, Access service enablement | `PortalScreen` four context types and one enabled flag | Missing | Food/housekeeping/concierge/spa/transport/valet/luggage/wake-up/assistance/laundry QR targets and per-service feature gating are collapsed into a generic portal. Preserve target section and configured module availability. |
| Hotel website/info QR — `Access:144–154,207`; safe website URL check | `HotelInformationScreen`, Hotel fixture code | Partially aligned | Hotel information exists locally. Configured safe external website redirect and actual property information are absent. Do not assume a hotel-website QR always points to `/Palace`; legacy reads the property's configured website. |
| Resident versus idle/public access — `Access`, `FindActiveStayAsync`, scoped-token checks | `PortalAccess.resident/canOrder`; `PortalScreen` | Partially aligned | Basic resident/venue/table/hotel restrictions are simulated correctly. Active stay is a boolean fixture, not a stay tied to room/property/time; one global flag cannot express independent disabled modules. Retain server authorization on every operation. |
| Menu, availability and venue scope — `GuestPortalController.OrderFood:253–333`, venue/table branch `:544–580`; `RoomServiceWorkflowService` | `FoodMenuScreen:250`; `demo_catalog.dart` | Partially aligned | Search/category/vegetarian/sold-out concepts exist. Static fixture menus/filtering do not enforce actual venue ownership, table key version, archival/dine-in eligibility and room-service eligibility. Reflect legacy eligibility and actual menu records. |
| Cart and quantities — portal food input/ViewModel; workflow price reconstruction | `CartScreen:362`; `placeOrder:370` | Demo-only / not yet integrated | Local quantities, notes, GST and snapshot totals work on fixtures. Flutter's 1–20 cap is a local rule, not established here as a legacy limit. Server menu/pricing validation remains required. |
| Room food payment choices — `OrderFood:341–386`, `VerifyPayment:637–681` | `CartScreen`, `OrderDetailScreen:460` | Partially aligned | Bill to Room, UPI reference and gateway concepts exist. Legacy can fall back to room billing when gateway setup/order creation is unavailable; Flutter has no equivalent configuration response. A reference remains pending, which is correct; the separate explicit “simulate paid” control is only a demo. |
| Venue/table payment — venue/table order branch `:583–596` | `CartScreen:377,422–424` | Different from legacy | Legacy sets **Pay At Venue / Pending**. Flutter defaults non-residents to UPI QR and offers Cashfree demo; it has no equivalent Pay At Venue choice. Match context-specific options instead of sharing resident payment assumptions. |
| Food status and delivery — `RoomServiceWorkflowService.RoomServiceStatus:13–24`, item aggregation and folio posting | `updateOrder:419`, `OrderDetailScreen` | Different from legacy | Demo New→Preparing→Ready→Delivered omits Ordered/Accepted/OutForDelivery/BilledToRoom/Cancelled and item-level kitchen aggregation. Customer-controlled “hotel update” buttons simulate staff authority. Display real returned status; keep simulations separate. |
| Duplicate food requests — `OrderFood:306–323` | `placeOrder` request-ID cache | Different from legacy | Legacy resident flow suppresses a recent matching order within 45 seconds using item IDs/total quantity. Flutter deduplicates a local request ID. These are not equivalent idempotency or replay guarantees; preserve actual contract, do not claim stronger legacy guarantees. |
| Tray pickup — `RequestTrayPickup:687–717`, `RoomServiceWorkflowService.RequestTrayPickupAsync` | `requestTray:477`, `OrderDetailScreen` | Partially aligned | Delivered-room-order/single-request concept exists. Actual active-stay/room ownership, workflow transitions and persisted pickup status are replaced by local checks. |
| Laundry/dry cleaning/pressing — `RequestLaundry:397–447`, `Views/GuestPortal/Access.cshtml:268` | `LaundryScreen:574`; `requestService:492` | Different from legacy | Legacy creates a LaundryOrder linked to CheckIn/room, using submitted estimate or ₹150 × item count fallback and 18% tax. Flutter invents garment-specific prices/multipliers and stores a generic estimated request. Preserve “estimate” labels, agree catalog/pricing and map typed laundry statuses; do not treat the fixture tariff as legacy pricing. |
| Spa treatment appointment — `BookSpaTreatment:455–526`, `Domain/Wellness/SpaModels.cs:36–66` | `SpaScreen:670`; generic DemoRequest | Partially aligned | Treatment/time/notes exist. Legacy uses active property SpaServiceItem, resident CheckIn, therapist and optional treatment room; its status vocabulary includes Requested/Confirmed/CheckedIn/InService/Completed/Cancelled/NoShow. Flutter uses fictional treatments/prices and generic progress states. Legacy also shifts past times to now+2h whereas Flutter rejects them. Document/agree behavior before integration. |
| Spa enquiry and public wellness — `Views/GuestPortal/Access.cshtml:516`; Palace Wellness | Generic wellness request / `SpaScreen` | Partially aligned | Enquiry/request and a catalog-backed appointment are distinct legacy paths; Flutter does not preserve all presentation and result distinctions. Keep these separate from public wellness marketing. |
| Water, linen, towels, toiletries, turndown and cleaning — `Access.cshtml` housekeeping forms; `RequestService:732–802` | Service specs in `demo_catalog.dart`; `ServiceRequestScreen:761` | Partially aligned | Service forms exist, but categories/details are not mapped to the configured service catalog and per-property visibility rules. Generic local completion is not housekeeping dispatch/fulfillment. |
| Concierge, dining assistance, transfers/chauffeur — `Access.cshtml:490,562`; service catalog/request path | `ServiceRequestScreen` corresponding specs | Partially aligned | Forms capture useful details but do not preserve all configured categories, enablement and actual request outcomes. Generic strings are not confirmed transport/dining reservations. |
| Valet — `Access.cshtml:582`; `BuildPortalAsync` ActiveValetRecords lookup | Generic valet request | Partially aligned | Retrieval request exists, but active vehicle/ticket record selection and persisted valet state are missing. Do not replace an existing scoped vehicle record with an unverified text field. |
| Luggage, wake-up, maintenance/front desk — `Access.cshtml:634,665,685`; `RequestService` | Service-spec forms | Partially aligned | Corresponding forms exist; structured times/details are serialized into generic text and local states. Preserve legacy request categories, module flags and resident ownership; do not claim scheduled wake-up/operational execution. |
| Repeat guest-service requests — `RequestService:778–789` | `requestService:492` | Different from legacy | Legacy reuses a same-category active request for the same stay/room within five minutes. Flutter creates another local request. Add an explicitly tested equivalent simulation or clearly document this divergence. |
| Request/order history — `BuildPortalAsync`, `Access.cshtml:723` | `PortalScreen`, `RequestDetailScreen:900` | Demo-only / not yet integrated | Local history exists, but there are no durable typed order/request records, active-stay scoping or authoritative operational timelines. History resets with the repository on restart. |
| Lost items, occasion and complaint forms | Extra service specs | Different from legacy | These are explicitly local mobile extensions, not demonstrated dedicated legacy customer contracts. Generic assistance may accept descriptions, but dedicated endpoint/workflow parity is unverified. Keep their extension status documented. |

## 4. Identity, documents, notifications and exclusions

| Feature / legacy evidence | Flutter counterpart | Classification | Difference and correction |
|---|---|---|---|
| Guest contact versus customer account — `GuestProfile`, public Booking/Guest flows | `DemoAuthScreen`, `auth_screens.dart:7`; `DemoProfile`; sign-in/out methods | Demo-only / not yet integrated | Local sign-in/registration/recovery presentation does not establish an identity. Password is not authenticated or persisted; the profile retains the fixed `demo-customer` identity. Do not attach this to staff login or infer multiple-customer isolation from a fixed local ID. |
| Customer profile — legacy `ProfileController` role authorization | `ProfileScreen`, `extras_screens.dart:58` | Different from legacy | Legacy controller edits staff/company profile, not this customer account. Mobile name/email/phone/company/GSTIN editing is a local extension requiring an approved customer contract. |
| Restoration/logout | In-memory DemoRepository, four-tab `CustomerApp` | Demo-only / not yet integrated | No durable customer session or remote revocation. Logout removes local signed-in/access state but preserves the same local persona/data; process restart resets repository fixtures. Not equivalent to restoring real customer identity/history. |
| Confirmation and invoice documents — `AutomationController.ViewDocument:404–419`; `Confirmation:828–870` document token | `InvoiceScreen`, `extras_screens.dart:278` | Partially aligned | Preview/copy exists, but secure expiring token, generated document HTML/download and actual folio/payment records are missing. A booking quote plus local room-billed food is not an authoritative invoice or balance. Preserve the demo disclaimer and add real document handling only with an approved contract. |
| Notifications/messages — `NotificationsController` staff authorization; booking automation | `NotificationsScreen:212`, repository `notice` | Different from legacy | Mobile read/unread/link behavior uses local events. Legacy staff notifications are not a guest inbox; automation-generated guest communications are a different mechanism. Do not expose staff notification endpoints to customers. |
| Staff management, kitchen/room operations, QR printing/rotation, company profile administration | Customer-facing simulation controls only | Not applicable | These need not become customer screens. Customer UI must eventually consume permitted results, never perform staff transitions or administer QR/token configuration. |

## 5. Most important business-rule differences

1. **Capacity is not equivalent.** Static category counts omit physical-room state, maintenance and real holds. Occupancy checks also differ. Multi-room requests and invented rate plans extend the inspected single-category checkout contract.
2. **Review is not a reservation.** Legacy uses a ten-minute hold and accepted quote; Flutter only allocates local capacity when a DemoBooking is created. A long-open review is never automatically expired.
3. **A payment display is not capture.** Legacy validates provider data and records capture/review outcomes. Flutter changes local state using explicit simulation controls. Online pending bookings and manual expiry are different lifecycle models.
4. **Charges must come from configuration and snapshots.** Fixture hotel/rate/add-on/laundry/spa amounts are not legacy offers. Current tax defaults resemble source settings, but hardcoding, customer-selected interstate tax and aggregate tax splitting do not provide authoritative tax parity.
5. **Cancellation has additional guards.** The legacy blocks unresolved-refund/arrived-folio cases and marks prepaid captures for review. Flutter only checks status/reason. Global cancellation copy is not a per-booking accepted snapshot or automatic refund calculation.
6. **QR context must bind the resource.** Fixed codes do not supply protected property/room/stay/venue/table identity, expiry or key version. The room inquiry currently disregards the selected physical-room context.
7. **Guest service states are not interchangeable.** Laundry orders, spa bookings, food/item delivery and generic assistance have different records/statuses. Collapsing them to DemoRequest progress loses meaningful behavior.
8. **Duplicate prevention differs.** Local booking/request IDs do not reproduce persistent hold/capture idempotency or the legacy's time-window food/service duplicate checks. None is proven safe across processes by Flutter tests.
9. **No complete customer account contract was established.** Staff-authorized booking/profile/notification controllers cannot be reused merely because screens have matching names.

## 6. Test evidence and limits

Inspected `test/demo_repository_test.dart` and `test/customer_ui_test.dart`. They cover local fixture discovery, validation, arithmetic, local last-room/cancellation behavior, payment simulations, code-based portal restrictions, food/tray/request handling, forms and navigation. They use DemoRepository and its self-defined states, not actual legacy MVC requests or authoritative response fixtures.

`docs/FEATURE_CHECKLIST.md` records an earlier **22 repository/branding + 15 UI checks passed**. This audit did not rerun or independently reproduce that result. Those checks do not establish legacy equivalence, SQL locking, real hold expiry, secure QR validation, actual Cashfree verification, session ownership, document access or any omitted Palace journey.

Focused future parity checks should cover:

- Every public Palace destination, its CTA, gallery filters/lightbox and illustrative room exploration (if approved for mobile).
- Legacy adult/combined-occupancy examples, date boundaries, unsupported room quantities/plans and enhancement quantities/500-character notes.
- Per-guest copy versus adults+children arithmetic; configurable tax fixtures, odd-paise component rounding and accepted cancellation snapshots.
- Hold expiry/review changes, unavailable inventory, duplicate submission and online intent-before-booking lifecycle using approved contracts/test doubles.
- Context-specific Pay At Venue versus room billing; server-pending UPI/gateway states; no client assertion of payment in real mode.
- Idle-room inquiry resource binding, disabled individual services, stale/rotated QR context and cross-property denial.
- Typed laundry/spa/food statuses and duplicate service-request behavior; secure document expiry/download.
- Customer identity separation, ownership, restoration and logout once an approved customer backend contract exists.

Actual database/provider concurrency and live payment verification remain separate acceptance work; they were neither performed nor authorized here.

## 7. Recommended corrections, in priority order

### P0 — Before any real API/payment integration

1. Approve a legacy-to-mobile contract map for public booking, protected guest access and customer identity/history. Do not connect customer screens to staff endpoints.
2. Preserve clear demo boundaries. Simulation paid/confirmed/staff-progress actions must never mutate live state. Use backend availability, quote/hold and verified payment outcomes for real workflows.
3. Resolve contract differences explicitly: single versus multiple rooms, rate plans, occupancy, maximum stay, tax treatment and customer cancellation entitlement. Do not silently invent rules or change legacy behavior.
4. Bind every operation to the actual validated property/room/stay/venue/table; correct the hardcoded room-inquiry context before claiming room-request parity.

### P1 — Complete the agreed UI/rule parity

5. Amend the inventory to include all eleven Palace pages. Add missing experiences, events, about, contact, public dining/wellness and gallery/room-exploration concepts in an approved mobile form; preserve sample/illustrative labels and the contact form's non-persistent status.
6. Align enhancement limits/notes and occupancy validation; correct per-adult wording where calculation includes children. Document unsupported fields/fixture rate plans rather than implying backend support.
7. Represent review holds, immutable quote/policy snapshots, intent/payment/booking separation and cancellation guards. Keep customer-visible failures/retry/expiry distinct from simulation controls.
8. Correct venue/table payment presentation to the legacy Pay At Venue path; model actual food delivery/folio and typed laundry/spa states, individual service flags and duplicate-request behavior.

### P2 — Complete guest presentation and acceptance

9. Add missing scoped valet records, service-specific QR entry, configured hotel website/info and secure document presentation through approved interfaces.
10. Clarify local-only customer profile/history/notifications/authentication extensions; design their real ownership and restoration separately from staff Identity.
11. Add focused parity fixtures/tests listed above, then perform separately approved runtime/device and backend acceptance. Do not use prior demo test success as evidence that omitted workflows work.

## Decision

The Flutter application is suitable as a **broad offline customer demonstration**, with transparent simulations. It should **not** be accepted as a complete reproduction of all legacy customer pages, business rules or operational workflows. The omissions and differences above require review and approval before corrections or integration.

Only this audit report was created. No application/configuration files were changed; no databases, staff dashboard, SharannOS V1, Git state or device were accessed or modified by this audit.
