using Dapper;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class PasswordResetTokenRepository : IPasswordResetTokenRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public PasswordResetTokenRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task CreateAsync(
        Guid userId,
        string tokenHash,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO PasswordResetTokens (UserId, TokenHash, ExpiresAt)
            VALUES (@UserId, @TokenHash, @ExpiresAt);
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAtUtc.ToUniversalTime() },
            cancellationToken: cancellationToken));
    }

    public async Task<PasswordResetConsumeResult> ConsumeAndResetPasswordAsync(
        string tokenHash,
        string newPasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            // First look up UserId without locking PasswordResetTokens so we can lock Users -> RefreshTokens -> PasswordResetTokens
            // in the same order as UserRepository.AnonymizeAsync and avoid cross-table deadlocks.
            var userId = await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT UserId FROM PasswordResetTokens WHERE TokenHash = @TokenHash;",
                new { TokenHash = tokenHash },
                transaction,
                cancellationToken: cancellationToken));

            if (userId is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PasswordResetConsumeResult(false, Guid.Empty, 0);
            }

            var lockedUser = await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT Id FROM Users WHERE Id = @UserId FOR UPDATE;",
                new { UserId = userId.Value },
                transaction,
                cancellationToken: cancellationToken));

            if (lockedUser is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PasswordResetConsumeResult(false, Guid.Empty, 0);
            }

            const string selectSql = """
                SELECT Id, UserId, ExpiresAt, UsedAt
                FROM PasswordResetTokens
                WHERE TokenHash = @TokenHash
                FOR UPDATE;
                """;

            var row = await connection.QuerySingleOrDefaultAsync<ResetTokenRow>(
                new CommandDefinition(selectSql, new { TokenHash = tokenHash }, transaction, cancellationToken: cancellationToken));

            if (row is null || row.UsedAt is not null || row.ExpiresAt <= nowUtc)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PasswordResetConsumeResult(false, Guid.Empty, 0);
            }

            // Update password, clear lockout, and bump TokenVersion to invalidate existing JWTs.
            const string updateUserSql = """
                UPDATE Users
                SET PasswordHash = @NewPasswordHash,
                    FailedLoginAttempts = 0,
                    LockoutUntil = NULL,
                    TokenVersion = TokenVersion + 1
                WHERE Id = @UserId
                RETURNING TokenVersion;
                """;

            var newTokenVersion = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                updateUserSql,
                new { row.UserId, NewPasswordHash = newPasswordHash },
                transaction,
                cancellationToken: cancellationToken));

            // Revoke all refresh tokens.
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE RefreshTokens SET RevokedAt = @Now WHERE UserId = @UserId AND RevokedAt IS NULL;",
                new { row.UserId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            // Mark all active reset tokens for this user as used.
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE PasswordResetTokens SET UsedAt = @Now WHERE UserId = @UserId AND UsedAt IS NULL;",
                new { row.UserId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return new PasswordResetConsumeResult(true, row.UserId, newTokenVersion);
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                // Preserve original exception.
            }
            throw;
        }
    }

    private sealed class ResetTokenRow
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? UsedAt { get; set; }
    }
}
