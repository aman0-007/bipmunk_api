using Dapper;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.BackgroundJobs;

/// <summary>
/// Deletes long-expired tokens and old webhook event IDs so those tables stay bounded.
/// Orders and audit logs are never deleted. Safe to run on several instances at once.
/// </summary>
public sealed class DataRetentionService : BackgroundService
{
    private const int MaxBatchesPerSweep = 100;

    private readonly DbConnectionFactory _connectionFactory;
    private readonly DataRetentionOptions _options;
    private readonly ILogger<DataRetentionService> _logger;

    public DataRetentionService(
        DbConnectionFactory connectionFactory,
        IOptions<DataRetentionOptions> options,
        ILogger<DataRetentionService> logger)
    {
        _connectionFactory = connectionFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("DataRetentionService is disabled.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_options.SweepIntervalMinutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while deleting expired data.");
            }
        }
    }

    public async Task<int> SweepOnceAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var tokenCutoff = now.AddDays(-_options.ExpiredTokenDays);
        var webhookCutoff = now.AddDays(-_options.WebhookEventDays);

        var deleted = await DeleteInBatchesAsync("RefreshTokens", "Id", "ExpiresAt", tokenCutoff, cancellationToken);
        deleted += await DeleteInBatchesAsync("PasswordResetTokens", "Id", "ExpiresAt", tokenCutoff, cancellationToken);
        deleted += await DeleteInBatchesAsync("PaymentWebhookEvents", "EventId", "ProcessedAt", webhookCutoff, cancellationToken);

        if (deleted > 0)
        {
            _logger.LogInformation("Deleted {Count} expired token and webhook event rows.", deleted);
        }

        return deleted;
    }

    // Table and column names are compile-time constants from SweepOnceAsync, never user input.
    private async Task<int> DeleteInBatchesAsync(
        string table,
        string keyColumn,
        string timestampColumn,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var sql = $"""
            DELETE FROM {table}
            WHERE {keyColumn} = ANY(ARRAY(
                SELECT {keyColumn}
                FROM {table}
                WHERE {timestampColumn} < @Cutoff
                ORDER BY {timestampColumn}
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            ));
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var total = 0;
        for (var batch = 0; batch < MaxBatchesPerSweep; batch++)
        {
            var deleted = await connection.ExecuteAsync(new CommandDefinition(
                sql,
                new { Cutoff = cutoff, _options.BatchSize },
                cancellationToken: cancellationToken));
            total += deleted;

            if (deleted < _options.BatchSize)
            {
                break;
            }
        }

        return total;
    }
}
