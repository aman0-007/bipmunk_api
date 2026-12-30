using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Tests;

public sealed class OrderServiceTests
{
    private sealed class FakeOrderRepository : IOrderRepository
    {
        public Guid? CapturedStoreId { get; private set; }
        public decimal CapturedTaxRate { get; private set; }
        public IReadOnlyList<OrderLineItem>? CapturedItems { get; private set; }
        public string? CapturedStatus { get; private set; }
        public string? CapturedIdempotencyKey { get; private set; }
        public int CapturedPage { get; private set; }
        public int CapturedPageSize { get; private set; }
        public OrderResponseDto? NextOrder { get; set; }

        public Task<CheckoutResult> ExecuteCheckoutAsync(
            Guid userId,
            Guid storeId,
            IReadOnlyList<OrderLineItem> items,
            decimal taxRate,
            string status,
            string? idempotencyKey,
            DateTimeOffset createdAtUtc,
            CancellationToken cancellationToken = default)
        {
            CapturedStoreId = storeId;
            CapturedTaxRate = taxRate;
            CapturedItems = items;
            CapturedStatus = status;
            CapturedIdempotencyKey = idempotencyKey;

            var subtotal = items.Count * 10m;
            var tax = Math.Round(subtotal * taxRate, 2, MidpointRounding.AwayFromZero);

            return Task.FromResult(new CheckoutResult(
                new OrderResponseDto
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    StoreId = storeId,
                    SubtotalAmount = subtotal,
                    TaxAmount = tax,
                    TotalAmount = subtotal + tax,
                    Status = status,
                    CreatedAt = createdAtUtc,
                    Items = items.Select(i => new OrderItemResponseDto
                    {
                        ProductId = i.ProductId,
                        ProductName = "Test Product",
                        Quantity = i.Quantity,
                        UnitPrice = 5.00m
                    }).ToList()
                },
                Created: true));
        }

        public Task<OrderResponseDto?> GetByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
            => Task.FromResult(NextOrder);

        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            CapturedPage = page;
            CapturedPageSize = pageSize;
            return Task.FromResult(new PagedResult<OrderResponseDto>([], page, pageSize, 0));
        }

        public Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(int page, int pageSize, string? status = null, Guid? userId = null, Guid? storeId = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string currency, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(string paymentReference, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(Guid orderId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ExitTransitionResult> MarkOrderExitedAsync(Guid orderId, Guid userId, DateTimeOffset exitedAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private static (OrderService Service, FakeOrderRepository Repo, NoOpAppMetrics Metrics) CreateSut(decimal taxRate = 0.0825m)
    {
        var repo = new FakeOrderRepository();
        var metrics = new NoOpAppMetrics();
        var service = new OrderService(repo, new FixedPricingPolicy(taxRate), metrics, NullLogger<OrderService>.Instance);
        return (service, repo, metrics);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-50)]
    public async Task CheckoutAsync_NonPositiveQuantity_ThrowsValidationException(int quantity)
    {
        var (sut, _, _) = CreateSut();
        var request = new CreateOrderRequest { Items = [new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = quantity }] };
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), request));
    }

    [Fact]
    public async Task CheckoutAsync_NullOrEmptyRequest_ThrowsValidationException()
    {
        var (sut, _, _) = CreateSut();
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), null));
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), new CreateOrderRequest()));
    }

    [Fact]
    public async Task CheckoutAsync_DuplicateProductIds_AggregatesAppliesTaxAndDefaultStore()
    {
        var (sut, repo, metrics) = CreateSut(0.18m);
        var productA = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var productB = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var result = await sut.CheckoutAsync(Guid.NewGuid(), new CreateOrderRequest
        {
            Items =
            [
                new OrderItemRequest { ProductId = productA, Quantity = 2 },
                new OrderItemRequest { ProductId = productB, Quantity = 1 },
                new OrderItemRequest { ProductId = productA, Quantity = 3 }
            ]
        }, "  idem-123  ");

        Assert.True(result.Created);
        Assert.Equal(1, metrics.OrdersCreated);
        Assert.Equal(DefaultStore.Id, repo.CapturedStoreId);
        Assert.Equal(0.18m, repo.CapturedTaxRate);
        Assert.Equal(OrderStatuses.Pending, repo.CapturedStatus);
        Assert.Equal("idem-123", repo.CapturedIdempotencyKey);
        Assert.Equal(2, repo.CapturedItems!.Count);
        Assert.Equal(5, repo.CapturedItems[1].Quantity);
    }

    [Fact]
    public async Task CheckoutAsync_ExceedsMaxItemOrCombinedQuantity_ThrowsValidationException()
    {
        var (sut, _, _) = CreateSut();
        var tooMany = new CreateOrderRequest
        {
            Items = Enumerable.Range(0, CreateOrderRequest.MaxItemsPerOrder + 1)
                .Select(_ => new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = 1 })
                .ToList()
        };
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), tooMany));

        var pid = Guid.NewGuid();
        var tooMuch = new CreateOrderRequest
        {
            Items = [new OrderItemRequest { ProductId = pid, Quantity = 6000 }, new OrderItemRequest { ProductId = pid, Quantity = 5000 }]
        };
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), tooMuch));
    }

    [Fact]
    public async Task GetUserOrdersAsync_ClampsPaginationBounds()
    {
        var (sut, repo, _) = CreateSut();
        await sut.GetUserOrdersAsync(Guid.NewGuid(), page: -5, pageSize: 5000);
        Assert.Equal(1, repo.CapturedPage);
        Assert.Equal(100, repo.CapturedPageSize);
    }
}
