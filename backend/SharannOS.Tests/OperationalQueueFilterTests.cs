using Dotnetdashboard.Application.Operations;
using Dotnetdashboard.Domain.Operations;
using Dotnetdashboard.ViewModels.Operations;

namespace SharannOS.Tests;

public class OperationalQueueFilterTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
    private static List<OperationalAttentionItem> Items() => new()
    {
        new() { Id = 1, Department = "Engineering", Severity = "Critical", DueAt = Now.AddMinutes(-1) },
        new() { Id = 2, Department = "FrontDesk", Severity = "High", DueAt = Now.AddMinutes(15) },
        new() { Id = 3, Department = "Housekeeping", Kind = OperationalAttentionKind.LaundryCollection, Severity = "High", DueAt = Now.AddMinutes(60) },
        new() { Id = 4, Department = "Accounts", Severity = "Normal", DueAt = null },
        new() { Id = 5, Department = "FrontDesk", Severity = "Normal", DueAt = Now.AddMinutes(30) }
    };
    private static ControlTowerWorkItemViewModel[] WorkItems() => Items().Select(i => new ControlTowerWorkItemViewModel
    {
        Id = i.Id, ActionClassification = i.Id == 1 ? ActionClassifications.Blocked : ActionClassifications.StaffActionRequired
    }).ToArray();

    [Fact]
    public void OverdueExcludesFutureAndMissingDeadlines() =>
        Assert.Equal(new[] { 1 }, OperationalQueueFilter.Apply(Items(), WorkItems(), null, null, null, "overdue", Now).Select(i => i.Id));

    [Fact]
    public void DueSoonHasThirtyMinuteWindowAndExcludesOverdue() =>
        Assert.Equal(new[] { 2, 5 }, OperationalQueueFilter.Apply(Items(), WorkItems(), null, null, null, "duesoon", Now).Select(i => i.Id));

    [Theory]
    [InlineData("Maintenance", 1)]
    [InlineData("Front Office", 2)]
    [InlineData("Laundry", 3)]
    [InlineData("Finance", 4)]
    public void DepartmentAliasesFindTheirWork(string department, int expectedFirstId) =>
        Assert.Equal(expectedFirstId, OperationalQueueFilter.Apply(Items(), WorkItems(), department, null, null, null, Now).First().Id);

    [Fact]
    public void ClassificationSeverityAndDepartmentCombineOnServer()
    {
        Assert.Single(OperationalQueueFilter.Apply(Items(), WorkItems(), "maintenance", ActionClassifications.Blocked, "critical", "overdue", Now));
        Assert.Empty(OperationalQueueFilter.Apply(Items(), WorkItems(), "Finance", ActionClassifications.Blocked, null, null, Now));
    }
}
