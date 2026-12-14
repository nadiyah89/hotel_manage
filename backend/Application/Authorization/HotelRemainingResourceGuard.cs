using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Dotnetdashboard.Application.Authorization;

/// <summary>Reconciles bound resource keys against stored parents before action code or uploads.</summary>
public sealed class HotelRemainingResourceGuard(IHotelEndpointScopeResolver resolver, HotelOwnedResources owned)
{
    public async Task<HotelAuthorizationScope?> ResolveAsync(ActionExecutingContext context, HotelRemainingPlan plan)
    {
        var action = (ControllerActionDescriptor)context.ActionDescriptor;
        object? Value(string path) => HotelScopedEndpointAttribute.BoundValue(context, path);
        var ct = context.HttpContext.RequestAborted;
        var primaryId = plan.Argument == null ? null : Value(plan.Argument);
        var scope = await resolver.ResolveAsync(HotelEndpointTarget.CurrentProperty, null, context);
        if (scope is null) return null;
        if (plan.RequestedProperty)
        {
            var id = Value("propertyId") ?? (action.ControllerName switch {
                "ServiceCatalog" => Value("input.PropertyId"),
                "PropertyBookingEnhancements" => Value("model.PropertyId"),
                "Profile" when action.ActionName == "UpdateModules" => Value("model.PropertyId"), _ => null });
            if (id is int propertyId && propertyId > 0)
                scope = await resolver.ResolveAsync(HotelEndpointTarget.Property, propertyId, context);
        }
        // Portfolio review intentionally operates on an actual task's property rather than the currently selected hotel.
        if ((action.ControllerName == "Dashboard" || action.ControllerName == "Accounts" && action.ActionName == "GetPurchaseItems") &&
            plan.Resource != null && primaryId != null)
        {
            var property = await owned.PropertyAsync(new(plan.Resource, primaryId), ct);
            scope = property.HasValue ? await resolver.ResolveAsync(HotelEndpointTarget.Property, property.Value, context) : null;
        }
        if (scope is null) return null;
        var references = new List<HotelResourceRef>();
        void Add(string kind, object? id)
        {
            if (id is int number && number > 0) references.Add(new(kind, number));
            else if (id is string key && !string.IsNullOrWhiteSpace(key)) references.Add(new(kind, key));
        }
        if (plan.Resource != null)
        {
            if (primaryId is null || primaryId is int n && n <= 0 || primaryId is string text && string.IsNullOrWhiteSpace(text)) return null;
            Add(plan.Resource, primaryId);
        }
        // Explicit field-to-entity mapping: never take a submitted PropertyId as ownership evidence.
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["RoomId"] = "Room", ["CheckInId"] = "CheckIn", ["StayId"] = "CheckIn", ["GuestProfileId"] = "GuestProfile",
            ["VenueId"] = "DiningVenue", ["MenuId"] = "DiningMenu", ["CategoryId"] = "MenuCategory",
            ["DefaultBreakfastVenueId"] = "DiningVenue", ["TherapistId"] = "SpaTherapist", ["TreatmentRoomId"] = "SpaTreatmentRoom",
            ["GuestServiceRequestId"] = "GuestServiceRequest", ["EnhancementSnapshotId"] = "BookingEnhancementSnapshot"
        };
        foreach (var pair in context.ActionArguments)
        {
            var key = pair.Key.Length > 0 ? char.ToUpperInvariant(pair.Key[0]) + pair.Key[1..] : pair.Key;
            if (fields.TryGetValue(key, out var kind)) Add(kind, pair.Value);
            if (pair.Value == null || pair.Value is string || pair.Value.GetType().IsValueType) continue;
            foreach (var field in fields)
                Add(field.Value, pair.Value.GetType().GetProperty(field.Key)?.GetValue(pair.Value));
        }
        if (action.ControllerName == "FoodMenu")
        {
            var model = Value("model") ?? Value("dto");
            if (model != null)
            {
                var id = model.GetType().GetProperty("Id")?.GetValue(model);
                var kind = action.ActionName switch { "SaveDish" => "FoodItem", "SaveVenue" => "DiningVenue", "SaveMenu" => "DiningMenu", "SaveCategory" => "MenuCategory", "SaveVenueSchedule" => "VenueOperatingSchedule", _ => null };
                if (kind != null && id is int existingId && existingId > 0 &&
                    !await owned.ValidateAsync([new(kind, existingId)], scope, ct)) return null;
            }
            // Distinct category IDs in a reorder are siblings, validated individually plus explicit menu identity below.
            if (Value("categoryIds") is IEnumerable<int> categories)
                foreach (var id in categories)
                    if (!await owned.ValidateAsync([new("MenuCategory", id), new("DiningMenu", Value("menuId")!)], scope, ct)) return null;
        }
        var ownKind = action.ControllerName switch {
            "ServiceCatalog" when action.ActionName == "Update" => "PropertyServiceCatalogItem",
            "PropertyBookingEnhancements" when action.ActionName == "Save" => "PropertyBookingEnhancement",
            "Laundry" when action.ActionName == "SaveItem" => "PropertyLaundryItem",
            "Spa" when action.ActionName == "SaveTreatment" => "SpaServiceItem", _ => null };
        if (ownKind != null) Add(ownKind, Value("model.Id") ?? Value("item.Id") ?? Value("input.Id"));
        if (action.ControllerName == "ServiceCatalog" && action.ActionName == "ToggleEnable") Add("PropertyServiceCatalogItem", Value("input.ItemId"));
        if (action.ControllerName == "PropertyBookingEnhancements" && action.ActionName is "Edit" or "Toggle") Add("PropertyBookingEnhancement", Value("id"));
        if (action.ControllerName == "Transport" && action.ActionName is "AssignDriver" or "CancelTransport") Add("TransportBooking", Value("input.BookingId"));
        if (action.ControllerName == "Spa" && action.ActionName == "Book") Add("SpaServiceItem", Value("input.ServiceItemId"));
        return await owned.ValidateAsync(references, scope, ct) ? scope : null;
    }
}
