namespace Dotnetdashboard.Application.Identity;

public static class StaffMobileAuthentication
{
    public const string Scheme = "StaffMobileBearer";

    // Preserve the existing mobile staff allowlist, adding only the two compatible primary identifiers.
    public static bool IsSupportedRole(string role) => role is
        "SharannOSSuperAdmin" or "ClientAdmin" or "TenantAdmin" or "PropertyManager" or
        "Admin" or "Manager" or "FrontDesk" or "Housekeeping" or "OrganizationAdmin" or "HotelManager";
}
