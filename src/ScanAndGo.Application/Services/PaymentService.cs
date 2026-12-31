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

        if (order.Status is OrderStatuses.Completed or OrderStatuses.Cancelled or OrderStatuses.Refunded)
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

        if (!string.Equals(intent.Status, OrderStatuses.Pending, StringComparison.Ordinal))
        {
            throw new ConflictException($"Cannot initiate payment for an order with status '{intent.Status}'.");
        }

        var minorUnits = (long)Math.Round(intent.Amount * 100m, 0, MidpointRounding.AwayFromZero);
        var providerPaymentId = string.IsNullOrEmpty(intent.ProviderPaymentId)
            ? gatewayOrder.ProviderPaymentId
            : intent.ProviderPaymentId;

        return intent with
        {
            ProviderPaymentId = providerPaymentId,
            ClientSecret = $"{providerPaymentId}_secret_{intent.PaymentReference}",
            CheckoutUrl = string.Equals(intent.PaymentReference, candidateRef, StringComparison.Ordinal)
                ? gatewayOrder.CheckoutUrl
                : string.Empty,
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
        bool hasAmountProperty = false;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ValidationException("Malformed payment webhook payload.");
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "amount", StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.Number)
                {
                    hasAmountProperty = true;
                    break;
                }
            }

            webhookEvent = doc.RootElement.Deserialize<PaymentWebhookEvent>(SerializerOptions);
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
        if (eventId is { Length: > 128 })
        {
            throw new ValidationException("Payment webhook eventId must not exceed 128 characters.");
        }

        var provider = string.IsNullOrWhiteSpace(webhookEvent.Provider)
            ? _gatewayClient.ProviderName
            : webhookEvent.Provider.Trim().ToLowerInvariant();
        if (provider.Length > 32)
        {
            throw new ValidationException("Payment provider must not exceed 32 characters.");
        }

        if (webhookEvent.ProviderPaymentId is { Length: > 128 })
        {
            throw new ValidationException("Provider payment ID must not exceed 128 characters.");
        }

        PaymentTransitionResult transition;
        switch (eventType)
        {
            case EventSucceeded:
                if (!hasAmountProperty)
                {
                    throw new ValidationException("Payment amount is required for payment.succeeded events.");
                }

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
                    eventType,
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
        else if (eventType == EventSucceeded &&
                 transition.OrderStatus is OrderStatuses.Cancelled or OrderStatuses.Refunded)
        {
            _metrics.RecordPaymentFailed();
            _logger.LogCritical(
                "Captured payment.succeeded webhook received for Order {OrderId} already in terminal status {Status} (ref={PaymentReference}, eventId={EventId}). Manual reconciliation/refund required.",
                transition.OrderId, transition.OrderStatus, paymentRef, eventId);
            await _auditLogRepository.AppendAsync(new AuditLogEntry(
                null,
                "payment.succeeded_after_cancel",
                "Order",
                transition.OrderId.ToString(),
                new { PaymentReference = paymentRef, Provider = provider, EventId = eventId, CurrentStatus = transition.OrderStatus },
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
        if (adminUserId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        var reason = string.IsNullOrWhiteSpace(request?.Reason) ? "requested_by_admin" : request!.Reason.Trim();
        if (reason.Length > 255)
        {
            throw new ValidationException("Refund reason must not exceed 255 characters.");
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

        var restock = request?.Restock ?? true;
        if (restock && order.ExitedAt is not null)
        {
            throw new ConflictException("Cannot restock items for an order that has already exited the store. Set restock=false to issue a refund without restocking.");
        }

        var providerPaymentId = order.ProviderPaymentId ?? order.PaymentReference;
        if (string.IsNullOrWhiteSpace(providerPaymentId))
        {
            throw new ConflictException("Order does not have an associated payment reference to refund.");
        }

        // Atomically claim the order before invoking the external payment gateway to prevent concurrent double refunds.
        // From here on the refund must run to completion: a client disconnect must not leave the claim behind,
        // or money returned without the order being updated, so the request's cancellation token is not used.
        var claimRef = $"pending:{Guid.NewGuid():N}";
        var claimed = await _orderRepository.TryClaimOrderForRefundAsync(order.Id, claimRef, CancellationToken.None);
        if (!claimed)
        {
            throw new ConflictException("A refund is already in progress or has already been processed for this order.");
        }

        GatewayRefundResult gatewayRefund;
        try
        {
            gatewayRefund = await _gatewayClient.RefundPaymentAsync(
                providerPaymentId, order.TotalAmount, DefaultCurrency, reason, CancellationToken.None);
        }
        catch
        {
            await _orderRepository.ReleaseRefundClaimAsync(order.Id, claimRef, CancellationToken.None);
            throw;
        }

        if (string.IsNullOrWhiteSpace(gatewayRefund.Status) ||
            gatewayRefund.Status.ToLowerInvariant() is not ("succeeded" or "completed" or "processed"))
        {
            await _orderRepository.ReleaseRefundClaimAsync(order.Id, claimRef, CancellationToken.None);
            throw new ConflictException($"Payment gateway did not complete the refund (status: '{gatewayRefund.Status}').");
        }

        var refundedAt = DateTimeOffset.UtcNow;
        PaymentTransitionResult transition;
        try
        {
            transition = await _orderRepository.MarkOrderRefundedAsync(
                order.Id, gatewayRefund.RefundReference, restock, refundedAt, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Keep the claim: the money is already returned, so allowing a retry could refund twice.
            _logger.LogCritical(
                ex,
                "Gateway refund {RefundReference} succeeded for Order {OrderId} but the order could not be updated. Manual reconciliation required.",
                gatewayRefund.RefundReference, order.Id);
            throw;
        }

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
            _correlationIdAccessor.CurrentCorrelationId), CancellationToken.None);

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
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (_paymentSettings?.EnableDummySimulator != true)
        {
            throw new NotFoundException("Dummy payment simulator is disabled.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.PaymentReference))
        {
            throw new ValidationException("PaymentReference is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Outcome))
        {
            throw new ValidationException("Outcome is required.");
        }

        var outcome = request.Outcome.Trim().ToLowerInvariant();
        if (outcome is not (EventSucceeded or EventFailed or EventCancelled))
        {
            throw new ValidationException($"Unsupported simulated outcome '{outcome}'.");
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
            EventType = outcome,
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
