using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Housekeeping;

public class HousekeepingService(ApplicationDbContext db)
{
    public static readonly string[] States = ["Uninspected", "Dirty", "Clean", "Inspected", "Out of service"];
    public async Task<string?> UpdateAsync(int roomId, string status, string? assignedTo, string? notes, string actor)
    {
        if (!States.Contains(status) || !await db.Room.AnyAsync(r => r.ID == roomId && r.Status == 1)) return "Choose a valid room and cleaning status.";
        if ((assignedTo?.Length ?? 0) > 120 || (notes?.Length ?? 0) > 500) return "Assignment or notes are too long.";
        if (status == "Out of service" && await db.CheckIns.AnyAsync(s => s.RoomId == roomId && s.CheckInDate <= DateTime.Now && !db.StayDepartures.Any(d => d.CheckInId == s.Id))) return "Check out the current guest before taking this room out of service.";
        var state = await db.RoomOperations.FindAsync(roomId);
        if (state == null) { state = new RoomOperation { RoomId = roomId }; db.RoomOperations.Add(state); }
        state.CleaningStatus = status;
        state.AssignedTo = assignedTo?.Trim() ?? "";
        state.Notes = notes?.Trim() ?? "";
        state.UpdatedAt = DateTime.UtcNow;
        state.UpdatedBy = actor;
        await db.SaveChangesAsync();
        return null;
    }
}
