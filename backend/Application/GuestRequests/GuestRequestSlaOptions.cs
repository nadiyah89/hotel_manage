namespace Dotnetdashboard.Application.GuestRequests;

public class GuestRequestSlaOptions
{
    public const string SectionName = "GuestRequests:SLA";

    public int DefaultNormalMinutes { get; set; } = 20;
    public int DefaultUrgentMinutes { get; set; } = 10;
    public int DefaultHighMinutes { get; set; } = 15;
    public int DefaultLowMinutes { get; set; } = 45;

    public Dictionary<string, int> CategoryMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Water", 10 },
        { "ExtraTowels", 15 },
        { "ExtraPillow", 15 },
        { "Toiletries", 15 },
        { "Luggage", 15 },
        { "WakeUpCall", 5 },
        { "Housekeeping", 25 },
        { "Turndown", 30 },
        { "Laundry", 60 },
        { "Maintenance", 30 },
        { "DiningAssistance", 20 },
        { "Transport", 30 },
        { "Accessibility", 15 },
        { "BabyCot", 20 },
        { "SpecialOccasion", 45 }
    };

    public int GetTargetMinutes(string category, string priority)
    {
        if (string.Equals(priority, "Urgent", StringComparison.OrdinalIgnoreCase))
            return DefaultUrgentMinutes;

        if (CategoryMinutes.TryGetValue(category, out var minutes))
        {
            if (string.Equals(priority, "High", StringComparison.OrdinalIgnoreCase))
                return Math.Max(5, (int)(minutes * 0.7));
            if (string.Equals(priority, "Low", StringComparison.OrdinalIgnoreCase))
                return (int)(minutes * 1.5);
            return minutes;
        }

        return priority?.ToLowerInvariant() switch
        {
            "high" => DefaultHighMinutes,
            "low" => DefaultLowMinutes,
            _ => DefaultNormalMinutes
        };
    }
}
