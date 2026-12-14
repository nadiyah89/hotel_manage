using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.ViewModels.Operations;

namespace Dotnetdashboard.Application.Operations;

public static class OperationalQueueFilter
{
    public static List<OperationalAttentionItem> Apply(IEnumerable<OperationalAttentionItem> items,
        IEnumerable<ControlTowerWorkItemViewModel> workItems, string? department, string? classification,
        string? severity, string? mode, DateTime now)
    {
        var classifications = workItems.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First().ActionClassification);
        bool IsAll(string? value) => string.IsNullOrWhiteSpace(value) || value.Equals("All", StringComparison.OrdinalIgnoreCase);
        return items.Where(i =>
            (IsAll(department) || MatchesDepartment(i, department!)) &&
            (IsAll(severity) || string.Equals(i.Severity, severity, StringComparison.OrdinalIgnoreCase)) &&
            (IsAll(classification) || (classifications.TryGetValue(i.Id, out var cls) && string.Equals(cls, classification, StringComparison.OrdinalIgnoreCase))) &&
            (string.Equals(mode, "overdue", StringComparison.OrdinalIgnoreCase) ? i.DueAt.HasValue && i.DueAt < now :
             string.Equals(mode, "duesoon", StringComparison.OrdinalIgnoreCase) ? i.DueAt.HasValue && i.DueAt >= now && i.DueAt <= now.AddMinutes(30) : true))
            .OrderByDescending(i => i.Severity == OperationalAttentionSeverity.Critical)
            .ThenByDescending(i => i.Severity == OperationalAttentionSeverity.High)
            .ThenBy(i => i.DueAt ?? i.CreatedAt).ToList();
    }

    private static bool MatchesDepartment(OperationalAttentionItem item, string department)
    {
        var actual = item.Department.ToLowerInvariant();
        return department.Trim().ToLowerInvariant() switch
        {
            "front office" => actual is "front office" or "frontdesk" or "night audit",
            "maintenance" => actual is "engineering" or "maintenance",
            "dining / ird" => actual is "foodandbeverage" or "kitchen" or "dining" or "dining / ird",
            "finance" => actual is "accounts" or "finance",
            "guest services" => actual is "guest services" or "guestservices" or "concierge",
            "laundry" => actual == "laundry" || item.Kind is OperationalAttentionKind.LaundryCollection or OperationalAttentionKind.LaundryDelivery,
            _ => string.Equals(item.Department, department, StringComparison.OrdinalIgnoreCase)
        };
    }
}
