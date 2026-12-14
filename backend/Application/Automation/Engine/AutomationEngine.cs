using System.Text.Json;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Automation.Documents;
using Dotnetdashboard.Application.Automation.Outbox;
using Dotnetdashboard.Application.Automation.Templates;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Dotnetdashboard.Domain.Crm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Automation.Engine;

public class AutomationEngine : IAutomationEngine
{
    private readonly ApplicationDbContext _db;
    private readonly ITemplateEngine _templateEngine;
    private readonly IDocumentService _documentService;
    private readonly IAutomationOutboxService _outbox;
    private readonly ILogger<AutomationEngine> _logger;
    private readonly Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? _realtimePublisher;
    private readonly HotelBookingCapabilityCodec? _bookingCapabilities;
    private readonly HotelDocumentCapabilityCodec? _documentCapabilities;

    public AutomationEngine(
        ApplicationDbContext db,
        ITemplateEngine templateEngine,
        IDocumentService documentService,
        IAutomationOutboxService outbox,
        ILogger<AutomationEngine> logger,
        Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher? realtimePublisher = null,
        HotelBookingCapabilityCodec? bookingCapabilities = null,
        HotelDocumentCapabilityCodec? documentCapabilities = null)
    {
        _db = db;
        _templateEngine = templateEngine;
        _documentService = documentService;
        _outbox = outbox;
        _logger = logger;
        _realtimePublisher = realtimePublisher;
        _bookingCapabilities = bookingCapabilities;
        _documentCapabilities = documentCapabilities;
    }

    public async Task<AutomationEvent> PublishAsync(
        string eventType,
        string entityName,
        string entityId,
        object? payload = null,
        int propertyId = 1,
        string actor = "System",
        bool dispatchImmediately = true)
    {
        var jsonPayload = payload != null ? JsonSerializer.Serialize(payload) : "{}";
        var evt = new AutomationEvent
        {
            PropertyId = propertyId,
            EventType = eventType,
            EntityName = entityName,
            EntityId = entityId,
            PayloadJson = jsonPayload,
            OccurredAt = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid().ToString("N"),
            EmittedBy = actor
        };

        _db.AutomationEvents.Add(evt);
        await _db.SaveChangesAsync();

        await DispatchRealtimeEventAsync(evt, payload);

        try
        {
            await ProcessEventRulesAsync(evt, payload, dispatchImmediately);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SharannOS Automation] Rule processing failed for Event {EventType} #{EventId}. Business transaction preserved.",
                eventType, evt.Id);
        }

        return evt;
    }

    private async Task ProcessEventRulesAsync(AutomationEvent evt, object? payloadObj, bool dispatchImmediately)
    {
        await EnsureDefaultRulesAsync(evt.PropertyId);

        var rules = await _db.AutomationRules
            .Where(r => r.PropertyId == evt.PropertyId && r.EventType == evt.EventType && r.IsActive)
            .ToListAsync();

        if (rules.Count == 0)
        {
            evt.IsProcessed = true;
            evt.ProcessedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return;
        }

        var payloadDict = ExtractPayloadDictionary(evt.PayloadJson, payloadObj);

        foreach (var rule in rules)
        {
            var idempotencyKey = $"{evt.EventType}:{rule.Id}:{evt.EntityId}";
            var existingExecution = await _db.AutomationExecutions
                .FirstOrDefaultAsync(e => e.IdempotencyKey == idempotencyKey);

            if (existingExecution != null)
            {
                _logger.LogInformation("[SharannOS Automation] Idempotent skip: Execution {IdempotencyKey} already recorded.", idempotencyKey);
                continue;
            }

            var execution = new AutomationExecution
            {
                PropertyId = evt.PropertyId,
                EventId = evt.Id,
                RuleId = rule.Id,
                IdempotencyKey = idempotencyKey,
                Status = DeliveryStatus.Processing,
                TriggeredAt = DateTime.UtcNow
            };
            _db.AutomationExecutions.Add(execution);
            await _db.SaveChangesAsync();

            // Document Generation if rule attaches a document
            DocumentArtifact? docArtifact = null;
            if (!string.IsNullOrWhiteSpace(rule.DocumentTypeToAttach) && int.TryParse(evt.EntityId, out var parsedEntityId))
            {
                try
                {
                    docArtifact = await GenerateDocumentForEventAsync(rule.DocumentTypeToAttach, parsedEntityId, evt.PropertyId);
                    if (docArtifact != null)
                    {
                        var token = docArtifact.DocumentType == DocumentTypes.BookingConfirmation
                            ? (_bookingCapabilities ?? throw new InvalidOperationException("Booking capability service is required.")).Issue(docArtifact)
                            : (_documentCapabilities ?? throw new InvalidOperationException("Document capability service is required.")).Issue(docArtifact);
                        payloadDict["DocumentSecureUrl"] = $"/Automation/ViewDocument?token={token}";
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[SharannOS Automation] Document generation error for {DocType} on Entity #{Id}", rule.DocumentTypeToAttach, parsedEntityId);
                }
            }

            // Render message content
            var rendered = _templateEngine.Render(rule.TemplateKey, payloadDict);

            var messagesToDispatch = new List<CommunicationMessage>();

            // Determine guest communication preferences if guest profile is available
            payloadDict.TryGetValue("Email", out var recipientEmail);
            payloadDict.TryGetValue("MobileNo", out var recipientPhone);
            payloadDict.TryGetValue("GuestName", out var guestName);

            // Channel: Email
            if (rule.EmailEnabled && !string.IsNullOrWhiteSpace(recipientEmail))
            {
                var emailMsg = new CommunicationMessage
                {
                    ExecutionId = execution.Id,
                    PropertyId = evt.PropertyId,
                    Channel = AutomationChannels.Email,
                    Recipient = recipientEmail,
                    RecipientName = guestName ?? "Guest",
                    Subject = rendered.Subject,
                    Body = rendered.HtmlBody,
                    Status = DeliveryStatus.Queued,
                    DocumentArtifactId = docArtifact?.Id,
                    CreatedAt = DateTime.UtcNow
                };
                _db.CommunicationMessages.Add(emailMsg);
                messagesToDispatch.Add(emailMsg);
            }

            // Channel: WhatsApp
            if (rule.WhatsAppEnabled && !string.IsNullOrWhiteSpace(recipientPhone))
            {
                var waMsg = new CommunicationMessage
                {
                    ExecutionId = execution.Id,
                    PropertyId = evt.PropertyId,
                    Channel = AutomationChannels.WhatsApp,
                    Recipient = recipientPhone,
                    RecipientName = guestName ?? "Guest",
                    Subject = rendered.Subject,
                    Body = rendered.WhatsAppText,
                    Status = DeliveryStatus.Queued,
                    DocumentArtifactId = docArtifact?.Id,
                    CreatedAt = DateTime.UtcNow
                };
                _db.CommunicationMessages.Add(waMsg);
                messagesToDispatch.Add(waMsg);
            }

            // Channel: InApp
            if (rule.InAppEnabled)
            {
                var inAppMsg = new CommunicationMessage
                {
                    ExecutionId = execution.Id,
                    PropertyId = evt.PropertyId,
                    Channel = AutomationChannels.InApp,
                    Recipient = "Staff/GuestPortal",
                    RecipientName = guestName ?? "Staff",
                    Subject = rendered.Subject,
                    Body = rendered.InAppText,
                    Status = DeliveryStatus.Queued,
                    DocumentArtifactId = docArtifact?.Id,
                    CreatedAt = DateTime.UtcNow
                };
                _db.CommunicationMessages.Add(inAppMsg);
                messagesToDispatch.Add(inAppMsg);
            }

            await _db.SaveChangesAsync();

            if (dispatchImmediately)
            {
                foreach (var msg in messagesToDispatch)
                {
                    await _outbox.DeliverMessageAsync(msg.Id);
                }
            }
        }

        evt.IsProcessed = true;
        evt.ProcessedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    private async Task<DocumentArtifact?> GenerateDocumentForEventAsync(string docType, int entityId, int? propertyId = null)
    {
        return docType switch
        {
            DocumentTypes.BookingConfirmation => await _documentService.GenerateBookingConfirmationAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.TaxInvoice => await _documentService.GenerateTaxInvoiceAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.PaymentReceipt => await _documentService.GeneratePaymentReceiptAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.FolioStatement => await _documentService.GenerateFolioStatementAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.SupplierProcurementRecord => await _documentService.GenerateSupplierProcurementRecordAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.FoodOrderReceipt => await _documentService.GenerateFoodOrderReceiptAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.LaundryBill => await _documentService.GenerateLaundryBillAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.TransportBill => await _documentService.GenerateTransportBillAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.RegistrationSummary => await _documentService.GenerateRegistrationSummaryAsync(entityId, authorizedPropertyId: propertyId),
            DocumentTypes.NightAuditSummary => await _documentService.GenerateNightAuditSummaryAsync(entityId, authorizedPropertyId: propertyId),
            _ => null
        };
    }

    private static Dictionary<string, string> ExtractPayloadDictionary(string json, object? obj)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "HotelName", "Sharann Luxury Palace & Resorts" }
        };

        if (obj is IDictionary<string, string> strDict)
        {
            foreach (var kvp in strDict) dict[kvp.Key] = kvp.Value;
            return dict;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.ToString();
            }
        }
        catch
        {
            // fallback
        }

        return dict;
    }

    public async Task<List<AutomationRule>> GetRulesAsync(int propertyId = 1)
    {
        await EnsureDefaultRulesAsync(propertyId);
        return await _db.AutomationRules
            .Where(r => r.PropertyId == propertyId)
            .OrderBy(r => r.Id)
            .ToListAsync();
    }

    public async Task<AutomationRule?> GetRuleByIdAsync(int ruleId)
    {
        return await _db.AutomationRules.FindAsync(ruleId);
    }

    public async Task<bool> UpdateRuleAsync(AutomationRule rule)
    {
        var existing = await _db.AutomationRules.FindAsync(rule.Id);
        if (existing == null) return false;

        existing.EmailEnabled = rule.EmailEnabled;
        existing.WhatsAppEnabled = rule.WhatsAppEnabled;
        existing.InAppEnabled = rule.InAppEnabled;
        existing.IsActive = rule.IsActive;
        existing.TemplateKey = rule.TemplateKey;
        existing.DocumentTypeToAttach = rule.DocumentTypeToAttach;
        existing.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return true;
    }

    public async Task EnsureDefaultRulesAsync(int propertyId = 1)
    {
        if (await _db.AutomationRules.AnyAsync(r => r.PropertyId == propertyId))
        {
            return;
        }

        var defaultRules = new List<AutomationRule>
        {
            new()
            {
                PropertyId = propertyId,
                Name = "Booking Confirmed",
                EventType = AutomationEventTypes.ReservationConfirmed,
                TemplateKey = "BookingConfirmed",
                DocumentTypeToAttach = DocumentTypes.BookingConfirmation,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Pre-Arrival Welcome",
                EventType = AutomationEventTypes.PreArrivalDue,
                TemplateKey = "PreArrivalReminder",
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Guest Check-In Welcome",
                EventType = AutomationEventTypes.GuestCheckedIn,
                TemplateKey = "GuestWelcome",
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Payment Receipt",
                EventType = AutomationEventTypes.PaymentReceived,
                TemplateKey = "PaymentReceipt",
                DocumentTypeToAttach = DocumentTypes.PaymentReceipt,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Tax Invoice Issued",
                EventType = AutomationEventTypes.InvoiceIssued,
                TemplateKey = "InvoiceIssued",
                DocumentTypeToAttach = DocumentTypes.TaxInvoice,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Departure & Thank You",
                EventType = AutomationEventTypes.CheckOutCompleted,
                TemplateKey = "CheckoutThankYou",
                DocumentTypeToAttach = DocumentTypes.TaxInvoice,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "In-Room Dining Confirmed",
                EventType = AutomationEventTypes.FoodOrderPlaced,
                TemplateKey = "FoodOrderConfirmed",
                DocumentTypeToAttach = DocumentTypes.FoodOrderReceipt,
                EmailEnabled = false,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "In-Room Dining Delivered",
                EventType = AutomationEventTypes.FoodOrderDelivered,
                TemplateKey = "FoodOrderDelivered",
                EmailEnabled = false,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Chauffeured Transfer Confirmed",
                EventType = AutomationEventTypes.TransportScheduled,
                TemplateKey = "TransportConfirmed",
                DocumentTypeToAttach = DocumentTypes.TransportBill,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            },
            new()
            {
                PropertyId = propertyId,
                Name = "Night Audit Summary (Staff)",
                EventType = AutomationEventTypes.NightAuditCompleted,
                TemplateKey = "NightAuditSummary",
                DocumentTypeToAttach = DocumentTypes.NightAuditSummary,
                EmailEnabled = true,
                WhatsAppEnabled = false,
                InAppEnabled = true,
                IsActive = true
            }
        };

        _db.AutomationRules.AddRange(defaultRules);
        await _db.SaveChangesAsync();
    }

    private async Task DispatchRealtimeEventAsync(AutomationEvent evt, object? payloadObj)
    {
        if (_realtimePublisher == null) return;

        try
        {
            var tenantId = await _db.HotelProperties.AsNoTracking()
                .Where(p => p.Id == evt.PropertyId)
                .Select(p => p.TenantId)
                .FirstOrDefaultAsync();

            string department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.All;
            string severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info;
            string title = evt.EventType;
            string message = $"{evt.EntityName} #{evt.EntityId} updated.";
            string? actionUrl = null;

            string? roomName = null;
            string? category = null;
            string? dept = null;

            if (payloadObj != null)
            {
                try
                {
                    using var doc = JsonDocument.Parse(evt.PayloadJson);
                    if (doc.RootElement.TryGetProperty("RoomNumber", out var rNum)) roomName = rNum.GetString();
                    else if (doc.RootElement.TryGetProperty("RoomName", out var rName)) roomName = rName.GetString();

                    if (doc.RootElement.TryGetProperty("Department", out var dProp)) dept = dProp.GetString();
                    if (doc.RootElement.TryGetProperty("Category", out var cProp)) category = cProp.GetString();
                }
                catch { }
            }

            switch (evt.EventType)
            {
                case AutomationEventTypes.CheckOutCompleted:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning;
                    title = "Room Turnover Required";
                    message = string.IsNullOrWhiteSpace(roomName)
                        ? $"Guest checked out. Turnover task created for Room #{evt.EntityId}."
                        : $"Guest checked out. Room {roomName} requires housekeeping turnover.";
                    actionUrl = "/Housekeeping";
                    break;

                case AutomationEventTypes.GuestCheckedIn:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success;
                    title = "Guest Checked In";
                    message = string.IsNullOrWhiteSpace(roomName)
                        ? $"Check-in completed for Stay #{evt.EntityId}."
                        : $"Check-in completed for Room {roomName}.";
                    actionUrl = "/GuestBookings";
                    break;

                case AutomationEventTypes.FoodOrderPlaced:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Kitchen;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info;
                    title = "New Dining Order";
                    message = $"Dining Order #{evt.EntityId} received in kitchen queue.";
                    actionUrl = "/FoodOrders/Kds";
                    break;

                case AutomationEventTypes.FoodOrderReady:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Fnb;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success;
                    title = "Dining Order Ready";
                    message = string.IsNullOrWhiteSpace(roomName)
                        ? $"Order #{evt.EntityId} is ready for delivery."
                        : $"Order #{evt.EntityId} for Room {roomName} is ready for delivery.";
                    actionUrl = "/FoodOrders";
                    break;

                case AutomationEventTypes.FoodOrderDelivered:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Fnb;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info;
                    title = "Dining Order Delivered";
                    message = $"Order #{evt.EntityId} has been successfully delivered.";
                    actionUrl = "/FoodOrders";
                    break;

                case AutomationEventTypes.ServiceRequestCreated:
                    department = MapDepartment(dept ?? category);
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning;
                    title = "Guest Service Request";
                    message = $"New {category ?? "service"} request for Room {roomName ?? evt.EntityId}.";
                    actionUrl = "/Housekeeping";
                    break;

                case AutomationEventTypes.ServiceRequestCompleted:
                    department = MapDepartment(dept ?? category);
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success;
                    title = "Service Request Completed";
                    message = $"{category ?? "Service"} request #{evt.EntityId} completed.";
                    break;

                case AutomationEventTypes.TransportScheduled:
                case AutomationEventTypes.DriverAssigned:
                case AutomationEventTypes.VehicleDispatched:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Transport;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info;
                    title = "Transport Update";
                    message = $"Transport #{evt.EntityId}: {evt.EventType}.";
                    break;

                case AutomationEventTypes.NightAuditCompleted:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Accounts;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success;
                    title = "Night Audit Completed";
                    message = $"Night audit finished for Property #{evt.PropertyId}.";
                    actionUrl = "/Finance";
                    break;

                case AutomationEventTypes.PaymentReceived:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Accounts;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Success;
                    title = "Payment Received";
                    message = $"Payment recorded for Stay/Folio #{evt.EntityId}.";
                    actionUrl = "/Finance";
                    break;

                case AutomationEventTypes.InvoiceIssued:
                    department = Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Accounts;
                    severity = Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Info;
                    title = "Invoice Issued";
                    message = $"Tax invoice generated for Folio #{evt.EntityId}.";
                    actionUrl = "/Finance";
                    break;
            }

            var realtimeEvent = new Dotnetdashboard.Domain.Realtime.HotelRealtimeEvent
            {
                EventId = evt.CorrelationId,
                TenantId = tenantId,
                PropertyId = evt.PropertyId,
                EventType = evt.EventType,
                Department = department,
                Severity = severity,
                Title = title,
                Message = message,
                EntityType = evt.EntityName,
                EntityId = evt.EntityId,
                OccurredAtUtc = evt.OccurredAt,
                ActionUrl = actionUrl,
                RequiresAttention = severity == Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Warning || severity == Dotnetdashboard.Domain.Realtime.RealtimeSeverities.Critical
            };

            await _realtimePublisher.PublishAsync(realtimeEvent);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[SharannOS Automation] Failed to dispatch realtime event for Event #{EventId}", evt.Id);
        }
    }

    private static string MapDepartment(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk;
        var lower = input.ToLowerInvariant();
        if (lower.Contains("housekeep") || lower.Contains("clean") || lower.Contains("amenit")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping;
        if (lower.Contains("engineer") || lower.Contains("maint")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Maintenance;
        if (lower.Contains("food") || lower.Contains("dining") || lower.Contains("ird") || lower.Contains("roomservice")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Fnb;
        if (lower.Contains("kitchen")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Kitchen;
        if (lower.Contains("transport") || lower.Contains("airport") || lower.Contains("cab")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Transport;
        if (lower.Contains("laund")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Housekeeping;
        if (lower.Contains("concierge") || lower.Contains("valet") || lower.Contains("luggage")) return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.Concierge;
        return Dotnetdashboard.Domain.Realtime.RealtimeDepartments.FrontDesk;
    }
}
