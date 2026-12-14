using System.Reflection;
using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Billing;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace SharannOS.Tests;

// Controlled callbacks only: no host, DbContext or database provider is constructed.
public sealed class InvoiceHttpWorkflowTests
{
    [Fact]
    public void InvoicePropertyComesFromTheMatchingStayAndFolio()
    {
        Assert.Equal(77, InvoicePropertyScope.Require(5, 5, 77, 5));
    }

    [Theory]
    [InlineData(0, null, null, null)]
    [InlineData(5, null, null, 5)]
    [InlineData(5, 6, 77, 5)]
    [InlineData(5, 5, 77, null)]
    [InlineData(5, 5, 77, 6)]
    [InlineData(5, 5, 0, 5)]
    public void MissingOrContradictoryInvoiceOwnershipCannotUseFallbackProperty(int invoiceStay, int? stay, int? property, int? folioStay) =>
        Assert.Throws<InvalidOperationException>(() => InvoicePropertyScope.Require(invoiceStay, stay, property, folioStay));

    private sealed class Source(string role, bool active) : IHotelAuthorizationSource
    {
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken ct = default) =>
            Task.FromResult(new HotelAuthorizationSnapshot("staff", active, [new(1, true)], [new(1, 11, true)],
                [new(HotelAuthorizationScope.Property(1, 11), [role])]));
    }
    private sealed class Tenant : ITenantContext
    {
        public Task<TenantPropertyContext> GetCurrentAsync(CancellationToken ct = default) =>
            Task.FromResult(new TenantPropertyContext(1, 11, "Organization", "Property", false, [11]));
        public Task<bool> CanAccessPropertyAsync(int id, CancellationToken ct = default) => Task.FromResult(id == 11);
        public Task<bool> CanAccessTenantAsync(int id, CancellationToken ct = default) => Task.FromResult(id == 1);
        public Task SelectPropertyAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("Accounts", true, 11, true)]
    [InlineData("Finance", true, 11, true)]
    [InlineData("FrontDesk", true, 11, true)]
    [InlineData("User", true, 11, false)]
    [InlineData("Finance", false, 11, false)]
    [InlineData("Finance", true, 12, false)]
    public async Task DashboardPaymentVisibilityUsesLiveApprovedPermission(string role, bool active, int property, bool expected)
    {
        using var services = new ServiceCollection().AddSingleton<IHotelAuthorizationSource>(new Source(role, active))
            .AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>().BuildServiceProvider();
        var controller = new FinanceController(null!, null!, null!, null!, null!, null!, null!, null!,
            NullLogger<FinanceController>.Instance, new Tenant())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
            {
                RequestServices = services,
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "staff")], "offline-test"))
            }}
        };
        var method = typeof(FinanceController).GetMethod("HasPropertyPermissionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = (Task<bool>)method.Invoke(controller, [HotelPermissions.PaymentRecord, property])!;
        Assert.Equal(expected, await result);
    }

    [Theory]
    [InlineData("DocumentPreview")]
    [InlineData("DownloadDocument")]
    public void DocumentDashboardTargetsRemainStaffScoped(string action)
    {
        var guard = typeof(AutomationController).GetMethod(action)!.GetCustomAttribute<HotelScopedEndpointAttribute>()!;
        Assert.Equal(HotelPermissions.DocumentsStaffRead, guard.Permission);
        Assert.Equal(HotelEndpointTarget.Document, guard.Target);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetOnlyReadsAndNeverIssuesEvenWhenInvoiceIsMissing(bool exists)
    {
        var expected = exists ? new InvoiceViewModel() : null;
        var reads = 0;
        var actual = await InvoiceHttpWorkflow.ResolveAsync("GET",
            () => { reads++; return Task.FromResult(expected); },
            () => throw new Exception("GET must never issue an invoice."));
        Assert.Same(expected, actual);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task PostUsesExistingIssuanceWorkflowOnce()
    {
        var issues = 0;
        var expected = new InvoiceViewModel();
        var actual = await InvoiceHttpWorkflow.ResolveAsync("POST",
            () => throw new Exception("POST uses the authoritative idempotent issuance service."),
            () => { issues++; return Task.FromResult(expected); });
        Assert.Same(expected, actual);
        Assert.Equal(1, issues);
    }

    [Theory]
    [InlineData("DELETE")]
    [InlineData("PUT")]
    public async Task OtherMethodsCannotInvokeEitherOperation(string method) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => InvoiceHttpWorkflow.ResolveAsync(method,
            () => throw new Exception("Unexpected read."), () => throw new Exception("Unexpected issue.")));

    [Fact]
    public void SameActionRetainsScopedAuthorizationAndAddsUnsafeMethodAntiforgery()
    {
        var action = typeof(FinanceController).GetMethod("PrintInvoice")!;
        Assert.NotNull(action.GetCustomAttribute<HotelRemainingAuthorizationAttribute>());
        Assert.NotNull(action.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>());
        var verbs = action.GetCustomAttribute<AcceptVerbsAttribute>()!.HttpMethods;
        Assert.Contains("GET", verbs);
        Assert.Contains("POST", verbs);
        var plan = HotelRemainingPlans.For("Finance", "PrintInvoice")!;
        Assert.Null(plan.Decision);
        Assert.Equal(Dotnetdashboard.Domain.Security.HotelPermissions.InvoiceReprint, plan.Permission);
        Assert.Equal(Dotnetdashboard.Domain.Security.HotelPermissions.InvoiceIssue, plan.WritePermission);
    }
}
