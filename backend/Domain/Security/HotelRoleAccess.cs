using System.Security.Claims;

namespace Dotnetdashboard.Domain.Security;

public static class HotelRoleAccess
{
    public static bool CanManageHotel(ClaimsPrincipal user) =>
        new[] { "Admin", "Owner", "Manager", "PropertyManager", "ClientAdmin", "TenantAdmin", "SharannOSSuperAdmin", "OrganizationAdmin", "HotelManager" }.Any(user.IsInRole);

    public static string[]? Departments(ClaimsPrincipal user)
    {
        if (CanManageHotel(user)) return null;
        var departments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string role, params string[] names) { if (user.IsInRole(role)) departments.UnionWith(names); }
        Add("FrontDesk", "FrontDesk", "Front Office");
        Add("Concierge", "Guest Services", "GuestServices", "Concierge");
        Add("Housekeeping", "Housekeeping", "Laundry");
        Add("Maintenance", "Maintenance", "Engineering");
        Add("FnbService", "FoodAndBeverage", "Dining", "Dining / IRD");
        Add("KitchenChef", "FoodAndBeverage", "Dining", "Dining / IRD", "Kitchen");
        Add("Accounts", "Accounts", "Finance");
        Add("Finance", "Accounts", "Finance");
        Add("Spa", "Spa", "Wellness");
        Add("Transport", "Transport");
        Add("Valet", "Valet");
        Add("Laundry", "Laundry");
        return departments.ToArray();
    }

    public static bool CanAccessMobility(ClaimsPrincipal user, bool valet) =>
        CanManageHotel(user) || user.IsInRole("FrontDesk") || user.IsInRole("Concierge") ||
        user.IsInRole(valet ? "Valet" : "Transport");

    public static bool CanReadAttention(ClaimsPrincipal user, string department, string kind)
    {
        var allowed = Departments(user);
        if (allowed == null) return true;
        if (kind is "LaundryCollection" or "LaundryDelivery")
            return allowed.Contains("Laundry");
        return allowed.Contains(department, StringComparer.OrdinalIgnoreCase);
    }

    public static string[] NotificationDepartments(ClaimsPrincipal user)
    {
        var names = (Departments(user) ?? []).Select(d => d.ToLowerInvariant()).ToHashSet();
        if (user.IsInRole("FnbService") || user.IsInRole("KitchenChef")) names.Add("fnb");
        if (user.IsInRole("Concierge")) names.Add("concierge");
        names.Add("all");
        return names.ToArray();
    }
}
