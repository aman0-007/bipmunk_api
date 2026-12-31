using Dapper;
using Npgsql;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public UserRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, Email, PasswordHash, Role, FailedLoginAttempts, LockoutUntil, TokenVersion, CreatedAt
            FROM Users
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<User>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, Email, PasswordHash, Role, FailedLoginAttempts, LockoutUntil, TokenVersion, CreatedAt
            FROM Users
            WHERE LOWER(Email) = LOWER(@Email)
            LIMIT 1;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<User>(
            new CommandDefinition(sql, new { Email = normalizedEmail }, cancellationToken: cancellationToken));
    }

    public async Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT EXISTS(
                SELECT 1
                FROM Users
                WHERE LOWER(Email) = LOWER(@Email)
            );
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(sql, new { Email = normalizedEmail }, cancellationToken: cancellationToken));
    }

    public async Task<Guid?> TryCreateAsync(User user, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO Users (Email, PasswordHash, Role)
            VALUES (@Email, @PasswordHash, @Role)
            RETURNING Id;
            """;

        var role = string.IsNullOrWhiteSpace(user.Role) ? Roles.Shopper : user.Role;
        var email = user.Email.Trim().ToLowerInvariant();

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        try
        {
            return await connection.ExecuteScalarAsync<Guid>(
                new CommandDefinition(
                    sql,
                    new { Email = email, user.PasswordHash, Role = role },
                    cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    public async Task RecordFailedLoginAsync(
        Guid userId,
        int maxAttempts,
        TimeSpan lockoutDuration,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Users
            SET FailedLoginAttempts = CASE
                    WHEN LockoutUntil IS NOT NULL AND LockoutUntil <= @Now THEN 1
                    ELSE LEAST(FailedLoginAttempts + 1, 1000000)
                END,
                LockoutUntil = CASE
                    WHEN LockoutUntil IS NOT NULL AND LockoutUntil <= @Now THEN NULL
                    WHEN FailedLoginAttempts + 1 >= @MaxAttempts THEN @LockoutUntil
                    ELSE LockoutUntil
                END
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                Id = userId,
                MaxAttempts = maxAttempts,
                Now = nowUtc.ToUniversalTime(),
                LockoutUntil = nowUtc.Add(lockoutDuration).ToUniversalTime()
            },
            cancellationToken: cancellationToken));
    }

    public async Task ResetFailedLoginsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Users
            SET FailedLoginAttempts = 0,
                LockoutUntil = NULL
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql, new { Id = userId }, cancellationToken: cancellationToken));
    }

    public async Task<int> RevokeAllSessionsAsync(
        Guid userId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var newVersion = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                "UPDATE Users SET TokenVersion = TokenVersion + 1 WHERE Id = @Id RETURNING TokenVersion;",
                new { Id = userId },
                transaction,
                cancellationToken: cancellationToken));

            if (newVersion is null)
            {
                throw new ScanAndGo.Application.Exceptions.NotFoundException("User account was not found.");
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE RefreshTokens SET RevokedAt = @Now WHERE UserId = @Id AND RevokedAt IS NULL;",
                new { Id = userId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return newVersion.Value;
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    public async Task<int?> SetRoleAsync(
        Guid userId,
        string role,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var newVersion = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                """
                UPDATE Users
                SET Role = @Role, TokenVersion = TokenVersion + 1
                WHERE Id = @Id
                  AND Role <> 'Admin'
                RETURNING TokenVersion;
                """,
                new { Id = userId, Role = role },
                transaction,
                cancellationToken: cancellationToken));

            if (newVersion is not null)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE RefreshTokens SET RevokedAt = @Now WHERE UserId = @Id AND RevokedAt IS NULL;",
                    new { Id = userId, Now = nowUtc.ToUniversalTime() },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            await transaction.CommitAsync(cancellationToken);
            return newVersion;
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    public async Task<int> UpdatePasswordAndRevokeSessionsAsync(
        Guid userId,
        string newPasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string updateUserSql = """
                UPDATE Users
                SET PasswordHash = @PasswordHash,
                    FailedLoginAttempts = 0,
                    LockoutUntil = NULL,
                    TokenVersion = TokenVersion + 1
                WHERE Id = @Id
                RETURNING TokenVersion;
                """;

            var newVersion = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                updateUserSql,
                new { Id = userId, PasswordHash = newPasswordHash },
                transaction,
                cancellationToken: cancellationToken));

            if (newVersion is null)
            {
                await transaction.CommitAsync(cancellationToken);
                throw new ScanAndGo.Application.Exceptions.NotFoundException("User account was not found.");
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE RefreshTokens SET RevokedAt = @Now WHERE UserId = @Id AND RevokedAt IS NULL;",
                new { Id = userId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE PasswordResetTokens SET UsedAt = @Now WHERE UserId = @Id AND UsedAt IS NULL;",
                new { Id = userId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return newVersion.Value;
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    public async Task<int?> AnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        string unusablePasswordHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string sql = """
                UPDATE Users
                SET Email = @Email,
                    PasswordHash = @PasswordHash,
                    Role = @Role,
                    FailedLoginAttempts = 0,
                    LockoutUntil = NULL,
                    TokenVersion = TokenVersion + 1
                WHERE Id = @Id
                RETURNING TokenVersion;
                """;

            var newVersion = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                sql,
                new { Id = userId, Email = anonymizedEmail, PasswordHash = unusablePasswordHash, Role = Roles.Shopper },
                transaction,
                cancellationToken: cancellationToken));

            if (newVersion is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return null;
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE RefreshTokens SET RevokedAt = @Now WHERE UserId = @Id AND RevokedAt IS NULL;",
                new { Id = userId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE PasswordResetTokens SET UsedAt = @Now WHERE UserId = @Id AND UsedAt IS NULL;",
                new { Id = userId, Now = nowUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return newVersion;
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    private static async Task SafeRollbackAsync(NpgsqlTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Preserve the original exception if the connection is already faulted.
        }
    }
}