namespace Dotnetdashboard.Models
{
    public class DashboardViewModel
    {
        public int TotalRooms { get; set; }
        public int AvailableRooms { get; set; }
        public int OccupiedRooms { get; set; }
        public int TodayCheckIns { get; set; }
        public int TodayCheckOuts { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal AdvanceCollected { get; set; }
        public decimal PurchaseTotal { get; set; }
        public int PurchaseCount { get; set; }
        public List<CheckIn> RecentCheckIns { get; set; } = new();
        public List<Purchase> RecentPurchases { get; set; } = new();
    }
}
