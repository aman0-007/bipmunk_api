using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

/// <summary>
/// Registration payload. Role is intentionally excluded so callers cannot self-assign privileges.
/// </summary>
public sealed class RegisterRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(255)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    [MaxLength(72)]
    public string Password { get; set; } = string.Empty;
}

public sealed class LoginRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(255)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(72)]
    public string Password { get; set; } = string.Empty;
}

public sealed record AuthResponseDto(
    string AccessToken,
    string TokenType,
    int ExpiresInSeconds);

public sealed record RegisterResponseDto(string Message);

public sealed record TokenResult(
    string Token,
    int ExpiresInSeconds);
