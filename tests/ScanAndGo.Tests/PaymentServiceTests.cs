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
        public OrderResponseDto? Order { get; set; }
        public PaymentTransitionResult? NextTransition { get; set; }
        public int CompleteCalls { get; private set; }
        public int CancelCalls { get; private set; }
        public int RefundCalls { get; private set; }

        public Task<CheckoutResult> ExecuteCheckoutAsync(Guid userId, Guid storeId, IReadOnlyList<OrderLineItem> items, decimal taxRate, string status, string? idempotencyKey, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default) => Task.FromResult(Order);
        public Task<OrderResponseDto?> GetByPaymentReferenceAsync(string paymentReference, Guid userId, bool isAdmin, CancellationToken cancellationToken = default) => Task.FromResult(Order);
        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(int page, int pageSize, string? status = null, Guid? userId = null, Guid? storeId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string provider, string providerPaymentId, string currency, CancellationToken cancellationToken = default)
            => Task.FromResult<PaymentIntentDto?>(new PaymentIntentDto(orderId, candidatePaymentReference, provider, providerPaymentId, string.Empty, string.Empty, 20.00m, 2000, currency, OrderStatuses.Pending));

        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, string? webhookEventId = null, string? provider = null, string? providerPaymentId = null, CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            return Task.FromResult(NextTransition ?? new PaymentTransitionResult(true, false, false, Guid.NewGuid(), OrderStatuses.Completed));
        }

        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(string paymentReference, string? webhookEventId = null, string? provider = null, string? eventType = null, CancellationToken cancellationToken = default)
        {
            CancelCalls++;
            return Task.FromResult(NextTransition ?? new PaymentTransitionResult(true, false, false, Guid.NewGuid(), OrderStatuses.Cancelled));
        }

        public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(Guid orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public Task<PaymentTransitionResult> MarkOrderRefundedAsync(Guid orderId, string refundReference, bool restock, DateTimeOffset refundedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RefundCalls++;
            return Task.FromResult(NextTransition ?? new PaymentTransitionResult(true, false, false, orderId, OrderStatuses.Refunded));
        }

        public Task<long?> GetPassNumberAsync(Guid orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(Guid OrderId, Guid UserId)?> FindByPassNumberAsync(long passNumber, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ExitTransitionResult> MarkOrderExitedAsync(Guid orderId, Guid userId, DateTimeOffset exitedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AbandonedOrderExpiryResult> ExpireAbandonedOrdersAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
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

    private static (PaymentService Service, FakeOrderRepository Repo, FakePaymentGatewayClient Gateway, NoOpAuditLogRepository Audit, NoOpAppMetrics Metrics, DateTimeOffset Now) CreateSut(bool simulatorEnabled = false, string secret = TestSecret)
    {
        var now = DateTimeOffset.UtcNow;
        var gateway = new FakePaymentGatewayClient("razorpay");
        var verifier = new HmacPaymentWebhookVerifier(
            Options.Create(new PaymentOptions { WebhookSecret = secret, WebhookToleranceSeconds = 300 }),
            new FakeTimeProvider(now));
        var repo = new FakeOrderRepository();
        var audit = new NoOpAuditLogRepository();
        var metrics = new NoOpAppMetrics();
        var service = new PaymentService(repo, gateway, verifier, audit, new FixedCorrelationIdAccessor(), metrics, NullLogger<PaymentService>.Instance, new TestPaymentSettings(secret, simulatorEnabled));
        return (service, repo, gateway, audit, metrics, now);
    }

    [Fact]
    public async Task CreateOrGetPaymentIntentAsync_CallsGatewayAndReturnsProviderMetadata()
    {
        var (sut, repo, gateway, _, _, _) = CreateSut();
        var orderId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = Guid.NewGuid(), TotalAmount = 20.00m, Status = OrderStatuses.Pending };

        var intent = await sut.CreateOrGetPaymentIntentAsync(orderId, repo.Order.UserId, isAdmin: false);

        Assert.Equal("razorpay", intent.Provider);
        Assert.Equal(2000, intent.AmountMinorUnits);
        Assert.NotEmpty(intent.ProviderPaymentId);
        Assert.NotEmpty(intent.CheckoutUrl);
        Assert.Equal(1, gateway.CreateCalls);
    }

    [Fact]
    public async Task SimulateDummyPaymentAsync_DisabledByDefault_ThrowsNotFound()
    {
        var (sut, _, _, _, _, _) = CreateSut(simulatorEnabled: false);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            sut.SimulateDummyPaymentAsync(new SimulatePaymentRequest { PaymentReference = "pay_1" }, Guid.NewGuid(), isAdmin: false));
    }

    [Fact]
    public async Task SimulateDummyPaymentAsync_Enabled_ProcessesSignedWebhook()
    {
        var (sut, repo, _, _, metrics, _) = CreateSut(simulatorEnabled: true);
        repo.Order = new OrderResponseDto { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), PaymentReference = "pay_sim", TotalAmount = 20.00m, Status = OrderStatuses.Pending };

        var result = await sut.SimulateDummyPaymentAsync(
            new SimulatePaymentRequest { PaymentReference = "pay_sim", Outcome = "payment.succeeded" },
            repo.Order.UserId,
            isAdmin: false);

        Assert.Equal(OrderStatuses.Completed, result.Status);
        Assert.Equal(1, metrics.PaymentsSucceeded);
    }

    [Fact]
    public async Task RefundOrderAsync_CompletedOrder_RefundsViaGatewayAndAudits()
    {
        var (sut, repo, gateway, audit, _, _) = CreateSut();
        var orderId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = Guid.NewGuid(), ProviderPaymentId = "order_rzp_1", TotalAmount = 20.00m, Status = OrderStatuses.Completed };

        var refund = await sut.RefundOrderAsync(orderId, new RefundOrderRequest { Reason = "damaged", Restock = true }, Guid.NewGuid());

        Assert.Equal(OrderStatuses.Refunded, refund.Status);
        Assert.Equal("razorpay", refund.Provider);
        Assert.Equal(1, gateway.RefundCalls);
        Assert.Equal(1, repo.RefundCalls);
        Assert.Single(audit.Entries, e => e.Action == "order.refunded");
    }

    [Fact]
    public async Task RefundOrderAsync_ClientDisconnectsDuringGatewayCall_StillRecordsRefund()
    {
        var (sut, repo, gateway, audit, _, _) = CreateSut();
        var orderId = Guid.NewGuid();
        repo.Order = new OrderResponseDto { Id = orderId, UserId = Guid.NewGuid(), ProviderPaymentId = "order_rzp_1", TotalAmount = 20.00m, Status = OrderStatuses.Completed };
        using var cts = new CancellationTokenSource();
        gateway.OnRefund = cts.Cancel;

        var refund = await sut.RefundOrderAsync(orderId, null, Guid.NewGuid(), cts.Token);

        Assert.Equal(OrderStatuses.Refunded, refund.Status);
        Assert.Equal(1, repo.RefundCalls);
        Assert.Single(audit.Entries, e => e.Action == "order.refunded");
    }

    [Fact]
    public async Task ProcessWebhookAsync_InvalidExpiredOrEmptySecret_ThrowsUnauthorized()
    {
        var (sut, repo, _, _, _, now) = CreateSut();
        var body = Encoding.UTF8.GetBytes("""{"eventType":"payment.succeeded","paymentReference":"pay_abc","amount":20.00,"currency":"USD"}""");

        var (ts1, badSig) = Sign(body, now, "wrong_secret_wrong_secret_wrong_secret");
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, ts1, badSig));

        var (oldTs, oldSig) = Sign(body, now.AddMinutes(-10));
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.ProcessWebhookAsync(body, oldTs, oldSig));

        var (noSecretSut, _, _, _, _, now2) = CreateSut(secret: "");
        var (ts2, sig2) = Sign(body, now2);
        await Assert.ThrowsAsync<UnauthorizedException>(() => noSecretSut.ProcessWebhookAsync(body, ts2, sig2));

        Assert.Equal(0, repo.CompleteCalls);
    }
}
