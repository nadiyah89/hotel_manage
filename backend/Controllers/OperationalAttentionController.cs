using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Application.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Owner,Admin,Manager,FrontDesk,Housekeeping,Concierge,KitchenChef,FnbService,Accounts,Finance,Maintenance,Spa,Laundry,Transport,Valet,OrganizationAdmin,HotelManager")]
public class OperationalAttentionController(
    OperationalAttentionService attentionService,
    ApplicationDbContext db,
    ITenantContext? tenantContext = null) : Controller
{
    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (tenantContext == null) throw new HotelScopeUnavailableException();
        var current = await tenantContext.GetCurrentAsync();
        return current.PropertyId;
    }

    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? department = null, string? classification = null, string? severity = null, string? mode = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var controlTower = await attentionService.GetControlTowerSummaryAsync(currentPropertyId, user: User);

        var query = db.OperationalAttentionItems
            .AsNoTracking()
            .Where(i => i.Status == OperationalAttentionStatus.Open && i.PropertyId == currentPropertyId);

        var items = await query
            .OrderByDescending(i => i.Severity == OperationalAttentionSeverity.Critical)
            .ThenByDescending(i => i.Severity == OperationalAttentionSeverity.High)
            .ThenBy(i => i.DueAt ?? i.CreatedAt)
            .ToListAsync();

        items = items.Where(i => Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(User, i.Department, i.Kind)).ToList();
        items = OperationalQueueFilter.Apply(items, controlTower.Items, department, classification, severity, mode, controlTower.AsOfUtc);
        ViewBag.ControlTower = controlTower;
        ViewBag.SelectedDepartment = string.IsNullOrWhiteSpace(department) ? "All" : department;
        ViewBag.SelectedClassification = string.IsNullOrWhiteSpace(classification) ? "All" : classification;
        ViewBag.SelectedSeverity = string.IsNullOrWhiteSpace(severity) ? "All" : severity;
        ViewBag.SelectedMode = string.IsNullOrWhiteSpace(mode) ? "All" : mode;
        ViewBag.Departments = items.Select(i => i.Department).Distinct().OrderBy(d => d).ToList();

        return View(items);
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> TowerSummary()
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var summary = await attentionService.GetControlTowerSummaryAsync(currentPropertyId, user: User);
        return Json(summary);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Acknowledge(int id, string? returnUrl = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var actor = User?.Identity?.Name ?? "Staff";
        if (!await CanAccessItemAsync(id, currentPropertyId)) return Forbid();
        var ok = await attentionService.AcknowledgeAsync(id, actor, currentPropertyId);
        if (ok) TempData["SuccessMessage"] = $"Item #{id} acknowledged.";
        else TempData["ErrorMessage"] = $"Item #{id} not found or access denied.";
        return ReturnToQueue(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Escalate(int id, string? reason, string? returnUrl = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var actor = User?.Identity?.Name ?? "Staff";
        if (!await CanAccessItemAsync(id, currentPropertyId)) return Forbid();
        var ok = await attentionService.EscalateAsync(id, actor, string.IsNullOrWhiteSpace(reason) ? "Manual operational escalation" : reason, currentPropertyId);
        if (ok) TempData["SuccessMessage"] = $"Item #{id} escalated to Critical.";
        else TempData["ErrorMessage"] = $"Item #{id} not found or access denied.";
        return ReturnToQueue(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Resolve(int id, string? returnUrl = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var item = await db.OperationalAttentionItems.FirstOrDefaultAsync(i => i.Id == id && i.PropertyId == currentPropertyId);
        if (item != null && !Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(User, item.Department, item.Kind)) return Forbid();
        if (item != null)
        {
            await attentionService.ResolveAsync(item.IdempotencyKey);
            await db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Item #{id} marked resolved.";
        }
        else
        {
            TempData["ErrorMessage"] = $"Item #{id} not found or access denied.";
        }
        return ReturnToQueue(returnUrl);
    }

    private IActionResult ReturnToQueue(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));

    private async Task<bool> CanAccessItemAsync(int id, int propertyId)
    {
        var item = await db.OperationalAttentionItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.PropertyId == propertyId);
        return item != null && Dotnetdashboard.Domain.Security.HotelRoleAccess.CanReadAttention(User, item.Department, item.Kind);
    }
}
