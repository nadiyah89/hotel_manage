# SharannOS Luxury UI System Specification

> **Design Authority**: Antigravity  
> **Brand Identity**: Cinematic Luxury Hotel Operating System  
> **Core Mandate**: WOW Experience + Uncompromising Operational Speed.

---

## 1. Brand & Visual Direction

SharannOS is designed to evoke the sensory atmosphere of entering and operating a world-class luxury boutique hotel. 
It rejects the visual cliches of generic SaaS (purple gradients, cartoonish illustrations, harsh neon, excessive glassmorphism, or flat Bootstrap tables). Instead, it embraces an **architectural, warm, tactile, and grounded aesthetic**:

* **Materials & Textures**: Honed dark limestone (obsidian/slate), brushed satin brass, warm oiled walnut, soft architectural downlighting, fine linen textures, subtle edge bevels.
* **Atmosphere**: Calm, sophisticated, quiet luxury, high-contrast readability, cinematic depth.
* **Speed Invariant**: Every operational action (check-in, check-out, charge posting, payment, housekeeping dispatch) must be executable in < 2 clicks and < 200ms UI response time. Visual spectacle never impedes operational throughput.

---

## 2. Color Palette & Design Tokens

```css
:root {
  /* Surface & Background Hierarchy */
  --surface-canvas: #0D0E11;        /* Deep obsidian black - foundational canvas */
  --surface-base: #14161C;          /* Dark architectural slate - card base */
  --surface-elevated: #1B1E26;      /* Elevated panels, dropdowns, modals */
  --surface-highlight: #242934;     /* Active/hover card state */
  --surface-overlay: rgba(13, 14, 17, 0.85); /* Blurred cinematic backdrops */

  /* Architectural Metallic & Accent Tones */
  --brass-50: #FAF6ED;
  --brass-100: #F3EBD6;
  --brass-200: #E6D4AA;
  --brass-300: #D4BA7A;             /* Primary luxury accent (satin champagne brass) */
  --brass-400: #BA9D58;
  --brass-500: #9E813E;             /* Borders, subtle dividers */
  --brass-900: #3D3014;

  /* Typography & Readability */
  --text-primary: #F8F9FA;          /* Crisp high-contrast reading text */
  --text-secondary: #A0A5B5;        /* Metadata, labels, secondary details */
  --text-tertiary: #686E7E;         /* Placeholders, disabled states */
  --text-accent: var(--brass-300);

  /* Authoritative Operational State Badges */
  --state-clean: #10B981;           /* Emerald: Ready for sale, inspected */
  --state-clean-bg: rgba(16, 185, 129, 0.12);
  --state-occupied: #3B82F6;        /* Royal Blue: Resident guest in-house */
  --state-occupied-bg: rgba(59, 130, 246, 0.12);
  --state-dirty: #F59E0B;           /* Amber: Turnaround required */
  --state-dirty-bg: rgba(245, 158, 11, 0.12);
  --state-cleaning: #8B5CF6;        /* Iris Purple: Attendant actively cleaning */
  --state-cleaning-bg: rgba(139, 92, 246, 0.12);
  --state-inspected: #06B6D4;       /* Cyan: Cleaned, awaiting supervisor check */
  --state-inspected-bg: rgba(6, 182, 212, 0.12);
  --state-maintenance: #EF4444;     /* Crimson: Out of inventory / engineering hold */
  --state-maintenance-bg: rgba(239, 68, 68, 0.12);

  /* Borders & Shadows */
  --border-subtle: rgba(255, 255, 255, 0.06);
  --border-accent: rgba(212, 186, 122, 0.25);
  --shadow-sm: 0 2px 4px rgba(0, 0, 0, 0.3);
  --shadow-md: 0 8px 24px rgba(0, 0, 0, 0.45);
  --shadow-lg: 0 16px 48px rgba(0, 0, 0, 0.65);
}
```

---

## 3. Typography & Hierarchy

SharannOS couples an architectural luxury serif display with a high-legibility geometric sans-serif for operational numbers and tables:

* **Display & Brand Headings**: `Playfair Display` or `Cinzel` (400, 600) — Used sparingly for login entrance, property names, and executive report titles.
* **Operational Interface & Body**: `Plus Jakarta Sans` or `Inter` (400, 500, 600, 700) — High x-height, clear numeric tabular spacing.
* **Monospace Financial Numerics**: `JetBrains Mono` or tabular figures (`font-variant-numeric: tabular-nums`) — Guarantees perfect alignment in ledger tables, folios, and invoices.

---

## 4. Spacing & Structural Grid

* **Base Unit**: 4px.
* **Scale**: `xxs: 4px`, `xs: 8px`, `sm: 12px`, `md: 16px`, `lg: 24px`, `xl: 32px`, `xxl: 48px`, `hero: 64px`.
* **Container Grid**: 12-column responsive fluid grid with 24px gutters on desktop; 8-column on tablet; 4-column on mobile.

---

## 5. Component Library Standards

1. **Buttons**:
   * *Primary*: Solid brass gradient (`linear-gradient(135deg, #D4BA7A, #BA9D58)`), obsidian text, subtle hover lift (2px), active scale (0.98).
   * *Secondary / Outline*: Transparent, 1px brass border (`--border-accent`), brass text.
   * *Ghost / Utility*: Borderless, hover surface highlight (`--surface-highlight`).
   * *Destructive / Void*: Crimson outline (`--state-maintenance`), red text with explicit confirmation.
2. **Cards**:
   * Dark honed stone background (`--surface-base`), 1px subtle border (`--border-subtle`), 12px border radius, subtle hover glow.
3. **Pills & Status Chips**:
   * Compact 24px height, uppercase 11px font, rounded-full, distinct background tint + solid dot indicator.
4. **Data Tables (Folios / Invoices / Bookings)**:
   * Sticky table headers with subtle backdrop blur.
   * Alternating row opacity, hover row highlight.
   * Right-aligned tabular numeric columns for quantities, unit prices, tax, and net totals.

---

## 6. Comprehensive Section Specifications (Items 16–32)

### 16 & 17. Login Storyboard & Architectural Door Opening Sequence
* **Stage 1 (Entrance)**: The screen presents a warm, dimly lit luxury hotel entrance foyer with dark mahogany/bronze architectural double doors. Soft light rays fall across the floor.
* **Stage 2 (Integrated Auth)**: The credential card is suspended seamlessly in the architectural scene, featuring brass accents and clean typography.
* **Stage 3 (Authentication)**: Upon form submission, the backend JWT is verified asynchronously.
* **Stage 4 (Unlocking Sequence)**:
  * The brass door handle clicks and lowers subtly (120ms).
  * A gentle golden light spills through the door seams (200ms).
  * The doors smoothly swing inward with spatial depth (600ms).
  * The camera glides forward through the opening into the illuminated SharannOS Command Center.
* **Operational Bypass**: A subtle "Press ESC or click to skip" is provided; login is instant for power users.

### 18. Command Center (Executive & Operational Cockpit)
* Replaces generic SaaS dashboards with an atmospheric hotel control room:
  * Top bar: Property selector, business date, live guest count, night audit status.
  * Central KPI band: Occupancy meter, RevPAR, ADR, and Today's Revenue with subtle counter rollups.
  * Operational Movement Matrix: Split view of Today's Arrivals, Departures, and In-House VIPs.
  * Quick Action Tray: Quick Check-In, Walk-In Booking, Room Turnaround, Express Invoice.

### 19 & 20. Room Board & Immersive Corridor Exploration
* **2D Operational View (Default)**: Visual room grid grouped by floor and wing. Color-coded borders indicate cleaning and occupancy states.
* **3D Corridor Mode (Enhancement)**: Staff can toggle "Corridor View". A spatial camera moves down the hotel corridor. Selecting Room 304 halts at the room door, displays the brass room number plate, and opens the door to reveal the active room state, resident guest details, folio balance, and housekeeping actions.

### 21. Reservation Timeline & Grid
* Multi-room Gantt-style timeline across calendar days.
* Drag-and-drop allocation (strictly validated server-side by `RoomAvailabilityService`).
* Visual indicators for confirmed, pending, checked-in, and departed stays.

### 22. Guest CRM & Profiles
* Complete guest stay ledger, total historical spend, preferences (high floor, extra pillow), VIP tier, and past complaints.

### 23. Housekeeping Operational Dispatch
* Real-time drag-and-drop board (`Dirty -> Cleaning -> Inspected -> Clean`).
* Attendant assignment with estimated turnaround time and priority flags (`High` for departing rooms with incoming arrivals).

### 24. F&B & Room Service Point of Sale
* Visual restaurant catalog with high-res food photography.
* Instant room bill posting with idempotency protection.

### 25. Folio Ledger & Invoicing Interface
* Single authoritative ledger view: room charges, extra guests, restaurant bills, laundry, adjustments, payments, refunds.
* Live balance banner (`IsSettled` green badge when balance <= 0).
* One-click print/download of official GST tax invoice (`INV-YYYY-XXXXX`).

### 26. Owner Mobile Application View
* High-density KPI cards: RevPAR, ADR, Occupancy %, Room Revenue vs Food Revenue, Month-to-Date Net Yield.
* Exception alert badges: VIP arrivals, open complaints, overdue service requests.
* Read-heavy, gesture-driven drilldowns with zero operational clutter.

### 27. Manager / Operations Mobile Application View
* High-velocity thumb-friendly layout: quick check-in scanner, room status toggles, task completion buttons.
* Role-governed view: Housekeepers see rooms only; Front Desk sees arrivals/folios; Managers see cross-department alerts.

### 28. Public Hotel Website Experience
* Cinematic guest-facing visual presentation: room showcases, virtual tours, dining reservations, direct booking engine invoking `RoomAvailabilityService`.

### 29. Checked-In Guest Digital Experience
* Mobile PWA accessed via in-room QR code:
  * In-room dining ordering with room folio charging.
  * Service requests: fresh towels, water, turn-down service, laundry.
  * Live folio balance review and express check-out notification.

### 30. Responsive Behavior Standards
* Fluid layouts scaling seamlessly from 375px mobile screens to 3840px 4K wall monitors.

### 31. Reduced-Motion Mode (`prefers-reduced-motion: reduce`)
* All 3D camera animations and cinematic door sequences are disabled. Transitions revert to instantaneous zero-duration state updates.

### 32. Low-Power Fallback Mode
* Disables WebGL shaders, real-time lighting calculations, and canvas physics on low-battery mobile devices or older hardware.
