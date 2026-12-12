using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Goldtech.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class RenderIngressTests(PilotFixture f) : IDisposable
{
    private const string Login = "/api/v1/auth/login";
    private readonly string _webRoot = Directory.CreateTempSubdirectory("goldtech-render-test-").FullName;
    private readonly Dictionary<string, string?> _previousEnvironment = new();

    // Every app gets its own login window; Program reads these before test configuration hooks run.
    private WebApplicationFactory<Program> CreateApp(string? host = "staging.example")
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

    // What the container receives: plain HTTP from the edge, which states the public scheme.
    private static HttpClient Client(WebApplicationFactory<Program> app, string? proto = "https", string host = "staging.example")
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{host}"), AllowAutoRedirect = false, HandleCookies = false });
        if (proto is not null) client.DefaultRequestHeaders.Add("X-Forwarded-Proto", proto);
        return client;
    }

    private static Task<HttpResponseMessage> SignIn(HttpClient client, string username, string password = PilotFixture.Password,
        bool useCookies = false, string? forwardedFor = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Login) { Content = JsonContent.Create(new { username, password, useCookies }) };
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }

    private async Task<string> NewUser()
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User { Id = Guid.NewGuid(), UserName = $"render-{Guid.NewGuid():N}" };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, "Requester")).Succeeded);
        return user.UserName;
    }

    [Theory]
    [InlineData("/", "Goldtech portal test")]
    [InlineData("/tickets/assigned", "Goldtech portal test")]
    [InlineData("/client.js", "document.title")]
    public async Task ServesPortalAndStaticFilesBehindIngress(string route, string expected)
    {
        using var app = CreateApp();
        using var response = await Client(app).GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        AssertBrowserProtections(response);
    }

    private static void AssertBrowserProtections(HttpResponseMessage response)
    {
        Assert.Equal("max-age=31536000", response.Headers.GetValues("Strict-Transport-Security").Single());
        Assert.Equal(RenderIngress.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(RenderIngress.PermissionsPolicy, response.Headers.GetValues("Permissions-Policy").Single());
    }

    [Fact]
    public async Task BrowserProtectionsCoverApiResponsesInRenderModeOnly()
    {
        using var outside = await f.Client().GetAsync("/api/v1/auth/me");
        Assert.False(outside.Headers.Contains("Strict-Transport-Security"));
        Assert.False(outside.Headers.Contains("Content-Security-Policy"));
        Assert.Equal("nosniff", outside.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", outside.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal(RenderIngress.PermissionsPolicy, outside.Headers.GetValues("Permissions-Policy").Single());
        using var app = CreateApp();
        using var response = await Client(app).GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertBrowserProtections(response);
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
        using var response = await Client(app).SendAsync(new HttpRequestMessage(new HttpMethod(method), route));
        Assert.False(response.IsSuccessStatusCode);
        Assert.DoesNotContain("Goldtech portal test", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("staging.example:9999", "https", 421)]
    [InlineData("untrusted.example", "https", 400)]
    [InlineData("staging.example", "http", 421)]
    [InlineData("staging.example", "http, https", 421)]
    [InlineData("staging.example", null, 421)]
    public async Task IngressRequiresExactHostAndSingleHttpsScheme(string host, string? proto, int expected)
    {
        using var app = CreateApp();
        foreach (var path in new[] { "/", "/api/v1/auth/me" })
        {
            var client = Client(app, proto, host);
            client.DefaultRequestHeaders.Add("X-Forwarded-Host", "staging.example");
            Assert.Equal(expected, (int)(await client.GetAsync(path)).StatusCode);
        }
    }

    [Fact]
    public async Task ClientAddressAndForwardingHeadersAreStrippedNotTrusted()
    {
        using var app = CreateApp();
        string[] spoofed = ["Forwarded", "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Port", "X-Forwarded-Prefix",
            "X-Original-Host", "X-Real-IP", "True-Client-IP", "CF-Connecting-IP", "X-Correlation-ID"];
        var peer = IPAddress.Parse("198.51.100.200");
        var context = await app.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = peer;
            c.Request.Scheme = "http";
            c.Request.Host = new HostString("staging.example");
            c.Request.Path = "/health/live";
            foreach (var name in spoofed) c.Request.Headers[name] = "203.0.113.7";
            c.Request.Headers["X-Forwarded-Proto"] = "https";
        });
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("https", context.Request.Scheme);
        Assert.Equal("staging.example", context.Request.Host.Value);
        Assert.Equal(peer, context.Connection.RemoteIpAddress);
        Assert.DoesNotContain(context.Request.Headers.Keys, key => key.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase));
        Assert.All(spoofed, name => Assert.False(context.Request.Headers.ContainsKey(name), name));
    }

    [Fact]
    public async Task HealthProbesNeedTheHostButNoForwardedHeaders()
    {
        using var app = CreateApp();
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            var response = await Client(app, proto: null).GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(app, proto: null, host: "10.0.0.5").GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task HealthcheckModeProbesTheRenderPortAndHost()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        SetEnvironment("RenderIngress__Host", "staging.example");
        SetEnvironment("PORT", ((IPEndPoint)listener.LocalEndpoint).Port.ToString());
        var probe = Task.Run(() => typeof(Program).Assembly.EntryPoint!.Invoke(null, [new[] { "--healthcheck" }]));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var connection = await listener.AcceptTcpClientAsync(timeout.Token);
            var buffer = new byte[4096];
            var request = Encoding.ASCII.GetString(buffer, 0, await connection.GetStream().ReadAsync(buffer, timeout.Token));
            await connection.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), timeout.Token);
            await probe;
            Assert.StartsWith("GET /health/ready ", request);
            Assert.Contains("\r\nHost: staging.example\r\n", request);
            Assert.DoesNotContain("X-Forwarded", request, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, Environment.ExitCode);
        }
        finally
        {
            await probe;
            Environment.ExitCode = 0;
        }
    }

    [Fact]
    public async Task CookieLoginAndAntiforgeryWorkThroughIngress()
    {
        using var app = CreateApp();
        var name = await NewUser();
        var client = Client(app);
        client.DefaultRequestHeaders.Add("Origin", "http://staging.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await SignIn(client, name, useCookies: true)).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://staging.example");
        var login = await SignIn(client, name, useCookies: true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var setCookie = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-Goldtech=", StringComparison.Ordinal));
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookie = setCookie.Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var ticket = new { title = "Ingress CSRF", description = "Synthetic ingress fixture" };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/tickets", ticket)).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", cookie + "; " + csrf.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/tickets", ticket)).StatusCode);
    }

    [Fact]
    public async Task BearerLoginAndLogoutWorkThroughIngress()
    {
        using var app = CreateApp();
        var client = Client(app);
        var login = await SignIn(client, await NewUser());
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task ManyUsersBehindOneProxyAreNotThrottledByThePerAddressLimit()
    {
        using var app = CreateApp();
        var client = Client(app);
        for (var user = 0; user < 12; user++)
            Assert.Equal(HttpStatusCode.OK, (await SignIn(client, await NewUser())).StatusCode);
    }

    [Fact]
    public async Task DistributedGuessingAgainstOneAccountLocksIt()
    {
        using var app = CreateApp();
        var client = Client(app);
        var name = await NewUser();
        for (var guess = 0; guess < 5; guess++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, name, "Synthetic!WrongPassword", forwardedFor: $"203.0.113.{guess}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, name, forwardedFor: "198.51.100.1")).StatusCode);
    }

    [Fact]
    public async Task LoginWindowIsGlobalSoSpoofedAddressesCannotResetIt()
    {
        using var app = CreateApp();
        var client = Client(app);
        for (var attempt = 0; attempt < 30; attempt++)
            Assert.Equal(HttpStatusCode.BadRequest, (await SignIn(client, "", forwardedFor: $"203.0.113.{attempt}")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignIn(client, "", forwardedFor: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(app, proto: null).GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task WithoutRenderIngressTheLoginLimitStaysPerPeerAddress()
    {
        using var app = CreateApp(host: null);
        async Task<int> Attempt(string peer) => (await app.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            c.Request.Scheme = "https";
            c.Request.Host = new HostString("localhost");
            c.Request.Method = "POST";
            c.Request.Path = Login;
            c.Request.ContentType = "application/json";
            c.Request.ContentLength = 2;
            c.Request.Body = new MemoryStream("{}"u8.ToArray());
        })).Response.StatusCode;
        for (var attempt = 0; attempt < 10; attempt++) Assert.Equal(400, await Attempt("192.0.2.10"));
        Assert.Equal(429, await Attempt("192.0.2.10"));
        Assert.Equal(400, await Attempt("192.0.2.11"));
    }

    [Theory]
    [InlineData("RenderIngress__Host", "*")]
    [InlineData("RenderIngress__Host", "*.example")]
    [InlineData("RenderIngress__Host", "https://staging.example")]
    [InlineData("RenderIngress__Host", "staging.example:443")]
    [InlineData("RenderIngress__Host", "192.0.2.1")]
    [InlineData("RenderIngress__Other", "no host at all")]
    [InlineData("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "true")]
    [InlineData("DOTNET_FORWARDEDHEADERS_ENABLED", "true")]
    [InlineData("StagingProxy__Address", "192.0.2.2")]
    public void UnsafeStartupConfigurationFailsClosed(string name, string value)
    {
        if (name != "RenderIngress__Host" && name != "RenderIngress__Other") SetEnvironment("RenderIngress__Host", "staging.example");
        if (name == "StagingProxy__Address") SetEnvironment("StagingProxy__Host", "staging.example");
        SetEnvironment(name, value);
        using var app = CreateApp(host: null);
        var error = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains("ingress", error.ToString(), StringComparison.OrdinalIgnoreCase);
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
