using Dotnetdashboard.Application.GuestRequests;
using Dotnetdashboard.Domain.Operations;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoGuestRequest(string Id, string BookingId, string Customer, string PropertyId,
    string Description, string Status, string[] History,
    string Category = GuestRequestCategory.Other, string Department = "FrontDesk",
    string Priority = "Normal", string AssignedTo = "", string ResolutionDetails = "",
    DateTimeOffset? CreatedAt = null, DateTimeOffset? DueAt = null,
    DateTimeOffset? AcknowledgedAt = null, DateTimeOffset? StartedAt = null,
    DateTimeOffset? CompletedAt = null, int EscalationLevel = 0)
{
    public string Label => "DEMO GUEST REQUEST — PROCESS MEMORY ONLY";
}

public sealed partial class DemoWorkspace
{
    private readonly Dictionary<string, DemoGuestRequest> guestRequests = new(StringComparer.Ordinal);

    public DemoGuestRequest PlaceGuestRequest(string customer, string bookingId, string description,
        string category = GuestRequestCategory.Other)
    {
        lock (gate)
        {
            var booking = Owned(customer, bookingId);
            if (booking.Status != "Checked in") throw new DemoFault(409, "stay", "A Demo guest request requires an in-house stay.");
            if (string.IsNullOrWhiteSpace(description) || description.Length > 200)
                throw new DemoFault(400, "request", "Describe the fictional request in 1–200 characters.");
            if (!GuestRequestCategory.All.Contains(category))
                throw new DemoFault(400, "category", "Choose an existing guest request category.");
            var request = new DemoGuestRequest(Id(), bookingId, customer, booking.Stay.PropertyId,
                description.Trim(), "Open", ["Demo request placed"], category,
                GuestRequestService.MapCategoryToDepartment(category), CreatedAt: Now,
                DueAt: Now.AddMinutes(new GuestRequestSlaOptions().GetTargetMinutes(category, "Normal")));
            guestRequests.Add(request.Id, request);
            return request;
        }
    }

    public DemoGuestRequest[] CustomerGuestRequests(string customer)
    {
        lock (gate) return guestRequests.Values.Where(x => x.Customer == customer).Select(CopyRequest).ToArray();
    }

    public DemoGuestRequest[] StaffGuestRequests(string property)
    {
        lock (gate) return guestRequests.Values.Where(x => x.PropertyId == property).Select(CopyRequest).ToArray();
    }

    public DemoGuestRequest CreateStaffGuestRequest(string property, string bookingId, string category,
        string priority, string description)
    {
        lock (gate)
        {
            var booking = Find(bookingId);
            if (booking.Stay.PropertyId != property) throw new DemoFault(404, "booking", "Demo stay not found in this property.");
            if (priority is not ("Normal" or "Low" or "High" or "Urgent"))
                throw new DemoFault(400, "priority", "Choose a supported guest request priority.");
            var request = PlaceGuestRequest(booking.Customer, bookingId, description, category);
            request = request with { Priority = priority,
                DueAt = Now.AddMinutes(new GuestRequestSlaOptions().GetTargetMinutes(category, priority)) };
            guestRequests[request.Id] = request;
            return CopyRequest(request);
        }
    }

    public DemoGuestRequest StaffGuestRequestOperation(string property, string id, string action, string? value = null)
    {
        lock (gate)
        {
            if (!guestRequests.TryGetValue(id, out var request) || request.PropertyId != property)
                throw new DemoFault(404, "request", "Demo guest request not found in this property.");
            if (request.Status is "Completed" or "Cancelled")
                throw new DemoFault(409, "request", "This Demo request is already closed.");
            var detail = value?.Trim() ?? "";
            if (detail.Length > 200) throw new DemoFault(400, "request", "Demo request detail exceeds 200 characters.");
            request = action switch
            {
                "acknowledge" when request.Status is "Open" or "New" => request with
                { Status = "Acknowledged", AcknowledgedAt = Now },
                "assign" when detail.Length > 0 => request with { Status = "Assigned", AssignedTo = detail },
                "start" when request.Status is "Open" or "New" or "Acknowledged" or "Assigned" or "Escalated" =>
                    request with { Status = "InProgress", StartedAt = Now },
                "complete" when detail.Length > 0 => request with
                { Status = "Completed", ResolutionDetails = detail, CompletedAt = Now },
                "cancel" when detail.Length > 0 => request with { Status = "Cancelled", ResolutionDetails = detail },
                "escalate" when detail.Length > 0 => request with
                { Status = "Escalated", EscalationLevel = request.EscalationLevel + 1 },
                _ => throw new DemoFault(409, "request", "Invalid Demo request transition or missing detail.")
            };
            request = request with { History = [.. request.History, "Demo guest services: " + action +
                (detail.Length == 0 ? "" : " — " + detail)] };
            guestRequests[id] = request;
            return CopyRequest(request);
        }
    }

    public DemoGuestRequest ReassignGuestRequest(string property, string id, string department, string reason)
    {
        lock (gate)
        {
            if (!guestRequests.TryGetValue(id, out var request) || request.PropertyId != property)
                throw new DemoFault(404, "request", "Demo guest request not found in this property.");
            if (request.Status is "Completed" or "Cancelled") throw new DemoFault(409, "request", "Closed request cannot be handed off.");
            if (department is not ("Housekeeping" or "Engineering" or "InRoomDining" or "Laundry" or
                "BellDesk" or "Concierge" or "FrontDesk") || string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
                throw new DemoFault(400, "handoff", "Choose an existing department and explain the handoff.");
            request = request with { Department = department, Status = "New", AssignedTo = "",
                History = [.. request.History, "Demo handoff to " + department + ": " + reason.Trim()] };
            guestRequests[id] = request;
            return CopyRequest(request);
        }
    }

    public DemoGuestRequest AdvanceGuestRequest(string property, string id, string status)
    {
        lock (gate)
        {
            if (!guestRequests.TryGetValue(id, out var request) || request.PropertyId != property)
                throw new DemoFault(404, "request", "Demo guest request not found in this property.");
            if (status == request.Status) return CopyRequest(request);
            var expected = request.Status switch { "Open" => "In progress", "In progress" => "Completed", _ => "" };
            if (status != expected) throw new DemoFault(409, "request", "Use the next Demo request step.");
            request = request with { Status = status, History = [.. request.History, "Demo guest services: " + status] };
            guestRequests[id] = request;
            return CopyRequest(request);
        }
    }

    private static DemoGuestRequest CopyRequest(DemoGuestRequest request) => request with { History = request.History.ToArray() };
}
