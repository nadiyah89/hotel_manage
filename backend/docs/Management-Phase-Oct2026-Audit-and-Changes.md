# SharannOS — Management Module Audit, Fixes & Cleanup (Oct 2026)

**Repository:** `E:\Projects\HotelBooking`
**Scope of this pass:** Management module — audit, verified defect fixes, safe cleanup.
**Baseline:** `dotnet build Dotnetdashboard.csproj` → 0 warnings / 0 errors; `dotnet test SharannOS.Tests` → **571 passed / 0 failed**.
**After this pass:** build → 0 warnings / 0 errors; tests → **576 passed / 0 failed** (5 new tests).

> Honest status: this pass fixed verified defects and performed safe cleanup. A full visual
> redesign of all eight Management screens was **not** completed in this pass; see §10 Outstanding.
> Browser QA could not be executed (see §8) — the user's running app instance locked `bin/` and did
> not answer local HTTP requests, so no post-change browser verification is claimed.

---

## 1. Management screen audit

| # | Screen | Canonical route | Purpose (verified) | Authoritative source | Changes in this pass |
|---|--------|-----------------|--------------------|----------------------|----------------------|
| A | **Management Overview** | `GET /Management/Index` | Management-level config/readiness hub for the selected tenant+property. Real readiness counts, setup flow, blocker discovery. | `PropertyReadinessEvaluator`, `CompanyProfiles`, `Room`, `RoomCategories`, `PropertyServiceCatalogItems`, `PropertyBookingEnhancements`, `UserPropertyAccesses` | **Blockers are now actionable** — each blocker links to `PropertySetup/Index?propertyId=…&step=<ActionStep>`. Previously they were dead text and capped at 4. |
| B | **Client Admin** | `GET /ClientAdmin/Index` | Tenant/portfolio administration: users, memberships, property allocation, status. | `AspNetUsers` (tenant-scoped), `UserPropertyAccesses`, `HotelAuditLogs` (real creation timestamps) | Audited. Selectors use `.sh-role-pill` (flex, `position:static`, `gap`) — **no text/checkbox overlap**. No source change required. |
| C | **Property Settings** | `GET/POST /Profile/Index`, `POST /Profile/UpdateModules` | Ongoing settings for an existing property: identity, address, legal/tax, branding, policies, capability toggles. | `CompanyProfiles`, `PropertyFeatureSettings` | Audited — single authoritative editor; not duplicated from the wizard. No change required. |
| D | **Booking Enhancements** | `GET /PropertyBookingEnhancements/*` | Optional guest-bookable add-ons with pricing model, commitment, visibility, fulfilment handoff. | `PropertyBookingEnhancements` via `PropertyBookingEnhancementService` | **Cross-tenant IDOR fixed** (see §5). Behaviour (save/toggle) preserved. |
| E | **Service Catalog** | `GET /ServiceCatalog/Index` | Authoritative operational service definitions (SLA, escalation, availability, guest visibility, chargeability). | `PropertyServiceCatalogItems` via `IPropertyServiceCatalogService` | Audited. Already validates property scope on every action. No change required. |
| F | **Property Setup** | `GET /PropertySetup/Index?propertyId=&step=` | 13-stage onboarding/activation wizard with server-side readiness gating. | `HotelProperty`, `CompanyProfile`, `PropertyFeatureSettings`, `Room`, `RoomCategory`, `DiningVenues`, `Spa…`, `PropertyReadinessEvaluator` | Audited. `CanUserConfigurePropertyAsync` gates every GET/POST; `ActivateProperty` refuses while mandatory blockers exist. Sharann flagship lock intact. |
| G | **Staff Directory** | `GET /AdminAuth/RegisterView` | Single-hotel staff roster + staff profile/actions. | `AspNetUsers`, `AspNetUserRoles`, `UserPropertyAccesses` | Audited. Retained; boundary vs. Client Admin documented (§5). |
| H | **Owner Intelligence** | `GET /Dashboard/Index?view=owner` | Executive BI (ADR/RevPAR/occupancy/receivables/dept yields) from the authoritative reporting service. | `OwnerDashboardService` read model | Audited. Owner view is restricted server-side to Admin/Manager-tier roles. No change required. |

---

## 2. Design improvements

- **Management Overview blockers** now render an inline **“Resolve →”** action per blocker
  (`.mgmt-readiness-link`), converting a passive warning list into a navigable remediation list.
  New CSS is additive and namespaced (`.mgmt-readiness-row`, `.mgmt-readiness-link`) — no second
  stylesheet, no override of existing tokens.
- Verified the shared Management design system (`wwwroot/css/sharannos-management.css`) already
  provides consistent headers, stat cards, panels, tables, badges and controls, and that the
  role/property pill grid aligns checkboxes without overlap.
- Confirmed no “svgSpa” text-icon defect remains — Spa uses a proper inline SVG in the sidebar.

*(A broader visual-consistency sweep across all eight screens remains outstanding — §10.)*

---

## 3. Routing audit

All sidebar destinations were parsed from `Views/Shared/_AdminSidebar.cshtml` and checked against
real controller actions.

- **31 unique `asp-controller`/`asp-action` pairs — 0 missing controllers, 0 missing actions.**
- Management group order preserved: Management Overview → Client Admin → Property Settings →
  Booking Enhancements → Service Catalog → Property Setup → Staff Directory → Owner Intelligence.
- One canonical route per screen; existing legacy routes preserved (`PropertyBookingEnhancements`
  keeps `""`, `Index`; `ServiceCatalog` keeps `ServiceCatalog` and `ServiceCatalog/Index`).
- Sign-out remains a separate `AdminAuth/Logout` action, not mixed into normal navigation.

---

## 4. RBAC matrix (server-side evidence)

| Role | Management Overview | Client Admin | Property Settings | Booking Enhancements | Service Catalog | Property Setup | Staff Directory | Owner Intelligence |
|------|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|
| SharannOSSuperAdmin | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| ClientAdmin / TenantAdmin | ✔ (own tenant) | ✔ (own tenant) | ✔ (own tenant) | ✔ (own tenant) | ✔ (own tenant) | ✔ (own tenant) | ✔ | ✔ |
| PropertyManager / Manager | ✔ (member props) | ✖ | ✔ (member props) | ✔ (member props) | ✔ (member props) | ✔ (member props) | ✔ | ✔ |
| Admin | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| Operational roles (FrontDesk/Housekeeping/…) | ✖ | ✖ | ✖ | ✖ | ✖ | ✖ | ✖ | ✖ |

Defence-in-depth verified:

- Every Management controller carries a class-level `[Authorize(Roles = …)]`.
- Property/target ids supplied via query/form are **never** trusted on their own — each Management
  controller re-derives authorized scope (`ServiceCatalog`, `PropertySetup`) or now does
  (`PropertyBookingEnhancements`, after this fix).
- Mutations carry `[ValidateAntiForgeryToken]`.
- Access-denied redirects to the branded page (`/AdminAuth/AccessDenied?returnUrl=…`).
- **New regression tests prove**: a Manager of Tenant B passing Tenant A's `propertyId` gets
  `Forbid` (Index and Save), while its own property is allowed.

---

## 5. Defect being fixed — cross-tenant IDOR in Booking Enhancements

**Finding (High).** `PropertyBookingEnhancementsController` accepted an arbitrary `propertyId` from
the query string / form and returned it directly (`GetCurrentPropertyIdAsync`), with **no**
tenant/property authorization check. A `PropertyManager` of Tenant B could call
`/PropertyBookingEnhancements/Index?propertyId=<Tenant A property>` (and `Edit`/`Save`/`Toggle`) to
read or overwrite another tenant's booking configuration.

**Fix.** Introduced `ResolveAuthorizedPropertyAsync(...)` in the controller mirroring the established
`ServiceCatalog`/`PropertySetup` pattern:

- SuperAdmin → any property.
- ClientAdmin/TenantAdmin → only properties in their own tenant.
- Admin → only `PermittedPropertyIds` / current property (platform admin honoured).
- Manager/PropertyManager → only active `UserPropertyAccesses` for that property.

Applied to `Index`, `Edit`, `Save`, and `Toggle`; unauthorized requests return `Forbid()`.

**Other defects fixed / verified in this pass**

| ID | Severity | Issue | Resolution |
|----|----------|-------|------------|
| D1 | High | Cross-tenant IDOR in Booking Enhancements | Fixed + 3 regression tests |
| D2 | Medium | Access Denied screen referenced `~/images/logo.png`, which does not exist (broken brand image) | Repointed to `/uploads/brand/sharannos-logo-transparent.png` (verified on disk) + test |
| D3 | Low | Management Overview blockers were dead text | Now link to the fixing wizard step + test |

---

## 6. Duplication audit (retained vs. consolidated)

Reviewed, and **intentionally retained** because each pair serves a different scope/permission
boundary — no consolidation performed (to avoid breaking workflows or creating a second source of truth):

- **Property Settings (`/Profile`) vs Property Setup (`/PropertySetup`)** — ongoing editor vs. initial
  commissioning wizard. *Different lifecycle stages; both kept.*
- **Client Admin (`/ClientAdmin`) vs Staff Directory (`/AdminAuth/RegisterView`)** — tenant/portfolio
  governance vs. single-hotel staff discovery/actions. *Different scope; both kept.*
  **Proposed boundary (documented, not yet enforced in UI):** Client Admin owns tenant-wide user
  membership/allocation; Staff Directory owns per-property staff details and shift actions.
- **Booking Enhancements vs Service Catalog** — guest-facing sellable add-ons vs. operational service
  definitions. *Different data models (`PropertyBookingEnhancements` vs `PropertyServiceCatalogItems`);
  kept separate.*

No duplicate screen was found to write the same fields through different services.

---

## 7. File cleanup report

**Classification method:** for each candidate, checked Razor views/layouts/partials, CSS, JS,
`Program.cs`, DI, routing, configuration, tests, `.csproj` build inclusion, and `git ls-files` — not
a text search alone.

### Confirmed safe to remove (removed)

All 15 files were **tracked QA screenshot artifacts** with **zero references** anywhere in source
(only inside generated `bin/`/`obj/` static-web-assets manifests). Verified with a repo-wide search
excluding build output; no view/CSS/JS/doc/controller references. Removal is recorded in git and
fully reversible.

| Path | Reason |
|------|--------|
| `wwwroot/review_screenshots/1_exterior_arrival_desktop.png` … `9_reduced_motion_instant.png` (9 files) | Immersive-entrance QA captures; shipped publicly under `wwwroot`; unreferenced |
| `wwwroot/images/qa_add_room_modal.png`, `qa_bulk_add_modal.png`, `qa_category_gallery_6slots.png`, `qa_physical_rooms_workspace.png`, `qa_room_categories_main.png` (5 files) | Room-category QA captures; shipped publicly; unreferenced |

### Investigated and intentionally RETAINED

| Path | Why kept |
|------|----------|
| `wwwroot/admin-assets/**` (~43 MB, 3 472 files incl. `demo/*.php`, `demo/data/*.json`) | **Referenced** by `_AdminLayout.cshtml`, `_GuestLayout.cshtml`, `_LoginLayout.cshtml`, `service-worker.js`. Not removed. *(Recommend a future scoped review of the unused `demo/` sub-folder only.)* |
| `wwwroot/Template/Welcome.cshtml`, `SendResePasstLink.cshtml` | **Referenced** from `AdminAuthController` (email templates). |
| `Migrations_old/**` (incl. its own `ApplicationDbContextModelSnapshot.cs`) | Old EF migration set. Excluded from build via `<Compile Remove="Migrations_old\**">`, but per policy *never remove an EF migration because it looks old*. Retained. |
| `App_Data/hotelbooking.db` | Live user data store. Never touched. |
| `hotel.db` (0 bytes, repo root) | Unreferenced and empty, but at repo root; retained pending user confirmation. |
| `wwwroot/images/hotel/**`, `uploads/**` | Brand/hero assets; retained. |

---

## 8. Testing

Commands (the user's running app pinned `bin\Debug\net8.0\*.dll`, so outputs were redirected to a
repo-internal dir that preserves the `..\..\..\..` depth the path-based tests expect):

```
dotnet build Dotnetdashboard.csproj --no-restore /p:UseSharedCompilation=false
dotnet test  SharannOS.Tests/SharannOS.Tests.csproj --no-restore /p:UseSharedCompilation=false
```

| Check | Result |
|-------|--------|
| Build (0 errors / 0 new warnings) | **PASS** |
| Test suite (571 baseline + 5 new) | **PASS — 576/576** |
| New: `BookingEnhancements_ForgedCrossTenantPropertyId_IsForbidden` | **PASS** |
| New: `BookingEnhancements_OwnProperty_IsAllowed` | **PASS** |
| New: `BookingEnhancements_ForgedSave_ToForeignProperty_IsForbidden` | **PASS** |
| New: `AccessDeniedView_ReferencesAnExistingBrandLogo` | **PASS** |
| New: `ManagementOverview_Blockers_LinkToPropertySetupStep` | **PASS** |
| Browser QA / responsive viewports | **BLOCKED** — user's app instance locked `bin\`; local HTTP requests timed out. No post-change browser verification performed. |
| Multi-tenant isolation | **PASS** (unit-level, new tests) |

---

## 9. Changed files

| File | Change | Reason |
|------|--------|--------|
| `Controllers/PropertyBookingEnhancementsController.cs` | Modified | Fix cross-tenant IDOR; enforce property scope on all actions |
| `Views/AdminAuth/AccessDenied.cshtml` | Modified | Repoint broken logo to an existing asset |
| `Views/Management/Index.cshtml` | Modified | Make readiness blockers actionable (link to Property Setup step) |
| `SharannOS.Tests/ManagementSecurityAndAssetTests.cs` | Added | Regression tests for the three fixes |
| `wwwroot/review_screenshots/*.png` (9) | Deleted | Unused QA screenshots |
| `wwwroot/images/qa_*.png` (5) | Deleted | Unused QA screenshots |

No database, migration, `Program.cs`, `App_Data`, or business-rule files were modified.

---

## 10. Outstanding items

1. **Full eight-screen visual redesign** (consistent headers/gutters/typography, form/table/empty-state
   polish, responsive QA at 390→1920 px) — **NOT STARTED** in this pass.
2. **Browser QA + responsive verification** — **BLOCKED** by the running app instance; must be run
   after a restart.
3. **Client Admin ↔ Staff Directory boundary** — documented, not yet enforced in the UI.
4. **`wwwroot/admin-assets/demo/**`** — likely unused template demo PHP/JSON assets; needs a focused
   reference check before any removal (retained for now).
5. **Enforce authorization edge cases end-to-end** (forged POSTs, cross-tenant ids for every
   Management action) at integration/browser level, beyond the unit coverage added here.

### Cross-module scan (report-only, per phase scope)

A sweep for the same “untrusted `propertyId`” pattern across all controllers found:

- **Operational modules** (`Housekeeping`, `Finance`, `RoomService`, `FoodOrders`, `Spa`, `Transport`,
  `Laundry`, `GuestServices`, `ManageRoom`, `RoomCategories`, `Accounts`, `Automation`,
  `OperationalAttention`, `Notifications`) — scope by the request’s tenant context / membership, not by
  an arbitrary `propertyId`. No equivalent IDOR found; **not modified** in this phase (correct scope).
- **`ClientAdmin` / `SharannOSSuperAdmin`** — each mutation re-validates tenant/property ownership
  (`targetUser.TenantId != tenantId → Forbid`, cross-tenant property assignment rejected). OK.
- **`BookingController`** (`/Booking`, `/Booking/Rooms`) — the **public guest booking** surface; it
  resolves any *Active* property by design (one public booking page per hotel). Reviewed, expected
  behaviour — not an isolation defect.
- Recommended for a dedicated security test pass in the next phase: forged-POST/cross-tenant-ID
  integration tests for the operational controllers listed above.
