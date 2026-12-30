namespace ScanAndGo.Application.DTOs;

public sealed class AuditLogDto
{
    public Guid Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? CorrelationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record AuditLogEntry(
    Guid? ActorUserId,
    string Action,
    string EntityType,
    string? EntityId,
    object? Details = null,
    string? CorrelationId = null);
