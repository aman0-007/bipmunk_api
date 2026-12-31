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

    public ProductDto? GetByBarcode(Guid storeId, string barcode)
        => _memoryCache.TryGetValue(BuildKey(storeId, barcode), out ProductDto? product) ? product : null;

    public void SetByBarcode(Guid storeId, string barcode, ProductDto product)
        => _memoryCache.Set(BuildKey(storeId, barcode), product, DefaultEntryOptions);

    public void RemoveByBarcode(Guid storeId, string barcode)
        => _memoryCache.Remove(BuildKey(storeId, barcode));

    private static string BuildKey(Guid storeId, string barcode) => $"product:barcode:{storeId:N}:{barcode}";
}
