using System.ComponentModel.DataAnnotations;

namespace ScanAndGo.Infrastructure.Security;

public sealed class ExitPassOptions
{
    public const string SectionName = "ExitPass";

    public string Secret { get; set; } = string.Empty;

    [Range(1, 240, ErrorMessage = "ExitPass:ExpiryMinutes must be between 1 and 240.")]
    public int ExpiryMinutes { get; set; } = 30;
}
