using ScanAndGo.Application.DTOs;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public interface IProductRepository
{
    Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Product?> GetByBarcodeAsync(Guid storeId, string barcode, bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<PagedResult<Product>> GetPagedAsync(ProductFilter filter, CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default);
    Task<Product?> UpdateAsync(Product product, CancellationToken cancellationToken = default);
    Task<Product?> SoftDeleteAsync(Guid productId, CancellationToken cancellationToken = default);
    Task<Product?> AdjustStockAtomicAsync(Guid productId, int delta, CancellationToken cancellationToken = default);
}