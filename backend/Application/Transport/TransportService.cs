using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Transport;

public class TransportService
{
    private readonly ApplicationDbContext _db;
    private readonly PropertyConfigurationService? _propertyConfig;
    private readonly HotelAuditService? _auditService;
    private readonly FolioLedgerService? _folioLedger;
    private readonly IAutomationEngine? _automationEngine;
    private readonly ILogger<TransportService>? _logger;

    public TransportService(
        ApplicationDbContext db,
        PropertyConfigurationService? propertyConfig = null,
        HotelAuditService? auditService = null,
        FolioLedgerService? folioLedger = null,
        IAutomationEngine? automationEngine = null,
        ILogger<TransportService>? logger = null)
    {
        _db = db;
        _propertyConfig = propertyConfig;
        _auditService = auditService;
        _folioLedger = folioLedger;
        _automationEngine = automationEngine;
        _logger = logger;
    }

    public TransportService(
        ApplicationDbContext db,
        PropertyConfigurationService? propertyConfig,
        HotelAuditService? auditService,
        FolioLedgerService? folioLedger,
        ILogger<TransportService>? logger)
        : this(db, propertyConfig, auditService, folioLedger, null, logger)
    {
    }

    // Backward-compatible constructor for existing tests
    public TransportService(ApplicationDbContext db, ILogger<TransportService>? logger)
        : this(db, null, null, null, null, logger)
    {
    }

    public async Task<TransportBooking> BookTransportAsync(TransportBooking booking, int? propertyId = null)
    {
        if (!await ScopeMatchesAsync(booking, propertyId))
        {
            throw new UnauthorizedAccessException("Transport booking does not belong to the selected property.");
        }

        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            throw new InvalidOperationException("Transport Service module is disabled for this property.");
        }

        if (string.IsNullOrWhiteSpace(booking.GuestName))
        {
            throw new ArgumentException("Guest name is required for transport booking.", nameof(booking));
        }

        booking.CreatedAt = DateTime.UtcNow;
        booking.Status = "Scheduled";
        booking.PropertyId ??= propertyId;

        _db.TransportBookings.Add(booking);
        await _db.SaveChangesAsync();

        _logger?.LogInformation("[SharannOS Transport] Booking {BookingId} ({Type}) created for {GuestName} at {Time:yyyy-MM-dd HH:mm}.",
            booking.Id, booking.BookingType, booking.GuestName, booking.ScheduledDateTime);

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(TransportBooking),
                booking.Id.ToString(),
                "TransportBooked",
                booking.CreatedBy,
                new
                {
                    booking.BookingType,
                    booking.GuestName,
                    booking.PickupLocation,
                    booking.DropLocation,
                    booking.ScheduledDateTime,
                    booking.VehicleType,
                    booking.PassengerCount
                });
        }

        await LinkParentAsync(booking, "TransportLinked", booking.CreatedBy);
        await PublishAsync(AutomationEventTypes.TransportScheduled, booking, booking.CreatedBy);

        return booking;
    }

    public async Task<string?> AssignDriverAsync(
        int bookingId,
        string driverName,
        string driverContact,
        string vehicleNumber,
        string actor = "Staff",
        int? propertyId = null)
    {
        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            return "Transport Service module is disabled for this property.";
        }

        var booking = await LoadScopedAsync(bookingId, propertyId);
        if (booking == null) return "Transport booking not found.";

        if (booking.Status is "Completed" or "Cancelled")
        {
            return $"Cannot assign driver to a transport that is {booking.Status}.";
        }

        booking.DriverName = driverName.Trim();
        booking.DriverContact = driverContact.Trim();
        booking.VehicleNumber = vehicleNumber.Trim();
        booking.Status = "Dispatched";

        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Transport] Booking {BookingId} assigned to driver {Driver} ({Vehicle}) by {Actor}.",
            bookingId, driverName, vehicleNumber, actor);

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(TransportBooking),
                bookingId.ToString(),
                "TransportDispatched",
                actor,
                new
                {
                    DriverName = driverName,
                    DriverContact = driverContact,
                    VehicleNumber = vehicleNumber
                });
        }

        await LinkParentAsync(booking, "TransportDriverAssigned", actor);
        await PublishAsync(AutomationEventTypes.DriverAssigned, booking, actor);
        await PublishAsync(AutomationEventTypes.VehicleDispatched, booking, actor);

        return null;
    }

    public async Task<string?> StartTransportAsync(int bookingId, string actor = "Staff", int? propertyId = null)
    {
        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            return "Transport Service module is disabled for this property.";
        }

        var booking = await LoadScopedAsync(bookingId, propertyId);
        if (booking == null) return "Transport booking not found.";

        if (booking.Status == "Scheduled")
        {
            return "Cannot start transport before a driver and vehicle are dispatched.";
        }
        if (booking.Status == "InProgress")
        {
            return "Transport is already in progress.";
        }
        if (booking.Status == "Completed")
        {
            return "Cannot start a completed transport.";
        }
        if (booking.Status == "Cancelled")
        {
            return "Cannot start a cancelled transport.";
        }

        booking.Status = "InProgress";
        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Transport] Booking {BookingId} marked InProgress by {Actor}.", bookingId, actor);

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(TransportBooking),
                bookingId.ToString(),
                "TransportStarted",
                actor,
                new { booking.DriverName, booking.VehicleNumber });
        }

        await LinkParentAsync(booking, "TransportStarted", actor);

        return null;
    }

    public async Task<string?> CompleteTransportAsync(int bookingId, string actor = "Staff", int? propertyId = null)
    {
        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            return "Transport Service module is disabled for this property.";
        }

        var booking = await LoadScopedAsync(bookingId, propertyId);
        if (booking == null) return "Transport booking not found.";

        if (booking.Status == "Scheduled")
        {
            return "Cannot complete transport before it is dispatched.";
        }
        if (booking.Status == "Completed")
        {
            return "Transport is already completed.";
        }
        if (booking.Status == "Cancelled")
        {
            return "Cannot complete a cancelled transport.";
        }

        booking.Status = "Completed";
        booking.CompletedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Transport] Booking {BookingId} completed by {Actor}.", bookingId, actor);

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(TransportBooking),
                bookingId.ToString(),
                "TransportCompleted",
                actor,
                new { CompletedAt = booking.CompletedAt });
        }

        await CompleteParentAsync(booking, actor);

        return null;
    }

    public async Task<string?> CancelTransportAsync(int bookingId, string reason, string actor = "Staff", int? propertyId = null)
    {
        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            return "Transport Service module is disabled for this property.";
        }

        var booking = await LoadScopedAsync(bookingId, propertyId);
        if (booking == null) return "Transport booking not found.";

        if (booking.Status == "Completed")
        {
            return "Cannot cancel a completed transport.";
        }
        if (booking.Status == "Cancelled")
        {
            return "Transport is already cancelled.";
        }

        booking.Status = "Cancelled";
        booking.CancelledAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            booking.Notes = string.IsNullOrWhiteSpace(booking.Notes)
                ? $"Cancelled: {reason.Trim()}"
                : $"{booking.Notes} | Cancelled: {reason.Trim()}";
        }

        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Transport] Booking {BookingId} cancelled by {Actor}. Reason: {Reason}.",
            bookingId, actor, reason);

        if (_auditService != null)
        {
            await _auditService.LogAsync(
                nameof(TransportBooking),
                bookingId.ToString(),
                "TransportCancelled",
                actor,
                new { Reason = reason });
        }

        await CancelParentAsync(booking, reason, actor);

        return null;
    }

    public async Task<(bool Success, string? Error, int? FolioItemId, decimal NetAmount)> BillFeeToRoomFolioAsync(
        int bookingId,
        string actor = "Staff",
        int? propertyId = null)
    {
        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableTransportService, propertyId ?? 1))
        {
            return (false, "Transport Service module is disabled for this property.", null, 0m);
        }

        if (_propertyConfig != null && !await _propertyConfig.IsFeatureEnabledAsync(p => p.EnableFolioLedger, propertyId ?? 1))
        {
            return (false, "Folio Ledger module is disabled for this property.", null, 0m);
        }

        var booking = await LoadScopedAsync(bookingId, propertyId);
        if (booking == null) return (false, "Transport booking not found.", null, 0m);

        if (!booking.CheckInId.HasValue || booking.CheckInId.Value <= 0)
        {
            return (false, "Transport booking has no associated guest stay to bill.", null, 0m);
        }

        if (booking.EstimatedAmount <= 0)
        {
            return (true, "Complimentary transport. No charge applied.", null, 0m);
        }

        if (booking.Status == "Cancelled")
        {
            return (false, "Cannot bill a cancelled transport.", null, 0m);
        }

        var idempotencyKey = $"transport-{bookingId}";
        var existingPosting = await _db.FolioItems.FirstOrDefaultAsync(i =>
            !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
            (i.SourceType == "Transport" && i.SourceId == bookingId.ToString())));

        if (existingPosting != null)
        {
            return (true, null, existingPosting.Id, existingPosting.NetAmount);
        }

        if (_folioLedger == null)
        {
            return (false, "Folio ledger service unavailable.", null, 0m);
        }

        var folio = await _folioLedger.GetOrCreateFolioForStayAsync(booking.CheckInId.Value, actor);
        if (folio.Status != FolioStatus.Open)
        {
            return (false, $"Guest folio is {folio.Status} and cannot accept new charges.", null, 0m);
        }

        try
        {
            var folioItem = await _folioLedger.PostChargeAsync(
                folioId: folio.Id,
                type: FolioItemType.Service,
                description: $"Transport ({booking.BookingType}): {booking.PickupLocation} -> {booking.DropLocation} [{booking.VehicleNumber}]".Trim(),
                quantity: 1,
                unitPrice: booking.EstimatedAmount,
                taxAmount: 0m,
                discountAmount: 0m,
                actor: actor,
                sourceType: "Transport",
                sourceId: bookingId.ToString(),
                idempotencyKey: idempotencyKey);

            if (_auditService != null)
            {
                await _auditService.LogAsync(
                    nameof(TransportBooking),
                    bookingId.ToString(),
                    "ChargedToFolio",
                    actor,
                    new { FolioId = folio.Id, FolioItemId = folioItem.Id, Amount = folioItem.NetAmount });
            }

            return (true, null, folioItem.Id, folioItem.NetAmount);
        }
        catch (DbUpdateException ex)
        {
            _logger?.LogWarning(ex, "[SharannOS Idempotency] Duplicate transport charge prevented for Booking #{Id}.", bookingId);
            var existing = await _db.FolioItems.AsNoTracking().FirstOrDefaultAsync(i =>
                !i.IsVoided && (i.IdempotencyKey == idempotencyKey ||
                (i.SourceType == "Transport" && i.SourceId == bookingId.ToString())));

            if (existing != null)
            {
                return (true, null, existing.Id, existing.NetAmount);
            }
            throw;
        }
    }

    public async Task<List<TransportBooking>> GetUpcomingTransportsAsync(int? propertyId = null)
    {
        return await ApplyScope(_db.TransportBookings.AsQueryable(), propertyId)
            .Where(b => b.Status == "Scheduled" || b.Status == "Dispatched" || b.Status == "InProgress")
            .OrderBy(b => b.ScheduledDateTime)
            .ToListAsync();
    }

    public async Task<List<TransportBooking>> GetTodayTransportsAsync(DateTime now, int? propertyId = null)
    {
        var todayStart = now.Date;
        var todayEnd = todayStart.AddDays(1);
        return await ApplyScope(_db.TransportBookings.AsQueryable(), propertyId)
            .Where(b => b.ScheduledDateTime >= todayStart && b.ScheduledDateTime < todayEnd)
            .OrderBy(b => b.ScheduledDateTime)
            .ToListAsync();
    }

    public async Task<List<TransportBooking>> GetHistoricalTransportsAsync(string? search = null, int take = 50, int? propertyId = null)
    {
        var query = ApplyScope(_db.TransportBookings.AsQueryable(), propertyId)
            .Where(b => b.Status == "Completed" || b.Status == "Cancelled");

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(b => b.GuestName.ToLower().Contains(s) ||
                                     b.VehicleNumber.ToLower().Contains(s) ||
                                     b.DriverName.ToLower().Contains(s) ||
                                     b.FlightOrTrainNumber.ToLower().Contains(s));
        }

        return await query.OrderByDescending(b => b.CompletedAt ?? b.CreatedAt)
            .Take(take)
            .ToListAsync();
    }

    private async Task<TransportBooking?> LoadScopedAsync(int id, int? propertyId)
    {
        var booking = await _db.TransportBookings.FirstOrDefaultAsync(b => b.Id == id);
        return booking != null && await ScopeMatchesAsync(booking, propertyId) ? booking : null;
    }

    private IQueryable<TransportBooking> ApplyScope(IQueryable<TransportBooking> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(b =>
            b.PropertyId == propertyId.Value || (!b.PropertyId.HasValue && (
            (b.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == b.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (b.RoomId.HasValue && _db.Room.Any(room => room.ID == b.RoomId.Value && room.PropertyId == propertyId.Value)) ||
            (b.GuestServiceRequestId.HasValue && _db.GuestServiceRequests.Any(g => g.Id == b.GuestServiceRequestId.Value &&
                ((g.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                 (g.RoomId.HasValue && _db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))))))));
    }

    private async Task<bool> ScopeMatchesAsync(TransportBooking booking, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        if (booking.Id > 0) return await ApplyScope(_db.TransportBookings.Where(b => b.Id == booking.Id), propertyId).AnyAsync();
        if (booking.PropertyId.HasValue && booking.PropertyId != propertyId.Value) return false;
        if (booking.CheckInId.HasValue) return await _db.CheckIns.AnyAsync(s => s.Id == booking.CheckInId.Value && s.PropertyId == propertyId.Value);
        if (booking.RoomId.HasValue) return await _db.Room.AnyAsync(r => r.ID == booking.RoomId.Value && r.PropertyId == propertyId.Value);
        if (booking.GuestServiceRequestId.HasValue) return await _db.GuestServiceRequests.AnyAsync(g => g.Id == booking.GuestServiceRequestId.Value &&
            ((g.CheckInId.HasValue && _db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
             (g.RoomId.HasValue && _db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))));
        return false;
    }

    private async Task LinkParentAsync(TransportBooking booking, string action, string actor)
    {
        if (booking.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(booking);
            if (parent != null)
            {
                parent.LinkedEntityType = nameof(TransportBooking);
                parent.LinkedEntityId = booking.Id;
                if ((parent.Status == GuestRequestStatus.New || parent.Status == GuestRequestStatus.Acknowledged) && booking.Status != "Scheduled")
                {
                    parent.Status = GuestRequestStatus.InProgress;
                    parent.StartedAt ??= DateTime.UtcNow;
                }
                await _db.SaveChangesAsync();
            }
        }

        if (_auditService != null)
        {
            await _auditService.LogAsync(nameof(TransportBooking), booking.Id.ToString(), action, actor, new { booking.Status, booking.GuestServiceRequestId });
        }
    }

    private async Task CompleteParentAsync(TransportBooking booking, string actor)
    {
        if (booking.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(booking);
            if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
            {
                parent.Status = GuestRequestStatus.Completed;
                parent.CompletedAt = DateTime.UtcNow;
                parent.ResolutionDetails = $"Transport completed: {booking.PickupLocation} to {booking.DropLocation}.";
                parent.LinkedEntityType = nameof(TransportBooking);
                parent.LinkedEntityId = booking.Id;
                await _db.SaveChangesAsync();
            }
        }
    }

    private async Task CancelParentAsync(TransportBooking booking, string reason, string actor)
    {
        if (!booking.GuestServiceRequestId.HasValue)
        {
            return;
        }

        var parent = await LoadParentForChildAsync(booking);
        if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
        {
            parent.Status = GuestRequestStatus.Cancelled;
            parent.CancelledAt = DateTime.UtcNow;
            parent.Notes = string.IsNullOrWhiteSpace(parent.Notes) ? $"Cancelled: {reason}" : $"{parent.Notes} | Cancelled: {reason}";
            await _db.SaveChangesAsync();
        }
    }

    private async Task PublishAsync(string eventType, TransportBooking booking, string actor)
    {
        if (_automationEngine == null)
        {
            return;
        }

        await _automationEngine.PublishAsync(
            eventType,
            nameof(TransportBooking),
            booking.Id.ToString(),
            new
            {
                booking.GuestName,
                booking.RoomName,
                booking.BookingType,
                booking.PickupLocation,
                booking.DropLocation,
                booking.ScheduledDateTime,
                booking.DriverName,
                booking.VehicleNumber
            },
            actor: actor);
    }

    private async Task<GuestServiceRequest?> LoadParentForChildAsync(TransportBooking booking)
    {
        if (!booking.GuestServiceRequestId.HasValue)
        {
            return null;
        }

        return await _db.GuestServiceRequests.FirstOrDefaultAsync(parent =>
            parent.Id == booking.GuestServiceRequestId.Value &&
            ((booking.CheckInId.HasValue && parent.CheckInId == booking.CheckInId) ||
             (booking.RoomId.HasValue && parent.RoomId == booking.RoomId) ||
             (!booking.CheckInId.HasValue &&
              !booking.RoomId.HasValue &&
              parent.GuestName == booking.GuestName &&
              parent.RoomName == booking.RoomName)));
    }
}
