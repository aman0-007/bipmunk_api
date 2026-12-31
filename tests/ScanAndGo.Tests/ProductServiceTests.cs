using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Entities;

namespace ScanAndGo.Tests;

public sealed class ProductServiceTests
{
    private sealed class FakeProductRepository : IProductRepository
    {
        public Product? Product { get; set; }
        public Product? AdjustResult { get; set; }
        public int GetByBarcodeCalls { get; private set; }
        public ProductFilter? LastFilter { get; private set; }

        public Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Product?.Id == id ? Product : null);

        public Task<Product?> GetByBarcodeAsync(Guid storeId, string barcode, bool includeInactive = false, CancellationToken cancellationToken = default)
        {
            GetByBarcodeCalls++;
            return Task.FromResult(Product?.Barcode == barcode ? Product : null);
        }

        public Task<PagedResult<Product>> GetPagedAsync(ProductFilter filter, CancellationToken cancellationToken = default)
        {
            LastFilter = filter;
            return Task.FromResult(new PagedResult<Product>([], filter.Page, filter.PageSize, 0));
        }

        public Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default)
            => Task.FromResult(Guid.NewGuid());

        public Task<Product?> UpdateAsync(Product product, CancellationToken cancellationToken = default)
            => Task.FromResult(Product?.Id == product.Id ? new Product
            {
                Id = Product.Id,
                StoreId = Product.StoreId,
                Barcode = Product.Barcode,
                Name = product.Name,
                Category = product.Category,
                Price = product.Price,
                StockQuantity = Product.StockQuantity,
                IsActive = product.IsActive
            } : null);

        public Task<Product?> SoftDeleteAsync(Guid productId, CancellationToken cancellationToken = default)
            => Task.FromResult(Product?.Id == productId ? Product : null);

        public Task<Product?> AdjustStockAtomicAsync(Guid productId, int delta, CancellationToken cancellationToken = default)
            => Task.FromResult(AdjustResult);
    }

    private sealed class FakeProductCache : IProductCache
    {
        private readonly Dictionary<string, ProductDto> _store = [];
        public int RemovedCount { get; private set; }

        public ProductDto? GetByBarcode(Guid storeId, string barcode) => _store.TryGetValue(barcode, out var value) ? value : null;
        public void SetByBarcode(Guid storeId, string barcode, ProductDto product) => _store[barcode] = product;
        public void RemoveByBarcode(Guid storeId, string barcode)
        {
            RemovedCount++;
            _store.Remove(barcode);
        }
    }

    private static (ProductService Service, FakeProductRepository Repo, FakeProductCache Cache, NoOpAuditLogRepository Audit) CreateSut()
    {
        var repo = new FakeProductRepository();
        var cache = new FakeProductCache();
        var audit = new NoOpAuditLogRepository();
        var sut = new ProductService(repo, cache, audit, new FixedCorrelationIdAccessor(), NullLogger<ProductService>.Instance);
        return (sut, repo, cache, audit);
    }

    [Fact]
    public async Task GetByBarcodeAsync_CachesResultAndSkipsSecondDbLookup()
    {
        var (sut, repo, _, _) = CreateSut();
        repo.Product = new Product { Id = Guid.NewGuid(), Barcode = "123456", Name = "Milk", Price = 3.49m, StockQuantity = 10 };

        var first = await sut.GetByBarcodeAsync("123456");
        var second = await sut.GetByBarcodeAsync(" 123456 ");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, repo.GetByBarcodeCalls);
    }

    [Fact]
    public async Task AdjustStockAsync_WouldGoNegative_ThrowsConflictException()
    {
        var (sut, repo, _, _) = CreateSut();
        var productId = Guid.NewGuid();
        repo.Product = new Product { Id = productId, Barcode = "123", Name = "Bread", Price = 5.0m, StockQuantity = 2 };
        repo.AdjustResult = null;

        await Assert.ThrowsAsync<ConflictException>(() => sut.AdjustStockAsync(productId, new UpdateStockRequest { Delta = -10 }));
    }

    [Fact]
    public async Task AdjustStockAsync_ProductMissing_ThrowsNotFoundException()
    {
        var (sut, _, _, _) = CreateSut();
        await Assert.ThrowsAsync<NotFoundException>(() => sut.AdjustStockAsync(Guid.NewGuid(), new UpdateStockRequest { Delta = 5 }));
    }

    [Fact]
    public async Task UpdateAndDeleteProduct_InvalidatesCacheAndLogsAudit()
    {
        var (sut, repo, cache, audit) = CreateSut();
        var productId = Guid.NewGuid();
        repo.Product = new Product { Id = productId, Barcode = "123", Name = "Old", Category = "Dairy", Price = 4m, StockQuantity = 5 };

        var updated = await sut.UpdateProductAsync(productId, new UpdateProductRequest { Name = "New", Category = "Fresh", Price = 6m, IsActive = true }, Guid.NewGuid());
        Assert.Equal("New", updated.Name);
        Assert.Equal("Fresh", updated.Category);
        Assert.Equal(1, cache.RemovedCount);

        await sut.DeleteProductAsync(productId, Guid.NewGuid());
        Assert.Equal(2, cache.RemovedCount);
        Assert.Contains(audit.Entries, e => e.Action == "product.updated");
        Assert.Contains(audit.Entries, e => e.Action == "product.deleted");
    }

    [Fact]
    public async Task GetProductsAsync_ClampsPaginationAndTrimsFilters()
    {
        var (sut, repo, _, _) = CreateSut();

        await sut.GetProductsAsync(new ProductFilter(Page: 0, PageSize: 999, Search: "  milk ", Category: " Dairy "));

        Assert.NotNull(repo.LastFilter);
        Assert.Equal(1, repo.LastFilter.Page);
        Assert.Equal(100, repo.LastFilter.PageSize);
        Assert.Equal("milk", repo.LastFilter.Search);
        Assert.Equal("Dairy", repo.LastFilter.Category);
    }
}
