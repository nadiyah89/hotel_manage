# SharannOS Real-Time Event Architecture (SignalR)

> **Status**: Technical Architecture & Event Notification Standard  
> **Core Principle**: Notification-Only Payloads — Secure, Bandwidth-Efficient, Real-Time Operational Sync.

---

## 1. Architectural Philosophy: Event Signals, Not Big Data

Mobile and web clients operating hotel operations require instant updates when room cleaning completes, guests check in, or guest service requests arrive.

### The Lightweight Notification Rule
**SignalR real-time events must NEVER transmit sensitive guest data, card credentials, or full folio financial tables over open WebSocket channels.**

Instead, SignalR broadcasts a **minimal event notification**. The client inspects the event type and fetches authorized, updated ViewModels through authenticated REST endpoints (`/api/v1/...`).

```
┌─────────────────────────┐
│ Hotel Operational Event │ (e.g. Guest Check-in completed)
└────────────┬────────────┘
             │
             ▼
┌─────────────────────────┐
│   SignalR Hub Broadcast │  Payload: { "event": "GuestCheckedIn", "roomId": 101, "stayId": 42 }
└────────────┬────────────┘
             │
             ▼
┌─────────────────────────┐
│ Mobile / Web Client     │  Receives signal -> Updates Room 101 badge to "Occupied"
└────────────┬────────────┘
             │
             ▼ (Only if screen is open)
┌─────────────────────────┐
│ Authenticated REST API  │  GET /api/v1/rooms/101 or GET /api/v1/manager/command-center
└─────────────────────────┘
```

---

## 2. Real-Time Event Catalog

| Event Name | Originating Action | Target Channels / Groups | Payload Fields |
| :--- | :--- | :--- | :--- |
| **`ReservationCreated`** | Direct web booking or front-desk creation | `property_{id}`, `dept_frontdesk` | `bookingId`, `roomId`, `checkInDate`, `checkOutDate` |
| **`GuestCheckedIn`** | Guest arrives and check-in executes | `property_{id}`, `dept_frontdesk`, `dept_housekeeping` | `stayId`, `roomId`, `roomName`, `timestamp` |
| **`GuestCheckedOut`** | Guest departs and folio settles | `property_{id}`, `dept_frontdesk`, `dept_housekeeping` | `stayId`, `roomId`, `roomName`, `timestamp` |
| **`RoomStatusChanged`** | Room cleaning transition or inspection | `property_{id}`, `dept_frontdesk`, `dept_housekeeping` | `roomId`, `oldStatus`, `newStatus`, `timestamp` |
| **`HousekeepingUpdated`** | Task turnaround assigned or finished | `property_{id}`, `dept_housekeeping`, `user_{attendantId}`| `taskId`, `roomId`, `status`, `assignedTo` |
| **`FoodOrderUpdated`** | Dining order placed, accepted, or billed | `property_{id}`, `dept_kitchen`, `dept_frontdesk` | `orderId`, `roomId`, `status`, `paymentStatus` |
| **`GuestRequestCreated`** | Guest requests towels, laundry, or bell desk| `property_{id}`, `dept_concierge`, `dept_housekeeping` | `requestId`, `roomId`, `category`, `priority` |
| **`GuestRequestOverdue`** | Background service detects SLA breach | `property_{id}`, `role_manager`, `role_owner` | `requestId`, `roomId`, `category`, `elapsedMinutes` |
| **`PaymentReceived`** | Payment recorded on stay folio | `property_{id}`, `dept_frontdesk`, `dept_accounts` | `folioId`, `stayId`, `amount`, `isSettled` |
| **`MaintenanceCreated`** | Room flagged as Maintenance / Out of Order | `property_{id}`, `dept_engineering`, `dept_frontdesk` | `roomId`, `issueType`, `priority` |

---

## 3. Hub Grouping & Privacy Boundaries

Clients authenticate using their JWT Bearer token upon establishing the WebSocket connection. The SignalR Hub automatically registers connections into scoped groups:

* `property_{propertyId}` — All staff currently active at this specific property.
* `dept_{department}` — Departmental queues (e.g. `dept_housekeeping`, `dept_frontdesk`, `dept_kitchen`).
* `user_{userId}` — Private notifications targeted to a single employee.
* `stay_{stayId}` — Scoped private notifications for an in-house guest session.

---

## 4. Connection Resilience & Catch-Up Protocol

1. **Cellular Disconnect Handling**: Mobile clients automatically attempt reconnection using exponential backoff with jitter (`0s`, `2s`, `5s`, `10s`, `30s`).
2. **Missed Event Catch-Up**: Upon successful reconnection, mobile clients call `GET /api/v1/sync?since={lastKnownTimestamp}` to fetch missed state transitions in bulk rather than relying on buffered WebSockets.
