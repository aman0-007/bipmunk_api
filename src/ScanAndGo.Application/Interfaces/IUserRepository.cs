using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<Guid?> TryCreateAsync(User user, CancellationToken cancellationToken = default);

    Task RecordFailedLoginAsync(
        Guid userId,
        int maxAttempts,
        TimeSpan lockoutDuration,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task ResetFailedLoginsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically bumps TokenVersion and revokes every refresh token; returns the new TokenVersion.
    /// </summary>
    Task<int> RevokeAllSessionsAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the role of a non-admin user and revokes their sessions, since the role is embedded in issued JWTs.
    /// Returns the new TokenVersion, or null when the user is missing or is an admin.
    /// </summary>
    Task<int?> SetRoleAsync(Guid userId, string role, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task<int> UpdatePasswordAndRevokeSessionsAsync(
        Guid userId,
        string newPasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task<int?> AnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        string unusablePasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}