using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Concierge;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Crm;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.GuestRecovery;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Laundry;
using Dotnetdashboard.Application.Luggage;
using Dotnetdashboard.Application.Minibar;
using Dotnetdashboard.Application.Reporting;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Application.Transport;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Phase3LuxuryHotelOperationsTests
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

    private static (FolioPostingService PostingSvc, FolioLedgerService LedgerSvc, TaxService TaxSvc, HotelAuditService AuditSvc) CreateBillingStack(ApplicationDbContext db)
    {
        var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var taxOptions = Options.Create(new TaxOptions
        {
            RoomStandardRate = 0.12m,
            RoomLuxuryRate = 0.18m,
            LuxuryThreshold = 7500m,
            FoodRate = 0.05m,
            ServiceRate = 0.05m
        });
        var taxSvc = new TaxService(taxOptions);
        var ledgerSvc = new FolioLedgerService(db, taxSvc, auditSvc, NullLogger<FolioLedgerService>.Instance);
        var postingSvc = new FolioPostingService(db, ledgerSvc, auditSvc, NullLogger<FolioPostingService>.Instance);

        return (postingSvc, ledgerSvc, taxSvc, auditSvc);
    }

    private static Room CreateTestRoom(int id = 501, string name = "501", int price = 10000, int occupancy = 2) =>
        new()
        {
            ID = id,
            Name = name,
            Floor = 5,
            RoomType = "Luxury Suite",
            BedType = "King Size",
            Price = price,
            Occupancy = occupancy,
            Extension = id,
            Adult = 2,
            Children = 1,
            ExtraAdult = 2000,
            Status = 1
        };

    // =========================================================================
    // 1. PROPERTY MODULAR CONFIGURATION TESTS
    // =========================================================================

    [Fact]
    public async Task PropertyConfiguration_ReturnsDefaultAndUpdatesSettings()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var svc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);

            var settings = await svc.GetSettingsAsync();
            Assert.NotNull(settings);
            Assert.True(settings.EnablePmsCore);
            Assert.True(settings.EnableHousekeeping);
            Assert.False(settings.EnableSpaModule); // Default disabled for non-spa properties

            // Enable Spa and Banquets
            settings.EnableSpaModule = true;
            settings.EnableBanquets = true;
            var updated = await svc.UpdateSettingsAsync(settings);

            Assert.True(updated.EnableSpaModule);
            Assert.True(updated.EnableBanquets);

            // Re-fetch to ensure persistence
            var refetched = await svc.GetSettingsAsync();
            Assert.True(refetched.EnableSpaModule);
            Assert.True(refetched.EnableBanquets);

            Assert.True(await svc.IsFeatureEnabledAsync(p => p.EnableSpaModule));
            Assert.False(await svc.IsFeatureEnabledAsync(p => p.EnableValetParking));
        }
    }

    // =========================================================================
    // 2. RESERVATION LIFECYCLE ENGINE TESTS
    // =========================================================================

    [Fact]
    public async Task ReservationLifecycle_CreateConfirmModifyAssignCancel_WorksCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var availSvc = new RoomAvailabilityService(db);
            var resSvc = new ReservationService(db, availSvc, null, NullLogger<ReservationService>.Instance);

            var room1 = CreateTestRoom(501, "501", 10000);
            var room2 = CreateTestRoom(502, "502", 12000);
            db.Room.AddRange(room1, room2);
            await db.SaveChangesAsync();

            // 1. Create Confirmed reservation
            var booking = new GuestBooking
            {
                GuestName = "Eleanor Vance",
                Email = "eleanor@example.com",
                MobileNo = "+919876543210",
                CheckInDate = DateTime.Today.AddDays(3),
                CheckOutDate = DateTime.Today.AddDays(6),
                RoomId = room1.ID,
                Adults = 2
            };
            var createErr = await resSvc.CreateAsync(booking);
            Assert.Null(createErr);
            Assert.Equal(BookingStatus.Confirmed, booking.Status);

            // 2. Modify Dates and party
            var modErr = await resSvc.ModifyAsync(booking.Id, DateTime.Today.AddDays(4), DateTime.Today.AddDays(7), room1.ID, 2, 0, "GuestRequest");
            Assert.Null(modErr);
            var fetched = await db.GuestBookings.FindAsync(booking.Id);
            Assert.Equal(DateTime.Today.AddDays(4), fetched!.CheckInDate);

            // 3. Reassign Room to Room 502
            var assignErr = await resSvc.AssignRoomAsync(booking.Id, room2.ID, "FrontDeskLead");
            Assert.Null(assignErr);
            fetched = await db.GuestBookings.FindAsync(booking.Id);
            Assert.Equal(room2.ID, fetched!.AssignedRoomId);
            Assert.Equal("502", fetched.AssignedRoomName);

            // 4. Cancel with reason
            var cancelErr = await resSvc.CancelAsync(booking.Id, "Flight Cancelled", "Manager");
            Assert.Null(cancelErr);
            fetched = await db.GuestBookings.FindAsync(booking.Id);
            Assert.Equal(BookingStatus.Cancelled, fetched!.Status);
            Assert.Equal("Flight Cancelled", fetched.CancellationReason);
            Assert.NotNull(fetched.CancelledAt);
        }
    }

    [Fact]
    public async Task ReservationService_NoShow_UpdatesStatusCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var availSvc = new RoomAvailabilityService(db);
            var resSvc = new ReservationService(db, availSvc, null, NullLogger<ReservationService>.Instance);

            var room = CreateTestRoom(503, "503", 8000);
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var booking = new GuestBooking
            {
                GuestName = "James Bond",
                Email = "007@mi6.gov.uk",
                MobileNo = "+44700000007",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                RoomId = room.ID,
                Adults = 1
            };
            await resSvc.CreateAsync(booking);

            var noShowErr = await resSvc.NoShowAsync(booking.Id, "NightAuditor");
            Assert.Null(noShowErr);

            var fetched = await db.GuestBookings.FindAsync(booking.Id);
            Assert.Equal(BookingStatus.NoShow, fetched!.Status);
        }
    }

    // =========================================================================
    // 3. GUEST CRM & VIP RECOGNITION TESTS
    // =========================================================================

    [Fact]
    public async Task GuestCrm_TracksSpendAndPromotesVipTier()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var crmSvc = new GuestCrmService(db, NullLogger<GuestCrmService>.Instance);

            var profile = await crmSvc.GetOrCreateProfileAsync("Sophia Laurent", "+919988776655", "sophia@example.com");
            Assert.Equal(GuestVipTier.Standard, profile.VipTier);

            // Record stay 1
            await crmSvc.RecordStayCompletedAsync(profile.Id, staySpend: 50000m, stayDate: DateTime.Today.AddMonths(-2));
            profile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal(1, profile!.TotalStaysCount);
            Assert.Equal(50000m, profile.TotalLifetimeSpend);

            // Record stay 2 -> triggers RepeatGuest upgrade
            await crmSvc.RecordStayCompletedAsync(profile.Id, staySpend: 60000m, stayDate: DateTime.Today.AddMonths(-1));
            profile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal(2, profile!.TotalStaysCount);
            Assert.Equal(110000m, profile.TotalLifetimeSpend);
            Assert.Equal(GuestVipTier.RepeatGuest, profile.VipTier);

            // Manually promote to VIP
            var vipErr = await crmSvc.SetVipTierAsync(profile.Id, GuestVipTier.VIP, "GeneralManager");
            Assert.Null(vipErr);
            profile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal(GuestVipTier.VIP, profile!.VipTier);

            // Update preferences
            var prefErr = await crmSvc.UpdatePreferencesAsync(
                profile.Id,
                roomPreferences: "High floor, extra feather pillows",
                dietaryRequirements: "Vegan, Gluten-Free",
                accessibilityNeeds: "None");
            Assert.Null(prefErr);

            profile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal("Vegan, Gluten-Free", profile!.DietaryRequirements);
            Assert.Equal("High floor, extra feather pillows", profile.RoomPreferences);
        }
    }

    // =========================================================================
    // 4. UNIFIED GUEST REQUESTS & SLA ESCALATION ENGINE TESTS
    // =========================================================================

    [Fact]
    public async Task GuestRequests_SlaCalculationAndLifecycle()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var slaOptions = Options.Create(new GuestRequestSlaOptions
            {
                DefaultHighMinutes = 15,
                DefaultNormalMinutes = 20,
                DefaultUrgentMinutes = 10,
                DefaultLowMinutes = 45
            });

            var reqSvc = new GuestRequestService(db, slaOptions, NullLogger<GuestRequestService>.Instance);

            var req = await reqSvc.CreateRequestAsync(new GuestServiceRequest
            {
                CheckInId = 10,
                RoomId = 305,
                RoomName = "305",
                GuestName = "Lord Arthur",
                Category = GuestRequestCategory.Housekeeping,
                Description = "Please provide 2 bath towels and 2 hand towels",
                Priority = "High"
            });

            Assert.Equal(GuestRequestStatus.New, req.Status);
            Assert.True(req.TargetResolutionMinutes > 0);
            Assert.True(req.DueAt > req.CreatedAt);

            // Acknowledge
            var ackErr = await reqSvc.AcknowledgeAsync(req.Id, "Attendant Priya");
            Assert.Null(ackErr);

            // Assign
            var assignErr = await reqSvc.AssignAsync(req.Id, "Attendant Priya", "Dispatcher");
            Assert.Null(assignErr);

            // Start Progress
            var startErr = await reqSvc.StartProgressAsync(req.Id, "Attendant Priya");
            Assert.Null(startErr);

            // Complete
            var compErr = await reqSvc.CompleteAsync(req.Id, "Towels delivered and accepted by guest", "Attendant Priya");
            Assert.Null(compErr);

            var fetched = await db.GuestServiceRequests.FindAsync(req.Id);
            Assert.Equal(GuestRequestStatus.Completed, fetched!.Status);
            Assert.NotNull(fetched.CompletedAt);
        }
    }

    [Fact]
    public async Task GuestRequests_DetectsOverdueAndEscalates()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var reqSvc = new GuestRequestService(db, null, NullLogger<GuestRequestService>.Instance);

            // Create manually overdue request
            var pastReq = new GuestServiceRequest
            {
                RoomName = "404",
                GuestName = "Overdue Guest",
                Category = GuestRequestCategory.Maintenance,
                Description = "AC Leak",
                Status = GuestRequestStatus.New,
                CreatedAt = DateTime.UtcNow.AddHours(-2),
                DueAt = DateTime.UtcNow.AddHours(-1) // 1 hour past due
            };
            db.GuestServiceRequests.Add(pastReq);
            await db.SaveChangesAsync();

            var overdueList = await reqSvc.GetOverdueRequestsAsync();
            Assert.Contains(overdueList, r => r.Id == pastReq.Id);

            var escalateErr = await reqSvc.EscalateAsync(pastReq.Id, "SLA Breached - Auto Escalated", "System");
            Assert.Null(escalateErr);

            var updated = await db.GuestServiceRequests.FindAsync(pastReq.Id);
            Assert.Equal(GuestRequestStatus.Escalated, updated!.Status);
            Assert.True(updated.EscalationLevel >= 1);
        }
    }

    // =========================================================================
    // 5. CONCIERGE & BELL DESK / LUGGAGE TESTS
    // =========================================================================

    [Fact]
    public async Task ConciergeAndLuggage_OperationsTrackCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var conciergeSvc = new ConciergeService(db, NullLogger<ConciergeService>.Instance);
            var luggageSvc = new LuggageService(db, NullLogger<LuggageService>.Instance);

            // Concierge
            var cReq = await conciergeSvc.CreateRequestAsync(new ConciergeRequest
            {
                StayId = 101,
                RoomName = "Suite 101",
                GuestName = "Lady Cynthia",
                Category = "HelicopterTour",
                Description = "City aerial tour for 2 guests at 15:00"
            });
            Assert.NotNull(cReq);
            Assert.Equal("Open", cReq.Status);

            await conciergeSvc.AssignOwnerAsync(cReq.Id, "Head Concierge Marcus");
            await conciergeSvc.CompleteRequestAsync(cReq.Id, "Confirmed booking ref #HL-992", "Marcus");
            var fetchedC = await db.ConciergeRequests.FindAsync(cReq.Id);
            Assert.Equal("Completed", fetchedC!.Status);

            // Luggage / Bell Desk
            var luggage = await luggageSvc.CheckInLuggageAsync(new LuggageRecord
            {
                CheckInId = 101,
                RoomName = "Suite 101",
                GuestName = "Lady Cynthia",
                BagCount = 4,
                StorageLocation = "Bell Closet Bay 3",
                Notes = "Fragile luggage with glass artifacts"
            }, "Bellman Raj");
            Assert.NotNull(luggage);
            Assert.StartsWith("BAG-", luggage.TagReference);

            await luggageSvc.MarkDeliveredToRoomAsync(luggage.Id, "Bellman Raj");
            var fetchedL = await db.LuggageRecords.FindAsync(luggage.Id);
            Assert.Equal("DeliveredToRoom", fetchedL!.Status);
            Assert.NotNull(fetchedL.CompletedAt);
        }
    }

    // =========================================================================
    // 6. LAUNDRY & MINIBAR FOLIO POSTING TESTS
    // =========================================================================

    [Fact]
    public async Task LaundryAndMinibar_PostAuthoritativeChargesToFolio()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, ledgerSvc, taxSvc, auditSvc) = CreateBillingStack(db);
            var laundrySvc = new LaundryService(db, postingSvc, NullLogger<LaundryService>.Instance);
            var minibarSvc = new MinibarService(db, postingSvc, NullLogger<MinibarService>.Instance);

            var room = CreateTestRoom(202, "202", 7000);
            db.Room.Add(room);

            // Create Stay
            var stay = new CheckIn
            {
                GuestName = "Alexander Hamilton",
                RoomId = room.ID,
                MobileNo = "9876543210",
                Email = "alexander@example.com",
                IdentityProof = "Passport",
                Remarks = "VIP",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                TotalAmount = 14000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // 1. Laundry Order
            var laundryOrder = await laundrySvc.RequestLaundryPickupAsync(new LaundryOrder
            {
                CheckInId = stay.Id,
                RoomName = "202",
                GuestName = "Alexander Hamilton",
                ItemDetails = "2 Suits Dry Cleaning, 4 Shirts Wash & Press",
                Amount = 1800m,
                TaxAmount = 90m
            });
            Assert.NotNull(laundryOrder);

            // Post Laundry to Folio
            var laundryRes = await laundrySvc.BillToRoomFolioAsync(laundryOrder.Id, "LaundrySupervisor");
            Assert.True(laundryRes.Success);
            var refetchedLaundry = await db.LaundryOrders.FindAsync(laundryOrder.Id);
            Assert.True(refetchedLaundry!.IsBilledToFolio);

            // 2. Minibar Consumption
            var minibarRes = await minibarSvc.RecordAndPostConsumptionAsync(
                stayId: stay.Id,
                roomId: room.ID,
                roomName: "202",
                itemName: "Highland Single Malt 50ml",
                quantity: 2,
                unitPrice: 850m,
                taxAmount: 85m,
                actor: "Attendant Maya"
            );
            Assert.True(minibarRes.Success);

            // Verify Folio contains both line items with taxes
            var folio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "Tester");
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.Laundry && i.SourceId == laundryOrder.Id.ToString());
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.MiniBar);
            Assert.True(folio.GrandTotal > (1800m + 1700m)); // Includes calculated taxes
        }
    }

    // =========================================================================
    // 7. ROOM SERVICE KDS & DELIVERY WORKFLOW TESTS
    // =========================================================================

    [Fact]
    public async Task RoomServiceWorkflow_TransitionsCleanlyThroughKds()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, _, _, _) = CreateBillingStack(db);
            var roomServiceWorkflow = new RoomServiceWorkflowService(db, postingSvc, NullLogger<RoomServiceWorkflowService>.Instance);

            var foodOrder = new FoodOrder
            {
                GuestName = "Chef Pierre",
                MobileNo = "9876543210",
                RoomName = "301",
                Status = RoomServiceStatus.Ordered,
                TotalAmount = 1450m
            };
            db.FoodOrders.Add(foodOrder);
            await db.SaveChangesAsync();

            // Accept
            var transErr1 = await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Accepted, "Chef Jacques");
            Assert.Null(transErr1);
            Assert.Equal(RoomServiceStatus.Accepted, (await db.FoodOrders.FindAsync(foodOrder.Id))!.Status);

            // Start Cooking
            var transErr2 = await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Preparing, "Chef Jacques");
            Assert.Null(transErr2);
            Assert.Equal(RoomServiceStatus.Preparing, (await db.FoodOrders.FindAsync(foodOrder.Id))!.Status);

            // Ready for dispatch
            var transErr3 = await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Ready, "Chef Jacques");
            Assert.Null(transErr3);
            Assert.Equal(RoomServiceStatus.Ready, (await db.FoodOrders.FindAsync(foodOrder.Id))!.Status);

            // Dispatch runner
            var transErr4 = await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.OutForDelivery, "Server Dev");
            Assert.Null(transErr4);
            Assert.Equal(RoomServiceStatus.OutForDelivery, (await db.FoodOrders.FindAsync(foodOrder.Id))!.Status);

            // Mark delivered
            var transErr5 = await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Delivered, "Server Dev");
            Assert.Null(transErr5);
            Assert.Equal(RoomServiceStatus.Delivered, (await db.FoodOrders.FindAsync(foodOrder.Id))!.Status);
        }
    }

    // =========================================================================
    // 8. TRANSPORT, WAKE-UP CALLS, LOST & FOUND, OCCASIONS TESTS
    // =========================================================================

    [Fact]
    public async Task AncillaryServices_ExecuteCleanly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var transportSvc = new TransportService(db, NullLogger<TransportService>.Instance);
            var wakeUpSvc = new WakeUpCallService(db, NullLogger<WakeUpCallService>.Instance);
            var lostFoundSvc = new LostAndFoundService(db, NullLogger<LostAndFoundService>.Instance);
            var occasionSvc = new SpecialOccasionService(db, NullLogger<SpecialOccasionService>.Instance);

            // Transport
            var transport = await transportSvc.BookTransportAsync(new TransportBooking
            {
                CheckInId = 201,
                GuestName = "Ambassador Rossi",
                ContactNumber = "+39061234567",
                BookingType = "AirportPickup",
                ScheduledDateTime = DateTime.UtcNow.AddHours(4),
                PickupLocation = "Terminal 3 Gate 4",
                DropLocation = "Hotel Lobby",
                VehicleType = "Mercedes S-Class",
                FlightOrTrainNumber = "AI-102"
            });
            Assert.Equal("Scheduled", transport.Status);
            await transportSvc.AssignDriverAsync(transport.Id, "Driver Amar", "+919811111111", "DL-01-AB-1234", "FleetManager");
            var fetchedT = await db.TransportBookings.FindAsync(transport.Id);
            Assert.Equal("Dispatched", fetchedT!.Status);

            // Wake-Up Call
            var wakeUp = await wakeUpSvc.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 201,
                RoomName = "Suite 401",
                GuestName = "Ambassador Rossi",
                ScheduledTime = DateTime.Today.AddHours(6).AddMinutes(30),
                SpecialInstructions = "Speak in Italian, connect morning espresso"
            });
            Assert.Equal("Scheduled", wakeUp.Status);
            await wakeUpSvc.MarkCompletedAsync(wakeUp.Id, "FrontDeskElena");
            var fetchedW = await db.WakeUpCalls.FindAsync(wakeUp.Id);
            Assert.Equal("Completed", fetchedW!.Status);

            // Lost & Found
            var item = await lostFoundSvc.RegisterItemAsync(new LostAndFoundItem
            {
                ItemName = "Gold Montblanc Fountain Pen",
                Description = "Valuable 18k nib fountain pen",
                LocationFound = "Lobby Lounge Table 4",
                FoundBy = "Cleaner Sita",
                StorageLocation = "Safe Locker 2B"
            }, "SecurityStaff");
            Assert.Equal("Found", item.Status);
            await lostFoundSvc.ClaimAndReturnItemAsync(item.Id, "Ambassador Rossi", "Passport Verified", "SecurityChief");
            var fetchedI = await db.LostAndFoundItems.FindAsync(item.Id);
            Assert.Equal("Claimed", fetchedI!.Status);

            // Special Occasion
            var occasion = await occasionSvc.RegisterOccasionAsync(new SpecialOccasion
            {
                CheckInId = 201,
                GuestName = "Ambassador Rossi",
                RoomName = "Suite 401",
                OccasionType = "Silver Wedding Anniversary",
                OccasionDate = DateTime.Today,
                Notes = "Chilled Dom Perignon & rose petal monogram decor"
            });
            Assert.Equal("Planned", occasion.Status);
            await occasionSvc.MarkFulfilledAsync(occasion.Id, "GuestRelationsManager");
            var fetchedO = await db.SpecialOccasions.FindAsync(occasion.Id);
            Assert.Equal("Fulfilled", fetchedO!.Status);
        }
    }

    // =========================================================================
    // 9. COMPLAINT RESOLUTION & SERVICE RECOVERY FOLIO COMPENSATION
    // =========================================================================

    [Fact]
    public async Task ComplaintService_AuthorizesServiceRecovery_ReducesFolioBalance()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, ledgerSvc, taxSvc, auditSvc) = CreateBillingStack(db);
            var complaintSvc = new ComplaintService(db, ledgerSvc, auditSvc, NullLogger<ComplaintService>.Instance);

            var room = CreateTestRoom(505, "505", 10000);
            db.Room.Add(room);

            var stay = new CheckIn
            {
                GuestName = "Sir Douglas",
                RoomId = room.ID,
                MobileNo = "9876543211",
                Email = "douglas@example.com",
                IdentityProof = "NationalID",
                Remarks = "Corporate",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                TotalAmount = 20000m
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // Post initial room charges via ledger
            var folio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "System");
            await ledgerSvc.PostInitialRoomChargesAsync(folio.Id, agreedNightlyRate: 10000m, nights: 1, extraAdults: 0, extraAdultRatePerNight: 0m, actor: "FrontDesk");

            var folioBefore = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "System");
            var balanceBefore = folioBefore.OutstandingBalance;
            Assert.True(balanceBefore >= 10000m);

            // Log complaint
            var complaint = await complaintSvc.LogComplaintAsync(new GuestComplaint
            {
                CheckInId = stay.Id,
                RoomName = "505",
                GuestName = "Sir Douglas",
                Department = "Engineering",
                IssueDescription = "Hot water pump failure for 45 minutes in morning",
                Severity = "Medium"
            }, "DutyManager");
            Assert.Equal("Open", complaint.Status);

            // Authorize 2000 service recovery credit
            var (recoveryErr, recoveryItem) = await complaintSvc.ApplyServiceRecoveryCompensationAsync(
                complaintId: complaint.Id,
                amount: 2000m,
                reason: "Apologized in person, offered 2000 courtesy credit on room folio",
                approver: "GeneralManager"
            );
            Assert.Null(recoveryErr);
            Assert.NotNull(recoveryItem);

            var folioAfter = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "System");
            Assert.Equal(balanceBefore - 2000m, folioAfter.OutstandingBalance);

            var updatedComplaint = await db.GuestComplaints.FindAsync(complaint.Id);
            Assert.True(updatedComplaint!.CompensationApproved);
            Assert.Equal(2000m, updatedComplaint.CompensationAmount);
        }
    }

    // =========================================================================
    // 10. STAY TIMELINE, DASHBOARD READ MODELS & IMMERSIVE CONTRACT
    // =========================================================================

    [Fact]
    public async Task ReadModelsAndTimeline_AggregateAccurately()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (postingSvc, ledgerSvc, taxSvc, auditSvc) = CreateBillingStack(db);
            var timelineSvc = new GuestStayTimelineService(db);
            var ownerSvc = new OwnerDashboardService(db);
            var managerSvc = new ManagerCommandCenterService(db);
            var billingSvc = new BillingService(db, taxSvc, auditSvc);
            var roomSvc = new ImmersiveRoomService(db, billingSvc);

            var room = CreateTestRoom(901, "901", 25000);
            db.Room.Add(room);
            db.RoomOperations.Add(new RoomOperation { RoomId = room.ID, CleaningStatus = CleaningStatus.Occupied });

            var stay = new CheckIn
            {
                GuestName = "Empress Noor",
                RoomId = room.ID,
                MobileNo = "9988776655",
                Email = "noor@example.com",
                IdentityProof = "DiplomaticPassport",
                Remarks = "State Guest",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(3),
                TotalAmount = 75000m,
                CreatedAt = DateTime.UtcNow
            };
            db.CheckIns.Add(stay);
            await db.SaveChangesAsync();

            // Post room charge via ledger
            var folio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "System");
            await ledgerSvc.PostInitialRoomChargesAsync(folio.Id, agreedNightlyRate: 25000m, nights: 1, extraAdults: 0, extraAdultRatePerNight: 0m, actor: "FrontDesk");

            // Timeline
            var timeline = await timelineSvc.BuildTimelineAsync(stay.Id);
            Assert.NotNull(timeline);
            Assert.Equal("Empress Noor", timeline.GuestName);
            Assert.NotEmpty(timeline.Events);

            // Owner KPIs
            var ownerKpis = await ownerSvc.GetDashboardAsync(propertyId: 1, asOf: DateTime.UtcNow);
            Assert.NotNull(ownerKpis);
            Assert.Equal(1, ownerKpis.TotalRooms);
            Assert.Equal(1, ownerKpis.RoomsOccupied);
            Assert.Equal(1, ownerKpis.ArrivalsToday);

            // Manager Command Center
            var mgrStatus = await managerSvc.GetCommandCenterAsync(propertyId: 1, asOf: DateTime.UtcNow);
            Assert.NotNull(mgrStatus);
            Assert.Equal(1, mgrStatus.InHouseGuests);

            // Immersive Room ViewModel
            var immersiveModel = await roomSvc.GetImmersiveRoomDataAsync(room.ID);
            Assert.NotNull(immersiveModel);
            Assert.Equal("901", immersiveModel.RoomName);
            Assert.True(immersiveModel.HasResidentGuest);
            Assert.Equal("Empress Noor", immersiveModel.Guest?.GuestName);
        }
    }

    // =========================================================================
    // 11. FULL CROSS-MODULE 21-STEP LUXURY HOTEL OPERATIONAL E2E TEST
    // =========================================================================

    [Fact]
    public async Task Complete21StepLuxuryHotelLifecycle_ExecutesAuthoritatively()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            // Set up all services
            var (postingSvc, ledgerSvc, taxSvc, auditSvc) = CreateBillingStack(db);
            var propSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
            var availSvc = new RoomAvailabilityService(db);
            var resSvc = new ReservationService(db, availSvc, null, NullLogger<ReservationService>.Instance);
            var crmSvc = new GuestCrmService(db, NullLogger<GuestCrmService>.Instance);
            var reqSvc = new GuestRequestService(db, null, NullLogger<GuestRequestService>.Instance);
            var conciergeSvc = new ConciergeService(db, NullLogger<ConciergeService>.Instance);
            var luggageSvc = new LuggageService(db, NullLogger<LuggageService>.Instance);
            var laundrySvc = new LaundryService(db, postingSvc, NullLogger<LaundryService>.Instance);
            var minibarSvc = new MinibarService(db, postingSvc, NullLogger<MinibarService>.Instance);
            var roomServiceWorkflow = new RoomServiceWorkflowService(db, postingSvc, NullLogger<RoomServiceWorkflowService>.Instance);
            var transportSvc = new TransportService(db, NullLogger<TransportService>.Instance);
            var wakeUpSvc = new WakeUpCallService(db, NullLogger<WakeUpCallService>.Instance);
            var lostFoundSvc = new LostAndFoundService(db, NullLogger<LostAndFoundService>.Instance);
            var occasionSvc = new SpecialOccasionService(db, NullLogger<SpecialOccasionService>.Instance);
            var complaintSvc = new ComplaintService(db, ledgerSvc, auditSvc, NullLogger<ComplaintService>.Instance);
            var timelineSvc = new GuestStayTimelineService(db);
            var ownerSvc = new OwnerDashboardService(db);
            var managerSvc = new ManagerCommandCenterService(db);
            var billingSvc = new BillingService(db, taxSvc, auditSvc);
            var immersiveSvc = new ImmersiveRoomService(db, billingSvc);

            // Prepare room
            var room = CreateTestRoom(1001, "1001", 15000);
            db.Room.Add(room);
            var roomOp = new RoomOperation { RoomId = room.ID, CleaningStatus = CleaningStatus.Clean };
            db.RoomOperations.Add(roomOp);
            await db.SaveChangesAsync();

            // STEP 1: Verify 5-star property configuration
            var propSettings = await propSvc.GetSettingsAsync();
            Assert.True(propSettings.EnablePmsCore);
            Assert.True(propSettings.EnableConcierge);
            Assert.True(propSettings.EnableBellDesk);
            Assert.True(propSettings.EnableLaundryService);
            Assert.True(propSettings.EnableMinibar);

            // STEP 2: Guest CRM profile created with VIP preferences
            var profile = await crmSvc.GetOrCreateProfileAsync("Vikramaditya Singhania", "+919999988888", "vikram@singhaniagroup.com");
            await crmSvc.UpdatePreferencesAsync(
                profile.Id,
                roomPreferences: "East facing, feather-free pillows",
                dietaryRequirements: "Jain, Warm herbal water",
                accessibilityNeeds: "None");
            await crmSvc.SetVipTierAsync(profile.Id, GuestVipTier.VVIP, "GeneralManager");
            profile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal(GuestVipTier.VVIP, profile!.VipTier);

            // STEP 3: Reservation created & confirmed for luxury suite
            var booking = new GuestBooking
            {
                GuestName = "Vikramaditya Singhania",
                Email = "vikram@singhaniagroup.com",
                MobileNo = "+919999988888",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                RoomId = room.ID,
                Adults = 2
            };
            var createErr = await resSvc.CreateAsync(booking);
            Assert.Null(createErr);
            await resSvc.AssignRoomAsync(booking.Id, room.ID, "FrontDeskManager");

            // STEP 4: Special occasion setup registered
            var occasion = await occasionSvc.RegisterOccasionAsync(new SpecialOccasion
            {
                CheckInId = 0,
                GuestName = "Vikramaditya Singhania",
                RoomName = "1001",
                OccasionType = "Milestone",
                OccasionDate = DateTime.Today,
                Notes = "Royal Silver Platter with Fresh Exotic Berries & GM letter"
            });
            await occasionSvc.MarkFulfilledAsync(occasion.Id, "GuestRelations");

            // STEP 5: Airport transport scheduled and dispatched
            var transport = await transportSvc.BookTransportAsync(new TransportBooking
            {
                CheckInId = 0,
                GuestName = "Vikramaditya Singhania",
                ContactNumber = "+919999988888",
                BookingType = "AirportPickup",
                ScheduledDateTime = DateTime.UtcNow,
                PickupLocation = "Private Aviation Terminal",
                DropLocation = "Hotel Grand Porch",
                VehicleType = "Rolls Royce Ghost",
                FlightOrTrainNumber = "VT-SRK"
            });
            await transportSvc.AssignDriverAsync(transport.Id, "Chauffeur Vikram", "+919800000000", "DL-01-RR-0001", "FleetSupervisor");
            await transportSvc.CompleteTransportAsync(transport.Id, "FleetSupervisor");

            // STEP 6: Guest arrives — Front Desk Check-in processed
            var stay = new CheckIn
            {
                GuestName = "Vikramaditya Singhania",
                RoomId = room.ID,
                MobileNo = "+919999988888",
                Email = "vikram@singhaniagroup.com",
                IdentityProof = "Aadhaar",
                Remarks = "Chairman Singhania Conglomerate",
                CheckInDate = DateTime.Today,
                CheckOutDate = DateTime.Today.AddDays(2),
                TotalAmount = 30000m,
                CreatedAt = DateTime.UtcNow
            };
            db.CheckIns.Add(stay);
            roomOp.CleaningStatus = CleaningStatus.Occupied;
            await db.SaveChangesAsync();

            // Post 2 room nights via ledger
            var stayFolio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "FrontDesk");
            await ledgerSvc.PostInitialRoomChargesAsync(stayFolio.Id, agreedNightlyRate: 15000m, nights: 2, extraAdults: 0, extraAdultRatePerNight: 0m, actor: "FrontDesk");

            // STEP 7: Bell desk intakes luggage and delivers bags to room
            var luggage = await luggageSvc.CheckInLuggageAsync(new LuggageRecord
            {
                CheckInId = stay.Id,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                BagCount = 6,
                StorageLocation = "Bell Porch Staging",
                Notes = "Suit bags and leather trunks"
            }, "HeadBellman Omar");
            await luggageSvc.MarkDeliveredToRoomAsync(luggage.Id, "Omar");

            // STEP 8: Concierge request handled
            var conciergeReq = await conciergeSvc.CreateRequestAsync(new ConciergeRequest
            {
                StayId = stay.Id,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                Category = "Experiences",
                Description = "Sunset private yacht charter on lake"
            });
            await conciergeSvc.AssignOwnerAsync(conciergeReq.Id, "Concierge Dev");
            await conciergeSvc.CompleteRequestAsync(conciergeReq.Id, "Charter captain confirmed ref #YACHT-88", "Dev");

            // STEP 9: In-Room Dining KDS workflow
            var foodOrder = new FoodOrder
            {
                GuestName = "Vikramaditya Singhania",
                MobileNo = "+919999988888",
                RoomId = room.ID,
                RoomName = "1001",
                Status = RoomServiceStatus.Ordered,
                TotalAmount = 4500m
            };
            db.FoodOrders.Add(foodOrder);
            await db.SaveChangesAsync();

            await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Accepted, "SousChef Ananya");
            await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Preparing, "SousChef Ananya");
            await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Ready, "SousChef Ananya");
            await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.OutForDelivery, "Server Karan");
            await roomServiceWorkflow.TransitionOrderStatusAsync(foodOrder.Id, RoomServiceStatus.Delivered, "Server Karan");
            await roomServiceWorkflow.BillOrderToRoomFolioAsync(foodOrder.Id, "Server Karan");

            // STEP 10: Laundry order processed & posted to Folio
            var laundry = await laundrySvc.RequestLaundryPickupAsync(new LaundryOrder
            {
                CheckInId = stay.Id,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                ItemDetails = "Express Silk Press: 3 Suits, 5 Shirts",
                Amount = 3200m,
                TaxAmount = 160m
            });
            await laundrySvc.BillToRoomFolioAsync(laundry.Id, "LaundryManager");

            // STEP 11: Minibar consumption recorded & posted to Folio
            await minibarSvc.RecordAndPostConsumptionAsync(
                stayId: stay.Id,
                roomId: room.ID,
                roomName: "1001",
                itemName: "San Pellegrino Sparkling 750ml",
                quantity: 4,
                unitPrice: 400m,
                taxAmount: 80m,
                actor: "FloorAttendant Sita"
            );

            // STEP 12: Guest submits request -> SLA tracked & dispatched
            var serviceReq = await reqSvc.CreateRequestAsync(new GuestServiceRequest
            {
                CheckInId = stay.Id,
                RoomId = room.ID,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                Category = GuestRequestCategory.Housekeeping,
                Description = "Need 6 wooden suit hangers and plush silk bathrobe",
                Priority = "Urgent"
            });
            await reqSvc.AssignAsync(serviceReq.Id, "Attendant Sita", "Supervisor");
            await reqSvc.StartProgressAsync(serviceReq.Id, "Attendant Sita");
            await reqSvc.CompleteAsync(serviceReq.Id, "Items delivered to guest personally", "Attendant Sita");

            // STEP 13: Wake-up call scheduled & completed
            var wakeUp = await wakeUpSvc.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = stay.Id,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                ScheduledTime = DateTime.Today.AddHours(7),
                SpecialInstructions = "Morning English newspaper outside door"
            });
            await wakeUpSvc.MarkCompletedAsync(wakeUp.Id, "FrontDeskPooja");

            // STEP 14: Minor complaint logged -> Service recovery discount posted to Folio
            var complaint = await complaintSvc.LogComplaintAsync(new GuestComplaint
            {
                CheckInId = stay.Id,
                RoomName = "1001",
                GuestName = "Vikramaditya Singhania",
                Department = "Engineering",
                IssueDescription = "Conference room Wi-Fi latency during board call",
                Severity = "Medium"
            }, "DutyManagerFarhan");

            var (recoveryErr, recoveryItem) = await complaintSvc.ApplyServiceRecoveryCompensationAsync(
                complaintId: complaint.Id,
                amount: 5000m,
                reason: "Provided dedicated 1Gbps private fiber SSID + 5000 folio courtesy discount",
                approver: "GeneralManager"
            );
            Assert.Null(recoveryErr);
            Assert.NotNull(recoveryItem);

            // STEP 15: Lost & Found item secured
            var lostItem = await lostFoundSvc.RegisterItemAsync(new LostAndFoundItem
            {
                ItemName = "Titanium Cufflinks with Singhania Crest",
                Description = "Jewellery cufflinks with Singhania crest",
                LocationFound = "Boardroom Suite 1",
                FoundBy = "SecurityOfficer Rajesh",
                StorageLocation = "Locker 1A"
            }, "SecurityStaff");
            await lostFoundSvc.ClaimAndReturnItemAsync(lostItem.Id, "Vikramaditya Singhania", "Security Verified", "SecurityChief");

            // STEP 16: Guest Stay Timeline verified across interactions
            var timeline = await timelineSvc.BuildTimelineAsync(stay.Id);
            Assert.NotNull(timeline);
            Assert.True(timeline.Events.Count >= 5);

            // STEP 17: Owner & Manager read models verify live metrics
            var ownerMetrics = await ownerSvc.GetDashboardAsync(1, DateTime.UtcNow);
            Assert.True(ownerMetrics.RoomsOccupied >= 1);

            var mgrStatus = await managerSvc.GetCommandCenterAsync(1, DateTime.UtcNow);
            Assert.True(mgrStatus.InHouseGuests >= 1);

            // STEP 18: Digital Twin Room Model verified
            var roomModel = await immersiveSvc.GetImmersiveRoomDataAsync(room.ID);
            Assert.NotNull(roomModel);
            Assert.Equal("1001", roomModel.RoomName);
            Assert.True(roomModel.HasResidentGuest);
            Assert.Equal("Vikramaditya Singhania", roomModel.Guest?.GuestName);

            // STEP 19: Inspect Folio balance
            var folio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "Auditor");
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.RoomCharge);
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.RoomService);
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.Laundry);
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.MiniBar);
            Assert.Contains(folio.Items, i => i.Type == FolioItemType.Adjustment); // The 5000 recovery credit
            Assert.True(folio.OutstandingBalance > 0);

            // STEP 20: Payment processed via corporate wire, balance brought to 0.00
            var totalOutstanding = folio.OutstandingBalance;
            var payment = new StayPayment
            {
                CheckInId = stay.Id,
                FolioId = folio.Id,
                Method = "CorporateWire",
                Amount = totalOutstanding,
                Status = "Settled",
                Reference = "WIRE-CORP-992812",
                RecordedBy = "Cashier"
            };
            db.StayPayments.Add(payment);
            await db.SaveChangesAsync();

            // Re-fetch folio to verify 0.00 settled balance
            folio = await ledgerSvc.GetOrCreateFolioForStayAsync(stay.Id, "Auditor");
            Assert.Equal(0.00m, folio.OutstandingBalance);

            // STEP 21: Express check-out completed, room released to Dirty, CRM updated
            db.StayDepartures.Add(new StayDeparture
            {
                CheckInId = stay.Id,
                DepartedAt = DateTime.UtcNow,
                RecordedBy = "FrontDeskLead"
            });
            roomOp.CleaningStatus = CleaningStatus.Dirty;
            await db.SaveChangesAsync();

            // Record completed stay in CRM
            await crmSvc.RecordStayCompletedAsync(profile.Id, staySpend: totalOutstanding, stayDate: DateTime.Today);
            var updatedProfile = await db.GuestProfiles.FindAsync(profile.Id);
            Assert.Equal(1, updatedProfile!.TotalStaysCount);
            Assert.Equal(totalOutstanding, updatedProfile.TotalLifetimeSpend);

            // Assert final room status
            var finalRoomOp = await db.RoomOperations.FirstOrDefaultAsync(o => o.RoomId == room.ID);
            Assert.Equal(CleaningStatus.Dirty, finalRoomOp!.CleaningStatus);
        }
    }
}
