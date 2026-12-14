# Legacy Hotel Management Project — Health Audit

**Project Location:** `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS`  
**Audit Type:** Strict Read-Only Health Check (No source, config, DB, or Git changes made)

---

## 1. Project Health Verdict
**Verdict: COMPILABLE IN SOURCE, BUT UNHEALTHY / BLOCKED FOR CLEAN BUILD & SAFE RUNTIME.**
- **Source Compilation:** `Dotnetdashboard.csproj` compiles with **0 C# compilation errors** using existing `obj/` assets.
- **Build Blocker:** `dotnet build` fails at the output copy step (`MSB3027` / `MSB3021`) because `bin\Debug\net8.0\Dotnetdashboard.exe` is **locked by another running process**.
- **Runtime / Startup Safety:** **Unsafe to launch** in a read-only audit because `Program.cs:371` unconditionally executes `StartupDataSeeder.SeedDatabaseAsync(...)` (schema upgrader + demo/acceptance seeders + SQLite DB creation) on startup, and `AdminSeed:Password` is not configured in `appsettings.json` / `appsettings.Development.json`.

---

## 2. SDK and Framework Versions
- **Installed .NET SDK (`dotnet --version`):** `10.0.405`
- **Target Framework (`Dotnetdashboard.csproj:4`, `SharannOS.Tests.csproj:4`):** `net8.0` (ASP.NET Core 8.0 MVC + Razor Views)
- **NuGet Packages (`Dotnetdashboard.csproj:11-22`):**
  - `Microsoft.AspNetCore.Identity.EntityFrameworkCore` `8.0.8`
  - `Microsoft.EntityFrameworkCore` / `.Sqlite` / `.SqlServer` / `.Tools` `8.0.8`
  - `QRCoder` `1.6.0`
  - `Swashbuckle.AspNetCore` `6.6.2`
- **Excluded Subproject:** `staff-mobile/` (React Native / Expo) is excluded via `<DefaultItemExcludes>` in `Dotnetdashboard.csproj:8`.

---

## 3. Restore and Build Results
- **`dotnet restore Dotnetdashboard.sln --verbosity minimal`:** **Failed (exit code 1)** in the offline/sandboxed environment (no network access to NuGet). Existing `obj/` assets are already present on disk.
- **`dotnet build Dotnetdashboard.sln --no-restore` (default parallel):** **Failed (`MSB4220`)** — `DefineStaticWebAssets` timed out/canceled with 3 warnings, 0 C# errors.
- **`dotnet build Dotnetdashboard.sln --no-restore -m:1 --verbosity minimal`:** **Failed (exit code 1, 10 Warnings, 2 Errors):**
  - **0 C# compiler errors** (managed compilation succeeded).
  - **10 `MSB3026` warnings + 2 errors (`MSB3027`, `MSB3021`):** Could not copy `obj\Debug\net8.0\apphost.exe` to `bin\Debug\net8.0\Dotnetdashboard.exe` because `bin\Debug\net8.0\Dotnetdashboard.exe` is in use by another process.

---

## 4. Startup and Runtime Results
- **Application Launch:** **Not launched** (blocked by read-only restrictions).
- **Why Launch Is Unsafe:**
  1. `Program.cs:371` calls `await Dotnetdashboard.Data.StartupDataSeeder.SeedDatabaseAsync(app.Services);` unconditionally before `app.Run()`.
  2. `StartupDataSeeder.cs:33-61` executes `DatabaseSchemaUpgrader.UpgradeSchemaAsync`, `NightAuditService.GetCurrentBusinessDateAsync`, `AdminSeeder.SeedAsync`, `SeedCompanyProfileAsync`, `SeedCuratedFoodItemsAsync`, `SeedCuratedRoomsAsync`, `FoodMenuTaxonomySeeder`, `Gate3DemoDataSeeder`, and `SaasAcceptanceDataSeeder` (in non-Production).
  3. Because `App_Data\hotelbooking.db` does **not** exist, launching the app would create a new SQLite database file, apply schema upgrades, and insert seed/demo data—or throw `InvalidOperationException` in `AdminSeeder.cs:84` if `AdminSeed:Password` is missing from user-secrets/environment.
- **Health Endpoints Configured (`Program.cs:365-369`):** `GET /health` and `GET /health/db` (not runtime-verified due to launch restriction).

---

## 5. Database Configuration and Blockers
- **Default Provider (`appsettings.json:9-11`, `appsettings.Development.json:2-4`, `Program.cs:63`):** `Database:Provider = "Sqlite"`.
- **SQLite File (`appsettings.json:14`):** `Data Source=App_Data/hotelbooking.db` → **File does NOT exist** (`Test-Path` = `False`; `App_Data/` only contains `DataProtectionKeys/`).
- **SQL Server Config (`appsettings.json:13`):** `Server=.\SQLEXPRESS02;Database=Hotelbooking;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True;MultipleActiveResultSets=true` (unused while `Provider = Sqlite`).
- **DbContext (`Data/ApplicationDbContext.cs`):** Inherits `IdentityDbContext<ApplicationUsers, IdentityRole, string>`.
- **Existing Migrations (`Migrations/`):** 4 migrations (`InitialSchema`, `GuestPortalFoodOrders`, `EnhanceFoodMenuAndPayments`, `CashfreeHostedCheckout`).

---

## 6. Customer Workflow Readiness

| Customer Workflow | Source Location | Classification | Notes |
|---|---|---|---|
| **Hotel Discovery & Property Details** | `BookingController.Index`, `PalaceController` | **Implemented in source** | Requires active `HotelProperty` + `CompanyProfile` in DB; `PalaceController` is static marketing views. |
| **Room Selection & Availability** | `BookingController.Rooms`, `RoomAvailabilityService` | **Implemented in source** | Requires DB; no JSON API for mobile. |
| **Pricing, GST & Inventory Holds** | `BookingController.Review`, `TaxService`, `InventoryHoldService` | **Implemented in source** | Uses `TempData` + `InventoryHolds` in DB; requires `Tax` config + DB. |
| **Booking & Pay at Hotel** | `BookingController.CreateBooking` | **Implemented in source** | Requires `Serializable` DB transaction + `BookingHandoffService`. |
| **Cashfree Online Payment & Return** | `BookingController.{Pay,RetryPayment,PaymentReturn}`, `PaymentWebhookController`, `CashfreePaymentService` | **Requires database & external service** | `Payments:Cashfree:Enabled = false` and `ClientId`/`ClientSecret` are empty in `appsettings.json` & `appsettings.Development.json`. |
| **Booking Confirmation** | `BookingController.Confirmation` | **Implemented in source** | Unauthenticated `int id` route (IDOR risk). |
| **Guest QR Portal (Food, Laundry, Spa, Service Requests)** | `GuestPortalController` (`Access`, `OrderFood`, `RequestLaundry`, `BookSpaTreatment`, `RequestService`) | **Implemented in source** | Token-gated (`IDataProtector`), requires DB + `GuestPortal:PublicBaseUrl` for production QR links. |
| **Customer Login, Profile, My Bookings, Self-Service Cancel** | — | **Not implemented** | No customer auth, profile, booking history, or self-cancellation exists. |

---

## 7. Critical Errors and Security Risks
1. **Unauthenticated Booking & Payment Access (IDOR):** `BookingController.Confirmation(int id)` (`BookingController.cs:817`) and `BookingController.Pay(string id)` (`BookingController.cs:767`) have no authentication or guest ownership check.
2. **Weak Staff Identity & Lockout Disabled (`Program.cs:88-103`):** 8-character password with no complexity requirements and `Lockout.AllowedForNewUsers = false` (`MaxFailedAccessAttempts = 999999`).
3. **Auto-Reset Admin Password in Development (`appsettings.Development.json:30-33`):** `AdminSeed:ResetPasswordOnStartup = true` with `AdminSeed:Email = "admin@hotel.local"`.
4. **No Customer Authentication or Customer JSON APIs:** All `Controllers/Api/*` endpoints are staff-only; customer flows rely on HTML views, `TempData`, and `[ValidateAntiForgeryToken]`.
5. **Direct `DbContext` Queries in Controllers:** Controllers (`BookingController`, `GuestPortalController`, etc.) query `ApplicationDbContext` directly.

---

## 8. Missing Dependencies and External Configuration
- **Cashfree Credentials (`appsettings.json:31-38`):** `Enabled = false`, `ClientId = ""`, `ClientSecret = ""`.
- **GuestPortal Public URL (`appsettings.json:40-45`):** `PublicBaseUrl = ""` (blocked in Production by `ProductionReadinessValidator.cs:27-33`).
- **SMTP Email & Meta WhatsApp (`appsettings.json:18-23`):** `From` and `SmtpServer` are empty.
- **Admin Seed Password:** Not in `appsettings.json`; required by `AdminSeeder.cs:82` via user-secrets or env var on first run.
- **Database File:** `App_Data/hotelbooking.db` does not exist yet.

---

## 9. Recommended Next Steps
1. Identify and stop the external process locking `bin\Debug\net8.0\Dotnetdashboard.exe` before attempting a clean build.
2. Keep `StartupDataSeeder` separated from read-only/diagnostic runs or configure a dedicated non-production SQL Server/SQLite environment with explicit user-secrets before testing startup.
3. Address security findings (IDOR on `Confirmation`/`Pay`, customer authentication, Identity password/lockout policy) before exposing any customer endpoints.
