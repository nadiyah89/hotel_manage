using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dotnetdashboard.Application.Availability;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Events
{
    public interface IBanquetService
    {
        Task<BanquetEventOrder> CreateOrUpdateBeoAsync(
            int propertyId,
            string eventName,
            string clientName,
            string clientContact,
            int venueSpaceId,
            DateTime eventDate,
            string startTime,
            string endTime,
            int expectedGuests,
            int guaranteedGuests,
            string menuDetails,
            string barServiceDetails,
            string setupInstructions,
            string avInstructions,
            string decorNotes,
            string specialRequests,
            string actor,
            string changeSummary = "Initial draft",
            int? existingBeoId = null);

        Task<BanquetEventOrder> ApproveBeoAsync(int propertyId, int beoId, string actor);
        Task<List<BanquetEventOrder>> GetBeoVersionsAsync(int propertyId, int venueSpaceId, DateTime eventDate);
        Task<BanquetEventOrder?> GetCurrentApprovedBeoAsync(int propertyId, int venueSpaceId, DateTime eventDate);

        Task<WeddingPlan> CreateWeddingPlanAsync(
            int propertyId,
            string coupleNames,
            string contactName,
            string contactPhone,
            DateTime startDate,
            DateTime endDate,
            decimal estimatedBudget,
            string notes);

        Task<WeddingEventSegment> AddWeddingSegmentAsync(
            int propertyId,
            int weddingPlanId,
            string segmentName,
            string venueName,
            DateTime startTime,
            DateTime endTime,
            int guestCount,
            string specialRequirements);

        Task<EventRoomBlock> CreateEventRoomBlockAsync(
            int propertyId,
            int roomCategoryId,
            string groupName,
            int blockedRoomsCount,
            DateTime startDate,
            DateTime endDate,
            DateTime cutoffDate,
            decimal agreedNightlyRate,
            int? eventMasterAccountId = null,
            int? weddingPlanId = null,
            string notes = "");

        Task<bool> ReleaseUnsoldRoomsInBlockAsync(int propertyId, int roomBlockId, string actor);
    }

    public class BanquetService : IBanquetService
    {
        private readonly ApplicationDbContext _db;
        private readonly PropertyConfigurationService _configService;
        private readonly RoomAvailabilityService _availabilityService;
        private readonly ILogger<BanquetService> _logger;

        public BanquetService(
            ApplicationDbContext db,
            PropertyConfigurationService configService,
            RoomAvailabilityService availabilityService,
            ILogger<BanquetService> logger)
        {
            _db = db;
            _configService = configService;
            _availabilityService = availabilityService;
            _logger = logger;
        }

        public async Task<BanquetEventOrder> CreateOrUpdateBeoAsync(
            int propertyId,
            string eventName,
            string clientName,
            string clientContact,
            int venueSpaceId,
            DateTime eventDate,
            string startTime,
            string endTime,
            int expectedGuests,
            int guaranteedGuests,
            string menuDetails,
            string barServiceDetails,
            string setupInstructions,
            string avInstructions,
            string decorNotes,
            string specialRequests,
            string actor,
            string changeSummary = "Initial draft",
            int? existingBeoId = null)
        {
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId))
                throw new InvalidOperationException("Banquets module is currently disabled by property configuration.");

            var venue = await _db.EventSpaces.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == venueSpaceId && s.PropertyId == propertyId && s.Status == "Active")
                ?? throw new KeyNotFoundException("Event venue not found for this property.");

            // Guardrail 14: BEO Versioning - Do NOT overwrite historical copy.
            var existingVersions = await _db.BanquetEventOrders
                .Where(b => b.PropertyId == propertyId && b.VenueSpaceId == venueSpaceId && b.EventDate.Date == eventDate.Date)
                .OrderByDescending(b => b.VersionNumber)
                .ToListAsync();

            int nextVersion = existingVersions.Count > 0 ? existingVersions[0].VersionNumber + 1 : 1;
            string beoNumber = $"BEO-{eventDate:yyMMdd}-{venueSpaceId}-V{nextVersion}";

            var newBeo = new BanquetEventOrder
            {
                PropertyId = propertyId,
                BeoNumber = beoNumber,
                EventName = eventName,
                ClientName = clientName,
                ClientContact = clientContact,
                VenueSpaceId = venueSpaceId,
                VenueSpaceName = venue.Name,
                EventDate = eventDate.Date,
                StartTime = startTime,
                EndTime = endTime,
                ExpectedGuests = expectedGuests,
                GuaranteedGuests = guaranteedGuests,
                VersionNumber = nextVersion,
                IsCurrentApproved = false,
                ChangeSummary = changeSummary,
                MenuDetails = menuDetails,
                BarServiceDetails = barServiceDetails,
                SetupInstructions = setupInstructions,
                AvInstructions = avInstructions,
                DecorNotes = decorNotes,
                SpecialRequests = specialRequests,
                CreatedBy = actor,
                CreatedAt = DateTime.UtcNow
            };

            _db.BanquetEventOrders.Add(newBeo);
            await _db.SaveChangesAsync();

            // Create departmental execution tasks
            var depts = new[] { "Kitchen", "FoodAndBeverage", "BanquetOperations", "Engineering", "Housekeeping", "AudioVisual" };
            foreach (var dept in depts)
            {
                _db.BanquetDepartmentTasks.Add(new BanquetDepartmentTask
                {
                    BeoId = newBeo.Id,
                    BeoNumber = beoNumber,
                    Department = dept,
                    Title = $"Prepare {dept} for {eventName}",
                    Instructions = $"Execute BEO {beoNumber} specifications for {eventName} in {venue.Name}.",
                    TargetCompletionTime = eventDate.Date.AddHours(16),
                    Status = "Pending"
                });
            }
            await _db.SaveChangesAsync();

            _logger.LogInformation("Created BEO {BeoNumber} version {Version} for venue {VenueSpaceId} by {Actor}",
                beoNumber, nextVersion, venueSpaceId, actor);

            return newBeo;
        }

        public async Task<BanquetEventOrder> ApproveBeoAsync(int propertyId, int beoId, string actor)
        {
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId))
                throw new InvalidOperationException("Banquets module is currently disabled by property configuration.");

            var beo = await _db.BanquetEventOrders.FirstOrDefaultAsync(b => b.Id == beoId && b.PropertyId == propertyId);
            if (beo == null)
                throw new KeyNotFoundException($"BEO {beoId} not found.");

            // Demote any previously approved BEOs for this space and date
            var priorApproved = await _db.BanquetEventOrders
                .Where(b => b.PropertyId == propertyId && b.VenueSpaceId == beo.VenueSpaceId && b.EventDate.Date == beo.EventDate.Date && b.Id != beoId && b.IsCurrentApproved)
                .ToListAsync();

            foreach (var prior in priorApproved)
            {
                prior.IsCurrentApproved = false;
            }

            beo.IsCurrentApproved = true;
            beo.ApprovedBy = actor;
            beo.ApprovedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            _logger.LogInformation("BEO {BeoNumber} marked as Current Approved by {Actor}", beo.BeoNumber, actor);
            return beo;
        }

        public async Task<List<BanquetEventOrder>> GetBeoVersionsAsync(int propertyId, int venueSpaceId, DateTime eventDate)
        {
            return await _db.BanquetEventOrders
                .Where(b => b.PropertyId == propertyId && b.VenueSpaceId == venueSpaceId && b.EventDate.Date == eventDate.Date)
                .OrderByDescending(b => b.VersionNumber)
                .ToListAsync();
        }

        public async Task<BanquetEventOrder?> GetCurrentApprovedBeoAsync(int propertyId, int venueSpaceId, DateTime eventDate)
        {
            return await _db.BanquetEventOrders
                .Where(b => b.PropertyId == propertyId && b.VenueSpaceId == venueSpaceId && b.EventDate.Date == eventDate.Date && b.IsCurrentApproved)
                .FirstOrDefaultAsync();
        }

        public async Task<WeddingPlan> CreateWeddingPlanAsync(
            int propertyId,
            string coupleNames,
            string contactName,
            string contactPhone,
            DateTime startDate,
            DateTime endDate,
            decimal estimatedBudget,
            string notes)
        {
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId))
                throw new InvalidOperationException("Weddings/Banquets module is currently disabled by property configuration.");

            var plan = new WeddingPlan
            {
                PropertyId = propertyId,
                CoupleNames = coupleNames,
                PrimaryContactName = contactName,
                PrimaryContactPhone = contactPhone,
                StartDate = startDate,
                EndDate = endDate,
                EstimatedBudget = estimatedBudget,
                TotalDepositsReceived = 0m,
                Status = "Planning",
                Notes = notes,
                CreatedAt = DateTime.UtcNow
            };

            _db.WeddingPlans.Add(plan);
            await _db.SaveChangesAsync();

            return plan;
        }

        public async Task<WeddingEventSegment> AddWeddingSegmentAsync(
            int propertyId,
            int weddingPlanId,
            string segmentName,
            string venueName,
            DateTime startTime,
            DateTime endTime,
            int guestCount,
            string specialRequirements)
        {
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId))
                throw new InvalidOperationException("Weddings/Banquets module is currently disabled by property configuration.");

            var plan = await _db.WeddingPlans.FirstOrDefaultAsync(p => p.Id == weddingPlanId && p.PropertyId == propertyId);
            if (plan == null)
                throw new KeyNotFoundException($"Wedding plan {weddingPlanId} not found.");

            var segment = new WeddingEventSegment
            {
                WeddingPlanId = weddingPlanId,
                SegmentName = segmentName,
                VenueName = venueName,
                StartTime = startTime,
                EndTime = endTime,
                GuestCount = guestCount,
                SpecialRequirements = specialRequirements
            };

            _db.WeddingEventSegments.Add(segment);
            await _db.SaveChangesAsync();

            return segment;
        }

        public async Task<EventRoomBlock> CreateEventRoomBlockAsync(
            int propertyId,
            int roomCategoryId,
            string groupName,
            int blockedRoomsCount,
            DateTime startDate,
            DateTime endDate,
            DateTime cutoffDate,
            decimal agreedNightlyRate,
            int? eventMasterAccountId = null,
            int? weddingPlanId = null,
            string notes = "")
        {
            if (!await _configService.IsFeatureEnabledAsync(p => p.EnableBanquets, propertyId))
                throw new InvalidOperationException("Banquets module is currently disabled by property configuration.");

            if (blockedRoomsCount <= 0)
                throw new ArgumentException("Blocked rooms count must be greater than zero.", nameof(blockedRoomsCount));

            if (endDate.Date <= startDate.Date)
                throw new ArgumentException("End date must be after start date.");

            if (cutoffDate.Date > startDate.Date)
                throw new ArgumentException("Release cutoff date cannot be after stay start date.");

            if (cutoffDate.Date < DateTime.UtcNow.Date)
                throw new ArgumentException("Release cutoff date cannot be in the past.", nameof(cutoffDate));

            if (weddingPlanId.HasValue && !await _db.WeddingPlans.AnyAsync(p =>
                    p.Id == weddingPlanId.Value && p.PropertyId == propertyId))
                throw new KeyNotFoundException("Wedding plan not found for this property.");
            if (eventMasterAccountId.HasValue && !await _db.EventMasterAccounts.AnyAsync(a =>
                    a.Id == eventMasterAccountId.Value && a.PropertyId == propertyId))
                throw new KeyNotFoundException("Event master account not found for this property.");

            await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var category = await _db.RoomCategories.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == roomCategoryId && c.PropertyId == propertyId && c.IsActive)
                ?? throw new ArgumentException("Room category is not active for this property.", nameof(roomCategoryId));

            var availability = await _availabilityService.CheckCategoryAvailabilityAsync(
                roomCategoryId, propertyId, startDate, endDate);
            if (!availability.IsAvailable || availability.AvailableRoomsCount < blockedRoomsCount)
            {
                throw new InvalidOperationException(
                    $"Insufficient unallocated room inventory to create room block. Requested: {blockedRoomsCount}, Available: {availability.AvailableRoomsCount}.");
            }

            var roomBlock = new EventRoomBlock
            {
                PropertyId = propertyId,
                RoomCategoryId = roomCategoryId,
                GroupName = groupName,
                RoomType = category.CategoryName,
                BlockedRoomsCount = blockedRoomsCount,
                StartDate = startDate,
                EndDate = endDate,
                CutoffDate = cutoffDate,
                AgreedNightlyRate = agreedNightlyRate,
                EventMasterAccountId = eventMasterAccountId,
                WeddingPlanId = weddingPlanId,
                IsReleased = false,
                Notes = notes
            };

            _db.EventRoomBlocks.Add(roomBlock);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Created EventRoomBlock for {Group} ({Rooms} rooms) from {Start} to {End}",
                groupName, blockedRoomsCount, startDate, endDate);

            return roomBlock;
        }

        public async Task<bool> ReleaseUnsoldRoomsInBlockAsync(int propertyId, int roomBlockId, string actor)
        {
            var block = await _db.EventRoomBlocks.FirstOrDefaultAsync(b => b.Id == roomBlockId && b.PropertyId == propertyId);
            if (block == null)
                throw new KeyNotFoundException($"Room block {roomBlockId} not found.");

            if (block.IsReleased)
                return false;

            block.IsReleased = true;
            block.ReleasedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            _logger.LogInformation("Released room block {Id} ({Group}) by {Actor}", roomBlockId, block.GroupName, actor);
            return true;
        }
    }
}
