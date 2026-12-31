using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Application.Services;

public sealed class ProductService : IProductService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxFieldLength = 255;
    private const int MaxCategoryLength = 100;

    private readonly IProductRepository _productRepository;
    private readonly IProductCache _productCache;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly ILogger<ProductService> _logger;

    public ProductService(
        IProductRepository productRepository,
        IProductCache productCache,
        IAuditLogRepository auditLogRepository,
        ICorrelationIdAccessor correlationIdAccessor,
        ILogger<ProductService> logger)
    {
        _productRepository = productRepository;
        _productCache = productCache;
        _auditLogRepository = auditLogRepository;
        _correlationIdAccessor = correlationIdAccessor;
        _logger = logger;
    }

    public async Task<PagedResult<ProductDto>> GetProductsAsync(
        ProductFilter filter,
        CancellationToken cancellationToken = default)
    {
        var safePageSize = filter.PageSize <= 0 ? DefaultPageSize : Math.Min(filter.PageSize, MaxPageSize);
        var safePage = Math.Clamp(filter.Page, 1, int.MaxValue / safePageSize);
        var safeSearch = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();
        var safeCategory = string.IsNullOrWhiteSpace(filter.Category) ? null : filter.Category.Trim();

        if (safeSearch is { Length: > MaxFieldLength })
        {
            throw new ValidationException($"Search query must not exceed {MaxFieldLength} characters.");
        }

        if (safeCategory is { Length: > MaxCategoryLength })
        {
            throw new ValidationException($"Category filter must not exceed {MaxCategoryLength} characters.");
        }

        var normalizedFilter = new ProductFilter(
            safePage,
            safePageSize,
            safeSearch,
            safeCategory,
            filter.StoreId,
            filter.IncludeInactive);

        var pagedProducts = await _productRepository.GetPagedAsync(normalizedFilter, cancellationToken);
        var dtos = pagedProducts.Items.Select(MapToDto).ToList();

        return new PagedResult<ProductDto>(dtos, safePage, safePageSize, pagedProducts.TotalCount);
    }

    public async Task<ProductDto> GetByBarcodeAsync(
        string barcode,
        Guid? storeId = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var normalizedBarcode = NormalizeAndValidateBarcode(barcode);
        var resolvedStoreId = ResolveStoreId(storeId);

        if (!includeInactive)
        {
            var cached = await _productCache.GetByBarcodeAsync(resolvedStoreId, normalizedBarcode, cancellationToken);
            if (cached is not null)
            {
                return cached;
            }
        }

        var product = await _productRepository.GetByBarcodeAsync(
            resolvedStoreId, normalizedBarcode, includeInactive, cancellationToken);
        if (product is null)
        {
            throw new NotFoundException("Product was not found.");
        }

        var dto = MapToDto(product);
        if (product.IsActive)
        {
            await _productCache.SetByBarcodeAsync(resolvedStoreId, normalizedBarcode, dto, cancellationToken);
        }

        return dto;
    }

    public async Task<ProductDto> CreateProductAsync(
        CreateProductRequest? request,
        Guid? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            throw new ValidationException("Product request is required.");
        }

        var barcode = NormalizeAndValidateBarcode(request.Barcode);
        var name = NormalizeAndValidateName(request.Name);
        var category = NormalizeAndValidateCategory(request.Category);

        ValidatePrice(request.Price);

        if (request.StockQuantity < 0)
        {
            throw new ValidationException("Stock quantity cannot be negative.");
        }

        var now = DateTimeOffset.UtcNow;
        var product = new Product
        {
            StoreId = ResolveStoreId(request.StoreId),
            Barcode = barcode,
            Name = name,
            Category = category,
            Price = request.Price,
            StockQuantity = request.StockQuantity,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        product.Id = await _productRepository.CreateAsync(product, cancellationToken);
        await _productCache.RemoveByBarcodeAsync(product.StoreId, barcode, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            actorUserId,
            "product.created",
            "Product",
            product.Id.ToString(),
            new { product.Barcode, product.Name, product.Category, product.Price, product.StockQuantity, product.StoreId },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation("Created product {ProductId} with barcode {Barcode}.", product.Id, product.Barcode);
        return MapToDto(product);
    }

    public async Task<ProductDto> UpdateProductAsync(
        Guid productId,
        UpdateProductRequest? request,
        Guid? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (productId == Guid.Empty)
        {
            throw new ValidationException("A valid product ID is required.");
        }

        if (request is null)
        {
            throw new ValidationException("Product update request is required.");
        }

        var name = NormalizeAndValidateName(request.Name);
        var category = NormalizeAndValidateCategory(request.Category);

        ValidatePrice(request.Price);

        var updated = await _productRepository.UpdateAsync(new Product
        {
            Id = productId,
            Name = name,
            Category = category,
            Price = request.Price,
            IsActive = request.IsActive
        }, cancellationToken);

        if (updated is null)
        {
            throw new NotFoundException("Product was not found.");
        }

        await _productCache.RemoveByBarcodeAsync(updated.StoreId, updated.Barcode, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            actorUserId,
            "product.updated",
            "Product",
            updated.Id.ToString(),
            new { updated.Name, updated.Category, updated.Price, updated.IsActive },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation("Updated product {ProductId}.", updated.Id);
        return MapToDto(updated);
    }

    public async Task DeleteProductAsync(
        Guid productId,
        Guid? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (productId == Guid.Empty)
        {
            throw new ValidationException("A valid product ID is required.");
        }

        var deleted = await _productRepository.SoftDeleteAsync(productId, cancellationToken);
        if (deleted is null)
        {
            throw new NotFoundException("Product was not found.");
        }

        await _productCache.RemoveByBarcodeAsync(deleted.StoreId, deleted.Barcode, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            actorUserId,
            "product.deleted",
            "Product",
            deleted.Id.ToString(),
            new { deleted.Barcode, SoftDeleted = true },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation("Soft-deleted product {ProductId}.", deleted.Id);
    }

    public async Task<ProductDto> AdjustStockAsync(
        Guid productId,
        UpdateStockRequest? request,
        Guid? actorUserId = null,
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

        if (request.Delta is < -100000 or > 100000)
        {
            throw new ValidationException("Stock adjustment delta must be between -100000 and 100000.");
        }

        var updated = await _productRepository.AdjustStockAtomicAsync(productId, request.Delta, cancellationToken);
        if (updated is null)
        {
            var existing = await _productRepository.GetByIdAsync(productId, cancellationToken);
            if (existing is null)
            {
                throw new NotFoundException("Product was not found.");
            }

            if ((long)existing.StockQuantity + request.Delta > int.MaxValue)
            {
                throw new ConflictException("Stock adjustment would exceed maximum supported inventory.");
            }

            throw new ConflictException("Stock adjustment would result in negative inventory.");
        }

        await _productCache.RemoveByBarcodeAsync(updated.StoreId, updated.Barcode, cancellationToken);

        await _auditLogRepository.AppendAsync(new AuditLogEntry(
            actorUserId,
            "product.stock_adjusted",
            "Product",
            updated.Id.ToString(),
            new { Delta = request.Delta, NewStock = updated.StockQuantity },
            _correlationIdAccessor.CurrentCorrelationId), cancellationToken);

        _logger.LogInformation(
            "Adjusted stock for product {ProductId} by {Delta}; new stock {StockQuantity}.",
            updated.Id, request.Delta, updated.StockQuantity);

        return MapToDto(updated);
    }

    private static Guid ResolveStoreId(Guid? storeId)
        => storeId is null || storeId == Guid.Empty ? DefaultStore.Id : storeId.Value;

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

    private static string NormalizeAndValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ValidationException("Product name is required.");
        }

        var normalized = name.Trim();
        if (normalized.Length > MaxFieldLength)
        {
            throw new ValidationException($"Product name must not exceed {MaxFieldLength} characters.");
        }

        return normalized;
    }

    private static string NormalizeAndValidateCategory(string? category)
    {
        var normalized = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
        if (normalized.Length > MaxCategoryLength)
        {
            throw new ValidationException($"Product category must not exceed {MaxCategoryLength} characters.");
        }

        return normalized;
    }

    private static void ValidatePrice(decimal price)
    {
        if (price < 0)
        {
            throw new ValidationException("Product price cannot be negative.");
        }

        if (price > 9_999_999_999.99m)
        {
            throw new ValidationException("Product price exceeds maximum supported value.");
        }

        if (decimal.Round(price, 2) != price)
        {
            throw new ValidationException("Product price must have at most 2 decimal places.");
        }
    }

    private static ProductDto MapToDto(Product product) => new()
    {
        Id = product.Id,
        StoreId = product.StoreId,
        Barcode = product.Barcode,
        Name = product.Name,
        Category = product.Category,
        Price = product.Price,
        StockQuantity = product.StockQuantity,
        IsActive = product.IsActive,
        UpdatedAt = product.UpdatedAt
    };
}
