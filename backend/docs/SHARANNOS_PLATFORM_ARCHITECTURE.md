# SharannOS Platform Architecture & Ecosystem Blueprint

> **Status**: Authoritative Product Architecture Directive  
> **Target Horizon**: Multi-Product Unified Hotel Operating System  
> **Core Principle**: PRESERVE FIRST, IMPROVE SECOND — Single Authoritative Backend Domain.

---

## 1. Executive Summary & Ecosystem Vision

SharannOS is evolving from a single-property web dashboard into a comprehensive, multi-channel **Hotel Operating System Platform**. 

The platform powers six interconnected products through a single, authoritative ASP.NET Core backend:

```
                                  ┌──────────────────────────────────────────────────┐
                                  │               SHARANNOS PLATFORM                 │
                                  │           Authoritative Domain Core              │
                                  └────────────────────────┬─────────────────────────┘
                                                           │
        ┌───────────────────┬──────────────────────────────┼──────────────────────────────┬───────────────────┐
        │                   │                              │                              │                   │
        ▼                   ▼                              ▼                              ▼                   ▼
┌──────────────┐    ┌──────────────┐              ┌──────────────────┐           ┌──────────────┐    ┌─────────────────┐
│ OWNER MOBILE │    │  OPERATIONS  │              │   PUBLIC HOTEL   │           │ EXISTING WEB │    │  FUTURE GUEST   │
│ APPLICATION  │    │  MANAGER APP │              │     WEBSITE      │           │    ADMIN     │    │ DIGITAL SERVICES│
│ (Executive   │    │  (Department │              │ (Direct Booking, │           │ (Transition  │    │ (In-Stay Mobile/│
│ Intelligence)│    │  Workflow)   │              │  Guest Facing)   │           │  Dashboard)  │    │  Web Concierge) │
└──────────────┘    └──────────────┘              └──────────────────┘           └──────────────┘    └─────────────────┘
```

### The Cardinal Architecture Law
**Under no circumstances shall business logic, room availability math, tax calculation, folio aggregation, checkout validation, or housekeeping state machines be duplicated across mobile, web, or third-party surfaces.** 
Every client application is an authenticated presentation layer consuming precalculated ViewModels and capability flags from the SharannOS Core Platform.

---

## 2. Product Ecosystem Breakdown

### Product 1: Owner Mobile Application
* **Audience**: Hotel Owners, Managing Directors, Asset Managers, Group CEOs.
* **Persona**: Read-heavy executive intelligence, portfolio performance, KPI tracking, and threshold approval triggers.
* **Key Capabilities**:
  * Real-time Occupancy, RevPAR, ADR, and Daily/Monthly Revenue breakdown.
  * Operational alerts (VIP arrivals, open guest complaints, maintenance spikes, negative balance warnings).
  * Historical trend analysis and multi-property comparison.
  * Explicit approval workflows (e.g. major refunds, credit adjustments, out-of-order blocks).

### Product 2: Hotel Operations / Manager Mobile Application
* **Audience**: General Managers, Duty Managers, Front Desk, Housekeeping, Restaurant/F&B, Maintenance, Concierge, Laundry, Finance.
* **Persona**: High-velocity operational execution on mobile and tablet devices.
* **Design Rule**: A single unified mobile application binary. The server determines role-based viewports and permissions. A housekeeper sees room cleaning tasks; a front desk agent sees arrivals and folios; a GM sees operational command metrics.
* **Key Capabilities**:
  * Fast Check-in / Check-out with capability validation.
  * Live Room Board and floor-by-floor cleaning status transitions.
  * Room service and F&B order posting with duplicate-prevention idempotency.
  * Instant guest service requests dispatch and SLA tracking.

### Product 3: Public Hotel Website
* **Audience**: Prospective guests, corporate bookers, travel planners.
* **Persona**: High-conversion visual booking experience.
* **Integration Rule**: Direct bookings MUST invoke the authoritative `RoomAvailabilityService` and reservation pipelines. No separate pricing or availability calculation is permitted in the CMS or frontend JavaScript.

### Product 4: Existing Web Admin / Operations Interface
* **Audience**: Back-office staff, accounting, audit, night audit, system administrators.
* **Role**: Preserved during transition to maintain business continuity without operational disruption.
* **Integration Rule**: Existing Razor pages continue to share the exact same underlying Application Services (`FolioLedgerService`, `CheckInService`, `CheckOutService`, `TaxService`, `BillingService`).

### Product 5: Checked-In Guest Digital Services
* **Audience**: Resident in-house guests with an active verified stay.
* **Persona**: Self-service room concierge via QR code, PWA, or guest app.
* **Key Capabilities**:
  * In-room dining / room service ordering (billed directly to folio).
  * Housekeeping service requests (fresh towels, turn-down service).
  * Live folio balance review.
  * Express check-out requests.
* **Security Rule**: Strictly stay-scoped. In-house access requires valid session verification matching `(CheckInId, RoomId, GuestPhone/Token)` for an active, non-departed stay. Internal staff notes, audit records, and departmental remarks are NEVER leaked to guest endpoints.

---

## 3. Server-Side Role-Based Access Control (RBAC) & Permissions

Mobile security must **never** rely on UI button suppression. Every REST endpoint, command, and query enforces server-side policy guards.

### Canonical Permission Matrix
```
Permission Scope          Code Symbol                    Description
-------------------------------------------------------------------------------------------------------
Reservations              Reservations.View              View calendar, bookings, and guest arrivals
                          Reservations.Create            Create new reservations and walk-ins
                          Reservations.Modify            Modify stay dates, room types, or guest counts
                          Reservations.Cancel            Cancel active reservation or release hold

Front Desk Operations     Guest.CheckIn                  Execute check-in, assign clean room, open folio
                          Guest.CheckOut                 Execute check-out with zero balance validation
                          Guest.KeyIssue                 Issue or revoke physical/digital room keys

Housekeeping              Housekeeping.View              View room board and turnaround queue
                          Housekeeping.Assign            Assign turnaround tasks to room attendants
                          Housekeeping.Update            Mark room Cleaning or Cleaning Completed
                          Housekeeping.Inspect           Supervisor inspects and transitions to Clean

Commercial & Finance      Billing.View                   Inspect stay folios, payment ledgers, invoices
                          Billing.TakePayment            Record cash, card, UPI, or digital payments
                          Billing.Refund                 Issue payment refunds (requires reason & limit)
                          Billing.Adjustment             Post credits or charges with mandatory reason
                          Billing.GenerateInvoice        Issue immutable official GST tax invoice

Maintenance               Maintenance.View               View engineering work orders and damaged assets
                          Maintenance.Create             Flag room as Maintenance / Out of inventory
                          Maintenance.Resolve            Clear maintenance hold with sign-off notes

Executive & Analytics     Owner.ViewPortfolio            Access multi-property executive dashboard
                          Owner.ViewFinancial            Inspect ADR, RevPAR, margins, and P&L summaries
                          Owner.ApproveHighValue         Approve financial transactions above threshold
```

---

## 4. API-First Application Layer Architecture

To support all 5 digital products seamlessly, application logic is decoupled from Razor Views into clean, reusable Application Services:

```
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                                   PRESENTATION SURFACES                                │
│   [Razor Web Admin]      [Owner App]      [Manager App]     [Public Web]   [Guest PWA] │
└───────────┬───────────────────┬─────────────────┬─────────────────┬──────────────┬─────┘
            │                   │                 │                 │              │
            ▼                   ▼                 ▼                 ▼              ▼
┌───────────────────────┐ ┌──────────────────────────────────────────────────────────────┐
│  MVC Controllers      │ │   REST API Controllers (/api/v1/...)                        │
│  (Session/Cookie)     │ │   (JWT Bearer Auth + Granular Permission Policies)           │
└───────────┬───────────┘ └───────────────────────┬──────────────────────────────────────┘
            │                                     │
            └──────────────────┬──────────────────┘
                               ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                              APPLICATION SERVICE LAYER                                 │
│   RoomAvailabilityService       CheckInService            CheckOutService              │
│   FolioLedgerService            FolioPostingService       BillingService               │
│   TaxService                    InvoiceService            HousekeepingTaskService      │
│   OwnerDashboardService         ManagerCommandService     HotelAuditService            │
└──────────────────────────────────────┬─────────────────────────────────────────────────┘
                                       │
                                       ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                           CORE DOMAIN & DATA ACCESS LAYER                              │
│   ApplicationDbContext (EF Core 8) / Non-Destructive Migrations / Idempotency Indexes  │
└────────────────────────────────────────────────────────────────────────────────────────┘
```

### Versioned Endpoint Namespaces (`/api/v1/...`)
* `/api/v1/auth` — Multi-channel authentication (staff credentials, owner biometric token exchange, guest stay session).
* `/api/v1/owner/dashboard` — High-level KPI aggregations (ADR, RevPAR, Occupancy, Today's & Month's Revenue).
* `/api/v1/manager/command-center` — Real-time operational queues (Arrivals, Departures, Dirty Rooms, Pending HK).
* `/api/v1/rooms` — Inventory, live cleaning status, floor layouts, maintenance locks.
* `/api/v1/reservations` — Bookings, availability search, walk-in creation.
* `/api/v1/stays` — In-house resident guests, stay extensions, departure schedules.
* `/api/v1/folios` — Running ledger, itemized charges, payments, balance verification, void actions.
* `/api/v1/payments` — Payment recording, gateway callback ingestion, refund processing.
* `/api/v1/invoices` — Immutable tax invoice generation and digital PDF/JSON retrieval.
* `/api/v1/housekeeping` — Task turnaround boards, staff dispatch, inspection approval workflows.
* `/api/v1/food-orders` — Restaurant & room service order submission and folio charging.
* `/api/v1/guest` — Stay-scoped guest concierge requests, room service ordering, live folio review.

---

## 5. Architectural Invariants for Multi-Product Success

1. **Deterministic State Transitions**: State changes (`Dirty -> Cleaning -> Inspected -> Clean`, `Open -> Closed Folio`) occur exclusively inside Application Services wrapped in database transactions.
2. **Capability-Driven UI**: UI applications never calculate whether a button should be enabled. Services return boolean capability flags (`CanCheckIn`, `CanCheckOut`, `CanTakePayment`, `CanRefund`, `CanMarkMaintenance`).
3. **Idempotency Over Network**: Every state-mutating API endpoint accepts a client-provided `Idempotency-Key` header, guaranteeing that network timeouts, mobile retries, and double clicks never create duplicate charges or payments.
4. **Unified Audit Chain**: Every transaction logs an immutable audit entry recording `Actor`, `Action`, `EntityName`, `EntityId`, sanitized payload, and originating `Channel` (`WebAdmin`, `ManagerApp`, `OwnerApp`, `GuestWeb`, `APIIntegration`).
