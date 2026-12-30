using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed record PaymentIntentDto(
    Guid OrderId,
    string PaymentReference,
    decimal Amount,
    string Currency,
    string Status);

public sealed class PaymentWebhookEvent
{
    [Required]
    [MaxLength(64)]
    public string EventType { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string PaymentReference { get; set; } = string.Empty;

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
