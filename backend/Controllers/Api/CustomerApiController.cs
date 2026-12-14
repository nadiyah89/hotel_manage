using System.Security.Claims;
using Dotnetdashboard.Application.CustomerApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers.Api;

// Contract boundary only. The normal host deliberately does not register a
// production gateway or credential verifier until durable ownership exists.
[ApiController]
[Route("api/v1/customer")]
[Produces("application/json")]
public sealed class CustomerApiController(IServiceProvider services) : ControllerBase
{
    private IProductionCustomerGateway? Gateway => services.GetService<IProductionCustomerGateway>();
    private string CustomerId => User.FindFirstValue(CustomerAuthentication.CustomerIdClaim) ?? string.Empty;
    private IActionResult Unavailable() => StatusCode(503, new ProblemDetails
    {
        Status = 503,
        Title = "Customer API unavailable",
        Detail = "Durable customer identity and booking ownership are not configured. No booking or payment was performed."
    });
    private IActionResult Missing() => NotFound(new ProblemDetails { Status = 404, Title = "Resource unavailable" });
    private bool Owns<T>(CustomerResource<T> resource, int? propertyId = null) =>
        CustomerOwnership.Allows(User, resource.Scope, requestedPropertyId: propertyId);

    [AllowAnonymous]
    [HttpGet("properties")]
    public async Task<IActionResult> Properties(CancellationToken ct) =>
        Gateway is { } gateway ? Ok(await gateway.PropertiesAsync(ct)) : Unavailable();

    [AllowAnonymous]
    [HttpGet("properties/{propertyId:int}")]
    public async Task<IActionResult> Property(int propertyId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var property = await gateway.PropertyAsync(propertyId, ct);
        return property == null ? Missing() : Ok(property);
    }

    [AllowAnonymous]
    [HttpPost("availability")]
    public async Task<IActionResult> Availability(CustomerAvailabilityRequest request, CancellationToken ct)
    {
        if (!CustomerRequestValidation.ValidShape(request))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid stay dates or guest counts" });
        if (Gateway is not { } gateway) return Unavailable();
        var availability = await gateway.AvailabilityAsync(request, ct);
        return availability == null ? Missing() : Ok(availability);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpPost("quotes")]
    public async Task<IActionResult> Quote(CustomerQuoteRequest request, CancellationToken ct)
    {
        if (request.Stay == null || request.Enhancements == null ||
            !CustomerRequestValidation.ValidShape(request.Stay) ||
            request.Enhancements.Any(x => x.Id <= 0 || x.Quantity is < 1 or > 10 || x.Notes?.Length > 500))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid quote request" });
        return Gateway is { } gateway ? Ok(await gateway.QuoteAsync(CustomerId, request, ct)) : Unavailable();
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpPost("holds")]
    public async Task<IActionResult> Hold(CustomerHoldRequest request, CancellationToken ct)
    {
        if (!CustomerRequestValidation.ValidKey(request.RequestKey))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid idempotency key" });
        return Gateway is { } gateway ? Ok(await gateway.HoldAsync(CustomerId, request, ct)) : Unavailable();
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpDelete("holds/{holdId}")]
    public async Task<IActionResult> ReleaseHold(string holdId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        await gateway.ReleaseHoldAsync(CustomerId, holdId, ct);
        return NoContent();
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpPost("bookings")]
    public async Task<IActionResult> Book(CustomerBookingRequest request, CancellationToken ct)
    {
        if (!CustomerRequestValidation.ValidKey(request.RequestKey) ||
            !string.Equals(request.PaymentMethod, "PayAtHotel", StringComparison.Ordinal))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Invalid booking key or unsupported payment method" });
        if (Gateway is not { } gateway) return Unavailable();
        var booking = await gateway.BookAsync(CustomerId, request, ct);
        return Owns(booking) ? Ok(booking.Value) : Missing();
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings(CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var items = await gateway.BookingsAsync(CustomerId, ct);
        return Ok(items.Where(x => Owns(x)).Select(x => x.Value).ToArray());
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("bookings/{bookingId}")]
    public async Task<IActionResult> Booking(string bookingId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var booking = await gateway.BookingAsync(CustomerId, bookingId, ct);
        return booking == null || !Owns(booking) ? Missing() : Ok(booking.Value);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpPost("bookings/{bookingId}/cancellation-requests")]
    public async Task<IActionResult> RequestCancellation(string bookingId, CustomerCancellationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest(new ProblemDetails { Status = 400, Title = "Cancellation reason required" });
        if (Gateway is not { } gateway) return Unavailable();
        var current = await gateway.BookingAsync(CustomerId, bookingId, ct);
        if (current == null || !Owns(current)) return Missing();
        // The durable gateway must repeat this ownership check inside its write transaction.
        var booking = await gateway.RequestCancellationAsync(CustomerId, bookingId, request, ct);
        return booking == null || !Owns(booking) ? Missing() : Ok(booking.Value);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("me")]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var profile = await gateway.ProfileAsync(CustomerId, ct);
        return profile == null || profile.CustomerId != CustomerId ? Missing() : Ok(profile);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpPut("me")]
    public async Task<IActionResult> UpdateProfile(CustomerProfileUpdateRequest request, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var profile = await gateway.UpdateProfileAsync(CustomerId, request, ct);
        return profile == null || profile.CustomerId != CustomerId ? Missing() : Ok(profile);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("bookings/{bookingId}/stay")]
    public async Task<IActionResult> Stay(string bookingId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var stay = await gateway.StayAsync(CustomerId, bookingId, ct);
        return stay == null || !Owns(stay) ? Missing() : Ok(stay.Value);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("bookings/{bookingId}/folio")]
    public async Task<IActionResult> Folio(string bookingId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var folio = await gateway.FolioAsync(CustomerId, bookingId, ct);
        return folio == null || !Owns(folio) ? Missing() : Ok(folio.Value);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("bookings/{bookingId}/documents")]
    public async Task<IActionResult> Documents(string bookingId, CancellationToken ct)
    {
        if (Gateway is not { } gateway) return Unavailable();
        var documents = await gateway.DocumentsAsync(CustomerId, bookingId, ct);
        return documents == null || !Owns(documents) ? Missing() : Ok(documents.Value);
    }

    [Authorize(AuthenticationSchemes = CustomerAuthentication.Scheme)]
    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct) =>
        Gateway is { } gateway ? Ok(await gateway.NotificationsAsync(CustomerId, ct)) : Unavailable();
}
