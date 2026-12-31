using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Application.Security;
using ScanAndGo.Domain.Constants;
using ScanAndGo.Domain.Entities;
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
    public async Task EndToEnd_MigrationsAuthPaymentsExpiryExitPassAndAudit_WorksAgainstPostgres()
    {
        var connStr = GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
        {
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
        var refreshRepo = new RefreshTokenRepository(factory);
        var resetRepo = new PasswordResetTokenRepository(factory);
        var productRepo = new ProductRepository(factory);
        var auditRepo = new AuditLogRepository(factory);
        var cache = new MemoryProductCache(new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        var orderRepo = new OrderRepository(factory, cache, NullLogger<OrderRepository>.Instance);
        using var hasher = new BcryptPasswordHasher();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userId = await userRepo.TryCreateAsync(new User
        {
            Email = $"it_{suffix}@example.com",
            PasswordHash = hasher.Hash("StrongPassword123!"),
            Role = Roles.Shopper
        });
        Assert.NotNull(userId);

        // Refresh token rotation + reuse detection
        var familyId = Guid.NewGuid();
        var rt1 = OpaqueTokenHelper.ComputeSha256Hex($"rt1-{suffix}");
        var rt2 = OpaqueTokenHelper.ComputeSha256Hex($"rt2-{suffix}");
        var rt3 = OpaqueTokenHelper.ComputeSha256Hex($"rt3-{suffix}");
        Assert.True(await refreshRepo.TryCreateAsync(new RefreshToken { UserId = userId.Value, TokenHash = rt1, FamilyId = familyId, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) }, expectedTokenVersion: 1));
        var rotOk = await refreshRepo.RotateAsync(rt1, rt2, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow);
        Assert.True(rotOk.Found && !rotOk.ReuseDetected && !rotOk.Expired);
        var rotReuse = await refreshRepo.RotateAsync(rt1, rt3, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow);
        Assert.True(rotReuse.ReuseDetected);

        // Password reset single-use & TokenVersion bump
        var resetHash = OpaqueTokenHelper.ComputeSha256Hex($"reset-{suffix}");
        await resetRepo.CreateAsync(userId.Value, resetHash, DateTimeOffset.UtcNow.AddMinutes(30));
        var resetOk = await resetRepo.ConsumeAndResetPasswordAsync(resetHash, hasher.Hash("NewPassword123!"), DateTimeOffset.UtcNow);
        Assert.True(resetOk.Succeeded);
        Assert.True(resetOk.NewTokenVersion >= 2);
        var resetReplay = await resetRepo.ConsumeAndResetPasswordAsync(resetHash, hasher.Hash("OtherPassword123!"), DateTimeOffset.UtcNow);
        Assert.False(resetReplay.Succeeded);

        var prodId = await productRepo.CreateAsync(new Product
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

        // Checkout with 18% tax (2 * 10 = 20 subtotal, 3.60 tax, 23.60 total)
        var checkout = await orderRepo.ExecuteCheckoutAsync(
            userId.Value, DefaultStore.Id, [new OrderLineItem(prodId, 2)], 0.18m,
            OrderStatuses.Pending, $"idem-{suffix}", DateTimeOffset.UtcNow);
        Assert.Equal(23.60m, checkout.Order.TotalAmount);

        // Payment intent + webhook EventId deduplication
        var intent = await orderRepo.AssignOrGetPaymentReferenceAsync(
            checkout.Order.Id, userId.Value, isAdmin: false, $"pay_{suffix}", "razorpay", $"order_rzp_{suffix}", "USD");
        Assert.NotNull(intent);
        var evtId = $"evt_{suffix}";
        var paid1 = await orderRepo.CompleteOrderPaymentAsync(intent!.PaymentReference, 23.60m, DateTimeOffset.UtcNow, evtId, "razorpay", $"order_rzp_{suffix}");
        Assert.False(paid1.AlreadyProcessed);
        Assert.Equal(OrderStatuses.Completed, paid1.OrderStatus);
        var paid2 = await orderRepo.CompleteOrderPaymentAsync(intent.PaymentReference, 23.60m, DateTimeOffset.UtcNow, evtId, "razorpay", $"order_rzp_{suffix}");
        Assert.True(paid2.AlreadyProcessed);

        // Single-use exit pass
        var exit1 = await orderRepo.MarkOrderExitedAsync(checkout.Order.Id, userId.Value, DateTimeOffset.UtcNow);
        Assert.False(exit1.AlreadyExited);
        var exit2 = await orderRepo.MarkOrderExitedAsync(checkout.Order.Id, userId.Value, DateTimeOffset.UtcNow);
        Assert.True(exit2.AlreadyExited);

        // Refund with restock (stock 8 -> 10)
        var refunded = await orderRepo.MarkOrderRefundedAsync(checkout.Order.Id, $"rfnd_{suffix}", restock: true, DateTimeOffset.UtcNow);
        Assert.Equal(OrderStatuses.Refunded, refunded.OrderStatus);
        Assert.Equal(10, (await productRepo.GetByIdAsync(prodId))!.StockQuantity);

        // Abandoned order expiry (order created 30m ago, cutoff 15m ago -> cancelled & restocked 7 -> 10)
        var stale = await orderRepo.ExecuteCheckoutAsync(
            userId.Value, DefaultStore.Id, [new OrderLineItem(prodId, 3)], 0m,
            OrderStatuses.Pending, $"stale-{suffix}", DateTimeOffset.UtcNow.AddMinutes(-30));
        Assert.Equal(7, (await productRepo.GetByIdAsync(prodId))!.StockQuantity);
        var expired = await orderRepo.ExpireAbandonedOrdersAsync(DateTimeOffset.UtcNow.AddMinutes(-15), 50);
        Assert.Contains(stale.Order.Id, expired.ExpiredOrderIds);
        Assert.Equal(10, (await productRepo.GetByIdAsync(prodId))!.StockQuantity);

        // Soft delete hides product from search & checkout
        Assert.NotNull(await productRepo.SoftDeleteAsync(prodId));
        Assert.Empty((await productRepo.GetPagedAsync(new ProductFilter(Search: suffix))).Items);
        await Assert.ThrowsAsync<NotFoundException>(() => orderRepo.ExecuteCheckoutAsync(
            userId.Value, DefaultStore.Id, [new OrderLineItem(prodId, 1)], 0m, OrderStatuses.Pending, null, DateTimeOffset.UtcNow));

        // Append-only audit log
        await auditRepo.AppendAsync(new AuditLogEntry(userId, "it.verified", "Order", checkout.Order.Id.ToString(), new { ok = true }, $"corr-{suffix}"));
        Assert.NotEmpty((await auditRepo.GetPagedAsync(1, 10, "it.verified")).Items);

        // GDPR anonymization preserves order history & revokes tokens
        Assert.NotNull(await userRepo.AnonymizeAsync(userId.Value, $"deleted_{userId.Value:N}@anonymized.local", hasher.Hash("unused-secret-123!"), DateTimeOffset.UtcNow));
        Assert.NotNull(await orderRepo.GetByIdAsync(checkout.Order.Id, userId.Value, isAdmin: true));
    }

    [Fact]
    public async Task SessionRevocation_RacingRefreshOrLogin_LeavesNoActiveRefreshToken()
    {
        var connStr = GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
        {
            return;
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connStr })
            .Build();
        await using var factory = new DbConnectionFactory(config);
        await new DatabaseMigration(factory, NullLogger<DatabaseMigration>.Instance).RunAsync("up");
        var userRepo = new UserRepository(factory);
        var refreshRepo = new RefreshTokenRepository(factory);
        var expires = DateTimeOffset.UtcNow.AddDays(1);

        for (var i = 0; i < 100; i++)
        {
            var id = Guid.NewGuid().ToString("N");
            var userId = (await userRepo.TryCreateAsync(new User { Email = $"race_{id}@example.com", PasswordHash = "x" }))!.Value;
            Assert.True(await refreshRepo.TryCreateAsync(
                new RefreshToken { UserId = userId, TokenHash = $"old{id}", FamilyId = Guid.NewGuid(), ExpiresAt = expires }, 1));

            var refresh = Task.Run(() => refreshRepo.RotateAsync($"old{id}", $"new{id}", expires, DateTimeOffset.UtcNow));
            var login = Task.Run(() => refreshRepo.TryCreateAsync(
                new RefreshToken { UserId = userId, TokenHash = $"login{id}", FamilyId = Guid.NewGuid(), ExpiresAt = expires }, 1));
            var revoke = Task.Run(() => i % 2 == 0
                ? userRepo.RevokeAllSessionsAsync(userId, DateTimeOffset.UtcNow)
                : userRepo.UpdatePasswordAndRevokeSessionsAsync(userId, "y", DateTimeOffset.UtcNow));
            await Task.WhenAll(refresh, login, revoke);

            await using var connection = await factory.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM RefreshTokens WHERE UserId = @id AND RevokedAt IS NULL;";
            command.Parameters.AddWithValue("id", userId);
            Assert.Equal(0L, await command.ExecuteScalarAsync());
        }
    }
}
