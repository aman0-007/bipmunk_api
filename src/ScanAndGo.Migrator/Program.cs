using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Data;
using ScanAndGo.Infrastructure.Security;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: dotnet run -- <command>");
    Console.Error.WriteLine("Commands available: 'up', 'down', 'seed'");
    return 1;
}

var command = args[0].Trim().ToLowerInvariant();
if (command is not ("up" or "down" or "seed"))
{
    Console.Error.WriteLine($"Unknown command: '{command}'. Available commands: 'up', 'down', 'seed'.");
    return 1;
}

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? "Production";

var apiProjectPath = ResolveOptionalApiConfigPath();
var configBuilder = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory);

if (apiProjectPath is not null)
{
    configBuilder.AddJsonFile(Path.Combine(apiProjectPath, "appsettings.json"), optional: true, reloadOnChange: false);
}

configBuilder.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);

if (apiProjectPath is not null)
{
    configBuilder.AddJsonFile(Path.Combine(apiProjectPath, $"appsettings.{environment}.json"), optional: true, reloadOnChange: false);
}

configBuilder.AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false);

if (Directory.Exists("/run/secrets"))
{
    var secretValues = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    foreach (var file in Directory.EnumerateFiles("/run/secrets"))
    {
        var key = Path.GetFileName(file).Replace("__", ":", StringComparison.Ordinal);
        secretValues[key] = File.ReadAllText(file);
    }

    if (secretValues.Count > 0)
    {
        configBuilder.AddInMemoryCollection(secretValues);
    }
}

configBuilder.AddEnvironmentVariables();
var configuration = configBuilder.Build();

var services = new ServiceCollection();
services.AddSingleton<IConfiguration>(configuration);
services.AddLogging(configure => configure.AddConsole());
services.AddSingleton<DbConnectionFactory>();
services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
services.AddTransient<DatabaseMigration>();
services.AddTransient<DatabaseSeeder>();

await using var serviceProvider = services.BuildServiceProvider();
var logger = serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ScanAndGo.Migrator");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cts.Cancel();
};

try
{
    switch (command)
    {
        case "up":
        case "down":
            var migrator = serviceProvider.GetRequiredService<DatabaseMigration>();
            await migrator.RunAsync(command, cts.Token);
            break;

        case "seed":
            var seeder = serviceProvider.GetRequiredService<DatabaseSeeder>();
            await seeder.RunAsync(cts.Token);
            break;
    }

    return 0;
}
catch (Exception ex)
{
    logger.LogError(ex, "Migrator command '{Command}' failed.", command);
    return 1;
}

static string? ResolveOptionalApiConfigPath()
{
    var candidates = new[]
    {
        Path.Combine(Directory.GetCurrentDirectory(), "src", "ScanAndGo.API"),
        Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "ScanAndGo.API"))
    };

    return candidates.FirstOrDefault(path => File.Exists(Path.Combine(path, "appsettings.json")));
}
