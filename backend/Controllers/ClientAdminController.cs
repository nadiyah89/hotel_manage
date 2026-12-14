using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,OrganizationAdmin")]
public class ClientAdminController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    UserManager<ApplicationUsers> userManager,
    RoleManager<IdentityRole>? roleManager = null,
    HotelAuditService? auditService = null) : Controller
{
    private static readonly HashSet<string> AllowedTenantRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "PropertyManager",
        "Manager",
        "FrontDesk",
        "Housekeeping",
        "KitchenChef",
        "FnbService",
        "Concierge",
        "Maintenance",
        "Accounts",
        "Transport",
        "Valet",
        "Laundry",
        "Spa",
        "Admin",
        "Owner",
        "Finance",
        "ClientAdmin"
    };

    [HotelScopedEndpoint(HotelPermissions.StaffRead, HotelEndpointTarget.CallerOrganization)]
    public async Task<IActionResult> Index(string? search = null, string? role = null, int? propertyId = null, string? status = null)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId);
        var properties = await db.HotelProperties.AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.Name)
            .ToListAsync();

        var propertyIds = properties.Select(p => p.Id).ToList();

        var allUsersInTenant = await db.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId)
            .OrderBy(u => u.UserName)
            .ToListAsync();

        var memberships = await db.UserPropertyAccesses.AsNoTracking()
            .Include(a => a.Property)
            .Where(a => a.TenantId == tenantId)
            .OrderBy(a => a.Property!.Name)
            .ThenBy(a => a.UserId)
            .ToListAsync();

        // Build User Roles map
        var userRolesMap = new Dictionary<string, List<string>>();
        foreach (var u in allUsersInTenant)
        {
            var userRoles = await userManager.GetRolesAsync(u);
            userRolesMap[u.Id] = userRoles.ToList();
        }

        // Authoritative Creation Timestamps from Audit Logs and Memberships (resolves fake DateTime.UtcNow defect)
        var userIds = allUsersInTenant.Select(u => u.Id).ToList();
        var auditLogs = await db.HotelAuditLogs.AsNoTracking()
            .Where(l => l.EntityName == "ApplicationUsers" && userIds.Contains(l.EntityId) && (l.Action == "CreateStaffUser" || l.Action == "CreateUser"))
            .ToListAsync();
        var auditCreatedMap = auditLogs
            .GroupBy(l => l.EntityId)
            .ToDictionary(g => g.Key, g => g.Min(x => x.Timestamp));

        var membershipCreatedMap = memberships
            .GroupBy(m => m.UserId)
            .ToDictionary(g => g.Key, g => g.Min(m => m.CreatedAt));

        // Build full staff item models
        var staffItems = new List<StaffMemberItemViewModel>();
        foreach (var u in allUsersInTenant)
        {
            userRolesMap.TryGetValue(u.Id, out var roles);
            roles ??= new List<string>();

            var userMemberships = memberships
                .Where(m => m.UserId == u.Id)
                .Select(m => new StaffPropertyMembershipItem
                {
                    MembershipId = m.Id,
                    PropertyId = m.PropertyId,
                    PropertyCode = m.Property?.PropertyCode ?? $"P-{m.PropertyId}",
                    PropertyName = m.Property?.Name ?? $"Property #{m.PropertyId}",
                    AccessRole = m.AccessRole,
                    IsActive = m.IsActive
                })
                .ToList();

            DateTime? realCreatedAt = null;
            if (auditCreatedMap.TryGetValue(u.Id, out var auditTs))
            {
                realCreatedAt = auditTs;
            }
            else if (membershipCreatedMap.TryGetValue(u.Id, out var memTs))
            {
                realCreatedAt = memTs;
            }

            staffItems.Add(new StaffMemberItemViewModel
            {
                Id = u.Id,
                UserName = u.UserName ?? string.Empty,
                Email = u.Email ?? string.Empty,
                Name = !string.IsNullOrWhiteSpace(u.Name) ? u.Name : (u.UserName ?? string.Empty),
                PhoneNumber = u.PhoneNumber,
                Status = u.status ?? "1",
                Roles = roles,
                Memberships = userMemberships,
                CreatedAt = realCreatedAt,
                LastLoginDisplay = u.LockoutEnd.HasValue ? "Locked" : "Active"
            });
        }

        // Evaluate Dashboard Summary
        var summary = new StaffAdminDashboardSummary
        {
            TotalStaff = allUsersInTenant.Count,
            ActiveStaff = allUsersInTenant.Count(u => u.status != "0"),
            InactiveStaff = allUsersInTenant.Count(u => u.status == "0"),
            TotalProperties = properties.Count,
            UnassignedStaffCount = staffItems.Count(s => s.AssignedPropertyCount == 0),
            RoleDistribution = new Dictionary<string, int>()
        };

        foreach (var item in staffItems)
        {
            foreach (var r in item.Roles)
            {
                if (!summary.RoleDistribution.ContainsKey(r))
                    summary.RoleDistribution[r] = 0;
                summary.RoleDistribution[r]++;
            }
        }

        // Evaluate Staff Readiness Warnings
        var activeUserIds = allUsersInTenant.Where(u => u.status != "0").Select(u => u.Id).ToHashSet();
        foreach (var prop in properties)
        {
            var propStaff = memberships.Where(m => m.PropertyId == prop.Id && m.IsActive && activeUserIds.Contains(m.UserId))
                .Select(m => m.UserId).ToHashSet();
            if (propStaff.Count == 0)
            {
                summary.StaffingWarnings.Add($"Property '{prop.Name}' has 0 operational staff assigned.");
                continue;
            }

            var hasFrontOffice = staffItems.Any(s => propStaff.Contains(s.Id) && s.Roles.Any(r => r is "FrontDesk" or "Manager" or "PropertyManager" or "Admin"));
            if (!hasFrontOffice)
            {
                summary.StaffingWarnings.Add($"Property '{prop.Name}' has no FrontDesk or PropertyManager assigned.");
            }

            var hasHousekeeping = staffItems.Any(s => propStaff.Contains(s.Id) && s.Roles.Any(r => r is "Housekeeping" or "Maintenance"));
            if (!hasHousekeeping)
            {
                summary.StaffingWarnings.Add($"Property '{prop.Name}' has no Housekeeping staff assigned.");
            }

            var hasFnb = staffItems.Any(s => propStaff.Contains(s.Id) && s.Roles.Any(r => r is "FnbService" or "KitchenChef"));
            if (!hasFnb)
            {
                summary.StaffingWarnings.Add($"Property '{prop.Name}' has no KitchenChef or FnbService staff assigned.");
            }
        }

        // Build Staff-Property Matrix
        var matrix = new List<StaffMatrixRow>();
        foreach (var s in staffItems)
        {
            var row = new StaffMatrixRow
            {
                UserId = s.Id,
                StaffName = s.Name,
                Email = s.Email,
                PrimaryRole = s.PrimaryRole,
                IsActive = s.IsActive,
                PropertyAccess = new Dictionary<int, string?>()
            };

            foreach (var p in properties)
            {
                var access = s.Memberships.FirstOrDefault(m => m.PropertyId == p.Id && m.IsActive);
                row.PropertyAccess[p.Id] = access?.AccessRole;
            }
            matrix.Add(row);
        }

        // Filter staff items based on search/filters
        var filteredUsers = allUsersInTenant;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            filteredUsers = filteredUsers.Where(u =>
                (u.UserName != null && u.UserName.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (u.Email != null && u.Email.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (u.Name != null && u.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        if (!string.IsNullOrWhiteSpace(role) && role != "All")
        {
            filteredUsers = filteredUsers.Where(u => userRolesMap.TryGetValue(u.Id, out var roles) && roles.Contains(role, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        if (propertyId.HasValue && propertyId.Value > 0)
        {
            var userIdsInProp = memberships.Where(m => m.PropertyId == propertyId.Value && m.IsActive).Select(m => m.UserId).ToHashSet();
            filteredUsers = filteredUsers.Where(u => userIdsInProp.Contains(u.Id)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(status) && status != "All")
        {
            if (status == "Active") filteredUsers = filteredUsers.Where(u => u.status != "0").ToList();
            else if (status == "Inactive") filteredUsers = filteredUsers.Where(u => u.status == "0").ToList();
        }

        ViewBag.Tenant = tenant;
        ViewBag.Properties = properties;
        ViewBag.Memberships = memberships;
        ViewBag.StaffItems = staffItems.Where(s => filteredUsers.Any(u => u.Id == s.Id)).ToList();
        ViewBag.Summary = summary;
        ViewBag.StaffMatrix = matrix;
        ViewBag.RoleCatalog = AllowedTenantRoles.OrderBy(r => r).ToList();
        ViewBag.Search = search;
        ViewBag.RoleFilter = role ?? "All";
        ViewBag.PropertyFilter = propertyId ?? 0;
        ViewBag.StatusFilter = status ?? "All";

        return View(filteredUsers);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation(null, "request.Roles", "request.AccessRole", DefaultRole = "FrontDesk")]
    public async Task<IActionResult> CreateStaff([FromForm] CreateStaffRequest request)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        if (request.Roles == null || request.Roles.Any(r => string.IsNullOrWhiteSpace(r) || !AllowedTenantRoles.Contains(r.Trim())) ||
            request.AccessRole is not (UserPropertyAccessRole.Staff or UserPropertyAccessRole.PropertyManager or UserPropertyAccessRole.ClientAdmin))
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            TempData["ErrorMessage"] = "Enter an initial password for the staff member.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        // Privilege escalation check
        if (request.Roles.Any(r => string.Equals(r, "SharannOSSuperAdmin", StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(request.AccessRole, "SharannOSSuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            if (auditService != null)
            {
                await auditService.LogAsync("StaffAdministration", "SECURITY", "PrivilegeEscalationRejected", actor,
                    new { AttemptedRole = "SharannOSSuperAdmin", TargetEmail = request.Email, TenantId = tenantId });
            }
            return Forbid();
        }

        var email = (request.Email ?? string.Empty).Trim();
        var name = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(email))
        {
            TempData["ErrorMessage"] = "Email address is required.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        if (await userManager.FindByEmailAsync(email) != null)
        {
            TempData["ErrorMessage"] = $"A user with email '{email}' already exists.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        // Validate properties belong to caller's tenant
        if (request.PropertyIds != null && request.PropertyIds.Count > 0)
        {
            var selectedPropertyIds = request.PropertyIds.Distinct().ToArray();
            var validPropertyCount = await db.HotelProperties
                .CountAsync(p => selectedPropertyIds.Contains(p.Id) && p.TenantId == tenantId);
            if (validPropertyCount != selectedPropertyIds.Length)
            {
                if (auditService != null)
                {
                    await auditService.LogAsync("StaffAdministration", "SECURITY", "CrossTenantPropertyAssignmentRejected", actor,
                        new { TargetEmail = email, TenantId = tenantId, AttemptedProperties = request.PropertyIds });
                }
                return Forbid();
            }
        }

        var username = email.Split('@')[0];
        if (await userManager.FindByNameAsync(username) != null)
        {
            username = $"{username}_{Guid.NewGuid().ToString("N")[..4]}";
        }

        var password = request.Password.Trim();
        var user = new ApplicationUsers
        {
            UserName = username,
            Email = email,
            Name = !string.IsNullOrWhiteSpace(name) ? name : username,
            PhoneNumber = request.PhoneNumber,
            TenantId = tenantId,
            status = request.IsActive ? "1" : "0",
            EmailConfirmed = true,
            LastSelectedPropertyId = request.PropertyIds?.FirstOrDefault() ?? 0
        };

        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            TempData["ErrorMessage"] = string.Join("; ", createResult.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        // Assign Roles
        var assignedRoles = new List<string>();
        var rolesToAssign = request.Roles.Count > 0 ? request.Roles : new List<string> { "FrontDesk" };
        foreach (var r in rolesToAssign)
        {
            var trimmedRole = r.Trim();
            if (string.Equals(trimmedRole, "SharannOSSuperAdmin", StringComparison.OrdinalIgnoreCase)) continue;

            if (roleManager != null && !await roleManager.RoleExistsAsync(trimmedRole))
            {
                await roleManager.CreateAsync(new IdentityRole(trimmedRole));
            }

            await userManager.AddToRoleAsync(user, trimmedRole);
            assignedRoles.Add(trimmedRole);
        }

        // Assign Property Memberships
        if (request.PropertyIds != null && request.PropertyIds.Count > 0)
        {
            foreach (var pid in request.PropertyIds.Distinct())
            {
                db.UserPropertyAccesses.Add(new UserPropertyAccess
                {
                    UserId = user.Id,
                    TenantId = tenantId,
                    PropertyId = pid,
                    AccessRole = request.AccessRole ?? UserPropertyAccessRole.Staff,
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync();
        }

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", user.Id, "StaffCreated", actor,
                new { user.Email, user.Name, Roles = assignedRoles, Properties = request.PropertyIds, TenantId = tenantId });
        }

        TempData["SuccessMessage"] = $"Staff member '{user.Name}' ({user.Email}) created successfully with {assignedRoles.Count} role(s).";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("request.UserId", "request.Roles", SelfProfileOnly = true)]
    public async Task<IActionResult> EditStaff([FromForm] EditStaffRequest request)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(request.UserId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        if (await userManager.IsInRoleAsync(targetUser, "SharannOSSuperAdmin"))
        {
            return Forbid();
        }

        if (request.Roles != null && request.Roles.Any(r => string.IsNullOrWhiteSpace(r) || !AllowedTenantRoles.Contains(r.Trim())))
        {
            return Forbid();
        }

        if (caller?.Id == targetUser.Id && request.Roles is { Count: > 0 })
        {
            TempData["ErrorMessage"] = "Change your own account details without changing its roles.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        targetUser.Name = (request.Name ?? string.Empty).Trim();
        if (targetUser.Name.Length == 0)
        {
            TempData["ErrorMessage"] = "Staff name is required.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }
        targetUser.PhoneNumber = request.PhoneNumber?.Trim();
        await userManager.UpdateAsync(targetUser);

        if (request.Roles != null && request.Roles.Count > 0)
        {
            var currentRoles = await userManager.GetRolesAsync(targetUser);
            var rolesToAdd = request.Roles.Where(r => !currentRoles.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
            var rolesToRemove = currentRoles.Where(r => !request.Roles.Contains(r, StringComparer.OrdinalIgnoreCase) && r != "SharannOSSuperAdmin").ToList();

            foreach (var r in rolesToAdd)
            {
                if (roleManager != null && !await roleManager.RoleExistsAsync(r))
                {
                    await roleManager.CreateAsync(new IdentityRole(r));
                }
                await userManager.AddToRoleAsync(targetUser, r);
            }

            if (rolesToRemove.Count > 0)
            {
                await userManager.RemoveFromRolesAsync(targetUser, rolesToRemove);
            }
        }

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", targetUser.Id, "StaffUpdated", actor,
                new { targetUser.Email, targetUser.Name, targetUser.PhoneNumber, NewRoles = request.Roles });
        }

        TempData["SuccessMessage"] = $"Staff member '{targetUser.Name}' updated successfully.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("userId", "roles")]
    public async Task<IActionResult> AssignRoles([FromForm] string userId, [FromForm] List<string>? roles = null)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        if (await userManager.IsInRoleAsync(targetUser, "SharannOSSuperAdmin"))
        {
            return Forbid();
        }

        if (caller?.Id == targetUser.Id)
        {
            TempData["ErrorMessage"] = "Your own roles cannot be changed here.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        var requestedRoles = (roles != null && roles.Count > 0)
            ? roles.ToList()
            : Request.Form["roles"].Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();

        if (requestedRoles.Count == 0 && Request.Form.ContainsKey("roles[]"))
        {
            requestedRoles = Request.Form["roles[]"].Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();
        }

        if (requestedRoles.Count == 0 || requestedRoles.Any(r => !AllowedTenantRoles.Contains(r.Trim())))
        {
            TempData["ErrorMessage"] = "Select at least one valid staff role.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        if (requestedRoles.Any(r => string.Equals(r, "SharannOSSuperAdmin", StringComparison.OrdinalIgnoreCase)))
        {
            if (auditService != null)
            {
                await auditService.LogAsync("StaffAdministration", "SECURITY", "PrivilegeEscalationRejected", actor,
                    new { AttemptedRole = "SharannOSSuperAdmin", TargetUserId = userId });
            }
            return Forbid();
        }

        var currentRoles = await userManager.GetRolesAsync(targetUser);
        var rolesToAdd = requestedRoles.Where(r => !currentRoles.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
        var rolesToRemove = currentRoles.Where(r => !requestedRoles.Contains(r, StringComparer.OrdinalIgnoreCase) && r != "SharannOSSuperAdmin").ToList();

        foreach (var r in rolesToAdd)
        {
            if (roleManager != null && !await roleManager.RoleExistsAsync(r))
            {
                await roleManager.CreateAsync(new IdentityRole(r));
            }
            await userManager.AddToRoleAsync(targetUser, r);
        }

        if (rolesToRemove.Count > 0)
        {
            await userManager.RemoveFromRolesAsync(targetUser, rolesToRemove);
        }

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", targetUser.Id, "RoleChanged", actor,
                new { targetUser.Email, Added = rolesToAdd, Removed = rolesToRemove });
        }

        TempData["SuccessMessage"] = $"Roles updated for '{targetUser.UserName}'.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("userId")]
    public async Task<IActionResult> ToggleStatus(string userId, bool activate)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        if (await userManager.IsInRoleAsync(targetUser, "SharannOSSuperAdmin"))
        {
            return Forbid();
        }

        // Self-lockout protection
        if (caller?.Id == userId && !activate)
        {
            TempData["ErrorMessage"] = "Self-lockout protection: You cannot deactivate your own account.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        targetUser.status = activate ? "1" : "0";

        if (!activate)
        {
            // Invalidate session stamps so that subsequent authenticated requests require re-login
            await userManager.UpdateSecurityStampAsync(targetUser);
        }

        await userManager.UpdateAsync(targetUser);

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", targetUser.Id, activate ? "AccountActivated" : "AccountDeactivated", actor,
                new { targetUser.Email, Status = activate ? "Active" : "Inactive" });
        }

        TempData["SuccessMessage"] = $"Account '{targetUser.Email}' has been {(activate ? "activated" : "deactivated")}.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("userId", PropertyArgument = "propertyId", MembershipOnly = true)]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> RemoveProperty(string userId, int propertyId)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        var property = await db.HotelProperties.FirstOrDefaultAsync(p => p.Id == propertyId && p.TenantId == tenantId);
        if (property == null)
        {
            return Forbid();
        }

        var membership = await db.UserPropertyAccesses
            .FirstOrDefaultAsync(m => m.UserId == userId && m.PropertyId == propertyId && m.TenantId == tenantId);

        if (membership != null)
        {
            if (caller?.Id == userId && membership.IsActive &&
                await db.UserPropertyAccesses.CountAsync(m => m.UserId == userId && m.TenantId == tenantId && m.IsActive) <= 1)
            {
                TempData["ErrorMessage"] = "You cannot remove your own last active hotel access.";
                return RedirectToAction(nameof(Index), new { section = "staff" });
            }
            db.UserPropertyAccesses.Remove(membership);
            await db.SaveChangesAsync();

            if (auditService != null)
            {
                await auditService.LogAsync("StaffAccount", userId, "PropertyRemoved", actor,
                    new { targetUser.Email, PropertyId = propertyId, PropertyName = property.Name });
            }

            TempData["SuccessMessage"] = $"Access to '{property.Name}' removed for '{targetUser.UserName}'.";
        }

        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("userId")]
    public async Task<IActionResult> ResetPassword(string userId, string? newPassword = null)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        if (await userManager.IsInRoleAsync(targetUser, "SharannOSSuperAdmin"))
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(newPassword))
        {
            TempData["ErrorMessage"] = "Enter a new password before resetting this account.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        var passwordToSet = newPassword.Trim();
        var resetToken = await userManager.GeneratePasswordResetTokenAsync(targetUser);
        var result = await userManager.ResetPasswordAsync(targetUser, resetToken, passwordToSet);

        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = string.Join("; ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        await userManager.UpdateSecurityStampAsync(targetUser);

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", targetUser.Id, "PasswordResetInitiated", actor,
                new { targetUser.Email, ResetBy = actor });
        }

        TempData["SuccessMessage"] = $"Password for '{targetUser.Email}' has been securely reset.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation("userId", null, "accessRole", PropertyArgument = "propertyId", MembershipOnly = true)]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> SaveMembership(string userId, int propertyId, string accessRole, bool isActive = true)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;
        var actor = caller?.Email ?? User?.Identity?.Name ?? "ClientAdmin";

        var targetUser = await userManager.FindByIdAsync(userId);
        if (targetUser == null || targetUser.TenantId != tenantId)
        {
            return Forbid();
        }

        if (await userManager.IsInRoleAsync(targetUser, "SharannOSSuperAdmin") ||
            string.Equals(accessRole, "SharannOSSuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            if (auditService != null)
            {
                await auditService.LogAsync("StaffAdministration", "SECURITY", "PrivilegeEscalationRejected", actor,
                    new { AttemptedRole = accessRole, TargetUserId = userId });
            }
            return Forbid();
        }

        var property = await db.HotelProperties
            .FirstOrDefaultAsync(p => p.Id == propertyId && p.TenantId == tenantId);
        if (property == null)
        {
            return Forbid();
        }

        var normalizedRole = accessRole is UserPropertyAccessRole.ClientAdmin or UserPropertyAccessRole.PropertyManager
            ? accessRole
            : UserPropertyAccessRole.Staff;

        if (caller?.Id == userId && !isActive &&
            await db.UserPropertyAccesses.CountAsync(a => a.UserId == userId && a.TenantId == tenantId && a.IsActive) <= 1)
        {
            TempData["ErrorMessage"] = "You cannot disable your own last active hotel access.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        var access = await db.UserPropertyAccesses
            .FirstOrDefaultAsync(a => a.UserId == userId && a.PropertyId == propertyId);
        if (access == null)
        {
            access = new UserPropertyAccess
            {
                UserId = userId,
                TenantId = tenantId,
                PropertyId = propertyId
            };
            db.UserPropertyAccesses.Add(access);
        }

        access.AccessRole = normalizedRole;
        access.IsActive = isActive;
        await db.SaveChangesAsync();

        if (auditService != null)
        {
            await auditService.LogAsync("StaffAccount", userId, "PropertyAssigned", actor,
                new { targetUser.Email, PropertyId = propertyId, PropertyName = property.Name, AccessRole = normalizedRole, IsActive = isActive });
        }

        TempData["SuccessMessage"] = "Property membership updated.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CallerOrganization)]
    [HotelStaffMutation(null, null, "accessRole", DefaultRole = "FrontDesk")]
    [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.Property, "propertyId")]
    public async Task<IActionResult> CreateUser(string username, string email, string password, string accessRole, int propertyId)
    {
        var caller = User?.Identity?.IsAuthenticated == true ? await userManager.GetUserAsync(User) : null;
        var context = await tenantContext.GetCurrentAsync();
        var tenantId = caller?.TenantId ?? context.TenantId;

        if (accessRole is not (UserPropertyAccessRole.ClientAdmin or UserPropertyAccessRole.PropertyManager or UserPropertyAccessRole.Staff))
        {
            return Forbid();
        }

        username = (username ?? string.Empty).Trim();
        email = (email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TempData["ErrorMessage"] = "Username, email, and password are required.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        // Validate target property belongs to caller's tenant
        var property = await db.HotelProperties
            .FirstOrDefaultAsync(p => p.Id == propertyId && p.TenantId == tenantId);
        if (property == null)
        {
            return Forbid();
        }

        if (await userManager.FindByEmailAsync(email) != null || await userManager.FindByNameAsync(username) != null)
        {
            TempData["ErrorMessage"] = "Username or email is already registered.";
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        var normalizedRole = accessRole is UserPropertyAccessRole.ClientAdmin or UserPropertyAccessRole.PropertyManager
            ? accessRole
            : UserPropertyAccessRole.Staff;

        var user = new ApplicationUsers
        {
            UserName = username,
            Email = email,
            Name = username,
            TenantId = tenantId,
            EmailConfirmed = true,
            status = "1",
            LastSelectedPropertyId = propertyId
        };

        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = string.Join("; ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Index), new { section = "staff" });
        }

        var identityRole = normalizedRole switch
        {
            UserPropertyAccessRole.ClientAdmin => "ClientAdmin",
            UserPropertyAccessRole.PropertyManager => "Manager",
            _ => "FrontDesk"
        };

        if (roleManager != null && !await roleManager.RoleExistsAsync(identityRole))
        {
            await roleManager.CreateAsync(new IdentityRole(identityRole));
        }

        await userManager.AddToRoleAsync(user, identityRole);

        db.UserPropertyAccesses.Add(new UserPropertyAccess
        {
            UserId = user.Id,
            TenantId = tenantId,
            PropertyId = propertyId,
            AccessRole = normalizedRole,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        TempData["SuccessMessage"] = $"User '{user.UserName}' created and assigned to '{property.Name}'.";
        return RedirectToAction(nameof(Index), new { section = "staff" });
    }
}
