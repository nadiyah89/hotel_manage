using System;
using System.Collections.Generic;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.ViewModels.Operations;

public static class ActionClassifications
{
    public const string Automated = "AUTOMATED";
    public const string StaffActionRequired = "STAFF ACTION REQUIRED";
    public const string ApprovalRequired = "APPROVAL REQUIRED";
    public const string ExternalPhysicalAction = "EXTERNAL / PHYSICAL ACTION";
    public const string Blocked = "BLOCKED";
    public const string Completed = "COMPLETED";
}

public class ControlTowerSummaryViewModel
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = string.Empty;
    public DateTime AsOfUtc { get; set; } = DateTime.UtcNow;

    // High-level KPI aggregations
    public int OpenWorkCount { get; set; }
    public int DueSoonCount { get; set; }
    public int OverdueCount { get; set; }
    public int EscalatedCount { get; set; }
    public int BlockedCount { get; set; }
    public int AwaitingGuestCount { get; set; }
    public int AwaitingStaffCount { get; set; }
    public int AwaitingApprovalCount { get; set; }
    public int RecentlyCompletedCount { get; set; }

    // Department breakdown
    public List<DepartmentWorkloadSummary> DepartmentSummaries { get; set; } = new();

    // Active work items
    public List<ControlTowerWorkItemViewModel> Items { get; set; } = new();

    // Module flags for UI filtering
    public bool EnableSpaModule { get; set; } = true;
    public bool EnableTransportService { get; set; } = true;
    public bool EnableValetParking { get; set; } = true;
    public bool EnableRoomService { get; set; } = true;
}

public class DepartmentWorkloadSummary
{
    public string DepartmentName { get; set; } = string.Empty;
    public string ModuleKey { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int TotalOpen { get; set; }
    public int CriticalCount { get; set; }
    public int HighCount { get; set; }
    public int OverdueCount { get; set; }
}

public class ControlTowerWorkItemViewModel
{
    public int Id { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Severity { get; set; } = OperationalAttentionSeverity.Normal;
    public string EntityName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string RecommendedAction { get; set; } = string.Empty;
    public string ActionClassification { get; set; } = ActionClassifications.StaffActionRequired;
    public DateTime? DueAt { get; set; }
    public string Status { get; set; } = OperationalAttentionStatus.Open;
    public DateTime CreatedAt { get; set; }
    public string ActionUrl { get; set; } = string.Empty;
    public int PropertyId { get; set; } = 1;
    public string? AssignedTo { get; set; }
    public int AgeMinutes => Math.Max(0, (int)(DateTime.UtcNow - CreatedAt).TotalMinutes);
    public int? MinutesRemaining => DueAt.HasValue ? (int)(DueAt.Value - DateTime.UtcNow).TotalMinutes : null;
    public bool IsOverdue => DueAt.HasValue && DueAt.Value < DateTime.UtcNow;
    public bool IsDueSoon => DueAt.HasValue && !IsOverdue && (DueAt.Value - DateTime.UtcNow).TotalMinutes <= 30;

    public List<WorkItemTimelineEntry> Timeline { get; set; } = new();
}

public class WorkItemTimelineEntry
{
    public DateTime Timestamp { get; set; }
    public string Actor { get; set; } = "System";
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public bool IsSystem { get; set; } = true;
}
