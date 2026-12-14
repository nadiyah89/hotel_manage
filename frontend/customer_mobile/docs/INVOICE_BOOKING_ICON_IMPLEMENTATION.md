# Demo invoice PDF, Booking Details and launcher icon

Completed: 11 December 2026. Scope: frontend/customer_mobile only.

## Implemented

- My Bookings → Booking Details → **View Invoice → Generate PDF → Open PDF / Download PDF**.
- Actual local PDF generation using the selected booking's immutable document snapshot, original SharannOS logo and embedded offline fonts. No HTML-to-PDF service, network request, registration number or payment reference.
- Exact disclaimer: **DEMO INVOICE — NOT A VALID TAX INVOICE**. Invoice number is explicitly DEMO-INV-{local booking reference}.
- Hotel/address, booking reference/status, guest/contact, room/plan/dates/nights/party, charged and requested enhancements, stored quote tax components, totals, simulated paid/outstanding and payment state. Guest-supplied company/GSTIN appears only when actually supplied and is labelled unverified.
- Cancellation text is the existing legacy demo example, explicitly not a stored booking-specific accepted policy. No fees, refunds or booking rules were added.
- Explicit booking invoices exclude unrelated room-dining orders. Existing guest-folio mode retains room-billed dining; service estimates remain unposted. Snapshot totals are derived from integer-paise stored demo data.
- Android opening uses a suitable installed PDF viewer, a non-exported FileProvider, scoped content URI and temporary read permission. It never exposes file:// paths or the whole app cache.
- Download PDF invokes Android's system Save As picker. The user chooses Downloads or another accessible location. Success, cancellation, generation failure, unavailable viewer and save failure have distinct feedback/retry paths. No broad storage permission.
- Generate/open/save buttons prevent concurrent requests. Changed booking state invalidates the previously generated PDF.
- Booking Details now has an illustrative property photograph, burgundy status chip, copyable reference, responsive date cards, room/guest details, price breakdown, payment panel, policy/information and customer-appropriate actions. A fixed bottom **View Invoice** action stays accessible on small screens. Other screens keep their layouts.
- Launcher icons use the unchanged official logo proportionally, with transparent adaptive padding and ivory background. Standard icons: 48/72/96/144/192px. Adaptive canvas: 432px (108dp), logo width 184px (~46dp), within circle/rounded-square/square masks. No crop or AI replacement.

## Dependencies/assets

- Added exact pdf 3.13.1, a pure Dart package. pubspec.lock includes its 11 required transitive packages; no existing dependency upgrade was reported by pub.
- Embedded Lato Regular/Bold for PDF text and INR glyphs; they do not replace the app's runtime theme fonts. Source: [Google Fonts Lato](https://github.com/google/fonts/tree/main/ofl/lato). SIL Open Font License 1.1 is included at assets/fonts/OFL.txt. No runtime font download.
- Original assets/branding/logo.png remains SHA-256 **146DA5E20E3390093B42FE77742EC9358F731DB0E83763E92815EA13249AD119**.
- Flutter 3.50.0 stable / Dart 3.14.0 verified. Application ID remains com.sharannos.customer_mobile. No Gradle/AGP/Kotlin/SDK/signing changes were made.

## Verification

| Check | Actual result |
|---|---|
| flutter analyze --no-pub | **No issues found** after fixes |
| test/invoice_pdf_test.dart | **13 passed**: snapshot/amounts/folio; real PDF bytes; open/save channel contract; loading/duplicates; generation/viewer/save failures; cancellation feedback; stale PDF invalidation; 320/390px navigation; selected reference copy; 320px 1.5× text scrolling; status-appropriate actions |
| test/customer_ui_test.dart | **15 passed** existing customer navigation/booking/services regressions |
| test/demo_repository_test.dart | **22 passed** existing repository and updated density/safe-area branding checks |
| Combined focused run | **50 passed, 0 failed, 0 skipped** |
| Final compact-layout PDF regeneration test | **1 passed** after final spacing adjustment |
| Independent PDF inspection | pypdf verified selected booking and monetary text; PDFium rendered the final page for visual inspection. **One page, 442,550 bytes** in the verification fixture. Total ₹11,864 = ₹10,400 subtotal + ₹1,464 tax; simulated paid ₹11,864, outstanding ₹0 |
| Booking layout previews | Visually inspected widget-rendered 320px and 390px previews; 1.5× text scroll test passed. These are test renders, not phone screenshots |
| Launcher masks | Pixel-safe-area assertions and visual circle/rounded-square/square previews passed; original logo hash unchanged |
| Android debug build | **Passed**. Final APK: build/app/outputs/flutter-apk/app-debug.apk, **195,341,969 bytes (186.29 MiB)** |
| Merged debug manifest | Correct app ID; invoice FileProvider is exported=false/grantUriPermissions=true; no WRITE_EXTERNAL_STORAGE or MANAGE_EXTERNAL_STORAGE. Provider paths limit access to cache/demo_invoices/ |

Commands executed for the focused suite:

    flutter analyze --no-pub
    flutter test --no-pub --dart-define=WRITE_INVOICE_VERIFICATION=true test/invoice_pdf_test.dart test/customer_ui_test.dart test/demo_repository_test.dart --reporter expanded
    flutter build apk --debug --no-pub

Initial implementation checks found a PDF asset-loading error and an off-screen invoice-button test failure. Sequential asset loads and the fixed footer corrected these; the final runs above passed. An unsupported PDF theme argument and lint diagnostics were also corrected; no assertions were bypassed.

## Exact changed/new source files (25)

- pubspec.yaml
- pubspec.lock
- assets/fonts/Lato-Regular.ttf
- assets/fonts/Lato-Bold.ttf
- assets/fonts/OFL.txt
- lib/models/demo_invoice.dart
- lib/repositories/demo_invoice_pdf.dart
- lib/screens/extras_screens.dart
- lib/screens/bookings_screens.dart
- lib/widgets/components.dart
- android/app/src/main/AndroidManifest.xml
- android/app/src/main/kotlin/com/sharannos/customer_mobile/MainActivity.kt
- android/app/src/main/res/xml/invoice_paths.xml
- android/app/src/main/res/drawable/brand_launcher.png
- android/app/src/main/res/drawable/ic_launcher_foreground.xml
- android/app/src/main/res/values/brand_colors.xml
- android/app/src/main/res/mipmap-mdpi/ic_launcher.png
- android/app/src/main/res/mipmap-hdpi/ic_launcher.png
- android/app/src/main/res/mipmap-xhdpi/ic_launcher.png
- android/app/src/main/res/mipmap-xxhdpi/ic_launcher.png
- android/app/src/main/res/mipmap-xxxhdpi/ic_launcher.png
- test/demo_repository_test.dart
- test/customer_ui_test.dart
- test/invoice_pdf_test.dart
- docs/INVOICE_BOOKING_ICON_IMPLEMENTATION.md

Generated verification artifacts are under build/verification/: selected-booking-invoice.pdf, invoice-expected.json, invoice-page-1.png, booking-details-320.png, booking-details-390.png and launcher-masks.png. They are generated outputs, not application source. Standard Flutter/Gradle caches and build outputs were also refreshed by authorized tooling.

## Remaining limitations

- **No APK installation, ADB command or physical-device test was performed.** Actual installed PDF-reader launch and Android Save As interaction still need manual device acceptance. Automated tests verify the platform-channel contract/error paths; the APK build compiles the native implementation. Neither proves a viewer is installed on a particular phone.
- Download uses the system picker; it does not silently write into a hardcoded /sdcard folder. A user cancellation saves nothing and is not reported as success.
- This remains an in-memory local demo. PDF generation does not persist a booking, issue a real invoice, verify payment or change cancellation behavior. App restart still resets its local demo data.
- Guest-folio calculations preserve the existing local room-dining model; they are not an authoritative hotel ledger.
- The final fixture is one page; larger local content may paginate. Embedded Lato covers the supplied demo text/currency; this is not a guarantee of all world-script shaping.
- All backend, database, staff dashboard, Firebase, real payment and V1 files were untouched during this Flutter task. No Git operations.

