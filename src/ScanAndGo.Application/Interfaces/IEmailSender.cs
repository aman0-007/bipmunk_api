namespace ScanAndGo.Application.Interfaces;

public interface IEmailSender
{
    Task SendPasswordResetAsync(
        string recipientEmail,
        string rawResetToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);
}
