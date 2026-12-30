using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IAuthService
{
    Task<RegisterResponseDto> RegisterAsync(RegisterRequest? request, CancellationToken cancellationToken = default);
    Task<AuthResponseDto> LoginAsync(LoginRequest? request, CancellationToken cancellationToken = default);
    Task<AuthResponseDto> RefreshAsync(RefreshTokenRequest? request, CancellationToken cancellationToken = default);
    Task LogoutAsync(LogoutRequest? request, CancellationToken cancellationToken = default);
    Task LogoutAllAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ForgotPasswordResponseDto> ForgotPasswordAsync(ForgotPasswordRequest? request, CancellationToken cancellationToken = default);
    Task ResetPasswordAsync(ResetPasswordRequest? request, CancellationToken cancellationToken = default);
    Task ChangePasswordAsync(Guid userId, ChangePasswordRequest? request, CancellationToken cancellationToken = default);
}
