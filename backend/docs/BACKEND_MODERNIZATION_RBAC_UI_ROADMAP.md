# Legacy Backend Modernization, RBAC & Role-Specific UI Roadmap

**Date:** 12 December 2026. **Status:** final proposal for owner review, not implementation approval.  
**L:** `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS\backend` (implementation target).  
**V:** `D:\Hotel_management\SharannOS.V1` (read-only reference).  
Paths prefixed L/ or V/ below are relative to these roots.

This extends L/docs/RBAC_UI_IMPLEMENTATION_PLAN.md beyond RBAC into continuous backend modernization and complete role-specific experiences. It does not replace the dashboard with V1's Flutter staff UI or replace twenty legacy roles with six.

## 1. Mandatory architecture and preservation boundary

- One shared ASP.NET Core application and **one new SQL Server database** serve the preserved MVC/Razor dashboard and separate Flutter customer frontend.
- Common backend services own inventory, quotes/prices/taxes, bookings, transitions, services, payments/refunds, documents and relevant notifications. No separate production frontend booking/payment database or duplicated frontend business rules.
- Preserve legitimate roles, routes, view/DTO contracts, branded shell and working workflow concepts. Role-specific experiences are navigation/data/action compositions **inside the same application**, not new applications.
- Keep staff/customer authentication boundaries distinct. Customer ownership and staff organization/property grants are checked server-side; menus are not authorization.
- Initial synchronization uses authoritative API refresh after mutations; future SignalR subscriptions require resource/recipient authorization and reconnect refresh. No production mock fallback on API/SQL failure.
- No files are changed except this explicitly requested report. No original/, database, migrations, configuration, user records, applications, tests/builds or Git operations are touched.

## 2. Actual legacy findings: what to keep and what to improve

**Verified source**
- L/Application/Identity/AdminSeeder.cs:31–60 defines 20 names. Actual stored assignments/custom claims were not queried.
- L/Application/Identity/HotelRoleClaimsTransformation.cs:14–18 expands Owner/ClientAdmin/TenantAdmin/SuperAdmin to Admin; PropertyManager to Manager; Accounts/Finance reciprocally. Literal controller gates are therefore not the full entitlement model.
- L/Program.cs:88–112 wires Identity, StaffMobileBearer and role transformation; :204–244 registers 10 Dining policies; :349–363 maps authenticated MVC/API/hub paths. L/Domain/Security/HotelPermissions.cs:13–32 contains 12 further permission constants with no demonstrated runtime consumption.
- Organization/property access exists in TenantContext and configuration helpers; department checks exist in HotelRoleAccess and TransportController's action filter. These are useful foundations, not a reason to rewrite all modules.
- Forty controller surfaces, broad operational services and mature Razor views cover reservations/stays, folios/invoices, dining/KDS/IRD, housekeeping, laundry/spa, transport/valet, assistance, events/corporate and business-date operations.
- Direct persistence coupling exists in 66 application files, 35 controllers and the shared shell views. L/Views/Shared/_AdminLayout.cshtml:4,9–18,143 and _AdminSidebar.cshtml:4,7–9 query ApplicationDbContext and settings directly.
- L/Views/Shared/_AdminSidebar.cshtml:17–36,108–480 duplicates role/feature rules; room Edit is displayed to Manager at L/Views/ManageRoom/Index.cshtml:400–404 but denied by Admin-only controller gates at L/Controllers/ManageRoomController.cs:199–212.
- Original logo and burgundy/gold/ivory visual identity are reusable: L/Views/Shared/_AdminSidebar.cshtml:61–62, _AdminLayout.cshtml:35–36; L/wwwroot/css/sharannos-tokens.css:8–21.

**Reuse with characterization tests:** existing routes, view models, server quote calculation, TaxService decimal/rounding logic, enhancement modes, booking/stay state restrictions, provider verification client, folio posting/invoice snapshots and typed service workflows. Do not label a workflow operationally verified because its method/view exists.

**Redesign selectively:** fail-open tenancy, broad role aliases used as grants, role delegation, public ownership boundaries, alternate action bypasses, controller/view database queries, multi-host concurrency, durable audit, error/retry handling and explicit provisioning.

## 3. Actual V1 findings and evidence limits

| Source inspected in V/ | Implemented mechanism observed | Concept to reuse / limitation |
|---|---|---|
| backend/SharannOS.Domain/Permissions.cs:3–11,14–110 | Six OfficialRole values and explicit permission sets | A central role/capability catalog. Its five staff roles plus Customer do not cover legacy specialist roles. |
| backend/SharannOS.Api/EndpointPermissions.cs:EnforceAsync, ValidateCoverage, BuildStaff/BuildCustomer | Named StaffOnly/CustomerOnly endpoints require mapped permissions; unmapped protected routes fail coverage | Build equivalent MVC/API coverage validation. This checks marked protected endpoints, not every intentionally anonymous route. |
| backend/SharannOS.Application/StaffPermissionChecker.cs:8–18 | Live active-user/membership permission precheck | **Not sufficient resource authorization**: a permission in one organization must not authorize another resource. |
| backend/SharannOS.Application/StaffScopeAuthorizer.cs:7–61 | Active organization/property, live membership and property assignment checks; platform access auditing | Reuse the two-layer permission + resource scope design. Its role switch must be extended for all legacy departments. |
| backend/SharannOS.Application/StaffMembershipManagement.cs:AddCoreAsync/AssignPropertyCoreAsync | Explicit assignment operations; rejects Customer/platform roles through organization membership flow; same-organization active assignment checks | Scoped delegation/resource validation. Do not inherit its exact allowable-role list or single-membership assumptions blindly. |
| backend/SharannOS.Api/StaffTokens.cs:62–94 | Signature middleware plus live account/session/security-stamp/lockout/membership checks; platform MFA validation | Revocation and current identity state, adapted to legacy cookies and StaffMobileBearer instead of replacing authentication contracts abruptly. |
| backend/SharannOS.Api/StaffAuthService.cs:28,57–62,97–100; SuperAdminMfaService.cs:12 onward | SuperAdmin MFA challenge/enrollment/completion paths | Conceptual privileged-session assurance. Legacy enrollment/recovery UX and operator provisioning require a separate approved transition. |
| backend/SharannOS.Infrastructure/SqlStaffRefreshSessions.cs:25–44; StaffSecurityWork.cs:33–87 | Conditional refresh rotation/reuse handling; transaction-owned application lock and durable commit marker | Transaction/replay principles. Correct live SQL concurrency/uncertain-commit behavior was not exercised in this review. |
| backend/SharannOS.Api/Program.cs:60–70; FirebaseCustomerAuthentication.cs:30–104 | Separate staff JWT/FirebaseCustomer schemes; phone-provider, issuer/audience/signature/lifetime/timestamp/UID/phone checks | Separate customer boundary. Firebase token verification has no immediate account-disable/revocation parity; external provider selection for legacy remains explicit. |
| backend/SharannOS.Application/BookingManagement.cs:150–156 | Resolves verified UID to Customer, then matches booking.CustomerId | Shared owned-resource lookup pattern for booking/document/payment APIs. |
| backend/SharannOS.Infrastructure/PersistenceRegistration.cs:26–39,61–66,119–128 | Six opt-in providers with dependency validation; unified inventory/booking/stay interfaces; compatibility level 150 | Consistent unit of work and provider validation. In-memory defaults and V1 schema/compatibility level are not automatically the legacy production design. |
| apps/staff_web/lib/main.dart:5–13; dashboard_app.dart:22; hotel/hotel_app.dart | Mock-role entry point and default mock repositories for role previews; API adapters exist separately | Useful experience separation, **not proof of live staff UI authentication/integration** and not replacement Razor code. |
| backend/SharannOS.Api/Program.cs:77–78; Infrastructure/UnconfiguredBookingQuote.cs:8–19 | Default quote/tax/hold adapters intentionally reject unconfigured booking operations | Fail closed on unapproved business inputs; do not copy V1's missing-day/rate/hold behavior over legacy rules. |
| docs/architecture/phase-1h-c-deferred-status.md | Records deferred restricted identity, permission, backup/restore and precision acceptance | Historical status evidence, not a current database verification. None of these checks were repeated. |

V1 is a layered minimal-API backend with a Flutter staff reference UI; the inspected Program does not define the legacy MVC/Razor application. The API project targets net10.0; L targets net8.0. Do not transplant packages, GUID DTOs, migration history, security stores or endpoints wholesale.

**Documentation drift verified:** V/apps/staff_web/README.md:9 still describes missing platform lists/summary/registers, while WorkspaceOperationsEndpoints.cs:13–24 and WorkspaceFinanceEndpoints.cs:12–26 contain platform summary/bookings/finance routes. Treat source existence separately from UI integration and runtime acceptance.

**Tests inspected, not executed:** V/backend/tests/SharannOS.SecurityTests/ScopeTests.cs:62–73,98 onward includes assigned/foreign property and live permission scenarios using an in-memory fixture (:185–189). Other inspected source includes FirebaseCustomerTests and persistence/security transaction tests. No current passing counts, production readiness or SQL/provider acceptance are claimed.

## 4. Side-by-side modernization decisions

| Area | Legacy strength / gap | V1 advantage / caveat | Target decision |
|---|---|---|---|
| Roles | Rich specialist roles; broad aliases/overlap | Explicit small role catalog; fewer departments | Retain all 20 names; central explicit grants per scope |
| Authorization | Real server attributes and department checks; inconsistent alternatives | Endpoint permission precheck + use-case resource checks | Resource-aware policies and coverage manifest for MVC/form/JSON |
| Tenancy | Property membership and existing selector; first-property fallback | Fail-closed active membership/assignment checks | No fallback or null-tenant platform authority |
| Identity | Existing Identity cookie workflows and staff bearer | Live session/stamp/MFA validation | Preserve channels; progressively add explicit assurance/revocation guarantees |
| Customer | Public sessions/QR/CRM; no equivalent verified customer ownership everywhere | Separate FirebaseCustomer and local owned Customer | Separate verified customer APIs; CRM contact matching is not login ownership |
| Operations | Much broader hotel services/UI | Smaller canonical inventory/booking/stay aggregates | Preserve specialist workflows; improve common transaction boundary |
| Payments | Existing Cashfree-related workflows and folio authority | Different financial streams/provider abstractions and blocked inputs | Retain approved gateway/business model; do not import V1 Razorpay/subscription/booking-fee rules |
| Persistence | Direct EF/SQLite/upgrader lineage | Layered ports and explicit providers | New shared SQL model; adapters preserving legacy contracts |
| UI | Existing branded Razor screens/navigation | Distinct role previews, often mock | Role-specific compositions within existing Razor application |
| Verification | Many SQLite/attribute tests | Resource/permission tests and prepared SQL tests | HTTP/resource/UI tests plus separately approved SQL/live acceptance |

What must not be lost: existing department roles, room-readiness operations, IRD/KDS, guest QR services, laundry/spa, mobility, assistance, invoice/folio behavior, commercial modules actually enabled and familiar navigation. V1's absence of a module is not permission to remove it.

## 5. Proposed final role inventory and hierarchy for approval

**Proposal: retain the existing 20 roles, with no immediate rename/merge/removal or creation of OrganizationAdmin/HotelManager role records.** Those V1 names may describe experiences mapped to legacy roles; they are not replacement Identity assignments.

Hierarchy is **scope/delegation**, not automatic inheritance of every subordinate role: platform → approved organization administration → assigned property administration/management → department work. Customer ownership is a separate branch. Platform operational support needs explicit acting scope/audit; departments do not acquire staff-management rights.

| Existing role (AdminSeeder.cs:33–52 in this order) | Proposed scope | Candidate capability baseline | Experience | Approval qualification |
|---|---|---|---|---|
| SharannOSSuperAdmin | Platform | Platform admin; explicitly scoped operational support | Platform | Approve platform override breadth |
| ClientAdmin | Organization | Organization/property/staff administration | Organization administration | Keep distinct from TenantAdmin until approved |
| TenantAdmin | Organization | Organization/property/staff administration | Organization administration | Keep distinct from ClientAdmin until approved |
| PropertyManager | Property | Assigned hotel management; explicit category/config privileges | Hotel management | Preserve differences from Manager |
| Admin | Property; approved org delegation only | Hotel configuration and constrained staff administration | Hotel administration | Remove implicit null-tenant platform authority through approved transition |
| Owner | Owned/assigned organization/property | Owner reporting; management powers by explicit approved grants | Owner intelligence | Current full Admin inheritance versus read-only ownership is unresolved |
| Finance | Property/org financial grant | Finance reads and approved financial actions | Finance | No automatic new refund approval rights |
| Manager | Property | Operations, inventory/pricing actions currently permitted | Hotel management | Do not silently widen Admin-only room writes |
| FrontDesk | Property | Reservations, assignments, check-in/out, approved receipts | Front desk | Cancellation/receipt/refund actions explicitly separated |
| Housekeeping | Property/department | Cleaning/tasks; laundry operations currently permitted | Housekeeping | Inspection/approval remains separate |
| FnbService | Property/department | IRD/POS, order delivery, approved dining actions | Dining service | No inferred menu pricing authority |
| KitchenChef | Property/department | KDS/kitchen/item execution | Kitchen | No inferred delivery/refund authority |
| Concierge | Property/department | Guest assistance, concierge and approved reservation reads | Concierge | No generic management escalation |
| Maintenance | Property/department | Maintenance requests/work | Maintenance | No cleaning inspection or finance grant |
| Accounts | Property/org financial grant | Purchases/accounts and approved finance operations | Accounts | Keep distinct from Finance pending approval |
| Transport | Property/department | Transport lane operations | Transport | Valet lane separate |
| Valet | Property/department | Valet custody/work | Valet | Transport lane separate |
| Laundry | Property/department | Laundry work and approved order actions | Laundry | Resolve MVC/API channel mismatch |
| Spa | Property/department | Spa bookings/treatment work | Spa | Catalog/pricing writes separate |
| User | Unresolved | No additional privilege inferred from seeded name | Existing public landing / pending assignment | Not Customer; do not delete or grant staff access silently |

Current aliases are documented, not silently deleted. First characterize legitimate grants; replace aliases with approved explicit capability composition only when equivalent access and negative boundaries are tested. Preserve a role name even if its future permission set is deliberately empty pending assignment review.

UserPropertyAccessRole.Staff/PropertyManager/ClientAdmin are separate membership labels, not extra Identity roles. A user may have several roles, but capabilities must union **inside the current authorized scope**, never across unrelated properties.

## 6. Proposed module/action permission matrix

Names below are proposed unless already present (notably Dining.*). Extend one legacy catalog; preserve existing claim names through compatibility mapping rather than mixing incompatible V1 lowercase names. Final row-to-role grants require owner approval.

| Module | Candidate capabilities | Candidate actors / separation | Required resource/business check | Existing surface |
|---|---|---|---|---|
| Platform/organization | Platform.Organization.Read/Manage; Platform.Staff.Provision | Platform role; organization roles only own delegated subset | No arbitrary organization IDs or platform grants | Existing platform/ClientAdmin routes |
| Property/configuration | Property.Read/Configure; Property.Assignment.Manage | Explicit org/property management grants | Enabled/owned property and delegation checks | Existing Management/PropertySetup/Profile routes |
| Property lifecycle | Property.Submit/Review/Publish/Suspend | Only owner-approved actors for each transition | Approval, activity and publication separate if adopted; lifecycle design approval required | Do not copy V1 lifecycle/schema automatically |
| Staff governance | Staff.Read/Create/Update/Deactivate; Staff.Role.Assign; Staff.Scope.Assign | Authorized administration in actor's scope | Target rank, role whitelist, self/last-admin and superior protections | Both AdminAuth and ClientAdmin editors |
| Rooms/inventory/pricing | Rooms.Read/Configure; Inventory.Read/Change; Pricing.Read/Change | Admin/management/FrontDesk split by actual approved operation | Room/category belongs to property; no UI-only grant | ManageRoom, RoomCategories, InventoryCalendar |
| Reservations/stays | Reservations.Read/Create/Amend/Cancel; Stays.Assign/CheckIn/CheckOut | Assigned front-office/management grants; concierge subset | State, capacity, ownership, payment restrictions | GuestBookings, RoomService and common commands |
| Finance | Finance.Read; Payments.Record; Refund.Request/Retry/Review; Reconciliation.Read/Manage; Reports.Export | Separate approved Accounts/Finance/management grants | Immutable amounts, provider verification, audit and scope | Finance/Accounts/amendment services |
| Housekeeping/maintenance | Housekeeping.Read/Work/Inspect; Maintenance.Request/Work/Approve | Department work versus management approval | Task type, assignee/property and valid transitions | Housekeeping board and services |
| Dining | Retain current Dining.* codes; align equivalent entry points | Kitchen/service/FrontDesk/management per action | KDS versus delivery versus catalog/price rights | FoodMenu, FoodOrders and BreakfastRoster |
| Laundry/spa/mobility | Laundry.Work/Catalog.Manage; Spa.Book/Work/Catalog.Manage; Transport.Work; Valet.Work | Respective department and approved management grants | Resident/resource association, lane, feature and transition checks | Existing department controllers |
| Guest services/recovery | GuestServices.Read/Create/Work; Recovery.Authorize | Concierge/FrontDesk/department work; recovery separately granted | Typed child/property/stay and charge linkage | GuestServices and typed service commands |
| Documents/notifications | Documents.Read/Generate; Notifications.ReadOwn/Department; Attention.Read/Act | Authorized staff or separately verified customer/capability | Recipient/resource authorization before data rendering | Automation/Documents, Notifications, Attention/hub |
| Commercial extensions | Retain Events.*, Banquets.*, CorporateAccounts.*, CityLedger.*, NightAudit.* concepts | Only approved module roles, not blanket Admin inheritance | Credit/override/date/ledger invariants; module availability | Map verified entry points before adding menus |
| Customer own-record APIs | Booking.ReadOwn/CreateOwn/CancelOwn; Profile.ReadOwn/UpdateOwn; Payment.ReadOwn | Verified customer identity, not staff role | Backend ownership, current account, quote/transaction rules | Add missing customer DTO endpoints over same services |

No generic Manage grant automatically includes refund approval, financial overrides, role assignment, maintenance inspection or document/customer access.

## 7. Organization/property and authentication architecture

**Shared authorization pipeline**
1. Authenticate via the correct channel. Never take role, customer identity, permission or authorized scope from form/JSON/preview role selection.
2. Validate current account/session/assurance state.
3. Resolve requested resource and its organization/property from trusted persistence.
4. Require the relevant current scoped grant; no unresolved-user/zero-membership default property.
5. Verify nested resources, feature enablement and operation/state/financial rules.
6. On sensitive writes, revalidate after lock waits as required by the approved revocation guarantee; commit business state, required history/audit and idempotency proof consistently.
7. Return established MVC redirects/JSON errors where possible; sanitize SQL failures and do not fall back to mock/another database.

**Staff design:** preserve Identity cookie login and supported staff bearer initially. Introduce evaluator/handler ports around current identity/memberships and a documented delegation hierarchy. Protect all editors and resets consistently, including superior-target, self-protection, allowed-role scope and last-admin safeguards. Define session/security-stamp updates, logout-all/MFA reset and websocket revocation before rollout.

**Customer design:** separate principal/policy and owned-resource resolver; verified external subject → local Customer → owned booking/payment/document. Do not treat the legacy User role, GuestProfile phone/email or a staff login as customer ownership. Retain valid anonymous public content and intentionally capability-authorized guest routes.

**Coverage:** maintain a controller-action/HTTP-method manifest, including overloads, aliases, legacy form fallbacks, minimal APIs, public exceptions and hub methods. A named-endpoint dictionary copied literally from V1 does not cover MVC automatically. Startup/static coverage checks must distinguish intentionally public endpoints from forgotten protection.

**Tenant integrity:** active organization, property, membership and assignment must agree; optional cross-property responsibilities require explicit grants. Query filters and future composite FKs are defense in depth, not replacements for resource checks. No schema/model changes occur in this task.

## 8. Role-specific dashboard designs

These are proposed compositions using existing pages wherever possible. Sidebar groups retain the current visual vocabulary and order within each experience. All actionable controls are server-authorized; hiding a menu is not security.

| Experience | Existing role mapping | Landing | Navigation/screens | Permitted actions | Restricted actions | Reuse | New/changed work needed |
|---|---|---|---|---|---|---|---|
| Platform | SharannOSSuperAdmin | Propose /SharannOSSuperAdmin/Index; current /Palace | Organizations, properties/review, staff governance, audit, approved platform reports | Provision/manage within approved platform powers; support operations only in explicit acting scope | No bypass of ownership, financial verification or audit; publication powers need agreed lifecycle | SharannOSSuperAdminController; Views/SharannOSSuperAdmin; StaffScope evaluator | Extend existing platform summary/read projection and staff governance; no separate app |
| Organization | ClientAdmin, TenantAdmin | /ClientAdmin | Organization properties, staff directory, assignments, property setup, approved organization reporting | Manage own organization and delegated staff/property settings | No other organization; no assigning platform roles; superior/peer rules enforced | ClientAdminController; PropertySetupController; ManagementController | Capability-driven organization context and delegated-role options; no new role names |
| Hotel administration | Admin | /Dashboard | Operations, rooms/categories, setup, reservations, permitted staff, finance and services | Approved hotel configuration and staff delegation | No implicit platform access; cannot control superior actors | DashboardController; AdminAuthController; ManageRoom/RoomCategories views | Retain current working screens; shared governance service and action flags |
| Hotel management | Manager, PropertyManager | /Dashboard | Operations/quick queue, inventory, pricing, reservations, tasks, guest services and approved finance | Manage assigned properties with role-specific action grants | Not every Admin-only action; no cross-property scope | Dashboard/Management/InventoryCalendar controllers; command-center services | Retain existing operational shell; reconcile Manager versus PropertyManager action differences |
| Owner | Owner | /Dashboard/Index?view=owner | Owner intelligence, approved property/portfolio reports and exports | Read financial/operational insights; administration only if approved | No assumed staff edits or operational mutation under proposed reporting separation | DashboardController owner branch; OwnerDashboardService; OwnerPortfolioService | Owner-specific navigation and export flags after approval; retain view styling |
| Front desk | FrontDesk | /GuestBookings | Reservations, arrivals, departures, assignment, inventory reads, guest services, permitted finance | Staff-assisted booking, allowed amendments/cancellation, check-in/out, permitted receipts | No platform/staff roles, menu tariffs, refund approval by inference | GuestBookingsController; RoomServiceController; InventoryCalendarController | Keep existing forms; explicit transition/receipt flags and authoritative refresh |
| Finance/accounts | Accounts, Finance | /Finance | Ledger/folios/payments, Accounts purchases, approved refund/reconciliation/export surfaces | Role-approved posting, request/review and accounting operations | No hotel room/staff administration; no unverified payment confirmation | FinanceController; AccountsController; ReservationAmendmentFinanceController; Billing/Folio services | Same screens with separate finance action capabilities; no invented financial thresholds |
| Housekeeping | Housekeeping | /Housekeeping | Room readiness, assigned tasks, laundry, own department attention | Clean/work/assign where approved; laundry service work | No manager inspection, hotel finance or property configuration | HousekeepingController; LaundryController; existing boards | Department-filtered cards/actions; keep existing task workflow |
| Maintenance | Maintenance | /Housekeeping/Index?filterTaskType=Maintenance | Maintenance tasks, relevant room issues and attention | Request/work/complete permitted maintenance | No approving own maintenance or signing room clean without permission | HousekeepingController; HousekeepingTaskService | Preserve filtered board; remove irrelevant actions only under approved grants |
| Dining service | FnbService | /FoodOrders/Ird | IRD/POS orders, delivery, breakfast, approved menu reads | Create/work/deliver and folio-post through permitted workflow | No tariff/catalog edit or finance authority inferred | FoodOrdersController; BreakfastRosterController; RoomServiceWorkflowService | Unify JSON/form policies; explicit dispatch/delivery and item flags |
| Kitchen | KitchenChef | /FoodOrders/Kds | KDS, items, approved 86/menu information | Kitchen/item preparation transitions | No delivery, hotel configuration or financial access by inheritance | FoodOrdersController.Kds; FoodMenuController; kitchen services | Keep ticket board; shared KDS versus delivery permissions |
| Concierge | Concierge | /GuestServices | Requests, luggage/assistance, eligible spa/mobility and reservation reads | Guest-service execution within property and department | No compensation/financial overrides or booking administration without grant | GuestServicesController; Concierge/Luggage services; Spa/Transport entry points | Preserve service forms; separate recovery permission and scope |
| Laundry | Laundry | /Laundry | Laundry orders/work/catalog read where approved | Approved collection/work/delivery transitions | No catalog pricing writes unless specifically granted | LaundryController; LaundryService; Api/LaundryApiController | Resolve channel parity; retain operational layout |
| Spa | Spa | /Spa | Appointments, treatment execution, resource/status information | Book/start/complete/cancel as approved | No manager-only catalog/pricing changes | SpaController; SpaService; Views/Spa | Resource-scoped controls and multi-instance scheduling later; no unrelated redesign |
| Transport | Transport | /Transport/Index?tab=transport | Transport requests, driver/vehicle and schedule | Assigned transport workflow | No valet or finance powers inferred | TransportController; TransportService; Views/Transport | Preserve transport tab and lane validation |
| Valet | Valet | /Transport/Index?tab=valet | Vehicle custody, valet requests/status | Assigned valet workflow | No transport lane or finance powers inferred | TransportController; ValetParkingService | Preserve valet tab; no new application |
| Unassigned/legacy fallback | User; display fallback Staff is not an Identity role | Current /Palace; propose existing access-denied/no-assignment state after approval | Only public/self-service explicitly supported | No privileged actions until authorized assignment | Never reinterpret User as customer identity or hotel staff grant | AdminAuthController.GetPrimaryRole/GetRoleRedirectUrl; existing access-denied view | No-assignment messaging and safe return path; not a fabricated dashboard |

**Common shell:** preserve _AdminLayout/_AdminSidebar, logo, burgundy/gold tokens, cards, tables, modals and existing URLs. Introduce an authorized shell/navigation projection and capability-aware action flags rather than role booleans duplicated across views. Remove direct view database reads behind a service; preserve markup.

**UX states:** retain familiar flow but distinguish signed out, forbidden, no assignment, disabled module, empty data and temporary failure. Refresh navigation/data after an authorized property switch. Do not show a financial field and merely hide its action button if the user is not entitled to the field.

**New screen boundaries:** existing landing pages suffice for most roles. Potential additions are a no-assignment state, platform summary/exception panels, scoped-role/assignment review and MFA enrollment/recovery screens. Each requires approved DTOs and workflow design; do not fabricate controllers or links for unimplemented commercial capabilities.

## 9. Security and functional priorities

| Priority | Source-verified concern | Required modernization |
|---|---|---|
| P0 High | L/Application/Tenancy/TenantContext.cs:50–53,82–105,148–160 falls back to first property | Fail-closed context before data queries, writes and hub grouping |
| P0 High | L/Controllers/PropertySetupController.cs:69–71 grants no-tenant effective Admin requested-property configuration | Explicit platform authority; approved bootstrap transition |
| P0 High | L/Controllers/AdminAuthController.cs:59–65,510–562 lacks tenant editor's superior-target protections | Shared scoped delegation across every alternate staff route |
| P0 High | L/Controllers/FoodOrdersController.cs:354–369 form fallback skips policies enforced at :251–273 | One authorized transition command for form/JSON |
| P0 High | L/Controllers/BookingController.cs:817–870 numeric confirmation exposes booking/document data | Owned/session/capability-bound lookup; narrow public projections |
| P1 Medium | L/Controllers/GuestPortalController.cs:397,455 bypasses current room-token validation used at :108–129 | One guest capability validator for every service mutation |
| P1 Medium | Role edits/session state are not consistently live across cookies/bearer/hubs | Define assurance/revocation window; centralized live evaluator |
| P1 Medium | L/Application/Audit/HotelAuditService.cs:60–70 suppresses durable audit failure | Mandatory audit semantics and transaction-safe state/history |
| P1 High correctness | L/Program.cs:68 retries; explicit service transactions lack shared execution boundary; SpaService.cs:19 uses process lock | Reviewed SQL transaction/retry/commit-proof protocol and multi-host scheduling |
| P1 policy/UI | Manager Edit link denied by action; Owner/Finance aliases; Laundry mobile/API mismatch | Approve grants before navigation/control changes |
| P1 functional/security | Settings reads can write defaults; duplicate financial/state logic; error handling and request validation vary | Explicit commands, shared financial/operational authority and sanitized errors |
| Pre-run blocker | L/Program.cs:371 invokes legacy schema/seeders; UserSecretsId remains legacy in csproj:7 | Separate approved isolation/startup work before any application execution |

Conditional deployment risks (e.g. external key configuration, seeded QA accounts and current role assignments) remain unverified. Do not call a source omission a confirmed breach or claim V1 has eliminated every analogous risk.

## 10. Backend changes, UI changes and implementation order

| Phase | Practical scope / expected files | Acceptance gate |
|---|---|---|
| 0 — Baselines and decisions | Approve role/capability/field matrix; record routes/DTOs, status and UX baselines; independently plan secrets/startup isolation | No role remap, database change or application run without authorization |
| 1 — Shared security ports | Extend L/Domain/Security/HotelPermissions.cs; proposed Application/Authorization evaluator/requirements/handlers; adapt TenantContext, Program policies and HotelRoleAccess | All 20 role mappings characterized; fail-closed resource tests; MVC/API coverage includes public exceptions |
| 2 — Governance/session safety | Adapt AdminAuth, ClientAdmin, property assignments, identity/session adapters and hub authorization | Superior/foreign targets denied; legitimate staff workflows preserved; approved revocation guarantees |
| 3 — Shared shell and role experiences | Proposed Application/Navigation/StaffNavigationService and shell ViewModel; adapt _AdminLayout/_AdminSidebar and selected existing pages | Same branding/routes; each role sees coherent authorized navigation, data and buttons; no dead actions |
| 4 — Controller/service modernization | Introduce scoped command/query ports around existing services; move controller/view database queries into application boundaries; standardize validation/error mapping | Contract fixtures remain compatible; no duplicated dashboard/customer business logic |
| 5 — New SQL persistence foundation | Separate approved model/migration work; explicit provisioning; organization/identity/catalog then unified inventory/booking/stay/finance slices | One shared database; no startup mutation, silent fallback or split capacity/ledger authority |
| 6 — Operational parity | Adapt dining, QR, laundry/spa, housekeeping, mobility, assistance and enabled commercial modules using common stay/folio/transaction boundaries | No enabled legacy workflow lost; typed ownership and posting/idempotency verified |
| 7 — Customer API integration | Add missing verified customer APIs over the same services; preserve approved Flutter design and replace production mocks only when backend contracts ready | Booking/status/cancel/payment/inventory synchronization and foreign-owner/property denial |
| 8 — Live acceptance and rollout | Separately authorized SQL/browser/device/provider testing, least privilege, restore/key management, monitoring and rollback runbook | Evidence-based deployment approval, not screen presence or offline green tests |

Dependencies may require combining phases into a complete vertical slice; do not partially enable a workflow while its authorization, persistence or financial invariants remain on another store.

**Backend adaptation priorities:** narrow DTOs; explicit resource-scoped commands; shared state transitions and pricing/ledger paths; operation IDs and conditional transitions; bounded request/date spans; sanitized availability errors; transactional required audit/outbox; verified gateway callbacks and idempotent refunds; controlled background-worker ownership. Avoid a generic repository rewrite or copying the whole V1 architecture just for folder names.

**UI file groups:** shared shell/imports; Dashboard partials; platform/tenant staff pages; ManageRoom/RoomCategories/InventoryCalendar; GuestBookings/RoomService; Finance/Accounts; Housekeeping; FoodOrders/FoodMenu/BreakfastRoster; Laundry/Spa/Transport; GuestServices; Automation/Documents; Notifications/Attention. Change permission/data wiring first. New views, menu reorganization or workflow changes require approval.

## 11. Database-independent development strategy

Until new SQL work is separately approved:
- Develop pure permission decisions, delegation rules, transition predicates, DTO mappings and navigation projections against explicit interfaces and test doubles. No process-global demo fallback in production paths.
- Use request-scoped actor/resource contexts; fakes must model active/inactive and foreign organization/property records, not return universal success.
- Create characterization fixtures from documented contracts, without live database extraction or secrets. UI previews may use clearly labelled development-only fixtures; they do not prove authorization or business integration.
- Avoid launching current Program or invoking old schema/seeders to exercise a view. Many legacy tests create SQLite fixtures; do not call them database-independent.
- Future focused tests: effective role/policy pairs, alternate endpoint paths, multi-role/per-property isolation, ownership, superior delegation, revocation, disabled modules, view/button parity and API error cases.
- Existing L/SharannOS.Tests/HotelRoleAccessTests.cs and Stage1RbacSecurityTests.cs provide useful starting assertions but reflection/direct controller tests do not establish full HTTP enforcement. V/ScopeTests supplies conceptual live-resource test patterns; adapt, do not copy GUID stores or six-role assumptions.
- Database locks, FK/filter semantics, commit uncertainty, multi-instance identity/security, provider verification, actual sessions and rendered UI require later real-environment acceptance. No current passing test/build result is claimed.

This is a staged development approach, not an alternative production memory database or permission bypass.

## 12. Decisions requiring approval

1. Ratify retention/mapping of all 20 roles; whether and when any aliases or duplicate names can be consolidated.
2. Owner full administration versus reporting-only; platform operational support scope; ClientAdmin/TenantAdmin delegation; Admin/Manager/PropertyManager differences.
3. Accounts/Finance duties, exact refund/credit/export permissions and financial field visibility; no invented monetary thresholds.
4. Whether the same person may hold different roles at different properties; assignment migration and last-admin guarantees.
5. Separate customer identity/provider integration and guest capability migration; do not equate User/CRM/phone with ownership.
6. Privileged MFA, recovery/operator onboarding and cookie/bearer/hub revocation semantics; authentication UX changes require approval.
7. Platform landing correction, Manager Edit behavior, department menu/channel parity, any new pages or sidebar reorganizations.
8. Property approval/publication lifecycle and associated permissions where legacy differs from the approved business model; no model/state changes silently imported.
9. New SQL scope, enabled-module cutover, initialization removal, exact runtime/tool baseline and operational acceptance.
10. Tax/rounding/settlement/cancellation/maintenance timing discrepancies must be approved independently of RBAC; no working financial rule silently replaced by V1 defaults.

**Inspection/change boundary:** source and relevant documentation were read in L/ and V/; original/ was not accessed. Only L/docs/BACKEND_MODERNIZATION_RBAC_UI_ROADMAP.md was created. No application source, UI, configuration, models, migrations, database data or Git state was changed. Stop for owner review before any implementation.

