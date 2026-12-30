namespace ScanAndGo.Application.Interfaces;

public interface IPaymentWebhookVerifier
{
    bool VerifySignature(ReadOnlySpan<byte> rawBody, string? timestampHeader, string? signatureHeader);
}
