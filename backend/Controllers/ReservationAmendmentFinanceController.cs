using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using System.Text.Json;
using Dotnetdashboard.Application.Reservations;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Reservations;
using Dotnetdashboard.ViewModels.Finance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,Accounts,Finance,OrganizationAdmin,HotelManager")]
public sealed class ReservationAmendmentFinanceController(
    ApplicationDbContext db,
    ITenantContext tenantContext,
    ReservationAmendmentRequestService requests) : Controller
{
    [HotelScopedEndpoint(HotelPermissions.FinanceRead, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> Index()
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var pending = await db.ReservationAmendmentRequests.AsNoTracking()
            .Where(r => r.PropertyId == propertyId &&
                (r.Status == ReservationAmendmentRequest.PendingFinance ||
                 r.Status == ReservationAmendmentRequest.RefundPending ||
                 r.Status == ReservationAmendmentRequest.RefundReviewRequired))
            .OrderBy(r => r.RequestedAtUtc).ToListAsync();
        var requestIds = pending.Select(r => r.Id).ToArray();
        var refunds = await db.ReservationRefunds.AsNoTracking()
            .Where(r => r.PropertyId == propertyId && requestIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id);
        var bookingIds = pending.Select(r => r.BookingId).Distinct().ToArray();
        var bookings = await db.GuestBookings.AsNoTracking()
            .Where(b => b.PropertyId == propertyId && bookingIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id);
        var bookingsWithAddOns = await db.BookingEnhancementSnapshots.AsNoTracking()
            .Where(s => bookingIds.Contains(s.GuestBookingId))
            .Select(s => s.GuestBookingId).Distinct().ToListAsync();
        var rows = new List<ReservationAmendmentReviewRow>();
        foreach (var request in pending)
        {
            BookingQuoteSnapshot? proposal;
            try { proposal = JsonSerializer.Deserialize<BookingQuoteSnapshot>(request.ProposedQuoteJson); }
            catch (JsonException) { proposal = null; }
            bookings.TryGetValue(request.BookingId, out var booking);
            refunds.TryGetValue(request.Id, out var refund);
            var readable = proposal != null && proposal.PropertyId == propertyId;
            rows.Add(new ReservationAmendmentReviewRow(request,
                booking?.GuestName ?? "Reservation unavailable",
                readable ? proposal!.CategoryName : "Saved quote needs manual review",
                readable ? proposal!.CheckInDate : booking?.CheckInDate ?? request.RequestedAtUtc.Date,
                readable ? proposal!.CheckOutDate : booking?.CheckOutDate ?? request.RequestedAtUtc.Date,
                readable,
                request.Status == ReservationAmendmentRequest.PendingFinance
                    ? await requests.GetReviewWarningAsync(request)
                    : request.Status == ReservationAmendmentRequest.RefundReviewRequired
                        ? request.ReviewNote : null,
                !readable || proposal!.Enhancements == null || proposal.Enhancements.Count != 0 ||
                bookingsWithAddOns.Contains(request.BookingId), refund));
        }
        ViewBag.RefundsAvailable = requests.RefundsAvailable;
        return View(rows);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,Finance,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> StartRefund(string id)
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var result = await requests.StartRefundAsync(id, propertyId, User.Identity?.Name ?? "");
        TempData[result.Error == null ? "AmendmentMessage" : "AmendmentError"] =
            result.Error ?? $"Refund status: {result.Refund!.Status}. The booking changes only after confirmation.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Manager,Finance,OrganizationAdmin,HotelManager")]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> CheckRefund(string id)
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var evaluator = HttpContext.RequestServices.GetRequiredService<IHotelPermissionEvaluator>();
        var resource = (HotelAuthorizationResource)HttpContext.Items[HotelAuthorizationResource.HttpContextKey]!;
        var mayApply = await evaluator.HasAsync(User, Dotnetdashboard.Domain.Security.HotelPermissions.AmendmentApply, resource.Scope, HttpContext.RequestAborted);
        var result = await requests.CheckRefundAsync(id, propertyId, mayApply);
        TempData[result.Error == null ? "AmendmentMessage" : "AmendmentError"] =
            result.Error ?? (result.Refund?.Status == ReservationRefund.Success
                ? (mayApply ? "Cashfree refund verified. Reservation updated." : "Cashfree refund verified. Authorized reservation review is required to apply the amendment.")
                : $"Refund status: {result.Refund?.Status ?? "Unavailable"}.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ApplyNoBalanceChange(string id)
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var error = await requests.ApplyNoBalanceChangeAsync(id, propertyId, User.Identity?.Name ?? "");
        TempData[error == null ? "AmendmentMessage" : "AmendmentError"] =
            error ?? "Reservation updated. Assign a room before check-in.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Decline(string id, string reason)
    {
        var propertyId = (await tenantContext.GetCurrentAsync()).PropertyId;
        var error = await requests.DeclineAsync(id, propertyId, reason, User.Identity?.Name ?? "Staff");
        TempData[error == null ? "AmendmentMessage" : "AmendmentError"] =
            error ?? "Amendment request declined. The reservation remains unchanged.";
        return RedirectToAction(nameof(Index));
    }
}
