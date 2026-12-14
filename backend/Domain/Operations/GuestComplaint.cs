using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a guest complaint and service recovery workflow.
/// </summary>
public class GuestComplaint
{
    public int Id { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    public string MobileNo { get; set; } = string.Empty;

    public string Severity { get; set; } = "Medium"; // Low, Medium, High, Critical
    public string Department { get; set; } = "FrontDesk"; // FrontDesk, Housekeeping, FoodAndBeverage, Engineering, General
    public string Owner { get; set; } = string.Empty;

    [Required]
    public string IssueDescription { get; set; } = string.Empty;

    public string ResolutionNotes { get; set; } = string.Empty;
    public string FollowUpAction { get; set; } = string.Empty;
    public string Status { get; set; } = "Open"; // Open, Investigating, Resolved, Closed

    // Service Recovery Financial Compensation
    public bool CompensationRequested { get; set; } = false;
    public decimal CompensationAmount { get; set; } = 0m;
    public bool CompensationApproved { get; set; } = false;
    public string CompensationApprovedBy { get; set; } = string.Empty;
    public int? CompensationFolioItemId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string CreatedBy { get; set; } = "Staff";
}
