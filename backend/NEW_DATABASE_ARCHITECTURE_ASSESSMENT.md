# SharannOS — New Database Architecture Assessment

Project: `D:\Hotel_management\Sharan_legacy\Hotel-SharannOS`  
Date: 11 December 2026  
Decisions supplied by owner: **build a new database; the legacy schema is not the production foundation. The preserved MVC/Razor dashboard and separate Flutter Customer App MUST use ONE shared ASP.NET Core backend and ONE new SQL Server database.**

**Scope:** source-only assessment, except creation of this requested report. No database connection, application launch, build, test execution, migration generation, configuration change or Git operation. SharannOS V1 was not inspected or used as this design's foundation.

## 1. Executive recommendation

Adopt **one shared ASP.NET Core application and one new SQL Server database** for both frontends, with a new bounded EF Core persistence model and migration lineage. Preserve legacy dashboard routes, Razor models, navigation and workflows through application facades/adapters. MVC controllers and customer JSON endpoints invoke the same authoritative application/domain services. Reuse tested calculations, transition rules and provider clients selectively; do not point the unchanged legacy ApplicationDbContext/startup upgrader at the new database.

The legacy source has **96 declared application DbSets**, plus the seven standard Identity entity families inherited from IdentityDbContext. These are **source/model candidates, not a live count of physical tables**. Several relationships are scalar IDs rather than enforced FKs. Four active migrations cover only a small subset, and a **2,480-line startup schema upgrader** supplies much of the compatibility schema. The sole model snapshot found is excluded under Migrations_old.

A new schema is justified by weak tenant ownership constraints, default property ID 1, mixed identity/guest concepts, duplicate financial state and inconsistent provider/concurrency assumptions. Schema replacement alone does not correct authorization or transaction defects.

**Proposed design is not approved implementation.** Section 5 is a table catalogue covering the full legacy feature envelope, not an instruction to create every table. Core tables, feature-gated tables and deferred capabilities are distinguished. Initially implement only the smallest approved vertical slice; do not deploy unused module tables or fabricate rate plans, taxes, discounts, cancellation policies or identities.

### Decision summary

| Topic | Recommendation | Status |
|---|---|---|
| Shared backend/database | One ASP.NET Core application and one new SQL Server database serve both frontends | Mandatory owner requirement; no name/instance provisioned |
| Organization model | Organization → many Properties; property-owned operational aggregates | Proposed, based on existing Tenant/HotelProperty relationships |
| Staff identity | Retain ASP.NET Core Identity; scoped organization/property grants | Proposed; existing credentials/API compatibility needs approved transition |
| Customer identity | Separate Customer + external subject mapping; not staff User role or CRM phone lookup | Proposed; actual authentication provider remains a separate decision |
| Persistence | One scoped modern DbContext/unit of work initially, module-specific repositories and explicit transaction services | Proposed |
| Inventory | One cross-instance lock protocol for all capacity/assignment writers | Proposed; SQL concurrency tests mandatory |
| Finance | Authoritative folio entries, verified payment evidence, allocations and immutable invoices | Proposed; sign/tolerance/rounding ambiguities require approval |
| Schema deployment | Reviewed EF migrations and deployment scripts; runtime no DDL/seeding | Proposed replacement for legacy startup schema mutation |
| Dashboard | Preserve routes/view contracts; replace data access behind facades | Required compatibility boundary |

### 1.1 Mandatory V1 frontend synchronization contract

This owner requirement supersedes any earlier wording that could imply separate production dashboard/mobile backends or operational databases. It is an architectural acceptance requirement, **not a claim that synchronization is already implemented**.

```mermaid
flowchart TD
    Dashboard[Preserved MVC and Razor dashboard] --> MVC[MVC controllers and compatibility facades]
    Flutter[Separate Flutter Customer App] --> API[Customer JSON APIs]
    MVC --> Auth[Shared security foundation with distinct staff and customer boundaries]
    API --> Auth
    Auth --> Services[Common application and domain services]
    Services --> UOW[Shared transaction and persistence boundary]
    UOW --> SQL[(ONE new SQL Server database)]
    Services --> Gateway[Verified payment-provider integration]
```

The dashboard remains server-rendered in this shared application; it need not call its own HTTP APIs to reuse services. Flutter accesses those services through authenticated/authorized customer APIs. Separate authentication schemes, DTO projections and permission checks are necessary; duplicate booking, pricing or payment business logic is prohibited. Multiple deployed instances may run the same logical backend against the same database using the cross-instance transaction protocol.

| Shared capability | Authoritative owner and synchronization rule |
|---|---|
| Property and room information | Shared catalogue/configuration services and SQL records; role-appropriate projections, never separate production catalogues. |
| Availability and inventory | One inventory coordinator for staff and customer commands; recheck under the transaction lock at mutation time. Flutter availability is a display snapshot, not permission to reserve. |
| Booking creation and status | Shared reservation service, IDs, status definitions, history and idempotency; both frontends query the committed record. |
| Modifications and cancellations | Shared transition/eligibility services and capacity release; customer ownership and staff permissions differ, business invariants do not. |
| Pricing, taxes and discounts | Backend calculates authoritative quotes and immutable agreed snapshots; Flutter-submitted totals are never trusted. No new financial policy is invented by integration. |
| Payments, refunds and reconciliation | One payment/folio authority and shared verified status; browser/mobile success claims cannot confirm a payment. No separate production payment database. |
| Customer and guest records | Shared persisted records with separate customer identity, staff identity and organization CRM boundaries; verified links, no phone-only ownership. |
| Check-in and checkout | Shared stay/assignment/finance transition service; customer receives only authorized customer-facing state, not staff operations. |
| Dining and food orders | Shared menu pricing, order state, resident checks and exactly-once folio posting. |
| Laundry, spa and guest services | Shared request/scheduling/status services and persisted records; common resource validation and posting rules. |
| Invoices and booking documents | Shared immutable financial snapshots/documents; staff property scope and customer ownership/capability validated before access. |
| Notifications and operational status | Shared events and authoritative resource state, with explicit staff/customer recipients and appropriately restricted projections. |

**Refresh:** use API-based loading, explicit refresh and authoritative re-fetch after mutations initially. Bound polling where a workflow requires it; discard stale responses and invalidate affected cached projections. Frontend caches are not independent operational authorities. SQL/API failure must not fall back to production mock data. Introduce SignalR selectively later: publish committed events through the outbox, authorize customer/property subscriptions server-side and re-fetch authoritative state after reconnect or event gaps. Realtime notification is not the transaction or source of truth.

**Compatibility:** preserve existing dashboard contracts wherever possible. Add missing customer APIs over common services, not copies of MVC business logic or exposed EF entities. Any unavoidable dashboard workflow or contract change must be documented with its impact and receive owner approval **before implementation**. Preserving UI does not authorize retaining an unsafe ownership bypass.

### 1.2 Required cross-frontend acceptance evidence — not yet executed

Use both frontend paths through the shared backend against one explicitly approved isolated SQL database, with customer/staff fixtures created only under separate authorization. Compare resource IDs, status/version, immutable amounts and SQL effects; screen existence or fake repository tests are insufficient.

| Acceptance case | Required demonstration |
|---|---|
| Flutter booking → dashboard | Create via customer API from Flutter; assigned-property staff see the same booking ID/reference and agreed amounts after refresh. |
| Dashboard update → Flutter | Authorized staff changes booking/status; owning customer sees the committed status/history after API refresh or restart. |
| Cancellation in both applications | Permitted cancellation is reflected in both; exactly one transition/history and exactly one capacity release occur under retries. |
| Payment consistency | Independently verified provider result is applied once; both frontends show matching authoritative payment/booking state and amounts. Client success without provider verification changes neither. |
| Availability consistency | Staff/customer reads agree after booking, cancellation and hold expiry; concurrent last-room attempts never overbook. |
| Customer ownership isolation | Customer B cannot read, mutate, cancel, download documents or subscribe to events for customer A's records by changing IDs. |
| Staff property isolation | Staff assigned to property A cannot read, mutate or subscribe to property B's records, including direct API/form calls and stale selected-property requests. |

Payments additionally require sandbox/provider evidence under separate approval. Offline/fake tests can prepare these cases but cannot satisfy live SQL/provider or frontend acceptance. This documentation update runs none of these tests.

## 2. Confirmed legacy database architecture

### 2.1 Engine, packages and configuration

Evidence: `Dotnetdashboard.csproj:4–27`; `Program.cs:60–85`; tracked appsettings files.

- Targets **net8.0**; EF Core, Sqlite, SqlServer, Tools and Identity.EntityFrameworkCore references are **8.0.8**.
- ApplicationDbContext derives from `IdentityDbContext<ApplicationUsers,IdentityRole,string>` (`Data/ApplicationDbContext.cs:8–14`).
- `Database:Provider=SqlServer` selects UseSqlServer with `ConnectionStrings:DefaultConnection` and EnableRetryOnFailure(5,10 seconds).
- Otherwise the program selects SQLite; unknown provider text also follows that branch. SQLite uses `ConnectionStrings:SqliteConnection`, falling back to `Data Source=App_Data/hotelbooking.db`.
- Tracked base and Development settings select SQLite; tracked Staging/Production select SqlServer. ProductionReadinessValidator validates required production settings (`Application/Configuration/ProductionReadinessValidator.cs:7–24`).
- Host configuration can override tracked files through User Secrets/environment/arguments. The project declares UserSecretsId. **Effective runtime provider, connection target, installed engine/version and actual schema are not verified here.** No secrets store, running application or database was queried; no connection-string passwords are reproduced.
- Program creates the DataProtection directory and persists keys (:22–29); launching is therefore not a read-only way to inspect this project.

### 2.2 Current tables/entities and relationships

Appendix A lists all **96 DbSets**, purpose, apparent PK, scalar reference candidates and defining source. Appendix B records the **explicit relational mapping expressions** in the current context, including indexes, FK/delete definitions and filtered uniqueness. Inherited Identity tables are listed separately.

Important distinction:
1. A mapped navigation/HasForeignKey is model evidence for a relationship.
2. An `int RoomId`/PropertyId alone is not proof of a database FK.
3. A migration/upgrader DDL statement is evidence of intended schema, not that it succeeded on this laptop.
4. DbSet names are the expected convention-based table names, not a verified list from sys.tables. No ToTable/[Table] override was found in the inspected model/configuration paths.

Representative verified relationships:
- HotelProperty → Tenant; UserPropertyAccess → Tenant and Property, all Restrict (`ApplicationDbContext.cs:198–213`).
- User/property uniqueness is on (UserId,PropertyId), but independent tenant/property FKs do not enforce their ownership tuple.
- Room → RoomCategory uses SetNull (:529–535). RoomOperation has room PK/FK and StayDeparture has check-in PK/FK, both Restrict (:254–255).
- Purchase → PurchaseItems, FoodOrder → FoodOrderItems, Folio → FolioItems, Invoice → InvoiceItems use Cascade. Folio payments and StayPayment → CheckIn use Restrict.
- Dining venues own schedules/menus; menus own categories; categories' menu items use SetNull; modifier groups/options cascade.
- MaintenanceRoomBlock links task and room with restricted deletion; property consistency still needs composite enforcement.
- CommunicationMessage → optional AutomationExecution uses SetNull; DeliveryAttempt → message uses Cascade.
- StaffNotificationReceipt → notification and WakeUpAttempt → wakeup call cascade.

These cascades must not be copied blindly into financial/audit history.

### 2.3 Keys, indexes, constraints and types

Confirmed in `Data/ApplicationDbContext.cs:130–620` and domain annotations:

- Mostly int PKs; HotelAuditLog uses long; holds/payment intents/refunds/amendment requests/webhook inbox use string IDs. RoomOperation and StayDeparture have shared parent keys.
- Unique keys include TenantCode, tenant/property code, property/category code, property/service code, property/venue code, venue/table code, one settings/profile row per property, provider order/payment/refund IDs, invoice number, daily breakfast idempotency, attention idempotency and notification/user receipt.
- Filtered unique indexes exist for stay payment references/idempotency and folio source/idempotency (:368–408). They embed provider-sensitive SQL filter text with double-quoted identifiers; SQL Server DDL/session behavior requires explicit validation, not assumption of SQLite parity.
- Decimal properties default to precision **18,2** unless explicitly configured (:612–619). Many explicit monetary fields also use 18,2. Physical Room.Price is int?, while RoomCategory.BasePrice is decimal.
- Folio has an actual `[ConcurrencyCheck]` string token (`Domain/Finance/Folio.cs:51–53`). No SQL rowversion mapping found. Do not mistake arbitrary Timestamp fields for concurrency tokens.
- Required/MaxLength/Range data annotations exist, but Range/model validation is not a SQL CHECK. No explicit business CHECK constraint or global tenant query filter was found in current ApplicationDbContext/active migration definitions.
- **38 source lines** in Domain/Models initialize TenantId/PropertyId to 1. This is compatibility/demo behavior, not secure tenancy.
- Some operational ownership fields are nullable (e.g. TransportBooking.PropertyId, SpecialOccasion.PropertyId, EventRoomBlock.PropertyId); other ownership must be inferred through parents. New operational scope must be explicit and coherent.
- Unbounded indexed strings are hazardous: TransportBooking.Status lacks a length annotation while context/upgrader indexes it with PropertyId/ScheduledDateTime. See `Domain/Operations/TransportBooking.cs`, `ApplicationDbContext.cs:473–476`, `DatabaseSchemaUpgrader.cs:2249–2251`. This supports the previously reported index failure mechanism; **SQL error 1919 was not reproduced**.

### 2.4 Migrations and startup schema mutation

Active migration files:
1. `20260824095931_InitialSchema`: Purchases and PurchaseItems.
2. `20260824101348_GuestPortalFoodOrders`: FoodItems, FoodOrders, GuestBookings, FoodOrderItems.
3. `20260824102110_EnhanceFoodMenuAndPayments`: 11 added columns.
4. `20260824102605_CashfreeHostedCheckout`: 4 added columns.

Their Down methods contain corresponding removals; this is not proof their Up paths drop production tables. No active model snapshot found in Migrations/. `Migrations_old/ApplicationDbContextModelSnapshot.cs` and old migrations are explicitly excluded from compilation in the project.

`Program.cs:371` always invokes StartupDataSeeder. Its :33–45 flow invokes schema upgrader, business-date initialization, admin seeding, company profile, curated food/room and taxonomy seeding. Demo orders default enabled outside Production; SaaS acceptance seeding defaults to Development (:49–60). Some reference/bootstrap writes therefore occur even when demo flags are off.

`DatabaseSchemaUpgrader.UpgradeSchemaAsync:13–58` checks tables/history and conditionally calls MigrateAsync. It then applies hand-written SQLite/SQL Server compatibility DDL and current-model table creation.
- SQLite uses CREATE TABLE/INDEX IF NOT EXISTS, PRAGMA/table inspection and additive columns.
- SQL Server helper (:2405–2462) calls GenerateCreateScript, splits SQL batches, skips known tables, executes remaining DDL and catches/logs **any exception** at debug level (:2450–2452).
- Targeted SQL helpers separately add ownership columns/indexes. They can fail differently from the broad-catching helper.
- Thus migration history is not a complete schema manifest; missing indexes/constraints could coexist with a successful startup log. The old documentation's intended “failures must surface” claim is not uniformly enforced.

**New database must never run this legacy initialization sequence.** Use a clean migration lineage and explicit deployment provisioning. An empty database attached to the unchanged legacy host would be populated/altered automatically.

### 2.5 Raw SQL, procedures and database-dependent services

Raw SQL is concentrated in DatabaseSchemaUpgrader. DatabaseHealthCheck additionally obtains the connection and runs SQLite PRAGMA integrity/foreign-key checks and management-record diagnostics (`Application/Configuration/DatabaseHealthCheck.cs:15–51`). No application stored-procedure definition/invocation, SQL application-lock call, UPDLOCK/HOLDLOCK statement or row-level-security policy was found in the inspected runtime source. This cannot rule out objects manually installed in an existing database.

Most services use LINQ/EF and SaveChanges, but this does **not** make them database-independent. A source scan identified **101 files** in Application/Controllers/Repository that reference ApplicationDbContext, including **66 application files**. Controllers also directly read/write DbSets and rely on entity graph loading. Repository/ primarily contains email/payment gateway integrations, not a comprehensive persistence abstraction.

Database-dependent families include:
- tenant/management/property configuration and workspace queries;
- availability/reconciliation, holds, reservation/amendment/check-in/out/upgrade services;
- folio/billing/invoicing, provider captures/refunds and accounts;
- housekeeping, guest requests, laundry, spa/salon, dining/KDS, minibar, transport/valet, breakfast and wakeups;
- event/corporate/city-ledger/night-audit;
- reporting, documents, notifications and automation outbox.

### 2.6 Transactions, concurrency and observed incompatibilities

| Path | Confirmed mechanism | Limitation requiring redesign/verification |
|---|---|---|
| InventoryHoldService.TryCreateAsync :25–73 | Serializable transaction; request ID match; replacement release, availability query, hold insert, commit | Application UTC; capacity computed across several tables; no shared lock protocol with every writer proven |
| ExpireDueAsync :77–82 | Conditional bulk update Active + cutoff → Expired | Global sweep; no transaction history/counter operation in this path; not scoped to one property |
| ReservationService.Create/Amend :41,133 | Serializable transaction, availability and resource checks | Other transitions have separate saves; direct EF coupling; all writers must coordinate |
| BookingController.CreateBooking :530 | Serializable consume/create flow | Controller transaction must become application command boundary |
| CheckInService :191; CheckOutService :82; RoomUpgradeService :197 | Serializable multi-record operations | SQL retry strategy integration absent in searched code; same guarantee not proven under SQL |
| BillingService :53,230,279; refund/amendment services | Explicit transactions, reference/idempotency checks | Financial/inventory/outbound provider state spans multiple steps |
| Folio | ConcurrencyCheck string token manually refreshed | Optimistic conflict alone does not enforce aggregate sums/overlap |
| SpaService :19,47–244 | Static SemaphoreSlim around booking | One-process protection; two hosts can schedule same resource |
| HousekeepingTaskService, MinibarService | Explicit transactions on selected paths | Must join capacity/folio unit of work, not nested independent commits |
| AutomationOutboxService :242–293 | Conditional ExecuteUpdate leasing with transaction | Useful pattern; delivery still needs idempotent external handling |
| HotelAuditService.LogAsync :42–75 | Writes audit, catches/logs exceptions | Business success may have no durable audit; not authoritative transactional audit |

**Important SQL compatibility finding:** Program enables retrying execution strategy, while searched transaction paths use BeginTransaction without CreateExecutionStrategy/ExecuteInTransaction. Microsoft documents that user-initiated transactions must be executed as a unit under the execution strategy. This is a source configuration/path mismatch, not a newly executed SQL failure. See [EF connection resiliency](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency).

### 2.7 Business/document discrepancies that the new schema must not silently decide

- `docs/MONEY_RULES.md` specifies settlement at <=0.00, but Folio.IsSettled uses <=0.01. CheckOutService consumes IsSettled. **Approve the tolerance before adopting a SQL check or changing checkout.**
- MONEY_RULES/FINANCIAL_OWNERSHIP describe centralized configurable tax calculations, but SpaService.CalculatePricing (:20–23) hardcodes a demo percentage. TaxOptions explicitly says its defaults are demo-only.
- The context defaults every unconfigured decimal to 18,2, including fractional rates/quantities. Whether a fractional rate or quantity needs more scale is a design decision, not permission to round silently.
- MULTI_PROPERTY_READINESS documents prospective EF global query filters; actual ApplicationDbContext does not register them.
- BookingController:35 has a hardcoded cancellation text; this is a current code fact, not an approved policy for every modern property.
- Existing availability uses actual physical rooms, active stays/bookings, live holds, event blocks and maintenance. It has **no mandatory preconfigured nightly inventory table**. Do not import a “missing inventory day is unavailable” business rule without approval.
- Maintenance query reads EndDate, but unreleased approved blocks are subtracted from StartDate through requested departure (:216–250), not simply through their stored EndDate. Decide automatic end vs explicit release.
- Event blocks can match globally by legacy RoomType string when property/category are null (:206–213). That fallback must not be accepted as modern tenant isolation.
- GuestProfile is tenant CRM/contact data, not a verified customer login account. Phone/email matching must not establish booking ownership.
- Existing booking statuses and guarantees differ from payment statuses. Do not collapse reservation state, provider payment state, physical stay state and publication into one Status.

## 3. Proposed architecture and invariants

### 3.1 Database/provider boundary

Use a **modular monolith with one SQL Server database and one scoped modern DbContext** initially. Separate schemas organize ownership (`org`, `identity`, `customer`, `catalog`, `rooms`, `inventory`, `booking`, `stay`, `pricing`, `finance`, `dining`, `service`, `wellness`, `commercial`, `system`, `integration`). Schemas are not tenant-security boundaries.

One context/unit of work lets booking, capacity, assignment, folio and durable audit/outbox changes commit together. Use module repositories/queries, not independent providers for parts of one operation. Do not create microservices, separate operational databases or generic repositories merely to rename legacy DbSets.

Use one modern persistence registration in the shared backend for both MVC and customer APIs. Keep its migration lineage isolated from historical legacy artifacts; this is not a second production backend/provider. There must be no implicit provider fallback, no startup schema creation and no “try modern then legacy” data fallback. Missing/invalid configuration should fail validation; selected SQL outages must return sanitized unavailability errors. No new target connection/name is established in this report.

### 3.2 Common column and ownership conventions

Unless a table explicitly says otherwise:
- Existing integer-facing resources retain **int PKs** initially to preserve controller/view/API ID contracts. New durable commands/events/holds/grants use **application-generated GUIDs**. An optional public GUID is not introduced into an existing API silently.
- Identity UserId/RoleId retain supported string keys. PK changes are not needed to modernize database design.
- `scope` means required OrganizationId + PropertyId. All property-owned aggregates have a composite alternate key (OrganizationId,PropertyId,Id), and children use composite FKs to parents in that scope. Organization-only data has (OrganizationId,Id).
- Property has AK (OrganizationId,Id). Parent-child FKs must include the tenant tuple rather than unrelated independent IDs.
- Nullable platform audit scope must satisfy a CHECK: PropertyId implies OrganizationId; property events use the composite Property FK. Platform-only events remain explicitly distinct.
- Scope is resolved from verified actor/customer/guest capability and server resource relations; never trusted from JSON alone. No default property/tenant 1.
- Unicode names/descriptions with explicit meaningful limits; normalized codes bounded and indexed. Use nullable unknown legal fields, not invented registration details.
- Money: decimal(18,2) and ISO currency; no float/double. Fractional rates proposed decimal(9,6), quantities decimal(18,3) **only if approved for workflows needing that precision**; legacy calculations must be characterized first. Keep count quantities integer otherwise.
- Property stay dates are SQL `date`, arrival inclusive/departure exclusive. Absolute events use UTC `datetime2(7)` plus Property.TimeZoneId/business date for local accounting.
- Mutable aggregates use SQL `rowversion`; it is a concurrency version, **not a timestamp**. [Microsoft rowversion reference](https://learn.microsoft.com/en-us/sql/t-sql/data-types/rowversion-transact-sql).
- Explicit status vocabulary/check constraints, nonnegative counts, valid intervals, currency and positive-payment checks. State-machine transitions are guarded application operations; a CHECK cannot validate cross-row accounting or overlapping intervals.
- Historical snapshots store agreed labels/prices/policies and schema version. Optional JSON is versioned/validated evidence, not an alternative to relational ownership/FKs.
- Runtime delete rights absent for financial, audit/history, issued documents and operation receipts. Catalogs/accounts deactivate; destructive purges require a separate approved retention job.
- Use NO ACTION for aggregate ownership/history. Cascade only explicitly approved disposable child records (e.g. unissued draft lines/session cleanup), never entire tenant deletion.

### 3.3 Multiple properties and identity separation

One Organization owns many independent Properties. A user can have an organization membership and memberships at selected properties, with distinct role grants at each. Property A membership does not authorize Property B. Tenant administrators' all-property authority is an explicit permission, not a fallback when memberships are absent.

Reuse ASP.NET Identity for staff credentials rather than creating duplicate Users and StaffPasswords tables. Staff profile fields can remain in AspNetUsers until another employee lifecycle genuinely requires a separate profile. Platform roles can use global Identity assignments; hotel roles resolve from the active property/organization grant.

Customers are global verified identities with explicitly owned reservations. A hotel's GuestProfile is organization-scoped CRM data with an optional verified customer link. A booking guest need not have an app account. No existing “User” role or staff profile endpoint becomes customer authorization automatically.

Add query filters as defense in depth, but keep explicit resource authorization and composite FKs; privileged queries/background jobs need deliberately scoped APIs. Query filters alone do not secure raw SQL or writes. [EF multi-tenancy guidance](https://learn.microsoft.com/ef/core/miscellaneous/multitenancy).

Existing RBAC issues remain prerequisites: see `LEGACY_RBAC_COMPLETE_AUDIT.md` and owning source TenantContext:82–105,148–160, PropertySetupController:69–71 and AdminAuthController:510–562. The new schema must not preserve their fail-open behavior merely for compatibility.

## 4. ER diagram — proposed core

This intentionally omits optional commercial tables and many lookup/history children; section 5 specifies them. Relationship arrows show cardinality, while scope columns/composite FKs still apply.

```mermaid
erDiagram
    Organizations ||--o{ Properties : owns
    Organizations ||--o{ OrganizationMemberships : includes
    AspNetUsers ||--o{ OrganizationMemberships : joins
    OrganizationMemberships ||--o{ PropertyMemberships : receives
    Properties ||--o{ PropertyMemberships : scopes
    PropertyMemberships ||--o{ PropertyRoleAssignments : grants
    AspNetRoles ||--o{ PropertyRoleAssignments : assigns
    AspNetRoles ||--o{ RolePermissions : contains
    Permissions ||--o{ RolePermissions : defines
    Properties ||--|| PropertySettings : configures
    Properties ||--o{ RoomCategories : sells
    RoomCategories ||--o{ Rooms : groups
    RoomCategories ||--o{ CategoryInventoryDays : capacity
    Rooms ||--o{ MaintenanceBlocks : blocks
    Customers ||--o{ ExternalIdentities : authenticates
    Customers o|--o{ Reservations : owns
    Organizations ||--o{ GuestProfiles : maintains
    Reservations ||--|{ ReservationRooms : includes
    Reservations ||--o{ BookingGuests : records
    Reservations ||--o{ StatusHistory : changes
    ReservationRooms ||--|{ ReservationNights : reserves
    CategoryInventoryDays ||--o{ ReservationNights : accounts
    Quotes ||--|{ QuoteLines : snapshots
    Quotes ||--o| Reservations : accepted
    Quotes ||--o{ Holds : authorizes
    Holds ||--|{ HoldNights : claims
    CategoryInventoryDays ||--o{ HoldNights : accounts
    ReservationRooms o|--o{ Stays : fulfills
    Stays ||--o{ RoomAssignments : occupies
    Rooms ||--o{ RoomAssignments : assigned
    RoomAssignments ||--o{ RoomOccupancyNights : protects
    Stays o|--o{ Folios : charges
    Folios ||--o{ FolioEntries : posts
    Folios ||--o{ Invoices : snapshots
    Invoices ||--|{ InvoiceLines : includes
    PaymentIntents ||--o{ PaymentCaptures : verifies
    PaymentCaptures ||--o{ PaymentAllocations : allocates
    Folios ||--o{ PaymentAllocations : receives
    PaymentCaptures o|--o{ Refunds : refunds
    Properties ||--o{ Venues : operates
    Venues ||--o{ Menus : publishes
    Menus ||--o{ MenuCategories : groups
    MenuCategories ||--o{ MenuItems : lists
    Orders ||--|{ OrderLines : snapshots
    Stays o|--o{ Requests : requests
    Requests o|--o{ LaundryOrders : fulfills
    Stays o|--o{ Appointments : attends
    Properties ||--o{ QrAccessGrants : authorizes
    Properties ||--o{ AuditEvents : records
    OutboxMessages ||--o{ DeliveryAttempts : retries
```

Cardinality decisions (single/multiple folios, re-check-in, multiple reservation room units) must be approved before their final unique constraints. The ER envelope permits extensions; it does not authorize new UI behavior.

## 5. Proposed table-by-table specification

**Necessity legend**
- **Required**: needed for the stated modern capability or existing core workflow.
- **Required when enabled / for a workflow**: create only when that existing module is included in the approved cutover, not in the first core release automatically.
- **Conditional**: actual retained workflow/identity/feature decision controls necessity.
- **Deferred**: do not create without a separate requirement.

The catalogue has **142 logical table candidates** to cover the complete legacy feature envelope with normalized ownership/history. This is not a fixed migration/table-count target. Its larger size than legacy DbSets reflects explicit scopes, line/snapshot/history/grant records; it is **not approval to create all candidates**. Optional module sequencing must be approved before cutover. Every enabled production dashboard/customer workflow must use the shared backend and new SQL database; retaining an independent legacy operational database for selected modules is not an accepted V1 deployment. No module may silently disappear from the unchanged dashboard.

Common PK/FK/data/delete conventions above apply to every row. Id is int unless explicitly GUID/string/shared-parent key. A FK written as “scoped” means composite ownership keys, not only the scalar ID.

### org

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `org.Organizations` | Required | Id; Code; Name; Status; legal/contact fields | PK Id; UQ Code; no unique display-name rule; bounded status; deactivate, no cascading delete. |
| `org.Properties` | Required | Id; OrganizationId; Code; Name; Status; TimeZoneId; Currency | FK Organization; UQ (OrganizationId,Code); AK (OrganizationId,Id); no status implies public publication. |
| `org.PropertySettings` | Required | PropertyId; OrganizationId; existing feature flags; RowVersion | PK PropertyId; tenant-safe Property FK; one settings row/property; feature flags are not permissions. |
| `org.PropertyProfiles` | Required | PropertyId; OrganizationId; address/contact/legal and invoice-display fields | PK PropertyId; preserve CompanyProfile view shape; do not invent GSTIN or registration details. |

### catalog

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `catalog.PropertyMedia` | Required | Id; OrganizationId; PropertyId; RoomCategoryId?; RoomId?; Kind; StorageReference; DisplayOrder; IsIllustrative | Scoped property/category/physical-room FKs; CHECK category and room targets not both set; null targets mean property media; IX owner/kind/order; preserve physical-room override over category defaults; approve slot/order uniqueness. |
| `catalog.Amenities` | Required | Id; Code; Label; IsActive | UQ Code; library, not comma-separated names as authority. |
| `catalog.PropertyAmenities` | Required | OrganizationId; PropertyId; AmenityId | PK (PropertyId,AmenityId); scoped property FK; FK Amenity. |
| `catalog.RoomCategoryAmenities` | Required | OrganizationId; PropertyId; RoomCategoryId; AmenityId | PK (RoomCategoryId,AmenityId); scoped category FK. |
| `catalog.PropertyPolicies` | Required | Id; OrganizationId; PropertyId; Kind; Version; Terms; EffectiveFrom; EffectiveTo? | UQ (PropertyId,Kind,Version); valid interval; application serialized effective selection; keep booking snapshots. |

### identity

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `identity.AspNetUsers` | Required | Id string(450); normalized login/email; PasswordHash; SecurityStamp; ConcurrencyStamp; status; lockout/MFA fields | PK Id; UQ NormalizedUserName; filtered UQ NormalizedEmail if email uniqueness approved after collision review; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetRoles` | Required | Id string(450); Name; NormalizedName; ConcurrencyStamp | PK Id; UQ NormalizedName; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetUserClaims` | Required | Id; UserId; ClaimType; ClaimValue | FK User; IX UserId; restrict who can write Permission claims; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetRoleClaims` | Required | Id; RoleId; ClaimType; ClaimValue | FK Role; IX RoleId; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetUserLogins` | Required | LoginProvider; ProviderKey; UserId | PK (LoginProvider,ProviderKey); FK User; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetUserTokens` | Required | UserId; LoginProvider; Name; Value | PK (UserId,LoginProvider,Name); encrypted/protected secret values as appropriate; use configured Identity stores, no hand-rolled password store. |
| `identity.AspNetUserRoles` | Required | UserId; RoleId | PK (UserId,RoleId); reserve for platform/global assignments, not property role authority; use configured Identity stores, no hand-rolled password store. |
| `identity.OrganizationMemberships` | Required | Id; OrganizationId; UserId; Status; RowVersion | UQ (OrganizationId,UserId); FKs Organization/User; AK (OrganizationId,Id); no tenant-null wildcard. |
| `identity.PropertyMemberships` | Required | Id; OrganizationId; PropertyId; OrganizationMembershipId; Status; RowVersion | UQ (PropertyId,OrganizationMembershipId); composite FKs ensure both parents have same organization; AK (OrganizationId,PropertyId,Id). |
| `identity.OrganizationRoleAssignments` | Required | OrganizationId; OrganizationMembershipId; RoleId | PK (OrganizationMembershipId,RoleId); scoped membership FK; FK Role; delegation service validates role scope. |
| `identity.PropertyRoleAssignments` | Required | OrganizationId; PropertyId; PropertyMembershipId; RoleId | PK (PropertyMembershipId,RoleId); scoped membership FK; no global hotel Admin inheritance across properties. |
| `identity.Permissions` | Required | Code varchar(100); Description; ScopeKind | PK Code; bounded validated vocabulary, reconcile active Dining and dormant permission catalog. |
| `identity.RolePermissions` | Required | RoleId; PermissionCode | PK pair; FKs Role/Permission; role assignment does not bypass resource scope. |
| `identity.SecuritySessions` | Conditional | Id GUID; UserId; TokenHash?; FamilyId?; RevokedAtUtc?; ExpiresAtUtc; Version | Required if cross-host immediate session/refresh revocation is adopted; no plaintext tokens; do not invent new refresh API. |

### customer

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `customer.Customers` | Required for authenticated mobile | Id; Status; DisplayName; VerifiedPhone?; NormalizedEmail? | PK Id; phone/email not unique by assumption; customer is not a staff role or tenant CRM guest. |
| `customer.ExternalIdentities` | Required when external auth chosen | Id; CustomerId; Issuer/Provider; Subject (exact); VerifiedAtUtc | UQ exact (Issuer,Subject) with case/trailing-space-safe strategy tested on SQL; FK Customer; never trust browser-supplied subject. |
| `customer.GuestProfiles` | Required | Id; OrganizationId; CustomerId?; guest/contact/preferences fields | FK Organization; optional Customer link after verified association; IX org/phone and org/email NON-unique; no phone-only ownership. |

### rooms

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `rooms.RoomCategories` | Required | Id; OrganizationId; PropertyId; Code; Name; occupancy; base tariff; bed/board metadata; IsActive | UQ (PropertyId,Code); scoped property FK; nonnegative capacity/price; AK scoped Id. |
| `rooms.Rooms` | Required | Id; OrganizationId; PropertyId; RoomCategoryId; Number; Floor; OperationalStatus; QrVersion; RowVersion | UQ (PropertyId,Number); composite category/property FK; no arbitrary default PropertyId=1; no hard-delete historical rooms. |
| `rooms.RoomOperationalStates` | Required | RoomId; OrganizationId; PropertyId; CleaningStatus; AssignedUserId?; UpdatedAtUtc; RowVersion | PK RoomId; scoped Room FK; separates cleaning from room activation/sellability. |
| `rooms.HousekeepingTasks` | Required | Id; OrganizationId; PropertyId; RoomId; Kind; Status; AssigneeId?; Priority; timestamps | Scoped Room/assignee references; IX property/status/priority; bounded states; retain actor history. |
| `rooms.MaintenanceBlocks` | Required | Id; OrganizationId; PropertyId; RoomId; TaskId?; StartDate; EndDate?; ApprovedAtUtc?; ReleasedAtUtc? | Scoped room/task FKs; IX property/room/dates; valid dates; count at most once per room/night; end/release semantics require decision. |
| `rooms.RoomAmenities` | Required if preserving per-room overrides | OrganizationId; PropertyId; RoomId; AmenityId | PK (RoomId,AmenityId); scoped Room FK + Amenity FK; explicit override/inheritance semantics, not comma-separated names. |

### inventory

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `inventory.CategoryInventoryDays` | Required new concurrency anchor | OrganizationId; PropertyId; RoomCategoryId; StayDate; SellableCapacity; Held; Reserved; RowVersion | PK (PropertyId,RoomCategoryId,StayDate); scoped category FK; CHECK nonnegative counts and Held+Reserved<=SellableCapacity; capacity projection populated from verified physical supply under lock; do NOT make absent days unavailable as an unapproved business change. |
| `inventory.Holds` | Required | Id GUID; OrganizationId; PropertyId; RoomCategoryId; CustomerId?; ExpiresAtUtc; Status; QuoteId; IdempotencyKey | PK Id; scoped category/quote FKs; IX property/status/expiry; UQ caller/scope/idempotency; one fixed expiry cutoff per transaction. |
| `inventory.HoldNights` | Required | HoldId; OrganizationId; PropertyId; RoomCategoryId; StayDate; Units | PK (HoldId,StayDate); scoped Hold + InventoryDay FKs; Units>0; every held night changes capacity in same transaction. |

### booking

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `booking.Quotes` | Required | Id GUID; scope; RoomCategoryId; CustomerId?/guest session proof hash; arrival/departure; Currency; immutable totals; tax/policy versions; ExpiresAtUtc | Scoped property/category FK; UQ request key; hash/version immutable snapshot; server prices only; multiple category quote lines deferred until approved. |
| `booking.QuoteLines` | Required | Id; QuoteId; Kind; StayDate?; quantity; unit price; tax components; discount; total; enhancement reference? | FK Quote; IX quote/order; decimal reconciliation; no JSON-only FK authority; retain complete immutable display snapshot. |
| `booking.Reservations` | Required | Id; OrganizationId; PropertyId; Reference; CustomerId?; GuestProfileId?; Status; QuoteId; arrival/departure; RowVersion | UQ (PropertyId,Reference); scoped guest/quote FKs; IX property/status/arrival, CustomerId; valid half-open dates; walk-ins need no customer identity. UQ accepted QuoteId where present for one-quote/one-booking semantics. |
| `booking.ReservationRooms` | Required | Id; scope; ReservationId; RoomCategoryId; Adults; Children; BoardPlan; agreed totals | Scoped Reservation/category FKs; one room-unit row initially; multiple units supported only when workflow approved. |
| `booking.ReservationNights` | Required | ReservationRoomId; scope; StayDate; agreed price/tax/discount; inventory state | PK (ReservationRoomId,StayDate); scoped inventory FK; immutable nightly snapshots; inventory count derived/reconciled, not another unsynchronized authority. |
| `booking.BookingGuests` | Required | Id; scope; ReservationId; ReservationRoomId?; GuestProfileId?; name/contact snapshots; occupancy category | Scoped FKs; minimal encrypted/restricted ID-proof reference; do not require every guest to have an app account. |
| `booking.EnhancementSnapshots` | Required | Id; scope; ReservationId; CatalogEnhancementId?; code/name/pricing/tax/quantity snapshots; HandoffKey; HandoffStatus | UQ (PropertyId,HandoffKey) when present; immutable amounts; catalog changes do not rewrite booked values. |
| `booking.StatusHistory` | Required | Id GUID; scope; ReservationId; PreviousStatus; NewStatus; ActorId?; Reason; CreatedAtUtc; OperationId | Scoped Reservation FK; UQ transition OperationId; append-only; insert with state change. |
| `booking.AmendmentRequests` | Required for existing amendment workflows | Id GUID; scope; ReservationId; ExpectedVersion; proposal/quote; Status; payment/refund links | Scoped Reservation FK; IX property/booking/status; competing financial/inventory effects one approved workflow. |

### stay

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `stay.Stays` | Required | Id; scope; ReservationRoomId?; lead guest snapshot; actual/planned arrival/departure; Status; RowVersion | Scoped reservation FK; walk-in supported; only one active stay per reservation room; no separate editable booking duplicate. |
| `stay.RoomAssignments` | Required | Id; scope; ReservationRoomId?; StayId?; RoomId; FromUtc; ToUtc; Status | Scoped room/reservation/stay FKs; IX room/range/status; CHECK To>From; overlap prevented transactionally, not by CHECK alone. |
| `stay.RoomOccupancyNights` | Required overlap guard | scope; RoomId; StayDate; AssignmentId | PK (PropertyId,RoomId,StayDate); scoped Room/Assignment FKs; protects overnight assignment uniqueness; subday conflicts additionally interval-locked. |
| `stay.StayDepartures` | Required compatibility/event record | StayId; scope; ActorId; DepartedAtUtc; OperationId | PK StayId; scoped Stay FK; UQ OperationId; checkout + finance gate + release atomic. |

### pricing

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `pricing.TaxConfigurations` | Required | Id; scope; Version; valid dates; room/food/service rates; threshold; inclusive flag; rounding policy | UQ (PropertyId,Version); no legal rates inserted by design; snapshot selected version; approval of fractional rate precision required. |
| `pricing.EnhancementCatalog` | Required | Id; scope; Code; Label; PricingType; UnitPrice; TaxConfigId?; enabled; handoff kind | UQ (PropertyId,Code); FK property; preserve existing per-stay/night/guest calculations and feature gates. |
| `pricing.RatePlans` | Conditional / defer until approved | Id; scope; RoomCategoryId; Code; BoardPlan; terms; Currency; Status | Create only for real selectable plans; board-plan string is not proof legacy rate-plan entities exist. |
| `pricing.NightlyPrices` | Conditional / defer until dated pricing enabled | scope; RoomCategoryId; RatePlanId; StayDate; Amount; restrictions | PK (PropertyId,RatePlanId,StayDate); scoped parents; no invented missing-day price or auto-created plan. |
| `pricing.PricingRules` | Deferred | Approved eligibility/priority/effective rules | No generic rules engine until required; simple category base tariff preserves present behavior. |
| `pricing.DiscountDefinitions` | Conditional | Approved code/eligibility/date limits | Not needed for manual audited folio discounts; no automatic promotion/coupon rules invented. |

### finance

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `finance.Folios` | Required | Id; scope; StayId?; ReservationId?; Currency; Status; RowVersion | Scoped stay/reservation FKs; filtered UQ primary folio/stay if that cardinality approved; balances from authoritative entries. |
| `finance.FolioEntries` | Required | Id; scope; FolioId; Kind; quantities; agreed amounts/tax/discount; source; reversal/void evidence; OperationId | Scoped Folio FK; UQ scoped posting key; preserve historical values; no delete; explicitly approved void metadata or reversal entries. |
| `finance.Invoices` | Required | Id; scope; FolioId; Series; Number; IssuedAtUtc; legal/guest snapshots; totals; Status | UQ (PropertyId,Series,Number); scoped Folio FK; issued totals immutable; legal numbering scope must be approved. |
| `finance.InvoiceLines` | Required | Id; scope; InvoiceId; source entry; description; SAC/HSN?; quantity; unit/tax/discount/net snapshots | Scoped Invoice/entry FKs; codes nullable rather than fabricated; append-only issued lines. |
| `finance.NumberSequences` | Required for invoices | scope; Series; FinancialPeriod; NextValue; RowVersion | PK (PropertyId,Series,FinancialPeriod); locked increment in invoice transaction; statutory gap/void rules require accountant sign-off. |
| `finance.PaymentIntents` | Required | Id GUID; scope; MerchantAccountId; ReservationId?/HoldId?; ProviderOrderId; Amount; Currency; Status | UQ provider+merchant+order; scoped links; amount>0; no card credentials; stable request ID. |
| `finance.PaymentCaptures` | Required | Id; scope; IntentId; ProviderPaymentId; Amount; Currency; VerifiedAtUtc; Status | UQ provider+merchant+payment; scoped intent FK; immutable verified evidence; browser return is not capture verification. |
| `finance.PaymentAllocations` | Required | Id; scope; CaptureId?/offline PaymentReceiptId?; FolioId; Amount; OperationId | Scoped finance FKs; positive allocation; exactly one source; sum limits enforced under locked payment aggregate. |
| `finance.PaymentReceipts` | Required | Id; scope; StayId?/FolioId; Method; Reference?; Amount; RecordedBy; Status; OperationId | Offline Pay-at-Hotel receipt authority; UQ operation, conditional method/reference uniqueness; preserve proof/void trail. |
| `finance.Refunds` | Required | Id GUID; scope; CaptureId?/ReceiptId?; Amount; Currency; Status; Reason; ProviderRefundId? | Scoped original-payment FK; positive business amount; ledger sign explicit; pending+settled refunds reserve remaining refundable funds. |
| `finance.RefundEvents` | Required | Id GUID; scope; RefundId; PreviousStatus; NewStatus; evidence ref; OperationId; UTC | Scoped Refund FK; UQ operation/provider event; append-only. |
| `finance.ReconciliationRuns` | Required before production payments | Id; scope; Provider; MerchantAccountId; period; Status | IX merchant/period; keep imported statement evidence; provider reconciliation separate from customer payment state. |
| `finance.ReconciliationItems` | Required before production payments | Id; scope; RunId; provider reference; local match; expected/actual; resolution | Scoped Run/capture/refund links; UQ run/provider row; retain manual review decisions. |
| `finance.Purchases` | Required for existing Accounts UI | Id; scope; Supplier; invoice ref/date; tax/discount/totals; payment/due status | Scoped property FK; IX property/supplier/ref and property/status/due; do not impose new supplier-ref uniqueness without review. |
| `finance.PurchaseLines` | Required for existing Accounts UI | Id; scope; PurchaseId; item snapshot; quantity/rate/tax/discount/amount | Scoped Purchase FK; draft corrections allowed; issued/accounted deletion restrictions. |

### integration

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `integration.WebhookInbox` | Required | Id GUID; Provider; MerchantAccountId; ProviderEventId?; dedup hash; received UTC; status; payload hash/encrypted evidence | UQ authenticated provider identity+event or approved dedup key; verified merchant maps property; retries do not duplicate capture. |

### dining

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `dining.Venues` | Required when dining enabled | Id; scope; Code; Name; image; Status | UQ (PropertyId,Code); scoped property FK. |
| `dining.Tables` | Required when table service enabled | Id; scope; VenueId; Code; capacity; Status | UQ (PropertyId,VenueId,Code); scoped Venue FK. |
| `dining.OperatingSchedules` | Required when dining enabled | Id; scope; VenueId; day/time interval; timezone | Scoped Venue FK; interval checks; property timezone. |
| `dining.Menus` | Required when dining enabled | Id; scope; VenueId; Name; effective period; Status | Scoped Venue FK; IX venue/status. |
| `dining.MenuCategories` | Required when dining enabled | Id; scope; MenuId; Label; DisplayOrder | Scoped Menu FK; IX menu/order. |
| `dining.MenuItems` | Required when dining enabled | Id; scope; MenuCategoryId; Code; Name; Price; TaxConfigId?; IsAvailable; media | Scoped category FK; positive/nonnegative approved pricing; avoid global cross-property item IDs. |
| `dining.ModifierGroups` | Required if preserving existing modifiers | Id; scope; MenuItemId; name; selection limits | Scoped MenuItem FK; CHECK min/max valid. |
| `dining.ModifierOptions` | Required if preserving existing modifiers | Id; scope; GroupId; label; PriceDelta; Status | Scoped Group FK; signed delta only if existing rules allow. |
| `dining.Orders` | Required when dining enabled | Id; scope; StayId?/GuestAccessId?; VenueId?; TableId?; Status; totals; OperationId | Scoped parents; UQ property/request key; room billing requires verified resident. |
| `dining.OrderLines` | Required when dining enabled | Id; scope; OrderId; MenuItemId?; agreed item/modifier price snapshots; KitchenStatus | Scoped Order/item FKs; IX order/status; ordered prices immutable; never trust client Items graph. |
| `dining.OrderStatusHistory` | Required when dining enabled | Id GUID; scope; OrderId; From/To; Actor; UTC; OperationId | Scoped Order FK; UQ event/operation; append-only, same transaction as update. |

### service

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `service.Requests` | Required | Id; scope; StayId?; RoomId?; GuestProfileId?; Kind; Status; Assignee; OperationId | Scoped references; UQ request key; typed workflow linkage validated; status/history and service gates. |
| `service.RequestHistory` | Required | Id GUID; scope; RequestId; state/action; actor; UTC; OperationId | Scoped Request FK; append-only; mandatory mutation audit in same transaction. |
| `service.LaundryItems` | Required when laundry enabled | Id; scope; Code; Label; UnitPrice; TaxConfigId?; Status | UQ (PropertyId,Code); pricing catalog, no order price lookup after submission. |
| `service.LaundryOrders` | Required when laundry enabled | Id; scope; RequestId?; StayId; Status; price/tax snapshots; FolioEntryId?; OperationId | Scoped Stay/Request/Folio refs; UQ operation; resident rule and one posting enforced. |
| `service.LaundryOrderLines` | Conditional normalization | Id; scope; OrderId; ItemId?; quantity; price/tax snapshots | Required if actual multi-item workflow preserved; otherwise retain one-line service snapshot without empty table. |
| `service.QrAccessGrants` | Required | Id GUID; scope; RoomId?; StayId?; Purpose; TokenHash; Version; ExpiresAtUtc; RevokedAtUtc? | UQ token hash; scope/resource FKs; current room/version/resident checks for every mutation; no raw bearer token. |
| `service.ConciergeRequests` | Conditional: retain when existing module enabled | scope; RequestId; StayId?; RoomId?; task details | one typed extension per Request; scoped references; PK Id unless declared PropertyId; operational history retained. |
| `service.LuggageRecords` | Conditional: retain when existing module enabled | scope; Id; RequestId?; StayId?; RoomId?; handling state | scoped stay/room; retain custody/history; PK Id unless declared PropertyId; operational history retained. |
| `service.TransportBookings` | Conditional: retain when existing module enabled | scope; Id; RequestId?; StayId?; schedule; driver/vehicle; state; agreed charges | required scope; bounded Status; IX property/status/schedule; PK Id unless declared PropertyId; operational history retained. |
| `service.ValetRecords` | Conditional: retain when existing module enabled | scope; Id; RequestId?; StayId?; vehicle/custody state; charge link | scoped custody and charge links; avoid shared transport/valet authority; PK Id unless declared PropertyId; operational history retained. |
| `service.WakeUpCalls` | Conditional: retain when existing module enabled | scope; Id; StayId?; RoomId?; scheduled UTC; Status | IX property/status/schedule; request dedup key; PK Id unless declared PropertyId; operational history retained. |
| `service.WakeUpAttempts` | Conditional: retain when existing module enabled | scope; Id; WakeUpCallId; AttemptNumber; UTC; result | scoped parent; UQ call/attempt; PK Id unless declared PropertyId; operational history retained. |
| `service.LostAndFound` | Conditional: retain when existing module enabled | scope; Id; RoomId?; possible StayId?; custody; claimant proof; state | restricted PII; no guest ownership by item ID alone; PK Id unless declared PropertyId; operational history retained. |
| `service.GuestComplaints` | Conditional: retain when existing module enabled | scope; Id; RequestId?; StayId?; state; recovery decision; FolioEntryId? | scoped links; recovery permission and exactly-once credit; PK Id unless declared PropertyId; operational history retained. |
| `service.SpecialOccasions` | Conditional: retain when existing module enabled | scope; Id; StayId?; RoomId?; date; state | no nullable unknown property; guest privacy; PK Id unless declared PropertyId; operational history retained. |
| `service.MinibarConsumptions` | Conditional: retain when existing module enabled | scope; Id; StayId; RoomId; item snapshot; FolioEntryId?; OperationId | UQ posting operation; scoped stay/room; PK Id unless declared PropertyId; operational history retained. |
| `service.BreakfastSettings` | Conditional: retain when existing module enabled | scope; PropertyId; included/extra rules; VenueId? | one/property; approved configured prices only; PK Id unless declared PropertyId; operational history retained. |
| `service.BreakfastLogs` | Conditional: retain when existing module enabled | scope; Id; StayId; business date; covers; agreed rates; FolioEntryId?; OperationId | UQ property/idempotency; remaining-cover check serialized; PK Id unless declared PropertyId; operational history retained. |
| `service.RoomUpgradeRecords` | Conditional: retain when existing module enabled | scope; Id; StayId; old/new RoomId; agreed price difference; OperationId | scoped rooms; inventory+assignment+folio transaction; PK Id unless declared PropertyId; operational history retained. |
| `service.SalonServices` | Conditional: retain when existing module enabled | scope; Id; Code; duration; price; status | property/code unique; only enabled catalog; PK Id unless declared PropertyId; operational history retained. |
| `service.SalonBookings` | Conditional: retain when existing module enabled | scope; Id; ServiceId; StayId?; interval; state; charge snapshot | scoped booking/folio; scheduling serialized; PK Id unless declared PropertyId; operational history retained. |
| `service.RecreationFacilities` | Conditional: retain when existing module enabled | scope; Id; Code; kind; configuration | property scope mandatory; PK Id unless declared PropertyId; operational history retained. |
| `service.PoolPasses` | Conditional: retain when existing module enabled | scope; Id; StayId?; facility; covers; charges | scoped facility/stay, one posting; PK Id unless declared PropertyId; operational history retained. |
| `service.BusinessCenterBookings` | Conditional: retain when existing module enabled | scope; Id; StayId?; facility; interval; charges | scoped scheduling, one posting; PK Id unless declared PropertyId; operational history retained. |
| `service.LoungeAccessRecords` | Conditional: retain when existing module enabled | scope; Id; StayId?; room?; entitlement/charges | scoped entitlement and one posting; PK Id unless declared PropertyId; operational history retained. |

### wellness

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `wellness.SpaServices` | Required when spa enabled | Id; scope; Code; DurationMinutes; Price; TaxConfigId?; Status | Scoped property FK; duration>0; no demo tax imposed in schema. |
| `wellness.SpaRooms` | Required when spa enabled | Id; scope; Code; Status | UQ property/code. |
| `wellness.Therapists` | Required when scheduling enabled | Id; scope; UserId?; DisplayName; Status | Optional staff FK with same organization; scheduler authority is not a login role. |
| `wellness.Appointments` | Required when spa enabled | Id; scope; ServiceId; StayId?; TherapistId?; SpaRoomId?; FromUtc; ToUtc; Status; agreed amounts; OperationId | Scoped FKs; interval/status indexes; interval conflicts serialized across hosts; booking state/history and posting atomic. |

### system

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `system.AuditEvents` | Required | Id GUID; OrganizationId?; PropertyId?; ActorId?; Action; subject; previous/new state; UTC; OperationId; sanitized details | PK Id; UQ OperationId+event kind; IX tenant/property/time/subject; append-only; explicit platform-event scope; no secret payloads. |
| `system.Documents` | Required | Id GUID; scope; InvoiceId?/ReservationId?/StayId?; Kind; immutable storage ref; content hash; Version | Typed scoped links; file bytes external by default; generated snapshots not regenerated from changed prices. |
| `system.DocumentAccessGrants` | Required for public documents | Id GUID; scope; DocumentId; TokenHash; Purpose; expiry/revocation | Scoped Document FK; UQ hash; no numeric anonymous ownership bypass. |
| `system.OutboxMessages` | Required | Id GUID; scope; EventId; Kind; payload; NotBeforeUtc; lease owner/expiry; attempt count; Status | UQ event+destination; indexed queue; transactional enqueue, conditional lease; at-least-once delivery and idempotent consumer. |
| `system.DeliveryAttempts` | Required | Id; OutboxMessageId; AttemptNumber; provider message ID; result; UTC | FK Outbox; UQ message/attempt; redact payloads; retention separate from audit. |
| `system.NotificationMessages` | Required | Id GUID; scope; AudienceKind; TargetUserId?/CustomerId?; Department?; event ref; content | Explicit staff/customer audiences; scope/recipient validation; IX recipient/property/time. |
| `system.NotificationReceipts` | Required | NotificationId; recipient identity; ReadAtUtc | PK notification+recipient; enforce intended recipient and scope, not caller-supplied arbitrary UserId. |
| `system.BusinessDates` | Required for current close/checkout | PropertyId; OrganizationId; OpenDate; RowVersion | PK property; locked close/open transition. |
| `system.BusinessDateCloseSnapshots` | Required | Id; scope; BusinessDate; immutable financial/operational summary; actor; UTC | UQ property/date; append-only finalized snapshot; aggregate close and numbering consistent. |
| `system.OperationReceipts` | Required | OperationId GUID; scope; actor/caller; operation type; request hash; committed result/resource; UTC | UQ scope/caller/type/idempotency key; immutable committed proof for ambiguous outcome, no plaintext credentials. |
| `system.AutomationEvents` | Conditional: preserve enabled automation/attention | Id GUID; scope; event type; resource; correlation; occurred UTC | append-only event envelope; UQ source event; keep distinct from security audit; bounded histories/retention. |
| `system.AutomationRules` | Conditional: preserve enabled automation/attention | Id; scope; trigger; template/destination; enabled; version | scoped property; validate recipients/actions; no cross-tenant arbitrary rule execution; bounded histories/retention. |
| `system.AutomationExecutions` | Conditional: preserve enabled automation/attention | Id GUID; scope; EventId; RuleId; rule-version snapshot; result | scoped event/rule FKs; UQ event/rule/version; one outbox enqueue per destination; bounded histories/retention. |
| `system.AttentionQueueItems` | Conditional: preserve enabled automation/attention | Id; scope; department; subject; severity; state; idempotency key | UQ property/idempotency; scoped read/write and authoritative source links; not a second booking state; bounded histories/retention. |

### commercial

| Proposed table | Necessity / gate | Columns beyond common conventions | Keys, relationships and safeguards |
|---|---|---|---|
| `commercial.EventSpaces` | Conditional: existing commercial module | scope; Id; Code; capacity; status | UQ property/code; PK Id; no financial/history cascades. |
| `commercial.MeetingPackages` | Conditional: existing commercial module | scope; Id; label; configured price; terms | scope catalog; package snapshot at booking; PK Id; no financial/history cascades. |
| `commercial.MeetingBookings` | Conditional: existing commercial module | scope; Id; EventSpaceId; interval; attendees; state | scoped space; serialized overlap protection; PK Id; no financial/history cascades. |
| `commercial.MeetingAvRequirements` | Conditional: existing commercial module | scope; Id; MeetingBookingId; required item snapshot | scoped booking FK; PK Id; no financial/history cascades. |
| `commercial.BanquetOrders` | Conditional: existing commercial module | scope; Id; VenueSpaceId; EventDate; plan; status | scoped space; department work linked; PK Id; no financial/history cascades. |
| `commercial.BanquetTasks` | Conditional: existing commercial module | scope; Id; BanquetOrderId; department; status | scoped order FK; PK Id; no financial/history cascades. |
| `commercial.WeddingPlans` | Conditional: existing commercial module | scope; Id; client/event details; state | scoped property FK; PK Id; no financial/history cascades. |
| `commercial.WeddingSegments` | Conditional: existing commercial module | scope; Id; WeddingPlanId; interval; venue | scoped plan FK; PK Id; no financial/history cascades. |
| `commercial.EventRoomBlocks` | Conditional: existing commercial module | scope; Id; RoomCategoryId; EventAccountId?; WeddingPlanId?; dates; units; cutoff; release | scoped category; no global room-type string fallback; capacity protocol mandatory; PK Id; no financial/history cascades. |
| `commercial.EventAccounts` | Conditional: existing commercial module | scope; Id; organizer; billing details; status | property scope; no unrelated guest folio mutation; PK Id; no financial/history cascades. |
| `commercial.EventFolios` | Conditional: existing commercial module | scope; Id; EventAccountId; Currency; state | scoped account FK; PK Id; no financial/history cascades. |
| `commercial.EventFolioEntries` | Conditional: existing commercial module | scope; Id; EventFolioId; amount/tax/discount/source; OperationId | scoped parent; UQ posting operation; append history; PK Id; no financial/history cascades. |
| `commercial.EventDeposits` | Conditional: existing commercial module | scope; Id; EventAccountId; EventFolioId?; amount; receipt ref | scoped parents; allocation/reconciliation, not duplicate payment authority; PK Id; no financial/history cascades. |
| `commercial.CorporateAccounts` | Conditional: existing commercial module | scope; Id; Code; company; reviewed credit terms | property code unique; tax identity not assumed globally unique; PK Id; no financial/history cascades. |
| `commercial.CorporateContacts` | Conditional: existing commercial module | scope; Id; CorporateAccountId; contact details | scoped corporate FK; restricted PII; PK Id; no financial/history cascades. |
| `commercial.CorporateRates` | Conditional: existing commercial module | scope; Id; CorporateAccountId; category/plan; effective dates; agreed rate | scoped parents; enable only with approved contract/rate precedence; PK Id; no financial/history cascades. |
| `commercial.CityLedgerTransfers` | Conditional: existing commercial module | scope; Id; source FolioId; StayId; CorporateAccountId; amount; OperationId | scoped parents; UQ transfer operation; lock both ledgers; PK Id; no financial/history cascades. |
| `commercial.CityLedgerInvoices` | Conditional: existing commercial module | scope; Id; CorporateAccountId; source transfer; issued number; immutable totals | scoped refs; same invoice authority or explicit separate legal series; PK Id; no financial/history cascades. |

### 5.1 What should not be separate tables initially

- No duplicate generic Users + StaffIdentity credentials; use Identity user/store, with scoped grants.
- No universal Customer→Organization membership; customers own reservations, organizations own CRM data.
- No per-property clone of the entire schema/database unless a future isolation/regulatory requirement justifies it.
- No arbitrary key/value settings engine when existing typed feature/settings fields suffice.
- No RatePlans/PricingRules/DiscountDefinitions merely because the names are common in hotel systems. Current category/physical tariffs and board codes do not establish a full plan engine.
- No permanent saved-cart table unless cross-device dining cart restoration is an approved need; reconstruct order price from validated menu selections.
- No generic BackgroundJobs table solely for the existing expiry loop. Outbox leases plus current operation records support retries; add durable scheduling records only for jobs that actually require persisted schedules (wakeups already do).
- No binary image storage in SQL by default. Store owned media/document metadata, integrity hashes and secure storage references; choose production file/object storage separately.
- No second balance/ledger authority for each service. Services post once into the shared folio/payment allocation boundary.
- No new loyalty, subscription, hotel commission or platform-fee tables: these are not established by this legacy assessment's approved scope.

### 5.2 Index and constraint implementation rules

- Index all referencing tenant/property/aggregate FKs that support normal joins. Composite keys count as index support; do not duplicate an identical index.
- Register property-scoped query indexes: reservation arrival/status/customer; room category/sellability; maintenance dates; hold status/expiry; service assignment/status; finance folio/date/status; outbox due/status/lease.
- Exact external subjects/provider IDs need a documented bounded representation. SQL string equality can ignore trailing spaces even with binary collation; use an exact byte key or a tested collation + byte-length strategy, with exact re-read on uniqueness conflict. Do not assert BIN2 alone provides exact identity equality.
- Provider transaction uniqueness must include provider and merchant/account context; old globally unique strings are not assumed globally unique across every gateway.
- Email uniqueness is an approved account policy, not automatic because a column is called Email. Unknown/shared phone numbers must not be globally unique.
- SQL filtered index predicates must be SQL Server-specific, reviewed and tested with required connection SET settings (ANSI_NULLS/PADDING/WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL, QUOTED_IDENTIFIER ON; NUMERIC_ROUNDABORT OFF). Do not copy provider filter literals without validation.
- No SQL CHECK can assert total refunded across multiple rows or arbitrary date-range non-overlap. Use locked commands, unique night keys and integration tests.
- No cascading path from Organization/Property/User deletion into bookings, invoices, audit or posted ledgers. Disable accounts/catalogs and retain actor snapshots.
- DB-level append-only permissions must match application void/reversal semantics: existing FolioItem allows audited void metadata changes. Either grant only controlled metadata-column updates or adopt reversal rows after compatibility approval; do not claim both unrestricted UPDATE and enforced append-only history.
- Stored procedures are not required for ordinary CRUD. Narrow reviewed capacity/finance procedures are an option if all writers can use them; do not duplicate business rules between EF and procedures.

## 6. Inventory, booking and transaction design

### 6.1 Preserve existing semantics explicitly

- Checkout-exclusive dates and overlapping stay detection.
- Active physical rooms in the selected category; out-of-inventory cleaning states; active stays, Pending/Confirmed reservations, unexpired Active holds and event blocks all affect capacity.
- Ten-minute holds are current source behavior (InventoryHoldService:69), not a new permanent policy decision.
- Current category booking and assigned physical-room workflows must reconcile; a stay converted from a reservation must not consume a second unit.
- No price/policy recalculation of accepted bookings.
- Pay at Hotel does not mean settled; verified online capture is independent of the browser checkout return.
- Cancel/no-show/refund restrictions remain until explicitly replaced. Existing ReservationRefundService:49–109 requires eligible capture, same merchant/property, allowed booking status and refund bounds.
- New nightly anchor rows may be populated under the aggregate lock from verified physical supply. **Absent rows must not silently change legacy availability to unavailable.** If the business instead wants explicit configured nightly allotment, that is a separate signed-off rule and cutover/backfill requirement.
- Capacity reductions/maintenance that conflict with existing stays/bookings require a defined denial or manual relocation process; never silently reduce commitments or invent overbooking.

### 6.2 One lock protocol for all capacity writers

Recommended initial implementation: a **transaction-owned SQL application lock per property**, then deterministic aggregate/row lock order. It trades some throughput for understandable cross-host correctness. Finer category/night locks may follow measured need, but only after all writers share the same order.

1. Authenticate and validate actor scope/resource relationships before any expiry/background side effects.
2. Begin transaction via an operation-aware execution-strategy/unit-of-work boundary; no independent nested commits.
3. Acquire property lock with bounded timeout, explicit database principal/resource namespace, LockOwner=Transaction. Check every return code; timeout/cancel/deadlock is not success.
4. Revalidate permission/version/resource relationships after waiting where mutation revocation guarantees require it.
5. Read one database UTC cutoff for expiry/lease decisions.
6. Lock required category/night rows in ascending category/date order; assignments in ascending room/date; booking/hold/folio/payment aggregates in a documented consistent sequence.
7. Perform conditional status/version changes; validate expected affected-row counts.
8. Persist capacity, reservation/stay/assignment effects, immutable history, audit/outbox and OperationReceipt in one commit.
9. Release locks via commit/rollback; no Session-owned locks left in pooled connections.

All room status, maintenance, group block, reservation/amendment, hold expiry, capture confirmation, cancellation, check-in and upgrade paths must follow this protocol. A rowversion alone or a process SemaphoreSlim does not prevent last-room races. SQL snapshot/read-committed snapshot can assist readers only after testing; it does not replace write coordination.

[SQL application-lock semantics](https://learn.microsoft.com/en-us/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql) and [locking hints](https://learn.microsoft.com/en-us/sql/t-sql/queries/hints-transact-sql-table) support these mechanisms; the actual protocol remains a proposed implementation requiring SQL tests.

### 6.3 Required operation boundaries

| Operation | One local SQL transaction must include | External work / failure behavior |
|---|---|---|
| Create/replace hold | Request receipt/hash check; property/category authorization; atomic replacement release; capacity validation; all hold nights; quote link | Reject changed payload under same key; no partial nights |
| Create/confirm booking | Live expected hold/state; release held/convert to reserved without double count; booking room/nights/guest snapshots; history/audit/receipt | Provider checkout initiated outside transaction; don't reserve again on duplicate callback |
| Walk-in/check-in | Capacity/assignment overlap check; reservation/stay association; room occupancy; folio initial entries; state history | No network calls while holding SQL locks |
| Date/category amendment | Old/new category-night locks; capacity move; price/policy amendment snapshot; state/history | Required extra payment/refund state coordinated through explicit pending workflow |
| Cancellation/expiry/no-show | Expected state + payment restrictions; capacity release exactly once; status history; audit/receipt | Provider refund request is separate durable intent, not a rollbackable SQL call |
| Online capture vs expiry | Lock same property/hold/booking and payment aggregate; unique authenticated capture; single state winner | Late paid/expired capture goes to approved review/refund state; do not silently overbook |
| Room activation/maintenance | Validate conflicting assignments/stays/commitments; update room/block/capacity consistently; history | Future EndDate vs explicit release decision must be resolved first |
| Physical assignment/upgrade | All involved rooms/nights in order; category capacity conversion; assignment/upgrade/folio differences; audit | Subday intervals need locked overlap test beyond overnight unique keys |
| Checkout | Verify authoritative folio/payments; immutable invoice snapshot/sequence; departure; room housekeeping state; history/outbox | Repeated call returns committed outcome; failed invoice/audit prevents partial checkout |
| Dining/laundry/spa posting | Service status/line snapshot + exactly-once folio posting + audit/outbox | Scheduling lock for spa resources must span hosts |
| Refund/payment allocation | Original payment aggregate locked; amount/currency/merchant/ownership verified; available balance reserved; intent/history | Provider call uses stable idempotency key; result reconciled, never fake success |
| Business-date close/city-ledger transfer | Locked date/folios/invoices and destination account; balanced transfer/close snapshot/receipt | Explicit override permission, no arbitrary caller boolean authority |

**No distributed transaction with Cashfree is assumed.** Persist outbound intent/outbox first, call provider outside SQL, then apply independently verified result idempotently.

### 6.4 Retries and uncertain commits

- Generate operation/event IDs before execution and persist immutable request hash + resulting resource/status in the same commit.
- A disconnection during commit means outcome unknown, not automatic rollback. On a fresh connection verify the OperationReceipt/external reference under exact scope.
- If committed, return/reconstruct that result. If proven not committed, retry only the whole safe local operation. If unresolved, return a sanitized retriable/uncertain outcome and reconcile; do not replay provider charges, refunds, capacity release or role changes blindly.
- Retry on deadlock/temporary SQL error within bounded policy, after rollback; never retry validation/authorization errors or mutate a request hash.
- Unique keys supplement retries and conditional updates; exception handling must re-read the exact expected entity and verify all identity fields.
- Multi-host workers claim rows conditionally with lease expiry and bounded attempts; permanent failures create review state. Delivery is at least once, with deduplication, not an unsupported exactly-once promise.
- Durable audit is inserted with its business change. General ILogger telemetry may fail independently; HotelAuditService's current swallow-on-failure semantics are insufficient for mandatory security/financial history.

## 7. Legacy API/service compatibility and reuse

**Reuse means preserve proven logic/contracts, not leave all current DbContext code unchanged.** No route or UI is changed by this assessment. Characterization tests must capture status codes, redirects, validation messages, view-model fields, current IDs, antiforgery and authorization before adaptation.

| Legacy module / evidence | Reuse | Database-coupled work / proposed abstraction | API decision |
|---|---|---|---|
| Tenant/property management; TenantContext; ClientAdmin/PropertySetup/Management/Profile controllers | Existing management workflows, field validation and view models | IOrganizationRepository, IPropertyRepository, scoped staff-access resolver; eliminate fail-open/default scope | Adapt existing staff routes; correct permissions without redesigning UI |
| Identity/AdminSeeder/HotelRoleClaimsTransformation/AdminAuth | Supported Identity password hashing, token providers and cookie contracts | New Identity mappings/stores, scoped permission resolver, transactional administration; explicit bootstrap command | Preserve safe login/account contracts; replace unsafe legacy target/delegation behavior |
| Palace public pages/property website | Existing Razor/content presentation | IPublicPropertyQueries and catalog/media/policy projections; classify static vs stored content | Preserve MVC pages; customer JSON endpoints require explicit DTOs, not returning ViewResults |
| Rooms/RoomCategories/InventoryCalendar | Occupancy/media fallback concepts and room configuration UI | IRoomCatalogRepository + IAvailabilityQueries; normalize media/amenities, explicit scope | Adapt routes/view models; do not bind modern entities directly |
| RoomAvailabilityService / InventoryReconciliationService | Checkout-exclusive interval math and characterized capacity rules | IInventoryCoordinator owns all writers; SQL read projections and reconciliation | Adapt availability results; SQL parity/last-room testing required |
| BookingController Review/CreateBooking | Server quote calculation, validation and accepted snapshots | IQuoteService + IReservationCommands; move controller-held SQL transaction to application boundary | Preserve browser/session UX; mobile booking API is a separate authorized contract |
| InventoryHoldService / expiry worker | Request-payload idempotency checks and lifecycle concepts | SQL hold/night coordinator, shared clock/locks/receipts | Adapt internals; don't run expiry against legacy during modern tests |
| ReservationService/amendment/CheckIn/CheckOut/RoomUpgrade | State restrictions, availability checks, occupancy and business workflows | IReservationRepository + IStayRepository inside same transaction coordinator | Preserve staff action/view contracts; HTTP ownership checks at boundary |
| TaxService / enhancement calculator | Decimal calculation and current pricing modes, where approved | IPricingConfigurationRepository; immutable versioned quote inputs | Reuse pure calculations after documenting demo defaults and policy discrepancies |
| FolioLedgerService/FolioPostingService/BillingService/InvoiceService | Reconciled line/rollup formulas, idempotent source-posting concepts and invoice presentation | IFolioRepository, IPaymentLedgerRepository, IInvoiceNumberAllocator; explicit transaction composition | Adapt finance endpoints, preserve dashboard totals; do not clone duplicate balances |
| CashfreePaymentService (Repository/Service) | External HTTP client/signature/verification routines subject to security review | IPaymentGateway and merchant-scoped intent/capture/refund repositories | Preserve provider contract; browser returns never authorize capture |
| PaymentWebhookController / ReservationPaymentService / ReservationRefundService | Authenticated provider-event processing and eligibility checks | Inbox/outbox, durable dedup, merchant scoping and conditional state application | Adapt verified callbacks; replace weak duplicate/uncertain-outcome paths |
| GuestController / public Confirmation | Presentation can be preserved | Narrow guest booking/service commands with validated capability/ownership | **Replace/protect unsafe underlying actions**, not reuse numeric-ID disclosure/entity binding |
| GuestPortalController / QR registry | Service registry, branded QR presentation and guest workflow | IQrAccessService + unified active grant/stay/property validation; external keys | Adapt every action consistently; retire bypass paths without unrelated redesign |
| Dining MenuManagementService / RestaurantService / RoomServiceWorkflowService | Menu modifiers, pricing snapshots, kitchen/delivery state concepts | IDiningCatalogRepository + IOrderCommands + one folio posting path | Adapt MVC/JSON; identical permissions for form and JSON transitions |
| LaundryService / SpaService / SalonService | Catalog selection, resident validation, scheduling/status UI | ILaundryRepository, ISpaScheduler, typed service commands | Adapt; replace process-only spa lock; no hardcoded demo tax promoted to production |
| Housekeeping/maintenance/room status | Task state and maintenance approval concepts | IRoomOperationsCommands sharing inventory lock and audit transaction | Adapt; do not let maintenance bypass capacity/assignment guarantees |
| Concierge/Luggage/GuestRequest/WakeUp/Transport/Valet/Minibar/Complaints | Typed workflows, department concepts, source-posting keys | Scoped service repositories + shared financial posting/outbox; explicit custody/state histories | Preserve enabled department workflows and live resource checks |
| Breakfast/lounges/recreation | Entitlement and usage concepts | Scoped entitlement/consumption repository, exactly-once charge posting | Adapt only if enabled; approval required for financial/tax discrepancies |
| Events/Banquet/MICE/weddings | Existing views, plans and business steps | IEventRepository/EventInventoryCoordinator/EventBilling; group blocks must join inventory protocol | Feature-gated cutover; no independent SQL slice mixing old capacity |
| Corporate/city ledger/night audit | Credit/close concepts and source-linked transactions | ICorporateAccounts, transactional ledger transfer and business-date repositories | Feature-gated; preserve history and explicit override authorization |
| CRM/GuestProfiles | Guest preferences and scoped service matching | IGuestProfileRepository, verified optional customer link | Staff CRM APIs stay staff-only; not customer login/profile APIs |
| Documents/Invoice rendering | Existing document presentation/template calculations | IDocumentStore/secure grants/content hashes/immutable snapshot reads | Retain safe MVC document contract; replace unsecured token/numeric lookup chains |
| Notifications/Realtime/OperationalAttention | Staff presentation, departments and queues | Scoped recipient queries, durable outbox, recipient auth and connection revocation | Staff data not reused as customer notifications without explicit audience contract |
| Reports/OwnerDashboard/OwnerPortfolio/CommandCenter | View-model shapes and approved aggregate definitions | IReadModelQueries using modern schema, resource/field entitlements | Preserve dashboard UI; row/field permissions verified independently |
| Automation engine/outbox/background workers | Templates, rule evaluation and conditional lease concepts | IOutboxRepository/EventStore scoped to property with durable operation IDs | Preserve delivery behavior, redesign partial-commit and replay semantics |
| DatabaseSchemaUpgrader / startup curated/demo data | Reference material only | New EF configurations/migrations and explicit provisioning process | **Do not reuse at runtime** for new database; separate bootstrap/demo tools |
| DatabaseHealthCheck | Health contract, sanitized results | Read-only modern connection/schema-version check | No PRAGMA on SQL Server or initialization as health verification |

### 7.1 Compatibility safeguards

- Integrate MVC dashboard and customer API adapters into one shared backend registration and database. Develop incomplete slices offline or in isolated test environments; do not split production frontend traffic between legacy and modern business databases. Do not let one booking span new inventory and old reservations/folios.
- Prefer compatibility facades returning existing ViewModels/DTOs, not fake legacy tables/views as a permanent new schema.
- Do not reuse legacy EF objects as public JSON contracts. Preserve existing serialized property names/date/null/money semantics with dedicated mapping.
- Legacy int identifiers may remain stable within the new database, but a new empty database will not contain old IDs. Never route old bookmarks/public tokens into unrelated new rows accidentally; validate resource-bound capabilities and use an approved legacy-reference mapping or explicit rejection. This does not justify separate production authorities for the two frontends.
- No automatic data import was requested. If historical data is needed, separate ETL approval, encrypted extract, validated reconciliation and old-to-new ID mapping are required. Password/hash migration, grants, QR/document keys and financial opening balances require independent decisions.
- There is no safe assumption that all existing controllers can be kept untouched: direct DbContext usage was found in many. Preserve the **UI/workflow contract**, not unsafe persistence implementation. Document any unavoidable dashboard workflow/contract changes and obtain approval before implementing them.

## 8. Environments, migrations, security and recovery

### 8.1 Consistent environment model

| Environment | Recommended database setup | Rules |
|---|---|---|
| Local Development | Dedicated modern SQL Server database, pinned engine/compatibility/collation; LocalDB only as a developer convenience | Separate old/new targets and external local secrets; no automatic schema updater/demo seeding; explicit scripts |
| Unit tests | Pure calculations/state rules with fakes | Do not claim SQL locking/FK/filter behavior |
| Integration tests | Isolated SQL Server database per test run/approved fixture, same engine settings as staging | Guard target allowlist; administrator provisions; restricted runtime executes workflows; no fallback connection |
| Staging | Separate production-like SQL Server instance/database, sandbox integrations and external key rings | Validate migrations, permissions, restore and multi-host concurrency |
| Production | Supported, patched licensed SQL Server deployment or approved managed SQL target, encrypted transport/storage | Runtime least privilege; separately authorized deployment/backup identities; capacity/availability monitoring |

Do not choose a SQL engine major/compatibility level solely from this laptop's historical LocalDB version. Confirm target hosting/licensing/support, then pin and test the same compatibility/collation in CI and staging. No local engine/version was queried during this assessment. LocalDB is intended for local development, not a shared production service; it also cannot prove remote TLS/failover behavior. [Microsoft LocalDB guidance](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/sqlclient-support-localdb).

Modern EF/runtime package versions must be selected and patched as a separate dependency baseline. Current legacy 8.0.8 references are source facts, not recommended new production pins. Do not combine package/target-framework upgrades silently with the schema rewrite.

### 8.2 Migrations and deployment

- New modern DbContext with per-entity configurations, independent migration assembly/history and committed model snapshot. Do not use the excluded legacy snapshot or replay legacy migrations as the modern baseline.
- Design-time factory must use explicit safe configuration, never invoke Program/startup seeding. Offline generation must not connect.
- Generate reviewed versioned/idempotent scripts or bundles, record checksums and expected schema manifest. Test clean creation and upgrades from each supported release.
- Apply through a **deployment identity**, explicitly naming server/database and stopping on targeting/schema-version mismatch. Runtime identity gets only required table/procedure DML, no CREATE/ALTER/DROP, migration-history writes or backup rights.
- Expand → compatible application deployment → explicit backfill/reconciliation → contract in a later release. Destructive changes require separate approval and recovery plan; Down() is not a substitute for restoring lost financial data.
- Runtime verifies schema compatibility and fails clearly; no Migrate/EnsureCreated/upgrader/seeding at startup. No parallel host instance migrates on demand.
- Changes to business rules and authorization are separately approved and covered by contract tests, not hidden inside migration SQL.

Microsoft recommends reviewing migration SQL and applying it to databases in the correct state; production runtime migrations have operational risks. [EF migration deployment guidance](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying).

### 8.3 Secrets, users and access

- External per-environment connection configuration; local User Secrets for developers, managed secret store/environment injection for deployments. Never store passwords, encryption keys or bearer tokens in schema scripts/source.
- Prefer approved Windows/service or managed identity where hosting supports it. SQL login credentials, if needed, are generated/provisioned separately and rotated securely.
- Use Encrypt with verified server certificate in staging/production; development certificate exceptions never become production defaults.
- Explicitly validate provider and database target; typo/SQL outage cannot select SQLite or demo storage.
- Keep cryptographic keys outside SQL: persistent shared DataProtection/QR/MFA keys with backup/rotation and access controls. Database backup alone may not restore encrypted secrets or old document/guest capability usability.
- Least privilege is defense in depth, not tenant isolation: most runtime queries share an identity. Composite FKs + authorization + scoped repositories are still necessary. Optional SQL row-level security needs separate multi-host/background-job analysis, not an automatic promise.
- Audit role/financial/configuration changes in the business transaction; redact secrets/PII. Query logs must not emit full connection strings.

### 8.4 Backup/recovery proposal

Approve recovery point/time objectives, retention, legal holds and data residency first; no arbitrary schedule is imposed. For point-in-time recovery on self-managed SQL Server, choose FULL recovery with full and transaction-log backups (optional differential backups), encrypted off-host copies, monitored failures and retention. FULL recovery requires log backups; SIMPLE cannot provide equivalent point-in-time recovery. [Microsoft recovery model guidance](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/recovery-models-sql-server).

Restore into a new isolated approved target; verify schema history, constraints, ledger totals, customer/staff access, documents/keys and provider reconciliation before any traffic switch. Rehearse regularly and record achieved RPO/RTO. Back up object/file storage, configuration/key rings and integration checkpoints consistently. No backup/restore was attempted here.

## 9. Risk register and decisions required

| Priority | Risk / unresolved decision | Required decision or evidence |
|---|---|---|
| Blocker | New database pointed at legacy host runs old DDL/bootstrap | Separate modern composition root; startup write-free acceptance test |
| Blocker | RBAC/ownership defects survive a new schema | Fail-closed scope and scoped role/delegation design; audit remediation approval |
| Blocker | Inventory/capacity split across databases/providers | Full aggregate cutover and one lock protocol |
| High | SQL retry configuration incompatible with explicit transactions | Operation-aware execution strategy and ambiguous-commit tests |
| High | Wrong/nullable/default ownership, independent FKs | Required scope and composite constraints; source mapping review |
| High | Process-only spa scheduling and uncoordinated capacity writers | Two-host SQL concurrency tests; deterministic lock ordering |
| High | Duplicate financial authorities/partial commits | One ledger, verified captures, allocations, durable audit and idempotency |
| High | Settlement tolerance differs between documentation and source | Owner/accounting approval of zero vs 0.01 behavior |
| High | Tax demo/hardcoded/default values and fractional precision | Accountant-approved versioned configuration/rounding; no invented rates |
| High | Invoice sequence/legal retention/credit note rules undefined | Jurisdiction/accounting sign-off; no fabricated GST/SAC/legal details |
| High | Customer provider, global identity uniqueness and CRM linking | Explicit identity/ownership decision; no phone-only merges |
| High | Data/security continuity on empty database | Fresh-start vs separate import; staff credentials/grants and historical access plan |
| Medium | Rate plans/nightly inventory/custom prices not established | Defer generic rule engines; approve any new missing-day/configured-capacity semantics |
| Medium | Maintenance end/release and group blocks | Confirm interval semantics and eliminate global room-type matching |
| Medium | Existing int IDs/URLs/document tokens collide in new host | Explicit host/routing/legacy-reference policy |
| Medium | Report/notification/customer audiences | Approve role/field/recipient matrix |
| Medium | Optional commercial modules lost in phased cutover | Enumerate enabled modules per property; keep complete legacy workflow until modern equivalent accepted |

No table definition here authorizes a change in cancellation, taxes, hotel prices, refunds, payment method eligibility, account roles or dashboard behavior.

## 10. Phased implementation and acceptance plan

1. **Approve decisions and inventory enabled features.** Freeze current dashboard/API contract examples and business invariants. Resolve settlement/tax/maintenance/identity/role questions; choose target SQL support matrix. No database writes during design.
2. **Build modern persistence foundation offline.** New DbContext/configurations, design-time factory, target validation, scoped transaction coordinator, error mapping. Model tests for every key/FK/index/precision/delete rule; independently reviewed baseline/snapshot/script later under approval.
3. **Organization, property and staff security vertical slice.** Scoped memberships/permissions, explicit provisioning and write-free startup. Preserve admin pages through facades; fix fail-open/privileged-target paths with authorization acceptance.
4. **Property/room catalogue and configuration.** Settings/profile/media/amenities/policies plus current room/category fields; preserve image fallbacks and view shapes.
5. **Unified inventory/reservation/stay slice.** Quotes, holds, booking snapshots/history, room assignments, maintenance and check-in/out under one protocol. Keep whole slice on one database; no cross-provider capacity writes.
6. **Finance/payment slice.** Folios/receipts/invoices/capture/refund/inbox/outbox/reconciliation; retain authoritative provider verification and current UI; approve all accounting discrepancies before enabling.
7. **Guest service slices.** Dining, QR, laundry, spa/housekeeping and assistance integrate with the same stay/folio/inventory boundaries. Enable optional breakfast/minibar/transport/valet/others only with complete end-to-end parity.
8. **Commercial/reporting/automation slices.** Event/group blocks and corporate/night audit must share capacity/financial protocols. Adapt reports/documents/notification recipients; no separate authority.
9. **Isolated SQL acceptance and operational readiness.** Separate approved disposable targets; real two-host tests, least privilege, migration rehearsal, restore verification, key management and provider sandbox results.
10. **Controlled unified cutover.** Approved fresh-start/data-import decision, read-only comparison where authorized and a controlled maintenance window; deploy the shared backend with the preserved dashboard and customer APIs against the same migrated target. Validate section 1.2, then route both frontends to that authority. Do not partition production bookings/payments by frontend or dual-write independent operational databases. Any import is a separately approved transition, not a permanent synchronization mechanism.
11. **Stabilize then retire old paths.** Monitor conflicts, queue/reconciliation lag and balances. Archive old database read-only under retention policy. Do not drop/rewrite it automatically.

Rollback must account for post-cutover writes: connection rollback alone can lose new bookings/payments. Freeze/reconcile and use an approved recovery/forward-fix plan. Do not import or restore over an existing legacy database as an improvised fallback.

## 11. Essential verification plan (not executed)

**Offline**
- Mapping snapshot/constraints and no unexpected entities/cascades.
- DTO/ViewModel contract fixtures, selected dashboard data projections, guest capability validation.
- Pure pricing/rounding/state-machine characterization and documented discrepancies.
- Provider selection rejects unknown values; new startup contains no DDL/seeder paths.
- Error sanitization; required SQL failures never return demo data.

**SQL integration under separate approval**
- Execute all seven cross-frontend acceptance cases in section 1.2 against the same isolated SQL target, followed by approved UI verification. All enabled guest-service, finance and document workflows must use the same common services and records.
- Clean schema migration and fresh-context/restart round trips for each enabled module.
- All parent/child cross-organization/property attempts rejected by authorization **and** FK constraints.
- Last room, multi-night partial failure, concurrent holds/bookings, hold replacement/expiry/capture/cancel and event blocks.
- Room maintenance/deactivation/assignment/upgrade races, same-day/subday intervals, double counting of checked-in reservations.
- Concurrent scheduler/recovery-code/session controls where adopted; membership demotion/transfer and live role revocation.
- Duplicate capture/webhook/refund/posting; over-refund/over-allocation denied; exactly one invoice number/checkout result.
- Audit insertion failure rolls back required business state; outbox delivery failures retry without duplicate effects.
- Unknown commit then receipt verification; lock timeout/deadlock/cancellation; database interruption across two hosts.
- Runtime permissions positive/negative, SQL filtered indexes/session settings, constraints trusted/enabled.
- Backup/restore plus external keys/files and provider reconciliation.

Existing tests inspected include InventoryHoldTests, CategoryAvailabilityNightTests, BookingPaymentModeTests, FinanceArchitectureTests and RBAC/tenant tests identified in the prior source audit. They commonly use SQLite in-memory fixtures; they do **not** prove SQL Server locking, filtered-index or multi-instance behavior. No new passing result is claimed.

## 12. Assessment completion and change boundary

This assessment inspected tracked configuration/provider selection, project dependencies, complete ApplicationDbContext declarations/mapping expressions, every DbSet's defining model source, active/archived migration file inventories, startup schema/seeder flow, raw SQL locations, transaction/concurrency references, direct context dependencies, representative major service/controller paths and architecture/test source.

Current engine/schema/records, installed stored procedures, effective production secrets, real transaction guarantees and backup/restore remain **unverified** because no database or application was accessed. Complete physical FK/index counts require later approved model generation and live SQL schema inspection.

**Only NEW_DATABASE_ARCHITECTURE_ASSESSMENT.md was created and subsequently updated to record the owner's mandatory shared-backend/shared-database synchronization requirement. No source/configuration files, databases, application data or Git state were changed. No migrations/seeders/app/test/build/Git operations were run.**

## Appendix A — Complete legacy application entity catalogue

Expected table names below follow DbSet conventions; no live table existence asserted. Reference columns are **logical scalar candidates, not a claim that each has a database FK**. A field named TaxId/EntityId/provider ID may be a business identifier, not a relational reference. Navigations/explicit mapping in Appendix B determine actual modeled relationships.

| DbSet / expected table | Entity and purpose | Apparent primary key | Other ID/reference candidates | Source evidence |
|---|---|---|---|---|
| `Room` | Room; Physical room, occupancy, legacy tariff, media and activation | `int ID` | `int PropertyId`, `int? RoomCategoryId` | `Models/Room/Room.cs:9`; DbContext:18 |
| `CompanyProfiles` | CompanyProfile; Property invoice/contact/branding profile | `int Id` | `int PropertyId` | `Models/CompanyProfile.cs:5`; DbContext:19 |
| `CheckIns` | CheckIn; Resident stay and copied guest/billing fields | `int Id` | `int PropertyId`, `int RoomId` | `Models/CheckIn.cs:7`; DbContext:20 |
| `Purchases` | Purchase; Supplier purchase header and totals | `int Id` | `int PropertyId` | `Models/Purchase.cs:5`; DbContext:21 |
| `PurchaseItems` | PurchaseItem; Purchase line | `int Id` | `int PurchaseId` | `Models/Purchase.cs:42`; DbContext:22 |
| `GuestBookings` | GuestBooking; Reservation, guest snapshot, assignment and guarantee/payment state | `int Id` | `int? RoomId`, `int? AssignedRoomId`, `int? GuestProfileId`, `int PropertyId`, `int? RoomCategoryId` | `Models/GuestPortal.cs:8`; DbContext:23 |
| `InventoryHolds` | InventoryHold; Temporary category reservation plus quote JSON | `string Id` | `int PropertyId`, `int RoomCategoryId`, `int? GuestBookingId` | `Domain/Reservations/InventoryHold.cs:3`; DbContext:24 |
| `ReservationPaymentIntents` | ReservationPaymentIntent; Cashfree reservation order/checkout state | `string Id` | `string InventoryHoldId`, `int PropertyId`, `string ProviderOrderId`, `string ProviderAccountId`, `string PaymentSessionId`, `int? GuestBookingId` | `Domain/Reservations/ReservationPaymentIntent.cs:3`; DbContext:25 |
| `ReservationPaymentCaptures` | ReservationPaymentCapture; Verified/needs-review capture record | `int Id` | `string PaymentIntentId`, `string ProviderPaymentId`, `int? GuestBookingId` | `Domain/Reservations/ReservationPaymentIntent.cs:24`; DbContext:26 |
| `ReservationRefunds` | ReservationRefund; Provider reservation refund request/result | `string Id` | `int CaptureId`, `int PropertyId`, `string ProviderOrderId`, `string ProviderRefundId` | `Domain/Reservations/ReservationRefund.cs:3`; DbContext:27 |
| `ReservationAmendmentRequests` | ReservationAmendmentRequest; Controlled reservation amendment and refund coordination | `string Id` | `int PropertyId`, `int BookingId`, `int CaptureId` | `Domain/Reservations/ReservationAmendmentRequest.cs:3`; DbContext:28 |
| `PaymentWebhookInbox` | PaymentWebhookInbox; Provider event ingestion/processing evidence | `string Id` | `string OrderId` | `Domain/Finance/PaymentWebhookInbox.cs:3`; DbContext:29 |
| `FoodItems` | FoodItem; Menu item and current price | `int Id` | `int? VenueId`, `int? MenuId`, `int? CategoryId` | `Models/GuestPortal.cs:108`; DbContext:30 |
| `FoodOrders` | FoodOrder; Restaurant/room-service order, totals and payment presentation | `int Id` | `int PropertyId`, `int? VenueId`, `int? DiningTableId`, `int? RoomId`, `string CashfreeOrderId`, `string CashfreePaymentSessionId` | `Models/GuestPortal.cs:167`; DbContext:31 |
| `FoodOrderItems` | FoodOrderItem; Ordered item price/quantity and kitchen state | `int Id` | `int FoodOrderId`, `int FoodItemId` | `Models/GuestPortal.cs:210`; DbContext:32 |
| `DiningVenues` | DiningVenue; Property restaurant/venue configuration | `int Id` | `int PropertyId` | `Domain/Dining/DiningModels.cs:110`; DbContext:33 |
| `DiningTables` | DiningTable; Venue table | `int Id` | `int PropertyId`, `int DiningVenueId` | `Domain/Dining/DiningModels.cs:155`; DbContext:34 |
| `VenueOperatingSchedules` | VenueOperatingSchedule; Venue opening schedule | `int Id` | `int VenueId` | `Domain/Dining/DiningModels.cs:177`; DbContext:35 |
| `DiningMenus` | DiningMenu; Venue menu | `int Id` | `int VenueId` | `Domain/Dining/DiningModels.cs:198`; DbContext:36 |
| `MenuCategories` | MenuCategory; Menu grouping | `int Id` | `int MenuId` | `Domain/Dining/DiningModels.cs:221`; DbContext:37 |
| `MenuItemModifierGroups` | MenuItemModifierGroup; Item option grouping | `int Id` | `int FoodItemId` | `Domain/Dining/DiningModels.cs:243`; DbContext:38 |
| `MenuItemModifierOptions` | MenuItemModifierOption; Option price adjustment | `int Id` | `int GroupId` | `Domain/Dining/DiningModels.cs:264`; DbContext:39 |
| `RoomOperations` | RoomOperation; One current cleaning/operations row per room | `int RoomId` | See model/parent scope | `Domain/Operations/RoomOperation.cs:5`; DbContext:40 |
| `StayPayments` | StayPayment; Stay/folio receipt, refund/void state and idempotency | `int Id` | `int CheckInId`, `int? FolioId` | `Domain/Operations/RoomOperation.cs:15`; DbContext:41 |
| `StayDepartures` | StayDeparture; Departure marker per CheckIn | `int CheckInId` | See model/parent scope | `Domain/Operations/RoomOperation.cs:31`; DbContext:42 |
| `Folios` | Folio; Stay ledger header and computed financial rollups | `int Id` | `int CheckInId`, `int? BookingId` | `Domain/Finance/Folio.cs:10`; DbContext:43 |
| `FolioItems` | FolioItem; Charge/tax/discount/adjustment with auditable void metadata | `int Id` | `int FolioId`, `string SourceId` | `Domain/Finance/FolioItem.cs:10`; DbContext:44 |
| `Invoices` | Invoice; Issued invoice financial/guest snapshot | `int Id` | `int FolioId`, `int CheckInId`, `string GuestTaxId` | `Domain/Finance/Invoice.cs:9`; DbContext:45 |
| `InvoiceItems` | InvoiceItem; Invoice line snapshot | `int Id` | `int InvoiceId` | `Domain/Finance/Invoice.cs:65`; DbContext:46 |
| `HousekeepingTasks` | HousekeepingTask; Room work/maintenance workflow | `int Id` | `int RoomId` | `Domain/Operations/HousekeepingTask.cs:9`; DbContext:47 |
| `MaintenanceRoomBlocks` | MaintenanceRoomBlock; Approved/released room unavailability linked to task | `int Id` | `int HousekeepingTaskId`, `int PropertyId`, `int RoomId` | `Domain/Operations/MaintenanceRoomBlock.cs:5`; DbContext:48 |
| `HotelAuditLogs` | HotelAuditLog; Application audit record | `long Id` | `string EntityId` | `Domain/Operations/HotelAuditLog.cs:8`; DbContext:49 |
| `PropertyFeatureSettings` | PropertyFeatureSettings; Property module flags | `int Id` | `int PropertyId` | `Domain/Configuration/PropertyFeatureSettings.cs:8`; DbContext:50 |
| `PropertyServiceCatalogItems` | PropertyServiceCatalogItem; Property service definitions/prices | `int Id` | `int PropertyId` | `Domain/Configuration/PropertyServiceCatalogItem.cs:12`; DbContext:51 |
| `PropertyBookingEnhancements` | PropertyBookingEnhancement; Selectable booking add-on configuration | `int Id` | `int TenantId`, `int PropertyId` | `Domain/Configuration/PropertyBookingEnhancement.cs:11`; DbContext:52 |
| `PropertyLaundryItems` | PropertyLaundryItem; Laundry service price catalog | `int Id` | `int PropertyId` | `Domain/Configuration/PropertyLaundryItem.cs:9`; DbContext:53 |
| `BookingEnhancementSnapshots` | BookingEnhancementSnapshot; Agreed booking enhancement and handoff evidence | `int Id` | `int GuestBookingId`, `int? PropertyBookingEnhancementId`, `string? HandoffEntityId` | `Domain/Operations/BookingEnhancementSnapshot.cs:12`; DbContext:54 |
| `GuestProfiles` | GuestProfile; Tenant CRM identity/preferences, not authenticated customer | `int Id` | `int TenantId` | `Domain/Crm/GuestProfile.cs:9`; DbContext:55 |
| `GuestServiceRequests` | GuestServiceRequest; Guest assistance request and polymorphic linked service | `int Id` | `int? RoomId`, `int? CheckInId`, `int? GuestProfileId`, `int? LinkedEntityId` | `Domain/Operations/GuestServiceRequest.cs:10`; DbContext:56 |
| `ConciergeRequests` | ConciergeRequest; Typed concierge workflow | `int Id` | `int? GuestServiceRequestId`, `int? StayId`, `int? RoomId` | `Domain/Operations/ConciergeRequest.cs:8`; DbContext:57 |
| `LuggageRecords` | LuggageRecord; Guest luggage handling | `int Id` | `int? GuestServiceRequestId`, `int? CheckInId`, `int? RoomId` | `Domain/Operations/LuggageRecord.cs:9`; DbContext:58 |
| `LaundryOrders` | LaundryOrder; Resident laundry workflow and charge snapshot | `int Id` | `int? CheckInId`, `int? RoomId`, `int? FolioItemId` | `Domain/Operations/LaundryOrder.cs:8`; DbContext:59 |
| `MinibarConsumptions` | MinibarConsumption; Stay minibar charge/posting | `int Id` | `int CheckInId`, `int RoomId`, `int? FolioItemId` | `Domain/Operations/MinibarConsumption.cs:8`; DbContext:60 |
| `TransportBookings` | TransportBooking; Transfer/chauffeur request, schedule and charge | `int Id` | `int? PropertyId`, `int? GuestServiceRequestId`, `int? CheckInId`, `int? RoomId` | `Domain/Operations/TransportBooking.cs:8`; DbContext:61 |
| `WakeUpCalls` | WakeUpCall; Wake-up schedule | `int Id` | `int? CheckInId`, `int? RoomId` | `Domain/Operations/WakeUpCall.cs:8`; DbContext:62 |
| `WakeUpCallAttempts` | WakeUpCallAttempt; Wake-up execution attempt | `int Id` | `int WakeUpCallId` | `Domain/Operations/WakeUpCall.cs:41`; DbContext:63 |
| `LostAndFoundItems` | LostAndFoundItem; Custody/claim workflow | `int Id` | `int? RoomId`, `int? PossibleStayId` | `Domain/Operations/LostAndFoundItem.cs:8`; DbContext:64 |
| `SpecialOccasions` | SpecialOccasion; Guest occasion handling | `int Id` | `int? PropertyId`, `int? CheckInId`, `int? RoomId` | `Domain/Operations/SpecialOccasion.cs:10`; DbContext:65 |
| `GuestComplaints` | GuestComplaint; Complaint/recovery and possible compensation | `int Id` | `int? CheckInId`, `int? RoomId`, `int? CompensationFolioItemId` | `Domain/Operations/GuestComplaint.cs:8`; DbContext:66 |
| `SpaTreatmentRooms` | SpaTreatmentRoom; Spa resource | `int Id` | `int PropertyId` | `Domain/Wellness/SpaModels.cs:5`; DbContext:69 |
| `SpaTherapists` | SpaTherapist; Spa scheduling resource | `int Id` | `int PropertyId` | `Domain/Wellness/SpaModels.cs:14`; DbContext:70 |
| `SpaServiceItems` | SpaServiceItem; Treatment catalog | `int Id` | `int PropertyId` | `Domain/Wellness/SpaModels.cs:23`; DbContext:71 |
| `SpaBookings` | SpaBooking; Appointment, resource assignment, agreed charge and posting | `int Id` | `int PropertyId`, `int? CheckInId`, `int? RoomId`, `int ServiceItemId`, `int? TherapistId`, `int? TreatmentRoomId`, `int? FolioItemId` | `Domain/Wellness/SpaModels.cs:36`; DbContext:72 |
| `SalonServiceItems` | SalonServiceItem; Salon catalog | `int Id` | `int PropertyId` | `Domain/Wellness/SpaModels.cs:78`; DbContext:73 |
| `SalonBookings` | SalonBooking; Salon appointment/charge | `int Id` | `int PropertyId`, `int? CheckInId`, `int? RoomId`, `int ServiceItemId`, `int? FolioItemId` | `Domain/Wellness/SpaModels.cs:90`; DbContext:74 |
| `ValetParkingRecords` | ValetParkingRecord; Vehicle custody/service charge | `int Id` | `int? GuestServiceRequestId`, `int? CheckInId`, `int? RoomId`, `int? FolioItemId` | `Domain/Operations/ValetParkingRecord.cs:8`; DbContext:76 |
| `RecreationFacilities` | RecreationFacility; Recreation facility catalog | `int Id` | See model/parent scope | `Domain/Operations/RecreationModels.cs:5`; DbContext:77 |
| `PoolPasses` | PoolPass; Pool use/charge | `int Id` | `int? CheckInId`, `int? FolioItemId` | `Domain/Operations/RecreationModels.cs:17`; DbContext:78 |
| `BusinessCenterBookings` | BusinessCenterBooking; Business-center use/charge | `int Id` | `int? CheckInId`, `int? FolioItemId` | `Domain/Operations/RecreationModels.cs:33`; DbContext:79 |
| `LoungeAccessRecords` | LoungeAccessRecord; Lounge entitlement/use/charge | `int Id` | `int? CheckInId`, `int? RoomId`, `int? FolioItemId` | `Domain/Operations/ExecutiveLoungeModels.cs:5`; DbContext:80 |
| `EventSpaces` | EventSpace; Meeting/event venue | `int Id` | `int PropertyId` | `Domain/Events/MiceModels.cs:5`; DbContext:82 |
| `MeetingBookings` | MeetingBooking; MICE reservation | `int Id` | `int PropertyId`, `int EventSpaceId` | `Domain/Events/MiceModels.cs:34`; DbContext:83 |
| `MeetingPackages` | MeetingPackage; Commercial meeting package | `int Id` | See model/parent scope | `Domain/Events/MiceModels.cs:69`; DbContext:84 |
| `MeetingAvRequirements` | MeetingAvRequirement; Meeting equipment requirement | `int Id` | `int MeetingBookingId` | `Domain/Events/MiceModels.cs:80`; DbContext:85 |
| `BanquetEventOrders` | BanquetEventOrder; Banquet plan/work order | `int Id` | `int PropertyId`, `int VenueSpaceId` | `Domain/Events/BanquetModels.cs:5`; DbContext:86 |
| `BanquetDepartmentTasks` | BanquetDepartmentTask; Banquet department execution | `int Id` | `int BeoId` | `Domain/Events/BanquetModels.cs:42`; DbContext:87 |
| `WeddingPlans` | WeddingPlan; Wedding master plan | `int Id` | `int PropertyId` | `Domain/Events/BanquetModels.cs:60`; DbContext:88 |
| `WeddingEventSegments` | WeddingEventSegment; Wedding itinerary segment | `int Id` | `int WeddingPlanId` | `Domain/Events/BanquetModels.cs:79`; DbContext:89 |
| `EventRoomBlocks` | EventRoomBlock; Group/event capacity block | `int Id` | `int? PropertyId`, `int? RoomCategoryId`, `int? EventMasterAccountId`, `int? WeddingPlanId` | `Domain/Events/BanquetModels.cs:93`; DbContext:90 |
| `EventMasterAccounts` | EventMasterAccount; Event billing account | `int Id` | `int PropertyId` | `Domain/Events/EventFolioModels.cs:5`; DbContext:92 |
| `EventFolios` | EventFolio; Event charge ledger header | `int Id` | `int EventMasterAccountId` | `Domain/Events/EventFolioModels.cs:17`; DbContext:93 |
| `EventFolioItems` | EventFolioItem; Event charge entry | `int Id` | `int EventFolioId` | `Domain/Events/EventFolioModels.cs:39`; DbContext:94 |
| `EventDeposits` | EventDeposit; Event deposit/payment record | `int Id` | `int EventMasterAccountId`, `int? EventFolioId` | `Domain/Events/EventFolioModels.cs:64`; DbContext:95 |
| `CorporateAccounts` | CorporateAccount; Company credit/account | `int Id` | `int PropertyId`, `string RegistrationOrTaxId` | `Domain/Corporate/CorporateModels.cs:5`; DbContext:97 |
| `CorporateContacts` | CorporateContact; Company contact | `int Id` | `int PropertyId`, `int CorporateAccountId` | `Domain/Corporate/CorporateModels.cs:28`; DbContext:98 |
| `CorporateContractedRates` | CorporateContractedRate; Contractual rate | `int Id` | `int PropertyId`, `int CorporateAccountId` | `Domain/Corporate/CorporateModels.cs:40`; DbContext:99 |
| `CityLedgerTransferRecords` | CityLedgerTransferRecord; Stay receivable transfer/reversal evidence | `int Id` | `int PropertyId`, `int SourceFolioId`, `int StayId`, `int CorporateAccountId` | `Domain/Corporate/CorporateModels.cs:58`; DbContext:100 |
| `CityLedgerInvoices` | CityLedgerInvoice; Corporate receivable invoice | `int Id` | `int PropertyId`, `int CorporateAccountId`, `int? SourceFolioId`, `int? SourceTransferRecordId` | `Domain/Corporate/CorporateModels.cs:89`; DbContext:101 |
| `HotelBusinessDates` | HotelBusinessDate; Property accounting/business date | `int Id` | `int PropertyId` | `Domain/Audit/NightAuditModels.cs:5`; DbContext:103 |
| `BusinessDateCloseSnapshots` | BusinessDateCloseSnapshot; Night-audit close snapshot | `int Id` | `int PropertyId` | `Domain/Audit/NightAuditModels.cs:35`; DbContext:104 |
| `RoomCategories` | RoomCategory; Sellable category, capacity, base price and media defaults | `int Id` | `int PropertyId` | `Models/Room/RoomCategory.cs:5`; DbContext:107 |
| `PropertyBreakfastSettings` | PropertyBreakfastSettings; Breakfast entitlements/extra rates | `int Id` | `int PropertyId`, `int? DefaultBreakfastVenueId` | `Domain/Operations/BreakfastModels.cs:10`; DbContext:108 |
| `DailyBreakfastLogs` | DailyBreakfastLog; Daily cover usage, charges and idempotency | `int Id` | `int PropertyId`, `int CheckInId`, `int RoomId`, `int? BreakfastVenueId`, `int? FolioItemId` | `Domain/Operations/BreakfastModels.cs:39`; DbContext:109 |
| `RoomUpgradeRecords` | RoomUpgradeRecord; Room/category movement and rate-difference history | `int Id` | `int PropertyId`, `int CheckInId`, `int PreviousRoomId`, `int NewRoomId`, `int? FolioItemId` | `Domain/Operations/RoomUpgradeRecord.cs:10`; DbContext:110 |
| `OperationalAttentionItems` | OperationalAttentionItem; Operational queue/action item | `int Id` | `int PropertyId`, `string EntityId` | `Domain/Operations/OperationalAttentionItem.cs:5`; DbContext:111 |
| `AutomationEvents` | AutomationEvent; Automation event | `int Id` | `int PropertyId`, `string EntityId`, `string CorrelationId` | `Domain/Automation/AutomationModels.cs:90`; DbContext:114 |
| `AutomationRules` | AutomationRule; Trigger/communication configuration | `int Id` | `int PropertyId` | `Domain/Automation/AutomationModels.cs:124`; DbContext:115 |
| `AutomationExecutions` | AutomationExecution; Rule execution | `int Id` | `int PropertyId`, `int EventId`, `int RuleId` | `Domain/Automation/AutomationModels.cs:158`; DbContext:116 |
| `CommunicationMessages` | CommunicationMessage; Queued outbound communication with claim/retry state | `int Id` | `int? ExecutionId`, `int PropertyId`, `string? ProviderMessageId`, `int? DocumentArtifactId` | `Domain/Automation/AutomationModels.cs:186`; DbContext:117 |
| `DocumentArtifacts` | DocumentArtifact; Generated document and public access token | `int Id` | `int PropertyId`, `string EntityId`, `int? CheckInId` | `Domain/Automation/AutomationModels.cs:236`; DbContext:118 |
| `DeliveryAttempts` | DeliveryAttempt; Outbound delivery attempt | `int Id` | `int CommunicationMessageId` | `Domain/Automation/AutomationModels.cs:288`; DbContext:119 |
| `Tenants` | Tenant; Tenant business organization | `int Id` | See model/parent scope | `Domain/Tenancy/TenancyModels.cs:21`; DbContext:120 |
| `HotelProperties` | HotelProperty; Hotel property owned by tenant | `int Id` | `int TenantId` | `Domain/Tenancy/TenancyModels.cs:43`; DbContext:121 |
| `UserPropertyAccesses` | UserPropertyAccess; Staff property membership/access label | `int Id` | `string UserId`, `int TenantId`, `int PropertyId` | `Domain/Tenancy/TenancyModels.cs:65`; DbContext:122 |
| `StaffNotifications` | StaffNotification; Property/department notification | `int Id` | `int TenantId`, `int PropertyId`, `string EventId`, `string EntityId` | `Domain/Realtime/StaffNotification.cs:6`; DbContext:123 |
| `StaffNotificationReceipts` | StaffNotificationReceipt; Per-user read receipt | `int Id` | `int NotificationId`, `string UserId` | `Domain/Realtime/StaffNotification.cs:54`; DbContext:124 |

### Inherited Identity families

IdentityDbContext adds conventionally mapped `AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`, `AspNetUserClaims`, `AspNetRoleClaims`, `AspNetUserLogins`, `AspNetUserTokens`. User/Role keys are string; join/login/token keys follow supported Identity conventions. ApplicationUsers adds status/name/TenantId/LastSelectedPropertyId/LastOtp fields. No separate customer-authentication table is declared. Actual generated provider DDL was not constructed in this read-only task.

### Declared entity navigation references

These supplement the scalar catalogue; collection/navigation presence still needs provider model validation. The source scan can include aliases such as Room.Category marked NotMapped: those are NOT additional mapped relationships. Computed/NotMapped properties are not tables.

- `Room` (`Models/Room/Room.cs:9`): `RoomCategory? RoomCategory`, `RoomCategory? Category`.
- `Purchase` (`Models/Purchase.cs:5`): `List<PurchaseItem> Items`.
- `PurchaseItem` (`Models/Purchase.cs:42`): `Purchase? Purchase`.
- `GuestBooking` (`Models/GuestPortal.cs:8`): `ICollection<Dotnetdashboard.Domain.Operations.BookingEnhancementSnapshot> EnhancementSnapshots`.
- `FoodItem` (`Models/GuestPortal.cs:108`): `DiningVenue? Venue`, `DiningMenu? Menu`, `MenuCategory? MenuCategory`, `List<MenuItemModifierGroup> ModifierGroups`.
- `FoodOrder` (`Models/GuestPortal.cs:167`): `List<FoodOrderItem> Items`.
- `FoodOrderItem` (`Models/GuestPortal.cs:210`): `FoodOrder? FoodOrder`.
- `DiningVenue` (`Domain/Dining/DiningModels.cs:110`): `List<VenueOperatingSchedule> Schedules`, `List<DiningMenu> Menus`.
- `DiningTable` (`Domain/Dining/DiningModels.cs:155`): `DiningVenue? DiningVenue`.
- `VenueOperatingSchedule` (`Domain/Dining/DiningModels.cs:177`): `DiningVenue? Venue`.
- `DiningMenu` (`Domain/Dining/DiningModels.cs:198`): `DiningVenue? Venue`, `List<MenuCategory> Categories`.
- `MenuCategory` (`Domain/Dining/DiningModels.cs:221`): `DiningMenu? Menu`, `List<FoodItem> Items`.
- `MenuItemModifierGroup` (`Domain/Dining/DiningModels.cs:243`): `FoodItem? FoodItem`, `List<MenuItemModifierOption> Options`.
- `MenuItemModifierOption` (`Domain/Dining/DiningModels.cs:264`): `MenuItemModifierGroup? Group`.
- `Folio` (`Domain/Finance/Folio.cs:10`): `List<FolioItem> Items`, `List<StayPayment> Payments`.
- `FolioItem` (`Domain/Finance/FolioItem.cs:10`): `Folio? Folio`.
- `Invoice` (`Domain/Finance/Invoice.cs:9`): `Folio? Folio`, `List<InvoiceItem> Items`.
- `InvoiceItem` (`Domain/Finance/Invoice.cs:65`): `Invoice? Invoice`.
- `HousekeepingTask` (`Domain/Operations/HousekeepingTask.cs:9`): `Room? Room`.
- `BookingEnhancementSnapshot` (`Domain/Operations/BookingEnhancementSnapshot.cs:12`): `GuestBooking? GuestBooking`.
- `EventFolio` (`Domain/Events/EventFolioModels.cs:17`): `List<EventFolioItem> Items`, `List<EventDeposit> Deposits`.
- `RoomCategory` (`Models/Room/RoomCategory.cs:5`): `ICollection<Room> Rooms`.
- `AutomationExecution` (`Domain/Automation/AutomationModels.cs:158`): `AutomationEvent? Event`, `AutomationRule? Rule`, `ICollection<CommunicationMessage> Messages`.
- `CommunicationMessage` (`Domain/Automation/AutomationModels.cs:186`): `DocumentArtifact? DocumentArtifact`, `AutomationExecution? Execution`, `ICollection<DeliveryAttempt> Attempts`.
- `DeliveryAttempt` (`Domain/Automation/AutomationModels.cs:288`): `CommunicationMessage? CommunicationMessage`.
- `HotelProperty` (`Domain/Tenancy/TenancyModels.cs:43`): `Tenant? Tenant`.
- `UserPropertyAccess` (`Domain/Tenancy/TenancyModels.cs:65`): `Tenant? Tenant`, `HotelProperty? Property`.
- `StaffNotification` (`Domain/Realtime/StaffNotification.cs:6`): `ICollection<StaffNotificationReceipt> Receipts`.
- `StaffNotificationReceipt` (`Domain/Realtime/StaffNotification.cs:54`): `StaffNotification? Notification`.

## Appendix B — Explicit legacy relational configuration inventory

The following is extracted from current source, with line references. Continuation lines (IsUnique/HasFilter/OnDelete) belong to the preceding expression. Identity conventions, model data annotations and convention-generated FK indexes are additional; this is not a database catalog dump.

- **EventRoomBlock**: `Data/ApplicationDbContext.cs:133` entity.HasIndex(block => new { block.PropertyId, block.RoomCategoryId, block.IsReleased, block.StartDate, block.EndDate });
- **InventoryHold**: `Data/ApplicationDbContext.cs:138` entity.HasKey(hold => hold.Id); `Data/ApplicationDbContext.cs:142` entity.HasIndex(hold => new { hold.PropertyId, hold.RoomCategoryId, hold.Status, hold.ExpiresAtUtc }); `Data/ApplicationDbContext.cs:143` entity.HasIndex(hold => hold.GuestBookingId);
- **ReservationPaymentIntent**: `Data/ApplicationDbContext.cs:148` entity.HasKey(intent => intent.Id); `Data/ApplicationDbContext.cs:151` entity.HasIndex(intent => intent.InventoryHoldId).IsUnique(); `Data/ApplicationDbContext.cs:152` entity.HasIndex(intent => intent.ProviderOrderId).IsUnique();
- **ReservationPaymentCapture**: `Data/ApplicationDbContext.cs:158` entity.HasIndex(capture => capture.ProviderPaymentId).IsUnique(); `Data/ApplicationDbContext.cs:159` entity.HasIndex(capture => capture.PaymentIntentId); `Data/ApplicationDbContext.cs:160` entity.HasIndex(capture => capture.GuestBookingId);
- **ReservationRefund**: `Data/ApplicationDbContext.cs:164` entity.HasKey(refund => refund.Id); `Data/ApplicationDbContext.cs:166` entity.HasIndex(refund => refund.ProviderRefundId).IsUnique(); `Data/ApplicationDbContext.cs:167` entity.HasIndex(refund => new { refund.CaptureId, refund.Status }); `Data/ApplicationDbContext.cs:168` entity.HasIndex(refund => new { refund.PropertyId, refund.CompletedAtUtc });
- **ReservationAmendmentRequest**: `Data/ApplicationDbContext.cs:172` entity.HasKey(request => request.Id); `Data/ApplicationDbContext.cs:176` entity.HasIndex(request => new { request.PropertyId, request.Status, request.RequestedAtUtc }); `Data/ApplicationDbContext.cs:177` entity.HasIndex(request => new { request.BookingId, request.Status });
- **PaymentWebhookInbox**: `Data/ApplicationDbContext.cs:182` entity.HasKey(webhook => webhook.Id); `Data/ApplicationDbContext.cs:186` entity.HasIndex(webhook => new { webhook.Provider, webhook.OrderId, webhook.ReceivedAtUtc }); `Data/ApplicationDbContext.cs:187` entity.HasIndex(webhook => new { webhook.ProcessingStatus, webhook.ReceivedAtUtc });
- **ApplicationUsers**: `Data/ApplicationDbContext.cs:192` entity.HasIndex(e => e.TenantId); `Data/ApplicationDbContext.cs:193` entity.HasIndex(e => e.LastSelectedPropertyId);
- **Tenant**: `Data/ApplicationDbContext.cs:198` entity.HasIndex(e => e.TenantCode).IsUnique();
- **HotelProperty**: `Data/ApplicationDbContext.cs:204` entity.HasIndex(e => new { e.TenantId, e.PropertyCode }).IsUnique(); `Data/ApplicationDbContext.cs:205` entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
- **UserPropertyAccess**: `Data/ApplicationDbContext.cs:210` entity.HasIndex(e => new { e.UserId, e.PropertyId }).IsUnique(); `Data/ApplicationDbContext.cs:211` entity.HasIndex(e => new { e.TenantId, e.PropertyId }); `Data/ApplicationDbContext.cs:212` entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict); `Data/ApplicationDbContext.cs:213` entity.HasOne(e => e.Property).WithMany().HasForeignKey(e => e.PropertyId).OnDelete(DeleteBehavior.Restrict);
- **CompanyProfile**: `Data/ApplicationDbContext.cs:218` entity.HasIndex(e => e.PropertyId).IsUnique();
- **GuestProfile**: `Data/ApplicationDbContext.cs:223` entity.HasIndex(e => e.TenantId); `Data/ApplicationDbContext.cs:224` entity.HasIndex(e => new { e.TenantId, e.MobileNo }); `Data/ApplicationDbContext.cs:225` entity.HasIndex(e => new { e.TenantId, e.Email });
- **AutomationExecution**: `Data/ApplicationDbContext.cs:230` e.HasIndex(x => x.IdempotencyKey);
- **DocumentArtifact**: `Data/ApplicationDbContext.cs:235` e.HasIndex(x => x.SecureToken).IsUnique(); `Data/ApplicationDbContext.cs:236` e.HasIndex(x => new { x.DocumentType, x.EntityId });
- **CommunicationMessage**: `Data/ApplicationDbContext.cs:241` e.HasOne(m => m.Execution) `Data/ApplicationDbContext.cs:243` .HasForeignKey(m => m.ExecutionId) `Data/ApplicationDbContext.cs:244` .OnDelete(DeleteBehavior.SetNull);
- **DeliveryAttempt**: `Data/ApplicationDbContext.cs:249` e.HasOne(a => a.CommunicationMessage) `Data/ApplicationDbContext.cs:251` .HasForeignKey(a => a.CommunicationMessageId) `Data/ApplicationDbContext.cs:252` .OnDelete(DeleteBehavior.Cascade);
- **RoomOperation**: `Data/ApplicationDbContext.cs:254` modelBuilder.Entity<Dotnetdashboard.Domain.Operations.RoomOperation>().HasOne<Room>().WithOne().HasForeignKey<Dotnetdashboard.Domain.Operations.RoomOperation>(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
- **StayDeparture**: `Data/ApplicationDbContext.cs:255` modelBuilder.Entity<Dotnetdashboard.Domain.Operations.StayDeparture>().HasOne<CheckIn>().WithOne().HasForeignKey<Dotnetdashboard.Domain.Operations.StayDeparture>(x => x.CheckInId).OnDelete(DeleteBehavior.Restrict);
- **Purchase**: `Data/ApplicationDbContext.cs:275` entity.HasIndex(e => new { e.PropertyId, e.Supplier, e.PurchaseInvoiceNo }); `Data/ApplicationDbContext.cs:276` entity.HasIndex(e => new { e.PropertyId, e.PaymentStatus, e.DueDate }); `Data/ApplicationDbContext.cs:278` entity.HasMany(e => e.Items) `Data/ApplicationDbContext.cs:280` .HasForeignKey(e => e.PurchaseId) `Data/ApplicationDbContext.cs:281` .OnDelete(DeleteBehavior.Cascade);
- **FoodItem**: `Data/ApplicationDbContext.cs:296` entity.HasMany(e => e.ModifierGroups).WithOne(e => e.FoodItem).HasForeignKey(e => e.FoodItemId).OnDelete(DeleteBehavior.Cascade);
- **PropertyServiceCatalogItem**: `Data/ApplicationDbContext.cs:301` entity.HasIndex(e => new { e.PropertyId, e.Code }).IsUnique(); `Data/ApplicationDbContext.cs:302` entity.HasIndex(e => e.PropertyId);
- **DiningVenue**: `Data/ApplicationDbContext.cs:308` entity.HasIndex(e => new { e.PropertyId, e.Code }).IsUnique(); `Data/ApplicationDbContext.cs:310` entity.HasMany(e => e.Schedules).WithOne(e => e.Venue).HasForeignKey(e => e.VenueId).OnDelete(DeleteBehavior.Cascade); `Data/ApplicationDbContext.cs:311` entity.HasMany(e => e.Menus).WithOne(e => e.Venue).HasForeignKey(e => e.VenueId).OnDelete(DeleteBehavior.Cascade);
- **DiningTable**: `Data/ApplicationDbContext.cs:316` entity.HasIndex(e => new { e.PropertyId, e.DiningVenueId, e.TableCode }).IsUnique(); `Data/ApplicationDbContext.cs:317` entity.HasOne(e => e.DiningVenue).WithMany().HasForeignKey(e => e.DiningVenueId).OnDelete(DeleteBehavior.Cascade);
- **DiningMenu**: `Data/ApplicationDbContext.cs:322` entity.HasMany(e => e.Categories).WithOne(e => e.Menu).HasForeignKey(e => e.MenuId).OnDelete(DeleteBehavior.Cascade);
- **MenuCategory**: `Data/ApplicationDbContext.cs:327` entity.HasMany(e => e.Items).WithOne(e => e.MenuCategory).HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.SetNull);
- **MenuItemModifierGroup**: `Data/ApplicationDbContext.cs:332` entity.HasMany(e => e.Options).WithOne(e => e.Group).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
- **FoodOrder**: `Data/ApplicationDbContext.cs:347` entity.HasMany(e => e.Items) `Data/ApplicationDbContext.cs:349` .HasForeignKey(e => e.FoodOrderId) `Data/ApplicationDbContext.cs:350` .OnDelete(DeleteBehavior.Cascade);
- **FoodOrderItem**: `Data/ApplicationDbContext.cs:363` entity.HasIndex(e => e.FoodOrderId); `Data/ApplicationDbContext.cs:364` entity.HasIndex(e => e.KitchenStatus);
- **StayPayment**: `Data/ApplicationDbContext.cs:371` entity.HasOne<CheckIn>().WithMany().HasForeignKey(e => e.CheckInId).OnDelete(DeleteBehavior.Restrict); `Data/ApplicationDbContext.cs:372` entity.HasIndex(e => new { e.CheckInId, e.Method, e.Reference }) `Data/ApplicationDbContext.cs:373` .IsUnique() `Data/ApplicationDbContext.cs:374` .HasFilter(@"""Method"" != 'Cash' AND ""Reference"" != '' AND ""Status"" != 'Voided' AND ""Status"" != 'Refunded'"); `Data/ApplicationDbContext.cs:375` entity.HasIndex(e => new { e.CheckInId, e.IdempotencyKey }) `Data/ApplicationDbContext.cs:376` .IsUnique() `Data/ApplicationDbContext.cs:377` .HasFilter(@"""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != ''");
- **Folio**: `Data/ApplicationDbContext.cs:383` entity.HasIndex(e => e.CheckInId); `Data/ApplicationDbContext.cs:384` entity.HasIndex(e => e.Status); `Data/ApplicationDbContext.cs:385` entity.HasMany(e => e.Items) `Data/ApplicationDbContext.cs:387` .HasForeignKey(e => e.FolioId) `Data/ApplicationDbContext.cs:388` .OnDelete(DeleteBehavior.Cascade); `Data/ApplicationDbContext.cs:389` entity.HasMany(e => e.Payments) `Data/ApplicationDbContext.cs:391` .HasForeignKey(e => e.FolioId) `Data/ApplicationDbContext.cs:392` .OnDelete(DeleteBehavior.Restrict);
- **FolioItem**: `Data/ApplicationDbContext.cs:402` entity.HasIndex(e => e.FolioId); `Data/ApplicationDbContext.cs:403` entity.HasIndex(e => new { e.FolioId, e.SourceType, e.SourceId }) `Data/ApplicationDbContext.cs:404` .IsUnique() `Data/ApplicationDbContext.cs:405` .HasFilter(@"""IsVoided"" = 0 AND ""SourceType"" != 'Manual' AND ""SourceId"" != ''"); `Data/ApplicationDbContext.cs:406` entity.HasIndex(e => new { e.FolioId, e.IdempotencyKey }) `Data/ApplicationDbContext.cs:407` .IsUnique() `Data/ApplicationDbContext.cs:408` .HasFilter(@"""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != ''");
- **Invoice**: `Data/ApplicationDbContext.cs:414` entity.HasIndex(e => e.InvoiceNumber).IsUnique(); `Data/ApplicationDbContext.cs:415` entity.HasIndex(e => e.FolioId); `Data/ApplicationDbContext.cs:416` entity.HasIndex(e => e.CheckInId); `Data/ApplicationDbContext.cs:425` entity.HasMany(e => e.Items) `Data/ApplicationDbContext.cs:427` .HasForeignKey(e => e.InvoiceId) `Data/ApplicationDbContext.cs:428` .OnDelete(DeleteBehavior.Cascade);
- **HousekeepingTask**: `Data/ApplicationDbContext.cs:442` entity.HasIndex(e => e.RoomId); `Data/ApplicationDbContext.cs:443` entity.HasIndex(e => e.Status); `Data/ApplicationDbContext.cs:444` entity.HasIndex(e => e.Priority);
- **MaintenanceRoomBlock**: `Data/ApplicationDbContext.cs:449` entity.HasIndex(e => e.HousekeepingTaskId).IsUnique(); `Data/ApplicationDbContext.cs:450` entity.HasIndex(e => new { e.PropertyId, e.RoomId, e.StartDate, e.EndDate }); `Data/ApplicationDbContext.cs:451` entity.HasOne<Dotnetdashboard.Domain.Operations.HousekeepingTask>() `Data/ApplicationDbContext.cs:452` .WithMany().HasForeignKey(e => e.HousekeepingTaskId).OnDelete(DeleteBehavior.Restrict); `Data/ApplicationDbContext.cs:453` entity.HasOne<Room>().WithMany().HasForeignKey(e => e.RoomId).OnDelete(DeleteBehavior.Restrict);
- **EventSpace**: `Data/ApplicationDbContext.cs:457` entity.HasIndex(e => e.PropertyId));
- **MeetingBooking**: `Data/ApplicationDbContext.cs:459` entity.HasIndex(e => new { e.PropertyId, e.EventSpaceId, e.StartDateTime }));
- **BanquetEventOrder**: `Data/ApplicationDbContext.cs:461` entity.HasIndex(e => new { e.PropertyId, e.VenueSpaceId, e.EventDate }));
- **WeddingPlan**: `Data/ApplicationDbContext.cs:463` entity.HasIndex(e => e.PropertyId));
- **EventMasterAccount**: `Data/ApplicationDbContext.cs:465` entity.HasIndex(e => e.PropertyId));
- **GuestServiceRequest**: `Data/ApplicationDbContext.cs:469` entity.HasIndex(e => new { e.LinkedEntityType, e.LinkedEntityId });
- **ConciergeRequest**: `Data/ApplicationDbContext.cs:472` modelBuilder.Entity<Dotnetdashboard.Domain.Operations.ConciergeRequest>(entity => entity.HasIndex(e => e.GuestServiceRequestId));
- **TransportBooking**: `Data/ApplicationDbContext.cs:475` entity.HasIndex(e => e.GuestServiceRequestId); `Data/ApplicationDbContext.cs:476` entity.HasIndex(e => new { e.PropertyId, e.Status, e.ScheduledDateTime });
- **SpecialOccasion**: `Data/ApplicationDbContext.cs:479` entity.HasIndex(e => new { e.PropertyId, e.Status, e.OccasionDate }));
- **ValetParkingRecord**: `Data/ApplicationDbContext.cs:480` modelBuilder.Entity<Dotnetdashboard.Domain.Operations.ValetParkingRecord>(entity => entity.HasIndex(e => e.GuestServiceRequestId));
- **LuggageRecord**: `Data/ApplicationDbContext.cs:481` modelBuilder.Entity<Dotnetdashboard.Domain.Operations.LuggageRecord>(entity => entity.HasIndex(e => e.GuestServiceRequestId));
- **SpaTreatmentRoom**: `Data/ApplicationDbContext.cs:483` modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaTreatmentRoom>(entity => entity.HasIndex(e => e.PropertyId));
- **SpaTherapist**: `Data/ApplicationDbContext.cs:484` modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaTherapist>(entity => entity.HasIndex(e => e.PropertyId));
- **SpaServiceItem**: `Data/ApplicationDbContext.cs:485` modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaServiceItem>(entity => entity.HasIndex(e => e.PropertyId));
- **SpaBooking**: `Data/ApplicationDbContext.cs:488` entity.HasIndex(e => e.PropertyId); `Data/ApplicationDbContext.cs:489` entity.HasIndex(e => new { e.PropertyId, e.ScheduledStartTime });
- **SalonServiceItem**: `Data/ApplicationDbContext.cs:491` modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SalonServiceItem>(entity => entity.HasIndex(e => e.PropertyId));
- **SalonBooking**: `Data/ApplicationDbContext.cs:494` entity.HasIndex(e => e.PropertyId); `Data/ApplicationDbContext.cs:495` entity.HasIndex(e => new { e.PropertyId, e.ScheduledStartTime });
- **WakeUpCall**: `Data/ApplicationDbContext.cs:500` entity.HasIndex(e => e.Status); `Data/ApplicationDbContext.cs:501` entity.HasIndex(e => e.ScheduledTime); `Data/ApplicationDbContext.cs:502` entity.HasIndex(e => e.CheckInId);
- **WakeUpCallAttempt**: `Data/ApplicationDbContext.cs:507` entity.HasIndex(e => e.WakeUpCallId); `Data/ApplicationDbContext.cs:508` entity.HasIndex(e => new { e.WakeUpCallId, e.AttemptNumber }).IsUnique(); `Data/ApplicationDbContext.cs:509` entity.HasOne<Dotnetdashboard.Domain.Operations.WakeUpCall>() `Data/ApplicationDbContext.cs:511` .HasForeignKey(e => e.WakeUpCallId) `Data/ApplicationDbContext.cs:512` .OnDelete(DeleteBehavior.Cascade);
- **HotelAuditLog**: `Data/ApplicationDbContext.cs:518` entity.HasIndex(e => new { e.EntityName, e.EntityId }); `Data/ApplicationDbContext.cs:519` entity.HasIndex(e => e.Timestamp);
- **RoomCategory**: `Data/ApplicationDbContext.cs:525` entity.HasIndex(e => new { e.PropertyId, e.ShortCode }).IsUnique();
- **Room**: `Data/ApplicationDbContext.cs:532` entity.HasOne(e => e.RoomCategory) `Data/ApplicationDbContext.cs:534` .HasForeignKey(e => e.RoomCategoryId) `Data/ApplicationDbContext.cs:535` .OnDelete(DeleteBehavior.SetNull);
- **PropertyBreakfastSettings**: `Data/ApplicationDbContext.cs:541` entity.HasIndex(e => e.PropertyId).IsUnique();
- **DailyBreakfastLog**: `Data/ApplicationDbContext.cs:549` entity.HasIndex(e => e.IdempotencyKey).IsUnique(); `Data/ApplicationDbContext.cs:550` entity.HasIndex(e => new { e.PropertyId, e.HotelBusinessDate });
- **RoomUpgradeRecord**: `Data/ApplicationDbContext.cs:558` entity.HasIndex(e => e.CheckInId); `Data/ApplicationDbContext.cs:559` entity.HasIndex(e => e.PropertyId);
- **OperationalAttentionItem**: `Data/ApplicationDbContext.cs:568` entity.HasIndex(e => e.IdempotencyKey).IsUnique(); `Data/ApplicationDbContext.cs:569` entity.HasIndex(e => new { e.Status, e.Severity }); `Data/ApplicationDbContext.cs:570` entity.HasIndex(e => new { e.Department, e.Status }); `Data/ApplicationDbContext.cs:571` entity.HasIndex(e => new { e.EntityName, e.EntityId });
- **CorporateAccount**: `Data/ApplicationDbContext.cs:576` entity.HasIndex(e => e.PropertyId); `Data/ApplicationDbContext.cs:577` entity.HasIndex(e => new { e.PropertyId, e.CompanyName });
- **CorporateContact**: `Data/ApplicationDbContext.cs:580` modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CorporateContact>(entity => entity.HasIndex(e => e.PropertyId));
- **CorporateContractedRate**: `Data/ApplicationDbContext.cs:581` modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CorporateContractedRate>(entity => entity.HasIndex(e => e.PropertyId));
- **CityLedgerTransferRecord**: `Data/ApplicationDbContext.cs:582` modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CityLedgerTransferRecord>(entity => entity.HasIndex(e => e.PropertyId));
- **CityLedgerInvoice**: `Data/ApplicationDbContext.cs:585` entity.HasIndex(e => e.PropertyId); `Data/ApplicationDbContext.cs:586` entity.HasIndex(e => new { e.PropertyId, e.Status });
- **HotelBusinessDate**: `Data/ApplicationDbContext.cs:591` entity.HasIndex(e => e.PropertyId).IsUnique();
- **StaffNotification**: `Data/ApplicationDbContext.cs:596` entity.HasIndex(e => new { e.PropertyId, e.CreatedAtUtc }); `Data/ApplicationDbContext.cs:597` entity.HasIndex(e => new { e.PropertyId, e.Department }); `Data/ApplicationDbContext.cs:598` entity.HasIndex(e => new { e.PropertyId, e.IsResolved }); `Data/ApplicationDbContext.cs:599` entity.HasIndex(e => new { e.PropertyId, e.EventId });
- **StaffNotificationReceipt**: `Data/ApplicationDbContext.cs:604` entity.HasIndex(e => new { e.UserId, e.NotificationId }).IsUnique(); `Data/ApplicationDbContext.cs:605` entity.HasIndex(e => e.NotificationId); `Data/ApplicationDbContext.cs:606` entity.HasOne(e => e.Notification) `Data/ApplicationDbContext.cs:608` .HasForeignKey(e => e.NotificationId) `Data/ApplicationDbContext.cs:609` .OnDelete(DeleteBehavior.Cascade);

## Appendix C — Direct legacy DbContext coupling inventory

These files contain ApplicationDbContext references. This is a static dependency inventory, not a claim every method performs a database operation. It defines the practical adaptation surface beyond the small Repository/ folder.

- `Application/Audit/HotelAuditService.cs`: references `HotelAuditLogs`, `SaveChangesAsync`
- `Application/Audit/NightAuditService.cs`: references `BusinessDateCloseSnapshots`, `CheckIns`, `CityLedgerInvoices`, `FolioItems`, `Folios`, `HotelAuditLogs`, `HotelBusinessDates`, `Room`, `SaveChangesAsync`, `StayDepartures`, `StayPayments`
- `Application/Automation/Documents/DocumentService.cs`: references `BusinessDateCloseSnapshots`, `CheckIns`, `CompanyProfiles`, `DocumentArtifacts`, `FoodOrders`, `GuestBookings`, `HotelProperties`, `Invoices`, `LaundryOrders`, `Purchases`, `Room`, `SaveChangesAsync`, `StayPayments`, `TransportBookings`
- `Application/Automation/Engine/AutomationEngine.cs`: references `AutomationEvents`, `AutomationExecutions`, `AutomationRules`, `CommunicationMessages`, `HotelProperties`, `SaveChangesAsync`
- `Application/Automation/Outbox/AutomationOutboxService.cs`: references `AutomationExecutions`, `CommunicationMessages`, `Database`, `DeliveryAttempts`, `SaveChangesAsync`
- `Application/Availability/InventoryReconciliationService.cs`: references `RoomCategories`
- `Application/Availability/RoomAvailabilityService.cs`: references `CheckIns`, `EventRoomBlocks`, `GuestBookings`, `InventoryHolds`, `MaintenanceRoomBlocks`, `Room`, `RoomCategories`, `RoomOperations`, `StayDepartures`
- `Application/Billing/BillingService.cs`: references `CheckIns`, `Database`, `Folios`, `FoodOrders`, `Room`, `RoomOperations`, `SaveChangesAsync`, `StayDepartures`, `StayPayments`
- `Application/Billing/FolioLedgerService.cs`: references `CheckIns`, `FolioItems`, `Folios`, `Room`, `SaveChangesAsync`
- `Application/Billing/FolioPostingService.cs`: references `BookingEnhancementSnapshots`, `CheckIns`, `FolioItems`, `FoodOrders`, `LaundryOrders`, `MinibarConsumptions`, `SalonBookings`, `SaveChangesAsync`, `SpaBookings`, `StayDepartures`, `ValetParkingRecords`
- `Application/Billing/InvoiceService.cs`: references `CheckIns`, `CompanyProfiles`, `Entry`, `Folios`, `Invoices`, `SaveChangesAsync`, `StayPayments`
- `Application/Booking/BookingHandoffService.cs`: references `BookingEnhancementSnapshots`, `GuestBookings`, `OperationalAttentionItems`, `SaveChangesAsync`, `SpaBookings`, `SpecialOccasions`, `TransportBookings`
- `Application/Booking/PropertyBookingEnhancementService.cs`: references `HotelProperties`, `PropertyBookingEnhancements`, `SaveChangesAsync`
- `Application/Breakfast/BreakfastRosterService.cs`: references `CheckIns`, `DailyBreakfastLogs`, `GuestProfiles`, `HotelBusinessDates`, `PropertyBreakfastSettings`, `Room`, `SaveChangesAsync`, `StayDepartures`
- `Application/Concierge/ConciergeService.cs`: references `CheckIns`, `ConciergeRequests`, `GuestServiceRequests`, `Room`, `SaveChangesAsync`
- `Application/Configuration/DatabaseHealthCheck.cs`: references `Database`
- `Application/Configuration/PropertyConfigurationService.cs`: references `PropertyFeatureSettings`, `SaveChangesAsync`
- `Application/Configuration/PropertyServiceCatalogService.cs`: references `PropertyServiceCatalogItems`, `SaveChangesAsync`, `UserPropertyAccesses`
- `Application/Corporate/CityLedgerService.cs`: references `CheckIns`, `CityLedgerInvoices`, `CityLedgerTransferRecords`, `CorporateAccounts`, `Folios`, `SaveChangesAsync`
- `Application/Corporate/CorporateAccountService.cs`: references `CorporateAccounts`, `CorporateContractedRates`, `SaveChangesAsync`
- `Application/Crm/GuestCrmService.cs`: references `CheckIns`, `GuestBookings`, `GuestProfiles`, `SaveChangesAsync`, `StayDepartures`
- `Application/Dining/MenuManagementService.cs`: references `DiningMenus`, `DiningVenues`, `FoodItems`, `MenuCategories`, `MenuItemModifierGroups`, `MenuItemModifierOptions`, `SaveChangesAsync`, `VenueOperatingSchedules`
- `Application/Events/BanquetService.cs`: references `BanquetDepartmentTasks`, `BanquetEventOrders`, `Database`, `EventMasterAccounts`, `EventRoomBlocks`, `EventSpaces`, `RoomCategories`, `SaveChangesAsync`, `WeddingEventSegments`, `WeddingPlans`
- `Application/Events/EventMasterFolioService.cs`: references `EventDeposits`, `EventFolioItems`, `EventFolios`, `EventMasterAccounts`, `SaveChangesAsync`
- `Application/Events/MiceAvService.cs`: references `MeetingAvRequirements`, `MeetingBookings`, `SaveChangesAsync`
- `Application/Events/MiceService.cs`: references `EventSpaces`, `MeetingBookings`, `SaveChangesAsync`
- `Application/FrontDesk/ExecutiveLoungeService.cs`: references `LoungeAccessRecords`, `SaveChangesAsync`
- `Application/FrontDesk/SpecialOccasionService.cs`: references `CheckIns`, `Room`, `SaveChangesAsync`, `SpecialOccasions`
- `Application/FrontDesk/WakeUpCallService.cs`: references `CheckIns`, `HotelProperties`, `Room`, `SaveChangesAsync`, `WakeUpCallAttempts`, `WakeUpCalls`
- `Application/GuestRecovery/ComplaintService.cs`: references `GuestComplaints`, `SaveChangesAsync`
- `Application/GuestRequests/GuestRequestService.cs`: references `CheckIns`, `ConciergeRequests`, `GuestServiceRequests`, `HousekeepingTasks`, `LuggageRecords`, `Room`, `SaveChangesAsync`
- `Application/Housekeeping/HousekeepingService.cs`: references `CheckIns`, `Room`, `RoomOperations`, `SaveChangesAsync`, `StayDepartures`
- `Application/Housekeeping/HousekeepingTaskService.cs`: references `CheckIns`, `Database`, `EventRoomBlocks`, `GuestBookings`, `HotelProperties`, `HousekeepingTasks`, `InventoryHolds`, `MaintenanceRoomBlocks`, `Room`, `RoomCategories`, `RoomOperations`, `SaveChangesAsync`, `StayDepartures`
- `Application/Housekeeping/LostAndFoundService.cs`: references `LostAndFoundItems`, `SaveChangesAsync`
- `Application/Housekeeping/RoomCleaningStatusService.cs`: references `GuestBookings`, `HotelProperties`, `HousekeepingTasks`, `MaintenanceRoomBlocks`, `Room`, `RoomOperations`, `SaveChangesAsync`
- `Application/Laundry/LaundryService.cs`: references `CheckIns`, `HotelProperties`, `LaundryOrders`, `PropertyLaundryItems`, `Room`, `SaveChangesAsync`, `StayDepartures`
- `Application/Luggage/LuggageService.cs`: references `CheckIns`, `GuestServiceRequests`, `LuggageRecords`, `Room`, `SaveChangesAsync`
- `Application/Minibar/MinibarService.cs`: references `ChangeTracker`, `CheckIns`, `Database`, `Folios`, `MinibarConsumptions`, `Room`, `SaveChangesAsync`, `StayDepartures`
- `Application/Operations/OperationalAttentionService.cs`: references `CheckIns`, `Folios`, `FoodOrders`, `GuestBookings`, `GuestServiceRequests`, `HotelProperties`, `HousekeepingTasks`, `LaundryOrders`, `LuggageRecords`, `OperationalAttentionItems`, `PropertyFeatureSettings`, `Purchases`, `Room`, `RoomOperations`, `SaveChangesAsync`, `StayDepartures`, `TransportBookings`, `ValetParkingRecords`
- `Application/Operations/SupplierAutomationService.cs`: references `Purchases`, `SaveChangesAsync`
- `Application/Realtime/HotelRealtimePublisher.cs`: references `SaveChangesAsync`, `StaffNotifications`
- `Application/Recreation/RecreationService.cs`: references `BusinessCenterBookings`, `PoolPasses`, `RecreationFacilities`, `SaveChangesAsync`
- `Application/Reporting/CommandCenterReadService.cs`: references `CheckIns`, `FolioItems`, `Folios`, `FoodOrders`, `GuestBookings`, `GuestProfiles`, `GuestServiceRequests`, `HousekeepingTasks`, `Room`, `RoomOperations`, `StayDepartures`, `StayPayments`, `TransportBookings`
- `Application/Reporting/GuestStayTimelineService.cs`: references `CheckIns`, `ConciergeRequests`, `FoodOrders`, `GuestBookings`, `GuestComplaints`, `GuestServiceRequests`, `Invoices`, `LaundryOrders`, `LuggageRecords`, `MinibarConsumptions`, `Room`, `StayDepartures`, `StayPayments`
- `Application/Reporting/ImmersiveRoomService.cs`: references `CheckIns`, `FoodOrders`, `GuestProfiles`, `GuestServiceRequests`, `LaundryOrders`, `MinibarConsumptions`, `Room`, `RoomOperations`, `StayDepartures`
- `Application/Reporting/ManagerCommandCenterService.cs`: references `BanquetEventOrders`, `CheckIns`, `CityLedgerInvoices`, `CorporateAccounts`, `Folios`, `FoodOrders`, `GuestBookings`, `GuestProfiles`, `GuestServiceRequests`, `HousekeepingTasks`, `MeetingBookings`, `Room`, `RoomOperations`, `SpaBookings`, `StayDepartures`, `StayPayments`, `TransportBookings`, `ValetParkingRecords`
- `Application/Reporting/OwnerDashboardService.cs`: references `CheckIns`, `CityLedgerInvoices`, `CompanyProfiles`, `CorporateAccounts`, `DiningVenues`, `FolioItems`, `Folios`, `FoodOrderItems`, `FoodOrders`, `GuestBookings`, `GuestComplaints`, `GuestProfiles`, `GuestServiceRequests`, `HotelProperties`, `HousekeepingTasks`, `Room`, `RoomOperations`, `SpaBookings`, `SpaTreatmentRooms`, `StayDepartures`, `StayPayments`
- `Application/Reporting/OwnerPortfolioService.cs`: references `CheckIns`, `FolioItems`, `Folios`, `HotelProperties`, `HousekeepingTasks`, `MaintenanceRoomBlocks`, `Room`, `RoomOperations`, `StayDepartures`, `StayPayments`, `Tenants`
- `Application/Reservations/CheckInService.cs`: references `CheckIns`, `Database`, `Entry`, `FolioItems`, `Folios`, `GuestBookings`, `InventoryHolds`, `ReservationPaymentCaptures`, `Room`, `RoomOperations`, `SaveChangesAsync`
- `Application/Reservations/CheckOutService.cs`: references `CheckIns`, `ConciergeRequests`, `Database`, `Folios`, `FoodOrders`, `GuestBookings`, `GuestServiceRequests`, `HousekeepingTasks`, `LaundryOrders`, `LuggageRecords`, `Room`, `RoomOperations`, `SaveChangesAsync`, `StayDepartures`, `TransportBookings`, `ValetParkingRecords`
- `Application/Reservations/InventoryHoldService.cs`: references `Database`, `InventoryHolds`, `SaveChangesAsync`
- `Application/Reservations/ReservationAmendmentQuoteService.cs`: references `Folios`, `GuestBookings`, `HotelBusinessDates`, `InventoryHolds`, `RoomCategories`
- `Application/Reservations/ReservationAmendmentRequestService.cs`: references `BookingEnhancementSnapshots`, `Database`, `Folios`, `GuestBookings`, `HotelBusinessDates`, `InventoryHolds`, `ReservationAmendmentRequests`, `ReservationPaymentCaptures`, `ReservationPaymentIntents`, `ReservationRefunds`, `RoomCategories`, `SaveChangesAsync`
- `Application/Reservations/ReservationPaymentService.cs`: references `BookingEnhancementSnapshots`, `Database`, `GuestBookings`, `GuestProfiles`, `HotelProperties`, `InventoryHolds`, `ReservationPaymentCaptures`, `ReservationPaymentIntents`, `RoomCategories`, `SaveChangesAsync`
- `Application/Reservations/ReservationRefundService.cs`: references `Database`, `Entry`, `GuestBookings`, `PaymentWebhookInbox`, `ReservationPaymentCaptures`, `ReservationPaymentIntents`, `ReservationRefunds`, `SaveChangesAsync`
- `Application/Reservations/ReservationService.cs`: references `Database`, `Folios`, `GuestBookings`, `GuestProfiles`, `HotelBusinessDates`, `HotelProperties`, `InventoryHolds`, `ReservationPaymentCaptures`, `Room`, `RoomCategories`, `SaveChangesAsync`
- `Application/Reservations/RoomUpgradeService.cs`: references `CheckIns`, `ConciergeRequests`, `Database`, `GuestServiceRequests`, `LaundryOrders`, `LuggageRecords`, `Room`, `RoomOperations`, `RoomUpgradeRecords`, `SaveChangesAsync`, `StayDepartures`, `TransportBookings`, `ValetParkingRecords`
- `Application/Restaurant/RestaurantService.cs`: references `FoodItems`, `FoodOrders`, `Room`, `SaveChangesAsync`
- `Application/Restaurant/RoomServiceWorkflowService.cs`: references `DiningMenus`, `DiningVenues`, `FoodItems`, `FoodOrderItems`, `FoodOrders`, `MenuCategories`, `Room`, `SaveChangesAsync`
- `Application/Rooms/HotelWorkspaceService.cs`: references `CheckIns`, `CompanyProfiles`, `FoodItems`, `FoodOrders`, `GuestBookings`, `Room`, `RoomOperations`, `StayDepartures`, `StayPayments`, `Users`
- `Application/Tenancy/PropertyReadinessEvaluator.cs`: references `CompanyProfiles`, `DiningVenues`, `HotelProperties`, `PropertyFeatureSettings`, `Room`, `RoomCategories`, `SpaTreatmentRooms`, `UserPropertyAccesses`, `Users`
- `Application/Tenancy/TenantContext.cs`: references `HotelProperties`, `IsPlatformAdmin`, `PermittedPropertyIds`, `TenantId`, `Tenants`, `UserPropertyAccesses`
- `Application/Transport/TransportService.cs`: references `CheckIns`, `FolioItems`, `GuestServiceRequests`, `Room`, `SaveChangesAsync`, `TransportBookings`
- `Application/Valet/ValetParkingService.cs`: references `CheckIns`, `GuestServiceRequests`, `Room`, `SaveChangesAsync`, `ValetParkingRecords`
- `Application/Wellness/SalonService.cs`: references `CheckIns`, `Room`, `SalonBookings`, `SalonServiceItems`, `SaveChangesAsync`
- `Application/Wellness/SpaService.cs`: references `CheckIns`, `HotelProperties`, `Room`, `SaveChangesAsync`, `SpaBookings`, `SpaServiceItems`, `SpaTherapists`, `SpaTreatmentRooms`
- `Controllers/AccountsController.cs`: references `Purchases`, `SaveChangesAsync`
- `Controllers/AdminAuthController.cs`: references `FoodOrders`, `HotelAuditLogs`, `HotelProperties`, `HousekeepingTasks`, `PropertyId`, `SaveChangesAsync`, `UserPropertyAccesses`
- `Controllers/AutomationController.cs`: references `AutomationExecutions`, `AutomationRules`, `CommunicationMessages`, `SaveChangesAsync`
- `Controllers/BookingController.cs`: references `BookingEnhancementSnapshots`, `CompanyProfiles`, `Database`, `DocumentArtifacts`, `GuestBookings`, `GuestProfiles`, `HotelProperties`, `InventoryHolds`, `ReservationPaymentIntents`, `RoomCategories`, `SaveChangesAsync`
- `Controllers/ClientAdminController.cs`: references `HotelAuditLogs`, `HotelProperties`, `SaveChangesAsync`, `TenantId`, `Tenants`, `UserPropertyAccesses`, `Users`
- `Controllers/DashboardController.cs`: references `HotelProperties`, `HousekeepingTasks`, `IsPlatformAdmin`, `PropertyId`, `Room`, `RoomOperations`, `UserPropertyAccesses`, `Users`
- `Controllers/FinanceController.cs`: references `CheckIns`, `FolioItems`, `Folios`, `FoodOrders`, `Invoices`, `PaymentWebhookInbox`, `Purchases`, `ReservationPaymentCaptures`, `ReservationPaymentIntents`, `ReservationRefunds`, `Room`, `StayDepartures`, `StayPayments`
- `Controllers/FoodMenuController.cs`: references `DiningMenus`, `DiningTables`, `DiningVenues`, `Entry`, `FoodItems`, `MenuCategories`, `MenuItemModifierGroups`, `MenuItemModifierOptions`, `PropertyId`, `SaveChangesAsync`
- `Controllers/FoodOrdersController.cs`: references `CheckIns`, `DiningVenues`, `FoodItems`, `FoodOrders`, `GuestServiceRequests`, `PropertyId`, `Room`
- `Controllers/GuestBookingsController.cs`: references `BookingEnhancementSnapshots`, `GuestBookings`, `GuestProfiles`, `HotelProperties`, `ReservationAmendmentRequests`, `Room`, `RoomCategories`, `RoomOperations`, `SaveChangesAsync`, `TransportBookings`
- `Controllers/GuestController.cs`: references `CompanyProfiles`, `FoodItems`, `FoodOrders`, `GuestBookings`, `Room`, `SaveChangesAsync`
- `Controllers/GuestPortalController.cs`: references `CheckIns`, `CompanyProfiles`, `DiningMenus`, `DiningTables`, `DiningVenues`, `Equals`, `FoodItems`, `FoodOrders`, `GuestServiceRequests`, `HotelAuditLogs`, `LaundryOrders`, `MenuCategories`, `PropertyLaundryItems`, `Room`, `SaveChangesAsync`, `SpaBookings`, `SpaServiceItems`, `SpaTherapists`, `SpaTreatmentRooms`, `StayDepartures`, `Trim`, `ValetParkingRecords`
- `Controllers/GuestServicesController.cs`: references `CheckIns`, `ConciergeRequests`, `GuestComplaints`, `GuestProfiles`, `GuestServiceRequests`, `HotelAuditLogs`, `LuggageRecords`, `PropertyId`, `Room`, `TenantId`, `TransportBookings`, `ValetParkingRecords`, `WakeUpCalls`
- `Controllers/HousekeepingController.cs`: references `CheckIns`, `GuestProfiles`, `GuestServiceRequests`, `HousekeepingTasks`, `MaintenanceRoomBlocks`, `PropertyId`, `Room`, `SaveChangesAsync`, `StayDepartures`
- `Controllers/InventoryCalendarController.cs`: references `RoomCategories`
- `Controllers/LaundryController.cs`: references `CheckIns`, `PropertyId`, `Room`, `StayDepartures`
- `Controllers/ManagementController.cs`: references `HotelProperties`, `PropertyBookingEnhancements`, `PropertyId`, `PropertyServiceCatalogItems`, `Room`, `TenantName`, `UserPropertyAccesses`, `Users`
- `Controllers/ManageRoomController.cs`: references `CheckIns`, `PropertyId`, `Room`, `RoomCategories`, `RoomOperations`, `SaveChanges`, `StayDepartures`
- `Controllers/MinibarController.cs`: references `CheckIns`, `MinibarConsumptions`, `Room`, `StayDepartures`
- `Controllers/NotificationsController.cs`: references `SaveChangesAsync`, `StaffNotificationReceipts`, `StaffNotifications`
- `Controllers/OperationalAttentionController.cs`: references `OperationalAttentionItems`, `SaveChangesAsync`
- `Controllers/PaymentWebhookController.cs`: references `AutomationEvents`, `CheckIns`, `FoodOrders`, `GuestBookings`, `PaymentWebhookInbox`, `ReservationPaymentIntents`, `SaveChangesAsync`, `StayDepartures`, `StayPayments`
- `Controllers/ProfileController.cs`: references `CompanyProfiles`, `HotelProperties`, `SaveChangesAsync`, `UserPropertyAccesses`
- `Controllers/PropertyBookingEnhancementsController.cs`: references `HotelProperties`, `PropertyBookingEnhancements`, `UserPropertyAccesses`
- `Controllers/PropertySetupController.cs`: references `CompanyProfiles`, `DiningTables`, `DiningVenues`, `HotelProperties`, `Room`, `RoomCategories`, `SaveChangesAsync`, `SpaTherapists`, `SpaTreatmentRooms`, `UserPropertyAccesses`, `Users`
- `Controllers/PropertySwitcherController.cs`: references `HotelProperties`
- `Controllers/ReservationAmendmentFinanceController.cs`: references `BookingEnhancementSnapshots`, `GuestBookings`, `ReservationAmendmentRequests`, `ReservationRefunds`
- `Controllers/RoomCategoriesController.cs`: references `Room`, `RoomCategories`, `RoomOperations`, `SaveChangesAsync`
- `Controllers/RoomServiceController.cs`: references `CheckIns`, `FoodOrders`, `GuestBookings`, `GuestProfiles`, `GuestServiceRequests`, `HotelBusinessDates`, `LaundryOrders`, `PropertyId`, `Room`, `RoomCategories`, `RoomOperations`, `StayDepartures`, `TenantId`
- `Controllers/ServiceCatalogController.cs`: references `HotelProperties`, `UserPropertyAccesses`
- `Controllers/SharannOSSuperAdminController.cs`: references `CompanyProfiles`, `HotelProperties`, `PropertyFeatureSettings`, `SaveChangesAsync`, `Tenants`, `UserPropertyAccesses`, `Users`
- `Controllers/SpaController.cs`: references `BookingEnhancementSnapshots`, `CheckIns`, `FolioItems`, `Folios`, `HotelBusinessDates`, `OperationalAttentionItems`, `PropertyId`, `Room`, `SaveChangesAsync`, `SpaBookings`, `SpaServiceItems`, `SpaTherapists`, `SpaTreatmentRooms`, `StayDepartures`
- `Controllers/TransportController.cs`: references `ActionDescriptor`, `CheckIns`, `FolioItems`, `Folios`, `GuestProfiles`, `OperationalAttentionItems`, `PropertyId`, `Result`, `Room`, `TenantId`, `TransportBookings`, `ValetParkingRecords`
- `Controllers/Api/StaffMobileApiController.cs`: references `CheckIns`, `GuestBookings`, `HotelProperties`, `HousekeepingTasks`, `StayDepartures`, `UserPropertyAccesses`
- `Controllers/Api/StaffMobileAuthController.cs`: references `HotelProperties`, `UserPropertyAccesses`

