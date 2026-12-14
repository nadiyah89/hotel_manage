using Dotnetdashboard.Application.Identity;
using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace SharannOS.Tests;

/// <summary>
/// Phase 0.5 Automated Validation Pass:
/// Verifies Identity password policy enforcement and admin seeding behavior across:
/// 1. Fresh database with no admin user (valid password succeeds).
/// 2. Fresh database with missing password (fails fast with actionable instructions).
/// 3. Fresh database with invalid/short password (enforces 8-char policy, no leak).
/// 4. Existing admin user with old 6-char password, ResetPasswordOnStartup=false (starts cleanly).
/// 5. Existing admin user, ResetPasswordOnStartup=true, invalid password (fails policy).
/// 6. Existing admin user, ResetPasswordOnStartup=true, valid password (resets successfully).
/// </summary>
public class IdentitySeedingTests
{
    private static async Task<(ServiceProvider Services, SqliteConnection Connection)> CreateTestEnvironmentAsync(
        Dictionary<string, string?> configValues,
        Func<IServiceProvider, ApplicationDbContext, Task>? setupDb = null)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(b => b.AddDebug());

        services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseSqlite(connection);
        });

        services.AddIdentity<ApplicationUsers, IdentityRole>(options =>
        {
            options.Password.RequireDigit = false;
            options.Password.RequiredLength = 8;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequiredUniqueChars = 0;
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            if (setupDb != null)
            {
                await setupDb(scope.ServiceProvider, db);
            }
        }

        return (provider, connection);
    }

    [Fact]
    public async Task Case1_FreshDatabase_WithValidSeedPassword_CreatesAdminSuccessfully()
    {
        // Arrange: fresh DB, no admin, valid >=8 char password
        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:Email"] = "admin@hotel.local",
            ["AdminSeed:Name"] = "Hotel Admin",
            ["AdminSeed:Password"] = "SecureP@ss123"
        };
        var (services, connection) = await CreateTestEnvironmentAsync(config);
        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act
            var seededEmail = await AdminSeeder.SeedAsync(scope.ServiceProvider, conf);

            // Assert
            Assert.Equal("admin@hotel.local", seededEmail);
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
            var adminUser = await userManager.FindByEmailAsync("admin@hotel.local");
            Assert.NotNull(adminUser);
            Assert.Equal("Hotel Admin", adminUser.Name);
            Assert.True(await userManager.IsInRoleAsync(adminUser, "Admin"));
            Assert.True(await userManager.CheckPasswordAsync(adminUser, "SecureP@ss123"));
        }
    }

    [Fact]
    public async Task Case2_FreshDatabase_WithMissingPassword_ThrowsActionableConfigurationException()
    {
        // Arrange: fresh DB, no password configured
        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:Email"] = "admin@hotel.local",
            ["AdminSeed:Password"] = ""
        };
        var (services, connection) = await CreateTestEnvironmentAsync(config);
        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act & Assert
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => AdminSeeder.SeedAsync(scope.ServiceProvider, conf));

            Assert.Contains("STARTUP CONFIGURATION ERROR", ex.Message);
            Assert.Contains("dotnet user-secrets", ex.Message);
            Assert.Contains("AdminSeed__Password", ex.Message);
        }
    }

    [Fact]
    public async Task Case3_FreshDatabase_WithShortPassword_FailsPolicyWithoutLeakingPassword()
    {
        const string shortSecret = "123456";
        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:Email"] = "admin@hotel.local",
            ["AdminSeed:Password"] = shortSecret
        };
        var (services, connection) = await CreateTestEnvironmentAsync(config);
        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act & Assert: must fail minimum 8-char policy
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => AdminSeeder.SeedAsync(scope.ServiceProvider, conf));

            Assert.Contains("at least 8 characters", ex.Message);
            // CRITICAL: Ensure raw password is NOT leaked in exception text
            Assert.DoesNotContain(shortSecret, ex.Message);
        }
    }

    [Fact]
    public async Task Case4_ExistingDatabase_WithOld6CharPassword_StartsCleanlyWithoutSeedPassword()
    {
        // Arrange: existing admin with legacy 6-char password already hashed in DB
        const string existingEmail = "legacyadmin@hotel.local";
        const string oldPassword = "123456";

        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:ResetPasswordOnStartup"] = "false"
            // No AdminSeed:Password configured!
        };

        var (services, connection) = await CreateTestEnvironmentAsync(config, async (sp, db) =>
        {
            var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
            await roleManager.CreateAsync(new IdentityRole("Admin"));

            var userManager = sp.GetRequiredService<UserManager<ApplicationUsers>>();
            var existingUser = new ApplicationUsers
            {
                UserName = existingEmail,
                Email = existingEmail,
                EmailConfirmed = true,
                status = "1",
                Name = "Legacy Admin"
            };
            // Directly hash old password to simulate existing database record
            var passwordHasher = sp.GetRequiredService<IPasswordHasher<ApplicationUsers>>();
            existingUser.PasswordHash = passwordHasher.HashPassword(existingUser, oldPassword);
            db.Users.Add(existingUser);
            await db.SaveChangesAsync();

            await userManager.AddToRoleAsync(existingUser, "Admin");
        });

        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act: startup must succeed cleanly without needing a seed password
            var seededEmail = await AdminSeeder.SeedAsync(scope.ServiceProvider, conf);

            // Assert
            Assert.Equal(existingEmail, seededEmail);
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
            var user = await userManager.FindByEmailAsync(existingEmail);
            Assert.NotNull(user);
            // Verify old 6-char password still validates for login
            Assert.True(await userManager.CheckPasswordAsync(user, oldPassword));
        }
    }

    [Fact]
    public async Task Case5_ExistingDatabase_WhenResetPasswordTrue_AndInvalidPassword_ThrowsPolicyException()
    {
        const string existingEmail = "admin@hotel.local";
        const string invalidNewPassword = "short"; // < 8 characters

        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:Email"] = existingEmail,
            ["AdminSeed:Password"] = invalidNewPassword,
            ["AdminSeed:ResetPasswordOnStartup"] = "true"
        };

        var (services, connection) = await CreateTestEnvironmentAsync(config, async (sp, db) =>
        {
            var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
            await roleManager.CreateAsync(new IdentityRole("Admin"));

            var userManager = sp.GetRequiredService<UserManager<ApplicationUsers>>();
            var user = new ApplicationUsers
            {
                UserName = existingEmail,
                Email = existingEmail,
                EmailConfirmed = true,
                status = "1",
                Name = "Existing Admin",
                LockoutEnabled = true,
                LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(15),
                AccessFailedCount = 5
            };
            var passwordHasher = sp.GetRequiredService<IPasswordHasher<ApplicationUsers>>();
            user.PasswordHash = passwordHasher.HashPassword(user, "OldValidPass123");
            db.Users.Add(user);
            await db.SaveChangesAsync();
            await userManager.AddToRoleAsync(user, "Admin");
        });

        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act & Assert
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => AdminSeeder.SeedAsync(scope.ServiceProvider, conf));

            Assert.Contains("at least 8 characters", ex.Message);
            Assert.DoesNotContain(invalidNewPassword, ex.Message);
        }
    }

    [Fact]
    public async Task Case6_ExistingDatabase_WhenResetPasswordTrue_AndValidPassword_ResetsSuccessfully()
    {
        const string existingEmail = "admin@hotel.local";
        const string oldPassword = "OldValidPass123";
        const string newValidPassword = "NewStrongPassword2026!";

        var config = new Dictionary<string, string?>
        {
            ["AdminSeed:Email"] = existingEmail,
            ["AdminSeed:Password"] = newValidPassword,
            ["AdminSeed:ResetPasswordOnStartup"] = "true"
        };

        var (services, connection) = await CreateTestEnvironmentAsync(config, async (sp, db) =>
        {
            var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
            await roleManager.CreateAsync(new IdentityRole("Admin"));

            var userManager = sp.GetRequiredService<UserManager<ApplicationUsers>>();
            var user = new ApplicationUsers
            {
                UserName = existingEmail,
                Email = existingEmail,
                EmailConfirmed = true,
                status = "1",
                Name = "Existing Admin"
            };
            var passwordHasher = sp.GetRequiredService<IPasswordHasher<ApplicationUsers>>();
            user.PasswordHash = passwordHasher.HashPassword(user, oldPassword);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            await userManager.AddToRoleAsync(user, "Admin");
        });

        await using (connection)
        await using (services)
        {
            using var scope = services.CreateScope();
            var conf = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            // Act
            var seededEmail = await AdminSeeder.SeedAsync(scope.ServiceProvider, conf);

            // Assert
            Assert.Equal(existingEmail, seededEmail);
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUsers>>();
            var user = await userManager.FindByEmailAsync(existingEmail);
            Assert.NotNull(user);
            // Old password should now fail
            Assert.False(await userManager.CheckPasswordAsync(user, oldPassword));
            // New password must succeed
            Assert.True(await userManager.CheckPasswordAsync(user, newValidPassword));
            Assert.Equal(0, await userManager.GetAccessFailedCountAsync(user));
            Assert.Null(await userManager.GetLockoutEndDateAsync(user));
        }
    }
}
