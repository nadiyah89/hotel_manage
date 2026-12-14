namespace Dotnetdashboard.Application.Automation.Templates;

public class AutomationTemplateDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Reservations";
    public string EmailSubjectTemplate { get; set; } = string.Empty;
    public string EmailBodyTemplate { get; set; } = string.Empty;
    public string WhatsAppTemplate { get; set; } = string.Empty;
    public string InAppTemplate { get; set; } = string.Empty;
    public string? DefaultDocumentType { get; set; }
    public List<string> SupportedVariables { get; set; } = new();
}

public class RenderedMessage
{
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public string PlainTextBody { get; set; } = string.Empty;
    public string WhatsAppText { get; set; } = string.Empty;
    public string InAppText { get; set; } = string.Empty;
}

public interface ITemplateEngine
{
    IReadOnlyList<AutomationTemplateDefinition> GetAllTemplates();
    AutomationTemplateDefinition? GetTemplate(string key);
    RenderedMessage Render(string templateKey, IDictionary<string, string> variables);
    RenderedMessage Preview(string templateKey, IDictionary<string, string>? sampleOverrides = null);
}
