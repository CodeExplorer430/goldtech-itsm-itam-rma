using System.Net;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Goldtech.Api.Tests;

// Qualification needs proof of what was actually sent and metered, without ever logging text, reasoning or keys.
public sealed class AiWireTelemetryTests
{
    private const string Key = "test-key-not-real-wire-9d2a";
    private const string SourceMarker = "SOURCE-SENTINEL-wire-text";
    private const string SuggestionMarker = "SUGGESTION-SENTINEL-wire-rewrite";
    private const string ReasoningMarker = "REASONING-SENTINEL-hidden-chain";
    private const string HeaderMarker = "HEADER-SENTINEL-unsafe";
    private static readonly DraftInput Input = new("refine_ticket", SourceMarker + " not tested.", "en", true);

    private sealed class Transport(Func<int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public string? Body;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return reply(++Calls);
        }
    }

    private static IConfiguration Qwen(string effort = "high") => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Ai:Model"] = "qwen/qwen3.8-27b",
        ["Ai:Provider"] = "groq",
        ["Ai:EditPolicy"] = "bounded",
        ["Ai:ReasoningEffort"] = effort,
        ["Ai:MaxCompletionTokens"] = "2048",
        ["Ai:AllowExternalSynthetic"] = "true",
        ["Ai:SyntheticDataOnly"] = "true",
        ["ASPNETCORE_ENVIRONMENT"] = "Staging",
        ["Ai:groq:ApiKey"] = Key
    }).Build();

    private static HttpResponseMessage Good(string? usage = null, Action<HttpResponseMessage>? headers = null)
    {
        var message = new Dictionary<string, object?>
        {
            ["content"] = JsonSerializer.Serialize(new { status = "suggested", suggestion = SuggestionMarker }),
            ["reasoning"] = ReasoningMarker
        };
        var json = "{\"choices\":[{\"message\":" + JsonSerializer.Serialize(message) + ",\"finish_reason\":\"stop\"}]" + (usage is null ? "" : ",\"usage\":" + usage) + "}";
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        headers?.Invoke(response);
        return response;
    }

    private static async Task<(LogSink Sink, Transport Handler, IConfiguration Config)> Succeed(HttpResponseMessage response, string effort = "high")
    {
        var sink = new LogSink(); using var factory = LoggerFactory.Create(b => b.AddProvider(sink));
        var handler = new Transport(_ => response); using var http = new HttpClient(handler);
        var config = Qwen(effort);
        await new OllamaDraftService(http, config, log: factory.CreateLogger<OllamaDraftService>()).DraftAsync(Input, default);
        return (sink, handler, config);
    }

    private static void AssertNothingSensitive(LogSink sink)
    {
        foreach (var line in sink.Lines)
        {
            var everything = line.Text + string.Join('|', line.Fields.Select(p => $"{p.Key}={p.Value}"));
            foreach (var secret in new[] { Key, SourceMarker, SuggestionMarker, ReasoningMarker, HeaderMarker, "Bearer" })
                Assert.DoesNotContain(secret, everything);
        }
    }

    [Fact]
    public async Task CompletedQwenHighCallLogsTheSentOptionsHashAndMeteredUsageOnly()
    {
        var usage = "{\"prompt_tokens\":812,\"completion_tokens\":640,\"completion_tokens_details\":{\"reasoning_tokens\":590}}";
        var (sink, handler, config) = await Succeed(Good(usage, r =>
        {
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining-requests", "11");
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining-tokens", "5400");
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset-requests", "2m59.56s");
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset-tokens", "7.66s");
        }));
        var wire = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal("high", wire.GetProperty("reasoning_effort").GetString());
        Assert.Equal("hidden", wire.GetProperty("reasoning_format").GetString());
        Assert.Equal(2048, wire.GetProperty("max_completion_tokens").GetInt32());

        var line = Assert.Single(sink.Lines);
        Assert.Equal(LogLevel.Information, line.Level);
        var f = line.Fields;
        Assert.Equal("groq", f["Provider"]);
        Assert.Equal("qwen/qwen3.8-27b", f["Model"]);
        Assert.Equal("json_object", f["ResponseFormat"]);
        Assert.Equal("high", f["ReasoningEffort"]);
        Assert.Equal("hidden", f["ReasoningFormat"]);
        Assert.Equal(2048, f["MaxCompletionTokens"]);
        Assert.Equal(QualificationBinding.OptionsSha256(DraftProvider.Resolve(config)), f["OptionsSha256"]);
        Assert.Equal(200, f["HttpStatus"]);
        Assert.Equal(812, f["PromptTokens"]);
        Assert.Equal(640, f["CompletionTokens"]);
        Assert.Equal(590, f["ReasoningTokens"]);
        Assert.Equal(11L, f["RemainingRequests"]);
        Assert.Equal(5400L, f["RemainingTokens"]);
        Assert.Equal("2m59.56s", f["ResetRequests"]);
        Assert.Equal("7.66s", f["ResetTokens"]);
        AssertNothingSensitive(sink);
    }

    [Fact]
    public async Task MissingUsageAndUnsafeQuotaHeadersAreLoggedAsNullNeverAsProviderText()
    {
        var (sink, _, _) = await Succeed(Good(null, r =>
        {
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining-requests", HeaderMarker);
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining-tokens", "-5");
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset-requests", HeaderMarker);
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset-tokens", "1s; drop table");
        }));
        var f = Assert.Single(sink.Lines).Fields;
        Assert.Null(f["PromptTokens"]);
        Assert.Null(f["CompletionTokens"]);
        Assert.Null(f["ReasoningTokens"]);
        Assert.Null(f["RemainingRequests"]);
        Assert.Null(f["RemainingTokens"]);
        Assert.Null(f["ResetRequests"]);
        Assert.Null(f["ResetTokens"]);
        AssertNothingSensitive(sink);
    }

    [Fact]
    public async Task NoneEffortLogsNoReasoningFormatBecauseNoneWasSent()
    {
        var (sink, handler, _) = await Succeed(Good("{\"prompt_tokens\":10,\"completion_tokens\":5}"), "none");
        Assert.False(JsonDocument.Parse(handler.Body!).RootElement.TryGetProperty("reasoning_format", out _));
        var f = Assert.Single(sink.Lines).Fields;
        Assert.Equal("none", f["ReasoningEffort"]);
        Assert.Null(f["ReasoningFormat"]);
        Assert.Null(f["ReasoningTokens"]);
    }

    [Fact]
    public async Task RateLimitedCallKeepsTheExactWarningLineAndAddsOneSafeQuotaLine()
    {
        var sink = new LogSink(); using var factory = LoggerFactory.Create(b => b.AddProvider(sink));
        using var http = new HttpClient(new Transport(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent(HeaderMarker) };
            r.Headers.TryAddWithoutValidation("Retry-After", "146");
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining-tokens", "0");
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset-tokens", "2m26s");
            return r;
        }));
        var failure = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Qwen(), log: factory.CreateLogger<OllamaDraftService>()).DraftAsync(Input, default));
        Assert.Equal(("ai_unavailable", 503), (failure.Code, failure.Status));
        var warning = Assert.Single(sink.Lines, l => l.Level == LogLevel.Warning);
        Assert.Equal(146L, warning.Fields["RetryAfterSeconds"]);
        var quota = Assert.Single(sink.Lines, l => l.Level == LogLevel.Information);
        Assert.Equal(0L, quota.Fields["RemainingTokens"]);
        Assert.Equal("2m26s", quota.Fields["ResetTokens"]);
        AssertNothingSensitive(sink);
    }
}
