using System.Security.Claims;
using System.Text.Json;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class MaintenanceBarrierTests
{
    private static readonly Guid CanaryTicket = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherTicket = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static async Task<(int Status, bool CalledNext, string Body)> InvokeAsync(
        Dictionary<string, string?> settings,
        string method,
        string path,
        ClaimsPrincipal? user = null,
        DateTimeOffset? now = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var called = false;
        var middleware = new MaintenanceBarrierMiddleware(
            ctx =>
            {
                called = true;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            config,
            new FixedTimeProvider(now ?? Now));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        await using var provider = services.BuildServiceProvider();

        var ctx = new DefaultHttpContext { RequestServices = provider };
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        if (user is not null)
            ctx.User = user;
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await middleware.InvokeAsync(ctx);
        body.Position = 0;
        var text = await new StreamReader(body).ReadToEndAsync();
        return (ctx.Response.StatusCode, called, text);
    }

    private static ClaimsPrincipal Authenticated(string email) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Name, email)
        ], "GoldtechSession"));

    private static Dictionary<string, string?> CanaryConfig(string? expiresAt = null, string? ops = null) => new()
    {
        ["MaintenanceBarrier:Mode"] = "canary",
        ["MaintenanceBarrier:ExpiresAt"] = expiresAt ?? "2026-12-12T05:30:00Z",
        ["MaintenanceBarrier:CanaryAccounts"] = "tech-01@goldtech.example,sales-01@goldtech.example",
        ["MaintenanceBarrier:CanaryTicketIds"] = CanaryTicket.ToString("D"),
        ["MaintenanceBarrier:AllowedOperations"] = ops ?? "read_ticket,record_work_log,verify_diagnosis"
    };

    [Fact]
    public async Task Off_mode_allows_normal_requests()
    {
        var (status, called, _) = await InvokeAsync(new(), "POST", "/api/v1/auth/login");
        Assert.True(called);
        Assert.Equal(200, status);
    }

    [Fact]
    public async Task Health_probes_always_pass_even_when_closed_or_misconfigured()
    {
        var broken = new Dictionary<string, string?> { ["MaintenanceBarrier:Mode"] = "closed", ["MaintenanceBarrier:ExpiresAt"] = "invalid" };
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            var (status, called, _) = await InvokeAsync(broken, "GET", path);
            Assert.True(called);
            Assert.Equal(200, status);
        }
    }

    [Fact]
    public async Task Closed_mode_and_expired_or_invalid_config_fail_closed_with_maintenance_barrier()
    {
        var configs = new[]
        {
            new Dictionary<string, string?> { ["MaintenanceBarrier:Mode"] = "closed", ["MaintenanceBarrier:ExpiresAt"] = "2026-12-12T05:30:00Z" },
            CanaryConfig(expiresAt: "2026-12-12T04:59:59Z"),
            CanaryConfig(expiresAt: "2026-12-12T05:30:00"),
            new Dictionary<string, string?> { ["MaintenanceBarrier:Mode"] = "unknown", ["MaintenanceBarrier:ExpiresAt"] = "2026-12-12T05:30:00Z" },
            CanaryConfig(ops: "read_ticket,unknown_op")
        };

        foreach (var cfg in configs)
        {
            var (status, called, body) = await InvokeAsync(cfg, "GET", $"/api/v1/tickets/{CanaryTicket}", Authenticated("tech-01@goldtech.example"));
            Assert.False(called);
            Assert.Equal(503, status);
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("maintenance_barrier", doc.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Canary_mode_blocks_login_unauthenticated_non_canary_and_unrelated_routes()
    {
        var cfg = CanaryConfig();
        var canaryUser = Authenticated("tech-01@goldtech.example");
        var ordinaryUser = Authenticated("ordinary@goldtech.example");

        var blocked = new (string Method, string Path, ClaimsPrincipal? User)[]
        {
            ("POST", "/api/v1/auth/login", null),
            ("POST", "/api/v1/auth/login", canaryUser),
            ("GET", $"/api/v1/tickets/{CanaryTicket}", null),
            ("GET", $"/api/v1/tickets/{CanaryTicket}", ordinaryUser),
            ("GET", $"/api/v1/tickets/{OtherTicket}", canaryUser),
            ("POST", "/api/v1/tickets", canaryUser),
            ("POST", $"/api/v1/tickets/{CanaryTicket}/resolve", canaryUser),
            ("POST", $"/api/v1/tickets/{OtherTicket}/worklogs", canaryUser),
            ("POST", "/api/v1/assets", canaryUser)
        };

        foreach (var (method, path, user) in blocked)
        {
            var (status, called, body) = await InvokeAsync(cfg, method, path, user);
            Assert.False(called, $"Expected {method} {path} to be blocked");
            Assert.Equal(503, status);
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("maintenance_barrier", doc.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Canary_mode_allows_only_designated_account_ticket_and_approved_operations()
    {
        var cfg = CanaryConfig();
        var canaryUser = Authenticated("tech-01@goldtech.example");

        var allowed = new (string Method, string Path)[]
        {
            ("GET", "/api/v1/auth/me"),
            ("GET", "/api/v1/auth/csrf"),
            ("GET", $"/api/v1/tickets/{CanaryTicket}"),
            ("GET", $"/api/v1/tickets/{CanaryTicket}/history"),
            ("GET", $"/api/v1/tickets/{CanaryTicket}/diagnosis"),
            ("POST", $"/api/v1/tickets/{CanaryTicket}/worklogs"),
            ("POST", $"/api/v1/tickets/{CanaryTicket}/diagnosis")
        };

        foreach (var (method, path) in allowed)
        {
            var (status, called, _) = await InvokeAsync(cfg, method, path, canaryUser);
            Assert.True(called, $"Expected {method} {path} to pass canary gate");
            Assert.Equal(200, status);
        }

        // Disallowing record_work_log blocks POST /worklogs while keeping GET ticket allowed
        var readOnlyCfg = CanaryConfig(ops: "read_ticket");
        var (blockedStatus, blockedCalled, _) = await InvokeAsync(readOnlyCfg, "POST", $"/api/v1/tickets/{CanaryTicket}/worklogs", canaryUser);
        Assert.False(blockedCalled);
        Assert.Equal(503, blockedStatus);

        // read_rma allows GET /api/v1/product-service-cases and /{id}, blocks writes and wrong paths
        var rmaCfg = CanaryConfig(ops: "read_rma");
        var rmaId = Guid.NewGuid().ToString("D");
        foreach (var path in new[] { "/api/v1/product-service-cases", $"/api/v1/product-service-cases/{rmaId}" })
        {
            var (status, called, _) = await InvokeAsync(rmaCfg, "GET", path, canaryUser);
            Assert.True(called, $"Expected GET {path} to pass read_rma");
            Assert.Equal(200, status);
        }
        var (postStatus, postCalled, _) = await InvokeAsync(rmaCfg, "POST", "/api/v1/product-service-cases", canaryUser);
        Assert.False(postCalled);
        Assert.Equal(503, postStatus);
    }
}
