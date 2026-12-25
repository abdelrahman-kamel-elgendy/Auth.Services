using AuthService.Infrastructure.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AuthService.Infrastructure.Services;

public sealed class DatabaseHealthCheck(ApplicationDbContext context) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext healthContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await context.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("SQL Server is available.")
                : HealthCheckResult.Unhealthy("SQL Server is unavailable.");
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("SQL Server is unavailable.");
        }
    }
}
