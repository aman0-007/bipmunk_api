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

    public ProductDto? GetByBarcode(Guid storeId, string barcode)
    {
        try
        {
            var json = _distributedCache.GetString(BuildKey(storeId, barcode));
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ProductDto>(json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache read failed for barcode lookup; falling back to database.");
            return null;
        }
    }

    public void SetByBarcode(Guid storeId, string barcode, ProductDto product)
    {
        try
        {
            var json = JsonSerializer.Serialize(product);
            _distributedCache.SetString(BuildKey(storeId, barcode), json, DefaultEntryOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache write failed for barcode lookup.");
        }
    }

    public void RemoveByBarcode(Guid storeId, string barcode)
    {
        try
        {
            _distributedCache.Remove(BuildKey(storeId, barcode));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis cache invalidation failed for barcode lookup.");
        }
    }

    public async Task<ProductDto?> GetByBarcodeAsync(Guid storeId, string barcode, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await _distributedCache.GetStringAsync(BuildKey(storeId, barcode), cancellationToken);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ProductDto>(json);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis async cache read failed for barcode lookup; falling back to database.");
            return null;
        }
    }

    public async Task SetByBarcodeAsync(Guid storeId, string barcode, ProductDto product, CancellationToken cancellationToken = default)
    {
        try
        {
            var json = JsonSerializer.Serialize(product);
            await _distributedCache.SetStringAsync(BuildKey(storeId, barcode), json, DefaultEntryOptions, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis async cache write failed for barcode lookup.");
        }
    }

    public async Task RemoveByBarcodeAsync(Guid storeId, string barcode, CancellationToken cancellationToken = default)
    {
        try
        {
            await _distributedCache.RemoveAsync(BuildKey(storeId, barcode), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis async cache invalidation failed for barcode lookup.");
        }
    }

    private static string BuildKey(Guid storeId, string barcode) => $"product:barcode:{storeId:N}:{barcode}";
}
