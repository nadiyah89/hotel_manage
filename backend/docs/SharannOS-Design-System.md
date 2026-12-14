# SharannOS product system

## Foundation

Operational surfaces are warm white (#FCFBF8), canvas ivory (#F4F3EF), ink charcoal (#242925), secondary text stone (#65706A), borders (#DFE3DD). Brass (#987B43) is an accent, never body text on white. Pine (#254D40) is the primary action. Maroon (#782E40) connects the existing logo to hospitality without ornament. Semantic states: clean green, occupied blue, dirty amber, maintenance red, inspected teal. Every state includes text; color is supplementary.

Use the installed system sans-serif stack, 14px body, 13px tables, 12px metadata, 16px section headings, 28px page headings. Login may use a restrained serif heading. No negative letter spacing. Spacing scale: 4, 8, 12, 16, 24, 32, 48px. Controls 40px high; touch targets at least 44px. Radius: 4px inputs, 6px buttons and room tiles, 8px dialogs. Surfaces are unframed sections separated by rules. Shadow only for elevated menus/dialogs: 0 12px 40px #24292518.

## Components

- Icons: existing Font Awesome, 16px navigation, 18px actions. Icon-only controls have accessible names and hover titles.
- Buttons: pine primary, outlined secondary, text tertiary, red destructive. Pending state disables only the submitted command. Never imply a payment succeeded before persistence.
- Inputs: visible labels, focus ring, inline validation, autocomplete, numeric constraints. Errors stay visible. Required fields use native validation plus server validation.
- Tables: sticky readable headers, row separators, tabular numbers, horizontal scroll in a contained region. Empty rows explain the absence of records. No invented operational data.
- Status chips: compact text with a semantic dot, no oversized pills. Unknown cleaning status is explicitly Uninspected.
- Dialogs: native dialog, focus containment, Escape, explicit close, restore focus. Destructive financial operations require a clear amount and confirmation.
- Drawers: right edge, 440px desktop, full available width mobile. Room context, guest, balance, housekeeping and deep links together.
- Navigation: 248px sidebar, scroll independent of workspace. Groups use native details, current group open, active route highlighted. Mobile uses a dismissible overlay; no hover flyouts.
- Command palette: Ctrl/Cmd+K, rooms/guests/actions, keyboard navigation, approved application queries only. Search never executes mutations; room status changes require an explicit submit.
- Charts: accessible numeric labels and data table equivalents. No synthetic revenue or forecasts. Empty series retain axes/space and an empty-state message.
- Notifications: inline success/error role=status/alert. Skeletons only while actual requests are in flight. No blocking full-screen spinner.

## Motion

150ms control color/focus, 200ms drawers and status changes, 200ms first-load section entrance. No repeated entrance on polling or filtering. Occupancy width and revenue bars ease over 200ms. Interaction remains available. All animations/transitions are disabled under prefers-reduced-motion.

## Screen contract

| Screen | Primary experience | Context/action |
| --- | --- | --- |
| Login | Suite photograph and quiet credential form | Reset password; hide unavailable providers |
| Command Center | Live metrics, room board, arrivals/departures, attention | Room drawer and creation actions |
| Reservation calendar | Rooms x seven dates, real bookings | Previous/next week, booking creation |
| Booking creation | Guest, room, dates, party | Validate capacity and overlap on server |
| Availability | Filter room inventory | Room detail, create reservation |
| Room board | Status tiles grouped by floor | Room drawer |
| Guest profile | Contact and stay history | Stay folio |
| Check-in | Guest identity, stay and room | Confirm validated stay |
| Check-out | Stay folio, outstanding balance | Settle before departure, mark dirty |
| Housekeeping | Cleaning state and assignments | Explicit audited state transition |
| Restaurant POS | Menu with quantities and order summary | Server-priced order |
| Room service | Kitchen queue | Order status transitions |
| Billing | Stay folios, collected and due | Open invoice/payment |
| Invoice | Print-friendly property and stay bill | Print, payment |
| Payment | Balance and payment method | Persist receipt; no fake gateway |
| Staff | Existing account directory | Add/edit staff |
| Roles | Actual role membership | Admin-only management |
| Reports | Real stay and order aggregates | CSV export |
| Revenue | Defined booked/collected values | Never label advances as earned revenue |
| Settings | Property, account and integration state | Actual configured services |

## Responsive and accessibility

Desktop 1280+: full sidebar and two-column command center. Tablet 768-1279: compact room grid, contained table scroll. Below 960: sidebar drawer, stacked panels and form groups. Below 600: single-column controls and dialogs. Preserve visible labels and room statuses. Focus indicators, keyboard operation, reduced motion, native dialogs and live error feedback are required.

## Backend rollout

Keep MVC/Razor and existing entities. Introduce Application services and Domain operational records incrementally. Existing controllers remain compatible. New mutations use antiforgery, authorization, validation and transactions. Never run demo-data overwrites in production. Use explicit database upgrade commands and backups for an existing database. AI Concierge remains a later phase: authenticated approved query services, no raw SQL access.
