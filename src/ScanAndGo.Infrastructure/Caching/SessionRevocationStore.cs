using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Caching;

public sealed class MemorySessionRevocationStore : ISessionRevocationStore
{
    private static readonly MemoryCacheEntryOptions Options = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24)
    };

    private readonly IMemoryCache _cache;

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
        _cache.Set(BuildKey(userId), tokenVersion, Options);
        return Task.CompletedTask;
    }

    private static string BuildKey(Guid userId) => $"session:tv:{userId:N}";
}

public sealed class RedisSessionRevocationStore : ISessionRevocationStore
{
    private static readonly DistributedCacheEntryOptions Options = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24)
    };

    private readonly IDistributedCache _cache;
    private readonly ILogger<RedisSessionRevocationStore> _logger;

    public RedisSessionRevocationStore(IDistributedCache cache, ILogger<RedisSessionRevocationStore> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    public async Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            var raw = await _cache.GetStringAsync(BuildKey(userId), cancellationToken);
            return int.TryParse(raw, out var version) ? version : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis session version lookup failed for UserId {UserId}.", userId);
            return null;
        }
    }

    public async Task SetTokenVersionAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            await _cache.SetStringAsync(BuildKey(userId), tokenVersion.ToString(), Options, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis session version write failed for UserId {UserId}.", userId);
        }
    }

    private static string BuildKey(Guid userId) => $"session:tv:{userId:N}";
}
