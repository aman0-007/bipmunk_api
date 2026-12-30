using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Infrastructure.Payments;

/// <summary>
/// Dummy Stripe/Razorpay payment gateway client simulating the full server-side order &amp; refund API workflow.
/// Replace this registration with a real Stripe or Razorpay SDK client when going live.
/// </summary>
public sealed class DummyPaymentGatewayClient : IPaymentGatewayClient
{
    private readonly PaymentOptions _options;
    private readonly ILogger<DummyPaymentGatewayClient> _logger;

    public DummyPaymentGatewayClient(
        IOptions<PaymentOptions> options,
        ILogger<DummyPaymentGatewayClient> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderName => string.Equals(_options.Provider, "stripe", StringComparison.OrdinalIgnoreCase)
        ? "stripe"
        : "razorpay";

    public Task<GatewayPaymentOrder> CreatePaymentOrderAsync(
        Guid orderId,
        decimal amount,
        string currency,
        string paymentReference,
        CancellationToken cancellationToken = default)
    {
        var minorUnits = (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        var provider = ProviderName;
        var prefix = provider == "stripe" ? "pi_dummy" : "order_rzp_dummy";
        var idSuffix = Guid.NewGuid().ToString("N")[..16];
        var providerPaymentId = $"{prefix}_{idSuffix}";
        var clientSecret = $"{providerPaymentId}_secret_{Guid.NewGuid():N}";
        var checkoutUrl = $"https://sandbox-checkout.scanandgo.local/{provider}/pay/{providerPaymentId}?ref={Uri.EscapeDataString(paymentReference)}";

        _logger.LogInformation(
            "Dummy {Provider} gateway created payment order {ProviderPaymentId} for OrderId {OrderId} ({MinorUnits} {Currency}).",
            provider, providerPaymentId, orderId, minorUnits, currency);

        return Task.FromResult(new GatewayPaymentOrder(
            provider,
            providerPaymentId,
            clientSecret,
            checkoutUrl,
            minorUnits,
            currency));
    }

    public Task<GatewayRefundResult> RefundPaymentAsync(
        string providerPaymentId,
        decimal amount,
        string currency,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var provider = ProviderName;
        var prefix = provider == "stripe" ? "re_dummy" : "rfnd_rzp_dummy";
        var refundReference = $"{prefix}_{Guid.NewGuid():N}"[..28];

        _logger.LogInformation(
            "Dummy {Provider} gateway issued refund {RefundReference} for {ProviderPaymentId} ({Amount} {Currency}, reason={Reason}).",
            provider, refundReference, providerPaymentId, amount, currency, reason);

        return Task.FromResult(new GatewayRefundResult(provider, refundReference, "succeeded"));
    }
}
