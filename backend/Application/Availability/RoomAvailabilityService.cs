using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Availability;

/// <summary>
/// Single authoritative source for determining room availability.
/// All controllers and services MUST use this — no independent availability logic elsewhere.
///
/// Availability rules:
///   1. Room must exist and be Status=1 (active, not soft-deleted).
///   2. Room must not have an active CheckIn that overlaps the requested period
///      (departed stays are excluded — a departed stay does NOT block re-booking).
///   3. Room must not have a non-cancelled GuestBooking that overlaps the period.
///   4. Room housekeeping status must not be "Out of service".
///   5. Dates must be valid: arrival < departure.
///
/// Back-to-back rule:
///   A departure date equal to the next arrival date is ALLOWED.
///   (Guest A departs on Sept 15; Guest B can arrive on Sept 15.)
///   Overlap formula: existingArrival < requestedDeparture AND existingDeparture > requestedArrival
/// </summary>
public class RoomAvailabilityService(ApplicationDbContext db, Microsoft.Extensions.Logging.ILogger<RoomAvailabilityService>? logger = null)
{
    private readonly Microsoft.Extensions.Logging.ILogger<RoomAvailabilityService>? _logger = logger;
    // Statuses that block a room regardless of date overlap
    private const string OutOfService = "Out of service";

    // GuestBooking statuses that constitute an active hold on a room
    private static readonly string[] ActiveBookingStatuses = ["Pending", "Confirmed", "Checked in"];

    /// <summary>
    /// Check whether a specific room is available for the given arrival/departure window.
    /// </summary>
    public async Task<AvailabilityResult> CheckAsync(
        int roomId,
        DateTime arrival,
        DateTime departure,
        int? excludeCheckInId = null,
        int? excludeBookingId = null)
    {
        if (departure <= arrival)
            return AvailabilityResult.Conflict("Departure date must be after arrival date.");

        // 1. Room must be active
        var room = await db.Room.AsNoTracking()
            .FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1);
        if (room == null)
            return AvailabilityResult.Conflict("Room not found or is inactive.");

        // 2. Room must not be out of service or maintenance
        var operation = await db.RoomOperations.AsNoTracking()
            .FirstOrDefaultAsync(o => o.RoomId == roomId);
        if (operation != null && CleaningStatus.OutOfInventory.Contains(operation.CleaningStatus, StringComparer.OrdinalIgnoreCase))
            return AvailabilityResult.Conflict($"This room is currently {operation.CleaningStatus.ToLowerInvariant()}.");

        if (await db.MaintenanceRoomBlocks.AsNoTracking().AnyAsync(b =>
                b.RoomId == roomId && b.PropertyId == room.PropertyId &&
                b.ApprovedAtUtc != null && b.ReleasedAtUtc == null &&
                b.StartDate < departure.Date))
            return AvailabilityResult.Conflict("This room is blocked for scheduled maintenance during these dates.");

        // 3. No active (non-departed) CheckIn overlaps the requested period
        var stayConflict = await db.CheckIns
            .AsNoTracking()
            .Where(s => s.RoomId == roomId
                     && (excludeCheckInId == null || s.Id != excludeCheckInId)
                     && !db.StayDepartures.Any(d => d.CheckInId == s.Id) // exclude departed stays
                     && s.CheckInDate < departure    // existing stay starts before requested departure
                     && s.CheckOutDate > arrival)    // existing stay ends after requested arrival
            .AnyAsync();

        if (stayConflict)
            return AvailabilityResult.Conflict("This room already has an active stay during the requested period.");

        // 4. No active GuestBooking overlaps the requested period
        var bookingConflict = await db.GuestBookings
            .AsNoTracking()
            .Where(b => b.RoomId == roomId
                     && (excludeBookingId == null || b.Id != excludeBookingId)
                     && ActiveBookingStatuses.Contains(b.Status)
                     && b.CheckInDate < departure
                     && b.CheckOutDate > arrival)
            .AnyAsync();

        if (bookingConflict)
            return AvailabilityResult.Conflict("This room already has a reservation during the requested period.");

        if (room.RoomCategoryId.HasValue)
        {
            var categoryAvailability = await CheckCategoryAvailabilityAsync(
                room.RoomCategoryId.Value,
                room.PropertyId,
                arrival,
                departure,
                excludeBookingId,
                excludeCheckInId);
            if (!categoryAvailability.IsAvailable)
                return AvailabilityResult.Conflict(categoryAvailability.Reason ?? "No category inventory available for these dates.");
        }

        return AvailabilityResult.Available();
    }

    /// <summary>
    /// Check advisory category availability for each night in the requested stay.
    /// A durable inventory hold is required before promising a room to a guest.
    /// </summary>
    public Task<CategoryAvailabilityResult> CheckCategoryAvailabilityAsync(
        int categoryId,
        int propertyId,
        DateTime arrival,
        DateTime departure,
        int? excludeBookingId = null,
        int? excludeCheckInId = null,
        string? excludeHoldId = null) =>
        CheckCategoryAvailabilityCoreAsync(categoryId, propertyId, arrival, departure,
            excludeBookingId, excludeCheckInId, excludeHoldId, null);

    private async Task<CategoryAvailabilityResult> CheckCategoryAvailabilityCoreAsync(
        int categoryId,
        int propertyId,
        DateTime arrival,
        DateTime departure,
        int? excludeBookingId,
        int? excludeCheckInId,
        string? excludeHoldId,
        ICollection<CategoryInventoryDay>? inventoryDays)
    {
        var arrivalDate = arrival.Date;
        var departureDate = departure.Date;
        if (departureDate <= arrivalDate)
            return CategoryAvailabilityResult.Conflict(categoryId, string.Empty, "Departure date must be after arrival date.");

        var category = await db.RoomCategories.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.PropertyId == propertyId && c.IsActive);

        if (category == null)
            return CategoryAvailabilityResult.Conflict(categoryId, string.Empty, "Room category not found or inactive for this property.");

        // 1. Fetch physical rooms in this category for this property
        var rooms = await db.Room.AsNoTracking()
            .Where(r => r.PropertyId == propertyId && r.RoomCategoryId == categoryId && r.Status == 1)
            .ToListAsync();

        if (rooms.Count == 0 && inventoryDays == null)
            return CategoryAvailabilityResult.Conflict(categoryId, category.CategoryName, "No operational rooms configured in this category.");

        var roomIds = rooms.Select(r => r.ID).ToList();

        // 2. Exclude rooms that are Out of Inventory / Maintenance
        var oosRoomIds = await db.RoomOperations.AsNoTracking()
            .Where(o => roomIds.Contains(o.RoomId))
            .ToListAsync();

        var outOfServiceIds = oosRoomIds
            .Where(o => CleaningStatus.OutOfInventory.Contains(o.CleaningStatus, StringComparer.OrdinalIgnoreCase))
            .Select(o => o.RoomId)
            .ToHashSet();

        var operationalRooms = rooms.Where(r => !outOfServiceIds.Contains(r.ID)).ToList();
        if (operationalRooms.Count == 0 && inventoryDays == null)
            return CategoryAvailabilityResult.Conflict(categoryId, category.CategoryName, "All rooms in this category are currently out of service.");

        var operationalRoomIds = operationalRooms.Select(r => r.ID).ToList();

        // 3. Load overlapping stays and reservations. Count each stay night separately:
        // reservations on different nights must not be added together as if concurrent.
        var activeStays = await db.CheckIns.AsNoTracking()
            .Where(s => s.PropertyId == propertyId
                     && operationalRoomIds.Contains(s.RoomId)
                     && (excludeCheckInId == null || s.Id != excludeCheckInId)
                     && !db.StayDepartures.Any(d => d.CheckInId == s.Id)
                     && s.CheckInDate < departureDate
                     && s.CheckOutDate > arrivalDate)
            .Select(s => new { s.CheckInDate, s.CheckOutDate })
            .ToListAsync();

        // 4. Exclude checked-in bookings to avoid counting their active stay twice.
        var activeBookings = await db.GuestBookings.AsNoTracking()
            .Where(b => b.PropertyId == propertyId
                     && (excludeBookingId == null || b.Id != excludeBookingId)
                     && (b.Status == "Pending" || b.Status == "Confirmed")
                     && b.CheckInDate < departureDate
                     && b.CheckOutDate > arrivalDate
                     && (b.RoomCategoryId == categoryId ||
                         (b.AssignedRoomId.HasValue && operationalRoomIds.Contains(b.AssignedRoomId.Value)) ||
                         (b.RoomId.HasValue && operationalRoomIds.Contains(b.RoomId.Value))))
            .Select(b => new { b.CheckInDate, b.CheckOutDate })
            .ToListAsync();

        var now = DateTime.UtcNow;
        var activeHolds = await db.InventoryHolds.AsNoTracking()
            .Where(h => h.PropertyId == propertyId
                     && h.RoomCategoryId == categoryId
                     && h.Status == Dotnetdashboard.Domain.Reservations.InventoryHold.Active
                     && h.ExpiresAtUtc > now
                     && h.Id != excludeHoldId
                     && h.CheckInDate < departureDate
                     && h.CheckOutDate > arrivalDate)
            .Select(h => new { h.CheckInDate, h.CheckOutDate })
            .ToListAsync();

        var today = DateTime.UtcNow.Date;
        var activeBlocks = await db.EventRoomBlocks.AsNoTracking()
            .Where(b => !b.IsReleased
                     && b.CutoffDate >= today
                     && b.StartDate < departureDate
                     && b.EndDate > arrivalDate
                     && ((b.PropertyId == propertyId && b.RoomCategoryId == categoryId) ||
                         (b.PropertyId == null && b.RoomCategoryId == null && b.RoomType == category.CategoryName)))
            .Select(b => new { b.StartDate, b.EndDate, b.BlockedRoomsCount })
            .ToListAsync();

        var maintenanceBlocks = await db.MaintenanceRoomBlocks.AsNoTracking()
            .Where(b => b.PropertyId == propertyId && roomIds.Contains(b.RoomId) &&
                b.ApprovedAtUtc != null && b.ReleasedAtUtc == null &&
                b.StartDate < departureDate)
            .Select(b => new { b.RoomId, b.StartDate, b.EndDate })
            .ToListAsync();

        var changes = new SortedDictionary<DateTime, int>();
        void AddInterval(DateTime start, DateTime end, int units = 1)
        {
            var firstNight = start.Date < arrivalDate ? arrivalDate : start.Date;
            var afterLastNight = end.Date > departureDate ? departureDate : end.Date;
            if (afterLastNight <= firstNight) return;
            changes[firstNight] = changes.GetValueOrDefault(firstNight) + units;
            changes[afterLastNight] = changes.GetValueOrDefault(afterLastNight) - units;
        }

        foreach (var stay in activeStays) AddInterval(stay.CheckInDate, stay.CheckOutDate);
        foreach (var booking in activeBookings) AddInterval(booking.CheckInDate, booking.CheckOutDate);
        foreach (var hold in activeHolds) AddInterval(hold.CheckInDate, hold.CheckOutDate);
        foreach (var block in activeBlocks) AddInterval(block.StartDate, block.EndDate, block.BlockedRoomsCount);
        foreach (var block in maintenanceBlocks.Where(b => !outOfServiceIds.Contains(b.RoomId)))
            AddInterval(block.StartDate, departureDate);

        if (inventoryDays != null)
        {
            for (var night = arrivalDate; night < departureDate; night = night.AddDays(1))
            {
                var stays = activeStays.Count(s => s.CheckInDate.Date <= night && s.CheckOutDate.Date > night);
                var bookings = activeBookings.Count(b => b.CheckInDate.Date <= night && b.CheckOutDate.Date > night);
                var holds = activeHolds.Count(h => h.CheckInDate.Date <= night && h.CheckOutDate.Date > night);
                var events = activeBlocks.Where(b => b.StartDate.Date <= night && b.EndDate.Date > night)
                    .Sum(b => b.BlockedRoomsCount);
                var maintenance = maintenanceBlocks.Count(b => !outOfServiceIds.Contains(b.RoomId) &&
                    b.StartDate.Date <= night);
                inventoryDays.Add(new CategoryInventoryDay(night, rooms.Count, outOfServiceIds.Count,
                    stays, bookings, holds, events, maintenance));
            }
        }

        var occupiedOnNight = 0;
        var peakOccupied = 0;
        foreach (var change in changes)
        {
            occupiedOnNight += change.Value;
            if (change.Key < departureDate)
                peakOccupied = Math.Max(peakOccupied, occupiedOnNight);
        }

        var availableCount = operationalRooms.Count - peakOccupied;

        if (rooms.Count == 0)
            return CategoryAvailabilityResult.Conflict(categoryId, category.CategoryName,
                "No operational rooms configured in this category.", 0, peakOccupied);

        if (operationalRooms.Count == 0)
            return CategoryAvailabilityResult.Conflict(categoryId, category.CategoryName,
                "All rooms in this category are currently out of service.", 0, peakOccupied);

        if (availableCount <= 0)
        {
            return CategoryAvailabilityResult.Conflict(
                categoryId,
                category.CategoryName,
                "No rooms available in this category for the selected dates.",
                operationalRooms.Count,
                peakOccupied);
        }

        return CategoryAvailabilityResult.Available(
            categoryId,
            category.CategoryName,
            operationalRooms.Count,
            peakOccupied,
            availableCount);
    }

    public async Task<IReadOnlyList<CategoryInventoryDay>> GetCategoryInventoryDaysAsync(
        int categoryId, int propertyId, DateTime startDate, int nights = 14)
    {
        if (nights is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(nights), "Choose between 1 and 31 nights.");

        var days = new List<CategoryInventoryDay>(nights);
        await CheckCategoryAvailabilityCoreAsync(categoryId, propertyId, startDate.Date,
            startDate.Date.AddDays(nights), null, null, null, days);
        return days;
    }

    /// <summary>
    /// Returns all room categories with available inventory for the property and stay window.
    /// </summary>
    public async Task<List<AvailableCategoryViewModel>> GetAvailableCategoriesAsync(
        int propertyId,
        DateTime arrival,
        DateTime departure,
        int adults = 1,
        int children = 0)
    {
        if (departure <= arrival) return [];

        var rawCategories = await db.RoomCategories.AsNoTracking()
            .Where(c => c.PropertyId == propertyId
                     && c.IsActive
                     && c.MaxAdults >= adults
                     && (c.MaxAdults + c.MaxChildren) >= (adults + children))
            .OrderBy(c => c.SortOrder)
            .ToListAsync();

        var categories = rawCategories
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.BasePrice)
            .ToList();

        var results = new List<AvailableCategoryViewModel>();
        foreach (var cat in categories)
        {
            var avail = await CheckCategoryAvailabilityAsync(cat.Id, propertyId, arrival, departure);
            if (avail.IsAvailable)
            {
                results.Add(new AvailableCategoryViewModel
                {
                    Category = cat,
                    AvailableInventory = avail.AvailableRoomsCount,
                    TotalInventory = avail.TotalRoomsCount
                });
            }
        }

        return results;
    }

    /// <summary>
    /// Returns all rooms that are available for the given arrival/departure window.
    /// Used to populate room selection dropdowns.
    /// </summary>
    public async Task<List<Dotnetdashboard.Models.Room.Room>> GetAvailableRoomsAsync(DateTime arrival, DateTime departure)
    {
        var allActiveRooms = await db.Room.AsNoTracking()
            .Where(r => r.Status == 1)
            .OrderBy(r => r.Floor).ThenBy(r => r.Name)
            .ToListAsync();

        // Filter in parallel — check each room individually to reuse the full rule set
        var available = new List<Dotnetdashboard.Models.Room.Room>();
        foreach (var room in allActiveRooms)
        {
            var result = await CheckAsync(room.ID, arrival, departure);
            if (result.IsAvailable) available.Add(room);
        }
        return available;
    }

    /// <summary>
    /// Returns rooms available for a specific property and optional category.
    /// </summary>
    public async Task<List<Dotnetdashboard.Models.Room.Room>> GetAvailableRoomsForPropertyAsync(
        int propertyId,
        DateTime arrival,
        DateTime departure,
        int? categoryId = null)
    {
        var query = db.Room.AsNoTracking()
            .Where(r => r.PropertyId == propertyId && r.Status == 1);

        if (categoryId.HasValue && categoryId.Value > 0)
        {
            query = query.Where(r => r.RoomCategoryId == categoryId.Value);
        }

        var candidateRooms = await query
            .OrderBy(r => r.Floor).ThenBy(r => r.Name)
            .ToListAsync();

        var available = new List<Dotnetdashboard.Models.Room.Room>();
        foreach (var room in candidateRooms)
        {
            var result = await CheckAsync(room.ID, arrival, departure);
            if (result.IsAvailable) available.Add(room);
        }

        return available;
    }
}

public class AvailableCategoryViewModel
{
    public Dotnetdashboard.Models.Room.RoomCategory Category { get; set; } = null!;
    public int AvailableInventory { get; set; }
    public int TotalInventory { get; set; }
}

