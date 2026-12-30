using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed record ExitPassDto(
    Guid OrderId,
    string Token,
    DateTimeOffset ExpiresAt);

public sealed class VerifyExitRequest
{
    [Required]
    [MaxLength(512)]
    public string Token { get; set; } = string.Empty;
}

public sealed record ExitVerificationResult(
    Guid OrderId,
    bool Verified,
    DateTimeOffset ExitedAt,
    decimal TotalAmount,
    int ItemCount);
