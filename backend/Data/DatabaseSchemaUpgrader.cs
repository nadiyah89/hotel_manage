using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Data;

/// <summary>
/// Authoritative non-destructive database schema upgrader.
/// Ensures all Phase 1 and Phase 2 operational, financial, and audit tables/columns exist
/// on both fresh and pre-existing SQLite databases without data loss.
/// </summary>
public static class DatabaseSchemaUpgrader
{
    public static async Task UpgradeSchemaAsync(ApplicationDbContext db, ILogger? logger = null)
    {
        var hasApplicationTables = await HasApplicationTablesAsync(db);
        var hasMigrationHistory = await HasMigrationHistoryAsync(db);

        if (db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) != true)
        {
            if (!hasApplicationTables)
            {
                await db.Database.MigrateAsync();
                await EnsureCurrentSqlServerModelTablesAsync(db, logger);
                await EnsureBookingSourceSqlServerAsync(db);
                await EnsureTransportPropertySqlServerAsync(db);
                await EnsureOccasionPropertySqlServerAsync(db);
                await EnsureMicePropertySqlServerAsync(db);
                await EnsureBanquetPropertySqlServerAsync(db);
                await EnsureEventAccountPropertySqlServerAsync(db);
                logger?.LogInformation("[SharannOS Schema] Empty {Provider} database initialized using EF Core migrations and current model schema.", db.Database.ProviderName);
                return;
            }

            await EnsureCurrentSqlServerModelTablesAsync(db, logger);
            await EnsureBookingSourceSqlServerAsync(db);
            await EnsureTransportPropertySqlServerAsync(db);
            await EnsureOccasionPropertySqlServerAsync(db);
            await EnsureMicePropertySqlServerAsync(db);
            await EnsureBanquetPropertySqlServerAsync(db);
            await EnsureEventAccountPropertySqlServerAsync(db);
            logger?.LogInformation("[SharannOS Schema] Existing {Provider} database validated with additive non-destructive schema upgrader.", db.Database.ProviderName);
            return;
        }

        if (!hasApplicationTables)
        {
            await db.Database.MigrateAsync();
            await EnsureCurrentSqliteModelTablesAsync(db, logger);
            logger?.LogInformation("[SharannOS Schema] Empty SQLite database initialized using EF Core migrations.");
        }
        else if (!hasMigrationHistory)
        {
            logger?.LogWarning("[SharannOS Schema] Existing SQLite database has application tables but no EF migration history; skipping migration replay and applying only additive idempotent upgrades.");
        }
        else
        {
            await db.Database.MigrateAsync();
            logger?.LogInformation("[SharannOS Schema] SQLite migrations verified/applied.");
        }

        // Ensure Phase 1 and Phase 2 tables exist even if the DB file was created previously
        var tableDdl = new[]
        {
            @"CREATE TABLE IF NOT EXISTS ""ReservationAmendmentRequests"" (
                ""Id"" TEXT NOT NULL PRIMARY KEY,
                ""PropertyId"" INTEGER NOT NULL,
                ""BookingId"" INTEGER NOT NULL,
                ""CaptureId"" INTEGER NOT NULL,
                ""OriginalQuoteJson"" TEXT NOT NULL,
                ""ProposedQuoteJson"" TEXT NOT NULL,
                ""OriginalTotal"" TEXT NOT NULL,
                ""ProposedTotal"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL,
                ""RequestedBy"" TEXT NOT NULL,
                ""RequestedAtUtc"" TEXT NOT NULL,
                ""ReviewNote"" TEXT NOT NULL,
                ""ReviewedBy"" TEXT NOT NULL,
                ""ReviewedAtUtc"" TEXT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationAmendmentRequests_PropertyId_Status_RequestedAtUtc"" ON ""ReservationAmendmentRequests"" (""PropertyId"", ""Status"", ""RequestedAtUtc"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationAmendmentRequests_BookingId_Status"" ON ""ReservationAmendmentRequests"" (""BookingId"", ""Status"");",
            @"CREATE TABLE IF NOT EXISTS ""ReservationPaymentIntents"" (
                ""Id"" TEXT NOT NULL PRIMARY KEY,
                ""InventoryHoldId"" TEXT NOT NULL,
                ""PropertyId"" INTEGER NOT NULL,
                ""ProviderOrderId"" TEXT NOT NULL,
                ""ProviderAccountId"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL,
                ""Currency"" TEXT NOT NULL,
                ""SubmissionJson"" TEXT NOT NULL,
                ""PaymentSessionId"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL,
                ""GuestBookingId"" INTEGER NULL,
                ""CreatedAtUtc"" TEXT NOT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ReservationPaymentIntents_InventoryHoldId"" ON ""ReservationPaymentIntents"" (""InventoryHoldId"");",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ReservationPaymentIntents_ProviderOrderId"" ON ""ReservationPaymentIntents"" (""ProviderOrderId"");",
            @"CREATE TABLE IF NOT EXISTS ""ReservationPaymentCaptures"" (
                ""Id"" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                ""PaymentIntentId"" TEXT NOT NULL,
                ""ProviderPaymentId"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL,
                ""Currency"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL,
                ""GuestBookingId"" INTEGER NULL,
                ""ReviewReason"" TEXT NOT NULL,
                ""CapturedAtUtc"" TEXT NOT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ReservationPaymentCaptures_ProviderPaymentId"" ON ""ReservationPaymentCaptures"" (""ProviderPaymentId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationPaymentCaptures_PaymentIntentId"" ON ""ReservationPaymentCaptures"" (""PaymentIntentId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationPaymentCaptures_GuestBookingId"" ON ""ReservationPaymentCaptures"" (""GuestBookingId"");",
            @"CREATE TABLE IF NOT EXISTS ""ReservationRefunds"" (
                ""Id"" TEXT NOT NULL PRIMARY KEY,
                ""CaptureId"" INTEGER NOT NULL,
                ""PropertyId"" INTEGER NOT NULL,
                ""ProviderOrderId"" TEXT NOT NULL,
                ""ProviderRefundId"" TEXT NOT NULL,
                ""ProviderRefundReference"" TEXT NOT NULL,
                ""RefundArn"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL,
                ""Currency"" TEXT NOT NULL,
                ""Reason"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL,
                ""ReviewReason"" TEXT NOT NULL,
                ""RequestedBy"" TEXT NOT NULL,
                ""RequestedAtUtc"" TEXT NOT NULL,
                ""LastCheckedAtUtc"" TEXT NULL,
                ""CompletedAtUtc"" TEXT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_ReservationRefunds_ProviderRefundId"" ON ""ReservationRefunds"" (""ProviderRefundId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationRefunds_CaptureId_Status"" ON ""ReservationRefunds"" (""CaptureId"", ""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ReservationRefunds_PropertyId_CompletedAtUtc"" ON ""ReservationRefunds"" (""PropertyId"", ""CompletedAtUtc"");",
            @"CREATE TABLE IF NOT EXISTS ""PaymentWebhookInbox"" (
                ""Id"" TEXT NOT NULL PRIMARY KEY,
                ""Provider"" TEXT NOT NULL,
                ""OrderId"" TEXT NOT NULL,
                ""PaymentReference"" TEXT NOT NULL,
                ""PaymentStatus"" TEXT NOT NULL,
                ""RawBody"" TEXT NOT NULL,
                ""WebhookTimestamp"" TEXT NOT NULL,
                ""ProcessingStatus"" TEXT NOT NULL,
                ""ReceivedAtUtc"" TEXT NOT NULL,
                ""ProcessedAtUtc"" TEXT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_PaymentWebhookInbox_Provider_OrderId_ReceivedAtUtc"" ON ""PaymentWebhookInbox"" (""Provider"", ""OrderId"", ""ReceivedAtUtc"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_PaymentWebhookInbox_ProcessingStatus_ReceivedAtUtc"" ON ""PaymentWebhookInbox"" (""ProcessingStatus"", ""ReceivedAtUtc"");",
            @"CREATE TABLE IF NOT EXISTS ""InventoryHolds"" (
                ""Id"" TEXT NOT NULL PRIMARY KEY,
                ""PropertyId"" INTEGER NOT NULL,
                ""RoomCategoryId"" INTEGER NOT NULL,
                ""CheckInDate"" TEXT NOT NULL,
                ""CheckOutDate"" TEXT NOT NULL,
                ""QuotedTotal"" TEXT NOT NULL,
                ""QuoteSnapshotJson"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL,
                ""CreatedAtUtc"" TEXT NOT NULL,
                ""ExpiresAtUtc"" TEXT NOT NULL,
                ""GuestBookingId"" INTEGER NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_InventoryHolds_PropertyId_RoomCategoryId_Status_ExpiresAtUtc"" ON ""InventoryHolds"" (""PropertyId"", ""RoomCategoryId"", ""Status"", ""ExpiresAtUtc"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_InventoryHolds_GuestBookingId"" ON ""InventoryHolds"" (""GuestBookingId"");",
            @"CREATE TABLE IF NOT EXISTS ""RoomOperations"" (
                ""RoomId"" INTEGER NOT NULL CONSTRAINT ""PK_RoomOperations"" PRIMARY KEY,
                ""CleaningStatus"" TEXT NOT NULL DEFAULT 'Uninspected',
                ""AssignedTo"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""UpdatedAt"" TEXT NOT NULL,
                ""UpdatedBy"" TEXT NOT NULL DEFAULT '',
                CONSTRAINT ""FK_RoomOperations_Room_RoomId"" FOREIGN KEY (""RoomId"") REFERENCES ""Room"" (""ID"") ON DELETE RESTRICT
            );",

            @"CREATE TABLE IF NOT EXISTS ""StayPayments"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_StayPayments"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NOT NULL,
                ""FolioId"" INTEGER NULL,
                ""Amount"" TEXT NOT NULL,
                ""Method"" TEXT NOT NULL DEFAULT 'Cash',
                ""Reference"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Settled',
                ""IdempotencyKey"" TEXT NULL,
                ""Notes"" TEXT NULL,
                ""RecordedBy"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""SettledAt"" TEXT NULL,
                CONSTRAINT ""FK_StayPayments_CheckIns_CheckInId"" FOREIGN KEY (""CheckInId"") REFERENCES ""CheckIns"" (""Id"") ON DELETE RESTRICT
            );",

            @"CREATE TABLE IF NOT EXISTS ""StayDepartures"" (
                ""CheckInId"" INTEGER NOT NULL CONSTRAINT ""PK_StayDepartures"" PRIMARY KEY,
                ""DepartedAt"" TEXT NOT NULL,
                ""RecordedBy"" TEXT NOT NULL DEFAULT '',
                CONSTRAINT ""FK_StayDepartures_CheckIns_CheckInId"" FOREIGN KEY (""CheckInId"") REFERENCES ""CheckIns"" (""Id"") ON DELETE RESTRICT
            );",

            @"CREATE TABLE IF NOT EXISTS ""Folios"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Folios"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NOT NULL,
                ""BookingId"" INTEGER NULL,
                ""GuestName"" TEXT NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""OpenedAt"" TEXT NOT NULL,
                ""ClosedAt"" TEXT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'System',
                ""Currency"" TEXT NOT NULL DEFAULT 'INR',
                ""AdvancePaid"" TEXT NOT NULL DEFAULT '0',
                ""ConcurrencyToken"" TEXT NOT NULL DEFAULT '',
                CONSTRAINT ""FK_Folios_CheckIns_CheckInId"" FOREIGN KEY (""CheckInId"") REFERENCES ""CheckIns"" (""Id"") ON DELETE RESTRICT
            );",

            @"CREATE INDEX IF NOT EXISTS ""IX_Folios_CheckInId"" ON ""Folios"" (""CheckInId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_Folios_Status"" ON ""Folios"" (""Status"");",

            @"CREATE TABLE IF NOT EXISTS ""FolioItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_FolioItems"" PRIMARY KEY AUTOINCREMENT,
                ""FolioId"" INTEGER NOT NULL,
                ""Type"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL,
                ""Quantity"" INTEGER NOT NULL DEFAULT 1,
                ""UnitPrice"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""DiscountAmount"" TEXT NOT NULL,
                ""NetAmount"" TEXT NOT NULL,
                ""SourceType"" TEXT NOT NULL DEFAULT 'Manual',
                ""SourceId"" TEXT NOT NULL DEFAULT '',
                ""IdempotencyKey"" TEXT NULL,
                ""PostedAt"" TEXT NOT NULL,
                ""PostedBy"" TEXT NOT NULL DEFAULT 'System',
                ""IsVoided"" INTEGER NOT NULL DEFAULT 0,
                ""VoidReason"" TEXT NULL,
                ""VoidedAt"" TEXT NULL,
                ""VoidedBy"" TEXT NULL,
                CONSTRAINT ""FK_FolioItems_Folios_FolioId"" FOREIGN KEY (""FolioId"") REFERENCES ""Folios"" (""Id"") ON DELETE CASCADE
            );",

            @"CREATE INDEX IF NOT EXISTS ""IX_FolioItems_FolioId"" ON ""FolioItems"" (""FolioId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_FolioItems_Source"" ON ""FolioItems"" (""SourceType"", ""SourceId"");",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_FolioItems_UniqueSource"" ON ""FolioItems"" (""FolioId"", ""SourceType"", ""SourceId"") WHERE ""IsVoided"" = 0 AND ""SourceType"" != 'Manual' AND ""SourceId"" != '';",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_FolioItems_UniqueIdempotency"" ON ""FolioItems"" (""FolioId"", ""IdempotencyKey"") WHERE ""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != '';",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_StayPayments_GatewayRef"" ON ""StayPayments"" (""CheckInId"", ""Method"", ""Reference"") WHERE ""Method"" != 'Cash' AND ""Reference"" != '' AND ""Status"" != 'Voided' AND ""Status"" != 'Refunded';",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_StayPayments_UniqueIdempotency"" ON ""StayPayments"" (""CheckInId"", ""IdempotencyKey"") WHERE ""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != '';",

            @"CREATE TABLE IF NOT EXISTS ""Invoices"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Invoices"" PRIMARY KEY AUTOINCREMENT,
                ""InvoiceNumber"" TEXT NOT NULL,
                ""FolioId"" INTEGER NOT NULL,
                ""CheckInId"" INTEGER NOT NULL,
                ""GuestName"" TEXT NOT NULL,
                ""GuestTaxId"" TEXT NOT NULL DEFAULT '',
                ""BillingAddress"" TEXT NOT NULL DEFAULT '',
                ""StayArrivalDate"" TEXT NOT NULL,
                ""StayDepartureDate"" TEXT NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""SubTotal"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""DiscountAmount"" TEXT NOT NULL,
                ""GrandTotal"" TEXT NOT NULL,
                ""PaidAmount"" TEXT NOT NULL,
                ""BalanceDue"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Issued',
                ""IssuedAt"" TEXT NOT NULL,
                ""IssuedBy"" TEXT NOT NULL DEFAULT 'Staff',
                CONSTRAINT ""FK_Invoices_Folios_FolioId"" FOREIGN KEY (""FolioId"") REFERENCES ""Folios"" (""Id"") ON DELETE RESTRICT
            );",

            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Invoices_InvoiceNumber"" ON ""Invoices"" (""InvoiceNumber"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_Invoices_FolioId"" ON ""Invoices"" (""FolioId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_Invoices_CheckInId"" ON ""Invoices"" (""CheckInId"");",

            @"CREATE TABLE IF NOT EXISTS ""InvoiceItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_InvoiceItems"" PRIMARY KEY AUTOINCREMENT,
                ""InvoiceId"" INTEGER NOT NULL,
                ""Type"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL,
                ""Quantity"" INTEGER NOT NULL DEFAULT 1,
                ""UnitPrice"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""DiscountAmount"" TEXT NOT NULL,
                ""NetAmount"" TEXT NOT NULL,
                CONSTRAINT ""FK_InvoiceItems_Invoices_InvoiceId"" FOREIGN KEY (""InvoiceId"") REFERENCES ""Invoices"" (""Id"") ON DELETE CASCADE
            );",

            @"CREATE INDEX IF NOT EXISTS ""IX_InvoiceItems_InvoiceId"" ON ""InvoiceItems"" (""InvoiceId"");",

            @"CREATE TABLE IF NOT EXISTS ""HousekeepingTasks"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_HousekeepingTasks"" PRIMARY KEY AUTOINCREMENT,
                ""RoomId"" INTEGER NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""TaskType"" TEXT NOT NULL DEFAULT 'CheckOutCleaning',
                ""Priority"" TEXT NOT NULL DEFAULT 'Normal',
                ""Status"" TEXT NOT NULL DEFAULT 'Pending',
                ""AssignedTo"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""StartedAt"" TEXT NULL,
                ""CompletedAt"" TEXT NULL,
                ""InspectedAt"" TEXT NULL,
                ""InspectedBy"" TEXT NULL,
                ""InspectionPassed"" INTEGER NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'System',
                CONSTRAINT ""FK_HousekeepingTasks_Room_RoomId"" FOREIGN KEY (""RoomId"") REFERENCES ""Room"" (""ID"") ON DELETE RESTRICT
            );",

            @"CREATE INDEX IF NOT EXISTS ""IX_HousekeepingTasks_RoomId"" ON ""HousekeepingTasks"" (""RoomId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_HousekeepingTasks_Status"" ON ""HousekeepingTasks"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_HousekeepingTasks_Priority"" ON ""HousekeepingTasks"" (""Priority"");",

            @"CREATE TABLE IF NOT EXISTS ""MaintenanceRoomBlocks"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MaintenanceRoomBlocks"" PRIMARY KEY AUTOINCREMENT,
                ""HousekeepingTaskId"" INTEGER NOT NULL,
                ""PropertyId"" INTEGER NOT NULL,
                ""RoomId"" INTEGER NOT NULL,
                ""StartDate"" TEXT NOT NULL,
                ""EndDate"" TEXT NOT NULL,
                ""ApprovedAtUtc"" TEXT NULL,
                ""ReleasedAtUtc"" TEXT NULL,
                ""ApprovedBy"" TEXT NULL,
                ""ReleasedBy"" TEXT NULL,
                CONSTRAINT ""FK_MaintenanceRoomBlocks_HousekeepingTasks_HousekeepingTaskId"" FOREIGN KEY (""HousekeepingTaskId"") REFERENCES ""HousekeepingTasks"" (""Id"") ON DELETE RESTRICT,
                CONSTRAINT ""FK_MaintenanceRoomBlocks_Room_RoomId"" FOREIGN KEY (""RoomId"") REFERENCES ""Room"" (""ID"") ON DELETE RESTRICT
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_MaintenanceRoomBlocks_HousekeepingTaskId"" ON ""MaintenanceRoomBlocks"" (""HousekeepingTaskId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_MaintenanceRoomBlocks_PropertyId_RoomId_StartDate_EndDate"" ON ""MaintenanceRoomBlocks"" (""PropertyId"", ""RoomId"", ""StartDate"", ""EndDate"");",

            @"CREATE TABLE IF NOT EXISTS ""HotelAuditLogs"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_HotelAuditLogs"" PRIMARY KEY AUTOINCREMENT,
                ""EntityName"" TEXT NOT NULL,
                ""EntityId"" TEXT NOT NULL,
                ""Action"" TEXT NOT NULL,
                ""Actor"" TEXT NOT NULL,
                ""Timestamp"" TEXT NOT NULL,
                ""DetailsJson"" TEXT NOT NULL DEFAULT '{{}}',
                ""IpAddress"" TEXT NULL,
                ""Channel"" TEXT NOT NULL DEFAULT 'WebAdmin'
            );",

            @"CREATE INDEX IF NOT EXISTS ""IX_HotelAuditLogs_Entity"" ON ""HotelAuditLogs"" (""EntityName"", ""EntityId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_HotelAuditLogs_Timestamp"" ON ""HotelAuditLogs"" (""Timestamp"");",

            @"CREATE TABLE IF NOT EXISTS ""PropertyFeatureSettings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PropertyFeatureSettings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""PropertyName"" TEXT NOT NULL DEFAULT 'Sharann Luxury Palace & Resorts',
                ""EnablePmsCore"" INTEGER NOT NULL DEFAULT 1,
                ""EnableHousekeeping"" INTEGER NOT NULL DEFAULT 1,
                ""EnableFolioLedger"" INTEGER NOT NULL DEFAULT 1,
                ""EnableGuestCrm"" INTEGER NOT NULL DEFAULT 1,
                ""EnableGuestRequests"" INTEGER NOT NULL DEFAULT 1,
                ""EnableConcierge"" INTEGER NOT NULL DEFAULT 1,
                ""EnableBellDesk"" INTEGER NOT NULL DEFAULT 1,
                ""EnableLaundryService"" INTEGER NOT NULL DEFAULT 1,
                ""EnableMinibar"" INTEGER NOT NULL DEFAULT 1,
                ""EnableRoomService"" INTEGER NOT NULL DEFAULT 1,
                ""EnableRestaurantPos"" INTEGER NOT NULL DEFAULT 1,
                ""EnableTransportService"" INTEGER NOT NULL DEFAULT 1,
                ""EnableWakeUpCalls"" INTEGER NOT NULL DEFAULT 1,
                ""EnableLostAndFound"" INTEGER NOT NULL DEFAULT 1,
                ""EnableComplaintsAndRecovery"" INTEGER NOT NULL DEFAULT 1,
                ""EnableSpecialOccasions"" INTEGER NOT NULL DEFAULT 1,
                ""EnableValetParking"" INTEGER NOT NULL DEFAULT 0,
                ""EnableSpaModule"" INTEGER NOT NULL DEFAULT 0,
                ""EnableSalonModule"" INTEGER NOT NULL DEFAULT 0,
                ""EnableFitnessPool"" INTEGER NOT NULL DEFAULT 0,
                ""EnableBanquets"" INTEGER NOT NULL DEFAULT 0,
                ""EnableMiceModule"" INTEGER NOT NULL DEFAULT 0,
                ""EnableCorporateAccounts"" INTEGER NOT NULL DEFAULT 0,
                ""EnableExecutiveLounge"" INTEGER NOT NULL DEFAULT 0
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_PropertyFeatureSettings_PropertyId"" ON ""PropertyFeatureSettings"" (""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""PropertyServiceCatalogItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PropertyServiceCatalogItems"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL,
                ""Code"" TEXT NOT NULL,
                ""DisplayName"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""ServiceCategory"" TEXT NOT NULL DEFAULT 'Housekeeping',
                ""ResponsibleCapability"" TEXT NOT NULL DEFAULT 'Housekeeping',
                ""IsEnabled"" INTEGER NOT NULL DEFAULT 1,
                ""GuestPortalVisible"" INTEGER NOT NULL DEFAULT 1,
                ""SlaMinutes"" INTEGER NOT NULL DEFAULT 15,
                ""EscalationMinutes"" INTEGER NOT NULL DEFAULT 25,
                ""EscalationRole"" TEXT NOT NULL DEFAULT 'Manager',
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""IsChargeable"" INTEGER NOT NULL DEFAULT 0,
                ""BasePrice"" TEXT NULL,
                ""AvailabilityMode"" TEXT NOT NULL DEFAULT 'Always',
                ""OperatingHoursStart"" TEXT NULL,
                ""OperatingHoursEnd"" TEXT NULL,
                ""DependentFeatureFlag"" TEXT NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL,
                ""LastModifiedBy"" TEXT NOT NULL DEFAULT 'System'
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_PropertyServiceCatalogItems_PropertyId_Code"" ON ""PropertyServiceCatalogItems"" (""PropertyId"", ""Code"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_PropertyServiceCatalogItems_PropertyId"" ON ""PropertyServiceCatalogItems"" (""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""GuestProfiles"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_GuestProfiles"" PRIMARY KEY AUTOINCREMENT,
                ""TenantId"" INTEGER NOT NULL DEFAULT 1,
                ""FullName"" TEXT NOT NULL,
                ""MobileNo"" TEXT NOT NULL,
                ""Email"" TEXT NOT NULL DEFAULT '',
                ""Address"" TEXT NOT NULL DEFAULT '',
                ""City"" TEXT NOT NULL DEFAULT '',
                ""Country"" TEXT NOT NULL DEFAULT 'India',
                ""IdentificationType"" TEXT NOT NULL DEFAULT 'Aadhaar',
                ""IdentificationNumber"" TEXT NOT NULL DEFAULT '',
                ""VipTier"" TEXT NOT NULL DEFAULT 'Standard',
                ""TotalStaysCount"" INTEGER NOT NULL DEFAULT 0,
                ""TotalLifetimeSpend"" TEXT NOT NULL DEFAULT '0',
                ""LastStayDate"" TEXT NULL,
                ""Birthday"" TEXT NULL,
                ""Anniversary"" TEXT NULL,
                ""PreferredChannel"" TEXT NOT NULL DEFAULT 'WhatsApp',
                ""MarketingOptIn"" INTEGER NOT NULL DEFAULT 0,
                ""AccessibilityNeeds"" TEXT NOT NULL DEFAULT '',
                ""DietaryRequirements"" TEXT NOT NULL DEFAULT '',
                ""RoomPreferences"" TEXT NOT NULL DEFAULT '',
                ""InternalStaffNotes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_MobileNo"" ON ""GuestProfiles"" (""MobileNo"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_Email"" ON ""GuestProfiles"" (""Email"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_VipTier"" ON ""GuestProfiles"" (""VipTier"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_TenantId"" ON ""GuestProfiles"" (""TenantId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_Tenant_Mobile"" ON ""GuestProfiles"" (""TenantId"", ""MobileNo"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestProfiles_Tenant_Email"" ON ""GuestProfiles"" (""TenantId"", ""Email"");",

            @"CREATE TABLE IF NOT EXISTS ""GuestServiceRequests"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_GuestServiceRequests"" PRIMARY KEY AUTOINCREMENT,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""CheckInId"" INTEGER NULL,
                ""GuestProfileId"" INTEGER NULL,
                ""GuestName"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT 'Water',
                ""Department"" TEXT NOT NULL DEFAULT 'Housekeeping',
                ""Description"" TEXT NOT NULL,
                ""Priority"" TEXT NOT NULL DEFAULT 'Normal',
                ""Status"" TEXT NOT NULL DEFAULT 'New',
                ""AssignedTo"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""ResolutionDetails"" TEXT NOT NULL DEFAULT '',
                ""LinkedEntityType"" TEXT NOT NULL DEFAULT '',
                ""LinkedEntityId"" INTEGER NULL,
                ""TargetResolutionMinutes"" INTEGER NOT NULL DEFAULT 15,
                ""CreatedAt"" TEXT NOT NULL,
                ""DueAt"" TEXT NOT NULL,
                ""AcknowledgedAt"" TEXT NULL,
                ""AssignedAt"" TEXT NULL,
                ""StartedAt"" TEXT NULL,
                ""CompletedAt"" TEXT NULL,
                ""CancelledAt"" TEXT NULL,
                ""EscalationLevel"" INTEGER NOT NULL DEFAULT 0,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'Guest'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestServiceRequests_Status"" ON ""GuestServiceRequests"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestServiceRequests_Department"" ON ""GuestServiceRequests"" (""Department"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestServiceRequests_DueAt"" ON ""GuestServiceRequests"" (""DueAt"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestServiceRequests_RoomId"" ON ""GuestServiceRequests"" (""RoomId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestServiceRequests_LinkedEntity"" ON ""GuestServiceRequests"" (""LinkedEntityType"", ""LinkedEntityId"");",

            @"CREATE TABLE IF NOT EXISTS ""ConciergeRequests"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ConciergeRequests"" PRIMARY KEY AUTOINCREMENT,
                ""GuestServiceRequestId"" INTEGER NULL,
                ""StayId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT 'Restaurant',
                ""Description"" TEXT NOT NULL,
                ""ConciergeOwner"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""PartnerReference"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""ConfirmationDetails"" TEXT NOT NULL DEFAULT '',
                ""TargetDateTime"" TEXT NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""CancelledAt"" TEXT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'Guest'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_ConciergeRequests_Status"" ON ""ConciergeRequests"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_ConciergeRequests_GuestServiceRequestId"" ON ""ConciergeRequests"" (""GuestServiceRequestId"");",

            @"CREATE TABLE IF NOT EXISTS ""LuggageRecords"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_LuggageRecords"" PRIMARY KEY AUTOINCREMENT,
                ""GuestServiceRequestId"" INTEGER NULL,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""OperationType"" TEXT NOT NULL DEFAULT 'ArrivalDelivery',
                ""BagCount"" INTEGER NOT NULL DEFAULT 1,
                ""TagReference"" TEXT NOT NULL DEFAULT '',
                ""StorageLocation"" TEXT NOT NULL DEFAULT 'BellDeskCloset',
                ""Status"" TEXT NOT NULL DEFAULT 'CheckedIn',
                ""AssignedStaff"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'Staff'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_LuggageRecords_Status"" ON ""LuggageRecords"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_LuggageRecords_Tag"" ON ""LuggageRecords"" (""TagReference"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_LuggageRecords_GuestServiceRequestId"" ON ""LuggageRecords"" (""GuestServiceRequestId"");",

            @"CREATE TABLE IF NOT EXISTS ""LaundryOrders"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_LaundryOrders"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""ServiceType"" TEXT NOT NULL DEFAULT 'Regular',
                ""ItemCount"" INTEGER NOT NULL DEFAULT 1,
                ""ItemDetails"" TEXT NOT NULL DEFAULT '',
                ""Amount"" TEXT NOT NULL DEFAULT '0',
                ""TaxAmount"" TEXT NOT NULL DEFAULT '0',
                ""TotalAmount"" TEXT NOT NULL DEFAULT '0',
                ""Status"" TEXT NOT NULL DEFAULT 'PickupRequested',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""CollectedAt"" TEXT NULL,
                ""DeliveredAt"" TEXT NULL,
                ""ProcessedBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_LaundryOrders_Status"" ON ""LaundryOrders"" (""Status"");",

            @"CREATE TABLE IF NOT EXISTS ""MinibarConsumptions"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MinibarConsumptions"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NOT NULL,
                ""RoomId"" INTEGER NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""ItemName"" TEXT NOT NULL,
                ""Quantity"" INTEGER NOT NULL DEFAULT 1,
                ""UnitPrice"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL DEFAULT '0',
                ""TotalAmount"" TEXT NOT NULL,
                ""RecordedBy"" TEXT NOT NULL DEFAULT 'Attendant',
                ""PostedAt"" TEXT NOT NULL,
                ""FolioItemId"" INTEGER NULL,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_MinibarConsumptions_CheckInId"" ON ""MinibarConsumptions"" (""CheckInId"");",

            @"CREATE TABLE IF NOT EXISTS ""TransportBookings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_TransportBookings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NULL,
                ""GuestServiceRequestId"" INTEGER NULL,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""ContactNumber"" TEXT NOT NULL DEFAULT '',
                ""BookingType"" TEXT NOT NULL DEFAULT 'AirportPickup',
                ""PickupLocation"" TEXT NOT NULL DEFAULT '',
                ""DropLocation"" TEXT NOT NULL DEFAULT '',
                ""ScheduledDateTime"" TEXT NOT NULL,
                ""PassengerCount"" INTEGER NOT NULL DEFAULT 1,
                ""FlightOrTrainNumber"" TEXT NOT NULL DEFAULT '',
                ""VehicleType"" TEXT NOT NULL DEFAULT 'LuxurySedan',
                ""VehicleNumber"" TEXT NOT NULL DEFAULT '',
                ""DriverName"" TEXT NOT NULL DEFAULT '',
                ""DriverContact"" TEXT NOT NULL DEFAULT '',
                ""EstimatedAmount"" TEXT NOT NULL DEFAULT '0',
                ""Status"" TEXT NOT NULL DEFAULT 'Scheduled',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""CancelledAt"" TEXT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'FrontDesk'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_TransportBookings_Status"" ON ""TransportBookings"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_TransportBookings_GuestServiceRequestId"" ON ""TransportBookings"" (""GuestServiceRequestId"");",

            @"CREATE TABLE IF NOT EXISTS ""WakeUpCalls"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_WakeUpCalls"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL,
                ""GuestName"" TEXT NOT NULL,
                ""ScheduledTime"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Scheduled',
                ""SnoozeCount"" INTEGER NOT NULL DEFAULT 0,
                ""AttemptCount"" INTEGER NOT NULL DEFAULT 0,
                ""LastOutcome"" TEXT NOT NULL DEFAULT '',
                ""LastAttemptAt"" TEXT NULL,
                ""NextRetryAt"" TEXT NULL,
                ""SpecialInstructions"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""CompletedBy"" TEXT NOT NULL DEFAULT '',
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'FrontDesk',
                ""CancelledAt"" TEXT NULL,
                ""CancelledBy"" TEXT NOT NULL DEFAULT '',
                ""CancellationReason"" TEXT NOT NULL DEFAULT '',
                ""UpdatedAt"" TEXT NULL,
                ""UpdatedBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_WakeUpCalls_Status"" ON ""WakeUpCalls"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_WakeUpCalls_ScheduledTime"" ON ""WakeUpCalls"" (""ScheduledTime"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_WakeUpCalls_CheckInId"" ON ""WakeUpCalls"" (""CheckInId"");",

            @"CREATE TABLE IF NOT EXISTS ""WakeUpCallAttempts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_WakeUpCallAttempts"" PRIMARY KEY AUTOINCREMENT,
                ""WakeUpCallId"" INTEGER NOT NULL,
                ""AttemptNumber"" INTEGER NOT NULL,
                ""AttemptedAt"" TEXT NOT NULL,
                ""Staff"" TEXT NOT NULL DEFAULT '',
                ""Outcome"" TEXT NOT NULL DEFAULT 'NoAnswer',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                CONSTRAINT ""FK_WakeUpCallAttempts_WakeUpCalls_WakeUpCallId"" FOREIGN KEY (""WakeUpCallId"") REFERENCES ""WakeUpCalls"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_WakeUpCallAttempts_WakeUpCallId"" ON ""WakeUpCallAttempts"" (""WakeUpCallId"");",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_WakeUpCallAttempts_Call_Attempt"" ON ""WakeUpCallAttempts"" (""WakeUpCallId"", ""AttemptNumber"");",

            @"CREATE TABLE IF NOT EXISTS ""LostAndFoundItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_LostAndFoundItems"" PRIMARY KEY AUTOINCREMENT,
                ""ReferenceNumber"" TEXT NOT NULL,
                ""ItemName"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""LocationFound"" TEXT NOT NULL DEFAULT '',
                ""RoomId"" INTEGER NULL,
                ""FoundBy"" TEXT NOT NULL DEFAULT '',
                ""DateFound"" TEXT NOT NULL,
                ""StorageLocation"" TEXT NOT NULL DEFAULT 'HousekeepingSecuritySafe',
                ""PossibleGuestName"" TEXT NOT NULL DEFAULT '',
                ""PossibleStayId"" INTEGER NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Found',
                ""ClaimedAt"" TEXT NULL,
                ""ReturnedTo"" TEXT NOT NULL DEFAULT '',
                ""ProofOfIdentityOrNotes"" TEXT NOT NULL DEFAULT '',
                ""HandledBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_LostAndFoundItems_Status"" ON ""LostAndFoundItems"" (""Status"");",

            @"CREATE TABLE IF NOT EXISTS ""SpecialOccasions"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SpecialOccasions"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NULL,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""OccasionType"" TEXT NOT NULL DEFAULT 'Birthday',
                ""OccasionDate"" TEXT NOT NULL,
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""HousekeepingAmenityRequested"" INTEGER NOT NULL DEFAULT 1,
                ""PastryAmenityRequested"" INTEGER NOT NULL DEFAULT 1,
                ""FrontDeskGreetingRequested"" INTEGER NOT NULL DEFAULT 1,
                ""Status"" TEXT NOT NULL DEFAULT 'Planned',
                ""CreatedAt"" TEXT NOT NULL,
                ""FulfilledAt"" TEXT NULL,
                ""FulfilledBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpecialOccasions_Status"" ON ""SpecialOccasions"" (""Status"");",

            @"CREATE TABLE IF NOT EXISTS ""GuestComplaints"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_GuestComplaints"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""MobileNo"" TEXT NOT NULL DEFAULT '',
                ""Severity"" TEXT NOT NULL DEFAULT 'Medium',
                ""Department"" TEXT NOT NULL DEFAULT 'FrontDesk',
                ""Owner"" TEXT NOT NULL DEFAULT '',
                ""IssueDescription"" TEXT NOT NULL,
                ""ResolutionNotes"" TEXT NOT NULL DEFAULT '',
                ""FollowUpAction"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""CompensationRequested"" INTEGER NOT NULL DEFAULT 0,
                ""CompensationAmount"" TEXT NOT NULL DEFAULT '0',
                ""CompensationApproved"" INTEGER NOT NULL DEFAULT 0,
                ""CompensationApprovedBy"" TEXT NOT NULL DEFAULT '',
                ""CompensationFolioItemId"" INTEGER NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""ResolvedAt"" TEXT NULL,
                ""ClosedAt"" TEXT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'Staff'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestComplaints_Status"" ON ""GuestComplaints"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_GuestComplaints_Severity"" ON ""GuestComplaints"" (""Severity"");",

            // --- Phase 4 Wellness & Salon ---
            @"CREATE TABLE IF NOT EXISTS ""SpaTreatmentRooms"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SpaTreatmentRooms"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""RoomName"" TEXT NOT NULL,
                ""Capacity"" INTEGER NOT NULL DEFAULT 1,
                ""Status"" TEXT NOT NULL DEFAULT 'Active'
            );",
            @"CREATE TABLE IF NOT EXISTS ""SpaTherapists"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SpaTherapists"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""Specialization"" TEXT NOT NULL DEFAULT 'General',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1
            );",
            @"CREATE TABLE IF NOT EXISTS ""SpaServiceItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SpaServiceItems"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT 'Massage',
                ""DurationMinutes"" INTEGER NOT NULL DEFAULT 60,
                ""BufferMinutes"" INTEGER NOT NULL DEFAULT 15,
                ""Price"" TEXT NOT NULL,
                ""RequiresTreatmentRoom"" INTEGER NOT NULL DEFAULT 1,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1
            );",
            @"CREATE TABLE IF NOT EXISTS ""SpaBookings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SpaBookings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""MobileNo"" TEXT NOT NULL DEFAULT '',
                ""ServiceItemId"" INTEGER NOT NULL,
                ""ServiceName"" TEXT NOT NULL DEFAULT '',
                ""TherapistId"" INTEGER NULL,
                ""TherapistName"" TEXT NOT NULL DEFAULT '',
                ""TreatmentRoomId"" INTEGER NULL,
                ""TreatmentRoomName"" TEXT NOT NULL DEFAULT '',
                ""ScheduledStartTime"" TEXT NOT NULL,
                ""DurationMinutes"" INTEGER NOT NULL DEFAULT 60,
                ""BufferMinutes"" INTEGER NOT NULL DEFAULT 15,
                ""ScheduledEndTime"" TEXT NOT NULL,
                ""Price"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""TotalAmount"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Requested',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""HandledBy"" TEXT NOT NULL DEFAULT 'SpaReception'
            );",
            @"CREATE TABLE IF NOT EXISTS ""SalonServiceItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SalonServiceItems"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT 'Haircare',
                ""DurationMinutes"" INTEGER NOT NULL DEFAULT 45,
                ""BufferMinutes"" INTEGER NOT NULL DEFAULT 10,
                ""Price"" TEXT NOT NULL,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1
            );",
            @"CREATE TABLE IF NOT EXISTS ""SalonBookings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_SalonBookings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""MobileNo"" TEXT NOT NULL DEFAULT '',
                ""ServiceItemId"" INTEGER NOT NULL,
                ""ServiceName"" TEXT NOT NULL DEFAULT '',
                ""StylistName"" TEXT NOT NULL DEFAULT '',
                ""ScheduledStartTime"" TEXT NOT NULL,
                ""DurationMinutes"" INTEGER NOT NULL DEFAULT 45,
                ""BufferMinutes"" INTEGER NOT NULL DEFAULT 10,
                ""ScheduledEndTime"" TEXT NOT NULL,
                ""Price"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""TotalAmount"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Requested',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""HandledBy"" TEXT NOT NULL DEFAULT 'SalonStaff'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpaTreatmentRooms_PropertyId"" ON ""SpaTreatmentRooms"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpaTherapists_PropertyId"" ON ""SpaTherapists"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpaServiceItems_PropertyId"" ON ""SpaServiceItems"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpaBookings_PropertyId"" ON ""SpaBookings"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SpaBookings_Property_Start"" ON ""SpaBookings"" (""PropertyId"", ""ScheduledStartTime"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SalonServiceItems_PropertyId"" ON ""SalonServiceItems"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SalonBookings_PropertyId"" ON ""SalonBookings"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_SalonBookings_Property_Start"" ON ""SalonBookings"" (""PropertyId"", ""ScheduledStartTime"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CorporateAccounts_PropertyId"" ON ""CorporateAccounts"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CorporateContacts_PropertyId"" ON ""CorporateContacts"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CorporateContractedRates_PropertyId"" ON ""CorporateContractedRates"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CityLedgerTransferRecords_PropertyId"" ON ""CityLedgerTransferRecords"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CityLedgerInvoices_Property_Status"" ON ""CityLedgerInvoices"" (""PropertyId"", ""Status"");",

            // --- Phase 4 Valet, Recreation, Business Center & Lounge ---
            @"CREATE TABLE IF NOT EXISTS ""ValetParkingRecords"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_ValetParkingRecords"" PRIMARY KEY AUTOINCREMENT,
                ""GuestServiceRequestId"" INTEGER NULL,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""MobileNo"" TEXT NOT NULL DEFAULT '',
                ""VehicleNumber"" TEXT NOT NULL,
                ""VehicleMakeModel"" TEXT NOT NULL DEFAULT '',
                ""TicketNumber"" TEXT NOT NULL DEFAULT '',
                ""ParkingBay"" TEXT NOT NULL DEFAULT '',
                ""ReceivedTime"" TEXT NOT NULL,
                ""RequestedRetrievalTime"" TEXT NULL,
                ""DeliveredTime"" TEXT NULL,
                ""ReturnedToGuestAt"" TEXT NULL,
                ""AssignedValet"" TEXT NOT NULL DEFAULT '',
                ""KeyStatus"" TEXT NOT NULL DEFAULT 'AtKiosk',
                ""Status"" TEXT NOT NULL DEFAULT 'Parked',
                ""FeeAmount"" TEXT NOT NULL DEFAULT '0',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT '',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_ValetParkingRecords_GuestServiceRequestId"" ON ""ValetParkingRecords"" (""GuestServiceRequestId"");",
            @"CREATE TABLE IF NOT EXISTS ""RecreationFacilities"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_RecreationFacilities"" PRIMARY KEY AUTOINCREMENT,
                ""FacilityName"" TEXT NOT NULL,
                ""OpeningTime"" TEXT NOT NULL DEFAULT '06:00',
                ""ClosingTime"" TEXT NOT NULL DEFAULT '22:00',
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""MaintenanceReason"" TEXT NOT NULL DEFAULT '',
                ""Capacity"" INTEGER NOT NULL DEFAULT 30,
                ""CurrentOccupancy"" INTEGER NOT NULL DEFAULT 0
            );",
            @"CREATE TABLE IF NOT EXISTS ""PoolPasses"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PoolPasses"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""GuestName"" TEXT NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""PassType"" TEXT NOT NULL DEFAULT 'ResidentGuest',
                ""GuestCount"" INTEGER NOT NULL DEFAULT 1,
                ""LockersAssigned"" TEXT NOT NULL DEFAULT '',
                ""TowelsIssued"" INTEGER NOT NULL DEFAULT 1,
                ""FeeAmount"" TEXT NOT NULL DEFAULT '0',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""IssuedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""BusinessCenterBookings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_BusinessCenterBookings"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""GuestName"" TEXT NOT NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""ServiceType"" TEXT NOT NULL DEFAULT 'PrivatePod',
                ""StartTime"" TEXT NOT NULL,
                ""EndTime"" TEXT NOT NULL,
                ""FeeAmount"" TEXT NOT NULL DEFAULT '0',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Confirmed',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""LoungeAccessRecords"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_LoungeAccessRecords"" PRIMARY KEY AUTOINCREMENT,
                ""CheckInId"" INTEGER NULL,
                ""RoomId"" INTEGER NULL,
                ""RoomName"" TEXT NOT NULL DEFAULT '',
                ""GuestName"" TEXT NOT NULL,
                ""VipTier"" TEXT NOT NULL DEFAULT 'Standard',
                ""AccessTime"" TEXT NOT NULL,
                ""GuestCount"" INTEGER NOT NULL DEFAULT 1,
                ""IsComplimentary"" INTEGER NOT NULL DEFAULT 1,
                ""SurchargeAmount"" TEXT NOT NULL DEFAULT '0',
                ""IsBilledToFolio"" INTEGER NOT NULL DEFAULT 0,
                ""FolioItemId"" INTEGER NULL,
                ""VerifiedBy"" TEXT NOT NULL DEFAULT 'LoungeConcierge'
            );",

            // --- Phase 4 MICE, Banquets & Weddings ---
            @"CREATE TABLE IF NOT EXISTS ""EventSpaces"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventSpaces"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""LocationFloor"" TEXT NOT NULL DEFAULT 'Ground Floor',
                ""AreaSquareMeters"" TEXT NOT NULL DEFAULT '150',
                ""TheaterCapacity"" INTEGER NOT NULL DEFAULT 100,
                ""ClassroomCapacity"" INTEGER NOT NULL DEFAULT 60,
                ""BoardroomCapacity"" INTEGER NOT NULL DEFAULT 30,
                ""BanquetCapacity"" INTEGER NOT NULL DEFAULT 80,
                ""CocktailCapacity"" INTEGER NOT NULL DEFAULT 120,
                ""BaseHalfDayRate"" TEXT NOT NULL DEFAULT '25000',
                ""BaseFullDayRate"" TEXT NOT NULL DEFAULT '45000',
                ""Status"" TEXT NOT NULL DEFAULT 'Active'
            );",
            @"CREATE TABLE IF NOT EXISTS ""MeetingBookings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MeetingBookings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""EventName"" TEXT NOT NULL,
                ""EventSpaceId"" INTEGER NOT NULL,
                ""EventSpaceName"" TEXT NOT NULL DEFAULT '',
                ""ClientName"" TEXT NOT NULL,
                ""ClientEmail"" TEXT NOT NULL DEFAULT '',
                ""ClientPhone"" TEXT NOT NULL DEFAULT '',
                ""StartDateTime"" TEXT NOT NULL,
                ""EndDateTime"" TEXT NOT NULL,
                ""AttendeeCount"" INTEGER NOT NULL DEFAULT 20,
                ""SetupStyle"" TEXT NOT NULL DEFAULT 'Boardroom',
                ""Status"" TEXT NOT NULL DEFAULT 'Inquiry',
                ""TentativeHoldExpiresAt"" TEXT NULL,
                ""BaseRent"" TEXT NOT NULL DEFAULT '0',
                ""PackageAmount"" TEXT NOT NULL DEFAULT '0',
                ""AvAmount"" TEXT NOT NULL DEFAULT '0',
                ""TotalAmount"" TEXT NOT NULL DEFAULT '0',
                ""DepositRequired"" TEXT NOT NULL DEFAULT '0',
                ""DepositPaid"" TEXT NOT NULL DEFAULT '0',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'MiceSales'
            );",
            @"CREATE TABLE IF NOT EXISTS ""MeetingPackages"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MeetingPackages"" PRIMARY KEY AUTOINCREMENT,
                ""Name"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""PerDelegateRate"" TEXT NOT NULL DEFAULT '0',
                ""MinimumAttendees"" INTEGER NOT NULL DEFAULT 10,
                ""Inclusions"" TEXT NOT NULL DEFAULT '',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1
            );",
            @"CREATE TABLE IF NOT EXISTS ""MeetingAvRequirements"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MeetingAvRequirements"" PRIMARY KEY AUTOINCREMENT,
                ""MeetingBookingId"" INTEGER NOT NULL,
                ""VideoConferencingPlatform"" TEXT NOT NULL DEFAULT 'TeamsRooms',
                ""DedicatedBandwidthMbps"" INTEGER NOT NULL DEFAULT 100,
                ""CamerasCount"" INTEGER NOT NULL DEFAULT 2,
                ""MicrophonesCount"" INTEGER NOT NULL DEFAULT 4,
                ""DisplaysCount"" INTEGER NOT NULL DEFAULT 2,
                ""AudioSystemRequired"" INTEGER NOT NULL DEFAULT 1,
                ""DedicatedTechnicianRequired"" INTEGER NOT NULL DEFAULT 1,
                ""SessionRecordingRequired"" INTEGER NOT NULL DEFAULT 0,
                ""Status"" TEXT NOT NULL DEFAULT 'Configured',
                ""EquipmentCharge"" TEXT NOT NULL DEFAULT '0',
                ""Notes"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE TABLE IF NOT EXISTS ""BanquetEventOrders"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_BanquetEventOrders"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""BeoNumber"" TEXT NOT NULL,
                ""EventName"" TEXT NOT NULL,
                ""ClientName"" TEXT NOT NULL DEFAULT '',
                ""ClientContact"" TEXT NOT NULL DEFAULT '',
                ""VenueSpaceId"" INTEGER NOT NULL DEFAULT 0,
                ""VenueSpaceName"" TEXT NOT NULL DEFAULT '',
                ""EventDate"" TEXT NOT NULL,
                ""StartTime"" TEXT NOT NULL DEFAULT '18:00',
                ""EndTime"" TEXT NOT NULL DEFAULT '23:00',
                ""ExpectedGuests"" INTEGER NOT NULL DEFAULT 100,
                ""GuaranteedGuests"" INTEGER NOT NULL DEFAULT 90,
                ""VersionNumber"" INTEGER NOT NULL DEFAULT 1,
                ""IsCurrentApproved"" INTEGER NOT NULL DEFAULT 1,
                ""ChangeSummary"" TEXT NOT NULL DEFAULT 'Initial Approved Version',
                ""MenuDetails"" TEXT NOT NULL DEFAULT '',
                ""BarServiceDetails"" TEXT NOT NULL DEFAULT '',
                ""SetupInstructions"" TEXT NOT NULL DEFAULT '',
                ""AvInstructions"" TEXT NOT NULL DEFAULT '',
                ""DecorNotes"" TEXT NOT NULL DEFAULT '',
                ""SpecialRequests"" TEXT NOT NULL DEFAULT '',
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'BanquetManager',
                ""CreatedAt"" TEXT NOT NULL,
                ""ApprovedBy"" TEXT NOT NULL DEFAULT '',
                ""ApprovedAt"" TEXT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""BanquetDepartmentTasks"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_BanquetDepartmentTasks"" PRIMARY KEY AUTOINCREMENT,
                ""BeoId"" INTEGER NOT NULL,
                ""BeoNumber"" TEXT NOT NULL DEFAULT '',
                ""Department"" TEXT NOT NULL DEFAULT 'BanquetOperations',
                ""Title"" TEXT NOT NULL,
                ""Instructions"" TEXT NOT NULL DEFAULT '',
                ""TargetCompletionTime"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Pending',
                ""CompletedAt"" TEXT NULL,
                ""CompletedBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE TABLE IF NOT EXISTS ""WeddingPlans"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_WeddingPlans"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CoupleNames"" TEXT NOT NULL,
                ""PrimaryContactName"" TEXT NOT NULL DEFAULT '',
                ""PrimaryContactPhone"" TEXT NOT NULL DEFAULT '',
                ""StartDate"" TEXT NOT NULL,
                ""EndDate"" TEXT NOT NULL,
                ""EstimatedBudget"" TEXT NOT NULL DEFAULT '0',
                ""TotalDepositsReceived"" TEXT NOT NULL DEFAULT '0',
                ""Status"" TEXT NOT NULL DEFAULT 'Planning',
                ""Notes"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""WeddingEventSegments"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_WeddingEventSegments"" PRIMARY KEY AUTOINCREMENT,
                ""WeddingPlanId"" INTEGER NOT NULL,
                ""SegmentName"" TEXT NOT NULL,
                ""VenueName"" TEXT NOT NULL DEFAULT '',
                ""StartTime"" TEXT NOT NULL,
                ""EndTime"" TEXT NOT NULL,
                ""GuestCount"" INTEGER NOT NULL DEFAULT 200,
                ""SpecialRequirements"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE TABLE IF NOT EXISTS ""EventRoomBlocks"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventRoomBlocks"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NULL,
                ""RoomCategoryId"" INTEGER NULL,
                ""EventMasterAccountId"" INTEGER NULL,
                ""WeddingPlanId"" INTEGER NULL,
                ""GroupName"" TEXT NOT NULL,
                ""RoomType"" TEXT NOT NULL DEFAULT 'Deluxe',
                ""BlockedRoomsCount"" INTEGER NOT NULL DEFAULT 10,
                ""StartDate"" TEXT NOT NULL,
                ""EndDate"" TEXT NOT NULL,
                ""AgreedNightlyRate"" TEXT NOT NULL DEFAULT '0',
                ""CutoffDate"" TEXT NOT NULL,
                ""IsReleased"" INTEGER NOT NULL DEFAULT 0,
                ""ReleasedAt"" TEXT NULL,
                ""Notes"" TEXT NOT NULL DEFAULT ''
            );",

            // --- Phase 4 Event Master Folios & Deposits ---
            @"CREATE TABLE IF NOT EXISTS ""EventMasterAccounts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventMasterAccounts"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""AccountName"" TEXT NOT NULL,
                ""OrganizerName"" TEXT NOT NULL DEFAULT '',
                ""OrganizerEmail"" TEXT NOT NULL DEFAULT '',
                ""OrganizerPhone"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Active',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""EventFolios"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventFolios"" PRIMARY KEY AUTOINCREMENT,
                ""EventMasterAccountId"" INTEGER NOT NULL,
                ""EventName"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""OpenedAt"" TEXT NOT NULL,
                ""ClosedAt"" TEXT NULL,
                ""Currency"" TEXT NOT NULL DEFAULT 'INR'
            );",
            @"CREATE TABLE IF NOT EXISTS ""EventFolioItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventFolioItems"" PRIMARY KEY AUTOINCREMENT,
                ""EventFolioId"" INTEGER NOT NULL,
                ""ChargeCategory"" TEXT NOT NULL DEFAULT 'VenueHire',
                ""Description"" TEXT NOT NULL,
                ""Quantity"" INTEGER NOT NULL DEFAULT 1,
                ""UnitPrice"" TEXT NOT NULL,
                ""TaxAmount"" TEXT NOT NULL,
                ""DiscountAmount"" TEXT NOT NULL,
                ""NetAmount"" TEXT NOT NULL,
                ""IsVoided"" INTEGER NOT NULL DEFAULT 0,
                ""VoidReason"" TEXT NOT NULL DEFAULT '',
                ""VoidedBy"" TEXT NOT NULL DEFAULT '',
                ""VoidedAt"" TEXT NULL,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT '',
                ""PostedAt"" TEXT NOT NULL,
                ""PostedBy"" TEXT NOT NULL DEFAULT 'System'
            );",
            @"CREATE TABLE IF NOT EXISTS ""EventDeposits"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_EventDeposits"" PRIMARY KEY AUTOINCREMENT,
                ""EventMasterAccountId"" INTEGER NOT NULL,
                ""EventFolioId"" INTEGER NULL,
                ""Amount"" TEXT NOT NULL,
                ""PaymentMethod"" TEXT NOT NULL DEFAULT 'BankTransfer',
                ""TransactionReference"" TEXT NOT NULL DEFAULT '',
                ""ReceivedAt"" TEXT NOT NULL,
                ""ReceivedBy"" TEXT NOT NULL DEFAULT 'Accounts',
                ""Status"" TEXT NOT NULL DEFAULT 'DepositReceived',
                ""StatusReason"" TEXT NOT NULL DEFAULT '',
                ""StatusChangedAt"" TEXT NULL,
                ""StatusChangedBy"" TEXT NOT NULL DEFAULT '',
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT ''
            );",

            // --- Phase 4 Corporate Accounts & City Ledger AR ---
            @"CREATE TABLE IF NOT EXISTS ""CorporateAccounts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CorporateAccounts"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CompanyName"" TEXT NOT NULL,
                ""RegistrationOrTaxId"" TEXT NOT NULL DEFAULT '',
                ""CreditLimit"" TEXT NOT NULL DEFAULT '500000',
                ""CurrentOutstandingArBalance"" TEXT NOT NULL DEFAULT '0',
                ""PaymentTermDays"" INTEGER NOT NULL DEFAULT 30,
                ""DueDatePolicy"" TEXT NOT NULL DEFAULT 'FromInvoiceDate',
                ""AccountStatus"" TEXT NOT NULL DEFAULT 'Active',
                ""BillingAddress"" TEXT NOT NULL DEFAULT '',
                ""PrimaryContactName"" TEXT NOT NULL DEFAULT '',
                ""PrimaryContactEmail"" TEXT NOT NULL DEFAULT '',
                ""PrimaryContactPhone"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""CorporateContacts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CorporateContacts"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CorporateAccountId"" INTEGER NOT NULL,
                ""ContactName"" TEXT NOT NULL,
                ""Designation"" TEXT NOT NULL DEFAULT '',
                ""Email"" TEXT NOT NULL DEFAULT '',
                ""Phone"" TEXT NOT NULL DEFAULT '',
                ""IsPrimary"" INTEGER NOT NULL DEFAULT 1
            );",
            @"CREATE TABLE IF NOT EXISTS ""CorporateContractedRates"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CorporateContractedRates"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CorporateAccountId"" INTEGER NOT NULL,
                ""RoomType"" TEXT NOT NULL DEFAULT 'Deluxe',
                ""ContractedNightlyRate"" TEXT NOT NULL,
                ""StartDate"" TEXT NOT NULL,
                ""EndDate"" TEXT NOT NULL,
                ""BlackoutDatesSummary"" TEXT NOT NULL DEFAULT '',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE TABLE IF NOT EXISTS ""CityLedgerTransferRecords"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CityLedgerTransferRecords"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""SourceFolioId"" INTEGER NOT NULL,
                ""StayId"" INTEGER NOT NULL,
                ""GuestName"" TEXT NOT NULL DEFAULT '',
                ""CorporateAccountId"" INTEGER NOT NULL,
                ""CompanyName"" TEXT NOT NULL DEFAULT '',
                ""TransferredAmount"" TEXT NOT NULL,
                ""TransferDate"" TEXT NOT NULL,
                ""AuthorizedBy"" TEXT NOT NULL DEFAULT '',
                ""AuthorizationReason"" TEXT NOT NULL DEFAULT '',
                ""WasCreditLimitOverridden"" INTEGER NOT NULL DEFAULT 0,
                ""OverrideApprover"" TEXT NOT NULL DEFAULT '',
                ""OverrideReason"" TEXT NOT NULL DEFAULT '',
                ""ArInvoiceNumber"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Transferred',
                ""ReversalReason"" TEXT NOT NULL DEFAULT '',
                ""ReversalTimestamp"" TEXT NULL,
                ""ReversalActor"" TEXT NOT NULL DEFAULT '',
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE TABLE IF NOT EXISTS ""CityLedgerInvoices"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CityLedgerInvoices"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CorporateAccountId"" INTEGER NOT NULL,
                ""CompanyName"" TEXT NOT NULL DEFAULT '',
                ""InvoiceNumber"" TEXT NOT NULL,
                ""InvoiceDate"" TEXT NOT NULL,
                ""DueDate"" TEXT NOT NULL,
                ""TotalAmount"" TEXT NOT NULL,
                ""AmountPaid"" TEXT NOT NULL DEFAULT '0',
                ""Status"" TEXT NOT NULL DEFAULT 'Unpaid',
                ""SourceFolioId"" INTEGER NULL,
                ""SourceTransferRecordId"" INTEGER NULL,
                ""PaidAt"" TEXT NULL,
                ""PaymentReference"" TEXT NOT NULL DEFAULT '',
                ""GeneratedBy"" TEXT NOT NULL DEFAULT 'System',
                ""GeneratedAt"" TEXT NOT NULL
            );",

            // --- Phase 4 Night Audit & Business Date ---
            @"CREATE TABLE IF NOT EXISTS ""HotelBusinessDates"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_HotelBusinessDates"" PRIMARY KEY,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""CurrentBusinessDate"" TEXT NOT NULL,
                ""IsOpen"" INTEGER NOT NULL DEFAULT 1,
                ""OpenedAt"" TEXT NOT NULL,
                ""LastClosedAt"" TEXT NULL,
                ""LastClosedBy"" TEXT NOT NULL DEFAULT ''
            );",
            @"CREATE TABLE IF NOT EXISTS ""BusinessDateCloseSnapshots"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_BusinessDateCloseSnapshots"" PRIMARY KEY AUTOINCREMENT,
                ""BusinessDate"" TEXT NOT NULL,
                ""ClosedAtUtc"" TEXT NOT NULL,
                ""ClosedByStaff"" TEXT NOT NULL,
                ""WasOverridden"" INTEGER NOT NULL DEFAULT 0,
                ""OverrideApprover"" TEXT NOT NULL DEFAULT '',
                ""OverrideReason"" TEXT NOT NULL DEFAULT '',
                ""TotalRoomRevenue"" TEXT NOT NULL,
                ""TotalFoodRevenue"" TEXT NOT NULL,
                ""TotalSpaRevenue"" TEXT NOT NULL,
                ""TotalOtherRevenue"" TEXT NOT NULL,
                ""TotalGrossRevenue"" TEXT NOT NULL,
                ""TotalTaxes"" TEXT NOT NULL,
                ""TotalPaymentsCollected"" TEXT NOT NULL,
                ""CashCollected"" TEXT NOT NULL,
                ""CardCollected"" TEXT NOT NULL,
                ""UpiCollected"" TEXT NOT NULL,
                ""CityLedgerTransferred"" TEXT NOT NULL,
                ""TotalLedgerBalanceOutstanding"" TEXT NOT NULL,
                ""TotalArOutstanding"" TEXT NOT NULL,
                ""TotalRoomsCount"" INTEGER NOT NULL DEFAULT 0,
                ""OccupiedRoomsCount"" INTEGER NOT NULL DEFAULT 0,
                ""OccupancyPercent"" TEXT NOT NULL,
                ""ADR"" TEXT NOT NULL,
                ""RevPAR"" TEXT NOT NULL,
                ""ExceptionsSummaryJson"" TEXT NOT NULL DEFAULT '[]',
                ""IsImmutable"" INTEGER NOT NULL DEFAULT 1
            );",

            // --- Gate 1 Dining & Editable Menu Management ---
            @"CREATE TABLE IF NOT EXISTS ""DiningVenues"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DiningVenues"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""Code"" TEXT NOT NULL,
                ""VenueType"" INTEGER NOT NULL DEFAULT 2,
                ""Cuisine"" TEXT NOT NULL DEFAULT 'Multi-Cuisine',
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""OpeningHoursDisplay"" TEXT NOT NULL DEFAULT '06:00 - 23:00',
                ""DressCode"" TEXT NOT NULL DEFAULT 'Smart Casual',
                ""Extension"" TEXT NOT NULL DEFAULT '',
                ""ImagePath"" TEXT NULL,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_DiningVenues_Property_Code"" ON ""DiningVenues"" (""PropertyId"", ""Code"");",

            @"CREATE TABLE IF NOT EXISTS ""DiningTables"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DiningTables"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""DiningVenueId"" INTEGER NOT NULL,
                ""TableCode"" TEXT NOT NULL,
                ""DisplayName"" TEXT NOT NULL DEFAULT '',
                ""IsEnabled"" INTEGER NOT NULL DEFAULT 1,
                ""QrKeyVersion"" INTEGER NOT NULL DEFAULT 1,
                ""CreatedAt"" TEXT NOT NULL,
                CONSTRAINT ""FK_DiningTables_DiningVenues_DiningVenueId"" FOREIGN KEY (""DiningVenueId"") REFERENCES ""DiningVenues"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_DiningTables_Property_Venue_Code"" ON ""DiningTables"" (""PropertyId"", ""DiningVenueId"", ""TableCode"");",

            @"CREATE TABLE IF NOT EXISTS ""VenueOperatingSchedules"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_VenueOperatingSchedules"" PRIMARY KEY AUTOINCREMENT,
                ""VenueId"" INTEGER NOT NULL,
                ""DayOfWeek"" INTEGER NULL,
                ""OpeningTime"" TEXT NOT NULL,
                ""ClosingTime"" TEXT NOT NULL,
                ""LastOrderTime"" TEXT NULL,
                ""Is24Hours"" INTEGER NOT NULL DEFAULT 0,
                ""IsClosed"" INTEGER NOT NULL DEFAULT 0,
                ""TemporaryClosureReason"" TEXT NULL,
                CONSTRAINT ""FK_VenueOperatingSchedules_DiningVenues_VenueId"" FOREIGN KEY (""VenueId"") REFERENCES ""DiningVenues"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_VenueOperatingSchedules_VenueId"" ON ""VenueOperatingSchedules"" (""VenueId"");",

            @"CREATE TABLE IF NOT EXISTS ""DiningMenus"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DiningMenus"" PRIMARY KEY AUTOINCREMENT,
                ""VenueId"" INTEGER NOT NULL,
                ""Name"" TEXT NOT NULL,
                ""MealPeriod"" TEXT NOT NULL DEFAULT 'All Day',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                CONSTRAINT ""FK_DiningMenus_DiningVenues_VenueId"" FOREIGN KEY (""VenueId"") REFERENCES ""DiningVenues"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_DiningMenus_VenueId"" ON ""DiningMenus"" (""VenueId"");",

            @"CREATE TABLE IF NOT EXISTS ""MenuCategories"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MenuCategories"" PRIMARY KEY AUTOINCREMENT,
                ""MenuId"" INTEGER NOT NULL,
                ""Name"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                CONSTRAINT ""FK_MenuCategories_DiningMenus_MenuId"" FOREIGN KEY (""MenuId"") REFERENCES ""DiningMenus"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_MenuCategories_MenuId"" ON ""MenuCategories"" (""MenuId"");",

            @"CREATE TABLE IF NOT EXISTS ""MenuItemModifierGroups"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MenuItemModifierGroups"" PRIMARY KEY AUTOINCREMENT,
                ""FoodItemId"" INTEGER NOT NULL,
                ""Title"" TEXT NOT NULL,
                ""MinSelections"" INTEGER NOT NULL DEFAULT 0,
                ""MaxSelections"" INTEGER NOT NULL DEFAULT 1,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                CONSTRAINT ""FK_MenuItemModifierGroups_FoodItems_FoodItemId"" FOREIGN KEY (""FoodItemId"") REFERENCES ""FoodItems"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_MenuItemModifierGroups_FoodItemId"" ON ""MenuItemModifierGroups"" (""FoodItemId"");",

            @"CREATE TABLE IF NOT EXISTS ""MenuItemModifierOptions"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_MenuItemModifierOptions"" PRIMARY KEY AUTOINCREMENT,
                ""GroupId"" INTEGER NOT NULL,
                ""Name"" TEXT NOT NULL,
                ""PriceDelta"" TEXT NOT NULL DEFAULT '0',
                ""IsDefault"" INTEGER NOT NULL DEFAULT 0,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                CONSTRAINT ""FK_MenuItemModifierOptions_MenuItemModifierGroups_GroupId"" FOREIGN KEY (""GroupId"") REFERENCES ""MenuItemModifierGroups"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_MenuItemModifierOptions_GroupId"" ON ""MenuItemModifierOptions"" (""GroupId"");",

            // --- Gate 5 Luxury Room Operations & F&B Entitlements ---
            @"CREATE TABLE IF NOT EXISTS ""RoomCategories"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_RoomCategories"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL,
                ""CategoryName"" TEXT NOT NULL,
                ""ShortCode"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""BedType"" TEXT NOT NULL DEFAULT 'King Bed',
                ""BasePrice"" TEXT NOT NULL DEFAULT '0',
                ""StandardOccupancy"" INTEGER NOT NULL DEFAULT 2,
                ""MaxAdults"" INTEGER NOT NULL DEFAULT 3,
                ""MaxChildren"" INTEGER NOT NULL DEFAULT 2,
                ""AreaSqFt"" INTEGER NOT NULL DEFAULT 450,
                ""AreaSqM"" INTEGER NOT NULL DEFAULT 42,
                ""ViewType"" TEXT NOT NULL DEFAULT 'Courtyard',
                ""SmokingPolicy"" TEXT NOT NULL DEFAULT 'Non-Smoking',
                ""AccessibilityNotes"" TEXT NOT NULL DEFAULT '',
                ""ClubEligible"" INTEGER NOT NULL DEFAULT 0,
                ""UpgradeRank"" INTEGER NOT NULL DEFAULT 1,
                ""HeroImage"" TEXT NOT NULL DEFAULT '',
                ""BedroomImage"" TEXT NOT NULL DEFAULT '',
                ""BathroomImage"" TEXT NOT NULL DEFAULT '',
                ""ViewImage"" TEXT NOT NULL DEFAULT '',
                ""LivingImage"" TEXT NOT NULL DEFAULT '',
                ""FloorPlanImage"" TEXT NOT NULL DEFAULT '',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_RoomCategories_PropertyId_ShortCode"" ON ""RoomCategories"" (""PropertyId"", ""ShortCode"");",

            @"CREATE TABLE IF NOT EXISTS ""PropertyBreakfastSettings"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PropertyBreakfastSettings"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL,
                ""AdultExtraBreakfastRate"" TEXT NOT NULL DEFAULT '1250',
                ""ChildExtraBreakfastRate"" TEXT NOT NULL DEFAULT '650',
                ""ChildComplimentaryAgeLimit"" INTEGER NOT NULL DEFAULT 5,
                ""ChildChargeableMaxAge"" INTEGER NOT NULL DEFAULT 12,
                ""DefaultBreakfastVenueId"" INTEGER NULL,
                ""UpdatedAt"" TEXT NOT NULL,
                ""UpdatedBy"" TEXT NOT NULL DEFAULT 'System'
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_PropertyBreakfastSettings_PropertyId"" ON ""PropertyBreakfastSettings"" (""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""DailyBreakfastLogs"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DailyBreakfastLogs"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL,
                ""HotelBusinessDate"" TEXT NOT NULL,
                ""CheckInId"" INTEGER NOT NULL,
                ""RoomId"" INTEGER NOT NULL,
                ""BreakfastVenueId"" INTEGER NULL,
                ""BoardPlanSnapshot"" TEXT NOT NULL DEFAULT 'EP',
                ""IncludedAdultCoversSnapshot"" INTEGER NOT NULL DEFAULT 0,
                ""IncludedChildCoversSnapshot"" INTEGER NOT NULL DEFAULT 0,
                ""SeatedAdultCovers"" INTEGER NOT NULL DEFAULT 0,
                ""SeatedChildCovers"" INTEGER NOT NULL DEFAULT 0,
                ""ExtraAdultCovers"" INTEGER NOT NULL DEFAULT 0,
                ""ExtraChildCovers"" INTEGER NOT NULL DEFAULT 0,
                ""ExtraAdultRateSnapshot"" TEXT NOT NULL DEFAULT '0',
                ""ExtraChildRateSnapshot"" TEXT NOT NULL DEFAULT '0',
                ""ComplimentaryAdultCovers"" INTEGER NOT NULL DEFAULT 0,
                ""ComplimentaryChildCovers"" INTEGER NOT NULL DEFAULT 0,
                ""OverrideReason"" TEXT NULL,
                ""OverrideBy"" TEXT NULL,
                ""FolioItemId"" INTEGER NULL,
                ""IdempotencyKey"" TEXT NOT NULL,
                ""SeatedAt"" TEXT NOT NULL,
                ""SeatedBy"" TEXT NOT NULL DEFAULT 'Staff',
                ""Notes"" TEXT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_DailyBreakfastLogs_IdempotencyKey"" ON ""DailyBreakfastLogs"" (""IdempotencyKey"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_DailyBreakfastLogs_Property_Date"" ON ""DailyBreakfastLogs"" (""PropertyId"", ""HotelBusinessDate"");",

            @"CREATE TABLE IF NOT EXISTS ""RoomUpgradeRecords"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_RoomUpgradeRecords"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL,
                ""CheckInId"" INTEGER NOT NULL,
                ""PreviousRoomId"" INTEGER NOT NULL,
                ""NewRoomId"" INTEGER NOT NULL,
                ""UpgradeType"" TEXT NOT NULL,
                ""Reason"" TEXT NOT NULL DEFAULT '',
                ""PreviousRateSnapshot"" TEXT NOT NULL DEFAULT '0',
                ""NewRateSnapshot"" TEXT NOT NULL DEFAULT '0',
                ""RateDifferencePerNight"" TEXT NOT NULL DEFAULT '0',
                ""RemainingNights"" INTEGER NOT NULL DEFAULT 0,
                ""TotalUpgradeCharge"" TEXT NOT NULL DEFAULT '0',
                ""FolioItemId"" INTEGER NULL,
                ""AuthorizedBy"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""CreatedBy"" TEXT NOT NULL DEFAULT 'Staff',
                ""Notes"" TEXT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_RoomUpgradeRecords_CheckInId"" ON ""RoomUpgradeRecords"" (""CheckInId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_RoomUpgradeRecords_PropertyId"" ON ""RoomUpgradeRecords"" (""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""OperationalAttentionItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_OperationalAttentionItems"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""IdempotencyKey"" TEXT NOT NULL DEFAULT '',
                ""Kind"" TEXT NOT NULL DEFAULT 'ServiceSla',
                ""Department"" TEXT NOT NULL DEFAULT 'FrontDesk',
                ""Severity"" TEXT NOT NULL DEFAULT 'Normal',
                ""Status"" TEXT NOT NULL DEFAULT 'Open',
                ""EntityName"" TEXT NOT NULL DEFAULT '',
                ""EntityId"" TEXT NOT NULL DEFAULT '',
                ""Reason"" TEXT NOT NULL DEFAULT '',
                ""RecommendedAction"" TEXT NOT NULL DEFAULT '',
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL,
                ""DueAt"" TEXT NULL,
                ""ResolvedAt"" TEXT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_OperationalAttentionItems_IdempotencyKey"" ON ""OperationalAttentionItems"" (""IdempotencyKey"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_OperationalAttentionItems_Status_Severity"" ON ""OperationalAttentionItems"" (""Status"", ""Severity"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_OperationalAttentionItems_Department_Status"" ON ""OperationalAttentionItems"" (""Department"", ""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_OperationalAttentionItems_Entity"" ON ""OperationalAttentionItems"" (""EntityName"", ""EntityId"");",

            // --- Central Automation Engine & Document Center ---
            @"CREATE TABLE IF NOT EXISTS ""AutomationEvents"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_AutomationEvents"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""EventType"" TEXT NOT NULL,
                ""EntityName"" TEXT NOT NULL,
                ""EntityId"" TEXT NOT NULL,
                ""PayloadJson"" TEXT NOT NULL DEFAULT '{{}}',
                ""OccurredAt"" TEXT NOT NULL,
                ""CorrelationId"" TEXT NOT NULL,
                ""EmittedBy"" TEXT NOT NULL DEFAULT 'System',
                ""IsProcessed"" INTEGER NOT NULL DEFAULT 0,
                ""ProcessedAt"" TEXT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_AutomationEvents_EventType"" ON ""AutomationEvents"" (""EventType"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_AutomationEvents_PropertyId"" ON ""AutomationEvents"" (""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""AutomationRules"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_AutomationRules"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Name"" TEXT NOT NULL,
                ""EventType"" TEXT NOT NULL,
                ""EmailEnabled"" INTEGER NOT NULL DEFAULT 1,
                ""WhatsAppEnabled"" INTEGER NOT NULL DEFAULT 0,
                ""InAppEnabled"" INTEGER NOT NULL DEFAULT 1,
                ""TemplateKey"" TEXT NOT NULL DEFAULT '',
                ""DocumentTypeToAttach"" TEXT NULL,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""SendDelayMinutes"" INTEGER NOT NULL DEFAULT 0,
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_AutomationRules_Event"" ON ""AutomationRules"" (""PropertyId"", ""EventType"");",

            @"CREATE TABLE IF NOT EXISTS ""AutomationExecutions"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_AutomationExecutions"" PRIMARY KEY AUTOINCREMENT,
                ""EventId"" INTEGER NOT NULL,
                ""RuleId"" INTEGER NOT NULL,
                ""IdempotencyKey"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Queued',
                ""TriggeredAt"" TEXT NOT NULL,
                ""CompletedAt"" TEXT NULL,
                ""ErrorMessage"" TEXT NULL,
                CONSTRAINT ""FK_AutomationExecutions_AutomationEvents_EventId"" FOREIGN KEY (""EventId"") REFERENCES ""AutomationEvents"" (""Id"") ON DELETE CASCADE,
                CONSTRAINT ""FK_AutomationExecutions_AutomationRules_RuleId"" FOREIGN KEY (""RuleId"") REFERENCES ""AutomationRules"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_AutomationExecutions_IdempotencyKey"" ON ""AutomationExecutions"" (""IdempotencyKey"");",

            @"CREATE TABLE IF NOT EXISTS ""DocumentArtifacts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DocumentArtifacts"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""DocumentType"" TEXT NOT NULL,
                ""DocumentNumber"" TEXT NOT NULL,
                ""EntityName"" TEXT NOT NULL DEFAULT '',
                ""EntityId"" TEXT NOT NULL DEFAULT '',
                ""CheckInId"" INTEGER NULL,
                ""Title"" TEXT NOT NULL,
                ""FileName"" TEXT NOT NULL,
                ""ContentType"" TEXT NOT NULL DEFAULT 'text/html',
                ""HtmlContent"" TEXT NOT NULL DEFAULT '',
                ""BinaryData"" BLOB NULL,
                ""SecureToken"" TEXT NOT NULL,
                ""GeneratedAt"" TEXT NOT NULL,
                ""GeneratedBy"" TEXT NOT NULL DEFAULT 'AutomationEngine',
                ""IsVoided"" INTEGER NOT NULL DEFAULT 0,
                ""VoidedAt"" TEXT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_DocumentArtifacts_SecureToken"" ON ""DocumentArtifacts"" (""SecureToken"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_DocumentArtifacts_DocLookup"" ON ""DocumentArtifacts"" (""DocumentType"", ""EntityId"");",

            @"CREATE TABLE IF NOT EXISTS ""CommunicationMessages"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_CommunicationMessages"" PRIMARY KEY AUTOINCREMENT,
                ""ExecutionId"" INTEGER NULL,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Channel"" TEXT NOT NULL,
                ""Recipient"" TEXT NOT NULL,
                ""RecipientName"" TEXT NOT NULL DEFAULT '',
                ""Subject"" TEXT NOT NULL DEFAULT '',
                ""Body"" TEXT NOT NULL DEFAULT '',
                ""PayloadJson"" TEXT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Queued',
                ""ProviderMessageId"" TEXT NULL,
                ""ProviderResponse"" TEXT NULL,
                ""RetryCount"" INTEGER NOT NULL DEFAULT 0,
                ""MaxRetries"" INTEGER NOT NULL DEFAULT 3,
                ""NextAttemptAt"" TEXT NULL,
                ""SentAt"" TEXT NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""DocumentArtifactId"" INTEGER NULL,
                CONSTRAINT ""FK_CommunicationMessages_AutomationExecutions_ExecutionId"" FOREIGN KEY (""ExecutionId"") REFERENCES ""AutomationExecutions"" (""Id"") ON DELETE SET NULL,
                CONSTRAINT ""FK_CommunicationMessages_DocumentArtifacts_DocumentArtifactId"" FOREIGN KEY (""DocumentArtifactId"") REFERENCES ""DocumentArtifacts"" (""Id"") ON DELETE SET NULL
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_CommunicationMessages_Status"" ON ""CommunicationMessages"" (""Status"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_CommunicationMessages_CreatedAt"" ON ""CommunicationMessages"" (""CreatedAt"");",

            @"CREATE TABLE IF NOT EXISTS ""DeliveryAttempts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_DeliveryAttempts"" PRIMARY KEY AUTOINCREMENT,
                ""CommunicationMessageId"" INTEGER NOT NULL,
                ""Channel"" TEXT NOT NULL,
                ""AttemptNumber"" INTEGER NOT NULL DEFAULT 1,
                ""AttemptedAt"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Sent',
                ""ProviderResponse"" TEXT NULL,
                ""ErrorMessage"" TEXT NULL,
                ""DurationMs"" INTEGER NOT NULL DEFAULT 0,
                CONSTRAINT ""FK_DeliveryAttempts_CommunicationMessages_CommunicationMessageId"" FOREIGN KEY (""CommunicationMessageId"") REFERENCES ""CommunicationMessages"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_DeliveryAttempts_MessageId"" ON ""DeliveryAttempts"" (""CommunicationMessageId"");",

            @"CREATE TABLE IF NOT EXISTS ""Tenants"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_Tenants"" PRIMARY KEY AUTOINCREMENT,
                ""TenantCode"" TEXT NOT NULL,
                ""Name"" TEXT NOT NULL,
                ""LegalName"" TEXT NOT NULL DEFAULT '',
                ""Status"" TEXT NOT NULL DEFAULT 'Active',
                ""CreatedAt"" TEXT NOT NULL
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Tenants_TenantCode"" ON ""Tenants"" (""TenantCode"");",

            @"CREATE TABLE IF NOT EXISTS ""HotelProperties"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_HotelProperties"" PRIMARY KEY AUTOINCREMENT,
                ""TenantId"" INTEGER NOT NULL,
                ""PropertyCode"" TEXT NOT NULL,
                ""Name"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL DEFAULT 'Active',
                ""CreatedAt"" TEXT NOT NULL,
                CONSTRAINT ""FK_HotelProperties_Tenants_TenantId"" FOREIGN KEY (""TenantId"") REFERENCES ""Tenants"" (""Id"") ON DELETE RESTRICT
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_HotelProperties_Tenant_PropertyCode"" ON ""HotelProperties"" (""TenantId"", ""PropertyCode"");",

            @"CREATE TABLE IF NOT EXISTS ""UserPropertyAccesses"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_UserPropertyAccesses"" PRIMARY KEY AUTOINCREMENT,
                ""UserId"" TEXT NOT NULL,
                ""TenantId"" INTEGER NOT NULL,
                ""PropertyId"" INTEGER NOT NULL,
                ""AccessRole"" TEXT NOT NULL DEFAULT 'Staff',
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""CreatedAt"" TEXT NOT NULL,
                CONSTRAINT ""FK_UserPropertyAccesses_Tenants_TenantId"" FOREIGN KEY (""TenantId"") REFERENCES ""Tenants"" (""Id"") ON DELETE RESTRICT,
                CONSTRAINT ""FK_UserPropertyAccesses_HotelProperties_PropertyId"" FOREIGN KEY (""PropertyId"") REFERENCES ""HotelProperties"" (""Id"") ON DELETE RESTRICT
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_UserPropertyAccesses_User_Property"" ON ""UserPropertyAccesses"" (""UserId"", ""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_UserPropertyAccesses_Tenant_Property"" ON ""UserPropertyAccesses"" (""TenantId"", ""PropertyId"");",

            @"CREATE TABLE IF NOT EXISTS ""StaffNotifications"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_StaffNotifications"" PRIMARY KEY AUTOINCREMENT,
                ""TenantId"" INTEGER NOT NULL,
                ""PropertyId"" INTEGER NOT NULL,
                ""EventId"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT '',
                ""Department"" TEXT NOT NULL DEFAULT 'all',
                ""Severity"" TEXT NOT NULL DEFAULT 'Info',
                ""Title"" TEXT NOT NULL,
                ""Message"" TEXT NOT NULL,
                ""EntityType"" TEXT NOT NULL DEFAULT '',
                ""EntityId"" TEXT NOT NULL DEFAULT '',
                ""ActionUrl"" TEXT NULL,
                ""CreatedAtUtc"" TEXT NOT NULL,
                ""ExpiresAtUtc"" TEXT NULL,
                ""IsResolved"" INTEGER NOT NULL DEFAULT 0
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_StaffNotifications_Property_Created"" ON ""StaffNotifications"" (""PropertyId"", ""CreatedAtUtc"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_StaffNotifications_Property_EventId"" ON ""StaffNotifications"" (""PropertyId"", ""EventId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_StaffNotifications_Property_Department"" ON ""StaffNotifications"" (""PropertyId"", ""Department"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_StaffNotifications_Property_Resolved"" ON ""StaffNotifications"" (""PropertyId"", ""IsResolved"");",

            @"CREATE TABLE IF NOT EXISTS ""StaffNotificationReceipts"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_StaffNotificationReceipts"" PRIMARY KEY AUTOINCREMENT,
                ""NotificationId"" INTEGER NOT NULL,
                ""UserId"" TEXT NOT NULL,
                ""ReadAtUtc"" TEXT NOT NULL,
                CONSTRAINT ""FK_StaffNotificationReceipts_StaffNotifications_NotificationId"" FOREIGN KEY (""NotificationId"") REFERENCES ""StaffNotifications"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE UNIQUE INDEX IF NOT EXISTS ""IX_StaffNotificationReceipts_User_Notification"" ON ""StaffNotificationReceipts"" (""UserId"", ""NotificationId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_StaffNotificationReceipts_NotificationId"" ON ""StaffNotificationReceipts"" (""NotificationId"");",

            // --- Premium Booking Journey & Enhancements ---
            @"CREATE TABLE IF NOT EXISTS ""PropertyBookingEnhancements"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PropertyBookingEnhancements"" PRIMARY KEY AUTOINCREMENT,
                ""TenantId"" INTEGER NOT NULL DEFAULT 1,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""Code"" TEXT NOT NULL,
                ""DisplayName"" TEXT NOT NULL,
                ""Description"" TEXT NOT NULL DEFAULT '',
                ""Category"" TEXT NOT NULL DEFAULT 'General',
                ""PricingType"" TEXT NOT NULL DEFAULT 'FixedPerBooking',
                ""Price"" TEXT NOT NULL DEFAULT '0',
                ""TaxRate"" TEXT NOT NULL DEFAULT '0.18',
                ""IsGuaranteed"" INTEGER NOT NULL DEFAULT 1,
                ""BookingVisible"" INTEGER NOT NULL DEFAULT 1,
                ""IsEnabled"" INTEGER NOT NULL DEFAULT 1,
                ""DependentFeatureFlag"" TEXT NULL,
                ""OperationalHandoffType"" TEXT NOT NULL DEFAULT 'None',
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0,
                ""TermsAndNotes"" TEXT NULL,
                ""CreatedAt"" TEXT NOT NULL,
                ""UpdatedAt"" TEXT NOT NULL,
                ""LastModifiedBy"" TEXT NOT NULL DEFAULT 'System'
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_PropertyBookingEnhancements_PropertyId"" ON ""PropertyBookingEnhancements"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_PropertyBookingEnhancements_Code"" ON ""PropertyBookingEnhancements"" (""PropertyId"", ""Code"");",

            @"CREATE TABLE IF NOT EXISTS ""BookingEnhancementSnapshots"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_BookingEnhancementSnapshots"" PRIMARY KEY AUTOINCREMENT,
                ""GuestBookingId"" INTEGER NOT NULL,
                ""PropertyBookingEnhancementId"" INTEGER NULL,
                ""Code"" TEXT NOT NULL,
                ""DisplayName"" TEXT NOT NULL,
                ""Category"" TEXT NOT NULL DEFAULT 'General',
                ""PricingType"" TEXT NOT NULL DEFAULT 'FixedPerBooking',
                ""UnitPrice"" TEXT NOT NULL DEFAULT '0',
                ""Quantity"" INTEGER NOT NULL DEFAULT 1,
                ""NightsCount"" INTEGER NOT NULL DEFAULT 1,
                ""GuestsCount"" INTEGER NOT NULL DEFAULT 1,
                ""TotalBasePrice"" TEXT NOT NULL DEFAULT '0',
                ""TaxRate"" TEXT NOT NULL DEFAULT '0.18',
                ""TaxAmount"" TEXT NOT NULL DEFAULT '0',
                ""GrandTotal"" TEXT NOT NULL DEFAULT '0',
                ""IsGuaranteed"" INTEGER NOT NULL DEFAULT 1,
                ""OperationalHandoffType"" TEXT NOT NULL DEFAULT 'None',
                ""HandoffStatus"" TEXT NOT NULL DEFAULT 'Pending',
                ""HandoffEntityId"" TEXT NULL,
                ""HandoffIdempotencyKey"" TEXT NULL,
                ""GuestNotes"" TEXT NULL,
                ""CreatedAt"" TEXT NOT NULL,
                CONSTRAINT ""FK_BookingEnhancementSnapshots_GuestBookings_GuestBookingId"" FOREIGN KEY (""GuestBookingId"") REFERENCES ""GuestBookings"" (""Id"") ON DELETE CASCADE
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_BookingEnhancementSnapshots_GuestBookingId"" ON ""BookingEnhancementSnapshots"" (""GuestBookingId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_BookingEnhancementSnapshots_HandoffKey"" ON ""BookingEnhancementSnapshots"" (""HandoffIdempotencyKey"");",

            // --- Phase 2 Laundry Price List ---
            @"CREATE TABLE IF NOT EXISTS ""PropertyLaundryItems"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_PropertyLaundryItems"" PRIMARY KEY AUTOINCREMENT,
                ""PropertyId"" INTEGER NOT NULL DEFAULT 1,
                ""ItemCode"" TEXT NOT NULL,
                ""DisplayName"" TEXT NOT NULL,
                ""ServiceType"" TEXT NOT NULL DEFAULT 'Laundry',
                ""Price"" TEXT NOT NULL DEFAULT '0',
                ""EstimatedTurnaroundHours"" INTEGER NOT NULL DEFAULT 24,
                ""IsActive"" INTEGER NOT NULL DEFAULT 1,
                ""SortOrder"" INTEGER NOT NULL DEFAULT 0
            );",
            @"CREATE INDEX IF NOT EXISTS ""IX_PropertyLaundryItems_PropertyId"" ON ""PropertyLaundryItems"" (""PropertyId"");",
            @"CREATE INDEX IF NOT EXISTS ""IX_PropertyLaundryItems_Property_Code"" ON ""PropertyLaundryItems"" (""PropertyId"", ""ItemCode"");"
        };

        foreach (var sql in tableDdl)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(sql);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[SharannOS Schema] Warning executing schema upgrade DDL.");
            }
        }

        // Add additive columns to existing tables if upgrading from an older schema version
        var columnAdditions = new[]
        {
            @"ALTER TABLE ""EventMasterAccounts"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""BanquetEventOrders"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""WeddingPlans"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""EventSpaces"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""MeetingBookings"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""InventoryHolds"" ADD COLUMN ""QuoteSnapshotJson"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""StayPayments"" ADD COLUMN ""FolioId"" INTEGER NULL;",
            @"ALTER TABLE ""StayPayments"" ADD COLUMN ""Status"" TEXT NOT NULL DEFAULT 'Settled';",
            @"ALTER TABLE ""StayPayments"" ADD COLUMN ""IdempotencyKey"" TEXT NULL;",
            @"ALTER TABLE ""StayPayments"" ADD COLUMN ""Notes"" TEXT NULL;",
            @"ALTER TABLE ""StayPayments"" ADD COLUMN ""SettledAt"" TEXT NULL;",
            @"ALTER TABLE ""HotelAuditLogs"" ADD COLUMN ""Channel"" TEXT NOT NULL DEFAULT 'WebAdmin';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""AssignedRoomId"" INTEGER NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""AssignedRoomName"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""CancellationReason"" TEXT NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""CancelledAt"" TEXT NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""CancelledBy"" TEXT NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""GuestProfileId"" INTEGER NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""Source"" TEXT NOT NULL DEFAULT 'Unknown';",
            @"ALTER TABLE ""GuestProfiles"" ADD COLUMN ""TenantId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""AspNetUsers"" ADD COLUMN ""TenantId"" INTEGER NULL;",
            @"ALTER TABLE ""AspNetUsers"" ADD COLUMN ""LastSelectedPropertyId"" INTEGER NULL;",
            @"ALTER TABLE ""HotelBusinessDates"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""EventRoomBlocks"" ADD COLUMN ""PropertyId"" INTEGER NULL;",
            @"ALTER TABLE ""EventRoomBlocks"" ADD COLUMN ""RoomCategoryId"" INTEGER NULL;",
            @"ALTER TABLE ""Folios"" ADD COLUMN ""AdvancePaid"" TEXT NOT NULL DEFAULT '0';",

            // Gate 1 FoodItems additions
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""VenueId"" INTEGER NULL;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""MenuId"" INTEGER NULL;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""CategoryId"" INTEGER NULL;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""BaseFoodType"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""DietaryFlags"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""AllergenFlags"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""SpiceLevel"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsSoldOut"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsArchived"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsChefSignature"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsRoomServiceEligible"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsTakeawayEligible"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsBanquetEligible"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""IsDineInEligible"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""KitchenStation"" TEXT NOT NULL DEFAULT 'Main Kitchen';",
            @"ALTER TABLE ""FoodItems"" ADD COLUMN ""ServingSize"" TEXT NOT NULL DEFAULT '';",

            // Gate 1 FoodOrders additions
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""VenueId"" INTEGER NULL;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""DiningTableId"" INTEGER NULL;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""TableNumber"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""OrderSource"" TEXT NOT NULL DEFAULT 'InRoomDining';",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""TrayStatus"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""TrayRequestedAt"" TEXT NULL;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""TrayCollectedAt"" TEXT NULL;",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""TrayCollectedBy"" TEXT NOT NULL DEFAULT '';",

            // Gate 1 FoodOrderItems additions
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""BasePrice"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""ModifierTotal"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""SelectedModifiersJson"" TEXT NOT NULL DEFAULT '[]';",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""SpecialInstructions"" TEXT NOT NULL DEFAULT '';",

            // Gate 3 IRD Dispatch & Runner Persistence
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""AssignedRunnerName"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""FoodOrders"" ADD COLUMN ""DispatchedAt"" TEXT NULL;",

            // Gate 3 Item-Level Kitchen Execution & Course Routing
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""KitchenStatus"" TEXT NOT NULL DEFAULT 'Queued';",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""KitchenStationSnapshot"" TEXT NULL;",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""CourseType"" TEXT NOT NULL DEFAULT 'Unknown';",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""PreparationStartedAt"" TEXT NULL;",
            @"ALTER TABLE ""FoodOrderItems"" ADD COLUMN ""ReadyAt"" TEXT NULL;",

            // Master Image-Led Upgrade: Dining Venue Photography
            @"ALTER TABLE ""DiningVenues"" ADD COLUMN ""ImagePath"" TEXT NULL;",

            // Tenant isolation for wellness operations
            @"ALTER TABLE ""SpaTreatmentRooms"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""SpaTherapists"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""SpaServiceItems"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""SpaBookings"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""SalonServiceItems"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""SalonBookings"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",

            // Tenant isolation for corporate accounts and city ledger
            @"ALTER TABLE ""CorporateAccounts"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CorporateContacts"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CorporateContractedRates"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CityLedgerTransferRecords"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CityLedgerInvoices"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",

            // Gate 5 Luxury Room Operations & F&B Entitlements additions
            @"ALTER TABLE ""Room"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""Room"" ADD COLUMN ""RoomCategoryId"" INTEGER NULL;",
            @"ALTER TABLE ""Room"" ADD COLUMN ""QrKeyVersion"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""DueDate"" TEXT NULL;",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""PaymentStatus"" TEXT NOT NULL DEFAULT 'Unpaid';",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""AmountPaid"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""PaidAt"" TEXT NULL;",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""PaidBy"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""LastPaymentReference"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""CheckIns"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CheckIns"" ADD COLUMN ""BoardPlan"" TEXT NULL;",
            @"ALTER TABLE ""CheckIns"" ADD COLUMN ""IncludedAdultBreakfastCovers"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""CheckIns"" ADD COLUMN ""IncludedChildBreakfastCovers"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""BoardPlan"" TEXT NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""IncludedAdultBreakfastCovers"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""IncludedChildBreakfastCovers"" INTEGER NOT NULL DEFAULT 0;",

            // Guest Services Phase 3 linkage additions
            @"ALTER TABLE ""GuestServiceRequests"" ADD COLUMN ""LinkedEntityType"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""GuestServiceRequests"" ADD COLUMN ""LinkedEntityId"" INTEGER NULL;",
            @"ALTER TABLE ""ConciergeRequests"" ADD COLUMN ""GuestServiceRequestId"" INTEGER NULL;",
            @"ALTER TABLE ""ConciergeRequests"" ADD COLUMN ""CancelledAt"" TEXT NULL;",
            @"ALTER TABLE ""TransportBookings"" ADD COLUMN ""GuestServiceRequestId"" INTEGER NULL;",
            @"ALTER TABLE ""TransportBookings"" ADD COLUMN ""PropertyId"" INTEGER NULL;",
            @"ALTER TABLE ""SpecialOccasions"" ADD COLUMN ""PropertyId"" INTEGER NULL;",
            @"ALTER TABLE ""TransportBookings"" ADD COLUMN ""CancelledAt"" TEXT NULL;",
            @"ALTER TABLE ""ValetParkingRecords"" ADD COLUMN ""GuestServiceRequestId"" INTEGER NULL;",
            @"ALTER TABLE ""ValetParkingRecords"" ADD COLUMN ""ReturnedToGuestAt"" TEXT NULL;",
            @"ALTER TABLE ""LuggageRecords"" ADD COLUMN ""GuestServiceRequestId"" INTEGER NULL;",

            // Wake-Up operations additions
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""AttemptCount"" INTEGER NOT NULL DEFAULT 0;",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""LastOutcome"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""LastAttemptAt"" TEXT NULL;",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""NextRetryAt"" TEXT NULL;",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""CancelledAt"" TEXT NULL;",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""CancelledBy"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""CancellationReason"" TEXT NOT NULL DEFAULT '';",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""UpdatedAt"" TEXT NULL;",
            @"ALTER TABLE ""WakeUpCalls"" ADD COLUMN ""UpdatedBy"" TEXT NOT NULL DEFAULT '';",

            // Pass 2C-3 Final Tenant & Property Isolation additions
            @"ALTER TABLE ""Purchases"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""AutomationExecutions"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",
            @"ALTER TABLE ""BusinessDateCloseSnapshots"" ADD COLUMN ""PropertyId"" INTEGER NOT NULL DEFAULT 1;",

            // SaaS V2 Property Setup & Configuration Wizard additions
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""LegalName"" TEXT NULL;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""Country"" TEXT NOT NULL DEFAULT 'India';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""Timezone"" TEXT NOT NULL DEFAULT 'Asia/Kolkata';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""Currency"" TEXT NOT NULL DEFAULT 'INR';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""CheckInTime"" TEXT NOT NULL DEFAULT '14:00';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""CheckOutTime"" TEXT NOT NULL DEFAULT '11:00';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""InvoicePrefix"" TEXT NOT NULL DEFAULT 'INV';",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""RoomStandardTaxRate"" REAL NOT NULL DEFAULT 12.0;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""RoomLuxuryTaxRate"" REAL NOT NULL DEFAULT 18.0;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""LuxuryTaxThreshold"" REAL NOT NULL DEFAULT 7500.0;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""FoodTaxRate"" REAL NOT NULL DEFAULT 5.0;",
            @"ALTER TABLE ""CompanyProfiles"" ADD COLUMN ""ServiceTaxRate"" REAL NOT NULL DEFAULT 18.0;",

            // Premium Booking Journey additions
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""RoomCategoryId"" INTEGER NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""SubTotal"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""TaxAmount"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""EnhancementsTotal"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""GrandTotal"" TEXT NOT NULL DEFAULT '0';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""PaymentGuaranteeType"" TEXT NOT NULL DEFAULT 'PayAtHotel';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""PaymentStatus"" TEXT NOT NULL DEFAULT 'Pending';",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""GuestPreferences"" TEXT NULL;",
            @"ALTER TABLE ""GuestBookings"" ADD COLUMN ""ArrivalEstimatedTime"" TEXT NULL;"
        };

        foreach (var colSql in columnAdditions)
        {
            try
            {
                var (tableName, columnName) = TryParseAddColumn(colSql);
                if (!string.IsNullOrWhiteSpace(tableName) &&
                    !string.IsNullOrWhiteSpace(columnName) &&
                    await ColumnExistsAsync(db, tableName, columnName))
                {
                    continue;
                }

                await db.Database.ExecuteSqlRawAsync(colSql);
            }
            catch
            {
                // Column already exists, ignore
            }
        }

        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_EventRoomBlocks_PropertyId_RoomCategoryId_IsReleased_StartDate_EndDate""
            ON ""EventRoomBlocks"" (""PropertyId"", ""RoomCategoryId"", ""IsReleased"", ""StartDate"", ""EndDate"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_EventSpaces_PropertyId""
            ON ""EventSpaces"" (""PropertyId"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_MeetingBookings_PropertyId_EventSpaceId_StartDateTime""
            ON ""MeetingBookings"" (""PropertyId"", ""EventSpaceId"", ""StartDateTime"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_BanquetEventOrders_PropertyId_VenueSpaceId_EventDate""
            ON ""BanquetEventOrders"" (""PropertyId"", ""VenueSpaceId"", ""EventDate"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_WeddingPlans_PropertyId""
            ON ""WeddingPlans"" (""PropertyId"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_EventMasterAccounts_PropertyId""
            ON ""EventMasterAccounts"" (""PropertyId"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_TransportBookings_PropertyId_Status_ScheduledDateTime""
            ON ""TransportBookings"" (""PropertyId"", ""Status"", ""ScheduledDateTime"");");
        await db.Database.ExecuteSqlRawAsync(@"CREATE INDEX IF NOT EXISTS ""IX_SpecialOccasions_PropertyId_Status_OccasionDate""
            ON ""SpecialOccasions"" (""PropertyId"", ""Status"", ""OccasionDate"");");

        try
        {
            await db.Database.ExecuteSqlRawAsync(@"
                INSERT OR IGNORE INTO ""Tenants"" (""Id"", ""TenantCode"", ""Name"", ""LegalName"", ""Status"", ""CreatedAt"")
                VALUES (1, 'SHARANN-DEMO', 'Sharann Hospitality Demo Tenant', 'Sharann Hospitality Demo Tenant', 'Active', CURRENT_TIMESTAMP);

                INSERT OR IGNORE INTO ""HotelProperties"" (""Id"", ""TenantId"", ""PropertyCode"", ""Name"", ""Status"", ""CreatedAt"")
                VALUES (1, 1, 'SHARANN-PALACE', 'Sharann Luxury Palace', 'Active', CURRENT_TIMESTAMP);
            ");
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[SharannOS Schema] Warning seeding SaaS tenant/property defaults.");
        }

        // Gate 1 Seed Neutral Defaults & Safe Backfill (PropertyId = 1)
        try
        {
            // 1. Seed neutral default venues if none exist
            var venueCountSql = @"SELECT COUNT(1) FROM ""DiningVenues"" WHERE ""PropertyId"" = 1;";
            var connection = db.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = venueCountSql;
                var count = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                if (count == 0)
                {
                    var now = DateTime.UtcNow.ToString("o");
                    var seedVenuesSql = $@"
                        INSERT INTO ""DiningVenues"" (""PropertyId"", ""Name"", ""Code"", ""VenueType"", ""Cuisine"", ""Description"", ""OpeningHoursDisplay"", ""DressCode"", ""Extension"", ""IsActive"", ""SortOrder"", ""CreatedAt"")
                        VALUES 
                        (1, 'In-Room Dining', 'IRD', 1, 'Multi-Cuisine', '24-Hour Palace In-Room Dining Service', '24 Hours', 'Comfort Casual', '301', 1, 1, '{now}'),
                        (1, 'All-Day Dining', 'ALLDAY', 2, 'Multi-Cuisine', 'All-day dining restaurant & breakfast buffet', '06:00 - 23:30', 'Smart Casual', '302', 1, 2, '{now}');
                    ";
                    cmd.CommandText = seedVenuesSql;
                    await cmd.ExecuteNonQueryAsync();

                    // Seed default schedule for IRD (24h) and ALLDAY
                    var seedSchedulesSql = @"
                        INSERT INTO ""VenueOperatingSchedules"" (""VenueId"", ""DayOfWeek"", ""OpeningTime"", ""ClosingTime"", ""LastOrderTime"", ""Is24Hours"", ""IsClosed"")
                        SELECT ""Id"", NULL, '00:00:00', '23:59:59', '23:59:59', 1, 0 FROM ""DiningVenues"" WHERE ""Code"" = 'IRD' AND ""PropertyId"" = 1;
                        INSERT INTO ""VenueOperatingSchedules"" (""VenueId"", ""DayOfWeek"", ""OpeningTime"", ""ClosingTime"", ""LastOrderTime"", ""Is24Hours"", ""IsClosed"")
                        SELECT ""Id"", NULL, '06:00:00', '23:30:00', '23:00:00', 0, 0 FROM ""DiningVenues"" WHERE ""Code"" = 'ALLDAY' AND ""PropertyId"" = 1;
                    ";
                    cmd.CommandText = seedSchedulesSql;
                    await cmd.ExecuteNonQueryAsync();

                    // Seed default menu for IRD and ALLDAY
                    var seedMenusSql = @"
                        INSERT INTO ""DiningMenus"" (""VenueId"", ""Name"", ""MealPeriod"", ""IsActive"", ""SortOrder"")
                        SELECT ""Id"", 'In-Room Dining All-Day Menu', 'All Day', 1, 1 FROM ""DiningVenues"" WHERE ""Code"" = 'IRD' AND ""PropertyId"" = 1;
                        INSERT INTO ""DiningMenus"" (""VenueId"", ""Name"", ""MealPeriod"", ""IsActive"", ""SortOrder"")
                        SELECT ""Id"", 'Restaurant All-Day Menu', 'All Day', 1, 1 FROM ""DiningVenues"" WHERE ""Code"" = 'ALLDAY' AND ""PropertyId"" = 1;
                    ";
                    cmd.CommandText = seedMenusSql;
                    await cmd.ExecuteNonQueryAsync();

                    // Seed default categories for IRD menu
                    var seedCategoriesSql = @"
                        INSERT INTO ""MenuCategories"" (""MenuId"", ""Name"", ""SortOrder"", ""IsActive"")
                        SELECT m.""Id"", 'Appetizers & Starters', 1, 1 
                        FROM ""DiningMenus"" m
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND m.""Name"" = 'In-Room Dining All-Day Menu';

                        INSERT INTO ""MenuCategories"" (""MenuId"", ""Name"", ""SortOrder"", ""IsActive"")
                        SELECT m.""Id"", 'Main Course', 2, 1 
                        FROM ""DiningMenus"" m
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND m.""Name"" = 'In-Room Dining All-Day Menu';

                        INSERT INTO ""MenuCategories"" (""MenuId"", ""Name"", ""SortOrder"", ""IsActive"")
                        SELECT m.""Id"", 'Desserts', 3, 1 
                        FROM ""DiningMenus"" m
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND m.""Name"" = 'In-Room Dining All-Day Menu';

                        INSERT INTO ""MenuCategories"" (""MenuId"", ""Name"", ""SortOrder"", ""IsActive"")
                        SELECT m.""Id"", 'Beverages', 4, 1 
                        FROM ""DiningMenus"" m
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND m.""Name"" = 'In-Room Dining All-Day Menu';
                    ";
                    cmd.CommandText = seedCategoriesSql;
                    await cmd.ExecuteNonQueryAsync();
                }

                // 2. Safe Backfill: Link any legacy FoodItems without VenueId/MenuId/CategoryId
                var backfillSql = @"
                    UPDATE ""FoodItems"" 
                    SET ""VenueId"" = (SELECT ""Id"" FROM ""DiningVenues"" WHERE ""Code"" = 'IRD' AND ""PropertyId"" = 1 LIMIT 1)
                    WHERE ""VenueId"" IS NULL;

                    UPDATE ""FoodItems"" 
                    SET ""MenuId"" = (
                        SELECT m.""Id"" FROM ""DiningMenus"" m
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 LIMIT 1
                    )
                    WHERE ""MenuId"" IS NULL;

                    UPDATE ""FoodItems""
                    SET ""CategoryId"" = (
                        SELECT c.""Id"" FROM ""MenuCategories"" c
                        JOIN ""DiningMenus"" m ON c.""MenuId"" = m.""Id""
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND c.""Name"" = 'Appetizers & Starters' LIMIT 1
                    )
                    WHERE ""CategoryId"" IS NULL AND (""Category"" LIKE '%Starter%' OR ""Category"" LIKE '%Appetizer%');

                    UPDATE ""FoodItems""
                    SET ""CategoryId"" = (
                        SELECT c.""Id"" FROM ""MenuCategories"" c
                        JOIN ""DiningMenus"" m ON c.""MenuId"" = m.""Id""
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND c.""Name"" = 'Desserts' LIMIT 1
                    )
                    WHERE ""CategoryId"" IS NULL AND ""Category"" LIKE '%Dessert%';

                    UPDATE ""FoodItems""
                    SET ""CategoryId"" = (
                        SELECT c.""Id"" FROM ""MenuCategories"" c
                        JOIN ""DiningMenus"" m ON c.""MenuId"" = m.""Id""
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND c.""Name"" = 'Beverages' LIMIT 1
                    )
                    WHERE ""CategoryId"" IS NULL AND (""Category"" LIKE '%Beverage%' OR ""Category"" LIKE '%Drink%');

                    UPDATE ""FoodItems""
                    SET ""CategoryId"" = (
                        SELECT c.""Id"" FROM ""MenuCategories"" c
                        JOIN ""DiningMenus"" m ON c.""MenuId"" = m.""Id""
                        JOIN ""DiningVenues"" v ON m.""VenueId"" = v.""Id""
                        WHERE v.""Code"" = 'IRD' AND v.""PropertyId"" = 1 AND c.""Name"" = 'Main Course' LIMIT 1
                    )
                    WHERE ""CategoryId"" IS NULL;

                    UPDATE ""FoodItems""
                    SET ""BaseFoodType"" = CASE WHEN ""IsVegetarian"" = 1 THEN 1 ELSE 2 END
                    WHERE ""BaseFoodType"" = 1 AND ""IsVegetarian"" = 0;

                    UPDATE ""FoodOrderItems""
                    SET ""BasePrice"" = ""Price""
                    WHERE ""BasePrice"" = '0' OR ""BasePrice"" IS NULL;

                    -- Gate 3 Safe Backfill for KitchenStatus
                    UPDATE ""FoodOrderItems""
                    SET ""KitchenStatus"" = CASE 
                        WHEN (SELECT ""Status"" FROM ""FoodOrders"" WHERE ""FoodOrders"".""Id"" = ""FoodOrderItems"".""FoodOrderId"") IN ('Delivered', 'BilledToRoom') THEN 'Completed'
                        WHEN (SELECT ""Status"" FROM ""FoodOrders"" WHERE ""FoodOrders"".""Id"" = ""FoodOrderItems"".""FoodOrderId"") = 'Ready' THEN 'Ready'
                        WHEN (SELECT ""Status"" FROM ""FoodOrders"" WHERE ""FoodOrders"".""Id"" = ""FoodOrderItems"".""FoodOrderId"") = 'Preparing' THEN 'Preparing'
                        WHEN (SELECT ""Status"" FROM ""FoodOrders"" WHERE ""FoodOrders"".""Id"" = ""FoodOrderItems"".""FoodOrderId"") = 'Cancelled' THEN 'Cancelled'
                        ELSE 'Queued'
                    END
                    WHERE ""KitchenStatus"" IS NULL OR ""KitchenStatus"" = '' OR ""KitchenStatus"" = 'Queued'
                    AND EXISTS (SELECT 1 FROM ""FoodOrders"" WHERE ""FoodOrders"".""Id"" = ""FoodOrderItems"".""FoodOrderId"" AND ""FoodOrders"".""Status"" IN ('Delivered', 'BilledToRoom', 'Ready', 'Preparing', 'Cancelled'));

                    -- Gate 3 Safe Backfill for KitchenStationSnapshot from FoodItem
                    UPDATE ""FoodOrderItems""
                    SET ""KitchenStationSnapshot"" = COALESCE(
                        (SELECT ""KitchenStation"" FROM ""FoodItems"" WHERE ""FoodItems"".""Id"" = ""FoodOrderItems"".""FoodItemId""),
                        'Main Kitchen'
                    )
                    WHERE ""KitchenStationSnapshot"" IS NULL OR ""KitchenStationSnapshot"" = '';

                    -- Gate 3 Safe Semantic CourseType Backfill (Derive from FoodItem Category/Name, default to Unknown)
                    UPDATE ""FoodOrderItems""
                    SET ""CourseType"" = CASE
                        WHEN EXISTS (
                            SELECT 1 FROM ""FoodItems"" fi 
                            WHERE fi.""Id"" = ""FoodOrderItems"".""FoodItemId"" 
                            AND (fi.""Category"" LIKE '%Beverage%' OR fi.""Category"" LIKE '%Drink%' OR fi.""Category"" LIKE '%Bar%' OR fi.""KitchenStation"" = 'Bar')
                        ) THEN 'Beverage'
                        WHEN EXISTS (
                            SELECT 1 FROM ""FoodItems"" fi 
                            WHERE fi.""Id"" = ""FoodOrderItems"".""FoodItemId"" 
                            AND (fi.""Category"" LIKE '%Starter%' OR fi.""Category"" LIKE '%Appetizer%' OR fi.""Category"" LIKE '%Snack%' OR fi.""KitchenStation"" = 'Tandoor')
                        ) THEN 'Starter'
                        WHEN EXISTS (
                            SELECT 1 FROM ""FoodItems"" fi 
                            WHERE fi.""Id"" = ""FoodOrderItems"".""FoodItemId"" 
                            AND (fi.""Category"" LIKE '%Soup%')
                        ) THEN 'Soup'
                        WHEN EXISTS (
                            SELECT 1 FROM ""FoodItems"" fi 
                            WHERE fi.""Id"" = ""FoodOrderItems"".""FoodItemId"" 
                            AND (fi.""Category"" LIKE '%Dessert%' OR fi.""KitchenStation"" IN ('Pastry', 'Bakery'))
                        ) THEN 'Dessert'
                        WHEN EXISTS (
                            SELECT 1 FROM ""FoodItems"" fi 
                            WHERE fi.""Id"" = ""FoodOrderItems"".""FoodItemId"" 
                            AND (fi.""Category"" LIKE '%Main%' OR fi.""Category"" LIKE '%Curry%' OR fi.""Category"" LIKE '%Rice%' OR fi.""Category"" LIKE '%Bread%')
                        ) THEN 'Main'
                        ELSE 'Unknown'
                    END
                    WHERE ""CourseType"" IS NULL OR ""CourseType"" = '' OR ""CourseType"" = 'Unknown';
                ";
                cmd.CommandText = backfillSql;
                await cmd.ExecuteNonQueryAsync();

                // Master Image-Led Upgrade: Assign photography to default venues and curated food items if empty
                var imageUpgradeSql = @"
                    UPDATE ""DiningVenues"" SET ""ImagePath"" = '/uploads/venues/in-room-dining.jpg' WHERE ""Code"" = 'IRD' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '');
                    UPDATE ""DiningVenues"" SET ""ImagePath"" = '/uploads/venues/maharaja.jpg' WHERE ""Code"" = 'ALLDAY' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '');

                    INSERT OR IGNORE INTO ""DiningVenues"" (""PropertyId"", ""Name"", ""Code"", ""VenueType"", ""Cuisine"", ""Description"", ""OpeningHoursDisplay"", ""DressCode"", ""Extension"", ""IsActive"", ""SortOrder"", ""CreatedAt"", ""ImagePath"")
                    VALUES 
                    (1, 'Royal Café & Patisserie', 'ROYALCAFE', 7, 'French Patisserie & High Tea', 'Artisanal baked delicacies, single-origin coffees and afternoon tea in luxury lounge', '08:00 - 22:00', 'Smart Casual', '303', 1, 3, CURRENT_TIMESTAMP, '/uploads/venues/royal-cafe.jpg');

                    INSERT OR IGNORE INTO ""DiningVenues"" (""PropertyId"", ""Name"", ""Code"", ""VenueType"", ""Cuisine"", ""Description"", ""OpeningHoursDisplay"", ""DressCode"", ""Extension"", ""IsActive"", ""SortOrder"", ""CreatedAt"", ""ImagePath"")
                    VALUES 
                    (1, 'The Verandah Fine Dining', 'VERANDAH', 3, 'Royal Indian & Awadhi', 'Open-air courtyard fine dining under starlit palace arches', '19:00 - 23:30', 'Formal / Traditional', '304', 1, 4, CURRENT_TIMESTAMP, NULL);

                    INSERT OR IGNORE INTO ""DiningTables"" (""PropertyId"", ""DiningVenueId"", ""TableCode"", ""DisplayName"", ""IsEnabled"", ""QrKeyVersion"", ""CreatedAt"")
                    SELECT 1, ""Id"", 'T12', 'Table 12', 1, 1, CURRENT_TIMESTAMP
                    FROM ""DiningVenues""
                    WHERE ""Code"" = 'ALLDAY' AND ""PropertyId"" = 1;

                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/paneer-tikka.jpg' WHERE ""Name"" LIKE '%Paneer Tikka%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/chicken-seekh-kebab.jpg' WHERE (""Name"" LIKE '%Chicken Tikka%' OR ""Name"" LIKE '%Seekh Kebab%') AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/dal-makhani.jpg' WHERE (""Name"" LIKE '%Dal Tadka%' OR ""Name"" LIKE '%Dal Makhani%') AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/butter-chicken.jpg' WHERE (""Name"" LIKE '%Butter%' OR ""Name"" LIKE '%Paneer Butter%') AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/masala-tea.jpg' WHERE ""Name"" LIKE '%Masala Tea%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/gulab-jamun.jpg' WHERE ""Name"" LIKE '%Gulab Jamun%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/eggs-benedict.jpg' WHERE ""Name"" LIKE '%Aloo Paratha%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/spring-rolls.jpg' WHERE ""Name"" LIKE '%Hara Bhara%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/crispy-calamari.jpg' WHERE ""Name"" LIKE '%Veg Sandwich%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');
                    UPDATE ""FoodItems"" SET ""ImagePath"" = '/uploads/food/grilled-salmon.jpg' WHERE ""Name"" LIKE '%Laal Maas%' AND (""ImagePath"" IS NULL OR ""ImagePath"" = '' OR ""ImagePath"" LIKE '/images/%');

                    UPDATE ""FoodItems"" SET ""IsSoldOut"" = 1 WHERE ""Name"" LIKE '%Laal Maas%';
                    UPDATE ""FoodItems"" SET ""IsArchived"" = 1 WHERE ""Name"" LIKE '%Kids Mini Meal%';
                ";
                cmd.CommandText = imageUpgradeSql;
                await cmd.ExecuteNonQueryAsync();

                // Gate 5 Luxury Room Operations & F&B Entitlements Seeding & Backfill
                var gate5Sql = @"
                    -- Explicit Property 1 Breakfast Configuration
                    INSERT OR IGNORE INTO ""PropertyBreakfastSettings"" 
                    (""PropertyId"", ""AdultExtraBreakfastRate"", ""ChildExtraBreakfastRate"", ""ChildComplimentaryAgeLimit"", ""ChildChargeableMaxAge"", ""DefaultBreakfastVenueId"", ""UpdatedAt"", ""UpdatedBy"")
                    VALUES (1, '1250', '650', 5, 12, (SELECT ""Id"" FROM ""DiningVenues"" WHERE ""Code"" = 'ALLDAY' LIMIT 1), CURRENT_TIMESTAMP, 'System');

                    -- Explicit Property 1 Room Categories
                    INSERT OR IGNORE INTO ""RoomCategories"" 
                    (""PropertyId"", ""CategoryName"", ""ShortCode"", ""Description"", ""BedType"", ""BasePrice"", ""StandardOccupancy"", ""MaxAdults"", ""MaxChildren"", ""AreaSqFt"", ""AreaSqM"", ""ViewType"", ""SmokingPolicy"", ""AccessibilityNotes"", ""ClubEligible"", ""UpgradeRank"", ""HeroImage"", ""BedroomImage"", ""BathroomImage"", ""ViewImage"", ""LivingImage"", ""FloorPlanImage"", ""IsActive"", ""SortOrder"", ""CreatedAt"", ""UpdatedAt"")
                    VALUES 
                    (1, 'Deluxe Palace Room', 'DELUXE', 'Sumptuous sanctuary featuring heritage Rajasthani jharokha architecture, carved teak furnishings, and tranquil courtyard vistas.', 'King Bed', '42000', 2, 3, 2, 450, 42, 'Courtyard Garden', 'Non-Smoking', 'Wheelchair accessible, roll-in shower, wide doorways', 0, 1, '/uploads/rooms/categories/deluxe-hero.jpg', '/uploads/rooms/categories/deluxe-bed.jpg', '/uploads/rooms/categories/deluxe-bath.jpg', '/uploads/rooms/categories/deluxe-view.jpg', '/uploads/rooms/categories/deluxe-living.jpg', '', 1, 1, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    (1, 'Premier Heritage Chamber', 'HERITAGE', 'Expansive royal chamber overlooking illuminated palace gardens with authentic hand-painted frescoes and Italian marble bath.', 'King Bed', '75000', 2, 3, 2, 650, 60, 'Palace Gardens', 'Non-Smoking', 'Step-free entry, accessible vanity, grab rails', 0, 2, '/uploads/rooms/categories/heritage-hero.jpg', '/uploads/rooms/categories/heritage-bed.jpg', '/uploads/rooms/categories/heritage-bath.jpg', '/uploads/rooms/categories/heritage-view.jpg', '/uploads/rooms/categories/heritage-living.jpg', '', 1, 2, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    (1, 'Royal Palace Suite', 'ROYAL', 'Majestic suite with separate receiving parlor, royal diwan seating, Lake Pichola panorama, and 24-hour dedicated butler service.', 'King Bed', '125000', 2, 3, 2, 1150, 107, 'Lake Pichola Panorama', 'Designated Balcony Smoking', 'Elevator proximity, step-free luxury bath and parlor', 1, 3, '/uploads/rooms/categories/royal-hero.jpg', '/uploads/rooms/categories/royal-bed.jpg', '/uploads/rooms/categories/royal-bath.jpg', '/uploads/rooms/categories/royal-view.jpg', '/uploads/rooms/categories/royal-living.jpg', '', 1, 3, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    (1, 'Jodhpur Terrace Suite', 'TERRACE', 'Palatial terrace suite with private stone pavilion, open-sky plunge tub, and sweeping views of Mehrangarh-style ramparts.', 'King Bed', '98000', 2, 3, 2, 920, 85, 'Fort & Sunset Panorama', 'Non-Smoking', 'Ramped terrace threshold, wheelchair accessible living area', 1, 3, '/uploads/rooms/categories/terrace-hero.jpg', '/uploads/rooms/categories/terrace-bed.jpg', '/uploads/rooms/categories/terrace-bath.jpg', '/uploads/rooms/categories/terrace-view.jpg', '/uploads/rooms/categories/terrace-living.jpg', '', 1, 4, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    (1, 'Grand Presidential Residence', 'PRESIDENTIAL', 'The pinnacle of luxury: multi-bedroom sovereign residence with private elevator, formal dining salon, and bulletproof glass panoramic gallery.', 'King Bed', '350000', 4, 6, 4, 2800, 260, '360 Royal Panoramic View', 'Designated Cigar Lounge', 'Fully accessible master suite, private elevator, carer suite', 1, 4, '/uploads/rooms/categories/presidential-hero.jpg', '/uploads/rooms/categories/presidential-bed.jpg', '/uploads/rooms/categories/presidential-bath.jpg', '/uploads/rooms/categories/presidential-view.jpg', '/uploads/rooms/categories/presidential-living.jpg', '', 1, 5, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);

                    -- Explicit RoomCategory Backfill for existing 6 Physical Rooms
                    UPDATE ""Room"" 
                    SET ""RoomCategoryId"" = (SELECT ""Id"" FROM ""RoomCategories"" WHERE ""ShortCode"" = 'ROYAL' AND ""PropertyId"" = 1)
                    WHERE ""ID"" = 1 AND (""RoomCategoryId"" IS NULL OR ""RoomCategoryId"" = 0);

                    UPDATE ""Room"" 
                    SET ""RoomCategoryId"" = (SELECT ""Id"" FROM ""RoomCategories"" WHERE ""ShortCode"" = 'HERITAGE' AND ""PropertyId"" = 1)
                    WHERE ""ID"" = 2 AND (""RoomCategoryId"" IS NULL OR ""RoomCategoryId"" = 0);

                    UPDATE ""Room"" 
                    SET ""RoomCategoryId"" = (SELECT ""Id"" FROM ""RoomCategories"" WHERE ""ShortCode"" = 'DELUXE' AND ""PropertyId"" = 1)
                    WHERE (""ID"" = 3 OR ""ID"" = 4) AND (""RoomCategoryId"" IS NULL OR ""RoomCategoryId"" = 0);

                    UPDATE ""Room"" 
                    SET ""RoomCategoryId"" = (SELECT ""Id"" FROM ""RoomCategories"" WHERE ""ShortCode"" = 'TERRACE' AND ""PropertyId"" = 1)
                    WHERE ""ID"" = 5 AND (""RoomCategoryId"" IS NULL OR ""RoomCategoryId"" = 0);

                    UPDATE ""Room"" 
                    SET ""RoomCategoryId"" = (SELECT ""Id"" FROM ""RoomCategories"" WHERE ""ShortCode"" = 'PRESIDENTIAL' AND ""PropertyId"" = 1)
                    WHERE ""ID"" = 6 AND (""RoomCategoryId"" IS NULL OR ""RoomCategoryId"" = 0);

                    -- Explicit PropertyId = 1 Backfill for legacy physical rooms
                    UPDATE ""Room"" SET ""PropertyId"" = 1 WHERE ""PropertyId"" IS NULL OR ""PropertyId"" = 0;
                    UPDATE ""Room"" SET ""QrKeyVersion"" = 1 WHERE ""QrKeyVersion"" IS NULL OR ""QrKeyVersion"" = 0;
                    UPDATE ""CheckIns"" SET ""PropertyId"" = 1 WHERE ""PropertyId"" IS NULL OR ""PropertyId"" = 0;
                    UPDATE ""GuestBookings"" SET ""PropertyId"" = 1 WHERE ""PropertyId"" IS NULL OR ""PropertyId"" = 0;
                ";
                cmd.CommandText = gate5Sql;
                await cmd.ExecuteNonQueryAsync();
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[SharannOS Schema] Warning seeding neutral default dining venues or backfilling.");
        }

        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_CompanyProfiles_PropertyId\" ON \"CompanyProfiles\" (\"PropertyId\");");
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[SharannOS Schema] Property profiles require deduplication before the unique index can be created.");
        }

        logger?.LogInformation("[SharannOS Schema] Verified and upgraded database schema successfully.");
    }

    private static async Task<bool> HasApplicationTablesAsync(ApplicationDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State == System.Data.ConnectionState.Closed;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true
                ? "SELECT COUNT(1) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'"
                : "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name <> '__EFMigrationsHistory'";
            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt32(result) > 0;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<bool> HasMigrationHistoryAsync(ApplicationDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State == System.Data.ConnectionState.Closed;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true
                ? "SELECT COUNT(1) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = '__EFMigrationsHistory'"
                : "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt32(result) > 0;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static Task EnsureBookingSourceSqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('GuestBookings', 'Source') IS NULL
                ALTER TABLE [GuestBookings] ADD [Source] nvarchar(30) NOT NULL DEFAULT N'Unknown';");
    }

    private static Task EnsureTransportPropertySqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('TransportBookings', 'PropertyId') IS NULL
                ALTER TABLE [TransportBookings] ADD [PropertyId] int NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TransportBookings_PropertyId_Status_ScheduledDateTime' AND object_id = OBJECT_ID('TransportBookings'))
                CREATE INDEX [IX_TransportBookings_PropertyId_Status_ScheduledDateTime]
                ON [TransportBookings] ([PropertyId], [Status], [ScheduledDateTime]);");
    }

    private static Task EnsureOccasionPropertySqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('SpecialOccasions', 'PropertyId') IS NULL
                ALTER TABLE [SpecialOccasions] ADD [PropertyId] int NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SpecialOccasions_PropertyId_Status_OccasionDate' AND object_id = OBJECT_ID('SpecialOccasions'))
                CREATE INDEX [IX_SpecialOccasions_PropertyId_Status_OccasionDate]
                ON [SpecialOccasions] ([PropertyId], [Status], [OccasionDate]);");
    }

    private static Task EnsureMicePropertySqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('EventSpaces', 'PropertyId') IS NULL
                ALTER TABLE [EventSpaces] ADD [PropertyId] int NOT NULL CONSTRAINT [DF_EventSpaces_PropertyId] DEFAULT (1);
            IF COL_LENGTH('MeetingBookings', 'PropertyId') IS NULL
                ALTER TABLE [MeetingBookings] ADD [PropertyId] int NOT NULL CONSTRAINT [DF_MeetingBookings_PropertyId] DEFAULT (1);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventSpaces_PropertyId' AND object_id = OBJECT_ID('EventSpaces'))
                CREATE INDEX [IX_EventSpaces_PropertyId] ON [EventSpaces] ([PropertyId]);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_MeetingBookings_PropertyId_EventSpaceId_StartDateTime' AND object_id = OBJECT_ID('MeetingBookings'))
                CREATE INDEX [IX_MeetingBookings_PropertyId_EventSpaceId_StartDateTime]
                ON [MeetingBookings] ([PropertyId], [EventSpaceId], [StartDateTime]);");
    }

    private static Task EnsureBanquetPropertySqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('BanquetEventOrders', 'PropertyId') IS NULL
                ALTER TABLE [BanquetEventOrders] ADD [PropertyId] int NOT NULL CONSTRAINT [DF_BanquetEventOrders_PropertyId] DEFAULT (1);
            IF COL_LENGTH('WeddingPlans', 'PropertyId') IS NULL
                ALTER TABLE [WeddingPlans] ADD [PropertyId] int NOT NULL CONSTRAINT [DF_WeddingPlans_PropertyId] DEFAULT (1);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BanquetEventOrders_PropertyId_VenueSpaceId_EventDate' AND object_id = OBJECT_ID('BanquetEventOrders'))
                CREATE INDEX [IX_BanquetEventOrders_PropertyId_VenueSpaceId_EventDate]
                ON [BanquetEventOrders] ([PropertyId], [VenueSpaceId], [EventDate]);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_WeddingPlans_PropertyId' AND object_id = OBJECT_ID('WeddingPlans'))
                CREATE INDEX [IX_WeddingPlans_PropertyId] ON [WeddingPlans] ([PropertyId]);");
    }

    private static Task EnsureEventAccountPropertySqlServerAsync(ApplicationDbContext db)
    {
        if (db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) != true)
            return Task.CompletedTask;

        return db.Database.ExecuteSqlRawAsync(@"
            IF COL_LENGTH('EventMasterAccounts', 'PropertyId') IS NULL
                ALTER TABLE [EventMasterAccounts] ADD [PropertyId] int NOT NULL CONSTRAINT [DF_EventMasterAccounts_PropertyId] DEFAULT (1);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_EventMasterAccounts_PropertyId' AND object_id = OBJECT_ID('EventMasterAccounts'))
                CREATE INDEX [IX_EventMasterAccounts_PropertyId] ON [EventMasterAccounts] ([PropertyId]);");
    }

    private static async Task EnsureCurrentSqliteModelTablesAsync(ApplicationDbContext db, ILogger? logger)
    {
        var createScript = db.Database.GenerateCreateScript();
        var statements = createScript
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(statement => statement.Trim())
            .Where(statement => statement.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase) ||
                                statement.StartsWith("CREATE INDEX", StringComparison.OrdinalIgnoreCase) ||
                                statement.StartsWith("CREATE UNIQUE INDEX", StringComparison.OrdinalIgnoreCase))
            .Select(statement => statement
                .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (statements.Count == 0)
        {
            return;
        }

        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            foreach (var statement in statements)
            {
                try
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = statement + ";";
                    await command.ExecuteNonQueryAsync();
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "[SharannOS Schema] Skipped idempotent current-model SQLite DDL statement.");
                }
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static (string TableName, string ColumnName) TryParseAddColumn(string sql)
    {
        var parts = sql.Split('"');
        return parts.Length >= 4 ? (parts[1], parts[3]) : (string.Empty, string.Empty);
    }

    private static async Task<bool> ColumnExistsAsync(ApplicationDbContext db, string tableName, string columnName)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $@"PRAGMA table_info(""{tableName.Replace("\"", "\"\"")}"");";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                if (reader["name"] is string existingName &&
                    string.Equals(existingName, columnName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task EnsureCurrentSqlServerModelTablesAsync(ApplicationDbContext db, ILogger? logger)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync();
        }

        try
        {
            var existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'";
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    existingTables.Add(reader.GetString(0));
                }
            }

            var createScript = db.Database.GenerateCreateScript();
            var batches = createScript.Split(new[] { "\r\nGO\r\n", "\nGO\n", ";" }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var batch in batches)
            {
                var trimmed = batch.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                if (trimmed.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
                {
                    var tableName = ExtractSqlServerTableName(trimmed);
                    if (!string.IsNullOrEmpty(tableName) && existingTables.Contains(tableName))
                    {
                        continue;
                    }
                }

                try
                {
                    await using var cmd = connection.CreateCommand();
                    cmd.CommandText = trimmed;
                    await cmd.ExecuteNonQueryAsync();
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "[SharannOS Schema] Handled idempotent SQL Server DDL statement.");
                }
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static string ExtractSqlServerTableName(string sql)
    {
        var parts = sql.Split(new[] { ' ', '\t', '\r', '\n', '(' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && parts[0].Equals("CREATE", StringComparison.OrdinalIgnoreCase) && parts[1].Equals("TABLE", StringComparison.OrdinalIgnoreCase))
        {
            var raw = parts[2].Trim('[', ']', '"');
            if (raw.Contains('.'))
            {
                var sub = raw.Split('.');
                return sub[^1].Trim('[', ']', '"');
            }
            return raw;
        }
        return string.Empty;
    }
}
