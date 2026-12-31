using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MimeKit;
using ScanAndGo.Application.Interfaces;
using ScanAndGo.Infrastructure.BackgroundJobs;
using ScanAndGo.Infrastructure.Caching;
using ScanAndGo.Infrastructure.Data;
using ScanAndGo.Infrastructure.Notifications;
using ScanAndGo.Infrastructure.Observability;
using ScanAndGo.Infrastructure.Payments;
using ScanAndGo.Infrastructure.Pricing;
using ScanAndGo.Infrastructure.RateLimiting;
using ScanAndGo.Infrastructure.Repositories;
using ScanAndGo.Infrastructure.Security;
using StackExchange.Redis;

namespace ScanAndGo.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();

        var redisConnection = configuration["Redis:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(redisConnection))
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                var configOptions = ConfigurationOptions.Parse(redisConnection);
                configOptions.AbortOnConnectFail = false;
                configOptions.ConnectTimeout = 1000;
                configOptions.SyncTimeout = 500;
                configOptions.AsyncTimeout = 500;
                return ConnectionMultiplexer.Connect(configOptions);
            });
            services.AddStackExchangeRedisCache(_ => { });
            services.AddOptions<Microsoft.Extensions.Caching.StackExchangeRedis.RedisCacheOptions>()
                .Configure<IConnectionMultiplexer>((options, multiplexer) =>
                {
                    options.InstanceName = "scanandgo:";
                    options.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer);
                });
            services.AddSingleton<IProductCache, RedisProductCache>();
            services.AddSingleton<ISessionRevocationStore, RedisSessionRevocationStore>();
            services.AddSingleton<IRedisRateLimitStore, RedisRateLimitStore>();
        }
        else
        {
            services.AddSingleton<IProductCache, MemoryProductCache>();
            services.AddSingleton<ISessionRevocationStore, MemorySessionRevocationStore>();
        }

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PaymentOptions>()
            .Bind(configuration.GetSection(PaymentOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                o => string.IsNullOrEmpty(o.WebhookSecret) || System.Text.Encoding.UTF8.GetByteCount(o.WebhookSecret) >= 32,
                "Payment:WebhookSecret must be at least 32 UTF-8 bytes when configured.")
            .ValidateOnStart();

        services.AddOptions<ExitPassOptions>()
            .Bind(configuration.GetSection(ExitPassOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                o => string.IsNullOrEmpty(o.Secret) || System.Text.Encoding.UTF8.GetByteCount(o.Secret) >= 32,
                "ExitPass:Secret must be at least 32 UTF-8 bytes when configured.")
            .ValidateOnStart();

        services.AddOptions<PricingOptions>()
            .Bind(configuration.GetSection(PricingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<OrderExpiryOptions>()
            .Bind(configuration.GetSection(OrderExpiryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DataRetentionOptions>()
            .Bind(configuration.GetSection(DataRetentionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                o => !o.IsConfigured || MailboxAddress.TryParse(o.FromAddress, out _),
                "Email:FromAddress must be an email address when Email:Host is set.")
            .Validate(o => o.HasValidWebsiteUrl, "Email:WebsiteUrl must start with https:// or http://.")
            .ValidateOnStart();

        services.AddSingleton<IPaymentSettings>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<PaymentOptions>>().Value;
            return new PaymentSettingsAdapter(opts);
        });

        services.AddSingleton<DbConnectionFactory>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IPaymentGatewayClient, DummyPaymentGatewayClient>();
        services.AddSingleton<IPaymentWebhookVerifier, HmacPaymentWebhookVerifier>();
        services.AddSingleton<IExitPassTokenService, HmacExitPassTokenService>();
        services.AddSingleton<ISoundPassKeyService, NoctuleSoundPassKeyService>();
        services.AddSingleton<IPricingPolicy, ConfiguredPricingPolicy>();
        if (string.IsNullOrWhiteSpace(configuration[$"{EmailOptions.SectionName}:{nameof(EmailOptions.Host)}"]))
        {
            services.AddSingleton<IEmailSender, LoggingEmailSender>();
        }
        else
        {
            services.AddSingleton<SmtpEmailSender>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<SmtpEmailSender>());
            services.AddHostedService(sp => sp.GetRequiredService<SmtpEmailSender>());
        }

        services.AddSingleton<IAppMetrics, ScanAndGoMetrics>();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();

        services.AddHostedService<ExpiredOrderCleanupService>();
        services.AddHostedService<DataRetentionService>();

        services.AddTransient<DatabaseMigration>();
        services.AddTransient<DatabaseSeeder>();

        return services;
    }

    private sealed class PaymentSettingsAdapter(PaymentOptions options) : IPaymentSettings
    {
        public string WebhookSecret => options.WebhookSecret;
        public bool EnableDummySimulator => options.EnableDummySimulator;
    }
}
