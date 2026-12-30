using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IOrderService
{
    Task<CheckoutResult> CheckoutAsync(
        Guid userId,
        CreateOrderRequest? request,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    Task<OrderResponseDto> GetOrderByIdAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<PagedResult<OrderResponseDto>> GetUserOrdersAsync(
        Guid userId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
}