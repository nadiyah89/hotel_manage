using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Authorization;

public sealed class LegacyHotelEndpointScopeResolver(ApplicationDbContext db, ITenantContext tenancy,
    UserManager<ApplicationUsers> users) : IHotelEndpointScopeResolver
{
    public async Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id,
        ActionExecutingContext context)
    {
        var ct = context.HttpContext.RequestAborted;
        if (target == HotelEndpointTarget.Platform) return HotelAuthorizationScope.Platform();
        if (target == HotelEndpointTarget.CallerOrganization)
        {
            var caller = await users.GetUserAsync(context.HttpContext.User);
            if (caller is null) return null;
            var organizationId = caller.TenantId ?? (await tenancy.GetCurrentAsync()).TenantId;
            return organizationId > 0 && await db.Tenants.AsNoTracking().AnyAsync(t => t.Id == organizationId, ct)
                ? HotelAuthorizationScope.Organization(organizationId) : null;
        }

        int? propertyId;
        if (target == HotelEndpointTarget.CurrentProperty || (target == HotelEndpointTarget.RequestedProperty && id is null))
        {
            var current = await tenancy.GetCurrentAsync();
            var scope = await PropertyAsync(current.PropertyId, ct);
            return scope?.OrganizationId == current.TenantId ? scope : null;
        }
        if (target == HotelEndpointTarget.ReservationRefund)
            return id is string refundId && !string.IsNullOrWhiteSpace(refundId)
                ? await PropertyAsync(await RefundPropertyAsync(refundId, ct) ?? 0, ct) : null;
        if (id is not int key || key <= 0) return null;
        propertyId = target switch
        {
            HotelEndpointTarget.Property or HotelEndpointTarget.RequestedProperty => key,
            HotelEndpointTarget.RoomCategory => await db.RoomCategories.AsNoTracking().Where(c => c.Id == key)
                .Select(c => (int?)c.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.Stay => await StayPropertyAsync(key, ct),
            HotelEndpointTarget.Folio => await (from folio in db.Folios.AsNoTracking()
                join stay in db.CheckIns.AsNoTracking() on folio.CheckInId equals stay.Id
                join room in db.Room.AsNoTracking() on stay.RoomId equals room.ID
                where folio.Id == key && room.PropertyId == stay.PropertyId select (int?)stay.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.HousekeepingTask => await (from task in db.HousekeepingTasks.AsNoTracking()
                join room in db.Room.AsNoTracking() on task.RoomId equals room.ID
                where task.Id == key select (int?)room.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.ReservationCapture => await CapturePropertyAsync(key, ct),
            HotelEndpointTarget.Booking => await db.GuestBookings.AsNoTracking().Where(b => b.Id == key)
                .Select(b => (int?)b.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.Room => await db.Room.AsNoTracking().Where(r => r.ID == key)
                .Select(r => (int?)r.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.FoodOrder => await db.FoodOrders.AsNoTracking().Where(o => o.Id == key)
                .Select(o => (int?)o.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.FoodOrderItem => await (from item in db.FoodOrderItems.AsNoTracking()
                join order in db.FoodOrders.AsNoTracking() on item.FoodOrderId equals order.Id
                where item.Id == key select (int?)order.PropertyId).SingleOrDefaultAsync(ct),
            HotelEndpointTarget.GuestRequest => await GuestRequestPropertyAsync(key, ct),
            HotelEndpointTarget.Document => await db.DocumentArtifacts.AsNoTracking().Where(d => d.Id == key && !d.IsVoided)
                .Select(d => (int?)d.PropertyId).SingleOrDefaultAsync(ct),
            _ => null
        };
        if (propertyId is not > 0) return null;
        var actual = await PropertyAsync(propertyId.Value, ct);
        // These legacy workflows execute against the selected property; authorize the same resource they mutate.
        if (target is HotelEndpointTarget.FoodOrder or HotelEndpointTarget.FoodOrderItem or HotelEndpointTarget.GuestRequest or HotelEndpointTarget.Document)
        {
            var current = await tenancy.GetCurrentAsync();
            if (actual?.PropertyId != current.PropertyId || actual.OrganizationId != current.TenantId) return null;
        }
        return actual;
    }

    private async Task<HotelAuthorizationScope?> PropertyAsync(int id, CancellationToken ct) =>
        await db.HotelProperties.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new HotelAuthorizationScope(HotelScopeKind.Property, p.TenantId, p.Id)).SingleOrDefaultAsync(ct);

    private async Task<int?> StayPropertyAsync(int id, CancellationToken ct) => await (
        from stay in db.CheckIns.AsNoTracking() join room in db.Room.AsNoTracking() on stay.RoomId equals room.ID
        where stay.Id == id && stay.PropertyId == room.PropertyId select (int?)stay.PropertyId).SingleOrDefaultAsync(ct);

    private async Task<int?> CapturePropertyAsync(int id, CancellationToken ct) => await (
        from capture in db.ReservationPaymentCaptures.AsNoTracking()
        join intent in db.ReservationPaymentIntents.AsNoTracking() on capture.PaymentIntentId equals intent.Id
        where capture.Id == id && (!capture.GuestBookingId.HasValue || db.GuestBookings.Any(b =>
            b.Id == capture.GuestBookingId && b.PropertyId == intent.PropertyId)) &&
            (!intent.GuestBookingId.HasValue || db.GuestBookings.Any(b => b.Id == intent.GuestBookingId && b.PropertyId == intent.PropertyId)) &&
            (!intent.GuestBookingId.HasValue || !capture.GuestBookingId.HasValue || intent.GuestBookingId == capture.GuestBookingId)
        select (int?)intent.PropertyId).SingleOrDefaultAsync(ct);

    private async Task<int?> RefundPropertyAsync(string id, CancellationToken ct) => await (
        from refund in db.ReservationRefunds.AsNoTracking()
        join capture in db.ReservationPaymentCaptures.AsNoTracking() on refund.CaptureId equals capture.Id
        join intent in db.ReservationPaymentIntents.AsNoTracking() on capture.PaymentIntentId equals intent.Id
        // NeedsReview captures may legitimately be unlinked; the existing refund service permits that workflow.
        // A booking, when present, must be coherent. Do not require one just to establish payment ownership.
        where refund.Id == id && refund.PropertyId == intent.PropertyId &&
            (!capture.GuestBookingId.HasValue || db.GuestBookings.Any(b => b.Id == capture.GuestBookingId && b.PropertyId == intent.PropertyId)) &&
            (!intent.GuestBookingId.HasValue || db.GuestBookings.Any(b => b.Id == intent.GuestBookingId && b.PropertyId == intent.PropertyId)) &&
            (!intent.GuestBookingId.HasValue || !capture.GuestBookingId.HasValue || intent.GuestBookingId == capture.GuestBookingId)
        select (int?)refund.PropertyId).SingleOrDefaultAsync(ct);

    private async Task<int?> GuestRequestPropertyAsync(int id, CancellationToken ct)
    {
        var request = await db.GuestServiceRequests.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new { r.RoomId, r.CheckInId, r.GuestProfileId }).SingleOrDefaultAsync(ct);
        if (request is null) return null;
        var stay = request.CheckInId.HasValue ? await db.CheckIns.AsNoTracking()
            .Where(s => s.Id == request.CheckInId).Select(s => new { s.PropertyId, s.RoomId }).SingleOrDefaultAsync(ct) : null;
        var roomProperty = request.RoomId.HasValue ? await db.Room.AsNoTracking().Where(r => r.ID == request.RoomId)
            .Select(r => (int?)r.PropertyId).SingleOrDefaultAsync(ct) : null;
        if ((request.CheckInId.HasValue && stay is null) || (request.RoomId.HasValue && roomProperty is null)) return null;
        if (stay != null && request.RoomId.HasValue && (stay.RoomId != request.RoomId || stay.PropertyId != roomProperty)) return null;
        var propertyId = stay?.PropertyId ?? roomProperty;
        if (request.GuestProfileId.HasValue && !await (from guest in db.GuestProfiles.AsNoTracking()
            join property in db.HotelProperties.AsNoTracking() on guest.TenantId equals property.TenantId
            where guest.Id == request.GuestProfileId && property.Id == propertyId select guest.Id).AnyAsync(ct)) return null;
        return propertyId;
    }
}
