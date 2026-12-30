using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace ScanAndGo.API.Middleware;

public static class ForwardedHeadersConfigurator
{
    public static ForwardedHeadersOptions BuildOptions(IConfiguration configuration)
    {
        var forwardLimit = configuration.GetValue("ForwardedHeaders:ForwardLimit", 1);
        if (forwardLimit < 1)
        {
            throw new InvalidOperationException("ForwardedHeaders:ForwardLimit must be at least 1.");
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = forwardLimit
        };

        var knownProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        foreach (var proxy in knownProxies)
        {
            if (string.IsNullOrWhiteSpace(proxy))
            {
                continue;
            }

            if (!IPAddress.TryParse(proxy.Trim(), out var ipAddress))
            {
                throw new InvalidOperationException(
                    $"Invalid IP address '{proxy}' in ForwardedHeaders:KnownProxies.");
            }

            options.KnownProxies.Add(ipAddress);
        }

        var knownNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
        foreach (var network in knownNetworks)
        {
            if (string.IsNullOrWhiteSpace(network))
            {
                continue;
            }

            if (!System.Net.IPNetwork.TryParse(network.Trim(), out var ipNetwork))
            {
                throw new InvalidOperationException(
                    $"Invalid CIDR network '{network}' in ForwardedHeaders:KnownNetworks.");
            }

            options.KnownIPNetworks.Add(ipNetwork);
        }

        return options;
    }
}
