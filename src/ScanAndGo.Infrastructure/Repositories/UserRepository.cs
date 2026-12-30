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
            SELECT Id, Email, PasswordHash, Role, CreatedAt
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
            SELECT Id, Email, PasswordHash, Role, CreatedAt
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

    public async Task<bool> AnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        string unusablePasswordHash,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Users
            SET Email = @Email,
                PasswordHash = @PasswordHash,
                Role = @Role
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { Id = userId, Email = anonymizedEmail, PasswordHash = unusablePasswordHash, Role = Roles.Shopper },
            cancellationToken: cancellationToken));

        return affected == 1;
    }
}