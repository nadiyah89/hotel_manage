using System.Text.Json;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Operations;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Audit;

/// <summary>
/// Authoritative audit service for SharannOS.
/// Captures all financial mutations, state transitions, operational handoffs, and ledger events.
/// Never logs credentials, secrets, or card PANs.
/// </summary>
public class HotelAuditService(ApplicationDbContext db, ILogger<HotelAuditService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "secret",
        "cardnumber",
        "cvv",
        "token",
        "auth",
        "authorization",
        "pan",
        "pin",
        "credential",
        "credentials"
    };

    public async Task LogAsync(
        string entityName,
        string entityId,
        string action,
        string actor,
        object? details = null,
        string? ipAddress = null,
        string channel = AuditChannel.WebAdmin)
    {
        try
        {
            var detailsJson = SanitizeDetails(details);
            var auditEntry = new HotelAuditLog
            {
                EntityName = entityName,
                EntityId = entityId,
                Action = action,
                Actor = string.IsNullOrWhiteSpace(actor) ? "System" : actor,
                Timestamp = DateTime.UtcNow,
                DetailsJson = detailsJson,
                IpAddress = ipAddress,
                Channel = channel
            };

            db.HotelAuditLogs.Add(auditEntry);
            await db.SaveChangesAsync();

            logger.LogInformation("[SharannOS Audit] {EntityName}:{EntityId} - Action '{Action}' by '{Actor}'.",
                entityName, entityId, action, actor);
        }
        catch (Exception ex)
        {
            // Do not fail the business transaction if audit append fails, but log error
            logger.LogError(ex, "[SharannOS Audit Error] Failed to persist audit log for {EntityName}:{EntityId}.",
                entityName, entityId);
        }
    }

    private static string SanitizeDetails(object? details)
    {
        if (details == null) return "{}";

        try
        {
            var jsonElement = JsonSerializer.SerializeToElement(details, JsonOptions);
            var sanitizedElement = SanitizeElement(jsonElement);
            return JsonSerializer.Serialize(sanitizedElement, JsonOptions);
        }
        catch
        {
            return "{}";
        }
    }

    private static object? SanitizeElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var dict = new Dictionary<string, object?>();
                foreach (var prop in element.EnumerateObject())
                {
                    if (SensitiveKeys.Contains(prop.Name) ||
                        prop.Name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                        prop.Name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                        prop.Name.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                        prop.Name.Contains("card", StringComparison.OrdinalIgnoreCase) ||
                        prop.Name.Contains("cvv", StringComparison.OrdinalIgnoreCase))
                    {
                        dict[prop.Name] = "[REDACTED]";
                    }
                    else
                    {
                        dict[prop.Name] = SanitizeElement(prop.Value);
                    }
                }
                return dict;

            case JsonValueKind.Array:
                var list = new List<object?>();
                foreach (var item in element.EnumerateArray())
                {
                    list.Add(SanitizeElement(item));
                }
                return list;

            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var l)) return l;
                if (element.TryGetDecimal(out var d)) return d;
                return element.GetDouble();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Null:
            default:
                return null;
        }
    }
}
