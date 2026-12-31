using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Application.DTOs;

public sealed record ExitPassDto(
    Guid OrderId,
    string Token,
    DateTimeOffset ExpiresAt,
    SoundTicketDto? SoundTicket);

/// <summary>Lets the shopper's phone send its pass by sound. Holds a secret. Times are Unix seconds.</summary>
public sealed record SoundTicketDto(
    string Purpose,
    int DomainId,
    long SubjectId,
    string Secret,
    long ValidUntil);

/// <summary>Lets a phone at the door recognise passes sent by sound. Holds a secret. Times are Unix seconds.</summary>
public sealed record SoundDoorKeyDto(
    int DomainId,
    string Secret,
    long ValidFrom,
    long ValidUntil);

public sealed class VerifySoundExitRequest
{
    /// <summary>The subjectId of the ticket that the door heard.</summary>
    [Range(1, long.MaxValue)]
    public long PassNumber { get; set; }
}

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
