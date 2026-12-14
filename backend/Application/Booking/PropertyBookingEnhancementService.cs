using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;

namespace Dotnetdashboard.Application.Booking;

/// <summary>
/// Authoritative service for managing property booking enhancements (Add-Ons).
/// Provides:
/// - Property-scoped enhancement catalog retrieval with module-dependency enforcement
/// - Seed defaults for new properties without hardcoded hotel changes
/// - ClientAdmin / PropertyManager CRUD and status toggles
/// - Safe deterministic enhancement pricing calculations
/// </summary>
public class PropertyBookingEnhancementService
{
    private static readonly HashSet<string> SupportedFeatureFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "EnableRoomService", "EnableRestaurantPos", "EnableTransportService",
        "EnableSpaModule", "EnableSpecialOccasions", "EnableValetParking",
        "EnableConcierge", "EnableLaundryService", "EnableMinibar", "EnableWakeUpCalls"
    };

    public static bool IsSupportedFeatureFlag(string? flagName) =>
        string.IsNullOrWhiteSpace(flagName) || SupportedFeatureFlags.Contains(flagName.Trim());

    private readonly ApplicationDbContext _db;
    private readonly Configuration.PropertyConfigurationService _propertyConfig;
    private readonly ILogger<PropertyBookingEnhancementService>? _logger;

    public PropertyBookingEnhancementService(
        ApplicationDbContext db,
        Configuration.PropertyConfigurationService propertyConfig,
        ILogger<PropertyBookingEnhancementService>? logger = null)
    {
        _db = db;
        _propertyConfig = propertyConfig;
        _logger = logger;
    }

    /// <summary>
    /// Gets all booking enhancements configured for a property, auto-seeding standard templates if none exist.
    /// Admin view: includes disabled and hidden enhancements.
    /// </summary>
    public async Task<List<PropertyBookingEnhancement>> GetAllForPropertyAsync(int propertyId)
    {
        await EnsureDefaultsForPropertyAsync(propertyId);

        return await _db.PropertyBookingEnhancements
            .AsNoTracking()
            .Where(e => e.PropertyId == propertyId)
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.DisplayName)
            .ToListAsync();
    }

    /// <summary>
    /// Gets enhancements visible to the guest booking stepper for the given property.
    /// Strictly filters out:
    /// 1. Disabled enhancements (IsEnabled == false)
    /// 2. Enhancements marked BookingVisible == false
    /// 3. Enhancements whose dependent feature flag is disabled in PropertyFeatureSettings
    /// </summary>
    public async Task<List<PropertyBookingEnhancement>> GetAvailableForBookingAsync(int propertyId)
    {
        await EnsureDefaultsForPropertyAsync(propertyId);

        var features = await _propertyConfig.GetSettingsAsync(propertyId);

        var allItems = await _db.PropertyBookingEnhancements
            .AsNoTracking()
            .Where(e => e.PropertyId == propertyId && e.IsEnabled && e.BookingVisible)
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.DisplayName)
            .ToListAsync();

        var filtered = new List<PropertyBookingEnhancement>();
        foreach (var item in allItems)
        {
            if (IsFeatureAllowed(item.DependentFeatureFlag, features))
            {
                filtered.Add(item);
            }
        }

        return filtered;
    }

    /// <summary>
    /// Computes the exact base, tax, and total pricing for an enhancement line item based on its pricing type.
    /// Deterministic; no arbitrary expression scripting.
    /// </summary>
    public static (decimal BasePrice, decimal TaxAmount, decimal GrandTotal) CalculateEnhancementPrice(
        PropertyBookingEnhancement enhancement,
        int nights,
        int guests,
        int quantity = 1)
    {
        nights = Math.Max(1, nights);
        guests = Math.Max(1, guests);
        quantity = Math.Max(1, quantity);

        decimal totalBase = 0m;

        switch (enhancement.PricingType)
        {
            case BookingEnhancementPricingType.FixedPerBooking:
                totalBase = enhancement.Price * quantity;
                break;

            case BookingEnhancementPricingType.PerNight:
                totalBase = enhancement.Price * nights * quantity;
                break;

            case BookingEnhancementPricingType.PerGuest:
                totalBase = enhancement.Price * guests * quantity;
                break;

            case BookingEnhancementPricingType.PerGuestPerNight:
                totalBase = enhancement.Price * guests * nights * quantity;
                break;

            case BookingEnhancementPricingType.ComplimentaryOrRequest:
                totalBase = 0m;
                break;

            default:
                totalBase = enhancement.Price * quantity;
                break;
        }

        var taxRate = enhancement.TaxRate;
        var taxAmount = decimal.Round(totalBase * taxRate, 2, MidpointRounding.AwayFromZero);
        var grandTotal = totalBase + taxAmount;

        return (totalBase, taxAmount, grandTotal);
    }

    /// <summary>
    /// Creates a historical snapshot for a selected enhancement item.
    /// </summary>
    public BookingEnhancementSnapshot CreateSnapshot(
        PropertyBookingEnhancement enhancement,
        int guestBookingId,
        int nights,
        int guests,
        int quantity = 1,
        string? guestNotes = null)
    {
        var pricing = CalculateEnhancementPrice(enhancement, nights, guests, quantity);

        return new BookingEnhancementSnapshot
        {
            GuestBookingId = guestBookingId,
            PropertyBookingEnhancementId = enhancement.Id,
            Code = enhancement.Code,
            DisplayName = enhancement.DisplayName,
            Category = enhancement.Category,
            PricingType = enhancement.PricingType,
            UnitPrice = enhancement.Price,
            Quantity = quantity,
            NightsCount = Math.Max(1, nights),
            GuestsCount = Math.Max(1, guests),
            TotalBasePrice = pricing.BasePrice,
            TaxRate = enhancement.TaxRate,
            TaxAmount = pricing.TaxAmount,
            GrandTotal = pricing.GrandTotal,
            IsGuaranteed = enhancement.IsGuaranteed,
            OperationalHandoffType = enhancement.OperationalHandoffType,
            HandoffStatus = enhancement.OperationalHandoffType == BookingEnhancementHandoffType.None ? "NotApplicable" : "Pending",
            HandoffIdempotencyKey = $"BK{guestBookingId}_ENH{enhancement.Id}_{enhancement.OperationalHandoffType}",
            GuestNotes = guestNotes,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>
    /// Saves or updates an enhancement configuration item for a property.
    /// </summary>
    public async Task<PropertyBookingEnhancement> SaveEnhancementAsync(
        PropertyBookingEnhancement enhancement,
        string actor = "Admin")
    {
        enhancement.Code = enhancement.Code?.Trim().ToUpperInvariant() ?? string.Empty;
        enhancement.DisplayName = enhancement.DisplayName?.Trim() ?? string.Empty;
        enhancement.DependentFeatureFlag = string.IsNullOrWhiteSpace(enhancement.DependentFeatureFlag)
            ? null : enhancement.DependentFeatureFlag.Trim();
        if (!Regex.IsMatch(enhancement.Code, "^[A-Z][A-Z0-9_]{0,63}$") ||
            string.IsNullOrWhiteSpace(enhancement.DisplayName) || enhancement.DisplayName.Length > 128 ||
            enhancement.Price < 0 || enhancement.TaxRate is < 0 or > 1 ||
            !BookingEnhancementCategory.All.Contains(enhancement.Category) ||
            !BookingEnhancementPricingType.All.Contains(enhancement.PricingType) ||
            !BookingEnhancementHandoffType.All.Contains(enhancement.OperationalHandoffType) ||
            !IsSupportedFeatureFlag(enhancement.DependentFeatureFlag))
            throw new ArgumentException("Enter a valid identifier, name, price, tax rate, and configuration.");

        if (enhancement.PricingType == BookingEnhancementPricingType.ComplimentaryOrRequest &&
            (enhancement.Price != 0 || enhancement.TaxRate != 0))
            throw new ArgumentException("Complimentary requests must have zero price and tax.");
        if (!enhancement.IsGuaranteed && enhancement.OperationalHandoffType == BookingEnhancementHandoffType.None)
            throw new ArgumentException("A request-only add-on needs an operational handoff.");

        var requiredFeature = enhancement.OperationalHandoffType switch
        {
            BookingEnhancementHandoffType.Transport => "EnableTransportService",
            BookingEnhancementHandoffType.Spa => "EnableSpaModule",
            BookingEnhancementHandoffType.SpecialOccasion => "EnableSpecialOccasions",
            BookingEnhancementHandoffType.Valet => "EnableValetParking",
            _ => null
        };
        if (requiredFeature != null &&
            !string.Equals(enhancement.DependentFeatureFlag, requiredFeature, StringComparison.Ordinal))
            throw new ArgumentException($"This handoff requires the {requiredFeature} module dependency.");

        var property = await _db.HotelProperties.FindAsync(enhancement.PropertyId)
            ?? throw new InvalidOperationException($"Property #{enhancement.PropertyId} does not exist.");

        var duplicateCode = await _db.PropertyBookingEnhancements.AnyAsync(e =>
            e.PropertyId == enhancement.PropertyId && e.Id != enhancement.Id &&
            e.Code.ToUpper() == enhancement.Code);
        if (duplicateCode)
            throw new ArgumentException("This identifier is already used by another add-on at this property.");

        enhancement.TenantId = property.TenantId;
        enhancement.LastModifiedBy = actor;
        enhancement.UpdatedAt = DateTime.UtcNow;

        if (enhancement.Id == 0)
        {
            enhancement.CreatedAt = DateTime.UtcNow;
            _db.PropertyBookingEnhancements.Add(enhancement);
        }
        else
        {
            var existing = await _db.PropertyBookingEnhancements
                .FirstOrDefaultAsync(e => e.Id == enhancement.Id && e.PropertyId == enhancement.PropertyId)
                ?? throw new KeyNotFoundException($"Enhancement #{enhancement.Id} not found for Property #{enhancement.PropertyId}.");

            if (!string.Equals(existing.Code, enhancement.Code, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("An existing add-on identifier cannot be changed.");

            existing.DisplayName = enhancement.DisplayName;
            existing.Description = enhancement.Description;
            existing.Category = enhancement.Category;
            existing.PricingType = enhancement.PricingType;
            existing.Price = enhancement.Price;
            existing.TaxRate = enhancement.TaxRate;
            existing.IsGuaranteed = enhancement.IsGuaranteed;
            existing.BookingVisible = enhancement.BookingVisible;
            existing.IsEnabled = enhancement.IsEnabled;
            existing.DependentFeatureFlag = enhancement.DependentFeatureFlag;
            existing.OperationalHandoffType = enhancement.OperationalHandoffType;
            existing.SortOrder = enhancement.SortOrder;
            existing.TermsAndNotes = enhancement.TermsAndNotes;
            existing.LastModifiedBy = actor;
            existing.UpdatedAt = DateTime.UtcNow;

            enhancement = existing;
        }

        await _db.SaveChangesAsync();
        _logger?.LogInformation("[SharannOS Enhancements] Saved enhancement {Code} ({Name}) for Property #{PropertyId} by {Actor}",
            enhancement.Code, enhancement.DisplayName, enhancement.PropertyId, actor);

        return enhancement;
    }

    /// <summary>
    /// Toggles the enabled state of an enhancement for a property.
    /// </summary>
    public async Task<bool> ToggleEnabledAsync(int enhancementId, int propertyId, string actor = "Admin")
    {
        var item = await _db.PropertyBookingEnhancements
            .FirstOrDefaultAsync(e => e.Id == enhancementId && e.PropertyId == propertyId);

        if (item == null) return false;

        item.IsEnabled = !item.IsEnabled;
        item.UpdatedAt = DateTime.UtcNow;
        item.LastModifiedBy = actor;
        await _db.SaveChangesAsync();

        _logger?.LogInformation("[SharannOS Enhancements] Toggled enhancement #{Id} to IsEnabled={Enabled} by {Actor}",
            enhancementId, item.IsEnabled, actor);

        return true;
    }

    /// <summary>
    /// Seeds safe standard default templates for a property if it has no enhancements yet.
    /// Works universally for Hotel #100 or any other tenant/property with 0 code changes.
    /// </summary>
    public async Task EnsureDefaultsForPropertyAsync(int propertyId)
    {
        if (await _db.PropertyBookingEnhancements.AnyAsync(e => e.PropertyId == propertyId))
        {
            var legacyValet = await _db.PropertyBookingEnhancements.FirstOrDefaultAsync(e =>
                e.PropertyId == propertyId && e.Code == "VALET_PARKING" &&
                e.DisplayName == "Dedicated Secure Valet & EV Charging Reserve" &&
                e.OperationalHandoffType == BookingEnhancementHandoffType.None &&
                e.LastModifiedBy == "System");
            if (legacyValet != null)
            {
                legacyValet.OperationalHandoffType = BookingEnhancementHandoffType.Valet;
                legacyValet.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
            return;
        }

        var property = await _db.HotelProperties.FindAsync(propertyId);
        if (property == null) return;

        var defaults = new List<PropertyBookingEnhancement>
        {
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "BREAKFAST_PKG",
                DisplayName = "Royal Gourmet Buffet Breakfast",
                Description = "Full sumptuous artisanal morning spread served daily in our signature dining pavilion.",
                Category = BookingEnhancementCategory.Dining,
                PricingType = BookingEnhancementPricingType.PerGuestPerNight,
                Price = 1200m,
                TaxRate = 0.18m,
                IsGuaranteed = true,
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = "EnableRoomService",
                OperationalHandoffType = BookingEnhancementHandoffType.None,
                SortOrder = 10,
                TermsAndNotes = "Valid daily from 07:00 AM to 10:30 AM."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "AIRPORT_PICKUP",
                DisplayName = "Luxury Chauffeur Airport Transfer",
                Description = "Private luxury sedan transfer with chilled towels and mineral water on arrival.",
                Category = BookingEnhancementCategory.Transport,
                PricingType = BookingEnhancementPricingType.FixedPerBooking,
                Price = 3500m,
                TaxRate = 0.18m,
                IsGuaranteed = false, // Request subject to flight timing confirmation
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = "EnableTransportService",
                OperationalHandoffType = BookingEnhancementHandoffType.Transport,
                SortOrder = 20,
                TermsAndNotes = "Subject to flight schedule and vehicle dispatch confirmation."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "SPA_EXPERIENCE",
                DisplayName = "Signature Ayurvedic Wellness Ritual (60 Min)",
                Description = "Therapeutic bespoke rejuvenating massage blending royal essential herbs and calming oils.",
                Category = BookingEnhancementCategory.Wellness,
                PricingType = BookingEnhancementPricingType.PerGuest,
                Price = 4500m,
                TaxRate = 0.18m,
                IsGuaranteed = false, // Request subject to therapist slot availability
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = "EnableSpaModule",
                OperationalHandoffType = BookingEnhancementHandoffType.Spa,
                SortOrder = 30,
                TermsAndNotes = "Spa concierge will reach out to reserve your preferred treatment window."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "SPECIAL_OCCASION",
                DisplayName = "Royal Celebration Setup & Handcrafted Patisserie",
                Description = "Fresh exotic floral room arrangement, chef-crafted celebration cake, and celebratory welcome note.",
                Category = BookingEnhancementCategory.Celebration,
                PricingType = BookingEnhancementPricingType.FixedPerBooking,
                Price = 2500m,
                TaxRate = 0.18m,
                IsGuaranteed = true,
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = "EnableSpecialOccasions",
                OperationalHandoffType = BookingEnhancementHandoffType.SpecialOccasion,
                SortOrder = 40,
                TermsAndNotes = "Prepared in room prior to your arrival."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "EARLY_CHECKIN",
                DisplayName = "Priority Early Arrival Request (from 10:00 AM)",
                Description = "Request early room access ahead of the standard 14:00 check-in time.",
                Category = BookingEnhancementCategory.StayPreferences,
                PricingType = BookingEnhancementPricingType.ComplimentaryOrRequest,
                Price = 0m,
                TaxRate = 0.00m,
                IsGuaranteed = false, // Must be explicit request
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = null,
                OperationalHandoffType = BookingEnhancementHandoffType.FrontDeskAttention,
                SortOrder = 50,
                TermsAndNotes = "Subject to operational room readiness and departures on your arrival date."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "LATE_CHECKOUT",
                DisplayName = "Extended Leisure Departure Request (until 16:00)",
                Description = "Request late check-out privileges beyond the standard 11:00 AM check-out time.",
                Category = BookingEnhancementCategory.StayPreferences,
                PricingType = BookingEnhancementPricingType.ComplimentaryOrRequest,
                Price = 0m,
                TaxRate = 0.00m,
                IsGuaranteed = false, // Request-only
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = null,
                OperationalHandoffType = BookingEnhancementHandoffType.FrontDeskAttention,
                SortOrder = 60,
                TermsAndNotes = "Subject to hotel occupancy and room turnover schedule on departure date."
            },
            new()
            {
                TenantId = property.TenantId,
                PropertyId = propertyId,
                Code = "VALET_PARKING",
                DisplayName = "Dedicated Secure Valet & EV Charging Reserve",
                Description = "Premium covered parking bay with concierge valet assistance and EV charging port reserve.",
                Category = BookingEnhancementCategory.General,
                PricingType = BookingEnhancementPricingType.PerNight,
                Price = 500m,
                TaxRate = 0.18m,
                IsGuaranteed = true,
                BookingVisible = true,
                IsEnabled = true,
                DependentFeatureFlag = "EnableValetParking",
                OperationalHandoffType = BookingEnhancementHandoffType.Valet,
                SortOrder = 70,
                TermsAndNotes = "Unlimited in-and-out privileges throughout your stay."
            }
        };

        _db.PropertyBookingEnhancements.AddRange(defaults);
        try
        {
            await _db.SaveChangesAsync();
            _logger?.LogInformation("[SharannOS Enhancements] Auto-provisioned {Count} default enhancements for Property #{PropertyId}",
                defaults.Count, propertyId);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "[SharannOS Enhancements] Concurrent default provisioning collision for Property #{PropertyId}", propertyId);
        }
    }

    private static bool IsFeatureAllowed(string? flagName, PropertyFeatureSettings features)
    {
        if (string.IsNullOrWhiteSpace(flagName)) return true;

        return flagName.Trim().ToLowerInvariant() switch
        {
            "enableroomservice" => features.EnableRoomService || features.EnableRestaurantPos,
            "enablerestaurantpos" => features.EnableRestaurantPos,
            "enabletransportservice" => features.EnableTransportService,
            "enablespamodule" => features.EnableSpaModule,
            "enablespecialoccasions" => features.EnableSpecialOccasions,
            "enablevaletparking" => features.EnableValetParking,
            "enableconcierge" => features.EnableConcierge,
            "enablelaundryservice" => features.EnableLaundryService,
            "enableminibar" => features.EnableMinibar,
            "enablewakeupcalls" => features.EnableWakeUpCalls,
            _ => false
        };
    }
}
