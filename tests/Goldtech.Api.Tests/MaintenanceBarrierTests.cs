using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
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

    private static async Task<(int Status, bool CalledNext, bool ReachedAuth, string Body)> InvokePipelineAsync(
        Dictionary<string, string?> settings,
        string method,
        string path,
        ClaimsPrincipal? user = null,
        DateTimeOffset? now = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var clock = new FixedTimeProvider(now ?? Now);
        var called = false;
        var reachedAuth = false;

        var canary = new MaintenanceBarrierCanaryMiddleware(
            ctx =>
            {
                called = true;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            config,
            clock);

        var preAuth = new MaintenanceBarrierPreAuthMiddleware(
            ctx =>
            {
                reachedAuth = true;
                if (user is not null)
                    ctx.User = user;
                return canary.InvokeAsync(ctx);
            },
            config,
            clock);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        await using var provider = services.BuildServiceProvider();

        var ctx = new DefaultHttpContext { RequestServices = provider };
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await preAuth.InvokeAsync(ctx);
        body.Position = 0;
        var text = await new StreamReader(body).ReadToEndAsync();
        return (ctx.Response.StatusCode, called, reachedAuth, text);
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
        var (status, called, reachedAuth, _) = await InvokePipelineAsync(new(), "POST", "/api/v1/auth/login");
        Assert.True(called);
        Assert.True(reachedAuth);
        Assert.Equal(200, status);
    }

    [Fact]
    public async Task Health_probes_always_pass_even_when_closed_or_misconfigured()
    {
        var broken = new Dictionary<string, string?> { ["MaintenanceBarrier:Mode"] = "closed", ["MaintenanceBarrier:ExpiresAt"] = "invalid" };
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            var (status, called, _, _) = await InvokePipelineAsync(broken, "GET", path);
            Assert.True(called);
            Assert.Equal(200, status);
        }
    }

    [Fact]
    public async Task Closed_mode_and_expired_or_invalid_config_fail_closed_before_authentication()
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
            var (status, called, reachedAuth, body) = await InvokePipelineAsync(cfg, "GET", $"/api/v1/tickets/{CanaryTicket}", Authenticated("tech-01@goldtech.example"));
            Assert.False(called);
            Assert.False(reachedAuth);
            Assert.Equal(503, status);
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("maintenance_barrier", doc.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Canary_mode_blocks_login_before_auth_and_blocks_non_canary_and_unrelated_routes()
    {
        var cfg = CanaryConfig();
        var canaryUser = Authenticated("tech-01@goldtech.example");
        var ordinaryUser = Authenticated("ordinary@goldtech.example");

        foreach (var loginPath in new[] { "/api/v1/auth/login", "/api/v1/auth/login/" })
        {
            var (status, called, reachedAuth, body) = await InvokePipelineAsync(cfg, "POST", loginPath, canaryUser);
            Assert.False(called);
            Assert.False(reachedAuth);
            Assert.Equal(503, status);
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("maintenance_barrier", doc.RootElement.GetProperty("code").GetString());
        }

        var blocked = new (string Method, string Path, ClaimsPrincipal? User)[]
        {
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
            var (status, called, _, body) = await InvokePipelineAsync(cfg, method, path, user);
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
            var (status, called, _, _) = await InvokePipelineAsync(cfg, method, path, canaryUser);
            Assert.True(called, $"Expected {method} {path} to pass canary gate");
            Assert.Equal(200, status);
        }

        var readOnlyCfg = CanaryConfig(ops: "read_ticket");
        var (blockedStatus, blockedCalled, _, _) = await InvokePipelineAsync(readOnlyCfg, "POST", $"/api/v1/tickets/{CanaryTicket}/worklogs", canaryUser);
        Assert.False(blockedCalled);
        Assert.Equal(503, blockedStatus);

        var rmaCfg = CanaryConfig(ops: "read_rma");
        var rmaId = Guid.NewGuid().ToString("D");
        foreach (var path in new[] { "/api/v1/product-service-cases", $"/api/v1/product-service-cases/{rmaId}" })
        {
            var (status, called, _, _) = await InvokePipelineAsync(rmaCfg, "GET", path, canaryUser);
            Assert.True(called, $"Expected GET {path} to pass read_rma");
            Assert.Equal(200, status);
        }
        var (postStatus, postCalled, _, _) = await InvokePipelineAsync(rmaCfg, "POST", "/api/v1/product-service-cases", canaryUser);
        Assert.False(postCalled);
        Assert.Equal(503, postStatus);
    }
}

[Collection("PostgreSQL")]
public sealed class MaintenanceBarrierIntegrationTests(PilotFixture f)
{
    private const string DeadDbConnection = "Host=127.0.0.1;Port=1;Database=nologin_test;Username=nologin;Password=invalid;Timeout=1";

    [Fact]
    public async Task ClosedModeRejectsAllCallersWithZeroDbQueriesAndReturnsBootstrapReadiness()
    {
        var futureExpiry = DateTimeOffset.UtcNow.AddHours(1).ToString("O");
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = DeadDbConnection,
                ["MaintenanceBarrier:Mode"] = "closed",
                ["MaintenanceBarrier:ExpiresAt"] = futureExpiry
            }));
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });

        // F-01 bootstrap readiness: 200 maintenance_bootstrap without opening PostgreSQL.
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var readyJson = await ready.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("maintenance_bootstrap", readyJson.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);

        // F-18: anonymous, invalid-token, valid-shaped token, and trailing-slash login all return 503 maintenance_barrier
        // with full security headers and zero DB queries (DeadDbConnection would otherwise throw 500 if SessionAuth ran).
        var requests = new[]
        {
            new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"),
            CreateBearerRequest(HttpMethod.Get, "/api/v1/auth/me", "invalid-token-value"),
            CreateBearerRequest(HttpMethod.Get, "/api/v1/tickets", new string('A', 64)),
            new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login/") { Content = JsonContent.Create(new { username = "x", password = "y" }) }
        };

        foreach (var req in requests)
        {
            using var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-referrer", res.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal(RenderIngress.PermissionsPolicy, res.Headers.GetValues("Permissions-Policy").Single());
            Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
            var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("maintenance_barrier", problem.GetProperty("code").GetString());
        }
    }

    [Theory]
    [InlineData("off", "2099-01-01T00:00:00Z")]
    [InlineData("canary", "2099-01-01T00:00:00Z")]
    [InlineData("closed", "2020-01-01T00:00:00Z")]
    public async Task ExpiredClosedCanaryAndOffRequireRealDatabaseConnectivityForHealthReady(string mode, string expiresAt)
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = DeadDbConnection,
                ["MaintenanceBarrier:Mode"] = mode,
                ["MaintenanceBarrier:ExpiresAt"] = expiresAt
            }));
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task CanaryModeAllowsOnlyConfiguredCanaryAccountTicketAndOperationEndToEnd()
    {
        using var requester = f.Client(f.RequesterId);
        using var supervisor = f.Client(f.SupervisorId);
        var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tickets")
        {
            Content = JsonContent.Create(new { title = "Canary target", description = "Synthetic canary ticket" })
        };
        create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var created = await requester.SendAsync(create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ticketId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var assign = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tickets/{ticketId}/assign")
        {
            Content = JsonContent.Create(new { technicianId = f.TechnicianId })
        };
        assign.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        assign.Headers.TryAddWithoutValidation("If-Match", created.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await supervisor.SendAsync(assign)).StatusCode);

        string techUsername;
        using (var scope = f.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            techUsername = (await users.FindByIdAsync(f.TechnicianId.ToString()))!.UserName!;
        }

        using var canaryApp = f.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MaintenanceBarrier:Mode"] = "canary",
                ["MaintenanceBarrier:ExpiresAt"] = DateTimeOffset.UtcNow.AddHours(1).ToString("O"),
                ["MaintenanceBarrier:CanaryAccounts"] = techUsername,
                ["MaintenanceBarrier:CanaryTicketIds"] = ticketId.ToString("D"),
                ["MaintenanceBarrier:AllowedOperations"] = "read_ticket"
            }));
        });

        using var techTokenSource = f.Client(f.TechnicianId);
        using var otherTokenSource = f.Client(f.OtherId);
        using var canaryClient = canaryApp.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

        // Health ready requires real DB in canary mode and returns "ready" (not "maintenance_bootstrap").
        var ready = await canaryClient.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("ready", (await ready.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // Canary technician can read canary ticket.
        using var allowedReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tickets/{ticketId}");
        allowedReq.Headers.Authorization = techTokenSource.DefaultRequestHeaders.Authorization;
        Assert.Equal(HttpStatusCode.OK, (await canaryClient.SendAsync(allowedReq)).StatusCode);

        // Canary technician cannot write worklog when only read_ticket is allowed.
        using var disallowedOp = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tickets/{ticketId}/worklogs")
        {
            Content = JsonContent.Create(new { text = "blocked" })
        };
        disallowedOp.Headers.Authorization = techTokenSource.DefaultRequestHeaders.Authorization;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await canaryClient.SendAsync(disallowedOp)).StatusCode);

        // Non-canary authenticated user gets 503 maintenance_barrier.
        using var nonCanary = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tickets/{ticketId}");
        nonCanary.Headers.Authorization = otherTokenSource.DefaultRequestHeaders.Authorization;
        var nonCanaryRes = await canaryClient.SendAsync(nonCanary);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, nonCanaryRes.StatusCode);
        Assert.Equal("maintenance_barrier", (await nonCanaryRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Login with or without trailing slash is rejected with 503 maintenance_barrier.
        var loginRes = await canaryClient.PostAsJsonAsync("/api/v1/auth/login/", new { username = techUsername, password = PilotFixture.Password });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, loginRes.StatusCode);
    }

    private static HttpRequestMessage CreateBearerRequest(HttpMethod method, string path, string token)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }
}
