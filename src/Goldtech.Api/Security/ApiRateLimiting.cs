using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace Goldtech.Api.Security;

// Bounded in-memory index of active session token SHA-256 hashes used ONLY as a pre-auth
// rate-limit routing hint so unknown/fake credentials cannot starve signed-in users.
// Never grants authentication: SessionAuth still verifies every request against PostgreSQL.
public sealed class ActiveSessionRateLimitIndex(TimeProvider timeProvider)
{
    public const int MaxEntries = 4096;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _active = new(StringComparer.Ordinal);
    private readonly object _evictLock = new();

    public void Track(string tokenHash, DateTimeOffset expiresAt)
    {
        var now = timeProvider.GetUtcNow();
        if (string.IsNullOrEmpty(tokenHash) || expiresAt <= now)
            return;

        if (!_active.ContainsKey(tokenHash) && _active.Count >= MaxEntries)
            PruneOrEvict(now);

        _active[tokenHash] = expiresAt;
    }

    public void Remove(string tokenHash)
    {
        if (!string.IsNullOrEmpty(tokenHash))
            _active.TryRemove(tokenHash, out _);
    }

    public bool IsKnownActive(string tokenHash)
    {
        if (string.IsNullOrEmpty(tokenHash) || !_active.TryGetValue(tokenHash, out var expiresAt))
            return false;

        if (expiresAt > timeProvider.GetUtcNow())
            return true;

        _active.TryRemove(tokenHash, out _);
        return false;
    }

    public int Count => _active.Count;

    private void PruneOrEvict(DateTimeOffset now)
    {
        lock (_evictLock)
        {
            if (_active.Count < MaxEntries)
                return;

            foreach (var entry in _active)
            {
                if (entry.Value <= now)
                    _active.TryRemove(entry.Key, out _);
            }

            if (_active.Count < MaxEntries)
                return;

            var toRemove = _active.Count - MaxEntries + 1;
            foreach (var key in _active.OrderBy(e => e.Value).Take(toRemove).Select(e => e.Key).ToArray())
                _active.TryRemove(key, out _);
        }
    }
}

public static class ApiRateLimiting
{
    public const int PeerRateLimitStripes = 4096;

    public static string NormalizePeerAddress(IPAddress? address)
    {
        if (address is null)
            return "unknown";
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            Span<byte> bytes = stackalloc byte[16];
            address.TryWriteBytes(bytes, out _);
            bytes[8..].Clear();
            return $"{new IPAddress(bytes)}/64";
        }
        return address.ToString();
    }

    public static int PeerStripe(string bucket, IPAddress? address)
    {
        var normalized = NormalizePeerAddress(address);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{bucket}:{normalized}"));
        return (int)(BitConverter.ToUInt32(hash, 0) % (uint)PeerRateLimitStripes);
    }

    public static string PeerPartitionKey(string bucket, IPAddress? address) =>
        $"{bucket}:{PeerStripe(bucket, address)}";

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

    public static Func<HttpContext, RateLimitPartition<string>> CreateDefaultGlobalPartition(
        IConfiguration configuration,
        ActiveSessionRateLimitIndex sessionIndex)
    {
        var anonLimit = ReadPositiveInt(configuration, "RateLimits:AnonymousPerMinute", RenderIngress.AnonymousApiRequestsPerMinute);
        return context =>
        {
            if (RenderIngress.IsHealthProbeRequest(context))
                return RateLimitPartition.GetNoLimiter("health-probe");

            if (RenderIngress.IsLoginPost(context))
                return RateLimitPartition.GetNoLimiter("login-delegated");

            var path = context.Request.Path;
            if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
                return FixedWindow(PeerPartitionKey("anon", context.Connection.RemoteIpAddress), anonLimit);

            if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                if (RenderIngress.TryExtractSessionTokenHash(context, out var tokenHash) &&
                    sessionIndex.IsKnownActive(tokenHash))
                {
                    return RateLimitPartition.GetNoLimiter("api-known-session");
                }
                return FixedWindow(PeerPartitionKey("anon", context.Connection.RemoteIpAddress), anonLimit);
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
