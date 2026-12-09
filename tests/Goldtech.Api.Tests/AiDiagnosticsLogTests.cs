using System.Net;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Goldtech.Api.Tests;

// Operators must see WHY a hosted call failed, from fixed fields only. Fake transport; every secret and body here is a sentinel.
public sealed class AiDiagnosticsLogTests
{
    internal const string Key = "test-key-not-real-diag-3c1e";
    internal const string SourceMarker = "SOURCE-SENTINEL-ticket-text";
    internal const string SuggestionMarker = "SUGGESTION-SENTINEL-rewrite";
    internal const string BodyMarker = "PROVIDER-BODY-SENTINEL";
    internal const string HeaderMarker = "PROVIDER-HEADER-SENTINEL";
    internal const string ExceptionMarker = "EXCEPTION-MESSAGE-SENTINEL";
    private static readonly DraftInput Input = new("refine_ticket", SourceMarker + " not tested.", "en", true);

    private sealed class Transport(Func<int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = reply(++Calls);
            response.Headers.TryAddWithoutValidation("x-provider-note", HeaderMarker);
            return Task.FromResult(response);
        }
    }

    private static IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Ai:Model"] = "openai/gpt-oss-20b",
        ["Ai:Provider"] = "groq",
        ["Ai:AllowExternalSynthetic"] = "true",
        ["Ai:SyntheticDataOnly"] = "true",
        ["ASPNETCORE_ENVIRONMENT"] = "Staging",
        ["Ai:groq:ApiKey"] = Key
    }).Build();

    private static HttpResponseMessage Status(HttpStatusCode code, string? retryAfter = null)
    {
        var response = new HttpResponseMessage(code) { Content = new StringContent(BodyMarker + " " + SuggestionMarker) };
        if (retryAfter is not null) response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        return response;
    }
    private static HttpResponseMessage Chat(object message, string? finish = "stop") => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new Dictionary<string, object?> { ["message"] = message, ["finish_reason"] = finish } } }))
    };
    private static HttpResponseMessage Content(object payload, string? finish = "stop") => Chat(new { content = payload as string ?? JsonSerializer.Serialize(payload) }, finish);

    private static async Task<(AiDraftFailure Failure, LogSink Sink, int Calls)> Run(Func<int, HttpResponseMessage> reply, DraftProviderCircuit? circuit = null)
    {
        var sink = new LogSink(); using var factory = LoggerFactory.Create(b => b.AddProvider(sink));
        var transport = new Transport(reply); using var http = new HttpClient(transport);
        var service = new OllamaDraftService(http, Config(), circuit, log: factory.CreateLogger<OllamaDraftService>());
        var failure = await Assert.ThrowsAsync<AiDraftFailure>(() => service.DraftAsync(Input, default));
        return (failure, sink, transport.Calls);
    }

    private static void AssertOneLine(LogSink sink, string outcome, int? http, long? retryAfter, int attempts, string? reason, string? exception)
    {
        var line = Assert.Single(sink.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Null(line.Exception);
        Assert.Equal(new Dictionary<string, object?>
        {
            ["Provider"] = "groq",
            ["Model"] = "openai/gpt-oss-20b",
            ["Outcome"] = outcome,
            ["HttpStatus"] = http,
            ["RetryAfterSeconds"] = retryAfter,
            ["Attempts"] = attempts,
            ["Reason"] = reason,
            ["ExceptionType"] = exception
        }.OrderBy(p => p.Key), line.Fields.Where(p => p.Key != "{OriginalFormat}").OrderBy(p => p.Key));
        AssertNoLeak(sink);
    }

    internal static void AssertNoLeak(LogSink sink)
    {
        foreach (var line in sink.Lines)
        {
            var everything = line.Text + string.Join('|', line.Fields.Select(p => $"{p.Key}={p.Value}"));
            foreach (var secret in new[] { Key, SourceMarker, SuggestionMarker, BodyMarker, HeaderMarker, ExceptionMarker, "Bearer" })
                Assert.DoesNotContain(secret, everything);
        }
    }

    [Fact]
    public async Task RateLimitWithLongRetryAfterLogsStatusAndSecondsAndStopsAtOnce()
    {
        var (failure, sink, calls) = await Run(_ => Status(HttpStatusCode.TooManyRequests, "120"));
        Assert.Equal(("ai_unavailable", 503), (failure.Code, failure.Status)); Assert.Equal(1, calls);
        AssertOneLine(sink, "ai_unavailable", 429, 120, 1, null, null);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task RejectedRequestLogsItsStatusEvenThoughItIsNotRetried(HttpStatusCode code)
    {
        var (failure, sink, calls) = await Run(_ => Status(code));
        Assert.Equal("ai_unavailable", failure.Code); Assert.Equal(1, calls);
        AssertOneLine(sink, "ai_unavailable", (int)code, null, 1, null, null);
    }

    [Fact]
    public async Task ServerErrorLogsTheStatusAndEveryAttempt()
    {
        var (failure, sink, calls) = await Run(_ => Status(HttpStatusCode.ServiceUnavailable));
        Assert.Equal("ai_unavailable", failure.Code); Assert.Equal(3, calls);
        AssertOneLine(sink, "ai_unavailable", 503, null, 3, null, null);
    }

    [Fact]
    public async Task TimeoutLogsOnlyTheExceptionTypeNeverItsMessage()
    {
        var (failure, sink, _) = await Run(_ => throw new TaskCanceledException(ExceptionMarker));
        Assert.Equal(("ai_timeout", 504), (failure.Code, failure.Status));
        AssertOneLine(sink, "ai_timeout", null, null, 1, null, nameof(TaskCanceledException));
    }

    [Fact]
    public async Task ConnectionFailureLogsOnlyTheExceptionType()
    {
        var (failure, sink, _) = await Run(_ => throw new HttpRequestException(ExceptionMarker));
        Assert.Equal("ai_unavailable", failure.Code);
        AssertOneLine(sink, "ai_unavailable", null, null, 1, null, nameof(HttpRequestException));
    }

    public static TheoryData<string, string, Func<HttpResponseMessage>> InvalidOutputs() => new()
    {
        { "truncated", "finish_reason_not_stop", () => Content(new { status = "suggested", suggestion = SuggestionMarker }, "length") },
        { "refusal", "refusal_or_tool_call", () => Chat(new { content = (string?)null, refusal = BodyMarker + SuggestionMarker }) },
        { "tool_call", "refusal_or_tool_call", () => Chat(new { content = "x", tool_calls = new[] { new { name = BodyMarker } } }) },
        { "function_call", "refusal_or_tool_call", () => Chat(new { content = "x", function_call = new { name = BodyMarker } }) },
        { "extra_fields", "extra_fields", () => Content(new { status = "suggested", suggestion = SuggestionMarker, note = BodyMarker }) },
        { "bad_status", "bad_status", () => Content(new { status = BodyMarker, suggestion = SuggestionMarker }) },
        { "null_suggestion", "bad_status", () => Content("{\"status\":\"suggested\",\"suggestion\":null}") },
        { "too_long", "too_long", () => Content(new { status = "suggested", suggestion = SuggestionMarker + new string('a', 6001) }) },
        { "malformed_content", "malformed_json", () => Content(BodyMarker + " not json " + SuggestionMarker) },
        { "no_choices", "malformed_json", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[],\"note\":\"" + BodyMarker + "\"}") } },
        { "over_32k", "over_32k", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(BodyMarker + new string('a', 40000)) } },
    };

    [Theory]
    [MemberData(nameof(InvalidOutputs))]
    public async Task InvalidOutputLogsAFixedReasonTokenOnly(string _, string reason, Func<HttpResponseMessage> response)
    {
        var (failure, sink, calls) = await Run(_ => response());
        Assert.Equal(("ai_invalid_output", 502), (failure.Code, failure.Status)); Assert.Equal(1, calls);
        var line = Assert.Single(sink.Lines);
        Assert.Equal(reason, line.Fields["Reason"]);
        Assert.Equal(200, line.Fields["HttpStatus"]);
        Assert.Equal("ai_invalid_output", line.Fields["Outcome"]);
        Assert.Equal(reason == "malformed_json", line.Fields["ExceptionType"] is not null);
        AssertNoLeak(sink);
    }

    [Fact]
    public async Task OpenCircuitIsLoggedWithoutAnyProviderCall()
    {
        var circuit = new DraftProviderCircuit();
        for (var i = 0; i < 3; i++) await Run(_ => Status(HttpStatusCode.BadRequest), circuit);
        var (failure, sink, calls) = await Run(_ => Status(HttpStatusCode.OK), circuit);
        Assert.Equal(("ai_circuit_open", 503), (failure.Code, failure.Status)); Assert.Equal(0, calls);
        AssertOneLine(sink, "ai_circuit_open", null, null, 0, null, null);
    }

    [Fact]
    public async Task ServiceWithoutALoggerStillWorks()
    {
        using var http = new HttpClient(new Transport(_ => Status(HttpStatusCode.BadRequest)));
        var failure = await Assert.ThrowsAsync<AiDraftFailure>(() => new OllamaDraftService(http, Config()).DraftAsync(Input, default));
        Assert.Equal("ai_unavailable", failure.Code);
    }
}

// Captures ILogger output as structured fields so a test can assert exactly what an operator would see.
internal sealed class LogSink : ILoggerProvider
{
    internal sealed record Line(string Category, LogLevel Level, string Text, IReadOnlyDictionary<string, object?> Fields, Exception? Exception);
    private readonly List<Line> lines = [];
    public IReadOnlyList<Line> Lines { get { lock (lines) return lines.ToArray(); } }
    public ILogger CreateLogger(string categoryName) => new Sink(this, categoryName);
    public void Dispose() { }
    private sealed class Sink(LogSink owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(p => p.Key, p => p.Value) ?? [];
            lock (owner.lines) owner.lines.Add(new(category, logLevel, formatter(state, exception), fields, exception));
        }
    }
}
