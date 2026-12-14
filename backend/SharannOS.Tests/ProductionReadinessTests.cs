using Dotnetdashboard.Application.Configuration;
using Dotnetdashboard.Application.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SharannOS.Tests;

public class ProductionReadinessTests
{
    private sealed class FakeEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "SharannOS.Tests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void ProductionReadinessValidator_BlocksDevelopmentFallbacksInProduction()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["ConnectionStrings:DefaultConnection"] = "",
                ["GuestPortal:PublicBaseUrl"] = "http://localhost:5068",
                ["GuestPortal:AllowDevelopmentLanFallback"] = "true",
                ["DataProtection:KeyRingPath"] = "",
                ["AdminSeed:ResetPasswordOnStartup"] = "true"
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ProductionReadinessValidator.Validate(configuration, new FakeEnvironment(Environments.Production)));

        Assert.Contains("Database:Provider=SqlServer", ex.Message);
        Assert.Contains("HTTPS public domain", ex.Message);
        Assert.Contains("DataProtection:KeyRingPath", ex.Message);
        Assert.Contains("ResetPasswordOnStartup", ex.Message);
    }

    [Fact]
    public void ProductionReadinessValidator_AllowsCompleteProductionConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "SqlServer",
                ["ConnectionStrings:DefaultConnection"] = "Server=sql-prod;Database=SharannOS;Encrypt=True;",
                ["GuestPortal:PublicBaseUrl"] = "https://guests.sharannos.example",
                ["GuestPortal:AllowDevelopmentLanFallback"] = "false",
                ["GuestPortal:DurableQrSigningKey"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                ["DataProtection:KeyRingPath"] = "D:\\SharannOS\\DataProtectionKeys",
                ["AdminSeed:ResetPasswordOnStartup"] = "false",
                ["Payments:Cashfree:Enabled"] = "false"
            })
            .Build();

        ProductionReadinessValidator.Validate(configuration, new FakeEnvironment(Environments.Production));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("SharannOS.GuestPortal.DurablePhysicalQr.v1")]
    [InlineData(" SharannOS.GuestPortal.DurablePhysicalQr.v1 ")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ProductionRejectsMissingDefaultOrObviouslyWeakQrKey(string? key)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GuestPortal:DurableQrSigningKey"] = key
        }).Build();
        var error = Assert.Throws<InvalidOperationException>(() =>
            ProductionReadinessValidator.Validate(configuration, new FakeEnvironment(Environments.Production)));
        Assert.Contains("GuestPortal:DurableQrSigningKey", error.Message);
    }

    [Fact]
    public async Task AdminSeeder_BlocksPasswordResetInProductionBeforeMutation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSeed:Email"] = "admin@example.com",
                ["AdminSeed:Password"] = "NotAProductionSecret123!",
                ["AdminSeed:ResetPasswordOnStartup"] = "true"
            })
            .Build();

        var services = new ServiceCollection().BuildServiceProvider();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AdminSeeder.SeedAsync(
                services,
                configuration,
                NullLogger.Instance,
                new FakeEnvironment(Environments.Production)));

        Assert.Contains("must never be enabled in Production", ex.Message);
    }
}
