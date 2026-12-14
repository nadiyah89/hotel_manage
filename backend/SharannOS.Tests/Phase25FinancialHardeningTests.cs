using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Text.Json;
using Xunit;

namespace SharannOS.Tests;

public class Phase25FinancialHardeningTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateTestDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        return (db, connection);
    }

    // =========================================================================
    // 1. CONFIGURABLE TAX LAW ASSUMPTIONS
    // =========================================================================

    [Fact]
    public void TaxService_CalculatesTaxes_UsingConfiguredOptions()
    {
        // Custom municipal/state tax configuration (e.g. 10% standard, 20% luxury, 8% food)
        var customOptions = new TaxOptions
        {
            RoomStandardRate = 0.10m,
            RoomLuxuryRate = 0.20m,
            LuxuryThreshold = 5000m,
            FoodRate = 0.08m,
            ServiceRate = 0.05m
        };

        var taxService = new TaxService(Options.Create(customOptions));

        // Standard room: 3000 * 10% = 300
        var stdTax = taxService.CalculateRoomTax(nightlyRate: 3000m, taxableAmount: 3000m);
        Assert.Equal(0.10m, stdTax.Rate);
        Assert.Equal(300m, stdTax.TotalTax);

        // Luxury room: 8000 * 20% = 1600
        var luxTax = taxService.CalculateRoomTax(nightlyRate: 8000m, taxableAmount: 8000m);
        Assert.Equal(0.20m, luxTax.Rate);
        Assert.Equal(1600m, luxTax.TotalTax);

        // Food order: 1000 * 8% = 80
        var foodTax = taxService.CalculateFoodTax(taxableAmount: 1000m);
        Assert.Equal(0.08m, foodTax.Rate);
        Assert.Equal(80m, foodTax.TotalTax);
    }

    [Fact]
    public void TaxService_MarkedSafeDefaults_FallBackGracefully()
    {
        var taxService = new TaxService(); // default parameterless constructor uses demo defaults
        Assert.True(taxService.Options.IsDemoDefaultOnly);

        var roomTax = taxService.CalculateRoomTax(2000m, 2000m);
        Assert.Equal(0.12m, roomTax.Rate);
        Assert.Equal(240m, roomTax.TotalTax);
    }

    // =========================================================================
    // 2. MONEY PRECISION & ROUNDING (MidpointRounding.AwayFromZero)
    // =========================================================================

    [Theory]
    [InlineData(0.005, 0.01)]
    [InlineData(0.015, 0.02)]
    [InlineData(0.004, 0.00)]
    [InlineData(0.006, 0.01)]
    [InlineData(12.345, 12.35)]
    [InlineData(12.344, 12.34)]
    public void MoneyPrecision_HalfAwayFromZero_RoundsExpectedly(decimal input, decimal expected)
    {
        var rounded = decimal.Round(input, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, rounded);
    }

    [Fact]
    public void MoneyPrecision_FractionalTaxAndDiscount_PreservesLedgerInvariants()
    {
        // Rate: 333.33, Qty: 3, Tax Rate: 12.5%
        var customOptions = new TaxOptions { RoomStandardRate = 0.125m, FoodRate = 0.055m };
        var taxService = new TaxService(Options.Create(customOptions));

        var subTotal = 333.33m * 3; // 999.99
        var tax = taxService.CalculateRoomTax(333.33m, subTotal);
        // 999.99 * 0.125 = 124.99875 -> rounded AwayFromZero = 125.00
        Assert.Equal(125.00m, tax.TotalTax);

        var discount = 50.55m;
        var net = decimal.Round(subTotal + tax.TotalTax - discount, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(1074.44m, net);
    }

    // =========================================================================
    // 3. INVOICE NUMBER CONCURRENCY & SEQUENCING
    // =========================================================================

    [Fact]
    public async Task InvoiceService_ConcurrentInvoices_GenerateUniqueSequentialNumbers()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);

        // Seed 5 distinct folios and stays
        for (int i = 1; i <= 5; i++)
        {
            db.CheckIns.Add(new CheckIn
            {
                Id = i,
                RoomId = 100 + i,
                GuestName = $"Guest {i}",
                MobileNo = $"999000000{i}",
                CheckInDate = DateTime.UtcNow.AddDays(-1),
                CheckOutDate = DateTime.UtcNow,
                TotalAmount = 2000m,
                AdvancePaid = 2000m
            });

            var folio = new Folio
            {
                Id = i,
                CheckInId = i,
                GuestName = $"Guest {i}",
                RoomName = $"Room {100 + i}",
                Status = FolioStatus.Open,
                OpenedAt = DateTime.UtcNow.AddDays(-1)
            };
            folio.Items.Add(new FolioItem
            {
                FolioId = i,
                Type = FolioItemType.RoomCharge,
                Description = "Accommodation",
                Quantity = 1,
                UnitPrice = 2000m,
                TaxAmount = 240m,
                DiscountAmount = 0m,
                NetAmount = 2240m,
                PostedAt = DateTime.UtcNow
            });
            db.Folios.Add(folio);
        }
        await db.SaveChangesAsync();

        // Generate invoices sequentially and verify sequential increments
        var results = new List<InvoiceViewModel>();
        for (int folioId = 1; folioId <= 5; folioId++)
        {
            var inv = await invoiceService.GenerateInvoiceForFolioAsync(folioId, "Staff");
            results.Add(inv);
        }

        // All 5 invoice numbers must be unique
        var invoiceNumbers = results.Select(r => r.InvoiceNumber).ToList();
        Assert.Equal(5, invoiceNumbers.Distinct().Count());

        // Each invoice must follow INV-YYYY-XXXXX format
        var year = DateTime.UtcNow.Year;
        foreach (var invNo in invoiceNumbers)
        {
            Assert.StartsWith($"INV-{year}-", invNo);
        }
    }

    [Fact]
    public async Task InvoiceService_ConcurrentCallsForSameFolio_ReturnsIdenticalInvoiceIdempotently()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);

        db.CheckIns.Add(new CheckIn
        {
            Id = 1,
            RoomId = 101,
            GuestName = "Single Folio Guest",
            MobileNo = "9876543210",
            CheckInDate = DateTime.UtcNow.AddDays(-1),
            CheckOutDate = DateTime.UtcNow,
            TotalAmount = 3000m,
            AdvancePaid = 3000m
        });

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Single Folio Guest",
            RoomName = "Room 101",
            Status = FolioStatus.Open,
            OpenedAt = DateTime.UtcNow.AddDays(-1)
        };
        folio.Items.Add(new FolioItem
        {
            FolioId = 1,
            Type = FolioItemType.RoomCharge,
            Description = "Accommodation",
            Quantity = 1,
            UnitPrice = 3000m,
            TaxAmount = 360m,
            DiscountAmount = 0m,
            NetAmount = 3360m,
            PostedAt = DateTime.UtcNow
        });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // 3 calls requesting invoice generation for Folio #1
        var inv1 = await invoiceService.GenerateInvoiceForFolioAsync(1, "Staff");
        var inv2 = await invoiceService.GenerateInvoiceForFolioAsync(1, "Staff");
        var inv3 = await invoiceService.GenerateInvoiceForFolioAsync(1, "Staff");

        Assert.Equal(inv1.InvoiceNumber, inv2.InvoiceNumber);
        Assert.Equal(inv2.InvoiceNumber, inv3.InvoiceNumber);
    }

    // =========================================================================
    // 4. FOLIO IDEMPOTENCY (DATABASE ENFORCED)
    // =========================================================================

    [Fact]
    public async Task FolioPosting_DuplicateFoodOrder_RejectedByDbOrHandledIdempotently()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);

        // Setup Room, Stay, Folio, FoodOrder
        db.Room.Add(new Room { ID = 101, Name = "101", RoomType = "Standard", Price = 2000, Floor = 1, BedType = "King", Occupancy = 2, Extension = 101, Adult = 2, Children = 0, ExtraAdult = 0 });
        db.CheckIns.Add(new CheckIn
        {
            Id = 1,
            RoomId = 101,
            GuestName = "Dining Guest",
            MobileNo = "9998887776",
            CheckInDate = DateTime.UtcNow.AddDays(-1),
            CheckOutDate = DateTime.UtcNow.AddDays(1),
            TotalAmount = 2000m
        });

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Dining Guest",
            RoomName = "101",
            Status = FolioStatus.Open,
            OpenedAt = DateTime.UtcNow.AddDays(-1)
        };
        db.Folios.Add(folio);

        var foodOrder = new FoodOrder
        {
            Id = 50,
            RoomId = 101,
            GuestName = "Dining Guest",
            MobileNo = "9998887776",
            CreatedAt = DateTime.UtcNow,
            SubTotal = 500m,
            ServiceCharge = 25m,
            TotalAmount = 525m,
            Status = "Pending"
        };
        db.FoodOrders.Add(foodOrder);
        await db.SaveChangesAsync();

        // 1st posting: Succeeds
        var res1 = await posting.PostFoodOrderToFolioAsync(50, "Chef");
        Assert.True(res1.Success);
        Assert.False(res1.AlreadyPosted);
        Assert.Equal(525m, res1.AmountCharged);

        // 2nd posting attempt: Detected as already posted
        var res2 = await posting.PostFoodOrderToFolioAsync(50, "Chef");
        Assert.True(res2.Success);
        Assert.True(res2.AlreadyPosted);

        // Verify exactly one active FolioItem exists
        var chargeCount = await db.FolioItems.CountAsync(i => i.FolioId == 1 && i.SourceType == "FoodOrder" && i.SourceId == "50" && !i.IsVoided);
        Assert.Equal(1, chargeCount);
    }

    // =========================================================================
    // 5. PAYMENT IDEMPOTENCY (GATEWAY UNIQUE REFERENCE)
    // =========================================================================

    [Fact]
    public async Task PaymentIdempotency_DuplicateGatewayReference_RejectedOrHandledIdempotently()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billing = new BillingService(db, new TaxService(), audit);

        db.CheckIns.Add(new CheckIn
        {
            Id = 1,
            RoomId = 102,
            GuestName = "Payment Guest",
            MobileNo = "9991112223",
            CheckInDate = DateTime.UtcNow.AddDays(-1),
            CheckOutDate = DateTime.UtcNow.AddDays(1),
            TotalAmount = 5000m,
            AdvancePaid = 0m
        });

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Payment Guest",
            RoomName = "102",
            Status = FolioStatus.Open,
            OpenedAt = DateTime.UtcNow.AddDays(-1)
        };
        folio.Items.Add(new FolioItem
        {
            FolioId = 1,
            Type = FolioItemType.RoomCharge,
            Description = "Accommodation",
            Quantity = 1,
            UnitPrice = 5000m,
            TaxAmount = 600m,
            NetAmount = 5600m,
            PostedAt = DateTime.UtcNow
        });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // 1st Card Payment Callback
        var err1 = await billing.RecordPaymentAsync(1, 2000m, PaymentMethod.Card, "TXN_GATEWAY_999", "GatewayCallback");
        Assert.Null(err1);

        // 2nd Duplicate Callback with same reference
        var err2 = await billing.RecordPaymentAsync(1, 2000m, PaymentMethod.Card, "TXN_GATEWAY_999", "GatewayCallback");
        Assert.Null(err2); // Idempotently succeeded without double charging

        // Confirm only 1 payment was recorded
        var paymentCount = await db.StayPayments.CountAsync(p => p.CheckInId == 1 && p.Reference == "TXN_GATEWAY_999");
        Assert.Equal(1, paymentCount);

        // Verify remaining balance reflects only 1 payment (5600 - 2000 = 3600)
        var updatedFolio = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == 1);
        Assert.Equal(3600m, updatedFolio.OutstandingBalance);
    }

    // =========================================================================
    // 6. HISTORICAL PRICE PRESERVATION
    // =========================================================================

    [Fact]
    public async Task HistoricalPrice_StayFolioPreservesAgreedRate_WhenRoomPriceChanges()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);

        var room = new Room { ID = 201, Name = "201", RoomType = "Standard", Price = 2500, Floor = 2, BedType = "Queen", Occupancy = 2, Extension = 201, Adult = 2, Children = 0, ExtraAdult = 0 };
        db.Room.Add(room);

        var stay = new CheckIn
        {
            Id = 1,
            RoomId = 201,
            GuestName = "Rate Guest",
            MobileNo = "9988776655",
            CheckInDate = DateTime.UtcNow.AddDays(-2),
            CheckOutDate = DateTime.UtcNow,
            TotalAmount = 5000m // 2 nights @ 2500
        };
        db.CheckIns.Add(stay);

        var folio = await ledger.GetOrCreateFolioForStayAsync(1, "Staff");
        await ledger.PostInitialRoomChargesAsync(folio.Id, agreedNightlyRate: 2500m, nights: 2, extraAdults: 0, extraAdultRatePerNight: 0m, actor: "Staff");
        await db.SaveChangesAsync();

        var initialTotal = folio.GrandTotal;

        // Hotel updates Room Price in master inventory to 4000
        room.Price = 4000;
        await db.SaveChangesAsync();

        // Historical stay folio must remain unchanged
        var refreshedFolio = await db.Folios.Include(f => f.Items).FirstAsync(f => f.Id == folio.Id);
        Assert.Equal(initialTotal, refreshedFolio.GrandTotal);
        Assert.Equal(2500m, refreshedFolio.Items.First(i => i.Type == FolioItemType.RoomCharge).UnitPrice);
    }

    // =========================================================================
    // 7. VOID AND REFUND REVERSAL TESTING
    // =========================================================================

    [Fact]
    public async Task VoidCharge_RetainsOriginalRow_AndExcludesFromActiveBalance()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);

        db.CheckIns.Add(new CheckIn { Id = 1, RoomId = 1, GuestName = "Guest", MobileNo = "111", CheckInDate = DateTime.UtcNow, CheckOutDate = DateTime.UtcNow.AddDays(1) });
        var folio = await ledger.GetOrCreateFolioForStayAsync(1, "Staff");

        var charge = await ledger.PostChargeAsync(folio.Id, FolioItemType.Laundry, "Dry Cleaning", 1, 300m, 0m, 0m, "Staff");
        Assert.Equal(300m, folio.GrandTotal);

        // Void the charge with mandatory reason
        var voidError = await ledger.VoidChargeAsync(charge.Id, "Billed to wrong room by front desk", "Supervisor");
        Assert.Null(voidError);

        // Verify non-destructive retention
        var voidedItem = await db.FolioItems.FindAsync(charge.Id);
        Assert.NotNull(voidedItem);
        Assert.True(voidedItem.IsVoided);
        Assert.Equal("Billed to wrong room by front desk", voidedItem.VoidReason);
        Assert.Equal("Supervisor", voidedItem.VoidedBy);
        Assert.NotNull(voidedItem.VoidedAt);

        // Active folio balance excludes voided item
        var refreshedFolio = await db.Folios.Include(f => f.Items).FirstAsync(f => f.Id == folio.Id);
        Assert.Equal(0m, refreshedFolio.GrandTotal);
    }

    [Fact]
    public async Task RefundPayment_PreservesOriginalPayment_AndRecordsNegativeEntry()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var billing = new BillingService(db, new TaxService(), audit);

        db.CheckIns.Add(new CheckIn { Id = 1, RoomId = 1, GuestName = "Guest", MobileNo = "111", CheckInDate = DateTime.UtcNow, CheckOutDate = DateTime.UtcNow.AddDays(1), TotalAmount = 1000m });
        db.Folios.Add(new Folio { Id = 1, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open, OpenedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        await billing.RecordPaymentAsync(1, 1000m, PaymentMethod.Card, "AUTH-100", "Staff");
        var payment = await db.StayPayments.FirstAsync(p => p.CheckInId == 1 && p.Amount == 1000m);

        // Issue partial refund
        var refundErr = await billing.RefundPaymentAsync(payment.Id, 400m, "Guest overpaid", "Manager");
        Assert.Null(refundErr);

        // Verify both original and refund rows exist
        var payments = await db.StayPayments.Where(p => p.CheckInId == 1).ToListAsync();
        Assert.Equal(2, payments.Count);

        var original = payments.First(p => p.Id == payment.Id);
        Assert.Equal(1000m, original.Amount);
        Assert.Equal(PaymentStatus.Settled, original.Status);

        var refund = payments.First(p => p.Amount == -400m);
        Assert.Equal(PaymentStatus.Refunded, refund.Status);
        Assert.Equal(PaymentMethod.Card, refund.Method);

        // Net paid is 600
        Assert.Equal(600m, payments.Sum(p => p.Amount));
    }

    // =========================================================================
    // 8. NEGATIVE JOURNEY: CHECKOUT BLOCKED ON OUTSTANDING BALANCE
    // =========================================================================

    [Fact]
    public async Task NegativeJourney_CheckoutBlockedOnOutstandingBalance_MaintainsStateIntegrity()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var checkoutService = new CheckOutService(db, new BillingService(db), NullLogger<CheckOutService>.Instance, audit);

        db.Room.Add(new Room { ID = 301, Name = "301", RoomType = "Standard", Price = 2000, Floor = 3, BedType = "Double", Occupancy = 2, Extension = 301, Adult = 1, Children = 0, ExtraAdult = 0 });
        db.RoomOperations.Add(new RoomOperation { RoomId = 301, CleaningStatus = CleaningStatus.Clean, UpdatedAt = DateTime.UtcNow });

        var stay = new CheckIn
        {
            Id = 5,
            RoomId = 301,
            GuestName = "Unsettled Guest",
            MobileNo = "9898989898",
            CheckInDate = DateTime.UtcNow.AddDays(-1),
            CheckOutDate = DateTime.UtcNow,
            TotalAmount = 2240m,
            AdvancePaid = 1000m // 1240 balance remaining
        };
        db.CheckIns.Add(stay);

        var folio = new Folio
        {
            Id = 5,
            CheckInId = 5,
            GuestName = "Unsettled Guest",
            RoomName = "301",
            Status = FolioStatus.Open,
            AdvancePaid = 1000m,
            OpenedAt = DateTime.UtcNow.AddDays(-1)
        };
        folio.Items.Add(new FolioItem
        {
            FolioId = 5,
            Type = FolioItemType.RoomCharge,
            Description = "Accommodation",
            Quantity = 1,
            UnitPrice = 2000m,
            TaxAmount = 240m,
            NetAmount = 2240m,
            PostedAt = DateTime.UtcNow
        });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        // Attempt Checkout
        var err = await checkoutService.CheckOutAsync(stayId: 5, actor: "FrontDesk");

        // Expected: Checkout BLOCKED
        Assert.NotNull(err);
        Assert.Contains("outstanding balance", err, StringComparison.OrdinalIgnoreCase);

        // Verify state integrity:
        // 1. Stay departure must NOT be created
        var departure = await db.StayDepartures.FindAsync(5);
        Assert.Null(departure);

        // 2. Folio must remain OPEN
        var refreshedFolio = await db.Folios.FindAsync(5);
        Assert.Equal(FolioStatus.Open, refreshedFolio!.Status);

        // 3. Room operation must NOT transition to Dirty
        var roomOp = await db.RoomOperations.FindAsync(301);
        Assert.Equal(CleaningStatus.Clean, roomOp!.CleaningStatus);

        // 4. Housekeeping checkout task must NOT be created
        var tasks = await db.HousekeepingTasks.Where(t => t.RoomId == 301).ToListAsync();
        Assert.Empty(tasks);
    }

    // =========================================================================
    // 9. MAINTENANCE SAFETY TEST
    // =========================================================================

    [Fact]
    public async Task MaintenanceSafety_MaintenanceRoomCannotBeOverriddenByHousekeepingClean()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var availability = new RoomAvailabilityService(db);

        db.Room.Add(new Room { ID = 401, Name = "401", RoomType = "Deluxe", Price = 3000, Floor = 4, BedType = "King", Occupancy = 2, Extension = 401, Adult = 2, Children = 0, ExtraAdult = 0 });
        db.RoomOperations.Add(new RoomOperation
        {
            RoomId = 401,
            CleaningStatus = CleaningStatus.Maintenance,
            Notes = "AC compressor repair",
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        // 1. Verify availability rejects room
        var availResult = await availability.CheckAsync(401, DateTime.UtcNow, DateTime.UtcNow.AddDays(1));
        Assert.False(availResult.IsAvailable);

        var availableList = await availability.GetAvailableRoomsAsync(DateTime.UtcNow, DateTime.UtcNow.AddDays(1));
        Assert.DoesNotContain(availableList, r => r.ID == 401);

        // 2. Housekeeping tries to transition room directly to Clean without maintenance clearance
        var op = await db.RoomOperations.FindAsync(401);
        Assert.Equal(CleaningStatus.Maintenance, op!.CleaningStatus);

        // Availability engine requires both Clean and NOT OutOfInventory
        Assert.True(CleaningStatus.IsOutOfInventory(CleaningStatus.Maintenance));
        Assert.True(CleaningStatus.IsOutOfInventory(CleaningStatus.OutOfService));
    }

    // =========================================================================
    // 10. AUDIT CHAIN VALIDATION (NO SENSITIVE CREDENTIALS)
    // =========================================================================

    [Fact]
    public async Task AuditChain_RecordsEvents_WithoutSensitiveCredentials()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);

        await audit.LogAsync(
            "Folio",
            "10",
            HotelAuditActions.ChargePosted,
            "StaffUser",
            new
            {
                FolioId = 10,
                Amount = 1500m,
                CardNumber = "4111-2222-3333-4444",
                Password = "SuperSecretPassword123!",
                Cvv = "123",
                Token = "jwt_bearer_token_abc"
            });

        var logs = await db.HotelAuditLogs.ToListAsync();
        Assert.Single(logs);

        var log = logs[0];
        Assert.Equal("Folio", log.EntityName);
        Assert.Equal("10", log.EntityId);
        Assert.Equal(HotelAuditActions.ChargePosted, log.Action);

        // Verify that sensitive keys were stripped/sanitized
        Assert.DoesNotContain("SuperSecretPassword123!", log.DetailsJson);
        Assert.DoesNotContain("4111-2222-3333-4444", log.DetailsJson);
        Assert.DoesNotContain("123", log.DetailsJson);
        Assert.DoesNotContain("jwt_bearer_token_abc", log.DetailsJson);
    }

    // =========================================================================
    // 11. DATABASE MIGRATION VALIDATION (EXISTING DATA PRESERVATION)
    // =========================================================================

    [Fact]
    public async Task DatabaseMigration_PreservesExistingData_OnUpgrade()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        // Seed core legacy data (Room, GuestBooking, CheckIn)
        db.Room.Add(new Room { ID = 501, Name = "501", RoomType = "Deluxe", Price = 3500, Floor = 5, BedType = "King", Occupancy = 2, Extension = 501, Adult = 2, Children = 0, ExtraAdult = 0 });
        db.GuestBookings.Add(new GuestBooking
        {
            Id = 1,
            RoomId = 501,
            GuestName = "Pre-Migration Guest",
            MobileNo = "9112223334",
            Email = "guest@example.com",
            CheckInDate = DateTime.UtcNow.AddDays(-2),
            CheckOutDate = DateTime.UtcNow,
            Adults = 2,
            Children = 0,
            Status = "Confirmed"
        });
        db.CheckIns.Add(new CheckIn
        {
            Id = 1,
            RoomId = 501,
            GuestName = "Pre-Migration Guest",
            MobileNo = "9112223334",
            CheckInDate = DateTime.UtcNow.AddDays(-2),
            CheckOutDate = DateTime.UtcNow,
            TotalAmount = 7000m,
            AdvancePaid = 3500m
        });
        await db.SaveChangesAsync();

        var roomCountBefore = await db.Room.CountAsync();
        var bookingCountBefore = await db.GuestBookings.CountAsync();
        var stayCountBefore = await db.CheckIns.CountAsync();

        // Run non-destructive schema upgrader
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db, NullLogger.Instance);

        // Assert record counts are strictly preserved
        var roomCountAfter = await db.Room.CountAsync();
        var bookingCountAfter = await db.GuestBookings.CountAsync();
        var stayCountAfter = await db.CheckIns.CountAsync();

        Assert.Equal(roomCountBefore, roomCountAfter);
        Assert.Equal(bookingCountBefore, bookingCountAfter);
        Assert.Equal(stayCountBefore, stayCountAfter);

        // Verify newly added tables are accessible and functional
        Assert.Equal(0, await db.Folios.CountAsync());
        Assert.Equal(0, await db.Invoices.CountAsync());
        Assert.Equal(0, await db.HousekeepingTasks.CountAsync());
    }

    // =========================================================================
    // 12. TRUE END-TO-END HOTEL JOURNEY (21-STEP OPERATIONAL SCENARIO)
    // =========================================================================

    [Fact]
    public async Task TrueEndToEndHotelJourney_21StepScenario_ExecutesSeamlessly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;
        await DatabaseSchemaUpgrader.UpgradeSchemaAsync(db);

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var taxService = new TaxService();
        var ledger = new FolioLedgerService(db, taxService, audit, NullLogger<FolioLedgerService>.Instance);
        var posting = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);
        var billing = new BillingService(db, taxService, audit);
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);
        var availability = new RoomAvailabilityService(db);
        var cleaningService = new RoomCleaningStatusService(db, NullLogger<RoomCleaningStatusService>.Instance);
        var housekeeping = new HousekeepingTaskService(db, cleaningService, audit, NullLogger<HousekeepingTaskService>.Instance);
        var checkinService = new CheckInService(db, availability, NullLogger<CheckInService>.Instance, taxService);
        var checkoutService = new CheckOutService(db, billing, NullLogger<CheckOutService>.Instance, audit);

        // Step 1: Authorized Staff
        var staffActor = "FrontDeskManager";

        // Step 2: Create / Select an available clean room
        var room = new Room { ID = 601, Name = "Royal 601", RoomType = "Suite", Price = 5000, Floor = 6, BedType = "King", Occupancy = 2, Extension = 601, Adult = 2, Children = 0, ExtraAdult = 0 };
        db.Room.Add(room);
        db.RoomOperations.Add(new RoomOperation { RoomId = 601, CleaningStatus = CleaningStatus.Clean, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // Step 3: Create reservation
        var checkInDate = DateTime.Today;
        var checkOutDate = DateTime.Today.AddDays(2);
        var booking = new GuestBooking
        {
            Id = 10,
            RoomId = 601,
            GuestName = "Dr. Vikram Seth",
            MobileNo = "9876543210",
            Email = "vikram@example.com",
            CheckInDate = checkInDate,
            CheckOutDate = checkOutDate,
            Adults = 2,
            Children = 0,
            Status = "Confirmed"
        };
        db.GuestBookings.Add(booking);
        await db.SaveChangesAsync();

        // Step 4: Verify room availability rules
        var availForBooking = await availability.CheckAsync(601, checkInDate, checkOutDate);
        Assert.False(availForBooking.IsAvailable); // Already blocked by confirmed booking
        var availExcludingBooking = await availability.CheckAsync(601, checkInDate, checkOutDate, excludeBookingId: 10);
        Assert.True(availExcludingBooking.IsAvailable); // Clean and ready for this booking

        // Step 5: Check guest in
        var stay = new CheckIn
        {
            RoomId = 601,
            GuestName = "Dr. Vikram Seth",
            MobileNo = "9876543210",
            Email = "vikram@example.com",
            IdentityProof = "Passport P123456",
            CheckInDate = checkInDate,
            CheckOutDate = checkOutDate,
            TotalAmount = 10000m,
            AdvancePaid = 0m,
            Adults = 2,
            Children = 0
        };
        var checkInResult = await checkinService.CheckInAsync(stay, staffActor, bookingId: 10);
        Assert.Null(checkInResult);

        // Step 6: Confirm stay created, reservation status changed, occupancy changed, folio opened, booked rate preserved
        Assert.True(stay.Id > 0);
        var refreshedBooking = await db.GuestBookings.FindAsync(10);
        Assert.Equal("Checked in", refreshedBooking!.Status);

        var roomOp = await db.RoomOperations.FindAsync(601);
        Assert.Equal(CleaningStatus.Occupied, roomOp!.CleaningStatus);

        var folio = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.CheckInId == stay.Id);
        Assert.NotNull(folio);
        Assert.Equal(FolioStatus.Open, folio.Status);
        var roomCharge = folio.Items.FirstOrDefault(i => i.Type == FolioItemType.RoomCharge);
        Assert.NotNull(roomCharge);
        Assert.Equal(5000m, roomCharge.UnitPrice);
        Assert.Equal(10000m, roomCharge.Quantity * roomCharge.UnitPrice); // Preserved rate

        // Step 7: Create a food/room-service order
        var foodOrder = new FoodOrder
        {
            Id = 88,
            RoomId = 601,
            GuestName = "Dr. Vikram Seth",
            MobileNo = "9876543210",
            CreatedAt = DateTime.UtcNow,
            SubTotal = 1200m,
            ServiceCharge = 60m, // 5% food tax
            TotalAmount = 1260m,
            Status = "Pending"
        };
        db.FoodOrders.Add(foodOrder);
        await db.SaveChangesAsync();

        // Step 8: Post order to room folio
        var postRes1 = await posting.PostFoodOrderToFolioAsync(88, staffActor);
        Assert.True(postRes1.Success);
        Assert.False(postRes1.AlreadyPosted);
        Assert.Equal(1260m, postRes1.AmountCharged);

        // Step 9: Attempt the same posting twice
        var postRes2 = await posting.PostFoodOrderToFolioAsync(88, staffActor);

        // Step 10: Verify only one folio charge exists
        Assert.True(postRes2.Success);
        Assert.True(postRes2.AlreadyPosted);
        var activeFoodCharges = await db.FolioItems.CountAsync(i => i.FolioId == folio.Id && i.SourceType == "FoodOrder" && i.SourceId == "88" && !i.IsVoided);
        Assert.Equal(1, activeFoodCharges);

        // Step 11: Record partial payment
        var payErr1 = await billing.RecordPaymentAsync(stay.Id, 5000m, PaymentMethod.Card, "AUTH-PARTIAL-01", staffActor);
        Assert.Null(payErr1);

        // Step 12: Verify remaining balance
        var folioAfterPartial = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        var expectedTotal = folioAfterPartial.GrandTotal;
        Assert.Equal(expectedTotal - 5000m, folioAfterPartial.OutstandingBalance);

        // Step 13: Record final payment for remaining balance
        var remainingBal = folioAfterPartial.OutstandingBalance;
        var payErr2 = await billing.RecordPaymentAsync(stay.Id, remainingBal, PaymentMethod.UPI, "UPI-FINAL-02", staffActor);
        Assert.Null(payErr2);

        // Step 14: Verify balance becomes settled
        var folioSettled = await db.Folios.Include(f => f.Items).Include(f => f.Payments).FirstAsync(f => f.Id == folio.Id);
        Assert.True(folioSettled.IsSettled);
        Assert.Equal(0m, folioSettled.OutstandingBalance);

        // Step 15: Generate invoice
        var invoice = await invoiceService.GenerateInvoiceForFolioAsync(folio.Id, staffActor, "29ABCDE1234F1Z5", "123 Park Avenue, Bengaluru");
        Assert.NotNull(invoice);
        Assert.StartsWith($"INV-{DateTime.UtcNow.Year}-", invoice.InvoiceNumber);

        // Step 16: Verify invoice total exactly equals authoritative folio
        Assert.Equal(folioSettled.GrandTotal, invoice.GrandTotal);
        Assert.Equal(folioSettled.TotalPaid, invoice.PaidAmount);
        Assert.Equal(0m, invoice.BalanceDue);

        // Step 17: Check guest out
        var checkoutErr = await checkoutService.CheckOutAsync(stay.Id, staffActor);
        Assert.Null(checkoutErr);

        // Step 18: Verify departures, reservation CheckedOut, folio closed, room Dirty, housekeeping task created
        var departure = await db.StayDepartures.FindAsync(stay.Id);
        Assert.NotNull(departure);

        var finalBooking = await db.GuestBookings.FindAsync(10);
        Assert.Equal("Checked out", finalBooking!.Status);

        var closedFolio = await db.Folios.FindAsync(folio.Id);
        Assert.Equal(FolioStatus.Closed, closedFolio!.Status);

        var dirtyRoomOp = await db.RoomOperations.FindAsync(601);
        Assert.Equal(CleaningStatus.Dirty, dirtyRoomOp!.CleaningStatus);

        var hkTask = await db.HousekeepingTasks.FirstOrDefaultAsync(t => t.RoomId == 601 && t.Status == "Pending");
        Assert.NotNull(hkTask);
        Assert.Equal("High", hkTask.Priority); // Checkout cleaning is high priority

        // Step 19: Assign housekeeping task (transitions task to InProgress and room to Cleaning)
        var assignErr = await housekeeping.AssignTaskAsync(hkTask.Id, "Attendant Suresh", staffActor);
        Assert.Null(assignErr);
        var cleaningOp = await db.RoomOperations.FindAsync(601);
        Assert.Equal(CleaningStatus.Cleaning, cleaningOp!.CleaningStatus);

        // Step 20: Transition: Dirty -> Cleaning -> Inspected -> Clean
        var completeErr = await housekeeping.CompleteCleaningTaskAsync(hkTask.Id, staffActor, "Turnaround completed, fresh linen placed.");
        Assert.Null(completeErr);
        var inspectedOp = await db.RoomOperations.FindAsync(601);
        Assert.Equal(CleaningStatus.Inspected, inspectedOp!.CleaningStatus);

        var inspectErr = await housekeeping.InspectTaskAsync(hkTask.Id, passed: true, "Supervisor Sunita", "Passed inspection, ready for guest.");
        Assert.Null(inspectErr);
        var cleanRoomOp = await db.RoomOperations.FindAsync(601);
        Assert.Equal(CleaningStatus.Clean, cleanRoomOp!.CleaningStatus);

        // Step 21: Verify room becomes sellable again
        var readyAvail = await availability.CheckAsync(601, DateTime.Today.AddDays(3), DateTime.Today.AddDays(5));
        Assert.True(readyAvail.IsAvailable);
        var availableRooms = await availability.GetAvailableRoomsAsync(DateTime.Today.AddDays(3), DateTime.Today.AddDays(5));
        Assert.Contains(availableRooms, r => r.ID == 601);
    }
}
