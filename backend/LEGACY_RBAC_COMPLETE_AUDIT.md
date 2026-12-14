# Legacy SharannOS — Complete RBAC Audit

Project: `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS`  
Audit date: 11 December 2026. Scope: legacy source only; no SharannOS V1 inspection.  
Method: static inspection, recursive role/authorization searches, controller/action and test-source review. No application launch, database access, test execution, build or Git operation.

## 1. Executive summary

**Production decision: RBAC needs correction before deployment.** Server-side role gates, selected-property scoping, department checks and protected administration paths exist. They are undermined by fail-open tenant resolution, legacy cross-tenant administrator exceptions, inconsistent role delegation and bypassable guest/department boundaries.

**20 Identity role names are formally defined by the role seeder.** This is not a count of actual database roles or active assignments: neither was queried. Three property-access labels are a separate namespace. Nineteen of the twenty seeded names occur in role checks; `User` has no dedicated protected module found. No additional undefined Identity role name was found in the inspected executable authorization/assignment paths. `Staff` is a membership label/display fallback, not a twenty-first seeded Identity role.

Principal blockers:
- An authenticated staff principal without valid memberships can inherit the first property's scope.
- An effective Admin without a tenant can configure other tenants' properties.
- The legacy staff editor lacks the target-role hierarchy protections present in the tenant editor.
- Public booking confirmation exposes records by numeric ID and links to a bearer document token.
- Legacy food-order and guest-service paths do not enforce the same authorization rules as newer paths.

No exploit, deployed role assignment or live production configuration was verified. Severity below describes source-observed weaknesses and conditional deployment risks, not evidence of a breach.

## 2. Exact role catalog and effective privileges

All twenty literals are hardcoded in `Application/Identity/AdminSeeder.cs:31–60`, created through `RoleManager.RoleExistsAsync/CreateAsync`. They are persisted Identity roles when that seeder runs successfully. Existing additional database roles are unknown.

| # | Exact role | Definition line | Observed purpose / effective role |
|---|---|---|---|
| 1 | `SharannOSSuperAdmin` | AdminSeeder.cs:33 | Platform tenant/property administration; also receives runtime Admin |
| 2 | `ClientAdmin` | AdminSeeder.cs:34 | Tenant staff/property administration; also receives runtime Admin |
| 3 | `TenantAdmin` | AdminSeeder.cs:35 | Parallel tenant-admin gate; also receives runtime Admin |
| 4 | `PropertyManager` | AdminSeeder.cs:36 | Property configuration and operations; receives runtime Manager |
| 5 | `Admin` | AdminSeeder.cs:37 | Legacy hotel administrator; extensive mutations and staff management |
| 6 | `Owner` | AdminSeeder.cs:38 | Owner landing/reporting, but receives full runtime Admin rather than read-only access |
| 7 | `Finance` | AdminSeeder.cs:39 | Financial operations; also receives runtime Accounts |
| 8 | `Manager` | AdminSeeder.cs:40 | Operations/management; not automatically Admin |
| 9 | `FrontDesk` | AdminSeeder.cs:41 | Reservations, stays, front-office and selected financial/department operations |
| 10 | `Housekeeping` | AdminSeeder.cs:42 | Housekeeping and laundry; selected command-center/mobile access |
| 11 | `FnbService` | AdminSeeder.cs:43 | Dining/service and delivery |
| 12 | `KitchenChef` | AdminSeeder.cs:44 | Kitchen/KDS and selected dining operations |
| 13 | `Concierge` | AdminSeeder.cs:45 | Guest services, reservations read/selected actions, spa and mobility |
| 14 | `Maintenance` | AdminSeeder.cs:46 | Maintenance/housekeeping actions with task/status restrictions |
| 15 | `Accounts` | AdminSeeder.cs:47 | Accounts/finance; also receives runtime Finance |
| 16 | `Transport` | AdminSeeder.cs:48 | Transport lane |
| 17 | `Valet` | AdminSeeder.cs:49 | Valet lane |
| 18 | `Laundry` | AdminSeeder.cs:50 | Laundry MVC; not included in Laundry JSON API role list |
| 19 | `Spa` | AdminSeeder.cs:51 | Spa bookings and treatment operations |
| 20 | `User` | AdminSeeder.cs:52 | Seeded legacy fallback name; no dedicated role-gated module identified |

### Role expansion is security-relevant

`Application/Identity/HotelRoleClaimsTransformation.cs:10–24`, registered at `Program.cs:112`:

| Stored role | Extra runtime role claim |
|---|---|
| Owner, ClientAdmin, TenantAdmin, SharannOSSuperAdmin | Admin |
| PropertyManager | Manager |
| Finance | Accounts |
| Accounts | Finance |

The transformer adds a `HotelRoleHierarchy` identity to a cloned principal. It does not change database role assignments. Consequently an Admin-only action also admits Owner and tenant/platform administrators after transformation. Ordinary staff do **not** gain SharannOSSuperAdmin or ClientAdmin through this transformation.

`Domain/Security/HotelRoleAccess.cs:7–50` additionally centralizes management/department, attention, mobility and notification checks. Its management set includes Owner, Manager and PropertyManager, not only Admin.

### Membership labels, redundant names and unresolved role data

- `Domain/Tenancy/TenancyModels.cs:14–19,65–84`: `UserPropertyAccessRole.ClientAdmin`, `PropertyManager`, `Staff`. These are property-access strings, not Identity roles. Role and access label do not automatically synchronize.
- Finance/Accounts are effectively equivalent in current transformed role checks. ClientAdmin/TenantAdmin largely share gates, but only ClientAdmin is tenant-assignable in the examined whitelist. Manager/PropertyManager are not fully equivalent: PropertyManager is explicitly permitted for laundry catalog administration where Manager alone is not.
- Owner is not unused: transformation, login redirect, helpers, attention and tests consume it. Its full Admin inheritance needs business approval.
- User is seeded, but lacks an intended customer authorization model. `AdminAuthController.cs:536–537` chooses User when Role is omitted and then rejects it because User is absent from the assignment whitelist.
- `AdminAuthController.GetPrimaryRole` uses Staff as a display fallback; this does not define an Identity role.
- No role should be deleted or renamed based on this source-only audit. Actual assignments, custom database roles/claims and historical records must be inventoried separately under approval.

## 3. Creation and role assignment mechanisms

| Path | Server-side controls | Important behavior |
|---|---|---|
| AdminSeeder.SeedAsync, AdminSeeder.cs:23–60,65–80,184–186 | Configured bootstrap account; Production disallows startup password reset | Defines all roles; bootstrap user receives Admin, not platform SuperAdmin. Keys: AdminSeed:Email, Name, Password, ResetPasswordOnStartup. No secret values inspected/reproduced. |
| AdminAuth.Register, AdminAuthController.cs:190–246 | Effective Admin; antiforgery; whitelist; server tenant/property scope | 15 assignable roles: Admin, Owner, Manager, FrontDesk, Housekeeping, FnbService, KitchenChef, Concierge, Maintenance, Accounts, Finance, Transport, Valet, Laundry, Spa. No anonymous self-registration here. |
| AdminAuth.RegisterUpdate/RegisterStatus, :510–641 | Effective Admin; scoped target; last literal-Admin/self-deactivation checks | Replaces all target roles with one allowed role. Lacks ClientAdmin editor's privileged-target guard. Last-admin count is global, not per tenant/property; derived Admin roles are not counted. |
| ClientAdmin.CreateStaff/EditStaff/AssignRoles, ClientAdminController.cs:256–538 | SuperAdmin/ClientAdmin/TenantAdmin class gate; tenant checks; whitelist; SuperAdmin-target denial in edit/assignment | 17 tenant-assignable roles at :23–42: PropertyManager, Manager, FrontDesk, Housekeeping, KitchenChef, FnbService, Concierge, Maintenance, Accounts, Transport, Valet, Laundry, Spa, Admin, Owner, Finance, ClientAdmin. No TenantAdmin/SuperAdmin/User assignment. |
| ClientAdmin.SaveMembership/CreateUser, :683–835 | Same-tenant property/user checks, allowed membership labels, privileged-target restrictions | CreateUser maps ClientAdmin access to Identity ClientAdmin, PropertyManager access to Identity Manager, Staff access to FrontDesk. Editing access metadata is not equivalent to changing global Identity roles. |
| PropertySetup.AssignStaff, :948–995 | Configure-property check, same-tenant target, whitelist; extra ClientAdmin access-label restriction | Writes membership only. No automatic department Identity-role change. |
| SharannOSSuperAdmin.CreateClientAdmin/AssignClientAdmin, :323–458 | Platform-role-only controller; property/tenant checks; cannot modify another SuperAdmin target | AssignClientAdmin changes user.TenantId, adds ClientAdmin and a membership; does not remove old memberships. See F06. |
| StartupDataSeeder / SaasAcceptanceDataSeeder | Non-Production guard; demo/QA flags | QA seeder can create a platform SuperAdmin and operational accounts. Shared credential literal exists in source; intentionally not reproduced. Actual seeded accounts unknown. |

Several paths call RoleExists/Create dynamically, but accepted role names are whitelisted. No arbitrary anonymous role-assignment endpoint was identified. Legitimate delegation can still be excessive: Owner derives Admin, and property-level Admin can create another Admin/Owner.

Legacy Register additionally requires a non-null property when tenant context is injected (`AdminAuthController.cs:209`). GetStaffScopeAsync returns null property for platform/tenant administrators (:49–56), so those callers can be denied on this legacy path despite passing its role gate; dedicated tenant creation is a different path.

## 4. Role-to-module access matrix

These tables describe **effective server-side gates**, including runtime aliases; they do not infer rights from sidebar visibility.

- **Allowed**: role grants module entry; normal authentication still applies.
- **Denied**: the examined module role gate does not admit this single role.
- **Conditional**: some actions/read paths are admitted, but mutation permissions, policy, membership, property, status, lane or resource checks differ.
- **Not enforced**: no role boundary, although another authentication/capability boundary may exist.
- **Unclear**: business entitlement or deployment state cannot be established from source.

A Denied cell is not a claim that public guest routes are secured; see section 6. Multiple assigned roles combine privileges. F01/F02 can defeat intended scope checks. Matrices are not a replacement for the action restrictions below.

### Management, inventory and front-office modules

| Role | Platform admin | Tenant staff admin | Property setup | Rooms / inventory | Bookings / stays | Legacy staff admin | Management reports |
|---|---|---|---|---|---|---|---|
| `SharannOSSuperAdmin` | Allowed | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `ClientAdmin` | Denied | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `TenantAdmin` | Denied | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `PropertyManager` | Denied | Denied | Conditional | Conditional | Conditional | Denied | Conditional |
| `Admin` | Denied | Denied | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Owner` | Denied | Denied | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Finance` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Manager` | Denied | Denied | Conditional | Conditional | Conditional | Denied | Conditional |
| `FrontDesk` | Denied | Denied | Denied | Conditional | Conditional | Denied | Conditional |
| `Housekeeping` | Denied | Denied | Denied | Denied | Denied | Denied | Conditional |
| `FnbService` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `KitchenChef` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Concierge` | Denied | Denied | Denied | Denied | Conditional | Denied | Denied |
| `Maintenance` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Accounts` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Transport` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Valet` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Laundry` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `Spa` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |
| `User` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |

### Department and finance modules

| Role | Dining / kitchen | Housekeeping | Laundry MVC | Spa | Guest services / QR staff | Transport / valet | Accounts / finance |
|---|---|---|---|---|---|---|---|
| `SharannOSSuperAdmin` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `ClientAdmin` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `TenantAdmin` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `PropertyManager` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Admin` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Owner` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Finance` | Denied | Denied | Denied | Denied | Denied | Denied | Conditional |
| `Manager` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `FrontDesk` | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional | Conditional |
| `Housekeeping` | Denied | Conditional | Conditional | Denied | Denied | Denied | Denied |
| `FnbService` | Conditional | Denied | Denied | Denied | Denied | Denied | Denied |
| `KitchenChef` | Conditional | Denied | Denied | Denied | Denied | Denied | Denied |
| `Concierge` | Denied | Denied | Denied | Conditional | Conditional | Conditional | Denied |
| `Maintenance` | Denied | Conditional | Denied | Denied | Denied | Denied | Denied |
| `Accounts` | Denied | Denied | Denied | Denied | Denied | Denied | Conditional |
| `Transport` | Denied | Denied | Denied | Denied | Denied | Conditional | Denied |
| `Valet` | Denied | Denied | Denied | Denied | Denied | Conditional | Denied |
| `Laundry` | Denied | Denied | Conditional | Denied | Denied | Denied | Denied |
| `Spa` | Denied | Denied | Denied | Conditional | Denied | Denied | Denied |
| `User` | Denied | Denied | Denied | Denied | Denied | Denied | Denied |

### Cross-cutting entry points

| Module | Role result | Other enforcement |
|---|---|---|
| Public Palace pages, Booking journey | Not enforced for all roles/anonymous visitors | Intended public content/booking; Confirmation has F04. |
| Guest QR portal | Not enforced as Identity RBAC | Guest capability token, room/property/module/residency checks; exceptions F05/F08. |
| Notifications | Not enforced as a role whitelist; any authenticated identity including User | Property filter and department visibility, including all-department notifications; TenantContext fallback remains material. NotificationsController.cs:10,20–30,190–200. |
| Property switcher | Not enforced as a role whitelist; authenticated only | Server-side CanAccessProperty/selection checks, affected by fallback. |
| Operational attention | Conditional for all seeded roles except User; User denied | HotelRoleAccess.CanReadAttention/department checks; management sees all departments. |
| Staff bearer login/API | Conditional for SuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager, FrontDesk, Housekeeping; other single roles denied | Explicit stored-role whitelist, active account/property/membership checks. Owner-only is denied login despite later Admin transformation. |
| Realtime hub | Not enforced as a role whitelist; authenticated only | Property/group registration through TenantContext and department roles; F01 applies. |
| System/tenant configuration | Conditional for platform/tenant/property administrators according to controller | Not all system-wide functions are exposed as APIs; no general role-management console for arbitrary role definitions found. |

### Action-level qualifications that must not be hidden by module-level cells

- **Platform**: SharannOSSuperAdminController has only the platform role; Admin, Owner and Manager do not pass that class gate merely through hierarchy. Tenant administration is separately gated at ClientAdminController.
- **Property settings/media/service catalog**: configuration helpers require matching tenant and an active PropertyManager/ClientAdmin membership, or tenant/platform administration; legacy no-tenant Admin exception bypasses that requirement. Examples PropertySetupController.cs:41–98; ServiceCatalogController.cs:255–280; PropertyBookingEnhancementsController.cs:200; ProfileController.cs:68.
- **Rooms/category writes**: ManageRoom and RoomCategories admit Admin/Manager/FrontDesk for reads, but create/edit/delete/other configuration mutations have Admin-only gates. Manager cannot be described as having full inventory configuration access.
- **Bookings/stays**: Concierge enters GuestBookings, but UpdateStatus and core front-desk mutations require Admin/Manager/FrontDesk. Guest/customer identity ownership is not equivalent to these staff gates.
- **Housekeeping**: InspectTask and maintenance approval require Admin/Manager. Housekeeping/Maintenance can perform specified task/status actions; FrontDesk class entry does not grant those writes. Maintenance clean-state restrictions are checked in controller/service paths.
- **Dining/KDS**: FoodMenu/FoodOrders combine role gates with selected Dining policies. FrontDesk enters FoodOrders but not FoodMenu/KDS. KitchenChef has KDS rights but not Dining.Order.Deliver by default. UpdateStatus bypasses the finer division (F03).
- **Laundry**: operational MVC access includes Laundry, Housekeeping and FrontDesk. SaveItem/ToggleItem require SuperAdmin/ClientAdmin/TenantAdmin/PropertyManager/Admin; plain Manager is excluded. LaundryApiController does not admit Laundry-only despite MVC admission.
- **Spa**: bookings admit Admin/Manager/FrontDesk/Concierge/Spa; treatment start/complete require Admin/Manager/Spa; cancellation/no-show excludes FrontDesk; catalog writes require Admin/Manager. See SpaController.cs:260,404,428,465,496.
- **Mobility**: TransportController.cs:28–40 checks action names against CanAccessMobility; Transport and Valet are distinct lanes. FrontDesk/Concierge/management receive broader lane access. Billing restrictions are separate.
- **Finance/refunds**: FrontDesk enters Finance but is not authorized to request/retry reservation refunds. Those actions require Admin/Manager; refresh admits Finance. Accounts receives Finance by transformation. Accounts purchase/invoice functions are a different controller, gated Admin/Manager/Accounts. See FinanceController.cs:618–648 and ReservationAmendmentFinanceController.cs:13,67,79.
- **Reports**: executive OwnerApi admits effective Admin/Manager; owner portfolio export is restricted further to platform/tenant administration (DashboardController.cs:112). ManagerApi also admits FrontDesk/Housekeeping and returns financial aggregates; F13 flags this entitlement decision.

## 5. Authentication and authorization architecture

### Identity and authentication channels

`Models/ApplicationUsers.cs:5–13` extends IdentityUser with Name, status, optional TenantId and selected property. `Data/ApplicationDbContext.cs` holds Identity and tenant/property records. `Program.cs:90–112` configures EF Identity stores, password requirements, disabled lockout and named staff bearer authentication.

- MVC: AdminAuth.Authenticate checks credentials/status, clears an existing lockout, then calls PasswordSignInAsync with lockoutOnFailure:false (`AdminAuthController.cs:141–180`). Login redirect depends on stored roles; redirects/sidebar do not secure endpoints.
- Cookies: application cookie uses HttpOnly, configured SameSite/Secure behavior and an eight-hour sliding lifetime (`Program.cs:246–267`). No explicit request-by-request live role refresh/status validation found in this application's configuration.
- Mobile: POST `/api/v1/staff/auth/login` uses Identity's named `StaffMobileBearer`, not a Firebase customer JWT implementation. It rejects inactive users and users with TwoFactorEnabled, validates password, stored app roles and active property access (`Controllers/Api/StaffMobileAuthController.cs:24–61`). Token and refresh lifetimes are one hour (`Program.cs:106–110`). Role changes are not re-read by every staff API method.
- StaffMobileApiController uses the named bearer scheme and live active-user/property/membership checks (:190–220). Owner/Manager/Laundry JSON controllers use the default authorization scheme; having a staff bearer token does not automatically authorize all legacy MVC/API surfaces.
- No separate authenticated customer role/account authorization model was found in this legacy catalog. Public booking sessions and guest QR/payment/document tokens are capability mechanisms, not staff Identity accounts. User must not be assumed to mean Customer.

### Policies and custom enforcement

`Program.cs:204–244` registers **10 Dining policies**: Venue.Manage, Menu.Manage, Item.Edit, Price.Edit, Item.86, Kds.Update, Order.Create, Order.Deliver, Breakfast.View, Breakfast.Charge (all prefixed Dining.).

Each accepts effective Admin or an exact Permission claim, then applies policy-specific Manager/department fallbacks. Controller role attributes still apply; a Permission claim does not universally bypass the controller role gate. Claims persisted in the actual database were not inspected.

No application-specific AuthorizationHandler registration/implementation was found. RequireAssertion, IClaimsTransformation, HotelRoleAccess and explicit resource checks do most custom work. `Domain/Security/HotelPermissions.cs:10–50` defines another **12 permissions** for spa/salon/valet/events/corporate/city-ledger/night-audit, but no runtime consumers of that catalog were found. Definitions alone do not enforce access. Do not claim a unified permission system exists.

### Middleware, routing and tenancy

`Program.cs:282,347–366`: MVC registration, authentication before authorization, conventional controllers plus MapControllers, authenticated operations hub. No global fallback authorization policy was found; absence of attributes/body checks leaves public routes public. Health endpoints are mapped without role restrictions. Swagger is Development-only, not a substitute for authorization.

`TenantContext.GetCurrentAsync` uses database memberships and selected property; `CanAccessPropertyAsync` uses allowed IDs; PropertyApiControllerBase uses that context. Many resource queries explicitly include property IDs. This is meaningful protection when scope is valid, but central resolution fails open (F01).

Membership AccessRole **is used** by configuration helpers and some management queries. It is **not a universal per-property capability check** across operational controllers: many combine global Identity role claims with any active membership. Distinguish those paths rather than claiming memberships are unused.

`Data/ApplicationDbContext.cs:208–213` has unique UserId/PropertyId and separate TenantId/PropertyId indexes, with independent restricted FKs to Tenant and Property. These do not by themselves prove that membership.TenantId equals Property.TenantId. No global EF tenant query filter was found. Every resource boundary needs explicit scoping.

Realtime property subscriptions use TenantContext (`Application/Realtime/HotelOperationsHub.cs:34–47`), then department groups. No automatic immediate disconnect/revalidation on role/membership revocation was established.

## 6. Security findings

“Confirmed” means the source path/omission was verified, not that an attack or live database effect was exercised. “Potential” means exploitability or whether the permission is inappropriate depends on configuration, data or business policy.

### F01 — High — Confirmed: tenant scope fails open

**Evidence:** `Application/Tenancy/TenantContext.cs:18–20,50–53,82–105,148–160`; `Controllers/Api/PropertyApiControllerBase.cs:10–24`; `Application/Realtime/HotelOperationsHub.cs:34–47`.

Missing user or no qualifying memberships calls GetDevelopmentDefaultAsync. The helper has **no environment check** and picks the first property (or fabricated tenant/property 1). Membership loss, suspended assignments or an unresolved identity can thus yield another property's scope instead of a denial. Protected controllers still require their roles, so this is not a universal anonymous staff bypass; it is an authenticated authorization/tenant-isolation failure.

**Correction:** no scope for unauthenticated/unresolved/unassigned staff, deny before resource reads, isolate demo behavior behind an explicit Development path that cannot serve real tenant data. Test zero memberships, revoked/inactive memberships, suspended tenants/properties and hub/API scope.

### F02 — High — Confirmed: no-tenant effective Admin is cross-tenant configuration authority

**Evidence:** `Controllers/PropertySetupController.cs:41–98`, especially :69–71; equivalent legacy administrator exceptions in ServiceCatalog/configuration helpers; `Application/Identity/HotelRoleClaimsTransformation.cs:14–15`.

PropertySetup allows effective Admin with null TenantId to configure the requested property before tenant/membership checks. This also covers Owner when transformed to Admin. The role is distinct from platform SuperAdmin, but gains cross-tenant property configuration. Bootstrap Admin has no inherent tenant assignment in AdminSeeder.

**Correction:** explicitly decide the supported bootstrap scope, then remove implicit wildcard behavior from normal hotel roles. Reserve cross-tenant administration for verified platform authority. Do not silently convert existing bootstrap users during remediation.

### F03 — High — Confirmed: legacy food-order action bypasses finer authorization

**Evidence:** `Controllers/FoodOrdersController.cs:18,251–273,354–369`; `Application/Restaurant/RoomServiceWorkflowService.cs:231–300`.

JSON UpdateOrderStatus checks KDS/delivery policies and excludes FrontDesk from its action role list. POST UpdateStatus has only the broader class gate and antiforgery, passes arbitrary status to the same workflow without those policies. FrontDesk can reach it; KitchenChef can request delivery despite lacking default Dining.Order.Deliver. The service checks some workflow conditions/property but takes no principal/permission context and assigns targetStatus. Antiforgery does not supply the missing department permission.

**Correction:** one authorized transition path for both form and JSON actions; enforce allowlisted states and action-specific permissions server-side. Preserve legitimate workflow transitions.

### F04 — High — Confirmed: anonymous numeric booking confirmation / document disclosure

**Evidence:** `Controllers/BookingController.cs:816–870`; `Views/Booking/Confirmation.cshtml:39,98–100`; `Controllers/AutomationController.cs:404–410`.

GET /Booking/Confirmation/{id} loads by numeric booking ID without authenticated customer ownership, booking-session proof or secret capability. It renders guest/booking data and a DocumentSecureToken link. Anonymous document access by an unguessable token is intentional, but this page can disclose that token through an enumerable record ID.

**Correction:** require a booking-bound verified session/capability or customer ownership; document tokens must not be exposed through unprotected numeric lookups. Test unrelated/anonymous access.

### F05 — High — Confirmed: legacy guest writes bypass QR/resident authorization

**Evidence:** `Controllers/GuestController.cs:27,65,76–114,117–169`.

BookRoom accepts a bound GuestBooking using a caller-selected room and availability check, without the newer guest-token boundary. OrderFood accepts a FoodOrder/room and global available menu IDs without verified checked-in resident/room token; it does not derive PropertyId from that room in the inspected construction, and preserves caller-supplied Items while adding reconstructed lines. These public legacy paths do not share GuestPortal's token/property/service constraints. Public booking itself can be legitimate; arbitrary room-service writes and bound persisted entities need explicit security contracts.

**Correction:** retire or protect old entry points consistently; use narrow inputs and authoritative property/item reconstruction. Antiforgery protects against a different threat and is not guest identity.

### F06 — High — Confirmed state inconsistency; cross-tenant impact conditional on data

**Evidence:** `Controllers/SharannOSSuperAdminController.cs:406–452`; `Application/Tenancy/TenantContext.cs:57–80,108`.

AssignClientAdmin changes TenantId and adds membership for a new tenant without deactivating/reconciling existing memberships. TenantContext selects active memberships without requiring membership.TenantId == user.TenantId or Property.TenantId == membership.TenantId. An administrator moved between tenants can retain old property scope on context-based routes. StaffMobile's explicit tenant-admin query is narrower; configuration helpers may also block some requests.

**Correction:** approve transfer semantics, validate membership/tenant/property coherence, and perform reassignment plus old-access disposition transactionally with session invalidation. Do not assume old access is removed by changing TenantId.

### F07 — High — Confirmed missing privileged-target guard in legacy staff editor

**Evidence:** `Controllers/AdminAuthController.cs:49–65,510–562,589–623`; compare `Controllers/ClientAdminController.cs:404,475,566–571`.

Legacy RegisterUpdate/RegisterStatus check target tenant/property but not target role rank. An effective property Admin/Owner can edit/demote or deactivate a higher-scope tenant administrator **if that target shares the accepted tenant/property membership**. RegisterUpdate removes all existing roles; its whitelist does not prevent removing privileged roles. Global last-literal-Admin protection does not protect ClientAdmin/TenantAdmin. No claim that an ordinary FrontDesk user can call these routes.

**Correction:** shared delegation/target hierarchy guard across every account-management route; scope both actor and target authority, prevent peer/superior account takeover/disruption and enforce per-scope final-admin safety atomically.

### F08 — Medium — Confirmed: QR revocation validation missing on two writes

**Evidence:** `Controllers/GuestPortalController.cs:108–129,397–423,455–478`.

RequestLaundry and BookSpaTreatment unprotect a token and require a property-bound active stay/module, but skip ValidateActiveRoomTokenAsync. Unlike food/service/payment/tray paths, they do not enforce the room's current QrKeyVersion/active-room check. A retired QR may continue authorizing these operations while a stay remains active.

**Correction:** common validation boundary before every capability-authorized operation. Test rotated/retired/disabled room tokens for every guest-service write.

### F09 — High potential deployment vulnerability: known default QR signing material

**Evidence:** `Application/GuestPortal/GuestPortalLinkOptions.cs:12`; `Controllers/GuestPortalController.cs:1251–1255`; options binding at `Program.cs:116`.

Durable QR signing has a public source-defined default and fallback rather than failing if an external secret is absent. If deployed without a secure override, signatures do not establish a secret boundary. No effective production secret/configuration was inspected; key material is deliberately not reproduced.

**Correction:** Production validation rejecting default/empty signing material; external secret storage, rotation and token revocation procedure. Verify deployments separately.

### F10 — Medium — Confirmed: roles/status/session revocation are inconsistent

**Evidence:** `Controllers/AdminAuthController.cs:561–562,623`; `Controllers/ClientAdminController.cs:441–446,521–526,566–571`; `Program.cs:106–112,246–267`; `Controllers/Api/StaffMobileApiController.cs:198–220`.

Role edits lack explicit security-stamp refresh/session invalidation. Deactivation does update the stamp in examined paths, but no application-wide immediate active-status/role recheck exists. Staff mobile checks current status/membership but still authorizes stored bearer role claims. Old cookies/tokens and hub connections can outlive role removal until their relevant validation/expiration/reconnection. Do not assume stamp update immediately removes every channel.

**Correction:** define revocation guarantees and implement a shared live authorization/version check appropriate to cookies, bearer and realtime. Preserve authentication contracts while testing demotion/deactivation/removal during active sessions.

### F11 — Medium — Confirmed: role/membership writes are not one atomic governance operation

**Evidence:** `Controllers/AdminAuthController.cs:553–562`; `Controllers/ClientAdminController.cs:332–374,430–446,513–530,798–835`; `Controllers/SharannOSSuperAdminController.cs:420–452`.

Identity updates, role additions/removals and membership saves happen in multiple calls. Several role-write IdentityResults are not checked. Failures can leave partial roles/access or report a success after an unsuccessful role mutation. Final-admin count/check is not an atomic per-scope invariant. Audit calls do not make these separate operations transactional.

**Correction:** checked results, explicit transaction where stores share context, concurrency-safe administrator governance and audit semantics. Test failure after each write and competing role/deactivation operations.

### F12 — Medium — Confirmed: login hardening weaker than sensitive staff access warrants

**Evidence:** `Program.cs:90–102,268–280`; `Controllers/AdminAuthController.cs:141–169,645–650`; mobile login :24–35.

Lockout is effectively disabled globally; MVC login clears existing lockout and uses lockoutOnFailure:false. Named login rate limiting applies to staff mobile, not the MVC Authenticate action. MVC login lacks an action antiforgery attribute/global antiforgery filter, and forgot-password response discloses account existence. This is not a proven authentication bypass, but increases credential attacks/login-CSRF/enumeration exposure.

**Correction:** coordinated login throttling/lockout, secure administrator authentication, generic recovery responses and appropriate CSRF defenses. Do not bypass configured MFA to make mobile sign-in work.

### F13 — Medium potential overexposure: manager API admits Housekeeping

**Evidence:** `Controllers/Api/ManagerApiController.cs:10–31`; `Application/Reporting/ManagerCommandCenterService.cs:96–115,170–178`.

Housekeeping and FrontDesk may retrieve manager command-center data; the service returns outstanding payment/financial aggregates without role-specific redaction. This is confirmed access, but whether each field is forbidden to those roles needs an explicit business entitlement decision. A hidden executive navigation entry is not a safeguard.

**Correction:** approve field-level reporting matrix and narrow endpoint roles or projections accordingly; test direct JSON access.

### F14 — Medium design limitation: global department/admin roles are not property-specific

**Evidence:** `Domain/Tenancy/TenancyModels.cs:65–84`; `Application/Tenancy/TenantContext.cs:57–80`; operational controller role gates; contrast configuration membership checks in PropertySetup :89–95.

An Admin/department role applies across all properties where the user has accepted membership on context-based operational paths. Assigning Staff access at a second property does not universally downgrade that user's global Admin authority there. Configuration helpers do inspect AccessRole, so behavior varies by module.

**Correction:** decide whether multi-property staff can have different responsibilities. If required, resolve capabilities from the current property's membership rather than global role alone. This is not evidence that every assigned-property operation violates the existing business policy.

### F15 — Low / Informational inconsistencies and dormant definitions

- Laundry-only role is allowed by MVC LaundryController.cs:14 but denied by LaundryApiController.cs:10. Owner-only gets Admin privileges on MVC but cannot pass the stored-role mobile login whitelist (:42). These may be intentional channel scope; document or harmonize.
- PropertyManager derives Manager, yet some actions explicitly admit PropertyManager while excluding Manager. Example LaundryController.cs:153,167. Do not consolidate these roles without a behavioral decision.
- User fallback in AdminAuth.RegisterUpdate :536 is rejected by its whitelist; not an escalation, but misleading contract.
- HotelPermissions' twelve constants have no demonstrated enforcement. They must not be advertised as active permissions.
- Legacy Register's null-property constraint conflicts with platform/tenant scopes; use/clarify supported creation path.
- Separate membership FKs do not enforce tenant/property tuple coherence (ApplicationDbContext.cs:208–213); authorized writers currently perform many checks, but malformed historical/imported rows remain an unverified integrity risk.

No Critical exploit was established by this static audit. F09 would be a serious capability forgery risk if its deployment condition holds.

## 7. Existing tests: evidence and limits

Only test **source** was inspected. No tests/builds were run because they can create database fixtures and are unnecessary for a read-only source audit. Existing test declarations are not newly passing results.

| Inspected test source | What it actually demonstrates when executed | What it does not establish |
|---|---|---|
| SharannOS.Tests/Stage1RbacSecurityTests.cs:31–119 | Reflection checks selected controller/action role strings and antiforgery attributes | Complete effective middleware authorization, inherited role transformation, every legacy endpoint or live sessions |
| Stage1RbacSecurityTests.cs:126 onward | SQLite in-memory controller/service scenarios for maintenance/housekeeping restrictions | Deployed SQL state, all routes, revoked memberships |
| HotelRoleAccessTests.cs:22–104 | Role transformation, department helper behavior, selected authorization-service decisions and redirects | Live DB role changes or property-specific privilege reduction |
| StaffDirectoryTests.cs:55,159,219,279,329,389 | Staff scope, catalog seeding, creation and selected self/final-admin/stamp behavior | Superior-target protection, every alternate editor, atomic concurrent governance |
| SaasFoundationTests.cs:109–200 | Selected membership resolution/selection cases | Fail-closed zero-membership behavior in all environments |
| SaasFoundationTests.cs:201–681 | Property-scoped reservations, inventory, guest/service/dining/wellness checks | Universal tenant filtering across all routes |
| TenantIsolationPass2C3Tests.cs:170–766 | Specific documents, automation, QR, accounts, search and category boundaries | Numeric public confirmation protection or every guest token write |
| ManagementSecurityAndAssetTests.cs:173–322 | Configuration/enhancement tenant and manager-membership checks | Uniform enforcement of access labels across operational modules |
| IdentitySeedingTests.cs:74–264 | Bootstrap configuration/reset scenarios | Actual deployed roles/users, password quality or production SuperAdmin provisioning |
| DepartmentNotificationTests.cs; RealtimeOperationsTests.cs; Stage2SpaOperationalTests.cs; Stage3GuestServicesTests.cs; Stage4MobilityTests.cs | Department/service-specific source scenarios reviewed alongside guards | Real persistent sessions, sockets and immediate revocation |

Required focused regressions before approval:
1. HTTP tests exercising actual middleware for each role, transformed aliases, action and authentication channel; do not rely only on direct controller invocation or attribute reflection.
2. Zero/revoked/suspended/wrong-tenant memberships must deny reads, writes, switcher, JSON APIs and hub subscription; no default property.
3. Property Admin/Owner cannot configure other tenants or modify higher-scope administrators; TenantId null must not grant platform authority.
4. Both food-order endpoints have identical transition permissions; FrontDesk/KitchenChef policy-negative cases.
5. Numeric booking/document lookups require proof; wrong customer/capability and foreign property denied.
6. Every guest QR mutation rejects rotated/disabled/mismatched-room tokens.
7. Role demotion/deactivation/membership removal invalidate all relevant active channels within the approved window.
8. Partial role writes roll back; simultaneous final-admin changes cannot orphan a tenant.
9. Per-property role differences, transfer of users between tenants, report field exposure and channel-role compatibility.
10. Production startup rejects insecure QR defaults and demo/QA credential provisioning.

## 8. Recommended corrected legacy RBAC structure

These are recommendations, not implemented changes or a proposal to import SharannOS V1.

1. Keep distinct scopes: **platform** (SharannOSSuperAdmin), **tenant administration** (approved ClientAdmin/TenantAdmin semantics), **property operations** (approved Admin/Manager/PropertyManager semantics), **departments** (existing specialized roles) and **guest capabilities/customer identity** (separate).
2. Preserve persisted role names initially. Establish one authoritative catalog and assignment validator; deprecate overlapping names only after auditing actual assignments and behavior.
3. Make resource authorization fail closed and require a coherent user/tenant/property/membership tuple. No null-tenant wildcard or production demo fallback.
4. Define an explicit delegation hierarchy: actor authority, target rank, allowed roles, property scope, self-protection and per-scope last administrator.
5. Use common policy checks for equivalent MVC/form/JSON operations. Promote only the permission catalog actually enforced; wire dormant permissions deliberately instead of asserting coverage.
6. Decide whether Owner should be read-only financial access or a full administrator. Current implementation is the latter. Decide Finance/Accounts consolidation and whether per-property department roles are required.
7. Keep QR/payment/document bearer capabilities narrow, unguessable, externally keyed, revocable and resource-bound. Do not repurpose staff identities/notifications for customers without a separate design.
8. Persist account/access changes transactionally, check IdentityResults, audit authoritative changes and enforce a documented cross-channel revocation window.

## 9. Prioritized remediation and deployment gate

| Priority | Required work | Acceptance evidence |
|---|---|---|
| P0 | Fix fail-open tenant context and null-tenant administrator wildcard | Negative HTTP/resource/hub tests across environments |
| P0 | Protect public booking/document disclosure and obsolete guest write paths | Anonymous/foreign-booking/capability rejection tests |
| P0 | Unify food-order authorization and privileged-target guards | Direct legacy-form and JSON regression tests |
| P0 before exposure | Verify external QR signing key and no deployed QA/shared credentials | Approved secret/configuration and account audit; no values in report |
| P1 | Resolve transfer/membership tuple integrity and per-property role semantics | Cross-tenant transfer and scoped-role tests |
| P1 | Atomic account/role/membership governance, last-admin safety and live revocation | Failure/concurrency and active-session tests |
| P1 | Login hardening and reporting field entitlements | Throttle/MFA/recovery and role-specific response tests |
| P2 | Clarify aliases, dormant permissions, role-channel mismatches and editor contracts | Documented approved catalog/matrix and regressions |
| Deployment gate | Test actual provider/database constraints and deployed middleware/configuration under separate approval | Live verification results, least-privilege/configuration review and rollback plan |

Do not deploy on the strength of existing screen visibility or attribute tests. No database changes or automatic role cleanup are recommended without first checking current assignments and approving compatibility impacts.

## 10. Inspection record and limitations

Inspected the legacy role seeder, role transformation, department/permission helpers, Identity user and tenancy models, membership mappings, Program authentication/policy/middleware registration; all **40 controller files** were enumerated and their class/action authorization references searched (**137 Authorize/AllowAnonymous attribute references**, counting attribute starts). Inspected sensitive action bodies for tenant resolution, assignment/edit/deactivation, configuration scope, staff mobile, food-order transitions, public booking/guest/QR/document access, notifications/realtime and relevant services. Reviewed sidebar role expressions as UI evidence only, never as authorization.

Supporting source files include:
- Application/Identity/AdminSeeder.cs, HotelRoleClaimsTransformation.cs, StaffMobileAuthentication.cs.
- Application/Tenancy/TenantContext.cs, ITenantContext.cs; Application/Realtime/HotelOperationsHub.cs.
- Domain/Security/HotelRoleAccess.cs, HotelPermissions.cs; Domain/Tenancy/TenancyModels.cs; Models/ApplicationUsers.cs; Data/ApplicationDbContext.cs.
- Data/StartupDataSeeder.cs, SaasAcceptanceDataSeeder.cs (no execution).
- Application/Restaurant/RoomServiceWorkflowService.cs; Application/Reporting/ManagerCommandCenterService.cs and related controller read paths.
- Controllers/Api/PropertyApiControllerBase.cs; Views/Booking/Confirmation.cshtml; Views/Shared/_AdminSidebar.cshtml; tests identified above.

This audit does not establish actual role-row counts, active users, effective local/production User Secrets, custom DB Permission claims, historical data consistency, SQL/SQLite constraint behavior, network deployment, cookie/token runtime behavior or absence of every possible IDOR. No credentials/hashes/tokens were collected or reproduced. Source findings should be tested after approved remediation; unexecuted tests are not passing evidence.

**Change boundary:** only this requested Markdown report was created. No existing application source, configuration, views, tests, seeders, database files or records were changed. No app launch, database connection, migration, seeder, build/test, Git operation or SharannOS V1 access occurred.

## Appendix A — Complete controller gate inventory

Paths are relative to the project root. Lines below identify the start of the class attribute block (or class when none). Role lists are literal declared gates; effective aliases from section 2 also apply. Additional action gates are cumulative, not replacements. Public class entry is not a blanket finding: individual token/policy checks may be intentional.

| Controller / evidence | Declared class gate | Notes |
|---|---|---|
| `Controllers/AccountsController.cs:11` | `Admin,Manager,Accounts` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/AdminAuthController.cs:17` | No class authorization | Mixed: public login/recovery, authenticated profile/logout and role-restricted staff administration. |
| `Controllers/AutomationController.cs:15` | `Admin,Manager,ClientAdmin,SharannOSSuperAdmin` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/BookingController.cs:33` | No class authorization | Public booking flow; numeric Confirmation is F04. |
| `Controllers/BreakfastRosterController.cs:7` | `Admin,Manager,FnbService,FrontDesk` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/ClientAdminController.cs:13` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/DashboardController.cs:14` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Concierge,Housekeeping,Maintenance` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/FinanceController.cs:20` | `Admin,Manager,FrontDesk,Accounts,Finance` | Refund and financial mutation permissions narrower than class entry. |
| `Controllers/FoodMenuController.cs:23` | `Admin,Manager,FnbService,KitchenChef` | Dining policies on selected mutations. |
| `Controllers/FoodOrdersController.cs:17` | `Admin,Manager,FnbService,KitchenChef,FrontDesk` | Selected action roles/policies; legacy UpdateStatus differs. |
| `Controllers/GuestBookingsController.cs:14` | `Admin,Manager,FrontDesk,Concierge` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/GuestController.cs:10` | No class authorization | Public legacy room/booking/food paths; F05. |
| `Controllers/GuestPortalController.cs:34` | No class authorization | Public capability-token operations; staff QR actions require Admin/Manager/FrontDesk; F08/F09. |
| `Controllers/GuestServicesController.cs:19` | `Admin,Manager,FrontDesk,Concierge` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/HousekeepingController.cs:11` | `Admin,Manager,Housekeeping,FrontDesk,Maintenance` | Action-specific role gates and status restrictions. |
| `Controllers/InventoryCalendarController.cs:9` | `Admin,Manager,FrontDesk` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/LaundryController.cs:12` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping,Laundry` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/ManagementController.cs:11` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/ManageRoomController.cs:11` | `Admin,Manager,FrontDesk` | Writes narrower than read access. |
| `Controllers/MinibarController.cs:10` | `Admin,Manager,FrontDesk` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/NotificationsController.cs:10` | Authenticated (no role list) | Authenticated plus property/department filtering. |
| `Controllers/OperationalAttentionController.cs:9` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Owner,Admin,Manager,FrontDesk,Housekeeping,Concierge,KitchenChef,FnbService,Accounts,Finance,Maintenance,Spa,Laundry,Transport,Valet` | Department attention checks; management broad access. |
| `Controllers/PalaceController.cs:5` | No class authorization | Public website content. |
| `Controllers/PaymentWebhookController.cs:18` | No class authorization | Public provider callback; signature verification is separate from Identity RBAC. |
| `Controllers/ProfileController.cs:12` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/PropertyBookingEnhancementsController.cs:12` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/PropertySetupController.cs:25` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Configuration membership checks; no-tenant Admin exception F02. |
| `Controllers/PropertySwitcherController.cs:7` | Authenticated (no role list) | Authenticated plus server property selection. |
| `Controllers/ReservationAmendmentFinanceController.cs:11` | `Admin,Manager,Accounts,Finance` | Financial actions narrowed; Accounts/Finance aliases matter. |
| `Controllers/RoomCategoriesController.cs:9` | `Admin,Manager,FrontDesk` | Writes Admin-only. |
| `Controllers/RoomServiceController.cs:14` | `Admin,Manager,FrontDesk` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/ServiceCatalogController.cs:21` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Configuration membership checks; no-tenant legacy administrator behavior. |
| `Controllers/SharannOSSuperAdminController.cs:11` | `SharannOSSuperAdmin` | Platform role only. |
| `Controllers/SpaController.cs:17` | `Admin,Manager,FrontDesk,Concierge,Spa` | Booking/treatment/catalog/cancel permissions differ. |
| `Controllers/TransportController.cs:15` | `Admin,Manager,FrontDesk,Concierge,Transport,Valet` | Server action-filter lane check; billing permissions differ. |
| `Controllers/Api/LaundryApiController.cs:6` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping` | Laundry-only role omitted; property scope via base resolver. |
| `Controllers/Api/ManagerApiController.cs:6` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping` | Includes FrontDesk/Housekeeping financial aggregates; entitlement review F13. |
| `Controllers/Api/OwnerApiController.cs:6` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager` | Property/resource checks and action-specific restrictions must also be satisfied. |
| `Controllers/Api/StaffMobileApiController.cs:12` | `SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping` | Explicit StaffMobileBearer scheme and live active-user/property checks. |
| `Controllers/Api/StaffMobileAuthController.cs:13` | No class authorization | Anonymous, rate-limited login with explicit account/role/property validation. |

