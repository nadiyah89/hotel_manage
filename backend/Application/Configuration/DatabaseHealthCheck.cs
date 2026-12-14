using Dotnetdashboard.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Dotnetdashboard.Application.Configuration;

public sealed class DatabaseHealthCheck(ApplicationDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await db.Database.CanConnectAsync(cancellationToken))
                return HealthCheckResult.Unhealthy("Database connection is unavailable.");

            if (db.Database.IsSqlite())
            {
                await db.Database.OpenConnectionAsync(cancellationToken);
                try
                {
                    var connection = db.Database.GetDbConnection();
                    await using var integrity = connection.CreateCommand();
                    integrity.CommandText = "PRAGMA integrity_check";
                    await using (var result = await integrity.ExecuteReaderAsync(cancellationToken))
                    {
                        if (!await result.ReadAsync(cancellationToken) ||
                            !string.Equals(result.GetString(0), "ok", StringComparison.OrdinalIgnoreCase) ||
                            await result.ReadAsync(cancellationToken))
                            return HealthCheckResult.Unhealthy("SQLite integrity check failed.");
                    }

                    await using var foreignKeys = connection.CreateCommand();
                    foreignKeys.CommandText = "PRAGMA foreign_key_check";
                    await using (var violations = await foreignKeys.ExecuteReaderAsync(cancellationToken))
                    {
                        if (await violations.ReadAsync(cancellationToken))
                            return HealthCheckResult.Unhealthy("SQLite foreign key check failed.");
                    }

                    await using var managementRecords = connection.CreateCommand();
                    managementRecords.CommandText = """
                        SELECT
                            (SELECT COUNT(*) FROM UserPropertyAccesses a
                             LEFT JOIN AspNetUsers u ON u.Id = a.UserId WHERE u.Id IS NULL)
                          + (SELECT COUNT(*) FROM (SELECT PropertyId FROM CompanyProfiles
                             GROUP BY PropertyId HAVING COUNT(*) > 1))
                        """;
                    if (Convert.ToInt64(await managementRecords.ExecuteScalarAsync(cancellationToken)) > 0)
                        return HealthCheckResult.Unhealthy("Management records contain missing users or duplicate property profiles.");
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }

            return HealthCheckResult.Healthy("Database connection and integrity are available.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database health check failed.", ex);
        }
    }
}
