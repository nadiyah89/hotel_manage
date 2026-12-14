using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Minibar;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.ViewModels.Minibar;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FrontDesk,OrganizationAdmin,HotelManager")]
public sealed class MinibarController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    PropertyConfigurationService propertyConfig,
    MinibarService minibarService) : Controller
{
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index()
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var settings = await propertyConfig.GetSettingsAsync(propertyId);
        var stays = await (
            from stay in db.CheckIns.AsNoTracking()
            join room in db.Room.AsNoTracking() on stay.RoomId equals room.ID
            where stay.PropertyId == propertyId && room.PropertyId == propertyId &&
                  !db.StayDepartures.Any(d => d.CheckInId == stay.Id)
            orderby room.Name
            select new MinibarStayOption
            {
                StayId = stay.Id,
                RoomName = room.Name,
                GuestName = stay.GuestName
            }).ToListAsync();

        var charges = await (
            from c in db.MinibarConsumptions.AsNoTracking()
            join stay in db.CheckIns.AsNoTracking() on c.CheckInId equals stay.Id
            where stay.PropertyId == propertyId && c.FolioItemId.HasValue
            orderby c.PostedAt descending
            select new MinibarChargeRow
            {
                Id = c.Id,
                RoomName = c.RoomName,
                GuestName = stay.GuestName,
                ItemName = c.ItemName,
                Quantity = c.Quantity,
                TotalAmount = c.TotalAmount,
                PostedAt = c.PostedAt,
                FolioItemId = c.FolioItemId.GetValueOrDefault()
            }).Take(50).ToListAsync();

        var sevenDaysAgo = DateTime.UtcNow.AddDays(-7);
        var recentTotals = db.MinibarConsumptions.AsNoTracking()
            .Where(c => c.FolioItemId.HasValue && c.PostedAt >= sevenDaysAgo &&
                db.CheckIns.Any(s => s.Id == c.CheckInId && s.PropertyId == propertyId));
        var amounts = await recentTotals.Select(c => c.TotalAmount).ToListAsync();

        return View(new MinibarViewModel
        {
            IsEnabled = settings.EnableMinibar,
            ActiveStays = stays,
            RecentCharges = charges,
            ChargesLastSevenDays = amounts.Count,
            TotalLastSevenDays = amounts.Sum()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> PostCharge(MinibarViewModel input)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Enter a valid stay, item, quantity, price, and tax amount.";
            return RedirectToAction(nameof(Index));
        }

        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var stay = await db.CheckIns.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.StayId && s.PropertyId == propertyId);
        if (stay == null)
            return Forbid();

        var result = await minibarService.RecordAndPostConsumptionAsync(
            stay.Id, stay.RoomId, string.Empty, input.ItemName, input.Quantity,
            input.UnitPrice, input.TaxAmount, User.Identity?.Name ?? "Staff",
            input.RequestKey, propertyId);
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage ?? "The minibar charge could not be posted.";
            return RedirectToAction(nameof(Index));
        }

        TempData["SuccessMessage"] = result.AlreadyPosted
            ? "This charge was already posted. No second charge was created."
            : $"Minibar charge posted to the stay folio. Reference #{result.FolioItemId}.";
        return RedirectToAction(nameof(Index));
    }
}
