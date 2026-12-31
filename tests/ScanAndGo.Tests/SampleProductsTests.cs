using ScanAndGo.Infrastructure.Data.Seed;

namespace ScanAndGo.Tests;

public class SampleProductsTests
{
    [Fact]
    public void Load_ReturnsProductsThatCanBeScannedAndSold()
    {
        var products = SampleProducts.Load();

        Assert.True(products.Count > 200);
        Assert.Equal(products.Count, products.Select(p => p.Barcode).Distinct().Count());
        Assert.All(products, p =>
        {
            Assert.Matches("^([0-9]{8}|[0-9]{13})$", p.Barcode);
            Assert.True(HasValidCheckDigit(p.Barcode), $"{p.Barcode} ({p.Name}) would not scan.");
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.InRange(p.Price, 1, 10_000);
            Assert.True(p.StockQuantity > 0);
        });
    }

    private static bool HasValidCheckDigit(string barcode) =>
        barcode.Reverse().Select((digit, index) => (digit - '0') * (index % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;
}
