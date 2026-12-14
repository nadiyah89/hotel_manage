# SharannOS Full-Service Hotel Capability Matrix
## 5-Star Operational Breadth & Modular Property Configuration Benchmark

> **Document Class**: Authoritative Functional Specification & Capability Matrix  
> **Scope**: Comprehensive Hotel Operations Platform (Core Backend, Web Admin, Owner Mobile, Manager Mobile, Public Website, Guest Portal)  
> **Operational Standard**: Full-service luxury hotel operations benchmark (comparable in operational breadth to a full-service hotel property), completely brand-agnostic, property-configurable, and modular.

---

## 1. Executive Architecture & Property Modular Configuration Principle

Every capability within SharannOS must be **property-configurable**. A boutique property without a banquet hall, spa, or valet must be able to disable those modules cleanly via property configuration flags without dead UI routes, empty database constraints, or broken operational workflows.

```
┌─────────────────────────────────────────────────────────────────────────────────┐
│                           Property Feature Configuration                        │
│  [x] PMS Core       [x] Housekeeping     [x] F&B / Room Service  [x] Concierge  │
│  [ ] Spa/Wellness   [x] Luggage/Valet    [ ] Banquets/MICE       [x] Laundry    │
└────────────────────────────────────────┬────────────────────────────────────────┘
                                         │
                                         ▼
┌─────────────────────────────────────────────────────────────────────────────────┐
│                        Authoritative Unified Domain Layer                       │
│      (RoomAvailabilityService, FolioPostingService, BillingService, etc.)        │
└────────────────────────────────────────┬────────────────────────────────────────┘
                                         │
        ┌────────────────────────────────┼────────────────────────────────┐
        ▼                                ▼                                ▼
┌────────────────┐              ┌────────────────┐              ┌────────────────┐
│ Web Admin &    │              │ Owner & Manager│              │ Public Website │
│ Operations PMS │              │ Mobile Apps    │              │ & Guest Portal │
└────────────────┘              └────────────────┘              └────────────────┘
```

---

## 2. Comprehensive Capability Matrix

| # | Capability | Current Status | Domain Model Required | Service Required | API Required | Mobile Requirement | Website / Guest Requirement | Owner Visibility | Manager Control | Financial / Folio Impact | Audit Requirement | Property Configurable | Dependencies | Recommended Phase |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **1** | **PMS / Reservations** | Exists | `GuestBooking`, `Room` | `ReservationService`, `RoomAvailabilityService` | `POST /api/v1/reservations`, `GET /api/v1/reservations/{id}` | View upcoming arrivals, search bookings | Book direct, view reservation status | Total bookings, reservation revenue | Override dates, cancel, modify, assign | Folio pre-creation, deposits | High (rate changes, dates, actor) | Mandatory (Core) | Room inventory | Phase 1 (Live) / Enhanced Phase 3 |
| **2** | **Front Desk & Walk-ins** | Exists | `CheckIn`, `RoomOperation`, `StayDeparture` | `CheckInService`, `CheckOutService` | `POST /api/v1/frontdesk/checkin`, `POST /api/v1/frontdesk/walkin` | Check-in queue, quick ID scan | Self-check-in verification | Arrivals today, walk-in count | Instant walk-in creation & room assignment | Posts room night rates & tax to folio | Critical (ID proof, room allocation) | Mandatory (Core) | Availability, Housekeeping | Phase 1 (Live) / Phase 2.5 |
| **3** | **Early Check-In & Late / Express Checkout** | Partially Exists | `StayDeparture`, `CheckIn` | `CheckOutService`, `EarlyArrivalPolicyService` | `POST /api/v1/frontdesk/early-checkin`, `POST /api/v1/frontdesk/late-checkout` | One-tap express checkout trigger | Request late checkout from in-room portal | Early/late departure fee revenue | Approve/reject late checkout based on arrivals | Optional early/late fees posted to folio | High (fee waiver or addition) | Configurable (`AllowLateCheckoutFees`) | Housekeeping, Folio | Phase 3 |
| **4** | **Room Assignment & Reassignment** | Partially Exists | `Room`, `RoomOperation`, `CheckIn` | `RoomAssignmentService`, `RoomAvailabilityService` | `PUT /api/v1/rooms/{id}/assign`, `PUT /api/v1/stays/{id}/reassign-room` | Live room status board, floor plan select | View room upgrade options | Room utilization, upgrade revenue | Reassign guest room, update key, log reason | Rate differential adjustment posted to folio | Critical (reason for room change) | Mandatory (Core) | Availability, Cleaning | Phase 3 |
| **5** | **Guest CRM & Profiles** | Partially Exists | `GuestProfile`, `GuestLoyalty` | `GuestCrmService` | `GET /api/v1/crm/guests/{id}`, `POST /api/v1/crm/guests` | Guest profile card on arrival | Guest profile update, GDPR preferences | Repeat guest ratio, lifetime value (LTV) | Edit profile, merge duplicate profiles | None direct (tracks historical spend) | High (profile changes, merges) | Mandatory (Core) | None | Phase 3 |
| **6** | **Guest History & Stays** | Partially Exists | `GuestProfile`, `CheckIn`, `GuestBooking` | `GuestHistoryService` | `GET /api/v1/crm/guests/{id}/history` | Historical stays drawer | View past stays & invoices | Historical LTV & ADR per guest segment | View past incident logs, preferences | View past settled folios | Medium (view-only audit) | Mandatory (Core) | CheckIn, Billing | Phase 3 |
| **7** | **VIP / Repeat Recognition** | Missing | `GuestProfile.VipTier` | `VipRecognitionService` | `GET /api/v1/crm/vip-arrivals` | VIP Arrival banner, special amenities alert | VIP welcome greeting on guest portal | VIP arrivals today, VIP in-house count | Assign VIP greeting staff, amenities check | VIP complimentary amenities tracking | High (tier changes, VIP notes) | Configurable (`EnableVipTiers`) | CRM | Phase 3 |
| **8** | **Guest Preferences & Notes** | Missing | `GuestPreference`, `StaffNote` | `GuestPreferenceService` | `GET /api/v1/crm/guests/{id}/preferences` | View guest room preferences on check-in | Guest selects pillow/floor preferences | Preference fulfillment stats | Private staff notes vs guest visible prefs | None direct | High (confidential staff notes) | Configurable (`EnableGuestPreferences`) | CRM | Phase 3 |
| **9** | **Concierge Services** | Missing | `ConciergeRequest` | `ConciergeService` | `POST /api/v1/concierge/requests`, `GET /api/v1/concierge/queue` | Concierge queue, booking confirmations | Browse local experiences, request bookings | Open concierge tickets, partner revenue | Assign concierge staff, mark fulfilled | Optional third-party booking fee to folio | Medium | Configurable (`EnableConcierge`) | Guest CRM | Phase 3 |
| **10** | **Unified Guest Requests** | Missing | `GuestServiceRequest` | `GuestRequestService` | `POST /api/v1/guest-requests`, `GET /api/v1/guest-requests/live` | Departmental task dispatch & acknowledge | Request towels, water, amenities directly | Total requests, SLA compliance rate | Dispatch, reassign, acknowledge, close | Optional charged items post to folio | High (timestamps & staff actors) | Mandatory (Core) | Housekeeping, FrontDesk | Phase 3 |
| **11** | **SLA Engine & Escalations** | Missing | `GuestRequestSlaRule` | `SlaEscalationEngine` | `GET /api/v1/sla/breaches` | Overdue push notifications to duty managers | Live progress bar with countdown | Breached SLA metrics by department | Override escalation, manual resolve | None direct | High (escalation trigger logs) | Configurable (`EnableSlaTracking`) | Guest Requests | Phase 3 |
| **12** | **Complaints & Service Recovery** | Missing | `GuestComplaint`, `ServiceRecovery` | `ComplaintService`, `BillingService` | `POST /api/v1/complaints`, `POST /api/v1/complaints/{id}/compensation` | Active complaint alert for GM / MOD | Report issue from room portal | Open complaints, recovery compensation total | Investigate, assign, approve compensation | Authoritative discount/credit posted to folio | Critical (compensation approvals) | Mandatory (Core) | Billing, Folio | Phase 3 |
| **13** | **Bell Desk / Luggage** | Missing | `LuggageRecord`, `LuggageTag` | `LuggageService` | `POST /api/v1/bell-desk/checkin`, `PUT /api/v1/bell-desk/{id}/deliver` | Luggage check-in, bag count, delivery dispatch | Track luggage delivery to room | Total bags in storage, pending deliveries | Mark room delivered, print bag tags | None direct | Medium | Configurable (`EnableBellDesk`) | CheckIn | Phase 3 |
| **14** | **Laundry & Dry Cleaning** | Missing | `LaundryOrder`, `LaundryItem` | `LaundryService`, `FolioPostingService` | `POST /api/v1/laundry/orders`, `PUT /api/v1/laundry/{id}/status` | Laundry collection queue, item checklist | Request laundry pickup from room | Laundry revenue today / this month | Update status (Collected, Ready, Delivered) | Posts itemized laundry charges to folio | High (charge postings) | Configurable (`EnableLaundryService`) | FolioPosting | Phase 3 |
| **15** | **Wake-Up Calls** | Missing | `WakeUpCall` | `WakeUpCallService` | `POST /api/v1/frontdesk/wakeup-calls` | Scheduled wake-up list sorted by time | Schedule wake-up from in-room tablet | Wake-up fulfillment percentage | Mark called, snoozed, or missed | None direct | High (call logs) | Configurable (`EnableWakeUpCalls`) | FrontDesk | Phase 3 |
| **16** | **Transport / Airport Transfer** | Missing | `TransportBooking` | `TransportService` | `POST /api/v1/transport/bookings` | Driver schedule, vehicle assignment | Book airport transfer or chauffeur | Transport revenue, fleet utilization | Dispatch vehicle, assign driver, verify pickup | Posts vehicle hire charges to folio | High | Configurable (`EnableTransportService`) | FolioPosting | Phase 3 |
| **17** | **Parking & Valet** | Missing | `ValetParkingRecord` | `ValetService` | `POST /api/v1/valet/park`, `POST /api/v1/valet/retrieve` | Vehicle intake, parking bay assignment | Request vehicle retrieval to entrance | Occupied parking bays, valet count | Retrieve vehicle, print ticket | Optional parking charge to folio | Medium | Configurable (`EnableValetParking`) | None | Phase 4 |
| **18** | **Room Service / Dining** | Partially Exists | `FoodOrder`, `FoodOrderItem` | `FoodOrderService`, `FolioPostingService` | `POST /api/v1/dining/orders`, `PUT /api/v1/dining/orders/{id}/status` | Kitchen display system, delivery dispatch | In-room dining menu, order with special notes | F&B revenue today, average ticket value | Order status transitions, dispatch runner | Posts room-service charges + GST to folio | Critical (idempotent charges) | Configurable (`EnableRoomService`) | FolioPosting, Tax | Phase 2 (Live) / Phase 3 |
| **19** | **Restaurant / F&B & POS** | Partially Exists | `FoodItem`, `FoodOrder` | `FoodMenuService`, `FoodOrderService` | `GET /api/v1/food/menu`, `POST /api/v1/food/orders` | Waiter table order entry | Browse public restaurant menus | Total restaurant dining sales | Menu price updates, availability toggles | Settle by cash, card, UPI or bill to room | Critical (tax and settlement) | Configurable (`EnableRestaurantPos`) | Tax, Billing | Phase 2 (Live) / Phase 3 |
| **20** | **Kitchen Operations (KDS)** | Partially Exists | `FoodOrder` | `KitchenOrderService` | `GET /api/v1/kitchen/queue`, `PUT /api/v1/kitchen/orders/{id}/bump` | Kitchen bump bar, ticket timers | None (internal staff) | Kitchen prep time average | Bump orders, mark ingredients 86'd | Ingredient cost tracking (inventory) | Medium | Configurable (`EnableKitchenDisplay`) | F&B | Phase 3 |
| **21** | **Online / QR / In-Room Dining** | Exists | `FoodOrder`, `FoodItem` | `GuestDiningService` | `GET /api/guest/menu`, `POST /api/guest/order` | None (guest facing) | QR code mobile ordering without app install | Online guest dining conversion rate | Review digital orders coming in | Payment via Cashfree or Bill to Room | High | Configurable (`EnableQrOrdering`) | F&B, Cashfree | Phase 1 (Live) / Phase 3 |
| **22** | **Minibar Operations** | Missing | `MinibarItem`, `MinibarConsumption` | `MinibarService`, `FolioPostingService` | `POST /api/v1/minibar/post-charges` | Attendant audit checklist per room | View minibar menu & prices | Minibar revenue, restock costs | Post consumed items to folio, restock queue | Posts minibar items + tax to folio | Critical (room charge verification) | Configurable (`EnableMinibar`) | FolioPosting, Tax | Phase 3 |
| **23** | **Housekeeping Operations** | Exists | `RoomOperation`, `HousekeepingTask` | `HousekeepingService` | `GET /api/v1/housekeeping/tasks`, `PUT /api/v1/housekeeping/tasks/{id}` | Attendant mobile cleaning checklist | Request room cleaning / DND status | Dirty vs Clean room counts, turnaround time | Assign tasks, prioritize VIP rooms | None direct | High (attendant, timestamps) | Mandatory (Core) | Rooms | Phase 2 (Live) / Phase 3 |
| **24** | **Room Inspection** | Exists | `HousekeepingTask`, `RoomOperation` | `HousekeepingService` | `POST /api/v1/housekeeping/tasks/{id}/inspect` | Supervisor mobile inspection score sheet | None (internal staff) | First-pass inspection pass rate | Mark room Inspected, return to Clean/Available | None direct | High (supervisor signature) | Mandatory (Core) | Housekeeping | Phase 2 (Live) |
| **25** | **Engineering & Maintenance** | Partially Exists | `RoomOperation`, `MaintenanceWorkOrder` | `MaintenanceService` | `POST /api/v1/maintenance/work-orders` | Technician work order queue & photo upload | Report room issue (AC, plumbing, TV) | Open work orders, mean time to repair (MTTR) | Create work order, lock room into Maintenance | Maintenance cost tracking | High | Configurable (`EnableMaintenanceModule`) | Rooms | Phase 2 (Live) / Phase 3 |
| **26** | **Out-of-Order / Out-of-Service** | Exists | `RoomOperation`, `CleaningStatus` | `RoomAvailabilityService` | `PUT /api/v1/rooms/{id}/out-of-order` | Visual out-of-order tag on room grid | None (invisible from public booking) | Total out-of-order rooms impacting RevPAR | Lock room with mandatory reason | Prevents booking and revenue leakage | Critical (room lock authorization) | Mandatory (Core) | Availability | Phase 1 (Live) / Phase 2 |
| **27** | **Spa & Wellness** | Missing | `SpaTreatment`, `SpaBooking` | `SpaService`, `FolioPostingService` | `POST /api/v1/spa/bookings`, `POST /api/v1/spa/post-charge` | Therapist appointment schedule | Book massage/facial, select therapist | Spa revenue, therapist utilization | Assign rooms, manage appointment slots | Posts treatment charges + tax to folio | High | Configurable (`EnableSpaModule`) | FolioPosting | Phase 4 |
| **28** | **Salon & Grooming** | Missing | `SalonServiceItem`, `SalonBooking` | `SalonService`, `FolioPostingService` | `POST /api/v1/salon/bookings` | Stylist booking board | Book hair/beauty appointments | Salon revenue today | Manage stylist schedules | Posts salon charges + tax to folio | High | Configurable (`EnableSalonModule`) | FolioPosting | Phase 4 |
| **29** | **Fitness & Pool Operations** | Missing | `RecreationFacility`, `PoolPass` | `RecreationService` | `GET /api/v1/recreation/status` | Pool attendant capacity monitor | View gym/pool hours and current capacity | Amenity usage analytics | Set maintenance closures, towel distribution | Complimentary or day pass fee to folio | Low | Configurable (`EnableFitnessPool`) | None | Phase 4 |
| **30** | **Meetings & Conferences (MICE)** | Missing | `ConferenceRoom`, `MeetingBooking` | `MiceService` | `POST /api/v1/mice/bookings` | Banquet captain event schedule | Request RFP / meeting room quote | MICE pipeline value, meeting room revenue | Assign halls, configure AV setup | Posts hall hire & package to group folio | Critical (contract & deposit) | Configurable (`EnableMiceModule`) | FolioPosting | Phase 4 |
| **31** | **Hybrid Meeting Tech Setup** | Missing | `MeetingAvRequirement` | `MiceAvService` | `POST /api/v1/mice/{id}/av-requirements` | AV technician checklist | Request video conferencing / hybrid setup | AV rental revenue | Verify bandwidth, cameras, microphones | Posts AV equipment rental to folio | Medium | Configurable (`EnableHybridMeetings`) | MICE | Phase 4 |
| **32** | **Banquets & Weddings** | Partially Exists | `Banquet`, `BanquetEventOrder` | `BanquetService` | `POST /api/v1/banquets/beo` | Captain BEO sheet & food run schedule | Explore banquet halls & wedding packages | Total banquet revenue, upcoming weddings | Generate BEO, manage menu tastings | Multi-stage deposits & event master folio | Critical (large financial contracts) | Configurable (`EnableBanquets`) | FolioPosting, Tax | Phase 4 |
| **33** | **Corporate Accounts & Rates** | Missing | `CorporateAccount`, `ContractedRate` | `CorporateAccountService` | `POST /api/v1/corporate/accounts` | Corporate client search on check-in | Corporate booking portal with code | Corporate account revenue, volume tier | Manage corporate credit limits, bill to company | Direct billing / City Ledger invoicing | Critical (credit limits, AR ledger) | Configurable (`EnableCorporateAccounts`) | Invoicing | Phase 4 |
| **34** | **Business Lounge / Club Access** | Missing | `LoungeAccessRecord` | `ExecutiveLoungeService` | `POST /api/v1/lounge/access` | Lounge attendant scan & verification | View club lounge inclusions | Lounge visit frequency | Grant club lounge access override | Included in room or surcharge to folio | Medium | Configurable (`EnableExecutiveLounge`) | CheckIn | Phase 4 |
| **35** | **Accessibility Requests** | Missing | `AccessibilityRequirement` | `GuestAccessibilityService` | `POST /api/v1/guests/{id}/accessibility` | Accessible room badge & ramp alerts | Request wheelchair, braille, hearing kit | Accessible accommodation fulfillment rate | Ensure accessible room allocation | Complimentary (compliance tracking) | High | Mandatory (Core Compliance) | Room Inventory | Phase 3 |
| **36** | **Family, Cot & Childcare** | Missing | `FamilyServiceRequest` | `FamilyService` | `POST /api/v1/family/requests` | Housekeeping cot delivery alert | Request baby cot, extra bed, child amenities | Family request volume | Assign cot inventory, schedule babysitting | Optional extra bed fee posted to folio | High | Configurable (`EnableFamilyServices`) | Guest Requests | Phase 3 |
| **37** | **Lost & Found Operations** | Missing | `LostAndFoundItem` | `LostAndFoundService` | `POST /api/v1/lost-found`, `PUT /api/v1/lost-found/{id}/claim` | Mobile item photo capture & locker tag | Inquire about lost property | Unclaimed item count, resolution rate | Match item to guest stay, record return proof | Shipping charge posted to card/folio | High (chain of custody) | Mandatory (Core) | Housekeeping | Phase 3 |
| **38** | **Payments & Cashless** | Exists | `StayPayment`, `PaymentTypes` | `BillingService`, `CashfreeService` | `POST /api/v1/billing/payments`, `POST /api/v1/billing/gateway-callback` | Mobile payment terminal capture | Pay bill online via UPI / Credit Card | Cash vs digital collection ratio | Record cash/card/UPI, process gateway | Idempotent ledger credit to stay folio | Critical (no duplicate entries) | Mandatory (Core) | Folio | Phase 2 (Live) / Phase 2.5 |
| **39** | **Folios & Commercial Ledger** | Exists | `Folio`, `FolioItem`, `FolioStatus` | `FolioPostingService`, `BillingService` | `GET /api/v1/billing/folios/{stayId}` | Live room folio balance lookup | View itemized digital bill in real time | Total outstanding guest balances | Void item, add discount, adjust balance | Single source of financial truth | Critical (immutable ledger items) | Mandatory (Core) | Database Upgrader | Phase 2 (Live) / Phase 2.5 |
| **40** | **Refunds & Charge Adjustments** | Exists | `StayPayment`, `FolioItem` | `BillingService` | `POST /api/v1/billing/refunds`, `POST /api/v1/billing/adjustments` | View refund history | None (staff only) | Total refunds issued this month | Issue refund or post discount with reason | Negative payment / adjustment row | Critical (mandatory reason & actor) | Mandatory (Core) | Folio, Payments | Phase 2 (Live) / Phase 2.5 |
| **41** | **Invoicing & Numbering** | Exists | `Invoice`, `InvoiceItem` | `InvoiceService` | `POST /api/v1/billing/invoices/generate` | View & email PDF invoice | Download formal GST tax invoice | Invoiced revenue vs unbilled revenue | Generate, reprint, or void tax invoice | Immutable legal invoice record | Critical (sequential numbering) | Mandatory (Core) | Folio, Tax | Phase 2 (Live) / Phase 2.5 |
| **42** | **Tax Engine & Jurisdictions** | Exists | `TaxOptions`, `TaxCalculationResult` | `TaxService` | `GET /api/v1/tax/rates` | View applied CGST/SGST split | View itemized tax on room/dining bill | Total tax liability report | Configure rates per tax jurisdiction | Applies mathematically to all line items | Critical (no hardcoded tax rates) | Mandatory (Core) | AppSettings | Phase 2.5 (Live) |
| **43** | **Audit Trail & Sanitization** | Exists | `HotelAuditLog`, `AuditChannel` | `HotelAuditService` | `GET /api/v1/audit/logs` | None (staff security view) | None (confidential) | Security exceptions & high-value overrides | Search audit trail by entity, actor, date | None direct | Critical (recursive credential scrub) | Mandatory (Core) | Database Upgrader | Phase 2.5 (Live) |
| **44** | **Departmental Tasks** | Partially Exists | `HousekeepingTask`, `DepartmentTask` | `DepartmentTaskService` | `POST /api/v1/tasks/assign`, `PUT /api/v1/tasks/{id}/status` | Role-filtered task list with notifications | None (internal staff) | Staff task completion rates | Assign task, rebalance team workload | None direct | High | Mandatory (Core) | Housekeeping | Phase 3 |
| **45** | **Real-Time Notifications** | Partially Exists | `SignalREventContract` | `HotelEventBus`, `SignalRHub` | WebSocket `/hubs/hotel` | Instant vibration/audio alert on task | In-room tablet instant order status update | Real-time active connection monitor | Broadcast emergency or operational notices | None direct | Medium | Mandatory (Core) | SignalR | Phase 2.5 (Docs) / Phase 3 |
| **46** | **Owner Intelligence & KPIs** | Exists | `OwnerDashboardViewModel` | `OwnerDashboardService` | `GET /api/v1/owner/dashboard` | Executive mobile card view with drilldowns | None (executive only) | Real-time ADR, RevPAR, Revenue, Occupancy | View high-level portfolio performance | Aggregates all financial data | High | Mandatory (Core) | All Modules | Phase 2.5 (VM) / Phase 3 |
| **47** | **Manager Command Center** | Exists | `ManagerCommandCenterViewModel` | `ManagerCommandCenterService` | `GET /api/v1/manager/command-center` | Shift supervisor live queues & bottlenecks | None (management only) | Operational bottleneck alerts | Full operational control across departments | View total open folio exposure | High | Mandatory (Core) | All Modules | Phase 2.5 (VM) / Phase 3 |
| **48** | **Operational Reporting & Exports** | Partially Exists | `DailyRevenueReport`, `OccupancyReport` | `OperationalReportService` | `GET /api/v1/reports/night-audit` | Export daily manager log to PDF | None (management only) | Flash report, monthly P&L summary | Run night audit, export Excel/PDF reports | Reconciles ledger against payments | Critical (audited end-of-day reports) | Mandatory (Core) | Finance, PMS | Phase 3 |
| **49** | **Guest Digital Services** | Partially Exists | `GuestPortalSession` | `GuestPortalService` | `GET /api/guest/stay-status` | None (guest facing) | View room number, Wi-Fi, folio, request services | Guest portal engagement rate | Push welcome messages, broadcast alerts | Self-service service ordering & checkout | High | Configurable (`EnableGuestPortal`) | Reservations | Phase 3 |
| **50** | **Property Modular Config** | Missing | `PropertyFeatureSettings` | `PropertyConfigurationService` | `GET /api/v1/property/features`, `PUT /api/v1/property/features` | Dynamically shows/hides department tabs | Shows/hides hotel amenities on public site | Track enabled modules & license tier | Enable/disable Spa, Valet, MICE, Banquets | Determines available billing charge types | Critical (system configuration) | Mandatory (Core) | AppSettings, Database | Phase 3 |

---

## 3. Implementation Phasing Strategy

To prevent uncontrolled code sprawl while systematically achieving full-service hotel breadth, capabilities are grouped into clear, validated phases:

```
┌─────────────────────────────────────────────────────────────────────────────────┐
│ PHASE 1 & 2 (COMPLETED & VERIFIED)                                              │
│ Core PMS, Availability, Basic Housekeeping, Folio Ledger, Cashfree Payments,     │
│ Invoicing, AwayFromZero Rounding, Tax Service, Idempotency, 54 Automated Tests. │
└──────────────────────────────────────┬──────────────────────────────────────────┘
                                       │
                                       ▼
┌─────────────────────────────────────────────────────────────────────────────────┐
│ PHASE 3 — LUXURY HOTEL OPERATIONS FOUNDATION (CURRENT PHASE)                    │
│ 1. Property Modular Configuration Engine (Flags for Spa, Valet, MICE, etc.)    │
│ 2. Full Reservation Lifecycle (Pending, Confirmed, CheckedIn, CheckedOut, etc.) │
│ 3. Guest CRM, VIP Recognition, Guest Preferences & Accessibility                │
│ 4. Unified Guest Requests & Configurable SLA Escalation Engine                  │
│ 5. Concierge & Bell Desk / Luggage Subsystems                                   │
│ 6. Operational Laundry & Minibar Folio Posting                                  │
│ 7. Room Service KDS & Delivery Workflow                                         │
│ 8. Transport, Wake-Up Calls, Lost & Found, Special Occasions                    │
│ 9. Complaints & Service Recovery (Authorized Folio Adjustments)                 │
│ 10. Guest Stay Timeline, Owner & Manager Read Models, Real-Time Events          │
└──────────────────────────────────────┬──────────────────────────────────────────┘
                                       │
                                       ▼
┌─────────────────────────────────────────────────────────────────────────────────┐
│ PHASE 4 — EXTENDED COMMERCIAL AMENITIES & MICE (FUTURE PHASE)                   │
│ Banquets & Weddings (BEOs), Meetings & Hybrid AV, Corporate City Ledger,        │
│ Spa & Wellness, Salon, Valet Parking, Club Lounge, Night Audit Reconciliations. │
└──────────────────────────────────────┬──────────────────────────────────────────┘
                                       │
                                       ▼
┌─────────────────────────────────────────────────────────────────────────────────┐
│ PHASE 5 — LUXURY CINEMATIC UI & IMMERSIVE HOTEL WORLD                           │
│ Architectural entrance, 3D door opening, living Command Center, floor corridors,│
│ 3D digital-twin room exploration, smooth GSAP/Three.js non-blocking UI.         │
└─────────────────────────────────────────────────────────────────────────────────┘
```

---

## 4. Property Modular Configuration Schema (`PropertyFeatureSettings`)

```csharp
public class PropertyFeatureSettings
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = "Sharann Luxury Palace & Resorts";

    // Core Modules (Always True for Full-Service Hotels)
    public bool EnablePmsCore { get; set; } = true;
    public bool EnableHousekeeping { get; set; } = true;
    public bool EnableFolioLedger { get; set; } = true;
    public bool EnableGuestCrm { get; set; } = true;
    public bool EnableGuestRequests { get; set; } = true;

    // Operational Ancillaries (Configurable per Property)
    public bool EnableConcierge { get; set; } = true;
    public bool EnableBellDesk { get; set; } = true;
    public bool EnableLaundryService { get; set; } = true;
    public bool EnableMinibar { get; set; } = true;
    public bool EnableRoomService { get; set; } = true;
    public bool EnableRestaurantPos { get; set; } = true;
    public bool EnableTransportService { get; set; } = true;
    public bool EnableWakeUpCalls { get; set; } = true;
    public bool EnableLostAndFound { get; set; } = true;
    public bool EnableComplaintsAndRecovery { get; set; } = true;
    public bool EnableSpecialOccasions { get; set; } = true;

    // Extended Amenities (Disabled if Property Lacks the Physical Facility)
    public bool EnableValetParking { get; set; } = false;
    public bool EnableSpaModule { get; set; } = false;
    public bool EnableSalonModule { get; set; } = false;
    public bool EnableFitnessPool { get; set; } = false;
    public bool EnableBanquets { get; set; } = false;
    public bool EnableMiceModule { get; set; } = false;
    public bool EnableCorporateAccounts { get; set; } = false;
    public bool EnableExecutiveLounge { get; set; } = false;
}
```

This ensures that the SharannOS code base is strictly unified, modular, and capable of gracefully powering boutique properties, heritage retreats, and 500-room luxury hotel palaces alike.
