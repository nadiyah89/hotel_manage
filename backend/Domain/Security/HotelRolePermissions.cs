using System.Collections.Frozen;

namespace Dotnetdashboard.Domain.Security;

/// <summary>Characterized role gates. Resource scope and operation rules remain mandatory.</summary>
public static class HotelRolePermissions
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Grants = Build();

    public static bool Has(IEnumerable<string> roles, string permission) =>
        HotelPermissions.IsValid(permission) && Grants.TryGetValue(permission, out var allowed) &&
        HotelRoles.ExpandAliases(roles).Overlaps(allowed);

    private static IReadOnlyDictionary<string, IReadOnlySet<string>> Build()
    {
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        void Add(string code, params string[] roles) => map.Add(code, roles.ToFrozenSet(StringComparer.Ordinal));
        Add(HotelPermissions.PlatformManage, HotelRoles.SharannOSSuperAdmin);
        Add(HotelPermissions.OrganizationManage, HotelRoles.SharannOSSuperAdmin, HotelRoles.ClientAdmin, HotelRoles.TenantAdmin);
        Add(HotelPermissions.StaffRead, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.StaffManage, HotelRoles.Admin);
        Add(HotelPermissions.PropertyRead, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.PropertyConfigure, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.RoomsRead, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.RoomsConfigure, HotelRoles.Admin);
        Add(HotelPermissions.InventoryRead, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.ReservationsRead, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Concierge);
        Add(HotelPermissions.ReservationsManage, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.StaysManage, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.FinanceRead, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Accounts, HotelRoles.Finance);
        Add(HotelPermissions.PurchasesManage, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Accounts);
        Add(HotelPermissions.RefundRequest, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.RefundReview, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Finance);
        Add(HotelPermissions.HousekeepingWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Housekeeping);
        Add(HotelPermissions.HousekeepingInspect, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.MaintenanceWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Maintenance, HotelRoles.Housekeeping);
        Add(HotelPermissions.MaintenanceApprove, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.LaundryWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Housekeeping, HotelRoles.Laundry);
        Add(HotelPermissions.LaundryCatalogManage, HotelRoles.Admin, HotelRoles.PropertyManager);
        Add(HotelPermissions.SpaBook, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Concierge, HotelRoles.Spa);
        Add(HotelPermissions.SpaWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Spa);
        Add(HotelPermissions.SpaCancel, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Concierge, HotelRoles.Spa);
        Add(HotelPermissions.SpaCatalogManage, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.TransportWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Concierge, HotelRoles.Transport);
        Add(HotelPermissions.ValetWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Concierge, HotelRoles.Valet);
        Add(HotelPermissions.GuestServicesWork, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Concierge);
        Add(HotelPermissions.RecoveryAuthorize, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.ReportsOwnerRead, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.ReportsPortfolioExport, HotelRoles.SharannOSSuperAdmin, HotelRoles.ClientAdmin, HotelRoles.TenantAdmin);
        Add(HotelPermissions.AutomationManage, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.DocumentsStaffRead, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.NotificationsRead, HotelRoles.All.ToArray()); // Existing authenticated entry; recipient checks still apply.
        Add(HotelPermissions.AttentionRead, HotelRoles.All.Where(r => r != HotelRoles.User).ToArray());
        foreach (var code in new[] { HotelPermissions.DiningVenueManage, HotelPermissions.DiningMenuManage,
            HotelPermissions.DiningItemEdit, HotelPermissions.DiningPriceEdit })
            Add(code, HotelRoles.Admin, HotelRoles.Manager);
        foreach (var code in new[] { HotelPermissions.DiningItem86, HotelPermissions.DiningKdsUpdate })
            Add(code, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.KitchenChef, HotelRoles.FnbService);
        foreach (var code in new[] { HotelPermissions.DiningOrderCreate, HotelPermissions.DiningOrderDeliver })
            Add(code, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FnbService);
        foreach (var code in new[] { HotelPermissions.DiningBreakfastView, HotelPermissions.DiningBreakfastCharge })
            Add(code, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FnbService, HotelRoles.FrontDesk);
        // Dormant commercial/override constants deliberately receive no invented default grant.
        Add(HotelPermissions.PaymentRecord, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Accounts, HotelRoles.Finance);
        Add(HotelPermissions.ChargeVoid, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.DiscountApply, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.InvoiceIssue, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Accounts, HotelRoles.Finance);
        Add(HotelPermissions.InvoiceReprint, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk, HotelRoles.Accounts, HotelRoles.Finance);
        Add(HotelPermissions.AmendmentRefundStart, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.AmendmentRefundReview, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.Accounts, HotelRoles.Finance);
        Add(HotelPermissions.AmendmentApply, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.AmendmentDecline, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.BreakfastSeat, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FnbService, HotelRoles.FrontDesk);
        Add(HotelPermissions.BreakfastComplimentary, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.BreakfastConfigure, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.MinibarPost, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.AttentionAcknowledge, HotelRoles.All.Where(r => r != HotelRoles.User).ToArray());
        Add(HotelPermissions.AttentionEscalate, HotelRoles.All.Where(r => r != HotelRoles.User).ToArray());
        Add(HotelPermissions.AttentionResolve, HotelRoles.All.Where(r => r != HotelRoles.User).ToArray());
        Add(HotelPermissions.SpaFolioPost, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.TransportFolioPost, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.ValetFolioPost, HotelRoles.Admin, HotelRoles.Manager, HotelRoles.FrontDesk);
        Add(HotelPermissions.DocumentReissue, HotelRoles.Admin, HotelRoles.Manager);
        Add(HotelPermissions.DocumentRevoke, HotelRoles.Admin, HotelRoles.Manager);
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

