using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Property-scoped commercial breakfast settings.
/// Stores pricing and age thresholds per property without hardcoded global commercial defaults.
/// </summary>
public class PropertyBreakfastSettings
{
    [Key]
    public int Id { get; set; }

    public int PropertyId { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AdultExtraBreakfastRate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ChildExtraBreakfastRate { get; set; }

    public int ChildComplimentaryAgeLimit { get; set; } = 5;

    public int ChildChargeableMaxAge { get; set; } = 12;

    public int? DefaultBreakfastVenueId { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string UpdatedBy { get; set; } = "System";
}

/// <summary>
/// Authoritative daily breakfast seating and consumption ledger entry.
/// Grounded strictly by HotelBusinessDate and client idempotency token.
/// </summary>
public class DailyBreakfastLog
{
    [Key]
    public int Id { get; set; }

    public int PropertyId { get; set; }

    [Required]
    [MaxLength(20)]
    public string HotelBusinessDate { get; set; } = string.Empty;

    public int CheckInId { get; set; }

    public int RoomId { get; set; }

    public int? BreakfastVenueId { get; set; }

    [Required]
    [MaxLength(10)]
    public string BoardPlanSnapshot { get; set; } = "EP";

    public int IncludedAdultCoversSnapshot { get; set; }

    public int IncludedChildCoversSnapshot { get; set; }

    public int SeatedAdultCovers { get; set; }

    public int SeatedChildCovers { get; set; }

    public int ExtraAdultCovers { get; set; }

    public int ExtraChildCovers { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ExtraAdultRateSnapshot { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ExtraChildRateSnapshot { get; set; }

    public int ComplimentaryAdultCovers { get; set; }

    public int ComplimentaryChildCovers { get; set; }

    [MaxLength(255)]
    public string? OverrideReason { get; set; }

    [MaxLength(100)]
    public string? OverrideBy { get; set; }

    public int? FolioItemId { get; set; }

    [Required]
    [MaxLength(150)]
    public string IdempotencyKey { get; set; } = string.Empty;

    public DateTime SeatedAt { get; set; } = DateTime.UtcNow;

    [Required]
    [MaxLength(100)]
    public string SeatedBy { get; set; } = "Staff";

    [MaxLength(500)]
    public string? Notes { get; set; }
}

/// <summary>
/// Canonical board plan definitions and aliases.
/// </summary>
public static class BoardPlanTypes
{
    public const string EP = "EP"; // Room Only (RO)
    public const string CP = "CP"; // Bed & Breakfast (BB)
    public const string MAP = "MAP"; // Half Board (HB) - Breakfast + Dinner
    public const string AP = "AP"; // Full Board (FB) - All Meals

    public static readonly string[] All = [EP, CP, MAP, AP];

    public static string GetDisplayTitle(string? code) => code?.ToUpperInvariant() switch
    {
        CP => "CP (Continental Plan - Breakfast Included)",
        MAP => "MAP (Modified American Plan - Half Board)",
        AP => "AP (American Plan - Full Board)",
        EP => "EP (European Plan - Room Only)",
        _ => "EP (European Plan - Room Only)"
    };

    public static bool HasBreakfastIncluded(string? code) =>
        code?.ToUpperInvariant() is CP or MAP or AP;
}
