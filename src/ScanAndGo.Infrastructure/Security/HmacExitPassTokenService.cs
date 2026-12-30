using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Security;

public sealed class HmacExitPassTokenService : IExitPassTokenService
{
    private readonly byte[] _secretBytes;
    private readonly TimeSpan _expiry;
    private readonly TimeProvider _timeProvider;

    public HmacExitPassTokenService(IOptions<ExitPassOptions> options, TimeProvider? timeProvider = null)
    {
        _secretBytes = Encoding.UTF8.GetBytes(options.Value.Secret ?? string.Empty);
        _expiry = TimeSpan.FromMinutes(options.Value.ExpiryMinutes);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public (string Token, DateTimeOffset ExpiresAt) CreateToken(Guid orderId, Guid userId)
    {
        if (_secretBytes.Length < 32)
        {
            throw new InvalidOperationException("ExitPass:Secret must be at least 32 UTF-8 bytes.");
        }

        var expiresAt = _timeProvider.GetUtcNow().Add(_expiry);
        var expiresUnix = expiresAt.ToUnixTimeSeconds();
        var payload = $"{orderId:N}.{userId:N}.{expiresUnix}";
        var sig = ComputeBase64UrlMac(payload);

        return ($"{payload}.{sig}", expiresAt);
    }

    public bool TryValidateToken(string token, out Guid orderId, out Guid userId)
    {
        orderId = Guid.Empty;
        userId = Guid.Empty;

        if (_secretBytes.Length < 32 || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 4)
        {
            return false;
        }

        if (!Guid.TryParseExact(parts[0], "N", out var parsedOrderId) ||
            !Guid.TryParseExact(parts[1], "N", out var parsedUserId) ||
            !long.TryParse(parts[2], out var expiresUnix))
        {
            return false;
        }

        var payload = $"{parts[0]}.{parts[1]}.{parts[2]}";
        var expectedSig = Encoding.UTF8.GetBytes(ComputeBase64UrlMac(payload));
        var providedSig = Encoding.UTF8.GetBytes(parts[3]);

        if (!CryptographicOperations.FixedTimeEquals(expectedSig, providedSig))
        {
            return false;
        }

        if (DateTimeOffset.FromUnixTimeSeconds(expiresUnix) < _timeProvider.GetUtcNow())
        {
            return false;
        }

        orderId = parsedOrderId;
        userId = parsedUserId;
        return true;
    }

    private string ComputeBase64UrlMac(string payload)
    {
        var mac = HMACSHA256.HashData(_secretBytes, Encoding.UTF8.GetBytes(payload));
        return Convert.ToBase64String(mac)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
