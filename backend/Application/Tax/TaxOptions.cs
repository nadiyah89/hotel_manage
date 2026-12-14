namespace Dotnetdashboard.Application.Tax;

/// <summary>
/// Strongly-typed tax configuration options for SharannOS.
/// 
/// IMPORTANT NOTICE:
/// The default rates defined in this class are strictly development, test, and demonstration defaults.
/// They DO NOT constitute authoritative tax law or legal advice.
/// Production deployments MUST review and configure property-specific tax percentages in appsettings or
/// environment variables in collaboration with the property's accounting, tax, and legal counsel.
/// </summary>
public class TaxOptions
{
    public const string SectionName = "Tax";

    /// <summary>Development demo tax rate for standard rooms (e.g., 0.12 for 12%).</summary>
    public decimal RoomStandardRate { get; set; } = 0.12m;

    /// <summary>Development demo tax rate for luxury tier rooms (e.g., 0.18 for 18%).</summary>
    public decimal RoomLuxuryRate { get; set; } = 0.18m;

    /// <summary>Nightly rate threshold above which luxury rate applies.</summary>
    public decimal LuxuryThreshold { get; set; } = 7500m;

    /// <summary>Development demo tax rate for restaurant and room service food orders (e.g., 0.05 for 5%).</summary>
    public decimal FoodRate { get; set; } = 0.05m;

    /// <summary>Development demo tax rate for ancillary services (laundry, spa, etc.).</summary>
    public decimal ServiceRate { get; set; } = 0.18m;

    /// <summary>Whether displayed tariffs are tax-inclusive.</summary>
    public bool IsInclusive { get; set; } = false;

    /// <summary>Currency rounding decimal places.</summary>
    public int CurrencyPrecision { get; set; } = 2;

    /// <summary>
    /// Indicates whether the active options are the initial development/demonstration fallback defaults.
    /// Production configurations should set this to false to signify accounting review.
    /// </summary>
    public bool IsDemoDefaultOnly { get; set; } = true;
}
