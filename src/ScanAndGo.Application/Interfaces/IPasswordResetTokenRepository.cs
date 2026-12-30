namespace ScanAndGo.Application.Interfaces;

public sealed record PasswordResetConsumeResult(bool Succeeded, Guid UserId, int NewTokenVersion);

public interface IPasswordResetTokenRepository
{
    Task CreateAsync(Guid userId, string tokenHash, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default);

    Task<PasswordResetConsumeResult> ConsumeAndResetPasswordAsync(
        string tokenHash,
        string newPasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}
