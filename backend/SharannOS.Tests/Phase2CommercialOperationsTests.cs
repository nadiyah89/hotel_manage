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
using Xunit;

namespace SharannOS.Tests;

/// <summary>
/// Phase 2 Automated Test Suite:
/// Verifies the Persistent Folio Ledger, Folio Line Items, POS / Room Service Posting,
/// Payment Ledger, Tax Engine, Discounts/Adjustments, Invoice Domain, Housekeeping Operational Backend,
/// Financial Idempotency, and Safe Checkout with Ledger Balance.
/// </summary>
public class Phase2CommercialOperationsTests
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

    private static Room CreateStandardRoom(int id = 101, string name = "Deluxe 101", int price = 5000, int occupancy = 2) =>
        new()
        {
            ID = id,
            Name = name,
            Floor = 1,
            RoomType = "Deluxe",
            BedType = "King Size",
            Price = price,
            Occupancy = occupancy,
            Extension = id,
            Adult = 2,
            Children = 0,
            ExtraAdult = 1000,
            Status = 1
        };

    private static CheckIn CreateStandardCheckIn(
        int id = 1,
        int roomId = 101,
        DateTime? checkInDate = null,
        DateTime? checkOutDate = null,
        decimal totalAmount = 10000,
        decimal advancePaid = 0,
        int adults = 2) =>
        new()
        {
            Id = id,
            RoomId = roomId,
            GuestName = "Aarav Sharma",
            MobileNo = "9876543210",
            Email = "aarav@example.com",
            IdentityProof = "Aadhaar",
            Remarks = "VIP Guest",
            CheckInDate = checkInDate ?? DateTime.Today,
            CheckOutDate = checkOutDate ?? DateTime.Today.AddDays(2),
            TotalAmount = totalAmount,
            AdvancePaid = advancePaid,
            Adults = adults,
            Children = 0,
            CreatedAt = DateTime.UtcNow
        };

    // =========================================================================
    // 1. Persistent Folio Ledger & Room Charge Posting
    // =========================================================================

    [Fact]
    public async Task CheckIn_AutomaticallyCreatesPersistentFolio_AndPostsRoomCharges_PreservingBookedRate()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101, price: 6000);
        db.Room.Add(room);
        db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Clean });
        await db.SaveChangesAsync();

        var avail = new RoomAvailabilityService(db);
        var tax = new TaxService();
        var checkInService = new CheckInService(db, avail, NullLogger<CheckInService>.Instance, tax);

        var stay = CreateStandardCheckIn(1, 101, DateTime.Today, DateTime.Today.AddDays(2), advancePaid: 2000);
        var error = await checkInService.CheckInAsync(stay, "FrontDeskStaff");

        Assert.Null(error);

        // Verify persistent Folio exists
        var folio = await db.Folios
            .Include(f => f.Items)
            .Include(f => f.Payments)
            .FirstOrDefaultAsync(f => f.CheckInId == 1);

        Assert.NotNull(folio);
        Assert.Equal(FolioStatus.Open, folio.Status);
        Assert.Equal(2000m, folio.AdvancePaid); // Advance payment recorded on Folio
        Assert.Equal(2000m, folio.TotalPaid);

        // Verify RoomCharge line item posted with agreed tariff (6000 x 2 = 12000 + 12% GST = 13440)
        var roomItem = folio.Items.FirstOrDefault(i => i.Type == FolioItemType.RoomCharge);
        Assert.NotNull(roomItem);
        Assert.Equal(2, roomItem.Quantity);
        Assert.Equal(6000m, roomItem.UnitPrice);
        Assert.Equal(1440m, roomItem.TaxAmount); // 12% on 12000
        Assert.Equal(13440m, roomItem.NetAmount);
        Assert.Equal("CheckIn", roomItem.SourceType);
        Assert.False(roomItem.IsVoided);
    }

    // =========================================================================
    // 2. POS / Room Service -> Folio Posting & Idempotency
    // =========================================================================

    [Fact]
    public async Task FoodOrder_PostsToFolio_AndUpdatesFoodOrderState()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.CheckIns.Add(CreateStandardCheckIn(1, 101));

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Aarav Sharma",
            RoomName = "Deluxe 101",
            Status = FolioStatus.Open
        };
        db.Folios.Add(folio);

        var foodOrder = new FoodOrder
        {
            Id = 251,
            RoomId = 101,
            GuestName = "Aarav Sharma",
            MobileNo = "9876543210",
            SubTotal = 1200m,
            ServiceCharge = 60m, // 5%
            TotalAmount = 1260m,
            Status = "Completed",
            PaymentStatus = "Pending"
        };
        foodOrder.Items.Add(new FoodOrderItem { FoodOrderId = 251, ItemName = "Paneer Tikka", Price = 400, Quantity = 3, Amount = 1200 });
        db.FoodOrders.Add(foodOrder);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var postingService = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);

        var result = await postingService.PostFoodOrderToFolioAsync(251, "KitchenStaff");

        Assert.True(result.Success);
        Assert.False(result.AlreadyPosted);
        Assert.Equal(1260m, result.AmountCharged);

        // Verify line item was added to folio
        var item = await db.FolioItems.FirstOrDefaultAsync(i => i.SourceType == "FoodOrder" && i.SourceId == "251");
        Assert.NotNull(item);
        Assert.Equal(FolioItemType.RoomService, item.Type);
        Assert.Equal(1260m, item.NetAmount);

        // Verify food order payment state updated
        var updatedOrder = await db.FoodOrders.FindAsync(251);
        Assert.Equal("Room Folio", updatedOrder!.PaymentMethod);
        Assert.Equal("BilledToRoom", updatedOrder.PaymentStatus);
    }

    [Fact]
    public async Task FoodOrder_DuplicatePosting_IsIdempotent_DoesNotDuplicateCharges()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.CheckIns.Add(CreateStandardCheckIn(1, 101));

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Aarav Sharma",
            RoomName = "Deluxe 101",
            Status = FolioStatus.Open
        };
        db.Folios.Add(folio);

        var foodOrder = new FoodOrder
        {
            Id = 252,
            RoomId = 101,
            GuestName = "Aarav Sharma",
            SubTotal = 500m,
            TotalAmount = 525m,
            Status = "Completed"
        };
        db.FoodOrders.Add(foodOrder);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var postingService = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);

        // First attempt
        var result1 = await postingService.PostFoodOrderToFolioAsync(252, "Staff1");
        Assert.True(result1.Success);
        Assert.False(result1.AlreadyPosted);

        // Immediate second attempt (e.g. double click or retry)
        var result2 = await postingService.PostFoodOrderToFolioAsync(252, "Staff2");
        Assert.True(result2.Success);
        Assert.True(result2.AlreadyPosted);
        Assert.Equal(result1.FolioItemId, result2.FolioItemId);

        // Verify only 1 line item exists in database
        var count = await db.FolioItems.CountAsync(i => i.SourceType == "FoodOrder" && i.SourceId == "252");
        Assert.Equal(1, count);
    }

    // =========================================================================
    // 3. Payment Ledger: Partial, Multiple, Advance, Reversal & Gateway Idempotency
    // =========================================================================

    [Fact]
    public async Task Payment_PartialAndMultiplePayments_CalculateBalanceAccurately()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var stay = CreateStandardCheckIn(1, 101, totalAmount: 10000, advancePaid: 2000);
        db.CheckIns.Add(stay);

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Aarav Sharma",
            Status = FolioStatus.Open,
            AdvancePaid = 2000m
        };
        // 10000 total charges
        folio.Items.Add(new FolioItem { FolioId = 1, Type = FolioItemType.RoomCharge, Description = "Room", Quantity = 1, UnitPrice = 10000, NetAmount = 10000, PostedBy = "Staff" });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var billing = new BillingService(db);

        // Partial payment 1: 3000 via UPI
        var err1 = await billing.RecordPaymentAsync(1, 3000m, PaymentMethod.UPI, "UPI-REF-001", "Staff");
        Assert.Null(err1);

        // Partial payment 2: 4000 via Card
        var err2 = await billing.RecordPaymentAsync(1, 4000m, PaymentMethod.Card, "CARD-TXN-002", "Staff");
        Assert.Null(err2);

        // Check Folio
        var computedFolio = await billing.FolioAsync(1);
        Assert.NotNull(computedFolio);
        Assert.Equal(10000m, computedFolio.GrandTotal);
        Assert.Equal(9000m, computedFolio.TotalPaid); // 2000 advance + 3000 + 4000
        Assert.Equal(1000m, computedFolio.OutstandingBalance);
        Assert.False(computedFolio.IsSettled);

        // Settle remaining 1000 via Cash
        var err3 = await billing.RecordPaymentAsync(1, 1000m, PaymentMethod.Cash, null, "Staff");
        Assert.Null(err3);

        var finalFolio = await billing.FolioAsync(1);
        Assert.Equal(0m, finalFolio!.OutstandingBalance);
        Assert.True(finalFolio.IsSettled);
    }

    [Fact]
    public async Task Payment_DuplicateGatewayCallback_IsIdempotent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var stay = CreateStandardCheckIn(1, 101, totalAmount: 5000);
        db.CheckIns.Add(stay);
        await db.SaveChangesAsync();

        var billing = new BillingService(db);

        // Initial callback
        var err1 = await billing.RecordPaymentAsync(1, 5000m, PaymentMethod.OnlineGateway, "GATEWAY-TXN-999", "Webhook", idempotencyKey: "gw-999");
        Assert.Null(err1);

        // Retried callback with same idempotency key
        var err2 = await billing.RecordPaymentAsync(1, 5000m, PaymentMethod.OnlineGateway, "GATEWAY-TXN-999", "Webhook", idempotencyKey: "gw-999");
        Assert.Null(err2);

        // Verify only 1 payment was added
        var paymentCount = await db.StayPayments.CountAsync(p => p.CheckInId == 1);
        Assert.Equal(1, paymentCount);
    }

    [Fact]
    public async Task Payment_RefundReversal_ReducesBalance_PreservesAuditTrail()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var stay = CreateStandardCheckIn(1, 101, totalAmount: 5000);
        db.CheckIns.Add(stay);
        var payment = new StayPayment
        {
            Id = 10,
            CheckInId = 1,
            Amount = 5000m,
            Method = PaymentMethod.Card,
            Reference = "CARD-REF-10",
            Status = PaymentStatus.Settled,
            RecordedBy = "Staff"
        };
        db.StayPayments.Add(payment);
        await db.SaveChangesAsync();

        var billing = new BillingService(db);

        // Refund 2000 due to early departure
        var err = await billing.RefundPaymentAsync(10, 2000m, "Partial refund for early departure", "Manager");
        Assert.Null(err);

        // Verify payments list contains negative entry
        var payments = await db.StayPayments.Where(p => p.CheckInId == 1).ToListAsync();
        Assert.Equal(2, payments.Count);
        Assert.Equal(3000m, payments.Sum(p => p.Amount)); // 5000 - 2000
    }

    // =========================================================================
    // 4. Ledger Principle: Adjustments, Discounts & Non-destructive Voids
    // =========================================================================

    [Fact]
    public async Task FolioAdjustment_RequiresMandatoryReason_AndUpdatesBalance()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var folio = new Folio { Id = 1, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open };
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);

        // Missing reason should throw
        await Assert.ThrowsAsync<ArgumentException>(() => ledger.PostAdjustmentAsync(1, 500m, "", "Staff"));

        // Valid adjustment with reason
        var adj = await ledger.PostAdjustmentAsync(1, 500m, "Late checkout fee approved by guest", "Manager");
        Assert.NotNull(adj);
        Assert.Equal(500m, adj.NetAmount);
        Assert.Equal(FolioItemType.Adjustment, adj.Type);

        var reloaded = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.Id == 1);
        Assert.Equal(500m, reloaded!.GrandTotal);
    }

    [Fact]
    public async Task FolioDiscount_RequiresMandatoryReason_AndAppliesReduction()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var folio = new Folio { Id = 1, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open };
        folio.Items.Add(new FolioItem { FolioId = 1, Type = FolioItemType.RoomCharge, Description = "Room", Quantity = 1, UnitPrice = 5000, NetAmount = 5000, PostedBy = "Staff" });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);

        var disc = await ledger.ApplyDiscountAsync(1, 500m, "Corporate partner 10% privilege discount", "Manager");
        Assert.NotNull(disc);
        Assert.Equal(-500m, disc.NetAmount);

        var reloaded = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.Id == 1);
        Assert.Equal(4500m, reloaded!.GrandTotal); // 5000 - 500
        Assert.Equal(500m, reloaded.DiscountTotal);
    }

    [Fact]
    public async Task FolioItem_Void_PreservesHistoricalRow_ExcludesFromGrandTotal()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var folio = new Folio { Id = 1, CheckInId = 1, GuestName = "Guest", Status = FolioStatus.Open };
        var item1 = new FolioItem { Id = 10, FolioId = 1, Type = FolioItemType.RoomService, Description = "Wrong Item", Quantity = 1, UnitPrice = 800, NetAmount = 800, PostedBy = "Staff" };
        var item2 = new FolioItem { Id = 11, FolioId = 1, Type = FolioItemType.RoomCharge, Description = "Room", Quantity = 1, UnitPrice = 4000, NetAmount = 4000, PostedBy = "Staff" };
        folio.Items.Add(item1);
        folio.Items.Add(item2);
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);

        // Voiding requires reason
        var errNoReason = await ledger.VoidChargeAsync(10, "", "Manager");
        Assert.NotNull(errNoReason);

        var errSuccess = await ledger.VoidChargeAsync(10, "Billed to wrong room by mistake", "Manager");
        Assert.Null(errSuccess);

        // Historical row MUST still exist in database
        var voidedRow = await db.FolioItems.FindAsync(10);
        Assert.NotNull(voidedRow);
        Assert.True(voidedRow.IsVoided);
        Assert.Equal("Billed to wrong room by mistake", voidedRow.VoidReason);
        Assert.Equal("Manager", voidedRow.VoidedBy);

        // Grand total must reflect only item2 (4000)
        var reloaded = await db.Folios.Include(f => f.Items).FirstOrDefaultAsync(f => f.Id == 1);
        Assert.Equal(4000m, reloaded!.GrandTotal);
    }

    // =========================================================================
    // 5. Tax Engine: Deterministic Rounding (AwayFromZero)
    // =========================================================================

    [Fact]
    public void TaxService_ExplicitAwayFromZeroRounding_AndGSTSplit()
    {
        var tax = new TaxService();

        // 12% on 3333.33 = 399.9996 -> rounds to 400.00
        var breakdown = tax.CalculateRoomTax(5000m, 3333.33m);
        Assert.Equal(0.12m, breakdown.Rate);
        Assert.Equal(400.00m, breakdown.TotalTax);
        Assert.Equal(200.00m, breakdown.Cgst);
        Assert.Equal(200.00m, breakdown.Sgst);
        Assert.Equal(breakdown.TotalTax, breakdown.Cgst + breakdown.Sgst);

        // Luxury tariff (>= 7500) gets 18%
        var luxury = tax.CalculateRoomTax(8000m, 8000m);
        Assert.Equal(0.18m, luxury.Rate);
        Assert.Equal(1440.00m, luxury.TotalTax);
        Assert.Equal(720.00m, luxury.Cgst);
        Assert.Equal(720.00m, luxury.Sgst);
    }

    // =========================================================================
    // 6. Invoice Domain & Generation Foundation
    // =========================================================================

    [Fact]
    public async Task InvoiceGeneration_FromSettledFolio_HasUniqueNumber_AndExactTotalsMatch()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var stay = CreateStandardCheckIn(1, 101, totalAmount: 5600);
        db.CheckIns.Add(stay);

        var folio = new Folio { Id = 1, CheckInId = 1, GuestName = "Aarav Sharma", Status = FolioStatus.Open, Currency = "INR" };
        folio.Items.Add(new FolioItem { FolioId = 1, Type = FolioItemType.RoomCharge, Description = "Room 101", Quantity = 1, UnitPrice = 5000, TaxAmount = 600, NetAmount = 5600, PostedBy = "Staff" });
        folio.Payments.Add(new StayPayment { CheckInId = 1, FolioId = 1, Amount = 5600, Method = PaymentMethod.Card, Reference = "CARD-01", Status = PaymentStatus.Settled, RecordedBy = "Staff" });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var invoiceService = new InvoiceService(db, audit, NullLogger<InvoiceService>.Instance);

        var invoice = await invoiceService.GenerateInvoiceForFolioAsync(1, "BillingClerk", guestGstin: "27AAAAA0000A1Z5");

        Assert.NotNull(invoice);
        Assert.StartsWith($"INV-{DateTime.UtcNow.Year}-", invoice.InvoiceNumber);
        Assert.Equal(5000m, invoice.SubTotal);
        Assert.Equal(600m, invoice.TaxAmount);
        Assert.Equal(5600m, invoice.GrandTotal);
        Assert.Equal(5600m, invoice.PaidAmount);
        Assert.Equal(0m, invoice.BalanceDue);
        Assert.Equal("Paid", invoice.Status);
        Assert.Single(invoice.Items);
        Assert.Single(invoice.Payments);

        // Generating again returns same invoice number (idempotent)
        var secondCall = await invoiceService.GenerateInvoiceForFolioAsync(1, "BillingClerk");
        Assert.Equal(invoice.InvoiceNumber, secondCall.InvoiceNumber);
        Assert.Equal(1, await db.Invoices.CountAsync(i => i.FolioId == 1));
    }

    // =========================================================================
    // 7. Safe Checkout Policy: Authoritative Ledger Balance & Housekeeping Trigger
    // =========================================================================

    [Fact]
    public async Task CheckOut_BlocksWhenUnsettled_AndClosesFolio_CreatesHousekeepingTaskWhenSettled()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Occupied });

        var stay = CreateStandardCheckIn(1, 101, totalAmount: 4000, advancePaid: 1000);
        db.CheckIns.Add(stay);

        var folio = new Folio { Id = 1, CheckInId = 1, GuestName = "Aarav Sharma", Status = FolioStatus.Open, AdvancePaid = 1000m };
        folio.Items.Add(new FolioItem { FolioId = 1, Type = FolioItemType.RoomCharge, Description = "Room", Quantity = 1, UnitPrice = 4000, NetAmount = 4000, PostedBy = "Staff" });
        db.Folios.Add(folio);
        await db.SaveChangesAsync();

        var billing = new BillingService(db);
        var checkOut = new CheckOutService(db, billing, NullLogger<CheckOutService>.Instance);

        // Attempt checkout with 3000 outstanding (4000 - 1000 advance) -> Must be BLOCKED
        var blockedErr = await checkOut.CheckOutAsync(1, "FrontDesk");
        Assert.NotNull(blockedErr);
        Assert.Contains("outstanding balance", blockedErr, StringComparison.OrdinalIgnoreCase);

        // Settle the remaining 3000
        var payErr = await billing.RecordPaymentAsync(1, 3000m, PaymentMethod.UPI, "UPI-SETTLE-01", "FrontDesk");
        Assert.Null(payErr);

        // Re-attempt checkout -> Must SUCCEED
        var successErr = await checkOut.CheckOutAsync(1, "FrontDesk");
        Assert.Null(successErr);

        // Verify StayDeparture recorded
        Assert.True(await db.StayDepartures.AnyAsync(d => d.CheckInId == 1));

        // Verify Folio closed
        var closedFolio = await db.Folios.FindAsync(1);
        Assert.Equal(FolioStatus.Closed, closedFolio!.Status);
        Assert.NotNull(closedFolio.ClosedAt);

        // Verify room transitioned to Dirty
        var roomOp = await db.RoomOperations.FindAsync(101);
        Assert.Equal(CleaningStatus.Dirty, roomOp!.CleaningStatus);

        // Verify high-priority Housekeeping task created automatically
        var task = await db.HousekeepingTasks.FirstOrDefaultAsync(t => t.RoomId == 101);
        Assert.NotNull(task);
        Assert.Equal(HousekeepingPriority.High, task.Priority);
        Assert.Equal(HousekeepingTaskType.CheckOutCleaning, task.TaskType);
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);
    }

    // =========================================================================
    // 8. Housekeeping Operational Backend: Assignment, Turnaround & Inspection
    // =========================================================================

    [Fact]
    public async Task HousekeepingTask_TurnaroundWorkflow_AssignCompleteInspect_TransitionsRoomStates()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Dirty });
        await db.SaveChangesAsync();

        var cleaningStatus = new RoomCleaningStatusService(db, NullLogger<RoomCleaningStatusService>.Instance);
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var housekeeping = new HousekeepingTaskService(db, cleaningStatus, audit, NullLogger<HousekeepingTaskService>.Instance);

        // 1. Create task
        var task = await housekeeping.CreateTaskAsync(101, HousekeepingTaskType.CheckOutCleaning, HousekeepingPriority.High, "Supervisor");
        Assert.Equal(HousekeepingTaskStatus.Pending, task.Status);

        // 2. Assign to attendant
        var assignErr = await housekeeping.AssignTaskAsync(task.Id, "Ramesh", "Supervisor");
        Assert.Null(assignErr);
        Assert.Equal(HousekeepingTaskStatus.InProgress, task.Status);
        Assert.Equal("Ramesh", task.AssignedTo);
        Assert.Equal(CleaningStatus.Cleaning, await cleaningStatus.GetStatusAsync(101));

        // 3. Attendant completes cleaning
        var completeErr = await housekeeping.CompleteCleaningTaskAsync(task.Id, "Ramesh", "Cleaned and sanitized");
        Assert.Null(completeErr);
        Assert.Equal(HousekeepingTaskStatus.Completed, task.Status);
        Assert.Equal(CleaningStatus.Inspected, await cleaningStatus.GetStatusAsync(101)); // awaiting supervisor inspection

        // 4. Supervisor inspects - Failed test first
        var failErr = await housekeeping.InspectTaskAsync(task.Id, passed: false, inspector: "Supervisor Sunita", notes: "Dust found on AC vent");
        Assert.Null(failErr);
        Assert.Equal(CleaningStatus.Dirty, await cleaningStatus.GetStatusAsync(101)); // room reverts to Dirty

        // 5. Re-clean & Pass inspection
        await housekeeping.CompleteCleaningTaskAsync(task.Id, "Ramesh", "AC vent cleaned");
        var passErr = await housekeeping.InspectTaskAsync(task.Id, passed: true, inspector: "Supervisor Sunita", notes: "All spotless");
        Assert.Null(passErr);
        Assert.Equal(CleaningStatus.Clean, await cleaningStatus.GetStatusAsync(101)); // room is now Clean!
        Assert.Equal(HousekeepingTaskStatus.Inspected, task.Status);

        // 6. Housekeeping board view model reflects clean count
        var board = await housekeeping.GetHousekeepingBoardAsync();
        Assert.Equal(1, board.CleanCount);
        Assert.Equal(0, board.DirtyCount);
    }

    // =========================================================================
    // 9. Maintenance / Out of Order Isolation
    // =========================================================================

    [Fact]
    public async Task Maintenance_BlocksAvailability_CannotBeBypassedByHousekeepingClean()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.RoomOperations.Add(new RoomOperation { RoomId = 101, CleaningStatus = CleaningStatus.Maintenance });
        await db.SaveChangesAsync();

        var avail = new RoomAvailabilityService(db);
        var cleaningStatus = new RoomCleaningStatusService(db, NullLogger<RoomCleaningStatusService>.Instance);

        // Check availability: Maintenance room MUST be blocked
        var checkResult = await avail.CheckAsync(101, DateTime.Today, DateTime.Today.AddDays(1));
        Assert.False(checkResult.IsAvailable);
        Assert.Contains("maintenance", checkResult.Reason, StringComparison.OrdinalIgnoreCase);

        // Attempt direct invalid transition from Maintenance -> Clean must be REJECTED by domain rules
        var transErr = await cleaningStatus.TransitionStatusAsync(101, CleaningStatus.Clean, "Staff");
        Assert.NotNull(transErr);
        Assert.Contains("Invalid transition", transErr);

        // Room must remain in Maintenance
        Assert.Equal(CleaningStatus.Maintenance, await cleaningStatus.GetStatusAsync(101));
    }

    // =========================================================================
    // 10. Concurrency & Idempotency Boundary Test
    // =========================================================================

    [Fact]
    public async Task Concurrent_DuplicateFoodOrderPosting_RemainsIdempotent()
    {
        var (db, conn) = await CreateTestDbAsync();
        using var _ = conn;

        var room = CreateStandardRoom(101);
        db.Room.Add(room);
        db.CheckIns.Add(CreateStandardCheckIn(1, 101));

        var folio = new Folio
        {
            Id = 1,
            CheckInId = 1,
            GuestName = "Aarav Sharma",
            RoomName = "Deluxe 101",
            Status = FolioStatus.Open
        };
        db.Folios.Add(folio);

        var foodOrder = new FoodOrder
        {
            Id = 255,
            RoomId = 101,
            GuestName = "Aarav Sharma",
            SubTotal = 1500m,
            TotalAmount = 1575m,
            Status = "Completed"
        };
        db.FoodOrders.Add(foodOrder);
        await db.SaveChangesAsync();

        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var ledger = new FolioLedgerService(db, new TaxService(), audit, NullLogger<FolioLedgerService>.Instance);
        var postingService = new FolioPostingService(db, ledger, audit, NullLogger<FolioPostingService>.Instance);

        // Run concurrent posting requests for the same order
        var task1 = postingService.PostFoodOrderToFolioAsync(255, "DeviceA");
        var task2 = postingService.PostFoodOrderToFolioAsync(255, "DeviceB");

        var results = await Task.WhenAll(task1, task2);

        Assert.True(results[0].Success);
        Assert.True(results[1].Success);
        // Exactly one should be initial posting and the other detected as already posted, or both point to same item
        Assert.True(results[0].AlreadyPosted || results[1].AlreadyPosted || results[0].FolioItemId == results[1].FolioItemId);

        // Verify database contains exactly ONE line item for order 255
        var itemsCount = await db.FolioItems.CountAsync(i => i.SourceType == "FoodOrder" && i.SourceId == "255");
        Assert.Equal(1, itemsCount);
    }
}

