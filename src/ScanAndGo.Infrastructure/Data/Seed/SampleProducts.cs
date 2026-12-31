using System.Globalization;

namespace ScanAndGo.Infrastructure.Data.Seed;

public sealed record SampleProduct(string Barcode, string Category, decimal Price, int StockQuantity, string Name);

/// <summary>
/// Goods of an Indian grocery store, for a new database. Packaged goods have the barcode printed on the real pack
/// (from Open Food Facts), loose goods have a store's own number starting with 2. Prices are rough guesses in rupees.
/// </summary>
public static class SampleProducts
{
    public static IReadOnlyList<SampleProduct> Load()
    {
        using var stream = typeof(SampleProducts).Assembly.GetManifestResourceStream("products.csv")
            ?? throw new InvalidOperationException("products.csv is missing from the build.");
        using var reader = new StreamReader(stream);

        var products = new List<SampleProduct>();
        reader.ReadLine(); // Column names
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            var parts = line.Split(',', 5);
            products.Add(new SampleProduct(
                parts[0],
                parts[1],
                decimal.Parse(parts[2], CultureInfo.InvariantCulture),
                int.Parse(parts[3], CultureInfo.InvariantCulture),
                parts[4]));
        }

        return products;
    }
}
