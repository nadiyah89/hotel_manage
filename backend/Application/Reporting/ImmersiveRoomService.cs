using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Crm;
using Dotnetdashboard.Domain.Operations;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Reporting;

/// <summary>
/// Authoritative service building the digital-twin operational data contract for an individual room.
/// </summary>
public class ImmersiveRoomService(
    ApplicationDbContext db,
    BillingService billingService)
{
    public async Task<ImmersiveRoomViewModel?> GetImmersiveRoomDataAsync(int roomId)
    {
        var room = await db.Room
            .Include(r => r.RoomCategory)
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.ID == roomId && r.Status == 1);
        if (room == null) return null;

        var roomOp = await db.RoomOperations.AsNoTracking().FirstOrDefaultAsync(o => o.RoomId == roomId);
        var cleaningStatus = roomOp?.CleaningStatus ?? CleaningStatus.Clean;
        var isMaintenance = CleaningStatus.OutOfInventory.Contains(cleaningStatus, StringComparer.OrdinalIgnoreCase);

        var galleryImages = new[]
            {
                room.EffectiveHeroImage,
                room.GetEffectiveBedroomImage(),
                room.GetEffectiveBathroomImage(),
                room.GetEffectiveViewImage()
            }
            .Select(NormalizeImagePath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!galleryImages.Any())
        {
            galleryImages.Add("/uploads/palace/suite.jpg");
        }

        // Active Stay
        var activeStay = await db.CheckIns
            .AsNoTracking()
            .Where(s => s.RoomId == roomId && !db.StayDepartures.Any(d => d.CheckInId == s.Id))
            .OrderByDescending(s => s.CheckInDate)
            .FirstOrDefaultAsync();

        ImmersiveRoomGuestSummary? guestSummary = null;
        var hasResident = activeStay != null;

        if (hasResident)
        {
            var profile = await db.GuestProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.MobileNo == activeStay!.MobileNo);

            guestSummary = new ImmersiveRoomGuestSummary
            {
                StayId = activeStay!.Id,
                GuestName = activeStay.GuestName,
                MobileNo = activeStay.MobileNo,
                VipTier = profile?.VipTier ?? GuestVipTier.Standard,
                CheckInDate = activeStay.CheckInDate,
                CheckOutDate = activeStay.CheckOutDate,
                Adults = activeStay.Adults,
                Children = activeStay.Children,
                Preferences = profile?.RoomPreferences ?? string.Empty
            };
        }

        // Active Requests
        var now = DateTime.UtcNow;
        var requests = await db.GuestServiceRequests
            .AsNoTracking()
            .Where(r => r.RoomId == roomId && GuestRequestStatus.ActiveStatuses.Contains(r.Status))
            .Select(r => new ImmersiveRoomActiveRequestSummary
            {
                RequestId = r.Id,
                Category = r.Category,
                Priority = r.Priority,
                Status = r.Status,
                MinutesRemaining = (int)Math.Max(0, (r.DueAt - now).TotalMinutes),
                IsOverdue = r.DueAt < now
            })
            .ToListAsync();

        // Food & Laundry & Minibar Counts
        var pendingFood = await db.FoodOrders.CountAsync(o =>
            o.RoomId == roomId && (o.Status == "Ordered" || o.Status == "Accepted" || o.Status == "Preparing" || o.Status == "Ready"));
        var activeLaundry = hasResident
            ? await db.LaundryOrders.CountAsync(l => l.CheckInId == activeStay!.Id && l.Status != "Delivered" && l.Status != "Cancelled")
            : 0;
        var minibarCount = hasResident
            ? await db.MinibarConsumptions.CountAsync(m => m.CheckInId == activeStay!.Id)
            : 0;

        // Folio Summary
        var folioSummary = new ImmersiveRoomFolioSummary();
        if (hasResident)
        {
            var folioVm = await billingService.FolioAsync(activeStay!.Id);
            if (folioVm != null)
            {
                folioSummary.FolioId = folioVm.CheckInId;
                folioSummary.TotalCharges = folioVm.GrandTotal;
                folioSummary.TotalPayments = folioVm.TotalPaid;
                folioSummary.BalanceDue = folioVm.OutstandingBalance;
                folioSummary.UnsettledFoodOrdersCount = folioVm.FoodOrders.Count(o => o.PaymentStatus != "Paid" && o.PaymentStatus != "BilledToRoom");
            }
        }

        // Operational Status & Permitted Staff Actions
        var operationalStatus = "Available";
        var permittedActions = new List<string>();

        if (isMaintenance)
        {
            operationalStatus = cleaningStatus;
            permittedActions.Add("ResolveMaintenance");
        }
        else if (hasResident)
        {
            operationalStatus = "Occupied";
            permittedActions.AddRange(["OrderRoomService", "RequestHousekeeping", "PostMinibar", "RecordPayment", "ViewBill", "CheckOut"]);
        }
        else if (cleaningStatus == CleaningStatus.Dirty)
        {
            operationalStatus = "Dirty";
            permittedActions.AddRange(["AssignHousekeeper", "StartCleaning", "LockMaintenance"]);
        }
        else if (cleaningStatus == CleaningStatus.Cleaning)
        {
            operationalStatus = "Cleaning";
            permittedActions.AddRange(["CompleteCleaning", "LockMaintenance"]);
        }
        else if (cleaningStatus == CleaningStatus.Inspected)
        {
            operationalStatus = "Awaiting inspection";
            permittedActions.Add("LockMaintenance");
        }
        else if (CleaningStatus.IsReadyForGuest(cleaningStatus))
        {
            operationalStatus = "Available";
            permittedActions.AddRange(["CheckIn", "AssignToReservation", "LockMaintenance"]);
        }

        return new ImmersiveRoomViewModel
        {
            RoomId = room.ID,
            RoomNumber = room.Name,
            RoomName = room.Name,
            RoomType = room.RoomType,
            Floor = room.Floor ?? 1,
            BedType = room.BedType,
            MaxOccupancy = room.Occupancy ?? 2,
            Adults = room.Adult ?? 2,
            Children = room.Children ?? 0,
            ExtraAdultCapacity = room.ExtraAdult ?? 0,
            Extension = room.Extension,
            NightlyRate = (decimal)(room.Price ?? 0),
            Amenities = room.Amenity,
            GalleryImages = galleryImages,
            OperationalStatus = operationalStatus,
            CleaningStatus = cleaningStatus,
            IsMaintenanceLocked = isMaintenance,
            MaintenanceReason = isMaintenance ? (roomOp?.Notes ?? "Under maintenance") : string.Empty,
            HasResidentGuest = hasResident,
            Guest = guestSummary,
            ActiveRequests = requests,
            PendingFoodOrdersCount = pendingFood,
            ActiveLaundryOrdersCount = activeLaundry,
            MinibarChargesCount = minibarCount,
            Folio = folioSummary,
            PermittedStaffActions = permittedActions
        };
    }

    private static string NormalizeImagePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        return path.StartsWith("/", StringComparison.Ordinal)
            ? path
            : $"/uploads/rooms/{path}";
    }
}
