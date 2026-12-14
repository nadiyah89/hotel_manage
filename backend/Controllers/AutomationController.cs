using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Domain.Security;
using System.Text.RegularExpressions;
using Dotnetdashboard.Application.Automation.Documents;
using Dotnetdashboard.Application.Automation.Email;
using Dotnetdashboard.Application.Automation.Engine;
using Dotnetdashboard.Application.Automation.Outbox;
using Dotnetdashboard.Application.Automation.Templates;
using Dotnetdashboard.Application.Automation.WhatsApp;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Automation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dotnetdashboard.Controllers;

[Authorize(Roles = "Admin,Manager,ClientAdmin,SharannOSSuperAdmin,OrganizationAdmin,HotelManager")]
public class AutomationController : Controller
{
    private readonly ApplicationDbContext _db;
    private readonly IAutomationEngine _engine;
    private readonly IAutomationOutboxService _outbox;
    private readonly ITemplateEngine _templates;
    private readonly IDocumentService _documents;
    private readonly IHotelEmailSender _emailSender;
    private readonly IWhatsAppSender _whatsAppSender;
    private readonly ILogger<AutomationController> _logger;
    private readonly ITenantContext? _tenantContext;

    public AutomationController(
        ApplicationDbContext db,
        IAutomationEngine engine,
        IAutomationOutboxService outbox,
        ITemplateEngine templates,
        IDocumentService documents,
        IHotelEmailSender emailSender,
        IWhatsAppSender whatsAppSender,
        ILogger<AutomationController> logger,
        ITenantContext? tenantContext = null)
    {
        _db = db;
        _engine = engine;
        _outbox = outbox;
        _templates = templates;
        _documents = documents;
        _emailSender = emailSender;
        _whatsAppSender = whatsAppSender;
        _logger = logger;
        _tenantContext = tenantContext;
    }

    private async Task<int> GetCurrentPropertyIdAsync()
    {
        if (_tenantContext == null) throw new HotelScopeUnavailableException();
        var current = await _tenantContext.GetCurrentAsync();
        return current.PropertyId;
    }

    private async Task<bool> CanAccessPropertyAsync(int propertyId)
    {
        if (_tenantContext == null) return false;
        return await _tenantContext.CanAccessPropertyAsync(propertyId);
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Index(string? channel, string? status, int page = 1)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var metrics = await _outbox.GetMetricsAsync(currentPropertyId);

        var query = _db.CommunicationMessages
            .Where(m => m.PropertyId == currentPropertyId)
            .Include(m => m.DocumentArtifact)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(channel))
        {
            query = query.Where(m => m.Channel == channel);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(m => m.Status == status);
        }

        var total = await query.CountAsync();
        var pageSize = 20;
        var messages = await query
            .OrderByDescending(m => m.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        ViewBag.Metrics = metrics;
        ViewBag.SelectedChannel = channel;
        ViewBag.SelectedStatus = status;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(total / (double)pageSize);

        return View(messages);
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Rules()
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var rules = _engine != null
            ? await _engine.GetRulesAsync(currentPropertyId)
            : await _db.AutomationRules.Where(r => r.PropertyId == currentPropertyId).ToListAsync();
        return View(rules);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ToggleRule(int ruleId, string field, bool value)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var rule = _engine != null
            ? await _engine.GetRuleByIdAsync(ruleId)
            : await _db.AutomationRules.FindAsync(ruleId);
        if (rule == null) return NotFound();

        if (rule.PropertyId != currentPropertyId || !await CanAccessPropertyAsync(rule.PropertyId))
        {
            return NotFound();
        }

        switch (field.ToLowerInvariant())
        {
            case "email":
                rule.EmailEnabled = value;
                break;
            case "whatsapp":
                rule.WhatsAppEnabled = value;
                break;
            case "inapp":
                rule.InAppEnabled = value;
                break;
            case "active":
                rule.IsActive = value;
                break;
            default:
                return Json(new { success = false, message = "Invalid field." });
        }

        if (_engine != null)
        {
            await _engine.UpdateRuleAsync(rule);
        }
        else
        {
            await _db.SaveChangesAsync();
        }
        return Json(new { success = true });
    }

    [HttpGet]
    public IActionResult Templates()
    {
        var list = _templates.GetAllTemplates();
        return View(list);
    }

    [HttpGet]
    public IActionResult PreviewTemplate(string key, string channel = "Email")
    {
        var rendered = _templates.Preview(key);
        var tpl = _templates.GetTemplate(key);

        return Json(new
        {
            key,
            name = tpl?.Name ?? key,
            channel,
            subject = rendered.Subject,
            html = rendered.HtmlBody,
            text = channel == "WhatsApp" ? rendered.WhatsAppText : rendered.PlainTextBody,
            inApp = rendered.InAppText
        });
    }

    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.DocumentsStaffRead, HotelEndpointTarget.CurrentProperty)]
    public async Task<IActionResult> Documents(string? query, string? docType, int? stayId, int page = 1)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var docs = await _documents.SearchDocumentsAsync(query, docType, stayId, page, pageSize: 25, propertyId: currentPropertyId);
        ViewBag.Query = query;
        ViewBag.DocType = docType;
        ViewBag.StayId = stayId;
        ViewBag.Page = page;
        return View(docs);
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ExecutionTimeline(int id, string? format = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var execution = await _db.AutomationExecutions
            .AsNoTracking()
            .Include(e => e.Event)
            .Include(e => e.Rule)
            .Include(e => e.Messages)
                .ThenInclude(m => m.Attempts)
            .Include(e => e.Messages)
                .ThenInclude(m => m.DocumentArtifact)
            .FirstOrDefaultAsync(e => e.Id == id && e.PropertyId == currentPropertyId);

        if (execution == null)
        {
            return NotFound();
        }

        if (!string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            return View(execution);

        var messages = execution.Messages
            .OrderBy(m => m.CreatedAt)
            .Select(m => new
            {
                m.Id,
                m.Channel,
                Recipient = MaskRecipient(m.Recipient),
                m.RecipientName,
                m.Subject,
                m.Status,
                m.RetryCount,
                m.MaxRetries,
                m.CreatedAt,
                m.SentAt,
                m.NextAttemptAt,
                ProviderResponse = SafeProviderResponse(m.ProviderResponse),
                Document = m.DocumentArtifact == null ? null : new
                {
                    m.DocumentArtifact.Id,
                    m.DocumentArtifact.DocumentType,
                    m.DocumentArtifact.DocumentNumber,
                    m.DocumentArtifact.Title,
                    m.DocumentArtifact.GeneratedAt
                },
                Attempts = m.Attempts
                    .OrderBy(a => a.AttemptNumber)
                    .Select(a => new
                    {
                        a.AttemptNumber,
                        a.AttemptedAt,
                        a.Status,
                        ProviderResponse = SafeProviderResponse(a.ProviderResponse),
                        ErrorCategory = ClassifyDeliveryError(a.ErrorMessage),
                        a.DurationMs
                    })
            });

        return Json(new
        {
            execution.Id,
            execution.PropertyId,
            execution.Status,
            execution.TriggeredAt,
            execution.CompletedAt,
            ErrorCategory = ClassifyDeliveryError(execution.ErrorMessage),
            Rule = execution.Rule == null ? null : new
            {
                execution.Rule.Id,
                execution.Rule.Name,
                execution.Rule.EventType,
                execution.Rule.EmailEnabled,
                execution.Rule.WhatsAppEnabled,
                execution.Rule.InAppEnabled,
                execution.Rule.DocumentTypeToAttach,
                execution.Rule.IsActive
            },
            Event = execution.Event == null ? null : new
            {
                execution.Event.Id,
                execution.Event.EventType,
                execution.Event.EntityName,
                execution.Event.EntityId,
                execution.Event.OccurredAt,
                execution.Event.EmittedBy,
                execution.Event.IsProcessed,
                execution.Event.ProcessedAt,
                BusinessContext = BuildBusinessContext(execution.Event)
            },
            Messages = messages
        });
    }

    [HttpGet]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> MessageDetails(int id, string? format = null)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var message = await _db.CommunicationMessages
            .AsNoTracking()
            .Include(m => m.Attempts)
            .Include(m => m.DocumentArtifact)
            .Include(m => m.Execution)
                .ThenInclude(e => e!.Event)
            .FirstOrDefaultAsync(m => m.Id == id && m.PropertyId == currentPropertyId);

        if (message == null)
        {
            return NotFound();
        }

        if (!string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            return View(message);

        return Json(new
        {
            message.Id,
            message.PropertyId,
            message.Channel,
            Recipient = MaskRecipient(message.Recipient),
            message.RecipientName,
            message.Subject,
            message.Status,
            message.RetryCount,
            message.MaxRetries,
            message.CreatedAt,
            message.SentAt,
            message.NextAttemptAt,
            ProviderMessageId = string.IsNullOrWhiteSpace(message.ProviderMessageId) ? null : "***",
            ProviderResponse = SafeProviderResponse(message.ProviderResponse),
            Document = message.DocumentArtifact == null ? null : new
            {
                message.DocumentArtifact.Id,
                message.DocumentArtifact.DocumentType,
                message.DocumentArtifact.DocumentNumber,
                message.DocumentArtifact.Title
            },
            Execution = message.Execution == null ? null : new
            {
                message.Execution.Id,
                message.Execution.Status,
                message.Execution.TriggeredAt,
                EventType = message.Execution.Event?.EventType,
                EntityName = message.Execution.Event?.EntityName,
                EntityId = message.Execution.Event?.EntityId
            },
            Attempts = message.Attempts
                .OrderBy(a => a.AttemptNumber)
                .Select(a => new
                {
                    a.AttemptNumber,
                    a.AttemptedAt,
                    a.Status,
                    ProviderResponse = SafeProviderResponse(a.ProviderResponse),
                    ErrorCategory = ClassifyDeliveryError(a.ErrorMessage),
                    a.DurationMs
                })
        });
    }

    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.DocumentsStaffRead, HotelEndpointTarget.Document, "id")]
    public async Task<IActionResult> DocumentDetails(int id)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        try
        {
            var doc = await _documents.GetByIdAsync(id, currentPropertyId);
            if (doc == null) return NotFound();
            return View(doc);
        }
        catch (UnauthorizedAccessException)
        {
            return NotFound();
        }
    }

    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.DocumentsStaffRead, HotelEndpointTarget.Document, "id")]
    public async Task<IActionResult> DocumentPreview(int id)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        try
        {
            var doc = await _documents.GetByIdAsync(id, currentPropertyId);
            if (doc == null) return NotFound();
            return Content(DocumentHtmlPresenter.Prepare(doc.HtmlContent), "text/html");
        }
        catch (UnauthorizedAccessException)
        {
            return NotFound();
        }
    }

    [HttpGet]
    [HotelScopedEndpoint(HotelPermissions.DocumentsStaffRead, HotelEndpointTarget.Document, "id")]
    public async Task<IActionResult> DownloadDocument(int id)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        try
        {
            var doc = await _documents.GetByIdAsync(id, currentPropertyId);
            if (doc == null) return NotFound();

            var html = DocumentHtmlPresenter.Prepare(doc.HtmlContent);
            return File(System.Text.Encoding.UTF8.GetBytes(html), "text/html", Path.ChangeExtension(doc.FileName, ".html"));
        }
        catch (UnauthorizedAccessException)
        {
            return NotFound();
        }
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> ViewDocument(string token, bool download = false)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096) return NotFound("Invalid document token.");

        var capabilities = HttpContext.RequestServices.GetRequiredService<HotelBookingCapabilityCodec>();
        var documents = HttpContext.RequestServices.GetRequiredService<HotelDocumentCapabilityCodec>();
        var documentId = capabilities.ReadDocumentId(token) ?? documents.ReadDocumentId(token);
        var doc = documentId.HasValue ? await _documents.GetByIdAsync(documentId.Value) : await _documents.GetBySecureTokenAsync(token);
        if (doc == null || doc.IsVoided) return NotFound("Document not found or access expired.");
        if (doc.DocumentType == DocumentTypes.BookingConfirmation)
        {
            if (!capabilities.IsBookingDocument(doc, out var bookingId) ||
                !(capabilities.Allows(token, doc, bookingId) || capabilities.AllowsLegacy(token, doc)) ||
                !await _db.GuestBookings.AsNoTracking().AnyAsync(b => b.Id == bookingId && b.PropertyId == doc.PropertyId))
                return NotFound("Document not found or access expired.");
        }
        else if (!documents.Allows(token, doc)) return NotFound("Document not found or access expired.");
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";

        if (download)
        {
            var html = DocumentHtmlPresenter.Prepare(doc.HtmlContent);
            return File(System.Text.Encoding.UTF8.GetBytes(html), "text/html", Path.ChangeExtension(doc.FileName, ".html"));
        }

        return Content(DocumentHtmlPresenter.Prepare(doc.HtmlContent), "text/html");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> ReissueDocumentAccess(int id)
    {
        var property = await GetCurrentPropertyIdAsync();
        var doc = await _db.DocumentArtifacts.SingleOrDefaultAsync(d => d.Id == id && d.PropertyId == property);
        if (doc == null || doc.IsVoided || doc.DocumentType == DocumentTypes.BookingConfirmation) return NotFound();
        var codec = HttpContext.RequestServices.GetRequiredService<HotelDocumentCapabilityCodec>();
        if (!codec.IsConfigured(doc.DocumentType)) return StatusCode(503, "Document access expiry is not configured.");
        var token = codec.Reissue(doc);
        await _db.SaveChangesAsync();
        return Json(new { url = Url.Action(nameof(ViewDocument), new { token }) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> RevokeDocumentAccess(int id)
    {
        var property = await GetCurrentPropertyIdAsync();
        var doc = await _db.DocumentArtifacts.SingleOrDefaultAsync(d => d.Id == id && d.PropertyId == property);
        if (doc == null || doc.DocumentType == DocumentTypes.BookingConfirmation) return NotFound();
        HotelDocumentCapabilityCodec.Revoke(doc);
        await _db.SaveChangesAsync();
        return Json(new { success = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> Resend(int messageId)
    {
        var currentPropertyId = await GetCurrentPropertyIdAsync();
        var actor = User.Identity?.Name ?? "Staff";
        try
        {
            var success = await _outbox.ResendMessageAsync(messageId, actor, authorizedPropertyId: currentPropertyId);
            if (success)
            {
                TempData["SuccessMessage"] = $"Message #{messageId} re-dispatched successfully.";
            }
            else
            {
                TempData["ErrorMessage"] = $"Message #{messageId} could not be resent. Only failed messages can be replayed.";
            }
        }
        catch (UnauthorizedAccessException)
        {
            TempData["ErrorMessage"] = $"Access denied: Message #{messageId} belongs to another property.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HotelRemainingAuthorization]
    public async Task<IActionResult> TestSend(string channel, string recipient)
    {
        if (string.IsNullOrWhiteSpace(recipient))
        {
            return Json(new { success = false, message = "Recipient address/phone is required." });
        }

        if (channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
        {
            var req = new EmailSendRequest
            {
                To = recipient.Trim(),
                Subject = "[TEST MESSAGE] SharannOS Automation Test Communication",
                HtmlBody = "<p>This is a <strong>TEST MESSAGE</strong> dispatched from SharannOS Automation Center to verify email delivery.</p>"
            };
            var res = await _emailSender.SendEmailAsync(req);
            return Json(new { success = res.Success, message = res.ProviderResponse ?? res.ErrorMessage });
        }
        else if (channel.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            var req = new WhatsAppMessageRequest
            {
                RecipientPhone = recipient.Trim(),
                MessageText = "[TEST MESSAGE] SharannOS Automation Test Communication via WhatsApp."
            };
            var res = await _whatsAppSender.SendMessageAsync(req);
            return Json(new { success = res.Success, message = res.ProviderResponse ?? res.ErrorMessage });
        }

        return Json(new { success = false, message = "Unsupported test channel." });
    }

    public static string MaskRecipient(string? recipient)
    {
        if (string.IsNullOrWhiteSpace(recipient)) return string.Empty;
        if (recipient.Contains('@'))
        {
            var parts = recipient.Split('@');
            var name = parts[0];
            var maskedName = name.Length > 2 ? $"{name[0]}****{name[^1]}" : "****";
            return $"{maskedName}@{parts[1]}";
        }

        var digits = new string(recipient.Where(char.IsDigit).ToArray());
        if (digits.Length >= 6)
        {
            return $"{digits[..2]}****{digits[^4..]}";
        }
        return "****";
    }

    public static string? SafeProviderResponse(string? response)
    {
        if (string.IsNullOrWhiteSpace(response)) return response;

        var safe = Regex.Replace(response, @"(?i)(token|secret|password|authorization|apikey|api_key|access_token)\s*[:=]\s*[^,\s;]+", "$1=***");
        return safe.Length <= 280 ? safe : safe[..280] + "...";
    }

    private static string ClassifyDeliveryError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return string.Empty;
        var lower = error.ToLowerInvariant();
        if (lower.Contains("not configured") || lower.Contains("unconfigured")) return "ProviderNotConfigured";
        if (lower.Contains("timeout") || lower.Contains("network") || lower.Contains("temporar")) return "TransientProviderFailure";
        if (lower.Contains("recipient") || lower.Contains("address") || lower.Contains("phone")) return "RecipientValidation";
        return "ProviderFailure";
    }

    private static object BuildBusinessContext(AutomationEvent evt)
    {
        return new
        {
            evt.EventType,
            evt.EntityName,
            evt.EntityId,
            evt.CorrelationId,
            PayloadSummary = SummarizePayload(evt.PayloadJson)
        };
    }

    private static IReadOnlyDictionary<string, string> SummarizePayload(string? payloadJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(payloadJson)) return result;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payloadJson);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (IsSensitivePayloadKey(prop.Name)) continue;
                var value = prop.Value.ToString();
                result[prop.Name] = value.Length <= 120 ? value : value[..120] + "...";
            }
        }
        catch
        {
            result["Payload"] = "Unavailable";
        }

        return result;
    }

    private static bool IsSensitivePayloadKey(string key)
    {
        var lower = key.ToLowerInvariant();
        return lower.Contains("token") ||
               lower.Contains("secret") ||
               lower.Contains("password") ||
               lower.Contains("qr") ||
               lower.Contains("government") ||
               lower.Contains("identity") ||
               lower.Contains("passport") ||
               lower.Contains("aadhaar") ||
               lower.Contains("card");
    }
}
