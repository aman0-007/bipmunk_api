using System.Text;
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
            SELECT Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt
            FROM Products
            WHERE Id = @Id;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<Product?> GetByBarcodeAsync(
        Guid storeId,
        string barcode,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt
            FROM Products
            WHERE StoreId = @StoreId
              AND Barcode = @Barcode
              AND (@IncludeInactive = TRUE OR IsActive = TRUE);
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(
                sql,
                new { StoreId = storeId, Barcode = barcode, IncludeInactive = includeInactive },
                cancellationToken: cancellationToken));
    }

    public async Task<PagedResult<Product>> GetPagedAsync(
        ProductFilter filter,
        CancellationToken cancellationToken = default)
    {
        var conditions = new List<string>();
        var parameters = new DynamicParameters();

        if (!filter.IncludeInactive)
        {
            conditions.Add("IsActive = TRUE");
        }

        if (filter.StoreId is not null && filter.StoreId != Guid.Empty)
        {
            conditions.Add("StoreId = @StoreId");
            parameters.Add("StoreId", filter.StoreId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            conditions.Add("LOWER(Category) = LOWER(@Category)");
            parameters.Add("Category", filter.Category);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            conditions.Add("(Name ILIKE @SearchPattern OR Barcode ILIKE @SearchPattern OR Category ILIKE @SearchPattern)");
            parameters.Add("SearchPattern", $"%{EscapeLikePattern(filter.Search)}%");
        }

        var whereClause = conditions.Count > 0 ? $" WHERE {string.Join(" AND ", conditions)}" : string.Empty;
        var countSql = $"SELECT COUNT(*) FROM Products{whereClause};";
        var itemsSql = $"""
            SELECT Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt
            FROM Products{whereClause}
            ORDER BY Name ASC, Id ASC
            LIMIT @Limit OFFSET @Offset;
            """;

        var offset = (long)(filter.Page - 1) * filter.PageSize;
        parameters.Add("Limit", filter.PageSize);
        parameters.Add("Offset", offset);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken));

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<Product>([], filter.Page, filter.PageSize, totalCount);
        }

        var items = (await connection.QueryAsync<Product>(
            new CommandDefinition(itemsSql, parameters, cancellationToken: cancellationToken))).ToList();

        return new PagedResult<Product>(items, filter.Page, filter.PageSize, totalCount);
    }

    public async Task<Guid> CreateAsync(Product product, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO Products (StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive)
            VALUES (@StoreId, @Barcode, @Name, @Category, @Price, @StockQuantity, @IsActive)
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
            throw new ConflictException("A product with this barcode already exists in this store.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new ValidationException("Specified store does not exist.");
        }
    }

    public async Task<Product?> UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Products
            SET Name = @Name,
                Category = @Category,
                Price = @Price,
                IsActive = @IsActive,
                UpdatedAt = NOW()
            WHERE Id = @Id
            RETURNING Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, product, cancellationToken: cancellationToken));
    }

    public async Task<Product?> SoftDeleteAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Products
            SET IsActive = FALSE,
                UpdatedAt = NOW()
            WHERE Id = @Id
              AND IsActive = TRUE
            RETURNING Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { Id = productId }, cancellationToken: cancellationToken));
    }

    public async Task<Product?> AdjustStockAtomicAsync(
        Guid productId,
        int delta,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Products
            SET StockQuantity = StockQuantity + @Delta,
                UpdatedAt = NOW()
            WHERE Id = @Id
              AND StockQuantity::bigint + @Delta BETWEEN 0 AND 2147483647
            RETURNING Id, StoreId, Barcode, Name, Category, Price, StockQuantity, IsActive, CreatedAt, UpdatedAt;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(
                sql,
                new { Id = productId, Delta = delta },
                cancellationToken: cancellationToken));
    }

    private static string EscapeLikePattern(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch is '\\' or '%' or '_')
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }
}