using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Controllers;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Xunit;

namespace SharannOS.Tests;

public class PropertyModuleConfigurationTests
{
    private static async Task<(ApplicationDbContext Context, PropertyConfigurationService ConfigService)> CreateTestStackAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new ApplicationDbContext(options);
        await context.Database.EnsureCreatedAsync();

        // Ensure default settings exist
        var settings = new PropertyFeatureSettings
        {
            PropertyId = 1,
            PropertyName = "Sharann Luxury Palace",
            EnablePmsCore = true,
            EnableHousekeeping = true,
            EnableFolioLedger = true,
            EnableValetParking = false,
            EnableSpaModule = false,
            EnableSalonModule = false,
            EnableFitnessPool = false,
            EnableBanquets = false,
            EnableMiceModule = false,
            EnableConcierge = true,
            EnableBellDesk = true,
            EnableLaundryService = true,
            EnableTransportService = true,
            EnableGuestRequests = true
        };
        context.PropertyFeatureSettings.Add(settings);
        await context.SaveChangesAsync();

        var configService = new PropertyConfigurationService(context, null);
        return (context, configService);
    }

    [Fact]
    public async Task UpdateSettings_RepairsCoreFlagsFromEarlierWizardSaves()
    {
        var (context, configService) = await CreateTestStackAsync();
        var settings = await configService.GetSettingsAsync(1);
        settings.EnablePmsCore = false;
        settings.EnableHousekeeping = false;
        settings.EnableFolioLedger = false;
        settings.EnableGuestCrm = false;
        await context.SaveChangesAsync();

        await configService.UpdateSettingsAsync(settings);

        var saved = await context.PropertyFeatureSettings.AsNoTracking().SingleAsync(s => s.PropertyId == 1);
        Assert.True(saved.EnablePmsCore);
        Assert.True(saved.EnableHousekeeping);
        Assert.True(saved.EnableFolioLedger);
        Assert.True(saved.EnableGuestCrm);
    }

    [Fact]
    public async Task UpdateModules_AsAdmin_UpdatesAndPersistsFullyEnforcedFlags()
    {
        var (context, configService) = await CreateTestStackAsync();

        var controller = new ProfileController(context, configService);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "AdminUser"),
            new Claim(ClaimTypes.Role, "Admin")
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };

        var updateModel = new PropertyFeatureSettings
        {
            PropertyId = 1,
            EnableValetParking = true,
            EnableSpaModule = true,
            EnableSalonModule = true,
            EnableFitnessPool = true,
            EnableBanquets = true,
            EnableMiceModule = true,
            EnableConcierge = false,
            EnableBellDesk = false,
            EnableLaundryService = false,
            EnableTransportService = false,
            EnableGuestRequests = false
        };

        var result = await controller.UpdateModules(updateModel);

        var redirectResult = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirectResult.ActionName);

        // Verify persisted state in database
        var persisted = await configService.GetSettingsAsync(1);
        Assert.True(persisted.EnableValetParking);
        Assert.True(persisted.EnableSpaModule);
        Assert.True(persisted.EnableSalonModule);
        Assert.True(persisted.EnableFitnessPool);
        Assert.True(persisted.EnableBanquets);
        Assert.True(persisted.EnableMiceModule);
        Assert.False(persisted.EnableConcierge);
        Assert.False(persisted.EnableBellDesk);
        Assert.False(persisted.EnableLaundryService);
        Assert.False(persisted.EnableTransportService);
        Assert.False(persisted.EnableGuestRequests);

        // Verify Core modules were NOT modified (remain true)
        Assert.True(persisted.EnablePmsCore);
        Assert.True(persisted.EnableHousekeeping);
        Assert.True(persisted.EnableFolioLedger);
    }

    [Fact]
    public async Task UpdateModules_AjaxRequest_ReturnsJsonSuccess()
    {
        var (context, configService) = await CreateTestStackAsync();

        var controller = new ProfileController(context, configService);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "AdminUser"),
            new Claim(ClaimTypes.Role, "Admin")
        }, "TestAuth"));

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var updateModel = new PropertyFeatureSettings
        {
            PropertyId = 1,
            EnableValetParking = true
        };

        var result = await controller.UpdateModules(updateModel);

        var jsonResult = Assert.IsType<JsonResult>(result);
        var successProp = jsonResult.Value?.GetType().GetProperty("success");
        Assert.NotNull(successProp);
        var isSuccess = (bool)successProp.GetValue(jsonResult.Value)!;
        Assert.True(isSuccess);

        var persisted = await configService.GetSettingsAsync(1);
        Assert.True(persisted.EnableValetParking);
    }

    [Fact]
    public async Task Index_LoadsAuthoritativeSettingsIntoViewBag()
    {
        var (context, configService) = await CreateTestStackAsync();

        var controller = new ProfileController(context, configService);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        var result = await controller.Index();

        var viewResult = Assert.IsType<ViewResult>(result);
        var bagSettings = Assert.IsType<PropertyFeatureSettings>(viewResult.ViewData["FeatureSettings"]);
        Assert.Equal(1, bagSettings.PropertyId);
        Assert.False(bagSettings.EnableValetParking);
        Assert.True(bagSettings.EnablePmsCore);
    }
}
