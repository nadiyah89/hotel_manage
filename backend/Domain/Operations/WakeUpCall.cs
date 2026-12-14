using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing a scheduled wake-up call request.
/// </summary>
public class WakeUpCall
{
    public int Id { get; set; }

    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }

    [Required]
    public string RoomName { get; set; } = string.Empty;

    [Required]
    public string GuestName { get; set; } = string.Empty;

    public DateTime ScheduledTime { get; set; } = DateTime.UtcNow.Date.AddDays(1).AddHours(7);
    public string Status { get; set; } = WakeUpCallStatus.Scheduled;
    public int SnoozeCount { get; set; } = 0;
    public int AttemptCount { get; set; } = 0;
    public string LastOutcome { get; set; } = string.Empty;
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? NextRetryAt { get; set; }
    public string SpecialInstructions { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string CompletedBy { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = "FrontDesk";
    public DateTime? CancelledAt { get; set; }
    public string CancelledBy { get; set; } = string.Empty;
    public string CancellationReason { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
}

public class WakeUpCallAttempt
{
    public int Id { get; set; }
    public int WakeUpCallId { get; set; }
    public int AttemptNumber { get; set; }
    public DateTime AttemptedAt { get; set; } = DateTime.UtcNow;
    public string Staff { get; set; } = string.Empty;
    public string Outcome { get; set; } = WakeUpCallOutcome.NoAnswer;
    public string Notes { get; set; } = string.Empty;
}

public static class WakeUpCallStatus
{
    public const string Scheduled = "Scheduled";
    public const string DueSoon = "DueSoon";
    public const string DueNow = "DueNow";
    public const string RetryRequired = "RetryRequired";
    public const string Completed = "Completed";
    public const string Missed = "Missed";
    public const string Cancelled = "Cancelled";
    public const string Suppressed = "Suppressed";
}

public static class WakeUpCallOutcome
{
    public const string Answered = "Answered";
    public const string NoAnswer = "NoAnswer";
    public const string Busy = "Busy";
    public const string GuestCancelled = "GuestCancelled";
    public const string RetryRequired = "RetryRequired";
}
