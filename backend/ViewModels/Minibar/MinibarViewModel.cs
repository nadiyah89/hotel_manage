using System.ComponentModel.DataAnnotations;

namespace Dotnetdashboard.ViewModels.Minibar;

public sealed class MinibarViewModel
{
    [Range(1, int.MaxValue)]
    public int StayId { get; set; }

    [Required, StringLength(120, MinimumLength = 2)]
    public string ItemName { get; set; } = string.Empty;

    [Range(1, 100)]
    public int Quantity { get; set; } = 1;

    [Range(typeof(decimal), "0", "100000")]
    public decimal UnitPrice { get; set; }

    [Range(typeof(decimal), "0", "100000")]
    public decimal TaxAmount { get; set; }

    [Required, StringLength(100)]
    public string RequestKey { get; set; } = Guid.NewGuid().ToString("N");

    public bool IsEnabled { get; set; }
    public List<MinibarStayOption> ActiveStays { get; set; } = [];
    public List<MinibarChargeRow> RecentCharges { get; set; } = [];
    public int ChargesLastSevenDays { get; set; }
    public decimal TotalLastSevenDays { get; set; }
}

public sealed class MinibarStayOption
{
    public int StayId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
}

public sealed class MinibarChargeRow
{
    public int Id { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime PostedAt { get; set; }
    public int FolioItemId { get; set; }
}
