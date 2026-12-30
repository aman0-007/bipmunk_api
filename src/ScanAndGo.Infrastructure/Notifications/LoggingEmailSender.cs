using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Notifications;

/// <summary>
/// Dummy email sender for local/dev workflows. Replace with SMTP / SendGrid / SES in production.
/// Never logs raw reset tokens outside Development.
/// </summary>
public sealed class LoggingEmailSender : IEmailSender
{
    private readonly ILogger<LoggingEmailSender> _logger;
    private readonly IHostEnvironment _environment;

    public LoggingEmailSender(ILogger<LoggingEmailSender> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public Task SendPasswordResetAsync(
        string recipientEmail,
        string rawResetToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (_environment.IsDevelopment())
        {
            _logger.LogInformation(
                "[DEV EMAIL] Password reset token generated for {Email} (expires {ExpiresAt:O}): {Token}",
                recipientEmail, expiresAtUtc, rawResetToken);
        }
        else
        {
            _logger.LogInformation(
                "Password reset email queued for delivery (expires {ExpiresAt:O}). Configure a real IEmailSender provider for production delivery.",
                expiresAtUtc);
        }

        return Task.CompletedTask;
    }
}
