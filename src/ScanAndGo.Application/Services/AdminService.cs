using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Application.Services;

public sealed class AdminService : IAdminService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxActionLength = 100;

    private readonly IOrderRepository _orderRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISessionRevocationStore _sessionRevocationStore;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;

    public AdminService(
        IOrderRepository orderRepository,
        IUserRepository userRepository,
        ISessionRevocationStore sessionRevocationStore,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor)
    {
        _orderRepository = orderRepository;
        _userRepository = userRepository;
        _sessionRevocationStore = sessionRevocationStore;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
    }

    public async Task<PagedResult<OrderResponseDto>> GetOrdersAsync(
        int page = 1,
        int pageSize = DefaultPageSize,
        string? status = null,
        Guid? userId = null,
        Guid? storeId = null,
        CancellationToken cancellationToken = default)
    {
        var safePageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        var safePage = Math.Clamp(page, 1, int.MaxValue / safePageSize);

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmed = status.Trim();
            normalizedStatus = trimmed.ToLowerInvariant() switch
            {
                "pending" => OrderStatuses.Pending,
                "completed" => OrderStatuses.Completed,
                "cancelled" => OrderStatuses.Cancelled,
                "refunded" => OrderStatuses.Refunded,
                _ => throw new ValidationException("Invalid order status filter.")
            };
        }

        return await _orderRepository.GetAllPagedAsync(
            safePage, safePageSize, normalizedStatus, userId, storeId, cancellationToken);
    }

    public async Task CancelOrderAsync(Guid orderId, Guid adminUserId, CancellationToken cancellationToken = default)
    {
        if (adminUserId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        var result = await _orderRepository.CancelOrderByIdWithRestockAsync(orderId, cancellationToken);
        if (!result.Found)
        {
            throw new NotFoundException("Order was not found.");
        }

        if (result.AlreadyProcessed)
        {
            throw new ConflictException($"Order cannot be cancelled because its status is '{result.OrderStatus}'.");
        }

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            adminUserId,
            "order.cancelled_by_admin",
            "Order",
            orderId.ToString(),
            new { NewStatus = result.OrderStatus },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }

    public async Task SetUserRoleAsync(
        SetUserRoleRequest? request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (adminUserId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Email))
        {
            throw new ValidationException("Email is required.");
        }

        var role = request.Role?.Trim().ToLowerInvariant() switch
        {
            "staff" => Roles.Staff,
            "shopper" => Roles.Shopper,
            _ => throw new ValidationException("Role must be 'Staff' or 'Shopper'.")
        };

        var user = await _userRepository.GetByEmailAsync(request.Email.Trim().ToLowerInvariant(), cancellationToken)
            ?? throw new NotFoundException("User account was not found.");

        if (string.Equals(user.Role, role, StringComparison.Ordinal))
        {
            return;
        }

        var newTokenVersion = await _userRepository.SetRoleAsync(user.Id, role, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new ConflictException("The role of an admin account cannot be changed.");

        await _sessionRevocationStore.SetTokenVersionAsync(user.Id, newTokenVersion, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            adminUserId,
            "user.role_changed",
            "User",
            user.Id.ToString(),
            new { OldRole = user.Role, NewRole = role },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);
    }

    public async Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        int page = 1,
        int pageSize = DefaultPageSize,
        string? action = null,
        CancellationToken cancellationToken = default)
    {
        var safePageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        var safePage = Math.Clamp(page, 1, int.MaxValue / safePageSize);
        var safeAction = string.IsNullOrWhiteSpace(action) ? null : action.Trim();
        if (safeAction is { Length: > MaxActionLength })
        {
            throw new ValidationException($"Action filter must not exceed {MaxActionLength} characters.");
        }

        return await _auditLogRepository.GetPagedAsync(safePage, safePageSize, safeAction, cancellationToken);
    }
}
