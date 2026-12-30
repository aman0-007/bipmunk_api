using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Security;

public sealed class HmacPaymentWebhookVerifier : IPaymentWebhookVerifier
{
    private const string SignaturePrefix = "sha256=";

    private readonly byte[] _secretBytes;
    private readonly TimeSpan _tolerance;
    private readonly TimeProvider _timeProvider;

    public HmacPaymentWebhookVerifier(IOptions<PaymentOptions> options, TimeProvider? timeProvider = null)
    {
        var secret = options.Value.WebhookSecret ?? string.Empty;
        _secretBytes = Encoding.UTF8.GetBytes(secret);
        _tolerance = TimeSpan.FromSeconds(options.Value.WebhookToleranceSeconds);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool VerifySignature(ReadOnlySpan<byte> rawBody, string? timestampHeader, string? signatureHeader)
    {
        // Fail closed when webhook secret is unset or too weak.
        if (_secretBytes.Length < 32 ||
            string.IsNullOrWhiteSpace(timestampHeader) ||
            string.IsNullOrWhiteSpace(signatureHeader))
        {
            return false;
        }

        if (!long.TryParse(timestampHeader.Trim(), out var unixSeconds) ||
            unixSeconds < DateTimeOffset.MinValue.ToUnixTimeSeconds() ||
            unixSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        var requestTime = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        if ((now - requestTime).Duration() > _tolerance)
        {
            return false;
        }

        var trimmedSignature = signatureHeader.Trim();
        if (!trimmedSignature.StartsWith(SignaturePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var hexPart = trimmedSignature[SignaturePrefix.Length..];
        byte[] providedBytes;
        try
        {
            providedBytes = Convert.FromHexString(hexPart);
        }
        catch (FormatException)
        {
            return false;
        }

        var prefixBytes = Encoding.UTF8.GetBytes($"{unixSeconds}.");
        var signedPayload = new byte[prefixBytes.Length + rawBody.Length];
        prefixBytes.CopyTo(signedPayload, 0);
        rawBody.CopyTo(signedPayload.AsSpan(prefixBytes.Length));

        var expectedBytes = HMACSHA256.HashData(_secretBytes, signedPayload);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
