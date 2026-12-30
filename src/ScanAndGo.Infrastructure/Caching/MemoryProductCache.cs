using Microsoft.Extensions.Caching.Memory;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Caching;

public sealed class MemoryProductCache : IProductCache
{
    private static readonly MemoryCacheEntryOptions DefaultEntryOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2),
        SlidingExpiration = TimeSpan.FromSeconds(30)
    };

    private readonly IMemoryCache _memoryCache;

    public MemoryProductCache(IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    public ProductDto? GetByBarcode(string barcode)
        => _memoryCache.TryGetValue(BuildKey(barcode), out ProductDto? product) ? product : null;

    public void SetByBarcode(string barcode, ProductDto product)
        => _memoryCache.Set(BuildKey(barcode), product, DefaultEntryOptions);

    public void RemoveByBarcode(string barcode)
        => _memoryCache.Remove(BuildKey(barcode));

    private static string BuildKey(string barcode) => $"product:barcode:{barcode}";
}
