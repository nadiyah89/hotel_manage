using System.Collections.Frozen;

namespace Dotnetdashboard.Domain.Security;

/// <summary>Primary staff identifiers plus preserved legacy roles; membership access labels remain separate.</summary>
public static class HotelRoles
{
    public const string SharannOSSuperAdmin = "SharannOSSuperAdmin";
    public const string OrganizationAdmin = "OrganizationAdmin";
    public const string HotelManager = "HotelManager";
    public const string ClientAdmin = "ClientAdmin";
    public const string TenantAdmin = "TenantAdmin";
    public const string PropertyManager = "PropertyManager";
    public const string Admin = "Admin";
    public const string Owner = "Owner";
    public const string Finance = "Finance";
    public const string Manager = "Manager";
    public const string FrontDesk = "FrontDesk";
    public const string Housekeeping = "Housekeeping";
    public const string FnbService = "FnbService";
    public const string KitchenChef = "KitchenChef";
    public const string Concierge = "Concierge";
    public const string Maintenance = "Maintenance";
    public const string Accounts = "Accounts";
    public const string Transport = "Transport";
    public const string Valet = "Valet";
    public const string Laundry = "Laundry";
    public const string Spa = "Spa";
    public const string User = "User";
    public static IReadOnlySet<string> All { get; } = new[]
    {
        SharannOSSuperAdmin, OrganizationAdmin, HotelManager, ClientAdmin, TenantAdmin, PropertyManager, Admin, Owner,
        Finance, Manager, FrontDesk, Housekeeping, FnbService, KitchenChef, Concierge,
        Maintenance, Accounts, Transport, Valet, Laundry, Spa, User
    }.ToFrozenSet(StringComparer.Ordinal);

    // Compatibility aliases, not additional stored roles or scoped grants.
    public static bool IsOrganizationAdministrator(string role) => role is OrganizationAdmin or ClientAdmin or TenantAdmin;

    public static IReadOnlySet<string> ExpandAliases(IEnumerable<string> roles)
    {
        var result = roles.Where(All.Contains).ToHashSet(StringComparer.Ordinal);
        if (result.Contains(OrganizationAdmin)) { result.Add(ClientAdmin); result.Add(TenantAdmin); }
        if (result.Contains(HotelManager)) result.Add(PropertyManager);
        // Platform authority does not imply hotel administration.
        if (result.Overlaps(new[] { Owner, ClientAdmin, TenantAdmin })) result.Add(Admin);
        if (result.Contains(PropertyManager)) result.Add(Manager);
        if (result.Contains(Finance) || result.Contains(Accounts)) { result.Add(Finance); result.Add(Accounts); }
        return result.ToFrozenSet(StringComparer.Ordinal);
    }
}

