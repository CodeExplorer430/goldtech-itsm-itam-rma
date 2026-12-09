using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goldtech.Api.Ai;

public sealed record QualificationReviewer(string? NameAsRecorded, string? Role, string? Date);

// docs/ai/qualification-record.json. Every evidence field is nullable because the committed placeholder is all null.
public sealed record QualificationRecord(int? Schema, string? Status, string? Provider, string? ModelId, string? ModelVersionEvidence, string? PromptSha256,
    string? OptionsSha256, int? CorpusVersion, string? CorpusSha256, string? SafetyPolicyVersion, string? EvidenceReportSha256,
    IReadOnlyList<QualificationReviewer> Reviewers, string? OwnerAcceptanceUrl, string? BindingSha256)
{
    private static readonly string[] BindingKeys = ["provider", "model_id", "model_version_evidence", "prompt_sha256", "options_sha256", "corpus_version",
        "corpus_sha256", "safety_policy_version", "evidence_report_sha256", "reviewers", "owner_acceptance_url"];
    private static readonly HashSet<string> Required = new([.. BindingKeys, "schema", "status", "binding_sha256"], StringComparer.Ordinal);

    // Every field except schema, status, _comment and binding_sha256: the object whose canonical JSON is hashed into binding_sha256.
    public JsonObject BindingNode() => new()
    {
        ["provider"] = Provider,
        ["model_id"] = ModelId,
        ["model_version_evidence"] = ModelVersionEvidence,
        ["prompt_sha256"] = PromptSha256,
        ["options_sha256"] = OptionsSha256,
        ["corpus_version"] = CorpusVersion,
        ["corpus_sha256"] = CorpusSha256,
        ["safety_policy_version"] = SafetyPolicyVersion,
        ["evidence_report_sha256"] = EvidenceReportSha256,
        ["reviewers"] = new JsonArray([.. Reviewers.Select(r => (JsonNode)new JsonObject { ["name_as_recorded"] = r.NameAsRecorded, ["role"] = r.Role, ["date"] = r.Date })]),
        ["owner_acceptance_url"] = OwnerAcceptanceUrl
    };

    public string ToJson()
    {
        var node = BindingNode();
        node["schema"] = Schema; node["status"] = Status; node["binding_sha256"] = BindingSha256;
        return node.ToJsonString();
    }

    // Strict: unknown or missing keys, wrong types and (via the caller's options) duplicate keys throw, and the caller treats that as inactive.
    public static QualificationRecord Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException();
        var names = root.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (!Required.IsSubsetOf(names) || names.Any(n => !Required.Contains(n) && n != "_comment")) throw new FormatException();
        if (names.Contains("_comment")) Text(root, "_comment");
        var reviewers = root.GetProperty("reviewers");
        if (reviewers.ValueKind != JsonValueKind.Array) throw new FormatException();
        return new(Number(root, "schema"), Text(root, "status"), Text(root, "provider"), Text(root, "model_id"), Text(root, "model_version_evidence"), Text(root, "prompt_sha256"),
            Text(root, "options_sha256"), Number(root, "corpus_version"), Text(root, "corpus_sha256"), Text(root, "safety_policy_version"), Text(root, "evidence_report_sha256"),
            [.. reviewers.EnumerateArray().Select(Reviewer)], Text(root, "owner_acceptance_url"), Text(root, "binding_sha256"));
    }

    private static QualificationReviewer Reviewer(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(["date", "name_as_recorded", "role"])) throw new FormatException();
        return new(Text(e, "name_as_recorded"), Text(e, "role"), Text(e, "date"));
    }

    private static string? Text(JsonElement e, string key) => e.GetProperty(key) is { ValueKind: not JsonValueKind.Null } v ? v.ValueKind == JsonValueKind.String ? v.GetString() : throw new FormatException() : null;

    private static int? Number(JsonElement e, string key) => e.GetProperty(key) is { ValueKind: not JsonValueKind.Null } v ? v.TryGetInt32(out var n) ? n : throw new FormatException() : null;
}
