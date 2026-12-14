using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.FrontDesk;

public class ExecutiveLoungeService(
    ApplicationDbContext db,
    PropertyConfigurationService propertyConfig,
    ILogger<ExecutiveLoungeService>? logger = null)
{
    public async Task<(string? Error, LoungeAccessRecord? Record)> RecordAccessAsync(LoungeAccessRecord record, string actor = "LoungeConcierge")
    {
        if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableExecutiveLounge))
            return ("Executive Lounge is disabled for this property.", null);

        record.AccessTime = DateTime.UtcNow;
        record.VerifiedBy = actor;

        // Auto-check VIP tier complimentary status
        if (record.VipTier is GuestVipTier.VIP or GuestVipTier.VVIP or GuestVipTier.Corporate)
        {
            record.IsComplimentary = true;
            record.SurchargeAmount = 0m;
        }

        db.LoungeAccessRecords.Add(record);
        await db.SaveChangesAsync();

        logger?.LogInformation("[SharannOS Lounge] Access granted to {Guest} (Tier: {Tier}, Guests: {Count}, Compl: {Compl}) by {Actor}.",
            record.GuestName, record.VipTier, record.GuestCount, record.IsComplimentary, actor);

        return (null, record);
    }

    public async Task<List<LoungeAccessRecord>> GetTodayAccessRecordsAsync()
    {
        var today = DateTime.UtcNow.Date;
        return await db.LoungeAccessRecords
            .Where(r => r.AccessTime.Date == today)
            .OrderByDescending(r => r.AccessTime)
            .ToListAsync();
    }
}
