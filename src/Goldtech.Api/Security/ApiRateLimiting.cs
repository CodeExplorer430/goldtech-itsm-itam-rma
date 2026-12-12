using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Goldtech.Api.Security;

public static class ApiRateLimiting
{
    public static async ValueTask WriteRejectedAsync(HttpContext context, RateLimitLease lease, CancellationToken cancellationToken)
    {
        var retryAfterSeconds = 60;
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        await Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many requests",
            extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" }
        ).ExecuteAsync(context);
    }

    public static Func<HttpContext, RateLimitPartition<string>> CreateDefaultGlobalPartition(IConfiguration configuration)
    {
        var anonLimit = ReadPositiveInt(configuration, "RateLimits:AnonymousPerMinute", RenderIngress.AnonymousApiRequestsPerMinute);
        var credLimit = ReadPositiveInt(configuration, "RateLimits:CredentialedPreAuthPerMinute", RenderIngress.DefaultCredentialedPreAuthPerMinute);
        return context =>
        {
            if (RenderIngress.IsHealthProbeRequest(context))
                return RateLimitPartition.GetNoLimiter("health-probe");

            if (RenderIngress.IsLoginPost(context))
                return RateLimitPartition.GetNoLimiter("login-delegated");

            var peer = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var path = context.Request.Path;

            if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
                return FixedWindow($"anon:{peer}", anonLimit);

            if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                if (!RenderIngress.HasSessionCredentials(context))
                    return FixedWindow($"anon:{peer}", anonLimit);
                return FixedWindow($"cred:{peer}", credLimit);
            }

            return RateLimitPartition.GetNoLimiter("default-non-api");
        };
    }

    internal static int ReadPositiveInt(IConfiguration configuration, string key, int fallback) =>
        int.TryParse(configuration[key], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : fallback;

    internal static RateLimitPartition<string> FixedWindow(string partitionKey, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1)
        });
}

public sealed class AuthenticatedRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<HttpContext> _limiter;

    public AuthenticatedRateLimiter(IConfiguration configuration, bool isRenderIngress)
    {
        var aiLimit = ApiRateLimiting.ReadPositiveInt(configuration, "RateLimits:AiPerUserPerMinute", RenderIngress.AiRequestsPerMinute);
        var reportLimit = ApiRateLimiting.ReadPositiveInt(configuration, "RateLimits:ReportsPerUserPerMinute", RenderIngress.ReportRequestsPerMinute);
        var userLimit = ApiRateLimiting.ReadPositiveInt(configuration, "RateLimits:AuthenticatedUserPerMinute", RenderIngress.AuthenticatedUserRequestsPerMinute);
        var globalDefault = isRenderIngress ? RenderIngress.ApiRequestsPerMinute : RenderIngress.DefaultGlobalAuthenticatedPerMinute;
        var globalLimit = ApiRateLimiting.ReadPositiveInt(configuration, "RateLimits:GlobalAuthenticatedPerMinute", globalDefault);

        var endpointLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
            var normalized = RenderIngress.NormalizePath(context.Request.Path);
            if (IsAiPath(normalized))
                return ApiRateLimiting.FixedWindow($"ai:{userId}", aiLimit);
            if (IsReportPath(normalized))
                return ApiRateLimiting.FixedWindow($"report:{userId}", reportLimit);
            return RateLimitPartition.GetNoLimiter("auth-general");
        });

        var userLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
            return ApiRateLimiting.FixedWindow($"user:{userId}", userLimit);
        });

        var globalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            ApiRateLimiting.FixedWindow("auth-global", globalLimit));

        _limiter = PartitionedRateLimiter.CreateChained(endpointLimiter, userLimiter, globalLimiter);
    }

    public ValueTask<RateLimitLease> AcquireAsync(HttpContext context, CancellationToken cancellationToken) =>
        _limiter.AcquireAsync(context, permitCount: 1, cancellationToken);

    private static bool IsAiPath(string normalizedPath) =>
        normalizedPath.Equals("/api/v1/ai", StringComparison.OrdinalIgnoreCase) ||
        normalizedPath.StartsWith("/api/v1/ai/", StringComparison.OrdinalIgnoreCase);

    private static bool IsReportPath(string normalizedPath) =>
        normalizedPath.Equals("/api/v1/reports", StringComparison.OrdinalIgnoreCase) ||
        normalizedPath.StartsWith("/api/v1/reports/", StringComparison.OrdinalIgnoreCase) ||
        normalizedPath.EndsWith("/report", StringComparison.OrdinalIgnoreCase) ||
        normalizedPath.EndsWith("/technical-report", StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _limiter.Dispose();
}

public sealed class AuthenticatedRateLimitMiddleware(RequestDelegate next, AuthenticatedRateLimiter limiter)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true ||
            !context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
            RenderIngress.IsLoginPost(context))
        {
            await next(context);
            return;
        }

        using var lease = await limiter.AcquireAsync(context, context.RequestAborted);
        if (!lease.IsAcquired)
        {
            await ApiRateLimiting.WriteRejectedAsync(context, lease, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
