using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public sealed record OrderLineItem(Guid ProductId, int Quantity);

public sealed record PaymentTransitionResult(
    bool Found,
    bool AlreadyProcessed,
    bool AmountMismatch,
    Guid OrderId,
    string OrderStatus);

public interface IOrderRepository
{
    Task<CheckoutResult> ExecuteCheckoutAsync(
        Guid userId,
        IReadOnlyList<OrderLineItem> items,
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
}