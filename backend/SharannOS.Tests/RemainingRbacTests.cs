using System.Reflection;
using System.Security.Claims;
using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Dining;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Domain.Dining;
using Dotnetdashboard.Domain.Security;
using Dotnetdashboard.Models;
using Dotnetdashboard.ViewModels.GuestPortal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

// No application host, DbContext, SQLite/SQL provider or shared fixture is constructed.
public sealed class RemainingRbacTests
{
    private static HotelAuthorizationScope Scope => HotelAuthorizationScope.Property(1, 11);
    private sealed class Reader : IHotelOwnedResourceReader
    {
        public Dictionary<HotelResourceRef, HotelOwnedFacts> Facts = new();
        public Task<HotelOwnedFacts?> ReadAsync(HotelResourceRef resource, CancellationToken ct) => Task.FromResult(Facts.GetValueOrDefault(resource));
        public void Add(string kind, object id, int? property = 11, params HotelResourceRef[] parents) => Facts.Add(new(kind, id), new(property, null, parents));
    }
    private sealed class Source(string role) : IHotelAuthorizationSource
    {
        public bool Active = true;
        public Task<HotelAuthorizationSnapshot> ReadAsync(ClaimsPrincipal principal, CancellationToken ct = default) => Task.FromResult(
            new HotelAuthorizationSnapshot("staff", Active, [new(1, true), new(2, true)], [new(1, 11, true), new(2, 21, true)], [new(Scope, [role])]));
    }
    private sealed class Resolver : IHotelEndpointScopeResolver
    {
        public Task<HotelAuthorizationScope?> ResolveAsync(HotelEndpointTarget target, object? id, ActionExecutingContext context) =>
            Task.FromResult<HotelAuthorizationScope?>(target == HotelEndpointTarget.Property && id is int key && key != 11 ? HotelAuthorizationScope.Property(2, key) : Scope);
    }
    private static async Task<(bool Executed, ActionExecutingContext Context)> Run(Type type, string action, string liveRole,
        Reader reader, Dictionary<string, object?> args, bool active = true, string httpMethod = "GET")
    {
        var method = type.GetMethods().Single(m => m.Name == action && m.IsDefined(typeof(HotelRemainingAuthorizationAttribute)));
        var source = new Source(liveRole) { Active = active };
        using var services = new ServiceCollection().AddSingleton<IHotelOwnedResourceReader>(reader).AddSingleton<HotelOwnedResources>()
            .AddSingleton<IHotelEndpointScopeResolver, Resolver>().AddSingleton<HotelRemainingResourceGuard>()
            .AddSingleton<IHotelAuthorizationSource>(source).AddSingleton<IHotelPermissionEvaluator, HotelPermissionEvaluator>().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services, User = new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "staff"), new Claim(ClaimTypes.Name, "Operator"),
            new Claim(ClaimTypes.Role, "Admin"), new Claim("Permission", HotelPermissions.DiningPriceEdit)], IdentityConstants.ApplicationScheme)) };
        var descriptor = new ControllerActionDescriptor { ControllerName = type.Name.Replace("Controller", ""), ActionName = action,
            ControllerTypeInfo = type.GetTypeInfo(), MethodInfo = method };
        http.Request.Method = httpMethod;
        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), descriptor), new List<IFilterMetadata>(), args, new object());
        var executed = false;
        await new HotelRemainingAuthorizationAttribute().OnActionExecutionAsync(context, () =>
        { executed = true; return Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller)); });
        return (executed, context);
    }

    [Fact]
    public void EveryAnnotatedActionHasAnExplicitPlanAndKnownPermissions()
    {
        var methods = typeof(AccountsController).Assembly.GetTypes().Where(t => t.Name.EndsWith("Controller"))
            .SelectMany(t => t.GetMethods().Where(m => m.IsDefined(typeof(HotelRemainingAuthorizationAttribute))).Select(m => (Type: t, Method: m))).ToArray();
        Assert.True(methods.Length >= 100);
        foreach (var (type, method) in methods)
        {
            var plan = HotelRemainingPlans.For(type.Name.Replace("Controller", ""), method.Name);
            Assert.NotNull(plan);
            if (plan!.Permission != null) Assert.True(HotelPermissions.IsValid(plan.Permission));
            if (plan.Alternative != null) Assert.True(HotelPermissions.IsValid(plan.Alternative));
        }
    }

    [Theory]
    [InlineData("FoodItem", "DiningVenue")]
    [InlineData("LaundryOrder", "CheckIn")]
    [InlineData("ValetParkingRecord", "Room")]
    [InlineData("SpaBooking", "SpaTherapist")]
    [InlineData("ReservationAmendmentRequest", "GuestBooking")]
    public async Task AllPopulatedStoredParentsMustHaveTheSameProperty(string kind, string parent)
    {
        var reader = new Reader(); reader.Add(kind, 7, 11, new HotelResourceRef(parent, 9)); reader.Add(parent, 9, 21);
        Assert.False(await new HotelOwnedResources(reader).ValidateAsync([new(kind, 7)], Scope));
    }

    [Fact]
    public async Task MatchingRoomDoesNotExcuseConflictingStayOrGuestOrganization()
    {
        var reader = new Reader(); reader.Add("Room", 4); reader.Add("CheckIn", 2, 21, new HotelResourceRef("Room", 9)); reader.Add("Room", 9, 21);
        Assert.False(await new HotelOwnedResources(reader).ValidateAsync([new HotelResourceRef("Room", 4), new HotelResourceRef("CheckIn", 2)], Scope));
        reader.Facts[new HotelResourceRef("GuestProfile", 3)] = new(null, 2, []);
        Assert.False(await new HotelOwnedResources(reader).ValidateAsync([new HotelResourceRef("Room", 4), new HotelResourceRef("GuestProfile", 3)], Scope));
    }

    [Fact]
    public async Task SamePropertyButContradictoryMenuAncestryIsRejected()
    {
        var reader = new Reader(); reader.Add("DiningVenue", 1); reader.Add("DiningVenue", 2);
        reader.Add("DiningMenu", 3, null, new HotelResourceRef("DiningVenue", 1)); reader.Add("MenuCategory", 4, null, new HotelResourceRef("DiningMenu", 3));
        var owned = new HotelOwnedResources(reader);
        Assert.False(await owned.ValidateAsync([new HotelResourceRef("MenuCategory", 4), new HotelResourceRef("DiningVenue", 2)], Scope));
        Assert.True(await owned.ValidateAsync([new HotelResourceRef("MenuCategory", 4), new HotelResourceRef("DiningVenue", 1)], Scope));
    }

    [Fact]
    public async Task HistoricalBookingRoomDoesNotPreventLegitimateSamePropertyStayMoves()
    {
        var reader = new Reader(); reader.Add("Room", 4); reader.Add("Room", 5);
        reader.Add("GuestBooking", 7, 11, new HotelResourceRef("Room", 4));
        reader.Add("CheckIn", 9, 11, new HotelResourceRef("Room", 5));
        reader.Add("Folio", 3, null, new HotelResourceRef("GuestBooking", 7), new HotelResourceRef("CheckIn", 9));
        Assert.True(await new HotelOwnedResources(reader).ValidateAsync([new HotelResourceRef("Folio", 3)], Scope));
        reader.Facts[new HotelResourceRef("Room", 4)] = new(21, null, []);
        Assert.False(await new HotelOwnedResources(reader).ValidateAsync([new HotelResourceRef("Folio", 3)], Scope));
    }

    [Theory]
    [InlineData(typeof(FoodMenuController), "GetDishDetails", "FoodItem")]
    [InlineData(typeof(FoodMenuController), "GetVenueDetails", "DiningVenue")]
    [InlineData(typeof(TransportController), "StartTransport", "TransportBooking")]
    [InlineData(typeof(SpaController), "StartTreatment", "SpaBooking")]
    [InlineData(typeof(LaundryController), "TransitionStatus", "LaundryOrder")]
    [InlineData(typeof(OperationalAttentionController), "Resolve", "OperationalAttentionItem")]
    public async Task ForeignResourceCannotReachReadUploadOrMutation(Type type, string action, string kind)
    {
        var reader = new Reader(); reader.Add(kind, 7, 21);
        var result = await Run(type, action, "Admin", reader, new() { ["id"] = 7 });
        Assert.False(result.Executed); Assert.IsType<ForbidResult>(result.Context.Result);
    }

    [Fact]
    public async Task CachedAdminAndPermissionClaimsCannotAuthorizeRevokedRole()
    {
        var reader = new Reader(); reader.Add("FoodItem", 7);
        Assert.False((await Run(typeof(FoodMenuController), "QuickUpdatePrice", "KitchenChef", reader, new() { ["id"] = 7 })).Executed);
        Assert.False((await Run(typeof(FoodMenuController), "QuickUpdatePrice", "Admin", reader, new() { ["id"] = 7 }, false)).Executed);
        var allowed = await Run(typeof(FoodMenuController), "ToggleSoldOut", "KitchenChef", reader, new() { ["id"] = 7 });
        Assert.True(allowed.Executed);
        Assert.False(allowed.Context.HttpContext.User.IsInRole("Admin"));
        Assert.False(allowed.Context.HttpContext.User.HasClaim("Permission", HotelPermissions.DiningPriceEdit));
        Assert.Equal("Operator", allowed.Context.HttpContext.User.Identity!.Name);
    }

    [Fact]
    public async Task ApprovedFinancialPermissionDoesNotUseFinanceReadAsAWriteGrant()
    {
        var reader = new Reader(); reader.Add("Folio", 7);
        var pending = HotelRemainingPlans.For("Finance", "ApplyDiscount")!;
        Assert.Equal(HotelPermissions.DiscountApply, pending.Permission); Assert.Null(pending.Decision);
        Assert.False((await Run(typeof(FinanceController), "ApplyDiscount", "Accounts", reader,
            new() { ["request"] = new Dotnetdashboard.ViewModels.Finance.ApplyDiscountRequest { FolioId = 7 } })).Executed);
        Assert.True((await Run(typeof(FinanceController), "ApplyDiscount", "Manager", reader,
            new() { ["request"] = new Dotnetdashboard.ViewModels.Finance.ApplyDiscountRequest { FolioId = 7 } })).Executed);
    }

    [Theory]
    [InlineData("FrontDesk", "GET", true)]
    [InlineData("FrontDesk", "POST", false)]
    [InlineData("Finance", "POST", true)]
    [InlineData("Manager", "POST", true)]
    public async Task InvoiceFilterSeparatesReprintAndIssuance(string role, string method, bool expected)
    {
        var reader = new Reader(); reader.Add("Folio", 7);
        Assert.Equal(expected, (await Run(typeof(FinanceController), "PrintInvoice", role, reader,
            new() { ["folioId"] = 7 }, httpMethod: method)).Executed);
    }

    [Fact]
    public async Task SubmittedConfigurationPropertyIsOnlyARequestedTarget()
    {
        var result = await Run(typeof(ProfileController), "UpdateModules", "Admin", new Reader(),
            new() { ["model"] = new Dotnetdashboard.Domain.Configuration.PropertyFeatureSettings { PropertyId = 21 } });
        Assert.False(result.Executed);
    }

    [Fact]
    public async Task MissingAndCyclicOwnershipFailClosed()
    {
        var reader = new Reader(); var owned = new HotelOwnedResources(reader);
        Assert.False(await owned.ValidateAsync([new HotelResourceRef("FoodItem", 7)], Scope));
        reader.Add("FoodItem", 8, 11, new HotelResourceRef("DiningMenu", 0));
        reader.Add("DiningMenu", 0, 11);
        Assert.False(await owned.ValidateAsync([new HotelResourceRef("FoodItem", 8)], Scope));
        reader.Add("FoodItem", 7, 11, new HotelResourceRef("FoodItem", 7));
        Assert.False(await owned.ValidateAsync([new HotelResourceRef("FoodItem", 7)], Scope));
    }

    [Fact]
    public void ModifierOwnershipAndPriceChangeAreIndependentOfItemEditing()
    {
        var stored = new List<MenuItemModifierGroup> { new() { Id = 1, Options = [new() { Id = 2, PriceDelta = 10 }] } };
        var submitted = new List<MenuItemModifierGroupUpsertDto> { new() { Id = 1, Options = [new() { Id = 2, PriceDelta = 20 }] } };
        Assert.Equal((true, true), HotelModifierRules.Evaluate(stored, submitted));
        submitted[0].Options[0].PriceDelta = 10;
        Assert.Equal((true, false), HotelModifierRules.Evaluate(stored, submitted));
        submitted[0].Options[0].Id = 99;
        Assert.False(HotelModifierRules.Evaluate(stored, submitted).Valid);
        Assert.True(HotelModifierRules.Evaluate(stored, []).ChangesPrice);
    }

    [Fact]
    public void PublicBookingAndFoodIgnoreClientIdentityPaymentAndPriceFields()
    {
        var input = new GuestBooking { Id = 9, PropertyId = 21, GuestName = "Guest", GrandTotal = 1, PaymentStatus = "Paid", Status = "Confirmed", AssignedRoomId = 99 };
        var booking = HotelGuestSelection.Booking(input, 4, 11, "Room 4");
        Assert.Equal(0, booking.Id); Assert.Equal(11, booking.PropertyId); Assert.Equal(0m, booking.GrandTotal);
        Assert.Equal("Pending", booking.Status); Assert.Equal("Pending", booking.PaymentStatus); Assert.Null(booking.AssignedRoomId);
        var order = HotelGuestSelection.Order(new FoodOrder { Id = 8, PropertyId = 21, PaymentStatus = "Paid", PublicToken = "predictable",
            TotalAmount = 1, Items = [new() { Price = -1 }] }, 4, 11, "Room 4", "Resident", "123");
        Assert.Equal(0, order.Id); Assert.Empty(order.Items); Assert.Equal(11, order.PropertyId);
        Assert.Equal("Resident", order.GuestName); Assert.Equal("Pending", order.PaymentStatus); Assert.Equal(64, order.PublicToken.Length);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    [Fact]
    public void BookingSelectionIsExpiringRoomSpecificAndNeverResidentAuthority()
    {
        var clock = new Clock(); var proof = new HotelGuestSelection(new EphemeralDataProtectionProvider(), clock);
        var token = proof.Issue(4, 11);
        Assert.True(proof.Allows(token, 4, 11)); Assert.False(proof.Allows(token, 5, 11)); Assert.False(proof.Allows(token, 4, 21));
        clock.Now += TimeSpan.FromMinutes(31); Assert.False(proof.Allows(token, 4, 11));
    }

    [Fact]
    public void RoomRotationInvalidatesV2TransientGuestCapabilities()
    {
        var payload = new GuestAccessTokenPayload { RoomId = 4, PropertyId = 11, TokenVersion = 2, Mode = GuestPortalQrModes.Transient, QrKeyVersion = 1 };
        Assert.NotNull(HotelGuestRoomCapabilityRules.Validate(payload, 4, 11, 1, 2));
        Assert.Null(HotelGuestRoomCapabilityRules.Validate(payload, 4, 11, 1, 1));
    }
}
