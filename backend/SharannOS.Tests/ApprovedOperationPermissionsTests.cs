using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;

namespace SharannOS.Tests;

public sealed class ApprovedOperationPermissionsTests
{
    public static IEnumerable<object[]> Cases()
    {
        yield return new object[] { "Finance", "RecordPayment", HotelPermissions.PaymentRecord, "Admin,Manager,FrontDesk,Accounts,Finance" };
        yield return new object[] { "Finance", "VoidCharge", HotelPermissions.ChargeVoid, "Admin,Manager" };
        yield return new object[] { "Finance", "ApplyDiscount", HotelPermissions.DiscountApply, "Admin,Manager" };
        yield return new object[] { "Finance", "PrintInvoice", HotelPermissions.InvoiceReprint, "Admin,Manager,FrontDesk,Accounts,Finance" };
        yield return new object[] { "ReservationAmendmentFinance", "StartRefund", HotelPermissions.AmendmentRefundStart, "Admin,Manager" };
        yield return new object[] { "ReservationAmendmentFinance", "CheckRefund", HotelPermissions.AmendmentRefundReview, "Admin,Manager,Accounts,Finance" };
        yield return new object[] { "ReservationAmendmentFinance", "ApplyNoBalanceChange", HotelPermissions.AmendmentApply, "Admin,Manager" };
        yield return new object[] { "ReservationAmendmentFinance", "Decline", HotelPermissions.AmendmentDecline, "Admin,Manager" };
        yield return new object[] { "BreakfastRoster", "SeatIncluded", HotelPermissions.BreakfastSeat, "Admin,Manager,FnbService,FrontDesk" };
        yield return new object[] { "BreakfastRoster", "OverrideComplimentary", HotelPermissions.BreakfastComplimentary, "Admin,Manager" };
        yield return new object[] { "BreakfastRoster", "UpdateSettings", HotelPermissions.BreakfastConfigure, "Admin,Manager" };
        yield return new object[] { "Minibar", "PostCharge", HotelPermissions.MinibarPost, "Admin,Manager,FrontDesk" };
        yield return new object[] { "OperationalAttention", "Acknowledge", HotelPermissions.AttentionAcknowledge, "ALL_STAFF" };
        yield return new object[] { "OperationalAttention", "Escalate", HotelPermissions.AttentionEscalate, "ALL_STAFF" };
        yield return new object[] { "OperationalAttention", "Resolve", HotelPermissions.AttentionResolve, "ALL_STAFF" };
        yield return new object[] { "Spa", "RecoverFolioPosting", HotelPermissions.SpaFolioPost, "Admin,Manager" };
        yield return new object[] { "Transport", "BillTransportToFolio", HotelPermissions.TransportFolioPost, "Admin,Manager,FrontDesk" };
        yield return new object[] { "Transport", "BillValetToFolio", HotelPermissions.ValetFolioPost, "Admin,Manager,FrontDesk" };
    }
    [Theory]
    [MemberData(nameof(Cases))]
    public void AllEighteenPlansEnforceApprovedRolesAndActiveScope(string controller, string action, string permission, string allowed)
    {
        var plan = HotelRemainingPlans.For(controller, action)!;
        Assert.Equal(permission, plan.Permission);
        Assert.Null(plan.Decision);
        Assert.NotEqual(HotelPermissions.FinanceRead, permission);
        foreach (var role in HotelRoles.All)
        {
            var canonical = role switch {
                "Owner" or "ClientAdmin" or "TenantAdmin" or "OrganizationAdmin" => "Admin",
                "PropertyManager" or "HotelManager" => "Manager", _ => role };
            var expected = allowed == "ALL_STAFF" ? role != "User" : allowed.Split(',').Contains(canonical);
            Assert.Equal(expected, HotelRolePermissions.Has([role], permission));
            var p = HotelAuthorizationScope.Property(1, 11);
            var snapshot = new HotelAuthorizationSnapshot("staff", true,
                [new(1, true), new(2, true)], [new(1, 11, true), new(1, 12, true), new(2, 21, true)],
                [new(p, [role])]);
            Assert.Equal(expected, HotelAuthorizationRules.Has(snapshot, permission, p));
            Assert.False(HotelAuthorizationRules.Has(snapshot, permission, HotelAuthorizationScope.Property(1, 12)));
            Assert.False(HotelAuthorizationRules.Has(snapshot, permission, HotelAuthorizationScope.Property(2, 21)));
            Assert.False(HotelAuthorizationRules.Has(snapshot with { IsActive = false }, permission, p));
        }
    }
    [Fact]
    public void FinanceCannotAcquireBookingMutationThroughRefundReviewOrDormantClaims()
    {
        var p = HotelAuthorizationScope.Property(1, 11);
        var snapshot = new HotelAuthorizationSnapshot("staff", true, [new(1, true)], [new(1, 11, true)],
            [new(p, ["Finance"], [HotelPermissions.AmendmentApply, HotelPermissions.AmendmentRefundStart])]);
        Assert.True(HotelAuthorizationRules.Has(snapshot, HotelPermissions.AmendmentRefundReview, p));
        Assert.False(HotelAuthorizationRules.Has(snapshot, HotelPermissions.AmendmentApply, p));
        Assert.False(HotelAuthorizationRules.Has(snapshot, HotelPermissions.AmendmentRefundStart, p));
        Assert.False(HotelAuthorizationRules.Has(snapshot, HotelPermissions.AmendmentDecline, p));
    }
}
