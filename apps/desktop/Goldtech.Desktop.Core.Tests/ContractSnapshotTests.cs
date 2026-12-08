using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Goldtech.Desktop.Core.Tests;

// Guards the pinned contract copy and the validator itself. MOCK: a conformance check, not evidence of backend integration.
[Trait("Kind", "Mock")]
public class ContractSnapshotTests
{
    [Fact]
    public void Snapshot_is_the_pinned_frozen_candidate_with_asset_rma_and_ai_routes()
    {
        var paths = ContractSnapshot.Document.GetProperty("paths");

        Assert.Equal(38, paths.EnumerateObject().Count());
        foreach (var route in new[]
        {
            "/api/v1/assets", "/api/v1/assets/{id}/component-changes", "/api/v1/assets/{id}/components", "/api/v1/product-service-cases/{id}/assessment",
            "/api/v1/ai/document-drafts", "/api/v1/tickets/{id}/draft-origins",
        })
        {
            Assert.True(paths.TryGetProperty(route, out _), route);
        }
    }

    [Fact]
    public void Published_examples_conform_to_their_own_request_schemas()
    {
        var technical = ContractSnapshot.Example("asset-technical");
        foreach (var name in new[] { "installNew", "replace", "reuseKnown" })
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "https://api.test/api/v1/assets/00000000-0000-4000-8000-000000000009/component-changes");
            request.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
            request.Headers.TryAddWithoutValidation("Idempotency-Key", "k1");
            ContractSnapshot.AssertValid(request, technical.GetProperty(name).GetRawText());
        }

        var service = ContractSnapshot.Example("product-service");
        var assessment = new HttpRequestMessage(HttpMethod.Post, "https://api.test/api/v1/product-service-cases/00000000-0000-4000-8000-000000000009/assessment");
        assessment.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
        assessment.Headers.TryAddWithoutValidation("Idempotency-Key", "k2");
        ContractSnapshot.AssertValid(assessment, service.GetProperty("assessment").GetRawText());

        var worklog = new HttpRequestMessage(HttpMethod.Post, "https://api.test/api/v1/tickets/00000000-0000-4000-8000-000000000009/worklogs");
        worklog.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
        worklog.Headers.TryAddWithoutValidation("Idempotency-Key", "k3");
        ContractSnapshot.AssertValid(worklog, ContractSnapshot.Example("draft-origin").GetProperty("worklog").GetRawText());

        var ai = ContractSnapshot.Example("ai-draft");
        ContractSnapshot.AssertValid(new HttpRequestMessage(HttpMethod.Post, "https://api.test/api/v1/ai/document-drafts"), ai.GetProperty("request").GetRawText());
        ContractSnapshot.AssertValidResponse(HttpMethod.Post, "/api/v1/ai/document-drafts", 200, ai.GetProperty("response").GetRawText());
    }

    [Fact]
    public void Validator_rejects_unknown_routes_missing_headers_extra_properties_and_bad_values()
    {
        Assert.Contains("not in the contract", ContractSnapshot.Validate(new HttpRequestMessage(HttpMethod.Get, "https://api.test/api/v1/repairs"), null).Single());

        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.test/api/v1/assets/00000000-0000-4000-8000-000000000009/component-changes");
        var errors = ContractSnapshot.Validate(request, """{"notes":"","slot":"A","verification":"x"}""");
        Assert.Contains(errors, e => e.Contains("If-Match"));
        Assert.Contains(errors, e => e.Contains("Idempotency-Key"));
        Assert.Contains(errors, e => e.Contains("verification") && e.Contains("not in the contract"));
        Assert.Contains(errors, e => e.Contains("notes") && e.Contains("shorter"));

        var query = new HttpRequestMessage(HttpMethod.Get, "https://api.test/api/v1/assets?search=abc");
        Assert.Contains(ContractSnapshot.Validate(query, null), e => e.Contains("search"));
    }

    [Fact]
    public async Task Stub_handler_records_violations_and_undeclared_statuses()
    {
        var handler = new ContractStubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var http = ContractStubHandler.Client(handler);

        using var response = await http.GetAsync("api/v1/assets", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(handler.Violations);
        Assert.Equal(["GET /api/v1/assets -> 500"], handler.UndeclaredStatuses);

        var bad = new ContractStubHandler(_ => ContractJson("""{"items":[{"id":"x"}],"nextCursor":null}"""));
        using var badHttp = ContractStubHandler.Client(bad);
        using var _ = await badHttp.GetAsync("api/v1/assets", TestContext.Current.CancellationToken);
        Assert.Contains(bad.Violations, v => v.Contains("required property missing") || v.Contains("not a valid uuid"));
    }

    private static HttpResponseMessage ContractJson(string json) => new(HttpStatusCode.OK) { Content = JsonContent.Create(JsonDocument.Parse(json).RootElement) };
}
