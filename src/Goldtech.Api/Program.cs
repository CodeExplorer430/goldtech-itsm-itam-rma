using System.Threading.RateLimiting;
using Goldtech.Api;
using Goldtech.Api.Assets;
using Goldtech.Api.Ai;
using Goldtech.Api.Data;
using Goldtech.Api.Helpdesk;
using Goldtech.Api.Identity;
using Goldtech.Api.ProductService;
using Goldtech.Api.Reports;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

if (args.Contains("--healthcheck"))
{
    using var health = new HttpClient { Timeout = ReadinessProbe.HealthcheckTimeout };
    // The Render image listens on PORT (see start-render.sh); the Compose image on 8080.
    var renderHost = Environment.GetEnvironmentVariable("RenderIngress__Host");
    var port = renderHost is null ? "8080" : Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } configured ? configured : "10000";
    health.DefaultRequestHeaders.Host = renderHost ?? Environment.GetEnvironmentVariable("StagingProxy__Host");
    try { using var response = await health.GetAsync($"http://127.0.0.1:{port}/health/ready"); Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1; }
    catch (HttpRequestException) { Environment.ExitCode = 1; }
    catch (TaskCanceledException) { Environment.ExitCode = 1; }
    return;
}
var builder = WebApplication.CreateBuilder(args);
// Framework request messages and scopes contain raw paths, including opaque QR identifiers.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.AddSingleton<ILoggerFactory>(services =>
    new PrivateRequestLoggerFactory(ActivatorUtilities.CreateInstance<LoggerFactory>(services)));
builder.Services.AddDbContext<Database>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Database") ?? throw new InvalidOperationException("Database connection is required.")));
builder.Services.AddIdentityCore<User>(o =>
{
    o.Password.RequiredLength = PasswordPolicy.MinLength;
    o.Password.RequireDigit = false;
    o.Password.RequireLowercase = false;
    o.Password.RequireUppercase = false;
    o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
})
    .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<Database>().AddSignInManager()
    .AddPasswordValidator<GoldtechPasswordValidator>();
builder.Services.AddAuthentication(SessionAuth.SchemeName).AddScheme<AuthenticationSchemeOptions, SessionAuth>(SessionAuth.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; });
var renderIngress = builder.Configuration.GetSection("RenderIngress").Exists() ? new RenderIngress(builder.Configuration) : null;
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReadinessProbe>();
builder.Services.AddSingleton<ExpiredRecordCleanupRunner>();
builder.Services.AddHostedService<ExpiredRecordCleanupService>();
var activeSessionIndex = new ActiveSessionRateLimitIndex(TimeProvider.System);
builder.Services.AddSingleton(activeSessionIndex);
builder.Services.AddSingleton(sp => new AuthenticatedRateLimiter(sp.GetRequiredService<IConfiguration>(), renderIngress is not null));
// Behind Render no source address is trustworthy, so one window covers everyone and Identity lockout covers each account.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (context, cancellationToken) => ApiRateLimiting.WriteRejectedAsync(context.HttpContext, context.Lease, cancellationToken);
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
        renderIngress is not null
            ? RenderIngress.CreateGlobalPartition(activeSessionIndex)
            : ApiRateLimiting.CreateDefaultGlobalPartition(builder.Configuration, activeSessionIndex));
    var loginPerMinute = ApiRateLimiting.ReadPositiveInt(builder.Configuration, "RateLimits:LoginPerMinute", 10);
    o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(renderIngress is null ? ApiRateLimiting.PeerPartitionKey("login", c.Connection.RemoteIpAddress) : "render", _ => new FixedWindowRateLimiterOptions { PermitLimit = renderIngress is null ? loginPerMinute : RenderIngress.LoginsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c => { c.ProblemDetails.Extensions["correlationId"] = c.HttpContext.TraceIdentifier; c.ProblemDetails.Extensions.TryAdd("code", $"http_{c.ProblemDetails.Status}"); });
builder.Services.AddPilotOpenApi();
builder.Services.AddDrafting();
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 1024 * 1024;
});
var proxyOptions = builder.Configuration.GetSection("StagingProxy").Exists() ? StagingProxy.CreateOptions(builder.Configuration) : null;
if (proxyOptions is not null)
    builder.Services.Configure<Microsoft.AspNetCore.HostFiltering.HostFilteringOptions>(o => o.AllowedHosts = proxyOptions.AllowedHosts.ToArray());
if (renderIngress is not null)
{
    if (proxyOptions is not null)
        throw new InvalidOperationException("Configure only one ingress policy.");
    builder.Services.Configure<Microsoft.AspNetCore.HostFiltering.HostFilteringOptions>(options =>
        options.AllowedHosts = [builder.Configuration["RenderIngress:Host"]!]);
}
var app = builder.Build();
if (args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope();
    var migrationDatabase = scope.ServiceProvider.GetRequiredService<Database>();
    var stagingRuntimeRole = builder.Configuration.GetValue<bool>("StagingRuntimeRole");
    if (stagingRuntimeRole)
        await StagingRuntimeGrants.RemoveDefaultGrantsAsync(migrationDatabase);
    await migrationDatabase.Database.MigrateAsync();
    if (stagingRuntimeRole)
        await StagingRuntimeGrants.ApplyAsync(migrationDatabase);
    return;
}
if (args.Contains("--provision"))
{
    using var scope = app.Services.CreateScope();
    var database = scope.ServiceProvider.GetRequiredService<Database>();
    await using var provisionTransaction = await database.Database.BeginTransactionAsync();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    string[] validRoles = AccountRoles.AllRoles;
    foreach (var role in validRoles)
        if (!await roles.RoleExistsAsync(role))
        {
            var roleResult = await roles.CreateAsync(new IdentityRole<Guid>(role));
            if (!roleResult.Succeeded) throw new InvalidOperationException("Role provisioning failed");
        }
    var name = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_USERNAME") ?? throw new InvalidOperationException("Provision username required");
    var password = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_PASSWORD") ?? throw new InvalidOperationException("Provision password required");
    var rolesEnv = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_ROLES");
    var assignedRoles = !string.IsNullOrWhiteSpace(rolesEnv)
        ? rolesEnv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToArray()
        : [Environment.GetEnvironmentVariable("GOLDTECH_PILOT_ROLE") ?? "Requester"];
    if (assignedRoles.Length == 0 || assignedRoles.Any(r => !validRoles.Contains(r))) throw new InvalidOperationException("Invalid role");
    var displayNameRaw = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_DISPLAY_NAME")?.Trim();
    if (displayNameRaw is { Length: > 120 }) throw new InvalidOperationException("Invalid display name");
    var departmentRaw = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_DEPARTMENT")?.Trim();
    if (departmentRaw is { Length: > 120 }) throw new InvalidOperationException("Invalid department");
    var categoryRaw = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_ACCESS_CATEGORY")?.Trim() ?? "Employee";
    if (!AccountRoles.IsValidAccessCategory(categoryRaw)) throw new InvalidOperationException("Invalid access category");
    DateTimeOffset? expiresAt = null;
    if (Environment.GetEnvironmentVariable("GOLDTECH_PILOT_ACCESS_EXPIRES_AT") is { Length: > 0 } expRaw)
    {
        if (!DateTimeOffset.TryParse(expRaw, out var parsedExp)) throw new InvalidOperationException("Invalid access expiry");
        expiresAt = parsedExp.ToUniversalTime();
    }
    var isProtected = string.Equals(Environment.GetEnvironmentVariable("GOLDTECH_PILOT_PROTECTED"), "true", StringComparison.OrdinalIgnoreCase)
        || assignedRoles.Contains(AccountRoles.AccountAdminRole, StringComparer.Ordinal);
    var user = new User
    {
        Id = Guid.NewGuid(),
        UserName = name,
        DisplayName = string.IsNullOrEmpty(displayNameRaw) ? null : displayNameRaw,
        Department = string.IsNullOrEmpty(departmentRaw) ? null : departmentRaw,
        AccessCategory = categoryRaw,
        AccessExpiresAt = expiresAt,
        IsProtected = isProtected,
        PendingActivation = false,
        AccountVersion = 1
    };
    var result = await users.CreateAsync(user, password);
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(",", result.Errors.Select(e => e.Code)));
    result = await users.AddToRolesAsync(user, assignedRoles);
    if (!result.Succeeded) throw new InvalidOperationException("Role provisioning failed");
    var provDetail = $"{OperatorAccountCommands.OperatorOriginPrefix};roles={string.Join(",", assignedRoles.OrderBy(x => x))}";
    if (provDetail.Length > 200) provDetail = provDetail[..200];
    database.SecurityEvents.Add(new SecurityEvent { ActorId = user.Id, TargetUserId = user.Id, Action = "provision", Result = "succeeded", Detail = provDetail, At = DateTimeOffset.UtcNow });
    await database.SaveChangesAsync();
    await provisionTransaction.CommitAsync();
    return;
}
if (args.Contains("--account-op"))
{
    using var scope = app.Services.CreateScope();
    var database = scope.ServiceProvider.GetRequiredService<Database>();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
    var action = Environment.GetEnvironmentVariable("GOLDTECH_ACCOUNT_OP_ACTION")
        ?? throw new InvalidOperationException("GOLDTECH_ACCOUNT_OP_ACTION is required");
    var name = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_USERNAME")
        ?? throw new InvalidOperationException("GOLDTECH_PILOT_USERNAME is required");
    var newPassword = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_PASSWORD");
    bool? protectedFlag = Environment.GetEnvironmentVariable("GOLDTECH_PILOT_PROTECTED") is { Length: > 0 } protRaw
        ? string.Equals(protRaw, "true", StringComparison.OrdinalIgnoreCase)
        : null;
    var allowLastAdmin = args.Contains("--allow-last-admin")
        || string.Equals(Environment.GetEnvironmentVariable("GOLDTECH_ALLOW_LAST_ADMIN"), "true", StringComparison.OrdinalIgnoreCase);
    await OperatorAccountCommands.ExecuteAsync(database, users, roles, clock, action, name, newPassword, protectedFlag, allowLastAdmin);
    return;
}
var requestLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Goldtech.Requests");
app.Use(async (ctx, next) =>
{
    try { await next(); }
    finally
    {
        var method = ctx.Request.Method is "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" ? ctx.Request.Method : "OTHER";
        var route = (ctx.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
        requestLogger.LogInformation(new EventId(1001, "RequestCompleted"),
            "HTTP {Method} {Route} completed {StatusCode}; correlation {CorrelationId}", method, route, ctx.Response.StatusCode, ctx.TraceIdentifier);
    }
});
if (proxyOptions is not null) app.UseForwardedHeaders(proxyOptions);
renderIngress?.Configure(app);
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Correlation-ID"] = ctx.TraceIdentifier;
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Permissions-Policy"] = RenderIngress.PermissionsPolicy;
    await next();
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.IsHttps)
    {
        await Results.Problem(statusCode: 400, title: "HTTPS required", extensions: new Dictionary<string, object?> { ["code"] = "https_required" }).ExecuteAsync(ctx);
        return;
    }
    await next();
});
if (renderIngress is not null)
{
    app.UseRouting();
}
app.UseRateLimiter();
if (renderIngress is not null)
{
    app.UseWhen(context => context.Request.IsHttps && RenderIngress.IsPortalPath(context.Request.Path), portal => portal.UseStaticFiles());
}
app.UseMiddleware<MaintenanceBarrierPreAuthMiddleware>();
app.UseAuthentication();
app.UseMiddleware<MaintenanceBarrierCanaryMiddleware>();
app.UseMiddleware<AuthenticatedRateLimitMiddleware>();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Cookies.ContainsKey("__Host-Goldtech") && !ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS")
        // A dead session cannot fetch a CSRF token; public auth endpoints have no cookie session dependency.
        && !MaintenanceBarrierPolicy.IsPublicAuthPath(ctx.Request.Path))
    {
        try { await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx); }
        catch (AntiforgeryValidationException) { await Results.Problem(statusCode: 400, title: "csrf_validation_failed").ExecuteAsync(ctx); return; }
    }
    await next();
});
app.MapGet("/health/live", () => Results.Ok(new { status = "up" }));
app.MapGet("/health/ready", async (ReadinessProbe probe, CancellationToken ct) =>
    await probe.CheckAsync(ct) switch
    {
        ReadinessStatus.Ready => Results.Ok(new { status = "ready" }),
        ReadinessStatus.MaintenanceBootstrap => Results.Ok(new { status = "maintenance_bootstrap" }),
        _ => Results.StatusCode(503)
    });
if (renderIngress is null && (app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("OpenApi:Enabled")))
    app.MapOpenApi();
app.MapIdentityEndpoints();
app.MapAccountAdminEndpoints();
app.MapDirectoryEndpoints();
app.MapTicketEndpoints();
app.MapProductService();
app.MapAssetEndpoints();
app.MapAssetTechnicalEndpoints();
app.MapAssetTechnicalReport();
app.MapOperationalSummaryEndpoints();
app.MapDrafts();
if (renderIngress is not null)
{
    app.MapFallback("{*path:nonfile}", async context =>
    {
        if (!context.Request.IsHttps || !RenderIngress.IsPortalPath(context.Request.Path) ||
            !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var index = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
        if (!index.Exists)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        await Results.File(index.PhysicalPath!, "text/html; charset=utf-8").ExecuteAsync(context);
    });
}
app.Run();
public partial class Program { }

// Hosting scopes include RequestPath independently of the message-level Information filter.
// Preserve all actual events and every other logger's scopes while removing this one raw scope.
internal sealed class PrivateRequestLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => categoryName == "Microsoft.AspNetCore.Hosting.Diagnostics"
        ? new HostingLogger(inner.CreateLogger(categoryName)) : inner.CreateLogger(categoryName);
    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);
    public void Dispose() => inner.Dispose();
    private sealed class HostingLogger(ILogger logger) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning && logger.IsEnabled(level);
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        {
            if (level >= LogLevel.Warning) logger.Log(level, id, state, error, formatter);
        }
    }
}
