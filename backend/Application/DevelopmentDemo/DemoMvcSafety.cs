using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public static class DemoPaymentRequestKey
{
    // Accept the existing Razor pmt-* key and UUIDs. Never synthesize a fresh key on retry.
    public static bool IsValid(string? key) => key != null && System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9_-]{8,100}$");
}

// Registered only in the isolated demo host, before controller activation. Never
// construct a database-backed controller just to tell the user it is unsupported.
public sealed class DemoMvcSafety : IAsyncResourceFilter, IOrderedFilter
{
    public int Order => int.MinValue;
    public static bool Supported(string controller, string action) => controller switch
    {
        "GuestBookings" => action is "Index" or "CreateBooking" or "EditBooking" or "QuickView" or "AssignRoom" or "ConfirmBooking" or "CancelBooking" or "NoShowBooking" or "UpdateStatus",
        "RoomService" => action is "CheckIn" or "Departures" or "ExecuteCheckOut" or "CandidateRooms" or "LookupGuestProfile",
        "Finance" => action is "Index" or "FolioDrawer" or "FolioDrawerByStay" or "RecordPayment" or "PrintInvoice",
        "Dashboard" => action is "Index" or "OmniSearch",
        "Housekeeping" => action is "Index" or "TransitionRoomStatus" or "CreateTask" or "AssignTask" or
            "ReviewMaintenanceRequest" or "CompleteTask" or "InspectTask",
        "FoodOrders" => action is "Index" or "Kds" or "Ird" or "KdsFeed" or "UpdateItemStatus" or "UpdateOrderStatus" or "UpdateStatus" or "PrintTicket" or "BillToFolio",
        "InventoryCalendar" => action == "Index",
        "GuestServices" => action is "Index" or "CreateRequest" or "AcknowledgeRequest" or "AssignRequest" or
            "StartRequest" or "CompleteRequest" or "CancelRequest" or "EscalateRequest" or
            "ReassignDepartment" or "GetRequestDetailsDrawer" or "GetSanitizedStayContext",
        _ => false
    };
    public static ObjectResult Unavailable() => new(new { success = false, mode = "DEVELOPMENT DEMO",
        message = "This operation is unavailable in the isolated demo workspace. No database or external provider was accessed; no operation was performed." }) { StatusCode = 409 };
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor a || !Supported(a.ControllerName, a.ActionName))
        { context.Result = Unavailable(); return; }
        if (a.ControllerName == "Housekeeping")
        { context.Result = await DemoHousekeepingMvc.Handle(context, a.ActionName); return; }
        if (a.ControllerName == "FoodOrders")
        { context.Result = await DemoFoodOrdersMvc.Handle(context, a.ActionName); return; }
        if (a.ControllerName == "InventoryCalendar")
        { context.Result = DemoInventoryCalendarMvc.Handle(context); return; }
        if (a.ControllerName == "GuestServices")
        { context.Result = await DemoGuestServicesMvc.Handle(context, a.ActionName); return; }
        await next();
    }
}

// Replace only DB-dependent RemainingAuthorization filters inside the demo host.
// Existing Authorize, scoped filters and antiforgery remain in force.
public sealed class DemoMvcConvention : IApplicationModelConvention
{
    public void Apply(ApplicationModel model)
    {
        foreach (var controller in model.Controllers)
        foreach (var action in controller.Actions)
        {
            foreach (var filter in action.Filters.OfType<HotelRemainingAuthorizationAttribute>().ToArray())
                action.Filters.Remove(filter);
            if (DemoMvcSafety.Supported(controller.ControllerName, action.ActionName) &&
                (controller.ControllerName == "Dashboard" && action.ActionName == "OmniSearch" ||
                 controller.ControllerName == "Finance" && action.ActionName is "RecordPayment" or "PrintInvoice"))
                action.Filters.Add(new DemoMvcOperationAuthorization());
        }
    }
}

public sealed class DemoMvcOperationAuthorization : IAsyncActionFilter, IOrderedFilter
{
    public int Order => -2100;
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var demo = services.GetRequiredService<IDemoBookingLifecycle>();
        var action = ((ControllerActionDescriptor)context.ActionDescriptor).ActionName;
        var permission = action switch { "RecordPayment" => HotelPermissions.PaymentRecord,
            "PrintInvoice" => HttpMethods.IsGet(context.HttpContext.Request.Method) ? HotelPermissions.InvoiceReprint : HotelPermissions.InvoiceIssue,
            _ => HotelPermissions.ReservationsRead };
        if (!await services.GetRequiredService<IHotelPermissionEvaluator>().HasAsync(context.HttpContext.User, permission, HotelAuthorizationScope.Property(1, 1)))
        { context.Result = new ForbidResult(); return; }
        if (action == "RecordPayment" && context.ActionArguments.TryGetValue("request", out var value) && value is RecordPaymentRequest r)
        {
            if (r.FolioId > 0 && r.StayId > 0 && r.FolioId != r.StayId) { context.Result = new BadRequestObjectResult(new { success = false, message = "Demo stay and folio must identify the same reservation." }); return; }
            var id = demo.ResolveBookingId(r.FolioId > 0 ? r.FolioId : r.StayId);
            if (id == null || !demo.Reservations(DemoSessions.StaffProperty).Any(b => b.Id == id)) { context.Result = new NotFoundResult(); return; }
        }
        if (action == "PrintInvoice" && context.ActionArguments.TryGetValue("folioId", out var folio) && folio is int key &&
            (demo.ResolveBookingId(key) is not string bid || !demo.Reservations(DemoSessions.StaffProperty).Any(b => b.Id == bid)))
        { context.Result = new NotFoundResult(); return; }
        await next();
    }
}
