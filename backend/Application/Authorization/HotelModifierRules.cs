using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Domain.Dining;

namespace Dotnetdashboard.Application.Authorization;

public static class HotelModifierRules
{
    public static (bool Valid, bool ChangesPrice) Evaluate(IReadOnlyList<MenuItemModifierGroup> stored,
        IReadOnlyList<MenuItemModifierGroupUpsertDto> submitted)
    {
        if (submitted.Any(g => g is null || g.Options is null || g.Options.Any(o => o is null))) return (false, false);
        var ids = submitted.Where(g => g.Id > 0).Select(g => g.Id).ToArray();
        if (ids.Distinct().Count() != ids.Length || submitted.Any(g => g.Id < 0 || g.Options is null)) return (false, false);
        var priceChanged = stored.Where(g => !ids.Contains(g.Id)).SelectMany(g => g.Options).Any(o => o.PriceDelta != 0);
        foreach (var group in submitted)
        {
            var existing = stored.SingleOrDefault(g => g.Id == group.Id);
            if (group.Id > 0 && existing is null) return (false, false);
            var options = group.Options.Select(o => o.Id).Where(id => id > 0).ToArray();
            if (options.Distinct().Count() != options.Length) return (false, false);
            foreach (var option in group.Options)
            {
                if (option.Id < 0) return (false, false);
                var old = existing?.Options.SingleOrDefault(o => o.Id == option.Id);
                if (option.Id > 0 && old is null) return (false, false);
                if ((old?.PriceDelta ?? 0m) != option.PriceDelta) priceChanged = true;
            }
            if (existing?.Options.Any(o => !options.Contains(o.Id) && o.PriceDelta != 0) == true) priceChanged = true;
        }
        return (true, priceChanged);
    }
}
