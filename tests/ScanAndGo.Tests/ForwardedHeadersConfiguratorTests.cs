using System.Net;
using Microsoft.Extensions.Configuration;
using ScanAndGo.API.Middleware;

namespace ScanAndGo.Tests;

public sealed class ForwardedHeadersConfiguratorTests
{
    [Fact]
    public void BuildOptions_ParsesValidProxiesAndCidrNetworks()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:ForwardLimit"] = "2",
                ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.5",
                ["ForwardedHeaders:KnownNetworks:0"] = "172.28.0.0/16"
            })
            .Build();

        var options = ForwardedHeadersConfigurator.BuildOptions(config);

        Assert.Equal(2, options.ForwardLimit);
        Assert.Contains(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
        Assert.Contains(System.Net.IPNetwork.Parse("172.28.0.0/16"), options.KnownIPNetworks);
    }

    [Fact]
    public void BuildOptions_InvalidCidr_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownNetworks:0"] = "not-a-cidr"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => ForwardedHeadersConfigurator.BuildOptions(config));
    }
}
