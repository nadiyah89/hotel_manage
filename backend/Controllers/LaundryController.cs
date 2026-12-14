using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Laundry;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,FrontDesk,Housekeeping,Laundry,OrganizationAdmin,HotelManager")]
public class LaundryController(
    ApplicationDbContext db,
    LaundryService laundryService,
    PropertyConfigurationService propertyConfig,
    ILogger<LaundryController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index([FromQuery] string? tab, [FromQuery] string? filterStatus)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var isEnabled = await propertyConfig.IsFeatureEnabledAsync(p => p.EnableLaundryService, propertyId);

        // Security check: If disabled and staff is not admin/manager, reject access
        if (!isEnabled && !User.IsInRole("SharannOSSuperAdmin") && !User.IsInRole("ClientAdmin") && !User.IsInRole("Admin") && !User.IsInRole("Manager"))
        {
            return Forbid();
        }

        var catalogItems = await laundryService.GetCatalogItemsAsync(propertyId);
        var allOrders = await laundryService.GetAllOrdersForPropertyAsync(propertyId);

        var activeStays = await db.CheckIns
            .AsNoTracking()
            .Where(c => c.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == c.Id))
            .OrderBy(c => c.RoomId)
            .ToListAsync();

        var roomIds = activeStays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await db.Room
            .AsNoTracking()
            .Where(r => r.PropertyId == propertyId && roomIds.Contains(r.ID))
            .ToDictionaryAsync(r => r.ID, r => r.Name);

        var model = new LaundryDeskViewModel
        {
            PropertyId = propertyId,
            IsLaundryModuleEnabled = isEnabled,
            ActiveTab = string.IsNullOrWhiteSpace(tab) ? "operations" : tab.ToLowerInvariant(),
            FilterStatus = filterStatus,
            CatalogItems = catalogItems,
            AllOrders = allOrders,
            CollectionLane = allOrders.Where(o => o.Status == LaundryOrderStatus.PickupRequested).ToList(),
            ProcessingLane = allOrders.Where(o => o.Status == LaundryOrderStatus.Collected || o.Status == LaundryOrderStatus.Processing).ToList(),
            ReadyLane = allOrders.Where(o => o.Status == LaundryOrderStatus.Ready).ToList(),
            DeliveryLane = allOrders.Where(o => o.Status == LaundryOrderStatus.DeliveryRequired).ToList(),
            CompletedLane = allOrders.Where(o => o.Status == LaundryOrderStatus.Delivered || o.Status == LaundryOrderStatus.Cancelled).Take(20).ToList(),
            InHouseStays = activeStays.Select(s => new InHouseStayLaundryOption
            {
                CheckInId = s.Id,
                RoomId = s.RoomId,
                RoomName = rooms.TryGetValue(s.RoomId, out var rn) ? rn : $"Room {s.RoomId}",
                GuestName = s.GuestName
            }).ToList()
        };

        if (TempData["ErrorMessage"] != null)
            model.ErrorMessage = TempData["ErrorMessage"]?.ToString();
        if (TempData["SuccessMessage"] != null)
            model.SuccessMessage = TempData["SuccessMessage"]?.ToString();

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> TransitionStatus([FromForm] int id, [FromForm] string targetStatus)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Staff";

        var error = await laundryService.UpdateStatusAsync(id, targetStatus, actor, propertyId);
        if (!string.IsNullOrEmpty(error))
        {
            logger.LogWarning("Failed to update laundry order {Id} to {Status}: {Error}", id, targetStatus, error);
            TempData["ErrorMessage"] = error;
        }
        else
        {
            logger.LogInformation("Laundry order {Id} transitioned to {Status} by {Actor}", id, targetStatus, actor);
            TempData["SuccessMessage"] = $"Laundry order #{id} transitioned to {targetStatus}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CreateOrder([FromForm] CreateLaundryOrderInput input)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Staff";

        var isEnabled = await propertyConfig.IsFeatureEnabledAsync(p => p.EnableLaundryService, propertyId);
        if (!isEnabled)
        {
            TempData["ErrorMessage"] = "Laundry service is disabled for this property.";
            return RedirectToAction(nameof(Index));
        }

        var stay = await db.CheckIns.FirstOrDefaultAsync(c => c.Id == input.CheckInId && c.PropertyId == propertyId);
        if (stay == null)
        {
            TempData["ErrorMessage"] = "Active stay not found.";
            return RedirectToAction(nameof(Index));
        }

        var room = await db.Room.FirstOrDefaultAsync(r => r.ID == stay.RoomId && r.PropertyId == propertyId);
        var roomName = room?.Name ?? stay.RoomId.ToString();

        var order = new LaundryOrder
        {
            CheckInId = stay.Id,
            RoomId = stay.RoomId,
            RoomName = roomName,
            GuestName = stay.GuestName,
            ServiceType = string.IsNullOrWhiteSpace(input.ServiceType) ? "Laundry" : input.ServiceType,
            ItemCount = Math.Max(1, input.ItemCount),
            ItemDetails = input.ItemDetails ?? string.Empty,
            Amount = input.Amount,
            TaxAmount = decimal.Round(input.Amount * 0.18m, 2, MidpointRounding.AwayFromZero)
        };

        var created = await laundryService.CreateOrderAsync(order, actor, propertyId);
        if (created == null)
        {
            TempData["ErrorMessage"] = "Failed to create laundry order.";
        }
        else
        {
            TempData["SuccessMessage"] = $"Laundry order #{created.Id} created for Room {roomName}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> SaveItem([FromForm] PropertyLaundryItem item)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        item.PropertyId = propertyId;
        var actor = User.Identity?.Name ?? "Admin";

        await laundryService.SaveCatalogItemAsync(item, actor);
        TempData["SuccessMessage"] = $"Laundry catalog item '{item.DisplayName}' saved successfully.";
        return RedirectToAction(nameof(Index), new { tab = "pricing" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ToggleItem([FromForm] int id)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Admin";

        var ok = await laundryService.ToggleCatalogItemAsync(id, propertyId, actor);
        if (!ok)
        {
            TempData["ErrorMessage"] = "Catalog item not found.";
        }
        else
        {
            TempData["SuccessMessage"] = "Catalog item status updated.";
        }

        return RedirectToAction(nameof(Index), new { tab = "pricing" });
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null) throw new HotelScopeUnavailableException();
        var context = await tenantContext.GetCurrentAsync();
        return context.PropertyId;
    }
}

public class LaundryDeskViewModel
{
    public int PropertyId { get; set; }
    public bool IsLaundryModuleEnabled { get; set; }
    public string ActiveTab { get; set; } = "operations";
    public string? FilterStatus { get; set; }
    public string? ErrorMessage { get; set; }
    public string? SuccessMessage { get; set; }

    public List<PropertyLaundryItem> CatalogItems { get; set; } = new();
    public List<LaundryOrder> AllOrders { get; set; } = new();

    public List<LaundryOrder> CollectionLane { get; set; } = new();
    public List<LaundryOrder> ProcessingLane { get; set; } = new();
    public List<LaundryOrder> ReadyLane { get; set; } = new();
    public List<LaundryOrder> DeliveryLane { get; set; } = new();
    public List<LaundryOrder> CompletedLane { get; set; } = new();

    public List<InHouseStayLaundryOption> InHouseStays { get; set; } = new();
}

public class InHouseStayLaundryOption
{
    public int CheckInId { get; set; }
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
}

public class CreateLaundryOrderInput
{
    public int CheckInId { get; set; }
    public string ServiceType { get; set; } = "Laundry";
    public int ItemCount { get; set; } = 1;
    public string ItemDetails { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}
