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
        string currency,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CompleteOrderPaymentAsync(
        string paymentReference,
        decimal paidAmount,
        DateTimeOffset paidAtUtc,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(
        string paymentReference,
        CancellationToken cancellationToken = default);

    Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);

    Task<ExitTransitionResult> MarkOrderExitedAsync(
        Guid orderId,
        Guid userId,
        DateTimeOffset exitedAtUtc,
        CancellationToken cancellationToken = default);
}