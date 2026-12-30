namespace ScanAndGo.Application.Interfaces;

public interface ISessionRevocationStore
{
    Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default);
    Task SetTokenVersionAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default);
}
