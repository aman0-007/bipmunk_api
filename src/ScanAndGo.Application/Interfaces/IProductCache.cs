using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public interface IProductCache
{
    ProductDto? GetByBarcode(Guid storeId, string barcode);
    void SetByBarcode(Guid storeId, string barcode, ProductDto product);
    void RemoveByBarcode(Guid storeId, string barcode);

    Task<ProductDto?> GetByBarcodeAsync(Guid storeId, string barcode, CancellationToken cancellationToken = default)
        => Task.FromResult(GetByBarcode(storeId, barcode));

    Task SetByBarcodeAsync(Guid storeId, string barcode, ProductDto product, CancellationToken cancellationToken = default)
    {
        SetByBarcode(storeId, barcode, product);
        return Task.CompletedTask;
    }

    Task RemoveByBarcodeAsync(Guid storeId, string barcode, CancellationToken cancellationToken = default)
    {
        RemoveByBarcode(storeId, barcode);
        return Task.CompletedTask;
    }
}
