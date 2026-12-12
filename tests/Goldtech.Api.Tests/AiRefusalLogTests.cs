using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Api.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Goldtech.Api.Tests;

// A refused suggestion leaves one information line with the policy and a fixed reason token, and the HTTP response is exactly what it was before.
// The safety-policy versions are NOT bumped for this change: it only adds logging. DraftEndpoints.cs is in the pinned checker fingerprint, so the pin was
// updated; that is the documented logging-only exception (docs/ai/qualification.md), not a behaviour change.
[Collection("PostgreSQL")]
public sealed class AiRefusalLogTests(PilotFixture f)
{
    private const string Source = AiDiagnosticsLogTests.SourceMarker + ": PC-004 black screen after restart, tests pending.";
    private static readonly string[] Reasons = ["size", "characters", "length", "locked_tokens", "quantities", "symbols", "quantity_order", "dates", "chronology", "binding", "negation", "uncertainty", "modality", "quantifiers", "status", "forbidden_assertion", "antonym", "action_state", "actors", "language", "novelty", "dropped_content"];

    private sealed class Provider(string suggestion, string status = "suggested") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new { content = JsonSerializer.Serialize(new { status, suggestion }) } }) });
    }

    private async Task<(JsonElement Body, LogSink Sink)> Post(string? policy, string suggestion, string status = "suggested")
    {
        var sink = new LogSink();
        using var host = f.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Model"] = "synthetic-model", ["Ai:Enabled"] = "true", ["Ai:EditPolicy"] = policy }));
            b.ConfigureLogging(l => l.AddProvider(sink));
            b.ConfigureServices(s => s.AddHttpClient<IAiDocumentDraftService, OllamaDraftService>().ConfigurePrimaryHttpMessageHandler(() => new Provider(suggestion, status)));
        });
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var original = f.Client(f.RequesterId);
        client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
        var response = await client.PostAsJsonAsync("/api/v1/ai/document-drafts", new { task = "refine_ticket", sourceText = Source, language = "en" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(), sink);
    }

    private static LogSink.Line Refusal(LogSink sink) => Assert.Single(sink.Lines, l => l.Category == "Goldtech.Api.Ai");

    private static void Assert_Refused(JsonElement body, LogSink.Line line, string policy, string reason)
    {
        Assert.Equal("needs_clarification", body.GetProperty("status").GetString());
        Assert.Equal("fidelity_review_required", body.GetProperty("warnings")[0].GetString());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Null(line.Exception);
        Assert.Equal(new Dictionary<string, object?> { ["Policy"] = policy, ["Reason"] = reason }.OrderBy(p => p.Key), line.Fields.Where(p => p.Key != "{OriginalFormat}").OrderBy(p => p.Key));
        Assert.DoesNotContain(AiDiagnosticsLogTests.SourceMarker, line.Text);
        Assert.DoesNotContain("black screen", line.Text);
        Assert.DoesNotContain("completed", line.Text);
    }

    [Fact]
    public async Task BoundedRefusalLogsOnlyThePolicyAndTheCheckersReasonToken()
    {
        const string rewrite = Source + " Tests completed.";
        Assert.False(BoundedFidelity.Check(Source, rewrite, out var expected));
        Assert.Contains(expected, Reasons);
        var (body, sink) = await Post("bounded", rewrite);
        Assert_Refused(body, Refusal(sink), EditPolicy.BoundedVersion, expected!);
    }

    [Fact]
    public async Task StrictRefusalLogsTheStrictPolicyAndTheGuardToken()
    {
        var (body, sink) = await Post(null, "PC-004 has a black screen after restart. Tests are pending.");
        Assert_Refused(body, Refusal(sink), EditPolicy.PunctuationVersion, "punctuation_guard");
    }

    [Fact]
    public async Task IntroducedCredentialTextLogsTheOutputScreenToken()
    {
        var (body, sink) = await Post("bounded", Source + " password=hunter2");
        Assert_Refused(body, Refusal(sink), EditPolicy.BoundedVersion, "output_screen");
    }

    [Fact]
    public async Task ModelClarificationRequestIsLoggedAsSuch()
    {
        var (body, sink) = await Post("bounded", Source, "needs_clarification");
        Assert_Refused(body, Refusal(sink), EditPolicy.BoundedVersion, "model_needs_clarification");
    }

    [Fact]
    public async Task AcceptedSuggestionLogsNothing()
    {
        var (body, sink) = await Post("bounded", Source);
        Assert.Equal("suggested", body.GetProperty("status").GetString());
        Assert.DoesNotContain(sink.Lines, l => l.Category == "Goldtech.Api.Ai");
    }
}
