using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace ScanAndGo.Infrastructure.RateLimiting;

public sealed record RateLimitDecision(bool Allowed, long Remaining, int RetryAfterSeconds, bool FailedOpen = false);

public interface IRedisRateLimitStore
{
    Task<RateLimitDecision> CheckAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken = default);
}

public sealed class RedisRateLimitStore : IRedisRateLimitStore
{
    // Atomic fixed-window counter with bucket-aligned expiry and PTTL in one round-trip.
    private const string LuaScript = """
        local current = redis.call('INCR', KEYS[1])
        if current == 1 then
            redis.call('PEXPIRE', KEYS[1], ARGV[1])
        end
        local ttl = redis.call('PTTL', KEYS[1])
        if ttl < 0 then
            redis.call('PEXPIRE', KEYS[1], ARGV[1])
            ttl = tonumber(ARGV[1])
        end
        return {current, ttl}
        """;

    private const long OutageCooldownMs = 5_000;
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisRateLimitStore> _logger;
    private long _skipUntilUnixMs;

    public RedisRateLimitStore(IConnectionMultiplexer redis, ILogger<RedisRateLimitStore> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<RateLimitDecision> CheckAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken = default)
    {
        var windowMs = (long)window.TotalMilliseconds;
        if (windowMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Rate limit window must be at least 1 millisecond.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (nowMs < Interlocked.Read(ref _skipUntilUnixMs))
        {
            return new RateLimitDecision(true, permitLimit, 0, FailedOpen: true);
        }

        try
        {
            var db = _redis.GetDatabase();
            var bucket = nowMs / windowMs;
            var remainingMs = Math.Max(1L, windowMs - (nowMs % windowMs));
            var safePartition = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(partitionKey)))[..32].ToLowerInvariant();
            var key = new RedisKey($"scanandgo:rl:{policyName}:{safePartition}:{bucket}");

            var result = (RedisResult[]?)await db.ScriptEvaluateAsync(
                LuaScript,
                [key],
                [remainingMs]);

            if (result is null || result.Length < 2)
            {
                _logger.LogWarning("Redis rate limiter returned unexpected script result for policy {Policy}; falling back locally.", policyName);
                Interlocked.Exchange(ref _skipUntilUnixMs, nowMs + OutageCooldownMs);
                return new RateLimitDecision(true, permitLimit, 0, FailedOpen: true);
            }

            var count = (long)result[0];
            var ttlMs = (long)result[1];
            var retryAfter = Math.Max(1, (int)Math.Ceiling(ttlMs / 1000.0));
            var remaining = Math.Max(0, permitLimit - count);
            return new RateLimitDecision(count <= permitLimit, remaining, retryAfter);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _skipUntilUnixMs, nowMs + OutageCooldownMs);
            _logger.LogWarning(ex, "Redis rate limiter failed for policy {Policy}; using local fallback for {CooldownMs}ms.", policyName, OutageCooldownMs);
            return new RateLimitDecision(true, permitLimit, 0, FailedOpen: true);
        }
    }
}
