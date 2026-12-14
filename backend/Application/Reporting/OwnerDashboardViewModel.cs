namespace Dotnetdashboard.Application.Reporting;

/// <summary>
/// Authoritative precalculated ViewModel for the Owner Mobile Application.
/// Provides high-level portfolio intelligence, revenue metrics, KPIs, and operational alerts.
/// The mobile UI must NEVER compute business metrics; it renders this authoritative contract directly.
/// </summary>
public class OwnerDashboardViewModel
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = string.Empty;
    public DateTime BusinessDate { get; set; } = DateTime.UtcNow.Date;
    public string Currency { get; set; } = "INR";

    // --- Capacity & Occupancy ---
    public int TotalRooms { get; set; }
    public int RoomsOccupied { get; set; }
    public int RoomsAvailable { get; set; }
    public int RoomsDirty { get; set; }
    public int RoomsMaintenance { get; set; }
    public decimal OccupancyPercent { get; set; }

    // --- Movement ---
    public int ArrivalsToday { get; set; }
    public int DeparturesToday { get; set; }
    public int StayOvers { get; set; }
    public int CancellationsToday { get; set; }
    public int NoShowsToday { get; set; }
    public int VIPArrivals { get; set; }

    // --- Revenue & Financial Intelligence ---
    public decimal RevenueToday { get; set; }
    public decimal RevenueThisMonth { get; set; }
    public decimal RoomRevenue { get; set; }
    public decimal FoodRevenue { get; set; }
    public decimal OtherRevenue { get; set; }
    public decimal OutstandingBalance { get; set; }

    // --- Tender Collection Breakdown (Authoritative from StayPayments) ---
    public decimal CashCollected { get; set; }
    public decimal CardCollected { get; set; }
    public decimal UpiCollected { get; set; }
    public decimal OtherTenderCollected { get; set; }

    // --- Performance Metrics ---
    /// <summary>Average Daily Rate (Total Room Revenue / Occupied Rooms)</summary>
    public decimal ADR { get; set; }

    /// <summary>Revenue Per Available Room (Total Room Revenue / Total Rooms)</summary>
    public decimal RevPAR { get; set; }

    // --- Operational Alerts & Exceptions ---
    public int OpenGuestRequests { get; set; }
    public int OverdueGuestRequests { get; set; }
    public int OpenComplaints { get; set; }
    public int OpenMaintenance { get; set; }

    // --- Phase 4 Commercial & Extended Luxury Intelligence ---
    public decimal CorporateAROverdue { get; set; }
    public decimal CorporateCreditExposure { get; set; }
    public int UpcomingEvents { get; set; }
    public decimal EventDepositsHeld { get; set; }
    public int NightAuditExceptions { get; set; }
    public decimal SpaUtilization { get; set; }
    public decimal EventSpaceUtilization { get; set; }

    // --- Executive Readiness ---
    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;
    public string ActivePeriod { get; set; } = "today";
    public int RoomsCleanReady { get; set; }
    public int RoomsCleaning { get; set; }
    public int RoomsAwaitingInspection { get; set; }
    public int ActiveHousekeepingTasks { get; set; }
    public int HighPriorityGuestRequests { get; set; }
    public int RecentlyResolvedGuestRequests { get; set; }
    public int OpenDiningOrders { get; set; }
    public int CompletedDiningOrdersToday { get; set; }
    public int PendingKitchenOrders { get; set; }
    public int ActiveDiningOutlets { get; set; }
    public decimal PaymentsCollected { get; set; }
    public List<OwnerMetricSource> MetricSources { get; set; } = new();
    public List<OwnerAttentionItem> AttentionItems { get; set; } = new();
    public List<OwnerMovementItem> Arrivals { get; set; } = new();
    public List<OwnerMovementItem> Departures { get; set; } = new();
    public List<OwnerOutletPerformanceItem> OutletPerformance { get; set; } = new();
}

public class OwnerMetricSource
{
    public string Metric { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
}

public class OwnerAttentionItem
{
    public string Severity { get; set; } = "Info";
    public string Department { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string Route { get; set; } = "#";
}

public class OwnerMovementItem
{
    public string GuestName { get; set; } = string.Empty;
    public string RoomName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool IsVip { get; set; }
    public string VipTier { get; set; } = string.Empty;
    public DateTime MovementDate { get; set; }
}

public class OwnerOutletPerformanceItem
{
    public string OutletName { get; set; } = string.Empty;
    public int OpenOrders { get; set; }
    public int CompletedToday { get; set; }
    public decimal RevenueToday { get; set; }
}
