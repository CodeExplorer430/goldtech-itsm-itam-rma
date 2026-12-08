using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Goldtech.Api;

public static class StagingProxy
{
    public static ForwardedHeadersOptions CreateOptions(IConfiguration configuration)
    {
        var address = configuration["StagingProxy:Address"];
        var host = configuration["StagingProxy:Host"];
        if (!IPAddress.TryParse(address, out var proxy) || string.IsNullOrWhiteSpace(host) ||
            host.Contains('*') || !Uri.TryCreate($"https://{host}", UriKind.Absolute, out var uri) ||
            uri.Authority != host || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new InvalidOperationException("Configure an exact staging proxy IP address and canonical host.");
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            ForwardLimit = 1
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Add(proxy);
        options.AllowedHosts.Add(uri.Host);
        // Keep the gateway peer for conservative rate limiting; unverified visitor IPs are never trusted.
        return options;
    }
}
