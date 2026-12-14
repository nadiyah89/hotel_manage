using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Valet;

public class ValetParkingService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    PropertyConfigurationService propertyConfig,
    ILogger<ValetParkingService>? logger = null,
    HotelAuditService? auditService = null)
{
    public async Task<(string? Error, ValetParkingRecord? Record)> IntakeVehicleAsync(ValetParkingRecord record, string valetStaff = "ValetStaff", int? propertyId = null)
    {
        if (!await ScopeMatchesAsync(record, propertyId))
            return ("Valet parking record does not belong to the selected property.", null);

        // Guardrail 16: Module Disable Enforcement
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableValetParking, propertyId ?? 1))
            return ("Valet Parking module is disabled for this property.", null);

        if (string.IsNullOrWhiteSpace(record.VehicleNumber))
            return ("Vehicle license number is required.", null);

        record.ReceivedTime = DateTime.UtcNow;
        record.CreatedAt = DateTime.UtcNow;
        record.AssignedValet = valetStaff;
        record.KeyStatus = "AtKiosk";
        record.Status = "Parked";

        if (string.IsNullOrWhiteSpace(record.TicketNumber))
        {
            record.TicketNumber = $"VAL-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        }

        if (string.IsNullOrWhiteSpace(record.IdempotencyKey))
            record.IdempotencyKey = $"valet-{record.TicketNumber}";

        db.ValetParkingRecords.Add(record);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Valet] Vehicle {Veh} intake completed. Ticket {Ticket}, Bay {Bay}.",
            record.VehicleNumber, record.TicketNumber, record.ParkingBay);

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                record.Id.ToString(),
                "ValetVehicleIntake",
                valetStaff,
                new
                {
                    record.TicketNumber,
                    record.VehicleNumber,
                    record.VehicleMakeModel,
                    record.ParkingBay,
                    record.GuestName,
                    record.FeeAmount,
                    record.KeyStatus
                });
        }

        return (null, record);
    }

    public async Task<string?> RequestRetrievalAsync(int recordId, string actor = "Guest", int? propertyId = null)
    {
        var record = await LoadScopedAsync(recordId, propertyId);
        if (record == null) return "Valet parking record not found.";

        if (record.Status is "DeliveredToPorch" or "ReturnedToGuest")
        {
            return "Vehicle has already been delivered.";
        }

        record.RequestedRetrievalTime = DateTime.UtcNow;
        record.Status = "RetrievalRequested";
        record.KeyStatus = "WithDriver";

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Valet] Retrieval requested for Ticket {Ticket} by {Actor}.",
            record.TicketNumber, actor);

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                record.Id.ToString(),
                "ValetRetrievalRequested",
                actor,
                new
                {
                    record.TicketNumber,
                    record.VehicleNumber,
                    record.ParkingBay,
                    RequestedTime = record.RequestedRetrievalTime,
                    record.KeyStatus
                });
        }

        return null;
    }

    public async Task<string?> MarkInTransitAsync(int recordId, string valetStaff = "ValetStaff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(recordId, propertyId);
        if (record == null) return "Valet parking record not found.";

        if (record.Status is "DeliveredToPorch" or "ReturnedToGuest")
        {
            return "Vehicle has already been delivered.";
        }

        record.Status = "InTransit";
        record.KeyStatus = "WithDriver";
        record.AssignedValet = valetStaff;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Valet] Vehicle for Ticket {Ticket} in transit by {Staff}.",
            record.TicketNumber, valetStaff);

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                record.Id.ToString(),
                "ValetVehicleInTransit",
                valetStaff,
                new
                {
                    record.TicketNumber,
                    record.VehicleNumber,
                    record.ParkingBay,
                    record.KeyStatus
                });
        }

        return null;
    }

    public async Task<string?> MarkReturnedToGuestAsync(int recordId, string valetStaff = "ValetStaff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(recordId, propertyId);
        if (record == null) return "Valet parking record not found.";

        if (record.Status == "ReturnedToGuest")
        {
            return null;
        }

        if (record.Status != "DeliveredToPorch")
        {
            return "Vehicle must be delivered to porch before final guest handover.";
        }

        record.ReturnedToGuestAt = DateTime.UtcNow;
        record.Status = "ReturnedToGuest";
        record.KeyStatus = "Delivered";
        record.AssignedValet = valetStaff;

        if (record.GuestServiceRequestId.HasValue)
        {
            var parent = await LoadParentForChildAsync(record);
            if (parent is { Status: not GuestRequestStatus.Completed and not GuestRequestStatus.Cancelled })
            {
                parent.Status = GuestRequestStatus.Completed;
                parent.CompletedAt = DateTime.UtcNow;
                parent.ResolutionDetails = $"Vehicle {record.VehicleNumber} returned to guest.";
                parent.LinkedEntityType = nameof(ValetParkingRecord);
                parent.LinkedEntityId = record.Id;
            }
        }

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Valet] Vehicle for Ticket {Ticket} returned to guest by {Staff}.",
            record.TicketNumber, valetStaff);

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                record.Id.ToString(),
                "ValetVehicleReturnedToGuest",
                valetStaff,
                new
                {
                    record.TicketNumber,
                    record.VehicleNumber,
                    ReturnedToGuestAt = record.ReturnedToGuestAt,
                    record.GuestServiceRequestId
                });
        }

        return null;
    }

    public async Task<string?> MarkDeliveredToPorchAsync(int recordId, string valetStaff = "ValetStaff", int? propertyId = null)
    {
        var record = await LoadScopedAsync(recordId, propertyId);
        if (record == null) return "Valet parking record not found.";

        record.DeliveredTime = DateTime.UtcNow;
        record.Status = "DeliveredToPorch";
        record.KeyStatus = "Delivered";
        record.AssignedValet = valetStaff;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Valet] Vehicle for Ticket {Ticket} delivered to hotel entrance by {Staff}.",
            record.TicketNumber, valetStaff);

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(ValetParkingRecord),
                record.Id.ToString(),
                "ValetVehicleDelivered",
                valetStaff,
                new
                {
                    record.TicketNumber,
                    record.VehicleNumber,
                    DeliveredTime = record.DeliveredTime,
                    record.KeyStatus
                });
        }

        return null;
    }

    public async Task<FolioPostingResult> BillFeeToRoomFolioAsync(int recordId, string actor = "Staff", int? propertyId = null)
    {
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableFolioLedger, propertyId ?? 1))
            return new FolioPostingResult(false, "Folio Ledger module is disabled for this property.", null, null, 0);

        if (await LoadScopedAsync(recordId, propertyId) == null)
            return new FolioPostingResult(false, "Valet parking record not found.", null, null, 0m);

        return await folioPostingService.PostValetFeeToFolioAsync(recordId, actor);
    }

    public async Task<List<ValetParkingRecord>> GetActiveValetRecordsAsync(int? propertyId = null)
    {
        return await ApplyScope(db.ValetParkingRecords.AsQueryable(), propertyId)
            .Where(r => r.Status != "ReturnedToGuest")
            .OrderBy(r => r.ReceivedTime)
            .ToListAsync();
    }

    public async Task<List<ValetParkingRecord>> GetHistoricalValetRecordsAsync(string? search = null, int take = 50, int? propertyId = null)
    {
        var query = ApplyScope(db.ValetParkingRecords.AsQueryable(), propertyId)
            .Where(r => r.Status == "DeliveredToPorch" || r.Status == "ReturnedToGuest");

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(r => r.TicketNumber.ToLower().Contains(s) ||
                                     r.VehicleNumber.ToLower().Contains(s) ||
                                     r.GuestName.ToLower().Contains(s) ||
                                     r.VehicleMakeModel.ToLower().Contains(s));
        }

        return await query.OrderByDescending(r => r.DeliveredTime ?? r.CreatedAt)
            .Take(take)
            .ToListAsync();
    }

    private async Task<GuestServiceRequest?> LoadParentForChildAsync(ValetParkingRecord record)
    {
        if (!record.GuestServiceRequestId.HasValue)
        {
            return null;
        }

        return await db.GuestServiceRequests.FirstOrDefaultAsync(parent =>
            parent.Id == record.GuestServiceRequestId.Value &&
            ((record.CheckInId.HasValue && parent.CheckInId == record.CheckInId) ||
             (record.RoomId.HasValue && parent.RoomId == record.RoomId) ||
             (!record.CheckInId.HasValue &&
              !record.RoomId.HasValue &&
              parent.GuestName == record.GuestName &&
              parent.RoomName == record.RoomName)));
    }

    private async Task<ValetParkingRecord?> LoadScopedAsync(int id, int? propertyId)
    {
        var record = await db.ValetParkingRecords.FirstOrDefaultAsync(r => r.Id == id);
        return record != null && await ScopeMatchesAsync(record, propertyId) ? record : null;
    }

    private IQueryable<ValetParkingRecord> ApplyScope(IQueryable<ValetParkingRecord> query, int? propertyId)
    {
        if (!propertyId.HasValue) return query;
        return query.Where(r =>
            (r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId.Value)) ||
            (r.GuestServiceRequestId.HasValue && db.GuestServiceRequests.Any(g => g.Id == r.GuestServiceRequestId.Value &&
                ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
                 (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))))));
    }

    private async Task<bool> ScopeMatchesAsync(ValetParkingRecord record, int? propertyId)
    {
        if (!propertyId.HasValue) return true;
        if (record.Id > 0) return await ApplyScope(db.ValetParkingRecords.Where(r => r.Id == record.Id), propertyId).AnyAsync();
        if (record.CheckInId.HasValue) return await db.CheckIns.AnyAsync(s => s.Id == record.CheckInId.Value && s.PropertyId == propertyId.Value);
        if (record.RoomId.HasValue) return await db.Room.AnyAsync(r => r.ID == record.RoomId.Value && r.PropertyId == propertyId.Value);
        if (record.GuestServiceRequestId.HasValue) return await db.GuestServiceRequests.AnyAsync(g => g.Id == record.GuestServiceRequestId.Value &&
            ((g.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == g.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
             (g.RoomId.HasValue && db.Room.Any(room => room.ID == g.RoomId.Value && room.PropertyId == propertyId.Value))));
        return false;
    }
}
