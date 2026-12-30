using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Caching;

public sealed class RedisProductCache : IProductCache
{
    private static readonly DistributedCacheEntryOptions DefaultEntryOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2),
        SlidingExpiration = TimeSpan.FromSeconds(30)
    };

    private readonly IDistributedCache _distributedCache;
    private readonly ILogger<RedisProductCache> _logger;

    public RedisProductCache(IDistributedCache distributedCache, ILogger<RedisProductCache> logger)
    {
        _distributedCache = distributedCache;
        _logger = logger;
    }

    public ProductDto? GetByBarcode(string barcode)
    {
        try
        {
            var json = _distributedCache.GetString(BuildKey(barcode));
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ProductDto>(json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache read failed for barcode lookup; falling back to database.");
            return null;
        }
    }

    public void SetByBarcode(string barcode, ProductDto product)
    {
        try
        {
            var json = JsonSerializer.Serialize(product);
            _distributedCache.SetString(BuildKey(barcode), json, DefaultEntryOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache write failed for barcode lookup.");
        }
    }

    public void RemoveByBarcode(string barcode)
    {
        try
        {
            _distributedCache.Remove(BuildKey(barcode));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache invalidation failed for barcode lookup.");
        }
    }

    private static string BuildKey(string barcode) => $"scanandgo:product:barcode:{barcode}";
}
