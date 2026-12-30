using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IPaymentService
{
    Task<PaymentIntentDto> CreateOrGetPaymentIntentAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PaymentWebhookResult> ProcessWebhookAsync(
        ReadOnlyMemory<byte> rawBody,
        string? timestampHeader,
        string? signatureHeader,
        CancellationToken cancellationToken = default);

    Task<RefundOrderResult> RefundOrderAsync(
        Guid orderId,
        RefundOrderRequest? request,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<PaymentWebhookResult> SimulateDummyPaymentAsync(
        SimulatePaymentRequest? request,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
