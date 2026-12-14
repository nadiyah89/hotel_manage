using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Realtime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Realtime;

[Authorize]
public class HotelOperationsHub(
    ITenantContext tenantContext,
    ILogger<HotelOperationsHub> logger) : Hub
{
    private const string CurrentPropertyKey = "CurrentPropertyId";

    public override async Task OnConnectedAsync()
    {
        await RegisterAuthorizedGroupsAsync();
        await base.OnConnectedAsync();
    }

    public async Task RefreshGroups()
    {
        await LeaveCurrentGroupsAsync();
        await RegisterAuthorizedGroupsAsync();
    }

    public async Task<string> GetCurrentPropertyScope()
    {
        var tenantInfo = await tenantContext.GetCurrentAsync();
        return $"property:{tenantInfo.PropertyId}";
    }

    private async Task RegisterAuthorizedGroupsAsync()
    {
        var user = Context.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var tenantInfo = await tenantContext.GetCurrentAsync();
        var propertyId = tenantInfo.PropertyId;
        Context.Items[CurrentPropertyKey] = propertyId;

        // Base property group: all authorized staff active at this property
        await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}");

        var isSuperAdmin = user.IsInRole("SharannOSSuperAdmin");
        var isClientAdmin = user.IsInRole("ClientAdmin");
        var isAdmin = user.IsInRole("Admin") || user.IsInRole("TenantAdmin");
        var isManager = user.IsInRole("Manager") || user.IsInRole("PropertyManager");
        var isManagement = isSuperAdmin || isClientAdmin || isAdmin || isManager;

        if (isManagement)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Manager}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.FrontDesk}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Housekeeping}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Maintenance}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Kitchen}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Fnb}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Concierge}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Transport}");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Accounts}");
        }
        else
        {
            if (user.IsInRole("FrontDesk"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.FrontDesk}");
            }

            if (user.IsInRole("Housekeeping"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Housekeeping}");
            }

            if (user.IsInRole("Maintenance"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Maintenance}");
            }

            if (user.IsInRole("KitchenChef"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Kitchen}");
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Fnb}");
            }

            if (user.IsInRole("FnbService"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Fnb}");
            }

            if (user.IsInRole("Concierge"))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Concierge}");
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{RealtimeDepartments.Transport}");
            }
        }

        // Department roles introduced after the original front-office groups.
        foreach (var department in new[] { "spa", "laundry", "valet", "transport", "accounts" })
        {
            if (isManagement || Dotnetdashboard.Domain.Security.HotelRoleAccess.NotificationDepartments(user).Contains(department))
                await Groups.AddToGroupAsync(Context.ConnectionId, $"property:{propertyId}:{department}");
        }

        var userId = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? user.Identity.Name;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
        }

        logger.LogInformation(
            "[SharannOS RealTime] Connection {ConnectionId} for User {User} joined groups for Property #{PropertyId}.",
            Context.ConnectionId, user.Identity.Name, propertyId);
    }

    private async Task LeaveCurrentGroupsAsync()
    {
        if (Context.Items.TryGetValue(CurrentPropertyKey, out var propObj) && propObj is int oldPropertyId)
        {
            foreach (var department in new[] { "spa", "laundry", "valet" })
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{department}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Manager}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.FrontDesk}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Housekeeping}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Maintenance}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Kitchen}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Fnb}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Concierge}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Transport}");
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"property:{oldPropertyId}:{RealtimeDepartments.Accounts}");
        }
    }
}
