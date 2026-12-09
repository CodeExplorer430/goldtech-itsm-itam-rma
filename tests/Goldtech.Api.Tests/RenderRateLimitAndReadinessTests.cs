using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class ReadinessProbeTests
{
    private sealed class SteppingTimeProvider : TimeProvider
    {
        private long _ticks = TimeSpan.FromMinutes(10).Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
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
}

[Collection("PostgreSQL")]
public sealed class RenderRateLimitTests : IDisposable
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("goldtech-rl-test-").FullName;
    private readonly Dictionary<string, string?> _previousEnvironment = new();

    private WebApplicationFactory<Program> CreateApp(string? host = "rl-staging.example")
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<title>Goldtech portal test</title>");
        File.WriteAllText(Path.Combine(_webRoot, "client.js"), "document.title = 'Goldtech';");
        if (host is not null) SetEnvironment("RenderIngress__Host", host);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseWebRoot(_webRoot);
        });
    }

    private static HttpClient Client(WebApplicationFactory<Program> app, string host = "rl-staging.example")
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{host}"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        return client;
    }

    [Fact]
    public async Task HealthRouteIsRateLimitedWithoutBlockingAnonApiBucket()
    {
        using var app = CreateApp();
        using var client = Client(app);
        for (var i = 0; i < RenderIngress.HealthRequestsPerMinute; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/csrf")).StatusCode);
    }

    [Fact]
    public async Task PortalStaticAndApiRoutesAreThrottledIndependently()
    {
        using var app = CreateApp();
        using var client = Client(app);

        for (var i = 0; i < RenderIngress.PortalRequestsPerMinute; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/client.js")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/client.js")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/csrf")).StatusCode);
    }

    [Fact]
    public async Task ApiLimiterCannotBeBypassedByFakeCredentialsAndCoversNonPostLoginRequests()
    {
        using var app = CreateApp();
        using var client = Client(app);

        for (var i = 0; i < RenderIngress.ApiRequestsPerMinute; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, i == 0 ? "/api/v1/auth/login" : "/api/v1/tickets");
            if (i % 2 == 1) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-token");
            var res = await client.SendAsync(req);
            var expected = i == 0 ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized;
            Assert.Equal(expected, res.StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/login");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);

        using var postLogin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(postLogin)).StatusCode);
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
