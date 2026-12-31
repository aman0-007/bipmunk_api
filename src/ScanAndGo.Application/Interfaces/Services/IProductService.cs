using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IProductService
{
    Task<PagedResult<ProductDto>> GetProductsAsync(ProductFilter filter, CancellationToken cancellationToken = default);
    Task<ProductDto> GetByBarcodeAsync(string barcode, Guid? storeId = null, bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<ProductDto> CreateProductAsync(CreateProductRequest? request, Guid? actorUserId = null, CancellationToken cancellationToken = default);
    Task<ProductDto> UpdateProductAsync(Guid productId, UpdateProductRequest? request, Guid? actorUserId = null, CancellationToken cancellationToken = default);
    Task DeleteProductAsync(Guid productId, Guid? actorUserId = null, CancellationToken cancellationToken = default);
    Task<ProductDto> AdjustStockAsync(Guid productId, UpdateStockRequest? request, Guid? actorUserId = null, CancellationToken cancellationToken = default);
}
