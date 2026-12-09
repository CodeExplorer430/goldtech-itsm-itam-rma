using System.Net;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Stub HttpMessageHandler responses shaped like docs/api/openapi-v1.json. MOCK: not evidence of backend integration.
[Trait("Kind", "Mock")]
public class HttpTicketApiTests
{
    private static readonly Guid Id = new("11111111-1111-1111-1111-111111111111");

    private static string TicketJson(string version = "3", string status = "InProgress") =>
        $$"""
        {"id":"{{Id}}","requesterId":"{{Id}}","reportedBy":"{{Id}}","technicianId":"{{Id}}","title":"t","description":"d","sourceChannel":"Web",
         "status":"{{status}}","version":{{version}},"findings":"","workCycle":1,"verifiedDiagnosisId":null,"createdAt":"2026-11-01T10:00:00+00:00"}
        """;

    [Fact]
    public async Task List_sends_limit_and_cursor_and_maps_tickets()
    {
        var handler = new StubHandler(_ => StubHandler.Json($$"""{"items":[{{TicketJson("\"7\"", "Bogus")}}],"nextCursor":"abc=="}"""));
        var api = new HttpTicketApi(StubHandler.Client(handler));

        var result = await api.ListAsync("a/b+c=", 25, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("/api/v1/tickets?limit=25&cursor=a%2Fb%2Bc%3D", handler.Requests.Single().PathAndQuery);
        Assert.Equal(TicketStatus.Unknown, result.Value!.Items.Single().Status);
        Assert.Equal(7, result.Value.Items.Single().Version);
        Assert.Equal("abc==", result.Value.NextCursor);
    }

    [Fact]
    public async Task Detail_reads_ticket_all_history_pages_and_diagnosis_and_uses_header_etag()
    {
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/diagnosis") => new HttpResponseMessage(HttpStatusCode.NoContent),
            var p when p.EndsWith("/history") && r.RequestUri.Query.Contains("after=5") =>
                StubHandler.Json("""{"items":[{"id":6,"actorId":"11111111-1111-1111-1111-111111111111","action":"worklogs","text":"b","at":"2026-11-01T10:02:00+00:00"}],"nextCursor":null}"""),
            var p when p.EndsWith("/history") =>
                StubHandler.Json("""{"items":[{"id":5,"actorId":"11111111-1111-1111-1111-111111111111","action":"start","text":null,"at":"2026-11-01T10:01:00+00:00"}],"nextCursor":"5"}"""),
            _ => StubHandler.Json(TicketJson(), etag: "\"3\""),
        });
        var api = new HttpTicketApi(StubHandler.Client(handler));

        var result = await api.GetDetailAsync(Id, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("\"3\"", result.Value!.Ticket.ETag);
        Assert.Null(result.Value.VerifiedDiagnosis);
        Assert.Equal([5L, 6L], result.Value.History.Select(h => h.Id));
        Assert.Equal(4, handler.Requests.Count);
    }

    [Theory]
    [InlineData("technical_history_forbidden", true)]
    [InlineData("forbidden", false)]
    [InlineData(null, false)]
    public async Task Only_the_technical_history_refusal_of_the_diagnosis_read_means_no_diagnosis(string? code, bool loads)
    {
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/diagnosis") => StubHandler.Json(code is null ? "{}" : $$"""{"code":"{{code}}"}""", HttpStatusCode.Forbidden),
            var p when p.EndsWith("/history") => StubHandler.Json("""{"items":[],"nextCursor":null}"""),
            _ => StubHandler.Json(TicketJson(), etag: "\"3\""),
        });

        var result = await new HttpTicketApi(StubHandler.Client(handler)).GetDetailAsync(Id, TestContext.Current.CancellationToken);

        Assert.Equal(loads, result.IsSuccess);
        Assert.Null(result.Value?.VerifiedDiagnosis);
        Assert.Equal(loads ? null : ApiErrorKind.Forbidden, result.Error?.Kind);
    }

    [Fact]
    public async Task A_withheld_diagnosis_is_said_to_be_hidden_not_missing_until_a_ticket_that_shows_it()
    {
        var withheld = true;
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/diagnosis") => withheld
                ? StubHandler.Json("""{"code":"technical_history_forbidden"}""", HttpStatusCode.Forbidden)
                : new HttpResponseMessage(HttpStatusCode.NoContent),
            var p when p.EndsWith("/history") => StubHandler.Json("""{"items":[],"nextCursor":null}"""),
            _ => StubHandler.Json(TicketJson(), etag: "\"3\""),
        });
        var detail = new TicketDetailViewModel(new HttpTicketApi(StubHandler.Client(handler)), TestSupport.SignedInTechnician());

        await detail.LoadCommand.ExecuteAsync(Id);
        Assert.Equal("Diagnosis details are not shown to you for this ticket.", detail.DiagnosisSummary);
        Assert.Equal("Findings are not shown to you for this ticket.", detail.FindingsState);
        Assert.Equal("Work log entries are not shown to you for this ticket.", detail.WorkLogEmptyText);
        detail.Findings = "typed before the ticket was reassigned";
        Assert.Equal("Unsaved changes", detail.FindingsState);

        withheld = false;
        await detail.LoadCommand.ExecuteAsync(Id);
        Assert.Equal("No verified diagnosis saved for this work cycle.", detail.DiagnosisSummary);
        Assert.Equal("Saved", detail.FindingsState);
        Assert.Equal("No work log entries yet.", detail.WorkLogEmptyText);
    }

    [Fact]
    public async Task Write_sends_if_match_idempotency_key_and_json_body_without_auth_in_adapter()
    {
        var handler = new StubHandler(_ => StubHandler.Json(TicketJson("4"), etag: "\"4\""));
        var api = new HttpTicketApi(StubHandler.Client(handler));

        var result = await api.SaveDiagnosisAsync(Id, "bad RAM", "memtest fail", "\"3\"", "key-1", TestContext.Current.CancellationToken);

        var seen = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"/api/v1/tickets/{Id}/diagnosis", seen.PathAndQuery);
        Assert.Equal("\"3\"", seen.Headers["If-Match"]);
        Assert.Equal("key-1", seen.Headers["Idempotency-Key"]);
        Assert.Contains("\"diagnosis\":\"bad RAM\"", seen.Body);
        Assert.Contains("\"evidence\":\"memtest fail\"", seen.Body);
        Assert.Equal("\"4\"", result.Value!.ETag);
    }

    [Fact]
    public async Task Manual_work_log_body_is_exactly_text_and_never_carries_a_draft_origin()
    {
        var handler = new ContractStubHandler(_ => StubHandler.Json(TicketJson("4"), etag: "\"4\""));
        var api = new HttpTicketApi(ContractStubHandler.Client(handler));

        var result = await api.AddWorkLogAsync(Id, "Reseated cable.", "\"3\"", "key-m", TestContext.Current.CancellationToken);

        var seen = Assert.Single(handler.Requests);
        Assert.True(result.IsSuccess);
        Assert.Equal($"/api/v1/tickets/{Id}/worklogs", seen.PathAndQuery);
        Assert.Equal("{\"text\":\"Reseated cable.\"}", seen.Body); // byte-identical to a client that has no AI feature
        Assert.DoesNotContain("draftOrigin", seen.Body, StringComparison.Ordinal);
        Assert.Equal("\"3\"", seen.Headers["If-Match"]);
        Assert.Equal("key-m", seen.Headers["Idempotency-Key"]);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task Accepted_draft_work_log_sends_the_origin_with_the_same_headers_and_a_contract_valid_body()
    {
        var handler = new ContractStubHandler(_ => StubHandler.Json(TicketJson("4"), etag: "\"4\""));
        var api = new HttpTicketApi(ContractStubHandler.Client(handler));

        var result = await api.AddWorkLogAsync(
            Id, "Hindi pa tested ang PC-004.", "\"3\"", "key-d", TestContext.Current.CancellationToken,
            new DraftOrigin("hindi pa tested ang PC-004", ReviewAccepted: true));

        var seen = Assert.Single(handler.Requests);
        Assert.True(result.IsSuccess);
        Assert.Equal(
            """{"text":"Hindi pa tested ang PC-004.","draftOrigin":{"sourceText":"hindi pa tested ang PC-004","reviewAccepted":true}}""",
            seen.Body);
        Assert.Equal("\"3\"", seen.Headers["If-Match"]);
        Assert.Equal("key-d", seen.Headers["Idempotency-Key"]);
        Assert.False(seen.Headers.ContainsKey("Authorization"));
        Assert.Equal("\"4\"", result.Value!.ETag);
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData(400, "invalid_draft_origin", ApiErrorKind.Validation)]
    [InlineData(412, "stale_version", ApiErrorKind.StaleVersion)]
    [InlineData(428, "precondition_required", ApiErrorKind.Server)]
    [InlineData(409, "invalid_transition", ApiErrorKind.Rejected)]
    [InlineData(403, "technician_required", ApiErrorKind.Forbidden)]
    public async Task Accepted_draft_work_log_failures_map_to_kind_and_code_without_server_text(int status, string code, ApiErrorKind kind)
    {
        var body = $$"""{"type":"about:blank","title":"{{code}}","status":{{status}},"detail":"SECRET detail","code":"{{code}}","correlationId":"c-2"}""";
        var handler = new ContractStubHandler(_ => StubHandler.Json(body, (HttpStatusCode)status));
        var api = new HttpTicketApi(ContractStubHandler.Client(handler));

        var result = await api.AddWorkLogAsync(Id, "text", "\"3\"", "k", TestContext.Current.CancellationToken, new DraftOrigin("source", true));

        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal(code, result.Error.Code);
        Assert.DoesNotContain("SECRET", result.Error.UserMessage, StringComparison.Ordinal);
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData(401, ApiErrorKind.Unauthorized)]
    [InlineData(403, ApiErrorKind.Forbidden)]
    [InlineData(404, ApiErrorKind.NotFound)]
    [InlineData(409, ApiErrorKind.Rejected)]
    [InlineData(412, ApiErrorKind.StaleVersion)]
    [InlineData(400, ApiErrorKind.Validation)]
    [InlineData(429, ApiErrorKind.RateLimited)]
    [InlineData(428, ApiErrorKind.Server)]
    [InlineData(500, ApiErrorKind.Server)]
    [InlineData(503, ApiErrorKind.Server)]
    public async Task Http_status_maps_to_error_kind_with_code_and_correlation_but_no_body_text(int status, ApiErrorKind kind)
    {
        var body = """{"status":0,"title":"SECRET ticket text","detail":"SECRET detail","code":"some_code","correlationId":"corr-9"}""";
        var api = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json(body, (HttpStatusCode)status))));

        var result = await api.ResolveAsync(Id, "done", "\"3\"", "k", TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal("some_code", result.Error.Code);
        Assert.Equal("corr-9", result.Error.CorrelationId);
        Assert.DoesNotContain("SECRET", result.Error.UserMessage);
    }

    [Fact]
    public async Task Non_json_error_body_still_maps_by_status()
    {
        var api = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>proxy</html>") })));

        var result = await api.GetDetailAsync(Id, TestContext.Current.CancellationToken);

        Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
        Assert.Equal("http_502", result.Error.Code);
    }

    [Fact]
    public async Task Network_failure_timeout_and_bad_json_are_reported_not_thrown()
    {
        var network = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("down"))));
        var timeout = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => throw new TaskCanceledException("timeout"))));
        var garbage = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json("{not json"))));
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(ApiErrorKind.Network, (await network.ListAsync(null, 10, ct)).Error!.Kind);
        Assert.Equal(ApiErrorKind.Timeout, (await timeout.ListAsync(null, 10, ct)).Error!.Kind);
        var bad = await garbage.ListAsync(null, 10, ct);
        Assert.Equal(ApiErrorKind.Server, bad.Error!.Kind);
        Assert.Equal("invalid_response", bad.Error.Code);
    }

    [Fact]
    public async Task User_cancellation_propagates()
    {
        var api = new HttpTicketApi(StubHandler.Client(new StubHandler(_ => throw new TaskCanceledException("cancelled"))));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.ListAsync(null, 10, cts.Token));
    }

    [Fact]
    public async Task Bearer_handler_attaches_token_only_when_signed_in_and_never_in_url()
    {
        var inner = new StubHandler(_ => StubHandler.Json("""{"items":[],"nextCursor":null}"""));
        var session = new SessionState();
        var client = new HttpClient(new BearerHandler(session, new Uri("https://api.test/")) { InnerHandler = inner }) { BaseAddress = new Uri("https://api.test/") };
        var api = new HttpTicketApi(client);
        var ct = TestContext.Current.CancellationToken;

        await api.ListAsync(null, 10, ct);
        session.SetPendingToken("opaque-secret");
        await api.ListAsync(null, 10, ct);

        Assert.False(inner.Requests[0].Headers.ContainsKey("Authorization"));
        Assert.Equal("Bearer opaque-secret", inner.Requests[1].Headers["Authorization"]);
        Assert.DoesNotContain("opaque-secret", inner.Requests[1].PathAndQuery);
    }

    [Theory]
    [InlineData("https://evil.test/api/v1/tickets")]
    [InlineData("http://desk.test/api/v1/tickets")]
    [InlineData("https://desk.test:8443/api/v1/tickets")]
    public async Task Bearer_handler_never_sends_the_token_to_another_origin(string url)
    {
        var inner = new StubHandler(_ => StubHandler.Json("{}"));
        var session = new SessionState();
        session.SetPendingToken("opaque-secret");
        using var client = new HttpClient(new BearerHandler(session, new Uri("https://desk.test/")) { InnerHandler = inner });

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer caller-supplied");
        await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.False(inner.Requests.Single().Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Error_messages_and_problem_details_never_echo_the_token_or_server_text()
    {
        const string secret = "opaque-secret";
        var inner = new StubHandler(_ => StubHandler.Json(
            $$"""{"title":"leak {{secret}}","detail":"Bearer {{secret}}","code":"forbidden","correlationId":"c-1"}""",
            HttpStatusCode.Forbidden));
        var session = new SessionState();
        session.SetPendingToken(secret);
        using var client = new HttpClient(new BearerHandler(session, new Uri("https://api.test/")) { InnerHandler = inner }) { BaseAddress = new Uri("https://api.test/") };
        var api = new HttpTicketApi(client);

        var result = await api.ListAsync(null, 10, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        var shown = $"{result.Error} {result.Error!.UserMessage}";
        Assert.DoesNotContain(secret, shown, StringComparison.Ordinal);
        Assert.DoesNotContain("leak", shown, StringComparison.Ordinal);
        Assert.Contains("c-1", result.Error.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Auth_login_logout_and_me_follow_contract()
    {
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/v1/auth/login" => StubHandler.Json("""{"accessToken":"tok","tokenType":"Bearer","expiresAt":"2026-11-02T10:00:00+00:00"}"""),
            "/api/v1/auth/me" => StubHandler.Json("""{"id":"11111111-1111-1111-1111-111111111111","roles":["Technician"]}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent),
        });
        var auth = new HttpAuthApi(StubHandler.Client(handler));
        var ct = TestContext.Current.CancellationToken;

        var login = await auth.LoginAsync("tech", "pw", ct);
        var me = await auth.MeAsync(ct);
        var logout = await auth.LogoutAsync(ct);

        Assert.Equal("tok", login.Value!.AccessToken);
        Assert.Contains("\"useCookies\":false", handler.Requests[0].Body);
        Assert.True(me.Value!.IsTechnician);
        Assert.True(logout.IsSuccess);
    }

    [Fact]
    public async Task Auth_login_without_token_is_a_server_error()
    {
        var auth = new HttpAuthApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json("""{"expiresAt":"2026-11-02T10:00:00+00:00"}"""))));

        var login = await auth.LoginAsync("tech", "pw", TestContext.Current.CancellationToken);

        Assert.Equal(ApiErrorKind.Server, login.Error!.Kind);
    }
}
