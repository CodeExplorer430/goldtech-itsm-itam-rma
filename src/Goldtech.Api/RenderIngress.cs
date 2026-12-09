using System.Threading.RateLimiting;

namespace Goldtech.Api;

// Public Render ingress: no proxy or visitor address is known or trusted.
// Assumptions and residual risk: docs/security/render-ingress.md.
public sealed class RenderIngress
{
    // One window shared by all sources. A password check costs about 0.1 core-second, so 30 a minute
    // stays near half of a 0.1-CPU instance and far above a demo's few eight-hour sign-ins.
    public const int LoginsPerMinute = 30;
    public const int HealthRequestsPerMinute = 60;
    public const int PortalRequestsPerMinute = 120;
    public const int ApiRequestsPerMinute = 240;

    private readonly string _host;

    public RenderIngress(IConfiguration configuration)
    {
        var host = configuration["RenderIngress:Host"];
        // The framework's automatic forwarded-headers switch would trust any peer.
        if (Uri.CheckHostName(host) != UriHostNameType.Dns || configuration.GetValue<bool>("ForwardedHeaders_Enabled"))
            throw new InvalidOperationException("Render ingress requires an exact DNS host and automatic forwarded headers off.");
        _host = host!;
    }

    public void Configure(WebApplication app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        var https = request.Headers["X-Forwarded-Proto"] == "https";
        // Platform health probes carry the configured Host but are not assumed to carry forwarding headers.
        if (!string.Equals(request.Host.Value, _host, StringComparison.OrdinalIgnoreCase) ||
            !https && !request.Path.StartsWithSegments("/health"))
        {
            context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
            return;
        }

        if (https) request.Scheme = "https";
        foreach (var name in request.Headers.Keys.Where(IsUntrusted).ToArray())
            request.Headers.Remove(name);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.CacheControl = "no-store";
        // This host only: no includeSubDomains or preload for a name we may not own beyond the staging service.
        context.Response.Headers.StrictTransportSecurity = "max-age=31536000";
        context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
        await next();
    });

    // Global shared buckets partition public Render traffic strictly by route class without trusting
    // unvalidated Cookie/Authorization headers. POST /api/v1/auth/login delegates to its 30/min policy.
    public static RateLimitPartition<string> CreateGlobalPartition(HttpContext context)
    {
        var path = context.Request.Path;
        if (HttpMethods.IsPost(context.Request.Method) &&
            string.Equals(path.Value, "/api/v1/auth/login", StringComparison.OrdinalIgnoreCase))
            return RateLimitPartition.GetNoLimiter("render-login-delegated");

        if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
            return FixedWindow("render-health", HealthRequestsPerMinute);

        if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            return FixedWindow("render-api", ApiRequestsPerMinute);

        return FixedWindow("render-portal", PortalRequestsPerMinute);
    }

    private static RateLimitPartition<string> FixedWindow(string partitionKey, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1)
        });

    private static bool IsUntrusted(string header) =>
        header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
        header.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase) ||
        new[] { "Forwarded", "X-Real-IP", "True-Client-IP", "CF-Connecting-IP", "X-Correlation-ID" }
            .Contains(header, StringComparer.OrdinalIgnoreCase);

    public static bool IsPortalPath(PathString path) =>
        !path.StartsWithSegments("/api") && !path.StartsWithSegments("/health") && !path.StartsWithSegments("/openapi");
}
