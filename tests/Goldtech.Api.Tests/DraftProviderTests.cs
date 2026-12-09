using System.Net;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class DraftProviderTests
{
    private sealed class Transport(Func<HttpRequestMessage, int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(reply(request, ++Calls));
        }
    }
    private static IConfiguration Config(string provider, params (string Key, string Value)[] values) => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-model", ["Ai:Provider"] = provider }
            .Concat(values.Select(x => new KeyValuePair<string, string?>(x.Key, x.Value)))).Build();
    private static readonly DraftInput Input = new("refine_ticket", "Not tested.", "en");
    private static HttpResponseMessage Good(bool ollama = false) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(ollama
        ? (object)new { message = new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}" } }
        : new { choices = new[] { new { message = new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}" } } } }))
    };

    [Fact]
    public async Task DisabledProviderNeverInvokesTransport()
    {
        using var handler = new Transport((_, _) => Good()); using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config("ollama", ("Ai:Enabled", "false"))).DraftAsync(Input, default));
        Assert.Equal("ai_disabled", error.Code); Assert.Equal(0, handler.Calls);
    }
    [Theory]
    [InlineData("openrouter")]
    [InlineData("huggingface")]
    [InlineData("unknown")]
    public async Task RemoteAndUnknownFailClosedByDefault(string provider)
    {
        using var handler = new Transport((_, _) => Good()); using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(provider)).DraftAsync(Input, default));
        Assert.Equal("ai_configuration", error.Code); Assert.Equal(0, handler.Calls);
    }
    [Theory]
    [InlineData("http://evil.example")]
    [InlineData("http://localhost:8080/path")]
    [InlineData("http://user@localhost:8080")]
    [InlineData("http://localhost:8080?secret=x")]
    public async Task LocalOriginMustBeExactAndLocal(string origin)
    {
        using var handler = new Transport((_, _) => Good()); using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config("local-compatible", ("Ai:LocalUrl", origin))).DraftAsync(Input, default));
        Assert.Equal(0, handler.Calls);
    }
    [Fact]
    public async Task LocalCompatibleUsesCorrectShapeAndReturnsUnqualifiedProvenance()
    {
        using var handler = new Transport((request, _) => { Assert.Equal("http://localhost:8080/v1/chat/completions", request.RequestUri!.AbsoluteUri); Assert.Null(request.Headers.Authorization); return Good(); });
        using var http = new HttpClient(handler);
        var draft = await new OllamaDraftService(http, Config("local-compatible", ("Ai:LocalUrl", "http://localhost:8080"))).DraftAsync(Input, default);
        Assert.Equal("suggested", draft.Status); Assert.False(draft.Provenance!.External); Assert.Equal("unqualified", draft.Provenance.Qualification); Assert.Equal("required", draft.Provenance.ReviewStatus);
    }
    [Theory]
    [InlineData("openrouter", "https://openrouter.ai/api/v1/chat/completions")]
    [InlineData("huggingface", "https://router.huggingface.co/v1/chat/completions")]
    public async Task RemoteRequiresExplicitSyntheticStagingAndKeepsCredentialInHeader(string provider, string url)
    {
        using var handler = new Transport((request, _) => { Assert.Equal(url, request.RequestUri!.AbsoluteUri); Assert.Equal("synthetic-key", request.Headers.Authorization!.Parameter); return Good(); }); using var http = new HttpClient(handler);
        var config = Config(provider, ("Ai:AllowExternalSynthetic", "true"), ("Ai:SyntheticDataOnly", "true"), ("ASPNETCORE_ENVIRONMENT", "Staging"), ($"Ai:{provider}:ApiKey", "synthetic-key"));
        var refused = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, config).DraftAsync(Input, default));
        Assert.Equal("ai_consent_required", refused.Code); Assert.Equal(0, handler.Calls);
        var draft = await new OllamaDraftService(http, config).DraftAsync(Input with { ExternalProcessingConsent = true }, default);
        Assert.True(draft.Provenance!.External);
    }
    [Fact]
    public async Task RetriesTransientErrorsThenCircuitStopsMoreRequests()
    {
        using var handler = new Transport((_, _) => new(HttpStatusCode.ServiceUnavailable)); using var http = new HttpClient(handler);
        var service = new OllamaDraftService(http, Config("local-compatible"));
        for (var i = 0; i < 3; i++) Assert.Equal(503, (await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(Input, default))).Status);
        Assert.Equal(9, handler.Calls);
        Assert.Equal("ai_circuit_open", (await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(Input, default))).Code);
        Assert.Equal(9, handler.Calls);
    }
    [Fact]
    public async Task RedirectIsRejectedAndCallerCancellationPropagates()
    {
        using var handler = new Transport((_, _) => new(HttpStatusCode.TemporaryRedirect)); using var http = new HttpClient(handler);
        var service = new OllamaDraftService(http, Config("local-compatible"));
        await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(Input, default)); Assert.Equal(1, handler.Calls);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.DraftAsync(Input, cts.Token));
    }
    [Theory]
    [InlineData("false", "true", "Staging")]
    [InlineData("true", "false", "Staging")]
    [InlineData("true", "true", "Production")]
    public async Task EveryRemoteGateIsRequired(string optIn, string synthetic, string environment)
    {
        using var handler = new Transport((_, _) => Good()); using var http = new HttpClient(handler);
        var config = Config("openrouter", ("Ai:AllowExternalSynthetic", optIn), ("Ai:SyntheticDataOnly", synthetic), ("ASPNETCORE_ENVIRONMENT", environment), ("Ai:openrouter:ApiKey", "synthetic-key"));
        await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, config).DraftAsync(Input, default)); Assert.Equal(0, handler.Calls);
    }
    [Fact]
    public async Task RetryCanRecoverAndLongRetryAfterFailsWithoutEarlyRetry()
    {
        using var handler = new Transport((_, count) => count == 1 ? new(HttpStatusCode.TooManyRequests) : Good()); using var http = new HttpClient(handler);
        Assert.Equal("suggested", (await new OllamaDraftService(http, Config("local-compatible")).DraftAsync(Input, default)).Status); Assert.Equal(2, handler.Calls);
        using var longWait = new Transport((_, _) => { var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests); response.Headers.RetryAfter = new(TimeSpan.FromHours(1)); return response; });
        using var waiting = new HttpClient(longWait);
        await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(waiting, Config("local-compatible")).DraftAsync(Input, default)); Assert.Equal(1, longWait.Calls);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    [Fact]
    public void CircuitRecoversAfterBoundedCooldownAndSuccessResetsFailures()
    {
        var clock = new Clock(); var circuit = new DraftProviderCircuit(clock);
        circuit.Failure(); circuit.Failure(); circuit.Success(); circuit.Failure(); Assert.True(circuit.TryEnter());
        circuit.Failure(); circuit.Failure(); Assert.False(circuit.TryEnter()); clock.Now += TimeSpan.FromSeconds(31); Assert.True(circuit.TryEnter());
    }
}
