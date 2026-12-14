using System;
using System.Collections.Generic;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Models;

namespace Dotnetdashboard.ViewModels.Dining;

public class KdsItemViewModel
{
    public int Id { get; set; }
    public int FoodOrderId { get; set; }
    public int FoodItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public string KitchenStatus { get; set; } = "Queued";
    public string KitchenStation { get; set; } = "Main Kitchen";
    public string CourseType { get; set; } = "Main";
    public string SpecialInstructions { get; set; } = string.Empty;
    public List<SelectedModifierSnapshot> Modifiers { get; set; } = new();

    // Dietary & Allergens
    public BaseFoodType BaseFoodType { get; set; } = BaseFoodType.Vegetarian;
    public DietaryFlags DietaryFlags { get; set; } = DietaryFlags.None;
    public AllergenFlags AllergenFlags { get; set; } = AllergenFlags.None;
    public int PrepMinutes { get; set; } = 20;

    public bool IsVegetarian => BaseFoodType == BaseFoodType.Vegetarian;
    public bool IsNonVegetarian => BaseFoodType == BaseFoodType.NonVegetarian;
    public bool ContainsEgg => BaseFoodType == BaseFoodType.ContainsEgg;
    public bool IsJain => DietaryFlags.HasFlag(DietaryFlags.Jain);
    public bool IsVegan => DietaryFlags.HasFlag(DietaryFlags.Vegan);
    public bool IsGlutenFree => DietaryFlags.HasFlag(DietaryFlags.GlutenFree);
    public bool IsDairyFree => DietaryFlags.HasFlag(DietaryFlags.DairyFree);
    public bool IsNutFree => DietaryFlags.HasFlag(DietaryFlags.NutFree);
    public bool IsHalal => DietaryFlags.HasFlag(DietaryFlags.Halal);

    public List<string> DeclaredAllergens
    {
        get
        {
            var list = new List<string>();
            if (AllergenFlags.HasFlag(AllergenFlags.Milk)) list.Add("Dairy / Milk");
            if (AllergenFlags.HasFlag(AllergenFlags.Egg)) list.Add("Egg");
            if (AllergenFlags.HasFlag(AllergenFlags.Peanut)) list.Add("Peanuts");
            if (AllergenFlags.HasFlag(AllergenFlags.TreeNut)) list.Add("Tree Nuts");
            if (AllergenFlags.HasFlag(AllergenFlags.Soy)) list.Add("Soy");
            if (AllergenFlags.HasFlag(AllergenFlags.WheatGluten)) list.Add("Gluten / Wheat");
            if (AllergenFlags.HasFlag(AllergenFlags.Sesame)) list.Add("Sesame");
            if (AllergenFlags.HasFlag(AllergenFlags.Fish)) list.Add("Fish");
            if (AllergenFlags.HasFlag(AllergenFlags.Shellfish)) list.Add("Crustacean / Shellfish");
            return list;
        }
    }
}

public class KdsTicketViewModel
{
    public int OrderId { get; set; }
    public string OrderNumber => $"#ORD-{OrderId:D4}";
    public int PropertyId { get; set; }
    public int? VenueId { get; set; }
    public string VenueName { get; set; } = "In-Room Dining";
    public int? RoomId { get; set; }
    public string RoomName { get; set; } = string.Empty;
    public string TableNumber { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string OrderType { get; set; } = "Room Service";
    public string Status { get; set; } = "Ordered";
    public DateTime CreatedAt { get; set; }
    public string Notes { get; set; } = string.Empty;
    public int TargetPrepMinutes { get; set; } = 25;
    public int ElapsedMinutes => (int)Math.Max(0, (DateTime.UtcNow - CreatedAt).TotalMinutes);

    public bool IsVip { get; set; }
    public string AssignedRunnerName { get; set; } = string.Empty;
    public DateTime? DispatchedAt { get; set; }

    public List<KdsItemViewModel> Items { get; set; } = new();
    public bool IsInRoomDining => !string.IsNullOrWhiteSpace(RoomName);
    public bool IsTableService => string.IsNullOrWhiteSpace(RoomName) && !string.IsNullOrWhiteSpace(TableNumber);
    public string SourceHeader => IsInRoomDining ? "IN-ROOM DINING" : VenueName.ToUpperInvariant();
    public string SourceDetail => IsInRoomDining ? $"Room {RoomName}" : (IsTableService ? $"Table {TableNumber}" : "Venue Order");
    public string SourceCssClass => IsInRoomDining ? "room" : "table";

    public int TotalItemsCount => Items.Sum(i => i.Quantity);
    public int ReadyItemsCount => Items.Where(i => i.KitchenStatus == "Ready" || i.KitchenStatus == "Completed").Sum(i => i.Quantity);
    public decimal TotalAmount => Items.Sum(i => i.Quantity * i.Price);

    // SLA State derived dynamically
    public string SlaStatus
    {
        get
        {
            if (Status == "Delivered" || Status == "BilledToRoom" || Status == "Cancelled") return "Completed";
            if (ElapsedMinutes > TargetPrepMinutes + 10) return "Critical";
            if (ElapsedMinutes > TargetPrepMinutes) return "Overdue";
            if (ElapsedMinutes >= (int)(TargetPrepMinutes * 0.75)) return "Approaching";
            return "Normal";
        }
    }

    public bool HasAllergens => Items.Any(i => i.AllergenFlags != AllergenFlags.None) || Notes.Contains("ALLERGY", StringComparison.OrdinalIgnoreCase) || Items.Any(i => i.SpecialInstructions.Contains("ALLERGY", StringComparison.OrdinalIgnoreCase));
    public List<string> CombinedAllergens
    {
        get
        {
            var list = Items.SelectMany(i => i.DeclaredAllergens).Distinct().ToList();
            if (Notes.Contains("Peanut", StringComparison.OrdinalIgnoreCase) && !list.Contains("Peanuts")) list.Add("Peanuts");
            if (Notes.Contains("Tree Nut", StringComparison.OrdinalIgnoreCase) && !list.Contains("Tree Nuts")) list.Add("Tree Nuts");
            if (Notes.Contains("Shellfish", StringComparison.OrdinalIgnoreCase) && !list.Contains("Crustacean / Shellfish")) list.Add("Crustacean / Shellfish");
            if (!list.Any() && Notes.Contains("ALLERGY", StringComparison.OrdinalIgnoreCase)) list.Add("Declared in Notes");
            return list;
        }
    }

    public bool CanDispatch => Items.Where(i => i.KitchenStatus != "Cancelled").All(i => i.KitchenStatus == "Ready" || i.KitchenStatus == "Completed");
}

public class KdsWorkspaceViewModel
{
    public string SelectedStation { get; set; } = "All";
    public int? SelectedVenueId { get; set; }
    public string CurrentBusinessDate { get; set; } = string.Empty;
    public List<string> Stations { get; set; } = new();
    public List<DiningVenue> Venues { get; set; } = new();
    public List<KdsTicketViewModel> ActiveTickets { get; set; } = new();

    // Summary counters
    public int TotalActiveOrders => ActiveTickets.Count;
    public int PreparingOrders => ActiveTickets.Count(t => t.Status == "Preparing");
    public int ReadyOrders => ActiveTickets.Count(t => t.Status == "Ready");
    public int OverdueOrders => ActiveTickets.Count(t => t.SlaStatus == "Overdue" || t.SlaStatus == "Critical");

    // Permissions
    public bool CanUpdateKds { get; set; } = true;
    public bool CanDeliverOrders { get; set; } = true;
}

public class IrdWorkspaceViewModel
{
    public string CurrentBusinessDate { get; set; } = string.Empty;
    public List<KdsTicketViewModel> NewOrders { get; set; } = new();
    public List<KdsTicketViewModel> KitchenPrepOrders { get; set; } = new();
    public List<KdsTicketViewModel> ReadyAtPassOrders { get; set; } = new();
    public List<KdsTicketViewModel> OutForDeliveryOrders { get; set; } = new();
    public List<KdsTicketViewModel> DeliveredTodayOrders { get; set; } = new();
    public List<FoodOrder> TrayClearanceOrders { get; set; } = new();

    public int TotalActiveDeliveries => NewOrders.Count + KitchenPrepOrders.Count + ReadyAtPassOrders.Count + OutForDeliveryOrders.Count;
    public int PendingTrayPickups => TrayClearanceOrders.Count(t => t.TrayStatus == TrayClearanceStatus.PickupRequested);

    public bool CanDeliverOrders { get; set; } = true;
}
