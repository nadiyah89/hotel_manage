using System.Security.Claims;
using Dotnetdashboard.Application.DevelopmentDemo;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace SharannOS.Tests;

// Real antiforgery and cookie handlers, but no application/server startup or database.
public class DemoDashboardHardeningTests
{
    [Theory]
    [InlineData("framework")]
    [InlineData("standalone")]
    [InlineData("missing")]
    [InlineData("invalid-framework")]
    [InlineData("invalid-standalone")]
    public async Task LogoutRequiresValidProtectionAndRevokesSessionAndAuthentication(string mode)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddWebEncoders();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme);
        using var provider = services.BuildServiceProvider();
        var sessions = new DemoSessions(TimeProvider.System);
        var session = sessions.LoginStaff(sessions.StaffAccessCode);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "DEMO-STAFF-FrontDesk"), new(ClaimTypes.Role, "FrontDesk")], IdentityConstants.ApplicationScheme));
        DefaultHttpContext Context() => new() { RequestServices = provider, User = user };
        var issue = Context(); issue.Request.Scheme = "http"; issue.Request.Host = new HostString("127.0.0.1", 5086);
        var anti = provider.GetRequiredService<IAntiforgery>();
        var tokens = anti.GetAndStoreTokens(issue);
        var antiCookie = issue.Response.Headers.SetCookie.Single(x => x!.StartsWith(".AspNetCore.Antiforgery"))!.Split(';')[0];
        var context = Context();
        context.Request.Method = "POST"; context.Request.Scheme = "http"; context.Request.Host = issue.Request.Host;
        context.Request.Path = "/demo/front-desk/logout"; context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Headers.Cookie = "SharannOS.DevelopmentDemo.Staff=" + session.Token + "; " + antiCookie;
        var values = new Dictionary<string, StringValues>();
        if (mode == "framework") values[tokens.FormFieldName] = tokens.RequestToken;
        if (mode == "standalone") values["csrf"] = session.Csrf;
        if (mode == "invalid-framework") { values[tokens.FormFieldName] = "bad"; values["csrf"] = session.Csrf; }
        if (mode == "invalid-standalone") values["csrf"] = "bad";
        context.Request.Form = new FormCollection(values);
        if (mode == "invalid-standalone")
        {
            await Assert.ThrowsAsync<DemoFault>(() => DemoEndpoints.LogoutStaffAsync(context, sessions, anti));
        }
        else
        {
            var result = await DemoEndpoints.LogoutStaffAsync(context, sessions, anti);
            if (mode is "framework" or "standalone")
            {
                Assert.Equal("/demo/front-desk/login", Assert.IsType<RedirectHttpResult>(result).Url);
                Assert.Throws<DemoFault>(() => sessions.Require(session.Token, true));
                Assert.Contains(context.Response.Headers.SetCookie, c => c!.StartsWith("SharannOS.DevelopmentDemo.Staff=") && c.Contains("expires="));
                Assert.Contains(context.Response.Headers.SetCookie, c => c!.StartsWith(".AspNetCore.Identity.Application=") && c.Contains("expires="));
                return;
            }
            Assert.Equal(400, Assert.IsType<ProblemHttpResult>(result).StatusCode);
        }
        Assert.NotNull(sessions.Require(session.Token, true));
        Assert.Empty(context.Response.Headers.SetCookie.ToArray());
    }
}
