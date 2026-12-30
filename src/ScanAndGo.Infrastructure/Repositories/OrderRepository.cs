using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class OrderRepository : IOrderRepository
{
    private const decimal MaxMonetaryAmount = 9_999_999_999_999_999.99m;

    private readonly DbConnectionFactory _connectionFactory;
    private readonly IProductCache _productCache;
    private readonly ILogger<OrderRepository> _logger;

    public OrderRepository(
        DbConnectionFactory connectionFactory,
        IProductCache productCache,
        ILogger<OrderRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _productCache = productCache;
        _logger = logger;
    }

    public async Task<CheckoutResult> ExecuteCheckoutAsync(
        Guid userId,
        IReadOnlyList<OrderLineItem> items,
        string status,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            // 1. Short-circuit idempotent retries inside the transaction.
            if (!string.IsNullOrEmpty(idempotencyKey))
            {
                var existing = await GetByIdempotencyKeyAsync(
                    connection, userId, idempotencyKey, transaction, cancellationToken);
                if (existing is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return new CheckoutResult(existing, Created: false);
                }
            }

            // 2. Lock all requested products in deterministic Id order to prevent deadlocks and TOCTOU races.
            var productIds = items.Select(i => i.ProductId).OrderBy(id => id).ToArray();
            const string lockProductsSql = """
                SELECT Id, Barcode, Name, Price, StockQuantity
                FROM Products
                WHERE Id = ANY(@ProductIds)
                ORDER BY Id
                FOR UPDATE;
                """;

            var lockedProducts = (await connection.QueryAsync<LockedProductRow>(
                new CommandDefinition(
                    lockProductsSql,
                    new { ProductIds = productIds },
                    transaction,
                    cancellationToken: cancellationToken)))
                .ToDictionary(p => p.Id);

            // 3. Validate existence, stock availability, and calculate total authoritatively from DB prices.
            decimal totalAmount = 0m;
            var responseItems = new List<OrderItemResponseDto>(items.Count);
            var quantities = new int[items.Count];
            var unitPrices = new decimal[items.Count];

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!lockedProducts.TryGetValue(item.ProductId, out var product))
                {
                    throw new NotFoundException($"Product with ID {item.ProductId} was not found.");
                }

                if (product.StockQuantity < item.Quantity)
                {
                    throw new ConflictException(
                        $"Insufficient stock for '{product.Name}'. Available: {product.StockQuantity}.");
                }

                decimal lineTotal;
                try
                {
                    lineTotal = checked(product.Price * item.Quantity);
                    totalAmount = checked(totalAmount + lineTotal);
                }
                catch (OverflowException)
                {
                    throw new ValidationException("Order total exceeds maximum supported amount.");
                }

                if (totalAmount > MaxMonetaryAmount)
                {
                    throw new ValidationException("Order total exceeds maximum supported amount.");
                }

                quantities[i] = item.Quantity;
                unitPrices[i] = product.Price;
                responseItems.Add(new OrderItemResponseDto
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    Quantity = item.Quantity,
                    UnitPrice = product.Price
                });
            }

            // 4. Insert the Order with explicit UTC timestamp and capture generated Id and persisted CreatedAt.
            const string insertOrderSql = """
                INSERT INTO Orders (UserId, TotalAmount, Status, IdempotencyKey, CreatedAt)
                VALUES (@UserId, @TotalAmount, @Status, @IdempotencyKey, @CreatedAt)
                RETURNING Id, CreatedAt;
                """;

            var insertedOrder = await connection.QuerySingleAsync<InsertedOrderRow>(
                new CommandDefinition(
                    insertOrderSql,
                    new
                    {
                        UserId = userId,
                        TotalAmount = totalAmount,
                        Status = status,
                        IdempotencyKey = idempotencyKey,
                        CreatedAt = createdAtUtc.ToUniversalTime()
                    },
                    transaction,
                    cancellationToken: cancellationToken));

            // 5. Batch-insert all OrderItems in a single round-trip via UNNEST.
            const string insertItemsSql = """
                INSERT INTO OrderItems (OrderId, ProductId, Quantity, UnitPrice)
                SELECT @OrderId, u.product_id, u.quantity, u.unit_price
                FROM UNNEST(@ProductIds, @Quantities, @UnitPrices) AS u(product_id, quantity, unit_price);
                """;

            var orderedIds = items.Select(i => i.ProductId).ToArray();
            await connection.ExecuteAsync(new CommandDefinition(
                insertItemsSql,
                new
                {
                    OrderId = insertedOrder.Id,
                    ProductIds = orderedIds,
                    Quantities = quantities,
                    UnitPrices = unitPrices
                },
                transaction,
                cancellationToken: cancellationToken));

            // 6. Batch-decrement stock atomically in a single round-trip.
            const string decrementStockSql = """
                UPDATE Products AS p
                SET StockQuantity = p.StockQuantity - u.quantity
                FROM UNNEST(@ProductIds, @Quantities) AS u(product_id, quantity)
                WHERE p.Id = u.product_id
                  AND p.StockQuantity >= u.quantity;
                """;

            var updatedProductRows = await connection.ExecuteAsync(new CommandDefinition(
                decrementStockSql,
                new { ProductIds = orderedIds, Quantities = quantities },
                transaction,
                cancellationToken: cancellationToken));

            if (updatedProductRows != items.Count)
            {
                throw new ConflictException("Insufficient stock to complete checkout.");
            }

            await transaction.CommitAsync(cancellationToken);

            // Invalidate cached product snapshots only after commit succeeds.
            foreach (var product in lockedProducts.Values)
            {
                _productCache.RemoveByBarcode(product.Barcode);
            }

            var response = new OrderResponseDto
            {
                Id = insertedOrder.Id,
                UserId = userId,
                TotalAmount = totalAmount,
                Status = status,
                CreatedAt = insertedOrder.CreatedAt,
                Items = responseItems
            };

            return new CheckoutResult(response, Created: true);
        }
        catch (PostgresException ex) when (
            !string.IsNullOrEmpty(idempotencyKey) &&
            ex.SqlState == PostgresErrorCodes.UniqueViolation &&
            string.Equals(ex.ConstraintName, "uq_orders_user_idempotency", StringComparison.OrdinalIgnoreCase))
        {
            await SafeRollbackAsync(transaction, ex);

            // Another concurrent request with the same Idempotency-Key won the race; return that order.
            var existing = await GetByIdempotencyKeyAsync(
                connection, userId, idempotencyKey, transaction: null, cancellationToken);
            if (existing is not null)
            {
                return new CheckoutResult(existing, Created: false);
            }

            throw new ConflictException("Duplicate idempotency key conflict.");
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    public async Task<OrderResponseDto?> GetByIdAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                o.Id, o.UserId, o.TotalAmount, o.Status, o.PaymentReference, o.PaidAt, o.CreatedAt,
                oi.Id AS ItemSplit, oi.ProductId, oi.Quantity, oi.UnitPrice,
                p.Name AS ProductName
            FROM Orders o
            LEFT JOIN OrderItems oi ON o.Id = oi.OrderId
            LEFT JOIN Products p ON oi.ProductId = p.Id
            WHERE o.Id = @OrderId
              AND (@IsAdmin = TRUE OR o.UserId = @UserId)
            ORDER BY oi.Id ASC;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var orders = await QueryOrdersWithItemsAsync(
            connection,
            sql,
            new { OrderId = orderId, UserId = userId, IsAdmin = isAdmin },
            transaction: null,
            cancellationToken);

        return orders.FirstOrDefault();
    }

    public async Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        const string countSql = "SELECT COUNT(*) FROM Orders WHERE UserId = @UserId;";
        const string pageIdsSql = """
            SELECT Id
            FROM Orders
            WHERE UserId = @UserId
            ORDER BY CreatedAt DESC, Id DESC
            LIMIT @Limit OFFSET @Offset;
            """;
        const string detailsSql = """
            SELECT
                o.Id, o.UserId, o.TotalAmount, o.Status, o.PaymentReference, o.PaidAt, o.CreatedAt,
                oi.Id AS ItemSplit, oi.ProductId, oi.Quantity, oi.UnitPrice,
                p.Name AS ProductName
            FROM Orders o
            LEFT JOIN OrderItems oi ON o.Id = oi.OrderId
            LEFT JOIN Products p ON oi.ProductId = p.Id
            WHERE o.Id = ANY(@OrderIds)
            ORDER BY o.CreatedAt DESC, o.Id DESC, oi.Id ASC;
            """;

        var offset = (page - 1) * pageSize;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, new { UserId = userId }, cancellationToken: cancellationToken));

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<OrderResponseDto>([], page, pageSize, totalCount);
        }

        var orderIds = (await connection.QueryAsync<Guid>(
            new CommandDefinition(
                pageIdsSql,
                new { UserId = userId, Limit = pageSize, Offset = offset },
                cancellationToken: cancellationToken))).ToArray();

        if (orderIds.Length == 0)
        {
            return new PagedResult<OrderResponseDto>([], page, pageSize, totalCount);
        }

        var orders = await QueryOrdersWithItemsAsync(
            connection,
            detailsSql,
            new { OrderIds = orderIds },
            transaction: null,
            cancellationToken);

        return new PagedResult<OrderResponseDto>(orders, page, pageSize, totalCount);
    }

    public async Task<PaymentIntentDto?> AssignOrGetPaymentReferenceAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        string candidatePaymentReference,
        string currency,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Orders
            SET PaymentReference = COALESCE(PaymentReference, @CandidateRef)
            WHERE Id = @OrderId
              AND (@IsAdmin = TRUE OR UserId = @UserId)
            RETURNING Id, PaymentReference, TotalAmount, Status;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<PaymentIntentRow>(
            new CommandDefinition(
                sql,
                new
                {
                    OrderId = orderId,
                    UserId = userId,
                    IsAdmin = isAdmin,
                    CandidateRef = candidatePaymentReference
                },
                cancellationToken: cancellationToken));

        return row is null
            ? null
            : new PaymentIntentDto(row.Id, row.PaymentReference, row.TotalAmount, currency, row.Status);
    }

    public async Task<PaymentTransitionResult> CompleteOrderPaymentAsync(
        string paymentReference,
        decimal paidAmount,
        DateTimeOffset paidAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string selectSql = """
                SELECT Id, TotalAmount, Status
                FROM Orders
                WHERE PaymentReference = @PaymentReference
                FOR UPDATE;
                """;

            var order = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                new CommandDefinition(
                    selectSql,
                    new { PaymentReference = paymentReference },
                    transaction,
                    cancellationToken: cancellationToken));

            if (order is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty);
            }

            if (order.Status is "Completed" or "Cancelled")
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, true, false, order.Id, order.Status);
            }

            if (paidAmount != order.TotalAmount)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, false, true, order.Id, order.Status);
            }

            const string updateSql = """
                UPDATE Orders
                SET Status = 'Completed', PaidAt = @PaidAt
                WHERE Id = @OrderId;
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                updateSql,
                new { OrderId = order.Id, PaidAt = paidAtUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return new PaymentTransitionResult(true, false, false, order.Id, "Completed");
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    public async Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(
        string paymentReference,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string selectSql = """
                SELECT Id, TotalAmount, Status
                FROM Orders
                WHERE PaymentReference = @PaymentReference
                FOR UPDATE;
                """;

            var order = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                new CommandDefinition(
                    selectSql,
                    new { PaymentReference = paymentReference },
                    transaction,
                    cancellationToken: cancellationToken));

            if (order is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty);
            }

            if (order.Status is "Cancelled" or "Completed")
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, true, false, order.Id, order.Status);
            }

            const string cancelSql = """
                UPDATE Orders
                SET Status = 'Cancelled'
                WHERE Id = @OrderId;
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                cancelSql,
                new { OrderId = order.Id },
                transaction,
                cancellationToken: cancellationToken));

            const string restockSql = """
                UPDATE Products AS p
                SET StockQuantity = p.StockQuantity + oi.Quantity
                FROM (
                    SELECT ProductId, Quantity
                    FROM OrderItems
                    WHERE OrderId = @OrderId
                    ORDER BY ProductId
                ) AS oi
                WHERE p.Id = oi.ProductId
                RETURNING p.Barcode;
                """;

            var restockedBarcodes = (await connection.QueryAsync<string>(
                new CommandDefinition(
                    restockSql,
                    new { OrderId = order.Id },
                    transaction,
                    cancellationToken: cancellationToken))).ToList();

            await transaction.CommitAsync(cancellationToken);

            foreach (var barcode in restockedBarcodes)
            {
                _productCache.RemoveByBarcode(barcode);
            }

            return new PaymentTransitionResult(true, false, false, order.Id, "Cancelled");
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    private static async Task<OrderResponseDto?> GetByIdempotencyKeyAsync(
        NpgsqlConnection connection,
        Guid userId,
        string idempotencyKey,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                o.Id, o.UserId, o.TotalAmount, o.Status, o.PaymentReference, o.PaidAt, o.CreatedAt,
                oi.Id AS ItemSplit, oi.ProductId, oi.Quantity, oi.UnitPrice,
                p.Name AS ProductName
            FROM Orders o
            LEFT JOIN OrderItems oi ON o.Id = oi.OrderId
            LEFT JOIN Products p ON oi.ProductId = p.Id
            WHERE o.UserId = @UserId
              AND o.IdempotencyKey = @IdempotencyKey
            ORDER BY oi.Id ASC;
            """;

        var orders = await QueryOrdersWithItemsAsync(
            connection,
            sql,
            new { UserId = userId, IdempotencyKey = idempotencyKey },
            transaction,
            cancellationToken);

        return orders.FirstOrDefault();
    }

    private static async Task<List<OrderResponseDto>> QueryOrdersWithItemsAsync(
        NpgsqlConnection connection,
        string sql,
        object parameters,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var orderMap = new Dictionary<Guid, OrderResponseDto>();
        var orderedList = new List<OrderResponseDto>();

        await connection.QueryAsync<OrderResponseDto, OrderItemRow, OrderResponseDto>(
            new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken),
            (order, item) =>
            {
                if (!orderMap.TryGetValue(order.Id, out var current))
                {
                    current = order;
                    orderMap.Add(current.Id, current);
                    orderedList.Add(current);
                }

                if (item is not null && item.ProductId != Guid.Empty)
                {
                    current.Items.Add(new OrderItemResponseDto
                    {
                        ProductId = item.ProductId,
                        ProductName = item.ProductName ?? string.Empty,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice
                    });
                }

                return current;
            },
            splitOn: "ItemSplit");

        return orderedList;
    }

    private async Task SafeRollbackAsync(NpgsqlTransaction transaction, Exception originalException)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception rollbackEx)
        {
            _logger.LogError(
                rollbackEx,
                "Failed to roll back checkout transaction after error: {OriginalError}",
                originalException.Message);
        }
    }

    private sealed class LockedProductRow
    {
        public Guid Id { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int StockQuantity { get; set; }
    }

    private sealed class InsertedOrderRow
    {
        public Guid Id { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    private sealed class OrderItemRow
    {
        public Guid ItemSplit { get; set; }
        public Guid ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string? ProductName { get; set; }
    }

    private sealed class PaymentIntentRow
    {
        public Guid Id { get; set; }
        public string PaymentReference { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    private sealed class LockedOrderPaymentRow
    {
        public Guid Id { get; set; }
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = string.Empty;
    }
}