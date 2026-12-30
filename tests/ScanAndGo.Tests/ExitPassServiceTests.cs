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

        public Task<CheckoutResult> ExecuteCheckoutAsync(Guid userId, Guid storeId, IReadOnlyList<OrderLineItem> items, decimal taxRate, string status, string? idempotencyKey, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
            => Task.FromResult(Order);

        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(int page, int pageSize, string? status = null, Guid? userId = null, Guid? storeId = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string currency, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(string paymentReference, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(Guid orderId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ExitTransitionResult> MarkOrderExitedAsync(Guid orderId, Guid userId, DateTimeOffset exitedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(NextExit ?? new ExitTransitionResult(true, false, false, orderId, exitedAtUtc, 25m, 3));
    }

    private static (ExitPassService Service, FakeOrderRepository Repo, MutableTimeProvider Clock, NoOpAuditLogRepository Audit, NoOpAppMetrics Metrics) CreateSut()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var tokenService = new HmacExitPassTokenService(
            Options.Create(new ExitPassOptions { Secret = "0123456789abcdef0123456789abcdef0123456789abcdef", ExpiryMinutes = 15 }),
            clock);
        var repo = new FakeOrderRepository();
        var audit = new NoOpAuditLogRepository();
        var metrics = new NoOpAppMetrics();
        var sut = new ExitPassService(repo, tokenService, audit, new FixedCorrelationIdAccessor(), metrics, NullLogger<ExitPassService>.Instance);
        return (sut, repo, clock, audit, metrics);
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
        Assert.Equal(orderId, result.OrderId);
        Assert.Equal(1, metrics.ExitsVerified);
        Assert.Single(audit.Entries, e => e.Action == "order.exit_verified");
    }

    [Fact]
    public async Task IssueExitPass_PendingOrAlreadyExited_ThrowsConflictException()
    {
        var (sut, repo, _, _, _) = CreateSut();
        repo.Order = new OrderResponseDto { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Status = OrderStatuses.Pending };
        await Assert.ThrowsAsync<ConflictException>(() => sut.IssueExitPassAsync(repo.Order.Id, repo.Order.UserId, isAdmin: false));

        repo.Order.Status = OrderStatuses.Completed;
        repo.Order.ExitedAt = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<ConflictException>(() => sut.IssueExitPassAsync(repo.Order.Id, repo.Order.UserId, isAdmin: false));
    }

    [Fact]
    public async Task VerifyExitPass_ExpiredOrTamperedOrReused_IsRejected()
    {
        var (sut, repo, clock, _, _) = CreateSut();
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = userId, Status = OrderStatuses.Completed };

        var pass = await sut.IssueExitPassAsync(orderId, userId, isAdmin: false);

        // Tampered token
        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token + "x" }, Guid.NewGuid()));

        // Already used pass -> 409 Conflict
        repo.NextExit = new ExitTransitionResult(true, false, true, orderId, clock.Current, 25m, 3);
        await Assert.ThrowsAsync<ConflictException>(() =>
            sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token }, Guid.NewGuid()));

        // Expired token -> 401 Unauthorized
        clock.Current = clock.Current.AddMinutes(30);
        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            sut.VerifyAndConsumeExitPassAsync(new VerifyExitRequest { Token = pass.Token }, Guid.NewGuid()));
    }
}
