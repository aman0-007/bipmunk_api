using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void JwtTokenService_GeneratesValidTokenWithExpectedClaimsAndExpiry()
    {
        var options = Options.Create(new JwtOptions
        {
            Key = "0123456789abcdef0123456789abcdef0123456789abcdef",
            Issuer = "ScanAndGoApi",
            Audience = "ScanAndGoApp",
            ExpiryMinutes = 30
        });

        var service = new JwtTokenService(options);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "shopper@example.com",
            Role = Roles.Shopper
        };

        var result = service.GenerateToken(user);
        var token = new JsonWebTokenHandler().ReadJsonWebToken(result.Token);

        Assert.Equal(1800, result.ExpiresInSeconds);
        Assert.Equal("HS256", token.Alg);
        Assert.Equal(user.Id.ToString(), token.Subject);
        Assert.Equal(user.Email, token.GetClaim(JwtRegisteredClaimNames.Email).Value);
        Assert.Equal(Roles.Shopper, token.GetClaim("role").Value);
        Assert.False(string.IsNullOrWhiteSpace(token.Id));
        Assert.Equal("ScanAndGoApi", token.Issuer);
        Assert.Contains("ScanAndGoApp", token.Audiences);
    }

    [Fact]
    public void JwtTokenService_ShortKey_ThrowsInvalidOperationException()
    {
        var options = Options.Create(new JwtOptions
        {
            Key = "too-short",
            Issuer = "ScanAndGoApi",
            Audience = "ScanAndGoApp",
            ExpiryMinutes = 30
        });

        Assert.Throws<InvalidOperationException>(() => new JwtTokenService(options));
    }

    [Fact]
    public void BcryptPasswordHasher_RoundTripsAndRejectsWrongPassword()
    {
        using var hasher = new BcryptPasswordHasher();

        var hash = hasher.Hash("CorrectHorseBatteryStaple!");

        Assert.True(hasher.Verify("CorrectHorseBatteryStaple!", hash));
        Assert.False(hasher.Verify("WrongPassword!", hash));
        hasher.VerifyDummy("AnyPassword!");
    }
}
