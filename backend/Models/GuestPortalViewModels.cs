namespace Dotnetdashboard.Models
{
    public class GuestPortalViewModel
    {
        public Dotnetdashboard.Models.Room.Room? Room { get; set; }
        public CompanyProfile Hotel { get; set; } = new();
        public GuestBooking Booking { get; set; } = new();
        public FoodOrder Order { get; set; } = new();
        public List<FoodItem> FoodItems { get; set; } = new();
    }

    public class FoodItemQuantityInput
    {
        public int FoodItemId { get; set; }
        public int Quantity { get; set; }
    }
}
