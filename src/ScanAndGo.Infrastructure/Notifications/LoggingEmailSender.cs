using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Notifications;

/// <summary>
/// Used while Email:Host is empty: writes the reset code to the log in Development and sends nothing.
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
            _logger.LogWarning("A password reset was requested, but no email was sent because Email:Host is not set.");
        }

        return Task.CompletedTask;
    }
}
