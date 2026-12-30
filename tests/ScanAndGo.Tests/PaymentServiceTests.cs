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

        public Task<CheckoutResult> ExecuteCheckoutAsync(Guid userId, IReadOnlyList<OrderLineItem> items, string status, string? idempotencyKey, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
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

    private static (PaymentService Service, FakeOrderRepository Repo, DateTimeOffset Now) CreateSut(string secret = TestSecret)
    {
        var now = DateTimeOffset.UtcNow;
        var verifier = new HmacPaymentWebhookVerifier(
            Options.Create(new PaymentOptions { WebhookSecret = secret, WebhookToleranceSeconds = 300 }),
            new FakeTimeProvider(now));
        var repo = new FakeOrderRepository();
        var service = new PaymentService(repo, verifier, NullLogger<PaymentService>.Instance);
        return (service, repo, now);
    }

    [Fact]
    public async Task CreateOrGetPaymentIntentAsync_CancelledOrder_ThrowsConflictException()
    {
        var (sut, repo, _) = CreateSut();
        repo.NextIntent = new PaymentIntentDto(Guid.NewGuid(), "pay_1", 10m, "USD", OrderStatuses.Cancelled);

        await Assert.ThrowsAsync<ConflictException>(
            () => sut.CreateOrGetPaymentIntentAsync(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));
    }

    [Fact]
    public async Task ProcessWebhookAsync_ValidSucceededSignature_CompletesOrder()
    {
        var (sut, repo, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        var result = await sut.ProcessWebhookAsync(body, ts, sig);

        Assert.Equal(OrderStatuses.Completed, result.Status);
        Assert.Equal(1, repo.CompleteCalls);
        Assert.False(result.AlreadyProcessed);
    }

    [Fact]
    public async Task ProcessWebhookAsync_ValidFailedSignature_CancelsAndRestocks()
    {
        var (sut, repo, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.failed","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        var result = await sut.ProcessWebhookAsync(body, ts, sig);

        Assert.Equal(OrderStatuses.Cancelled, result.Status);
        Assert.Equal(1, repo.CancelCalls);
    }

    [Fact]
    public async Task ProcessWebhookAsync_InvalidOrExpiredSignature_ThrowsUnauthorizedException()
    {
        var (sut, repo, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");

        // Wrong secret
        var (ts1, badSig) = Sign(body, now, "wrong_secret_wrong_secret_wrong_secret");
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, ts1, badSig));

        // Expired timestamp
        var (oldTs, oldSig) = Sign(body, now.AddMinutes(-10));
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, oldTs, oldSig));

        Assert.Equal(0, repo.CompleteCalls);
    }

    [Fact]
    public async Task ProcessWebhookAsync_EmptyWebhookSecret_FailsClosed()
    {
        var (sut, _, now) = CreateSut(secret: "");
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, ts, sig));
    }

    [Fact]
    public async Task ProcessWebhookAsync_AmountMismatch_ThrowsConflictException()
    {
        var (sut, repo, now) = CreateSut();
        repo.NextTransition = new PaymentTransitionResult(true, false, true, Guid.NewGuid(), OrderStatuses.Pending);
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":1.00,"currency":"USD"}""");
        var (ts, sig) = Sign(body, now);

        await Assert.ThrowsAsync<ConflictException>(() => sut.ProcessWebhookAsync(body, ts, sig));
    }
}
