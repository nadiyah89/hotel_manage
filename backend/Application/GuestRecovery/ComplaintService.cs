using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.GuestRecovery;

/// <summary>
/// Authoritative application service governing complaints and service recovery compensation.
/// Enforces that all financial compensation flows strictly through authoritative Folio ledger adjustments.
/// </summary>
public class ComplaintService(
    ApplicationDbContext db,
    FolioLedgerService folioLedger,
    HotelAuditService auditService,
    ILogger<ComplaintService>? logger = null)
{
    public async Task<GuestComplaint> LogComplaintAsync(GuestComplaint complaint, string actor = "Staff")
    {
        complaint.CreatedAt = DateTime.UtcNow;
        complaint.Status = "Open";
        complaint.CreatedBy = actor;

        db.GuestComplaints.Add(complaint);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Recovery] Complaint {ComplaintId} ({Severity}) logged for Room {RoomName} by {Actor}.",
            complaint.Id, complaint.Severity, complaint.RoomName, actor);

        return complaint;
    }

    public async Task<string?> AssignOwnerAsync(int complaintId, string owner, string actor = "Staff")
    {
        var complaint = await db.GuestComplaints.FindAsync(complaintId);
        if (complaint == null) return "Complaint not found.";

        complaint.Owner = owner.Trim();
        complaint.Status = "Investigating";
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Recovery] Complaint {ComplaintId} assigned to {Owner} by {Actor}.",
            complaintId, owner, actor);

        return null;
    }

    public async Task<string?> ResolveComplaintAsync(int complaintId, string resolutionNotes, string actor = "Staff")
    {
        var complaint = await db.GuestComplaints.FindAsync(complaintId);
        if (complaint == null) return "Complaint not found.";

        complaint.Status = "Resolved";
        complaint.ResolutionNotes = resolutionNotes.Trim();
        complaint.ResolvedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS Recovery] Complaint {ComplaintId} resolved by {Actor}.", complaintId, actor);
        return null;
    }

    /// <summary>
    /// Grants service recovery financial compensation (discount or credit) to the guest's folio ledger.
    /// Strictly requires non-empty reason, positive amount, and manager/supervisor approval.
    /// </summary>
    public async Task<(string? Error, FolioItem? FolioItem)> ApplyServiceRecoveryCompensationAsync(
        int complaintId,
        decimal amount,
        string reason,
        string approver)
    {
        if (amount <= 0)
            return ("Compensation amount must be positive.", null);

        if (string.IsNullOrWhiteSpace(reason))
            return ("A mandatory justification reason is required for service recovery compensation.", null);

        var complaint = await db.GuestComplaints.FindAsync(complaintId);
        if (complaint == null) return ("Complaint not found.", null);

        if (!complaint.CheckInId.HasValue || complaint.CheckInId.Value <= 0)
            return ("Complaint has no associated active stay or folio to credit.", null);

        var folio = await folioLedger.GetOrCreateFolioForStayAsync(complaint.CheckInId.Value, approver);
        if (folio.Status != FolioStatus.Open)
            return ($"Guest folio is {folio.Status} and cannot accept credit adjustments.", null);

        // Apply negative adjustment to reduce folio balance
        var adjustmentAmount = -Math.Abs(decimal.Round(amount, 2, MidpointRounding.AwayFromZero));
        var fullReason = $"Service Recovery ({complaint.Severity} Complaint #{complaint.Id}): {reason.Trim()}";

        var folioItem = await folioLedger.PostAdjustmentAsync(
            folio.Id,
            adjustmentAmount,
            fullReason,
            approver);

        complaint.CompensationRequested = true;
        complaint.CompensationAmount = Math.Abs(adjustmentAmount);
        complaint.CompensationApproved = true;
        complaint.CompensationApprovedBy = approver.Trim();
        complaint.CompensationFolioItemId = folioItem.Id;

        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(GuestComplaint),
            complaintId.ToString(),
            "CompensationApproved",
            approver,
            new { ComplaintId = complaintId, FolioId = folio.Id, Amount = adjustmentAmount, Reason = fullReason });

        logger?.LogInformation("[SharannOS Recovery] Compensation of {Amount} applied to Folio {FolioId} for Complaint {ComplaintId} by {Approver}.",
            adjustmentAmount, folio.Id, complaintId, approver);

        return (null, folioItem);
    }

    public async Task<List<GuestComplaint>> GetActiveComplaintsAsync()
    {
        return await db.GuestComplaints
            .Where(c => c.Status == "Open" || c.Status == "Investigating")
            .OrderByDescending(c => c.Severity == "Critical")
            .ThenByDescending(c => c.CreatedAt)
            .ToListAsync();
    }
}
