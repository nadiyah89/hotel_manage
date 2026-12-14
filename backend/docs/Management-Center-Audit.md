# SharannOS — Management Center Complete Audit & Responsibility Map

**Audit Date:** October 2026  
**Application Architecture:** ASP.NET Core MVC (.NET 8), Entity Framework Core, ASP.NET Core Identity, Multi-Tenant Hotel Operating System  
**Document Status:** Complete Phase 1 & 2 Authoritative Audit  

---

## 1. Existing Screens, Routes, Controllers & Responsibilities
## 1. Authoritative Audit Matrix (Phase 1)

| Screen | Business purpose | Actual data source | Existing actions | Role/property scope | UX problems | Duplicate responsibilities | Required changes |
|---|---|---|---|---|---|---|---|
| **Management Overview** (`/Management/Index`) | Single-pane-of-glass executive readiness, blocker discovery, and navigation hub for hotel operations. | `CompanyProfiles`, `Room`, `RoomCategories`, `PropertyServiceCatalogItems`, `PropertyBookingEnhancements`, `UserPropertyAccesses`, `AspNetUsers`, `PropertyReadinessEvaluator`. | `GET /Management/Index` (aggregates readiness, flows, and accessible properties). | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; scoped to accessible properties of caller's tenant. | Previously had bloated hero cards; now compact, but child screens had divergent visual styles. | None (strictly read-only aggregator). | Unify luxury design tokens, ensure compact proportions, and provide 1-click navigation to all disciplines. |
| **Property Settings** (`/Profile/Index`) | Authoritative ongoing master profile, legal tax credentials, physical location, brand logo, stay policies, and 24 operational capability switches. | `CompanyProfiles` (identity, address, GSTIN, PAN, website) and `PropertyFeatureSettings` (24 operational toggles). | `GET /Profile/Index`, `POST /Profile/Index` (saves profile & module toggles), `POST /Profile/UpdateModules` (AJAX module config). | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; scoped to active property. | Capability switches previously only saved via modal; unsaved change warnings needed on complex forms. | Initial onboarding in `PropertySetup/Index` duplicates identity/tax fields. | Preserve `Profile/Index` as single authoritative ongoing editor; enforce consistent validation and feedback. |
| **Booking Enhancements** (`/PropertyBookingEnhancements/Index`) | Optional guest-bookable extras (early check-in, champagne, airport pickup) sold during booking flow with pricing and commitment models. | `PropertyBookingEnhancement` table. | `GET /PropertyBookingEnhancements/Index`, `GET /PropertyBookingEnhancements/Edit`, `POST /PropertyBookingEnhancements/Save`, `POST /PropertyBookingEnhancements/Toggle`. | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; scoped to active property. | Generic Bootstrap tables without luxury header; missing search/category filters; breadcrumbs previously pointed to Dashboard. | Risk of confusing booking add-ons with operational service catalog items. | Apply unified luxury management header and cards, add search/category filter, clear badges for Pricing Model / Commitment (Guaranteed vs Request) / Department handoff, and maintain clean separation from Service Catalog. |
| **Service Catalog** (`/ServiceCatalog/Index`) | Authoritative catalog of on-premise operational services across hotel departments (Housekeeping, F&B, IRD, Spa, Laundry, Concierge), SLAs, escalation timers, and chargeability. | `PropertyServiceCatalogItems` table. | `GET /ServiceCatalog/Index`, `POST /ServiceCatalog/Update`, `POST /ServiceCatalog/Toggle`, `POST /ServiceCatalog/ResetDefault`. | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; scoped to active property. | Generic Bootstrap styling; readiness warnings container could overflow on small viewports; service edit modal needed luxury styling. | Risk of overlapping with booking add-ons or live operational task queues. | Apply unified luxury header and tokens, ensure clear readiness advisories when required department is disabled, add department filter pills, preserve SLA and escalation controls. |
| **Property Setup Wizard** (`/PropertySetup/Index`) | Guided 12-stage initial commissioning workflow for new hotel properties (Identity -> Legal -> Brand -> Policies -> Categories -> Rooms -> Modules -> Venues -> Spa -> Finance -> Staff -> Activation). | `HotelProperty`, `CompanyProfile`, `PropertyFeatureSettings`, `Room`, `RoomCategory`, `DiningVenues`, `SpaRooms`, `PropertyReadinessEvaluator`. | `GET /PropertySetup/Index`, 12 stage-specific POST actions (`SaveIdentity`, `SaveLegalTax`, `SaveBranding`, `SaveStayPolicies`, `CreateRoomCategory`, `CreateRoom`, `BulkCreateRooms`, `ToggleRoomStatus`, `SaveModules`, `CreateDiningVenue`, `CreateSpaRoom`, `CreateSpaTherapist`, `SaveFinance`, `AssignStaff`, `ActivateProperty`). | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; scoped to permitted properties. | Oversized dark gradient banner (`linear-gradient(135deg, #1e2638 0%, #0f1422 100%)`) inconsistent with light luxury theme; 12-step navigation scrolls horizontally on mobile. | Duplicates fields from `Profile/Index`. | Clarify that `PropertySetup` is strictly for initial onboarding/activation checklist; align header with light luxury design tokens; ensure stepper handles responsive viewports without clipped controls. |
| **Staff Directory** (`/AdminAuth/RegisterView`) & **Client Admin** (`/ClientAdmin/Index`) | Single-hotel staff roster and operational shift duties (`RegisterView`); multi-hotel tenant workforce portfolio, property allocation matrix, and user status (`ClientAdmin`). | `AspNetUsers`, `AspNetUserRoles`, `UserPropertyAccesses`, `HotelAuditLogs`. | `GET /AdminAuth/RegisterView`, `GET /AdminAuth/StaffProfile`, `POST /AdminAuth/Register`, `POST /AdminAuth/RegisterUpdate`, `POST /AdminAuth/RegisterStatus`, `GET /ClientAdmin/Index`, `POST /ClientAdmin/CreateUser`, `POST /ClientAdmin/AssignProperty`, `POST /ClientAdmin/ToggleStatus`. | `RegisterView`: `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`; `ClientAdmin`: `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, Admin`. Scoped to current tenant/property. | `ClientAdmin/Index` had giant 56px hero typography (`clamp(34px, 4vw, 56px)`), oversized 38px metric numbers, bloated padding; previously used fake `DateTime.UtcNow` for registration date (fixed with real audit logs/memberships). | Both screens display staff members; boundary must be clear: `RegisterView` is the single-property hotel roster, `ClientAdmin` is the tenant portfolio and property allocation matrix. | Redesign `ClientAdmin/Index` to use the unified luxury management styling (1.35rem header, compact stats, clear coverage matrix); remove giant clamp font; verify lockout and assignment protection. |
| **Platform Admin** (`/SharannOSSuperAdmin/Index`) | Platform-level multi-tenant SaaS governance, tenant organization provisioning, property counts, and tenant suspension/activation controls. | `Tenants`, `HotelProperties`, `AspNetUsers` (with TenantId). | `GET /SharannOSSuperAdmin/Index`, `GET /SharannOSSuperAdmin/Details`, `POST /SharannOSSuperAdmin/CreateTenant`, `POST /SharannOSSuperAdmin/ToggleTenantStatus`, `POST /SharannOSSuperAdmin/AssignPropertyAdmin`. | `SharannOSSuperAdmin` exclusively. Platform-wide scope. | Generic Bootstrap panels; needs unified light luxury management design system, clean table typography, and status indicators. | None (platform-only governance). | Apply unified luxury styling, clear tenant status badges, secure tenant activation/suspension modals. |
| **Owner Intelligence** (`/Dashboard?view=owner`) | Executive decision-support BI for hotel owners: RevPAR, ADR, occupancy, net revenue, receivables, departmental yields. | Read model computed by `OwnerDashboardService` from Folio and Reservation ledgers. | `GET /Dashboard?view=owner&propertyId={id}&period={today|mtd|ytd}`. | `SharannOSSuperAdmin, ClientAdmin, TenantAdmin, PropertyManager, Admin, Manager`. Scoped to active property. | Previously blocked SuperAdmin and ClientAdmin at controller level (now resolved). | None (financial BI). | Ensure seamless navigation to and from Management Center; maintain strict read-only financial integrity. |

---

## 2. Existing CRUD Operations & Real Working Actions

### A. Management Overview (`ManagementController.cs`)
* `GET /Management/Index`: Computes dynamic readiness scores, reads accessible properties for caller, evaluates 13 setup checks, calculates service coverage, and delivers structured navigation items. (Read-only aggregator).

### B. Property Settings (`ProfileController.cs`)
* `GET /Profile/Index`: Reads authoritative `CompanyProfile` and `PropertyFeatureSettings` for current property.
* `POST /Profile/Index`: Updates `CompanyProfile` (Hotel Name, Address, City, State, Pincode, Phone, Email, Website, GSTIN, PAN, RegdNo, LogoPath).
* `POST /Profile/UpdateModules`: Updates 24 operational capability switches in `PropertyFeatureSettings`.

### C. Booking Enhancements (`PropertyBookingEnhancementsController.cs`)
* `GET /PropertyBookingEnhancements/Index`: Lists all configured booking extras for target property.
* `GET /PropertyBookingEnhancements/Edit?id={id}&propertyId={pid}`: Form to create or edit an enhancement.
* `POST /PropertyBookingEnhancements/Save`: Creates or updates enhancement in `PropertyBookingEnhancement` table.
* `POST /PropertyBookingEnhancements/Toggle`: Enables or disables enhancement status.

### D. Service Catalog (`ServiceCatalogController.cs`)
* `GET /ServiceCatalog/Index`: Lists operational department services, readiness warnings, and SLA configs.
* `POST /ServiceCatalog/Update`: Updates service name, description, SLA minutes, escalation minutes, escalation role, and operating hours.
* `POST /ServiceCatalog/Toggle`: Toggles service availability (`IsEnabled`).
* `POST /ServiceCatalog/ResetDefault`: Restores 17+ baseline default service definitions from platform template.

### E. Property Setup (`PropertySetupController.cs`)
* `GET /PropertySetup/Index?propertyId={id}&step={s}`: 13-stage wizard view with draft data.
* `POST /PropertySetup/SaveIdentity`: Saves Hotel Name, Property Code, Address, City, Timezone, Currency.
* `POST /PropertySetup/SaveLegalTax`: Saves RegdNo, PAN, GSTIN.
* `POST /PropertySetup/SaveBranding`: Uploads and sets hotel logo and tagline.
* `POST /PropertySetup/SaveStayPolicies`: Sets check-in/check-out times, pet policy, smoking rules.
* `POST /PropertySetup/CreateRoomCategory`: Adds room category tier (e.g. Deluxe, Suite).
* `POST /PropertySetup/CreateRoom`: Adds individual room with floor, category, and rate.
* `POST /PropertySetup/BulkCreateRooms`: Generates multiple rooms across floors in one batch.
* `POST /PropertySetup/ToggleRoomStatus`: Toggles room operational status.
* `POST /PropertySetup/SaveModules`: Sets active feature flags.
* `POST /PropertySetup/CreateDiningVenue`: Adds restaurant, IRD, or bar dining venue.
* `POST /PropertySetup/CreateSpaRoom`: Adds spa treatment room.
* `POST /PropertySetup/CreateSpaTherapist`: Adds therapist record.
* `POST /PropertySetup/SaveFinance`: Configures invoice prefix and cash settlement mode.
* `POST /PropertySetup/AssignStaff`: Grants hotel access to registered user.
* `POST /PropertySetup/ActivateProperty`: Verifies 13 readiness checks and transitions property status to `Active`.

### F. Staff Directory (`AdminAuthController.cs`)
* `GET /AdminAuth/RegisterView`: Staff directory table with 5 KPIs, search, and filters.
* `GET /AdminAuth/StaffProfile?id={id}`: Returns staff details with active housekeeping tasks and IRD orders.
* `POST /AdminAuth/Register`: Creates new staff user account with assigned role.
* `POST /AdminAuth/RegisterUpdate`: Edits staff member name, email, phone, and role.
* `POST /AdminAuth/RegisterStatus`: Activates or suspends staff account (with anti-self-lockout guard).

### G. Client Admin (`ClientAdminController.cs`)
* `GET /ClientAdmin/Index`: Multi-hotel portfolio overview for tenant.
* `POST /ClientAdmin/CreateUser`: Creates tenant-level staff account.
* `POST /ClientAdmin/AssignProperty`: Links staff account to hotel property with role.
* `POST /ClientAdmin/ToggleStatus`: Toggles tenant user active status.

### H. Owner Intelligence (`DashboardController.cs`)
* `GET /Dashboard?view=owner&propertyId={id}&period={today|mtd|ytd}`: Calculates RevPAR, ADR, Occupancy percentage, Net Revenue, Receivables, and departmental yields via `OwnerDashboardService`.

### I. Platform Admin (`SharannOSSuperAdminController.cs`)
* `GET /SharannOSSuperAdmin/Index`: Tenant list, property counts, and tenant administration.
* `POST /SharannOSSuperAdmin/CreateTenant`: Provisions new hotel chain / tenant group.
* `POST /SharannOSSuperAdmin/ToggleTenantStatus`: Activates or suspends tenant.

---

## 3. Current Roles, Policies, Permissions & Property/Tenant Restrictions

### Role Taxonomy:
1. `SharannOSSuperAdmin`: Platform owner with universal cross-tenant access.
2. `ClientAdmin` / `TenantAdmin`: Tenant-level executive managing multiple properties within the tenant.
3. `PropertyManager` / `Manager`: General Manager or Operations Manager for assigned properties.
4. `Admin`: Hotel system administrator for current property.
5. Department Roles: `FrontDesk`, `Housekeeping`, `FnbService`, `KitchenChef`, `Concierge`, `Maintenance`, `Accounts`, `Transport`, `Valet`, `Laundry`, `Spa`, `User`.

### Tenant Isolation Architecture:
* `ITenantContext`: Injected per-request service resolving caller's `TenantId`, active `PropertyId`, and `PermittedPropertyIds`.
* Cross-Tenant Boundary: All database queries must filter by `TenantId` or `PropertyId` associated with caller's permitted scope.

---

## 4. Discovered Defects, Duplications & Boundary Gaps

### Defect 1: Capability Toggles Not Saved from Property Settings (`ProfileController.cs`)
* **Finding:** In `Views/Profile/Index.cshtml`, 24 capability switches (`EnableValetParking`, `EnableSpaModule`, etc.) are placed inside `<form id="shProfileForm" asp-action="Index">`. But `ProfileController.Index` only accepts `CompanyProfile model` and never saves `PropertyFeatureSettings`. Furthermore, `ProfileController.UpdateModules` was locked down with `[Authorize(Roles = "Admin")]`, rejecting `ClientAdmin`, `PropertyManager`, and `Manager`.
* **Fix:** Enable `ProfileController.Index` to accept and save both `CompanyProfile` and the 24 `PropertyFeatureSettings` switches in a single transaction, and update `UpdateModules` authorization to include all management roles.

### Defect 2: Role Authorization Inconsistencies on Staff Directory & Owner Intelligence
* **Finding:** 
  1. `AdminAuthController.RegisterView` and `StaffProfile` were decorated with `[Authorize(Roles = "Admin,Manager")]`, blocking `SharannOSSuperAdmin`, `ClientAdmin`, `TenantAdmin`, and `PropertyManager`.
  2. `AdminAuthController.Register` and `RegisterUpdate` were decorated with `[Authorize(Roles = "Admin")]`, blocking `PropertyManager` and `ClientAdmin`.
  3. `DashboardController` was decorated with `[Authorize(Roles = "Admin,Manager,FrontDesk,Concierge,Housekeeping,Maintenance")]`, missing `SharannOSSuperAdmin`, `ClientAdmin`, `TenantAdmin`, and `PropertyManager`.
* **Fix:** Align role authorization across all Management controllers to:
  `[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager")]`.

### Defect 3: Navigation Sidebar Inconsistencies (`_AdminSidebar.cshtml`)
* **Finding:**
  1. `Client Admin` sidebar link had `@if (isClientAdmin || isAdmin)`, omitting `isSuperAdmin`.
  2. `Owner Intelligence` sidebar link had `@if (isAdmin || isManager)`, omitting `isSuperAdmin`, `isClientAdmin`, and `PropertyManager`.
  3. Breadcrumbs in `PropertyBookingEnhancements/Edit.cshtml` pointed to `/Dashboard` instead of `/Management` or `/PropertyBookingEnhancements`.
* **Fix:** Harmonize sidebar role checks and breadcrumb hierarchies.

### Defect 4: Duplication Across Sections
* **Finding:**
  - Property onboarding wizard (`/PropertySetup`) was repeating fields from Property Settings (`/Profile`) and Service Catalog (`/ServiceCatalog`).
  - Client Admin (`/ClientAdmin`) had duplicate staff directory tables that overlapped with Staff Directory (`/AdminAuth/RegisterView`).
* **Fix:** Enforce strict single sources of truth:
  - `Profile/Index` is the authoritative ongoing editor for property settings and 24 capability toggles.
  - `PropertySetup/Index` is strictly the initial commissioning wizard.
  - `ClientAdmin/Index` is strictly multi-hotel portfolio oversight and property manager assignment.
  - `AdminAuth/RegisterView` is the authoritative single-hotel staff directory.

---

## 5. Prioritized Implementation Plan

1. **Gate A: Fix RBAC & Authorization Inconsistencies**:
   - Update `ProfileController.cs` (`UpdateModules` roles).
   - Update `AdminAuthController.cs` (`RegisterView`, `Register`, `RegisterUpdate`, `RegisterStatus`, `StaffProfile` roles).
   - Update `DashboardController.cs` (class-level and owner view roles).
   - Update `_AdminSidebar.cshtml` navigation visibility.
2. **Gate B: Fix Property Settings Capability Toggles Persistence**:
   - Ensure `ProfileController.Index` saves both `CompanyProfile` and `PropertyFeatureSettings`.
3. **Gate C: Refine Module Breadcrumbs & Navigation**:
   - Fix breadcrumbs in `PropertyBookingEnhancements/Edit.cshtml` and `Views/Shared/_AdminSidebar.cshtml`.
4. **Gate D: Polish Management UI Shell**:
   - Ensure compact executive proportions, zero bloated cards, consistent typography, and responsive behavior across 390px, 768px, 1024px, 1366px, and 1920px viewports.
5. **Gate E: Automated Test Suite & Browser Verification**:
   - Run complete test suite (566+ tests).
   - Verify all viewports in live browser.
