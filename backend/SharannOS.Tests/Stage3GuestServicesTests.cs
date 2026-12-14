using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Concierge;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.GuestRecovery;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Housekeeping;
using Dotnetdashboard.Application.Luggage;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.ViewModels.GuestServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace SharannOS.Tests;

public class Stage3GuestServicesTests
{
    private class FakeTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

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

    private static (
        GuestRequestService RequestSvc,
        LuggageService LuggageSvc,
        WakeUpCallService WakeUpSvc,
        ConciergeService ConciergeSvc,
        SpecialOccasionService OccasionSvc,
        LostAndFoundService LostFoundSvc,
        ComplaintService ComplaintSvc,
        PropertyConfigurationService ConfigSvc,
        HotelAuditService AuditSvc,
        FolioLedgerService LedgerSvc) SetupServices(ApplicationDbContext db)
    {
        var auditSvc = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        var configSvc = new PropertyConfigurationService(db, NullLogger<PropertyConfigurationService>.Instance);
        var slaOptions = Options.Create(new GuestRequestSlaOptions());

        var requestSvc = new GuestRequestService(db, slaOptions, NullLogger<GuestRequestService>.Instance, auditSvc);
        var luggageSvc = new LuggageService(db, NullLogger<LuggageService>.Instance);
        var wakeUpSvc = new WakeUpCallService(db, NullLogger<WakeUpCallService>.Instance);
        var conciergeSvc = new ConciergeService(db, NullLogger<ConciergeService>.Instance);
        var occasionSvc = new SpecialOccasionService(db, NullLogger<SpecialOccasionService>.Instance);
        var lostFoundSvc = new LostAndFoundService(db, NullLogger<LostAndFoundService>.Instance);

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
        var complaintSvc = new ComplaintService(db, ledgerSvc, auditSvc, NullLogger<ComplaintService>.Instance);

        return (requestSvc, luggageSvc, wakeUpSvc, conciergeSvc, occasionSvc, lostFoundSvc, complaintSvc, configSvc, auditSvc, ledgerSvc);
    }

    private static GuestServicesController CreateGuestServicesController(
        ApplicationDbContext db,
        string role = "Concierge",
        string userName = "StaffMember",
        bool withCatalog = false)
    {
        var (requestSvc, luggageSvc, wakeUpSvc, conciergeSvc, occasionSvc, lostFoundSvc, complaintSvc, configSvc, _, _) = SetupServices(db);

        var catalog = new PropertyServiceCatalogService(db, configSvc);
        if (withCatalog)
            requestSvc = new GuestRequestService(db, catalogService: catalog);

        var controller = new GuestServicesController(
            db, requestSvc, luggageSvc, wakeUpSvc, conciergeSvc, occasionSvc, lostFoundSvc, complaintSvc, configSvc, catalog,
            NullLogger<GuestServicesController>.Instance);

        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, userName),
            new Claim(ClaimTypes.Role, role)
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
        controller.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
            controller.HttpContext, new FakeTempDataProvider());

        return controller;
    }

    [Fact]
    public async Task CreateRequest_ShowsDisabledServiceError_AndAcceptsItWhenEnabled()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var room = new Room { Name = "101", Floor = 1, PropertyId = 1 };
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var config = new PropertyConfigurationService(db);
            var settings = await config.GetSettingsAsync(1);
            settings.EnableConcierge = false;
            await config.UpdateSettingsAsync(settings);

            var controller = CreateGuestServicesController(db, withCatalog: true);
            var input = new CreateGuestRequestInput
            {
                RoomId = room.ID,
                RoomName = room.Name,
                GuestName = "Guest",
                Category = GuestRequestCategory.Concierge,
                Description = "Help with itinerary"
            };

            Assert.IsType<RedirectToActionResult>(await controller.CreateRequest(input));
            Assert.Contains("inactive", controller.TempData["ErrorMessage"]?.ToString());
            Assert.Empty(await db.GuestServiceRequests.ToListAsync());

            settings.EnableConcierge = true;
            await config.UpdateSettingsAsync(settings);
            Assert.IsType<RedirectToActionResult>(await controller.CreateRequest(input));
            Assert.Single(await db.GuestServiceRequests.ToListAsync());
        }
    }

    [Fact]
    public async Task RequestPicker_UsesOnlyCurrentlyAvailableCatalogServices()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var config = new PropertyConfigurationService(db);
            var settings = await config.GetSettingsAsync(1);
            settings.EnableConcierge = false;
            await config.UpdateSettingsAsync(settings);

            var controller = CreateGuestServicesController(db, withCatalog: true);
            var result = Assert.IsType<ViewResult>(await controller.Index());
            var model = Assert.IsType<GuestServicesDashboardViewModel>(result.Model);

            Assert.Contains(model.RequestServices, item => item.ServiceCategory == GuestRequestCategory.ExtraTowels);
            Assert.DoesNotContain(model.RequestServices, item => item.ServiceCategory == GuestRequestCategory.Water);
            Assert.DoesNotContain(model.RequestServices, item => item.ServiceCategory == GuestRequestCategory.Concierge);
            Assert.Equal(model.RequestServices.Count, model.RequestServices.Select(item => item.ServiceCategory).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Fact]
    public async Task CreateRequest_RequiresASelectedStayOrRoom()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var controller = CreateGuestServicesController(db);
            var result = await controller.CreateRequest(new CreateGuestRequestInput
            {
                RoomName = "101",
                GuestName = "Guest",
                Category = GuestRequestCategory.Concierge,
                Description = "Help with itinerary"
            });

            Assert.IsType<RedirectToActionResult>(result);
            Assert.Contains("Select an active stay", controller.TempData["ErrorMessage"]?.ToString());
            Assert.Empty(await db.GuestServiceRequests.ToListAsync());
        }
    }

    // =========================================================================
    // 1. RBAC & ACTION AUTHORIZATION
    // =========================================================================
    [Fact]
    public void GuestServicesController_HasExpected_ClassLevelAuthorization()
    {
        var classAuth = typeof(GuestServicesController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(classAuth);
        Assert.Equal("Admin,Manager,FrontDesk,Concierge", classAuth.Roles);
    }

    [Fact]
    public void ServiceRecoveryCompensation_IsStrictlyRestricted_ToAdminAndManager()
    {
        var method = typeof(GuestServicesController).GetMethod(nameof(GuestServicesController.ApplyServiceRecovery));
        Assert.NotNull(method);

        var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Equal("Admin,Manager", authAttr.Roles);
    }

    [Theory]
    [InlineData(nameof(GuestServicesController.CreateRequest))]
    [InlineData(nameof(GuestServicesController.AcknowledgeRequest))]
    [InlineData(nameof(GuestServicesController.AssignRequest))]
    [InlineData(nameof(GuestServicesController.StartRequest))]
    [InlineData(nameof(GuestServicesController.CompleteRequest))]
    [InlineData(nameof(GuestServicesController.CancelRequest))]
    [InlineData(nameof(GuestServicesController.EscalateRequest))]
    [InlineData(nameof(GuestServicesController.ReassignDepartment))]
    [InlineData(nameof(GuestServicesController.CheckInLuggage))]
    [InlineData(nameof(GuestServicesController.DeliverLuggage))]
    [InlineData(nameof(GuestServicesController.StoreLuggage))]
    [InlineData(nameof(GuestServicesController.ReleaseLuggage))]
    [InlineData(nameof(GuestServicesController.ScheduleWakeUp))]
    [InlineData(nameof(GuestServicesController.SnoozeWakeUp))]
    [InlineData(nameof(GuestServicesController.CompleteWakeUp))]
    [InlineData(nameof(GuestServicesController.CreateConciergeRequest))]
    [InlineData(nameof(GuestServicesController.ApplyServiceRecovery))]
    public void GuestServicesController_Mutations_RequireValidateAntiForgeryToken(string actionName)
    {
        var method = typeof(GuestServicesController).GetMethods()
            .FirstOrDefault(m => m.Name == actionName && m.GetCustomAttribute<HttpPostAttribute>() != null);

        Assert.NotNull(method);
        var antiForgeryAttr = method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>();
        Assert.NotNull(antiForgeryAttr);
    }

    // =========================================================================
    // 2. GUEST REQUEST LIFECYCLE & SLA ENGINE
    // =========================================================================
    [Fact]
    public async Task GuestRequest_CompleteLifecycle_SlaCalculated_TransitionsCorrectly()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (requestSvc, _, _, _, _, _, _, _, _, _) = SetupServices(db);

            var req = new GuestServiceRequest
            {
                RoomName = "Villa 101",
                GuestName = "Raja Vikramaditya",
                Category = GuestRequestCategory.ExtraTowels, // 20 min default SLA
                Priority = "Normal",
                Description = "2 extra plush bath sheets"
            };

            // 1. Create
            var created = await requestSvc.CreateRequestAsync(req);
            Assert.True(created.Id > 0);
            Assert.Equal(GuestRequestStatus.New, created.Status);
            Assert.Equal(15, created.TargetResolutionMinutes);
            Assert.True(created.DueAt > created.CreatedAt);
            Assert.Equal("Housekeeping", created.Department);

            // 2. Acknowledge
            var ackErr = await requestSvc.AcknowledgeAsync(created.Id, "DeskAgent");
            Assert.Null(ackErr);
            var afterAck = await db.GuestServiceRequests.FindAsync(created.Id);
            Assert.Equal(GuestRequestStatus.Acknowledged, afterAck!.Status);
            Assert.NotNull(afterAck.AcknowledgedAt);

            // 3. Assign
            var assignErr = await requestSvc.AssignAsync(created.Id, "Attendant Preeti", "DeskAgent");
            Assert.Null(assignErr);
            var afterAssign = await db.GuestServiceRequests.FindAsync(created.Id);
            Assert.Equal(GuestRequestStatus.Assigned, afterAssign!.Status);
            Assert.Equal("Attendant Preeti", afterAssign.AssignedTo);
            Assert.NotNull(afterAssign.AssignedAt);

            // 4. InProgress
            var startErr = await requestSvc.StartProgressAsync(created.Id, "Attendant Preeti");
            Assert.Null(startErr);
            var afterStart = await db.GuestServiceRequests.FindAsync(created.Id);
            Assert.Equal(GuestRequestStatus.InProgress, afterStart!.Status);
            Assert.NotNull(afterStart.StartedAt);

            // 5. Complete
            var compErr = await requestSvc.CompleteAsync(created.Id, "Delivered and placed in bath area", "Attendant Preeti");
            Assert.Null(compErr);
            var completed = await db.GuestServiceRequests.FindAsync(created.Id);
            Assert.Equal(GuestRequestStatus.Completed, completed!.Status);
            Assert.NotNull(completed.CompletedAt);
            Assert.Equal("Delivered and placed in bath area", completed.ResolutionDetails);
        }
    }

    // =========================================================================
    // 3. INTERDEPARTMENTAL HANDOFF (Mandatory Corrections #1, #5, #6)
    // =========================================================================
    [Fact]
    public async Task InterdepartmentalHandoff_PreservesLineage_ResetsStatusToNew_ClearsAssignee_NoDuplicateRows()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (requestSvc, _, _, _, _, _, _, _, auditSvc, _) = SetupServices(db);

            var req = new GuestServiceRequest
            {
                RoomName = "Suite 305",
                GuestName = "Maharani Gayatri",
                Category = GuestRequestCategory.Concierge,
                Department = "Concierge",
                Priority = "High",
                Description = "Luggage transfer to lake pavilion",
                TargetResolutionMinutes = 45,
                CreatedAt = DateTime.UtcNow.AddMinutes(-10),
                DueAt = DateTime.UtcNow.AddMinutes(35),
                Status = GuestRequestStatus.Assigned,
                AssignedTo = "Concierge Rohan",
                AssignedAt = DateTime.UtcNow.AddMinutes(-5)
            };
            db.GuestServiceRequests.Add(req);
            await db.SaveChangesAsync();

            var originalId = req.Id;
            var originalCreatedAt = req.CreatedAt;
            var originalDueAt = req.DueAt;
            var originalPriority = req.Priority;

            // Execute Handoff to BellDesk
            var handoffErr = await requestSvc.ReassignDepartmentAsync(
                originalId,
                "BellDesk",
                "Requires bell porter cart for heavy luggage transport",
                "ConciergeRohan");

            Assert.Null(handoffErr);

            // Verify single row updated (NO DUPLICATE ROWS)
            var totalCount = await db.GuestServiceRequests.CountAsync();
            Assert.Equal(1, totalCount);

            var reassigned = await db.GuestServiceRequests.FindAsync(originalId);
            Assert.NotNull(reassigned);

            // Mandated Invariants
            Assert.Equal(originalId, reassigned.Id);
            Assert.Equal(originalCreatedAt, reassigned.CreatedAt);
            Assert.Equal(originalDueAt, reassigned.DueAt); // SLA DueAt is STRICTLY preserved!
            Assert.Equal(originalPriority, reassigned.Priority);
            Assert.Equal("BellDesk", reassigned.Department);
            Assert.Equal(string.Empty, reassigned.AssignedTo); // Assignee cleared!
            Assert.Null(reassigned.AssignedAt);                // Assign date cleared!
            Assert.Equal(GuestRequestStatus.New, reassigned.Status); // Status is NEW: receiving department must explicitly acknowledge!

            // Authoritative Audit Log check
            var auditEntry = await db.HotelAuditLogs
                .FirstOrDefaultAsync(a => a.EntityName == "GuestServiceRequest" && a.EntityId == originalId.ToString());
            Assert.NotNull(auditEntry);
            Assert.Equal("ReassignDepartment", auditEntry.Action);
            Assert.Contains("Concierge", auditEntry.DetailsJson);
            Assert.Contains("BellDesk", auditEntry.DetailsJson);
            Assert.Contains("Requires bell porter cart", auditEntry.DetailsJson);
        }
    }

    [Fact]
    public async Task InterdepartmentalHandoff_PreservesOverdueCondition_ForReceivingDepartment()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (requestSvc, _, _, _, _, _, _, _, _, _) = SetupServices(db);

            var pastTime = DateTime.UtcNow.AddMinutes(-30);
            var req = new GuestServiceRequest
            {
                RoomName = "Room 202",
                GuestName = "Countess Elena",
                Category = GuestRequestCategory.Maintenance,
                Department = "Engineering",
                Priority = "Urgent",
                Description = "AC water dripping",
                TargetResolutionMinutes = 15,
                CreatedAt = pastTime,
                DueAt = pastTime.AddMinutes(15), // Was due 15 mins ago (BREACHED)
                Status = GuestRequestStatus.InProgress
            };
            db.GuestServiceRequests.Add(req);
            await db.SaveChangesAsync();

            Assert.True(GuestRequestService.IsOverdue(req));

            // Handoff to Housekeeping
            await requestSvc.ReassignDepartmentAsync(req.Id, "Housekeeping", "Requires mopping and dry linen after leak fix", "Technician");

            var updated = await db.GuestServiceRequests.FindAsync(req.Id);
            Assert.NotNull(updated);
            Assert.Equal("Housekeeping", updated.Department);
            Assert.Equal(GuestRequestStatus.New, updated.Status);

            // Crucial: Breach condition is NOT erased
            Assert.True(GuestRequestService.IsOverdue(updated));
            Assert.Equal(req.DueAt, updated.DueAt); // Deadline unchanged
        }
    }

    // =========================================================================
    // 4. DEPARTMENTAL SCOPED FULFILLMENT ACROSS ALL ROUTES (Mandatory Correction #2)
    // =========================================================================
    [Fact]
    public async Task Housekeeping_Maintenance_And_Ird_FulfillRoutedRequests_OnSameDatabaseRow()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (requestSvc, _, _, _, _, _, _, _, auditSvc, _) = SetupServices(db);

            // 1. Create a request routed to Housekeeping
            var hkReq = await requestSvc.CreateRequestAsync(new GuestServiceRequest
            {
                RoomName = "Room 105",
                GuestName = "Guest Ananya",
                Category = GuestRequestCategory.Toiletries,
                Department = "Housekeeping",
                Description = "Organic herbal toiletries kit"
            });

            // 2. Create a request routed to Engineering
            var engReq = await requestSvc.CreateRequestAsync(new GuestServiceRequest
            {
                RoomName = "Room 208",
                GuestName = "Guest Kabir",
                Category = GuestRequestCategory.Maintenance,
                Department = "Engineering",
                Description = "Balcony lock stiff"
            });

            // 3. Create a request routed to InRoomDining
            var irdReq = await requestSvc.CreateRequestAsync(new GuestServiceRequest
            {
                RoomName = "Room 312",
                GuestName = "Guest Zoya",
                Category = GuestRequestCategory.DiningAssistance,
                Department = "InRoomDining",
                Description = "High tea service set"
            });

            var cleaningSvc = new RoomCleaningStatusService(db, NullLogger<RoomCleaningStatusService>.Instance);
            var hkTaskSvc = new HousekeepingTaskService(db, cleaningSvc, auditSvc, NullLogger<HousekeepingTaskService>.Instance);

            // A) Test Housekeeping Attendant acting on Housekeeping request
            var hkController = new HousekeepingController(db, hkTaskSvc, cleaningSvc, NullLogger<HousekeepingController>.Instance, requestSvc);
            var hkUser = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "hk_attendant"),
                new Claim(ClaimTypes.Role, "Housekeeping")
            }, "TestAuth"));
            hkController.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = hkUser } };
            hkController.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(hkController.HttpContext, new FakeTempDataProvider());

            var hkAckResult = await hkController.AcknowledgeGuestRequest(hkReq.Id);
            Assert.IsType<RedirectToActionResult>(hkAckResult);

            var afterHkAck = await db.GuestServiceRequests.FindAsync(hkReq.Id);
            Assert.Equal(GuestRequestStatus.Acknowledged, afterHkAck!.Status);

            // Housekeeping attempting to action Engineering request must be FORBIDDEN
            var hkActionEng = await hkController.AcknowledgeGuestRequest(engReq.Id);
            Assert.IsType<ForbidResult>(hkActionEng);

            // Housekeeping completing its own request
            await hkController.CompleteGuestRequest(hkReq.Id, "Delivered toiletries kit to room");
            var completedHk = await db.GuestServiceRequests.FindAsync(hkReq.Id);
            Assert.Equal(GuestRequestStatus.Completed, completedHk!.Status);
            Assert.Equal(hkReq.Id, completedHk.Id); // EXACT SAME ROW

            // B) Test Maintenance Technician acting on Engineering request
            var maintController = new HousekeepingController(db, hkTaskSvc, cleaningSvc, NullLogger<HousekeepingController>.Instance, requestSvc);
            var maintUser = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "technician_raj"),
                new Claim(ClaimTypes.Role, "Maintenance")
            }, "TestAuth"));
            maintController.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = maintUser } };
            maintController.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(maintController.HttpContext, new FakeTempDataProvider());

            // Maintenance acknowledging Engineering request succeeds
            var engAckResult = await maintController.AcknowledgeGuestRequest(engReq.Id);
            Assert.IsType<RedirectToActionResult>(engAckResult);
            var afterEngAck = await db.GuestServiceRequests.FindAsync(engReq.Id);
            Assert.Equal(GuestRequestStatus.Acknowledged, afterEngAck!.Status);

            // Maintenance attempting to action Housekeeping request is FORBIDDEN
            var maintActionHk = await maintController.AssignGuestRequest(hkReq.Id, "Attendant");
            Assert.IsType<ForbidResult>(maintActionHk);

            // C) Test F&B Staff acting on InRoomDining request in FoodOrdersController
            var nightAuditSvc = new NightAuditService(db, NullLogger<NightAuditService>.Instance);
            var fnbController = new FoodOrdersController(db, null!, nightAuditSvc, null!, requestSvc);
            var fnbUser = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "runner_suman"),
                new Claim(ClaimTypes.Role, "FnbService")
            }, "TestAuth"));
            fnbController.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = fnbUser } };
            fnbController.TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(fnbController.HttpContext, new FakeTempDataProvider());

            var fnbAckResult = await fnbController.AcknowledgeGuestRequest(irdReq.Id);
            Assert.IsType<RedirectToActionResult>(fnbAckResult);
            var afterFnbAck = await db.GuestServiceRequests.FindAsync(irdReq.Id);
            Assert.Equal(GuestRequestStatus.Acknowledged, afterFnbAck!.Status);

            var fnbCompResult = await fnbController.CompleteGuestRequest(irdReq.Id, "High tea served with scones");
            Assert.IsType<RedirectToActionResult>(fnbCompResult);
            var afterFnbComp = await db.GuestServiceRequests.FindAsync(irdReq.Id);
            Assert.Equal(GuestRequestStatus.Completed, afterFnbComp!.Status);
            Assert.Equal(irdReq.Id, afterFnbComp.Id); // EXACT SAME ROW
        }
    }

    // =========================================================================
    // 5. BELL DESK & LUGGAGE WORKFLOWS (Mandatory Corrections #3 & #10)
    // =========================================================================
    [Fact]
    public async Task Luggage_ScenarioC1_ArrivalDelivery_GeneratesTag_DeliversToRoom()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, luggageSvc, _, _, _, _, _, _, _, _) = SetupServices(db);

            var record = new LuggageRecord
            {
                GuestName = "Lord Sterling",
                RoomName = "Heritage Suite 12",
                OperationType = "ArrivalDelivery",
                BagCount = 4,
                StorageLocation = "LobbyPorch"
            };

            // Intake
            var intake = await luggageSvc.CheckInLuggageAsync(record, "BellCaptain");
            Assert.True(intake.Id > 0);
            Assert.Matches(@"^BAG-\d{6}-[A-Z0-9]{4}$", intake.TagReference);
            Assert.Equal("CheckedIn", intake.Status);

            // In-Transit
            var transitErr = await luggageSvc.MarkInTransitAsync(intake.Id, "Porter Dev", "BellCaptain");
            Assert.Null(transitErr);
            var inTransit = await db.LuggageRecords.FindAsync(intake.Id);
            Assert.Equal("InTransit", inTransit!.Status);
            Assert.Equal("Porter Dev", inTransit.AssignedStaff);

            // Delivered to Room (Terminal state for ArrivalDelivery)
            var deliverErr = await luggageSvc.MarkDeliveredToRoomAsync(intake.Id, "Porter Dev", "BellCaptain");
            Assert.Null(deliverErr);

            var delivered = await db.LuggageRecords.FindAsync(intake.Id);
            Assert.Equal("DeliveredToRoom", delivered!.Status);
            Assert.NotNull(delivered.CompletedAt);
        }
    }

    [Fact]
    public async Task Luggage_ScenarioC2_StoredAndDeparture_StoresAndReleasesToGuest()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, luggageSvc, _, _, _, _, _, _, _, _) = SetupServices(db);

            var record = new LuggageRecord
            {
                GuestName = "Ambassador Chen",
                OperationType = "TemporaryStorage",
                BagCount = 2,
                StorageLocation = "BellDeskCloset"
            };

            // Intake
            var intake = await luggageSvc.CheckInLuggageAsync(record, "BellCaptain");
            Assert.Matches(@"^BAG-\d{6}-[A-Z0-9]{4}$", intake.TagReference);

            // Store in Closet
            var storeErr = await luggageSvc.MarkPickupCompletedAsync(intake.Id, "SecureCloset-B4", "BellCaptain");
            Assert.Null(storeErr);

            var stored = await db.LuggageRecords.FindAsync(intake.Id);
            Assert.Equal("Stored", stored!.Status);
            Assert.Equal("SecureCloset-B4", stored.StorageLocation);

            // Release to Guest (Terminal state for Storage/Departure)
            var releaseErr = await luggageSvc.ReleaseToGuestAsync(intake.Id, "BellCaptain");
            Assert.Null(releaseErr);

            var released = await db.LuggageRecords.FindAsync(intake.Id);
            Assert.Equal("ReleasedToGuest", released!.Status);
            Assert.NotNull(released.CompletedAt);
        }
    }

    // =========================================================================
    // 6. WAKE-UP CALLS (Mandatory Correction #4)
    // =========================================================================
    [Fact]
    public async Task WakeUpCall_Schedule_RetryAddsNextRetry_CompleteByOperator()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, wakeUpSvc, _, _, _, _, _, _, _) = SetupServices(db);

            var scheduledTime = DateTime.UtcNow.Date.AddDays(1).AddHours(6);
            var call = new WakeUpCall
            {
                RoomName = "Villa 202",
                GuestName = "Baroness Von Bloom",
                ScheduledTime = scheduledTime,
                SpecialInstructions = "Quiet chime preferred, call again if unanswered" // Neutral Call Instructions
            };

            // 1. Schedule
            var created = await wakeUpSvc.ScheduleWakeUpCallAsync(call);
            Assert.True(created.Id > 0);
            Assert.Equal("Scheduled", created.Status);
            Assert.Equal(0, created.SnoozeCount);

            // 2. Schedule retry (+10 Minutes)
            var snoozeErr = await wakeUpSvc.SnoozeCallAsync(created.Id, 10, "NightOperator");
            Assert.Null(snoozeErr);

            var snoozed = await db.WakeUpCalls.FindAsync(created.Id);
            Assert.NotNull(snoozed);
            Assert.Equal(WakeUpCallStatus.RetryRequired, snoozed.Status);
            Assert.Equal(1, snoozed.SnoozeCount);
            Assert.Equal(scheduledTime, snoozed.ScheduledTime);
            Assert.NotNull(snoozed.NextRetryAt);

            // 3. Complete by Operator
            var compErr = await wakeUpSvc.MarkCompletedAsync(created.Id, "OperatorNeel");
            Assert.Null(compErr);

            var completed = await db.WakeUpCalls.FindAsync(created.Id);
            Assert.NotNull(completed);
            Assert.Equal("Completed", completed.Status);
            Assert.Equal("OperatorNeel", completed.CompletedBy);
            Assert.NotNull(completed.CompletedAt);
        }
    }

    // =========================================================================
    // 7. STRICT PRIVACY PROJECTION (Mandatory Correction #7)
    // =========================================================================
    [Fact]
    public async Task SanitizedStayContext_StrictlyOmits_FinancialAndIdentityData_ForConcierge()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            // Seed confidential GuestProfile and CheckIn
            var profile = new GuestProfile
            {
                FullName = "Rao Bahadur Yashwant",
                MobileNo = "+919876543210",
                Email = "yashwant@palace.in",
                IdentificationType = "Aadhaar",
                IdentificationNumber = "9988-7766-5544", // SENSITIVE
                VipTier = GuestVipTier.VIP,
                TotalStaysCount = 5,
                TotalLifetimeSpend = 245000m,           // SENSITIVE FOR NON-MANAGERS
                RoomPreferences = "Feather pillows, high floor",
                AccessibilityNeeds = "Ground floor or elevator access",
                DietaryRequirements = "Pure Vegetarian"
            };
            db.GuestProfiles.Add(profile);

            var room = new Room
            {
                Name = "Suite 401",
                RoomType = "Palace Suite",
                Floor = 4
            };
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var checkIn = new CheckIn
            {
                GuestName = "Rao Bahadur Yashwant",
                MobileNo = "+919876543210",
                Email = "yashwant@palace.in",
                RoomId = room.ID,
                IdentityProof = "Scanned Passport Copy & Aadhaar", // SENSITIVE
                AdvancePaid = 50000m,                             // SENSITIVE
                TotalAmount = 180000m,                            // SENSITIVE
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(3),
                Remarks = "VIP guest arrival"
            };
            db.CheckIns.Add(checkIn);
            await db.SaveChangesAsync();

            // 1. Query as Concierge (Non-Manager)
            var conciergeController = CreateGuestServicesController(db, role: "Concierge", userName: "ConciergeAditi");
            var result = await conciergeController.GetSanitizedStayContext(checkIn.Id) as JsonResult;

            Assert.NotNull(result);
            var sanitized = result.Value as SanitizedStayContextViewModel;
            Assert.NotNull(sanitized);

            // Operational data is visible
            Assert.Equal("Rao Bahadur Yashwant", sanitized.GuestName);
            Assert.Equal("Suite 401", sanitized.RoomName);
            Assert.Equal(GuestVipTier.VIP, sanitized.VipTier);
            Assert.Equal("Feather pillows, high floor", sanitized.RoomPreferences);
            Assert.Equal("Ground floor or elevator access", sanitized.AccessibilityNeeds);
            Assert.Equal("Pure Vegetarian", sanitized.DietaryRequirements);

            // SENSITIVE FINANCIAL & ID DATA IS STRICTLY MASKED / NULL
            Assert.False(sanitized.CanViewFinancialProfile);
            Assert.Null(sanitized.TotalLifetimeSpend); // Masked for Concierge!

            // Verify confidential properties don't even exist on ViewModel
            var vmProps = typeof(SanitizedStayContextViewModel).GetProperties().Select(p => p.Name).ToList();
            Assert.DoesNotContain("IdentityProof", vmProps);
            Assert.DoesNotContain("IdentificationNumber", vmProps);
            Assert.DoesNotContain("AdvancePaid", vmProps);
            Assert.DoesNotContain("TotalAmount", vmProps);
            Assert.DoesNotContain("FolioBalance", vmProps);

            // 2. Query as Manager (Authorized)
            var managerController = CreateGuestServicesController(db, role: "Manager", userName: "ManagerVikram");
            var mgrResult = await managerController.GetSanitizedStayContext(checkIn.Id) as JsonResult;

            Assert.NotNull(mgrResult);
            var mgrSanitized = mgrResult.Value as SanitizedStayContextViewModel;
            Assert.NotNull(mgrSanitized);
            Assert.True(mgrSanitized.CanViewFinancialProfile);
            Assert.Equal(245000m, mgrSanitized.TotalLifetimeSpend); // Exposed only to Manager/Admin!
        }
    }

    // =========================================================================
    // 8. SERVICE RECOVERY COMPENSATION RESTRICTION (Mandatory Correction #8)
    // =========================================================================
    [Fact]
    public async Task ServiceRecoveryCompensation_PostsToFolioLedger_OnlyWhenApprovedByManager()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var (_, _, _, _, _, _, complaintSvc, _, _, ledgerSvc) = SetupServices(db);

            var room = new Room { Name = "Room 102", Floor = 1 };
            db.Room.Add(room);
            await db.SaveChangesAsync();

            var checkIn = new CheckIn
            {
                GuestName = "Lady Margaret",
                MobileNo = "+919900112233",
                Email = "margaret@uk.org",
                RoomId = room.ID,
                CheckInDate = DateTime.UtcNow.Date,
                CheckOutDate = DateTime.UtcNow.Date.AddDays(2),
                Remarks = "Deluxe stay"
            };
            db.CheckIns.Add(checkIn);
            await db.SaveChangesAsync();

            // Create open folio for stay
            var folio = await ledgerSvc.GetOrCreateFolioForStayAsync(checkIn.Id, "FrontDesk");

            // Log complaint
            var complaint = await complaintSvc.LogComplaintAsync(new GuestComplaint
            {
                CheckInId = checkIn.Id,
                RoomId = room.ID,
                RoomName = room.Name,
                GuestName = checkIn.GuestName,
                Department = "Housekeeping",
                Severity = "High",
                IssueDescription = "No hot water during morning hours"
            }, "FrontDesk");

            // Attempt compensation via Manager
            var managerController = CreateGuestServicesController(db, role: "Manager", userName: "DutyManager");
            var result = await managerController.ApplyServiceRecovery(new ServiceRecoveryCompensationInput
            {
                ComplaintId = complaint.Id,
                Amount = 1500m,
                Reason = "Approved 1500 INR credit adjustment due to hot water boiler disruption"
            }) as RedirectToActionResult;

            Assert.NotNull(result);
            Assert.Contains("credit of", managerController.TempData["SuccessMessage"]?.ToString() ?? "");

            // Verify Folio Ledger has received the credit adjustment
            var updatedFolio = await db.Folios.Include(f => f.Items).FirstAsync(f => f.Id == folio.Id);
            var creditItem = updatedFolio.Items.FirstOrDefault(i => i.Description.Contains("hot water boiler disruption"));
            Assert.NotNull(creditItem);
            Assert.Equal(-1500m, creditItem.NetAmount); // Credit adjustment on folio ledger
        }
    }

    // =========================================================================
    // 9. FEATURE FLAGS (Mandatory Correction #9)
    // =========================================================================
    [Fact]
    public async Task GuestServicesDashboard_Honors_FeatureFlags_WithoutCrashing()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            // Seed settings with ancillary modules disabled
            var settings = new PropertyFeatureSettings
            {
                PropertyId = 1,
                EnableBellDesk = false,
                EnableWakeUpCalls = false,
                EnableConcierge = false,
                EnableLostAndFound = false,
                EnableSpecialOccasions = false,
                EnableComplaintsAndRecovery = false
            };
            db.PropertyFeatureSettings.Add(settings);
            await db.SaveChangesAsync();

            var controller = CreateGuestServicesController(db, role: "Concierge", userName: "ConciergeStaff");

            var result = await controller.Index(tab: "requests") as ViewResult;
            Assert.NotNull(result);

            var vm = result.Model as GuestServicesDashboardViewModel;
            Assert.NotNull(vm);
            Assert.False(vm.Settings.EnableBellDesk);
            Assert.False(vm.Settings.EnableWakeUpCalls);
            Assert.False(vm.Settings.EnableConcierge);
            Assert.False(vm.Settings.EnableSpecialOccasions);
        }
    }

    [Fact]
    public async Task GuestServicesActions_WhenFeaturesDisabled_RejectOperationsWithErrorMessage()
    {
        var (db, conn) = await CreateTestDbAsync();
        using (conn)
        {
            var settings = new PropertyFeatureSettings
            {
                PropertyId = 1,
                EnableBellDesk = false,
                EnableWakeUpCalls = false,
                EnableConcierge = false,
                EnableLostAndFound = false,
                EnableSpecialOccasions = false,
                EnableComplaintsAndRecovery = false,
                EnableGuestRequests = false
            };
            db.PropertyFeatureSettings.Add(settings);
            await db.SaveChangesAsync();

            var controller = CreateGuestServicesController(db, role: "Concierge", userName: "ConciergeStaff");

            // 1. CheckInLuggage should be rejected
            var luggageResult = await controller.CheckInLuggage(new LuggageIntakeInput { GuestName = "Guest", BagCount = 1 }) as RedirectToActionResult;
            Assert.NotNull(luggageResult);
            Assert.Contains("disabled", controller.TempData["ErrorMessage"]?.ToString());

            // 2. ScheduleWakeUp should be rejected
            var wakeResult = await controller.ScheduleWakeUp(new ScheduleWakeUpInput { RoomName = "101", GuestName = "Guest", ScheduledTime = DateTime.UtcNow.AddHours(2) }) as RedirectToActionResult;
            Assert.NotNull(wakeResult);
            Assert.Contains("disabled", controller.TempData["ErrorMessage"]?.ToString());

            // 3. CreateConciergeRequest should be rejected
            var conciergeResult = await controller.CreateConciergeRequest(new ConciergeRequestInput { GuestName = "Guest", Category = "Transport", Description = "Sedan" }) as RedirectToActionResult;
            Assert.NotNull(conciergeResult);
            Assert.Contains("disabled", controller.TempData["ErrorMessage"]?.ToString());

            // 4. CreateRequest should be rejected
            var reqResult = await controller.CreateRequest(new CreateGuestRequestInput { GuestName = "Guest", Category = "ExtraTowels", Description = "Need 2 towels" }) as RedirectToActionResult;
            Assert.NotNull(reqResult);
            Assert.Contains("disabled", controller.TempData["ErrorMessage"]?.ToString());
        }
    }
}
