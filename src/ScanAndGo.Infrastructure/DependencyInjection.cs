using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Caching;
using ScanAndGo.Infrastructure.Data;
using ScanAndGo.Infrastructure.Repositories;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PaymentOptions>()
            .Bind(configuration.GetSection(PaymentOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<DbConnectionFactory>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IPaymentWebhookVerifier, HmacPaymentWebhookVerifier>();
        services.AddSingleton<IProductCache, MemoryProductCache>();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();

        services.AddTransient<DatabaseMigration>();
        services.AddTransient<DatabaseSeeder>();

        return services;
    }
}
