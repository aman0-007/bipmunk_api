using ScanAndGo.Application.DTOs;

namespace ScanAndGo.Application.Interfaces;

public interface IProductCache
{
    ProductDto? GetByBarcode(string barcode);
    void SetByBarcode(string barcode, ProductDto product);
    void RemoveByBarcode(string barcode);
}
