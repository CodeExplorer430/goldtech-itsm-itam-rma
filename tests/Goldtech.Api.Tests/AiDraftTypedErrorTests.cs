using System.Net;
using System.Text;
using Goldtech.Api.Ai;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Goldtech.Api.Tests;

// Live screening saw one HTTP 500 on an RMA report draft with no provider call. Every denied, stale, malformed or unknown request must be a typed 4xx, never a 500.
[Collection("PostgreSQL")]
public sealed class AiDraftTypedErrorTests(PilotFixture f)
{
    private const string Route = "/api/v1/ai/document-drafts";
    private sealed class Adapter : IAiDocumentDraftService
    {
        public int Calls;
        public Task<ModelDraft> DraftAsync(DraftInput input, CancellationToken ct) { Calls++; return Task.FromResult(new ModelDraft("suggested", input.SourceText)); }
    }

    private async Task<(HttpStatusCode Status, string Body, int Calls)> Send(Guid actor, string json, string contentType = "application/json")
    {
        var adapter = new Adapter();
        using var host = f.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<IAiDocumentDraftService>(); s.AddSingleton<IAiDocumentDraftService>(adapter); }));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var original = f.Client(actor); client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
        using var response = await client.PostAsync(Route, new StringContent(json, Encoding.UTF8, contentType));
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), adapter.Calls);
    }

    private static string Rma(string? id, string? version = "1", string task = "draft_report_narrative", string kind = "product_service_case") =>
        $"{{\"task\":\"{task}\",\"recordKind\":\"{kind}\",\"language\":\"en\",\"recordId\":{(id is null ? "null" : $"\"{id}\"")},\"sourceVersion\":{version ?? "null"}}}";

    [Fact]
    public async Task UnknownOrUnauthorisedRmaCaseIs404AndNeverReachesTheProvider()
    {
        var seed = new RmaAiCompositionTests(f);
        var unassigned = await seed.Seed(assigned: false);
        var assigned = await seed.Seed();
        foreach (var (actor, id) in new[] { (f.TechnicianId, Guid.NewGuid()), (f.TechnicianId, unassigned), (f.RequesterId, assigned), (f.SupervisorId, assigned), (f.AssetAdminId, assigned) })
        {
            var (status, body, calls) = await Send(actor, Rma(id.ToString()));
            Assert.True(status == HttpStatusCode.NotFound, $"{actor} {id}: {(int)status} {body}"); Assert.Contains("not_found", body); Assert.Equal(0, calls);
        }
    }

    [Fact]
    public async Task MissingContextOrVersionIsTypedAndNeverReachesTheProvider()
    {
        var id = await new RmaAiCompositionTests(f).Seed();
        var (noVersion, body1, _) = await Send(f.TechnicianId, Rma(id.ToString(), null));
        Assert.Equal(HttpStatusCode.PreconditionRequired, noVersion); Assert.Contains("source_version_required", body1);
        var (stale, body2, _) = await Send(f.TechnicianId, Rma(id.ToString(), "2"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale); Assert.Contains("stale_source_version", body2);
        var (noId, body3, calls) = await Send(f.TechnicianId, Rma(null));
        Assert.Equal(HttpStatusCode.Forbidden, noId); Assert.Contains("ai_context_required", body3); Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("rma_report", "product_service_case")]
    [InlineData("draft_report_narrative", "rma_report")]
    [InlineData("refine_ticket", "product_service_case")]
    public async Task UnknownTaskOrRecordKindIs400(string task, string kind)
    {
        var (status, body, calls) = await Send(f.TechnicianId, Rma(Guid.NewGuid().ToString(), "1", task, kind));
        Assert.True(status == HttpStatusCode.BadRequest, $"{(int)status} {body}"); Assert.Contains("ai_invalid_input", body); Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("{\"task\":\"draft_report_narrative\",\"recordKind\":\"product_service_case\",\"recordId\":\"not-a-guid\"}")]
    [InlineData("{\"task\":\"draft_report_narrative\",\"recordKind\":\"product_service_case\",\"recordId\":\"00000000-0000-0000-0000-000000000001\",\"sourceVersion\":\"one\"}")]
    [InlineData("{\"task\":null,\"language\":null,\"recordKind\":null}")]
    public async Task MalformedBodyIs4xxNeverA500(string json)
    {
        var (status, body, calls) = await Send(f.TechnicianId, json);
        Assert.True((int)status is >= 400 and < 500, $"{(int)status} {body}"); Assert.Equal(0, calls);
    }

    [Fact]
    public async Task WrongContentTypeIs4xxNeverA500()
    {
        var (status, _, calls) = await Send(f.TechnicianId, Rma(Guid.NewGuid().ToString()), "text/plain");
        Assert.True((int)status is >= 400 and < 500); Assert.Equal(0, calls);
    }
}
