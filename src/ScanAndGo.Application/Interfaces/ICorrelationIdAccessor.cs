namespace ScanAndGo.Application.Interfaces;

public interface ICorrelationIdAccessor
{
    string? CurrentCorrelationId { get; }
}
