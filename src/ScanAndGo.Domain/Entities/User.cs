using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Domain.Entities;

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = Roles.Shopper;
    public int FailedLoginAttempts { get; set; }
    public DateTimeOffset? LockoutUntil { get; set; }
    public int TokenVersion { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}