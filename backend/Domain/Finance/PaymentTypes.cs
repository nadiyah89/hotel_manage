namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Authoritative payment methods supported by SharannOS.
/// </summary>
public static class PaymentMethod
{
    public const string Cash = "Cash";
    public const string Card = "Card";
    public const string UPI = "UPI";
    public const string BankTransfer = "BankTransfer";
    public const string OnlineGateway = "OnlineGateway";
    public const string CityLedger = "CityLedger";

    // Legacy method strings for backward compatibility with Phase 1
    public const string CardTerminal = "Card terminal";
    public const string UPITerminal = "UPI terminal";
    public const string BankTransferSpaced = "Bank transfer";

    public static readonly string[] All =
    [
        Cash,
        Card,
        UPI,
        BankTransfer,
        OnlineGateway,
        CityLedger,
        CardTerminal,
        UPITerminal,
        BankTransferSpaced
    ];

    public static bool IsValid(string method) =>
        All.Contains(method, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Authoritative states for payments recorded against stays or folios.
/// </summary>
public static class PaymentStatus
{
    public const string Settled = "Settled";
    public const string Pending = "Pending";
    public const string Refunded = "Refunded";
    public const string Voided = "Voided";
    public const string Failed = "Failed";

    public static readonly string[] All = [Settled, Pending, Refunded, Voided, Failed];
}
