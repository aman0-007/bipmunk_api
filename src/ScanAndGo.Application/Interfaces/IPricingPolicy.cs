namespace ScanAndGo.Application.Interfaces;

public sealed record OrderPricing(decimal TaxRate);

public interface IPricingPolicy
{
    OrderPricing GetPricing(Guid storeId);
}
