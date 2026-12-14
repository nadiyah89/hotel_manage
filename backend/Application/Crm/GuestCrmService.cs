using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Crm;

/// <summary>
/// Authoritative CRM service governing guest profiles, VIP recognition, and stay history.
/// </summary>
public class GuestCrmService
{
    private readonly ApplicationDbContext db;
    private readonly HotelAuditService? _auditService;
    private readonly ILogger<GuestCrmService>? logger;

    public GuestCrmService(ApplicationDbContext db, HotelAuditService? auditService = null, ILogger<GuestCrmService>? logger = null)
    {
        this.db = db;
        _auditService = auditService;
        this.logger = logger;
    }

    public GuestCrmService(ApplicationDbContext db, ILogger<GuestCrmService>? logger)
        : this(db, null, logger) { }
    /// <summary>
    /// Finds an existing guest profile by mobile number or email, or creates a new one to prevent duplication.
    /// </summary>
    public async Task<GuestProfile> GetOrCreateProfileAsync(
        string fullName,
        string mobileNo,
        string? email = null,
        string? address = null,
        int tenantId = 1)
    {
        var cleanPhone = mobileNo.Trim();
        var cleanEmail = email?.Trim().ToLowerInvariant();

        // 1. Try match by mobile
        var profile = await db.GuestProfiles
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.MobileNo == cleanPhone);

        // 2. Try match by email if phone didn't match and email is present
        if (profile == null && !string.IsNullOrWhiteSpace(cleanEmail))
        {
            profile = await db.GuestProfiles
                .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Email.ToLower() == cleanEmail);
        }

        if (profile != null)
        {
            // Update latest contact info if missing
            if (string.IsNullOrWhiteSpace(profile.Email) && !string.IsNullOrWhiteSpace(cleanEmail))
                profile.Email = cleanEmail;
            if (string.IsNullOrWhiteSpace(profile.Address) && !string.IsNullOrWhiteSpace(address))
                profile.Address = address.Trim();

            profile.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return profile;
        }

        // 3. Create fresh profile
        profile = new GuestProfile
        {
            FullName = fullName.Trim(),
            TenantId = tenantId,
            MobileNo = cleanPhone,
            Email = cleanEmail ?? string.Empty,
            Address = address?.Trim() ?? string.Empty,
            VipTier = GuestVipTier.Standard,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.GuestProfiles.Add(profile);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS CRM] Created new guest profile {ProfileId} for {FullName} ({MobileNo}).",
            profile.Id, profile.FullName, profile.MobileNo);

        return profile;
    }

    /// <summary>
    /// Updates operational and guest-visible preferences.
    /// </summary>
    public async Task<string?> UpdatePreferencesAsync(
        int profileId,
        string roomPreferences,
        string dietaryRequirements,
        string accessibilityNeeds,
        DateTime? birthday = null,
        DateTime? anniversary = null,
        int tenantId = 1)
    {
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return "Guest profile not found.";

        profile.RoomPreferences = roomPreferences.Trim();
        profile.DietaryRequirements = dietaryRequirements.Trim();
        profile.AccessibilityNeeds = accessibilityNeeds.Trim();
        if (birthday.HasValue) profile.Birthday = birthday.Value;
        if (anniversary.HasValue) profile.Anniversary = anniversary.Value;
        profile.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>
    /// Updates confidential internal staff notes. Never exposed to guest APIs.
    /// </summary>
    public async Task<string?> UpdateStaffNotesAsync(int profileId, string notes, string actor = "Staff", int tenantId = 1)
    {
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return "Guest profile not found.";

        profile.InternalStaffNotes = notes.Trim();
        profile.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS CRM] Staff notes updated for profile {ProfileId} by {Actor}.", profileId, actor);
        return null;
    }

    /// <summary>
    /// Sets or upgrades a guest's VIP tier.
    /// </summary>
    public async Task<string?> SetVipTierAsync(int profileId, string vipTier, string actor = "Staff", int tenantId = 1)
    {
        if (!GuestVipTier.All.Contains(vipTier, StringComparer.OrdinalIgnoreCase))
            return $"Invalid VIP tier '{vipTier}'.";

        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return "Guest profile not found.";

        var oldTier = profile.VipTier;
        profile.VipTier = vipTier;
        profile.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        logger?.LogInformation("[SharannOS CRM] Profile {ProfileId} VIP tier updated from {Old} to {New} by {Actor}.",
            profileId, oldTier, vipTier, actor);
        return null;
    }

    /// <summary>
    /// Records a completed stay, updates metrics, and auto-promotes to RepeatGuest if currently Standard.
    /// </summary>
    public async Task RecordStayCompletedAsync(int profileId, decimal staySpend, DateTime stayDate, int tenantId = 1)
    {
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return;

        profile.TotalStaysCount++;
        profile.TotalLifetimeSpend += staySpend;
        profile.LastStayDate = stayDate;

        if (profile.TotalStaysCount >= 2 && profile.VipTier == GuestVipTier.Standard)
        {
            profile.VipTier = GuestVipTier.RepeatGuest;
        }

        profile.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Records a completed stay by mobile number.
    /// </summary>
    public async Task RecordCompletedStayAsync(string mobileNo, decimal staySpend, int tenantId = 1)
    {
        var profile = await db.GuestProfiles.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.MobileNo == mobileNo.Trim());
        if (profile == null) return;

        await RecordStayCompletedAsync(profile.Id, staySpend, DateTime.UtcNow, tenantId);
    }

    /// <summary>
    /// Queries all VIP and Repeat guests arriving on a given date.
    /// </summary>
    public async Task<List<GuestProfile>> GetVipArrivalsTodayAsync(DateTime date, int tenantId = 1)
    {
        var targetDate = date.Date;
        var arrivingBookings = await db.GuestBookings
            .Where(b => b.CheckInDate.Date == targetDate && b.Status != "Cancelled")
            .Select(b => b.MobileNo)
            .ToListAsync();

        return await db.GuestProfiles
            .Where(p => p.TenantId == tenantId && arrivingBookings.Contains(p.MobileNo) && p.VipTier != GuestVipTier.Standard)
            .ToListAsync();
    }

    /// <summary>
    /// Queries VIP guests currently in-house.
    /// </summary>
    public async Task<List<GuestProfile>> GetVipsInHouseAsync(int tenantId = 1)
    {
        var activeStayPhones = await db.CheckIns
            .Where(s => !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .Select(s => s.MobileNo)
            .Distinct()
            .ToListAsync();

        return await db.GuestProfiles
            .Where(p => p.TenantId == tenantId && activeStayPhones.Contains(p.MobileNo) && p.VipTier != GuestVipTier.Standard)
            .ToListAsync();
    }

    /// <summary>
    /// Projects guest profile into a sanitized guest-facing model.
    /// InternalStaffNotes are STRICTLY EXCLUDED to protect guest confidentiality.
    /// </summary>
    public async Task<GuestPreferenceDossierDto?> GetGuestFacingDossierAsync(int profileId, int tenantId = 1)
    {
        var profile = await db.GuestProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return null;

        return new GuestPreferenceDossierDto(
            ProfileId: profile.Id,
            FullName: profile.FullName,
            MobileNo: profile.MobileNo,
            Email: profile.Email,
            VipTier: profile.VipTier,
            TotalStaysCount: profile.TotalStaysCount,
            TotalLifetimeSpend: profile.TotalLifetimeSpend,
            LastStayDate: profile.LastStayDate,
            RoomPreferences: profile.RoomPreferences,
            DietaryRequirements: profile.DietaryRequirements,
            AccessibilityNeeds: profile.AccessibilityNeeds,
            Birthday: profile.Birthday,
            Anniversary: profile.Anniversary,
            IsVipOrRepeat: profile.VipTier != GuestVipTier.Standard
        );
    }

    /// <summary>
    /// Staff-facing projection with confidential operational notes for authorized personnel.
    /// </summary>
    public async Task<StaffGuestDossierDto?> GetStaffDossierAsync(int profileId, int tenantId = 1)
    {
        var profile = await db.GuestProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == profileId && p.TenantId == tenantId);
        if (profile == null) return null;

        return new StaffGuestDossierDto(
            ProfileId: profile.Id,
            FullName: profile.FullName,
            MobileNo: profile.MobileNo,
            Email: profile.Email,
            VipTier: profile.VipTier,
            TotalStaysCount: profile.TotalStaysCount,
            TotalLifetimeSpend: profile.TotalLifetimeSpend,
            LastStayDate: profile.LastStayDate,
            RoomPreferences: profile.RoomPreferences,
            DietaryRequirements: profile.DietaryRequirements,
            AccessibilityNeeds: profile.AccessibilityNeeds,
            InternalStaffNotes: profile.InternalStaffNotes,
            Birthday: profile.Birthday,
            Anniversary: profile.Anniversary,
            IsVipOrRepeat: profile.VipTier != GuestVipTier.Standard
        );
    }
}

public sealed record GuestPreferenceDossierDto(
    int ProfileId,
    string FullName,
    string MobileNo,
    string Email,
    string VipTier,
    int TotalStaysCount,
    decimal TotalLifetimeSpend,
    DateTime? LastStayDate,
    string RoomPreferences,
    string DietaryRequirements,
    string AccessibilityNeeds,
    DateTime? Birthday,
    DateTime? Anniversary,
    bool IsVipOrRepeat);

public sealed record StaffGuestDossierDto(
    int ProfileId,
    string FullName,
    string MobileNo,
    string Email,
    string VipTier,
    int TotalStaysCount,
    decimal TotalLifetimeSpend,
    DateTime? LastStayDate,
    string RoomPreferences,
    string DietaryRequirements,
    string AccessibilityNeeds,
    string InternalStaffNotes,
    DateTime? Birthday,
    DateTime? Anniversary,
    bool IsVipOrRepeat);
