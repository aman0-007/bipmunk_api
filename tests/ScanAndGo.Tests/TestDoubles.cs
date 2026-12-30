using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Tests;

internal sealed class NoOpAuditLogRepository : IAuditLogRepository
{
    public List<AuditLogEntry> Entries { get; } = [];

    public Task AppendAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task<PagedResult<AuditLogDto>> GetPagedAsync(
        int page,
        int pageSize,
        string? action = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new PagedResult<AuditLogDto>(
            Entries.Select(e => new AuditLogDto
            {
                Id = Guid.NewGuid(),
                ActorUserId = e.ActorUserId,
                Action = e.Action,
                EntityType = e.EntityType,
                EntityId = e.EntityId,
                CorrelationId = e.CorrelationId,
                CreatedAt = DateTimeOffset.UtcNow
            }).ToList(),
            page,
            pageSize,
            Entries.Count));
}

internal sealed class FixedCorrelationIdAccessor(string? correlationId = "test-corr-id") : ICorrelationIdAccessor
{
    public string? CurrentCorrelationId => correlationId;
}

internal sealed class NoOpAppMetrics : IAppMetrics
{
    public int OrdersCreated { get; private set; }
    public int PaymentsSucceeded { get; private set; }
    public int PaymentsFailed { get; private set; }
    public int ExitsVerified { get; private set; }
    public int AuthFailures { get; private set; }
    public int StockConflicts { get; private set; }

    public void RecordOrderCreated() => OrdersCreated++;
    public void RecordPaymentSucceeded() => PaymentsSucceeded++;
    public void RecordPaymentFailed() => PaymentsFailed++;
    public void RecordExitVerified() => ExitsVerified++;
    public void RecordAuthFailure() => AuthFailures++;
    public void RecordStockConflict() => StockConflicts++;
}

internal sealed class FixedPricingPolicy(decimal taxRate = 0.0m) : IPricingPolicy
{
    public OrderPricing GetPricing(Guid storeId) => new(taxRate);
}

internal sealed class InMemorySessionRevocationStore : ISessionRevocationStore
{
    private readonly Dictionary<Guid, int> _versions = [];

    public Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult(_versions.TryGetValue(userId, out var v) ? (int?)v : null);

    public Task SetTokenVersionAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        _versions[userId] = tokenVersion;
        return Task.CompletedTask;
    }
}

internal sealed class CapturingEmailSender : IEmailSender
{
    public List<(string Email, string RawToken, DateTimeOffset ExpiresAt)> Sent { get; } = [];

    public Task SendPasswordResetAsync(string recipientEmail, string rawResetToken, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
    {
        Sent.Add((recipientEmail, rawResetToken, expiresAtUtc));
        return Task.CompletedTask;
    }
}

internal sealed class FakePaymentGatewayClient(string providerName = "razorpay") : IPaymentGatewayClient
{
    public string ProviderName => providerName;
    public int CreateCalls { get; private set; }
    public int RefundCalls { get; private set; }

    public Task<GatewayPaymentOrder> CreatePaymentOrderAsync(Guid orderId, decimal amount, string currency, string paymentReference, CancellationToken cancellationToken = default)
    {
        CreateCalls++;
        var id = $"order_rzp_test_{CreateCalls}";
        var minor = (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        return Task.FromResult(new GatewayPaymentOrder(providerName, id, $"{id}_secret", $"https://sandbox/{id}", minor, currency));
    }

    public Task<GatewayRefundResult> RefundPaymentAsync(string providerPaymentId, decimal amount, string currency, string reason, CancellationToken cancellationToken = default)
    {
        RefundCalls++;
        return Task.FromResult(new GatewayRefundResult(providerName, $"rfnd_test_{RefundCalls}", "succeeded"));
    }
}

internal sealed class TestPaymentSettings(string webhookSecret, bool enableDummySimulator = false) : IPaymentSettings
{
    public string WebhookSecret => webhookSecret;
    public bool EnableDummySimulator => enableDummySimulator;
}

internal sealed class FakeRefreshTokenRepository : IRefreshTokenRepository
{
    public List<RefreshToken> Tokens { get; } = [];
    public RefreshRotationResult? NextRotation { get; set; }
    public bool RevokedAllCalled { get; private set; }
    public string? LastRevokedHash { get; private set; }

    public Task CreateAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default)
    {
        Tokens.Add(refreshToken);
        return Task.CompletedTask;
    }

    public Task<RefreshRotationResult> RotateAsync(string currentTokenHash, string newTokenHash, DateTimeOffset newExpiresAtUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        if (NextRotation is not null)
        {
            return Task.FromResult(NextRotation);
        }

        var existing = Tokens.FirstOrDefault(t => t.TokenHash == currentTokenHash);
        if (existing is null) return Task.FromResult(new RefreshRotationResult(false, false, false, Guid.Empty, Guid.Empty));
        if (existing.RevokedAt is not null || !string.IsNullOrEmpty(existing.ReplacedByTokenHash))
        {
            foreach (var t in Tokens.Where(t => t.FamilyId == existing.FamilyId)) t.RevokedAt ??= nowUtc;
            return Task.FromResult(new RefreshRotationResult(true, true, false, existing.UserId, existing.FamilyId));
        }

        existing.RevokedAt = nowUtc;
        existing.ReplacedByTokenHash = newTokenHash;
        Tokens.Add(new RefreshToken { UserId = existing.UserId, TokenHash = newTokenHash, FamilyId = existing.FamilyId, ExpiresAt = newExpiresAtUtc });
        return Task.FromResult(new RefreshRotationResult(true, false, false, existing.UserId, existing.FamilyId));
    }

    public Task RevokeByHashAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        LastRevokedHash = tokenHash;
        var existing = Tokens.FirstOrDefault(t => t.TokenHash == tokenHash);
        if (existing is not null) existing.RevokedAt ??= nowUtc;
        return Task.CompletedTask;
    }

    public Task RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        RevokedAllCalled = true;
        foreach (var t in Tokens.Where(t => t.UserId == userId)) t.RevokedAt ??= nowUtc;
        return Task.CompletedTask;
    }
}

internal sealed class FakePasswordResetTokenRepository : IPasswordResetTokenRepository
{
    public List<(Guid UserId, string Hash, DateTimeOffset ExpiresAt, bool Used)> Tokens { get; } = [];
    public PasswordResetConsumeResult? NextConsume { get; set; }

    public Task CreateAsync(Guid userId, string tokenHash, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
    {
        Tokens.Add((userId, tokenHash, expiresAtUtc, false));
        return Task.CompletedTask;
    }

    public Task<PasswordResetConsumeResult> ConsumeAndResetPasswordAsync(string tokenHash, string newPasswordHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        if (NextConsume is not null) return Task.FromResult(NextConsume);
        var idx = Tokens.FindIndex(t => t.Hash == tokenHash && !t.Used && t.ExpiresAt > nowUtc);
        if (idx < 0) return Task.FromResult(new PasswordResetConsumeResult(false, Guid.Empty, 0));
        var entry = Tokens[idx];
        Tokens[idx] = (entry.UserId, entry.Hash, entry.ExpiresAt, true);
        return Task.FromResult(new PasswordResetConsumeResult(true, entry.UserId, 2));
    }
}
