namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Authoritative categories for line items posted to a guest folio ledger.
/// </summary>
public static class FolioItemType
{
    public const string RoomCharge = "RoomCharge";
    public const string RoomUpgrade = "RoomUpgrade";
    public const string ExtraGuest = "ExtraGuest";
    public const string Food = "Food";
    public const string RoomService = "RoomService";
    public const string Laundry = "Laundry";
    public const string MiniBar = "MiniBar";
    public const string Spa = "Spa";
    public const string Salon = "Salon";
    public const string Valet = "Valet";
    public const string Recreation = "Recreation";
    public const string BusinessCenter = "BusinessCenter";
    public const string EventCharge = "EventCharge";
    public const string CityLedgerTransfer = "CityLedgerTransfer";
    public const string Service = "Service";
    public const string Tax = "Tax";
    public const string Discount = "Discount";
    public const string Adjustment = "Adjustment";
    public const string Other = "Other";

    public static readonly string[] All =
    [
        RoomCharge,
        RoomUpgrade,
        ExtraGuest,
        Food,
        RoomService,
        Laundry,
        MiniBar,
        Spa,
        Salon,
        Valet,
        Recreation,
        BusinessCenter,
        EventCharge,
        CityLedgerTransfer,
        Service,
        Tax,
        Discount,
        Adjustment,
        Other
    ];
}
