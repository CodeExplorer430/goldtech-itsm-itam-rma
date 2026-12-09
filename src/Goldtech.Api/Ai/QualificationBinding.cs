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
//                    response_format (as sent; for ollama the `format` schema), edit_policy, safety_policy_version}.
//   binding_sha256 = SHA-256 of canonical JSON of the record without schema, status, _comment and binding_sha256.
public static partial class QualificationBinding
{
    // Equals "version" in tests/ai/qualification-corpus.json; a test keeps the two in step.
    public const int QualificationCorpusVersion = 1;
    public const string RecordFileName = "qualification-record.json";
    public const int MaxRecordBytes = 64 * 1024;

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hex64();
    [GeneratedRegex(@"\Ahttps://github\.com/CodeExplorer430/goldtech-itsm-itam-rma/(issues|pull)/[0-9]+#(issuecomment-|pullrequestreview-|discussion_r)[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerUrl();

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

    public static string RecordPath(IConfiguration config) =>
        config["Ai:QualificationRecordPath"] is { Length: > 0 } test ? test : Path.Combine(AppContext.BaseDirectory, RecordFileName); // The override is for tests only.

    public static bool IsQualified(DraftProvider live, IConfiguration config) => Evaluate(live, config).Qualified;
    public static string Label(DraftProvider live, IConfiguration config) => IsQualified(live, config) ? "qualified" : "unqualified";

    // The reason is a fixed code that never carries a value; it exists for tests and is deliberately not logged or returned to clients.
    public static QualificationResult Evaluate(DraftProvider live, IConfiguration config)
    {
        var (record, loadReason) = Cache.GetOrAdd(RecordPath(config), Load);
        var reason = record is null ? loadReason : Check(record, live);
        return new(reason == "ok", reason);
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

    private static string Check(QualificationRecord r, DraftProvider live)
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
        if (!IsHex(r.EvidenceReportSha256)) return "evidence_hash_invalid";
        if (r.ModelVersionEvidence != "unavailable" && !IsHex(r.ModelVersionEvidence)) return "model_version_evidence_invalid";
        if (!ReviewersValid(r.Reviewers)) return "reviewers_invalid";
        if (r.OwnerAcceptanceUrl is null || !OwnerUrl().IsMatch(r.OwnerAcceptanceUrl)) return "owner_acceptance_invalid";
        return r.BindingSha256 == BindingSha256(r) ? "ok" : "binding_mismatch";
    }

    private static bool IsHex(string? value) => value is not null && Hex64().IsMatch(value);

    private static bool ReviewersValid(IReadOnlyList<QualificationReviewer> reviewers) =>
        reviewers.Count >= 2 &&
        reviewers.All(r => !string.IsNullOrWhiteSpace(r.NameAsRecorded) && !string.IsNullOrWhiteSpace(r.Role) &&
            DateOnly.TryParseExact(r.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) &&
        reviewers.Select(r => r.NameAsRecorded!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == reviewers.Count &&
        reviewers.Any(r => r.Role == "factual_review") && reviewers.Any(r => r.Role == "usefulness_review");
}
