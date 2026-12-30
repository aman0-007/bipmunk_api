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
    private sealed class FakeUserRepository : IUserRepository
    {
        public List<User> Users { get; } = [];
        public bool ReturnConflictOnCreate { get; set; }

        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u => u.Id == id));

        public Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.FirstOrDefault(u =>
                string.Equals(u.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));

        public Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default)
            => Task.FromResult(Users.Any(u =>
                string.Equals(u.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));

        public Task<Guid?> TryCreateAsync(User user, CancellationToken cancellationToken = default)
        {
            if (ReturnConflictOnCreate)
            {
                return Task.FromResult<Guid?>(null);
            }

            user.Id = Guid.NewGuid();
            Users.Add(user);
            return Task.FromResult<Guid?>(user.Id);
        }
    }

    private sealed class FakePasswordHasher : IPasswordHasher
    {
        public int VerifyDummyCalls { get; private set; }
        public int HashCalls { get; private set; }

        public string Hash(string password)
        {
            HashCalls++;
            return $"hash:{password}";
        }

        public bool Verify(string password, string passwordHash)
            => passwordHash == $"hash:{password}";

        public void VerifyDummy(string password)
        {
            VerifyDummyCalls++;
        }
    }

    private sealed class FakeTokenService : ITokenService
    {
        public TokenResult GenerateToken(User user) => new($"token-for-{user.Id}", 3600);
    }

    [Fact]
    public async Task RegisterAsync_NormalizesEmailAndForcesShopperRole()
    {
        var repo = new FakeUserRepository();
        var hasher = new FakePasswordHasher();
        var sut = new AuthService(repo, hasher, new FakeTokenService(), NullLogger<AuthService>.Instance);

        var response = await sut.RegisterAsync(new RegisterRequest
        {
            Email = "  Alice@Example.COM ",
            Password = "StrongPassword123!"
        });

        Assert.NotEmpty(response.Message);
        var created = Assert.Single(repo.Users);
        Assert.Equal("alice@example.com", created.Email);
        Assert.Equal(Roles.Shopper, created.Role);
        Assert.Null(typeof(RegisterRequest).GetProperty("Role"));
    }

    [Fact]
    public async Task RegisterAsync_DuplicateEmail_ReturnsSameGenericMessageWithoutDisclosing()
    {
        var repo = new FakeUserRepository();
        var hasher = new FakePasswordHasher();
        var sut = new AuthService(repo, hasher, new FakeTokenService(), NullLogger<AuthService>.Instance);

        var first = await sut.RegisterAsync(new RegisterRequest
        {
            Email = "bob@example.com",
            Password = "StrongPassword123!"
        });
        var second = await sut.RegisterAsync(new RegisterRequest
        {
            Email = "BOB@example.com",
            Password = "StrongPassword123!"
        });

        Assert.Equal(first.Message, second.Message);
        Assert.Single(repo.Users);
        Assert.Equal(2, hasher.HashCalls);
    }

    [Fact]
    public async Task RegisterAsync_WeakOrOversizedPassword_ThrowsValidationException()
    {
        var sut = new AuthService(
            new FakeUserRepository(),
            new FakePasswordHasher(),
            new FakeTokenService(),
            NullLogger<AuthService>.Instance);

        await Assert.ThrowsAsync<ValidationException>(() => sut.RegisterAsync(new RegisterRequest
        {
            Email = "a@b.com",
            Password = "short"
        }));

        await Assert.ThrowsAsync<ValidationException>(() => sut.RegisterAsync(new RegisterRequest
        {
            Email = "a@b.com",
            Password = new string('a', 73)
        }));

        await Assert.ThrowsAsync<ValidationException>(() => sut.RegisterAsync(new RegisterRequest
        {
            Email = "not-an-email",
            Password = "StrongPassword123!"
        }));
    }

    [Fact]
    public async Task LoginAsync_UnknownUser_ExecutesDummyVerifyAndThrowsUnauthorized()
    {
        var hasher = new FakePasswordHasher();
        var sut = new AuthService(
            new FakeUserRepository(),
            hasher,
            new FakeTokenService(),
            NullLogger<AuthService>.Instance);

        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.LoginAsync(new LoginRequest
        {
            Email = "missing@example.com",
            Password = "StrongPassword123!"
        }));

        Assert.Equal(1, hasher.VerifyDummyCalls);
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_ReturnsBearerToken()
    {
        var repo = new FakeUserRepository();
        var hasher = new FakePasswordHasher();
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            PasswordHash = hasher.Hash("StrongPassword123!"),
            Role = Roles.Shopper
        };
        repo.Users.Add(user);

        var sut = new AuthService(repo, hasher, new FakeTokenService(), NullLogger<AuthService>.Instance);
        var result = await sut.LoginAsync(new LoginRequest
        {
            Email = "USER@example.com",
            Password = "StrongPassword123!"
        });

        Assert.Equal("Bearer", result.TokenType);
        Assert.Equal(3600, result.ExpiresInSeconds);
        Assert.Equal($"token-for-{user.Id}", result.AccessToken);
    }
}
