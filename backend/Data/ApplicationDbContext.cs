using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.Data
{
    public class ApplicationDbContext
        : IdentityDbContext<ApplicationUsers, IdentityRole, string>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        // ================= DbSets =================
        public DbSet<Room> Room { get; set; }
        public DbSet<CompanyProfile> CompanyProfiles { get; set; }
        public DbSet<CheckIn> CheckIns { get; set; }
        public DbSet<Purchase> Purchases { get; set; }
        public DbSet<PurchaseItem> PurchaseItems { get; set; }
        public DbSet<GuestBooking> GuestBookings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Reservations.InventoryHold> InventoryHolds { get; set; }
        public DbSet<Dotnetdashboard.Domain.Reservations.ReservationPaymentIntent> ReservationPaymentIntents { get; set; }
        public DbSet<Dotnetdashboard.Domain.Reservations.ReservationPaymentCapture> ReservationPaymentCaptures { get; set; }
        public DbSet<Dotnetdashboard.Domain.Reservations.ReservationRefund> ReservationRefunds { get; set; }
        public DbSet<Dotnetdashboard.Domain.Reservations.ReservationAmendmentRequest> ReservationAmendmentRequests { get; set; }
        public DbSet<Dotnetdashboard.Domain.Finance.PaymentWebhookInbox> PaymentWebhookInbox { get; set; }
        public DbSet<FoodItem> FoodItems { get; set; }
        public DbSet<FoodOrder> FoodOrders { get; set; }
        public DbSet<FoodOrderItem> FoodOrderItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.DiningVenue> DiningVenues { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.DiningTable> DiningTables { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.VenueOperatingSchedule> VenueOperatingSchedules { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.DiningMenu> DiningMenus { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.MenuCategory> MenuCategories { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.MenuItemModifierGroup> MenuItemModifierGroups { get; set; }
        public DbSet<Dotnetdashboard.Domain.Dining.MenuItemModifierOption> MenuItemModifierOptions { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.RoomOperation> RoomOperations { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.StayPayment> StayPayments { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.StayDeparture> StayDepartures { get; set; }
        public DbSet<Dotnetdashboard.Domain.Finance.Folio> Folios { get; set; }
        public DbSet<Dotnetdashboard.Domain.Finance.FolioItem> FolioItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Finance.Invoice> Invoices { get; set; }
        public DbSet<Dotnetdashboard.Domain.Finance.InvoiceItem> InvoiceItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.HousekeepingTask> HousekeepingTasks { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.MaintenanceRoomBlock> MaintenanceRoomBlocks { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.HotelAuditLog> HotelAuditLogs { get; set; }
        public DbSet<Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings> PropertyFeatureSettings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Configuration.PropertyServiceCatalogItem> PropertyServiceCatalogItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Configuration.PropertyBookingEnhancement> PropertyBookingEnhancements { get; set; }
        public DbSet<Dotnetdashboard.Domain.Configuration.PropertyLaundryItem> PropertyLaundryItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.BookingEnhancementSnapshot> BookingEnhancementSnapshots { get; set; }
        public DbSet<Dotnetdashboard.Domain.Crm.GuestProfile> GuestProfiles { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.GuestServiceRequest> GuestServiceRequests { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.ConciergeRequest> ConciergeRequests { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.LuggageRecord> LuggageRecords { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.LaundryOrder> LaundryOrders { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.MinibarConsumption> MinibarConsumptions { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.TransportBooking> TransportBookings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.WakeUpCall> WakeUpCalls { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.WakeUpCallAttempt> WakeUpCallAttempts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.LostAndFoundItem> LostAndFoundItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.SpecialOccasion> SpecialOccasions { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.GuestComplaint> GuestComplaints { get; set; }

        // Phase 4 Commercial Operations
        public DbSet<Dotnetdashboard.Domain.Wellness.SpaTreatmentRoom> SpaTreatmentRooms { get; set; }
        public DbSet<Dotnetdashboard.Domain.Wellness.SpaTherapist> SpaTherapists { get; set; }
        public DbSet<Dotnetdashboard.Domain.Wellness.SpaServiceItem> SpaServiceItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Wellness.SpaBooking> SpaBookings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Wellness.SalonServiceItem> SalonServiceItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Wellness.SalonBooking> SalonBookings { get; set; }

        public DbSet<Dotnetdashboard.Domain.Operations.ValetParkingRecord> ValetParkingRecords { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.RecreationFacility> RecreationFacilities { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.PoolPass> PoolPasses { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.BusinessCenterBooking> BusinessCenterBookings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.LoungeAccessRecord> LoungeAccessRecords { get; set; }

        public DbSet<Dotnetdashboard.Domain.Events.EventSpace> EventSpaces { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.MeetingBooking> MeetingBookings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.MeetingPackage> MeetingPackages { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.MeetingAvRequirement> MeetingAvRequirements { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.BanquetEventOrder> BanquetEventOrders { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.BanquetDepartmentTask> BanquetDepartmentTasks { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.WeddingPlan> WeddingPlans { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.WeddingEventSegment> WeddingEventSegments { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.EventRoomBlock> EventRoomBlocks { get; set; }

        public DbSet<Dotnetdashboard.Domain.Events.EventMasterAccount> EventMasterAccounts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.EventFolio> EventFolios { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.EventFolioItem> EventFolioItems { get; set; }
        public DbSet<Dotnetdashboard.Domain.Events.EventDeposit> EventDeposits { get; set; }

        public DbSet<Dotnetdashboard.Domain.Corporate.CorporateAccount> CorporateAccounts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Corporate.CorporateContact> CorporateContacts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Corporate.CorporateContractedRate> CorporateContractedRates { get; set; }
        public DbSet<Dotnetdashboard.Domain.Corporate.CityLedgerTransferRecord> CityLedgerTransferRecords { get; set; }
        public DbSet<Dotnetdashboard.Domain.Corporate.CityLedgerInvoice> CityLedgerInvoices { get; set; }

        public DbSet<Dotnetdashboard.Domain.Audit.HotelBusinessDate> HotelBusinessDates { get; set; }
        public DbSet<Dotnetdashboard.Domain.Audit.BusinessDateCloseSnapshot> BusinessDateCloseSnapshots { get; set; }

        // Gate 5 Luxury Room Operations & F&B Entitlements
        public DbSet<Dotnetdashboard.Models.Room.RoomCategory> RoomCategories { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.PropertyBreakfastSettings> PropertyBreakfastSettings { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.DailyBreakfastLog> DailyBreakfastLogs { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.RoomUpgradeRecord> RoomUpgradeRecords { get; set; }
        public DbSet<Dotnetdashboard.Domain.Operations.OperationalAttentionItem> OperationalAttentionItems { get; set; }

        // Hotel Automation & Communication Engine
        public DbSet<Dotnetdashboard.Domain.Automation.AutomationEvent> AutomationEvents { get; set; }
        public DbSet<Dotnetdashboard.Domain.Automation.AutomationRule> AutomationRules { get; set; }
        public DbSet<Dotnetdashboard.Domain.Automation.AutomationExecution> AutomationExecutions { get; set; }
        public DbSet<Dotnetdashboard.Domain.Automation.CommunicationMessage> CommunicationMessages { get; set; }
        public DbSet<Dotnetdashboard.Domain.Automation.DocumentArtifact> DocumentArtifacts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Automation.DeliveryAttempt> DeliveryAttempts { get; set; }
        public DbSet<Dotnetdashboard.Domain.Tenancy.Tenant> Tenants { get; set; }
        public DbSet<Dotnetdashboard.Domain.Tenancy.HotelProperty> HotelProperties { get; set; }
        public DbSet<Dotnetdashboard.Domain.Tenancy.UserPropertyAccess> UserPropertyAccesses { get; set; }
        public DbSet<Dotnetdashboard.Domain.Realtime.StaffNotification> StaffNotifications { get; set; }
        public DbSet<Dotnetdashboard.Domain.Realtime.StaffNotificationReceipt> StaffNotificationReceipts { get; set; }

        // ================= Model Config =================
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Dotnetdashboard.Domain.Events.EventRoomBlock>(entity =>
            {
                entity.HasIndex(block => new { block.PropertyId, block.RoomCategoryId, block.IsReleased, block.StartDate, block.EndDate });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Reservations.InventoryHold>(entity =>
            {
                entity.HasKey(hold => hold.Id);
                entity.Property(hold => hold.Id).HasMaxLength(32);
                entity.Property(hold => hold.Status).HasMaxLength(16);
                entity.Property(hold => hold.QuotedTotal).HasPrecision(18, 2);
                entity.HasIndex(hold => new { hold.PropertyId, hold.RoomCategoryId, hold.Status, hold.ExpiresAtUtc });
                entity.HasIndex(hold => hold.GuestBookingId);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Reservations.ReservationPaymentIntent>(entity =>
            {
                entity.HasKey(intent => intent.Id);
                entity.Property(intent => intent.Id).HasMaxLength(32);
                entity.Property(intent => intent.Amount).HasPrecision(18, 2);
                entity.HasIndex(intent => intent.InventoryHoldId).IsUnique();
                entity.HasIndex(intent => intent.ProviderOrderId).IsUnique();
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Reservations.ReservationPaymentCapture>(entity =>
            {
                entity.Property(capture => capture.Amount).HasPrecision(18, 2);
                entity.HasIndex(capture => capture.ProviderPaymentId).IsUnique();
                entity.HasIndex(capture => capture.PaymentIntentId);
                entity.HasIndex(capture => capture.GuestBookingId);
            });
            modelBuilder.Entity<Dotnetdashboard.Domain.Reservations.ReservationRefund>(entity =>
            {
                entity.HasKey(refund => refund.Id);
                entity.Property(refund => refund.Amount).HasPrecision(18, 2);
                entity.HasIndex(refund => refund.ProviderRefundId).IsUnique();
                entity.HasIndex(refund => new { refund.CaptureId, refund.Status });
                entity.HasIndex(refund => new { refund.PropertyId, refund.CompletedAtUtc });
            });
            modelBuilder.Entity<Dotnetdashboard.Domain.Reservations.ReservationAmendmentRequest>(entity =>
            {
                entity.HasKey(request => request.Id);
                entity.Property(request => request.Id).HasMaxLength(32);
                entity.Property(request => request.OriginalTotal).HasPrecision(18, 2);
                entity.Property(request => request.ProposedTotal).HasPrecision(18, 2);
                entity.HasIndex(request => new { request.PropertyId, request.Status, request.RequestedAtUtc });
                entity.HasIndex(request => new { request.BookingId, request.Status });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Finance.PaymentWebhookInbox>(entity =>
            {
                entity.HasKey(webhook => webhook.Id);
                entity.Property(webhook => webhook.Id).HasMaxLength(64);
                entity.Property(webhook => webhook.Provider).HasMaxLength(32);
                entity.Property(webhook => webhook.ProcessingStatus).HasMaxLength(32);
                entity.HasIndex(webhook => new { webhook.Provider, webhook.OrderId, webhook.ReceivedAtUtc });
                entity.HasIndex(webhook => new { webhook.ProcessingStatus, webhook.ReceivedAtUtc });
            });

            modelBuilder.Entity<ApplicationUsers>(entity =>
            {
                entity.HasIndex(e => e.TenantId);
                entity.HasIndex(e => e.LastSelectedPropertyId);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Tenancy.Tenant>(entity =>
            {
                entity.HasIndex(e => e.TenantCode).IsUnique();
                entity.Property(e => e.Status).HasMaxLength(30);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Tenancy.HotelProperty>(entity =>
            {
                entity.HasIndex(e => new { e.TenantId, e.PropertyCode }).IsUnique();
                entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Tenancy.UserPropertyAccess>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.PropertyId }).IsUnique();
                entity.HasIndex(e => new { e.TenantId, e.PropertyId });
                entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Property).WithMany().HasForeignKey(e => e.PropertyId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<CompanyProfile>(entity =>
            {
                entity.HasIndex(e => e.PropertyId).IsUnique();
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Crm.GuestProfile>(entity =>
            {
                entity.HasIndex(e => e.TenantId);
                entity.HasIndex(e => new { e.TenantId, e.MobileNo });
                entity.HasIndex(e => new { e.TenantId, e.Email });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Automation.AutomationExecution>(e =>
            {
                e.HasIndex(x => x.IdempotencyKey);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Automation.DocumentArtifact>(e =>
            {
                e.HasIndex(x => x.SecureToken).IsUnique();
                e.HasIndex(x => new { x.DocumentType, x.EntityId });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Automation.CommunicationMessage>(e =>
            {
                e.HasOne(m => m.Execution)
                 .WithMany(ex => ex.Messages)
                 .HasForeignKey(m => m.ExecutionId)
                 .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Automation.DeliveryAttempt>(e =>
            {
                e.HasOne(a => a.CommunicationMessage)
                 .WithMany(m => m.Attempts)
                 .HasForeignKey(a => a.CommunicationMessageId)
                 .OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.RoomOperation>().HasOne<Room>().WithOne().HasForeignKey<Dotnetdashboard.Domain.Operations.RoomOperation>(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.StayDeparture>().HasOne<CheckIn>().WithOne().HasForeignKey<Dotnetdashboard.Domain.Operations.StayDeparture>(x => x.CheckInId).OnDelete(DeleteBehavior.Restrict);

            // ----- CheckIn Decimal Precision -----
            modelBuilder.Entity<CheckIn>(entity =>
            {
                entity.Property(e => e.TotalAmount)
                      .HasPrecision(18, 2);

                entity.Property(e => e.AdvancePaid)
                      .HasPrecision(18, 2);
            });

            modelBuilder.Entity<Purchase>(entity =>
            {
                entity.Property(e => e.SubTotal).HasPrecision(18, 2);
                entity.Property(e => e.TaxTotal).HasPrecision(18, 2);
                entity.Property(e => e.DiscountTotal).HasPrecision(18, 2);
                entity.Property(e => e.OtherCharges).HasPrecision(18, 2);
                entity.Property(e => e.Total).HasPrecision(18, 2);
                entity.Property(e => e.AmountPaid).HasPrecision(18, 2);
                entity.HasIndex(e => new { e.PropertyId, e.Supplier, e.PurchaseInvoiceNo });
                entity.HasIndex(e => new { e.PropertyId, e.PaymentStatus, e.DueDate });

                entity.HasMany(e => e.Items)
                      .WithOne(e => e.Purchase)
                      .HasForeignKey(e => e.PurchaseId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PurchaseItem>(entity =>
            {
                entity.Property(e => e.Quantity).HasPrecision(18, 2);
                entity.Property(e => e.Rate).HasPrecision(18, 2);
                entity.Property(e => e.Discount).HasPrecision(18, 2);
                entity.Property(e => e.Tax).HasPrecision(18, 2);
                entity.Property(e => e.Amount).HasPrecision(18, 2);
            });

            modelBuilder.Entity<FoodItem>(entity =>
            {
                entity.Property(e => e.Price).HasPrecision(18, 2);
                entity.HasMany(e => e.ModifierGroups).WithOne(e => e.FoodItem).HasForeignKey(e => e.FoodItemId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Configuration.PropertyServiceCatalogItem>(entity =>
            {
                entity.HasIndex(e => new { e.PropertyId, e.Code }).IsUnique();
                entity.HasIndex(e => e.PropertyId);
                entity.Property(e => e.BasePrice).HasPrecision(18, 2);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.DiningVenue>(entity =>
            {
                entity.HasIndex(e => new { e.PropertyId, e.Code }).IsUnique();
                entity.Property(e => e.ImagePath).HasMaxLength(500);
                entity.HasMany(e => e.Schedules).WithOne(e => e.Venue).HasForeignKey(e => e.VenueId).OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(e => e.Menus).WithOne(e => e.Venue).HasForeignKey(e => e.VenueId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.DiningTable>(entity =>
            {
                entity.HasIndex(e => new { e.PropertyId, e.DiningVenueId, e.TableCode }).IsUnique();
                entity.HasOne(e => e.DiningVenue).WithMany().HasForeignKey(e => e.DiningVenueId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.DiningMenu>(entity =>
            {
                entity.HasMany(e => e.Categories).WithOne(e => e.Menu).HasForeignKey(e => e.MenuId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.MenuCategory>(entity =>
            {
                entity.HasMany(e => e.Items).WithOne(e => e.MenuCategory).HasForeignKey(e => e.CategoryId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.MenuItemModifierGroup>(entity =>
            {
                entity.HasMany(e => e.Options).WithOne(e => e.Group).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Dining.MenuItemModifierOption>(entity =>
            {
                entity.Property(e => e.PriceDelta).HasPrecision(18, 2);
            });

            modelBuilder.Entity<FoodOrder>(entity =>
            {
                entity.Property(e => e.SubTotal).HasPrecision(18, 2);
                entity.Property(e => e.ServiceCharge).HasPrecision(18, 2);
                entity.Property(e => e.TotalAmount).HasPrecision(18, 2);

                entity.Property(e => e.AssignedRunnerName).HasMaxLength(150);
                entity.HasMany(e => e.Items)
                      .WithOne(e => e.FoodOrder)
                      .HasForeignKey(e => e.FoodOrderId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<FoodOrderItem>(entity =>
            {
                entity.Property(e => e.Price).HasPrecision(18, 2);
                entity.Property(e => e.Amount).HasPrecision(18, 2);
                entity.Property(e => e.BasePrice).HasPrecision(18, 2);
                entity.Property(e => e.ModifierTotal).HasPrecision(18, 2);
                entity.Property(e => e.KitchenStatus).HasMaxLength(50);
                entity.Property(e => e.KitchenStationSnapshot).HasMaxLength(100);
                entity.Property(e => e.CourseType).HasMaxLength(50);

                entity.HasIndex(e => e.FoodOrderId);
                entity.HasIndex(e => e.KitchenStatus);
            });

            // ----- StayPayment -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.StayPayment>(entity =>
            {
                entity.Property(e => e.Amount).HasPrecision(18, 2);
                entity.HasOne<CheckIn>().WithMany().HasForeignKey(e => e.CheckInId).OnDelete(DeleteBehavior.Restrict);
                entity.HasIndex(e => new { e.CheckInId, e.Method, e.Reference })
                    .IsUnique()
                    .HasFilter(@"""Method"" != 'Cash' AND ""Reference"" != '' AND ""Status"" != 'Voided' AND ""Status"" != 'Refunded'");
                entity.HasIndex(e => new { e.CheckInId, e.IdempotencyKey })
                    .IsUnique()
                    .HasFilter(@"""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != ''");
            });

            // ----- Folio & FolioItem -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Finance.Folio>(entity =>
            {
                entity.HasIndex(e => e.CheckInId);
                entity.HasIndex(e => e.Status);
                entity.HasMany(e => e.Items)
                      .WithOne(e => e.Folio)
                      .HasForeignKey(e => e.FolioId)
                      .OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(e => e.Payments)
                      .WithOne()
                      .HasForeignKey(e => e.FolioId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Finance.FolioItem>(entity =>
            {
                entity.Property(e => e.UnitPrice).HasPrecision(18, 2);
                entity.Property(e => e.TaxAmount).HasPrecision(18, 2);
                entity.Property(e => e.DiscountAmount).HasPrecision(18, 2);
                entity.Property(e => e.NetAmount).HasPrecision(18, 2);

                entity.HasIndex(e => e.FolioId);
                entity.HasIndex(e => new { e.FolioId, e.SourceType, e.SourceId })
                    .IsUnique()
                    .HasFilter(@"""IsVoided"" = 0 AND ""SourceType"" != 'Manual' AND ""SourceId"" != ''");
                entity.HasIndex(e => new { e.FolioId, e.IdempotencyKey })
                    .IsUnique()
                    .HasFilter(@"""IdempotencyKey"" IS NOT NULL AND ""IdempotencyKey"" != ''");
            });

            // ----- Invoice & InvoiceItem -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Finance.Invoice>(entity =>
            {
                entity.HasIndex(e => e.InvoiceNumber).IsUnique();
                entity.HasIndex(e => e.FolioId);
                entity.HasIndex(e => e.CheckInId);

                entity.Property(e => e.SubTotal).HasPrecision(18, 2);
                entity.Property(e => e.TaxAmount).HasPrecision(18, 2);
                entity.Property(e => e.DiscountAmount).HasPrecision(18, 2);
                entity.Property(e => e.GrandTotal).HasPrecision(18, 2);
                entity.Property(e => e.PaidAmount).HasPrecision(18, 2);
                entity.Property(e => e.BalanceDue).HasPrecision(18, 2);

                entity.HasMany(e => e.Items)
                      .WithOne(e => e.Invoice)
                      .HasForeignKey(e => e.InvoiceId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Finance.InvoiceItem>(entity =>
            {
                entity.Property(e => e.UnitPrice).HasPrecision(18, 2);
                entity.Property(e => e.TaxAmount).HasPrecision(18, 2);
                entity.Property(e => e.DiscountAmount).HasPrecision(18, 2);
                entity.Property(e => e.NetAmount).HasPrecision(18, 2);
            });

            // ----- HousekeepingTask -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.HousekeepingTask>(entity =>
            {
                entity.HasIndex(e => e.RoomId);
                entity.HasIndex(e => e.Status);
                entity.HasIndex(e => e.Priority);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.MaintenanceRoomBlock>(entity =>
            {
                entity.HasIndex(e => e.HousekeepingTaskId).IsUnique();
                entity.HasIndex(e => new { e.PropertyId, e.RoomId, e.StartDate, e.EndDate });
                entity.HasOne<Dotnetdashboard.Domain.Operations.HousekeepingTask>()
                    .WithMany().HasForeignKey(e => e.HousekeepingTaskId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne<Room>().WithMany().HasForeignKey(e => e.RoomId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Events.EventSpace>(entity =>
                entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Events.MeetingBooking>(entity =>
                entity.HasIndex(e => new { e.PropertyId, e.EventSpaceId, e.StartDateTime }));
            modelBuilder.Entity<Dotnetdashboard.Domain.Events.BanquetEventOrder>(entity =>
                entity.HasIndex(e => new { e.PropertyId, e.VenueSpaceId, e.EventDate }));
            modelBuilder.Entity<Dotnetdashboard.Domain.Events.WeddingPlan>(entity =>
                entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Events.EventMasterAccount>(entity =>
                entity.HasIndex(e => e.PropertyId));

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.GuestServiceRequest>(entity =>
            {
                entity.HasIndex(e => new { e.LinkedEntityType, e.LinkedEntityId });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.ConciergeRequest>(entity => entity.HasIndex(e => e.GuestServiceRequestId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.TransportBooking>(entity =>
            {
                entity.HasIndex(e => e.GuestServiceRequestId);
                entity.HasIndex(e => new { e.PropertyId, e.Status, e.ScheduledDateTime });
            });
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.SpecialOccasion>(entity =>
                entity.HasIndex(e => new { e.PropertyId, e.Status, e.OccasionDate }));
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.ValetParkingRecord>(entity => entity.HasIndex(e => e.GuestServiceRequestId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.LuggageRecord>(entity => entity.HasIndex(e => e.GuestServiceRequestId));

            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaTreatmentRoom>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaTherapist>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaServiceItem>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SpaBooking>(entity =>
            {
                entity.HasIndex(e => e.PropertyId);
                entity.HasIndex(e => new { e.PropertyId, e.ScheduledStartTime });
            });
            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SalonServiceItem>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Wellness.SalonBooking>(entity =>
            {
                entity.HasIndex(e => e.PropertyId);
                entity.HasIndex(e => new { e.PropertyId, e.ScheduledStartTime });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.WakeUpCall>(entity =>
            {
                entity.HasIndex(e => e.Status);
                entity.HasIndex(e => e.ScheduledTime);
                entity.HasIndex(e => e.CheckInId);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.WakeUpCallAttempt>(entity =>
            {
                entity.HasIndex(e => e.WakeUpCallId);
                entity.HasIndex(e => new { e.WakeUpCallId, e.AttemptNumber }).IsUnique();
                entity.HasOne<Dotnetdashboard.Domain.Operations.WakeUpCall>()
                    .WithMany()
                    .HasForeignKey(e => e.WakeUpCallId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // ----- HotelAuditLog -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.HotelAuditLog>(entity =>
            {
                entity.HasIndex(e => new { e.EntityName, e.EntityId });
                entity.HasIndex(e => e.Timestamp);
            });

            // ----- Gate 5 RoomCategory -----
            modelBuilder.Entity<Dotnetdashboard.Models.Room.RoomCategory>(entity =>
            {
                entity.HasIndex(e => new { e.PropertyId, e.ShortCode }).IsUnique();
                entity.Property(e => e.BasePrice).HasPrecision(18, 2);
            });

            // ----- Room Category Link -----
            modelBuilder.Entity<Room>(entity =>
            {
                entity.HasOne(e => e.RoomCategory)
                      .WithMany(c => c.Rooms)
                      .HasForeignKey(e => e.RoomCategoryId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            // ----- PropertyBreakfastSettings -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.PropertyBreakfastSettings>(entity =>
            {
                entity.HasIndex(e => e.PropertyId).IsUnique();
                entity.Property(e => e.AdultExtraBreakfastRate).HasPrecision(18, 2);
                entity.Property(e => e.ChildExtraBreakfastRate).HasPrecision(18, 2);
            });

            // ----- DailyBreakfastLog -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.DailyBreakfastLog>(entity =>
            {
                entity.HasIndex(e => e.IdempotencyKey).IsUnique();
                entity.HasIndex(e => new { e.PropertyId, e.HotelBusinessDate });
                entity.Property(e => e.ExtraAdultRateSnapshot).HasPrecision(18, 2);
                entity.Property(e => e.ExtraChildRateSnapshot).HasPrecision(18, 2);
            });

            // ----- RoomUpgradeRecord -----
            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.RoomUpgradeRecord>(entity =>
            {
                entity.HasIndex(e => e.CheckInId);
                entity.HasIndex(e => e.PropertyId);
                entity.Property(e => e.PreviousRateSnapshot).HasPrecision(18, 2);
                entity.Property(e => e.NewRateSnapshot).HasPrecision(18, 2);
                entity.Property(e => e.RateDifferencePerNight).HasPrecision(18, 2);
                entity.Property(e => e.TotalUpgradeCharge).HasPrecision(18, 2);
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Operations.OperationalAttentionItem>(entity =>
            {
                entity.HasIndex(e => e.IdempotencyKey).IsUnique();
                entity.HasIndex(e => new { e.Status, e.Severity });
                entity.HasIndex(e => new { e.Department, e.Status });
                entity.HasIndex(e => new { e.EntityName, e.EntityId });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CorporateAccount>(entity =>
            {
                entity.HasIndex(e => e.PropertyId);
                entity.HasIndex(e => new { e.PropertyId, e.CompanyName });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CorporateContact>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CorporateContractedRate>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CityLedgerTransferRecord>(entity => entity.HasIndex(e => e.PropertyId));
            modelBuilder.Entity<Dotnetdashboard.Domain.Corporate.CityLedgerInvoice>(entity =>
            {
                entity.HasIndex(e => e.PropertyId);
                entity.HasIndex(e => new { e.PropertyId, e.Status });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Audit.HotelBusinessDate>(entity =>
            {
                entity.HasIndex(e => e.PropertyId).IsUnique();
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Realtime.StaffNotification>(entity =>
            {
                entity.HasIndex(e => new { e.PropertyId, e.CreatedAtUtc });
                entity.HasIndex(e => new { e.PropertyId, e.Department });
                entity.HasIndex(e => new { e.PropertyId, e.IsResolved });
                entity.HasIndex(e => new { e.PropertyId, e.EventId });
            });

            modelBuilder.Entity<Dotnetdashboard.Domain.Realtime.StaffNotificationReceipt>(entity =>
            {
                entity.HasIndex(e => new { e.UserId, e.NotificationId }).IsUnique();
                entity.HasIndex(e => e.NotificationId);
                entity.HasOne(e => e.Notification)
                    .WithMany(n => n.Receipts)
                    .HasForeignKey(e => e.NotificationId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
            {
                var propertyType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (propertyType == typeof(decimal) && property.GetPrecision() == null)
                {
                    property.SetPrecision(18);
                    property.SetScale(2);
                }
            }
        }
    }
}
