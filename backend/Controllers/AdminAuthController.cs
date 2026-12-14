using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Data;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.Staff;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dotnetdashboard.Repository.Interface;
using System.Net;
using System.Web;
using Microsoft.EntityFrameworkCore;


namespace Dotnetdashboard.Controllers
{
    public class AdminAuthController : Controller
    {
        private readonly UserManager<ApplicationUsers> _userManager;
        private readonly SignInManager<ApplicationUsers> _signInManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IEmailSender emailSender;
        private readonly IWebHostEnvironment webHostEnvironment;
        private readonly ApplicationDbContext _context;
        private readonly ITenantContext? _tenantContext;
        private static readonly HashSet<string> AssignableStaffRoles = new(StringComparer.OrdinalIgnoreCase)
        {
            "Admin", "Owner", "Manager", "FrontDesk", "Housekeeping", "FnbService", "KitchenChef", "Concierge", "Maintenance", "Accounts", "Finance", "Transport", "Valet", "Laundry", "Spa"
        };

        public AdminAuthController(
            UserManager<ApplicationUsers> userManager,
            SignInManager<ApplicationUsers> signInManager,
            RoleManager<IdentityRole> roleManager,
            IEmailSender emailSender,
            IWebHostEnvironment webHostEnvironment,
            ApplicationDbContext context,
            ITenantContext? tenantContext = null)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _roleManager = roleManager;
            this.emailSender = emailSender;
            this.webHostEnvironment = webHostEnvironment;
            _context = context;
            _tenantContext = tenantContext;
        }

        private async Task<(int? TenantId, int? PropertyId)> GetStaffScopeAsync()
        {
            var permissions = HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>();
            if (await permissions.HasAsync(User, HotelPermissions.PlatformManage, HotelAuthorizationScope.Platform())) return (null, null);
            var caller = await _userManager.GetUserAsync(User);
            if (caller?.TenantId is not > 0) throw new HotelScopeUnavailableException();
            if (await permissions.HasAsync(User, HotelPermissions.StaffRead, HotelAuthorizationScope.Organization(caller.TenantId.Value)))
                return (caller.TenantId.Value, null);
            if (_tenantContext == null) throw new HotelScopeUnavailableException();
            var current = await _tenantContext.GetCurrentAsync();
            if (current.TenantId != caller.TenantId || !await permissions.HasAsync(User, HotelPermissions.StaffRead,
                HotelAuthorizationScope.Property(current.TenantId, current.PropertyId))) throw new HotelScopeUnavailableException();
            return (current.TenantId, current.PropertyId);
        }

        private async Task<bool> CanAccessStaffAsync(ApplicationUsers target)
        {
            var scope = await GetStaffScopeAsync();
            if (scope.TenantId == null) return true;
            if (target.TenantId != scope.TenantId) return false;
            return scope.PropertyId == null || await _context.UserPropertyAccesses.AsNoTracking()
                .AnyAsync(a => a.UserId == target.Id && a.PropertyId == scope.PropertyId && a.TenantId == scope.TenantId && a.IsActive);
        }

        private async Task<int[]?> GetVisiblePropertyIdsAsync((int? TenantId, int? PropertyId) scope)
        {
            if (scope.PropertyId.HasValue) return [scope.PropertyId.Value];
            if (!scope.TenantId.HasValue) return null;
            return await _context.HotelProperties.AsNoTracking()
                .Where(p => p.TenantId == scope.TenantId.Value)
                .Select(p => p.Id)
                .ToArrayAsync();
        }
       
        [AllowAnonymous]
        public IActionResult Index()
        {
            return RedirectToAction(nameof(Loginview));
        }

        [AllowAnonymous]
        public async Task<IActionResult> Loginview()
        {
            if (User?.Identity?.IsAuthenticated == true)
            {
                var user = await _userManager.GetUserAsync(User);
                if (user != null)
                {
                    var roles = await _userManager.GetRolesAsync(user);
                    string role = GetPrimaryRole(roles);
                    return Redirect(GetRoleRedirectUrl(role));
                }
                return Redirect("/Dashboard");
            }
            return View();
        }

        [AllowAnonymous]
        public IActionResult AccessDenied(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl;
            return View();
        }

        public static string GetPrimaryRole(IEnumerable<string> roles)
        {
            var assigned = roles.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new[] { "SharannOSSuperAdmin", "Owner", "OrganizationAdmin", "ClientAdmin", "TenantAdmin", "Admin", "HotelManager", "PropertyManager", "Manager", "FrontDesk", "Accounts", "Finance", "Concierge", "Spa", "Transport", "Valet", "Laundry", "Housekeeping", "KitchenChef", "FnbService", "Maintenance" }
                .FirstOrDefault(assigned.Contains) ?? "Staff";
        }

        public static string GetRoleRedirectUrl(string role) => role switch
        {
            "SharannOSSuperAdmin" => "/SharannOSSuperAdmin",
            "Admin" => "/Dashboard",
            "Owner" => "/Dashboard/Index?view=owner",
            "Manager" => "/Dashboard",
            "HotelManager" => "/Dashboard",
            "PropertyManager" => "/Dashboard",
            "ClientAdmin" => "/ClientAdmin",
            "OrganizationAdmin" => "/ClientAdmin",
            "TenantAdmin" => "/ClientAdmin",
            "Accounts" => "/Finance",
            "Finance" => "/Finance",
            "Spa" => "/Spa",
            "Laundry" => "/Laundry",
            "Transport" => "/Transport/Index?tab=transport",
            "Valet" => "/Transport/Index?tab=valet",
            "FrontDesk" => "/GuestBookings",
            "Housekeeping" => "/Housekeeping",
            "FnbService" => "/FoodOrders/Ird",
            "KitchenChef" => "/FoodOrders/Kds",
            "Concierge" => "/GuestServices",
            "Maintenance" => "/Housekeeping/Index?filterTaskType=Maintenance",
            _ => "/Palace"
        };


        [HttpPost]
        public async Task<IActionResult> Authenticate(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return Json(new { status = 400, message = "Enter a valid email and password" });
            }

            var email = model.Email.Trim();
           
            //Find user by email
            var user = await _userManager.FindByEmailAsync(email);

            if (user == null)
            {
                return Json(new { status = 400, message = "Invalid Credentials" });
            }

            if (user.status == "0")
            {
                return Json(new { status = 400, message = "Account is Inactive or Blocked" });
            }

            if (await _userManager.IsLockedOutAsync(user))
                return Json(new { status = 400, message = "Invalid Credentials" });

            var result = await _signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);

            if (result.Succeeded)
            {
                var roles = await _userManager.GetRolesAsync(user);
                string role = GetPrimaryRole(roles);
                string redirectUrl = GetRoleRedirectUrl(role);
                string displayName = !string.IsNullOrWhiteSpace(user.Name) ? user.Name : (user.UserName?.Split('@')[0] ?? "Hotelier");
                return Json(new { status = 200, message = "Login successfully", redirectUrl, role, userName = displayName });
            }

            return Json(new { status = 400, message = "Invalid email or password. Please try again." });
        }

        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,OrganizationAdmin,HotelManager")]
        public IActionResult RegisterAddView()
        {
            return RedirectToAction(nameof(RegisterView));
        }


        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CurrentProperty)]
        [HotelStaffMutation(null, "model.Role", null, OrganizationScope = false, DefaultRole = "FrontDesk")]
        public async Task<IActionResult> Register([FromForm] RegisterStaffInputModel model)
        {
            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
                return Json(new { status = 400, success = false, message = errors });
            }

            if (model.Password.Length < 8)
            {
                return Json(new { status = 400, success = false, message = "Password must be at least 8 characters long per hotel security policy." });
            }

            var roleToAssign = string.IsNullOrWhiteSpace(model.Role) ? "FrontDesk" : model.Role.Trim();
            if (!AssignableStaffRoles.Contains(roleToAssign)) return Forbid();
            if (_tenantContext == null) return Forbid();
            var selected = await _tenantContext.GetCurrentAsync();
            (int? TenantId, int? PropertyId) scope = (selected.TenantId, selected.PropertyId);
            if (scope.TenantId is null or <= 0 || scope.PropertyId is null or <= 0) return Forbid();

            var existingUser = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (existingUser != null)
            {
                return Json(new { status = 400, success = false, message = "A staff account with this email address already exists." });
            }

            var user = new ApplicationUsers
            {
                Name = model.Name.Trim(),
                UserName = model.Email.Trim(), 
                Email = model.Email.Trim(),
                PhoneNumber = model.MobileNo?.Trim() ?? string.Empty,
                TenantId = scope.TenantId,
                LastSelectedPropertyId = scope.PropertyId ?? 0,
                status = "1",
                EmailConfirmed = true
            };
            var result = await _userManager.CreateAsync(user, model.Password);

            if (result.Succeeded)
            {
                if (!await _roleManager.RoleExistsAsync(roleToAssign))
                {
                    await _roleManager.CreateAsync(new IdentityRole(roleToAssign));
                }
                await _userManager.AddToRoleAsync(user, roleToAssign);
                if (scope.TenantId.HasValue && scope.PropertyId.HasValue)
                {
                    _context.UserPropertyAccesses.Add(new UserPropertyAccess
                    {
                        UserId = user.Id,
                        TenantId = scope.TenantId.Value,
                        PropertyId = scope.PropertyId.Value,
                        AccessRole = roleToAssign is "Admin" or "Manager"
                            ? UserPropertyAccessRole.PropertyManager : UserPropertyAccessRole.Staff,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                // Audit logging
                var actor = User.Identity?.Name ?? "Admin";
                _context.HotelAuditLogs.Add(new Domain.Operations.HotelAuditLog
                {
                    EntityName = "ApplicationUsers",
                    EntityId = user.Id,
                    Action = "CreateStaffUser",
                    Actor = actor,
                    Channel = "WebAdmin",
                    DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { user.Email, user.Name, Role = roleToAssign })
                });
                await _context.SaveChangesAsync();

                // Optional Welcome Email
                try
                {
                    string path = Path.Combine(webHostEnvironment.WebRootPath,"Template/Welcome.cshtml");
                    if (System.IO.File.Exists(path))
                    {
                        string htmlString = System.IO.File.ReadAllText(path);
                        htmlString = htmlString.Replace("{{User}}", model.Name);
                        var loginUrl = Url.Action("Loginview", "AdminAuth", null, Request.Scheme) ?? "/AdminAuth/Loginview";
                        htmlString = htmlString.Replace("{{Url}}", loginUrl);
                        await emailSender.EmailSendAsync(user.Email, "Welcome to Sharann Luxury Palace!", htmlString);
                    }
                }
                catch
                {
                    // Non-fatal if email server is unconfigured in dev
                }

                return Json(new { status = 200, success = true, message = $"Staff member '{user.Name}' registered successfully with role '{roleToAssign}'." });
            }
            return Json(new { status = 400, success = false, message = string.Join(", ", result.Errors.Select(e => e.Description)) });
        }

        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
        [HttpGet]
        public async Task<IActionResult> RegisterView(string? search, string? status, string? role)
        {
            var scope = await GetStaffScopeAsync();
            var usersQuery = _userManager.Users.AsNoTracking();
            if (scope.TenantId.HasValue) usersQuery = usersQuery.Where(u => u.TenantId == scope.TenantId.Value);
            if (scope.PropertyId.HasValue)
            {
                usersQuery = usersQuery.Where(u => _context.UserPropertyAccesses.Any(a =>
                    a.UserId == u.Id && a.TenantId == scope.TenantId && a.PropertyId == scope.PropertyId && a.IsActive));
            }
            var users = await usersQuery.ToListAsync();
            var visiblePropertyIds = await GetVisiblePropertyIdsAsync(scope);
            var currentUserId = _userManager.GetUserId(User) ?? string.Empty;

            var personnelList = new List<StaffMemberItemViewModel>();
            int totalAdmins = 0;

            foreach (var user in users)
            {
                var userRoles = await _userManager.GetRolesAsync(user);
                var userRole = userRoles.Count == 0 ? "User" : GetPrimaryRole(userRoles);
                if (userRoles.Contains("Admin") || userRoles.Contains("Owner")) totalAdmins++;

                var isLocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

                // Correlate active operational duties
                int hkDuties = 0;
                int irdDuties = 0;
                if (!string.IsNullOrWhiteSpace(user.Name))
                {
                    hkDuties = await _context.HousekeepingTasks
                        .CountAsync(t => t.AssignedTo == user.Name && t.Status != "Completed"
                            && (visiblePropertyIds == null || (t.Room != null && visiblePropertyIds.Contains(t.Room.PropertyId))));
                    irdDuties = await _context.FoodOrders
                        .CountAsync(o => o.AssignedRunnerName == user.Name && o.Status != "Delivered"
                            && (visiblePropertyIds == null || visiblePropertyIds.Contains(o.PropertyId)));
                }

                var item = new StaffMemberItemViewModel
                {
                    Id = user.Id,
                    Name = !string.IsNullOrWhiteSpace(user.Name) ? user.Name : (user.UserName ?? "Staff Member"),
                    Email = user.Email ?? user.UserName ?? string.Empty,
                    PhoneNumber = user.PhoneNumber ?? string.Empty,
                    Role = userRole,
                    Status = user.status ?? "1",
                    IsLockedOut = isLocked,
                    Monogram = GenerateMonogram(user.Name, user.Email),
                    ActiveHousekeepingDuties = hkDuties,
                    ActiveIrdDuties = irdDuties,
                    IsCurrentUser = user.Id == currentUserId
                };
                personnelList.Add(item);
            }

            // Flag last administrator for governance protection
            foreach (var p in personnelList)
            {
                p.IsLastAdmin = (totalAdmins <= 1 && p.Role == "Admin");
            }

            var viewModel = new StaffDirectoryViewModel
            {
                TotalPersonnel = personnelList.Count,
                ActiveAccounts = personnelList.Count(p => p.IsActive),
                SuspendedAccounts = personnelList.Count(p => !p.IsActive),
                AdministratorsCount = totalAdmins,
                OperationalStaffCount = personnelList.Count - totalAdmins,
                SearchQuery = search?.Trim(),
                StatusFilter = string.IsNullOrWhiteSpace(status) ? "All" : status.Trim(),
                RoleFilter = string.IsNullOrWhiteSpace(role) ? "All" : role.Trim(),
                CurrentUserId = currentUserId,
                CanManageStaff = User.IsInRole("Admin")
            };

            // Filter logic
            var filtered = personnelList.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(viewModel.SearchQuery))
            {
                var q = viewModel.SearchQuery;
                filtered = filtered.Where(p =>
                    p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.Email.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.PhoneNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.Role.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.Equals(viewModel.StatusFilter, "All", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(viewModel.StatusFilter, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    filtered = filtered.Where(p => p.IsActive);
                }
                else if (string.Equals(viewModel.StatusFilter, "Suspended", StringComparison.OrdinalIgnoreCase))
                {
                    filtered = filtered.Where(p => !p.IsActive);
                }
            }

            if (!string.Equals(viewModel.RoleFilter, "All", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(p => string.Equals(p.Role, viewModel.RoleFilter, StringComparison.OrdinalIgnoreCase));
            }

            viewModel.Personnel = filtered.OrderByDescending(p => p.Role == "Admin").ThenBy(p => p.Name).ToList();

            return View(viewModel);
        }

        [Authorize(Roles = "SharannOSSuperAdmin,ClientAdmin,TenantAdmin,PropertyManager,Admin,Manager,OrganizationAdmin,HotelManager")]
        [HttpGet]
        public async Task<IActionResult> StaffProfile(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null || !await CanAccessStaffAsync(user))
            {
                return Json(new { success = false, message = "Staff member not found." });
            }

            var roles = await _userManager.GetRolesAsync(user);
            var role = roles.Count == 0 ? "User" : GetPrimaryRole(roles);
            var isLocked = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;
            var currentUserId = User != null ? _userManager.GetUserId(User) : null;
            var visiblePropertyIds = await GetVisiblePropertyIdsAsync(await GetStaffScopeAsync());

            var staffItem = new StaffMemberItemViewModel
            {
                Id = user.Id,
                Name = !string.IsNullOrWhiteSpace(user.Name) ? user.Name : (user.UserName ?? "Staff Member"),
                Email = user.Email ?? string.Empty,
                PhoneNumber = user.PhoneNumber ?? string.Empty,
                Role = role,
                Status = user.status ?? "1",
                IsLockedOut = isLocked,
                Monogram = GenerateMonogram(user.Name, user.Email),
                IsCurrentUser = user.Id == currentUserId
            };

            // Correlated Housekeeping Tasks (up to 5 recent/active)
            var hkTasks = new List<StaffAssignedTaskItem>();
            if (!string.IsNullOrWhiteSpace(user.Name))
            {
                hkTasks = await _context.HousekeepingTasks
                    .Where(t => t.AssignedTo == user.Name
                        && (visiblePropertyIds == null || (t.Room != null && visiblePropertyIds.Contains(t.Room.PropertyId))))
                    .OrderByDescending(t => t.CreatedAt)
                    .Take(5)
                    .Select(t => new StaffAssignedTaskItem
                    {
                        Id = t.Id,
                        RoomName = t.RoomName,
                        TaskType = t.TaskType,
                        Priority = t.Priority,
                        Status = t.Status,
                        CreatedAt = t.CreatedAt
                    })
                    .ToListAsync();
            }

            // Correlated IRD Orders (up to 5 recent/active)
            var irdOrders = new List<StaffAssignedOrderItem>();
            if (!string.IsNullOrWhiteSpace(user.Name))
            {
                irdOrders = await _context.FoodOrders
                    .Where(o => o.AssignedRunnerName == user.Name
                        && (visiblePropertyIds == null || visiblePropertyIds.Contains(o.PropertyId)))
                    .OrderByDescending(o => o.CreatedAt)
                    .Take(5)
                    .Select(o => new StaffAssignedOrderItem
                    {
                        Id = o.Id,
                        RoomName = o.RoomName,
                        GuestName = o.GuestName,
                        TotalAmount = o.TotalAmount,
                        Status = o.Status,
                        CreatedAt = o.CreatedAt
                    })
                    .ToListAsync();
            }

            // Attributable Audit Logs
            var userEmail = user.Email ?? string.Empty;
            var auditLogs = await _context.HotelAuditLogs
                .Where(l => l.Actor == userEmail || (l.EntityName == "ApplicationUsers" && l.EntityId == user.Id))
                .OrderByDescending(l => l.Timestamp)
                .Take(5)
                .Select(l => new StaffAuditLogItem
                {
                    Id = l.Id,
                    Action = l.Action,
                    EntityName = l.EntityName,
                    EntityId = l.EntityId,
                    Timestamp = l.Timestamp.ToString("dd-MMM-yyyy HH:mm"),
                    Channel = l.Channel
                })
                .ToListAsync();

            var profileModel = new StaffProfileDrawerViewModel
            {
                Staff = staffItem,
                HousekeepingTasks = hkTasks,
                IrdOrders = irdOrders,
                RecentAuditLogs = auditLogs
            };

            return Json(new { success = true, data = profileModel });
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpGet]
        public async Task<IActionResult> RegisterEdit(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null || !await CanAccessStaffAsync(user))
            {
                return NotFound();
            }
            return RedirectToAction(nameof(RegisterView));
        }

        [Authorize(Roles = "Admin,OrganizationAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CurrentProperty)]
        [HotelStaffMutation("model.Id", "model.Role", null, OrganizationScope = false)]
        public async Task<IActionResult> RegisterUpdate([FromForm] UpdateStaffInputModel model)
        {
            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
                return Json(new { status = 400, success = false, message = errors });
            }

            var user = await _userManager.FindByIdAsync(model.Id);
            if (user == null || !await CanAccessStaffAsync(user))
            {
                return Json(new { status = 404, success = false, message = "Staff member not found." });
            }

            var existingUserByEmail = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (existingUserByEmail != null && existingUserByEmail.Id != user.Id)
            {
                return Json(new { status = 400, success = false, message = "Email is already in use by another user." });
            }

            // Governance protection: Last Admin cannot be demoted away from Admin
            var currentRoles = await _userManager.GetRolesAsync(user);
            var isCurrentlyAdmin = currentRoles.Contains("Admin");
            var newRole = string.IsNullOrWhiteSpace(model.Role) ? "User" : model.Role.Trim();
            if (!AssignableStaffRoles.Contains(newRole)) return Forbid();

            if (isCurrentlyAdmin && newRole != "Admin")
            {
                var totalAdmins = (await _userManager.GetUsersInRoleAsync("Admin")).Count;
                if (totalAdmins <= 1)
                {
                    return Json(new { status = 400, success = false, message = "Governance protection: Cannot demote the sole remaining administrator account." });
                }
            }

            user.Name = model.Name.Trim();
            user.Email = model.Email.Trim();
            user.UserName = model.Email.Trim();
            user.PhoneNumber = model.MobileNo?.Trim() ?? string.Empty;

            var result = await _userManager.UpdateAsync(user);
            if (result.Succeeded)
            {
                // Update role
                if (!await _roleManager.RoleExistsAsync(newRole))
                {
                    await _roleManager.CreateAsync(new IdentityRole(newRole));
                }
                await _userManager.RemoveFromRolesAsync(user, currentRoles);
                await _userManager.AddToRoleAsync(user, newRole);

                // Audit log
                var actor = User.Identity?.Name ?? "Admin";
                _context.HotelAuditLogs.Add(new Domain.Operations.HotelAuditLog
                {
                    EntityName = "ApplicationUsers",
                    EntityId = user.Id,
                    Action = "UpdateStaffUser",
                    Actor = actor,
                    Channel = "WebAdmin",
                    DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { user.Email, user.Name, Role = newRole })
                });
                await _context.SaveChangesAsync();

                return Json(new { status = 200, success = true, message = $"Staff member '{user.Name}' updated successfully." });
            }
            else
            {
                return Json(new { status = 400, success = false, message = string.Join("; ", result.Errors.Select(e => e.Description)) });
            }

        }

        [Authorize(Roles = "Admin,OrganizationAdmin")] 
        [HttpPost]
        [ValidateAntiForgeryToken]
        [HotelScopedEndpoint(HotelPermissions.StaffManage, HotelEndpointTarget.CurrentProperty)]
        [HotelStaffMutation("userId", null, null, OrganizationScope = false)]
        public async Task<IActionResult> RegisterStatus(string userId, int status)
        {
            if (status is not (0 or 1)) return BadRequest();
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null || !await CanAccessStaffAsync(user))
            {
                return Json(new { status = 404, success = false, message = "Staff member not found." });
            }

            var currentUserId = _userManager.GetUserId(User);

            // Anti-self-lockout
            if (userId == currentUserId && status == 0)
            {
                return Json(new { status = 400, success = false, message = "Self-lockout protection: You cannot suspend your own active administrator account." });
            }

            // Governance protection: Cannot suspend the sole active administrator
            if (status == 0 && await _userManager.IsInRoleAsync(user, "Admin"))
            {
                var activeAdmins = (await _userManager.GetUsersInRoleAsync("Admin")).Count(u => u.status == "1");
                if (activeAdmins <= 1)
                {
                    return Json(new { status = 400, success = false, message = "Governance protection: Cannot suspend the sole active administrator account." });
                }
            }
            
            user.status = status == 1 ? "1" : "0";
            var updateResult = await _userManager.UpdateAsync(user);
            if (updateResult.Succeeded)
            {
                if (status == 0)
                {
                    // Invalidate active session security stamp immediately
                    await _userManager.UpdateSecurityStampAsync(user);
                }

                var actor = User.Identity?.Name ?? "Admin";
                _context.HotelAuditLogs.Add(new Domain.Operations.HotelAuditLog
                {
                    EntityName = "ApplicationUsers",
                    EntityId = user.Id,
                    Action = status == 1 ? "StaffAccountRestored" : "StaffAccountSuspended",
                    Actor = actor,
                    Channel = "WebAdmin",
                    DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { user.Email, user.Name, Status = status == 1 ? "Active" : "Suspended" })
                });
                await _context.SaveChangesAsync();

                return Json(new { status = 200, success = true, message = $"Staff member has been {(status == 1 ? "restored to active status" : "suspended successfully")}." });
            }

            return Json(new { status = 500, success = false, message = "Failed to update staff status." });
        }

        [HttpPost]
        public async Task<IActionResult> ForgotPassword(string email)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                return Json(new { status = 400, message = "This email id does not exist" });
            }
            else
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                // Encode the token to make it URL-safe
                var encodedToken = WebUtility.UrlEncode(token);
                var userEmail = user.Email ?? email;
                var resetLink = Url.Action("ResetPasswordView", "AdminAuth", new { token = encodedToken, email = userEmail }, Request.Scheme);

                string path = Path.Combine(webHostEnvironment.WebRootPath, "Template/SendResePasstLink.cshtml");
                string htmlString = System.IO.File.ReadAllText(path);
                htmlString = htmlString.Replace("{{User}}", user.Name);
                htmlString = htmlString.Replace("{{Url}}", resetLink);
                var subject = "Reset Password!";
                var message = htmlString;
                bool emailSent = await emailSender.EmailSendAsync(userEmail, subject, message);

                return Json(new { status = 200, message = "Please check your mail" });
            }
        }

        public IActionResult ResetPasswordView()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> ResetPassword(string token, string email, string newPassword)
        {
            token = HttpUtility.UrlDecode(token);

            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                return Json(new { status = 400, message = "Invalid email." });
            }
            var result = await _userManager.ResetPasswordAsync(user, token, newPassword);

            if (result.Succeeded)
            {
                return Json(new { status = 200, message = "Password has been reset successfully." });
            }
            else
            {             
                return Json(new { status = 400, message = "Invalid or expired token." });
            }
        }

        [Authorize]
        public IActionResult UpdatePasswordView()
        {
            return View();
        }

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> UpdatePassword(string currentPassword, string newPassword)
        {
            // Get the logged-in user
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
            {
                return Json(new { status = 400, message = "User not found." });
            }
            // Change the password
            var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);

            if (result.Succeeded)
            {
                return Json(new { status = 200, message = "Password has been updated successfully." });
            }
            else
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                return Json(new { status = 400, message = $"Password update failed: {errors}" });
            }
        }

        [Authorize]
        [HttpGet]        
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return Redirect("/AdminAuth/Loginview");
        }

        private static string GenerateMonogram(string? name, string? email)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
                }
                if (parts.Length == 1 && parts[0].Length >= 2)
                {
                    return parts[0].Substring(0, 2).ToUpperInvariant();
                }
                if (parts.Length == 1 && parts[0].Length == 1)
                {
                    return char.ToUpperInvariant(parts[0][0]).ToString();
                }
            }

            if (!string.IsNullOrWhiteSpace(email))
            {
                var clean = email.Trim();
                if (clean.Length >= 2)
                {
                    return clean.Substring(0, 2).ToUpperInvariant();
                }
                return clean.ToUpperInvariant();
            }

            return "SH";
        }
    }
}
