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
        public Guid? CapturedUserId { get; private set; }
        public IReadOnlyList<OrderLineItem>? CapturedItems { get; private set; }
        public string? CapturedStatus { get; private set; }
        public string? CapturedIdempotencyKey { get; private set; }
        public int CapturedPage { get; private set; }
        public int CapturedPageSize { get; private set; }
        public CheckoutResult? NextCheckoutResult { get; set; }
        public OrderResponseDto? NextOrder { get; set; }

        public Task<CheckoutResult> ExecuteCheckoutAsync(
            Guid userId,
            IReadOnlyList<OrderLineItem> items,
            string status,
            string? idempotencyKey,
            DateTimeOffset createdAtUtc,
            CancellationToken cancellationToken = default)
        {
            CapturedUserId = userId;
            CapturedItems = items;
            CapturedStatus = status;
            CapturedIdempotencyKey = idempotencyKey;

            var result = NextCheckoutResult ?? new CheckoutResult(
                new OrderResponseDto
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    TotalAmount = 10.00m,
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
                Created: true);

            return Task.FromResult(result);
        }

        public Task<OrderResponseDto?> GetByIdAsync(
            Guid orderId,
            Guid userId,
            bool isAdmin,
            CancellationToken cancellationToken = default)
            => Task.FromResult(NextOrder);

        public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(
            Guid userId,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            CapturedPage = page;
            CapturedPageSize = pageSize;
            return Task.FromResult(new PagedResult<OrderResponseDto>([], page, pageSize, 0));
        }

        public Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(
            Guid orderId, Guid userId, bool isAdmin, string candidatePaymentReference, string currency, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CompleteOrderPaymentAsync(
            string paymentReference, decimal paidAmount, DateTimeOffset paidAtUtc, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(
            string paymentReference, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private static (OrderService Service, FakeOrderRepository Repo) CreateSut()
    {
        var repo = new FakeOrderRepository();
        var service = new OrderService(repo, NullLogger<OrderService>.Instance);
        return (service, repo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-50)]
    public async Task CheckoutAsync_NonPositiveQuantity_ThrowsValidationException(int quantity)
    {
        var (sut, _) = CreateSut();
        var request = new CreateOrderRequest
        {
            Items = [new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = quantity }]
        };

        await Assert.ThrowsAsync<ValidationException>(
            () => sut.CheckoutAsync(Guid.NewGuid(), request));
    }

    [Fact]
    public async Task CheckoutAsync_NullOrEmptyRequest_ThrowsValidationException()
    {
        var (sut, _) = CreateSut();

        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), null));
        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), new CreateOrderRequest()));
    }

    [Fact]
    public async Task CheckoutAsync_EmptyUserId_ThrowsUnauthorizedException()
    {
        var (sut, _) = CreateSut();
        var request = new CreateOrderRequest
        {
            Items = [new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = 1 }]
        };

        await Assert.ThrowsAsync<UnauthorizedException>(() => sut.CheckoutAsync(Guid.Empty, request));
    }

    [Fact]
    public async Task CheckoutAsync_ExceedsMaxItemCount_ThrowsValidationException()
    {
        var (sut, _) = CreateSut();
        var request = new CreateOrderRequest
        {
            Items = Enumerable.Range(0, CreateOrderRequest.MaxItemsPerOrder + 1)
                .Select(_ => new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = 1 })
                .ToList()
        };

        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), request));
    }

    [Fact]
    public async Task CheckoutAsync_DuplicateProductIds_AggregatesQuantitiesAndSortsById()
    {
        var (sut, repo) = CreateSut();
        var productA = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var productB = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var request = new CreateOrderRequest
        {
            Items =
            [
                new OrderItemRequest { ProductId = productA, Quantity = 2 },
                new OrderItemRequest { ProductId = productB, Quantity = 1 },
                new OrderItemRequest { ProductId = productA, Quantity = 3 }
            ]
        };

        var result = await sut.CheckoutAsync(Guid.NewGuid(), request, "  idem-123  ");

        Assert.True(result.Created);
        Assert.NotEqual(Guid.Empty, result.Order.Id);
        Assert.Equal(2, result.Order.Items.Count);
        Assert.Equal(OrderStatuses.Pending, repo.CapturedStatus);
        Assert.Equal("idem-123", repo.CapturedIdempotencyKey);
        Assert.NotNull(repo.CapturedItems);
        Assert.Equal(2, repo.CapturedItems.Count);
        Assert.Equal(productB, repo.CapturedItems[0].ProductId);
        Assert.Equal(1, repo.CapturedItems[0].Quantity);
        Assert.Equal(productA, repo.CapturedItems[1].ProductId);
        Assert.Equal(5, repo.CapturedItems[1].Quantity);
    }

    [Fact]
    public async Task CheckoutAsync_CombinedQuantityExceedsLimit_ThrowsValidationException()
    {
        var (sut, _) = CreateSut();
        var productId = Guid.NewGuid();
        var request = new CreateOrderRequest
        {
            Items =
            [
                new OrderItemRequest { ProductId = productId, Quantity = 6000 },
                new OrderItemRequest { ProductId = productId, Quantity = 5000 }
            ]
        };

        await Assert.ThrowsAsync<ValidationException>(() => sut.CheckoutAsync(Guid.NewGuid(), request));
    }

    [Fact]
    public async Task CheckoutAsync_IdempotencyKeyTooLong_ThrowsValidationException()
    {
        var (sut, _) = CreateSut();
        var request = new CreateOrderRequest
        {
            Items = [new OrderItemRequest { ProductId = Guid.NewGuid(), Quantity = 1 }]
        };

        await Assert.ThrowsAsync<ValidationException>(
            () => sut.CheckoutAsync(Guid.NewGuid(), request, new string('x', 101)));
    }

    [Fact]
    public async Task GetUserOrdersAsync_ClampsPaginationBounds()
    {
        var (sut, repo) = CreateSut();

        await sut.GetUserOrdersAsync(Guid.NewGuid(), page: -5, pageSize: 5000);

        Assert.Equal(1, repo.CapturedPage);
        Assert.Equal(100, repo.CapturedPageSize);
    }

    [Fact]
    public async Task GetOrderByIdAsync_MissingOrder_ThrowsNotFoundException()
    {
        var (sut, _) = CreateSut();

        await Assert.ThrowsAsync<NotFoundException>(
            () => sut.GetOrderByIdAsync(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));
    }
}
