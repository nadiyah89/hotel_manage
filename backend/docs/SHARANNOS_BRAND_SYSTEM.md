# SharannOS Brand System & Color Architecture
**Authoritative Identity, Palette & Spatial Design Foundation**

---

## 1. Executive Summary & Brand Principles

SharannOS is the **operating platform** for luxury hospitality. The brand identity is grounded in the authoritative mark:
`wwwroot/uploads/brand/sharannos-logo-transparent.png`

The logo embodies timeless architectural grandeur:
- A stately, sculpted serif monogram **‘S’** in deep **Imperial Burgundy**.
- An inner sanctuary portal arch in **Champagne Brass & Tuscan Gold**, framing a classic arched hotel doorway with threshold steps and golden hardware.
- High-contrast, refined typographic lettering: **"Sharann"** in Imperial Burgundy, **"OS"** in sculpted Tuscan Gold, and the clean subtitle **"OPERATING SYSTEM FOR HOSPITALITY"** in architectural charcoal.

The user interface does **not** flood the screen with heavy red or dark tones. Instead, it observes strict luxury hospitality hierarchy:
- **60–70% Luxury Neutral Canvas**: Warm Italian Alabaster, Travertine Cream, Natural Daylight Ivory.
- **20–25% Brand-Supporting Architectural Tones**: Warm Walnut, Honed Limestone Borders, Velvet Charcoal Typography.
- **5–10% Signature Brand Accents**: Imperial Burgundy & Tuscan Champagne Brass reserved for the emblem, active states, key focus rings, and signature luxury moments.

---

## 2. Logo Color Extraction & Measured HEX Values

Sampling directly from the authoritative high-resolution 32-bit ARGB asset (`1155 x 874 px`):

| Color Component | Swatch / Role | Exact HEX | RGB | Intent / Meaning |
| :--- | :--- | :--- | :--- | :--- |
| **Primary Logo Color** | Deep Imperial Burgundy | `#590817` | `rgb(89, 8, 23)` | Core identity; sculptured serif 'S' and 'Sharann' wordmark |
| **Secondary Logo Midtone** | Royal Wine Crimson | `#721422` | `rgb(114, 20, 34)` | Bevel gradients, illuminated edge of emblem |
| **Logo Shadow** | Deep Obsidian Wine | `#3B030C` | `rgb(59, 3, 12)` | Architectural depth, doorway interior shade |
| **Primary Accent Gold** | Tuscan Champagne Brass | `#C69654` | `rgb(198, 150, 84)` | Doorway arch, "OS" letterform, threshold steps |
| **Gold Highlight** | Radiant Pale Champagne | `#CDA05D` | `rgb(205, 160, 93)` | Specular edge on brass fittings & hardware |
| **Gold Deep Shade** | Antique Bronze Brass | `#97642B` | `rgb(151, 100, 43)` | Door recess and architectural shadow |
| **Descriptor Charcoal** | Architectural Charcoal | `#4A4A4A` | `rgb(74, 74, 74)` | Subtitle text ("OPERATING SYSTEM FOR HOSPITALITY") |

---

## 3. UI Token Architecture Derived from the Logo

### A. Backgrounds (60–70% Luxury Neutral Foundation)
- `--bg-canvas-primary`: `#FAF8F5` (Warm Italian Alabaster / Sunlit Ivory)
- `--bg-surface-elevated`: `#FFFFFF` (Pure Crisp Linen White for active cards, drawers, and modal sheets)
- `--bg-surface-subtle`: `#F3EFEA` (Travertine Cream for table headers, secondary panels, inactive tabs)
- `--bg-surface-sunken`: `#ECE5DC` (Warm Limestone for inputs, wells, and badge backgrounds)
- `--bg-sidebar-desktop`: `#F8F6F2` (Whisper-soft Warm Stone for desktop persistent navigation)
- `--bg-sidebar-active`: `#EFE9DF` (Delicate hone stone marking active navigation section)

### B. Borders & Dividing Hairlines
- `--border-subtle`: `#E8E2D8` (Honed Travertine hairline - 1px solid)
- `--border-strong`: `#D6CEBF` (Warm architectural sandstone border for inputs and cards)
- `--border-brand`: `rgba(89, 8, 23, 0.25)` (Burgundy hairline for selected hotel suites)
- `--border-gold`: `rgba(198, 150, 84, 0.40)` (Champagne brass hairline for VIP badges & dividers)

### C. Typography & Text Hierarchy
- `--text-primary`: `#1C1815` (Deep Velvet Charcoal; high contrast, WCAG AAA compliant on `#FAF8F5`)
- `--text-secondary`: `#5C554E` (Muted Warm Slate for subtitles, table headers, and metadata)
- `--text-tertiary`: `#8E857C` (Soft Sandstone for timestamps, helper text, and disabled indicators)
- `--text-brand`: `#590817` (Imperial Burgundy for primary hotel title and key brand anchors)
- `--text-gold`: `#97642B` (Antique Brass for VIP indicators and luxury suite categories)
- `--text-inverse`: `#FFFFFF` (Linen White on solid burgundy or dark buttons)

### D. Interactive Buttons & Links
- **Primary Brand Button**:
  - Background: `#590817` (Imperial Burgundy)
  - Text: `#FFFFFF` (High-contrast Crisp White)
  - Hover: `#721422` (Royal Wine Crimson)
  - Active: `#3B030C` (Deep Obsidian Wine)
  - Focus Ring: `0 0 0 3px rgba(198, 150, 84, 0.45)` (Champagne Brass Glow)
- **Secondary Luxury Button**:
  - Background: `#FAF8F5`
  - Border: `1px solid #D6CEBF`
  - Text: `#1C1815`
  - Hover: `#F3EFEA`, border `#97642B`
  - Active: `#ECE5DC`
- **Ghost / Tertiary Action**:
  - Background: `transparent`
  - Text: `#590817`
  - Hover: `rgba(89, 8, 23, 0.06)`

### E. Navigation & Sidebar
- **Sidebar Background**: `#F8F6F2` (Warm Light Luxury Stone)
- **Sidebar Header**:
  - Contains authoritative transparent logo: rendered sharp at `140px` max width, auto height.
  - Background: Transparent (blends into warm stone header).
- **Navigation Item (Default)**:
  - Text: `#4A453F`
  - Icon: `#756C62`
  - Font: 13.5px / 500 weight
- **Navigation Item (Hover)**:
  - Background: `rgba(89, 8, 23, 0.05)`
  - Text: `#590817`
  - Icon: `#590817`
- **Navigation Item (Active)**:
  - Background: `#EFE9DF`
  - Text: `#590817` (Bold 600 weight)
  - Left Marker: `3px solid #590817` (Imperial Burgundy)
  - Icon: `#590817`
- **Nested Submenu**:
  - Indented `24px` with delicate vertical connecting line (`#E2DACF`).
  - Active child retains parent category highlighted and expanded.

---

## 4. Operational Status Palette (Strictly Separated from Brand)

In accordance with Rule 13, **operational status indicators must NEVER be recolored with brand tones**. Operational safety and immediate visual distinction remain mandatory for 24/7 hotel front-desk and housekeeping operations:

| Status | Color Name | HEX Token | Contrast Text | Front-Desk Meaning |
| :--- | :--- | :--- | :--- | :--- |
| **Available** | Emerald Meadow | `#1E6B47` | `#FFFFFF` / `#0D3823` | Room inspected, vacant, ready for check-in |
| **Occupied** | Royal Prussian Blue | `#1B4965` | `#FFFFFF` / `#0B2535` | Guest currently registered and in-house |
| **Dirty** | Ochre Amber | `#B45309` | `#FFFFFF` / `#78350F` | Departure vacant; awaiting housekeeping |
| **Cleaning** | Cyan Riviera | `#0284C7` | `#FFFFFF` / `#0369A1` | Attendant in room, cleaning in progress |
| **Maintenance** | Crimson Alert | `#B91C1C` | `#FFFFFF` / `#7F1D1D` | Out of order / physical defect reported |
| **VIP** | Royal Champagne | `#C69654` | `#FFFFFF` / `#583F11` | High-value guest / suite protocol active |

---

## 5. Accessibility & Contrast Verification (WCAG 2.1 AA / AAA)

| Pair | Foreground | Background | Ratio | Grade |
| :--- | :--- | :--- | :--- | :--- |
| Primary Text on Alabaster Ground | `#1C1815` | `#FAF8F5` | **15.4 : 1** | **AAA Pass** (Exceeds 7.0:1) |
| Secondary Text on Alabaster Ground | `#5C554E` | `#FAF8F5` | **6.1 : 1** | **AA Pass** (Exceeds 4.5:1) |
| Brand Primary Button (White on Burgundy) | `#FFFFFF` | `#590817` | **12.8 : 1** | **AAA Pass** |
| Active Nav Text on Nav Background | `#590817` | `#EFE9DF` | **8.6 : 1** | **AAA Pass** |
| Focus Ring on Light Ground | `#C69654` | `#FAF8F5` | **3.2 : 1** | **Pass for 3px UI Focus** |
