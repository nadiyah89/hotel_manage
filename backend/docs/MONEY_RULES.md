# SharannOS Money Precision & Rounding Rules

## 1. Type Precision Standard

* **Data Type**: All financial calculations, rates, amounts, taxes, discounts, balances, payments, and refunds MUST use the .NET `decimal` primitive type and database `decimal(18,2)`.
* **Zero Floating-Point**: Neither `float` nor `double` is permitted in financial calculations or models.
* **Currency Code**: Default currency is ISO 4217 `INR` (Indian Rupee), configurable per property.

---

## 2. Rounding Strategy

SharannOS uses a unified, deterministic rounding standard across all financial domains:

* **Strategy**: Half Away From Zero (`MidpointRounding.AwayFromZero`).
* **Scale**: 2 decimal places (`0.01` currency units).
* **Formula**: `decimal.Round(value, 2, MidpointRounding.AwayFromZero)`.

### Commercial Justification
Standard commercial accounting requires that fractional halves (e.g. `₹0.005`, `₹0.015`) round outward away from zero to avoid systematic asymmetric truncation:
* `0.005` rounds to `0.01`
* `0.015` rounds to `0.02`
* `0.004` rounds to `0.00`
* `-0.005` rounds to `-0.01`

---

## 3. Line-Item vs. Invoice-Total Rounding

1. **Line-Item Rounding**:
   - Each line item computes its tax breakdown at line level:
     ```
     TaxAmount = decimal.Round(UnitPrice * TaxRate, 2, MidpointRounding.AwayFromZero)
     NetAmount = decimal.Round(SubTotal + TaxAmount - DiscountAmount, 2, MidpointRounding.AwayFromZero)
     ```
   - Each line item stored in `FolioItems` is rounded to 2 decimal places at insertion time.

2. **Folio & Invoice Rollup**:
   - Folio totals and Invoice totals are calculated strictly by summing the discrete, pre-rounded line items:
     ```
     SubTotal = sum(item.UnitPrice * item.Quantity)
     TaxTotal = sum(item.TaxAmount)
     DiscountTotal = sum(item.DiscountAmount)
     GrandTotal = sum(item.NetAmount)
     ```
   - This invariant guarantees that `GrandTotal == SubTotal + TaxTotal - DiscountTotal` holds exactly without penny drift or reconciliation errors.

---

## 4. Payment and Refund Precision

* **Payments**: Must be positive with maximum 2 decimal places (`decimal.Round(amount, 2) == amount`).
* **Refunds**: Recorded as negative credit rows linked to the original payment transaction. The refund amount cannot exceed the original settled amount.
* **Balances**: `OutstandingBalance = GrandTotal - TotalPaid`. A folio is considered settled (`IsSettled == true`) if and only if `OutstandingBalance <= 0.00m`.
