using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.Caching;
using ScanAndGo.Infrastructure.Data;
using ScanAndGo.Infrastructure.Observability;
using ScanAndGo.Infrastructure.Pricing;
using ScanAndGo.Infrastructure.Repositories;
using ScanAndGo.Infrastructure.Security;

namespace ScanAndGo.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();

        var redisConnection = configuration["Redis:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(redisConnection))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnection;
                options.InstanceName = "scanandgo:";
            });
            services.AddSingleton<IProductCache, RedisProductCache>();
        }
        else
        {
            services.AddSingleton<IProductCache, MemoryProductCache>();
        }

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PaymentOptions>()
            .Bind(configuration.GetSection(PaymentOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ExitPassOptions>()
            .Bind(configuration.GetSection(ExitPassOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PricingOptions>()
            .Bind(configuration.GetSection(PricingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<DbConnectionFactory>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IPaymentWebhookVerifier, HmacPaymentWebhookVerifier>();
        services.AddSingleton<IExitPassTokenService, HmacExitPassTokenService>();
        services.AddSingleton<IPricingPolicy, ConfiguredPricingPolicy>();
        services.AddSingleton<IAppMetrics, ScanAndGoMetrics>();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();

        services.AddTransient<DatabaseMigration>();
        services.AddTransient<DatabaseSeeder>();

        return services;
    }
}
