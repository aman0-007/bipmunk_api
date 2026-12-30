using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required(AllowEmptyStrings = false, ErrorMessage = "Jwt:Key must be configured via environment variables or secret storage.")]
    [MinLength(32, ErrorMessage = "Jwt:Key must be at least 32 characters (256 bits) long.")]
    public string Key { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false, ErrorMessage = "Jwt:Issuer must be configured.")]
    public string Issuer { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false, ErrorMessage = "Jwt:Audience must be configured.")]
    public string Audience { get; set; } = string.Empty;

    [Range(5, 1440, ErrorMessage = "Jwt:ExpiryMinutes must be between 5 and 1440.")]
    public int ExpiryMinutes { get; set; } = 60;
}
