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

    public async Task CreateAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO RefreshTokens (UserId, TokenHash, FamilyId, ExpiresAt)
            VALUES (@UserId, @TokenHash, @FamilyId, @ExpiresAt);
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                refreshToken.UserId,
                refreshToken.TokenHash,
                refreshToken.FamilyId,
                ExpiresAt = refreshToken.ExpiresAt.ToUniversalTime()
            },
            cancellationToken: cancellationToken));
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
            return new RefreshRotationResult(true, ReuseDetected: false, Expired: false, existing.UserId, existing.FamilyId);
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

    public async Task RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE RefreshTokens
            SET RevokedAt = @Now
            WHERE UserId = @UserId
              AND RevokedAt IS NULL;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { UserId = userId, Now = nowUtc.ToUniversalTime() },
            cancellationToken: cancellationToken));
    }
}
