using Dotnetdashboard.Domain.Configuration;

namespace Dotnetdashboard.Application.GuestPortal;

public sealed class GuestServiceDefinition
{
    public string Code { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string ShortTitle { get; init; } = string.Empty;
    public string Tagline { get; init; } = string.Empty;
    public string Instruction { get; init; } = string.Empty;
    public string Icon { get; init; } = "fa-qrcode";
    public string TargetAnchor { get; init; } = "#home";
    public Func<PropertyFeatureSettings, bool> IsEnabledFunc { get; init; } = _ => true;

    public bool IsEnabled(PropertyFeatureSettings settings) => IsEnabledFunc(settings);
}

public static class GuestServiceQrRegistry
{
    public const string Room = "Room";
    public const string Food = "Food";
    public const string Housekeeping = "Housekeeping";
    public const string Concierge = "Concierge";
    public const string Spa = "Spa";
    public const string Transport = "Transport";
    public const string Valet = "Valet";
    public const string Luggage = "Luggage";
    public const string WakeUp = "WakeUp";
    public const string Assistance = "Assistance";
    public const string Laundry = "Laundry";
    public const string Venue = "Venue";
    public const string Table = "Table";
    public const string HotelInfo = "HotelInfo";
    public const string HotelWebsite = "HotelWebsite";

    public static readonly IReadOnlyList<GuestServiceDefinition> AllServices = new List<GuestServiceDefinition>
    {
        new()
        {
            Code = Room,
            Title = "Room / All Services",
            ShortTitle = "All Services",
            Tagline = "Complete digital guest concierge and palace services.",
            Instruction = "Scan to explore all digital concierge services for your room.",
            Icon = "fa-home",
            TargetAnchor = "#home",
            IsEnabledFunc = _ => true
        },
        new()
        {
            Code = Food,
            Title = "Food & In-Room Dining",
            ShortTitle = "In-Room Dining",
            Tagline = "Exquisite flavours and gourmet dining delivered to your door.",
            Instruction = "Scan to explore our curated culinary menu and order to your room.",
            Icon = "fa-cutlery",
            TargetAnchor = "#menu",
            IsEnabledFunc = s => s.EnableRoomService
        },
        new()
        {
            Code = Housekeeping,
            Title = "Housekeeping & Amenities",
            ShortTitle = "Housekeeping",
            Tagline = "Turndown, fresh bath towels, and luxury room amenities.",
            Instruction = "Scan to request housekeeping, fresh linens, or luxury toiletries.",
            Icon = "fa-bath",
            TargetAnchor = "#housekeeping",
            IsEnabledFunc = s => s.EnableHousekeeping
        },
        new()
        {
            Code = Concierge,
            Title = "Concierge Desk",
            ShortTitle = "Concierge",
            Tagline = "Curated itineraries, reservations, and personalized requests.",
            Instruction = "Scan to connect with your concierge for dining, tours, or assistance.",
            Icon = "fa-bell-o",
            TargetAnchor = "#concierge",
            IsEnabledFunc = s => s.EnableConcierge
        },
        new()
        {
            Code = Spa,
            Title = "Spa & Wellness",
            ShortTitle = "Spa & Wellness",
            Tagline = "Restorative therapies, Ayurvedic rituals, and holistic wellness.",
            Instruction = "Scan to view our spa therapies and reserve your wellness appointment.",
            Icon = "fa-heartbeat",
            TargetAnchor = "#spa",
            IsEnabledFunc = s => s.EnableSpaModule
        },
        new()
        {
            Code = Transport,
            Title = "Transport & Chauffeur",
            ShortTitle = "Transport",
            Tagline = "Private airport transfers and luxury chauffeur travel.",
            Instruction = "Scan to schedule airport pickup, drop, or local palace chauffeur travel.",
            Icon = "fa-car",
            TargetAnchor = "#transport",
            IsEnabledFunc = s => s.EnableTransportService
        },
        new()
        {
            Code = Valet,
            Title = "Valet Parking",
            ShortTitle = "Valet Retrieval",
            Tagline = "Seamless vehicle drop-off and prompt front-porch retrieval.",
            Instruction = "Scan to request your vehicle retrieved to the palace portico.",
            Icon = "fa-key",
            TargetAnchor = "#valet",
            IsEnabledFunc = s => s.EnableValetParking
        },
        new()
        {
            Code = Luggage,
            Title = "Luggage & Bell Desk",
            ShortTitle = "Luggage Assistance",
            Tagline = "White-glove luggage handling, arrival, and departure storage.",
            Instruction = "Scan to request bell desk luggage pickup or delivery to your room.",
            Icon = "fa-suitcase",
            TargetAnchor = "#luggage",
            IsEnabledFunc = s => s.EnableBellDesk
        },
        new()
        {
            Code = WakeUp,
            Title = "Wake-Up Call",
            ShortTitle = "Wake-Up Call",
            Tagline = "Personalized wake-up service tailored to your morning schedule.",
            Instruction = "Scan to schedule an authoritative morning wake-up call.",
            Icon = "fa-clock-o",
            TargetAnchor = "#wakeup",
            IsEnabledFunc = s => s.EnableWakeUpCalls
        },
        new()
        {
            Code = Laundry,
            Title = "Laundry & Dry Cleaning",
            ShortTitle = "Laundry",
            Tagline = "Pickup requests for laundry, dry cleaning and pressing.",
            Instruction = "Scan to request laundry pickup or garment-care assistance.",
            Icon = "fa-shopping-bag",
            TargetAnchor = "#laundry",
            IsEnabledFunc = s => s.EnableLaundryService
        },
        new()
        {
            Code = Assistance,
            Title = "Hotel Assistance",
            ShortTitle = "Assistance",
            Tagline = "24/7 Front Desk, maintenance, and guest services.",
            Instruction = "Scan to contact front desk and operations for prompt assistance.",
            Icon = "fa-info-circle",
            TargetAnchor = "#assistance",
            IsEnabledFunc = s => s.EnableGuestRequests
        }
    };

    public static GuestServiceDefinition? GetByCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return AllServices.FirstOrDefault(s => s.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsValidService(string? code)
    {
        return GetByCode(code) != null;
    }

    public static string NormalizeServiceCode(string? code)
    {
        var match = GetByCode(code);
        return match?.Code ?? Room;
    }
}
