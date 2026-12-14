using System.Net;
using System.Text.RegularExpressions;
using Dotnetdashboard.Application.DevelopmentDemo;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace SharannOS.Tests;

public class DemoWorkspaceHeaderLogoutTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public async Task RazorHeaderUsesDemoIstDateAndSidebarLogoutRevokesBothCookiesWithAntiforgery()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Dotnetdashboard.csproj"))) directory = directory.Parent;
        Assert.NotNull(directory);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions {
            ApplicationName = typeof(DevelopmentDemoHost).Assembly.GetName().Name,
            ContentRootPath = directory!.FullName, EnvironmentName = "Development" });
        DevelopmentDemoHost.AddServices(builder.Services);
        builder.Services.AddSingleton<TimeProvider>(new Clock());
        await using var app = builder.Build(); DevelopmentDemoHost.Configure(app);
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            var cookies = new CookieContainer();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = cookies }) { BaseAddress = new Uri(app.Urls.Single()) };
            client.DefaultRequestHeaders.Add("Origin", client.BaseAddress.GetLeftPart(UriPartial.Authority));
            var sessions = app.Services.GetRequiredService<DemoSessions>();
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/demo/front-desk/login", new FormUrlEncodedContent(new Dictionary<string,string> { ["code"] = sessions.StaffAccessCodes["FrontDesk"] }))).StatusCode);
            var demoUri = new Uri(client.BaseAddress, "/demo/front-desk/logout");
            var sessionToken = cookies.GetCookies(demoUri)["SharannOS.DevelopmentDemo.Staff"]!.Value;
            var page = await client.GetAsync("/GuestBookings");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("In-Memory Demo Workspace (Not Real DB)", html);
            Assert.DoesNotContain("Live Database Synchronized", html);
            Assert.Contains("13-Dec-2026", html); // 20:00 UTC is the next day in IST.
            var sidebar = Regex.Match(html, "<div class=\"sh-sidebar-footer\">(.*?)</nav>", RegexOptions.Singleline);
            Assert.True(sidebar.Success);
            Assert.DoesNotContain("/AdminAuth/Logout", sidebar.Value);
            var form = Regex.Match(html, "<form[^>]*action=\"/demo/front-desk/logout\"[^>]*>(.*?)</form>", RegexOptions.Singleline);
            Assert.True(form.Success);
            var token = Regex.Match(form.Groups[1].Value, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/demo/front-desk/logout", new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
            Assert.NotNull(sessions.Require(sessionToken, true));
            var logout = await client.PostAsync("/demo/front-desk/logout", new FormUrlEncodedContent(new Dictionary<string,string> { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token) }));
            Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
            Assert.Equal("/demo/front-desk/login", logout.Headers.Location!.OriginalString);
            Assert.Throws<DemoFault>(() => sessions.Require(sessionToken, true));
            Assert.Null(cookies.GetCookies(demoUri)["SharannOS.DevelopmentDemo.Staff"]);
            Assert.Null(cookies.GetCookies(client.BaseAddress)[".AspNetCore.Identity.Application"]);
            Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/GuestBookings")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
}
