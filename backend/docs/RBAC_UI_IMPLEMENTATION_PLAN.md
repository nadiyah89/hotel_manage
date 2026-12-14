# Phase 1 — Legacy SharannOS RBAC & UI Implementation Plan

**Status:** review and proposed plan only; not an approved permission specification.  
**Date:** 12 December 2026.  
**Scope:** `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS\backend` only. Paths/lines below are relative to this backend. No original/ or SharannOS V1 files were accessed.

## 1. Direction and preservation requirements

Modernize authorization behind the existing MVC/Razor dashboard, preserving logo, burgundy/gold design, routes, navigation concepts and legitimate operational workflows. No new dashboard design or replacement set of six staff roles is proposed.

Apply the already stated V1 principles: one shared ASP.NET Core backend and one new SQL Server database for dashboard/customer APIs; separate staff/customer identity boundaries; server-authoritative business rules; organization/property isolation; customer ownership; transaction-safe mutations; fail closed. This review does not configure or implement the new database.

**Only this requested report is created.** No source, views, configuration, models, migrations, schema, permissions or user records are changed. No application, build, test, database, seeder or Git commands ran.

## 2. Verified existing implementation

- **20 role names** are defined in `Application/Identity/AdminSeeder.cs:31–60`. Actual database assignments, custom roles and claims were not queried.
- `HotelRoleClaimsTransformation.cs:14–18` adds Admin for Owner/ClientAdmin/TenantAdmin/SharannOSSuperAdmin, Manager for PropertyManager, and reciprocal Finance/Accounts claims. Therefore literal Admin-only gates admit more than stored Admin.
- Property access has a separate namespace: ClientAdmin, PropertyManager, Staff (`Domain/Tenancy/TenancyModels.cs:14–19,65–84`). Staff is not a twenty-first seeded Identity role. Membership labels constrain some configuration routes but are not universal per-property role permissions.
- `Program.cs:88–112` registers Identity, StaffMobileBearer and role transformation; :204–244 registers **10 Dining policies** using RequireAssertion, role fallback and exact Permission claims. No registered application-specific authorization handler or global fallback policy was found.
- The Dining policies cover venue/menu/item/price editing, 86 availability, KDS updates, order create/deliver and breakfast view/charge.
- `Domain/Security/HotelPermissions.cs:13–32` defines **12 other permission constants** for spa/salon/valet/events/banquets/corporate/city ledger/credit override/night audit. No runtime consumer of that catalog was found; definitions are not enforcement.
- `Domain/Security/HotelRoleAccess.cs:7–50` supplies management, department, attention, mobility and notification checks. `TransportController.cs:28–40` has an action filter separating transport and valet lanes.
- `Program.cs:349–363` authenticates before authorizing, maps MVC/API routes and requires authentication for the operations hub. Some public booking/guest/document paths use capabilities rather than Identity roles.
- Staff mobile checks current account/property/membership status (`Controllers/Api/StaffMobileApiController.cs:190–220`), but its stored-role login whitelist differs from MVC (`StaffMobileAuthController.cs:30–53`).

### Existing roles and proposed scope — retain every name pending approval

This is a draft mapping. It does not authorize revoking established legitimate access or granting new powers. Existing aliases remain a compatibility consideration until an approved replacement mapping is tested.

| Existing role | Verified current behavior | Proposed scope/capability direction | Decision |
|---|---|---|---|
| `SharannOSSuperAdmin` | Platform tenant/property administration; derives Admin | Platform scope; explicit operational support grants | Keep; operational override breadth requires approval |
| `ClientAdmin` | Tenant staff/configuration; derives Admin | Own organization; explicit delegated administration | Keep; clarify difference from TenantAdmin |
| `TenantAdmin` | Shares tenant-admin controller gates; derives Admin | Own organization; explicit delegated administration | Keep; no automatic consolidation |
| `PropertyManager` | Derives Manager; some extra explicit gates | Assigned property management | Keep; resolve differences from Manager |
| `Admin` | Legacy hotel admin and staff editor | Approved organization/property scope, never null-tenant wildcard | Keep; define delegation ceiling |
| `Owner` | Owner intelligence; derives full Admin | Owner reporting plus only expressly approved management grants | Full Admin vs reporting-only is an approval decision |
| `Finance` | Derives Accounts; finance/refund-related access | Assigned financial scope | Keep; distinguish or approve equivalence with Accounts |
| `Manager` | Operational management; not Admin | Assigned properties and approved management actions | Do not silently grant Admin-only room writes |
| `FrontDesk` | Reservations/stays; selected finance/service reads/actions | Assigned property front-office operations | Separate receipt-taking from refund approval |
| `Housekeeping` | Cleaning/tasks and laundry; selected APIs | Assigned property/department tasks | Keep inspection approval separate |
| `FnbService` | IRD/delivery and selected dining actions | Assigned property's dining operations | Separate kitchen/delivery/catalog pricing permissions |
| `KitchenChef` | KDS/kitchen; selected dining operations | Assigned property's kitchen operations | Delivery not inferred from kitchen role |
| `Concierge` | Guest services/reservation access and mobility | Assigned property guest assistance | No implicit booking/refund administration |
| `Maintenance` | Maintenance tasks through housekeeping | Assigned property's maintenance tasks | No cleaning inspection/finance rights by inference |
| `Accounts` | Derives Finance; purchases and financial operations | Assigned financial scope | Keep existing name; approve refund responsibilities |
| `Transport` | Transport lane | Assigned property transport | No Valet lane by default |
| `Valet` | Valet lane | Assigned property valet | No Transport lane by default |
| `Laundry` | Laundry MVC; omitted from laundry API whitelist | Assigned property laundry | Approve channel parity without expanding unrelated modules |
| `Spa` | Spa bookings/treatments; catalog administration narrower | Assigned property spa | Separate treatment execution from pricing/catalog writes |
| `User` | Seeded; no dedicated role-gated staff workspace found | No new privilege inferred; intended use unresolved | Keep definition pending assignment/use audit |

All role definitions above are at AdminSeeder.cs:33–52, in the listed order. No role is renamed, removed or designated a new Customer role by this plan. Customer APIs require their own verified principal and owned-resource policies.

## 3. Module/action matrix

**Current** is source-observed, including alias expansion. **Proposed permissions** are candidate policy names/granularity, not registered policies or final grants. Every permitted operation also needs the scope rules in section 4.

Shorthand: management = effective Admin/Manager where the actual endpoint permits it; it is not a new role or unrestricted wildcard.

| Existing routes/module | Current role/action boundary | Proposed permission split and default direction | Evidence |
|---|---|---|---|
| /SharannOSSuperAdmin/* | SharannOSSuperAdmin only | Platform.Organization.Read/Manage; Platform.Property.Read/Manage; privileged staff delegation explicitly separate | Controllers/SharannOSSuperAdminController.cs:13 |
| /ClientAdmin/* | SuperAdmin/ClientAdmin/TenantAdmin; same-tenant targets; selected superior/self protections | Organization.Staff.Read/Create/Update/Deactivate; Staff.Role.Assign; Staff.Property.Assign; constrained delegation | ClientAdminController.cs:15,256,391,462,541,683 |
| /AdminAuth/Register* | Effective Admin; scoped target; whitelist; global last-Admin checks | Same staff policies as tenant editor, with actor/target rank and scope checks; no alternate bypass editor | AdminAuthController.cs:26–65,190,510–623 |
| /Management, /PropertySetup, /Profile, /ServiceCatalog, /PropertyBookingEnhancements | Management/tenant/platform lists plus resource checks; some no-tenant Admin exceptions | Property.Read/Configure; Modules.Configure; Services.Catalog.Manage; Enhancements.Manage; membership/role grants separately | PropertySetupController.cs:41–98,948–995; ProfileController.cs:68 |
| /Dashboard and owner view/export | Department-sensitive dashboard modes; owner view effective Admin/Manager; portfolio export narrower | Dashboard.Operations.Read, Reports.Owner.Read, Reports.Financial.Read, Reports.Export; field-specific projections | DashboardController.cs:44–112; Api/OwnerApiController.cs:10 |
| /ManageRoom, /RoomCategories | Admin/Manager/FrontDesk reads; room/category configuration writes mostly Admin-only | Rooms.Read; Rooms.Configure; Categories.Configure; don't grant Manager edit merely because UI displays it | ManageRoomController.cs:12,199–212; RoomCategoriesController.cs:11,80,102 |
| /InventoryCalendar | Effective Admin/Manager/FrontDesk entry | Inventory.Read and Inventory.Change separately; final write grants follow action inventory/approval | InventoryCalendarController.cs:11 |
| /GuestBookings | Admin/Manager/FrontDesk/Concierge entry; UpdateStatus narrower | Reservations.Read/Create/Amend/Cancel/ChangeStatus; Concierge read/service subset, no implied finance override | GuestBookingsController.cs:16; Stage1RbacSecurityTests.cs:67 |
| /RoomService, /Minibar | Effective Admin/Manager/FrontDesk | Stays.Read/CheckIn/AssignRoom/CheckOut; Minibar.Post; explicit financial/occupancy preconditions remain | RoomServiceController.cs:16; MinibarController.cs:12 |
| /Housekeeping | Department roles; inspection/maintenance approval Admin/Manager | Housekeeping.Read/Work/Assign/Inspect; Maintenance.Request/Work/Approve; retain task-type restrictions | HousekeepingController.cs:13,109,175,203,245 |
| /FoodMenu, /FoodOrders, /BreakfastRoster | Dining role gates plus selected Dining policies; legacy status form differs | Preserve Dining.* vocabulary; apply action-specific Kds.Update/Order.Deliver to every entry point; Breakfast.* separate | FoodOrdersController.cs:251–273,354–369; Program.cs:208–239 |
| /Laundry | Laundry/HK/FrontDesk/management operations; catalog gate excludes plain Manager | Laundry.Read/Create/Work versus Laundry.Catalog.Manage; approve Manager/PropertyManager and API parity | LaundryController.cs:14,153,167; Api/LaundryApiController.cs:10 |
| /Spa | FrontDesk/Concierge can book; treatment Admin/Manager/Spa; cancel excludes FrontDesk; catalog Admin/Manager | Spa.Read/Book/Work/Cancel/Catalog.Manage; do not collapse them into one broad Manage permission | SpaController.cs:260,404,428,465,496 |
| /Transport | Role gate plus server lane filter | Transport.Read/Work and Valet.Read/Work; billing separate; keep department lane separation | TransportController.cs:17,28–40; HotelRoleAccess.cs:30–32 |
| /GuestServices and assistance | Management/FrontDesk/Concierge; recovery/compensation narrower | GuestServices.Read/Create/Work; Recovery.Authorize separately; scoped typed-child validation | GuestServicesController.cs:21; Views/GuestServices/Index.cshtml:799,1257 |
| /Finance, /Accounts, /ReservationAmendmentFinance | Finance views broader; refund request/retry Admin/Manager; refresh also Finance | Finance.Read; Payments.Record; Refund.Request/Retry/Review; Purchases.Manage; no automatic refund grant to Accounts/Finance | FinanceController.cs:21,620–648; AccountsController.cs:13; ReservationAmendmentFinanceController.cs:13,67 |
| /Automation, /Automation/Documents | Admin/Manager plus tenant/platform aliases; public token document exception | Automation.Read/Manage; Documents.Staff.Read/Generate; customer/capability document access is a distinct boundary | AutomationController.cs:17,404–410 |
| /Notifications, /OperationalAttention, /hubs/hotel-operations | Authenticated or broad role entry; department/property checks | Notifications.ReadOwn/ReadDepartment; Attention.Read/Act; scoped hub subscriptions; never global data solely because authenticated | NotificationsController.cs:10,190–200; OperationalAttentionController.cs:11; HotelOperationsHub.cs:34–47 |
| /PropertySwitcher/Switch | Authenticated; CanAccessProperty check | Scope.SelectProperty using live allowed-property set; selected ID is not an authorization grant | PropertySwitcherController.cs:10,28 |
| Public property/booking/guest portal | Public website, session/capability operations; not staff role functions | Published public projections where supported; verified customer ownership or purpose-bound guest capability per operation | BookingController.cs:817–870; GuestPortalController.cs:108–129,397,455 |

**Commercial modules:** retain Events/Banquets/Corporate/CityLedger/NightAudit permission names, but do not infer grants from the dormant constants. Audit callers of their application services and approve concrete entry-point/action mappings before enabling policies or new navigation. A capability without a verified controller route must not become a dead menu item.

## 4. Organization/property authorization rules

Proposed shared evaluator: authenticated identity + active account + approved capability + verified resource scope + operation/state constraints.

1. Deny missing, inactive, unresolved or unassigned staff scope. Remove the first-property/development fallback from protected production paths; no fabricated tenant/property 1.
2. Resolve resource ownership on the server. Validate organization → property → room/category/booking/stay/folio/service-child relations before reads or writes. Never authorize a posted PropertyId without checking its resource.
3. Organizational permissions apply only to that organization. Property assignments grant access only to explicitly assigned properties. Null TenantId is not platform authority.
4. Property-level role capabilities must be evaluated at the selected property. A global Admin claim plus a Staff membership at another property must not automatically create Admin there.
5. Multiple roles may union capabilities **within the authorized scope**; assignments at different properties must not combine into cross-property authority.
6. Centralize staff delegation: actor permission, allowed target scope, allowed role/scope, superior/peer limits, self-protection and last-administrator rules. Apply to both staff editors, property assignments, password resets and account lifecycle actions.
7. Require live account/membership/permission checks for protected requests; cache at most within a request initially. Define role/session/hub revocation behavior explicitly before introducing cross-request caching.
8. Recheck sensitive authority after waiting for transaction locks where the approved revocation semantics require it; mutation, state history and mandatory audit must share a safe transaction boundary.
9. Staff cookie/bearer permissions never authorize customer endpoints by themselves. Customer requests require a verified customer identity and owned records. Guest QR tokens require current room/property/purpose/version/expiry/resident checks.
10. Endpoint policies and application-service resource checks protect direct calls; UI rendering never supplies authorization.
11. Keep feature flags separate: permission AND enabled module AND valid resource/state. Authorized administrators may retain an approved configuration link for disabled modules; operational staff must not see unusable actions.
12. The future new SQL schema should enforce coherent scope FKs, but this review does not alter models/schema. Role/member grant persistence and live account state must not silently fall back to memory during SQL failure.

## 5. Dashboard/UI findings and proposed changes

### Preserve visual identity and routes

Preserve `Views/Shared/_AdminLayout.cshtml`, sidebar ordering/group concepts, logo, existing cards/tables/modals, typography and navigation workflow. Existing identity is explicit at:
- `Views/Shared/_AdminSidebar.cshtml:61–62`: original SharannOS logo.
- `Views/Shared/_AdminLayout.cshtml:35–36,94`: shared token/shell styles and property switcher.
- `wwwroot/css/sharannos-tokens.css:8–21`: burgundy #590817, gold #C69654 and ivory surfaces.

### Screen/module change plan — data/permission behavior first, no redesign

| Screen / file evidence | Verified issue or behavior | Proposed minimal UI change / approval boundary |
|---|---|---|
| Shared shell/sidebar, _AdminSidebar.cshtml:17–36,108–480 | Role booleans duplicate server policy; feature-gated groups; same privileges represented in several ways | A shared permission/navigation projection retains existing URLs, labels and group order. Render links and action controls from the same evaluator as endpoints. New labels/reordering require approval. |
| Shell _AdminLayout.cshtml:4,9–18,143; sidebar :4,7–9 | Views query legacy DbContext directly; sidebar defaults property 1 | Supply authorized shell view model/service; no global/fallback property or unauthorized data fetched before hiding it. Preserve markup and property selector appearance. |
| Room board, Views/ManageRoom/Index.cshtml:400–404 | Manager sees Edit but controller Edit requires Admin (:199,209) | Resolve policy first: hide/disable unauthorized control under approved existing grant, or separately approve Manager configure access. Do not silently widen endpoint permissions. |
| Dashboard/owner panels, DashboardController.cs:44–112; Views/Dashboard/_RoomInspectionFlyout.cshtml:3,228 | Mode, financial fields and export rights differ; role aliases influence controls | Capability-specific projections and action flags. Approve financial-field visibility and Owner privileges before removing/adding cards or exports. |
| Platform landing, AdminAuthController.cs:117 | SuperAdmin login goes to public /Palace although platform menu exists | Proposed landing /SharannOSSuperAdmin/Index, using the existing page. This changes navigation workflow and requires approval. |
| Tenant/property staff directory, ClientAdmin views and AdminAuth/RegisterView | Two editors have different delegation safeguards | Keep routes; share target/role/scope decision results. Explain unavailable role choices; retain legitimate fields and assignment flows. Any editor consolidation requires approval. |
| Property configuration, Profile/Index.cshtml:8–13; sidebar :413–464 | Broad role checks and separate membership checks | Use resource-aware Configure and assignment flags; show selected organization/property consistently. Property approval/publication state changes are outside this implementation until separately approved. |
| Housekeeping, Views/Housekeeping/Index.cshtml:5–7,559–588 | Existing work/inspect/maintenance controls differ | Preserve task board; expose only appropriate work/approve/inspect buttons through policies and valid task state. |
| Dining/KDS/IRD/menu, sidebar :317–359 | Distinct kitchen, service and menu controls; policy checks in controllers | Preserve separate workspaces. Consistent server/UI flags for status, dispatch, delivery, 86 and price editing; no legacy form bypass. New department read-only menu links require approval. |
| Laundry/Spa/Transport, sidebar :170–309; Views/Transport/Index.cshtml:5–6 | Feature/role/lane-specific sections; Laundry API mismatch | Keep workspaces and lane tabs; align action flags and channel permissions only after approving the final matrix. No grant to another lane through a generic tab URL. |
| Finance/refunds/purchases, sidebar :370–382 | Finance entry is broader than refund authority | Preserve ledger and existing forms; separately gate recording, requesting/retrying/reviewing refunds and exports. No invented approval level or financial threshold. |
| Notifications/attention/property switcher | Authenticated access with scoped/department data | Show authorized property/department context; refresh capability/navigation state on switch; handle removed membership without revealing another property's data. |
| Access denied / login / empty states | Existing cookie redirects and JSON responses differ | Preserve existing contracts where possible; distinguish unauthenticated, forbidden, no assignment, feature disabled, no data and temporary unavailability. Changes to HTTP/redirect contracts require approval. |
| Customer/guest links, room board :412 | Legacy unsigned guest-room link remains | Review safe replacement with owned/customer or approved capability entry. This may change the QR/link workflow and needs approval; do not expose staff operations to Flutter. |

Login destinations currently remain /Dashboard, /ClientAdmin, /Finance, /GuestBookings, /Housekeeping, /FoodOrders/Ird, /FoodOrders/Kds, /GuestServices, /Spa, /Laundry and transport/valet tabs as assigned in `AdminAuthController.cs:115–136`. Preserve them except specifically approved corrections.

## 6. Security priorities and conflicts

**Confirmed** means source-observed, not a reproduced live exploit.

| Priority | Finding and evidence | Required treatment |
|---|---|---|
| P0 / High | TenantContext.cs:50–53,82–105,148–160 falls back to first property without an environment guard | Fail closed before reads, writes, property switching and hub groups |
| P0 / High | PropertySetupController.cs:69–71 accepts effective Admin with no tenant before ownership check | Remove implicit cross-tenant wildcard through an approved scoped replacement/bootstrap plan |
| P0 / High | AdminAuthController.cs:59–65,510–562 lacks the privileged-target checks found in ClientAdminController.cs:404,475 | One delegation/target hierarchy policy for all administration paths |
| P0 / High | FoodOrdersController.cs:354–369 legacy form skips the KDS/delivery policies applied at :251–273 | Same capability/state/resource checks for JSON and form entry points |
| P0 / High | BookingController.cs:817–870 exposes numeric booking confirmation and document link without ownership/capability proof | Shared verified ownership/capability boundary; preserve approved customer confirmation journey |
| P1 / Medium | GuestPortalController.cs:397,455 skips ValidateActiveRoomTokenAsync used elsewhere (:108–129) | Validate every guest-service mutation consistently |
| P1 / Medium | Role changes in AdminAuthController.cs:561–562 and ClientAdminController.cs:441–446,521–526 do not explicitly invalidate sessions; some deactivate paths update stamp | Define/test live permission, deactivation and reconnect behavior across cookies/bearer/hubs |
| P1 / Medium | Property assignment labels and global role aliases overlap; TenantContext does not universally scope capabilities by access role | Per-property authorization source; no automatic role renaming/membership backfill |
| P1 / policy decision | ManagerApiController.cs:10 admits Housekeeping/FrontDesk; ManagerCommandCenterService.cs:96–115,178 includes financial aggregate | Approve field-level reporting entitlement; navigation hiding cannot protect JSON |
| P2 / Low | Manager Edit link mismatch; Laundry role absent from Laundry API; Owner-only absent from staff mobile login whitelist (:42) | Approve channel parity and UI fixes; distinguish intended exclusions from defects |
| Pre-deployment dependency | Startup schema/seeders remain active at Program.cs:371; copied UserSecretsId remains at Dotnetdashboard.csproj:7 | Do not run this copy until separately approved configuration/persistence safeguards; no changes in this review |

The Dormant HotelPermissions constants and current Admin inheritance cannot be treated as an approved modern role matrix. Conversely, replacing them by six renamed roles would silently discard legitimate legacy roles and is not proposed.

## 7. Practical implementation sequence and exact file groups

All steps below are future work requiring approval. No schema/database work is authorized by this report.

1. **Approve the permission/role decisions.** Characterize current routes, status codes, view-models, redirects, actions and legitimate access. Produce an endpoint-action manifest and UI baseline. Confirm enabled modules and all existing role assignments through a later authorized process; no inferred bulk role remap.
2. **Build shared authorization foundation offline.**
   - Extend `Domain/Security/HotelPermissions.cs` into one canonical capability catalog; retain existing names and Dining policy compatibility.
   - Proposed new `Application/Authorization/HotelPermissionRequirement.cs`, `HotelPermissionHandler.cs`, `HotelPermissionEvaluator.cs` and actor/resource context abstractions.
   - Adapt `Program.cs` policy registration; `Domain/Security/HotelRoleAccess.cs`; `Application/Tenancy/TenantContext.cs` and `ITenantContext.cs`.
   - Keep authentication schemes/contracts unchanged initially. Replace broad derived-role behavior only after approved explicit grants cover legitimate access; review `Application/Identity/HotelRoleClaimsTransformation.cs`.
   - Request-scoped evaluation avoids stale long-lived permission caches. Persistence of scoped grants is a separately approved new-database dependency; no pretend live revocation from static claims.
3. **Secure backend action/resource boundaries.**
   - Apply policies to the existing 40 controller surfaces, prioritizing AdminAuth, ClientAdmin, SharannOSSuperAdmin, PropertySetup, FoodOrders and public booking/guest/document paths.
   - Retain routes/DTOs; call the same guarded application services from MVC and customer APIs.
   - Adapt `Controllers/Api/PropertyApiControllerBase.cs`, staff APIs, `Application/Realtime/HotelOperationsHub.cs` and protected services. Use explicit resource scope for background work rather than an implicit HTTP/default tenant.
   - Delegate transaction/audit/session persistence changes to the approved new persistence phase; do not weaken transactional guarantees to fit current stores.
4. **Align shell and UI without redesign.**
   - Proposed `Application/Navigation/StaffNavigationService.cs` and authorized shell/view-model projection, with a capability-aware Razor helper/tag helper if needed.
   - Update data/permission wiring in `Views/Shared/_AdminLayout.cshtml`, `_AdminSidebar.cshtml`, `_ViewImports.cshtml` as required.
   - Update action flags in Dashboard partials; ManageRoom/RoomCategories; ClientAdmin/AdminAuth directory; PropertySetup/Profile; Housekeeping; FoodMenu/FoodOrders/BreakfastRoster; Laundry/Spa/Transport; GuestServices; Finance/Accounts; Automation/Documents; Notifications/OperationalAttention.
   - Reuse existing CSS tokens, assets and HTML structure. Menu visibility is a projection, never an access grant.
5. **Run focused verification only after authorization.**
   - Extend `SharannOS.Tests/HotelRoleAccessTests.cs`, `Stage1RbacSecurityTests.cs`, `StaffDirectoryTests.cs`, `ManagementSecurityAndAssetTests.cs`, `TenantIsolationPass2C3Tests.cs`, `DepartmentNotificationTests.cs`, `RealtimeOperationsTests.cs`.
   - Add effective policy tests for all 20 role names, multi-role combinations, property-specific grants, no memberships, revoked membership, wrong organization/property, superior targets and denied alternate routes.
   - Test actual middleware on equivalent MVC/form/JSON actions; attribute reflection/direct controller invocation alone does not establish enforcement.
   - Add Razor/navigation projection tests for exact URLs and permitted buttons, including Manager Edit, kitchen delivery, refunds, feature flags and property switch.
   - Live SQL, authentication/browser, session revocation and two-instance acceptance remain separately authorized verification. Many existing fixtures create SQLite databases and therefore were not executed here.
6. **Controlled rollout and acceptance.** Review a route/action entitlement diff with the owner; approve unavoidable workflow changes; verify retained visual identity and familiar roles manually. Required cross-frontend cases: Flutter-created booking visible to scoped staff, staff change/cancellation/payment reflected for owning customer, inventory consistent, foreign customer/property denied. SQL/provider acceptance is not implied by offline tests.

**Rollback preparation:** record approved entitlement/route/UI baselines and reversible application changes before implementation; no automatic database/grant rollback or unsafe restoration of confirmed bypasses. No Git work is performed in this review.

## 8. Decisions requiring owner approval

1. **Owner:** keep full hotel administration or separate read/reporting from configuration/staff powers?
2. **ClientAdmin vs TenantAdmin; Admin vs Manager vs PropertyManager:** retain differing semantics or explicitly align them? Keep all names meanwhile.
3. **Accounts vs Finance:** preserve equivalence or separate duties? Which exact refund request/retry/review, credit override and export actions are legitimate? No monetary thresholds invented.
4. **Property-specific roles:** may a staff user be Manager at one property and FrontDesk at another? Proposed evaluator supports it, but persistence/backfill needs separate approval.
5. **Platform support access:** when may SuperAdmin enter tenant operations, and what explicit audit/acting scope is required?
6. **Delegation:** may tenant admins manage peers, create ClientAdmins, or delegate Admin/Owner? Define target rank and per-scope last-admin safety.
7. **Channel parity:** Laundry API, Owner staff-mobile access and Housekeeping/FrontDesk financial metrics.
8. **Navigation/UI corrections:** platform landing, Manager Edit behavior, any new read-only department links, hidden vs disabled actions, financial card/export visibility and safe guest QR/link replacement.
9. **Session/permission revocation guarantee:** immediate request denial vs an explicitly bounded window, including existing websocket connections.
10. **Any publication workflow changes:** new approval/publish/suspend permissions must follow the approved business decision; no lifecycle/schema/route change is made by this RBAC review.
11. **Future persistence/bootstrap isolation:** independent backend secrets, write-free startup, scoped grant storage and mandatory audit semantics belong to separately approved implementation work.

No role removals, renames, grant changes, new screens, menu restructuring or workflow changes are finalized here.

## 9. Verification and limitations

Reviewed role definitions/assignment references, all controller class gates and action authorization searches, registered policies/middleware, tenant/resource helpers, mobile authentication boundaries, relevant filters, sidebar/landing logic, selected action controls, shell data access, brand tokens and focused test source.

No database assignments/custom claims, rendered browser UI, effective runtime configuration or real session behavior were inspected. No build/tests were run. Findings distinguish actual source behavior from the proposed permission model. The permission inventory and UI plan require approval before implementation.

**Completion boundary:** only `docs/RBAC_UI_IMPLEMENTATION_PLAN.md` was created; all application files and data remain unchanged.

