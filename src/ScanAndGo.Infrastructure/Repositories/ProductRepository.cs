using Dapper;
using Npgsql;
using ScanAndGo.Application.DTOs;
using ScanAndGo.Application.Exceptions;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Domain.Entities;
using ScanAndGo.Infrastructure.Data;

namespace ScanAndGo.Infrastructure.Repositories;

public sealed class ProductRepository : IProductRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public ProductRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, Barcode, Name, Price, StockQuantity, CreatedAt
            FROM Products
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, Barcode, Name, Price, StockQuantity, CreatedAt
            FROM Products
            WHERE Barcode = @Barcode;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { Barcode = barcode }, cancellationToken: cancellationToken));
    }

    public async Task<PagedResult<Product>> GetPagedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        const string countSql = "SELECT COUNT(*) FROM Products;";
        const string itemsSql = """
            SELECT Id, Barcode, Name, Price, StockQuantity, CreatedAt
            FROM Products
            ORDER BY Name ASC, Id ASC
            LIMIT @Limit OFFSET @Offset;
            """;

        var offset = (page - 1) * pageSize;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, cancellationToken: cancellationToken));

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<Product>([], page, pageSize, totalCount);
        }

        var items = (await connection.QueryAsync<Product>(
            new CommandDefinition(
                itemsSql,
                new { Limit = pageSize, Offset = offset },
                cancellationToken: cancellationToken))).ToList();

        return new PagedResult<Product>(items, page, pageSize, totalCount);
    }

    public async Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO Products (Barcode, Name, Price, StockQuantity)
            VALUES (@Barcode, @Name, @Price, @StockQuantity)
            RETURNING Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        try
        {
            return await connection.ExecuteScalarAsync<Guid>(
                new CommandDefinition(sql, product, cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ConflictException("A product with this barcode already exists.");
        }
    }

    public async Task<Product?> AdjustStockAtomicAsync(
        Guid productId,
        int delta,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Products
            SET StockQuantity = StockQuantity + @Delta
            WHERE Id = @Id
              AND StockQuantity + @Delta >= 0
            RETURNING Id, Barcode, Name, Price, StockQuantity, CreatedAt;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(
                sql,
                new { Id = productId, Delta = delta },
                cancellationToken: cancellationToken));
    }
}