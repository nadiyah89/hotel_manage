using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.Domain.Wellness;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;

namespace Dotnetdashboard.ViewModels.GuestPortal;

public static class GuestPortalQrModes
{
    public const string TentCard = "TentCard";
    public const string Transient = "Transient";
}

public sealed class GuestAccessTokenPayload
{
    public int TokenVersion { get; set; } = 2;
    public string Context { get; set; } = "Room";
    public int PropertyId { get; set; } = 1;
    public int? RoomId { get; set; }
    public int? VenueId { get; set; }
    public int? TableId { get; set; }
    public int QrKeyVersion { get; set; } = 1;
    public string Mode { get; set; } = GuestPortalQrModes.TentCard;
    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddDays(30);
}

public sealed class GuestPortalPageViewModel
{
    public string Token { get; set; } = string.Empty;
    public string Context { get; set; } = "Room";
    public string ServiceCode => Context;
    public string TargetAnchor { get; set; } = "#home";
    public CompanyProfile Hotel { get; set; } = new();
    public PropertyFeatureSettings Settings { get; set; } = new();
    public Room? Room { get; set; }
    public DiningVenue? Venue { get; set; }
    public DiningTable? DiningTable { get; set; }
    public CheckIn? Stay { get; set; }
    public bool IsPublicHotelInfo { get; set; }
    public bool IsVenueDining => Venue != null && Room == null;
    public bool IsTableDining => DiningTable != null;
    public bool IsServiceDisabled { get; set; }
    public string? DisabledReason { get; set; }
    public List<GuestServiceCardViewModel> Services { get; set; } = new();
    public List<GuestMenuSectionViewModel> MenuSections { get; set; } = new();
    public List<FoodOrder> RecentOrders { get; set; } = new();
    public List<GuestServiceRequest> RecentRequests { get; set; } = new();
    public List<SpaServiceItem> SpaServices { get; set; } = new();
    public List<ValetParkingRecord> ActiveValetRecords { get; set; } = new();
    public string? AlertSuccess { get; set; }
    public string? AlertError { get; set; }
    public bool HasStay => Stay != null;
    public bool CanOrderFood => IsVenueDining || IsTableDining || Settings.EnableRoomService || Settings.EnableRestaurantPos;

    // Digital Payment Support
    public FoodOrder? PendingPaymentOrder { get; set; }
    public string? UpiPaymentString { get; set; }
    public string? UpiQrSvg { get; set; }
    public bool IsGatewayConfigured { get; set; }

    // Phase 2: Laundry and Spa Guest Portal Integration
    public List<Dotnetdashboard.Domain.Configuration.PropertyLaundryItem> LaundryItems { get; set; } = new();
    public List<LaundryOrder> GuestLaundryOrders { get; set; } = new();
    public List<Dotnetdashboard.Domain.Wellness.SpaBooking> GuestSpaAppointments { get; set; } = new();
}

public sealed class GuestLaundryRequestInput
{
    public string Token { get; set; } = string.Empty;
    public string ServiceType { get; set; } = "Laundry";
    public int ItemCount { get; set; } = 1;
    public string ItemDetails { get; set; } = string.Empty;
    public decimal EstimatedAmount { get; set; }
}

public sealed class GuestSpaBookingInput
{
    public string Token { get; set; } = string.Empty;
    public int ServiceItemId { get; set; }
    public DateTime PreferredTime { get; set; }
    public string Notes { get; set; } = string.Empty;
}

public sealed class GuestServiceCardViewModel
{
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = GuestRequestCategory.Other;
    public string Icon { get; set; } = "fa-bell-o";
    public bool RequiresDetails { get; set; }
    public string Placeholder { get; set; } = "Anything we should know?";
}

public sealed class GuestMenuSectionViewModel
{
    public string Name { get; set; } = string.Empty;
    public List<FoodItem> Items { get; set; } = new();
}

public sealed class GuestFoodItemQuantityInput
{
    public int FoodItemId { get; set; }
    public int Quantity { get; set; }
}

public sealed class GuestFoodOrderInput
{
    public string Token { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = "Bill To Room"; // "Bill To Room", "UPI QR", "Online Gateway"
    public string ClientRequestId { get; set; } = string.Empty;
    public List<GuestFoodItemQuantityInput> Items { get; set; } = new();
}

public sealed class GuestServiceRequestInput
{
    public string Token { get; set; } = string.Empty;
    public string Category { get; set; } = GuestRequestCategory.Other;
    public string Description { get; set; } = string.Empty;
}

public sealed class GuestPaymentVerificationInput
{
    public string Token { get; set; } = string.Empty;
    public int OrderId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string TransactionReference { get => Reference; set => Reference = value; }
    public decimal Amount { get; set; }
    public string PaymentMethod { get; set; } = "UPI QR";
}

public sealed class ServiceQrPassItemViewModel
{
    public string ServiceCode { get; set; } = "Room";
    public string ServiceTitle { get; set; } = "Room / All Services";
    public string ShortTitle { get; set; } = "All Services";
    public string Tagline { get; set; } = string.Empty;
    public string Instruction { get; set; } = string.Empty;
    public string Icon { get; set; } = "fa-qrcode";
    public string TargetAnchor { get; set; } = "#home";
    public string AccessToken { get; set; } = string.Empty;
    public string AccessUrl { get; set; } = string.Empty;
    public string QrSvg { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class RoomQrPassItemViewModel
{
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string RoomType { get; set; } = string.Empty;
    public int? Floor { get; set; }
    public int? Occupancy { get; set; }
    public decimal? Price { get; set; }
    public bool IsOccupied { get; set; }
    public string? ResidentGuestName { get; set; }
    public string? CurrentGuestName { get => ResidentGuestName; set => ResidentGuestName = value; }
    public int? ActiveStayId { get; set; }
    public int? StayId { get => ActiveStayId; set => ActiveStayId = value; }
    public int QrKeyVersion { get; set; } = 1;
    public string Token { get; set; } = string.Empty;
    public string AccessToken { get => Token; set => Token = value; }
    public string AccessUrl { get; set; } = string.Empty;
    public string QrSvg { get; set; } = string.Empty;
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddDays(30);

    // Service-wise QR passes for this room
    public List<ServiceQrPassItemViewModel> ServiceQrs { get; set; } = new();
}

public sealed class RoomQrDirectoryViewModel
{
    public string HotelName { get; set; } = "Sharann Luxury Palace & Resorts";
    public string? HotelWebsiteUrl { get; set; }
    public int ActiveVenueCount { get; set; }
    public int ActiveTableCount { get; set; }
    public int RoomQrReadyCount => Rooms.Count(r => !string.IsNullOrWhiteSpace(r.AccessUrl) && !string.IsNullOrWhiteSpace(r.QrSvg));
    public int RoomQrAttentionCount => Math.Max(0, TotalRooms - RoomQrReadyCount);
    public int DuplicatePayloadCount => Rooms.Select(r => r.AccessUrl).Where(u => !string.IsNullOrWhiteSpace(u)).GroupBy(u => u).Count(g => g.Count() > 1);
    public bool HasVenueQrDestination { get; set; }
    public bool HasTableQrDestination { get; set; }
    public List<VenueQrItemViewModel> VenueQrs { get; set; } = new();
    public List<PublicQrItemViewModel> PublicQrs { get; set; } = new();
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public string? Search { get; set; }
    public int TotalRooms { get; set; }
    public int OccupiedRooms { get; set; }
    public int VacantRooms => Math.Max(0, TotalRooms - OccupiedRooms);
    public List<RoomQrPassItemViewModel> Rooms { get; set; } = new();
    public List<RoomQrPassItemViewModel> Items { get => Rooms; set => Rooms = value; }
}

public sealed class VenueQrItemViewModel
{
    public string Name { get; set; } = string.Empty;
    public string Context { get; set; } = string.Empty;
    public string Status { get; set; } = "ACTIVE";
    public string AccessUrl { get; set; } = string.Empty;
    public string QrSvg { get; set; } = string.Empty;
    public int? VenueId { get; set; }
    public int? TableId { get; set; }
}

public sealed class PublicQrItemViewModel
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "ACTIVE";
    public string AccessUrl { get; set; } = string.Empty;
    public string QrSvg { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class QrPresentationCardViewModel
{
    public string Purpose { get; set; } = string.Empty;
    public string ContextLabel { get; set; } = string.Empty;
    public string Instruction { get; set; } = "Scan with your camera.";
    public string Status { get; set; } = "ACTIVE";
    public string QrSvg { get; set; } = string.Empty;
    public string AccessUrl { get; set; } = string.Empty;
    public string? PreviewUrl { get; set; }
    public string? PrintUrl { get; set; }
    public string? RotateRoomName { get; set; }
    public int? RotateRoomId { get; set; }
    public bool CanRotate { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string DisabledReason { get; set; } = string.Empty;
}

public sealed class PrintTentCardViewModel
{
    public string HotelName { get; set; } = "Sharann Luxury Palace";
    public int RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string RoomType { get; set; } = string.Empty;
    public int? Floor { get; set; }
    public int QrKeyVersion { get; set; } = 1;
    public string QrMode { get; set; } = GuestPortalQrModes.TentCard;
    public string ServiceCode { get; set; } = "Room";
    public string ServiceTitle { get; set; } = "Digital Concierge";
    public string ServiceTagline { get; set; } = "In-Room Dining • Housekeeping • Concierge Assistance";
    public string ServiceInstruction { get; set; } = "Scan with your Camera";
    public string ServiceIcon { get; set; } = "fa-qrcode";
    public string Token { get; set; } = string.Empty;
    public string AccessToken { get => Token; set => Token = value; }
    public string AccessUrl { get; set; } = string.Empty;
    public string QrSvg { get; set; } = string.Empty;
    public string ContactNo { get; set; } = string.Empty;
    public string ConciergePhone { get => ContactNo; set => ContactNo = value; }
    public string WifiNetwork { get; set; } = string.Empty;
    public string WifiPassword { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddDays(30);
}
