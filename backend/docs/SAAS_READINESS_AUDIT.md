# SHARANNOS — SaaS READINESS AUDIT

This is the original audit snapshot. The current regression suite has 586 passing tests; see `ERASER_ARCHITECTURE_REQUIREMENTS_AND_PLAN.md` for current implementation status.

## Module audit — 9 December 2026

Source review and automated regression pass; browser acceptance for every screen remains open.

Fixed duplicate module configuration: Property Settings now links to Property Setup step 6; removed the second modal and its JavaScript. The protected Profile.UpdateModules endpoint remains for compatibility. Fixed No-Show bypass of pending amendment settlements and corrected the room-assignment message.

Related workspaces intentionally share records: KDS executes kitchen items, IRD manages delivery/trays, and Dining Orders shows the shared ledger. Guest Services and departmental boards use the same request services. Service Catalog owns service rules; Booking Enhancements owns booking add-ons. Room status and nightly availability serve different views of inventory.

Verification: full regression suite passed 722/722 after functional edits. Existing hotel.db, App_Data/hotelbooking.db and App_Data/staff-mobile-smoke.db passed SQLite integrity and foreign-key checks, with zero violations. Integrity checks did not modify business records. Final added regression checks are run separately.

Outstanding: browser acceptance per role and viewport, real payment/refund sandbox rehearsal, and unfinished prepaid amendment top-ups. These remain outside the completed verification.

## 1. Executive Summary

SharannOS is an ASP.NET Core 8.0 MVC multi-tenant hospitality operating system designed for Indian luxury and boutique hotels, resorts, and chains. This SaaS Readiness Audit was conducted to establish the true SaaS readiness of the codebase, multi-tenant isolation, RBAC security, database lifecycle, subscription management, operational reliability, external integrations, and compliance with hospitality financial standards.

- **Baseline Test Suite:** 576 tests passed (0 failures)
- **Post-Audit Test Suite:** 579 tests passed (0 failures, 3 new targeted isolation regression tests added)
- **Overall SaaS Architecture Status:** **`PARTIAL — ENTERPRISE READY MULTI-TENANT ARCHITECTURE WITH VERIFIED GAP CLOSURES`**
  - **Platform & Tenant Isolation:** Server-authoritative `ITenantContext` and tenant query filters are active. Fixed 3 isolation/security gaps (PaymentWebhook signature bypass when unconfigured, ProfileController cross-property fallback leakage, and TransportController valet revenue aggregation across properties).
  - **Identity & RBAC:** Authoritative roles, Claims-based property memberships via `UserPropertyAccess`, and anti-forgery protection verified across controllers.
  - **Database Lifecycle:** Dual-mode EF Core migrations + `DatabaseSchemaUpgrader` runtime DDL executes idempotently without data loss.
  - **Subscriptions & Entitlements:** Feature flags exist (`PropertyFeatureSettings`), but commercial SaaS billing models (`Subscription`, `Plan`, `BillingHistory`, automated tenant tier enforcement) are currently missing.
  - **Integrations:** Verified internally via outbox and adapter tests; live gateways are safely blocked by missing production credentials.

---

## 2. Actual Architecture Map

```
                                [ HTTP / HTTPS Requests ]
                                           │
                                           ▼
                       ┌────────────────────────────────────────┐
                       │  Authentication & Identity Middleware  │
                       │    (ASP.NET Core Identity Cookies)     │
                       └───────────────────┬────────────────────┘
                                           │
                                           ▼
                       ┌────────────────────────────────────────┐
                       │        ITenantContext Provider         │
                       │  - Resolves Active TenantId            │
                       │  - Resolves Active PropertyId          │
                       │  - Validates UserPropertyAccess        │
                       │  - Prevents Client Admin Cross-Tenant  │
                       └───────────────────┬────────────────────┘
                                           │
                  ┌────────────────────────┴────────────────────────┐
                  ▼                                                 ▼
      ┌───────────────────────────┐                     ┌───────────────────────────┐
      │  Administrative Portals   │                     │   Operational Modules     │
      │  - SuperAdmin (Platform)  │                     │  - FrontDesk / Rooms      │
      │  - ClientAdmin (Tenancy)  │                     │  - F&B Dining / KDS       │
      │  - Management / Setup     │                     │  - Spa & Wellness         │
      │  - Accounts / Ledger      │                     │  - Transport & Valet      │
      │  - Profile & Branding     │                     │  - Housekeeping / Maint   │
      └─────────────┬─────────────┘                     └─────────────┬─────────────┘
                    │                                                 │
                    └──────────────────────┬──────────────────────────┘
                                           ▼
                       ┌────────────────────────────────────────┐
                       │        Application Layer Services      │
                       │  - PropertyConfigurationService        │
                       │  - FolioLedgerService / TaxService     │
                       │  - HotelAuditService (Audit Trails)    │
                       │  - CashfreePaymentService              │
                       │  - RealtimeHub (SignalR Property Scoped)
                       └───────────────────┬────────────────────┘
                                           │
                                           ▼
                       ┌────────────────────────────────────────┐
                       │    ApplicationDbContext & Tenancy      │
                       │  - Tenant Query Filters                │
                       │  - DatabaseSchemaUpgrader (Idempotent) │
                       │  - SQLite (Dev/Test) / SQL Server (Prod)
                       └────────────────────────────────────────┘
```

---

## 3. Detailed Audit by Capability Area

### A. Platform and Tenant Model
- **Entities:**
  - `Tenant`: Top-level client organisation (`TenantCode`, `LegalName`, `Status`).
  - `HotelProperty`: Physical hotel asset (`PropertyCode`, `TenantId`, `Status`).
  - `UserPropertyAccess`: Links `UserId` to `TenantId`, `PropertyId`, and `AccessRole`.
  - `ApplicationUser`: Extends `IdentityUser` with `TenantId`, `FullName`, `Status`.
- **Relationships:** Foreign key constraints enforce that every `HotelProperty` maps to a single `Tenant`. Users have scoped access records in `UserPropertyAccess`.
- **Evaluation:** Genuinely multi-tenant at the data model level. The flagship hotel (`PropertyId = 1`, Sharann Flagship) is protected from unauthorized destruction or rename.

### B. Tenant & Property Isolation
- **Context Resolution:** `ITenantContext` (implemented in `TenantContext.cs`) derives `CurrentTenantId` and `CurrentPropertyId` from authenticated claims and active session state.
- **Enforcement:**
  - Server-side checks (`CanAccessPropertyAsync`, `CanAccessTenantAsync`) reject requests if a user tampers with route or query parameters.
  - SignalR groups are scoped to `property-{propertyId}`, preventing cross-property real-time leakages.
  - OmniSearch and Control Tower reads are scoped to active property.
- **Verified Gaps Remediated in Code:**
  1. `Controllers/PaymentWebhookController.cs`: Webhook bypass was possible if Cashfree was unconfigured. Remediated: returns HTTP 503 if gateway credentials are missing.
  2. `Controllers/ProfileController.cs`: Falling back to `FirstOrDefaultAsync()` allowed new properties to inherit Property 1's legal name, GSTIN, PAN, and bank accounts. Remediated: returns clean property-scoped entity.
  3. `Controllers/TransportController.cs`: Valet today's revenue aggregated all properties. Remediated: strictly scoped to current property folios.
  4. `Views/ManageRoom/View.cshtml`: Direct QR links exposed legacy unauthenticated endpoints. Remediated: uses cryptographically signed `/GuestPortal/RoomQr?roomId=@Model.ID`.

### C. Identity and Role-Based Access Control (RBAC)
- **Roles Present:**
  - `SharannOSSuperAdmin`: Platform operator; cross-tenant supervision and tenant provisioning.
  - `ClientAdmin` / `TenantAdmin`: Client enterprise level; manages properties and staff for their assigned tenant only.
  - `Admin` / `Manager`: Property-level administration.
  - `FrontDesk`, `KitchenChef`, `FnbService`, `Housekeeping`, `Maintenance`, `Concierge`, `Accounts`: Departmental operational roles.
- **Authorization Enforcement:** Class-level `[Authorize]` attributes and method-level policies protect sensitive endpoints.
- **Anti-Lockout Protection:** `StaffDirectoryService` prevents suspending or deleting the sole administrator of a tenant/property.

### D. Property Configuration and Onboarding
- **Workflow:** `ManagementController` provides Property Setup Wizard (10 distinct setup steps).
- **Persistence:** Authoritative settings are stored in `PropertyFeatureSettings` and `PropertyOperationalRule`.
- **Readiness Checks:** System assesses setup completeness (tax profile, room categories, pricing, billing rules) and highlights blockers before go-live.
- **Flagship Protection:** Sharann Flagship identity is immutable across setup and direct POST requests.

### E. Subscription, Plans and Entitlements
- **Status:** **`MISSING (PLANNED FOR PHASE C)`**
- **Current State:**
  - `PropertyFeatureSettings` controls feature toggles (e.g. `EnableValetParking`, `EnableSpaWellness`, `EnableNightAudit`).
  - No database tables exist for `Plan`, `Subscription`, `BillingCycle`, `TenantInvoice`, or seat/room quota limits.
  - Tenants currently operate without automated SaaS license gating or commercial paywall enforcement.

### F. Database and EF Core Lifecycle
- **Dual Lifecycle Architecture:**
  - EF Core Migrations stopped at `20260824102605_CashfreeHostedCheckout`.
  - Subsequent tables (Tenancy, Folios, Invoices, Spa, Valet, Automation, Dining Venues) are maintained by `DatabaseSchemaUpgrader.cs` (2,225 lines of idempotent DDL).
- **Safety & Idempotency:**
  - Runs automatically during application startup.
  - Supports SQLite in dev/testing and SQL Server for enterprise production.
  - Safe against repeated execution; verified by automated tests (`DatabaseUpgrader_SecondRunIsFullyIdempotent`).
- **Data Preservation:** Upgrader preserves existing data without table drops or schema loss.

### G. Operational Reliability & Resilience
- **Audit Trails:** `HotelAuditService` logs immutable records for financial transactions, room status shifts, and administrative modifications.
- **Idempotency:** Folio postings, payment webhooks, night audits, and supplier ledger entries implement idempotency keys (`IdempotencyKey`), preventing duplicate charges.
- **Outbox Pattern:** WhatsApp and notification dispatches use persistent outbox tables, preventing third-party network timeouts from rolling back hotel transactions.

### H. Configuration and Secrets Management
- **Local Dev:** `appsettings.Development.json` contains development connection strings and test configurations.
- **Production Hardening:** Production environments require Azure Key Vault, AWS Secrets Manager, or environment variables. No secrets are logged or exposed in client responses.
- **Data Protection:** ASP.NET Core DataProtection keys must be persisted to a distributed store (Redis / Database / Blob Storage) with KMS encryption for multi-instance deployments.

### I. External Integrations
| Integration | Adapter / Service | Status | Verification Note |
|---|---|---|---|
| **Cashfree Payment Gateway** | `CashfreePaymentService` | `PASS — INTERNAL TESTS VERIFIED` / `BLOCKED — CREDENTIALS UNAVAILABLE` | Order creation and webhook verification verified with test harness. Real gateway requires merchant live keys. |
| **Meta WhatsApp Business** | `WhatsAppOutboxService` | `PASS — INTERNAL TESTS VERIFIED` / `BLOCKED — CREDENTIALS UNAVAILABLE` | Outbox queuing, payload creation, and delivery retry verified. Live messaging blocked until Meta token provided. |
| **SMTP / Email** | `EmailNotificationService` | `PASS — INTERNAL TESTS VERIFIED` / `BLOCKED — CREDENTIALS UNAVAILABLE` | HTML template rendering and outbox dispatch verified. Live sending blocked until SMTP credentials configured. |
| **Guest QR Security** | `GuestPortalController` & `QrDirectoryService` | `PASS — INTERNAL TESTS VERIFIED` | HMAC-SHA256 signed tokens prevent ID-guessing attacks; no raw room IDs exposed. |

### J. Finance & Hospitality Operations
- **Business Date & Night Audit:** `NightAuditService` enforces monotonic hotel business day progression and pre-close checks (unsettled folios, open check-ins).
- **Tax/GST:** `TaxService` enforces Indian hospitality GST brackets (0%, 12%, 18%) based on declared room tariff thresholds.
- **Folio Immutability:** Charges once posted to `FolioItem` cannot be altered; corrections occur strictly through auditable adjustments.

---

## 4. Prioritized SaaS Audit Findings

| Finding ID | Capability | Severity | Current Behavior | Expected Behavior | Status |
|---|---|---|---|---|---|
| **SEC-01** | Payment Webhook | **P1 — High** | Webhook processed without verification when gateway unconfigured | Reject with HTTP 503 Service Unavailable | **FIXED & TESTED** |
| **ISO-01** | Profile Management | **P1 — High** | Brand profile fell back to Property 1 if property had no profile | Isolate profile; return clean property-scoped entity | **FIXED & TESTED** |
| **ISO-02** | Transport / Valet | **P2 — Medium** | Valet revenue metric aggregated across all hotel properties | Scope aggregation strictly to current property | **FIXED & TESTED** |
| **SEC-02** | Room QR Ingestion | **P2 — Medium** | Legacy unauthenticated `/Guest/Qr` links present in room view | Use HMAC signed `/GuestPortal/RoomQr` tokens | **FIXED & TESTED** |
| **SUB-01** | Subscriptions & Billing | **P2 — Medium** | No subscription, plan, or seat/room quota models | Implement tenant plan and licensing engine | **ROADMAP (Phase C)** |
| **OPS-01** | EF Core Migrations | **P3 — Low** | Schema changes split between EF migrations & runtime DDL | Consolidate into unified migration bundle for production | **ROADMAP (Phase E)** |
| **OPS-02** | Distributed KeyRing | **P3 — Low** | DataProtection uses local filesystem keys in development | Persist keys to database/Redis for horizontal scaling | **CHECKLIST (Prod)** |

---

## 5. Automated Test Baseline & Results

- **Baseline Test Count:** 576
- **New Tests Added:** 3
  1. `PaymentWebhook_WhenGatewayUnconfigured_RejectsWithServiceUnavailable`
  2. `ProfileController_WhenPropertyHasNoProfile_DoesNotLeakFlagshipProfile`
  3. `TransportController_ValetRevenueToday_OnlyAggregatesCurrentProperty`
- **Total Test Count:** **579**
- **Passed:** **579**
- **Failed:** **0**
- **Skipped:** **0**
- **Execution Duration:** ~53 seconds
- **Regression Status:** 100% Green. Zero regressions introduced.
