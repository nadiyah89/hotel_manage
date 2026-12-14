using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Application.GuestRequests;

/// <summary>
/// Authoritative service governing guest service requests, lifecycle transitions,
/// and SLA compliance monitoring.
/// </summary>
public class GuestRequestService(
    ApplicationDbContext db,
    IOptions<GuestRequestSlaOptions>? options = null,
    ILogger<GuestRequestService>? logger = null,
    HotelAuditService? auditService = null,
    IAutomationEngine? automationEngine = null,
    IPropertyServiceCatalogService? catalogService = null)
{
    private readonly GuestRequestSlaOptions _slaOptions = options?.Value ?? new GuestRequestSlaOptions();

    public static readonly HashSet<string> ValidDepartments = new(StringComparer.OrdinalIgnoreCase)
    {
        "Housekeeping",
        "Laundry",
        "BellDesk",
        "Concierge",
        "Engineering",
        "InRoomDining",
        "FrontDesk",
        "Transport",
        "Valet"
    };

    /// <summary>
    /// Creates a new guest service request and sets SLA target deadlines based on configurable options.
    /// </summary>
    public async Task<GuestServiceRequest> CreateRequestAsync(GuestServiceRequest request, int? propertyId = null)
    {
        if (!await RequestScopeMatchesAsync(request, propertyId))
        {
            throw new UnauthorizedAccessException("Guest request does not belong to the selected property.");
        }

        int reqPropertyId = propertyId ?? 1;
        if (request.CheckInId.HasValue)
        {
            var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.CheckInId.Value);
            if (stay != null) reqPropertyId = stay.PropertyId;
        }
        else if (request.RoomId.HasValue)
        {
            var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == request.RoomId.Value);
            if (room != null) reqPropertyId = room.PropertyId;
        }

        PropertyServiceCatalogItem? catalogItem = null;
        if (catalogService != null)
        {
            var (isAllowed, reason, item) = await catalogService.CanGuestRequestServiceAsync(reqPropertyId, request.Category);
            if (!isAllowed)
            {
                logger?.LogWarning("[SharannOS Requests] Request for {Category} blocked for Property {PropId}. Reason: {Reason}", request.Category, reqPropertyId, reason);
                throw new InvalidOperationException(reason ?? "This service is currently unavailable.");
            }
            catalogItem = item;
        }

        var targetMinutes = catalogItem != null
            ? catalogItem.SlaMinutes
            : _slaOptions.GetTargetMinutes(request.Category, request.Priority);

        request.TargetResolutionMinutes = targetMinutes;
        request.CreatedAt = DateTime.UtcNow;
        request.DueAt = request.CreatedAt.AddMinutes(targetMinutes);
        request.Status = GuestRequestStatus.New;
        request.EscalationLevel = 0;

        // Auto-assign department based on catalog item or category mapping if default
        if (catalogItem != null && !string.IsNullOrWhiteSpace(catalogItem.ResponsibleCapability))
        {
            request.Department = catalogItem.ResponsibleCapability;
        }
        else if (string.IsNullOrWhiteSpace(request.Department) || request.Department == "Housekeeping")
        {
            request.Department = MapCategoryToDepartment(request.Category);
        }

        var duplicateWindowStart = DateTime.UtcNow.AddSeconds(-20);
        var duplicate = await db.GuestServiceRequests
            .FirstOrDefaultAsync(r =>
                r.CreatedAt >= duplicateWindowStart &&
                r.Status != GuestRequestStatus.Cancelled &&
                r.Status != GuestRequestStatus.Completed &&
                r.CheckInId == request.CheckInId &&
                r.RoomId == request.RoomId &&
                r.GuestName == request.GuestName &&
                r.Category == request.Category &&
                r.Department == request.Department &&
                r.Description == request.Description);
        if (duplicate != null)
        {
            logger?.LogInformation("[SharannOS Requests] Duplicate active request prevented. Existing Request {RequestId}.", duplicate.Id);
            return duplicate;
        }

        db.GuestServiceRequests.Add(request);
        await db.SaveChangesAsync();

        if (request.Department == "Housekeeping" && IsHousekeepingWorkCategory(request.Category))
        {
            await EnsureHousekeepingTaskForRequestAsync(request);
        }
        else if (request.Department == "Engineering" && request.Category == GuestRequestCategory.Maintenance)
        {
            await EnsureMaintenanceTaskForRequestAsync(request);
        }
        else
        {
            await EnsureSpecializedRecordForRequestAsync(request);
        }

        if (auditService != null)
        {
            await auditService.LogAsync(
                nameof(GuestServiceRequest),
                request.Id.ToString(),
                "GuestServiceRequestCreated",
                request.CreatedBy,
                new { request.Category, request.Department, request.LinkedEntityType, request.LinkedEntityId });
        }

        if (automationEngine != null)
        {
            await automationEngine.PublishAsync(
                AutomationEventTypes.ServiceRequestCreated,
                nameof(GuestServiceRequest),
                request.Id.ToString(),
                new { request.GuestName, request.RoomName, request.Category, request.Department, request.DueAt },
                actor: request.CreatedBy);
        }

        logger?.LogInformation("[SharannOS Requests] Request {RequestId} ({Category}) created for Room {RoomName}. Due in {Minutes}m.",
            request.Id, request.Category, request.RoomName, targetMinutes);

        return request;
    }

    /// <summary>
    /// Marks request as acknowledged by staff.
    /// </summary>
    public async Task<string?> AcknowledgeAsync(int requestId, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status is GuestRequestStatus.Completed or GuestRequestStatus.Cancelled)
            return $"Cannot acknowledge request in '{request.Status}' status.";

        request.Status = GuestRequestStatus.Acknowledged;
        request.AcknowledgedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Requests] Request {RequestId} acknowledged by {Actor}.", requestId, actor);
        return null;
    }

    /// <summary>
    /// Assigns the request to a specific attendant or runner.
    /// </summary>
    public async Task<string?> AssignAsync(int requestId, string assignedTo, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status is GuestRequestStatus.Completed or GuestRequestStatus.Cancelled)
            return $"Cannot assign request in '{request.Status}' status.";

        request.AssignedTo = assignedTo.Trim();
        request.AssignedAt = DateTime.UtcNow;
        request.Status = GuestRequestStatus.Assigned;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Requests] Request {RequestId} assigned to {AssignedTo} by {Actor}.",
            requestId, assignedTo, actor);
        return null;
    }

    /// <summary>
    /// Marks the request as actively InProgress.
    /// </summary>
    public async Task<string?> StartProgressAsync(int requestId, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status is GuestRequestStatus.Completed or GuestRequestStatus.Cancelled)
            return $"Cannot start request in '{request.Status}' status.";

        request.StartedAt = DateTime.UtcNow;
        request.Status = GuestRequestStatus.InProgress;

        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>
    /// Marks the request as completed with resolution notes.
    /// </summary>
    public async Task<string?> CompleteAsync(int requestId, string resolutionDetails, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status == GuestRequestStatus.Completed)
            return null; // Idempotent success

        if (request.Status == GuestRequestStatus.Cancelled)
            return "Cannot complete a cancelled request.";

        request.CompletedAt = DateTime.UtcNow;
        request.Status = GuestRequestStatus.Completed;
        request.ResolutionDetails = resolutionDetails.Trim();

        await db.SaveChangesAsync();
        if (auditService != null)
        {
            await auditService.LogAsync(nameof(GuestServiceRequest), requestId.ToString(), "GuestServiceRequestCompleted", actor, new { request.ResolutionDetails });
        }

        if (automationEngine != null)
        {
            await automationEngine.PublishAsync(
                AutomationEventTypes.ServiceRequestCompleted,
                nameof(GuestServiceRequest),
                requestId.ToString(),
                new { request.GuestName, request.RoomName, request.Category, request.Department, request.ResolutionDetails },
                actor: actor);
        }

        logger?.LogInformation("[SharannOS Requests] Request {RequestId} completed by {Actor}.", requestId, actor);
        return null;
    }

    /// <summary>
    /// Cancels a request.
    /// </summary>
    public async Task<string?> CancelAsync(int requestId, string reason, string actor = "Staff", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status == GuestRequestStatus.Completed)
            return "Cannot cancel an already completed request.";

        request.CancelledAt = DateTime.UtcNow;
        request.Status = GuestRequestStatus.Cancelled;
        request.Notes = string.IsNullOrWhiteSpace(request.Notes)
            ? $"Cancelled: {reason}"
            : $"{request.Notes} | Cancelled: {reason}";

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Requests] Request {RequestId} cancelled by {Actor}. Reason: {Reason}.",
            requestId, actor, reason);
        return null;
    }

    public async Task LinkToOperationalEntityAsync(int requestId, string entityType, int entityId, string actor = "System", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null)
        {
            return;
        }

        request.LinkedEntityType = entityType;
        request.LinkedEntityId = entityId;
        await db.SaveChangesAsync();

        if (auditService != null)
        {
            await auditService.LogAsync(nameof(GuestServiceRequest), requestId.ToString(), "OperationalEntityLinked", actor, new { entityType, entityId });
        }
    }

    /// <summary>
    /// Manually or automatically escalates an active request.
    /// </summary>
    public async Task<string?> EscalateAsync(int requestId, string reason, string actor = "System", int? propertyId = null)
    {
        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status is GuestRequestStatus.Completed or GuestRequestStatus.Cancelled)
            return "Cannot escalate a closed request.";

        request.EscalationLevel++;
        request.Status = GuestRequestStatus.Escalated;
        request.Notes = string.IsNullOrWhiteSpace(request.Notes)
            ? $"Escalated (L{request.EscalationLevel}): {reason}"
            : $"{request.Notes} | Escalated (L{request.EscalationLevel}): {reason}";

        await db.SaveChangesAsync();
        logger?.LogWarning("[SharannOS SLA Escalation] Request {RequestId} ({Category}) escalated to Level {Level} by {Actor}.",
            requestId, request.Category, request.EscalationLevel, actor);
        return null;
    }

    /// <summary>
    /// Reassigns an active request to a target department (Interdepartmental handoff).
    /// Preserves Request ID, CreatedAt, original DueAt, and SLA lineage.
    /// Resets status to New (so the receiving department explicitly acknowledges it) and clears prior assignee.
    /// Emits authoritative audit log with handoff justification.
    /// </summary>
    public async Task<string?> ReassignDepartmentAsync(
        int requestId,
        string targetDepartment,
        string reason,
        string actor = "Staff",
        int? propertyId = null)
    {
        if (string.IsNullOrWhiteSpace(targetDepartment) || !ValidDepartments.Contains(targetDepartment.Trim()))
        {
            return $"Invalid target department '{targetDepartment}'. Must be one of: {string.Join(", ", ValidDepartments)}.";
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return "A justification reason is required for interdepartmental handoff.";
        }

        var request = await LoadScopedRequestAsync(requestId, propertyId);
        if (request == null) return "Request not found.";

        if (request.Status is GuestRequestStatus.Completed or GuestRequestStatus.Cancelled)
        {
            return $"Cannot reassign request in '{request.Status}' status.";
        }

        var normalizedTarget = ValidDepartments.First(d => string.Equals(d, targetDepartment.Trim(), StringComparison.OrdinalIgnoreCase));
        var previousDepartment = request.Department;

        // Invariant enforcement: preserve Request ID, CreatedAt, DueAt, Priority, Category
        request.Department = normalizedTarget;
        request.AssignedTo = string.Empty;
        request.AssignedAt = null;
        request.Status = GuestRequestStatus.New; // Mandated: receiving department must explicitly acknowledge it

        if (auditService != null)
        {
            await auditService.LogAsync(
                "GuestServiceRequest",
                requestId.ToString(),
                "ReassignDepartment",
                actor,
                new
                {
                    PreviousDepartment = previousDepartment,
                    TargetDepartment = normalizedTarget,
                    Reason = reason.Trim(),
                    PreservedDueAt = request.DueAt,
                    Status = request.Status
                });
        }

        await db.SaveChangesAsync();

        logger?.LogInformation(
            "[SharannOS Requests] Request {RequestId} reassigned from {PrevDept} to {NewDept} by {Actor}. Reason: {Reason}. Status reset to New, DueAt preserved at {DueAt:O}.",
            requestId, previousDepartment, normalizedTarget, actor, reason, request.DueAt);

        return null;
    }

    /// <summary>
    /// Returns active requests, optionally filtered by department or room.
    /// </summary>
    public async Task<List<GuestServiceRequest>> GetActiveRequestsAsync(string? department = null, int? roomId = null, int? propertyId = null)
    {
        var query = db.GuestServiceRequests
            .Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status));

        query = ApplyPropertyScope(query, propertyId);

        if (!string.IsNullOrWhiteSpace(department))
            query = query.Where(r => r.Department == department);

        if (roomId.HasValue)
            query = query.Where(r => r.RoomId == roomId.Value);

        return await query.OrderBy(r => r.DueAt).ToListAsync();
    }

    /// <summary>
    /// Scans for and returns all currently active requests that have breached their DueAt deadline.
    /// </summary>
    public async Task<List<GuestServiceRequest>> GetOverdueRequestsAsync(DateTime? asOf = null, int? propertyId = null)
    {
        var currentTime = asOf ?? DateTime.UtcNow;
        return await ApplyPropertyScope(db.GuestServiceRequests.AsQueryable(), propertyId)
            .Where(r => GuestRequestStatus.ActiveStatuses.Contains(r.Status) && r.DueAt < currentTime)
            .OrderBy(r => r.DueAt)
            .ToListAsync();
    }

    public static int GetMinutesRemaining(GuestServiceRequest request, DateTime? asOf = null)
    {
        var currentTime = asOf ?? DateTime.UtcNow;
        if (request.CompletedAt.HasValue || !GuestRequestStatus.ActiveStatuses.Contains(request.Status)) return 0;
        return (int)Math.Max(0, (request.DueAt - currentTime).TotalMinutes);
    }

    public static bool IsOverdue(GuestServiceRequest request, DateTime? asOf = null)
    {
        var currentTime = asOf ?? DateTime.UtcNow;
        if (request.CompletedAt.HasValue || !GuestRequestStatus.ActiveStatuses.Contains(request.Status)) return false;
        return request.DueAt < currentTime;
    }

    public static string MapCategoryToDepartment(string category)
    {
        return category switch
        {
            GuestRequestCategory.Water or GuestRequestCategory.ExtraTowels or GuestRequestCategory.ExtraPillow
                or GuestRequestCategory.Toiletries or GuestRequestCategory.Housekeeping or GuestRequestCategory.Turndown
                or GuestRequestCategory.BabyCot => "Housekeeping",
            GuestRequestCategory.Laundry or GuestRequestCategory.Ironing => "Laundry",
            GuestRequestCategory.Luggage => "BellDesk",
            GuestRequestCategory.Concierge => "Concierge",
            GuestRequestCategory.Maintenance => "Engineering",
            GuestRequestCategory.DiningAssistance => "InRoomDining",
            GuestRequestCategory.Transport => "Transport",
            GuestRequestCategory.Valet => "Valet",
            GuestRequestCategory.WakeUpCall => "FrontDesk",
            _ => "FrontDesk"
        };
    }

    private async Task EnsureHousekeepingTaskForRequestAsync(GuestServiceRequest request)
    {
        if (!request.RoomId.HasValue)
        {
            return;
        }

        var roomExists = await db.Room.AnyAsync(r => r.ID == request.RoomId.Value);
        if (!roomExists)
        {
            return;
        }

        var marker = $"GuestRequest #{request.Id}";
        var hasExistingTask = await db.HousekeepingTasks.AnyAsync(t =>
            t.RoomId == request.RoomId.Value &&
            t.Notes.Contains(marker) &&
            t.Status != HousekeepingTaskStatus.Cancelled &&
            t.Status != HousekeepingTaskStatus.Inspected);

        if (hasExistingTask)
        {
            return;
        }

        var taskType = request.Category == GuestRequestCategory.Turndown
            ? HousekeepingTaskType.Turndown
            : HousekeepingTaskType.StayoverCleaning;

        db.HousekeepingTasks.Add(new HousekeepingTask
        {
            RoomId = request.RoomId.Value,
            RoomName = request.RoomName,
            TaskType = taskType,
            Priority = request.Priority is "Urgent" or "High" ? HousekeepingPriority.High : HousekeepingPriority.Normal,
            Status = HousekeepingTaskStatus.Pending,
            Notes = $"{marker}: {request.Category} - {request.Description}",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = request.CreatedBy
        });

        await db.SaveChangesAsync();
    }

    private async Task EnsureMaintenanceTaskForRequestAsync(GuestServiceRequest request)
    {
        if (!request.RoomId.HasValue)
        {
            return;
        }

        var room = await db.Room.AsNoTracking().FirstOrDefaultAsync(r => r.ID == request.RoomId.Value);
        if (room == null)
        {
            return;
        }

        var marker = $"GuestRequest #{request.Id}";
        var hasExistingTask = await db.HousekeepingTasks.AnyAsync(t =>
            t.RoomId == request.RoomId.Value &&
            t.TaskType == HousekeepingTaskType.Maintenance &&
            t.Notes.Contains(marker) &&
            t.Status != HousekeepingTaskStatus.Cancelled &&
            t.Status != HousekeepingTaskStatus.Inspected);

        if (hasExistingTask)
        {
            return;
        }

        db.HousekeepingTasks.Add(new HousekeepingTask
        {
            RoomId = request.RoomId.Value,
            RoomName = string.IsNullOrWhiteSpace(request.RoomName) ? room.Name : request.RoomName,
            TaskType = HousekeepingTaskType.Maintenance,
            Priority = request.Priority is "Urgent" or "High" ? HousekeepingPriority.High : HousekeepingPriority.Normal,
            Status = HousekeepingTaskStatus.Pending,
            Notes = $"{marker}: {request.Category} - {request.Description}",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = request.CreatedBy
        });

        await db.SaveChangesAsync();
    }

    private async Task EnsureSpecializedRecordForRequestAsync(GuestServiceRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.LinkedEntityType) && request.LinkedEntityId.HasValue)
        {
            return;
        }

        if (request.Department == "Concierge" || request.Category == GuestRequestCategory.Concierge || request.Category == GuestRequestCategory.SpecialOccasion)
        {
            var concierge = new ConciergeRequest
            {
                GuestServiceRequestId = request.Id,
                StayId = request.CheckInId,
                RoomId = request.RoomId,
                RoomName = request.RoomName,
                GuestName = request.GuestName,
                Category = request.Category == GuestRequestCategory.SpecialOccasion ? "SpecialArrangements" : "General",
                Description = request.Description,
                Notes = request.Notes,
                CreatedBy = request.CreatedBy
            };
            db.ConciergeRequests.Add(concierge);
            await db.SaveChangesAsync();
            await LinkToOperationalEntityAsync(request.Id, nameof(ConciergeRequest), concierge.Id, request.CreatedBy);
            return;
        }

        if (request.Department == "BellDesk" || request.Category == GuestRequestCategory.Luggage)
        {
            if (!request.RoomId.HasValue && string.IsNullOrWhiteSpace(request.RoomName))
            {
                return;
            }

            var luggage = new LuggageRecord
            {
                GuestServiceRequestId = request.Id,
                CheckInId = request.CheckInId,
                RoomId = request.RoomId,
                RoomName = request.RoomName,
                GuestName = request.GuestName,
                TagReference = $"BAG-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}",
                OperationType = "ArrivalDelivery",
                BagCount = 1,
                Notes = request.Description,
                CreatedBy = request.CreatedBy
            };
            db.LuggageRecords.Add(luggage);
            await db.SaveChangesAsync();
            await LinkToOperationalEntityAsync(request.Id, nameof(LuggageRecord), luggage.Id, request.CreatedBy);
        }
    }

    private async Task<GuestServiceRequest?> LoadScopedRequestAsync(int requestId, int? propertyId)
    {
        var request = await db.GuestServiceRequests.FirstOrDefaultAsync(r => r.Id == requestId);
        if (request == null || !await RequestScopeMatchesAsync(request, propertyId))
        {
            return null;
        }

        return request;
    }

    private IQueryable<GuestServiceRequest> ApplyPropertyScope(IQueryable<GuestServiceRequest> query, int? propertyId)
    {
        if (!propertyId.HasValue)
        {
            return query;
        }

        return query.Where(r =>
            (r.CheckInId.HasValue && db.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId.Value)) ||
            (r.RoomId.HasValue && db.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId.Value)));
    }

    private async Task<bool> RequestScopeMatchesAsync(GuestServiceRequest request, int? propertyId)
    {
        if (!propertyId.HasValue)
        {
            return true;
        }

        if (request.CheckInId.HasValue)
        {
            return await db.CheckIns.AnyAsync(s => s.Id == request.CheckInId.Value && s.PropertyId == propertyId.Value);
        }

        if (request.RoomId.HasValue)
        {
            return await db.Room.AnyAsync(r => r.ID == request.RoomId.Value && r.PropertyId == propertyId.Value);
        }

        return false;
    }

    private static bool IsHousekeepingWorkCategory(string category)
    {
        return category is GuestRequestCategory.Water
            or GuestRequestCategory.ExtraTowels
            or GuestRequestCategory.ExtraPillow
            or GuestRequestCategory.Toiletries
            or GuestRequestCategory.Housekeeping
            or GuestRequestCategory.Turndown
            or GuestRequestCategory.BabyCot;
    }
}
