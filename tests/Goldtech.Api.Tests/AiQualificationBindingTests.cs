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

    private const string VectorOptions = "{\"edit_policy\":\"bounded\",\"max_completion_tokens\":1024,\"model\":\"openai/gpt-oss-20b\",\"provider\":\"groq\",\"reasoning_effort\":\"low\",\"reasoning_format\":null,\"response_format\":{\"json_schema\":{\"name\":\"draft\",\"schema\":{\"additionalProperties\":false,\"properties\":{\"status\":{\"enum\":[\"suggested\",\"needs_clarification\"],\"type\":\"string\"},\"suggestion\":{\"type\":\"string\"}},\"required\":[\"status\",\"suggestion\"],\"type\":\"object\"},\"strict\":true},\"type\":\"json_schema\"},\"safety_policy_version\":\"bounded-v7\",\"temperature\":0,\"token_parameter\":\"max_completion_tokens\"}";

    [Fact]
    public void SharedVectorMatchesPython()
    {
        Assert.Equal("09e6e8f12a56efb83efe548e9f7cd27327944688a9d270177981a019230e8db2", QualificationBinding.PromptSha256("Vector prompt: café “quoted” \\ \n\t end"));
        var live = QualificationFixtures.Resolve(QualificationFixtures.Groq());
        Assert.Equal(VectorOptions, QualificationBinding.Canonical(QualificationBinding.OptionsNode(live)));
        Assert.Equal("280556c5dc62f1383a3fb0b1a17f678ef7fbfa848ef69e9b0fcf23df4716704f", QualificationBinding.OptionsSha256(live));
        var qwenNone = QualificationFixtures.Resolve(QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "none")));
        var qwenMed = QualificationFixtures.Resolve(QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "medium")));
        var qwenHigh = QualificationFixtures.Resolve(QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "high")));
        Assert.Equal("ed9ec930cc549772aea4cad4fc9a0d9fe26eed8f6787170b50a9b808bedac006", QualificationBinding.OptionsSha256(qwenNone));
        Assert.Equal("7f699f85d202691d1b11604172daa7e77401f5982b6a5a200b62676751113e93", QualificationBinding.OptionsSha256(qwenMed));
        Assert.Equal("18d36b23a163284661bce1a3a4dd4e4036e99448ee00b5e9845ba0ea553e28d5", QualificationBinding.OptionsSha256(qwenHigh));
        Assert.NotEqual(QualificationBinding.OptionsSha256(qwenNone), QualificationBinding.OptionsSha256(qwenMed));
        Assert.NotEqual(QualificationBinding.OptionsSha256(qwenMed), QualificationBinding.OptionsSha256(qwenHigh));
        var record = new QualificationRecord(1, "accepted", "groq", "openai/gpt-oss-20b", "unavailable", new string('a', 64), new string('b', 64), 1, new string('c', 64), "bounded-v7", new string('d', 64),
            [new("Reviewer É", "factual_review", "2026-01-02"), new("Reviewer B", "usefulness_review", "2026-01-03")], QualificationFixtures.OwnerUrl, new string('0', 64));
        const string digest = "dbc7a39bb9d35e0aafe1c54a8d8d9255ec68c2e2436839c5ff630b6726face33";
        Assert.Equal(digest, QualificationBinding.BindingSha256(record));
        Assert.Equal(digest, QualificationBinding.BindingSha256(record with { Status = "inactive", BindingSha256 = digest }));
        Assert.NotEqual(digest, QualificationBinding.BindingSha256(record with { Provider = "ollama" }));
    }

    [Fact]
    public void SharedVectorCoversControlCharactersNonBmpAndNonAsciiKeys()
    {
        var node = new JsonObject { ["k"] = "a\u0001\b\f\u001f\U0001F600\u007f\u2028z", ["\u00e9"] = null, ["b"] = new JsonArray(1, true) };
        var canonical = QualificationBinding.Canonical(node);
        Assert.Equal("{\"b\":[1,true],\"k\":\"a\\u0001\\b\\f\\u001f\U0001F600\u007f\u2028z\",\"\u00e9\":null}", canonical);
        Assert.Equal("f9165ebc75c855e8ac4ba9450d0f5942a5526d2ebc8e2a10c1c11ad462484ebc", QualificationBinding.Sha256Hex(canonical));
        Assert.Equal("38b42b36668a8701359aca2f9f54b3cb12fe8938c466643a7432bc2f3fe26a40", QualificationBinding.PromptSha256("p\u0001\U0001F600"));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return Assert.IsType<DirectoryInfo>(dir).FullName;
    }

    // CRLF is folded to LF so a Windows checkout with autocrlf hashes the same text as the Linux image.
    private static string Lf(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

    [Fact]
    public void CorpusSha256ConstantEqualsTheCorpusFile()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(Lf(Path.Combine(RepoRoot(), "tests", "ai", "qualification-corpus.json")));
        Assert.Equal(QualificationBinding.QualificationCorpusSha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
    }

    // Every Ai/*.cs file is either part of the pinned checker fingerprint or explicitly excluded with a reason, so a new file must be classified before this passes.
    private static readonly string[] Fingerprinted = ["BoundedFidelity.cs", "BoundedFacts.cs", "BoundedLexicon.cs", "OutputScreen.cs", "DocumentDrafts.cs", "EditPolicy.cs", "DraftEndpoints.cs"];
    private static readonly Dictionary<string, string> Excluded = new()
    {
        ["DraftProviderCatalog.cs"] = "provider plumbing and DraftWire; the wire shape reaches a record through options_sha256",
        ["OllamaDraftService.cs"] = "adapter; user-message wrapping, timeouts, retries and caps are documented unbound residuals",
        ["QualificationBinding.cs"] = "the activation logic itself, covered by its own tests",
        ["QualificationRecord.cs"] = "the record parser, covered by its own tests",
    };

    [Fact]
    public void EveryAiSourceFileIsFingerprintedOrExplicitlyExcluded()
    {
        var ai = Path.Combine(RepoRoot(), "src", "Goldtech.Api", "Ai");
        var found = Directory.GetFiles(ai, "*.cs", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(ai, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        Assert.Empty(Fingerprinted.Intersect(Excluded.Keys));
        Assert.Equal(found, Fingerprinted.Concat(Excluded.Keys).Order(StringComparer.Ordinal).ToArray());
        Assert.All(Excluded.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    // The record binds safety_policy_version, but the checker is code. This fails on ANY change to the fingerprinted files. That the version moves with a behaviour
    // change is enforced by review and by the message below, not by code: re-pinning without a bump would pass.
    // Documented exception: the only change since bf617558...636f4 is the operator log line in DraftEndpoints (a fixed policy/reason token when a suggestion is refused).
    // The checks and the HTTP response are unchanged, so the versions stay punctuation-v1/bounded-v1 and an existing record stays valid; the fingerprint was re-pinned only.
    // Documented exception (2026-12-12): DraftEndpoints.cs gained F-38 NUL input rejection (HTTP 400 ai_invalid_input before inference) and F-39 IHostEnvironment forwarding to DraftProvider.Resolve.
    // The fidelity checkers, lexicon, thresholds, prompts, and output screening are unchanged, so punctuation-v1/bounded-v7 and existing records stay valid; the fingerprint was re-pinned only.
    // Documented exception (2026-12-13): DraftEndpoints.cs replaced unbounded Events.ToListAsync() with pre-inference AsAsyncEnumerable() streaming that aborts immediately past 4000 characters (F-16).
    // The fidelity checkers, lexicon, thresholds, prompts, and output screening are unchanged, so punctuation-v1/bounded-v7 and existing records stay valid; the fingerprint was re-pinned only.
    [Fact]
    public void CheckerSourceIsPinnedToItsSafetyPolicyVersions()
    {
        var src = Path.Combine(RepoRoot(), "src", "Goldtech.Api");
        var ai = Path.Combine(src, "Ai");
        var text = string.Concat(Fingerprinted.Select(f => $"\n--- {f} ---\n{Lf(Path.Combine(ai, f))}"))
            + $"\n--- ProductService/RmaNarrativeContextReader.cs ---\n{Lf(Path.Combine(src, "ProductService", "RmaNarrativeContextReader.cs"))}";
        var fingerprint = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        // DocumentDrafts.cs holds the strict guard (punctuation-v1); Bounded*, OutputScreen, and RmaNarrativeContextReader are bounded-v7; EditPolicy holds both versions and prompts; DraftEndpoints picks the checker.
        Assert.True(("punctuation-v1", "bounded-v7", "487f05d3f425b4064f2ad4249e70d73646bfdff9eab2fda10daf2662f12b8676") == (EditPolicy.PunctuationVersion, EditPolicy.BoundedVersion, fingerprint),
            $"The AI checker source changed (fingerprint {fingerprint}, versions {EditPolicy.PunctuationVersion}/{EditPolicy.BoundedVersion}). " +
            "Bump EditPolicy.BoundedVersion and/or EditPolicy.PunctuationVersion (the safety_policy_version) for the policy whose checker, lexicon or thresholds changed, " +
            "pin the new versions and fingerprint here, and re-qualify: an existing qualification record no longer covers this behaviour.");
    }

    [Fact]
    public void LivePromptAndOptionsHashesArePinned()
    {
        // A change to a prompt, schema or option silently unqualifies every record bound to the old text; this makes that visible in review.
        Assert.Equal("8a75f09731323b014d7ef2bc701bfcb224dcf607f027134b6f285c796d969dec", QualificationBinding.PromptSha256(EditPolicy.Prompt(EditMode.Punctuation)));
        Assert.Equal("65830c4a2dd99e184ae368b78d5dd2ec9f7bf48e205b7177eeb49c350a52fc62", QualificationBinding.PromptSha256(EditPolicy.Prompt(EditMode.Bounded)));
        Assert.Equal("7a1ffb69fdbdd5ad891647ad636a9a5958f1bf2c444a812988638eddfc11cd4d", QualificationBinding.OptionsSha256(QualificationFixtures.Resolve(QualificationFixtures.Local())));
    }

    [Theory]
    [InlineData("groq")]
    [InlineData("groq-qwen-none")]
    [InlineData("groq-qwen-medium")]
    [InlineData("groq-qwen-high")]
    [InlineData("ollama")]
    [InlineData("local-compatible")]
    [InlineData("openrouter")]
    public async Task OptionsAreExactlyWhatTheAdapterSends(string scenario)
    {
        var provider = scenario.StartsWith("groq", StringComparison.Ordinal) ? "groq" : scenario;
        var settings = scenario switch
        {
            "groq" => QualificationFixtures.Groq(),
            "groq-qwen-none" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "none")),
            "groq-qwen-medium" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "medium")),
            "groq-qwen-high" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "high")),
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
        Assert.Equal((string?)options["reasoning_format"], (string?)sent["reasoning_format"]);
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
    public void TheCommittedRecordIsEvaluatedAndInactive()
    {
        // Activation is its own reviewed change: the PR that accepts a real record replaces this expectation with the evidence it adds.
        var committed = Path.Combine(RepoRoot(), "docs", "ai", "qualification-record.json");
        foreach (var settings in new[] { QualificationFixtures.Local(), QualificationFixtures.Groq() })
            Assert.Equal(new QualificationResult(false, "status_not_accepted"),
                QualificationFixtures.Evaluate(QualificationFixtures.Resolve(settings), QualificationFixtures.ConfigWithRecord(settings, committed)));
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
        var result = QualificationFixtures.Evaluate(QualificationFixtures.Resolve(settings), QualificationFixtures.ConfigWithRecord(settings, path));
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
        Assert.Equal(new QualificationResult(true, "ok"), QualificationFixtures.Evaluate(QualificationFixtures.Resolve(settings), config));
        using var http = new HttpClient(new Capture(_ => { }));
        if (hosted)
        {
            var draft = await new OllamaDraftService(http, config, null, QualificationFixtures.Host("Staging")).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
            Assert.Equal("unqualified", draft.Provenance!.Qualification);
        }
        else
        {
            var draft = await new OllamaDraftService(http, config, null, QualificationFixtures.Dev).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
            Assert.Equal("qualified", draft.Provenance!.Qualification);
        }
    }

    [Fact]
    public async Task AnUnmatchedConfigurationKeepsProvenanceUnqualified()
    {
        var settings = QualificationFixtures.Local();
        var path = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(QualificationFixtures.Local(("Ai:Model", "another-model:1b")))));
        using var http = new HttpClient(new Capture(_ => { }));
        var draft = await new OllamaDraftService(http, QualificationFixtures.ConfigWithRecord(settings, path), null, QualificationFixtures.Dev).DraftAsync(new("refine_ticket", "Not tested.", "en", true), default);
        Assert.Equal("unqualified", draft.Provenance!.Qualification);
    }
}

// End to end through the real host: the capability route reports the record, and a record can never turn a refused provider on.
[Collection("PostgreSQL")]
public sealed class AiQualificationCapabilityTests(PilotFixture f) : IDisposable
{
    private readonly QualificationFixtures fixtures = new();
    public void Dispose() => fixtures.Dispose();

    private async Task<JsonElement> Capability(Dictionary<string, string?> settings, string recordPath, string? hostEnvironment = null)
    {
        settings["Ai:QualificationRecordPath"] = recordPath;
        using var host = f.WithWebHostBuilder(b =>
        {
            if (hostEnvironment is not null) b.UseEnvironment(hostEnvironment);
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
        });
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
        var settings = QualificationFixtures.Local();
        var good = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(settings)));
        var matching = await Capability(QualificationFixtures.Local(), good);
        Assert.True(matching.GetProperty("qualified").GetBoolean());
        Assert.True(matching.GetProperty("enabled").GetBoolean());
        Assert.False((await Capability(QualificationFixtures.Local(("Ai:Model", "other-model:1b")), good)).GetProperty("qualified").GetBoolean());
        Assert.False((await Capability(QualificationFixtures.Local(), fixtures.MissingPath())).GetProperty("qualified").GetBoolean());
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task ARecordPathOverrideIsIgnoredWhenTheHostIsNotDevelopmentOrTesting(string environment)
    {
        var good = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(QualificationFixtures.Local())));
        var body = await Capability(QualificationFixtures.Local(), good, environment);
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.GetProperty("qualified").GetBoolean());
        Assert.True((await Capability(QualificationFixtures.Local(), good, "Development")).GetProperty("qualified").GetBoolean());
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
        var hostEnv = key == "ASPNETCORE_ENVIRONMENT" ? value : "Staging";
        var body = await Capability(QualificationFixtures.Groq((key, value)), good, hostEnv);
        Assert.False(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.GetProperty("qualified").GetBoolean());
    }
}
