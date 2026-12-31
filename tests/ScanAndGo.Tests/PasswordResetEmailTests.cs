using ScanAndGo.Infrastructure.Notifications;

namespace ScanAndGo.Tests;

public sealed class PasswordResetEmailTests
{
    private static EmailOptions Options(string websiteUrl = "") => new()
    {
        Host = "smtp.example.com",
        FromAddress = "hello@example.com",
        WebsiteUrl = websiteUrl
    };

    [Fact]
    public void Create_WithWebsite_HoldsLinkAndCode()
    {
        var message = PasswordResetEmail.Create(Options("https://shop.example.com/"), "a@example.com", "abc-DEF_123", 30);

        const string link = "https://shop.example.com/reset-password#token=abc-DEF_123";
        Assert.Equal("a@example.com", message.To.Mailboxes.Single().Address);
        Assert.Contains(link, message.TextBody);
        Assert.Contains($"href=\"{link}\"", message.HtmlBody);
        Assert.Contains("\nabc-DEF_123", message.TextBody!.ReplaceLineEndings("\n"));
        Assert.Contains("30 minutes", message.TextBody);
    }

    [Fact]
    public void Create_WithoutWebsite_HoldsOnlyTheCode()
    {
        var message = PasswordResetEmail.Create(Options(), "a@example.com", "abc", 30);

        Assert.DoesNotContain("href", message.HtmlBody);
        Assert.Contains("Paste this code in the app:\nabc", message.TextBody!.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("https://shop.example.com", true)]
    [InlineData("shop.example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    public void WebsiteUrl_MustBeAWebAddress(string url, bool isValid) =>
        Assert.Equal(isValid, Options(url).HasValidWebsiteUrl);
}
