using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Goldtech.Api;

internal sealed class RenderIngress
{
    private readonly string _host;
    private readonly IPAddress _proxy;

    public RenderIngress(IConfiguration configuration)
    {
        var host = configuration["RenderIngress:Host"];
        if (Uri.CheckHostName(host) != UriHostNameType.Dns ||
            !IPAddress.TryParse(configuration["RenderIngress:ProxyAddress"], out var proxy) ||
            proxy.Equals(IPAddress.Any) || proxy.Equals(IPAddress.IPv6Any) ||
            configuration.GetValue<bool>("ASPNETCORE_FORWARDEDHEADERS_ENABLED"))
            throw new InvalidOperationException("Render ingress requires an exact DNS host and a verified proxy address.");

        _host = host!;
        _proxy = Normalize(proxy);
    }

    public void Configure(WebApplication app)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Add(_proxy);

        app.Use(async (context, next) =>
        {
            var request = context.Request;
            var peer = context.Connection.RemoteIpAddress;
            if (peer is null || !Normalize(peer).Equals(_proxy) ||
                !string.Equals(request.Host.Value, _host, StringComparison.OrdinalIgnoreCase) ||
                request.Headers["X-Forwarded-Proto"] != "https" ||
                !IPAddress.TryParse(request.Headers.GetCommaSeparatedValues("X-Forwarded-For").LastOrDefault(), out _))
            {
                context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                return;
            }

            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers.CacheControl = "no-store";
            request.Headers.Remove("Forwarded");
            request.Headers.Remove("X-Forwarded-Host");
            request.Headers.Remove("X-Forwarded-Port");
            request.Headers.Remove("X-Correlation-ID");
            await next();
        });
        app.UseForwardedHeaders(options);
    }

    public static bool IsPortalPath(PathString path) =>
        !path.StartsWithSegments("/api") && !path.StartsWithSegments("/health") && !path.StartsWithSegments("/openapi");

    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
