using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Application.Services;

public sealed class ExitPassService : IExitPassService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IExitPassTokenService _tokenService;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<ExitPassService> _logger;

    public ExitPassService(
        IOrderRepository orderRepository,
        IExitPassTokenService tokenService,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        IAppMetrics metrics,
        ILogger<ExitPassService> logger)
    {
        _orderRepository = orderRepository;
        _tokenService = tokenService;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<ExitPassDto> IssueExitPassAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        var order = await _orderRepository.GetByIdAsync(orderId, userId, isAdmin, cancellationToken);
        if (order is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (!string.Equals(order.Status, OrderStatuses.Completed, StringComparison.Ordinal))
        {
            throw new ConflictException("Exit pass can only be issued for paid, completed orders.");
        }

        if (order.ExitedAt is not null)
        {
            throw new ConflictException("This order has already been verified for exit.");
        }

        var (token, expiresAt) = _tokenService.CreateToken(order.Id, order.UserId);
        return new ExitPassDto(order.Id, token, expiresAt);
    }

    public async Task<ExitVerificationResult> VerifyAndConsumeExitPassAsync(
        VerifyExitRequest? request,
        Guid staffUserId,
        CancellationToken cancellationToken = default)
    {
        if (staffUserId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Token))
        {
            throw new ValidationException("Exit pass token is required.");
        }

        var trimmedToken = request.Token.Trim();
        if (trimmedToken.Length > 512)
        {
            throw new ValidationException("Exit pass token must not exceed 512 characters.");
        }

        if (!_tokenService.TryValidateToken(trimmedToken, out var orderId, out var userId))
        {
            _logger.LogWarning("Rejected invalid or expired exit pass token by StaffUserId {StaffUserId}.", staffUserId);
            throw new UnauthorizedException("Invalid or expired exit pass token.");
        }

        var now = DateTimeOffset.UtcNow;
        var transition = await _orderRepository.MarkOrderExitedAsync(orderId, userId, now, cancellationToken);
        if (!transition.Found)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (transition.NotCompleted)
        {
            throw new ConflictException("Order payment is not completed.");
        }

        if (transition.AlreadyExited)
        {
            throw new ConflictException("This exit pass has already been used.");
        }

        _metrics.RecordExitVerified();
        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            staffUserId,
            "order.exit_verified",
            "Order",
            orderId.ToString(),
            new { OrderOwnerId = userId, ExitedAt = transition.ExitedAt },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        return new ExitVerificationResult(
            orderId,
            Verified: true,
            ExitedAt: transition.ExitedAt ?? now,
            TotalAmount: transition.TotalAmount,
            ItemCount: transition.ItemCount);
    }
}
