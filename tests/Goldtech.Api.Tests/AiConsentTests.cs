using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

// The real adapter and endpoint with a fake transport: Calls counts every attempt to send text to a provider.
[Collection("PostgreSQL")]
public sealed class AiConsentTests(PilotFixture f)
{
    private const string Route = "/api/v1/ai/document-drafts";

    private sealed class Provider : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            const string content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}";
            var message = new { content };
            object body = request.RequestUri!.AbsolutePath == "/api/chat" ? new { message } : new { choices = new[] { new { message } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }

    private static Dictionary<string, string?> Settings(string provider, params (string Key, string Value)[] changes)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Provider"] = provider, ["Ai:Model"] = "secret-model-name", ["Ai:Enabled"] = "true",
            ["Ai:AllowExternalSynthetic"] = "true", ["Ai:SyntheticDataOnly"] = "true", ["ASPNETCORE_ENVIRONMENT"] = "Staging",
            [$"Ai:{provider}:ApiKey"] = "synthetic-key",
        };
        foreach (var (key, value) in changes) settings[key] = value;
        return settings;
    }

    private HttpClient Client(Dictionary<string, string?> settings, Provider provider, out WebApplicationFactory<Program> host, bool signedIn = true)
    {
        host = f.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
            b.ConfigureServices(s => s.AddHttpClient<IAiDocumentDraftService, OllamaDraftService>().ConfigurePrimaryHttpMessageHandler(() => provider));
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        if (signedIn)
        {
            using var original = f.Client(f.RequesterId);
            client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
        }
        return client;
    }

    private static Task<HttpResponseMessage> Draft(HttpClient client, bool? consent) => client.PostAsJsonAsync(Route, consent is null
        ? new { task = "refine_ticket", sourceText = "Not tested." }
        : (object)new { task = "refine_ticket", sourceText = "Not tested.", externalProcessingConsent = consent });

    [Theory]
    [InlineData("ollama", "true", "true", true, false)]
    [InlineData("local-compatible", "true", "true", true, false)]
    [InlineData("openrouter", "true", "true", true, true)]
    [InlineData("huggingface", "true", "true", true, true)]
    [InlineData("ollama", "false", "true", false, false)]
    [InlineData("openrouter", "false", "true", false, true)]
    [InlineData("openrouter", "true", "false", false, true)]
    [InlineData("unknown", "true", "true", false, true)]
    public async Task CapabilityStatesWhereTextGoesAndNothingElse(string provider, string enabled, string allowExternal, bool usable, bool external)
    {
        using var transport = new Provider();
        using var client = Client(Settings(provider, ("Ai:Enabled", enabled), ("Ai:AllowExternalSynthetic", allowExternal)), transport, out var host);
        using var owned = host;
        var response = await client.GetAsync("/api/v1/ai/capabilities");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["consentRequired", "enabled", "external", "qualified"], body.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(usable, body.GetProperty("enabled").GetBoolean());
        Assert.Equal(external, body.GetProperty("external").GetBoolean());
        Assert.False(body.GetProperty("qualified").GetBoolean());
        Assert.Equal(external, body.GetProperty("consentRequired").GetBoolean());
        Assert.Equal(0, transport.Calls);
    }

    [Fact]
    public async Task CapabilityNeedsASession()
    {
        using var transport = new Provider();
        using var client = Client(Settings("ollama"), transport, out var host, signedIn: false);
        using var owned = host;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/ai/capabilities")).StatusCode);
    }

    [Theory]
    [InlineData("openrouter", null)]
    [InlineData("openrouter", false)]
    [InlineData("huggingface", null)]
    public async Task ExternalProviderWithoutConsentNeverReceivesText(string provider, bool? consent)
    {
        using var transport = new Provider();
        using var client = Client(Settings(provider), transport, out var host);
        using var owned = host;
        var response = await Draft(client, consent);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("ai_consent_required", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, transport.Calls);
    }

    [Fact]
    public async Task ExternalProviderWithConsentAndEveryServerFlagIsCalledOnce()
    {
        using var transport = new Provider();
        using var client = Client(Settings("openrouter"), transport, out var host);
        using var owned = host;
        var response = await Draft(client, true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provenance").GetProperty("external").GetBoolean());
        Assert.Equal(1, transport.Calls);
    }

    [Theory]
    [InlineData("Ai:Enabled", "false", "ai_disabled")]
    [InlineData("Ai:AllowExternalSynthetic", "false", "ai_configuration")]
    [InlineData("Ai:SyntheticDataOnly", "false", "ai_configuration")]
    [InlineData("ASPNETCORE_ENVIRONMENT", "Production", "ai_configuration")]
    public async Task ConsentNeverEnablesAProhibitedProvider(string key, string value, string code)
    {
        using var transport = new Provider();
        using var client = Client(Settings("openrouter", (key, value)), transport, out var host);
        using var owned = host;
        var response = await Draft(client, true);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, transport.Calls);
    }

    [Fact]
    public async Task LocalProviderNeedsNoConsentField()
    {
        using var transport = new Provider();
        using var client = Client(Settings("ollama"), transport, out var host);
        using var owned = host;
        Assert.Equal(HttpStatusCode.OK, (await Draft(client, null)).StatusCode);
        Assert.Equal(1, transport.Calls);
    }
}
