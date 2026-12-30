using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Services;

public sealed class ProductService : IProductService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxFieldLength = 255;

    private readonly IProductRepository _productRepository;
    private readonly IProductCache _productCache;
    private readonly ILogger<ProductService> _logger;

    public ProductService(
        IProductRepository productRepository,
        IProductCache productCache,
        ILogger<ProductService> logger)
    {
        _productRepository = productRepository;
        _productCache = productCache;
        _logger = logger;
    }

    public async Task<PagedResult<ProductDto>> GetProductsAsync(
        int page = 1,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var safePage = Math.Max(1, page);
        var safePageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var pagedProducts = await _productRepository.GetPagedAsync(safePage, safePageSize, cancellationToken);
        var dtos = pagedProducts.Items.Select(MapToDto).ToList();

        return new PagedResult<ProductDto>(dtos, safePage, safePageSize, pagedProducts.TotalCount);
    }

    public async Task<ProductDto> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        var normalizedBarcode = NormalizeAndValidateBarcode(barcode);

        var cached = _productCache.GetByBarcode(normalizedBarcode);
        if (cached is not null)
        {
            return cached;
        }

        var product = await _productRepository.GetByBarcodeAsync(normalizedBarcode, cancellationToken);
        if (product is null)
        {
            throw new NotFoundException("Product was not found.");
        }

        var dto = MapToDto(product);
        _productCache.SetByBarcode(normalizedBarcode, dto);
        return dto;
    }

    public async Task<ProductDto> CreateProductAsync(
        CreateProductRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ValidationException("Product request is required.");
        }

        var barcode = NormalizeAndValidateBarcode(request.Barcode);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ValidationException("Product name is required.");
        }

        var name = request.Name.Trim();
        if (name.Length > MaxFieldLength)
        {
            throw new ValidationException($"Product name must not exceed {MaxFieldLength} characters.");
        }

        if (request.Price < 0)
        {
            throw new ValidationException("Product price cannot be negative.");
        }

        if (request.StockQuantity < 0)
        {
            throw new ValidationException("Stock quantity cannot be negative.");
        }

        var product = new Product
        {
            Barcode = barcode,
            Name = name,
            Price = request.Price,
            StockQuantity = request.StockQuantity
        };

        product.Id = await _productRepository.CreateAsync(product, cancellationToken);
        _productCache.RemoveByBarcode(barcode);

        _logger.LogInformation("Created product {ProductId} with barcode {Barcode}.", product.Id, product.Barcode);
        return MapToDto(product);
    }

    public async Task<ProductDto> AdjustStockAsync(
        Guid productId,
        UpdateStockRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (productId == Guid.Empty)
        {
            throw new ValidationException("A valid product ID is required.");
        }

        if (request is null || request.Delta == 0)
        {
            throw new ValidationException("A non-zero stock adjustment delta is required.");
        }

        var updated = await _productRepository.AdjustStockAtomicAsync(productId, request.Delta, cancellationToken);
        if (updated is null)
        {
            var existing = await _productRepository.GetByIdAsync(productId, cancellationToken);
            if (existing is null)
            {
                throw new NotFoundException("Product was not found.");
            }

            throw new ConflictException("Stock adjustment would result in negative inventory.");
        }

        _productCache.RemoveByBarcode(updated.Barcode);
        _logger.LogInformation(
            "Adjusted stock for product {ProductId} by {Delta}; new stock {StockQuantity}.",
            updated.Id, request.Delta, updated.StockQuantity);

        return MapToDto(updated);
    }

    private static string NormalizeAndValidateBarcode(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            throw new ValidationException("Barcode is required.");
        }

        var normalized = barcode.Trim();
        if (normalized.Length > MaxFieldLength)
        {
            throw new ValidationException($"Barcode must not exceed {MaxFieldLength} characters.");
        }

        return normalized;
    }

    private static ProductDto MapToDto(Product product) => new()
    {
        Id = product.Id,
        Barcode = product.Barcode,
        Name = product.Name,
        Price = product.Price,
        StockQuantity = product.StockQuantity
    };
}
