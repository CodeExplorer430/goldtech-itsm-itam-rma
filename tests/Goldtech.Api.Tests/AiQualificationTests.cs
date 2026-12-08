using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed class AiQualificationTests
{
    private sealed class ForbiddenTransport : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("Unconfigured model must never reach inference.");
        }
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingExplicitModelFailsBeforeNetwork(string? model)
    {
        using var transport = new ForbiddenTransport();
        using var http = new HttpClient(transport);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = model }).Build();
        var failure = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, config).DraftAsync(new DraftInput("refine_ticket", "Not tested.", "en"), default));
        Assert.Equal("ai_configuration", failure.Code);
        Assert.Equal(503, failure.Status);
        Assert.Equal(0, transport.Calls);
    }
}
