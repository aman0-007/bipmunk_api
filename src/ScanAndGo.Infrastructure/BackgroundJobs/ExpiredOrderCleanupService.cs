using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.BackgroundJobs;

public sealed class ExpiredOrderCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OrderExpiryOptions _options;
    private readonly ILogger<ExpiredOrderCleanupService> _logger;

    public ExpiredOrderCleanupService(
        IServiceScopeFactory scopeFactory,
        IOptions<OrderExpiryOptions> options,
        ILogger<ExpiredOrderCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("ExpiredOrderCleanupService is disabled.");
            return;
        }

        _logger.LogInformation(
            "ExpiredOrderCleanupService started (expiry={ExpiryMinutes}m, interval={IntervalSeconds}s, batch={BatchSize}).",
            _options.ExpiryMinutes, _options.SweepIntervalSeconds, _options.BatchSize);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.SweepIntervalSeconds));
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
                _logger.LogError(ex, "Error while expiring abandoned pending orders.");
            }
        }
    }

    public async Task<int> SweepOnceAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var orderRepository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();
        var auditLogRepository = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();

        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-_options.ExpiryMinutes);
        var result = await orderRepository.ExpireAbandonedOrdersAsync(cutoff, _options.BatchSize, cancellationToken);

        foreach (var orderId in result.ExpiredOrderIds)
        {
            await auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                "order.expired_abandoned",
                "Order",
                orderId.ToString(),
                new { CutoffUtc = cutoff }), cancellationToken);
        }

        if (result.ExpiredOrderIds.Count > 0)
        {
            _logger.LogInformation("Expired and restocked {Count} abandoned pending orders.", result.ExpiredOrderIds.Count);
        }

        return result.ExpiredOrderIds.Count;
    }
}
