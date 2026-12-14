using Dotnetdashboard.Application.Authorization;
using Dotnetdashboard.Application.Tenancy;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;

namespace Dotnetdashboard.Application.DevelopmentDemo;

public static class DevelopmentDemoHost
{
    public const string EnabledKey = "DevelopmentDemo:Enabled";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment)
    {
#if DEBUG && !PROFILE
        const bool debugBuild = true;
#else
        const bool debugBuild = false;
#endif
        var value = configuration[EnabledKey];
        if (string.IsNullOrEmpty(value)) return false;
        if (!bool.TryParse(value, out var enabled))
            throw new InvalidOperationException("DevelopmentDemo:Enabled must be true or false.");
        return Validate(enabled, environment.EnvironmentName, debugBuild);
    }

    public static bool Validate(bool enabled, string environment, bool debugBuild)
    {
        if (!enabled) return false;
        if (!debugBuild || !string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Development demo requires a Debug build and Development environment.");
        return true;
    }

    public static void AddServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        services.AddSingleton(new DemoScenarioOptions(configuration?.GetValue<bool?>("DevelopmentDemo:AllowCancellation") ?? true));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DemoSessions>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("demo-session", c => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                c.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        services.AddSingleton<DemoWorkspace>();
        services.AddSingleton<IDemoBookingLifecycle>(sp => sp.GetRequiredService<DemoWorkspace>());
        services.AddSingleton<IDemoBookingRepository>(sp => sp.GetRequiredService<DemoWorkspace>());
        services.AddSingleton<IDemoReservationRepository>(sp => sp.GetRequiredService<DemoWorkspace>());
        services.AddSingleton<IDemoGuestRepository>(sp => sp.GetRequiredService<DemoWorkspace>());
        services.AddSingleton<IDemoRoomInventoryRepository>(sp => sp.GetRequiredService<DemoWorkspace>());
        services.AddSingleton<IDemoWorkspaceWriter>(sp => sp.GetRequiredService<DemoWorkspace>());

        // Legacy MVC/Razor dashboard integration backed by DemoWorkspace (zero EF/Identity DB).
        services.AddHttpContextAccessor();
        if (services.Any(d => d.ServiceType == typeof(Microsoft.AspNetCore.Hosting.IWebHostEnvironment)))
        {
            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
                {
                    Title = "SharannOS Development Demo API",
                    Version = "v1",
                    Description = "In-memory Development Demo only. Records are lost when the backend restarts; payments are simulated."
                });
                options.DocInclusionPredicate((_, api) =>
                    api.RelativePath is "health" ||
                    (api.RelativePath?.StartsWith("demo/api/", StringComparison.OrdinalIgnoreCase) ?? false));
            });
            services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider, Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider>();
            services.AddControllersWithViews(options =>
            {
                options.Filters.Add(new DemoMvcSafety());
                options.Conventions.Add(new DemoMvcConvention());
            });
            services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
            services.AddAuthentication(IdentityConstants.ApplicationScheme)
                .AddCookie(IdentityConstants.ApplicationScheme, options =>
                {
                    options.LoginPath = "/demo/front-desk/login";
                    options.AccessDeniedPath = "/AdminAuth/AccessDenied";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.SlidingExpiration = true;
                    options.ExpireTimeSpan = TimeSpan.FromHours(8);
                });
            services.AddScoped<IHotelAuthorizationSource, DemoHotelAuthorizationSource>();
            services.AddScoped<ITenantContext, DemoTenantContext>();
            services.AddScoped<IHotelEndpointScopeResolver, DemoEndpointScopeResolver>();
            services.AddScoped<IHotelPermissionEvaluator, HotelPermissionEvaluator>();
            services.AddScoped<IAuthorizationHandler, HotelPermissionHandler>();
            services.AddAuthorization(options =>
            {
                foreach (var permission in HotelPermissions.All)
                    options.AddPolicy(HotelPermissionPolicies.For(permission), policy => policy
                        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
                        .RequireAuthenticatedUser().AddRequirements(new HotelPermissionRequirement(permission)));
            });
        }
    }

    public static void Configure(WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options => options.SwaggerEndpoint("/swagger/v1/swagger.json", "SharannOS Development Demo API v1"));
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Preserve same-origin form POST Origin; disclose no referrer cross-origin.
            context.Response.Headers["Referrer-Policy"] = "same-origin";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            if (context.Request.ContentLength > 16384) { context.Response.StatusCode = 413; return; }
            try { await next(); }
            catch (DemoFault ex)
            {
                if (ex.Status == 401 && context.Request.Method == "GET" && context.Request.Path.StartsWithSegments("/demo/front-desk"))
                    context.Response.Redirect("/demo/front-desk/login");
                else await Results.Problem(statusCode: ex.Status, title: "Development demo request rejected", detail: ex.Message,
                    extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["mode"] = "DEMO" }).ExecuteAsync(context);
            }
            catch (HotelScopeUnavailableException)
            { await Results.Problem(statusCode: 403, title: "Demo property context unavailable", detail: "Sign in with an active demo staff session scoped to this property.").ExecuteAsync(context); }
            catch (Exception ex) when (ex is BadHttpRequestException or System.Text.Json.JsonException)
            { await Results.Problem(statusCode: 400, title: "Invalid demo request JSON or form").ExecuteAsync(context); }
        });
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-SharannOS-Mode"] = "DEVELOPMENT-DEMO-NOT-REAL";
            context.Response.Headers["Cache-Control"] = "no-store";
            await next();
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/health", () => Results.Json(new
        {
            status = "Healthy", mode = "DEVELOPMENT DEMO — NOT REAL",
            database = "Not registered", persistence = "Process memory; restart loses all records",
            integration = "Shared demo customer APIs, /demo adapter, and legacy MVC dashboard"
        }));
        DemoEndpoints.Map(app);
        app.MapControllerRoute(
            name: "demo_mvc_default",
            pattern: "{controller}/{action=Index}/{id?}");
        // Only allowlisted demo endpoints/assets and demo-integrated MVC dashboard routes.
        app.MapFallback("{**path}", (HttpContext context) =>
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return context.Response.WriteAsJsonAsync(new
            {
                mode = "DEVELOPMENT DEMO — NOT REAL",
                message = "Route unavailable. Use /demo/front-desk/login or /demo/api; database-backed routes remain disabled."
            });
        });
    }
}
