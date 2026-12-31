using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class OrderRepository : IOrderRepository
{
    private const decimal MaxMonetaryAmount = 9_999_999_999_999_999.99m;

    private const string OrderSelectColumns = """
        o.Id, o.UserId, o.StoreId, o.SubtotalAmount, o.TaxAmount, o.DiscountAmount,
        o.TotalAmount, o.Status, o.PaymentReference, o.PaymentProvider, o.ProviderPaymentId,
        o.RefundReference, o.PaidAt, o.RefundedAt, o.ExitedAt, o.CreatedAt,
        oi.Id AS ItemSplit, oi.ProductId, oi.Quantity, oi.UnitPrice,
        p.Name AS ProductName
        """;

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
        Guid storeId,
        IReadOnlyList<OrderLineItem> items,
        decimal taxRate,
        string status,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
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

            var productIds = items.Select(i => i.ProductId).OrderBy(id => id).ToArray();
            const string lockProductsSql = """
                SELECT Id, StoreId, Barcode, Name, Price, StockQuantity, IsActive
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

            decimal subtotalAmount = 0m;
            var responseItems = new List<OrderItemResponseDto>(items.Count);
            var quantities = new int[items.Count];
            var unitPrices = new decimal[items.Count];

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!lockedProducts.TryGetValue(item.ProductId, out var product) || !product.IsActive || product.StoreId != storeId)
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
                    subtotalAmount = checked(subtotalAmount + lineTotal);
                }
                catch (OverflowException)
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

            decimal taxAmount;
            decimal discountAmount = 0m;
            decimal totalAmount;
            try
            {
                taxAmount = Math.Round(checked(subtotalAmount * taxRate), 2, MidpointRounding.AwayFromZero);
                totalAmount = checked(subtotalAmount + taxAmount - discountAmount);
            }
            catch (OverflowException)
            {
                throw new ValidationException("Order total exceeds maximum supported amount.");
            }

            if (totalAmount > MaxMonetaryAmount || subtotalAmount > MaxMonetaryAmount)
            {
                throw new ValidationException("Order total exceeds maximum supported amount.");
            }

            const string insertOrderSql = """
                INSERT INTO Orders (
                    UserId, StoreId, SubtotalAmount, TaxAmount, DiscountAmount, TotalAmount, Status, IdempotencyKey, CreatedAt)
                VALUES (
                    @UserId, @StoreId, @SubtotalAmount, @TaxAmount, @DiscountAmount, @TotalAmount, @Status, @IdempotencyKey, @CreatedAt)
                RETURNING Id, CreatedAt;
                """;

            var insertedOrder = await connection.QuerySingleAsync<InsertedOrderRow>(
                new CommandDefinition(
                    insertOrderSql,
                    new
                    {
                        UserId = userId,
                        StoreId = storeId,
                        SubtotalAmount = subtotalAmount,
                        TaxAmount = taxAmount,
                        DiscountAmount = discountAmount,
                        TotalAmount = totalAmount,
                        Status = status,
                        IdempotencyKey = idempotencyKey,
                        CreatedAt = createdAtUtc.ToUniversalTime()
                    },
                    transaction,
                    cancellationToken: cancellationToken));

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

            const string decrementStockSql = """
                UPDATE Products AS p
                SET StockQuantity = p.StockQuantity - u.quantity,
                    UpdatedAt = NOW()
                FROM UNNEST(@ProductIds, @Quantities) AS u(product_id, quantity)
                WHERE p.Id = u.product_id
                  AND p.IsActive = TRUE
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

            foreach (var product in lockedProducts.Values)
            {
                await _productCache.RemoveByBarcodeAsync(product.StoreId, product.Barcode, CancellationToken.None);
            }

            var response = new OrderResponseDto
            {
                Id = insertedOrder.Id,
                UserId = userId,
                StoreId = storeId,
                SubtotalAmount = subtotalAmount,
                TaxAmount = taxAmount,
                DiscountAmount = discountAmount,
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

            var existing = await GetByIdempotencyKeyAsync(
                connection, userId, idempotencyKey, transaction: null, cancellationToken);
            if (existing is not null)
            {
                return new CheckoutResult(existing, Created: false);
            }

            throw new ConflictException("Duplicate idempotency key conflict.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            await SafeRollbackAsync(transaction, ex);
            throw new ValidationException("Specified store or referenced entity does not exist.");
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
        var sql = $"""
            SELECT {OrderSelectColumns}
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

    public async Task<OrderResponseDto?> GetByPaymentReferenceAsync(
        string paymentReference,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var sql = $"""
            SELECT {OrderSelectColumns}
            FROM Orders o
            LEFT JOIN OrderItems oi ON o.Id = oi.OrderId
            LEFT JOIN Products p ON oi.ProductId = p.Id
            WHERE o.PaymentReference = @PaymentReference
              AND (@IsAdmin = TRUE OR o.UserId = @UserId)
            ORDER BY oi.Id ASC;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var orders = await QueryOrdersWithItemsAsync(
            connection,
            sql,
            new { PaymentReference = paymentReference, UserId = userId, IsAdmin = isAdmin },
            transaction: null,
            cancellationToken);

        return orders.FirstOrDefault();
    }

    public Task<PagedResult<OrderResponseDto>> GetByUserIdPagedAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
        => GetAllPagedAsync(page, pageSize, status: null, userId: userId, storeId: null, cancellationToken);

    public async Task<PagedResult<OrderResponseDto>> GetAllPagedAsync(
        int page,
        int pageSize,
        string? status = null,
        Guid? userId = null,
        Guid? storeId = null,
        CancellationToken cancellationToken = default)
    {
        var conditions = new List<string>();
        var parameters = new DynamicParameters();

        if (!string.IsNullOrWhiteSpace(status))
        {
            conditions.Add("Status = @Status");
            parameters.Add("Status", status);
        }

        if (userId is not null && userId != Guid.Empty)
        {
            conditions.Add("UserId = @UserId");
            parameters.Add("UserId", userId.Value);
        }

        if (storeId is not null && storeId != Guid.Empty)
        {
            conditions.Add("StoreId = @StoreId");
            parameters.Add("StoreId", storeId.Value);
        }

        var whereClause = conditions.Count > 0 ? $" WHERE {string.Join(" AND ", conditions)}" : string.Empty;
        var countSql = $"SELECT COUNT(*) FROM Orders{whereClause};";
        var pageIdsSql = $"""
            SELECT Id
            FROM Orders{whereClause}
            ORDER BY CreatedAt DESC, Id DESC
            LIMIT @Limit OFFSET @Offset;
            """;
        var detailsSql = $"""
            SELECT {OrderSelectColumns}
            FROM Orders o
            LEFT JOIN OrderItems oi ON o.Id = oi.OrderId
            LEFT JOIN Products p ON oi.ProductId = p.Id
            WHERE o.Id = ANY(@OrderIds)
            ORDER BY o.CreatedAt DESC, o.Id DESC, oi.Id ASC;
            """;

        var offset = (long)(page - 1) * pageSize;
        parameters.Add("Limit", pageSize);
        parameters.Add("Offset", offset);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken));

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<OrderResponseDto>([], page, pageSize, totalCount);
        }

        var orderIds = (await connection.QueryAsync<Guid>(
            new CommandDefinition(pageIdsSql, parameters, cancellationToken: cancellationToken))).ToArray();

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
        string provider,
        string providerPaymentId,
        string currency,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Orders
            SET PaymentReference = CASE WHEN Status = 'Pending' THEN COALESCE(PaymentReference, @CandidateRef) ELSE PaymentReference END,
                PaymentProvider = CASE WHEN Status = 'Pending' THEN COALESCE(PaymentProvider, @Provider) ELSE PaymentProvider END,
                ProviderPaymentId = CASE WHEN Status = 'Pending' THEN COALESCE(ProviderPaymentId, @ProviderPaymentId) ELSE ProviderPaymentId END
            WHERE Id = @OrderId
              AND (@IsAdmin = TRUE OR UserId = @UserId)
            RETURNING Id, PaymentReference, PaymentProvider, ProviderPaymentId, TotalAmount, Status;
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
                    CandidateRef = candidatePaymentReference,
                    Provider = provider,
                    ProviderPaymentId = providerPaymentId
                },
                cancellationToken: cancellationToken));

        if (row is null)
        {
            return null;
        }

        if (!string.Equals(row.Status, OrderStatuses.Pending, StringComparison.Ordinal))
        {
            throw new ConflictException($"Cannot initiate payment for an order with status '{row.Status}'.");
        }

        var minorUnits = (long)Math.Round(row.TotalAmount * 100m, 0, MidpointRounding.AwayFromZero);
        return new PaymentIntentDto(
            row.Id,
            row.PaymentReference,
            row.PaymentProvider ?? provider,
            row.ProviderPaymentId ?? providerPaymentId,
            string.Empty,
            string.Empty,
            row.TotalAmount,
            minorUnits,
            currency,
            row.Status);
    }

    public async Task<PaymentTransitionResult> CompleteOrderPaymentAsync(
        string paymentReference,
        decimal paidAmount,
        DateTimeOffset paidAtUtc,
        string? webhookEventId = null,
        string? provider = null,
        string? providerPaymentId = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            if (!string.IsNullOrEmpty(webhookEventId))
            {
                var insertedEvent = await TryRecordWebhookEventAsync(
                    connection, transaction, webhookEventId, provider ?? "unknown", "payment.succeeded", paymentReference, cancellationToken);
                if (!insertedEvent)
                {
                    var recordedRef = await connection.QuerySingleOrDefaultAsync<string?>(
                        new CommandDefinition(
                            "SELECT PaymentReference FROM PaymentWebhookEvents WHERE EventId = @EventId;",
                            new { EventId = webhookEventId },
                            transaction,
                            cancellationToken: cancellationToken));
                    var lookupRef = string.IsNullOrEmpty(recordedRef) ? paymentReference : recordedRef;
                    var existingId = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                        new CommandDefinition(
                            "SELECT Id, TotalAmount, Status FROM Orders WHERE PaymentReference = @PaymentReference;",
                            new { PaymentReference = lookupRef },
                            transaction,
                            cancellationToken: cancellationToken));
                    await transaction.CommitAsync(cancellationToken);
                    return existingId is null
                        ? new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty)
                        : new PaymentTransitionResult(true, true, false, existingId.Id, existingId.Status);
                }
            }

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
                // Roll back so an out-of-order webhook EventId is NOT permanently consumed before the order reference exists.
                await transaction.RollbackAsync(CancellationToken.None);
                return new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty);
            }

            if (order.Status is OrderStatuses.Completed or OrderStatuses.Cancelled or OrderStatuses.Refunded)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, true, false, order.Id, order.Status);
            }

            if (paidAmount != order.TotalAmount)
            {
                // Roll back so the EventId is not consumed and a redelivery reports the mismatch again.
                await transaction.RollbackAsync(CancellationToken.None);
                return new PaymentTransitionResult(true, false, true, order.Id, order.Status);
            }

            const string updateSql = """
                UPDATE Orders
                SET Status = 'Completed',
                    PaidAt = @PaidAt,
                    PaymentProvider = COALESCE(PaymentProvider, @Provider),
                    ProviderPaymentId = COALESCE(ProviderPaymentId, @ProviderPaymentId)
                WHERE Id = @OrderId;
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                updateSql,
                new
                {
                    OrderId = order.Id,
                    PaidAt = paidAtUtc.ToUniversalTime(),
                    Provider = provider,
                    ProviderPaymentId = providerPaymentId
                },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return new PaymentTransitionResult(true, false, false, order.Id, OrderStatuses.Completed);
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    public Task<PaymentTransitionResult> CancelOrderPaymentWithRestockAsync(
        string paymentReference,
        string? webhookEventId = null,
        string? provider = null,
        string? eventType = null,
        CancellationToken cancellationToken = default)
        => CancelWithRestockInternalAsync(
            "WHERE PaymentReference = @Key",
            new { Key = paymentReference },
            webhookEventId,
            provider,
            string.IsNullOrWhiteSpace(eventType) ? "payment.failed" : eventType,
            paymentReference,
            cancellationToken);

    public Task<PaymentTransitionResult> CancelOrderByIdWithRestockAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
        => CancelWithRestockInternalAsync(
            "WHERE Id = @Key",
            new { Key = orderId },
            webhookEventId: null,
            provider: null,
            eventType: null,
            paymentReference: null,
            cancellationToken);

    public async Task<bool> TryClaimOrderForRefundAsync(
        Guid orderId,
        string claimReference,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Orders
            SET RefundReference = @ClaimRef
            WHERE Id = @OrderId
              AND Status = 'Completed'
              AND RefundReference IS NULL;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { OrderId = orderId, ClaimRef = claimReference },
            cancellationToken: cancellationToken));

        return updated == 1;
    }

    public async Task ReleaseRefundClaimAsync(
        Guid orderId,
        string claimReference,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Orders
            SET RefundReference = NULL
            WHERE Id = @OrderId
              AND Status = 'Completed'
              AND RefundReference = @ClaimRef;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { OrderId = orderId, ClaimRef = claimReference },
            cancellationToken: cancellationToken));
    }

    public async Task<PaymentTransitionResult> MarkOrderRefundedAsync(
        Guid orderId,
        string refundReference,
        bool restock,
        DateTimeOffset refundedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var order = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                new CommandDefinition(
                    "SELECT Id, TotalAmount, Status FROM Orders WHERE Id = @OrderId FOR UPDATE;",
                    new { OrderId = orderId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (order is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty);
            }

            if (!string.Equals(order.Status, OrderStatuses.Completed, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, true, false, order.Id, order.Status);
            }

            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE Orders
                SET Status = 'Refunded',
                    RefundReference = @RefundReference,
                    RefundedAt = @RefundedAt
                WHERE Id = @OrderId;
                """,
                new { OrderId = order.Id, RefundReference = refundReference, RefundedAt = refundedAtUtc.ToUniversalTime() },
                transaction,
                cancellationToken: cancellationToken));

            var restockedProducts = new List<RestockedProductRow>();
            if (restock)
            {
                restockedProducts = await RestockOrderItemsDeterministicallyAsync(
                    connection, transaction, [order.Id], cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            foreach (var product in restockedProducts)
            {
                await _productCache.RemoveByBarcodeAsync(product.StoreId, product.Barcode, CancellationToken.None);
            }

            return new PaymentTransitionResult(true, false, false, order.Id, OrderStatuses.Refunded);
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    public async Task<long?> GetPassNumberAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<long?>(new CommandDefinition(
            "SELECT PassNumber FROM Orders WHERE Id = @OrderId;",
            new { OrderId = orderId },
            cancellationToken: cancellationToken));
    }

    public async Task<(Guid OrderId, Guid UserId)?> FindByPassNumberAsync(
        long passNumber,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<(Guid OrderId, Guid UserId)?>(new CommandDefinition(
            "SELECT Id, UserId FROM Orders WHERE PassNumber = @PassNumber;",
            new { PassNumber = passNumber },
            cancellationToken: cancellationToken));
    }

    public async Task<ExitTransitionResult> MarkOrderExitedAsync(
        Guid orderId,
        Guid userId,
        DateTimeOffset exitedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string selectSql = """
                SELECT o.Id, o.UserId, o.Status, o.ExitedAt, o.TotalAmount,
                       COALESCE((SELECT SUM(oi.Quantity) FROM OrderItems oi WHERE oi.OrderId = o.Id), 0) AS ItemCount
                FROM Orders o
                WHERE o.Id = @OrderId
                  AND o.UserId = @UserId
                FOR UPDATE;
                """;

            var row = await connection.QuerySingleOrDefaultAsync<LockedOrderExitRow>(
                new CommandDefinition(
                    selectSql,
                    new { OrderId = orderId, UserId = userId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (row is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ExitTransitionResult(false, false, false, Guid.Empty, null, 0m, 0);
            }

            if (!string.Equals(row.Status, OrderStatuses.Completed, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return new ExitTransitionResult(true, true, false, row.Id, row.ExitedAt, row.TotalAmount, row.ItemCount);
            }

            if (row.ExitedAt is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ExitTransitionResult(true, false, true, row.Id, row.ExitedAt, row.TotalAmount, row.ItemCount);
            }

            var exitedAt = exitedAtUtc.ToUniversalTime();
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE Orders SET ExitedAt = @ExitedAt WHERE Id = @OrderId;",
                new { OrderId = row.Id, ExitedAt = exitedAt },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return new ExitTransitionResult(true, false, false, row.Id, exitedAt, row.TotalAmount, row.ItemCount);
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    public async Task<AbandonedOrderExpiryResult> ExpireAbandonedOrdersAsync(
        DateTimeOffset olderThanUtc,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string findExpiredSql = """
                SELECT Id
                FROM Orders
                WHERE Status = 'Pending'
                  AND CreatedAt < @Cutoff
                ORDER BY CreatedAt ASC
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED;
                """;

            var expiredIds = (await connection.QueryAsync<Guid>(new CommandDefinition(
                findExpiredSql,
                new { Cutoff = olderThanUtc.ToUniversalTime(), BatchSize = batchSize },
                transaction,
                cancellationToken: cancellationToken))).ToArray();

            if (expiredIds.Length == 0)
            {
                await transaction.CommitAsync(cancellationToken);
                return new AbandonedOrderExpiryResult([]);
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE Orders SET Status = 'Cancelled' WHERE Id = ANY(@Ids);",
                new { Ids = expiredIds },
                transaction,
                cancellationToken: cancellationToken));

            var restockedProducts = await RestockOrderItemsDeterministicallyAsync(
                connection, transaction, expiredIds, cancellationToken);

            // Insert audit log entries atomically in the same transaction.
            var cutoffJson = System.Text.Json.JsonSerializer.Serialize(new { CutoffUtc = olderThanUtc.ToUniversalTime() });
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO AuditLogs (ActorUserId, Action, EntityType, EntityId, Details)
                SELECT NULL, 'order.expired_abandoned', 'Order', id::text, CAST(@Details AS jsonb)
                FROM UNNEST(@Ids) AS id;
                """,
                new { Ids = expiredIds, Details = cutoffJson },
                transaction,
                cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);

            foreach (var product in restockedProducts)
            {
                await _productCache.RemoveByBarcodeAsync(product.StoreId, product.Barcode, CancellationToken.None);
            }

            return new AbandonedOrderExpiryResult(expiredIds);
        }
        catch (Exception ex)
        {
            await SafeRollbackAsync(transaction, ex);
            throw;
        }
    }

    private static async Task<List<RestockedProductRow>> RestockOrderItemsDeterministicallyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid[] orderIds,
        CancellationToken cancellationToken)
    {
        // Explicitly lock Products rows in sorted Id order before updating to guarantee deadlock-free lock acquisition.
        var productIds = (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT p.Id
            FROM Products p
            WHERE p.Id IN (
                SELECT DISTINCT ProductId
                FROM OrderItems
                WHERE OrderId = ANY(@Ids)
            )
            ORDER BY p.Id
            FOR UPDATE;
            """,
            new { Ids = orderIds },
            transaction,
            cancellationToken: cancellationToken))).ToArray();

        if (productIds.Length == 0)
        {
            return [];
        }

        const string restockBatchSql = """
            UPDATE Products AS p
            SET StockQuantity = LEAST(p.StockQuantity::bigint + agg.total_qty, 2147483647)::int,
                UpdatedAt = NOW()
            FROM (
                SELECT ProductId, SUM(Quantity)::bigint AS total_qty
                FROM OrderItems
                WHERE OrderId = ANY(@Ids)
                GROUP BY ProductId
            ) AS agg
            WHERE p.Id = agg.ProductId
            RETURNING p.StoreId, p.Barcode;
            """;

        return (await connection.QueryAsync<RestockedProductRow>(new CommandDefinition(
            restockBatchSql,
            new { Ids = orderIds },
            transaction,
            cancellationToken: cancellationToken))).ToList();
    }

    private static async Task<bool> TryRecordWebhookEventAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string eventId,
        string provider,
        string eventType,
        string paymentReference,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO PaymentWebhookEvents (EventId, Provider, EventType, PaymentReference)
            VALUES (@EventId, @Provider, @EventType, @PaymentReference)
            ON CONFLICT (EventId) DO NOTHING;
            """;

        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { EventId = eventId, Provider = provider, EventType = eventType, PaymentReference = paymentReference },
            transaction,
            cancellationToken: cancellationToken));

        return inserted == 1;
    }

    private async Task<PaymentTransitionResult> CancelWithRestockInternalAsync(
        string whereClause,
        object keyParam,
        string? webhookEventId,
        string? provider,
        string? eventType,
        string? paymentReference,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            if (!string.IsNullOrEmpty(webhookEventId))
            {
                var insertedEvent = await TryRecordWebhookEventAsync(
                    connection,
                    transaction,
                    webhookEventId,
                    provider ?? "unknown",
                    eventType ?? "payment.failed",
                    paymentReference ?? string.Empty,
                    cancellationToken);

                if (!insertedEvent)
                {
                    var recordedRef = await connection.QuerySingleOrDefaultAsync<string?>(
                        new CommandDefinition(
                            "SELECT PaymentReference FROM PaymentWebhookEvents WHERE EventId = @EventId;",
                            new { EventId = webhookEventId },
                            transaction,
                            cancellationToken: cancellationToken));
                    var lookupRef = string.IsNullOrEmpty(recordedRef) ? paymentReference : recordedRef;
                    var existing = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                        new CommandDefinition(
                            "SELECT Id, TotalAmount, Status FROM Orders WHERE PaymentReference = @PaymentReference;",
                            new { PaymentReference = lookupRef },
                            transaction,
                            cancellationToken: cancellationToken));
                    await transaction.CommitAsync(cancellationToken);
                    return existing is null
                        ? new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty)
                        : new PaymentTransitionResult(true, true, false, existing.Id, existing.Status);
                }
            }

            var selectSql = $"""
                SELECT Id, TotalAmount, Status
                FROM Orders
                {whereClause}
                FOR UPDATE;
                """;

            var order = await connection.QuerySingleOrDefaultAsync<LockedOrderPaymentRow>(
                new CommandDefinition(selectSql, keyParam, transaction, cancellationToken: cancellationToken));

            if (order is null)
            {
                // Roll back so an out-of-order webhook EventId is NOT permanently consumed before the order reference exists.
                await transaction.RollbackAsync(CancellationToken.None);
                return new PaymentTransitionResult(false, false, false, Guid.Empty, string.Empty);
            }

            if (order.Status is OrderStatuses.Cancelled or OrderStatuses.Completed or OrderStatuses.Refunded)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PaymentTransitionResult(true, true, false, order.Id, order.Status);
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE Orders SET Status = 'Cancelled' WHERE Id = @OrderId;",
                new { OrderId = order.Id },
                transaction,
                cancellationToken: cancellationToken));

            var restockedProducts = await RestockOrderItemsDeterministicallyAsync(
                connection, transaction, [order.Id], cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            foreach (var product in restockedProducts)
            {
                await _productCache.RemoveByBarcodeAsync(product.StoreId, product.Barcode, CancellationToken.None);
            }

            return new PaymentTransitionResult(true, false, false, order.Id, OrderStatuses.Cancelled);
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
        var sql = $"""
            SELECT {OrderSelectColumns}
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
                "Failed to roll back transaction after error: {OriginalError}",
                originalException.Message);
        }
    }

    private sealed class LockedProductRow
    {
        public Guid Id { get; set; }
        public Guid StoreId { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int StockQuantity { get; set; }
        public bool IsActive { get; set; }
    }

    private sealed class RestockedProductRow
    {
        public Guid StoreId { get; set; }
        public string Barcode { get; set; } = string.Empty;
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
        public string? PaymentProvider { get; set; }
        public string? ProviderPaymentId { get; set; }
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    private sealed class LockedOrderPaymentRow
    {
        public Guid Id { get; set; }
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    private sealed class LockedOrderExitRow
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTimeOffset? ExitedAt { get; set; }
        public decimal TotalAmount { get; set; }
        public int ItemCount { get; set; }
    }
}