using Goldtech.Api.Ai;
using Xunit;

namespace Goldtech.Api.Tests;

// Each single-field change must flip a matching record to unqualified for its own fixed reason, never by accident.
public sealed class AiQualificationMutationTests : IDisposable
{
    private readonly QualificationFixtures fixtures = new();
    public void Dispose() => fixtures.Dispose();

    private static readonly QualificationReviewer Factual = new("Reviewer One", "factual_review", "2026-01-02");
    private static readonly QualificationReviewer Useful = new("Reviewer Two", "usefulness_review", "2026-01-03");

    // Record-side changes are re-signed so only the targeted rule can reject them.
    public static readonly Dictionary<string, (Func<QualificationRecord, QualificationRecord> Change, string Reason)> RecordChanges = new()
    {
        ["status inactive"] = (r => r with { Status = "inactive" }, "status_not_accepted"),
        ["status other"] = (r => r with { Status = "Accepted" }, "status_not_accepted"),
        ["schema"] = (r => r with { Schema = 2 }, "schema_unsupported"),
        ["provider"] = (r => r with { Provider = "ollama" }, "provider_mismatch"),
        ["provider case"] = (r => r with { Provider = "Groq" }, "provider_mismatch"),
        ["model"] = (r => r with { ModelId = "openai/gpt-oss-120b" }, "model_mismatch"),
        ["model case"] = (r => r with { ModelId = "OpenAI/gpt-oss-20b" }, "model_mismatch"),
        ["prompt hash"] = (r => r with { PromptSha256 = new string('1', 64) }, "prompt_mismatch"),
        ["options hash"] = (r => r with { OptionsSha256 = new string('1', 64) }, "options_mismatch"),
        ["safety version"] = (r => r with { SafetyPolicyVersion = "punctuation-v1" }, "safety_policy_mismatch"),
        ["safety version stale bounded-v6"] = (r => r with { SafetyPolicyVersion = "bounded-v6" }, "safety_policy_mismatch"),
        ["corpus version"] = (r => r with { CorpusVersion = 2 }, "corpus_version_mismatch"),
        ["corpus version null"] = (r => r with { CorpusVersion = null }, "corpus_version_mismatch"),
        ["corpus hash short"] = (r => r with { CorpusSha256 = "abc" }, "corpus_hash_invalid"),
        ["corpus hash upper"] = (r => r with { CorpusSha256 = new string('C', 64) }, "corpus_hash_invalid"),
        ["corpus hash other"] = (r => r with { CorpusSha256 = new string('c', 64) }, "corpus_hash_mismatch"),
        ["corpus hash null"] = (r => r with { CorpusSha256 = null }, "corpus_hash_invalid"),
        ["evidence hash"] = (r => r with { EvidenceReportSha256 = new string('g', 64) }, "evidence_hash_invalid"),
        ["evidence hash trailing newline"] = (r => r with { EvidenceReportSha256 = new string('d', 64) + "\n" }, "evidence_hash_invalid"),
        ["version evidence empty"] = (r => r with { ModelVersionEvidence = "" }, "model_version_evidence_invalid"),
        ["version evidence null"] = (r => r with { ModelVersionEvidence = null }, "model_version_evidence_invalid"),
        ["version evidence invented"] = (r => r with { ModelVersionEvidence = "sha256:abc" }, "model_version_evidence_invalid"),
        ["one reviewer"] = (r => r with { Reviewers = [Factual] }, "reviewers_invalid"),
        ["no reviewers"] = (r => r with { Reviewers = [] }, "reviewers_invalid"),
        ["duplicate reviewer names"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "reviewer one " }] }, "reviewers_invalid"),
        ["missing usefulness role"] = (r => r with { Reviewers = [Factual, Factual with { NameAsRecorded = "Reviewer Two" }] }, "reviewers_invalid"),
        ["missing factual role"] = (r => r with { Reviewers = [Useful, Useful with { NameAsRecorded = "Reviewer Three" }] }, "reviewers_invalid"),
        ["blank reviewer name"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = " " }] }, "reviewers_invalid"),
        ["look-alike reviewer name zero width"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer\u200b One" }] }, "reviewers_invalid"),
        ["look-alike reviewer name fullwidth"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "\uff32eviewer\u00a0\u00a0ONE" }] }, "reviewers_invalid"),
        ["same person grapheme joiner"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u034f" }] }, "reviewers_invalid"),
        ["same person variation selector"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\ufe0f" }] }, "reviewers_invalid"),
        ["same person hangul filler"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u3164" }] }, "reviewers_invalid"),
        ["same person hangul choseong filler"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u115f" }] }, "reviewers_invalid"),
        ["same person hangul jungseong filler"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u1160" }] }, "reviewers_invalid"),
        ["same person halfwidth hangul filler"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\uffa0" }] }, "reviewers_invalid"),
        ["same person braille blank"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u2800" }] }, "reviewers_invalid"),
        ["same person no break space"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer\u00a0One" }] }, "reviewers_invalid"),
        ["same person no space"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "ReviewerOne" }] }, "reviewers_invalid"),
        ["same person upper case"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "REVIEWER ONE" }] }, "reviewers_invalid"),
        ["same person dotted capital I"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "REV\u0130EWER ONE" }] }, "reviewers_invalid"),
        ["same person combining mark"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u0301" }] }, "reviewers_invalid"),
        ["same person emoji"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "Reviewer One\u2764" }] }, "reviewers_invalid"),
        ["reviewer name only invisible"] = (r => r with { Reviewers = [Factual, Useful with { NameAsRecorded = "\u200b\ufeff" }] }, "reviewers_invalid"),
        ["future reviewer date"] = (r => r with { Reviewers = [Factual, Useful with { Date = "2099-01-01" }] }, "reviewers_invalid"),
        ["reviewer date before 2026"] = (r => r with { Reviewers = [Factual, Useful with { Date = "2025-12-31" }] }, "reviewers_invalid"),
        ["reviewer date not a date"] = (r => r with { Reviewers = [Factual, Useful with { Date = "2026-02-30" }] }, "reviewers_invalid"),
        ["bad reviewer date"] = (r => r with { Reviewers = [Factual, Useful with { Date = "02/01/2026" }] }, "reviewers_invalid"),
        ["owner url other repo"] = (r => r with { OwnerAcceptanceUrl = "https://github.com/someone/else/issues/43#issuecomment-7543726298" }, "owner_acceptance_invalid"),
        ["owner url no fragment"] = (r => r with { OwnerAcceptanceUrl = "https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43" }, "owner_acceptance_invalid"),
        ["owner url http"] = (r => r with { OwnerAcceptanceUrl = "http://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-1" }, "owner_acceptance_invalid"),
        ["owner url trailing newline"] = (r => r with { OwnerAcceptanceUrl = QualificationFixtures.OwnerUrl + "\n" }, "owner_acceptance_invalid"),
        ["owner url leading prefix"] = (r => r with { OwnerAcceptanceUrl = "see " + QualificationFixtures.OwnerUrl }, "owner_acceptance_invalid"),
        ["owner url null"] = (r => r with { OwnerAcceptanceUrl = null }, "owner_acceptance_invalid"),
        ["owner url trailing text"] = (r => r with { OwnerAcceptanceUrl = QualificationFixtures.OwnerUrl + "/x" }, "owner_acceptance_invalid"),
    };

    public static TheoryData<string> RecordChangeNames() => new(RecordChanges.Keys);

    [Theory]
    [MemberData(nameof(RecordChangeNames))]
    public void ASingleRecordFieldChangeUnqualifies(string name)
    {
        var settings = QualificationFixtures.Groq();
        var live = QualificationFixtures.Resolve(settings);
        var (change, reason) = RecordChanges[name];
        var path = fixtures.Write(QualificationBinding.Sign(change(QualificationFixtures.ValidFor(live))));
        Assert.Equal(new QualificationResult(false, reason), QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, path)));
    }

    [Fact]
    public void LocalVersionEvidenceMustBeTheDigestTheOperatorConfiguredAndHostedMustBeUnavailable()
    {
        var local = QualificationFixtures.Local();
        var liveLocal = QualificationFixtures.Resolve(local);
        var valid = QualificationFixtures.ValidFor(liveLocal);
        Assert.True(QualificationFixtures.IsQualified(liveLocal, QualificationFixtures.ConfigWithRecord(local, fixtures.Write(valid))));
        foreach (var (name, record, settings) in new (string, QualificationRecord, Dictionary<string, string?>)[]
        {
            ("unavailable on a local runtime", QualificationBinding.Sign(valid with { ModelVersionEvidence = "unavailable" }), local),
            ("digest differs from Ai:ModelVersion", QualificationBinding.Sign(valid with { ModelVersionEvidence = new string('f', 64) }), local),
            ("Ai:ModelVersion unset", valid, QualificationFixtures.Local(("Ai:ModelVersion", ""))),
            ("Ai:ModelVersion cased differently", QualificationBinding.Sign(valid with { ModelVersionEvidence = QualificationFixtures.ModelVersion.ToUpperInvariant() }), local),
            ("a digest claimed for a hosted provider", QualificationBinding.Sign(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(QualificationFixtures.Groq())) with { ModelVersionEvidence = new string('f', 64) }), QualificationFixtures.Groq(("Ai:ModelVersion", new string('f', 64)))),
        })
        {
            var live = QualificationFixtures.Resolve(settings);
            Assert.True(new QualificationResult(false, "model_version_evidence_invalid") == QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.Write(record))), name);
        }
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("development", true)]
    [InlineData("Staging", false)]
    [InlineData("Production", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheRecordPathOverrideIsHonouredOnlyInDevelopmentAndTesting(string? environment, bool honoured)
    {
        var settings = QualificationFixtures.Local();
        var live = QualificationFixtures.Resolve(settings);
        var path = fixtures.Write(QualificationFixtures.ValidFor(live));
        var config = QualificationFixtures.ConfigWithRecord(settings, path);
        Assert.Equal(honoured ? path : Path.Combine(AppContext.BaseDirectory, QualificationBinding.RecordFileName), QualificationBinding.RecordPath(config, environment));
        Assert.Equal(honoured, QualificationBinding.IsQualified(live, config, environment));
    }

    [Fact]
    public void ADifferentOwnerUrlAnchorFormIsStillAccepted()
    {
        var settings = QualificationFixtures.Groq();
        var live = QualificationFixtures.Resolve(settings);
        foreach (var anchor in new[] { "pull/89#pullrequestreview-12", "pull/89#discussion_r12", "issues/43#issuecomment-7543726298" })
        {
            var record = QualificationBinding.Sign(QualificationFixtures.ValidFor(live) with { OwnerAcceptanceUrl = "https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/" + anchor });
            Assert.True(QualificationFixtures.IsQualified(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.Write(record))));
        }
    }

    [Fact]
    public void ATamperedBindingHashUnqualifies()
    {
        var settings = QualificationFixtures.Groq();
        var live = QualificationFixtures.Resolve(settings);
        var valid = QualificationFixtures.ValidFor(live);
        foreach (var record in new[] { valid with { BindingSha256 = new string('0', 64) }, valid with { BindingSha256 = null }, valid with { Reviewers = [valid.Reviewers[0], valid.Reviewers[1] with { Date = "2026-01-04" }] } })
            Assert.Equal(new QualificationResult(false, "binding_mismatch"), QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.Write(record))));
    }

    // The record is valid for the first settings; the second are what actually runs.
    public static TheoryData<string> LiveChangeNames() => new("model", "prompt text", "max tokens", "reasoning effort", "provider", "non-gpt-oss model", "qwen reasoning_format", "qwen reasoning_effort");

    [Theory]
    [MemberData(nameof(LiveChangeNames))]
    public void ASingleLiveSettingChangeUnqualifiesAMatchingRecord(string name)
    {
        var recorded = name switch
        {
            "qwen reasoning_format" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:ReasoningEffort", "none")),
            "qwen reasoning_effort" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "high")),
            _ => QualificationFixtures.Groq()
        };
        var running = name switch
        {
            "model" => QualificationFixtures.Groq(("Ai:Model", "openai/gpt-oss-120b")),
            "prompt text" => QualificationFixtures.Groq(("Ai:EditPolicy", "punctuation")),
            "max tokens" => QualificationFixtures.Groq(("Ai:MaxCompletionTokens", "512")),
            "reasoning effort" => QualificationFixtures.Groq(("Ai:ReasoningEffort", "high")),
            "qwen reasoning_format" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:ReasoningEffort", "medium")),
            "qwen reasoning_effort" => QualificationFixtures.Groq(("Ai:Model", "qwen/qwen3.8-27b"), ("Ai:MaxCompletionTokens", "2048"), ("Ai:ReasoningEffort", "medium")),
            "provider" => QualificationFixtures.Groq(("Ai:Provider", "openrouter"), ("Ai:openrouter:ApiKey", "test-key-not-real")),
            _ => QualificationFixtures.Groq(("Ai:Model", "llama-3.3-70b")),
        };
        var path = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(recorded)));
        var result = QualificationFixtures.Evaluate(QualificationFixtures.Resolve(running), QualificationFixtures.ConfigWithRecord(running, path));
        Assert.False(result.Qualified);
        Assert.Equal(name switch
        {
            "model" or "non-gpt-oss model" => "model_mismatch",
            "provider" => "provider_mismatch",
            "max tokens" or "reasoning effort" or "qwen reasoning_format" or "qwen reasoning_effort" => "options_mismatch",
            _ => "prompt_mismatch"
        }, result.Reason);
    }

    [Fact]
    public void ARecordBuiltForALocalModelNeverQualifiesTheSameNameOnGroq()
    {
        var local = QualificationFixtures.Local(("Ai:Model", "openai/gpt-oss-20b"));
        var path = fixtures.Write(QualificationFixtures.ValidFor(QualificationFixtures.Resolve(local)));
        var groq = QualificationFixtures.Groq();
        Assert.Equal("provider_mismatch", QualificationFixtures.Evaluate(QualificationFixtures.Resolve(groq), QualificationFixtures.ConfigWithRecord(groq, path)).Reason);
    }

    [Fact]
    public void FilesThatAreNotAWellFormedRecordAreInactiveAndNeverThrow()
    {
        var settings = QualificationFixtures.Groq();
        var live = QualificationFixtures.Resolve(settings);
        var valid = QualificationFixtures.ValidFor(live).ToJson();
        var padded = valid.Replace("{\"provider\"", "{\"_comment\":\"" + new string('x', QualificationBinding.MaxRecordBytes) + "\",\"provider\"");
        var cases = new (string Name, string Text, string Reason)[]
        {
            ("unknown key", valid.Replace("{\"provider\"", "{\"extra\":1,\"provider\""), "record_invalid"),
            ("duplicate key", valid.Replace("{\"provider\"", "{\"status\":\"inactive\",\"provider\""), "record_invalid"),
            ("duplicate nested key", valid.Replace("\"role\":\"factual_review\"", "\"role\":\"factual_review\",\"role\":\"factual_review\""), "record_invalid"),
            ("oversized", padded, "record_invalid"),
            ("wrong type schema", valid.Replace("\"schema\":1", "\"schema\":\"1\""), "record_invalid"),
            ("wrong type version", valid.Replace("\"corpus_version\":1", "\"corpus_version\":1.5"), "record_invalid"),
            ("wrong type reviewers", valid.Replace("\"reviewers\":[", "\"reviewers\":{\"a\":["), "record_invalid"),
            ("reviewer unknown key", valid.Replace("\"role\":\"factual_review\"", "\"role\":\"factual_review\",\"x\":1"), "record_invalid"),
            ("missing key", valid.Replace("\"owner_acceptance_url\"", "\"owner_acceptance_urlx\""), "record_invalid"),
            ("not an object", "[]", "record_invalid"),
            ("empty file", "", "record_invalid"),
            ("truncated", valid[..^10], "record_invalid"),
            ("comment key of wrong type", valid.Replace("{\"provider\"", "{\"_comment\":5,\"provider\""), "record_invalid"),
        };
        Assert.True(padded.Length > QualificationBinding.MaxRecordBytes);
        foreach (var (name, text, reason) in cases)
            Assert.True(new QualificationResult(false, reason) == QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.WriteText(text))), name);
        Assert.Equal(new QualificationResult(false, "record_missing"), QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.MissingPath())));
        Assert.Equal(new QualificationResult(false, "record_invalid"), QualificationFixtures.Evaluate(live, QualificationFixtures.ConfigWithRecord(settings, Path.GetTempPath())));
        Assert.True(QualificationFixtures.IsQualified(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.WriteText(valid + "\n"))));
        Assert.True(QualificationFixtures.IsQualified(live, QualificationFixtures.ConfigWithRecord(settings, fixtures.WriteText(valid.Replace("{\"provider\"", "{\"_comment\":\"note\",\"provider\"")))));
    }
}
