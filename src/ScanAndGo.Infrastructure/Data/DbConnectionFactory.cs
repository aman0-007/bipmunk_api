using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ScanAndGo.Infrastructure.Data;

public sealed class DbConnectionFactory : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    public DbConnectionFactory(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is missing or empty in configuration.");
        }

        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public NpgsqlDataSource DataSource => _dataSource;

    public ValueTask<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
        => _dataSource.OpenConnectionAsync(cancellationToken);

    public ValueTask DisposeAsync()
        => _dataSource.DisposeAsync();
}
