using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Wellness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Wellness;

public class SpaService(
    ApplicationDbContext db,
    FolioPostingService folioPostingService,
    PropertyConfigurationService propertyConfig,
    ILogger<SpaService>? logger = null,
    Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null,
    Dotnetdashboard.Application.Automation.Engine.IAutomationEngine? automationEngine = null,
    Dotnetdashboard.Application.Operations.OperationalAttentionService? attentionService = null)
{
    private static readonly System.Threading.SemaphoreSlim _bookingLock = new(1, 1);
        public static (decimal BasePrice, decimal TaxAmount, decimal TotalAmount) CalculatePricing(decimal basePrice)
        {
            var tax = decimal.Round(basePrice * 0.18m, 2, MidpointRounding.AwayFromZero);
            return (basePrice, tax, basePrice + tax);
        }

        public static readonly HashSet<string> ValidStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "Requested", "Confirmed", "InService", "Completed", "Cancelled", "NoShow"
        };

        public static bool CanTransition(string currentStatus, string targetStatus)
        {
            if (string.Equals(currentStatus, targetStatus, StringComparison.OrdinalIgnoreCase))
                return true; // No-op idempotent

            return currentStatus switch
            {
                "Requested" => targetStatus is "Confirmed" or "Cancelled",
                "Confirmed" => targetStatus is "InService" or "Cancelled" or "NoShow",
                "InService" => targetStatus is "Completed" or "Cancelled",
                _ => false // Completed, Cancelled, NoShow are terminal
            };
        }

        public async Task<(string? Error, SpaBooking? Booking)> BookTreatmentAsync(SpaBooking booking, string actor = "Staff", int? propertyId = null)
        {
            await _bookingLock.WaitAsync();
            try
            {
                var targetPropertyId = propertyId ?? booking.PropertyId;

                // Guardrail 16: Module Disable Enforcement
                if (!await propertyConfig.IsFeatureEnabledAsync(p => p.EnableSpaModule, targetPropertyId))
                    return ("Spa module is disabled for this property.", null);

                if (!string.IsNullOrWhiteSpace(booking.IdempotencyKey))
                {
                    var existing = await db.SpaBookings.FirstOrDefaultAsync(b =>
                        b.PropertyId == targetPropertyId && b.IdempotencyKey == booking.IdempotencyKey);
                    if (existing != null)
                        return (null, existing);
                }

                var service = await db.SpaServiceItems.FirstOrDefaultAsync(s =>
                    s.Id == booking.ServiceItemId &&
                    s.IsActive &&
                    s.PropertyId == targetPropertyId);
                if (service == null)
                    return ("Selected spa service is unavailable.", null);

                if (booking.CheckInId.HasValue)
                {
                    var stayAllowed = await db.CheckIns.AnyAsync(c => c.Id == booking.CheckInId.Value && c.PropertyId == targetPropertyId);
                    if (!stayAllowed)
                        return ("Selected in-house stay is invalid for this property.", null);
                }

                if (booking.RoomId.HasValue)
                {
                    var roomProperty = await db.Room
                        .Where(r => r.ID == booking.RoomId.Value)
                        .Select(r => (int?)r.PropertyId)
                        .FirstOrDefaultAsync();
                    if (roomProperty.HasValue && roomProperty.Value != targetPropertyId)
                        return ("Selected room is invalid for this property.", null);
                }

                booking.PropertyId = targetPropertyId;
                booking.ServiceName = service.Name;
                booking.DurationMinutes = service.DurationMinutes;
                booking.BufferMinutes = service.BufferMinutes;
                booking.Price = service.Price;
                var pricing = CalculatePricing(service.Price);
                booking.TaxAmount = pricing.TaxAmount;
                booking.TotalAmount = pricing.TotalAmount;

                var totalSlotMinutes = service.DurationMinutes + service.BufferMinutes;
                booking.ScheduledEndTime = booking.ScheduledStartTime.AddMinutes(totalSlotMinutes);

                // Guardrail 11: Prevent Therapist Double-Booking
                if (booking.TherapistId.HasValue && booking.TherapistId.Value > 0)
                {
                    var therapistConflict = await db.SpaBookings.AnyAsync(b =>
                        b.PropertyId == targetPropertyId &&
                        b.TherapistId == booking.TherapistId &&
                        b.Status != "Cancelled" && b.Status != "NoShow" &&
                        b.ScheduledStartTime < booking.ScheduledEndTime &&
                        b.ScheduledEndTime > booking.ScheduledStartTime);

                    if (therapistConflict)
                        return ("Therapist is already booked during this time window.", null);

                    var therapist = await db.SpaTherapists.FirstOrDefaultAsync(t =>
                        t.Id == booking.TherapistId.Value &&
                        t.PropertyId == targetPropertyId &&
                        t.IsActive);
                    if (therapist == null)
                        return ("Selected therapist is unavailable for this property.", null);
                    booking.TherapistName = therapist?.Name ?? $"Therapist #{booking.TherapistId}";
                }

                // Guardrail 11: Prevent Treatment Room Double-Booking
                if (service.RequiresTreatmentRoom)
                {
                    if (!booking.TreatmentRoomId.HasValue || booking.TreatmentRoomId.Value <= 0)
                        return ("A treatment room is required for this service.", null);

                    var roomConflict = await db.SpaBookings.AnyAsync(b =>
                        b.PropertyId == targetPropertyId &&
                        b.TreatmentRoomId == booking.TreatmentRoomId &&
                        b.Status != "Cancelled" && b.Status != "NoShow" &&
                        b.ScheduledStartTime < booking.ScheduledEndTime &&
                        b.ScheduledEndTime > booking.ScheduledStartTime);

                    if (roomConflict)
                        return ("Treatment room is already occupied during this time window.", null);

                    var room = await db.SpaTreatmentRooms.FirstOrDefaultAsync(r =>
                        r.Id == booking.TreatmentRoomId.Value &&
                        r.PropertyId == targetPropertyId &&
                        r.Status == "Active");
                    if (room == null)
                        return ("Selected treatment room is unavailable for this property.", null);
                    booking.TreatmentRoomName = room?.RoomName ?? $"Room #{booking.TreatmentRoomId}";
                }

                if (string.IsNullOrWhiteSpace(booking.Status) || booking.Status == "Requested")
                    booking.Status = "Confirmed";
                booking.CreatedAt = DateTime.UtcNow;
                booking.HandledBy = actor;
                if (string.IsNullOrWhiteSpace(booking.IdempotencyKey))
                    booking.IdempotencyKey = $"spa-booking-{Guid.NewGuid():N}";

                db.SpaBookings.Add(booking);
                await db.SaveChangesAsync();

                logger?.LogInformation("[SharannOS Spa] Booking {BookingId} confirmed for {Guest} (Service '{Service}') by {Actor}.",
                    booking.Id, booking.GuestName, booking.ServiceName, actor);

                // Automation Engine event
                if (automationEngine != null)
                {
                    try
                    {
                        await automationEngine.PublishAsync(
                            eventType: Dotnetdashboard.Domain.Automation.AutomationEventTypes.SpaBookingScheduled,
                            entityName: nameof(SpaBooking),
                            entityId: booking.Id.ToString(),
                            payload: new
                            {
                                booking.Id,
                                booking.GuestName,
                                booking.RoomName,
                                booking.ServiceName,
                                booking.TherapistName,
                                booking.ScheduledStartTime,
                                booking.ScheduledEndTime,
                                booking.TotalAmount
                            },
                            propertyId: targetPropertyId,
                            actor: actor);
                    }
                    catch (Exception ex)
                    {
                        logger?.LogWarning(ex, "[SharannOS Spa] Failed to dispatch automation event for booking {BookingId}", booking.Id);
                    }
                }

                // Operational Attention
                if (attentionService != null && booking.Status == "Requested")
                {
                    try
                    {
                        await attentionService.UpsertOpenAsync(
                            idempotencyKey: $"spa-appt-{booking.Id}",
                            kind: Dotnetdashboard.Domain.Operations.OperationalAttentionKind.ServiceSla,
                            department: "Wellness",
                            severity: Dotnetdashboard.Domain.Operations.OperationalAttentionSeverity.Normal,
                            entityName: nameof(SpaBooking),
                            entityId: booking.Id.ToString(),
                            reason: $"Spa treatment '{booking.ServiceName}' requested for {booking.GuestName} (Room #{booking.RoomName}).",
                            recommendedAction: "Confirm appointment slot, therapist and room assignment.",
                            dueAt: booking.ScheduledStartTime,
                            propertyId: targetPropertyId);
                    }
                    catch { }
                }

                // Realtime SignalR event
                if (realtimePublisher != null)
                {
                    try
                    {
                        var tenantId = await db.HotelProperties
                            .Where(p => p.Id == targetPropertyId)
                            .Select(p => p.TenantId)
                            .FirstOrDefaultAsync();

                        await realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                        {
                            EventId = $"spa-book-{booking.Id}-{Guid.NewGuid():N}",
                            TenantId = tenantId,
                            PropertyId = targetPropertyId,
                            EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.SpaUpdated,
                            Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                            Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                            Title = "Spa Appointment Scheduled",
                            Message = $"{booking.GuestName}: {booking.ServiceName} at {booking.ScheduledStartTime:HH:mm} ({booking.TherapistName}).",
                            EntityType = nameof(SpaBooking),
                            EntityId = booking.Id.ToString(),
                            ActionUrl = "/Spa"
                        });
                    }
                    catch (Exception ex)
                    {
                        logger?.LogWarning(ex, "[SharannOS Spa] Failed to dispatch realtime event for booking {BookingId}", booking.Id);
                    }
                }

                return (null, booking);
            }
            finally
            {
                _bookingLock.Release();
            }
        }

        public async Task<string?> UpdateBookingStatusAsync(int bookingId, string newStatus, string actor = "Staff", int? propertyId = null)
        {
            var booking = await db.SpaBookings.FirstOrDefaultAsync(b =>
                b.Id == bookingId &&
                (!propertyId.HasValue || b.PropertyId == propertyId.Value));
            if (booking == null) return "Spa booking not found.";

            var target = newStatus.Trim();
            if (!ValidStatuses.Contains(target))
                return $"Invalid status '{target}'.";

            if (!CanTransition(booking.Status, target))
                return $"Cannot transition appointment from '{booking.Status}' to '{target}'.";

            if (string.Equals(booking.Status, target, StringComparison.OrdinalIgnoreCase))
                return null; // Idempotent

            booking.Status = target;
            if (target == "Completed")
                booking.CompletedAt = DateTime.UtcNow;

            booking.HandledBy = actor;
            await db.SaveChangesAsync();

            // Realtime SignalR event
            if (realtimePublisher != null)
            {
                try
                {
                    var tenantId = await db.HotelProperties
                        .Where(p => p.Id == booking.PropertyId)
                        .Select(p => p.TenantId)
                        .FirstOrDefaultAsync();

                    await realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = $"spa-status-{booking.Id}-{Guid.NewGuid():N}",
                        TenantId = tenantId,
                        PropertyId = booking.PropertyId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.SpaUpdated,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                        Title = $"Spa Appointment: {target}",
                        Message = $"{booking.GuestName}: {booking.ServiceName} is now {target} (by {actor}).",
                        EntityType = nameof(SpaBooking),
                        EntityId = booking.Id.ToString(),
                        ActionUrl = "/Spa"
                    });
                }
                catch { }
            }

            return null;
        }

        public async Task<(string? Error, FolioPostingResult? FolioResult)> CompleteBookingAsync(int bookingId, string actor = "Staff", int? propertyId = null)
        {
            var booking = await db.SpaBookings.FirstOrDefaultAsync(b =>
                b.Id == bookingId &&
                (!propertyId.HasValue || b.PropertyId == propertyId.Value));
            if (booking == null)
                return ("Spa booking not found.", null);

            if (booking.Status == "Completed")
            {
                // Already completed; if in-house and unbilled, allow idempotent completion/posting
                if (booking.CheckInId.HasValue && booking.CheckInId.Value > 0 && !booking.IsBilledToFolio)
                {
                    var folioPost = await folioPostingService.PostSpaBookingToFolioAsync(bookingId, actor, propertyId: propertyId);
                    return (folioPost.Success ? null : folioPost.ErrorMessage, folioPost);
                }
                return (null, null);
            }

            if (booking.Status == "Cancelled" || booking.Status == "NoShow")
                return ($"Cannot complete appointment in '{booking.Status}' status.", null);

            // Transactionally post to folio for in-house guests before marking complete
            FolioPostingResult? folioResult = null;
            if (booking.CheckInId.HasValue && booking.CheckInId.Value > 0)
            {
                folioResult = await folioPostingService.PostSpaBookingToFolioAsync(bookingId, actor, propertyId: propertyId);
                if (!folioResult.Success)
                {
                    return ($"Folio posting failed: {folioResult.ErrorMessage}", folioResult);
                }
            }

            booking.Status = "Completed";
            booking.CompletedAt = DateTime.UtcNow;
            booking.HandledBy = actor;
            await db.SaveChangesAsync();

            logger?.LogInformation("[SharannOS Spa] Booking #{BookingId} completed by {Actor}. Folio billed: {IsBilled}",
                bookingId, actor, booking.IsBilledToFolio);

            // Automation Engine event
            if (automationEngine != null)
            {
                try
                {
                    await automationEngine.PublishAsync(
                        eventType: Dotnetdashboard.Domain.Automation.AutomationEventTypes.SpaCompleted,
                        entityName: nameof(SpaBooking),
                        entityId: booking.Id.ToString(),
                        payload: new
                        {
                            booking.Id,
                            booking.GuestName,
                            booking.RoomName,
                            booking.ServiceName,
                            booking.TotalAmount,
                            booking.IsBilledToFolio,
                            booking.FolioItemId
                        },
                        propertyId: booking.PropertyId,
                        actor: actor);
                }
                catch { }
            }

            // Resolve Operational Attention
            if (attentionService != null)
            {
                try { await attentionService.ResolveAsync($"spa-appt-{booking.Id}"); } catch { }
            }

            // Realtime SignalR event
            if (realtimePublisher != null)
            {
                try
                {
                    var tenantId = await db.HotelProperties
                        .Where(p => p.Id == booking.PropertyId)
                        .Select(p => p.TenantId)
                        .FirstOrDefaultAsync();

                    await realtimePublisher.PublishAsync(new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
                    {
                        EventId = $"spa-complete-{booking.Id}-{Guid.NewGuid():N}",
                        TenantId = tenantId,
                        PropertyId = booking.PropertyId,
                        EventType = Dotnetdashboard.Domain.Realtime.RealtimeEventTypes.SpaUpdated,
                        Department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk,
                        Severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info,
                        Title = "Spa Treatment Completed",
                        Message = $"{booking.GuestName}: {booking.ServiceName} completed and posted to folio.",
                        EntityType = nameof(SpaBooking),
                        EntityId = booking.Id.ToString(),
                        ActionUrl = "/Spa"
                    });
                }
                catch { }
            }

            return (null, folioResult);
        }

        public async Task<FolioPostingResult> BillToRoomFolioAsync(int bookingId, string actor = "Staff", int? propertyId = null)
        {
            return await folioPostingService.PostSpaBookingToFolioAsync(bookingId, actor, propertyId: propertyId);
        }

        public async Task<List<SpaBooking>> GetActiveBookingsAsync(int? propertyId = null)
        {
            return await db.SpaBookings
                .Where(b => (!propertyId.HasValue || b.PropertyId == propertyId.Value) &&
                            b.Status != "Completed" && b.Status != "Cancelled" && b.Status != "NoShow")
                .OrderBy(b => b.ScheduledStartTime)
                .ToListAsync();
        }

        public async Task<List<SpaServiceItem>> GetCatalogServicesAsync(int propertyId)
        {
            var services = await db.SpaServiceItems
                .Where(s => s.PropertyId == propertyId)
                .OrderBy(s => s.Category)
                .ThenBy(s => s.Name)
                .ToListAsync();

        // Empty master data stays empty; explicit catalogue writes require the existing catalogue permission.
            return services;
        }

        public async Task SaveServiceItemAsync(SpaServiceItem item, string actor = "Admin")
        {
            if (item.Id > 0)
            {
                var existing = await db.SpaServiceItems.FirstOrDefaultAsync(s => s.Id == item.Id && s.PropertyId == item.PropertyId);
                if (existing != null)
                {
                    existing.Name = item.Name;
                    existing.Category = item.Category;
                    existing.DurationMinutes = item.DurationMinutes;
                    existing.BufferMinutes = item.BufferMinutes;
                    existing.Price = item.Price;
                    existing.RequiresTreatmentRoom = item.RequiresTreatmentRoom;
                    existing.IsActive = item.IsActive;
                }
            }
            else
            {
                db.SpaServiceItems.Add(item);
            }
            await db.SaveChangesAsync();
        }

        public async Task<bool> ToggleServiceItemAsync(int itemId, int propertyId, string actor = "Admin")
        {
            var existing = await db.SpaServiceItems.FirstOrDefaultAsync(s => s.Id == itemId && s.PropertyId == propertyId);
            if (existing == null) return false;

            existing.IsActive = !existing.IsActive;
            await db.SaveChangesAsync();
            return true;
        }
    }
