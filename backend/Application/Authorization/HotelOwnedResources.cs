using Dotnetdashboard.Data;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Application.Authorization;

public sealed record HotelResourceRef(string Kind, object Id);
public sealed record HotelOwnedFacts(int? PropertyId, int? OrganizationId, IReadOnlyList<HotelResourceRef> Parents);
public interface IHotelOwnedResourceReader
{
    Task<HotelOwnedFacts?> ReadAsync(HotelResourceRef resource, CancellationToken ct);
}

/// <summary>Fixed entity allowlist; request values can select keys, never entity types or SQL.</summary>
public sealed class LegacyHotelOwnedResourceReader(ApplicationDbContext db) : IHotelOwnedResourceReader
{
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "HotelProperty", "Room", "RoomCategory", "CheckIn", "GuestBooking", "GuestProfile", "Purchase",
        "Folio", "FolioItem", "FoodItem", "DiningVenue", "DiningMenu", "MenuCategory", "VenueOperatingSchedule",
        "HousekeepingTask", "GuestServiceRequest", "LaundryOrder", "PropertyLaundryItem", "SpaBooking", "SpaServiceItem",
        "SpaTherapist", "SpaTreatmentRoom", "TransportBooking", "ValetParkingRecord", "OperationalAttentionItem",
        "PropertyBookingEnhancement", "PropertyServiceCatalogItem", "ReservationAmendmentRequest", "ReservationPaymentCapture",
        "ReservationPaymentIntent", "ReservationRefund", "AutomationRule", "AutomationExecution", "AutomationEvent",
        "CommunicationMessage", "DocumentArtifact", "BookingEnhancementSnapshot", "StaffNotification"
    };
    public async Task<HotelOwnedFacts?> ReadAsync(HotelResourceRef resource, CancellationToken ct)
    {
        if (!Kinds.Contains(resource.Kind)) return null;
        var type = db.Model.GetEntityTypes().Single(e => e.ClrType.Name == resource.Kind).ClrType;
        var row = await db.FindAsync(type, [resource.Id], ct);
        if (row is null) return null;
        object? Value(string name) => type.GetProperty(name)?.GetValue(row);
        int? Int(string name) => Value(name) is int id && id > 0 ? id : null;
        var parents = new List<HotelResourceRef>();
        void Link(string name, string kind)
        {
            var value = Value(name);
            if (value is int id) parents.Add(new(kind, id)); // A populated nonpositive FK is invalid, not an absent relationship.
            else if (value is string text) parents.Add(new(kind, text));
        }
        Link("RoomId", "Room"); Link("CheckInId", "CheckIn"); Link("GuestProfileId", "GuestProfile");
        Link("GuestBookingId", "GuestBooking"); Link("BookingId", "GuestBooking"); Link("FolioId", "Folio");
        Link("AssignedRoomId", "Room");
        Link("GuestServiceRequestId", "GuestServiceRequest"); Link("CaptureId", "ReservationPaymentCapture");
        Link("PaymentIntentId", "ReservationPaymentIntent");
        if (resource.Kind is "FoodItem" or "DiningMenu" or "VenueOperatingSchedule") Link("VenueId", "DiningVenue");
        if (resource.Kind is "FoodItem" or "MenuCategory") Link("MenuId", "DiningMenu");
        if (resource.Kind == "FoodItem") Link("CategoryId", "MenuCategory");
        if (resource.Kind == "Room") Link("RoomCategoryId", "RoomCategory");
        if (resource.Kind == "SpaBooking")
        { Link("ServiceItemId", "SpaServiceItem"); Link("TherapistId", "SpaTherapist"); Link("TreatmentRoomId", "SpaTreatmentRoom"); }
        if (resource.Kind == "AutomationExecution") { Link("RuleId", "AutomationRule"); Link("EventId", "AutomationEvent"); }
        if (resource.Kind == "CommunicationMessage") { Link("ExecutionId", "AutomationExecution"); Link("DocumentArtifactId", "DocumentArtifact"); }
        var property = resource.Kind == "HotelProperty" ? Int("Id") : Int("PropertyId");
        // Existing unparented food catalogue rows belong to the legacy flagship; no other fallback is allowed.
        if (resource.Kind == "FoodItem" && property == null && parents.Count == 0) property = 1;
        return new(property, Int("TenantId"), parents);
    }
}

public sealed class HotelOwnedResources(IHotelOwnedResourceReader reader)
{
    public async Task<int?> PropertyAsync(HotelResourceRef resource, CancellationToken ct = default) =>
        (await WalkAsync(resource, new(), ct))?.Property;

    public async Task<bool> ValidateAsync(IEnumerable<HotelResourceRef> resources, HotelAuthorizationScope scope, CancellationToken ct = default)
    {
        if (scope.Kind != HotelScopeKind.Property || !scope.IsValid) return false;
        // Sharing the seen map also reconciles all populated parent links across submitted resources.
        var seen = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            var result = await WalkAsync(resource, seen, ct);
            if (result is null || (result.Value.Property.HasValue && result.Value.Property != scope.PropertyId) ||
                (result.Value.Organization.HasValue && result.Value.Organization != scope.OrganizationId)) return false;
            if (result.Value.Property is null && result.Value.Organization is null) return false;
        }
        return true;
    }

    private async Task<(int? Property, int? Organization)?> WalkAsync(HotelResourceRef resource,
        Dictionary<string, object> seen, CancellationToken ct, int depth = 0)
    {
        if (depth > 12 || resource.Id is int id && id <= 0 || resource.Id is string text && string.IsNullOrWhiteSpace(text)) return null;
        // Different rooms/stays are legitimate across a request only when explicitly handled as a move.
        // Menu/venue/stay relationships must describe one coherent graph.
        if (seen.TryGetValue(resource.Kind, out var key) && !Equals(key, resource.Id)) return null;
        seen[resource.Kind] = resource.Id;
        var facts = await reader.ReadAsync(resource, ct);
        if (facts is null) return null;
        int? property = facts.PropertyId, organization = facts.OrganizationId;
        // Booking room fields are historical assignment facts. A checked-in guest may since have moved rooms.
        // Validate their ownership in a separate graph, without equating a historical booking room with a current stay room.
        var parentSeen = resource.Kind == "GuestBooking"
            ? seen.Where(p => p.Key == "GuestBooking").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)
            : seen;
        foreach (var parent in facts.Parents)
        {
            var result = await WalkAsync(parent, parentSeen, ct, depth + 1);
            if (result is null) return null;
            if (property.HasValue && result.Value.Property.HasValue && property != result.Value.Property) return null;
            if (organization.HasValue && result.Value.Organization.HasValue && organization != result.Value.Organization) return null;
            property ??= result.Value.Property; organization ??= result.Value.Organization;
        }
        return (property, organization);
    }
}
