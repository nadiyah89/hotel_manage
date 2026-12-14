namespace Dotnetdashboard.Domain.Operations;

public static class GuestRequestStatus
{
    public const string New = "New";
    public const string Acknowledged = "Acknowledged";
    public const string Assigned = "Assigned";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Escalated = "Escalated";

    public static readonly string[] ActiveStatuses = [New, Acknowledged, Assigned, InProgress, Escalated];
}
