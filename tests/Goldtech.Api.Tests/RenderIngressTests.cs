using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("Render ingress")]
public sealed class RenderIngressTests : IDisposable
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("goldtech-render-test-").FullName;

    private readonly Dictionary<string, string?> _previousEnvironment = new();

    private WebApplicationFactory<Program> CreateApp(bool verifiedProxy = true)
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<title>Goldtech portal test</title>");
        File.WriteAllText(Path.Combine(_webRoot, "client.js"), "document.title = 'Goldtech';");

        SetEnvironment("RenderIngress__Host", "staging.example");
        SetEnvironment("RenderIngress__ProxyAddress", verifiedProxy ? "192.0.2.2" : "192.0.2.3");
        SetEnvironment("AllowedHosts", "staging.example");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseWebRoot(_webRoot);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = "Host=localhost;Database=unused_test"
            }));
        });
    }

    private static async Task<HttpResponseMessage> Send(
        WebApplicationFactory<Program> app, string path, string host, string? forwardedScheme = "https", string? method = null,
        string clientAddress = "198.51.100.9", string prefixAddress = "203.0.113.4", string? json = null)
    {
        // TestServer starts with the transport settings, then runs the full app pipeline.
        var response = await app.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.2");
            context.Request.Scheme = "http";
            context.Request.Host = new(host);
            context.Request.Path = path;
            context.Request.Method = method ?? "GET";
            context.Request.Headers["X-Forwarded-Host"] = "untrusted.example";
            context.Request.Headers["X-Forwarded-For"] = $"{prefixAddress}, {clientAddress}";
            if (json is not null)
            {
                var body = Encoding.UTF8.GetBytes(json);
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = body.Length;
                context.Request.Body = new MemoryStream(body);
            }
            if (forwardedScheme is not null)
                context.Request.Headers["X-Forwarded-Proto"] = forwardedScheme;
        });
        var result = new HttpResponseMessage((HttpStatusCode)response.Response.StatusCode);
        result.Content = new StreamContent(response.Response.Body);
        foreach (var header in response.Response.Headers)
            if (!result.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                result.Content.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        return result;
    }

    [Theory]
    [InlineData("/", "Goldtech portal test")]
    [InlineData("/tickets/assigned", "Goldtech portal test")]
    [InlineData("/client.js", "document.title")]
    public async Task ServesPortalAndStaticFilesBehindVerifiedIngress(string route, string expected)
    {
        using var app = CreateApp();
        using var response = await Send(app, route, "staging.example");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/api/v1/missing", "GET")]
    [InlineData("/health/missing", "GET")]
    [InlineData("/openapi/v1.json", "GET")]
    [InlineData("/missing.js", "GET")]
    [InlineData("/tickets/assigned", "POST")]
    public async Task NonPortalRequestsDoNotFallBackToIndex(string route, string method)
    {
        using var app = CreateApp();
        using var response = await Send(app, route, "staging.example", method: method);
        Assert.False(response.IsSuccessStatusCode);
        Assert.DoesNotContain("Goldtech portal test", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false, "staging.example", "https")]
    [InlineData(true, "staging.example:9999", "https")]
    [InlineData(true, "staging.example", "http")]
    [InlineData(true, "staging.example", "http, https")]
    [InlineData(true, "staging.example", null)]
    public async Task IngressRequiresCanonicalRawHostTrustedPeerAndHttps(bool verifiedProxy, string host, string? forwardedScheme)
    {
        using var app = CreateApp(verifiedProxy);
        using var response = await Send(app, "/", host, forwardedScheme);
        Assert.Equal(421, (int)response.StatusCode);
    }

    [Fact]
    public async Task HealthAndApiRoutesKeepTheirResponseTypes()
    {
        using var app = CreateApp();
        using var health = await Send(app, "/health/live", "staging.example");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("application/json", health.Content.Headers.ContentType?.MediaType);
        using var api = await Send(app, "/api/v1/tickets", "staging.example");
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
    }

    [Fact]
    public async Task ForwardedHostCannotReplaceTheCanonicalRawHost()
    {
        using var app = CreateApp();
        using var response = await Send(app, "/", "untrusted.example");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task LoginLimiterUsesAuthoritativeClientAddress()
    {
        using var app = CreateApp();

        async Task<HttpStatusCode> Login(string clientAddress, string prefixAddress)
        {
            using var response = await Send(app, "/api/v1/auth/login", "staging.example", method: "POST",
                clientAddress: clientAddress, prefixAddress: prefixAddress, json: "{}");
            return response.StatusCode;
        }

        for (var request = 0; request < 10; request++)
            Assert.Equal(HttpStatusCode.BadRequest, await Login("198.51.100.9", $"203.0.113.{request + 1}"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await Login("198.51.100.9", "203.0.113.20"));
        Assert.Equal(HttpStatusCode.BadRequest, await Login("198.51.100.10", "203.0.113.20"));
    }

    private void SetEnvironment(string name, string value)
    {
        _previousEnvironment.Add(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _previousEnvironment)
            Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(_webRoot, recursive: true);
    }
}

[CollectionDefinition("Render ingress", DisableParallelization = true)]
public sealed class RenderIngressCollection;
