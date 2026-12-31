using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;
using StackExchange.Redis;

namespace ScanAndGo.Infrastructure.Caching;

public sealed class MemorySessionRevocationStore : ISessionRevocationStore
{
    // This cache is private to one instance, so a short lifetime bounds how long a session revoked
    // on another instance stays usable here.
    private static readonly MemoryCacheEntryOptions Options = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
    };

    private readonly IMemoryCache _cache;
    private readonly object _gate = new();

    public MemorySessionRevocationStore(IMemoryCache cache)
    {
        _cache = cache;
    }

    public Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        int? result = _cache.TryGetValue(BuildKey(userId), out int version) ? version : null;
        return Task.FromResult(result);
    }

    public Task SetTokenVersionAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        var key = BuildKey(userId);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out int existing) && existing >= tokenVersion)
            {
                return Task.CompletedTask;
            }

            _cache.Set(key, tokenVersion, Options);
        }

        return Task.CompletedTask;
    }

    private static string BuildKey(Guid userId) => $"session:tv:{userId:N}";
}

public sealed class RedisSessionRevocationStore : ISessionRevocationStore
{
    private const long TtlSeconds = 24 * 60 * 60;

    // Monotonic set: only updates the cached version if missing or strictly greater than current value.
    private const string MonotonicSetScript = """
        local current = redis.call('GET', KEYS[1])
        local incoming = tonumber(ARGV[1])
        if (not current) or (tonumber(current) < incoming) then
            redis.call('SET', KEYS[1], ARGV[1], 'EX', ARGV[2])
            return incoming
        end
        return tonumber(current)
        """;

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisSessionRevocationStore> _logger;

    public RedisSessionRevocationStore(IConnectionMultiplexer redis, ILogger<RedisSessionRevocationStore> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var db = _redis.GetDatabase();
            var raw = await db.StringGetAsync(BuildKey(userId));
            return raw.HasValue && int.TryParse(raw.ToString(), out var version) ? version : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis session version lookup failed for UserId {UserId}.", userId);
            return null;
        }
    }

    public async Task SetTokenVersionAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = BuildKey(userId);
        try
        {
            var db = _redis.GetDatabase();
            await db.ScriptEvaluateAsync(MonotonicSetScript, [key], [tokenVersion, TtlSeconds]);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis monotonic session version write failed for UserId {UserId}; attempting cache invalidation.", userId);
            try
            {
                await _redis.GetDatabase().KeyDeleteAsync(key);
            }
            catch (Exception deleteEx)
            {
                _logger.LogError(deleteEx, "Redis session version key deletion also failed for UserId {UserId}.", userId);
            }
        }
    }

    private static RedisKey BuildKey(Guid userId) => new($"scanandgo:session:tv:{userId:N}");
}
