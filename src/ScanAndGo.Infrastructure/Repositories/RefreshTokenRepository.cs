using Dapper;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Entities;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public RefreshTokenRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<bool> TryCreateAsync(
        RefreshToken refreshToken,
        int expectedTokenVersion,
        CancellationToken cancellationToken = default)
    {
        // FOR SHARE waits for an in-flight session revocation and then re-checks TokenVersion.
        const string sql = """
            INSERT INTO RefreshTokens (UserId, TokenHash, FamilyId, ExpiresAt)
            SELECT u.Id, @TokenHash, @FamilyId, @ExpiresAt
            FROM Users u
            WHERE u.Id = @UserId
              AND u.TokenVersion = @ExpectedTokenVersion
            FOR SHARE;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                refreshToken.UserId,
                refreshToken.TokenHash,
                refreshToken.FamilyId,
                ExpiresAt = refreshToken.ExpiresAt.ToUniversalTime(),
                ExpectedTokenVersion = expectedTokenVersion
            },
            cancellationToken: cancellationToken));

        return inserted == 1;
    }

    public async Task<RefreshRotationResult> RotateAsync(
        string currentTokenHash,
        string newTokenHash,
        DateTimeOffset newExpiresAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            // Lock Users before RefreshTokens, as every revocation path does. A concurrent password change,
            // reset or logout-all then runs entirely before or after this rotation and cannot miss the new token.
            var tokenVersion = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                """
                SELECT TokenVersion
                FROM Users
                WHERE Id = (SELECT UserId FROM RefreshTokens WHERE TokenHash = @TokenHash)
                FOR SHARE;
                """,
                new { TokenHash = currentTokenHash },
                transaction,
                cancellationToken: cancellationToken));

            if (tokenVersion is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new RefreshRotationResult(false, false, false, Guid.Empty, Guid.Empty);
            }

            const string selectSql = """
                SELECT Id, UserId, TokenHash, FamilyId, ExpiresAt, RevokedAt, ReplacedByTokenHash
                FROM RefreshTokens
                WHERE TokenHash = @TokenHash
                FOR UPDATE;
                """;

            var existing = await connection.QuerySingleOrDefaultAsync<RefreshToken>(
                new CommandDefinition(
                    selectSql,
                    new { TokenHash = currentTokenHash },
                    transaction,
                    cancellationToken: cancellationToken));

            if (existing is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new RefreshRotationResult(false, false, false, Guid.Empty, Guid.Empty);
            }

            // If a revoked or already-rotated token is presented again, revoke the entire token family!
            if (existing.RevokedAt is not null || !string.IsNullOrEmpty(existing.ReplacedByTokenHash))
            {
                const string revokeFamilySql = """
                    UPDATE RefreshTokens
                    SET RevokedAt = COALESCE(RevokedAt, @Now)
                    WHERE FamilyId = @FamilyId;
                    """;

                await connection.ExecuteAsync(new CommandDefinition(
                    revokeFamilySql,
                    new { existing.FamilyId, Now = nowUtc.ToUniversalTime() },
                    transaction,
                    cancellationToken: cancellationToken));

                await transaction.CommitAsync(cancellationToken);
                return new RefreshRotationResult(true, ReuseDetected: true, Expired: false, existing.UserId, existing.FamilyId);
            }

            if (existing.ExpiresAt <= nowUtc)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE RefreshTokens SET RevokedAt = @Now WHERE Id = @Id;",
                    new { existing.Id, Now = nowUtc.ToUniversalTime() },
                    transaction,
                    cancellationToken: cancellationToken));

                await transaction.CommitAsync(cancellationToken);
                return new RefreshRotationResult(true, ReuseDetected: false, Expired: true, existing.UserId, existing.FamilyId);
            }

            const string revokeCurrentSql = """
                UPDATE RefreshTokens
                SET RevokedAt = @Now, ReplacedByTokenHash = @NewTokenHash
                WHERE Id = @Id;
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                revokeCurrentSql,
                new { existing.Id, Now = nowUtc.ToUniversalTime(), NewTokenHash = newTokenHash },
                transaction,
                cancellationToken: cancellationToken));

            const string insertNewSql = """
                INSERT INTO RefreshTokens (UserId, TokenHash, FamilyId, ExpiresAt)
                VALUES (@UserId, @TokenHash, @FamilyId, @ExpiresAt);
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                insertNewSql,
                new
                {
                    existing.UserId,
                    TokenHash = newTokenHash,
                    existing.FamilyId,
                    ExpiresAt = newExpiresAtUtc.ToUniversalTime()
                },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return new RefreshRotationResult(
                true, ReuseDetected: false, Expired: false, existing.UserId, existing.FamilyId, tokenVersion.Value);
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

    public async Task RevokeByHashAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE RefreshTokens
            SET RevokedAt = COALESCE(RevokedAt, @Now)
            WHERE TokenHash = @TokenHash;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { TokenHash = tokenHash, Now = nowUtc.ToUniversalTime() },
            cancellationToken: cancellationToken));
    }
}
