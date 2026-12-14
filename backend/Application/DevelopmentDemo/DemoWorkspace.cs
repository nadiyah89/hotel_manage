namespace Dotnetdashboard.Application.DevelopmentDemo;

// These are not EF entities, financial records or authentication grants. Never translate
// them into real reservations/payments. Both future UI adapters resolve these same ports.
public sealed record DemoId
{
    public string Value { get; }
    public DemoId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("DEMO-", StringComparison.Ordinal) || value.Length <= 5)
            throw new ArgumentException("An explicitly DEMO-prefixed identifier is required.", nameof(value));
        Value = value;
    }
    public static DemoId New() => new("DEMO-" + Guid.NewGuid().ToString("N"));
}

public sealed record DemoScope(DemoId OrganizationId, DemoId PropertyId);
public sealed record DemoGuest(DemoId Id, DemoScope Scope, string DisplayName);
public sealed record DemoRoomInventory(DemoId RoomCategoryId, DemoScope Scope, int PhysicalRoomCount);
public sealed record DemoBookingDraft(DemoId Id, DemoScope Scope, DemoId GuestId, DemoId RoomCategoryId)
{
    public string Label => "DEMO DRAFT — NOT A RESERVATION; NO PAYMENT OR INVOICE";
}

public interface IDemoBookingRepository { DemoBookingDraft? FindDraft(DemoScope scope, DemoId id); }
public interface IDemoReservationRepository { IReadOnlyList<DemoBookingDraft> ListDrafts(DemoScope scope); }
public interface IDemoGuestRepository { DemoGuest? FindGuest(DemoScope scope, DemoId id); }
public interface IDemoRoomInventoryRepository { DemoRoomInventory? FindInventory(DemoScope scope, DemoId categoryId); }
public interface IDemoWorkspaceWriter
{
    void AddGuest(DemoGuest guest);
    void AddInventory(DemoRoomInventory inventory);
    void AddDraft(DemoBookingDraft draft);
}

// Primitive draft/fixture ports share the lock with the lifecycle partial class.
// Draft insertion alone is not a hold, confirmation or settlement.
public sealed partial class DemoWorkspace : IDemoBookingRepository, IDemoReservationRepository,
    IDemoGuestRepository, IDemoRoomInventoryRepository, IDemoWorkspaceWriter
{
    private readonly object gate = new();
    private readonly Dictionary<DemoId, DemoGuest> guests = new();
    private readonly Dictionary<DemoId, DemoRoomInventory> inventory = new();
    private readonly Dictionary<DemoId, DemoBookingDraft> drafts = new();

    public DemoBookingDraft? FindDraft(DemoScope scope, DemoId id)
    { lock (gate) return drafts.TryGetValue(id, out var value) && value.Scope == scope ? value : null; }
    public IReadOnlyList<DemoBookingDraft> ListDrafts(DemoScope scope)
    { lock (gate) return drafts.Values.Where(x => x.Scope == scope).ToArray(); }
    public DemoGuest? FindGuest(DemoScope scope, DemoId id)
    { lock (gate) return guests.TryGetValue(id, out var value) && value.Scope == scope ? value : null; }
    public DemoRoomInventory? FindInventory(DemoScope scope, DemoId categoryId)
    { lock (gate) return inventory.TryGetValue(categoryId, out var value) && value.Scope == scope ? value : null; }
    public void AddGuest(DemoGuest guest)
    { ValidateScope(guest.Scope); lock (gate) guests.Add(guest.Id, guest); }
    public void AddInventory(DemoRoomInventory value)
    {
        ValidateScope(value.Scope);
        if (value.PhysicalRoomCount < 0) throw new ArgumentOutOfRangeException(nameof(value));
        lock (gate) inventory.Add(value.RoomCategoryId, value);
    }
    public void AddDraft(DemoBookingDraft draft)
    {
        ValidateScope(draft.Scope);
        lock (gate)
        {
            if (FindGuest(draft.Scope, draft.GuestId) == null || FindInventory(draft.Scope, draft.RoomCategoryId) == null)
                throw new InvalidOperationException("Demo draft requires guest and room inventory in the same scope.");
            drafts.Add(draft.Id, draft);
        }
    }
    private static void ValidateScope(DemoScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(scope.OrganizationId);
        ArgumentNullException.ThrowIfNull(scope.PropertyId);
    }
}
