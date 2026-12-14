using System;
using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Configuration;

/// <summary>
/// Authoritative property-scoped booking enhancement / add-on definition.
/// Distinct from operational in-stay guest service catalog.
/// Configurable by ClientAdmin and Property Managers without code edits.
/// </summary>
public class PropertyBookingEnhancement
{
    public int Id { get; set; }

    public int TenantId { get; set; } = 1;

    [Required]
    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(64)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string Category { get; set; } = BookingEnhancementCategory.General;

    /// <summary>
    /// Pricing calculation model: FixedPerBooking, PerNight, PerGuest, PerGuestPerNight, ComplimentaryOrRequest.
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string PricingType { get; set; } = BookingEnhancementPricingType.FixedPerBooking;

    public decimal Price { get; set; } = 0m;

    /// <summary>
    /// Standard GST / Tax rate for this item (e.g. 0.18 for 18% GST).
    /// </summary>
    public decimal TaxRate { get; set; } = 0.18m;

    /// <summary>
    /// If true, enhancement is confirmed & purchased upon reservation.
    /// If false, enhancement is a guest request subject to hotel confirmation upon arrival.
    /// </summary>
    public bool IsGuaranteed { get; set; } = true;

    public bool BookingVisible { get; set; } = true;

    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Optional feature flag in PropertyFeatureSettings (e.g. EnableSpaModule, EnableTransportService)
    /// that must be active for this enhancement to be offered.
    /// </summary>
    [MaxLength(64)]
    public string? DependentFeatureFlag { get; set; }

    /// <summary>
    /// Operational destination: Transport, Spa, SpecialOccasion, Valet, FrontDeskAttention, HousekeepingAttention, None.
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string OperationalHandoffType { get; set; } = BookingEnhancementHandoffType.None;

    public int SortOrder { get; set; } = 0;

    [MaxLength(500)]
    public string? TermsAndNotes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(128)]
    public string LastModifiedBy { get; set; } = "System";
}

public static class BookingEnhancementPricingType
{
    public const string FixedPerBooking = "FixedPerBooking";
    public const string PerNight = "PerNight";
    public const string PerGuest = "PerGuest";
    public const string PerGuestPerNight = "PerGuestPerNight";
    public const string ComplimentaryOrRequest = "ComplimentaryOrRequest";

    public static readonly string[] All =
    [
        FixedPerBooking,
        PerNight,
        PerGuest,
        PerGuestPerNight,
        ComplimentaryOrRequest
    ];
}

public static class BookingEnhancementHandoffType
{
    public const string None = "None";
    public const string Transport = "Transport";
    public const string Spa = "Spa";
    public const string SpecialOccasion = "SpecialOccasion";
    public const string Valet = "Valet";
    public const string FrontDeskAttention = "FrontDeskAttention";
    public const string HousekeepingAttention = "HousekeepingAttention";

    public static readonly string[] All =
    [
        None,
        Transport,
        Spa,
        SpecialOccasion,
        Valet,
        FrontDeskAttention,
        HousekeepingAttention
    ];
}

public static class BookingEnhancementCategory
{
    public const string Dining = "Dining";
    public const string Transport = "Transport";
    public const string Wellness = "Wellness";
    public const string Celebration = "Celebration";
    public const string EarlyLate = "EarlyLate";
    public const string Bedding = "Bedding";
    public const string Parking = "Parking";
    public const string StayPreferences = "StayPreferences";
    public const string General = "General";

    public static readonly string[] All =
    [
        Dining,
        Transport,
        Wellness,
        Celebration,
        EarlyLate,
        Bedding,
        Parking,
        StayPreferences,
        General
    ];
}
