using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public interface IAuditLogRepository
{
    Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);
    Task<PagedResult<AuditLogDto>> GetPagedAsync(int page, int pageSize, string? action = null, CancellationToken cancellationToken = default);
}
