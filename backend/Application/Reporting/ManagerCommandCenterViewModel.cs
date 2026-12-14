namespace Dotnetdashboard.Application.Reporting;

/// <summary>
/// Authoritative precalculated ViewModel for the Operations / Manager Mobile Application.
/// Provides real-time operational queues across front desk, housekeeping, F&B, and maintenance.
/// Role-governed mobile clients consume this contract directly.
/// </summary>
public class ManagerCommandCenterViewModel
{
    public int PropertyId { get; set; } = 1;
    public string PropertyName { get; set; } = string.Empty;
    public DateTime AsOf { get; set; } = DateTime.UtcNow;

    // --- Room Inventory Queues ---
    public int TotalRooms { get; set; }
    public int CleanRooms { get; set; }
    public int DirtyRooms { get; set; }
    public int CleaningRooms { get; set; }
    public int InspectedRooms { get; set; }
    public int MaintenanceRooms { get; set; }
    public int AvailableRooms { get; set; }

    // --- Front Desk Queues ---
    public int ArrivalsExpected { get; set; }
    public int PendingCheckIns { get; set; }
    public int DeparturesExpected { get; set; }
    public int PendingCheckOuts { get; set; }
    public int VIPArrivals { get; set; }
    public int InHouseGuests { get; set; }

    // --- Housekeeping Workload ---
    public int HousekeepingPendingTasks { get; set; }
    public int HousekeepingInProgressTasks { get; set; }
    public int HousekeepingAwaitingInspection { get; set; }

    // --- Guest Requests & SLAs ---
    public int OpenGuestRequests { get; set; }
    public int OverdueSLAs { get; set; }

    public int OpenFoodOrders { get; set; }
    public int OpenMaintenance { get; set; }
    public decimal OutstandingPayments { get; set; }
    public int ScheduledTransports { get; set; }
    
    // --- Phase 4 Operational Queues ---
    public int TodaySpaAppointments { get; set; }
    public int ValetRetrievalRequests { get; set; }
    public int TodayEvents { get; set; }
    public int UpcomingBeoDeadlines { get; set; }
    public int CorporateCreditExceptions { get; set; }
    public int CityLedgerOverdueItems { get; set; }
    public int NightAuditExceptions { get; set; }
    public int VenueConflicts { get; set; }
}
