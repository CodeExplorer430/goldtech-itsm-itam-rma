using System.Globalization;
using System.Security.Claims;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Security;

public enum MaintenanceBarrierState
{
    Off,
    Closed,
    Canary,
    InvalidOrExpired
}

public static class MaintenanceBarrierPolicy
{
    private static readonly HashSet<string> KnownOperations = new(StringComparer.Ordinal)
    {
        "read_ticket", "record_work_log", "verify_diagnosis", "read_asset", "read_rma"
    };

    public static MaintenanceBarrierState EvaluateState(IConfiguration configuration, TimeProvider timeProvider)
    {
        var modeRaw = configuration["MaintenanceBarrier:Mode"]?.Trim();
        if (string.IsNullOrEmpty(modeRaw) || modeRaw.Equals("off", StringComparison.OrdinalIgnoreCase))
            return MaintenanceBarrierState.Off;

        if (!TryParseActiveExpiry(configuration["MaintenanceBarrier:ExpiresAt"], timeProvider.GetUtcNow()))
            return MaintenanceBarrierState.InvalidOrExpired;

        if (modeRaw.Equals("closed", StringComparison.OrdinalIgnoreCase))
            return MaintenanceBarrierState.Closed;

        if (modeRaw.Equals("canary", StringComparison.OrdinalIgnoreCase))
            return MaintenanceBarrierState.Canary;

        return MaintenanceBarrierState.InvalidOrExpired;
    }

    public static bool IsClosedBootstrapActive(IConfiguration configuration, TimeProvider timeProvider) =>
        EvaluateState(configuration, timeProvider) == MaintenanceBarrierState.Closed;

    public static bool IsLoginPath(PathString path) =>
        string.Equals(RenderIngress.NormalizePath(path), "/api/v1/auth/login", StringComparison.OrdinalIgnoreCase);

    public static bool IsPublicAuthPath(PathString path)
    {
        var normalized = RenderIngress.NormalizePath(path);
        return string.Equals(normalized, "/api/v1/auth/login", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, "/api/v1/auth/reset-password", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, "/api/v1/auth/activate", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseActiveExpiry(string? raw, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        var trimmed = raw.Trim();
        var hasOffset = trimmed.EndsWith('Z') || trimmed.EndsWith('z') ||
                        (trimmed.Length >= 6 && (trimmed[^6] is '+' or '-') && trimmed[^3] == ':');
        if (!hasOffset)
            return false;
        return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt) &&
               now < expiresAt;
    }

    public static bool TryLoadCanaryPolicy(
        IConfiguration configuration,
        out HashSet<string> accounts,
        out HashSet<Guid> tickets,
        out HashSet<string> operations)
    {
        accounts = new HashSet<string>(ReadList(configuration, "MaintenanceBarrier:CanaryAccounts"), StringComparer.OrdinalIgnoreCase);
        tickets = [];
        operations = new HashSet<string>(StringComparer.Ordinal);
        if (accounts.Count == 0)
            return false;

        var ticketValues = ReadList(configuration, "MaintenanceBarrier:CanaryTicketIds");
        if (ticketValues.Count == 0)
            return false;
        foreach (var item in ticketValues)
        {
            if (!Guid.TryParseExact(item, "D", out var parsed))
                return false;
            tickets.Add(parsed);
        }

        var opValues = ReadList(configuration, "MaintenanceBarrier:AllowedOperations");
        if (opValues.Count == 0)
            return false;
        foreach (var op in opValues)
        {
            if (!KnownOperations.Contains(op))
                return false;
            operations.Add(op);
        }

        return true;
    }

    private static List<string> ReadList(IConfiguration configuration, string key)
    {
        var section = configuration.GetSection(key);
        var children = section.GetChildren().Select(c => c.Value?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).ToList();
        if (children.Count > 0)
            return children;
        var single = configuration[key];
        if (string.IsNullOrWhiteSpace(single))
            return [];
        return single.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    public static Task RejectAsync(HttpContext context) =>
        Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service temporarily unavailable",
            extensions: new Dictionary<string, object?> { ["code"] = "maintenance_barrier" }
        ).ExecuteAsync(context);
}

// Registered BEFORE UseAuthentication(): rejects closed, invalid, or expired barrier states and /api/v1/auth/login
// with HTTP 503 maintenance_barrier and zero database queries.
public sealed class MaintenanceBarrierPreAuthMiddleware(RequestDelegate next, IConfiguration configuration, TimeProvider timeProvider)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (RenderIngress.IsHealthProbePath(path))
        {
            await next(context);
            return;
        }

        var state = MaintenanceBarrierPolicy.EvaluateState(configuration, timeProvider);
        if (state == MaintenanceBarrierState.Off)
        {
            await next(context);
            return;
        }

        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (state is MaintenanceBarrierState.Closed or MaintenanceBarrierState.InvalidOrExpired)
        {
            await MaintenanceBarrierPolicy.RejectAsync(context);
            return;
        }

        if (MaintenanceBarrierPolicy.IsPublicAuthPath(path) ||
            !MaintenanceBarrierPolicy.TryLoadCanaryPolicy(configuration, out _, out _, out _))
        {
            await MaintenanceBarrierPolicy.RejectAsync(context);
            return;
        }

        await next(context);
    }
}

// Registered BETWEEN UseAuthentication() and UseAuthorization(): enforces authenticated canary allowlists.
public sealed class MaintenanceBarrierCanaryMiddleware(RequestDelegate next, IConfiguration configuration, TimeProvider timeProvider)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (RenderIngress.IsHealthProbePath(path))
        {
            await next(context);
            return;
        }

        var state = MaintenanceBarrierPolicy.EvaluateState(configuration, timeProvider);
        if (state == MaintenanceBarrierState.Off)
        {
            await next(context);
            return;
        }

        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (state != MaintenanceBarrierState.Canary ||
            MaintenanceBarrierPolicy.IsPublicAuthPath(path) ||
            !MaintenanceBarrierPolicy.TryLoadCanaryPolicy(configuration, out var accounts, out var tickets, out var operations))
        {
            await MaintenanceBarrierPolicy.RejectAsync(context);
            return;
        }

        if (!await IsAuthorizedCanaryUserAsync(context, accounts, timeProvider.GetUtcNow()))
        {
            await MaintenanceBarrierPolicy.RejectAsync(context);
            return;
        }

        if (!IsAllowedCanaryRequest(context.Request.Method, path, tickets, operations))
        {
            await MaintenanceBarrierPolicy.RejectAsync(context);
            return;
        }

        await next(context);
    }

    private static async Task<bool> IsAuthorizedCanaryUserAsync(HttpContext context, HashSet<string> accounts, DateTimeOffset now)
    {
        var principal = context.User;
        if (principal.Identity?.IsAuthenticated != true)
            return false;

        var idClaim = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var nameClaim = principal.FindFirstValue(ClaimTypes.Name) ?? principal.FindFirstValue(ClaimTypes.Email);
        var db = context.RequestServices.GetService<Database>();
        if (db is not null && Guid.TryParse(idClaim, out var userId))
        {
            var userName = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now))
                .Select(u => u.UserName)
                .FirstOrDefaultAsync(context.RequestAborted);
            if (string.IsNullOrEmpty(userName))
                return false;
            return accounts.Contains(userName) || accounts.Contains(idClaim!);
        }

        if (!string.IsNullOrEmpty(nameClaim) && accounts.Contains(nameClaim))
            return true;
        return !string.IsNullOrEmpty(idClaim) && accounts.Contains(idClaim);
    }

    private static bool IsAllowedCanaryRequest(
        string method,
        PathString path,
        HashSet<Guid> tickets,
        HashSet<string> operations)
    {
        var normalized = RenderIngress.NormalizePath(path);
        var isRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
        if (isRead && (normalized.Equals("/api/v1/auth/me", StringComparison.OrdinalIgnoreCase) ||
                       normalized.Equals("/api/v1/auth/csrf", StringComparison.OrdinalIgnoreCase)))
            return true;

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3 ||
            !segments[0].Equals("api", StringComparison.OrdinalIgnoreCase) ||
            !segments[1].Equals("v1", StringComparison.OrdinalIgnoreCase))
            return false;

        if (segments[2].Equals("tickets", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length < 4 || !Guid.TryParseExact(segments[3], "D", out var ticketId) || !tickets.Contains(ticketId))
                return false;
            if (isRead && (segments.Length == 4 ||
                           (segments.Length == 5 &&
                            (segments[4].Equals("history", StringComparison.OrdinalIgnoreCase) ||
                             segments[4].Equals("diagnosis", StringComparison.OrdinalIgnoreCase)))))
                return operations.Contains("read_ticket");
            if (HttpMethods.IsPost(method) && segments.Length == 5)
            {
                if (segments[4].Equals("worklogs", StringComparison.OrdinalIgnoreCase))
                    return operations.Contains("record_work_log");
                if (segments[4].Equals("diagnosis", StringComparison.OrdinalIgnoreCase))
                    return operations.Contains("verify_diagnosis");
            }
            return false;
        }

        if (isRead && segments[2].Equals("assets", StringComparison.OrdinalIgnoreCase))
            return operations.Contains("read_asset") && (segments.Length == 3 || (segments.Length == 4 && Guid.TryParseExact(segments[3], "D", out _)));

        if (isRead && segments[2].Equals("product-service-cases", StringComparison.OrdinalIgnoreCase))
            return operations.Contains("read_rma") && (segments.Length == 3 || (segments.Length == 4 && Guid.TryParseExact(segments[3], "D", out _)));

        return false;
    }
}
