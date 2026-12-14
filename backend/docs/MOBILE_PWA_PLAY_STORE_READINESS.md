# SharannOS Mobile, PWA and Play Store Readiness

## Architecture Decision

SharannOS remains a single ASP.NET Core application with Razor UI, one authoritative database, and existing backend/domain services as the source of truth. The safest mobile strategy is:

1. Responsive staff and guest web experience for desktop, tablet and phones.
2. Installable PWA for staff devices and guest browser access.
3. Android Play Store packaging through Trusted Web Activity after production HTTPS, app links, push credentials and signing are available.

No Flutter, React Native, Capacitor or disconnected mobile business layer is introduced in this stage.

## Why PWA/TWA First

The product is server-authoritative and role based. A PWA/TWA keeps authentication, RBAC, antiforgery, QR protection, payment verification, folios, Night Audit and Business Date behavior in the existing verified application. It avoids duplicating workflows and reduces the risk of mobile clients drifting from hotel operations rules.

Use a native wrapper only if a future requirement cannot be met by PWA/TWA APIs, such as deeper device credential storage or native-only hardware integration.

## PWA Scope

Implemented:

- Web app manifest with start URL, scope, display mode, theme/background colors and app shortcuts.
- Mobile safe-area viewport support.
- Conservative service worker for static application assets and offline fallback.
- Online/offline banner for app-like network feedback.
- Mobile bottom navigation backed by existing authorized routes.

Not cached offline:

- Payments
- Folios and finance mutations
- Checkout
- Night Audit
- Guest request submission
- Food order submission
- Guest QR access pages
- Authentication pages

## Android Packaging Strategy

Recommended path: Trusted Web Activity after production hardening.

Required before Play Store release:

- Production HTTPS domain.
- `assetlinks.json` for Android App Links.
- TWA host package name, version code/version name and signing key.
- Launcher/adaptive icons and splash assets.
- Privacy policy and data safety disclosure.
- Camera and notification permission disclosures if enabled.
- Production secrets externalized; no secrets inside APK/AAB.

Debug APK/AAB were not produced in this repository because Android/TWA build tooling is not present here. The web application is prepared for PWA installation and TWA packaging.

## Push Notifications

Current status: future capability.

SharannOS does not currently have a verified push-notification backend. Future integration should create a server-side notification boundary for:

- New guest request
- New food order
- Room ready
- VIP arrival
- Payment exception
- Operational alert

Do not fake push without service credentials, device subscriptions, permission UX and delivery/audit handling.

## QR and Camera

Current QR security architecture remains unchanged. Future staff camera workflows can scan authorized QR/deep links and route to:

- Room
- Guest request
- Food order
- Guest portal preview

Every scanned URL must still pass authentication and authorization.

## Deep Links

Future app links should target server routes only:

- `/ManageRoom/Index` or a safe room detail route
- `/GuestBookings/Index`
- `/GuestServices/Index`
- `/FoodOrders/Kds`
- `/Finance/Index`

Deep links are navigation hints, not authorization.

## Website Boundary

The app exposes a property-configurable Hotel Website navigation option using `CompanyProfile.Web`. Public website content must remain separate from internal PMS controllers. Public pages may expose hotel, rooms, dining, spa, amenities, gallery, offers, contact, location and reservation entry. They must not expose folios, payments, housekeeping, Night Audit, internal room status or staff APIs.

## Security Notes

- Development admin password moved out of tracked development config and into local user-secrets.
- Production/staging secrets remain externalized.
- Service worker avoids sensitive routes.
- Existing auth, RBAC, antiforgery, DataProtection, QR and payment verification are preserved.
