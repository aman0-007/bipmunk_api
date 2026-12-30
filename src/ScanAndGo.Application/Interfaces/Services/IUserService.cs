namespace ScanAndGo.Application.Interfaces.Services;

public interface IUserService
{
    Task AnonymizeAccountAsync(Guid userId, CancellationToken cancellationToken = default);
}
