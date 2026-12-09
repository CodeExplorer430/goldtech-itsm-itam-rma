using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goldtech.Api.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

// The canonical forms and the shared test vector (the same literals are asserted by tests/ai/test_qualification.py), plus the positive activation paths.
public sealed class AiQualificationBindingTests : IDisposable
{
    private readonly QualificationFixtures fixtures = new();
    public void Dispose() => fixtures.Dispose();

    private const string VectorOptions = "{\"edit_policy\":\"bounded\",\"max_completion_tokens\":1024,\"model\":\"openai/gpt-oss-20b\",\"provider\":\"groq\",\"reasoning_effort\":\"low\",\"response_format\":{\"json_schema\":{\"name\":\"draft\",\"schema\":{\"additionalProperties\":false,\"properties\":{\"status\":{\"enum\":[\"suggested\",\"needs_clarification\"],\"type\":\"string\"},\"suggestion\":{\"type\":\"string\"}},\"required\":[\"status\",\"suggestion\"],\"type\":\"object\"},\"strict\":true},\"type\":\"json_schema\"},\"safety_policy_version\":\"bounded-v1\",\"temperature\":0,\"token_parameter\":\"max_completion_tokens\"}";

    [Fact]
    public void SharedVectorMatchesPython()
    {
        Assert.Equal("09e6e8f12a56efb83efe548e9f7cd27327944688a9d270177981a019230e8db2", QualificationBinding.PromptSha256("Vector prompt: café “quoted” \\ \n\t end"));
        var live = QualificationFixtures.Resolve(QualificationFixtures.Groq());
        Assert.Equal(VectorOptions, QualificationBinding.Canonical(QualificationBinding.OptionsNode(live)));
        Assert.Equal("f9db9bbfe58f9c1c634f95b910612b36be1371c60fc12b88b4b3dfaee271b3b9", QualificationBinding.OptionsSha256(live));
        var record = new QualificationRecord(1, "accepted", "groq", "openai/gpt-oss-20b", "unavailable", new string('a', 64), new string('b', 64), 1, new string('c', 64), "bounded-v1", new string('d', 64),
            [new("Reviewer É", "factual_review", "2026-01-02"), new("Reviewer B", "usefulness_review", "2026-01-03")], QualificationFixtures.OwnerUrl, new string('0', 64));
        const string digest = "01fc2273880bcf9f30577c2c22bcc2d58e4082d99e344c0557404145d9c65d66";
        Assert.Equal(digest, QualificationBinding.BindingSha256(record));
        Assert.Equal(digest, QualificationBinding.BindingSha256(record with { Status = "inactive", BindingSha256 = digest }));
        Assert.NotEqual(digest, QualificationBinding.BindingSha256(record with { Provider = "ollama" }));
    }

    [Fact]
    public void LivePromptAndOptionsHashesArePinned()
    {
        // A change to a prompt, schema or option silently unqualifies every record bound to the old text; this makes that visible in review.
        Assert.Equal("8a75f09731323b014d7ef2bc701bfcb224dcf607f027134b6f285c796d969dec", QualificationBinding.PromptSha256(EditPolicy.Prompt(EditMode.Punctuation)));
        Assert.Equal("91dd2a097d08dfbd31d38846c6ac4fb5aa97019fde8ec27e6a60d06123109e80", QualificationBinding.PromptSha256(EditPolicy.Prompt(EditMode.Bounded)));
        Assert.Equal("2b7345bd94dc05301a353083c7d432dfe12d0b8e180ad19453f9b478e9442f93", QualificationBinding.OptionsSha256(QualificationFixtures.Resolve(QualificationFixtures.Local())));
    }

    [Theory]
    [InlineData("groq")]
    [InlineData("ollama")]
    [InlineData("local-compatible")]
    [InlineData("openrouter")]
    public async Task OptionsAreExactlyWhatTheAdapterSends(string provider)
    {
        var settings = provider switch
        {
            "groq" => QualificationFixtures.Groq(),
            "ollama" => QualificationFixtures.Local(),
            "local-compatible" => QualificationFixtures.Local(("Ai:Provider", provider)),
            _ => QualificationFixtures.Groq(("Ai:Provider", provider), ("Ai:Model", "m"), ($"Ai:{provider}:ApiKey", "test-key-not-real"))
        };
        var live = QualificationFixtures.Resolve(settings);
        string? body = null;
        using var http = new HttpClient(new Capture(b => body = b));
        await new OllamaDraftService(http, QualificationFixtures.Config(settings)).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
        var sent = JsonNode.Parse(body!)!.AsObject();
        var options = QualificationBinding.OptionsNode(live);
        Assert.Equal(QualificationBinding.Canonical(options["response_format"]), QualificationBinding.Canonical(sent[provider == "ollama" ? "format" : "response_format"]));
        var limit = provider == "ollama" ? sent["options"]!["num_predict"] : sent[live.Spec.TokenParameter];
        Assert.Equal((int)options["max_completion_tokens"]!, (int)limit!);
        Assert.Equal((int)options["temperature"]!, (int)(provider == "ollama" ? sent["options"]!["temperature"] : sent["temperature"])!);
        Assert.Equal((string?)options["reasoning_effort"], (string?)sent["reasoning_effort"]);
        Assert.Equal((string)options["model"]!, (string)sent["model"]!);
        Assert.Equal(EditPolicy.Prompt(live.Policy), (string)sent["messages"]![0]!["content"]!);
    }

    private sealed class Capture(Action<string> seen) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            seen(await request.Content!.ReadAsStringAsync(ct));
            var message = new { content = "{\"status\":\"suggested\",\"suggestion\":\"Not tested.\"}" };
            object body = request.RequestUri!.AbsolutePath == "/api/chat" ? new { message } : new { choices = new[] { new { message } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        }
    }

    [Fact]
    public void CorpusVersionConstantEqualsTheCorpusFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "tests", "ai", "qualification-corpus.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var corpus = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir.FullName, "tests", "ai", "qualification-corpus.json")));
        Assert.Equal(QualificationBinding.QualificationCorpusVersion, corpus.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void TheShippedRecordIsTheReviewedFileAndNeverThrows()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, QualificationBinding.RecordFileName);
        Assert.True(File.Exists(shipped));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "ai", "qualification-record.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        Assert.Equal(File.ReadAllBytes(Path.Combine(dir.FullName, "docs", "ai", "qualification-record.json")), File.ReadAllBytes(shipped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheInactivePlaceholderIsNeverQualified(bool hosted)
    {
        var settings = hosted ? QualificationFixtures.Groq() : QualificationFixtures.Local();
        var path = fixtures.WriteText("""{"schema":1,"status":"inactive","_comment":"c","provider":null,"model_id":null,"model_version_evidence":null,"prompt_sha256":null,"options_sha256":null,"corpus_version":null,"corpus_sha256":null,"safety_policy_version":null,"evidence_report_sha256":null,"reviewers":[],"owner_acceptance_url":null,"binding_sha256":null}""");
        var result = QualificationBinding.Evaluate(QualificationFixtures.Resolve(settings), QualificationFixtures.ConfigWithRecord(settings, path));
        Assert.Equal(new QualificationResult(false, "status_not_accepted"), result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMatchingAcceptedRecordQualifiesAndProvenanceSaysSo(bool hosted)
    {
        var settings = hosted ? QualificationFixtures.Groq() : QualificationFixtures.Local();
        var path = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(settings)));
        var config = QualificationFixtures.ConfigWithRecord(settings, path);
        Assert.Equal(new QualificationResult(true, "ok"), QualificationBinding.Evaluate(QualificationFixtures.Resolve(settings), config));
        using var http = new HttpClient(new Capture(_ => { }));
        var draft = await new OllamaDraftService(http, config).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
        Assert.Equal("qualified", draft.Provenance!.Qualification);
    }

    [Fact]
    public async Task AnUnmatchedConfigurationKeepsProvenanceUnqualified()
    {
        var settings = QualificationFixtures.Local();
        var path = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(QualificationFixtures.Local(("Ai:Model", "another-model:1b")))));
        using var http = new HttpClient(new Capture(_ => { }));
        var draft = await new OllamaDraftService(http, QualificationFixtures.ConfigWithRecord(settings, path)).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
        Assert.Equal("unqualified", draft.Provenance!.Qualification);
    }
}

// End to end through the real host: the capability route reports the record, and a record can never turn a refused provider on.
[Collection("PostgreSQL")]
public sealed class AiQualificationCapabilityTests(PilotFixture f) : IDisposable
{
    private readonly QualificationFixtures fixtures = new();
    public void Dispose() => fixtures.Dispose();

    private async Task<JsonElement> Capability(Dictionary<string, string?> settings, string recordPath)
    {
        settings["Ai:QualificationRecordPath"] = recordPath;
        using var host = f.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings)));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var original = f.Client(f.RequesterId);
        client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;
        var body = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/capabilities");
        Assert.Equal(["consentRequired", "enabled", "external", "qualified"], body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        return body;
    }

    [Fact]
    public async Task ACapabilityIsQualifiedOnlyWithAMatchingRecord()
    {
        var settings = QualificationFixtures.Groq();
        var good = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(settings)));
        var matching = await Capability(QualificationFixtures.Groq(), good);
        Assert.True(matching.GetProperty("qualified").GetBoolean());
        Assert.True(matching.GetProperty("enabled").GetBoolean());
        Assert.False((await Capability(QualificationFixtures.Groq(("Ai:Model", "openai/gpt-oss-120b")), good)).GetProperty("qualified").GetBoolean());
        Assert.False((await Capability(QualificationFixtures.Groq(), fixtures.MissingPath())).GetProperty("qualified").GetBoolean());
    }

    [Theory]
    [InlineData("Ai:AllowExternalSynthetic", "false")]
    [InlineData("Ai:SyntheticDataOnly", "false")]
    [InlineData("ASPNETCORE_ENVIRONMENT", "Production")]
    [InlineData("Ai:Enabled", "false")]
    [InlineData("Ai:groq:ApiKey", "")]
    public async Task AValidRecordNeverEnablesAProviderWhoseGatesAreOff(string key, string value)
    {
        var good = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(QualificationFixtures.Groq())));
        var body = await Capability(QualificationFixtures.Groq((key, value)), good);
        Assert.False(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.GetProperty("qualified").GetBoolean());
    }
}
