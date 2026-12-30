using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.Security;

public sealed class PaymentOptions
{
    public const string SectionName = "Payment";

    /// <summary>
    /// Shared HMAC-SHA256 webhook secret (at least 32 characters). Leave empty only if webhooks are disabled.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    [Range(30, 900, ErrorMessage = "Payment:WebhookToleranceSeconds must be between 30 and 900.")]
    public int WebhookToleranceSeconds { get; set; } = 300;
}
