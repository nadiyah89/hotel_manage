using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Tenancy;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Dotnetdashboard.Application.Tenancy;

public static class ReadinessStatus
{
    public const string Ready = "READY";
    public const string SetupRequired = "SETUP REQUIRED";
    public const string Optional = "OPTIONAL";
    public const string NotApplicable = "NOT APPLICABLE";
}

public class ReadinessItem
{
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = ReadinessStatus.SetupRequired;
    public bool IsBlocker { get; set; }
    public string Message { get; set; } = string.Empty;
    public int ActionStep { get; set; } = 1;
}

public class PropertyReadinessReport
{
    public int PropertyId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public string PropertyCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string CurrentStatus { get; set; } = TenantStatus.SetupRequired;
    public List<ReadinessItem> Items { get; set; } = new();

    public bool IsReadyForActivation => Items.Where(i => i.IsBlocker).All(i => i.Status == ReadinessStatus.Ready);
    public int BlockersCount => Items.Count(i => i.IsBlocker && i.Status != ReadinessStatus.Ready);
    public int ReadyCount => Items.Count(i => i.Status == ReadinessStatus.Ready);
    public int TotalCount => Items.Count;
}

public class PropertyReadinessEvaluator(
    ApplicationDbContext db,
    IConfiguration configuration,
    IOptions<CashfreeOptions>? cashfreeOptions = null)
{
    public async Task<PropertyReadinessReport> EvaluateAsync(int propertyId, CancellationToken cancellationToken = default)
    {
        var property = await db.HotelProperties
            .Include(p => p.Tenant)
            .FirstOrDefaultAsync(p => p.Id == propertyId, cancellationToken);

        var report = new PropertyReadinessReport
        {
            PropertyId = propertyId,
            PropertyName = property?.Name ?? $"Property #{propertyId}",
            PropertyCode = property?.PropertyCode ?? string.Empty,
            TenantName = property?.Tenant?.Name ?? "Unknown Tenant",
            CurrentStatus = property?.Status ?? TenantStatus.SetupRequired
        };

        var profile = await db.CompanyProfiles
            .FirstOrDefaultAsync(c => c.PropertyId == propertyId, cancellationToken);

        var features = await db.PropertyFeatureSettings
            .FirstOrDefaultAsync(s => s.PropertyId == propertyId, cancellationToken)
            ?? new PropertyFeatureSettings { PropertyId = propertyId };

        // 1. PROPERTY IDENTITY (Mandatory Blocker)
        var hasValidName = !string.IsNullOrWhiteSpace(profile?.HotelName) &&
            !profile.HotelName.Contains("Pending", StringComparison.OrdinalIgnoreCase);
        var hasValidAddress = !string.IsNullOrWhiteSpace(profile?.Address) &&
            !profile.Address.Contains("pending configuration", StringComparison.OrdinalIgnoreCase);
        var hasValidCity = !string.IsNullOrWhiteSpace(profile?.City) &&
            !profile.City.Contains("Pending", StringComparison.OrdinalIgnoreCase);

        var identityReady = profile != null && hasValidName && hasValidAddress && hasValidCity;
        report.Items.Add(new ReadinessItem
        {
            Category = "Identity",
            Name = "Property Identity & Location",
            Status = identityReady ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = identityReady
                ? $"Configured as '{profile!.HotelName}', {profile.City}."
                : "Hotel display name, physical address, and city must be configured.",
            ActionStep = 1
        });

        // 2. LEGAL & TAX (Mandatory Blocker)
        var hasTaxId = !string.IsNullOrWhiteSpace(profile?.GstNo) || !string.IsNullOrWhiteSpace(profile?.PanNo) || !string.IsNullOrWhiteSpace(profile?.RegdNo);
        report.Items.Add(new ReadinessItem
        {
            Category = "Legal & Tax",
            Name = "Legal & Tax Registration",
            Status = hasTaxId ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = hasTaxId
                ? $"Registered with GST/PAN/Reg #{profile?.GstNo ?? profile?.PanNo ?? profile?.RegdNo}."
                : "GSTIN or PAN registration details required for billing compliance.",
            ActionStep = 2
        });

        // 3. STAY POLICIES (Mandatory Blocker)
        var hasCheckInPolicy = !string.IsNullOrWhiteSpace(profile?.CheckInTime) && !string.IsNullOrWhiteSpace(profile?.CheckOutTime);
        report.Items.Add(new ReadinessItem
        {
            Category = "Policies",
            Name = "Stay Check-In / Check-Out Policies",
            Status = hasCheckInPolicy ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = hasCheckInPolicy
                ? $"Standard Check-in: {profile!.CheckInTime} | Check-out: {profile.CheckOutTime}."
                : "Standard check-in and check-out times must be specified.",
            ActionStep = 4
        });

        // 4. ROOM CATEGORIES (Mandatory Blocker)
        var categoryCount = await db.RoomCategories
            .CountAsync(c => c.PropertyId == propertyId && c.IsActive, cancellationToken);
        report.Items.Add(new ReadinessItem
        {
            Category = "Inventory",
            Name = "Room Categories",
            Status = categoryCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = categoryCount > 0
                ? $"{categoryCount} active room category(ies) established."
                : "At least one active room category is required before activation.",
            ActionStep = 5
        });

        // 5. ROOM INVENTORY (Mandatory Blocker)
        var activeRoomCount = await db.Room
            .CountAsync(r => r.PropertyId == propertyId && r.Status == 1 &&
                r.RoomCategoryId.HasValue && db.RoomCategories.Any(c =>
                    c.Id == r.RoomCategoryId.Value && c.PropertyId == propertyId && c.IsActive), cancellationToken);
        report.Items.Add(new ReadinessItem
        {
            Category = "Inventory",
            Name = "Active Room Inventory",
            Status = activeRoomCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = activeRoomCount > 0
                ? $"{activeRoomCount} active physical room(s) provisioned."
                : "At least one active room linked to an active category is required.",
            ActionStep = 5
        });

        // 6. ROOM QR DERIVATION (Mandatory Blocker)
        report.Items.Add(new ReadinessItem
        {
            Category = "Inventory",
            Name = "Room Digital Services QR Derivation",
            Status = activeRoomCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = activeRoomCount > 0
                ? "Durable QR cryptographic passes ready for batch tent-card generation."
                : "Requires physical rooms to enable QR access derivation.",
            ActionStep = 5
        });

        // 7. STAFF & ACCESS (Mandatory Blocker)
        var assignedStaffCount = property == null ? 0 : await db.UserPropertyAccesses
            .CountAsync(a => a.PropertyId == propertyId && a.TenantId == property.TenantId && a.IsActive &&
                db.Users.Any(u => u.Id == a.UserId && u.TenantId == property.TenantId && u.status != "0"), cancellationToken);
        report.Items.Add(new ReadinessItem
        {
            Category = "Staffing",
            Name = "Operational Staff Memberships",
            Status = assignedStaffCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = assignedStaffCount > 0
                ? $"{assignedStaffCount} authorized user(s) assigned to this property."
                : "At least one active manager or staff user from this organization must be assigned.",
            ActionStep = 11
        });

        // 8. DINING VENUES (Conditional)
        var isDiningEnabled = features.EnableRestaurantPos || features.EnableRoomService;
        if (isDiningEnabled)
        {
            var venueCount = await db.DiningVenues
                .CountAsync(v => v.PropertyId == propertyId && v.IsActive, cancellationToken);
            report.Items.Add(new ReadinessItem
            {
                Category = "Dining",
                Name = "Dining Venues & Tables",
                Status = venueCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
                IsBlocker = false, // Soft warning, does not block initial hotel activation if room-only initially
                Message = venueCount > 0
                    ? $"{venueCount} active dining venue(s) configured."
                    : "Dining is enabled, but no dining venues exist. Create a venue or disable dining.",
                ActionStep = 7
            });
        }
        else
        {
            report.Items.Add(new ReadinessItem
            {
                Category = "Dining",
                Name = "Dining Module",
                Status = ReadinessStatus.NotApplicable,
                IsBlocker = false,
                Message = "Dining module is currently disabled for this property.",
                ActionStep = 6
            });
        }

        // 9. SPA / WELLNESS (Conditional)
        if (features.EnableSpaModule)
        {
            var spaRoomCount = await db.SpaTreatmentRooms
                .CountAsync(r => r.PropertyId == propertyId, cancellationToken);
            report.Items.Add(new ReadinessItem
            {
                Category = "Wellness",
                Name = "Spa Treatment Facilities",
                Status = spaRoomCount > 0 ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
                IsBlocker = false,
                Message = spaRoomCount > 0
                    ? $"{spaRoomCount} treatment room(s) available."
                    : "Spa is enabled, but no treatment rooms configured.",
                ActionStep = 8
            });
        }
        else
        {
            report.Items.Add(new ReadinessItem
            {
                Category = "Wellness",
                Name = "Spa & Wellness Module",
                Status = ReadinessStatus.NotApplicable,
                IsBlocker = false,
                Message = "Spa module is disabled for this property.",
                ActionStep = 6
            });
        }

        // 10. FINANCE & INVOICE NUMBERING (Mandatory Blocker)
        var hasInvoicePrefix = !string.IsNullOrWhiteSpace(profile?.InvoicePrefix);
        report.Items.Add(new ReadinessItem
        {
            Category = "Finance",
            Name = "Invoice Prefix & Sequential Numbering",
            Status = hasInvoicePrefix ? ReadinessStatus.Ready : ReadinessStatus.SetupRequired,
            IsBlocker = true,
            Message = hasInvoicePrefix
                ? $"Prefix configured as '{profile!.InvoicePrefix}' (Format: {profile.InvoicePrefix}-{DateTime.UtcNow.Year}-XXXXX)."
                : "Invoice prefix required for tax invoice sequencing.",
            ActionStep = 9
        });

        // 11. INTEGRATIONS & PROVIDERS (Truthful status, Non-blocking)
        var cfOpts = cashfreeOptions?.Value;
        var cfStatus = cfOpts?.Enabled == true
            ? (string.Equals(cfOpts.Environment, "production", StringComparison.OrdinalIgnoreCase) ? "Live Configured" : "Sandbox Configured")
            : "Not Configured (Non-live safe)";

        report.Items.Add(new ReadinessItem
        {
            Category = "Integrations",
            Name = "Cashfree Payment Gateway",
            Status = cfOpts?.Enabled == true ? ReadinessStatus.Ready : ReadinessStatus.Optional,
            IsBlocker = false,
            Message = $"Current state: {cfStatus}. Cash/card/room-charge settlement operates without Cashfree.",
            ActionStep = 10
        });

        var emailHost = configuration["Smtp:Host"];
        var emailReady = !string.IsNullOrWhiteSpace(emailHost);
        report.Items.Add(new ReadinessItem
        {
            Category = "Integrations",
            Name = "Email Delivery (SMTP)",
            Status = emailReady ? ReadinessStatus.Ready : ReadinessStatus.Optional,
            IsBlocker = false,
            Message = emailReady
                ? "Platform SMTP gateway configured."
                : "SMTP not configured. Local simulation / in-app notifications active.",
            ActionStep = 10
        });

        var waEnabled = string.Equals(configuration["Automation:WhatsApp:Enabled"], "true", StringComparison.OrdinalIgnoreCase);
        var waPhoneId = configuration["Automation:WhatsApp:PhoneNumberId"];
        var waReady = waEnabled && !string.IsNullOrWhiteSpace(waPhoneId);
        report.Items.Add(new ReadinessItem
        {
            Category = "Integrations",
            Name = "WhatsApp Gateway (Meta Cloud API)",
            Status = waReady ? ReadinessStatus.Ready : ReadinessStatus.Optional,
            IsBlocker = false,
            Message = waReady
                ? "Meta WhatsApp Cloud API configured."
                : "WhatsApp gateway optional. In-app real-time operational feeds active.",
            ActionStep = 10
        });

        return report;
    }
}
