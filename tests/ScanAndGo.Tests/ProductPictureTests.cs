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
}
