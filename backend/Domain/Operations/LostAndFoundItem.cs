using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.Domain.Operations;

/// <summary>
/// Authoritative domain entity representing an audited Lost & Found property record.
/// </summary>
public class LostAndFoundItem
{
    public int Id { get; set; }

    public string ReferenceNumber { get; set; } = string.Empty;

    [Required]
    public string ItemName { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;
    public string LocationFound { get; set; } = string.Empty; // e.g. Room 302, Lobby Lounge, Pool Area
    public int? RoomId { get; set; }

    public string FoundBy { get; set; } = string.Empty;
    public DateTime DateFound { get; set; } = DateTime.UtcNow;

    public string StorageLocation { get; set; } = "HousekeepingSecuritySafe";
    public string PossibleGuestName { get; set; } = string.Empty;
    public int? PossibleStayId { get; set; }

    public string Status { get; set; } = "Found"; // Found, Claimed, Disposed, Donated
    public DateTime? ClaimedAt { get; set; }
    public string ReturnedTo { get; set; } = string.Empty;
    public string ProofOfIdentityOrNotes { get; set; } = string.Empty;
    public string HandledBy { get; set; } = string.Empty;
}
