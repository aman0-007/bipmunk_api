using System.Threading.Channels;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Notifications;

/// <summary>
/// Sends emails over SMTP in the background, so a request never waits for the mail server. Waiting
/// would also make "forgot password" slower for addresses that have an account, and so reveal them.
/// </summary>
public sealed class SmtpEmailSender : BackgroundService, IEmailSender
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    private readonly EmailOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly Channel<MimeMessage> _queue = Channel.CreateBounded<MimeMessage>(500);

    public SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public Task SendPasswordResetAsync(
        string recipientEmail,
        string rawResetToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        var minutesValid = Math.Max(1, (int)Math.Round((expiresAtUtc - DateTimeOffset.UtcNow).TotalMinutes));
        var message = PasswordResetEmail.Create(_options, recipientEmail, rawResetToken, minutesValid);
        if (!_queue.Writer.TryWrite(message))
        {
            _logger.LogError("The email queue is full, so a password reset email was dropped.");
        }

        return Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            await SendWithRetriesAsync(message, stoppingToken);
        }
    }

    // Never logs the recipient or the message, which holds the reset code.
    private async Task SendWithRetriesAsync(MimeMessage message, CancellationToken stoppingToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await SendAsync(message, stoppingToken);
                _logger.LogInformation("Password reset email sent.");
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                if (attempt == RetryDelays.Length)
                {
                    _logger.LogError(ex, "A password reset email could not be sent after {Attempts} tries.", attempt + 1);
                    return;
                }

                _logger.LogWarning("Sending an email failed ({Reason}). Trying again shortly.", ex.GetType().Name);
                await Task.Delay(RetryDelays[attempt], stoppingToken);
            }
        }
    }

    private async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        var security = !_options.UseTls
            ? SecureSocketOptions.None
            : _options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;

        using var client = new SmtpClient { Timeout = 15_000 };
        await client.ConnectAsync(_options.Host, _options.Port, security, cancellationToken);
        if (!string.IsNullOrEmpty(_options.Username))
        {
            await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
