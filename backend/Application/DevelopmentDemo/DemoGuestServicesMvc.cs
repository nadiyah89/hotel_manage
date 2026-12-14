using System.Security.Claims;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.ViewModels.GuestServices;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Dotnetdashboard.Application.DevelopmentDemo;

// Existing Guest Services Razor request queue over the same customer-owned workspace records.
public static class DemoGuestServicesMvc
{
    public static async Task<IActionResult> Handle(ResourceExecutingContext context, string action)
    {
        var c = context.HttpContext;
        var services = c.RequestServices;
        var session = services.GetRequiredService<DemoSessions>().Require(
            c.User.FindFirstValue(DemoSessions.SessionClaim), true);
        DemoSessions.AuthorizeStaff(session, HotelPermissions.GuestServicesWork);
        var state = services.GetRequiredService<DemoWorkspace>();
        var property = DemoSessions.StaffProperty;
        if (action == "GetRequestDetailsDrawer")
        {
            var request = FindRequest(state, property, c.Request.Query["id"]);
            var booking = state.Reservations(property).Single(b => b.Id == request.BookingId);
            var due = request.DueAt ?? DateTimeOffset.UtcNow;
            var remaining = Math.Max(0, (int)(due - DateTimeOffset.UtcNow).TotalMinutes);
            return new JsonResult(new
            {
                id = state.NumericKey(request.Id), roomName = booking.AssignedRooms.FirstOrDefault()?.Split('-').Last() ?? "",
                guestName = booking.Stay.GuestName, request.Category, request.Department, request.Priority,
                status = DisplayStatus(request.Status), request.Description, request.AssignedTo,
                request.ResolutionDetails, targetResolutionMinutes = new GuestRequestSlaOptions().GetTargetMinutes(request.Category, request.Priority),
                createdAt = (request.CreatedAt ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-dd HH:mm:ss"),
                dueAt = due.ToString("yyyy-MM-dd HH:mm:ss"), remainingMinutes = remaining,
                isOverdue = request.Status != "Completed" && due < DateTimeOffset.UtcNow,
                auditLogs = Array.Empty<object>()
            });
        }
        if (action == "GetSanitizedStayContext")
        {
            if (!int.TryParse(c.Request.Query["checkInId"], out var key) || state.ResolveBookingId(key) is not string id)
                throw new DemoFault(404, "stay", "Demo stay not found.");
            var booking = state.Reservations(property).SingleOrDefault(b => b.Id == id && b.Status == "Checked in")
                ?? throw new DemoFault(404, "stay", "Active Demo stay not found in this property.");
            var room = booking.AssignedRooms.FirstOrDefault();
            return new JsonResult(new SanitizedStayContextViewModel
            {
                CheckInId = key, RoomId = room == null ? 0 : state.NumericKey(room),
                RoomName = room?.Split('-').Last() ?? "", GuestName = booking.Stay.GuestName,
                MobileNo = booking.Stay.Phone, Email = booking.Stay.Email,
                CheckInDate = booking.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
                CheckOutDate = booking.Stay.CheckOut.ToDateTime(TimeOnly.MinValue),
                CanViewFinancialProfile = false, TotalLifetimeSpend = null,
                ActiveRequests = state.StaffGuestRequests(property).Where(r => r.BookingId == id)
                    .Select(r => Project(state, r, booking)).ToList()
            });
        }
        if (action != "Index")
        {
            if (!HttpMethods.IsPost(c.Request.Method)) return new StatusCodeResult(405);
            try { await services.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c); }
            catch (AntiforgeryValidationException) { throw new DemoFault(400, "csrf", "Invalid Demo guest-services form token."); }
            var form = await c.Request.ReadFormAsync();
            if (action == "CreateRequest")
            {
                if (!int.TryParse(form["CheckInId"], out var stayKey) || state.ResolveBookingId(stayKey) is not string bookingId)
                    throw new DemoFault(404, "stay", "Demo stay not found.");
                var booking = state.Reservations(property).SingleOrDefault(b => b.Id == bookingId && b.Status == "Checked in")
                    ?? throw new DemoFault(404, "stay", "Active Demo stay not found in this property.");
                if (int.TryParse(form["RoomId"], out var roomKey) && roomKey > 0 &&
                    (state.ResolveRoomId(roomKey) is not string roomId || !booking.AssignedRooms.Contains(roomId)))
                    throw new DemoFault(403, "room", "Room does not belong to this Demo stay.");
                state.CreateStaffGuestRequest(property, bookingId, form["Category"].ToString(),
                    form["Priority"].ToString(), form["Description"].ToString());
            }
            else
            {
                var key = action == "ReassignDepartment" ? form["RequestId"] : form["id"];
                var request = FindRequest(state, property, key);
                switch (action)
                {
                    case "AcknowledgeRequest": state.StaffGuestRequestOperation(property, request.Id, "acknowledge"); break;
                    case "AssignRequest": state.StaffGuestRequestOperation(property, request.Id, "assign", form["assignedTo"]); break;
                    case "StartRequest": state.StaffGuestRequestOperation(property, request.Id, "start"); break;
                    case "CompleteRequest": state.StaffGuestRequestOperation(property, request.Id, "complete", form["resolutionDetails"]); break;
                    case "CancelRequest": state.StaffGuestRequestOperation(property, request.Id, "cancel", form["reason"]); break;
                    case "EscalateRequest": state.StaffGuestRequestOperation(property, request.Id, "escalate", form["reason"]); break;
                    case "ReassignDepartment": state.ReassignGuestRequest(property, request.Id,
                        form["TargetDepartment"].ToString(), form["Reason"].ToString()); break;
                    default: return new StatusCodeResult(409);
                }
            }
            return new RedirectToActionResult("Index", "GuestServices", new { tab = "requests" });
        }

        var bookings = state.Reservations(property).ToDictionary(b => b.Id);
        var all = state.StaffGuestRequests(property);
        var query = c.Request.Query;
        var requested = all.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(query["dept"])) requested = requested.Where(r => r.Department == query["dept"]);
        if (query["status"] == "Active") requested = requested.Where(r => r.Status is not ("Completed" or "Cancelled"));
        else if (!string.IsNullOrWhiteSpace(query["status"])) requested = requested.Where(r => DisplayStatus(r.Status) == query["status"]);
        if (!string.IsNullOrWhiteSpace(query["priority"])) requested = requested.Where(r => r.Priority == query["priority"]);
        if (query["sla"] == "at-risk") requested = requested.Where(r => r.DueAt <= DateTimeOffset.UtcNow.AddMinutes(5) && r.Status is not ("Completed" or "Cancelled"));
        var activeStays = bookings.Values.Where(b => b.Status == "Checked in")
            .Select(b => new ActiveStayOptionViewModel
            {
                CheckInId = state.NumericKey(b.Id), RoomId = b.AssignedRooms.Length == 0 ? 0 : state.NumericKey(b.AssignedRooms[0]),
                RoomName = b.AssignedRooms.FirstOrDefault()?.Split('-').Last() ?? "", GuestName = b.Stay.GuestName,
                CheckInDate = b.Stay.CheckIn.ToDateTime(TimeOnly.MinValue),
                CheckOutDate = b.Stay.CheckOut.ToDateTime(TimeOnly.MinValue)
            }).ToList();
        var sla = new GuestRequestSlaOptions();
        var model = new GuestServicesDashboardViewModel
        {
            Settings = new PropertyFeatureSettings(), ActiveTab = string.IsNullOrWhiteSpace(query["tab"]) ? "requests" : query["tab"].ToString(),
            Requests = requested.OrderBy(r => r.DueAt).Take(100).Select(r => Project(state, r, bookings[r.BookingId])).ToList(),
            ActiveRequestsCount = all.Count(r => r.Status is not ("Completed" or "Cancelled")),
            SlaAtRiskOrOverdueCount = all.Count(r => r.Status is not ("Completed" or "Cancelled") && r.DueAt <= DateTimeOffset.UtcNow.AddMinutes(5)),
            FilterDepartment = query["dept"], FilterStatus = query["status"], FilterPriority = query["priority"],
            ActiveStays = activeStays,
            RequestServices = GuestRequestCategory.All.Select((category, i) => new PropertyServiceCatalogItem
            {
                Id = i + 1, PropertyId = 1, Code = category, ServiceCategory = category,
                DisplayName = category, SlaMinutes = sla.GetTargetMinutes(category, "Normal"), IsEnabled = true
            }).ToList(),
            CurrentUserRole = session.Role,
            IsAdminOrManager = HotelRoleAccess.CanManageHotel(c.User), CanManageCompensation = false
        };
        var data = new ViewDataDictionary<GuestServicesDashboardViewModel>(
            services.GetRequiredService<IModelMetadataProvider>(), context.ModelState) { Model = model };
        data["FilterSla"] = query["sla"].ToString();
        return new ViewResult
        {
            ViewName = "~/Views/GuestServices/Index.cshtml", ViewData = data,
            TempData = new TempDataDictionary(c, services.GetRequiredService<ITempDataProvider>())
        };
    }

    private static DemoGuestRequest FindRequest(DemoWorkspace state, string property, string? key)
    {
        if (!int.TryParse(key, out var numeric)) throw new DemoFault(404, "request", "Demo request not found.");
        return state.StaffGuestRequests(property).SingleOrDefault(r => state.NumericKey(r.Id) == numeric)
            ?? throw new DemoFault(404, "request", "Demo request not found in this property.");
    }

    private static string DisplayStatus(string status) => status switch
    {
        "Open" => "New", "In progress" => "InProgress", _ => status
    };

    private static GuestServiceRequestItemViewModel Project(DemoWorkspace state, DemoGuestRequest request, DemoBookingRecord booking)
    {
        var due = request.DueAt ?? DateTimeOffset.UtcNow;
        var created = request.CreatedAt ?? DateTimeOffset.UtcNow;
        var closed = request.Status is "Completed" or "Cancelled";
        return new GuestServiceRequestItemViewModel
        {
            Id = state.NumericKey(request.Id), RoomId = booking.AssignedRooms.Length == 0 ? null : state.NumericKey(booking.AssignedRooms[0]),
            RoomName = booking.AssignedRooms.FirstOrDefault()?.Split('-').Last() ?? "",
            CheckInId = state.NumericKey(booking.Id), GuestName = booking.Stay.GuestName,
            Category = request.Category, Department = request.Department, Description = request.Description,
            Priority = request.Priority, Status = DisplayStatus(request.Status), AssignedTo = request.AssignedTo,
            ResolutionDetails = request.ResolutionDetails,
            TargetResolutionMinutes = new GuestRequestSlaOptions().GetTargetMinutes(request.Category, request.Priority),
            CreatedAt = created.UtcDateTime, DueAt = due.UtcDateTime,
            AcknowledgedAt = request.AcknowledgedAt?.UtcDateTime, StartedAt = request.StartedAt?.UtcDateTime,
            CompletedAt = request.CompletedAt?.UtcDateTime, EscalationLevel = request.EscalationLevel,
            MinutesRemaining = closed ? 0 : Math.Max(0, (int)(due - DateTimeOffset.UtcNow).TotalMinutes),
            IsOverdue = !closed && due < DateTimeOffset.UtcNow,
            IsAtRisk = !closed && due <= DateTimeOffset.UtcNow.AddMinutes(5)
        };
    }
}
