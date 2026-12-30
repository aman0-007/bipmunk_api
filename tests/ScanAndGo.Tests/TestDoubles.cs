using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Tests;

internal sealed class NoOpAuditLogRepository : IAuditLogRepository
{
    public List<AuditLogEntry> Entries { get; } = [];

    public Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task<PagedResult<AuditLogDto>> GetPagedAsync(
        int page,
        int pageSize,
        string? action = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new PagedResult<AuditLogDto>(
            Entries.Select(e => new AuditLogDto
            {
                Id = Guid.NewGuid(),
                ActorUserId = e.ActorUserId,
                Action = e.Action,
                EntityType = e.EntityType,
                EntityId = e.EntityId,
                CorrelationId = e.CorrelationId,
                CreatedAt = DateTimeOffset.UtcNow
            }).ToList(),
            page,
            pageSize,
            Entries.Count));
}

internal sealed class FixedCorrelationIdAccessor(string? correlationId = "test-corr-id") : ICorrelationIdAccessor
{
    public string? CurrentCorrelationId => correlationId;
}

internal sealed class NoOpAppMetrics : IAppMetrics
{
    public int OrdersCreated { get; private set; }
    public int PaymentsSucceeded { get; private set; }
    public int PaymentsFailed { get; private set; }
    public int ExitsVerified { get; private set; }
    public int AuthFailures { get; private set; }
    public int StockConflicts { get; private set; }

    public void RecordOrderCreated() => OrdersCreated++;
    public void RecordPaymentSucceeded() => PaymentsSucceeded++;
    public void RecordPaymentFailed() => PaymentsFailed++;
    public void RecordExitVerified() => ExitsVerified++;
    public void RecordAuthFailure() => AuthFailures++;
    public void RecordStockConflict() => StockConflicts++;
}

internal sealed class FixedPricingPolicy(decimal taxRate = 0.0m) : IPricingPolicy
{
    public OrderPricing GetPricing(Guid storeId) => new(taxRate);
}
