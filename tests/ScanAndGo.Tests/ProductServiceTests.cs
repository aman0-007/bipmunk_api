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
        public int LastPage { get; private set; }
        public int LastPageSize { get; private set; }

        public Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Product?.Id == id ? Product : null);

        public Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
        {
            GetByBarcodeCalls++;
            return Task.FromResult(Product?.Barcode == barcode ? Product : null);
        }

        public Task<PagedResult<Product>> GetPagedAsync(int page, int pageSize, CancellationToken cancellationToken = default)
        {
            LastPage = page;
            LastPageSize = pageSize;
            return Task.FromResult(new PagedResult<Product>([], page, pageSize, 0));
        }

        public Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default)
            => Task.FromResult(Guid.NewGuid());

        public Task<Product?> AdjustStockAtomicAsync(Guid productId, int delta, CancellationToken cancellationToken = default)
            => Task.FromResult(AdjustResult);
    }

    private sealed class FakeProductCache : IProductCache
    {
        private readonly Dictionary<string, ProductDto> _store = [];
        public int RemovedCount { get; private set; }

        public ProductDto? GetByBarcode(string barcode)
            => _store.TryGetValue(barcode, out var value) ? value : null;

        public void SetByBarcode(string barcode, ProductDto product)
            => _store[barcode] = product;

        public void RemoveByBarcode(string barcode)
        {
            RemovedCount++;
            _store.Remove(barcode);
        }
    }

    [Fact]
    public async Task GetByBarcodeAsync_CachesResultAndSkipsSecondDbLookup()
    {
        var repo = new FakeProductRepository
        {
            Product = new Product { Id = Guid.NewGuid(), Barcode = "123456", Name = "Milk", Price = 3.49m, StockQuantity = 10 }
        };
        var cache = new FakeProductCache();
        var sut = new ProductService(repo, cache, NullLogger<ProductService>.Instance);

        var first = await sut.GetByBarcodeAsync("123456");
        var second = await sut.GetByBarcodeAsync(" 123456 ");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, repo.GetByBarcodeCalls);
    }

    [Fact]
    public async Task AdjustStockAsync_WouldGoNegative_ThrowsConflictException()
    {
        var productId = Guid.NewGuid();
        var repo = new FakeProductRepository
        {
            Product = new Product { Id = productId, Barcode = "123", Name = "Bread", Price = 5.0m, StockQuantity = 2 },
            AdjustResult = null
        };
        var sut = new ProductService(repo, new FakeProductCache(), NullLogger<ProductService>.Instance);

        await Assert.ThrowsAsync<ConflictException>(
            () => sut.AdjustStockAsync(productId, new UpdateStockRequest { Delta = -10 }));
    }

    [Fact]
    public async Task AdjustStockAsync_ProductMissing_ThrowsNotFoundException()
    {
        var repo = new FakeProductRepository { Product = null, AdjustResult = null };
        var sut = new ProductService(repo, new FakeProductCache(), NullLogger<ProductService>.Instance);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sut.AdjustStockAsync(Guid.NewGuid(), new UpdateStockRequest { Delta = 5 }));
    }

    [Fact]
    public async Task AdjustStockAsync_Success_InvalidatesCache()
    {
        var productId = Guid.NewGuid();
        var updated = new Product { Id = productId, Barcode = "123", Name = "Bread", Price = 5.0m, StockQuantity = 12 };
        var repo = new FakeProductRepository
        {
            Product = updated,
            AdjustResult = updated
        };
        var cache = new FakeProductCache();
        var sut = new ProductService(repo, cache, NullLogger<ProductService>.Instance);

        var result = await sut.AdjustStockAsync(productId, new UpdateStockRequest { Delta = 10 });

        Assert.Equal(12, result.StockQuantity);
        Assert.Equal(1, cache.RemovedCount);
    }

    [Fact]
    public async Task CreateProductAsync_NegativePriceOrStock_ThrowsValidationException()
    {
        var sut = new ProductService(
            new FakeProductRepository(),
            new FakeProductCache(),
            NullLogger<ProductService>.Instance);

        await Assert.ThrowsAsync<ValidationException>(() => sut.CreateProductAsync(new CreateProductRequest
        {
            Barcode = "123",
            Name = "Item",
            Price = -1m,
            StockQuantity = 5
        }));

        await Assert.ThrowsAsync<ValidationException>(() => sut.CreateProductAsync(new CreateProductRequest
        {
            Barcode = "123",
            Name = "Item",
            Price = 1m,
            StockQuantity = -5
        }));
    }

    [Fact]
    public async Task GetProductsAsync_ClampsPaginationBounds()
    {
        var repo = new FakeProductRepository();
        var sut = new ProductService(repo, new FakeProductCache(), NullLogger<ProductService>.Instance);

        await sut.GetProductsAsync(page: 0, pageSize: 999);

        Assert.Equal(1, repo.LastPage);
        Assert.Equal(100, repo.LastPageSize);
    }
}
