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
        public List<Uri> Sent = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Sent.Add(request.RequestUri!);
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
            ["Ai:Provider"] = provider,
            ["Ai:Model"] = "secret-model-name",
            ["Ai:Enabled"] = "true",
            ["Ai:AllowExternalSynthetic"] = "true",
            ["Ai:SyntheticDataOnly"] = "true",
            ["ASPNETCORE_ENVIRONMENT"] = "Staging",
            [$"Ai:{provider}:ApiKey"] = "synthetic-key",
        };
        foreach (var (key, value) in changes) settings[key] = value;
        return settings;
    }

    private HttpClient Client(Dictionary<string, string?> settings, Provider provider, out WebApplicationFactory<Program> host, bool signedIn = true, Guid? actor = null, IConfigurationSource? reload = null)
    {
        host = f.WithWebHostBuilder(b =>
        {
            if (settings.TryGetValue("ASPNETCORE_ENVIRONMENT", out var env) && !string.IsNullOrEmpty(env))
                b.UseEnvironment(env);
            b.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(settings);
                if (reload is not null) config.Add(reload);
            });
            b.ConfigureServices(s => s.AddHttpClient<IAiDocumentDraftService, OllamaDraftService>().ConfigurePrimaryHttpMessageHandler(() => provider));
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        if (signedIn)
        {
            using var original = f.Client(actor ?? f.RequesterId);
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
    [InlineData("groq", "true", "true", true, true)]
    [InlineData("groq", "true", "false", false, true)]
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
    [InlineData("groq", null)]
    [InlineData("groq", false)]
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

    [Theory]
    [InlineData("openrouter")]
    [InlineData("groq")]
    public async Task ExternalProviderWithConsentAndEveryServerFlagIsCalledOnce(string provider)
    {
        using var transport = new Provider();
        using var client = Client(Settings(provider), transport, out var host);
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

    // The operator's file is reloaded between two reads of the provider name: local on the first, external afterwards.
    private sealed class ReloadsAfterFirstRead : ConfigurationProvider, IConfigurationSource
    {
        private int reads;
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;
        public override bool TryGet(string key, out string? value)
        {
            value = null;
            if (!string.Equals(key, "Ai:Provider", StringComparison.OrdinalIgnoreCase)) return false;
            value = Interlocked.Increment(ref reads) == 1 ? "ollama" : "openrouter";
            return true;
        }
    }

    [Fact]
    public async Task AReloadDuringARequestCannotSendTextOutWithoutConsent()
    {
        using var transport = new Provider();
        using var client = Client(Settings("openrouter"), transport, out var host, reload: new ReloadsAfterFirstRead());
        using var owned = host;
        await Draft(client, null);
        Assert.All(transport.Sent, uri => Assert.True(uri.IsLoopback, $"text left for {uri.Host}"));
    }

    [Theory]
    [InlineData("Ai:Enabled", "false", "ai_disabled")]
    [InlineData("Ai:AllowExternalSynthetic", "false", "ai_configuration")]
    [InlineData("Ai:openrouter:ApiKey", "", "ai_configuration")]
    public async Task AProhibitedExternalProviderSaysSoInsteadOfAskingForConsent(string key, string value, string code)
    {
        using var transport = new Provider();
        using var client = Client(Settings("openrouter", (key, value)), transport, out var host);
        using var owned = host;
        var response = await Draft(client, null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, transport.Calls);
    }

    [Theory]
    [InlineData("OpenRouter")]
    [InlineData("HUGGINGFACE")]
    [InlineData("Groq")]
    [InlineData("GROQ")]
    [InlineData("Ollama")]
    [InlineData("Local-Compatible")]
    public async Task AMiscasedProviderNameIsRefusedAndNeverDescribedAsLocal(string provider)
    {
        using var transport = new Provider();
        using var client = Client(Settings(provider), transport, out var host);
        using var owned = host;
        var capability = await client.GetFromJsonAsync<DraftCapability>("/api/v1/ai/capabilities");
        Assert.Equal(new DraftCapability(false, true, false, true), capability);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Draft(client, null)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Draft(client, true)).StatusCode);
        Assert.Equal(0, transport.Calls);
    }

    [Theory]
    [InlineData("ollama", "gpt-oss:120b-cloud")]
    [InlineData("ollama", "glm-4.6:cloud")]
    [InlineData("ollama", "Synthetic:CLOUD ")]
    [InlineData("local-compatible", "qwen3-coder:480b-cloud")]
    public async Task ALocalProviderRefusesAModelTheRuntimeWouldForwardToACloud(string provider, string model)
    {
        using var transport = new Provider();
        using var client = Client(Settings(provider, ("Ai:Model", model)), transport, out var host);
        using var owned = host;
        var capability = await client.GetFromJsonAsync<DraftCapability>("/api/v1/ai/capabilities");
        Assert.Equal(new DraftCapability(false, true, false, true), capability);
        var response = await Draft(client, true);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("ai_configuration", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, transport.Calls);
    }

    [Fact]
    public async Task AModelThatOnlyMentionsCloudInItsNameStaysLocal()
    {
        using var transport = new Provider();
        using var client = Client(Settings("ollama", ("Ai:Model", "cloud-support:7b")), transport, out var host);
        using var owned = host;
        Assert.Equal(HttpStatusCode.OK, (await Draft(client, null)).StatusCode);
        Assert.Equal(1, transport.Calls);
    }

    [Fact]
    public async Task TheRepairCaseReportPathNeedsTheSameConsent()
    {
        var id = await new RmaAiCompositionTests(f).Seed();
        using var transport = new Provider();
        using var client = Client(Settings("openrouter"), transport, out var host, actor: f.TechnicianId);
        using var owned = host;
        Task<HttpResponseMessage> Report(bool consent) => client.PostAsJsonAsync(Route,
            new { task = "draft_report_narrative", recordKind = "product_service_case", recordId = id, sourceVersion = 1, externalProcessingConsent = consent });
        var refused = await Report(false);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("ai_consent_required", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, transport.Calls);
        Assert.Equal(HttpStatusCode.OK, (await Report(true)).StatusCode);
        Assert.Equal(1, transport.Calls);
    }
}
