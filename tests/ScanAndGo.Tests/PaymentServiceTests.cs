using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Tests;

public sealed class PaymentServiceTests
{
    private const string TestSecret = "0123456789abcdef0123456789abcdef0123456789abcdef";

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeOrderRepository : IOrderRepository
    {
        public PaymentIntentDto? NextIntent { get; set; }
        public PaymentTransitionResult? NextTransition { get; set; }
        public int CompleteCalls { get; private set; }
        public int CancelCalls { get; private set; }

        public Task<CheckoutResult> ExecuteCheckoutAsync(Guid userId, Guid storeId, IReadOnlyList<OrderLineItem> items, decimal taxRate, string status, string? idempotencyKey, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(int page, int pageSize, string? status = null, Guid? userId = null, Guid? storeId = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string currency, CancellationToken cancellationToken = default)
            => Task.FromResult<PaymentIntentDto?>(NextIntent ?? new PaymentIntentDto(orderId, candidatePaymentReference, 20.00m, currency, OrderStatuses.Pending));

        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            return Task.FromResult(NextTransition ?? new PaymentTransitionResult(true, false, false, Guid.NewGuid(), OrderStatuses.Completed));
        }

        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(string paymentReference, CancellationToken cancellationToken = default)
        {
            CancelCalls++;
            return Task.FromResult(NextTransition ?? new PaymentTransitionResult(true, false, false, Guid.NewGuid(), OrderStatuses.Cancelled));
        }

        public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(Guid orderId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ExitTransitionResult> MarkOrderExitedAsync(Guid orderId, Guid userId, DateTimeOffset exitedAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private static (string Timestamp, string Signature) Sign(byte[] body, DateTimeOffset timestamp, string secret = TestSecret)
    {
        var unix = timestamp.ToUnixTimeSeconds();
        var prefix = Encoding.UTF8.GetBytes($"{unix}.");
        var payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload, prefix.Length);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return (unix.ToString(), $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}");
    }

    private static (PaymentService Service, FakeOrderRepository Repo, NoOpAuditLogRepository Audit, NoOpAppMetrics Metrics, DateTimeOffset Now) CreateSut(string secret = TestSecret)
    {
        var now = DateTimeOffset.UtcNow;
        var verifier = new HmacPaymentWebhookVerifier(
            Options.Create(new PaymentOptions { WebhookSecret = secret, WebhookToleranceSeconds = 300 }),
            new FakeTimeProvider(now));
        var repo = new FakeOrderRepository();
        var audit = new NoOpAuditLogRepository();
        var metrics = new NoOpAppMetrics();
        var service = new PaymentService(repo, verifier, audit, new FixedCorrelationIdAccessor(), metrics, NullLogger<PaymentService>.Instance);
        return (service, repo, audit, metrics, now);
    }

    [Fact]
    public async Task CreateOrGetPaymentIntentAsync_CancelledOrder_ThrowsConflictException()
    {
        var (sut, repo, _, _, _) = CreateSut();
        repo.NextIntent = new PaymentIntentDto(Guid.NewGuid(), "pay_1", 10m, "USD", OrderStatuses.Cancelled);

        await Assert.ThrowsAsync<ConflictException>(() => sut.CreateOrGetPaymentIntentAsync(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));
    }

    [Fact]
    public async Task ProcessWebhookAsync_ValidSucceededSignature_CompletesOrderAndRecordsAudit()
    {
        var (sut, repo, audit, metrics, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        var result = await sut.ProcessWebhookAsync(body, ts, sig);

        Assert.Equal(OrderStatuses.Completed, result.Status);
        Assert.Equal(1, repo.CompleteCalls);
        Assert.Equal(1, metrics.PaymentsSucceeded);
        Assert.Single(audit.Entries, e => e.Action == "payment.succeeded");
    }

    [Fact]
    public async Task ProcessWebhookAsync_ValidFailedSignature_CancelsAndRestocks()
    {
        var (sut, repo, audit, metrics, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.failed","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        var result = await sut.ProcessWebhookAsync(body, ts, sig);

        Assert.Equal(OrderStatuses.Cancelled, result.Status);
        Assert.Equal(1, repo.CancelCalls);
        Assert.Equal(1, metrics.PaymentsFailed);
        Assert.Single(audit.Entries, e => e.Action == "payment.failed");
    }

    [Fact]
    public async Task ProcessWebhookAsync_InvalidExpiredOrEmptySecret_ThrowsUnauthorizedException()
    {
        var (sut, repo, _, _, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");

        var (ts1, badSig) = Sign(body, now, "wrong_secret_wrong_secret_wrong_secret");
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, ts1, badSig));

        var (oldTs, oldSig) = Sign(body, now.AddMinutes(-10));
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, oldTs, oldSig));

        var (noSecretSut, _, _, _, now2) = CreateSut(secret: "");
        var (ts2, sig2) = Sign(body, now2);
        await Assert.ThrowsAsync<UnauthorizedException>(() => noSecretSut.ProcessWebhookAsync(body, ts2, sig2));

        Assert.Equal(0, repo.CompleteCalls);
    }

    [Fact]
    public async Task ProcessWebhookAsync_AmountMismatch_ThrowsConflictException()
    {
        var (sut, repo, audit, _, now) = CreateSut();
        repo.NextTransition = new PaymentTransitionResult(true, false, true, Guid.NewGuid(), OrderStatuses.Pending);
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":1.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        await Assert.ThrowsAsync<ConflictException>(() => sut.ProcessWebhookAsync(body, ts, sig));
        Assert.Single(audit.Entries, e => e.Action == "payment.amount_mismatch");
    }
}
