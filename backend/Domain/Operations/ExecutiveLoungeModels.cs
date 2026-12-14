using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

public class LoungeAccessRecord
{
    public int Id { get; set; }
    public int? CheckInId { get; set; }
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    [Required] public string GuestName { get; set; } = string.Empty;
    public string VipTier { get; set; } = "Standard";
    public DateTime AccessTime { get; set; } = DateTime.UtcNow;
    public int GuestCount { get; set; } = 1;
    public bool IsComplimentary { get; set; } = true;
    public decimal SurchargeAmount { get; set; } = 0m;
    public bool IsBilledToFolio { get; set; } = false;
    public int? FolioItemId { get; set; }
    public string VerifiedBy { get; set; } = "LoungeConcierge";
}
