using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using ScanAndGo.Application.Interfaces;

namespace ScanAndGo.Infrastructure.Pricing;

public sealed class PricingOptions
{
    public const string SectionName = "Pricing";

    [Range(0.0, 0.50, ErrorMessage = "Pricing:TaxRate must be between 0.0 and 0.50.")]
    public decimal TaxRate { get; set; } = 0.0m;
}

public sealed class ConfiguredPricingPolicy : IPricingPolicy
{
    private readonly PricingOptions _options;

    public ConfiguredPricingPolicy(IOptions<PricingOptions> options)
    {
        _options = options.Value;
    }

    public OrderPricing GetPricing(Guid storeId) => new(_options.TaxRate);
}
