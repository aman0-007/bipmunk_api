using System.Text.Json;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Application.Services;

public sealed class PaymentService : IPaymentService
{
    private const string DefaultCurrency = "USD";
    private const string EventSucceeded = "payment.succeeded";
    private const string EventFailed = "payment.failed";
    private const string EventCancelled = "payment.cancelled";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IOrderRepository _orderRepository;
    private readonly IPaymentWebhookVerifier _webhookVerifier;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(
        IOrderRepository orderRepository,
        IPaymentWebhookVerifier webhookVerifier,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        IAppMetrics metrics,
        ILogger<PaymentService> logger)
    {
        _orderRepository = orderRepository;
        _webhookVerifier = webhookVerifier;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<PaymentIntentDto> CreateOrGetPaymentIntentAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        var candidateRef = $"pay_{Guid.NewGuid():N}";
        var intent = await _orderRepository.AssignOrGetPaymentReferenceAsync(
            orderId, userId, isAdmin, candidateRef, DefaultCurrency, cancellationToken);

        if (intent is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (string.Equals(intent.Status, OrderStatuses.Cancelled, StringComparison.Ordinal))
        {
            throw new ConflictException("Cannot initiate payment for a cancelled order.");
        }

        return intent;
    }

    public async Task<PaymentWebhookResult> ProcessWebhookAsync(
        ReadOnlyMemory<byte> rawBody,
        string? timestampHeader,
        string? signatureHeader,
        CancellationToken cancellationToken = default)
    {
        if (!_webhookVerifier.VerifySignature(rawBody.Span, timestampHeader, signatureHeader))
        {
            _logger.LogWarning("Rejected payment webhook due to missing, expired, or invalid signature.");
            throw new UnauthorizedException("Invalid payment webhook signature.");
        }

        PaymentWebhookEvent? webhookEvent;
        try
        {
            webhookEvent = JsonSerializer.Deserialize<PaymentWebhookEvent>(rawBody.Span, SerializerOptions);
        }
        catch (JsonException)
        {
            throw new ValidationException("Malformed payment webhook payload.");
        }

        if (webhookEvent is null ||
            string.IsNullOrWhiteSpace(webhookEvent.EventType) ||
            string.IsNullOrWhiteSpace(webhookEvent.PaymentReference))
        {
            throw new ValidationException("Payment webhook eventType and paymentReference are required.");
        }

        var eventType = webhookEvent.EventType.Trim().ToLowerInvariant();
        var paymentRef = webhookEvent.PaymentReference.Trim();
        if (paymentRef.Length > 128)
        {
            throw new ValidationException("Payment reference must not exceed 128 characters.");
        }

        PaymentTransitionResult transition;
        switch (eventType)
        {
            case EventSucceeded:
                if (webhookEvent.Amount < 0)
                {
                    throw new ValidationException("Payment amount cannot be negative.");
                }

                if (!string.Equals(webhookEvent.Currency?.Trim(), DefaultCurrency, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ValidationException($"Unsupported payment currency; expected {DefaultCurrency}.");
                }

                transition = await _orderRepository.CompleteOrderPaymentAsync(
                    paymentRef,
                    webhookEvent.Amount,
                    DateTimeOffset.UtcNow,
                    cancellationToken);
                break;

            case EventFailed:
            case EventCancelled:
                transition = await _orderRepository.CancelOrderPaymentWithRestockAsync(
                    paymentRef,
                    cancellationToken);
                break;

            default:
                throw new ValidationException($"Unsupported payment webhook event type '{eventType}'.");
        }

        if (!transition.Found)
        {
            throw new NotFoundException("Order for the specified payment reference was not found.");
        }

        if (transition.AmountMismatch)
        {
            _metrics.RecordPaymentFailed();
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                "payment.amount_mismatch",
                "Order",
                transition.OrderId.ToString(),
                new { PaymentReference = paymentRef, ProvidedAmount = webhookEvent.Amount },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
            throw new ConflictException("Paid amount does not match the order total.");
        }

        if (!transition.AlreadyProcessed)
        {
            if (eventType == EventSucceeded)
            {
                _metrics.RecordPaymentSucceeded();
            }
            else
            {
                _metrics.RecordPaymentFailed();
            }

            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                eventType,
                "Order",
                transition.OrderId.ToString(),
                new { PaymentReference = paymentRef, NewStatus = transition.OrderStatus },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
        }

        return new PaymentWebhookResult(
            transition.OrderStatus,
            transition.OrderId,
            paymentRef,
            transition.AlreadyProcessed);
    }
}
