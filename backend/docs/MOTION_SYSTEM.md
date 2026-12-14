# SharannOS Formal Motion & Animation System

> **Design Authority**: Antigravity  
> **Motion Mandate**: Purposeful, Atmospheric, Non-Blocking, 60–120 FPS Performance.

---

## 1. Motion Principles

1. **Informational & Functional**:
   Every animation must communicate a tangible operational change (e.g. room status changing, payment settled, priority alert, spatial depth). Gratuitous or decorative movement for its own sake is strictly forbidden.
2. **Never Block the User**:
   Data mutations and backend calls happen asynchronously in parallel with UI feedback. An attendant or front-desk clerk must never wait for an animation to finish before clicking the next action.
3. **Hardware Acceleration Strictness**:
   Animations must strictly animate GPU-composited properties: `transform` (`translate3d`, `scale`, `rotate`) and `opacity`. Animating layout triggers (`width`, `height`, `margin`, `padding`, `top`, `left`) is prohibited.
4. **Progressive Enhancement & Skippability**:
   Longer cinematic sequences (such as the login door opening sequence) are fully skippable via keyboard `Escape` or screen tap.

---

## 2. Timing Tiers & Easing Curves

```css
:root {
  /* Duration Tiers */
  --duration-micro: 120ms;       /* 100 - 180ms: Micro-interactions */
  --duration-component: 240ms;   /* 180 - 300ms: Modal reveals, dropdowns, card expansion */
  --duration-panel: 350ms;       /* 250 - 450ms: Sidebar drawers, screen transitions */
  --duration-cinematic: 800ms;   /* 600 - 1200ms: Atmospheric scenes, camera glides, door opens */

  /* Easing Curves */
  --ease-out-luxury: cubic-bezier(0.16, 1, 0.3, 1);    /* Smooth deceleration for entrants */
  --ease-in-luxury: cubic-bezier(0.7, 0, 0.84, 0);     /* Swift acceleration for exits */
  --ease-in-out-luxury: cubic-bezier(0.65, 0, 0.35, 1);/* Symmetric motion for modal flips */
  --ease-spring-subtle: cubic-bezier(0.34, 1.56, 0.64, 1); /* Subtle tactile response */
}
```

### Motion Tier Breakdown

| Motion Tier | Target Elements | Timing Range | Easing | Purpose |
| :--- | :--- | :--- | :--- | :--- |
| **Tier 1: Micro-Interactions** | Button clicks, toggles, tab clicks, badge pulses, checkmarks | `100ms – 180ms` | `--ease-out-luxury` | Confirms user tactile intent with immediate tactile feedback. |
| **Tier 2: Component Transitions** | Dropdown menus, tooltips, dialogs, card state changes | `180ms – 300ms` | `--ease-out-luxury` | Smooth spatial manifestation of new context. |
| **Tier 3: Page / Drawer Transitions** | Slide-over folios, navigation switches, room board filters | `250ms – 450ms` | `--ease-in-out-luxury`| Maintains mental model of location and spatial continuity. |
| **Tier 4: Cinematic Sequences** | Architectural door unlock, corridor camera movement | `600ms – 1200ms` | Custom multi-stage GSAP / Web Animations | Establishes the luxury emotional WOW factor upon login or room exploration. |

---

## 3. Operational State Motion Choreography

The motion system directly maps to backend state transitions:

1. **Room Cleanliness Transition (`Dirty -> Cleaning -> Inspected -> Clean`)**:
   * Attendant begins cleaning: State chip shifts from amber to purple with a subtle horizontal sweep (200ms).
   * Supervisor inspects and approves: Chip shifts from cyan to vibrant emerald green with an expanding subtle glow ring (300ms).
2. **Folio Settle & Invoice Seal**:
   * Outstanding balance reaches `0.00`: Balance text animates count-down, changes color to emerald, and an authoritative "SETTLED" badge scales in with spring physics (`--ease-spring-subtle`, 240ms).
3. **High-Priority Housekeeping & VIP Alerts**:
   * Overdue SLA or VIP arrival: Card border emits a calm, slow-breathing amber/brass ambient pulse (duration 2.4s, loop) rather than obnoxious blinking.

---

## 4. Accessibility & Performance Modes

### Reduced Motion (`prefers-reduced-motion: reduce`)
```css
@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after {
    animation-duration: 0.01ms !important;
    animation-iteration-count: 1 !important;
    transition-duration: 0.01ms !important;
    scroll-behavior: auto !important;
  }
}
```
In reduced motion mode:
* The login architectural door sequence is bypassed; the user transitions instantly to the Command Center upon authentication.
* Modals appear with immediate 100% opacity without scaling or sliding.
* Charts render their final state instantly without progressive sweep animations.
