using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Crm;

/// <summary>
/// Authoritative persistent guest profile for CRM, loyalty, and personalization.
/// Strictly separates guest-visible preferences from confidential internal staff notes.
/// </summary>
public class GuestProfile
{
    public int Id { get; set; }

    public int TenantId { get; set; } = 1;

    [Required]
    public string FullName { get; set; } = string.Empty;

    [Required]
    public string MobileNo { get; set; } = string.Empty;

    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Country { get; set; } = "India";

    // Identification
    public string IdentificationType { get; set; } = "Aadhaar";
    public string IdentificationNumber { get; set; } = string.Empty;

    // Loyalty & VIP Tier
    public string VipTier { get; set; } = GuestVipTier.Standard;
    public int TotalStaysCount { get; set; }
    public decimal TotalLifetimeSpend { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal TotalSpendAmount
    {
        get => TotalLifetimeSpend;
        set => TotalLifetimeSpend = value;
    }

    public DateTime? LastStayDate { get; set; }

    // Special Occasions
    public DateTime? Birthday { get; set; }
    public DateTime? Anniversary { get; set; }

    // Communication Preferences
    public string PreferredChannel { get; set; } = "WhatsApp"; // Email, SMS, WhatsApp, Phone
    public bool MarketingOptIn { get; set; } = false;

    // Accessibility & Family Requirements
    public string AccessibilityNeeds { get; set; } = string.Empty; // Wheelchair, Ground floor, etc.
    public string DietaryRequirements { get; set; } = string.Empty; // Halal, Vegan, Nut allergy, etc.

    // Guest-Visible Preferences
    public string RoomPreferences { get; set; } = string.Empty; // High floor, Quiet room, Feather pillow, Extra towel

    // Internal Confidential Staff Notes (NEVER exposed to guest portals or APIs)
    public string InternalStaffNotes { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
