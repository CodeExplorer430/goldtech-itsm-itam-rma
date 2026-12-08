using System.Net;
using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class OllamaAdapterTests
{
    private sealed class Handler(string body, HttpStatusCode status, bool timeout) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (timeout) throw new OperationCanceledException();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
    [Theory]
    [InlineData("not JSON", 200, false, 502)]
    [InlineData("{}", 200, false, 502)]
    [InlineData("{\"message\":{\"content\":\"{\\\"status\\\":\\\"suggested\\\",\\\"suggestion\\\":\\\"Not tested\\\",\\\"extra\\\":true}\"}}", 200, false, 502)]
    [InlineData("{}", 503, false, 503)]
    [InlineData("{}", 302, false, 503)]
    [InlineData("{}", 200, true, 504)]
    public async Task InvalidOrUnavailableInferenceFailsIndependently(string content, int status, bool timeout, int expected)
    {
        using var http = new HttpClient(new Handler(content, (HttpStatusCode)status, timeout));
        var service = new OllamaDraftService(http, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-test-model" }).Build());
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(new DraftInput("refine_ticket", "Not tested.", "en"), default));
        Assert.Equal(expected, error.Status);
    }
    [Fact]
    public async Task ValidStructuredOutputIsParsedAndOversizedOutputRejected()
    {
        var content = "{\"message\":{\"content\":\"{\\\"status\\\":\\\"suggested\\\",\\\"suggestion\\\":\\\"Not tested.\\\"}\"}}";
        using var http = new HttpClient(new Handler(content, HttpStatusCode.OK, false));
        var service = new OllamaDraftService(http, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-test-model" }).Build());
        Assert.Equal("Not tested.", (await service.DraftAsync(new DraftInput("refine_ticket", "Not tested.", "en"), default)).Suggestion);
        using var huge = new HttpClient(new Handler(new string('x', 32769), HttpStatusCode.OK, false));
        Assert.Equal(502, (await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(huge, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-test-model" }).Build()).DraftAsync(new DraftInput("refine_ticket", "Not tested.", "en"), default))).Status);
    }
    [Fact]
    public async Task NonLoopbackInferenceConfigurationIsRejected()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-test-model", ["Ai:OllamaUrl"] = "https://untrusted.invalid" }).Build();
        using var http = new HttpClient(new Handler("{}", HttpStatusCode.OK, false));
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, config).DraftAsync(new DraftInput("refine_ticket", "Not tested.", "en"), default));
        Assert.Equal("ai_configuration", error.Code);
    }
}
