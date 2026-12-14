using Dotnetdashboard.Domain.Automation;

namespace Dotnetdashboard.Application.Automation.Engine;

public interface IAutomationEngine
{
    Task<AutomationEvent> PublishAsync(
        string eventType,
        string entityName,
        string entityId,
        object? payload = null,
        int propertyId = 1,
        string actor = "System",
        bool dispatchImmediately = true);

    Task<List<AutomationRule>> GetRulesAsync(int propertyId = 1);
    Task<AutomationRule?> GetRuleByIdAsync(int ruleId);
    Task<bool> UpdateRuleAsync(AutomationRule rule);
    Task EnsureDefaultRulesAsync(int propertyId = 1);
}
