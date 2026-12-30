using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Tests;

public sealed class ExitPassServiceTests
{
    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class FakeOrderRepository : IOrderRepository
    {
        public OrderResponseDto? Order { get; set; }
        public ExitTransitionResult? NextExit { get; set; }

        public Task<CheckoutResult> ExecuteCheckoutAsync(Guid userId, Guid storeId, IReadOnlyList<OrderLineItem> items, decimal taxRate, string status, string? idempotencyKey, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default) => Task.FromResult(Order);
        public Task<OrderResponseDto?> GetByPaymentReferenceAsync(string paymentReference, Guid userId, bool isAdmin, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(int page, int pageSize, string? status = null, Guid? userId = null, Guid? storeId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string provider, string providerPaymentId, string currency, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, string? webhookEventId = null, string? provider = null, string? providerPaymentId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(string paymentReference, string? webhookEventId = null, string? provider = null, string? eventType = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(Guid orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentTransitionResult> MarkOrderRefundedAsync(Guid orderId, string refundReference, bool restock, DateTimeOffset refundedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ExitTransitionResult> MarkOrderExitedAsync(Guid orderId, Guid userId, DateTimeOffset exitedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(NextExit ?? new ExitTransitionResult(true, false, false, orderId, exitedAtUtc, 25m, 3));
        public Task<AbandonedOrderExpiryResult> ExpireAbandonedOrdersAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private static (ExitPassService Service, FakeOrderRepository Repo, MutableTimeProvider Clock, NoOpAuditLogRepository Audit, NoOpAppMetrics Metrics) CreateSut()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var tokenService = new HmacExitPassTokenService(Options.Create(new ExitPassOptions { Secret = "0123456789abcdef0123456789abcdef0123456789abcdef", ExpiryMinutes = 15 }), clock);
        var repo = new FakeOrderRepository();
        var audit = new NoOpAuditLogRepository();
        var metrics = new NoOpAppMetrics();
        return (new ExitPassService(repo, tokenService, audit, new FixedCorrelationIdAccessor(), metrics, NullLogger<ExitPassService>.Instance), repo, clock, audit, metrics);
    }

    [Fact]
    public async Task IssueAndVerifyExitPass_CompletedOrder_SucceedsAndAudits()
    {
        var (sut, repo, _, audit, metrics) = CreateSut();
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = userId, Status = OrderStatuses.Completed, TotalAmount = 25m };

        var pass = await sut.IssueExitPassAsync(orderId, userId, isAdmin: false);
        var result = await sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token }, Guid.NewGuid());

        Assert.True(result.Verified);
        Assert.Equal(1, metrics.ExitsVerified);
        Assert.Single(audit.Entries, e => e.Action == "order.exit_verified");
    }

    [Fact]
    public async Task VerifyExitPass_ExpiredTamperedOrReused_IsRejected()
    {
        var (sut, repo, clock, _, _) = CreateSut();
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = userId, Status = OrderStatuses.Completed };
        var pass = await sut.IssueExitPassAsync(orderId, userId, isAdmin: false);

        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token + "x" }, Guid.NewGuid()));
        repo.NextExit = new ExitTransitionResult(true, false, true, orderId, clock.Current, 25m, 3);
        await Assert.ThrowsAsync<ConflictException>(() => sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token }, Guid.NewGuid()));
        clock.Current = clock.Current.AddMinutes(30);
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token }, Guid.NewGuid()));
    }
}
