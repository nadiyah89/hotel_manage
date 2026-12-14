using System.Security.Claims;
using System.Reflection;
using Dotnetdashboard.Application.CustomerApi;
using Dotnetdashboard.Controllers.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public sealed class CustomerApiFoundationTests
{
    public class GatewayProxy : DispatchProxy
    {
        public CustomerResource<CustomerFolioDto>? FolioResult { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IProductionCustomerGateway.FolioAsync)
                ? Task.FromResult(FolioResult)
                : throw new NotSupportedException(method?.Name);
    }

    private static ClaimsPrincipal Principal(string id, string scheme = CustomerAuthentication.Scheme) =>
        new(new ClaimsIdentity([new Claim(CustomerAuthentication.CustomerIdClaim, id)], scheme));

    [Fact]
    public async Task UnconfiguredVerifierNeverAuthenticates()
    {
        var verifier = new UnconfiguredCustomerCredentialVerifier();
        Assert.Null(await verifier.VerifyAsync("a-real-looking-but-unverified-token", default));
    }

    [Fact]
    public void OwnershipRequiresCustomerSchemeExactOwnerAndBothScopeIds()
    {
        var own = new CustomerResourceScope("customer-1", 7, 9);
        Assert.True(CustomerOwnership.Allows(Principal("customer-1"), own, 7, 9));
        Assert.False(CustomerOwnership.Allows(Principal("customer-2"), own, 7, 9));
        Assert.False(CustomerOwnership.Allows(Principal("customer-1", "Identity.Application"), own, 7, 9));
        Assert.False(CustomerOwnership.Allows(Principal("customer-1", "StaffMobileBearer"), own, 7, 9));
        Assert.False(CustomerOwnership.Allows(Principal("customer-1"), own, 8, 9));
        Assert.False(CustomerOwnership.Allows(Principal("customer-1"), own, 7, 10));
        Assert.False(CustomerOwnership.Allows(Principal("customer-1"), new("customer-1", 0, 9)));
        var mixed = new ClaimsPrincipal([
            new ClaimsIdentity([new Claim(CustomerAuthentication.CustomerIdClaim, "customer-1")], "Identity.Application"),
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "customer-1")], CustomerAuthentication.Scheme)
        ]);
        Assert.False(CustomerOwnership.Allows(mixed, own));
    }

    [Fact]
    public void StayValidationRequiresBoundedDatesAndPropertyBusinessDate()
    {
        var today = new DateOnly(2026, 12, 13);
        var stay = new CustomerAvailabilityRequest(1, 2, today, today.AddDays(2), 1, 2, 0);
        Assert.True(CustomerRequestValidation.ValidStay(stay, today));
        Assert.False(CustomerRequestValidation.ValidStay(stay, today.AddDays(1)));
        Assert.False(CustomerRequestValidation.ValidShape(stay with { CheckOut = today }));
        Assert.False(CustomerRequestValidation.ValidShape(stay with { CheckOut = today.AddDays(32) }));
        Assert.False(CustomerRequestValidation.ValidShape(stay with { PropertyId = 0 }));
        Assert.False(CustomerRequestValidation.ValidShape(stay with { Adults = 0 }));
        Assert.True(CustomerRequestValidation.ValidKey(Guid.NewGuid().ToString("N")));
        Assert.False(CustomerRequestValidation.ValidKey("not-a-key"));
    }

    [Fact]
    public void CustomerOnlyActionsUseDedicatedScheme()
    {
        var actions = typeof(CustomerApiController).GetMethods()
            .Where(m => m.DeclaringType == typeof(CustomerApiController) &&
                m.GetCustomAttributes(typeof(HttpMethodAttribute), true).Length > 0)
            .ToArray();
        Assert.Equal(16, actions.Length);
        foreach (var action in actions)
        {
            var isPublic = action.IsDefined(typeof(AllowAnonymousAttribute), true);
            var guard = action.GetCustomAttributes(typeof(AuthorizeAttribute), true)
                .Cast<AuthorizeAttribute>().SingleOrDefault();
            if (action.Name is nameof(CustomerApiController.Properties) or
                nameof(CustomerApiController.Property) or nameof(CustomerApiController.Availability))
                Assert.True(isPublic);
            else
            {
                Assert.False(isPublic);
                Assert.Equal(CustomerAuthentication.Scheme, guard?.AuthenticationSchemes);
            }
        }
    }

    [Fact]
    public async Task UnconfiguredGatewayReturns503WithoutMakingRecords()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var controller = new CustomerApiController(provider)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = Principal("customer-1");
        var properties = Assert.IsType<ObjectResult>(await controller.Properties(default));
        var bookings = Assert.IsType<ObjectResult>(await controller.Bookings(default));
        Assert.Equal(503, properties.StatusCode);
        Assert.Equal(503, bookings.StatusCode);
    }

    [Fact]
    public async Task FolioEndpointDeniesAnotherCustomerEvenIfGatewayReturnsIt()
    {
        var gateway = DispatchProxy.Create<IProductionCustomerGateway, GatewayProxy>();
        var proxy = (GatewayProxy)gateway;
        proxy.FolioResult = new(new CustomerResourceScope("customer-2", 7, 9),
            new CustomerFolioDto("booking-1", "INR", [], 0, 100));
        using var provider = new ServiceCollection()
            .AddSingleton(gateway).BuildServiceProvider();
        var controller = new CustomerApiController(provider)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = Principal("customer-1");
        Assert.IsType<NotFoundObjectResult>(await controller.Folio("booking-1", default));
        proxy.FolioResult = proxy.FolioResult with
        { Scope = new CustomerResourceScope("customer-1", 7, 9) };
        Assert.IsType<OkObjectResult>(await controller.Folio("booking-1", default));
    }
}
