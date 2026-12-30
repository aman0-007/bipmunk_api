using System.Security.Cryptography;
using System.Text;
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
    private readonly IPaymentGatewayClient _gatewayClient;
    private readonly IPaymentWebhookVerifier _webhookVerifier;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<PaymentService> _logger;
    private readonly IPaymentSettings? _paymentSettings;

    public PaymentService(
        IOrderRepository orderRepository,
        IPaymentGatewayClient gatewayClient,
        IPaymentWebhookVerifier webhookVerifier,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        IAppMetrics metrics,
        ILogger<PaymentService> logger,
        IPaymentSettings? paymentSettings = null)
    {
        _orderRepository = orderRepository;
        _gatewayClient = gatewayClient;
        _webhookVerifier = webhookVerifier;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
        _metrics = metrics;
        _logger = logger;
        _paymentSettings = paymentSettings;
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

        var order = await _orderRepository.GetByIdAsync(orderId, userId, isAdmin, cancellationToken);
        if (order is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded)
        {
            throw new ConflictException($"Cannot initiate payment for an order with status '{order.Status}'.");
        }

        var candidateRef = order.PaymentReference ?? $"pay_{Guid.NewGuid():N}";
        var gatewayOrder = await _gatewayClient.CreatePaymentOrderAsync(
            order.Id, order.TotalAmount, DefaultCurrency, candidateRef, cancellationToken);

        var intent = await _orderRepository.AssignOrGetPaymentReferenceAsync(
            order.Id,
            userId,
            isAdmin,
            candidateRef,
            gatewayOrder.Provider,
            gatewayOrder.ProviderPaymentId,
            DefaultCurrency,
            cancellationToken);

        if (intent is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        var minorUnits = (long)Math.Round(intent.Amount * 100m, 0, MidpointRounding.AwayFromZero);
        var providerPaymentId = string.IsNullOrEmpty(intent.ProviderPaymentId)
            ? gatewayOrder.ProviderPaymentId
            : intent.ProviderPaymentId;

        return intent with
        {
            ProviderPaymentId = providerPaymentId,
            ClientSecret = $"{providerPaymentId}_secret_{candidateRef}",
            CheckoutUrl = gatewayOrder.CheckoutUrl,
            AmountMinorUnits = minorUnits
        };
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

        var eventId = string.IsNullOrWhiteSpace(webhookEvent.EventId) ? null : webhookEvent.EventId.Trim();
        var provider = string.IsNullOrWhiteSpace(webhookEvent.Provider)
            ? _gatewayClient.ProviderName
            : webhookEvent.Provider.Trim().ToLowerInvariant();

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
                    eventId,
                    provider,
                    webhookEvent.ProviderPaymentId,
                    cancellationToken);
                break;

            case EventFailed:
            case EventCancelled:
                transition = await _orderRepository.CancelOrderPaymentWithRestockAsync(
                    paymentRef,
                    eventId,
                    provider,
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
                new { PaymentReference = paymentRef, ProvidedAmount = webhookEvent.Amount, Provider = provider },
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
                new { PaymentReference = paymentRef, Provider = provider, EventId = eventId, NewStatus = transition.OrderStatus },
                _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
        }

        return new PaymentWebhookResult(
            transition.OrderStatus,
            transition.OrderId,
            paymentRef,
            transition.AlreadyProcessed);
    }

    public async Task<RefundOrderResult> RefundOrderAsync(
        Guid orderId,
        RefundOrderRequest? request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        var order = await _orderRepository.GetByIdAsync(orderId, adminUserId, isAdmin: true, cancellationToken);
        if (order is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (!string.Equals(order.Status, OrderStatuses.Completed, StringComparison.Ordinal))
        {
            throw new ConflictException($"Only completed orders can be refunded (current status: '{order.Status}').");
        }

        var reason = string.IsNullOrWhiteSpace(request?.Reason) ? "requested_by_admin" : request!.Reason.Trim();
        var restock = request?.Restock ?? true;
        var providerPaymentId = order.ProviderPaymentId ?? order.PaymentReference ?? order.Id.ToString("N");

        var gatewayRefund = await _gatewayClient.RefundPaymentAsync(
            providerPaymentId, order.TotalAmount, DefaultCurrency, reason, cancellationToken);

        var refundedAt = DateTimeOffset.UtcNow;
        var transition = await _orderRepository.MarkOrderRefundedAsync(
            order.Id, gatewayRefund.RefundReference, restock, refundedAt, cancellationToken);

        if (!transition.Found)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (transition.AlreadyProcessed)
        {
            throw new ConflictException($"Order cannot be refunded (current status: '{transition.OrderStatus}').");
        }

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            adminUserId,
            "order.refunded",
            "Order",
            order.Id.ToString(),
            new { gatewayRefund.Provider, gatewayRefund.RefundReference, Reason = reason, Restock = restock },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        return new RefundOrderResult(
            order.Id,
            OrderStatuses.Refunded,
            gatewayRefund.Provider,
            gatewayRefund.RefundReference,
            refundedAt);
    }

    public async Task<PaymentWebhookResult> SimulateDummyPaymentAsync(
        SimulatePaymentRequest? request,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (_paymentSettings?.EnableDummySimulator != true)
        {
            throw new NotFoundException("Dummy payment simulator is disabled.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.PaymentReference))
        {
            throw new ValidationException("PaymentReference is required.");
        }

        var secret = _paymentSettings.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
        {
            throw new InvalidOperationException("Payment:WebhookSecret must be configured to run the simulator.");
        }

        var order = await _orderRepository.GetByPaymentReferenceAsync(
            request.PaymentReference.Trim(), userId, isAdmin, cancellationToken);
        if (order is null)
        {
            throw new NotFoundException("Order for the specified payment reference was not found.");
        }

        var webhookEvent = new PaymentWebhookEvent
        {
            EventId = $"evt_dummy_{Guid.NewGuid():N}",
            Provider = _gatewayClient.ProviderName,
            EventType = request.Outcome.Trim().ToLowerInvariant(),
            PaymentReference = order.PaymentReference!,
            ProviderPaymentId = order.ProviderPaymentId,
            Amount = request.OverrideAmount ?? order.TotalAmount,
            Currency = DefaultCurrency
        };

        var rawBody = JsonSerializer.SerializeToUtf8Bytes(webhookEvent);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var prefix = Encoding.UTF8.GetBytes($"{ts}.");
        var signedPayload = new byte[prefix.Length + rawBody.Length];
        prefix.CopyTo(signedPayload, 0);
        rawBody.CopyTo(signedPayload, prefix.Length);
        var sig = $"sha256={Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signedPayload)).ToLowerInvariant()}";

        return await ProcessWebhookAsync(rawBody, ts.ToString(), sig, cancellationToken);
    }
}
