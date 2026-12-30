using Microsoft.Extensions.Diagnostics.HealthChecks;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.API.HealthChecks;

public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly DbConnectionFactory _connectionFactory;

    public DatabaseHealthCheck(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1;";
            command.CommandTimeout = 5;

            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy("PostgreSQL connection is healthy.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL connection check failed.", ex);
        }
    }
}
