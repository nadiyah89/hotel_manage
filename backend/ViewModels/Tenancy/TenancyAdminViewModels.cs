using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;

namespace Dotnetdashboard.ViewModels.Tenancy;

public class TenantSummaryItem
{
    public Tenant Tenant { get; set; } = null!;
    public int PropertyCount { get; set; }
    public IReadOnlyList<HotelProperty> Properties { get; set; } = Array.Empty<HotelProperty>();
    public IReadOnlyList<ApplicationUsers> ClientAdmins { get; set; } = Array.Empty<ApplicationUsers>();
    public ApplicationUsers? PrimaryClientAdmin => ClientAdmins.FirstOrDefault();
}

public class TenantDetailsViewModel
{
    public Tenant Tenant { get; set; } = null!;
    public IReadOnlyList<HotelProperty> Properties { get; set; } = Array.Empty<HotelProperty>();
    public IReadOnlyList<ApplicationUsers> ClientAdmins { get; set; } = Array.Empty<ApplicationUsers>();
    public IReadOnlyList<UserPropertyAccess> Memberships { get; set; } = Array.Empty<UserPropertyAccess>();
    public IReadOnlyList<ApplicationUsers> AvailableUsers { get; set; } = Array.Empty<ApplicationUsers>();
}
