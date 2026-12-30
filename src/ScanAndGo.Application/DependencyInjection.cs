using Microsoft.Extensions.DependencyInjection;
using ScanAndGo.Application.Interfaces.Services;
using ScanAndGo.Application.Services;

namespace ScanAndGo.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IPaymentService, PaymentService>();
        return services;
    }
}
