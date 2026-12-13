using System.Net;
using System.Text.Json;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

// Stub HttpMessageHandler responses shaped like the published product-service contract (pinned OpenAPI snapshot). Every request the
// adapter sends and every canned success body is checked against the pinned contract. MOCK: not evidence of backend integration.
[Trait("Kind", "Mock")]
public class HttpRmaAssessmentApiTests
{
    private const string Base = "/api/v1/product-service-cases";
    private static readonly Guid Id = new("11111111-2222-4333-8444-555555555555");
    private static readonly Guid Tech = new("d4e5f6a7-0000-4000-8000-0000000000a1");
    private static readonly Guid Staff = new("00000000-0000-0000-0000-0000000000b7");
    private static readonly Guid ProductId = new("66666666-7777-4888-8999-000000000000");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Str(string? value) => JsonSerializer.Serialize(value);

    private static string CaseJson(
        string status = "Assessing", string version = "3", string number = "42", string? technician = null, string findings = "F", string disposition = "D", string evidence = "E",
        string? releasedAt = null) =>
        $$$"""
        {"case":{"id":"{{{Id}}}","number":{{{number}}},"productId":"{{{ProductId}}}","intakeBy":"{{{Staff}}}","receivedAt":"2026-10-02T09:30:00+08:00",
          "technicianId":{{{(technician is null ? Str(Tech.ToString()) : technician)}}},"status":"{{{status}}}","reportedIssue":"No video output.","intakeCondition":"Scratches.",
          "findings":{{{Str(findings)}}},"disposition":{{{Str(disposition)}}},"evidence":{{{Str(evidence)}}},"version":{{{version}}}},
         "product":{"id":"{{{ProductId}}}","customerReference":"RET-TEST-42","model":"Example dock X-1 (synthetic)","serialNumber":"SYN-DCK-000042"},
         "rma":{"id":"{{{Guid.Empty}}}","caseId":"{{{Id}}}","reference":"GT-RMA-000042","recipientReference":null,"externalApprovalReference":null,"releasedBy":null,"releasedAt":{{{(releasedAt is null ? "null" : Str(releasedAt))}}}}}
        """;

    private static string PageJson(string items, string? next = null) => $$"""{"items":[{{items}}],"nextCursor":{{next ?? "null"}}}""";

    private static HttpResponseMessage Ok(string json, string? etag = null) => StubHandler.Json(json, HttpStatusCode.OK, etag);

    private static (ContractStubHandler Handler, HttpRmaAssessmentApi Api) Setup(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new ContractStubHandler(respond);
        return (handler, new HttpRmaAssessmentApi(ContractStubHandler.Client(handler)));
    }

    // ---- reads ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task List_requests_the_first_page_and_maps_every_case_field()
    {
        var (handler, api) = Setup(_ => Ok(PageJson(CaseJson(releasedAt: "2026-10-03T01:00:00Z"))));

        var result = await api.ListCasesAsync(Ct);

        Assert.True(result.IsSuccess);
        var seen = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal($"{Base}?limit=100", seen.PathAndQuery);
        Assert.False(seen.Headers.ContainsKey("Authorization"));
        Assert.False(seen.Headers.ContainsKey("If-Match") || seen.Headers.ContainsKey("Idempotency-Key"));
        Assert.False(result.Value!.IsTruncated);
        var c = Assert.Single(result.Value.Items);
        Assert.Equal((Id, 42L, "GT-RMA-000042", Staff, Tech, CaseStage.Assessing), (c.CaseId, c.Number, c.Reference, c.IntakeBy, c.TechnicianId!.Value, c.Stage));
        Assert.Equal(new DateTimeOffset(2026, 10, 2, 9, 30, 0, TimeSpan.FromHours(8)), c.ReceivedAt);
        Assert.Equal(("No video output.", "Scratches.", "F", "D", "E"), (c.ReportedIssue, c.IntakeCondition, c.Findings, c.Disposition, c.Evidence));
        Assert.Equal(new CustomerProduct(ProductId, "RET-TEST-42", "Example dock X-1 (synthetic)", "SYN-DCK-000042"), c.Product);
        Assert.Equal(new DateTimeOffset(2026, 10, 3, 1, 0, 0, TimeSpan.Zero), c.ReleasedAt);
        Assert.Equal((3L, "\"3\""), (c.Version, c.ETag)); // list responses carry no ETag header: derived from the version
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task List_follows_numeric_cursors_given_as_strings_or_numbers_until_the_server_stops()
    {
        var (handler, api) = Setup(r => r.RequestUri!.Query.Contains("after=42", StringComparison.Ordinal)
            ? Ok(PageJson(CaseJson(number: "\"43\""), null))
            : Ok(PageJson(CaseJson(), "\"42\"")));

        var result = await api.ListCasesAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([42L, 43L], result.Value!.Items.Select(i => i.Number));
        Assert.Equal([$"{Base}?limit=100", $"{Base}?limit=100&after=42"], handler.Requests.Select(r => r.PathAndQuery));
        Assert.False(result.Value.IsTruncated);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task List_stops_at_the_page_bound_and_reports_truncation()
    {
        var calls = 0;
        var (handler, api) = Setup(_ => Ok(PageJson(CaseJson(), (++calls * 10).ToString(System.Globalization.CultureInfo.InvariantCulture))));

        var result = await api.ListCasesAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.IsTruncated);
        Assert.Equal(HttpRmaAssessmentApi.MaxCasePages, handler.Requests.Count);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task List_stops_on_a_cursor_that_does_not_advance_instead_of_looping()
    {
        var (handler, api) = Setup(_ => Ok(PageJson(CaseJson(), "7")));

        var result = await api.ListCasesAsync(Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_response", result.Error!.Code);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("Received", CaseStage.Received)]
    [InlineData("Assigned", CaseStage.Assigned)]
    [InlineData("Assessing", CaseStage.Assessing)]
    [InlineData("Assessed", CaseStage.Assessed)]
    [InlineData("Released", CaseStage.Released)]
    [InlineData("Quarantined", CaseStage.Unknown)]
    public void Server_status_text_maps_to_the_stage_and_unknown_values_are_never_guessed(string status, CaseStage expected) =>
        Assert.Equal(expected, RmaPresentation.ParseStage(status));

    [Fact]
    public async Task Get_reads_one_case_and_prefers_the_etag_header_over_the_body_version()
    {
        var (handler, api) = Setup(_ => Ok(CaseJson(version: "5", technician: "null"), "\"6\""));

        var result = await api.GetCaseAsync(Id, Ct);

        Assert.Equal($"{Base}/{Id}", handler.Requests.Single().PathAndQuery);
        Assert.Equal("\"6\"", result.Value!.ETag);
        Assert.Equal(5, result.Value.Version);
        Assert.Null(result.Value.TechnicianId);
        Assert.Null(result.Value.ReleasedAt);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task Get_falls_back_to_the_quoted_version_when_the_etag_header_is_missing()
    {
        var (_, api) = Setup(_ => Ok(CaseJson(version: "9")));

        var result = await api.GetCaseAsync(Id, Ct);

        Assert.Equal("\"9\"", result.Value!.ETag);
    }

    [Fact]
    public async Task History_reads_all_pages_in_order_and_derives_a_short_summary_only_for_assessment_revisions()
    {
        // The real server serialises the command with default (Pascal case) names; both casings must work.
        const string Revision = """{"TechnicianId":null,"Findings":"F","Disposition":"Recommend repair - note","Evidence":"E","RecipientReference":null,"ExternalApprovalReference":null}""";
        var lastPage = $$"""{"items":[{"id":3,"caseId":"{{Id}}","actorId":"{{Tech}}","action":"assessment","status":"Assessing","detail":{{Str(Revision)}},"at":"2026-10-02T10:02:00Z"}],"nextCursor":null}""";
        var firstPage = $$"""{"items":[{"id":1,"caseId":"{{Id}}","actorId":"{{Staff}}","action":"intake","status":"Received","detail":"A very long customer text that must not become a summary","at":"2026-10-02T09:30:00Z"},{"id":2,"caseId":"{{Id}}","actorId":"{{Tech}}","action":"start","status":"Assessing","detail":"{}","at":"2026-10-02T10:00:00Z"}],"nextCursor":2}""";
        var (handler, api) = Setup(r => Ok(r.RequestUri!.Query.Contains("after=2", StringComparison.Ordinal) ? lastPage : firstPage));

        var result = await api.GetHistoryAsync(Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([$"{Base}/{Id}/history?limit=100", $"{Base}/{Id}/history?limit=100&after=2"], handler.Requests.Select(r => r.PathAndQuery));
        var entries = result.Value!.Entries;
        Assert.Equal([1L, 2L, 3L], entries.Select(e => e.Id));
        Assert.Equal(["intake", "start", "assessment"], entries.Select(e => e.Action));
        Assert.Equal(["Received", "Assessing", "Assessing"], entries.Select(e => e.Status));
        Assert.Equal([null, null, "Recommend repair - note"], entries.Select(e => e.Summary));
        Assert.Equal(Tech, entries[2].Actor);
        Assert.Equal(new DateTimeOffset(2026, 10, 2, 10, 2, 0, TimeSpan.Zero), entries[2].At);
        Assert.False(result.Value.IsTruncated);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task History_is_bounded_and_flags_truncation()
    {
        var calls = 0;
        var (handler, api) = Setup(_ => Ok($$"""{"items":[],"nextCursor":{{++calls}}}"""));

        var result = await api.GetHistoryAsync(Id, Ct);

        Assert.True(result.Value!.IsTruncated);
        Assert.Equal(HttpRmaAssessmentApi.MaxHistoryPages, handler.Requests.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"id\":1,\"actorId\":\"x\"}")]
    [InlineData("[]")]
    [InlineData("{\"disposition\":5}")]
    [InlineData("{\"Disposition\":\"\"}")]
    [InlineData("")]
    public void History_summary_never_throws_on_odd_detail(string detail) =>
        Assert.Null(HistoryPresentation.Summarize("assessment", detail));

    [Theory]
    [InlineData("{\"disposition\":\"lower\"}", "lower")]
    [InlineData("{\"Disposition\":\"Pascal\"}", "Pascal")]
    public void History_summary_reads_the_disposition_in_either_casing(string detail, string expected) =>
        Assert.Equal(expected, HistoryPresentation.Summarize("assessment", detail));

    [Fact]
    public async Task Report_reads_the_server_record_and_draft_flag_and_ignores_any_signature_text()
    {
        var (handler, api) = Setup(_ => Ok($$"""{"record":{{CaseJson(status: "Assessed")}},"physicalSignature":"SIGNED BY SOMEONE","approvalSignature":"APPROVED","isDraft":false}"""));

        var result = await api.GetReportAsync(Id, Ct);

        Assert.Equal($"{Base}/{Id}/report", handler.Requests.Single().PathAndQuery);
        Assert.False(result.Value!.IsDraft);
        Assert.Equal(CaseStage.Assessed, result.Value.Record.Stage);
        var printed = ServiceReportBuilder.Build(result.Value);
        Assert.DoesNotContain("SIGNED BY", printed.ToPlainText());
        Assert.DoesNotContain("APPROVED", printed.ToPlainText());
        Assert.All(printed.Signatures, s => Assert.Equal(string.Empty, s.Signature));
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task Report_marks_a_draft_when_the_server_says_so()
    {
        var (handler, api) = Setup(_ => Ok($$"""{"record":{{CaseJson()}},"physicalSignature":"","approvalSignature":"","isDraft":true}"""));

        var result = await api.GetReportAsync(Id, Ct);

        Assert.True(result.Value!.IsDraft);
        Assert.True(ServiceReportBuilder.Build(result.Value).IsDraft);
        Assert.Empty(handler.Violations);
    }

    // ---- writes -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Start_posts_an_empty_command_with_if_match_and_idempotency_key_and_no_auth_of_its_own()
    {
        var (handler, api) = Setup(_ => Ok(CaseJson(status: "Assessing", version: "4"), "\"4\""));

        var result = await api.StartAssessmentAsync(Id, "\"3\"", "key-start", Ct);

        var seen = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"{Base}/{Id}/start", seen.PathAndQuery);
        Assert.Equal("\"3\"", seen.Headers["If-Match"]);
        Assert.Equal("key-start", seen.Headers["Idempotency-Key"]);
        Assert.False(seen.Headers.ContainsKey("Authorization"));
        Assert.False(seen.Headers.ContainsKey("X-CSRF-TOKEN"));
        Assert.Equal("{}", seen.Body);
        Assert.Equal("\"4\"", result.Value!.ETag);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task Save_posts_exactly_findings_disposition_and_evidence()
    {
        var (handler, api) = Setup(_ => Ok(CaseJson(version: "5"), "\"5\""));
        var text = new AssessmentText("1. line \"quoted\"\nsecond", "Recommend repair", "REPAIR\n1. step");

        var result = await api.SaveAssessmentAsync(Id, text, "\"4\"", "key-save", Ct);

        var seen = Assert.Single(handler.Requests);
        Assert.Equal($"{Base}/{Id}/assessment", seen.PathAndQuery);
        Assert.Equal("\"4\"", seen.Headers["If-Match"]);
        Assert.Equal("key-save", seen.Headers["Idempotency-Key"]);
        using var body = JsonDocument.Parse(seen.Body);
        Assert.Equal(["disposition", "evidence", "findings"], body.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(text.Findings, body.RootElement.GetProperty("findings").GetString());
        Assert.Equal(text.Disposition, body.RootElement.GetProperty("disposition").GetString());
        Assert.Equal(text.Evidence, body.RootElement.GetProperty("evidence").GetString());
        Assert.Equal(5, result.Value!.Version);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task Complete_posts_an_empty_command_and_returns_the_assessed_case()
    {
        var (handler, api) = Setup(_ => Ok(CaseJson(status: "Assessed", version: "6"), "\"6\""));

        var result = await api.CompleteAssessmentAsync(Id, "\"5\"", "key-complete", Ct);

        var seen = Assert.Single(handler.Requests);
        Assert.Equal($"{Base}/{Id}/complete", seen.PathAndQuery);
        Assert.Equal("\"5\"", seen.Headers["If-Match"]);
        Assert.Equal("key-complete", seen.Headers["Idempotency-Key"]);
        Assert.Equal("{}", seen.Body);
        Assert.Equal(CaseStage.Assessed, result.Value!.Stage);
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task A_write_without_an_etag_in_the_response_uses_the_quoted_body_version()
    {
        var (_, api) = Setup(_ => Ok(CaseJson(version: "8")));

        var result = await api.CompleteAssessmentAsync(Id, "\"7\"", "k", Ct);

        Assert.Equal("\"8\"", result.Value!.ETag);
    }

    // ---- errors -----------------------------------------------------------------------------------------------------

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
    public async Task Every_status_maps_to_an_error_kind_with_code_and_correlation_but_no_body_text(int status, ApiErrorKind kind)
    {
        const string Body = """{"status":0,"title":"SECRET customer text","detail":"SECRET detail","code":"some_code","correlationId":"corr-9"}""";
        var operations = new Func<HttpRmaAssessmentApi, Task<ApiResult<RmaCase>>>[]
        {
            api => api.StartAssessmentAsync(Id, "\"1\"", "k", Ct),
            api => api.SaveAssessmentAsync(Id, new AssessmentText("f", "d", "e"), "\"1\"", "k", Ct),
            api => api.CompleteAssessmentAsync(Id, "\"1\"", "k", Ct),
            api => api.GetCaseAsync(Id, Ct),
        };

        foreach (var operation in operations)
        {
            var (handler, api) = Setup(_ => StubHandler.Json(Body, (HttpStatusCode)status));
            var result = await operation(api);

            Assert.False(result.IsSuccess);
            Assert.Equal(kind, result.Error!.Kind);
            Assert.Equal("some_code", result.Error.Code);
            Assert.Equal("corr-9", result.Error.CorrelationId);
            Assert.DoesNotContain("SECRET", result.Error.UserMessage);
            Assert.DoesNotContain("SECRET", RmaErrorText.For(result.Error));
            Assert.Empty(handler.Violations);
        }
    }

    [Theory]
    [InlineData(403, "assigned_technician_required", ApiErrorKind.Forbidden, "assigned to this case")]
    [InlineData(409, "assessment_required", ApiErrorKind.Rejected, "requires saved findings")]
    [InlineData(409, "invalid_transition", ApiErrorKind.Rejected, "current stage")]
    [InlineData(409, "idempotency_mismatch", ApiErrorKind.Rejected, "different content")]
    [InlineData(400, "invalid_assessment", ApiErrorKind.Validation, "none blank")]
    [InlineData(412, "stale_version", ApiErrorKind.StaleVersion, "changed by someone else")]
    [InlineData(428, "precondition_required", ApiErrorKind.Server, "case version")]
    public async Task Documented_server_codes_reach_the_user_as_fixed_clear_text(int status, string code, ApiErrorKind kind, string text)
    {
        var (_, api) = Setup(_ => StubHandler.Json($$"""{"title":"{{code}}","status":{{status}},"code":"{{code}}","correlationId":"corr-1"}""", (HttpStatusCode)status));

        var result = await api.CompleteAssessmentAsync(Id, "\"1\"", "k", Ct);

        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal(code, result.Error.Code);
        Assert.Contains(text, RmaErrorText.For(result.Error));
    }

    [Fact]
    public async Task Every_read_maps_the_documented_statuses()
    {
        foreach (var status in new[] { 400, 401, 403, 404 })
        {
            var (_, api) = Setup(_ => StubHandler.Json("""{"code":"x_code"}""", (HttpStatusCode)status));

            Assert.False((await api.ListCasesAsync(Ct)).IsSuccess);
            Assert.False((await api.GetHistoryAsync(Id, Ct)).IsSuccess);
            Assert.False((await api.GetReportAsync(Id, Ct)).IsSuccess);
            Assert.Equal("x_code", (await api.GetCaseAsync(Id, Ct)).Error!.Code);
        }
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("{}")]
    [InlineData("""{"case":{},"product":{},"rma":{}}""")]
    [InlineData("""{"case":null,"product":null,"rma":null}""")]
    [InlineData("""{"case":{"id":"not-a-guid","version":1},"product":{},"rma":{}}""")]
    [InlineData("[]")]
    public async Task A_malformed_case_body_is_reported_as_invalid_response_without_throwing(string body)
    {
        var (_, api) = Setup(_ => Ok(body));

        foreach (var result in new[] { await api.GetCaseAsync(Id, Ct), await api.StartAssessmentAsync(Id, "\"1\"", "k", Ct), await api.CompleteAssessmentAsync(Id, "\"1\"", "k", Ct) })
        {
            Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
            Assert.Equal("invalid_response", result.Error.Code);
        }
    }

    [Theory]
    [InlineData("""{"items":null,"nextCursor":null}""")]
    [InlineData("""{"items":[],"nextCursor":"abc"}""")]
    [InlineData("""{"items":[{"case":null}],"nextCursor":null}""")]
    [InlineData("<html>")]
    public async Task A_malformed_list_or_history_body_is_reported_as_invalid_response(string body)
    {
        var (_, api) = Setup(_ => Ok(body));

        Assert.Equal("invalid_response", (await api.ListCasesAsync(Ct)).Error!.Code);
        Assert.Equal("invalid_response", (await api.GetHistoryAsync(Id, Ct)).Error!.Code);
    }

    [Theory]
    [InlineData("""{"record":null,"isDraft":true}""")]
    [InlineData("""{"record":{},"isDraft":true}""")]
    public async Task A_report_without_a_record_is_invalid_and_a_missing_draft_flag_never_means_final(string body)
    {
        var (_, api) = Setup(_ => Ok(body));

        Assert.Equal("invalid_response", (await api.GetReportAsync(Id, Ct)).Error!.Code);
        var (_, noFlag) = Setup(_ => Ok($$"""{"record":{{CaseJson()}},"physicalSignature":"","approvalSignature":""}"""));
        Assert.Equal("invalid_response", (await noFlag.GetReportAsync(Id, Ct)).Error!.Code);
    }

    [Fact]
    public async Task Network_failure_and_timeout_are_reported_not_thrown()
    {
        var network = new HttpRmaAssessmentApi(StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("down"))));
        var timeout = new HttpRmaAssessmentApi(StubHandler.Client(new StubHandler(_ => throw new TaskCanceledException("timeout"))));

        Assert.Equal(ApiErrorKind.Network, (await network.ListCasesAsync(Ct)).Error!.Kind);
        Assert.Equal(ApiErrorKind.Network, (await network.StartAssessmentAsync(Id, "\"1\"", "k", Ct)).Error!.Kind);
        Assert.Equal(ApiErrorKind.Timeout, (await timeout.GetCaseAsync(Id, Ct)).Error!.Kind);
    }

    [Fact]
    public async Task Non_json_error_body_still_maps_by_status()
    {
        var api = new HttpRmaAssessmentApi(StubHandler.Client(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>proxy</html>") })));

        var result = await api.GetCaseAsync(Id, Ct);

        Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
        Assert.Equal("http_502", result.Error.Code);
    }

    [Fact]
    public async Task A_cancelled_request_surfaces_as_cancellation_not_as_a_server_error()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var api = new HttpRmaAssessmentApi(StubHandler.Client(new StubHandler(_ => Ok(CaseJson()))));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.GetCaseAsync(Id, cts.Token));
    }
}
