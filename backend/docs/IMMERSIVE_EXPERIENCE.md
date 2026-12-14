# SharannOS Immersive & 3D Experience Architecture

> **Design Authority**: Antigravity  
> **Visual Dimension**: WebGL / Three.js / CSS 3D Layering  
> **Core Principle**: Visual Wonder as an Enhancement — Never a Barrier to Speed.

---

## 1. Dual-Layer Navigation Architecture

SharannOS employs a strict dual-layer navigation model:

```
┌────────────────────────────────────────────────────────────────────────┐
│                        SHARANNOS APP SHELL                             │
├───────────────────────────────────┬────────────────────────────────────┤
│   PRIMARY OPERATIONAL LAYER       │     IMMERSIVE VISUAL LAYER         │
│   (Default: High-Speed 2D)        │     (Optional Enhancement)         │
│   - High-density room grid        │     - WebGL / Three.js Canvas      │
│   - Instant search & filters      │     - Architectural Door Sequence  │
│   - Tabular folios & ledgers      │     - Spatial Corridor Navigation  │
│   - Keyboard shortcuts & speed    │     - Room 3D Perspective          │
└───────────────────────────────────┴────────────────────────────────────┘
```

Staff can toggle seamlessly between **Standard View** (fast 2D grid/list) and **Immersive View** via a header control (`Alt + V`). Daily high-volume front-desk and housekeeping tasks remain blisteringly fast in 2D mode, while executive reviews, guest-facing presentations, and property tours leverage the cinematic 3D viewport.

---

## 2. Technology Stack & Isolation Boundary

* **Rendering Engine**: Three.js (r160+) or WebGL lightweight canvas renderer, isolated inside dedicated presentation components (`<HotelSceneCanvas />`).
* **Geometry Format**: Binary glTF (`.glb`) compressed with Draco mesh compression and KTX2 / Basis Universal GPU textures to maintain bundle sizes < 3 MB.
* **Camera Animation**: GSAP (GreenSock) or Web Animations API for smooth camera splines.
* **Separation of Concerns**: The 3D scene receives authoritative domain state as pure data props (e.g. `room.id`, `room.cleaningStatus`, `room.isOccupied`). The 3D canvas **never** makes database queries or calculates state.

---

## 3. Cinematic Login Entrance Sequence

```
1. Cold Load:
   - Camera positioned 4 meters from grand mahogany double doors with brushed brass handles.
   - Ambient warm lighting (2700K point lights) casts soft floor reflections.
   - Login card floats with subtle depth in the foreground.

2. Auth Validation:
   - User enters credentials.
   - Backend returns 200 OK + JWT Bearer Token.

3. Door Opening Choreography (Duration: 850ms):
   - [0ms - 150ms]: Door handle rotates down 15 degrees with tactile click audio/visual.
   - [100ms - 400ms]: Latch releases; warm light spill widens between the meeting stiles.
   - [200ms - 850ms]: Both doors swing inward with natural damping.
   - [350ms - 850ms]: Camera smoothly trucks forward through the doorway into the Command Center.
   - Instant Escape: Tapping the screen or pressing ESC immediately cuts to the Command Center.
```

---

## 4. Corridor to Room Spatial Navigation

When exploring rooms in Immersive Mode:
1. **Corridor Traversal**: The camera glides down a stylized, warm-lit hotel corridor.
2. **Room Selection**: Hovering or selecting Room 204 causes the camera to smoothly rotate and approach Door 204.
3. **Room Door Plate**: The room number glows subtly in brass.
4. **Door Open & Context Reveal**: The door swings open to reveal an architectural cutaway view displaying:
   * Current room state (Clean, Occupied, Dirty).
   * Resident guest badge (where authorized).
   * Live folio summary.
   * Action buttons: Check-In, Assign Housekeeping, Post Room Service, View Bill.

---

## 5. AI-Generated Hotel Visual Universe Standards

To prevent visual discordance or generic AI imagery:
* **The Master Style Guide**: All visual assets (room renders, concept textures, public website photography) conform to a single fictional property: **"The Grand Sharann, Udaipur"** (Heritage luxury palace combined with sleek contemporary architectural finishes).
* **Lighting Key**: Warm 2700K golden hour or atmospheric dusk lighting. High contrast with deep slate shadows. No harsh flat white illumination.
* **Material Consistency**: Every room render features consistent dark honed slate flooring, natural fluted walnut paneling, and warm satin brass fittings.
* **No Procedural Hallucination**: AI is used strictly to produce static pre-rendered texture atlases and visual backgrounds; operational UI data is always real and database-backed.

---

## 6. Progressive Performance Modes

| Performance Tier | Visual Capabilities | Target Hardware | Frame Rate Target |
| :--- | :--- | :--- | :--- |
| **Tier 1: Full Cinematic** | Full WebGL shaders, dynamic point lights, Three.js 3D doors & corridors | Modern Desktops, iPads, Flagship Mobile | 60 – 120 FPS |
| **Tier 2: Standard Luxury** | High-res 2D photography, CSS 3D transforms, GPU-accelerated motion | Standard Laptops, Mid-range Mobile | 60 FPS |
| **Tier 3: Reduced Motion** | Zero camera translation, instantaneous fades, static architectural imagery | Accessibility Users, Battery Saver | Immediate (< 50ms) |
| **Tier 4: Low-Power / Fallback** | WebGL canvas unmounted, lightweight CSS base palette | Rugged Housekeeping Android tablets | Instant (< 20ms) |
