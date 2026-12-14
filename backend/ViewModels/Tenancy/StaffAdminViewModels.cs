using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;

namespace Dotnetdashboard.ViewModels.Tenancy;

public class StaffMemberItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Status { get; set; } = "1";
    public bool IsActive => Status != "0";
    public List<string> Roles { get; set; } = new();
    public string PrimaryRole => Roles.FirstOrDefault(r => r != "User") ?? (Roles.FirstOrDefault() ?? "Staff");
    public List<StaffPropertyMembershipItem> Memberships { get; set; } = new();
    public int AssignedPropertyCount => Memberships.Count(m => m.IsActive);
    public DateTime? CreatedAt { get; set; }
    public string? LastLoginDisplay { get; set; }
}

public class StaffPropertyMembershipItem
{
    public int MembershipId { get; set; }
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string AccessRole { get; set; } = UserPropertyAccessRole.Staff;
    public bool IsActive { get; set; } = true;
}

public class StaffAdminDashboardSummary
{
    public int TotalStaff { get; set; }
    public int ActiveStaff { get; set; }
    public int InactiveStaff { get; set; }
    public int TotalProperties { get; set; }
    public int UnassignedStaffCount { get; set; }
    public Dictionary<string, int> RoleDistribution { get; set; } = new();
    public List<string> StaffingWarnings { get; set; } = new();
}

public class StaffMatrixRow
{
    public string UserId { get; set; } = string.Empty;
    public string StaffName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PrimaryRole { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public Dictionary<int, string?> PropertyAccess { get; set; } = new();
}

public class CreateStaffRequest
{
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Password { get; set; }
    public string? PhoneNumber { get; set; }
    public List<string> Roles { get; set; } = new();
    public List<int> PropertyIds { get; set; } = new();
    public string AccessRole { get; set; } = UserPropertyAccessRole.Staff;
    public bool IsActive { get; set; } = true;
}

public class EditStaffRequest
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public List<string> Roles { get; set; } = new();
}
