# SharannOS Mobile API Strategy & Data Contracts

> **Audience**: Backend Engineers, Mobile iOS/Android Engineers, Frontend Integration Teams  
> **Standard**: RESTful, JSON API, UTC Timestamps, Standard ISO 4217 Currencies, Idempotent Writes

---

## 1. Core Principles for Mobile Architecture

1. **Calculated in Backend, Rendered in Mobile**:
   The mobile application must NEVER perform business math, financial roundups, occupancy calculations, or tax computations. The API provides ready-to-render ViewModels.
2. **Action Capability Flags**:
   Every response entity includes explicit capability flags (`CanCheckIn`, `CanCheckOut`, `CanRefund`, etc.) so the client never guesses business rules to enable/disable UI actions.
3. **Idempotent Mutations & Offline Retry**:
   All state-mutating requests (`POST`, `PUT`, `DELETE`) accept an `Idempotency-Key` HTTP header. If a mobile device drops connection during submission and retries, the backend returns the original result without duplicate charges or record duplication.
4. **Lightweight Payloads**:
   Responses are tailored for low-bandwidth cellular environments, using snake_case or camelCase JSON, omitting null fields where appropriate, and paginating large collections.

---

## 2. Owner Command Center API Contract

### Endpoint: `GET /api/v1/owner/dashboard`
* **Authorization**: `Bearer <token>` (Requires permission `Owner.ViewPortfolio` or `Owner.ViewFinancial`)
* **Query Parameters**:
  * `propertyId` *(optional)*: Filter for a specific property or omit for group rollup.
  * `businessDate` *(optional, default: today)*: Date in `YYYY-MM-DD` format.

```json
{
  "propertyId": 1,
  "propertyName": "SharannOS Palace & Suites",
  "businessDate": "2026-09-11",
  "currency": "INR",
  "kpis": {
    "occupancyPercent": 82.5,
    "totalRooms": 60,
    "roomsOccupied": 49,
    "roomsAvailable": 8,
    "roomsDirty": 2,
    "roomsMaintenance": 1,
    "adr": 5420.50,
    "revPar": 4471.91
  },
  "movementToday": {
    "arrivalsExpected": 12,
    "arrivalsCheckedIn": 9,
    "departuresExpected": 14,
    "departuresCheckedOut": 11,
    "vipArrivalsCount": 3,
    "stayOvers": 40
  },
  "financialSummary": {
    "revenueToday": 265604.50,
    "revenueThisMonth": 4892410.00,
    "roomRevenue": 216820.00,
    "foodRevenue": 38784.50,
    "otherRevenue": 10000.00,
    "outstandingPayments": 42500.00
  },
  "alertsAndExceptions": {
    "openGuestComplaints": 1,
    "overdueServiceRequests": 2,
    "openMaintenanceOrders": 1,
    "unsettledDepartedStays": 0
  },
  "recentDrilldown": [
    {
      "metric": "VIPArrivals",
      "count": 3,
      "drilldownUri": "/api/v1/owner/drilldown/vip-arrivals?date=2026-09-11"
    },
    {
      "metric": "OverdueRequests",
      "count": 2,
      "drilldownUri": "/api/v1/owner/drilldown/overdue-requests"
    }
  ]
}
```

---

## 3. Operations / Manager Command Center API Contract

### Endpoint: `GET /api/v1/manager/command-center`
* **Authorization**: `Bearer <token>` (Requires permission `Housekeeping.View`, `Reservations.View`, or `Manager.CommandCenter`)
* **Purpose**: Real-time operational dispatch view for General Managers, Duty Managers, and Department Supervisors.

```json
{
  "propertyId": 1,
  "asOf": "2026-09-11T11:15:00Z",
  "rooms": {
    "total": 60,
    "clean": 8,
    "dirty": 2,
    "cleaning": 3,
    "inspected": 2,
    "maintenance": 1,
    "occupied": 44
  },
  "frontDeskQueue": {
    "pendingArrivals": 3,
    "pendingDepartures": 3,
    "inHouseGuests": 44,
    "activeWalkInAvailableRooms": 8
  },
  "housekeepingQueue": {
    "pendingTasks": 2,
    "inProgressTasks": 3,
    "awaitingInspection": 2,
    "averageTurnaroundMinutes": 32.4
  },
  "foodServiceQueue": {
    "openFoodOrders": 4,
    "unassignedToRoom": 0,
    "billedToRoomPendingSettlement": 4
  },
  "serviceRequests": {
    "activeCount": 6,
    "overdueCount": 1,
    "criticalPriorityCount": 0
  }
}
```

---

## 4. Mobile Action Capability Flags Standard

Every entity returned to mobile applications embeds an authoritative `capabilities` object. Mobile clients bind their UI button states directly to these boolean flags.

### Room Entity Capabilities
```json
{
  "id": 101,
  "name": "Deluxe 101",
  "roomType": "Deluxe",
  "cleaningStatus": "Clean",
  "isOccupied": false,
  "isMaintenance": false,
  "capabilities": {
    "canCheckIn": true,
    "canCheckOut": false,
    "canAssignHousekeeping": false,
    "canMarkMaintenance": true
  }
}
```

### Folio Entity Capabilities
```json
{
  "folioId": 42,
  "checkInId": 18,
  "status": "Open",
  "grandTotal": 11200.00,
  "totalPaid": 11200.00,
  "outstandingBalance": 0.00,
  "isSettled": true,
  "capabilities": {
    "canAddCharge": true,
    "canTakePayment": false,
    "canRefund": true,
    "canCheckout": true,
    "canGenerateInvoice": true
  }
}
```

### Housekeeping Task Capabilities
```json
{
  "taskId": 105,
  "roomId": 302,
  "status": "InProgress",
  "assignedTo": "Suresh K.",
  "capabilities": {
    "canAssign": true,
    "canStart": false,
    "canComplete": true,
    "canInspect": false,
    "canCancel": true
  }
}
```

---

## 5. Offline & Unstable Network Readiness

Hotel mobile devices (especially housekeeping in concrete basements, service elevators, or outdoor villas) face intermittent connectivity.

### Idempotency Enforcement Flow
```
Mobile App                             API Gateway / Core Backend
    │                                              │
    ├── POST /api/v1/folios/42/charges ───────────▶│ Checks DB Filtered Index
    │   Header: Idempotency-Key: "mob-chg-abc123"  │ (FolioId, IdempotencyKey)
    │                                              │
    │   [Network Timeout / Cellular Drop]          │ Charge saved successfully!
    │                                              │
    ├── RETRY POST /api/v1/folios/42/charges ─────▶│ Duplicate detected via
    │   Header: Idempotency-Key: "mob-chg-abc123"  │ unique DB constraint!
    │                                              │
    │◀── 200 OK (Returns original charge) ─────────┤ Returns existing record
    │   already_posted: true                       │ NO DOUBLE CHARGE!
```

### Mobile Caching & Write-Queue Architecture
1. **Read Caching**: Room boards and task queues are cached locally using SQLite/Room/CoreData with an `ETag` or `UpdatedAt` timestamp.
2. **Write Queueing**: If offline, mutations are staged in a local pending queue.
3. **Replay Strategy**: When network connectivity is restored, mutations are replayed with their persistent original `Idempotency-Key` headers.
