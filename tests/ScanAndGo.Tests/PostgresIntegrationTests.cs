using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Services;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Infrastructure.Caching;
using ScanAndGo.Infrastructure.Data;
using ScanAndGo.Infrastructure.Repositories;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Tests;

public sealed class PostgresIntegrationTests
{
    private static string? GetConnectionString()
        => Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");

    [Fact]
    public async Task EndToEnd_MigrationsSearchTaxExitPassCancelAndAudit_WorksAgainstPostgres()
    {
        var connStr = GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
        {
            // Skipped locally when TEST_POSTGRES_CONNECTION is not set; runs in GitHub CI with Postgres 17.
            return;
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connStr
            })
            .Build();

        await using var factory = new DbConnectionFactory(config);
        var migrator = new DatabaseMigration(factory, NullLogger<DatabaseMigration>.Instance);
        await migrator.RunAsync("up");

        var userRepo = new UserRepository(factory);
        var productRepo = new ProductRepository(factory);
        var auditRepo = new AuditLogRepository(factory);
        var cache = new MemoryProductCache(new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        var orderRepo = new OrderRepository(factory, cache, NullLogger<OrderRepository>.Instance);
        using var hasher = new BcryptPasswordHasher();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userId = await userRepo.TryCreateAsync(new ScanAndGo.Domain.Entities.User
        {
            Email = $"it_{suffix}@example.com",
            PasswordHash = hasher.Hash("StrongPassword123!"),
            Role = Roles.Shopper
        });
        Assert.NotNull(userId);

        var prodId = await productRepo.CreateAsync(new ScanAndGo.Domain.Entities.Product
        {
            StoreId = DefaultStore.Id,
            Barcode = $"IT-{suffix}",
            Name = $"Integration Coffee {suffix}",
            Category = "Beverages",
            Price = 10.00m,
            StockQuantity = 10,
            IsActive = true
        });

        // Search + category filter
        var found = await productRepo.GetPagedAsync(new ProductFilter(Search: suffix, Category: "Beverages"));
        Assert.Single(found.Items);
        Assert.Equal(prodId, found.Items[0].Id);

        // Checkout with 18% tax (2 * 10 = 20 subtotal, 3.60 tax, 23.60 total)
        var checkout = await orderRepo.ExecuteCheckoutAsync(
            userId.Value,
            DefaultStore.Id,
            [new OrderLineItem(prodId, 2)],
            taxRate: 0.18m,
            OrderStatuses.Pending,
            idempotencyKey: $"idem-{suffix}",
            DateTimeOffset.UtcNow);

        Assert.True(checkout.Created);
        Assert.Equal(20.00m, checkout.Order.SubtotalAmount);
        Assert.Equal(3.60m, checkout.Order.TaxAmount);
        Assert.Equal(23.60m, checkout.Order.TotalAmount);

        // Payment intent + complete payment
        var intent = await orderRepo.AssignOrGetPaymentReferenceAsync(
            checkout.Order.Id, userId.Value, isAdmin: false, $"pay_{suffix}", "USD");
        Assert.NotNull(intent);
        var paid = await orderRepo.CompleteOrderPaymentAsync(intent!.PaymentReference, 23.60m, DateTimeOffset.UtcNow);
        Assert.Equal(OrderStatuses.Completed, paid.OrderStatus);

        // Single-use exit verification
        var exit1 = await orderRepo.MarkOrderExitedAsync(checkout.Order.Id, userId.Value, DateTimeOffset.UtcNow);
        Assert.False(exit1.AlreadyExited);
        Assert.Equal(2, exit1.ItemCount);
        var exit2 = await orderRepo.MarkOrderExitedAsync(checkout.Order.Id, userId.Value, DateTimeOffset.UtcNow);
        Assert.True(exit2.AlreadyExited);

        // Soft delete hides product from normal search & checkout
        var deleted = await productRepo.SoftDeleteAsync(prodId);
        Assert.NotNull(deleted);
        var afterDelete = await productRepo.GetPagedAsync(new ProductFilter(Search: suffix));
        Assert.Empty(afterDelete.Items);

        await Assert.ThrowsAsync<NotFoundException>(() => orderRepo.ExecuteCheckoutAsync(
            userId.Value, DefaultStore.Id, [new OrderLineItem(prodId, 1)], 0m, OrderStatuses.Pending, null, DateTimeOffset.UtcNow));

        // Append-only audit log
        await auditRepo.AppendAsync(new AuditLogEntry(userId, "it.verified", "Order", checkout.Order.Id.ToString(), new { ok = true }, $"corr-{suffix}"));
        var logs = await auditRepo.GetPagedAsync(1, 10, "it.verified");
        Assert.NotEmpty(logs.Items);

        // GDPR anonymization preserves order history
        var anonymized = await userRepo.AnonymizeAsync(userId.Value, $"deleted_{userId.Value:N}@anonymized.local", hasher.Hash("unused-secret-123!"));
        Assert.True(anonymized);
        var retainedOrder = await orderRepo.GetByIdAsync(checkout.Order.Id, userId.Value, isAdmin: true);
        Assert.NotNull(retainedOrder);
    }
}
