# Customer Mobile App — API Readiness Audit

**Project Root:** `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS`  
**Target:** New Native Flutter Customer Mobile App  
**Audit Mode:** Strict Read-Only

---

## 1. Executive Summary & Readiness Verdict

**Current Backend Readiness for a Native Flutter Customer App: NOT READY (0 customer JSON APIs exist).**

The legacy `Dotnetdashboard` application (`.NET 8.0` ASP.NET Core MVC + EF Core `8.0.8`) has:
- **6 `[ApiController]` classes** under `Controllers/Api/`, **all strictly for Staff Mobile** (`StaffMobileAuthController`, `StaffMobileApiController`, `OwnerApiController`, `ManagerApiController`, `LaundryApiController`, `PropertyApiControllerBase`).
- **1 Webhook API controller** (`PaymentWebhookController`: `POST /api/payments/cashfree-webhook`).
- **Customer-facing workflows** (`BookingController`, `GuestPortalController`, `GuestController`) implemented exclusively as **server-rendered MVC actions** returning HTML `View(...)` / `RedirectToAction(...)`, relying on `TempData` cookies and `[ValidateAntiForgeryToken]`.

A dedicated `/api/v1/customer/*` and `/api/v1/public/*` JSON API layer must be added to `Dotnetdashboard` before the Flutter Customer App can operate.

---

## 2. Existing Usable Endpoints

### A. Directly Usable by Mobile / Infrastructure
| Method | Route | Purpose | Auth | Response |
|---|---|---|---|---|
| `GET` | `/health` | App health check | Anonymous | JSON health status |
| `GET` | `/health/db` | Database health check | Anonymous | JSON DB health status |
| `POST` | `/api/payments/cashfree-webhook` | Cashfree server-to-server webhook (`PaymentWebhookController.cs`) | Cashfree HMAC signature (`x-webhook-signature`, `x-webhook-timestamp`) | JSON status |

### B. Existing Staff-Only APIs (NOT Usable by Customers)
- `POST /api/v1/staff/auth/login` (`StaffMobileAuthController.cs`) — issues `StaffMobileAuthentication.Scheme` bearer token (1h expiry) **only** for staff roles (`SharannOSSuperAdmin`, `ClientAdmin`, `TenantAdmin`, `PropertyManager`, `Admin`, `Manager`, `FrontDesk`, `Housekeeping`).
- `OwnerApiController`, `ManagerApiController`, `LaundryApiController`, `StaffMobileApiController` — all require `StaffMobileAuthentication.Scheme` + active `UserPropertyAccess`.

### C. Existing MVC Customer Endpoints (Unsafe / Incompatible for Mobile)
- **`BookingController.cs`:** `GET /Booking`, `GET /Booking/Rooms`, `GET /Booking/Enhancements`, `POST /Booking/ProceedToGuestDetails`, `GET /Booking/GuestDetails`, `POST /Booking/Review`, `POST /Booking/CreateBooking`, `GET /Booking/Pay/{id}`, `POST /Booking/RetryPayment/{id}`, `GET /Booking/PaymentReturn/{id}`, `GET /Booking/Confirmation/{id}`.
  - **Why unusable:** Returns HTML views/redirects; passes state between steps via `TempData["Booking_*"]` and `TempData["FinalBookingSubmission"]`; POSTs require `[ValidateAntiForgeryToken]` cookies.
- **`GuestPortalController.cs`:** `GET /GuestPortal/Access/{token}`, `POST /GuestPortal/OrderFood`, `RequestLaundry`, `BookSpaTreatment`, `VerifyPayment`, `RequestTrayPickup`, `RequestService`.
  - **Why unusable:** Expects `[FromForm]` + `[ValidateAntiForgeryToken]`, uses `TempData["GuestError"]`, and returns `RedirectToAction(...)` / HTML views.

---

## 3. Existing Services & Domain Capabilities Reusable Behind New APIs

| Capability | Existing File(s) | Notes for Mobile API Reuse |
|---|---|---|
| **Room Availability** | `Application/Availability/RoomAvailabilityService.cs` | `GetAvailableCategoriesAsync(propertyId, checkIn, checkOut, adults, children)` and `CheckCategoryAvailabilityAsync(...)` return `AvailableCategoryViewModel` / `AvailabilityResult`. |
| **Inventory Holds** | `Application/Reservations/InventoryHoldService.cs` | Creates/validates `InventoryHold` records with `ExpiresAtUtc` and serialized `BookingQuoteSnapshot`. |
| **Tax / GST Calculation** | `Application/Tax/TaxService.cs`, `TaxOptions.cs` | Computes `RoomStandardRate` (12%), `RoomLuxuryRate` (18% >= ₹7,500), `FoodRate` (5%), `ServiceRate` (18%) with CGST/SGST/IGST split. |
| **Booking Enhancements** | `Application/Booking/PropertyBookingEnhancementService.cs`, `BookingHandoffService.cs` | Lists property add-ons and idempotently dispatches Transport, Spa, SpecialOccasion, Valet, and Attention handoffs on confirmation. |
| **Cashfree Checkout** | `Repository/Service/CashfreePaymentService.cs`, `ReservationPaymentService` | Creates `ReservationPaymentIntent`, Cashfree hosted checkout session, and verifies webhook signatures. |
| **QR Token Validation** | `Application/GuestPortal/GuestServiceQrRegistry.cs` | `IDataProtector`-protected room/venue/table QR payloads (`RoomQrKeyVersion` rotation check). |
| **Guest CRM** | `Application/Crm/GuestCrmService.cs`, `Domain/Crm/GuestProfile.cs` | Tenant-scoped `GuestProfile` keyed by `MobileNo` / `Email`. |

---

## 4. Missing Customer Mobile Endpoints & DTOs Required

| Feature Area | Required Endpoints (New `/api/v1/customer/...`) | Request / Response DTOs Needed |
|---|---|---|
| **Customer Auth** | `POST /api/v1/customer/auth/request-otp`<br>`POST /api/v1/customer/auth/verify-otp`<br>`POST /api/v1/customer/auth/refresh`<br>`POST /api/v1/customer/auth/logout` | `RequestOtpDto(Phone)` → `OtpSentDto`<br>`VerifyOtpDto(Phone, Code)` → `CustomerAuthTokenDto(AccessToken, RefreshToken, CustomerProfileDto)` |
| **Discovery** | `GET /api/v1/public/properties`<br>`GET /api/v1/public/properties/{id}`<br>`GET /api/v1/public/properties/{id}/availability` | Query: `city`, `checkIn`, `checkOut`, `adults`, `children`<br>Response: `PropertySummaryDto`, `PropertyDetailDto` (company profile, policies, category images), `AvailableCategoryDto` |
| **Quote & Hold** | `POST /api/v1/customer/bookings/quote-hold` | Request: `QuoteHoldRequest(PropertyId, RoomCategoryId, CheckIn, CheckOut, Adults, Children, Enhancements[])`<br>Response: `QuoteHoldResponse(HoldId, ExpiresAtUtc, PriceBreakdown, CancellationTerms)` |
| **Booking Submit & Pay** | `POST /api/v1/customer/bookings`<br>`POST /api/v1/customer/bookings/start-payment`<br>`GET /api/v1/customer/payments/{intentId}/status` | Request: `CreateMobileBookingRequest(HoldId, PaymentMode, GuestName, MobileNo, Email, Preferences, IdempotencyKey)`<br>Response: `BookingConfirmationDto`, `CashfreeSessionDto(OrderId, PaymentSessionId, CheckoutUrl)` |
| **My Bookings & Cancel** | `GET /api/v1/customer/bookings`<br>`GET /api/v1/customer/bookings/{id}`<br>`POST /api/v1/customer/bookings/{id}/cancel` | Response: `List<CustomerBookingSummaryDto>`, `CustomerBookingDetailDto`, `CancelBookingRequest(Reason)` |
| **Profile** | `GET /api/v1/customer/me`<br>`PATCH /api/v1/customer/me` | `CustomerProfileDto(Id, Name, MobileNo, Email, VipTier, Preferences)` |
| **In-Stay QR Services** | `GET /api/v1/customer/portal/resolve?token=...`<br>`POST /api/v1/customer/portal/food-orders`<br>`POST /api/v1/customer/portal/laundry`<br>`POST /api/v1/customer/portal/spa`<br>`POST /api/v1/customer/portal/service-requests` | JSON equivalents of `GuestFoodOrderInput`, `GuestLaundryRequestInput`, `GuestSpaBookingInput`, `GuestServiceRequestInput` returning JSON status & order IDs |

---

## 5. Security Issues Requiring Correction

1. **IDOR on Booking Confirmation & Payment Views (`BookingController.cs:767,817`):** `GET /Booking/Confirmation/{id}` and `GET /Booking/Pay/{id}` are unauthenticated and accept raw IDs without verifying guest ownership. New mobile endpoints **must** enforce authenticated customer ownership (`GuestProfileId` / authenticated phone).
2. **Zero Customer Authentication:** Currently there is no customer Identity/JWT/OTP scheme. Mobile APIs must use a dedicated `CustomerBearer` scheme isolated from `StaffMobileAuthentication.Scheme` so customer tokens can never access staff APIs.
3. **Antiforgery & `TempData` Coupling:** Mobile apps cannot use cookie-backed `TempData` or `[ValidateAntiForgeryToken]`. New `[ApiController]` routes must be stateless, use explicit JSON DTOs + idempotency keys, and disable antiforgery only on Bearer-authenticated JSON endpoints.
4. **CORS Configuration:** `Program.cs` currently has no `AddCors` / `UseCors` policy. Native Android/iOS do not need CORS, but if Flutter Web is used for testing, a strict origin allowlist is required.
5. **SQLite Default (`appsettings.json:10`):** `Database:Provider` defaults to `Sqlite` (`App_Data/hotelbooking.db`). Production mobile concurrency (holds + Cashfree webhooks) requires **SQL Server** (`SqlServer` provider) with `Serializable` / row-locked transactions.
6. **Configuration Secrets:** `Cashfree:ClientId`, `Cashfree:ClientSecret`, and `GuestPortal:PublicBaseUrl` are blank in `appsettings.json` and must be supplied via environment variables / user-secrets.

---

## 6. Flutter Feature-to-API Mapping

| Flutter Screen / Feature | Target Backend API |
|---|---|
| Phone OTP Login / Session Restore | `POST /api/v1/customer/auth/{request-otp,verify-otp,refresh}` |
| Hotel Search & Explore | `GET /api/v1/public/properties` |
| Property Details & Room Categories | `GET /api/v1/public/properties/{id}` & `/availability` |
| Add-ons, Price Breakdown & Room Hold | `POST /api/v1/customer/bookings/quote-hold` |
| Checkout (Pay at Hotel / Cashfree) | `POST /api/v1/customer/bookings` & `.../start-payment` |
| Booking Confirmation & Status Polling | `GET /api/v1/customer/payments/{intentId}/status` & `/bookings/{id}` |
| My Bookings & Cancellation | `GET /api/v1/customer/bookings` & `POST .../cancel` |
| Customer Profile | `GET/PATCH /api/v1/customer/me` |
| In-Stay QR Scanner (Food/Laundry/Spa/Requests) | `GET /api/v1/customer/portal/resolve` & `POST /api/v1/customer/portal/*` |

---

## 7. Recommended Implementation Order

1. **Step 1 — Customer Auth & Ownership:** Add `CustomerMobileAuth` (OTP + isolated Bearer token scheme) and `GuestProfile` ownership enforcement.
2. **Step 2 — Public Discovery & Availability APIs:** Expose `GET /api/v1/public/properties*` backed by `RoomAvailabilityService`, `CompanyProfiles`, and `RoomCategories`.
3. **Step 3 — Quote, Hold & Pay-at-Hotel APIs:** Expose stateless `quote-hold` and `POST /api/v1/customer/bookings` reusing `InventoryHoldService`, `TaxService`, `BookingHandoffService`, and `AutomationEngine`.
4. **Step 4 — Cashfree Mobile Checkout & Status APIs:** Expose `start-payment` (returning `payment_session_id` / checkout URL) and payment status polling backed by `CashfreePaymentService` + existing `PaymentWebhookController`.
5. **Step 5 — My Bookings, Cancellation & Profile APIs:** Expose authenticated customer booking history, cancellation (with `BookingHandoffService.PrepareCancellationAsync`), and profile endpoints.
6. **Step 6 — In-Stay QR Portal JSON APIs:** Expose JSON endpoints for food, laundry, spa, and service requests using `GuestServiceQrRegistry`.
7. **Step 7 — Build Flutter Customer Mobile App** against the verified `/api/v1/customer/*` and `/api/v1/public/*` contracts.
