using Dotnetdashboard.Data;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Rooms;

public class HotelWorkspaceService(ApplicationDbContext db)
{
    public async Task<HotelWorkspace> LoadAsync(bool includeStaff = false)
    {
        return new HotelWorkspace
        {
            PropertyName = (await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync())?.HotelName ?? "SharannOS",
            Rooms = await db.Room.AsNoTracking().Where(r => r.Status == 1).OrderBy(r => r.Floor).ThenBy(r => r.Name).ToListAsync(),
            Stays = await db.CheckIns.AsNoTracking().OrderByDescending(s => s.CheckInDate).ToListAsync(),
            Reservations = await db.GuestBookings.AsNoTracking().OrderBy(r => r.CheckInDate).ToListAsync(),
            Orders = await db.FoodOrders.AsNoTracking().Include(o => o.Items).OrderByDescending(o => o.CreatedAt).ToListAsync(),
            Menu = await db.FoodItems.AsNoTracking().OrderBy(f => f.Category).ThenBy(f => f.SortOrder).ToListAsync(),
            Operations = await db.RoomOperations.AsNoTracking().ToListAsync(),
            Payments = await db.StayPayments.AsNoTracking().ToListAsync(),
            Departures = await db.StayDepartures.AsNoTracking().ToListAsync(),
            Staff = includeStaff ? await db.Users.AsNoTracking().OrderBy(u => u.Name).ToListAsync() : new()
        };
    }
}
