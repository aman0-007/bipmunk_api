namespace ScanAndGo.Application.Interfaces;

public interface IExitPassTokenService
{
    (string Token, DateTimeOffset ExpiresAt) CreateToken(Guid orderId, Guid userId);
    bool TryValidateToken(string token, out Guid orderId, out Guid userId);
}
