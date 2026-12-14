using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using System.Text.Json;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Application.Restaurant;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Dining;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers
{
    [Authorize(Roles = "Admin,Manager,FnbService,KitchenChef,FrontDesk,OrganizationAdmin,HotelManager")]
    [HotelScopedEndpoint(HotelPermissions.DiningKdsUpdate, HotelEndpointTarget.CurrentProperty, AlternativePermission = HotelPermissions.FinanceRead)]
    public class FoodOrdersController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly RoomServiceWorkflowService _roomServiceWorkflow;
        private readonly INightAuditService _nightAuditService;
        private readonly IAuthorizationService _authorizationService;
        private readonly GuestRequestService? _guestRequestService;
        private readonly ITenantContext? _tenantContext;

        public FoodOrdersController(
            ApplicationDbContext context,
            RoomServiceWorkflowService roomServiceWorkflow,
            INightAuditService nightAuditService,
            IAuthorizationService authorizationService,
            GuestRequestService? guestRequestService = null,
            ITenantContext? tenantContext = null)
        {
            _context = context;
            _roomServiceWorkflow = roomServiceWorkflow;
            _nightAuditService = nightAuditService;
            _authorizationService = authorizationService;
            _guestRequestService = guestRequestService;
            _tenantContext = tenantContext;
        }

        public async Task<IActionResult> Index()
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var orders = await _context.FoodOrders
                .Include(order => order.Items)
                .Where(order => order.PropertyId == propertyId)
                .OrderByDescending(order => order.CreatedAt)
                .ToListAsync();

            return View(orders);
        }

        // =========================================================================
        // KDS Command Center (/FoodOrders/Kds)
        // =========================================================================
        [HttpGet]
        [Authorize(Roles = "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
        public async Task<IActionResult> Kds(string? station = "All", int? venueId = null)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var canUpdate = (await _authorizationService.AuthorizeAsync(User, "Dining.Kds.Update")).Succeeded;
            var canDeliver = (await _authorizationService.AuthorizeAsync(User, "Dining.Order.Deliver")).Succeeded;

            var bizDateObj = await _nightAuditService.GetCurrentBusinessDateAsync();
            var bizDateStr = bizDateObj.CurrentBusinessDate.ToString("yyyy-MM-dd");

            var venues = await _context.DiningVenues.Where(v => v.PropertyId == propertyId && v.IsActive).OrderBy(v => v.SortOrder).ToListAsync();

            var tickets = await BuildKdsTicketsAsync(station, venueId, propertyId);

            // Discovered stations from actual menu configuration
            var configuredStations = await _context.FoodItems
                .Where(f => !string.IsNullOrEmpty(f.KitchenStation) &&
                            (!f.VenueId.HasValue || _context.DiningVenues.Any(v => v.Id == f.VenueId.Value && v.PropertyId == propertyId)))
                .Select(f => f.KitchenStation.Trim())
                .Distinct()
                .ToListAsync();

            var defaultStations = new[] { "Indian", "Tandoor", "Main Kitchen", "Pantry", "Bakery", "Bar" };
            var allStations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in defaultStations) allStations.Add(s);
            foreach (var s in configuredStations) allStations.Add(s);

            var vm = new KdsWorkspaceViewModel
            {
                SelectedStation = string.IsNullOrWhiteSpace(station) ? "All" : station.Trim(),
                SelectedVenueId = venueId,
                CurrentBusinessDate = bizDateStr,
                Venues = venues,
                Stations = allStations.OrderBy(s => s).ToList(),
                ActiveTickets = tickets,
                CanUpdateKds = canUpdate,
                CanDeliverOrders = canDeliver
            };

            return View(vm);
        }

        // =========================================================================
        // IRD Workspace (/FoodOrders/Ird)
        // =========================================================================
        [HttpGet]
        [Authorize(Roles = "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
        public async Task<IActionResult> Ird()
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var canDeliver = (await _authorizationService.AuthorizeAsync(User, "Dining.Order.Deliver")).Succeeded;
            var bizDateObj = await _nightAuditService.GetCurrentBusinessDateAsync();
            var bizDateStr = bizDateObj.CurrentBusinessDate.ToString("yyyy-MM-dd");

            var allTickets = (await BuildKdsTicketsAsync("All", null, propertyId))
                .Where(t => t.IsInRoomDining)
                .ToList();

            var newOrders = allTickets.Where(t => t.Status == "Ordered" || t.Status == "New").ToList();
            var kitchenPrep = allTickets.Where(t => t.Status == "Accepted" || t.Status == "Preparing").ToList();
            var readyAtPass = allTickets.Where(t => t.Status == "Ready").ToList();
            var outForDelivery = allTickets.Where(t => t.Status == "OutForDelivery").ToList();
            var deliveredToday = allTickets.Where(t => t.Status == "Delivered" || t.Status == "BilledToRoom").Take(15).ToList();

            var trayOrders = (await _roomServiceWorkflow.GetTrayClearanceQueueAsync())
                .Where(o => o.PropertyId == propertyId)
                .ToList();

            var irdRequests = await _context.GuestServiceRequests
                .AsNoTracking()
                .Where(r => r.Department == "InRoomDining" &&
                            GuestRequestStatus.ActiveStatuses.Contains(r.Status) &&
                            ((r.CheckInId.HasValue && _context.CheckIns.Any(s => s.Id == r.CheckInId.Value && s.PropertyId == propertyId)) ||
                             (r.RoomId.HasValue && _context.Room.Any(room => room.ID == r.RoomId.Value && room.PropertyId == propertyId))))
                .OrderBy(r => r.DueAt)
                .ToListAsync();
            ViewBag.IrdGuestRequests = irdRequests;

            var vm = new IrdWorkspaceViewModel
            {
                CurrentBusinessDate = bizDateStr,
                NewOrders = newOrders,
                KitchenPrepOrders = kitchenPrep,
                ReadyAtPassOrders = readyAtPass,
                OutForDeliveryOrders = outForDelivery,
                DeliveredTodayOrders = deliveredToday,
                TrayClearanceOrders = trayOrders,
                CanDeliverOrders = canDeliver
            };

            return View(vm);
        }

        // =========================================================================
        // Lightweight Live JSON Feed (/FoodOrders/KdsFeed)
        // =========================================================================
        [HttpGet]
        [Authorize(Roles = "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
        public async Task<IActionResult> KdsFeed(string? station = "All", int? venueId = null)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var tickets = await BuildKdsTicketsAsync(station, venueId, propertyId);
            var trayOrders = (await _roomServiceWorkflow.GetTrayClearanceQueueAsync())
                .Where(o => o.PropertyId == propertyId)
                .ToList();

            var response = new
            {
                serverTime = DateTime.UtcNow.ToString("o"),
                totalActive = tickets.Count,
                preparing = tickets.Count(t => t.Status == "Preparing"),
                ready = tickets.Count(t => t.Status == "Ready"),
                overdue = tickets.Count(t => t.SlaStatus == "Overdue" || t.SlaStatus == "Critical"),
                tickets = tickets.Select(t => new
                {
                    t.OrderId,
                    t.OrderNumber,
                    t.RoomName,
                    t.TableNumber,
                    t.GuestName,
                    t.VenueName,
                    t.OrderType,
                    t.Status,
                    t.ElapsedMinutes,
                    t.TargetPrepMinutes,
                    t.SlaStatus,
                    t.IsVip,
                    t.AssignedRunnerName,
                    t.CanDispatch,
                    t.HasAllergens,
                    CombinedAllergens = t.CombinedAllergens,
                    Items = t.Items.Select(i => new
                    {
                        i.Id,
                        i.ItemName,
                        i.Quantity,
                        i.KitchenStatus,
                        i.KitchenStation,
                        i.CourseType,
                        i.SpecialInstructions,
                        FoodType = i.BaseFoodType.ToString(),
                        i.IsVegetarian,
                        i.IsNonVegetarian,
                        i.ContainsEgg,
                        i.IsJain,
                        i.IsVegan,
                        i.DeclaredAllergens,
                        Modifiers = i.Modifiers.Select(m => $"{m.OptionName} ({(m.PriceDelta >= 0 ? "+" : "")}Rs. {m.PriceDelta:N0})")
                    })
                }),
                trayQueueCount = trayOrders.Count
            };

            return Json(response);
        }

        // =========================================================================
        // Item-Level Status Transition (Kitchen Station Action)
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.DiningKdsUpdate, HotelEndpointTarget.FoodOrderItem, "req.ItemId")]
        public async Task<IActionResult> UpdateItemStatus([FromBody] UpdateItemStatusRequest req)
        {
            var authResult = await _authorizationService.AuthorizeAsync(User, "Dining.Kds.Update");
            if (!authResult.Succeeded)
            {
                return StatusCode(403, new { error = "Unauthorized: Dining.Kds.Update policy required." });
            }

            if (req == null || req.ItemId <= 0 || string.IsNullOrWhiteSpace(req.TargetStatus))
            {
                return BadRequest(new { error = "Invalid item status transition payload." });
            }

            var actor = User.Identity?.Name ?? "StationChef";
            var (err, newItemStatus, newOrderStatus) = await _roomServiceWorkflow.TransitionItemStatusAsync(req.ItemId, req.TargetStatus, actor, await GetCurrentPropertyIdAsync());

            if (err != null)
            {
                return BadRequest(new { error = err });
            }

            return Json(new { success = true, itemId = req.ItemId, itemStatus = newItemStatus, orderStatus = newOrderStatus });
        }

        // =========================================================================
        // Master Order Transition (Accept, Dispatch, Deliver, Cancel)
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.DiningKdsUpdate, HotelEndpointTarget.FoodOrder, "req.OrderId", FoodStatusArgument = "req.TargetStatus")]
        public async Task<IActionResult> UpdateOrderStatus([FromBody] UpdateOrderStatusRequest req)
        {
            if (req == null || req.OrderId <= 0 || string.IsNullOrWhiteSpace(req.TargetStatus))
            {
                return BadRequest(new { error = "Invalid order status payload." });
            }

            var target = req.TargetStatus.Trim();
            var transitionAuthorization = await AuthorizeTransitionAsync(target);
            if (!transitionAuthorization.Succeeded) return Forbid();

            var actor = User.Identity?.Name ?? "Staff";
            var err = await _roomServiceWorkflow.TransitionOrderStatusAsync(req.OrderId, target, actor, req.RunnerName, await GetCurrentPropertyIdAsync());

            if (err != null)
            {
                return BadRequest(new { error = err });
            }

            return Json(new { success = true, orderId = req.OrderId, orderStatus = target });
        }

        // =========================================================================
        // Tray Pickup & Collection Lifecycle
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.DiningOrderDeliver, HotelEndpointTarget.FoodOrder, "req.OrderId")]
        public async Task<IActionResult> UpdateTrayStatus([FromBody] UpdateTrayStatusRequest req)
        {
            if (req == null || req.OrderId <= 0 || string.IsNullOrWhiteSpace(req.Action))
            {
                return BadRequest(new { error = "Invalid tray action payload." });
            }

            var actor = User.Identity?.Name ?? "Houseman";

            if (req.Action.Equals("Collect", StringComparison.OrdinalIgnoreCase))
            {
                var err = await _roomServiceWorkflow.MarkTrayCollectedAsync(req.OrderId, actor, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });
            }
            else if (req.Action.Equals("Request", StringComparison.OrdinalIgnoreCase))
            {
                var err = await _roomServiceWorkflow.RequestTrayPickupAsync(req.OrderId, actor, await GetCurrentPropertyIdAsync());
                if (err != null) return BadRequest(new { error = err });
            }

            return Json(new { success = true, orderId = req.OrderId, action = req.Action });
        }

        // =========================================================================
        // Print-friendly Thermal Kitchen Ticket (80mm)
        // =========================================================================
        [HttpGet]
        [Authorize(Roles = "Admin,Manager,KitchenChef,FnbService,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.DiningKdsUpdate, HotelEndpointTarget.FoodOrder, "id")]
        public async Task<IActionResult> PrintTicket(int id)
        {
            var propertyId = await GetCurrentPropertyIdAsync();
            var order = await _context.FoodOrders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.PropertyId == propertyId);

            if (order == null) return NotFound("Food order not found.");

            var tickets = await BuildKdsTicketsAsync("All", null, propertyId);
            var ticket = tickets.FirstOrDefault(t => t.OrderId == id);

            if (ticket == null)
            {
                // Fallback direct build if closed order
                ticket = new KdsTicketViewModel
                {
                    OrderId = order.Id,
                    RoomName = order.RoomName,
                    GuestName = order.GuestName,
                    Status = order.Status,
                    CreatedAt = order.CreatedAt,
                    Notes = order.Notes
                };
            }

            return View(ticket);
        }

        // =========================================================================
        // Legacy Form POST fallback
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.DiningKdsUpdate, HotelEndpointTarget.FoodOrder, "id", FoodStatusArgument = "status")]
        public async Task<IActionResult> UpdateStatus(int id, string status)
        {
            var transitionAuthorization = await AuthorizeTransitionAsync(status);
            if (!transitionAuthorization.Succeeded) return Forbid();

            var actor = User.Identity?.Name ?? "Staff";
            var error = await _roomServiceWorkflow.TransitionOrderStatusAsync(id, status, actor, propertyId: await GetCurrentPropertyIdAsync());
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
            }
            else
            {
                TempData["SuccessMessage"] = $"Food order status updated to '{status}'.";
            }

            return RedirectToAction(nameof(Index));
        }

        // =========================================================================
        // Direct Bill To Folio Action
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Manager,FnbService,FrontDesk,OrganizationAdmin,HotelManager")]
        [HotelScopedEndpoint(HotelPermissions.DiningOrderDeliver, HotelEndpointTarget.FoodOrder, "orderId", AlternativePermission = HotelPermissions.FinanceRead)]
        public async Task<IActionResult> BillToFolio(int orderId)
        {
            var actor = User.Identity?.Name ?? "Staff";
            var result = await _roomServiceWorkflow.BillOrderToRoomFolioAsync(orderId, actor, await GetCurrentPropertyIdAsync());
            if (!result.Success)
            {
                TempData["ErrorMessage"] = result.ErrorMessage ?? "Failed to bill food order to room folio.";
            }
            else
            {
                TempData["SuccessMessage"] = $"Food order #{orderId} successfully billed to folio #{result.FolioId}.";
            }

            return RedirectToAction(nameof(Index));
        }

        // =========================================================================
        // Internal Query Projection Helper
        // =========================================================================
        private async Task<List<KdsTicketViewModel>> BuildKdsTicketsAsync(string? stationFilter, int? venueId, int propertyId)
        {
            var activeStatuses = new[]
            {
                RoomServiceStatus.Ordered,
                "New",
                RoomServiceStatus.Accepted,
                RoomServiceStatus.Preparing,
                RoomServiceStatus.Ready,
                RoomServiceStatus.OutForDelivery,
                RoomServiceStatus.Delivered
            };

            var query = _context.FoodOrders
                .Include(o => o.Items)
                .Where(o => o.PropertyId == propertyId && activeStatuses.Contains(o.Status));

            if (venueId.HasValue && venueId.Value > 0)
            {
                query = query.Where(o => o.VenueId == venueId.Value && _context.DiningVenues.Any(v => v.Id == venueId.Value && v.PropertyId == propertyId));
            }

            var orders = await query
                .OrderBy(o => o.CreatedAt)
                .ToListAsync();

            var foodItemIds = orders.SelectMany(o => o.Items).Select(i => i.FoodItemId).Distinct().ToList();
            var foodItems = await _context.FoodItems
                .Where(f => foodItemIds.Contains(f.Id))
                .ToDictionaryAsync(f => f.Id);

            var venues = await _context.DiningVenues.Where(v => v.PropertyId == propertyId).ToDictionaryAsync(v => v.Id, v => v.Name);

            var ticketList = new List<KdsTicketViewModel>();

            foreach (var order in orders)
            {
                var venueName = order.VenueId.HasValue && venues.TryGetValue(order.VenueId.Value, out var vName)
                    ? vName
                    : (!string.IsNullOrWhiteSpace(order.RoomName) ? "In-Room Dining" : "Restaurant");

                var ticket = new KdsTicketViewModel
                {
                    OrderId = order.Id,
                    PropertyId = order.PropertyId,
                    VenueId = order.VenueId,
                    VenueName = venueName,
                    RoomId = order.RoomId,
                    RoomName = order.RoomName,
                    TableNumber = order.TableNumber,
                    GuestName = order.GuestName,
                    OrderType = !string.IsNullOrWhiteSpace(order.RoomName) ? "Room Service" : "Dine-In",
                    Status = order.Status,
                    CreatedAt = order.CreatedAt,
                    Notes = order.Notes,
                    AssignedRunnerName = order.AssignedRunnerName,
                    DispatchedAt = order.DispatchedAt,
                    IsVip = order.Notes.Contains("VIP", StringComparison.OrdinalIgnoreCase) || order.GuestName.Contains("VIP", StringComparison.OrdinalIgnoreCase)
                };

                var maxDishPrep = 20;

                foreach (var item in order.Items)
                {
                    foodItems.TryGetValue(item.FoodItemId, out var dish);

                    if (dish != null && dish.PrepMinutes > maxDishPrep)
                    {
                        maxDishPrep = dish.PrepMinutes;
                    }

                    List<SelectedModifierSnapshot> mods = new();
                    if (!string.IsNullOrWhiteSpace(item.SelectedModifiersJson) && item.SelectedModifiersJson != "[]")
                    {
                        try
                        {
                            mods = JsonSerializer.Deserialize<List<SelectedModifierSnapshot>>(item.SelectedModifiersJson) ?? new();
                        }
                        catch { }
                    }

                    var itemVm = new KdsItemViewModel
                    {
                        Id = item.Id,
                        FoodOrderId = item.FoodOrderId,
                        FoodItemId = item.FoodItemId,
                        ItemName = item.ItemName,
                        Quantity = item.Quantity,
                        Price = item.Price,
                        KitchenStatus = !string.IsNullOrWhiteSpace(item.KitchenStatus) ? item.KitchenStatus : "Queued",
                        KitchenStation = !string.IsNullOrWhiteSpace(item.KitchenStationSnapshot) ? item.KitchenStationSnapshot : (dish?.KitchenStation ?? "Main Kitchen"),
                        CourseType = !string.IsNullOrWhiteSpace(item.CourseType) ? item.CourseType : "Main",
                        SpecialInstructions = item.SpecialInstructions,
                        Modifiers = mods,
                        BaseFoodType = dish?.BaseFoodType ?? BaseFoodType.Vegetarian,
                        DietaryFlags = dish?.DietaryFlags ?? DietaryFlags.None,
                        AllergenFlags = dish?.AllergenFlags ?? AllergenFlags.None,
                        PrepMinutes = dish?.PrepMinutes ?? 20
                    };

                    ticket.Items.Add(itemVm);
                }

                ticket.TargetPrepMinutes = maxDishPrep + (!string.IsNullOrWhiteSpace(order.RoomName) ? 5 : 0);

                // If station filter applied, check if order contains items for that station
                if (!string.IsNullOrWhiteSpace(stationFilter) && !stationFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
                {
                    var matchesStation = ticket.Items.Any(i => i.KitchenStation.Equals(stationFilter, StringComparison.OrdinalIgnoreCase));
                    if (!matchesStation) continue;
                }

                ticketList.Add(ticket);
            }

            return ticketList;
        }

        private Task<AuthorizationResult> AuthorizeTransitionAsync(string? target) =>
            _authorizationService.AuthorizeAsync(User, HotelScopedEndpointAttribute.FoodTransitionPermission(target));

        private async Task<int> GetCurrentPropertyIdAsync()
        {
            if (_tenantContext == null)
            {
                throw new HotelScopeUnavailableException();
            }

            var context = await _tenantContext.GetCurrentAsync();
            return context.PropertyId;
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.DiningOrderDeliver, HotelEndpointTarget.GuestRequest, "requestId")]
        public async Task<IActionResult> AcknowledgeGuestRequest(int requestId)
        {
            var req = await _context.GuestServiceRequests.FindAsync(requestId);
            if (req == null) return NotFound("Request not found.");
            if (!User.IsInRole("Admin") && !User.IsInRole("Manager") && req.Department != "InRoomDining")
                return Forbid();

            var actor = User.Identity?.Name ?? "FnbStaff";
            if (_guestRequestService != null)
                await _guestRequestService.AcknowledgeAsync(requestId, actor, await GetCurrentPropertyIdAsync());

            TempData["SuccessMessage"] = $"IRD guest request #{requestId} acknowledged.";
            return RedirectToAction(nameof(Ird));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Manager,FnbService,OrganizationAdmin,HotelManager")]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.DiningOrderDeliver, HotelEndpointTarget.GuestRequest, "requestId")]
        public async Task<IActionResult> CompleteGuestRequest(int requestId, string? resolutionDetails)
        {
            var req = await _context.GuestServiceRequests.FindAsync(requestId);
            if (req == null) return NotFound("Request not found.");
            if (!User.IsInRole("Admin") && !User.IsInRole("Manager") && req.Department != "InRoomDining")
                return Forbid();

            var actor = User.Identity?.Name ?? "FnbStaff";
            if (_guestRequestService != null)
                await _guestRequestService.CompleteAsync(requestId, resolutionDetails ?? "Delivered/Fulfilled by In-Room Dining team", actor, await GetCurrentPropertyIdAsync());

            TempData["SuccessMessage"] = $"IRD guest request #{requestId} completed.";
            return RedirectToAction(nameof(Ird));
        }
    }

    public class UpdateItemStatusRequest
    {
        public int ItemId { get; set; }
        public string TargetStatus { get; set; } = string.Empty;
    }

    public class UpdateOrderStatusRequest
    {
        public int OrderId { get; set; }
        public string TargetStatus { get; set; } = string.Empty;
        public string? RunnerName { get; set; }
    }

    public class UpdateTrayStatusRequest
    {
        public int OrderId { get; set; }
        public string Action { get; set; } = string.Empty;
    }
}
