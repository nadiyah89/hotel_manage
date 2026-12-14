namespace Dotnetdashboard.Domain.Crm;

public static class GuestVipTier
{
    public const string Standard = "Standard";
    public const string RepeatGuest = "RepeatGuest";
    public const string VIP = "VIP";
    public const string VVIP = "VVIP";
    public const string Corporate = "Corporate";
    public const string SpecialAttention = "SpecialAttention";

    public static readonly string[] All = [Standard, RepeatGuest, VIP, VVIP, Corporate, SpecialAttention];
}
