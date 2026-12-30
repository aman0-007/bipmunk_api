using ScanAndGo.Application.DTOs;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Interfaces;

public interface IProductRepository
{
    Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);
    Task<PagedResult<Product>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default);
    Task<Product?> AdjustStockAtomicAsync(Guid productId, int delta, CancellationToken cancellationToken = default);
}