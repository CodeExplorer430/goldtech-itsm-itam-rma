using System.Net;
using Goldtech.Api;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Goldtech.Api.Tests;

public class ProxyTests
{
    [Theory]
    [InlineData("192.0.2.2", "staging.example", "https", "staging.example")]
    [InlineData("192.0.2.3", "staging.example", "http", "api:8080")]
    [InlineData("127.0.0.1", "staging.example", "http", "api:8080")]
    [InlineData("192.0.2.2", "evil.example", "https", "api:8080")]
    public async Task OnlyExactProxyAndAllowedHostAreForwarded(string peer, string host, string scheme, string expectedHost)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = "192.0.2.2",
            ["StagingProxy:Host"] = "staging.example"
        }).Build();
        var options = StagingProxy.CreateOptions(config);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http"; context.Request.Host = new HostString("api:8080");
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = host;
        using var logger = LoggerFactory.Create(_ => { });
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, logger, Options.Create(options)).Invoke(context);
        Assert.Equal(scheme, context.Request.Scheme);
        Assert.Equal(expectedHost, context.Request.Host.Value);
    }

    [Theory]
    [InlineData("192.0.2.2", "203.0.113.50", "203.0.113.50")]
    [InlineData("192.0.2.2", "198.51.100.9, 203.0.113.50", "203.0.113.50")]
    [InlineData("192.0.2.3", "203.0.113.50", "192.0.2.3")]
    public async Task SingleHopXForwardedForIsTrustedOnlyFromKnownProxyAndIgnoresSpoofedHeaders(string peer, string xff, string expectedRemoteIp)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = "192.0.2.2",
            ["StagingProxy:Host"] = "staging.example"
        }).Build();
        var options = StagingProxy.CreateOptions(config);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("api:8080");
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = "staging.example";
        context.Request.Headers["X-Forwarded-For"] = xff;
        context.Request.Headers["X-Real-IP"] = "198.51.100.77";
        context.Request.Headers["True-Client-IP"] = "198.51.100.88";

        using var logger = LoggerFactory.Create(_ => { });
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, logger, Options.Create(options)).Invoke(context);

        Assert.Equal(IPAddress.Parse(expectedRemoteIp), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public void PortIsExcludedFromFrameworkHostAllowlist()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = "192.0.2.2",
            ["StagingProxy:Host"] = "localhost:3000"
        }).Build();
        Assert.Equal(new[] { "localhost" }, StagingProxy.CreateOptions(config).AllowedHosts);
    }

    [Fact]
    public void PeerAddressNormalizationMasksIpv6To64MapsIpv4MappedIpv6AndBoundsStripes()
    {
        var ipv6A = IPAddress.Parse("2001:db8:abcd:0012::1");
        var ipv6B = IPAddress.Parse("2001:db8:abcd:0012:ffff:ffff:ffff:ffff");
        var ipv6OtherPrefix = IPAddress.Parse("2001:db8:abcd:0013::1");

        Assert.Equal("2001:db8:abcd:12::/64", ApiRateLimiting.NormalizePeerAddress(ipv6A));
        Assert.Equal(ApiRateLimiting.NormalizePeerAddress(ipv6A), ApiRateLimiting.NormalizePeerAddress(ipv6B));
        Assert.Equal(ApiRateLimiting.PeerPartitionKey("login", ipv6A), ApiRateLimiting.PeerPartitionKey("login", ipv6B));
        Assert.Equal("2001:db8:abcd:13::/64", ApiRateLimiting.NormalizePeerAddress(ipv6OtherPrefix));

        var ipv4 = IPAddress.Parse("203.0.113.10");
        var ipv4Mapped = IPAddress.Parse("::ffff:203.0.113.10");
        Assert.Equal("203.0.113.10", ApiRateLimiting.NormalizePeerAddress(ipv4));
        Assert.Equal("203.0.113.10", ApiRateLimiting.NormalizePeerAddress(ipv4Mapped));
        Assert.Equal(ApiRateLimiting.PeerPartitionKey("anon", ipv4), ApiRateLimiting.PeerPartitionKey("anon", ipv4Mapped));
        Assert.Equal("unknown", ApiRateLimiting.NormalizePeerAddress(null));

        // Rotating 10,000 distinct IPv4 and IPv6 /64 peers stays strictly bounded by PeerRateLimitStripes (4096).
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 5000; i++)
        {
            var v4 = IPAddress.Parse($"198.51.{i / 256}.{i % 256}");
            var v6 = IPAddress.Parse($"2001:db8:{i / 256:x}:{i % 256:x}::1");
            Assert.InRange(ApiRateLimiting.PeerStripe("anon", v4), 0, ApiRateLimiting.PeerRateLimitStripes - 1);
            Assert.InRange(ApiRateLimiting.PeerStripe("anon", v6), 0, ApiRateLimiting.PeerRateLimitStripes - 1);
            keys.Add(ApiRateLimiting.PeerPartitionKey("anon", v4));
            keys.Add(ApiRateLimiting.PeerPartitionKey("anon", v6));
        }
        Assert.True(keys.Count <= ApiRateLimiting.PeerRateLimitStripes);
    }

    [Theory]
    [InlineData("", "staging.example")]
    [InlineData("192.0.2.2", "*")]
    [InlineData("192.0.2.2", "https://staging.example")]
    public void InvalidTrustConfigurationFailsClosed(string address, string host)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = address,
            ["StagingProxy:Host"] = host
        }).Build();
        Assert.Throws<InvalidOperationException>(() => StagingProxy.CreateOptions(config));
    }
}

[Collection("PostgreSQL")]
public sealed class StagingProxyRateLimitTests : IDisposable
{
    private readonly Dictionary<string, string?> _previousEnvironment = new();

    private void SetEnvironment(string name, string value)
    {
        _previousEnvironment.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _previousEnvironment)
            Environment.SetEnvironmentVariable(name, value);
    }

    [Fact]
    public async Task StagingProxyPartitionsLoginRateLimitBySingleHopForwardedClientIp()
    {
        SetEnvironment("StagingProxy__Address", "192.0.2.2");
        SetEnvironment("StagingProxy__Host", "proxy.example");
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
        });

        async Task<(int Status, string Body, bool HasRetryAfter, bool IsHttps, IPAddress? RemoteIp)> Attempt(string forwardedFor)
        {
            var ctx = await app.Server.SendAsync(c =>
            {
                c.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.2");
                c.Request.Scheme = "http";
                c.Request.Host = new HostString("proxy.example");
                c.Request.Headers["X-Forwarded-Proto"] = "https";
                c.Request.Headers["X-Forwarded-Host"] = "proxy.example";
                c.Request.Headers["X-Forwarded-For"] = forwardedFor;
                var payload = "{\"username\":\"\",\"password\":\"\"}"u8.ToArray();
                c.Request.Method = "POST";
                c.Request.Path = "/api/v1/auth/login/";
                c.Request.ContentType = "application/json";
                c.Request.ContentLength = payload.Length;
                c.Request.Body = new MemoryStream(payload);
            });
            using var reader = new StreamReader(ctx.Response.Body);
            return (ctx.Response.StatusCode, await reader.ReadToEndAsync(), ctx.Response.Headers.ContainsKey("Retry-After"), ctx.Request.IsHttps, ctx.Connection.RemoteIpAddress);
        }

        // Spoofed left-hand IP rotates every attempt, but ForwardLimit=1 pins all 10 attempts to real client 203.0.113.10.
        for (var i = 0; i < 10; i++)
        {
            var (status, body, _, isHttps, remoteIp) = await Attempt($"198.51.100.{i}, 203.0.113.10");
            Assert.True(isHttps);
            Assert.Equal(IPAddress.Parse("203.0.113.10"), remoteIp);
            Assert.Equal(400, status);
            Assert.DoesNotContain("https_required", body);
        }

        var (blockedStatus, blockedBody, hasRetryAfter, blockedHttps, blockedIp) = await Attempt("198.51.100.99, 203.0.113.10");
        Assert.True(blockedHttps);
        Assert.Equal(IPAddress.Parse("203.0.113.10"), blockedIp);
        Assert.Equal(429, blockedStatus);
        Assert.True(hasRetryAfter);
        Assert.Contains("rate_limited", blockedBody);

        // Different real client behind the same proxy still gets its own login window.
        var (otherStatus, otherBody, _, otherHttps, otherIp) = await Attempt("203.0.113.11");
        Assert.True(otherHttps);
        Assert.Equal(IPAddress.Parse("203.0.113.11"), otherIp);
        Assert.Equal(400, otherStatus);
        Assert.DoesNotContain("https_required", otherBody);
    }
}
