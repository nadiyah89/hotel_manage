using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Finance;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting;

public sealed class OwnerPortfolioService(ApplicationDbContext db)
{
    public async Task<OwnerPortfolioViewModel> GetAsync(int tenantId, DateTime businessDate, string period)
    {
        var day = businessDate.Date;
        var key = period?.Trim().ToLowerInvariant() switch
        {
            "yesterday" => "yesterday",
            "7d" => "7d",
            "mtd" => "mtd",
            _ => "today"
        };
        var start = key switch
        {
            "yesterday" => day.AddDays(-1),
            "7d" => day.AddDays(-6),
            "mtd" => new DateTime(day.Year, day.Month, 1),
            _ => day
        };
        var end = key == "yesterday" ? day : day.AddDays(1);
        var days = (end - start).Days;

        var tenant = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId && t.Status != TenantStatus.Suspended)
            .Select(t => new { t.Id, t.Name })
            .FirstOrDefaultAsync();
        if (tenant == null) throw new UnauthorizedAccessException("Tenant is unavailable.");

        var properties = await db.HotelProperties.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.Status != TenantStatus.Suspended)
            .OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.PropertyCode })
            .ToListAsync();
        var ids = properties.Select(p => p.Id).ToArray();

        var rooms = await db.Room.AsNoTracking()
            .Where(r => ids.Contains(r.PropertyId) && r.Status == 1)
            .GroupBy(r => r.PropertyId)
            .Select(g => new { PropertyId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PropertyId, x => x.Count);
        var stays = await db.CheckIns.AsNoTracking()
            .Where(s => ids.Contains(s.PropertyId) && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .GroupBy(s => s.PropertyId)
            .Select(g => new { PropertyId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PropertyId, x => x.Count);

        var charges = await (
            from item in db.FolioItems.AsNoTracking()
            join folio in db.Folios.AsNoTracking() on item.FolioId equals folio.Id
            join stay in db.CheckIns.AsNoTracking() on folio.CheckInId equals stay.Id
            where ids.Contains(stay.PropertyId) && !item.IsVoided && item.PostedAt >= start && item.PostedAt < end
            select new { stay.PropertyId, item.Type, item.NetAmount, item.Quantity }).ToListAsync();

        var collections = await (
            from payment in db.StayPayments.AsNoTracking()
            join stay in db.CheckIns.AsNoTracking() on payment.CheckInId equals stay.Id
            where ids.Contains(stay.PropertyId)
                && (payment.Status == PaymentStatus.Settled || payment.Status == PaymentStatus.Refunded)
                && (payment.SettledAt ?? payment.CreatedAt) >= start
                && (payment.SettledAt ?? payment.CreatedAt) < end
            select new { stay.PropertyId, payment.Amount }).ToListAsync();

        var approvals = await (
            from task in db.HousekeepingTasks.AsNoTracking()
            join room in db.Room.AsNoTracking() on task.RoomId equals room.ID
            join property in db.HotelProperties.AsNoTracking() on room.PropertyId equals property.Id
            where property.TenantId == tenantId && property.Status != TenantStatus.Suspended
                && task.TaskType == HousekeepingTaskType.Maintenance
                && task.Status == HousekeepingTaskStatus.Pending
            orderby task.CreatedAt
            select new OwnerPortfolioApproval
            {
                TaskId = task.Id,
                PropertyId = property.Id,
                PropertyName = property.Name,
                RoomName = room.Name,
                Priority = task.Priority,
                Notes = task.Notes,
                RequestedAt = task.CreatedAt,
                BlockStartDate = db.MaintenanceRoomBlocks.Where(b => b.HousekeepingTaskId == task.Id)
                    .Select(b => (DateTime?)b.StartDate).FirstOrDefault(),
                BlockEndDate = db.MaintenanceRoomBlocks.Where(b => b.HousekeepingTaskId == task.Id)
                    .Select(b => (DateTime?)b.EndDate).FirstOrDefault()
            }).ToListAsync();

        var inspectionCandidates = await (
            from task in db.HousekeepingTasks.AsNoTracking()
            join room in db.Room.AsNoTracking() on task.RoomId equals room.ID
            join operation in db.RoomOperations.AsNoTracking() on room.ID equals operation.RoomId
            join property in db.HotelProperties.AsNoTracking() on room.PropertyId equals property.Id
            where property.TenantId == tenantId && property.Status != TenantStatus.Suspended
                && task.Status == HousekeepingTaskStatus.Completed
                && operation.CleaningStatus == CleaningStatus.Inspected
                && (task.TaskType == HousekeepingTaskType.CheckOutCleaning ||
                    task.TaskType == HousekeepingTaskType.StayoverCleaning ||
                    task.TaskType == HousekeepingTaskType.DailyCleaning ||
                    task.TaskType == HousekeepingTaskType.DeepClean)
                && !db.HousekeepingTasks.Any(other => other.RoomId == room.ID && other.Id > task.Id &&
                    (other.TaskType == HousekeepingTaskType.CheckOutCleaning ||
                     other.TaskType == HousekeepingTaskType.StayoverCleaning ||
                     other.TaskType == HousekeepingTaskType.DailyCleaning ||
                     other.TaskType == HousekeepingTaskType.DeepClean))
            select new { Task = task, Property = property, Room = room }).ToListAsync();
        var inspections = inspectionCandidates
            .GroupBy(x => x.Room.ID)
            .Select(g => g.OrderByDescending(x => x.Task.CompletedAt ?? x.Task.CreatedAt)
                .ThenByDescending(x => x.Task.Id).First())
            .OrderBy(x => x.Task.CompletedAt ?? x.Task.CreatedAt)
            .Select(x => new OwnerPortfolioInspection
            {
                TaskId = x.Task.Id,
                PropertyId = x.Property.Id,
                PropertyName = x.Property.Name,
                RoomName = x.Room.Name,
                TaskType = x.Task.TaskType,
                CompletedAt = x.Task.CompletedAt
            }).ToList();

        var rows = properties.Select(p =>
        {
            var roomCount = rooms.GetValueOrDefault(p.Id);
            var propertyCharges = charges.Where(c => c.PropertyId == p.Id).ToList();
            var roomCharges = propertyCharges.Where(c => c.Type is "RoomCharge" or "ExtraGuest").ToList();
            var foodCharges = propertyCharges.Where(c => c.Type is "Food" or "RoomService").ToList();
            var otherCharges = propertyCharges.Where(c => c.Type is "Laundry" or "MiniBar" or "Spa" or "Salon" or "Valet" or "Service" or "Adjustment").ToList();
            return new OwnerPortfolioProperty
            {
                PropertyId = p.Id,
                Name = p.Name,
                Code = p.PropertyCode,
                TotalRooms = roomCount,
                OccupiedRooms = stays.GetValueOrDefault(p.Id),
                AvailableRoomNights = roomCount * days,
                Revenue = roomCharges.Sum(c => c.NetAmount) + foodCharges.Sum(c => c.NetAmount) + otherCharges.Sum(c => c.NetAmount),
                RoomRevenue = roomCharges.Sum(c => c.NetAmount),
                FoodRevenue = foodCharges.Sum(c => c.NetAmount),
                OtherRevenue = otherCharges.Sum(c => c.NetAmount),
                RoomNights = roomCharges.Sum(c => c.Quantity),
                Collected = collections.Where(c => c.PropertyId == p.Id).Sum(c => c.Amount)
            };
        }).ToList();

        return new OwnerPortfolioViewModel
        {
            TenantName = tenant.Name,
            Period = key,
            BusinessDate = key == "yesterday" ? day.AddDays(-1) : day,
            Properties = rows,
            PendingMaintenance = approvals,
            PendingInspections = inspections
        };
    }
}
