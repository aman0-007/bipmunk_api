using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Constants;

namespace ScanAndGo.Infrastructure.Data;

public sealed class DatabaseSeeder
{
    private readonly DbConnectionFactory _connectionFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(
        DbConnectionFactory connectionFactory,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        ILogger<DatabaseSeeder> logger)
    {
        _connectionFactory = connectionFactory;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var environment = _configuration["DOTNET_ENVIRONMENT"]
            ?? _configuration["ASPNETCORE_ENVIRONMENT"]
            ?? "Production";

        var adminPassword = _configuration["Seed:AdminPassword"];
        var shopperPassword = _configuration["Seed:ShopperPassword"];

        if (string.Equals(environment, "Production", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(adminPassword) || string.IsNullOrWhiteSpace(shopperPassword)))
        {
            throw new InvalidOperationException(
                "Refusing to seed default credentials in Production. Set Seed:AdminPassword and Seed:ShopperPassword via environment variables or secret storage.");
        }

        if (string.IsNullOrWhiteSpace(adminPassword) || string.IsNullOrWhiteSpace(shopperPassword))
        {
            _logger.LogWarning(
                "Seed:AdminPassword or Seed:ShopperPassword not configured. Skipping user seeding in {Environment}. " +
                "Provide them via environment variables or user secrets to seed sample accounts.",
                environment);
        }

        if (!string.IsNullOrWhiteSpace(adminPassword) && !string.IsNullOrWhiteSpace(shopperPassword))
        {
            ValidateSeedPassword(adminPassword, "Seed:AdminPassword");
            ValidateSeedPassword(shopperPassword, "Seed:ShopperPassword");
        }

        _logger.LogInformation("Seeding database...");
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            if (!string.IsNullOrWhiteSpace(adminPassword) && !string.IsNullOrWhiteSpace(shopperPassword))
            {
                const string insertUserSql = """
                    INSERT INTO Users (Email, PasswordHash, Role)
                    VALUES (@Email, @PasswordHash, @Role)
                    ON CONFLICT DO NOTHING;
                    """;

                var adminEmail = (_configuration["Seed:AdminEmail"] ?? "admin@scanandgo.com").Trim().ToLowerInvariant();
                var shopperEmail = (_configuration["Seed:ShopperEmail"] ?? "shopper@scanandgo.com").Trim().ToLowerInvariant();
                if (string.Equals(adminEmail, shopperEmail, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Seed:AdminEmail and Seed:ShopperEmail must be distinct email addresses.");
                }

                var users = new[]
                {
                    new { Email = adminEmail, PasswordHash = await _passwordHasher.HashAsync(adminPassword, cancellationToken), Role = Roles.Admin },
                    new { Email = shopperEmail, PasswordHash = await _passwordHasher.HashAsync(shopperPassword, cancellationToken), Role = Roles.Shopper }
                };

                var insertedUsers = await connection.ExecuteAsync(new CommandDefinition(
                    insertUserSql, users, transaction, cancellationToken: cancellationToken));
                if (insertedUsers < users.Length)
                {
                    _logger.LogInformation(
                        "Inserted {Inserted}/{Expected} seed users (remaining already existed or conflicted).",
                        insertedUsers, users.Length);
                }
            }

            const string insertProductSql = """
                INSERT INTO Products (Barcode, Name, Price, StockQuantity)
                VALUES (@Barcode, @Name, @Price, @StockQuantity)
                ON CONFLICT (StoreId, Barcode) DO NOTHING;
                """;

            var products = new[]
            {
                new { Barcode = "123456789012", Name = "Organic Fuji Apples (1kg)", Price = 4.99m, StockQuantity = 150 },
                new { Barcode = "987654321098", Name = "Whole Milk 1 Gallon", Price = 3.49m, StockQuantity = 85 },
                new { Barcode = "456789123456", Name = "Artisan Whole Wheat Bread", Price = 5.99m, StockQuantity = 40 },
                new { Barcode = "112233445566", Name = "Free-Range Large Eggs (12pk)", Price = 6.49m, StockQuantity = 120 },
                new { Barcode = "665544332211", Name = "Colombian Roast Coffee Beans", Price = 14.99m, StockQuantity = 60 },
                new { Barcode = "998877665544", Name = "Sharp Cheddar Cheese Block", Price = 7.25m, StockQuantity = 90 },
                new { Barcode = "445566778899", Name = "Sparkling Mineral Water (6pk)", Price = 4.50m, StockQuantity = 200 },
                new { Barcode = "334455667788", Name = "Himalayan Pink Salt", Price = 3.99m, StockQuantity = 45 }
            };

            await connection.ExecuteAsync(new CommandDefinition(
                insertProductSql, products, transaction, cancellationToken: cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            _logger.LogInformation("Database seeding completed successfully.");
        }
        catch (Exception ex)
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception rollbackEx)
            {
                _logger.LogError(rollbackEx, "Failed to roll back seed transaction after error: {OriginalError}", ex.Message);
            }

            throw;
        }
    }

    private static void ValidateSeedPassword(string password, string settingName)
    {
        if (password.Length < 8)
        {
            throw new InvalidOperationException($"{settingName} must be at least 8 characters long.");
        }

        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72)
        {
            throw new InvalidOperationException($"{settingName} must not exceed 72 UTF-8 bytes.");
        }
    }
}