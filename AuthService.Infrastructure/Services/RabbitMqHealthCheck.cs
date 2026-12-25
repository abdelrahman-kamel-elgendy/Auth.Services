using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace AuthService.Infrastructure.Services;

public sealed class RabbitMqHealthCheck(IConnectionFactory connectionFactory) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext healthContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = connectionFactory.CreateConnection();
            return Task.FromResult(connection.IsOpen
                ? HealthCheckResult.Healthy("RabbitMQ is available.")
                : HealthCheckResult.Unhealthy("RabbitMQ is unavailable."));
        }
        catch (Exception)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("RabbitMQ is unavailable."));
        }
    }
}
