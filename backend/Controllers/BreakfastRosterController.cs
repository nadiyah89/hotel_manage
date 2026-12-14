using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Breakfast;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,FnbService,FrontDesk,OrganizationAdmin,HotelManager")]
public class BreakfastRosterController(
    BreakfastRosterService rosterService,
    ILogger<BreakfastRosterController> logger,
    ITenantContext? tenantContext = null) : Controller
{
    private readonly ILogger<BreakfastRosterController> _logger = logger;

    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? date = null)
    {
        var propertyId = await GetCurrentPropertyIdAsync();
        var bizDate = date ?? await rosterService.GetCurrentBusinessDateAsync();
        var roster = await rosterService.GetDailyRosterAsync(propertyId, bizDate);
        var settings = await rosterService.GetSettingsAsync(propertyId);

        ViewBag.BusinessDate = bizDate;
        ViewBag.Settings = settings;

        return View(roster);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> SeatIncluded(
        int checkInId,
        int adultCovers,
        int childCovers,
        int? venueId,
        string clientOperationId)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var opId = !string.IsNullOrWhiteSpace(clientOperationId) ? clientOperationId : Guid.NewGuid().ToString("N");
        var propertyId = await GetCurrentPropertyIdAsync();

        var result = await rosterService.SeatIncludedCoversAsync(
            checkInId, adultCovers, childCovers, venueId, opId, actor, propertyId);

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage;
        }
        else
        {
            TempData["SuccessMessage"] = result.AlreadyProcessed
                ? "This seating was already recorded previously."
                : $"Seated {adultCovers} adult(s) and {childCovers} child(ren) under included entitlement.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ChargeExtra(
        int checkInId,
        int extraAdults,
        int extraChildren,
        int? venueId,
        string clientOperationId)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var opId = !string.IsNullOrWhiteSpace(clientOperationId) ? clientOperationId : Guid.NewGuid().ToString("N");
        var propertyId = await GetCurrentPropertyIdAsync();

        var result = await rosterService.ChargeExtraBreakfastAsync(
            checkInId, extraAdults, extraChildren, venueId, opId, actor, propertyId);

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage;
        }
        else
        {
            TempData["SuccessMessage"] = result.AlreadyProcessed
                ? "This charge was already processed previously."
                : $"Billed extra breakfast to folio: &#8377;{result.ExtraAmountCharged:N2} (Item #{result.FolioItemId}).";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> OverrideComplimentary(
        int checkInId,
        int compAdults,
        int compChildren,
        string reason,
        string authorizedBy,
        int? venueId,
        string clientOperationId)
    {
        var actor = User.Identity?.Name ?? "Staff";
        var opId = !string.IsNullOrWhiteSpace(clientOperationId) ? clientOperationId : Guid.NewGuid().ToString("N");
        var propertyId = await GetCurrentPropertyIdAsync();

        var result = await rosterService.OverrideComplimentaryBreakfastAsync(
            checkInId, compAdults, compChildren, reason, actor, venueId, opId, actor, propertyId);
        authorizedBy = actor; // Display the verified approver, never caller-supplied approval text.

        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.ErrorMessage;
        }
        else
        {
            TempData["SuccessMessage"] = result.AlreadyProcessed
                ? "Override was already registered."
                : $"Granted complimentary breakfast for {compAdults} adult(s) and {compChildren} child(ren) authorized by {authorizedBy}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> UpdateSettings(PropertyBreakfastSettings model)
    {
        var actor = User.Identity?.Name ?? "Staff";
        model.PropertyId = await GetCurrentPropertyIdAsync();

        await rosterService.UpdateSettingsAsync(model, actor);
        TempData["SuccessMessage"] = "Property breakfast commercial settings updated successfully.";

        return RedirectToAction(nameof(Index));
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null)
        {
            throw new HotelScopeUnavailableException();
        }

        var context = await tenantContext.GetCurrentAsync();
        return context.PropertyId;
    }
}
