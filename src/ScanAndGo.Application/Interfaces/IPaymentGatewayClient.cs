namespace ScanAndGo.Application.Interfaces;

public sealed record GatewayPaymentOrder(
    string Provider,
    string ProviderPaymentId,
    string ClientSecret,
    string CheckoutUrl,
    long AmountMinorUnits,
    string Currency);

public sealed record GatewayRefundResult(
    string Provider,
    string RefundReference,
    string Status);

public interface IPaymentGatewayClient
{
    string ProviderName { get; }

    Task<GatewayPaymentOrder> CreatePaymentOrderAsync(
        Guid orderId,
        decimal amount,
        string currency,
        string paymentReference,
        CancellationToken cancellationToken = default);

    Task<GatewayRefundResult> RefundPaymentAsync(
        string providerPaymentId,
        decimal amount,
        string currency,
        string reason,
        CancellationToken cancellationToken = default);
}
