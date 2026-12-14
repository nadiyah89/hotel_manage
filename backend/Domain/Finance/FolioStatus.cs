namespace Dotnetdashboard.Domain.Finance;

/// <summary>
/// Authoritative lifecycle statuses for a guest stay folio.
/// </summary>
public static class FolioStatus
{
    public const string Open = "Open";
    public const string Closed = "Closed";
    public const string Suspended = "Suspended";
    public const string Voided = "Voided";

    public static readonly string[] All = [Open, Closed, Suspended, Voided];
}
