using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed record PaymentIntentDto(
    Guid OrderId,
    string PaymentReference,
    string Provider,
    string ProviderPaymentId,
    string ClientSecret,
    string CheckoutUrl,
    decimal Amount,
    long AmountMinorUnits,
    string Currency,
    string Status);

public sealed class PaymentWebhookEvent
{
    [MaxLength(128)]
    public string? EventId { get; set; }

    [MaxLength(32)]
    public string? Provider { get; set; }

    [Required]
    [MaxLength(64)]
    public string EventType { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string PaymentReference { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? ProviderPaymentId { get; set; }

    [Range(0.0, 9999999999999999.99)]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(10)]
    public string Currency { get; set; } = "USD";
}

public sealed record PaymentWebhookResult(
    string Status,
    Guid OrderId,
    string PaymentReference,
    bool AlreadyProcessed);

public sealed class RefundOrderRequest
{
    [MaxLength(255)]
    public string Reason { get; set; } = "requested_by_admin";

    public bool Restock { get; set; } = true;
}

public sealed record RefundOrderResult(
    Guid OrderId,
    string Status,
    string Provider,
    string RefundReference,
    DateTimeOffset RefundedAt);

public sealed class SimulatePaymentRequest
{
    [Required]
    [MaxLength(128)]
    public string PaymentReference { get; set; } = string.Empty;

    /// <summary>
    /// Supported values: "payment.succeeded", "payment.failed", "payment.cancelled".
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string Outcome { get; set; } = "payment.succeeded";

    public decimal? OverrideAmount { get; set; }
}
