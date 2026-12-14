using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Tax;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Breakfast;

public sealed record BreakfastSeatingResult(
    bool Success,
    string? ErrorMessage,
    DailyBreakfastLog? Log = null,
    int? FolioItemId = null,
    decimal ExtraAmountCharged = 0m,
    bool AlreadyProcessed = false)
{
    public decimal AmountCharged => ExtraAmountCharged;
}

public class DailyBreakfastRosterItemViewModel
{
    public int CheckInId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string MobileNo { get; set; } = string.Empty;
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string RoomType { get; set; } = string.Empty;
    public string VipTier { get; set; } = GuestVipTier.Standard;
    public string BoardPlan { get; set; } = "EP";
    public string BoardPlanTitle { get; set; } = "EP (Room Only)";
    public int AdultsCount { get; set; }
    public int ChildrenCount { get; set; }
    public int IncludedAdultCovers { get; set; }
    public int IncludedChildCovers { get; set; }
    public int SeatedAdultCoversToday { get; set; }
    public int SeatedChildCoversToday { get; set; }
    public int RemainingAdultCovers => Math.Max(0, IncludedAdultCovers - SeatedAdultCoversToday);
    public int RemainingChildCovers => Math.Max(0, IncludedChildCovers - SeatedChildCoversToday);
    public int ExtraAdultCoversToday { get; set; }
    public int ExtraChildCoversToday { get; set; }
    public int ComplimentaryAdultCoversToday { get; set; }
    public int ComplimentaryChildCoversToday { get; set; }
    public string DietaryRequirements { get; set; } = string.Empty;
    public string RoomPreferences { get; set; } = string.Empty;
    public string SeatingStatus { get; set; } = "Pending";
}

/// <summary>
/// Authoritative domain service managing hotel breakfast board-plan entitlement,
/// daily seating roster, idempotent extra cover folio billing, and policy overrides.
/// </summary>
public class BreakfastRosterService(
    ApplicationDbContext db,
    FolioLedgerService folioLedger,
    TaxService taxService,
    HotelAuditService auditService,
    ILogger<BreakfastRosterService> logger)
{
    /// <summary>
    /// Gets active Hotel Business Date string (YYYY-MM-DD).
    /// </summary>
    public async Task<string> GetCurrentBusinessDateAsync()
    {
        var bizDate = await db.HotelBusinessDates.AsNoTracking().FirstOrDefaultAsync();
        return bizDate?.CurrentBusinessDate.ToString("yyyy-MM-dd") ?? DateTime.UtcNow.ToString("yyyy-MM-dd");
    }

    /// <summary>
    /// Gets property breakfast settings or null if not yet configured.
    /// </summary>
    public async Task<PropertyBreakfastSettings?> GetSettingsAsync(int propertyId)
    {
        return await db.PropertyBreakfastSettings
            .FirstOrDefaultAsync(s => s.PropertyId == propertyId);
    }

    /// <summary>
    /// Upserts property breakfast settings.
    /// </summary>
    public async Task UpdateSettingsAsync(PropertyBreakfastSettings settings, string actor)
    {
        var existing = await db.PropertyBreakfastSettings
            .FirstOrDefaultAsync(s => s.PropertyId == settings.PropertyId);

        if (existing == null)
        {
            settings.UpdatedAt = DateTime.UtcNow;
            settings.UpdatedBy = actor;
            db.PropertyBreakfastSettings.Add(settings);
        }
        else
        {
            existing.AdultExtraBreakfastRate = settings.AdultExtraBreakfastRate;
            existing.ChildExtraBreakfastRate = settings.ChildExtraBreakfastRate;
            existing.ChildComplimentaryAgeLimit = settings.ChildComplimentaryAgeLimit;
            existing.ChildChargeableMaxAge = settings.ChildChargeableMaxAge;
            existing.DefaultBreakfastVenueId = settings.DefaultBreakfastVenueId;
            existing.UpdatedAt = DateTime.UtcNow;
            existing.UpdatedBy = actor;
        }

        await db.SaveChangesAsync();
        logger.LogInformation("[SharannOS Breakfast] Updated settings for Property #{PropertyId} by {Actor}.",
            settings.PropertyId, actor);
    }

    /// <summary>
    /// Loads daily breakfast roster for all resident stays in-house on the specified business date.
    /// </summary>
    public async Task<List<DailyBreakfastRosterItemViewModel>> GetDailyRosterAsync(
        int propertyId,
        string? businessDate = null)
    {
        var dateStr = businessDate ?? await GetCurrentBusinessDateAsync();

        // 1. Fetch active resident stays for this property
        var activeStays = await db.CheckIns
            .Where(c => c.PropertyId == propertyId && !db.StayDepartures.Any(d => d.CheckInId == c.Id))
            .OrderBy(c => c.RoomId)
            .ToListAsync();

        var roomIds = activeStays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await db.Room
            .Where(r => roomIds.Contains(r.ID))
            .ToDictionaryAsync(r => r.ID);

        // Fetch CRM Profiles
        var guestMobiles = activeStays.Select(s => s.MobileNo).Distinct().ToList();
        var profiles = await db.GuestProfiles
            .Where(p => guestMobiles.Contains(p.MobileNo))
            .ToDictionaryAsync(p => p.MobileNo);

        // Fetch logs for today's business date
        var checkInIds = activeStays.Select(s => s.Id).ToList();
        var logs = await db.DailyBreakfastLogs
            .Where(l => l.PropertyId == propertyId && l.HotelBusinessDate == dateStr && checkInIds.Contains(l.CheckInId))
            .ToListAsync();

        var roster = new List<DailyBreakfastRosterItemViewModel>();

        foreach (var stay in activeStays)
        {
            rooms.TryGetValue(stay.RoomId, out var room);
            profiles.TryGetValue(stay.MobileNo, out var profile);

            var stayLogs = logs.Where(l => l.CheckInId == stay.Id).ToList();
            var seatedAdults = stayLogs.Sum(l => l.SeatedAdultCovers);
            var seatedChildren = stayLogs.Sum(l => l.SeatedChildCovers);
            var extraAdults = stayLogs.Sum(l => l.ExtraAdultCovers);
            var extraChildren = stayLogs.Sum(l => l.ExtraChildCovers);
            var compAdults = stayLogs.Sum(l => l.ComplimentaryAdultCovers);
            var compChildren = stayLogs.Sum(l => l.ComplimentaryChildCovers);

            var plan = stay.BoardPlan ?? "EP";
            var incAdults = stay.IncludedAdultBreakfastCovers;
            var incChildren = stay.IncludedChildBreakfastCovers;

            var status = "Pending";
            if (seatedAdults + seatedChildren >= incAdults + incChildren && (incAdults + incChildren > 0))
            {
                status = "Fully Seated";
            }
            else if (seatedAdults + seatedChildren > 0)
            {
                status = "Partially Seated";
            }
            else if (extraAdults + extraChildren > 0 || compAdults + compChildren > 0)
            {
                status = "Extra Covers Seated";
            }

            roster.Add(new DailyBreakfastRosterItemViewModel
            {
                CheckInId = stay.Id,
                GuestName = stay.GuestName,
                MobileNo = stay.MobileNo,
                RoomId = stay.RoomId,
                RoomName = room?.Name ?? $"Room #{stay.RoomId}",
                RoomType = room?.RoomType ?? "Standard",
                VipTier = profile?.VipTier ?? GuestVipTier.Standard,
                BoardPlan = plan,
                BoardPlanTitle = BoardPlanTypes.GetDisplayTitle(plan),
                AdultsCount = stay.Adults,
                ChildrenCount = stay.Children,
                IncludedAdultCovers = incAdults,
                IncludedChildCovers = incChildren,
                SeatedAdultCoversToday = seatedAdults,
                SeatedChildCoversToday = seatedChildren,
                ExtraAdultCoversToday = extraAdults,
                ExtraChildCoversToday = extraChildren,
                ComplimentaryAdultCoversToday = compAdults,
                ComplimentaryChildCoversToday = compChildren,
                DietaryRequirements = profile?.DietaryRequirements ?? string.Empty,
                RoomPreferences = profile?.RoomPreferences ?? string.Empty,
                SeatingStatus = status
            });
        }

        return roster;
    }

    /// <summary>
    /// Seats complimentary/included board-plan covers for resident guests idempotently.
    /// </summary>
    public async Task<BreakfastSeatingResult> SeatIncludedCoversAsync(
        int checkInId,
        int adultCovers,
        int childCovers,
        int? venueId,
        string clientOperationId,
        string actor,
        int activePropertyId = 1)
    {
        if (adultCovers < 0 || childCovers < 0 || (adultCovers == 0 && childCovers == 0))
            return new BreakfastSeatingResult(false, "Covers to seat must be greater than zero.");

        var checkIn = await db.CheckIns.FindAsync(checkInId);
        if (checkIn == null) return new BreakfastSeatingResult(false, "Check-in record not found.");

        if (checkIn.PropertyId != activePropertyId)
            return new BreakfastSeatingResult(false, $"Cross-property breakfast seating blocked. Stay belongs to Property #{checkIn.PropertyId}.");

        var dateStr = await GetCurrentBusinessDateAsync();
        var idempotencyKey = $"bfast-{activePropertyId}-{dateStr}-{checkInId}-seat-{clientOperationId.Trim()}";

        // Check for idempotency
        var existingLog = await db.DailyBreakfastLogs.FirstOrDefaultAsync(l => l.IdempotencyKey == idempotencyKey);
        if (existingLog != null)
        {
            logger.LogInformation("[SharannOS Idempotency] Breakfast seating already logged with key {Key}.", idempotencyKey);
            return new BreakfastSeatingResult(true, null, existingLog, null, 0m, AlreadyProcessed: true);
        }

        // Validate remaining included covers
        var previousLogs = await db.DailyBreakfastLogs
            .Where(l => l.PropertyId == activePropertyId && l.HotelBusinessDate == dateStr && l.CheckInId == checkInId)
            .ToListAsync();

        var alreadySeatedAdults = previousLogs.Sum(l => l.SeatedAdultCovers);
        var alreadySeatedChildren = previousLogs.Sum(l => l.SeatedChildCovers);

        var remainingAdults = Math.Max(0, checkIn.IncludedAdultBreakfastCovers - alreadySeatedAdults);
        var remainingChildren = Math.Max(0, checkIn.IncludedChildBreakfastCovers - alreadySeatedChildren);

        if (adultCovers > remainingAdults || childCovers > remainingChildren)
        {
            return new BreakfastSeatingResult(false,
                $"Included breakfast limit exceeded. Remaining included: {remainingAdults} adults, {remainingChildren} children. Charge extra covers instead.");
        }

        var log = new DailyBreakfastLog
        {
            PropertyId = activePropertyId,
            HotelBusinessDate = dateStr,
            CheckInId = checkIn.Id,
            RoomId = checkIn.RoomId,
            BreakfastVenueId = venueId,
            BoardPlanSnapshot = checkIn.BoardPlan ?? "EP",
            IncludedAdultCoversSnapshot = checkIn.IncludedAdultBreakfastCovers,
            IncludedChildCoversSnapshot = checkIn.IncludedChildBreakfastCovers,
            SeatedAdultCovers = adultCovers,
            SeatedChildCovers = childCovers,
            IdempotencyKey = idempotencyKey,
            SeatedAt = DateTime.UtcNow,
            SeatedBy = actor,
            Notes = $"Seated included breakfast covers ({adultCovers} adults, {childCovers} children)"
        };

        db.DailyBreakfastLogs.Add(log);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(DailyBreakfastLog),
            log.Id.ToString(),
            "BreakfastSeatedIncluded",
            actor,
            new { CheckInId = checkIn.Id, Adults = adultCovers, Children = childCovers, Key = idempotencyKey });

        return new BreakfastSeatingResult(true, null, log, null, 0m);
    }

    /// <summary>
    /// Charges extra breakfast covers to the guest folio with property-configured rates and authoritative TaxService.
    /// Fully protected by client operation idempotency token.
    /// </summary>
    public async Task<BreakfastSeatingResult> ChargeExtraBreakfastAsync(
        int checkInId,
        int extraAdults,
        int extraChildren,
        int? venueId,
        string clientOperationId,
        string actor,
        int activePropertyId = 1)
    {
        if (extraAdults < 0 || extraChildren < 0 || (extraAdults == 0 && extraChildren == 0))
            return new BreakfastSeatingResult(false, "Extra covers must be greater than zero.");

        var checkIn = await db.CheckIns.FindAsync(checkInId);
        if (checkIn == null) return new BreakfastSeatingResult(false, "Check-in record not found.");

        if (checkIn.PropertyId != activePropertyId)
            return new BreakfastSeatingResult(false, $"Cross-property breakfast operation blocked. Stay belongs to Property #{checkIn.PropertyId}.");

        var dateStr = await GetCurrentBusinessDateAsync();
        var idempotencyKey = $"bfast-{activePropertyId}-{dateStr}-{checkInId}-extra-{clientOperationId.Trim()}";

        // Idempotency check: Return existing log if identical request retry
        var existingLog = await db.DailyBreakfastLogs.FirstOrDefaultAsync(l => l.IdempotencyKey == idempotencyKey);
        if (existingLog != null)
        {
            logger.LogInformation("[SharannOS Idempotency] Extra breakfast charge already logged with key {Key}.", idempotencyKey);
            return new BreakfastSeatingResult(true, null, existingLog, existingLog.FolioItemId, 0m, AlreadyProcessed: true);
        }

        // Fetch Property Configuration (NO hardcoded rates)
        var settings = await GetSettingsAsync(activePropertyId);
        if (settings == null)
        {
            return new BreakfastSeatingResult(false,
                $"Property #{activePropertyId} does not have configured breakfast pricing. Configure PropertyBreakfastSettings before charging extra breakfast.");
        }

        var adultRate = settings.AdultExtraBreakfastRate;
        var childRate = settings.ChildExtraBreakfastRate;

        var baseCharge = (extraAdults * adultRate) + (extraChildren * childRate);
        var taxBreakdown = taxService.CalculateFoodTax(baseCharge);
        var taxAmount = taxBreakdown.TotalTax;
        var totalCharged = baseCharge + taxAmount;

        // Post to Folio
        var folio = await folioLedger.GetOrCreateFolioForStayAsync(checkIn.Id, actor);
        if (folio.Status != FolioStatus.Open)
            return new BreakfastSeatingResult(false, $"Stay folio is {folio.Status} and cannot accept charges.");

        var description = $"Extra Breakfast: {extraAdults} Adult{(extraAdults > 1 ? "s" : "")} @ {adultRate:F2}" +
                          (extraChildren > 0 ? $", {extraChildren} Child{(extraChildren > 1 ? "ren" : "")} @ {childRate:F2}" : "") +
                          $" [Business Date: {dateStr}]";

        var folioItem = await folioLedger.PostChargeAsync(
            folioId: folio.Id,
            type: FolioItemType.Food,
            description: description,
            quantity: 1,
            unitPrice: baseCharge,
            taxAmount: taxAmount,
            discountAmount: 0m,
            actor: actor,
            sourceType: "BreakfastExtra",
            sourceId: idempotencyKey,
            idempotencyKey: idempotencyKey);

        // Record in DailyBreakfastLogs
        var log = new DailyBreakfastLog
        {
            PropertyId = activePropertyId,
            HotelBusinessDate = dateStr,
            CheckInId = checkIn.Id,
            RoomId = checkIn.RoomId,
            BreakfastVenueId = venueId ?? settings.DefaultBreakfastVenueId,
            BoardPlanSnapshot = checkIn.BoardPlan ?? "EP",
            IncludedAdultCoversSnapshot = checkIn.IncludedAdultBreakfastCovers,
            IncludedChildCoversSnapshot = checkIn.IncludedChildBreakfastCovers,
            ExtraAdultCovers = extraAdults,
            ExtraChildCovers = extraChildren,
            ExtraAdultRateSnapshot = adultRate,
            ExtraChildRateSnapshot = childRate,
            FolioItemId = folioItem.Id,
            IdempotencyKey = idempotencyKey,
            SeatedAt = DateTime.UtcNow,
            SeatedBy = actor,
            Notes = $"Billed to Folio #{folio.Id} (Item #{folioItem.Id}). Net: {totalCharged:F2}"
        };

        db.DailyBreakfastLogs.Add(log);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(DailyBreakfastLog),
            log.Id.ToString(),
            "BreakfastExtraCharged",
            actor,
            new
            {
                CheckInId = checkIn.Id,
                FolioId = folio.Id,
                FolioItemId = folioItem.Id,
                ExtraAdults = extraAdults,
                ExtraChildren = extraChildren,
                TotalCharged = totalCharged,
                Key = idempotencyKey
            });

        return new BreakfastSeatingResult(true, null, log, folioItem.Id, totalCharged);
    }

    /// <summary>
    /// Grants complimentary extra breakfast covers under authorized manager override.
    /// Strictly audits policy, reason, authorizer, and business date without folio mutation.
    /// </summary>
    public async Task<BreakfastSeatingResult> OverrideComplimentaryBreakfastAsync(
        int checkInId,
        int compAdults,
        int compChildren,
        string reason,
        string authorizedBy,
        int? venueId,
        string clientOperationId,
        string actor,
        int activePropertyId = 1)
    {
        if (compAdults < 0 || compChildren < 0 || (compAdults == 0 && compChildren == 0))
            return new BreakfastSeatingResult(false, "Complimentary covers must be greater than zero.");

        if (string.IsNullOrWhiteSpace(reason))
            return new BreakfastSeatingResult(false, "Override reason is mandatory for complimentary breakfast.");

        if (string.IsNullOrWhiteSpace(authorizedBy))
            authorizedBy = actor;

        var checkIn = await db.CheckIns.FindAsync(checkInId);
        if (checkIn == null) return new BreakfastSeatingResult(false, "Check-in record not found.");

        if (checkIn.PropertyId != activePropertyId)
            return new BreakfastSeatingResult(false, $"Cross-property override blocked. Stay belongs to Property #{checkIn.PropertyId}.");

        var dateStr = await GetCurrentBusinessDateAsync();
        var idempotencyKey = $"bfast-{activePropertyId}-{dateStr}-{checkInId}-comp-{clientOperationId.Trim()}";

        var existingLog = await db.DailyBreakfastLogs.FirstOrDefaultAsync(l => l.IdempotencyKey == idempotencyKey);
        if (existingLog != null)
        {
            return new BreakfastSeatingResult(true, null, existingLog, null, 0m, AlreadyProcessed: true);
        }

        var log = new DailyBreakfastLog
        {
            PropertyId = activePropertyId,
            HotelBusinessDate = dateStr,
            CheckInId = checkIn.Id,
            RoomId = checkIn.RoomId,
            BreakfastVenueId = venueId,
            BoardPlanSnapshot = checkIn.BoardPlan ?? "EP",
            IncludedAdultCoversSnapshot = checkIn.IncludedAdultBreakfastCovers,
            IncludedChildCoversSnapshot = checkIn.IncludedChildBreakfastCovers,
            ComplimentaryAdultCovers = compAdults,
            ComplimentaryChildCovers = compChildren,
            OverrideReason = reason.Trim(),
            OverrideBy = authorizedBy.Trim(),
            IdempotencyKey = idempotencyKey,
            SeatedAt = DateTime.UtcNow,
            SeatedBy = actor,
            Notes = $"Complimentary override by {authorizedBy}: {reason}"
        };

        db.DailyBreakfastLogs.Add(log);
        await db.SaveChangesAsync();

        await auditService.LogAsync(
            nameof(DailyBreakfastLog),
            log.Id.ToString(),
            "BreakfastComplimentaryOverride",
            actor,
            new { CheckInId = checkIn.Id, CompAdults = compAdults, CompChildren = compChildren, Reason = reason, AuthorizedBy = authorizedBy });

        return new BreakfastSeatingResult(true, null, log, null, 0m);
    }
}
