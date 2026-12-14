using Dotnetdashboard;
using Dotnetdashboard.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace SharannOS.Tests;

public class UiCompletenessTests
{
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "SharannOS.Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public string EnvironmentName { get; set; } = "Development";
        public string WebRootPath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task FoodMenuSeeder_UsesRealImagesOrDistinctCategoryFallbacks()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options);
        await db.Database.EnsureCreatedAsync();

        var root = FindProjectRoot();
        await FoodMenuTaxonomySeeder.SeedAsync(db, new TestEnvironment
        {
            ContentRootPath = root,
            WebRootPath = Path.Combine(root, "wwwroot")
        });

        var items = await db.FoodItems.AsNoTracking().OrderBy(i => i.Name).ToListAsync();
        Assert.Equal(36, items.Count);
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(item.ImagePath)));

        Assert.Equal("/uploads/food/paneer-tikka.jpg", items.Single(i => i.Name == "Paneer Tikka").ImagePath);
        Assert.DoesNotContain(items, item => item.ImagePath.EndsWith($"{Slugify(item.Name)}.svg", StringComparison.OrdinalIgnoreCase));

        var fallbackItems = items.Where(i => i.ImagePath.Contains("/uploads/food/fallbacks/", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(fallbackItems.Count >= 20);
        Assert.True(fallbackItems.Select(i => i.ImagePath).Distinct().Count() >= 6);
    }

    [Fact]
    public void GuestPortalMarkup_ProvidesSafeImageFallbacksDetailedCartAndBottomNavState()
    {
        var access = File.ReadAllText(Path.Combine(FindProjectRoot(), "Views", "GuestPortal", "Access.cshtml"));

        Assert.Contains("data-fallback-src", access);
        Assert.Contains("loading=\"lazy\"", access);
        Assert.Contains("decoding=\"async\"", access);
        Assert.Contains("guestCartSubtotal", access);
        Assert.Contains("guest-cart-line", access);
        Assert.Contains("Taxes &amp; charges", access);
        Assert.Contains("data-nav-target=\"home\"", access);
        Assert.Contains("data-nav-target=\"stay\"", access);
        Assert.Contains("IntersectionObserver", access);
        Assert.Contains("BadgeClass(request.Status)", access);
        Assert.DoesNotContain("guest-badge ready\">@request.Status", access);
    }

    [Fact]
    public void InvalidQrView_IsPremiumAndDoesNotExposeSensitiveInternals()
    {
        var invalid = File.ReadAllText(Path.Combine(FindProjectRoot(), "Views", "GuestPortal", "Invalid.cshtml"));

        Assert.Contains("guest-invalid-shell", invalid);
        Assert.Contains("Front Desk", invalid);
        Assert.Contains("retired, expired, or malformed", invalid);
        Assert.DoesNotContain("RoomId", invalid);
        Assert.DoesNotContain("CheckInId", invalid);
        Assert.DoesNotContain("Exception", invalid);
        Assert.DoesNotContain("StackTrace", invalid);
    }

    [Fact]
    public void GuestPortalCss_CoversStableFoodMediaServiceCardsAndAuthoritativeStatuses()
    {
        var css = File.ReadAllText(Path.Combine(FindProjectRoot(), "wwwroot", "css", "sharannos-guest-portal.css"));

        Assert.Contains("aspect-ratio", css);
        Assert.Contains(".guest-food-media", css);
        Assert.Contains(".guest-service-grid", css);
        Assert.Contains(".guest-spa-card", css);
        Assert.Contains(".guest-bottom-nav a.active", css);

        foreach (var statusClass in new[] { ".guest-badge.new", ".guest-badge.acknowledged", ".guest-badge.assigned", ".guest-badge.inprogress", ".guest-badge.escalated", ".guest-badge.completed", ".guest-badge.cancelled" })
        {
            Assert.Contains(statusClass, css);
        }
    }

    [Fact]
    public void GuestPortalV2Markup_CoversStayTimelineConciergeAndDisabledValet()
    {
        var access = File.ReadAllText(Path.Combine(FindProjectRoot(), "Views", "GuestPortal", "Access.cshtml"));

        Assert.Contains("id=\"stay\"", access);
        Assert.Contains("guest-stay-grid", access);
        Assert.Contains("activeRequestCount", access);
        Assert.Contains("activeOrderCount", access);
        Assert.Contains("guest-concierge-options", access);
        Assert.Contains("!Model.Settings.EnableValetParking", access);
        Assert.Contains("guest-disabled-service", access);
        Assert.Contains("guest-request-timeline", access);
        Assert.Contains("TimelineStepClass(request.Status", access);
        Assert.DoesNotContain("<strong>#@request.Id", access);
    }

    [Fact]
    public void SharedExperienceCss_CoversLuxuryStatesSkeletonReducedMotionAndSidebarDisabledLabels()
    {
        var root = FindProjectRoot();
        var guestCss = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-guest-portal.css"));
        var operationsCss = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-operations.css"));
        var shellCss = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-shell.css"));
        var sidebar = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_AdminSidebar.cshtml"));

        Assert.Contains(".guest-my-stay", guestCss);
        Assert.Contains(".guest-request-timeline", guestCss);
        Assert.Contains(".guest-concierge-options", guestCss);
        Assert.Contains("prefers-reduced-motion", guestCss);
        Assert.Contains(".sh-priority-critical", operationsCss);
        Assert.Contains(".sh-priority-attention", operationsCss);
        Assert.Contains(".sh-priority-ready", operationsCss);
        Assert.Contains(".sh-skeleton", operationsCss);
        Assert.Contains("prefers-reduced-motion", operationsCss);
        Assert.Contains(".sh-nav-state-note", shellCss);
        Assert.Contains("sh-nav-muted-label", sidebar);
        Assert.DoesNotContain("style=\"opacity", sidebar);
    }

    [Fact]
    public void PwaReadiness_UsesInstallableManifestAndConservativeServiceWorker()
    {
        var root = FindProjectRoot();
        var manifest = File.ReadAllText(Path.Combine(root, "wwwroot", "site.webmanifest"));
        var serviceWorker = File.ReadAllText(Path.Combine(root, "wwwroot", "service-worker.js"));
        var offline = File.ReadAllText(Path.Combine(root, "wwwroot", "offline.html"));
        var pwaJs = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "sharannos-pwa.js"));

        Assert.Contains("\"start_url\": \"/AdminAuth/Loginview?source=pwa\"", manifest);
        Assert.Contains("\"scope\": \"/\"", manifest);
        Assert.Contains("\"display\": \"standalone\"", manifest);
        Assert.Contains("\"purpose\": \"any maskable\"", manifest);
        Assert.Contains("\"shortcuts\"", manifest);
        Assert.Contains("NEVER_CACHE_PATHS", serviceWorker);
        Assert.Contains("'/Finance/'", serviceWorker);
        Assert.Contains("'/GuestPortal/OrderFood'", serviceWorker);
        Assert.Contains("'/GuestPortal/RequestService'", serviceWorker);
        Assert.Contains("'/NightAudit'", serviceWorker);
        Assert.Contains("caches.match('/offline.html')", serviceWorker);
        Assert.Contains("Connection unavailable", offline);
        Assert.Contains("navigator.serviceWorker.register('/service-worker.js'", pwaJs);
        Assert.Contains("sh-offline-banner", pwaJs);
    }

    [Fact]
    public void MobileShell_ProvidesSafeAreasBottomNavigationAndPropertyWebsiteBoundary()
    {
        var root = FindProjectRoot();
        var adminLayout = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_AdminLayout.cshtml"));
        var guestLayout = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_GuestLayout.cshtml"));
        var loginLayout = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_LoginLayout.cshtml"));
        var shellCss = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-shell.css"));
        var shellJs = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "sharannos-shell.js"));
        var sidebar = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_AdminSidebar.cshtml"));

        Assert.Contains("viewport-fit=cover", adminLayout);
        Assert.Contains("viewport-fit=cover", guestLayout);
        Assert.Contains("viewport-fit=cover", loginLayout);
        Assert.Contains("sh-mobile-tabbar", adminLayout);
        Assert.Contains("shMobileMoreBtn", adminLayout);
        Assert.Contains("sharannos-pwa.js", adminLayout);
        Assert.Contains("sharannos-pwa.js", guestLayout);
        Assert.Contains("sharannos-pwa.js", loginLayout);
        Assert.Contains("env(safe-area-inset-bottom)", shellCss);
        Assert.Contains(".sh-mobile-tabbar", shellCss);
        Assert.Contains("mobileMoreBtn", shellJs);
        Assert.Contains("CompanyProfiles.AsNoTracking", sidebar);
        Assert.Contains("Hotel Website", sidebar);
        Assert.Contains("rel=\"noopener noreferrer\"", sidebar);
    }

    [Fact]
    public void DevelopmentConfig_DoesNotCommitAdminSeedPassword()
    {
        var developmentConfig = File.ReadAllText(Path.Combine(FindProjectRoot(), "appsettings.Development.json"));

        Assert.Contains("\"Email\": \"admin@hotel.local\"", developmentConfig);
        Assert.DoesNotContain("\"Password\"", developmentConfig);
        Assert.DoesNotContain("AdminPassword123!", developmentConfig);
    }

    [Fact]
    public void DeepAuditRepair_QrDirectoryGroupsAndSearchControlsAreAccessible()
    {
        var root = FindProjectRoot();
        var qrDirectory = File.ReadAllText(Path.Combine(root, "Views", "GuestPortal", "QrDirectory.cshtml"));
        var qrViewModel = File.ReadAllText(Path.Combine(root, "ViewModels", "GuestPortal", "GuestPortalViewModels.cs"));
        var qrController = File.ReadAllText(Path.Combine(root, "Controllers", "GuestPortalController.cs"));
        var omniSearch = File.ReadAllText(Path.Combine(root, "Views", "Dashboard", "_OmniSearchModal.cshtml"));

        Assert.Contains("Smart QR Access", qrDirectory);
        Assert.Contains("data-qr-family=\"RoomGuestServices\"", qrDirectory);
        Assert.Contains("data-qr-family=\"RestaurantDining\"", qrDirectory);
        Assert.Contains("data-qr-family=\"HotelInformation\"", qrDirectory);
        Assert.Contains("Print Room QR Batch", qrDirectory);
        Assert.Contains("Room QR Management", qrDirectory);
        Assert.DoesNotContain("data-service-code=\"@svc.ServiceCode\"", qrDirectory);
        Assert.DoesNotContain("SERVICE QRs", qrDirectory);
        Assert.DoesNotContain("Hotel Website</", qrDirectory);
        Assert.Contains("HotelWebsiteUrl", qrViewModel);
        Assert.Contains("RoomQrReadyCount", qrViewModel);
        Assert.Contains("DuplicatePayloadCount", qrViewModel);
        Assert.Contains("VenueQrs", qrViewModel);
        Assert.Contains("PublicQrs", qrViewModel);
        Assert.Contains("ActiveVenueCount", qrViewModel);
        Assert.Contains("ActiveTableCount", qrViewModel);
        Assert.Contains("PrintRoomQrBatch", qrController);
        Assert.Contains("DiningVenues.AsNoTracking()", qrController);
        Assert.Contains("DiningTables", qrController);
        Assert.Contains("aria-label=\"Search rooms, guests, reservations, and folios\"", omniSearch);
    }

    [Fact]
    public void PremiumFnbV3_SurfacesContextualQrMediaLedgerAndDistinctOrderSources()
    {
        var root = FindProjectRoot();
        var menuView = File.ReadAllText(Path.Combine(root, "Views", "FoodMenu", "Index.cshtml"));
        var ordersView = File.ReadAllText(Path.Combine(root, "Views", "FoodOrders", "Index.cshtml"));
        var irdView = File.ReadAllText(Path.Combine(root, "Views", "FoodOrders", "Ird.cshtml"));
        var kdsView = File.ReadAllText(Path.Combine(root, "Views", "FoodOrders", "Kds.cshtml"));
        var menuController = File.ReadAllText(Path.Combine(root, "Controllers", "FoodMenuController.cs"));
        var ordersController = File.ReadAllText(Path.Combine(root, "Controllers", "FoodOrdersController.cs"));
        var kdsVm = File.ReadAllText(Path.Combine(root, "ViewModels", "Dining", "KdsViewModels.cs"));

        Assert.Contains("Preview Guest Menu", menuView);
        Assert.Contains("Venue QR", menuView);
        Assert.Contains("Real dish photographs", menuView);
        Assert.Contains("Fallback images", menuView);
        Assert.Contains("SelectedVenueTables", menuView);
        Assert.Contains("GuestServiceQrRegistry.Table", menuController);
        Assert.Contains("IsRealDishPhoto", menuController);
        Assert.Contains("PropertyOwnedPhotographsCount", menuController);

        Assert.Contains("Room / Venue / Table", ordersView);
        Assert.Contains("sh-order-source-pill", ordersView);
        Assert.Contains("order.TableNumber", ordersView);
        Assert.Contains("order.OrderSource", ordersView);

        Assert.Contains("SourceHeader", kdsVm);
        Assert.Contains("SourceDetail", kdsVm);
        Assert.Contains("IN-ROOM DINING", kdsVm);
        Assert.Contains("sh-ticket-source-band", kdsView);
        Assert.Contains("sh-ticket-source-@ticket.SourceCssClass", kdsView);

        Assert.Contains(".Where(t => t.IsInRoomDining)", ordersController);
        Assert.Contains("@t.SourceHeader &bull; @t.SourceDetail", irdView);
    }

    [Fact]
    public void Phase5LuxuryUxFoundation_LoadsSharedPolishLayerAndRoleAwareShell()
    {
        var root = FindProjectRoot();
        var adminLayout = File.ReadAllText(Path.Combine(root, "Views", "Shared", "_AdminLayout.cshtml"));
        var phase5Css = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-phase5-luxury-ux.css"));

        Assert.Contains("sharannos-phase5-luxury-ux.css", adminLayout);
        Assert.Contains("User.IsInRole(\"SharannOSSuperAdmin\")", adminLayout);
        Assert.Contains("User.IsInRole(\"ClientAdmin\")", adminLayout);
        Assert.Contains("tenantShellContext?.PropertyName", adminLayout);
        Assert.DoesNotContain("<span class=\"sh-popover-property\">Sharann Luxury Palace</span>", adminLayout);

        Assert.Contains("--sh-workspace-max", phase5Css);
        Assert.Contains(".sh-automation-page", phase5Css);
        Assert.Contains(".sh-res-table", phase5Css);
        Assert.Contains(".sh-notification-popover", phase5Css);
        Assert.Contains("@media (max-width: 767px)", phase5Css);
        Assert.Contains("prefers-reduced-motion", phase5Css);
    }

    [Fact]
    public void Phase5BProjectHygiene_ExcludesOnlyKnownExternalCheckouts()
    {
        var root = FindProjectRoot();
        var projectFile = File.ReadAllText(Path.Combine(root, "Dotnetdashboard.csproj"));
        var phase5Css = File.ReadAllText(Path.Combine(root, "wwwroot", "css", "sharannos-phase5-luxury-ux.css"));

        Assert.Contains("GICore-V2\\**", projectFile);
        Assert.Contains("Follocia-Footwear\\**", projectFile);
        Assert.Contains("SharannOS.Tests\\**", projectFile);
        Assert.DoesNotContain("Views\\**", projectFile);
        Assert.DoesNotContain("Controllers\\**", projectFile);
        Assert.DoesNotContain("Application\\**", projectFile);
        Assert.DoesNotContain("Domain\\**", projectFile);

        Assert.Contains(".sh-table-wrap .sh-ops-table td::before", phase5Css);
        Assert.Contains(".sh-automation-page .d-md-none", phase5Css);
        Assert.Contains(".sh-res-table th:first-child", phase5Css);
        Assert.Contains("max-height: calc(100dvh - 32px)", phase5Css);
    }

    private static string FindProjectRoot()
    {
        var current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current != null && !File.Exists(Path.Combine(current.FullName, "Dotnetdashboard.csproj")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new DirectoryNotFoundException("Could not locate Dotnetdashboard.csproj.");
    }

    private static string Slugify(string value)
    {
        var chars = value.ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }
}
