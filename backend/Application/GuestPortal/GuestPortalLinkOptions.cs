namespace Dotnetdashboard.Application.GuestPortal;

public sealed class GuestPortalLinkOptions
{
    public const string SectionName = "GuestPortal";

    public string PublicBaseUrl { get; set; } = string.Empty;
    public bool AllowDevelopmentLanFallback { get; set; } = true;
    public int DefaultTokenDays { get; set; } = 30;
    public int MaximumTokenDays { get; set; } = 90;
    public int TentCardTokenDays { get; set; } = 1825;
    public string DurableQrSigningKey { get; set; } = string.Empty;

    // Length is a minimum, not proof of entropy: provision a cryptographically random external key.
    public static bool IsSigningKeyValid(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        !string.Equals(key.Trim(), "SharannOS.GuestPortal.DurablePhysicalQr.v1", StringComparison.Ordinal) &&
        System.Text.Encoding.UTF8.GetByteCount(key) >= 32 &&
        key.Distinct().Skip(1).Any();
}
