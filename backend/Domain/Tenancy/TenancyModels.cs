using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Tenancy;

public static class TenantStatus
{
    public const string Draft = "Draft";
    public const string SetupRequired = "SetupRequired";
    public const string Active = "Active";
    public const string Suspended = "Suspended";
    public const string Inactive = "Inactive";
}

public static class UserPropertyAccessRole
{
    public const string ClientAdmin = "ClientAdmin";
    public const string PropertyManager = "PropertyManager";
    public const string Staff = "Staff";
}

public class Tenant
{
    public int Id { get; set; }

    [Required]
    [MaxLength(40)]
    public string TenantCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(160)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(220)]
    public string LegalName { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = TenantStatus.Active;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class HotelProperty
{
    public int Id { get; set; }

    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    [Required]
    [MaxLength(40)]
    public string PropertyCode { get; set; } = string.Empty;

    [Required]
    [MaxLength(180)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = TenantStatus.Active;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class UserPropertyAccess
{
    public int Id { get; set; }

    [Required]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public int PropertyId { get; set; }
    public HotelProperty? Property { get; set; }

    [Required]
    [MaxLength(40)]
    public string AccessRole { get; set; } = UserPropertyAccessRole.Staff;

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
