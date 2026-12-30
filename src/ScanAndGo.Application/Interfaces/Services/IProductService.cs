using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces.Services;

public interface IProductService
{
    Task<PagedResult<ProductDto>> GetProductsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<ProductDto> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);
    Task<ProductDto> CreateProductAsync(CreateProductRequest? request, CancellationToken cancellationToken = default);
    Task<ProductDto> AdjustStockAsync(Guid productId, UpdateStockRequest? request, CancellationToken cancellationToken = default);
}
