using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public sealed record RefreshRotationResult(
    bool Found,
    bool ReuseDetected,
    bool Expired,
    Guid UserId,
    Guid FamilyId);

public interface IRefreshTokenRepository
{
    Task CreateAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default);

    Task<RefreshRotationResult> RotateAsync(
        string currentTokenHash,
        string newTokenHash,
        DateTimeOffset newExpiresAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task RevokeByHashAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}
