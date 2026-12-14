using Dotnetdashboard.Data;
using Dotnetdashboard.Models;
using Dotnetdashboard.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dotnetdashboard.Application.Identity;

/// <summary>
/// Authoritative seed coordinator for Identity roles and administrator credentials.
/// Enforces secure configuration without hardcoded fallbacks.
/// </summary>
public static class AdminSeeder
{
    public static async Task<string> SeedAsync(
        IServiceProvider services,
        IConfiguration configuration,
        ILogger? logger = null,
        IHostEnvironment? env = null)
    {
        var resetAdminPassword = configuration.GetValue<bool>("AdminSeed:ResetPasswordOnStartup");
        if (env?.IsProduction() == true && resetAdminPassword)
        {
            throw new InvalidOperationException(
                "[SharannOS] STARTUP CONFIGURATION ERROR: AdminSeed:ResetPasswordOnStartup must never be enabled in Production.");
        }

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var authoritativeRoles = HotelRoles.All;

        foreach (var role in authoritativeRoles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUsers>>();

        var configuredEmail = configuration["AdminSeed:Email"];
        ApplicationUsers? adminUser = null;

        if (!string.IsNullOrWhiteSpace(configuredEmail))
        {
            adminUser = await userManager.FindByEmailAsync(configuredEmail);
        }
        else
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            adminUser = admins.FirstOrDefault();
        }

        var adminEmail = adminUser?.Email ?? (string.IsNullOrWhiteSpace(configuredEmail) ? "admin@sharannos.local" : configuredEmail);
        var adminName = configuration["AdminSeed:Name"] ?? adminUser?.Name ?? "Admin";
        var adminPassword = configuration["AdminSeed:Password"];

        if (adminUser == null)
        {
            if (string.IsNullOrWhiteSpace(adminPassword))
            {
                throw new InvalidOperationException(
                    "[SharannOS] STARTUP CONFIGURATION ERROR: No administrator account exists and no secure seed password is configured.\n" +
                    "To seed the initial admin account, configure 'AdminSeed:Password':\n" +
                    "  - Development: run 'dotnet user-secrets set \"AdminSeed:Password\" \"<StrongPasswordHere>\"'\n" +
                    "  - Production: set environment variable 'AdminSeed__Password=<StrongPasswordHere>'\n" +
                    "The password must meet the password policy (minimum 8 characters).");
            }

            adminUser = new ApplicationUsers
            {
                Name = adminName,
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                status = "1"
            };

            var createResult = await userManager.CreateAsync(adminUser, adminPassword);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "[SharannOS] Unable to create the initial admin user: " +
                    string.Join("; ", createResult.Errors.Select(e => e.Description)) +
                    " — Verify that AdminSeed:Password meets the configured password policy (minimum 8 characters).");
            }

            logger?.LogInformation("[SharannOS] Initial admin user '{Email}' created successfully.", adminEmail);
        }
        else
        {
            var needsUpdate = false;
            if (!string.IsNullOrWhiteSpace(configuredEmail) && adminUser.UserName != configuredEmail)
            {
                adminUser.UserName = configuredEmail;
                adminUser.Email = configuredEmail;
                needsUpdate = true;
            }
            if (configuration["AdminSeed:Name"] != null && adminUser.Name != adminName)
            {
                adminUser.Name = adminName;
                needsUpdate = true;
            }
            if (adminUser.status == "0")
            {
                adminUser.status = "1";
                needsUpdate = true;
            }
            if (needsUpdate)
            {
                await userManager.UpdateAsync(adminUser);
            }
        }

        if (resetAdminPassword)
        {
            if (string.IsNullOrWhiteSpace(adminPassword))
            {
                throw new InvalidOperationException(
                    "[SharannOS] STARTUP CONFIGURATION ERROR: 'AdminSeed:ResetPasswordOnStartup' is enabled, but 'AdminSeed:Password' is not configured.\n" +
                    "Set 'AdminSeed:Password' via user-secrets (dev) or environment variable 'AdminSeed__Password' (prod).");
            }

            var passwordAlreadyCorrect = await userManager.CheckPasswordAsync(adminUser, adminPassword);
            if (!passwordAlreadyCorrect)
            {
                var resetToken = await userManager.GeneratePasswordResetTokenAsync(adminUser);
                var resetResult = await userManager.ResetPasswordAsync(adminUser, resetToken, adminPassword);
                if (!resetResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        "[SharannOS] Unable to reset admin password: " +
                        string.Join("; ", resetResult.Errors.Select(e => e.Description)) +
                        " — Verify that AdminSeed:Password meets the configured password policy (minimum 8 characters).");
                }

                logger?.LogInformation("[SharannOS] Admin password was reset on startup (ResetPasswordOnStartup=true).");
            }

            if (userManager.SupportsUserLockout && await userManager.GetLockoutEnabledAsync(adminUser))
            {
                var unlockResult = await userManager.SetLockoutEndDateAsync(adminUser, null);
                if (!unlockResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        "[SharannOS] Unable to clear admin lockout during startup reset: " +
                        string.Join("; ", unlockResult.Errors.Select(e => e.Description)));
                }

                var failedCountResult = await userManager.ResetAccessFailedCountAsync(adminUser);
                if (!failedCountResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        "[SharannOS] Unable to clear admin failed login count during startup reset: " +
                        string.Join("; ", failedCountResult.Errors.Select(e => e.Description)));
                }
            }
        }

        if (!await userManager.IsInRoleAsync(adminUser, "Admin"))
        {
            await userManager.AddToRoleAsync(adminUser, "Admin");
        }

        return adminEmail;
    }
}
