using System.Security.Claims;
using System.Text.Json;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Dining;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Dotnetdashboard.Application.DevelopmentDemo;

// Uses existing FoodOrders Razor views without constructing the EF controller.
public static class DemoFoodOrdersMvc
{
    public static async Task<IActionResult> Handle(ResourceExecutingContext context, string action)
    {
        var c = context.HttpContext;
        var services = c.RequestServices;
        var sessions = services.GetRequiredService<DemoSessions>();
        var session = sessions.Require(c.User.FindFirstValue(DemoSessions.SessionClaim), true);
        var state = services.GetRequiredService<DemoWorkspace>();
        var orders = state.StaffDiningOrders(DemoSessions.StaffProperty);
        var bookings = state.Reservations(DemoSessions.StaffProperty).ToDictionary(b => b.Id);

        if (action is "UpdateItemStatus" or "UpdateOrderStatus" or "UpdateStatus" or "BillToFolio")
        {
            if (!HttpMethods.IsPost(c.Request.Method)) return new StatusCodeResult(405);
            await CheckAntiforgery(c, services);
            int key;
            string status;
            if (action is "UpdateStatus" or "BillToFolio")
            {
                var form = await c.Request.ReadFormAsync();
                if (!int.TryParse(form[action == "BillToFolio" ? "orderId" : "id"], out key))
                    throw new DemoFault(400, "order", "Invalid Demo order number.");
                status = action == "BillToFolio" ? "BilledToRoom" : form["status"].ToString();
            }
            else
            {
                using var json = await JsonDocument.ParseAsync(c.Request.Body);
                var root = json.RootElement;
                var name = action == "UpdateItemStatus" ? "itemId" : "orderId";
                if (!root.TryGetProperty(name, out var idElement) || !idElement.TryGetInt32(out key) ||
                    !root.TryGetProperty("targetStatus", out var statusElement))
                    throw new DemoFault(400, "order", "Invalid Demo kitchen status payload.");
                status = statusElement.GetString() ?? "";
            }
            var permission = status is "OutForDelivery" or "Delivered" or "BilledToRoom" ? HotelPermissions.DiningOrderDeliver : HotelPermissions.DiningKdsUpdate;
            DemoSessions.AuthorizeStaff(session, permission);
            var id = state.ResolveDiningOrderId(key) ?? throw new DemoFault(404, "order", "Demo order not found.");
            var result = action == "BillToFolio" ? state.BillDiningOrderToFolio(DemoSessions.StaffProperty, id) :
                state.AdvanceDiningOrder(DemoSessions.StaffProperty, id, status == "Ordered" ? "New" : status);
            return action is "UpdateStatus" or "BillToFolio" ? new RedirectToActionResult("Index", "FoodOrders", null) :
                new JsonResult(action == "UpdateItemStatus" ? new { success = true, itemId = key, itemStatus = result.Status, orderStatus = result.Status } :
                    new { success = true, orderId = key, orderStatus = result.Status });
        }

        DemoSessions.AuthorizeStaff(session, action == "Ird" ? HotelPermissions.DiningOrderDeliver : HotelPermissions.DiningKdsUpdate);
        var tickets = orders.Select(o => Ticket(state, o, bookings[o.BookingId])).ToList();
        if (action == "KdsFeed")
            return new JsonResult(new
            {
                serverTime = DateTime.UtcNow.ToString("o"), totalActive = tickets.Count(t => t.Status is not ("Delivered" or "BilledToRoom")),
                preparing = tickets.Count(t => t.Status == "Preparing"), ready = tickets.Count(t => t.Status == "Ready"),
                overdue = tickets.Count(t => t.SlaStatus is "Overdue" or "Critical"),
                tickets = tickets.Where(t => t.Status is not ("Delivered" or "BilledToRoom")).Select(t => new
                {
                    t.OrderId, t.OrderNumber, t.RoomName, t.TableNumber, t.GuestName, t.VenueName,
                    t.OrderType, t.Status, t.ElapsedMinutes, t.TargetPrepMinutes, t.SlaStatus,
                    t.IsVip, t.AssignedRunnerName, t.CanDispatch, t.HasAllergens, t.CombinedAllergens,
                    Items = t.Items.Select(i => new { i.Id, i.ItemName, i.Quantity, i.KitchenStatus,
                        i.KitchenStation, i.CourseType, i.SpecialInstructions, FoodType = i.BaseFoodType.ToString(),
                        i.IsVegetarian, i.IsNonVegetarian, i.ContainsEgg, i.IsJain, i.IsVegan,
                        i.DeclaredAllergens, Modifiers = Array.Empty<string>() })
                }), trayQueueCount = 0
            });
        if (action == "PrintTicket")
        {
            if (!int.TryParse(c.Request.Query["id"], out var key) &&
                !int.TryParse(context.RouteData.Values["id"]?.ToString(), out key))
                throw new DemoFault(400, "order", "Invalid Demo order number.");
            var ticket = tickets.SingleOrDefault(t => t.OrderId == key) ?? throw new DemoFault(404, "order", "Demo ticket not found.");
            return View(context, "PrintTicket", ticket);
        }
        if (action == "Kds")
            return View(context, "Kds", new KdsWorkspaceViewModel
            {
                CurrentBusinessDate = state.Today().ToString("yyyy-MM-dd"),
                ActiveTickets = tickets.Where(t => t.Status is not ("Delivered" or "BilledToRoom")).ToList(),
                Stations = ["Main Kitchen"], CanUpdateKds = Can(session, HotelPermissions.DiningKdsUpdate),
                CanDeliverOrders = Can(session, HotelPermissions.DiningOrderDeliver)
            });
        if (action == "Ird")
            return View(context, "Ird", new IrdWorkspaceViewModel
            {
                CurrentBusinessDate = state.Today().ToString("yyyy-MM-dd"),
                NewOrders = tickets.Where(t => t.Status == "New").ToList(),
                KitchenPrepOrders = tickets.Where(t => t.Status is "Accepted" or "Preparing").ToList(),
                ReadyAtPassOrders = tickets.Where(t => t.Status == "Ready").ToList(),
                OutForDeliveryOrders = tickets.Where(t => t.Status == "OutForDelivery").ToList(),
                DeliveredTodayOrders = tickets.Where(t => t.Status == "Delivered").ToList(),
                CanDeliverOrders = Can(session, HotelPermissions.DiningOrderDeliver)
            });
        return View(context, "Index", orders.Select(o => Order(state, o, bookings[o.BookingId])).ToList());
    }

    private static KdsTicketViewModel Ticket(DemoWorkspace state, DemoDiningOrder order, DemoBookingRecord booking)
    {
        var key = state.NumericKey(order.Id);
        var price = order.TotalMinor / (100m * order.Quantity);
        return new KdsTicketViewModel
        {
            OrderId = key, PropertyId = 1, RoomName = booking.AssignedRooms.FirstOrDefault()?.Split('-').Last() ?? "",
            GuestName = booking.Stay.GuestName, VenueName = "In-Room Dining", OrderType = "Room Service",
            Status = order.Status, CreatedAt = order.CreatedAtUtc?.UtcDateTime ?? DateTime.UtcNow,
            Items = [new KdsItemViewModel { Id = key, FoodOrderId = key, ItemName = order.ItemName,
                Quantity = order.Quantity, Price = price, KitchenStation = "Main Kitchen",
                KitchenStatus = order.Status switch { "New" or "Accepted" => "Queued", "Preparing" => "Preparing", _ => "Ready" } }]
        };
    }

    private static FoodOrder Order(DemoWorkspace state, DemoDiningOrder order, DemoBookingRecord booking)
    {
        var key = state.NumericKey(order.Id);
        return new FoodOrder
        {
            Id = key, PropertyId = 1, GuestName = booking.Stay.GuestName,
            MobileNo = booking.Stay.Phone, RoomName = booking.AssignedRooms.FirstOrDefault()?.Split('-').Last() ?? "",
            Status = order.Status, CreatedAt = order.CreatedAtUtc?.UtcDateTime ?? DateTime.UtcNow,
            SubTotal = order.TotalMinor / 100m, TotalAmount = order.TotalMinor / 100m,
            PaymentStatus = order.Status is "Delivered" or "BilledToRoom" ? "BilledToRoom" : "Pending",
            PaymentMethod = "DEMO — no real payment",
            Items = [new FoodOrderItem { Id = key, FoodOrderId = key, ItemName = order.ItemName,
                Quantity = order.Quantity, Price = order.TotalMinor / (100m * order.Quantity),
                Amount = order.TotalMinor / 100m }]
        };
    }

    private static bool Can(DemoSession session, string permission)
    {
        try { DemoSessions.AuthorizeStaff(session, permission); return true; }
        catch (DemoFault) { return false; }
    }

    private static async Task CheckAntiforgery(HttpContext c, IServiceProvider services)
    {
        try { await services.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c); }
        catch (AntiforgeryValidationException) { throw new DemoFault(400, "csrf", "Invalid Demo dining form token."); }
    }

    private static ViewResult View(ResourceExecutingContext context, string name, object model)
    {
        var c = context.HttpContext;
        var services = c.RequestServices;
        var data = new ViewDataDictionary(services.GetRequiredService<IModelMetadataProvider>(), context.ModelState) { Model = model };
        return new ViewResult
        {
            ViewName = "~/Views/FoodOrders/" + name + ".cshtml", ViewData = data,
            TempData = new TempDataDictionary(c, services.GetRequiredService<ITempDataProvider>())
        };
    }
}
