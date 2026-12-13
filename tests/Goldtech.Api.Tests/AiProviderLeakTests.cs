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

// What a hosted provider sends back or is configured with must not reach an API client. Fake transport only.
[Collection("PostgreSQL")]
public sealed class AiProviderLeakTests(PilotFixture f)
{
    private const string Key = "test-key-not-real-7f3a";
    private const string Reasoning = "private-reasoning-marker-4b9d";

    private sealed class Provider(Func<int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls;
        public List<string> Bodies = [];
        public string? Bearer;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bearer = request.Headers.Authorization?.Parameter;
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return reply(++Calls);
        }
    }

    private static HttpResponseMessage Chat(object message) => new(HttpStatusCode.OK) { Content = JsonContent.Create(new { choices = new[] { new { message, finish_reason = "stop" } } }) };
    private static HttpResponseMessage Good() => Chat(new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}", reasoning = Reasoning });

    private HttpClient Client(Provider provider, out WebApplicationFactory<Program> host)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "groq",
            ["Ai:Model"] = "openai/gpt-oss-20b",
            ["Ai:Enabled"] = "true",
            ["Ai:AllowExternalSynthetic"] = "true",
            ["Ai:SyntheticDataOnly"] = "true",
            ["ASPNETCORE_ENVIRONMENT"] = "Staging",
            ["Ai:groq:ApiKey"] = Key,
        };
        host = f.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Staging");
            b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
            b.ConfigureServices(s => s.AddHttpClient<IAiDocumentDraftService, OllamaDraftService>().ConfigurePrimaryHttpMessageHandler(() => provider));
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var original = f.Client(f.RequesterId);
        client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
        return client;
    }

    private static Task<HttpResponseMessage> Draft(HttpClient client, bool consent = true) =>
        client.PostAsJsonAsync("/api/v1/ai/document-drafts", new { task = "refine_ticket", sourceText = "Not tested.", externalProcessingConsent = consent });

    [Fact]
    public async Task AProviderReasoningFieldNeverAppearsInTheApiResponse()
    {
        var provider = new Provider(_ => Good());
        using var client = Client(provider, out var host); using var _ = host;
        var response = await Draft(client);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("suggested", JsonDocument.Parse(text).RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain(Reasoning, text);
        Assert.DoesNotContain("reasoning", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, provider.Calls);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("server_error")]
    [InlineData("invalid_output")]
    [InlineData("no_consent")]
    [InlineData("refusal")]
    public async Task TheKeyNeverAppearsInARequestBodyOrAnyResponse(string scenario)
    {
        var provider = new Provider(_ => scenario switch
        {
            "server_error" => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("upstream echo " + Key) },
            "invalid_output" => Chat(new { content = "{\"status\":\"suggested\",\"suggestion\":\"x\",\"note\":\"" + Key + "\"}" }),
            "refusal" => Chat(new { content = "{}", refusal = "cannot " + Key }),
            _ => Good()
        });
        using var client = Client(provider, out var host); using var _ = host;
        var response = await Draft(client, consent: scenario != "no_consent");
        var text = await response.Content.ReadAsStringAsync() + string.Join(" ", response.Headers.Select(h => string.Join(",", h.Value)));
        Assert.DoesNotContain(Key, text);
        Assert.All(provider.Bodies, body => Assert.DoesNotContain(Key, body));
        Assert.Equal(scenario != "no_consent", provider.Calls > 0);
        if (scenario == "ok")
        {
            Assert.Equal(Key, provider.Bearer); // the key travels only as the bearer header
            Assert.Equal("groq", JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("provenance").GetProperty("provider").GetString());
        }
    }
}
