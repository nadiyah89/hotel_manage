# SharannOS Financial Ownership Map

## 1. Single Authoritative Financial Path

In SharannOS, conflicting financial calculations and fragmented ownership across multiple services are strictly prohibited. 
All operations follow a single unified financial authority architecture.

```
                  ┌────────────────────────────────────────────────────────┐
                  │                 TaxService (Authority)                 │
                  │   - Computes tax breakdown from TaxOptions             │
                  └──────────────────────────┬─────────────────────────────┘
                                             │
                                             ▼
┌───────────────────────┐        ┌───────────────────────┐        ┌───────────────────────┐
│  FolioPostingService  │───────▶│   FolioLedgerService  │◀───────│     BillingService    │
│  - POS/F&B charges    │        │  (Ledger Authority)   │        │  - Payments / Refunds │
│  - Idempotent posting │        │  - Folio lifecycles   │        │  - StayPayment sync   │
└───────────────────────┘        │  - Folio items / void │        └───────────────────────┘
                                 │  - Discounts / credit │
                                 │  - Running balances   │
                                 └───────────┬───────────┘
                                             │
                                             ▼
                                 ┌───────────────────────┐
                                 │    InvoiceService     │
                                 │  - Immutable snapshot │
                                 │  - Sequential numbering│
                                 └───────────┬───────────┘
                                             │
                                             ▼
                                 ┌───────────────────────┐
                                 │    CheckOutService    │
                                 │  - Financial gate     │
                                 │  - Blocks on balance  │
                                 └───────────────────────┘
```

---

## 2. Component Ownership Matrix

| Domain Responsibility | Primary Authoritative Component | Collaborating Services | Invariants & Rules |
| :--- | :--- | :--- | :--- |
| **Charge Creation (Room)** | `FolioLedgerService` | `CheckInService`, `TaxService` | Created at check-in; agreed historical rate snapshotted to `FolioItem.UnitPrice`. |
| **Charge Creation (F&B / POS)** | `FolioPostingService` | `FolioLedgerService` | Verifies active resident stay; idempotent against duplicate `SourceType` + `SourceId`. |
| **Charge Creation (Manual/Sundry)**| `FolioLedgerService` | `TaxService` | Allowed only on `FolioStatus.Open`. |
| **Tax Calculation** | `TaxService` | `TaxOptions` (Config) | Exclusively calculates room and food tax lines. Rates are configurable, never hardcoded. |
| **Discounts** | `FolioLedgerService` | None | Stored as discrete `FolioItem` of type `Discount` with mandatory audit reason. |
| **Adjustments / Credits** | `FolioLedgerService` | None | Stored as discrete `FolioItem` of type `Adjustment` with mandatory audit reason. |
| **Charge Void / Reversal** | `FolioLedgerService` | `HotelAuditService` | Non-destructive: preserves row, sets `IsVoided = true`, stores reason, actor, and timestamp. Excluded from totals. |
| **Payments** | `BillingService` | `FolioLedgerService` | Adds `StayPayment`, updates `Folio.ConcurrencyToken`. Idempotent on gateway reference / key. |
| **Refunds** | `BillingService` | `FolioLedgerService` | Adds negative `StayPayment` linked to original payment ID. Original payment record is never deleted. |
| **Balance Computation** | `FolioLedgerService` (`Folio.cs`) | None | `GrandTotal = SubTotal + TaxTotal - DiscountTotal`. `OutstandingBalance = GrandTotal - TotalPaid`. |
| **Invoice Totals** | `InvoiceService` | `FolioLedgerService` | Invoices **snapshot** finalized non-void folio items. Invoices do **not** independently recalculate prices or taxes. |
| **Check-Out Financial Gate** | `CheckOutService` | `FolioLedgerService`, `BillingService` | Check-out is strictly blocked if `OutstandingBalance > 0`. Folio is closed upon departure. |

---

## 3. Financial Invariants

1. **No Independent Recomputations**:
   - `InvoiceService` does **not** call `TaxService` or apply arbitrary markups. It records the exact snapshot from `FolioItems`.
   - `CheckOutService` queries `folio.OutstandingBalance` (or `billingService.GetStayBalanceAsync`); it never computes ad-hoc sums.
2. **Immutable History**:
   - Charges and payments are never deleted via `DELETE FROM`. They are voided or refunded with audit references.
3. **Double-Deduction Prevention**:
   - `CheckIn.AdvancePaid` is counted in `Folio.TotalPaid` (`AdvancePaid + Payments.Sum()`). Check-in does not create a redundant `StayPayment` row for advance paid.
4. **Idempotency Guarantee**:
   - Both application-level checks and database filtered unique indexes prevent duplicate active charges and duplicate payment gateway callbacks.
