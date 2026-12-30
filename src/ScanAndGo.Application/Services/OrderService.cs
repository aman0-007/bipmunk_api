using Microsoft.Extensions.Logging;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Application.Services;

public sealed class OrderService : IOrderService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxIdempotencyKeyLength = 100;
    private const int MaxQuantityPerProduct = 10000;

    private readonly IOrderRepository _orderRepository;
    private readonly IPricingPolicy _pricingPolicy;
    private readonly IAppMetrics _metrics;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        IOrderRepository orderRepository,
        IPricingPolicy pricingPolicy,
        IAppMetrics metrics,
        ILogger<OrderService> logger)
    {
        _orderRepository = orderRepository;
        _pricingPolicy = pricingPolicy;
        _metrics = metrics;
        _logger = logger;
    }

    public async Task<CheckoutResult> CheckoutAsync(
        Guid userId,
        CreateOrderRequest? request,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (request is null || request.Items is null || request.Items.Count == 0)
        {
            throw new ValidationException("Order must contain at least one item.");
        }

        if (request.Items.Count > CreateOrderRequest.MaxItemsPerOrder)
        {
            throw new ValidationException(
                $"Order cannot contain more than {CreateOrderRequest.MaxItemsPerOrder} line items.");
        }

        string? normalizedIdempotencyKey = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            normalizedIdempotencyKey = idempotencyKey.Trim();
            if (normalizedIdempotencyKey.Length > MaxIdempotencyKeyLength)
            {
                throw new ValidationException(
                    $"Idempotency-Key must not exceed {MaxIdempotencyKeyLength} characters.");
            }
        }

        var aggregatedQuantities = new Dictionary<Guid, int>();
        foreach (var item in request.Items)
        {
            if (item is null)
            {
                throw new ValidationException("Order items must not contain null entries.");
            }

            if (item.ProductId == Guid.Empty)
            {
                throw new ValidationException("Each order item must specify a valid ProductId.");
            }

            if (item.Quantity <= 0)
            {
                throw new ValidationException("Item quantity must be greater than zero.");
            }

            if (item.Quantity > MaxQuantityPerProduct)
            {
                throw new ValidationException(
                    $"Item quantity must not exceed {MaxQuantityPerProduct}.");
            }

            if (aggregatedQuantities.TryGetValue(item.ProductId, out var existingQuantity))
            {
                int combined;
                try
                {
                    combined = checked(existingQuantity + item.Quantity);
                }
                catch (OverflowException)
                {
                    throw new ValidationException("Combined quantity for a product exceeds allowed limits.");
                }

                if (combined > MaxQuantityPerProduct)
                {
                    throw new ValidationException(
                        $"Combined quantity for a product must not exceed {MaxQuantityPerProduct}.");
                }

                aggregatedQuantities[item.ProductId] = combined;
            }
            else
            {
                aggregatedQuantities[item.ProductId] = item.Quantity;
            }
        }

        var storeId = request.StoreId is null || request.StoreId == Guid.Empty
            ? DefaultStore.Id
            : request.StoreId.Value;

        var pricing = _pricingPolicy.GetPricing(storeId);
        var lineItems = aggregatedQuantities
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new OrderLineItem(kvp.Key, kvp.Value))
            .ToList();

        try
        {
            var result = await _orderRepository.ExecuteCheckoutAsync(
                userId,
                storeId,
                lineItems,
                pricing.TaxRate,
                OrderStatuses.Pending,
                normalizedIdempotencyKey,
                DateTimeOffset.UtcNow,
                cancellationToken);

            if (result.Created)
            {
                _metrics.RecordOrderCreated();
            }

            _logger.LogInformation(
                "Checkout processed for UserId {UserId}: OrderId {OrderId}, StoreId {StoreId}, Created {Created}, Items {ItemCount}.",
                userId, result.Order.Id, storeId, result.Created, result.Order.Items.Count);

            return result;
        }
        catch (ConflictException)
        {
            _metrics.RecordStockConflict();
            throw;
        }
    }

    public async Task<OrderResponseDto> GetOrderByIdAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        if (orderId == Guid.Empty)
        {
            throw new ValidationException("A valid order ID is required.");
        }

        var order = await _orderRepository.GetByIdAsync(orderId, userId, isAdmin, cancellationToken);
        if (order is null)
        {
            throw new NotFoundException("Order was not found.");
        }

        return order;
    }

    public async Task<PagedResult<OrderResponseDto>> GetUserOrdersAsync(
        Guid userId,
        int page = 1,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("A valid authenticated user is required.");
        }

        var safePageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        var safePage = Math.Clamp(page, 1, int.MaxValue / safePageSize);

        return await _orderRepository.GetByUserIdPagedAsync(userId, safePage, safePageSize, cancellationToken);
    }
}