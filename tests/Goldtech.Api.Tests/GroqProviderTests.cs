using System.Net;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

// Fake transport only: nothing here can reach a real provider, and every key is an obvious placeholder.
public sealed class GroqProviderTests
{
    private const string Content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}";
    private static readonly DraftInput Input = new("refine_ticket", "Not tested.", "en", true);

    private sealed class Transport(Func<HttpRequestMessage, int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls;
        public string? Body;
        public Uri? Uri;
        public string? Bearer;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Uri = request.RequestUri;
            Bearer = request.Headers.Authorization?.Parameter;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return reply(request, ++Calls);
        }
    }

    private static Dictionary<string, string?> Settings(string provider = "groq") => new()
    {
        ["Ai:Model"] = provider == "groq" ? "openai/gpt-oss-20b" : "synthetic-model",
        ["Ai:Provider"] = provider,
        ["Ai:AllowExternalSynthetic"] = "true",
        ["Ai:SyntheticDataOnly"] = "true",
        ["ASPNETCORE_ENVIRONMENT"] = "Staging",
        [$"Ai:{provider}:ApiKey"] = "test-key-not-real"
    };
    private static IConfiguration Config(Dictionary<string, string?> settings) => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    private static HttpResponseMessage Reply(object message, string? finish = "stop") => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new Dictionary<string, object?> { ["message"] = message, ["finish_reason"] = finish } } }))
    };
    private static HttpResponseMessage Good() => Reply(new { content = Content });

    private static async Task<(Transport Handler, ModelDraft Draft)> Run(Dictionary<string, string?> settings)
    {
        var handler = new Transport((_, _) => Good());
        using var http = new HttpClient(handler);
        return (handler, await new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default));
    }
    private static async Task<AiDraftFailure> Refused(Dictionary<string, string?> settings, Func<HttpRequestMessage, int, HttpResponseMessage>? reply = null)
    {
        var handler = new Transport(reply ?? ((_, _) => Good()));
        using var http = new HttpClient(handler);
        return await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default));
    }

    [Fact]
    public async Task GroqUsesTheFixedEndpointBearerKeyAndStrictBoundedBody()
    {
        var (handler, draft) = await Run(Settings());
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", handler.Uri!.AbsoluteUri);
        Assert.Equal("test-key-not-real", handler.Bearer);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("groq", draft.Provenance!.Provider); Assert.True(draft.Provenance.External);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal(["max_completion_tokens", "messages", "model", "reasoning_effort", "response_format", "stream", "temperature"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1024, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("low", body.GetProperty("reasoning_effort").GetString());
        Assert.False(body.GetProperty("stream").GetBoolean());
        Assert.Equal(0, body.GetProperty("temperature").GetInt32());
        var format = body.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        var spec = format.GetProperty("json_schema");
        Assert.Equal("draft", spec.GetProperty("name").GetString()); Assert.True(spec.GetProperty("strict").GetBoolean());
        var schema = spec.GetProperty("schema");
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["status", "suggestion"], schema.GetProperty("required").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["suggested", "needs_clarification"], schema.GetProperty("properties").GetProperty("status").GetProperty("enum").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("consent", handler.Body!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("qwen/qwen3-32b")]
    [InlineData("llama-3.3-70b-versatile")]
    [InlineData("OpenAI/gpt-oss-20b")]
    [InlineData("openai/gpt-oss")]
    [InlineData("synthetic-model")]
    public async Task OtherGroqModelsGetNeitherReasoningEffortNorStrictSchemaAndStillParseStrictly(string model)
    {
        var settings = Settings(); settings["Ai:Model"] = model;
        var (handler, draft) = await Run(settings);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.False(body.TryGetProperty("reasoning_effort", out _));
        Assert.False(body.TryGetProperty("reasoning_format", out _));
        Assert.Equal("json_object", body.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal(1024, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("suggested", draft.Status);
        var extra = await Refused(settings, (_, _) => Reply(new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\",\"note\":\"x\"}" }));
        Assert.Equal("ai_invalid_output", extra.Code);
        foreach (var unsupported in new[] { "high", "low", "none" })
        {
            settings["Ai:ReasoningEffort"] = unsupported;
            Assert.Equal("ai_configuration", (await Refused(settings)).Code);
        }
    }

    [Theory]
    [InlineData("openai/gpt-oss-20b", "low")]
    [InlineData("openai/gpt-oss-120b", "low")]
    [InlineData("openai/gpt-oss-120b", "medium")]
    [InlineData("openai/gpt-oss-120b", "high")]
    public async Task GptOssModelsGetReasoningEffortAndStrictSchemaWithoutReasoningFormat(string model, string effort)
    {
        var settings = Settings(); settings["Ai:Model"] = model; settings["Ai:ReasoningEffort"] = effort;
        var (handler, _) = await Run(settings);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal(effort, body.GetProperty("reasoning_effort").GetString());
        Assert.False(body.TryGetProperty("reasoning_format", out _));
        Assert.Equal("json_schema", body.GetProperty("response_format").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(null, "none", false)]
    [InlineData("none", "none", false)]
    [InlineData("low", "low", true)]
    [InlineData("medium", "medium", true)]
    [InlineData("high", "high", true)]
    public async Task Qwen38UsesJsonObjectAndHiddenReasoningFormatOnlyWhenReasoningIsEnabled(string? configuredEffort, string expectedEffort, bool expectHiddenFormat)
    {
        var settings = Settings();
        settings["Ai:Model"] = "qwen/qwen3.8-27b";
        settings["Ai:MaxCompletionTokens"] = "2048";
        if (configuredEffort is not null) settings["Ai:ReasoningEffort"] = configuredEffort;
        var (handler, draft) = await Run(settings);
        Assert.Equal("suggested", draft.Status);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal("qwen/qwen3.8-27b", body.GetProperty("model").GetString());
        Assert.Equal(2048, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal(expectedEffort, body.GetProperty("reasoning_effort").GetString());
        Assert.Equal("json_object", body.GetProperty("response_format").GetProperty("type").GetString());
        if (expectHiddenFormat)
        {
            Assert.Equal("hidden", body.GetProperty("reasoning_format").GetString());
            Assert.Equal(["max_completion_tokens", "messages", "model", "reasoning_effort", "reasoning_format", "response_format", "stream", "temperature"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }
        else
        {
            Assert.False(body.TryGetProperty("reasoning_format", out _));
            Assert.Equal(["max_completion_tokens", "messages", "model", "reasoning_effort", "response_format", "stream", "temperature"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task LeakedThinkTagsInsideSuggestionAreRejected()
    {
        var settings = Settings();
        settings["Ai:Model"] = "qwen/qwen3.8-27b";
        settings["Ai:ReasoningEffort"] = "medium";
        var error = await Refused(settings, (_, _) => Reply(new { content = "{\"status\":\"suggested\",\"suggestion\":\"<think>secret</think>Not tested.\"}" }));
        Assert.Equal("ai_invalid_output", error.Code);
        Assert.Equal(502, error.Status);
    }

    [Fact]
    public void AResolvedProviderNeverPrintsItsKey()
    {
        var provider = DraftProvider.Resolve(Config(Settings()));
        Assert.Equal("test-key-not-real", provider.Key);
        foreach (var text in new[] { provider.ToString(), $"{provider}", string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}", provider), provider with { Model = "other" } + "" })
        {
            Assert.DoesNotContain("test-key-not-real", text);
            Assert.Contains("groq", text); Assert.Contains("[redacted]", text);
        }
        Assert.DoesNotContain("[redacted]", DraftProvider.Resolve(Config(new() { ["Ai:Model"] = "synthetic-model" })).ToString()); // a local runtime has no key to hide
    }

    [Fact]
    public async Task OtherProvidersKeepTheirOwnShapes()
    {
        var (router, _) = await Run(Settings("openrouter"));
        var body = JsonDocument.Parse(router.Body!).RootElement;
        Assert.Equal(1024, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal("json_object", body.GetProperty("response_format").GetProperty("type").GetString());
        Assert.False(body.TryGetProperty("max_completion_tokens", out _)); Assert.False(body.TryGetProperty("reasoning_effort", out _));
        var (local, _) = await Run(new() { ["Ai:Model"] = "synthetic-model", ["Ai:Provider"] = "local-compatible", ["Ai:MaxCompletionTokens"] = "2048", ["Ai:ReasoningEffort"] = "nonsense" });
        body = JsonDocument.Parse(local.Body!).RootElement;
        Assert.Equal(128, body.GetProperty("max_tokens").GetInt32());
        Assert.False(body.TryGetProperty("max_completion_tokens", out _)); Assert.False(body.TryGetProperty("reasoning_effort", out _));
        var ollama = new Transport((_, _) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { message = new { content = Content } })) });
        using var http = new HttpClient(ollama);
        await new OllamaDraftService(http, Config(new() { ["Ai:Model"] = "synthetic-model" })).DraftAsync(Input, default);
        var native = JsonDocument.Parse(ollama.Body!).RootElement;
        Assert.Equal(128, native.GetProperty("options").GetProperty("num_predict").GetInt32());
        Assert.False(native.GetProperty("format").GetProperty("additionalProperties").GetBoolean());
    }

    [Theory]
    [InlineData("Ai:AllowExternalSynthetic", "false")]
    [InlineData("Ai:AllowExternalSynthetic", null)]
    [InlineData("Ai:SyntheticDataOnly", "false")]
    [InlineData("Ai:SyntheticDataOnly", null)]
    [InlineData("ASPNETCORE_ENVIRONMENT", "Production")]
    [InlineData("ASPNETCORE_ENVIRONMENT", null)]
    [InlineData("Ai:groq:ApiKey", null)]
    [InlineData("Ai:groq:ApiKey", " ")]
    [InlineData("Ai:groq:ApiKey", "test key-not-real")]
    [InlineData("Ai:groq:ApiKey", "test-key\nnot-real")]
    [InlineData("Ai:Model", " ")]
    public async Task GroqIsRefusedWithoutEveryGateKeyAndModelAndNeverCallsOut(string key, string? value)
    {
        var settings = Settings(); settings[key] = value;
        var handler = new Transport((_, _) => Good());
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default));
        Assert.Equal("ai_configuration", error.Code); Assert.Equal(503, error.Status); Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("Groq")]
    [InlineData("GROQ")]
    public async Task ProviderNameMatchingIsCaseSensitive(string provider)
    {
        var settings = Settings(provider);
        var handler = new Transport((_, _) => Good());
        using var http = new HttpClient(handler);
        Assert.Equal("ai_configuration", (await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default))).Code);
        Assert.Equal(0, handler.Calls);
        Assert.True(DraftProvider.IsExternal(provider));
    }

    [Fact]
    public async Task GroqWithoutConsentSendsNothingAndWithConsentSendsOnce()
    {
        var handler = new Transport((_, _) => Good());
        using var http = new HttpClient(handler);
        var service = new OllamaDraftService(http, Config(Settings()));
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(Input with { ExternalProcessingConsent = false }, default));
        Assert.Equal("ai_consent_required", error.Code); Assert.Equal(403, error.Status); Assert.Equal(0, handler.Calls);
        await service.DraftAsync(Input, default);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("128", 128)]
    [InlineData("512", 512)]
    [InlineData("2048", 2048)]
    public async Task MaxCompletionTokensIsPassedThroughWithinBounds(string value, int expected)
    {
        var settings = Settings(); settings["Ai:MaxCompletionTokens"] = value;
        var (handler, _) = await Run(settings);
        Assert.Equal(expected, JsonDocument.Parse(handler.Body!).RootElement.GetProperty("max_completion_tokens").GetInt32());
    }

    [Theory]
    [InlineData("127")]
    [InlineData("2049")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("many")]
    [InlineData("1e3")]
    [InlineData("1.5")]
    public async Task MaxCompletionTokensOutsideBoundsIsRefusedBeforeAnyRequest(string value)
    {
        var settings = Settings(); settings["Ai:MaxCompletionTokens"] = value;
        foreach (var provider in new[] { "groq", "openrouter" })
        {
            settings["Ai:Provider"] = provider; settings[$"Ai:{provider}:ApiKey"] = "test-key-not-real";
            var handler = new Transport((_, _) => Good());
            using var http = new HttpClient(handler);
            var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default));
            Assert.Equal("ai_configuration", error.Code); Assert.Equal(0, handler.Calls);
        }
    }

    [Theory]
    [InlineData("low")]
    [InlineData("medium")]
    [InlineData("high")]
    public async Task ReasoningEffortIsSentWhenValid(string value)
    {
        var settings = Settings(); settings["Ai:ReasoningEffort"] = value;
        var (handler, _) = await Run(settings);
        Assert.Equal(value, JsonDocument.Parse(handler.Body!).RootElement.GetProperty("reasoning_effort").GetString());
    }

    [Theory]
    [InlineData("none")]
    [InlineData("High")]
    [InlineData("")]
    [InlineData("low ")]
    public async Task InvalidReasoningEffortIsRefusedBeforeAnyRequest(string value)
    {
        var settings = Settings(); settings["Ai:ReasoningEffort"] = value;
        var handler = new Transport((_, _) => Good());
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(settings)).DraftAsync(Input, default));
        Assert.Equal("ai_configuration", error.Code); Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("groq", "length")]
    [InlineData("groq", "content_filter")]
    [InlineData("groq", "tool_calls")]
    [InlineData("groq", "")]
    [InlineData("openrouter", "length")]
    [InlineData("huggingface", "content_filter")]
    [InlineData("local-compatible", "length")]
    public async Task AnyFinishReasonButStopIsRejected(string provider, string finish)
    {
        var settings = Settings(provider); settings["Ai:Model"] = "synthetic-model";
        var error = await Refused(settings, (_, _) => Reply(new { content = Content }, finish));
        Assert.Equal("ai_invalid_output", error.Code); Assert.Equal(502, error.Status);
    }

    [Fact]
    public async Task StopOrMissingFinishReasonIsAccepted()
    {
        var handler = new Transport((_, _) => new(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":" + JsonSerializer.Serialize(Content) + "}}]}") });
        using var http = new HttpClient(handler);
        var local = new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-model", ["Ai:Provider"] = "local-compatible" };
        Assert.Equal("suggested", (await new OllamaDraftService(http, Config(local)).DraftAsync(Input, default)).Status);
        Assert.Equal("suggested", (await new OllamaDraftService(http, Config(Settings())).DraftAsync(Input, default)).Status);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("tool_calls")]
    [InlineData("function_call")]
    public async Task RefusalAndToolOrFunctionCallsAreRejected(string field)
    {
        var message = new Dictionary<string, object?> { ["content"] = Content, [field] = field == "refusal" ? "I cannot help with that." : field == "tool_calls" ? new[] { new { id = "x" } } : new { name = "x" } };
        var error = await Refused(Settings(), (_, _) => Reply(message));
        Assert.Equal("ai_invalid_output", error.Code); Assert.Equal(502, error.Status);
    }

    [Fact]
    public async Task NullRefusalFieldIsNotARefusal()
    {
        var handler = new Transport((_, _) => Reply(new Dictionary<string, object?> { ["content"] = Content, ["refusal"] = null }));
        using var http = new HttpClient(handler);
        Assert.Equal("suggested", (await new OllamaDraftService(http, Config(Settings())).DraftAsync(Input, default)).Status);
    }

    [Fact]
    public async Task ExtraKeysInTheStructuredContentAreRejected()
    {
        var error = await Refused(Settings(), (_, _) => Reply(new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\",\"note\":\"extra\"}" }));
        Assert.Equal("ai_invalid_output", error.Code); Assert.Equal(502, error.Status);
    }

    // Exercises the handler AddDrafting() really registers: a plain HttpClient in a test says nothing about it.
    [Fact]
    public void TheRegisteredPrimaryHandlerNeverFollowsRedirectsOrUsesProxiesOrCookies()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<IConfiguration>(Config(Settings()));
        services.AddDrafting();
        using var provider = services.BuildServiceProvider();
        var builder = provider.GetRequiredService<Microsoft.Extensions.Http.HttpMessageHandlerBuilder>();
        builder.Name = nameof(IAiDocumentDraftService);
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.Extensions.Http.HttpClientFactoryOptions>>().Get(builder.Name);
        foreach (var action in options.HttpMessageHandlerBuilderActions) action(builder);
        var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.Equal(Timeout.InfiniteTimeSpan, provider.GetRequiredService<IHttpClientFactory>().CreateClient(builder.Name).Timeout);
    }

    [Fact]
    public async Task AnyRedirectStatusIsAFailureAndRetriesAreLimitedToTransientErrors()
    {
        var redirect = new Transport((_, _) => new(HttpStatusCode.TemporaryRedirect));
        using var http = new HttpClient(redirect);
        Assert.Equal(503, (await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config(Settings())).DraftAsync(Input, default))).Status);
        Assert.Equal(1, redirect.Calls);
        var limited = new Transport((_, count) => count == 1 ? new(HttpStatusCode.TooManyRequests) : Good());
        using var retrying = new HttpClient(limited);
        Assert.Equal("suggested", (await new OllamaDraftService(retrying, Config(Settings())).DraftAsync(Input, default)).Status);
        Assert.Equal(2, limited.Calls);
    }
}
