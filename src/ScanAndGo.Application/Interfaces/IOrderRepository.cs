using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public sealed record OrderLineItem(Guid ProductId, int Quantity);

public sealed record PaymentTransitionResult(
    bool Found,
    bool AlreadyProcessed,
    bool AmountMismatch,
    Guid OrderId,
    string OrderStatus);

public sealed record ExitTransitionResult(
    bool Found,
    bool NotCompleted,
    bool AlreadyExited,
    Guid OrderId,
    DateTimeOffset? ExitedAt,
    decimal TotalAmount,
    int ItemCount);

public sealed record AbandonedOrderExpiryResult(IReadOnlyList<Guid> ExpiredOrderIds);

public interface IOrderRepository
{
    Task<CheckoutResult> ExecuteCheckoutAsync(
        Guid userId,
        Guid storeId,
        IReadOnlyList<OrderLineItem> items,
        decimal taxRate,
        string status,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    Task<OrderResponseDto?> GetByIdAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<OrderResponseDto?> GetByPaymentReferenceAsync(
        string paymentReference,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(
        int page,
        int pageSize,
        string? status = null,
        Guid? userId = null,
        Guid? storeId = null,
        CancellationToken cancellationToken = default);

    Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        string candidatePaymentReference,
        string provider,
        string providerPaymentId,
        string currency,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CompleteOrderPaymentAsync(
        string paymentReference,
        decimal paidAmount,
        DateTimeOffset paidAtUtc,
        string? webhookEventId = null,
        string? provider = null,
        string? providerPaymentId = null,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(
        string paymentReference,
        string? webhookEventId = null,
        string? provider = null,
        string? eventType = null,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> MarkOrderRefundedAsync(
        Guid orderId,
        string refundReference,
        bool restock,
        DateTimeOffset refundedAtUtc,
        CancellationToken cancellationToken = default);

    Task<bool> TryClaimOrderForRefundAsync(
        Guid orderId,
        string claimReference,
        CancellationToken cancellationToken = default) => Task.FromResult(true);

    Task ReleaseRefundClaimAsync(
        Guid orderId,
        string claimReference,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>The order's short number, for a pass sent by sound.</summary>
    Task<long?> GetPassNumberAsync(Guid orderId, CancellationToken cancellationToken = default);

    Task<(Guid OrderId, Guid UserId)?> FindByPassNumberAsync(long passNumber, CancellationToken cancellationToken = default);

    Task<ExitTransitionResult> MarkOrderExitedAsync(
        Guid orderId,
        Guid userId,
        DateTimeOffset exitedAtUtc,
        CancellationToken cancellationToken = default);

    Task<AbandonedOrderExpiryResult> ExpireAbandonedOrdersAsync(
        DateTimeOffset olderThanUtc,
        int batchSize,
        CancellationToken cancellationToken = default);
}