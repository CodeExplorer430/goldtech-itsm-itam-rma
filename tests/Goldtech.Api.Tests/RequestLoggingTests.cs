using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class RequestLoggingTests(PilotFixture f)
{
    private sealed record Entry(string Category, LogLevel Level, string Message, string State, string[] Scopes);
    private sealed class Capture : ILoggerProvider, ISupportExternalScope
    {
        public ConcurrentQueue<Entry> Entries { get; } = new();
        public IExternalScopeProvider Scopes { get; private set; } = new LoggerExternalScopeProvider();
        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => Scopes = scopeProvider;
        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
        public void Dispose() { }
        private sealed class Logger(Capture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.Scopes.Push(state);
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var scopes = new List<string>();
                owner.Scopes.ForEachScope((scope, list) => list.Add(JsonSerializer.Serialize(scope)), scopes);
                var structured = state is IEnumerable<KeyValuePair<string, object?>> properties ? JsonSerializer.Serialize(properties.ToDictionary(p => p.Key, p => p.Value)) : JsonSerializer.Serialize(state);
                owner.Entries.Enqueue(new Entry(category, level, formatter(state, exception), structured, scopes.ToArray()));
            }
        }
    }
    private HttpClient Client(WebApplicationFactory<Program> host, Guid? actor)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var authorized = f.Client(actor); client.DefaultRequestHeaders.Authorization = authorized.DefaultRequestHeaders.Authorization;
        return client;
    }
    [Fact]
    public async Task ActualQrRequestsLogOnlyStaticRouteStatusMethodAndServerCorrelation()
    {
        var capture = new Capture();
        using var host = f.WithWebHostBuilder(b => b.ConfigureLogging(l => { l.SetMinimumLevel(LogLevel.Information); l.AddProvider(capture); l.AddFilter<Capture>("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Trace); }));
        using var admin = Client(host, f.AssetAdminId); using var other = Client(host, f.OtherId); using var anonymous = Client(host, null);
        var bodyMarker = "PRIVATE-BODY-" + Guid.NewGuid().ToString("N");
        var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assets") { Content = JsonContent.Create(new { description = bodyMarker, specifications = "Synthetic", condition = "Unknown", location = "Test lab" }) };
        create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var created = await admin.SendAsync(create); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var data = await created.Content.ReadFromJsonAsync<JsonElement>(); var token = data.GetProperty("qrToken").GetString()!;
        var querySecret = "PRIVATE-QUERY-" + Guid.NewGuid().ToString("N"); var callerCorrelation = "PRIVATE-CORRELATION-" + Guid.NewGuid().ToString("N");
        var url = "/api/v1/assets/qr/" + token + "?sourceText=" + querySecret;
        var request = new HttpRequestMessage(HttpMethod.Get, url); request.Headers.Add("X-Correlation-ID", callerCorrelation);
        var allowed = await admin.SendAsync(request); Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        var unknown = "PRIVATE-UNMATCHED-" + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/" + unknown + "?secret=" + querySecret)).StatusCode);
        var verbMarker = "PRIVATE-VERB-" + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.SendAsync(new HttpRequestMessage(new HttpMethod(verbMarker), url))).StatusCode);
        var all = JsonSerializer.Serialize(capture.Entries);
        Assert.DoesNotContain(verbMarker, all);
        foreach (var secret in new[] { token, querySecret, callerCorrelation, bodyMarker, unknown, admin.DefaultRequestHeaders.Authorization!.Parameter! }) Assert.DoesNotContain(secret, all);
        var requests = capture.Entries.Where(e => e.Category == "Goldtech.Requests").ToList();
        foreach (var status in new[] { 200, 401, 404 })
            Assert.Contains(requests, e => e.Message.Contains("/api/v1/assets/qr/{token}", StringComparison.Ordinal) && e.State.Contains($"\"StatusCode\":{status}", StringComparison.Ordinal));
        var correlation = allowed.Headers.GetValues("X-Correlation-ID").Single();
        Assert.Contains(requests, e => e.State.Contains(correlation, StringComparison.Ordinal) && e.State.Contains("\"Method\":\"GET\"", StringComparison.Ordinal));
        Assert.Contains(requests, e => e.Message.Contains("unmatched", StringComparison.Ordinal));
        Assert.Contains(requests, e => e.State.Contains("\"Method\":\"OTHER\"", StringComparison.Ordinal));
        Assert.DoesNotContain(capture.Entries, e => e.Category == "Microsoft.AspNetCore.Hosting.Diagnostics" && e.Level < LogLevel.Warning);
    }
    [Fact]
    public void TargetedHostingPrivacyPreservesWarningsAndOtherCategoryInformation()
    {
        var capture = new Capture();
        using var host = f.WithWebHostBuilder(b => b.ConfigureLogging(l => { l.SetMinimumLevel(LogLevel.Information); l.AddProvider(capture); l.AddFilter<Capture>("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Trace); }));
        var factory = host.Services.GetRequiredService<ILoggerFactory>();
        var hosting = factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics");
        using (hosting.BeginScope(new Dictionary<string, object> { ["RequestPath"] = "PRIVATE-SCOPE-MARKER" }))
        {
            hosting.LogInformation("PRIVATE-INFORMATION-MARKER");
            hosting.LogWarning("Retained hosting warning");
            factory.CreateLogger("Goldtech.Test").LogInformation("Retained ordinary information");
        }
        var ordinary = factory.CreateLogger("Goldtech.Test");
        using (ordinary.BeginScope(new Dictionary<string, object> { ["Operation"] = "BENIGN-SCOPE-CONTROL" })) ordinary.LogInformation("Scoped information retained");
        Assert.Contains(capture.Entries, e => e.Scopes.Any(s => s.Contains("BENIGN-SCOPE-CONTROL", StringComparison.Ordinal)));
        var all = JsonSerializer.Serialize(capture.Entries);
        Assert.DoesNotContain("PRIVATE-SCOPE-MARKER", all); Assert.DoesNotContain("PRIVATE-INFORMATION-MARKER", all);
        Assert.Contains(capture.Entries, e => e.Level == LogLevel.Warning && e.Message == "Retained hosting warning");
        Assert.Contains(capture.Entries, e => e.Level == LogLevel.Information && e.Message == "Retained ordinary information");
    }
}
