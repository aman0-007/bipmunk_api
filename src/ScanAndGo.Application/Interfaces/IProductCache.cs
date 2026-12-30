using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public interface IProductCache
{
    ProductDto? GetByBarcode(string barcode);
    void SetByBarcode(string barcode, ProductDto product);
    void RemoveByBarcode(string barcode);

    Task<ProductDto?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
        => Task.FromResult(GetByBarcode(barcode));

    Task SetByBarcodeAsync(string barcode, ProductDto product, CancellationToken cancellationToken = default)
    {
        SetByBarcode(barcode, product);
        return Task.CompletedTask;
    }

    Task RemoveByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        RemoveByBarcode(barcode);
        return Task.CompletedTask;
    }
}
