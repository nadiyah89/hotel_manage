using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Realtime;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize]
public class NotificationsController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    UserManager<ApplicationUsers> userManager) : Controller
{
    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? department = null, string? severity = null, bool unreadOnly = false)
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        var currentPropertyId = tenantInfo.PropertyId;
        var userId = GetCurrentUserId();

        var query = VisibleNotifications()
            .Where(n => n.PropertyId == currentPropertyId);

        if (!string.IsNullOrWhiteSpace(department) && department != "all")
        {
            query = query.Where(n => n.Department == department.ToLowerInvariant() || n.Department == "all");
        }

        if (!string.IsNullOrWhiteSpace(severity) && severity != "all")
        {
            query = query.Where(n => n.Severity == severity);
        }

        var readNotificationIds = await db.StaffNotificationReceipts.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => r.NotificationId)
            .ToListAsync();

        if (unreadOnly)
        {
            query = query.Where(n => !readNotificationIds.Contains(n.Id));
        }

        var notifications = await query
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(100)
            .ToListAsync();

        ViewBag.ReadNotificationIds = new HashSet<int>(readNotificationIds);
        ViewBag.SelectedDepartment = department ?? "all";
        ViewBag.SelectedSeverity = severity ?? "all";
        ViewBag.UnreadOnly = unreadOnly;
        ViewBag.CurrentPropertyId = currentPropertyId;
        ViewBag.CurrentPropertyName = tenantInfo.PropertyName;

        return View(notifications);
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Recent()
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        var currentPropertyId = tenantInfo.PropertyId;
        var userId = GetCurrentUserId();

        var readNotificationIds = await db.StaffNotificationReceipts.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => r.NotificationId)
            .ToListAsync();

        var recent = await VisibleNotifications()
            .Where(n => n.PropertyId == currentPropertyId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(15)
            .ToListAsync();

        var readSet = new HashSet<int>(readNotificationIds);

        var result = recent.Select(n => new
        {
            n.Id,
            n.PropertyId,
            n.EventId,
            n.Category,
            EventType = n.Category,
            n.Department,
            n.Severity,
            n.Title,
            n.Message,
            n.EntityType,
            n.EntityId,
            n.ActionUrl,
            n.CreatedAtUtc,
            TimeAgo = GetTimeAgo(n.CreatedAtUtc),
            IsRead = readSet.Contains(n.Id)
        });

        var unreadCount = await VisibleNotifications()
            .CountAsync(n => n.PropertyId == currentPropertyId && !readNotificationIds.Contains(n.Id));
        return Json(new { items = result, unreadCount });
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> UnreadCount()
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        var currentPropertyId = tenantInfo.PropertyId;
        var userId = GetCurrentUserId();

        var readNotificationIds = db.StaffNotificationReceipts.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => r.NotificationId);

        var unreadCount = await VisibleNotifications()
            .Where(n => n.PropertyId == currentPropertyId && !readNotificationIds.Contains(n.Id))
            .CountAsync();

        return Json(new { unreadCount });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> MarkRead(int id)
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        var currentPropertyId = tenantInfo.PropertyId;
        var userId = GetCurrentUserId();

        var notification = await VisibleNotifications()
            .FirstOrDefaultAsync(n => n.Id == id && n.PropertyId == currentPropertyId);

        if (notification == null)
        {
            return NotFound();
        }

        var alreadyRead = await db.StaffNotificationReceipts
            .AnyAsync(r => r.NotificationId == id && r.UserId == userId);

        if (!alreadyRead)
        {
            db.StaffNotificationReceipts.Add(new StaffNotificationReceipt
            {
                NotificationId = id,
                UserId = userId,
                ReadAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return Json(new { success = true, id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> MarkAllRead()
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        var currentPropertyId = tenantInfo.PropertyId;
        var userId = GetCurrentUserId();

        var alreadyReadIds = await db.StaffNotificationReceipts.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => r.NotificationId)
            .ToListAsync();

        var unreadNotifications = await VisibleNotifications()
            .Where(n => n.PropertyId == currentPropertyId && !alreadyReadIds.Contains(n.Id))
            .Select(n => n.Id)
            .ToListAsync();

        var now = DateTime.UtcNow;
        var receipts = unreadNotifications.Select(id => new StaffNotificationReceipt
        {
            NotificationId = id,
            UserId = userId,
            ReadAtUtc = now
        });

        db.StaffNotificationReceipts.AddRange(receipts);
        await db.SaveChangesAsync();

        return Json(new { success = true, markedCount = unreadNotifications.Count });
    }

    private IQueryable<StaffNotification> VisibleNotifications()
    {
        var query = db.StaffNotifications.AsNoTracking();
        if (HttpContext.Items[HotelAuthorizationResource.HttpContextKey] is not HotelAuthorizationResource resource)
            return query.Where(n => false);
        query = query.Where(n => n.PropertyId == resource.Scope.PropertyId && n.TenantId == resource.Scope.OrganizationId);
        if (Dotnetdashboard.Domain.Security.HotelRoleAccess.CanManageHotel(User)) return query;
        var allowed = Dotnetdashboard.Domain.Security.HotelRoleAccess.NotificationDepartments(User);
        return query.Where(n => allowed.Contains(n.Department.ToLower()));
    }

    private string GetCurrentUserId()
    {
        return userManager.GetUserId(User) ?? User.Identity?.Name ?? "Anonymous";
    }

    private static string GetTimeAgo(DateTime utcDate)
    {
        var span = DateTime.UtcNow - utcDate;
        if (span.TotalMinutes < 1) return "Just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        return $"{(int)span.TotalDays}d ago";
    }
}
