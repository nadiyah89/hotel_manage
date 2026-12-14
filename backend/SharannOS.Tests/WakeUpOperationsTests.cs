using Dotnetdashboard.Application.Audit;
using Dotnetdashboard.Application.FrontDesk;
using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class WakeUpOperationsTests
{
    private static async Task<(ApplicationDbContext Db, SqliteConnection Conn)> CreateDbAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static WakeUpCallService CreateService(ApplicationDbContext db)
    {
        var attention = new OperationalAttentionService(db, NullLogger<OperationalAttentionService>.Instance);
        var audit = new HotelAuditService(db, NullLogger<HotelAuditService>.Instance);
        return new WakeUpCallService(db, NullLogger<WakeUpCallService>.Instance, attention, audit);
    }

    private static async Task SeedActiveStayAsync(ApplicationDbContext db, int checkInId = 10, int roomId = 204, string roomName = "204")
    {
        db.Room.Add(new Room
        {
            ID = roomId,
            Name = roomName,
            Status = 1,
            PropertyId = 1,
            Price = 9000
        });
        db.CheckIns.Add(new CheckIn
        {
            Id = checkInId,
            PropertyId = 1,
            RoomId = roomId,
            GuestName = "Wake Guest",
            MobileNo = "+911111111111",
            CheckInDate = DateTime.UtcNow.Date,
            CheckOutDate = DateTime.UtcNow.Date.AddDays(2)
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task WakeUpAttempts_NoAnswerThenAnswered_PreserveHistoryAndAudit()
    {
        var (db, conn) = await CreateDbAsync();
        using (conn)
        {
            await SeedActiveStayAsync(db);
            var service = CreateService(db);

            var call = await service.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 10,
                ScheduledTime = DateTime.UtcNow.Date.AddDays(1).AddHours(6),
                CreatedBy = "NightDesk"
            });

            Assert.Null(await service.RecordAttemptAsync(call.Id, WakeUpCallOutcome.NoAnswer, "NightDesk", "Rang twice."));
            var retry = await db.WakeUpCalls.FindAsync(call.Id);
            Assert.Equal(WakeUpCallStatus.RetryRequired, retry!.Status);
            Assert.Equal(1, retry.AttemptCount);
            Assert.NotNull(retry.NextRetryAt);

            Assert.Null(await service.RecordAttemptAsync(call.Id, WakeUpCallOutcome.Answered, "NightDesk", "Guest answered."));
            var completed = await db.WakeUpCalls.FindAsync(call.Id);
            Assert.Equal(WakeUpCallStatus.Completed, completed!.Status);
            Assert.Equal(2, completed.AttemptCount);
            Assert.Equal(WakeUpCallOutcome.Answered, completed.LastOutcome);

            var attempts = await db.WakeUpCallAttempts.Where(a => a.WakeUpCallId == call.Id).OrderBy(a => a.AttemptNumber).ToListAsync();
            Assert.Equal([WakeUpCallOutcome.NoAnswer, WakeUpCallOutcome.Answered], attempts.Select(a => a.Outcome).ToArray());
            Assert.True(await db.HotelAuditLogs.AnyAsync(a => a.EntityName == nameof(WakeUpCall) && a.Action == "WakeUpAttemptRecorded"));
        }
    }

    [Fact]
    public async Task WakeUpRetry_DueAfterRepeatedNoAnswer_CreatesAndResolvesAttention()
    {
        var (db, conn) = await CreateDbAsync();
        using (conn)
        {
            await SeedActiveStayAsync(db);
            var service = CreateService(db);
            var call = await service.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 10,
                ScheduledTime = DateTime.UtcNow.AddMinutes(-2),
                CreatedBy = "NightDesk"
            });

            Assert.Null(await service.RecordAttemptAsync(call.Id, WakeUpCallOutcome.NoAnswer, "NightDesk"));
            Assert.Null(await service.RecordAttemptAsync(call.Id, WakeUpCallOutcome.Busy, "NightDesk"));

            var attention = await db.OperationalAttentionItems.SingleAsync(i => i.Kind == OperationalAttentionKind.WakeUpUnresolved);
            Assert.Equal(OperationalAttentionStatus.Open, attention.Status);
            Assert.Equal(nameof(WakeUpCall), attention.EntityName);

            Assert.Null(await service.MarkCompletedAsync(call.Id, "NightDesk"));
            var resolved = await db.OperationalAttentionItems.SingleAsync(i => i.Kind == OperationalAttentionKind.WakeUpUnresolved);
            Assert.Equal(OperationalAttentionStatus.Resolved, resolved.Status);
        }
    }

    [Fact]
    public async Task WakeUpCheckoutSuppression_ClosesFutureCallsWithoutDeletingHistory()
    {
        var (db, conn) = await CreateDbAsync();
        using (conn)
        {
            await SeedActiveStayAsync(db);
            var service = CreateService(db);
            var call = await service.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 10,
                ScheduledTime = DateTime.UtcNow.Date.AddDays(1).AddHours(7),
                CreatedBy = "FrontDesk"
            });

            var suppressed = await service.SuppressForCheckoutAsync(10, "CheckoutAgent");

            Assert.Equal(1, suppressed);
            var reloaded = await db.WakeUpCalls.FindAsync(call.Id);
            Assert.Equal(WakeUpCallStatus.Suppressed, reloaded!.Status);
            Assert.Equal("CheckoutAgent", reloaded.UpdatedBy);
            Assert.True(await db.HotelAuditLogs.AnyAsync(a => a.Action == "WakeUpSuppressedOnCheckout"));
        }
    }

    [Fact]
    public async Task WakeUpRoomChange_PropagatesFutureCallsToNewRoom()
    {
        var (db, conn) = await CreateDbAsync();
        using (conn)
        {
            await SeedActiveStayAsync(db);
            db.Room.Add(new Room { ID = 305, Name = "305", Status = 1, PropertyId = 1, Price = 11000 });
            await db.SaveChangesAsync();

            var service = CreateService(db);
            var call = await service.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 10,
                ScheduledTime = DateTime.UtcNow.Date.AddDays(1).AddHours(8),
                CreatedBy = "FrontDesk"
            });

            var updated = await service.PropagateRoomChangeAsync(10, 305, "305", "DutyManager");

            Assert.Equal(1, updated);
            var reloaded = await db.WakeUpCalls.FindAsync(call.Id);
            Assert.Equal(305, reloaded!.RoomId);
            Assert.Equal("305", reloaded.RoomName);
            Assert.Equal(WakeUpCallStatus.Scheduled, reloaded.Status);
        }
    }

    [Fact]
    public async Task WakeUpScheduling_NextDayAfterMidnight_RemainsInCorrectDateBucket()
    {
        var (db, conn) = await CreateDbAsync();
        using (conn)
        {
            await SeedActiveStayAsync(db);
            var service = CreateService(db);
            var target = DateTime.UtcNow.Date.AddDays(1).AddMinutes(10);
            var call = await service.ScheduleWakeUpCallAsync(new WakeUpCall
            {
                CheckInId = 10,
                ScheduledTime = target,
                CreatedBy = "NightDesk"
            });

            var tomorrow = await service.GetCallsForDateAsync(target.Date);

            Assert.Contains(tomorrow, c => c.Id == call.Id);
            Assert.DoesNotContain(await service.GetCallsForDateAsync(target.Date.AddDays(-1)), c => c.Id == call.Id);
        }
    }
}
