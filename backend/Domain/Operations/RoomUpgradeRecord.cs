using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Append-only historical room upgrade and movement ledger.
/// Preserves complete chronological movement without overwriting past assignments.
/// </summary>
public class RoomUpgradeRecord
{
    [Key]
    public int Id { get; set; }

    public int PropertyId { get; set; }

    public int CheckInId { get; set; }

    public int PreviousRoomId { get; set; }

    public int NewRoomId { get; set; }

    [Required]
    [MaxLength(50)]
    public string UpgradeType { get; set; } = RoomUpgradeType.PaidUpgrade;

    [Required]
    [MaxLength(255)]
    public string Reason { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PreviousRateSnapshot { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NewRateSnapshot { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal RateDifferencePerNight { get; set; }

    public int RemainingNights { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalUpgradeCharge { get; set; }

    [NotMapped]
    public decimal AmountCharged => TotalUpgradeCharge;

    public int? FolioItemId { get; set; }

    [MaxLength(100)]
    public string AuthorizedBy { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string CreatedBy { get; set; } = "Staff";

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public static class RoomUpgradeType
{
    public const string PaidUpgrade = "PaidUpgrade";
    public const string ComplimentaryVip = "ComplimentaryVip";
    public const string ServiceRecovery = "ServiceRecovery";
    public const string OperationalMove = "OperationalMove";

    public static readonly string[] All = [PaidUpgrade, ComplimentaryVip, ServiceRecovery, OperationalMove];
}
