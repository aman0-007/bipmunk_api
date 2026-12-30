using System.Text;
using System.Text.Json;
using Dapper;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class AuditLogRepository : IAuditLogRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public AuditLogRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO AuditLogs (ActorUserId, Action, EntityType, EntityId, Details, CorrelationId)
            VALUES (@ActorUserId, @Action, @EntityType, @EntityId, CAST(@Details AS jsonb), @CorrelationId);
            """;

        var detailsJson = entry.Details is null ? null : JsonSerializer.Serialize(entry.Details);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                entry.ActorUserId,
                entry.Action,
                entry.EntityType,
                entry.EntityId,
                Details = detailsJson,
                entry.CorrelationId
            },
            cancellationToken: cancellationToken));
    }

    public async Task<PagedResult<AuditLogDto>> GetPagedAsync(
        int page,
        int pageSize,
        string? action = null,
        CancellationToken cancellationToken = default)
    {
        var whereBuilder = new StringBuilder();
        var parameters = new DynamicParameters();

        if (!string.IsNullOrWhiteSpace(action))
        {
            whereBuilder.Append(" WHERE Action = @Action");
            parameters.Add("Action", action.Trim());
        }

        var countSql = $"SELECT COUNT(*) FROM AuditLogs{whereBuilder};";
        var itemsSql = $"""
            SELECT Id, ActorUserId, Action, EntityType, EntityId, Details::text AS Details, CorrelationId, CreatedAt
            FROM AuditLogs{whereBuilder}
            ORDER BY CreatedAt DESC, Id DESC
            LIMIT @Limit OFFSET @Offset;
            """;

        var offset = (long)(page - 1) * pageSize;
        parameters.Add("Limit", pageSize);
        parameters.Add("Offset", offset);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken));

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<AuditLogDto>([], page, pageSize, totalCount);
        }

        var rows = (await connection.QueryAsync<AuditLogDto>(
            new CommandDefinition(itemsSql, parameters, cancellationToken: cancellationToken))).ToList();

        return new PagedResult<AuditLogDto>(rows, page, pageSize, totalCount);
    }
}
