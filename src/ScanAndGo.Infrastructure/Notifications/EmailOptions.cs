using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.Notifications;

/// <summary>The SMTP account that sends password reset emails. Leave Host empty to send none.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;

    [Range(1, 65535, ErrorMessage = "Email:Port must be between 1 and 65535.")]
    public int Port { get; set; } = 587;

    /// <summary>Port 465 encrypts from the start and other ports use STARTTLS. Turn off only for a local test server.</summary>
    public bool UseTls { get; set; } = true;

    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "bipmunk";

    /// <summary>Where the website runs. Emails link to its reset page; without it they hold only the code.</summary>
    public string WebsiteUrl { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host);

    public bool HasValidWebsiteUrl =>
        string.IsNullOrWhiteSpace(WebsiteUrl)
        || (Uri.TryCreate(WebsiteUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp));
}
