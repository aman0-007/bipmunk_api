using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace ScanAndGo.Infrastructure.RateLimiting;

public sealed record RateLimitDecision(bool Allowed, long Remaining, int RetryAfterSeconds);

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
    // Atomic fixed-window counter with expiry and PTTL in one round-trip.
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

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisRateLimitStore> _logger;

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
        try
        {
            var db = _redis.GetDatabase();
            var windowMs = (long)window.TotalMilliseconds;
            var bucket = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / windowMs;
            var key = new RedisKey($"scanandgo:rl:{policyName}:{partitionKey}:{bucket}");

            var result = (RedisResult[]?)await db.ScriptEvaluateAsync(
                LuaScript,
                [key],
                [windowMs]);

            if (result is null || result.Length < 2)
            {
                return new RateLimitDecision(true, permitLimit, 0);
            }

            var count = (long)result[0];
            var ttlMs = (long)result[1];
            var retryAfter = Math.Max(1, (int)Math.Ceiling(ttlMs / 1000.0));
            var remaining = Math.Max(0, permitLimit - count);
            return new RateLimitDecision(count <= permitLimit, remaining, retryAfter);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis rate limiter failed for policy {Policy}; failing open to avoid outage.", policyName);
            return new RateLimitDecision(true, permitLimit, 0);
        }
    }
}
