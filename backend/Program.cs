using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Models.Room;
using Dotnetdashboard.Repository.Interface;
using Dotnetdashboard.Repository.Service;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Dotnetdashboard.Application.Identity;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Explicit isolated host: return before EF, Identity stores, workers or seeders are registered.
if (Dotnetdashboard.Application.DevelopmentDemo.DevelopmentDemoHost.IsEnabled(builder.Configuration, builder.Environment))
{
    Dotnetdashboard.Application.DevelopmentDemo.DevelopmentDemoHost.AddServices(builder.Services, builder.Configuration);
    var demoApp = builder.Build();
    foreach (var code in demoApp.Services.GetRequiredService<Dotnetdashboard.Application.DevelopmentDemo.DemoSessions>().StaffAccessCodes)
        Console.WriteLine("DEVELOPMENT DEMO ONLY — " + code.Key + " access code (expires on restart): " + code.Value);
    Dotnetdashboard.Application.DevelopmentDemo.DevelopmentDemoHost.Configure(demoApp);
    demoApp.Run();
    return;
}

Dotnetdashboard.Application.Configuration.ProductionReadinessValidator.Validate(builder.Configuration, builder.Environment);

var configuredDataProtectionPath = builder.Configuration["DataProtection:KeyRingPath"];
var dataProtectionDirectory = string.IsNullOrWhiteSpace(configuredDataProtectionPath)
    ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys")
    : configuredDataProtectionPath;
Directory.CreateDirectory(dataProtectionDirectory);
builder.Services.AddDataProtection()
    .SetApplicationName("SharannOS.HotelBooking")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionDirectory));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;

    var trustedProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    var trustedNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? Array.Empty<string>();

    if (trustedProxies.Length > 0 || trustedNetworks.Length > 0)
    {
        options.KnownProxies.Clear();
        options.KnownNetworks.Clear();
        foreach (var proxy in trustedProxies)
        {
            if (System.Net.IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
        foreach (var network in trustedNetworks)
        {
            var parts = network.Split('/');
            if (parts.Length == 2 && System.Net.IPAddress.TryParse(parts[0], out var netIp) && int.TryParse(parts[1], out var prefix))
            {
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(netIp, prefix));
            }
        }
    }
});

// Custom setup
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    var databaseProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
    if (databaseProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
    {
        options.UseSqlServer(
            builder.Configuration.GetConnectionString("DefaultConnection"),
            sqlOptions => sqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null));
        return;
    }

    var sqliteConnection = builder.Configuration.GetConnectionString("SqliteConnection")
        ?? "Data Source=App_Data/hotelbooking.db";
    var sqlitePath = sqliteConnection.Split("Data Source=", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(sqlitePath))
    {
        var sqliteDirectory = Path.GetDirectoryName(Path.GetFullPath(sqlitePath));
        if (!string.IsNullOrWhiteSpace(sqliteDirectory))
        {
            Directory.CreateDirectory(sqliteDirectory);
        }
    }

    options.UseSqlite(sqliteConnection);
});

builder.Services.AddIdentity<ApplicationUsers, IdentityRole>(options =>
{
    // Password policy — minimum 8 chars, no complexity rules (hotel staff use simple passwords)
    // Admin password must be configured securely via user-secrets (dev) or environment variables (prod).
    options.Password.RequireDigit = false;
    options.Password.RequiredLength = 8;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredUniqueChars = 0;

    // Account lockout disabled to prevent user disruption
    options.Lockout.AllowedForNewUsers = false;
    options.Lockout.MaxFailedAccessAttempts = 999999;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.Zero;
})
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();
builder.Services.AddAuthentication()
    .AddBearerToken(StaffMobileAuthentication.Scheme, options =>
    {
        options.BearerTokenExpiration = TimeSpan.FromHours(1);
        options.RefreshTokenExpiration = TimeSpan.FromHours(1);
    })
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions,
        Dotnetdashboard.Application.CustomerApi.CustomerBearerHandler>(
        Dotnetdashboard.Application.CustomerApi.CustomerAuthentication.Scheme, _ => { });
// Fail closed until a reviewed durable customer identity integration replaces this verifier.
builder.Services.AddSingleton<Dotnetdashboard.Application.CustomerApi.ICustomerCredentialVerifier,
    Dotnetdashboard.Application.CustomerApi.UnconfiguredCustomerCredentialVerifier>();
builder.Services.AddTransient<Microsoft.AspNetCore.Authentication.IClaimsTransformation, HotelRoleClaimsTransformation>();
// Email Configuration
builder.Services.AddTransient<IEmailSender, EmailSender>();
builder.Services.Configure<CashfreeOptions>(builder.Configuration.GetSection("Payments:Cashfree"));
builder.Services.Configure<Dotnetdashboard.Application.GuestPortal.GuestPortalLinkOptions>(builder.Configuration.GetSection(Dotnetdashboard.Application.GuestPortal.GuestPortalLinkOptions.SectionName));
builder.Services.Configure<Dotnetdashboard.Application.Tax.TaxOptions>(builder.Configuration.GetSection(Dotnetdashboard.Application.Tax.TaxOptions.SectionName));
builder.Services.AddHttpClient<CashfreePaymentService>();
builder.Services.AddHttpContextAccessor();

// SharannOS Core Hotel Application Services
builder.Services.AddScoped<Dotnetdashboard.Application.Audit.HotelAuditService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Tax.TaxService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Availability.RoomAvailabilityService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Availability.InventoryReconciliationService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.InventoryHoldService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.ReservationPaymentService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.ReservationService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.ReservationAmendmentQuoteService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.ReservationRefundService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.ReservationAmendmentRequestService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.CheckInService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.RoomUpgradeService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reservations.CheckOutService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Housekeeping.RoomCleaningStatusService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Housekeeping.HousekeepingTaskService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Breakfast.BreakfastRosterService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Billing.BillingService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Billing.FolioLedgerService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Billing.FolioPostingService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Billing.InvoiceService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Rooms.HotelWorkspaceService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Configuration.PropertyConfigurationService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Configuration.IPropertyServiceCatalogService, Dotnetdashboard.Application.Configuration.PropertyServiceCatalogService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Tenancy.ITenantContext, Dotnetdashboard.Application.Tenancy.TenantContext>();
builder.Services.AddScoped<Dotnetdashboard.Application.Tenancy.PropertyReadinessEvaluator>();
builder.Services.Configure<Dotnetdashboard.Application.GuestRequests.GuestRequestSlaOptions>(builder.Configuration.GetSection(Dotnetdashboard.Application.GuestRequests.GuestRequestSlaOptions.SectionName));
builder.Services.AddScoped<Dotnetdashboard.Application.Crm.GuestCrmService>();
builder.Services.AddScoped<Dotnetdashboard.Application.GuestRequests.GuestRequestService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Concierge.ConciergeService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Luggage.LuggageService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Laundry.LaundryService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Minibar.MinibarService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Restaurant.RoomServiceWorkflowService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Transport.TransportService>();
builder.Services.AddScoped<Dotnetdashboard.Application.FrontDesk.WakeUpCallService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Housekeeping.LostAndFoundService>();
builder.Services.AddScoped<Dotnetdashboard.Application.FrontDesk.SpecialOccasionService>();
builder.Services.AddScoped<Dotnetdashboard.Application.GuestRecovery.ComplaintService>();
builder.Services.AddSingleton<Dotnetdashboard.Application.Events.IHotelEventBus, Dotnetdashboard.Application.Events.HotelEventBus>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.GuestStayTimelineService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.OwnerDashboardService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.OwnerPortfolioService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.ManagerCommandCenterService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.ImmersiveRoomService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Reporting.ICommandCenterReadService, Dotnetdashboard.Application.Reporting.CommandCenterReadService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Operations.OperationalAttentionService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Operations.SupplierAutomationService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Booking.PropertyBookingEnhancementService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Booking.BookingHandoffService>();

// SharannOS Phase 4 Extended Luxury & Commercial Operations
builder.Services.AddScoped<Dotnetdashboard.Application.Wellness.SpaService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Wellness.SalonService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Valet.ValetParkingService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Recreation.RecreationService>();
builder.Services.AddScoped<Dotnetdashboard.Application.FrontDesk.ExecutiveLoungeService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Events.MiceService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Events.MiceAvService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Events.IBanquetService, Dotnetdashboard.Application.Events.BanquetService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Events.IEventMasterFolioService, Dotnetdashboard.Application.Events.EventMasterFolioService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Corporate.ICorporateAccountService, Dotnetdashboard.Application.Corporate.CorporateAccountService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Corporate.ICityLedgerService, Dotnetdashboard.Application.Corporate.CityLedgerService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Audit.INightAuditService, Dotnetdashboard.Application.Audit.NightAuditService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Audit.IBusinessDateService>(sp => (Dotnetdashboard.Application.Audit.IBusinessDateService)sp.GetRequiredService<Dotnetdashboard.Application.Audit.INightAuditService>());

// SharannOS F&B Dining & Room Service
builder.Services.AddScoped<Dotnetdashboard.Application.Dining.IMenuManagementService, Dotnetdashboard.Application.Dining.MenuManagementService>();

// SharannOS Central Hotel Automation & Communication Engine
builder.Services.AddHttpClient("WhatsAppClient");
builder.Services.AddScoped<Dotnetdashboard.Application.Automation.Email.IHotelEmailSender, Dotnetdashboard.Application.Automation.Email.SmtpHotelEmailSender>();
builder.Services.AddScoped<Dotnetdashboard.Application.Automation.WhatsApp.IWhatsAppSender, Dotnetdashboard.Application.Automation.WhatsApp.MetaWhatsAppSender>();
builder.Services.AddSingleton<Dotnetdashboard.Application.Automation.Templates.ITemplateEngine, Dotnetdashboard.Application.Automation.Templates.TemplateEngine>();
builder.Services.AddScoped<Dotnetdashboard.Application.Automation.Documents.IDocumentService, Dotnetdashboard.Application.Automation.Documents.DocumentService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Automation.Outbox.IAutomationOutboxService, Dotnetdashboard.Application.Automation.Outbox.AutomationOutboxService>();
builder.Services.AddScoped<Dotnetdashboard.Application.Automation.Engine.IAutomationEngine, Dotnetdashboard.Application.Automation.Engine.AutomationEngine>();
builder.Services.AddSignalR();
builder.Services.AddSingleton<Dotnetdashboard.Application.Realtime.IHotelRealtimePublisher, Dotnetdashboard.Application.Realtime.HotelRealtimePublisher>();
builder.Services.AddHostedService<Dotnetdashboard.Application.Automation.Background.AutomationBackgroundWorker>();
builder.Services.AddHostedService<Dotnetdashboard.Application.Reservations.InventoryHoldExpiryWorker>();

// SharannOS F&B Authorization Policies (Role-grounded + Claim-based)
builder.Services.AddAuthorization(options =>
{
    var diningPolicies = new[]
    {
        "Dining.Venue.Manage",
        "Dining.Menu.Manage",
        "Dining.Item.Edit",
        "Dining.Price.Edit",
        "Dining.Item.86",
        "Dining.Kds.Update",
        "Dining.Order.Create",
        "Dining.Order.Deliver",
        "Dining.Breakfast.View",
        "Dining.Breakfast.Charge"
    };

    foreach (var policyName in diningPolicies)
    {
        options.AddPolicy(policyName, policy =>
            policy.RequireAssertion(ctx =>
            {
                if (ctx.User.IsInRole("Admin") || ctx.User.HasClaim("Permission", policyName))
                    return true;

                return policyName switch
                {
                    "Dining.Venue.Manage" => ctx.User.IsInRole("Manager"),
                    "Dining.Menu.Manage" => ctx.User.IsInRole("Manager"),
                    "Dining.Item.Edit" => ctx.User.IsInRole("Manager"),
                    "Dining.Price.Edit" => ctx.User.IsInRole("Manager"),
                    "Dining.Item.86" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("KitchenChef") || ctx.User.IsInRole("FnbService"),
                    "Dining.Kds.Update" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("KitchenChef") || ctx.User.IsInRole("FnbService"),
                    "Dining.Order.Create" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("FnbService"),
                    "Dining.Order.Deliver" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("FnbService"),
                    "Dining.Breakfast.View" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("FnbService") || ctx.User.IsInRole("FrontDesk"),
                    "Dining.Breakfast.Charge" => ctx.User.IsInRole("Manager") || ctx.User.IsInRole("FnbService") || ctx.User.IsInRole("FrontDesk"),
                    _ => false
                };
            }));
    }
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/AdminAuth/Loginview"; // Redirect to your custom login path
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToAccessDenied = context =>
    {
        var attemptedUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
        context.Response.Redirect($"/AdminAuth/AccessDenied?returnUrl={Uri.EscapeDataString(attemptedUrl)}");
        return Task.CompletedTask;
    };
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});
Dotnetdashboard.Application.Authorization.HotelRbacRegistration.AddHotelRbacFoundation(builder.Services);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("staff-mobile-login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "SharannOS HotelBooking API",
        Version = "v1",
        Description = "REST API endpoints for SharannOS Hotel Operations & Webhooks"
    });

    options.DocInclusionPredicate((_, apiDesc) =>
    {
        var isApiController = apiDesc.ActionDescriptor.EndpointMetadata
            .OfType<Microsoft.AspNetCore.Mvc.ApiControllerAttribute>()
            .Any();
        return isApiController || (apiDesc.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) ?? false);
    });
});
builder.Services.AddHealthChecks()
    .AddCheck("application", () => HealthCheckResult.Healthy("Application pipeline is running."))
    .AddCheck<Dotnetdashboard.Application.Configuration.DatabaseHealthCheck>("database");
var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "SharannOS HotelBooking API v1");
        options.RoutePrefix = "swagger";
    });
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
    context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.TryAdd("X-Frame-Options", "SAMEORIGIN");
    context.Response.Headers.TryAdd("Content-Security-Policy", "frame-ancestors 'self'");
    await next();
});
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        var fileName = Path.GetFileName(context.File.PhysicalPath ?? context.File.Name);
        if (IsBlockedStaticFile(fileName))
        {
            context.Context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Context.Response.ContentLength = 0;
            context.Context.Response.Body = Stream.Null;
        }
    }
});

app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();
app.Use(Dotnetdashboard.Application.Authorization.HotelScopeFailure.HandleAsync);

app.MapControllerRoute(
    name: "root",
    pattern: "",
    defaults: new { controller = "AdminAuth", action = "Loginview" });

app.MapControllerRoute(
    name: "default",
    // Keep Dashboard links on /Dashboard: / is reserved for the login route above.
    pattern: "{controller}/{action=Index}/{id?}");
app.MapControllers();

app.MapHub<Dotnetdashboard.Application.Realtime.HotelOperationsHub>("/hubs/hotel-operations").RequireAuthorization();

app.MapHealthChecks("/health");
app.MapHealthChecks("/health/db", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Name == "database"
});

await Dotnetdashboard.Data.StartupDataSeeder.SeedDatabaseAsync(app.Services);

app.Run();

static bool IsBlockedStaticFile(string fileName)
{
    var extension = Path.GetExtension(fileName);
    return extension.Equals(".db", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".sqlite", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".sqlite3", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".log", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".bak", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".config", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) ||
           fileName.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ||
           fileName.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase);
}
