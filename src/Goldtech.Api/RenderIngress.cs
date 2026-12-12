using System.Threading.RateLimiting;
using Goldtech.Api.Security;

namespace Goldtech.Api;

// Public Render ingress: no proxy or visitor address is known or trusted.
// Assumptions and residual risk: docs/security/render-ingress.md.
public sealed class RenderIngress
{
    // One window shared by all sources. A password check costs about 0.1 core-second, so 30 a minute
    // stays near half of a 0.1-CPU instance and far above a demo's few eight-hour sign-ins.
    public const int LoginsPerMinute = 30;
    public const int PortalRequestsPerMinute = 120;
    public const int AnonymousApiRequestsPerMinute = 60;
    public const int ApiRequestsPerMinute = 240;
    public const int AuthenticatedUserRequestsPerMinute = 120;
    public const int AiRequestsPerMinute = 20;
    public const int ReportRequestsPerMinute = 30;
    public const int DefaultCredentialedPreAuthPerMinute = 600;
    public const int DefaultGlobalAuthenticatedPerMinute = 1000;

    public const string ContentSecurityPolicy =
        "default-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; font-src 'self'; form-action 'self'";

    public const string PermissionsPolicy = "camera=(), microphone=(), geolocation=()";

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
        // Platform health probes carry the configured Host on exact /health/live or /health/ready without forwarding headers.
        if (!string.Equals(request.Host.Value, _host, StringComparison.OrdinalIgnoreCase) ||
            (!https && !IsHealthProbePath(request.Path)))
        {
            context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
            return;
        }

        if (https) request.Scheme = "https";
        foreach (var name in request.Headers.Keys.Where(IsUntrusted).ToArray())
            request.Headers.Remove(name);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["Permissions-Policy"] = PermissionsPolicy;
        context.Response.Headers.CacheControl = "no-store";
        // This host only: no includeSubDomains or preload for a name we may not own beyond the staging service.
        context.Response.Headers.StrictTransportSecurity = "max-age=31536000";
        context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        await next();
    });

    // Global shared buckets partition public Render traffic before authentication.
    // Exact GET/HEAD /health/live and /health/ready are exempt (relying on zero-I/O liveness and single-flight ReadinessProbe).
    // Unmatched /health/* paths and anonymous /api/* traffic share the anonymous bucket so they cannot starve probes or signed-in users.
    // Normalized POST /api/v1/auth/login delegates to its dedicated 30/min policy.
    public static RateLimitPartition<string> CreateGlobalPartition(HttpContext context)
    {
        if (IsHealthProbeRequest(context))
            return RateLimitPartition.GetNoLimiter("render-health-probe");

        if (IsLoginPost(context))
            return RateLimitPartition.GetNoLimiter("render-login-delegated");

        var path = context.Request.Path;
        if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
            return ApiRateLimiting.FixedWindow("render-api-anon", AnonymousApiRequestsPerMinute);

        if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            if (!HasSessionCredentials(context))
                return ApiRateLimiting.FixedWindow("render-api-anon", AnonymousApiRequestsPerMinute);
            return ApiRateLimiting.FixedWindow("render-api-credentialed", ApiRequestsPerMinute);
        }

        return ApiRateLimiting.FixedWindow("render-portal", PortalRequestsPerMinute);
    }

    public static string NormalizePath(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value)) return "/";
        var trimmed = value.TrimEnd('/');
        return trimmed.Length == 0 ? "/" : trimmed;
    }

    public static bool IsHealthProbePath(PathString path)
    {
        var normalized = NormalizePath(path);
        return string.Equals(normalized, "/health/live", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, "/health/ready", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsHealthProbeRequest(HttpContext context) =>
        (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
        IsHealthProbePath(context.Request.Path);

    public static bool IsLoginPost(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method) &&
        string.Equals(NormalizePath(context.Request.Path), "/api/v1/auth/login", StringComparison.OrdinalIgnoreCase);

    public static bool HasSessionCredentials(HttpContext context)
    {
        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && authorization.Length > 7)
            return true;
        return !string.IsNullOrEmpty(context.Request.Cookies["__Host-Goldtech"]);
    }

    private static bool IsUntrusted(string header) =>
        header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
        header.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase) ||
        new[] { "Forwarded", "X-Real-IP", "True-Client-IP", "CF-Connecting-IP", "X-Correlation-ID" }
            .Contains(header, StringComparer.OrdinalIgnoreCase);

    public static bool IsPortalPath(PathString path) =>
        !path.StartsWithSegments("/api") && !path.StartsWithSegments("/health") && !path.StartsWithSegments("/openapi");
}
