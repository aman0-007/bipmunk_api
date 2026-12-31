using System.Xml.Linq;
using ScanAndGo.Application.Pictures;

namespace ScanAndGo.Tests;

public sealed class ProductPictureTests
{
    [Fact]
    public void Draw_MakesADifferentPictureForEachPack()
    {
        var milk = ProductPicture.Draw("Amul Taaza Milk 500 ml", "Dairy");
        var butter = ProductPicture.Draw("Amul Butter 100 g", "Dairy");

        Assert.Equal("svg", XDocument.Parse(milk).Root!.Name.LocalName);
        Assert.NotEqual(milk, butter);
        Assert.Equal(milk, ProductPicture.Draw(" Amul Taaza Milk 500 ml ", "dairy"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("<script>alert(1)</script>", "\"><script>")]
    [InlineData("नमक", "Salt and masala")]
    [InlineData("Nescafé Classic 100 g", "Tea and coffee")]
    [InlineData("Basmati rice", "Rice and grains")]
    [InlineData("Something new", "Fruit and vegetables")]
    public void Draw_IsAlwaysAValidPictureWithoutText(string name, string category)
    {
        var svg = ProductPicture.Draw(name, category);

        string[] shapes = ["svg", "g", "path", "rect", "ellipse", "defs", "use", "clipPath"];
        Assert.All(XDocument.Parse(svg).Descendants(), element => Assert.Contains(element.Name.LocalName, shapes));
        Assert.DoesNotContain("NaN", svg);
        Assert.DoesNotContain("alert", svg);
    }

    [Theory]
    [InlineData("Neem Soap 100 g", "Soap")]
    [InlineData("Neem Soap 100 g", "Soaps and shampoos")]
    [InlineData("Neem Soap 100 g", "General")]
    [InlineData("Neem Soap 100 g", "")]
    [InlineData("Neem Soap 100 g", "Biscuits")]
    public void Draw_KnowsASoapInAnyCategory(string name, string category) =>
        Assert.Equal(ProductPicture.Draw(name, "Personal care"), ProductPicture.Draw(name, category));

    [Fact]
    public void Draw_KnowsWhatItIsFromTheNameOrTheCategory()
    {
        // The same colours and the same first word, so only the shape can differ.
        Assert.Equal(ProductPicture.Draw("Lux Soap", "Personal care"), ProductPicture.Draw("Lux Rose 100 g", "Personal care"));
        Assert.Equal(ProductPicture.Draw("Lux Soap", "Personal care"), ProductPicture.Draw("Lux", "Soap"));
        Assert.Equal(
            ProductPicture.Draw("Britannia Marie", "Biscuits"),
            ProductPicture.Draw("Britannia Marie", "Biscuits and cookies"));
        Assert.Equal(
            ProductPicture.Draw("Amul Milk", "Dairy"),
            ProductPicture.Draw("Amul Milk", "Groceries"));
    }
}
