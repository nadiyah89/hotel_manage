using Dotnetdashboard.Application.Booking;
using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Data;
using Dotnetdashboard.Domain.Configuration;
using Dotnetdashboard.Domain.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SharannOS.Tests;

public class BookingEnhancementConfigurationTests
{
    [Fact]
    public async Task CodesAreUniquePerPropertyAndCannotChangeAfterCreation()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var tenant = new Tenant { TenantCode = "ADDONS", Name = "Add-on tests" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var firstHotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "A1", Name = "First" };
        var secondHotel = new HotelProperty { TenantId = tenant.Id, PropertyCode = "A2", Name = "Second" };
        db.HotelProperties.AddRange(firstHotel, secondHotel);
        await db.SaveChangesAsync();
        var service = new PropertyBookingEnhancementService(db, new PropertyConfigurationService(db));

        var original = await service.SaveEnhancementAsync(Valid(firstHotel.Id, "BREAKFAST_TEST"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveEnhancementAsync(Valid(firstHotel.Id, "breakfast_test")));
        await service.SaveEnhancementAsync(Valid(secondHotel.Id, "BREAKFAST_TEST"));
        Assert.Equal(2, await db.PropertyBookingEnhancements.CountAsync());

        var changedCode = Valid(firstHotel.Id, "RENAMED_CODE");
        changedCode.Id = original.Id;
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveEnhancementAsync(changedCode));
        Assert.Equal("BREAKFAST_TEST", original.Code);
    }

    [Theory]
    [InlineData("None", "EnableSpaModule", false, "FixedPerBooking", 500, 0.18)]
    [InlineData("Spa", "EnableTransportService", false, "FixedPerBooking", 500, 0.18)]
    [InlineData("None", null, true, "ComplimentaryOrRequest", 500, 0.18)]
    [InlineData("None", null, true, "FixedPerBooking", -1, 0.18)]
    [InlineData("None", null, true, "FixedPerBooking", 500, 1.1)]
    public async Task InvalidPricingAndHandoffSettingsAreRejected(
        string handoff, string? feature, bool guaranteed, string pricing, double price, double taxRate)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var tenant = new Tenant { TenantCode = "INVALID", Name = "Invalid add-on test" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var property = new HotelProperty { TenantId = tenant.Id, PropertyCode = "P1", Name = "Property" };
        db.HotelProperties.Add(property);
        await db.SaveChangesAsync();
        var service = new PropertyBookingEnhancementService(db, new PropertyConfigurationService(db));
        var input = Valid(property.Id, "TEST_ADDON");
        input.OperationalHandoffType = handoff;
        input.DependentFeatureFlag = feature;
        input.IsGuaranteed = guaranteed;
        input.PricingType = pricing;
        input.Price = (decimal)price;
        input.TaxRate = (decimal)taxRate;

        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveEnhancementAsync(input));
        Assert.Empty(await db.PropertyBookingEnhancements.ToListAsync());
    }

    private static PropertyBookingEnhancement Valid(int propertyId, string code) => new()
    {
        PropertyId = propertyId,
        Code = code,
        DisplayName = "Test add-on",
        Category = BookingEnhancementCategory.General,
        PricingType = BookingEnhancementPricingType.FixedPerBooking,
        Price = 500m,
        TaxRate = 0.18m,
        IsGuaranteed = true,
        OperationalHandoffType = BookingEnhancementHandoffType.None
    };
}
