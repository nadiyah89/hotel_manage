# SharannOS UI Data Contracts & ViewModels Reference

> **Notice for UI/UX Engineering**:
> This document specifies the authoritative backend data contracts, ViewModels, supported operations, and service boundaries for the upcoming SharannOS UI redesign.
> **Rule**: The UI must consume these backend models as single sources of truth. No financial arithmetic, room availability math, or status transition bypasses should be reimplemented in Razor views or client-side JavaScript.

---

## 1. Command Dashboard

- **Purpose**: High-level hotel operational cockpit summarizing real-time room occupancy, revenue, check-in/out volume, and pending tasks.
- **Source Endpoint / Service**: `DashboardController.Index`, backed by `HotelWorkspaceService.GetWorkspaceAsync()`.
- **ViewModel**: `Dotnetdashboard.Application.Rooms.HotelWorkspace`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `Today` | `DateTime` | Current hotel business date | UTC / Hotel local date |
| `Rooms` | `List<Room>` | All physical rooms in property | Active / Inactive / Deleted |
| `RoomOperations` | `List<RoomOperation>` | Operational state per room | Cleaning status, notes, assignee |
| `Reservations` | `List<GuestBooking>` | All active & upcoming guest bookings | Pending, Confirmed, Checked in, Checked out, Cancelled |
| `Stays` | `List<CheckIn>` | Registered in-house stays | Active stay records |
| `Payments` | `List<StayPayment>` | Daily cash/digital collections | Settled, Refunded, Voided |
| `Departures` | `List<StayDeparture>` | Stays departed today | Departed stay keys |
| `Arrivals` | `IEnumerable<GuestBooking>` | Today's arrivals awaiting check-in | Status `Pending` or `Confirmed` with `CheckInDate == Today` |
| `StayOvers` | `IEnumerable<CheckIn>` | Guests staying through tonight | Checked-in stays with departure > today |
| `ExpectedDepartures`| `IEnumerable<CheckIn>` | Stays scheduled to depart today | Checked-in stays with `CheckOutDate == Today` |

### Available Actions
- **Quick Check-in**: Open check-in modal for an expected arrival (`POST /RoomService/CheckIn`).
- **Quick Check-out**: Initiate check-out flow for an expected departure (`POST /api/stays/{id}/checkout` or `CheckOutService`).
- **Housekeeping Alert**: Jump to Housekeeping Board.

---

## 2. Room Board

- **Purpose**: Visual grid of all hotel rooms displaying floor, category, live cleaning state, occupancy, and maintenance flags.
- **Source Endpoint / Service**: `HotelWorkspaceService` / `ManageRoomController.Index`.
- **ViewModel**: `Dotnetdashboard.Application.Housekeeping.HousekeepingRoomStatusViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `RoomId` | `int` | Unique database room ID | Positive integer |
| `RoomName` | `string` | Display room number/name | e.g. "Deluxe 101", "Villa 302" |
| `RoomType` | `string` | Classification | "Deluxe", "Standard", "Suite", "Villa" |
| `Floor` | `int` | Floor number | 0, 1, 2, ... |
| `CleaningStatus` | `string` | Housekeeping state | `Clean`, `Dirty`, `Cleaning`, `Inspected`, `Maintenance`, `Out of service` |
| `IsOccupied` | `bool` | Whether room currently has in-house guest | `true` (Occupied), `false` (Vacant) |
| `IsMaintenance` | `bool` | Whether room is out of inventory | `true` (Blocked from sale) |
| `AssignedAttendant` | `string?` | Staff member currently assigned | Staff name or email |
| `ElapsedTimeInState`| `TimeSpan?` | Time elapsed since last status change | Duration |
| `Notes` | `string?` | Staff / maintenance notes | Free text |

### Available Actions
- **Inspect Room**: Transition `Inspected` -> `Clean` (`RoomCleaningStatusService.TransitionStatusAsync`).
- **Assign Cleaning**: Create/assign task to attendant (`HousekeepingTaskService.AssignTaskAsync`).
- **Mark Maintenance**: Block room for repairs (`CleaningStatus.Maintenance`).
- **View Guest Stay**: Open folio for occupied room.

---

## 3. Reservation Calendar

- **Purpose**: Interactive calendar view of reservations across dates and room inventory.
- **Source Endpoint / Service**: `GuestBookingsController.Index`, `RoomAvailabilityService.GetAvailableRoomsAsync(from, to)`.
- **ViewModel**: `Dotnetdashboard.Models.GuestBooking`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `Id` | `int` | Booking confirmation ID | Positive integer |
| `RoomId` | `int?` | Assigned room ID (if allocated) | Nullable integer |
| `RoomName` | `string` | Assigned room name | e.g. "Deluxe 101" |
| `GuestName` | `string` | Primary guest full name | Text |
| `MobileNo` | `string` | Guest phone number | e.g. "9876543210" |
| `Email` | `string` | Guest email address | Valid email |
| `CheckInDate` | `DateTime` | Scheduled arrival date | Date |
| `CheckOutDate` | `DateTime` | Scheduled departure date | Date (> CheckInDate) |
| `Adults` | `int` | Number of adults | >= 1 |
| `Children` | `int` | Number of children | >= 0 |
| `SpecialRequest`| `string` | Guest preferences | Free text |
| `Status` | `string` | Reservation lifecycle status | `Pending`, `Confirmed`, `Checked in`, `Checked out`, `Cancelled` |

### Available Actions
- **Check-In Guest**: Convert reservation into stay (`CheckInService.CheckInAsync(stay, actor, bookingId)`).
- **Modify Dates**: Re-verify availability via `RoomAvailabilityService.CheckAsync` before updating.
- **Cancel Booking**: Release room hold (`Status = "Cancelled"`).

---

## 4. Guest Stay

- **Purpose**: Comprehensive view of an active in-house resident guest, including room assignment, guest credentials, stay dates, and linked folio.
- **Source Endpoint / Service**: `RoomServiceController`, `ApplicationDbContext.CheckIns`.
- **ViewModel**: `Dotnetdashboard.Models.CheckIn` & `Dotnetdashboard.Application.Billing.FolioViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `Id` | `int` | Stay / CheckIn ID | Positive integer |
| `GuestName` | `string` | Guest full name | Text |
| `MobileNo` | `string` | Contact phone | Text |
| `Email` | `string` | Email for invoicing | Email string |
| `IdentityProof` | `string` | ID document reference | Aadhaar, Passport, DL, etc. |
| `RoomId` | `int` | Occupied room ID | Foreign key to Room |
| `CheckInDate` | `DateTime` | Date/time checked in | DateTime |
| `CheckOutDate` | `DateTime` | Scheduled departure | DateTime |
| `Adults` | `int` | Count of adult occupants | >= 1 |
| `Children` | `int` | Count of children | >= 0 |
| `Remarks` | `string` | Front desk remarks | Text |
| `AdvancePaid` | `decimal` | Initial advance paid | >= 0 |
| `TotalAmount` | `decimal` | Agreed total stay tariff | Positive decimal |

### Available Actions
- **Post Room Service**: Bill restaurant/beverage order to stay folio (`FolioPostingService.PostFoodOrderToFolioAsync`).
- **Post Ledger Adjustment / Discount**: Apply discount or charge (`FolioLedgerService.PostAdjustmentAsync`).
- **Record Stay Payment**: Accept cash, card, UPI, bank transfer (`BillingService.RecordPaymentAsync`).
- **Check-Out**: Initiate checkout verification (`CheckOutService.CheckOutAsync`).

---

## 5. Folio (Financial Ledger)

- **Purpose**: Authoritative persistent financial ledger for a guest stay. Contains itemized charges, taxes, discounts, payments, and live balance.
- **Source Endpoint / Service**: `BillingService.FolioAsync(stayId)`, `FolioLedgerService`.
- **ViewModel**: `Dotnetdashboard.Application.Billing.FolioViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `CheckInId` | `int` | Linked stay ID | Positive integer |
| `GuestName` | `string` | Guest billing name | Text |
| `RoomName` | `string` | Room name | e.g. "Deluxe 101" |
| `ArrivalDate` | `DateTime` | Arrival timestamp | DateTime |
| `DepartureDate`| `DateTime` | Departure timestamp | DateTime |
| `Nights` | `int` | Computed stay duration | >= 1 |
| `IsCheckedOut` | `bool` | Whether guest has departed | `true` / `false` |
| `RoomCharge` | `decimal` | Total base room tariff | Non-negative decimal |
| `ExtraGuestCharges`| `decimal`| Extra adult fees | Non-negative decimal |
| `AdditionalCharges`| `decimal`| Laundry, minibar, adjustments | Decimal |
| `FoodCharges` | `decimal` | F&B and room service orders | Non-negative decimal |
| `SubTotal` | `decimal` | Total charges before tax | Decimal |
| `TaxAmount` | `decimal` | Total calculated GST/taxes | Non-negative decimal |
| `GrandTotal` | `decimal` | Net payable (`SubTotal + TaxAmount`) | Non-negative decimal |
| `AdvancePaid` | `decimal` | Advance collected at check-in | Non-negative decimal |
| `TotalPaid` | `decimal` | All payments collected to date | Non-negative decimal |
| `OutstandingBalance`| `decimal`| Net balance owed by guest | Decimal (`GrandTotal - TotalPaid`) |
| `IsSettled` | `bool` | True if balance <= 0.01 | `true` (Can check out), `false` (Blocked) |
| `Payments` | `List<StayPayment>` | Itemized payment transactions | Method, amount, ref, time |
| `FoodOrders` | `List<FoodOrder>` | Linked restaurant orders | Item breakdown, status |

### Available Actions
- **Record Payment**: Settle portion or all of balance (`BillingService.RecordPaymentAsync`).
- **Void Charge**: Revert charge with mandatory audit reason (`FolioLedgerService.VoidChargeAsync`).
- **Generate Invoice**: Create official tax invoice (`InvoiceService.GenerateInvoiceForFolioAsync`).

---

## 6. Payment Transaction

- **Purpose**: Payment transaction record supporting partial settlements, multiple methods, refunds, and gateway idempotency.
- **Source Endpoint / Service**: `BillingService.RecordPaymentAsync`, `BillingService.RefundPaymentAsync`.
- **Domain Entity / ViewModel**: `Dotnetdashboard.Domain.Operations.StayPayment` / `InvoicePaymentViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `Id` | `int` | Payment transaction ID | Positive integer |
| `CheckInId` | `int` | Linked stay ID | Positive integer |
| `FolioId` | `int?` | Linked folio ledger ID | Nullable integer |
| `Amount` | `decimal` | Payment amount (positive = credit; negative = refund) | Up to 2 decimal places |
| `Method` | `string` | Payment channel | `Cash`, `Card`, `UPI`, `BankTransfer`, `OnlineGateway` |
| `Reference` | `string` | Gateway/terminal transaction reference | e.g. "UPI-984729104", "CHG_AUTH_01" |
| `Status` | `string` | Transaction status | `Settled`, `Pending`, `Refunded`, `Voided`, `Failed` |
| `IdempotencyKey`| `string?` | Client/Gateway deduplication token | UUID / Gateway transaction ID |
| `Notes` | `string?` | Staff notes or refund rationale | Free text |
| `RecordedBy` | `string` | Staff member or system agent | Username / Email |
| `CreatedAt` | `DateTime` | Timestamp transaction recorded | UTC DateTime |

### Available Actions
- **Submit Payment**: Record settlement (`BillingService.RecordPaymentAsync`).
- **Refund Payment**: Reverse settled payment with reason (`BillingService.RefundPaymentAsync`).

---

## 7. Invoice

- **Purpose**: Official, immutable guest tax invoice generated upon departure or settlement.
- **Source Endpoint / Service**: `InvoiceService.GenerateInvoiceForFolioAsync(folioId, actor, gstin, address)`.
- **ViewModel**: `Dotnetdashboard.Application.Billing.InvoiceViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `InvoiceId` | `int` | Database record ID | Positive integer |
| `InvoiceNumber` | `string` | Unique deterministic invoice number | Format: `INV-YYYY-XXXXX` |
| `FolioId` | `int` | Finalized folio ID | Integer |
| `HotelName` | `string` | Property legal trade name | e.g. "SharannOS Palace & Suites" |
| `HotelAddress` | `string` | Hotel registered address | Full postal address |
| `HotelGstin` | `string` | Hotel GSTIN identification number | 15-character GSTIN |
| `GuestName` | `string` | Billed customer name | Text |
| `GuestTaxId` | `string` | Guest GSTIN / Corporate tax ID | Optional GSTIN |
| `BillingAddress`| `string` | Billed party address | Postal address |
| `RoomName` | `string` | Room accommodation | Room number/name |
| `StayArrivalDate`| `DateTime`| Check-in date | Date |
| `StayDepartureDate`| `DateTime`| Check-out date | Date |
| `Nights` | `int` | Total stay nights | >= 1 |
| `SubTotal` | `decimal` | Total taxable amount | Decimal |
| `TaxAmount` | `decimal` | Total tax | Decimal |
| `DiscountAmount`| `decimal`| Total discounts applied | Decimal |
| `GrandTotal` | `decimal` | Final billed invoice amount | Decimal |
| `PaidAmount` | `decimal` | Total settled payments | Decimal |
| `BalanceDue` | `decimal` | Remaining balance due | Decimal (0.00 for settled) |
| `Status` | `string` | Invoice status | `Issued`, `Paid`, `Draft`, `Cancelled` |
| `IssuedAt` | `DateTime` | Timestamp invoice generated | UTC DateTime |
| `IssuedBy` | `string` | Employee who issued invoice | Staff username |
| `Items` | `List<InvoiceItemViewModel>` | Immutable itemized charges | Description, Qty, Rate, Tax, Net |
| `Payments` | `List<InvoicePaymentViewModel>` | Itemized payment receipt lines | Date, Method, Amount, Ref |

### Available Actions
- **Print / Download PDF**: UI layer prints or exports the invoice data.
- **Email Invoice**: Send invoice summary to `Guest.Email`.

---

## 8. Housekeeping Board

- **Purpose**: Operational dispatch and room turnaround board for housekeeping managers and room attendants.
- **Source Endpoint / Service**: `HousekeepingTaskService.GetHousekeepingBoardAsync()`.
- **ViewModel**: `Dotnetdashboard.Application.Housekeeping.HousekeepingBoardViewModel`

### Fields & Meaning

| Field | Type | Meaning | Possible Values / Format |
| :--- | :--- | :--- | :--- |
| `AsOf` | `DateTime` | Snapshot timestamp | UTC DateTime |
| `TotalRooms` | `int` | Total active rooms in inventory | Integer |
| `DirtyCount` | `int` | Count of rooms needing cleaning | Integer |
| `CleaningCount` | `int` | Count of rooms currently in-progress | Integer |
| `AwaitingInspectionCount`| `int` | Cleaned rooms awaiting supervisor check | Integer |
| `CleanCount` | `int` | Spotless rooms ready for sale | Integer |
| `MaintenanceCount`| `int` | Out of order / under repair rooms | Integer |
| `DirtyRooms` | `List<HousekeepingRoomStatusViewModel>` | Partitioned dirty room cards | Room info, priority, elapsed |
| `CleaningRooms` | `List<HousekeepingRoomStatusViewModel>` | Partitioned in-progress cards | Attendant, start time |
| `AwaitingInspectionRooms` | `List<HousekeepingRoomStatusViewModel>` | Rooms awaiting inspection | Completion notes |
| `CleanRooms` | `List<HousekeepingRoomStatusViewModel>` | Inspection-passed rooms | Turnaround duration |
| `MaintenanceRooms` | `List<HousekeepingRoomStatusViewModel>` | Maintenance blocked rooms | Work order notes |
| `ActiveTasks` | `List<HousekeepingTaskViewModel>` | Actionable staff work orders | Task ID, room, priority, staff |

### Task ViewModel Fields (`HousekeepingTaskViewModel`)

| Field | Type | Meaning | Possible Values |
| :--- | :--- | :--- | :--- |
| `TaskId` | `int` | Unique task ID | Positive integer |
| `RoomId` | `int` | Target room ID | Foreign key |
| `RoomName` | `string` | Target room name | e.g. "Deluxe 101" |
| `TaskType` | `string` | Cleaning classification | `CheckOutCleaning`, `StayoverCleaning`, `DeepClean`, `Inspection`, `Maintenance` |
| `Priority` | `string` | Urgency level | `High`, `Normal`, `Low` |
| `Status` | `string` | Workflow stage | `Pending`, `InProgress`, `Completed`, `Inspected`, `Cancelled` |
| `AssignedTo` | `string` | Assigned staff attendant | Staff name |
| `ElapsedTime` | `TimeSpan` | Time since task creation | Duration |

### Available Actions
- **Assign Task**: Dispatch room to attendant (`HousekeepingTaskService.AssignTaskAsync(taskId, attendant, actor)`).
- **Mark Cleaning Completed**: Attendant marks room ready for check (`HousekeepingTaskService.CompleteCleaningTaskAsync(taskId, actor, notes)`).
- **Inspect Room (Pass)**: Supervisor approves room; transitions room to `Clean` (`HousekeepingTaskService.InspectTaskAsync(taskId, passed: true, inspector, notes)`).
- **Inspect Room (Fail)**: Supervisor rejects room; reverts room to `Dirty` for re-cleaning (`HousekeepingTaskService.InspectTaskAsync(taskId, passed: false, inspector, notes)`).

---

## 9. Authoritative UI Capability Flags (Action Guards)

To ensure the UI remains a pure presentation layer and never computes business rules, the backend supplies precomputed capability flags on entities and view models.

### Room Capability Flags
| Capability Flag | Type | Evaluated Logic | Enabled When |
| :--- | :--- | :--- | :--- |
| `CanCheckIn` | `bool` | `CleaningStatus == Clean && !IsOccupied && !IsMaintenance` | Room is clean, unoccupied, and not in maintenance/out-of-order. |
| `CanCheckOut` | `bool` | `IsOccupied && Folio.IsSettled` | Room has an active resident guest and their folio balance is fully settled. |
| `CanAssignHousekeeping` | `bool` | `!IsMaintenance && (CleaningStatus == Dirty || CleaningStatus == Cleaning)` | Room requires cleaning and is not blocked by a maintenance work order. |
| `CanMarkMaintenance` | `bool` | `!IsOccupied` | Room is vacant. In-house occupied rooms cannot be placed under maintenance without relocation. |

### Folio Capability Flags
| Capability Flag | Type | Evaluated Logic | Enabled When |
| :--- | :--- | :--- | :--- |
| `CanAddCharge` | `bool` | `Folio.Status == Open` | Folio is currently active and can accept room service, minibar, or sundry postings. |
| `CanTakePayment` | `bool` | `Folio.Status == Open && OutstandingBalance > 0` | Folio has an unsettled balance and is open. |
| `CanRefund` | `bool` | `Payments.Any(p => p.Status == Settled && p.Amount > 0)` | At least one settled positive payment exists to refund against. |
| `CanCheckout` | `bool` | `Folio.IsSettled && StayDeparture == null` | Outstanding balance is zero (or negative credit) and departure has not yet been stamped. |
| `CanGenerateInvoice` | `bool` | `Folio.Items.Any(i => !i.IsVoided)` | Folio contains at least one billable charge. |

