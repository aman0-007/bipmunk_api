using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<Guid?> TryCreateAsync(User user, CancellationToken cancellationToken = default);
    Task<bool> AnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        string unusablePasswordHash,
        CancellationToken cancellationToken = default);
}