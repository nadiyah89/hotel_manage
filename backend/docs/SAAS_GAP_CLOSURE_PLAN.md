# SHARANNOS — SaaS GAP CLOSURE PLAN

## 1. Overview & Strategy

This document outlines the structured, prioritized roadmap for advancing SharannOS from an operational multi-tenant core to a fully autonomous, commercial-grade enterprise SaaS platform.

### Principles:
1. **Zero Disruption to Hotel Operations:** Never break existing night audit, folio ledger, GST computation, or front-desk workflows.
2. **Minimal Surface Area Changes:** Favor surgical enhancements over speculative rewrites.
3. **Evidence-Based Acceptance:** Every task must be backed by automated unit and integration tests.

---

## 2. Immediate Remediation Completed (Phase 0 / Audit Phase)

The following gaps were identified during the audit and immediately remediated with regression tests in `SharannOS.Tests/TenantIsolationPass2C3Tests.cs`:

1. **GAP-01: Payment Webhook Unconfigured Gateway Bypass (P1 — High)**
   - *Fixed in:* `Controllers/PaymentWebhookController.cs`
   - *Verification:* `PaymentWebhook_WhenGatewayUnconfigured_RejectsWithServiceUnavailable` (Passed).
2. **GAP-02: Company Profile Fallback Cross-Property Data Leak (P1 — High)**
   - *Fixed in:* `Controllers/ProfileController.cs`
   - *Verification:* `ProfileController_WhenPropertyHasNoProfile_DoesNotLeakFlagshipProfile` (Passed).
3. **GAP-03: Mobility Desk Valet Revenue Cross-Property Metric Leak (P2 — Medium)**
   - *Fixed in:* `Controllers/TransportController.cs`
   - *Verification:* `TransportController_ValetRevenueToday_OnlyAggregatesCurrentProperty` (Passed).
4. **GAP-04: Room Management Legacy QR Reference (P2 — Medium)**
   - *Fixed in:* `Views/ManageRoom/View.cshtml`
   - *Verification:* Pointed to secure HMAC-SHA256 token endpoint `/GuestPortal/RoomQr`.

---

## 3. Phased Roadmap for Future Implementation

### Phase A — Security, Isolation & Tenant Boundary Hardening
- **Objective:** Eliminate any residual cross-tenant query vulnerabilities and establish strict automated negative test boundaries.
- **Tasks:**
  - **Task A.1:** Add global automated negative security tests verifying that direct manipulation of entity IDs in POST/PUT payloads across all controllers yields HTTP 403 or 404.
  - **Task A.2:** Strengthen API route constraints to explicitly bind `{propertyId}` and validate claims before controller entry.
- **Risk:** Very Low.
- **Effort Estimate:** 2–3 Days.

### Phase B — Tenant & Property Onboarding Automation
- **Objective:** Enable frictionless self-serve onboarding for new hospitality clients.
- **Tasks:**
  - **Task B.1:** Automated property provisioning pipeline that seeds default operational rule sets, standard room categories, and mandatory Indian tax profiles upon tenant registration.
  - **Task B.2:** Self-serve domain and sub-domain routing (e.g. `tenantname.sharannos.com` or custom domains) with automatic SSL termination via Caddy / Cloudflare.
- **Risk:** Low.
- **Effort Estimate:** 4–5 Days.

### Phase C — Subscription, Plans and Commercial Entitlements
- **Objective:** Introduce commercial SaaS monetization, plan tiers, and usage-based billing.
- **Tasks:**
  - **Task C.1:** Schema Definition:
    - `SubscriptionPlan`: Plan code, name, max properties, max rooms, module inclusions (Spa, Valet, KDS, Advanced Analytics).
    - `TenantSubscription`: TenantId, PlanId, Status (Active, Trial, Suspended, Cancelled), BillingInterval, NextRenewalDate.
    - `SubscriptionUsageRecord`: Active room count, staff seat count.
  - **Task C.2:** Enforcement Middleware / Action Filter:
    - Verify tenant subscription status is `Active` or in `GracePeriod`.
    - Enforce room count limits when creating new rooms in `ManageRoomController`.
    - Enforce property limits when creating new properties in `ClientAdminController`.
  - **Task C.3:** Subscription Billing Integration:
    - Recurring payment mandate via Cashfree Subscriptions or Razorpay.
- **Risk:** Medium (requires careful handling of grace periods to avoid locking out operating hotels).
- **Effort Estimate:** 8–10 Days.

### Phase D — Integration Reliability & Outbox Hardening
- **Objective:** Ensure external failures (WhatsApp, SMS, Payment Webhooks) have zero impact on front-desk performance.
- **Tasks:**
  - **Task D.1:** Dedicated background worker (`IHostedService`) for asynchronous processing of `WhatsAppOutboxMessage` and `NotificationRecord` with exponential backoff and jitter.
  - **Task D.2:** Dead-letter queue (DLQ) dashboard in `ClientAdmin` for inspecting and replaying failed webhook deliveries or SMS notices.
- **Risk:** Low.
- **Effort Estimate:** 3–4 Days.

### Phase E — Production Operations & Database Unification
- **Objective:** Unify EF Core migrations with `DatabaseSchemaUpgrader` and formalize backup/restore runbooks.
- **Tasks:**
  - **Task E.1:** Generate a unified baseline EF Core migration representing the complete enterprise schema to allow `dotnet ef database update` for fresh production deployments without relying solely on runtime upgrader.
  - **Task E.2:** Automated nightly database snapshot script and verification restore drill for SQL Server.
- **Risk:** Low to Medium (requires testing on disposable test databases).
- **Effort Estimate:** 3–4 Days.

### Phase F — Product Polish & Mobile PWA Enhancements
- **Objective:** Elevate guest and staff UX across iOS and Android mobile touchpoints.
- **Tasks:**
  - **Task F.1:** Enhanced PWA offline capability for housekeeping turnover checklist during network drops.
  - **Task F.2:** Fast biometric login (WebAuthn / Passkeys) for staff tablets at front desk and valet kiosk.
- **Risk:** Low.
- **Effort Estimate:** 4–5 Days.
