using System;
using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Configuration;

/// <summary>
/// Authoritative property-scoped service catalog item.
/// Defines guest and operational services supported by SharannOS with safe,
/// hotel-customizable parameters (display name, SLA, escalation threshold, operating hours, portal visibility).
/// The underlying workflow and state machines remain controlled by SharannOS platform logic.
/// </summary>
public class PropertyServiceCatalogItem
{
    public int Id { get; set; }

    [Required]
    public int PropertyId { get; set; }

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
    public string ServiceCategory { get; set; } = "Housekeeping";

    /// <summary>
    /// Operational capability / department responsible for executing this service.
    /// Restricted to allowlisted server-side values.
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string ResponsibleCapability { get; set; } = "Housekeeping";

    public bool IsEnabled { get; set; } = true;

    public bool GuestPortalVisible { get; set; } = true;

    /// <summary>
    /// Service Level Agreement target resolution time in minutes (safe bounds: 5m to 1440m).
    /// </summary>
    public int SlaMinutes { get; set; } = 15;

    /// <summary>
    /// Escalation threshold time in minutes (safe bounds: 5m to 1440m).
    /// </summary>
    public int EscalationMinutes { get; set; } = 25;

    /// <summary>
    /// Allowlisted role receiving escalation notifications.
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string EscalationRole { get; set; } = "Manager";

    public int SortOrder { get; set; } = 0;

    /// <summary>
    /// Indicative chargeability metadata for guest information.
    /// Does not directly create arbitrary financial postings.
    /// </summary>
    public bool IsChargeable { get; set; } = false;

    public decimal? BasePrice { get; set; }

    /// <summary>
    /// Availability mode: 'Always' or 'Scheduled'.
    /// </summary>
    [Required]
    [MaxLength(32)]
    public string AvailabilityMode { get; set; } = "Always";

    public TimeSpan? OperatingHoursStart { get; set; }

    public TimeSpan? OperatingHoursEnd { get; set; }

    /// <summary>
    /// Name of property feature flag in PropertyFeatureSettings that must be enabled
    /// for this service to be active.
    /// </summary>
    [MaxLength(64)]
    public string? DependentFeatureFlag { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(128)]
    public string LastModifiedBy { get; set; } = "System";
}
