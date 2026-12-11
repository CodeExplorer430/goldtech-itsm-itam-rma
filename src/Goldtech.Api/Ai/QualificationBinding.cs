using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

public sealed record QualificationResult(bool Qualified, string Reason);

// Qualification is a separate activation, never a side effect of a provider answering. It is true only when a reviewed record
// (docs/ai/qualification-record.json, shipped next to the binaries) matches the live configuration exactly. Twin: scripts/qualification_binding.py.
//
// Canonical JSON: UTF-8, object keys sorted ordinally (keys are ASCII, so identical to Python's code-point order), no whitespace, no trailing newline,
// integers as integers, null as null, non-ASCII not escaped, only " \ and control characters escaped (as Python's ensure_ascii=False does).
//   prompt_sha256  = SHA-256 of the UTF-8 bytes of the system prompt text for the resolved edit policy (EditPolicy.Prompt).
//   options_sha256 = SHA-256 of canonical {provider, model, temperature, token_parameter, max_completion_tokens, reasoning_effort (null when not sent),
//                    reasoning_format (null when not sent), response_format (as sent; for ollama the `format` schema), edit_policy, safety_policy_version}.
//   binding_sha256 = SHA-256 of canonical JSON of the record without schema, status, _comment and binding_sha256.
public static partial class QualificationBinding
{
    // Equals "version" in tests/ai/qualification-corpus.json; a test keeps the two in step.
    public const int QualificationCorpusVersion = 1;
    // SHA-256 of tests/ai/qualification-corpus.json; a test keeps it in step with the file. A record must name exactly this corpus.
    public const string QualificationCorpusSha256 = "a2e5ccccd6e2e97cc188a72c8d9571e623ddc03864004959d996b4cfac05e32c";
    public const string RecordFileName = "qualification-record.json";
    public const int MaxRecordBytes = 64 * 1024;

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hex64();
    [GeneratedRegex(@"\Ahttps://github\.com/CodeExplorer430/goldtech-itsm-itam-rma/(issues|pull)/[0-9]+#(issuecomment-|pullrequestreview-|discussion_r)[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerUrl();

    private static readonly DateOnly EarliestReviewDate = new(2026, 1, 1);

    // shortcut: keyed by path and never evicted; the path is operator/test configuration, not input, and a record is static for an image.
    private static readonly ConcurrentDictionary<string, (QualificationRecord? Record, string Reason)> Cache = new(StringComparer.Ordinal);

    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static string PromptSha256(string prompt) => Sha256Hex(prompt);

    public static JsonObject OptionsNode(DraftProvider p) => new()
    {
        ["provider"] = p.Name,
        ["model"] = p.Model,
        ["temperature"] = 0,
        ["token_parameter"] = p.Spec.TokenParameter,
        ["max_completion_tokens"] = p.OutputTokens,
        ["reasoning_effort"] = p.SentReasoningEffort,
        ["reasoning_format"] = p.SentReasoningFormat,
        ["response_format"] = JsonSerializer.SerializeToNode(DraftWire.ResponseFormat(p)),
        ["edit_policy"] = p.Policy == EditMode.Bounded ? "bounded" : "punctuation",
        ["safety_policy_version"] = EditPolicy.SafetyPolicyVersion(p.Policy)
    };
    public static string OptionsSha256(DraftProvider p) => Sha256Hex(Canonical(OptionsNode(p)));
    public static string BindingSha256(QualificationRecord r) => Sha256Hex(Canonical(r.BindingNode()));
    public static QualificationRecord Sign(QualificationRecord r) => r with { BindingSha256 = BindingSha256(r) };

    public static string Canonical(JsonNode? node)
    {
        var text = new StringBuilder();
        Write(text, node);
        return text.ToString();
    }

    private static void Write(StringBuilder text, JsonNode? node)
    {
        switch (node)
        {
            case null: text.Append("null"); break;
            case JsonObject o:
                text.Append('{');
                var first = true;
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first) text.Append(',');
                    first = false;
                    WriteString(text, key);
                    text.Append(':');
                    Write(text, value);
                }
                text.Append('}');
                break;
            case JsonArray a:
                text.Append('[');
                for (var i = 0; i < a.Count; i++) { if (i > 0) text.Append(','); Write(text, a[i]); }
                text.Append(']');
                break;
            case JsonValue v:
                if (v.TryGetValue<string>(out var s)) WriteString(text, s);
                else if (v.TryGetValue<bool>(out var b)) text.Append(b ? "true" : "false");
                else if (v.TryGetValue<int>(out var i32)) text.Append(i32.ToString(CultureInfo.InvariantCulture));
                else if (v.TryGetValue<long>(out var i64)) text.Append(i64.ToString(CultureInfo.InvariantCulture));
                else throw new ArgumentException("Only strings, booleans and integers are canonical.");
                break;
        }
    }

    private static void WriteString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (var c in value)
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\b': text.Append("\\b"); break;
                case '\f': text.Append("\\f"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                case < ' ': text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: text.Append(c); break;
            }
        text.Append('"');
    }

    // Ai:QualificationRecordPath is a test seam: honoured only when the host runs as Development or Testing, ignored everywhere else (fail closed).
    public static string RecordPath(IConfiguration config, string? environment) =>
        config["Ai:QualificationRecordPath"] is { Length: > 0 } test && (string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase) || string.Equals(environment, "Testing", StringComparison.OrdinalIgnoreCase))
            ? test : Path.Combine(AppContext.BaseDirectory, RecordFileName);

    public static bool IsQualified(DraftProvider live, IConfiguration config, string? environment) => Evaluate(live, config, environment).Qualified;
    public static string Label(DraftProvider live, IConfiguration config, string? environment) => IsQualified(live, config, environment) ? "qualified" : "unqualified";

    // The reason is a fixed code that never carries a value; it exists for tests and is deliberately not logged or returned to clients.
    public static QualificationResult Evaluate(DraftProvider live, IConfiguration config, string? environment)
    {
        try
        {
            var (record, loadReason) = Cache.GetOrAdd(RecordPath(config, environment), Load);
            var reason = record is null ? loadReason : Check(record, live, config);
            return new(reason == "ok", reason);
        }
        catch (Exception) { return new(false, "record_invalid"); } // Never throws into a request, whatever the record contains.
    }

    private static (QualificationRecord?, string) Load(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = new byte[MaxRecordBytes + 1];
            var total = 0;
            int read;
            while (total < bytes.Length && (read = file.Read(bytes, total, bytes.Length - total)) > 0) total += read;
            if (total > MaxRecordBytes) return (null, "record_invalid");
            using var document = JsonDocument.Parse(bytes.AsMemory(0, total), new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
            return (QualificationRecord.Parse(document.RootElement), "ok");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (null, "record_missing"); }
        catch (Exception) { return (null, "record_invalid"); } // Unreadable, malformed, duplicate or unknown keys, wrong types: never an exception, always inactive.
    }

    private static string Check(QualificationRecord r, DraftProvider live, IConfiguration config)
    {
        if (r.Status != "accepted") return "status_not_accepted";
        if (r.Schema != 1) return "schema_unsupported";
        if (r.Provider != live.Name) return "provider_mismatch";
        if (r.ModelId != live.Model) return "model_mismatch";
        if (r.PromptSha256 != PromptSha256(EditPolicy.Prompt(live.Policy))) return "prompt_mismatch";
        if (r.OptionsSha256 != OptionsSha256(live)) return "options_mismatch";
        if (r.SafetyPolicyVersion != EditPolicy.SafetyPolicyVersion(live.Policy)) return "safety_policy_mismatch";
        if (r.CorpusVersion != QualificationCorpusVersion) return "corpus_version_mismatch";
        if (!IsHex(r.CorpusSha256)) return "corpus_hash_invalid";
        if (r.CorpusSha256 != QualificationCorpusSha256) return "corpus_hash_mismatch";
        if (!IsHex(r.EvidenceReportSha256)) return "evidence_hash_invalid";
        // A hosted provider cannot truthfully claim a weight digest; a local runtime must name the digest it reports, which the operator also sets as Ai:ModelVersion.
        if (live.External ? r.ModelVersionEvidence != "unavailable" : !IsHex(r.ModelVersionEvidence) || r.ModelVersionEvidence != config["Ai:ModelVersion"]) return "model_version_evidence_invalid";
        if (!ReviewersValid(r.Reviewers)) return "reviewers_invalid";
        if (r.OwnerAcceptanceUrl is null || !OwnerUrl().IsMatch(r.OwnerAcceptanceUrl)) return "owner_acceptance_invalid";
        return r.BindingSha256 == BindingSha256(r) ? "ok" : "binding_mismatch";
    }

    private static bool IsHex(string? value) => value is not null && Hex64().IsMatch(value);

    // Compatibility-decompose, keep only letters and digits (so spaces, format/zero-width characters, combining marks, variation selectors, symbols and
    // emoji cannot make two spellings differ), drop the invisible fillers that are letters, and fold case both ways so İ and i do not split.
    // Stricter than NFKC alone: accents fold too ("é" equals "e"), which can only reject a genuinely different pair, never admit a duplicate.
    // shortcut: look-alikes from another script (Cyrillic "е" for Latin "e") stay distinct; human review of the record covers those.
    private static readonly HashSet<int> InvisibleLetters = [0x115F, 0x1160, 0x3164, 0xFFA0, 0x2800];

    public static string NormalizeName(string name)
    {
        var text = new StringBuilder();
        foreach (var rune in name.Normalize(NormalizationForm.FormKD).EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune) && !InvisibleLetters.Contains(rune.Value)) text.Append(rune.ToString());
        return text.ToString().ToUpperInvariant().ToLowerInvariant();
    }

    private static bool ReviewDate(string? date) => DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) &&
        d >= EarliestReviewDate && d <= DateOnly.FromDateTime(DateTime.UtcNow);

    private static bool ReviewersValid(IReadOnlyList<QualificationReviewer> reviewers) =>
        reviewers.Count >= 2 &&
        reviewers.All(r => r.NameAsRecorded is not null && NormalizeName(r.NameAsRecorded).Length > 0 && !string.IsNullOrWhiteSpace(r.Role) && ReviewDate(r.Date)) &&
        reviewers.Select(r => NormalizeName(r.NameAsRecorded!)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == reviewers.Count &&
        reviewers.Any(r => r.Role == "factual_review") && reviewers.Any(r => r.Role == "usefulness_review");
}
