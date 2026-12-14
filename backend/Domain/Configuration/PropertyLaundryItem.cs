using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Configuration;

/// <summary>
/// Authoritative property-scoped laundry price list item.
/// Configured by ClientAdmin / PropertyManager for the property.
/// </summary>
public class PropertyLaundryItem
{
    public int Id { get; set; }

    public int PropertyId { get; set; } = 1;

    [Required]
    [MaxLength(64)]
    public string ItemCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string ServiceType { get; set; } = "Laundry"; // Laundry, DryCleaning, Pressing

    public decimal Price { get; set; }

    public int EstimatedTurnaroundHours { get; set; } = 24;

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; } = 0;
}
