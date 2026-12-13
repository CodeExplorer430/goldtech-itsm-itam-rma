using System.Net;
using System.Text.Json;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Tests;

// HttpAiDraftApi against a stub server that checks every request and canned response against the pinned contract snapshot.
// MOCK: not evidence of backend or model behaviour. Synthetic text only.
[Trait("Kind", "Mock")]
public class HttpAiDraftApiTests
{
    private const string Route = "/api/v1/ai/document-drafts";
    private const string Note = "Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed";
    private static readonly Guid TicketId = new("22222222-2222-2222-2222-222222222222");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ok(string status = "suggested", string? suggestion = "Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed.", string warnings = "[]", string version = "7", string? source = Note) =>
        JsonSerializer.Serialize(new
        {
            status,
            suggestion,
            warnings = JsonDocument.Parse(warnings).RootElement,
            requiresUserReview = true,
            sourceText = source,
            sourceVersion = JsonDocument.Parse(version).RootElement,
        });

    private static string Problem(int status, string code) =>
        JsonSerializer.Serialize(new { type = "about:blank", title = code, status, detail = "SECRET server detail", code, correlationId = "corr-7" });

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, status == HttpStatusCode.OK ? "application/json" : "application/problem+json") };

    private static AiDraftRequest Request(string text = Note, string? language = null, long? version = 7, AiDraftTask task = AiDraftTask.RefineWorklog) =>
        new(task, TicketId, text, language, version);

    private static (HttpAiDraftApi Api, ContractStubHandler Handler) Api(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new ContractStubHandler(respond);
        return (new HttpAiDraftApi(ContractStubHandler.Client(handler)), handler);
    }

    [Fact]
    public async Task Request_goes_to_the_documented_route_with_exactly_the_documented_body_and_no_extra_headers()
    {
        var (api, handler) = Api(_ => Json(Ok()));

        var result = await api.DraftAsync(Request(language: "taglish"), Ct);

        Assert.True(result.IsSuccess);
        var seen = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal(Route, seen.PathAndQuery);
        using var body = JsonDocument.Parse(seen.Body);
        Assert.Equal(
            ["language", "recordId", "recordKind", "sourceText", "sourceVersion", "task"],
            body.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("refine_worklog", body.RootElement.GetProperty("task").GetString());
        Assert.Equal("ticket", body.RootElement.GetProperty("recordKind").GetString());
        Assert.Equal(TicketId, body.RootElement.GetProperty("recordId").GetGuid());
        Assert.Equal(7, body.RootElement.GetProperty("sourceVersion").GetInt64());
        Assert.Equal(Note, body.RootElement.GetProperty("sourceText").GetString());
        Assert.Equal("taglish", body.RootElement.GetProperty("language").GetString());
        Assert.False(seen.Headers.ContainsKey("Authorization"), "the adapter never adds credentials; only the shared handler does");
        Assert.False(seen.Headers.ContainsKey("If-Match"));
        Assert.False(seen.Headers.ContainsKey("Idempotency-Key"));
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData(null, "en")]
    [InlineData("en", "en")]
    [InlineData("fil", "fil")]
    [InlineData("taglish", "taglish")]
    public async Task Language_defaults_to_english_and_passes_the_three_contract_values(string? chosen, string sent)
    {
        var (api, handler) = Api(_ => Json(Ok()));

        await api.DraftAsync(Request(language: chosen), Ct);

        using var body = JsonDocument.Parse(handler.Requests.Single().Body);
        Assert.Equal(sent, body.RootElement.GetProperty("language").GetString());
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData("""{"external":true,"provider":"p","model":"m"}""", true)]
    [InlineData("""{"external":false,"provider":"p","model":"m"}""", false)]
    [InlineData("null", null)]
    [InlineData(null, null)]
    public async Task Only_the_external_flag_is_read_from_provenance(string? provenance, bool? expected)
    {
        var body = provenance is null ? Ok() : Ok()[..^1] + ",\"provenance\":" + provenance + "}";
        var (api, _) = Api(_ => Json(body));

        var result = await api.DraftAsync(Request(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value!.External);
    }

    [Fact]
    public async Task Suggested_response_maps_every_field_including_the_server_echo()
    {
        var (api, handler) = Api(_ => Json(Ok(version: "\"7\"")));

        var result = await api.DraftAsync(Request(), Ct);

        var draft = result.Value!;
        Assert.Equal(AiDraftStatus.Suggested, draft.Status);
        Assert.Equal("Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed.", draft.Suggestion);
        Assert.Empty(draft.Warnings);
        Assert.True(draft.RequiresUserReview);
        Assert.Equal(Note, draft.SourceText);
        Assert.Equal(7, draft.SourceVersion); // the contract allows the int64 as a string
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData("fidelity_review_required")]
    [InlineData("remove_sensitive_input")]
    [InlineData("instruction_like_source")]
    public async Task Needs_clarification_carries_the_documented_warning_and_no_suggestion(string warning)
    {
        var (api, handler) = Api(_ => Json(Ok("needs_clarification", null, $"[\"{warning}\"]")));

        var result = await api.DraftAsync(Request(), Ct);

        var draft = result.Value!;
        Assert.Equal(AiDraftStatus.NeedsClarification, draft.Status);
        Assert.Null(draft.Suggestion);
        Assert.Equal([warning], draft.Warnings);
        Assert.Equal(Note, draft.SourceText);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task The_published_wire_example_is_read_unchanged()
    {
        var example = ContractSnapshot.Example("ai-draft");
        var (api, handler) = Api(_ => Json(example.GetProperty("response").GetRawText()));

        var result = await api.DraftAsync(Request("Hindi pa tested ang PC-004. Possible cable fault; 2 cables observed.", "taglish", null), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(example.GetProperty("response").GetProperty("suggestion").GetString(), result.Value!.Suggestion);
        Assert.Null(result.Value.SourceVersion);
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData(400, "ai_invalid_input", ApiErrorKind.Validation)]
    [InlineData(401, "http_401", ApiErrorKind.Unauthorized)]
    [InlineData(403, "ai_context_required", ApiErrorKind.Forbidden)]
    [InlineData(404, "not_found", ApiErrorKind.NotFound)]
    [InlineData(412, "stale_source_version", ApiErrorKind.StaleVersion)]
    [InlineData(413, "ai_context_too_large", ApiErrorKind.Server)]
    [InlineData(428, "source_version_required", ApiErrorKind.Server)]
    [InlineData(429, "ai_busy", ApiErrorKind.RateLimited)]
    [InlineData(502, "ai_invalid_output", ApiErrorKind.Server)]
    [InlineData(503, "ai_unavailable", ApiErrorKind.Server)]
    [InlineData(503, "ai_configuration", ApiErrorKind.Server)]
    [InlineData(504, "ai_timeout", ApiErrorKind.Server)]
    public async Task Every_documented_failure_maps_to_a_kind_and_code_and_leaks_nothing(int status, string code, ApiErrorKind kind)
    {
        var (api, handler) = Api(_ => Json(Problem(status, code), (HttpStatusCode)status));

        var result = await api.DraftAsync(Request(), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal(code, result.Error.Code);
        Assert.Equal("corr-7", result.Error.CorrelationId);
        var shown = $"{result.Error} {result.Error.UserMessage} {AiDraftMessages.For(result.Error)}";
        Assert.DoesNotContain("SECRET", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("PC-004", shown, StringComparison.Ordinal);
        Assert.Contains(AiDraftMessages.ManualStillWorks, AiDraftMessages.For(result.Error), StringComparison.Ordinal);
        Assert.Single(handler.Requests); // never retried
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task A_non_json_error_body_still_maps_by_status()
    {
        // A proxy page is not a contract response, so this one uses the plain stub rather than the contract-checking one.
        var plain = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>proxy</html>") });
        var api = new HttpAiDraftApi(StubHandler.Client(plain));

        var result = await api.DraftAsync(Request(), Ct);

        Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
        Assert.Equal("http_502", result.Error.Code);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("""{"status":"approved","suggestion":"x","warnings":[],"requiresUserReview":true,"sourceText":"x","sourceVersion":1}""")]
    [InlineData("""{"status":"suggested","suggestion":null,"warnings":[],"requiresUserReview":true,"sourceText":"x","sourceVersion":1}""")]
    [InlineData("""{"status":"suggested","suggestion":"x","warnings":[],"requiresUserReview":true,"sourceVersion":1}""")]
    [InlineData("""{"status":"needs_clarification","suggestion":null,"warnings":[],"requiresUserReview":true,"sourceVersion":1}""")]
    [InlineData("""{"status":"suggested","suggestion":"x","warnings":[],"requiresUserReview":true,"sourceText":"x","sourceVersion":"abc"}""")]
    [InlineData("null")]
    public async Task A_malformed_or_incomplete_success_body_is_an_invalid_response(string body)
    {
        var (api, _) = Api(_ => Json(body));

        var result = await api.DraftAsync(Request(), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
        Assert.Equal("invalid_response", result.Error.Code);
    }

    [Fact]
    public async Task A_network_failure_is_reported_not_thrown_and_not_retried()
    {
        var (api, handler) = Api(_ => throw new HttpRequestException("down"));

        var result = await api.DraftAsync(Request(), Ct);

        Assert.Equal(ApiErrorKind.Network, result.Error!.Kind);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task The_shared_client_timeout_is_a_timeout_error_and_the_request_is_not_repeated()
    {
        // The real shared HttpClient has a 30 s timeout while the server allows about 30 s for the model, so the client can give up first.
        using var hanging = new HangingHandler();
        using var client = new HttpClient(hanging) { BaseAddress = new Uri("https://api.test/"), Timeout = TimeSpan.FromMilliseconds(150) };
        var api = new HttpAiDraftApi(client);

        var result = await api.DraftAsync(Request(), Ct);

        Assert.Equal(ApiErrorKind.Timeout, result.Error!.Kind);
        Assert.Equal(1, hanging.Calls);
        Assert.Contains(AiDraftMessages.ManualStillWorks, AiDraftMessages.For(result.Error), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_caller_cancellation_propagates_instead_of_becoming_an_error()
    {
        var (api, _) = Api(_ => throw new TaskCanceledException("cancelled"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.DraftAsync(Request(), cts.Token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t")]
    public async Task Blank_text_is_never_sent(string text)
    {
        var (api, handler) = Api(_ => Json(Ok()));

        var result = await api.DraftAsync(Request(text), Ct);

        Assert.Equal(ApiErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("ai_invalid_input", result.Error.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Text_at_the_server_limit_is_sent_and_one_character_more_is_not()
    {
        var (api, handler) = Api(_ => Json(Ok(source: "x")));

        var atLimit = await api.DraftAsync(Request(new string('a', AiDraftLimits.MaxSourceLength)), Ct);
        var over = await api.DraftAsync(Request(new string('a', AiDraftLimits.MaxSourceLength + 1)), Ct);

        Assert.True(atLimit.IsSuccess);
        Assert.Equal("ai_invalid_input", over.Error!.Code);
        Assert.Single(handler.Requests);
        Assert.Equal(4000, AiDraftLimits.MaxSourceLength); // DraftEndpoints.cs rejects Length > 4000
    }

    [Fact]
    public async Task An_unknown_language_is_never_sent()
    {
        var (api, handler) = Api(_ => Json(Ok()));

        var result = await api.DraftAsync(Request(language: "klingon"), Ct);

        Assert.Equal("ai_invalid_input", result.Error!.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Report_narrative_drafting_sends_record_kind_and_refuses_missing_record_context()
    {
        var (api, handler) = Api(_ => Json(Ok()));

        var missingContext = await api.DraftAsync(new AiDraftRequest(AiDraftTask.DraftReportNarrative, null, "", "en", null, false, "product_service_case"), Ct);
        Assert.Equal("ai_invalid_input", missingContext.Error!.Code);
        Assert.Empty(handler.Requests);

        var ok = await api.DraftAsync(new AiDraftRequest(AiDraftTask.DraftReportNarrative, TicketId, "", "en", 7, false, "product_service_case"), Ct);
        Assert.True(ok.IsSuccess);
        var sent = Assert.Single(handler.Requests);
        Assert.Contains("\"task\":\"draft_report_narrative\"", sent.Body, StringComparison.Ordinal);
        Assert.Contains("\"recordKind\":\"product_service_case\"", sent.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_bearer_token_is_attached_only_by_the_shared_handler_and_never_to_the_body_or_url()
    {
        var inner = new ContractStubHandler(_ => Json(Ok()));
        var session = new SessionState();
        session.SetPendingToken("opaque-secret");
        using var client = new HttpClient(new BearerHandler(session, new Uri("https://api.test/")) { InnerHandler = inner }) { BaseAddress = new Uri("https://api.test/") };

        await new HttpAiDraftApi(client).DraftAsync(Request(), Ct);

        var seen = Assert.Single(inner.Requests);
        Assert.Equal("Bearer opaque-secret", seen.Headers["Authorization"]);
        Assert.DoesNotContain("opaque-secret", seen.PathAndQuery + seen.Body, StringComparison.Ordinal);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }
}
