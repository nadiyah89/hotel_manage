using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Application.CustomerApi;

// All amounts are minor currency units. These contracts carry server results;
// clients never submit prices, taxes, balances, status or customer ownership.
public sealed record CustomerPropertyDto(int Id, int OrganizationId, string Name, string City,
    string Address, string Currency, IReadOnlyList<CustomerCategoryDto> Categories);
public sealed record CustomerCategoryDto(int Id, string Name, string Description,
    int MaxAdults, int MaxChildren, IReadOnlyList<string> Facilities, IReadOnlyList<string> Media);
public sealed record CustomerAvailabilityDto(int PropertyId, int CategoryId, DateOnly CheckIn,
    DateOnly CheckOut, int AvailableRooms, bool IsAvailable);
public sealed record CustomerPriceLineDto(string Code, string Description, long SubtotalMinor,
    long TaxMinor, long TotalMinor);
public sealed record CustomerQuoteDto(string Id, int PropertyId, int CategoryId, DateOnly CheckIn,
    DateOnly CheckOut, string Currency, IReadOnlyList<CustomerPriceLineDto> Lines,
    long SubtotalMinor, long TaxMinor, long TotalMinor, string CancellationTerms,
    DateTimeOffset ExpiresAt);
public sealed record CustomerHoldDto(string Id, string QuoteId, DateTimeOffset ExpiresAt);
public sealed record CustomerBookingDto(string Id, int OrganizationId, int PropertyId,
    string Status, string PaymentStatus, string PaymentMethod, DateOnly CheckIn, DateOnly CheckOut,
    CustomerQuoteDto BookedQuote, IReadOnlyList<string> History);
public sealed record CustomerProfileDto(string CustomerId, string DisplayName, string? Email,
    string? Phone);
public sealed record CustomerStayDto(string BookingId, string Status, string? RoomName,
    DateTimeOffset? CheckedInAt, DateTimeOffset? CheckedOutAt);
public sealed record CustomerFolioDto(string BookingId, string Currency,
    IReadOnlyList<CustomerPriceLineDto> Charges, long PaidMinor, long BalanceMinor);
public sealed record CustomerDocumentDto(string Id, string BookingId, string Type, string Label);
public sealed record CustomerNotificationDto(string Id, string Title, string Body,
    DateTimeOffset CreatedAt, bool IsRead);
public sealed record CustomerResource<T>(CustomerResourceScope Scope, T Value);

public sealed record CustomerAvailabilityRequest(
    [property: Range(1, int.MaxValue)] int PropertyId,
    [property: Range(1, int.MaxValue)] int CategoryId,
    DateOnly CheckIn, DateOnly CheckOut,
    [property: Range(1, 20)] int Rooms,
    [property: Range(1, 40)] int Adults,
    [property: Range(0, 40)] int Children);
public sealed record CustomerEnhancementSelection(
    [property: Range(1, int.MaxValue)] int Id,
    [property: Range(1, 10)] int Quantity,
    [property: MaxLength(500)] string? Notes);
public sealed record CustomerQuoteRequest(CustomerAvailabilityRequest Stay,
    IReadOnlyList<CustomerEnhancementSelection> Enhancements);
public sealed record CustomerHoldRequest(
    [property: Required] string QuoteId,
    [property: Required] string RequestKey);
public sealed record CustomerBookingRequest(
    [property: Required] string HoldId,
    [property: Required] string RequestKey,
    [property: Required] string PaymentMethod,
    [property: Required, MaxLength(160)] string GuestName,
    [property: Required, MaxLength(30)] string Phone,
    [property: EmailAddress, MaxLength(254)] string? Email,
    [property: MaxLength(500)] string? Requests);
public sealed record CustomerCancellationRequest(
    [property: Required, MaxLength(500)] string Reason);
public sealed record CustomerProfileUpdateRequest(
    [property: Required, MaxLength(160)] string DisplayName,
    [property: EmailAddress, MaxLength(254)] string? Email);

public static class CustomerRequestValidation
{
    public static bool ValidShape(CustomerAvailabilityRequest value) =>
        value.PropertyId > 0 && value.CategoryId > 0 && value.Rooms is >= 1 and <= 20 &&
        value.Adults is >= 1 and <= 40 && value.Children is >= 0 and <= 40 &&
        value.CheckOut > value.CheckIn &&
        value.CheckOut.DayNumber - value.CheckIn.DayNumber <= 31;

    // The gateway supplies the property's business date, never the web server's clock.
    public static bool ValidStay(CustomerAvailabilityRequest value, DateOnly propertyToday) =>
        ValidShape(value) && value.CheckIn >= propertyToday;

    public static bool ValidKey(string? key) => Guid.TryParseExact(key, "N", out _);
}

// The adapter must own durable customer-to-booking links, transaction boundaries,
// revalidation, idempotency and all financial computations. No adapter is
// registered until its data model and provider identity have been approved.
public interface IProductionCustomerGateway
{
    Task<IReadOnlyList<CustomerPropertyDto>> PropertiesAsync(CancellationToken ct);
    Task<CustomerPropertyDto?> PropertyAsync(int propertyId, CancellationToken ct);
    Task<CustomerAvailabilityDto?> AvailabilityAsync(CustomerAvailabilityRequest request, CancellationToken ct);
    Task<CustomerQuoteDto> QuoteAsync(string customerId, CustomerQuoteRequest request, CancellationToken ct);
    Task<CustomerHoldDto> HoldAsync(string customerId, CustomerHoldRequest request, CancellationToken ct);
    Task ReleaseHoldAsync(string customerId, string holdId, CancellationToken ct);
    Task<CustomerResource<CustomerBookingDto>> BookAsync(string customerId, CustomerBookingRequest request, CancellationToken ct);
    Task<IReadOnlyList<CustomerResource<CustomerBookingDto>>> BookingsAsync(string customerId, CancellationToken ct);
    Task<CustomerResource<CustomerBookingDto>?> BookingAsync(string customerId, string bookingId, CancellationToken ct);
    Task<CustomerResource<CustomerBookingDto>?> RequestCancellationAsync(string customerId, string bookingId,
        CustomerCancellationRequest request, CancellationToken ct);
    Task<CustomerProfileDto?> ProfileAsync(string customerId, CancellationToken ct);
    Task<CustomerProfileDto?> UpdateProfileAsync(string customerId, CustomerProfileUpdateRequest request, CancellationToken ct);
    Task<CustomerResource<CustomerStayDto>?> StayAsync(string customerId, string bookingId, CancellationToken ct);
    Task<CustomerResource<CustomerFolioDto>?> FolioAsync(string customerId, string bookingId, CancellationToken ct);
    Task<CustomerResource<IReadOnlyList<CustomerDocumentDto>>?> DocumentsAsync(string customerId, string bookingId, CancellationToken ct);
    Task<IReadOnlyList<CustomerNotificationDto>> NotificationsAsync(string customerId, CancellationToken ct);
}
