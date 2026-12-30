using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.Security;

public sealed class PaymentOptions
{
    public const string SectionName = "Payment";

    /// <summary>
    /// Payment provider name used by the gateway client ("razorpay" or "stripe").
    /// </summary>
    public string Provider { get; set; } = "razorpay";

    /// <summary>
    /// Shared HMAC-SHA256 webhook secret (at least 32 characters). Leave empty only if webhooks are disabled.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    [Range(30, 900, ErrorMessage = "Payment:WebhookToleranceSeconds must be between 30 and 900.")]
    public int WebhookToleranceSeconds { get; set; } = 300;

    /// <summary>
    /// Enables the dummy payment simulator endpoint for local/test workflows. Keep false in real Production.
    /// </summary>
    public bool EnableDummySimulator { get; set; }
}
