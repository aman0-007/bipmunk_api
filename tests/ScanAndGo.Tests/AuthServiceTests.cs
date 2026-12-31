using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Tests;

public sealed class AuthServiceTests
{
    internal sealed class FakeUserRepository : IUserRepository
    {
        public List<User> Users { get; } = [];
        public bool ReturnConflictOnCreate { get; set; }
        public int RevokeAllSessionsCalls { get; private set; }

        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u => u.Id == id));

        public Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u => string.Equals(u.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));

        public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.Any(u => string.Equals(u.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));

        public Task<Guid?> TryCreateAsync(User user, CancellationToken cancellationToken = default)
        {
            if (ReturnConflictOnCreate) return Task.FromResult<Guid?>(null);
            user.Id = Guid.NewGuid();
            Users.Add(user);
            return Task.FromResult<Guid?>(user.Id);
        }

        public Task RecordFailedLoginAsync(Guid userId, int maxAttempts, TimeSpan lockoutDuration, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var u = Users.First(x => x.Id == userId);
            u.FailedLoginAttempts++;
            if (u.FailedLoginAttempts >= maxAttempts) u.LockoutUntil = nowUtc.Add(lockoutDuration);
            return Task.CompletedTask;
        }

        public Task ResetFailedLoginsAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            var u = Users.First(x => x.Id == userId);
            u.FailedLoginAttempts = 0;
            u.LockoutUntil = null;
            return Task.CompletedTask;
        }

        public Task<int> RevokeAllSessionsAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            RevokeAllSessionsCalls++;
            var u = Users.First(x => x.Id == userId);
            return Task.FromResult(++u.TokenVersion);
        }

        public Task<int?> SetRoleAsync(Guid userId, string role, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var u = Users.First(x => x.Id == userId);
            if (u.Role == Roles.Admin) return Task.FromResult<int?>(null);
            u.Role = role;
            return Task.FromResult<int?>(++u.TokenVersion);
        }

        public Task<int> UpdatePasswordAndRevokeSessionsAsync(Guid userId, string newPasswordHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var u = Users.First(x => x.Id == userId);
            u.PasswordHash = newPasswordHash;
            return Task.FromResult(++u.TokenVersion);
        }

        public Task<int?> AnonymizeAsync(Guid userId, string anonymizedEmail, string unusablePasswordHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
            => Task.FromResult<int?>(2);
    }

    private sealed class FakePasswordHasher : IPasswordHasher
    {
        public int VerifyDummyCalls { get; private set; }
        public int HashCalls { get; private set; }

        public string Hash(string password) { HashCalls++; return $"hash:{password}"; }
        public bool Verify(string password, string passwordHash) => passwordHash == $"hash:{password}";
        public void VerifyDummy(string password) => VerifyDummyCalls++;
    }

    private sealed class FakeTokenService : ITokenService
    {
        public TokenResult GenerateToken(User user) => new($"token-{user.Id}-v{user.TokenVersion}", 3600);
    }

    private static (AuthService Service, FakeUserRepository Users, FakeRefreshTokenRepository Refresh, FakePasswordResetTokenRepository Resets, FakePasswordHasher Hasher, CapturingEmailSender Email, InMemorySessionRevocationStore Sessions, NoOpAuditLogRepository Audit, NoOpAppMetrics Metrics) CreateSut()
    {
        var users = new FakeUserRepository();
        var refresh = new FakeRefreshTokenRepository();
        var resets = new FakePasswordResetTokenRepository();
        var hasher = new FakePasswordHasher();
        var email = new CapturingEmailSender();
        var sessions = new InMemorySessionRevocationStore();
        var audit = new NoOpAuditLogRepository();
        var metrics = new NoOpAppMetrics();
        var sut = new AuthService(users, refresh, resets, hasher, new FakeTokenService(), email, sessions, audit, new FixedCorrelationIdAccessor(), metrics, NullLogger<AuthService>.Instance);
        return (sut, users, refresh, resets, hasher, email, sessions, audit, metrics);
    }

    [Fact]
    public async Task RegisterAsync_NormalizesEmailAndForcesShopperRole()
    {
        var (sut, users, _, _, _, _, _, audit, _) = CreateSut();
        await sut.RegisterAsync(new RegisterRequest { Email = "  Alice@Example.COM ", Password = "StrongPassword123!" });

        var created = Assert.Single(users.Users);
        Assert.Equal("alice@example.com", created.Email);
        Assert.Equal(Roles.Shopper, created.Role);
        Assert.Null(typeof(RegisterRequest).GetProperty("Role"));
        Assert.Single(audit.Entries, e => e.Action == "user.registered");
    }

    [Fact]
    public async Task LoginRefreshReuseAndLogoutAll_FullSessionLifecycleWorks()
    {
        var (sut, users, _, _, hasher, _, sessions, audit, _) = CreateSut();
        var user = new User { Id = Guid.NewGuid(), Email = "user@example.com", PasswordHash = hasher.Hash("StrongPassword123!"), Role = Roles.Shopper, TokenVersion = 1 };
        users.Users.Add(user);

        var login = await sut.LoginAsync(new LoginRequest { Email = "user@example.com", Password = "StrongPassword123!" });
        Assert.NotEmpty(login.RefreshToken);

        // Rotate refresh token
        var refreshed = await sut.RefreshAsync(new RefreshTokenRequest { RefreshToken = login.RefreshToken });
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);

        // Replaying old rotated refresh token triggers family reuse detection
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.RefreshAsync(new RefreshTokenRequest { RefreshToken = login.RefreshToken }));
        Assert.Contains(audit.Entries, e => e.Action == "auth.refresh_reuse_detected");

        // Logout-all bumps TokenVersion in session store
        await sut.LogoutAllAsync(user.Id);
        Assert.Equal(1, users.RevokeAllSessionsCalls);
        Assert.Equal(2, await sessions.GetTokenVersionAsync(user.Id));
    }

    [Fact]
    public async Task LoginAsync_SessionsRevokedDuringLogin_ThrowsUnauthorized()
    {
        var (sut, users, refresh, _, hasher, _, _, _, _) = CreateSut();
        users.Users.Add(new User { Id = Guid.NewGuid(), Email = "race@example.com", PasswordHash = hasher.Hash("StrongPassword123!") });
        refresh.RejectCreate = true;

        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.LoginAsync(new LoginRequest { Email = "race@example.com", Password = "StrongPassword123!" }));
    }

    [Fact]
    public async Task RefreshAsync_IssuesAccessTokenWithVersionReadDuringRotation()
    {
        var (sut, users, refresh, _, _, _, _, _, _) = CreateSut();
        var user = new User { Id = Guid.NewGuid(), Email = "race@example.com", TokenVersion = 2 };
        users.Users.Add(user);
        // Sessions were revoked (version 1 -> 2) just after the rotation committed.
        refresh.NextRotation = new RefreshRotationResult(true, false, false, user.Id, Guid.NewGuid(), TokenVersion: 1);

        var result = await sut.RefreshAsync(new RefreshTokenRequest { RefreshToken = "raw" });

        Assert.Equal($"token-{user.Id}-v1", result.AccessToken);
    }

    [Fact]
    public async Task LoginAsync_LockedAccount_IsIndistinguishableFromUnknownAccount()
    {
        var (sut, users, _, _, hasher, _, _, _, _) = CreateSut();
        users.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            Email = "locked@example.com",
            PasswordHash = hasher.Hash("StrongPassword123!"),
            LockoutUntil = DateTimeOffset.UtcNow.AddMinutes(10)
        });

        var locked = await Assert.ThrowsAsync<UnauthorizedException>(() => sut.LoginAsync(new LoginRequest { Email = "locked@example.com", Password = "StrongPassword123!" }));
        var unknown = await Assert.ThrowsAsync<UnauthorizedException>(() => sut.LoginAsync(new LoginRequest { Email = "missing@example.com", Password = "StrongPassword123!" }));
        Assert.Equal(unknown.Message, locked.Message);
        Assert.Equal(2, hasher.VerifyDummyCalls);
    }

    [Fact]
    public async Task ForgotAndResetPassword_RevokesSessionsAndPreventsEnumeration()
    {
        var (sut, users, _, _, hasher, email, sessions, audit, _) = CreateSut();
        var user = new User { Id = Guid.NewGuid(), Email = "reset@example.com", PasswordHash = hasher.Hash("OldPassword123!"), Role = Roles.Shopper, TokenVersion = 1 };
        users.Users.Add(user);

        var r1 = await sut.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "missing@example.com" });
        var r2 = await sut.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "reset@example.com" });
        Assert.Equal(r1.Message, r2.Message);
        var sent = Assert.Single(email.Sent);

        await sut.ResetPasswordAsync(new ResetPasswordRequest { Token = sent.RawToken, NewPassword = "NewStrongPassword123!" });
        Assert.Equal(2, await sessions.GetTokenVersionAsync(user.Id));
        Assert.Contains(audit.Entries, e => e.Action == "auth.password_reset_completed");

        // Replaying used token fails
        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            sut.ResetPasswordAsync(new ResetPasswordRequest { Token = sent.RawToken, NewPassword = "AnotherPassword123!" }));
    }

    [Fact]
    public async Task ChangePassword_VerifiesCurrentAndBumpsTokenVersion()
    {
        var (sut, users, _, _, hasher, _, sessions, _, _) = CreateSut();
        var user = new User { Id = Guid.NewGuid(), Email = "cp@example.com", PasswordHash = hasher.Hash("OldPassword123!"), TokenVersion = 1 };
        users.Users.Add(user);

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest { CurrentPassword = "WrongPassword!", NewPassword = "NewPassword123!" }));

        await sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest { CurrentPassword = "OldPassword123!", NewPassword = "NewPassword123!" });
        Assert.Equal(2, await sessions.GetTokenVersionAsync(user.Id));
    }

    [Fact]
    public async Task LoginAsync_UnknownUser_ExecutesDummyVerify()
    {
        var (sut, _, _, _, hasher, _, _, _, metrics) = CreateSut();
        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.LoginAsync(new LoginRequest { Email = "missing@example.com", Password = "StrongPassword123!" }));
        Assert.Equal(1, hasher.VerifyDummyCalls);
        Assert.Equal(1, metrics.AuthFailures);
    }
}
