using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ScanAndGo.Infrastructure.Data;

public sealed partial class DatabaseMigration
{
    private const string EnsureHistoryTableSql = """
        CREATE TABLE IF NOT EXISTS SchemaMigrations (
            Version VARCHAR(255) PRIMARY KEY,
            AppliedAt TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """;

    private readonly DbConnectionFactory _connectionFactory;
    private readonly ILogger<DatabaseMigration> _logger;

    public DatabaseMigration(DbConnectionFactory connectionFactory, ILogger<DatabaseMigration> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task RunAsync(string direction, CancellationToken cancellationToken = default)
    {
        var normalizedDirection = direction.Trim().ToLowerInvariant();
        if (normalizedDirection is not ("up" or "down"))
        {
            throw new ArgumentException("Direction must be 'up' or 'down'.", nameof(direction));
        }

        var scriptsPath = ResolveScriptsPath();
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(EnsureHistoryTableSql, cancellationToken: cancellationToken));

        var appliedVersions = (await connection.QueryAsync<string>(
            new CommandDefinition(
                "SELECT Version FROM SchemaMigrations ORDER BY Version;",
                cancellationToken: cancellationToken)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (normalizedDirection == "up")
        {
            await ApplyPendingUpMigrationsAsync(connection, scriptsPath, appliedVersions, cancellationToken);
        }
        else
        {
            await RollbackLatestMigrationAsync(connection, scriptsPath, appliedVersions, cancellationToken);
        }
    }

    private async Task ApplyPendingUpMigrationsAsync(
        NpgsqlConnection connection,
        string scriptsPath,
        HashSet<string> appliedVersions,
        CancellationToken cancellationToken)
    {
        var scripts = Directory.GetFiles(scriptsPath, "*.up.sql")
            .Select(path => new MigrationScript(ExtractVersion(path, ".up.sql"), path))
            .OrderBy(script => ParseNumericVersion(script.Version))
            .ThenBy(script => script.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (scripts.Count == 0)
        {
            _logger.LogInformation("No up migration scripts found in {ScriptsPath}.", scriptsPath);
            return;
        }

        var pending = scripts.Where(s => !appliedVersions.Contains(s.Version)).ToList();
        if (pending.Count == 0)
        {
            _logger.LogInformation("Database is already up to date.");
            return;
        }

        foreach (var script in pending)
        {
            var sql = await File.ReadAllTextAsync(script.FilePath, cancellationToken);
            _logger.LogInformation("Applying migration {Version} ({FileName})...", script.Version, Path.GetFileName(script.FilePath));

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await connection.ExecuteAsync(new CommandDefinition(sql, transaction: transaction, cancellationToken: cancellationToken));
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO SchemaMigrations (Version) VALUES (@Version);",
                    new { script.Version },
                    transaction,
                    cancellationToken: cancellationToken));

                await transaction.CommitAsync(cancellationToken);
                _logger.LogInformation("Migration {Version} applied successfully.", script.Version);
            }
            catch (Exception ex)
            {
                await SafeRollbackAsync(transaction, script.Version, ex);
                throw;
            }
        }
    }

    private async Task RollbackLatestMigrationAsync(
        NpgsqlConnection connection,
        string scriptsPath,
        HashSet<string> appliedVersions,
        CancellationToken cancellationToken)
    {
        if (appliedVersions.Count == 0)
        {
            _logger.LogInformation("No applied migrations to roll back.");
            return;
        }

        var latestVersion = appliedVersions
            .OrderBy(ParseNumericVersion)
            .ThenBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Last();

        var downScriptPath = Path.Combine(scriptsPath, $"{latestVersion}.down.sql");
        if (!File.Exists(downScriptPath))
        {
            throw new FileNotFoundException($"Down migration script not found for version '{latestVersion}'.", downScriptPath);
        }

        var sql = await File.ReadAllTextAsync(downScriptPath, cancellationToken);
        _logger.LogInformation("Rolling back migration {Version} ({FileName})...", latestVersion, Path.GetFileName(downScriptPath));

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            await connection.ExecuteAsync(new CommandDefinition(sql, transaction: transaction, cancellationToken: cancellationToken));
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM SchemaMigrations WHERE Version = @Version;",
                new { Version = latestVersion },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            _logger.LogInformation("Migration {Version} rolled back successfully.", latestVersion);
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, latestVersion, ex);
            throw;
        }
    }

    private async Task SafeRollbackAsync(NpgsqlTransaction transaction, string version, Exception originalException)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception rollbackEx)
        {
            _logger.LogError(rollbackEx, "Failed to roll back migration {Version} after error: {OriginalError}", version, originalException.Message);
        }
    }

    private static string ResolveScriptsPath()
    {
        var baseDirScripts = Path.Combine(AppContext.BaseDirectory, "Data", "Scripts");
        if (Directory.Exists(baseDirScripts))
        {
            return baseDirScripts;
        }

        throw new DirectoryNotFoundException($"Migration scripts directory not found at '{baseDirScripts}'. Ensure SQL scripts are copied to the output directory.");
    }

    private static string ExtractVersion(string filePath, string suffix)
    {
        var fileName = Path.GetFileName(filePath);
        return fileName[..^suffix.Length];
    }

    private static int ParseNumericVersion(string version)
    {
        var match = DigitsRegex().Match(version);
        return match.Success && int.TryParse(match.Value, out var number) ? number : int.MaxValue;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    private sealed record MigrationScript(string Version, string FilePath);
}
