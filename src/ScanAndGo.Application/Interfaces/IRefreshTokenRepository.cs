using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public sealed record RefreshRotationResult(
    bool Found,
    bool ReuseDetected,
    bool Expired,
    Guid UserId,
    Guid FamilyId,
    int TokenVersion = 0);

public interface IRefreshTokenRepository
{
    /// <summary>
    /// Stores a new refresh token only if the user's TokenVersion still equals <paramref name="expectedTokenVersion"/>.
    /// Returns false when sessions were revoked after the caller loaded the user.
    /// </summary>
    Task<bool> TryCreateAsync(
        RefreshToken refreshToken,
        int expectedTokenVersion,
        CancellationToken cancellationToken = default);

    Task<RefreshRotationResult> RotateAsync(
        string currentTokenHash,
        string newTokenHash,
        DateTimeOffset newExpiresAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task RevokeByHashAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}
