using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.ViewModels.Staff;

public class StaffDirectoryViewModel
{
    public List<StaffMemberItemViewModel> Personnel { get; set; } = new();

    // Authoritative KPIs (100% Grounded in Identity/DB state)
    public int TotalPersonnel { get; set; }
    public int ActiveAccounts { get; set; }
    public int SuspendedAccounts { get; set; }
    public int AdministratorsCount { get; set; }
    public int OperationalStaffCount { get; set; }

    // Active Filters
    public string? SearchQuery { get; set; }
    public string? StatusFilter { get; set; } = "All"; // "All", "Active", "Suspended"
    public string? RoleFilter { get; set; } = "All";

    // Current User Context (for anti-self-lockout)
    public string CurrentUserId { get; set; } = string.Empty;
    public bool CanManageStaff { get; set; } = true;

    // Authoritative Roles for Dropdown
    public List<string> AvailableRoles { get; set; } = new()
    {
        "Admin",
        "Owner",
        "Accounts",
        "Finance",
        "Spa",
        "Laundry",
        "Transport",
        "Valet",
        "Manager",
        "FrontDesk",
        "Housekeeping",
        "FnbService",
        "KitchenChef",
        "Concierge",
        "Maintenance"
    };
}

public class StaffMemberItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Role { get; set; } = "User";
    public string Status { get; set; } = "1";
    public bool IsLockedOut { get; set; }
    public string Monogram { get; set; } = string.Empty;

    // Correlated Operational Duties (Housekeeping & IRD)
    public int ActiveHousekeepingDuties { get; set; }
    public int ActiveIrdDuties { get; set; }
    public int TotalActiveDuties => ActiveHousekeepingDuties + ActiveIrdDuties;

    // Governance & Protection
    public bool IsCurrentUser { get; set; }
    public bool IsLastAdmin { get; set; }
    public bool IsActive => Status == "1" && !IsLockedOut;
}

public class StaffProfileDrawerViewModel
{
    public StaffMemberItemViewModel Staff { get; set; } = new();
    public List<StaffAssignedTaskItem> HousekeepingTasks { get; set; } = new();
    public List<StaffAssignedOrderItem> IrdOrders { get; set; } = new();
    public List<StaffAuditLogItem> RecentAuditLogs { get; set; } = new();
}

public class StaffAssignedTaskItem
{
    public int Id { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string TaskType { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class StaffAssignedOrderItem
{
    public int Id { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class StaffAuditLogItem
{
    public long Id { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
}

public class RegisterStaffInputModel
{
    [Required(ErrorMessage = "Staff full name is required")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Name must be between 2 and 100 characters")]
    [Display(Name = "Full Name")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Work email address is required")]
    [EmailAddress(ErrorMessage = "Enter a valid email address")]
    [Display(Name = "Email Address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Mobile contact number is required")]
    [Phone(ErrorMessage = "Enter a valid phone number")]
    [Display(Name = "Mobile Number")]
    public string MobileNo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters long per hotel policy")]
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm the password")]
    [DataType(DataType.Password)]
    [Compare("Password", ErrorMessage = "Password and confirmation password do not match")]
    [Display(Name = "Confirm Password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Operational access role is required")]
    [Display(Name = "Operational Role")]
    public string Role { get; set; } = "FrontDesk";
}

public class UpdateStaffInputModel
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [Required(ErrorMessage = "Staff full name is required")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Name must be between 2 and 100 characters")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Work email address is required")]
    [EmailAddress(ErrorMessage = "Enter a valid email address")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Mobile contact number is required")]
    [Phone(ErrorMessage = "Enter a valid phone number")]
    public string MobileNo { get; set; } = string.Empty;

    [Required(ErrorMessage = "Operational role is required")]
    public string Role { get; set; } = "FrontDesk";
}
