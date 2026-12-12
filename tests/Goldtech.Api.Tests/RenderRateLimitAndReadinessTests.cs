using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class ReadinessProbeTests
{
    private sealed class SteppingTimeProvider(DateTimeOffset? initialUtcNow = null) : TimeProvider
    {
        private long _ticks = TimeSpan.FromMinutes(10).Ticks;
        private DateTimeOffset _utcNow = initialUtcNow ?? new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta)
        {
            _ticks += delta.Ticks;
            _utcNow += delta;
        }
        public override long GetTimestamp() => _ticks;
    }

    private sealed class NullScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new NotSupportedException();
    }

    [Fact]
    public async Task ConcurrentReadyChecksCoalesceAndCacheForReadyTtl()
    {
        var time = new SteppingTimeProvider();
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var probe = new ReadinessProbe(new NullScopeFactory(), time, async _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.TrySetResult();
                await release.Task;
            }
            return true;
        });

        var concurrent = Enumerable.Range(0, 8).Select(_ => probe.IsReadyAsync(CancellationToken.None)).ToArray();
        await started.Task;
        release.SetResult();
        var results = await Task.WhenAll(concurrent);
        Assert.All(results, Assert.True);
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromSeconds(9));
        Assert.True(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task FailedProbeBacksOffBrieflyAndRecoversAfterUnreadyTtl()
    {
        var time = new SteppingTimeProvider();
        var calls = 0;
        var healthy = false;
        using var probe = new ReadinessProbe(new NullScopeFactory(), time, _ =>
        {
            var count = Interlocked.Increment(ref calls);
            if (count == 1) throw new InvalidOperationException("simulated outage");
            return Task.FromResult(healthy);
        });

        Assert.False(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(1, calls);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(1, calls);

        healthy = true;
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(await probe.IsReadyAsync(CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ClosedUnexpiredBarrierReturnsMaintenanceBootstrapWithoutTouchingDatabase()
    {
        var time = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero));
        var calls = 0;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MaintenanceBarrier:Mode"] = "closed",
            ["MaintenanceBarrier:ExpiresAt"] = "2026-12-12T05:10:00Z"
        }).Build();

        using var probe = new ReadinessProbe(new NullScopeFactory(), time, _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(false);
        }, config);

        Assert.Equal(ReadinessStatus.MaintenanceBootstrap, await probe.CheckAsync(CancellationToken.None));
        Assert.Equal(0, calls);

        // Once the barrier expires, readiness immediately requires a real DB probe without stale bootstrap caching.
        time.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(ReadinessStatus.Unready, await probe.CheckAsync(CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("off", "2026-12-12T05:30:00Z")]
    [InlineData("canary", "2026-12-12T05:30:00Z")]
    [InlineData("closed", "2026-12-12T04:59:59Z")]
    [InlineData("closed", "not-a-timestamp")]
    [InlineData("unknown", "2026-12-12T05:30:00Z")]
    public async Task NonBootstrapBarrierModesRequireRealDatabaseProbe(string mode, string expiresAt)
    {
        var time = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero));
        var calls = 0;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MaintenanceBarrier:Mode"] = mode,
            ["MaintenanceBarrier:ExpiresAt"] = expiresAt
        }).Build();

        using var probe = new ReadinessProbe(new NullScopeFactory(), time, _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(false);
        }, config);

        Assert.Equal(ReadinessStatus.Unready, await probe.CheckAsync(CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void HealthcheckTimeoutExceedsReadinessProbeTimeout()
    {
        Assert.True(ReadinessProbe.HealthcheckTimeout >= TimeSpan.FromSeconds(6));
        Assert.True(ReadinessProbe.HealthcheckTimeout >= ReadinessProbe.ProbeTimeout);
    }

    [Fact]
    public void ActiveSessionRateLimitIndexBoundsEntriesAndEvictsExpired()
    {
        var time = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero));
        var index = new ActiveSessionRateLimitIndex(time);
        var soon = time.GetUtcNow().AddMinutes(1);
        var later = time.GetUtcNow().AddHours(1);

        index.Track("soon-token", soon);
        Assert.True(index.IsKnownActive("soon-token"));

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(index.IsKnownActive("soon-token"));

        for (var i = 0; i < ActiveSessionRateLimitIndex.MaxEntries + 25; i++)
            index.Track($"token-{i}", later.AddSeconds(i));

        Assert.True(index.Count <= ActiveSessionRateLimitIndex.MaxEntries);
        var newest = $"token-{ActiveSessionRateLimitIndex.MaxEntries + 24}";
        Assert.True(index.IsKnownActive(newest));
        index.Remove(newest);
        Assert.False(index.IsKnownActive(newest));
    }
}

[Collection("PostgreSQL")]
public sealed class RenderRateLimitTests(PilotFixture f) : IDisposable
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("goldtech-rl-test-").FullName;
    private readonly Dictionary<string, string?> _previousEnvironment = new();

    private WebApplicationFactory<Program> CreateApp(string? host = "rl-staging.example", Dictionary<string, string?>? extraConfig = null)
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<title>Goldtech portal test</title>");
        File.WriteAllText(Path.Combine(_webRoot, "client.js"), "document.title = 'Goldtech';");
        if (host is not null) SetEnvironment("RenderIngress__Host", host);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseWebRoot(_webRoot);
            if (extraConfig is not null)
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(extraConfig));
        });
    }

    private static HttpClient Client(WebApplicationFactory<Program> app, string host = "rl-staging.example", string? proto = "https")
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{host}"), AllowAutoRedirect = false, HandleCookies = false });
        if (proto is not null) client.DefaultRequestHeaders.Add("X-Forwarded-Proto", proto);
        return client;
    }

    private async Task<string> SignInFreshUser(HttpClient client)
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"rl-user-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, "Requester")).Succeeded);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = user.UserName, password = PilotFixture.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task AssertRateLimitedProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Retry-After", out var values));
        var retryAfter = Assert.Single(values);
        Assert.True(int.TryParse(retryAfter, out var seconds) && seconds > 0, $"Invalid Retry-After header: {retryAfter}");
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(429, doc.GetProperty("status").GetInt32());
        Assert.Equal("rate_limited", doc.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ExactHealthProbesAreExemptAndHealthJunkFloodCannotStarveProbes()
    {
        using var app = CreateApp();
        using var httpsClient = Client(app);
        using var probeClient = Client(app, proto: null);

        var junk429s = 0;
        for (var i = 0; i < 120; i++)
        {
            using var junk = await httpsClient.GetAsync($"/health/junk-{i}");
            if (junk.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (junk429s == 0) await AssertRateLimitedProblemAsync(junk);
                junk429s++;
            }
            else
            {
                Assert.Equal(HttpStatusCode.NotFound, junk.StatusCode);
            }
        }
        Assert.True(junk429s > 0, "Expected unmatched /health/<junk> flood to be rate-limited.");

        // 120+ /health/live requests and /health/ready probes must never be starved by /health/junk or /health/live floods.
        for (var i = 0; i < 120; i++)
            Assert.Equal(HttpStatusCode.OK, (await probeClient.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await probeClient.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await httpsClient.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await httpsClient.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task PortalStaticAndApiRoutesAreThrottledIndependently()
    {
        using var app = CreateApp();
        using var client = Client(app);

        for (var i = 0; i < RenderIngress.PortalRequestsPerMinute; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/client.js")).StatusCode);
        await AssertRateLimitedProblemAsync(await client.GetAsync("/client.js"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/csrf")).StatusCode);
    }

    [Fact]
    public async Task AnonymousApiFloodCannotExhaustAuthenticatedApiUsers()
    {
        using var app = CreateApp();
        using var anonClient = Client(app);
        using var authClient = Client(app);
        var token = await SignInFreshUser(authClient);
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        for (var i = 0; i < RenderIngress.AnonymousApiRequestsPerMinute; i++)
        {
            var path = i % 2 == 0 ? "/api/v1/nonexistent" : "/api/v1/tickets";
            var res = await anonClient.GetAsync(path);
            Assert.Equal(i % 2 == 0 ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized, res.StatusCode);
        }

        await AssertRateLimitedProblemAsync(await anonClient.GetAsync("/api/v1/nonexistent"));

        // Authenticated user's API allowance must remain completely unaffected by the anonymous flood.
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/v1/tickets")).StatusCode);
    }

    [Fact]
    public async Task TrailingSlashLoginHitsLoginLimiterWithoutDrainingAuthenticatedApiBucket()
    {
        using var app = CreateApp();
        using var client = Client(app);
        using var authClient = Client(app);
        var token = await SignInFreshUser(authClient);
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // One login was already used by SignInFreshUser; exhaust the remaining permits using trailing-slash login path.
        for (var i = 1; i < RenderIngress.LoginsPerMinute; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login/")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(req)).StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login/")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        await AssertRateLimitedProblemAsync(await client.SendAsync(blocked));

        // Authenticated API traffic must still succeed.
        Assert.Equal(HttpStatusCode.OK, (await authClient.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task FakeBearerAndCookieFloodCannotStarveAuthenticatedApiUsersAndEvictsOnLogout()
    {
        using var app = CreateApp();
        using var floodClient = Client(app);
        using var bearerClient = Client(app);
        using var cookieClient = Client(app);

        var bearerToken = await SignInFreshUser(bearerClient);
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        // Also sign in a cookie-authenticated user to prove cookie sessions survive fake-cookie floods too.
        using (var scope = f.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var cookieUser = new User { Id = Guid.NewGuid(), UserName = $"rl-cookie-{Guid.NewGuid():N}" };
            Assert.True((await users.CreateAsync(cookieUser, PilotFixture.Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(cookieUser, "Requester")).Succeeded);
            cookieClient.DefaultRequestHeaders.Add("Origin", "https://rl-staging.example");
            var cookieLogin = await cookieClient.PostAsJsonAsync("/api/v1/auth/login", new { username = cookieUser.UserName, password = PilotFixture.Password, useCookies = true });
            Assert.Equal(HttpStatusCode.OK, cookieLogin.StatusCode);
            var sessionCookie = cookieLogin.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-Goldtech=", StringComparison.Ordinal)).Split(';')[0];
            cookieClient.DefaultRequestHeaders.Add("Cookie", sessionCookie);
        }

        // Send 150 random fake Bearer + 150 random fake cookie requests (300 total > 240).
        var saw429 = false;
        for (var i = 0; i < 300; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, i == 0 ? "/api/v1/auth/login" : "/api/v1/tickets");
            if (i % 2 == 0)
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"fake-bearer-{Guid.NewGuid():N}");
            else
                req.Headers.Add("Cookie", $"__Host-Goldtech=fake-cookie-{Guid.NewGuid():N}");
            using var res = await floodClient.SendAsync(req);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (!saw429) await AssertRateLimitedProblemAsync(res);
                saw429 = true;
            }
            else
            {
                Assert.Equal(i == 0 ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized, res.StatusCode);
            }
        }
        Assert.True(saw429, "Expected fake credential flood to hit anonymous rate limit.");

        // Both legitimate signed-in users remain completely unstarved.
        Assert.Equal(HttpStatusCode.OK, (await bearerClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bearerClient.GetAsync("/api/v1/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cookieClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cookieClient.GetAsync("/api/v1/tickets")).StatusCode);

        // Logging out immediately evicts the revoked session hash back into the exhausted anonymous bucket.
        Assert.Equal(HttpStatusCode.NoContent, (await bearerClient.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        await AssertRateLimitedProblemAsync(await bearerClient.GetAsync("/api/v1/auth/me"));

        // POST /api/v1/auth/login remains isolated in its dedicated login window.
        using var postLogin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await floodClient.SendAsync(postLogin)).StatusCode);
    }

    [Fact]
    public async Task MultiSlashLoginAndHealthPathsDoNotBypassRateLimitingOrHttps()
    {
        using var app = CreateApp();
        using var plainHttpClient = Client(app, proto: null);
        using var httpsClient = Client(app);

        // Multi-slash health paths are NOT valid platform probes: plain HTTP must be rejected with 421.
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await plainHttpClient.GetAsync("/health/live//")).StatusCode);
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await plainHttpClient.GetAsync("/health/ready//")).StatusCode);

        // Multi-slash POST /api/v1/auth/login// and GET /health/ready// must NOT bypass rate limiting.
        var sawLoginMultiSlash429 = false;
        var sawHealthMultiSlash429 = false;
        for (var i = 0; i < RenderIngress.AnonymousApiRequestsPerMinute + 10; i++)
        {
            if (i % 2 == 0)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login//")
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                };
                using var res = await httpsClient.SendAsync(req);
                if (res.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    if (!sawLoginMultiSlash429) await AssertRateLimitedProblemAsync(res);
                    sawLoginMultiSlash429 = true;
                }
                else
                {
                    Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
                }
            }
            else
            {
                using var res = await httpsClient.GetAsync("/health/ready//");
                if (res.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    if (!sawHealthMultiSlash429) await AssertRateLimitedProblemAsync(res);
                    sawHealthMultiSlash429 = true;
                }
                else
                {
                    Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
                }
            }
        }
        Assert.True(sawLoginMultiSlash429, "Expected POST /api/v1/auth/login// to be rate-limited.");
        Assert.True(sawHealthMultiSlash429, "Expected GET /health/ready// to be rate-limited.");

        // Exact health probes stay unaffected.
        Assert.Equal(HttpStatusCode.OK, (await plainHttpClient.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await plainHttpClient.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task PostAuthPerUserAiReportAndGlobalCapsEnforceIsolationWithRetryAfter()
    {
        using var app = CreateApp(extraConfig: new Dictionary<string, string?>
        {
            ["RateLimits:AiPerUserPerMinute"] = "2",
            ["RateLimits:ReportsPerUserPerMinute"] = "2",
            ["RateLimits:AuthenticatedUserPerMinute"] = "5",
            ["RateLimits:GlobalAuthenticatedPerMinute"] = "7"
        });
        using var userA = Client(app);
        using var userB = Client(app);
        userA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await SignInFreshUser(userA));
        userB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await SignInFreshUser(userB));

        // Tighter AI bucket per user (2/min): userA hits 429 on 3rd AI call, userB still succeeds.
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await userA.GetAsync("/api/v1/ai/capabilities")).StatusCode);
        await AssertRateLimitedProblemAsync(await userA.GetAsync("/api/v1/ai/capabilities"));
        Assert.Equal(HttpStatusCode.OK, (await userB.GetAsync("/api/v1/ai/capabilities")).StatusCode);

        // Tighter report bucket per user (2/min): userA hits 429 on 3rd report path call.
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await userA.GetAsync($"/api/v1/assets/{Guid.NewGuid()}/technical-report")).StatusCode);
        await AssertRateLimitedProblemAsync(await userA.GetAsync($"/api/v1/assets/{Guid.NewGuid()}/technical-report"));

        // Per-user cap (5/min): userA has used 4 permits so far (2 AI + 2 report); 1 more succeeds, next gets 429.
        Assert.Equal(HttpStatusCode.OK, (await userA.GetAsync("/api/v1/auth/me")).StatusCode);
        await AssertRateLimitedProblemAsync(await userA.GetAsync("/api/v1/auth/me"));

        // Global authenticated cap (7/min): userA used 5, userB used 1 -> userB gets 1 more, then hits global cap 429.
        Assert.Equal(HttpStatusCode.OK, (await userB.GetAsync("/api/v1/auth/me")).StatusCode);
        await AssertRateLimitedProblemAsync(await userB.GetAsync("/api/v1/auth/me"));
    }

    private void SetEnvironment(string name, string value)
    {
        _previousEnvironment.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _previousEnvironment)
            Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(_webRoot, recursive: true);
    }
}
