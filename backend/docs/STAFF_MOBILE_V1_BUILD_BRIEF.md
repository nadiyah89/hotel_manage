# SharannOS Staff App — first build brief

**Status:** First slice implemented in `staff-mobile/` and `Controllers/Api/StaffMobile*Controller.cs`. **Target:** one working front desk and housekeeping flow, backed by the existing ASP.NET Core application. This brief is the first slice of [the Eraser implementation plan](ERASER_ARCHITECTURE_REQUIREMENTS_AND_PLAN.md).

The implementation includes sign-in, property selection, dashboard, arrivals, room board, tasks, cleaning start/complete, and manager inspection. It uses one-hour opaque bearer tokens held in app memory, explicit active-property checks, and 20-second screen refresh. The proposed refresh/logout endpoints, persistent device session, SignalR, pagination/filtering, and idempotency keys below are **not implemented**. See [the mobile README](../staff-mobile/README.md) for setup and release boundaries. The core check-in and room move paths now require `Clean`; end-to-end staging verification is still needed.

## What the first version should do

A staff member signs in, selects a property they are allowed to use, sees today's operational picture, and opens the room/task board. A housekeeper starts and completes a cleaning task. Completion moves the room to **awaiting inspection**. A supervisor passes inspection, moving the room to **Clean**. Front desk then sees the updated room state. The app never marks a room saleable merely because the cleaner completed a task.

The first version is for **FrontDesk, Housekeeping, Manager/Admin, and a supervisor role/permission agreed during implementation**. Other departments, owner analytics, guest booking, POS, and payments are later slices.

## What exists in this repository

| Need | Current code | Work still needed |
| --- | --- | --- |
| Staff identity | ASP.NET Core Identity cookie login in `AdminAuthController` and `Program.cs` | Mobile sign-in, token renewal/revocation, and secure device storage are specified in `MOBILE_AUTH_STRATEGY.md` but not wired as a mobile auth API. |
| Property access | `ITenantContext`, `UserPropertyAccess`, property switcher | A mobile session/property endpoint with explicit membership validation. Do not rely on unauthenticated or missing-membership defaults. |
| Dashboard numbers | `ManagerCommandCenterService`, `GET /api/v1/manager/command-center` | A small role-specific summary and response contract; confirm the business-date behavior. |
| Arrivals | `GuestBooking`, existing front-desk screens and command-center counts | Property-scoped list/detail API with only the guest fields staff need. |
| Room board | `HousekeepingTaskService.GetHousekeepingBoardAsync` | Property-scoped mobile read API; expose clean, dirty, cleaning, awaiting-inspection, occupied and blocked states. |
| Cleaning actions | `HousekeepingTaskService` and `RoomCleaningStatusService` | Protected mobile commands; validate property, role, task state, and assigned staff before calling existing services. |
| Live updates | Authenticated, property-scoped `HotelOperationsHub` and publisher | Mobile reconnect/refetch behavior. SignalR is a hint that data changed, not a replacement for API reads. |

**Important security finding:** the current `TenantContext` can return a default property when a user has no active membership. New mobile endpoints must reject that case for normal staff, not interpret the fallback as authorization. Keep this in the implementation checklist and tests.

**Workflow gaps to resolve before mobile writes:** tasks currently store `AssignedTo` as a name rather than a stable staff user ID; `CompleteCleaningTaskAsync` and `InspectTaskAsync` do not themselves enforce the caller's assignment/role or every expected prior task state. The web controller checks the property before calling them, but mobile endpoints must add those checks explicitly. The current web `InspectTask` action allows the broad `Housekeeping` role; agree a distinct supervisor permission before the app exposes inspection approval.

## Screens and data contract

| Screen | Minimum data | Action |
| --- | --- | --- |
| Sign in | Username/password entry, session state | Sign in; sign out; handle expired/revoked session. |
| Property picker | Authorized property ID, name, location/tenant label | Choose one property; persist selection for the session. |
| Home | Business date, arrivals, departures, dirty rooms, tasks awaiting inspection | Open relevant queue; refresh. |
| Arrivals | Booking ID, guest display name, arrival/departure, room type/assignment, booking status | Open detail. No check-in mutation in this first slice. |
| Rooms | Room ID/name, floor/type, occupancy, cleaning status, active task | Filter by floor/status; open task. |
| My tasks | Task ID, room, type, priority, status, assignee, created/started time | Start or complete only an eligible assigned task. |
| Inspection queue | Completed task, room, cleaner, notes | Authorized supervisor passes or fails inspection. |

Do not send guest phone, ID document, payment, or private staff notes to screens that do not need them. Every response must include `propertyId` and server-generated action flags where an action is available.

## Proposed API contract

These are **proposed routes**, not claims that they already exist. Final names should be agreed in the first PR. All routes require authenticated staff identity and property authorization. Write routes require a safe mobile authentication scheme before exposure; cookie-authenticated cross-site writes need anti-forgery protection.

| Method and route | Returns or changes | Access |
| --- | --- | --- |
| `POST /api/v1/staff/auth/login` | Access/refresh session under the selected auth design | Staff account |
| `POST /api/v1/staff/auth/refresh` | Rotated session | Valid refresh session |
| `POST /api/v1/staff/auth/logout` | Revokes device session | Signed-in staff |
| `GET /api/v1/staff/me` | Display name, roles, allowed properties, active property | Signed-in staff |
| `GET /api/v1/staff/dashboard?propertyId=` | Small operational counts and business date | Authorized property |
| `GET /api/v1/staff/arrivals?propertyId=&date=` | Paginated arrivals | FrontDesk, Manager/Admin |
| `GET /api/v1/staff/rooms?propertyId=&floor=&status=` | Room board | FrontDesk, Housekeeping, Manager/Admin |
| `GET /api/v1/staff/housekeeping/tasks?propertyId=&scope=mine` | Assigned/inspection tasks | Housekeeping, Manager/Admin |
| `POST /api/v1/staff/housekeeping/tasks/{id}/start` | Task becomes InProgress; room becomes Cleaning when valid | Assigned cleaner or authorized manager |
| `POST /api/v1/staff/housekeeping/tasks/{id}/complete` | Task becomes Completed; room awaits inspection | Assigned cleaner or authorized manager |
| `POST /api/v1/staff/housekeeping/tasks/{id}/inspect` | Pass → Clean; fail → Dirty/re-cleaning | Authorized supervisor |

For writes, include a stable `Idempotency-Key` and return the updated task and room statuses. Use explicit error responses: `401` no session, `403` no role/property access, `404` task/room absent from authorized scope, `409` invalid or stale transition, and `400` malformed input. Do not return success if a transition fails.

## Build order and PR-sized tasks

1. **Contract and auth decision:** agree mobile framework, device support, API payloads, and whether mobile uses the JWT/rotating-refresh-token design in `MOBILE_AUTH_STRATEGY.md`. Draw login and property picker screens. Deliver an API schema and security test cases before write endpoints.
2. **Session and property selection:** implement mobile auth and authorized property list. Test inactive user, revoked session, no membership, suspended property, and cross-property ID tampering.
3. **Read-only operational screens:** deliver home, arrivals, room board, and task lists using real property-scoped API data. Include loading, empty, offline, and error states.
4. **Cleaning commands:** start and complete existing tasks through the application service. Check assignment, role, state, and property before each command. Add duplicate-tap/retry tests.
5. **Inspection and front desk refresh:** supervisor passes/fails inspection; front desk room board updates after refresh or property-scoped SignalR notification. Test that completion alone never changes the room to Clean.
6. **Pilot and release:** run the app on actual target devices, weak/absent network, expired sessions, two simultaneous staff users, and a property with no tasks. Record screenshots, test results, and any remaining issues.

## Acceptance demo

Use a staging property with two rooms and separate housekeeping, supervisor, and front-desk accounts:

1. A front-desk user sees Room 101 as Dirty.
2. The housekeeper sees only authorized tasks, starts Room 101, and completes it.
3. Front desk sees **Awaiting inspection**, not Clean.
4. The supervisor passes inspection.
5. Front desk sees Room 101 as Clean after refetch/reconnect.
6. A user from another property cannot retrieve or mutate the task by changing its ID or `propertyId`.
7. Repeat the completion request; the room and audit history remain correct without duplicate effects.

## Definition of done for every task

The change uses existing domain services, has server-side role/property checks, returns clear API errors, includes focused tests for the new security or state boundary, and does not break the existing web workflow. Each PR includes a short demo and states what was tested. No mobile screen is considered complete with hard-coded sample data.
