# SharannOS Multi-Property Readiness & Partitioning Plan

> **Status**: Architectural Evolution Plan  
> **Mandate**: Avoid dangerous premature rewrites; prepare domain models cleanly for future multi-property scaling.

---

## 1. Single-Property Baseline to Multi-Property Portfolio

Currently, SharannOS operates primarily with a single physical property assumption:
* `CompanyProfile` table contains one record representing the hotel property.
* `Room`, `GuestBooking`, `CheckIn`, `Folio`, `Invoice`, etc. lack a foreign key linking to a distinct property identifier.

### Target Multi-Property Architecture
```
                         ┌────────────────────────────────────┐
                         │       ORGANIZATION / OWNER         │
                         │   "Sharann Hospitality Group"     │
                         └─────────────────┬──────────────────┘
                                           │
                 ┌─────────────────────────┴─────────────────────────┐
                 │                                                   │
                 ▼                                                   ▼
   ┌───────────────────────────┐                       ┌───────────────────────────┐
   │        PROPERTY A         │                       │        PROPERTY B         │
   │ "Sharann Palace, Udaipur" │                       │ "Sharann Resort, Goa"     │
   │ PropertyId = 1            │                       │ PropertyId = 2            │
   └─────────────┬─────────────┘                       └─────────────┬─────────────┘
                 │                                                   │
     ┌───────────┴───────────┐                           ┌───────────┴───────────┐
     │ Rooms, Bookings,      │                           │ Rooms, Bookings,      │
     │ Stays, Folios, Tasks  │                           │ Stays, Folios, Tasks  │
     └───────────────────────┘                           └───────────────────────┘
```

---

## 2. Domain Entity Multi-Property Audit

The table below catalogs every domain entity, its current multi-property status, and the planned boundary column:

| Domain Entity | Current State | Required Multi-Property Column | Default Value / Migration Strategy |
| :--- | :--- | :--- | :--- |
| **`CompanyProfile`** | Single row | Becomes `Properties` table (`Id`, `Code`, `Name`, `Gstin`, etc.) | Current company profile becomes `PropertyId = 1`. |
| **`Room`** | Implicit single hotel | `PropertyId` (`int NOT NULL DEFAULT 1`) | Filtered in all room queries: `.Where(r => r.PropertyId == currentPropertyId)`. |
| **`RoomOperation`** | Keyed to `RoomId` | Implicit via `Room.PropertyId` (or explicit `PropertyId` for index optimization) | Inherits room boundary. |
| **`GuestBooking`** | Implicit single hotel | `PropertyId` (`int NOT NULL DEFAULT 1`) | Prevents booking cross-contamination across properties. |
| **`CheckIn`** | Keyed to `RoomId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | Guarantees resident stays are partition-isolated. |
| **`Folio`** | Keyed to `CheckInId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | Ensures financial ledgers are legally partitioned per property trade entity. |
| **`FolioItem`** | Keyed to `FolioId` | Partitioned via `Folio.PropertyId` | Rollup inherits folio property. |
| **`StayPayment`** | Keyed to `CheckInId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | Crucial for property-level merchant accounting & tax filing. |
| **`Invoice`** | Keyed to `FolioId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | Invoice sequential numbering (`INV-YYYY-XXXXX`) will be sequence-partitioned per property. |
| **`HousekeepingTask`** | Keyed to `RoomId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | Prevents staff dispatch leaking across properties. |
| **`FoodOrder`** | Nullable `RoomId` | `PropertyId` (`int NOT NULL DEFAULT 1`) | F&B point-of-sale partitioned per property kitchen. |
| **`Purchase`** | Keyed to supplier | `PropertyId` (`int NOT NULL DEFAULT 1`) | Store inventory and GRNs partitioned per property. |
| **`HotelAuditLog`** | Global | `PropertyId` (`int NULL`) | Captures property mutations; `NULL` reserved for group-level system events. |

---

## 3. Data Isolation & Tenant Partitioning Rules

1. **Strict Data Boundary**:
   Under no operational circumstance may a staff member at Property A view, modify, or interact with rooms, guests, bookings, or folios belonging to Property B.
2. **EF Core Global Query Filters**:
   When multi-property support is enabled, `ApplicationDbContext` will apply tenant query filters:
   ```csharp
   modelBuilder.Entity<Room>().HasQueryFilter(r => _tenantProvider.IsGroupAdmin || r.PropertyId == _tenantProvider.ActivePropertyId);
   modelBuilder.Entity<CheckIn>().HasQueryFilter(s => _tenantProvider.IsGroupAdmin || s.PropertyId == _tenantProvider.ActivePropertyId);
   modelBuilder.Entity<Folio>().HasQueryFilter(f => _tenantProvider.IsGroupAdmin || f.PropertyId == _tenantProvider.ActivePropertyId);
   ```
3. **Owner App Multi-Property View**:
   Users with the `Owner.ViewPortfolio` permission can switch between properties or view an aggregated **Portfolio Summary View** (total group revenue, blended occupancy, group ADR, and RevPAR comparison across all properties).

---

## 4. Phase-by-Phase Non-Disruptive Migration Plan

* **Current Phase**: Keep entities single-property operational; document interfaces and avoid hardcoding single-property business assumptions.
* **Phase 3/4**: Add additive nullable/defaulted `PropertyId = 1` columns via `DatabaseSchemaUpgrader` with zero data loss.
* **Phase 5**: Introduce tenant context provider and multi-property management controls in the Owner Application.
