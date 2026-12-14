using System.Security.Claims;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Dotnetdashboard.Application.Authorization;

public sealed record HotelRemainingPlan(string? Permission, string? Resource = null, string? Argument = null,
    bool RequestedProperty = false, string? Decision = null, string? Alternative = null, string? WritePermission = null);

/// <summary>Explicit operation catalogue. Null permission retains the existing gate, re-evaluated live in scope.</summary>
public static class HotelRemainingPlans
{
    public static HotelRemainingPlan? For(string controller, string action) => controller switch
    {
        "Accounts" => new(HotelPermissions.PurchasesManage, action is "GetPurchaseItems" or "RecordSupplierPayment" ? "Purchase" : null,
            action == "GetPurchaseItems" ? "id" : "purchaseId"),
        "Automation" when action is "ReissueDocumentAccess" or "RevokeDocumentAccess" =>
            new(action == "ReissueDocumentAccess" ? HotelPermissions.DocumentReissue : HotelPermissions.DocumentRevoke, "DocumentArtifact", "id"),
        "Automation" when action is "Templates" or "PreviewTemplate" => null,
        "Automation" => new(HotelPermissions.AutomationManage, action switch { "ToggleRule" => "AutomationRule", "ExecutionTimeline" => "AutomationExecution", "MessageDetails" or "Resend" => "CommunicationMessage", _ => null },
            action == "ToggleRule" ? "ruleId" : action == "Resend" ? "messageId" : "id"),
        "FoodMenu" => new(action switch {
            "SaveDish" or "ToggleAvailable" or "ToggleArchived" => HotelPermissions.DiningItemEdit,
            "QuickUpdatePrice" => HotelPermissions.DiningPriceEdit, "ToggleSoldOut" => HotelPermissions.DiningItem86,
            "SaveVenue" or "ToggleVenueActive" or "SaveVenueSchedule" or "DeleteVenueSchedule" => HotelPermissions.DiningVenueManage,
            "SaveMenu" or "ToggleMenuActive" or "SaveCategory" or "ToggleCategoryActive" or "ReorderCategories" => HotelPermissions.DiningMenuManage,
            _ => null }, action switch {
            "GetDishDetails" or "QuickUpdatePrice" or "ToggleSoldOut" or "ToggleAvailable" or "ToggleArchived" => "FoodItem",
            "GetVenueDetails" or "ToggleVenueActive" => "DiningVenue", "ToggleMenuActive" => "DiningMenu",
            "ToggleCategoryActive" => "MenuCategory", "DeleteVenueSchedule" => "VenueOperatingSchedule", _ => null }, "id"),
        "Profile" or "ServiceCatalog" or "PropertyBookingEnhancements" => new(HotelPermissions.PropertyConfigure, RequestedProperty: true),
        "Management" => new(HotelPermissions.PropertyRead),
        "BreakfastRoster" => action switch {
            "Index" => new(HotelPermissions.DiningBreakfastView),
            "ChargeExtra" => new(HotelPermissions.DiningBreakfastCharge, "CheckIn", "checkInId"),
            "SeatIncluded" => new(HotelPermissions.BreakfastSeat, "CheckIn", "checkInId"),
            "OverrideComplimentary" => new(HotelPermissions.BreakfastComplimentary, "CheckIn", "checkInId"),
            "UpdateSettings" => new(HotelPermissions.BreakfastConfigure),
            _ => null },
        "Housekeeping" => new(action switch {
            "Index" => null,
            "ReviewMaintenanceRequest" => HotelPermissions.MaintenanceApprove,
            _ => HotelPermissions.HousekeepingWork }, action switch {
            "TransitionRoomStatus" or "CreateTask" => "Room", "UpdateTurndown" or "ReviewMaintenanceRequest" => "HousekeepingTask",
            "AcknowledgeGuestRequest" or "AssignGuestRequest" or "StartGuestRequest" or "CompleteGuestRequest" => "GuestServiceRequest", _ => null },
            action is "TransitionRoomStatus" or "CreateTask" ? "roomId" : action is "UpdateTurndown" or "ReviewMaintenanceRequest" ? "taskId" : "requestId",
            Alternative: action is "Index" or "TransitionRoomStatus" or "CreateTask" or "AcknowledgeGuestRequest" or "AssignGuestRequest" or "StartGuestRequest" or "CompleteGuestRequest" ? HotelPermissions.MaintenanceWork : action == "Index" ? HotelPermissions.RoomsRead : null),
        "Laundry" => new(action is "SaveItem" or "ToggleItem" ? HotelPermissions.LaundryCatalogManage : HotelPermissions.LaundryWork,
            action == "ToggleItem" ? "PropertyLaundryItem" : action == "TransitionStatus" ? "LaundryOrder" : null, "id"),
        "LaundryApi" => new(HotelPermissions.LaundryWork, RequestedProperty: true),
        "Spa" => new(action switch {
            "SaveTreatment" or "ToggleTreatment" => HotelPermissions.SpaCatalogManage,
            "Book" or "Index" => HotelPermissions.SpaBook, "CancelOrNoShow" => HotelPermissions.SpaCancel,
            "RecoverFolioPosting" => HotelPermissions.SpaFolioPost, _ => HotelPermissions.SpaWork },
            action == "ToggleTreatment" ? "SpaServiceItem" : action is "StartTreatment" or "CompleteTreatment" or "CancelOrNoShow" or "RecoverFolioPosting" ? "SpaBooking" : null, "id",
            Decision: null),
        "Transport" => new(action == "BillTransportToFolio" ? HotelPermissions.TransportFolioPost : action == "BillValetToFolio" ? HotelPermissions.ValetFolioPost :
            action.Contains("Valet", StringComparison.Ordinal) ? HotelPermissions.ValetWork : action == "Index" || action == "LookupStayDetails" ? null : HotelPermissions.TransportWork,
            action is "RequestValetRetrieval" or "MarkValetInTransit" or "DeliverValetToPorch" or "ReturnValetToGuest" or "BillValetToFolio" or "ValetTicketCard" ? "ValetParkingRecord" :
            action is "StartTransport" or "CompleteTransport" or "BillTransportToFolio" ? "TransportBooking" : action == "LookupStayDetails" ? "CheckIn" : null,
            action == "LookupStayDetails" ? "checkInId" : "id"),
        "Minibar" => new(action == "Index" ? HotelPermissions.FinanceRead : HotelPermissions.MinibarPost),
        "OperationalAttention" => new(action switch { "Index" or "TowerSummary" => HotelPermissions.AttentionRead,
            "Acknowledge" => HotelPermissions.AttentionAcknowledge, "Escalate" => HotelPermissions.AttentionEscalate, "Resolve" => HotelPermissions.AttentionResolve, _ => null },
            action is "Index" or "TowerSummary" ? null : "OperationalAttentionItem", "id",
            Decision: null),
        "Finance" => new(action switch { "RecordPayment" => HotelPermissions.PaymentRecord, "VoidCharge" => HotelPermissions.ChargeVoid,
            "ApplyDiscount" => HotelPermissions.DiscountApply, "PrintInvoice" => HotelPermissions.InvoiceReprint, _ => null },
            action switch { "RecordPayment" => "CheckIn", "VoidCharge" => "FolioItem", _ => "Folio" },
            action switch { "RecordPayment" => "request.StayId", "VoidCharge" => "request.FolioItemId", "ApplyDiscount" => "request.FolioId", _ => "folioId" },
            WritePermission: action == "PrintInvoice" ? HotelPermissions.InvoiceIssue : null),
        "ReservationAmendmentFinance" => new(action switch { "StartRefund" => HotelPermissions.AmendmentRefundStart,
            "CheckRefund" => HotelPermissions.AmendmentRefundReview, "ApplyNoBalanceChange" => HotelPermissions.AmendmentApply,
            "Decline" => HotelPermissions.AmendmentDecline, _ => null }, "ReservationAmendmentRequest", "id"),
        "Dashboard" => new(action switch { "ExportOwnerPortfolio" => HotelPermissions.ReportsPortfolioExport,
            "ReviewPortfolioMaintenance" => HotelPermissions.MaintenanceApprove, "ReviewPortfolioInspection" => HotelPermissions.HousekeepingInspect, _ => null },
            action is "ReviewPortfolioMaintenance" or "ReviewPortfolioInspection" ? "HousekeepingTask" : action == "RoomInspection" ? "Room" : null,
            action == "RoomInspection" ? "roomId" : "taskId", RequestedProperty: true),
        "Notifications" => new(HotelPermissions.NotificationsRead, action == "MarkRead" ? "StaffNotification" : null, "id"),
        _ => null
    };
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HotelRemainingAuthorizationAttribute : Attribute, IAsyncActionFilter, IOrderedFilter
{
    public int Order => -2500;
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action ||
            !HotelAuthorizationRules.TryActor(context.HttpContext.User, out var actor))
        { context.Result = new ForbidResult(); return; }
        var plan = HotelRemainingPlans.For(action.ControllerName, action.ActionName);
        if (plan is null) { context.Result = new ForbidResult(); return; }
        if (plan.WritePermission != null && Microsoft.AspNetCore.Http.HttpMethods.IsPost(context.HttpContext.Request.Method))
            plan = plan with { Permission = plan.WritePermission };
        var services = context.HttpContext.RequestServices;
        var snapshot = await services.GetRequiredService<IHotelAuthorizationSource>().ReadAsync(context.HttpContext.User, context.HttpContext.RequestAborted);
        var scope = await services.GetRequiredService<HotelRemainingResourceGuard>().ResolveAsync(context, plan);
        if (snapshot.ActorId != actor || scope is null || !HotelAuthorizationRules.ResourceExists(snapshot, scope,
            plan.Permission != null && HotelPermissions.AllowsSetup(plan.Permission)))
        { context.Result = new ForbidResult(); return; }
        var roles = HotelRoles.ExpandAliases(snapshot.Grants.Where(g => HotelAuthorizationRules.Matches(g, scope)).SelectMany(g => g.Roles));
        var permissions = snapshot.Grants.Where(g => HotelAuthorizationRules.Matches(g, scope)).SelectMany(g => g.Permissions ?? []).Distinct().ToArray();
        var roleGates = action.ControllerTypeInfo.GetCustomAttributes(true).OfType<IAuthorizeData>()
            .Concat(action.MethodInfo.GetCustomAttributes(true).OfType<IAuthorizeData>()).Where(a => !string.IsNullOrWhiteSpace(a.Roles));
        if (roles.Count == 0 || roleGates.Any(g => !g.Roles!.Split(',').Any(r => roles.Contains(r.Trim()))) ||
            (plan.Permission != null && !await services.GetRequiredService<IHotelPermissionEvaluator>().HasAsync(context.HttpContext.User, plan.Permission,
                plan.Permission == HotelPermissions.ReportsPortfolioExport ? HotelAuthorizationScope.Organization(scope.OrganizationId!.Value) : scope,
                context.HttpContext.RequestAborted) && (plan.Alternative == null ||
                !await services.GetRequiredService<IHotelPermissionEvaluator>().HasAsync(context.HttpContext.User, plan.Alternative, scope, context.HttpContext.RequestAborted))))
        { context.Result = new ForbidResult(); return; }
        context.HttpContext.Items[HotelAuthorizationResource.HttpContextKey] = new HotelAuthorizationResource(scope);
        // Existing action-level department/assignment checks now inspect current scoped roles, not stale ticket claims.
        var identity = context.HttpContext.User.Identity as ClaimsIdentity;
        var claims = context.HttpContext.User.Claims.Where(c => c.Type != ClaimTypes.Role && c.Type != "Permission" &&
            !context.HttpContext.User.Identities.Any(i => c.Type == i.RoleClaimType)).ToList();
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(permissions.Select(p => new Claim("Permission", p)));
        context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, identity?.AuthenticationType ?? "LiveScoped", identity?.NameClaimType ?? ClaimTypes.Name, ClaimTypes.Role));
        await next();
    }
}
