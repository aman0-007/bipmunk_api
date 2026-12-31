using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IAdminService
{
    Task<PagedResult<OrderResponseDto>> GetOrdersAsync(
        int page = 1,
        int pageSize = 20,
        string? status = null,
        Guid? userId = null,
        Guid? storeId = null,
        CancellationToken cancellationToken = default);

    Task CancelOrderAsync(Guid orderId, Guid adminUserId, CancellationToken cancellationToken = default);

    Task SetUserRoleAsync(SetUserRoleRequest? request, Guid adminUserId, CancellationToken cancellationToken = default);

    Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        int page = 1,
        int pageSize = 20,
        string? action = null,
        CancellationToken cancellationToken = default);
}
