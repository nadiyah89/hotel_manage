# Database-independent legacy RBAC foundation

Implemented: 12 December 2026. Scope: backend only. No dashboard redesign, database/schema/migration/seeder or authentication-contract change.

## Architecture and compatibility

- `Domain/Security/HotelRoles.cs`: all **20** existing identifiers and centralized, unchanged compatibility aliases.
- `HotelPermissions.cs`: **58** exact-case codes, including all 12 pre-existing constants and the 10 existing Dining codes. `All` retains its public readonly-list contract.
- `HotelRolePermissions.cs`: characterized default role gates, expanded only within a matching scoped grant. Owner→Admin, ClientAdmin/TenantAdmin/SuperAdmin→Admin, PropertyManager→Manager and Accounts↔Finance remain. No role was renamed or removed.
- Dormant commercial/override constants have no invented default role grant. Explicit permission grants are accepted only from the trusted authorization-source interface.
- `Application/Authorization/HotelAuthorizationContracts.cs`: server-owned actor/resource facts, platform/organization/property scopes and grants. These records are not EF entities or client request models.
- `HotelPermissionEvaluator`: validates authenticated actor, current active facts, known permission, coherent parent/child scope and matching grant. Several roles union permissions only within that grant's scope. Principal role/Permission claims alone never authorize these new policies.
- `LegacyHotelAuthorizationSource`: production adapter reads existing Identity roles and existing memberships on demand. No memory/demo fallback; DI construction does not query a database. No query was executed in this task.
- `HotelPermissionHandler`: reusable resource authorization for explicit use-case checks, API HttpContext and MVC AuthorizationFilterContext.
- `HotelRbacRegistration`: registers policies under `Hotel.Permission.<code>` using the existing Identity cookie and StaffMobileBearer schemes. Existing role attributes and Dining policies remain intact.
- `TenantContext`: existing ITenantContext contract retained; missing/inactive/unresolved identity or missing/inconsistent membership no longer receives a first-property/default-ID fallback. A stale explicit selection is denied rather than replaced by a different property.
- `HotelScopeFailure`: only the new typed missing-scope exception becomes a sanitized API 403 or the existing MVC authentication forbid behavior. Unrelated errors propagate.
- `PropertyApiControllerBase`: rejects nonpositive current organization/property context.

A first property may be selected only from the actor's **verified allowed properties** when no prior selection exists; that is not an unassigned-user fallback. Suspended/inactive/unknown resources are denied. Explicit Draft/SetupRequired resources permit configuration/read capabilities where authorized, not operational booking privileges.

## Usage for future endpoint migration

Resolve a resource's organization/property on the server, then authorize before business effects:

```csharp
var resource = new HotelAuthorizationResource(
    HotelAuthorizationScope.Property(actualOrganizationId, actualPropertyId));
var result = await authorization.AuthorizeAsync(User, resource,
    HotelPermissionPolicies.For(HotelPermissions.RoomsConfigure));
if (!result.Succeeded) return Forbid();
```

Property and organization IDs supplied by a caller are requested targets, never grants. Resolve nested booking/room/stay/folio relationships before authorizing.

For middleware/filter policy evaluation, server code must place the resolved `HotelAuthorizationResource` in `HttpContext.Items[HotelAuthorizationResource.HttpContextKey]` **before authorization runs**. No automatic `id`, route/query/body or selected-property inference occurs in the handler. Missing resource means denial. Setting the resource inside an action is too late for an Authorize attribute.

Do not substitute client claims/preview role selection for the trusted source. Do not register the test source in Program.

## Production adapter boundaries

The legacy database stores global Identity roles plus property access labels, not arbitrary per-property role sets. The adapter preserves that model inside verified memberships; organizational grants require active coherent membership and the user's matching TenantId. Global Admin/Owner do not acquire a null-tenant platform grant.

Configuration checks preserve the existing manager access-label distinction. The interface supports explicit per-property role/permission grants, tested with controlled doubles; **persistent differentiated roles at different properties are not introduced without a schema/data decision**.

Trusted SuperAdmin Identity membership yields an explicit platform grant. Even it cannot authorize an unknown or mismatched property. New platform policies can operate without fabricating a property; existing legacy pages that require a current property will deny when none exists.

Database/source failures do not authorize or switch providers. General SQL availability/error response modernization is not implemented here.

## Coverage and remaining work

See [RBAC_ROUTE_ACTION_INVENTORY.md](RBAC_ROUTE_ACTION_INVENTORY.md) for the actual MVC metadata snapshot.

- 335 action descriptors across 40 controllers.
- 278 legacy role-only descriptors; 9 other authorization descriptors; 5 explicit anonymous overrides; 43 public/unclassified descriptors.
- **0 existing descriptors migrated to the new scoped permission policies in this foundation phase.** This is an additive foundation, not a claim of complete endpoint enforcement.
- Existing paths using ITenantContext receive fail-closed context resolution. Controllers with their own role/resource logic, no-tenant Admin exceptions, alternative food-order transitions and public booking/document/guest capability gaps still require approved action-by-action remediation.
- Public/unclassified does not mean automatically insecure: login, public content and signed provider/guest callbacks need intentional classification. Conversely, metadata cannot prove resource ownership.
- The inventory is MVC action metadata, not a launched route table. Conventional route templates and root alias, health and SignalR mappings are documented separately. No public inventory endpoint was added.
- Existing role/Permission claim behavior on old Dining policies is unchanged; its full scoped migration remains pending.
- Current protected identity claims and cookies/bearer formats, login redirects, roles and dashboard markup remain unchanged.

## Focused verification

Inspected test fixtures before selection. Only `RbacFoundationTests` and existing `HotelRoleAccessTests` were selected; no SQLite/SQL provider, DbContext, seeder or application host is instantiated by these tests.

1. Cached-package restore: succeeded; no dependency versions or project files changed. Initial sandbox read access to NuGet configuration failed; the same cached-only restore succeeded with approved tool access.
2. Focused Release test run: **89 passed, 0 failed, 0 skipped**.
3. After the final inventory formatting/classification checks: **1 passed, 0 failed, 0 skipped** for the metadata-inventory test.
4. Referenced backend and test project Release compilation succeeded as part of those test commands; no separate full build or full test suite ran.

Coverage: all twenty names; aliases/idempotence; role combinations and cross-property separation; organization/platform grants; explicit permission grants; forged claims; missing/inactive/inconsistent facts; stale selection; source failure/revocation; setup-only configuration; MVC/API handlers and missing resources; existing forbid/role contracts; real MVC discovery without host startup.

Generated artifacts remain under bin/obj, including `SharannOS.Tests/bin/Release/net8.0/RbacRoutePermissionInventory.json`. The test infrastructure emits an existing VSTEST_ARTIFACTS_DIRECTORY/Test SDK compatibility notice; no dependency upgrade was attempted.

## Decisions and limitations

Approval is still needed for Owner privilege reduction, Accounts/Finance consolidation, new department/channel rights, persistent property-specific roles, delegation hierarchy and future endpoint/UI migration. Bootstrap/unassigned accounts must receive legitimate scope through a separately approved process; this foundation intentionally no longer fabricates access for them.

Live EF queries, account/session behavior, browser rendering, SQL constraints/transactions and application startup were not verified. Existing automatic startup database initialization remains unchanged: do not launch based on these unit results.

No original/ or V1 access, Git operation, database connection, migrations, seeders, model/schema/database-configuration change or UI edit occurred.

## Changed source/documentation files

Modified:
- Program.cs
- Domain/Security/HotelPermissions.cs
- Application/Identity/HotelRoleClaimsTransformation.cs
- Application/Tenancy/TenantContext.cs
- Controllers/Api/PropertyApiControllerBase.cs

Added:
- Domain/Security/HotelRoles.cs
- Domain/Security/HotelRolePermissions.cs
- Application/Authorization/HotelAuthorizationContracts.cs
- Application/Authorization/HotelPermissionEvaluator.cs
- Application/Authorization/LegacyHotelAuthorizationSource.cs
- Application/Authorization/HotelPermissionHandler.cs
- Application/Authorization/HotelTenantScopeRules.cs
- Application/Authorization/HotelScopeFailure.cs
- Application/Authorization/HotelRoutePermissionInventory.cs
- SharannOS.Tests/RbacFoundationTests.cs
- docs/RBAC_FOUNDATION.md
- docs/RBAC_ROUTE_ACTION_INVENTORY.md

These 17 source/documentation paths exclude generated restore/build/test files under bin/obj.


## Phase 2A scoped endpoint migration — 12 December 2026

This section supersedes the historical Phase 1 coverage and pending-migration statements above. All 20 role identifiers/aliases, existing route names, DTO fields, successful response shapes and dashboard markup remain. Confirmation adds an optional token query parameter; staff recovery adds two POST actions.

- Scoped action filters resolve actual property/organization facts on the server before action effects. Food order/item and staff document operations must match the selected property; guest requests reconcile stay/room/guest organization facts. Global platform administration requires live Platform.Manage. Property setup uses the evaluator instead of unscoped Admin exceptions. Staff onboarding remains available in setup resources with configuration authority, without enabling operational bookings.
- ClientAdmin staff writes, AdminAuth alternate writes and PropertySetup.AssignStaff share delegation guards. Compare the union of existing and requested capabilities against the actor's strictly greater capability set; equal aliases, superior/incomparable targets and platform-role delegation are denied. Existing assignment allowlists remain. Global Identity changes require authority over all target memberships, including inactive records; membership-only changes remain local. Self profile-only editing is preserved; self role/membership/administrative credential changes are denied. Actor/target facts and memberships are reread; no client claims become grants.
- Form and JSON food transitions share the same old policy check and new scoped decision. Delivery requires Dining.Order.Deliver in both. Billing retains the existing role gate plus scoped delivery/finance capability. Guest-request fulfillment now passes the resolved property into the service. Staff QR issuance/rotation and guest-request operations have scoped guards; laundry/spa revalidate the current room/key and venue ordering revalidates table QR state. Public QR/service routes remain public capabilities.
- Anonymous booking confirmation requires a cryptographically protected, booking/document/property-specific capability, or a bounded existing random document link. Recheck current persisted DocumentArtifact.SecureToken and IsVoided on each request. New capabilities last **24 hours**, without guest-view sliding renewal. Recent legacy GUID links expire 24 hours after original GeneratedAt; older links need scoped staff reissue. No new storage/schema: existing document nonce and void state provide revocation. Raw IDs/phone/email never confer ownership.
- POST /Booking/ReissueConfirmation and /Booking/RevokeConfirmation require legacy Admin/Manager/FrontDesk, antiforgery and scoped Reservations.Manage on the actual booking. Reissue needs a live existing document; missing/voided documents are not silently regenerated. Revocation rotates all matching confirmation nonces and saves its audit record together; reissue audits before returning a link. No token is written to audit logs. Stored booking/hold binding plus protected TempData establish the original checkout browser's proof, including payment return. Automation emits protected booking-document links. Existing non-booking document links are outside this migration.
- Confirmation and booking-document responses use no-store/no-referrer. Existing confirmation view/model link field carries the protected envelope, without a view change.

Verification: final focused Release run selected RbacEndpointMigrationTests, BookingCapabilityTests, RbacFoundationTests and HotelRoleAccessTests: **142 passed, 0 failed, 0 skipped**. Referenced Release compilation succeeded; no separate build or full suite. Existing Test SDK artifact-directory notice remains. Tests use controlled sources/resolvers, pure delegation/capability rules and ephemeral test-only cryptographic keys. No application host, database provider, migration or seeder is initialized.

Limits: EF translation, persistence/transaction behavior, real cookies/payment returns, browser flows and restarts with the actual persistent Data Protection key ring are unverified. Production must preserve/share its existing Data Protection keys across restarts/hosts. Authorization can be revoked after the preflight check while a request is in flight; role writes retain existing multi-step Identity transaction behavior. The existing durable QR default signing-key fallback and v2 transient QR rotation semantics remain separate security gaps; no signing configuration or printed-QR migration was changed. Guest/public non-booking document access and unrelated controllers are not claimed fully secured. No database, schema/model, configuration, UI, original/, V1 or Git operations occurred.

Phase 2A changed source/documentation paths (24; generated bin/obj excluded):
- `Application/Authorization/HotelScopedEndpointAttribute.cs`
- `Application/Authorization/LegacyHotelEndpointScopeResolver.cs`
- `Application/Authorization/HotelStaffDelegation.cs`
- `Application/Authorization/HotelBookingCapabilityCodec.cs`
- `Application/Authorization/HotelGuestRoomCapabilityRules.cs`
- `Application/Authorization/HotelPermissionHandler.cs`
- `Application/Authorization/HotelPermissionEvaluator.cs`
- `Application/Authorization/HotelRoutePermissionInventory.cs`
- `Domain/Security/HotelPermissions.cs`
- `Application/Automation/Documents/DocumentService.cs`
- `Application/Automation/Engine/AutomationEngine.cs`
- `Controllers/AdminAuthController.cs`
- `Controllers/AutomationController.cs`
- `Controllers/BookingController.cs`
- `Controllers/ClientAdminController.cs`
- `Controllers/FoodOrdersController.cs`
- `Controllers/GuestPortalController.cs`
- `Controllers/GuestServicesController.cs`
- `Controllers/PropertySetupController.cs`
- `Controllers/SharannOSSuperAdminController.cs`
- `SharannOS.Tests/RbacEndpointMigrationTests.cs`
- `SharannOS.Tests/BookingCapabilityTests.cs`
- `docs/RBAC_FOUNDATION.md`
- `docs/RBAC_ROUTE_ACTION_INVENTORY.md`

## Phase 2B — approved remaining implementation (12 December 2026)

The owner explicitly approved all 18 recommended defaults. **All 18 are implemented; no operation policy remains pending.** This section supersedes earlier pending-policy reports. Phase 3 has not started. Source implementation does not imply SQL/browser/deployment/Cashfree acceptance.

### Approved operation mappings

All operations require active, consistent organization/property membership and server-resolved ownership. Existing cumulative role gates, all 20 role identifiers and aliases remain. New operation permissions cannot be granted through dormant Identity permission claims outside these approved role defaults. No numeric limits, second-approval thresholds or new financial business rules were invented.

| Action | Permission | Default roles |
|---|---|---|
| Finance.RecordPayment | Finance.Payment.Record | Admin, Manager, FrontDesk, Accounts, Finance |
| Finance.VoidCharge | Finance.Charge.Void | Admin, Manager |
| Finance.ApplyDiscount | Finance.Discount.Apply | Admin, Manager |
| Finance.PrintInvoice | Finance.Invoice.Reprint (GET); Finance.Invoice.Issue (POST) | Admin, Manager, FrontDesk, Accounts, Finance |
| ReservationAmendmentFinance.StartRefund | Reservations.Amendment.Refund.Start | Admin, Manager |
| ReservationAmendmentFinance.CheckRefund | Reservations.Amendment.Refund.Review | Admin, Manager, Accounts, Finance |
| ReservationAmendmentFinance.ApplyNoBalanceChange | Reservations.Amendment.Apply | Admin, Manager |
| ReservationAmendmentFinance.Decline | Reservations.Amendment.Decline | Admin, Manager |
| BreakfastRoster.SeatIncluded | Dining.Breakfast.SeatIncluded | Admin, Manager, FnbService, FrontDesk |
| BreakfastRoster.OverrideComplimentary | Dining.Breakfast.Complimentary | Admin, Manager |
| BreakfastRoster.UpdateSettings | Dining.Breakfast.Configure | Admin, Manager |
| Minibar.PostCharge | Minibar.Charge.Post | Admin, Manager, FrontDesk |
| OperationalAttention.Acknowledge | Attention.Acknowledge | All existing staff roles except User, with department visibility/responsibility checks |
| OperationalAttention.Escalate | Attention.Escalate | All existing staff roles except User, with department visibility/responsibility checks |
| OperationalAttention.Resolve | Attention.Resolve | All existing staff roles except User, with department visibility/responsibility checks |
| Spa.RecoverFolioPosting | Spa.Folio.Post | Admin, Manager |
| Transport.BillTransportToFolio | Transport.Folio.Post | Admin, Manager, FrontDesk |
| Transport.BillValetToFolio | Valet.Folio.Post | Admin, Manager, FrontDesk |

Finance can review amendment refunds but has no default amendment-application, initiation or decline authority. CheckRefund checks Reservations.Amendment.Apply independently before applying a booking change. StartRefund is restricted to Admin/Manager. Invoice GET is read-only and requires the reprint permission; POST requires issuance permission plus antiforgery. Breakfast complimentary approval records the actual authenticated actor rather than submitted authorizer text. Department access checks remain mandatory for attention mutations.

### Configured capability lifecycles (no lifetime defaults)

- Non-booking documents: configure positive integer seconds at **Security:Documents:LifetimeSeconds:<DocumentType>** for every enabled document type. Missing, invalid or nonpositive settings deny public access/issuance. New links use protected, document/type/property/nonce-bound expiry. Legacy random links are limited by GeneratedAt plus the configured lifetime. Opening never renews a token.
- Controlled routes: POST **/Automation/ReissueDocumentAccess?id=...** and **/Automation/RevokeDocumentAccess?id=...**, with antiforgery, live scope and Documents.Capability.Reissue/Revoke (Admin/Manager). Existing persisted SecureToken is rotated; no schema change. Reissue only returns a new protected link after save. Booking documents retain their existing dedicated capability and staff reissue/revoke routes.
- Checkout requires **Security:Checkout:LifetimeSeconds** and a positive **Security:Checkout:RevocationVersion**. No values were supplied. Optional **Security:Checkout:RevokedIntentIds:<intentId>=true** revokes a specific intent's browser access. Incrementing the shared version revokes older access tokens.
- Checkout cookies bind the server-issued intent, hold, property, original creation time, fixed expiry, configured version and browser-session secret. Pay, RetryPayment, PaymentReturn and alternate started-payment redirects enforce access. Retrying/reissuing cannot extend the original configured access lifetime.
- Browser access expiry/revocation does not cancel/release holds or change payment status. Capture verification, late settlement, serializable settlement and durable deduplication remain separate and unchanged. No payment provider behavior was invented.
- These controls require shared configuration and the existing durable/shared Data Protection ring across hosts/restarts. No key, environment value or deployment configuration was created.
- Previous QR hardening remains: missing/default/weak keys rejected; new cards carry authenticated stable expiry; old signature-only cards need reprinting. External random-key provisioning/rotation and printed-card replacement remain deployment work.
- Cashfree timestamp/body signature verification and durable inbox/capture protections are retained. **Freshness enforcement remains explicitly blocked pending provider timestamp/retry semantics; no tolerance was invented.**

### Verification and acceptance

Focused Release run: 244 passed, 0 failed, 0 skipped. After alternate checkout/actor-display refinements and a fake-HTTP idempotency test, 112 relevant tests passed, 0 failed, 0 skipped. Final narrow signature/idempotency run: 3 passed, 0 failed, 0 skipped; the test-only nullable warning was corrected and did not recur. These selections overlap and must not be summed. Referenced Release compilation succeeded using cached dependencies. No standalone/full-suite build, database, provider fixture, host, browser or live HTTP request ran.

Tests cover all 18 plans against all 20 roles, explicit-claim denial outside approved defaults, cross-property/organization denial, inactive actors, existing department/ownership/alternate-path guards, invoice read/write distinction, configured document expiry/reissue/nonce revocation, checkout binding/expiry/config revocation and unchanged QR/booking capability behavior. Fake HTTP verifies stable provider idempotency headers, not database deduplication or real provider semantics. Real SQL transactions/concurrency, live Identity rows, cookie/antiforgery behavior and browser flows remain unverified. Existing Test SDK artifact-directory notice remains.

Current inventory: **339 descriptors = 277 ScopedActionFilter + 10 LegacyRoleOnly + 4 OtherAuthorization + 43 PublicUnclassified + 5 AnonymousOverride; zero ScopedPolicyPending.** The two additional descriptors are controlled document-access reissue/revoke, not new business workflows. All 48 public/anonymous entries retain documented intent.

**Phase 2B acceptance remains pending deployment configuration, SQL/browser verification and the explicitly blocked Cashfree freshness policy. Approved operation mappings are not an outstanding approval item.** No database/schema/migration/seeder/startup/Git/original/V1 operations occurred.

### Historical files changed in the earlier coordinated pass (37)

Generated bin/obj/test artifacts excluded. No model/schema/configuration/project/UI files changed.
- `Application/Authorization/HotelOwnedResources.cs`
- `Application/Authorization/HotelRemainingAuthorization.cs`
- `Application/Authorization/HotelRemainingResourceGuard.cs`
- `Application/Authorization/HotelGuestSelection.cs`
- `Application/Authorization/HotelModifierRules.cs`
- `Application/Authorization/HotelPermissionHandler.cs`
- `Application/Authorization/LegacyHotelAuthorizationSource.cs`
- `Application/Authorization/HotelRoutePermissionInventory.cs`
- `Application/Authorization/HotelGuestRoomCapabilityRules.cs`
- `Application/Laundry/LaundryService.cs`
- `Application/Wellness/SpaService.cs`
- `Controllers/AccountsController.cs`
- `Controllers/AutomationController.cs`
- `Controllers/BreakfastRosterController.cs`
- `Controllers/DashboardController.cs`
- `Controllers/FinanceController.cs`
- `Controllers/FoodMenuController.cs`
- `Controllers/HousekeepingController.cs`
- `Controllers/LaundryController.cs`
- `Controllers/ManagementController.cs`
- `Controllers/MinibarController.cs`
- `Controllers/NotificationsController.cs`
- `Controllers/OperationalAttentionController.cs`
- `Controllers/ProfileController.cs`
- `Controllers/PropertyBookingEnhancementsController.cs`
- `Controllers/ReservationAmendmentFinanceController.cs`
- `Controllers/ServiceCatalogController.cs`
- `Controllers/SpaController.cs`
- `Controllers/TransportController.cs`
- `Controllers/AdminAuthController.cs`
- `Controllers/GuestController.cs`
- `Controllers/GuestPortalController.cs`
- `Controllers/Api/LaundryApiController.cs`
- `SharannOS.Tests/RemainingRbacTests.cs`
- `SharannOS.Tests/RbacFoundationTests.cs`
- `docs/RBAC_FOUNDATION.md`
- `docs/RBAC_ROUTE_ACTION_INVENTORY.md`

No database connections, migrations, seeders, database initialization, application startup, Git operations, UI redesign, original/ or SharannOS.V1 access/changes occurred. Stop at the listed approval boundary; Phase 3 is not authorized.
